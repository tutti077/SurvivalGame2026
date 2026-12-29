using System;
using System.Text;
using Sandbox;

namespace Survival;

/// <summary>
/// The combat feel parts (Mark 2026-12-27: combat "fills a void" next to a friend's faster game, but it should stay slow;
/// "can you add all of these?"), each behind its own switch so he can feel what each one adds. <see cref="Master"/> turns
/// them all off at once. Host-wide like every dev flag: the host's bits apply on every peer.
/// </summary>
[Flags]
public enum CombatFeelPart
{
	None = 0,
	/// <summary>All of them (with every part's own bit).</summary>
	Master = 1,
	/// <summary>Attacker and victim freeze for a few frames on a clean hit (CombatHitStop).</summary>
	HitStop = 2,
	/// <summary>A feral plants its feet and glints before it lets a charged swing go (EntityCombat.FeralTell.cs).</summary>
	FeralTell = 4,
	/// <summary>Blood / sparks where the blade landed, a deeper impact layer under the hit sound, a feral flinch.</summary>
	HitFx = 8,
	/// <summary>A short camera kick for the one who lands a hit and a bigger one for the one who takes it.</summary>
	CameraKick = 16,
	/// <summary>The attacker's camera sways along the swing and a heavy's swoosh is deeper and louder.</summary>
	SwingWeight = 32,
	/// <summary>The strike's blade slows as it nears the end of its path, after the damage sweep (PlayerStrikeBlade.TailWarp).</summary>
	SwingTail = 64,
	/// <summary>A blocked or chambered swing bounces back off the guard on the drawn body (CombatBounce).</summary>
	BlockBounce = 128,
	/// <summary>A drawn windup (a player's light, then a held heavy's further pull; a feral's) covers 80 % of the way back in the first 20 % of its time, then creeps the rest (PlayerAnimation.OwnWindShare, EntityCombat.OwnBodyCockedWind).</summary>
	WindupTell = 256,
	/// <summary>The F punch moves only the left arm on the player model: pulled back, then thrown (PlayerAnimation.PunchArm.cs).</summary>
	PunchTell = 512,
	All = Master | HitStop | FeralTell | HitFx | CameraKick | SwingWeight | SwingTail | BlockBounce | WindupTell | PunchTell,
}

/// <summary>
/// Dev hacks, driven from the console and Settings → Dev tools. The flags are <b>host-wide</b> (Mark 2026-12-04: "If I enable
/// something I want the clients to see it as well. Goes for all settings"): only the host (or offline) changes them, and they
/// reach every client in the <see cref="DevToolsSettings"/> host snapshot. Systems that need host validation still mirror a
/// flag onto the pawn (e.g. <see cref="PlayerCrafting.AllCraftingHack"/>); with the flags host-wide the mirror equals the host's.
/// <para>
/// Console: <c>allCrafting true</c> / <c>allCrafting false</c>, <c>freeAugments true|false</c>, <c>devSupply true|false</c> — <c>hacks</c> lists every flag.
/// </para>
/// </summary>
public static class GameHacks
{
	/// <summary>
	/// Personal crafting menu lists every known recipe (workbench-only, station-gated; <see cref="RecipeKnowledge"/>) and crafting
	/// consumes nothing; the hoe's Raise costs no dirt and its Cobblestone no stone either (<see cref="PlayerTerraform.MaterialsAreFree"/>). Defaults on
	/// while the crafting content is being built out.
	/// </summary>
	public static bool AllCrafting => !DevToolsSettings.PlaytestMode && (DevToolsSettings.Remote?.AllCrafting ?? _allCrafting);

	static bool _allCrafting = true;

	/// <summary>This machine's own value (the live one on the host / offline; what the host sends).</summary>
	internal static bool LocalAllCrafting => _allCrafting;

	/// <summary>
	/// The augment station charges 0 gold coins to commit augments (cores for enhancing still apply).
	/// Defaults on while the gold economy does not exist yet — <c>freeAugments false</c> re-enables the prices.
	/// </summary>
	public static bool FreeAugments => !DevToolsSettings.PlaytestMode && (DevToolsSettings.Remote?.FreeAugments ?? _freeAugments);

	static bool _freeAugments = true;

	/// <summary>This machine's own value (the live one on the host / offline; what the host sends).</summary>
	internal static bool LocalFreeAugments => _freeAugments;

	/// <summary>Forces the Thermal Eye view on for the local player without the augment (<c>thermalView true|false</c>). Off by default.</summary>
	public static bool ThermalView => DevToolsSettings.Remote?.ThermalView ?? _thermalView;

	static bool _thermalView;

	/// <summary>This machine's own value (the live one on the host / offline; what the host sends).</summary>
	internal static bool LocalThermalView => _thermalView;

	/// <summary>
	/// Lists, announces and lets the station craft every augment the JSON keeps hidden (<c>augments_all 1</c>). Mark
	/// 2026-12-23 hid all but the six early augments; this lets the rest be tried without unhiding them. Off by default.
	/// </summary>
	public static bool AllAugments => DevToolsSettings.Remote?.AllAugments ?? _allAugments;

