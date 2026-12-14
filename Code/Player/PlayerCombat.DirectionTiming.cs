using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Directional timings (Mark 2026-12-03: "different directional attacks with each weapon to have different timings ... For
/// the weapons with a left slash the left slash is faster than the right attack, and the overhead is the slowest ... The
/// spear is the only weapon we have right now where the left attack should be slower than the right").
/// <list type="bullet">
/// <item><b>Side scale</b> — each class row carries <c>windupScaleLeft / Right / Overhead</c>
/// (<c>data/melee_weapon_classes.json</c>; the up side is the overhead, or the stab of a weapon whose up side stabs). A
/// swing's light, chained and heavy windup are the class value x its side's scale; the release, recovery, damage and
/// stamina are the class values. A riposte and the counter after a parry keep their own windup. A heavy morphed to another
/// side keeps the scale it started with.</item>
/// <item><b>Where</b> — the host scales the swing once, where it starts (the swing runtime's <c>DirectionScale</c>, next to
/// the stagger's tempo scale); the owner predicts the same windup (<see cref="OwnerWindupFor"/>) and keeps the scale for
/// the heavy turn; scavs read the same row for their timing guesses (EntityCombat).</item>
/// <item><b>Light stun protection</b> — same day ("so players dont feel stun locked when always facing the small ones"):
/// a class row's <c>lightStunProtectionSeconds</c> (dagger, fist, wrist blade: 1 s) makes that weapon's light hits skip
/// the stun, and with it the swing interrupt, on a victim a light stunned less than that long ago
/// (<see cref="HostTryStun"/>). The damage and the stagger still land.</item>
/// </list>
/// </summary>
public partial class PlayerCombat
{
	/// <summary>Windup scale of a swing of <paramref name="attackType"/> with the weapon in hand (1 = the class windup).</summary>
	public float DirectionWindupScale( byte attackType ) => GetMeleeWeaponTimings().WindupScaleFor( attackType );

	/// <summary>Owner: the side scale its predicted swing started with (the heavy turn and the morph floor follow it).</summary>
	float _ownerSwingDirectionScale = 1f;

	/// <summary>Host: the side scale the swing in flight started with (1 when none).</summary>
	internal float SwingDirectionScale => _serverMeleeAttack?.DirectionScale ?? 1f;
}
