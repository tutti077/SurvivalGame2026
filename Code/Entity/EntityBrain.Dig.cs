using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Digging in to a player under the ground (T-038, Mark 2026-12-02: "If theres no walking path from the feral spawn to the
/// player base (because its underground) then I want the scavs to pathfind the easiest route in, and dig a hole. I dont want
/// random holes everywhere so path finding through dirt should be the most expensive").
/// <para>
/// A chasing scav whose target has had ground over its head for <see cref="DigAfterBlockedSeconds"/> asks
/// <see cref="DigRoutePlanner"/> for the cheapest way in (air nearly free, dirt and rock dear, bedrock and harder rock walls),
/// walks on nav to where the route leaves the open surface, then follows it cell by cell with the nav agent detached
/// (the nav mesh does not know dug ground): a cell that is still ground is swung at like a breach piece, and every finished
/// swing is one host chip through <see cref="TerrainWorldManager.RequestChip"/> — the same edit path, edit log and
/// replication as the player's pickaxe, so the hole is a permanent world change. A build piece the body clips on the way is
/// hit until it breaks. In reach of the player it fights there; the player moving off the route re-plans (≥ 2 s apart).
/// It is a sub-mode of <see cref="EnemyAiState.Breaching"/> (the hunt continuing behind cover); any other state ends it.
/// Checks run on the think cadence or 1 s, never a world trace per frame.
/// </para>
/// <para>
/// Raiders dig to the bed (Mark 2026-12-02: "make the raiders dig underground to find the bed, doesn't matter if a player
/// is there or not it's a raid! Normal scavs won't dig unless alerted though"): near a bed that is under the ground and that
/// nav does not reach, a raider plans to the bed instead of a player and runs the same dig inside
/// <see cref="EnemyAiState.Raiding"/>; at the bed it hits it. At most <see cref="MaxRaidDiggersPerBed"/> raiders cut new
/// ground toward one bed — the rest wait by it and walk in once a tunnel is open (their plans route through it for free).
/// Once the dug area is rebaked (<see cref="BuildNavMeshSync.NotifyGroundEdited"/>, 10 s after the digging there stops) and
/// a nav path reaches the goal, the dig hands back to nav: scavs walk out of the hole, chase someone else, go home.
/// </para>
/// <para>
/// The tunnel gets nav (Mark 2026-12-02: "I want the scav dugged tunnels to get nav and to allow scavs to go up/down them
/// easily"): the chips alone left a round 1.4 m bore whose floor stepped 1 m a node - Recast found no floor wide enough for
/// the agent (radius 0.4 m, height 1.6 m) and no step it could climb, so the tunnel never meshed. Once a node that was
/// ground is open the scav lays the stretch into it (<see cref="ShapeDugSegment"/>): one plane stroke of
/// <see cref="DigTunnelRadiusMeters"/> whose floor is the route's own ramp (cut above, dips filled), run on a metre into the
/// room / cave it breaks into; the planner keeps dug ramps straight (turns on the level only). The dug-ground rebake meshes
/// it; the dig hands back to nav when a path reaches the goal - also while fighting in the hole. An alerted scav keeps on a
/// player who went under the ground (<see cref="DigHoldsChase"/>) instead of losing them at the hole. <c>dig_test</c>
/// (Code/Entity/Tests/DigTest.cs) guards all of it.
/// </para>
/// <para>
/// Walking out: a hole the rebake has not reached yet (or an old chip-only tunnel) is a nav island.
/// A calm scav (idle, wander, search, returning) that stands under the ground and cannot reach home on nav (or whose home is itself
/// under the ground - a raid straggler's) plans the reverse route with the same planner (<see cref="TickDigExit"/>: from its feet
/// out to the cheapest open-surface spot toward home, the existing tunnel nearly free), walks it off nav and hands back to nav on
/// the surface. A chasing scav under the ground whose target is on the surface digs / walks to the target the same way.
/// </para>
/// </summary>
public sealed partial class EntityBrain
{
	[Property, Group( "Dig" ), Title( "Dig to an underground player" ), Description( "A chasing scav whose target is under the ground plans the cheapest way in and digs the rest (T-038)." )]
	public bool CanDig { get; set; } = true;

	[Property, Group( "Dig" ), Title( "Target underground before digging (seconds)" )]
	public float DigAfterBlockedSeconds { get; set; } = 5f;

	[Property, Group( "Dig" ), Title( "Dirt cost per cell (walk metres)" ), Description( "A 1 m cell of topsoil the route digs costs this many metres of walking. Per Mark dirt is the most expensive way: the route uses any opening first." )]
	public float DigDirtCostPerCell { get; set; } = 20f;

	[Property, Group( "Dig" ), Title( "Rock cost per cell (walk metres)" ), Description( "A 1 m cell of the rock layers (and pockets) under the topsoil." )]
	public float DigRockCostPerCell { get; set; } = 30f;

	[Property, Group( "Dig" ), Title( "Pickaxe tier" ), Description( "The scavs dig what this pickaxe tier chips (data/underground.json): 1 = the flint / scrap pickaxe — topsoil and the upper rock layer, never the deep rock or bedrock." )]
	public int DigPickaxeTier { get; set; } = 1;

	[Property, Group( "Dig" ), Title( "Chip radius (m)" ), Description( "Each swing's chip: a 1.4 m wide, 0.75 m deep bite at the foot or head cell that opens the way; the walkable tunnel is then cleared to Tunnel radius." )]
	public float DigChipRadiusMeters { get; set; } = 0.7f;

	[Property, Group( "Dig" ), Title( "Chip depth (m)" )]
	public float DigChipDepthMeters { get; set; } = 0.75f;

	[Property, Group( "Dig" ), Title( "Tunnel radius (m)" ), Description( "Once a dug node is open the scav lays the stretch into it as tunnel: a plane stroke of this radius whose floor is the route's ramp (at most 45 deg), ground cut 2 r + 1 m above it. 1.2 m: 2.4 m wide, 3.4 m tall - room for the nav agent (0.8 m wide, 1.6 m tall) after Recast's edge erosion." )]
	public float DigTunnelRadiusMeters { get; set; } = 1.2f;

	enum DigPhase { None, Planning, WalkToEntry, Tunnel }

	/// <summary>How often the dig re-asks whether the target is still underground / still where the route goes.</summary>
	const float DigRecheckSeconds = 1f;
	/// <summary>Plans at least this far apart.</summary>
	const float DigReplanMinSeconds = 2f;
	/// <summary>The target moved this far (units) from the planned goal: plan again.</summary>
	const float DigReplanMoveUnits = 120f;
	/// <summary>Swings at one cell before treating it as open (a chip that missed the sample point).</summary>
	const int DigMaxSwingsPerCell = 4;
	/// <summary>Arrival at a route node (flat units).</summary>
	const float DigNodeArrive = 14f;
	/// <summary>Arrival at the route's surface entry before the tunnel starts (flat units).</summary>
	const float DigEntryArrive = 48f;
	/// <summary>Walking to the entry on nav for longer than this: start the tunnel from where we are.</summary>
	const float DigEntryTimeoutSeconds = 30f;
	/// <summary>No progress toward an open node for this long: a piece / corner is in the way.</summary>
	const float DigStuckSeconds = 2.5f;
	/// <summary>How often the next node's cells are re-read (after a chip lands).</summary>
	const float DigProbeSeconds = 0.25f;
	/// <summary>Sweep height (units above the feet) while stepping up the ramp: head height, under a 2.2 m roof.</summary>
	const float DigClimbSweepHeight = 64f;
	/// <summary>Plans that found nothing in a row before the scav gives the target up and goes home.</summary>
	const int DigMaxFailedPlans = 2;
	/// <summary>How often a dig (or a raider by a buried bed) asks nav whether it reaches the goal now (one path query).</summary>
	const float DigNavCheckSeconds = 3f;
	/// <summary>A nav path counts as reaching the goal when both its ends are this close to the body / the goal (units).</summary>
	const float DigNavReachSlack = 64f;
	/// <summary>Raiders cutting new ground toward one bed at once; the rest wait for their tunnel.</summary>
	const int MaxRaidDiggersPerBed = 2;
	/// <summary>A raider that could not dig (bed full of diggers, no way in) asks again after this long.</summary>
	const float RaidDigRetrySeconds = 4f;
	/// <summary>How often a calm scav checks whether it is stuck under the ground (one height read; a path query when it is).</summary>
	const float DigExitCheckSeconds = 4f;
	/// <summary>An alerted scav keeps chasing a player under the ground this long past losing sight of them (<see cref="DigHoldsChase"/>).</summary>
	const float DigHuntUnseenSeconds = 30f;

	DigPhase _digPhase;
	DigRoutePlanner _digPlanner;
	readonly List<Vector3> _digRoute = new();
	int _digIndex;
	GameObject _digFace;
	/// <summary>The cell (engine, its centre) the current swings chip; null = the next node is open.</summary>
	Vector3? _digCell;
	Vector3 _digCellDir;
	int _digSwingsOnCell;
	double _digBlockedSince;
	double _nextDigRecheckAt;
	double _digPlanStartedAt;
	double _digPhaseStartedAt;
	double _nextDigProbeAt;
	Vector3 _digPlannedGoal;
	Vector3 _digProgressPos;
	double _digProgressAt;
	BuildPiece _digBlockPiece;
	bool _digDetached;
	/// <summary>The current cell is a stuck bite (not a route cell): the probe leaves it alone until its swing lands.</summary>
	bool _digStuckChip;
	/// <summary>Per route node: it was ground when planned and is not cleared as tunnel yet (<see cref="ShapeDugSegment"/>).</summary>
	readonly List<bool> _digToShape = new();
	int _digFailedPlans;
	TerrainWorldManager _digTerrain;
	/// <summary>Raid dig: the bed this raider digs to (null = digging to the chase target).</summary>
	BuildBed _digBed;
	double _nextDigNavCheckAt;
	double _nextRaidDigCheckAt;
	/// <summary>Walking out of the ground to the surface (calm states), not digging toward a goal.</summary>
	bool _digExit;
	/// <summary>Exit's last leg: from the open pit floor up to the nearest nav (planned like a target, not reversed).</summary>
	bool _digExitToNav;
	double _nextDigExitCheckAt;
	/// <summary>Raiders whose current route cuts new ground, by bed (scene-wide, host).</summary>
	static readonly List<EntityBrain> s_raidDiggers = new();

	public bool IsDigging => _digPhase != DigPhase.None;

	/// <summary>Where the dig goes: the raid's bed, else the chase target.</summary>
	GameObject DigGoal => _digBed is not null ? (_digBed.IsValid() ? _digBed.GameObject : null) : _target;

	void LogDig( string message )
	{
		if ( NavDebugCommands.TraceEnabled )
			Log.Info( $"[Dig] {GameObject.Name}: {message}" );
	}

	TerrainWorldManager DigTerrain()
	{
		if ( _digTerrain is { IsValid: true, Enabled: true } )
			return _digTerrain;
		_digTerrain = null;
		foreach ( var t in Scene.GetAllComponents<TerrainWorldManager>() )
		{
			if ( t.IsValid() && t.Enabled )
			{
				_digTerrain = t;
				break;
			}
		}
		return _digTerrain;
	}

	/// <summary>Ground over the head: the highest ground top at the pawn's xy is more than 2 m over its feet.</summary>
	bool IsUnderground( GameObject pawn ) => pawn.IsValid() && IsUndergroundAt( pawn.WorldPosition );

	bool IsUndergroundAt( Vector3 point )
	{
		var terrain = DigTerrain();
		if ( terrain is null )
			return false;
		var m = TerrainWorldUnits.EngineToMeters( point );
		var top = terrain.TopSurfaceZMeters( m.x, m.y );
		return !float.IsNaN( top ) && top > m.z + 2f;
	}

	/// <summary>
	/// Calm states (before the state tick): stuck under the ground with no nav way home → walk out (true while it runs).
	/// The check is one height read every <see cref="DigExitCheckSeconds"/>; the path query only for a scav that is underground.
	/// </summary>
	bool TickDigExit()
	{
		var calm = _state is EnemyAiState.Idle or EnemyAiState.Wander or EnemyAiState.Searching or EnemyAiState.Returning;
		if ( _digExit )
		{
			if ( !calm )
			{
				EndDig();
				return false;
			}

			if ( TickDigHold( EntityCombat is { IsMovementLocked: true } ) )
				return true;
			TickDigPhase();
			return true;
		}

		if ( !CanDig || !calm || IsDigging )
			return false;
		var now = Time.NowDouble;
		if ( now < _nextDigExitCheckAt )
			return false;
		_nextDigExitCheckAt = now + DigExitCheckSeconds * Sandbox.Game.Random.Float( 0.8f, 1.25f );
		if ( !IsUnderground( GameObject ) )
		{
			// In the open on dug ground (a voxel column) but off nav: a pit floor. Climb to the nearest nav.
			var m = TerrainWorldUnits.EngineToMeters( GameObject.WorldPosition );
			if ( DigTerrain() is not { } terrain || !terrain.TrySampleVoxelWalkGroundMeters( m.x, m.y, m.z, out _ ) )
				return false;
			EndDig();
			_digExit = true;
			if ( StartDigExitToNav() )
				return true;
			EndDig();
			return false;
		}
		if ( !IsUndergroundAt( HomePosition ) && NavReaches( HomePosition ) )
			return false;

		EndDig();
		_digExit = true;
		LogDig( "under the ground with no nav way home — walking out" );
		StartDigExitPlan();
		return true;
	}

	/// <summary>
	/// The exit's last leg: the body is in the open but off nav (a dug pit's floor - its 1 m-step walls are not meshed). Plan to
	/// the nearest nav point like a target, digging a ramp up the wall if it must. False when nav is already underfoot.
	/// </summary>
	bool StartDigExitToNav()
	{
		var here = GameObject.WorldPosition;
		var nav = Scene.NavMesh?.GetClosestPoint( here );
		if ( nav is not { } onNav || (onNav - here).Length <= DigNavReachSlack || DigTerrain() is not { } terrain )
			return false;

		_digExitToNav = true;
		LogDig( $"in the open but {(onNav - here).Length:0}u off nav — climbing to it" );
		_digPlanner = new DigRoutePlanner( terrain, TerrainWorldUnits.EngineToMeters( onNav ), TerrainWorldUnits.EngineToMeters( here ), true,
			new DigRoutePlanner.Tuning( 1f, DigDirtCostPerCell, DigRockCostPerCell, DigPickaxeTier ) );
		_digPlannedGoal = onNav;
		_digPlanStartedAt = Time.NowDouble;
		SetDigPhase( DigPhase.Planning );
		_digCell = null;
		_digBlockPiece = null;
		return true;
	}

	/// <summary>The exit route: searched from our feet out to the cheapest open-surface spot, priced by the walk on to home.</summary>
	void StartDigExitPlan()
	{
		var terrain = DigTerrain();
		if ( terrain is null )
		{
			EndDig();
			return;
		}

		var feet = TerrainWorldUnits.EngineToMeters( GameObject.WorldPosition );
		// The ground surface over home: a raid straggler's home is the room itself, and the plan must end in the open.
		var home = TerrainWorldUnits.EngineToMeters( HomePosition );
		var homeTop = terrain.TopSurfaceZMeters( home.x, home.y );
		if ( !float.IsNaN( homeTop ) )
			home = home.WithZ( Math.Max( home.z, homeTop ) );
		_digPlanner = new DigRoutePlanner( terrain, feet, home, false,
			new DigRoutePlanner.Tuning( 1f, DigDirtCostPerCell, DigRockCostPerCell, DigPickaxeTier ) );
		_digPlannedGoal = GameObject.WorldPosition;
		_digPlanStartedAt = Time.NowDouble;
		SetDigPhase( DigPhase.Planning );
		_digCell = null;
		_digBlockPiece = null;
	}

	/// <summary>
	/// One nav path query: does the mesh reach <paramref name="goal"/> from where the body stands (both ends within
	/// <see cref="DigNavReachSlack"/>, not through a solid)? A body in an unbaked tunnel projects to the surface above it, and a
	/// buried goal projects up to the ground over it — neither counts.
	/// </summary>
	bool NavReaches( Vector3 goal ) => NavReaches( goal, out _ );

	/// <param name="why">Why not (for the dig log), empty when it does.</param>
	bool NavReaches( Vector3 goal, out string why )
	{
		why = string.Empty;
		if ( !Scene.IsValid() || Agent is null || !Agent.IsValid() )
		{
			why = "no agent";
			return false;
		}
		if ( BuildNavMeshSync.IsNavGenerating( Scene ) )
		{
			why = "nav rebuilding";
			return false;
		}
		var q = EntityChaseRouting.QueryPath( Scene, GameObject.WorldPosition, goal, Agent, NavProjectTier.Full );
		if ( !q.HasPath || q.Status != Sandbox.Navigation.NavMeshPathStatus.Complete )
		{
			why = q.HasPath ? $"path {q.Status}" : "no path";
			return false;
		}
		var startOff = Vector3.DistanceBetween( q.Points[0], GameObject.WorldPosition );
		var endOff = Vector3.DistanceBetween( q.Points[^1], goal );
		if ( startOff > DigNavReachSlack || endOff > DigNavReachSlack )
		{
			why = $"path ends {startOff:0}u / {endOff:0}u off";
			return false;
		}
		if ( PathCrossesSolidCached( q ) )
		{
			why = "path crosses solid";
			return false;
		}
		return true;
	}

	/// <summary>
	/// Raid think by a bed (no piece in hand): the bed is under the ground and nav does not reach it → dig to it (true).
	/// Asked at most every <see cref="DigNavCheckSeconds"/>.
	/// </summary>
	bool TickRaidDigDecision( BuildBed bed )
	{
		if ( !CanDig || bed is null || !bed.IsValid() )
			return false;
		var now = Time.NowDouble;
		if ( now < _nextRaidDigCheckAt )
			return false;
		_nextRaidDigCheckAt = now + DigNavCheckSeconds;
		if ( !IsUnderground( bed.GameObject ) || NavReaches( bed.GameObject.WorldPosition ) )
			return false;

		ClearBreachState();
		_digBed = bed;
		_digFailedPlans = 0;
		LogDig( $"the bed {bed.GameObject.Name} is under the ground — digging to it" );
		StartDigPlan();
		return true;
	}

	/// <summary>
	/// A chased player who went under the ground is out of sight at once (the ground hides them): an alerted scav keeps the
	/// hunt on them for up to <see cref="DigHuntUnseenSeconds"/> past the usual lost-sight time - long enough to decide to
	/// dig (<see cref="DigAfterBlockedSeconds"/>) or to follow them down a dug tunnel on nav - instead of losing the trail and
	/// wandering off above them.
	/// </summary>
	bool DigHoldsChase( double unseen )
		=> CanDig && _target.IsValid() && unseen < _perception.ChaseLostLosSeconds + DigHuntUnseenSeconds && IsUnderground( _target );

	/// <summary>
	/// Chase think: the target has been underground for <see cref="DigAfterBlockedSeconds"/> → plan a way in and start
	/// digging (true). Nav never reaches them there: it still shows the undug surface.
	/// </summary>
	bool TickDigDecision()
	{
		// The target under the ground, or the scav itself in a hole the nav mesh does not lead out of.
		if ( !CanDig || !_target.IsValid() || (!IsUnderground( _target ) && !IsUnderground( GameObject )) )
		{
			_digBlockedSince = 0d;
			return false;
		}

		var now = Time.NowDouble;
		if ( _digBlockedSince <= 0d )
		{
			_digBlockedSince = now;
			LogDig( IsUnderground( _target ) ? "target is under the ground — looking for a way in" : "under the ground, target outside — looking for a way out" );
			return false;
		}

		if ( now - _digBlockedSince < DigAfterBlockedSeconds )
			return false;

		// The dug way in is rebaked: plain chase on nav. Mid-rebake the mesh cannot say: ask again next think.
		if ( BuildNavMeshSync.IsNavGenerating( Scene ) )
			return false;
		if ( NavReaches( _target.WorldPosition, out var why ) )
		{
			_digBlockedSince = now;
			return false;
		}

		LogDig( $"no nav way to the target ({why}) — digging" );
		_digBlockedSince = 0d;
		_digFailedPlans = 0;
		BeginDig();
		return true;
	}

	void BeginDig()
	{
		var target = _target;
		ClearBreachState();
		EnterState( EnemyAiState.Breaching, target );
		StartDigPlan();
	}

	void StartDigPlan()
	{
		if ( _digExit )
		{
			if ( _digExitToNav )
			{
				EndDig();   // the last leg got stuck: hand to the agent from here
				return;
			}
			StartDigExitPlan();
			return;
		}

		var terrain = DigTerrain();
		var goalObject = DigGoal;
		if ( terrain is null || !goalObject.IsValid() )
		{
			if ( _digBed is not null )
				EndDig();
			else
				EnterState( EnemyAiState.Chasing, _target );
			return;
		}

		var self = TerrainWorldUnits.EngineToMeters( GameObject.WorldPosition );
		var goal = TerrainWorldUnits.EngineToMeters( goalObject.WorldPosition );
		var selfUnder = IsUnderground( GameObject );
		_digPlanner = new DigRoutePlanner( terrain, goal, self, selfUnder,
			new DigRoutePlanner.Tuning( 1f, DigDirtCostPerCell, DigRockCostPerCell, DigPickaxeTier ) );
		_digPlannedGoal = goalObject.WorldPosition;
		_digPlanStartedAt = Time.NowDouble;
		SetDigPhase( DigPhase.Planning );
		_digCell = null;
		_digBlockPiece = null;
		LogDig( $"planning from {(selfUnder ? "underground" : "the surface")} to {(_digBed is not null ? "the bed" : "the player")} {(goalObject.WorldPosition - GameObject.WorldPosition).Length:0}u away" );
	}

	void SetDigPhase( DigPhase phase )
	{
		_digStuckChip = false;
		_digPhase = phase;
		_digPhaseStartedAt = Time.NowDouble;
		ResetDigProgress();
	}

	void ResetDigProgress()
	{
		_digProgressPos = GameObject.WorldPosition;
		_digProgressAt = Time.NowDouble;
	}

	/// <summary>Out of the dig (any state change, death): drop the plan, give the body back to the nav agent.</summary>
	void EndDig()
	{
		s_raidDiggers.Remove( this );
		_digBed = null;
		_digExit = false;
		_digExitToNav = false;
		if ( _digPhase == DigPhase.None && !_digDetached && _digFace is null )
			return;

		_digPhase = DigPhase.None;
		_digPlanner = null;
		_digRoute.Clear();
		_digCell = null;
		_digBlockPiece = null;
		if ( _digDetached )
		{
			_digDetached = false;
			if ( Agent is not null && Agent.IsValid() )
			{
				Agent.SetAgentPosition( GameObject.WorldPosition );
				Agent.UpdatePosition = true;
			}
			_needsImmediatePathCheck = true;
		}

		if ( _digFace is not null )
		{
			if ( _digFace.IsValid() )
				_digFace.Destroy();
			_digFace = null;
		}
	}

	/// <summary>Breaching tick while digging (every frame; the costly parts are on their own cadence).</summary>
	void TickDigging()
	{
		if ( _digBed is not null )
		{
			TickRaidDigging();
			return;
		}

		if ( !_target.IsValid() || !IsValidPlayerTarget( _target ) )
			_target = FindNearestPlayer( ChaseAbandonRange );

		var locked = EntityCombat is { IsMovementLocked: true };
		if ( !_target.IsValid() )
		{
			if ( locked )
				return;
			DropChaseToIdle();
			return;
		}

		var now = Time.NowDouble;
		var dist = Vector3.DistanceBetween( GameObject.WorldPosition, _target.WorldPosition );
		if ( dist > ChaseAbandonRange && !locked )
		{
			DropChaseToIdle();
			return;
		}

		// Digging IS the hunt continuing behind the ground — the unseen clock must not end it.
		_chaseLastSeenAt = now;
		_alertMeter = _perception.AlertThreshold;
		_alertLocked = true;

		if ( TickDigHold( locked ) )
			return;

		// The dug way is rebaked (or never needed): plain chase / attack on nav - also while fighting in the hole.
		if ( _digPhase != DigPhase.Planning && now >= _nextDigNavCheckAt )
		{
			_nextDigNavCheckAt = now + DigNavCheckSeconds;
			if ( NavReaches( _target.WorldPosition ) )
			{
				FinishTunnelToGoal( _target.WorldPosition );
				LogDig( "the tunnel is on nav now — chasing on nav" );
				EnterState( EnemyAiState.Chasing, _target );
				return;
			}
		}

		// In reach: fight it here (the tunnel is off nav; the attack state would walk on the old surface).
		if ( dist <= AttackRange && IsWithinMeleeVertical( _target ) && HasGeometricLos( _target ) )
		{
			FinishTunnelToGoal( _target.WorldPosition );
			Agent?.Stop();
			Locomotion?.SetLookTarget( null );
			EntityCombat.TickCombat( _target );
			return;
		}

		if ( now >= _nextDigRecheckAt )
		{
			_nextDigRecheckAt = now + DigRecheckSeconds;
			var targetUnder = IsUnderground( _target );
			if ( !targetUnder && !IsUnderground( GameObject ) )
			{
				LogDig( "the player is out in the open — chasing" );
				EnterState( EnemyAiState.Chasing, _target );
				return;
			}

			if ( _digPhase != DigPhase.Planning && now - _digPlanStartedAt >= DigReplanMinSeconds
			     && Vector3.DistanceBetween( _target.WorldPosition, _digPlannedGoal ) > DigReplanMoveUnits )
			{
				LogDig( "the player moved off the route — planning again" );
				StartDigPlan();
				return;
			}
		}

		TickDigPhase();
	}

	/// <summary>
	/// Raiding tick while digging to <see cref="_digBed"/> (no player involved): at the bed hit it, otherwise follow the route.
	/// Ends (the raid goes on as usual) when the bed falls, comes out in the open, or nav reaches it.
	/// </summary>
	void TickRaidDigging()
	{
		var bed = _digBed;
		var locked = EntityCombat is { IsMovementLocked: true };
		if ( bed is null || !bed.IsValid() || !bed.IsStanding )
		{
			if ( locked )
				return;
			LogDig( "the bed is gone — back to the raid" );
			EndDig();
			_breachPiece = null;
			return;
		}

		if ( TickDigHold( locked ) )
		{
			if ( Alive( _breachPiece ) )
				EntityCombat.TickCombat( _breachPiece.GameObject );
			return;
		}

		// At the bed (its hit zone, with no ground between): hit it. LandMissedBedSwing counts swings into the hit zone.
		var body = GameObject.WorldPosition + Vector3.Up * BodyCenterHeight;
		if ( bed.Piece is { } bedPiece && StrikeDistance( bedPiece, body ) <= StructureAttackRange && !GroundBetween( body, bed.GameObject.WorldPosition ) )
		{
			FinishTunnelToGoal( bed.GameObject.WorldPosition );
			_breachPiece = bedPiece;
			Agent?.Stop();
			Locomotion?.SetLookTarget( null );
			EntityCombat.TickCombat( bed.GameObject );
			return;
		}

		_breachPiece = null;
		var now = Time.NowDouble;
		if ( now >= _nextDigRecheckAt )
		{
			_nextDigRecheckAt = now + DigRecheckSeconds;
			if ( !IsUnderground( bed.GameObject ) && !IsUnderground( GameObject ) )
			{
				LogDig( "the bed is in the open — back to the raid" );
				EndDig();
				return;
			}

			if ( _digPhase != DigPhase.Planning && now >= _nextDigNavCheckAt )
			{
				_nextDigNavCheckAt = now + DigNavCheckSeconds;
				if ( NavReaches( bed.GameObject.WorldPosition ) )
				{
					LogDig( "the tunnel to the bed is on nav now — raiding on nav" );
					EndDig();
					return;
				}
			}
		}

		TickDigPhase();
	}

	/// <summary>One cheap sample at the midpoint: ground between the body and the bed (a buried bed under the scav's feet).</summary>
	bool GroundBetween( Vector3 a, Vector3 b )
	{
		var terrain = DigTerrain();
		return terrain is not null && terrain.IsGroundSolidMeters( TerrainWorldUnits.EngineToMeters( (a + b) * 0.5f ) );
	}

	/// <summary>Keep the body off the agent while tunnelling; a swing in flight finishes where it is (true = done this tick).</summary>
	bool TickDigHold( bool locked )
	{
		if ( _digPhase is DigPhase.Tunnel or DigPhase.Planning )
			HoldBodyFromAgent();

		if ( !locked )
			return false;
		Agent?.Stop();
		return true;
	}

	void TickDigPhase()
	{
		switch ( _digPhase )
		{
			case DigPhase.Planning:
				TickDigPlanning();
				break;
			case DigPhase.WalkToEntry:
				TickDigWalkToEntry();
				break;
			case DigPhase.Tunnel:
				TickDigTunnel();
				break;
		}
	}

	/// <summary>The nav agent does not know dug ground: keep it from steering the body (a rebake re-attaches it).</summary>
	void HoldBodyFromAgent()
	{
		if ( _digDetached && Locomotion is not { AgentDrivesBody: true } )
			return;
		if ( Agent is not null && Agent.IsValid() )
		{
			Agent.Stop();
			Agent.UpdatePosition = false;
		}
		Locomotion?.DetachAgent();
		_digDetached = true;
	}

	void TickDigPlanning()
	{
		Agent?.Stop();
		EntityCombat.SetEngaged( false );
		if ( _digPlanner is null )
		{
			StartDigPlan();
			return;
		}

		var result = _digPlanner.Step();
		if ( result == DigRoutePlanner.Result.Running )
			return;

		if ( result == DigRoutePlanner.Result.Failed )
		{
			LogDig( $"no way in: {_digPlanner.FailReason} ({_digPlanner.Pops} nodes)" );
			_digPlanner = null;
			if ( _digExit )
			{
				// Sealed in (bedrock / hard rock all round): stay, ask again much later.
				_nextDigExitCheckAt = Time.NowDouble + DigExitCheckSeconds * 6f;
				EndDig();
				return;
			}
			if ( ++_digFailedPlans >= DigMaxFailedPlans )
			{
				if ( _digBed is not null )
				{
					// A raider never goes home: back to the raid, ask again later.
					_nextRaidDigCheckAt = Time.NowDouble + RaidDigRetrySeconds * 3f;
					EndDig();
					return;
				}
				ReturnHome( "no way to dig in to the player" );
				return;
			}
			_digPlanStartedAt = Time.NowDouble;
			SetDigPhase( DigPhase.Tunnel );   // stands where it is; the next replan tries again
			_digRoute.Clear();
			_digIndex = 0;
			return;
		}

		_digFailedPlans = 0;

		// Raid: new ground toward a bed is cut by two raiders at most; the rest wait for their tunnel (no random holes).
		if ( _digBed is not null )
		{
			s_raidDiggers.Remove( this );
			if ( _digPlanner.DigCells > 0 )
			{
				var bed = _digBed;
				s_raidDiggers.RemoveAll( b => b is null || !b.IsValid() || b._digBed is null );
				if ( s_raidDiggers.FindAll( b => b._digBed == bed ).Count >= MaxRaidDiggersPerBed )
				{
					LogDig( $"{MaxRaidDiggersPerBed} raiders already dig to the bed — waiting for their tunnel" );
					_nextRaidDigCheckAt = Time.NowDouble + RaidDigRetrySeconds;
					EndDig();
					return;
				}
				s_raidDiggers.Add( this );
			}
		}

		_digRoute.Clear();
		foreach ( var m in _digPlanner.RouteMeters )
			_digRoute.Add( TerrainWorldUnits.MetersToEngine( m ) );
		_digToShape.Clear();
		_digToShape.AddRange( _digPlanner.RouteDug );
		LogDig( $"route: {_digRoute.Count} nodes, {_digPlanner.DigCells} cells to dig, cost {_digPlanner.Cost:0}, {_digPlanner.Pops} nodes searched, {(_digPlanner.StartsOnSurface ? "walk to the entry first" : "from here")}" );
		var startsOnSurface = _digPlanner.StartsOnSurface;
		_digPlanner = null;
		if ( _digExit && !_digExitToNav )
		{
			// Planned from the surface in to our feet: walk it backwards.
			_digRoute.Reverse();
			_digToShape.Reverse();
			startsOnSurface = false;
		}
		_digIndex = 1;
		_digSwingsOnCell = 0;
		_digCell = null;
		_nextDigProbeAt = 0d;
		if ( startsOnSurface )
		{
			// Back on nav for the walk over the open ground.
			if ( _digDetached )
			{
				_digDetached = false;
				if ( Agent is not null && Agent.IsValid() )
				{
					Agent.SetAgentPosition( GameObject.WorldPosition );
					Agent.UpdatePosition = true;
				}
			}
			_needsImmediatePathCheck = true;
			_issuedNavGoal = default;
			SetDigPhase( DigPhase.WalkToEntry );
		}
		else
			SetDigPhase( DigPhase.Tunnel );
	}

	void TickDigWalkToEntry()
	{
		var entry = _digRoute.Count > 0 ? _digRoute[0] : GameObject.WorldPosition;
		var flat = (entry - GameObject.WorldPosition).WithZ( 0f ).Length;
		if ( flat <= DigEntryArrive || Time.NowDouble - _digPhaseStartedAt > DigEntryTimeoutSeconds )
		{
			LogDig( flat <= DigEntryArrive ? "at the entry — digging" : $"could not walk to the entry ({flat:0}u off) — digging from here" );
			SetDigPhase( DigPhase.Tunnel );
			return;
		}

		EntityCombat.SetEngaged( false );
		ApplyAgentSpeed( run: true );
		Locomotion?.SetLookTarget( null );
		Locomotion?.SetTravelHint( entry );
		if ( ShouldRunPathCheck() )
			TryIssueNavMove( entry, 0f, ClosePathCheckInterval );
	}

	void TickDigTunnel()
	{
		var now = Time.NowDouble;
		Locomotion?.ClearTravelHint();

		// A piece the body ran into on the way (the base's own wall in the tunnel): break it, then go on.
		if ( _digBlockPiece is not null )
		{
			if ( !IsBreachable( _digBlockPiece ) )
			{
				_digBlockPiece = null;
				ResetDigProgress();
			}
			else
			{
				Locomotion?.SetLookTarget( null );
				EntityCombat.TickCombat( _digBlockPiece.GameObject );
				return;
			}
		}

		if ( _digIndex >= _digRoute.Count && _digExit )
		{
			// Open sky is not yet nav: a dug pit's floor has none (the 1 m-step walls). One more leg, up to the nearest nav.
			if ( !_digExitToNav && StartDigExitToNav() )
				return;

			LogDig( "out in the open — back on nav" );
			if ( IsUndergroundAt( HomePosition ) )
				SetHomePosition( GameObject.WorldPosition );
			EndDig();
			return;
		}

		if ( _digIndex >= _digRoute.Count )
		{
			// End of the route without the player in reach: they moved, or the last cells were not quite open.
			EntityCombat.SetEngaged( false );
			if ( now - _digPlanStartedAt >= DigReplanMinSeconds )
			{
				LogDig( "end of the route, player not in reach — planning again" );
				StartDigPlan();
			}
			return;
		}

		var node = _digRoute[_digIndex];
		if ( now >= _nextDigProbeAt )
		{
			_nextDigProbeAt = now + DigProbeSeconds;
			ProbeDigCell( node );
		}

		if ( _digCell is { } cell )
		{
			// Ground in the way: swing at it. Each finished swing is a chip (OnDigSwingFinished).
			EnsureDigFace( cell );
			Locomotion?.SetLookTarget( null );
			EntityCombat.TickCombat( _digFace );
			ResetDigProgress();
			return;
		}

		// The node's cells are open and it was ground when planned: make the stretch into it a tunnel the nav mesh can walk.
		ShapeDugSegment();

		EntityCombat.SetEngaged( false );
		var flat = (node - GameObject.WorldPosition).WithZ( 0f ).Length;
		if ( flat <= DigNodeArrive )
		{
			_digIndex++;
			_digSwingsOnCell = 0;
			_nextDigProbeAt = 0d;
			ResetDigProgress();
			return;
		}

		// Up the ramp: a dug ramp is 1 m risers, and the sweep at body height takes each one for a wall. Sweep at head
		// height instead - the feet glue lifts the body onto the riser (it climbs up to 1.1 m a probe). Down or level the
		// lower roof ahead would stop a head-height sweep, so it stays at body height.
		var climbing = node.z - GameObject.WorldPosition.z > 8f;
		StepBodyToward( node, 0f, Math.Max( 120f, ChaseMoveSpeed * 0.7f ), climbing ? DigClimbSweepHeight : BodyCenterHeight );

		if ( Vector3.DistanceBetween( GameObject.WorldPosition, _digProgressPos ) > 16f )
			ResetDigProgress();
		else if ( now - _digProgressAt > DigStuckSeconds )
		{
			ResetDigProgress();
			if ( _lastClipPiece is not null && now - _lastClipPieceAt < ClipPieceMemorySeconds && IsBreachable( _lastClipPiece ) )
			{
				_digBlockPiece = _lastClipPiece;
				LogDig( $"{_digBlockPiece.GameObject.Name} is in the tunnel — breaking it" );
				return;
			}

			// Ground the cell probes missed (a riser, a corner): one more bite right in front of the body at knee height.
			if ( _digSwingsOnCell < DigMaxSwingsPerCell )
			{
				var pos = GameObject.WorldPosition;
				var ahead = (node - pos).WithZ( 0f );
				ahead = ahead.LengthSquared > 1f ? ahead.Normal : GameObject.WorldRotation.Forward.WithZ( 0f ).Normal;
				// Knee height, or the lip of the ledge up to the next node when that is higher (a 1.4 m ledge in a chipped pit
				// is over the feet glue's 1.1 m climb: biting its lip leaves a step it can take).
				var bite = pos + (ahead * TerrainWorldUnits.MetersToEngine( 0.75f ));
				bite = bite.WithZ( Math.Max( pos.z + TerrainWorldUnits.MetersToEngine( 0.6f ), node.z ) );
				SetDigCell( bite, node );
				_digStuckChip = true;
				LogDig( "stuck on ground between cells — chipping" );
			}
			else
			{
				LogDig( "stuck — planning again" );
				StartDigPlan();
			}
		}
	}

	/// <summary>Which of the next node's cells is still ground (foot first): that is what the swings chip.</summary>
	void ProbeDigCell( Vector3 node )
	{
		// A stuck bite is swung at even though the node's own cells read open (that is why it was stuck).
		if ( _digStuckChip && _digCell is not null )
			return;

		if ( _digSwingsOnCell >= DigMaxSwingsPerCell )
		{
			_digCell = null;   // chipped enough: the probe point is on the rim of the bite, walk on
			return;
		}

		var terrain = DigTerrain();
		if ( terrain is null )
		{
			_digCell = null;
			return;
		}

		var foot = node + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.7f );
		var head = node + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.5f );
		if ( terrain.IsGroundSolidMeters( TerrainWorldUnits.EngineToMeters( node + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.5f ) ) ) )
			SetDigCell( foot, node );
		else if ( terrain.IsGroundSolidMeters( TerrainWorldUnits.EngineToMeters( head ) ) )
			SetDigCell( head, node );
		else
			_digCell = null;
	}

	void SetDigCell( Vector3 cellCenter, Vector3 node )
	{
		var from = GameObject.WorldPosition;
		var dir = (node - from).WithZ( 0f );
		_digCellDir = dir.LengthSquared > 1f ? dir.Normal : GameObject.WorldRotation.Forward.WithZ( 0f ).Normal;
		_digCell = cellCenter;
	}

	/// <summary>The swing target at the dig face: a bare scene object (host only, never saved or networked).</summary>
	void EnsureDigFace( Vector3 cell )
	{
		if ( _digFace is null || !_digFace.IsValid() )
		{
			_digFace = new GameObject( true, $"{GameObject.Name} dig face" );
			_digFace.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		}
		_digFace.WorldPosition = cell;
	}

	/// <summary>A dig swing finished (EntityCombat.AttackCycleFinished): one chip at the face, host side.</summary>
	void OnDigSwingFinished()
	{
		if ( _digPhase != DigPhase.Tunnel || _digCell is not { } cell || _digBlockPiece is not null )
			return;

		var terrain = DigTerrain();
		_digSwingsOnCell++;
		_nextDigProbeAt = 0d;
		_digStuckChip = false;
		if ( terrain is null )
			return;

		// The chip's disc faces back at the scav: it bites DigChipDepth past the cell centre and clears toward us.
		var ok = terrain.RequestChip( cell, -_digCellDir, DigChipRadiusMeters, DigChipDepthMeters );
		LogDig( $"chip at {TerrainWorldUnits.EngineToMeters( cell )} {(ok ? "made" : "refused")} (swing {_digSwingsOnCell} on this cell, node {_digIndex}/{_digRoute.Count})" );
		if ( !ok )
			_digSwingsOnCell = DigMaxSwingsPerCell;   // not loaded / digging off: walk on rather than swing forever
	}

	/// <summary>
	/// Clear the stretch into the current node, if it was ground when planned, as walkable tunnel: one plane stroke
	/// (<see cref="TerrainWorldManager.HostRequestPlane"/>) centred half way from the last node, its plane through both nodes'
	/// feet - inside <see cref="DigTunnelRadiusMeters"/> the floor IS the route's ramp (at most 45°), everything above it is cut
	/// (2 r + 1 m) and a dip under it is filled. Flat dig pucks were tried first: on a slope each one's flat floor reached
	/// 0.9 m past its centre at its own height, the overlap cut the whole ramp ~0.9 m low and left 1-2 m ledges where it met
	/// the surface and the room (dig_test, 2026-12-02). Where the next node is open ground (the room, a cave) the ramp runs
	/// on a metre past the node in its own plane, so it meets that floor. Host, once per dug node (a node a neighbour's stroke already opened
	/// is walked without a swing, and still laid).
	/// </summary>
	void ShapeDugSegment()
	{
		var terrain = DigTerrain();
		if ( terrain is null || _digIndex >= _digRoute.Count || _digIndex >= _digToShape.Count || !_digToShape[_digIndex] )
			return;
		_digToShape[_digIndex] = false;
		var to = _digRoute[_digIndex];
		var from = _digIndex > 0 ? _digRoute[_digIndex - 1] : GameObject.WorldPosition.WithZ( to.z );
		var made = LayTunnelFloor( terrain, from, to );
		// The next node is open ground (the room, a cave): carry this stretch's own ramp one more metre on, so it runs out
		// into that floor. A stroke toward the next node itself turned the plane at the join and steepened the ramp's end
		// past the nav's 55° (dig_test, 2026-12-02).
		var next = _digIndex + 1;
		if ( next < _digRoute.Count && next < _digToShape.Count && !_digToShape[next] )
		{
			var run = (to - from).WithZ( 0f );
			if ( run.LengthSquared > 1f )
				LayTunnelFloor( terrain, to, to + (to - from) * (TerrainWorldUnits.MetersToEngine( 1f ) / run.Length) );
		}
		LogDig( $"tunnel laid to node {_digIndex}/{_digRoute.Count} at {TerrainWorldUnits.EngineToMeters( to )} ({(made ? "made" : "refused")})" );
	}

	/// <summary>One plane stroke from feet a to feet b (engine): the plane passes through both, centred half way.</summary>
	bool LayTunnelFloor( TerrainWorldManager terrain, Vector3 a, Vector3 b )
	{
		var am = TerrainWorldUnits.EngineToMeters( a );
		var bm = TerrainWorldUnits.EngineToMeters( b );
		var run = (bm - am).WithZ( 0f );
		var len2 = run.LengthSquared;
		var grade = len2 > 1e-4f ? new Vector2( run.x, run.y ) * ((bm.z - am.z) / len2) : Vector2.Zero;
		var mid = (am + bm) * 0.5f;
		var plane = new VoxelPlane( new Vector2( mid.x, mid.y ), mid.z, grade );
		return terrain.HostRequestPlane( TerrainWorldUnits.MetersToEngine( mid ), DigTunnelRadiusMeters, plane );
	}

	/// <summary>Within this of the goal, the route nodes left when the scav comes in reach are cleared as tunnel too.</summary>
	const float DigFinishReachMeters = 4f;

	/// <summary>
	/// In reach of the goal (it fights from here): the scav broke through, but the route's last stretch into the room was
	/// never walked, so it was never cleared - a ledge into the room that cut the nav off (dig_test, 2026-12-02). Clear the
	/// dug nodes left within <see cref="DigFinishReachMeters"/> of the goal as tunnel (each once).
	/// </summary>
	void FinishTunnelToGoal( Vector3 goal )
	{
		if ( _digPhase != DigPhase.Tunnel )
			return;
		var reach = TerrainWorldUnits.MetersToEngine( DigFinishReachMeters );
		var keep = _digIndex;
		for ( ; _digIndex < _digRoute.Count; _digIndex++ )
		{
			if ( Vector3.DistanceBetween( _digRoute[_digIndex], goal ) <= reach )
				ShapeDugSegment();
		}
		_digIndex = keep;
	}
}
