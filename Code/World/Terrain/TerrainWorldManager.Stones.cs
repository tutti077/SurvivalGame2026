using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Clover Hills stone (Mark 2026-11-02: "I dont see any stone spires in the terraintest, they should spawn throughout all of
/// clover hills, primarily in those clearings that we make (not mushed between trees etc). Also our other stone models are
/// missing as well!"; 2026-11: mineable rocks, sectioned spires and boulders). Three layers, all
/// <see cref="TerrainVegetationScatter.PropClusterOptions"/> on the deterministic cluster grid (one cell per 64 m chunk at most),
/// all switched by **Vegetation - Clover — Scatter Rocks**:
///
/// | kind            | prefabs                                   | cell  | chance | per cluster | where                         | per km² (seed 1337) |
/// |-----------------|-------------------------------------------|-------|--------|-------------|-------------------------------|---------------------|
/// | stones          | pebble1–3 + rockpickup1 (hand harvest), rock_break1–4_v1 (pickaxe, 0.9–1.5 m) | Rock Cluster Spacing (50 m) | Rock Cluster Chance (0.7) | 2–5 | anywhere (prop range) | ~170 clusters, ~300 breakable rocks (half the members) |
/// | boulders        | rock_boulder1–3_v1 (~3 m, 4–6 sections)   | 64 m  | 0.12   | 1–2         | anywhere, 3.5 m off trunks    | 29.7 clusters       |
/// | stone spires    | rock_spire1–7_v3 (26–41 m authored, ×1.15, ~10 wedge chunks) | 32 m | 0.35 | 1          | clearings only (16 m disc), not in meadows | 86 |
/// | small spires    | rock_spirelet1–4_v1 (8–15 m, 5 chunks, width × 1.5) | the spire's | half the spires | 1–3 | 13–24 m from their spire | 92 |
/// | foot boulders   | rock_boulder1–3_v1 at 0.9–2.1 (2.7–6.5 m) | the spire's | 70 % of the spires | 2–4 | 10–21 m from their spire | 180 |
///
/// (Stones and boulders: cluster counts measured with <c>world_find</c> over the 21.4 km² of Clover Hills within 4 km of spawn,
/// seed 1337. The spire rows: counted over 2.24 km² of Clover Hills round spawn, 2026-12-01.)
///
/// Spire clusters (Mark 2026-12-01: "numerous enough that players can grapple across the whole biome ... I still want
/// clearings ... where there's no trees or spires but i want them to be shorter in distance"): the grid is half a chunk, the
/// small spires and foot boulders are satellite rows on the spires' own centres, and no cluster stands in a meadow (the
/// meadow field over 0.58: 26 % of the clearing ground, blobs ~50 m across). With the trees, 99.2 % of Clover Hills ground
/// is within one grapple length (60 m) of something to hook; the widest hole is 99 m from anything.
///
/// Everything but the pebbles is a <see cref="MineableRock"/> (Blender/scripts/create_mineable_rocks.py: models, renders and
/// prefabs): the pickaxe breaks a rock_break in 4 hits into 3–5 stone; a boulder section takes 5 hits (3–5 stone), a spire
/// chunk 5 (4–6 stone), a small spire's chunk 4 (3–5), and every section left resting on nothing bursts into stone bits
/// that rain down (2–4 / 3–4 / 2–3 stone each). Spires are grapple targets (prefab and section tag <c>grapple</c>, static mesh collider per section; Mark
/// 2026-11-02: "the goal is for players to grapple them"), are twice as wide as authored (height unchanged), 40 % stand
/// straight up and the rest lean 5–15° toward a hashed heading (2026-11-04), and stand at the lowest ground under their
/// 9 m (4.5 m × width × scale) footprint ring, 1 m (× scale) plus that ring × sin(lean) deeper still, so no side floats
/// (<see cref="TerrainVegetationScatter.PropClusterOptions.FootprintRadiusMeters"/>). The sectioned boulders replace the old
/// scenery boulders (cloverhills_rock1–5, compiled leftovers without sources) at the same density: a rock that looks
/// mineable must be.
///
/// Boulders and spires ride the large-tree pass (<c>WithTrees</c>: planted inside Tree Objects Range, kept until the chunk
/// unloads) so a landmark does not pop in at the 192 m prop range; the three spire rows are also in the far ring. An
/// untouched sectioned rock draws as ONE whole-skin model with LODs (<see cref="MineableRock.WholeRenderer"/>), not as its
/// sections. A clearing is where the forest-patch noise is under
/// Forest Patch Threshold — the planner never puts a large tree there — so a spire whose centre and a 16 m ring are all
/// clearing stands in open grass with no trunk against it. The hand-harvest stones (the pebble1–3 / rockpickup1 prefabs) draw
/// the four grey ovals <c>stone_drop1–4_v2</c> (0.36–0.5 m, Mark 2026-11-24), the same models a dropped
/// <c>resource_stone</c> draws; they and the mineable set wear <c>rock_gunmetal</c> (256 px, tiling 1) on UVs authored
/// at 2 m per tile = 128 texels / m (Blender/scripts/create_rock_gunmetal_texture.py).
/// </summary>
public sealed partial class TerrainWorldManager
{
	const string CloverRockFolder = "prefabs/environment/cloverHills/rocks/";

	/// <summary>
	/// The stone clusters when the scene lists none (a scene saved before the list existed loads it empty): the pebbles and
	/// rockpickup1 are the hand-harvest stones (stone_drop1–4_v2, 0.36–0.5 m); rock_break1–4 (0.9–1.5 m) among them break with the pickaxe - Mark
	/// 2026-11-02: "I dont want the big rocks to be hand harvestable anymore".
	/// </summary>
	static string[] DefaultCloverRockPrefabs =>
	[
		CloverRockFolder + "environment_cloverhills_pebble1.prefab",
		CloverRockFolder + "environment_cloverhills_pebble2.prefab",
		CloverRockFolder + "environment_cloverhills_pebble3.prefab",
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

	/// <summary>Boulders and stone spires (the table above).</summary>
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
		new TerrainVegetationScatter.PropClusterOptions
		{
			Enabled = VegetationCloverRocksEnabled,
			BiomeId = TerrainPreviewBiomeId.CloverHills,
			Prefabs =
			[
				CloverRockFolder + "rock_spire1_v3.prefab",
				CloverRockFolder + "rock_spire2_v3.prefab",
				CloverRockFolder + "rock_spire3_v3.prefab",
				CloverRockFolder + "rock_spire4_v3.prefab",
				CloverRockFolder + "rock_spire5_v3.prefab",
				CloverRockFolder + "rock_spire6_v3.prefab",
				CloverRockFolder + "rock_spire7_v3.prefab",
			],
			Prefab = CloverRockFolder + "rock_spire1_v3.prefab",
			InstancePrefix = "veg_spire",
			KindLabel = "spire",
			NoiseSeedSalt = SpireSeedSalt,
			ClusterSpacingMeters = SpireCellMeters,
			ClusterChance01 = SpireChance01,
			ClusterSizeMin = 1,
			ClusterSizeMax = 1,
			ClusterRadiusMeters = 0.25f,
			// 15 % thicker and longer than the authored needles (Mark 2026-11-03); footprint and sink follow the scale
			ScaleMin = 0.85f * 1.15f,
			ScaleMax = 1.15f * 1.15f,
			MaxPerChunk = 4,
			WithTrees = true,
			ClearingRadiusMeters = SpireClearingMeters,
			MeadowThreshold01 = SpireMeadowThreshold01,
			MeadowWavelengthMeters = SpireMeadowWavelengthMeters,
			FootprintRadiusMeters = 4.5f,
			SinkMeters = 1f,
			// Twice as wide (height unchanged) and only a little variation in angle, some straight up (Mark 2026-11-04: "some
			// of the spires should be straight up … still far too skinny, make them 2x as thick and dont angle them as much")
			ThicknessMul = 2f,
			LeanUprightChance01 = 0.4f,
			LeanMinDegrees = 5f,
			LeanMaxDegrees = 15f,
			// Seen as far as the trees: past Tree Objects Range the far ring draws rock_spireN_v3_far.vmdl (Mark 2026-11-03)
			FarRing = true,
		},
		// The cluster round a spire (Mark 2026-12-01: "clusters of spires, with some being much smaller, just kinda boulders next
		// to the spire"): satellite kinds on the spires' own centres (CentreSeedSalt). Half the spires get 1-3 small spires
		// 13-24 m out, 70 % get 2-4 mineable boulders 10-21 m out; both go to the far ring with their spire.
		new TerrainVegetationScatter.PropClusterOptions
		{
			Enabled = VegetationCloverRocksEnabled,
			BiomeId = TerrainPreviewBiomeId.CloverHills,
			Prefabs =
			[
				CloverRockFolder + "rock_spirelet1_v1.prefab",
				CloverRockFolder + "rock_spirelet2_v1.prefab",
				CloverRockFolder + "rock_spirelet3_v1.prefab",
				CloverRockFolder + "rock_spirelet4_v1.prefab",
			],
			Prefab = CloverRockFolder + "rock_spirelet1_v1.prefab",
			InstancePrefix = "veg_spirelet",
			KindLabel = "spirelet",
			NoiseSeedSalt = 8310,
			CentreSeedSalt = SpireSeedSalt,
			ClusterSpacingMeters = SpireCellMeters,
			ClusterChance01 = SpireChance01 * 0.5f,
			ClusterSizeMin = 1,
			ClusterSizeMax = 3,
			ClusterInnerRadiusMeters = 13f,
			ClusterRadiusMeters = 24f,
			ScaleMin = 0.85f,
			ScaleMax = 1.3f,
			MaxPerChunk = 12,
			WithTrees = true,
			ClearingRadiusMeters = SpireClearingMeters,
			MeadowThreshold01 = SpireMeadowThreshold01,
			MeadowWavelengthMeters = SpireMeadowWavelengthMeters,
			TrunkClearanceMeters = 5f,
			FootprintRadiusMeters = 2f,
			SinkMeters = 0.5f,
			ThicknessMul = 1.5f,
			LeanUprightChance01 = 0.3f,
			LeanMinDegrees = 5f,
			LeanMaxDegrees = 20f,
			FarRing = true,
		},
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
			InstancePrefix = "veg_spirerock",
			KindLabel = "spirerock",
			NoiseSeedSalt = 8320,
			CentreSeedSalt = SpireSeedSalt,
			ClusterSpacingMeters = SpireCellMeters,
			ClusterChance01 = SpireChance01 * 0.7f,
			ClusterSizeMin = 2,
			ClusterSizeMax = 4,
			ClusterInnerRadiusMeters = 10f,
			ClusterRadiusMeters = 21f,
			// 2.7 - 6.5 m: from a boulder a pawn climbs to one that hides a camp
			ScaleMin = 0.9f,
			ScaleMax = 2.1f,
			MaxPerChunk = 16,
			WithTrees = true,
			ClearingRadiusMeters = SpireClearingMeters,
			MeadowThreshold01 = SpireMeadowThreshold01,
			MeadowWavelengthMeters = SpireMeadowWavelengthMeters,
			TrunkClearanceMeters = 3.5f,
			FootprintRadiusMeters = 1.2f,
			SinkMeters = 0.2f,
			FarRing = true,
		},
	];

	// The spire grid, shared by the spire row and its two satellite rows (they must agree, or a satellite loses its spire)
	const int SpireSeedSalt = 8300;
	/// <summary>Half a chunk: up to four clusters per chunk, so a clearing holds a spire every ~50 m (grapple range 60 m).</summary>
	const float SpireCellMeters = 32f;
	const float SpireChance01 = 0.35f;
	/// <summary>The centre and a ring this wide are clearing (no large tree is planned there).</summary>
	const float SpireClearingMeters = 16f;
	/// <summary>No spire cluster where the meadow field is above this: the open meadows, ~a quarter of the clearing ground in blobs ~50 m across.</summary>
	const float SpireMeadowThreshold01 = 0.58f;
	const float SpireMeadowWavelengthMeters = 160f;
}
