#nullable disable
using System;
using Sandbox;

namespace Survival;

enum BotMoveStatus
{
	Idle,
	Moving,
	Arrived,
	Failed,
}

/// <summary>
/// The bot's hands on the keyboard and mouse. Walking: turn the view toward the next point and hold W (Shift on long legs),
/// jump a knee-high block, steer round a chest-high one, and work loose when it has not moved for two seconds. Driving a
/// vehicle: A / D until the nose points at the goal, then W. Looking: the view turns at a mouse-like rate toward the aim point.
/// Keys go through <see cref="GameInput.SimulateHeld"/> (held keys) and <see cref="GameInput.Simulate"/> (taps).
/// </summary>
sealed class BotMotor
{
	const float TurnDegreesPerSecond = 320f;
	const float StuckCheckSeconds = 2f;
	const float StuckMinMoveMeters = 0.6f;
	const int MaxRecoveries = 7;
	const float SprintAboveMeters = 14f;

	readonly BotRun _run;

	Vector3? _look;
	Vector3? _goal;
	float _arriveUnits;
	bool _allowWater;
	bool _sprint;

	/// <summary>Sprint even on a short leg (down to 1.5 m and nearly no stamina): running in on a snared deer before its
	/// 5 s root ends (sixth run: two of three snared deer got away while the bot crouch-walked 8 m). Set per tick.</summary>
	public bool Rush { get; set; }

	Vector3 _stuckRef;
	double _stuckRefAt;
	int _recoveries;
	double _recoverUntil;
	int _recoverMode;
	float _detourYaw;
	double _detourUntil;
	float _bestDistance;

	public BotMoveStatus Status { get; private set; } = BotMoveStatus.Idle;

	/// <summary>Horizontal metres left to the current goal.</summary>
	public float DistanceLeftMeters { get; private set; }

	public Vector3? Goal => _goal;

	public BotMotor( BotRun run ) => _run = run;

	BotBody Body => _run.Body;

	/// <summary>Point the view at a world point (applied whenever the bot is not walking somewhere).</summary>
	public void Look( Vector3 worldPoint ) => _look = worldPoint;

	public void ClearLook() => _look = null;

	/// <summary>Walk, never sprint (stalking prey: a sprint is loud).</summary>
	public bool Quiet { get; set; }

	/// <summary>
	/// Walk (or drive, when seated) to <paramref name="target"/> until within <paramref name="arriveMeters"/> horizontally.
	/// Calling it again with about the same target keeps the stuck counters, so a planner can call it every tick.
	/// </summary>
	public BotMoveStatus MoveTo( Vector3 target, float arriveMeters, bool allowWater = false )
	{
		var arrive = TerrainWorldUnits.MetersToEngine( Math.Max( 0.4f, arriveMeters ) );
		var sameGoal = _goal.HasValue && (_goal.Value - target).WithZ( 0f ).Length < TerrainWorldUnits.MetersToEngine( 3f );
		if ( !sameGoal )
		{
			_goal = target;
			_recoveries = 0;
			_stuckRef = Body.Position;
			_stuckRefAt = _run.Now;
			_bestDistance = float.MaxValue;
			Status = BotMoveStatus.Moving;
		}
		else
		{
			_goal = target;
		}

		_arriveUnits = arrive;
		_allowWater = allowWater;

		var flat = (target - Body.Position).WithZ( 0f ).Length;
		DistanceLeftMeters = TerrainWorldUnits.EngineToMeters( flat );
		if ( flat <= arrive )
		{
			Status = BotMoveStatus.Arrived;
			ReleaseMoveKeys();
		}
		else if ( Status == BotMoveStatus.Arrived )
		{
			Status = BotMoveStatus.Moving;
		}

		return Status;
	}

	/// <summary>Stop walking (keeps looking).</summary>
	public void Stop()
	{
		_goal = null;
		Status = BotMoveStatus.Idle;
		ReleaseMoveKeys();
	}

	public void StopAll()
	{
		Stop();
		_look = null;
		foreach ( var action in new[] { "Attack1", "Attack2", "Use", "HandHarvest", "Jump", "Duck", "Run", "Grapple" } )
			GameInput.StopSimulating( action );
	}

	/// <summary>A tap: the action goes down for <paramref name="seconds"/> as a fresh press.</summary>
	public void Tap( string action, float seconds = 0.08f ) => GameInput.Simulate( action, seconds );

	/// <summary>Hold the action (extend each tick); one press edge for the whole hold.</summary>
	public void Hold( string action, float seconds = 0.2f ) => GameInput.SimulateHeld( action, seconds );

	public void Release( string action ) => GameInput.StopSimulating( action );

