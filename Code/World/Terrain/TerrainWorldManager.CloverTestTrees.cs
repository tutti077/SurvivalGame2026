namespace Survival;

/// <summary>
/// Clover Hills TEST trees (Mark 2026-12-01: "clean up our clover hills implementation ... scale up the trees 3x ...
/// more variations of the small trees that are kinda in between the big and the small. This is just a test so don't
/// overwrite anything model wise"). One switch, <see cref="VegetationCloverTestTrees"/>:
/// <list type="bullet">
/// <item>off - Clover Hills plants <c>Clover — Tree Prefabs</c> (the v76 elms) exactly as before;</item>
/// <item>on - it plants the v77 set from <c>trees/elmTest/</c> (Blender/scripts/create_elm_tree_test.py: limbs that
/// taper out into the leaves, leaf cards with no stem) at the scales below, on a tree grid 3x as wide so the giant
/// crowns overlap as much as the old ones did.</item>
/// </list>
/// The scales are the same numbers the generator divided its bark UVs and stump cut by (WORLD_SCALE there).
/// Removing the test: untick the property (or delete it from the scene), delete this file, the four
/// <c>VegetationCloverTestTrees ?</c> terms in <c>BuildVegetationOptions</c>, the two <c>elmTest</c> folders and the generator.
/// </summary>
public sealed partial class TerrainWorldManager
{
	[Property, Group( "Vegetation" ), Title( "Clover — Test Trees (v77, 3x)" ), Description( "TEST: plant the v77 elms from trees/elmTest (tapered limbs, stemless leaf cards) at 3x, with three in-between young elms, on a 3x wider tree grid. Off = the v76 elms as before. Takes effect on the next play start." )]
	public bool VegetationCloverTestTrees { get; set; }

	/// <summary>World scale of the six big test elms (v76 designs, 24-28 m → 73-83 m).</summary>
	const float CloverTestElmScale = 3f;
	/// <summary>Tree Cell Spacing multiplier while the test is on: 3x trees on a 3x grid keep the old canopy overlap.</summary>
	const float CloverTestSpacingMul = 3f;
	/// <summary>Sapling Near Trunk Radius multiplier while the test is on (the ring starts outside a 3x root flare).</summary>
	const float CloverTestSaplingRingMul = 2.5f;

	const string CloverTestTreeFolder = "prefabs/environment/cloverHills/trees/elmTest/";

	/// <summary>Prefab → scale: elm1-6 at 3x; elm7-9 are the in-between young elms (about 18 / 30 / 43 m tall in the world).</summary>
	static readonly Dictionary<string, float> CloverTestTreeScales = new( StringComparer.OrdinalIgnoreCase )
	{
		[CloverTestTreeFolder + "environment_elm1_v77.prefab"] = CloverTestElmScale,
		[CloverTestTreeFolder + "environment_elm2_v77.prefab"] = CloverTestElmScale,
		[CloverTestTreeFolder + "environment_elm3_v77.prefab"] = CloverTestElmScale,
		[CloverTestTreeFolder + "environment_elm4_v77.prefab"] = CloverTestElmScale,
		[CloverTestTreeFolder + "environment_elm5_v77.prefab"] = CloverTestElmScale,
		[CloverTestTreeFolder + "environment_elm6_v77.prefab"] = CloverTestElmScale,
		[CloverTestTreeFolder + "environment_elm7_v77.prefab"] = 0.8f,
		[CloverTestTreeFolder + "environment_elm8_v77.prefab"] = 1.2f,
		[CloverTestTreeFolder + "environment_elm9_v77.prefab"] = 1.6f,
	};

	static readonly string[] CloverTestTreePrefabs = CloverTestTreeScales.Keys.ToArray();
}
