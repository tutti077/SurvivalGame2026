using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Redwood Forest ground scatter (Mark 2026-11-16, trailer pass), all on the same deterministic cluster grid as the Clover
/// stones and forage (<see cref="TerrainVegetationScatter.PropClusterOptions"/>, one cell per 64 m chunk at most):
///
/// | kind        | prefabs                              | cell | chance | per cluster | notes                                         |
/// |-------------|--------------------------------------|------|--------|-------------|-----------------------------------------------|
/// | boulders    | redwood_slab1–5_v1 (4–8.5 m, mineable) | 64 m | 0.30   | 1–2         | flat, half buried, 0.5–1 m skirt under ground |
/// | sword ferns | fern_sword1–4_v1 (0.45–0.9 m)        | 16 m | 0.70   | 2–5         | decorative carpet                             |
/// | fiddleheads | fiddlehead1–3_v1 (~0.4 m, ×2.2–2.8 → 0.6–1.0 m) | 40 m | 0.45 | 1–3 | hand harvest: 2–3 food_fiddlehead, 300 s; each drops as the plant that stood there |
/// | raspberry   | raspberry_bush1–3_v1 (1.1–1.4 m)     | 90 m | 0.35   | 1–2         | hand harvest: 2–4 food_raspberry, 600 s       |
/// | iron rocks  | iron_boulder1–4_v1 (1.4–3.2 m)       | 64 m | 0.10   | 1–2         | mineable, resource_oreIron (see below)        |
/// | big iron    | iron_boulder_big1–3_v1 (5.6–7.3 m)   | 64 m | 0.03   | 1           | rare, sections in two layers                  |
/// | iron veins  | iron_vein1–3_v1 (7–12 m long)        | 64 m | 0.06   | 1           | long low ridges, ~60 % under the ground line  |
///
/// The plants ride the forage switch and density (**Vegetation - Forage**); the boulders have their own switch.
///
/// Large trees (the Redwood profile in <see cref="BuildVegetationOptions"/>): redwood1–5_v2 (81–101 m, ~3x the elm, 4.8–6.6 m
/// trunks, dense crowns over the top ~45 %; redwood2 / 4 with long horizontal limbs — Mark 2026-11-16: "3x taller than the
/// elm ... more brush at the top ... a dark and creepy forest") listed twice and fir1–4_v1 (Douglas fir, 18–29 m) once, one
/// tree per 15 m block (CellStride 3) at Redwood — Density 0.225 (halved twice 2026-11-23: "far far too many"; the forest's dark is the
/// biome air in data/biome_atmosphere.json, not the tree count). Both fell into a log that splits.
///
/// Iron (Mark 2026-12-23, iron ore had no source: rust-streaked boulders in the Redwood Forest, any pickaxe, 2 to 4 ore -
/// "Sounds good, I'll want some bigger ones too, like far bigger even. Some of those can be partially underground like
/// iron veins"): three kinds on their own salts (8500 / 8600 / 8800), so no slab, fern or tree moves. Every mined section
/// gives 2–4 resource_oreIron (a one-section small boulder 2–4 in all, the big ones 10–14 sections), whatever the pickaxe
/// (<see cref="MineableRock"/> has no tier gate). The veins lie on the ground's slope (<c>AlignToGround</c>); how deep they
/// are buried is in the model (only ~40 % of a vein's height is above its origin). Switch and density:
/// **Redwood — Iron Rocks** / **Redwood — Iron Density**. Drawn out to the tree objects range like the Clover boulders, not
/// only inside the pickup range (<see cref="IsPickupPlan"/>).
///
/// Models: Blender/scripts/create_redwood_trees.py, create_redwood_boulders.py and create_redwood_plants.py; the iron rocks
/// Tools/item_models/iron_rock_models.py (plain Python).
/// </summary>
public sealed partial class TerrainWorldManager
{
	const string RedwoodRockFolder = "prefabs/environment/redwoodForest/rocks/";
	const string RedwoodPlantFolder = "prefabs/environment/redwoodForest/groundFoliage/";
	const string RedwoodTreeFolder = "prefabs/environment/redwoodForest/trees/";

