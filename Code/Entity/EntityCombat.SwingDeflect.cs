using System;
using Sandbox;

namespace Survival;

/// <summary>
/// A scav's blocked swing stops at the guard and springs back to the waist, exactly like a pawn's
/// (<see cref="SwordDeflectPose"/>, <c>PlayerAnimation.SwingDeflect.cs</c>): the host's deflect notice arrives through the
/// scav's <see cref="PlayerCombat"/> (<c>OnSwingDeflectedLocal</c>). Presentation only, every peer.
/// </summary>
public sealed partial class EntityCombat
{
	readonly SwordDeflectPose _deflect = new();
	double _strikeShownAt = double.NaN;
	bool _deflectIk;
	bool _deflectOwnsGraph;

	/// <summary>Every peer: this scav's swing was stopped at <paramref name="progress01"/> of its damage arc.</summary>
	internal void OnSwingDeflected( byte attackType, float progress01, GameObject defender )
	{
		_ = attackType;
		var now = Time.NowDouble;
		var striking = now < _strikeEndsAt && !double.IsNaN( _strikeShownAt );
		_deflect.Begin( progress01, striking ? _strikeShownAt : double.NaN, now, defender );
	}

	/// <summary>Grip-side point and tip of the held sword (world) as placed this frame. False without one.</summary>
	public bool TryGetHeldBladeWorld( out Vector3 heel, out Vector3 tip )
	{
		heel = default;
		tip = default;
		if ( _sword is null || !_sword.IsValid() )
			return false;

		var rot = _sword.WorldRotation;
		var butt = _sword.WorldPosition + rot * _swordFit.ButtPoint;
		var head = rot * _swordFit.HeadDir;
		heel = butt + head * (_swordFit.Length * 0.3f);
		tip = butt + head * _swordFit.Length;
		return true;
	}

	/// <summary>The strike clip just started (<c>b_attack</c>).</summary>
	void OnStrikeShown( double now )
	{
		_strikeShownAt = now;
		_deflect.OnStrikeStarted( now );
	}

	/// <summary>While the rebound runs: cut out of the strike into the wind-up near cocked, then the waist rest. True = handled.</summary>
	bool TickDeflectGraph( double now, bool guard )
	{
		var phase = _deflect.GraphPhase( now );
		if ( phase == SwordDeflectPose.Phase.None )
		{
			if ( _deflectOwnsGraph )
			{
				_deflectOwnsGraph = false;
				_strikeEndsAt = Math.Min( _strikeEndsAt, now );   // the strike is over: the waist rest under it
			}

			return false;
		}

		if ( guard || SwordCocked )
		{
			_deflect.Release( now );
			_deflectOwnsGraph = false;
			return false;
		}

		_deflectOwnsGraph = true;
		SetInterrupt( true );
		if ( phase == SwordDeflectPose.Phase.Bounce )
		{
			SetWind( SwordDeflectPose.BounceWind );
			SetPose( SwingAttackType switch
			{
				MeleeAttackTypes.Left => PoseCockedL,
				MeleeAttackTypes.Forward => PoseCockedOver,
				_ => PoseCockedR
			} );
		}
		else
			SetPose( CarryPose( now ) );
		return true;
	}

	/// <summary>OnPreRender, after the sword was placed: record the strike's hand and sword, find the frame the blades met.</summary>
	void TickDeflectRecord()
	{
		var now = Time.NowDouble;
		var striking = now < _strikeEndsAt;
		if ( striking && !double.IsNaN( _strikeShownAt ) )
		{
			var hasBlade = TryGetHeldBladeWorld( out var heel, out var tip );
			_deflect.Record( _body, "hand_R", hasBlade, heel, tip, _strikeShownAt, now );
		}

		var unitsPerMeter = Combat is not null && Combat.IsValid() ? Combat.GetPawnUnitsPerMeter() : 72f / 1.8f;
		_deflect.TryFreeze( _body, now, strikeGone: !striking, unitsPerMeter );
	}

	/// <summary>OnPreRender, before the sword is placed: hold the sword arm where the blades met while it eases back.</summary>
	void TickDeflectPose()
	{
		var now = Time.NowDouble;
		if ( !_deflect.TryGetHandTarget( _body, "hand_R", now, out var handPos, out var handRot ) )
		{
			if ( _deflectIk )
			{
				_deflectIk = false;
				_body.SceneModel?.ClearBoneOverrides();
			}

			return;
		}

		var basis = _body.GameObject.WorldRotation;
		_deflectIk |= TwoBoneArmIk.TrySolve( _body, "arm_upper_R", "arm_lower_R", "hand_R", handPos,
			basis.Right * 0.7f + Vector3.Down * 0.7f, handRot, out _ );
	}
}
