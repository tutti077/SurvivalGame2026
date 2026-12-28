using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The Strata Battery and its charge (Mark 2026-12-23: "Before a player can be augmented they need to install their power
/// source, maybe it's some like augment battery of sorts that runs on strata ... When we use big augments it should eat
/// some of that, and then it's on a set recharge rate").
/// <para>
/// The battery is its own power socket, outside the 18 body sockets: the station's Install Battery button takes one
/// <c>augment_strata_battery</c> from the augment bank (else the bag) and sets <see cref="HasStrataBattery"/>. Until then
/// nothing can be placed on the doll, paid for or activated, and no augment effect runs (<see cref="TryGetActiveDefinition"/>).
/// </para>
/// <para>
/// The charge lives on the host (<c>_hostStrata</c>, recharging at <see cref="StrataTuning.RechargePerSecond"/> on the
/// scene clock, so a paused world does not recharge) and reaches every peer through <see cref="StrataChargeSynced"/>, written
/// at most every <see cref="StrataSyncSeconds"/> while it climbs and at once on a spend. Costs come from the definition
/// (<see cref="AugmentDefinition.ResolvedStrataCost"/>): triggered one-shots 70, utility toggles 25 to switch on (off is
/// free), silly 5, passives nothing. The owner checks the charge before it fires and shows the spend at once
/// (<see cref="OwnerPendingStrataSpend"/>) until the host's number arrives; the host spends for real: inside
/// <see cref="HostApplyEffect"/> for effects it runs (a host that cannot pay runs nothing), through
/// <see cref="RpcHostSpendStrata"/> for effects only the owner runs. Cooldowns still apply on top.
/// </para>
/// </summary>
public sealed partial class PlayerAugments
{
	/// <summary>How often the host writes a climbing charge to <see cref="StrataChargeSynced"/> (a spend is written at once).</summary>
	const float StrataSyncSeconds = 0.1f;
	/// <summary>The owner drops a predicted spend the host never answered after this long (real seconds).</summary>
	const double StrataPredictTimeoutSeconds = 2.0;

	/// <summary>Host → every peer: a Strata Battery is installed (the strata bar shows and augments work).</summary>
	[Sync( SyncFlags.FromHost )] public bool HasStrataBattery { get; private set; }

	/// <summary>Host → every peer: the charge, to 0.1. Read <see cref="StrataCharge"/>, which adds the owner's prediction.</summary>
	[Sync( SyncFlags.FromHost )] public float StrataChargeSynced { get; private set; }

	float _hostStrata;
	double _hostStrataTickAt;
	double _hostStrataSyncedAt;

	float _ownerPredictedSpend;
	float _ownerPredictedBase;
	double _ownerPredictedAt;

	public float StrataMax => AugmentCatalog.Strata.ResolvedMaxCharge;

	/// <summary>The charge as this machine should show and gate it: the host's own number, or the synced one less a spend not yet answered.</summary>
	public float StrataCharge
	{
		get
		{
			if ( HasHostAuthority )
				return _hostStrata;

			return Math.Clamp( StrataChargeSynced - OwnerPendingStrataSpend(), 0f, StrataMax );
		}
	}

	public float StrataCharge01 => Math.Clamp( StrataCharge / Math.Max( 1e-3f, StrataMax ), 0f, 1f );

	/// <summary>Strata this augment's activation would spend now (0 for passives, the battery and a toggle switching off).</summary>
	public float GetStrataCost( AugmentDefinition def ) => def?.ResolvedStrataCost( AugmentCatalog.Strata ) ?? 0f;

	/// <summary>A spend this owner showed that the host's synced number does not carry yet.</summary>
	float OwnerPendingStrataSpend()
	{
		if ( _ownerPredictedSpend <= 0f )
			return 0f;

		// The host's number fell from where it stood (it took the spend), or it never answered.
		if ( StrataChargeSynced < _ownerPredictedBase - 0.05f || RealTime.GlobalNow - _ownerPredictedAt > StrataPredictTimeoutSeconds )
			_ownerPredictedSpend = 0f;

		return _ownerPredictedSpend;
	}

	void OwnerPredictStrataSpend( float cost )
	{
		if ( HasHostAuthority || cost <= 0f )
			return;

		var pending = OwnerPendingStrataSpend();
		if ( pending <= 0f )
			_ownerPredictedBase = StrataChargeSynced;
		_ownerPredictedSpend = pending + cost;
		_ownerPredictedAt = RealTime.GlobalNow;
	}

	/// <summary>
	/// Owner: may this augment be activated as far as power goes? False shows the action notice (no battery / not enough
	/// strata). <paramref name="cost"/> is what it will spend.
	/// </summary>
	bool OwnerCheckStrata( AugmentDefinition def, out float cost )
	{
		cost = GetStrataCost( def );
		if ( !HasStrataBattery )
		{
			ShowAugmentNotice( "Install a Strata Battery at the augment station first" );
			return false;
		}

		if ( cost > 0f && StrataCharge + 1e-3f < cost )
		{
			ShowAugmentNotice( $"Not enough strata ({cost:0} needed)" );
			return false;
		}

		return true;
	}

	/// <summary>Owner: an effect the owner runs alone was activated - the host takes its price.</summary>
	void OwnerSpendStrata( AugmentDefinition def, float cost )
	{
		if ( cost <= 0f )
			return;

		if ( HasHostAuthority )
		{
			HostTrySpendStrata( def );
			return;
		}

		OwnerPredictStrataSpend( cost );
		RpcHostSpendStrata( def.Id );
	}

	void ShowAugmentNotice( string text ) =>
		Components.Get<PlayerMovement>()?.ShowActionNoticeLocal( text );

	[Rpc.Host]
	void RpcHostSpendStrata( string augmentId )
	{
		if ( !AcceptsOwnerRpc() || !AugmentCatalog.TryGet( augmentId, out var def ) || !IsInstalledActive( def.Id ) )
			return;

		HostTrySpendStrata( def );
	}

	/// <summary>Host: take this augment's price from the charge. False = no battery or not enough (nothing spent).</summary>
	public bool HostTrySpendStrata( AugmentDefinition def )
	{
		if ( !HasHostAuthority || def is null || !HasStrataBattery )
			return false;

		var cost = GetStrataCost( def );
		if ( cost <= 0f )
			return true;

		if ( _hostStrata + 1e-3f < cost )
			return false;

		_hostStrata = Math.Max( 0f, _hostStrata - cost );
		PushStrataSync( force: true );
		return true;
	}

	/// <summary>Host, every frame: recharge and mirror the charge.</summary>
	void TickStrataHost()
	{
		var now = Time.NowDouble;
		var dt = _hostStrataTickAt > 0 ? (float)Math.Clamp( now - _hostStrataTickAt, 0.0, 0.5 ) : 0f;
		_hostStrataTickAt = now;

		if ( !HasStrataBattery )
		{
			if ( _hostStrata != 0f )
			{
				_hostStrata = 0f;
				PushStrataSync( force: true );
			}

			return;
		}

		var max = StrataMax;
		if ( _hostStrata < max )
			_hostStrata = Math.Min( max, _hostStrata + AugmentCatalog.Strata.ResolvedRechargePerSecond * dt
				* AugmentBarrier.StrataRegenScaleAt( GameObject.WorldPosition ) );   // a Strata Generator nearby
		else if ( _hostStrata > max )
			_hostStrata = max;

		PushStrataSync( force: false );
	}

	void PushStrataSync( bool force )
	{
		var shown = MathF.Round( _hostStrata * 10f ) / 10f;
		if ( MathF.Abs( shown - StrataChargeSynced ) < 0.001f )
			return;

		// A full bar goes out at once so every peer reads exactly the max.
		if ( !force && shown < StrataMax && RealTime.GlobalNow - _hostStrataSyncedAt < StrataSyncSeconds )
			return;

		StrataChargeSynced = shown;
		_hostStrataSyncedAt = RealTime.GlobalNow;
	}

	// ── Install (station button) ────────────────────────────────────────────────────────────

	/// <summary>A Strata Battery in the augment bank or the bag (the station's Install Battery button is live).</summary>
	public bool HasStrataBatteryItem()
	{
		var def = AugmentCatalog.StrataBattery;
		if ( def is null )
			return false;

		for ( var i = 0; i < BankSlotCount; i++ )
		{
			if ( !_bank[i].IsEmpty && ResourceCatalog.ResourceIdsMatch( _bank[i].ResourceId, def.Id ) )
				return true;
		}

		return (ResolveInventory()?.CountResource( def.Id ) ?? 0) > 0;
	}

	public bool CanInstallStrataBattery() => !HasStrataBattery && HasStrataBatteryItem();

	public bool OwnerTryInstallStrataBattery()
	{
		if ( !IsLocalManagingClient() || !CanInstallStrataBattery() )
			return false;

		if ( HasHostAuthority )
			return HostTryInstallStrataBattery();

		RpcHostInstallStrataBattery();
		return true;
	}

	[Rpc.Host]
	void RpcHostInstallStrataBattery()
	{
		if ( AcceptsOwnerRpc() )
			HostTryInstallStrataBattery();
	}

	/// <summary>Host: one battery leaves the bank (else the bag) and powers the body, its charge full.</summary>
	bool HostTryInstallStrataBattery()
	{
		if ( !HasHostAuthority || HasStrataBattery )
			return false;

		var def = AugmentCatalog.StrataBattery;
		if ( def is null )
			return false;

		var taken = false;
		for ( var i = 0; i < BankSlotCount && !taken; i++ )
		{
			var slot = _bank[i];
			if ( slot.IsEmpty || !ResourceCatalog.ResourceIdsMatch( slot.ResourceId, def.Id ) )
				continue;

			ApplyBankLocal( i, slot.Count > 1 ? new InventorySlot { ResourceId = slot.ResourceId, Count = slot.Count - 1 } : InventorySlot.Empty );
			taken = true;
		}

		if ( !taken )
		{
			var inventory = ResolveInventory();
			var price = new List<CraftingIngredient> { new() { ResourceId = def.Id, Amount = 1 } };
			if ( inventory is null || !inventory.HasResources( price ) || !inventory.HostTryConsumeResources( price ) )
				return false;
		}

		HostSetStrataBattery( true, StrataMax );
		NotifyChanged();
		return true;
	}

	/// <summary>Host: battery in or out, and the charge it holds (clamped). Out empties the charge.</summary>
	void HostSetStrataBattery( bool installed, float charge )
	{
		if ( !HasHostAuthority )
			return;

		HasStrataBattery = installed;
		_hostStrata = installed ? Math.Clamp( charge, 0f, StrataMax ) : 0f;
		_hostStrataTickAt = Time.NowDouble;
		PushStrataSync( force: true );
	}

	// ── Save / death / dev ──────────────────────────────────────────────────────────────────

	/// <summary>
	/// Host / offline: the battery as the saved character had it. <paramref name="battery"/> below 0 = a file written before
	/// the battery existed: a character that already paid for an augment keeps it working with a full battery.
	/// </summary>
	public void HostRestoreStrata( int battery, float charge )
	{
		if ( !HasHostAuthority )
			return;

		var installed = battery > 0;
		if ( battery < 0 )
		{
			for ( var i = 0; i < AugmentSlots.Count && !installed; i++ )
				installed = !string.IsNullOrWhiteSpace( _committed[i] );
			charge = StrataMax;
		}

		HostSetStrataBattery( installed, charge < 0f ? StrataMax : charge );
		NotifyChanged();
	}

	/// <summary>Death drop: the installed battery goes into the loot like the socketed augments.</summary>
	void HostCollectStrataBatteryDrop( List<(string ResourceId, int Count)> into )
	{
		if ( HasStrataBattery && AugmentCatalog.StrataBattery is { } def )
			into.Add( (ResourceCatalog.NormalizeResourceId( def.Id ), 1) );
	}

	/// <summary>Dev: fill the charge (or set it); false = no battery.</summary>
	public bool HostDevSetStrata( float amount )
	{
		if ( !HasHostAuthority || !HasStrataBattery )
			return false;

		_hostStrata = Math.Clamp( amount, 0f, StrataMax );
		PushStrataSync( force: true );
		return true;
	}

	/// <summary>Dev: install or take out the battery without the item (full charge when installed).</summary>
	public void HostDevSetStrataBattery( bool installed )
	{
		if ( !HasHostAuthority )
			return;

		HostSetStrataBattery( installed, StrataMax );
		NotifyChanged();
	}
}
