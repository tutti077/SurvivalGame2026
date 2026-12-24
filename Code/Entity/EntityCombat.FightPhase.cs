using System;
using Sandbox;

namespace Survival;

/// <summary>Where a feral stands in one fight (<see cref="EntityCombat.FightPhase"/>, Mark 2026-12-24).</summary>
public enum FeralFightPhase : byte
{
	/// <summary>Nobody has landed a hit yet (it or its opponent): it comes straight in with its first charge, no breathers.</summary>
	FightStart,
	/// <summary>The main loop: hits have landed, health above the low-health line. It stays close, follows you when you
	/// back off and charges its next swing on the way in, with short Rupu breathers.</summary>
	MidCombat,
	/// <summary>At or under <see cref="ScavCombatStyle.FeralLowHealthFraction"/>: no breathers, no break-off, no dodging
	/// out; it stays inside its own reach and swings as fast as it can (a block and strike finishes it).</summary>
	LowHealth,
}

/// <summary>
/// Feral fight phases (Mark 2026-12-24: "The feral AI isn't great at the moment, like after every hit they back up really
/// far etc and it becomes me like chasing them, they should be chasing me ... the goal is for them to be responsive to
/// what the player is actually doing and not just kinda have a set animation loop. Maybe we need some inter combat
/// states? Like fightStart is when the feral hasnt been hit and hasnt hit any player. MidCombat ... our main combat loop.
/// They should queue an attack and start walking to the player so it lands as they get within range. LowHealth they
/// should just kinda get as close as they can to the player and swing as fast as possible"). Host only, ferals
/// (<see cref="ChargesAttacks"/>) fighting an opponent with a <see cref="PlayerCombat"/>; numbers per difficulty level in
/// <c>scav_combat_styles.json</c> (<c>feral*</c> rows).
/// <list type="bullet">
/// <item>The fight's count (hits taken, hits landed, swings thrown) is per opponent: a new target, or this long
/// (<see cref="FightForgetSeconds"/>) out of any fight, starts a fresh fight in <see cref="FeralFightPhase.FightStart"/>.</item>
/// <item>The phase is worked out each read: low health first, then FightStart while nobody has landed a hit and it has
/// thrown fewer than <see cref="ScavCombatStyle.FeralOpeningSwingsMax"/> swings, else MidCombat.</item>
/// <item>Reading the player (every phase): a swing of the opponent that ends its release without touching it (a whiff
/// or a swing at someone else nearby) is punished, <see cref="ScavCombatStyle.FeralPunishChance"/>, with an opener
/// <see cref="ScavCombatStyle.FeralPunishMinSeconds"/>..Max later (it ends a breather and the defensive wait). The
/// opponent standing in its reach without swinging for <see cref="ScavCombatStyle.FeralPressSeconds"/> cuts its think
/// pause short: it swings instead of letting you walk up to it.</item>
/// <item>LowHealth: think pauses x <see cref="ScavCombatStyle.FeralLowHealthPauseScale"/>, 2nd / 3rd hit chances raised
/// to <see cref="ScavCombatStyle.FeralLowHealthSecondHitChance"/> / Third, no defensive wait after a hit, no dodge
/// backstep, no breather. The swings themselves keep the weapon class's windups, so every one is still blockable.</item>
/// </list>
/// The brain reads the phase for the movement (<c>EntityBrain.TickFeralAttackMovement</c>) and the break-off.
/// </summary>
public sealed partial class EntityCombat
{
	/// <summary>Out of any fight this long (seconds), the next fight starts fresh.</summary>
	const double FightForgetSeconds = 12.0;

	GameObject _fightFoe;
	double _fightLastEngagedAt = double.NegativeInfinity;
	int _fightHitsTaken;
	int _fightHitsLanded;
	int _fightSwings;
	FeralFightPhase _loggedFightPhase = (FeralFightPhase)byte.MaxValue;
	/// <summary>Host time of the last hit it took (the whiff read: a swing that started after it did not land).</summary>
	double _lastHitTakenAt = double.NegativeInfinity;
	/// <summary>The opponent has stood in its reach without swinging since this host time (0 = not now).</summary>
	double _pressCrowdedSince;
	/// <summary>The opponent's last swing already read for the whiff punish.</summary>
	ushort _punishReadSeq;
	bool _punishReadAny;

	/// <summary>Host: the fight phase it fights in now (a robot, or a feral with no opponent: MidCombat).</summary>
	public FeralFightPhase FightPhase
	{
		get
		{
			if ( !ChargesAttacks )
				return FeralFightPhase.MidCombat;

			var st = Style;
			if ( IsLowHealth( st ) )
				return FeralFightPhase.LowHealth;

			var openingSwings = Math.Max( 1, (int)MathF.Round( st.FeralOpeningSwingsMax ) );
			return _fightHitsTaken == 0 && _fightHitsLanded == 0 && _fightSwings < openingSwings
				? FeralFightPhase.FightStart
				: FeralFightPhase.MidCombat;
		}
	}

	bool IsLowHealth( ScavCombatStyle st )
	{
		_vitals ??= Components.Get<EntityVitals>();
		if ( _vitals is null || st.FeralLowHealthFraction <= 0f )
			return false;

		var max = _vitals.CurrentHealthMax > 1e-3f ? _vitals.CurrentHealthMax : _vitals.MaxHealth;
		return max > 1e-3f && _vitals.CurrentHealth > 0.001f && _vitals.CurrentHealth / max <= st.FeralLowHealthFraction;
	}

