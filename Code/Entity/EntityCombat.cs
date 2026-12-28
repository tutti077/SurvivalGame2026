using System;
using Sandbox;
using Sandbox.Citizen;

namespace Survival;

	/// <summary>
	/// Host-only scav fighter. It plays the directional exchange through the same host intake a remote player's click and
	/// guard report take, so its <see cref="PlayerCombat"/> runs the class rows of the weapon it holds exactly as for a
	/// player — windup, release, recovery, heavy, riposte windup, stuns, chamber, feint, stamina (its
	/// <see cref="EntityVitals"/> bar). This component only decides what to press, when, and when to step away, from the
	/// current difficulty level (<see cref="ScavCombatStyle"/>, <c>Assets/data/scav_combat_styles.json</c>): a ladder from 1, the
	/// scav's real difficulty (the dumbest fighter), through Medium (easy one at a time, Mark 2026-11-14: "the goal is to be
	/// able to handle 2-4 scavs at once") to God (a stand-in for a human opponent: "very close to fighting rumple"), picked
	/// by the host's Dev tools level (<see cref="DevToolsSettings.ScavDifficulty"/>).
	/// <list type="bullet">
	/// <item><b>Defense</b> — an opponent swing within reach and aimed at it is read after a human reaction time from the
	/// click: the guard on the side the blade comes in on (sometimes the wrong side), a backstep out of reach, or — only
	/// when its own windup still fits after that reaction — a timed same-side swing (a chamber). The guard follows a chain
	/// and drops a moment after the swing ends.</item>
	/// <item><b>Offense</b> (needs the attack token) — an opener after a think pause, sides weighted away from its last one
	/// and from the opponent's guard; sometimes a 2nd / 3rd chained hit (pressed in the recovery so it gets the combo
	/// windup), a heavy, a feint into another side, a riposte after blocking a light; it steps out of reach between
	/// sequences and to catch its breath below its stamina reserve.</item>
	/// <item><b>Stun</b> — a landed hit cuts its swing and drops its guard (<see cref="HostOnStunned"/>).</item>
	/// <item><b>Ferals</b> (<see cref="ChargesAttacks"/>, Mark 2026-12-16: "charge attacks as they move forward and release
	/// them when theyre in range. Just attack more!!") — the opener is pressed and held (a charge) while it still runs in,
	/// inside its reach plus one windup's run; the body keeps turning after the target and the charge is let go once the
	/// target, led to the blade's contact, is in reach (held at most <see cref="FeralChargeHoldMaxSeconds"/> past the windup,
	/// then let go anyway). No guard or step back while it charges, no spacing step after its attacks or a hit, no
	/// stamina reserve, and its pauses are <see cref="FeralPauseScale"/> of the level's. Its brain moves it in and out on
	/// the line to the target (never round it, Mark 2026-12-22) from <see cref="OwnStrikeInSeconds"/>,
	/// <see cref="HasChainPlanned"/> and <see cref="OutOfReachUnits"/>; a player just past its reach pulls its swing in
	/// (turn assist and a short lunge, <see cref="TryGetLungeGoal"/>, Mark 2026-12-22). Every few swings it takes a
	/// breather like a Last Oasis Rupu: no attacks for a moment, backed off and sidestepping, maybe behind its guard
	/// (<see cref="IsTakingBreather"/>, <c>EntityCombat.Breather.cs</c>, Mark 2026-12-22). How close it keeps, how fast it
	/// swings and whether it takes breathers follow its fight phase: the opening, the main loop or low health; in every
	/// phase it punishes a whiffed swing and swings at a player who stands in its reach (<see cref="FightPhase"/>,
	/// <c>EntityCombat.FightPhase.cs</c>, Mark 2026-12-24).</item>
	/// </list>
	/// Backsteps are carried out by the brain (<see cref="IsBackingOff"/>, <see cref="BackstepDistanceUnits"/>). Yaw locks
	/// from the click through the release; the body turns toward the target between swings and in the recovery. Against a
	/// target without <see cref="PlayerCombat"/> (a wall it breaches) it swings single lights.
	/// The body animates on every peer with the pawn's sword graph (<c>human_sword.vanmgrph</c>: <c>sword_pose</c>,
	/// <c>sword_attack</c>, <c>b_attack</c>, <c>b_sword_guard</c>, <c>sword_guard_dir</c>, as <c>PlayerAnimation.MeleeSwing.cs</c>
	/// drives them): the cocked pose through the host's windup, the strike when the host's release opens, the guard pose
	/// while the host guard is up. The blade is the held model of <see cref="WeaponProfileId"/> (the club) and the prefab's
	/// PlayerCombat <c>FallbackWeaponClass</c> is that item's class (<c>oneHanded</c>), so a scav holds and swings what the
	/// player holds.
	/// </summary>
[Title( "Entity Combat" )]
public sealed partial class EntityCombat : Component
{
	[Property] public PlayerCombat Combat { get; set; }

	/// <summary>Its own difficulty level on the <c>scav_combat_styles.json</c> ladder (1 = the real scav); 0 follows the
	/// host's Dev tools level. The hook for scaling other melee fighters (Mark 2026-11-15); <c>scav_brawl</c> sets it.</summary>
	[Property, Group( "Duel" ), Title( "Difficulty level (0 = host setting)" ), Range( 0, 7 )]
	public int DifficultyLevel { get; set; }

	/// <summary>The difficulty level right now: its own, else the host's Dev tools level, as its feral type fights it
	/// (the type's row of <c>"types"</c>, EntityCombat.TypeTuning.cs).</summary>
	ScavCombatStyle Style => ScavCombatStyleCatalog.Get( DifficultyLevel > 0 ? DifficultyLevel : DevToolsSettings.ScavDifficulty, StyleTypeKey );

	/// <summary>The target must be this close to the facing before an opener goes out.</summary>
	const float SwingStartDegrees = 25f;
	/// <summary>At the click the swing leads a moving target by its velocity × the windup, at most this far off the facing.</summary>
	const float ReleaseLeadMaxDegrees = 30f;
	/// <summary>Turn rate in the recovery (the body re-aims for the chained swing).</summary>
	const float RecoveryTurnDegreesPerSecond = 220f;
	/// <summary>A chained follow-up is pressed this long before the recovery ends, so it aims at where the target is now.</summary>
	const double ChainPressLeadSeconds = 0.1;
	/// <summary>Its own release must beat the incoming one by this much to keep swinging instead of guarding.</summary>
	const double LandsFirstMarginSeconds = 0.05;
	/// <summary>The opponent's swing counts as aimed at it inside this cone of its basis.</summary>
	const float ThreatConeDegrees = 75f;
	/// <summary>Extra reach (units) on top of the opponent's weapon reach before its swing counts as a threat.</summary>
	const float ThreatReachSlackUnits = 24f;

	// ---- ferals: charged attacks on the move (Mark 2026-12-16: "they should kinda charge attacks as they move forward and
	// release them when theyre in range. Just attack more!!"). Gated by ChargesAttacks; robots keep the duel as it was.
	/// <summary>The charge (its opener, held) starts this far past its reach: what it runs in one light windup, at most this (m).</summary>
	const float FeralChargeLeadMaxMeters = 2.5f;
	/// <summary>Held past the light windup at most this long while it closes; then it lets go (a whiff if the target got away).</summary>
	const float FeralChargeHoldMaxSeconds = 0.6f;
	/// <summary>Turn rate while charging: the body (and the pinned swing) follows a target that keeps moving.</summary>
	const float FeralChargeTurnDegreesPerSecond = 360f;
	/// <summary>A charge may start with the target this far off its facing (it keeps turning while it charges).</summary>
	const float FeralChargeStartDegrees = 45f;
	/// <summary>The release check leads both bodies to the blade's contact: the release opens, then this long (about half the active).</summary>
	const float FeralContactLeadSeconds = PlayerCombat.ChamberContactLeadSeconds + 0.1f;
	/// <summary>Ferals' think pause, takeover pause and defensive wait are the difficulty level's x this (the ladder still
	/// orders them: a higher level pauses less).</summary>
	const float FeralPauseScale = 0.3f;

	/// <summary>Log every duel decision to the console (<c>[Duel]</c>: guard / chamber / opener / chain / feint / heavy / riposte / stun).</summary>
	[Property, Group( "Debug" ), Title( "Log duel decisions" )]
	public bool LogDuel { get; set; }

	/// <summary>Height of the swing's view origin above the feet (the intent's camera).</summary>
	[Property, Group( "Swing" )] public float EyeHeight { get; set; } = 64f;

	readonly Random _rng = new();
	GameObject _attackTarget;
	Rotation _attackRotation;
	Rotation _lockedAttackRotation;
	bool _engaged;
	ushort _intentSequence;

	Vector3 _targetVelocity;
	Vector3 _targetSamplePos;
	double _targetSampleAt;

	// ---- host: opponent
	GameObject _foeOf;
	PlayerCombat _foe;
	ushort _threatSeq;
	/// <summary><see cref="MeleeAttackTypes"/> of the tracked swing when last read (a heavy morph changes it mid-swing).</summary>
	byte _threatType;
	bool _threatTracked;
	MeleeSwingPhase _threatPhase;
	/// <summary>Whose swing the defense is reading: the target, or another fighter whose swing lands first (a player
	/// watches every attacker, not only the one they swing at — Mark 2026-11-15 brawl: a level 5 took every second
	/// attacker's hit unseen).</summary>
	PlayerCombat _threatFoe;
	/// <summary>Hostile fighters within <see cref="ThreatScanMeters"/> (the target first), refreshed every 0.25 s.</summary>
	readonly System.Collections.Generic.List<PlayerCombat> _nearFoes = new();
	double _nearFoesAt;
	EntityBrain _brain;
	const float ThreatScanMeters = 4f;
	enum ThreatResponse : byte { None, Block, Chamber, Backstep }
	ThreatResponse _response;
	bool _wrongSide;
	bool _guardSideChosen;
	double _reactAt;

	// ---- host: guard (what this fighter "holds"; PlayerCombat decides when it actually stands)
	bool _wantGuard;
	byte _wantGuardDir = SwingDirs.Up;
	double _guardDropAt = double.MaxValue;
	/// <summary>A broken guard is let go, then pressed again no sooner than this (a human release + press).</summary>
	double _guardRepressAt;
	bool _guardSent;
	byte _guardSentDir = byte.MaxValue;
	float _guardSentYaw;
	/// <summary>A one-frame guard press (the feint) — released on the next frame.</summary>
	bool _guardPulse;
	bool _riposteArmed;
	/// <summary>The current riposte window was already rolled for.</summary>
	bool _riposteWindowSeen;

