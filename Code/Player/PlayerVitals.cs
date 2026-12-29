#nullable disable
using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Pawn vitals: health + stamina pool display plus authority/RPC bridge. Authoritative numbers live on <see cref="VitalsAuthority"/>; other systems
/// mutate pools through <see cref="RequestVitalsDelta"/> / <see cref="TrySpendStamina"/> or combat via <see cref="ApplyDamageAfterArmor"/> on the host.
/// Movement input rules (jump/sprint actions and stamina gating choices) are owned by <see cref="PlayerMovement"/>, which calls this component to spend/check pool values.
/// </summary>
[Title( "Player Vitals" )]
public sealed partial class PlayerVitals : Component
{
	[Property] public float MaxHealth { get; set; } = 100f;

	[Property] public float MaxStamina { get; set; } = 100f;

	/// <summary>
	/// Optional per-player stamina regen delay override in seconds. Use a value >= 0 to override
	/// <see cref="VitalsAuthority.StaminaRegenDelaySeconds"/> for this pawn; negative values use the authority/default source.
	/// </summary>
	[Property, Group( "Stamina" )] public float StaminaRegenDelayOverrideSeconds { get; set; } = -1f;

	// Tool work costs stamina (Mark 2026-11-02: "the hoe and the pickaxe take stamina when used"); the tools ask here, the host spends through PlayerTerraform.
	[Property, Group( "Stamina" ), Title( "Pickaxe Swing Stamina Cost" )] public float PickaxeSwingStaminaCost { get; set; } = 4f;
	[Property, Group( "Stamina" ), Title( "Hoe Paint Stamina Cost" ), Description( "Per grass / bare / tilled stroke - held painting repeats a few times a second." )] public float HoePaintStaminaCost { get; set; } = 1f;
	[Property, Group( "Stamina" ), Title( "Hoe Grade Stamina Cost" )] public float HoeGradeStaminaCost { get; set; } = 3f;
	[Property, Group( "Stamina" ), Title( "Hoe Raise Stamina Cost" )] public float HoeRaiseStaminaCost { get; set; } = 3f;

	/// <summary>What one hoe stroke of this kind costs (grade, raise, or a paint).</summary>
	public float HoeStrokeStaminaCost( VoxelBrushMode mode ) => mode switch
	{
		VoxelBrushMode.Flatten or VoxelBrushMode.Slope => HoeGradeStaminaCost,
		VoxelBrushMode.Raise => HoeRaiseStaminaCost,
		_ => HoePaintStaminaCost,
	};

	PlayerEquipment _equipment;

	/// <summary>Armor points from worn equipment (<see cref="PlayerEquipment.TotalArmor"/>). Host truth for damage; the owner mirror feeds UI.</summary>
	public float CurrentArmor => (_equipment ??= Components.Get<PlayerEquipment>())?.TotalArmor ?? 0f;

	[Property, Group( "Debug" )] public bool LogVitalsNetworking { get; set; }

	[Property, Group( "Debug" )] public bool LogWhenStaminaReachesFull { get; set; }

	/// <summary>When health is reduced on the host, logs attacker → victim damage and remaining HP.</summary>
	[Property, Group( "Debug" )] public bool LogDamageAppliedToConsole { get; set; } = true;

	/// <summary>
	/// Stamina costs nothing and the bar stays full: the host-wide dev setting (Settings → Dev tools → Stamina drain,
	/// <see cref="DevToolsSettings.InfiniteStamina"/>, synced to every peer), unless a test pawn measures real costs.
	/// </summary>
	public bool InfiniteStamina => !DrainStaminaForTests && DevToolsSettings.InfiniteStamina;

	/// <summary>combat_test pawns: real stamina costs whatever the dev setting says.</summary>
	internal bool DrainStaminaForTests { get; set; }

	/// <summary>
	/// Exhaustion (Mark 2026-11-14 melee spec): once the bar runs empty the pawn cannot start stamina-costing combat
	/// actions (swing, feint, guard) until it has refilled to this much. Movement stays free.
	/// </summary>
	[Property, Group( "Stamina" ), Title( "Exhaustion recovers at" ), Range( 0f, 100f ), Step( 1f )]
	public float ExhaustionRecoverStamina { get; set; } = 20f;

	bool _exhausted;

	/// <summary>The bar ran empty and has not refilled to <see cref="ExhaustionRecoverStamina"/> yet (every peer tracks the synced value).</summary>
	public bool IsExhausted => _exhausted && !InfiniteStamina;

	void TickExhaustion()
	{
		if ( InfiniteStamina )
			_exhausted = false;
		else if ( CurrentStamina <= 0.05f )
			_exhausted = true;
		else if ( CurrentStamina >= Math.Min( ExhaustionRecoverStamina, Math.Max( 1f, CurrentStaminaMax ) ) )
			_exhausted = false;
	}

	/// <summary>Optional spawn root; if unset, the first enabled <see cref="SpawnPoint"/> in this scene is used.</summary>
	[Property, Group( "Death / Respawn" )] public GameObject RespawnPointOverride { get; set; }

	public float CurrentHealth { get; private set; }
	public float CurrentHealthMax { get; private set; }
	public float CurrentStamina { get; private set; }
	public float CurrentStaminaMax { get; private set; }
	public double LastStaminaDrainArmedAtRealtime { get; private set; }
	public float LastStaminaRegenDelayResolvedSeconds { get; private set; }

	/// <summary>Host: stamina regen boost window (Parry Recharge augment) — rate × multiplier, delay gate bypassed.</summary>
	public double StaminaRegenBoostUntil { get; private set; }
	public float StaminaRegenBoostMultiplier { get; private set; } = 1f;

	public void HostBeginStaminaRegenBoost( float seconds, float multiplier )
	{
		if ( seconds <= 0f || multiplier <= 1f )
			return;

		StaminaRegenBoostUntil = Math.Max( StaminaRegenBoostUntil, RealTime.GlobalNow + seconds );
		StaminaRegenBoostMultiplier = Math.Max( 1f, multiplier );
	}

	/// <summary>1× outside the boost window.</summary>
	public float StaminaRegenBoostForAuthority( double now ) =>
		now < StaminaRegenBoostUntil ? Math.Max( 1f, StaminaRegenBoostMultiplier ) : 1f;

	public float LastStaminaDrainAmount { get; private set; }

	/// <summary>Raised when any displayed vital changes (for HUD).</summary>
	public event Action OnVitalsChanged;

	bool _pendingDeathRespawnHost;

	/// <summary>Jump stamina charged for the current airborne cycle; cleared in <see cref="OnControllerLandedForJumpStaminaFromMovement"/> so duplicate jump events do not stack spends.</summary>
	bool _jumpStaminaChargedThisAirborne;

