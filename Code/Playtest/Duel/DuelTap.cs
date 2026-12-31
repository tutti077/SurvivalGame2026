#nullable disable
using Sandbox;

namespace Survival;

/// <summary>
/// Host combat events for the duel recorder (<see cref="DuelRecorder"/>). <see cref="PlaytestLog"/>'s hooks already run once
/// per real event (a hit, a block, a blow past a guard), so they forward here first; nothing is done unless a duel is running
/// (<see cref="Active"/> is null otherwise). Only the duel's own pawns are recorded.
/// </summary>
static class DuelTap
{
	/// <summary>The recorder of the duel that is running, or null.</summary>
	internal static DuelRecorder Active { get; set; }

	/// <summary>A player pawn lost health (<see cref="VitalsAuthority.TryApplyDeltas"/>).</summary>
	internal static void PlayerDamaged( PlayerVitals vitals, Component source, float removed )
	{
		if ( Active is { } r && vitals is not null && vitals.GameObject.IsValid() )
			r.OnDamaged( vitals.GameObject.Root, source, removed );
	}

	/// <summary>A creature (a feral opponent) lost health (<see cref="EntityVitals.ApplyDamage"/>).</summary>
	internal static void EntityDamaged( EntityVitals victim, Component attacker, float dealt )
	{
		if ( Active is { } r && victim is not null && victim.GameObject.IsValid() )
			r.OnDamaged( victim.GameObject.Root, attacker, dealt );
	}

	/// <summary>A guard (or a chamber) stopped a swing (<see cref="PlayerCombat"/> block outcome).</summary>
	internal static void Blocked( PlayerCombat defender, Component attacker, in MeleeBlockOutcome outcome )
	{
		if ( Active is { } r && defender is not null && defender.GameObject.IsValid() )
			r.OnBlocked( defender.GameObject.Root, attacker, outcome.WasChambered, outcome.OutcomeId );
	}

	/// <summary>A blow got past a guard its owner was working (<see cref="MeleeBlockResolution.TryResolve"/>, while the
	/// playtest log runs - the duel turns it on).</summary>
	internal static void GuardMiss( PlayerCombat defender, Component attacker, MeleeBlockRejectReason reason )
	{
		if ( Active is { } r && defender is not null && defender.GameObject.IsValid() )
			r.OnGuardMiss( defender.GameObject.Root, attacker, reason.ToString() );
	}
}
