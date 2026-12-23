using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Carry weight: the total a pawn carries (<see cref="InventoryWeight.TotalCarried"/>), cached here and refreshed from the
/// inventory / hotbar / paperdoll change events - never summed per frame. The Inventory menu reads it.
/// <para>
/// The limit (Mark 2026-12-15) is a host-wide dev toggle, off by default (<see cref="DevToolsSettings.CarryWeightLimit"/>);
/// off, weight is a readout only and nothing below runs. On, a pawn carrying more than <see cref="MaxCarryWeight"/> is
/// <see cref="IsOverweight"/> (the host decides and syncs it): the loot magnet leaves it alone
/// (<see cref="PlayerHandHarvest"/>), it moves at <see cref="OverweightSpeedScale"/> with no sprint, no jump and no grapple,
/// the body shuffles at the walk clip (<c>PlayerAnimation.OwnModel.cs</c>), and moving costs
/// <see cref="OverweightStaminaPerSecond"/> with no regen. When the bar runs empty (<see cref="PlayerVitals.IsExhausted"/>)
/// the pawn is <see cref="IsOverweightStuck"/>: it cannot move itself until it is back under the limit AND the bar has
/// refilled past the exhaustion line (<see cref="PlayerVitals.ExhaustionRecoverStamina"/>). A manual pickup still works.
/// The 2026-11-10 fraction / scale design (deleted 2026-11-16) is not back: one threshold, one speed share.
/// </para>
/// </summary>
public sealed partial class PlayerMovement
{
	/// <summary>"Player max weight of 100 for now" (Mark 2026-12-15).</summary>
	public const float DefaultMaxCarryWeight = 100f;

	[Property, Group( "Carry Weight" ), Title( "Max carry weight" ), Description( "Over this the pawn is overweight (only while Dev tools > Carry weight limit is on)." ), Range( 10f, 500f ), Step( 1f )]
	public float MaxCarryWeight { get; set; } = DefaultMaxCarryWeight;

	[Property, Group( "Carry Weight" ), Title( "Overweight speed (x)" ), Description( "Walk speed share while overweight; sprint is off." ), Range( 0.1f, 1f ), Step( 0.05f )]
	public float OverweightSpeedScale { get; set; } = 0.5f;

	[Property, Group( "Carry Weight" ), Title( "Overweight stamina per second" ), Description( "Drained while moving overweight; no regen meanwhile." ), Range( 0f, 20f ), Step( 0.5f )]
	public float OverweightStaminaPerSecond { get; set; } = 3f;

	/// <summary>Cached total the pawn carries (inventory + hotbar + worn), rounded to 0.1.</summary>
	public float CarryWeight { get; private set; }

	/// <summary>Host-decided: the limit is on and <see cref="CarryWeight"/> is over <see cref="MaxCarryWeight"/>. Every peer reads it.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool IsOverweight { get; private set; }

	/// <summary>Owner: the bar ran empty while overweight - no walking, running or jumping until back under the limit with stamina again.</summary>
	public bool IsOverweightStuck { get; private set; }

	PlayerInventory _carryInventory;
	PlayerHotbar _carryHotbar;
	bool _carryHooked;
	bool _overweightWasMoving;
	float _overweightDebtPending;
	bool _overweightMovingReportedOnHost;
	bool _overweightMovingReportedToHostLast;

	void InitializeCarryWeight()
	{
		if ( _carryHooked )
			return;

		_carryInventory = Components.Get<PlayerInventory>();
		_carryHotbar = Components.Get<PlayerHotbar>();
		if ( _equipment is null || !_equipment.IsValid() )
			_equipment = Components.Get<PlayerEquipment>();

		if ( _carryInventory is not null )
			_carryInventory.InventoryChanged += RecomputeCarryWeight;
		if ( _carryHotbar is not null )
			_carryHotbar.HotbarChanged += RecomputeCarryWeight;
		if ( _equipment is not null )
			_equipment.EquipmentChanged += RecomputeCarryWeight;
		DevToolsSettings.Changed += HostRefreshOverweight;

		_carryHooked = true;
		RecomputeCarryWeight();
	}

	void ShutdownCarryWeight()
	{
		if ( !_carryHooked )
			return;

		if ( _carryInventory is not null )
			_carryInventory.InventoryChanged -= RecomputeCarryWeight;
		if ( _carryHotbar is not null )
			_carryHotbar.HotbarChanged -= RecomputeCarryWeight;
		if ( _equipment is not null )
			_equipment.EquipmentChanged -= RecomputeCarryWeight;
		DevToolsSettings.Changed -= HostRefreshOverweight;

		_carryHooked = false;
	}

	/// <summary>Once per grid change: sum the stacks (and, on the host, re-decide <see cref="IsOverweight"/>).</summary>
	public void RecomputeCarryWeight()
	{
		CarryWeight = InventoryWeight.TotalCarried( _carryInventory, _carryHotbar, _equipment );
		HostRefreshOverweight();
	}

	/// <summary>Host / offline: the synced flag from the cached total and the host's toggle (after a grid change or a dev setting change).</summary>
	void HostRefreshOverweight()
	{
		if ( Networking.IsActive && !Networking.IsHost )
			return;

		if ( !GameObject.IsValid() )
			return;

		var over = DevToolsSettings.CarryWeightLimit && CarryWeight > MaxCarryWeight + 1e-3f;
		if ( IsOverweight != over )
			IsOverweight = over;
	}

	/// <summary>Walk / run share from the load: <see cref="OverweightSpeedScale"/> while overweight, else 1.</summary>
	float ComputeCarryWeightSpeedScale() => IsOverweight ? Math.Clamp( OverweightSpeedScale, 0.1f, 1f ) : 1f;

