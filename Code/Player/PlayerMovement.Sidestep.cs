using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The fast sidestep (Mark 2026-12-29, Playtest notes: "a sort of fast sidestep ... right click plus W or A or S or D and
/// space bar. So to quickly kinda dodge an incoming attack i block, and hit spacebar while moving out of the way ... This
/// should not give I-frames and should be based on timing and actually missing it. Dodge should have .1s windup, take .5s
/// to actually do it and have a .4s recovery to start. Should take 10stamina away and pause regen for 2s").
/// <para>
/// On the machine that drives the pawn, from the ground: Block held (the <c>Attack2</c> row of Settings &gt; Controls,
/// right click by default) and Jump pressed while a move key is held. The Jump is eaten (no hop) and the pawn steps the way
/// the keys point, relative to the camera: <see cref="SidestepWindupSeconds"/> planted, then
/// <see cref="SidestepMoveSeconds"/> covering <see cref="SidestepDistanceMeters"/> (fast out, easing in), then
/// <see cref="SidestepRecoverySeconds"/> at a crawl before the next step or a jump. There are no i-frames: the pawn's hit
/// colliders never change, so a blade still lands if it reaches where the body is - the dodge works by being out of the
/// swing's path in time. The cost is paid on the host (<see cref="RpcHostSpendSidestep"/>): <see cref="SidestepStaminaCost"/>
/// with stamina regen held <see cref="SidestepRegenPauseSeconds"/>. Not enough stamina: no step (and no hop either).
/// The legs show it through the movement blend (a strafe or back step at that speed); there is no clip of its own yet.
/// </para>
/// </summary>
public sealed partial class PlayerMovement
{
	[Property, Group( "Sidestep" ), Title( "Windup (s)" ), Range( 0f, 0.5f ), Step( 0.01f )]
	public float SidestepWindupSeconds { get; set; } = 0.1f;

	[Property, Group( "Sidestep" ), Title( "Move (s)" ), Range( 0.1f, 1.5f ), Step( 0.01f )]
	public float SidestepMoveSeconds { get; set; } = 0.5f;

	[Property, Group( "Sidestep" ), Title( "Recovery (s)" ), Range( 0f, 1.5f ), Step( 0.01f )]
	public float SidestepRecoverySeconds { get; set; } = 0.4f;

	/// <summary>Ground covered over the move (meters, pawn scale).</summary>
	[Property, Group( "Sidestep" ), Title( "Distance (m)" ), Range( 0.5f, 6f ), Step( 0.1f )]
	public float SidestepDistanceMeters { get; set; } = 2.5f;

	[Property, Group( "Sidestep" ), Title( "Stamina cost" ), Range( 0f, 50f ), Step( 1f )]
	public float SidestepStaminaCost { get; set; } = 10f;

	[Property, Group( "Sidestep" ), Title( "Regen pause (s)" ), Range( 0f, 10f ), Step( 0.1f )]
	public float SidestepRegenPauseSeconds { get; set; } = 2f;

	/// <summary>Horizontal speed cap while planted (windup) and in the recovery (meters per second).</summary>
	const float SidestepPlantedMetersPerSecond = 1.2f;

	enum SidestepPhase : byte { None, Windup, Move, Recovery }

	SidestepPhase _sidestepPhase;
	double _sidestepStartedAt;
	Vector3 _sidestepDir;

	/// <summary>Owner: in a sidestep (windup, move or recovery).</summary>
	public bool IsSidestepActive => _sidestepPhase != SidestepPhase.None;

	/// <summary>Owner: the step itself is carrying the body (not the windup or recovery).</summary>
	public bool IsSidestepMoving => _sidestepPhase == SidestepPhase.Move;

	/// <summary>Owner, every PreInput frame: start a sidestep on Block + Jump + a move key, and run the one in progress.</summary>
	void TickSidestep()
	{
		if ( _sidestepPhase != SidestepPhase.None )
		{
			TickSidestepMotion();
			return;
		}

		if ( !GameInput.Pressed( JumpInputAction ) || !GameInput.Down( SidestepBlockAction() ) )
			return;

		var dir = SidestepInputDirection();
		if ( dir.LengthSquared < 1e-6f )
			return;   // Block + Jump with no direction: an ordinary jump

		// From here the press is the sidestep's, whether or not it can go: no hop out of a guard.
		ClearActionIfPressed( JumpInputAction );

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() || !_controller.IsOnGround || AugmentMoveBlocked() || IsDownwardStrikeActive )
			return;
		if ( _vitals is null || !_vitals.HasStaminaFor( SidestepStaminaCost ) )
			return;

		_sidestepDir = dir;
		_sidestepStartedAt = Time.NowDouble;
		_sidestepPhase = SidestepPhase.Windup;
		if ( SidestepStaminaCost > 0f && !_vitals.InfiniteStamina )
		{
			if ( Networking.IsHost || GameObject.Network is not { Active: true } )
				HostSpendSidestep();
			else
				RpcHostSpendSidestep();
		}

		TickSidestepMotion();
	}

	/// <summary>The block button the sidestep reads (the combat component's, Attack2 by default).</summary>
	string SidestepBlockAction() =>
		Components.Get<PlayerCombat>()?.BlockAction is { Length: > 0 } action ? action : "Attack2";

	/// <summary>The held move keys as a level world direction, relative to where the camera looks (zero for none).</summary>
	Vector3 SidestepInputDirection()
	{
		var forward = (GameInput.Down( "Forward" ) ? 1f : 0f) - (GameInput.Down( "Backward" ) ? 1f : 0f);
		var right = (GameInput.Down( "Right" ) ? 1f : 0f) - (GameInput.Down( "Left" ) ? 1f : 0f);
		if ( MathF.Abs( forward ) < 0.5f && MathF.Abs( right ) < 0.5f )
			return Vector3.Zero;

		_controller ??= Components.Get<PlayerController>();
		var yaw = _controller is not null && _controller.IsValid() ? _controller.EyeAngles.yaw : WorldRotation.Yaw();
		var basis = Rotation.FromYaw( yaw );
		var dir = (basis.Forward * forward + basis.Right * right).WithZ( 0f );
		return dir.LengthSquared < 1e-6f ? Vector3.Zero : dir.Normal;
	}

	void TickSidestepMotion()
	{
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( _controller is null || body is null || !body.IsValid() || _controller.IsSwimming || IsSeated || IsSnared
		     || GrappleAttached || IsHeldByPlayerGrapple || WingsuitDeployed || EventInputLocked || PodLocked || IsInBed )
		{
			_sidestepPhase = SidestepPhase.None;
			return;
		}

		var windup = Math.Max( 0f, SidestepWindupSeconds );
		var move = Math.Max( 0.05f, SidestepMoveSeconds );
		var recovery = Math.Max( 0f, SidestepRecoverySeconds );
		var t = (float)(Time.NowDouble - _sidestepStartedAt);

		_sidestepPhase = t < windup ? SidestepPhase.Windup
			: t < windup + move ? SidestepPhase.Move
			: t < windup + move + recovery ? SidestepPhase.Recovery
			: SidestepPhase.None;
		if ( _sidestepPhase == SidestepPhase.None )
			return;

		// No hop out of any part of it.
		ClearActionIfPressed( JumpInputAction );

		var upm = PawnUnitsPerMeter();
		var v = body.Velocity;
		if ( _sidestepPhase == SidestepPhase.Move )
		{
			// Speed falls as a quarter cosine over the move: fast out of the guard, settling at the end. Its integral over the
			// move is 2/pi of the peak, so the peak is the distance x pi / (2 x move seconds).
			var u = Math.Clamp( (t - windup) / move, 0f, 1f );
			var peak = SidestepDistanceMeters * MathF.PI / (2f * move) * upm;
			var speed = peak * MathF.Cos( u * MathF.PI * 0.5f );
			body.Velocity = new Vector3( _sidestepDir.x * speed, _sidestepDir.y * speed, v.z );
			return;
		}

		// Windup and recovery: planted, at most a shuffle.
		var flat = v.WithZ( 0f );
		var cap = SidestepPlantedMetersPerSecond * upm;
		if ( flat.Length > cap )
		{
			flat = flat.Normal * cap;
			body.Velocity = new Vector3( flat.x, flat.y, v.z );
		}
	}

	/// <summary>Owner → host: pay for the sidestep.</summary>
	[Rpc.Host]
	void RpcHostSpendSidestep()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostSpendSidestep();
	}

	/// <summary>Host: the stamina cost, with regen held for <see cref="SidestepRegenPauseSeconds"/>.</summary>
	void HostSpendSidestep()
	{
		_vitals ??= Components.Get<PlayerVitals>();
		if ( _vitals is null || _vitals.InfiniteStamina || SidestepStaminaCost <= 0f )
			return;

		var spend = _vitals.StaminaCostAfterAugments( SidestepStaminaCost );
		if ( VitalsAuthority.Instance is { } authority )
			authority.TryApplyDeltas( GameObject, 0f, -spend, _vitals, regenDelaySeconds: Math.Max( 0f, SidestepRegenPauseSeconds ) );
		else
			_vitals.RequestVitalsDelta( 0f, -spend );
	}
}
