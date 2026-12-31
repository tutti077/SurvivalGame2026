using System;
using Sandbox;

namespace Survival;

/// <summary>What the pawn's legs are doing for <see cref="PlayerMovement.GetCombatFootworkScale"/>.</summary>
public enum CombatFootworkState : byte
{
	None = 0,
	LightWindup = 1,
	LightRelease = 2,
	Recovery = 3,
	HeavyWindup = 4,
	HeavyRelease = 5,
	Blocking = 6,
	/// <summary>The hit reaction's lock: the pawn was just hit (a stun, PlayerAnimation.HitReaction.cs).</summary>
	Stunned = 7,
	/// <summary>Mark 2026-12-31: a blocked or chambered light can't swing again for a while, but the feet still move, slower.</summary>
	BlockedSwing = 8,
}

/// <summary>Swing phase as one machine sees it (the host runtime, the client replay or the owner's prediction).</summary>
public enum MeleeSwingPhase : byte
{
	None = 0,
	Windup = 1,
	Release = 2,
	Recovery = 3,
}

/// <summary>
/// Directional exchange rules that do not depend on the weapon (Mark 2026-11-14, Last Oasis spec v0.1). Weapon timings
/// (windup / release / recovery, heavy, stuns, riposte windup / recovery) are weapon class rows
/// (<see cref="MeleeWeaponClassCatalog"/>); this partial owns the rest:
/// <list type="bullet">
/// <item><b>Chaining</b> — a click at any point of a swing (windup, release or recovery; Mark 2026-12-16, it used to be
/// only the last <see cref="ChainInputWindowSeconds"/> of the release onward) queues the next swing, which skips the rest of the recovery (Mark 2026-11-27: "if were chaining attacks we dont do the previous
/// attack's recovery phase") once <see cref="MinAttackRecoverySeconds"/> of it has passed (Mark 2026-12-29: ".5s no matter what"): it winds up then (or at once on a later click in the recovery), in
/// the same class windup as any swing. Nothing caps a chain and nothing changes with its length (Mark 2026-12-03: "remove the 3 hit combo
/// slowdown and the subsequent attack speedup ... Players should be able to swing 100 times in a row if their stamina
/// allows") - stamina is the only limit. A click held back for another reason (guard up, lockout, a charging heavy) is
/// kept for <see cref="AttackInputBufferSeconds"/> (one stored press, the newest wins).</item>
/// <item><b>Feint</b> — the Feint action (its own binding since 2026-11-25, right click like the guard by default) at any
/// point of a windup (Mark 2026-12-02: "at any point of the windup phase we should be allowed to feint ... up until we have
/// a fully charged heavy attack. Once we have that then right click morphs"): a tapped light right up to its release, a
/// held swing until it is a charged heavy. From then on the shared right click morphs, and the heavy feints when the attack
/// button comes up with right click still down (2026-11-27). A feint cancels the swing for
/// <see cref="FeintStaminaCost"/> and locks attacks for <see cref="FeintRecoverySeconds"/>; a held guard button then raises
/// the guard (on the shared default key the guard rises right after the feint). In the release and in the recovery the guard waits for the swing to end.</item>
/// <item><b>Charged light</b> (Mark 2026-11-28, Last Oasis) — still held when the light windup ends, a swing keeps
/// drawing back and strikes the moment the button comes up: a light in every rule, its damage sliding from the plain
/// light up to <see cref="LightChargeMaxShareOfHeavy"/> of a heavy at the heavy windup (<see cref="LightChargeDamageScale"/>).</item>
/// <item><b>Heavy</b> — still held at the class heavy windup, a swing turns heavy and hangs until the button comes up,
/// never by itself (Mark 2026-11-16); past <see cref="HeavyHoldDrainAfterSeconds"/> the hold drains
/// <see cref="HeavyHoldDrainPerSecond"/> and an empty bar lets it go. <b>Morph</b>: the Morph action (right click by default) on a held heavy starts
/// the morph - the cocked weapon follows the attack cursor to any side and the release strikes from there
/// (PlayerCombat.HeavyMorph.cs).</item>
/// <item><b>Riposte</b> — blocking a light opens <see cref="RiposteWindowSeconds"/> in which the blocker's first light
/// swing winds up in the class riposte windup and recovers in the class riposte recovery (after a
/// <see cref="LightBlockReactionSeconds"/> block reaction; PlayerCombat.Riposte.cs). Blocking a heavy stuns the
/// blocker instead.</item>
/// <item><b>Chamber</b> — a swing whose release starts within ±<see cref="ChamberToleranceSeconds"/> of an incoming blade
/// reaching the pawn, mirroring that attack (overhead vs overhead, left vs right), intercepts it: no damage, no stun, the incoming
/// swing stops as if blocked and the chambering swing carries on (MeleeBlockResolution).</item>
/// <item><b>Stun</b> — a landed hit stuns and interrupts the victim's swing; hard stuns (heavy hit, blocked heavy)
/// do not repeat within <see cref="HardStunProtectionSeconds"/> (the damage still lands), and a small weapon's light
/// stuns do not repeat within its class row's <c>lightStunProtectionSeconds</c>.</item>
/// <item><b>Sides</b> — each side has its own windup: the class row's left / right / overhead scale
/// (PlayerCombat.DirectionTiming.cs).</item>
/// <item><b>Initiative</b> — a hit taken or a heavy blocked slows every swing of that pawn until it stops a blade
/// (PlayerCombat.Stagger.cs).</item>
/// <item><b>Turning</b> — the swing basis turns with the body, which follows the look at most
/// <see cref="PlayerMovement.BodyTurnDegreesPerSecond"/> (the camera itself is free); a lateral blade turned with the body
/// hits harder, against it softer (<see cref="TurnDamageScale"/>).</item>
/// </list>
/// The owner predicts its own swing timeline (instant feedback); the host re-runs the same rules on its own clock and
/// is the authority (a click the host cannot honour is rejected and the owner drops the predicted swing).
/// </summary>
public partial class PlayerCombat
{
	[Property, Group( "Combat — Exchange" ), Title( "Chain input window (s)" ), Description( "Host: a chained press that arrived from this long (plus the latency slack) before the release ended chains. The owner chains any click made during a swing and sends it as the release ends." ), Range( 0f, 0.5f ), Step( 0.01f )]
	public float ChainInputWindowSeconds { get; set; } = 0.15f;

