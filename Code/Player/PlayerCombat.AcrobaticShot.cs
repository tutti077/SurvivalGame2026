using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Acrobatic Shot augment, the bow half (the leap is <c>PlayerMovement.AcrobaticShot.cs</c>, the clips
/// <c>PlayerAnimation.AcrobaticShot.cs</c>). The shot is an ordinary bow loose at full draw along the aim, sent through
/// the normal fire path (<see cref="OwnerRequestFireBow"/> → host <c>ServerTryFireBow</c>): the host spends the one
/// arrow, wears the bow and spawns the arrow exactly as for a hand-drawn shot — no parallel ammo spend.
/// </summary>
public partial class PlayerCombat
{
	/// <summary>Owner: a bow is out, it is not broken, there is an arrow for it, and the hands are free to loose.</summary>
	public bool OwnerCanBeginAcrobaticShot()
	{
		if ( !IsLocalCombatDriver() || IsHandsOffCombat || IsCombatActionLocked )
			return false;

		var weaponId = ResolveEquippedMainHandId();
		if ( !EquipmentCatalog.HasAction( weaponId, EquippedItemActions.PrimaryRanged ) || IsActiveMainHandBroken() )
			return false;

		return OwnerHasAmmoForEquippedBow();
	}

	/// <summary>Owner, at the top of the leap: drop any hand draw and loose one full-draw arrow along the aim.</summary>
	public bool OwnerFireAcrobaticShot()
	{
		CancelBowCharge();
		if ( !OwnerCanBeginAcrobaticShot() )
			return false;

		// Full draw: the shot is the augment's payoff (T-034 default), so no charge or spread is rolled down.
		OwnerRequestFireBow( Math.Max( 0.05f, BowFullDrawSeconds ) );
		BowShotCounter++;
		return true;
	}
}
