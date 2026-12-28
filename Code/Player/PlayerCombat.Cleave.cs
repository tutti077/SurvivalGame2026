using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Cleave (Mark 2026-12-28 playtest notes: "Can you make it so our attacks cleave through multiple enemies if its not
/// blocked? If anybody blocks it itll stop there but if nobody does i should be able to slash 5+ at a time."). A player's
/// melee swing damages every creature or player its blade sweeps through, in the order the blade reaches them, each at most
/// once per swing, up to <see cref="MeleeCleaveMaxTargets"/>. The first one that blocks or chambers it stops the swing there
/// (the blocked recovery, as a single blocked swing: nobody past it is touched). A tree, build piece or vehicle it strikes
/// also ends the sweep (the blade does not chop on through to a scav behind it). Entities (scavs, robots) keep one target a
/// swing. The sweep itself: <see cref="MeleeAttackSweep"/> (already-struck victims are left out of the next traces, so a
/// body standing right behind another is still found).
/// </summary>
public partial class PlayerCombat
{
	/// <summary>A player's swing cuts through every enemy it sweeps until one blocks (entities never cleave).</summary>
	[Property, Group( "Combat — Melee (attack action)" ), Title( "Cleave through enemies" ),
	 Description( "Player swings hit every enemy in the sweep (in sweep order) until one blocks; scavs and robots keep one target." )]
	public bool MeleeCleave { get; set; } = true;

	/// <summary>The most targets one cleaving swing damages (Mark 2026-12-28: "5+ at a time").</summary>
	[Property, Group( "Combat — Melee (attack action)" ), Title( "Cleave max targets" ), Range( 1, 12 )]
	public int MeleeCleaveMaxTargets { get; set; } = 6;

	/// <summary>This fighter's swings cleave: <see cref="MeleeCleave"/> on a pawn no <see cref="EntityCombat"/> drives.</summary>
	internal bool MeleeCleaveActive => MeleeCleave && OwnEntityCombat() is null;
}
