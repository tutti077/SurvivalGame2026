using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// "Is this point under water?" for gameplay that is not the swim controller: the torch flame, the wet
/// status. Two sources, either counts: the terrain world's sea / lake / river surfaces
/// (<see cref="TerrainWorldManager.TryGetWaterDepthMeters"/>), and any <c>water</c>-tagged trigger
/// volume (the test scenes' swim boxes). Cheap enough for a few probes a second, not for every frame.
/// </summary>
public static class WaterProbe
{
	public const string WaterTag = "water";

	public static bool IsPointUnderWater( Scene scene, Vector3 worldPos )
	{
		if ( scene is null || !scene.IsValid() )
			return false;

		if ( TerrainWorldManager.TryGetWaterDepthMeters( scene, worldPos, out var depthMeters ) && depthMeters > 0f )
			return true;

		foreach ( var go in scene.FindInPhysics( new Sphere( worldPos, 1f ) ) )
		{
			if ( go is { IsValid: true } && go.Tags.Has( WaterTag ) )
				return true;
		}

		return false;
	}

	/// <summary>
	/// Height (engine z) of the water surface in the column through <paramref name="worldPos"/>: the terrain world's
	/// sea / lake (waves included) or river level, else the top of a <c>water</c>-tagged trigger volume the point is
	/// inside (test scenes). The surface may be below the point; the caller compares. False where there is no water.
	/// A scene with a terrain world answers from the terrain alone (no physics query).
	/// </summary>
	public static bool TryGetSurfaceZ( Scene scene, Vector3 worldPos, out float surfaceZ )
	{
		surfaceZ = 0f;
		if ( scene is null || !scene.IsValid() )
			return false;

		if ( TerrainWorldManager.TryGetWaterDepthMeters( scene, worldPos, out var depthMeters ) )
		{
			if ( depthMeters < -1e6f )
				return false;

			surfaceZ = worldPos.z + TerrainWorldUnits.MetersToEngine( depthMeters );
			return true;
		}

		// Test scenes: a trigger ray down the column (FindInPhysics does not return trigger volumes, probed 2026-12-01).
		var trace = scene.Trace.Ray( worldPos + Vector3.Up * TriggerColumnUnits, worldPos )
			.HitTriggersOnly()
			.WithTag( WaterTag )
			.Run();
		if ( !trace.Hit || !trace.GameObject.IsValid() || trace.GameObject.GetBounds().Mins.z > worldPos.z )
			return false;

		surfaceZ = trace.StartedSolid ? trace.GameObject.GetBounds().Maxs.z : trace.HitPosition.z;
		return true;
	}

	/// <summary>How far above a point the trigger-volume surface is looked for (engine units, ~100 m).</summary>
	const float TriggerColumnUnits = 4096f;
}
