#nullable disable
using System;
using System.Linq;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The inventory moves a player makes with the mouse, done the way the inventory screen does them: pick a stack up off one
/// grid, put it into the first slot another grid offers (<see cref="IInventoryGridHost.TryFindQuickMoveTarget"/>), and put
/// back whatever did not fit — the same steps as <c>PlayerInventoryInteraction.TryCrossGridQuickMove</c> (shift-click).
/// Plus picking a hotbar slot (the number keys' path) and the item lists the planner chooses from.
/// </summary>
static class BotHands
{
	/// <summary>Melee weapons the bot prefers, best first; anything else with a melee action comes after these.</summary>
	static readonly string[] WeaponPreference =
	{
		"sword_scrap", "sword_bone", "spear_flint", "greatclub_wood", "axe_scrap", "club_wood", "axe_stone", "dagger_wood",
		"fist_scrap", "handwraps_leather",
	};

	static readonly string[] AxePreference = { "axe_reforged", "axe_scrap", "axe_stone" };

	static readonly string[] PickaxePreference = { "pickaxe_titanium", "pickaxe_steel", "pickaxe_iron", "pickaxe_reforged", "pickaxe_scrap" };

	public static string BestOwned( BotBody body, IReadOnlyList<string> ids )
	{
		foreach ( var id in ids )
		{
			if ( CountUsable( body, id ) > 0 )
				return id;
		}

		return null;
	}

	/// <summary>
	/// How many of <paramref name="resourceId"/> it carries that still work: a tool worn to its limit does not count (fourth
	/// run, 2026-12-31: the test character kept a worn-out club and stone axe from the run before, the game will not put a
	/// broken tool in the hand, and the bot fought and chopped bare-handed, 12 deaths and no wood in 32 minutes).
	/// </summary>
	public static int CountUsable( BotBody body, string resourceId )
	{
		if ( string.IsNullOrWhiteSpace( resourceId ) )
			return 0;
		if ( !ToolDurability.HasDurability( resourceId ) )
			return body.Count( resourceId );

		var n = 0;
		if ( body.Hotbar is not null )
		{
			for ( var i = 0; i < PlayerHotbar.SlotCount; i++ )
			{
				var slot = body.Hotbar.GetSlot( i );
				if ( !slot.IsEmpty && string.Equals( slot.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase ) && !ToolDurability.IsBroken( slot ) )
					n += Math.Max( 1, slot.Count );
			}
		}

		if ( body.Inventory is not null )
		{
			var slots = body.Inventory.Slots;
			for ( var i = 0; i < slots.Length; i++ )
			{
				if ( !slots[i].IsEmpty && string.Equals( slots[i].ResourceId, resourceId, StringComparison.OrdinalIgnoreCase ) && !ToolDurability.IsBroken( slots[i] ) )
					n += Math.Max( 1, slots[i].Count );
			}
		}

		return n;
	}

	public static string BestAxe( BotBody body ) => BestOwned( body, AxePreference );

	public static string BestPickaxe( BotBody body ) => BestOwned( body, PickaxePreference );

	public static string BestWeapon( BotBody body )
	{
		var preferred = BestOwned( body, WeaponPreference );
		if ( preferred is not null )
			return preferred;

		foreach ( var slot in AllCarried( body ) )
		{
			if ( EquipmentCatalog.TryGet( slot, out var profile ) && HasAction( profile, "PrimaryMelee" ) )
				return slot;
		}

		return null;
	}

