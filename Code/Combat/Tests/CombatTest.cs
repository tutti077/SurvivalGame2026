using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>combat_test</c>: automated regression suite for melee combat. Run it in play mode in any scene
/// (testscene1 is the reference; a scene without a <see cref="CombatAuthority"/> or <see cref="VitalsAuthority"/> gets a
/// temporary one on the test object for the run, so the suite never needs the user's scene). Rule checks run first, then two
/// real <c>basicplayer</c> pawns (input, camera and HUD off) fight scripted rounds far above the
/// scene through <see cref="CombatAuthority.ValidateAndApplyPrimaryMelee"/> — the same host path a
/// player's swing takes. Expected numbers are read from the live tuning (weapon class, exchange rules, block
/// outcomes), so retuning never fails it; broken behaviour does. Covers the directional exchange (Mark 2026-11-14):
/// windup / release / recovery, chaining (no cap, no speed-up, no slowdown), input buffer, feint, directional block and its
/// riposte (windup, recovery, flag, window edges), heavy charge, blocked-heavy stun, hit interrupts, stun protection, chamber (timed, held, the tapped chamber window and its delayed blow), turn rate,
/// exhaustion, the Wrist Blade jab (any guard blocks it from the front) and the punch.
/// Console: one <c>[CombatTest] PASS|FAIL</c> line per case, then <c>[CombatTest] RESULT …</c>.
/// </summary>
public sealed class CombatTest : Component
{
	const string Tag = "[CombatTest]";
	internal const string PawnPrefab = "prefabs/player/basicplayer.prefab";

	/// <summary>Weapon both pawns hold: a real hotbar item, so class timings, the melee-item gate and durability all run.</summary>
	const string WeaponId = "club_wood";

	/// <summary>Arena origin: far above any scene content so nothing else is in the sweep.</summary>
	internal static readonly Vector3 ArenaOrigin = new( 0f, 0f, 30000f );

	readonly List<string> _failures = new();
	int _passed;
	int _skipped;

	/// <summary>
	/// Cases whose name contains one of these are logged SKIP and left out of the count (Mark 2026-11-30: "skip parry
	/// cases for now" - the parry press lands on the 0.18 s window edge). Empty this to run them again.
	/// </summary>
	static readonly string[] SkippedCaseKeywords = { "parry" };
	GameObject _attackerGo;
	GameObject _defenderGo;
	PlayerCombat _attacker;
	PlayerCombat _defender;
	PlayerVitals _attackerVitals;
	PlayerVitals _defenderVitals;
	ushort _intentSequence;

	static CombatTest _running;

