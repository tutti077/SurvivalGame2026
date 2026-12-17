using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>What kind of save file a <see cref="WorldSave.HostSaveNow"/> also writes: none (only the world's live files), an autosave or a manual save.</summary>
public enum WorldSaveKind
{
	None,
	Autosave,
	Manual,
}

/// <summary>One save file of a world (<c>WorldSaves/&lt;world&gt;/saves/&lt;file&gt;.sav</c>), read from its file name.</summary>
public sealed class WorldSaveSlot
{
	public string FileName { get; init; }
	/// <summary>The save name in the file name (the world's name when the file was written; a renamed world keeps older files' names).</summary>
	public string SaveName { get; init; }
	public bool IsAutosave { get; init; }
	/// <summary>Autosave number (1 to the world's Autosaves Kept, cycling); 0 on a manual save.</summary>
	public int Number { get; init; }
	/// <summary>The player's local time when it was written (from the file name).</summary>
	public DateTime SavedLocal { get; init; }

	/// <summary>What the load menu shows: "Autosave 3 - Dec 7, 2:14 PM" / "Manual save - Dec 7, 2:14 PM".</summary>
	public string Label => IsAutosave
		? $"Autosave {Number} - {WorldSaveSlots.FormatWhen( SavedLocal )}"
		: $"Manual save - {WorldSaveSlots.FormatWhen( SavedLocal )}";
}

/// <summary>
/// Save files of a world (Mark 2026-12-14): every autosave and every manual save is a snapshot of the whole world save in
/// <c>WorldSaves/&lt;world&gt;/saves/</c>, packed like <c>world.sav</c> (<see cref="SaveArchive"/>). A snapshot holds the
/// sections of <c>world.sav</c> (time of day, weather, wind, scatter, bases, vehicles, storage, loose things, generated loot,
/// pods and the pod serial counter) plus the files the game writes live beside it - the voxel edit log and every player's
/// position in this world -
/// and a small <c>slot.json</c>. The world folder's own files stay the live save the game plays from; picking a save file
/// on the main menu copies it over them before the world loads (<see cref="HostRestore"/>, from
/// <see cref="WorldSessionState.HostRestorePendingSlot"/>), and "Continue" loads them as they are (a world from before save
/// files loads the same way).
/// <para>Names: <c>&lt;save name&gt;-&lt;#&gt;-&lt;YYYYMMDD-HHMMSS-mmm&gt;.sav</c> for an autosave (# cycles 1 to the world's
/// Autosaves Kept; after each autosave the oldest autosaves past that count are deleted) and
/// <c>&lt;save name&gt;-manual-&lt;YYYYMMDD-HHMMSS-mmm&gt;.sav</c> for a manual save (never deleted by the game), in the
/// player's local time. The interval and the count are per world, in world.json, set on the main menu's Load page.</para>
/// </summary>
public static class WorldSaveSlots
{
	public const string FolderName = "saves";
	public const string Extension = ".sav";
	public const string ManualTag = "manual";
	const string StampFormat = "yyyyMMdd-HHmmss-fff";

	public const float DefaultAutosaveMinutes = 5f;
	public const int DefaultAutosavesKept = 10;
	public const int MinAutosavesKept = 1;
	public const int MaxAutosavesKept = 30;
	public const float MaxAutosaveMinutes = 120f;

	/// <summary>The steps the menu's Autosave Every buttons walk (0 = only when quitting).</summary>
	public static readonly float[] MinuteSteps = { 0f, 1f, 2f, 3f, 5f, 10f, 15f, 20f, 30f, 45f, 60f };

	/// <summary>The save file's own description (kind, number, save name, times, build).</summary>
	public const string MetaSection = "slot.json";
	/// <summary>The live files beside world.sav, kept whole.</summary>
	public const string VoxelSection = "files/" + VoxelEditLog.FileName;
	/// <summary>The pod serial counter's own file in save files written before it moved into world.sav (loot.json): put back so the load reads it once.</summary>
	public const string PodSerialSection = "files/" + StasisPodSerials.FileName;
	/// <summary>One section per player: <c>players/&lt;player folder&gt;</c> = their <see cref="PlayerWorldSave"/> file for this world.</summary>
	public const string PlayerSectionPrefix = "players/";

	public sealed class SlotMeta
	{
		public string Kind { get; set; } = "";
		public int Number { get; set; }
		public string SaveName { get; set; } = "";
		public string WorldId { get; set; } = "";
		public string SavedLocal { get; set; } = "";
		public string SavedUtc { get; set; } = "";
		public string GameVersion { get; set; } = "";
	}

	public static string FolderOf( string worldName ) => $"{WorldSaveIO.GetWorldFolder( worldName )}/{FolderName}";

	static string PathOf( string worldName, string fileName ) => $"{FolderOf( worldName )}/{fileName}";

	public static string FileNameFor( string saveName, WorldSaveKind kind, int number, DateTime local )
	{
		var tag = kind == WorldSaveKind.Manual ? ManualTag : number.ToString( CultureInfo.InvariantCulture );
		return $"{saveName}-{tag}-{local.ToString( StampFormat, CultureInfo.InvariantCulture )}{Extension}";
	}

	/// <summary>"Dec 7, 2:14 PM" (the year too when it is not this year).</summary>
	public static string FormatWhen( DateTime local )
	{
		var culture = CultureInfo.InvariantCulture;
		var date = local.Year == DateTime.Now.Year ? local.ToString( "MMM d", culture ) : local.ToString( "MMM d, yyyy", culture );
		return $"{date}, {local.ToString( "h:mm tt", culture )}";
	}

	/// <summary>Reads a save file's name back (the save name may itself hold dashes: the number and the stamp are read from the end).</summary>
	public static bool TryParseFileName( string fileName, out WorldSaveSlot slot )
	{
		slot = null;
		if ( string.IsNullOrWhiteSpace( fileName ) || !fileName.EndsWith( Extension, StringComparison.OrdinalIgnoreCase ) )
			return false;

		var stem = fileName[..^Extension.Length];
		// <save>-<tag>-<yyyyMMdd>-<HHmmss>-<fff>
		var parts = stem.Split( '-' );
		if ( parts.Length < 5 )
			return false;

		var stamp = $"{parts[^3]}-{parts[^2]}-{parts[^1]}";
		if ( !DateTime.TryParseExact( stamp, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local ) )
			return false;

		var tag = parts[^4];
		var saveName = string.Join( "-", parts, 0, parts.Length - 4 );
		if ( string.IsNullOrEmpty( saveName ) )
			return false;

		if ( string.Equals( tag, ManualTag, StringComparison.OrdinalIgnoreCase ) )
		{
			slot = new WorldSaveSlot { FileName = fileName, SaveName = saveName, IsAutosave = false, Number = 0, SavedLocal = local };
			return true;
		}

		if ( !int.TryParse( tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number ) || number < 1 )
			return false;

		slot = new WorldSaveSlot { FileName = fileName, SaveName = saveName, IsAutosave = true, Number = number, SavedLocal = local };
		return true;
	}

	/// <summary>Every save file of a world, newest first. Files whose names do not read as a save file are left out.</summary>
	public static List<WorldSaveSlot> List( string worldName )
	{
		var result = new List<WorldSaveSlot>();
		var folder = FolderOf( worldName );
		try
		{
			if ( !FileSystem.Data.DirectoryExists( folder ) )
				return result;
			foreach ( var file in FileSystem.Data.FindFile( folder, "*" + Extension ) )
			{
				var name = file.Replace( '\\', '/' );
				var slash = name.LastIndexOf( '/' );
				if ( slash >= 0 )
					name = name[(slash + 1)..];
				if ( TryParseFileName( name, out var slot ) )
					result.Add( slot );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not list {folder}: {e.Message}" );
		}

		result.Sort( ( a, b ) =>
		{
			var byTime = b.SavedLocal.CompareTo( a.SavedLocal );
			return byTime != 0 ? byTime : string.CompareOrdinal( b.FileName, a.FileName );
		} );
		return result;
	}

	/// <summary>
	/// Which save file <paramref name="which"/> names: blank or "continue" = none (the live files), "latest" = the newest,
	/// a number = that row of <see cref="List"/> (1 = newest), else a file name (with or without .sav).
	/// </summary>
	public static bool TryResolve( string worldName, string which, out WorldSaveSlot slot, out string error )
	{
		slot = null;
		error = null;
		which = which?.Trim() ?? "";
		if ( which.Length == 0 || string.Equals( which, "continue", StringComparison.OrdinalIgnoreCase ) )
			return true;

		var slots = List( worldName );
		if ( string.Equals( which, "latest", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( slots.Count == 0 )
			{
				error = $"world '{worldName}' has no save files";
				return false;
			}
			slot = slots[0];
			return true;
		}

		if ( int.TryParse( which, NumberStyles.Integer, CultureInfo.InvariantCulture, out var row ) )
		{
			if ( row < 1 || row > slots.Count )
			{
				error = $"world '{worldName}' has {slots.Count} save files (row {row} asked)";
				return false;
			}
			slot = slots[row - 1];
			return true;
		}

		var fileName = which.EndsWith( Extension, StringComparison.OrdinalIgnoreCase ) ? which : which + Extension;
		slot = slots.FirstOrDefault( s => string.Equals( s.FileName, fileName, StringComparison.OrdinalIgnoreCase ) );
		if ( slot is null )
			error = $"world '{worldName}' has no save file '{fileName}'";
		return slot is not null;
	}

	// ---- per-world settings (world.json) ----

	/// <summary>The world's autosave interval (real minutes, 0 = only when quitting) and how many autosaves it keeps.</summary>
	public static (float Minutes, int Kept) ReadSettings( string worldName )
	{
		WorldSaveRecipe recipe = null;
		try
		{
			recipe = WorldSaveIO.TryReadRecipe( WorldSaveIO.SanitizeWorldName( worldName ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not read world.json of '{worldName}': {e.Message} - autosave settings are the defaults." );
		}

		return recipe is null
			? (DefaultAutosaveMinutes, DefaultAutosavesKept)
			: (ClampMinutes( recipe.AutosaveMinutes ), ClampKept( recipe.AutosavesKept ));
	}

	/// <summary>Writes the world's autosave settings to its world.json (and to the running save when it is this world). False when it has no world.json.</summary>
	public static bool TryWriteSettings( string worldName, float minutes, int kept )
	{
		var sanitized = WorldSaveIO.SanitizeWorldName( worldName );
		WorldSaveRecipe recipe;
		try
		{
			recipe = WorldSaveIO.TryReadRecipe( sanitized );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not read world.json of '{sanitized}': {e.Message}" );
			return false;
		}
		if ( recipe is null )
			return false;

		recipe.AutosaveMinutes = ClampMinutes( minutes );
		recipe.AutosavesKept = ClampKept( kept );
		WorldSaveIO.WriteRecipe( recipe );
		WorldSave.HostSettingsChanged( sanitized, recipe.AutosaveMinutes );
		return true;
	}

	public static float ClampMinutes( float minutes ) => float.IsFinite( minutes ) ? Math.Clamp( minutes, 0f, MaxAutosaveMinutes ) : DefaultAutosaveMinutes;

	public static int ClampKept( int kept ) => Math.Clamp( kept, MinAutosavesKept, MaxAutosavesKept );

	/// <summary>The menu's Autosave Every step: the next value of <see cref="MinuteSteps"/> up or down from <paramref name="minutes"/>.</summary>
	public static float StepMinutes( float minutes, int direction )
	{
		var index = 0;
		for ( var i = 0; i < MinuteSteps.Length; i++ )
		{
			if ( MinuteSteps[i] <= minutes + 0.001f )
				index = i;
		}
		// a value between two steps steps down to the lower one; one past the last step (set in the console) stays on +
		if ( direction < 0 && MinuteSteps[index] < minutes - 0.001f )
			return MinuteSteps[index];
		if ( direction > 0 && minutes >= MinuteSteps[^1] )
			return ClampMinutes( minutes );
		return MinuteSteps[Math.Clamp( index + Math.Sign( direction ), 0, MinuteSteps.Length - 1 )];
	}

	public static string DescribeMinutes( float minutes )
		=> minutes <= 0f ? "Off (on quit only)" : $"{minutes.ToString( "0.##", CultureInfo.InvariantCulture )} min";

	// ---- writing ----

	/// <summary>
	/// Host: writes a save file of <paramref name="worldName"/> from the sections just packed into world.sav plus the live
	/// files beside it. An autosave takes the next number (after the newest autosave's, 1 to the world's Autosaves Kept) and
	/// then the oldest autosaves past that count are deleted.
	/// </summary>
	internal static bool HostWriteSlot( string worldName, WorldSaveKind kind, IReadOnlyDictionary<string, byte[]> worldSections, out string fileName )
	{
		fileName = null;
		if ( kind == WorldSaveKind.None || worldSections is null )
			return false;

		var sanitized = WorldSaveIO.SanitizeWorldName( worldName );
		var (_, kept) = ReadSettings( sanitized );
		var existing = List( sanitized );
		var number = 0;
		if ( kind == WorldSaveKind.Autosave )
		{
			var newest = existing.FirstOrDefault( s => s.IsAutosave );
			number = newest is null ? 1 : (newest.Number % kept) + 1;
		}

		var local = DateTime.Now;
		fileName = FileNameFor( sanitized, kind, number, local );
		var path = PathOf( sanitized, fileName );
		if ( FileSystem.Data.FileExists( path ) )
		{
			Log.Warning( $"[WorldSave] {path} already exists: no save file written this time." );
			return false;
		}

		try
		{
			var sections = new List<KeyValuePair<string, byte[]>>();
			foreach ( var section in worldSections )
			{
				if ( section.Key.Contains( '/' ) || section.Key == MetaSection )
					continue;   // never the case today; a part named like an extra would be overwritten on restore
				sections.Add( section );
			}
			sections.Sort( ( a, b ) => string.CompareOrdinal( a.Key, b.Key ) );

			var worldId = WorldSaveIO.GetOrCreateWorldId( sanitized );
			var meta = new SlotMeta
			{
				Kind = kind == WorldSaveKind.Manual ? ManualTag : "autosave",
				Number = number,
				SaveName = sanitized,
				WorldId = worldId,
				SavedLocal = local.ToString( "o", CultureInfo.InvariantCulture ),
				SavedUtc = local.ToUniversalTime().ToString( "o", CultureInfo.InvariantCulture ),
				GameVersion = global::Game.GameBuildLabel.Display,
			};
			sections.Add( new( MetaSection, Encoding.UTF8.GetBytes( JsonSerializer.Serialize( meta, WorldSaveRecipe.JsonOptions ) ) ) );

			AddFileSection( sections, VoxelSection, $"{WorldSaveIO.GetWorldFolder( sanitized )}/{VoxelEditLog.FileName}" );
			if ( !string.IsNullOrWhiteSpace( worldId ) && FileSystem.Data.DirectoryExists( QuestSaveStore.PlayersFolder ) )
			{
				foreach ( var player in FileSystem.Data.FindDirectory( QuestSaveStore.PlayersFolder ) )
				{
					if ( IsSafeFolderName( player ) )
						AddFileSection( sections, PlayerSectionPrefix + player, PlayerWorldSave.PathInPlayerFolder( player, worldId ) );
				}
			}

			var bytes = SaveArchive.Pack( sections );
			FileSystem.Data.CreateDirectory( FolderOf( sanitized ) );
			if ( !WorldSave.WriteAndVerify( path, bytes ) )
			{
				TryDelete( path );
				Log.Warning( $"[WorldSave] {path} did not read back the same: that save file was deleted (world.sav has the save)." );
				return false;
			}

			if ( kind == WorldSaveKind.Autosave )
				PruneAutosaves( sanitized, kept );
			Log.Info( $"[WorldSave] wrote {(kind == WorldSaveKind.Manual ? "a manual save" : $"autosave {number}")} of '{sanitized}': {fileName} ({bytes.Length / 1024} KB, {sections.Count} parts)." );
			return true;
		}
		catch ( Exception e )
		{
			TryDelete( path );
			Log.Warning( $"[WorldSave] could not write the save file {path}: {e.Message} (world.sav has the save)." );
			return false;
		}
	}

	static void AddFileSection( List<KeyValuePair<string, byte[]>> sections, string sectionName, string path )
	{
		try
		{
			if ( FileSystem.Data.FileExists( path ) )
				sections.Add( new( sectionName, FileSystem.Data.ReadAllBytes( path ).ToArray() ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not read {path} for the save file: {e.Message} - it is left out of it." );
		}
	}

	/// <summary>Deletes the oldest autosaves until <paramref name="kept"/> are left (manual saves are never touched).</summary>
	static void PruneAutosaves( string worldName, int kept )
	{
		var autosaves = List( worldName ).Where( s => s.IsAutosave ).ToList();   // newest first
		for ( var i = autosaves.Count - 1; i >= kept; i-- )
		{
			TryDelete( PathOf( worldName, autosaves[i].FileName ) );
			Log.Info( $"[WorldSave] deleted the oldest autosave of '{worldName}': {autosaves[i].FileName} ({kept} kept)." );
		}
	}

	// ---- reading / restoring ----

	/// <summary>Every section of one save file, checked (CRC) - for the menu to refuse a damaged file before any scene change.</summary>
	public static bool TryReadSlot( string worldName, string fileName, out Dictionary<string, byte[]> sections, out string error )
	{
		sections = null;
		error = null;
		var path = PathOf( WorldSaveIO.SanitizeWorldName( worldName ), fileName );
		try
		{
			if ( !FileSystem.Data.FileExists( path ) )
			{
				error = $"{path} does not exist";
				return false;
			}
			return SaveArchive.TryUnpack( FileSystem.Data.ReadAllBytes( path ).ToArray(), out sections, out error );
		}
		catch ( Exception e )
		{
			error = e.Message;
			return false;
		}
	}

	/// <summary>
	/// Host / offline, before the world loads (nothing has read its save yet): the save file's sections become the world's
	/// live files - world.sav (its world parts), the voxel edit log (deleted when the save file has none: the world had none
	/// then), the old pod serial file (only a save file from before the counter moved into world.sav has one; otherwise it is
	/// deleted, the counter is in world.sav) and the position file of every player it holds (players it does not hold keep theirs).
	/// </summary>
	public static bool HostRestore( string worldName, IReadOnlyDictionary<string, byte[]> sections, out string error )
	{
		error = null;
		if ( sections is null )
		{
			error = "no save file";
			return false;
		}

		var sanitized = WorldSaveIO.SanitizeWorldName( worldName );
		var worldParts = new List<KeyValuePair<string, byte[]>>();
		foreach ( var section in sections )
		{
			if ( !section.Key.Contains( '/' ) && section.Key != MetaSection )
				worldParts.Add( section );
		}
		worldParts.Sort( ( a, b ) => string.CompareOrdinal( a.Key, b.Key ) );

		if ( !WorldSave.HostWritePackedWorld( sanitized, worldParts ) )
		{
			error = "world.sav could not be written (see the warnings above); the world loads as it was";
			return false;
		}

		var ok = true;
		var folder = WorldSaveIO.GetWorldFolder( sanitized );
		ok &= RestoreFile( sections, VoxelSection, $"{folder}/{VoxelEditLog.FileName}" );
		ok &= RestoreFile( sections, PodSerialSection, $"{folder}/{StasisPodSerials.FileName}" );

		var worldId = WorldSaveIO.GetOrCreateWorldId( sanitized );
		if ( !string.IsNullOrWhiteSpace( worldId ) )
		{
			foreach ( var section in sections )
			{
				if ( !section.Key.StartsWith( PlayerSectionPrefix, StringComparison.Ordinal ) )
					continue;
				var player = section.Key[PlayerSectionPrefix.Length..];
				if ( !IsSafeFolderName( player ) )
					continue;
				try
				{
					FileSystem.Data.CreateDirectory( $"{QuestSaveStore.PlayersFolder}/{player}/{PlayerWorldSave.WorldsFolder}" );
					FileSystem.Data.WriteAllBytes( PlayerWorldSave.PathInPlayerFolder( player, worldId ), section.Value );
				}
				catch ( Exception e )
				{
					ok = false;
					Log.Warning( $"[WorldSave] could not put back the position of player {player}: {e.Message}" );
				}
			}
		}

		if ( !ok )
			error = "some live files could not be written (see the warnings above)";
		return ok;
	}

	static bool RestoreFile( IReadOnlyDictionary<string, byte[]> sections, string sectionName, string path )
	{
		try
		{
			if ( sections.TryGetValue( sectionName, out var bytes ) )
				FileSystem.Data.WriteAllBytes( path, bytes );
			else if ( FileSystem.Data.FileExists( path ) )
				FileSystem.Data.DeleteFile( path );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not put back {path}: {e.Message}" );
			return false;
		}
	}

	/// <summary>A save file's meta section (null when it has none or it does not read).</summary>
	public static SlotMeta ReadMeta( IReadOnlyDictionary<string, byte[]> sections )
	{
		if ( sections is null || !sections.TryGetValue( MetaSection, out var bytes ) )
			return null;
		try
		{
			return JsonSerializer.Deserialize<SlotMeta>( Encoding.UTF8.GetString( bytes ), WorldSaveRecipe.JsonOptions );
		}
		catch ( Exception )
		{
			return null;
		}
	}

	static bool IsSafeFolderName( string name )
		=> !string.IsNullOrWhiteSpace( name ) && name.IndexOfAny( new[] { '/', '\\' } ) < 0 && !name.Contains( ".." );

	static void TryDelete( string path )
	{
		try
		{
			if ( FileSystem.Data.FileExists( path ) )
				FileSystem.Data.DeleteFile( path );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not delete {path}: {e.Message}" );
		}
	}

	// ---- console ----

	static string WorldOrLoaded( string worldName )
		=> string.IsNullOrWhiteSpace( worldName ) ? WorldSave.LoadedWorld : worldName.Trim();

	/// <summary>Usage: <c>world_saves [world]</c> - the save files of a world (the loaded one when no name is given), newest first, with its autosave settings.</summary>
	[ConCmd( "world_saves" )]
	public static void ConCmdWorldSaves( string worldName = "" )
	{
		var world = WorldOrLoaded( worldName );
		if ( string.IsNullOrWhiteSpace( world ) )
		{
			Log.Info( "[WorldSave] no world is loaded: world_saves <world name>." );
			return;
		}
		if ( !WorldSaveIO.WorldExists( world ) )
		{
			Log.Info( $"[WorldSave] there is no world '{world}'." );
			return;
		}

		var (minutes, kept) = ReadSettings( world );
		var slots = List( world );
		Log.Info( $"[WorldSave] world '{world}': autosave every {DescribeMinutes( minutes )}, {kept} autosaves kept, {slots.Count} save files in {FolderOf( world )}/" );
		for ( var i = 0; i < slots.Count; i++ )
			Log.Info( $"[WorldSave]   {i + 1}. {slots[i].Label}  ({slots[i].FileName})" );
	}

	/// <summary>Usage: <c>world_save_settings [minutes] [kept] [world]</c> - prints or sets a world's autosave interval (0 = on quit only) and how many autosaves it keeps.</summary>
	[ConCmd( "world_save_settings" )]
	public static void ConCmdWorldSaveSettings( string minutes = "", string kept = "", string worldName = "" )
	{
		var world = WorldOrLoaded( worldName );
		if ( string.IsNullOrWhiteSpace( world ) )
		{
			Log.Info( "[WorldSave] no world is loaded: world_save_settings <minutes> <kept> <world name>." );
			return;
		}

		var (oldMinutes, oldKept) = ReadSettings( world );
		if ( string.IsNullOrWhiteSpace( minutes ) && string.IsNullOrWhiteSpace( kept ) )
		{
			Log.Info( $"[WorldSave] world '{world}': autosave every {DescribeMinutes( oldMinutes )}, {oldKept} autosaves kept." );
			return;
		}

		var newMinutes = oldMinutes;
		var newKept = oldKept;
		if ( !string.IsNullOrWhiteSpace( minutes ) && !float.TryParse( minutes, NumberStyles.Float, CultureInfo.InvariantCulture, out newMinutes ) )
		{
			Log.Info( $"[WorldSave] '{minutes}' is not a number of minutes." );
			return;
		}
		if ( !string.IsNullOrWhiteSpace( kept ) && !int.TryParse( kept, NumberStyles.Integer, CultureInfo.InvariantCulture, out newKept ) )
		{
			Log.Info( $"[WorldSave] '{kept}' is not a whole number of autosaves." );
			return;
		}

		if ( !TryWriteSettings( world, newMinutes, newKept ) )
		{
			Log.Info( $"[WorldSave] world '{world}' has no world.json to hold the settings." );
			return;
		}
		var (setMinutes, setKept) = ReadSettings( world );
		Log.Info( $"[WorldSave] world '{world}': autosave every {DescribeMinutes( setMinutes )}, {setKept} autosaves kept (extra older autosaves go at the next autosave)." );
	}

	/// <summary>Usage: <c>world_load &lt;world&gt; [continue|latest|row|file]</c> - what the main menu's Load button does, from the console.</summary>
	[ConCmd( "world_load" )]
	public static void ConCmdWorldLoad( string worldName = "", string which = "" )
	{
		if ( !WorldSave.IsAuthority )
		{
			Log.Info( "[WorldSave] only the host (or an offline player) loads a world." );
			return;
		}
		if ( string.IsNullOrWhiteSpace( worldName ) || !WorldSaveIO.WorldExists( worldName ) )
		{
			Log.Info( $"[WorldSave] world_load <world> [continue|latest|row|file]: there is no world '{worldName}'." );
			return;
		}

		var world = worldName.Trim();
		if ( !TryResolve( world, which, out var slot, out var error ) )
		{
			Log.Info( $"[WorldSave] {error} (world_saves {world} lists them)." );
			return;
		}

		Dictionary<string, byte[]> sections = null;
		if ( slot is not null && !TryReadSlot( world, slot.FileName, out sections, out error ) )
		{
			Log.Info( $"[WorldSave] could not read {slot.FileName}: {error}" );
			return;
		}

		Log.Info( $"[WorldSave] loading world '{world}' from {(slot is null ? "its live save (Continue)" : $"{slot.Label} ({slot.FileName})")}." );
		WorldSessionState.BeginLoadWorld( world, sections, slot?.Label );
		GameSceneLoader.LoadWithSplash( WorldSessionState.GameScenePath, "Loading World", "Starting…" );
	}
}
