using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Steep ground (Mark 2026-12-02, T-036, "same as how valheim did it"): on ground at <see cref="SteepSlopeAngleDegrees"/>
/// (46°) or steeper the pawn slides downhill at <see cref="SteepSlopeSlideMetersPerSecond"/> whatever it does. That is
/// faster than the walk (4.5 m/s) and slower than the run (5.85 m/s), so walking up a steep face loses ground, standing
/// still slides down, and only a full run gains ground, slowly. No jumping off steep ground (it would hop up the face).
/// <para>
/// The slide moves the body's position along the slope plane each physics step and leaves its velocity to the engine's
/// walk mode, which keeps steering the pawn at the wish speed (so the run uphill still reads as a run). The pawn stays on
/// the ground throughout, so a slide is never a fall: the fall clock (<c>PlayerMovement.FallDamage.cs</c>) only samples
/// airborne steps, and when the slope flattens out the body velocity is just the walk speed.
/// </para>
/// <para>
/// Ground steeper than <see cref="WalkableGroundAngleDegrees"/> (the engine walk mode's <c>GroundAngle</c>, 60°) is not
/// ground at all: the pawn is airborne against it and falls down it as before. 45° roofs (45.0 by build) walk normally.
/// </para>
/// </summary>
public sealed partial class PlayerMovement
{
	[Property, Group( "Movement — Ground" ), Title( "Steep slope from (°)" ), Description( "Ground this steep or steeper slides the pawn downhill (Valheim). Below it the ground walks normally." ), Range( 30f, 89f ), Step( 1f )]
	public float SteepSlopeAngleDegrees { get; set; } = 46f;

	[Property, Group( "Movement — Ground" ), Title( "Steep slope: slide (m/s)" ), Description( "Downhill slide on steep ground, measured across the ground (horizontal). Above Walk forward and below Run forward: only a run climbs." ), Range( 0f, 15f ), Step( 0.05f )]
	public float SteepSlopeSlideMetersPerSecond { get; set; } = 5f;

	/// <summary>Local driver: the pawn stood on steep ground at the last physics step (gates the jump).</summary>
	public bool IsOnSteepSlope { get; private set; }

	/// <summary>Steep ground under the pawn's feet right now, with its normal; false off the ground or on standable ground.</summary>
	bool TryGetSteepGround( out Vector3 normal )
	{
		normal = Vector3.Up;
		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() || !_controller.IsOnGround )
			return false;
		// Climbing Claws (PlayerMovement.AugmentPassives.cs): nothing up to their angle slides you off.
		if ( ClimbingClawsActive() )
			return false;

