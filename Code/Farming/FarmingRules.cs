using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Farming constants shared by the client preview (<see cref="ToolHoe"/>, <see cref="PlayerFarming"/>)
/// and the host commit path (<see cref="FarmingAuthority"/>). Meters here; converted once where read.
/// </summary>
public static class FarmingRules
{
	/// <summary>Surfaces that can be tilled carry this tag (the testscene1 ground plane); the world's ground (heightfield and voxel chunks, tag <c>terrain</c>) tills too since the hoe menu (2026-11-02).</summary>
	public const string DirtTag = "dirt";

	public const string TilledSoilPrefab = "prefabs/farming/tilled_soil.prefab";
	public const string FarmPlantPrefab = "prefabs/farming/farm_plant.prefab";

	/// <summary>Edge length of one tilled square.</summary>
	public const float TileSizeMeters = 1f;

	/// <summary>Plants may not be sown closer than this to another plant (centre to centre).</summary>
	public const float MinPlantSpacingMeters = 0.3f;

	/// <summary>Seeds handed back when the hoe uproots a plant (any stage).</summary>
	public const int UprootSeedAmount = 1;

	/// <summary>Host slack on top of a tool's reach so a lagging client is not rejected for a valid aim.</summary>
	public const float ReachSlackMeters = 1.5f;

	/// <summary>Tilling needs ground that is close to flat.</summary>
	public const float MinTillSurfaceNormalZ = 0.85f;

	public static readonly Color TilledSoilTint = new( 0.62f, 0.45f, 0.28f );
	public static readonly Color ValidGhostTint = new( 0.62f, 0.45f, 0.28f, 0.5f );
	public static readonly Color InvalidGhostTint = new( 0.92f, 0.18f, 0.14f, 0.5f );

	/// <summary>Standard placement trace: solid world only, never the pawn, never preview ghosts.</summary>
	public static SceneTraceResult TraceView( Scene scene, GameObject pawn, Vector3 origin, Vector3 direction, float reachUnits )
	{
		return scene.Trace.Ray( origin, origin + direction * reachUnits )
			.IgnoreGameObjectHierarchy( pawn.Root )
			.WithoutTags( "buildpreview" )
			.WithoutTags( "farmpreview" )
			.WithoutTags( "player" )
			.WithoutTags( "trigger" )
			.Run();
	}

	/// <summary>Is this hit a flat dirt or world-ground surface with no tilled soil in its grid cell yet?</summary>
	public static bool CanTillAt( in SceneTraceResult tr, out Vector3 tileCenter, out string reason )
	{
		tileCenter = default;
		reason = "no surface";
		if ( !tr.Hit || tr.GameObject is null || !tr.GameObject.IsValid() )
			return false;

		if ( tr.Normal.z < MinTillSurfaceNormalZ )
		{
			reason = "too steep";
			return false;
		}

		if ( !HasDirtTag( tr.GameObject ) && !ToolPickaxe.IsGround( tr.GameObject ) )
		{
			reason = "not ground";
			return false;
		}

		tileCenter = TilledSoil.SnapToGrid( tr.HitPosition );
		if ( TilledSoil.TryFindAt( tileCenter, out _ ) )
		{
			reason = "already tilled";
			return false;
		}

		return true;
	}

	public static bool HasDirtTag( GameObject go )
	{
		for ( var g = go; g.IsValid(); g = g.Parent )
		{
			if ( g.Tags.Has( DirtTag ) )
				return true;
		}

		return false;
	}

	/// <summary>Painted tilled soil on the world's voxel ground under a point (the hoe's Tilled soil stroke, <see cref="VoxelBrushMode.PaintTilled"/>), half covered or more.</summary>
	public static bool IsTilledGroundAt( Vector3 point )
		=> VoxelBrushTargets.Find( Sandbox.Game.ActiveScene ) is { IsReady: true } target && target.TilledAt( point ) >= 0.5f;

