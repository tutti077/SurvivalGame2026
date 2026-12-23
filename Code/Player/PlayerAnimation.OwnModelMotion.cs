using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The player body's live motion layer (Mark 2026-12-21: "Running jumping, grapple sway all seem too light of an
/// animation. I want them like exaggerated so the player FEELS like theyre playing a game and not controlling a
/// character"). Tuning: <c>data/player_motion.json</c> (<see cref="PlayerMotionTuning"/>).
/// <para>
/// Nothing in the clips answers how the pawn's speed CHANGES: the controller reaches a run in about 0.1 s and the
/// body stood bolt upright through starts, stops and turns. This layer tips the whole drawn body (the
/// <c>OwnModelBody</c> object, never the engine body, its colliders or the host's hit path):
/// </para>
/// <list type="bullet">
/// <item>on the ground about the feet - forward into a speed-up, back into a stop, sideways into a turn or a strafe
/// start (the gap between the pawn's velocity and a "felt" velocity that lags it by <c>leanLagSeconds</c>), plus a
/// steady lean with forward speed, and a forward tip on a hard landing; a spring that swings a little past and settles;</item>
/// <item>hanging on the grapple about the hand on the rope - the body hangs along the rope line, through a slow spring
/// with little damping, so the legs trail the swing and swing past the bottom.</item>
/// </list>
/// The walk / run blend's move parameters also follow the speed over <c>moveBlendSeconds</c> instead of jumping with it.
/// The layer fades out while anything else owns the body's stance: a weapon pose, guard, strike or the bow (blade_test:
/// the drawn blade must stay on the host's path), seats, swimming, the wingsuit, the mantle, a bed, the hit reaction.
/// </summary>
public partial class PlayerAnimation
{
	Vector3 _motionFeltVelocity;          // m/s, world, lags the pawn's velocity
	bool _motionFeltValid;
	Vector2 _motionTilt;                  // degrees: x forward lean, y bank toward the body's right
	Vector2 _motionTiltSpeed;             // degrees / s
	float _motionWeight;                  // 0..1, the layer shown
	float _motionRope;                    // 0..1, how much the pivot has moved up to the hand on the rope
	bool _motionWasGrounded = true;
	float _motionAirVz;                   // m/s, the last vertical speed in the air (+ up)
	Vector2 _motionMove;                  // m/s, the move parameters as shown
	bool _motionMoveValid;
	bool _motionApplied;

	/// <summary>
	/// Hard cap on the side-to-side bank into a turn or a strafe start, degrees, on what the spring SHOWS (it swings past
	/// its target, so the data's <c>bankMaxDegrees</c> alone was not a maximum). Mark 2026-12-22: "The player seems to lean
	/// left/right while turning a SHITLOAD. Can you make that minimal?" - it was 4 degrees per m/s up to 20, about 25
	/// with the overshoot; now <c>bankDegreesPerMps</c> 1 and never past this.
	/// </summary>
	const float OwnMotionBankCapDegrees = 3f;

	/// <summary>
	/// Hard cap on the forward / back lean off the rope (speed-ups, stops, the steady speed lean and the hard-landing tip),
	/// degrees, on what the spring SHOWS. Mark 2026-12-22: "Player leans back/forward too much, the 10 degrees thing should
	/// be limited for this too" - the same 5-10 as the grapple lean (<see cref="OwnGrappleTiltCapDegrees"/>); it was up to
	/// 20 forward, 15 back and an 18 degree landing tip, more with the spring's swing past.
	/// </summary>
	const float OwnMotionPitchCapDegrees = 8f;

	/// <summary>
	/// The hanging body's whole tilt from upright on the grapple, degrees, in any direction: this layer's rope tilt plus
	/// the grapple_dangle clip's own lean blend (<see cref="OwnDangleLeanCapDegrees"/>, PlayerAnimation.OwnModel.cs). Mark
	/// 2026-12-22: "The player leaning while grappling is really bad, can you make that like 5-10 degree lean at most?"
	/// (it was up to 60 degrees here, more with the spring's swing past, plus 40 or so in the clip's corners).
	/// </summary>
	const float OwnGrappleTiltCapDegrees = 8f;