	/// <summary>When <see cref="VitalsAuthority.Instance"/> was not ready in <see cref="OnStart"/>, retry registration so regen ticks see this pawn.</summary>
	bool _pendingAuthorityRegistration;

	int _staminaFullLogCount;
	int _deathCount;

	/// <summary>Host/offline deaths this session (incremented before respawn).</summary>
	public int DeathCount => _deathCount;

	/// <summary>
	/// Short process/network role for vitals-related logs: <c>offline</c>, <c>host</c>, <c>client</c>, <c>proxy</c>, or <c>non-owner</c>.
	/// </summary>
	public static string GetVitalsProcessRoleTag( GameObject pawnRoot )
	{
		if ( pawnRoot is null || !pawnRoot.IsValid() )
			return "unknown";

		if ( pawnRoot.Network is not { Active: true } )
			return "offline";

		if ( pawnRoot.IsProxy )
			return "proxy";

		if ( Networking.IsHost )
			return "host";

		if ( pawnRoot.Network is { IsOwner: true } )
			return "client";

		return "non-owner";
	}

	string VitalsLogPrefix() => $"[PlayerVitals|{GetVitalsProcessRoleTag( GameObject )}]";

	bool IsHostOrOffline =>
		GameObject.Network is not { Active: true } || Networking.IsHost;


	protected override void OnUpdate()
	{
		base.OnUpdate();
		HostFlushPendingVitalsSync();
		if ( _pendingAuthorityRegistration )
		{
			if ( GameObject.Network is { Active: true } && !Networking.IsHost )
				_pendingAuthorityRegistration = false;
			else if ( VitalsAuthority.Instance is { } auth )
			{
				var snap = auth.RegisterAndGetSnapshot( GameObject, MaxHealth, MaxStamina, false );
				if ( snap is { } s )
				{
					ApplyFromAuthorityAndSync( s );
					_pendingAuthorityRegistration = false;
				}
			}
		}

		if ( _pendingDeathRespawnHost )
			TryRunHostDeathRespawn();

		TickDowned();   // bleed-out, revive, carry, give up (PlayerVitals.Downed.cs)
		MaintainInfiniteStaminaDisplay();
		TickExhaustion();
		TickStatusEffects( Time.Delta );
		TickComfort();
		TickWetStatus();
	}

	void MaintainInfiniteStaminaDisplay()
	{
		if ( !InfiniteStamina )
			return;

		var max = Math.Max( 0f, CurrentStaminaMax );
		if ( MathF.Abs( CurrentStamina - max ) <= 0.01f )
			return;

		CurrentStamina = max;
		OnVitalsChanged?.Invoke();
	}

	protected override void OnStart()
	{
		base.OnStart();
		_jumpStaminaChargedThisAirborne = false;

		if ( GameObject.IsProxy && !Networking.IsHost )
			return;

		if ( GameObject.Network is not { Active: true } )
		{
			TryRegisterWithAuthorityOrLocalDefaults();
			return;
		}

		if ( Networking.IsHost )
			TryRegisterWithAuthorityOrLocalDefaults();
		else
			RpcRegisterPlayerDefaults();
	}

	/// <summary>Host / offline: enter <see cref="VitalsAuthority"/> bookkeeping when possible (required for server-side regen). Defers if authority is not enabled yet.</summary>
	void TryRegisterWithAuthorityOrLocalDefaults()
	{
		var auth = VitalsAuthority.Instance;
		if ( auth is not null )
		{
			var snap = auth.RegisterAndGetSnapshot( GameObject, MaxHealth, MaxStamina, false );
			if ( snap is { } s )
			{
				ApplyFromAuthorityAndSync( s );
				_pendingAuthorityRegistration = false;
				return;
			}
		}

		ApplyLocalSnapshot( new VitalsSnapshot( MaxHealth, MaxHealth, MaxStamina, MaxStamina ) );
		_pendingAuthorityRegistration = auth is null;
	}

	/// <summary>
	/// Movement-owned jump rule calls into vitals to spend stamina once per airborne cycle.
	/// Returns true when movement should apply exhausted jump velocity scaling.
	/// </summary>
	public bool OnControllerJumpedForStaminaFromMovement( float jumpStaminaCost, float exhaustedJumpHeightFraction )
	{
		if ( !IsLocalInputOwnedPawn() )
			return false;

		if ( jumpStaminaCost <= 0f )
			return false;

		if ( _jumpStaminaChargedThisAirborne )
			return false;

		if ( !CanAffordStamina( jumpStaminaCost ) )
		{
			if ( exhaustedJumpHeightFraction <= 0f )
				return false;

			_jumpStaminaChargedThisAirborne = true;
			return true;
		}

		_jumpStaminaChargedThisAirborne = true;
		if ( !TrySpendStamina( jumpStaminaCost ) )
			_jumpStaminaChargedThisAirborne = false;
		return false;
	}

	public void OnControllerLandedForJumpStaminaFromMovement( float distance, Vector3 impactVelocity )
	{
		if ( !IsLocalInputOwnedPawn() )
			return;

		_jumpStaminaChargedThisAirborne = false;
	}

	/// <summary>Step the Endurance Assist cost is rounded to (stamina points).</summary>
	public const float EnduranceAssistRoundTo = 0.1f;

	/// <summary>
	/// What a stamina cost (a flat cost, or a per-second drain rate) really takes from this pawn: Endurance Assist (Legs /
	/// Quads passive, Mark 2026-12-23: "stamina consumption reduced 10% (that should work for flat cost and per second,
	/// rounded)") scales it by its <see cref="AugmentDefinition.EffectScale"/> (0.9) and rounds to the nearest
	/// <see cref="EnduranceAssistRoundTo"/> - whole points would round every cost under 5 (sprint 2/s, a 4 point pick swing)
	/// straight back to itself. Called by every spend on the player's own actions (<see cref="HasStaminaFor"/>,
	/// <see cref="TrySpendStamina"/>, sprint / sneak / overweight / rope drains, combat costs); hits that knock stamina out
	/// of the player are not consumption and stay whole. Runs on the owner and on the host, each with its own copy of the
	/// sockets.
	/// </summary>
	public float StaminaCostAfterAugments( float cost )
	{
		if ( cost <= 0f )
			return cost;

		var augments = Components.Get<PlayerAugments>();
		if ( augments is null || !augments.TryGetActiveDefinition( AugmentAbility.EnduranceAssist, out var def ) )
			return cost;

		var scaled = cost * Math.Clamp( def.EffectScale, 0f, 1f );
		return MathF.Round( scaled / EnduranceAssistRoundTo, MidpointRounding.AwayFromZero ) * EnduranceAssistRoundTo;
	}

