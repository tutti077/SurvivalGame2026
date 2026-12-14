using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Scavs and water (Mark 2026-12-01): they do not wander into it, but they follow a player out there once alerted —
/// across the top, then under after a player who dives. The swimming itself is <see cref="EntityLocomotion"/>
/// (EntityLocomotion.Swim.cs); this is what the brain does about water:
///
/// - <b>Wander</b>: a leg whose goal or straight line is in water deeper than <see cref="WanderWetDepthMeters"/> is
///   thrown away (<see cref="IsWanderLegWet"/>, checked when the leg is picked); a wanderer that still finds itself
///   in water turns back to where it last stood dry.
/// - <b>Chase from land</b> (<see cref="TickChaseIntoWater"/>): the target is in water — path to the water's edge on
///   the line to them, then wade straight in until the water takes the body.
/// - <b>Swimming</b> (<see cref="TickSwim"/>): hunting = swim at the target and dive for them, swinging when in reach;
///   searching = swim to the search spot on top; anything calm = swim back to shore.
/// </summary>
public sealed partial class EntityBrain
{
	/// <summary>Wander legs avoid water deeper than this (a puddle-deep ford is still walked).</summary>
	const float WanderWetDepthMeters = 0.3f;
	const int WanderDryPickAttempts = 4;
	/// <summary>A target with this much water over its feet is "in the water" (swimming, or standing chest-deep).</summary>
	const float TargetInWaterDepthMeters = 0.9f;
	/// <summary>Chasing into water: how far along the line to the target the water's edge is looked for, and the sample step.</summary>
	const float ShoreScanMaxMeters = 60f, ShoreScanStepMeters = 2f;
	/// <summary>Within this of the water's edge it stops pathing and wades straight at the target.</summary>
	const float WadeStartMeters = 5f;
	const double TargetWaterCheckSeconds = 0.5;

	/// <summary>A swimmer starts a swing only this level with the target (units), and breaks off past the second.</summary>
	const float SwimStrikeLevelUnits = 14f, SwimStrikeLeaveLevelUnits = 30f;

	/// <summary>On foot: always. Swimming: only once it is level with the target, so a flat swing does not pass over a diver.</summary>
	bool IsSwimLevelWith( GameObject target, float toleranceUnits ) =>
		Locomotion is not { IsSwimming: true } || (target.IsValid() && Locomotion.IsAtSwimHeightOf( target.WorldPosition, toleranceUnits ));

	double _nextTargetWaterCheckAt;
	bool _targetInWater;
	bool _hasShorePoint;
	Vector3 _shorePoint;
	bool _wading;

	/// <summary>Water deeper than <see cref="WanderWetDepthMeters"/> over a ground point.</summary>
	bool IsWetGround( Vector3 groundPoint ) =>
		WaterProbe.TryGetSurfaceZ( Scene, groundPoint + Vector3.Up * 8f, out var surfaceZ )
		&& surfaceZ - groundPoint.z > TerrainWorldUnits.MetersToEngine( WanderWetDepthMeters );

	/// <summary>Ground point under an XY (meshed terrain height; in a scene without terrain, <paramref name="fallbackZ"/>).</summary>
	Vector3 GroundAt( Vector3 point, float fallbackZ )
	{
		Locomotion ??= Components.Get<EntityLocomotion>();
		return Locomotion is not null && Locomotion.TrySampleTerrainGroundZ( point, out var z ) ? point.WithZ( z ) : point.WithZ( fallbackZ );
	}

	/// <summary>A wander leg that ends in water or crosses it on the straight line (goal + two points along it).</summary>
	bool IsWanderLegWet( Vector3 origin, Vector3 goal )
	{
		if ( IsWetGround( goal ) )
			return true;

		for ( var i = 1; i <= 2; i++ )
		{
			var along = Vector3.Lerp( origin, goal, i / 3f );
			if ( IsWetGround( GroundAt( along, along.z ) ) )
				return true;
		}

		return false;
	}

	/// <summary>Wandering and standing in water: walk back to where it last stood dry. True when it re-aimed the leg.</summary>
	bool TickWanderOutOfWater()
	{
		if ( Locomotion is null || !Locomotion.CanSwim || !Locomotion.HasLastDryPosition
		     || Locomotion.WaterDepthUnits <= TerrainWorldUnits.MetersToEngine( WanderWetDepthMeters ) )
			return false;

		var dry = Locomotion.LastDryPosition;
		if ( Vector3.DistanceBetween( _wanderGoal.WithZ( 0f ), dry.WithZ( 0f ) ) < 8f )
			return false;

		_wanderGoal = dry;
		_wanderStuckSince = 0d;
		_needsImmediatePathCheck = true;
		if ( IsNavAgentReady() )
			Agent.MoveTo( _wanderGoal );
		return true;
	}