	static bool _allAugments;

	/// <summary>This machine's own value (the live one on the host / offline; what the host sends).</summary>
	internal static bool LocalAllAugments => _allAugments;

	/// <summary>
	/// Unlocks the dev supply: a take-only grid with a full stack of every resource and crafting
	/// ingredient that refills after every take (<c>devSupply true</c>, then key X or <c>devSupplyOpen</c>).
	/// Off by default.
	/// </summary>
	public static bool DevSupply => DevToolsSettings.Remote?.DevSupply ?? _devSupply;

	static bool _devSupply;

	/// <summary>This machine's own value (the live one on the host / offline; what the host sends).</summary>
	internal static bool LocalDevSupply => _devSupply;

	/// <summary>
	/// Players arrive in a crash-landing <see cref="StasisPod"/> (<see cref="StasisPodSpawner"/>) on their first
	/// spawn of the session. On by default (Mark 2026-11-09); <c>pod_arrivals 0</c> for plain dev spawns.
	/// </summary>
	public static bool PodArrivals => DevToolsSettings.Remote?.PodArrivals ?? _podArrivals;

	static bool _podArrivals = true;

	/// <summary>This machine's own value (the live one on the host / offline; what the host sends).</summary>
	internal static bool LocalPodArrivals => _podArrivals;

	/// <summary>Bumps whenever any flag changes (here, or a host snapshot landing) — UI that caches a hack-dependent layout rebuilds on this.</summary>
	public static int Version => _version + DevToolsSettings.HostStateVersion;

	static int _version;

	/// <summary>A dev setting that changes what the flags read (playtest mode) changed: menus keyed on <see cref="Version"/> rebuild.</summary>
	internal static void BumpVersion() => _version++;

	/// <summary>Host / offline: store a changed flag and send it to the clients. False (and a warning) on a client.</summary>
	static bool HostSet( ref bool field, bool value, string command )
	{
		if ( !DevToolsSettings.CanChangeHostSettings )
		{
			Log.Warning( $"[Hacks] {command}: host only (the host's value applies to everyone)." );
			return false;
		}

		if ( field == value )
			return true;

		field = value;
		_version++;
		DevToolsSettings.NotifyHostChanged();
		Log.Info( $"[Hacks] {command} = {(value ? "true" : "false")} (everyone)" );
		return true;
	}

	// ---- combat feel (Mark 2026-12-27) -------------------------------------------------------------------------

	static int _combatFeel = (int)CombatFeelPart.All;

	/// <summary>This machine's own combat feel bits (what the host sends).</summary>
	internal static int LocalCombatFeel => _combatFeel;

	/// <summary>The combat feel bits in force: the host's on a client, this machine's own on the host / offline.</summary>
	public static int CombatFeelBits => DevToolsSettings.Remote?.CombatFeel ?? _combatFeel;

	/// <summary>True while the master switch and <paramref name="part"/>'s own switch are both on.</summary>
	public static bool CombatFeelOn( CombatFeelPart part )
	{
		var bits = CombatFeelBits;
		return (bits & (int)CombatFeelPart.Master) != 0 && (bits & (int)part) == (int)part;
	}

	/// <summary>Host / offline: set or toggle (<paramref name="on"/> &lt; 0) one combat feel switch, then print them all.</summary>
	static void SetCombatFeel( CombatFeelPart part, int on, string command )
	{
		if ( !DevToolsSettings.CanChangeHostSettings )
		{
			Log.Warning( $"[Hacks] {command}: host only (the host's value applies to everyone)." );
			return;
		}

		var isOn = (_combatFeel & (int)part) != 0;
		var want = on < 0 ? !isOn : on != 0;
		if ( want != isOn )
		{
			_combatFeel = want ? _combatFeel | (int)part : _combatFeel & ~(int)part;
			_version++;
			DevToolsSettings.NotifyHostChanged();
		}

		Log.Info( $"[Hacks] {command} = {(want ? "on" : "off")} (everyone). {CombatFeelSummary()}" );
	}

	static string CombatFeelSummary()
	{
		var bits = CombatFeelBits;
		string Part( string name, CombatFeelPart p ) => $"{name} {((bits & (int)p) != 0 ? "on" : "off")}";
		return $"combat feel: {Part( "master", CombatFeelPart.Master )}, {Part( "hitstop", CombatFeelPart.HitStop )}, "
		       + $"{Part( "tell", CombatFeelPart.FeralTell )}, {Part( "hitfx", CombatFeelPart.HitFx )}, {Part( "kick", CombatFeelPart.CameraKick )}, "
		       + $"{Part( "swingweight", CombatFeelPart.SwingWeight )}, {Part( "tail", CombatFeelPart.SwingTail )}, {Part( "bounce", CombatFeelPart.BlockBounce )}, {Part( "windup", CombatFeelPart.WindupTell )}, {Part( "punch", CombatFeelPart.PunchTell )}";
	}