	[Property, Group( "Combat — Exchange" ), Title( "Attack input buffer (s)" ), Description( "A click that cannot fire yet is kept this long (one stored press, the newest wins)." ), Range( 0f, 0.5f ), Step( 0.01f )]
	public float AttackInputBufferSeconds { get; set; } = 0.15f;

	[Property, Group( "Combat — Exchange" ), Title( "Heavy hold drain after (s)" ), Range( 0f, 2f ), Step( 0.05f )]
	public float HeavyHoldDrainAfterSeconds { get; set; } = 1f;

	[Property, Group( "Combat — Exchange" ), Title( "Heavy hold drain (/s)" ), Range( 0f, 30f ), Step( 0.5f )]
	public float HeavyHoldDrainPerSecond { get; set; } = 5f;

	/// <summary>
	/// Charged light (Mark 2026-11-28: "the max hold of a light before heavy isnt like .1 behind a heavy, it should be like
	/// 25% less still"): a light let go just before it turns heavy deals this share of the heavy's damage; let go right at
	/// the light windup it deals the plain light, linear in between.
	/// </summary>
	[Property, Group( "Combat — Exchange" ), Title( "Charged light: max damage (share of a heavy)" ), Description( "Damage of a light held right up to the heavy windup, as a share of the heavy's damage. Released at the light windup it is the plain light; linear in between." ), Range( 0.5f, 1f ), Step( 0.05f )]
	public float LightChargeMaxShareOfHeavy { get; set; } = 0.75f;

	/// <summary>
	/// Damage scale of a light let go <paramref name="charge01"/> of the way from its light windup (0) to the heavy windup
	/// (1): 1 → the heavy multiplier x <see cref="LightChargeMaxShareOfHeavy"/> (never under 1).
	/// </summary>
	public float LightChargeDamageScale( float charge01 )
	{
		// A prefab saved before the property existed loads it as 0: the default then.
		var share = LightChargeMaxShareOfHeavy > 1e-3f ? Math.Min( 1f, LightChargeMaxShareOfHeavy ) : 0.75f;
		var max = Math.Max( 1f, GetMeleeWeaponTimings().HeavyDamageMultiplier * share );
		return MathX.Lerp( 1f, max, Math.Clamp( charge01, 0f, 1f ) );
	}

	/// <summary>Host: the charge scale the last charged light of this pawn struck with (combat_test).</summary>
	internal float LastLightChargeScale { get; set; } = 1f;

	[Property, Group( "Combat — Exchange" ), Title( "Feint recovery (s)" ), Range( 0f, 1f ), Step( 0.01f )]
	public float FeintRecoverySeconds { get; set; } = 0.15f;

	[Property, Group( "Combat — Exchange" ), Title( "Feint stamina" ), Range( 0f, 50f ), Step( 1f )]
	public float FeintStaminaCost { get; set; } = 5f;

	/// <summary>
	/// Off: a player's fighting spends no stamina and never waits on it (Mark 2026-12-17: "Can you make attacks cost no
	/// stamina? Getting hit costs no stamina as well, stamina is mainly for movement kinds of things, grapple, sprint, kick
	/// etc."). Swings, heavies (charge and hold), feints and blocked hits are free, and an empty bar from sprinting no longer
	/// stops a swing or the guard. The shove (kick) still costs stamina. Scavs keep their own stamina bar as before.
	/// </summary>
	[Property, Group( "Combat — Exchange" ), Title( "Player fighting uses stamina" )]
	public bool PlayerCombatUsesStamina { get; set; } = false;

	/// <summary>A player pawn whose fighting is free of stamina (<see cref="PlayerCombatUsesStamina"/> off).</summary>
	bool PlayerCombatIsFree => !PlayerCombatUsesStamina && Components.Get<PlayerVitals>() is not null;

	[Property, Group( "Combat — Exchange" ), Title( "Light block reaction (s)" ), Description( "Blocking a light locks the blocker's attacks this long (the guard stays up)." ), Range( 0f, 1f ), Step( 0.01f )]
	public float LightBlockReactionSeconds { get; set; } = 0.1f;

	[Property, Group( "Combat — Exchange" ), Title( "Chamber timing tolerance (±s)" ), Range( 0f, 0.3f ), Step( 0.005f )]
	public float ChamberToleranceSeconds { get; set; } = 0.075f;

	[Property, Group( "Combat — Exchange" ), Title( "Hard stun protection (s)" ), Description( "A second hard stun (heavy hit / blocked heavy) inside this window does not stun; damage still lands." ), Range( 0f, 2f ), Step( 0.05f )]
	public float HardStunProtectionSeconds { get; set; } = 0.5f;

	/// <summary>
	/// Turn damage (Mark 2026-11-17: "if you rotate while hitting the sword is going faster than if you were standing
	/// still so it should add some damage buff. Maybe 1.25 is the max buff? and .75 is the max debuff?"). A lateral
	/// blade's speed is its arc plus the body's turn: turning the way the blade travels adds to it, turning against it
	/// takes away. The scale is linear in the body's average turn speed over the release so far, as a share of the body
	/// turn cap (<see cref="PlayerMovement.BodyTurnDegreesPerSecond"/>): the full cap with the blade = the max, the full cap
	/// against it = the min, 40 % of the cap with it = 1.10. An overhead chop travels down, not sideways - no change.
	/// <para>Footwork counts the same way (Mark 2026-12-02: "if im holding A while doing my right attack i should get a
	/// bonus depending on how fast i was moving in line with the hit"): the pawn's average sideways speed over the release
	/// so far, along the blade's travel, as a share of the run speed (<see cref="PlayerMovement.RunSpeedMetersPerSecond"/>).
	/// Stepping the way the blade travels adds, stepping away from it takes away. The turn share and the step share add
	/// up and the sum is held to the same min..max.</para>
	/// </summary>
	[Property, Group( "Combat — Exchange" ), Title( "Turn damage: max (x)" ), Description( "Damage of a lateral swing whose body turns the way the blade travels at the full body turn rate." ), Range( 1f, 2f ), Step( 0.05f )]
	public float TurnDamageMaxScale { get; set; } = 1.25f;

	[Property, Group( "Combat — Exchange" ), Title( "Turn damage: min (x)" ), Description( "Damage of a lateral swing whose body turns against the blade at the full body turn rate." ), Range( 0.25f, 1f ), Step( 0.05f )]
	public float TurnDamageMinScale { get; set; } = 0.75f;

	/// <summary>Host only: extra time allowed for the round trip when matching an owner's chained / buffered click and feint to its own clock.</summary>
	[Property, Group( "Combat — Networking" ), Title( "Host latency slack (s)" ), Range( 0f, 0.5f ), Step( 0.01f )]
	public float HostLatencySlackSeconds { get; set; } = 0.15f;