	/// <summary>True if current stamina can pay <paramref name="cost"/> (cost ≤ 0 always passes; Endurance Assist applied).</summary>
	public bool HasStaminaFor( float cost )
	{
		if ( InfiniteStamina )
			return true;

		if ( cost <= 0f )
			return true;

		return CurrentStamina + 1e-4f >= StaminaCostAfterAugments( cost );
	}

	/// <inheritdoc cref="HasStaminaFor"/>
	public bool CanAffordStamina( float staminaCost ) => HasStaminaFor( staminaCost );

	/// <summary>Local owning client / host (called from <see cref="PlayerMovement"/>).</summary>
	public bool IsLocalInputOwnedPawn()
	{
		if ( GameObject.IsProxy )
			return false;

		if ( GameObject.Network is not { Active: true } n )
			return true;

		// NetworkSpawn can briefly (or, with bad NetworkMode, persistently) leave Owner unset.
		// Match inventory: host may drive; remote clients must not.
		if ( n.Owner is null )
			return Networking.IsHost;

		return n.IsOwner;
	}

	/// <summary>
	/// True when this process may request vitals mutations for this pawn: not a proxy; and either the host, or the owning client.
	/// </summary>
	public bool MayIssueVitalsDelta()
	{
		if ( GameObject.IsProxy )
			return false;

		if ( GameObject.Network is { Active: true } n && !Networking.IsHost && !n.IsOwner )
			return false;

		return true;
	}

	/// <summary>
	/// Owner / host path: spends stamina through <see cref="RequestVitalsDelta"/> if affordable. Fails closed when the host authority rejects the spend.
	/// </summary>
	/// <returns>False if not allowed on this machine, unaffordable, or authority rejected the drain.</returns>
	public bool TrySpendStamina( float staminaCost )
	{
		if ( staminaCost <= 0f )
			return true;

		if ( InfiniteStamina )
			return true;

		if ( !CanAffordStamina( staminaCost ) )
			return false;

		if ( !MayIssueVitalsDelta() )
			return false;

		// Endurance Assist: the spend is the reduced cost (CanAffordStamina above already checked against it).
		staminaCost = StaminaCostAfterAugments( staminaCost );

		float? authorityStaminaBeforeSpend = null;
		if ( GameObject.Network is { Active: true } && !GameObject.IsProxy )
		{
			var sprintDebt = Components.Get<PlayerMovement>()?.PeekPendingSprintStaminaDebt() ?? 0f;
			authorityStaminaBeforeSpend = CurrentStamina + sprintDebt;
		}

		return RequestVitalsDelta( 0f, -staminaCost, mergePendingSprintDebt: true, clientAuthorityStaminaBeforeSpend: authorityStaminaBeforeSpend );
	}

	/// <summary>
	/// Owner-only: reduces displayed stamina during sprint without contacting the host. Next <see cref="ApplyLocalSnapshot"/> / authority sync replaces this with truth.
	/// </summary>
	public void ApplyLocalStaminaSprintPreviewSpend( float decrease )
	{
		if ( InfiniteStamina || decrease <= 0f || !IsLocalInputOwnedPawn() )
			return;

		CurrentStamina = Math.Max( 0f, CurrentStamina - decrease );
		TickExhaustion();
		OnVitalsChanged?.Invoke();
	}

	/// <summary>Owner-only: undo preview if the host rejected the sprint reconciliation delta.</summary>
	public void RestoreLocalStaminaAfterFailedSprintSpend( float restoreAmount )
	{
		if ( restoreAmount <= 0f || !IsLocalInputOwnedPawn() )
			return;

		CurrentStamina = Math.Min( CurrentStaminaMax, CurrentStamina + restoreAmount );
		OnVitalsChanged?.Invoke();
	}

	public static void ClearJumpInputIfPressed( string jumpInputAction )
	{
		var configured = jumpInputAction?.Trim();
		if ( !string.IsNullOrWhiteSpace( configured ) )
			ClearSpecificInputAction( configured );

		// Keep jump gating resilient to action-name case drift in scene/prefab data.
		ClearSpecificInputAction( "jump" );
		ClearSpecificInputAction( "Jump" );
	}

	static bool ClearSpecificInputAction( string action )
	{
		if ( string.IsNullOrWhiteSpace( action ) )
			return false;

		if ( !GameInput.Pressed( action ) && !GameInput.Down( action ) )
			return false;

		GameInput.Suppress( action );
		GameInput.Release( action );
		return true;
	}

	/// <summary>True when current stamina is at or below the provided exhausted threshold.</summary>
	public bool IsStaminaExhausted( float exhaustedStaminaEpsilon ) =>
		!InfiniteStamina && CurrentStamina <= Math.Max( 0f, exhaustedStaminaEpsilon );

	/// <summary>
	/// Host authority asks vitals for per-pawn stamina regen delay so lookup stays tied to this owning vitals root.
	/// Negative vitals and movement overrides mean "use authority default".
	/// </summary>
	public float ResolveStaminaRegenDelayForAuthority( float authorityDefaultSeconds )
	{
		if ( StaminaRegenDelayOverrideSeconds >= 0f )
			return StaminaRegenDelayOverrideSeconds;

		var movement = Components.Get<PlayerMovement>();
		if ( movement is not null && movement.StaminaRegenDelayOverrideSeconds >= 0f )
			return movement.StaminaRegenDelayOverrideSeconds;
		return authorityDefaultSeconds;
	}

	/// <summary>
	/// Host-only tracking of the last stamina-consuming event that armed regen delay.
	/// </summary>
	public void RecordStaminaDrainForAuthority( float drainAmount, float resolvedDelaySeconds )
	{
		LastStaminaDrainAmount = Math.Max( 0f, drainAmount );
		LastStaminaRegenDelayResolvedSeconds = Math.Max( 0f, resolvedDelaySeconds );
		LastStaminaDrainArmedAtRealtime = RealTime.GlobalNow;
	}

	/// <summary>Host-synced: no damage reaches this pawn while an event says so (the hub's arena cameraman).</summary>
	[Sync( SyncFlags.FromHost )]
	public bool EventInvulnerable { get; private set; }

