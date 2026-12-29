using System;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// Dev options behind Settings → Dev tools in the in-game menu (Mark 2026-11-06: "We can add more stuff there later on").
/// <para>
/// <b>Every</b> dev setting is host-wide (Mark 2026-12-04: "Rumple couldn't use the powered Wingsuit ... If I enable something
/// I want the clients to see it as well. Goes for all settings"): only the host (or an offline player) changes them and every
/// client runs on the host's values — the stamina / clock / scav / character-creator / carry-weight / legacy-weapon flags, the wingsuit level, the combat debug
/// volumes, show-all-recipes, the <see cref="GameHacks"/> flags and the slow-motion time scale. The host's values travel as one
/// snapshot (<see cref="HostState"/>) by static RPC: a client asks the host once it is connected, the host answers that client,
/// and every host change is broadcast. Until the answer lands a client uses its own saved values.
/// </para>
/// Saved to <c>dev_tools_settings.json</c> in <c>FileSystem.Data</c> and written through on change (the host's last choice;
/// the <see cref="GameHacks"/> flags are not saved). Add a flag to <see cref="SettingsFile"/> and <see cref="HostState"/>,
/// a row on the Dev tools page (<see cref="GameSettingsMenuSection"/>) and, when it helps testing, a console toggle.
/// </summary>
public static class DevToolsSettings
{
	const string FileName = "dev_tools_settings.json";

	static SettingsFile _cached;
	static bool _loaded;

	public static event Action Changed;

	/// <summary>Dev settings may be changed on this machine: the host, or offline.</summary>
	public static bool CanChangeHostSettings => !Networking.IsActive || Networking.IsHost;

	// --- Host snapshot --------------------------------------------------------------------------------------------

	/// <summary>Everything a client takes from the host. One RPC carries it, so a new setting cannot be forgotten in a parameter list.</summary>
	internal sealed class HostState
	{
		public bool InfiniteStamina { get; set; }
		public bool DayLocked { get; set; }
		public bool CharacterCreatorOnJoin { get; set; }
		public int ScavDifficulty { get; set; } = 1;
		public int WingsuitLevel { get; set; } = 3;
		public bool ShowDamageVolumes { get; set; }
		public bool ShowBlockVolumes { get; set; }
		public bool ShowHitboxes { get; set; }
		public bool ShowAllRecipes { get; set; }
		public bool AllCrafting { get; set; }
		public bool FreeAugments { get; set; }
		public bool ThermalView { get; set; }
		public bool AllAugments { get; set; }
		public bool DevSupply { get; set; }
		public bool PodArrivals { get; set; }
		public bool SwingPathWatch { get; set; }
		public bool CarryWeightLimit { get; set; }
		public bool NoFallDamage { get; set; }
		public bool InfiniteHealth { get; set; }
		public bool DownedState { get; set; } = true;
		public bool PlaytestMode { get; set; }
		public bool LegacyWeapons { get; set; }
		public bool MapFerals { get; set; }
		public bool MapAnimals { get; set; }
		public bool MapCamps { get; set; }
		public bool MapPois { get; set; }
		public bool MapLevite { get; set; }
		public float TimeScale { get; set; } = 1f;
		/// <summary><see cref="GameHacks.CombatFeelBits"/>: the combat feel switches (<see cref="CombatFeelPart"/>).</summary>
		public int CombatFeel { get; set; } = (int)CombatFeelPart.All;
	}

	/// <summary>Client: the host's snapshot, once its answer arrived (null until then, and always null on the host / offline).</summary>
	static HostState _host;
	static RealTimeSince _sinceHostRequest = 999f;

	/// <summary>Bumps whenever a host snapshot lands on this client (<see cref="GameHacks.Version"/> folds it in).</summary>
	internal static int HostStateVersion { get; private set; }

	/// <summary>
	/// The host's values on a client (asking for them until they arrive); null on the host / offline, where this machine's
	/// own values are the live ones. Read from getters that run every frame, so the request is throttled.
	/// </summary>
	internal static HostState Remote
	{
		get
		{
			if ( CanChangeHostSettings )
			{
				// A later join (rejoin, another host) must ask again.
				_host = null;
				return null;
			}

			RequestFromHostIfNeeded();
			return _host;
		}
	}

	/// <summary>The values here are the host's: this machine hosts / plays offline, or the host's answer arrived.</summary>
	public static bool HostSettingsKnown => CanChangeHostSettings || Remote is not null;

	/// <summary>Client: ask the host for its values until an answer lands (retried every 2 s, so a request sent while the join was still settling is not lost).</summary>
	static void RequestFromHostIfNeeded()
	{
		if ( _host is not null || _sinceHostRequest < 2f )
			return;

		_sinceHostRequest = 0f;
		RpcRequestHostSettings();
	}

	[Rpc.Host( NetFlags.Reliable )]
	static void RpcRequestHostSettings()
	{
		if ( !Networking.IsHost || Rpc.Caller is not { } caller )
			return;

		using ( Rpc.FilterInclude( caller ) )
			RpcHostSettings( JsonSerializer.Serialize( BuildHostState() ) );
	}