	bool IsTargetInWater( GameObject target )
	{
		if ( !target.IsValid() )
			return false;

		if ( target.Components.Get<PlayerController>() is { IsValid: true, IsSwimming: true } )
			return true;

		var feet = target.WorldPosition;
		return WaterProbe.TryGetSurfaceZ( Scene, feet + Vector3.Up * 40f, out var surfaceZ )
		       && surfaceZ - feet.z > TerrainWorldUnits.MetersToEngine( TargetInWaterDepthMeters );
	}

	/// <summary>Walk the straight line to the target and remember the last dry point before the water starts.</summary>
	void ScanForShore( Vector3 targetPos )
	{
		_hasShorePoint = false;
		var from = GameObject.WorldPosition;
		var to = (targetPos - from).WithZ( 0f );
		var length = Math.Min( to.Length, TerrainWorldUnits.MetersToEngine( ShoreScanMaxMeters ) );
		if ( length < 1f )
			return;

		var dir = to.Normal;
		var step = TerrainWorldUnits.MetersToEngine( ShoreScanStepMeters );
		var lastDry = from;
		for ( var d = step; d <= length; d += step )
		{
			var ground = GroundAt( from + dir * d, from.z );
			if ( IsWetGround( ground ) )
			{
				_shorePoint = lastDry;
				_hasShorePoint = true;
				return;
			}

			lastDry = ground;
		}
	}

	/// <summary>
	/// Chasing on foot a target that is in the water. Far from the water: path to its edge on the line to the target.
	/// At the edge (or already standing in water): take the body from the agent and wade straight at them — the nav
	/// has nothing to say about open water — until <see cref="EntityLocomotion.IsSwimming"/> takes over. True while
	/// this owns the chase movement.
	/// </summary>
	bool TickChaseIntoWater( float dist )
	{
		if ( Locomotion is null || !Locomotion.CanSwim || !_target.IsValid() )
			return false;

		var now = Time.NowDouble;
		if ( now >= _nextTargetWaterCheckAt )
		{
			_nextTargetWaterCheckAt = now + TargetWaterCheckSeconds;
			_targetInWater = IsTargetInWater( _target );
			if ( _targetInWater && !_wading )
				ScanForShore( _target.WorldPosition );
		}

		if ( !_targetInWater )
		{
			EndWade();
			return false;
		}

		var here = GameObject.WorldPosition;
		var inWater = Locomotion.WaterDepthUnits > 0f;
		var atEdge = _hasShorePoint
			&& Vector3.DistanceBetween( here.WithZ( 0f ), _shorePoint.WithZ( 0f ) ) <= TerrainWorldUnits.MetersToEngine( WadeStartMeters );

		if ( _wading || inWater || atEdge )
		{
			if ( !_wading )
			{
				_wading = true;
				if ( Agent is not null && Agent.IsValid() )
				{
					Agent.Stop();
					Agent.UpdatePosition = false;
				}

				Locomotion.DetachAgent();
			}

			// A swing in flight plants the feet, as on land.
			if ( EntityCombat is not { IsMovementLocked: true } )
				StepBodyToward( _target.WorldPosition, AttackRange * 0.8f, Math.Max( 160f, ChaseMoveSpeed ) );
			return true;
		}

		// Still on dry land, away from the edge: the mesh routes round trees and rocks to the water.
		var goal = _hasShorePoint ? _shorePoint : _target.WorldPosition.WithZ( here.z );
		if ( now >= _nextChaseThinkAt && ShouldRunPathCheck( dist ) )
		{
			_nextChaseThinkAt = now + ChaseThinkInterval;
			TryIssueNavMove( ProjectSearchPointToNav( goal ), 0f, ClosePathCheckInterval, LiveChaseRepathMoveThreshold );
		}

		return true;
	}

	/// <summary>Hand the body back to the agent after wading (the target left the water, or the state changed).</summary>
	void EndWade()
	{
		if ( !_wading )
			return;

		_wading = false;
		if ( Locomotion is { IsSwimming: true } )
			return;   // the swim hands the body back itself when it lands

		if ( Agent is not null && Agent.IsValid() )
		{
			Agent.SetAgentPosition( GameObject.WorldPosition );
			Agent.UpdatePosition = true;
		}

		ResetChaseProgress();
		_needsImmediatePathCheck = true;
	}

	/// <summary>
	/// The body is swimming: the brain's movement is a swim goal, not a nav path. Hunting and searching are handled
	/// here in full; fleeing, returning to the camp and raiding keep their own tick (timers, goals) and only get
	/// their goal swum at. True when the state tick must not run this frame.
	/// </summary>
	bool TickSwim()
	{
		if ( Locomotion is not { IsSwimming: true } )
			return false;

		_wading = false;
		_manualChaseSince = -1d;

		switch ( _state )
		{
			case EnemyAiState.Chasing:
			case EnemyAiState.Breaching:
				TickSwimChase();
				return true;
			case EnemyAiState.Attacking:
				TickSwimAttack();
				return true;
			case EnemyAiState.Searching:
				TickSwimSearch();
				return true;
			case EnemyAiState.Retreating:
				Locomotion.SetSwimGoal( _retreatGoal, fast: true, 0f, dive: false );
				return false;
			case EnemyAiState.Returning:
				Locomotion.SetSwimGoal( _returnGoal, fast: true, 0f, dive: false );
				return false;
			case EnemyAiState.Raiding:
				Locomotion.SetSwimGoal( LastNavGoal != default ? LastNavGoal : SwimShoreGoal(), fast: true, 0f, dive: false );
				return false;
			default:
				// Idle / wander: it has no business out here — back to where it walked in.
				Locomotion.SetLookTarget( null );
				Locomotion.SetSwimGoal( SwimShoreGoal(), fast: false, 0f, dive: false );
				return true;
		}
	}