	[ConCmd( "combat_test" )]
	public static void ConCmdCombatTest()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() || !Sandbox.Game.IsPlaying )
		{
			Log.Warning( $"{Tag} enter play mode first (testscene1 is the reference scene)." );
			return;
		}

		if ( _running.IsValid() )
		{
			Log.Warning( $"{Tag} already running." );
			return;
		}

		var go = scene.CreateObject();
		go.Name = "CombatTest";
		go.NetworkMode = NetworkMode.Never;
		_running = go.Components.Create<CombatTest>();
	}

	protected override void OnStart() => _ = RunAsync();

	protected override void OnDestroy()
	{
		_attackerGo?.Destroy();
		_defenderGo?.Destroy();
	}

	async System.Threading.Tasks.Task RunAsync()
	{
		Log.Info( $"{Tag} starting" );
		try
		{
			RunRuleChecks();

			if ( CombatAuthority.Instance is null || !CombatAuthority.Instance.IsValid() )
			{
				Log.Info( $"{Tag} scene has no CombatAuthority — using a temporary one for this run" );
				GameObject.Components.Create<CombatAuthority>();
			}

			// Stamina drains, regen and exhaustion go through the host's VitalsAuthority (testscene1 and main have one;
			// TerrainWorldManager makes one at runtime). Without it every drain the suite makes returns "no authority" and the
			// stamina cases fail (lightingtest, 0.8.3849 PC run, Dec 18). Made before the pawns so they register on start.
			if ( VitalsAuthority.Instance is null || !VitalsAuthority.Instance.IsValid() )
			{
				Log.Info( $"{Tag} scene has no VitalsAuthority — using a temporary one for this run" );
				GameObject.Components.Create<VitalsAuthority>();
			}

			if ( !SpawnPawns() )
				Fail( "spawn", $"could not clone {PawnPrefab} with PlayerCombat + PlayerVitals" );
			else
			{
				// Hotbar / equipment wire up in OnStart, which can land a few frames after the clone.
				var armed = false;
				var until = Time.NowDouble + 2.0;
				while ( !armed && Time.NowDouble < until )
				{
					await Task.Frame();
					armed = EquipWeapon( _attackerGo ) & EquipWeapon( _defenderGo );
				}

				Check( "pawns hold a melee weapon", armed, $"could not equip {WeaponId} from the hotbar" );
				if ( armed )
					await RunLiveRounds();
			}
		}
		catch ( Exception e )
		{
			Fail( "exception", e.ToString() );
		}

		var total = _passed + _failures.Count;
		var verdict = _failures.Count == 0 ? "ALL PASS" : $"{_failures.Count} FAILED: {string.Join( ", ", _failures )}";
		var skipped = _skipped > 0 ? $" ({_skipped} skipped: {string.Join( ", ", SkippedCaseKeywords )})" : "";
		Log.Info( $"{Tag} RESULT {_passed}/{total} passed — {verdict}{skipped}" );
		GameObject.Destroy();
	}

	// ── Rule checks (no pawns) ─────────────────────────────────────────────────────────────

	void RunRuleChecks()
	{
		Check( "attack type from cursor",
			MeleeAttackTypes.FromCursorDir( SwingDirs.Left ) == MeleeAttackTypes.Left
			&& MeleeAttackTypes.FromCursorDir( SwingDirs.Right ) == MeleeAttackTypes.Right
			&& MeleeAttackTypes.FromCursorDir( SwingDirs.Up ) == MeleeAttackTypes.Forward,
			"L/R/U cursor must map to Left/Right/Forward attacks" );

		Check( "southpaw swaps only L/R",
			MeleeAttackTypes.FromCursorDir( SwingDirs.Left, southpawSwing: true ) == MeleeAttackTypes.Right
			&& MeleeAttackTypes.FromCursorDir( SwingDirs.Right, southpawSwing: true ) == MeleeAttackTypes.Left
			&& MeleeAttackTypes.FromCursorDir( SwingDirs.Up, southpawSwing: true ) == MeleeAttackTypes.Forward,
			"southpaw must swap Left/Right and leave overhead alone" );

		Check( "only the release deals damage",
			MeleeAttackStates.DealsDamage( MeleeAttackStates.Active )
			&& !MeleeAttackStates.DealsDamage( MeleeAttackStates.Windup )
			&& !MeleeAttackStates.DealsDamage( MeleeAttackStates.Recovery ),
			"windup / recovery must not deal damage" );

		var t = MeleeWeaponClassCatalog.Resolve( MeleeWeaponClassCatalog.DefaultClassId );
		Check( "default class timings sane",
			t.WindupSeconds > 0f && t.ActiveSeconds > 0f && t.RecoverySeconds > 0f
			&& t.HeavyWindupSeconds >= t.WindupSeconds
			&& t.HeavyDamageMultiplier > 1f && t.HitStunSeconds > 0f && t.HeavyHitStunSeconds >= t.HitStunSeconds
			&& t.ReachForwardMeters > 0f && t.StaminaHeavyCost >= t.StaminaCost,
			$"{t.ClassId}: windup {t.WindupSeconds} release {t.ActiveSeconds} recovery {t.RecoverySeconds} "
			+ $"heavy {t.HeavyWindupSeconds} x{t.HeavyDamageMultiplier}" );

		Check( "a blocked heavy keeps the attacker's initiative",
			t.RecoveryBlockedHeavySeconds < t.HeavyBlockStunSeconds,
			$"blocked heavy recovery {t.RecoveryBlockedHeavySeconds} s must be shorter than the blocker's stun {t.HeavyBlockStunSeconds} s" );

		var block = MeleeBlockOutcomeCatalog.Resolve();
		var chamber = MeleeBlockOutcomeCatalog.Chamber();
		Check( "a correct block prevents damage; a chamber costs nothing",
			block.HealthDamage <= 0f && block.StaminaCost > 0f && chamber.WasChambered && chamber.StaminaCost <= 0f && chamber.HealthDamage <= 0f,
			$"block row {block.HealthDamage} HP / {block.StaminaCost} st; chamber {chamber.HealthDamage} HP / {chamber.StaminaCost} st" );

		// Incoming angle: defender at origin facing +X (yaw 0); +Y is the defender's left in s&box.
		var front = MeleeBlockResolution.ComputeIncomingHitAngleDegrees( Vector3.Zero, 0f, new Vector3( 100f, 0f, 0f ) );
		var back = MeleeBlockResolution.ComputeIncomingHitAngleDegrees( Vector3.Zero, 0f, new Vector3( -100f, 0f, 0f ) );
		var side = MeleeBlockResolution.ComputeIncomingHitAngleDegrees( Vector3.Zero, 90f, new Vector3( 0f, 100f, 0f ) );
		Check( "incoming angle front / back / turned",
			MathF.Abs( front ) < 1f && MathF.Abs( back ) > 179f && MathF.Abs( side ) < 1f,
			$"front {front:0.#}° (want 0), back {back:0.#}° (want ±180), straight ahead of a defender facing +Y {side:0.#}° (want 0)" );
	}

	// ── Live rounds ─────────────────────────────────────────────────────────────────────────

	bool SpawnPawns()
	{
		_attackerGo = SpawnPawn( "CombatTest_Attacker" );
		_defenderGo = SpawnPawn( "CombatTest_Defender" );
		_attacker = _attackerGo?.Components.Get<PlayerCombat>();
		_defender = _defenderGo?.Components.Get<PlayerCombat>();
		_attackerVitals = _attackerGo?.Components.Get<PlayerVitals>();
		_defenderVitals = _defenderGo?.Components.Get<PlayerVitals>();
		return _attacker is not null && _defender is not null && _attackerVitals is not null && _defenderVitals is not null;
	}

	GameObject SpawnPawn( string name )
	{
		var template = BuildPrefabUtility.GetTemplate( PawnPrefab );
		if ( template is null )
			return null;

		var go = template.Clone( new Transform( ArenaOrigin ), name: name );
		go.NetworkMode = NetworkMode.Never;
		MakeScripted( go );
		return go;
	}

	/// <summary>Strip a cloned pawn down to what the host simulates for a remote client. Component toggles
	/// made while the clone was still disabled did not stick, so this runs on the live object.</summary>
	internal static void MakeScripted( GameObject go )
	{
		// A pawn without an enabled PlayerController never reads input (PlayerCombat.IsLocalCombatDriver),
		// so the test drives it like the host drives a remote client's pawn. Everything that only
		// serves the local player (camera, HUD, menus, hotbar keys, interaction) is switched off.
		if ( go.Components.Get<PlayerController>() is { } controller )
		{
			controller.UseInputControls = false;
			controller.UseCameraControls = false;
			controller.UseLookControls = false;
			controller.Enabled = false;
		}

		if ( go.Components.Get<Rigidbody>() is { } body )
			body.MotionEnabled = false;

		// Infinite stamina is a host-wide dev setting (on by default); the suite measures real costs.
		if ( go.Components.Get<PlayerVitals>() is { } vitals )
			vitals.DrainStaminaForTests = true;

		// Player fighting is free in play (Mark 2026-12-17); the suite keeps measuring the stamina rules a scav still
		// fights by, so its two pawns pay. The free case is checked once on its own (step 1b).
		if ( go.Components.Get<PlayerCombat>() is { } fighter )
			fighter.PlayerCombatUsesStamina = true;

		// A scripted pawn must not load or overwrite the player's saved hotbar bindings.
		if ( go.Components.Get<PlayerHotbar>() is { } hotbar )
			hotbar.UsesSavedBindings = false;

		DisableAll<ScreenPanel>( go );
		DisableAll<PlayerScreenHud>( go );
		DisableAll<PlayerCrosshair>( go );
		DisableAll<PlayerGameMenuController>( go );
		DisableAll<PlayerHotbarController>( go );
		DisableAll<PlayerInventoryInteraction>( go );
		DisableAll<PlayerSpawnSeparation>( go );
		DisableAll<PlayerMovement>( go );
	}

	/// <summary>Weapon into hotbar slot 0 and equipped from there, the way a number key equips it.</summary>
	static bool EquipWeapon( GameObject go )
	{
		var hotbar = go.Components.Get<PlayerHotbar>();
		var equipment = go.Components.Get<PlayerEquipment>();
		if ( hotbar is null || equipment is null )
			return false;

		// Pickups only land in a slot bound to that item; the return value is what did not fit.
		if ( go.Components.Get<PlayerEquippedItem>() is { } already && already.HasEquippedItem && already.HasAction( EquippedItemActions.PrimaryMelee ) )
			return true;

		hotbar.SetBinding( 0, WeaponId );
		hotbar.SetActiveSlot( 0 );
		if ( hotbar.GetSlot( 0 ).IsEmpty && hotbar.TryAddResourcePickup( WeaponId, 1 ) != 0 )
			return false;

		equipment.EquipFromHotbarSlot( 0 );
		return go.Components.Get<PlayerEquippedItem>() is { } held && held.HasEquippedItem && held.HasAction( EquippedItemActions.PrimaryMelee );
	}

	int AttackerWear => _attackerGo.Components.Get<PlayerHotbar>()?.GetSlot( 0 ).Wear ?? -1;

	/// <summary>The cursor direction that throws <paramref name="attackType"/> for this pawn (southpaw-aware).</summary>
	static byte DirForAttackType( PlayerCombat pc, byte attackType )
	{
		foreach ( var d in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
			if ( pc.ResolveAttackTypeFromCursorDir( d ) == attackType )
				return d;
		return SwingDirs.Up;
	}

	/// <summary>The attacker's windup scale for a click on <paramref name="cursorDir"/> (its class row's left / right / overhead scale).</summary>
	float SideScale( byte cursorDir ) =>
		_attacker.GetMeleeWeaponTimings().WindupScaleFor( _attacker.ResolveAttackTypeFromCursorDir( cursorDir ) );

	static void DisableAll<T>( GameObject go ) where T : Component
	{
		foreach ( var c in go.Components.GetAll<T>( FindMode.EverythingInSelfAndDescendants ) )
			c.Enabled = false;
	}

	async System.Threading.Tasks.Task RunLiveRounds()
	{
		var reach = _attacker.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right );
		var close = Math.Max( 24f, reach * 0.55f );
		var t = _attacker.GetMeleeWeaponTimings();
		// Generous frame slack: the suite runs at whatever the editor frame rate is.
		const float slack = 0.06f;
		var light = _attacker.GetMeleeDamage();
		var fullSwing = t.WindupSeconds + t.ActiveSeconds + PlayerCombat.RecoveryFor( t, false );
		var recovery = PlayerCombat.RecoveryFor( t, false );

		// 1. Hit on an open defender. The intent claims a 1 s hold: the host must still play the full windup.
		await Reset( close, defenderFacesAttacker: true );
		double contactDelay;
		{
			var hp = _defenderVitals.CurrentHealth;
			var st = _attackerVitals.CurrentStamina;
			var wear = AttackerWear;
			var cues = _attacker.TestCueCount;
			var startedAt = Time.NowDouble;
			var res = Swing( claimedHoldSeconds: 1f );
			var stSpent = st - _attackerVitals.CurrentStamina;
			Check( "swing accepted", res.Accepted && res.DebugCode == AttackReleaseDebugCode.OkMeleeSweepStarted,
				$"code {res.DebugCode}: {res.DebugDetail}" );
			Check( "swing spends class stamina", MathF.Abs( stSpent - t.StaminaCost ) < 0.51f,
				$"spent {stSpent:0.##}, want {t.StaminaCost:0.##}" );
			var sideWindup = t.WindupSeconds * t.WindupScaleFor( _attacker.TestSwingAttackType );
			Check( "a swing from neutral winds up the class windup (x its side's scale)", MathF.Abs( _attacker.TestSwingWindupSeconds - sideWindup ) < 1e-3f,
				$"windup {_attacker.TestSwingWindupSeconds:0.###} s, want {sideWindup:0.###} s" );

			await WaitUntil( () => Time.NowDouble - startedAt >= t.WindupSeconds - slack, 2f );
			Check( "no damage during the windup (a claimed hold never shortens it)",
				MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f,
				$"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP {Time.NowDouble - startedAt:0.###} s after the click (windup {t.WindupSeconds} s)" );

			var rot = _attackerGo.WorldRotation;
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f, t.ActiveSeconds + 1f );
			contactDelay = Time.NowDouble - startedAt;
			Check( "a hit on a player sounds only the player-hit thud",
				_attacker.TestCueCount == cues + 1 && _attacker.TestLastCue == CombatAudioCue.HitPlayer,
				$"{_attacker.TestCueCount - cues} cues, last {_attacker.TestLastCue}, want 1: {CombatAudioCue.HitPlayer}" );
			Check( "victim is stunned", _defender.IsHitReactionActive, "defender not in hit reaction after a clean hit" );
			var victimSwing = Swing( _defender, _defenderGo );
			Check( "a stunned victim cannot start a swing now",
				_defender.TestSwingPhase == MeleeSwingPhase.None,
				$"victim swing during the stun: code {victimSwing.DebugCode}: {victimSwing.DebugDetail}, phase {_defender.TestSwingPhase}" );
			var reactionStart = Time.NowDouble;
			await WaitUntil( () => !_defender.IsHitReactionActive, 2f );
			var reactionLen = (float)(Time.NowDouble - reactionStart);
			Check( "a light hit stuns for the class hit stun", reactionLen <= Math.Max( 0.1f, t.HitStunSeconds ) + slack,
				$"stun lasted {reactionLen:0.###} s, want ≤ {t.HitStunSeconds:0.###} s" );

			await WaitUntil( () => _attacker.TestSwingPhase == MeleeSwingPhase.Recovery, 2f );
			Check( "a landed hit still recovers", _attacker.TestSwingPhase == MeleeSwingPhase.Recovery && !_attacker.IsAuthoritativeMeleeBlocking,
				$"phase {_attacker.TestSwingPhase} after the release" );
			await WaitSwingDone();
			var swingLen = (float)(Time.NowDouble - startedAt);
			var dealt = hp - _defenderVitals.CurrentHealth;
			Check( "hit deals weapon damage", MathF.Abs( dealt - light ) < 0.51f, $"dealt {dealt:0.##}, want {light:0.##}" );
			Check( "hit not flagged blocked", !_attacker.LastMeleeHitResult.WasBlocked, "open defender reported as blocked" );
			Check( "a swing lasts windup + release + recovery", MathF.Abs( swingLen - fullSwing ) <= slack * 2f,
				$"swing ended {swingLen:0.###} s after the click, want {fullSwing:0.###} s" );
			Check( "a hit wears the weapon once", AttackerWear == wear + 1, $"wear {wear} → {AttackerWear}, want +1" );
			Check( "combat never rotates the pawn root", rot.Distance( _attackerGo.WorldRotation ) < 0.01f,
				$"root yaw moved {rot.Angles().yaw:0.#}° → {_attackerGo.WorldRotation.Angles().yaw:0.#}°" );
		}

		// 1b. Free player fighting (Mark 2026-12-17: "Can you make attacks cost no stamina?"): with the player default
		//     restored a swing spends nothing, and an empty bar still lets it start.
		await Reset( close, defenderFacesAttacker: true );
		{
			_attacker.PlayerCombatUsesStamina = false;
			VitalsAuthority.Instance?.TryApplyDeltas( _attackerGo, 0f, -_attackerVitals.CurrentStamina, _attackerVitals, regenDelaySeconds: 5f );
			await Task.Frame();
			var st = _attackerVitals.CurrentStamina;
			var res = Swing();
			var stSpent = st - _attackerVitals.CurrentStamina;
			Check( "a player's swing is free and starts on an empty bar",
				res.Accepted && MathF.Abs( stSpent ) < 0.3f,
				$"code {res.DebugCode}: {res.DebugDetail}, spent {stSpent:0.##} from {st:0.##}" );
			await WaitSwingDone();
			_attacker.PlayerCombatUsesStamina = true;
			VitalsAuthority.Instance?.TryApplyDeltas( _attackerGo, 0f, 1000f, _attackerVitals, regenDelaySeconds: 0f );
			await Task.Frame();
		}

		// 2. Out of reach = miss; an unchained press (combo step 1) reaching the host early in a windup expires from the host
		//    buffer. (Since 2026-12-16 the owner turns any click during a swing into a chain and sends it as the release
		//    ends - that path is case 3 - so only a press that claims no chain lands here.)
		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			var wear = AttackerWear;
			var cues = _attacker.TestCueCount;
			var swooshes = _attacker.TestSwingSoundCount;
			Swing();
			await Task.Frame();
			var early = Swing( dir: SwingDirs.Left );
			Check( "an early click is held, not fired", early.Accepted && _attacker.TestComboStep == 1,
				$"code {early.DebugCode}: {early.DebugDetail}, combo step {_attacker.TestComboStep}" );
			await WaitSwingDone();
			await Task.DelaySeconds( _attacker.AttackInputBufferSeconds + _attacker.HostLatencySlackSeconds + 0.05f );
			Check( "an unchained press early in the windup expires from the host buffer", !_attacker.ServerHasActiveMeleeAttackAction,
				"a swing started from a click made early in the previous windup" );
			Check( "a miss does not wear the weapon", AttackerWear == wear, $"wear {wear} → {AttackerWear} on a miss" );
			Check( "a miss has no outcome cue", _attacker.TestCueCount == cues,
				$"{_attacker.TestCueCount - cues} cues, last {_attacker.TestLastCue}" );
			Check( "a swing swooshes once as it is unleashed", _attacker.TestSwingSoundCount == swooshes + 1,
				$"{_attacker.TestSwingSoundCount - swooshes} swooshes for one swing" );
			Check( "out of reach misses", MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f,
				$"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP at {reach * 1.8f + 40f:0} u (reach {reach:0} u)" );
		}

		// 3. Chain: five swings chained (end of the release, then mid-recovery clicks) — each chained swing skips the rest
		//    of the previous recovery (Mark 2026-11-27) once PlayerCombat.MinAttackRecoverySeconds of it has passed (Mark
		//    2026-12-29: ".5s no matter what"), or winds up at once on a click later in the recovery. Nothing caps the chain or changes with its length (Mark 2026-12-03: no 3-hit slowdown, no follow-up
		//    speed-up): every swing winds up the class windup of its side and the last one recovers the normal recovery.
		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			var dirs = new[] { SwingDirs.Right, SwingDirs.Left, SwingDirs.Up, SwingDirs.Right, SwingDirs.Left };
			Swing( dir: dirs[0], comboStep: 1 );
			var windups = new List<float> { _attacker.TestSwingWindupSeconds };
			var chainedOk = true;
			var gapNote = "";
			var gapOk = true;
			var startedAt = Time.NowDouble;
			for ( var step = 1; step < dirs.Length; step++ )
			{
				var windup = _attacker.TestSwingWindupSeconds;
				// Odd steps click at the end of the release, even ones halfway through the recovery: both chain.
				var clickAt = step % 2 == 1
					? windup + t.ActiveSeconds - _attacker.ChainInputWindowSeconds * 0.5f
					: windup + t.ActiveSeconds + recovery * 0.5f;
				var from = startedAt;
				await WaitUntil( () => Time.NowDouble - from >= clickAt, 2f );
				var chainAt = Math.Max( (float)(Time.NowDouble - from), windup + t.ActiveSeconds + PlayerCombat.MinAttackRecoverySeconds );
				Swing( dir: dirs[step], comboStep: (byte)(step + 1) );
				await WaitUntil( () => _attacker.TestComboStep == step + 1, 2f );
				var nextStart = (float)(Time.NowDouble - from);
				startedAt = Time.NowDouble;
				chainedOk &= _attacker.TestComboStep == step + 1 && _attacker.TestSwingPhase == MeleeSwingPhase.Windup;
				gapOk &= MathF.Abs( nextStart - chainAt ) <= slack;
				gapNote += $" step {step + 1} at {nextStart:0.###} s (want {chainAt:0.###})";
				windups.Add( _attacker.TestSwingWindupSeconds );
			}

			Check( "five swings chain, past the old three-hit cap (end-of-release and mid-recovery clicks)", chainedOk, $"chain step {_attacker.TestComboStep} of {dirs.Length}" );
			Check( "a chained swing waits 0.5 s of recovery, then skips the rest (or winds up on a later click)", gapOk, gapNote.Trim() );
			var windupsOk = windups.Count == dirs.Length;
			var wantNote = "";
			for ( var i = 0; i < windups.Count && i < dirs.Length; i++ )
			{
				windupsOk &= MathF.Abs( windups[i] - t.WindupSeconds * SideScale( dirs[i] ) ) < 1e-3f;
				wantNote += $"{(i > 0 ? " → " : "")}{t.WindupSeconds * SideScale( dirs[i] ):0.###}";
			}

			Check( "a chained swing winds up the class windup of its side (no speed-up)", windupsOk,
				$"windups {string.Join( " → ", windups.ConvertAll( w => $"{w:0.###}" ) )} s, want {wantNote}" );

			// Nothing clicked after the last swing: it recovers the normal recovery, however long the chain was.
			await WaitUntil( () => _attacker.TestSwingPhase == MeleeSwingPhase.Recovery, 2f );
			var recoveryAt = Time.NowDouble;
			await WaitUntil( () => _attacker.TestSwingPhase != MeleeSwingPhase.Recovery, 2f );
			var rec = (float)(Time.NowDouble - recoveryAt);
			Check( "the last swing of a chain recovers the normal recovery (no slowdown)", MathF.Abs( rec - recovery ) <= slack,
				$"recovery {rec:0.###} s, want {recovery:0.###} s" );
			await WaitSwingDone();
		}

		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			var startedAt = Time.NowDouble;
			Swing( dir: SwingDirs.Right, comboStep: 1 );
			await WaitUntil( () => Time.NowDouble - startedAt >= t.WindupSeconds + t.ActiveSeconds - _attacker.ChainInputWindowSeconds * 0.5f, 2f );
			Swing( dir: SwingDirs.Right, comboStep: 2 );
			await WaitUntil( () => _attacker.TestComboStep == 2, 2f );
			var sameWant = t.WindupSeconds * SideScale( SwingDirs.Right );
			Check( "a same-direction chain winds up the class windup too", MathF.Abs( _attacker.TestSwingWindupSeconds - sameWant ) < 1e-3f,
				$"windup {_attacker.TestSwingWindupSeconds:0.###} s, want {sameWant:0.###} s" );
			await WaitSwingDone();
		}

		// 4. Feint: the guard button at any point of the windup cancels the swing (stamina, short attack lock) - a tapped
		//    light too, right up to its release (Mark 2026-12-02); in the release it cannot.
		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			var st = _attackerVitals.CurrentStamina;
			var seq = (ushort)(_intentSequence + 1);
			Swing();
			var feinted = _attacker.HostTryFeint( seq );
			Check( "a feint early in the windup cancels the swing", feinted && !_attacker.ServerHasActiveMeleeAttackAction,
				$"feint {feinted}, swing active {_attacker.ServerHasActiveMeleeAttackAction}" );
			var stSpent = st - _attackerVitals.CurrentStamina;
			Check( "a feint costs the swing plus the feint stamina", MathF.Abs( stSpent - (t.StaminaCost + _attacker.FeintStaminaCost) ) < 0.51f,
				$"spent {stSpent:0.##}, want {t.StaminaCost + _attacker.FeintStaminaCost:0.##}" );
			Check( "a feint locks attacks briefly", _attacker.IsAttackLocked, "attacker not attack-locked after the feint" );
			var lockedAt = Time.NowDouble;
			await WaitUntil( () => !_attacker.IsAttackLocked, 2f );
			Check( "the feint lock lasts the feint recovery", Time.NowDouble - lockedAt <= _attacker.FeintRecoverySeconds + slack,
				$"locked {Time.NowDouble - lockedAt:0.###} s, want ≤ {_attacker.FeintRecoverySeconds:0.###} s" );
			await Task.DelaySeconds( t.WindupSeconds + t.ActiveSeconds );
			Check( "a feinted swing deals no damage", MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f,
				$"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );

			await WaitUntil( () => !_attacker.IsAttackLocked, 2f );
			var startedAt = Time.NowDouble;
			seq = (ushort)(_intentSequence + 1);
			Swing();
			await WaitUntil( () => Time.NowDouble - startedAt >= t.WindupSeconds * 0.9f, 2f );
			var lateFeint = _attacker.TestSwingPhase == MeleeSwingPhase.Windup && _attacker.HostTryFeint( seq );
			Check( "a tapped light is feinted late in its windup", lateFeint && !_attacker.ServerHasActiveMeleeAttackAction,
				$"feint {lateFeint} {Time.NowDouble - startedAt:0.###} s after the click (windup {t.WindupSeconds} s, phase {_attacker.TestSwingPhase})" );
			await WaitUntil( () => !_attacker.IsAttackLocked, 2f );

			startedAt = Time.NowDouble;
			seq = (ushort)(_intentSequence + 1);
			Swing();
			await WaitUntil( () => _attacker.TestSwingPhase == MeleeSwingPhase.Release, 2f );
			Check( "no feint once the release started", !_attacker.HostTryFeint( seq ) && _attacker.ServerHasActiveMeleeAttackAction,
				$"swing cancelled {Time.NowDouble - startedAt:0.###} s after the click" );
			await WaitSwingDone();
		}

		// 4b. Still holding the attack button, the guard ditches the swing at any point before it turns heavy (Mark
		//     2026-11-16); a held heavy is feinted too, at any point, morphed or not (Mark 2026-11-27: "the inability to feint
		//     from a heavy" - the owner's let-go of the attack button with right click still down sends this feint).
		await Reset( close, defenderFacesAttacker: true );
		{
			var seq = (ushort)(_intentSequence + 1);
			var startedAt = Time.NowDouble;
			Swing( heavy: true );
			var lateAt = t.WindupSeconds * 0.9f;
			await WaitUntil( () => Time.NowDouble - startedAt >= lateAt, 2f );
			var feinted = _attacker.HostTryFeint( seq );
			Check( "a light still held is feinted late in the windup", feinted && !_attacker.ServerHasActiveMeleeAttackAction,
				$"feint {feinted} {Time.NowDouble - startedAt:0.###} s after the click (windup {t.WindupSeconds} s)" );
			await WaitUntil( () => !_attacker.IsAttackLocked, 2f );

			seq = (ushort)(_intentSequence + 1);
			Swing( heavy: true );
			await WaitUntil( () => _attacker.TestSwingHeavyHolding, 2f );
			await Task.DelaySeconds( _attacker.HostLatencySlackSeconds + 0.05f );
			var hp = _defenderVitals.CurrentHealth;
			var heavyFeinted = _attacker.HostTryFeint( seq );
			Check( "a held heavy is feinted", heavyFeinted && !_attacker.ServerHasActiveMeleeAttackAction,
				$"feint {heavyFeinted}, swing active {_attacker.ServerHasActiveMeleeAttackAction}, phase {_attacker.TestSwingPhase}" );
			ReleaseHeavy();
			await Task.DelaySeconds( t.HeavyActiveSeconds + 0.1f );
			Check( "a feinted heavy deals no damage", MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f,
				$"lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );
			await WaitUntil( () => !_attacker.IsAttackLocked, 2f );

			// Morphed first, then feinted (Mark: "even if they accidentally morph while trying to feint then thats ok").
			seq = (ushort)(_intentSequence + 1);
			Swing( heavy: true, dir: SwingDirs.Right );
			await WaitUntil( () => _attacker.TestSwingHeavyHolding, 2f );
			var morphedFirst = _attacker.HostTryHeavyMorph( seq, SwingDirs.Left );
			var morphFeinted = _attacker.HostTryFeint( seq );
			Check( "a morphed held heavy is feinted", morphedFirst && morphFeinted && !_attacker.ServerHasActiveMeleeAttackAction,
				$"morph {morphedFirst}, feint {morphFeinted}, swing active {_attacker.ServerHasActiveMeleeAttackAction}" );
			ReleaseHeavy();
			await WaitSwingDone();
		}

		// 5. Directional block: the guard on the side the blade comes in from stops it (no damage, block stamina, the
		//    held guard drops for Guard recovery after a block and rises again by itself (Mark 2026-11-25), the attacker recovers for
		//    the blocked recovery, the blocker gets the riposte window).
		await Reset( close, defenderFacesAttacker: true );
		{
			var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			var incomingLeft = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Left );
			var incomingUp = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Forward );
			Check( "left and right swings come in on opposite sides; the overhead from above",
				incoming != incomingLeft && incoming is SwingDirs.Left or SwingDirs.Right && incomingUp == SwingDirs.Up,
				$"right swing → {SwingDirs.Letter( incoming )}, left swing → {SwingDirs.Letter( incomingLeft )}, overhead → {SwingDirs.Letter( incomingUp )}" );

			RaiseBlock( incoming );
			Check( "guard needs the activation time before it blocks",
				MathF.Abs( (float)(_defender.ServerBlockActiveFromSandbox - _defender.ServerBlockStartedAtSandbox) - _defender.BlockActivationSeconds ) < 1e-3f,
				$"active-from − start = {_defender.ServerBlockActiveFromSandbox - _defender.ServerBlockStartedAtSandbox:0.###} s, want {_defender.BlockActivationSeconds:0.###} s" );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			Check( "guard is up", _defender.IsAuthoritativeMeleeBlocking,
				$"defender block did not register on the host (combat enabled {_defender.Enabled}, active {_defender.Active})" );
			var defenderSwing = Swing( _defender, _defenderGo );
			Check( "blocking pawn cannot swing",
				!defenderSwing.Accepted && defenderSwing.DebugCode == AttackReleaseDebugCode.RejectMeleeBusy,
				$"code {defenderSwing.DebugCode}: {defenderSwing.DebugDetail}" );

			var hp = _defenderVitals.CurrentHealth;
			var st = _defenderVitals.CurrentStamina;
			_attacker.TestLastDeflectProgress = -1f;
			var swungAt = Time.NowDouble;
			Swing( dir: SwingDirs.Right );
			await WaitUntil( () => _attacker.LastMeleeHitResult.WasBlocked || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var endedAt = Time.NowDouble;
			var outcome = MeleeBlockOutcomeCatalog.Resolve();
			var hit = _attacker.LastMeleeHitResult;
			Check( "the correct guard blocks", hit.WasBlocked && !hit.WasChambered, $"blocked {hit.WasBlocked}, chambered {hit.WasChambered}" );
			Check( "a guard raised before the parry window is a plain block", !_defender.LastBlockWasParry,
				"the early guard parried" );
			// Mark 2026-11-25: the blade and the slash ribbon stop where the guard caught them, never through the defender.
			Check( "a blocked swing is deflected at the contact, not at the arc's end",
				_attacker.TestLastDeflectProgress is > 0f and < 1f,
				$"deflect reported at {_attacker.TestLastDeflectProgress:0.###} of the arc (-1 = none)" );
			Check( "the block clack plays through the attacker", _attacker.TestLastCue == CombatAudioCue.Blocked,
				$"attacker's last cue {_attacker.TestLastCue}" );
			Check( "a block costs the block row (no damage)",
				MathF.Abs( hp - _defenderVitals.CurrentHealth - outcome.HealthDamage ) < 0.51f
				&& MathF.Abs( st - _defenderVitals.CurrentStamina - outcome.StaminaCost ) < 1.01f,
				$"lost {hp - _defenderVitals.CurrentHealth:0.##} hp / {st - _defenderVitals.CurrentStamina:0.##} st, want {outcome.HealthDamage} / {outcome.StaminaCost}" );
			// Mark 2026-11-25 (P9): a blocked blow lowers the held guard for Guard recovery after a block, then it rises by
			// itself (checked in case 7) - no fresh press, and pressing again inside the recovery does not bring it back sooner.
			var recoveryFrom = _defender.TestGuardRecoveryStartedAt;
			var recoveryUntil = _defender.GuardRecoveryUntilSandbox;
			var guardRecovery = _defender.GuardRecoveryAfterBlockSecondsOrDefault;
			Check( "a block lowers the guard for the guard recovery time",
				recoveryFrom >= swungAt && MathF.Abs( (float)(recoveryUntil - recoveryFrom) - guardRecovery ) < 1e-3f,
				$"guard recovery {recoveryUntil - recoveryFrom:0.###} s from {recoveryFrom - swungAt:0.###} s after the swing, want {guardRecovery:0.###} s" );
			RaiseBlock( incoming );
			Check( "a held guard does not block during its recovery, pressed again or not",
				Time.NowDouble >= recoveryUntil || !_defender.IsAuthoritativeMeleeBlocking,
				$"guard up {Time.NowDouble - recoveryFrom:0.###} s into a {recoveryUntil - recoveryFrom:0.###} s recovery" );
			await AssertLockout( "blocked", t.RecoveryBlockedSeconds, endedAt, slack );

			// Mark 2026-12-31: the blocked swinger can't swing again for longer than the full lock, its feet still move (slower).
			var wantAttackLock = t.RecoveryBlockedSeconds * _attacker.BlockedSwingAttackLockScaleOrDefault;
			if ( wantAttackLock > t.RecoveryBlockedSeconds + slack )
			{
				Check( "a blocked light keeps its swinger from attacking after the guard is free",
					_attacker.IsAttackLocked && !_attacker.IsCombatActionLocked && _attacker.CurrentFootworkState == CombatFootworkState.BlockedSwing,
					$"attack-locked {_attacker.IsAttackLocked}, fully locked {_attacker.IsCombatActionLocked}, footwork {_attacker.CurrentFootworkState} {Time.NowDouble - endedAt:0.###} s after the block" );
				var walkScale = _attackerGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.GetCombatFootworkScale() ?? 1f;
				Check( "the blocked swinger walks slower but is not rooted", walkScale is > 0.05f and < 0.95f,
					$"footwork scale {walkScale:0.###}" );
				await WaitUntil( () => !_attacker.IsAttackLocked, 2f );
				var attackLocked = (float)(Time.NowDouble - endedAt);
				Check( "the blocked-swing attack lock lasts blocked recovery x the scale",
					attackLocked <= wantAttackLock + slack && attackLocked >= wantAttackLock - 2f * slack,
					$"attacks locked {attackLocked:0.###} s, want {wantAttackLock:0.###} s" );
			}

			// Riposte (Mark 2026-11-25): the blocker drops the guard and ripostes inside the riposte window - the riposte
			// windup, the riposte recovery, flagged for effects on every peer. The guard recovery does not lock attacks.
			LowerBlock();
			await WaitUntil( () => !_defender.IsAuthoritativeMeleeBlocking, 1f );
			await WaitUntil( () => !_defender.IsAttackLocked, 1f );
			var previousRiposteHit = _defender.LastMeleeHitResult;
			var sparksBeforeRiposte = _defender.TestSparkCount;
			Swing( _defender, _defenderGo );
			Check( "the blocker's riposte winds up the riposte windup", MathF.Abs( _defender.TestSwingWindupSeconds - t.RiposteWindupSeconds ) < 1e-3f,
				$"riposte windup {_defender.TestSwingWindupSeconds:0.###} s, want {t.RiposteWindupSeconds:0.###} s" );
			await Task.Frame();
			var flagged = _defender.TestSwingIsRiposte && _defender.IsRiposteSwing && _defender.RiposteSwingShown;
			await WaitUntil( () => !float.IsNaN( _defender.TestSwingRecoverySeconds ) || !_defender.ServerHasActiveMeleeAttackAction, 3f );
			var riposteRecovery = _defender.TestSwingRecoverySeconds;
			var riposteHit = _defender.LastMeleeHitResult;
			var hitFlagged = riposteHit.Equals( previousRiposteHit ) || riposteHit.WasRiposte;
			Check( "a swing in the riposte window is flagged a riposte", flagged && hitFlagged,
				$"runtime {_defender.TestSwingIsRiposte}, synced {_defender.RiposteSwingShown}, hit flagged {hitFlagged} (hit {!riposteHit.Equals( previousRiposteHit )})" );
			Check( "a riposte recovers the riposte recovery", MathF.Abs( riposteRecovery - PlayerCombat.RecoveryFor( t, false, true ) ) < 1e-3f,
				$"recovery {riposteRecovery:0.###} s, want {t.RiposteRecoverySeconds:0.###} s (class {t.RecoverySeconds:0.###} s)" );
			// Spark colours (Mark 2026-11-25: chamber blue, parry yellow, riposte green).
			var riposteLanded = !riposteHit.Equals( previousRiposteHit ) && !riposteHit.WasBlocked && !riposteHit.WasChambered;
			Check( "a riposte that lands throws riposte sparks",
				riposteLanded && _defender.TestSparkCount > sparksBeforeRiposte && _defender.TestLastSparkKind == CombatSparkKind.Riposte,
				$"landed {riposteLanded} ({riposteHit.DamageApplied:0.#} dmg), sparks {_defender.TestSparkCount - sparksBeforeRiposte} new, last {_defender.TestLastSparkKind}" );
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
			Check( "the riposte flag clears when the swing ends", !_defender.IsRiposteSwing, "still flagged after the swing" );
		}

		// 5a. Initiative can be traded back (Mark 2026-11-17: a scav's riposte after its block always landed - "from the
		//     moment the player knows the attack is coming to when it can damage me is just simply too fast"): the blocker
		//     ripostes the moment it may, the blocked attacker raises its guard a 0.15 s reaction after its own lock ends,
		//     and the riposte is blocked.
		await Reset( close, defenderFacesAttacker: true );
		{
			const float reactionSeconds = 0.15f;
			RaiseBlock( MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right ) );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			// The last hit result still holds the previous case's block: wait for this swing's own result.
			var previousHit = _attacker.LastMeleeHitResult;
			var previousRiposteHit = _defender.LastMeleeHitResult;
			// The attacker's own machine predicts the swing too (a real click); a held guard waits on that prediction.
			_attacker.TestBeginOwnerSwing( (ushort)(_intentSequence + 1) );
			Swing( dir: SwingDirs.Right );
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var blockedAt = Time.NowDouble;
			var attackBlocked = _attacker.LastMeleeHitResult.WasBlocked && !_attacker.LastMeleeHitResult.Equals( previousHit );
			// Mark 2026-11-17: "i hold block and it goes right through" - the owner's prediction ran on through the full
			// release + recovery and kept the held guard down; a block must end it.
			// The lockout (and with it the owner's notice) starts as the host finishes the stopped swing.
			await WaitUntil( () => _attacker.IsCombatActionLocked, 0.5f );
			Check( "a blocked swing ends the owner's predicted swing",
				attackBlocked && _attacker.IsCombatActionLocked && _attacker.TestOwnerSwingPhase == MeleeSwingPhase.None,
				$"blocked {attackBlocked}, locked {_attacker.IsCombatActionLocked}, owner still predicts {_attacker.TestOwnerSwingPhase} after its swing was blocked" );
			LowerBlock();
			await WaitUntil( () => !_defender.IsAttackLocked, 1f );
			var riposte = Swing( _defender, _defenderGo, dir: SwingDirs.Right );
			var riposteType = _defender.ResolveAttackTypeFromCursorDir( SwingDirs.Right );
			var attackerHp = _attackerVitals.CurrentHealth;
			var sawHitReaction = false;
			await WaitUntil( () =>
			{
				sawHitReaction |= _attacker.IsHitReactionActive;
				return !_attacker.ServerHasActiveMeleeAttackAction && !_attacker.IsCombatActionLocked;
			}, 2f );
			var freeAfter = (float)(Time.NowDouble - blockedAt);
			var ripostePhaseAtFree = _defender.TestSwingPhase;
			await Task.DelaySeconds( reactionSeconds );
			var attackerSparksBefore = _attacker.TestSparkCount;
			_attacker.TestSubmitBlockIntent( true, _attackerGo.WorldRotation.Angles().yaw,
				MeleeBlockResolution.ResolveIncomingSide( _attacker, _defenderGo, riposteType ) );
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
			// A guard this quick lands in the parry window (PlayerCombat.ParryWindow.cs): the parry's yellow wins over green.
			var riposteSparkKind = _attacker.LastBlockWasParry ? CombatSparkKind.Parry : CombatSparkKind.Riposte;
			Check( "a blocked riposte throws riposte sparks (parry sparks when the guard parried it)",
				_defender.LastMeleeHitResult.WasBlocked && _attacker.TestSparkCount > attackerSparksBefore
				&& _attacker.TestLastSparkKind == riposteSparkKind,
				$"blocked {_defender.LastMeleeHitResult.WasBlocked}, sparks on the guard {_attacker.TestSparkCount - attackerSparksBefore} new, last {_attacker.TestLastSparkKind}" );
			Check( "a blocked attacker can guard the blocker's riposte",
				attackBlocked && riposte.Accepted && !_defender.LastMeleeHitResult.Equals( previousRiposteHit ) && _defender.LastMeleeHitResult.WasBlocked
				&& attackerHp - _attackerVitals.CurrentHealth < 0.51f,
				$"attack blocked {attackBlocked}, riposte accepted {riposte.Accepted}, blocked {_defender.LastMeleeHitResult.WasBlocked}, attacker lost {attackerHp - _attackerVitals.CurrentHealth:0.##} HP; "
				+ $"attacker free {freeAfter:0.###} s after the block (+{reactionSeconds} s reaction, {_attacker.BlockActivationSeconds} s guard rise), "
				+ $"riposte windup {t.RiposteWindupSeconds:0.###} s after a {_defender.LightBlockReactionSeconds:0.###} s block reaction; "
				+ $"attacker stunned {sawHitReaction}, riposte phase when free {ripostePhaseAtFree}, riposte hit {_defender.LastMeleeHitResult.DamageApplied:0.#} dmg on {_defender.LastMeleeHitResult.TargetsHitCount}" );
			_attacker.TestSubmitBlockIntent( false, _attackerGo.WorldRotation.Angles().yaw );
		}

		// 5c. Riposte window edges (Mark 2026-11-25): a swing started after the window closed is a plain swing (class windup
		//     and recovery, no flag); on the host's own pawn the owner's click (its prediction runs first on the same
		//     component) still gets the riposte - the prediction used to clear the window before the host intake read it.
		foreach ( var hostOwnClick in new[] { false, true } )
		{
			await Reset( close, defenderFacesAttacker: true );
			RaiseBlock( MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right ) );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var previousHit = _attacker.LastMeleeHitResult;
			Swing( dir: SwingDirs.Right );
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var blockedAt = Time.NowDouble;
			var blocked = _attacker.LastMeleeHitResult.WasBlocked && !_attacker.LastMeleeHitResult.Equals( previousHit );
			LowerBlock();
			if ( hostOwnClick )
			{
				await WaitUntil( () => !_defender.IsAttackLocked, 1f );
				_defender.TestBeginOwnerSwing( (ushort)(_intentSequence + 1) );
				var own = Swing( _defender, _defenderGo );
				Check( "the host's own click in the riposte window is a riposte",
					blocked && own.Accepted && _defender.TestSwingIsRiposte && MathF.Abs( _defender.TestSwingWindupSeconds - t.RiposteWindupSeconds ) < 1e-3f,
					$"blocked {blocked}, accepted {own.Accepted}, riposte {_defender.TestSwingIsRiposte}, windup {_defender.TestSwingWindupSeconds:0.###} s (want {t.RiposteWindupSeconds:0.###} s)" );
			}
			else
			{
				var closesAfter = _defender.LightBlockReactionSeconds + _defender.RiposteWindowSeconds + 0.1f;
				await WaitUntil( () => Time.NowDouble - blockedAt > closesAfter, 2f );
				var late = Swing( _defender, _defenderGo );
				var lateWindup = _defender.TestSwingWindupSeconds;
				var lateFlag = _defender.TestSwingIsRiposte;
				await WaitUntil( () => !float.IsNaN( _defender.TestSwingRecoverySeconds ) || !_defender.ServerHasActiveMeleeAttackAction, 3f );
				var lateRecovery = _defender.TestSwingRecoverySeconds;
				Check( "a swing after the riposte window is a plain swing",
					blocked && late.Accepted && !lateFlag && MathF.Abs( lateWindup - t.WindupSeconds ) < 1e-3f && MathF.Abs( lateRecovery - PlayerCombat.RecoveryFor( t, false ) ) < 1e-3f,
					$"blocked {blocked}, accepted {late.Accepted}, riposte {lateFlag}, windup {lateWindup:0.###} s / recovery {lateRecovery:0.###} s "
					+ $"(want {t.WindupSeconds:0.###} / {t.RecoverySeconds:0.###}), swung {Time.NowDouble - blockedAt:0.###} s after the block" );
			}
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
		}

		// 5b. The guard side is locked when the windup starts (Mark 2026-11-17: the red arrow "frequently flips to the other
		//     side last second"; he chose "lock side per swing"): the defender turns mid-windup - 40° or, where the blade
		//     arrives further round the body (the forehand since 2026-11-30), 55° / 70°: far enough that the side rule alone
		//     would now ask for the other side - and the side latched at the start still blocks.
		await Reset( close, defenderFacesAttacker: true );
		{
			Swing( dir: SwingDirs.Right );
			await Task.Frame();
			var latched = MeleeBlockResolution.ResolveIncomingSideLatched( _defender, _attackerGo, MeleeAttackTypes.Right );
			var rootYaw = _defenderGo.WorldRotation.Angles().yaw;
			var turnedYaw = rootYaw;
			var fresh = latched;
			foreach ( var turn in new[] { 40f, -40f, 55f, -55f, 70f, -70f } )
			{
				turnedYaw = rootYaw + turn;
				if ( _defenderGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } dc )
					dc.EyeAngles = new Angles( 0f, turnedYaw, 0f );
				_defenderGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
				fresh = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
				if ( fresh != latched )
					break;
			}

			var hp = _defenderVitals.CurrentHealth;
			_defender.TestSubmitBlockIntent( true, turnedYaw, latched );
			var previousHit = _attacker.LastMeleeHitResult;
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			Check( "the guard side is locked at the windup start",
				fresh != latched && _attacker.LastMeleeHitResult.WasBlocked && hp - _defenderVitals.CurrentHealth < 0.51f,
				$"latched {SwingDirs.Letter( latched )}, re-read after the turn to {turnedYaw - rootYaw:0}° {SwingDirs.Letter( fresh )}, blocked {_attacker.LastMeleeHitResult.WasBlocked}, "
				+ $"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );
			LowerBlock();
			await WaitSwingDone();

			// Face the attacker again before the next case reads the incoming side: a defender left turned (up to 70°)
			// had its body yaw still easing back when that case latched its side.
			if ( _defenderGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } back )
				back.EyeAngles = new Angles( 0f, rootYaw, 0f );
			_defenderGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
			await Task.Frame();
		}

		await Reset( close, defenderFacesAttacker: true );
		{
			var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			var wrong = incoming == SwingDirs.Left ? SwingDirs.Right : SwingDirs.Left;
			RaiseBlock( wrong );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var hp = _defenderVitals.CurrentHealth;
			Swing( dir: SwingDirs.Right );
			await WaitSwingDone();
			Check( "the wrong guard direction does not block",
				!_attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( hp - _defenderVitals.CurrentHealth - light ) < 0.51f,
				$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP (guard {SwingDirs.Letter( wrong )}, blade from {SwingDirs.Letter( incoming )})" );
			LowerBlock();
		}

		// 5b2. Block pivot (Mark 2026-11-18: "if the sword would hit dead center on the player and their sword physically
		//      blocks it because theyre doing the block pivot thing then it should block the attack"): the swing starts at
		//      a defender facing it, so the marker's side is locked; then the defender raises the OTHER side's guard and
		//      turns the body toward the blade, which carries the raised weapon into its way. The marker still calls the
		//      first side - the block is the weapon physically met (MeleeGuardGeometry).
		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			Swing( dir: SwingDirs.Right );
			await Task.Frame();
			var called = MeleeBlockResolution.ResolveIncomingSideLatched( _defender, _attackerGo, MeleeAttackTypes.Right );
			var wrong = called == SwingDirs.Left ? SwingDirs.Right : SwingDirs.Left;
			var rootYaw = _defenderGo.WorldRotation.Angles().yaw;
			var turnedYaw = rootYaw;
			var pivotTurn = 0f;
			var pivotLog = "";
			// 50 / 60: the sword-bound side bar (fist 1.22 m, leaning out) needs a bit more turn than the old upright box (P14).
			foreach ( var turn in new[] { 20f, -20f, 30f, -30f, 40f, -40f, 50f, -50f, 60f, -60f } )
			{
				turnedYaw = rootYaw + turn;
				if ( _defenderGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } dc )
					dc.EyeAngles = new Angles( 0f, turnedYaw, 0f );
				_defenderGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
				pivotLog += $" {turn:0}°:{MeleeGuardGeometry.ClosestCrossingDistance( _defender, wrong, _attacker, MeleeAttackTypes.Right ):0}u";
				if ( MeleeGuardGeometry.GuardInterceptsSwing( _defender, wrong, _attacker, MeleeAttackTypes.Right ) )
				{
					pivotTurn = turn;
					break;
				}
			}

			_defender.TestSubmitBlockIntent( true, turnedYaw, wrong );
			var previousHit = _attacker.LastMeleeHitResult;
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			Check( "a guard turned into the blade during the swing blocks it (block pivot)",
				pivotTurn != 0f && called != wrong && _attacker.LastMeleeHitResult.WasBlocked && hp - _defenderVitals.CurrentHealth < 0.51f,
				$"marker side {SwingDirs.Letter( called )} locked at the windup start, guard {SwingDirs.Letter( wrong )} with the body turned {pivotTurn:0}° "
				+ $"(nearest the weapon came to the bar per turn:{pivotLog}; catch {_defender.GuardCatchRadiusMetersOrDefault * _defender.GetPawnUnitsPerMeter():0}u), "
				+ $"blocked {_attacker.LastMeleeHitResult.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );
			LowerBlock();
			await WaitSwingDone();
		}

		await Reset( close, defenderFacesAttacker: true );
		{
			RaiseBlock( SwingDirs.Up );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var hp = _defenderVitals.CurrentHealth;
			Swing( dir: SwingDirs.Up );
			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction || _attacker.LastMeleeHitResult.WasBlocked, 2f );
			Check( "an overhead guard blocks the overhead", _attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.51f,
				$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );
			await WaitSwingDone();
			LowerBlock();
		}

		// 5b3. The guarding weapon is a physical bar wherever it is (Mark 2026-11-23: "the block hitbox on an overhead isnt
		//      where the weapon is ... if a weapons arc were to collide with a weapon AS its going to its block position
		//      then it should count as a block"): the overhead guard has a bar over the head, and a guard on its way up
		//      stops a blade that runs into it - one pressed at the instant of contact does not.
		await Reset( close, defenderFacesAttacker: true );
		{
			var side = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			var catchUnits = _defender.GuardCatchRadiusMetersOrDefault * _defender.GetPawnUnitsPerMeter();
			float Gap( byte guard, byte attack ) => MeleeGuardGeometry.ClosestCrossingDistance( _defender, guard, _attacker, attack );
			Check( "the overhead guard's bar is in an overhead's way, not in a side swing's",
				MeleeGuardGeometry.GuardInterceptsSwing( _defender, SwingDirs.Up, _attacker, MeleeAttackTypes.Forward )
				&& !MeleeGuardGeometry.GuardInterceptsSwing( _defender, SwingDirs.Up, _attacker, MeleeAttackTypes.Right )
				&& !MeleeGuardGeometry.GuardInterceptsSwing( _defender, SwingDirs.Up, _attacker, MeleeAttackTypes.Left ),
				$"overhead bar to the weapon: overhead {Gap( SwingDirs.Up, MeleeAttackTypes.Forward ):0}u, right swing {Gap( SwingDirs.Up, MeleeAttackTypes.Right ):0}u, "
				+ $"left swing {Gap( SwingDirs.Up, MeleeAttackTypes.Left ):0}u (catch {catchUnits:0}u)" );
			Check( "a side guard's bar is in the way of the swing from its side",
				MeleeGuardGeometry.GuardInterceptsSwing( _defender, side, _attacker, MeleeAttackTypes.Right ),
				$"{SwingDirs.Letter( side )} bar to the right swing's weapon {Gap( side, MeleeAttackTypes.Right ):0}u (catch {catchUnits:0}u)" );

			var rise = _defender.BlockActivationSeconds;
			if ( rise > 0.02f )
			{
				RaiseBlock( side );
				await Task.Frame();
				var start = _defender.ServerBlockStartedAtSandbox;
				MeleeBlockContact At( double time, bool ignoreSide = false ) => new()
				{
					AttackerRoot = _attackerGo,
					AttackerPosition = _attackerGo.WorldPosition,
					DefenderRoot = _defenderGo,
					DefenderCombat = _defender,
					HitPosition = _defenderGo.WorldPosition,
					AttackType = MeleeAttackTypes.Right,
					AttackSwingDir = SwingDirs.Right,
					HitSandboxTime = time,
					AttackRayGeometryValidated = true,
					IgnoreGuardDirection = ignoreSide
				};
				// A melee blow on a guard still rising can be a parry press (Mark 2026-11-28: the parry window is the last
				// ParryWindowSeconds of the arrow) - the rise rule is read on a contact that cannot parry.
				var justPressed = At( start + rise * 0.05, ignoreSide: true );
				var nearlyUp = At( start + rise * 0.9 );
				var earlyBlocked = _defender.TryServerResolveBlock( in justPressed, false, out _, out var earlyReason );
				var lateBlocked = _defender.TryServerResolveBlock( in nearlyUp, false, out _, out var lateReason );
				var lateMeet = MeleeGuardGeometry.TryMeetGuard( _defender, _attacker, MeleeAttackTypes.Right, start + rise * 0.9 );
				Check( "a guard still rising stops a blade that runs into it; one just pressed does not",
					_defender.IsAuthoritativeMeleeBlocking && !earlyBlocked && earlyReason == MeleeBlockRejectReason.BlockStartedAfterHit && lateBlocked,
					$"guard up {_defender.IsAuthoritativeMeleeBlocking}; 5% risen: blocked {earlyBlocked} ({earlyReason}); 90% risen: blocked {lateBlocked} ({lateReason}), "
					+ $"weapon {lateMeet.Distance:0}u from the rising guard (catch {catchUnits * 0.9f:0}u there)" );

				var window = PlayerCombat.ParryWindowSeconds;
				// The attacker is not swinging here: the arrow's end is the blade travel before the contact.
				var lead = PlayerCombat.ChamberContactLeadSeconds;
				var inWindow = At( start + lead + window * 0.5 );
				var beforeWindow = At( start + lead + window + 0.02 );
				var afterArrow = At( start + lead * 0.5 );
				var pressBlocked = _defender.TryServerResolveBlock( in inWindow, false, out var pressOutcome, out var pressReason );
				var earlyParried = _defender.TryServerResolveBlock( in beforeWindow, false, out var heldOutcome, out _ ) && heldOutcome.WasParried;
				var lateParried = _defender.TryServerResolveBlock( in afterArrow, false, out var lateOutcome, out _ ) && lateOutcome.WasParried;
				Check( "a guard pressed in the arrow's last moment covers its side at once and parries; earlier or after the arrow does not parry",
					pressBlocked && pressOutcome.WasParried && !earlyParried && !lateParried,
					$"pressed {window * 0.5:0.###} s before the arrow's end: blocked {pressBlocked} ({pressReason}), parried {pressOutcome.WasParried}; "
					+ $"{window + 0.02:0.###} s before it: parried {earlyParried}; {lead * 0.5:0.###} s after it: parried {lateParried} (window {window:0.###} s)" );

				// Bound to the sword (Mark 2026-11-25: "the blue block volume doesn't follow the path of the actual sword"):
				// every bar runs hilt -> tip (the overhead blade's fist is on the right), and on the way up the blade turns
				// about the hilt - a straight lerp of the ends shrank it to ~60 % halfway and swung it round the wrong way.
				MeleeGuardGeometry.GetGuardBar( _defender, SwingDirs.Up, out var overHilt, out var overTip );
				var bodyRight = Rotation.FromYaw( MeleeGuardGeometry.GetGuardYawDegrees( _defender ) ).Right;
				MeleeGuardGeometry.GetGuardBar( _defender, side, out var sideHilt, out var sideTip );
				MeleeGuardGeometry.GetGuardBarAt( _defender, start + rise * 0.5, out var midHilt, out var midTip, out _ );
				var midLength = (midTip - midHilt).Length;
				var upLength = (sideTip - sideHilt).Length;
				var restLength = 1f * _defender.GetPawnUnitsPerMeter();
				Check( "the guard bar turns like the sword: overhead hilt on the right, full length halfway up",
					Vector3.Dot( overHilt - overTip, bodyRight ) > 0f && midLength >= Math.Min( upLength, restLength ) - 1f,
					$"overhead hilt {Vector3.Dot( overHilt - overTip, bodyRight ):0}u right of its tip; half-risen bar {midLength:0}u "
					+ $"(rest {restLength:0}u, guard {upLength:0}u)" );
				LowerBlock();
			}
		}

		// 5c. Flank (Mark 2026-11-16: "if they do overhead or anything else, right block. because they're to my RIGHT"):
		//     an attacker off to the defender's side is blocked with that side's guard whatever the swing.
		//     Runs only while the flank zone exists: the flank angle sits inside the front arc.
		if ( _defender.MeleeBlockFlankDegrees > 0f
		     && _defender.MeleeBlockFlankDegrees + 4f < MeleeBlockResolution.GetFrontHalfArcDegrees( _defender ) )
		{
			// Halfway between the flank angle and the edge of the front arc.
			var turn = (_defender.MeleeBlockFlankDegrees + MeleeBlockResolution.GetFrontHalfArcDegrees( _defender )) * 0.5f;
			foreach ( var sign in new[] { 1f, -1f } )
			{
				await Reset( close, defenderFacesAttacker: true );
				// Guard basis turned away from the attacker: yaw grows to the left, so +turn puts the attacker on the right.
				var basisYaw = _defenderGo.WorldRotation.Angles().yaw + sign * turn;
				var want = sign > 0f ? SwingDirs.Right : SwingDirs.Left;
				_defender.TestSubmitBlockIntent( true, basisYaw, SwingDirs.Up );
				await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
				var sideR = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
				var sideL = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Left );
				var sideU = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Forward );
				var label = want == SwingDirs.Right ? "right" : "left";
				Check( $"an attacker on the {label} comes in on the {label} whatever the swing",
					sideR == want && sideL == want && sideU == want,
					$"right swing → {SwingDirs.Letter( sideR )}, left swing → {SwingDirs.Letter( sideL )}, overhead → {SwingDirs.Letter( sideU )}, want {SwingDirs.Letter( want )} "
					+ $"(attacker at {MeleeBlockResolution.ComputeIncomingAngleFromAttacker( _defender, _attackerGo.WorldPosition ):0.#}°, flank {_defender.MeleeBlockFlankDegrees:0.#}°, "
					+ $"guard up {_defender.IsAuthoritativeMeleeBlocking}, basis yaw {_defender.GetBlockCombatBasisYaw():0.#}°, sent {basisYaw:0.#}°)" );

				var hp = _defenderVitals.CurrentHealth;
				Swing( dir: SwingDirs.Up );
				await WaitSwingDone();
				// Mark 2026-11-23 ("the block hitbox on an overhead isnt where the weapon is"): the marker still calls the
				// flank side, but the overhead guard's blade is level over the head, in the chop's way - it stops it.
				// (Until then this case held "an overhead guard does not stop an overhead from the flank".)
				Check( $"an overhead guard over the head stops an overhead from the {label} (the blade is in its way)",
					_attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.51f,
					$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP, "
					+ $"overhead bar to the chop {MeleeGuardGeometry.ClosestCrossingDistance( _defender, SwingDirs.Up, _attacker, MeleeAttackTypes.Forward ):0}u" );
				LowerBlock();

				await Reset( close, defenderFacesAttacker: true );
				_defender.TestSubmitBlockIntent( true, basisYaw, want );
				await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
				hp = _defenderVitals.CurrentHealth;
				Swing( dir: SwingDirs.Up );
				await WaitSwingDone();
				Check( $"the {label} guard stops an overhead from the {label}",
					_attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.51f,
					$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );
				LowerBlock();
			}
		}

		// 5b. Long guard (Mark 2026-11-16: "Holding block shouldn't eat stamina btw, that costs nothing unless you actually
		//     block"): a held guard costs nothing however long and whatever side it is moved to; blocking a blow lowers it,
		//     taking a hit breaks it; a fresh press raises it again; no regen while it is up.
		await Reset( close, defenderFacesAttacker: true );
		{
			const float hold = 3f;
			var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			var other = incoming == SwingDirs.Left ? SwingDirs.Right : SwingDirs.Left;
			var upAt = Time.NowDouble;
			RaiseBlock( incoming );
			await Task.Frame();
			var st = _defenderVitals.CurrentStamina;
			await WaitUntil( () => Time.NowDouble - upAt >= hold * 0.4f, hold + 1f );
			RaiseBlock( SwingDirs.Up );
			await WaitUntil( () => Time.NowDouble - upAt >= hold * 0.7f, hold + 1f );
			RaiseBlock( other );
			await WaitUntil( () => Time.NowDouble - upAt >= hold, hold + 1f );
			RaiseBlock( incoming );
			var drained = st - _defenderVitals.CurrentStamina;
			Check( "a held guard costs no stamina, however long, side swaps included", MathF.Abs( drained ) <= 0.3f,
				$"stamina moved {drained:0.##} over {Time.NowDouble - upAt:0.##} s of guard" );

			await Task.DelaySeconds( _defender.BlockSwitchSeconds + 0.05f );
			// LastMeleeHitResult still holds an earlier round's block: wait for this swing to bounce off (it ends on contact).
			var hpBefore = _defenderVitals.CurrentHealth;
			var longSwungAt = Time.NowDouble;
			Swing( dir: SwingDirs.Right );
			await Task.Frame();
			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			await Task.Frame();
			Check( "blocking a blow lowers the guard",
				_attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( hpBefore - _defenderVitals.CurrentHealth ) < 0.51f
				&& _defender.TestGuardRecoveryStartedAt >= longSwungAt,
				$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, guard lowered {_defender.TestGuardRecoveryStartedAt >= longSwungAt}" );

			// Let go and press again: a fresh guard, and no regen while it is up.
			LowerBlock();
			await Task.Frame();
			var repressAt = Time.NowDouble;
			RaiseBlock( incoming );
			// The press lands inside the blocked blow's guard recovery: the guard comes up when that ends.
			await WaitUntil( () => _defender.IsAuthoritativeMeleeBlocking, 2f );
			repressAt = Time.NowDouble;
			st = _defenderVitals.CurrentStamina;
			await WaitUntil( () => Time.NowDouble - repressAt >= 1.5f, 2.5f );
			var spentAfterRepress = st - _defenderVitals.CurrentStamina;
			Check( "a fresh press raises the guard again, for free", _defender.IsAuthoritativeMeleeBlocking && spentAfterRepress <= 0.3f,
				$"guard up {_defender.IsAuthoritativeMeleeBlocking}, spent {spentAfterRepress:0.##} in 1.5 s" );
			// Mark 2026-11-16: "Raised guard blocks regen" - a held guard costs nothing and gives nothing back.
			Check( "a raised guard does not regenerate stamina", spentAfterRepress >= -0.3f,
				$"stamina rose {-spentAfterRepress:0.##} in 1.5 s with the guard up" );

			_defenderVitals.ApplyDamageAfterArmor( 5f, _attacker );
			Check( "taking a hit breaks the guard", !_defender.IsAuthoritativeMeleeBlocking, "the guard is still up after the hit" );
			LowerBlock();
			// Spend some first: blocks have had no regen delay since 2026-12-14, so the bar is often full again by now
			// and a full bar cannot rise.
			var regenDrainFrom = _defenderVitals.CurrentStamina;
			var regenDrained = VitalsAuthority.Instance?.TryApplyDeltas( _defenderGo, 0f, -30f, _defenderVitals, regenDelaySeconds: 0f );
			var regenDrainTo = _defenderVitals.CurrentStamina;
			await Task.Frame();
			st = _defenderVitals.CurrentStamina;
			await Task.DelaySeconds( 1.5f );
			Check( "stamina regenerates once the guard is down", _defenderVitals.CurrentStamina > st + 1f,
				$"stamina {st:0.##} -> {_defenderVitals.CurrentStamina:0.##} in 1.5 s with the guard down; "
				+ $"the -30 drain returned {(regenDrained?.ToString() ?? "no authority")} ({regenDrainFrom:0.##} -> {regenDrainTo:0.##} of {_defenderVitals.CurrentStaminaMax:0.##}), "
				+ $"infinite {_defenderVitals.InfiniteStamina}, test drain {_defenderVitals.DrainStaminaForTests}" );
			await WaitSwingDone();
		}

		// 6a. Charged light (Mark 2026-11-28): held past the light windup but let go before the heavy windup → strikes on
		//     the release as a light (light stamina, light stun rules), its damage sliding with the hold; a light held
		//     right up to the heavy windup deals the charged-light share of a heavy, never the heavy itself.
		{
			var maxScale = _attacker.LightChargeDamageScale( 1f );
			var wantMax = t.HeavyDamageMultiplier * _attacker.LightChargeMaxShareOfHeavy;
			Check( "a fully charged light deals the charged-light share of a heavy",
				MathF.Abs( maxScale - MathF.Max( 1f, wantMax ) ) < 1e-3f && maxScale < t.HeavyDamageMultiplier
				&& MathF.Abs( _attacker.LightChargeDamageScale( 0f ) - 1f ) < 1e-3f,
				$"scale at full charge x{maxScale:0.###}, want x{wantMax:0.###} (heavy x{t.HeavyDamageMultiplier:0.##}); at no charge x{_attacker.LightChargeDamageScale( 0f ):0.###}" );
		}

		if ( t.HeavyWindupSeconds - t.WindupSeconds >= 0.15f )
		{
			await Reset( close, defenderFacesAttacker: true );
			var hp = _defenderVitals.CurrentHealth;
			var st = _attackerVitals.CurrentStamina;
			var startedAt = Time.NowDouble;
			Swing( heavy: true );
			var letGoAt = (t.WindupSeconds + t.HeavyWindupSeconds) * 0.5f;
			await WaitUntil( () => Time.NowDouble - startedAt >= letGoAt, 3f );
			Check( "a light held past its windup hangs, not yet a heavy (no damage while held)",
				_attacker.TestSwingCharging && !_attacker.TestSwingIsHeavy && _attacker.TestSwingPhase == MeleeSwingPhase.Windup
				&& MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f,
				$"charging {_attacker.TestSwingCharging}, heavy {_attacker.TestSwingIsHeavy}, phase {_attacker.TestSwingPhase}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP {Time.NowDouble - startedAt:0.###} s after the click" );
			var releasedAt = Time.NowDouble;
			var held01 = Math.Clamp( (float)(releasedAt - startedAt - t.WindupSeconds) / (t.HeavyWindupSeconds - t.WindupSeconds), 0f, 1f );
			ReleaseHeavy();
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f, 2f );
			var strikeDelay = (float)(Time.NowDouble - releasedAt);
			var stSpent = st - _attackerVitals.CurrentStamina;
			Check( "a charged light strikes on release", strikeDelay <= t.ActiveSeconds + slack,
				$"first damage {strikeDelay:0.###} s after the release (release {t.ActiveSeconds} s)" );
			Check( "a charged light is a light (light stamina)", !_attacker.TestSwingIsHeavy && MathF.Abs( stSpent - t.StaminaCost ) < 0.75f,
				$"heavy {_attacker.TestSwingIsHeavy}, spent {stSpent:0.##}, want {t.StaminaCost:0.##}" );
			await WaitSwingDone();
			var dealt = hp - _defenderVitals.CurrentHealth;
			var scale = _attacker.LastLightChargeScale;
			var want = _attacker.GetMeleeDamage( chargeScale: scale );
			var wantScale = _attacker.LightChargeDamageScale( held01 );
			Check( "a charged light's damage slides with the hold",
				MathF.Abs( dealt - want ) < 0.51f && MathF.Abs( scale - wantScale ) < 0.03f
				&& dealt >= light - 0.01f && dealt < _attacker.GetMeleeDamage( isHeavy: true ) - 0.01f,
				$"dealt {dealt:0.##} at x{scale:0.###} (want {want:0.##}; the hold was {held01:0.##} of the way = x{wantScale:0.###}); light {light:0.##}, heavy {_attacker.GetMeleeDamage( isHeavy: true ):0.##}" );
		}

		// 6. Heavy: held to the heavy windup → hangs while held, strikes on release, x class damage, heavy stamina;
		//    held on it never strikes by itself (Mark 2026-11-16) and the hold drains stamina past the drain point.
		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			var st = _attackerVitals.CurrentStamina;
			var startedAt = Time.NowDouble;
			var res = Swing( heavy: true );
			Check( "heavy swing accepted", res.Accepted && _attacker.ServerHasActiveMeleeAttackAction,
				$"code {res.DebugCode}: {res.DebugDetail}, running {_attacker.ServerHasActiveMeleeAttackAction}, stamina {_attackerVitals.CurrentStamina:0.#}" );
			var holdUntil = MathF.Min( t.HeavyWindupSeconds + 0.03f, _attacker.HeavyHoldDrainAfterSeconds );
			await WaitUntil( () => Time.NowDouble - startedAt >= holdUntil, 3f );
			var heldWindup = _attacker.TestSwingWindupSeconds;
			Check( "a held heavy hangs past the heavy windup (no damage while held)",
				MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f && _attacker.TestSwingPhase == MeleeSwingPhase.Windup,
				$"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP, phase {_attacker.TestSwingPhase}, {Time.NowDouble - startedAt:0.###} s after the click" );
			var releasedAt = Time.NowDouble;
			ReleaseHeavy();
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f, 2f );
			var strikeDelay = (float)(Time.NowDouble - releasedAt);
			// Read the cost as the heavy lands: the recovery that follows is long enough for stamina regen to start.
			var stSpent = st - _attackerVitals.CurrentStamina;
			Check( "heavy strikes on release", strikeDelay <= t.HeavyActiveSeconds + slack,
				$"first damage {strikeDelay:0.###} s after the release (release {t.HeavyActiveSeconds} s)" );
			Check( "a heavy hit stuns for the heavy stun", _defender.IsHitReactionActive, "victim not stunned by the heavy" );
			await WaitSwingDone();
			var dealt = hp - _defenderVitals.CurrentHealth;
			var want = _attacker.GetMeleeDamage( isHeavy: true );
			Check( "heavy deals class heavy damage", MathF.Abs( dealt - want ) < 0.51f && want > light + 0.5f,
				$"dealt {dealt:0.##}, want {want:0.##} (light {light:0.##}); windup {heldWindup:0.###} s at the hold check" );
			Check( "heavy spends heavy stamina in total", MathF.Abs( stSpent - t.StaminaHeavyCost ) < 0.75f,
				$"spent {stSpent:0.##}, want {t.StaminaHeavyCost:0.##}" );
		}

		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			var st = _attackerVitals.CurrentStamina;
			var startedAt = Time.NowDouble;
			Swing( heavy: true );
			var holdFor = MathF.Max( 2f, t.HeavyWindupSeconds + 1.2f );
			await WaitUntil( () => Time.NowDouble - startedAt >= holdFor, holdFor + 1f );
			var heldFor = (float)(Time.NowDouble - startedAt);
			Check( "a held heavy never strikes by itself", _attacker.TestSwingHeavyHolding && _attacker.TestSwingPhase == MeleeSwingPhase.Windup,
				$"phase {_attacker.TestSwingPhase}, heavy holding {_attacker.TestSwingHeavyHolding} {heldFor:0.###} s after the click" );
			var drain = MathF.Max( 0f, heldFor - _attacker.HeavyHoldDrainAfterSeconds ) * _attacker.HeavyHoldDrainPerSecond;
			var stSpent = st - _attackerVitals.CurrentStamina;
			Check( "holding a heavy past the drain point drains stamina", MathF.Abs( stSpent - (t.StaminaHeavyCost + drain) ) < 1.01f,
				$"spent {stSpent:0.##}, want {t.StaminaHeavyCost + drain:0.##}" );
			ReleaseHeavy();
			await WaitSwingDone();
		}

		// 6b. Heavy morph (Mark 2026-11-16): a tapped light cannot be morphed; a held heavy moved from the right to the
		//     overhead strikes from overhead (the overhead guard stops it), never sooner than the morph settle.
		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			var seq = (ushort)(_intentSequence + 1);
			Swing( dir: SwingDirs.Right );
			Check( "a tapped light cannot be morphed",
				!_attacker.HostTryHeavyMorph( seq, SwingDirs.Up ) && _attacker.TestSwingAttackType == MeleeAttackTypes.Right,
				$"attack type {MeleeAttackTypes.Label( _attacker.TestSwingAttackType )}" );
			await WaitSwingDone();
		}

		await Reset( close, defenderFacesAttacker: true );
		{
			RaiseBlock( SwingDirs.Up );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var hp = _defenderVitals.CurrentHealth;
			var seq = (ushort)(_intentSequence + 1);
			var startedAt = Time.NowDouble;
			Swing( heavy: true, dir: SwingDirs.Right );
			await WaitUntil( () => Time.NowDouble - startedAt >= t.HeavyWindupSeconds + 0.1f, 3f );
			var overhead = _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Up );
			var morphedAt = Time.NowDouble;
			var morphed = _attacker.HostTryHeavyMorph( seq, SwingDirs.Up );
			Check( "a held heavy morphs to the new side", morphed && _attacker.TestSwingAttackType == overhead && _attacker.TestSwingHeavyHolding,
				$"morph {morphed}, attack type {MeleeAttackTypes.Label( _attacker.TestSwingAttackType )}, holding {_attacker.TestSwingHeavyHolding}" );
			ReleaseHeavy();
			await WaitUntil( () => _attacker.TestSwingPhase != MeleeSwingPhase.Windup, 2f );
			var struckAfter = (float)(Time.NowDouble - morphedAt);
			Check( "a morphed heavy strikes once the weapon settled", struckAfter >= _attacker.HeavyMorphSettleSeconds - 0.02f,
				$"released {struckAfter:0.###} s after the side change, settle {_attacker.HeavyMorphSettleSeconds:0.###} s" );
			// Mark 2026-11-17: let go before the re-arm, it goes as a light.
			Check( "a morph let go before the re-arm strikes as a light", !_attacker.TestSwingIsHeavy,
				$"heavy {_attacker.TestSwingIsHeavy} {struckAfter:0.###} s after the side change, re-arm {_attacker.HeavyMorphRearmSeconds:0.###} s" );
			await WaitUntil( () => _attacker.LastMeleeHitResult.WasBlocked || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			Check( "the guard on the morphed side blocks it",
				_attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.51f,
				$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP (overhead guard)" );
			await WaitSwingDone();
			LowerBlock();
		}

		// Held past the re-arm after the side change, the morphed swing is a heavy again and lands heavy damage.
		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			var seq = (ushort)(_intentSequence + 1);
			var startedAt = Time.NowDouble;
			Swing( heavy: true, dir: SwingDirs.Right );
			await WaitUntil( () => Time.NowDouble - startedAt >= t.HeavyWindupSeconds + 0.1f, 3f );
			var overhead = _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Up );
			var morphed = _attacker.HostTryHeavyMorph( seq, SwingDirs.Up );
			var morphedAt = Time.NowDouble;
			await WaitUntil( () => Time.NowDouble - morphedAt >= _attacker.HeavyMorphRearmSeconds + 0.05f, 2f );
			ReleaseHeavy();
			await WaitUntil( () => _attacker.TestSwingPhase != MeleeSwingPhase.Windup, 2f );
			Check( "a morph held past the re-arm strikes as a heavy", morphed && _attacker.TestSwingIsHeavy && _attacker.TestSwingAttackType == overhead,
				$"morph {morphed}, heavy {_attacker.TestSwingIsHeavy}, type {MeleeAttackTypes.Label( _attacker.TestSwingAttackType )}" );
			await WaitSwingDone();
			var dealt = hp - _defenderVitals.CurrentHealth;
			var want = _attacker.GetMeleeDamage( isHeavy: true );
			Check( "the re-armed morph deals heavy damage", MathF.Abs( dealt - want ) < 0.51f,
				$"dealt {dealt:0.##}, want {want:0.##}" );
		}

		// 7. A blocked heavy costs the heavy block row, lowers the held guard for Guard recovery after a block (it rises again by itself)
		//    and stuns the blocker (attacks locked) longer than the attacker's blocked recovery.
		await Reset( close, defenderFacesAttacker: true );
		{
			var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			RaiseBlock( incoming );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var hp = _defenderVitals.CurrentHealth;
			var st = _defenderVitals.CurrentStamina;
			var startedAt = Time.NowDouble;
			Swing( heavy: true );
			await WaitUntil( () => Time.NowDouble - startedAt >= t.HeavyWindupSeconds + 0.02f, 2f );
			ReleaseHeavy();
			await WaitUntil( () => _attacker.LastMeleeHitResult.WasBlocked || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var endedAt = Time.NowDouble;
			Check( "the correct guard blocks a heavy", _attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.51f,
				$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );
			Check( "a blocked heavy stuns the blocker and lowers the guard",
				_defender.IsAttackLocked && !_defender.IsAuthoritativeMeleeBlocking,
				$"defender attack-locked {_defender.IsAttackLocked}, still blocking {_defender.IsAuthoritativeMeleeBlocking}" );
			var heavyRecoveryFrom = _defender.TestGuardRecoveryStartedAt;
			var heavyRecoveryUntil = _defender.GuardRecoveryUntilSandbox;
			Check( "a blocked heavy lowers the guard for the guard recovery time",
				MathF.Abs( (float)(heavyRecoveryUntil - heavyRecoveryFrom) - _defender.GuardRecoveryAfterBlockSecondsOrDefault ) < 1e-3f,
				$"guard recovery {heavyRecoveryUntil - heavyRecoveryFrom:0.###} s, want {_defender.GuardRecoveryAfterBlockSecondsOrDefault:0.###} s" );
			var heavyRow = MeleeBlockOutcomeCatalog.Resolve( heavy: true );
			var lightRow = MeleeBlockOutcomeCatalog.Resolve();
			Check( "a blocked heavy costs the heavy block row (more than a light)",
				MathF.Abs( st - _defenderVitals.CurrentStamina - heavyRow.StaminaCost ) < 1.01f && heavyRow.StaminaCost > lightRow.StaminaCost,
				$"spent {st - _defenderVitals.CurrentStamina:0.##}, want {heavyRow.StaminaCost} (light block {lightRow.StaminaCost})" );
			await WaitUntil( () => !_attacker.IsCombatActionLocked, 2f );
			Check( "the heavy attacker is free before the blocker (keeps the initiative)", _defender.IsAttackLocked,
				$"attacker free {Time.NowDouble - endedAt:0.###} s after contact, blocker already free" );
			// Block still held all along (Mark 2026-11-25, P9): mid-recovery the guard stops nothing, pressed again or not.
			RaiseBlock( incoming );
			Check( "a held guard stays down through its recovery",
				Time.NowDouble >= heavyRecoveryUntil || !_defender.IsAuthoritativeMeleeBlocking,
				$"guard up {Time.NowDouble - heavyRecoveryFrom:0.###} s into a {heavyRecoveryUntil - heavyRecoveryFrom:0.###} s recovery" );
			await WaitUntil( () => !_defender.IsAttackLocked, 2f );
			Check( "the block stun lasts the class time", Time.NowDouble - endedAt <= t.HeavyBlockStunSeconds + slack,
				$"blocker locked {Time.NowDouble - endedAt:0.###} s, want ≤ {t.HeavyBlockStunSeconds:0.###} s" );
			await WaitUntil( () => _defender.IsAuthoritativeMeleeBlocking && Time.NowDouble >= _defender.ServerBlockActiveFromSandbox, 1f );
			Check( "the held guard rises again and covers once the block stun ends",
				_defender.IsAuthoritativeMeleeBlocking && Time.NowDouble >= _defender.ServerBlockActiveFromSandbox
				&& _defender.ServerBlockStartedAtSandbox >= heavyRecoveryUntil - 1e-3
				&& _defender.ServerBlockStartedAtSandbox <= heavyRecoveryUntil + slack,
				$"guard up {_defender.IsAuthoritativeMeleeBlocking}, rose {_defender.ServerBlockStartedAtSandbox - heavyRecoveryUntil:0.###} s after the recovery ended" );
			LowerBlock();
		}

		await WristBladeCases( close, slack );
		await StaggerCases( close, slack );

		// 8. A stun interrupts the victim's swing: the attacker's hit lands during the defender's windup.
		await Reset( close, defenderFacesAttacker: true );
		{
			var attackerHp = _attackerVitals.CurrentHealth;
			var defenderHp = _defenderVitals.CurrentHealth;
			Swing();
			var startedAt = Time.NowDouble;
			// The defender clicks so its release would come well after the attacker's blade lands.
			await WaitUntil( () => Time.NowDouble - startedAt >= Math.Max( 0.0, contactDelay - t.WindupSeconds * 0.5 ), 2f );
			Swing( _defender, _defenderGo );
			await WaitUntil( () => _defenderVitals.CurrentHealth < defenderHp - 0.01f, 2f );
			Check( "a hit interrupts the victim's windup", !_defender.ServerHasActiveMeleeAttackAction,
				$"defender's swing still running (phase {_defender.TestSwingPhase})" );
			await Task.DelaySeconds( t.WindupSeconds + t.ActiveSeconds );
			Check( "the interrupted swing never lands", MathF.Abs( attackerHp - _attackerVitals.CurrentHealth ) < 0.01f,
				$"attacker lost {attackerHp - _attackerVitals.CurrentHealth:0.##} HP" );
			await WaitSwingDone();
		}

		// 9. Hard-stun protection: a second hard stun inside the window does not stun.
		await Reset( close, defenderFacesAttacker: true );
		{
			var first = _defender.HostTryStun( t.HeavyHitStunSeconds, hard: true );
			var second = _defender.HostTryStun( t.HeavyHitStunSeconds, hard: true );
			var light2 = _defender.HostTryStun( t.HitStunSeconds, hard: false );
			Check( "repeated hard stuns are protected", first && !second && light2,
				$"first {first}, second {second} (want false inside {_defender.HardStunProtectionSeconds} s), light {light2}" );
		}

		// 9b. Light stun protection (a small weapon's class row, Mark 2026-12-03): a light stun inside the striking weapon's
		//     window does not stun again; a weapon with no window always stuns.
		{
			var first = _defender.HostTryStun( t.HitStunSeconds, hard: false );
			var inside = _defender.HostTryStun( t.HitStunSeconds, hard: false, lightProtectionSeconds: 1f );
			var noWindow = _defender.HostTryStun( t.HitStunSeconds, hard: false );
			await Task.DelaySeconds( 0.25f );
			var after = _defender.HostTryStun( t.HitStunSeconds, hard: false, lightProtectionSeconds: 0.2f );
			Check( "repeated light stuns from a small weapon are protected", first && !inside && noWindow && after,
				$"first {first}, second inside a 1 s window {inside} (want false), a weapon with no window {noWindow}, 0.25 s later against a 0.2 s window {after}" );
			_defender.TestResetExchange();
		}

		// 9c. Directional windups (Mark 2026-12-03): each side winds up the class windup x the row's scale for that side,
		//     and its heavy windup scales the same way.
		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			var note = "";
			var ok = true;
			foreach ( var d in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
			{
				var res = Swing( dir: d );
				var want = t.WindupSeconds * SideScale( d );
				var got = _attacker.TestSwingWindupSeconds;
				ok &= res.Accepted && MathF.Abs( got - want ) < 1e-3f && MathF.Abs( _attacker.SwingDirectionScale - SideScale( d ) ) < 1e-4f;
				note += $" {SwingDirs.Letter( d )} {got:0.###} s (want {t.WindupSeconds:0.###} x{SideScale( d ):0.##} = {want:0.###})";
				_attacker.ServerCancelMeleeAttack();
				await Task.Frame();
				_attacker.TestResetExchange();
				await Task.Frame();
			}

			Check( "each side winds up the class windup x its scale", ok, note.Trim() );
		}

		// 10. Chamber: the defender's own swing releases as the blade arrives and mirrors the attack (Mark 2026-11-16:
		//     "Overhead to overhead then left attack vs right and right attack vs left").
		Check( "a chamber mirrors the attack",
			MeleeAttackTypes.Mirror( MeleeAttackTypes.Forward ) == MeleeAttackTypes.Forward
			&& MeleeAttackTypes.Mirror( MeleeAttackTypes.Left ) == MeleeAttackTypes.Right
			&& MeleeAttackTypes.Mirror( MeleeAttackTypes.Right ) == MeleeAttackTypes.Left,
			"overhead must meet overhead, left must meet right, right must meet left" );
		await Reset( close, defenderFacesAttacker: true );
		{
			var chamberDir = DirForAttackType( _defender, MeleeAttackTypes.Mirror( _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Right ) ) );

			var attackerHp = _attackerVitals.CurrentHealth;
			var defenderHp = _defenderVitals.CurrentHealth;
			var chamberSparksBefore = _defender.TestSparkCount;
			Swing( dir: SwingDirs.Right );
			var startedAt = Time.NowDouble;
			await WaitUntil( () => Time.NowDouble - startedAt >= contactDelay - t.WindupSeconds, 2f );
			Swing( _defender, _defenderGo, dir: chamberDir );
			await WaitUntil( () => _attacker.LastMeleeHitResult.WasBlocked || _defenderVitals.CurrentHealth < defenderHp - 0.01f
			                       || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			Check( "a timed mirrored swing chambers", _attacker.LastMeleeHitResult.WasChambered,
				$"chambered {_attacker.LastMeleeHitResult.WasChambered}, defender lost {defenderHp - _defenderVitals.CurrentHealth:0.##} HP "
				+ $"(attack R, chamber swing {SwingDirs.Letter( chamberDir )})" );
			Check( "a chamber costs the defender nothing", MathF.Abs( defenderHp - _defenderVitals.CurrentHealth ) < 0.01f && !_defender.IsHitReactionActive,
				$"defender lost {defenderHp - _defenderVitals.CurrentHealth:0.##} HP, stunned {_defender.IsHitReactionActive}" );
			Check( "a chamber throws chamber sparks",
				_attacker.LastMeleeHitResult.WasChambered && _defender.TestSparkCount > chamberSparksBefore
				&& _defender.TestLastSparkKind == CombatSparkKind.Chamber,
				$"chambered {_attacker.LastMeleeHitResult.WasChambered}, sparks {_defender.TestSparkCount - chamberSparksBefore} new, last {_defender.TestLastSparkKind}" );
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 2f );
			Check( "the chambering swing lands on the locked-out attacker", attackerHp - _attackerVitals.CurrentHealth > 0.5f,
				$"attacker lost {attackerHp - _attackerVitals.CurrentHealth:0.##} HP" );
			await WaitSwingDone();
		}

		// 10b. Held chamber (Mark 2026-11-18: "if were holding left click when the matching attack is coming ... it should
		//      block the hit and then swing the sword after ... its kinda 2 phases"): the defender holds the mirrored swing
		//      (never lets go); the blow is stopped while that swing is still cocked, and only then does it strike.
		await Reset( close, defenderFacesAttacker: true );
		{
			var chamberDir = DirForAttackType( _defender, MeleeAttackTypes.Mirror( _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Right ) ) );
			var attackerHp = _attackerVitals.CurrentHealth;
			var defenderHp = _defenderVitals.CurrentHealth;
			Swing( _defender, _defenderGo, heavy: true, dir: chamberDir );
			Swing( dir: SwingDirs.Right );
			var previousHit = _attacker.LastMeleeHitResult;
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var phaseAtChamber = _defender.TestSwingPhase;
			var attackerHpAtChamber = _attackerVitals.CurrentHealth;
			Check( "a held mirrored swing chambers the blow before it strikes",
				_attacker.LastMeleeHitResult.WasChambered && MathF.Abs( defenderHp - _defenderVitals.CurrentHealth ) < 0.01f
				&& phaseAtChamber == MeleeSwingPhase.Windup && MathF.Abs( attackerHp - attackerHpAtChamber ) < 0.01f,
				$"chambered {_attacker.LastMeleeHitResult.WasChambered}, defender lost {defenderHp - _defenderVitals.CurrentHealth:0.##} HP, "
				+ $"defender swing phase at the chamber {phaseAtChamber}, attacker had lost {attackerHp - attackerHpAtChamber:0.##} HP by then" );
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
			Check( "the held swing strikes after its chamber, still held", attackerHp - _attackerVitals.CurrentHealth > 0.5f,
				$"attacker lost {attackerHp - _attackerVitals.CurrentHealth:0.##} HP after the chamber" );
			await WaitSwingDone();
		}

		// The same timing with a swing that does not mirror (right vs right): no chamber.
		await Reset( close, defenderFacesAttacker: true );
		{
			var sameDir = DirForAttackType( _defender, _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Right ) );
			Swing( dir: SwingDirs.Right );
			var startedAt = Time.NowDouble;
			await WaitUntil( () => Time.NowDouble - startedAt >= contactDelay - t.WindupSeconds, 2f );
			Swing( _defender, _defenderGo, dir: sameDir );
			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			Check( "a timed swing that does not mirror does not chamber", !_attacker.LastMeleeHitResult.WasChambered,
				$"chambered with {SwingDirs.Letter( sameDir )} against R" );
			await WaitSwingDone();
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 2f );
		}

		await Reset( close, defenderFacesAttacker: true );
		{
			var defenderHp = _defenderVitals.CurrentHealth;
			Swing( dir: SwingDirs.Right );
			var startedAt = Time.NowDouble;
			// Far too early: the defender's release is over long before the blade arrives — no chamber.
			Swing( _defender, _defenderGo, dir: SwingDirs.Up );
			await WaitUntil( () => _defenderVitals.CurrentHealth < defenderHp - 0.01f || Time.NowDouble - startedAt > contactDelay + 0.3, 2f );
			Check( "a mistimed swing does not chamber", !_attacker.LastMeleeHitResult.WasChambered,
				"chambered with the defender's release long over" );
			await WaitSwingDone();
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 2f );
		}

		// 10c. Chamber window (Mark 2026-11-25: "If the player hits attack in the mirrored direction of the incoming attack
		//      during that blue window then it should block the incoming attack and automatically start attacking with the
		//      chambered blow ... we still need to give them window to block it"). A mirrored TAP inside the window, still
		//      winding up when the blade lands, chambers it; the tapped swing strikes only once the attacker can guard.
		{
			var mirrorDir = DirForAttackType( _defender, MeleeAttackTypes.Mirror( _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Right ) ) );
			var mirrorType = _defender.ResolveAttackTypeFromCursorDir( mirrorDir );
			var windowMid = (PlayerCombat.ChamberWindowOpenSeconds + PlayerCombat.ChamberWindowCloseSeconds) * 0.5;

			// The marker's predicted contact matches the blade, so the blue window sits where the host's rule does.
			await Reset( close, defenderFacesAttacker: true );
			{
				var defenderHp = _defenderVitals.CurrentHealth;
				var startedAt = Time.NowDouble;
				Swing( dir: SwingDirs.Right );
				await Task.Frame();
				var predicted = _defender.TestPredictedIncomingContactAt( _attackerGo, _attacker.TestSwingAttackType );
				await WaitUntil( () => _defenderVitals.CurrentHealth < defenderHp - 0.01f, 2f );
				var landed = Time.NowDouble;
				Check( "the marker predicts when the blade lands", !double.IsNaN( predicted ) && Math.Abs( landed - predicted ) < 0.06,
					$"predicted {predicted - startedAt:0.###} s after the click, landed {landed - startedAt:0.###} s" );
				await WaitSwingDone();
				await WaitUntil( () => !_defender.IsHitReactionActive, 2f );
			}

			// A tap in the middle of the window chambers the blow and becomes the chambered blow.
			await Reset( close, defenderFacesAttacker: true );
			{
				var attackerHp = _attackerVitals.CurrentHealth;
				var defenderHp = _defenderVitals.CurrentHealth;
				var previousHit = _attacker.LastMeleeHitResult;
				var previousBlow = _defender.LastMeleeHitResult;
				Swing( dir: SwingDirs.Right );
				var startedAt = Time.NowDouble;
				await WaitUntil( () => Time.NowDouble - startedAt >= contactDelay - windowMid, 2f );
				Swing( _defender, _defenderGo, dir: mirrorDir );
				await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || _defenderVitals.CurrentHealth < defenderHp - 0.01f
				                       || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
				var chamberedAt = Time.NowDouble;
				var phaseAtChamber = _defender.TestSwingPhase;
				Check( "a mirrored tap in the chamber window chambers the blow",
					_attacker.LastMeleeHitResult.WasChambered && MathF.Abs( defenderHp - _defenderVitals.CurrentHealth ) < 0.01f
					&& phaseAtChamber == MeleeSwingPhase.Windup,
					$"chambered {_attacker.LastMeleeHitResult.WasChambered}, defender lost {defenderHp - _defenderVitals.CurrentHealth:0.##} HP, "
					+ $"tap {windowMid:0.###} s before the {contactDelay:0.###} s contact, defender swing {phaseAtChamber} at the chamber" );

				// The chambered blow releases after the delay: a riposte's pace, and late enough that the attacker - locked out
				// for its blocked recovery - has the react time once its guard could stand.
				var delay = _defender.ChamberStrikeDelaySeconds( _attacker );
				var at = _attacker.GetMeleeWeaponTimings();
				var reactLeft = delay + PlayerCombat.ChamberContactLeadSeconds - at.RecoveryBlockedSeconds - _attacker.BlockActivationSeconds;
				Check( "the chambered blow leaves the attacker time to guard",
					reactLeft >= PlayerCombat.ChamberCounterReactSeconds - 1e-3f
					&& delay >= _defender.LightBlockReactionSeconds + _defender.GetMeleeWeaponTimings().RiposteWindupSeconds - 1e-3f,
					$"delay {delay:0.###} s, attacker free after {at.RecoveryBlockedSeconds:0.###} s + {_attacker.BlockActivationSeconds:0.###} s guard rise -> "
					+ $"{reactLeft:0.###} s to react (want >= {PlayerCombat.ChamberCounterReactSeconds} s)" );

				await WaitUntil( () => _defender.TestSwingPhase != MeleeSwingPhase.Windup, 2f );
				var releasedAfter = Time.NowDouble - chamberedAt;
				// Never sooner than the delay (the rule); later only by a frame stall of the editor (tolerance 0.25 s).
				Check( "the chambered blow strikes after the chamber delay",
					releasedAfter >= delay - 0.03 && releasedAfter < delay + 0.25 && MathF.Abs( attackerHp - _attackerVitals.CurrentHealth ) < 0.01f,
					$"released {releasedAfter:0.###} s after the chamber, want {delay:0.###} s; attacker lost {attackerHp - _attackerVitals.CurrentHealth:0.##} HP before it" );
				await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
				Check( "the chambered blow lands on an attacker that does not guard",
					!_defender.LastMeleeHitResult.Equals( previousBlow ) && attackerHp - _attackerVitals.CurrentHealth > 0.5f,
					$"attacker lost {attackerHp - _attackerVitals.CurrentHealth:0.##} HP" );
				await WaitSwingDone();
				await WaitUntil( () => !_attacker.IsHitReactionActive, 2f );
			}

			// The chambered attacker raises its guard a human reaction after it is free: the chambered blow is blocked.
			await Reset( close, defenderFacesAttacker: true );
			{
				var attackerHp = _attackerVitals.CurrentHealth;
				var previousHit = _attacker.LastMeleeHitResult;
				var previousBlow = _defender.LastMeleeHitResult;
				Swing( dir: SwingDirs.Right );
				var startedAt = Time.NowDouble;
				await WaitUntil( () => Time.NowDouble - startedAt >= contactDelay - windowMid, 2f );
				Swing( _defender, _defenderGo, dir: mirrorDir );
				await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
				var chambered = _attacker.LastMeleeHitResult.WasChambered;
				await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction && !_attacker.IsCombatActionLocked, 2f );
				var reaction = PlayerCombat.ChamberCounterReactSeconds * 0.6f;
				await Task.DelaySeconds( reaction );
				_attacker.TestSubmitBlockIntent( true, _attackerGo.WorldRotation.Angles().yaw,
					MeleeBlockResolution.ResolveIncomingSide( _attacker, _defenderGo, mirrorType ) );
				await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
				Check( "the chambered attacker can block the chambered blow",
					chambered && !_defender.LastMeleeHitResult.Equals( previousBlow ) && _defender.LastMeleeHitResult.WasBlocked
					&& attackerHp - _attackerVitals.CurrentHealth < 0.51f,
					$"chambered {chambered}, blow blocked {_defender.LastMeleeHitResult.WasBlocked}, attacker lost {attackerHp - _attackerVitals.CurrentHealth:0.##} HP "
					+ $"(guard raised {reaction:0.###} s after it was free)" );
				_attacker.TestSubmitBlockIntent( false, _attackerGo.WorldRotation.Angles().yaw );
				await WaitUntil( () => !_attacker.IsCombatActionLocked && !_defender.IsCombatActionLocked, 2f );
			}

			// A mirrored tap before the window opens is still winding up when the blade lands: no chamber, the defender is hit.
			// The gap between the two chamber rules is ~65 ms wide, so a slow frame can carry the tap out of it: a try whose
			// measured tap-to-hit time left the gap is not judged and the case runs again (up to three tries).
			for ( var attempt = 0; attempt < 3; attempt++ )
			{
				await Reset( close, defenderFacesAttacker: true );
				var defenderHp = _defenderVitals.CurrentHealth;
				var previousHit = _attacker.LastMeleeHitResult;
				Swing( dir: SwingDirs.Right );
				var startedAt = Time.NowDouble;
				// The tap sits in the gap between the two chamber rules: earlier than the window, later than a tap whose
				// release would meet the contact (the timed chamber: the mirrored side's windup - the tolerance). Aimed at the
				// middle of the gap, plus the ~0.02 s the hit lands before the predicted contact (the body's hull is met
				// before its centre line).
				var timedEdge = t.WindupSeconds * SideScale( mirrorDir ) - _defender.ChamberToleranceSeconds;
				var early = PlayerCombat.ChamberWindowHostSeconds + Math.Max( 0.02, (timedEdge - PlayerCombat.ChamberWindowHostSeconds) * 0.5 ) + 0.02;
				await WaitUntil( () => Time.NowDouble - startedAt >= contactDelay - early, 2f );
				var tappedAt = Time.NowDouble - startedAt;
				Swing( _defender, _defenderGo, dir: mirrorDir );
				await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || _defenderVitals.CurrentHealth < defenderHp - 0.01f
				                       || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
				var landedAt = Time.NowDouble - startedAt;
				var lead = landedAt - tappedAt;
				var inGap = lead >= PlayerCombat.ChamberWindowHostSeconds + 0.01 && lead <= Math.Max( timedEdge, PlayerCombat.ChamberWindowHostSeconds + 0.02 );
				if ( inGap || attempt == 2 )
				{
					Check( "a mirrored tap before the chamber window does not chamber",
						!_attacker.LastMeleeHitResult.WasChambered && _defenderVitals.CurrentHealth < defenderHp - 0.01f,
						$"chambered {_attacker.LastMeleeHitResult.WasChambered}, defender lost {defenderHp - _defenderVitals.CurrentHealth:0.##} HP "
						+ $"(tap planned {early:0.###} s before the {contactDelay:0.###} s contact, window {PlayerCombat.ChamberWindowHostSeconds} s; "
						+ $"tapped at {tappedAt:0.###} s, the blade landed at {landedAt:0.###} s, try {attempt + 1})" );
				}
				else
				{
					Log.Info( $"{Tag} the tap landed {lead:0.###} s before the hit, outside the {PlayerCombat.ChamberWindowHostSeconds}-{timedEdge:0.###} s gap: not judged, running the case again" );
				}
				await WaitSwingDone();
				await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction && !_defender.IsHitReactionActive, 2f );
				if ( inGap )
					break;
			}
		}

		// 10d. Timed parry (Mark 2026-11-25, parry training; 2026-11-28 the window is the last ParryWindowSeconds of the
		//      arrow, which ends at the release): a guard pressed in the parry window - the yellow arrow - parries: no stamina, the parry ting and yellow sparks, the attacker stunned for its class
		//      heavy-block stun, the parrier's riposte window open at once (no block reaction lock).
		await Reset( close, defenderFacesAttacker: true );
		{
			var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			var hp = _defenderVitals.CurrentHealth;
			var st = _defenderVitals.CurrentStamina;
			var previousHit = _attacker.LastMeleeHitResult;
			var sparks = _defender.TestSparkCount;
			Swing( dir: SwingDirs.Right );
			await Task.Frame();
			var predicted = _defender.TestPredictedIncomingContactAt( _attackerGo, _attacker.TestSwingAttackType );
			// Press like a player: on the first frame the arrow turns yellow (a single sample at a planned time missed the
			// 0.1 s window on an editor frame spike, 2026-11-28). The arrow ends at the predicted release.
			var arrowEnd = _defender.TestPredictedIncomingReleaseAt( _attackerGo, _attacker.TestSwingAttackType );
			var cueAtPress = IncomingAttackCue.Plain;
			if ( !double.IsNaN( predicted ) )
			{
				await WaitUntil( () =>
				{
					_defender.TryGetIncomingAttack( out _, out cueAtPress );
					return (cueAtPress & IncomingAttackCue.ParryWindow) != 0 || Time.NowDouble >= arrowEnd;
				}, 2f );
			}

			var pressedBefore = predicted - Time.NowDouble;
			RaiseBlock( incoming );
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( previousHit ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var contactAt = Time.NowDouble;
			var hit = _attacker.LastMeleeHitResult;
			var counterOpen = _defender.CounterWindowOpen && !_defender.IsAttackLocked;
			Check( "a guard pressed in the parry window parries", hit.WasBlocked && _defender.LastBlockWasParry,
				$"blocked {hit.WasBlocked}, parried {_defender.LastBlockWasParry}, pressed {pressedBefore:0.###} s before the predicted contact "
				+ $"(window {PlayerCombat.ChamberContactLeadSeconds + PlayerCombat.ParryWindowSeconds:0.###}..{PlayerCombat.ChamberContactLeadSeconds:0.###} s)" );
			Check( "the arrow shows the parry window when a press parries", (cueAtPress & IncomingAttackCue.ParryWindow) != 0,
				$"cue {cueAtPress} at the press, {pressedBefore:0.###} s before the predicted contact" );
			Check( "a parry costs nothing", MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f && MathF.Abs( st - _defenderVitals.CurrentStamina ) < 0.3f,
				$"lost {hp - _defenderVitals.CurrentHealth:0.##} hp / {st - _defenderVitals.CurrentStamina:0.##} st" );
			Check( "a parry plays the parry ting and throws parry sparks",
				_attacker.TestLastCue == CombatAudioCue.Parry && _defender.TestSparkCount > sparks && _defender.TestLastSparkKind == CombatSparkKind.Parry,
				$"attacker's last cue {_attacker.TestLastCue}, sparks {_defender.TestSparkCount - sparks} new, last {_defender.TestLastSparkKind}" );
			Check( "a parry opens the counter window at once", counterOpen,
				$"counter window open {_defender.CounterWindowOpen}, parrier attack-locked {_defender.IsAttackLocked}" );
			await WaitUntil( () => !_attacker.IsCombatActionLocked, 2f );
			var stunned = (float)(Time.NowDouble - contactAt);
			Check( "a parry stuns the attacker for its heavy-block stun",
				MathF.Abs( stunned - t.HeavyBlockStunSeconds ) <= slack * 2f && t.HeavyBlockStunSeconds > t.RecoveryBlockedSeconds,
				$"attacker locked {stunned:0.###} s after the parry, want {t.HeavyBlockStunSeconds:0.###} s (blocked recovery {t.RecoveryBlockedSeconds:0.###} s)" );
			LowerBlock();
		}

		// 10e. Counter (Mark 2026-12-01: "the first attack after a parry should be a heavy attack with no heavy windup
		//      requirement. as fast as a light with the damage of a heavy"): the first click in the window a parry opens is a
		//      heavy from the start - a tap, nothing held - on the riposte windup, for the light's stamina. The window is
		//      opened directly here (the timed press itself is case 10d).
		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			var st = _attackerVitals.CurrentStamina;
			_attacker.TestOpenCounterWindow();
			var startedAt = Time.NowDouble;
			var res = Swing();
			var flagged = _attacker.TestSwingIsCounter && _attacker.TestSwingIsHeavy;
			var windup = _attacker.TestSwingWindupSeconds;
			Check( "the first click after the block that opened the counter window is a heavy from the start",
				res.Accepted && flagged && MathF.Abs( windup - t.RiposteWindupSeconds ) < 1e-3f && !_attacker.CounterWindowOpen,
				$"accepted {res.Accepted}, counter {_attacker.TestSwingIsCounter}, heavy {_attacker.TestSwingIsHeavy}, windup {windup:0.###} s "
				+ $"(want {t.RiposteWindupSeconds:0.###} s), window still open {_attacker.CounterWindowOpen}" );
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f || !_attacker.ServerHasActiveMeleeAttackAction, 3f );
			var landed = (float)(Time.NowDouble - startedAt);
			var stSpent = st - _attackerVitals.CurrentStamina;
			var dealt = hp - _defenderVitals.CurrentHealth;
			var heavyDamage = _attacker.GetMeleeDamage( isHeavy: true );
			Check( "a counter lands as fast as a riposte with heavy damage for the light's stamina",
				MathF.Abs( dealt - heavyDamage ) < 0.51f && landed <= t.RiposteWindupSeconds + t.HeavyActiveSeconds + slack
				&& MathF.Abs( stSpent - t.StaminaCost ) < 0.75f,
				$"dealt {dealt:0.##} (heavy {heavyDamage:0.##}, light {_attacker.GetMeleeDamage():0.##}) {landed:0.###} s after the tap "
				+ $"(windup {t.RiposteWindupSeconds:0.###} s + release {t.HeavyActiveSeconds:0.###} s), spent {stSpent:0.##} stamina (light {t.StaminaCost:0.##})" );
			await WaitSwingDone();
			await WaitUntil( () => !_attacker.IsAttackLocked && !_defender.IsHitReactionActive, 2f );
			var next = Swing();
			Check( "the swing after a counter is a plain swing", next.Accepted && !_attacker.TestSwingIsCounter && !_attacker.TestSwingIsHeavy,
				$"accepted {next.Accepted}, counter {_attacker.TestSwingIsCounter}, heavy {_attacker.TestSwingIsHeavy}" );
			await WaitSwingDone();
		}

		// 11. Turning: the swing basis follows the look at the phase turn rate; the camera is never held back.
		// Behind the shoulder = the middle of the bearing gap the forehand's blade never sweeps (it wraps ~310° from behind
		// the left shoulder, round the back and the front, to the left; the hits follow the clip's blade since 2026-11-27).
		var behindShoulder = UnsweptBearingDegrees( MeleeAttackTypes.Right );
		await Reset( close, defenderFacesAttacker: true, defenderBearingDegrees: behindShoulder );
		{
			var hp = _defenderVitals.CurrentHealth;
			Swing();
			await WaitSwingDone();
			Check( "a target behind the shoulder is out of the unturned arc", MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f,
				$"defender at {behindShoulder:0}° lost {hp - _defenderVitals.CurrentHealth:0.##} HP without a turn" );
		}

		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			Swing();
			await Task.Frame();
			var yaw0 = _attacker.GetMeleeCombatBasisYaw( MeleeAttackTypes.Right );
			var at0 = Time.NowDouble;
			SetAttackerLookYaw( 170f );
			await Task.Frame();
			await Task.Frame();
			var turned = MathF.Abs( Angles.NormalizeAngle( _attacker.GetMeleeCombatBasisYaw( MeleeAttackTypes.Right ) - yaw0 ) );
			var allowed = _attackerMovement.BodyTurnDegreesPerSecond * (float)(Time.NowDouble - at0) + 2f;
			Check( "the swing turns no faster than the body turn rate", turned <= allowed && turned > 0.5f,
				$"turned {turned:0.#}° in {Time.NowDouble - at0:0.###} s, max {allowed:0.#}°" );
			await WaitSwingDone();
			SetAttackerLookYaw( 0f );
		}

		// 11a. Pitch follow (Mark 2026-12-02, T-048): through the windup and the strike the swing tilts toward the look
		//      up / down at no more than the pitch follow rate; the recovery keeps the pitch the strike ended on.
		await Reset( reach * 1.8f + 40f, defenderFacesAttacker: true );
		{
			SetAttackerLookYaw( 0f );
			Swing();
			await Task.Frame();
			var pitch0 = _attacker.GetMeleeSwingPitchDegrees( MeleeAttackTypes.Right );
			var at0 = Time.NowDouble;
			SetAttackerLookPitch( 40f );
			await Task.Frame();
			await Task.Frame();
			var moved = _attacker.GetMeleeSwingPitchDegrees( MeleeAttackTypes.Right ) - pitch0;
			var allowed = _attacker.MeleeSwingPitchFollowDegreesPerSecond * (float)(Time.NowDouble - at0) + 2f;
			Check( "the swing pitch follows the look no faster than its follow rate", moved > 0.5f && moved <= allowed,
				$"pitch moved {moved:0.#}° in {Time.NowDouble - at0:0.###} s, max {allowed:0.#}°" );

			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction || _attacker.TestSwingPhase == MeleeSwingPhase.Recovery, 3f );
			var recoveryPitch = _attacker.GetMeleeSwingPitchDegrees( MeleeAttackTypes.Right );
			var inRecovery = _attacker.ServerHasActiveMeleeAttackAction && _attacker.TestSwingPhase == MeleeSwingPhase.Recovery;
			SetAttackerLookPitch( -40f );
			await Task.Frame();
			await Task.Frame();
			var drift = MathF.Abs( _attacker.GetMeleeSwingPitchDegrees( MeleeAttackTypes.Right ) - recoveryPitch );
			Check( "the recovery keeps the pitch the strike ended on", !inRecovery || drift < 0.01f,
				$"pitch drifted {drift:0.##}° in the recovery" );
			await WaitSwingDone();
			SetAttackerLookYaw( 0f );
		}

		// 11b. Turn damage (Mark 2026-11-17): a right swing travels right -> left (+yaw); the body turning left with it at
		//      the full turn rate hits harder, turning right against it softer (the target sits where the slowed blade
		//      still reaches it inside the release). The scale is checked against the dealt damage.
		Check( "turn damage spans the min..max scale",
			MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Right, _attackerMovement.BodyTurnDegreesPerSecond ) - _attacker.TurnDamageMaxScale ) < 0.01f
			&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Left, _attackerMovement.BodyTurnDegreesPerSecond ) - _attacker.TurnDamageMinScale ) < 0.01f
			&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Forward, _attackerMovement.BodyTurnDegreesPerSecond ) - 1f ) < 0.01f,
			"full-rate turn with a right swing must give the max, with a left swing the min, an overhead 1" );
		await TurnDamageCase( "a swing turned with the blade hits harder", close, turnSign: 1f, bearing: 0f, wantAbove: true );
		await TurnDamageCase( "a swing turned against the blade hits softer", close, turnSign: -1f, bearing: -60f, wantAbove: false );

		// 11c. Footwork (Mark 2026-12-02): stepping the way the blade travels counts like turning with it, as a share of
		//      the run speed; the turn share and the step share add up inside the same min..max.
		{
			var run = _attackerMovement.RunSpeedMetersPerSecond;
			var cap = _attackerMovement.BodyTurnDegreesPerSecond;
			var half = 1f + 0.5f * (_attacker.TurnDamageMaxScale - 1f);
			Check( "footwork along the blade scales damage like a turn",
				MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Right, 0f, run ) - _attacker.TurnDamageMaxScale ) < 0.01f
				&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Right, 0f, -run ) - _attacker.TurnDamageMinScale ) < 0.01f
				&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Left, 0f, -run ) - _attacker.TurnDamageMaxScale ) < 0.01f
				&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Right, 0f, run * 0.5f ) - half ) < 0.01f
				&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Right, cap, run ) - _attacker.TurnDamageMaxScale ) < 0.01f
				&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Right, cap * 0.5f, -run * 0.5f ) - 1f ) < 0.01f
				&& MathF.Abs( _attacker.TurnDamageScale( MeleeAttackTypes.Forward, 0f, run ) - 1f ) < 0.01f,
				"run speed along a right swing must give the max, against it the min, half of it half the bonus, turn + step capped at the max, equal and opposite = 1, an overhead 1" );
		}
		await StepDamageCase( "a swing stepped with the blade hits harder", close, stepSign: 1f, wantAbove: true );
		await StepDamageCase( "a swing stepped away from the blade hits softer", close, stepSign: -1f, wantAbove: false );

		// 12. Exhaustion: an empty bar refuses swings until it refills to the recovery threshold.
		await Reset( close, defenderFacesAttacker: true );
		{
			var emptyFrom = _attackerVitals.CurrentStamina;
			var emptied = VitalsAuthority.Instance?.TryApplyDeltas( _attackerGo, 0f, -_attackerVitals.CurrentStamina, _attackerVitals );
			var emptyTo = _attackerVitals.CurrentStamina;
			await Task.Frame();
			await Task.Frame();
			var emptyBeforeSwing = _attackerVitals.CurrentStamina;
			var res = Swing();
			Check( "an exhausted pawn cannot swing", !res.Accepted && _attackerVitals.IsExhausted,
				$"exhausted {_attackerVitals.IsExhausted}, swing code {res.DebugCode}: {res.DebugDetail}; "
				+ $"the drain to empty returned {(emptied?.ToString() ?? "no authority")} ({emptyFrom:0.##} -> {emptyTo:0.##}, {emptyBeforeSwing:0.##} two frames later), "
				+ $"infinite {_attackerVitals.InfiniteStamina}, test drain {_attackerVitals.DrainStaminaForTests}" );
		}

		// 13. Punch (F): lands PunchWindupSeconds after the click, locks the puncher for windup + lock (no spam), breaks a
		//     guard, never cancels a player's attack (a scav's it does: PlayerCombat.ServerLandPunch) and is never cancelled
		//     by a hit during its own windup.
		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			var startedAt = Time.NowDouble;
			var thrown = _attacker.TestServerPunch();
			Check( "punch thrown", thrown, "TestServerPunch refused" );
			var again = _attacker.TestServerPunch();
			Check( "punch cannot be spammed", !again, "a second punch was accepted during the first" );
			await WaitUntil( () => Time.NowDouble - startedAt >= _attacker.PunchWindupSeconds - slack, 2f );
			Check( "punch does not land before its windup", MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.01f,
				$"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP {Time.NowDouble - startedAt:0.###} s after the punch" );
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f, 1f );
			var landed = (float)(Time.NowDouble - startedAt);
			Check( "punch lands after its windup", MathF.Abs( hp - _defenderVitals.CurrentHealth - _attacker.ShoveDamage ) < 0.51f
				&& landed <= _attacker.PunchWindupSeconds + slack,
				$"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP at {landed:0.###} s (want {_attacker.ShoveDamage} at {_attacker.PunchWindupSeconds} s)" );
			await WaitUntil( () => !_attacker.IsCombatActionLocked, 2f );
			var lockLen = (float)(Time.NowDouble - startedAt);
			var wantLock = _attacker.PunchWindupSeconds + _attacker.RecoveryShoveCombatLockSeconds;
			Check( "punch lockout lasts windup + lock", lockLen >= wantLock - slack && lockLen <= wantLock + slack,
				$"locked {lockLen:0.###} s, want {wantLock:0.###} s" );
			if ( _attacker.PunchCooldownSeconds > lockLen + slack )
				Check( "no second punch inside the cooldown", !_attacker.TestServerPunch(),
					$"a punch was accepted {Time.NowDouble - startedAt:0.###} s after the last (cooldown {_attacker.PunchCooldownSeconds} s)" );
		}

		// The punch buys a free follow-up (Mark 2026-11-12): the puncher acts first, and a light swing it throws the moment
		// it is free lands before the punched pawn - guarding the moment its stun ends - can block.
		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			_attacker.TestServerPunch();
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f, 2f );
			Check( "the punched pawn is stunned", _defender.IsHitReactionActive, "defender not in hit reaction after the punch" );
			await WaitUntil( () => !_attacker.IsCombatActionLocked, 2f );
			Check( "the puncher acts before the punched pawn", _defender.IsHitReactionActive,
				"the punched pawn was free before the puncher" );
			Swing();
			await WaitUntil( () => !_defender.IsHitReactionActive, 2f );
			RaiseBlock( MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right ) );
			await WaitSwingDone();
			var hit = _attacker.LastMeleeHitResult;
			Check( "the punch's follow-up swing lands unblocked", !hit.WasBlocked,
				$"follow-up swing blocked {hit.WasBlocked} (guard raised the moment the stun ended)" );
			LowerBlock();
			await WaitUntil( () => _attacker.PunchCooldownRemaining <= 0f, 3f );
		}

		await Reset( close, defenderFacesAttacker: true );
		{
			var attackerHp = _attackerVitals.CurrentHealth;
			Swing( _defender, _defenderGo );
			_attacker.TestServerPunch();
			await Task.DelaySeconds( _attacker.PunchWindupSeconds + slack );
			Check( "a punch does not cancel the opponent's windup", _defender.ServerHasActiveMeleeAttackAction,
				"defender's swing was dropped by the punch" );
			await WaitUntil( () => attackerHp - _attackerVitals.CurrentHealth > 0.5f || !_defender.ServerHasActiveMeleeAttackAction, 2f );
			var dealt = attackerHp - _attackerVitals.CurrentHealth;
			Check( "the punched pawn's swing still lands", MathF.Abs( dealt - _defender.GetMeleeDamage() ) < 0.51f,
				$"attacker lost {dealt:0.##} HP, want {_defender.GetMeleeDamage():0.##}" );
			await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 2f );
		}

		await Reset( close, defenderFacesAttacker: true );
		{
			RaiseBlock( SwingDirs.Up );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			_attacker.TestServerPunch();
			await Task.DelaySeconds( _attacker.PunchWindupSeconds + slack );
			Check( "a punch breaks the guard", !_defender.IsAuthoritativeMeleeBlocking, "defender still blocking after the punch" );
			LowerBlock();
		}

		await Reset( close, defenderFacesAttacker: true );
		{
			var hp = _defenderVitals.CurrentHealth;
			_attacker.TestServerPunch();
			await Task.Frame();
			_attackerVitals.ApplyDamageAfterArmor( 5f, _defender );
			await Task.DelaySeconds( _attacker.PunchWindupSeconds + slack );
			Check( "a hit during the punch windup does not cancel the punch",
				MathF.Abs( hp - _defenderVitals.CurrentHealth - _attacker.ShoveDamage ) < 0.51f,
				$"defender lost {hp - _defenderVitals.CurrentHealth:0.##} HP, want {_attacker.ShoveDamage}" );
		}

		// 14. Guard up but the attacker is behind: the back arc is open.
		await Reset( close, defenderFacesAttacker: false );
		{
			RaiseBlock( SwingDirs.Up );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var hp = _defenderVitals.CurrentHealth;
			Swing( dir: SwingDirs.Up );
			await WaitSwingDone();
			var dealt = hp - _defenderVitals.CurrentHealth;
			Check( "hit from behind ignores the guard",
				!_attacker.LastMeleeHitResult.WasBlocked && MathF.Abs( dealt - light ) < 0.51f,
				$"blocked {_attacker.LastMeleeHitResult.WasBlocked}, dealt {dealt:0.##}" );
			LowerBlock();
		}
	}

	/// <summary>
	/// 7c. Initiative (Mark 2026-12-02: "if you take a hit you're staggered and your next attack will be slower so you always
	/// need to block after taking a hit. This will reset the initiative ... A charged heavy attack will stagger you even if
	/// you block it"): a landed hit slows the victim's swings by the Staggered windup scale, a blocked light gives the class
	/// speed back, a blocked heavy takes it again and the next blocked light returns it (PlayerCombat.Stagger.cs).
	/// </summary>
	async System.Threading.Tasks.Task StaggerCases( float close, float slack )
	{
		var t = _defender.GetMeleeWeaponTimings();

		// A hit on an open defender: its next swing winds up slower, the attacker's does not.
		await Reset( close, defenderFacesAttacker: true );
		{
			Check( "initiative is even before the exchange", !_attacker.IsStaggered && !_defender.IsStaggered,
				$"attacker lost {_attacker.IsStaggered}, defender lost {_defender.IsStaggered}" );
			var hp = _defenderVitals.CurrentHealth;
			Swing();
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f, 2f );
			var scale = _defender.AttackWindupScale;
			Check( "a hit takes the victim's initiative, not the attacker's",
				_defender.IsStaggered && scale > 1.001f && !_attacker.IsStaggered,
				$"defender lost {_defender.IsStaggered} (windup x{scale:0.##}), attacker lost {_attacker.IsStaggered}" );
			await WaitSwingDone();
			await WaitUntil( () => !_defender.IsAttackLocked, 2f );
			var res = Swing( _defender, _defenderGo );
			var windup = _defender.TestSwingWindupSeconds;
			var side = t.WindupScaleFor( _defender.TestSwingAttackType );
			Check( "a staggered pawn's swing winds up slower", res.Accepted && MathF.Abs( windup - t.WindupSeconds * scale * side ) < 1e-3f,
				$"accepted {res.Accepted}, windup {windup:0.###} s, want {t.WindupSeconds:0.###} x{scale:0.##} x side {side:0.##} = {t.WindupSeconds * scale * side:0.###} s" );
			_defender.ServerCancelMeleeAttack();
			await Task.Frame();
			Check( "the slower windup lasts until a block (not just one swing)", _defender.IsStaggered,
				"initiative came back after one swing" );
		}

		// A staggered attacker that lands its hit gets the initiative back; the victim loses its own.
		await Reset( close, defenderFacesAttacker: true );
		{
			_attacker.HostStagger( "combat_test" );
			var wasLost = _attacker.IsStaggered;
			var hp = _defenderVitals.CurrentHealth;
			Swing();
			await WaitUntil( () => _defenderVitals.CurrentHealth < hp - 0.01f, 2f );
			var landed = _defenderVitals.CurrentHealth < hp - 0.01f;
			Check( "landing a hit resets the attacker's initiative", wasLost && landed && !_attacker.IsStaggered && _defender.IsStaggered,
				$"lost before {wasLost}, landed {landed}, attacker lost after {_attacker.IsStaggered}, defender lost {_defender.IsStaggered}" );
			await WaitSwingDone();
		}

		// Still staggered: a blocked light resets it - the riposte winds up the plain riposte windup.
		await Reset( close, defenderFacesAttacker: true );
		{
			_defender.HostStagger( "combat_test" );
			var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			RaiseBlock( incoming );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			// The swinger is slow as well: its blocked swing gives its own initiative back.
			_attacker.HostStagger( "combat_test" );
			var swingerWasLost = _attacker.IsStaggered;
			var wasLost = _defender.IsStaggered;
			// A new hit result, not the last case's.
			var prior = _attacker.LastMeleeHitResult;
			Swing();
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( prior ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var lightBlocked = !_attacker.LastMeleeHitResult.Equals( prior ) && _attacker.LastMeleeHitResult.WasBlocked;
			Check( "blocking a light resets the initiative", wasLost && lightBlocked && !_defender.IsStaggered,
				$"lost before {wasLost}, blocked {lightBlocked}, lost after {_defender.IsStaggered}" );
			Check( "a blocked swing resets the swinger's initiative", swingerWasLost && lightBlocked && !_attacker.IsStaggered,
				$"lost before {swingerWasLost}, blocked {lightBlocked}, lost after {_attacker.IsStaggered}" );
			LowerBlock();
			await WaitUntil( () => !_defender.IsAuthoritativeMeleeBlocking && !_defender.IsAttackLocked, 1f );
			var res = Swing( _defender, _defenderGo );
			var windup = _defender.TestSwingWindupSeconds;
			var want = _defender.TestSwingIsRiposte ? t.RiposteWindupSeconds : t.WindupSeconds * t.WindupScaleFor( _defender.TestSwingAttackType );
			Check( "after the block the swing is the class speed again", res.Accepted && MathF.Abs( windup - want ) < 1e-3f,
				$"accepted {res.Accepted}, windup {windup:0.###} s, want {want:0.###} s" );
			_defender.ServerCancelMeleeAttack();
			await WaitSwingDone();
		}

		// A blocked heavy takes the initiative through the guard; the next blocked light gives it back.
		await Reset( close, defenderFacesAttacker: true );
		{
			var at = _attacker.GetMeleeWeaponTimings();
			var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
			RaiseBlock( incoming );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var hp = _defenderVitals.CurrentHealth;
			var startedAt = Time.NowDouble;
			var wasEven = !_defender.IsStaggered;
			var prior = _attacker.LastMeleeHitResult;
			Swing( heavy: true );
			await WaitUntil( () => Time.NowDouble - startedAt >= at.HeavyWindupSeconds + 0.02f, 2f );
			ReleaseHeavy();
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( prior ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var heavyBlocked = !_attacker.LastMeleeHitResult.Equals( prior ) && _attacker.LastMeleeHitResult.WasBlocked
			                   && MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.51f;
			Check( "a blocked heavy still takes the blocker's initiative", wasEven && heavyBlocked && _defender.IsStaggered,
				$"even before {wasEven}, blocked {heavyBlocked}, defender lost {_defender.IsStaggered}" );

			// The held guard rises again by itself; the attacker's next light runs into it.
			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction && !_attacker.IsAttackLocked, 3f );
			await WaitUntil( () => _defender.IsAuthoritativeMeleeBlocking && Time.NowDouble >= _defender.ServerBlockActiveFromSandbox, 2f );
			var stillLost = _defender.IsStaggered;
			var before = _attacker.LastMeleeHitResult;
			Swing();
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( before ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var second = _attacker.LastMeleeHitResult;
			Check( "blocking again after a heavy resets it", stillLost && !second.Equals( before ) && second.WasBlocked && !_defender.IsStaggered,
				$"lost before the second block {stillLost}, second blow blocked {!second.Equals( before ) && second.WasBlocked}, lost after {_defender.IsStaggered}" );
			LowerBlock();
			await WaitSwingDone();
		}
	}

	/// <summary>
	/// 7c. The Wrist Blade augment (Mark 2026-12-02: "a flurry of blows. Just boom boom boom hit after hit ... stabby/jabs
	/// almost and not chops"): the host puts the blades in the hands (wrist_blade main hand, off hand empty, the wristBlade
	/// class); every side is a stab; a jab lands for the light damage, never turns heavy and never wears the stowed weapon;
	/// jabs chain one windup + release apart; letting go of the hands re-equips the hotbar weapon.
	/// </summary>
	async System.Threading.Tasks.Task WristBladeCases( float close, float slack )
	{
		if ( !AugmentCatalog.TryGet( "augment_wrist_blade", out var def ) || def.ResolvedAbility != AugmentAbility.WristBlade )
		{
			Fail( "the wrist blade augment row", "augment_wrist_blade is missing or does not drive AugmentAbility.WristBlade" );
			return;
		}

		var equipment = _attackerGo.Components.Get<PlayerEquipment>();
		await Reset( close, defenderFacesAttacker: true );
		_attacker.HostBeginWristBlade( def );
		await Task.Frame();
		var want = MeleeWeaponClassCatalog.Resolve( "wristBlade" );
		var bt = _attacker.GetMeleeWeaponTimings();
		Check( "the wrist blade takes the hands",
			_attacker.IsWristBladeOut && equipment.GetSlotResourceId( EquipmentSlot.OffHand ).Length == 0
			&& MathF.Abs( bt.WindupSeconds - want.WindupSeconds ) < 1e-4f,
			$"main hand '{equipment.GetSlotResourceId( EquipmentSlot.MainHand )}', off hand '{equipment.GetSlotResourceId( EquipmentSlot.OffHand )}', "
			+ $"windup {bt.WindupSeconds:0.###} s (class {want.WindupSeconds:0.###} s)" );
		Check( "every blade swing is a stab",
			_attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Left ) == MeleeAttackTypes.Stab
			&& _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Right ) == MeleeAttackTypes.Stab
			&& _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Up ) == MeleeAttackTypes.Stab,
			$"right gives {MeleeAttackTypes.Label( _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Right ) )}" );
		Check( "a blade jab never turns heavy", !_attacker.HostTrySpendHeavyStamina(), "the host would pay a heavy with the blades out" );

		// One jab on an open defender: the stab, light damage, no wear on the stowed club.
		{
			var hp = _defenderVitals.CurrentHealth;
			var wear = AttackerWear;
			var res = Swing( dir: SwingDirs.Right );
			await WaitSwingDone();
			var dealt = hp - _defenderVitals.CurrentHealth;
			Check( "a blade jab is a stab that lands for the light damage",
				res.Accepted && _attacker.LastMeleeHitResult.AttackType == MeleeAttackTypes.Stab && MathF.Abs( dealt - _attacker.GetMeleeDamage() ) < 0.51f,
				$"accepted {res.Accepted} ({res.DebugDetail}), hit {MeleeAttackTypes.Label( _attacker.LastMeleeHitResult.AttackType )}, dealt {dealt:0.##} (want {_attacker.GetMeleeDamage():0.##})" );
			Check( "a blade jab never wears the stowed weapon", AttackerWear == wear, $"wear {wear} → {AttackerWear}" );
		}

		Check( "a player's hit path is the player model's strike clip (player_strike_blade.json rows)",
			PlayerStrikeBlade.FrameCount( _attacker, MeleeAttackTypes.Left ) >= 2 && PlayerStrikeBlade.FrameCount( _attacker, MeleeAttackTypes.Stab ) >= 2,
			$"{PlayerStrikeBlade.FrameCount( _attacker, MeleeAttackTypes.Left )} left rows, {PlayerStrikeBlade.FrameCount( _attacker, MeleeAttackTypes.Stab )} stab rows for the attacker's class" );

		Check( "the jab has its own hit path (strike blade rows) and mirrors itself",
			SwordStrikeBlade.FrameCount( MeleeAttackTypes.Stab ) >= 2 && MeleeAttackTypes.Mirror( MeleeAttackTypes.Stab ) == MeleeAttackTypes.Stab,
			$"{SwordStrikeBlade.FrameCount( MeleeAttackTypes.Stab )} rows for the stab in data/sword_strike_blade.json" );

		// A jab from the front comes up the middle: any raised guard blocks it.
		foreach ( var guard in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
		{
			await Reset( close, defenderFacesAttacker: true );
			equipment.BeginAugmentHand( PlayerCombat.WristBladeResourceId, def.EffectSeconds );
			RaiseBlock( guard );
			await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.1f );
			var hp = _defenderVitals.CurrentHealth;
			var before = _attacker.LastMeleeHitResult;
			Swing( dir: SwingDirs.Right );
			await WaitUntil( () => !_attacker.LastMeleeHitResult.Equals( before ) || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction, 2f );
			var hit = _attacker.LastMeleeHitResult;
			Check( $"a blade jab from the front is blocked by the {SwingDirs.Letter( guard )} guard",
				hit.AttackType == MeleeAttackTypes.Stab && hit.WasBlocked && !hit.WasChambered && MathF.Abs( hp - _defenderVitals.CurrentHealth ) < 0.51f,
				$"hit {MeleeAttackTypes.Label( hit.AttackType )}, blocked {hit.WasBlocked}, lost {hp - _defenderVitals.CurrentHealth:0.##} HP" );
			LowerBlock();
			await WaitSwingDone();
		}

		// The flurry: five chained jabs, each one windup + release + the 0.5 s minimum recovery after the last
		// (PlayerCombat.MinAttackRecoverySeconds, Mark 2026-12-29: chains included).
		await Reset( close, defenderFacesAttacker: true );
		equipment.BeginAugmentHand( PlayerCombat.WristBladeResourceId, def.EffectSeconds );   // a fresh window for the flurry
		{
			const int jabs = 5;
			Swing( dir: SwingDirs.Right, comboStep: 1 );
			var firstAt = Time.NowDouble;
			var startedAt = firstAt;
			var chained = true;
			for ( var step = 2; step <= jabs && chained; step++ )
			{
				var clickAt = _attacker.TestSwingWindupSeconds + bt.ActiveSeconds - _attacker.ChainInputWindowSeconds * 0.5f;
				var from = startedAt;
				await WaitUntil( () => Time.NowDouble - from >= clickAt, 2f );
				Swing( dir: SwingDirs.Right, comboStep: (byte)step );
				var s = step;
				await WaitUntil( () => _attacker.TestComboStep == s, 2f );
				chained = _attacker.TestComboStep == step;
				startedAt = Time.NowDouble;
			}

			var gap = (float)(startedAt - firstAt) / (jabs - 1);
			var wantGap = bt.WindupSeconds * SideScale( SwingDirs.Right ) + bt.ActiveSeconds + PlayerCombat.MinAttackRecoverySeconds;
			Check( "blade jabs chain", chained && _attacker.TestComboStep == jabs,
				$"chain step {_attacker.TestComboStep} of {jabs}" );
			Check( "a jab every windup + release + minimum recovery", gap <= wantGap + slack * 2f,
				$"{gap:0.###} s between jabs, want ≤ {wantGap + slack * 2f:0.###} s" );
			await WaitSwingDone();
		}

		equipment.EndAugmentHand();
		// The owner re-draws from the hotbar (the draw time), the host of a remote pawn restores at once.
		await WaitUntil( () => equipment.GetSlotResourceId( EquipmentSlot.MainHand ).Length > 0, 1f );
		Check( "retracting the blades re-equips the hotbar weapon",
			!_attacker.IsWristBladeOut && string.Equals( equipment.GetSlotResourceId( EquipmentSlot.MainHand ), WeaponId, StringComparison.OrdinalIgnoreCase ),
			$"main hand '{equipment.GetSlotResourceId( EquipmentSlot.MainHand )}'" );
	}

	/// <summary>Attacker is locked out right after a blocked / chambered swing and free again once the class lockout ran.</summary>
	async System.Threading.Tasks.Task AssertLockout( string what, float lockoutSeconds, double endedAt, float slack )
	{
		if ( lockoutSeconds > slack )
			Check( $"{what} swing locks the attacker out", _attacker.IsCombatActionLocked,
				$"attacker not combat-locked after a {what} swing (lockout {lockoutSeconds:0.###} s)" );

		await WaitUntil( () => !_attacker.IsCombatActionLocked, 2f );
		var locked = (float)(Time.NowDouble - endedAt);
		Check( $"{what} lockout lasts the class time", locked <= lockoutSeconds + slack,
			$"locked {locked:0.###} s, want ≤ {lockoutSeconds:0.###} s" );
	}

	/// <summary>Place both pawns (attacker at the origin facing +X), refill pools, wait out any lock and exchange window.</summary>
	/// <summary>The bearing (Reset's: 0 = ahead, +90 = left) in the middle of the widest gap the attack's tip never sweeps
	/// with the attacker unturned - read off the live hit path, so a new clip moves it.</summary>
	float UnsweptBearingDegrees( byte attackType )
	{
		var bearings = new List<float>();
		for ( var i = 0; i <= 64; i++ )
		{
			MeleeAttackPath.EvaluateLocalBlade( _attacker, attackType, i / 64f, out var tip, out _ );
			var b = -MathF.Atan2( tip.z, tip.x ) * 180f / MathF.PI;
			bearings.Add( (b % 360f + 360f) % 360f );
		}

		bearings.Sort();
		var bestGap = 360f - bearings[^1] + bearings[0];
		var mid = bearings[^1] + bestGap * 0.5f;
		for ( var i = 1; i < bearings.Count; i++ )
		{
			var gap = bearings[i] - bearings[i - 1];
			if ( gap > bestGap )
			{
				bestGap = gap;
				mid = bearings[i - 1] + gap * 0.5f;
			}
		}

		return Angles.NormalizeAngle( mid );
	}

	async System.Threading.Tasks.Task Reset( float distance, bool defenderFacesAttacker, float defenderBearingDegrees = 0f )
	{
		LowerBlock();
		await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction && !_attacker.IsCombatActionLocked
		                       && !_defender.ServerHasActiveMeleeAttackAction && !_defender.IsCombatActionLocked
		                       && _attacker.PunchCooldownRemaining <= 0f && _defender.PunchCooldownRemaining <= 0f, 4f );

		var inputFree = !_attackerGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ).Enabled
		                && !_defenderGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ).Enabled;
		if ( !inputFree )
		{
			Fail( "test pawns ignore input", "a PlayerController came back on — the pawn would read real input; re-stripping" );
			MakeScripted( _attackerGo );
			MakeScripted( _defenderGo );
		}

		_attacker.TestResetExchange();
		_defender.TestResetExchange();
		_attackerVitals.HostArenaRestoreAndTeleport( ArenaOrigin, Rotation.FromYaw( 0f ) );
		// Bearing: 0 = straight ahead of the attacker (+X), +90 = its left.
		var bearing = Rotation.FromYaw( defenderBearingDegrees );
		_defenderVitals.HostArenaRestoreAndTeleport( ArenaOrigin + bearing.Forward * distance,
			Rotation.FromYaw( defenderBearingDegrees + (defenderFacesAttacker ? 180f : 0f) ) );
		SetAttackerLookYaw( 0f );
		// Teleported pawns face their new look at once (the body tracker would otherwise turn there at its cap).
		_attackerMovement?.SnapBodyYawToLook();
		if ( _defenderGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } defenderController )
			defenderController.EyeAngles = new Angles( 0f, _defenderGo.WorldRotation.Yaw(), 0f );
		_defenderGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
		await Task.Frame();
		await Task.Frame();
	}

	void RaiseBlock( byte direction ) =>
		_defender.TestSubmitBlockIntent( true, _defenderGo.WorldRotation.Angles().yaw, direction );

	void LowerBlock()
	{
		if ( _defender.IsValid() )
			_defender.TestSubmitBlockIntent( false, _defenderGo.WorldRotation.Angles().yaw );
	}

	AttackReleaseResult Swing( float claimedHoldSeconds = 0f, bool heavy = false, byte dir = SwingDirs.Right, byte comboStep = 1 ) =>
		Swing( _attacker, _attackerGo, claimedHoldSeconds, heavy, dir, comboStep );

	/// <summary>The attacker's look yaw, as the synced PlayerController.EyeAngles the host reads for a remote owner.</summary>
	void SetAttackerLookYaw( float yawDegrees )
	{
		if ( _attackerGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } controller )
			controller.EyeAngles = new Angles( 0f, yawDegrees, 0f );
	}

	void SetAttackerLookPitch( float pitchDegrees )
	{
		if ( _attackerGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } controller )
			controller.EyeAngles = controller.EyeAngles.WithPitch( pitchDegrees );
	}

	PlayerMovement _attackerMovement => _attackerGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf );

	/// <summary>
	/// A light right swing whose body turns at the full turn rate (+1 left / -1 right) from just before its release until
	/// the swing is over, at a defender standing at <paramref name="bearing"/>: the hit must land and its damage carry the
	/// turn scale (above / below 1).
	/// </summary>
	async System.Threading.Tasks.Task TurnDamageCase( string name, float distance, float turnSign, float bearing, bool wantAbove )
	{
		await Reset( distance, defenderFacesAttacker: true, defenderBearingDegrees: bearing );
		var t = _attacker.GetMeleeWeaponTimings();
		var hp = _defenderVitals.CurrentHealth;
		_attacker.LastTurnDamageScale = 1f;
		var startedAt = Time.NowDouble;
		Swing( dir: SwingDirs.Right );
		await WaitUntil( () => Time.NowDouble - startedAt >= t.WindupSeconds - 0.04f, 2f );
		while ( _attacker.ServerHasActiveMeleeAttackAction && _attacker.TestSwingPhase != MeleeSwingPhase.Recovery
		        && _defenderVitals.CurrentHealth >= hp - 0.01f )
		{
			// The look keeps running ahead, so the body turns at its cap every frame.
			SetAttackerLookYaw( _attackerMovement.BodyYawDegrees + turnSign * 170f );
			await Task.Frame();
		}

		SetAttackerLookYaw( _attackerMovement.BodyYawDegrees );
		await WaitSwingDone();
		var dealt = hp - _defenderVitals.CurrentHealth;
		var scale = _attacker.LastTurnDamageScale;
		var want = _attacker.GetMeleeDamage( turnScale: scale );
		Check( name, dealt > 0.5f && (wantAbove ? scale > 1.1f : scale < 0.9f) && MathF.Abs( dealt - want ) < 0.51f,
			$"dealt {dealt:0.##} (want {want:0.##} at x{scale:0.###}, unturned {_attacker.GetMeleeDamage():0.##}), defender at {bearing:0}°" );
		SetAttackerLookYaw( 0f );
	}

	/// <summary>
	/// A light right swing whose pawn strafes at the strafe speed (+1 left, the way the blade travels / -1 right) from
	/// just before its release until the hit, never turning: the hit must land and its damage carry the scale.
	/// </summary>
	async System.Threading.Tasks.Task StepDamageCase( string name, float distance, float stepSign, bool wantAbove )
	{
		var metersPerSecond = _attackerMovement.WalkSpeedMetersPerSecond * _attackerMovement.StrafeSpeedScale;
		var unitsPerMeter = _attackerGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ).BodyHeight / 1.8f;
		// The defender stands where the step will have carried the attacker when the blade comes round (the strike clip's
		// own contact time): a step away from the blade otherwise walks the target out of the cut before it lands.
		await Reset( distance, defenderFacesAttacker: true );
		var stepSeconds = 0.04f + PlayerCombat.ContactLeadSecondsFor( _attackerGo, MeleeAttackTypes.Right );
		var stepUnits = metersPerSecond * unitsPerMeter * stepSeconds;
		var bearing = stepSign * MathF.Atan2( stepUnits, distance ) * 180f / MathF.PI;
		await Reset( MathF.Sqrt( distance * distance + stepUnits * stepUnits ), defenderFacesAttacker: true, defenderBearingDegrees: bearing );
		var t = _attacker.GetMeleeWeaponTimings();
		var hp = _defenderVitals.CurrentHealth;
		_attacker.LastTurnDamageScale = 1f;
		var startedAt = Time.NowDouble;
		Swing( dir: SwingDirs.Right );
		await WaitUntil( () => Time.NowDouble - startedAt >= t.WindupSeconds - 0.04f, 2f );
		while ( _attacker.ServerHasActiveMeleeAttackAction && _attacker.TestSwingPhase != MeleeSwingPhase.Recovery
		        && _defenderVitals.CurrentHealth >= hp - 0.01f )
		{
			_attackerGo.WorldPosition += Rotation.FromYaw( 0f ).Left * (stepSign * metersPerSecond * unitsPerMeter * Time.Delta);
			await Task.Frame();
		}

		await WaitSwingDone();
		var dealt = hp - _defenderVitals.CurrentHealth;
		var scale = _attacker.LastTurnDamageScale;
		var want = _attacker.GetMeleeDamage( turnScale: scale );
		Check( name, dealt > 0.5f && (wantAbove ? scale > 1.05f : scale < 0.95f) && MathF.Abs( dealt - want ) < 0.51f,
			$"dealt {dealt:0.##} (want {want:0.##} at x{scale:0.###}, standing {_attacker.GetMeleeDamage():0.##}), strafing at {stepSign * metersPerSecond:0.##} m/s, defender at {bearing:0}°" );
	}

	/// <summary>The attacker lets go of the button of its last swing (a held heavy strikes now).</summary>
	void ReleaseHeavy() => _attacker.HostNotePrimaryAttackReleased( _intentSequence );

	/// <summary>
	/// A swing straight along the pawn's facing, submitted to the host as a click intent (<paramref name="comboStep"/> 2+
	/// = the owner fired it as a chain). <paramref name="claimedHoldSeconds"/> back-dates the press the way a cheating
	/// client could — the host must ignore it. The button is let go at once (a light) unless <paramref name="heavy"/>:
	/// then no release reaches the host until <see cref="ReleaseHeavy"/>, exactly like a player holding through the windup.
	/// </summary>
	AttackReleaseResult Swing( PlayerCombat pc, GameObject go, float claimedHoldSeconds = 0f, bool heavy = false,
		byte dir = SwingDirs.Right, byte comboStep = 1 )
	{
		var rot = go.WorldRotation;
		var view = rot.Forward;
		var cam = go.WorldPosition + Vector3.Up * 64f;
		var now = RealTime.GlobalNow;
		var angles = rot.Angles();
		var flat = new Vector2( view.x, view.z );
		flat = flat.LengthSquared < 1e-8f ? new Vector2( 0f, 1f ) : flat.Normal;
		var swingFrom = new Vector2( flat.y, -flat.x );

		var intent = new AttackReleaseIntent
		{
			PressedGlobalSeconds = now - claimedHoldSeconds,
			ReleasedGlobalSeconds = now,
			ClientCameraPressX = cam.x,
			ClientCameraPressY = cam.y,
			ClientCameraPressZ = cam.z,
			ClientCameraReleaseX = cam.x,
			ClientCameraReleaseY = cam.y,
			ClientCameraReleaseZ = cam.z,
			ViewForwardOnPress = view,
			ViewForwardOnRelease = view,
			ClientPlayerWorldPosition = go.WorldPosition,
			ClientPlayerWorldRotation = rot,
			IntentSequence = ++_intentSequence,
			SwingFromX = swingFrom.x,
			SwingFromY = swingFrom.y,
			SwingVerticalHint = 0f,
			SwingDir = dir,
			AttackType = pc.ResolveAttackTypeFromCursorDir( dir ),
			CombatBasisYawDegrees = angles.yaw,
			CombatBasisPitchDegrees = 0f,
			ComboStep = comboStep
		};

		var result = CombatAuthority.Instance.ValidateAndApplyPrimaryMelee( go, intent );
		if ( !heavy )
			pc.HostNotePrimaryAttackReleased( intent.IntentSequence );
		return result;
	}

	async System.Threading.Tasks.Task WaitSwingDone()
	{
		await Task.Frame();
		await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction, 3f );
		await Task.Frame();
	}

	async System.Threading.Tasks.Task WaitUntil( Func<bool> done, float timeoutSeconds )
	{
		var until = Time.NowDouble + timeoutSeconds;
		while ( !done() && Time.NowDouble < until )
			await Task.Frame();
	}

	void Check( string name, bool ok, string detail )
	{
		if ( IsSkippedCase( name ) )
		{
			_skipped++;
			Log.Info( $"{Tag} SKIP {name}" );
			return;
		}

		if ( ok )
		{
			_passed++;
			Log.Info( $"{Tag} PASS {name}" );
		}
		else
			Fail( name, detail );
	}

	static bool IsSkippedCase( string name )
	{
		for ( var i = 0; i < SkippedCaseKeywords.Length; i++ )
		{
			if ( name.Contains( SkippedCaseKeywords[i], StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	void Fail( string name, string detail )
	{
		_failures.Add( name );
		Log.Warning( $"{Tag} FAIL {name} — {detail}" );
	}
}