	/// <summary>Host → clients: the host's snapshot (answer to a join request, or a change).</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcHostSettings( string json )
	{
		if ( Networking.IsHost )
			return;

		HostState state;
		try
		{
			state = JsonSerializer.Deserialize<HostState>( json );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[DevTools] host settings unreadable: {ex.Message}" );
			return;
		}

		if ( state is null )
			return;

		var recipesChanged = _host is null
			? EffectiveShowAll( state.ShowAllRecipes, state.PlaytestMode ) != EffectiveShowAll( SavedShowAllRecipes, Saved.PlaytestMode )
			: EffectiveShowAll( _host.ShowAllRecipes, _host.PlaytestMode ) != EffectiveShowAll( state.ShowAllRecipes, state.PlaytestMode );
		recipesChanged |= (_host?.LegacyWeapons ?? Saved.LegacyWeapons) != state.LegacyWeapons;
		_host = state;
		HostStateVersion++;
		ApplySceneTimeScale( state.TimeScale );
		if ( recipesChanged )
			RecipeKnowledge.NotifyListChanged();
		Changed?.Invoke();
	}

	static HostState BuildHostState()
	{
		EnsureLoaded();
		return new HostState
		{
			InfiniteStamina = _cached.InfiniteStamina,
			DayLocked = _cached.DayLocked,
			CharacterCreatorOnJoin = _cached.CharacterCreatorOnJoin,
			ScavDifficulty = SavedScavDifficulty,
			WingsuitLevel = SavedWingsuitLevel,
			ShowDamageVolumes = _cached.ShowDamageVolumes,
			ShowBlockVolumes = _cached.ShowBlockVolumes,
			ShowHitboxes = _cached.ShowHitboxes,
			ShowAllRecipes = _cached.ShowAllRecipes,
			AllCrafting = GameHacks.LocalAllCrafting,
			FreeAugments = GameHacks.LocalFreeAugments,
			ThermalView = GameHacks.LocalThermalView,
			AllAugments = GameHacks.LocalAllAugments,
			DevSupply = GameHacks.LocalDevSupply,
			PodArrivals = GameHacks.LocalPodArrivals,
			SwingPathWatch = GameHacks.LocalSwingPathWatch,
			CarryWeightLimit = _cached.CarryWeightLimit,
			NoFallDamage = _cached.NoFallDamage,
			InfiniteHealth = _cached.InfiniteHealth,
			DownedState = _cached.DownedState,
			PlaytestMode = _cached.PlaytestMode,
			LegacyWeapons = _cached.LegacyWeapons,
			MapFerals = _cached.MapFerals,
			MapAnimals = _cached.MapAnimals,
			MapCamps = _cached.MapCamps,
			MapPois = _cached.MapPois,
			MapLevite = _cached.MapLevite,
			TimeScale = SlowMotionScale,
			CombatFeel = GameHacks.LocalCombatFeel,
		};
	}

	/// <summary>Host: push the current values to every client (also called by <see cref="GameHacks"/> on a flag change).</summary>
	internal static void BroadcastHostSettings()
	{
		if ( Networking.IsActive && Networking.IsHost )
			RpcHostSettings( JsonSerializer.Serialize( BuildHostState() ) );
	}

	/// <summary>Host / offline: apply <paramref name="change"/> to the saved settings, save, broadcast. False on a client (nothing changes).</summary>
	static bool HostChange( Func<SettingsFile, bool> change )
	{
		if ( !CanChangeHostSettings )
			return false;

		EnsureLoaded();
		if ( change( _cached ) )
			Save();

		BroadcastHostSettings();
		Changed?.Invoke();
		return true;
	}

	/// <summary>Host / offline: notify after a <see cref="GameHacks"/> flag changed.</summary>
	internal static void NotifyHostChanged()
	{
		BroadcastHostSettings();
		Changed?.Invoke();
	}

	// --- Settings -------------------------------------------------------------------------------------------------

	/// <summary>Stamina costs nothing and every bar stays full (Mark 2026-11-06; on by default). Read by <see cref="PlayerVitals.InfiniteStamina"/> on every peer.</summary>
	public static bool InfiniteStamina => !PlaytestMode && (Remote?.InfiniteStamina ?? SavedInfiniteStamina);

	/// <summary>
	/// Playtest mode (Mark 2026-12-17: "a playtest flag in devtools that if i hit it enables stamina usage, makes maps discover
	/// only, makes recipes only learnt, building has actual costs now and doesnt just build for free"). On, it overrides those
	/// four dev conveniences without touching their own saved switches, so turning it off brings the dev setup back:
	/// stamina drains (<see cref="InfiniteStamina"/>), the map is covered until explored (<see cref="MapDiscovery"/>), menus list
	/// only learnt recipes (<see cref="ShowAllRecipes"/>), crafting and augments are no longer free (<see cref="GameHacks.AllCrafting"/>,
	/// <see cref="GameHacks.FreeAugments"/>), build pieces cost their materials (<see cref="ToolBuildHammer"/>) and the carry
	/// weight limit is on (<see cref="CarryWeightLimit"/>; Mark 2026-12-17, asked whether "etc." took it in: "Yes all those").
	/// Host-wide like every dev setting, and saved.
	/// </summary>
	public static bool PlaytestMode => Remote?.PlaytestMode ?? Saved.PlaytestMode;