	Vector3 SwimShoreGoal() =>
		Locomotion is { HasLastDryPosition: true } ? Locomotion.LastDryPosition : HomePosition;

	/// <summary>Hunting in the water: the same sight / trail clocks as <see cref="TickChasing"/>, the goal swum at and dived for.</summary>
	void TickSwimChase()
	{
		if ( _state == EnemyAiState.Breaching )
		{
			ClearBreachState();
			EnterState( EnemyAiState.Chasing, _target );
		}

		if ( !_target.IsValid() || !IsValidPlayerTarget( _target ) )
		{
			if ( TryFindVisiblePlayer( out var seen ) )
				_target = seen;
			else
			{
				LoseTrailToSearch();
				return;
			}
		}

		_alertMeter = _perception.AlertThreshold;
		_alertLocked = true;

		var now = Time.NowDouble;
		if ( HasChaseSight( _target ) )
			NoteSighting( _target );

		var unseen = now - _chaseLastSeenAt;
		if ( unseen >= _perception.ChaseLostLosSeconds )
		{
			LoseTrailToSearch();
			return;
		}

		// Sees them (or just did): the live position, under water too. Past that, where it last saw them.
		var tracking = unseen <= _perception.ChaseCommitLosSeconds;
		Locomotion.SetLookTarget( tracking ? _target : null );
		var goal = tracking ? _target.WorldPosition : _lastKnownPlayerPos;
		if ( !tracking
		     && Vector3.DistanceBetween( GameObject.WorldPosition.WithZ( 0f ), goal.WithZ( 0f ) ) <= WanderReachDistance )
		{
			LoseTrailToSearch();
			return;
		}

		Locomotion.SetSwimGoal( goal, fast: true, SwingReachUnits() * StrikeRingFraction + TargetBodyRadiusUnits, dive: true );
	}

	/// <summary>Fighting in the water: <see cref="TickAttacking"/> with the ring step swum instead of walked.</summary>
	void TickSwimAttack()
	{
		if ( !_target.IsValid() || !IsValidPlayerTarget( _target ) )
		{
			if ( EntityCombat is { IsMovementLocked: true } )
				return;

			if ( TryFindVisiblePlayer( out var seen ) )
				EnterState( EnemyAiState.Chasing, seen );
			else
				LoseTrailToSearch();
			return;
		}

		var dist = Vector3.DistanceBetween( GameObject.WorldPosition, _target.WorldPosition );
		var hasLos = HasChaseSight( _target );
		if ( hasLos )
			NoteSighting( _target );

		if ( EntityCombat.IsSwingInFlight || EntityCombat.IsWindingUp )
		{
			Locomotion.SetSwimGoal( _target.WorldPosition, fast: false, SwingReachUnits() * StrikeRingFraction + TargetBodyRadiusUnits, dive: true );
			EntityCombat.TickCombat( _target );
			return;
		}

		if ( Time.NowDouble - _chaseLastSeenAt >= _perception.ChaseLostLosSeconds )
		{
			LoseTrailToSearch();
			return;
		}

		if ( dist > AttackRange * LeaveAttackRangeFactor || !hasLos || !IsWithinMeleeVertical( _target )
		     || !IsSwimLevelWith( _target, SwimStrikeLeaveLevelUnits ) )
		{
			EnterState( EnemyAiState.Chasing, _target );
			return;
		}

		var ready = EntityCombat.IsReadyToSwing;
		var hasToken = ready && EntityAttackSlots.TryTakeToken( _target, this );
		EntityCombat.AttackPermitted = hasToken;
		var ring = SwingReachUnits() * (hasToken ? StrikeRingFraction : WaitRingFraction) + TargetBodyRadiusUnits;
		Locomotion.SetSwimGoal( _target.WorldPosition, fast: true, ring, dive: true );
		EntityCombat.TickCombat( _target );
	}

	/// <summary>Searching in the water: swim to the search spot on top and tread there until the search runs out.</summary>
	void TickSwimSearch()
	{
		if ( TryFindVisiblePlayer( out var seen ) )
		{
			EnterState( EnemyAiState.Chasing, seen );
			return;
		}

		if ( !_hasSearchGoal )
			FreezeSearchGoalFromStimulus();

		if ( Time.NowDouble >= _searchEndsAt )
		{
			DropChaseToIdle();
			return;
		}

		Locomotion.SetLookTarget( null );
		Locomotion.SetSwimGoal( _searchGoal, fast: false, WanderReachDistance * 0.5f, dive: false );
	}
}
