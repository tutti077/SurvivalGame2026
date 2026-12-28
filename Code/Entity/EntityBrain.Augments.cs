using System;
using Sandbox;

namespace Survival;

/// <summary>
/// What the players' augments can do to an enemy's mind (Mark's AugmentsList sheet, 2026-12-28), host side:
/// <list type="bullet">
/// <item><b>Blind</b> (Flash Burst, "Temporarily blind opponents for 3-5s"): no player is a valid target until it ends, so
/// the brain drops its hunt the same way it does when a target dies or leaves.</item>
/// <item><b>Concealed players</b> (Cloak, Smoke Vent): <see cref="PlayerAugments.IsConcealedFromEnemies"/> makes a player
/// an invalid target while it holds.</item>
/// <item><b>Hacked</b> (Hackd, "Temporarily make robot or augmented ferals fight for you"): the brain joins the
/// <see cref="HackedTeam"/> brawl team, so it ignores players and hunts the nearest other enemy through its normal chase and
/// attack states (<c>EntityBrain.Brawl.cs</c>), then goes back to team 0.</item>
/// <item><b>Nulled specials</b> (Null Gaze, "Disable enemy augments for 10s"): no special move (howler call, rager charge)
/// starts, and one in progress is cut.</item>
/// </list>
/// </summary>
public sealed partial class EntityBrain
{
	/// <summary>The brawl team a hacked brain fights on: every other enemy is its foe, players are not.</summary>
	public const int HackedTeam = -77;

	double _blindUntil;
	double _hackedUntil;
	double _specialsNulledUntil;

	public bool IsBlind => Time.NowDouble < _blindUntil;
	public bool IsHacked => BrawlTeam == HackedTeam;
	public bool SpecialsNulled => Time.NowDouble < _specialsNulledUntil;

	/// <summary>Host: the player whose Hackd turned this brain (null when not hacked).</summary>
	public GameObject HackedBy { get; private set; }

	/// <summary>Host: blind for <paramref name="seconds"/> - the swing in flight is cut and every player stops being a target.</summary>
	public void HostBlind( float seconds )
	{
		if ( !CanRunHostLogic() || seconds <= 0f )
			return;

		_blindUntil = Math.Max( _blindUntil, Time.NowDouble + seconds );
		EntityCombat ??= Components.Get<EntityCombat>();
		EntityCombat?.ResetCycle();
		EntityCombat?.SetEngaged( false );
	}

	/// <summary>
	/// Host: fight for <paramref name="by"/> for <paramref name="seconds"/>. Refused for a brain already in a scav brawl
	/// (it keeps that fight). True when it is hacked now.
	/// </summary>
	public bool HostHack( GameObject by, float seconds )
	{
		if ( !CanRunHostLogic() || seconds <= 0f )
			return false;
		if ( BrawlTeam != 0 && BrawlTeam != HackedTeam )
			return false;

		BrawlTeam = HackedTeam;
		HackedBy = by;
		_hackedUntil = Math.Max( _hackedUntil, Time.NowDouble + seconds );
		_target = null;
		EntityCombat ??= Components.Get<EntityCombat>();
		EntityCombat?.ResetCycle();
		return true;
	}

	/// <summary>Host: no special move for <paramref name="seconds"/>; one running now stops.</summary>
	public void HostNullSpecials( float seconds )
	{
		if ( !CanRunHostLogic() || seconds <= 0f )
			return;

		_specialsNulledUntil = Math.Max( _specialsNulledUntil, Time.NowDouble + seconds );
		if ( SpecialMove != SpecialNone )
			CancelSpecial();
	}

	/// <summary>Host, every think: a hack that ran out hands the brain back to its own side.</summary>
	void TickAugmentEffectsHost()
	{
		if ( !IsHacked || Time.NowDouble < _hackedUntil )
			return;

		BrawlTeam = 0;
		HackedBy = null;
		_target = null;
		EntityCombat?.ResetCycle();
		Agent?.Stop();
	}

	/// <summary>A hacked brain's foes: every living enemy that is not hacked too.</summary>
	bool IsHackedFoe( GameObject go )
	{
		if ( go is null || !go.IsValid() || go == GameObject )
			return false;

		return go.Components.Get<EntityBrain>() is { } brain
		       && brain.BrawlTeam != HackedTeam
		       && go.Components.Get<EntityVitals>() is { IsDead: false };
	}

	/// <summary>The player-target gate's augment checks (<see cref="IsValidPlayerTarget"/>): blind, or the player is hidden.</summary>
	bool IsPlayerHiddenByAugments( GameObject player ) => IsBlind || PlayerAugments.IsConcealedFromEnemies( player );
}
