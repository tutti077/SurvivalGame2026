using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// A fallen, rotted, mossy log lying in Clover Hills (Mark 2026-12-02: "These should not be physics objects and if the ground
/// underneath them is destroyed they just turn into raw wood, so no matter what theyre not physics objects"). The prefab
/// (Blender/scripts/create_fallen_logs.py) is a renderer + STATIC collider + <see cref="ChopableTree"/> (axe hits break it
/// into wood, no felling) + this component; there is never a rigidbody.
/// <para>Undermining: the host calls <see cref="HostOnGroundRemoved"/> once per voxel stroke that takes ground away (dig,
/// pickaxe chip, rake; <c>TerrainWorldManager.HostVoxelBrush</c>). Every loaded log whose bottom line (the trunk's underside,
/// <see cref="TrunkRadiusMeters"/> round it) the stroke reaches turns into raw wood on the spot through the chop path, so the
/// wood drop, the broadcast and the world-save record (<see cref="WorldScatterSave"/>, every broken scatter object) are the chopped log's.</para>
/// </summary>
[Title( "Fallen Log" )]
public sealed class FallenLog : Component
{
	static readonly List<FallenLog> Standing = new();

	/// <summary>Trunk radius at scale 1 (metres): the generator writes each log's own.</summary>
	[Property, Title( "Trunk Radius (m)" ), Range( 0.1f, 2f )]
	public float TrunkRadiusMeters { get; set; } = 0.45f;

	/// <summary>Ground removed this close under / beside the trunk still counts as its support.</summary>
	[Property, Title( "Ground Slack (m)" ), Range( 0f, 2f )]
	public float GroundSlackMeters { get; set; } = 0.5f;

	ChopableTree _tree;
	bool _haveAxis;
	Vector3 _localA, _localB;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		Standing.Add( this );
	}

	protected override void OnDisabled()
	{
		Standing.Remove( this );
		base.OnDisabled();
	}

	/// <summary>The trunk's bottom line in local space, from the model's bounds once: along its longer horizontal axis, at the
	/// origin's height (the generator puts the origin under the trunk's middle, at the bark's underside).</summary>
	bool TryGetLocalAxis( out Vector3 a, out Vector3 b )
	{
		if ( !_haveAxis )
		{
			var model = Components.Get<ModelRenderer>( FindMode.EverythingInSelf )?.Model;
			if ( model is null || model.IsError )
			{
				a = b = default;
				return false;
			}
			var box = model.Bounds;
			var r = TerrainWorldUnits.MetersToEngine( TrunkRadiusMeters );
			var size = box.Size;
			var centre = box.Center;
			if ( size.x >= size.y )
			{
				var half = Math.Max( 0f, (size.x * 0.5f) - r );
				_localA = new Vector3( centre.x - half, centre.y, 0f );
				_localB = new Vector3( centre.x + half, centre.y, 0f );
			}
			else
			{
				var half = Math.Max( 0f, (size.y * 0.5f) - r );
				_localA = new Vector3( centre.x, centre.y - half, 0f );
				_localB = new Vector3( centre.x, centre.y + half, 0f );
			}
			_haveAxis = true;
		}
		a = _localA;
		b = _localB;
		return true;
	}

	/// <summary>Host, once per stroke that removed ground: every standing log the stroke reaches under turns into raw wood.</summary>
	public static void HostOnGroundRemoved( Vector3 centreEngine, float reachEngine )
	{
		if ( Networking.IsActive && !Networking.IsHost )
			return;

		for ( var i = Standing.Count - 1; i >= 0; i-- )
		{
			var log = Standing[i];
			if ( log is null || !log.IsValid() )
				continue;
			log._tree ??= log.Components.Get<ChopableTree>( FindMode.EverythingInSelf );
			if ( log._tree is null || log._tree.IsBroken || !log.TryGetLocalAxis( out var la, out var lb ) )
				continue;

			var xf = log.WorldTransform;
			var a = xf.PointToWorld( la );
			var b = xf.PointToWorld( lb );
			var scale = Math.Max( xf.Scale.x, xf.Scale.y );
			var support = TerrainWorldUnits.MetersToEngine( (log.TrunkRadiusMeters * scale) + log.GroundSlackMeters );
			if ( DistanceToSegment( centreEngine, a, b ) > reachEngine + support )
				continue;

			log._tree.HostBreakFromGround();
		}
	}

	static float DistanceToSegment( Vector3 p, Vector3 a, Vector3 b )
	{
		var ab = b - a;
		var lenSq = ab.LengthSquared;
		var t = lenSq > 1e-6f ? Math.Clamp( Vector3.Dot( p - a, ab ) / lenSq, 0f, 1f ) : 0f;
		return (p - (a + (ab * t))).Length;
	}
}
