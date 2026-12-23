using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// What this machine's player knows (Mark 2026-11-30): every item they have ever had in their inventory, hotbar or
/// equipment, the recipes / groups awarded to them, and the recipes already announced by the unlock popup. Saved under
/// <c>FileSystem.Data/2Tgames/players/&lt;steamid&gt;/recipes.json</c> beside the quests and written through on change
/// (player-scoped, scene-independent, the same as <see cref="QuestTracker"/>).
/// <para>
/// A recipe (crafting recipe, build piece or augment id) is known when it is a default, it was awarded, or a group
/// holding it was discovered (<see cref="RecipeDiscoveryCatalog"/>). Menus list known recipes, or all of them with
/// Settings → Dev tools → Show all recipes (<see cref="DevToolsSettings.ShowAllRecipes"/>).
/// </para>
/// <para>
/// API for quests / achievements / the cultivator: <see cref="HasHadItem"/>, <see cref="ItemsHad"/>,
/// <see cref="ItemFirstHad"/>, <see cref="IsKnown"/>, <see cref="Award"/> (a recipe or a group id). On the host,
/// <see cref="PlayerCrafting.HostAwardRecipe"/> reaches a remote player's machine. Items are fed by the owner's
/// <c>PlayerCrafting.Recipes.cs</c> on every inventory / hotbar / equipment change.
/// </para>
/// </summary>
public static class RecipeKnowledge
{
	public const string FileName = "recipes.json";
	const int CurrentFileVersion = 1;

	/// <summary>
	/// Everything loaded for one player, in one game-type object: a hotload hands back bare BCL collection statics empty
	/// while a string beside them survives (<see cref="RecipeIdSet"/> has the measurement), which made the store think it was
	/// loaded with empty sets. Kept together, the key and the sets survive or reset as one, and a reset reloads from disk.
	/// </summary>
	sealed class State
	{
		public string Key;
		/// <summary>No file existed: the first inventory scan records what the player carries without a popup per recipe.</summary>
		public bool QuietFirstScan;
		public readonly RecipeIdSet ItemsHad = new();
		public readonly RecipeIdSet Awarded = new();
		public readonly RecipeIdSet Announced = new();
	}

	static State _state;
	static RecipeIdSet _itemsHad => _state.ItemsHad;
	static RecipeIdSet _awarded => _state.Awarded;
	static RecipeIdSet _announced => _state.Announced;
	static string _loadedKey => _state?.Key;
	static int _version;

	/// <summary>A recipe became known on this machine (fires once per recipe, ever — the unlock popup listens).</summary>
	public static event Action<string> RecipeUnlocked;

	/// <summary>An item entered this player's history for the first time.</summary>
	public static event Action<string> ItemFirstHad;

	/// <summary>Anything changed (items, awards, the show-all switch): menus re-filter, the pawn re-reports to the host.</summary>
	public static event Action Changed;

	/// <summary>Bumps on every change of what is listed — menus fold it into their rebuild version.</summary>
	public static int ListVersion
	{
		get
		{
			EnsureLoaded();
			RecipeDiscoveryCatalog.EnsureLoaded();
			return _version ^ (RecipeDiscoveryCatalog.ContentVersion << 12) ^ (ShowAll ? 1 << 30 : 0)
				^ (DevToolsSettings.LegacyWeapons ? 1 << 29 : 0);
		}
	}

	/// <summary>Dev: list every recipe whether known or not (this machine).</summary>
	public static bool ShowAll => DevToolsSettings.ShowAllRecipes;

	public static IReadOnlyCollection<string> ItemsHad { get { EnsureLoaded(); return _itemsHad.Ids; } }

	public static IReadOnlyCollection<string> Awarded { get { EnsureLoaded(); return _awarded.Ids; } }

	public static bool HasHadItem( string itemId )
	{
		EnsureLoaded();
		return !string.IsNullOrWhiteSpace( itemId ) && _itemsHad.Contains( ResourceCatalog.BaseId( itemId ) );
	}

