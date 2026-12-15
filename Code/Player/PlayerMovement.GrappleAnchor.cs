using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The rope lets go when what it hangs on goes away, and on every teleport (Mark 2026-12-02: "If a player grapples to
/// something and then that thing is destroyed their grapple should disconnect too. Like all rocks/trees/player built
/// structures. Remove all grapples when teleporting.").
/// <para>Anchor: at attach the host remembers the collider under the hook (surface and ridden-body hooks; a player or
/// tow hook has its own validity tick). A few times a second it checks that collider is still there, enabled, and still
/// under the hook point - a destroyed build piece or chopped log removes it, a mined rock section disables it, a felled
/// tree swaps its trunk for the stump so the hook point is left hanging in the air.</para>
/// <para>Teleport: any jump of the pawn the physics step cannot explain (dev teleport, pads, portals, respawn, cave
/// commands …) is seen on the movement driver itself, so no teleport path can forget it. It drops this pawn's rope and
/// the rope of anyone holding this pawn; the explicit <see cref="DetachGrappleForWorldTeleport"/> calls do the same.</para>
/// </summary>
partial class PlayerMovement
{
	/// <summary>How far the surface may sit from the hook point before the anchor counts as gone (engine units, ≈0.75 m).</summary>
	const float GrappleAnchorDriftUnits = 30f;

	/// <summary>Probe box half size around the hook point when picking the anchor collider (engine units, ≈0.5 m).</summary>
	const float GrappleAnchorProbeUnits = 20f;

	/// <summary>Seconds between host anchor checks (a cached collider read, not a world trace).</summary>
	const double GrappleAnchorCheckSeconds = 0.2;

	/// <summary>A driver-side jump this far past what the velocity explains is a teleport (engine units, ≈6 m).</summary>
	const float GrappleTeleportJumpUnits = 240f;

	/// <summary>Host: the collider the hook sits on; null = not tracked (player / tow hook, or nothing found).</summary>
	Collider _grappleAnchorCollider;

	/// <summary>Host: hook point to that collider's surface at attach, the baseline the drift is measured from.</summary>
	float _grappleAnchorBaseGap;

	double _nextGrappleAnchorCheckAt;

	/// <summary>Driver: where the pawn stood at the previous physics step, for the teleport check.</summary>
	Vector3 _grappleTeleportLastPos;
	bool _grappleTeleportLastPosValid;

	/// <summary>
	/// Driver: a teleport dropped the rope, but the host's detach has not synced back yet. The rope constraint stands
	/// down meanwhile so it does not drag the pawn back to the old anchor.
	/// </summary>
	bool _grappleTeleportReleasePending;
	double _grappleTeleportReleaseUntil;

	/// <summary>Host, once at attach: remember the collider under the hook so its loss drops the rope.</summary>
	void HostBindGrappleAnchor( Vector3 point )
	{
		_grappleAnchorCollider = null;
		_grappleAnchorBaseGap = 0f;
		_nextGrappleAnchorCheckAt = Time.NowDouble + GrappleAnchorCheckSeconds;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return;

		Collider best = null;
		var bestGap = float.MaxValue;
		var bestTagged = false;
		foreach ( var go in scene.FindInPhysics( BBox.FromPositionAndSize( point, GrappleAnchorProbeUnits * 2f ) ) )
		{
			if ( go is null || !go.IsValid() || go.Root == GameObject.Root )
				continue;
			if ( TryGetGrapplePlayerRoot( go, out _ ) )
				continue;

			var tagged = HierarchyHasGrappleTag( go );
			// Children too: the query names the object that owns the physics body, whose colliders may sit on its
			// children (a vehicle's parts).
			foreach ( var col in go.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( col is null || !col.IsValid() || !col.Active || col.IsTrigger )
					continue;

				var gap = Vector3.DistanceBetween( col.FindClosestPoint( point ), point );
				// A grapple-tagged surface (tree, rock, build piece) wins over untagged ground beside it.
				if ( bestTagged && !tagged )
					continue;
				if ( tagged == bestTagged && gap >= bestGap )
					continue;

				best = col;
				bestGap = gap;
				bestTagged = tagged;
			}
		}

		if ( best is null )
			return;

		_grappleAnchorCollider = best;
		_grappleAnchorBaseGap = bestGap;
		if ( LogGrapple )
			Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: anchor collider '{best.GameObject.Name}' (gap {bestGap:0.#}u)." );
	}

	static bool HierarchyHasGrappleTag( GameObject go )
	{
		for ( var cur = go; cur is not null && cur.IsValid(); cur = cur.Parent )
		{
			if ( cur.Tags.Has( GrappleSurfaceTag ) )
				return true;
		}

		return false;
	}

	void ClearGrappleAnchorState()
	{
		_grappleAnchorCollider = null;
		_grappleAnchorBaseGap = 0f;
	}

	/// <summary>Host tick: the hooked collider was destroyed, switched off, or no longer sits under the hook point.</summary>
	void TickGrappleAnchorValidity()
	{
		if ( !GrappleAttached || _grappleAnchorCollider is null )
			return;

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		if ( Time.NowDouble < _nextGrappleAnchorCheckAt )
			return;

		_nextGrappleAnchorCheckAt = Time.NowDouble + GrappleAnchorCheckSeconds;

		var col = _grappleAnchorCollider;
		if ( !col.IsValid() || !col.Active )
		{
			ServerDetach( "anchor destroyed" );
			return;
		}

		var anchor = ResolveGrappleAttachWorldPoint();
		if ( Vector3.DistanceBetween( col.FindClosestPoint( anchor ), anchor ) > _grappleAnchorBaseGap + GrappleAnchorDriftUnits )
			ServerDetach( "anchor gone" );
	}

	/// <summary>
	/// Driver, every physics step before the rope constraint: a jump the velocity cannot explain is a teleport, and a
	/// teleport drops every rope this pawn is part of.
	/// </summary>
	void TickGrappleTeleportCheck( float dt )
	{
		if ( _grappleTeleportReleasePending && (!GrappleAttached || Time.NowDouble >= _grappleTeleportReleaseUntil) )
			_grappleTeleportReleasePending = false;

		var pos = GameObject.WorldPosition;
		var hadLast = _grappleTeleportLastPosValid;
		var last = _grappleTeleportLastPos;
		_grappleTeleportLastPos = pos;
		_grappleTeleportLastPosValid = true;

		if ( !hadLast || !(GrappleAttached || IsHeldByPlayerGrapple) )
			return;

		var speed = ResolveGrappleBody()?.Velocity.Length ?? 0f;
		if ( Vector3.DistanceBetween( pos, last ) <= speed * Math.Max( dt, 1e-3f ) * 2f + GrappleTeleportJumpUnits )
			return;

		if ( LogGrapple )
			Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: teleport seen ({TerrainWorldUnits.EngineToMeters( Vector3.DistanceBetween( pos, last ) ):0.#} m jump) - dropping ropes." );
		DetachGrappleForWorldTeleport();
	}

	/// <summary>
	/// Every teleport: drop this pawn's rope and the rope of anyone holding it, so nobody is yanked back across the world.
	/// Safe from any peer - a client asks the host.
	/// </summary>
	public void DetachGrappleForWorldTeleport()
	{
		if ( !GrappleAttached && !IsHeldByPlayerGrapple )
			return;

		if ( GrappleAttached && IsLocalMovementDriver() )
		{
			_grappleTeleportReleasePending = true;
			_grappleTeleportReleaseUntil = Time.NowDouble + 1.0;
		}

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			HostDropGrapplesForTeleport();
			return;
		}

		RpcRequestDropGrapplesForTeleport();
	}

	[Rpc.Host]
	void RpcRequestDropGrapplesForTeleport()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostDropGrapplesForTeleport();
	}

	void HostDropGrapplesForTeleport()
	{
		ServerDetach( "teleport" );

		if ( GrappledByPlayerId != Guid.Empty
		     && TryResolveGrapplePlayerTarget( GrappledByPlayerId, out var holderGo )
		     && holderGo.Components.Get<PlayerMovement>() is { } holder
		     && holder.GrappleAttachPlayerId == GameObject.Id )
			holder.ServerDetach( "target teleported" );
	}

	/// <summary>The driver's own constraint stands down between a teleport and the host's detach arriving.</summary>
	bool IsGrappleTeleportReleasePending => _grappleTeleportReleasePending;

	/// <summary><c>grapple_test</c> only: the host's anchor collider for this rope (null = untracked).</summary>
	internal Collider TestGrappleAnchorCollider => _grappleAnchorCollider;

	/// <summary>
	/// <c>grapple_test</c> only: lend this pawn a grapple and run the host attach a client's <c>RpcRequestAttach</c> runs
	/// at a point on a fixed surface. True = hooked.
	/// </summary>
	internal bool TestHostHookSurface( Vector3 point )
	{
		_grappleWasEquippedForControlPrompt = true;
		HostSetEventGrappleLoan( true );
		ServerTryAttach( point );
		return GrappleAttached && !IsMovingTargetAttach;
	}

	/// <summary><c>grapple_test</c> only: set the rope length on the host, as if paid out.</summary>
	internal void TestHostSetRopeLength( float lengthEngine ) =>
		GrappleRopeLengthEngine = Math.Clamp( lengthEngine, GetMinLengthEngine(), GetHardMaxLengthEngine() );

	/// <summary><c>grapple_test</c> only: run the anchor check now instead of on its next 0.2 s slot.</summary>
	internal void TestTickGrappleAnchorNow()
	{
		_nextGrappleAnchorCheckAt = 0;
		TickGrappleAnchorValidity();
	}
}
