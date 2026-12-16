using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Game;

namespace Survival;

/// <summary>Persisted world recipe — seed + generation settings. Deltas added later.</summary>
public sealed class WorldSaveRecipe
{
	public string GameVersion { get; set; } = GameBuildLabel.Display;
	public string WorldName { get; set; } = "DefaultWorld";
	/// <summary>
	/// The save's permanent game ID: made when the world is created, kept through renames, new for a copy. Player-side
	/// data that belongs to one world (map pins) is filed under it, so a rename never orphans it. Blank in older saves
	/// until their next write (<see cref="WorldSaveIO.WriteRecipe"/> fills it).
	/// </summary>
	public string WorldId { get; set; } = "";
	public int WorldSeed { get; set; } = 1337;
	public float WorldDiameterMeters { get; set; } = 40000f;
	public float OceanRingWidthMeters { get; set; } = 2500f;
	public float MaxTerrainHeightMeters { get; set; } = 700f;
	public float ChunkSizeMeters { get; set; } = 512f;
	public float BiomePreviewMetersPerPixel { get; set; } = 10f;
	public string FirstGeneratedUtc { get; set; } = "";
	public string LastLoadedUtc { get; set; } = "";
	/// <summary>In-world calendar day. Starts at 1; increments each dawn.</summary>
	public int DayNumber { get; set; } = 1;
	/// <summary>Real minutes between autosaves of this save (0 = only when quitting); set on the main menu's Load page (<see cref="WorldSaveSlots"/>). Older recipes read the default.</summary>
	public float AutosaveMinutes { get; set; } = WorldSaveSlots.DefaultAutosaveMinutes;
	/// <summary>How many autosave files this save keeps; the oldest goes when one more is written.</summary>
	public int AutosavesKept { get; set; } = WorldSaveSlots.DefaultAutosavesKept;
	/// <summary>
	/// Joiners must type <see cref="JoinPassword"/> before the host sends them anything of this world (WorldPlayerSpawn.Password.cs).
	/// Set on the main menu each time the world is launched (Load / Create). Host-side only: never sent to a client, never logged.
	/// </summary>
	public bool JoinPasswordProtected { get; set; }
	/// <summary>The join password exactly as the host typed it (plaintext; case, spaces and symbols matter). Kept while protection is off so it is prefilled next launch.</summary>
	public string JoinPassword { get; set; } = "";
	/// <summary>
	/// Multiplayer: only people invited through Steam can join (Private); false = Steam friends can join (Mark 2026-12-15: "Maybe
	/// it's a setting when you host, private, steam friends allowed to join"; new worlds start on Steam friends). Set on the main
	/// menu's Multiplayer Load / Create pages; read when the lobby opens (MultiplayerLobby).
	/// </summary>
	public bool JoinPrivate { get; set; }
	/// <summary>
	/// Who can join "Only me" (Mark 2026-12-16, main menu: Single player / Multiplayer gave way to a world's Who can join): the
	/// world loads offline and no lobby opens. Wins over <see cref="JoinPrivate"/>. Older saves have none (Steam friends).
	/// </summary>
	public bool JoinOnlyMe { get; set; }
	/// <summary>
	/// A Steam friends world kept off the Join game list (Mark 2026-12-16: "I want hosts to have the option to hide from server
	/// browser manually"): its lobby is hidden and friends-only, so friends join through Steam (the friends list or an invite).
	/// </summary>
	public bool JoinHidden { get; set; }
	/// <summary>
	/// "This world only" (Mark 2026-12-16, Game doc: "a flag on the world save that makes it so that they need to make a new
	/// character to join that world for the first time and that character cannot join any other worlds"): a lock id (a GUID
	/// string, made once when the host turns it on) that a character must carry to start or join this world
	/// (<see cref="CharacterWorldLock"/>). Empty = any character. Its own id, not <see cref="WorldId"/>: turning the setting off
	/// and on again starts a new lock. A copy of the world gets a new one. Older saves have none (any character).
	/// </summary>
	public string CharacterLockId { get; set; } = "";
	public TerrainPreviewSettings PreviewSettings { get; set; } = new();