	/// <summary>Sow rule shared by the ghost and the host: inside a tilled tile or on painted tilled ground (<paramref name="tile"/> null then), and clear of every other plant.</summary>
	public static bool CanSowAt( Vector3 point, out TilledSoil tile, out string reason )
	{
		reason = "not tilled soil";
		if ( !TilledSoil.TryFindAt( point, out tile ) && !IsTilledGroundAt( point ) )
			return false;

		var spacing = TerrainWorldUnits.MetersToEngine( MinPlantSpacingMeters );
		if ( FarmPlant.AnyWithin( point, spacing ) )
		{
			reason = "too close to another plant";
			return false;
		}

		// A grown elm / ash replaces its FarmPlant on the same tilled tile, so the plant check alone let seeds go into the trunk.
		var treeClear = TerrainWorldUnits.MetersToEngine( TreeClearanceMeters );
		foreach ( var tree in PlantedTree.All )
		{
			if ( tree is { IsValid: true } && (tree.WorldPosition - point).WithZ( 0f ).Length < treeClear )
			{
				reason = "too close to a tree";
				return false;
			}
		}

		return true;
	}

	/// <summary>Nothing is sown closer than this to a grown planted tree's trunk.</summary>
	public const float TreeClearanceMeters = 1.5f;

	/// <summary>Most seeds one cultivator click may plant, whatever a profile row says (the host clamps to it).</summary>
	public const int MaxSowCount = 5;

	/// <summary>
	/// The points one cultivator click sows: <paramref name="count"/> seeds on a line through <paramref name="center"/>, the middle
	/// one on the centre and the others turning round it with <paramref name="yawDegrees"/> (Mark 2026-11-30: the iron cultivator's
	/// two outer seeds rotate around the middle one). Horizontal only - each point's height comes from <see cref="TryResolveSowSurface"/>.
	/// </summary>
	public static void SowPattern( Vector3 center, float yawDegrees, int count, float spacingMeters, System.Collections.Generic.List<Vector3> into )
	{
		into.Clear();
		count = Math.Clamp( count, 1, MaxSowCount );
		var gap = TerrainWorldUnits.MetersToEngine( Math.Max( MinPlantSpacingMeters, spacingMeters ) );
		var across = Rotation.FromYaw( yawDegrees ).Right;
		var first = -(count - 1) * 0.5f;
		for ( var i = 0; i < count; i++ )
			into.Add( center + across * (gap * (first + i)) );
	}

	/// <summary>
	/// Where a seed at <paramref name="point"/>'s x / y would sit: a tilled tile's surface, or the hit on painted tilled ground,
	/// found by a short trace down from just above <paramref name="point"/> (so the outer seeds of a pattern follow the ground).
	/// False when no tilled soil is under it. Client ghosts and the host's commit both use it.
	/// </summary>
	public static bool TryResolveSowSurface( Scene scene, GameObject pawn, Vector3 point, out Vector3 surface )
	{
		surface = point;
		if ( scene is null || !scene.IsValid() || pawn is null || !pawn.IsValid() )
			return false;

		var probe = TerrainWorldUnits.MetersToEngine( 1f );
		var tr = TraceView( scene, pawn, point + Vector3.Up * probe, Vector3.Down, probe * 2f );
		if ( !tr.Hit || tr.GameObject is null || FarmPlant.TryFindOnHierarchy( tr.GameObject, out _ ) )
		{
			// A plant under the probe: that spot is taken anyway; CanSowAt rejects it on spacing.
			if ( tr.Hit )
				surface = new Vector3( point.x, point.y, tr.HitPosition.z );
			return tr.Hit;
		}

		if ( TilledSoil.TryFindOnHierarchy( tr.GameObject, out var tile ) )
		{
			surface = new Vector3( point.x, point.y, tile.SurfaceZ );
			return true;
		}

		surface = new Vector3( point.x, point.y, tr.HitPosition.z );
		return ToolPickaxe.IsGround( tr.GameObject ) && IsTilledGroundAt( tr.HitPosition );
	}

	public static Color ParseColor( string value, Color fallback )
	{
		if ( string.IsNullOrWhiteSpace( value ) )
			return fallback;

		var parsed = ResourceDefinitionCatalog.ParseFallbackColor( value );
		return parsed;
	}
}