	public void HostSetEventInvulnerable( bool on )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;
		EventInvulnerable = on;
	}

	/// <summary>
	/// Host-synced dev godmode (<c>god</c> / <c>player_god</c>, <see cref="DevPlayerControls.SetGodMode"/>): nothing lowers
	/// this pawn's health — hits are dropped in <see cref="ApplyDamageAfterArmor"/>, every other loss (falls, hazards,
	/// status ticks) in <see cref="VitalsAuthority.TryApplyDeltas"/>. Stamina is untouched (<c>stamina_infinite</c>).
	/// Not saved: off again on the next session.
	/// </summary>
	[Sync( SyncFlags.FromHost )]
	public bool DevGodMode { get; private set; }

	/// <summary>
	/// Nothing lowers this pawn's health: its own godmode, or the host-wide Dev tools "Infinite health"
	/// (<see cref="DevToolsSettings.InfiniteHealth"/>). The host's damage paths read this, not <see cref="DevGodMode"/>.
	/// </summary>
	public bool NoHealthLoss => DevGodMode || DevToolsSettings.InfiniteHealth;

	public void HostSetDevGodMode( bool on )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;
		DevGodMode = on;
	}

	/// <summary>
	/// Host / offline: physical damage through <see cref="ArmorMitigation"/> with the pawn's worn armor, then health.
	/// Networked clients should not hit this for real hits. World hazards that bypass armor use
	/// <see cref="VitalsAuthority.TryApplyDeltas"/> directly.
	/// </summary>
	/// <returns>Damage removed from health (after armor).</returns>
	public float ApplyDamageAfterArmor( float incoming, Component attacker )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return 0f;

		var armor = CurrentArmor;
		var afterArmor = ArmorMitigation.Apply( incoming, armor );
		if ( LogDamageAppliedToConsole && armor > 0f && incoming > 1e-4f )
			Log.Info( $"[Armor] {GameObject.Name}: {incoming:0.#} incoming → {afterArmor:0.#} through {armor:0.#} armor" );

		// An event made this pawn untouchable (the hub's arena cameraman).
		if ( EventInvulnerable || NoHealthLoss )
			return 0f;

		// Armor Plating augment: a chance to shrug off the whole hit, then its cooldown.
		if ( Components.Get<PlayerAugments>() is { } plating && plating.HostTryArmorPlatingBlock() )
			return 0f;

		// Arc Shield augment: a dome around this pawn soaks blows from outside it (PlayerAugments.Support.cs).
		if ( PlayerAugments.HostShieldAbsorbs( GameObject, attacker, afterArmor ) )
			return 0f;

		// Any hit taken (arrow, animal, a blade past the guard) breaks a raised guard - it needs a fresh press (PlayerCombat.Block).
		Components.Get<PlayerCombat>()?.HostBreakGuard();

		var auth = VitalsAuthority.Instance;
		if ( auth is not null )
		{
			auth.TryApplyDeltas( GameObject, -afterArmor, 0f, this, damageSource: attacker );
			if ( afterArmor > 0f )
			{
				NotifyMovementDamaged( afterArmor );
				NotifyTamesOwnerHit( attacker );
			}
			return afterArmor;
		}

		var newHealth = Math.Max( 0f, CurrentHealth - afterArmor );
		ApplyLocalSnapshot( new VitalsSnapshot( newHealth, CurrentHealthMax, CurrentStamina, CurrentStaminaMax ) );
		LogDamageApplied( attacker, afterArmor, CurrentHealth, CurrentHealthMax );
		if ( afterArmor > 0f )
		{
			NotifyMovementDamaged( afterArmor );
			NotifyTamesOwnerHit( attacker );
		}
		return afterArmor;
	}

	/// <summary>
	/// Host: a creature hurt this pawn - its following tames turn on it (Mark 2026-12-23: "Can you check the taming ability? We
	/// may need to develop it"; fighting for the owner is part of the default next step, AnimalBrain.Companion.cs).
	/// </summary>
	void NotifyTamesOwnerHit( Component attacker )
	{
		if ( attacker is null || !attacker.IsValid() )
			return;
		AnimalBrain.HostNotifyPlayerHit( GameObject, attacker );
	}

	/// <summary>Host: a hit landed — the grapple rope takes it, and a sleeper is knocked out of bed.</summary>
	void NotifyMovementDamaged( float damage )
	{
		var movement = Components.Get<PlayerMovement>();
		if ( movement is null )
			return;

		movement.NotifyGrappleDamaged( damage );
		movement.HostLeaveBed();
	}

	/// <summary>Owner / host: ask host to change health / stamina by delta (e.g. stamina drain). Combat damage uses <see cref="ApplyDamageAfterArmor"/> on the host.</summary>
	/// <param name="mergePendingSprintDebt">When true and <paramref name="staminaDelta"/> is negative, unsynced sprint preview debt from <see cref="PlayerMovement"/> is folded into this spend once (host via <see cref="VitalsAuthority.TryApplyDeltas"/>, owner client before Rpc). Use false for sprint flush deltas that already carry the full debt.</param>
	/// <returns>False when this process may not issue the request, or the host authority rejected the mutation.</returns>
	public bool RequestVitalsDelta( float healthDelta, float staminaDelta, bool mergePendingSprintDebt = true, float? clientAuthorityStaminaBeforeSpend = null )
	{
		if ( !MayIssueVitalsDelta() )
			return false;

		if ( InfiniteStamina && staminaDelta < 0f )
			return true;

		if ( mergePendingSprintDebt && staminaDelta < 0f && !Networking.IsHost && GameObject.Network is { Active: true }
		     && Components.Get<PlayerMovement>() is { } pmPre )
		{
			var extraDebt = pmPre.TakePendingSprintStaminaDebt();
			if ( extraDebt > 1e-6f )
			{
				staminaDelta -= extraDebt;
				LogVitalsNetwork( $"client merged sprint preview debt −{extraDebt:0.###} before Rpc (Δst={staminaDelta:0.###})" );
			}
		}

		if ( GameObject.Network is not { Active: true } )
		{
			if ( VitalsAuthority.Instance is not null && VitalsAuthority.Instance.TryApplyDeltas( GameObject, healthDelta, staminaDelta, this, mergePendingSprintDebtForNegativeStamina: mergePendingSprintDebt, clientAuthorityStaminaBeforeSpend: clientAuthorityStaminaBeforeSpend ) )
			{
				LogVitalsNetwork( $"offline authority TryApplyDeltas Δhp={healthDelta:0.####} Δst={staminaDelta:0.####} → HP={CurrentHealth:0.#}/{CurrentHealthMax:0.#} ST={CurrentStamina:0.#}/{CurrentStaminaMax:0.#}" );
				return true;
			}

			var hMax = Math.Max( 1f, CurrentHealthMax );
			var sMax = Math.Max( 0f, CurrentStaminaMax );
			ApplyLocalSnapshot( new VitalsSnapshot(
				Math.Clamp( CurrentHealth + healthDelta, 0f, hMax ),
				hMax,
				Math.Clamp( CurrentStamina + staminaDelta, 0f, sMax ),
				sMax ) );
			return true;
		}

		if ( Networking.IsHost )
		{
			if ( VitalsAuthority.Instance is not null )
			{
				if ( VitalsAuthority.Instance.TryApplyDeltas( GameObject, healthDelta, staminaDelta, this, mergePendingSprintDebtForNegativeStamina: mergePendingSprintDebt, clientAuthorityStaminaBeforeSpend: clientAuthorityStaminaBeforeSpend ) )
				{
					LogVitalsNetwork( $"host TryApplyDeltas Δhp={healthDelta:0.####} Δst={staminaDelta:0.####} → HP={CurrentHealth:0.#}/{CurrentHealthMax:0.#} ST={CurrentStamina:0.#}/{CurrentStaminaMax:0.#}" );
					return true;
				}

				Log.Warning( $"{VitalsLogPrefix()} {GameObject.Name}: host TryApplyDeltas rejected (see VitalsAuthority)." );
				return false;
			}

			var hMax = Math.Max( 1f, CurrentHealthMax );
			var sMax = Math.Max( 0f, CurrentStaminaMax );
			ApplyLocalSnapshot( new VitalsSnapshot(
				Math.Clamp( CurrentHealth + healthDelta, 0f, hMax ),
				hMax,
				Math.Clamp( CurrentStamina + staminaDelta, 0f, sMax ),
				sMax ) );
			LogVitalsNetwork( $"host local fallback (no VitalsAuthority) Δhp={healthDelta:0.####} → HP={CurrentHealth:0.#}/{CurrentHealthMax:0.#}" );
			if ( GameObject.Network is { Active: true } net0 && net0.Owner is { } own
			     && !ConnectionIdentity.SameClient( own, Connection.Local ) && CurrentHealth > 0.001f )
				RpcVitalsSync( CurrentHealth, CurrentHealthMax, CurrentStamina, CurrentStaminaMax );
			return true;
		}

		LogVitalsNetwork( $"RpcRequestVitalsDelta → host Δhp={healthDelta:0.####} Δst={staminaDelta:0.####} authoritySt={( clientAuthorityStaminaBeforeSpend is { } ca ? $"{ca:0.####}" : "—" )}" );
		RpcRequestVitalsDelta( healthDelta, staminaDelta, clientAuthorityStaminaBeforeSpend ?? float.NaN );
		return true;
	}

	/// <summary>Called by <see cref="VitalsAuthority"/> on the host after mutating server state.</summary>
	public void ApplyFromAuthorityAndSync( VitalsSnapshot snap )
	{
		// Respawn is handled explicitly after lethal authority deltas — never push 0 HP to the owner first. A downed pawn's
		// 0 is real and lasts (PlayerVitals.Downed.cs), so it is sent.
		ApplyLocalSnapshot( LessUnsyncedStaminaPreview( snap ), allowDeathRespawn: false );
		if ( GameObject.Network is { Active: true } net1 && Networking.IsHost && net1.Owner is { } own
		     && !ConnectionIdentity.SameClient( own, Connection.Local ) && (CurrentHealth > 0.001f || IsDowned) )
			HostSendVitalsToOwner( force: false );
	}

	/// <summary>Regen sends to the owner at most this often; damage, drains, a full bar and a new cap go at once.</summary>
	const double RegenSyncSeconds = 0.05;

	float _sentHealth = float.NaN, _sentHealthMax, _sentStamina, _sentStaminaMax;
	double _sentVitalsAt;
	bool _vitalsSyncPending;

	/// <summary>
	/// Host -> owner pools (2026-12-24 network pass): VitalsAuthority applies regen every host frame, and each one was a
	/// reliable RpcVitalsSync to that player (60-144 a second while a bar refills). A rise is now sent at most 20 times a
	/// second (the last one flushed from OnUpdate); a fall, a cap change or a full / empty bar is sent straight away.
	/// </summary>
	void HostSendVitalsToOwner( bool force )
	{
		var urgent = force || float.IsNaN( _sentHealth )
		             || CurrentHealth < _sentHealth - 1e-3f || CurrentStamina < _sentStamina - 1e-3f
		             || MathF.Abs( CurrentHealthMax - _sentHealthMax ) > 1e-3f || MathF.Abs( CurrentStaminaMax - _sentStaminaMax ) > 1e-3f
		             || (CurrentStamina >= CurrentStaminaMax - 1e-3f && _sentStamina < _sentStaminaMax - 1e-3f)
		             || (CurrentHealth >= CurrentHealthMax - 1e-3f && _sentHealth < _sentHealthMax - 1e-3f);
		if ( !urgent && Time.NowDouble - _sentVitalsAt < RegenSyncSeconds )
		{
			_vitalsSyncPending = true;
			return;
		}

		_vitalsSyncPending = false;
		_sentVitalsAt = Time.NowDouble;
		_sentHealth = CurrentHealth;
		_sentHealthMax = CurrentHealthMax;
		_sentStamina = CurrentStamina;
		_sentStaminaMax = CurrentStaminaMax;
		RpcVitalsSync( CurrentHealth, CurrentHealthMax, CurrentStamina, CurrentStaminaMax );
	}

	/// <summary>Host, OnUpdate: a regen value held back by <see cref="HostSendVitalsToOwner"/> goes once its gap is up.</summary>
	void HostFlushPendingVitalsSync()
	{
		if ( !_vitalsSyncPending || Time.NowDouble - _sentVitalsAt < RegenSyncSeconds )
			return;
		if ( GameObject.Network is { Active: true } net && Networking.IsHost && net.Owner is { } own
		     && !ConnectionIdentity.SameClient( own, Connection.Local ) && (CurrentHealth > 0.001f || IsDowned) )
			HostSendVitalsToOwner( force: true );
		else
			_vitalsSyncPending = false;
	}

	/// <summary>
	/// Host/offline: the one place pool caps are assembled — base + active food bonus, scaled by
	/// status-effect multipliers (rested). Food and status changes both end here. Clamps current
	/// HP/stamina into the new caps.
	/// </summary>
	public void HostRecalculatePoolMaxes()
	{
		if ( !IsHostOrOffline )
			return;

		var foodHp = 0f;
		var foodSt = 0f;
		Components.Get<PlayerFood>()?.GetActiveFoodCapBonus( out foodHp, out foodSt );

		HostApplyPoolMaxes(
			( MaxHealth + foodHp ) * StatusMaxHealthMultiplier,
			( MaxStamina + foodSt ) * StatusMaxStaminaMultiplier );
	}

	void HostApplyPoolMaxes( float healthMax, float staminaMax )
	{
		if ( !IsHostOrOffline )
			return;

		healthMax = Math.Max( 1f, healthMax );
		staminaMax = Math.Max( 0f, staminaMax );

		if ( VitalsAuthority.Instance is { } auth )
		{
			var snap = auth.RegisterAndGetSnapshot( GameObject, healthMax, staminaMax, forceFullPoolsAndResetRegenClocks: false );
			if ( snap is { } s )
			{
				ApplyFromAuthorityAndSync( s );
				return;
			}
		}

		ApplyLocalSnapshot( new VitalsSnapshot(
			Math.Clamp( CurrentHealth, 0f, healthMax ),
			healthMax,
			Math.Clamp( CurrentStamina, 0f, staminaMax ),
			staminaMax ), allowDeathRespawn: false );

		if ( GameObject.Network is { Active: true } && Networking.IsHost )
			RpcVitalsSync( CurrentHealth, CurrentHealthMax, CurrentStamina, CurrentStaminaMax );
	}

	void ApplyLocalSnapshot( VitalsSnapshot s, bool allowDeathRespawn = true )
	{
		var wasAlive = CurrentHealth > 0.001f;
		var previousStamina = CurrentStamina;
		var previousStaminaMax = CurrentStaminaMax;
		CurrentHealth = s.Health;
		CurrentHealthMax = s.HealthMax;
		CurrentStamina = s.Stamina;
		CurrentStaminaMax = s.StaminaMax;
		// Latch exhaustion the moment the bar hits empty: with no regen delay (2026-12-14) the host refills it before the
		// next OnUpdate sample, so an emptied bar was never seen as empty and the pawn never became exhausted.
		TickExhaustion();
		LogStaminaFullTransition( previousStamina, previousStaminaMax );
		OnVitalsChanged?.Invoke();

		if ( IsHostOrOffline && ( GameObject.Network is not { Active: true } || Networking.IsHost ) )
			VitalsAuthority.Instance?.EnsureRecordFromVitalsIfMissing( GameObject, this );

		if ( allowDeathRespawn && wasAlive && CurrentHealth <= 0.001f && IsHostOrOffline )
			HostExecuteDeathRespawnIfDead();
	}

	/// <summary>Host-only: teleport + refill pools; replicated to every machine.</summary>
	public void HostExecuteDeathRespawnIfDead()
	{
		if ( !IsHostOrOffline || CurrentHealth > 0.001f )
			return;

		// Arena deaths keep loot, skip normal respawn, and turn the pawn into a ghost spectator
		// until the battle ends (ArenaSession restores pools + position afterwards).
		if ( ArenaSession.HostTryInterceptDeath( this ) )
			return;

		_deathCount++;
		if ( LogDamageAppliedToConsole )
			Log.Info( $"[Death] {GameObject.Name} died (death #{_deathCount})" );

		// Out of the downed state for good: no more bleed-out, revive or carry, on either side of a carry (PlayerVitals.Downed.cs).
		HostClearDownedState();
		HostDropCarried();

		_pendingDeathRespawnHost = false;
		// Clearing the stack ends a snare too: it does not follow you to the spawn point, and neither does a vehicle seat or the bed you lay in.
		HostClearStatusEffects();
		Vehicle.HostEjectIfSeated( GameObject );
		Components.Get<PlayerMovement>()?.HostLeaveBed( placeBeside: false );

		// Death loot: droppable resources leave the pawn here, at the death spot (equipment stays).
		DeathLootBag.HostSpawnForDeath( GameObject );

		// The body stays where it fell, limp, for a minute (Mark 2026-12-28: "Players dont ragdoll when they die"):
		// a copy of the pawn's look on its own ragdoll (PlayerCorpse.cs), before the pawn is moved to its spawn below.
		PlayerCorpse.HostSpawnFor( this );

		// The death screen on the owner's machine (PlayerVitals.DeathScreen.cs); the pawn is moved below, behind it.
		RpcOwnerShowDeathScreen( HostDeathCause() );

		var hasSpawn = TryResolveSpawnTransform( out var spawnPos, out var spawnRot );
		if ( !hasSpawn )
			Log.Warning( $"{VitalsLogPrefix()} {GameObject.Name}: no claimed bed, SpawnPoint or RespawnPointOverride — respawn position unchanged." );

		// Client-owned pawns are simulated by the owner — host proxy transforms do not stick.
		var hostSimulatesTransform = GameObject.Network is not { Active: true } || !GameObject.IsProxy;
		if ( hasSpawn && hostSimulatesTransform )
			ApplyRespawnTransform( spawnPos, spawnRot );

		var auth = VitalsAuthority.Instance;
		VitalsSnapshot snap;
		if ( auth is not null )
		{
			var restored = auth.RegisterAndGetSnapshot( GameObject, MaxHealth, MaxStamina, forceFullPoolsAndResetRegenClocks: true );
			snap = restored ?? new VitalsSnapshot( MaxHealth, MaxHealth, MaxStamina, MaxStamina );
		}
		else
			snap = new VitalsSnapshot( MaxHealth, MaxHealth, MaxStamina, MaxStamina );

		ApplyLocalSnapshot( snap, allowDeathRespawn: false );

		if ( GameObject.Network is { Active: true } net )
		{
			var pos = hasSpawn ? spawnPos : GameObject.WorldPosition;
			var rot = hasSpawn ? spawnRot : GameObject.WorldRotation;
			RpcBroadcastDeathRespawn( pos, rot, snap.Health, snap.HealthMax, snap.Stamina, snap.StaminaMax );

			if ( net.Owner is { } owner && !ConnectionIdentity.SameClient( owner, Connection.Local ) )
				RpcOwnerDeathRespawnTransform( pos, rot );
		}

		_jumpStaminaChargedThisAirborne = false;

		if ( LogVitalsNetworking )
		{
			var logPos = hasSpawn ? spawnPos : GameObject.WorldPosition;
			Log.Info( $"{VitalsLogPrefix()} Death → respawn for {GameObject.Name} at {logPos} (HP/ST restored)." );
		}
	}

	/// <summary>
	/// Host-only, arena match end: teleport back to the pre-match spot with full pools on every
	/// machine. Same replication contract as the death respawn (broadcast + owner transform snap).
	/// </summary>
	public void HostArenaRestoreAndTeleport( Vector3 worldPosition, Rotation worldRotation )
	{
		if ( !IsHostOrOffline )
			return;

		var hostSimulatesTransform = GameObject.Network is not { Active: true } || !GameObject.IsProxy;
		if ( hostSimulatesTransform )
			ApplyRespawnTransform( worldPosition, worldRotation );

		var auth = VitalsAuthority.Instance;
		VitalsSnapshot snap;
		if ( auth is not null )
		{
			var restored = auth.RegisterAndGetSnapshot( GameObject, MaxHealth, MaxStamina, forceFullPoolsAndResetRegenClocks: true );
			snap = restored ?? new VitalsSnapshot( MaxHealth, MaxHealth, MaxStamina, MaxStamina );
		}
		else
			snap = new VitalsSnapshot( MaxHealth, MaxHealth, MaxStamina, MaxStamina );

		ApplyLocalSnapshot( snap, allowDeathRespawn: false );

		if ( GameObject.Network is { Active: true } net )
		{
			RpcBroadcastDeathRespawn( worldPosition, worldRotation, snap.Health, snap.HealthMax, snap.Stamina, snap.StaminaMax );
			if ( net.Owner is { } owner && !ConnectionIdentity.SameClient( owner, Connection.Local ) )
				RpcOwnerDeathRespawnTransform( worldPosition, worldRotation );
		}

		if ( LogVitalsNetworking )
			Log.Info( $"{VitalsLogPrefix()} Arena restore for {GameObject.Name} at {worldPosition} (HP/ST full)." );
	}

	/// <summary>
	/// Host dev respawn (Settings → Dev tools → Players, <see cref="DevPlayerControls"/>): back to the claimed bed or
	/// the scene spawn with full pools and no status effects, as a death would — but it is not a death: no loot bag,
	/// no death count. False on a client or when there is no spawn to go to.
	/// </summary>
	public bool HostDevRespawn()
	{
		if ( !IsHostOrOffline )
			return false;

		if ( !TryResolveSpawnTransform( out var spawnPos, out var spawnRot ) )
		{
			Log.Warning( $"{VitalsLogPrefix()} {GameObject.Name}: dev respawn — no claimed bed, SpawnPoint or RespawnPointOverride." );
			return false;
		}

		_pendingDeathRespawnHost = false;
		HostClearStatusEffects();
		var movement = Components.Get<PlayerMovement>();
		movement?.DetachGrappleForWorldTeleport();
		Vehicle.HostEjectIfSeated( GameObject );
		movement?.HostLeaveBed( placeBeside: false );

		HostArenaRestoreAndTeleport( spawnPos, spawnRot );
		_jumpStaminaChargedThisAirborne = false;
		return true;
	}

	/// <summary>Host/offline: one-line damage log (attacker → victim, rounded damage, HP left).</summary>
	internal void LogDamageApplied( Component damageSource, float damageDealt, float healthRemaining, float healthMax )
	{
		if ( !LogDamageAppliedToConsole || damageDealt <= 1e-4f )
			return;

		var sourceName = damageSource is not null && damageSource.GameObject.IsValid()
			? damageSource.GameObject.Name
			: "world";
		var amount = MathF.Round( damageDealt, MidpointRounding.AwayFromZero );
		Log.Info( $"[Damage] {sourceName} dealt {amount:0} damage to {GameObject.Name} → {healthRemaining:0}/{healthMax:0} HP" );
	}

	void TryRunHostDeathRespawn()
	{
		if ( !_pendingDeathRespawnHost )
			return;

		_pendingDeathRespawnHost = false;
		HostExecuteDeathRespawnIfDead();
	}

	GameObject ResolveRespawnRoot()
	{
		if ( RespawnPointOverride.IsValid() )
			return RespawnPointOverride;

		if ( GameObject.Scene.IsValid() )
		{
			foreach ( var sp in GameObject.Scene.GetAllComponents<SpawnPoint>() )
			{
				if ( sp is null || !sp.GameObject.IsValid() )
					continue;
				return sp.GameObject;
			}
		}

		return null;
	}

	/// <summary>
	/// Spawn transform: standing beside the pawn's claimed <see cref="BuildBed"/> while it stands (on the mattress
	/// when no side has room), else where its pod first landed (main.scene), else the scene spawn — never the pawn itself (host cannot move client-owned proxies).
	/// </summary>
	public bool TryResolveSpawnTransform( out Vector3 position, out Rotation rotation )
	{
		position = GameObject.WorldPosition;
		rotation = GameObject.WorldRotation;

		if ( BuildBed.TryFindClaimedBy( GameObject, out var bed ) )
		{
			bed.GetRespawnTransform( out position, out rotation );
			return true;
		}

		// main.scene: where this player's pod first set them down (Mark 2026-12-14: "where the pod first landed or bed if you have one").
		if ( WorldPlayerSpawn.TryGetLanding( GameObject, out position, out rotation ) )
			return true;

		var spawnGo = ResolveRespawnRoot();
		if ( spawnGo is null || !spawnGo.IsValid() )
			return false;

		position = spawnGo.WorldPosition;
		rotation = spawnGo.WorldRotation;
		return true;
	}

	void ApplyRespawnTransform( Vector3 worldPosition, Rotation worldRotation )
	{
		if ( !GameObject.IsValid() )
			return;

		GameObject.WorldPosition = worldPosition;
		GameObject.WorldRotation = worldRotation;
		Transform.ClearInterpolation();
		if ( GameObject.Network is { Active: true } )
			Network.ClearInterpolation();

		var rb = GameObject.Components.Get<Rigidbody>();
		if ( rb is not null )
		{
			rb.Velocity = Vector3.Zero;
			rb.AngularVelocity = Vector3.Zero;
		}

		// The controller keeps walking toward its last wish while its input is off (the death screen holds it off), so the
		// pawn walked off on its own from the bed it respawned at (Mark 2026-12-28: "John spawns in on his bed already
		// walking, check into that").
		if ( GameObject.Components.Get<PlayerController>() is { IsValid: true } controller )
			controller.WishVelocity = Vector3.Zero;
	}

	/// <summary>Owner client: authoritative transform snap (position is owner-simulated).</summary>
	[Rpc.Owner]
	public void RpcOwnerDeathRespawnTransform( Vector3 worldPosition, Rotation worldRotation )
	{
		ApplyRespawnTransform( worldPosition, worldRotation );
		LogVitalsNetwork( $"Rpc.Owner death respawn transform @ {worldPosition}" );
	}

	/// <summary>Host → all machines (including owner): teleport + full pools after death.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void RpcBroadcastDeathRespawn( Vector3 worldPosition, Rotation worldRotation, float health, float healthMax, float stamina, float staminaMax )
	{
		ApplyDeathRespawnLocal( worldPosition, worldRotation, health, healthMax, stamina, staminaMax );
	}

	void ApplyDeathRespawnLocal( Vector3 worldPosition, Rotation worldRotation, float health, float healthMax, float stamina, float staminaMax )
	{
		if ( !GameObject.IsValid() )
			return;

		// A limp body stands up before the teleport: its root follows the pelvis, which stays where it fell.
		Components.Get<PlayerAnimation>()?.EndRagdollForRespawn();
		// Died on a carrier's shoulder: off it before the teleport (PlayerMovement.Downed.cs).
		Components.Get<PlayerMovement>()?.EndCarriedForRespawn();
		ApplyRespawnTransform( worldPosition, worldRotation );
		ApplyLocalSnapshot( new VitalsSnapshot( health, healthMax, stamina, staminaMax ), allowDeathRespawn: false );
		LogVitalsNetwork( $"death respawn applied @ {worldPosition} HP={health:0.#}/{healthMax:0.#}" );
	}

	/// <summary>
	/// Owner → host, once at start: register this pawn. The caps are the host's own (base + food + status,
	/// <see cref="HostRecalculatePoolMaxes"/>), never the owner's base values: a registration that lands after the host put
	/// back a saved character (fed, rested) must not clamp its pools to the bare base.
	/// </summary>
	[Rpc.Host]
	public void RpcRegisterPlayerDefaults()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true } netRpcReg && netRpcReg.Owner is { } owner && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		if ( VitalsAuthority.Instance is null )
			return;
		HostRecalculatePoolMaxes();
	}

	/// <summary>
	/// Host / offline: health and stamina as the player's saved character had them (<see cref="PlayerCharacterState"/>, when
	/// the pawn spawns, after its food and status effects so the caps are right). Health stays at least 1.
	/// </summary>
	public void HostRestorePools( float health, float stamina )
	{
		if ( !IsHostOrOffline )
			return;

		if ( VitalsAuthority.Instance is { } auth && auth.HostSetPools( this, health, stamina ) )
			return;

		var hMax = Math.Max( 1f, CurrentHealthMax );
		var sMax = Math.Max( 0f, CurrentStaminaMax );
		ApplyLocalSnapshot( new VitalsSnapshot( Math.Clamp( health, Math.Min( 1f, hMax ), hMax ), hMax, Math.Clamp( stamina, 0f, sMax ), sMax ), allowDeathRespawn: false );
		if ( GameObject.Network is { Active: true } && Networking.IsHost )
			RpcVitalsSync( CurrentHealth, CurrentHealthMax, CurrentStamina, CurrentStaminaMax );
	}

	[Rpc.Host]
	public void RpcRequestVitalsDelta( float healthDelta, float staminaDelta, float clientAuthorityStaminaBeforeSpend )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		var baselineHint = float.IsNaN( clientAuthorityStaminaBeforeSpend ) ? null : (float?)clientAuthorityStaminaBeforeSpend;

		if ( VitalsAuthority.Instance is not null )
		{
			if ( VitalsAuthority.Instance.TryApplyDeltas( GameObject, healthDelta, staminaDelta, this, mergePendingSprintDebtForNegativeStamina: false, clientAuthorityStaminaBeforeSpend: baselineHint ) )
				LogVitalsNetwork( $"Rpc.Host applied Δhp={healthDelta:0.####} Δst={staminaDelta:0.####} → HP={CurrentHealth:0.#}/{CurrentHealthMax:0.#} ST={CurrentStamina:0.#}/{CurrentStaminaMax:0.#}" );
			else
				Log.Warning( $"{VitalsLogPrefix()} {GameObject.Name}: Rpc.Host TryApplyDeltas rejected." );
			return;
		}

		var hMaxRpc = Math.Max( 1f, CurrentHealthMax );
		var sMaxRpc = Math.Max( 0f, CurrentStaminaMax );
		ApplyLocalSnapshot( new VitalsSnapshot(
			Math.Clamp( CurrentHealth + healthDelta, 0f, hMaxRpc ),
			hMaxRpc,
			Math.Clamp( CurrentStamina + staminaDelta, 0f, sMaxRpc ),
			sMaxRpc ) );
		LogVitalsNetwork( $"Rpc.Host local fallback (no VitalsAuthority) Δhp={healthDelta:0.####} → HP={CurrentHealth:0.#}/{CurrentHealthMax:0.#}" );
		if ( GameObject.Network is { Active: true } n && n.Owner is { } own
		     && !ConnectionIdentity.SameClient( own, Connection.Local ) && CurrentHealth > 0.001f )
			RpcVitalsSync( CurrentHealth, CurrentHealthMax, CurrentStamina, CurrentStaminaMax );
	}

	[Rpc.Owner]
	public void RpcVitalsSync( float health, float healthMax, float stamina, float staminaMax )
	{
		LogVitalsNetwork( $"Rpc.Owner sync HP={health:0.#}/{healthMax:0.#} ST={stamina:0.#}/{staminaMax:0.#}" );
		ApplyLocalSnapshot( LessUnsyncedStaminaPreview( new VitalsSnapshot( health, healthMax, stamina, staminaMax ) ), allowDeathRespawn: false );
	}

	/// <summary>
	/// An authority snapshot on the pawn's own machine, less the sprint / sneak / overweight drain the owner has shown but not
	/// sent yet (<see cref="PlayerMovement.PeekPendingSprintStaminaDebt"/>). Mark 2026-12-28: "Stamina drain is barely working
	/// when i sprint" - every host snapshot (health regen ticks every frame after a hit, a hit, food) put the host's
	/// undrained bar back on screen, and the drain built up past the host's bar was refused whole on release, so a sprint
	/// often cost nothing. The host's number for a remote pawn is never touched (that pawn's debt lives on its owner).
	/// </summary>
	VitalsSnapshot LessUnsyncedStaminaPreview( VitalsSnapshot snap )
	{
		if ( InfiniteStamina || !IsLocalInputOwnedPawn() )
			return snap;

		var debt = Components.Get<PlayerMovement>()?.PeekPendingSprintStaminaDebt() ?? 0f;
		return debt > 1e-6f ? snap with { Stamina = Math.Max( 0f, snap.Stamina - debt ) } : snap;
	}

	void LogVitalsNetwork( string message )
	{
		if ( !LogVitalsNetworking )
			return;

		var net = GameObject.Network is { Active: true } na ? $"net owner={ConnectionIdentity.Format( na.Owner )}" : "offline";
		Log.Info( $"{VitalsLogPrefix()} {GameObject.Name} ({net}): {message}" );
	}

	void LogStaminaFullTransition( float previousStamina, float previousStaminaMax )
	{
		if ( !LogWhenStaminaReachesFull )
			return;

		var previousMax = Math.Max( 0f, previousStaminaMax );
		var currentMax = Math.Max( 0f, CurrentStaminaMax );
		if ( previousMax <= 1e-4f || currentMax <= 1e-4f )
			return;

		if ( previousStamina >= previousMax - 1e-4f )
			return;

		if ( CurrentStamina < currentMax - 1e-4f )
			return;

		_staminaFullLogCount++;
		Log.Info( $"[PlayerVitals|{GetVitalsProcessRoleTag( GameObject )}|StaminaFull] {GameObject.Name} fill#{_staminaFullLogCount} time={Time.NowDouble:0.###}s ST={CurrentStamina:0.###}/{CurrentStaminaMax:0.###} prev={previousStamina:0.###}/{previousStaminaMax:0.###}" );
	}
}