	/// <summary>
	/// Host only: a remote owner's swing or shot reaches the host one trip late. Up to this much of that trip (half the
	/// connection's measured ping, never a client's own claim) is given back: the swing's windup is that much shorter on
	/// the host, the arrow flies that much first. Without it the host's own swing always landed first and interrupted
	/// the client's (Mark 2026-11-17: "when we attack each other only i can land the hit"). 0 = off.
	/// </summary>
	[Property, Group( "Combat — Networking" ), Title( "Owner latency give-back, max (s)" ), Range( 0f, 0.3f ), Step( 0.01f )]
	public float OwnerLatencyCompensationMaxSeconds { get; set; } = 0.12f;

	/// <summary>Host: one-way latency of the client that owns this pawn, capped; 0 for the host's own pawn, scavs and offline.</summary>
	internal float HostOwnerLatencySeconds()
	{
		if ( !Networking.IsActive || !Networking.IsHost || IsLocalCombatDriver() )
			return 0f;
		if ( GameObject.Network is not { Active: true, Owner: { } owner } || owner == Connection.Local )
			return 0f;

		return Math.Clamp( owner.Ping * 0.0005f, 0f, Math.Max( 0f, OwnerLatencyCompensationMaxSeconds ) );
	}

	// ------------------------------------------------------------------ shared state (host + predicting owner)

	/// <summary>Attacks (not the guard) are locked until then: feint recovery, the light block reaction, a blocked heavy's stun.</summary>
	double _attackLockUntilSandbox;

	/// <summary>The legs read "stunned" until then (a blocked heavy keeps the guard but stuns the footwork).</summary>
	double _stunFootworkUntilSandbox;

	/// <summary>Host: the last hard stun this pawn took (protection window).</summary>
	double _lastHardStunAtSandbox = double.NegativeInfinity;

	/// <summary>Host: the last light stun this pawn took (a small weapon's light stun protection).</summary>
	double _lastLightStunAtSandbox = double.NegativeInfinity;

	/// <summary>Attacks locked: recovery / hit reaction, the attack-only lock, or an exhausted stamina bar.</summary>
	public bool IsAttackLocked =>
		IsCombatActionLocked || Time.NowDouble < _attackLockUntilSandbox || IsStaminaExhausted;

	bool IsStaminaExhausted => !PlayerCombatIsFree &&
		(Components.Get<PlayerVitals>() is { IsExhausted: true } || HostEntityVitals is { IsStaminaExhausted: true });

	internal void ApplyAttackLock( float seconds )
	{
		if ( seconds <= 1e-4f )
			return;
		_attackLockUntilSandbox = Math.Max( _attackLockUntilSandbox, Time.NowDouble + seconds );
	}

	// ------------------------------------------------------------------ owner prediction

	// Owner: the swing this client fired — windup, combo step and direction, and when its release starts (heavy: on the
	// button release). Drives the chain / buffer / feint decisions, footwork and the guard gate without a round trip.
	float _ownerSwingWindup;
	byte _ownerSwingStep;
	double _ownerStrikeAt;
	bool _queuedIsChain;

	MeleeWeaponTimings OwnerTimings => GetMeleeWeaponTimings();

	double OwnerReleaseEndAt => _ownerStrikeAt + OwnerTimings.ActiveFor( _ownerSwingHeavy ) * Math.Max( 1f, _ownerSwingWindupScale );

	double OwnerRecoveryEndAt => OwnerReleaseEndAt + RecoveryFor( OwnerTimings, _ownerSwingHeavy, OwnerSwingIsRiposte );

	/// <summary>The least time between one attack's release ending and the next attack's windup starting, chained or not,
	/// every weapon (Mark 2026-12-29 playtest: "There's like no recovery times between subsequent attacks, make sure that's
	/// like .5s no matter what"). A chained click still cuts a longer recovery, but only down to this.</summary>
	public const float MinAttackRecoverySeconds = 0.5f;

	/// <summary>Recovery after a swing nothing chained out of: light / heavy (a light riposte: the class riposte recovery),
	/// never under <see cref="MinAttackRecoverySeconds"/>.</summary>
	internal static float RecoveryFor( in MeleeWeaponTimings t, bool heavy, bool riposte = false ) =>
		MathF.Max( MinAttackRecoverySeconds, heavy ? t.HeavyRecoverySeconds : riposte ? t.RiposteRecoverySeconds : t.RecoverySeconds );

	/// <summary>Where the owner's predicted swing is now (None when nothing is running).</summary>
	internal MeleeSwingPhase OwnerSwingPhaseNow()
	{
		if ( !_ownerSwingTracking )
			return MeleeSwingPhase.None;

		var now = Time.NowDouble;
		if ( _ownerSwingHolding && _ownerSwingHeavy )
			return MeleeSwingPhase.Windup;
		if ( now < _ownerStrikeAt )
			return MeleeSwingPhase.Windup;
		if ( now < OwnerReleaseEndAt )
			return MeleeSwingPhase.Release;
		if ( now < OwnerRecoveryEndAt )
			return MeleeSwingPhase.Recovery;

		_ownerSwingTracking = false;
		return MeleeSwingPhase.None;
	}

	/// <summary>Owner: the windup the next swing of <paramref name="attackType"/> gets — the class windup (a
	/// chained swing too) or the riposte windup — and the side's scale it carries (<paramref name="directionScale"/>; 1 for a riposte
	/// and the counter, as on the host).</summary>
	float OwnerWindupFor( bool chained, byte attackType, out float directionScale )
	{
		var t = OwnerTimings;
		// Staggered: the host scales every swing it starts (PlayerCombat.Stagger.cs).
		var scale = AttackWindupScale;
		var flat = !chained && (RiposteWindowOpen || (CounterWindowOpen && !IsWristBladeOut));
		directionScale = flat ? 1f : DirectionWindupScale( attackType );
		return (!chained && RiposteWindowOpen ? t.RiposteWindupSeconds : t.WindupSeconds) * scale * directionScale;
	}

