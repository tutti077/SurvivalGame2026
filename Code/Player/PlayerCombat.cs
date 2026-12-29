using System;

namespace Survival;

public readonly struct CombatButtonIntentSnapshot
{
	public bool IsHeld { get; init; }
	public float HoldDurationSeconds { get; init; }

	public DateTime? PressedUtc { get; init; }
	public double? PressedGlobalSeconds { get; init; }
	public double? PressedSandboxTimeNowDouble { get; init; }

	public DateTime? ReleasedUtc { get; init; }
	public double? ReleasedGlobalSeconds { get; init; }
	public double? ReleasedSandboxTimeNowDouble { get; init; }

	public Vector3? ViewDirectionOnPress { get; init; }
	/// <summary>Look direction at button release — used server-side vs press for swing/camera alignment.</summary>
	public Vector3? ViewDirectionOnRelease { get; init; }
	public Vector3? CameraPositionOnPress { get; init; }
	public Vector3? CameraPositionOnRelease { get; init; }
}

/// <summary>Post-release press cooldown only (attack and block use the same rules shape).</summary>
public readonly struct CombatChannelRules
{
	public float CooldownAfterValidReleaseSeconds { get; init; }
}

[Title( "Player Combat" )]
public partial class PlayerCombat : Component
{
	const string CombatClientLogVersion = "press-fire-v4";

	/// <summary>Host-synced: an event takes this pawn out of combat (the hub's arena cameraman) — no attacks, bow, bola or shove.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool EventNoCombat { get; private set; }

