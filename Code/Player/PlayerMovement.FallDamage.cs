using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Owner side of player fall damage: measures each touchdown and hands it to <see cref="PlayerVitals.OwnerReportFallImpact"/>,
/// which owns the tuning and the damage (<c>PlayerVitals.FallDamage.cs</c>).
/// <para>
/// The measure is the speed <b>into</b> the surface (along its normal), so a fast run or a grapple skip along flat ground
/// is not a fall, and a dive into the ground is. A wingsuit that is open and meets the ground at a shallow angle is a glide
/// landing (Vitals takes 25% off). Skipped: a grapple connected (ours or another player's hook on us), seated, in bed, swimming,
/// a Downward Strike dive's touchdown (<c>PlayerMovement.DownwardStrike.cs</c>).
/// </para>
/// <para>
/// The wingsuit snaps the pawn's speed to a soft drop just before the ground (<see cref="CompleteWingsuitLand"/>), so its
/// ground stow, the freefall touch and a wall crash report the speed they had right before that. A plain landing
/// (<see cref="OnLanded"/>) uses the velocity of the last airborne physics step: the controller's own
/// <c>impactVelocity</c> arrives as zero in this project (measured 2026-12-02: a 10 m drop gave 0,0,0). A short window
/// keeps one landing from counting twice — a second report inside it only adds the damage its higher speed is owed.
/// </para>
/// </summary>
public sealed partial class PlayerMovement
{
	/// <summary>One landing's reports (wingsuit touch, then OnLanded) fall inside this many seconds.</summary>
	const float FallImpactMergeSeconds = 0.5f;

	float _lastFallImpactTime = float.MinValue;
	float _lastFallImpactFraction;

	/// <summary>Owner: body velocity on the last physics step the pawn was off the ground.</summary>
	Vector3 _fallTrackVelocity;

	/// <summary>Owner, each physics step before movement rewrites the speed: remember the airborne velocity.</summary>
	void TickFallVelocityTrack()
	{
		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() || _controller.IsOnGround )
			return;

		var body = _controller.Body ?? Components.Get<Rigidbody>();
		if ( body is not null && body.IsValid() )
			_fallTrackVelocity = body.Velocity;
	}

	/// <summary>Owner, from <see cref="OnLanded"/>: the faster of the controller's impact and the last airborne step.</summary>
	void ReportLandingFallImpact( Vector3 impactVelocity )
	{
		var velocity = impactVelocity.z < _fallTrackVelocity.z ? impactVelocity : _fallTrackVelocity;
		_fallTrackVelocity = Vector3.Zero;
		ReportFallImpact( velocity, Vector3.Up, WingsuitDeployed );
	}

	/// <summary>
	/// Owner: a touchdown with <paramref name="velocity"/> (engine u/s) against a surface with <paramref name="surfaceNormal"/>.
	/// <paramref name="wingsuitOpen"/> = the suit was deployed at the touch (only then can it be a glide landing).
	/// </summary>
	void ReportFallImpact( Vector3 velocity, Vector3 surfaceNormal, bool wingsuitOpen )
	{
		if ( !IsLocalMovementDriver() || _vitals is null )
			return;

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() )
			return;

		// Mark: "Fall damage is ignored while the player has a grapple connected" - own rope or another player's hook on us. Seats and beds carry the pawn; water catches it.
		if ( GrappleAttached || IsHeldByPlayerGrapple || IsSeated || IsInBed || _controller.IsSwimming )
			return;

		// A Downward Strike dive: the activation threw the fall's speed away and the touchdown is the slam (T-033 default).
		if ( DownwardStrikeAbsorbsLanding )
			return;

		var normal = surfaceNormal.LengthSquared > 1e-4f ? surfaceNormal.Normal : Vector3.Up;
		var into = -Vector3.Dot( velocity, normal );
		if ( into <= 0f )
			return;

		// Pawn distances: BodyHeight 72 ≈ 1.8 m (CLAUDE.md meters table) — converted once, here.
		var unitsPerMeter = Math.Max( 1f, _controller.BodyHeight ) / 1.8f;
		var intoMeters = into / unitsPerMeter;

		var glide = false;
		var speed = velocity.Length;
		if ( wingsuitOpen && speed > 1e-3f )
		{
			var angle = MathF.Asin( Math.Clamp( into / speed, 0f, 1f ) ) * (180f / MathF.PI);
			glide = angle <= _vitals.FallGlideLandingMaxAngle;
		}

		// Impact Landing augment: a hard landing sends out a shockwave, hurt or not (PlayerAugments.MeleeMoves.cs).
		if ( !glide && Time.Now - _lastFallImpactTime >= FallImpactMergeSeconds )
			ResolveAugments()?.OwnerNoteLanding( intoMeters );

		var frac = _vitals.FallDamageFraction( intoMeters, glide );
		var merging = Time.Now - _lastFallImpactTime < FallImpactMergeSeconds;
		if ( merging && frac <= _lastFallImpactFraction )
			return;

		var owedBefore = merging ? _lastFallImpactFraction : 0f;
		_lastFallImpactTime = Time.Now;
		_lastFallImpactFraction = frac;
		if ( frac <= owedBefore )
			return;

		// Same landing reported again faster: send only the extra share, as the speed that is worth it.
		var reportSpeed = owedBefore > 0f ? SpeedForFallFraction( owedBefore, frac, intoMeters, glide ) : intoMeters;
		_vitals.OwnerReportFallImpact( reportSpeed, glide );
	}

	/// <summary>
	/// The speed whose damage share is <paramref name="frac"/> − <paramref name="owedBefore"/>, found by bisection on
	/// Vitals' own rule so the host still turns a speed into damage.
	/// </summary>
	float SpeedForFallFraction( float owedBefore, float frac, float intoMeters, bool glide )
	{
		var want = frac - owedBefore;
		var lo = 0f;
		var hi = intoMeters;
		for ( var i = 0; i < 24; i++ )
		{
			var mid = (lo + hi) * 0.5f;
			if ( _vitals.FallDamageFraction( mid, glide ) < want )
				lo = mid;
			else
				hi = mid;
		}

		return hi;
	}

	/// <summary>Owner: the wingsuit is about to snap the pawn onto the ground — report the speed it arrived with first.</summary>
	void ReportWingsuitTouchdown( bool wingsuitOpen )
	{
		var body = Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return;

		var normal = TryGetWingsuitGroundHit( out var hit, out var hasGround, maxAbove: WingsuitGroundStowDistance ) && hasGround
			? hit.Normal
			: Vector3.Up;
		ReportFallImpact( body.Velocity, normal, wingsuitOpen );
		// This touch is the landing: the OnLanded that follows must not count the same fall again without the glide discount.
		_fallTrackVelocity = Vector3.Zero;
	}
}
