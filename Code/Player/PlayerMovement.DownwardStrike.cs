using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Downward Strike augment (Torso / Abs trigger, Mark 2026-12-02: "If the player is airborne and they activate this augment
/// then they should automatically do a big overhead attack straight downward that cancels all momentum they currently have
/// and just sends them downward fast with the sword strike held ... If theyre in this downward strike for 3s and havent hit
/// the ground then just cancel it").
/// <para>
/// The movement half: the owner zeroes the pawn's speed and holds it straight down at the augment's
/// <see cref="AugmentDefinition.EffectScale"/> (m/s) until the ground, or cancels after <see cref="AugmentDefinition.EffectSeconds"/>.
/// The held overhead pose and the landing hit belong to <see cref="PlayerCombat"/> (<c>PlayerCombat.DownwardStrike.cs</c>).
/// The dive's touchdown takes no fall damage: the activation threw the fall's speed away, and the landing is the strike.
/// </para>
/// </summary>
public sealed partial class PlayerMovement
{
	const float DownwardStrikeDefaultSpeedMeters = 24f;
	const float DownwardStrikeDefaultTimeoutSeconds = 3f;

	/// <summary>Seconds after the dive ends in which a landing report is the dive's own touchdown (no fall damage).</summary>
	const float DownwardStrikeLandingGraceSeconds = 0.5f;

	bool _downwardStrikeActive;
	double _downwardStrikeUntil;
	float _downwardStrikeSpeed;
	double _downwardStrikeEndedAt = double.NegativeInfinity;

	/// <summary>Owner: the pawn is diving in a Downward Strike.</summary>
	public bool IsDownwardStrikeActive => _downwardStrikeActive;

	/// <summary>Owner: this landing belongs to a Downward Strike (diving, or it just ended) — fall damage skips it.</summary>
	bool DownwardStrikeAbsorbsLanding =>
		_downwardStrikeActive || Time.NowDouble - _downwardStrikeEndedAt < DownwardStrikeLandingGraceSeconds;

	/// <summary>
	/// Downward Strike trigger: airborne only, a melee weapon in hand and free to swing (<see cref="PlayerCombat.OwnerCanBeginDownwardStrike"/>).
	/// False = nothing happened (no cooldown).
	/// </summary>
	public bool TryAugmentDownwardStrike( AugmentDefinition def )
	{
		if ( def is null || !IsLocalMovementDriver() || _downwardStrikeActive )
			return false;

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() || _controller.IsOnGround || _controller.IsSwimming )
			return false;

		if ( IsHitReactionActive() || IsSnared || IsSeated || IsInBed || PodLocked || GrappleAttached || IsHeldByPlayerGrapple
		     || WingsuitDeployed || EventInputLocked || IsLedgePulling )
			return false;

		var combat = Components.Get<PlayerCombat>();
		if ( combat is null || !combat.OwnerCanBeginDownwardStrike() )
			return false;

		var body = _controller.Body ?? Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return false;

		var speedMeters = def.EffectScale > 1f ? def.EffectScale : DownwardStrikeDefaultSpeedMeters;
		var timeout = def.EffectSeconds > 0f ? def.EffectSeconds : DownwardStrikeDefaultTimeoutSeconds;

		// Pawn distances: BodyHeight 72 ≈ 1.8 m (CLAUDE.md meters table) — converted once, here.
		_downwardStrikeSpeed = speedMeters * Math.Max( 1f, _controller.BodyHeight ) / 1.8f;
		_downwardStrikeUntil = Time.NowDouble + timeout;
		_downwardStrikeActive = true;

		// "cancels all momentum they currently have": the fall so far and any sideways speed are gone.
		body.Velocity = Vector3.Down * _downwardStrikeSpeed;
		_fallTrackVelocity = Vector3.Zero;

		combat.OwnerBeginDownwardStrike();
		return true;
	}

	/// <summary>Owner, every PreInput frame: hold the dive straight down; end it on the ground, cancel it on timeout / water / rope / seat.</summary>
	void TickDownwardStrike()
	{
		if ( !_downwardStrikeActive )
			return;

		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( _controller is null || body is null || !body.IsValid() )
		{
			EndDownwardStrike( landed: false, "no body" );
			return;
		}

		if ( _controller.IsOnGround )
		{
			EndDownwardStrike( landed: true, "ground" );
			return;
		}

		if ( Time.NowDouble >= _downwardStrikeUntil )
		{
			EndDownwardStrike( landed: false, "timed out in the air" );
			return;
		}

		if ( _controller.IsSwimming || GrappleAttached || IsHeldByPlayerGrapple || IsSeated || WingsuitDeployed )
		{
			EndDownwardStrike( landed: false, "interrupted" );
			return;
		}

		// Controller air control and gravity would bend / speed the dive: re-assert it every frame.
		body.Velocity = Vector3.Down * _downwardStrikeSpeed;
		Components.Get<PlayerCombat>()?.OwnerTickDownwardStrike();
	}

	/// <summary>Owner, from <see cref="OnLanded"/>: the touchdown that ends a dive.</summary>
	void OnDownwardStrikeLanded()
	{
		if ( _downwardStrikeActive )
			EndDownwardStrike( landed: true, "landed" );
	}

	void EndDownwardStrike( bool landed, string reason )
	{
		if ( !_downwardStrikeActive )
			return;

		_downwardStrikeActive = false;
		_fallTrackVelocity = Vector3.Zero;
		if ( landed )
			_downwardStrikeEndedAt = Time.NowDouble;

		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		// A cancelled dive stops hurtling: the pawn falls on from rest (a timeout is a cancel, not a launch).
		if ( !landed && body is not null && body.IsValid() )
			body.Velocity = Vector3.Zero;

		Components.Get<PlayerCombat>()?.OwnerEndDownwardStrike( landed, reason );
	}
}