	void ReleaseMoveKeys()
	{
		GameInput.StopSimulating( "Forward" );
		GameInput.StopSimulating( "Backward" );
		GameInput.StopSimulating( "Left" );
		GameInput.StopSimulating( "Right" );
		GameInput.StopSimulating( "Run" );
	}

	/// <summary>The view is within <paramref name="degrees"/> of looking straight at <paramref name="point"/>.</summary>
	public bool IsLookingAt( Vector3 point, float degrees = 6f )
	{
		var controller = Body.Controller;
		if ( controller is null )
			return false;

		var want = Rotation.LookAt( point - Body.Eye ).Angles();
		var have = controller.EyeAngles;
		return MathF.Abs( Angles.NormalizeAngle( want.yaw - have.yaw ) ) <= degrees
		       && MathF.Abs( Angles.NormalizeAngle( want.pitch - have.pitch ) ) <= degrees * 1.5f;
	}

	public void Tick( float dt )
	{
		var controller = Body.Controller;
		if ( controller is null || !controller.IsValid() )
			return;

		// The pawn cannot act on keys in a menu, in bed, in the pod or on the death screen: let go and wait.
		if ( Body.MenuOpen || Body.InPod || Body.DeathScreenUp )
		{
			ReleaseMoveKeys();
			return;
		}

		if ( Body.IsSeated )
		{
			TickDriving( dt );
			return;
		}

		if ( _goal.HasValue && Status == BotMoveStatus.Moving )
			TickWalking( dt );
		else if ( _look.HasValue )
			TurnToward( _look.Value, dt );
	}

	// ---- Walking --------------------------------------------------------------------------------------------------------

	void TickWalking( float dt )
	{
		var pos = Body.Position;
		var goal = _goal.Value;
		var flat = (goal - pos).WithZ( 0f );
		var dist = flat.Length;
		DistanceLeftMeters = TerrainWorldUnits.EngineToMeters( dist );
		if ( dist <= _arriveUnits )
		{
			Status = BotMoveStatus.Arrived;
			ReleaseMoveKeys();
			return;
		}

		var now = _run.Now;
		if ( dist < _bestDistance - TerrainWorldUnits.MetersToEngine( 1.5f ) )
		{
			_bestDistance = dist;
			_recoveries = Math.Max( 0, _recoveries - 1 );
		}

		var yaw = MathF.Atan2( flat.y, flat.x ).RadianToDegree();
		if ( now < _detourUntil )
			yaw += _detourYaw;
		else
			yaw = AvoidObstacles( pos, yaw );

		// Look a little down the path so the camera ray finds the ground the way a player's does.
		var aim = pos + Rotation.FromYaw( yaw ).Forward * TerrainWorldUnits.MetersToEngine( 6f ) + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.2f );
		TurnToward( aim, dt );

		if ( now < _recoverUntil )
		{
			TickRecovery();
			return;
		}

		Hold( "Forward", 0.25f );
		var stamina01 = Body.Vitals is null || Body.Vitals.CurrentStaminaMax <= 0f ? 1f : Body.Vitals.CurrentStamina / Body.Vitals.CurrentStaminaMax;
		_sprint = !Quiet && (Rush ? DistanceLeftMeters > 1.5f && stamina01 > 0.05f : DistanceLeftMeters > SprintAboveMeters && stamina01 > 0.35f);
		if ( _sprint )
			Hold( "Run", 0.25f );
		else
			GameInput.StopSimulating( "Run" );

