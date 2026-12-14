using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save (Mark 2026-12-14: "When the game saves and is closed it should reload as close to how we left it as
/// possible"). The host (or offline player) reads every play-state file of the world at the start of the world load
/// (<c>TerrainWorldManager.BeginWorldLoad</c>, before any chunk plants) and writes them all at once when it saves: on the
/// autosave timer (<c>TerrainWorldManager</c> <b>Save - Autosave Minutes</b>), on quit to menu, on quit to desktop and when
/// the world scene closes. Each part keeps its own file in <c>WorldSaves/&lt;world&gt;/</c>:
/// <see cref="WorldClockSave"/> (time of day, weather, wind), <see cref="WorldScatterSave"/> (felled trees, mined rocks,
/// picked bushes) and <see cref="WorldBaseSave"/> (build pieces, vehicles, their storage and working parts, restored at the
/// end of the load) and <see cref="WorldLooseSave"/> (ground piles, corpse bags, tilled soil, crops, restored with the bases). A scratch world (terrainTest) deletes them with the rest of its play state
/// (<see cref="WorldSaveIO.WipePlayState"/>). Clients never read or write these files: the host owns the world.
/// </summary>
public static class WorldSave
{
	static string _worldName;
	static double _lastSaveRealTime;

	/// <summary>Files of this world that exist but could not be read: never overwritten this session, so a bad read cannot wipe a save.</summary>
	static readonly HashSet<string> _unreadable = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Host or offline: this peer owns the world save.</summary>
	public static bool IsAuthority => !Networking.IsActive || Networking.IsHost;

	/// <summary>The world whose save is loaded on this peer (null before a load, on a client and after the scene closed).</summary>
	public static string LoadedWorld => _worldName;

	/// <summary>Host / offline, end of the world load (chunks around the stream point are in, the player not yet spawned): put the bases and loose things back.</summary>
	public static void HostRestoreBases( Scene scene )
	{
		if ( !IsAuthority || string.IsNullOrWhiteSpace( _worldName ) )
			return;
		WorldBaseSave.HostRestore( _worldName, scene );
		WorldLooseSave.HostRestore( _worldName, scene );
	}

	/// <summary>Host / offline, at world load: read every part back.</summary>
	public static void HostLoad( string worldName )
	{
		if ( !IsAuthority )
			return;

		_worldName = string.IsNullOrWhiteSpace( worldName ) ? "DefaultWorld" : worldName.Trim();
		_unreadable.Clear();
		WorldScatterSave.Load( _worldName );
		WorldClockSave.Load( _worldName );
		_lastSaveRealTime = RealTime.Now;
	}

	/// <summary>
	/// Host / offline: write every part now. <paramref name="reason"/> is only for the log. <paramref name="sceneClosing"/>:
	/// the world scene is being torn down (its pieces may already be gone), so the parts read from the scene keep their file.
	/// </summary>
	public static bool HostSaveNow( string reason, bool sceneClosing = false )
	{
		if ( !IsAuthority || string.IsNullOrWhiteSpace( _worldName ) )
			return false;

		var ok = WorldScatterSave.Save( _worldName );
		ok &= WorldClockSave.Save( _worldName );
		ok &= WorldBaseSave.Save( _worldName, Game.ActiveScene, sceneClosing );
		ok &= WorldLooseSave.Save( _worldName, Game.ActiveScene, sceneClosing );
		WorldPlayerSpawn.SaveLocalPositionNow();
		_lastSaveRealTime = RealTime.Now;
		Log.Info( $"[WorldSave] saved world '{_worldName}' ({reason}){(ok ? "" : " with errors, see the warnings above")}." );
		return ok;
	}

	/// <summary>Host: the world scene closed (after its last save). Nothing of this world is kept for the next one.</summary>
	public static void HostForget()
	{
		_worldName = null;
		_unreadable.Clear();
		WorldClockSave.Forget();
		WorldBaseSave.Forget();
		WorldLooseSave.Forget();
	}

	/// <summary>Host, every frame: save when <paramref name="intervalMinutes"/> passed since the last save. 0 or less = no autosave.</summary>
	public static void HostTickAutosave( float intervalMinutes, bool worldLoading )
	{
		if ( intervalMinutes <= 0f || worldLoading || !IsAuthority || string.IsNullOrWhiteSpace( _worldName ) )
			return;
		if ( RealTime.Now - _lastSaveRealTime < intervalMinutes * 60.0 )
			return;

		HostSaveNow( "autosave" );
	}

	internal static string PathOf( string worldName, string fileName ) => $"{WorldSaveIO.GetWorldFolder( worldName )}/{fileName}";

	/// <summary>One part's file, or null when the world has none yet (or it could not be read; that file is then never overwritten).</summary>
	internal static T ReadFile<T>( string worldName, string fileName ) where T : class
	{
		var path = PathOf( worldName, fileName );
		try
		{
			if ( !FileSystem.Data.FileExists( path ) )
				return null;
			return JsonSerializer.Deserialize<T>( FileSystem.Data.ReadAllText( path ), WorldSaveRecipe.JsonOptions );
		}
		catch ( Exception e )
		{
			_unreadable.Add( path );
			Log.Warning( $"[WorldSave] could not read {path}: {e.Message} - it is left as it is and not saved over this session." );
			return null;
		}
	}

	internal static bool WriteFile<T>( string worldName, string fileName, T data )
	{
		var path = PathOf( worldName, fileName );
		if ( _unreadable.Contains( path ) )
		{
			Log.Warning( $"[WorldSave] not saving {path}: it could not be read at load." );
			return false;
		}

		try
		{
			WorldSaveIO.EnsureWorldDirectory( worldName );
			FileSystem.Data.WriteAllText( path, JsonSerializer.Serialize( data, WorldSaveRecipe.JsonOptions ) );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not save {path}: {e.Message}" );
			return false;
		}
	}

	internal static void DeleteFile( string worldName, string fileName )
	{
		var path = PathOf( worldName, fileName );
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

	/// <summary>Usage: <c>world_save</c> — the host writes the whole world save now (what the autosave and the quit buttons do).</summary>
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
		HostSaveNow( "world_save" );
	}
}
