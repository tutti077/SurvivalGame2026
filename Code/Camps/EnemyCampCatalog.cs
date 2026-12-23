using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>Loads <c>data/enemy_camps.json</c>. Adding or changing a camp layout is a JSON edit.</summary>
public static class EnemyCampCatalog
{
	const string FilePath = "data/enemy_camps.json";

	static readonly List<EnemyCampData> Camps = new();
	static readonly Dictionary<string, EnemyCampData> ById = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;

	/// <summary>Default of <see cref="FarViewMeters"/>: 1.5 x the 350 m an enemy stays in the world (<see cref="EntityChunkMemory.EnemyDespawnRangeMeters"/>).</summary>
	public const float DefaultFarViewMeters = 525f;
	/// <summary>Default of <see cref="DetailViewMeters"/>: the 200 m camp pieces were drawn to before the far view (2026-11-19).</summary>
	public const float DefaultDetailViewMeters = 200f;

	/// <summary>
	/// Camps are seen out to this distance from the camera (metres; enemy_camps.json <c>farViewMeters</c>, Mark 2026-12-23: "need
	/// to see them frm even further away than the scavs themselves"): past <see cref="DetailViewMeters"/> as their far models
	/// (<see cref="CampPieceDistanceCull"/>), also before the host has stamped the camp.
	/// </summary>
	public static float FarViewMeters
	{
		get
		{
			EnsureLoaded();
			return _farViewMeters;
		}
	}

	/// <summary>Camp pieces draw in full detail (their own models and lights) inside this distance (metres; enemy_camps.json <c>detailViewMeters</c>).</summary>
	public static float DetailViewMeters
	{
		get
		{
			EnsureLoaded();
			return _detailViewMeters;
		}
	}

	static float _farViewMeters = DefaultFarViewMeters;
	static float _detailViewMeters = DefaultDetailViewMeters;

	public static IReadOnlyList<EnemyCampData> All
	{
		get
		{
			EnsureLoaded();
			return Camps;
		}
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		Camps.Clear();
		ById.Clear();
		_farViewMeters = DefaultFarViewMeters;
		_detailViewMeters = DefaultDetailViewMeters;

		if ( !TryLoadFromFile() )
			Log.Warning( "[EnemyCampCatalog] No enemy_camps.json — enemy camps unavailable." );
	}

	/// <summary>Read the layouts again (once per world load — <see cref="TerrainWorldManager"/>).</summary>
	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	/// <summary>
	/// The layout a world site of <paramref name="camp"/> uses: <paramref name="camp"/> itself, or, when it lists
	/// <see cref="EnemyCampData.Variants"/>, the one <paramref name="pick01"/> (0..1, seeded by the site) lands on.
	/// </summary>
	public static EnemyCampData PickVariant( EnemyCampData camp, float pick01 )
	{
		if ( camp?.Variants is not { Count: > 0 } )
			return camp;
		var index = Math.Clamp( (int)(pick01 * camp.Variants.Count), 0, camp.Variants.Count - 1 );
		return TryGet( camp.Variants[index], out var variant ) ? variant : camp;
	}

	public static bool TryGet( string campId, out EnemyCampData camp )
	{
		EnsureLoaded();
		camp = null;
		return !string.IsNullOrWhiteSpace( campId ) && ById.TryGetValue( campId.Trim(), out camp );
	}

	static bool TryLoadFromFile()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
				return false;

			var json = FileSystem.Mounted.ReadAllText( FilePath );
			var file = JsonSerializer.Deserialize<EnemyCampsFile>( json, JsonOptions );
			if ( file?.Camps is null || file.Camps.Count == 0 )
				return false;

			// 0 / missing = the defaults; the detail distance never passes the far one
			if ( file.DetailViewMeters > 0f )
				_detailViewMeters = Math.Clamp( file.DetailViewMeters, 20f, 2000f );
			if ( file.FarViewMeters > 0f )
				_farViewMeters = Math.Clamp( file.FarViewMeters, 20f, 4000f );
			_farViewMeters = Math.Max( _farViewMeters, _detailViewMeters );

			for ( var i = 0; i < file.Camps.Count; i++ )
			{
				var entry = file.Camps[i];
				if ( entry is null || string.IsNullOrWhiteSpace( entry.Id ) )
					continue;

				entry.Id = entry.Id.Trim();
				entry.Pieces ??= new List<EnemyCampPieceData>();
				entry.Entities ??= new List<EnemyCampEntityData>();
				entry.Variants ??= new List<string>();
				Camps.Add( entry );
				ById[entry.Id] = entry;
			}

			return Camps.Count > 0;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[EnemyCampCatalog] Failed to load {FilePath}: {ex.Message}" );
			return false;
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class EnemyCampsFile
	{
		public float FarViewMeters { get; set; }
		public float DetailViewMeters { get; set; }
		public List<EnemyCampData> Camps { get; set; } = new();
	}
}