	static bool EffectiveShowAll( bool showAll, bool playtest ) => showAll && !playtest;

	/// <summary>The clock jumps to noon and holds there on every peer (<see cref="EnvironmentDayNightCycle"/>).</summary>
	public static bool DayLocked => Remote?.DayLocked ?? SavedDayLocked;

	/// <summary>
	/// The scav difficulty level, 1 (the scav's real difficulty, the dumbest fighter) to <see cref="ScavCombatStyleCatalog.LevelCount"/>
	/// (God, a stand-in for a human opponent) — Mark 2026-11-15: "make the Scav ai a sliding scale". Scav AI runs on the host only;
	/// clients read it for the Dev tools label.
	/// </summary>
	public static int ScavDifficulty => Remote is { } host ? Math.Clamp( host.ScavDifficulty, 1, ScavCombatStyleCatalog.LevelCount ) : SavedScavDifficulty;

	/// <summary>
	/// A player with no saved character gets Settings → Character on their first join (Mark 2026-12-02). Off by default.
	/// Read once per pawn by <see cref="PlayerCharacter"/>.
	/// </summary>
	public static bool CharacterCreatorOnJoin => Remote?.CharacterCreatorOnJoin ?? SavedCharacterCreatorOnJoin;

	/// <summary>
	/// Which wingsuit every pawn flies, 1 - <see cref="PlayerMovement.WingsuitLevelCount"/> (Mark 2026-11-24: "This wingsuit level is
	/// for the developer, so put it in dev commands"). 1 drag suit, 2 light wingsuit, 3 wingsuit, 4 powered wingsuit; 5 hoverboard is
	/// console only (hidden from the Dev tools stepper, <see cref="PlayerMovement.WingsuitMenuLevelCount"/>). Read by each pawn's owner
	/// at deploy, so a client flies the host's level.
	/// </summary>
	public static int WingsuitLevel => Remote is { } host ? Math.Clamp( host.WingsuitLevel, 1, PlayerMovement.WingsuitLevelCount ) : SavedWingsuitLevel;

	/// <summary>
	/// Combat debug volumes (Mark 2026-11-25: "so we can see where swords damage is actually being applied, where blocks block, and
	/// where the players hitbox actually is"). Drawn on every peer by <c>PlayerCombat.DebugVolumes.cs</c> from state combat already holds.
	/// </summary>
	public static bool ShowDamageVolumes => Remote?.ShowDamageVolumes ?? Saved.ShowDamageVolumes;

	public static bool ShowBlockVolumes => Remote?.ShowBlockVolumes ?? Saved.ShowBlockVolumes;

	public static bool ShowHitboxes => Remote?.ShowHitboxes ?? Saved.ShowHitboxes;

	/// <summary>
	/// Crafting, build hammer and augment station menus list every recipe instead of only the ones the player knows (Mark 2026-11-30,
	/// <see cref="RecipeKnowledge"/>). Mirrored onto the pawn (<see cref="PlayerCrafting.ShowAllRecipesHack"/>) so the host lets the
	/// player use them. Off = discovery, the game's real behaviour.
	/// </summary>
	public static bool ShowAllRecipes => EffectiveShowAll( Remote?.ShowAllRecipes ?? SavedShowAllRecipes, PlaytestMode );

	/// <summary>
	/// Carry weight limit (Mark 2026-12-15: "Make weight disabled by default but toggle able in dev menu"): on, a pawn carrying
	/// more than <see cref="PlayerMovement.MaxCarryWeight"/> is overweight (<see cref="PlayerMovement.IsOverweight"/>: no loot
	/// magnet, half speed, a stamina drain while moving, stuck when the bar runs out). Off (the default), weight is a readout only
	/// and nothing is slowed. The host decides (<see cref="PlayerMovement"/> computes the flag on the host).
	/// </summary>
	public static bool CarryWeightLimit => PlaytestMode || SavedCarryWeightLimit;

	/// <summary>
	/// No fall damage (Mark 2026-12-27: "Can you add a disable fall damage button to dev console?"): on, a landing hurts nobody
	/// (<see cref="PlayerVitals"/>'s host fall impact returns before any damage). Off by default. Playtest mode leaves it alone.
	/// Host-wide like every dev setting, and saved.
	/// </summary>
	public static bool NoFallDamage => Remote?.NoFallDamage ?? Saved.NoFallDamage;