	// ---- host: offense
	ushort _ownSeq;
	ushort _planSeq;
	int _comboPlanned = 1;
	int _chainPressedAfterStep;
	bool _heavyPlanned;
	double _heavyReleaseAfter;
	bool _releaseSent;
	bool _feintPlanned;
	double _feintAfter;
	byte _lastSwingDir = SwingDirs.Up;
	double _nextOffenseAt;
	bool _sequenceActive;
	bool _ownWasActive;
	double _stunnedUntil;
	/// <summary>Hit a moment ago: guards more and quicker, holds its openers until this (or until the opponent raises a guard).</summary>
	double _defensiveUntil;

	bool IsDefensive( double now ) => now < _defensiveUntil;

	// ---- host → every peer: presentation
	ushort _presentedSeq;
	MeleeSwingPhase _presentedPhase;

	public bool IsEngaged => _engaged;

	double _backstepUntil;
	/// <summary>Out of breath (stamina under the style's reserve): no openers, it keeps out of reach until it has refilled.</summary>
	bool _catchingBreath;
	EntityVitals _vitals;

	/// <summary>Host: it wants to step back out of the opponent's reach (dodge, spacing, catching its breath) — the brain moves it.</summary>
	public bool IsBackingOff => Time.NowDouble < _backstepUntil;

	/// <summary>Host: how far from the target (units, centre to centre) the backstep aims.</summary>
	public float BackstepDistanceUnits { get; private set; } = 100f;

