using System;

namespace Survival;

/// <summary>
/// Per feral type pace (Mark 2026-12-28 playtest notes: "I just played some last oasis, the rupus really didnt hit me all
/// that often, like they attacked far less frequently than the recovery and timers would allow, i think our scavs should be
/// very similar. We can make the other types harder as we go"; "Can you make the boneback attack a little more
/// frequently"). The type's row of <c>"types"</c> in <c>scav_combat_styles.json</c> (<see cref="FeralTypeTuning"/>) scales
/// the difficulty level's pauses, breathers, press and punish for that type, read through <see cref="Style"/>, so every
/// system that reads the level (the brain's breather walk included) sees the same numbers. On top of that a type may hold
/// off a ready opener (<see cref="TryHoldOffOpener"/>). Bosses and animals read no row.
/// </summary>
public sealed partial class EntityCombat
{
	string _styleTypeKey;
	EnemyType? _styleTypeKeyOf;

	/// <summary>Its row in <c>"types"</c> (<see cref="ScavCombatStyleCatalog.TypeKeyFor"/>), re-read when its synced type changes.</summary>
	string StyleTypeKey
	{
		get
		{
			_vitals ??= Components.Get<EntityVitals>();
			if ( _vitals is null )
				return null;

			if ( _styleTypeKeyOf != _vitals.EnemyType )
			{
				_styleTypeKeyOf = _vitals.EnemyType;
				_styleTypeKey = ScavCombatStyleCatalog.TypeKeyFor( GameObject );
			}

			return _styleTypeKey;
		}
	}

	/// <summary>The ready opener a hold-off was last rolled for (its <see cref="_nextOffenseAt"/>), so each opener rolls once.</summary>
	double _holdOffRolledFor = double.NaN;
	/// <summary>The opener now waiting was already held off once: it goes out when the wait ends.</summary>
	bool _heldOff;

	/// <summary>
	/// Host, a plain opener is about to go out (in reach, facing, the token in hand): with the style's
	/// <see cref="ScavCombatStyle.HoldOffChance"/> it waits <see cref="ScavCombatStyle.HoldOffMinSeconds"/>..Max more
	/// instead - the Rupu "could swing, doesn't". Never in LowHealth (it swings as fast as it can there), at most once per
	/// opener. True when it held off.
	/// </summary>
	bool TryHoldOffOpener( double now )
	{
		var st = Style;
		if ( st.HoldOffChance <= 0f || st.HoldOffMaxSeconds <= 0f || (ChargesAttacks && FightPhase == FeralFightPhase.LowHealth) )
			return false;

		if ( _heldOff )
		{
			_heldOff = false;
			return false;
		}

		if ( _holdOffRolledFor == _nextOffenseAt )
			return false;

		_holdOffRolledFor = _nextOffenseAt;
		if ( !Roll( st.HoldOffChance ) )
			return false;

		var wait = RandRange( st.HoldOffMinSeconds, st.HoldOffMaxSeconds );
		_nextOffenseAt = now + wait;
		_heldOff = true;
		Duel( $"holds off its opener {wait:0.00}s" );
		return true;
	}
}