	/// <summary>
	/// The own body's move parameters are scaled by this while overweight so its blend stays on the walk clips (the shuffle)
	/// instead of mixing in the jog: the walk clip pace (<see cref="WalkToggleMetersPerSecond"/>, 1.6 m/s) over the
	/// overweight forward speed. 1 when not overweight, or when the overweight speed is already at or under the walk pace.
	/// </summary>
	public float OverweightAnimMoveScale
	{
		get
		{
			if ( !IsOverweight )
				return 1f;

			var overweightForward = WalkSpeedMetersPerSecond * Math.Clamp( OverweightSpeedScale, 0.1f, 1f );
			if ( overweightForward <= 1e-3f || WalkToggleMetersPerSecond <= 0f )
				return 1f;

			return Math.Min( 1f, WalkToggleMetersPerSecond / overweightForward );
		}
	}

	/// <summary>
	/// Owner, each input frame: latch <see cref="IsOverweightStuck"/> when the bar empties while overweight; release it once
	/// the pawn is back under the limit and out of exhaustion (Mark: "until they drop items and regen stamina"). The limit
	/// switched off releases it at once.
	/// </summary>
	void TickOverweightStuck()
	{
		if ( !DevToolsSettings.CarryWeightLimit )
		{
			IsOverweightStuck = false;
			return;
		}

		var exhausted = _vitals is { IsExhausted: true };
		if ( IsOverweight && exhausted )
			IsOverweightStuck = true;
		else if ( IsOverweightStuck && !IsOverweight && !exhausted )
			IsOverweightStuck = false;
	}

	/// <summary>Overweight and walking under its own power (a move key held, on the ground, not stuck): the drain runs.</summary>
	bool WantsOverweightStaminaSpend()
	{
		if ( !IsOverweight || IsOverweightStuck || _vitals is null || OverweightStaminaPerSecond <= 0f )
			return false;

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsOnGround )
			return false;

		if ( IsSeated || WingsuitDeployed || GrappleAttached || EventInputLocked || IsSnared )
			return false;

		return HasMovementSprintIntent();
	}

	/// <summary>Owner, each frame: preview the drain locally, tell the host when it starts / stops (regen gate), sync the debt when it stops.</summary>
	void UpdateOverweightStaminaHoldAndFlushOnRelease()
	{
		var moving = WantsOverweightStaminaSpend();

		if ( GameObject.Network is { Active: true } && !Networking.IsHost && moving != _overweightMovingReportedToHostLast )
		{
			_overweightMovingReportedToHostLast = moving;
			RpcOverweightMovingForRegen( moving );
		}

		if ( !moving )
		{
			if ( _overweightWasMoving )
				FlushOverweightStaminaDebt( "overweight walk stopped" );
			_overweightWasMoving = false;
			return;
		}

		var d = _vitals.StaminaCostAfterAugments( OverweightStaminaPerSecond ) * Time.Delta;
		var applied = Math.Min( d, Math.Max( 0f, _vitals.CurrentStamina ) );
		if ( applied > 1e-6f )
		{
			_overweightDebtPending += applied;
			_vitals.ApplyLocalStaminaSprintPreviewSpend( applied );
		}

		_overweightWasMoving = true;
	}

	[Rpc.Host]
	void RpcOverweightMovingForRegen( bool moving )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		_overweightMovingReportedOnHost = moving;
	}

	/// <summary>Host regen gate: an overweight pawn walking gets no regen (owner: its own input; host copy of a client: its report).</summary>
	bool IsOverweightDrainActiveForAuthority() =>
		IsOverweight && (IsLocalMovementDriver() ? WantsOverweightStaminaSpend() : _overweightMovingReportedOnHost);

	void FlushOverweightStaminaDebt( string reason )
	{
		if ( _overweightDebtPending <= 1e-6f )
		{
			_overweightDebtPending = 0f;
			return;
		}

		var debt = _overweightDebtPending;
		_overweightDebtPending = 0f;

		if ( !_vitals.MayIssueVitalsDelta() )
			return;

		if ( !_vitals.RequestVitalsDelta( 0f, -debt, mergePendingSprintDebt: false ) )
		{
			_vitals.RestoreLocalStaminaAfterFailedSprintSpend( debt );
			if ( _vitals.LogVitalsNetworking )
				Log.Warning( $"[PlayerMovement|{PlayerVitals.GetVitalsProcessRoleTag( GameObject )}] {GameObject.Name}: {reason} — overweight stamina −{debt:0.###} rejected by authority (restored preview)" );
			return;
		}

		if ( _vitals.LogVitalsNetworking )
			Log.Info( $"[PlayerMovement|{PlayerVitals.GetVitalsProcessRoleTag( GameObject )}] {GameObject.Name}: {reason} — synced overweight stamina −{debt:0.###} → ST={_vitals.CurrentStamina:0.#}/{_vitals.CurrentStaminaMax:0.#}" );
	}

	/// <summary>Owner, input frame: overweight = no jump; stuck = no horizontal speed on the ground (gravity still works).</summary>
	void ApplyOverweightInputGates()
	{
		TickOverweightStuck();

		if ( !IsOverweight && !IsOverweightStuck )
			return;

		ClearActionIfPressed( JumpInputAction );

		if ( !IsOverweightStuck )
			return;

		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( _controller is not null && _controller.IsOnGround && body is not null && body.IsValid() )
			body.Velocity = new Vector3( 0f, 0f, body.Velocity.z );
	}
}
