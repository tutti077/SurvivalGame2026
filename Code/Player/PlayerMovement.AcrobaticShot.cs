using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Acrobatic Shot augment (Leg / Calves trigger, Mark 2026-12-02: "Can only be performed with a bow in hand and with ammo
/// in the players inventory, the player does a big backflipping leap while shooting the bow. The leap should be 1.5x the
/// jump height and the shot should occur like .2s after the trigger button was hit. In those .2s the player has leaped up
/// and backward and is kinda floating in the air. After the shot the player finishes the backflip and lands in like a
/// spiderman pose and stands back up to idle position. Give 10s cooldown for now").
/// <para>
/// The movement half, owner-driven velocity (real collision, no root writes):
/// <list type="number">
/// <item><b>Rise</b> (press → <see cref="AugmentDefinition.EffectSeconds"/>, the shot): up to <see cref="AugmentDefinition.EffectScale"/> ×
/// the normal jump's HEIGHT (height = JumpSpeed² / 2g, so the rise covers 1.5 × that, not 1.5 × the speed), on a speed
/// that runs down to zero right at the shot, and back along the body's facing;</item>
/// <item><b>Float</b>: the shot leaves (<see cref="PlayerCombat.OwnerFireAcrobaticShot"/>) and the pawn hangs at the top for
/// <see cref="AcrobaticShotFloatSeconds"/>;</item>
/// <item><b>Flip</b>: gravity takes it back down while it keeps drifting back, the clip finishing the backflip;</item>
/// <item><b>Landing</b>: the touchdown plays the crouched hero landing and the pawn stands still until it is up
/// (<see cref="AcrobaticShotLandingSeconds"/>).</item>
/// </list>
/// Movement, jump and sprint input are ignored from the press until the landing ends; the camera stays free and the body
/// holds the facing it had at the press (<see cref="PlayerAnimation.IsAcrobaticShotActive"/>, PlayerMovement.BodyTurn.cs).
/// The landing from ~2 m stays under the fall-damage safe speed, so no fall-damage exemption is needed.
/// </para>
/// </summary>
public sealed partial class PlayerMovement
{
	[Property, Group( "Acrobatic Shot" ), Title( "Leap back distance (m)" ), Description( "How far the backflip carries the pawn back over the whole flight. Designer meters; converted once via BodyHeight/1.8." ), Range( 0f, 8f ), Step( 0.1f )]
	public float AcrobaticShotBackMeters { get; set; } = 3f;

	[Property, Group( "Acrobatic Shot" ), Title( "Float after the shot (s)" ), Description( "The pawn hangs at the top of the leap this long after the arrow leaves, then falls through the rest of the flip." ), Range( 0f, 0.5f ), Step( 0.01f )]
	public float AcrobaticShotFloatSeconds { get; set; } = 0.12f;

	[Property, Group( "Acrobatic Shot" ), Title( "Landing lockout (s)" ), Description( "From the touchdown: the crouched hero landing and the stand. The landing clip spans it." ), Range( 0.3f, 2f ), Step( 0.05f )]
	public float AcrobaticShotLandingSeconds { get; set; } = 1f;

	const float AcrobaticShotDefaultHeightScale = 1.5f;
	const float AcrobaticShotDefaultShotSeconds = 0.2f;

	/// <summary>Still in the air this long after the press (fell off a ledge): the flip ends without the landing pose.</summary>
	const float AcrobaticShotMaxAirSeconds = 3f;

	/// <summary>IsOnGround can flicker off for a frame or two on rough ground — the trigger still counts as grounded this long after.</summary>
	const float GroundedGraceSeconds = 0.15f;

	/// <summary>Vertical speeds above this are a real jump or fall, not a ground flicker.</summary>
	const float GroundedGraceMaxVerticalSpeed = 60f;

	double _lastGroundedAt;

	enum AcrobaticShotPhase { None, Air, Landing }

	AcrobaticShotPhase _acroPhase;
	double _acroStartedAt;
	double _acroLandingUntil;
	float _acroShotSeconds;
	float _acroRiseHeight;
	Vector3 _acroBackDir;
	float _acroBackSpeed;
	bool _acroShotFired;

	/// <summary>Owner: the leap or its landing is running (input locked, the bow fires on its own).</summary>
	public bool IsAcrobaticShotActive => _acroPhase != AcrobaticShotPhase.None;

	/// <summary>
	/// Acrobatic Shot trigger: on the ground (or a blink after), a bow out with an arrow for it, free to act.
	/// False = nothing happened (no cooldown).
	/// </summary>
	public bool TryAugmentAcrobaticShot( AugmentDefinition def )
	{
		if ( def is null || !IsLocalMovementDriver() || IsAcrobaticShotActive )
			return false;

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() || _controller.IsSwimming )
			return false;

		if ( !_controller.IsOnGround && !WasGroundedWithinGrace() )
			return false;

		if ( IsHitReactionActive() || IsSnared || IsSeated || IsInBed || PodLocked || GrappleAttached || IsHeldByPlayerGrapple
		     || WingsuitDeployed || EventInputLocked || IsLedgePulling || IsDownwardStrikeActive || IsOverweight )
			return false;

		var combat = Components.Get<PlayerCombat>();
		if ( combat is null || !combat.OwnerCanBeginAcrobaticShot() )
			return false;

		var body = _controller.Body ?? Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return false;

		var g = AcrobaticShotGravity();
		var jumpSpeed = Math.Max( 1f, _controller.JumpSpeed );
		var heightScale = def.EffectScale > 0f ? def.EffectScale : AcrobaticShotDefaultHeightScale;
		// "1.5x the jump height": height, not speed (h = v² / 2g).
		_acroRiseHeight = jumpSpeed * jumpSpeed / (2f * g) * heightScale;
		_acroShotSeconds = Math.Clamp( def.EffectSeconds > 0f ? def.EffectSeconds : AcrobaticShotDefaultShotSeconds, 0.05f, 1f );

		var back = -Rotation.FromYaw( BodyYawDegrees ).Forward.WithZ( 0f );
		_acroBackDir = back.LengthSquared > 1e-6f ? back.Normal : -GameObject.WorldRotation.Forward.WithZ( 0f ).Normal;

		// The back distance spreads over the whole flight: rise + float + the fall from the top (flat ground).
		var airSeconds = AcrobaticShotPredictedAirSeconds( g );
		var unitsPerMeter = Math.Max( 24f, _controller.BodyHeight ) / 1.8f;
		_acroBackSpeed = Math.Max( 0f, AcrobaticShotBackMeters ) * unitsPerMeter / Math.Max( 0.1f, airSeconds );

		_acroPhase = AcrobaticShotPhase.Air;
		_acroStartedAt = Time.NowDouble;
		_acroShotFired = false;
		_fallTrackVelocity = Vector3.Zero;

		ClearActionIfPressed( JumpInputAction );
		_controller.Jump( Vector3.Up * AcrobaticShotRiseSpeed( 0f ) );
		body.Velocity = new Vector3( _acroBackDir.x * _acroBackSpeed, _acroBackDir.y * _acroBackSpeed, AcrobaticShotRiseSpeed( 0f ) );

		Components.Get<PlayerAnimation>()?.BeginAcrobaticShot( PlayerAnimation.AcrobaticShotClip.Air, airSeconds );
		return true;
	}

	/// <summary>Owner, every PreInput frame: remembers when the pawn last stood on the ground (<see cref="WasGroundedWithinGrace"/>).</summary>
	void TickGroundedGrace()
	{
		if ( !IsLocalMovementDriver() )
			return;

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is not null && _controller.IsOnGround )
			_lastGroundedAt = Time.NowDouble;
	}

	/// <summary>Grounded a blink ago and not launching or falling — treat as grounded for the trigger.</summary>
	bool WasGroundedWithinGrace()
	{
		if ( Time.NowDouble - _lastGroundedAt > GroundedGraceSeconds )
			return false;

		var body = _controller.Body ?? Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return true;

		return Math.Abs( body.Velocity.z ) < GroundedGraceMaxVerticalSpeed;
	}

	float AcrobaticShotGravity()
	{
		var gravity = Scene?.PhysicsWorld?.Gravity ?? new Vector3( 0f, 0f, -800f );
		return Math.Max( 1f, Math.Abs( gravity.z ) );
	}

	/// <summary>Rise + float + the fall from the top back to the take-off height.</summary>
	float AcrobaticShotPredictedAirSeconds( float g ) =>
		_acroShotSeconds + Math.Max( 0f, AcrobaticShotFloatSeconds ) + MathF.Sqrt( 2f * _acroRiseHeight / g );

	/// <summary>Rise speed at <paramref name="t"/> s: runs straight down to zero at the shot and covers exactly the rise height.</summary>
	float AcrobaticShotRiseSpeed( float t ) =>
		2f * _acroRiseHeight / _acroShotSeconds * Math.Max( 0f, 1f - t / _acroShotSeconds );

	/// <summary>Owner, every PreInput frame: drive the leap, loose the shot on time, hold the landing still.</summary>
	void TickAcrobaticShot()
	{
		if ( _acroPhase == AcrobaticShotPhase.None )
			return;

		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( _controller is null || body is null || !body.IsValid() )
		{
			EndAcrobaticShot( "no body" );
			return;
		}

		ClearActionIfPressed( JumpInputAction );
		if ( !string.IsNullOrWhiteSpace( SprintInputAction ) )
			ClearActionIfPressed( SprintInputAction );

		if ( _controller.IsSwimming || GrappleAttached || IsHeldByPlayerGrapple || IsSeated || WingsuitDeployed || IsHitReactionActive() )
		{
			EndAcrobaticShot( "interrupted" );
			return;
		}

		var now = Time.NowDouble;
		if ( _acroPhase == AcrobaticShotPhase.Landing )
		{
			if ( now >= _acroLandingUntil )
			{
				EndAcrobaticShot( null );
				return;
			}

			body.Velocity = new Vector3( 0f, 0f, Math.Min( 0f, body.Velocity.z ) );
			return;
		}

		var t = (float)(now - _acroStartedAt);

		if ( !_acroShotFired && t >= _acroShotSeconds )
		{
			_acroShotFired = true;
			Components.Get<PlayerCombat>()?.OwnerFireAcrobaticShot();
		}

		// Touchdown (the controller's OnLanded usually gets here first) — never in the first rising frames.
		if ( t > _acroShotSeconds && _controller.IsOnGround )
		{
			BeginAcrobaticShotLanding();
			return;
		}

		if ( t >= AcrobaticShotMaxAirSeconds )
		{
			EndAcrobaticShot( "still airborne" );
			return;
		}

		float vz;
		if ( t < _acroShotSeconds )
			vz = AcrobaticShotRiseSpeed( t );
		else if ( t < _acroShotSeconds + Math.Max( 0f, AcrobaticShotFloatSeconds ) )
			vz = 0f; // the float: hanging at the top while the arrow leaves
		else
			vz = body.Velocity.z; // gravity has it

		// Air control would steer the flip: re-assert the drift back every frame.
		body.Velocity = new Vector3( _acroBackDir.x * _acroBackSpeed, _acroBackDir.y * _acroBackSpeed, vz );
	}

	/// <summary>Owner, from <see cref="OnLanded"/>: the touchdown that ends the flip.</summary>
	void OnAcrobaticShotLanded()
	{
		if ( _acroPhase == AcrobaticShotPhase.Air && Time.NowDouble - _acroStartedAt > _acroShotSeconds )
			BeginAcrobaticShotLanding();
	}

	void BeginAcrobaticShotLanding()
	{
		// A shot that never fired (landed early on a slope) still goes on the touchdown.
		if ( !_acroShotFired )
		{
			_acroShotFired = true;
			Components.Get<PlayerCombat>()?.OwnerFireAcrobaticShot();
		}

		var seconds = Math.Clamp( AcrobaticShotLandingSeconds, 0.3f, 2f );
		_acroPhase = AcrobaticShotPhase.Landing;
		_acroLandingUntil = Time.NowDouble + seconds;

		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( body is not null && body.IsValid() )
			body.Velocity = new Vector3( 0f, 0f, Math.Min( 0f, body.Velocity.z ) );

		Components.Get<PlayerAnimation>()?.BeginAcrobaticShot( PlayerAnimation.AcrobaticShotClip.Land, seconds );
	}

	void EndAcrobaticShot( string cancelReason )
	{
		if ( _acroPhase == AcrobaticShotPhase.None )
			return;

		_acroPhase = AcrobaticShotPhase.None;
		_fallTrackVelocity = Vector3.Zero;

		// Cancelled mid-air (water, rope, seat, a hit, a long fall): the clip stops with it.
		if ( cancelReason is not null )
			Components.Get<PlayerAnimation>()?.BeginAcrobaticShot( PlayerAnimation.AcrobaticShotClip.None, 0f );
	}

	/// <summary>
	/// Usage: <c>acro_test</c> — the local pawn runs Acrobatic Shot through the normal start path (bow, ammo and ground
	/// checks included, no augment or cooldown needed). For filming the clips (Tools/sbox_film.py).
	/// </summary>
	[ConCmd( "acro_test" )]
	public static void ConCmdAcroTest()
	{
		var scene = Sandbox.Game.ActiveScene;
		PlayerMovement local = null;
		if ( scene is not null )
		{
			foreach ( var m in scene.GetAllComponents<PlayerMovement>() )
			{
				if ( m.IsLocalMovementDriver() )
				{
					local = m;
					break;
				}
			}
		}

		if ( local is null )
		{
			Log.Warning( "[Acro] acro_test: no local pawn." );
			return;
		}

		if ( !AugmentCatalog.TryGet( "augment_acrobatic_shot", out var def ) )
		{
			Log.Warning( "[Acro] acro_test: augment_acrobatic_shot is not in the catalog." );
			return;
		}

		var ok = local.TryAugmentAcrobaticShot( def );
		Log.Info( ok
			? $"[Acro] acro_test: up {local._acroRiseHeight:0} u, shot at {local._acroShotSeconds:0.##} s, back {local.AcrobaticShotBackMeters:0.#} m at {local._acroBackSpeed:0} u/s"
			: "[Acro] acro_test: refused (needs ground, a bow with ammo, free hands)" );
	}
}
