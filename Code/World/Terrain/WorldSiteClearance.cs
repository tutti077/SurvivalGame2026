using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Keeps the generated world's sites out of each other (2026-12-23, Mark's Game doc prompt: "Improve procedural POI placement,
/// vegetation distribution and terrain generation"). The scav camps, the abandoned structures, the crashed pods and the levite
/// veins each planned on their own grid and never looked at the others: measured offline on seeds 1337 and 42 (the sampler run
/// in a plain .NET harness, 8 km round spawn), 8 and 16 of ~75 structures stood within 250 m of a camp (the closest 12 m, a
/// shack inside a camp), 6 and 10 pods within 100 m of a camp or structure (the closest 6 m) and 7-12 levite veins within 40 m.
/// <list type="bullet">
/// <item>A structure POI row's <c>minMetersFromCamps</c> (<c>pois.json</c>) turns a candidate point that near a camp down, so
/// the cell takes its next point (<see cref="PoiSites"/>).</item>
/// <item>A scatter cluster kind with <see cref="TerrainVegetationScatter.PropClusterOptions.ClearOfSitesMeters"/> (the pods'
/// <c>minMetersFromStructures</c>, the levite veins) is not planted that near a camp or a structure.</item>
/// </list>
/// Camps never move for this (they are the oldest grid and their guards are saved by cell), and nothing here adds a site: a
/// structure only moves inside its own cell (same site key, so its saved chest and pieces follow it) and a pod or vein is only
/// left out. Pure and deterministic (the camp and structure planners are sampler + hashes), so every machine and every chunk
/// worker agrees. The rows and the Clover Hills forest field are bound once per world load (<see cref="Bind"/>, main thread),
/// and each planned cell is kept for the world, so the chunk workers that ask from the scatter never read a catalog or plan a
/// cell twice.
/// </summary>
public static class WorldSiteClearance
{
	sealed class Bound
	{
		public TerrainPreviewSettings Settings;
		public ITerrainPreviewBackend Backend;
		public TerrainVegetationScatter.ForestPatchField Forest;
		public (BiomePopulationEntry Entry, TerrainPreviewBiomeId Biome)[] Camps;
		public PoiStructureData[] Structures;
		/// <summary>Planned cells: (grid, cx, cy) -> site or none. Grid = camp row index, then structure rows after the camps. Under <see cref="CellsLock"/>.</summary>
		public readonly Dictionary<(int Grid, int Cx, int Cy), (bool Has, float X, float Y)> Cells = new();
		public readonly object CellsLock = new();
	}

	static volatile Bound _bound;

	/// <summary>
	/// World load (main thread, after the population and POI catalogs reloaded): the settings, sampler and Clover Hills forest
	/// field every site of this world is planned with (<see cref="TerrainWorldManager.TryGetPoiPlanning"/>'s own inputs).
	/// </summary>
	public static void Bind( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, in TerrainVegetationScatter.ForestPatchField forest )
	{
		if ( settings is null || backend is null )
		{
			_bound = null;
			return;
		}

		var camps = new List<(BiomePopulationEntry, TerrainPreviewBiomeId)>();
		foreach ( TerrainPreviewBiomeId biome in Enum.GetValues<TerrainPreviewBiomeId>() )
		{
			if ( biome is TerrainPreviewBiomeId.None or TerrainPreviewBiomeId.Water )
				continue;
			foreach ( var entry in BiomePopulationCatalog.GetEntries( biome ) )
			{
				if ( entry.CampId is not null )
					camps.Add( (entry, biome) );
			}
		}

		var structures = new List<PoiStructureData>();
		foreach ( var row in PoiCatalog.Structures )
			structures.Add( row );

		_bound = new Bound
		{
			Settings = settings,
			Backend = backend,
			Forest = forest,
			Camps = camps.ToArray(),
			Structures = structures.ToArray(),
		};
	}

	/// <summary>A scav camp of this world stands within <paramref name="meters"/> of the point (metres). False before a world is bound.</summary>
	public static bool IsNearCamp( TerrainPreviewSettings settings, float xMeters, float yMeters, float meters )
	{
		var bound = _bound;
		if ( !Matches( bound, settings ) || meters <= 0f )
			return false;
		for ( var i = 0; i < bound.Camps.Length; i++ )
		{
			if ( IsNearGrid( bound, i, bound.Camps[i].Entry.SpacingMeters, xMeters, yMeters, meters ) )
				return true;
		}
		return false;
	}