	/// <summary>Owner, a click: fire now when nothing runs; during a swing chain it (fires when the release ends); else keep it in the buffer.</summary>
	void OwnerHandleAttackClick( byte dir )
	{
		var phase = OwnerSwingPhaseNow();
		if ( phase == MeleeSwingPhase.None && !IsAttackLocked )
		{
			TryFirePrimaryAttack( dir, "click", chained: false );
			return;
		}

		// Mark 2026-12-16 ("Do option 1 for the swing speeds"): any click during a swing's windup, release or recovery
		// chains the next swing - it is kept and fires when the release ends. Before, only a click from the last
		// ChainInputWindowSeconds of the release chained; an earlier click sat in the 0.15 s buffer and was dropped, which
		// made quick clicking feel slow (Last Oasis keeps a queued attack). The timings themselves are unchanged.
		var chain = phase is MeleeSwingPhase.Windup or MeleeSwingPhase.Release or MeleeSwingPhase.Recovery
		            && !_ownerSwingHolding;
		QueueAttackPress( dir, chain );
		LogCombatDiag( "CLIENT / OWNER", $"Attack click {(chain ? "chained" : "buffered")} — {phase}" );
	}

	/// <summary>Owner, every frame: fire the stored click when its moment comes (chain at the recovery end, else when free).</summary>
	void MaybeFireQueuedAttackPress()
	{
		if ( !_hasQueuedAttackPress )
			return;

		var now = Time.NowDouble;
		var phase = OwnerSwingPhaseNow();

		if ( _queuedIsChain )
		{
			if ( phase is MeleeSwingPhase.Windup or MeleeSwingPhase.Release )
				return;

			// The release ended: chain into the next windup once MinAttackRecoverySeconds of the recovery has passed, the
			// rest of a longer recovery is skipped (Mark 2026-11-27: "if were chaining attacks we dont do the previous
			// attack's recovery phase"; 2026-12-29: at least .5 s between attacks "no matter what") - unless the host cut
			// the swing or put us in a lockout (blocked / chambered / stunned), then it is an ordinary buffered press.
			var sinceRecoveryEnd = now - OwnerRecoveryEndAt;
			if ( phase == MeleeSwingPhase.Recovery && now < OwnerReleaseEndAt + MinAttackRecoverySeconds )
				return;
			var chainable = phase == MeleeSwingPhase.Recovery || (sinceRecoveryEnd >= -0.02 && sinceRecoveryEnd <= 0.1);
			if ( !IsAttackLocked && chainable )
			{
				_hasQueuedAttackPress = false;
				TryFirePrimaryAttack( _queuedAttackSwingDir, "chained click", chained: true );
				return;
			}

			_queuedIsChain = false;
		}

		if ( now - _queuedAttackPressedAtSandbox > Math.Max( 0f, AttackInputBufferSeconds ) )
		{
			_hasQueuedAttackPress = false;
			return;
		}

		if ( phase != MeleeSwingPhase.None || IsAttackLocked || IsBlockPreventingAttack() )
			return;

		_hasQueuedAttackPress = false;
		TryFirePrimaryAttack( _queuedAttackSwingDir, "buffered click", chained: false );
	}

	void QueueAttackPress( byte swingDir, bool chain )
	{
		_hasQueuedAttackPress = true;
		_queuedAttackPressedAtSandbox = Time.NowDouble;
		_queuedAttackSwingDir = swingDir;
		_queuedIsChain = chain;
	}

	void ClearQueuedAttackPress() => _hasQueuedAttackPress = false;

	/// <summary>Owner: start the predicted timeline for a swing that just went out.</summary>
	void BeginOwnerSwingTimeline( ushort seq, float windup, bool chained, float directionScale = 1f )
	{
		_ownerSwingStep = (byte)(chained ? Math.Min( 250, _ownerSwingStep + 1 ) : 1);
		_ownerSwingWindup = windup;
		_ownerSwingWindupScale = AttackWindupScale;
		_ownerSwingDirectionScale = directionScale > 1e-3f ? directionScale : 1f;
		_ownerSwingTracking = true;
		_ownerSwingSeq = seq;
		_ownerSwingClickAt = Time.NowDouble;
		_ownerStrikeAt = _ownerSwingClickAt + windup;
		_ownerSwingHeavy = false;
		_ownerSwingCharging = false;
		_ownerHeavyFlashPlayed = false;
		_ownerSwingRiposte = !chained && RiposteWindowOpen;
		_ownerSwingCounter = false;
		// The host's own pawn shares this window with the host intake, which consumes it (HostSubmitPlayerSwing): clearing
		// it here first - before the click reached the intake - gave the host's own riposte the class windup.
		if ( !chained && !IsServerSideForMeleeAuthority() )
			_riposteWindowUntilSandbox = 0;
	}

	/// <summary>Owner: drop the predicted swing (host reject / cancel, stun, feint).</summary>
	void ClearOwnerSwingTracking()
	{
		_ownerSwingTracking = false;
		_ownerSwingHolding = false;
		_ownerSwingCharging = false;
	}

	/// <summary>
	/// Owner: feint the swing in flight - at any point of its windup (a tapped light up to its release, a held light or a
	/// held heavy), else nothing. A held heavy feints on a Feint press bound apart from Morph, or when the attack button
	/// comes up while Feint is held (<see cref="TickOwnerHeavyHold"/>; Mark 2026-11-27: "check if left click was released
	/// before right, then its a feint"). A heavy already let go, or a special, is committed.
	/// </summary>
	bool OwnerTryFeint()
	{
		if ( OwnerSwingPhaseNow() != MeleeSwingPhase.Windup )
			return false;

		var heldHeavy = _ownerSwingHeavy && _ownerSwingHolding;
		if ( _ownerSwingHeavy && !heldHeavy )
			return false;

		// The way out of a held heavy never fails on the bar (the hold drain may have nearly emptied it; the host takes
		// what is left).
		var vitals = Components.Get<PlayerVitals>();
		if ( !heldHeavy && !PlayerCombatIsFree && vitals is not null && !vitals.CanAffordStamina( FeintStaminaCost ) )
			return false;

		var seq = _ownerSwingSeq;
		ClearOwnerSwingTracking();
		ClearQueuedAttackPress();
		ApplyAttackLock( FeintRecoverySeconds );
		var animation = Components.Get<PlayerAnimation>();
		animation?.CancelMeleeSwingSnap();

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			RpcHostFeint( seq );
		else
			HostTryFeint( seq );

		// The button counts as let go for this swing from here on: should the host refuse the feint (its clock already
		// past the cutoff), the swing still strikes instead of hanging as a heavy nobody holds.
		SubmitPrimaryAttackReleased( seq );
		LogCombatDiag( "CLIENT / OWNER", $"feint seq={seq}" );
		return true;
	}

	/// <summary>Owner: the predicted swing (any phase) still owns the arm — no guard until it ends (a feint aside).</summary>
	internal bool IsOwnerSwingHoldingGuard() => IsLocalCombatDriver() && OwnerSwingPhaseNow() != MeleeSwingPhase.None;

