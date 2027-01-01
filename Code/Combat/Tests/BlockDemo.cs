using System;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>block_demo [time scale] [rounds]</c> (play mode, any scene): two scripted <c>basicplayer</c> clones 300 m up, the
/// defender guarding the side each blow comes from, the attacker throwing right, left and overhead into the guard - the
/// blocked-swing deflect (<see cref="SwordDeflectPose"/>: the blade stops at the guard and springs back to the waist, the
/// ribbon ends at the contact, the defender's sword reaches to the contact) to watch or film
/// (<c>Tools/sbox_film.py</c>: film the side camera <c>BlockDemo_Camera</c>). Not a test - nothing is checked.
/// The pawns are stripped like combat_test's and driven through <see cref="CombatAuthority"/>.
/// </summary>
public sealed class BlockDemo : Component
{
	const string Tag = "[BlockDemo]";
	const string PawnPrefab = "prefabs/player/basicplayer.prefab";
	const string WeaponId = "club_wood";
	const string CameraName = "BlockDemo_Camera";
	static readonly Vector3 Origin = new( 4000f, 0f, 30000f );

	static BlockDemo _running;

	/// <summary>The defender stands this share of the attacker's class reach away (combat_test fights at 0.55).</summary>
	const float DistanceOfReach = 1f;

	float _timeScale = 1f;
	int _rounds = 1;
	/// <summary>Seconds (Task.DelaySeconds) each blow's guard stays held after the swing starts.</summary>
	float _holdSeconds = 1.6f;
	GameObject _attackerGo;
	GameObject _defenderGo;
	GameObject _cameraGo;
	PlayerCombat _attacker;
	PlayerCombat _defender;
	ushort _intentSequence;
	float _previousTimeScale = 1f;

	[ConCmd( "block_demo" )]
	public static void ConCmdBlockDemo( float timeScale = 1f, int rounds = 1, float holdSeconds = 1.6f )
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
		go.Name = "BlockDemo";
		go.NetworkMode = NetworkMode.Never;
		_running = go.Components.Create<BlockDemo>( false );
		_running._timeScale = Math.Clamp( timeScale, 0.05f, 1f );
		_running._rounds = Math.Clamp( rounds, 1, 10 );
		_running._holdSeconds = Math.Clamp( holdSeconds, 0.5f, 20f );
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

			_attackerGo = SpawnPawn( "BlockDemo_Attacker" );
			_defenderGo = SpawnPawn( "BlockDemo_Defender" );
			_attacker = _attackerGo?.Components.Get<PlayerCombat>();
			_defender = _defenderGo?.Components.Get<PlayerCombat>();
			if ( _attacker is null || _defender is null )
			{
				Log.Warning( $"{Tag} could not clone {PawnPrefab}." );
				return;
			}

			var armed = false;
			var until = Time.NowDouble + 2.0;
			while ( !armed && Time.NowDouble < until )
			{
				await Task.Frame();
				armed = EquipWeapon( _attackerGo ) & EquipWeapon( _defenderGo );
			}

			if ( !armed )
			{
				Log.Warning( $"{Tag} could not equip {WeaponId}." );
				return;
			}

