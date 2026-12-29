using System;
using System.Collections.Generic;
using System.Linq;

namespace Survival;

/// <summary>
/// Regen delays use <see cref="RealTime.GlobalNow"/> so "wait N seconds" matches wall clock (unlike scaled <see cref="Time.NowDouble"/>).
/// Host-only source of truth for player health / stamina. Place on your network manager; <see cref="PlayerVitals"/> forwards changes here.
/// After each stamina <b>drain</b> (negative delta), regen is blocked until either <see cref="PlayerVitals.StaminaRegenDelayOverrideSeconds"/> (when &gt;= 0), <see cref="PlayerMovement.StaminaRegenDelayOverrideSeconds"/> (when &gt;= 0), or <see cref="StaminaRegenDelaySeconds"/> real seconds (<see cref="RealTime.GlobalNow"/>) have passed — combat drains pass their own delay (<see cref="StaminaRegenDelayAfterAttackSeconds"/> 1 s, <see cref="StaminaRegenDelayAfterBlockSeconds"/> 1 s). Then stamina refills at <see cref="StaminaRegenIdlePerSecond"/> (30/s) standing and <see cref="StaminaRegenMovingPerSecond"/> (25/s) moving. Positive deltas do not move the deadline.
/// After each damaging health delta, regen is blocked until <see cref="HealthRegenDelayAfterDamageSeconds"/> real seconds (<see cref="RealTime.GlobalNow"/>) have passed; then HP refills at <see cref="HealthRegenPerSecond"/> up to max.
/// </summary>
[Title( "Vitals Authority" )]
public sealed class VitalsAuthority : Component
{
	public static VitalsAuthority Instance { get; private set; }

	/// <summary>Default seconds after the last time stamina was <b>reduced</b> (negative stamina delta in <see cref="TryApplyDeltas"/>) before regen begins, in real time (<see cref="RealTime.GlobalNow"/>). Non-negative per-pawn overrides take precedence.
	/// 0 since 2026-12-14 (Mark: regen starts right after an action): regen is held while the action itself runs
	/// (sprint / sneak, raised guard, a swing through its recovery, a hit reaction) and resumes the moment it ends.</summary>
	[Property, Group( "Stamina regen" )] public float StaminaRegenDelaySeconds { get; set; } = 0f;

	/// <summary>Stamina restored per second while the pawn stands still.</summary>
	[Property, Group( "Stamina regen" ), Title( "Regen standing (/s)" )] public float StaminaRegenIdlePerSecond { get; set; } = 30f;

	/// <summary>Stamina restored per second while the pawn moves on the ground.</summary>
	[Property, Group( "Stamina regen" ), Title( "Regen moving (/s)" )] public float StaminaRegenMovingPerSecond { get; set; } = 25f;

	/// <summary>Extra regen delay once a swing (light, heavy, hold, feint) has ended. Regen never runs during the swing
	/// itself (<see cref="PlayerCombat.HostHoldsStaminaRegen"/>: windup, release and recovery), so a swing held heavy
	/// that pays the rest of its cost as the windup ends cannot regen in between. 0 = right after the action (Mark 2026-12-14).</summary>
	[Property, Group( "Stamina regen" ), Title( "Delay after an attack (s)" )] public float StaminaRegenDelayAfterAttackSeconds { get; set; } = 0f;

	/// <summary>Extra regen delay after a block's stamina (the raised guard already holds regen). 0 = right after (Mark 2026-12-14).</summary>
	[Property, Group( "Stamina regen" ), Title( "Delay after a block (s)" )] public float StaminaRegenDelayAfterBlockSeconds { get; set; } = 0f;

	/// <summary>Seconds without stamina regen once a stagger ends (a landed hit, a heavy blocked). Mark 2026-12-14: "1 s after a stagger".</summary>
	[Property, Group( "Stamina regen" ), Title( "Delay after a stagger (s)" )] public float StaminaRegenDelayAfterStaggerSeconds { get; set; } = 1f;

	/// <summary>Scavs and other creatures with their own stamina bar (<see cref="EntityVitals"/>): regen delay after their attack. They have no in-action hold, so this stays longer than their windup.</summary>
	[Property, Group( "Stamina regen" ), Title( "Creature delay after an attack (s)" )] public float CreatureStaminaRegenDelayAfterAttackSeconds { get; set; } = 0.75f;

