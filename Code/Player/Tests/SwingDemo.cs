using System;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>swing_demo [time scale] [rounds] [view] [weapon id]</c> (play mode, any scene): one scripted <c>basicplayer</c> clone 300 m up
/// throws right, left and overhead light swings into the open air, so the whole strike clip plays (draw, cut, follow-through,
/// settle) - the sword animation to watch or film (<c>Tools/sbox_film.py</c>: film the camera <c>SwingDemo_Camera</c>).
/// View: 0 front-right (default), 1 side (the pawn's right), 2 behind (over the shoulder), 3 front. Weapon: any melee resource id
/// (an axe shows which way the edge faces), default the block demo's sword. Not a test - nothing is checked.
/// The pawn is stripped and driven through <see cref="CombatAuthority"/> like <see cref="BlockDemo"/>.
/// </summary>
public sealed class SwingDemo : Component
{
	const string Tag = "[SwingDemo]";
	const string CameraName = "SwingDemo_Camera";
	static readonly Vector3 Origin = new( 4000f, 0f, 30000f );

	static SwingDemo _running;

	float _timeScale = 1f;
	int _rounds = 1;
	int _view;
	string _weapon;
	GameObject _pawnGo;
	GameObject _cameraGo;
	PlayerCombat _combat;
	ushort _intentSequence;
	float _previousTimeScale = 1f;

	[ConCmd( "swing_demo" )]
	public static void ConCmdSwingDemo( float timeScale = 1f, int rounds = 1, int view = 0, string weapon = "" )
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
		go.Name = "SwingDemo";
		go.NetworkMode = NetworkMode.Never;
		_running = go.Components.Create<SwingDemo>( false );
		_running._timeScale = Math.Clamp( timeScale, 0.05f, 1f );
		_running._rounds = Math.Clamp( rounds, 1, 10 );
		_running._view = Math.Clamp( view, 0, 3 );
		_running._weapon = weapon;
		_running.Enabled = true;
	}

	protected override void OnStart() => _ = RunAsync();

	protected override void OnDestroy()
	{
		_pawnGo?.Destroy();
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

			_pawnGo = BlockDemo.SpawnPawn( "SwingDemo_Pawn" );
			_combat = _pawnGo?.Components.Get<PlayerCombat>();
			if ( _combat is null )
			{
				Log.Warning( $"{Tag} could not clone the pawn prefab." );
				return;
			}

			var armed = false;
			var until = Time.NowDouble + 2.0;
			while ( !armed && Time.NowDouble < until )
			{
				await Task.Frame();
				armed = BlockDemo.EquipWeapon( _pawnGo, _weapon );
			}

			if ( !armed )
			{
				Log.Warning( $"{Tag} could not equip the demo weapon." );
				return;
			}

			PlacePawn();
			SpawnCamera();
			Log.Info( $"{Tag} camera {_cameraGo.Id}" );
			await Task.DelaySeconds( 0.5f );

			_previousTimeScale = Scene.TimeScale;
			Scene.TimeScale = _timeScale;
			for ( var round = 0; round < _rounds; round++ )
			{
				foreach ( var type in new[] { MeleeAttackTypes.Right, MeleeAttackTypes.Left, MeleeAttackTypes.Forward } )
				{
					await WaitUntil( () => !_combat.ServerHasActiveMeleeAttackAction, 1.5f );
					_combat.TestResetExchange();
					PlacePawn();
					await Task.Frame();
					Swing( DirFor( type ) );
					Log.Info( $"{Tag} {MeleeAttackTypes.Label( type )}" );
					await Task.DelaySeconds( 1.8f );
				}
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

	void PlacePawn()
	{
		_pawnGo.Components.Get<PlayerVitals>()?.HostArenaRestoreAndTeleport( Origin, Rotation.FromYaw( 0f ) );
		if ( _pawnGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } controller )
			controller.EyeAngles = new Angles( 0f, 0f, 0f );
		_pawnGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
	}

	/// <summary>The pawn faces +x; the camera sits ~2 m out at chest height on the chosen side.</summary>
	void SpawnCamera()
	{
		_cameraGo = Scene.CreateObject();
		_cameraGo.Name = CameraName;
		_cameraGo.NetworkMode = NetworkMode.Never;
		var chest = Origin + Vector3.Up * 52f + Vector3.Forward * 20f;
		var offset = _view switch
		{
			1 => Vector3.Right * 85f,
			2 => Vector3.Backward * 75f + Vector3.Right * 25f + Vector3.Up * 20f,
			3 => Vector3.Forward * 95f,
			_ => Vector3.Forward * 65f + Vector3.Right * 60f + Vector3.Up * 8f
		};
		_cameraGo.WorldPosition = chest + offset;
		_cameraGo.WorldRotation = Rotation.LookAt( chest - _cameraGo.WorldPosition, Vector3.Up );
		var camera = _cameraGo.Components.Create<CameraComponent>();
		camera.IsMainCamera = false;
		camera.FieldOfView = 70f;
		camera.ZNear = 2f;
	}

	byte DirFor( byte attackType )
	{
		foreach ( var d in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
			if ( _combat.ResolveAttackTypeFromCursorDir( d ) == attackType )
				return d;
		return SwingDirs.Up;
	}

	/// <summary>A light click along the pawn's facing, submitted the way a client's intent reaches the host (as BlockDemo).</summary>
	void Swing( byte dir )
	{
		var go = _pawnGo;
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
			AttackType = _combat.ResolveAttackTypeFromCursorDir( dir ),
			CombatBasisYawDegrees = rot.Angles().yaw,
			CombatBasisPitchDegrees = 0f,
			ComboStep = 1
		};

		CombatAuthority.Instance.ValidateAndApplyPrimaryMelee( go, intent );
		_combat.HostNotePrimaryAttackReleased( intent.IntentSequence );
	}

	async System.Threading.Tasks.Task WaitUntil( Func<bool> condition, float timeoutSeconds )
	{
		var until = Time.NowDouble + timeoutSeconds;
		while ( !condition() && Time.NowDouble < until )
			await Task.Frame();
	}
}
