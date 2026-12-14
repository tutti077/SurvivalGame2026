using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The pawn's movement while its body is a ragdoll (Mark 2026-12-02: "Players should ragdoll too, the camera should remain
/// untouched and just show our player model rag dolling"). <see cref="PlayerAnimation"/> owns the ragdoll itself
/// (<c>PlayerAnimation.Ragdoll.cs</c>); this side, on the owning machine only, stops the controller - no input, its collider
/// object off so the bones do not fight the capsule, the root body keyframed - and keeps the root standing on the ground
/// under the limp pelvis, so the controller's own camera keeps framing the body and the pawn gets up where it lies. Nothing
/// here writes the camera, <see cref="PlayerController.EyeAngles"/> or the root rotation.
/// </summary>
public sealed partial class PlayerMovement
{
	/// <summary>How fast the root closes on the ground under the pelvis (1/s): the camera follows the body without a jolt.</summary>
	const float RagdollRootFollowRate = 12f;

	bool _ragdollFrozen;
	GameObject _ragdollDisabledColliderObject;
	readonly List<Collider> _ragdollDisabledColliders = new();
	bool _ragdollSavedUseInput;
	bool _ragdollSavedGravity;

	/// <summary>Owner: the controller is stopped for a ragdoll.</summary>
	public bool IsRagdollFrozen => _ragdollFrozen;

	/// <summary>Owner: a big hit may ragdoll this pawn - not seated, in a bed or the pod, or spectating.</summary>
	internal bool CanBeRagdolled => !IsSeated && !IsInBed && !PodLocked && !ArenaSpectateActive;

	/// <summary>Owner: stop the controller for the ragdoll (the rope drops, a wingsuit folds).</summary>
	internal void OwnerBeginRagdollFreeze()
	{
		if ( _ragdollFrozen )
			return;

		_ragdollFrozen = true;
		DetachGrappleForHitReaction();
		StowWingsuit( keepMomentum: false );

		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();

		// The stock controller re-enables the colliders on its ColliderObject every frame: switch the object off (as a seat does).
		_ragdollDisabledColliderObject = null;
		var colliderObject = _controller?.ColliderObject;
		if ( colliderObject is { IsValid: true, Enabled: true } )
		{
			_ragdollDisabledColliderObject = colliderObject;
			colliderObject.Enabled = false;
		}

		_ragdollDisabledColliders.Clear();
		foreach ( var collider in Components.GetAll<Collider>( FindMode.EnabledInSelfAndDescendants ) )
		{
			if ( collider is null || !collider.IsValid() || collider.GameObject.Flags.Contains( GameObjectFlags.PhysicsBone ) )
				continue;
			_ragdollDisabledColliders.Add( collider );
			collider.Enabled = false;
		}

		if ( body is not null && body.IsValid() )
		{
			_ragdollSavedGravity = body.Gravity;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.Gravity = false;
			body.MotionEnabled = false;   // keyframed: the root follows the limp body
		}

		if ( _controller is not null )
		{
			_ragdollSavedUseInput = _controller.UseInputControls;
			_controller.UseInputControls = false;
		}
	}

	/// <summary>Owner: the body stood up (or the pawn respawned) - the controller takes over again where the root stands.</summary>
	internal void OwnerEndRagdollFreeze()
	{
		if ( !_ragdollFrozen )
			return;

		_ragdollFrozen = false;
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();

		foreach ( var collider in _ragdollDisabledColliders )
		{
			if ( collider is { IsValid: true } )
				collider.Enabled = true;
		}
		_ragdollDisabledColliders.Clear();

		if ( _ragdollDisabledColliderObject is { IsValid: true } )
			_ragdollDisabledColliderObject.Enabled = true;
		_ragdollDisabledColliderObject = null;

		if ( body is not null && body.IsValid() )
		{
			body.MotionEnabled = true;
			body.Gravity = _ragdollSavedGravity;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			if ( body.Sleeping )
				body.Sleeping = false;
		}

		if ( _controller is not null )
			_controller.UseInputControls = _ragdollSavedUseInput;

		_sanitizeLandFrames = 0;
	}

	/// <summary>Owner, every frame while limp: the root eases onto <paramref name="ground"/> (under the pelvis).</summary>
	internal void OwnerFollowRagdoll( Vector3 ground, float dt )
	{
		if ( !_ragdollFrozen )
			return;

		var t = 1f - MathF.Exp( -RagdollRootFollowRate * Math.Max( 0f, dt ) );
		WorldPosition = Vector3.Lerp( WorldPosition, ground, t );

		// Belt and braces, as a seat: the controller must not take the root back mid-fall.
		if ( _ragdollDisabledColliderObject is { IsValid: true, Enabled: true } )
			_ragdollDisabledColliderObject.Enabled = false;
		var body = _controller?.Body;
		if ( body is not null && body.IsValid() && body.MotionEnabled )
			body.MotionEnabled = false;
	}

	/// <summary>Owner input while limp: nothing but the camera (look, zoom) gets through.</summary>
	bool PreInputRagdoll()
	{
		if ( !_ragdollFrozen )
			return false;

		ClearActionIfPressed( JumpInputAction );
		ClearActionIfPressed( SneakInputAction );
		if ( !string.IsNullOrWhiteSpace( SprintInputAction ) )
			ClearActionIfPressed( SprintInputAction );
		ClearActionIfPressed( "Attack1" );
		ClearActionIfPressed( "Attack2" );
		return true;
	}
}