	/// <summary>
	/// Should a menu list <paramref name="recipeId"/>: known, or the dev switch shows everything. A legacy weapon is never
	/// listed while Dev tools → Legacy weapons is off (<see cref="CraftingRecipeCatalog.IsLegacyHidden"/>), known or not.
	/// </summary>
	public static bool IsListed( string recipeId ) => (ShowAll || IsKnown( recipeId )) && !CraftingRecipeCatalog.IsLegacyHidden( recipeId )
		&& !AugmentCatalog.IsHidden( recipeId );

	public static bool IsKnown( string recipeId )
	{
		if ( string.IsNullOrWhiteSpace( recipeId ) )
			return false;

		EnsureLoaded();
		if ( RecipeDiscoveryCatalog.IsDefault( recipeId ) || _awarded.Contains( recipeId ) )
			return true;

		var groups = RecipeDiscoveryCatalog.GroupsHolding( recipeId );
		for ( var i = 0; i < groups.Count; i++ )
		{
			if ( IsGroupDiscovered( groups[i] ) )
				return true;
		}

		return false;
	}

	public static bool IsGroupDiscovered( RecipeDiscoveryCatalog.Group group )
	{
		if ( group is null )
			return false;

		EnsureLoaded();
		if ( _awarded.Contains( group.Id ) )
			return true;

		for ( var i = 0; i < group.FoundAny.Count; i++ )
		{
			if ( _itemsHad.Contains( group.FoundAny[i] ) )
				return true;
		}

		return false;
	}

	/// <summary>Every recipe id known right now (defaults, awards, discovered groups) — the pawn reports this to the host.</summary>
	public static List<string> CollectKnown()
	{
		EnsureLoaded();
		var known = new HashSet<string>( RecipeDiscoveryCatalog.Defaults, StringComparer.OrdinalIgnoreCase );
		foreach ( var id in _awarded.Ids )
		{
			if ( RecipeDiscoveryCatalog.TryGetGroup( id, out var awardedGroup ) )
				known.UnionWith( awardedGroup.Recipes );
			else
				known.Add( id );
		}

		foreach ( var group in RecipeDiscoveryCatalog.Groups )
		{
			if ( IsGroupDiscovered( group ) )
				known.UnionWith( group.Recipes );
		}

		known.Remove( string.Empty );
		return known.ToList();
	}

	/// <summary>
	/// Owner: these items are in the player's hands right now (an inventory / hotbar / equipment scan). New ones join the
	/// history; any recipe that reveals is announced.
	/// </summary>
	public static void RecordItems( IEnumerable<string> itemIds )
	{
		if ( itemIds is null )
			return;

		EnsureLoaded();
		List<string> added = null;
		foreach ( var raw in itemIds )
		{
			if ( string.IsNullOrWhiteSpace( raw ) )
				continue;

			var id = ResourceCatalog.BaseId( raw );
			if ( string.IsNullOrWhiteSpace( id ) || !_itemsHad.Add( id ) )
				continue;

			(added ??= new List<string>()).Add( id );
		}

		var quiet = _state.QuietFirstScan;
		_state.QuietFirstScan = false;
		if ( added is null && !quiet )
			return;

		if ( added is not null )
		{
			foreach ( var id in added )
				ItemFirstHad?.Invoke( id );
		}

		// The first scan of a new player writes the file even with empty hands, so the next session is not "new" again.
		AnnounceNew( quiet );
		CommitChange();
	}

	/// <summary>
	/// The backdoor quests and achievements use: award one recipe, or a whole group by its id. Runs on the player's own
	/// machine (quests are client-local); the host reaches a remote player with <see cref="PlayerCrafting.HostAwardRecipe"/>.
	/// Returns false when the id names nothing or was already awarded.
	/// </summary>
	public static bool Award( string recipeOrGroupId )
	{
		if ( string.IsNullOrWhiteSpace( recipeOrGroupId ) )
			return false;

		EnsureLoaded();
		var id = recipeOrGroupId.Trim();
		if ( !RecipeDiscoveryCatalog.TryGetGroup( id, out _ ) && !RecipeExists( id ) )
		{
			Log.Warning( $"[Recipes] award: '{id}' is no recipe, build piece, augment or discovery group." );
			return false;
		}

		if ( !_awarded.Add( id ) )
			return false;

		AnnounceNew( quiet: false );
		CommitChange();
		return true;
	}