			var distance = Math.Max( 24f, _attacker.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right ) * DistanceOfReach );
			PlacePawns( distance );
			SpawnCamera( distance );
			Log.Info( $"{Tag} camera {_cameraGo.Id}" );
			await Task.DelaySeconds( 0.5f );

			_previousTimeScale = Scene.TimeScale;
			Scene.TimeScale = _timeScale;
			for ( var round = 0; round < _rounds; round++ )
			{
				foreach ( var type in new[] { MeleeAttackTypes.Right, MeleeAttackTypes.Left, MeleeAttackTypes.Forward } )
					await GuardedBlow( type, distance );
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

	/// <summary>The defender guards the side <paramref name="attackType"/> comes in from; the attacker swings into it.</summary>
	async System.Threading.Tasks.Task GuardedBlow( byte attackType, float distance )
	{
		await WaitUntil( () => !_attacker.ServerHasActiveMeleeAttackAction && !_defender.ServerHasActiveMeleeAttackAction, 1.5f );
		_defender.TestSubmitBlockIntent( false, _defenderGo.WorldRotation.Angles().yaw );
		_attacker.TestResetExchange();
		_defender.TestResetExchange();
		PlacePawns( distance );
		await Task.Frame();

		var incoming = MeleeBlockResolution.ResolveIncomingSide( _defender, _attackerGo, attackType );
		_defender.TestSubmitBlockIntent( true, _defenderGo.WorldRotation.Angles().yaw, incoming );
		await Task.DelaySeconds( _defender.BlockActivationSeconds + 0.25f );

		Swing( DirFor( attackType ) );
		Log.Info( $"{Tag} {MeleeAttackTypes.Label( attackType )} into the {SwingDirs.Letter( incoming )} guard" );
		await Task.DelaySeconds( _holdSeconds );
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
		_cameraGo.WorldPosition = mid + Vector3.Right * 120f + Vector3.Up * 10f;
		_cameraGo.WorldRotation = Rotation.LookAt( mid - _cameraGo.WorldPosition, Vector3.Up );
		var camera = _cameraGo.Components.Create<CameraComponent>();
		camera.IsMainCamera = false;
		camera.FieldOfView = 60f;
		camera.ZNear = 2f;
	}

	byte DirFor( byte attackType )
	{
		foreach ( var d in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
			if ( _attacker.ResolveAttackTypeFromCursorDir( d ) == attackType )
				return d;
		return SwingDirs.Up;
	}

	/// <summary>A light click along the attacker's facing, submitted to the host the way a client's intent arrives (combat_test's swing).</summary>
	void Swing( byte dir )
	{
		var go = _attackerGo;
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
			AttackType = _attacker.ResolveAttackTypeFromCursorDir( dir ),
			CombatBasisYawDegrees = rot.Angles().yaw,
			CombatBasisPitchDegrees = 0f,
			ComboStep = 1
		};

		CombatAuthority.Instance.ValidateAndApplyPrimaryMelee( go, intent );
		_attacker.HostNotePrimaryAttackReleased( intent.IntentSequence );
	}

	/// <summary>A stripped <c>basicplayer</c> clone driven through <see cref="CombatAuthority"/> (also ChamberDemo).</summary>
	internal static GameObject SpawnPawn( string name )
	{
		var template = BuildPrefabUtility.GetTemplate( PawnPrefab );
		if ( template is null )
			return null;

		var go = template.Clone( new Transform( Origin ), name: name );
		go.NetworkMode = NetworkMode.Never;
		go.Tags.Add( "test_pawn" );
		if ( go.Components.Get<PlayerController>() is { } controller )
		{
			controller.UseInputControls = false;
			controller.UseCameraControls = false;
			controller.UseLookControls = false;
			controller.Enabled = false;
		}

		if ( go.Components.Get<Rigidbody>() is { } body )
			body.MotionEnabled = false;
		if ( go.Components.Get<PlayerHotbar>() is { } hotbar )
			hotbar.UsesSavedBindings = false;

		foreach ( var c in go.Components.GetAll<ScreenPanel>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<PlayerScreenHud>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<PlayerCrosshair>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<PlayerGameMenuController>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<PlayerHotbarController>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<PlayerInventoryInteraction>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<PlayerSpawnSeparation>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<PlayerMovement>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		foreach ( var c in go.Components.GetAll<CameraComponent>( FindMode.EverythingInSelfAndDescendants ) ) c.Enabled = false;
		return go;
	}

	internal static bool EquipWeapon( GameObject go, string weaponId = null )
	{
		weaponId = string.IsNullOrWhiteSpace( weaponId ) ? WeaponId : weaponId;
		var hotbar = go.Components.Get<PlayerHotbar>();
		var equipment = go.Components.Get<PlayerEquipment>();
		if ( hotbar is null || equipment is null )
			return false;

		if ( go.Components.Get<PlayerEquippedItem>() is { } already && already.HasEquippedItem && already.HasAction( EquippedItemActions.PrimaryMelee ) )
			return true;

		hotbar.SetBinding( 0, weaponId );
		hotbar.SetActiveSlot( 0 );
		if ( hotbar.GetSlot( 0 ).IsEmpty && hotbar.TryAddResourcePickup( weaponId, 1 ) != 0 )
			return false;

		equipment.EquipFromHotbarSlot( 0 );
		return go.Components.Get<PlayerEquippedItem>() is { } held && held.HasEquippedItem && held.HasAction( EquippedItemActions.PrimaryMelee );
	}

	async System.Threading.Tasks.Task WaitUntil( Func<bool> condition, float timeoutSeconds )
	{
		var until = Time.NowDouble + timeoutSeconds;
		while ( !condition() && Time.NowDouble < until )
			await Task.Frame();
	}
}
