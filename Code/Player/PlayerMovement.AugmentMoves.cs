using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The movement half of the AugmentsList melee moves (Mark's sheet, 2026-12-28), on the owner like Charge!: the pawn's
/// motion is owner-simulated, so the owner runs the move and the host watches the pawn and lands the hits
/// (<c>PlayerAugments.MeleeMoves.cs</c>).
/// <list type="bullet">
/// <item><b>Ram Skull</b>: "charge enemies to deal big damage/stun them, left/right controls ... decreased so youre sorta
/// locked into running straight until you hit the opponent, travel for 5s, or hit an obstacle" - the heading turns toward
/// the camera only at <see cref="RamSkullSteerDegreesPerSecond"/>.</item>
/// <item><b>Upward Slash</b>: "Leap higher than standard jump and do an uppercut attack".</item>
/// <item><b>Jetblade</b>: "Propel upward and forward, player can then strike in time for a fast moving attack".</item>
/// <item><b>Flying Squirrel</b>: "Only possible while moving fast, do a flying sidekick toward where youre looking ... can
/// only travel 10m".</item>
/// </list>
/// Also the two click-to-fire aim modes: <b>Arm Cannon</b> ("brings up the trajectory guide and the aoe zone, clicking left
/// click fires it") and <b>Choke Hold</b>'s throw ("once theyre in our control we just click to throw where were looking").
/// </summary>
public sealed partial class PlayerMovement
{
	const float RamSkullSteerDegreesPerSecond = 35f;
	/// <summary>Ram Skull ends against an obstacle when the pawn keeps under this share of its run speed.</summary>
	const float RamSkullStallFraction = 0.35f;
	const float FlyingSquirrelMinSpeedFraction = 0.75f;
	const float FlyingSquirrelMaxPitchUp = 20f;
	const float FlyingSquirrelMaxPitchDown = 30f;

	enum AugmentMove : byte
	{
		None = 0,
		RamSkull = 1,
		UpwardSlash = 2,
		Jetblade = 3,
		FlyingSquirrel = 4,
	}

	AugmentMove _augMove;
	double _augMoveStartedAt;
	double _augMoveUntil;
	Vector3 _augMoveDir;
	float _augMoveSpeed;
	readonly List<PlayerAugments.ChargeContact> _augMoveContacts = new();

	/// <summary>Owner: one of the augment melee moves owns the pawn's motion.</summary>
	public bool IsAugmentMoveActive => _augMove != AugmentMove.None;

	float PawnUnitsPerMeter()
	{
		_controller ??= Components.Get<PlayerController>();
		return Math.Max( 1f, _controller is not null && _controller.IsValid() ? _controller.BodyHeight : 72f ) / 1.8f;
	}

	bool AugmentMoveBlocked()
	{
		_controller ??= Components.Get<PlayerController>();
		return _controller is null || !_controller.IsValid() || _controller.IsSwimming
		       || IsHitReactionActive() || IsSnared || IsSeated || IsInBed || PodLocked || GrappleAttached || IsHeldByPlayerGrapple
		       || WingsuitDeployed || EventInputLocked || IsLedgePulling || IsPunchRooted() || IsAcrobaticShotActive || _slideActive
		       || IsChargeActive || IsChargeRooted || IsDownwardStrikeActive || IsAugmentMoveActive;
	}

	/// <summary>Owner: start the move <paramref name="def"/> drives. False = nothing happened (no cooldown, no strata).</summary>
	public bool TryAugmentMove( AugmentDefinition def )
	{
		if ( def is null || !IsLocalMovementDriver() || AugmentMoveBlocked() )
			return false;

		var body = _controller.Body ?? Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return false;

		var u = PawnUnitsPerMeter();
		var yaw = _controller.EyeAngles.yaw;
		var flat = Rotation.FromYaw( yaw ).Forward.WithZ( 0f ).Normal;
		var now = Time.NowDouble;

		switch ( def.ResolvedAbility )
		{
			case AugmentAbility.RamSkull:
				if ( !_controller.IsOnGround )
					return false;
				_augMove = AugmentMove.RamSkull;
				_augMoveDir = flat;
				_augMoveSpeed = (def.SpeedMeters > 0f ? def.SpeedMeters : 9f) * u;
				_augMoveUntil = now + (def.EffectSeconds > 0f ? def.EffectSeconds : 5f);
				break;

			case AugmentAbility.UpwardSlash:
				if ( !_controller.IsOnGround )
					return false;
				_augMove = AugmentMove.UpwardSlash;
				_augMoveDir = flat;
				body.Velocity = new Vector3( body.Velocity.x, body.Velocity.y, (def.SpeedMeters > 0f ? def.SpeedMeters : 8.5f) * u );
				_augMoveUntil = now + 0.6;
				break;

			case AugmentAbility.Jetblade:
				_augMove = AugmentMove.Jetblade;
				_augMoveDir = flat;
				_augMoveSpeed = (def.SpeedMeters > 0f ? def.SpeedMeters : 14f) * u;
				body.Velocity = flat * _augMoveSpeed + Vector3.Up * (6f * u);
				_augMoveUntil = now + (def.EffectSeconds > 0f ? def.EffectSeconds : 0.7f);
				break;

			case AugmentAbility.FlyingSquirrel:
			{
				var horizontal = body.Velocity.WithZ( 0f ).Length;
				if ( horizontal < _designRunSpeed * FlyingSquirrelMinSpeedFraction )
				{
					ShowActionNoticeLocal( "Flying Squirrel needs a running start" );
					return false;
				}

				var pitch = Math.Clamp( _controller.EyeAngles.pitch, -FlyingSquirrelMaxPitchUp, FlyingSquirrelMaxPitchDown );
				_augMove = AugmentMove.FlyingSquirrel;
				_augMoveDir = new Angles( pitch, yaw, 0f ).ToRotation().Forward.Normal;
				_augMoveSpeed = (def.SpeedMeters > 0f ? def.SpeedMeters : 16f) * u;
				var reach = def.RangeMeters > 0f ? def.RangeMeters : 10f;
				_augMoveUntil = now + reach * u / Math.Max( 1f, _augMoveSpeed );
				break;
			}

			default:
				return false;
		}

		_augMoveStartedAt = now;
		return true;
	}

	/// <summary>Owner, every PreInput frame: hold the move's motion, end it on time, contact, an obstacle or an interruption.</summary>
	void TickAugmentMoves()
	{
		TickAugmentAimClicks();

		if ( _augMove == AugmentMove.None )
			return;

		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( _controller is null || body is null || !body.IsValid() || _controller.IsSwimming || IsSeated || IsSnared
		     || GrappleAttached || IsHeldByPlayerGrapple || WingsuitDeployed || EventInputLocked || PodLocked || IsInBed )
		{
			_augMove = AugmentMove.None;
			return;
		}

		var now = Time.NowDouble;
		var age = now - _augMoveStartedAt;
		if ( now >= _augMoveUntil )
		{
			EndAugmentMove( body );
			return;
		}

		ClearActionIfPressed( JumpInputAction );
		switch ( _augMove )
		{
			case AugmentMove.RamSkull:
			{
				// Steering is dulled, not gone: the heading creeps toward the camera.
				var want = Rotation.FromYaw( _controller.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal;
				var maxTurn = RamSkullSteerDegreesPerSecond * Time.Delta * MathF.PI / 180f;
				var angle = MathF.Acos( Math.Clamp( Vector3.Dot( _augMoveDir, want ), -1f, 1f ) );
				if ( angle > 1e-4f )
					_augMoveDir = Vector3.Lerp( _augMoveDir, want, Math.Clamp( maxTurn / angle, 0f, 1f ) ).WithZ( 0f ).Normal;

				// An obstacle: still running into something after the start.
				if ( age > 0.35 && body.Velocity.WithZ( 0f ).Length < _augMoveSpeed * RamSkullStallFraction )
				{
					EndAugmentMove( body );
					return;
				}

				_augMoveContacts.Clear();
				PlayerAugments.CollectChargeContacts( Scene, GameObject, GameObject.WorldPosition, _augMoveDir, 1f, _augMoveContacts );
				for ( var i = 0; i < _augMoveContacts.Count; i++ )
				{
					if ( _augMoveContacts[i].Size == TrapSize.None )
						continue;
					// "until you hit the opponent": the ram ends on the first body it meets.
					EndAugmentMove( body );
					return;
				}

				body.Velocity = new Vector3( _augMoveDir.x * _augMoveSpeed, _augMoveDir.y * _augMoveSpeed, body.Velocity.z );
				break;
			}

			case AugmentMove.Jetblade:
				body.Velocity = new Vector3( _augMoveDir.x * _augMoveSpeed, _augMoveDir.y * _augMoveSpeed, body.Velocity.z );
				break;

			case AugmentMove.FlyingSquirrel:
				if ( age > 0.15 && _controller.IsOnGround )
				{
					EndAugmentMove( body );
					return;
				}

				body.Velocity = _augMoveDir * _augMoveSpeed;
				break;
		}
	}

	void EndAugmentMove( Rigidbody body )
	{
		var was = _augMove;
		_augMove = AugmentMove.None;
		if ( body is null || !body.IsValid() )
			return;

		// The kick and the ram stop where they end; the leaps keep falling.
		if ( was is AugmentMove.RamSkull or AugmentMove.FlyingSquirrel )
			body.Velocity = new Vector3( 0f, 0f, Math.Min( 0f, body.Velocity.z ) );
	}

	// ── Click-to-fire aim modes (Arm Cannon, Choke Hold) ────────────────────────────────────

	/// <summary>Owner, in PreInput before combat reads it: a left click while an aim mode is up fires it and is eaten.</summary>
	void TickAugmentAimClicks()
	{
		var augments = ResolveAugments();
		if ( augments is null || !augments.OwnerHasAimMode )
			return;

		if ( GameInput.Pressed( "Attack1" ) )
		{
			GameInput.Suppress( "Attack1" );
			augments.OwnerAimModeClick();
			return;
		}

		if ( GameInput.Down( "Attack1" ) )
			GameInput.Suppress( "Attack1" );
	}
}
