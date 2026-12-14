using System;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>chamber_demo [time scale] [rounds]</c> (play mode): a scripted <c>basicplayer</c> clone (<see cref="BlockDemo.SpawnPawn"/>)
/// stands in front of the local pawn and swings right, left and overhead at it, a few seconds apart, so the chamber
/// window (PlayerCombat.ChamberWindow.cs) can be seen and practised: <b>Chamber training</b> is on while it runs (the
/// setting is put back after), so the incoming arrow turns blue when a mirrored tap chambers the blow. Logs
/// <c>[ChamberDemo] window</c> as the arrow turns blue. Not a test - nothing is checked.
/// </summary>
public sealed class ChamberDemo : Component
{
	const string Tag = "[ChamberDemo]";
	const string AttackerName = "ChamberDemo_Attacker";

	static ChamberDemo _running;

	/// <summary>The attacker stands this share of its class reach away (a blow that lands on a pawn that does nothing).</summary>
	const float DistanceOfReach = 0.7f;

	float _timeScale = 1f;
	int _rounds = 1;
	GameObject _attackerGo;
	PlayerCombat _attacker;
	PlayerCombat _me;
	ushort _intentSequence;
	float _previousTimeScale = 1f;
	bool _previousTraining;

	[ConCmd( "chamber_demo" )]
	public static void ConCmdChamberDemo( float timeScale = 1f, int rounds = 1 )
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
		go.Name = "ChamberDemo";
		go.NetworkMode = NetworkMode.Never;
		_running = go.Components.Create<ChamberDemo>( false );
		_running._timeScale = Math.Clamp( timeScale, 0.02f, 1f );
		_running._rounds = Math.Clamp( rounds, 1, 20 );
		_running.Enabled = true;
	}

	protected override void OnStart() => _ = RunAsync();

	protected override void OnDestroy()
	{
		_attackerGo?.Destroy();
		CombatControlSettings.SetChamberTraining( _previousTraining );
		if ( Scene.IsValid() )
			Scene.TimeScale = _previousTimeScale;
	}

	async System.Threading.Tasks.Task RunAsync()
	{
		_previousTraining = CombatControlSettings.ChamberTraining;
		_previousTimeScale = Scene.TimeScale;
		try
		{
			foreach ( var pc in Scene.GetAllComponents<PlayerCombat>() )
			{
				if ( pc.IsLocalCombatDriver() && !pc.IsEntityFighter && !pc.GameObject.Tags.Has( "test_pawn" ) )
				{
					_me = pc;
					break;
				}
			}

			if ( _me is null )
			{
				Log.Warning( $"{Tag} no local pawn." );
				return;
			}

			if ( CombatAuthority.Instance is null || !CombatAuthority.Instance.IsValid() )
				GameObject.Components.Create<CombatAuthority>();

			_attackerGo = BlockDemo.SpawnPawn( AttackerName );
			_attacker = _attackerGo?.Components.Get<PlayerCombat>();
			if ( _attacker is null )
			{
				Log.Warning( $"{Tag} could not clone the pawn." );
				return;
			}

			var armed = false;
			var until = Time.NowDouble + 2.0;
			while ( !armed && Time.NowDouble < until )
			{
				await Task.Frame();
				armed = BlockDemo.EquipWeapon( _attackerGo );
			}

			if ( !armed )
			{
				Log.Warning( $"{Tag} could not arm the attacker." );
				return;
			}

			CombatControlSettings.SetChamberTraining( true );
			Scene.TimeScale = _timeScale;
			for ( var round = 0; round < _rounds; round++ )
			{
				foreach ( var type in new[] { MeleeAttackTypes.Right, MeleeAttackTypes.Left, MeleeAttackTypes.Forward } )
					await Blow( type );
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

	/// <summary>Stand in front of the local pawn, facing it, and throw one light blow of <paramref name="attackType"/>.</summary>
	async System.Threading.Tasks.Task Blow( byte attackType )
	{
		var until = Time.NowDouble + 3.0;
		while ( (_attacker.ServerHasActiveMeleeAttackAction || _attacker.IsCombatActionLocked) && Time.NowDouble < until )
			await Task.Frame();

		_attacker.TestResetExchange();
		var meForward = _me.GameObject.WorldRotation.Forward.WithZ( 0f );
		meForward = meForward.LengthSquared < 1e-6f ? Vector3.Forward : meForward.Normal;
		var distance = Math.Max( 24f, _attacker.GetMeleeAttackRangeUnits( attackType ) * DistanceOfReach );
		var at = _me.GameObject.WorldPosition + meForward * distance;
		var facing = Rotation.LookAt( -meForward, Vector3.Up );
		_attackerGo.Components.Get<PlayerVitals>()?.HostArenaRestoreAndTeleport( at, facing );
		if ( _attackerGo.Components.Get<PlayerController>( FindMode.EverythingInSelf ) is { } controller )
			controller.EyeAngles = new Angles( 0f, facing.Yaw(), 0f );
		_attackerGo.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
		await Task.DelaySeconds( 0.6f );

		Swing( attackType );
		Log.Info( $"{Tag} {MeleeAttackTypes.Label( attackType )} - chamber it with {MeleeAttackTypes.Label( MeleeAttackTypes.Mirror( attackType ) )}" );

		var shown = false;
		var end = Time.NowDouble + 2.0;
		while ( Time.NowDouble < end && _attacker.ServerHasActiveMeleeAttackAction )
		{
			if ( !shown && _me.TryGetIncomingAttack( out _, out var cue ) && (cue & IncomingAttackCue.ChamberWindow) != 0 )
			{
				shown = true;
				Log.Info( $"{Tag} window" );
			}

			await Task.Frame();
		}

		await Task.DelaySeconds( 1.2f );
	}

	/// <summary>A light click along the attacker's facing, submitted the way a client's intent reaches the host.</summary>
	void Swing( byte attackType )
	{
		var go = _attackerGo;
		var rot = go.WorldRotation;
		var view = rot.Forward;
		var cam = go.WorldPosition + Vector3.Up * 64f;
		var now = RealTime.GlobalNow;
		var flat = new Vector2( view.x, view.z );
		flat = flat.LengthSquared < 1e-8f ? new Vector2( 0f, 1f ) : flat.Normal;
		var dir = SwingDirs.Up;
		foreach ( var d in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
		{
			if ( _attacker.ResolveAttackTypeFromCursorDir( d ) == attackType )
			{
				dir = d;
				break;
			}
		}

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
			AttackType = attackType,
			CombatBasisYawDegrees = rot.Angles().yaw,
			CombatBasisPitchDegrees = 0f,
			ComboStep = 1
		};

		CombatAuthority.Instance.ValidateAndApplyPrimaryMelee( go, intent );
		_attacker.HostNotePrimaryAttackReleased( intent.IntentSequence );
	}
}
