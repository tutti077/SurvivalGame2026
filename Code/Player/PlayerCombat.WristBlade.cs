using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Wrist Blade augment, the combat half (Mark 2026-12-02: "when activated the players weapons get unequipped, and
/// dagger/blades come out of the tops of their arms, like from their forearms. They can then attack with those blades, they
/// should be like a flurry of blows. Just boom boom boom hit after hit, the player has 3s to use them before they auto
/// retract. 10s cooldown as well. The attacks should be like stabby/jabs almost and not chops").
/// <list type="bullet">
/// <item>The blades are a hand, not a parallel attack system: the augment puts the <c>wrist_blade</c> equipment profile in
/// the main hand and empties the off hand for <see cref="AugmentDefinition.EffectSeconds"/>
/// (<c>PlayerEquipment.AugmentHand.cs</c>), so every jab is the normal phased host attack (windup → active → recovery,
/// damage only from the host sweep) on the <c>wristBlade</c> melee class (0.25 s a jab, melee_weapon_classes.json).</item>
/// <item>Every swing is the stab (<see cref="MeleeAttackTypes.Stab"/>) whatever side the cursor picks; holding the attack
/// button keeps chaining jabs; nothing turns heavy, no counter heavy, no guard while the blades are out.</item>
/// <item>The blades never wear and never borrow the hotbar weapon's wear or tier. The time running out, or a hotbar pick,
/// retracts them and the hands re-equip from the hotbar.</item>
/// <item><c>PlayerAnimation.WristBlade.cs</c> draws the blades on both forearms.</item>
/// </list>
/// </summary>
public partial class PlayerCombat
{
	/// <summary>The equipment profile the augment puts in the main hand (equipment_profiles.json).</summary>
	public const string WristBladeResourceId = "wrist_blade";

	const float WristBladeDefaultSeconds = 3f;

	/// <summary>The forearm blades are in the main hand, as this machine knows it (owner, host and every other peer).</summary>
	public bool IsWristBladeOut =>
		string.Equals( ResolveMeleeEquippedId(), WristBladeResourceId, StringComparison.OrdinalIgnoreCase );

	/// <summary>Owner, the augment fired: free hands (nothing swinging, diving or locked) - put the blades in them.</summary>
	public bool OwnerBeginWristBlade( AugmentDefinition def )
	{
		if ( def is null || !IsLocalCombatDriver() || IsHandsOffCombat || _ownerDownwardStrike || IsAttackLocked || _ownerSwingTracking )
			return false;

		if ( Components.Get<PlayerMovement>() is { IsAcrobaticShotActive: true }
		     || Components.Get<PlayerAnimation>() is { IsMeleeSwingAnimBusy: true }
		     || Components.Get<PlayerEquipment>() is not { } equipment )
			return false;

		CancelBowCharge();
		_bowAdsActive = false;
		ClearQueuedAttackPress();
		equipment.BeginAugmentHand( WristBladeResourceId, WristBladeSecondsFor( def ) );
		LogMeleePhasePulse( "Wrist blade", $"out for {WristBladeSecondsFor( def ):0.#}s" );
		return true;
	}

	/// <summary>
	/// Host, from <see cref="PlayerAugments"/> once its own cooldown clock let the activation through: the same hands on the
	/// host's copy of the pawn (its own pawn already did it on the owner path).
	/// </summary>
	internal void HostBeginWristBlade( AugmentDefinition def )
	{
		if ( def is null || !IsServerSideForMeleeAuthority() || IsHandsOffCombat )
			return;

		if ( Components.Get<PlayerEquipment>() is not { } equipment
		     || string.Equals( equipment.AugmentHandResourceId, WristBladeResourceId, StringComparison.OrdinalIgnoreCase ) )
			return;

		equipment.BeginAugmentHand( WristBladeResourceId, WristBladeSecondsFor( def ) );
		Log.Info( $"[WristBlade] {GameObject.Name}: blades out for {WristBladeSecondsFor( def ):0.#}s" );
	}

	static float WristBladeSecondsFor( AugmentDefinition def ) =>
		def.EffectSeconds > 0f ? def.EffectSeconds : WristBladeDefaultSeconds;

	/// <summary>
	/// Owner, every frame the attack button is held with the blades out: a jab is due - nothing running, or the chain window
	/// of the one running is open - and no click is stored yet. The flurry is the held button, not a click per jab.
	/// </summary>
	bool OwnerWristBladeAutoJab( bool primaryDown )
	{
		if ( !primaryDown || _hasQueuedAttackPress || !IsWristBladeOut )
			return false;

		var phase = OwnerSwingPhaseNow();
		if ( phase == MeleeSwingPhase.None )
			return !IsAttackLocked;

		return phase is MeleeSwingPhase.Windup or MeleeSwingPhase.Release or MeleeSwingPhase.Recovery
		       && Time.NowDouble >= OwnerReleaseEndAt - Math.Max( 0f, ChainInputWindowSeconds );
	}

	/// <summary>Owner: a vehicle seat or the pod takes the hands - the blades retract.</summary>
	void OwnerTickWristBlade()
	{
		if ( IsHandsOffCombat && Components.Get<PlayerEquipment>() is { HasAugmentHand: true } equipment
		     && string.Equals( equipment.AugmentHandResourceId, WristBladeResourceId, StringComparison.OrdinalIgnoreCase ) )
			equipment.EndAugmentHand();
	}
}