	/// <summary>Usage: <c>combat_feel [0|1]</c> - every combat feel part at once (each keeps its own switch underneath).</summary>
	[ConCmd( "combat_feel" )]
	public static void ConCmdCombatFeel( int on = -1 ) => SetCombatFeel( CombatFeelPart.Master, on, "combat_feel" );

	/// <summary>Usage: <c>combat_hitstop [0|1]</c> - attacker and victim freeze a few frames on a clean hit.</summary>
	[ConCmd( "combat_hitstop" )]
	public static void ConCmdCombatHitStop( int on = -1 ) => SetCombatFeel( CombatFeelPart.HitStop, on, "combat_hitstop" );

	/// <summary>Usage: <c>combat_tell [0|1]</c> - ferals plant and glint before they let a charged swing go.</summary>
	[ConCmd( "combat_tell" )]
	public static void ConCmdCombatTell( int on = -1 ) => SetCombatFeel( CombatFeelPart.FeralTell, on, "combat_tell" );

	/// <summary>Usage: <c>combat_hitfx [0|1]</c> - blood / sparks, the deeper impact sound layer and the feral flinch.</summary>
	[ConCmd( "combat_hitfx" )]
	public static void ConCmdCombatHitFx( int on = -1 ) => SetCombatFeel( CombatFeelPart.HitFx, on, "combat_hitfx" );

	/// <summary>Usage: <c>combat_kick [0|1]</c> - the camera kick on landing and on taking a hit.</summary>
	[ConCmd( "combat_kick" )]
	public static void ConCmdCombatKick( int on = -1 ) => SetCombatFeel( CombatFeelPart.CameraKick, on, "combat_kick" );

	/// <summary>Usage: <c>combat_swingweight [0|1]</c> - the camera sway along your own swing and the heavy's deeper swoosh.</summary>
	[ConCmd( "combat_swingweight" )]
	public static void ConCmdCombatSwingWeight( int on = -1 ) => SetCombatFeel( CombatFeelPart.SwingWeight, on, "combat_swingweight" );

	/// <summary>Usage: <c>combat_tail [0|1]</c> - the blade slows near the end of its swing path.</summary>
	[ConCmd( "combat_tail" )]
	public static void ConCmdCombatTail( int on = -1 ) => SetCombatFeel( CombatFeelPart.SwingTail, on, "combat_tail" );

	/// <summary>Usage: <c>combat_bounce [0|1]</c> - a blocked swing bounces back off the guard.</summary>
	[ConCmd( "combat_bounce" )]
	public static void ConCmdCombatBounce( int on = -1 ) => SetCombatFeel( CombatFeelPart.BlockBounce, on, "combat_bounce" );

	/// <summary>Usage: <c>combat_windup [0|1]</c> - every drawn windup (players' light and heavy, ferals') covers most of the way back at once, then creeps.</summary>
	[ConCmd( "combat_windup" )]
	public static void ConCmdCombatWindup( int on = -1 ) => SetCombatFeel( CombatFeelPart.WindupTell, on, "combat_windup" );

	/// <summary>Usage: <c>combat_punch [0|1]</c> - the F punch moves only the left arm: pulled back, then thrown.</summary>
	[ConCmd( "combat_punch" )]
	public static void ConCmdCombatPunch( int on = -1 ) => SetCombatFeel( CombatFeelPart.PunchTell, on, "combat_punch" );

	/// <summary>Usage: <c>pod_arrivals 1</c> / <c>pod_arrivals 0</c>. No argument prints the state.</summary>
	[ConCmd( "pod_arrivals" )]
	public static void ConCmdPodArrivals( string enabled )
	{
		if ( string.IsNullOrWhiteSpace( enabled ) )
		{
			Log.Info( $"[Hacks] pod_arrivals is {(PodArrivals ? "1" : "0")} (usage: pod_arrivals 0|1)" );
			return;
		}

		if ( !TryParseBool( enabled, out var value ) )
		{
			Log.Warning( $"[Hacks] pod_arrivals: '{enabled}' is not 0/1." );
			return;
		}

		HostSet( ref _podArrivals, value, "pod_arrivals" );
	}

	/// <summary>Players are drawn with Rumple's sculpted body instead of the project's own, on the same skeleton and clips
	/// (Mark 2026-12-09, to compare the two). This machine only, off unless asked for.</summary>
	public static bool RumpleBody { get; private set; }