	/// <summary>Undo an award (testing). Recipes known another way stay known.</summary>
	public static bool Revoke( string recipeOrGroupId )
	{
		EnsureLoaded();
		if ( string.IsNullOrWhiteSpace( recipeOrGroupId ) || !_awarded.Remove( recipeOrGroupId.Trim() ) )
			return false;

		CommitChange( replaceFile: true );
		return true;
	}

	/// <summary>Wipe items had, awards and announcements for this player (testing: a fresh character's view).</summary>
	public static void ResetAll()
	{
		EnsureLoaded();
		_itemsHad.Clear();
		_awarded.Clear();
		_announced.Clear();
		_announced.AddAll( RecipeDiscoveryCatalog.Defaults );
		CommitChange( replaceFile: true );
	}

	/// <summary>Display name of a recipe id in any of the three catalogs (falls back to the id).</summary>
	public static string DisplayName( string recipeId )
	{
		if ( CraftingRecipeCatalog.Get( recipeId ) is { } recipe && !string.IsNullOrWhiteSpace( recipe.DisplayName ) )
			return recipe.DisplayName;
		if ( BuildPieceCatalog.TryGet( recipeId, out var piece ) && !string.IsNullOrWhiteSpace( piece.DisplayName ) )
			return piece.DisplayName;
		if ( AugmentCatalog.TryGet( recipeId, out var augment ) && !string.IsNullOrWhiteSpace( augment.DisplayName ) )
			return augment.DisplayName;
		return recipeId ?? string.Empty;
	}

	/// <summary>Where the recipe is made, for the popup's small line: "Inventory · Workbench", "Build Hammer", "Augment Station".</summary>
	public static string LocationText( string recipeId )
	{
		if ( CraftingRecipeCatalog.Get( recipeId ) is { } recipe )
		{
			var stations = recipe.Stations is { Count: > 0 }
				? recipe.Stations
				: new List<string> { recipe.RequiresStation ? recipe.RequiredStation : Workbench.StationId };
			return string.Join( " · ", stations.Where( s => !string.IsNullOrWhiteSpace( s ) ).Select( StationTitle ) );
		}

		if ( BuildPieceCatalog.TryGet( recipeId, out _ ) )
			return "Build Hammer";
		if ( AugmentCatalog.TryGet( recipeId, out _ ) )
			return "Augment Station";
		return string.Empty;
	}

	static string StationTitle( string stationId ) => stationId.ToLowerInvariant() switch
	{
		PlayerCrafting.InventoryStationId => "Inventory",
		Workbench.StationId => "Workbench",
		Campfire.StationId => "Campfire",
		CraftingSlotStation.DryingRackId => "Drying Rack",
		CraftingSlotStation.RoastingSpitId => "Roasting Spit",
		Furnace.StationId => "Furnace",
		_ => string.Join( " ", stationId.Split( '_', StringSplitOptions.RemoveEmptyEntries )
			.Select( w => char.ToUpperInvariant( w[0] ) + w[1..] ) ),
	};

	static bool RecipeExists( string id ) =>
		CraftingRecipeCatalog.Get( id ) is not null || BuildPieceCatalog.TryGet( id, out _ ) || AugmentCatalog.TryGet( id, out _ );

	/// <summary>Hidden build pieces (camp huts) and disabled crafting recipes never announce or list; nor does a legacy weapon
	/// while its dev switch is off.</summary>
	static bool IsAnnounceable( string id ) =>
		BuildPieceCatalog.TryGet( id, out var piece ) ? !piece.Hidden
			: RecipeExists( id ) && !CraftingRecipeCatalog.IsDisabled( id ) && !CraftingRecipeCatalog.IsLegacyHidden( id )
			  && !AugmentCatalog.IsHidden( id );

