using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The Skiff's hull net (Mark 2026-12-16, Game doc: "an inventory area to the back of the new ship ... like a net with
/// nothing in it when the inventory is empty and as we add more and more items into the chest slot it fills that net with
/// just like boilerplate crate models"; and: "The ship starts with 16 slots ... By default it shows the net empty, then it
/// adds 1 box for each 20% of slots taken up by an item (doesn't need to be full stacks, just no open slots)").
///
/// The storage <see cref="ContainerInventory"/> on the root is the hull (16 slots on the Skiff); the storage box child
/// (<see cref="StorageTag"/>, "HullNet" at the stern) is the E target, the net model and the parent of the crate visuals
/// <c>Crate_1</c>..<c>Crate_5</c> (fill order). The host counts the slots holding anything (any stack size; a restricted
/// slot is left out of both counts) and writes <see cref="HullNetCrates"/> = floor(5 x used / slots); every machine shows
/// that many crates. The rule stays the same when an upgrade adds slots ("still 20% of the slots taken per crate as we
/// increase the number of slots"). The storage menu shows the Hull Inventory / Upgrades tabs for a vehicle with a hull net
/// (<see cref="ContainerMenuSection"/>).
/// </summary>
public sealed partial class Vehicle
{
	/// <summary>One crate per this share of the slots: 5 steps of 20 % (Mark 2026-12-16).</summary>
	public const int HullNetCrateSteps = 5;

	/// <summary>Crate visuals under the storage box are named this plus 1..<see cref="HullNetCrateSteps"/>.</summary>
	const string HullNetCratePrefix = "Crate_";

	/// <summary>Crate edge when the crate model is missing and the dev box stands in (units, 0.3 m).</summary>
	const float HullNetFallbackCrateUnits = 12f;

	/// <summary>The storage box is a hull net that fills with crates, and the storage menu has the Hull Inventory / Upgrades tabs (the Skiff).</summary>
	[Property, Group( "Vehicle" ), Title( "Has Hull Net" )]
	public bool HasHullNet { get; set; }

	/// <summary>
	/// The ship upgrades Mark listed (2026-12-16): "Bigger hull, Even bigger hull, Faster movement, Higher hover distance,
	/// faster hand crank". Shown greyed out as "Coming soon" on the Upgrades tab: their costs, looks and effects wait on Mark.
	/// </summary>
	public static readonly IReadOnlyList<string> ShipUpgradeNames = new[]
	{
		"Bigger Hull", "Even Bigger Hull", "Faster Movement", "Higher Hover Distance", "Faster Hand Crank",
	};

	/// <summary>Crates shown in the net (host-counted from the hull's slots).</summary>
	[Sync( SyncFlags.FromHost ), Change]
	public int HullNetCrates { get; private set; }

	/// <summary>Crates for <paramref name="usedSlots"/> of <paramref name="slotCount"/>: floor(5 x used / slots). 16 slots: 0-3 → 0, 4-6 → 1, 7-9 → 2, 10-12 → 3, 13-15 → 4, 16 → 5.</summary>
	public static int HullNetCratesFor( int usedSlots, int slotCount )
		=> slotCount <= 0 ? 0 : Math.Clamp( HullNetCrateSteps * usedSlots / slotCount, 0, HullNetCrateSteps );

	bool _hullNetHooked;

	void HookHullNet()
	{
		if ( !HasHullNet || IsPreviewGhost )
			return;

		if ( HasHostAuthority && _storage is { IsValid: true } && !_hullNetHooked )
		{
			_storage.ContentsChanged += HostRefreshHullNet;
			_hullNetHooked = true;
			HostRefreshHullNet();
		}

		ApplyHullNetLook();
	}

	void UnhookHullNet()
	{
		if ( _hullNetHooked && _storage is not null )
			_storage.ContentsChanged -= HostRefreshHullNet;
		_hullNetHooked = false;
	}

	/// <summary>Host: recount the hull's taken slots (any item, any stack size) into <see cref="HullNetCrates"/>.</summary>
	void HostRefreshHullNet()
	{
		if ( !HasHostAuthority || _storage is null || !_storage.IsValid() )
			return;

		var slots = 0;
		var used = 0;
		for ( var i = 0; i < _storage.SlotCount; i++ )
		{
			if ( _storage.IsSlotRestricted( i ) )
				continue;
			slots++;
			if ( !_storage.GetSlot( i ).IsEmpty )
				used++;
		}

		var crates = HullNetCratesFor( used, slots );
		if ( crates == HullNetCrates )
			return;

		HullNetCrates = crates;
		ApplyHullNetLook();
	}

	void OnHullNetCratesChanged( int oldValue, int newValue ) => ApplyHullNetLook();

	/// <summary>Every machine: switch on the first <see cref="HullNetCrates"/> crate visuals under the storage box.</summary>
	void ApplyHullNetLook()
	{
		if ( !HasHullNet || IsPreviewGhost || StorageBox is not { IsValid: true } box )
			return;

		foreach ( var child in box.Children )
		{
			if ( child is null || !child.IsValid() || !child.Name.StartsWith( HullNetCratePrefix, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( !int.TryParse( child.Name.Substring( HullNetCratePrefix.Length ), out var number ) )
				continue;

			var show = number >= 1 && number <= HullNetCrates;
			if ( show )
				EnsureCrateModel( child );
			if ( child.Enabled != show )
				child.Enabled = show;
		}
	}

	/// <summary>
	/// Until the crate model has been compiled on the PC (<c>Tools/item_models/skiff_models.py</c> writes skiff_crate_v2),
	/// a missing model is replaced by the dev box at crate size so the net still fills.
	/// </summary>
	static void EnsureCrateModel( GameObject crate )
	{
		var renderer = crate.Components.Get<ModelRenderer>( FindMode.EverythingInSelf );
		if ( renderer is null || ( renderer.Model is not null && !renderer.Model.IsError ) )
			return;

		renderer.Model = Model.Load( "models/dev/box.vmdl" );
		renderer.Tint = new Color( 0.45f, 0.32f, 0.18f, 1f );
		crate.LocalScale = HullNetFallbackCrateUnits / 50f;
	}

	/// <summary>The storage box sits under a part that is not built yet (the Skiff's net is on its Platform): it is that part, not a chest.</summary>
	bool IsStorageBoxUnbuilt()
	{
		if ( !IsUnderConstruction || StorageBox is not { IsValid: true } box )
			return false;

		for ( var go = box; go is not null && go.IsValid() && go != GameObject; go = go.Parent )
		{
			if ( go.Tags.Has( BuildPiece.BlueprintTag ) )
				return true;
		}

		return false;
	}
}
