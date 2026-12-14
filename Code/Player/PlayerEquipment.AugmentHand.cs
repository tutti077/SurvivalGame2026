using System;
using Sandbox;

namespace Survival;

/// <summary>
/// An augment that takes over the hands for a few seconds (the Wrist Blade, Mark 2026-12-02: "when activated the players
/// weapons get unequipped, and dagger/blades come out of the tops of their arms"). The main hand holds the augment's
/// equipment profile (<c>wrist_blade</c> in equipment_profiles.json) and the off hand is emptied, so every system that
/// reads the hand - combat validation, timings, hold pose, crosshair - runs on the blades with no path of its own. The
/// hotbar selection is left alone: when the time is up (or the player picks a hotbar slot) the hands re-equip from it.
/// Owner and host each apply it on their own clock (<see cref="PlayerAugments"/> activation); other peers see it through
/// <see cref="NetworkedMainHandResourceId"/>.
/// </summary>
public sealed partial class PlayerEquipment
{
	/// <summary>Host: a remote owner's end-of-window re-equip normally arrives first; past this the host restores the hands itself.</summary>
	const float AugmentHandHostSlackSeconds = 0.5f;

	string _augmentHandId;
	double _augmentHandUntil;

	/// <summary>An augment holds the hands (<see cref="AugmentHandResourceId"/> is in the main hand).</summary>
	public bool HasAugmentHand => !string.IsNullOrEmpty( _augmentHandId );

	public string AugmentHandResourceId => _augmentHandId ?? string.Empty;

	/// <summary>
	/// Owner and host: put <paramref name="resourceId"/> in the main hand and empty the off hand for
	/// <paramref name="seconds"/>. Any draw in progress is dropped.
	/// </summary>
	public void BeginAugmentHand( string resourceId, float seconds )
	{
		if ( string.IsNullOrWhiteSpace( resourceId ) || !EquipmentCatalog.TryGet( resourceId, out _ ) )
			return;

		var hostOnly = HasHostAuthority && !IsLocalManagingClient();
		_augmentHandId = resourceId;
		_augmentHandUntil = Time.NowDouble + Math.Max( 0.1f, seconds ) + (hostOnly ? AugmentHandHostSlackSeconds : 0f);
		_drawMain = _drawOff = InventorySlot.Empty;
		ApplySlotLocal( EquipmentSlot.OffHand, InventorySlot.Empty );
		ApplySlotLocal( EquipmentSlot.MainHand, CreateEquippedStack( resourceId ) );
	}

	/// <summary>Owner and host: the augment lets go of the hands - they re-equip from the hotbar selection.</summary>
	public void EndAugmentHand()
	{
		if ( !HasAugmentHand )
			return;

		_augmentHandId = null;
		if ( CanSyncFromHotbar() )
		{
			// The owner: the normal draw from the hotbar (a remote owner's re-equip also reaches the host this way).
			SyncEquipFromActiveHotbar();
			return;
		}

		if ( HasHostAuthority )
			HostRestoreHandsFromHotbar();
	}

	/// <summary>Every frame: the window ran out.</summary>
	void TickAugmentHand()
	{
		if ( HasAugmentHand && Time.NowDouble >= _augmentHandUntil )
			EndAugmentHand();
	}

	/// <summary>Host, a remote owner's pawn: both hands back to what its (owner-synced) hotbar selection holds.</summary>
	void HostRestoreHandsFromHotbar()
	{
		_hotbar ??= Components.Get<PlayerHotbar>();
		foreach ( var hand in new[] { EquipmentSlot.MainHand, EquipmentSlot.OffHand } )
		{
			var index = _hotbar is null ? -1 : hand == EquipmentSlot.OffHand ? _hotbar.OffHandSlotIndex : _hotbar.PrimarySlotIndex;
			if ( index >= 0 && TryResolveHotbarEquipResourceId( index, out var id ) && TryFindHotbarStackForHand( hand, id, out var stack ) )
				ApplySlotLocal( hand, CreateEquippedStack( stack.ResourceId, stack.Wear, stack.CrafterName, stack.Tier ) );
			else
				ApplySlotLocal( hand, InventorySlot.Empty );
		}
	}
}