	/// <summary>This layer's share of <see cref="OwnGrappleTiltCapDegrees"/>: the rest is the dangle clip's lean.</summary>
	static float OwnMotionRopeCapDegrees( PlayerMotionTuning tuning )
		=> Math.Clamp( tuning.RopeMaxDegrees, 0f, Math.Max( 0f, OwnGrappleTiltCapDegrees - OwnDangleLeanCapDegrees ) );

	/// <summary>The bank's limit on the ground or in the air: the data's, never past <see cref="OwnMotionBankCapDegrees"/>.</summary>
	static float OwnMotionBankLimitDegrees( PlayerMotionTuning tuning )
		=> Math.Clamp( tuning.BankMaxDegrees, 0f, OwnMotionBankCapDegrees );

	/// <summary>The forward / back lean's limit off the rope: the data's, never past <see cref="OwnMotionPitchCapDegrees"/>.</summary>
	static float OwnMotionPitchLimitDegrees( PlayerMotionTuning tuning, bool forward )
		=> Math.Clamp( forward ? tuning.LeanForwardMaxDegrees : tuning.LeanBackMaxDegrees, 0f, OwnMotionPitchCapDegrees );

	/// <summary><paramref name="v"/> shortened to <paramref name="max"/> if it is longer (the same limit in every direction).</summary>
	static Vector2 OwnClampLength( Vector2 v, float max )
	{
		var length = v.Length;
		return length > max && length > 1e-5f ? v * (max / length) : v;
	}

	/// <summary>
	/// The walk / run blend's move parameters (m/s, body frame), eased toward the pawn's speed. Called from
	/// <see cref="DriveOwnModel"/> in place of setting them straight from the velocity.
	/// </summary>
	Vector2 OwnMotionMove( Vector2 wanted, float frameDelta )
	{
		var tuning = PlayerMotionTuning.Current;
		if ( !tuning.IsOn || tuning.MoveBlendSeconds <= 1e-3f || !_motionMoveValid )
		{
			_motionMove = wanted;
			_motionMoveValid = true;
			return wanted;
		}

		if ( frameDelta > 0f )
			_motionMove = Vector2.Lerp( _motionMove, wanted, 1f - MathF.Exp( -frameDelta / tuning.MoveBlendSeconds ) );
		return _motionMove;
	}