	/// <summary>
	/// Infinite health (Mark 2026-12-27: "an infinite health setting next to stamina one"): on, no player loses health from
	/// anything, as if every pawn had godmode (<see cref="PlayerVitals.NoHealthLoss"/>, read by the host's damage paths).
	/// Heals still land. Off by default; playtest mode leaves it alone. Host-wide like every dev setting, and saved.
	/// </summary>
	public static bool InfiniteHealth => Remote?.InfiniteHealth ?? Saved.InfiniteHealth;

	/// <summary>
	/// Downed state (Mark 2026-12-28: "Players dont ragdoll when they die, add a setting so that during playtests they get
	/// downed when they reach 0 health, that should be the standard setting in full release mode btw"): on, a player at 0
	/// health is downed - crawling, bleeding out, revivable by a teammate's augment (<c>PlayerVitals.Downed.cs</c>) - instead
	/// of dying at once. On by default (the release behaviour) and always on in playtest mode; off, players die at 0 as before.
	/// Host-wide like every dev setting, and saved.
	/// </summary>
	public static bool DownedState => PlaytestMode || SavedDownedState;

	/// <summary>The downed switch itself, without playtest mode forcing it on (what the Dev tools row toggles).</summary>
	internal static bool SavedDownedState => Remote?.DownedState ?? Saved.DownedState;

	/// <summary>
	/// Legacy weapons (Mark 2026-12-23, of the weapons he took off his Items sheet but left in the game - the Flint Spear and
	/// the Scrap Knuckles: "Can you actually add a 'enable legacy weapons' button in dev tools that lets us toggle those crafting
	/// recipes on/off. I want them disabled by default but I might want to test with them later on"). Off (the default), every
	/// recipe marked <c>"legacy": true</c> in <c>crafting_recipes.json</c> is left out of the crafting menus and the host refuses
	/// to craft it (<see cref="CraftingRecipeCatalog.IsLegacyHidden"/>); on, they behave like any other recipe (discovery and the
	/// other switches still apply). The items themselves stay in the game. Host-wide like every dev setting, and saved.
	/// </summary>
	public static bool LegacyWeapons => Remote?.LegacyWeapons ?? Saved.LegacyWeapons;

	/// <summary>
	/// Dev map markers (Mark 2026-12-23: "Can you add a way for me to toggle on the location on the map of: Ferals, animals, scav
	/// camps, pois, bismuth spawns? I want buttons for each of these"). Each one puts its own markers on the Map page and the
	/// minimap (<see cref="DevMapMarkers"/>, drawn by <see cref="TerrainWorldMapFace"/>): live ferals and animals where this
	/// machine has them streamed in, and the seeded scav camp, POI and levite ("bismuth") vein sites, spawned or not. Off by
	/// default. Host-wide like every dev setting, and saved.
	/// </summary>
	public static bool MapFerals => Remote?.MapFerals ?? Saved.MapFerals;

	public static bool MapAnimals => Remote?.MapAnimals ?? Saved.MapAnimals;

	public static bool MapCamps => Remote?.MapCamps ?? Saved.MapCamps;

	public static bool MapPois => Remote?.MapPois ?? Saved.MapPois;

	public static bool MapLevite => Remote?.MapLevite ?? Saved.MapLevite;

	/// <summary>Any dev map marker kind is on (the map face skips the marker pass entirely otherwise).</summary>
	public static bool AnyMapMarkers => MapFerals || MapAnimals || MapCamps || MapPois || MapLevite;

	/// <summary>This machine's saved choice: the live value on the host / offline, the fallback on a client.</summary>
	internal static bool SavedInfiniteStamina => Saved.InfiniteStamina;

	/// <summary>The carry limit switch itself, without playtest mode forcing it on (what the dev menu toggles).</summary>
	internal static bool SavedCarryWeightLimit => Remote?.CarryWeightLimit ?? Saved.CarryWeightLimit;

	internal static bool SavedDayLocked => Saved.DayLocked;

	internal static bool SavedCharacterCreatorOnJoin => Saved.CharacterCreatorOnJoin;

	internal static bool SavedShowAllRecipes => Saved.ShowAllRecipes;

	internal static int SavedScavDifficulty => Math.Clamp( Saved.ScavDifficulty, 1, ScavCombatStyleCatalog.LevelCount );

	internal static int SavedWingsuitLevel => Math.Clamp( Saved.WingsuitLevel, 1, PlayerMovement.WingsuitLevelCount );

	static SettingsFile Saved
	{
		get { EnsureLoaded(); return _cached; }
	}

	// --- Host setters (false on a client) -------------------------------------------------------------------------

	public static bool HostSetInfiniteStamina( bool value ) => HostChange( s => Swap( ref s.InfiniteStamina, value ) );

	public static bool HostSetDayLocked( bool value ) => HostChange( s => Swap( ref s.DayLocked, value ) );

	public static bool HostSetCarryWeightLimit( bool value ) => HostChange( s => Swap( ref s.CarryWeightLimit, value ) );

	public static bool HostSetNoFallDamage( bool value ) => HostChange( s => Swap( ref s.NoFallDamage, value ) );

