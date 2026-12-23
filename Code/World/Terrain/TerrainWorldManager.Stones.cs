using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Clover Hills stone (Mark 2026-11-02: "I dont see any stone spires in the terraintest, they should spawn throughout all of
/// clover hills, primarily in those clearings that we make (not mushed between trees etc). Also our other stone models are
/// missing as well!"; 2026-11: mineable rocks, sectioned spires and boulders; 2026-12-14: spires removed, row 235). Two layers, all
/// <see cref="TerrainVegetationScatter.PropClusterOptions"/> on the deterministic cluster grid (one cell per 64 m chunk at most),
/// all switched by **Vegetation - Clover — Scatter Rocks**:
///
/// | kind            | prefabs                                   | cell  | chance | per cluster | where                         | per km² (seed 1337) |
/// |-----------------|-------------------------------------------|-------|--------|-------------|-------------------------------|---------------------|
/// | stones          | pebble1–3 + rockpickup1 (hand harvest), rock_break1–4_v1 (pickaxe, 0.9–1.5 m) | Rock Cluster Spacing (50 m) | Rock Cluster Chance (0.7) | 2–5 | anywhere (prop range) | ~170 clusters, ~300 breakable rocks (half the members) |
/// | boulders        | rock_boulder1–3_v1 (~3 m, 4–6 sections)   | 64 m  | 0.12   | 1–2         | anywhere, 3.5 m off trunks    | 29.7 clusters       |
///
/// (Stones and boulders: cluster counts measured with <c>world_find</c> over the 21.4 km² of Clover Hills within 4 km of spawn,
/// seed 1337.)
///
/// Everything but the pebbles is a <see cref="MineableRock"/> (Blender/scripts/create_mineable_rocks.py: models, renders and
/// prefabs): the pickaxe breaks a rock_break in 4 hits into 3–5 stone; a boulder section takes 5 hits (3–5 stone), and every
/// section left resting on nothing bursts into stone bits that rain down. The sectioned boulders replace the old
/// scenery boulders (cloverhills_rock1–5, compiled leftovers without sources) at the same density: a rock that looks
/// mineable must be. The spire, small spire and foot boulder rows were removed 2026-12-14; their prefabs stay.
///
/// Boulders ride the large-tree pass (<c>WithTrees</c>: planted inside Tree Objects Range, kept until the chunk
/// unloads) so a landmark does not pop in at the 192 m prop range. An
/// untouched sectioned rock draws as ONE whole-skin model with LODs (<see cref="MineableRock.WholeRenderer"/>), not as its
/// sections. The hand-harvest stones (the pebble1–3 / rockpickup1 prefabs) draw
/// the four grey ovals <c>stone_drop1–4_v3</c> (0.31 m at scale 1, halved 2026-12-14: Mark "too large, they should be like 1/2 the size"), the same models a dropped
/// <c>resource_stone</c> draws; they and the mineable set wear <c>rock_gunmetal</c> (256 px, tiling 1) on UVs authored
/// at 2 m per tile = 128 texels / m (Blender/scripts/create_rock_gunmetal_texture.py).
/// </summary>
public sealed partial class TerrainWorldManager
{
	const string CloverRockFolder = "prefabs/environment/cloverHills/rocks/";

	/// <summary>
	/// The stone clusters when the scene lists none (a scene saved before the list existed loads it empty): the pebbles and
	/// rockpickup1 are the hand-harvest stones (stone_drop1–4_v3, 0.31 m); rock_break1–4 (0.9–1.5 m) among them break with the pickaxe - Mark
	/// 2026-11-02: "I dont want the big rocks to be hand harvestable anymore".
	/// </summary>
	static string[] DefaultCloverRockPrefabs =>
	[
		CloverRockFolder + "environment_cloverhills_pebble1.prefab",
		CloverRockFolder + "environment_cloverhills_pebble2.prefab",
		CloverRockFolder + "environment_cloverhills_pebble3.prefab",
		CloverRockFolder + "environment_rockpickup1.prefab",
		// Was the loose flint (Mark 2026-12-17); flint is gone (Mark 2026-12-23 Items tab), so this slot is a second rockpickup1:
		// each member picks its prefab by hash over this list, so the list keeps its length and every other stone stays put.
		CloverRockFolder + "environment_rockpickup1.prefab",
		CloverRockFolder + "rock_break1_v1.prefab",
		CloverRockFolder + "rock_break2_v1.prefab",
		CloverRockFolder + "rock_break3_v1.prefab",
		CloverRockFolder + "rock_break4_v1.prefab",
	];

	/// <summary>The stones a hand picks up (no pickaxe): the pebble clusters in the open and the stones round the trees.</summary>
	static readonly string[] CloverPebblePrefabs =
	[
		CloverRockFolder + "environment_cloverhills_pebble1.prefab",
		CloverRockFolder + "environment_cloverhills_pebble2.prefab",
		CloverRockFolder + "environment_cloverhills_pebble3.prefab",
		CloverRockFolder + "environment_rockpickup1.prefab",
		// Was the flint pickup (gone, Mark 2026-12-23 Items tab): a second rockpickup1 keeps the list length, so placement is unchanged.
		CloverRockFolder + "environment_rockpickup1.prefab",
	];

	[Property, Group( "Vegetation" ), Title( "Clover — Rock Prefabs" ), Description( "Stones in the rock clusters; each member picks one by hash. Empty = the built-in pebble1–3 + rockpickup1 (hand harvest) and rock_break1–4 (pickaxe)." )]
	public List<string> VegetationCloverRockPrefabs { get; set; } = [];

	string[] CloverRockPrefabs()
		=> VegetationCloverRockPrefabs is { Count: > 0 } ? VegetationCloverRockPrefabs.ToArray() : DefaultCloverRockPrefabs;

	/// <summary>Dev (<c>world_find</c>): planned centres of a prop cluster kind, or <c>camp</c> sites, within a radius — (x, y, ground) metres.</summary>
	internal List<Vector3> DevFindPlanned( string kind, float xMeters, float yMeters, float radiusMeters )
	{
		var result = new List<Vector3>();
		if ( _loadSettings is null || _backend is null || string.IsNullOrWhiteSpace( kind ) )
			return result;
		if ( string.Equals( kind, "camp", StringComparison.OrdinalIgnoreCase ) )
		{
			var forest = TerrainVegetationScatter.ForestPatchField.ForBiome( _loadSettings, BuildVegetationOptions(), TerrainPreviewBiomeId.CloverHills );
			foreach ( var site in EnemyCampSites.PlanSitesNear( _loadSettings, _backend, _loadSettings.WorldSeed, forest, xMeters, yMeters, radiusMeters ) )
				result.Add( new Vector3( site.X, site.Y, site.HeightMeters ) );
			return result;
		}
		if ( string.Equals( kind, "poi", StringComparison.OrdinalIgnoreCase ) )
			return DevFindPoiStructures( xMeters, yMeters, radiusMeters );
		if ( string.Equals( kind, "pipe", StringComparison.OrdinalIgnoreCase ) )
		{
			DevFindPipes( xMeters, yMeters, radiusMeters, result );
			return result;
		}
		TerrainVegetationScatter.FindClusterCenters( _loadSettings, _backend, BuildVegetationOptions(), kind.Trim(), xMeters, yMeters, radiusMeters, ChunkSizeMeters, result );
		return result;
	}

	/// <summary>Boulders (the table above). The stone spires were removed 2026-12-14.</summary>
	TerrainVegetationScatter.PropClusterOptions[] BuildStoneClusters() =>
	[
		new TerrainVegetationScatter.PropClusterOptions
		{
			Enabled = VegetationCloverRocksEnabled,
			BiomeId = TerrainPreviewBiomeId.CloverHills,
			Prefabs =
			[
				CloverRockFolder + "rock_boulder1_v1.prefab",
				CloverRockFolder + "rock_boulder2_v1.prefab",
				CloverRockFolder + "rock_boulder3_v1.prefab",
			],
			Prefab = CloverRockFolder + "rock_boulder1_v1.prefab",
			InstancePrefix = "veg_boulder",
			KindLabel = "boulder",
			NoiseSeedSalt = 8200,
			ClusterSpacingMeters = 64f,
			ClusterChance01 = 0.12f,
			ClusterSizeMin = 1,
			ClusterSizeMax = 2,
			ClusterRadiusMeters = 6f,
			ScaleMin = 0.85f,
			ScaleMax = 1.15f,
			MaxPerChunk = 4,
			WithTrees = true,
			TrunkClearanceMeters = 3.5f,
			FootprintRadiusMeters = 1.2f,
			SinkMeters = 0.15f,
		},
		// The stone spires (rock_spire1-7_v3), their small spires (rock_spirelet1-4_v1) and their foot boulders are gone from
		// Clover Hills (Mark, sheet row 235: "Remove stone spires altogether"; confirmed 2026-12-14). Their prefabs and models
		// stay in the project; nothing scatters them.
	];
}