	static void AnnounceNew( bool quiet )
	{
		foreach ( var id in CollectKnown() )
		{
			if ( !_announced.Add( id ) )
				continue;
			if ( !quiet && IsAnnounceable( id ) )
				RecipeUnlocked?.Invoke( id );
		}
	}

	/// <summary>The show-all switch changed: menus re-filter.</summary>
	internal static void NotifyListChanged()
	{
		_version++;
		Changed?.Invoke();
	}

	/// <param name="replaceFile">Only a revoke / reset may shrink the file; every other save merges the file in first.</param>
	static void CommitChange( bool replaceFile = false )
	{
		_version++;
		Save( replaceFile );
		Changed?.Invoke();
	}

	// ── persistence ──────────────────────────────────────────────────────────────────────────

	/// <summary>Drops the loaded file so the next read loads the player folder again (the test character switch calls this).</summary>
	public static void Invalidate()
	{
		_state = null;
		_version++;
	}

	static void EnsureLoaded()
	{
		var key = QuestTracker.PlayerKey;
		if ( _state is not null && string.Equals( _state.Key, key, StringComparison.Ordinal ) )
			return;

		_state = new State { Key = key };
		_version++;

		var path = FilePath( key );
		try
		{
			if ( FileSystem.Data.FileExists( path )
			     && JsonSerializer.Deserialize<KnowledgeFile>( FileSystem.Data.ReadAllText( path ), JsonOptions ) is { } file )
			{
				_itemsHad.AddAll( file.ItemsHad );
				_awarded.AddAll( file.Awarded );
				_announced.AddAll( file.Announced );
				// A default added after this save was made (the standing torch, 2026-12-17) is known from the start like the
				// rest, so it must never pop up later as a fresh unlock when something else (a quest's recipe award) announces.
				_announced.AddAll( RecipeDiscoveryCatalog.Defaults );
				return;
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Recipes] Failed to load '{path}': {ex.Message}" );
		}

		// A new player (or the first run of this system): defaults need no popup, and neither does whatever the
		// player already carries at the first scan.
		_announced.AddAll( RecipeDiscoveryCatalog.Defaults );
		_state.QuietFirstScan = true;
	}

	static string FilePath( string key ) => $"{QuestSaveStore.GetPlayerFolder( key )}/{FileName}";