	public static bool HostSetInfiniteHealth( bool value ) => HostChange( s => Swap( ref s.InfiniteHealth, value ) );

	public static bool HostSetDownedState( bool value ) => HostChange( s => Swap( ref s.DownedState, value ) );

	public static bool HostSetCharacterCreatorOnJoin( bool value ) => HostChange( s => Swap( ref s.CharacterCreatorOnJoin, value ) );

	public static bool HostSetScavDifficulty( int level ) =>
		HostChange( s => Swap( ref s.ScavDifficulty, Math.Clamp( level, 1, ScavCombatStyleCatalog.LevelCount ) ) );

	public static bool HostSetWingsuitLevel( int level ) =>
		HostChange( s => Swap( ref s.WingsuitLevel, Math.Clamp( level, 1, PlayerMovement.WingsuitLevelCount ) ) );

	public static bool HostSetShowDamageVolumes( bool value ) => HostChange( s => Swap( ref s.ShowDamageVolumes, value ) );

	public static bool HostSetShowBlockVolumes( bool value ) => HostChange( s => Swap( ref s.ShowBlockVolumes, value ) );

	public static bool HostSetShowHitboxes( bool value ) => HostChange( s => Swap( ref s.ShowHitboxes, value ) );

	public static bool HostSetMapFerals( bool value ) => HostChange( s => Swap( ref s.MapFerals, value ) );

	public static bool HostSetMapAnimals( bool value ) => HostChange( s => Swap( ref s.MapAnimals, value ) );

	public static bool HostSetMapCamps( bool value ) => HostChange( s => Swap( ref s.MapCamps, value ) );

	public static bool HostSetMapPois( bool value ) => HostChange( s => Swap( ref s.MapPois, value ) );

	public static bool HostSetMapLevite( bool value ) => HostChange( s => Swap( ref s.MapLevite, value ) );

	public static bool HostSetPlaytestMode( bool value )
	{
		var was = ShowAllRecipes;
		if ( !HostChange( s => Swap( ref s.PlaytestMode, value ) ) )
			return false;
		GameHacks.BumpVersion();
		if ( was != ShowAllRecipes )
			RecipeKnowledge.NotifyListChanged();
		return true;
	}

	public static bool HostSetLegacyWeapons( bool value )
	{
		if ( !HostChange( s => Swap( ref s.LegacyWeapons, value ) ) )
			return false;
		RecipeKnowledge.NotifyListChanged();
		return true;
	}

	public static bool HostSetShowAllRecipes( bool value )
	{
		var was = ShowAllRecipes;
		if ( !HostChange( s => Swap( ref s.ShowAllRecipes, value ) ) )
			return false;
		if ( was != ShowAllRecipes )
			RecipeKnowledge.NotifyListChanged();
		return true;
	}

	static bool Swap<T>( ref T field, T value )
	{
		if ( Equals( field, value ) )
			return false;
		field = value;
		return true;
	}

	// --- Resync ---------------------------------------------------------------------------------------------------

	/// <summary>
	/// Resync (Mark 2026-11-16: "we constantly get desynced when you make changes, maybe there's a way to add manual
	/// resync button to dev tools"): the host sends every networked object's full snapshot to the clients again
	/// (<c>GameObject.Network.Refresh</c>) and repeats the dev settings. Anyone may ask; the host does it.
	/// </summary>
	public static void RequestResync()
	{
		if ( !Networking.IsActive )
		{
			Log.Info( "[DevTools] resync: not in a networked session." );
			return;
		}

		RpcRequestResync();
	}

	[Rpc.Host( NetFlags.Reliable )]
	static void RpcRequestResync()
	{
		if ( !Networking.IsHost || Sandbox.Game.ActiveScene is not { } scene )
			return;

		var count = 0;
		foreach ( var go in scene.GetAllObjects( true ) )
		{
			if ( !go.IsValid() || go.NetworkMode != NetworkMode.Object || !go.Network.Active )
				continue;

			try
			{
				go.Network.Refresh();
				count++;
			}
			catch ( Exception ex )
			{
				Log.Warning( $"[DevTools] resync: {go.Name} failed: {ex.Message}" );
			}
		}

		BroadcastHostSettings();
		Log.Info( $"[DevTools] resync: {count} networked objects sent again (asked by {Rpc.Caller?.DisplayName ?? "host"})." );
	}

	// --- Slow motion ----------------------------------------------------------------------------------------------

	/// <summary>
	/// Slow motion (Mark 2026-11-28: "a slowmo combat button in dev commands so i can toggle it and take a really close
	/// look at the animations"): the whole scene runs at a fraction of its speed on every peer - swings, movement and the
	/// clock alike, so combat keeps its proportions. The state is the scene's own time scale (not saved; a new scene starts at
	/// full speed); it rides in the host snapshot, so a client that joins while it is on slows down too.
	/// </summary>
	public const float SlowMotionDefaultScale = 0.2f;