		if ( now - _stuckRefAt >= StuckCheckSeconds )
		{
			var moved = TerrainWorldUnits.EngineToMeters( (pos - _stuckRef).WithZ( 0f ).Length );
			_stuckRef = pos;
			_stuckRefAt = now;
			if ( moved < StuckMinMoveMeters )
				BeginRecovery();
		}
	}

	/// <summary>Knee-high block ahead: jump. Chest-high or water ahead: the first clear heading within ±100°.</summary>
	float AvoidObstacles( Vector3 pos, float yaw )
	{
		var scene = _run.Scene;
		var pawn = Body.Pawn;
		var ahead = TerrainWorldUnits.MetersToEngine( 1.4f );
		var knee = Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.45f );
		var chest = Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.4f );

		bool Blocked( float testYaw )
		{
			var dir = Rotation.FromYaw( testYaw ).Forward;
			var chestHit = scene.Trace.Ray( pos + chest, pos + chest + dir * ahead ).IgnoreGameObjectHierarchy( pawn ).Run();
			if ( chestHit.Hit )
				return true;

			if ( !_allowWater && !_run.World.IsWalkable( pos + dir * TerrainWorldUnits.MetersToEngine( 4f ) ) )
				return true;

			return false;
		}

		var forward = Rotation.FromYaw( yaw ).Forward;
		var kneeHit = scene.Trace.Ray( pos + knee, pos + knee + forward * ahead ).IgnoreGameObjectHierarchy( pawn ).Run();
		if ( !Blocked( yaw ) )
		{
			if ( kneeHit.Hit && Body.Controller.IsOnGround )
				Tap( "Jump", 0.1f );
			return yaw;
		}

		foreach ( var offset in new[] { 35f, -35f, 70f, -70f, 100f, -100f } )
		{
			if ( Blocked( yaw + offset ) )
				continue;

			_detourYaw = offset;
			_detourUntil = _run.Now + 1.2;
			return yaw + offset;
		}

		return yaw;
	}

	void BeginRecovery()
	{
		_recoveries++;
		_run.Journal.Problem( "stuck", $"at {Fmt( Body.Position )} heading for {Fmt( _goal ?? Body.Position )}" );
		if ( _recoveries > MaxRecoveries )
		{
			Status = BotMoveStatus.Failed;
			ReleaseMoveKeys();
			return;
		}

		_recoverMode = (_recoverMode + 1) % 4;
		_recoverUntil = _run.Now + 1.1;
		_detourYaw = (_recoverMode % 2 == 0 ? 1f : -1f) * (60f + 15f * _recoveries);
		_detourUntil = _recoverUntil + 1.5;
		ReleaseMoveKeys();
	}

	void TickRecovery()
	{
		switch ( _recoverMode )
		{
			case 0:
				Hold( "Forward" );
				Tap( "Jump", 0.15f );
				break;
			case 1:
				Hold( "Left" );
				Tap( "Jump", 0.15f );
				break;
			case 2:
				Hold( "Right" );
				Tap( "Jump", 0.15f );
				break;
			default:
				Hold( "Backward" );
				break;
		}
	}

	// ---- Driving ---------------------------------------------------------------------------------------------------------

	void TickDriving( float dt )
	{
		var vehicle = Body.Movement?.SeatedVehicle;
		if ( vehicle is null || !vehicle.IsValid() || !_goal.HasValue || Status != BotMoveStatus.Moving )
		{
			ReleaseMoveKeys();
			return;
		}

		var pos = vehicle.WorldPosition;
		var flat = (_goal.Value - pos).WithZ( 0f );
		var dist = flat.Length;
		DistanceLeftMeters = TerrainWorldUnits.EngineToMeters( dist );
		if ( dist <= _arriveUnits )
		{
			Status = BotMoveStatus.Arrived;
			ReleaseMoveKeys();
			return;
		}

		var wantYaw = MathF.Atan2( flat.y, flat.x ).RadianToDegree();
		var haveYaw = vehicle.WorldRotation.Yaw();
		var diff = Angles.NormalizeAngle( wantYaw - haveYaw );

		GameInput.StopSimulating( "Left" );
		GameInput.StopSimulating( "Right" );
		if ( diff > 8f )
			Hold( "Left" );
		else if ( diff < -8f )
			Hold( "Right" );

		if ( MathF.Abs( diff ) < 40f )
			Hold( "Forward" );
		else
			GameInput.StopSimulating( "Forward" );

		var now = _run.Now;
		if ( now - _stuckRefAt >= StuckCheckSeconds * 2f )
		{
			var moved = TerrainWorldUnits.EngineToMeters( (pos - _stuckRef).WithZ( 0f ).Length );
			_stuckRef = pos;
			_stuckRefAt = now;
			if ( moved < StuckMinMoveMeters && MathF.Abs( diff ) < 40f )
			{
				_recoveries++;
				_run.Journal.Problem( "vehicle_stuck", $"at {Fmt( pos )}" );
				if ( _recoveries > MaxRecoveries )
				{
					Status = BotMoveStatus.Failed;
					ReleaseMoveKeys();
				}
			}
		}
	}

	// ---- Looking --------------------------------------------------------------------------------------------------------

	void TurnToward( Vector3 point, float dt )
	{
		var controller = Body.Controller;
		var want = Rotation.LookAt( point - Body.Eye ).Angles();
		var have = controller.EyeAngles;
		var step = TurnDegreesPerSecond * Math.Max( dt, 0.001f );
		var dy = Math.Clamp( Angles.NormalizeAngle( want.yaw - have.yaw ), -step, step );
		var dp = Math.Clamp( Angles.NormalizeAngle( want.pitch - have.pitch ), -step, step );
		controller.EyeAngles = new Angles( Math.Clamp( have.pitch + dp, -80f, 80f ), have.yaw + dy, 0f );
	}

	static string Fmt( Vector3 enginePos )
	{
		var m = TerrainWorldUnits.EngineToMeters( enginePos );
		return $"({m.x:0}, {m.y:0})";
	}
}