	void BeginBackstep( float seconds, string why )
	{
		var reach = _foe is not null ? _foe.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right ) : Combat.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right );
		BackstepDistanceUnits = reach + TerrainWorldUnits.MetersToEngine( Math.Max( 0f, Style.BackstepMeters ) );
		_backstepUntil = Math.Max( _backstepUntil, Time.NowDouble + Math.Max( 0.1f, seconds ) );
		Duel( $"backstep {seconds:0.00}s to {BackstepDistanceUnits / 40f:0.0} m ({why})" );
	}

	/// <summary>Host: it took a hit — a short step back out of reach (Mark 2026-12-01). The brain calls it after the hit's state change.
	/// A feral presses on instead (Mark 2026-12-16: no walking backward and forward); the hit's stun still holds it.</summary>
	internal void HostBackstepFromHit()
	{
		if ( Combat is null || IsMovementLocked || ChargesAttacks )
			return;

		BeginBackstep( Style.BackstepSeconds, "hit" );
	}

	/// <summary>Brain → combat each frame: false holds openers back (another attacker has the token, <see cref="EntityAttackSlots"/>). Defense never waits for it.</summary>
	public bool AttackPermitted { get; set; } = true;

	/// <summary>Seconds a token it hands back stays shut to the other attackers of the same target (<see cref="EntityAttackSlots"/>).</summary>
	internal float RollTakeoverPause()
	{
		var st = Style;
		var pause = RandRange( st.TakeoverPauseMinSeconds, Math.Max( st.TakeoverPauseMinSeconds, st.TakeoverPauseMaxSeconds ) );
		return ChargesAttacks ? pause * FeralPauseScale * FightPhasePauseScale() : pause;
	}

	/// <summary>
	/// A feral (<see cref="EntityKind.Feral"/>): it charges its openers while it runs in and lets them go in reach, keeps no
	/// spacing after its attacks or a hit, ignores the stamina reserve and pauses <see cref="FeralPauseScale"/> as long
	/// between attacks. Robots (and anything without vitals) keep the plain duel.
	/// </summary>
	public bool ChargesAttacks => (_vitals ??= Components.Get<EntityVitals>()) is { Kind: EntityKind.Feral };

	/// <summary>Light windup of its weapon (engine seconds, the stagger scale included) - how long a tapped swing takes to strike.</summary>
	float LightWindupSeconds() => Combat is null ? 0.6f : Combat.GetMeleeWeaponTimings().WindupSeconds * Combat.AttackWindupScale;

	/// <summary>How far past its reach a feral starts the charge at <paramref name="moveSpeed"/> (units): the run of one light
	/// windup, capped at <see cref="FeralChargeLeadMaxMeters"/>. The brain hands Chasing to Attacking inside it.</summary>
	public float ChargeLeadUnits( float moveSpeed ) =>
		Math.Clamp( moveSpeed * LightWindupSeconds(), 0f, TerrainWorldUnits.MetersToEngine( FeralChargeLeadMaxMeters ) );

	// ---- host: the charge (ferals)
	/// <summary>The opener now winding up is a feral charge (sequence <see cref="_planSeq"/>): it tracks the target and is let go here.</summary>
	bool _chargePlanned;
	Vector3 _selfVelocity;
	Vector3 _selfSamplePos;
	double _selfSampleAt;
	/// <summary>The charging swing's light windup as the host scheduled it (read at its first tick, before a charge grows it).</summary>
	float _chargeWindupSeconds;

	/// <summary>Free for the next opener (the think pause after its last sequence has run out; a feral's breather is over,
	/// EntityCombat.Breather.cs).</summary>
	public bool IsReadyToSwing => Time.NowDouble >= _nextOffenseAt && !IsMovementLocked && Time.NowDouble >= _stunnedUntil
	                              && !IsTakingBreather;

	/// <summary>Host: its own swing is winding up (the body may still step in).</summary>
	public bool IsWindingUp => Combat is not null && Combat.TryGetHostSwing( out var s ) && s.Phase == MeleeSwingPhase.Windup;

	/// <summary>Host: its own swing is in the release or the recovery (feet planted).</summary>
	public bool IsSwingInFlight => Combat is not null && Combat.TryGetHostSwing( out var s ) && s.Phase != MeleeSwingPhase.Windup;

	/// <summary>Host: its own swing is in the recovery (the body re-aims, the feet may move again).</summary>
	public bool IsRecovering => Combat is not null && Combat.TryGetHostSwing( out var s ) && s.Phase == MeleeSwingPhase.Recovery;

	// ---- host → brain: the feral in-and-out (Mark 2026-12-22: "They shouldn't be like rotating around the player, they
	// should just back in and out while they attack so players can kinda miss their own attacks while the feral lands theres")

	/// <summary>The difficulty level it fights at now (the brain reads the feral tuning from it).</summary>
	internal ScavCombatStyle CurrentStyle => Style;

	/// <summary>Host: still staggered by a hit it took (no attack until it ends).</summary>
	public bool IsStaggered => Time.NowDouble < _stunnedUntil;

	/// <summary>Host: its own swing in flight is part of a sequence with a chained follow-up still to press (a feral stays
	/// in for it instead of stepping out in the recovery; the chain is only pressed in reach).</summary>
	public bool HasChainPlanned =>
		_sequenceActive && Combat is not null && Combat.TryGetHostSwing( out var own ) && own.ComboStep < _comboPlanned;

	/// <summary>Host: seconds until its winding-up swing strikes (a planned heavy: until it lets it go); 0 when not winding
	/// up or when a feral charge is already held past its windup. The brain times a feral's step back in with it, so the
	/// feral arrives as the blade comes round instead of standing in reach through the windup.</summary>
	public float OwnStrikeInSeconds
	{
		get
		{
			if ( Combat is null || !Combat.TryGetHostSwing( out var own ) || own.Phase != MeleeSwingPhase.Windup )
				return 0f;

			var windup = IsChargeSwing( in own ) && _chargeWindupSeconds > 0f ? _chargeWindupSeconds : own.WindupSeconds;
			var strikeAfter = own.Sequence == _planSeq && _heavyPlanned ? Math.Max( windup, _heavyReleaseAfter ) : windup;
			return (float)Math.Max( 0.0, own.StartedAt + strikeAfter - Time.NowDouble );
		}
	}

	/// <summary>Host: a feral's distance (units, centre to centre, before the body radius) for stepping out of reach between
	/// its swings: the opponent's reach (its own when the target has no <see cref="PlayerCombat"/>) plus the level's
	/// <see cref="ScavCombatStyle.FeralOutStepMeters"/>.</summary>
	public float OutOfReachUnits
	{
		get
		{
			var reach = _foe is not null
				? _foe.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right )
				: Combat?.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right ) ?? 76f;
			return reach + TerrainWorldUnits.MetersToEngine( Math.Max( 0f, Style.FeralOutStepMeters ) );
		}
	}

	/// <summary>Any of its own swings in flight, or one stored to chain — the brain must not cancel or retarget.</summary>
	public bool IsMovementLocked => IsAttackCommitted;

	/// <summary>A swing in flight or a follow-up stored to fire.</summary>
	public bool IsAttackCommitted =>
		Combat is not null && (Combat.ServerHasActiveMeleeAttackAction || Combat.HostHasPendingSwing);

	// ---- sword presentation (host writes, every peer plays)

	/// <summary>Equipment profile whose held model the scav carries (Mark 2026-11-04: "Make the scav use the same sword model as us").</summary>
	[Property, Group( "Weapon" ), Title( "Weapon profile (equipment_profiles.json id)" )]
	public string WeaponProfileId { get; set; } = "club_wood";

	/// <summary>Host → everyone: its swing is winding up — the sword holds the cocked pose of <see cref="SwingAttackType"/>.</summary>
	[Sync( SyncFlags.FromHost )] public bool SwordCocked { get; private set; }

	/// <summary>Host → everyone: <see cref="MeleeAttackTypes"/> of the cocked / striking swing.</summary>
	[Sync( SyncFlags.FromHost )] public byte SwingAttackType { get; private set; }

	/// <summary>Host → everyone: bumps when a release opens; each peer fires the strike clip.</summary>
	[Sync( SyncFlags.FromHost )] public int StrikeSerial { get; private set; }

	/// <summary>Host → everyone: the windup of the swing now cocked; each peer draws the wind-up clip over it like a pawn's.</summary>
	[Sync( SyncFlags.FromHost )] public float SwingWindupSeconds { get; private set; }

	/// <summary>
	/// Strike clip wall-clock length - the pawn's (Mark 2026-11-17: scavs "arent using the same animations ... I want them
	/// to have the exact same speeds as players"; was 0.40 s, so a scav's settle and its next wind-up ran on another clock).
	/// </summary>
	const float StrikeClipSeconds = PlayerAnimation.StrikeClipLengthSeconds;
	const int GraphHoldtypeMeleeWeapons = 6;
	const int GraphHandRight = 1;

	// Graph sword_pose / sword_attack values (PlayerAnimation.SwordPose / SwordAttack).
	const int PoseCockedL = PlayerAnimation.SwordPose.CockedL, PoseRest = PlayerAnimation.SwordPose.Rest,
		PoseCombatReady = PlayerAnimation.SwordPose.CombatReady,
		PoseCockedR = PlayerAnimation.SwordPose.CockedR, PoseCockedOver = PlayerAnimation.SwordPose.CockedOver;
	const int StrikeR = 0, StrikeL = 1, StrikeOver = 2;

	SkinnedModelRenderer _body;
	CitizenAnimationHelper _animHelper;
	bool _bodySearched;
	bool _holdApplied;
	bool _strikeSeenInit;
	int _strikeSeen;
	double _strikeEndsAt;
	/// <summary>On guard until then: the carry after a swing or the guard (the strike clips settle into it).</summary>
	double _combatStanceUntil = double.NegativeInfinity;
	/// <summary>Scavs stay on guard this long after a swing or the guard (the players' time is PlayerAnimation.CombatStanceSeconds).</summary>
	const float CombatStanceSeconds = 5f;

	/// <summary>The carry's <c>sword_pose</c>: on guard after a swing or the guard, else the waist.</summary>
	int CarryPose( double now ) => now < _combatStanceUntil ? PoseCombatReady : PoseRest;
	int _appliedPose = -1;
	float _appliedWind = -1f;
	bool _appliedInterrupt;
	/// <summary>Until when the strike cut on contact holds <c>b_sword_interrupt</c> (the graph leaves the attack state).</summary>
	double _strikeCutUntil;
	/// <summary>When the last strike was cut on contact: a strike serial that lands just after it belongs to that swing.</summary>
	double _strikeCutAt = double.NegativeInfinity;
	bool _cockShown;
	double _cockShownAt;
	float _windFrom;
	int _appliedGuard = -1;
	int _appliedGuardDir = -1;
	GameObject _sword;
	HeldModelFit _swordFit;
	/// <summary>Where the fist sits on the held model, as a fraction of its length up from the butt (the pawn's
	/// MeleeDemoStickGripAlongLength); <see cref="PlayerCombat.GetMeleeBladeUnits"/> measures an entity's blade from it.</summary>
	internal const float SwordGripAlongLength = 0.12f;
	bool _swordTried;

	/// <summary>Its own attack sequence (an opener and any chain / feint follow-up) ended — the brain returns the attack token.</summary>
	public event Action AttackCycleFinished;

	/// <summary>Every enabled scav fighter on this machine, for the pawn HUD's incoming-attack icon (a static list, no scene scan).</summary>
	static readonly System.Collections.Generic.List<EntityCombat> _fighters = new();
	public static System.Collections.Generic.IReadOnlyList<EntityCombat> Fighters => _fighters;

	/// <summary>Every peer: the cocked wind-up a player reads is on screen.</summary>
	public bool IsWindupShown { get; private set; }

	/// <summary><see cref="MeleeAttackTypes"/> of the wind-up on screen (valid while <see cref="IsWindupShown"/>).</summary>
	public byte WindupAttackType { get; private set; }

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_fighters.Add( this );
	}

	protected override void OnDisabled()
	{
		_fighters.Remove( this );
		IsWindupShown = false;
		base.OnDisabled();
	}

	public void SetEngaged( bool engaged )
	{
		if ( _engaged == engaged )
			return;

		if ( !engaged && IsMovementLocked )
			return;

		_engaged = engaged;
		if ( !engaged )
			ResetCycle();
	}

	public void SetAttackTarget( GameObject target ) => _attackTarget = target;

	public void TickCombat( GameObject target )
	{
		SetAttackTarget( target );
		SetEngaged( true );
	}

	/// <summary>Out of the fight (state change): drop the guard and every plan; a swing in flight finishes on its own.</summary>
	public void ResetCycle()
	{
		CancelHeldCharge( "out of the fight" );
		_backstepUntil = 0;
		_defensiveUntil = 0;
		ResetBreather();
		_wantGuard = false;
		_guardPulse = false;
		_riposteArmed = false;
		_response = ThreatResponse.None;
		_feintPlanned = false;
		_heavyPlanned = false;
		if ( !IsProxy && Combat is not null && _guardSent )
			SendGuard( false );
	}

	protected override void OnStart()
	{
		Combat ??= Components.Get<PlayerCombat>();
	}

	/// <summary>Host: a landed hit stunned it (its PlayerCombat already cut the swing): guard down, no attack until it ends.</summary>
	internal void HostOnStunned( float seconds )
	{
		var now = Time.NowDouble;
		_stunnedUntil = Math.Max( _stunnedUntil, now + seconds );
		_tellUntil = double.NaN;
		Combat?.ApplyAttackLock( seconds );
		_wantGuard = false;
		_guardPulse = false;
		_riposteArmed = false;
		_feintPlanned = false;
		_heavyPlanned = false;
		_response = ThreatResponse.None;
		if ( Combat is not null && _guardSent )
			SendGuard( false );
		_nextOffenseAt = Math.Max( _nextOffenseAt, _stunnedUntil + RandRange( 0.06f, 0.31f ) );
		var defensive = Style.DefensiveSeconds * (ChargesAttacks ? FeralPauseScale : 1f);
		// A feral at low health never turns defensive: it swings on (EntityCombat.FightPhase.cs).
		if ( ChargesAttacks && FightPhase == FeralFightPhase.LowHealth )
			defensive = 0f;
		if ( defensive > 0f )
			_defensiveUntil = Math.Max( _defensiveUntil, _stunnedUntil + defensive );
		Duel( $"stunned {seconds:0.00}s{(defensive > 0f ? $", defensive {defensive:0.0}s" : "")}" );
	}

	protected override void OnUpdate()
	{
		if ( !Active || !GameObject.IsValid() )
			return;

		TickAttackPresentation();

		if ( GameObject.IsProxy )
			return;

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		// Dead: the body lies a minute now (CorpseSystem); nothing turns it or swings with it.
		if ( (_vitals ??= Components.Get<EntityVitals>()) is { IsDead: true } )
			return;

		Combat ??= Components.Get<PlayerCombat>();
		if ( Combat is null || !Combat.Enabled )
			return;

		var now = Time.NowDouble;
		var ownActive = Combat.TryGetHostSwing( out var own );
		PresentOwnSwing( ownActive, in own );
		TickSequenceEnd( ownActive, now );

		// Locked from the click through the release, whatever the brain does.
		if ( ownActive && own.Phase is MeleeSwingPhase.Windup or MeleeSwingPhase.Release )
			GameObject.WorldRotation = _lockedAttackRotation;

		if ( !_engaged || _attackTarget is not { IsValid: true } )
		{
			// A held charge never strikes by itself: with nobody to swing at it is dropped, not left cocked.
			CancelHeldCharge( "no target" );
			if ( _guardSent && !IsAttackCommitted )
				ResetCycle();
			return;
		}

		UpdateAttackRotation();
		SampleTargetVelocity();
		SampleSelfVelocity();
		if ( ownActive && own.Phase == MeleeSwingPhase.Windup && IsChargeSwing( in own ) )
			TrackChargeAim();
		else if ( ownActive && own.Phase == MeleeSwingPhase.Windup )
			TickLungeTurn( in own );   // the feral magnet's turn assist (EntityCombat.Lunge.cs)
		if ( !ownActive || own.Phase == MeleeSwingPhase.Recovery )
		{
			if ( _wantGuard && _threatFoe is not null && _threatFoe != _foe && _threatFoe.IsValid() )
				TurnToward( _threatFoe.WorldPosition );
			else
				TurnTowardTarget( ownActive );
		}

		RefreshFoe();
		if ( _foe is not null )
			TrackFight( now );   // a feral's fight phase: a new opponent starts a fresh fight (EntityCombat.FightPhase.cs)
		if ( now < _stunnedUntil )
		{
			if ( _guardSent )
				SendGuard( false );
			return;
		}

		if ( _foe is not null )
			TickDefense( now, ownActive );

		TickFightPhase( now, ownActive );   // a feral punishes a whiff and presses a player standing in its reach
		TickBreather( now );   // a feral's breather: crowded check, end, held guard (EntityCombat.Breather.cs)
		TickOffense( now, ownActive, in own );
		TickGuardOutput( now );
	}

	// ------------------------------------------------------------------ host: presentation of its own swing

	/// <summary>Host: cocked while the host's windup runs, the strike serial bumps when the release opens.</summary>
	void PresentOwnSwing( bool ownActive, in HostSwingView own )
	{
		var phase = ownActive ? own.Phase : MeleeSwingPhase.None;
		var cocked = phase == MeleeSwingPhase.Windup;
		if ( ownActive )
			SwingAttackType = own.AttackType;
		// Written before SwordCocked so a peer gets both in the same update.
		if ( cocked && !SwordCocked )
			SwingWindupSeconds = own.WindupSeconds;

		if ( ownActive && phase == MeleeSwingPhase.Release
		     && (_presentedSeq != own.Sequence || _presentedPhase == MeleeSwingPhase.Windup) )
		{
			StrikeSerial++;
			CountBreatherSwing();   // a feral's swings toward its next breather (EntityCombat.Breather.cs)
			CountFightSwing();      // and toward the end of its fight's opening (EntityCombat.FightPhase.cs)
		}

		if ( SwordCocked != cocked )
			SwordCocked = cocked;
		_presentedSeq = ownActive ? own.Sequence : _presentedSeq;
		_presentedPhase = phase;
	}

	/// <summary>Host: its attack sequence ended (no swing, nothing stored) — the think pause starts, the token goes back.</summary>
	void TickSequenceEnd( bool ownActive, double now )
	{
		var busy = ownActive || Combat.HostHasPendingSwing;
		if ( busy )
		{
			_ownWasActive = true;
			return;
		}

		if ( !_ownWasActive )
			return;

		_ownWasActive = false;
		_heavyPlanned = false;
		_releaseSent = false;
		_chargePlanned = false;
		if ( _feintPlanned || _riposteArmed )
			return;   // the feint's follow-up / the riposte is part of the same sequence

		if ( _sequenceActive )
		{
			_sequenceActive = false;
			var st = Style;
			var gap = _foe is not null ? RandRange( st.ThinkMinSeconds, st.ThinkMaxSeconds ) : st.BreachSwingGapSeconds * RandRange( 0.6f, 1.4f );
			var feral = _foe is not null && ChargesAttacks;
			if ( feral )
				gap *= FeralPauseScale * FightPhasePauseScale();   // low health: as fast as it can (EntityCombat.FightPhase.cs)
			_nextOffenseAt = Math.Max( _nextOffenseAt, now + gap );
			// Every sequence ends with a short step back out of reach (Mark 2026-12-01: "back up a little bit after every
			// time they attack"); the brain circles out there until the think pause lets it back in. Not a feral: no spacing
			// backstep (Mark 2026-12-16: "Instead of like walking backward and forward ... Just attack more!!"); its brain
			// steps it straight back out along the line in the recovery and in again with the next charge (the in-and-out,
			// Mark 2026-12-22, EntityBrain.TickFeralAttackMovement).
			if ( _foe is not null && !feral )
				BeginBackstep( Math.Min( gap, RandRange( 0.4f, 0.8f ) ), "spacing" );
			// A feral that has thrown its few swings takes a breather instead of charging straight back in (Mark 2026-12-22:
			// "there should be some breaks in there where they back up a little bit, stop attacking ... act like last oasis
			// rupus"; EntityCombat.Breather.cs). The think pause runs alongside; the longer of the two holds the next opener.
			if ( feral )
				TryBeginBreather( now );
			AttackCycleFinished?.Invoke();
		}
	}

	// ------------------------------------------------------------------ host: defense

	void RefreshFoe()
	{
		if ( _foeOf == _attackTarget )
			return;

		_foeOf = _attackTarget;
		_nearFoesAt = 0;
		_foe = _attackTarget.Components.Get<PlayerCombat>( FindMode.EverythingInSelfAndDescendants );
		if ( _foe == Combat )
			_foe = null;
		_threatTracked = false;
		_response = ThreatResponse.None;
	}

	/// <summary>Host: read the opponent's swing — answer a new one (guard / chamber / take it), follow a chain, drop the guard after.</summary>
	void TickDefense( double now, bool ownActive )
	{
		var threat = PickThreatFoe( now );
		if ( threat != _threatFoe )
		{
			_threatFoe = threat;
			_threatTracked = false;
		}

		if ( !_threatFoe.TryGetHostSwing( out var sw ) )
		{
			_threatPhase = MeleeSwingPhase.None;
			if ( _wantGuard && _guardDropAt == double.MaxValue )
				_guardDropAt = now + Style.GuardLingerSeconds * RandRange( 0.6f, 1.4f );
			return;
		}

		if ( !_threatTracked || sw.Sequence != _threatSeq )
		{
			_threatTracked = true;
			_threatSeq = sw.Sequence;
			_threatType = sw.AttackType;
			_response = ThreatResponse.None;
			_wrongSide = false;
			_guardSideChosen = false;
			var st = Style;
			// Hit a moment ago (the Rupu pattern): it is watching the opponent, so it reads quicker and guards more often.
			var defensive = IsDefensive( now );
			var reaction = defensive
				? RandRange( st.DefensiveReactionMinSeconds, st.DefensiveReactionMaxSeconds )
				: RandRange( st.ReactionMinSeconds, st.ReactionMaxSeconds );
			var blockChance = defensive ? Math.Max( st.BlockChance, st.DefensiveBlockChance ) : st.BlockChance;
			_reactAt = now + reaction;
			if ( IsThreatening( _threatFoe, in sw ) )
			{
				var chamberable = !sw.IsHeavy && !sw.IsHeavyHolding && !ownActive && !Combat.IsAttackLocked
				                  && ChamberFitsAfter( in sw, now + reaction );
				if ( chamberable && Roll( st.ChamberChance ) )
					_response = ThreatResponse.Chamber;
				else if ( Roll( blockChance ) )
				{
					_response = ThreatResponse.Block;
					_wrongSide = Roll( st.WrongGuardChance );
				}
				else if ( !ownActive && !(ChargesAttacks && FightPhase == FeralFightPhase.LowHealth) && Roll( st.BackstepChance ) )
				{
					// Stepping back needs no read of the side: a quicker reaction than the guard's.
					_response = ThreatResponse.Backstep;
					_reactAt = now + RandRange( st.BackstepReactionMinSeconds, st.BackstepReactionMaxSeconds );
				}

				if ( _response != ThreatResponse.None && OwnSwingLandsFirst( now, _threatFoe, in sw ) )
				{
					_response = ThreatResponse.None;
					Duel( "its own swing lands first - keeps swinging" );
				}
				else if ( _response != ThreatResponse.None && IsChargeWindingUp() )
				{
					// A feral's charge is committed: no guard (it would feint the charge away), no step back - it trades.
					_response = ThreatResponse.None;
					Duel( "charging - presses on" );
				}
			}

			Duel( $"foe swing {(_threatFoe == _foe ? "" : $"({_threatFoe.GameObject.Name}, not its target) ")}seq={sw.Sequence} {MeleeAttackTypes.Label( sw.AttackType )} step={sw.ComboStep} -> {_response}{(_wrongSide ? " (wrong side)" : "")} react {(_reactAt - now):0.00}s{(IsThreatening( _threatFoe, in sw ) ? "" : $" (not aimed at it: {ThreatReason( _threatFoe, in sw )})")}" );
			// A guard already up for the last swing of a chain stays up and re-reads the side after the reaction.
			if ( _response != ThreatResponse.Block && _wantGuard )
				_guardDropAt = now + Style.GuardLingerSeconds * RandRange( 0.6f, 1.4f );
		}
		else if ( sw.AttackType != _threatType )
		{
			// The foe morphed its held heavy to another side (PlayerCombat.HeavyMorph.cs): a guard that already picked a
			// side re-reads it after a fresh reaction (and may misread again); meanwhile it stays on the old side.
			_threatType = sw.AttackType;
			if ( _response == ThreatResponse.Block && _guardSideChosen )
			{
				var st = Style;
				_guardSideChosen = false;
				_wrongSide = Roll( st.WrongGuardChance );
				_reactAt = now + (IsDefensive( now )
					? RandRange( st.DefensiveReactionMinSeconds, st.DefensiveReactionMaxSeconds )
					: RandRange( st.ReactionMinSeconds, st.ReactionMaxSeconds ));
				Duel( $"foe morphed its heavy to {MeleeAttackTypes.Label( sw.AttackType )} - re-reads the side in {(_reactAt - now):0.00}s" );
			}
		}

		// The swing ended its release: the guard lingers a moment, then drops (a chained swing re-arms it).
		if ( sw.Phase == MeleeSwingPhase.Recovery && _threatPhase != MeleeSwingPhase.Recovery && _wantGuard )
			_guardDropAt = now + Style.GuardLingerSeconds * RandRange( 0.6f, 1.4f );
		_threatPhase = sw.Phase;

		if ( _response == ThreatResponse.Chamber )
		{
			TryChamber( now, in sw );
			return;
		}

		if ( _response == ThreatResponse.Backstep )
		{
			if ( now < _reactAt )
				return;
			_response = ThreatResponse.None;
			if ( !Combat.ServerHasActiveMeleeAttackAction )
				BeginBackstep( Style.BackstepSeconds, "dodging its swing" );
			return;
		}

		if ( _response != ThreatResponse.Block || now < _reactAt || sw.Phase == MeleeSwingPhase.Recovery )
			return;

		// A guard read before a feral pressed its charge: the charge goes on (the guard press would feint it away).
		if ( IsChargeWindingUp() )
		{
			_response = ThreatResponse.None;
			Duel( "charging - lets the guard go" );
			return;
		}

		// The side is fixed by the attacker's basis at its click: read it once per swing.
		if ( !_guardSideChosen )
		{
			_guardSideChosen = true;
			var incoming = MeleeBlockResolution.ResolveIncomingSideLatched( Combat, _threatFoe.GameObject, sw.AttackType );
			_wantGuardDir = _wrongSide ? OtherSide( incoming ) : incoming;
			Duel( $"guard {SwingDirs.Letter( _wantGuardDir )} (blade from {SwingDirs.Letter( incoming )})" );
		}

		// Its own opener still winding up: the guard press feints it (PlayerCombat); past the windup the guard waits for
		// its swing to end.
		_wantGuard = true;
		_guardDropAt = double.MaxValue;
		_riposteArmed = false;
		_feintPlanned = false;
	}

	/// <summary>Host: start its own swing so its release meets the incoming blade from the same side (± the chamber tolerance).</summary>
	void TryChamber( double now, in HostSwingView sw )
	{
		if ( double.IsNaN( sw.ReleaseStartAt ) )
		{
			_response = ThreatResponse.Block;
			return;
		}

		var t = Combat.GetMeleeWeaponTimings();
		// A chamber mirrors the incoming attack: its windup is that side's (a riposte keeps its own).
		var windup = (Combat.HostRiposteWindowOpen ? t.RiposteWindupSeconds : t.WindupSeconds * t.WindupScaleFor( MeleeAttackTypes.Mirror( sw.AttackType ) )) * Combat.AttackWindupScale;
		var idealPress = sw.ReleaseStartAt + PlayerCombat.ChamberContactLeadSeconds - windup;
		if ( now < Math.Max( idealPress, _reactAt ) )
			return;

		_response = ThreatResponse.None;
		var late = now - idealPress > Math.Max( 0.02f, Combat.ChamberToleranceSeconds * 0.6f );
		if ( late || Combat.ServerHasActiveMeleeAttackAction || Combat.IsAttackLocked || Combat.IsAuthoritativeMeleeBlocking )
		{
			// Too late to meet it: guard instead.
			_response = ThreatResponse.Block;
			_wrongSide = false;
			return;
		}

		// A chamber mirrors the incoming attack: overhead vs overhead, left vs right (MeleeAttackTypes.Mirror).
		var mirror = MeleeAttackTypes.Mirror( sw.AttackType );
		var dir = CursorDirForAttackType( mirror );
		if ( PressAttack( dir, comboStep: 1, heavy: false, note: "chamber" ) )
		{
			Duel( $"chamber swing {MeleeAttackTypes.Label( mirror )} vs {MeleeAttackTypes.Label( sw.AttackType )} (release due {(sw.ReleaseStartAt + PlayerCombat.ChamberContactLeadSeconds - now):0.000}s)" );
			_comboPlanned = 1;
			_feintPlanned = false;
			_sequenceActive = true;
		}
	}

	/// <summary>Its own swing (in its windup, or the armed riposte about to go) releases before the incoming one: a landed hit
	/// stuns the attacker and cuts its swing, so it keeps the initiative instead of guarding — or feinting its own swing to
	/// guard (Mark 2026-11-15: scavs that blocked an overhead gave the turn straight back).</summary>
	bool OwnSwingLandsFirst( double now, PlayerCombat foe, in HostSwingView sw )
	{
		if ( !InReach() )
			return false;

		double ownAt;
		if ( Combat.TryGetHostSwing( out var own ) )
		{
			if ( own.Phase != MeleeSwingPhase.Windup || own.IsHeavyHolding || double.IsNaN( own.ReleaseStartAt ) )
				return false;
			ownAt = own.ReleaseStartAt;
		}
		else if ( _riposteArmed && Combat.HostRiposteWindowOpen )
			ownAt = now + (Combat.IsAttackLocked ? 0.1 : 0.02) + Combat.GetMeleeWeaponTimings().RiposteWindupSeconds;
		else
			return false;

		var incomingAt = double.IsNaN( sw.ReleaseStartAt ) ? sw.StartedAt + foe.GetMeleeWeaponTimings().HeavyWindupSeconds : sw.ReleaseStartAt;
		return ownAt + LandsFirstMarginSeconds <= incomingAt;
	}

	/// <summary>Its own swing pressed at <paramref name="earliestPress"/> (after a human reaction) could still release on the
	/// incoming blade: with equal windups only from its riposte window, never off a fresh read of a click.</summary>
	bool ChamberFitsAfter( in HostSwingView sw, double earliestPress )
	{
		if ( double.IsNaN( sw.ReleaseStartAt ) )
			return false;

		var t = Combat.GetMeleeWeaponTimings();
		var windup = (Combat.HostRiposteWindowOpen ? t.RiposteWindupSeconds : t.WindupSeconds * t.WindupScaleFor( MeleeAttackTypes.Mirror( sw.AttackType ) )) * Combat.AttackWindupScale;
		var latestPress = sw.ReleaseStartAt + PlayerCombat.ChamberContactLeadSeconds - windup + Combat.ChamberToleranceSeconds * 0.6f;
		return earliestPress <= latestPress;
	}

	/// <summary>Hostile fighters near it, the target first (cached for 0.25 s: positions change slowly next to a swing).</summary>
	void RefreshNearFoes( double now )
	{
		if ( now < _nearFoesAt )
			return;

		_nearFoesAt = now + 0.25;
		_nearFoes.Clear();
		if ( _foe is not null )
			_nearFoes.Add( _foe );
		_brain ??= Components.Get<EntityBrain>();
		if ( _brain is null )
			return;

		var range = TerrainWorldUnits.MetersToEngine( ThreatScanMeters );
		foreach ( var pc in Scene.GetAllComponents<PlayerCombat>() )
		{
			if ( pc == Combat || pc == _foe || Vector3.DistanceBetween( pc.WorldPosition, WorldPosition ) > range )
				continue;
			if ( _brain.IsHostileFighter( pc.GameObject ) )
				_nearFoes.Add( pc );
		}
	}

	/// <summary>The swing to defend: of every hostile swing in flight and aimed at it, the one that releases first (the one
	/// it is already reading wins near-ties); with none, the one it was reading (so the guard lingers out), else the target.</summary>
	PlayerCombat PickThreatFoe( double now )
	{
		RefreshNearFoes( now );
		PlayerCombat best = null;
		var bestAt = double.MaxValue;
		foreach ( var pc in _nearFoes )
		{
			if ( !pc.IsValid() || !pc.TryGetHostSwing( out var sw ) || sw.Phase == MeleeSwingPhase.Recovery || !IsThreatening( pc, in sw ) )
				continue;

			var at = double.IsNaN( sw.ReleaseStartAt ) ? sw.StartedAt + 5.0 : sw.ReleaseStartAt;
			if ( pc == _threatFoe )
				at -= 0.12;
			if ( at < bestAt )
			{
				bestAt = at;
				best = pc;
			}
		}

		if ( best is not null )
			return best;
		return _threatFoe is not null && _threatFoe.IsValid() && _threatFoe.TryGetHostSwing( out _ ) ? _threatFoe : _foe;
	}

	bool IsThreatening( PlayerCombat foe, in HostSwingView sw )
	{
		var to = (GameObject.WorldPosition - foe.GameObject.WorldPosition).WithZ( 0f );
		var dist = to.Length;
		if ( dist > foe.GetMeleeAttackRangeUnits( sw.AttackType ) + ThreatReachSlackUnits )
			return false;
		if ( dist < 1f )
			return true;

		var basisYaw = foe.GetMeleeCombatBasisYaw( sw.AttackType );
		var toYaw = Rotation.LookAt( to.Normal, Vector3.Up ).Angles().yaw;
		return MathF.Abs( Angles.NormalizeAngle( toYaw - basisYaw ) ) <= ThreatConeDegrees;
	}

	string ThreatReason( PlayerCombat foe, in HostSwingView sw )
	{
		var to = (GameObject.WorldPosition - foe.GameObject.WorldPosition).WithZ( 0f );
		var basisYaw = foe.GetMeleeCombatBasisYaw( sw.AttackType );
		var off = to.LengthSquared < 1f ? 0f : Angles.NormalizeAngle( Rotation.LookAt( to.Normal, Vector3.Up ).Angles().yaw - basisYaw );
		return $"{to.Length / 40f:0.00} m, reach {foe.GetMeleeAttackRangeUnits( sw.AttackType ) / 40f:0.00} m, {off:0} deg off its swing";
	}

	// ------------------------------------------------------------------ host: offense

	void TickOffense( double now, bool ownActive, in HostSwingView own )
	{
		if ( ownActive )
		{
			TickOwnSwing( now, in own );
			return;
		}

		if ( Combat.HostHasPendingSwing )
			return;

		// Blocked a light: drop the guard and swing back inside the riposte window (the light block reaction locks the
		// first 0.1 s; the class riposte windup is shorter).
		var riposteOpen = Combat.HostRiposteWindowOpen;
		if ( !riposteOpen )
			_riposteWindowSeen = false;
		else if ( !_riposteWindowSeen && _foe is not null )
		{
			// A block hands it the initiative (Mark 2026-11-15: "they dont use their block initiative when they block the
			// overhead"): the defensive wait ends; it ripostes in the window or swings back shortly after.
			_riposteWindowSeen = true;
			_defensiveUntil = 0;
			EndBreather( "blocked a light - takes the initiative" );
			var st = Style;
			if ( Roll( st.RiposteChance ) )
			{
				_riposteArmed = true;
				_wantGuard = false;
				Duel( "blocked a light - riposte armed" );
			}
			else
			{
				_nextOffenseAt = now + RandRange( st.AfterBlockSwingMinSeconds, Math.Max( st.AfterBlockSwingMinSeconds, st.AfterBlockSwingMaxSeconds ) );
				Duel( $"blocked a light - swings back in {(_nextOffenseAt - now):0.00}s" );
			}
		}

		// A feral's breather (EntityCombat.Breather.cs): no openers until it ends; its defense above and in TickDefense runs on.
		if ( IsTakingBreather )
			return;

		// A dodge about to start (the backstep's reaction is running) wins over an opener.
		if ( _wantGuard || _guardPulse || Combat.IsAuthoritativeMeleeBlocking || Combat.IsAttackLocked || IsBackingOff
		     || _response == ThreatResponse.Backstep )
			return;

		// A feral does not hold back for its stamina reserve (the higher levels' reserve made them the least aggressive):
		// the bar itself still refuses a swing it cannot pay for.
		if ( _foe is not null && !ChargesAttacks && IsCatchingBreath() )
		{
			_riposteArmed = false;
			_feintPlanned = false;
			if ( InReach() )
				BeginBackstep( 0.6f, "catching its breath" );
			return;
		}

		var riposte = _riposteArmed;
		if ( _riposteArmed && !Combat.HostRiposteWindowOpen )
			_riposteArmed = false;

		// Defensive after a hit: no openers until it runs out - unless the opponent raises a guard, then it walks in and
		// swings (the bait players use on Rupu: drop the charge into a block, step back, punish the miss).
		if ( !riposte && _foe is not null && IsDefensive( now ) )
		{
			if ( !_foe.IsAuthoritativeMeleeBlocking )
				return;
			_defensiveUntil = 0;
			_nextOffenseAt = now + RandRange( 0.19f, 0.44f );
			Duel( "opponent guards - advancing to swing" );
			return;
		}

		var feintFollowUp = _feintPlanned;
		var opener = riposte || feintFollowUp || (AttackPermitted && now >= _nextOffenseAt);
		var fights = _foe is not null;
		// A feral's plain opener is a charge: pressed (and held) while it still runs in, inside the reach plus one windup's run.
		var charge = fights && !riposte && !feintFollowUp && ChargesAttacks;
		// A wall it breaches: the brain already stands it in reach (its bounds centre can be far off).
		if ( !opener || (fights && !(charge ? InChargeReach() : InReach()))
		     || (!riposte && !feintFollowUp && !IsFacingAttackAim( charge ? FeralChargeStartDegrees : SwingStartDegrees )) )
			return;

		// A scav sometimes holds off an opener it could throw (Mark 2026-12-28, EntityCombat.TypeTuning.cs).
		if ( fights && !riposte && !feintFollowUp && TryHoldOffOpener( now ) )
			return;

		var heavy = fights && !riposte && !feintFollowUp
		            && Roll( _foe.IsAuthoritativeMeleeBlocking ? Math.Min( 1f, Style.HeavyChance * 2f ) : Style.HeavyChance );
		var dir = ChooseSwingDir( avoid: feintFollowUp ? _lastSwingDir : byte.MaxValue );
		var planFeint = fights && !heavy && !riposte && !feintFollowUp && Roll( Style.FeintChance );
		if ( !PressAttack( dir, comboStep: 1, heavy: heavy && !planFeint, note: riposte ? "riposte" : feintFollowUp ? "after feint" : charge ? "charge" : "opener",
			    hold: charge ) )
			return;

		_riposteArmed = false;
		_sequenceActive = true;
		_planSeq = _ownSeq;
		_chainPressedAfterStep = 0;
		_comboPlanned = !fights || heavy ? 1 : 1 + (Roll( SecondHitChanceNow() ) ? 1 + (Roll( ThirdHitChanceNow() ) ? 1 : 0) : 0);
		_heavyPlanned = heavy && !planFeint;
		var t = Combat.GetMeleeWeaponTimings();
		// A staggered swing's heavy windup is longer (PlayerCombat.Stagger.cs): hold for the one the host gave it.
		_heavyReleaseAfter = t.HeavyWindupSeconds * Combat.SwingWindupScale * Combat.SwingDirectionScale + RandRange( 0f, 0.44f );
		_feintPlanned = planFeint;
		_feintAfter = t.WindupSeconds * RandRange( 0.3f, 0.6f );
		if ( planFeint )
			_comboPlanned = 1;
		_chargePlanned = charge;
		_chargeWindupSeconds = 0f;
		Duel( $"{(riposte ? "riposte" : feintFollowUp ? "after-feint" : charge ? "charge" : "opener")} {SwingDirs.Letter( dir )} seq={_ownSeq} heavy={_heavyPlanned} feint={_feintPlanned} combo={_comboPlanned}" );
	}

	/// <summary>Host: its swing in flight — release a heavy when charged, feint when planned, press the chained follow-up in the recovery.</summary>
	void TickOwnSwing( double now, in HostSwingView own )
	{
		var elapsed = now - own.StartedAt;

		if ( own.Sequence == _planSeq && _heavyPlanned && !_chargePlanned && !_releaseSent && own.Phase == MeleeSwingPhase.Windup
		     && elapsed >= _heavyReleaseAfter )
		{
			_releaseSent = true;
			Combat.HostNotePrimaryAttackReleased( own.Sequence );
			Duel( $"heavy released after {elapsed:0.00}s (heavy={own.IsHeavy})" );
		}

		if ( own.Sequence == _planSeq && _feintPlanned && !_guardPulse && own.Phase == MeleeSwingPhase.Windup
		     && elapsed >= _feintAfter )
		{
			// The guard press in the windup feints it (PlayerCombat.HostTryFeint); the guard drops next frame and the
			// follow-up swings from another side once the feint lock (and the guard's minimum hold) is over.
			_lastSwingDir = MeleeAttackTypes.ToCursorDir( own.AttackType );
			_guardPulse = true;
			SendGuard( true );
			Duel( $"feint at {elapsed:0.00}s" );
			return;
		}

		if ( own.Sequence == _planSeq && _chargePlanned && !_feintPlanned && !_releaseSent && own.Phase == MeleeSwingPhase.Windup )
		{
			TickChargeRelease( now, elapsed, in own );
			return;
		}

		if ( own.Phase != MeleeSwingPhase.Recovery || own.ComboStep >= _comboPlanned || _chainPressedAfterStep == own.ComboStep
		     || double.IsNaN( own.RecoveryEndAt ) || own.RecoveryEndAt - now > ChainPressLeadSeconds )
			return;

		_chainPressedAfterStep = own.ComboStep;
		if ( _foe is null || _wantGuard || !InReach() )
			return;

		var chainDir = ChooseSwingDir( avoid: _lastSwingDir );
		if ( PressAttack( chainDir, comboStep: own.ComboStep + 1, heavy: false, note: $"chain {own.ComboStep + 1}" ) )
			Duel( $"chain {own.ComboStep + 1} {SwingDirs.Letter( chainDir )} pressed {(own.RecoveryEndAt - now):0.000}s before the recovery end" );
	}

	/// <summary>Host: click like a player (the host intake picks the windup: class or riposte); a light lets go at once.</summary>
	bool PressAttack( byte swingDir, int comboStep, bool heavy, string note, bool hold = false )
	{
		var t = Combat.GetMeleeWeaponTimings();
		var windupGuess = (heavy ? t.HeavyWindupSeconds : t.WindupSeconds)
		                  * Combat.AttackWindupScale * t.WindupScaleFor( Combat.ResolveAttackTypeFromCursorDir( swingDir ) );
		_lockedAttackRotation = Rotation.FromYaw( GameObject.WorldRotation.Angles().yaw + ReleaseLeadYaw( windupGuess ) );
		GameObject.WorldRotation = _lockedAttackRotation;

		_intentSequence++;
		var basisRot = _lockedAttackRotation;
		var view = basisRot.Forward.Normal;
		var basisAngles = basisRot.Angles();
		var camera = GameObject.WorldPosition + Vector3.Up * EyeHeight;
		var swingFrom = GetSwingFromXz( swingDir, view );
		var attackType = Combat.ResolveAttackTypeFromCursorDir( swingDir );

		var intent = new AttackReleaseIntent
		{
			PressedGlobalSeconds = RealTime.GlobalNow,
			ReleasedGlobalSeconds = RealTime.GlobalNow,
			ClientCameraPressX = camera.x,
			ClientCameraPressY = camera.y,
			ClientCameraPressZ = camera.z,
			ClientCameraReleaseX = camera.x,
			ClientCameraReleaseY = camera.y,
			ClientCameraReleaseZ = camera.z,
			ViewForwardOnPress = view,
			ViewForwardOnRelease = view,
			ClientPlayerWorldPosition = GameObject.WorldPosition,
			ClientPlayerWorldRotation = basisRot,
			IntentSequence = _intentSequence,
			SwingFromX = swingFrom.x,
			SwingFromY = swingFrom.y,
			SwingVerticalHint = swingDir == SwingDirs.Up ? 1f : 0f,
			SwingDir = swingDir,
			AttackType = attackType,
			ComboStep = (byte)Math.Clamp( comboStep, 1, 250 ),
			CombatBasisYawDegrees = basisAngles.yaw,
			CombatBasisPitchDegrees = basisAngles.pitch
		};

		var result = Combat.HostSubmitPlayerSwing( in intent, $"entity {note} {SwingDirs.Letter( swingDir )}" );
		if ( !result.Accepted )
			return false;

		_ownSeq = _intentSequence;
		_lastSwingDir = swingDir;
		// Heavy, or a feral's charge: the button stays down (the windup holds) until the offense lets it go.
		var held = heavy || hold;
		_releaseSent = !held;
		if ( !held )
			Combat.HostNotePrimaryAttackReleased( _intentSequence );
		return true;
	}

	/// <summary>A side for the next swing: not <paramref name="avoid"/> when possible, rarely the side the opponent guards.</summary>
	byte ChooseSwingDir( byte avoid )
	{
		Span<byte> dirs = stackalloc byte[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up };
		Span<float> weight = stackalloc float[3];
		var guarded = _foe is { IsAuthoritativeMeleeBlocking: true } ? _foe.AuthoritativeMeleeBlockDirection : byte.MaxValue;
		var total = 0f;
		for ( var i = 0; i < dirs.Length; i++ )
		{
			var w = dirs[i] == avoid ? 0.35f : 1f;
			if ( guarded != byte.MaxValue
			     && MeleeBlockResolution.ResolveIncomingSide( _foe, GameObject, Combat.ResolveAttackTypeFromCursorDir( dirs[i] ) )
				     == guarded )
				w *= 0.25f;   // the side it guards
			weight[i] = w;
			total += w;
		}

		var pick = (float)_rng.NextDouble() * total;
		for ( var i = 0; i < dirs.Length; i++ )
		{
			pick -= weight[i];
			if ( pick <= 0f )
				return dirs[i];
		}

		return dirs[2];
	}

	/// <summary>The cursor direction that throws <paramref name="attackType"/> (southpaw-aware).</summary>
	byte CursorDirForAttackType( byte attackType )
	{
		foreach ( var dir in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
		{
			if ( Combat.ResolveAttackTypeFromCursorDir( dir ) == attackType )
				return dir;
		}

		return MeleeAttackTypes.ToCursorDir( attackType );
	}

	static byte OtherSide( byte side ) => side switch
	{
		SwingDirs.Left => Sandbox.Game.Random.Int( 0, 1 ) == 0 ? SwingDirs.Right : SwingDirs.Up,
		SwingDirs.Right => Sandbox.Game.Random.Int( 0, 1 ) == 0 ? SwingDirs.Left : SwingDirs.Up,
		_ => Sandbox.Game.Random.Int( 0, 1 ) == 0 ? SwingDirs.Left : SwingDirs.Right
	};

	/// <summary>Stamina under the style's reserve: hold off until it has the reserve + 25 back (0 reserve = never).</summary>
	bool IsCatchingBreath()
	{
		var reserve = Style.StaminaReserve;
		_vitals ??= Components.Get<EntityVitals>();
		if ( reserve <= 0f || _vitals is null || DevToolsSettings.InfiniteStamina )
			return _catchingBreath = false;

		if ( !_catchingBreath && _vitals.CurrentStamina < reserve )
		{
			_catchingBreath = true;
			Duel( $"stamina {_vitals.CurrentStamina:0} under {reserve:0} - catching its breath" );
		}
		else if ( _catchingBreath && _vitals.CurrentStamina >= reserve + 25f )
			_catchingBreath = false;
		return _catchingBreath;
	}

	bool InReach()
	{
		var reach = Combat.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right );
		var flat = (GetTargetAimPoint( _attackTarget ) - GameObject.WorldPosition).WithZ( 0f ).Length;
		return flat <= reach + 12f;
	}

	// ------------------------------------------------------------------ host: the feral charge

	/// <summary>Root-to-aim flat distance a swing connects at (as <see cref="InReach"/>).</summary>
	float StrikeReachUnits() => Combat.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right ) + 12f;

	/// <summary>A feral may start its charge: inside its reach plus the run of one windup (<see cref="ChargeLeadUnits"/>).</summary>
	bool InChargeReach()
	{
		_brain ??= Components.Get<EntityBrain>();
		var lead = ChargeLeadUnits( _brain?.ChaseMoveSpeed ?? 220f );
		var flat = (GetTargetAimPoint( _attackTarget ) - GameObject.WorldPosition).WithZ( 0f ).Length;
		return flat <= StrikeReachUnits() + lead;
	}

	/// <summary>Flat distance between it and the target's aim point <paramref name="seconds"/> from now, both led by how they move.</summary>
	float PredictedFlatGap( float seconds )
	{
		var aim = GetTargetAimPoint( _attackTarget ) + _targetVelocity * seconds;
		var self = GameObject.WorldPosition + _selfVelocity * seconds;
		return (aim - self).WithZ( 0f ).Length;
	}

	bool IsChargeSwing( in HostSwingView own ) => _chargePlanned && own.Sequence == _planSeq;

	/// <summary>Its feral charge is still winding up (held, or let go and about to strike).</summary>
	bool IsChargeWindingUp() =>
		_chargePlanned && Combat is not null && Combat.TryGetHostSwing( out var own ) && IsChargeSwing( in own )
		&& own.Phase == MeleeSwingPhase.Windup;

	/// <summary>Seconds from now to the blade's contact if the charge were let go now: the rest of the light windup (a
	/// charge past it strikes at once), then the release's lead to contact.</summary>
	float ChargeContactLead( double now, in HostSwingView own )
	{
		var windup = _chargeWindupSeconds > 0f ? _chargeWindupSeconds : own.WindupSeconds;
		var toStrike = Math.Max( 0.0, own.StartedAt + windup - now );
		return (float)toStrike + FeralContactLeadSeconds;
	}

	/// <summary>
	/// Host, a feral's charge winding up (Mark 2026-12-16: "charge attacks as they move forward and release them when
	/// theyre in range"): let go as soon as the target, led by both bodies' motion to the blade's contact, is in reach and
	/// in sight (a held heavy not before its planned charge). Out of reach at the end of the windup it holds on while the
	/// brain runs it in, at most <see cref="FeralChargeHoldMaxSeconds"/>, then lets go anyway - a whiff keeps the pressure
	/// on. A target in reach but behind cover then is not struck through it: the charge is dropped.
	/// </summary>
	void TickChargeRelease( double now, double elapsed, in HostSwingView own )
	{
		if ( _chargeWindupSeconds <= 0f )
			_chargeWindupSeconds = Math.Max( 0.05f, own.WindupSeconds );

		// Planted in its tell (EntityCombat.FeralTell.cs): it lets go when the tell is over.
		if ( TickFeralTell( now, elapsed, in own ) )
			return;

		var minHold = _heavyPlanned ? _heavyReleaseAfter : 0.0;
		if ( elapsed < minHold || _attackTarget is not { IsValid: true } )
			return;

		_brain ??= Components.Get<EntityBrain>();
		var inSight = _brain is null || _brain.HasStrikeLos( _attackTarget );
		if ( inSight && PredictedFlatGap( ChargeContactLead( now, in own ) ) <= StrikeReachUnits() )
		{
			LetGoAfterTell( now, elapsed, in own, "in reach" );
			return;
		}

		var maxHold = Math.Max( minHold, _chargeWindupSeconds ) + FeralChargeHoldMaxSeconds;
		if ( elapsed < maxHold )
			return;

		if ( !inSight && InReach() )
		{
			CancelHeldCharge( "target behind cover" );
			return;
		}

		LetGoAfterTell( now, elapsed, in own, "held out - lets go anyway" );
	}

	void LetGoOfCharge( ushort seq, double elapsed, string why )
	{
		_releaseSent = true;
		Combat.HostNotePrimaryAttackReleased( seq );
		Duel( $"charge let go after {elapsed:0.00}s ({why}, gap {PredictedFlatGap( FeralContactLeadSeconds ) / 40f:0.00} m)" );
	}

	/// <summary>Host: a feral charge still held (never let go) is dropped - feinted, as a player lets go into the guard - so
	/// it never hangs cocked once the fight is over. A charge already let go strikes as usual.</summary>
	void CancelHeldCharge( string why )
	{
		if ( !_chargePlanned )
			return;

		var held = !_releaseSent && Combat is not null && !IsProxy && Combat.TryGetHostSwing( out var own )
		           && IsChargeSwing( in own ) && own.Phase == MeleeSwingPhase.Windup;
		_chargePlanned = false;
		if ( !held )
			return;

		_releaseSent = true;
		if ( Combat.HostTryFeint( _planSeq ) )
			Duel( $"charge dropped ({why})" );
		else
			Combat.HostNotePrimaryAttackReleased( _planSeq );
	}

	/// <summary>
	/// Host, a feral's charge winding up: the body keeps turning toward where the target will be at the blade's contact
	/// (led by both bodies' motion) and the pinned swing basis turns with it; the release locks the last facing.
	/// </summary>
	void TrackChargeAim()
	{
		if ( Combat is null || !Combat.TryGetHostSwing( out var own ) || _attackTarget is not { IsValid: true } )
			return;

		var lead = ChargeContactLead( Time.NowDouble, in own );
		var aim = GetTargetAimPoint( _attackTarget ) + _targetVelocity * lead;
		var to = (aim - (GameObject.WorldPosition + _selfVelocity * lead)).WithZ( 0f );
		if ( to.LengthSquared < 1f )
			return;

		const float hitchCapSeconds = 0.05f;
		var currentYaw = _lockedAttackRotation.Angles().yaw;
		var wanted = Rotation.LookAt( to.Normal, Vector3.Up ).Angles().yaw;
		var budget = FeralChargeTurnDegreesPerSecond * Math.Min( Math.Max( Time.Delta, 1e-4f ), hitchCapSeconds );
		var yaw = currentYaw + Math.Clamp( Angles.NormalizeAngle( wanted - currentYaw ), -budget, budget );
		_lockedAttackRotation = Rotation.FromYaw( yaw );
		GameObject.WorldRotation = _lockedAttackRotation;
		Combat.HostRepinEntitySwingYaw( yaw );
	}

	/// <summary>Smoothed flat velocity of its own body (the charge leads its own run as well as the target's).</summary>
	void SampleSelfVelocity()
	{
		var now = Time.NowDouble;
		var pos = GameObject.WorldPosition;
		if ( _selfSampleAt <= 0d || now - _selfSampleAt > 0.5 )
		{
			_selfSamplePos = pos;
			_selfSampleAt = now;
			_selfVelocity = Vector3.Zero;
			return;
		}

		var dt = (float)(now - _selfSampleAt);
		if ( dt < 0.05f )
			return;

		var v = ((pos - _selfSamplePos) / dt).WithZ( 0f );
		_selfVelocity = Vector3.Lerp( _selfVelocity, v, 0.5f );
		_selfSamplePos = pos;
		_selfSampleAt = now;
	}

	// ------------------------------------------------------------------ host: guard output

	/// <summary>Host: report the held guard to its PlayerCombat when it changes (side, or the facing it covers turned).</summary>
	void TickGuardOutput( double now )
	{
		if ( _guardPulse )
		{
			// The feint press: let go the frame after (the minimum hold keeps the guard up briefly — the feint reads).
			if ( _guardSent && !(Combat.TryGetHostSwing( out var s ) && s.Sequence == _planSeq) )
			{
				_guardPulse = false;
				SendGuard( false );
			}
			return;
		}

		if ( _wantGuard && now >= _guardDropAt )
		{
			_wantGuard = false;
			_guardDropAt = double.MaxValue;
		}

		// A hit or an empty bar broke the guard: like a player it lets go, then presses again after a human beat. (A blocked
		// blow only lowers it for the block reaction; the held guard comes back by itself, PlayerCombat.HostLowerGuardAfterBlock.)
		if ( _guardSent && Combat.HostGuardAwaitingRelease )
		{
			SendGuard( false );
			_guardRepressAt = now + RandRange( 0.15f, 0.31f );
			return;
		}

		if ( _wantGuard && !_guardSent && now < _guardRepressAt )
			return;

		var yaw = GameObject.WorldRotation.Angles().yaw;
		if ( _wantGuard != _guardSent
		     || (_wantGuard && (_wantGuardDir != _guardSentDir || MathF.Abs( Angles.NormalizeAngle( yaw - _guardSentYaw ) ) > 4f)) )
			SendGuard( _wantGuard );
	}

	void SendGuard( bool up )
	{
		var dir = up ? _wantGuardDir : _guardSentDir == byte.MaxValue ? SwingDirs.Up : _guardSentDir;
		var yaw = GameObject.WorldRotation.Angles().yaw;
		Combat.HostSubmitGuard( up, dir, yaw );
		_guardSent = up;
		_guardSentDir = dir;
		_guardSentYaw = yaw;
	}

	// ------------------------------------------------------------------ host: facing

	void UpdateAttackRotation()
	{
		if ( _attackTarget is null || !_attackTarget.IsValid() )
			return;

		// Aim at body center so the player sits in the middle of forward LOS (not feet).
		var aimPoint = GetTargetAimPoint( _attackTarget );
		var toTarget = (aimPoint - GameObject.WorldPosition).WithZ( 0f );
		if ( toTarget.LengthSquared > 1f )
			_attackRotation = Rotation.LookAt( toTarget.Normal, Vector3.Up );
	}

	/// <summary>Turn the body toward a point at the locomotion's turn rate (guarding an attacker that is not its target).</summary>
	void TurnToward( Vector3 point )
	{
		var to = (point - WorldPosition).WithZ( 0f );
		if ( to.LengthSquared < 1f )
			return;

		var loco = Components.Get<EntityLocomotion>();
		var rate = loco is not null ? Math.Max( 90f, loco.TurnDegreesPerSecond ) : 200f;
		var current = GameObject.WorldRotation.Angles().yaw;
		var wanted = Rotation.LookAt( to.Normal, Vector3.Up ).Angles().yaw;
		var delta = Math.Clamp( Angles.NormalizeAngle( wanted - current ), -rate * Time.Delta, rate * Time.Delta );
		GameObject.WorldRotation = Rotation.FromYaw( current + delta );
	}

	void TurnTowardTarget( bool inRecovery )
	{
		if ( inRecovery )
		{
			SmoothFaceTowardAttackRotation( RecoveryTurnDegreesPerSecond );
			return;
		}

		var loco = Components.Get<EntityLocomotion>();
		SmoothFaceTowardAttackRotation( loco is not null ? Math.Max( 90f, loco.TurnDegreesPerSecond ) : 200f );
	}

	/// <summary>Smoothed flat velocity of the attack target (for the release lead).</summary>
	void SampleTargetVelocity()
	{
		if ( _attackTarget is not { IsValid: true } )
		{
			_targetSampleAt = 0d;
			_targetVelocity = Vector3.Zero;
			return;
		}

		var now = Time.NowDouble;
		var pos = _attackTarget.WorldPosition;
		if ( _targetSampleAt <= 0d || now - _targetSampleAt > 0.5 )
		{
			_targetSamplePos = pos;
			_targetSampleAt = now;
			_targetVelocity = Vector3.Zero;
			return;
		}

		var dt = (float)(now - _targetSampleAt);
		if ( dt < 0.05f )
			return;

		var v = ((pos - _targetSamplePos) / dt).WithZ( 0f );
		_targetVelocity = Vector3.Lerp( _targetVelocity, v, 0.5f );
		_targetSamplePos = pos;
		_targetSampleAt = now;
	}

	/// <summary>Yaw offset from the current facing toward where the target will be when the blade arrives (<paramref name="windup"/> later).</summary>
	float ReleaseLeadYaw( float windup )
	{
		if ( _attackTarget is not { IsValid: true } )
			return 0f;

		var predicted = GetTargetAimPoint( _attackTarget ) + _targetVelocity * windup;
		var to = (predicted - GameObject.WorldPosition).WithZ( 0f );
		if ( to.LengthSquared < 1f )
			return 0f;

		var delta = Angles.NormalizeAngle( Rotation.LookAt( to.Normal, Vector3.Up ).Angles().yaw - GameObject.WorldRotation.Angles().yaw );
		return Math.Clamp( delta, -ReleaseLeadMaxDegrees, ReleaseLeadMaxDegrees );
	}

	static Vector3 GetTargetAimPoint( GameObject target )
	{
		var bounds = target.GetBounds();
		if ( bounds.Size.LengthSquared > 1f )
			return bounds.Center;

		return target.WorldPosition + Vector3.Up * 40f;
	}

	void SmoothFaceTowardAttackRotation( float degPerSec )
	{
		const float hitchCapSeconds = 0.05f;
		var currentYaw = GameObject.WorldRotation.Angles().yaw;
		var targetYaw = _attackRotation.Angles().yaw;
		var delta = Angles.NormalizeAngle( targetYaw - currentYaw );
		var frameBudget = degPerSec * Math.Min( Math.Max( Time.Delta, 1e-4f ), hitchCapSeconds );
		var step = Math.Clamp( delta, -frameBudget, frameBudget );
		if ( MathF.Abs( step ) < 0.01f )
		{
			GameObject.WorldRotation = _attackRotation;
			return;
		}

		GameObject.WorldRotation = Rotation.FromYaw( currentYaw + step );
	}

	bool IsFacingAttackAim( float degrees )
	{
		var delta = Angles.NormalizeAngle(
			_attackRotation.Angles().yaw - GameObject.WorldRotation.Angles().yaw );
		return MathF.Abs( delta ) <= degrees;
	}

	/// <summary>A <c>[Duel]</c> console line when <see cref="LogDuel"/> is on (the brain logs a feral's break-off through it too).</summary>
	internal void Duel( string what )
	{
		if ( LogDuel )
			Log.Info( $"[Duel] {GameObject.Name} t={Time.Now:0.000} {what}" );
	}

	bool Roll( float chance ) => chance > 0f && _rng.NextDouble() < chance;

	float RandRange( float a, float b ) => b <= a ? a : a + (float)_rng.NextDouble() * (b - a);

	// ------------------------------------------------------------------ every peer: body + sword

	/// <summary>Every peer, every frame: sword hold, cocked pose through the windup, the strike at the release, the guard pose, rest after.</summary>
	void TickAttackPresentation()
	{
		TickEngineBodyPresentation();
		if ( _body is not null && _body.IsValid() )
			TickOwnBody( Time.NowDouble );
	}

	void TickEngineBodyPresentation()
	{
		if ( !_bodySearched )
		{
			_bodySearched = true;
			_body = Components.Get<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants );
		}

		if ( _body is null || !_body.IsValid() )
			return;

		if ( !_holdApplied )
		{
			_holdApplied = true;
			_animHelper ??= Components.Get<CitizenAnimationHelper>();
			if ( _animHelper is not null && _animHelper.IsValid() )
			{
				_animHelper.HoldType = CitizenAnimationHelper.HoldTypes.Swing;
				_animHelper.Handedness = CitizenAnimationHelper.Hand.Right;
				_animHelper.IsWeaponLowered = false;
			}
			_body.Set( "holdtype", GraphHoldtypeMeleeWeapons );
			_body.Set( "holdtype_handedness", GraphHandRight );
			_body.Set( "b_weapon_lower", false );
		}

		var now = Time.NowDouble;
		// The first serial a peer sees (a join, a restore) is history, not a swing to play.
		if ( !_strikeSeenInit )
		{
			_strikeSeenInit = true;
			_strikeSeen = StrikeSerial;
		}

		// The cut is a reliable RPC and the serial a synced value: a serial that arrives just after its own cut is not played.
		if ( StrikeSerial != _strikeSeen && now - _strikeCutAt < StrikeCutLateSerialSeconds )
			_strikeSeen = StrikeSerial;

		if ( StrikeSerial != _strikeSeen )
		{
			_strikeSeen = StrikeSerial;
			_strikeEndsAt = now + StrikeClipSeconds;
			OnStrikeShown( now );
			_body.Set( "sword_attack", StrikeFor( SwingAttackType ) );
			_body.Set( "b_attack", true );
		}

		// The host's guard (synced to every peer by PlayerCombat's block broadcast) covers the stance under it.
		var guard = Combat is not null && Combat.IsAuthoritativeMeleeBlocking;
		SetGuard( guard, guard ? Combat.AuthoritativeMeleeBlockDirection : SwingDirs.Up );
		// A blocked swing's rebound owns the sword parameters until it is back at the waist (EntityCombat.SwingDeflect.cs).
		if ( TickDeflectGraph( now, guard ) )
			return;
		SetPose( ResolvePose( now, guard ) );
	}

	int ResolvePose( double now, bool guard )
	{
		// The pawn's presentation, step for step (PlayerAnimation.MeleeSwing.cs): a new wind-up cuts a strike still
		// settling (b_sword_interrupt) and draws the wind-up clip over the swing's windup - from the waist, or from the
		// wind frame out of a strike, the guard or the on-guard stance - holding the cocked frame once it is drawn (a held heavy).
		var cocked = !guard && SwordCocked;
		if ( cocked && !_cockShown )
		{
			_cockShown = true;
			_cockShownAt = now;
			_windFrom = now < _strikeEndsAt || _appliedGuard == 1 || now < _combatStanceUntil ? PlayerAnimation.WindFrameShare : 0f;
			_strikeEndsAt = Math.Min( _strikeEndsAt, now );
		}
		else if ( !cocked )
			_cockShown = false;

		var striking = now < _strikeEndsAt;
		if ( cocked || striking || guard )
			_combatStanceUntil = now + CombatStanceSeconds;
		IsWindupShown = cocked;
		SetInterrupt( cocked || now < _strikeCutUntil );
		if ( cocked )
		{
			var light = Math.Max( 0.05f, SwingWindupSeconds );
			var heavy = Combat is not null ? Math.Max( light, Combat.GetMeleeWeaponTimings().HeavyWindupSeconds * Combat.DirectionWindupScale( SwingAttackType ) ) : light;
			SetWind( PlayerAnimation.WindDrawShare( SwingAttackType, _windFrom, (float)(now - _cockShownAt), light, heavy ) );
		}

		// Under a strike the hidden pose stays on the strike's cocked pose until the settle, so a guard raised out of it
		// does not drag the hand through the waist (PlayerAnimation.ResolveSwordPose).
		var underStrike = striking && now < _strikeEndsAt - StrikeClipSeconds * 0.3f;
		if ( !cocked && !underStrike )
			return CarryPose( now );

		var type = SwingAttackType;
		if ( cocked )
			WindupAttackType = type;
		return type switch
		{
			MeleeAttackTypes.Left => PoseCockedL,
			MeleeAttackTypes.Forward => PoseCockedOver,
			_ => PoseCockedR
		};
	}

	static int StrikeFor( byte type ) => type switch
	{
		MeleeAttackTypes.Left => StrikeL,
		MeleeAttackTypes.Forward => StrikeOver,
		_ => StrikeR
	};

	void SetWind( float wind )
	{
		if ( MathF.Abs( _appliedWind - wind ) < 0.002f )
			return;
		_appliedWind = wind;
		_body.Set( "sword_wind", wind );
	}

	/// <summary>A strike serial seen this soon after a cut belongs to the cut swing (a blocked swing locks the scav out longer than this).</summary>
	const double StrikeCutLateSerialSeconds = 0.3;

	/// <summary>
	/// Every peer (PlayerCombat's strike-cut broadcast): this scav's swing was blocked or chambered and ended on contact. The
	/// strike clip leaves through the graph's interrupt exit and the club goes back to its carry (Mark 2026-12-14).
	/// </summary>
	public void CutStrikeOnContactLocal()
	{
		var now = Time.NowDouble;
		BeginOwnBodyBounce( now );   // the drawn blade bounces back off the guard (CombatBounce)
		_strikeCutAt = now;
		_strikeCutUntil = now + 0.2;
		_strikeEndsAt = Math.Min( _strikeEndsAt, now );
	}

	void SetInterrupt( bool interrupt )
	{
		if ( _appliedInterrupt == interrupt )
			return;
		_appliedInterrupt = interrupt;
		_body.Set( "b_sword_interrupt", interrupt );
	}

	void SetPose( int pose )
	{
		if ( _appliedPose == pose )
			return;
		_appliedPose = pose;
		_body.Set( "sword_pose", pose );
	}

	/// <summary>Guard pose: <c>b_sword_guard</c> over the stance, <c>sword_guard_dir</c> = the guard's <see cref="SwingDirs"/> (Left 0 / Right 1 / Up 2).</summary>
	void SetGuard( bool guard, byte direction )
	{
		var g = guard ? 1 : 0;
		if ( _appliedGuard != g )
		{
			_appliedGuard = g;
			_body.Set( "b_sword_guard", guard );
		}

		var dir = direction is SwingDirs.Left or SwingDirs.Right ? direction : SwingDirs.Up;
		if ( guard && _appliedGuardDir != dir )
		{
			_appliedGuardDir = dir;
			_body.Set( "sword_guard_dir", (int)dir );
		}
	}

	/// <summary>After animation: the sword rides the right hand's grip bone, blade along <c>hold_R</c> up, edge along its +X (pawn rule).</summary>
	protected override void OnPreRender()
	{
		if ( _body is null || !_body.IsValid() || !_body.Enabled )
			return;

		TickDeflectPose();   // before the sword is placed on hold_R: a blocked swing holds the hand at the guard

		if ( !_body.TryGetBoneTransform( "hold_R", out var hold ) || hold.Position.LengthSquared <= 1e-6f )
			return;

		EnsureSword();
		if ( _sword is null || !_sword.IsValid() )
			return;

		// Pawn rule (PlayerAnimation one-handed grip): head toward hold_R up, edge along its +X, the handle in the fist.
		var frame = Rotation.LookAt( hold.Rotation.Up, hold.Rotation * Vector3.Forward );
		var modelRot = frame * Rotation.LookAt( _swordFit.HeadDir, _swordFit.EdgeDir ).Inverse;
		_sword.WorldRotation = modelRot;
		// The fist closes on the handle, not the pommel: the same 12 % up from the butt as the pawn (basicplayer MeleeDemoStickGripAlongLength).
		_sword.WorldPosition = hold.Position - modelRot * (_swordFit.ButtPoint + _swordFit.HeadDir * (_swordFit.Length * SwordGripAlongLength));
		if ( TryPlaceSwordOnOwnBody() )
			modelRot = _sword.WorldRotation;
		TickDeflectRecord();   // the strike's sword as placed, for where a blocked swing meets the guard (EntityCombat.SwingDeflect.cs)
		TickTorch();   // scavs: the club's head burns as a torch (EntityCombat.Torch.cs)

		// The heavy-ready glint rides this blade (a pawn's comes from PlayerAnimation).
		if ( Combat is not null && Combat.WantsHeavyFlashBlade )
		{
			var heel = _sword.WorldPosition + modelRot * _swordFit.ButtPoint;
			var tip = heel + modelRot * _swordFit.HeadDir * _swordFit.Length;
			Combat.FeedHeavyFlashBlade( heel, tip );
		}
	}

	void EnsureSword()
	{
		if ( _swordTried )
			return;
		_swordTried = true;

		var path = EquipmentCatalog.TryGet( WeaponProfileId, out var profile ) ? profile?.HeldModel?.Trim() : null;
		var model = string.IsNullOrEmpty( path ) ? null : Model.Load( path );
		if ( model is null || model.IsError )
		{
			Log.Warning( $"[EntityCombat] {GameObject.Name}: weapon profile '{WeaponProfileId}' has no loadable held model ('{path}')." );
			return;
		}

		_swordFit = HeldModelFit.FromModel( model );
		_sword = new GameObject( false, "EntitySword" );
		_sword.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_sword.Parent = _body.GameObject;
		_sword.Components.Create<ModelRenderer>().Model = model;
		// The model is in world units (vmdl import scale): the scav root's 0.85 must not shrink the player's sword.
		_sword.WorldScale = Vector3.One;
		_sword.Enabled = true;
	}

	protected override void OnDestroy()
	{
		if ( _sword is not null && _sword.IsValid() )
			_sword.Destroy();
	}

	Vector2 GetSwingFromXz( byte swingDir, Vector3 viewForward )
	{
		var f = new Vector2( viewForward.x, viewForward.z );
		if ( f.LengthSquared < 1e-8f )
			f = new Vector2( _attackRotation.Forward.x, _attackRotation.Forward.z );
		f = f.LengthSquared < 1e-8f ? new Vector2( 0f, 1f ) : f.Normal;
		var right = new Vector2( f.y, -f.x );

		if ( swingDir == SwingDirs.Left )
			return -right;
		if ( swingDir == SwingDirs.Right )
			return right;
		return f;   // overhead: straight ahead
	}
}
