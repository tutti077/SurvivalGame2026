using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Charge! augment (Arm / Shoulders trigger, Mark 2026-12-23 AugmentProg: "charge forward for 3s knocking anything medium
/// size or smaller over" - "If the player misses the charge then theyre stuck stationary for 2s (while enemies land a hit
/// and advance)").
/// <para>
/// The movement half, on the owner: from the ground, the pawn runs straight along the camera's heading at the augment's
/// <see cref="AugmentDefinition.EffectScale"/> (m/s) for <see cref="AugmentDefinition.EffectSeconds"/>. The knock-downs are
/// the host's (<c>PlayerAugments.Charge.cs</c>: it watches the charging pawn and knocks over every creature of trap size
/// Small it reaches). The owner runs the same contact test for itself, so a charge that met something is never punished
/// for lag; the host also tells the owner when it lands one (<see cref="OwnerNoteChargeConnected"/>). A Large creature (a
/// bear, a boneback) stops the charge dead without falling. A charge that met nothing at all roots the pawn for
/// <see cref="ChargeMissRootSeconds"/>; an interrupted one (seat, rope, snare, water) just ends.
/// </para>
/// </summary>
public sealed partial class PlayerMovement
{
	const float ChargeDefaultSpeedMeters = 9f;
	const float ChargeDefaultSeconds = 3f;
	/// <summary>Owner contact polls per second while charging (the host polls on its own clock).</summary>
	const float ChargeContactPollHz = 15f;
	/// <summary>A host "you hit something" that arrives this soon after a miss root started lifts the root (lag, not a miss).</summary>
	const float ChargeLateHitForgiveSeconds = 0.5f;

	/// <summary>Seconds a charge that hit nothing leaves the player stuck in place (Mark 2026-12-23: "stuck stationary for 2s").</summary>
	[Property, Group( "Augments" ), Title( "Charge miss root (s)" ), Range( 0f, 10f ), Step( 0.25f )]
	public float ChargeMissRootSeconds { get; set; } = 2f;

	bool _chargeActive;
	bool _chargeConnected;
	double _chargeUntil;
	double _chargeNextPollAt;
	double _chargeRootUntil;
	double _chargeRootStartedAt;
	Vector3 _chargeDir;
	float _chargeSpeed;
	float _chargeReachMeters;
	readonly List<PlayerAugments.ChargeContact> _chargeContacts = new();

	/// <summary>Owner: running a Charge!.</summary>
	public bool IsChargeActive => _chargeActive;

	/// <summary>Owner: stuck in place after a charge that hit nothing.</summary>
	public bool IsChargeRooted => Time.NowDouble < _chargeRootUntil;

	/// <summary>Charge! trigger: grounded and free to move. False = nothing happened (no cooldown).</summary>
	public bool TryAugmentCharge( AugmentDefinition def )
	{
		if ( def is null || !IsLocalMovementDriver() || _chargeActive || IsChargeRooted )
			return false;

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() || !_controller.IsOnGround || _controller.IsSwimming )
			return false;

		if ( IsHitReactionActive() || IsSnared || IsSeated || IsInBed || PodLocked || GrappleAttached || IsHeldByPlayerGrapple
		     || WingsuitDeployed || EventInputLocked || IsLedgePulling || IsOverweight || IsPunchRooted() || IsAcrobaticShotActive
		     || _slideActive )
			return false;

		var body = _controller.Body ?? Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return false;

		// Straight along where the camera looks, level: the host takes the same heading from the synced eye angles.
		var dir = Rotation.FromYaw( _controller.EyeAngles.yaw ).Forward.WithZ( 0f );
		if ( dir.LengthSquared < 1e-6f )
			return false;

		var speedMeters = def.EffectScale > 1f ? def.EffectScale : ChargeDefaultSpeedMeters;
		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : ChargeDefaultSeconds;

		_chargeDir = dir.Normal;
		// Pawn distances: BodyHeight 72 ≈ 1.8 m (CLAUDE.md meters table).
		_chargeSpeed = speedMeters * Math.Max( 1f, _controller.BodyHeight ) / 1.8f;
		_chargeReachMeters = Math.Max( 0.3f, def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 1f );
		_chargeUntil = Time.NowDouble + seconds;
		_chargeNextPollAt = 0;
		_chargeConnected = false;
		_chargeActive = true;
		TickChargeMotion();
		return true;
	}

	/// <summary>Host → owner: the host knocked something over with this charge (it counts as a hit even if the owner missed it).</summary>
	internal void OwnerNoteChargeConnected()
	{
		_chargeConnected = true;
		if ( IsChargeRooted && Time.NowDouble - _chargeRootStartedAt < ChargeLateHitForgiveSeconds )
			_chargeRootUntil = 0;
	}

	/// <summary>Owner, every PreInput frame: hold the charge's speed and heading, poll for contacts, end it on time or interruption.</summary>
	void TickChargeMotion()
	{
		if ( IsChargeRooted )
		{
			ClearActionIfPressed( JumpInputAction );
			var rootedBody = _controller?.Body ?? Components.Get<Rigidbody>();
			if ( _controller is not null && _controller.IsOnGround && rootedBody is not null && rootedBody.IsValid() )
				rootedBody.Velocity = new Vector3( 0f, 0f, rootedBody.Velocity.z );
		}

		if ( !_chargeActive )
			return;

		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( _controller is null || body is null || !body.IsValid() )
		{
			EndCharge( interrupted: true, blocked: false );
			return;
		}

		if ( _controller.IsSwimming || IsSeated || IsSnared || GrappleAttached || IsHeldByPlayerGrapple || WingsuitDeployed
		     || EventInputLocked || PodLocked || IsInBed || IsHitReactionActive() )   // a hit stops the run (no miss root)
		{
			EndCharge( interrupted: true, blocked: false );
			return;
		}

		var now = Time.NowDouble;
		if ( now >= _chargeNextPollAt )
		{
			_chargeNextPollAt = now + 1.0 / ChargeContactPollHz;
			_chargeContacts.Clear();
			PlayerAugments.CollectChargeContacts( Scene, GameObject, GameObject.WorldPosition, _chargeDir, _chargeReachMeters, _chargeContacts );
			for ( var i = 0; i < _chargeContacts.Count; i++ )
			{
				if ( _chargeContacts[i].Size == TrapSize.None )
					continue;

				_chargeConnected = true;
				if ( _chargeContacts[i].Size == TrapSize.Large )
				{
					// Too big to knock over: the charge stops against it (a hit, not a miss).
					EndCharge( interrupted: false, blocked: true );
					return;
				}
			}
		}

		if ( now >= _chargeUntil )
		{
			EndCharge( interrupted: false, blocked: false );
			return;
		}

		// No hop out of a charge; the controller's friction and air control would bend it, so it is re-asserted every frame.
		ClearActionIfPressed( JumpInputAction );
		body.Velocity = new Vector3( _chargeDir.x * _chargeSpeed, _chargeDir.y * _chargeSpeed, body.Velocity.z );
	}

	void EndCharge( bool interrupted, bool blocked )
	{
		if ( !_chargeActive )
			return;

		_chargeActive = false;
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		var missed = !interrupted && !blocked && !_chargeConnected;

		// Stopped by something big, or missed: the run ends on the spot. A charge through its targets runs out at run pace.
		if ( (blocked || missed) && body is not null && body.IsValid() )
			body.Velocity = new Vector3( 0f, 0f, body.Velocity.z );

		if ( missed && ChargeMissRootSeconds > 0f )
		{
			_chargeRootStartedAt = Time.NowDouble;
			_chargeRootUntil = _chargeRootStartedAt + ChargeMissRootSeconds;
		}
	}
}