	/// <summary>The large trees when the scene lists none (a scene saved before the list existed loads it empty).</summary>
	static string[] DefaultRedwoodTreePrefabs
	{
		get
		{
			var list = new List<string>();
			for ( var pass = 0; pass < 2; pass++ )
			{
				for ( var i = 1; i <= 5; i++ )
					list.Add( $"{RedwoodTreeFolder}environment_redwood{i}_v2.prefab" );
			}
			for ( var i = 1; i <= 4; i++ )
				list.Add( $"{RedwoodTreeFolder}environment_fir{i}_v1.prefab" );
			return list.ToArray();
		}
	}

	string[] RedwoodTreePrefabs()
		=> VegetationRedwoodTreePrefabs is { Count: > 0 } ? VegetationRedwoodTreePrefabs.ToArray() : DefaultRedwoodTreePrefabs;

	[Property, Group( "Vegetation" ), Title( "Redwood — Scatter Boulders" )]
	public bool VegetationRedwoodBouldersEnabled { get; set; } = true;

	[Property, Group( "Vegetation" ), Title( "Redwood — Iron Rocks" ), Description( "The mineable iron ore boulders, big boulders and veins (resource_oreIron)." )]
	public bool VegetationRedwoodIronEnabled { get; set; } = true;

	[Property, Group( "Vegetation" ), Title( "Redwood — Iron Density" ), Range( 0f, 3f ), Step( 0.05f ), Description( "Multiplies the three iron kinds' cluster chances (boulders 0.10, big 0.03, veins 0.06 per 64 m cell at 1)." )]
	public float VegetationRedwoodIronDensity { get; set; } = 1f;

	const string RedwoodIronKind = "rwironrock";
	const string RedwoodIronBigKind = "rwironrockbig";
	const string RedwoodIronVeinKind = "rwironrockvein";

	/// <summary>The redwood iron kinds: mineable landmarks, not pickups (they stand to the tree objects range).</summary>
	static bool IsRedwoodIronKind( string kind ) => kind is RedwoodIronKind or RedwoodIronBigKind or RedwoodIronVeinKind;

