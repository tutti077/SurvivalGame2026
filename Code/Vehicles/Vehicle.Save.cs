using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save's side of a vehicle (<see cref="WorldBaseSave"/>): put back where it stood with its health, hover height
/// and storage (and, for a blueprint, its built and paid parts), without the fresh-spawn health seed and ground settle. A restored vehicle waits frozen until the ground under
/// it has loaded, so one saved far from the player does not fall through the world before its chunk streams in.
/// </summary>
public sealed partial class Vehicle
{
	bool _restoredFromSave;
	bool _holdForGround;
	double _nextGroundCheckAt;

	/// <summary>How far below the hull the wait looks for ground (m): above the highest hover height.</summary>
	const float SaveHoldProbeMeters = 25f;

	/// <summary>World load, host: spawn a saved vehicle. Null when the piece is no longer a vehicle in the catalog or its prefab is gone.</summary>
	public static Vehicle HostRestore( Scene scene, string pieceId, Transform transform )
	{
		if ( !scene.IsValid() || string.IsNullOrWhiteSpace( pieceId ) )
			return null;
		if ( !BuildPieceCatalog.TryGet( pieceId, out var data ) || string.IsNullOrWhiteSpace( data.Prefab ) || !data.Vehicle )
			return null;

		var spawned = BuildPrefabUtility.SpawnPiece( scene, data.Prefab, pieceId, transform );
		var vehicle = spawned is not null && spawned.IsValid() ? spawned.Components.Get<Vehicle>() : null;
		if ( vehicle is null )
		{
			if ( spawned is not null && spawned.IsValid() )
				spawned.Destroy();
			Log.Warning( $"[Vehicle] saved vehicle '{pieceId}' has no prefab with a Vehicle ('{data.Prefab}')." );
			return null;
		}

		spawned.Name = pieceId;
		vehicle._restoredFromSave = true;
		vehicle._holdForGround = true;
		if ( spawned.Components.Get<Rigidbody>() is { } body && body.IsValid() )
			body.MotionEnabled = false;
		HostNetworkSpawn.TrySpawn( spawned );
		return vehicle;
	}

	/// <summary>World load, host: the health and hover height the vehicle had when saved.</summary>
	public void HostApplySaved( float health, float hoverTargetMeters )
	{
		if ( !HasHostAuthority )
			return;

		Health = Math.Clamp( health, 1f, Math.Max( 1f, MaxHealth ) );
		IsBroken = false;
		if ( IsHover && hoverTargetMeters > 0f )
			SetHoverTargetHeight( hoverTargetMeters );
	}

	/// <summary>World save, host: the parts built so far and the parts paid for while the vehicle is still a blueprint (false once it is complete).</summary>
	public bool TryGetSavedConstruction( out int builtPartsMask, out int paidPartsMask )
	{
		builtPartsMask = BuiltPartsMask;
		paidPartsMask = _hostPaidPartsMask;
		return IsUnderConstruction;
	}

	/// <summary>World load, host: a vehicle saved as a blueprint is a blueprint again, with the same parts built and the same parts paid for.</summary>
	public void HostApplySavedConstruction( string pieceId, int builtPartsMask, int paidPartsMask )
	{
		if ( !HasHostAuthority )
			return;

		HostBeginConstruction( pieceId );
		BuiltPartsMask = builtPartsMask;
		_hostPaidPartsMask = paidPartsMask;
		ApplyConstructionLook();
	}

	/// <summary>Host, each fixed step: true while a restored vehicle still waits for the ground under it (it stays frozen).</summary>
	bool HostHoldForGround()
	{
		if ( !_holdForGround )
			return false;

		_body.MotionEnabled = false;
		if ( Time.NowDouble < _nextGroundCheckAt )
			return true;

		_nextGroundCheckAt = Time.NowDouble + 0.5;
		var origin = WorldPosition;
		var tr = Scene.Trace.Ray( origin + Vector3.Up * 200f, origin - Vector3.Up * TerrainWorldUnits.MetersToEngine( SaveHoldProbeMeters ) )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger", "worlddrop" )
			.Run();
		if ( !tr.Hit )
			return true;

		_holdForGround = false;
		_body.MotionEnabled = !IsUnderConstruction;   // a blueprint stays frozen on its supports
		_body.Velocity = Vector3.Zero;
		_body.AngularVelocity = Vector3.Zero;
		return false;
	}
}