	/// <summary>Creatures: regen delay after a block's stamina.</summary>
	[Property, Group( "Stamina regen" ), Title( "Creature delay after a block (s)" )] public float CreatureStaminaRegenDelayAfterBlockSeconds { get; set; } = 0.4f;

	[Property, Group( "Stamina regen" )] public bool LogStaminaRegenDebug { get; set; }

	[Property, Group( "Health regen" )] public bool HealthRegenEnabled { get; set; } = true;

	/// <summary>Hit points restored per second while regen is active (flat, not ramped). 1/s since 2026-12-14 (Mark: "Health should regen way slower, maybe it starts 10s after you last take a hit and does 1 per second by default"); food raises it.</summary>
	[Property, Group( "Health regen" )] public float HealthRegenPerSecond { get; set; } = 1f;

	/// <summary>Seconds after the last damaging health delta (<see cref="TryApplyDeltas"/> with negative health) before regen runs, in real time (<see cref="RealTime.GlobalNow"/>).</summary>
	[Property, Group( "Health regen" )] public float HealthRegenDelayAfterDamageSeconds { get; set; } = 10f;

	readonly Dictionary<Guid, VitalsRecord> _players = new();
	readonly Dictionary<Guid, PlayerVitals> _vitalsByPlayerId = new();
	readonly StaminaRegenDelayGate _staminaRegenGate = new();
	readonly HealthRegenDelayGate _healthRegenGate = new();
	readonly Dictionary<Guid, double> _lastStaminaRegenDebugLogTime = new();
	/// <summary>Host: no stamina regen before this instant (<see cref="RealTime.GlobalNow"/>), set by <see cref="HostHoldStaminaRegen"/> (staggers).</summary>
	readonly Dictionary<Guid, double> _staminaHoldUntil = new();

	/// <summary>Host: hold this pawn's stamina regen for <paramref name="seconds"/> from now (never shortens a longer hold).</summary>
	public void HostHoldStaminaRegen( PlayerVitals vitals, float seconds )
	{
		if ( !IsHostContext() || vitals is null || !vitals.GameObject.IsValid() || seconds <= 1e-4f )
			return;

		var id = vitals.GameObject.Id;
		var until = RealTime.GlobalNow + seconds;
		if ( !_staminaHoldUntil.TryGetValue( id, out var existing ) || existing < until )
			_staminaHoldUntil[id] = until;
	}

	struct VitalsRecord
	{
		public float Health;
		public float HealthMax;
		public float Stamina;
		public float StaminaMax;
	}

	protected override void OnEnabled()
	{
		if ( Instance is not null && Instance != this )
			Log.Warning( $"{AuthorityLogPrefix()} Multiple enabled VitalsAuthority — Instance points at the last enabled." );
		Instance = this;
	}

	protected override void OnDisabled()
	{
		if ( Instance == this )
			Instance = null;
	}

	bool IsHostContext() =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	/// <summary>Host-side authority runs in <c>offline</c> or networked <c>host</c> contexts.</summary>
	string AuthorityLogRoleTag() =>
		GameObject.Network is not { Active: true } ? "offline" : ( Networking.IsHost ? "host" : "non-host" );

	string AuthorityLogPrefix() => $"[VitalsAuthority|{AuthorityLogRoleTag()}]";

	float ResolveStaminaRegenDelaySeconds( PlayerVitals vitals )
	{
		if ( vitals is not null )
			return vitals.ResolveStaminaRegenDelayForAuthority( StaminaRegenDelaySeconds );

		return StaminaRegenDelaySeconds;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsHostContext() )
			return;

		var dt = Time.Delta;
		if ( dt <= 0f )
			return;

		var now = RealTime.GlobalNow;