	/// <summary>
	/// End of <see cref="DriveOwnModel"/>: the lean / bank / rope tilt of the drawn body for this frame, set on the body
	/// object before the frame's bones are made. <paramref name="stanceBusy"/>: a weapon pose, strike, guard or the bow shows.
	/// </summary>
	void DriveOwnMotion( SkinnedModelRenderer body, PlayerMovement movement, Vector3 velocity, bool grounded, bool stanceBusy, float frameDelta )
	{
		if ( !_ownModelObject.IsValid() )
			return;

		var tuning = PlayerMotionTuning.Current;
		var vel = velocity / OwnModelUnitsPerMeter;
		var hanging = movement.IsValid() && movement.GrappleAttached && !grounded && !movement.IsLedgePulling;
		var excluded = stanceBusy || _hitReactionPoseActive || _ledgeMantlePoseActive || _acroPoseActive || _bedPoseApplied
		               || (movement.IsValid() && (movement.IsSeated || movement.IsWingsuitDeployed || movement.IsLedgePulling
		                                          || movement.PodLocked || movement.IsRagdollFrozen))
		               || (_ownController.IsValid() && _ownController.IsSwimming);
		var wanted = tuning.IsOn && !excluded ? 1f : 0f;
		var fade = Math.Max( 0.02f, tuning.FadeSeconds );

		if ( frameDelta <= 0f )
		{
			ApplyOwnMotion( tuning );
			return;
		}

		// a teleport, a respawn or a hitch: no felt speed to lean into, start over
		var dt = Math.Min( frameDelta, 0.1f );
		if ( !_motionFeltValid || (vel - _motionFeltVelocity).Length > 40f )
		{
			_motionFeltVelocity = vel;
			_motionFeltValid = true;
		}

		_motionWeight = MathX.Approach( _motionWeight, wanted, dt / fade );
		_motionRope = MathX.Approach( _motionRope, hanging ? 1f : 0f, dt / 0.2f );

		var rot = body.WorldRotation;
		var forward = rot.Forward;
		var right = rot.Right;
		var up = rot.Up;
		Vector2 target;
		float hz, damping;
		if ( hanging )
		{
			// hang along the rope: the body's up points from the hand to the anchor
			var pivot = body.WorldPosition + up * (tuning.RopePivotMeters * OwnModelUnitsPerMeter);
			var toAnchor = movement.GrappleRopeAnchorWorld - pivot;
			var along = Vector3.Dot( toAnchor, up );
			// limited as a length, not per axis: a diagonal swing must not tilt further than a straight one
			target = along > 1f
				? OwnClampLength( new Vector2(
					MathX.RadianToDegree( MathF.Atan2( Vector3.Dot( toAnchor, forward ), along ) ) * tuning.RopeAlignShare,
					MathX.RadianToDegree( MathF.Atan2( Vector3.Dot( toAnchor, right ), along ) ) * tuning.RopeAlignShare ), OwnMotionRopeCapDegrees( tuning ) )
				: Vector2.Zero;
			hz = tuning.RopeSpringHz;
			damping = tuning.RopeSpringDamping;
		}
		else
		{
			// lean into what the felt velocity has not caught up with yet: a speed-up, a stop, a turn
			var gap = (vel - _motionFeltVelocity).WithZ( 0f );
			var gapForward = Vector3.Dot( gap, forward );
			var gapRight = Vector3.Dot( gap, right );
			var speedForward = Vector3.Dot( vel.WithZ( 0f ), forward );
			var share = grounded ? 1f : tuning.AirLeanShare;
			target = new Vector2(
				Math.Clamp( (gapForward * tuning.LeanDegreesPerMps + Math.Max( 0f, speedForward ) * tuning.SpeedLeanDegreesPerMps) * share,
					-OwnMotionPitchLimitDegrees( tuning, false ), OwnMotionPitchLimitDegrees( tuning, true ) ),
				Math.Clamp( gapRight * tuning.BankDegreesPerMps * share, -OwnMotionBankLimitDegrees( tuning ), OwnMotionBankLimitDegrees( tuning ) ) );
			hz = tuning.LeanSpringHz;
			damping = tuning.LeanSpringDamping;
		}

		// a hard landing tips the body forward (the spring brings it back)
		if ( grounded && !_motionWasGrounded )
		{
			var impact = -_motionAirVz - tuning.LandMinSpeedMps;
			if ( impact > 0f )
				_motionTiltSpeed.x += Math.Min( impact * tuning.LandPitchDegreesPerMps, Math.Min( tuning.LandPitchMaxDegrees, OwnMotionPitchCapDegrees ) ) * MathF.Tau * Math.Max( 0.1f, hz );
		}
		if ( !grounded )
			_motionAirVz = vel.z;
		_motionWasGrounded = grounded;

		// the felt velocity catches up
		var lag = Math.Max( 0.02f, tuning.LeanLagSeconds );
		_motionFeltVelocity = Vector3.Lerp( _motionFeltVelocity, vel, 1f - MathF.Exp( -dt / lag ) );

		// a damped spring toward the target, in small steps (a long frame would make it ring)
		var omega = MathF.Tau * Math.Clamp( hz, 0.1f, 20f );
		var zeta = Math.Clamp( damping, 0.05f, 2f );
		var steps = (int)MathF.Ceiling( dt / 0.01f );
		var h = dt / steps;
		for ( var i = 0; i < steps; i++ )
		{
			var accel = (target - _motionTilt) * (omega * omega) - _motionTiltSpeed * (2f * zeta * omega);
			_motionTiltSpeed += accel * h;
			_motionTilt += _motionTiltSpeed * h;
		}
		_motionTilt = new Vector2( Math.Clamp( _motionTilt.x, -75f, 75f ), Math.Clamp( _motionTilt.y, -75f, 75f ) );
		CapOwnMotionTilt( tuning );

		ApplyOwnMotion( tuning );
	}