	public static bool HasAction( EquipmentProfileData profile, string action )
	{
		if ( profile?.Actions is null )
			return false;

		foreach ( var a in profile.Actions )
		{
			if ( string.Equals( a, action, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	/// <summary>Every item id in the bag and on the hotbar (hotbar first).</summary>
	public static List<string> AllCarried( BotBody body )
	{
		var ids = new List<string>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		if ( body.Hotbar is not null )
		{
			for ( var i = 0; i < PlayerHotbar.SlotCount; i++ )
			{
				var slot = body.Hotbar.GetSlot( i );
				if ( !slot.IsEmpty && seen.Add( slot.ResourceId ) )
					ids.Add( slot.ResourceId );
			}
		}

		if ( body.Inventory is not null )
		{
			var slots = body.Inventory.Slots;
			for ( var i = 0; i < slots.Length; i++ )
			{
				if ( !slots[i].IsEmpty && seen.Add( slots[i].ResourceId ) )
					ids.Add( slots[i].ResourceId );
			}
		}

		return ids;
	}

	/// <summary>The id in hand right now (the hotbar's primary selection), or null.</summary>
	public static string InHand( BotBody body )
	{
		if ( body.Hotbar is null )
			return null;

		var index = body.Hotbar.PrimarySlotIndex;
		if ( index < 0 || index >= PlayerHotbar.SlotCount )
			return null;

		var slot = body.Hotbar.GetSlot( index );
		return slot.IsEmpty ? null : slot.ResourceId;
	}

	/// <summary>
	/// Put <paramref name="resourceId"/> in the main hand: select its hotbar slot (the number key path), moving it from the
	/// bag to the hotbar first when it is only in the bag. True once it is the primary selection.
	/// </summary>
	public static bool Equip( BotBody body, string resourceId )
	{
		if ( body.Hotbar is null || body.Equipment is null || string.IsNullOrWhiteSpace( resourceId ) )
			return false;

		// Already selected, and not worn out (the game leaves a broken tool's slot selected with an empty hand).
		if ( string.Equals( InHand( body ), resourceId, StringComparison.OrdinalIgnoreCase )
		     && body.Hotbar.PrimarySlotIndex is var primary and >= 0 && primary < PlayerHotbar.SlotCount
		     && !ToolDurability.IsBroken( body.Hotbar.GetSlot( primary ) ) )
			return true;

		var index = FindHotbarSlot( body, resourceId );
		if ( index < 0 )
		{
			var hotbar = new PlayerHotbarGridHost( body.Hotbar );
			// A full hotbar takes nothing from the bag (fifth run: 13 of 27 eats "could not hold it"): put a stack of raw
			// resources back in the bag first, the way a player drags one off the bar.
			if ( !MoveFromBag( body, resourceId, hotbar ) && !(MakeHotbarRoom( body, hotbar, resourceId ) && MoveFromBag( body, resourceId, hotbar )) )
				return false;

			index = FindHotbarSlot( body, resourceId );
			if ( index < 0 )
				return false;
		}

		// The number key path: leave build mode first, select (never toggle), equip from the hotbar.
		body.Equipment.GetActiveTool<ToolBuildHammer>()?.ClearSelectedPiece();
		body.Hotbar.SetActiveSlot( index );
		body.Equipment.SyncEquipFromActiveHotbar();

		return true;
	}

	/// <summary>Move one hotbar stack of raw materials (resource_, seed_, bait_) into the bag; false when none can go.</summary>
	static bool MakeHotbarRoom( BotBody body, PlayerHotbarGridHost hotbar, string keep )
	{
		if ( body.Inventory is null )
			return false;

		// Raw materials first, then other food, meat and crafted parts: never a tool, weapon or the item wanted.
		var bag = new PlayerInventoryGridHost( "player", body.Inventory );
		string[][] passes = { new[] { "resource_", "seed_", "bait_" }, new[] { "food_", "rawmeat_", "cookedmeat_", "crafted_" } };
		foreach ( var prefixes in passes )
		{
			for ( var i = PlayerHotbar.SlotCount - 1; i >= 0; i-- )
			{
				var slot = body.Hotbar.GetSlot( i );
				if ( slot.IsEmpty || i == body.Hotbar.PrimarySlotIndex || string.Equals( slot.ResourceId, keep, StringComparison.OrdinalIgnoreCase ) )
					continue;

				var id = slot.ResourceId ?? "";
				if ( !prefixes.Any( p => id.StartsWith( p, StringComparison.OrdinalIgnoreCase ) ) )
					continue;

				if ( QuickMove( body, hotbar, i, bag ) && body.Hotbar.GetSlot( i ).IsEmpty )
					return true;
			}
		}

		return false;
	}

	/// <summary>Where an item is and what fills the bar, for a "could not hold it" problem line.</summary>
	public static string HoldDiagnosis( BotBody body, string resourceId )
	{
		if ( body.Hotbar is null || body.Inventory is null )
			return "no hotbar or bag";

		var bar = new List<string>();
		for ( var i = 0; i < PlayerHotbar.SlotCount; i++ )
		{
			var slot = body.Hotbar.GetSlot( i );
			bar.Add( slot.IsEmpty ? "-" : $"{slot.ResourceId}x{slot.Count}" );
		}

		var inBag = 0;
		var bagFree = 0;
		foreach ( var x in body.Inventory.Slots )
		{
			if ( x.IsEmpty )
				bagFree++;
			else if ( string.Equals( x.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase ) )
				inBag += x.Count;
		}
		return $"bag has {inBag}, bag free slots {bagFree}, bar [{string.Join( ", ", bar )}], selected {body.Hotbar.PrimarySlotIndex}";
	}

	public static int FindHotbarSlot( BotBody body, string resourceId )
	{
		for ( var i = 0; i < PlayerHotbar.SlotCount; i++ )
		{
			var slot = body.Hotbar.GetSlot( i );
			if ( !slot.IsEmpty && string.Equals( slot.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase ) && !ToolDurability.IsBroken( slot ) )
				return i;
		}

		return -1;
	}

	/// <summary>Wear / fit an item from the bag or hotbar onto the paperdoll (armor, grapple hook, wingsuit): a shift-click.</summary>
	public static bool Wear( BotBody body, string resourceId )
	{
		if ( body.Equipment is null || body.Inventory is null )
			return false;

		var paperdoll = new PlayerEquipmentPaperdollGridHost( body.Equipment, body.Inventory );
		if ( MoveFromBag( body, resourceId, paperdoll ) )
			return true;

		var hotbarIndex = body.Hotbar is null ? -1 : FindHotbarSlot( body, resourceId );
		return hotbarIndex >= 0 && QuickMove( body, new PlayerHotbarGridHost( body.Hotbar ), hotbarIndex, paperdoll );
	}

	public static bool IsWorn( BotBody body, EquipmentSlot slot, string resourceId )
	{
		if ( body.Equipment is null )
			return false;

		var worn = body.Equipment.GetSlot( slot );
		return !worn.IsEmpty && string.Equals( worn.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase );
	}

	static bool MoveFromBag( BotBody body, string resourceId, IInventoryGridHost to )
	{
		if ( body.Inventory is null )
			return false;

		var bag = new PlayerInventoryGridHost( "player", body.Inventory );
		var slots = body.Inventory.Slots;
		for ( var i = 0; i < slots.Length; i++ )
		{
			if ( slots[i].IsEmpty || !string.Equals( slots[i].ResourceId, resourceId, StringComparison.OrdinalIgnoreCase ) || ToolDurability.IsBroken( slots[i] ) )
				continue;

			return QuickMove( body, bag, i, to );
		}

		return false;
	}

	/// <summary>Take everything out of a container (a loot chest, a camp basket, a corpse bag) into the bag / hotbar.</summary>
	public static int LootAll( BotBody body, ContainerInventory container )
	{
		if ( container is null || !container.IsValid() || body.Inventory is null )
			return 0;

		var from = new ContainerInventoryGridHost { Container = container };
		var to = new PlayerInventoryGridHost( "player", body.Inventory );
		var moved = 0;
		for ( var i = 0; i < container.SlotCount; i++ )
		{
			var slot = container.GetSlot( i );
			if ( slot.IsEmpty )
				continue;

			if ( QuickMove( body, from, i, to ) )
				moved += slot.Count;
		}

		return moved;
	}

	/// <summary>Shift-click <paramref name="fromIndex"/> of <paramref name="from"/> into <paramref name="to"/>; leftovers go back.</summary>
	public static bool QuickMove( BotBody body, IInventoryGridHost from, int fromIndex, IInventoryGridHost to )
	{
		var source = from.GetSlot( fromIndex );
		if ( source.IsEmpty || !to.TryFindQuickMoveTarget( source, -1, out _ ) )
			return false;

		if ( !from.OwnerTryPickupAll( fromIndex, out var picked ) || picked.IsEmpty )
			return false;

		var held = new InventoryCursorStack();
		held.Set( picked.ResourceId, picked.Count, picked.Wear, picked.CrafterName, picked.Tier );
		var movedAny = false;
		for ( var guard = 0; guard <= to.SlotCount && !held.IsEmpty; guard++ )
		{
			var probe = new InventorySlot { ResourceId = held.ResourceId, Count = held.Count };
			if ( !to.TryFindQuickMoveTarget( probe, -1, out var target ) )
				break;

			var before = held.Count;
			if ( !to.OwnerTryPlaceHeld( target, ref held ) )
				break;

			if ( !held.IsEmpty && held.Count >= before )
				break;

			movedAny = true;
		}

		if ( !held.IsEmpty )
			from.OwnerTryPlaceHeld( fromIndex, ref held );

		if ( !held.IsEmpty )
			body.Inventory?.OwnerTryAbsorbCursorStackIntoBag( ref held );

		if ( !held.IsEmpty )
			HeldStackWorldDrop.TryDropAtPlayer( body.Pawn, ref held );

		return movedAny;
	}

	/// <summary>An edible item the bot carries (raw meat last), or null.</summary>
	public static string BestFood( BotBody body )
	{
		string raw = null;
		foreach ( var id in AllCarried( body ) )
		{
			if ( !FoodCatalog.IsEdible( id ) )
				continue;

			if ( id.StartsWith( "rawmeat", StringComparison.OrdinalIgnoreCase ) || id.StartsWith( "resource_raw", StringComparison.OrdinalIgnoreCase ) )
			{
				raw ??= id;
				continue;
			}

			return id;
		}

		return raw;
	}
}