	[JsonIgnore]
	public static JsonSerializerOptions JsonOptions { get; } = new()
	{
		WriteIndented = true,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
	};
}

/// <summary>A world's Who can join (main menu, Mark 2026-12-16): Only me = single player, Steam friends, or Private (Steam invites only).</summary>
public enum WorldJoinAccess
{
	OnlyMe,
	SteamFriends,
	Private,
}

public sealed class WorldSaveEntry
{
	public string WorldName { get; init; }
	public int WorldSeed { get; init; }
	public string FirstGeneratedUtc { get; init; } = "";
	public string LastLoadedUtc { get; init; } = "";
}

/// <summary>Reads/writes world folders under <c>WorldSaves/</c> via <see cref="FileSystem.Data"/>.</summary>
public static class WorldSaveIO
{
	const string SaveRootFolderName = "WorldSaves";
	const string RecipeFileName = "world.json";
	const string SeedFileName = "seed.txt";
	const string BiomeMapFileName = "biome_map.png";
	const string BiomeMapStampFileName = "biome_map.json";
	const string IndexFileName = "worlds.index";

	public static string GetRecipeRelativePath( string worldName )
		=> $"{GetWorldFolder( worldName )}/{RecipeFileName}";

	public static string GetSeedRelativePath( string worldName )
		=> $"{GetWorldFolder( worldName )}/{SeedFileName}";

	public static string GetBiomeMapRelativePath( string worldName )
		=> $"{GetWorldFolder( worldName )}/{BiomeMapFileName}";

	public static string GetWorldFolder( string worldName )
		=> $"{SaveRootFolderName}/{SanitizeWorldName( worldName )}";

	public static void EnsureWorldDirectory( string worldName )
		=> FileSystem.Data.CreateDirectory( GetWorldFolder( worldName ) );

	/// <summary>
	/// terrainTest's world. Its recipe holds the tuned terrain settings (the Terrain Noise Preview tool's Apply To World
	/// Recipe writes here), so a world created from the main menu starts as a copy of it with the chosen seed.
	/// </summary>
	public const string TemplateWorldName = "TestWorld";

	public static void WriteNewWorld( string worldName, int worldSeed )
	{
		var sanitized = SanitizeWorldName( worldName );
		var now = UtcNowString();
		var template = sanitized == TemplateWorldName ? null : TryReadRecipe( TemplateWorldName );
		// No TestWorld recipe (deleted, fresh machine): the latest Generate Preview bundle, as terrainTest itself would fall back to.
		var settings = template?.PreviewSettings?.CloneForGenerate( false )
			?? (TerrainPreviewBundleIO.TryLoadLatestGenerationSettings( out var bundleSettings, out _, out _ ) ? bundleSettings.CloneForGenerate( false ) : null)
			?? new TerrainPreviewSettings();
		settings.WorldSeed = worldSeed;
		var recipe = new WorldSaveRecipe
		{
			WorldName = sanitized,
			WorldId = NewWorldId(),
			WorldSeed = worldSeed,
			FirstGeneratedUtc = now,
			LastLoadedUtc = now,
			DayNumber = 1,
			PreviewSettings = settings,
		};
		recipe.WorldDiameterMeters = settings.WorldDiameterMeters;
		recipe.OceanRingWidthMeters = settings.OceanRingWidthMeters;
		recipe.MaxTerrainHeightMeters = settings.MaxTerrainHeightMeters;
		if ( template is not null )
		{
			recipe.ChunkSizeMeters = template.ChunkSizeMeters;
			recipe.BiomePreviewMetersPerPixel = template.BiomePreviewMetersPerPixel;
		}

		WriteRecipe( recipe );
		WriteSeedText( sanitized, worldSeed );
		RegisterWorldInIndex( sanitized );
	}

