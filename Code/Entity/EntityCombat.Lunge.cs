using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The feral "magnet" (Mark 2026-12-22: "Can we somehow magnetize the feral attacks to the player? They miss every now
/// and then when a real player would hit so i wanted to give them a little guaranteed hit help, like make them lunge
/// forward just a tad"). Host only, ferals (<see cref="ChargesAttacks"/>) swinging at a player, numbers per difficulty
/// level in <c>scav_combat_styles.json</c> (<see cref="ScavCombatStyle.LungeExtraMeters"/> and the rest):
/// <list type="bullet">
/// <item><b>Turn assist</b> — in the last <see cref="LungeTurnWindowSeconds"/> of a windup the body (and the pinned swing
/// basis, <see cref="PlayerCombat.HostRepinEntitySwingYaw"/>) turns toward where the player will be at the blade's
/// contact, at most <see cref="ScavCombatStyle.LungeTurnDegreesPerSecond"/>, only while the player is within the reach +
/// <see cref="ScavCombatStyle.LungeExtraMeters"/> and the <see cref="ScavCombatStyle.LungeConeDegrees"/> cone. A charge
/// already turns after its target the whole windup (<see cref="TrackChargeAim"/>), so it is left to that.</item>
/// <item><b>Lunge</b> — from <see cref="LungeLeadSeconds"/> before the release opens (the nav agent's pick-up, as
/// <c>EntityBrain.FeralArriveSlackSeconds</c>) to the release's end, a player standing past the reach but within
/// <see cref="ScavCombatStyle.LungeExtraMeters"/> more and inside the cone pulls the feral straight in, just far enough
/// to stand inside its reach, at most <see cref="ScavCombatStyle.LungeMaxMeters"/> from where the lunge began. The brain
/// walks it there on the nav agent (<c>EntityBrain.FeralLunge</c>), so walls stop it like any other move.</item>
/// </list>
/// Not a guaranteed hit: the sweep, the guard geometry, chambers and the swing's timing decide as before, the damage is
/// untouched, and a player who leaves the cone or the extra distance once the lunge has started ends it for that swing
/// (a dodge).
/// </summary>
public sealed partial class EntityCombat
{
	/// <summary>The turn assist runs in this last part of a windup (seconds before the strike).</summary>
	const float LungeTurnWindowSeconds = 0.3f;
	/// <summary>The lunge starts this long before the release opens, so the nav agent is moving when the blade comes round.</summary>
	const float LungeLeadSeconds = 0.1f;
	/// <summary>The lunge stops with the player this far (units) inside the reach, not on its very edge.</summary>
	const float LungeOverlapUnits = 4f;

	ushort _lungeSeq;
	bool _lungeTracked;
	/// <summary>The lunge of swing <see cref="_lungeSeq"/> has moved the feral at least once.</summary>
	bool _lungeEngaged;
	/// <summary>The player dodged out of the cone or the extra distance after the lunge began: no more lunge this swing.</summary>
	bool _lungeDropped;
	Vector3 _lungeOrigin;

	/// <summary>The magnet's target: a player pawn (<see cref="PlayerVitals"/>) the feral is fighting. Scav-vs-scav
	/// (<c>scav_brawl</c>) and walls get no help.</summary>
	bool IsLungeTarget()
	{
		if ( !ChargesAttacks || Combat is null || _foe is null || _foeOf != _attackTarget || _attackTarget is not { IsValid: true } )
			return false;

		if ( _lungeTargetOf != _attackTarget )
		{
			_lungeTargetOf = _attackTarget;
			_lungeTargetIsPlayer = _attackTarget.Components.Get<PlayerVitals>( FindMode.EverythingInSelfAndDescendants ) is not null;
		}

		return _lungeTargetIsPlayer;
	}

	GameObject _lungeTargetOf;
	bool _lungeTargetIsPlayer;

	/// <summary>Flat offset from its root to the target's aim point and whether that is inside the lunge cone of its facing
	/// (the locked swing facing while one is in flight).</summary>
	bool InLungeCone( Vector3 flatToTarget )
	{
		if ( flatToTarget.LengthSquared < 1f )
			return true;

		var facingYaw = _lockedAttackRotation.Angles().yaw;
		var toYaw = Rotation.LookAt( flatToTarget.Normal, Vector3.Up ).Angles().yaw;
		return MathF.Abs( Angles.NormalizeAngle( toYaw - facingYaw ) ) <= Math.Max( 0f, Style.LungeConeDegrees );
	}

	/// <summary>
	/// Host, a feral's own swing winding up (not a charge): in the last <see cref="LungeTurnWindowSeconds"/> the body and
	/// the pinned swing turn toward the player's position at contact, capped at the level's
	/// <see cref="ScavCombatStyle.LungeTurnDegreesPerSecond"/>. A player outside the cone or past the extra distance is not
	/// followed (dodged).
	/// </summary>
	void TickLungeTurn( in HostSwingView own )
	{
		if ( !IsLungeTarget() || IsChargeSwing( in own ) )
			return;

		var st = Style;
		var rate = Math.Max( 0f, st.LungeTurnDegreesPerSecond );
		var strikeIn = OwnStrikeInSeconds;
		if ( rate <= 0f || strikeIn <= 0f || strikeIn > LungeTurnWindowSeconds )
			return;

		var to = (GetTargetAimPoint( _attackTarget ) - GameObject.WorldPosition).WithZ( 0f );
		var extra = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, st.LungeExtraMeters ) );
		if ( to.Length > StrikeReachUnits() + extra || !InLungeCone( to ) )
			return;

		// Led to the blade's contact by both bodies' motion, as the charge aims (TrackChargeAim).
		var lead = strikeIn + FeralContactLeadSeconds;
		var aim = GetTargetAimPoint( _attackTarget ) + _targetVelocity * lead;
		var led = (aim - (GameObject.WorldPosition + _selfVelocity * lead)).WithZ( 0f );
		if ( led.LengthSquared < 1f )
			return;

		const float hitchCapSeconds = 0.05f;
		var currentYaw = _lockedAttackRotation.Angles().yaw;
		var wanted = Rotation.LookAt( led.Normal, Vector3.Up ).Angles().yaw;
		var budget = rate * Math.Min( Math.Max( Time.Delta, 1e-4f ), hitchCapSeconds );
		var step = Math.Clamp( Angles.NormalizeAngle( wanted - currentYaw ), -budget, budget );
		if ( MathF.Abs( step ) < 0.01f )
			return;

		var yaw = currentYaw + step;
		_lockedAttackRotation = Rotation.FromYaw( yaw );
		GameObject.WorldRotation = _lockedAttackRotation;
		Combat.HostRepinEntitySwingYaw( yaw );
	}

	/// <summary>
	/// Host → brain, each frame of a feral's Attacking: where its lunge wants it now. True with <paramref name="goal"/> (a
	/// point on the line to the player, at most the rest of <see cref="ScavCombatStyle.LungeMaxMeters"/> from here) and
	/// <paramref name="speedUnits"/> (the pace that gets there by the end of the release; the brain never moves it slower
	/// than its run) while the lunge applies; <paramref name="fresh"/> on its first frame for this swing (move at once).
	/// False otherwise - the brain's own in-and-out then moves it.
	/// </summary>
	internal bool TryGetLungeGoal( out Vector3 goal, out float speedUnits, out bool fresh )
	{
		goal = default;
		speedUnits = 0f;
		fresh = false;
		if ( IsProxy || !IsLungeTarget() || !Combat.TryGetHostSwing( out var own ) || own.Phase == MeleeSwingPhase.Recovery )
			return false;

		var st = Style;
		var budget = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, st.LungeMaxMeters ) );
		var extra = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, st.LungeExtraMeters ) );
		if ( budget < 1f || extra < 1f )
			return false;

		var now = Time.NowDouble;
		var active = MeleeAttackPath.GetActiveDurationSeconds( Combat );
		double timeLeft;
		if ( own.Phase == MeleeSwingPhase.Windup )
		{
			// A charge still held has no strike time yet (it lets go once in reach); a planned feint never strikes.
			if ( own.Sequence == _planSeq && ((_chargePlanned && !_releaseSent) || _feintPlanned) )
				return false;

			var strikeIn = OwnStrikeInSeconds;
			if ( strikeIn > LungeLeadSeconds )
				return false;
			timeLeft = strikeIn + active;
		}
		else
		{
			var releaseAt = double.IsNaN( own.ReleaseStartAt ) ? now : own.ReleaseStartAt;
			timeLeft = releaseAt + active - now;
		}

		if ( timeLeft <= 0.02 )
			return false;

		if ( !_lungeTracked || own.Sequence != _lungeSeq )
		{
			_lungeTracked = true;
			_lungeSeq = own.Sequence;
			_lungeEngaged = false;
			_lungeDropped = false;
			_lungeOrigin = GameObject.WorldPosition;
		}

		if ( _lungeDropped )
			return false;

		var to = (GetTargetAimPoint( _attackTarget ) - GameObject.WorldPosition).WithZ( 0f );
		var gap = to.Length;
		var reach = StrikeReachUnits();
		if ( gap > reach + extra || !InLungeCone( to ) )
		{
			// Before it began nothing is lost (the player may still come into the band); once it began it is a dodge.
			if ( _lungeEngaged )
			{
				_lungeDropped = true;
				Duel( $"lunge dropped: {(gap > reach + extra ? $"out of range ({gap / 40f:0.00} m)" : "out of the cone")}" );
			}
			return false;
		}

		var need = gap - (reach - LungeOverlapUnits);
		if ( need <= 0f || gap < 1f )
			return false;   // already inside the reach

		var used = (GameObject.WorldPosition - _lungeOrigin).WithZ( 0f ).Length;
		var left = budget - used;
		if ( left < 1f )
			return false;

		var step = Math.Min( need, left );
		goal = GameObject.WorldPosition + to / gap * step;
		speedUnits = step / (float)timeLeft;
		if ( !_lungeEngaged )
		{
			_lungeEngaged = true;
			fresh = true;
			Duel( $"lunge {step / 40f:0.00} m over {timeLeft:0.00}s (gap {gap / 40f:0.00} m, reach {reach / 40f:0.00} m)" );
		}

		return true;
	}
}