	static void Save( bool replaceFile )
	{
		if ( _loadedKey is null )
			return;

		var path = FilePath( _loadedKey );
		try
		{
			// The sets only grow outside a revoke / reset, so merging what is on disk first means nothing in memory
			// (a hotload, a stale reload) can ever erase the player's history. One read per real change.
			if ( !replaceFile && FileSystem.Data.FileExists( path )
			     && JsonSerializer.Deserialize<KnowledgeFile>( FileSystem.Data.ReadAllText( path ), JsonOptions ) is { } onDisk )
			{
				_itemsHad.AddAll( onDisk.ItemsHad );
				_awarded.AddAll( onDisk.Awarded );
				_announced.AddAll( onDisk.Announced );
			}

			FileSystem.Data.CreateDirectory( QuestSaveStore.GetPlayerFolder( _loadedKey ) );
			var file = new KnowledgeFile
			{
				Version = CurrentFileVersion,
				PlayerKey = QuestSaveStore.SanitizeKey( _loadedKey ),
				UpdatedUtc = DateTime.UtcNow.ToString( "o" ),
				ItemsHad = _itemsHad.Ids.OrderBy( s => s, StringComparer.OrdinalIgnoreCase ).ToList(),
				Awarded = _awarded.Ids.OrderBy( s => s, StringComparer.OrdinalIgnoreCase ).ToList(),
				Announced = _announced.Ids.OrderBy( s => s, StringComparer.OrdinalIgnoreCase ).ToList(),
			};
			FileSystem.Data.WriteAllText( path, JsonSerializer.Serialize( file, JsonOptions ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Recipes] Failed to save '{path}': {ex.Message}" );
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = true,
	};

	sealed class KnowledgeFile
	{
		public int Version { get; set; }
		public string PlayerKey { get; set; } = string.Empty;
		public string UpdatedUtc { get; set; } = string.Empty;
		public List<string> ItemsHad { get; set; } = new();
		public List<string> Awarded { get; set; } = new();
		public List<string> Announced { get; set; } = new();
	}

	// ── console ──────────────────────────────────────────────────────────────────────────────

	/// <summary><c>recipe_award &lt;recipe or group id&gt;</c>: the quest / achievement backdoor by hand.</summary>
	[ConCmd( "recipe_award" )]
	public static void ConCmdAward( string id )
	{
		if ( string.IsNullOrWhiteSpace( id ) )
		{
			Log.Info( "[Recipes] recipe_award <recipe, build piece, augment or group id>" );
			return;
		}

		Log.Info( Award( id ) ? $"[Recipes] awarded '{id}'." : $"[Recipes] '{id}' not awarded (unknown id, or already awarded)." );
	}

	/// <summary><c>recipe_revoke &lt;id&gt;</c> undoes an award; <c>recipe_revoke all</c> wipes items had and awards.</summary>
	[ConCmd( "recipe_revoke" )]
	public static void ConCmdRevoke( string id )
	{
		if ( string.Equals( id?.Trim(), "all", StringComparison.OrdinalIgnoreCase ) )
		{
			ResetAll();
			Log.Info( "[Recipes] item history, awards and announcements wiped for this player." );
			return;
		}

		Log.Info( Revoke( id ) ? $"[Recipes] revoked '{id}'." : $"[Recipes] '{id}' was not awarded." );
	}

	/// <summary><c>recipes</c>: groups found / not found, awards, item history size, and ids the JSON names that exist nowhere.</summary>
	[ConCmd( "recipes" )]
	public static void ConCmdStatus()
	{
		EnsureLoaded();
		var sb = new StringBuilder();
		sb.AppendLine( $"[Recipes] player '{_loadedKey}' — {FilePath( _loadedKey )}; show all: {(ShowAll ? "ON" : "OFF")}" );
		sb.AppendLine( $"  defaults: {string.Join( ", ", RecipeDiscoveryCatalog.Defaults )}" );
		foreach ( var group in RecipeDiscoveryCatalog.Groups )
		{
			var trigger = group.FoundAny.FirstOrDefault( id => _itemsHad.Contains( id ) );
			var state = _awarded.Contains( group.Id ) ? "AWARDED" : trigger is not null ? $"found ({trigger})" : "-";
			sb.AppendLine( $"  {group.Id,-18} {state,-32} {group.Recipes.Count} recipes" );
		}

		sb.AppendLine( $"  awarded: {(_awarded.Count == 0 ? "none" : string.Join( ", ", _awarded.Ids ))}" );
		sb.AppendLine( $"  items had: {_itemsHad.Count}; known recipes: {CollectKnown().Count}" );

		var missing = RecipeDiscoveryCatalog.Defaults
			.Concat( RecipeDiscoveryCatalog.Groups.SelectMany( g => g.Recipes ) )
			.Where( id => !RecipeExists( id ) ).Distinct().ToList();
		if ( missing.Count > 0 )
			sb.AppendLine( $"  NOT IN ANY CATALOG: {string.Join( ", ", missing )}" );

		var unlisted = CraftingRecipeCatalog.All.Select( r => r.Id )
			.Concat( BuildPieceCatalog.All.Where( p => !p.Hidden ).Select( p => p.Id ) )
			.Concat( AugmentCatalog.All.Select( a => a.Id ) )
			.Where( id => !string.IsNullOrWhiteSpace( id ) && !RecipeDiscoveryCatalog.IsDefault( id ) && RecipeDiscoveryCatalog.GroupsHolding( id ).Count == 0 )
			.ToList();
		sb.AppendLine( unlisted.Count > 0 ? $"  award-only (in no group): {string.Join( ", ", unlisted )}" : "  every recipe sits in a group or the defaults." );
		Log.Info( sb.ToString() );
	}
}
