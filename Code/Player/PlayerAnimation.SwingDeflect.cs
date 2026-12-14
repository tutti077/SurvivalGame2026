using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The attacker's side of a block (Mark 2026-11-25: "Play a weapon recoil or deflection animation instead of allowing
/// the weapon to clip through the defender. If possible I even want my sword to meet up with their sword as we block"):
/// the host's deflect notice (<see cref="PlayerCombat"/> SwingDeflect) → <see cref="SwordDeflectPose"/> stops the sword
/// hand where this machine's strike clip reached the guard, holds it there, and eases it back while the graph is cut out
/// of the strike (<c>b_sword_interrupt</c>) into the wind-up clip near its cocked end - the blade rebounds the way it came -
/// and then to the waist rest. The defender's sword reaches to the same point (<c>PlayerAnimation.GuardMeet.cs</c>).
/// Presentation only.
/// </summary>
public sealed partial class PlayerAnimation
{
	readonly SwordDeflectPose _swordDeflect = new();
	/// <summary>When this machine's current strike clip started (b_attack), for the contact time on its clip.</summary>
	double _swordStrikeShownAt = double.NaN;
	bool _swordDeflectIk;
	bool _swordDeflectOwnsGraph;

	/// <summary>Every peer, from the host: this pawn's swing was stopped at <paramref name="progress01"/> of its damage arc.</summary>
	public void BeginSwingDeflect( byte attackType, float progress01, GameObject defender )
	{
		if ( !PlayMeleeSwingAnimation || !GameObject.IsValid() )
			return;

		// Only the swing on screen: a strike playing, or one still waiting for its cue on this machine.
		if ( !_swordStrikeScheduled && !_swordStrikeStarted )
			return;
		if ( attackType != _swordAttackType )
			return;

		_swordDeflect.Begin( progress01, _swordStrikeStarted ? _swordStrikeShownAt : double.NaN, Time.NowDouble, defender );
		Components.Get<PlayerCombat>()?.LogMeleeAnimStart( "graph strike deflected",
			$"type={MeleeAttackTypes.Label( attackType )} at {progress01:0.##} of the arc" );
	}

	/// <summary>The strike clip just started on this machine (<see cref="TickMeleeSwing"/>).</summary>
	void OnSwordStrikeShown( double now )
	{
		_swordStrikeShownAt = now;
		_swordDeflect.OnStrikeStarted( now );
	}

	/// <summary>A new swing, the guard or a cancel takes the sword arm: a running rebound lets go.</summary>
	void ReleaseSwordDeflect()
	{
		_swordDeflect.Release( Time.NowDouble );
		_swordDeflectOwnsGraph = false;
	}

	/// <summary>
	/// <see cref="TickMeleeSwing"/>: while the rebound runs it owns the graph's sword parameters - cut out of the strike
	/// into the wind-up clip near cocked, then the carry (on guard) - and the swing ends with it. True = handled this frame.
	/// </summary>
	bool TickSwordDeflectGraph( SkinnedModelRenderer body, double now, bool meleeHold )
	{
		var phase = _swordDeflect.GraphPhase( now );
		if ( phase == SwordDeflectPose.Phase.None )
		{
			if ( _swordDeflectOwnsGraph )
			{
				_swordDeflectOwnsGraph = false;
				if ( _swordStrikeStarted )
					EndMeleeSwing( "deflect done" );
			}

			return false;
		}

		// The guard taking over (the blocked recovery is over) lets the rebound go.
		if ( IsGuardStanceShown() || _swordCocked )
		{
			ReleaseSwordDeflect();
			return false;
		}

		_swordDeflectOwnsGraph = true;
		_meleeAttackAnimBusyUntilSandbox = Math.Max( now, _swordDeflect.EndsAt );
		if ( !meleeHold )
			return true;

		SetSwordGuardParam( body, false );
		SetSwordInterruptParam( body, true );
		if ( phase == SwordDeflectPose.Phase.Bounce )
		{
			SetSwordWindParam( body, SwordDeflectPose.BounceWind );
			SetSwordPoseParam( body, CockedPoseForSwing() );
		}
		else
			SetSwordPoseParam( body, CarrySwordPose );
		return true;
	}