	/// <summary>
	/// The caps on what the spring shows (Mark 2026-12-22, <see cref="OwnMotionBankCapDegrees"/> and
	/// <see cref="OwnGrappleTiltCapDegrees"/>): the bank on the ground and in the air, and the whole tilt on the rope. The
	/// limits move between the two with <see cref="_motionRope"/> (0.2 s), so getting on or off the rope never jumps.
	/// Speed pushing further out at a limit is dropped, so the spring comes back from the limit instead of hanging on it.
	/// </summary>
	void CapOwnMotionTilt( PlayerMotionTuning tuning )
	{
		var rope = Math.Clamp( _motionRope, 0f, 1f );
		var ropeCap = OwnMotionRopeCapDegrees( tuning );
		var bankCap = OwnMotionBankLimitDegrees( tuning ) + (ropeCap - OwnMotionBankLimitDegrees( tuning )) * rope;
		var lengthCap = 75f + (ropeCap - 75f) * rope;

		// forward / back: each way its own limit off the rope, the rope's whole-tilt cap on it
		var fwdCap = OwnMotionPitchLimitDegrees( tuning, true ) + (ropeCap - OwnMotionPitchLimitDegrees( tuning, true )) * rope;
		var backCap = OwnMotionPitchLimitDegrees( tuning, false ) + (ropeCap - OwnMotionPitchLimitDegrees( tuning, false )) * rope;
		if ( _motionTilt.x > fwdCap || _motionTilt.x < -backCap )
		{
			var side = Math.Sign( _motionTilt.x );
			_motionTilt = new Vector2( side > 0 ? fwdCap : -backCap, _motionTilt.y );
			if ( _motionTiltSpeed.x * side > 0f )
				_motionTiltSpeed = new Vector2( 0f, _motionTiltSpeed.y );
		}

		if ( Math.Abs( _motionTilt.y ) > bankCap )
		{
			var side = Math.Sign( _motionTilt.y );
			_motionTilt = new Vector2( _motionTilt.x, side * bankCap );
			if ( _motionTiltSpeed.y * side > 0f )
				_motionTiltSpeed = new Vector2( _motionTiltSpeed.x, 0f );
		}

		var length = _motionTilt.Length;
		if ( length > lengthCap && length > 1e-5f )
		{
			var dir = _motionTilt * (1f / length);
			_motionTilt = dir * lengthCap;
			var outward = _motionTiltSpeed.x * dir.x + _motionTiltSpeed.y * dir.y;
			if ( outward > 0f )
				_motionTiltSpeed -= dir * outward;
		}
	}

	/// <summary>The body object's local tilt about its pivot (the feet on the ground, the hand on the rope).</summary>
	void ApplyOwnMotion( PlayerMotionTuning tuning )
	{
		var weight = _motionWeight * _motionWeight * (3f - 2f * _motionWeight);
		if ( weight <= 1e-4f )
		{
			if ( _motionApplied )
			{
				_ownModelObject.LocalRotation = Rotation.Identity;
				_ownModelObject.LocalPosition = Vector3.Zero;
				_motionApplied = false;
			}
			if ( _motionWeight <= 0f )
			{
				_motionTilt = Vector2.Zero;
				_motionTiltSpeed = Vector2.Zero;
			}
			return;
		}

		var pitch = MathX.DegreeToRadian( _motionTilt.x * weight );
		var roll = MathX.DegreeToRadian( _motionTilt.y * weight );
		// local frame of the body object: forward +X, left +Y, up +Z
		var upAxis = (Vector3.Up + Vector3.Forward * MathF.Tan( pitch ) + Vector3.Right * MathF.Tan( roll )).Normal;
		var forwardAxis = (Vector3.Forward - upAxis * Vector3.Dot( Vector3.Forward, upAxis )).Normal;
		var turn = Rotation.LookAt( forwardAxis, upAxis );
		var pivot = Vector3.Up * (_motionRope * tuning.RopePivotMeters * OwnModelUnitsPerMeter);
		_ownModelObject.LocalRotation = turn;
		_ownModelObject.LocalPosition = pivot - turn * pivot;
		_motionApplied = true;
	}
}