		normal = _controller.GroundNormal;
		var up = Vector3.Up;
		return Vector3.GetAngle( up, normal ) >= SteepSlopeAngleDegrees;
	}

	/// <summary>Local driver, each physics step before the walk mode moves the body: slide down steep ground.</summary>
	void TickSteepSlopeSlide( float dt )
	{
		IsOnSteepSlope = false;
		var wasActive = _steepSlideActive;
		_steepSlideActive = false;
		if ( SteepSlopeSlideMetersPerSecond <= 0f || dt <= 0f )
			return;

		if ( !TryGetSteepGround( out var normal ) )
			return;

		// Ropes, seats, beds, snares, the pod, the suit, a ledge pull and water own the pawn; a moving body underfoot (a cart, a log) carries it.
		if ( GrappleAttached || IsHeldByPlayerGrapple || IsSeated || IsInBed || IsSnared || PodLocked || WingsuitDeployed
		     || IsLedgePulling || _controller.IsSwimming || _controller.GroundIsDynamic )
			return;

		var body = _controller.Body ?? Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() || !body.MotionEnabled )
			return;

		var up = Vector3.Up;
		var normalUp = normal.Dot( up );
		if ( normalUp <= 1e-3f )
			return;

		IsOnSteepSlope = true;

		// Downhill across the ground, then laid on the slope plane the way the walk mode lays its own velocity.
		var downhill = (normal - up * normalUp).Normal;
		if ( downhill.IsNearZeroLength )
			return;

		_steepSlideActive = wasActive;

		// Pawn distances: BodyHeight 72 ≈ 1.8 m (CLAUDE.md meters table) — converted once, here.
		var unitsPerMeter = Math.Max( 1f, _controller.BodyHeight ) / 1.8f;
		var slideStep = SteepSlopeSlideMetersPerSecond * unitsPerMeter * dt;
		var from = body.WorldPosition;
		var wishDown = _controller.WishVelocity.WithZ( 0f ).Dot( downhill ) * dt;

		// Pushing uphill, the walk mode's step-up gives back part of the slide on steeper faces (58°: a walk still climbed
		// 0.33 m/s with a 5 m/s slide). Add last step's shortfall — wanted (wish + slide) minus what the body really did —
		// to this step, at most one more slide step, so the net is wish − slide on every steep angle.
		var carry = 0f;
		if ( _steepSlideActive && _steepSlideWantedDown <= slideStep + 1e-3f )
		{
			var actualDown = (from - _steepSlidePrevPos).WithZ( 0f ).Dot( downhill );
			carry = Math.Clamp( _steepSlideWantedDown - actualDown, 0f, slideStep );
		}

		var across = downhill * (slideStep + carry);
		var step = across - up * (across.Dot( normal ) / normalUp);

		// The body box sits on its centre, so its uphill half is inside the slope: sweep it lifted clear of the face (radius ×
		// tan of the slope, + 2 u), parallel to the slope, so only a real obstacle (a wall, a rock) stops the slide.
		var tanSlope = MathF.Sqrt( Math.Max( 0f, 1f - normalUp * normalUp ) ) / normalUp;
		var lift = up * (Math.Max( 1f, _controller.BodyRadius ) * MathF.Abs( _controller.WorldScale.x ) * tanSlope + 2f);
		var tr = _controller.TraceBody( from + lift, from + lift + step );
		_steepSlideActive = false;
		if ( tr.StartedSolid )
			return;

		var dest = from + step * tr.Fraction;

		// The lifted sweep passes over flat ground the slope runs into (a valley floor, a floor slab): stand on it, never in it.
		var ground = Scene.Trace.Ray( dest + lift, dest ).IgnoreGameObjectHierarchy( GameObject ).WithCollisionRules( GameObject.Tags ).Run();
		if ( ground.Hit && !ground.StartedSolid && ground.EndPosition.z > dest.z + 0.5f )
			dest = dest.WithZ( ground.EndPosition.z );

		if ( (dest - from).LengthSquared < 1e-6f )
			return;

		body.WorldPosition = dest;

		// A full slide is measured next step; a blocked one (a wall, a rock) is not carried.
		_steepSlideActive = tr.Fraction >= 0.999f;
		_steepSlidePrevPos = from;
		_steepSlideWantedDown = wishDown + slideStep;
	}

	bool _steepSlideActive;
	Vector3 _steepSlidePrevPos;
	float _steepSlideWantedDown;

	/// <summary>
	/// Local driver, from <see cref="OnJumped"/>: the fixed tick can take a Space press before the frame's
	/// <see cref="TickSteepSlopeJumpGate"/> sees it. A jump that left steep ground loses its lift and costs no stamina.
	/// </summary>
	bool TryCancelSteepSlopeJump()
	{
		if ( !IsOnSteepSlope || SteepSlopeSlideMetersPerSecond <= 0f )
			return false;

		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return false;

		var v = body.Velocity;
		body.Velocity = new Vector3( 0f, 0f, Math.Min( v.z, 0f ) );
		return true;
	}

	/// <summary>Local driver, from <see cref="PreInput"/>: no jump while standing on steep ground.</summary>
	void TickSteepSlopeJumpGate()
	{
		if ( SteepSlopeSlideMetersPerSecond > 0f && TryGetSteepGround( out _ ) )
			ClearActionIfPressed( JumpInputAction );
	}
}
