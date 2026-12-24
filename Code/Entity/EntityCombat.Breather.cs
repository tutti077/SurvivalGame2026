using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Feral breathers (Mark 2026-12-22: "The combat is too fast paced, the scav is like ALWAYS trying to attack, there should
/// be some breaks in there where they back up a little bit, stop attacking, that kinda thing. I want them to act like last
/// oasis rupus"). Host only, ferals (<see cref="ChargesAttacks"/>) fighting an opponent with a <see cref="PlayerCombat"/>;
/// numbers per difficulty level in <c>scav_combat_styles.json</c> (<see cref="ScavCombatStyle.BreatherAfterSwingsMin"/>
/// and the rest).
/// <list type="bullet">
/// <item>Only in <see cref="FeralFightPhase.MidCombat"/> (Mark 2026-12-24): no breathers in the fight's opening or at low
/// health (<c>EntityCombat.FightPhase.cs</c>).</item>
/// <item>Every swing it throws (each release: landed, blocked or missed) counts. Once the count reaches a whole number
/// rolled between <see cref="ScavCombatStyle.BreatherAfterSwingsMin"/> and <see cref="ScavCombatStyle.BreatherAfterSwingsMax"/>,
/// the attack sequence's end (<see cref="TickSequenceEnd"/>, a chain or a feint follow-up is never cut) starts a breather
/// of <see cref="ScavCombatStyle.BreatherSecondsMin"/>..<see cref="ScavCombatStyle.BreatherSecondsMax"/>.</item>
/// <item>During it: no openers (<see cref="TickOffense"/>, <see cref="IsReadyToSwing"/> is false, so it takes no attack
/// token and a packmate can go in); the brain walks it backwards and then sidesteps it slowly, facing in
/// (<c>EntityBrain.TickFeralBreather</c>). Its defense is untouched: it still reads, guards, dodges and takes hits; with
/// <see cref="ScavCombatStyle.BreatherGuardChance"/> it also holds its guard up throughout (the normal guard output, on
/// the side it last guarded).</item>
/// <item>It ends when its time runs out, when the opponent stands in its reach for
/// <see cref="ScavCombatStyle.BreatherCrowdedSeconds"/>, when the opponent whiffs a swing near it (the punish), when it blocks a light (the block hands it the initiative, as it
/// ends the defensive wait) and on any state change of the brain (<see cref="ResetCycle"/>: a break-off, a chase, ...).
/// A hit it takes does not end it; the defensive wait after the hit runs alongside and may hold its openers longer.</item>
/// </list>
/// </summary>
public sealed partial class EntityCombat
{
	/// <summary>Releases thrown since the last breather.</summary>
	int _breatherSwings;
	/// <summary>Releases wanted before the next breather (0 = not rolled yet).</summary>
	int _breatherSwingsWanted;
	double _breatherUntil;
	double _breatherStartedAt;
	/// <summary>This breather holds the guard up (<see cref="ScavCombatStyle.BreatherGuardChance"/>).</summary>
	bool _breatherGuard;
	byte _breatherGuardDir = SwingDirs.Up;
	/// <summary>The opponent has stood in its reach since this host time (0 = not now).</summary>
	double _breatherCrowdedSince;

	/// <summary>Host: a feral taking a breather - it starts no attacks; the brain backs it off and sidesteps it.</summary>
	public bool IsTakingBreather => Time.NowDouble < _breatherUntil;

	/// <summary>Set by the brain's breather moves (EntityBrain.Breather.cs): this breather stays put in reach instead of hopping
	/// out, so standing in reach is the plan and must not count as being crowded.</summary>
	public bool BreatherStaysPut { get; set; }

	/// <summary>Host: when the current (or last) breather started; the brain sets its moves up once per breather.</summary>
	public double BreatherStartedAt => _breatherStartedAt;

	/// <summary>Host: seconds the current breather has left (0 when none).</summary>
	public float BreatherSecondsLeft => (float)Math.Max( 0.0, _breatherUntil - Time.NowDouble );

	/// <summary>Host: the breather's total length (seconds), from its start to its planned end.</summary>
	public float BreatherSeconds => (float)Math.Max( 0.0, _breatherUntil - _breatherStartedAt );

	/// <summary>Readout for debug lines ("breather 1.8s left", empty when none).</summary>
	public string BreatherReadout => IsTakingBreather ? $"breather {BreatherSecondsLeft:0.0}s left{(_breatherGuard ? " (guard)" : "")}" : "";

	bool BreathersOn( ScavCombatStyle st ) => st.BreatherAfterSwingsMin >= 1f && st.BreatherSecondsMax > 0f;

	/// <summary>Host: its own release just opened (<see cref="PresentOwnSwing"/>): one more swing thrown.</summary>
	void CountBreatherSwing()
	{
		if ( !ChargesAttacks || _foe is null || IsTakingBreather )
			return;

		_breatherSwings++;
	}

	void RollBreatherSwings( ScavCombatStyle st )
	{
		var lo = Math.Max( 1, (int)MathF.Round( st.BreatherAfterSwingsMin ) );
		var hi = Math.Max( lo, (int)MathF.Round( st.BreatherAfterSwingsMax ) );
		_breatherSwingsWanted = _rng.Next( lo, hi + 1 );
	}

	/// <summary>Host, a feral's attack sequence just ended: start a breather when it has thrown enough swings. True when it did.</summary>
	bool TryBeginBreather( double now )
	{
		if ( !ChargesAttacks || _foe is null )
			return false;

		// Only the main loop takes breathers (Mark 2026-12-24): the opening comes straight at you and a feral at low health
		// swings as fast as it can (EntityCombat.FightPhase.cs).
		if ( FightPhase != FeralFightPhase.MidCombat )
		{
			_breatherSwings = 0;
			return false;
		}

		var st = Style;
		if ( !BreathersOn( st ) )
		{
			_breatherSwings = 0;
			return false;
		}

		if ( _breatherSwingsWanted <= 0 )
			RollBreatherSwings( st );
		if ( _breatherSwings < _breatherSwingsWanted )
			return false;

		var seconds = RandRange( Math.Max( 0f, st.BreatherSecondsMin ), Math.Max( st.BreatherSecondsMin, st.BreatherSecondsMax ) );
		if ( seconds <= 0f )
			return false;

		var thrown = _breatherSwings;
		_breatherSwings = 0;
		RollBreatherSwings( st );
		_breatherStartedAt = now;
		_breatherUntil = now + seconds;
		_breatherCrowdedSince = 0;
		BreatherStaysPut = false;
		_breatherGuard = Roll( st.BreatherGuardChance );
		if ( _breatherGuard )
			_breatherGuardDir = _guardSentDir != byte.MaxValue ? _guardSentDir : (byte)_rng.Next( 0, 3 );
		Duel( $"breather {seconds:0.0}s after {thrown} swings{(_breatherGuard ? $", guard {SwingDirs.Letter( _breatherGuardDir )}" : "")} (next after {_breatherSwingsWanted})" );
		return true;
	}

	/// <summary>Host: end the breather now (<paramref name="why"/> for the duel log); its held guard drops unless a guard
	/// read of an incoming swing still wants it.</summary>
	void EndBreather( string why )
	{
		if ( _breatherUntil <= 0 )
			return;

		_breatherUntil = 0;
		_breatherCrowdedSince = 0;
		if ( _breatherGuard && _response != ThreatResponse.Block )
		{
			_wantGuard = false;
			_guardDropAt = double.MaxValue;
		}
		_breatherGuard = false;
		Duel( $"breather over ({why})" );
	}

	/// <summary>Host, each engaged frame after the defense read (not while stunned): the crowded check, the planned end
	/// and the held guard (kept up over the defense's guard drop).</summary>
	void TickBreather( double now )
	{
		if ( _breatherUntil <= 0 )
			return;

		if ( now >= _breatherUntil )
		{
			EndBreather( "time" );
			return;
		}

		var crowded = Style.BreatherCrowdedSeconds;
		if ( crowded > 0f && !BreatherStaysPut && _attackTarget is { IsValid: true } && InReach() )
		{
			if ( _breatherCrowdedSince <= 0 )
				_breatherCrowdedSince = now;
			else if ( now - _breatherCrowdedSince >= crowded )
			{
				EndBreather( $"crowded {now - _breatherCrowdedSince:0.0}s" );
				// Straight back in: the think pause from the last sequence is long over or nearly so.
				_nextOffenseAt = Math.Min( _nextOffenseAt, now + RandRange( 0.06f, 0.25f ) );
				return;
			}
		}
		else
			_breatherCrowdedSince = 0;

		if ( !_breatherGuard || _guardPulse )
			return;

		// The held guard: the defense may have moved it to the side of an incoming blade (it keeps that side), and its
		// linger would drop it after that swing - the breather keeps it up until it ends.
		if ( _wantGuard )
			_breatherGuardDir = _wantGuardDir;
		else
			_wantGuardDir = _breatherGuardDir;
		_wantGuard = true;
		_guardDropAt = double.MaxValue;
	}

	/// <summary>Out of the fight (<see cref="ResetCycle"/>): the breather ends with it (the swing count carries on).</summary>
	void ResetBreather()
	{
		_breatherUntil = 0;
		_breatherCrowdedSince = 0;
		_breatherGuard = false;
	}
}