	/// <summary>Usage: <c>rumple_body 1</c> / <c>rumple_body 0</c>. No argument switches to the other body.</summary>
	[ConCmd( "rumple_body" )]
	public static void ConCmdRumpleBody( string enabled = "" )
	{
		if ( string.IsNullOrWhiteSpace( enabled ) )
			RumpleBody = !RumpleBody;
		else if ( TryParseBool( enabled, out var value ) )
			RumpleBody = value;
		else
		{
			Log.Warning( $"[Hacks] rumple_body: '{enabled}' is not 0/1." );
			return;
		}

		Log.Info( $"[Hacks] rumple_body = {(RumpleBody ? "1 (Rumple's body)" : "0 (our own body)")}" );
	}

	/// <summary>Usage: <c>thermalView true</c> / <c>thermalView false</c>.</summary>
	[ConCmd( "thermalView" )]
	public static void ConCmdThermalView( string enabled )
	{
		if ( string.IsNullOrWhiteSpace( enabled ) )
		{
			Log.Info( $"[Hacks] thermalView is {(ThermalView ? "true" : "false")} (usage: thermalView true|false)" );
			return;
		}

		if ( !TryParseBool( enabled, out var value ) )
		{
			Log.Warning( $"[Hacks] thermalView: '{enabled}' is not true/false." );
			return;
		}

		HostSet( ref _thermalView, value, "thermalView" );
	}

	/// <summary>Usage: <c>augments_all 1</c> / <c>augments_all 0</c>. No argument prints the current state.</summary>
	[ConCmd( "augments_all" )]
	public static void ConCmdAllAugments( string enabled )
	{
		if ( string.IsNullOrWhiteSpace( enabled ) )
		{
			Log.Info( $"[Hacks] augments_all is {(AllAugments ? "1" : "0")} (usage: augments_all 1|0)" );
			return;
		}

		if ( !TryParseBool( enabled, out var value ) )
		{
			Log.Warning( $"[Hacks] augments_all: '{enabled}' is not 1/0." );
			return;
		}

		HostSet( ref _allAugments, value, "augments_all" );
		RecipeKnowledge.Invalidate();
	}

	/// <summary>Usage: <c>devSupply true</c> / <c>devSupply false</c>. No argument prints the current state.</summary>
	[ConCmd( "devSupply" )]
	public static void ConCmdDevSupply( string enabled )
	{
		if ( string.IsNullOrWhiteSpace( enabled ) )
		{
			Log.Info( $"[Hacks] devSupply is {(DevSupply ? "true" : "false")} (usage: devSupply true|false)" );
			return;
		}

		if ( !TryParseBool( enabled, out var value ) )
		{
			Log.Warning( $"[Hacks] devSupply: '{enabled}' is not true/false." );
			return;
		}

		if ( HostSet( ref _devSupply, value, "devSupply" ) && value )
			Log.Info( "[Hacks] devSupply: press X or run devSupplyOpen." );
	}

	/// <summary>Usage: <c>devSupplyOpen</c> — opens (or closes) the dev supply next to your bag. Needs <c>devSupply true</c>.</summary>
	[ConCmd( "devSupplyOpen" )]
	public static void ConCmdDevSupplyOpen()
	{
		if ( !DevSupply )
		{
			Log.Warning( "[Hacks] devSupplyOpen: run devSupply true first." );
			return;
		}

		var interaction = FindLocalPawnVitals()?.Components.Get<PlayerInventoryInteraction>( FindMode.EverythingInSelfAndDescendants );
		if ( interaction is null )
		{
			Log.Warning( "[Hacks] devSupplyOpen: no local player pawn." );
			return;
		}

		interaction.ToggleDevSupply();
	}

	public static bool SetFreeAugments( bool enabled ) => HostSet( ref _freeAugments, enabled, "freeAugments" );

	/// <summary>Usage: <c>freeAugments true</c> / <c>freeAugments false</c>. No argument prints the current state.</summary>
	[ConCmd( "freeAugments" )]
	public static void ConCmdFreeAugments( string enabled )
	{
		if ( string.IsNullOrWhiteSpace( enabled ) )
		{
			Log.Info( $"[Hacks] freeAugments is {(FreeAugments ? "true" : "false")} (usage: freeAugments true|false)" );
			return;
		}

		if ( !TryParseBool( enabled, out var value ) )
		{
			Log.Warning( $"[Hacks] freeAugments: '{enabled}' is not true/false." );
			return;
		}

		SetFreeAugments( value );
	}

	public static bool SetAllCrafting( bool enabled ) => HostSet( ref _allCrafting, enabled, "allCrafting" );

	/// <summary>Usage: <c>allCrafting true</c> / <c>allCrafting false</c>. No argument prints the current state.</summary>
	[ConCmd( "allCrafting" )]
	public static void ConCmdAllCrafting( string enabled )
	{
		if ( string.IsNullOrWhiteSpace( enabled ) )
		{
			Log.Info( $"[Hacks] allCrafting is {(AllCrafting ? "true" : "false")} (usage: allCrafting true|false)" );
			return;
		}

		if ( !TryParseBool( enabled, out var value ) )
		{
			Log.Warning( $"[Hacks] allCrafting: '{enabled}' is not true/false." );
			return;
		}

		if ( value == AllCrafting )
		{
			Log.Info( $"[Hacks] allCrafting already {(value ? "true" : "false")}" );
			return;
		}

		SetAllCrafting( value );
	}

	/// <summary>
	/// Usage: <c>status &lt;id&gt; &lt;seconds&gt;</c> applies a buff / debuff from
	/// <c>data/status_effects.json</c> to your pawn (e.g. <c>status poisoned 10</c>);
	/// <c>status &lt;id&gt; 0</c> removes it; <c>status clear</c> drops them all.
	/// </summary>
	[ConCmd( "status" )]
	public static void ConCmdStatus( string effectId, float seconds )
	{
		if ( string.IsNullOrWhiteSpace( effectId ) )
		{
			Log.Info( "[Hacks] usage: status <id> <seconds> | status <id> 0 | status clear" );
			return;
		}

		var vitals = FindLocalPawnVitals();
		if ( vitals is null )
		{
			Log.Warning( "[Hacks] status: no local player pawn." );
			return;
		}

		vitals.OwnerRequestDebugStatusEffect( effectId.Trim(), seconds );
	}

	/// <summary>
	/// Usage: <c>spawnPatrolBot</c> — host drops a patrol bot (scav stats, robot kind) 3 m in front of
	/// your pawn. For Medusa Eye / Hackd testing.
	/// </summary>
	[ConCmd( "spawnPatrolBot" )]
	public static void ConCmdSpawnPatrolBot()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] spawnPatrolBot: host only." );
			return;
		}