	TerrainVegetationScatter.PropClusterOptions[] BuildRedwoodClusters()
	{
		var iron = VegetationRedwoodIronEnabled && VegetationRedwoodIronDensity > 1e-3f;
		var ironDensity = Math.Clamp( VegetationRedwoodIronDensity, 0f, 3f );

		TerrainVegetationScatter.PropClusterOptions Iron( string kind, string[] names, int salt, float chance, int sizeMax, float radius, int maxPerChunk,
			float scaleMin, float scaleMax, float trunkClearance, float footprint, float sink, bool alignToGround = false )
		{
			var prefabs = new string[names.Length];
			for ( var i = 0; i < names.Length; i++ )
				prefabs[i] = RedwoodRockFolder + names[i] + ".prefab";

			return new TerrainVegetationScatter.PropClusterOptions
			{
				Enabled = iron,
				BiomeId = TerrainPreviewBiomeId.RedwoodForest,
				Prefabs = prefabs,
				Prefab = prefabs[0],
				InstancePrefix = "veg_" + kind,   // "rock" in the name: stone footsteps (PlayerMovement.FootstepSurfaceOf)
				KindLabel = kind,
				NoiseSeedSalt = salt,
				ClusterSpacingMeters = 64f,
				ClusterChance01 = Math.Clamp( chance * ironDensity, 0f, 1f ),
				ClusterSizeMin = 1,
				ClusterSizeMax = sizeMax,
				ClusterRadiusMeters = radius,
				ScaleMin = scaleMin,
				ScaleMax = scaleMax,
				MaxPerChunk = maxPerChunk,
				WithTrees = true,
				TrunkClearanceMeters = trunkClearance,
				FootprintRadiusMeters = footprint,
				SinkMeters = sink,
				AlignToGround = alignToGround,
			};
		}
		var density = Math.Clamp( VegetationForageDensity01, 0f, 2f );
		var plants = VegetationForageEnabled && density > 1e-3f;

		TerrainVegetationScatter.PropClusterOptions Plant( string kind, string[] names, int salt, float spacing, float chance, int sizeMin, int sizeMax, float radius, int maxPerChunk, float scaleMin = 0.85f, float scaleMax = 1.2f )
		{
			var prefabs = new string[names.Length];
			for ( var i = 0; i < names.Length; i++ )
				prefabs[i] = RedwoodPlantFolder + names[i] + ".prefab";

			return new TerrainVegetationScatter.PropClusterOptions
			{
				Enabled = plants,
				BiomeId = TerrainPreviewBiomeId.RedwoodForest,
				Prefabs = prefabs,
				Prefab = prefabs[0],
				InstancePrefix = "veg_" + kind,
				KindLabel = kind,
				NoiseSeedSalt = salt,
				ClusterSpacingMeters = spacing,
				ClusterChance01 = Math.Clamp( chance * density, 0f, 1f ),
				ClusterSizeMin = sizeMin,
				ClusterSizeMax = sizeMax,
				ClusterRadiusMeters = radius,
				ScaleMin = scaleMin,
				ScaleMax = scaleMax,
				MaxPerChunk = maxPerChunk,
			};
		}

		return
		[
			Plant( "swordfern", ["fern_sword1_v1", "fern_sword2_v1", "fern_sword3_v1", "fern_sword4_v1"], 9310, 16f, 0.7f, 2, 5, 3f, 60 ),
			Plant( "fiddlehead", ["fiddlehead1_v1", "fiddlehead2_v1", "fiddlehead3_v1"], 9320, 40f, 0.45f, 1, 3, 1.5f, 12, scaleMin: 2.2f, scaleMax: 2.8f ),   // Mark 2026-11-24: "fiddleheads too small"
			Plant( "raspberry", ["raspberry_bush1_v1", "raspberry_bush2_v1", "raspberry_bush3_v1"], 9330, 90f, 0.35f, 1, 2, 2.5f, 6 ),
			new TerrainVegetationScatter.PropClusterOptions
			{
				Enabled = VegetationRedwoodBouldersEnabled,
				BiomeId = TerrainPreviewBiomeId.RedwoodForest,
				Prefabs =
				[
					RedwoodRockFolder + "redwood_slab1_v1.prefab",
					RedwoodRockFolder + "redwood_slab2_v1.prefab",
					RedwoodRockFolder + "redwood_slab3_v1.prefab",
					RedwoodRockFolder + "redwood_slab4_v1.prefab",
					RedwoodRockFolder + "redwood_slab5_v1.prefab",
				],
				Prefab = RedwoodRockFolder + "redwood_slab1_v1.prefab",
				InstancePrefix = "veg_rwslab",
				KindLabel = "rwslab",
				NoiseSeedSalt = 8400,
				ClusterSpacingMeters = 64f,
				ClusterChance01 = 0.3f,
				ClusterSizeMin = 1,
				ClusterSizeMax = 2,
				ClusterRadiusMeters = 9f,
				ScaleMin = 0.85f,
				ScaleMax = 1.2f,
				MaxPerChunk = 4,
				WithTrees = true,
				TrunkClearanceMeters = 4.5f,
				FootprintRadiusMeters = 1.5f,
				SinkMeters = 0.1f,
			},
			// Iron (Mark 2026-12-23). Boulders about a third as often as the slab clusters (0.10 against 0.30), 1.4-3.2 m,
			// sat down on a slope by the lowest of six ground points 1 m out.
			Iron( RedwoodIronKind, ["iron_boulder1_v1", "iron_boulder2_v1", "iron_boulder3_v1", "iron_boulder4_v1"], 8500, 0.10f, 2, 6f, 3,
				0.85f, 1.15f, trunkClearance: 4f, footprint: 1f, sink: 0.05f ),
			// "like far bigger even": 5.6-7.3 m across and up to 3.7 m tall, one in ~33 cells
			Iron( RedwoodIronBigKind, ["iron_boulder_big1_v1", "iron_boulder_big2_v1", "iron_boulder_big3_v1"], 8600, 0.03f, 1, 4f, 1,
				0.9f, 1.1f, trunkClearance: 7f, footprint: 2.6f, sink: 0.1f ),
			// "partially underground like iron veins": 7-12 m ridges lying on the slope, one in ~17 cells
			Iron( RedwoodIronVeinKind, ["iron_vein1_v1", "iron_vein2_v1", "iron_vein3_v1"], 8800, 0.06f, 1, 5f, 1,
				0.9f, 1.1f, trunkClearance: 5.5f, footprint: 3f, sink: 0.05f, alignToGround: true ),
		];
	}
}