	/// <summary>Host, the brain: a player's hit landed on it.</summary>
	internal void HostNoteHitTaken()
	{
		_lastHitTakenAt = Time.NowDouble;
		if ( !ChargesAttacks )
			return;

		_fightHitsTaken++;
		LogFightPhaseChange( "hit taken" );
	}

	/// <summary>Host, its PlayerCombat (<see cref="PlayerCombat.ApplyMeleeStunToVictim"/>): one of its swings landed.</summary>
	internal void HostNoteHitLanded()
	{
		if ( !ChargesAttacks )
			return;

		_fightHitsLanded++;
		LogFightPhaseChange( "hit landed" );
	}

	/// <summary>Host: its own release just opened (<see cref="PresentOwnSwing"/>): one more swing in this fight.</summary>
	void CountFightSwing()
	{
		if ( !ChargesAttacks || _foe is null )
			return;

		_fightSwings++;
		LogFightPhaseChange( "swing thrown" );
	}

	/// <summary>Host, each engaged frame with an opponent: a new opponent or a long gap starts a fresh fight (its first
	/// charge goes out without a think pause).</summary>
	void TrackFight( double now )
	{
		if ( !ChargesAttacks )
			return;

		if ( _fightFoe != _attackTarget || now - _fightLastEngagedAt > FightForgetSeconds )
		{
			_fightFoe = _attackTarget;
			_fightHitsTaken = 0;
			_fightHitsLanded = 0;
			_fightSwings = 0;
			_pressCrowdedSince = 0;
			_punishReadAny = false;
			_loggedFightPhase = (FeralFightPhase)byte.MaxValue;
			if ( _foe is not null && !IsMovementLocked )
				_nextOffenseAt = Math.Min( _nextOffenseAt, now );
			LogFightPhaseChange( "new fight" );
		}

		_fightLastEngagedAt = now;
	}

	void LogFightPhaseChange( string why )
	{
		var phase = FightPhase;
		if ( phase == _loggedFightPhase )
			return;

		_loggedFightPhase = phase;
		Duel( $"fight phase {phase} ({why}; taken {_fightHitsTaken}, landed {_fightHitsLanded}, swings {_fightSwings})" );
	}

	/// <summary>Think pause / takeover pause scale of the phase (on top of <see cref="FeralPauseScale"/>).</summary>
	float FightPhasePauseScale() =>
		FightPhase == FeralFightPhase.LowHealth ? Math.Clamp( Style.FeralLowHealthPauseScale, 0.05f, 1f ) : 1f;

	/// <summary>The 2nd-hit chance in the phase (low health raises it, never lowers it).</summary>
	float SecondHitChanceNow()
	{
		var st = Style;
		return FightPhase == FeralFightPhase.LowHealth ? Math.Max( st.SecondHitChance, st.FeralLowHealthSecondHitChance ) : st.SecondHitChance;
	}

	/// <summary>The 3rd-hit chance in the phase (low health raises it, never lowers it).</summary>
	float ThirdHitChanceNow()
	{
		var st = Style;
		return FightPhase == FeralFightPhase.LowHealth ? Math.Max( st.ThirdHitChance, st.FeralLowHealthThirdHitChance ) : st.ThirdHitChance;
	}

	/// <summary>Host, a feral each engaged frame (not while stunned), before the offense: the whiff punish and the press.</summary>
	void TickFightPhase( double now, bool ownActive )
	{
		if ( !ChargesAttacks || _foe is null )
			return;

		var st = Style;
		TickWhiffPunish( now, ownActive, st );
		TickPress( now, ownActive, st );
	}

	/// <summary>The opponent's swing ended its release without landing on it: an opener soon after, into its recovery.</summary>
	void TickWhiffPunish( double now, bool ownActive, ScavCombatStyle st )
	{
		if ( !_foe.TryGetHostSwing( out var sw ) || sw.Phase != MeleeSwingPhase.Recovery )
			return;
		if ( _punishReadAny && sw.Sequence == _punishReadSeq )
			return;

		_punishReadAny = true;
		_punishReadSeq = sw.Sequence;
		// It landed on it (the hit came after this swing started), or it is too far away to make the swing pay.
		if ( _lastHitTakenAt >= sw.StartedAt || ownActive || !InChargeReach() )
			return;
		if ( st.FeralPunishChance <= 0f || !Roll( st.FeralPunishChance ) )
			return;

		var at = now + RandRange( Math.Max( 0f, st.FeralPunishMinSeconds ), Math.Max( st.FeralPunishMinSeconds, st.FeralPunishMaxSeconds ) );
		_nextOffenseAt = Math.Min( _nextOffenseAt, at );
		_defensiveUntil = 0;
		EndBreather( "opponent whiffed - punishes" );
		Duel( $"opponent's swing seq={sw.Sequence} missed it - punishes in {(at - now):0.00}s" );
	}

	/// <summary>The opponent stands in its reach without swinging: its think pause is cut short, it swings.</summary>
	void TickPress( double now, bool ownActive, ScavCombatStyle st )
	{
		var foeSwinging = _foe.TryGetHostSwing( out _ );
		if ( st.FeralPressSeconds <= 0f || ownActive || foeSwinging || IsTakingBreather || !InReach() )
		{
			_pressCrowdedSince = 0;
			return;
		}

		if ( _pressCrowdedSince <= 0 )
		{
			_pressCrowdedSince = now;
			return;
		}

		if ( now - _pressCrowdedSince < st.FeralPressSeconds || now >= _nextOffenseAt )
			return;

		_nextOffenseAt = now;
		_pressCrowdedSince = 0;
		Duel( $"opponent in its reach {st.FeralPressSeconds:0.00}s without swinging - presses" );
	}
}