	/// <summary>
	/// OnPreRender, after the held sword was placed: records the strike's hand pose and weapon, and looks for the frame the
	/// blades met (<see cref="SwordDeflectPose.TryFreeze"/>).
	/// </summary>
	void TickSwordDeflectRecord()
	{
		var body = ResolveBody();
		if ( body is null || !body.IsValid() || _hitReactionPoseActive )
			return;

		var now = Time.NowDouble;
		if ( _swordStrikeStarted && !double.IsNaN( _swordStrikeShownAt ) )
		{
			var hasBlade = TryGetHeldBladeWorld( out var heel, out var tip );
			_swordDeflect.Record( body, "hand_R", hasBlade, heel, tip, _swordStrikeShownAt, now );
		}

		var unitsPerMeter = ResolveCombat() is { IsValid: true } combat ? combat.GetPawnUnitsPerMeter() : 72f / 1.8f;   // Citizen BodyHeight 72 = 1.8 m
		var wasPending = _swordDeflect.IsPending;
		_swordDeflect.TryFreeze( body, now, strikeGone: !_swordStrikeStarted, unitsPerMeter );
		if ( wasPending && _swordDeflect.IsFrozen )
			ResolveCombat()?.LogMeleeAnimStart( "graph strike stopped at the guard", _swordDeflect.FreezeNote );
	}

	/// <summary>
	/// OnPreRender, before the guard meet and the held sword: holds the sword arm where the blades met (two-bone solve on
	/// top of the graph) while it eases back.
	/// </summary>
	void TickSwordDeflectPose()
	{
		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		var now = Time.NowDouble;
		if ( _hitReactionPoseActive || ResolvePresentationHoldPose() != HoldPose.MeleeTwoHand )
		{
			_swordDeflect.Reset();
			ClearSwordDeflectIk( body );
			return;
		}


		// The first-person rest grip owns the right arm while it is shown (PlayerAnimation.FirstPerson.cs).
		if ( _firstPersonSwordHold is not null
		     || !_swordDeflect.TryGetHandTarget( body, "hand_R", now, out var handPos, out var handRot ) )
		{
			ClearSwordDeflectIk( body );
			return;
		}

		var basis = body.GameObject.WorldRotation;
		var animRight = TryGetAnimationHand( body, "hand_R", out var rightBefore );
		if ( SolveTwoBoneArm( body, "arm_upper_R", "arm_lower_R", "hand_R", handPos, basis.Right * 0.7f + Vector3.Down * 0.7f, handRot ) is null )
			return;

		_swordDeflectIk = true;
		// Two-handed grip: the left hand moves with the right.
		if ( !MeleeOneHandedGrip && animRight && TryGetAnimationHand( body, "hand_L", out var leftBefore ) )
			_ = SolveTwoBoneArm( body, "arm_upper_L", "arm_lower_L", "hand_L", leftBefore.Position + (handPos - rightBefore.Position),
				basis.Left * 0.7f + Vector3.Down * 0.7f, null );
	}

	static bool TryGetAnimationHand( SkinnedModelRenderer body, string hand, out Transform tx )
	{
		tx = default;
		var bone = body.Model?.Bones?.GetBone( hand );
		return bone is not null && body.TryGetBoneTransformAnimation( bone, out tx );
	}

	void ClearSwordDeflectIk( SkinnedModelRenderer body )
	{
		if ( !_swordDeflectIk )
			return;

		_swordDeflectIk = false;
		// No per-bone clear exists; every other arm solve of this frame runs after this.
		body.SceneModel?.ClearBoneOverrides();
	}
}