	// ------------------------------------------------------------------ host

	/// <summary>Host: the combo step of the swing in flight / just finished (0 = none), and its direction.</summary>
	byte _hostComboStep;

	/// <summary>Host: a player click that arrived while it could not fire yet (one stored press, the newest wins).</summary>
	bool _hostHasPending;
	AttackReleaseIntent _hostPendingIntent;
	double _hostPendingArrivedAt;
	string _hostPendingNote;

	/// <summary>Host: the chained swing to start the moment the current runtime hands over.</summary>
	bool _hostChainNext;

	/// <summary>Host: when the last swing's recovery ended (a chained click delayed by the round trip may still take it).</summary>
	double _hostLastRecoveryEndAt = double.NegativeInfinity;

	/// <summary>
	/// Host, a player's validated click (<see cref="CombatAuthority.ValidateAndApplyPrimaryMelee"/>): start it when the pawn
	/// is free, otherwise keep it as the single pending press (a chain claimed by the owner, or latency on a buffered one).
	/// </summary>
	internal AttackReleaseResult HostSubmitPlayerSwing( in AttackReleaseIntent intent, string swingNote )
	{
		if ( IsAuthoritativeMeleeBlocking )
			return HostReject( AttackReleaseDebugCode.RejectMeleeBusy, "guard is up" );

		// Started the moment it arrives: the click itself is one trip old (a buffered or chained click starts on the
		// host's own clock, which the first swing already lined up with the owner's).
		if ( _serverMeleeAttack is null && !IsAttackLocked )
			return HostTryStartPlayerSwing( intent, swingNote, chained: false, lateSeconds: HostOwnerLatencySeconds() );

		_hostHasPending = true;
		_hostPendingIntent = intent;
		_hostPendingArrivedAt = Time.NowDouble;
		_hostPendingNote = swingNote;
		LogMeleePhasePulse( "Swing buffered", $"seq={intent.IntentSequence} claimsChain={intent.ComboStep > 1} busy={(_serverMeleeAttack is not null ? "swing" : "locked")}" );
		return new AttackReleaseResult
		{
			Accepted = true,
			DebugCode = AttackReleaseDebugCode.OkMeleeSweepStarted,
			DebugDetail = $"buffered seq={intent.IntentSequence}"
		};
	}

	static AttackReleaseResult HostReject( int code, string detail ) =>
		new() { Accepted = false, DebugCode = code, DebugDetail = detail };

	/// <summary>Host: pay the light swing, pick the windup (chain / riposte / class) and start the runtime.</summary>
	AttackReleaseResult HostTryStartPlayerSwing( in AttackReleaseIntent intent, string swingNote, bool chained, float lateSeconds = 0f )
	{
		if ( IsActiveMainHandBroken() )
			return HostReject( AttackReleaseDebugCode.RejectMeleeBusy, "weapon broken" );

		var t = GetMeleeWeaponTimings();
		if ( !HostTrySpendCombatStamina( t.StaminaCost, afterBlock: false ) )
			return HostReject( AttackReleaseDebugCode.RejectInsufficientStamina, $"need {t.StaminaCost:0.#} stamina" );

		float windup;
		var riposte = false;
		var counter = false;
		if ( chained )
		{
			windup = t.WindupSeconds;
			_hostComboStep = (byte)Math.Min( 250, _hostComboStep + 1 );
		}
		else
		{
			// After a parry the window's first click is a counter: a heavy from the start on the riposte windup.
			counter = CounterWindowOpen && !IsWristBladeOut;
			riposte = !counter && RiposteWindowOpen;
			windup = riposte || counter ? t.RiposteWindupSeconds : t.WindupSeconds;
			_hostComboStep = 1;
		}

		_riposteWindowUntilSandbox = 0;
		ServerStartMeleeAttackAction( intent, Math.Max( 0f, lateSeconds ), swingNote, canTurnHeavy: !counter && !IsWristBladeOut, windupOverride: windup, comboStep: _hostComboStep,
			isRiposte: riposte, isCounter: counter );
		// A heavy from its first frame: every other peer gets the heavy glint now (the owner plays its own).
		if ( counter )
			ServerBroadcastHeavyReady();

		return new AttackReleaseResult
		{
			Accepted = true,
			DebugCode = AttackReleaseDebugCode.OkMeleeSweepStarted,
			DebugDetail = $"host swing seq={intent.IntentSequence} step={_hostComboStep} wind={windup:0.###}s chained={chained} riposte={riposte} counter={counter}"
		};
	}

	/// <summary>
	/// Host, when a swing's recovery runs out: the pending press chains when the owner fired it as a chain
	/// and it arrived after the chain window opened (the last <see cref="ChainInputWindowSeconds"/> of the release,
	/// less the round-trip slack). A chained press arriving up to the slack later still chains (<see cref="HostTickPendingSwing"/>).
	/// </summary>
	internal bool HostTryTakeChain( double releaseEndedAt, double recoveryEndedAt )
	{
		_hostLastRecoveryEndAt = recoveryEndedAt;
		if ( !_hostHasPending || _hostPendingIntent.ComboStep <= 1 )
			return false;

		// at least MinAttackRecoverySeconds between the release ending and the chained windup (Mark 2026-12-29)
		if ( Time.NowDouble < releaseEndedAt + MinAttackRecoverySeconds - 1e-4 )
			return false;

		var slack = Math.Max( 0f, HostLatencySlackSeconds );
		if ( _hostPendingArrivedAt < releaseEndedAt - Math.Max( 0f, ChainInputWindowSeconds ) - slack )
			return false;

		_hostChainNext = true;
		return true;
	}

	/// <summary>Host, every tick with no swing running: start the chained follow-up, or a pending press once the pawn is free.</summary>
	void HostTickPendingSwing()
	{
		if ( _serverMeleeAttack is not null || !_hostHasPending )
			return;

		// A chained press the round trip delayed past the recovery end still chains within the slack.
		var lateChain = !_hostChainNext && _hostPendingIntent.ComboStep > 1
		                && _hostComboStep > 0
		                && Time.NowDouble - _hostLastRecoveryEndAt <= Math.Max( 0f, HostLatencySlackSeconds )
		                && !IsAttackLocked && !IsAuthoritativeMeleeBlocking;
		if ( _hostChainNext || lateChain )
		{
			_hostChainNext = false;
			_hostHasPending = false;
			HostRunPending( chained: true );
			return;
		}

		var age = Time.NowDouble - _hostPendingArrivedAt;
		if ( age > Math.Max( 0f, AttackInputBufferSeconds ) + Math.Max( 0f, HostLatencySlackSeconds ) )
		{
			_hostHasPending = false;
			HostNotifyOwnerSwingDropped( _hostPendingIntent.IntentSequence, "buffered click expired" );
			return;
		}

		if ( IsAttackLocked || IsAuthoritativeMeleeBlocking )
			return;

		_hostHasPending = false;
		HostRunPending( chained: false );
	}