		foreach ( var id in _players.Keys.ToArray() )
		{
			if ( !_vitalsByPlayerId.TryGetValue( id, out var vitals ) || vitals is null || !vitals.GameObject.IsValid() )
			{
				_vitalsByPlayerId.Remove( id );
				_staminaRegenGate.Clear( id );
				_healthRegenGate.Clear( id );
				_lastStaminaRegenDebugLogTime.Remove( id );
				_staminaHoldUntil.Remove( id );
				continue;
			}

			if ( !_players.TryGetValue( id, out var r ) )
				continue;

			if ( r.Stamina < r.StaminaMax - 1e-4f )
			{
				var staminaDelaySeconds = Math.Max( 0f, ResolveStaminaRegenDelaySeconds( vitals ) );
				// Sprinting / sneaking, or a raised guard (Mark 2026-11-16: "Raised guard blocks regen") - no regen at all,
				// not even the Parry Recharge boost.
				var blockStaminaRegen = (vitals.GameObject.Components.Get<PlayerMovement>() is { } moveBlock
				                         && moveBlock.ShouldBlockStaminaRegenForAuthority())
				                        || vitals.GameObject.Components.Get<PlayerCombat>() is { IsAuthoritativeMeleeBlocking: true }
				                        // Mid-action (a swing through its recovery, a hit reaction) or just staggered (2026-12-14).
				                        || vitals.GameObject.Components.Get<PlayerCombat>() is { HostHoldsStaminaRegen: true }
				                        || (_staminaHoldUntil.TryGetValue( id, out var holdUntil ) && now < holdUntil);

				var mayRegen = !blockStaminaRegen
				               && _staminaRegenGate.MayRegenAfterDelay( id, now, staminaDelaySeconds, armFullDelayIfMissing: true );
				// Parry Recharge augment window: curve rate × multiplier, and the post-drain delay does not apply.
				var regenBoost = vitals.StaminaRegenBoostForAuthority( now );
				if ( mayRegen || ( !blockStaminaRegen && regenBoost > 1f ) )
				{
					var moving = vitals.GameObject.Components.Get<PlayerController>() is { } pc && pc.Velocity.WithZ( 0f ).Length > 10f;
					var stRegenPerSec = Math.Max( 0f, moving ? StaminaRegenMovingPerSecond : StaminaRegenIdlePerSecond ) * regenBoost;
					var addSt = MathF.Min( stRegenPerSec * dt, r.StaminaMax - r.Stamina );
					if ( addSt > 1e-5f )
					{
						TryApplyDeltas( vitals.GameObject, 0f, addSt, vitals );

						if ( LogStaminaRegenDebug
						     && ( !_lastStaminaRegenDebugLogTime.TryGetValue( id, out var lastLog ) || now - lastLog >= 1.0 ) )
						{
							_lastStaminaRegenDebugLogTime[id] = now;
							Log.Info( $"[VitalsAuthority|{AuthorityLogRoleTag()}|StaminaRegen] {vitals.GameObject.Name} moving={moving} stRegen/s={stRegenPerSec:0.##}/s +st={addSt:0.###} → {vitals.CurrentStamina:0.#}/{vitals.CurrentStaminaMax:0.#}" );
						}
					}
				}
			}
			else
			{
				_staminaRegenGate.Clear( id );
			}

			if ( !_players.TryGetValue( id, out r ) )
				continue;

			if ( !HealthRegenEnabled || HealthRegenPerSecond <= 0f )
				continue;

			// Downed (PlayerVitals.Downed.cs): no health comes back until a teammate revives them.
			if ( vitals.IsDowned )
				continue;

			if ( r.Health >= r.HealthMax - 1e-4f )
				continue;

			var hpDelay = Math.Max( 0f, HealthRegenDelayAfterDamageSeconds );
			if ( !_healthRegenGate.MayRegenAfterDelay( id, now, hpDelay, armFullDelayIfMissing: true ) )
				continue;

			var healthRegenRate = HealthRegenPerSecond;
			var addHp = Math.Min( healthRegenRate * dt, r.HealthMax - r.Health );
			if ( addHp <= 1e-5f )
				continue;

			TryApplyDeltas( vitals.GameObject, addHp, 0f, vitals );
		}
	}

	/// <summary>
	/// Host: if <paramref name="playerRoot"/> has no authority row yet, seed it from <paramref name="vitals"/> (current pools).
	/// Fixes regen / deltas when registration order was missed — does not overwrite an existing row.
	/// </summary>
	public void EnsureRecordFromVitalsIfMissing( GameObject playerRoot, PlayerVitals vitals )
	{
		if ( !IsHostContext() || playerRoot is null || !playerRoot.IsValid() || vitals is null )
			return;

		var id = playerRoot.Id;
		if ( _players.ContainsKey( id ) )
			return;

		var hMax = Math.Max( 1f, vitals.CurrentHealthMax );
		var sMax = Math.Max( 0f, vitals.CurrentStaminaMax );
		var r = new VitalsRecord
		{
			Health = Math.Clamp( vitals.CurrentHealth, 0f, hMax ),
			HealthMax = hMax,
			Stamina = Math.Clamp( vitals.CurrentStamina, 0f, sMax ),
			StaminaMax = sMax
		};
		_players[id] = r;
		_vitalsByPlayerId[id] = vitals;
		var nowSeed = RealTime.GlobalNow;
		if ( r.Stamina < r.StaminaMax - 1e-4f )
			_staminaRegenGate.ArmNoRegenBefore( id, nowSeed, ResolveStaminaRegenDelaySeconds( vitals ) );
		if ( r.Health < r.HealthMax - 1e-4f )
			_healthRegenGate.ArmNoRegenBefore( id, nowSeed, HealthRegenDelayAfterDamageSeconds );
	}

	/// <summary>Host: reset or create vitals for a pawn and return the snapshot.</summary>
	/// <param name="forceFullPoolsAndResetRegenClocks">
	/// When the pawn is <b>already</b> registered: if true, refill pools and restart stamina regen clocks (e.g. respawn). If false, only refresh max caps and clamp — does <b>not</b> reset the host’s last-stamina-drain time, so the post-use regen delay is not restarted by duplicate <c>RpcRegisterPlayerDefaults</c> / registration retries.
	/// </param>
	public VitalsSnapshot? RegisterAndGetSnapshot( GameObject playerRoot, float healthMax, float staminaMax, bool forceFullPoolsAndResetRegenClocks = false )
	{
		if ( !IsHostContext() )
			return null;

		var id = playerRoot.Id;
		var hMax = Math.Max( 1f, healthMax );
		var sMax = Math.Max( 0f, staminaMax );

		if ( _players.TryGetValue( id, out var existing ) )
		{
			if ( forceFullPoolsAndResetRegenClocks )
			{
				existing = new VitalsRecord
				{
					Health = hMax,
					HealthMax = hMax,
					Stamina = sMax,
					StaminaMax = sMax
				};
				_players[id] = existing;
				_staminaRegenGate.Clear( id );
				_healthRegenGate.Clear( id );
			}
			else
			{
				existing.HealthMax = hMax;
				existing.StaminaMax = sMax;
				existing.Health = Math.Clamp( existing.Health, 0f, hMax );
				existing.Stamina = Math.Clamp( existing.Stamina, 0f, sMax );
				_players[id] = existing;
			}

			var vitalsExisting = playerRoot.Components.Get<PlayerVitals>();
			if ( vitalsExisting is not null )
				_vitalsByPlayerId[id] = vitalsExisting;

			return ToSnapshot( _players[id] );
		}

		var r = new VitalsRecord
		{
			Health = hMax,
			HealthMax = hMax,
			Stamina = sMax,
			StaminaMax = sMax
		};
		_players[id] = r;
		_staminaRegenGate.Clear( id );
		_healthRegenGate.Clear( id );

		var vitals = playerRoot.Components.Get<PlayerVitals>();
		if ( vitals is not null )
			_vitalsByPlayerId[id] = vitals;

		return ToSnapshot( r );
	}

	/// <summary>Host: apply deltas (negative = damage / stamina cost). Updates <paramref name="vitals"/> and syncs to owner.</summary>
	/// <param name="mergePendingSprintDebtForNegativeStamina">When true and stamina delta is negative, pull <see cref="PlayerMovement.TakePendingSprintStaminaDebt"/> into the spend. Set false when the caller already merged (e.g. client Rpc payload).</param>
	/// <param name="clientAuthorityStaminaBeforeSpend">Optional owner baseline (≈ displayed stamina + unsynced sprint debt) for negative stamina deltas — rejects cheats/large desync vs <see cref="VitalsRecord.Stamina"/>.</param>
	/// <param name="regenDelaySeconds">Combat drains: the regen delay this drain arms (after an attack / a block); null = the pawn's default.</param>
	public bool TryApplyDeltas( GameObject playerRoot, float healthDelta, float staminaDelta, PlayerVitals vitals, bool mergePendingSprintDebtForNegativeStamina = true, float? clientAuthorityStaminaBeforeSpend = null, Component damageSource = null, float? regenDelaySeconds = null )
	{
		if ( !IsHostContext() || vitals is null || !vitals.GameObject.IsValid() )
			return false;

		var nowT = RealTime.GlobalNow;

		// Always key authority rows by the GameObject that owns this vitals component (callers sometimes passed a parent root).
		var root = vitals.GameObject;
		if ( playerRoot.IsValid() && playerRoot.Id != root.Id )
			Log.Warning( $"{AuthorityLogPrefix()} TryApplyDeltas: playerRoot={playerRoot.Name} id≠ vitals root={root.Name} — using vitals.GameObject as key." );

		var id = root.Id;

		if ( mergePendingSprintDebtForNegativeStamina && staminaDelta < 0f && root.Components.Get<PlayerMovement>() is { } pm )
		{
			var extraDebt = pm.TakePendingSprintStaminaDebt();
			if ( extraDebt > 1e-6f )
			{
				staminaDelta -= extraDebt;
				if ( vitals.LogVitalsNetworking )
					Log.Info( $"{AuthorityLogPrefix()} {root.Name}: merged sprint preview debt −{extraDebt:0.###} into spend (total Δst={staminaDelta:0.###})" );
			}
		}
		if ( !_players.TryGetValue( id, out var r ) )
		{
			var hMax = Math.Max( 1f, vitals.MaxHealth );
			var sMax = Math.Max( 0f, vitals.MaxStamina );
			r = new VitalsRecord { Health = hMax, HealthMax = hMax, Stamina = sMax, StaminaMax = sMax };
			_players[id] = r;
		}

		// Dev godmode (god / player_god) or Dev tools infinite health: no health loss from any source (hits, falls, hazards,
		// status ticks); heals and stamina go through as usual.
		if ( healthDelta < 0f && vitals.NoHealthLoss )
			healthDelta = 0f;

		// Downed (PlayerVitals.Downed.cs, Mark 2026-12-28): health stays at 0 - heals and regen wait for a revive, and a new
		// hit counts toward the death instead of taking health that is not there.
		if ( vitals.IsDowned )
		{
			if ( healthDelta < 0f )
			{
				vitals.HostNoteDamage( damageSource );
				vitals.HostDownedTakeDamage( -healthDelta, damageSource );
			}
			healthDelta = 0f;
		}

		var healthBefore = r.Health;
		var staminaBefore = r.Stamina;
		r.Health = Math.Clamp( r.Health + healthDelta, 0f, r.HealthMax );

		if ( healthDelta < 0f )
		{
			_healthRegenGate.ArmNoRegenBefore( id, nowT, HealthRegenDelayAfterDamageSeconds );
			var removed = MathF.Max( 0f, healthBefore - r.Health );
			if ( removed > 1e-4f )
			{
				vitals.HostNoteDamage( damageSource );
				vitals.HostHurtGrunt( removed );
				vitals.LogDamageApplied( damageSource, removed, r.Health, r.HealthMax );
				PlaytestLog.HostPlayerDamaged( vitals, damageSource, removed, r.Health, r.HealthMax );
			}
		}

		if ( staminaDelta < 0f )
		{
			if ( vitals.InfiniteStamina )
			{
				r.Stamina = r.StaminaMax;
				_players[id] = r;
				_vitalsByPlayerId[id] = vitals;
				vitals.ApplyFromAuthorityAndSync( ToSnapshot( r ) );
				return true;
			}

			var drain = -staminaDelta;
			if ( clientAuthorityStaminaBeforeSpend is { } clientSt
			     && Networking.IsHost
			     && vitals.MayIssueVitalsDelta() )
			{
				var tol = MathF.Max( 0.25f, 0.002f * r.StaminaMax );
				if ( MathF.Abs( r.Stamina - clientSt ) > tol )
				{
					if ( vitals.LogVitalsNetworking )
						Log.Warning( $"{AuthorityLogPrefix()} {root.Name}: stamina baseline mismatch — host={r.Stamina:0.####} client≈{clientSt:0.####} (tol={tol:0.####}) Δst={staminaDelta:0.####} — rejecting" );
					vitals.ApplyFromAuthorityAndSync( ToSnapshot( r ) );
					return false;
				}
			}

			if ( r.Stamina + 1e-4f < drain )
			{
				vitals.ApplyFromAuthorityAndSync( ToSnapshot( r ) );
				return false;
			}

			r.Stamina = Math.Clamp( r.Stamina + staminaDelta, 0f, r.StaminaMax );
			var resolvedDelay = Math.Max( 0f, regenDelaySeconds ?? ResolveStaminaRegenDelaySeconds( vitals ) );
			_staminaRegenGate.ArmNoRegenBefore( id, nowT, resolvedDelay );
			vitals.RecordStaminaDrainForAuthority( drain, resolvedDelay );
			if ( LogStaminaRegenDebug )
				Log.Info( $"[VitalsAuthority|{AuthorityLogRoleTag()}|StaminaRegen] {root.Name}: armed drain delay={resolvedDelay:0.###}s drain={drain:0.###}" );
		}
		else
			r.Stamina = Math.Clamp( r.Stamina + staminaDelta, 0f, r.StaminaMax );

		_players[id] = r;

		_vitalsByPlayerId[id] = vitals;
		// 0 health with the downed state on (DevToolsSettings.DownedState): downed, not dead. Decided before the sync so the
		// owner is sent the 0 (a death never sends it: the respawn's full pools follow at once).
		var lethal = healthBefore > 0.001f && r.Health <= 0.001f;
		var downedNow = lethal && vitals.HostTryEnterDowned( damageSource );
		var snap = ToSnapshot( r );
		vitals.ApplyFromAuthorityAndSync( snap );

		if ( PlaytestLog.Enabled )
			PlaytestLog.HostStaminaChanged( vitals, staminaBefore, r.Stamina );

		if ( lethal && !downedNow )
		{
			PlaytestLog.HostPlayerDied( vitals );
			vitals.HostExecuteDeathRespawnIfDead();
		}

		// A downed player hurt past the limit, after this delta is fully written (the death refills the pools).
		vitals.HostRunPendingDownedDeath();

		return true;
	}

	/// <summary>
	/// Host: put a pawn's pools at saved values (the player's character save, when the pawn spawns), clamped to its current
	/// caps; health never below 1, so a restore is never a death. No regen delay is armed and nothing is logged as damage.
	/// </summary>
	public bool HostSetPools( PlayerVitals vitals, float health, float stamina )
	{
		if ( !IsHostContext() || vitals is null || !vitals.GameObject.IsValid() )
			return false;

		var id = vitals.GameObject.Id;
		if ( !_players.TryGetValue( id, out var r ) )
		{
			var hMax = Math.Max( 1f, vitals.CurrentHealthMax > 0f ? vitals.CurrentHealthMax : vitals.MaxHealth );
			var sMax = Math.Max( 0f, vitals.CurrentStaminaMax > 0f ? vitals.CurrentStaminaMax : vitals.MaxStamina );
			r = new VitalsRecord { Health = hMax, HealthMax = hMax, Stamina = sMax, StaminaMax = sMax };
		}

		r.Health = Math.Clamp( health, Math.Min( 1f, r.HealthMax ), r.HealthMax );
		r.Stamina = Math.Clamp( stamina, 0f, r.StaminaMax );
		_players[id] = r;
		_vitalsByPlayerId[id] = vitals;
		vitals.ApplyFromAuthorityAndSync( ToSnapshot( r ) );
		return true;
	}

	/// <summary>
	/// Host: set a pawn's health to <paramref name="health"/> (0 allowed) with nothing else: no damage log, no regen delay,
	/// no death. The downed state's way to 0 when it does not come from a hit (<c>downed_self</c>, a downed player back from
	/// a save) - <see cref="HostSetPools"/> never goes below 1.
	/// </summary>
	public bool HostForceHealth( PlayerVitals vitals, float health )
	{
		if ( !IsHostContext() || vitals is null || !vitals.GameObject.IsValid() )
			return false;

		var id = vitals.GameObject.Id;
		if ( !_players.TryGetValue( id, out var r ) )
		{
			var hMax = Math.Max( 1f, vitals.CurrentHealthMax > 0f ? vitals.CurrentHealthMax : vitals.MaxHealth );
			var sMax = Math.Max( 0f, vitals.CurrentStaminaMax > 0f ? vitals.CurrentStaminaMax : vitals.MaxStamina );
			r = new VitalsRecord { Health = hMax, HealthMax = hMax, Stamina = Math.Clamp( vitals.CurrentStamina, 0f, sMax ), StaminaMax = sMax };
		}

		r.Health = Math.Clamp( health, 0f, r.HealthMax );
		_players[id] = r;
		_vitalsByPlayerId[id] = vitals;
		vitals.ApplyFromAuthorityAndSync( ToSnapshot( r ) );
		return true;
	}

	static VitalsSnapshot ToSnapshot( VitalsRecord r ) =>
		new( r.Health, r.HealthMax, r.Stamina, r.StaminaMax );
}
