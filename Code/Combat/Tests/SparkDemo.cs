using System;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>spark_demo [time scale] [rounds]</c> (play mode, any scene): the spark colours on real exchanges (Mark 2026-11-25:
/// "chamber can be blue, parry can be yellow, reposte can be green"). Two scripted <c>basicplayer</c> clones 300 m up
/// (<see cref="BlockDemo.SpawnPawn"/>), side camera <c>SparkDemo_Camera</c> for <c>Tools/sbox_film.py</c>, in order:
/// a plain block (white), the blocker's riposte landing (green burst on the body), a riposte the attacker guards (green off
/// the guard), a held chamber (blue). Parry (yellow) joins when the timed parry exists. Each step logs the spark kind the
/// pawn played. Not a test - combat_test checks the kinds.
/// </summary>
public sealed class SparkDemo : Component
{
	const string Tag = "[SparkDemo]";
	const string CameraName = "SparkDemo_Camera";
	static readonly Vector3 Origin = new( 4000f, 0f, 30000f );

	static SparkDemo _running;

	float _timeScale = 1f;
	int _rounds = 1;
	GameObject _attackerGo;
	GameObject _defenderGo;
	GameObject _cameraGo;
	PlayerCombat _attacker;
	PlayerCombat _defender;
	ushort _intentSequence;
	float _previousTimeScale = 1f;

	[ConCmd( "spark_demo" )]
	public static void ConCmdSparkDemo( float timeScale = 1f, int rounds = 1 )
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
		go.Name = "SparkDemo";
		go.NetworkMode = NetworkMode.Never;
		_running = go.Components.Create<SparkDemo>( false );
		_running._timeScale = Math.Clamp( timeScale, 0.05f, 1f );
		_running._rounds = Math.Clamp( rounds, 1, 10 );
		_running.Enabled = true;
	}

	protected override void OnStart() => _ = RunAsync();

	protected override void OnDestroy()
	{
		_attackerGo?.Destroy();
		_defenderGo?.Destroy();
		_cameraGo?.Destroy();
		if ( Scene.IsValid() )
			Scene.TimeScale = _previousTimeScale;
	}

	async System.Threading.Tasks.Task RunAsync()
	{
		try
		{
			if ( CombatAuthority.Instance is null || !CombatAuthority.Instance.IsValid() )
				GameObject.Components.Create<CombatAuthority>();

			_attackerGo = BlockDemo.SpawnPawn( "SparkDemo_Attacker" );
			_defenderGo = BlockDemo.SpawnPawn( "SparkDemo_Defender" );
			_attacker = _attackerGo?.Components.Get<PlayerCombat>();
			_defender = _defenderGo?.Components.Get<PlayerCombat>();
			if ( _attacker is null || _defender is null )
			{
				Log.Warning( $"{Tag} could not clone the pawn prefab." );
				return;
			}

			var armed = false;
			var until = Time.NowDouble + 2.0;
			while ( !armed && Time.NowDouble < until )
			{
				await Task.Frame();
				armed = BlockDemo.EquipWeapon( _attackerGo ) & BlockDemo.EquipWeapon( _defenderGo );
			}

			if ( !armed )
			{
				Log.Warning( $"{Tag} could not equip the demo weapon." );
				return;
			}

			var reach = _attacker.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right );
			var far = Math.Max( 24f, reach * 0.8f );
			var close = Math.Max( 24f, reach * 0.55f );
			PlacePawns( far );
			SpawnCamera( far );
			Log.Info( $"{Tag} camera {_cameraGo.Id}" );
			await Task.DelaySeconds( 0.5f );

			_previousTimeScale = Scene.TimeScale;
			Scene.TimeScale = _timeScale;
			for ( var round = 0; round < _rounds; round++ )
			{
				await BlockThenRiposte( far, attackerGuards: false );
				await BlockThenRiposte( far, attackerGuards: true );
				await HeldChamber( close );
			}

			Log.Info( $"{Tag} done" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Tag} {e}" );
		}
		finally
		{
			GameObject.Destroy();
		}
	}

	/// <summary>The attacker swings into the defender's guard (white), then the blocker ripostes - onto the body or into the attacker's guard (green).</summary>
	async System.Threading.Tasks.Task BlockThenRiposte( float distance, bool attackerGuards )
	{
		await Reset( distance );
		var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, MeleeAttackTypes.Right );
		_defender.TestSubmitBlockIntent( true, _defenderGo.WorldRotation.Angles().yaw, incoming );
		await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.25f );

		var sparks = _defender.TestSparkCount;
		Swing( _attacker, _attackerGo, DirFor( _attacker, MeleeAttackTypes.Right ) );
		await WaitUntil( () => _defender.TestSparkCount > sparks || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
		Log.Info( $"{Tag} block: sparks {(_defender.TestSparkCount > sparks ? _defender.TestLastSparkKind.ToString() : "none")}" );

		_defender.TestSubmitBlockIntent( false, _defenderGo.WorldRotation.Angles().yaw );
		await WaitUntil( () => !_defender.IsAttackLocked, 1f );
		await Task.DelaySeconds( 0.3f );

		var riposteType = _defender.ResolveAttackTypeFromCursorDir( SwingDirs.Right );
		var defenderSparks = _defender.TestSparkCount;
		var attackerSparks = _attacker.TestSparkCount;
		Swing( _defender, _defenderGo, SwingDirs.Right );
		var riposte = _defender.IsRiposteSwing;
		if ( attackerGuards )
		{
			await WaitUntil( () => !_attacker.IsCombatActionLocked, 2f );
			_attacker.TestSubmitBlockIntent( true, _attackerGo.WorldRotation.Angles().yaw,
				MeleeBlockResolution.ResolveIncomingSide( _attacker, _defenderGo, riposteType ) );
		}

		await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
		var shown = _attacker.TestSparkCount > attackerSparks ? $"{_attacker.TestLastSparkKind} off the attacker's guard"
			: _defender.TestSparkCount > defenderSparks ? $"{_defender.TestLastSparkKind} where it struck" : "none";
		Log.Info( $"{Tag} riposte ({(attackerGuards ? "guarded" : "open")}, flagged {riposte}): sparks {shown}" );
		_attacker.TestSubmitBlockIntent( false, _attackerGo.WorldRotation.Angles().yaw );
		await Task.DelaySeconds( 1f );
	}

	/// <summary>The defender holds the mirrored swing cocked; the attacker's blow is chambered on it (blue).</summary>
	async System.Threading.Tasks.Task HeldChamber( float distance )
	{
		await Reset( distance );
		var chamberDir = DirFor( _defender, MeleeAttackTypes.Mirror( _attacker.ResolveAttackTypeFromCursorDir( SwingDirs.Right ) ) );
		var sparks = _defender.TestSparkCount;
		Swing( _defender, _defenderGo, chamberDir, held: true );
		Swing( _attacker, _attackerGo, SwingDirs.Right );
		await WaitUntil( () => _defender.TestSparkCount > sparks || !_attacker.ServerHasActiveMeleeAttackAction, 2f );
		Log.Info( $"{Tag} chamber (chambered {_attacker.LastMeleeHitResult.WasChambered}): sparks "
		          + (_defender.TestSparkCount > sparks ? _defender.TestLastSparkKind.ToString() : "none") );
		await WaitUntil( () => !_defender.ServerHasActiveMeleeAttackAction, 3f );
		await Task.DelaySeconds( 1f );
	}

	async System.Threading.Tasks.Task Reset( float distance )
	{
		_defender.TestSubmitBlockIntent( false, _defenderGo.WorldRotation.Angles().yaw );
		_attacker.TestSubmitBlockIntent( false, _attackerGo.WorldRotation.Angles().yaw );
		await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction && !_defender.ServerHasActiveMeleeAttackAction
		                       && !_attacker.IsCombatActionLocked && !_defender.IsCombatActionLocked, 3f );
		_attacker.TestResetExchange();
		_defender.TestResetExchange();
		PlacePawns( distance );
		await Task.Frame();
	}

	void PlacePawns( float distance )
	{
		_attackerGo.Components.Get<PlayerVitals>()?.HostArenaRestoreAndTeleport( Origin, Rotation.FromYaw( 0f ) );
		_defenderGo.Components.Get<PlayerVitals>()?.HostArenaRestoreAndTeleport( Origin + Vector3.Forward * distance, Rotation.FromYaw( 180f ) );
		foreach ( var go in new[] { _attackerGo, _defenderGo } )
		{
			if ( go.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } controller )
				controller.EyeAngles = new Angles( 0f, go.WorldRotation.Yaw(), 0f );
			go.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
		}
	}

	/// <summary>Side-on, at chest height, looking across the two pawns' line.</summary>
	void SpawnCamera( float distance )
	{
		_cameraGo = Scene.CreateObject();
		_cameraGo.Name = CameraName;
		_cameraGo.NetworkMode = NetworkMode.Never;
		var mid = Origin + Vector3.Forward * (distance * 0.5f) + Vector3.Up * 52f;
		_cameraGo.WorldPosition = mid + Vector3.Right * 110f + Vector3.Up * 10f;
		_cameraGo.WorldRotation = Rotation.LookAt( mid - _cameraGo.WorldPosition, Vector3.Up );
		var camera = _cameraGo.Components.Create<CameraComponent>();
		camera.IsMainCamera = false;
		camera.FieldOfView = 60f;
		camera.ZNear = 2f;
	}

	static byte DirFor( PlayerCombat pc, byte attackType )
	{
		foreach ( var d in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
			if ( pc.ResolveAttackTypeFromCursorDir( d ) == attackType )
				return d;
		return SwingDirs.Up;
	}

	/// <summary>A light click along the pawn's facing, submitted the way a client's intent arrives; <paramref name="held"/> keeps the button down (cocked).</summary>
	void Swing( PlayerCombat pc, GameObject go, byte dir, bool held = false )
	{
		var rot = go.WorldRotation;
		var view = rot.Forward;
		var cam = go.WorldPosition + Vector3.Up * 64f;
		var now = RealTime.GlobalNow;
		var flat = new Vector2( view.x, view.z );
		flat = flat.LengthSquared < 1e-8f ? new Vector2( 0f, 1f ) : flat.Normal;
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
			SwingFromX = flat.y,
			SwingFromY = -flat.x,
			SwingVerticalHint = 0f,
			SwingDir = dir,
			AttackType = pc.ResolveAttackTypeFromCursorDir( dir ),
			CombatBasisYawDegrees = rot.Angles().yaw,
			CombatBasisPitchDegrees = 0f,
			ComboStep = 1
		};

		CombatAuthority.Instance.ValidateAndApplyPrimaryMelee( go, intent );
		if ( !held )
			pc.HostNotePrimaryAttackReleased( intent.IntentSequence );
	}

	async System.Threading.Tasks.Task WaitUntil( Func<bool> condition, float timeoutSeconds )
	{
		var until = Time.NowDouble + timeoutSeconds;
		while ( !condition() && Time.NowDouble < until )
			await Task.Frame();
	}
}
