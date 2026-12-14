using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// Mined spires stay mined (Mark 2026-11-24: "These spires do not respawn so if theyre destroyed then thats it, gone
/// forever"). The host writes every broken-section mask of a <see cref="MineableRock.PersistBreaks"/> rock to
/// <c>WorldSaves/&lt;world&gt;/mined_rocks.json</c> (<see cref="FileSystem.Data"/>, beside world.json) when it changes, and
/// the world load (<c>TerrainWorldManager.BeginWorldLoad</c>) hands the file back to <see cref="WorldScatterIdentity"/>, so a
/// spire planted again after a restart comes back as broken as it was, and one that is gone is gone from the far ring too.
/// A scratch world (terrainTest) deletes the file with the rest of its play state (<see cref="WorldSaveIO.WipePlayState"/>).
/// <para>The same file holds the scattered <see cref="ChopableTree.PersistGone"/> objects broken for good - the fallen logs
/// (<see cref="FallenLog"/>): key -> <see cref="ChopableTree.StageGone"/>, in Gone too; the load re-applies the stage.</para>
/// </summary>
public static class MinedRockSave
{
	public const string FileName = "mined_rocks.json";

	sealed class RockFile
	{
		/// <summary>Scatter key -> broken-section mask.</summary>
		public Dictionary<string, int> Masks { get; set; } = new();
		/// <summary>Scatter keys of rocks with every section gone (not drawn by the far ring).</summary>
		public List<string> Gone { get; set; } = new();
	}

	static RockFile _file;
	static string _worldName;

	/// <summary>Host / offline, at world load: read the world's mined rocks into the scatter memory.</summary>
	public static void Load( string worldName )
	{
		_worldName = string.IsNullOrWhiteSpace( worldName ) ? "DefaultWorld" : worldName.Trim();
		_file = Read( Path );
		foreach ( var (key, mask) in _file.Masks )
			WorldScatterIdentity.RememberBroken( key, mask );
		foreach ( var key in _file.Gone )
			WorldScatterIdentity.RememberGone( key );
		if ( _file.Masks.Count > 0 )
			Log.Info( $"[MinedRockSave] {_file.Masks.Count} mined rocks ({_file.Gone.Count} gone) in world '{_worldName}'" );
	}

	/// <summary>Host: one rock's mask changed (a section broke) - write it through.</summary>
	public static void HostRecord( string stableKey, int mask, bool gone )
	{
		if ( string.IsNullOrWhiteSpace( stableKey ) || _file is null || (Networking.IsActive && !Networking.IsHost) )
			return;

		_file.Masks[stableKey] = mask;
		if ( gone && !_file.Gone.Contains( stableKey ) )
			_file.Gone.Add( stableKey );
		try
		{
			WorldSaveIO.EnsureWorldDirectory( _worldName );
			FileSystem.Data.WriteAllText( Path, JsonSerializer.Serialize( _file, WorldSaveRecipe.JsonOptions ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[MinedRockSave] could not save {Path}: {e.Message} - this rock comes back next session." );
		}
	}

	static string Path => $"{WorldSaveIO.GetWorldFolder( _worldName )}/{FileName}";

	static RockFile Read( string path )
	{
		try
		{
			if ( FileSystem.Data.FileExists( path ) )
				return JsonSerializer.Deserialize<RockFile>( FileSystem.Data.ReadAllText( path ), WorldSaveRecipe.JsonOptions ) ?? new RockFile();
		}
		catch ( Exception e )
		{
			Log.Warning( $"[MinedRockSave] could not read {path}: {e.Message}" );
		}

		return new RockFile();
	}
}