	public static void WriteRecipe( WorldSaveRecipe recipe )
	{
		if ( recipe is null || string.IsNullOrWhiteSpace( recipe.WorldName ) )
			return;

		recipe.WorldName = SanitizeWorldName( recipe.WorldName );
		if ( string.IsNullOrWhiteSpace( recipe.WorldId ) )
			recipe.WorldId = NewWorldId();
		recipe.DayNumber = NormalizeDayNumber( recipe.DayNumber );
		var path = GetRecipeRelativePath( recipe.WorldName );
		EnsureWorldDirectory( recipe.WorldName );
		var json = JsonSerializer.Serialize( recipe, WorldSaveRecipe.JsonOptions );
		FileSystem.Data.WriteAllText( path, json );
		WriteSeedText( recipe.WorldName, recipe.WorldSeed );
		RegisterWorldInIndex( recipe.WorldName );
	}

	public static string NewWorldId() => Guid.NewGuid().ToString( "N" );

	/// <summary>Main menu, launching a world: its join password setting (<see cref="WorldSaveRecipe.JoinPasswordProtected"/>). False when it has no world.json.</summary>
	public static bool TryWriteJoinPassword( string worldName, bool protect, string password )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		if ( recipe is null )
			return false;

		recipe.JoinPasswordProtected = protect;
		recipe.JoinPassword = password ?? "";
		WriteRecipe( recipe );
		return true;
	}

	/// <summary>Main menu, launching a Multiplayer world: who can join (<see cref="WorldSaveRecipe.JoinPrivate"/>). False when it has no world.json.</summary>
	public static bool TryWriteJoinPrivate( string worldName, bool isPrivate )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		if ( recipe is null )
			return false;

		recipe.JoinPrivate = isPrivate;
		WriteRecipe( recipe );
		return true;
	}

	/// <summary>Main menu, launching a world: its Who can join (<see cref="WorldJoinAccess"/>), kept in world.json. False when it has no world.json.</summary>
	public static bool TryWriteJoinAccess( string worldName, WorldJoinAccess access )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		if ( recipe is null )
			return false;

		recipe.JoinOnlyMe = access == WorldJoinAccess.OnlyMe;
		recipe.JoinPrivate = access == WorldJoinAccess.Private;
		WriteRecipe( recipe );
		return true;
	}

	/// <summary>Main menu, launching a world: hide it from the Join game list (<see cref="WorldSaveRecipe.JoinHidden"/>). False when it has no world.json.</summary>
	public static bool TryWriteJoinHidden( string worldName, bool hidden )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		if ( recipe is null )
			return false;

		recipe.JoinHidden = hidden;
		WriteRecipe( recipe );
		return true;
	}

	/// <summary>
	/// Main menu, launching a world: its Characters row ("This world only" = <paramref name="thisWorldOnly"/>). Turning it on makes
	/// a lock id once and keeps it (a later launch with it still on keeps the same id, so characters locked to it still qualify);
	/// turning it off clears it. Turning it off frees nobody's character: every character locked to the old id stays locked to it
	/// (and so can no longer start or join any world but this one under that id, which is now gone) until its player runs
	/// <c>character_unlock</c>. False when it has no world.json.
	/// </summary>
	public static bool TryWriteCharacterLock( string worldName, bool thisWorldOnly )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		if ( recipe is null )
			return false;

		var had = recipe.CharacterLockId ?? "";
		if ( thisWorldOnly && had.Length > 0 )
			return true;
		if ( !thisWorldOnly && had.Length == 0 )
			return true;
		recipe.CharacterLockId = thisWorldOnly ? NewWorldId() : "";
		WriteRecipe( recipe );
		Log.Info( thisWorldOnly
			? $"[CharacterLock] '{recipe.WorldName}' is now this world only (new lock {recipe.CharacterLockId})."
			: $"[CharacterLock] '{recipe.WorldName}' takes any character again (lock {had} dropped; characters locked to it stay locked until character_unlock)." );
		return true;
	}

	/// <summary>A world's character lock id ("" = any character, also when it has no world.json).</summary>
	public static string ReadCharacterLockId( string worldName )
	{
		try
		{
			return TryReadRecipe( SanitizeWorldName( worldName ) )?.CharacterLockId ?? "";
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSaveIO] could not read world.json of '{worldName}': {e.Message} - Characters shows Any." );
			return "";
		}
	}

	/// <summary>Whether a world is "this world only" (<see cref="WorldSaveRecipe.CharacterLockId"/> set).</summary>
	public static bool ReadCharacterLocked( string worldName ) => ReadCharacterLockId( worldName ).Length > 0;

	/// <summary>Whether a world hides from the Join game list (false when it has no world.json).</summary>
	public static bool ReadJoinHidden( string worldName )
	{
		try
		{
			return TryReadRecipe( SanitizeWorldName( worldName ) )?.JoinHidden ?? false;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSaveIO] could not read world.json of '{worldName}': {e.Message} - the world shows on the Join game list." );
			return false;
		}
	}

	/// <summary>A world's Who can join for the main menu's prefill (Steam friends when it has no world.json or an older one).</summary>
	public static WorldJoinAccess ReadJoinAccess( string worldName )
	{
		try
		{
			var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
			if ( recipe is null )
				return WorldJoinAccess.SteamFriends;
			return recipe.JoinOnlyMe ? WorldJoinAccess.OnlyMe : recipe.JoinPrivate ? WorldJoinAccess.Private : WorldJoinAccess.SteamFriends;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSaveIO] could not read world.json of '{worldName}': {e.Message} - Who can join shows Steam friends." );
			return WorldJoinAccess.SteamFriends;
		}
	}

	/// <summary>A world's who-can-join setting for the main menu's prefill (false = Steam friends, also when it has no world.json).</summary>
	public static bool ReadJoinPrivate( string worldName )
	{
		try
		{
			return TryReadRecipe( SanitizeWorldName( worldName ) )?.JoinPrivate ?? false;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSaveIO] could not read world.json of '{worldName}': {e.Message} - Who can join shows Steam friends." );
			return false;
		}
	}

	/// <summary>A world's join password setting, for the main menu's prefill and the host's join check (protect false, "" when it has no world.json).</summary>
	public static (bool Protect, string Password) ReadJoinPassword( string worldName )
	{
		try
		{
			var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
			return recipe is null ? (false, "") : (recipe.JoinPasswordProtected, recipe.JoinPassword ?? "");
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldPassword] could not read world.json of '{worldName}': {e.Message} - treated as not password protected." );
			return (false, "");
		}
	}

	/// <summary>The save's game ID, giving an older save one now (written back). Blank when the world has no world.json.</summary>
	public static string GetOrCreateWorldId( string worldName )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		if ( recipe is null )
			return "";
		if ( string.IsNullOrWhiteSpace( recipe.WorldId ) )
			WriteRecipe( recipe );
		return recipe.WorldId;
	}

	/// <summary>Calendar day from <c>world.json</c> (defaults to 1 for missing/legacy saves).</summary>
	public static int GetDayNumber( string worldName )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		return recipe is null ? 1 : NormalizeDayNumber( recipe.DayNumber );
	}

	/// <summary>
	/// Dawn broke — bump <see cref="WorldSaveRecipe.DayNumber"/> and rewrite <c>world.json</c>.
	/// Returns false if there is no recipe yet (nothing to update).
	/// </summary>
	public static bool TryIncrementDayNumber( string worldName, out int newDayNumber )
	{
		newDayNumber = 1;
		var sanitized = SanitizeWorldName( worldName );
		var recipe = TryReadRecipe( sanitized );
		if ( recipe is null )
			return false;

		recipe.DayNumber = NormalizeDayNumber( recipe.DayNumber ) + 1;
		WriteRecipe( recipe );
		newDayNumber = recipe.DayNumber;
		return true;
	}

	/// <summary>World load (<see cref="WorldClockSave"/>): the calendar day the world save holds, written to <c>world.json</c> so the two agree.</summary>
	public static bool TrySetDayNumber( string worldName, int dayNumber )
	{
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		if ( recipe is null )
			return false;

		dayNumber = NormalizeDayNumber( dayNumber );
		if ( recipe.DayNumber == dayNumber )
			return true;

		recipe.DayNumber = dayNumber;
		WriteRecipe( recipe );
		return true;
	}

	public static int NormalizeDayNumber( int dayNumber )
		=> dayNumber < 1 ? 1 : dayNumber;

	public static void TouchLastLoaded( string worldName )
	{
		var sanitized = SanitizeWorldName( worldName );
		var recipe = TryReadRecipe( sanitized );
		if ( recipe is null )
		{
			var seed = TryReadSeed( sanitized );
			WriteNewWorld( sanitized, seed );
			return;
		}

		recipe.LastLoadedUtc = UtcNowString();
		if ( string.IsNullOrWhiteSpace( recipe.FirstGeneratedUtc ) )
			recipe.FirstGeneratedUtc = recipe.LastLoadedUtc;

		WriteRecipe( recipe );
	}

	/// <summary>Which world a saved <c>biome_map.png</c> was baked from — compared against the live settings fingerprint.</summary>
	public sealed class BiomeMapStamp
	{
		public string SettingsFingerprint { get; set; } = "";
		public int WorldSeed { get; set; }
		public int Resolution { get; set; }
		public string GeneratedUtc { get; set; } = "";
	}

	public static string GetBiomeMapStampRelativePath( string worldName )
		=> $"{GetWorldFolder( worldName )}/{BiomeMapStampFileName}";

	public static void WriteBiomeMapPng( string worldName, Bitmap bitmap, BiomeMapStamp stamp )
	{
		if ( string.IsNullOrWhiteSpace( worldName ) || bitmap is null )
			return;

		var path = GetBiomeMapRelativePath( worldName );
		EnsureWorldDirectory( worldName );
		FileSystem.Data.WriteAllBytes( path, bitmap.ToPng() );
		if ( stamp is null )
			return;

		stamp.GeneratedUtc = UtcNowString();
		FileSystem.Data.WriteAllText( GetBiomeMapStampRelativePath( worldName ), JsonSerializer.Serialize( stamp, WorldSaveRecipe.JsonOptions ) );
	}

	/// <summary>Null when there is no PNG, or a PNG without a stamp (baked before stamps existed — treat as stale).</summary>
	public static BiomeMapStamp TryReadBiomeMapStamp( string worldName )
	{
		var path = GetBiomeMapStampRelativePath( worldName );
		if ( !FileSystem.Data.FileExists( path ) )
			return null;

		try
		{
			return JsonSerializer.Deserialize<BiomeMapStamp>( FileSystem.Data.ReadAllText( path ), WorldSaveRecipe.JsonOptions );
		}
		catch
		{
			return null;
		}
	}

	/// <summary>FNV-1a of the raw world.json text, or "" when there is none: the cheapest way to notice the recipe changed on disk.</summary>
	public static string ReadRecipeFileFingerprint( string worldName )
	{
		var path = GetRecipeRelativePath( SanitizeWorldName( worldName ) );
		if ( !FileSystem.Data.FileExists( path ) )
			return "";

		var text = FileSystem.Data.ReadAllText( path );
		ulong hash = 14695981039346656037UL;
		foreach ( var c in text )
		{
			hash ^= c;
			hash *= 1099511628211UL;
		}

		return hash.ToString( "x16" );
	}

	public static WorldSaveRecipe TryReadRecipe( string worldName )
	{
		var path = GetRecipeRelativePath( worldName );
		if ( !FileSystem.Data.FileExists( path ) )
			return null;

		var json = FileSystem.Data.ReadAllText( path );
		if ( string.IsNullOrWhiteSpace( json ) )
			return null;

		return JsonSerializer.Deserialize<WorldSaveRecipe>( json, WorldSaveRecipe.JsonOptions );
	}

	public static WorldSaveEntry TryReadEntry( string worldName )
	{
		var sanitized = SanitizeWorldName( worldName );
		var recipe = TryReadRecipe( sanitized );
		if ( recipe is not null )
		{
			return new WorldSaveEntry
			{
				WorldName = sanitized,
				WorldSeed = recipe.WorldSeed,
				FirstGeneratedUtc = recipe.FirstGeneratedUtc,
				LastLoadedUtc = recipe.LastLoadedUtc,
			};
		}

		if ( !FileSystem.Data.FileExists( GetSeedRelativePath( sanitized ) ) )
			return null;

		return new WorldSaveEntry
		{
			WorldName = sanitized,
			WorldSeed = TryReadSeed( sanitized ),
		};
	}

	public static List<WorldSaveEntry> ListWorldSaves()
	{
		EnsureLegacySavesRegistered();
		var results = new List<WorldSaveEntry>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var name in ReadWorldIndex() )
		{
			if ( !seen.Add( name ) )
				continue;

			var entry = TryReadEntry( name );
			if ( entry is not null )
				results.Add( entry );
		}

		results.Sort( CompareByLastLoaded );
		return results;
	}

	static int CompareByLastLoaded( WorldSaveEntry a, WorldSaveEntry b )
	{
		var aTicks = ParseUtcTicks( a.LastLoadedUtc );
		var bTicks = ParseUtcTicks( b.LastLoadedUtc );
		return bTicks.CompareTo( aTicks );
	}

	static long ParseUtcTicks( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) )
			return 0;

		return DateTime.TryParse( value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed )
			? parsed.Ticks
			: 0;
	}

	static void WriteSeedText( string worldName, int worldSeed )
	{
		EnsureWorldDirectory( worldName );
		FileSystem.Data.WriteAllText( GetSeedRelativePath( worldName ), worldSeed.ToString( CultureInfo.InvariantCulture ) );
	}

	static int TryReadSeed( string worldName )
	{
		var path = GetSeedRelativePath( worldName );
		if ( !FileSystem.Data.FileExists( path ) )
			return 1337;

		var text = FileSystem.Data.ReadAllText( path ).Trim();
		return int.TryParse( text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed )
			? seed
			: 1337;
	}

	static void EnsureLegacySavesRegistered()
	{
		if ( FileSystem.Data.FileExists( GetRecipeRelativePath( "TestWorld" ) ) )
			RegisterWorldInIndex( "TestWorld" );
	}

	static void RegisterWorldInIndex( string worldName )
	{
		var names = ReadWorldIndex();
		if ( names.Contains( worldName, StringComparer.OrdinalIgnoreCase ) )
			return;

		names.Add( worldName );
		WriteWorldIndex( names );
	}

	static List<string> ReadWorldIndex()
	{
		var path = $"{SaveRootFolderName}/{IndexFileName}";
		if ( !FileSystem.Data.FileExists( path ) )
			return new List<string>();

		var lines = FileSystem.Data.ReadAllText( path ).Split( '\n', StringSplitOptions.RemoveEmptyEntries );
		var names = new List<string>( lines.Length );
		foreach ( var line in lines )
		{
			var trimmed = line.Trim();
			if ( !string.IsNullOrWhiteSpace( trimmed ) )
				names.Add( trimmed );
		}

		return names;
	}

	static void WriteWorldIndex( List<string> names )
	{
		FileSystem.Data.CreateDirectory( SaveRootFolderName );
		var text = string.Join( "\n", names );
		FileSystem.Data.WriteAllText( $"{SaveRootFolderName}/{IndexFileName}", text );
	}

	static void RemoveFromIndex( string worldName )
	{
		var names = ReadWorldIndex();
		names.RemoveAll( n => string.Equals( n, worldName, StringComparison.OrdinalIgnoreCase ) );
		WriteWorldIndex( names );
	}

	public static bool WorldExists( string worldName )
	{
		var sanitized = SanitizeWorldName( worldName );
		if ( FileSystem.Data.DirectoryExists( GetWorldFolder( sanitized ) ) )
			return true;

		return FileSystem.Data.FileExists( GetRecipeRelativePath( sanitized ) )
			|| FileSystem.Data.FileExists( GetSeedRelativePath( sanitized ) );
	}

	/// <summary>Menu Delete: the world folder, its index row and every player's pins and position for it.</summary>
	public static bool TryDeleteWorld( string worldName )
	{
		var sanitized = SanitizeWorldName( worldName );
		if ( !WorldExists( sanitized ) )
			return false;

		var recipe = TryReadRecipe( sanitized );
		MapMarkupSaveStore.DeleteForAllPlayers( recipe?.WorldId, recipe is null ? null : MapMarkupSaveStore.LegacyWorldKey( sanitized, recipe.WorldSeed ) );
		PlayerWorldSave.DeleteForAllPlayers( recipe?.WorldId );
		DeleteWorldFiles( sanitized );
		return true;
	}

	/// <summary>The folder + index row only (rename keeps the game ID, so the pins stay).</summary>
	static void DeleteWorldFiles( string sanitized )
	{
		var folder = GetWorldFolder( sanitized );
		if ( FileSystem.Data.DirectoryExists( folder ) )
			FileSystem.Data.DeleteDirectory( folder, true );
		else
		{
			DeleteFileIfExists( GetRecipeRelativePath( sanitized ) );
			DeleteFileIfExists( GetSeedRelativePath( sanitized ) );
			DeleteFileIfExists( GetBiomeMapRelativePath( sanitized ) );
		}

		RemoveFromIndex( sanitized );
	}

	/// <summary>
	/// Scratch worlds (terrainTest): drop what play wrote into the save — voxel digs, the pod serial counter, felled trees, mined rocks and picked bushes, the time of day and weather, player-built bases and vehicles, ground piles, corpse bags, tilled soil and crops, looted generated chests and camp / structure pieces, cleared camps, stasis pods, creatures, raids and bosses, the save files (saves/), every
	/// player's map markup and saved position for this world — and put the calendar back to day 1. The recipe (world.json settings),
	/// seed and biome map stay, so the terrain itself is unchanged.
	/// </summary>
	public static void WipePlayState( string worldName, int worldSeed )
	{
		var folder = GetWorldFolder( worldName );
		DeleteFileIfExists( $"{folder}/{VoxelEditLog.FileName}" );
		DeleteFileIfExists( $"{folder}/{StasisPodSerials.FileName}" );
		DeleteFileIfExists( $"{folder}/{WorldLootSave.LegacyRoomsFileName}" );
		DeleteFileIfExists( $"{folder}/{WorldScatterSave.FileName}" );
		DeleteFileIfExists( $"{folder}/{WorldScatterSave.LegacyRockFileName}" );
		DeleteFileIfExists( $"{folder}/{WorldClockSave.FileName}" );
		DeleteFileIfExists( $"{folder}/{WorldBaseSave.FileName}" );
		DeleteFileIfExists( $"{folder}/{WorldLooseSave.FileName}" );
		DeleteFileIfExists( $"{folder}/{WorldSave.ArchiveFileName}" );
		DeleteFileIfExists( $"{folder}/{WorldSave.ArchiveTempFileName}" );
		var slotFolder = WorldSaveSlots.FolderOf( worldName );
		if ( FileSystem.Data.DirectoryExists( slotFolder ) )
			FileSystem.Data.DeleteDirectory( slotFolder, true );
		var recipe = TryReadRecipe( SanitizeWorldName( worldName ) );
		MapMarkupSaveStore.DeleteForAllPlayers( recipe?.WorldId, MapMarkupSaveStore.LegacyWorldKey( worldName, worldSeed ) );
		PlayerWorldSave.DeleteForAllPlayers( recipe?.WorldId );

		if ( recipe is not null && recipe.DayNumber != 1 )
		{
			recipe.DayNumber = 1;
			WriteRecipe( recipe );
		}
	}

	public static bool TryCopyWorld( string sourceName, string destName, out string sanitizedDest )
	{
		sanitizedDest = SanitizeWorldName( destName );
		var source = SanitizeWorldName( sourceName );
		if ( string.IsNullOrWhiteSpace( source ) || string.IsNullOrWhiteSpace( sanitizedDest ) )
			return false;

		if ( string.Equals( source, sanitizedDest, StringComparison.OrdinalIgnoreCase ) )
			return false;

		if ( !WorldExists( source ) || WorldExists( sanitizedDest ) )
			return false;

		CopyWorldFolder( source, sanitizedDest );

		var recipe = TryReadRecipe( sanitizedDest );
		if ( recipe is not null )
		{
			recipe.WorldName = sanitizedDest;
			recipe.WorldId = NewWorldId();
			// A copy is another world: characters locked to the original are not locked to it (Mark's "this world only")
			if ( !string.IsNullOrEmpty( recipe.CharacterLockId ) )
				recipe.CharacterLockId = NewWorldId();
			WriteRecipe( recipe );
		}
		else
		{
			WriteSeedText( sanitizedDest, TryReadSeed( source ) );
			RegisterWorldInIndex( sanitizedDest );
		}

		return true;
	}

	public static bool TryRenameWorld( string sourceName, string destName, out string sanitizedDest )
	{
		sanitizedDest = SanitizeWorldName( destName );
		var source = SanitizeWorldName( sourceName );
		if ( string.IsNullOrWhiteSpace( source ) || string.IsNullOrWhiteSpace( sanitizedDest ) )
			return false;

		if ( string.Equals( source, sanitizedDest, StringComparison.OrdinalIgnoreCase ) )
			return false;

		if ( !WorldExists( source ) || WorldExists( sanitizedDest ) )
			return false;

		CopyWorldFolder( source, sanitizedDest );

		var recipe = TryReadRecipe( sanitizedDest );
		if ( recipe is not null )
		{
			recipe.WorldName = sanitizedDest;
			WriteRecipe( recipe );
		}
		else
		{
			WriteSeedText( sanitizedDest, TryReadSeed( source ) );
			RegisterWorldInIndex( sanitizedDest );
		}

		DeleteWorldFiles( source );
		return true;
	}

	/// <summary>
	/// Every file of the save (voxel digs, pod serials, save files … not just the recipe) so a copy / rename keeps the world as
	/// played. A save file named after the old save name takes the new one (<see cref="WorldSaveSlots"/>).
	/// </summary>
	static void CopyWorldFolder( string sourceName, string destName )
	{
		EnsureWorldDirectory( destName );
		var sourceFolder = GetWorldFolder( sourceName );
		var destFolder = GetWorldFolder( destName );
		var slotPrefix = $"{WorldSaveSlots.FolderName}/{sourceName}-";
		foreach ( var file in FileSystem.Data.FindFile( sourceFolder, "*", recursive: true ) )
		{
			var relative = file.Replace( '\\', '/' ).TrimStart( '/' );
			var slash = relative.LastIndexOf( '/' );
			if ( slash > 0 )
				FileSystem.Data.CreateDirectory( $"{destFolder}/{relative[..slash]}" );
			var destRelative = relative.StartsWith( slotPrefix, StringComparison.OrdinalIgnoreCase )
				? $"{WorldSaveSlots.FolderName}/{destName}-{relative[slotPrefix.Length..]}"
				: relative;
			CopyFileIfExists( $"{sourceFolder}/{relative}", $"{destFolder}/{destRelative}" );
		}
	}

	static void CopyFileIfExists( string sourcePath, string destPath )
	{
		if ( !FileSystem.Data.FileExists( sourcePath ) )
			return;

		var bytes = FileSystem.Data.ReadAllBytes( sourcePath );
		if ( bytes.Length == 0 )
			return;

		FileSystem.Data.WriteAllBytes( destPath, bytes.ToArray() );
	}

	static void DeleteFileIfExists( string path )
	{
		if ( FileSystem.Data.FileExists( path ) )
			FileSystem.Data.DeleteFile( path );
	}

	static string UtcNowString()
		=> DateTime.UtcNow.ToString( "o", CultureInfo.InvariantCulture );

	public static string SanitizeWorldName( string worldName )
	{
		var trimmed = worldName.Trim();
		foreach ( var c in InvalidFileNameChars )
			trimmed = trimmed.Replace( c, '_' );

		return string.IsNullOrWhiteSpace( trimmed ) ? "DefaultWorld" : trimmed;
	}

	static readonly char[] InvalidFileNameChars =
	{
		'/', '\\', ':', '*', '?', '"', '<', '>', '|',
	};
}
