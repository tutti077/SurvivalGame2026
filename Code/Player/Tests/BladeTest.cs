using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>blade_test [filter]</c> (Mark 2026-12-03: "club attacks dont actually follow the path. All the weapons need to
/// actually line up with the attacks"): for EVERY melee item a player can hold, and bare hands, a scripted
/// <c>basicplayer</c> throws every swing - left / right / overhead, light and heavy - through the host path, and each
/// damaging frame the blade the host sweeps is held against the blade the player model draws
/// (<see cref="PlayerCombat.SwingPathReport"/>: tip gap, fist gap, blade angle). One <c>[BladeTest] PASS|FAIL</c> line per
/// swing with the numbers, then <c>[BladeTest] RESULT</c>. A filter (item id or part of it) runs only those items and logs
/// every frame of every swing.
/// The weapon list is read from the equipment catalog, so a new weapon is covered the day it is added.
/// </summary>
public sealed class BladeTest : Component
{
	const string Tag = "[BladeTest]";

	/// <summary>The drawn tip may sit this far from the swept tip on average / at worst over a release, units (40 u = 1 m).</summary>
	public const float TipGapMeanLimit = 4f;
	public const float TipGapMaxLimit = 8f;
	/// <summary>The two blades may differ by this many degrees at worst.</summary>
	public const float AngleMaxLimit = 12f;
	/// <summary>How far the swing's pitch may sit from the one the look rule gives (level look = the standard swing), degrees.</summary>
	public const float SwingPitchLimit = 0.5f;
	/// <summary>Most any upper-body bone may be drawn longer or shorter than its animated length, units.</summary>
	public const float BoneStretchLimit = 0.1f;
	/// <summary>The strike layer's weight while the host's swing is still held: none (the warm-up weight is 0.001).</summary>
	public const float StrikeWhileHeldLimit = 0.01f;
	/// <summary>A head thinner than this share of its width is a blade; one-sided from this much is an axe bit; the edge
	/// (or for a two-sided blade its plane) leads the cut by at least this cosine, averaged over the release.</summary>
	public const float EdgeThicknessLimit = 0.5f;
	public const float EdgeOneSidedFrom = 0.3f;
	public const float EdgeLeadLimit = 0.7f;

	static BladeTest _running;
	string _filter = "";
	GameObject _pawn;
	PlayerCombat _pc;
	ushort _intentSequence;
	int _passed;
	readonly List<string> _failures = new();
	bool _watchWasOn;
	float _aimWanted, _aimGot;

	[ConCmd( "blade_test" )]
	public static void ConCmdBladeTest( string filter = "" )
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() || !Sandbox.Game.IsPlaying )
		{
			Log.Warning( $"{Tag} enter play mode first." );
			return;
		}

		if ( _running.IsValid() )
		{
			Log.Warning( $"{Tag} already running." );
			return;
		}

		var go = scene.CreateObject();
		go.Name = "BladeTest";
		go.NetworkMode = NetworkMode.Never;
		_running = go.Components.Create<BladeTest>();
		_running._filter = filter ?? "";
	}

	protected override void OnStart() => _ = RunAsync();

	protected override void OnDestroy()
	{
		_pawn?.Destroy();
		if ( !_watchWasOn && GameHacks.SwingPathWatch )
			GameHacks.ConCmdSwingPathWatch( 0 );
	}

	/// <summary>Every item with a primary melee action, then bare hands ("").</summary>
	static List<string> Weapons()
	{
		var list = new List<string>();
		foreach ( var profile in EquipmentCatalog.All )
		{
			if ( profile is null || string.IsNullOrEmpty( profile.ResourceId ) || string.IsNullOrEmpty( profile.WeaponClass ) )
				continue;
			if ( string.Equals( profile.ResourceId, PlayerCombat.WristBladeResourceId, StringComparison.OrdinalIgnoreCase ) )
				continue;                                   // an augment's timed hands, not an item (its swings use the fist set too)
			list.Add( profile.ResourceId );
		}

		list.Add( "" );
		return list;
	}

	async System.Threading.Tasks.Task RunAsync()
	{
		Log.Info( $"{Tag} starting" );
		_watchWasOn = GameHacks.SwingPathWatch;
		if ( !_watchWasOn )
			GameHacks.ConCmdSwingPathWatch( 1 );
		try
		{
			if ( CombatAuthority.Instance is null || !CombatAuthority.Instance.IsValid() )
				GameObject.Components.Create<CombatAuthority>();

			foreach ( var id in Weapons() )
			{
				if ( _filter.Length > 0 && id.IndexOf( _filter, StringComparison.OrdinalIgnoreCase ) < 0 && !(id.Length == 0 && _filter == "fist") )
					continue;
				await RunWeapon( id );
			}
		}
		catch ( Exception e )
		{
			Fail( "exception", e.ToString() );
		}

		var total = _passed + _failures.Count;
		var verdict = _failures.Count == 0 ? "ALL PASS" : $"{_failures.Count} FAILED: {string.Join( ", ", _failures )}";
		Log.Info( $"{Tag} RESULT {_passed}/{total} passed — {verdict}" );
		GameObject.Destroy();
	}

	async System.Threading.Tasks.Task RunWeapon( string id )
	{
		var name = id.Length > 0 ? id : "bare hands";
		_pawn?.Destroy();
		var template = BuildPrefabUtility.GetTemplate( CombatTest.PawnPrefab );
		if ( template is null )
		{
			Fail( $"{name}: spawn", "no player prefab" );
			return;
		}

		_pawn = template.Clone( new Transform( CombatTest.ArenaOrigin + Vector3.Left * 400f ), name: "BladeTest_Pawn" );
		_pawn.NetworkMode = NetworkMode.Never;
		CombatTest.MakeScripted( _pawn );
		// this suite measures where blades are, not what swings cost: the pawn never runs dry
		if ( _pawn.Components.Get<PlayerVitals>() is { } vitals )
			vitals.DrainStaminaForTests = false;
		_pc = _pawn.Components.Get<PlayerCombat>();
		if ( _pc is null )
		{
			Fail( $"{name}: spawn", "no PlayerCombat" );
			return;
		}
		// MakeScripted turns on stamina-paid fighting for combat_test's pawns; this suite swings as a player does in play,
		// where fighting is free (Mark 2026-12-17), so a run of swings never stops on "need N stamina" (0.8.3841 PC run: all
		// 16 blade_test fails were that refusal).
		_pc.PlayerCombatUsesStamina = false;

		// Hotbar / equipment wire up in OnStart, a few frames after the clone.
		var armed = id.Length == 0;
		var until = Time.NowDouble + 2.0;
		while ( !armed && Time.NowDouble < until )
		{
			await Task.Frame();
			armed = Equip( _pawn, id );
		}

		if ( !armed )
		{
			Fail( $"{name}: equip", "could not equip it from the hotbar" );
			return;
		}

		// the body, the weapon in its hand and the on-guard blend settle
		for ( var i = 0; i < 30; i++ )
			await Task.Frame();

		// Bare hands swing too since 0.8.4005 (PlayerEquippedItem.IsBareHands, the fist set); anything else with no melee
		// action has no swing to line up.
		if ( _pawn.Components.Get<PlayerEquippedItem>() is not { } item || !item.HasAction( EquippedItemActions.PrimaryMelee ) )
		{
			Log.Info( $"{Tag} SKIP {name} — no swing without a melee item in the hand (the host takes none)" );
			return;
		}

		foreach ( var heavy in new[] { false, true } )
		{
			foreach ( var dir in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
				await RunSwing( name, dir, heavy, 0f );
		}

		// looking up and down: round the resting camera the swing is the standard one, further off it tips; the blade drawn is still the one that hits
		foreach ( var pitch in AimPitches )
		{
			foreach ( var dir in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
				await RunSwing( name, dir, false, pitch );
		}
	}

	/// <summary>Eye pitches the aimed swings are thrown at, degrees (negative looks up).</summary>
	static readonly float[] AimPitches = { -25f, 25f, -60f, 60f };

	static bool Equip( GameObject go, string id )
	{
		var hotbar = go.Components.Get<PlayerHotbar>();
		var equipment = go.Components.Get<PlayerEquipment>();
		if ( hotbar is null || equipment is null )
			return false;
		if ( go.Components.Get<PlayerEquippedItem>() is { } already && already.HasEquippedItem && already.HasAction( EquippedItemActions.PrimaryMelee ) )
			return true;

		hotbar.SetBinding( 0, id );
		hotbar.SetActiveSlot( 0 );
		if ( hotbar.GetSlot( 0 ).IsEmpty && hotbar.TryAddResourcePickup( id, 1 ) != 0 )
			return false;

		equipment.EquipFromHotbarSlot( 0 );
		return go.Components.Get<PlayerEquippedItem>() is { } held && held.HasEquippedItem && held.HasAction( EquippedItemActions.PrimaryMelee );
	}

	async System.Threading.Tasks.Task RunSwing( string weapon, byte dir, bool heavy, float eyePitch, bool again = false )
	{
		var label = $"{weapon}: {(heavy ? "heavy" : "light")} {SwingDirs.Letter( dir )}" + (eyePitch == 0f ? "" : eyePitch < 0f ? $" looking up {-eyePitch:0}" : $" looking down {eyePitch:0}");
		var before = _pc.SwingPathReportCount;
		var anim = _pawn.Components.Get<PlayerAnimation>( FindMode.EverythingInSelfAndDescendants );
		anim?.ResetOwnTiltPeaks();
		var result = Swing( dir, heavy, eyePitch );
		if ( !result.Accepted )
		{
			Fail( label, $"the host refused the swing ({result.DebugCode}: {result.DebugDetail})" );
			await Idle( 0.3f );
			return;
		}

		if ( heavy )
		{
			await WaitUntil( () => _pc.TestSwingHeavyHolding || !_pc.ServerHasActiveMeleeAttackAction, 4f );
			if ( !_pc.TestSwingHeavyHolding )
			{
				// a class that never turns heavy: nothing to measure
				await WaitUntil( () => !_pc.ServerHasActiveMeleeAttackAction, 3f );
				await Idle( 0.3f );
				Log.Info( $"{Tag} SKIP {label} — this item's swing does not turn heavy" );
				return;
			}

			await Idle( 0.15f );
			_pc.HostNotePrimaryAttackReleased( _intentSequence );
		}

		await WaitUntil( () => !_pc.ServerHasActiveMeleeAttackAction, 4f );
		await Task.Frame();
		await Task.Frame();

		if ( _pc.SwingPathReportCount == before && !again )
		{
			// an editor frame spike longer than the release (0.2 s) leaves nothing to measure: throw it once more
			Log.Info( $"{Tag} again {label} — the release recorded no frames (a frame spike), thrown once more" );
			await Idle( 1.6f );
			await RunSwing( weapon, dir, heavy, eyePitch, true );
			return;
		}

		if ( _pc.SwingPathReportCount == before )
		{
			Fail( label, "the release recorded no frames" );
		}
		else
		{
			var r = _pc.LastSwingPathReport;
			var numbers = $"tip gap mean {r.TipGapMean:0.0} max {r.TipGapMax:0.0} u, fist gap mean {r.FistGapMean:0.0} max {r.FistGapMax:0.0} u, " +
			              $"blade angle mean {r.AngleMean:0.0} max {r.AngleMax:0.0} deg ({r.VisibleFrames}/{r.Frames} frames; a frame early {r.TipGapEarly:0.0}, late {r.TipGapLate:0.0})";
			// an item with a head (a spear) must sweep exactly that length at the tip, never the shaft
			var head = _pc.MeleeStrikeHeadUnits;
			if ( head > 0f )
				numbers += $", damaging part {r.SweptMin:0.0}..{r.SweptMax:0.0} u of a {head:0.0} u head";
			var headOk = head <= 0f || (Math.Abs( r.SweptMin - head ) <= 0.5f && Math.Abs( r.SweptMax - head ) <= 0.5f);
			// the look rule: a look near level throws the standard swing (pitch 0), a steep one its own pitch, capped
			numbers += $"; swing pitch {_aimGot:0.0} (look rule {_aimWanted:0.0})";
			// the aimed body may not stretch: every upper-body bone keeps its animated length, wind-up to recovery
			var stretch = anim is null ? 0f : anim.OwnTiltStretchPeak;
			numbers += $"; longest bone stretch {stretch:0.00} u{(stretch > 0.005f ? $" ({anim.OwnTiltStretchBone})" : "")}, arm short of the path {(anim is null ? 0f : anim.OwnTiltReachShortPeak):0.0} u, other hand short {(anim is null ? 0f : anim.OwnTiltOffHandShortPeak):0.0} u";
			// a held swing shows its wind-up until the release, never a strike clip first
			var early = anim is null ? 0f : anim.OwnStrikeWhileHeldPeak;
			// a blade cuts with its edge: an axe's bit leads the swing, a sword's plane lies in it
			var hasEdge = r.EdgeFrames >= 3 && r.EdgeThickness < EdgeThicknessLimit;
			var oneSided = r.EdgeSidedness >= EdgeOneSidedFrom;
			var edgeOk = !hasEdge || (oneSided ? r.EdgeLeadMean >= EdgeLeadLimit : Math.Abs( r.EdgeLeadMean ) >= EdgeLeadLimit);
			numbers += $"; strike shown while held {early:0.00}; edge leads the cut {r.EdgeLeadMean:0.00} (lowest {r.EdgeLeadMin:0.00}, {r.EdgeFrames} frames, head one-sided {r.EdgeSidedness:0.00} thick {r.EdgeThickness:0.00}{(hasEdge ? oneSided ? ", an edge" : ", a blade" : ", no edge")})";
			var ok = early <= StrikeWhileHeldLimit && edgeOk && r.VisibleFrames >= 3 && r.TipGapMean <= TipGapMeanLimit && r.TipGapMax <= TipGapMaxLimit && r.AngleMax <= AngleMaxLimit && headOk
			         && Math.Abs( _aimGot - _aimWanted ) <= SwingPitchLimit && stretch <= BoneStretchLimit;
			if ( ok )
			{
				_passed++;
				Log.Info( $"{Tag} PASS {label} — {numbers}" );
			}
			else
			{
				Fail( label, numbers );
			}

			if ( _filter.Length > 0 || !ok )
				Log.Info( $"{Tag} frames {label}\n{r.Detail}" );
		}

		// back to the carry before the next swing (recovery, on guard, the blend home)
		await Idle( 1.6f );
	}

	async System.Threading.Tasks.Task Idle( float seconds )
	{
		var until = Time.NowDouble + seconds;
		while ( Time.NowDouble < until )
			await Task.Frame();
	}

	async System.Threading.Tasks.Task WaitUntil( Func<bool> done, float timeoutSeconds )
	{
		var until = Time.NowDouble + timeoutSeconds;
		while ( !done() && Time.NowDouble < until )
			await Task.Frame();
	}

	void Fail( string name, string detail )
	{
		_failures.Add( name );
		Log.Warning( $"{Tag} FAIL {name} — {detail}" );
	}

	/// <summary>A swing straight along the pawn's facing, submitted to the host as a click intent (a heavy stays held until
	/// <see cref="PlayerCombat.HostNotePrimaryAttackReleased"/>).</summary>
	AttackReleaseResult Swing( byte dir, bool heavy, float eyePitch )
	{
		var go = _pawn;
		var rot = go.WorldRotation;
		// the camera a player would have: behind and above the eye by the controller's own offset, looking along the eye
		var controller = go.Components.Get<PlayerController>();
		var eyeRot = new Angles( eyePitch, rot.Angles().yaw, 0f ).ToRotation();
		var eye = go.WorldPosition + Vector3.Up * (controller.IsValid() ? controller.BodyHeight - controller.EyeDistanceFromTop : 64f);
		var offset = controller.IsValid() ? controller.CameraOffset : new Vector3( 256f, 18f, 0f );
		var view = eyeRot.Forward;
		// (measured on a live pawn: the offset's y is the camera's lift, z its shift to the right)
		var cam = eye - eyeRot.Forward * offset.x + Vector3.Up * offset.y + eyeRot.Right * offset.z;
		if ( controller.IsValid() )
			controller.EyeAngles = new Angles( eyePitch, rot.Angles().yaw, 0f );
		var attackType = _pc.ResolveAttackTypeFromCursorDir( dir );
		// what the rule is meant to give, worked out here from the live tuning: 0 inside the band round the resting
		// camera, a degree for every degree past it, capped
		var asked = _pc.MeleeLookPitchDegrees( eyePitch );
		var off = eyePitch - _pc.MeleeNeutralLookDegrees;
		var past = Math.Abs( off ) <= _pc.MeleeLevelLookDegrees ? 0f : off - Math.Sign( off ) * _pc.MeleeLevelLookDegrees;
		_aimWanted = Math.Clamp( past, _pc.MeleeSwingMinPitchDegrees, _pc.MeleeSwingMaxPitchDegrees );
		var now = RealTime.GlobalNow;
		var flat = new Vector2( view.x, view.z );
		flat = flat.LengthSquared < 1e-8f ? new Vector2( 0f, 1f ) : flat.Normal;
		var swingFrom = new Vector2( flat.y, -flat.x );
		var intent = new AttackReleaseIntent
		{
			PressedGlobalSeconds = now,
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
			AttackType = attackType,
			CombatBasisYawDegrees = rot.Angles().yaw,
			CombatBasisPitchDegrees = asked,
			ComboStep = 1
		};

		var result = CombatAuthority.Instance.ValidateAndApplyPrimaryMelee( go, intent );
		_aimGot = _pc.GetMeleeSwingPitchDegrees( attackType );
		if ( !heavy )
			_pc.HostNotePrimaryAttackReleased( intent.IntentSequence );
		return result;
	}
}