	public void HostSetEventNoCombat( bool on )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;
		EventNoCombat = on;
	}

	/// <summary>Hands off combat: driving a vehicle, sitting in the arena stands, inside the stasis pod, or <see cref="EventNoCombat"/>.</summary>
	bool IsHandsOffCombat =>
		EventNoCombat || Components.Get<PlayerMovement>() is { IsSeatedHandsOff: true } or { PodLocked: true };

	// --- Debug (inspector toggles at top) ---

	[Property, Group( "Combat — Debug" )] public bool ShowCombatInputDebug { get; set; } = true;

	[Property, Group( "Combat — Debug" )] public bool LogCombatNetworkingToConsole { get; set; }

	/// <summary>Owner: logs predicted primary-attack stamina (hold vs formula cost) when the swing window submits to the host.</summary>
	[Property, Group( "Combat — Debug" )] public bool LogAttackStaminaDebug { get; set; }

	[Property, Group( "Combat — Debug" )] public bool LogMeleeSweepHitsToConsole { get; set; }

	/// <summary>Draws attack-path overlay lines/spheres (blue / yellow / red). Gameplay sampling uses <see cref="MeleeAttackArcDegreeStep"/> regardless.</summary>
	[Property, Group( "Combat — Debug" ), Title( "Attack path overlay draw" )]
	public bool MeleeDebugDrawEnabled { get; set; }

	[Property, Group( "Combat — Debug" ), Title( "Overlay spheres at path samples" )]
	public bool MeleeDebugDrawSamplePointsEnabled { get; set; }

	/// <summary>Extra rays while turning mid-swing (one per degree of yaw at a fixed arc point). Usually off — use arc fan only.</summary>
	[Property, Group( "Combat — Debug" ), Title( "Rotation spoke overlay" )]
	public bool MeleeDebugDrawRotationSpokes { get; set; } = false;

	/// <summary>How long each overlay line/sphere stays on screen (seconds).</summary>
	[Property, Group( "Combat — Debug" ), Title( "Overlay persist (s)" )]
	public float MeleeDebugOverlayDuration { get; set; } = 1f;

	/// <summary>Duration passed to <see cref="DebugOverlay"/> for attack path overlay draws.</summary>
	internal float GetMeleeDebugOverlayDrawDuration() => Math.Max( 0.008f, MeleeDebugOverlayDuration );

	/// <summary>
	/// When networked and host, after a swing starts, broadcasts intent so clients can draw the same path overlay (visual only).
	/// </summary>
	[Property, Group( "Combat — Debug" ), Title( "Clients replicate swing path (slash ribbon + overlay)" )]
	public bool ClientMeleeSwingTraceDebug { get; set; } = true;

	[Property, Group( "Input" )] public string PrimaryAttackAction { get; set; } = "Attack1";
	[Property, Group( "Input" )] public string BlockAction { get; set; } = "Attack2";

	/// <summary>The feint action (<see cref="ControlActions"/>; right click by default, shared with Block). Not a [Property]:
	/// prefab instances saved before it existed would load it empty.</summary>
	public const string FeintAction = "Feint";

	/// <summary>The heavy morph action (right click by default, shared with Block and Feint). Not a [Property], as above.</summary>
	public const string MorphAction = "Morph";

	[Property, Group( "Combat — Server validation" )] public float ServerEyeHeight { get; set; } = 64f;

	/// <summary>Scene <see cref="CombatAuthority"/> (e.g. on your network manager). If unset, <see cref="CombatAuthority.Instance"/> is used when enabled.</summary>
	[Property, Group( "Combat — Networking" )] public CombatAuthority HostCombatAuthority { get; set; }

	/// <summary>Authoritative weapon damage before camera/swing alignment (server multiplies that next).</summary>
	[Property, Group( "Combat — Melee" )] public float MeleeWeaponBaseDamage { get; set; } = 8f;

	/// <summary>
	/// Timing class used when nothing with a <c>weaponClass</c> is equipped (bare hands, entities, training dummies).
	/// Weapon-in-hand timings come from <c>data/melee_weapon_classes.json</c> via the equipped item's <c>weaponClass</c>.
	/// </summary>
	[Property, Group( "Combat — Melee" ), Title( "Fallback weapon class" )]
	public string FallbackWeaponClass { get; set; } = MeleeWeaponClassCatalog.DefaultClassId;

	EntityCombat _entityCombat;
	bool _entityCombatLooked;

	/// <summary>The weapon profile an entity's <see cref="EntityCombat"/> holds (looked up once); empty on a player pawn.</summary>
	string EntityWeaponProfileId() => OwnEntityCombat()?.WeaponProfileId ?? string.Empty;

	/// <summary>The <see cref="EntityCombat"/> driving this fighter (looked up once); null on a player pawn.</summary>
	EntityCombat OwnEntityCombat()
	{
		if ( !_entityCombatLooked )
		{
			_entityCombatLooked = true;
			_entityCombat = Components.Get<EntityCombat>();
		}

		return _entityCombat.IsValid() ? _entityCombat : null;
	}

	string _resolvedTimingsEquippedId;
	int _resolvedTimingsCatalogVersion = -1;
	MeleeWeaponTimings _resolvedTimings;

	/// <summary>
	/// Timings for the weapon currently in hand: equipped item → <c>weaponClass</c> →
	/// <see cref="MeleeWeaponClassCatalog"/> profile (+ per-weapon overrides). Cached until the
	/// equipped item or the catalog changes.
	/// </summary>
	float _timingsFrameStamp = -1f;
	MeleeWeaponTimings _timingsThisFrame;

	/// <summary>
	/// The weapon in hand as this machine knows it: the host and the owner read the pawn's own slots; any other peer has no
	/// slots for it and reads the host's synced main-hand id - without it a client resolved every other pawn to the fallback
	/// class, so its slash ribbon (and the red marker's reach) ignored the weapon's own reach. An entity (scav) has no
	/// equipment slots: its weapon is the one its EntityCombat holds - without this a scav swung the bare class reach (1.54 m)
	/// around a 0.68 m club.
	/// </summary>
	string ResolveMeleeEquippedId()
	{
		var equippedId = GameObject.Network is { Active: true } && GameObject.IsProxy && !Networking.IsHost
			? Components.Get<PlayerEquipment>()?.NetworkedMainHandResourceId ?? string.Empty
			: string.Empty;
		if ( string.IsNullOrWhiteSpace( equippedId ) )
			equippedId = Components.Get<PlayerEquippedItem>()?.EquippedResourceId ?? string.Empty;
		if ( string.IsNullOrWhiteSpace( equippedId ) )
			equippedId = EntityWeaponProfileId();
		return equippedId;
	}

	public MeleeWeaponTimings GetMeleeWeaponTimings()
	{
		// Hot path: called per arc sample during a swing (hundreds/frame). Resolve at most once per
		// frame — inspector tuning still applies on the very next frame.
		if ( _timingsFrameStamp == Time.Now )
			return _timingsThisFrame;

		var equippedId = ResolveMeleeEquippedId();

		// Inspector library present → resolve LIVE every call so play-mode tuning hits the next
		// swing immediately. The cache only serves the JSON-file path.
		var liveLibrary = MeleeWeaponTimingLibrary.Instance is { } lib && lib.IsValid();
		if ( !liveLibrary )
		{
			MeleeWeaponClassCatalog.EnsureLoaded();
			if ( _resolvedTimingsCatalogVersion == MeleeWeaponClassCatalog.Version
			     && string.Equals( _resolvedTimingsEquippedId, equippedId, StringComparison.OrdinalIgnoreCase ) )
			{
				_timingsThisFrame = _resolvedTimings;
				_timingsFrameStamp = Time.Now;
				return _resolvedTimings;
			}
		}

		string classId = null;
		MeleeTimingOverridesData overrides = null;
		if ( EquipmentCatalog.TryGet( equippedId, out var profile ) && profile is not null )
		{
			classId = profile.WeaponClass;
			overrides = profile.MeleeOverrides;
		}

		if ( string.IsNullOrWhiteSpace( classId ) )
			classId = FallbackWeaponClass;

		var resolved = MeleeWeaponClassCatalog.Resolve( classId, overrides );
		if ( !liveLibrary )
		{
			_resolvedTimings = resolved;
			_resolvedTimingsEquippedId = equippedId;
			_resolvedTimingsCatalogVersion = MeleeWeaponClassCatalog.Version;
		}

		_timingsThisFrame = resolved;
		_timingsFrameStamp = Time.Now;
		return resolved;
	}

	[Property, Group( "Combat — Melee (attack action)" )] public GameObject MeleeBladeTip { get; set; }

	[Property, Group( "Combat — Melee (attack action)" )] public GameObject MeleeBladeHeel { get; set; }

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Show windup direction telegraph" )]
	public bool ShowMeleeAttackWindupTelegraph { get; set; }

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Windup telegraph line thickness" )]
	public float MeleeWindupTelegraphThickness { get; set; } = 6f;

	/// <summary>Click → damage seconds for the equipped weapon class (the cocked pose hangs this long).</summary>
	public float GetMeleeWindupSeconds() =>
		GetMeleeWeaponTimings().WindupSeconds;

	/// <summary>Damage-swoop seconds for the equipped weapon class.</summary>
	public float GetMeleeActiveSeconds() =>
		GetMeleeWeaponTimings().ActiveSeconds;

	/// <summary>
	/// Reach in engine units for this attack type. A weapon with a measurable held model: derived from its blade
	/// (<see cref="SwordStrikeBlade.ReachUnitsForBlade"/>), the same length the strike tip uses. Anything else (fists, a
	/// torch): the class meters, converted once per pawn (BodyHeight/1.8).
	/// </summary>
	public float GetMeleeAttackRangeUnits( byte attackType )
	{
		GetMeleeBladeUnits();
		if ( _bladeMeasured )
			return SwordStrikeBlade.ReachUnitsForBlade( _bladeUnits, GetPawnUnitsPerMeter() );

		var t = GetMeleeWeaponTimings();
		var meters = attackType is MeleeAttackTypes.Forward or MeleeAttackTypes.Stab
			? t.ReachForwardMeters
			: t.ReachLateralMeters;
		return meters * GetPawnUnitsPerMeter();
	}

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Hit volume thickness" )]
	public float MeleeHitVolumeThickness { get; set; } = 2f;

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Sweep substep length" )]
	public float MeleeSweepSubstepLength { get; set; } = 12f;

	/// <summary>Combat damage multiplier on every swing (normally <see cref="MeleeCombatDamageMultiplier.Standard"/>).</summary>
	[Property, Group( "Combat — Melee" ), Title( "Base combat damage multiplier" )]
	public float MeleeBaseCombatDamageMultiplier { get; set; } = MeleeCombatDamageMultiplier.Standard;

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Allow multiple hits per attack" )]
	public bool MeleeAllowMultipleHitsPerAttack { get; set; }

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Max targets hit" )]
	public int MeleeMaxTargetsHit { get; set; } = 1;

	/// <summary>
	/// Debug overlay density along the attack path and per degree of body turn (1 = 15 rays between two baked clip frames,
	/// <see cref="MeleeAttackPath.GetArcPathSampleCount"/>; one ray per degree of turn). Overlay lines use <see cref="MeleeDebugDrawEnabled"/>.
	/// </summary>
	[Property, Group( "Combat — Melee (attack action)" ), Title( "Attack arc degree step" )]
	public float MeleeAttackArcDegreeStep { get; set; } = 1f;

	internal float GetMeleeAttackArcDegreeStep() => Math.Max( 1f, MeleeAttackArcDegreeStep );

	/// <summary>The swing's pitch pivot (shoulder height) as an offset from <see cref="ServerEyeHeight"/>: the camera pitch
	/// tips the whole baked strike path about it (<see cref="MeleeAttackPath.GetPitchPivotHeightLocal"/>).</summary>
	[Property, Group( "Combat — Melee (attack action)" ), Title( "Swing pivot height (from eye)" )]
	public float MeleeAttackZaxisStart { get; set; } = -10f;

	/// <summary>Runtime only: raises (+) or lowers the whole hit path and its pivot, units - an entity aiming its swing at a
	/// shorter or taller target (<see cref="EntityCombat"/>, <see cref="TrainingDummyAttackTelegraph"/>). The clip is not moved.</summary>
	public float MeleeAttackPathVerticalOffset { get; set; }

	/// <summary>
	/// The held weapon's blade beyond the fist, units: the equipped item's <c>heldModel</c> measured by
	/// <see cref="HeldModelFit"/>, held <see cref="PlayerAnimation.MeleeDemoStickGripAlongLength"/> up from the butt (an
	/// entity: <see cref="EntityCombat.SwordGripAlongLength"/>). The strike tip sits this far along the clip's blade.
	/// </summary>
	public float GetMeleeBladeUnits()
	{
		var id = ResolveMeleeEquippedId();
		if ( _bladeUnitsResolved && string.Equals( _bladeUnitsEquippedId, id, StringComparison.OrdinalIgnoreCase ) )
			return _bladeUnits;

		var model = EquipmentCatalog.TryGet( id, out var profile ) ? profile?.HeldModel : null;
		if ( !IsEntityFighter )
		{
			// A player: the blade the player model draws (PlayerStrikeBlade: the model's length less the handle below the
			// grip bone; a fist is its own blade). Fists and model-less items keep the class reach for AI / tooltips.
			var classId = GetMeleeWeaponTimings().ClassId ?? "";
			var ok = PlayerStrikeBlade.TryBladeUnits( classId, model, out _bladeUnits );
			_bladeMeasured = ok && PlayerStrikeBlade.WeaponSet( classId, model ) != 5;
			if ( !ok )
				_bladeUnits = SwordStrikeBlade.FallbackBladeUnits;
		}
		else
		{
			_bladeMeasured = SwordStrikeBlade.TryHeldBladeUnits( model, GetMeleeGripAlong(), out _bladeUnits );
			if ( !_bladeMeasured )
				_bladeUnits = SwordStrikeBlade.FallbackBladeUnits;
		}

		_bladeUnitsEquippedId = id;
		_bladeUnitsResolved = true;
		return _bladeUnits;
	}

	/// <summary>The held weapon butt to head, in pawn units (the blade plus the handle below the fist): keyed shaft moves.</summary>
	public float GetMeleeWeaponLengthUnits() => GetMeleeBladeUnits() / MathF.Max( 0.1f, 1f - GetMeleeGripAlong() );

	float GetMeleeGripAlong() =>
		Components.Get<PlayerAnimation>() is { } anim ? anim.MeleeDemoStickGripAlongLength : EntityCombat.SwordGripAlongLength;

	/// <summary>The equipped melee item's held model path ("" for bare hands and model-less items).</summary>
	internal string MeleeHeldModelPath =>
		EquipmentCatalog.TryGet( ResolveMeleeEquippedId(), out var profile ) ? profile?.HeldModel ?? "" : "";

	/// <summary>The equipped item's damaging head, units back from the tip (0: none set - the class's heel fraction).</summary>
	internal float MeleeStrikeHeadUnits =>
		EquipmentCatalog.TryGet( ResolveMeleeEquippedId(), out var profile ) && profile is { StrikeHeadMeters: > 0f }
			? profile.StrikeHeadMeters * GetPawnUnitsPerMeter()
			: 0f;

	/// <summary>Reach in meters an item would have in this pawn's hand (the tooltip): from its held model when that
	/// measures, else <paramref name="classReachMeters"/>.</summary>
	public float GetMeleeReachMetersForModel( string heldModel, float classReachMeters )
	{
		var unitsPerMeter = GetPawnUnitsPerMeter();
		return unitsPerMeter > 0f && SwordStrikeBlade.TryHeldBladeUnits( heldModel, GetMeleeGripAlong(), out var blade )
			? SwordStrikeBlade.ReachUnitsForBlade( blade, unitsPerMeter ) / unitsPerMeter
			: classReachMeters;
	}

	float _bladeUnits;
	bool _bladeMeasured;
	string _bladeUnitsEquippedId;
	bool _bladeUnitsResolved;

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Swing min pitch (° look-up cap)" )]
	public float MeleeSwingMinPitchDegrees { get; set; } = -50f;

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Swing max pitch (° look-down cap)" )]
	public float MeleeSwingMaxPitchDegrees { get; set; } = 50f;

	/// <summary>
	/// How fast a committed swing's pitch follows the look up / down through the windup and the strike (Mark 2026-12-02:
	/// "attacks should be able to move up/down as you swing in the 200ms chunk so you can look at people as they move").
	/// Capped so a mouse flick tilts the arc, never sweeps it; the recovery keeps the pitch the strike ended on. 0 = the
	/// pitch stays where the click put it.
	/// </summary>
	/// <summary>
	/// The look pitch (degrees, + down) the chase camera rests at most of the time: the middle of the band that throws the
	/// standard swing. "Level" for a swing is this, not a camera level with the world (Mark 2026-12-13: "it doesnt know
	/// what level is" - the camera he plays at looks about 20 degrees down on the player).
	/// </summary>
	[Property, Group( "Combat — Melee (attack action)" ), Title( "Resting look pitch (° down)" ), Range( -30f, 60f ), Step( 1f )]
	public float MeleeNeutralLookDegrees { get; set; } = 20f;

	/// <summary>
	/// A look within this many degrees of <see cref="MeleeNeutralLookDegrees"/> throws the standard swing, as the clip has
	/// it; every degree past that tips the swing one degree (Mark 2026-12-13: "minimal variation" near the usual camera,
	/// angling up or down only once the look is well off it). The crosshair is for the grapple, not the blade.
	/// </summary>
	[Property, Group( "Combat — Melee (attack action)" ), Title( "Standard swing band (° either side)" ), Range( 0f, 60f ), Step( 1f )]
	public float MeleeLevelLookDegrees { get; set; } = 12f;

	[Property, Group( "Combat — Melee (attack action)" ), Title( "Swing pitch follow (°/s)" ), Range( 0f, 720f ), Step( 10f )]
	public float MeleeSwingPitchFollowDegreesPerSecond { get; set; } = 180f;



	/// <summary>Strikes: the swept heel sits this share of the blade up from the fist (the tip is the other capsule).</summary>
	[Property, Group( "Combat — Melee (attack action)" )] public float MeleeBladeHeelFraction { get; set; } = 0.22f;

	/// <summary>Filled when the host finishes the phased sweep (after windup/active/recovery).</summary>
	public MeleeSweepOutcomeSummary LastMeleeSweepSummary { get; private set; }

	[Property, Group( "Combat — Swing from look" )] public float SwingAxisDeadzone { get; set; } = 0.02f;

	/// <summary>
	/// When true, inverts left/right attack selection (southpaw). Forward overhead is unchanged.
	/// Only read when resolving attack type at attack start — not re-read mid-swing.
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public bool SouthpawSwing { get; set; }

	/// <summary>If true, treat negative <see cref="Input.MouseDelta"/>.y (mouse moved up the screen) as look-up for <see cref="SwingDirs.Up"/>.</summary>
	[Property, Group( "Combat — Swing from look" )] public bool SwingInvertLookYForUp { get; set; } = true;

	/// <summary>
	/// Minimum |accumulated evidence| (pixels) on an axis before it can steer the teardrop; raise to reduce jitter.
	/// Compared against the time-decayed pixel accumulator, not a single frame's <see cref="Input.MouseDelta"/>.
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingLiveMicroMotionPixels { get; set; } = 0.9f;

	/// <summary>
	/// Stronger axis must exceed the weaker by this ratio in the decayed evidence before the cardinal may change (stops flicker when |x|≈|y|).
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingLiveAxisWinRatio { get; set; } = 1.42f;

	/// <summary>
	/// Minimum |dominant-axis evidence| (pixels, time-decayed) toward a new cardinal before the teardrop / live dir actually flips.
	/// This is a pure pixel gate — the integration is framerate-independent via <see cref="SwingEvidenceDecaySeconds"/>.
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingFlipCommitPixels { get; set; } = 7f;

	/// <summary>
	/// Time constant (seconds) for the exponential decay of the per-channel pixel evidence accumulator.
	/// Larger = more inertia / less flicker, smaller = more responsive. ~0.15–0.25s feels good for mouse aim.
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingEvidenceDecaySeconds { get; set; } = 0.18f;

	/// <summary>Screen-space length (pixels) below which mouse delta is ignored for swing evidence / teardrop (not post-release drag).</summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingMouseEvidenceDeadzonePixels { get; set; } = 2.25f;

	/// <summary>Max pixels of movement applied to swing evidence in one frame (same direction as raw delta; stops spikes from flipping cardinals).</summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingMouseEvidenceMaxStepPixels { get; set; } = 26f;

	/// <summary>
	/// Real-time minimum hold (milliseconds) between cardinal flips. Hard anti-oscillation guard; lateral L↔R flips use 1.5× this.
	/// Framerate-independent: at any FPS the cardinal can change at most ~(1000 / this) times per second.
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingMinFlipHoldMs { get; set; } = 60f;

	/// <summary>
	/// Extra commit pixels required when flipping <b>Left ↔ Right</b> (on top of <see cref="SwingFlipCommitPixels"/>), so lateral wobble doesn’t snap instantly back and forth.
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingLateralFlipExtraPixels { get; set; } = 12f;

	/// <summary>
	/// When already on <b>L/R</b>, treat upward diagonals as <see cref="SwingDirs.Up"/> if <c>|up| ≥ |horizontal| × ratio</c>
	/// — lower than <see cref="SwingLiveAxisWinRatio"/> so uppercuts (e.g. left → top-right) don’t stick on <b>R</b>.
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingUpFromSideWinRatio { get; set; } = 1.04f;

	/// <summary>
	/// Scale for <see cref="SwingFlipCommitPixels"/> when flipping <b>L/R → Up</b> (&lt; 1 = easier / faster to commit to an upper swing).
	/// </summary>
	[Property, Group( "Combat — Swing from look" )] public float SwingFlipCommitUpFromSideMul { get; set; } = 0.42f;

	[Property, Group( "Combat — Server validation" )]
	public bool EnableServerPrimaryAttackValidation { get; set; } = true;

	public AttackReleaseResult LastServerAttackResult { get; private set; }

	/// <summary>Client-only predicted hit target after swing window (same trace path as host; no damage).</summary>
	public Guid LastLocalPredictedHitForVfx { get; private set; }

	public CombatButtonIntentSnapshot Block => _block.Snapshot;

	readonly CombatChannel _block = new();

	ushort _attackIntentSequence;
	string _combatNetDiag = "—";

	bool _combatAuthorityDiagComplete;

	/// <summary>
	/// Per-hold sum of raw <see cref="Input.MouseDelta"/> (screen pixels) while the block button is down.
	/// Pure mouse delta — independent of pawn movement, strafing, or camera world rotation, so L/R/U
	/// classification reflects *only* what the player flicked with the mouse during the hold.
	/// </summary>
	Vector2 _blockLookAccum;
	bool _wasBlockButtonDownLastFrame;
	bool _wasBlockInputDownLastFrame;
	bool _wasFeintInputDownLastFrame;
	bool _wasMorphInputDownLastFrame;

	/// <summary>Live L/R/U from mouse evidence — block preview uses screen-aligned cardinals; attack stores mirrored L/R for combat.</summary>
	byte _primaryLiveSwingDir = SwingDirs.Up;

	/// <summary>anim_test: the pawn keeps PlayerCombat running (the stance reads it) but reads no input.</summary>
	internal bool InputSuppressedForTests { get; set; }

	/// <summary>anim_test: set the live aim side as mouse movement would (no input is read on the test pawn).</summary>
	internal void TestSetLiveSwingDir( byte dir )
	{
		_primaryLiveSwingDir = dir;
	}

	/// <summary>Attack type the next Attack1 click would start (the live cursor solve) — the animation rests the sword on that side's shoulder.</summary>
	public byte LivePrimaryAttackType =>
		ResolveAttackTypeFromCursorDir( _primaryLiveSwingDir );
	byte _blockLiveSwingDir = SwingDirs.Up;

	/// <summary>Time-decayed signed pixel evidence (screen-space; y positive = mouse moved down) — framerate-independent input to the classifier.</summary>
	Vector2 _primarySwingEvidence;
	Vector2 _blockSwingEvidence;
	/// <summary><see cref="RealTime.GlobalNow"/> of the last committed cardinal flip; gated by <see cref="SwingMinFlipHoldMs"/>.</summary>
	double _primaryLastFlipRealSeconds;
	double _blockLastFlipRealSeconds;

	/// <summary>Previous combat yaw while blocking — used to rotate swing evidence so look does not morph guard.</summary>
	float _blockGuardPrevYaw;
	bool _blockGuardYawTracking;

	Vector2 _blockReleaseSwingXz;
	float _blockReleaseSwingVerticalHint;
	byte _blockReleaseSwingDir;

	/// <summary>Direction the click locked (L / R / U) — the swing commits on the click, so this is the swing direction.</summary>
	byte _lockedPrimaryAttackSwingDir;
	/// <summary>Attack1 clicked while a swing runs — chained at the release end or kept for <see cref="AttackInputBufferSeconds"/>, in the direction locked at that click.</summary>
	bool _hasQueuedAttackPress;
	double _queuedAttackPressedAtSandbox;
	byte _queuedAttackSwingDir;

	// Owner: the swing this client last clicked — held past the light windup it charges and strikes on release, held to
	// the heavy windup it turns heavy (owner predicts the hang; the host decides from when the release reached it).
	bool _primaryWasDownLastFrame;
	bool _ownerSwingTracking;
	ushort _ownerSwingSeq;
	double _ownerSwingClickAt;
	bool _ownerSwingHolding;
	/// <summary>Owner: the light windup ran out with the button still down - the swing charges and strikes on release (a heavy at the heavy windup).</summary>
	bool _ownerSwingCharging;
	bool _ownerSwingHeavy;
	bool _ownerHeavyFlashPlayed;

	// Host: the last swing whose owner let go before the light windup ended (that swing stays light).
	ushort _hostReleasedSeq;
	bool _hostReleasedValid;
	/// <summary>Host: when the newest button release reached it (a charged light's damage is read at that moment).</summary>
	internal double HostPrimaryAttackReleasedAtSandbox { get; private set; }
	/// <summary>Owner expects the host melee action to still be running (online clients without local runtime).</summary>
	bool _ownerExpectsHostMeleeBusy;

	/// <summary><see cref="Time.NowDouble"/> when <see cref="_ownerExpectsHostMeleeBusy"/> was last set true.</summary>
	double _ownerExpectsHostMeleeBusySince;

	/// <summary>
	/// Safety: if RpcOwner sweep-complete / reject is dropped, unlock Attack1 after this many seconds
	/// (covers full windup+active+recovery with margin).
	/// </summary>
	const float OwnerExpectsHostMeleeBusyTimeoutSeconds = 2.75f;

	/// <summary>When set, non-local attack/block paths use intent yaw instead of pawn body rotation.</summary>
	float? _meleeIntentBasisYawOverride;
	/// <summary>Unwrapped body yaw (<see cref="PlayerMovement.BodyYawUnwrapped"/>) when the swing committed — the body's turn since then carries the arc; NaN on pawns without a body tracker (scavs).</summary>
	float _meleeSwingBodyYaw0 = float.NaN;
	bool _meleeIntentPitchCaptured;
	float _meleeIntentStartPitchDegrees;
	/// <summary>Synced eye pitch when the swing committed; NaN on pawns without a <see cref="PlayerController"/>.</summary>
	float _meleeSwingEyePitch0 = float.NaN;
	/// <summary>Rate-capped pitch the swing has followed the look by since the click (added to the committed pitch).</summary>
	float _meleeSwingPitchFollow;
	float _meleeSwingPitchFollowTime;
	bool _meleeSwingPitchFrozen;

	bool _windupTelegraphActive;
	byte _windupTelegraphAttackType;
	float _windupTelegraphBasisYaw;
	bool _lastSentWindupTelegraphActive;
	byte _lastSentWindupTelegraphAttackType;
	float _lastSentWindupTelegraphBasisYaw;
	bool _lastSentWindupTelegraphValid;
	bool _lastBroadcastWindupTelegraphActive;
	byte _lastBroadcastWindupTelegraphAttackType;
	float _lastBroadcastWindupTelegraphBasisYaw;
	bool _lastBroadcastWindupTelegraphValid;

	internal bool IsLocalCombatDriver()
	{
		if ( GameObject.IsProxy )
			return false;

		if ( GameObject.Network is { Active: true } n )
		{
			if ( n.Owner is null )
			{
				if ( !Networking.IsHost )
					return false;
			}
			else if ( !n.IsOwner )
				return false;
		}

		// Only pawns with an enabled PlayerController read global Input (not training dummies / combat-only props).
		var controller = GameObject.Components.Get<PlayerController>();
		return controller is not null && controller.Enabled;
	}

	protected override void OnUpdate()
	{
		if ( GameObject.IsValid() )
		{
			// Proxy pawns on the listen server are driven by CombatAuthority.TickSceneCombatVisualizations
			// (avoids double-ticking when both run). Local / offline pawns tick here.
			if ( !GameObject.IsProxy || !Networking.IsActive )
				MaybeTickServerMeleeAttackAction();

				if ( IsLocalCombatDriver() )
			{
				// CombatAuthority already ticks companions scene-wide; avoid double-advance (sparse arcs).
				if ( CombatAuthority.Instance is null || !CombatAuthority.Instance.IsValid() )
					TickAllRemoteCombatVisualizationsInScene();
				TickWindupTelegraphNetworkState();
			}
		}

		if ( !Active || !GameObject.IsValid() )
			return;

		MaybeWarnCombatAuthorityMisconfigured();

		// Host-simulated client pawns are proxies — their authority timers tick from
		// CombatAuthority.TickSceneCombatVisualizations(driveHostProxyAuthority: true), not here
		// (avoids double-ticking when both run).
		if ( IsServerSideForMeleeAuthority() && !GameObject.IsProxy )
		{
			ServerTickCombatRecovery();
		}

		TickLocalCombatRecoveryPresentation();
		TickMeleePhaseReadyDebug();

		if ( IsServerSideForMeleeAuthority() && !IsLocalCombatDriver() && !( GameObject.IsProxy && !Networking.IsHost ) )
			TickAuthoritativeMeleeBlockState();

		if ( !IsLocalCombatDriver() )
			return;

		// anim_test pawn: everything else runs as for a player, but it never reads the editor's input.
		if ( InputSuppressedForTests )
			return;

		var menuController = Components.Get<PlayerGameMenuController>();
		if ( menuController is not null && menuController.IsMenuOpen )
		{
			CancelBowCharge();
			_bowAdsActive = false;
			return;
		}

		// A vehicle seat or the pod retracts the Wrist Blade (PlayerCombat.WristBlade.cs).
		OwnerTickWristBlade();

		// Vehicle driver: hands on the wheel, no attacks or blocks (passengers keep everything). Same for the arena
		// cameraman (EventNoCombat).
		if ( IsHandsOffCombat )
		{
			CancelBowCharge();
			_bowAdsActive = false;
			return;
		}

		// Downward Strike dive: the held overhead is the only attack until it lands (PlayerCombat.DownwardStrike.cs).
		if ( _ownerDownwardStrike )
			return;

		// Acrobatic Shot: the leap looses its own arrow and the landing is a lockout — no draw, swing or guard meanwhile.
		if ( Components.Get<PlayerMovement>() is { IsAcrobaticShotActive: true } )
		{
			CancelBowCharge();
			_bowAdsActive = false;
			return;
		}

		// Shove is a player ability, not a weapon one — it runs before the melee-item gate below and
		// works bare-handed. (Equipment used to disable this whole component when no melee item was
		// held, which killed the shove, the hit reaction, and the jump/grapple locks along with it.)
		TickOwnerShoveInput();

		// Bow / ranged hold-to-charge — separate from melee; classic crosshair (no teardrop).
		TickOwnerRangedInput();
		TickOwnerBolaInput();

		// Everything past here is the melee weapon: swing input, block, telegraphs. Only a melee weapon in the
		// main hand opens them (shields were removed 2026-12-06, Mark: "Delete the shield item").
		var equipped = Components.Get<PlayerEquippedItem>();
		var hasMeleeWeapon = equipped is null || equipped.HasAction( EquippedItemActions.PrimaryMelee );
		if ( !hasMeleeWeapon )
			return;

		_combatNetDiag = $"netActive={GameObject.Network is { Active: true }} isHost={Networking.IsHost}";

		if ( hasMeleeWeapon )
		{
			// Click = attack (Mark 2026-11-14, directional exchange): the swing commits on the click in the direction the
			// mouse picked — the sword snaps to its cocked pose and the release opens one windup later. A click while a
			// swing runs chains (last part of the release) or waits in the input buffer (PlayerCombat.Exchange.cs).
			// The click is the button going down (a rising edge of Input.Down): the same as Input.Pressed for a real
			// mouse, and correct for the `swing` dev hold, whose Input.SetAction reports Pressed on every held frame.
			var primaryDown = GameInput.Down( PrimaryAttackAction );
			// Wrist Blade: the held button is the flurry - a jab each time one is due (PlayerCombat.WristBlade.cs).
			var clicked = (primaryDown && !_primaryWasDownLastFrame) || OwnerWristBladeAutoJab( primaryDown );
			_primaryWasDownLastFrame = primaryDown;
			// Fluid block: attack pressed on a held guard is the block pivot - it holds the guard's side
			// (IsGuardSideHeld); it is not a swing and stores none.
			if ( clicked && !IsBlockPivotInput() )
			{
				LockPreparedPrimaryAttackDirection();
				// A click while the guard is still up waits in the input buffer and fires as the guard drops (Mark
				// 2026-11-16: attack > guard tap (feint) > new side > attack - the feint's tap raises the guard for its
				// minimum hold, and a quick follow-up click was thrown away).
				if ( IsBlockPreventingAttack() )
					QueueAttackPress( _lockedPrimaryAttackSwingDir, chain: false );
				else
					OwnerHandleAttackClick( _lockedPrimaryAttackSwingDir );
			}

			MaybeFireQueuedAttackPress();
			TickOwnerHeavyHold();
		}

		_block.Step( BlockAction, CanStartBlock, CanContinueBlock, GetViewDirectionForIntent, GetCameraPositionForIntent, GetBlockRules(), OnOwnerValidBlockRelease, allowHeldStart: true );

		var blockButtonPressed = GameInput.Down( BlockAction ) && !_wasBlockInputDownLastFrame;
		_wasBlockInputDownLastFrame = GameInput.Down( BlockAction );
		var feintDown = GameInput.Down( FeintAction );
		var feintButtonPressed = feintDown && !_wasFeintInputDownLastFrame;
		_wasFeintInputDownLastFrame = feintDown;
		var morphDown = GameInput.Down( MorphAction );
		var morphButtonPressed = morphDown && !_wasMorphInputDownLastFrame;
		_wasMorphInputDownLastFrame = morphDown;
		// Mark 2026-11-25: feint and morph are their own actions, right click like the guard by default. The Morph press on a
		// held heavy starts its morph; otherwise the Feint press feints a swing at any point of its windup (Mark 2026-12-02:
		// tapped or held, up until it is a fully charged heavy - from then on the shared right click is the Morph press), or
		// (Feint bound apart from Morph) a held heavy. On the shared key a heavy feints by letting go of the attack button
		// with right click still down (TickOwnerHeavyHold). Any stored click is dropped by any of the three.
		var morphed = morphButtonPressed && OwnerTryBeginHeavyMorph();
		if ( feintButtonPressed && !morphed )
			OwnerTryFeint();
		if ( blockButtonPressed || feintButtonPressed || morphButtonPressed )
			ClearQueuedAttackPress();

		var blockStartedThisFrame = _block.Down && !_wasBlockButtonDownLastFrame;
		if ( blockStartedThisFrame )
		{
			_blockLookAccum = default;
			OnBlockPressCommitGuardDirection();
		}

		_wasBlockButtonDownLastFrame = _block.Down;

		TickSwingLookAccumulatorsAfterCombatStep();
		TickOwnerHeavyMorph();

		TickAuthoritativeMeleeBlockState();
		TickCombatStateMachine();

		if ( ShowCombatInputDebug )
			DrawCombatInputDebug();

		if ( ShouldDrawMeleeBlockVisualization() )
			DrawMeleeBlockGuardVisualization();

		DrawWindupTelegraphIfNeeded();
	}

	void TickSwingLookAccumulatorsAfterCombatStep()
	{
		var dt = MathF.Max( 0f, Time.Delta );
		var decay = SwingEvidenceDecayFactor( dt );
		var rawFrame = Input.MouseDelta;
		var frame = FilterSwingMouseEvidenceDelta( rawFrame );

		// Primary: the live teardrop keeps following the mouse; each click locks its own direction.
		UpdatePrimarySwingEvidence();

		// Block: rotate decayed evidence with view yaw so look spin does not flip L/R/U; morph only on teardrop intent.
		var blockHeld = LocalBlockInputActive();
		if ( blockHeld )
		{
			var yaw = GetBlockCombatBasisYaw();
			if ( !_blockGuardYawTracking )
			{
				_blockGuardPrevYaw = yaw;
				_blockGuardYawTracking = true;
			}

			var yawDelta = NormalizeDegreesDelta( yaw - _blockGuardPrevYaw );
			_blockGuardPrevYaw = yaw;
			if ( MathF.Abs( yawDelta ) > 1e-4f )
				_blockSwingEvidence = RotateSwingEvidenceDegrees( _blockSwingEvidence, -yawDelta );

			if ( IsGuardSideHeld() )
			{
				// The guard keeps its side whatever the mouse does; no stored flick may move it the moment the hold ends.
				_blockSwingEvidence = default;
			}
			else
			{
				_blockSwingEvidence = _blockSwingEvidence * decay + frame;
				ApplyLiveSwingFromEvidence( _blockSwingEvidence, ref _heldBlockGuardDir, ref _blockLastFlipRealSeconds );
			}

			_blockLiveSwingDir = _heldBlockGuardDir;
		}
		else
		{
			_blockGuardYawTracking = false;
			_blockSwingEvidence = _blockSwingEvidence * decay + frame;
			ApplyLiveSwingFromEvidence( _blockSwingEvidence, ref _blockLiveSwingDir, ref _blockLastFlipRealSeconds );
		}

		if ( GameInput.Down( BlockAction ) )
			_blockLookAccum += rawFrame;
	}

	/// <summary>
	/// Per-frame decay of the mouse evidence. The player's combat sensitivity (<see cref="CombatControlSettings"/>)
	/// stretches the time constant, so at a high level a slower, deliberate movement still adds up to a flip.
	/// </summary>
	float SwingEvidenceDecayFactor( float dt )
	{
		var seconds = SwingEvidenceDecaySeconds * CombatControlSettings.DirectionEvidenceDecayScale;
		return seconds > 1e-4f ? MathF.Exp( -dt / seconds ) : 0f;
	}

	/// <summary>Deadzone + per-frame cap on magnitude; direction preserved. Used only for swing cardinal evidence / crosshair, not drag sums.</summary>
	Vector2 FilterSwingMouseEvidenceDelta( Vector2 raw )
	{
		var lenSq = raw.LengthSquared;
		var dz = Math.Max( 0f, SwingMouseEvidenceDeadzonePixels );
		if ( lenSq < dz * dz )
			return default;

		var len = MathF.Sqrt( lenSq );
		var dir = raw / len;
		var cap = Math.Max( dz, SwingMouseEvidenceMaxStepPixels );
		var mag = MathF.Min( len, cap );
		return dir * mag;
	}

	static float NormalizeDegreesDelta( float delta )
	{
		while ( delta > 180f )
			delta -= 360f;
		while ( delta < -180f )
			delta += 360f;
		return delta;
	}

	static Vector2 RotateSwingEvidenceDegrees( Vector2 v, float deltaDegrees )
	{
		var rad = deltaDegrees * (MathF.PI / 180f);
		var c = MathF.Cos( rad );
		var s = MathF.Sin( rad );
		return new Vector2( v.x * c - v.y * s, v.x * s + v.y * c );
	}

	/// <summary>The frame (Time.Now) whose mouse movement the primary evidence already holds.</summary>
	float _primaryEvidenceFrame = float.NaN;

	/// <summary>Owner, once a frame: this frame's mouse movement into the attack evidence, and the teardrop flips by its
	/// commit rules (<see cref="ApplyLiveSwingFromEvidence"/>).</summary>
	void UpdatePrimarySwingEvidence()
	{
		if ( _primaryEvidenceFrame == Time.Now )
			return;
		_primaryEvidenceFrame = Time.Now;
		var decay = SwingEvidenceDecayFactor( MathF.Max( 0f, Time.Delta ) );
		_primarySwingEvidence = _primarySwingEvidence * decay + FilterSwingMouseEvidenceDelta( Input.MouseDelta );
		// Flip sword directions (Game settings, on by default, Mark 2026-12-29): the mouse's side is the swing's side; off
		// mirrors it as before (mouse right = the left attack). CombatControlSettings.FlipSwordDirections.
		ApplyLiveSwingFromEvidence( _primarySwingEvidence, ref _primaryLiveSwingDir, ref _primaryLastFlipRealSeconds,
			invertAttackLateral: !CombatControlSettings.FlipSwordDirections );
	}

	/// <summary>
	/// The click swings exactly the side the teardrop shows (Mark 2026-12-29 playtest: John found the left / right /
	/// overhead picks "slightly off"). The click used to re-classify the raw evidence on the spot with far lower gates
	/// (0.9 px and no commit or hold) than the teardrop's flip (7 px, held 60 ms), so the small movement of a hand going
	/// for the button could swing the other side from the one on screen. Now this frame's movement goes through the same
	/// commit rules first (a flick that commits this frame counts), and the teardrop's side is the swing's.
	/// </summary>
	void LockPreparedPrimaryAttackDirection()
	{
		UpdatePrimarySwingEvidence();
		_lockedPrimaryAttackSwingDir = _primaryLiveSwingDir;
	}

	/// <summary>
	/// Owner: commit one swing now — cocked pose on screen at once, release predicted one windup later (the chained /
	/// riposte / class windup, PlayerCombat.Exchange.cs), intent to the host (which re-validates once and owns the damage).
	/// </summary>
	bool TryFirePrimaryAttack( byte swingDir, string source, bool chained )
	{
		if ( IsActiveMainHandBroken() || IsStaminaExhausted )
			return false;

		var vitals = Components.Get<PlayerVitals>();
		if ( !PlayerCombatIsFree && vitals is not null && !vitals.CanAffordStamina( GetPrimaryAttackStaminaCost() ) )
			return false;

		if ( !EnableServerPrimaryAttackValidation )
		{
			_combatNetDiag = "validation OFF — no intent sent";
			LogCombatDiag( "CLIENT / OWNER", "EnableServerPrimaryAttackValidation is false — no intent sent." );
			return false;
		}

		// After a parry: a heavy from the start, nothing to hold (PlayerCombat.ParryWindow.cs). Read before the timeline clears the window.
		var counter = !chained && CounterWindowOpen && !IsWristBladeOut;
		var comboStep = (byte)(chained ? Math.Min( 250, _ownerSwingStep + 1 ) : 1);
		var intent = BuildPrimaryAttackIntent( swingDir, GetViewDirectionForIntent(), GetCameraPositionForIntent(), comboStep );
		var windup = OwnerWindupFor( chained, intent.AttackType, out var directionScale );

		var animation = Components.Get<PlayerAnimation>();
		animation?.BeginMeleeSwingSnap( intent.AttackType );
		// Owner prediction of the host's windup; the host re-schedules with its own number when it accepts.
		animation?.ReleaseMeleeSwingSnap( intent.AttackType, windup );

		if ( LogAttackStaminaDebug )
			Log.Info( $"[PlayerCombat/Stamina] predict cost={GetPrimaryAttackStaminaCost():0.#}" );

		_combatNetDiag = $"{source} → dispatch";
		LogCombatDiag( "CLIENT / OWNER",
			$"{CombatClientLogVersion} — {source} seq={intent.IntentSequence} dir={SwingDirs.Letter( intent.SwingDir )} step={comboStep} wind={windup:0.###}s — dispatch now" );

		BeginOwnerSwingTimeline( intent.IntentSequence, windup, chained, directionScale );
		if ( counter )
		{
			// Committed like a special: a heavy already, never held - no charge, morph, feint or heavy-ready glint.
			_ownerSwingHeavy = true;
			_ownerSwingRiposte = false;
			_ownerSwingCounter = true;
			_ownerSwingHolding = false;
			_ownerHeavyFlashPlayed = true;
			PlayHeavyReadyFlashLocal();
			DispatchPrimaryAttackReleaseToAuthority( intent );
			SubmitPrimaryAttackReleased( _ownerSwingSeq );
			return true;
		}

		BeginOwnerHeavyMorphTracking( intent.AttackType );
		DispatchPrimaryAttackReleaseToAuthority( intent );

		// A buffered / chained click fires later: it is only a heavy if the button is (still / again) held when it fires.
		// Wrist Blade jabs never hold: the held button is the flurry, each jab let go at once.
		_ownerSwingHolding = GameInput.Down( PrimaryAttackAction ) && !IsWristBladeOut;
		if ( !_ownerSwingHolding )
			SubmitPrimaryAttackReleased( _ownerSwingSeq );
		return true;
	}

	/// <summary>
	/// Owner: the button came up. Before the light windup ended the swing stays a plain light; on a charging light or a
	/// heavy it is the strike (a morphed heavy never before its weapon settled). Held to the heavy windup a charging light
	/// turns heavy (a bar that cannot pay the heavy keeps charging: a fully charged light on release). A heavy is never let go by itself
	/// (Mark 2026-11-16) - only an empty stamina bar does, as on the host. Either way the host hears it.
	/// </summary>
	void TickOwnerHeavyHold()
	{
		if ( !_ownerSwingTracking )
			return;

		var buttonUp = !GameInput.Down( PrimaryAttackAction );
		if ( _ownerSwingCharging && _ownerSwingHolding && !buttonUp
		     && Time.NowDouble >= _ownerSwingClickAt + OwnerHeavyWindupSeconds )
		{
			// A bar that cannot pay the heavy keeps charging: a fully charged light, struck on release like any held swing.
			if ( PlayerCombatIsFree || Components.Get<PlayerVitals>() is not { } chargeVitals || chargeVitals.CanAffordStamina( GetHeavyExtraStaminaCost() ) )
			{
				_ownerSwingCharging = false;
				_ownerSwingHeavy = true;
			}
		}

		// Heavy feint (Mark 2026-11-27): the attack button let go while Feint (right click by default) is held drops the
		// heavy instead of striking - morphed or not, however long right click was held.
		if ( _ownerSwingHolding && _ownerSwingHeavy && buttonUp && GameInput.Down( FeintAction ) && OwnerTryFeint() )
			return;

		var letGo = _ownerSwingHolding && (buttonUp || (_ownerSwingHeavy && OwnerHeavyHoldOutOfStamina()));
		if ( letGo )
		{
			OwnerLetGoOfSwing();
			SubmitPrimaryAttackReleased( _ownerSwingSeq );
		}

		// Heavy-ready glint on the owner's own clock: the swing went heavy and the heavy windup has run (or, after a
		// morph, the re-arm - it plays again on every new side, still held).
		if ( _ownerSwingHeavy && _ownerSwingHolding && !_ownerHeavyFlashPlayed && Time.NowDouble >= OwnerHeavyArmedAt() )
		{
			_ownerHeavyFlashPlayed = true;
			_ownerHeavyFlashAt = Time.NowDouble;
			PlayHeavyReadyFlashLocal();
		}

	}

	/// <summary>Owner: the held swing is let go (the button came up, the bar ran dry, or the host released it after a chamber).</summary>
	void OwnerLetGoOfSwing()
	{
		_ownerSwingHolding = false;
		EndOwnerHeavyMorph();
		// A charging light strikes the moment it is let go.
		if ( _ownerSwingCharging )
		{
			_ownerSwingCharging = false;
			_ownerStrikeAt = Time.NowDouble;
			Components.Get<PlayerAnimation>()?.RescheduleOwnerStrike( _ownerStrikeAt );
			return;
		}

		if ( !_ownerSwingHeavy )
			return;

		// Let go inside a morph's re-arm: it strikes from the new side as a light (as the host decides).
		if ( OwnerHasMorphed && Time.NowDouble < OwnerHeavyArmedAt() )
			_ownerSwingHeavy = false;
		var strikeAt = Math.Max( Time.NowDouble, OwnerHeavyStrikeFloor() );
		_ownerStrikeAt = strikeAt;
		Components.Get<PlayerAnimation>()?.RescheduleOwnerStrike( strikeAt );
	}

	/// <summary>
	/// Host: this pawn's held swing just chambered a blow - it now strikes as if the button had come up (Mark 2026-11-18:
	/// "it should block the hit and then swing the sword after ... its kinda 2 phases"). The owner hears it too, so its
	/// own cocked pose strikes although the button is still down.
	/// </summary>
	internal void HostReleaseHeldSwingAfterChamber()
	{
		if ( _serverMeleeAttack is not { } runtime )
			return;

		var seq = runtime.IntentSequence;
		HostNotePrimaryAttackReleased( seq );
		if ( GameObject.Network is { Active: true, Owner: not null } )
			RpcOwnerSwingReleasedByChamber( seq );
		else
			OwnerSwingReleasedByChamber( seq );
	}

	[Rpc.Owner]
	void RpcOwnerSwingReleasedByChamber( ushort seq ) => OwnerSwingReleasedByChamber( seq );

	void OwnerSwingReleasedByChamber( ushort seq )
	{
		if ( _ownerSwingTracking && _ownerSwingSeq == seq && _ownerSwingHolding )
			OwnerLetGoOfSwing();
	}

	/// <summary>Host: this pawn's swing in flight is still winding up with the attack button held (its type, for the held chamber).</summary>
	internal bool TryGetServerHeldWindup( out byte attackType )
	{
		attackType = 0;
		if ( _serverMeleeAttack is not { IsWindupHeld: true } runtime )
			return false;

		attackType = runtime.AttackType;
		return true;
	}

	/// <summary>
	/// Owner prediction, asked by <see cref="PlayerAnimation"/> the moment the light strike would fire: still holding →
	/// this swing charges and the draw keeps creeping back until the release (<see cref="TickOwnerHeavyHold"/> moves the
	/// strike there, and turns it heavy at the heavy windup); <paramref name="strikeAtSandbox"/> is "never".
	/// </summary>
	internal bool TryHoldOwnerSwingPastWindup( out double strikeAtSandbox )
	{
		strikeAtSandbox = 0;
		if ( !_ownerSwingTracking || _ownerSwingHeavy || _ownerSwingCharging || !_ownerSwingHolding || !IsLocalCombatDriver() )
			return false;

		_ownerSwingCharging = true;
		strikeAtSandbox = double.MaxValue;
		_ownerStrikeAt = strikeAtSandbox;
		return true;
	}

	void SubmitPrimaryAttackReleased( ushort seq )
	{
		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			HostNotePrimaryAttackReleased( seq );
		else
			RpcSubmitPrimaryAttackReleased( seq );
	}

	[Rpc.Host]
	void RpcSubmitPrimaryAttackReleased( ushort seq )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostNotePrimaryAttackReleased( seq );
	}

	/// <summary>Host: the owner let go of this swing's button before the light windup ended (also the combat_test entry).</summary>
	internal void HostNotePrimaryAttackReleased( ushort seq )
	{
		if ( _hostReleasedValid && (ushort)(seq - _hostReleasedSeq) >= 0x8000 )
			return;   // an older release arriving late changes nothing

		_hostReleasedSeq = seq;
		_hostReleasedValid = true;
		HostPrimaryAttackReleasedAtSandbox = Time.NowDouble;
	}

	/// <summary>
	/// A release for this swing or any later one counts: a later click means this swing's button came up first.
	/// Sequence numbers wrap, so "later" is the half of the ring ahead.
	/// </summary>
	internal bool HostWasPrimaryAttackReleased( ushort seq ) =>
		_hostReleasedValid && (ushort)(_hostReleasedSeq - seq) < 0x8000;

	/// <summary>Block and attack are mutually exclusive — holding guard rejects new/ongoing primary attack intents.</summary>
	bool IsBlockPreventingAttack() =>
		LocalBlockInputActive() || IsAuthoritativeMeleeBlocking;

	/// <summary>
	/// Owner, fluid block on (<see cref="CombatControlSettings.FluidBlock"/>): the attack button held on a held guard is
	/// the <b>block pivot</b> (Mark 2026-11-18: "right click then left click at the same time and thatll keep the block
	/// where it is (left/right/overhead)") - the guard stays on its side while the look turns the body, so the sword can
	/// be carried into a blow. The block button itself must be down: a click inside a tapped guard's minimum hold is
	/// still an attack waiting for the guard to drop.
	/// </summary>
	bool IsBlockPivotInput() =>
		CombatControlSettings.FluidBlock && GameInput.Down( BlockAction ) && GameInput.Down( PrimaryAttackAction ) && LocalBlockInputActive();

	/// <summary>
	/// Owner: mouse flicks may not move the raised guard to another side right now - the block pivot holds it, or fluid
	/// block is off (the guard keeps the side it rose on; a new side needs a release and a fresh press). A flick that
	/// lands while the guard is still rising belongs to that press either way (<see cref="BlockActivationSeconds"/>).
	/// </summary>
	bool IsGuardSideHeld()
	{
		if ( IsBlockPivotInput() )
			return true;

		return !CombatControlSettings.FluidBlock
		       && _localGuardUpSince > 0 && Time.NowDouble - _localGuardUpSince >= Math.Max( 0f, BlockActivationSeconds );
	}

	/// <summary>The guard is up as this peer sees it: the owner's held block, or the host-confirmed block on other peers..</summary>
	public bool IsGuardShown => IsBlockPreventingAttack();

	// Consumed-awaiting-release stays a hard gate: a broken/eaten block requires an actual release
	// before re-guarding — held-start must not bypass that, only the cooldown/recovery wait.
	/// <summary>The guard rises only with the arm free: no recovery / stun, no swing of its own in flight, stamina not exhausted.</summary>
	protected virtual bool CanStartBlock() =>
		!IsWristBladeOut && !IsCombatActionLocked && !_meleeBlockConsumedAwaitingRelease && !IsGuardRecovering && !IsOwnerSwingHoldingGuard() && !IsStaminaExhausted;

	protected virtual bool CanContinueBlock() =>
		!IsCombatActionLocked && !_meleeBlockConsumedAwaitingRelease && !IsGuardRecovering;

	/// <summary>Owner: the guard is up — the button is held, or it was let go inside the minimum hold. A blocked blow's
	/// guard recovery holds it down; a held button raises it again when that ends (<see cref="HostLowerGuardAfterBlock"/>).</summary>
	bool LocalBlockInputActive() =>
		IsLocalCombatDriver() && !_meleeBlockConsumedAwaitingRelease && !IsGuardRecovering
		&& (_block.Down || _testGuardHeld || (_localGuardUpSince > 0 && Time.NowDouble - _localGuardUpSince < Math.Max( 0f, BlockMinHoldSeconds )));

	/// <summary>
	/// Camera for view / crosshair: first <see cref="CameraComponent"/> on this pawn or its descendants,
	/// else <see cref="CameraComponent"/> nested on <see cref="PlayerController"/> (same root as this component),
	/// else <see cref="Scene.Camera"/>.
	/// </summary>
	CameraComponent ResolveIntentCamera()
	{
		if ( TryFindFirstCameraInHierarchy( GameObject, out var desc ) && desc.IsValid() )
			return desc;

		var pc = GameObject.Components.Get<PlayerController>();
		if ( pc is not null )
		{
			var embedded = pc.Components.Get<CameraComponent>();
			if ( embedded.IsValid() )
				return embedded;
		}

		var sceneCam = Scene?.Camera;
		if ( sceneCam.IsValid() )
			return sceneCam;

		return default;
	}

	static bool TryFindFirstCameraInHierarchy( GameObject go, out CameraComponent cam )
	{
		cam = default;
		if ( !go.IsValid() )
			return false;

		var self = go.Components.Get<CameraComponent>();
		if ( self.IsValid() )
		{
			cam = self;
			return true;
		}

		foreach ( var ch in go.Children )
		{
			if ( TryFindFirstCameraInHierarchy( ch, out cam ) )
				return true;
		}

		return false;
	}

	protected virtual Vector3 GetViewDirectionForIntent()
	{
		var cam = ResolveIntentCamera();
		if ( cam.IsValid() )
			return cam.WorldRotation.Forward;

		return WorldRotation.Forward;
	}

	protected virtual Vector3 GetCameraPositionForIntent()
	{
		var cam = ResolveIntentCamera();
		if ( cam.IsValid() )
			return cam.WorldPosition;

		return WorldPosition;
	}

	Vector2 CameraRightWorldXz()
	{
		var yawRot = GetCameraYawRotation();
		var worldRight = yawRot * Vector3.Right;
		var rxz = new Vector2( worldRight.x, worldRight.z );
		if ( rxz.LengthSquared < 1e-10f )
			return new Vector2( 1f, 0f );
		return rxz.Normal;
	}

	void CardinalVectors( byte c, Vector3 viewForwardForUpSwing, out Vector2 xz, out float v )
	{
		switch ( c )
		{
			case SwingDirs.Up:
				SwingForwardWorldXzFromHorizontalView( viewForwardForUpSwing, out xz );
				v = 1f;
				return;
			case SwingDirs.Left:
				xz = -CameraRightWorldXz();
				v = 0f;
				return;
			case SwingDirs.Right:
				xz = CameraRightWorldXz();
				v = 0f;
				return;
			default:
				SwingForwardWorldXzFromHorizontalView( viewForwardForUpSwing, out xz );
				v = 1f;
				return;
		}
	}

	/// <summary>Player-local combat basis for teardrop / swing evidence (flatten camera look to XZ).</summary>
	void SwingForwardWorldXzFromHorizontalView( Vector3 viewDir, out Vector2 xz )
	{
		var u = viewDir.LengthSquared > 1e-12f ? viewDir.Normal : Vector3.Forward;
		var fx = u.x;
		var fz = u.z;
		var len2 = fx * fx + fz * fz;
		if ( len2 < 1e-10f )
		{
			xz = new Vector2( 0f, 1f );
			return;
		}
		var il = 1f / MathF.Sqrt( len2 );
		xz = new Vector2( fx * il, fz * il );
	}

	/// <summary>
	/// Decayed pixel-evidence vector → L / R / U (there is no down side: a downward flick falls to the nearer side).
	/// Requires a **clear** dominant axis (<see cref="SwingLiveAxisWinRatio"/>) and |evidence| above a small floor; otherwise returns
	/// <paramref name="current"/> to limit flicker.
	/// Input is the time-decayed accumulator (screen pixels, y positive = mouse moved down), not a single frame's delta.
	/// </summary>
	byte ClassifyLiveSwingFrame( Vector2 mouseDelta, byte current )
	{
		var down = mouseDelta.x > 0f ? SwingDirs.Right : SwingDirs.Left;
		// Combat sensitivity scales every pixel gate: the floor here and the commit threshold (SwingFlipCommitThreshold).
		var min = Math.Max( SwingLiveMicroMotionPixels, SwingAxisDeadzone * 0.25f ) * CombatControlSettings.DirectionFlipPixelScale;
		var yUp = SwingVerticalEvidence( mouseDelta );
		var dx = mouseDelta.x;
		var ax = MathF.Abs( dx );
		var ay = MathF.Abs( yUp );

		if ( ax < min && ay < min )
			return current;

		// From L/R, prefer Up on moderate upward diagonals (left → top-right reads as upper, not a side swing).
		var fromSide = current == SwingDirs.Left || current == SwingDirs.Right;
		if ( fromSide && yUp > min )
		{
			var upEase = Math.Clamp( SwingUpFromSideWinRatio, 1f, SwingLiveAxisWinRatio );
			if ( ay >= ax * upEase )
				return SwingDirs.Up;
		}

		var winRatio = Math.Max( 1.06f, SwingLiveAxisWinRatio );
		var hDominant = ay <= 1e-6f || ax >= ay * winRatio;
		var vDominant = ax <= 1e-6f || ay >= ax * winRatio;
		if ( !hDominant && !vDominant )
			return current;

		var preferHorizontalFirst = hDominant && ( !vDominant || ax >= ay );

		if ( preferHorizontalFirst )
		{
			if ( dx > min )
				return SwingDirs.Right;
			if ( dx < -min )
				return SwingDirs.Left;
			if ( yUp > min )
				return SwingDirs.Up;
			if ( yUp < -min )
				return down;
			return current;
		}

		if ( yUp > min )
			return SwingDirs.Up;
		if ( yUp < -min )
		{
			if ( dx > min )
				return SwingDirs.Right;
			if ( dx < -min )
				return SwingDirs.Left;
			return down;
		}

		if ( dx > min )
			return SwingDirs.Right;
		if ( dx < -min )
			return SwingDirs.Left;
		return current;
	}

	/// <summary>Upward evidence (pixels); negative is down.</summary>
	float SwingVerticalEvidence( Vector2 mouseDelta ) =>
		SwingInvertLookYForUp ? -mouseDelta.y : mouseDelta.y;

	/// <summary>Signed pixels of the decayed evidence that support choosing <paramref name="cardinal"/> (same basis as <see cref="ClassifyLiveSwingFrame"/>).</summary>
	float ContributionTowardCardinal( byte cardinal, Vector2 mouseDelta )
	{
		var yUp = SwingVerticalEvidence( mouseDelta );
		var dx = mouseDelta.x;
		if ( cardinal == SwingDirs.Left )
			return MathF.Max( 0f, -dx );
		if ( cardinal == SwingDirs.Right )
			return MathF.Max( 0f, dx );
		return MathF.Max( 0f, yUp );
	}

	/// <summary>
	/// Commit a cardinal flip only when (1) the decayed pixel evidence picks a new dominant axis (ratio rule),
	/// (2) the dominant axis has at least <see cref="SwingFlipCommitPixels"/> of |evidence| toward that cardinal,
	/// and (3) at least <see cref="SwingMinFlipHoldMs"/> have passed since the previous flip (1.5× for L↔R).
	/// All three are framerate-independent — no per-frame mouse delta thresholds remain.
	/// </summary>
	void ApplyLiveSwingFromEvidence( Vector2 evidence, ref byte currentDir, ref double lastFlipRealSeconds,
		bool invertAttackLateral = false )
	{
		var classifyCurrent = invertAttackLateral ? SwingDirs.MirrorLateral( currentDir ) : currentDir;
		var desire = ClassifyLiveSwingFrame( evidence, classifyCurrent );
		if ( invertAttackLateral )
			desire = SwingDirs.MirrorLateral( desire );
		if ( desire == currentDir )
			return;

		var holdSeconds = MathF.Max( 0f, SwingMinFlipHoldMs ) * 0.001f;
		if ( IsOpposingLateralSwing( currentDir, desire ) )
			holdSeconds *= 1.5f;

		var now = RealTime.GlobalNow;
		if ( now - lastFlipRealSeconds < holdSeconds )
			return;

		var evidenceCardinal = invertAttackLateral ? SwingDirs.MirrorLateral( desire ) : desire;
		var contrib = ContributionTowardCardinal( evidenceCardinal, evidence );
		if ( contrib < SwingFlipCommitThreshold( currentDir, desire ) )
			return;

		currentDir = desire;
		lastFlipRealSeconds = now;
	}

	/// <summary>
	/// Screen-space teardrop direction for the unified crosshair (<see cref="PlayerCrosshair"/>);
	/// +x right, +y down. The live attack cursor; the block morph while the guard button is held.
	/// </summary>
	public Vector2 GetTeardropScreenDirection()
	{
		byte swingPreview;
		var mirrorTeardropForAttack = false;
		if ( GameInput.Down( BlockAction ) )
		{
			swingPreview = _blockLiveSwingDir;
		}
		else
		{
			swingPreview = _primaryLiveSwingDir;
			mirrorTeardropForAttack = true;
		}

		if ( mirrorTeardropForAttack )
			swingPreview = SwingDirs.MirrorLateral( swingPreview );

		return SwingCardinalToScreenTeardropDir( swingPreview );
	}

	/// <summary>
	/// Screen teardrop offset (+x right, +y down). Block: stored cardinal = screen side. Attack HUD mirrors stored combat dir.
	/// </summary>
	static Vector2 SwingCardinalToScreenTeardropDir( byte cardinal )
	{
		if ( cardinal == SwingDirs.Left )
			return new Vector2( -1f, 0f );
		if ( cardinal == SwingDirs.Right )
			return new Vector2( 1f, 0f );
		return new Vector2( 0f, -1f );
	}

	Rotation GetCameraYawRotation()
	{
		// Non-local actors (training dummies, remote pawns on host) must not borrow Scene.Camera yaw.
		var cam = IsLocalCombatDriver() ? ResolveIntentCamera() : default;
		var yaw = cam.IsValid() ? cam.WorldRotation.Angles().yaw : WorldRotation.Angles().yaw;
		return new Angles( 0f, yaw, 0f ).ToRotation();
	}

	Rotation GetCameraAimRotation()
	{
		var cam = IsLocalCombatDriver() ? ResolveIntentCamera() : default;
		if ( cam.IsValid() )
		{
			var a = cam.WorldRotation.Angles();
			return new Angles( a.pitch, a.yaw, 0f ).ToRotation();
		}

		var body = WorldRotation.Angles();
		return new Angles( body.pitch, body.yaw, 0f ).ToRotation();
	}

	float GetCameraPitchDegrees()
	{
		var cam = IsLocalCombatDriver() ? ResolveIntentCamera() : default;
		if ( cam.IsValid() )
			return cam.WorldRotation.Angles().pitch;

		return WorldRotation.Angles().pitch;
	}

	/// <summary>
	/// The pitch a swing takes from a look pitch (+ down): 0 - the standard swing - while the look is within
	/// <see cref="MeleeLevelLookDegrees"/> of the resting camera (<see cref="MeleeNeutralLookDegrees"/>), then one degree
	/// for every degree the look goes past that band. No jump at the band's edge.
	/// </summary>
	internal float MeleeLookPitchDegrees( float lookPitchDegrees )
	{
		if ( float.IsNaN( lookPitchDegrees ) )
			return 0f;

		var off = lookPitchDegrees - MeleeNeutralLookDegrees;
		return MathF.Sign( off ) * Math.Max( 0f, MathF.Abs( off ) - Math.Max( 0f, MeleeLevelLookDegrees ) );
	}

	/// <summary>Swing pitch clamped to the up/down caps: the committed swing's, or the one a click would throw now.</summary>
	public float GetMeleeSwingPitchDegrees( byte attackType )
	{
		if ( _meleeIntentPitchCaptured )
			return ClampMeleeSwingPitchDegrees( _meleeIntentStartPitchDegrees + AdvanceSwingPitchFollow() );

		return ClampMeleeSwingPitchDegrees( MeleeLookPitchDegrees( GetCameraPitchDegrees() ) );
	}

	/// <summary>
	/// The committed swing's pitch follows how far the synced eye pitch has moved since the click, at
	/// <see cref="MeleeSwingPitchFollowDegreesPerSecond"/> — the yaw's pattern (the body turn carries the arc), read the
	/// same on the owner, the host and every replay, so the painted arc and the damage stay one basis. Advanced lazily
	/// once per frame by whoever reads it first; frozen for the recovery (<see cref="FreezeMeleeSwingPitchFollow"/>).
	/// Reads <c>EyeAngles</c> only, never writes it.
	/// </summary>
	float AdvanceSwingPitchFollow()
	{
		if ( _meleeSwingPitchFrozen || float.IsNaN( _meleeSwingEyePitch0 ) )
			return _meleeSwingPitchFollow;

		var now = Time.Now;
		var dt = now - _meleeSwingPitchFollowTime;
		if ( dt <= 0f )
			return _meleeSwingPitchFollow;
		_meleeSwingPitchFollowTime = now;

		var eye = SwingEyePitchDegrees();
		if ( float.IsNaN( eye ) )
			return _meleeSwingPitchFollow;

		// in swing pitch, not look pitch: a look that stays near level leaves the standard swing alone
		var want = MeleeLookPitchDegrees( eye ) - MeleeLookPitchDegrees( _meleeSwingEyePitch0 );
		var step = Math.Max( 0f, MeleeSwingPitchFollowDegreesPerSecond ) * Math.Min( dt, 0.1f );
		_meleeSwingPitchFollow += Math.Clamp( want - _meleeSwingPitchFollow, -step, step );
		return _meleeSwingPitchFollow;
	}

	/// <summary>The strike is over: the recovery keeps the pitch the swing ended on.</summary>
	internal void FreezeMeleeSwingPitchFollow()
	{
		AdvanceSwingPitchFollow();
		_meleeSwingPitchFrozen = true;
	}

	float SwingEyePitchDegrees() =>
		Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } controller ? controller.EyeAngles.pitch : float.NaN;

	/// <summary>
	/// The turn a player's strike path takes about the body's vertical axis, and the drawn upper body with it
	/// (PlayerAnimation.OwnModelTilt.cs): the strike's own turn onto the body's centre line (<see cref="MeleeAttackPath.Landing"/>).
	/// The camera sits on that line, so there is no further turn onto the crosshair.
	/// </summary>
	internal float GetMeleeAimYawDegrees( byte attackType ) =>
		_meleeLandingScan ? 0f : GetMeleeLanding( attackType ).YawDegrees;   // the landing scan reads the path as the clip has it

	readonly Dictionary<(byte Attack, bool Heavy), MeleeAttackPath.Landing> _meleeLandings = new();
	(string Item, float Blade, int Table) _meleeLandingsFor = (null, 0f, -1);
	bool? _meleePathHeavyOverride;
	bool _meleeLandingScan;

	/// <summary>The animation's word on whether the swing it draws is a heavy: what a machine that does not run the swing
	/// (a client) reads the strike path with.</summary>
	internal bool DrawnSwingHeavy { get; set; }

	/// <summary>Light or heavy strike path: the host's swing in flight where there is one, else the swing as drawn.</summary>
	internal bool MeleePathIsHeavy => _meleePathHeavyOverride ?? (_serverMeleeAttack is { } swing ? swing.IsHeavy : DrawnSwingHeavy);

	/// <summary>Where the swing in flight lands (<see cref="MeleeAttackPath.Landing"/>).</summary>
	internal MeleeAttackPath.Landing GetMeleeLanding( byte attackType ) => GetMeleeLanding( attackType, MeleePathIsHeavy );

	/// <summary>Where the current weapon's light or heavy strike of this type lands, worked out once per weapon.</summary>
	internal MeleeAttackPath.Landing GetMeleeLanding( byte attackType, bool heavy )
	{
		if ( _meleeLandingScan )
			return default;                                  // the scan itself reads the path without a turn

		var stamp = (ResolveMeleeEquippedId(), GetMeleeBladeUnits(), PlayerStrikeBlade.Version);
		if ( stamp != _meleeLandingsFor )
		{
			_meleeLandingsFor = stamp;
			_meleeLandings.Clear();
		}

		if ( _meleeLandings.TryGetValue( (attackType, heavy), out var landing ) )
			return landing;

		var before = _meleePathHeavyOverride;
		_meleePathHeavyOverride = heavy;
		_meleeLandingScan = true;
		try
		{
			landing = MeleeAttackPath.ComputeLanding( this, attackType );
		}
		finally
		{
			_meleePathHeavyOverride = before;
			_meleeLandingScan = false;
		}

		_meleeLandings[(attackType, heavy)] = landing;
		return landing;
	}

	float _pawnUnitsPerMeterCache = float.NaN;

	/// <summary>Pawn-space units per designer meter (BodyHeight/1.8 — Citizen 72 ≈ 40 u/m). Cached once per pawn.</summary>
	public float GetPawnUnitsPerMeter()
	{
		if ( float.IsNaN( _pawnUnitsPerMeterCache ) )
		{
			var controller = GameObject.Components.Get<PlayerController>();
			var bodyHeight = controller is not null && controller.IsValid()
				? Math.Max( 24f, controller.BodyHeight )
				: 72f;
			_pawnUnitsPerMeterCache = bodyHeight / 1.8f;
		}

		return _pawnUnitsPerMeterCache;
	}

	float ClampMeleeSwingPitchDegrees( float rawPitchDegrees )
	{
		var min = Math.Min( MeleeSwingMinPitchDegrees, MeleeSwingMaxPitchDegrees );
		var max = Math.Max( MeleeSwingMinPitchDegrees, MeleeSwingMaxPitchDegrees );
		return Math.Clamp( rawPitchDegrees, min, max );
	}

	/// <summary>
	/// Pin the swing basis (yaw + pitch) from the submitted intent — every pawn, local owner included — and remember
	/// the body yaw at that moment. The body keeps following the look during the swing (at the body turn cap,
	/// <see cref="PlayerMovement.BodyTurnDegreesPerSecond"/>, the same in every phase), and its turn
	/// (<see cref="GetSwingTurnDegrees"/>) carries the arc and the damage with it: one basis for the body, the painted
	/// fan and the damage.
	/// </summary>
	internal void PushMeleeAttackBasisFromIntent( in AttackReleaseIntent intent, byte attackType )
	{
		_meleeIntentBasisYawOverride = ResolveIntentCombatBasisYaw( intent, attackType );
		_meleeIntentStartPitchDegrees = ClampMeleeSwingPitchDegrees( ResolveIntentViewPitchDegrees( intent ) );
		_meleeIntentPitchCaptured = true;
		_meleeSwingBodyYaw0 = SwingBodyYawUnwrapped();
		_meleeSwingEyePitch0 = SwingEyePitchDegrees();
		_meleeSwingPitchFollow = 0f;
		_meleeSwingPitchFollowTime = Time.Now;
		_meleeSwingPitchFrozen = false;
	}

	internal void ClearMeleeAttackBasisFromIntent()
	{
		_meleeIntentBasisYawOverride = null;
		_meleeIntentPitchCaptured = false;
		_meleeSwingEyePitch0 = float.NaN;
		_meleeSwingPitchFollow = 0f;
		_meleeSwingBodyYaw0 = float.NaN;
	}

	/// <summary>How far the body (and with it the swing basis) has turned since the swing committed; unwrapped, so a long spin never wraps.</summary>
	float GetSwingTurnDegrees()
	{
		if ( float.IsNaN( _meleeSwingBodyYaw0 ) )
			return 0f;

		var now = SwingBodyYawUnwrapped();
		return float.IsNaN( now ) ? 0f : now - _meleeSwingBodyYaw0;
	}

	/// <summary>The committed swing's yaw including the turn since the click; null when no swing is pinned.</summary>
	float? LiveSwingBasisYaw => _meleeIntentBasisYawOverride is { } pinned ? pinned + GetSwingTurnDegrees() : null;

	static float ResolveIntentCombatBasisYaw( in AttackReleaseIntent intent, byte attackType )
	{
		_ = attackType;
		if ( !float.IsNaN( intent.CombatBasisYawDegrees ) )
			return intent.CombatBasisYawDegrees;

		var forward = intent.ViewForwardOnRelease;
		if ( forward.LengthSquared < 1e-8f )
			forward = intent.ViewForwardOnPress;
		if ( forward.LengthSquared < 1e-8f )
			return 0f;

		var flat = forward.WithY( 0f );
		if ( flat.LengthSquared < 1e-8f )
			return Rotation.LookAt( forward.Normal ).Angles().yaw;

		return Rotation.LookAt( flat.Normal ).Angles().yaw;
	}

	static float ResolveIntentViewPitchDegrees( in AttackReleaseIntent intent )
	{
		if ( !float.IsNaN( intent.CombatBasisPitchDegrees ) )
			return intent.CombatBasisPitchDegrees;

		var forward = intent.ViewForwardOnRelease;
		if ( forward.LengthSquared < 1e-8f )
			forward = intent.ViewForwardOnPress;
		if ( forward.LengthSquared < 1e-8f )
			return 0f;

		return Rotation.LookAt( forward.Normal ).Angles().pitch;
	}

	/// <summary>
	/// Live aim for melee paths — the body's yaw (a swing leaves where the body faces, not where the camera already is;
	/// the camera yaw on pawns without a body tracker) plus influenced pitch for every swing type.
	/// </summary>
	public Rotation GetMeleeCombatBasisRotation( byte attackType )
	{
		var yaw = LiveSwingBasisYaw
		          ?? (Components.Get<PlayerMovement>( FindMode.EverythingInSelf ) is { } movement ? movement.BodyYawDegrees : GetCameraAimRotation().Angles().yaw);
		return GetMeleeCombatBasisRotationForYaw( attackType, yaw );
	}

	/// <summary>Live aim for melee paths when attack type is unknown — yaw-only horizontal basis.</summary>
	public Rotation GetMeleeCombatBasisRotation() => GetCameraYawRotation();

	internal static byte NormalizeCardinalBlockDirection( byte dir ) =>
		dir is (SwingDirs.Left or SwingDirs.Right or SwingDirs.Up) ? dir : SwingDirs.Up;

	/// <summary>Horizontal yaw of the live combat basis for this attack type.</summary>
	public float GetMeleeCombatBasisYaw( byte attackType ) =>
		GetMeleeCombatBasisRotation( attackType ).Angles().yaw;

	/// <summary>Combat basis with an explicit yaw; pitch comes from the shared cursor-aligned swing pitch.</summary>
	public Rotation GetMeleeCombatBasisRotationForYaw( byte attackType, float yawDegrees ) =>
		new Angles( GetMeleeSwingPitchDegrees( attackType ), yawDegrees, 0f ).ToRotation();

	/// <summary>No re-guard cooldown: the guard is responsive (the minimum hold keeps a tap up for <see cref="BlockMinHoldSeconds"/>).</summary>
	CombatChannelRules GetBlockRules() => new CombatChannelRules { CooldownAfterValidReleaseSeconds = 0f };

	/// <summary>Stamina spent per swing (class <c>staminaCost</c>).</summary>
	public float GetPrimaryAttackStaminaCost() => GetMeleeWeaponTimings().StaminaCost;

	/// <summary>What turning a swing heavy costs on top of the light cost already paid on the click.</summary>
	public float GetHeavyExtraStaminaCost()
	{
		var t = GetMeleeWeaponTimings();
		return Math.Max( 0f, t.StaminaHeavyCost - t.StaminaCost );
	}

	/// <summary>Owner → host intent for a swing committed on the click (press = release: there is no hold).</summary>
	AttackReleaseIntent BuildPrimaryAttackIntent( byte swingDir, Vector3 view, Vector3 camera, byte comboStep = 1 )
	{
		_attackIntentSequence++;
		CardinalVectors( swingDir, view, out var swingXz, out var swingV );
		var attackType = ResolveAttackTypeFromCursorDir( swingDir );
		var now = RealTime.GlobalNow;

		return new AttackReleaseIntent
		{
			PressedGlobalSeconds = now,
			ReleasedGlobalSeconds = now,
			ClientCameraPressX = camera.x,
			ClientCameraPressY = camera.y,
			ClientCameraPressZ = camera.z,
			ClientCameraReleaseX = camera.x,
			ClientCameraReleaseY = camera.y,
			ClientCameraReleaseZ = camera.z,
			ViewForwardOnPress = view,
			ViewForwardOnRelease = view,
			ClientPlayerWorldPosition = WorldPosition,
			ClientPlayerWorldRotation = WorldRotation,
			IntentSequence = _attackIntentSequence,
			SwingFromX = swingXz.x,
			SwingFromY = swingXz.y,
			SwingVerticalHint = swingV,
			SwingDir = swingDir,
			AttackType = attackType,
			CombatBasisYawDegrees = GetMeleeCombatBasisYaw( attackType ),
			CombatBasisPitchDegrees = MeleeLookPitchDegrees( GetCameraPitchDegrees() ),
			ComboStep = comboStep
		};
	}

	void OnOwnerValidBlockRelease( CombatButtonIntentSnapshot snapshot )
	{
		var c = _blockLiveSwingDir;
		var vUp = snapshot.ViewDirectionOnRelease ?? snapshot.ViewDirectionOnPress ?? GetViewDirectionForIntent();
		CardinalVectors( c, vUp, out var bxz, out var bv );
		_blockReleaseSwingXz = bxz;
		_blockReleaseSwingVerticalHint = bv;
		_blockReleaseSwingDir = c;
	}

	void DispatchPrimaryAttackReleaseToAuthority( AttackReleaseIntent intent )
	{
		// No busy gate here: this dispatch belongs to the swing already animating on the owner.
		// Gating happens once, on the click (see TryFirePrimaryAttack / IsMeleeAttackChainBusy).

		// Offline: run validation on this machine only.
		// Online: always go through [Rpc.Host] once — avoids host "local dispatch" + any duplicate server path both debiting stamina.
		if ( GameObject.Network is not { Active: true } )
		{
			var auth = ResolveCombatAuthority();
			if ( auth is null )
			{
				var missing = new AttackReleaseResult
				{
					Accepted = false,
					Hit = false,
					DamageDealt = 0f,
					TargetGameObjectId = Guid.Empty,
					DebugCode = AttackReleaseDebugCode.RejectNoCombatAuthority,
					DebugDetail = "No CombatAuthority in scene (assign PlayerCombat.HostCombatAuthority or enable exactly one CombatAuthority)."
				};
				LastServerAttackResult = missing;
				_combatNetDiag = "offline: no CombatAuthority";
				LogCombatDiag( "SERVER (local dispatch)", FormatAttackResultLog( missing ) );
				return;
			}

			var result = auth.ValidateAndApplyPrimaryMelee( GameObject, intent );
			LastServerAttackResult = result;
			_combatNetDiag = $"offline: acc={result.Accepted} hit={result.Hit} dmg={result.DamageDealt:0.#} code={result.DebugCode}";
			LogCombatDiag( "SERVER (local dispatch)", FormatAttackResultLog( result ) );
			if ( result.Accepted )
				SetOwnerExpectsHostMeleeBusy( true );
			return;
		}

		SetOwnerExpectsHostMeleeBusy( true );
		_combatNetDiag = Networking.IsHost ? "host→Rpc.Host (single server pass)" : "RPC->host sent (await result)";
		LogCombatDiag( "CLIENT (dispatch)", "RpcSubmitPrimaryAttackRelease -> host (see editor Output)" );
		RpcSubmitPrimaryAttackRelease( intent );
	}

	void SetOwnerExpectsHostMeleeBusy( bool expects )
	{
		_ownerExpectsHostMeleeBusy = expects;
		_ownerExpectsHostMeleeBusySince = expects ? Time.NowDouble : 0;
	}

	/// <summary>Clear client spam-gate after reject / sweep complete / host cancel / timeout.</summary>
	public void ClearOwnerMeleeBusyExpect( string reason = null )
	{
		var hadBusy = _ownerExpectsHostMeleeBusy;
		SetOwnerExpectsHostMeleeBusy( false );

		if ( hadBusy && !string.IsNullOrWhiteSpace( reason ) )
			LogCombatDiag( "CLIENT / OWNER", $"Cleared owner melee busy expect ({reason})" );
	}

	/// <summary>
	/// One gate for "a swing owns this pawn" on its driver: the recovery / hit-reaction lock, the host swing (windup,
	/// release, recovery) or the owner's own predicted swing timeline (PlayerCombat.Exchange.cs).
	/// </summary>
	bool IsMeleeAttackChainBusy() =>
		IsCombatActionLocked || ServerHasActiveMeleeAttackAction || OwnerSwingPhaseNow() != MeleeSwingPhase.None;

	[Rpc.Host]
	public void RpcSubmitPrimaryAttackRelease( AttackReleaseIntent intent )
	{
		var sx = new Vector2( intent.SwingFromX, intent.SwingFromY );
		var sv = CombatAuthority.ServerClampSwingVertical( intent.SwingVerticalHint );
		LogCombatDiag( "SERVER (Rpc.Host)",
			$"RpcSubmitPrimaryAttackRelease seq={intent.IntentSequence} camP=({intent.ClientCameraPressX:F1},{intent.ClientCameraPressY:F1},{intent.ClientCameraPressZ:F1}) camR=({intent.ClientCameraReleaseX:F1},{intent.ClientCameraReleaseY:F1},{intent.ClientCameraReleaseZ:F1}) {CombatAuthority.FormatSwingLog( sx, sv, intent.SwingDir )}" );
		if ( !Networking.IsHost )
			return;

		if ( !GameObject.IsValid() )
			return;

		// Strict: only this pawn's Network.Owner may drive this RPC. Never treat same Steam on two connections as the same client here.
		if ( Rpc.Caller is { } rpcCaller
		     && GameObject.Network is { Active: true, Owner: { } pawnOwner }
		     && rpcCaller.Id != pawnOwner.Id )
		{
			Log.Warning( $"[PlayerCombat] RpcSubmitPrimaryAttackRelease ignored on {GameObject.Name}: caller {ConnectionIdentity.Format( rpcCaller )} ≠ owner {ConnectionIdentity.Format( pawnOwner )} (by Connection.Id)." );
			return;
		}

		var auth = ResolveCombatAuthority();
		if ( auth is null )
		{
			var missing = new AttackReleaseResult
			{
				Accepted = false,
				Hit = false,
				DamageDealt = 0f,
				TargetGameObjectId = Guid.Empty,
				DebugCode = AttackReleaseDebugCode.RejectNoCombatAuthority,
				DebugDetail = "No CombatAuthority on host during RpcSubmitPrimaryAttackRelease."
			};
			LogCombatDiag( "SERVER (Rpc.Host)", FormatAttackResultLog( missing ) );
			LastServerAttackResult = missing;
			RpcReceiveAttackReleaseResult( missing );
			return;
		}

		var result = auth.ValidateAndApplyPrimaryMelee( GameObject, intent );
		LogCombatDiag( "SERVER (Rpc.Host)", FormatAttackResultLog( result ) );
		LastServerAttackResult = result;
		RpcReceiveAttackReleaseResult( result );
	}

	[Rpc.Owner]
	public void RpcReceiveAttackReleaseResult( AttackReleaseResult result )
	{
		LastServerAttackResult = result;
		_combatNetDiag = $"rpc owner: acc={result.Accepted} hit={result.Hit} dmg={result.DamageDealt:0.#}";
		LogCombatDiag( "CLIENT (Rpc.Owner)", FormatAttackResultLog( result ) );

		// Rejected (including RejectMeleeBusy): the swing is simply lost — drop the predicted swing, press again.
		if ( !result.Accepted )
			OwnerOnSwingRejected( result );

	}

	[Rpc.Owner]
	public void RpcOwnerMeleeSwingComplete( ushort intentSequence, bool anyHit, float totalDamageDealt, Guid firstHitTargetId ) =>
		ApplyAuthoritativeMeleeSweepSummary( intentSequence, anyHit, totalDamageDealt, firstHitTargetId );

	/// <summary>Host cancelled the swing without a normal sweep complete — unlock the owning client.</summary>
	[Rpc.Owner]
	public void RpcOwnerMeleeBusyCleared( string reason ) =>
		ClearOwnerMeleeBusyExpect( string.IsNullOrWhiteSpace( reason ) ? "host cancel" : reason );

	/// <summary>Applies host sweep outcome locally (offline) or from <see cref="RpcOwnerMeleeSwingComplete"/>.</summary>
	public void ApplyAuthoritativeMeleeSweepSummary( ushort intentSequence, bool anyHit, float totalDamageDealt, Guid firstHitTargetId )
	{
		LastMeleeSweepSummary = new MeleeSweepOutcomeSummary
		{
			IntentSequence = intentSequence,
			AnyHit = anyHit,
			TotalDamageDealt = totalDamageDealt,
			FirstHitTargetId = firstHitTargetId
		};

		LastServerAttackResult = new AttackReleaseResult
		{
			Accepted = true,
			Hit = anyHit,
			DamageDealt = totalDamageDealt,
			TargetGameObjectId = firstHitTargetId,
			DebugCode = anyHit ? AttackReleaseDebugCode.OkHit : AttackReleaseDebugCode.OkMiss,
			DebugDetail = $"melee sweep complete seq={intentSequence} totalDealt={totalDamageDealt:0.#}"
		};

		_combatNetDiag = $"rpc owner sweep: seq={intentSequence} anyHit={anyHit} total={totalDamageDealt:0.#}";
		LogCombatDiag( "CLIENT (Rpc.Owner)", FormatAttackResultLog( LastServerAttackResult ) );
		ClearOwnerMeleeBusyExpect( "sweep complete" );
	}

	CombatAuthority ResolveCombatAuthority()
	{
		// Never touch .GameObject on a possibly-stale serialized handle — use IsValid() first (avoids interop NRE after bad prefab/scene saves).
		if ( HostCombatAuthority is { } hostAuth && hostAuth.IsValid() )
			return hostAuth;

		if ( CombatAuthority.Instance is { } singleton && singleton.IsValid() )
			return singleton;

		var scene = Scene;
		if ( scene.IsValid() )
		{
			foreach ( var c in scene.GetAllComponents<CombatAuthority>() )
			{
				if ( c.IsValid() && c.Enabled )
					return c;
			}
		}

		return null;
	}

	/// <summary>One-time warning when this pawn would drive combat but no authority exists (misconfigured scene / prefab).</summary>
	void MaybeWarnCombatAuthorityMisconfigured()
	{
		if ( _combatAuthorityDiagComplete || !GameObject.IsValid() || GameObject.IsProxy || !Active )
			return;

		var cares = GameObject.Network is not { Active: true } || Networking.IsHost || GameObject.Network is { Active: true, IsOwner: true };
		if ( !cares )
			return;

		_combatAuthorityDiagComplete = true;

		if ( ResolveCombatAuthority() is not null )
			return;

		Log.Warning(
			$"[PlayerCombat] {GameObject.Name}: no CombatAuthority resolved (HostCombatAuthority unset/broken, Instance null, none in scene). " +
			"Add an enabled Survival.CombatAuthority (e.g. on NetworkManager) or assign HostCombatAuthority on the player prefab to a scene authority when editing a placed instance." );
	}

	void LogCombatDiag( string where, string body )
	{
		if ( !LogCombatNetworkingToConsole )
			return;

		var flat = body.Replace( "\r\n", " " ).Replace( '\n', ' ' ).Replace( '\r', ' ' );
		while ( flat.Contains( "  " ) )
			flat = flat.Replace( "  ", " " );
		Log.Info( $"[PlayerCombat] {where}: {flat}" );
	}

	static bool IsOpposingLateralSwing( byte a, byte b ) =>
		( a == SwingDirs.Left && b == SwingDirs.Right ) || ( a == SwingDirs.Right && b == SwingDirs.Left );

	static bool IsLateralToUp( byte cur, byte desire ) =>
		( cur == SwingDirs.Left || cur == SwingDirs.Right ) && desire == SwingDirs.Up;

	float SwingFlipCommitThreshold( byte current, byte desire )
	{
		// The player's combat sensitivity: level 1 = these pixels as tuned, level 10 = ~14x (about 100 px of travel).
		var t = SwingFlipCommitPixels * CombatControlSettings.DirectionFlipPixelScale;
		if ( IsOpposingLateralSwing( current, desire ) )
			t += Math.Max( 0f, SwingLateralFlipExtraPixels );
		if ( IsLateralToUp( current, desire ) )
			t *= Math.Clamp( SwingFlipCommitUpFromSideMul, 0.08f, 1f );
		return t;
	}

	static string FormatAttackResultLog( AttackReleaseResult r ) =>
		$"accepted={r.Accepted} hit={r.Hit} dmg={r.DamageDealt:0.#} code={r.DebugCode} | {r.DebugDetail ?? "—"}";

	void DrawCombatInputDebug()
	{
		var y = 64f;
		const float debugScreenX = 48f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ), "[ PlayerCombat ]", size: 12f );
		y += 16f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ), FormatChannel( "Attack2 (block)", BlockAction, _block ), size: 14f );
		y += 18f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ),
			$"atk last click={SwingDirs.Letter( _lockedPrimaryAttackSwingDir )} live={SwingDirs.Letter( _primaryLiveSwingDir )} queued={(_hasQueuedAttackPress ? SwingDirs.Letter( _queuedAttackSwingDir ) : "—")}",
			size: 12f );
		y += 16f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ),
			$"swing blk: {SwingDirs.Letter( _blockLiveSwingDir )}  held={GameInput.Down( BlockAction )}  accum=({_blockLookAccum.x:F2},{_blockLookAccum.y:F2})  mouseΔ=({Input.MouseDelta.x:F2},{Input.MouseDelta.y:F2})",
			size: 12f );
		y += 16f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ),
			$"last block rel: {CombatAuthority.FormatSwingLog( _blockReleaseSwingXz, _blockReleaseSwingVerticalHint, _blockReleaseSwingDir )}",
			size: 12f );
		y += 16f;
		// Facing diagnostics: if target == body while the model LOOKS rotated, the rotation is
		// baked in the animation clip, not the facing write.
		var faceTarget = Components.Get<PlayerMovement>( FindMode.EverythingInSelf ) is { } facingMovement ? $"{facingMovement.BodyYawDegrees:0.#}" : "—";
		var bodyYaw = Components.Get<PlayerAnimation>()?.GetBodyVisualYawDegrees() is { } by ? $"{by:0.#}" : "—";
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ),
			$"facing: target={faceTarget} body={bodyYaw} root={WorldRotation.Angles().yaw:0.#} cam={GetCameraAimRotation().Angles().yaw:0.#}",
			size: 12f );
		y += 16f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ), "[ last server result ]", size: 12f );
		y += 16f;
		var tgt = LastServerAttackResult.TargetGameObjectId;
		var tgtShort = tgt == Guid.Empty ? "—" : (tgt.ToString().Length >= 8 ? tgt.ToString()[..8] : tgt.ToString());
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ),
			$"accepted={LastServerAttackResult.Accepted} hit={LastServerAttackResult.Hit} dmg={LastServerAttackResult.DamageDealt:0.#} code={LastServerAttackResult.DebugCode} tgt={tgtShort}",
			size: 13f );
		y += 16f;
		var detail = LastServerAttackResult.DebugDetail ?? "—";
		if ( detail.Length > 72 )
			detail = detail[..72] + "…";
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ), detail, size: 12f );
		y += 18f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ), "[ net / diag ]", size: 12f );
		y += 16f;
		DebugOverlay.ScreenText( new Vector2( debugScreenX, y ), _combatNetDiag, size: 13f );
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
		{
			y += 16f;
			DebugOverlay.ScreenText( new Vector2( debugScreenX, y ),
				"Tip: CLIENT — host Rpc.Host logs in EDITOR Output.",
				size: 12f );
		}
	}

	static string FormatChannel( string label, string action, CombatChannel ch )
	{
		var state = ch.Down ? "HELD" : "up";
		var cd = ch.CooldownRemainingSeconds > 0f
			? $"  cd={ch.CooldownRemainingSeconds:0.###}s"
			: "";
		var view = ch.Snapshot.ViewDirectionOnPress is { } v
			? $"  view=({v.x:F2},{v.y:F2},{v.z:F2})"
			: "";
		var camPress = ch.Snapshot.CameraPositionOnPress is { } cp
			? $"  camP=({cp.x:F0},{cp.y:F0},{cp.z:F0})"
			: "";
		var camRel = ch.Snapshot.CameraPositionOnRelease is { } cr
			? $"  camR=({cr.x:F0},{cr.y:F0},{cr.z:F0})"
			: "";
		return $"{label} [{action}] {state}  hold={ch.Snapshot.HoldDurationSeconds:0.###}s{cd}{view}{camPress}{camRel}";
	}

	sealed class CombatChannel
	{
		public bool Down { get; private set; }
		public CombatButtonIntentSnapshot Snapshot { get; private set; }

		double? _nextPressAllowedAtGlobal;

		double? _pressGlobal;
		double? _pressSandbox;
		DateTime? _pressUtc;
		Vector3? _viewDirOnPress;
		Vector3? _cameraPositionOnPress;

		Action<CombatButtonIntentSnapshot> _onValidRelease;

		public float CooldownRemainingSeconds =>
			_nextPressAllowedAtGlobal is { } until && RealTime.GlobalNow < until
				? (float)( until - RealTime.GlobalNow )
				: 0f;

		public void Step( string actionName, Func<bool> canStart, Func<bool> canContinue, Func<Vector3> getViewDirection, Func<Vector3> getCameraPosition, CombatChannelRules rules, Action<CombatButtonIntentSnapshot> onValidRelease = null, bool allowHeldStart = false )
		{
			_onValidRelease = onValidRelease;

			var wantsDown = GameInput.Down( actionName );
			var pressed = GameInput.Pressed( actionName );
			var released = GameInput.Released( actionName );

			// allowHeldStart: a press swallowed by cooldown/recovery is not lost — keep holding and
			// the channel begins the first frame the gates open (block/attack start as fast as the
			// timings allow instead of demanding a perfectly timed re-press).
			if ( !Down && (pressed || (allowHeldStart && wantsDown)) )
			{
				if ( _nextPressAllowedAtGlobal is { } notBefore && RealTime.GlobalNow < notBefore )
					return;

				if ( !canStart() )
					return;

				BeginPress( getViewDirection, getCameraPosition );
			}

			if ( Down )
			{
				if ( !wantsDown || released || !canContinue() )
					FinishPress( getCameraPosition, getViewDirection, rules );
				else
				{
					var heldSoFar = _pressGlobal is { } pg0 ? (float)( RealTime.GlobalNow - pg0 ) : 0f;
					Snapshot = new CombatButtonIntentSnapshot
					{
						IsHeld = true,
						HoldDurationSeconds = heldSoFar,
						PressedUtc = _pressUtc,
						PressedGlobalSeconds = _pressGlobal,
						PressedSandboxTimeNowDouble = _pressSandbox,
						ReleasedUtc = null,
						ReleasedGlobalSeconds = null,
						ReleasedSandboxTimeNowDouble = null,
						ViewDirectionOnPress = _viewDirOnPress,
						ViewDirectionOnRelease = null,
						CameraPositionOnPress = _cameraPositionOnPress,
						CameraPositionOnRelease = null
					};
				}
			}
			else if ( !pressed && !released )
			{
				if ( Snapshot.ReleasedGlobalSeconds is null && Snapshot.PressedGlobalSeconds is null )
					Snapshot = default;
			}
		}

		void BeginPress( Func<Vector3> getViewDirection, Func<Vector3> getCameraPosition )
		{
			Down = true;
			_pressGlobal = RealTime.GlobalNow;
			_pressSandbox = Time.NowDouble;
			_pressUtc = DateTime.UtcNow;
			_viewDirOnPress = getViewDirection();
			_cameraPositionOnPress = getCameraPosition();
			Snapshot = new CombatButtonIntentSnapshot
			{
				IsHeld = true,
				HoldDurationSeconds = 0f,
				PressedUtc = _pressUtc,
				PressedGlobalSeconds = _pressGlobal,
				PressedSandboxTimeNowDouble = _pressSandbox,
				ReleasedUtc = null,
				ReleasedGlobalSeconds = null,
				ReleasedSandboxTimeNowDouble = null,
				ViewDirectionOnPress = _viewDirOnPress,
				ViewDirectionOnRelease = null,
				CameraPositionOnPress = _cameraPositionOnPress,
				CameraPositionOnRelease = null
			};
		}

		void FinishPress( Func<Vector3> getCameraPosition, Func<Vector3> getViewDirection, CombatChannelRules rules )
		{
			var releaseGlobal = RealTime.GlobalNow;
			var releaseSandbox = Time.NowDouble;
			var releaseUtc = DateTime.UtcNow;
			var cameraPositionOnRelease = getCameraPosition();
			var viewDirectionOnRelease = getViewDirection();

			Down = false;
			var held = _pressGlobal is { } pg ? (float)( releaseGlobal - pg ) : 0f;

			if ( rules.CooldownAfterValidReleaseSeconds > 0f )
				ScheduleNextPressAllowed( releaseGlobal + rules.CooldownAfterValidReleaseSeconds );

			Snapshot = new CombatButtonIntentSnapshot
			{
				IsHeld = false,
				HoldDurationSeconds = held,
				PressedUtc = _pressUtc,
				PressedGlobalSeconds = _pressGlobal,
				PressedSandboxTimeNowDouble = _pressSandbox,
				ReleasedUtc = releaseUtc,
				ReleasedGlobalSeconds = releaseGlobal,
				ReleasedSandboxTimeNowDouble = releaseSandbox,
				ViewDirectionOnPress = _viewDirOnPress,
				ViewDirectionOnRelease = viewDirectionOnRelease,
				CameraPositionOnPress = _cameraPositionOnPress,
				CameraPositionOnRelease = cameraPositionOnRelease
			};

			_onValidRelease?.Invoke( Snapshot );

			_pressGlobal = null;
			_pressSandbox = null;
			_pressUtc = null;
			_viewDirOnPress = null;
			_cameraPositionOnPress = null;
		}

		void ScheduleNextPressAllowed( double notBeforeGlobal )
		{
			_nextPressAllowedAtGlobal = _nextPressAllowedAtGlobal is { } ex
				? Math.Max( ex, notBeforeGlobal )
				: notBeforeGlobal;
		}
	}
}