	/// <summary>The scene on this machine runs slowed down (this toggle, or a demo that set its own time scale). A settings-page pause (<see cref="WorldPause"/>) is not slow motion.</summary>
	public static bool SlowMotion => SlowMotionScale < 0.99f;

	/// <summary>The scene's time scale on this machine when it is not paused (1 = full speed).</summary>
	public static float SlowMotionScale => WorldPause.RunningTimeScale( Sandbox.Game.ActiveScene );

	/// <summary>Host / offline: slow the scene to <paramref name="scale"/> (or back to full speed) for everyone. False on a client.</summary>
	public static bool HostSetSlowMotion( bool on, float scale = SlowMotionDefaultScale )
	{
		if ( !CanChangeHostSettings )
			return false;

		ApplySceneTimeScale( on ? Math.Clamp( scale, 0.05f, 1f ) : 1f );
		NotifyHostChanged();
		return true;
	}

	static void ApplySceneTimeScale( float timeScale )
	{
		// Through the pause: a settings-page pause keeps this scale for its resume.
		WorldPause.SetTimeScale( Sandbox.Game.ActiveScene, Math.Clamp( timeScale, 0.05f, 1f ) );
	}

	// --- Console --------------------------------------------------------------------------------------------------

	static bool IsOn( string value ) => value.Trim() is "1" or "true" or "on";

	static void WarnHostOnly( string command ) => Log.Warning( $"[DevTools] {command}: host only (the host's value applies to everyone)." );