		var vitals = FindLocalPawnVitals();
		if ( vitals is null )
		{
			Log.Warning( "[Hacks] spawnPatrolBot: no local player pawn." );
			return;
		}

		var pawn = vitals.GameObject;
		var forward = pawn.WorldRotation.Forward.WithZ( 0f );
		if ( forward.LengthSquared < 1e-6f )
			forward = Vector3.Forward;

		var position = pawn.WorldPosition + forward.Normal * TerrainWorldUnits.MetersToEngine( 3f );
		var facing = Rotation.LookAt( -forward.Normal, Vector3.Up );
		var bot = EnemySpawnButton.HostSpawn( pawn.Scene, "prefabs/entity/patrolBotT1.prefab", EnemyType.PatrolBot, 1, position, facing );
		Log.Info( bot is not null ? "[Hacks] spawned a patrol bot." : "[Hacks] spawnPatrolBot failed." );
	}

	/// <summary>
	/// Usage: <c>spawnHowler</c> — host drops a Howler (the hooded feral scout) 3 m in front of your pawn, to look at its model.
	/// </summary>
	[ConCmd( "spawnHowler" )]
	public static void ConCmdSpawnHowler()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] spawnHowler: host only." );
			return;
		}

		var vitals = FindLocalPawnVitals();
		if ( vitals is null )
		{
			Log.Warning( "[Hacks] spawnHowler: no local player pawn." );
			return;
		}

		var pawn = vitals.GameObject;
		var forward = pawn.WorldRotation.Forward.WithZ( 0f );
		if ( forward.LengthSquared < 1e-6f )
			forward = Vector3.Forward;

		var position = pawn.WorldPosition + forward.Normal * TerrainWorldUnits.MetersToEngine( 3f );
		var facing = Rotation.LookAt( -forward.Normal, Vector3.Up );
		var howler = EnemySpawnButton.HostSpawn( pawn.Scene, "prefabs/entity/howlerT1.prefab", EnemyType.Howler, 1, position, facing );
		Log.Info( howler is not null ? "[Hacks] spawned a howler." : "[Hacks] spawnHowler failed." );
	}

	/// <summary>
	/// Usage: <c>spawnRager</c> — host drops a Rager (war-painted feral, 115 % size, Boneback stats for now) 3 m in front of your pawn.
	/// </summary>
	[ConCmd( "spawnRager" )]
	public static void ConCmdSpawnRager()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] spawnRager: host only." );
			return;
		}

		var vitals = FindLocalPawnVitals();
		if ( vitals is null )
		{
			Log.Warning( "[Hacks] spawnRager: no local player pawn." );
			return;
		}

		var pawn = vitals.GameObject;
		var forward = pawn.WorldRotation.Forward.WithZ( 0f );
		if ( forward.LengthSquared < 1e-6f )
			forward = Vector3.Forward;

		var position = pawn.WorldPosition + forward.Normal * TerrainWorldUnits.MetersToEngine( 3f );
		var facing = Rotation.LookAt( -forward.Normal, Vector3.Up );
		var rager = EnemySpawnButton.HostSpawn( pawn.Scene, "prefabs/entity/ragerT1.prefab", EnemyType.Boneback, 1, position, facing );
		Log.Info( rager is not null ? "[Hacks] spawned a rager." : "[Hacks] spawnRager failed." );
	}

	/// <summary>
	/// Usage: <c>spawnFeral slinger|slasher|spitter|mangler|welder|hauler</c> — host drops one of the 2026-12-24 drafts 3 m in front
	/// of your pawn. Stats: the scav's (Mangler: the Boneback's; Welder and Hauler: the patrol bot's); the look is the prefab's FeralBody.
	/// </summary>
	[ConCmd( "spawnFeral" )]
	public static void ConCmdSpawnFeral( string which = "slinger" )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] spawnFeral: host only." );
			return;
		}

		var key = (which ?? "").Trim().ToLowerInvariant();
		if ( key is not ("slinger" or "slasher" or "spitter" or "mangler" or "welder" or "hauler") )
		{
			Log.Warning( "[Hacks] spawnFeral: slinger, slasher, spitter, mangler, welder or hauler." );
			return;
		}

		var vitals = FindLocalPawnVitals();
		if ( vitals is null )
		{
			Log.Warning( "[Hacks] spawnFeral: no local player pawn." );
			return;
		}

		var pawn = vitals.GameObject;
		var forward = pawn.WorldRotation.Forward.WithZ( 0f );
		if ( forward.LengthSquared < 1e-6f )
			forward = Vector3.Forward;

		var position = pawn.WorldPosition + forward.Normal * TerrainWorldUnits.MetersToEngine( 3f );
		var facing = Rotation.LookAt( -forward.Normal, Vector3.Up );
		var robot = key is "welder" or "hauler";
		var type = key == "mangler" ? EnemyType.Boneback : robot ? EnemyType.PatrolBot : EnemyType.Scav;
		var feral = EnemySpawnButton.HostSpawn( pawn.Scene, robot ? $"prefabs/entity/{key}BotT1.prefab" : $"prefabs/entity/{key}T1.prefab", type, 1, position, facing );
		Log.Info( feral is not null ? $"[Hacks] spawned a {key}." : $"[Hacks] spawnFeral {key} failed." );
	}

	/// <summary>
	/// Usage: <c>give &lt;resourceId&gt; [amount]</c> — host puts an item straight into your pawn's
	/// hotbar / inventory (<c>give club_wood</c>, <c>give resource_woodBasic 20</c>). For checking
	/// imported held models and recipes without walking to a kit chest.
	/// </summary>
	[ConCmd( "give" )]
	public static void ConCmdGive( string resourceId, int amount = 1 )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] give: host only." );
			return;
		}

		var vitals = FindLocalPawnVitals();
		var inventory = vitals?.Components.Get<PlayerInventory>();
		if ( inventory is null )
		{
			Log.Warning( "[Hacks] give: no local player pawn." );
			return;
		}

		var id = ResourceCatalog.NormalizeResourceId( resourceId ?? string.Empty );
		if ( string.IsNullOrWhiteSpace( id ) )
		{
			Log.Warning( "[Hacks] give: usage give <resourceId> [amount]" );
			return;
		}

		var added = inventory.HostTryAddResource( id, Math.Max( 1, amount ) );
		Log.Info( added ? $"[Hacks] gave {Math.Max( 1, amount )} x {id}." : $"[Hacks] give {id} failed (unknown id or inventory full)." );
	}

	/// <summary>
	/// Usage: <c>equip &lt;resourceId&gt;</c> — host gives one of the item into hotbar slot 1 (slot 2 for an
	/// offhand-only item), selects that slot and equips it (<c>equip club_wood</c> shows the held sword model).
	/// Hotbar hand items only.
	/// </summary>
	[ConCmd( "equip" )]
	public static void ConCmdEquip( string resourceId )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] equip: host only." );
			return;
		}

		var vitals = FindLocalPawnVitals();
		var inventory = vitals?.Components.Get<PlayerInventory>();
		var hotbar = vitals?.Components.Get<PlayerHotbar>();
		if ( inventory is null || hotbar is null )
		{
			Log.Warning( "[Hacks] equip: no local player pawn." );
			return;
		}

		var id = ResourceCatalog.NormalizeResourceId( resourceId ?? string.Empty );
		if ( !EquipmentCatalog.TryGet( id, out var profile ) || !EquipmentCatalog.IsHotbarHandItem( profile ) )
		{
			Log.Warning( $"[Hacks] equip: '{id}' is not a hotbar hand item (weapon or tool)." );
			return;
		}

		// A binding ghost on the slot makes the pickup land there; PlayerEquipment re-syncs on the
		// hotbar change and on the active-slot change, so the item is in hand right after.
		var slotIndex = hotbar.ActiveBank * PlayerHotbar.BankSize + (EquipmentCatalog.IsHotbarOffHandItem( profile ) ? 1 : 0);
		hotbar.SetBinding( slotIndex, id );
		if ( !inventory.HostTryAddResource( id, 1 ) )
		{
			Log.Warning( $"[Hacks] equip {id} failed (hotbar slot {PlayerHotbar.IndexInBank( slotIndex ) + 1} occupied or inventory full)." );
			return;
		}

		hotbar.SetActiveSlot( slotIndex );
		Log.Info( $"[Hacks] equipped {id} in hotbar slot {PlayerHotbar.IndexInBank( slotIndex ) + 1}." );
	}

	// --- Simulated presses: held through GameInput.Simulate, so every reader (frame or tick, ours or the engine
	// controller) sees them exactly like the bound key -------------------------------------------------------

	/// <summary>Usage: <c>block [holdSeconds] [L|R|U]</c> — holds the block action (Attack2) like a mouse would, for
	/// guard checks. A side aims this machine's pawn's guard there first (a mouse flick), so a script driving a joined client
	/// can raise the side the incoming arrow calls (Tools/client_test).</summary>
	[ConCmd( "block" )]
	public static void ConCmdBlock( float holdSeconds = 1f, string side = "" )
	{
		var dir = side.ToUpperInvariant() switch { "L" => SwingDirs.Left, "R" => SwingDirs.Right, "U" => SwingDirs.Up, _ => byte.MaxValue };
		if ( dir != byte.MaxValue )
			FindLocalPawnVitals()?.Components.Get<PlayerCombat>()?.DevAimGuard( dir );
		GameInput.Simulate( "Attack2", Math.Clamp( holdSeconds, 0.02f, 10f ) );
		Log.Info( $"[Hacks] block: holding guard for {holdSeconds:0.##}s{(dir != byte.MaxValue ? $" on {SwingDirs.Letter( dir )}" : "")}." );
	}

	/// <summary>
	/// Usage: <c>swing [holdSeconds]</c> — clicks the primary attack (the swing commits on the press) and
	/// holds the button for <c>holdSeconds</c>, so the windup → swing can be filmed from the editor, which
	/// cannot press keys. Held past the class windup (e.g. <c>swing 0.7</c>) the swing turns heavy. A second <c>swing</c>
	/// during a swing is a fresh click (GameInput.Simulate restarts the press). Tools that swing on Attack1 (pickaxe, hoe)
	/// take it too.
	/// </summary>
	/// <summary>The host logs each swing's swept path and the visible weapon's path, frame by frame (<c>[SwingPath]</c>,
	/// PlayerCombat.SwingPathWatch.cs).</summary>
	public static bool SwingPathWatch => DevToolsSettings.Remote?.SwingPathWatch ?? _swingPathWatch;

	static bool _swingPathWatch;

	internal static bool LocalSwingPathWatch => _swingPathWatch;

	/// <summary>Usage: <c>swing_path_watch [0|1]</c> — toggle the <c>[SwingPath]</c> log: every swing's damage sweep and visible
	/// weapon tip in the pawn's level frame (height above the feet against azimuth), the aim pitch, and their gap.</summary>
	[ConCmd( "swing_path_watch" )]
	public static void ConCmdSwingPathWatch( int on = -1 )
	{
		HostSet( ref _swingPathWatch, on < 0 ? !SwingPathWatch : on != 0, "swing_path_watch" );
		Log.Info( $"[Hacks] swing_path_watch: {(SwingPathWatch ? "on" : "off")}." );
	}

	[ConCmd( "swing" )]
	public static void ConCmdSwing( float holdSeconds = 0.15f )
	{
		GameInput.Simulate( "Attack1", Math.Clamp( holdSeconds, 0.02f, 3f ) );
		Log.Info( $"[Hacks] swing: holding attack for {holdSeconds:0.##}s." );
	}

	/// <summary>
	/// Usage: <c>jump_press</c> — press Jump for a moment as the key would, so an airborne ledge grab /
	/// air hop / wingsuit deploy can be driven from the editor (which cannot press keys).
	/// </summary>
	[ConCmd( "jump_press" )]
	public static void ConCmdJumpPress()
	{
		GameInput.Simulate( "Jump", 0.05f );
		Log.Info( "[Hacks] jump_press: pressing jump once." );
	}

	/// <summary>
	/// Usage: <c>swing_dir L|R|U</c> — sets the local pawn's attack side as mouse movement would (Left / Right swing or the
	/// Up overhead), so a filmed or scripted <c>swing</c> can pick its direction from the editor. Mouse movement overrides it.
	/// </summary>
	/// <summary>Usage: <c>wingsuit_test [meters]</c> — lift the local pawn and open the wingsuit (no gear needed).</summary>
	[ConCmd( "wingsuit_test" )]
	public static void ConCmdWingsuitTest( float meters = 80f )
	{
		var movement = FindLocalPawnVitals()?.Components.Get<PlayerMovement>();
		if ( movement is null )
		{
			Log.Warning( "[Hacks] wingsuit_test: no local pawn." );
			return;
		}

		if ( !movement.TestLiftForWingsuit( meters ) )
		{
			Log.Warning( "[Hacks] wingsuit_test: not the movement driver." );
			return;
		}

		_ = DeployWingsuitWhenAirborne( movement, meters );
	}

	static async System.Threading.Tasks.Task DeployWingsuitWhenAirborne( PlayerMovement movement, float meters )
	{
		// The controller keeps its old ground contact for a tick after the lift - the first glide tick would stow.
		await GameTask.DelaySeconds( 0.2f );
		if ( !movement.IsValid() )
			return;

		Log.Info( movement.TestDeployWingsuit()
			? $"[Hacks] wingsuit_test: gliding from {meters:0} m up."
			: "[Hacks] wingsuit_test: the suit did not open." );
	}

	[ConCmd( "swing_dir" )]
	public static void ConCmdSwingDir( string side = "R" )
	{
		var want = (side ?? "R").Trim().ToUpperInvariant() switch
		{
			"L" => MeleeAttackTypes.Left,
			"U" => MeleeAttackTypes.Forward,
			_ => MeleeAttackTypes.Right,
		};
		var combat = FindLocalPawnVitals()?.Components.Get<PlayerCombat>();
		if ( combat is null )
		{
			Log.Warning( "[Hacks] swing_dir: no local pawn." );
			return;
		}

		foreach ( var dir in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
		{
			// U is the cursor's up side whatever the weapon makes of it (a dagger, spear or fist thrusts there)
			if ( want == MeleeAttackTypes.Forward ? dir != SwingDirs.Up : combat.ResolveAttackTypeFromCursorDir( dir ) != want )
				continue;
			combat.TestSetLiveSwingDir( dir );
			Log.Info( $"[Hacks] swing_dir: next swing {side} (cursor {SwingDirs.Letter( dir )})." );
			return;
		}

		Log.Warning( $"[Hacks] swing_dir: no cursor side gives a {side} attack with this weapon." );
	}

	/// <summary>Usage: <c>sneak [holdSeconds]</c> — holds the crouch / sneak action as a key would (taming offers, sneak footsteps).</summary>
	[ConCmd( "sneak" )]
	public static void ConCmdSneak( float holdSeconds = 5f )
	{
		GameInput.Simulate( "Duck", Math.Clamp( holdSeconds, 0.1f, 120f ) );
		Log.Info( $"[Hacks] sneak: holding crouch for {holdSeconds:0.##}s." );
	}

	static string _simulatedHoldAction;

	/// <summary>
	/// Usage: <c>input_hold &lt;action&gt; [seconds]</c> - hold any action (Forward, Left, Run ...) as its key would, so
	/// wingsuit steering / thrust can be driven from the editor; a new hold replaces the old one, <c>input_hold none</c> lets go.
	/// </summary>
	[ConCmd( "input_hold" )]
	public static void ConCmdInputHold( string action = "none", float seconds = 5f )
	{
		var none = string.IsNullOrWhiteSpace( action ) || action.Equals( "none", StringComparison.OrdinalIgnoreCase );
		GameInput.StopSimulating( _simulatedHoldAction );
		_simulatedHoldAction = none ? null : action.Trim();
		if ( !none )
			GameInput.Simulate( _simulatedHoldAction, Math.Clamp( seconds, 0.1f, 120f ) );
		Log.Info( none ? "[Hacks] input_hold: released." : $"[Hacks] input_hold: holding {_simulatedHoldAction} for {seconds:0.##}s." );
	}

	static PlayerVitals FindLocalPawnVitals()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return null;

		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is not null && vitals.IsLocalInputOwnedPawn() )
				return vitals;
		}

		return null;
	}

	/// <summary>Prints every hack flag and its current value.</summary>
	[ConCmd( "hacks" )]
	public static void ConCmdList()
	{
		var sb = new StringBuilder();
		sb.AppendLine( "[Hacks]" );
		sb.Append( "  allCrafting  " ).AppendLine( AllCrafting ? "true" : "false" );
		sb.Append( "  freeAugments " ).AppendLine( FreeAugments ? "true" : "false" );
		sb.Append( "  thermalView  " ).AppendLine( ThermalView ? "true" : "false" );
		sb.Append( "  augments_all " ).AppendLine( AllAugments ? "1" : "0" );
		sb.Append( "  devSupply    " ).AppendLine( DevSupply ? "true" : "false" );
		sb.Append( "  " ).AppendLine( CombatFeelSummary() );
		sb.AppendLine( "  devSupplyOpen  open / close the dev supply (key X; needs devSupply true)" );
		sb.AppendLine( "  status <id> <seconds>  apply a buff / debuff (status clear)" );
		sb.AppendLine( "  spawnPatrolBot  host: drop a robot patrol unit in front of you" );
		sb.AppendLine( "  spawnHowler     host: drop a Howler (hooded feral scout) in front of you" );
		sb.AppendLine( "  spawnRager      host: drop a Rager (war-painted feral brute) in front of you" );
		sb.AppendLine( "  spawnFeral <n>  host: drop a draft: slinger, slasher, spitter, mangler, welder or hauler" );
		sb.AppendLine( "  give <resourceId> [amount]  host: put an item in your hotbar / inventory" );
		sb.AppendLine( "  equip <resourceId>  host: give one into hotbar slot 1 and hold it" );
		sb.AppendLine( "  swing [holdSeconds]  click the primary attack; held to the heavy windup (0.9) = heavy, let go sooner = charged light" );
		Log.Info( sb.ToString() );
	}

	static bool TryParseBool( string text, out bool value )
	{
		value = false;
		if ( string.IsNullOrWhiteSpace( text ) )
			return false;

		switch ( text.Trim().ToLowerInvariant() )
		{
			case "1":
			case "true":
			case "on":
			case "yes":
				value = true;
				return true;
			case "0":
			case "false":
			case "off":
			case "no":
				value = false;
				return true;
			default:
				return false;
		}
	}
}