	void HostRunPending( bool chained )
	{
		var result = HostTryStartPlayerSwing( _hostPendingIntent, _hostPendingNote, chained );
		if ( !result.Accepted )
			HostNotifyOwnerSwingDropped( _hostPendingIntent.IntentSequence, result.DebugDetail );
	}

	/// <summary>Host: a press the owner already shows was dropped — tell it to let go of the predicted swing.</summary>
	void HostNotifyOwnerSwingDropped( ushort seq, string reason )
	{
		LogMeleePhasePulse( "Swing dropped", $"seq={seq} {reason}" );
		var result = HostReject( AttackReleaseDebugCode.RejectMeleeBusy, reason ?? "dropped" );
		if ( GameObject.Network is { Active: true } && !IsLocalCombatDriver() )
			RpcReceiveAttackReleaseResult( result );
		else
			OwnerOnSwingRejected( result );
	}

	/// <summary>Host: forget the combo and any stored press (guard up, stun, blocked swing).</summary>
	void HostResetExchange()
	{
		_hostComboStep = 0;
		_hostHasPending = false;
		_hostChainNext = false;
	}

	[Rpc.Host]
	void RpcHostFeint( ushort seq )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostTryFeint( seq );
	}

	/// <summary>Host: feint the swing in flight while it is still winding up (any point of the windup, a held heavy too).</summary>
	internal bool HostTryFeint( ushort seq )
	{
		var runtime = _serverMeleeAttack;
		if ( runtime is null || runtime.IntentSequence != seq )
			return false;

		if ( !runtime.CanFeint )
		{
			LogMeleePhasePulse( "Feint refused", $"seq={seq} past its windup" );
			return false;
		}

		HostTrySpendCombatStamina( FeintStaminaCost, afterBlock: false );
		ServerCancelMeleeAttack();
		HostResetExchange();
		ApplyAttackLock( FeintRecoverySeconds );
		HostBroadcastSwingCancelled();
		LogMeleePhasePulse( "Feint", $"seq={seq} lock {FeintRecoverySeconds:0.###}s" );
		return true;
	}

	/// <summary>
	/// Host: a landed melee hit stuns this pawn (the victim). Hard stuns inside the protection window do nothing
	/// (the damage still landed). A stun interrupts the victim's own swing and drops its stored press.
	/// <paramref name="lightProtectionSeconds"/> (the striking weapon's class row, small weapons only): a light stun does
	/// nothing when this pawn took a light stun less than that long ago - PlayerCombat.DirectionTiming.cs.
	/// </summary>
	/// <summary>
	/// Host, at a creature's death (its body now lies a minute instead of vanishing, Mark 2026-12-27): a swing still in
	/// flight is cut, so a dead body never lands the blow it was winding up.
	/// </summary>
	internal void HostCancelSwingForDeath()
	{
		if ( !TryGetHostSwing( out _ ) )
			return;
		ServerCancelMeleeAttack();
		HostBroadcastSwingCancelled();
	}

	internal bool HostTryStun( float seconds, bool hard, float lightProtectionSeconds = 0f )
	{
		// A landed hit breaks a raised guard (another side, the back arc): it needs a fresh press.
		HostBreakGuard();
		if ( seconds <= 1e-4f )
			return false;

		var now = Time.NowDouble;
		if ( hard )
		{
			if ( now - _lastHardStunAtSandbox < Math.Max( 0f, HardStunProtectionSeconds ) )
			{
				LogMeleePhasePulse( "Stun protected", $"{GameObject.Name} hard stun ignored ({now - _lastHardStunAtSandbox:0.###}s since the last)" );
				return false;
			}

			_lastHardStunAtSandbox = now;
		}
		else
		{
			if ( lightProtectionSeconds > 1e-4f && now - _lastLightStunAtSandbox < lightProtectionSeconds )
			{
				LogMeleePhasePulse( "Stun protected", $"{GameObject.Name} light stun ignored ({now - _lastLightStunAtSandbox:0.###}s since the last, window {lightProtectionSeconds:0.##}s)" );
				return false;
			}

			_lastLightStunAtSandbox = now;
		}

		if ( _serverMeleeAttack is not null )
		{
			ServerCancelMeleeAttack();
			HostBroadcastSwingCancelled();
		}

		HostResetExchange();
		HostHoldStaminaRegenAfterStagger( seconds );
		return true;
	}

	/// <summary>Host: no stamina regen until <see cref="VitalsAuthority.StaminaRegenDelayAfterStaggerSeconds"/> (1 s) after the stagger ends.</summary>
	void HostHoldStaminaRegenAfterStagger( float staggerSeconds )
	{
		if ( VitalsAuthority.Instance is { } auth && Components.Get<PlayerVitals>() is { } pv )
			auth.HostHoldStaminaRegen( pv, Math.Max( 0f, staggerSeconds ) + Math.Max( 0f, auth.StaminaRegenDelayAfterStaggerSeconds ) );
	}

	/// <summary>
	/// Host, this pawn just blocked a swing: a light gives the light block reaction then the riposte window, a heavy
	/// stuns the blocker (attacks locked, the guard stays) unless hard-stun protection holds.
	/// </summary>
	internal void HostOnBlockedSwing( bool attackerHeavy, in MeleeWeaponTimings attackerTimings )
	{
		if ( attackerHeavy )
		{
			// A heavy takes the initiative even through the guard: the next block (of a light) gives it back.
			HostStagger( "blocked a heavy" );
			var stun = attackerTimings.HeavyBlockStunSeconds;
			var now = Time.NowDouble;
			if ( stun <= 1e-4f || now - _lastHardStunAtSandbox < Math.Max( 0f, HardStunProtectionSeconds ) )
				return;

			_lastHardStunAtSandbox = now;
			HostApplyDefenseWindows( stun, 0f, stun );
			HostHoldStaminaRegenAfterStagger( stun );
			return;
		}

		// A blocked light resets the initiative: the riposte below winds up at its class speed.
		HostClearStagger( "blocked a light" );
		HostApplyDefenseWindows( LightBlockReactionSeconds, LightBlockReactionSeconds + RiposteWindowSeconds, 0f );
	}

	/// <summary>Host → owner: attack lock, riposte window and footwork stun after a block (the owner predicts none of these).</summary>
	/// <paramref name="counter"/>: the window came from a parry - its first click is a counter (PlayerCombat.ParryWindow.cs).
	void HostApplyDefenseWindows( float attackLockSeconds, float riposteWindowSeconds, float stunFootworkSeconds, bool counter = false )
	{
		ApplyDefenseWindowsLocal( attackLockSeconds, riposteWindowSeconds, stunFootworkSeconds, counter );
		if ( GameObject.Network is { Active: true } && Networking.IsHost && !IsLocalCombatDriver() )
			RpcOwnerDefenseWindows( attackLockSeconds, riposteWindowSeconds, stunFootworkSeconds, counter );
	}

	void ApplyDefenseWindowsLocal( float attackLockSeconds, float riposteWindowSeconds, float stunFootworkSeconds, bool counter )
	{
		var now = Time.NowDouble;
		ApplyAttackLock( attackLockSeconds );
		if ( riposteWindowSeconds > 1e-4f )
		{
			_riposteWindowUntilSandbox = now + riposteWindowSeconds;
			_riposteWindowIsCounter = counter;
		}
		if ( stunFootworkSeconds > 1e-4f )
			_stunFootworkUntilSandbox = Math.Max( _stunFootworkUntilSandbox, now + stunFootworkSeconds );
	}

	[Rpc.Owner]
	void RpcOwnerDefenseWindows( float attackLockSeconds, float riposteWindowSeconds, float stunFootworkSeconds, bool counter )
	{
		if ( Networking.IsHost )
			return;
		ApplyDefenseWindowsLocal( attackLockSeconds, riposteWindowSeconds, stunFootworkSeconds, counter );
	}

	/// <summary>Host → every peer: the swing was cut (feint, stun) — drop the cocked pose / strike, and the owner's prediction.</summary>
	void HostBroadcastSwingCancelled()
	{
		if ( GameObject.Network is { Active: true } && Networking.IsHost )
			RpcBroadcastSwingCancelled();
		else
			ApplySwingCancelledLocal();
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable | NetFlags.SendImmediate )]
	void RpcBroadcastSwingCancelled() => ApplySwingCancelledLocal();

	void ApplySwingCancelledLocal()
	{
		var animation = Components.Get<PlayerAnimation>();
		animation?.CancelMeleeSwingSnap();
		animation?.AbortMeleeAttackAnimClip( "swing cancelled" );
		_clientSwingTracePlayback = null;
		ClearMeleeAttackBasisFromIntent();
		if ( IsLocalCombatDriver() )
		{
			ClearOwnerSwingTracking();
			ClearQueuedAttackPress();
		}
	}

	/// <summary>
	/// Host → every peer: this swing was blocked or chambered and ended on contact. The strike clip is cut there and the
	/// weapon blends back to its carry (the guard, when it is held, once the blocked lockout lets it up), for a pawn and for
	/// a scav alike, so nobody sees the blade sweep on through the block.
	/// </summary>
	void HostBroadcastStrikeCutOnContact()
	{
		if ( GameObject.Network is { Active: true } && Networking.IsHost )
			RpcBroadcastStrikeCutOnContact();
		else
			ApplyStrikeCutOnContactLocal();
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable | NetFlags.SendImmediate )]
	void RpcBroadcastStrikeCutOnContact() => ApplyStrikeCutOnContactLocal();

	void ApplyStrikeCutOnContactLocal()
	{
		Components.Get<PlayerAnimation>()?.CutMeleeStrikeOnContact();
		GameObject.Root.Components.Get<EntityCombat>( FindMode.EverythingInSelfAndDescendants )?.CutStrikeOnContactLocal();
		_clientSwingTracePlayback = null;
	}

	/// <summary>Owner: the host refused / dropped a swing this machine already shows — let go of it.</summary>
	void OwnerOnSwingRejected( in AttackReleaseResult result )
	{
		ClearOwnerMeleeBusyExpect( $"reject {result.DebugCode}" );
		if ( !_ownerSwingTracking )
			return;

		ClearOwnerSwingTracking();
		ClearQueuedAttackPress();
		Components.Get<PlayerAnimation>()?.CancelMeleeSwingSnap();
	}

	// ------------------------------------------------------------------ combat_test hooks

	/// <summary>combat_test: the windup the host gave the swing in flight (-1 when none).</summary>
	internal float TestSwingWindupSeconds => _serverMeleeAttack?.WindupRemainingSeconds ?? -1f;

	/// <summary>combat_test: the host's combo step of the swing in flight / last finished.</summary>
	internal int TestComboStep => _hostComboStep;

	/// <summary>Host: a swing is in flight - wind-up (held or not), strike or recovery. Stamina does not regen during any of
	/// it, and the after-attack delay counts from the swing's END, not the click (Mark 2026-12-03: regen "starts
	/// immediately after swinging an attack"; before, only a held swing blocked it). <see cref="VitalsAuthority"/>.</summary>
	public bool IsSwingInFlightForAuthority => _serverMeleeAttack is not null;

	/// <summary>combat_test: the host's swing in flight is a heavy still held.</summary>
	internal bool TestSwingHeavyHolding => _serverMeleeAttack?.IsHeavyHolding == true;

	/// <summary>combat_test: the host's swing in flight is a light held past its windup, not yet a heavy.</summary>
	internal bool TestSwingCharging => _serverMeleeAttack?.IsCharging == true;

	/// <summary>combat_test: the host's swing in flight is a heavy (false once a morphed heavy let go early went light).</summary>
	internal bool TestSwingIsHeavy => _serverMeleeAttack?.IsHeavy == true;

	/// <summary>combat_test: <see cref="MeleeAttackTypes"/> of the host's swing in flight (255 when none).</summary>
	internal byte TestSwingAttackType => _serverMeleeAttack?.AttackType ?? 255;

	/// <summary>combat_test: the host phase of the swing in flight.</summary>
	internal MeleeSwingPhase TestSwingPhase => _serverMeleeAttack?.Phase ?? MeleeSwingPhase.None;

	/// <summary>combat_test: forget every exchange window between rounds (attack lock, riposte window, stun protection, stored press, guard recovery).</summary>
	internal void TestResetExchange()
	{
		HostResetExchange();
		_attackLockUntilSandbox = 0;
		_riposteWindowUntilSandbox = 0;
		_riposteWindowIsCounter = false;
		_stunFootworkUntilSandbox = 0;
		_blockedSwingFootworkUntilSandbox = 0;
		_lastHardStunAtSandbox = double.NegativeInfinity;
		_guardRecoveryUntilSandbox = double.NegativeInfinity;
		HostSetStagger( 0f );
	}

	// ------------------------------------------------------------------ stamina

	/// <summary>
	/// Host: spend combat stamina with the combat regen delay (after an attack / after a block). False when the pawn
	/// cannot pay. Infinite stamina (dev setting) always pays.
	/// </summary>
	internal bool HostTrySpendCombatStamina( float cost, bool afterBlock, bool alreadyReduced = false )
	{
		if ( cost <= 1e-4f )
			return true;

		var pv = Components.Get<PlayerVitals>();
		if ( pv is null )
		{
			// A scav: its own stamina bar, the player's regen delays.
			return HostEntityVitals is not { } entity || entity.HostTrySpendStamina( cost, CombatRegenDelaySeconds( afterBlock ) );
		}

		if ( !PlayerCombatUsesStamina )
			return true;                                        // a player's swings, feints and blocked hits are free

		// Endurance Assist (Mark 2026-12-23): the host's copy of the sockets lowers the spend (PlayerVitals.StaminaCostAfterAugments).
		// A per-frame slice of a drain comes in already reduced (its RATE was rounded, not the slice: HeavyHoldDrainRatePerSecond).
		var spend = alreadyReduced ? cost : pv.StaminaCostAfterAugments( cost );
		if ( VitalsAuthority.Instance is { } vAuth )
		{
			var delay = afterBlock ? vAuth.StaminaRegenDelayAfterBlockSeconds : vAuth.StaminaRegenDelayAfterAttackSeconds;
			return vAuth.TryApplyDeltas( GameObject, 0f, -spend, pv, regenDelaySeconds: delay );
		}

		return (pv.InfiniteStamina || pv.CurrentStamina + 1e-4f >= spend) && pv.RequestVitalsDelta( 0f, -spend );
	}

	/// <summary>The held heavy's drain per second after Endurance Assist (a scav: as authored).</summary>
	internal float HeavyHoldDrainRatePerSecond() =>
		Components.Get<PlayerVitals>() is { } pv ? pv.StaminaCostAfterAugments( HeavyHoldDrainPerSecond ) : HeavyHoldDrainPerSecond;

	// ------------------------------------------------------------------ footwork + turning

	/// <summary>The melee state the legs follow on this pawn's driver (<see cref="PlayerMovement.GetCombatFootworkScale"/>).</summary>
	public CombatFootworkState CurrentFootworkState
	{
		get
		{
			if ( IsHitReactionActive || Time.NowDouble < _stunFootworkUntilSandbox )
				return CombatFootworkState.Stunned;

			if ( Time.NowDouble < _blockedSwingFootworkUntilSandbox )
				return CombatFootworkState.BlockedSwing;

			if ( IsGuardShown )
				return CombatFootworkState.Blocking;

			if ( _serverMeleeAttack is { } runtime )
				return FootworkFor( runtime.Phase, runtime.IsHeavy || runtime.IsHeavyHolding );

			var phase = IsLocalCombatDriver() ? OwnerSwingPhaseNow() : MeleeSwingPhase.None;
			if ( phase != MeleeSwingPhase.None )
				return FootworkFor( phase, _ownerSwingHeavy );

			return IsInCombatRecovery && !IsPunchRecovery ? CombatFootworkState.Recovery : CombatFootworkState.None;
		}
	}

	static CombatFootworkState FootworkFor( MeleeSwingPhase phase, bool heavy ) => phase switch
	{
		MeleeSwingPhase.Windup => heavy ? CombatFootworkState.HeavyWindup : CombatFootworkState.LightWindup,
		MeleeSwingPhase.Release => heavy ? CombatFootworkState.HeavyRelease : CombatFootworkState.LightRelease,
		MeleeSwingPhase.Recovery => CombatFootworkState.Recovery,
		_ => CombatFootworkState.None
	};

	/// <summary>
	/// Damage scale of a swing of <paramref name="attackType"/> whose body turns at <paramref name="bodyTurnDegreesPerSecond"/>
	/// (signed, + = left) while the pawn moves sideways at <paramref name="leftMetersPerSecond"/> (signed, + = toward its
	/// left). A right swing travels right → left, i.e. toward +yaw and the pawn's left; a left swing the other way; an
	/// overhead does not travel sideways (1). Pawns without a body tracker (scavs) never scale.
	/// </summary>
	internal float TurnDamageScale( byte attackType, float bodyTurnDegreesPerSecond, float leftMetersPerSecond = 0f )
	{
		var travel = attackType == MeleeAttackTypes.Right ? 1f : attackType == MeleeAttackTypes.Left ? -1f : 0f;
		if ( travel == 0f || Components.Get<PlayerMovement>( FindMode.EverythingInSelf ) is not { } movement )
			return 1f;

		var turnShare = bodyTurnDegreesPerSecond / Math.Max( 1f, movement.BodyTurnDegreesPerSecond );
		var stepShare = leftMetersPerSecond / Math.Max( 0.1f, movement.RunSpeedMetersPerSecond );
		var share = Math.Clamp( travel * (turnShare + stepShare), -1f, 1f );
		return share >= 0f
			? 1f + share * (Math.Max( 1f, TurnDamageMaxScale ) - 1f)
			: 1f + share * (1f - Math.Clamp( TurnDamageMinScale, 0f, 1f ));
	}

	/// <summary>Host: the turn damage scale the last landed hit of this pawn's swing was dealt with (combat_test).</summary>
	internal float LastTurnDamageScale { get; set; } = 1f;

	/// <summary>Unwrapped body yaw of this pawn (its swing basis turns with it); NaN for pawns without one (scavs).</summary>
	internal float SwingBodyYawUnwrapped() =>
		Components.Get<PlayerMovement>( FindMode.EverythingInSelf ) is { } movement ? movement.BodyYawUnwrapped : float.NaN;

	/// <summary>Meters <paramref name="worldDelta"/> covers toward this pawn's left (+ = left); 0 for pawns without a body tracker.</summary>
	internal float SwingMetersTowardLeft( Vector3 worldDelta ) =>
		Components.Get<PlayerMovement>( FindMode.EverythingInSelf ) is { } movement ? movement.MetersTowardBodyLeft( worldDelta ) : 0f;
}