	[ConCmd( "character_creator" )]
	public static void ConCmdCharacterCreator( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) && !HostSetCharacterCreatorOnJoin( IsOn( value ) ) )
			WarnHostOnly( "character_creator" );
		Log.Info( $"[DevTools] character creator on first join (everyone): {(CharacterCreatorOnJoin ? "on" : "off")}" );
	}

	[ConCmd( "recipes_show_all" )]
	public static void ConCmdShowAllRecipes( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) && !HostSetShowAllRecipes( IsOn( value ) ) )
			WarnHostOnly( "recipes_show_all" );
		Log.Info( $"[DevTools] show all recipes (everyone): {(ShowAllRecipes ? "on" : "off - only recipes each player knows")}" );
	}

	/// <summary><c>legacy_weapons [on|off]</c>: craft the legacy weapons (Flint Spear, Scrap Knuckles) again, or hide them (the default).</summary>
	[ConCmd( "legacy_weapons" )]
	public static void ConCmdLegacyWeapons( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) && !HostSetLegacyWeapons( IsOn( value ) ) )
			WarnHostOnly( "legacy_weapons" );
		Log.Info( $"[DevTools] legacy weapon recipes (everyone): {(LegacyWeapons ? "on" : "off - hidden and not craftable")}" );
	}

	/// <summary><c>map_markers [ferals|animals|camps|pois|levite|all] [on|off]</c>: the dev map markers (Mark 2026-12-23); no argument lists them.</summary>
	[ConCmd( "map_markers" )]
	public static void ConCmdMapMarkers( string kind = null, string value = null )
	{
		var on = value is null ? (bool?)null : IsOn( value );
		var ok = true;
		switch ( kind?.Trim().ToLowerInvariant() )
		{
			case null or "":
				break;
			case "ferals" or "feral":
				ok = HostSetMapFerals( on ?? !MapFerals );
				break;
			case "animals" or "animal":
				ok = HostSetMapAnimals( on ?? !MapAnimals );
				break;
			case "camps" or "camp":
				ok = HostSetMapCamps( on ?? !MapCamps );
				break;
			case "pois" or "poi":
				ok = HostSetMapPois( on ?? !MapPois );
				break;
			case "levite" or "bismuth":
				ok = HostSetMapLevite( on ?? !MapLevite );
				break;
			case "all":
				var all = on ?? !(MapFerals && MapAnimals && MapCamps && MapPois && MapLevite);
				ok = HostSetMapFerals( all ) & HostSetMapAnimals( all ) & HostSetMapCamps( all ) & HostSetMapPois( all ) & HostSetMapLevite( all );
				break;
			default:
				Log.Warning( "[DevTools] map_markers: ferals | animals | camps | pois | levite | all, then optional 1 / 0." );
				break;
		}

		if ( !ok )
			WarnHostOnly( "map_markers" );
		Log.Info( $"[DevTools] map markers (everyone): ferals {(MapFerals ? "on" : "off")}, animals {(MapAnimals ? "on" : "off")}, camps {(MapCamps ? "on" : "off")}, pois {(MapPois ? "on" : "off")}, levite {(MapLevite ? "on" : "off")}" );
	}

	[ConCmd( "combat_volumes" )]
	public static void ConCmdCombatVolumes( string kind = null, string value = null )
	{
		var on = value is null ? (bool?)null : IsOn( value );
		var ok = true;
		switch ( kind?.Trim().ToLowerInvariant() )
		{
			case null or "":
				break;
			case "damage":
				ok = HostSetShowDamageVolumes( on ?? !ShowDamageVolumes );
				break;
			case "block":
				ok = HostSetShowBlockVolumes( on ?? !ShowBlockVolumes );
				break;
			case "hitbox" or "hitboxes":
				ok = HostSetShowHitboxes( on ?? !ShowHitboxes );
				break;
			case "all":
				var all = on ?? !(ShowDamageVolumes && ShowBlockVolumes && ShowHitboxes);
				ok = HostSetShowDamageVolumes( all ) & HostSetShowBlockVolumes( all ) & HostSetShowHitboxes( all );
				break;
			default:
				Log.Warning( "[DevTools] combat_volumes: damage | block | hitbox | all, then optional 1 / 0." );
				break;
		}

		if ( !ok )
			WarnHostOnly( "combat_volumes" );
		Log.Info( $"[DevTools] combat volumes (everyone): damage {(ShowDamageVolumes ? "on" : "off")}, block {(ShowBlockVolumes ? "on" : "off")}, hitbox {(ShowHitboxes ? "on" : "off")}" );
	}

	[ConCmd( "wingsuit_level" )]
	public static void ConCmdWingsuitLevel( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) )
		{
			if ( !int.TryParse( value.Trim(), out var level ) )
				Log.Warning( $"[DevTools] wingsuit_level: a level 1-{PlayerMovement.WingsuitLevelCount}." );
			else if ( !HostSetWingsuitLevel( level ) )
				WarnHostOnly( "wingsuit_level" );
		}
		Log.Info( $"[DevTools] wingsuit level (everyone, next deploy): {WingsuitLevel} {PlayerMovement.WingsuitLevelName( WingsuitLevel )}" );
	}

	[ConCmd( "net_resync" )]
	public static void ConCmdResync() => RequestResync();

	[ConCmd( "scav_difficulty" )]
	public static void ConCmdScavDifficulty( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) )
		{
			if ( !int.TryParse( value.Trim(), out var level ) )
				Log.Warning( $"[DevTools] scav_difficulty: a level 1-{ScavCombatStyleCatalog.LevelCount}." );
			else if ( !HostSetScavDifficulty( level ) )
				WarnHostOnly( "scav_difficulty" );
		}
		Log.Info( $"[DevTools] scav difficulty: {ScavDifficulty} {ScavCombatStyleCatalog.Current.Name} (of {ScavCombatStyleCatalog.LevelCount})" );
	}

	[ConCmd( "stamina_infinite" )]
	public static void ConCmdInfiniteStamina( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) && !HostSetInfiniteStamina( IsOn( value ) ) )
			WarnHostOnly( "stamina_infinite" );
		Log.Info( $"[DevTools] infinite stamina (everyone): {(InfiniteStamina ? "on" : "off")}" );
	}

	/// <summary><c>health_infinite [1|0]</c>: 1 = no player loses health, 0 = health back to normal; nothing flips it.</summary>
	[ConCmd( "health_infinite" )]
	public static void ConCmdInfiniteHealth( string value = null )
	{
		var on = string.IsNullOrWhiteSpace( value ) ? !InfiniteHealth : IsOn( value );
		if ( !HostSetInfiniteHealth( on ) )
			WarnHostOnly( "health_infinite" );
		Log.Info( $"[DevTools] infinite health (everyone): {(InfiniteHealth ? "on - nobody loses health" : "off")}" );
	}

	[ConCmd( "slowmo" )]
	public static void ConCmdSlowMotion( string value = null )
	{
		var text = value?.Trim().ToLowerInvariant();
		var ok = true;
		if ( string.IsNullOrEmpty( text ) )
			ok = HostSetSlowMotion( !SlowMotion );
		else if ( text is "0" or "off" or "false" )
			ok = HostSetSlowMotion( false );
		else if ( text is "1" or "on" or "true" )
			ok = HostSetSlowMotion( true );
		else if ( float.TryParse( text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var scale ) )
			ok = HostSetSlowMotion( scale < 0.99f, scale );
		else
			Log.Warning( "[DevTools] slowmo: nothing (toggle), 0 / 1, or a speed such as 0.1." );

		if ( !ok )
			WarnHostOnly( "slowmo" );
		Log.Info( $"[DevTools] slow motion (everyone): {(SlowMotion ? $"on, {SlowMotionScale:0.##}x" : "off")}" );
	}

	[ConCmd( "carry_weight" )]
	public static void ConCmdCarryWeight( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) && !HostSetCarryWeightLimit( IsOn( value ) ) )
			WarnHostOnly( "carry_weight" );
		Log.Info( $"[DevTools] carry weight limit (everyone): {(CarryWeightLimit ? "on" : "off - weight is a readout only")}" );
	}

	/// <summary><c>fall_damage [1|0]</c>: 0 turns fall damage off for everyone, 1 back on; nothing flips it.</summary>
	[ConCmd( "fall_damage" )]
	public static void ConCmdFallDamage( string value = null )
	{
		var noFall = string.IsNullOrWhiteSpace( value ) ? !NoFallDamage : !IsOn( value );
		if ( !HostSetNoFallDamage( noFall ) )
			WarnHostOnly( "fall_damage" );
		Log.Info( $"[DevTools] fall damage (everyone): {(NoFallDamage ? "off - landings hurt nobody" : "on")}" );
	}

	/// <summary><c>downed_state [1|0]</c>: 1 = players at 0 health are downed first (the default), 0 = they die at once; nothing flips it.</summary>
	[ConCmd( "downed_state" )]
	public static void ConCmdDownedState( string value = null )
	{
		var on = string.IsNullOrWhiteSpace( value ) ? !SavedDownedState : IsOn( value );
		if ( !HostSetDownedState( on ) )
			WarnHostOnly( "downed_state" );
		Log.Info( $"[DevTools] downed state (everyone): {(DownedState ? "on - 0 health downs a player, 60 s to be revived" : "off - 0 health kills at once")}{(PlaytestMode ? " (playtest mode keeps it on)" : "")}" );
	}

	/// <summary><c>playtest_mode [on|off]</c>: stamina drain, map discovery, learnt recipes only, real build costs and the carry weight limit, in one switch.</summary>
	[ConCmd( "playtest_mode" )]
	public static void ConCmdPlaytestMode( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) && !HostSetPlaytestMode( IsOn( value ) ) )
			WarnHostOnly( "playtest_mode" );
		Log.Info( $"[DevTools] playtest mode (everyone): {(PlaytestMode ? "on - stamina drains, map discovery, learnt recipes only, real build costs, carry weight limit, downed state" : "off")}" );
	}

	[ConCmd( "day_lock" )]
	public static void ConCmdDayLock( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) && !HostSetDayLocked( IsOn( value ) ) )
			WarnHostOnly( "day_lock" );
		Log.Info( $"[DevTools] daytime lock (everyone): {(DayLocked ? "on" : "off")}" );
	}

	// --- File -----------------------------------------------------------------------------------------------------

	static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		_cached = new SettingsFile();

		try
		{
			if ( !FileSystem.Data.FileExists( FileName ) )
				return;

			_cached = JsonSerializer.Deserialize<SettingsFile>( FileSystem.Data.ReadAllText( FileName ), JsonOptions ) ?? new SettingsFile();
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[DevTools] Failed to load {FileName}: {ex.Message}" );
		}
	}

	static void Save()
	{
		try
		{
			FileSystem.Data.WriteAllText( FileName, JsonSerializer.Serialize( _cached, JsonOptions ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[DevTools] Failed to save {FileName}: {ex.Message}" );
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, IncludeFields = true };

	/// <summary>Fields (not properties) so <see cref="Swap{T}"/> can take them by ref; <c>IncludeFields</c> keeps the JSON unchanged.</summary>
	sealed class SettingsFile
	{
		public bool InfiniteStamina = true;
		public bool DayLocked;
		/// <summary>Players with no saved character get the character page on their first join (off while testing).</summary>
		public bool CharacterCreatorOnJoin;
		/// <summary>1 = easiest (the scav's real difficulty).</summary>
		public int ScavDifficulty = 1;
		/// <summary>The wingsuit level (<see cref="PlayerMovement.WingsuitLevelCount"/>); 3 = the plain wingsuit.</summary>
		public int WingsuitLevel = 3;
		/// <summary>Combat debug volumes: the swing's damage sweep, the guard's catch volumes, the pawns' hit colliders.</summary>
		public bool ShowDamageVolumes;
		public bool ShowBlockVolumes;
		public bool ShowHitboxes;
		/// <summary>Menus list every recipe, known or not.</summary>
		public bool ShowAllRecipes;
		/// <summary>Over the max carry weight a pawn is overweight (slowed, no loot magnet). Off by default (Mark 2026-12-15).</summary>
		public bool CarryWeightLimit;
		/// <summary>No fall damage for anyone. Off by default (Mark 2026-12-27).</summary>
		public bool NoFallDamage;
		/// <summary>No player loses health (every pawn as if in godmode). Off by default (Mark 2026-12-27).</summary>
		public bool InfiniteHealth;
		/// <summary>0 health downs a player before it kills them. On by default, the release behaviour (Mark 2026-12-28).</summary>
		public bool DownedState = true;
		/// <summary>Playtest mode: stamina, map discovery, learnt recipes, real build costs (Mark 2026-12-17). Off by default.</summary>
		public bool PlaytestMode;
		/// <summary>Legacy weapon recipes (<c>"legacy": true</c>) are listed and craftable. Off by default (Mark 2026-12-23).</summary>
		public bool LegacyWeapons;
		/// <summary>Dev map markers: live ferals / animals, seeded camp / POI / levite sites. Off by default (Mark 2026-12-23).</summary>
		public bool MapFerals;
		public bool MapAnimals;
		public bool MapCamps;
		public bool MapPois;
		public bool MapLevite;
	}
}
