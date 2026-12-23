using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Levite vein sites (Mark 2026-12-13: "naturally occurring throughout the world ... locate veins of it by the patch on the
/// ground and the handful of small levite rocks and pebbles on the surface"). One site is three cluster kinds on one centre:
/// the vein (a mound of bare ore-stained ground with three mineable crystal sections, on a bare ground patch so the grass
/// stays off it), 2-3 small mineable levite rocks round it and 3-5 pebbles picked up by hand further out. The same site in
/// every land biome. Models and prefabs: <c>Blender/scripts/create_levite.py</c>.
/// </summary>
public sealed partial class TerrainWorldManager
{
	const string LeviteFolder = "prefabs/environment/shared/rocks/";

	/// <summary>Seed of the vein centres; the rocks and pebbles are satellites of it (<see cref="TerrainVegetationScatter.PropClusterOptions.CentreSeedSalt"/>).</summary>
	const int LeviteSeedSalt = 8900;

	[Property, Group( "Levite" ), Title( "Levite Sites Enabled" )]
	public bool LeviteSitesEnabled { get; set; } = true;

	/// <summary>One candidate site per cell this wide.</summary>
	[Property, Group( "Levite" ), Title( "Site Cell (m)" ), Range( 32f, 256f )]
	public float LeviteSiteCellMeters { get; set; } = 64f;

	/// <summary>Share of the cells that hold a site: 0.08 on 64 m cells is one site per ~225 m square.</summary>
	[Property, Group( "Levite" ), Title( "Site Chance (0–1)" ), Range( 0.005f, 1f )]
	public float LeviteSiteChance01 { get; set; } = 0.08f;

	/// <summary>Bare ground round the vein, from its centre.</summary>
	[Property, Group( "Levite" ), Title( "Bare Ground Radius (m)" ), Range( 1f, 6f )]
	public float LeviteBareGroundRadiusMeters { get; set; } = 2.4f;

	/// <summary>
	/// No vein where the ground round its mound (1.4 m) is steeper than this: the mound tilts with the ground only up to 30°, so
	/// a vein on a cliff hung off it (2026-12-23 placement pass: 9-13 % of the veins stood on more than 30°, the steepest 79°).
	/// Its rocks and pebbles leave the same centres out.
	/// </summary>
	[Property, Group( "Levite" ), Title( "Max Slope (deg)" ), Range( 0f, 90f )]
	public float LeviteMaxSlopeDegrees { get; set; } = 30f;

	/// <summary>No vein this near a scav camp or an abandoned structure (<see cref="WorldSiteClearance"/>; veins stood inside camps). 0 = off.</summary>
	[Property, Group( "Levite" ), Title( "Clear Of Camps And Structures (m)" ), Range( 0f, 200f )]
	public float LeviteClearOfSitesMeters { get; set; } = 40f;

	static readonly TerrainPreviewBiomeId[] LeviteBiomes =
	[
		TerrainPreviewBiomeId.CloverHills,
		TerrainPreviewBiomeId.RedwoodForest,
		TerrainPreviewBiomeId.AmberDunes,
		TerrainPreviewBiomeId.Mountain,
		TerrainPreviewBiomeId.AzureCoast,
		TerrainPreviewBiomeId.Blackwater,
	];

	/// <summary>The vein, rock and pebble kinds of every land biome (<c>world_find levite</c> flies to the nearest vein).</summary>
	TerrainVegetationScatter.PropClusterOptions[] BuildLeviteClusters()
	{
		const float veinRadius = 0.25f;
		var clusters = new List<TerrainVegetationScatter.PropClusterOptions>( LeviteBiomes.Length * 3 );
		foreach ( var biome in LeviteBiomes )
		{
			clusters.Add( new TerrainVegetationScatter.PropClusterOptions
			{
				Enabled = LeviteSitesEnabled,
				BiomeId = biome,
				Prefabs = [LeviteFolder + "levite_vein_v1.prefab"],
				Prefab = LeviteFolder + "levite_vein_v1.prefab",
				InstancePrefix = "veg_levite_vein",
				KindLabel = "levite",
				MaxSlopeDegrees = LeviteMaxSlopeDegrees,
				SlopeProbeMeters = 1.4f,
				ClearOfSitesMeters = LeviteClearOfSitesMeters,
				NoiseSeedSalt = LeviteSeedSalt,
				ClusterSpacingMeters = LeviteSiteCellMeters,
				ClusterChance01 = LeviteSiteChance01,
				ClusterSizeMin = 1,
				ClusterSizeMax = 1,
				ClusterRadiusMeters = veinRadius,
				ScaleMin = 0.9f,
				ScaleMax = 1.15f,
				MaxPerChunk = 2,
				WithTrees = true,
				TrunkClearanceMeters = 2.5f,
				// the mound lies on the slope, so its rim never floats on the downhill side
				AlignToGround = true,
				FootprintRadiusMeters = 1.4f,
				TilledPatchPadMeters = LeviteBareGroundRadiusMeters - veinRadius,
				PatchIsBare = true,
			} );
			clusters.Add( new TerrainVegetationScatter.PropClusterOptions
			{
				Enabled = LeviteSitesEnabled,
				BiomeId = biome,
				Prefabs =
				[
					LeviteFolder + "levite_rock1_v1.prefab",
					LeviteFolder + "levite_rock2_v1.prefab",
					LeviteFolder + "levite_rock3_v1.prefab",
				],
				Prefab = LeviteFolder + "levite_rock1_v1.prefab",
				InstancePrefix = "veg_levite_rock",
				KindLabel = "levite_rock",
				MaxSlopeDegrees = LeviteMaxSlopeDegrees,
				SlopeProbeMeters = 1.4f,
				ClearOfSitesMeters = LeviteClearOfSitesMeters,
				NoiseSeedSalt = LeviteSeedSalt + 1,
				CentreSeedSalt = LeviteSeedSalt,
				ClusterSpacingMeters = LeviteSiteCellMeters,
				ClusterChance01 = LeviteSiteChance01,
				ClusterSizeMin = 2,
				ClusterSizeMax = 3,
				ClusterInnerRadiusMeters = 2.2f,
				ClusterRadiusMeters = 4.5f,
				ScaleMin = 0.8f,
				ScaleMax = 1.2f,
				MaxPerChunk = 6,
				WithTrees = true,
				TrunkClearanceMeters = 1.2f,
				SinkMeters = 0.05f,
			} );
			clusters.Add( new TerrainVegetationScatter.PropClusterOptions
			{
				Enabled = LeviteSitesEnabled,
				BiomeId = biome,
				Prefabs =
				[
					LeviteFolder + "levite_pebble1_v1.prefab",
					LeviteFolder + "levite_pebble2_v1.prefab",
					LeviteFolder + "levite_pebble3_v1.prefab",
				],
				Prefab = LeviteFolder + "levite_pebble1_v1.prefab",
				InstancePrefix = "veg_levite_pebble",
				KindLabel = "levite_pebble",
				MaxSlopeDegrees = LeviteMaxSlopeDegrees,
				SlopeProbeMeters = 1.4f,
				ClearOfSitesMeters = LeviteClearOfSitesMeters,
				NoiseSeedSalt = LeviteSeedSalt + 2,
				CentreSeedSalt = LeviteSeedSalt,
				ClusterSpacingMeters = LeviteSiteCellMeters,
				ClusterChance01 = LeviteSiteChance01,
				ClusterSizeMin = 3,
				ClusterSizeMax = 5,
				ClusterInnerRadiusMeters = 2.4f,
				ClusterRadiusMeters = 7f,
				ScaleMin = 0.85f,
				ScaleMax = 1.25f,
				MaxPerChunk = 10,
				TrunkClearanceMeters = 0.6f,
			} );
		}
		return clusters.ToArray();
	}
}