	/// <summary>
	/// <see cref="IsNearCamp(TerrainPreviewSettings, float, float, float)"/> for a planner that has its own sampler and forest
	/// field (the structure POIs, main thread): settings that are not the bound world's (an editor preview) are planned here
	/// directly from the population catalog, without the cell cache.
	/// </summary>
	public static bool IsNearCamp( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, in TerrainVegetationScatter.ForestPatchField forest, float xMeters, float yMeters, float meters )
	{
		if ( settings is null || backend is null || meters <= 0f )
			return false;
		var bound = _bound;
		if ( Matches( bound, settings ) )
			return IsNearCamp( settings, xMeters, yMeters, meters );

		foreach ( var site in EnemyCampSites.PlanSitesNear( settings, backend, settings.WorldSeed, forest, xMeters, yMeters, meters ) )
		{
			var dx = site.X - xMeters;
			var dy = site.Y - yMeters;
			if ( (dx * dx) + (dy * dy) < meters * meters )
				return true;
		}
		return false;
	}

	/// <summary>A scav camp or a structure POI of this world stands within <paramref name="meters"/> of the point (metres).</summary>
	public static bool IsNearCampOrStructure( TerrainPreviewSettings settings, float xMeters, float yMeters, float meters )
	{
		if ( IsNearCamp( settings, xMeters, yMeters, meters ) )
			return true;
		var bound = _bound;
		if ( !Matches( bound, settings ) )
			return false;
		for ( var i = 0; i < bound.Structures.Length; i++ )
		{
			if ( IsNearGrid( bound, bound.Camps.Length + i, bound.Structures[i].SpacingMeters, xMeters, yMeters, meters ) )
				return true;
		}
		return false;
	}

	/// <summary>
	/// The bound world: the same settings object, or the same seed (a chunk worker may hold the manager's settings from before a
	/// cache rebuild; the camps and structures themselves are always planned from the load's settings, the bound ones).
	/// </summary>
	static bool Matches( Bound bound, TerrainPreviewSettings settings )
		=> bound is not null && settings is not null && (ReferenceEquals( bound.Settings, settings ) || bound.Settings.WorldSeed == settings.WorldSeed);

	static bool IsNearGrid( Bound bound, int grid, float spacingMeters, float x, float y, float meters )
	{
		var spacing = Math.Clamp( spacingMeters, 64f, 4000f );
		var loX = (int)MathF.Floor( (x - meters) / spacing );
		var hiX = (int)MathF.Floor( (x + meters) / spacing );
		var loY = (int)MathF.Floor( (y - meters) / spacing );
		var hiY = (int)MathF.Floor( (y + meters) / spacing );
		var limitSq = meters * meters;
		for ( var cy = loY; cy <= hiY; cy++ )
		{
			for ( var cx = loX; cx <= hiX; cx++ )
			{
				var cell = Cell( bound, grid, cx, cy );
				if ( !cell.Has )
					continue;
				var dx = cell.X - x;
				var dy = cell.Y - y;
				if ( (dx * dx) + (dy * dy) < limitSq )
					return true;
			}
		}
		return false;
	}

	/// <summary>A cell from the cache, planned on a miss outside the lock (pure, so two workers planning the same cell agree).</summary>
	static (bool Has, float X, float Y) Cell( Bound bound, int grid, int cx, int cy )
	{
		lock ( bound.CellsLock )
		{
			if ( bound.Cells.TryGetValue( (grid, cx, cy), out var known ) )
				return known;
		}
		var planned = PlanCell( bound, grid, cx, cy );
		lock ( bound.CellsLock )
			bound.Cells[(grid, cx, cy)] = planned;
		return planned;
	}

	/// <summary>The same planners the camps and structures stamp from (<see cref="EnemyCampSites.TryPlanSite"/>, <see cref="PoiSites.TryPlanSite"/>).</summary>
	static (bool Has, float X, float Y) PlanCell( Bound bound, int grid, int cx, int cy )
	{
		var settings = bound.Settings;
		if ( grid < bound.Camps.Length )
		{
			var (entry, biome) = bound.Camps[grid];
			return EnemyCampSites.TryPlanSite( settings, bound.Backend, settings.WorldSeed, entry, biome, bound.Forest, cx, cy, out var camp )
				? (true, camp.X, camp.Y)
				: (false, 0f, 0f);
		}

		var row = bound.Structures[grid - bound.Camps.Length];
		return PoiSites.TryPlanSite( settings, bound.Backend, settings.WorldSeed, row, bound.Forest, cx, cy, out var site )
			? (true, site.X, site.Y)
			: (false, 0f, 0f);
	}
}
