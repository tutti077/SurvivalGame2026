namespace Survival;

/// <summary>
/// Fallen, rotted, mossy logs in Clover Hills (Mark 2026-12-02: "We need to add some fallen/rotted trees to clover hills.
/// Should be kinda mossy looking, same color as our grass so it doesnt stick out like a sore thumb. These should not be
/// physics objects and if the ground underneath them is destroyed they just turn into raw wood").
///
/// | prefabs (trees/fallenLogs/)        | cell | chance                         | per cluster | where                              |
/// |------------------------------------|------|--------------------------------|-------------|------------------------------------|
/// | fallen_log1-3_v1 (5.2-7.4 m, ×0.85-1.15) | 64 m | 0.5 in the forest, × 0.4 in clearings | 1 | 4.5 m off any trunk, lying on the slope |
///
/// About one log per two chunks under the trees and one per five in the open. A <see cref="TerrainVegetationScatter.PropClusterOptions"/>
/// on the large-tree pass (planted with the trees, kept until the chunk unloads), switched with the other Clover props by
/// **Vegetation - Clover — Scatter Rocks**. Each log lies on the ground's slope
/// (<see cref="TerrainVegetationScatter.PropClusterOptions.AlignToGround"/>, the plane through four samples 3.3 m out) and
/// 0.15 m (× scale) into it. Static collider, no rigidbody; the axe chops it into 4-6 wood and digging the ground under it
/// (<see cref="FallenLog"/>) does the same; either way it is gone for good (<see cref="ChopableTree.PersistGone"/>).
/// Models, textures and prefabs: Blender/scripts/create_fallen_logs.py.
/// </summary>
public sealed partial class TerrainWorldManager
{
	const string CloverFallenLogFolder = "prefabs/environment/cloverHills/trees/fallenLogs/";

	TerrainVegetationScatter.PropClusterOptions[] BuildFallenLogClusters() =>
	[
		new TerrainVegetationScatter.PropClusterOptions
		{
			Enabled = VegetationCloverRocksEnabled,
			BiomeId = TerrainPreviewBiomeId.CloverHills,
			Prefabs =
			[
				CloverFallenLogFolder + "fallen_log1_v1.prefab",
				CloverFallenLogFolder + "fallen_log2_v1.prefab",
				CloverFallenLogFolder + "fallen_log3_v1.prefab",
			],
			Prefab = CloverFallenLogFolder + "fallen_log1_v1.prefab",
			InstancePrefix = "veg_fallenlog",
			KindLabel = "fallenlog",
			NoiseSeedSalt = 8400,
			ClusterSpacingMeters = 64f,
			ClusterChance01 = 0.5f,
			// trees fall where trees are: under the forest patches the full chance, in the open 40 % of it
			ClearingChanceMul01 = 0.4f,
			ClusterSizeMin = 1,
			ClusterSizeMax = 1,
			ClusterRadiusMeters = 6f,
			ScaleMin = 0.85f,
			ScaleMax = 1.15f,
			MaxPerChunk = 2,
			WithTrees = true,
			TrunkClearanceMeters = 4.5f,
			FootprintRadiusMeters = 3.3f,
			SinkMeters = 0.15f,
			AlignToGround = true,
		},
	];
}
