using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save (Mark 2026-12-14: "When the game saves and is closed it should reload as close to how we left it as
/// possible"). The host (or offline player) reads every play-state file of the world at the start of the world load
/// (<c>TerrainWorldManager.BeginWorldLoad</c>, before any chunk plants) and writes them all at once when it saves: on the
/// autosave timer (the world's Autosave Every in world.json, set on the main menu's Load page), from the pause menu's Save
/// button, on quit to menu, on quit to desktop and when the world scene closes. The autosave, Save and the quit buttons also
/// write a save file of the whole world (<see cref="WorldSaveSlots"/>). Each part is one section of <c>WorldSaves/&lt;world&gt;/world.sav</c>:
/// <see cref="WorldClockSave"/> (time of day, weather, wind), <see cref="WorldScatterSave"/> (felled trees, mined rocks,
/// picked bushes) and <see cref="WorldBaseSave"/> (build pieces, vehicles, their storage and working parts, restored at the
/// end of the load), <see cref="WorldLooseSave"/> (ground piles, corpse bags, tilled soil, crops, restored with the bases) and
/// <see cref="WorldLootSave"/> (generated chests and camp / point-of-interest pieces as they were left, killed population waiting
/// to respawn, stasis pods, the pod serial counter) and <see cref="WorldCreatureSave"/> (enemies and animals alive or remembered,
/// filed back into the entity memory; a running raid and bosses, restored with the bases). A scratch world (terrainTest) deletes them with the rest of its play state
/// (<see cref="WorldSaveIO.WipePlayState"/>). Clients never read or write these files: the host owns the world.
/// </summary>
public static class WorldSave
{
	static string _worldName;
	static double _lastSaveRealTime;
	/// <summary>The loaded world's Autosave Every (real minutes, 0 = only when quitting), read from world.json at load.</summary>
	static float _autosaveMinutes = WorldSaveSlots.DefaultAutosaveMinutes;

	/// <summary>Files of this world that exist but could not be read: never overwritten this session, so a bad read cannot wipe a save.</summary>
	static readonly HashSet<string> _unreadable = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Host or offline: this peer owns the world save.</summary>
	public static bool IsAuthority => !Networking.IsActive || Networking.IsHost;

	/// <summary>The world whose save is loaded on this peer (null before a load, on a client and after the scene closed).</summary>
	public static string LoadedWorld => _worldName;

	/// <summary>The loaded world's autosave interval in real minutes (0 = only when quitting).</summary>
	public static float AutosaveMinutes => _autosaveMinutes;

	/// <summary>A world's autosave settings were changed (menu / console): the running save follows when it is that world.</summary>
	internal static void HostSettingsChanged( string worldName, float minutes )
	{
		if ( !string.IsNullOrWhiteSpace( _worldName ) && string.Equals( _worldName, worldName, StringComparison.OrdinalIgnoreCase ) )
			_autosaveMinutes = minutes;
	}

	/// <summary>Host / offline, end of the world load (chunks around the stream point are in, the player not yet spawned): put the bases and loose things back.</summary>
	public static void HostRestoreBases( Scene scene )
	{
		if ( !IsAuthority || string.IsNullOrWhiteSpace( _worldName ) )
			return;
		WorldBaseSave.HostRestore( _worldName, scene );
		WorldLooseSave.HostRestore( _worldName, scene );
		WorldLootSave.HostRestore( _worldName, scene );
		WorldCreatureSave.HostRestore( _worldName, scene );   // after the beds: a raid resumes on them
	}

	/// <summary>Host / offline, at world load: read every part back (<paramref name="scene"/>: the world scene, whose entity memory takes the saved creatures).</summary>
	public static void HostLoad( string worldName, Scene scene )
	{
		if ( !IsAuthority )
			return;

		_worldName = string.IsNullOrWhiteSpace( worldName ) ? "DefaultWorld" : worldName.Trim();
		_unreadable.Clear();
		_sections = null;   // read the file again: the editor keeps statics between play sessions
		_autosaveMinutes = WorldSaveSlots.ReadSettings( _worldName ).Minutes;
		WorldScatterSave.Load( _worldName );
		WorldClockSave.Load( _worldName );
		WorldLootSave.Load( _worldName );
		WorldCreatureSave.Load( _worldName, scene );
		_lastSaveRealTime = WorldPause.RealNow;
	}

	/// <summary>
	/// Host / offline: write every part now. <paramref name="reason"/> is only for the log. <paramref name="saveFile"/>: also
	/// write a save file of the whole world (<see cref="WorldSaveSlots"/>: the autosave timer and the quit buttons write an
	/// autosave, the pause menu's Save a manual save; the scene closing writes none). <paramref name="sceneClosing"/>: the world
	/// scene is being torn down (its pieces may already be gone), so the parts read from the scene keep their file.
	/// </summary>
	public static bool HostSaveNow( string reason, WorldSaveKind saveFile = WorldSaveKind.None, bool sceneClosing = false )
	{
		if ( !IsAuthority || string.IsNullOrWhiteSpace( _worldName ) )
			return false;

		var ok = WorldScatterSave.Save( _worldName );
		ok &= WorldClockSave.Save( _worldName );
		ok &= WorldBaseSave.Save( _worldName, Sandbox.Game.ActiveScene, sceneClosing );
		ok &= WorldLooseSave.Save( _worldName, Sandbox.Game.ActiveScene, sceneClosing );
		ok &= WorldLootSave.Save( _worldName, Sandbox.Game.ActiveScene, sceneClosing );
		ok &= WorldCreatureSave.Save( _worldName, Sandbox.Game.ActiveScene, sceneClosing );
		var archived = WriteArchive( _worldName );
		ok &= archived;
		WorldPlayerSpawn.SaveAllPlayersNow();
		_lastSaveRealTime = WorldPause.RealNow;
		Log.Info( $"[WorldSave] saved world '{_worldName}' ({reason}){(ok ? "" : " with errors, see the warnings above")}." );

		if ( saveFile != WorldSaveKind.None )
		{
			// The save file is made from the sections world.sav was just written from; none when world.sav could not be written
			if ( !archived )
			{
				Log.Warning( $"[WorldSave] no {(saveFile == WorldSaveKind.Manual ? "manual save" : "autosave")} file of '{_worldName}' was written: world.sav could not be." );
				return false;
			}
			ok &= WorldSaveSlots.HostWriteSlot( _worldName, saveFile, _sections, out _ );
		}
		return ok;
	}

	/// <summary>Host: the world scene closed (after its last save). Nothing of this world is kept for the next one.</summary>
	public static void HostForget()
	{
		_worldName = null;
		_unreadable.Clear();
		_sections = null;
		_sectionsWorld = null;
		WorldClockSave.Forget();
		WorldBaseSave.Forget();
		WorldLooseSave.Forget();
		WorldLootSave.Forget();
		WorldCreatureSave.Forget();
	}

	/// <summary>Host, every frame: write an autosave when the world's Autosave Every passed since the last save (any save restarts the wait), in real minutes the world ran (a pause is left out). 0 = no autosave.</summary>
	public static void HostTickAutosave( bool worldLoading )
	{
		if ( _autosaveMinutes <= 0f || worldLoading || !IsAuthority || string.IsNullOrWhiteSpace( _worldName ) )
			return;
		// The world clock, not the wall clock: time on the paused settings page (WorldPause) does not count.
		if ( WorldPause.RealNow - _lastSaveRealTime < _autosaveMinutes * 60.0 )
			return;

		HostSaveNow( "autosave", WorldSaveKind.Autosave );
	}

	internal static string PathOf( string worldName, string fileName ) => $"{WorldSaveIO.GetWorldFolder( worldName )}/{fileName}";

	/// <summary>The packed save of a world (<see cref="SaveArchive"/>): every part is one section of this file.</summary>
	public const string ArchiveFileName = "world.sav";

	/// <summary>Written first on every save and checked before <see cref="ArchiveFileName"/> is replaced: if the game dies while the main file is being written, this complete copy is loaded instead.</summary>
	public const string ArchiveTempFileName = "world.sav.tmp";

	/// <summary>
	/// The one-JSON-file-per-part saves from before the packed file (0.8.3353 to 0.8.3355, and mined_rocks.json from main).
	/// Read once to fill a world that has no packed file yet, then ignored; they are left on disk so a build without the
	/// packed file still finds them.
	/// </summary>
	static string[] LegacyFileNames => new[]
	{
		WorldClockSave.FileName, WorldScatterSave.FileName, WorldScatterSave.LegacyRockFileName, WorldBaseSave.FileName, WorldLooseSave.FileName,
	};

	/// <summary>JSON inside the packed file: no indents (the file is compressed and read by the game, not by people; <c>world_save_export</c> writes readable copies).</summary>
	static readonly JsonSerializerOptions PackedJsonOptions = new()
	{
		WriteIndented = false,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
	};

	/// <summary>The sections of <see cref="_sectionsWorld"/>'s save: read at load, replaced by each part as it saves, packed to disk at the end of <see cref="HostSaveNow"/>.</summary>
	static Dictionary<string, byte[]> _sections;
	static string _sectionsWorld;

	/// <summary>The world's packed file exists but neither it nor its temp copy could be read: nothing is saved over it this session.</summary>
	static bool _archiveUnreadable;

	static void EnsureSections( string worldName )
	{
		if ( _sections is not null && string.Equals( _sectionsWorld, worldName, StringComparison.OrdinalIgnoreCase ) )
			return;

		_sections = new Dictionary<string, byte[]>( StringComparer.Ordinal );
		_sectionsWorld = worldName;
		_archiveUnreadable = false;

		var mainPath = PathOf( worldName, ArchiveFileName );
		var tempPath = PathOf( worldName, ArchiveTempFileName );
		var mainExists = FileSystem.Data.FileExists( mainPath );
		var tempExists = FileSystem.Data.FileExists( tempPath );
		string mainError = null;

		if ( mainExists && TryReadArchive( mainPath, out var sections, out mainError ) )
		{
			_sections = sections;
			// A temp copy next to a good main file is either the same save (the game closed before deleting it) or a save
			// that was cut short while the temp was written; the main file is the right one in both cases
			if ( tempExists )
				TryDelete( tempPath );
			return;
		}

		if ( tempExists && TryReadArchive( tempPath, out sections, out var tempError ) )
		{
			_sections = sections;
			Log.Warning( $"[WorldSave] {mainPath} {(mainExists ? $"could not be read ({mainError})" : "is missing")}: loaded the copy from the last save, which was interrupted ({tempPath})." );
			return;
		}

		if ( mainExists )
		{
			_archiveUnreadable = true;
			Log.Warning( $"[WorldSave] could not read {mainPath}: {mainError} - it is left as it is and nothing is saved over it this session." );
			return;
		}

		// No packed file yet: take the parts' old JSON files
		foreach ( var name in LegacyFileNames )
		{
			var path = PathOf( worldName, name );
			try
			{
				if ( FileSystem.Data.FileExists( path ) )
					_sections[name] = Encoding.UTF8.GetBytes( FileSystem.Data.ReadAllText( path ) );
			}
			catch ( Exception e )
			{
				_unreadable.Add( name );
				Log.Warning( $"[WorldSave] could not read {path}: {e.Message} - that part is not saved this session." );
			}
		}
	}

	static bool TryReadArchive( string path, out Dictionary<string, byte[]> sections, out string error )
	{
		sections = null;
		try
		{
			return SaveArchive.TryUnpack( FileSystem.Data.ReadAllBytes( path ).ToArray(), out sections, out error );
		}
		catch ( Exception e )
		{
			error = e.Message;
			return false;
		}
	}

	/// <summary>One part's section, or null when the world has none yet (or it could not be read; that part is then never saved over).</summary>
	internal static T ReadFile<T>( string worldName, string fileName ) where T : class
	{
		EnsureSections( worldName );
		if ( !_sections.TryGetValue( fileName, out var bytes ) )
			return null;

		try
		{
			return JsonSerializer.Deserialize<T>( Encoding.UTF8.GetString( bytes ), WorldSaveRecipe.JsonOptions );
		}
		catch ( Exception e )
		{
			_unreadable.Add( fileName );
			Log.Warning( $"[WorldSave] could not read the '{fileName}' part of world '{worldName}': {e.Message} - it is left as it is and not saved over this session." );
			return null;
		}
	}

	/// <summary>Replaces one part's section; it reaches the disk with the others at the end of <see cref="HostSaveNow"/>.</summary>
	internal static bool WriteFile<T>( string worldName, string fileName, T data )
	{
		EnsureSections( worldName );
		if ( _archiveUnreadable )
			return false;
		if ( _unreadable.Contains( fileName ) )
		{
			Log.Warning( $"[WorldSave] not saving the '{fileName}' part of world '{worldName}': it could not be read at load." );
			return false;
		}

		try
		{
			_sections[fileName] = Encoding.UTF8.GetBytes( JsonSerializer.Serialize( data, PackedJsonOptions ) );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not save the '{fileName}' part of world '{worldName}': {e.Message}" );
			return false;
		}
	}

	/// <summary>Drops one part's section (the old JSON file of that name, if any, stays on disk).</summary>
	internal static void DeleteFile( string worldName, string fileName )
	{
		EnsureSections( worldName );
		_sections.Remove( fileName );
	}

	/// <summary>
	/// Packs every section into <see cref="ArchiveFileName"/>: the temp copy is written and read back first, then the main
	/// file is written and read back, then the temp copy is deleted. A crash at any point leaves one complete save to load.
	/// </summary>
	static bool WriteArchive( string worldName )
	{
		EnsureSections( worldName );
		if ( _archiveUnreadable )
		{
			Log.Warning( $"[WorldSave] not saving world '{worldName}': its {ArchiveFileName} could not be read at load." );
			return false;
		}

		var ordered = new List<KeyValuePair<string, byte[]>>( _sections );
		ordered.Sort( ( a, b ) => string.CompareOrdinal( a.Key, b.Key ) );
		return WritePacked( worldName, ordered );
	}

	/// <summary>
	/// Host, before the world loads: <paramref name="sections"/> (a save file's world parts) become the world's world.sav,
	/// written the same safe way as a save (<see cref="WorldSaveSlots.HostRestore"/>). The load that follows reads it again.
	/// </summary>
	internal static bool HostWritePackedWorld( string worldName, IReadOnlyList<KeyValuePair<string, byte[]>> sections )
	{
		if ( !IsAuthority )
			return false;
		if ( string.Equals( _sectionsWorld, worldName, StringComparison.OrdinalIgnoreCase ) )
		{
			_sections = null;
			_sectionsWorld = null;
		}
		return WritePacked( worldName, sections );
	}

	static bool WritePacked( string worldName, IReadOnlyList<KeyValuePair<string, byte[]>> ordered )
	{
		var mainPath = PathOf( worldName, ArchiveFileName );
		var tempPath = PathOf( worldName, ArchiveTempFileName );
		try
		{
			var bytes = SaveArchive.Pack( ordered );

			WorldSaveIO.EnsureWorldDirectory( worldName );
			if ( !WriteAndVerify( tempPath, bytes ) )
			{
				Log.Warning( $"[WorldSave] could not save world '{worldName}': {tempPath} did not read back the same. {mainPath} is unchanged." );
				return false;
			}
			if ( !WriteAndVerify( mainPath, bytes ) )
			{
				Log.Warning( $"[WorldSave] {mainPath} did not read back the same; {tempPath} keeps this save and is loaded next time." );
				return false;
			}
			TryDelete( tempPath );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not save world '{worldName}': {e.Message}" );
			return false;
		}
	}

	internal static bool WriteAndVerify( string path, byte[] bytes )
	{
		FileSystem.Data.WriteAllBytes( path, bytes );
		var back = FileSystem.Data.ReadAllBytes( path ).ToArray();
		if ( back.Length != bytes.Length )
			return false;
		for ( var i = 0; i < bytes.Length; i++ )
		{
			if ( back[i] != bytes[i] )
				return false;
		}
		return true;
	}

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

	/// <summary>
	/// Usage: <c>world_save_export [world] [save file]</c> — writes each part of the packed save as readable JSON to
	/// <c>WorldSaves/&lt;world&gt;/save_export/</c> (the loaded world when no name is given; a save file by its file name,
	/// <c>latest</c> or its <c>world_saves</c> row instead of world.sav, into <c>save_export/&lt;file&gt;/</c>).
	/// </summary>
	[ConCmd( "world_save_export" )]
	public static void ConCmdWorldSaveExport( string worldName = "", string saveFile = "" )
	{
		var world = string.IsNullOrWhiteSpace( worldName ) ? _worldName : worldName.Trim();
		if ( string.IsNullOrWhiteSpace( world ) )
		{
			Log.Info( "[WorldSave] no world is loaded: world_save_export <world name> [save file]." );
			return;
		}

		var path = PathOf( world, ArchiveFileName );
		var folder = PathOf( world, "save_export" );
		if ( !string.IsNullOrWhiteSpace( saveFile ) )
		{
			if ( !WorldSaveSlots.TryResolve( world, saveFile, out var slot, out var resolveError ) || slot is null )
			{
				Log.Info( $"[WorldSave] {resolveError ?? "name a save file"} (world_saves {world} lists them)." );
				return;
			}
			path = $"{WorldSaveSlots.FolderOf( world )}/{slot.FileName}";
			folder = $"{folder}/{slot.FileName[..^WorldSaveSlots.Extension.Length]}";
		}
		if ( !FileSystem.Data.FileExists( path ) )
		{
			Log.Info( $"[WorldSave] {path} does not exist (the world has not been saved by this build yet)." );
			return;
		}
		if ( !TryReadArchive( path, out var sections, out var error ) )
		{
			Log.Info( $"[WorldSave] could not read {path}: {error}" );
			return;
		}

		FileSystem.Data.CreateDirectory( folder );
		foreach ( var section in sections )
		{
			var name = section.Key.Replace( '/', '_' );   // a save file's players/<id> and files/<name> parts
			var text = Encoding.UTF8.GetString( section.Value );
			try
			{
				text = JsonSerializer.Serialize( JsonSerializer.Deserialize<JsonElement>( text ), WorldSaveRecipe.JsonOptions );
			}
			catch ( Exception )
			{
				// not JSON: written as it is
			}
			FileSystem.Data.WriteAllText( $"{folder}/{name}", text );
		}
		Log.Info( $"[WorldSave] wrote {sections.Count} parts of {path} ({FileSystem.Data.ReadAllBytes( path ).Length / 1024} KB packed) to {folder}/." );
	}

	/// <summary>Usage: <c>world_save</c> — the host writes the whole world save now and a manual save file (the pause menu's Save button).</summary>
	[ConCmd( "world_save" )]
	public static void ConCmdWorldSave()
	{
		if ( !IsAuthority )
		{
			Log.Info( "[WorldSave] only the host saves the world." );
			return;
		}
		if ( string.IsNullOrWhiteSpace( _worldName ) )
		{
			Log.Info( "[WorldSave] no world is loaded." );
			return;
		}
		HostSaveNow( "world_save", WorldSaveKind.Manual );
	}

	/// <summary>Usage: <c>world_autosave</c> — the host writes an autosave now (what the timer and the quit buttons do: next number, oldest past the kept count deleted).</summary>
	[ConCmd( "world_autosave" )]
	public static void ConCmdWorldAutosave()
	{
		if ( !IsAuthority )
		{
			Log.Info( "[WorldSave] only the host saves the world." );
			return;
		}
		if ( string.IsNullOrWhiteSpace( _worldName ) )
		{
			Log.Info( "[WorldSave] no world is loaded." );
			return;
		}
		HostSaveNow( "world_autosave", WorldSaveKind.Autosave );
	}
}
