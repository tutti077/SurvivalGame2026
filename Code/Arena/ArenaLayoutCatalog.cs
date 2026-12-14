using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>One arena layout (<c>data/arena_layouts.json</c>): real build pieces, in metres from the arena centre.</summary>
public sealed class ArenaLayoutData
{
	public string Id { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	/// <summary>The same row a POI layout uses (<see cref="PoiPieceData"/>): piece id, x / y / z (z = the underside), yaw. Listed bottom-up.</summary>
	public List<PoiPieceData> Pieces { get; set; } = new();
}

/// <summary>
/// Loads <c>data/arena_layouts.json</c> (Mark 2026-12-14): the cover the hub arena stamps for each match - a ring of pillars,
/// two forts, scattered walls - built from the game's own build pieces. The file order is the rotation order. Every machine
/// loads it (the queue menu lists the layouts by name); only the host stamps.
/// </summary>
public static class ArenaLayoutCatalog
{
	const string FilePath = "data/arena_layouts.json";

	static readonly List<ArenaLayoutData> LayoutList = new();
	static bool _loaded;

	/// <summary>Nothing of a piece may stand within this many metres (flat) of a team or cameraman spawn; such a piece is skipped.</summary>
	public static float SpawnClearanceMeters { get; private set; } = 4f;

	public static IReadOnlyList<ArenaLayoutData> Layouts
	{
		get
		{
			EnsureLoaded();
			return LayoutList;
		}
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		LayoutList.Clear();
		if ( !TryLoadFromFile() )
			Log.Warning( $"[Arena] No {FilePath} - the arena stamps no layouts." );
	}

	/// <summary>Read the file again (<c>arena_layout reload</c>).</summary>
	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	/// <summary>Index of <paramref name="layoutId"/> in the rotation, or -1.</summary>
	public static int IndexOf( string layoutId )
	{
		EnsureLoaded();
		if ( string.IsNullOrWhiteSpace( layoutId ) )
			return -1;

		for ( var i = 0; i < LayoutList.Count; i++ )
		{
			if ( string.Equals( LayoutList[i].Id, layoutId.Trim(), StringComparison.OrdinalIgnoreCase ) )
				return i;
		}

		return -1;
	}

	public static bool TryGet( string layoutId, out ArenaLayoutData layout )
	{
		var index = IndexOf( layoutId );
		layout = index >= 0 ? LayoutList[index] : null;
		return layout is not null;
	}

	/// <summary>The layout's display name, or the id itself when it is not in the file.</summary>
	public static string DisplayNameOf( string layoutId ) =>
		TryGet( layoutId, out var layout ) && !string.IsNullOrWhiteSpace( layout.DisplayName ) ? layout.DisplayName : layoutId ?? string.Empty;

	static bool TryLoadFromFile()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
				return false;

			var file = JsonSerializer.Deserialize<ArenaLayoutFile>( FileSystem.Mounted.ReadAllText( FilePath ), JsonOptions );
			if ( file is null )
				return false;

			SpawnClearanceMeters = Math.Max( 0f, file.SpawnClearanceMeters );
			foreach ( var layout in file.Layouts ?? new List<ArenaLayoutData>() )
			{
				// The id rides the synced queue blob (crewKey|mode|size|layoutId), so it must not hold the separators.
				if ( layout is null || string.IsNullOrWhiteSpace( layout.Id ) || layout.Id.Contains( '|' ) || layout.Id.Contains( '\n' ) )
					continue;
				layout.Id = layout.Id.Trim();
				layout.Pieces ??= new List<PoiPieceData>();
				if ( IndexOf( layout.Id ) >= 0 )
				{
					Log.Warning( $"[Arena] {FilePath}: layout id '{layout.Id}' is listed twice; the second is ignored." );
					continue;
				}

				LayoutList.Add( layout );
			}

			return LayoutList.Count > 0;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Arena] Failed to load {FilePath}: {ex.Message}" );
			return false;
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class ArenaLayoutFile
	{
		public float SpawnClearanceMeters { get; set; } = 4f;
		public List<ArenaLayoutData> Layouts { get; set; } = new();
	}
}
