using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>Where one ship upgrade stands for a would-be buyer (the Upgrades tab's row).</summary>
public enum ShipUpgradeState
{
	Owned,
	/// <summary>Its <see cref="ShipUpgradeDefinition.Requires"/> is not owned yet.</summary>
	Locked,
	/// <summary>The buyer lacks some of the cost.</summary>
	CannotAfford,
	Available,
}

/// <summary>
/// Ship upgrades (Mark 2026-12-16, Game doc: "This will be our basis for ship upgrades, so when you open the ship inventory it
/// should have a tabs at the top for 'Hull Inventory' and 'Upgrades', under the upgrades tab we can pay more resources to add
/// upgrades to our ship which will change how it looks. Some will be cosmetic, others functional. The list of functional
/// upgrades is: Bigger hull, Even bigger hull, Faster movement, Higher hover distance, faster hand crank").
///
/// What a vehicle with a hull net (<see cref="HasHullNet"/>, the Skiff) owns is one host-synced, comma-separated id list
/// (<see cref="ShipUpgrades"/>, ids from <see cref="ShipUpgradeCatalog"/>). Every machine turns it into the same stats and
/// look (<see cref="ApplyShipUpgrades"/>): the simulating machine is the driver's, so the speed, hover and crank numbers must
/// be right there too. The host alone resizes the hold (<see cref="ContainerInventory.HostResize"/>, which carries the new
/// size to every peer) and takes the payment: a client asks with <see cref="RequestBuyShipUpgrade"/>, the host checks reach,
/// the requirement and the cost (<see cref="BuildAuthority.HostChargeCosts"/>, the buyer's own inventory and hotbar). The world
/// save keeps the list (<see cref="WorldBaseSave"/>, applied before the hold's slots are loaded so a 32-slot hold comes back
/// whole).
/// </summary>
public sealed partial class Vehicle
{
	/// <summary>Owned ship upgrade ids, comma separated (host-written). Empty = none.</summary>
	[Sync( SyncFlags.FromHost ), Change]
	public string ShipUpgrades { get; private set; } = string.Empty;

	/// <summary>The storage menu shows the Upgrades tab for this vehicle.</summary>
	public bool HasShipUpgrades => HasHullNet && !IsPreviewGhost;

	/// <summary>Which rows of ship_upgrades.json this ship sells and applies (their "ships" list): "skiff", "barge" (2026-12-28).</summary>
	[Property, Group( "Vehicle" ), Title( "Ship Upgrade Set" )]
	public string ShipUpgradeSet { get; set; } = ShipUpgradeCatalog.DefaultShip;

	/// <summary>Is this upgrade one of this ship's (<see cref="ShipUpgradeSet"/>)?</summary>
	public bool ShipUpgradeFits( ShipUpgradeDefinition upgrade ) => upgrade is not null && upgrade.AppliesTo( ShipUpgradeSet );

	bool _upgradeBaseTaken;
	float _baseMaxSpeed, _baseTurnTopSpeed, _baseAcceleration;
	float _baseHoverMin, _baseHoverMax, _baseHoverCruise, _baseSpinUpSeconds, _baseCrankDegrees;
	int _baseHoldSlots, _baseHoldColumns;
	int _appliedUpgradeRevision = -1;
	string _appliedUpgrades;
	readonly Dictionary<string, GameObject> _upgradeObjects = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<ModelRenderer, Color> _upgradeBaseTints = new();

	/// <summary>The owned ids (unknown ids kept: a renamed or removed upgrade is not lost from the save, it just does nothing).</summary>
	public List<string> OwnedShipUpgradeIds()
	{
		var list = new List<string>();
		if ( string.IsNullOrWhiteSpace( ShipUpgrades ) )
			return list;

		foreach ( var part in ShipUpgrades.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) )
		{
			if ( !list.Exists( id => string.Equals( id, part, StringComparison.OrdinalIgnoreCase ) ) )
				list.Add( part );
		}

		return list;
	}

	public bool OwnsShipUpgrade( string id )
	{
		if ( string.IsNullOrWhiteSpace( id ) || string.IsNullOrWhiteSpace( ShipUpgrades ) )
			return false;

		foreach ( var part in ShipUpgrades.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) )
		{
			if ( string.Equals( part, id.Trim(), StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	/// <summary>The row state for <paramref name="buyer"/> (any machine; the host checks again when the buy arrives).</summary>
	public ShipUpgradeState GetShipUpgradeState( ShipUpgradeDefinition upgrade, PlayerInventory buyer )
	{
		if ( upgrade is null )
			return ShipUpgradeState.Locked;
		if ( OwnsShipUpgrade( upgrade.Id ) )
			return ShipUpgradeState.Owned;
		if ( !string.IsNullOrWhiteSpace( upgrade.Requires ) && !OwnsShipUpgrade( upgrade.Requires ) )
			return ShipUpgradeState.Locked;
		if ( BuildSettings.FreeBuild )
			return ShipUpgradeState.Available;
		if ( buyer is null || !buyer.IsValid() )
			return ShipUpgradeState.CannotAfford;

		foreach ( var cost in upgrade.Costs )
		{
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) || cost.Amount <= 0 )
				continue;
			if ( buyer.CountResource( cost.ResourceId ) < cost.Amount )
				return ShipUpgradeState.CannotAfford;
		}

		return ShipUpgradeState.Available;
	}

	/// <summary>Any machine: <paramref name="buyer"/> (the local pawn) asks to buy upgrade <paramref name="upgradeId"/>.</summary>
	public void RequestBuyShipUpgrade( GameObject buyer, string upgradeId )
	{
		if ( string.IsNullOrWhiteSpace( upgradeId ) )
			return;

		if ( HasHostAuthority )
		{
			HostTryBuyShipUpgrade( buyer, upgradeId );
			return;
		}

		RpcHostBuyShipUpgrade( upgradeId );
	}

	[Rpc.Host]
	void RpcHostBuyShipUpgrade( string upgradeId )
	{
		if ( !Networking.IsHost )
			return;

		var buyer = PlayerInventory.FindForConnection( Scene, Rpc.Caller );
		if ( buyer is null || !buyer.IsValid() )
			return;

		HostTryBuyShipUpgrade( buyer.GameObject, upgradeId );
	}

	/// <summary>
	/// Host: <paramref name="buyer"/> pays for upgrade <paramref name="upgradeId"/> and the ship has it. Refused when it is owned,
	/// its requirement is not, the buyer is out of reach of the hold or short of any cost. <paramref name="free"/> skips the
	/// reach and the payment (<c>vehicle_upgrade</c>).
	/// </summary>
	public bool HostTryBuyShipUpgrade( GameObject buyer, string upgradeId, bool free = false )
	{
		if ( !HasHostAuthority || !HasShipUpgrades || IsBroken || IsUnderConstruction )
			return false;
		if ( !ShipUpgradeCatalog.TryGet( upgradeId, out var upgrade ) || OwnsShipUpgrade( upgrade.Id ) || !ShipUpgradeFits( upgrade ) )
			return false;
		if ( !string.IsNullOrWhiteSpace( upgrade.Requires ) && !OwnsShipUpgrade( upgrade.Requires ) )
			return false;

		if ( !free )
		{
			if ( buyer is null || !buyer.IsValid() )
				return false;
			if ( HoldStorage is { IsValid: true } hold && !hold.IsWithinHostReach( buyer ) )
				return false;
			if ( !BuildSettings.FreeBuild && !BuildAuthority.HostChargeCosts( buyer, upgrade.Costs ) )
				return false;
		}

		var owned = OwnedShipUpgradeIds();
		owned.Add( upgrade.Id );
		ShipUpgrades = string.Join( ",", owned );
		ApplyShipUpgrades();
		Log.Info( $"[Vehicle] {DisplayName}: upgrade '{upgrade.Id}' bought{( free ? " (free)" : "" )}; owned: {ShipUpgrades}." );
		return true;
	}

	/// <summary>Host, dev: take every upgrade off again (the hold keeps any slot that still holds an item).</summary>
	public void HostClearShipUpgrades()
	{
		if ( !HasHostAuthority )
			return;

		ShipUpgrades = string.Empty;
		ApplyShipUpgrades();
	}

	/// <summary>World load, host: the upgrades the vehicle had when saved. Called before its hold's slots are loaded.</summary>
	public void HostApplySavedUpgrades( IReadOnlyList<string> upgradeIds )
	{
		if ( !HasHostAuthority || upgradeIds is null || upgradeIds.Count == 0 )
			return;

		var owned = new List<string>();
		foreach ( var id in upgradeIds )
		{
			if ( !string.IsNullOrWhiteSpace( id ) && !owned.Exists( o => string.Equals( o, id.Trim(), StringComparison.OrdinalIgnoreCase ) ) )
				owned.Add( id.Trim() );
		}

		ShipUpgrades = string.Join( ",", owned );
		ApplyShipUpgrades();
	}

	void OnShipUpgradesChanged( string oldValue, string newValue ) => ApplyShipUpgrades();

	/// <summary>Every frame (cheap): the catalog was hot-reloaded, or the synced list changed without the callback (a late join).</summary>
	void TickShipUpgradesReload()
	{
		if ( !HasHullNet )
			return;
		if ( _appliedUpgradeRevision != ShipUpgradeCatalog.Revision || !string.Equals( _appliedUpgrades, ShipUpgrades ?? string.Empty, StringComparison.Ordinal ) )
			ApplyShipUpgrades();
	}

	/// <summary>The hold: the storage on the vehicle (found here too, since a save restore applies upgrades before OnStart).</summary>
	ContainerInventory HoldStorage => _storage is { IsValid: true }
		? _storage
		: _storage = Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );

	void TakeUpgradeBase()
	{
		if ( _upgradeBaseTaken )
			return;

		_upgradeBaseTaken = true;
		_baseMaxSpeed = MaxSpeedMetersPerSecond;
		_baseTurnTopSpeed = HoverTurnTopSpeedMetersPerSecond;
		_baseAcceleration = AccelerationMetersPerSecond2;
		_baseHoverMin = HoverMinHeightMeters;
		_baseHoverMax = HoverMaxHeightMeters;
		_baseHoverCruise = HoverCrankCruiseHeightMeters;
		_baseSpinUpSeconds = HoverSpinUpSeconds;
		_baseCrankDegrees = HoverCrankDegreesPerSecond;
		var hold = HoldStorage;
		_baseHoldSlots = hold is { IsValid: true } ? hold.SlotCount : 0;
		_baseHoldColumns = hold is { IsValid: true } ? hold.Columns : 0;
	}

	/// <summary>Every machine: the stats and look the owned upgrades give (from the prefab's own numbers each time, so it never stacks twice).</summary>
	void ApplyShipUpgrades()
	{
		if ( !HasHullNet || IsPreviewGhost )
			return;

		ShipUpgradeCatalog.EnsureLoaded();
		TakeUpgradeBase();
		_appliedUpgradeRevision = ShipUpgradeCatalog.Revision;
		_appliedUpgrades = ShipUpgrades ?? string.Empty;

		var speed = 1f;
		var hover = 1f;
		var crank = 1f;
		var slots = _baseHoldSlots;
		var columns = _baseHoldColumns;
		var owned = new List<ShipUpgradeDefinition>();
		foreach ( var id in OwnedShipUpgradeIds() )
		{
			if ( !ShipUpgradeCatalog.TryGet( id, out var upgrade ) || !ShipUpgradeFits( upgrade ) )
				continue;

			owned.Add( upgrade );
			speed *= upgrade.SpeedMultiplier;
			hover *= upgrade.HoverMultiplier;
			crank *= upgrade.CrankMultiplier;
			if ( upgrade.HoldSlots > slots )
			{
				slots = upgrade.HoldSlots;
				if ( upgrade.HoldColumns > 0 )
					columns = upgrade.HoldColumns;
			}
		}

		MaxSpeedMetersPerSecond = _baseMaxSpeed * speed;
		HoverTurnTopSpeedMetersPerSecond = _baseTurnTopSpeed * speed;
		AccelerationMetersPerSecond2 = _baseAcceleration * speed;
		HoverMinHeightMeters = _baseHoverMin * hover;
		HoverMaxHeightMeters = _baseHoverMax * hover;
		HoverCrankCruiseHeightMeters = _baseHoverCruise * hover;
		HoverSpinUpSeconds = _baseSpinUpSeconds / crank;
		HoverCrankDegreesPerSecond = _baseCrankDegrees * crank;

		// A running crank hull climbs to its new cruise height on its own (TickCrankHoverTarget, on the simulating machine).

		if ( HasHostAuthority && HoldStorage is { IsValid: true } hold && _baseHoldSlots > 0 )
			hold.HostResize( slots, columns > 0 ? columns : hold.Columns );

		ApplyShipUpgradeLook( owned );
	}

	/// <summary>Every machine: each upgrade's show / hide objects at rest (shown ones off, hidden ones on), then the owned ones, then the tints.</summary>
	void ApplyShipUpgradeLook( List<ShipUpgradeDefinition> owned )
	{
		var all = ShipUpgradeCatalog.All;
		foreach ( var upgrade in all )
		{
			foreach ( var name in upgrade.Show )
				SetUpgradeObjectEnabled( name, false );
			foreach ( var name in upgrade.Hide )
				SetUpgradeObjectEnabled( name, true );
		}

		foreach ( var upgrade in owned )
		{
			foreach ( var name in upgrade.Show )
				SetUpgradeObjectEnabled( name, true );
			foreach ( var name in upgrade.Hide )
				SetUpgradeObjectEnabled( name, false );
		}

		// Tints: every renderer any upgrade tints goes back to its prefab tint, then each owned tint multiplies in.
		var tints = new Dictionary<ModelRenderer, Color>();
		foreach ( var upgrade in all )
		{
			if ( upgrade.Tint?.Objects is null )
				continue;
			foreach ( var name in upgrade.Tint.Objects )
			{
				if ( FindUpgradeObject( name )?.Components.Get<ModelRenderer>( FindMode.EverythingInSelf ) is not { IsValid: true } renderer )
					continue;
				if ( !_upgradeBaseTints.TryGetValue( renderer, out var baseTint ) )
					_upgradeBaseTints[renderer] = baseTint = renderer.Tint;
				tints[renderer] = baseTint;
			}
		}

		foreach ( var upgrade in owned )
		{
			if ( upgrade.Tint?.Objects is null || upgrade.TintColor is not Color tint )
				continue;
			foreach ( var name in upgrade.Tint.Objects )
			{
				if ( FindUpgradeObject( name )?.Components.Get<ModelRenderer>( FindMode.EverythingInSelf ) is { IsValid: true } renderer
				     && tints.TryGetValue( renderer, out var current ) )
					tints[renderer] = new Color( current.r * tint.r, current.g * tint.g, current.b * tint.b, current.a );
			}
		}

		foreach ( var pair in tints )
		{
			if ( pair.Key.IsValid() )
				pair.Key.Tint = pair.Value;
		}
	}

	void SetUpgradeObjectEnabled( string name, bool enabled )
	{
		var go = FindUpgradeObject( name );
		if ( go is not null && go.IsValid() && go.Enabled != enabled )
			go.Enabled = enabled;
	}

	/// <summary>A child object anywhere under the vehicle by name (disabled ones too; not inside a build piece riding a deck).</summary>
	GameObject FindUpgradeObject( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) )
			return null;
		if ( _upgradeObjects.TryGetValue( name, out var cached ) && cached is { IsValid: true } )
			return cached;

		foreach ( var go in GameObject.GetAllObjects( false ) )
		{
			if ( go is null || !go.IsValid() || go == GameObject || !string.Equals( go.Name, name, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( FindOnHierarchy( go ) != this )
				continue;

			_upgradeObjects[name] = go;
			return go;
		}

		return null;
	}
}
