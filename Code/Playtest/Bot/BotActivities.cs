#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// One thing the bot is doing. The planner builds a fresh candidate every half second and keeps the running one while the
/// <see cref="Key"/> matches, so an activity keeps its own state (which tree, how many swings) between decisions.
/// </summary>
abstract class BotActivity
{
	/// <summary>Identity: same key = same job, keep running it.</summary>
	public abstract string Key { get; }

	/// <summary>What it is doing, in words (status line, report time table).</summary>
	public virtual string Label => Key;

	/// <summary>The report groups time by this (gathering, fighting, building …).</summary>
	public virtual string Group => "other";

	public virtual double TimeoutSeconds => 240.0;

	public double StartedAt;
	public bool Finished { get; private set; }
	public bool Failed { get; private set; }
	public string Outcome { get; private set; }

	public virtual void Begin( BotRun run ) { }

	public abstract void Tick( BotRun run, float dt );

	public virtual void End( BotRun run ) => run.Motor.Stop();

	protected void Done( string outcome = null )
	{
		Finished = true;
		Outcome = outcome;
	}

	protected void Fail( string outcome )
	{
		Finished = true;
		Failed = true;
		Outcome = outcome;
	}

	protected static float M( float meters ) => TerrainWorldUnits.MetersToEngine( meters );

	protected static float Meters( Vector3 a, Vector3 b ) => TerrainWorldUnits.EngineToMeters( (a - b).WithZ( 0f ).Length );
}

/// <summary>Nothing to do but wait (in the pod, a menu open).</summary>
sealed class WaitActivity : BotActivity
{
	readonly string _key;
	readonly string _label;

	public WaitActivity( string key, string label )
	{
		_key = key;
		_label = label;
	}

	public override string Key => "wait:" + _key;
	public override string Label => _label;
	public override string Group => "waiting";
	public override double TimeoutSeconds => 1e9;

	public override void Tick( BotRun run, float dt ) => run.Motor.Stop();
}

/// <summary>The death screen: press E to respawn, the way its button says.</summary>
sealed class RespawnActivity : BotActivity
{
	double _nextTapAt;

	public override string Key => "respawn";
	public override string Label => "respawning";
	public override string Group => "dead";

	public override void Tick( BotRun run, float dt )
	{
		if ( !run.Body.DeathScreenUp )
		{
			Done();
			return;
		}

		if ( run.Now >= _nextTapAt )
		{
			_nextTapAt = run.Now + 0.8;
			run.Motor.Tap( "Use" );
		}
	}
}

/// <summary>Downed with nobody to revive: hold give up so the respawn comes sooner (single player has no reviver).</summary>
sealed class DownedActivity : BotActivity
{
	public override string Key => "downed";
	public override string Label => "downed, giving up";
	public override string Group => "dead";

	public override void Tick( BotRun run, float dt )
	{
		if ( !run.Body.Downed )
		{
			Done();
			return;
		}

		if ( run.Now - StartedAt > 3.0 )
			run.Motor.Hold( PlayerVitals.GiveUpAction, 0.3f );
	}

	public override void End( BotRun run )
	{
		run.Motor.Release( PlayerVitals.GiveUpAction );
		base.End( run );
	}
}

/// <summary>Walk to a point (shared step of many activities).</summary>
sealed class GoToActivity : BotActivity
{
	readonly Vector3 _to;
	readonly float _arrive;
	readonly string _label;

	public GoToActivity( Vector3 to, float arriveMeters, string label )
	{
		_to = to;
		_arrive = arriveMeters;
		_label = label;
	}

	public override string Key => $"goto:{(int)(_to.x / 200)}:{(int)(_to.y / 200)}";
	public override string Label => _label;
	public override string Group => "travel";

	public override void Tick( BotRun run, float dt )
	{
		var status = run.Motor.MoveTo( _to, _arrive );
		if ( status == BotMoveStatus.Arrived )
			Done();
		else if ( status == BotMoveStatus.Failed )
			Fail( "unreachable" );
	}
}

/// <summary>Walk over an item lying in sight (the loot magnet takes it), or press E on it.</summary>
sealed class PickupActivity : BotActivity
{
	readonly WorldDroppedResource _drop;
	readonly Action<WorldDroppedResource> _onGiveUp;
	double _nextTapAt;

	readonly string _key;
	readonly string _label;

	public PickupActivity( WorldDroppedResource drop, Action<WorldDroppedResource> onGiveUp )
	{
		_drop = drop;
		_onGiveUp = onGiveUp;
		// Read once: the pickup destroys the drop, and a key read after that threw every tick (PC run 2026-12-30).
		_key = "pickup:" + drop.GameObject.Id;
		_label = $"picking up {BotSenses.ResourceName( drop.ResourceId )}";
	}

	public override string Key => _key;
	public override string Label => _label;
	public override string Group => "gathering";
	public override double TimeoutSeconds => 10.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( _drop is null || !_drop.IsValid() || !_drop.IsAvailable )
		{
			Done();
			return;
		}

		if ( run.Now - StartedAt > 8.0 )
		{
			_onGiveUp?.Invoke( _drop );
			run.Journal.Problem( "pickup_failed", $"{_drop.ResourceId} (bag full or out of reach)" );
			Fail( "gave up" );
			return;
		}

		run.Motor.MoveTo( _drop.WorldPosition, 0.6f );
		run.Motor.Look( _drop.WorldPosition );
		if ( ReferenceEquals( run.Body.Harvest?.FocusedDrop, _drop ) && run.Now >= _nextTapAt )
		{
			_nextTapAt = run.Now + 0.6;
			run.Motor.Tap( "HandHarvest" );
		}
	}
}

/// <summary>Pick a hand node (bush, stick, pebble, levite, femur, feathers …): walk up, look at it, press E until it is spent.</summary>
sealed class HarvestNodeActivity : BotActivity
{
	readonly MemorySpot _spot;
	readonly string _resourceId;
	ResourceItemDefinition _node;
	double _aimSince = -1;
	double _nextTapAt;
	int _taps;
	bool _everFocused;

	public HarvestNodeActivity( MemorySpot spot, string resourceId )
	{
		_spot = spot;
		_resourceId = resourceId;
	}

	public override string Key => "harvest:" + _resourceId;
	public override string Label => $"picking {BotSenses.ResourceName( _resourceId )} by hand";
	public override string Group => "gathering";
	public override double TimeoutSeconds => 60.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( _node is null || !_node.IsValid() || _node.IsDepleted )
		{
			_node = FindNode( run );
			_aimSince = -1;
			_taps = 0;
			if ( _node is null )
			{
				// Went there (or it is gone): nothing of it now. Bushes and sticks come back after a game day.
				if ( Meters( run.Body.Position, _spot.Position ) < 15f )
				{
					run.Memory.MarkEmpty( _spot, 900 );
					Done( "spot empty" );
				}
				else if ( run.Motor.MoveTo( _spot.Position, 6f ) == BotMoveStatus.Failed )
				{
					run.Memory.MarkEmpty( _spot, 900 );
					Fail( "unreachable" );
				}

				return;
			}
		}

		var at = _node.WorldPosition + Vector3.Up * M( 0.2f );
		if ( run.Motor.MoveTo( _node.WorldPosition, 1.2f ) == BotMoveStatus.Failed )
		{
			run.Memory.MarkEmpty( _spot, 600 );
			Fail( "unreachable" );
			return;
		}

		if ( run.Motor.Status != BotMoveStatus.Arrived )
			return;

		// The hammer's placement preview owns E (PlayerHandHarvest): put the piece away before picking.
		var hammer = run.Body.Equipment?.GetActiveTool<ToolBuildHammer>();
		if ( hammer is not null && hammer.IsPreviewingPlacePiece )
			hammer.ClearSelectedPiece();

		run.Motor.Look( at );
		if ( _aimSince < 0 )
			_aimSince = run.Now;

		var focused = ReferenceEquals( run.Body.Harvest?.FocusedNode, _node );
		if ( focused )
			_everFocused = true;
		// The focus scan runs every 0.2 s; after 3 s of aiming press anyway (the look cone may pick it).
		if ( (focused || run.Now - _aimSince > 3.0) && run.Now >= _nextTapAt )
		{
			_nextTapAt = run.Now + 0.7;
			run.Motor.Tap( "HandHarvest" );
			_taps++;
		}

		if ( _taps > 10 )
		{
			var held = run.Body.Equipment?.GetSlotResourceId( EquipmentSlot.MainHand ) ?? "empty";
			var focus = run.Body.Harvest?.FocusedNode;
			run.Journal.Problem( "harvest_no_effect", $"{_node.ResourceId} {Meters( run.Body.Position, _node.WorldPosition ):0.0} m, focused {(_everFocused ? "yes" : "never")}, now on {(focus is null ? "nothing" : focus.ResourceId)}, holding {held}, hammer preview {(hammer is not null && hammer.IsPreviewingPlacePiece ? "on" : "off")}" );
			run.Memory.MarkEmpty( _spot, 300 );
			Fail( "no effect" );
		}
	}

	ResourceItemDefinition FindNode( BotRun run )
	{
		if ( _spot.LastObject is { } go && go.IsValid() && go.Components.Get<ResourceItemDefinition>() is { } remembered
		     && !remembered.IsDepleted && Yields( remembered ) )
			return remembered;

		ResourceItemDefinition best = null;
		var bestSq = float.MaxValue;
		var reach = M( 25f );
		foreach ( var node in ResourceHarvestRegistry.Nodes )
		{
			if ( node is null || !node.IsValid() || node.IsDepleted || !Yields( node ) )
				continue;

			var sq = (node.WorldPosition - _spot.Position).LengthSquared;
			if ( sq > reach * reach || sq >= bestSq )
				continue;

			// Only one the bot can see from where it stands (it walks closer when it cannot).
			best = node;
			bestSq = sq;
		}

		return best;
	}

	bool Yields( ResourceItemDefinition node )
	{
		if ( node.ToolTypeRequired != HarvestToolType.Hand || node.HarvestYields is null )
			return false;

		foreach ( var y in node.HarvestYields )
		{
			if ( y is not null && string.Equals( y.ResourceId, _resourceId, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}
}

/// <summary>Fell a tree with the axe: walk up to the trunk, face it, swing until it falls (the wood drops are picked up after).</summary>
sealed class ChopActivity : BotActivity
{
	readonly MemorySpot _spot;
	ChopableTree _tree;
	double _nextSwingAt;
	int _swings;
	int _swingsSinceProgress;
	float _lastTreeHealth = -1;
	Vector3 _felledAt;
	double _collectUntil = -1;
	PickupActivity _pickup;
	readonly HashSet<Guid> _skipDrops = new();
	double _nextScanAt;

	public ChopActivity( MemorySpot spot ) => _spot = spot;

	public override string Key => "chop";
	public override string Label => _collectUntil > 0 ? "collecting the wood from a felled tree" : "chopping a tree";
	public override string Group => "gathering";
	public override double TimeoutSeconds => 120.0;

	/// <summary>
	/// A felled tree drops its wood where the crown lands, often 15-30 m from the stump, past the 15 m the planner's pickup sees
	/// (third run, 2026-12-30: "gathering Wood (0/20)" for 15 minutes with trees felled). So after the fall it walks the crown's
	/// side and picks up every drop within 40 m for up to 25 s.
	/// </summary>
	bool Collect( BotRun run, float dt )
	{
		if ( _collectUntil < 0 || run.Now > _collectUntil )
			return false;

		if ( _pickup is not null )
		{
			_pickup.Tick( run, dt );
			if ( !_pickup.Finished )
				return true;
			_pickup.End( run );
			_pickup = null;
		}

		if ( run.Now < _nextScanAt )
		{
			run.Motor.MoveTo( _felledAt, 4f );
			return true;
		}
		_nextScanAt = run.Now + 0.5;

		WorldDroppedResource best = null;
		var bestSq = float.MaxValue;
		var reach = M( 40f );
		foreach ( var drop in run.Scene.GetAllComponents<WorldDroppedResource>() )
		{
			if ( drop is null || !drop.IsValid() || !drop.IsAvailable || _skipDrops.Contains( drop.GameObject.Id ) )
				continue;
			if ( (drop.WorldPosition - _felledAt).WithZ( 0f ).LengthSquared > reach * reach )
				continue;
			var sq = (drop.WorldPosition - run.Body.Position).LengthSquared;
			if ( sq < bestSq )
			{
				best = drop;
				bestSq = sq;
			}
		}

		if ( best is null )
		{
			// Nothing on the ground yet (the crown still falling) or all picked up: walk toward where it fell, then finish.
			if ( run.Now > _collectUntil - 18 )
				return false;
			run.Motor.MoveTo( _felledAt, 4f );
			return true;
		}

		_skipDrops.Add( best.GameObject.Id );
		_pickup = new PickupActivity( best, null ) { StartedAt = run.Now };
		_pickup.Begin( run );
		return true;
	}

	public override void Tick( BotRun run, float dt )
	{
		if ( _collectUntil > 0 )
		{
			if ( !Collect( run, dt ) )
				Done( "felled and collected" );
			return;
		}

		var axe = BotHands.BestAxe( run.Body );
		if ( axe is null )
		{
			Fail( "no axe" );
			return;
		}

		if ( _tree is null || !_tree.IsValid() || !_tree.IsStanding )
		{
			if ( _tree is not null )
			{
				run.Journal.First( "felled a tree" );
				// The crown falls away from the chopper: the wood lands on the far side of the stump.
				var away = (_tree.IsValid() ? _tree.WorldPosition : _felledAt) - run.Body.Position;
				var stump = _tree.IsValid() ? _tree.WorldPosition : _felledAt;
				_felledAt = stump + away.WithZ( 0f ).Normal * M( 12f );
				_collectUntil = run.Now + 25;
				return;
			}

			_tree = FindTree( run );
			if ( _tree is null )
			{
				if ( Meters( run.Body.Position, _spot.Position ) < 15f )
				{
					run.Memory.MarkEmpty( _spot, 3600 );
					Done( "no trees left here" );
				}
				else if ( run.Motor.MoveTo( _spot.Position, 8f ) == BotMoveStatus.Failed )
				{
					run.Memory.MarkEmpty( _spot, 1800 );
					Fail( "unreachable" );
				}

				return;
			}

			_felledAt = _tree.WorldPosition;
			_lastTreeHealth = _tree.CurrentHealth;
			_swingsSinceProgress = 0;
		}

		BotHands.Equip( run.Body, axe );
		// A felled log or log half lies on the ground with its pivot at one end: walk to the nearest point of its bounds and
		// swing at that, not 1 m above the pivot (fifth run: 5 of 7 chop_no_effect were on elm logs and halves).
		var bounds = _tree.GameObject.GetBounds();
		// A log is a physics body (felled log, log half) or a FallenLog: it can rest tilted on its stump, so its bounds are
		// tall and a height test called every one of them "standing" (seventh run).
		var lying = _tree.Components.Get<Rigidbody>( FindMode.EverythingInSelfAndAncestors ) is not null
		            || _tree.Components.Get<FallenLog>( FindMode.EverythingInSelf ) is not null
		            || bounds.Size.z < M( 1.6f );
		var target = lying ? bounds.ClosestPoint( run.Body.Position.WithZ( bounds.Center.z ) ) : _tree.WorldPosition;
		// Closer after swings that did nothing: a thick trunk can keep the swing's reach short of the bark.
		var arrive = _swingsSinceProgress >= 6 ? 0.9f : 1.4f;
		var status = run.Motor.MoveTo( target, arrive );
		if ( status == BotMoveStatus.Failed )
		{
			run.Memory.MarkEmpty( _spot, 900 );
			Fail( "unreachable" );
			return;
		}

		if ( status != BotMoveStatus.Arrived && _swingsSinceProgress < 6 )
			return;

		// Never swing from out of reach: the ninth run gave up on logs from 5-10 m away, every swing short of the bark.
		if ( lying && Meters( run.Body.Position, target ) > 1.8f )
		{
			if ( run.Now - _outOfReachSince > 20 && _outOfReachSince > 0 )
			{
				run.Journal.Problem( "chop_no_effect", $"{_tree.GameObject.Name}: could not get within reach in 20 s ({Meters( run.Body.Position, target ):0.0} m from its nearest side)" );
				GaveUpOn.Add( _tree.GameObject.Id );
				_tree = null;
				_outOfReachSince = -1;
				Fail( "out of reach" );
				return;
			}

			if ( _outOfReachSince < 0 )
				_outOfReachSince = run.Now;
			run.Motor.MoveTo( target, 0.6f );
			return;
		}

		_outOfReachSince = -1;

		if ( _tree.CurrentHealth < _lastTreeHealth - 0.01f )
		{
			_swingsSinceProgress = 0;
			_lastTreeHealth = _tree.CurrentHealth;
		}

		// Aim height cycles 1.0 / 0.6 / 1.4 m while swings land nothing.
		var height = (_swingsSinceProgress / 4 % 3) switch { 1 => 0.6f, 2 => 1.4f, _ => 1.0f };
		// The swing is the weapon's own arc, not the view ray (MeleeAttackSweep): at a log by the feet a standing swing passes
		// over it even when the view ray touches the bark (seventh run: 3 of 5 no-effect logs were "ray hits the log"). So at a
		// log the bot crouches, which brings the arc down, and aims at the bark's top edge a little further out.
		var trunk = lying
			? bounds.ClosestPoint( run.Body.Position.WithZ( bounds.Maxs.z ) ).WithZ( Math.Min( bounds.Maxs.z, target.z + M( 0.25f ) ) - (_swingsSinceProgress / 4 % 3) * M( 0.15f ) )
			: _tree.WorldPosition + Vector3.Up * M( height );
		if ( lying )
			run.Motor.Hold( "Duck", 0.3f );
		run.Motor.Look( trunk );
		if ( run.Now >= _nextSwingAt && run.Motor.IsLookingAt( trunk, 10f ) )
		{
			_nextSwingAt = run.Now + 1.15;
			run.Motor.Tap( "Attack1", 0.08f );
			_swings++;
			_swingsSinceProgress++;
		}

		if ( _swingsSinceProgress > 16 )
		{
			var held = run.Body.Equipment?.GetSlotResourceId( EquipmentSlot.MainHand ) ?? "?";
			// What the swing's own ray meets (CombatAuthority.RunAuthorityMeleeTrace from the view): the sixth run still had 18
			// no-effect logs after aiming at their bounds, so the next report says what is in the way.
			var seen = "no view ray";
			if ( BuildViewCamera.TryGetViewRay( run.Body.Pawn, out var origin, out var direction ) )
			{
				var hit = CombatAuthority.RunAuthorityMeleeTrace( origin, direction.Normal, run.Body.Pawn );
				seen = hit.Hit && hit.GameObject.IsValid()
					? $"ray hits {hit.GameObject.Name} at {TerrainWorldUnits.EngineToMeters( hit.Distance ):0.00} m{(CombatAuthority.TryFindDamageable( hit.GameObject, out _ ) ? " (damageable)" : "")}"
					: $"ray hits nothing in {TerrainWorldUnits.EngineToMeters( AttackCombatConstants.DefaultMeleeRange ):0.00} m";
			}

			var sweep = run.Body.Pawn.Components.Get<PlayerCombat>()?.LastMeleeSweepSummary ?? default;
			var sweepHit = sweep.AnyHit ? run.Scene.Directory.FindByGuid( sweep.FirstHitTargetId )?.Name ?? "something" : "nothing";
			run.Journal.Problem( "chop_no_effect", $"{_tree.GameObject.Name} {_tree.CurrentHealth:0}/{_tree.MaxHealth:0} hp after 16 swings, {Meters( run.Body.Position, target ):0.0} m from its nearest side, {(lying ? "lying" : "standing")}, holding {held}, {seen}, last swing hit {sweepHit}" );
			GaveUpOn.Add( _tree.GameObject.Id );
			_tree = null;
			Fail( "no effect" );
		}
	}

	public override void End( BotRun run )
	{
		_pickup?.End( run );
		run.Motor.Release( "Duck" );
		base.End( run );
	}

	double _outOfReachSince = -1;

	/// <summary>Trees and logs 16 swings did nothing to this run: not picked again.</summary>
	public static readonly HashSet<Guid> GaveUpOn = new();

	ChopableTree FindTree( BotRun run )
	{
		if ( _spot.LastObject is { } go && go.IsValid() && !GaveUpOn.Contains( go.Id ) && go.Components.Get<ChopableTree>() is { IsStanding: true } remembered )
			return remembered;

		ChopableTree best = null;
		var bestSq = float.MaxValue;
		var reach = M( 25f );
		foreach ( var tree in run.Scene.GetAllComponents<ChopableTree>() )
		{
			if ( tree is null || !tree.IsValid() || !tree.IsStanding || GaveUpOn.Contains( tree.GameObject.Id ) )
				continue;

			var sq = (tree.WorldPosition - _spot.Position).LengthSquared;
			if ( sq > reach * reach || sq >= bestSq )
				continue;

			best = tree;
			bestSq = sq;
		}

		return best;
	}
}

/// <summary>Break a mineable rock with the pickaxe (hold the swing, the tool strikes once a second).</summary>
sealed class MineActivity : BotActivity
{
	readonly MemorySpot _spot;
	MineableRock _rock;

	public MineActivity( MemorySpot spot ) => _spot = spot;

	public override string Key => "mine:" + _spot.Kind;
	public override string Label => "mining a rock";
	public override string Group => "gathering";
	public override double TimeoutSeconds => 90.0;

	public override void Tick( BotRun run, float dt )
	{
		var pick = BotHands.BestPickaxe( run.Body );
		if ( pick is null )
		{
			Fail( "no pickaxe" );
			return;
		}

		if ( _rock is null || !_rock.IsValid() || _rock.IsFullyBroken )
		{
			if ( _rock is not null )
			{
				Done( "broken" );
				return;
			}

			if ( _spot.LastObject is { } go && go.IsValid() && go.Components.Get<MineableRock>() is { IsFullyBroken: false } r )
				_rock = r;

			if ( _rock is null )
			{
				run.Memory.MarkEmpty( _spot, 3600 );
				Done( "nothing to mine" );
				return;
			}
		}

		BotHands.Equip( run.Body, pick );
		var status = run.Motor.MoveTo( _rock.WorldPosition, 2.2f );
		if ( status == BotMoveStatus.Failed )
		{
			run.Memory.MarkEmpty( _spot, 900 );
			Fail( "unreachable" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		var at = _rock.WorldPosition + Vector3.Up * M( 0.5f );
		run.Motor.Look( at );
		if ( run.Motor.IsLookingAt( at, 10f ) )
			run.Motor.Hold( "Attack1", 0.3f );
	}

	public override void End( BotRun run )
	{
		run.Motor.Release( "Attack1" );
		base.End( run );
	}
}

/// <summary>Fight one creature: close in, face it, swing on a steady beat; give up a chase it cannot win.</summary>
sealed class FightActivity : BotActivity
{
	readonly GameObject _target;
	readonly EntityVitals _vitals;
	double _nextSwingAt;
	float _lastHealth = -1;
	double _lastHitAt;

	public FightActivity( GameObject target, EntityVitals vitals )
	{
		_target = target;
		_vitals = vitals;
	}

	public override string Key => "fight:" + _target.Id;
	public override string Label => $"fighting {Describe( _target, _vitals )}";
	public override string Group => "fighting";
	public override double TimeoutSeconds => 120.0;

	public static string Describe( GameObject target, EntityVitals vitals )
	{
		if ( target is null || !target.IsValid() )
			return "something";

		var animal = target.Components.Get<AnimalBrain>( FindMode.EverythingInSelfAndAncestors );
		if ( animal is not null )
			return AnimalBrain.AnimalSpeciesLabel( animal.Species );

		return vitals is not null && vitals.IsValid() ? BotSenses.FeralLabel( vitals ) : target.Name;
	}

	float _startMeters = -1;

	/// <summary>The target is held (a bola's snare): sprint straight in, no creeping.</summary>
	public bool Rush { get; set; }

	public override void Begin( BotRun run )
	{
		_lastHitAt = run.Now;
		_startMeters = Meters( run.Body.Position, _target.WorldPosition );
	}

	public override void Tick( BotRun run, float dt )
	{
		if ( _target is null || !_target.IsValid() || _vitals is null || !_vitals.IsValid() || _vitals.IsDead )
		{
			if ( _vitals is not null && (!_vitals.IsValid() || _vitals.IsDead) )
			{
				run.Journal.First( $"killed a {Describe( _target, _vitals )}" );
				Done( "killed" );
			}
			else
				Done( "gone" );
			return;
		}

		if ( _lastHealth < 0 || _vitals.CurrentHealth < _lastHealth - 0.01f )
			_lastHitAt = run.Now;
		_lastHealth = _vitals.CurrentHealth;

		var dist = Meters( run.Body.Position, _target.WorldPosition );
		// Lost: 20 m further than where the chase began (or past 100 m). A plain 70 m cut failed every fight that started on a
		// deer seen 70-90 m away the same tick, and the hunt started the next one: 28,310 "chase_lost" in the second run.
		if ( _startMeters < 0 )
			_startMeters = dist;
		if ( dist > Math.Min( 100f, Math.Max( 70f, _startMeters + 20f ) ) || run.Now - _lastHitAt > 45.0 )
		{
			run.Journal.Problem( "chase_lost", Describe( _target, _vitals ) );
			Fail( "lost it" );
			return;
		}

		var weapon = BotHands.BestWeapon( run.Body );
		if ( weapon is not null )
			BotHands.Equip( run.Body, weapon );

		TrackSweeps( run );

		// Aim at the middle of what is there, and crouch for anything low: the hit is the weapon's own arc, which follows the
		// view's pitch, and a standing swing at "0.7 m up" passed over every badger (ninth run: 72 swings, 0 hits).
		var bounds = _target.GetBounds();
		var low = bounds.Size.z < M( 0.9f );
		var chest = low ? bounds.Center : _target.WorldPosition + Vector3.Up * Math.Min( M( 0.7f ), Math.Max( M( 0.3f ), bounds.Size.z * 0.6f ) );
		if ( dist > 1.5f )
		{
			run.Motor.Rush = Rush;
			var status = run.Motor.MoveTo( _target.WorldPosition, 1.2f );
			run.Motor.Rush = false;
			// Creep up on animals that have not bolted yet (never on one a bola holds: its root lasts 5 s).
			if ( Rush )
				run.Motor.Release( "Duck" );
			else if ( dist < 20f && dist > 6f && _target.Components.Get<AnimalBrain>( FindMode.EverythingInSelfAndAncestors ) is not null )
				run.Motor.Hold( "Duck", 0.2f );
			if ( status == BotMoveStatus.Failed )
			{
				Fail( "unreachable" );
				return;
			}

			// Swing only inside the weapon's reach (about 2 m): from 3 m every swing fell short of a moving badger.
			if ( dist > 2.0f )
			{
				run.Motor.Look( chest );
				return;
			}
		}
		else
		{
			run.Motor.Stop();
		}

		if ( low )
			run.Motor.Hold( "Duck", 0.25f );
		run.Motor.Look( chest );
		if ( run.Now >= _nextSwingAt && run.Motor.IsLookingAt( chest, 14f ) )
		{
			_nextSwingAt = run.Now + 0.95;
			run.Motor.Tap( "Attack1", 0.08f );
			run.Telemetry.Swung( Describe( _target, _vitals ) );
			_swings++;
		}

		_lastLow = low;
		_lastDist = dist;
	}

	int _swings;
	int _sweepsOnTarget;
	int _sweepsOther;
	int _sweepsNothing;
	string _otherHit;
	int _lastSweepSeq = -1;
	bool _lastLow;
	float _lastDist;

	/// <summary>Count what each of the bot's swings met, from the host's sweep summary (<see cref="PlayerCombat.LastMeleeSweepSummary"/>).</summary>
	void TrackSweeps( BotRun run )
	{
		var combat = run.Body.Pawn.Components.Get<PlayerCombat>();
		if ( combat is null )
			return;

		var summary = combat.LastMeleeSweepSummary;
		if ( _lastSweepSeq < 0 )
		{
			_lastSweepSeq = summary.IntentSequence;
			return;
		}

		if ( summary.IntentSequence == _lastSweepSeq )
			return;

		_lastSweepSeq = summary.IntentSequence;
		if ( !summary.AnyHit )
		{
			_sweepsNothing++;
			return;
		}

		var hit = run.Scene.Directory.FindByGuid( summary.FirstHitTargetId );
		if ( hit is not null && hit.IsValid() && (hit == _target || hit.Root == _target.Root) )
			_sweepsOnTarget++;
		else
		{
			_sweepsOther++;
			_otherHit = hit is not null && hit.IsValid() ? hit.Name : "something";
		}
	}

	public override void End( BotRun run )
	{
		run.Motor.Release( "Duck" );
		// A fight of 6+ swings that landed none on its target says what the swings met instead.
		if ( _swings >= 6 && _sweepsOnTarget == 0 )
			run.Journal.Problem( "melee_no_hit", $"{Describe( _target, _vitals )}: {_swings} swings, sweeps hit nothing {_sweepsNothing}, something else {_sweepsOther}{(_otherHit is null ? "" : $" ({_otherHit})")}, last at {_lastDist:0.0} m, {(_lastLow ? "crouched at a low target" : "standing")}, holding {run.Body.Equipment?.GetSlotResourceId( EquipmentSlot.MainHand ) ?? "hands"}" );
		base.End( run );
	}
}

/// <summary>Run from a fight it is losing: toward home if it has one, straight away otherwise.</summary>
sealed class FleeActivity : BotActivity
{
	readonly Vector3 _from;
	Vector3 _to;

	public FleeActivity( Vector3 from ) => _from = from;

	public override string Key => "flee";
	public override string Label => "running away to heal";
	public override string Group => "fighting";
	public override double TimeoutSeconds => 25.0;

	public override void Begin( BotRun run )
	{
		var pos = run.Body.Position;
		var away = (pos - _from).WithZ( 0f );
		if ( away.Length < 1f )
			away = Vector3.Forward;
		// Home only when it is somewhere to run to: already standing at home, run straight away from the threat instead.
		var home = run.Memory.Home;
		_to = home.HasValue && Meters( pos, home.Value ) > 15f ? home.Value : pos + away.Normal * M( 45f );
		run.Journal.Note( "flee", $"health {run.Body.Health01:P0}" );
	}

	public override void Tick( BotRun run, float dt )
	{
		if ( Meters( run.Body.Position, _from ) > 40f )
		{
			Done();
			return;
		}

		if ( run.Motor.MoveTo( _to, 3f ) != BotMoveStatus.Moving )
			Done();
	}
}

/// <summary>Eat: put the food in hand and click, the way the hotbar food works.</summary>
sealed class EatActivity : BotActivity
{
	readonly string _food;
	bool _clicked;

	public EatActivity( string food ) => _food = food;

	public override string Key => "eat";
	public override string Label => $"eating {BotSenses.ResourceName( _food )}";
	public override string Group => "survival";
	public override double TimeoutSeconds => 4.0;

	public override void Tick( BotRun run, float dt )
	{
		run.Motor.Stop();
		// After the click the last one is gone from the hand: that is the meal working, not a failure (seventh run: every
		// eat_not_in_hand line had no food carried at all, the one just eaten).
		if ( _clicked && BotHands.CountUsable( run.Body, _food ) == 0 )
		{
			run.Journal.First( $"ate {_food}" );
			Done( "ate the last one" );
			return;
		}

		if ( !BotHands.Equip( run.Body, _food ) )
		{
			run.Journal.Problem( "eat_not_in_hand", $"{_food}: {BotHands.HoldDiagnosis( run.Body, _food )}" );
			Fail( "could not hold it" );
			return;
		}

		if ( !_clicked && run.Now - StartedAt > 0.5 )
		{
			_clicked = true;
			run.Motor.Tap( "Attack1", 0.08f );
		}

		if ( run.Now - StartedAt > 1.5 )
		{
			run.Journal.First( $"ate {_food}" );
			Done();
		}
	}
}

/// <summary>Night: go home, lie in the bed (E), wait for the morning.</summary>
sealed class SleepActivity : BotActivity
{
	readonly BuildBed _bed;
	readonly Vector3 _approach;
	bool _wasInBed;
	bool _viaDone;

	/// <summary>Walk here first (the hut's door).</summary>
	public Vector3? Via { get; init; }
	double _aimSince = -1;
	double _nextTapAt;

	public SleepActivity( BuildBed bed, Vector3 approach )
	{
		_bed = bed;
		_approach = approach;
	}

	public override string Key => "sleep";
	public override string Label => _wasInBed ? "sleeping" : "going to bed";
	public override string Group => "home";
	public override double TimeoutSeconds => 900.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( _bed is null || !_bed.IsValid() )
		{
			Fail( "bed gone" );
			return;
		}

		if ( run.Body.InBed )
		{
			_wasInBed = true;
			run.Motor.Stop();
			return;
		}

		if ( _wasInBed )
		{
			run.Journal.First( "slept through a night" );
			Done( "morning" );
			return;
		}

		if ( !EnvironmentDayNightCycle.CanSleepNow( out _ ) )
		{
			Done( "not night" );
			return;
		}

		if ( Via.HasValue && !_viaDone )
		{
			var via = run.Motor.MoveTo( Via.Value, 0.8f );
			if ( via == BotMoveStatus.Arrived || Meters( run.Body.Position, _approach ) < 1.5f )
				_viaDone = true;
			else if ( via == BotMoveStatus.Failed )
			{
				Fail( "could not reach the door" );
				return;
			}
			else
				return;
		}

		var status = run.Motor.MoveTo( _approach, 0.8f );
		if ( status == BotMoveStatus.Failed )
		{
			Fail( "could not reach the bed" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		var at = _bed.WorldPosition + Vector3.Up * M( 0.3f );
		run.Motor.Look( at );
		if ( _aimSince < 0 )
			_aimSince = run.Now;

		if ( run.Now < _nextTapAt )
			return;

		_nextTapAt = run.Now + 1.5;
		if ( ReferenceEquals( run.Body.Interaction?.FocusedBed, _bed ) )
			run.Motor.Tap( "Use" );
		else if ( run.Now - _aimSince > 4.0 )
			run.Body.Interaction?.OwnerUseBed( _bed );
	}
}

/// <summary>Empty a container in reach (POI chest, camp basket, corpse bag): a shift-click on every slot.</summary>
sealed class LootActivity : BotActivity
{
	readonly MemorySpot _spot;

	public LootActivity( MemorySpot spot ) => _spot = spot;

	public override string Key => "loot:" + (_spot.LastObject?.Id.ToString() ?? _spot.Position.ToString());
	public override string Label => "looting a container";
	public override string Group => "gathering";
	public override double TimeoutSeconds => 120.0;

	public override void Tick( BotRun run, float dt )
	{
		var container = _spot.LastObject is { } go && go.IsValid()
			? go.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants )
			: null;
		if ( container is null || !container.IsValid() || container.IsEmpty )
		{
			run.Memory.MarkEmpty( _spot, 1e7 );
			Done( "empty" );
			return;
		}

		var status = run.Motor.MoveTo( container.WorldPosition, 1.6f );
		if ( status == BotMoveStatus.Failed )
		{
			run.Memory.MarkEmpty( _spot, 1800 );
			Fail( "unreachable" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		run.Motor.Look( container.WorldPosition + Vector3.Up * M( 0.3f ) );
		var moved = BotHands.LootAll( run.Body, container );
		run.Journal.Note( "loot", $"took {moved} item(s) from {container.GameObject.Name}" );
		run.Journal.First( "looted a container" );
		run.Memory.MarkEmpty( _spot, 1e7 );
		Done( moved > 0 ? "looted" : "bag full" );
	}
}

/// <summary>Craft one recipe: walk to the station it needs, then what the crafting menu's button does.</summary>
sealed class CraftActivity : BotActivity
{
	readonly string _recipeId;
	readonly GameObject _station;
	readonly Vector3? _standAt;
	bool _requested;
	int _countBefore;
	double _requestedAt;
	bool _viaDone;

	/// <summary>Walk here first (the hut's door, so the bot does not walk into its walls).</summary>
	public Vector3? Via { get; init; }

	public CraftActivity( string recipeId, GameObject station, Vector3? standAt )
	{
		_recipeId = recipeId;
		_station = station;
		_standAt = standAt;
	}

	public override string Key => "craft:" + _recipeId;
	public override string Label => $"crafting {RecipeKnowledge.DisplayName( _recipeId )}";
	public override string Group => "crafting";
	public override double TimeoutSeconds => 120.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( Via.HasValue && !_viaDone && !_requested )
		{
			var via = run.Motor.MoveTo( Via.Value, 0.8f );
			if ( via == BotMoveStatus.Arrived || (_standAt.HasValue && Meters( run.Body.Position, _standAt.Value ) < 1.5f) )
				_viaDone = true;
			else if ( via == BotMoveStatus.Failed )
			{
				Fail( "could not reach the door" );
				return;
			}
			else
				return;
		}

		if ( _standAt.HasValue && !_requested )
		{
			var status = run.Motor.MoveTo( _standAt.Value, 0.8f );
			if ( status == BotMoveStatus.Failed )
			{
				Fail( "could not reach the station" );
				return;
			}

			if ( status != BotMoveStatus.Arrived )
				return;

			if ( _station is not null && _station.IsValid() )
				run.Motor.Look( _station.WorldPosition + Vector3.Up * M( 0.8f ) );
		}

		if ( !_requested )
		{
			run.Motor.Stop();
			_countBefore = run.Body.Count( _recipeId );
			_requested = run.Body.Inventory.OwnerTryCraftRecipe( _recipeId );
			_requestedAt = run.Now;
			if ( !_requested )
			{
				run.Journal.Problem( "craft_refused", _recipeId );
				Fail( "refused" );
			}

			return;
		}

		if ( run.Body.Count( _recipeId ) > _countBefore )
		{
			run.Journal.First( $"crafted {_recipeId}" );
			Done( "crafted" );
			return;
		}

		if ( run.Now - _requestedAt > 2.0 )
		{
			run.Journal.Problem( "craft_refused", $"{_recipeId} (host refused: station, recipe or room)" );
			Fail( "refused" );
		}
	}
}

/// <summary>
/// Build a piece the way a player does when costs are real: hammer in hand, lay the blueprint (hammer's place intent), then E on
/// the blueprint to finish it, which takes the materials (<see cref="BuildAuthority.TryBuildBlueprint"/>).
/// </summary>
sealed class BuildPieceActivity : BotActivity
{
	readonly string _pieceId;
	readonly string _slot;
	readonly Vector3 _pos;
	readonly Rotation _rot;
	readonly Vector3 _standAt;
	readonly Action<GameObject> _onBuilt;
	int _placeTries;
	double _placedAt = -1;
	double _aimSince = -1;
	double _nextTapAt;
	BuildPiece _piece;
	bool _viaDone;

	/// <summary>Walk here first (the hut's door, for pieces inside it).</summary>
	public Vector3? Via { get; init; }

	public BuildPieceActivity( string pieceId, string slot, Vector3 pos, Rotation rot, Vector3 standAt, Action<GameObject> onBuilt )
	{
		_pieceId = pieceId;
		_slot = slot;
		_pos = pos;
		_rot = rot;
		_standAt = standAt;
		_onBuilt = onBuilt;
	}

	public override string Key => "build:" + _slot;
	public override string Label => $"building {_pieceId}";
	public override string Group => "building";
	public override double TimeoutSeconds => 90.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( Via.HasValue && !_viaDone )
		{
			var via = run.Motor.MoveTo( Via.Value, 0.8f );
			if ( via == BotMoveStatus.Arrived || Meters( run.Body.Position, _standAt ) < 1.5f )
				_viaDone = true;
			else if ( via == BotMoveStatus.Failed )
			{
				Fail( "could not reach the door" );
				return;
			}
			else
				return;
		}

		var status = run.Motor.MoveTo( _standAt, 0.8f );
		if ( status == BotMoveStatus.Failed )
		{
			Fail( "could not reach the spot" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		if ( !BotHands.Equip( run.Body, "build_hammer" ) )
		{
			Fail( "no hammer" );
			return;
		}

		run.Motor.Look( _pos );
		if ( _piece is null || !_piece.IsValid() )
		{
			_piece = FindPiece( run );
			if ( _piece is null )
			{
				if ( _placedAt > 0 && run.Now - _placedAt < 1.5 )
					return;

				if ( _placeTries >= 3 )
				{
					run.Journal.Problem( "place_refused", $"{_pieceId} at {_slot}" );
					Fail( "refused" );
					return;
				}

				_placeTries++;
				_placedAt = run.Now;
				run.Body.Equipment.OwnerRequestPlacePiece( _pieceId, _pos, _rot, true );
				return;
			}
		}

		if ( !_piece.IsBlueprint )
		{
			run.Journal.First( $"built {_pieceId}" );
			_onBuilt?.Invoke( _piece.GameObject );
			Done( "built" );
			return;
		}

		var center = _piece.WorldPosition;
		run.Motor.Look( center );
		if ( _aimSince < 0 )
			_aimSince = run.Now;

		if ( run.Now < _nextTapAt )
			return;

		_nextTapAt = run.Now + 1.0;
		if ( ReferenceEquals( run.Body.Interaction?.FocusedBlueprint, _piece ) )
			run.Motor.Tap( "Use" );
		else if ( run.Now - _aimSince > 3.0 )
		{
			// The blueprint is not under the reticule from here: do what E on it does.
			var reach = run.Body.Interaction?.BlueprintBuildReachMeters ?? 6f;
			if ( !BuildAuthority.TryBuildBlueprint( run.Body.Pawn, _piece, reach ) && run.Now - _aimSince > 8.0 )
			{
				run.Journal.Problem( "blueprint_refused", $"{_pieceId} (materials?)" );
				Fail( "could not finish" );
			}
		}
	}

	BuildPiece FindPiece( BotRun run )
	{
		BuildPiece best = null;
		var bestSq = M( 1.5f ) * M( 1.5f );
		foreach ( var piece in run.Scene.GetAllComponents<BuildPiece>() )
		{
			if ( piece is null || !piece.IsValid() || !string.Equals( piece.PieceId, _pieceId, StringComparison.OrdinalIgnoreCase ) )
				continue;

			var sq = (piece.WorldPosition - _pos).LengthSquared;
			if ( sq >= bestSq )
				continue;

			best = piece;
			bestSq = sq;
		}

		return best;
	}
}

/// <summary>Feed the campfire wood (E on it), up to a few units.</summary>
sealed class FuelFireActivity : BotActivity
{
	readonly Campfire _fire;
	readonly int _target;
	double _nextTapAt;
	double _aimSince = -1;

	public FuelFireActivity( Campfire fire, int targetUnits )
	{
		_fire = fire;
		_target = targetUnits;
	}

	public override string Key => "fuel";
	public override string Label => "feeding the campfire";
	public override string Group => "home";
	public override double TimeoutSeconds => 60.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( _fire is null || !_fire.IsValid() || _fire.FuelUnits >= _target || run.Body.Count( Campfire.FuelResourceId ) <= 0 )
		{
			Done();
			return;
		}

		var status = run.Motor.MoveTo( _fire.WorldPosition, 1.8f );
		if ( status == BotMoveStatus.Failed )
		{
			Fail( "unreachable" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		run.Motor.Look( _fire.WorldPosition );
		if ( _aimSince < 0 )
			_aimSince = run.Now;

		if ( run.Now < _nextTapAt )
			return;

		_nextTapAt = run.Now + 0.6;
		if ( ReferenceEquals( run.Body.Interaction?.FocusedCampfire, _fire ) )
			run.Motor.Tap( "Use" );
		else if ( run.Now - _aimSince > 3.0 )
			_fire.HostTryAddFuelFrom( run.Body.Inventory );
	}
}

/// <summary>The drying rack: put hides in its slots and take finished leather out (E on the slots).</summary>
sealed class RackActivity : BotActivity
{
	readonly CraftingSlotStation _rack;
	readonly Vector3 _standAt;

	public RackActivity( CraftingSlotStation rack, Vector3 standAt )
	{
		_rack = rack;
		_standAt = standAt;
	}

	public override string Key => "rack";
	public override string Label => "tending the drying rack";
	public override string Group => "crafting";
	public override double TimeoutSeconds => 60.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( _rack is null || !_rack.IsValid() )
		{
			Fail( "rack gone" );
			return;
		}

		var status = run.Motor.MoveTo( _standAt, 0.8f );
		if ( status == BotMoveStatus.Failed )
		{
			Fail( "unreachable" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		run.Motor.Look( _rack.WorldPosition + Vector3.Up * M( 0.8f ) );
		if ( !_rack.IsWithinUseRange( run.Body.Pawn ) )
		{
			run.Motor.MoveTo( _rack.WorldPosition, 1.5f );
			return;
		}

		// What E does on each slot: take finished leather, fill empty slots with hides.
		if ( _rack.ReadyCount > 0 )
			_rack.HostCollectReady( run.Body.Inventory );

		var added = 0;
		for ( var slot = 0; slot < _rack.SlotCount && run.Body.Count( "resource_hide" ) > 0; slot++ )
		{
			if ( _rack.HostAddToSlot( slot, "resource_hide", run.Body.Inventory ) )
				added++;
		}

		if ( added > 0 )
			run.Journal.Note( "rack", $"put {added} hide(s) on the drying rack" );
		Done();
	}
}

/// <summary>Fire the grapple at a tree (the hook worn on the gauntlet), then let go.</summary>
sealed class GrappleActivity : BotActivity
{
	readonly MemorySpot _treeSpot;
	ChopableTree _tree;
	double _nextFireAt;
	double _attachedAt = -1;

	public GrappleActivity( MemorySpot treeSpot ) => _treeSpot = treeSpot;

	public override string Key => "grapple";
	public override string Label => "trying the grapple";
	public override string Group => "quests";
	public override double TimeoutSeconds => 60.0;

	public override void Tick( BotRun run, float dt )
	{
		var movement = run.Body.Movement;
		if ( movement is null || !movement.HasGrappleEquipped() )
		{
			Fail( "no hook worn" );
			return;
		}

		if ( movement.GrappleAttached )
		{
			if ( _attachedAt < 0 )
			{
				_attachedAt = run.Now;
				run.Journal.First( "grappled" );
			}

			run.Motor.Stop();
			if ( run.Now - _attachedAt > 1.5 )
			{
				run.Motor.Tap( movement.GrappleAction );
				Done( "attached" );
			}

			return;
		}

		if ( _attachedAt > 0 )
		{
			Done( "attached" );
			return;
		}

		_tree ??= _treeSpot.LastObject is { } go && go.IsValid() ? go.Components.Get<ChopableTree>() : null;
		var anchor = _tree is not null && _tree.IsValid() ? _tree.WorldPosition : _treeSpot.Position;
		var status = run.Motor.MoveTo( anchor, 9f );
		if ( status == BotMoveStatus.Failed )
		{
			Fail( "unreachable" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		var aim = anchor + Vector3.Up * M( 4.5f );
		run.Motor.Look( aim );
		if ( run.Now >= _nextFireAt && run.Motor.IsLookingAt( aim, 6f ) && movement.HasValidAimTarget )
		{
			_nextFireAt = run.Now + 2.0;
			run.Motor.Tap( movement.GrappleAction );
		}
	}
}

/// <summary>Drop a pin on the map page, the way a double click on the map does (on a remembered camp, else on home).</summary>
sealed class MapPinActivity : BotActivity
{
	public override string Key => "map_pin";
	public override string Label => "marking the map";
	public override string Group => "quests";

	public override void Tick( BotRun run, float dt )
	{
		var spot = run.Memory.Nearest( "camp", run.Body.Position );
		var where = spot?.Position ?? run.Memory.Home ?? run.Body.Position;
		var meters = TerrainWorldUnits.EngineToMeters( where );
		var pin = LocalMapMarkup.AddPin( LocalMapMarkup.SelectedPinIcon, new Vector2( meters.x, meters.y ) );
		run.Body.Quests?.OwnerReport( QuestEventIds.MapMarkerPlaced, pin.Icon );
		run.Journal.First( spot is not null ? "pinned a scav camp on the map" : "pinned home on the map" );
		Done();
	}
}

/// <summary>Put on armor / the hook / the wingsuit (a shift-click from the bag onto the paperdoll).</summary>
sealed class WearActivity : BotActivity
{
	readonly string _item;

	public WearActivity( string item ) => _item = item;

	public override string Key => "wear:" + _item;
	public override string Label => $"putting on {BotSenses.ResourceName( _item )}";
	public override string Group => "crafting";
	public override double TimeoutSeconds => 5.0;

	public override void Tick( BotRun run, float dt )
	{
		run.Motor.Stop();
		if ( BotHands.Wear( run.Body, _item ) )
		{
			run.Journal.First( $"wore {_item}" );
			Done();
		}
		else
		{
			run.Journal.Problem( "wear_refused", _item );
			Fail( "would not fit" );
		}
	}
}

/// <summary>Build the next part of a vehicle blueprint (E on the part, which takes its materials).</summary>
sealed class VehiclePartActivity : BotActivity
{
	readonly Vehicle _vehicle;
	readonly int _part;
	double _aimSince = -1;
	double _nextTapAt;

	public VehiclePartActivity( Vehicle vehicle, int part )
	{
		_vehicle = vehicle;
		_part = part;
	}

	public override string Key => $"vehicle_part:{_part}";
	public override string Label => $"building the skiff ({PartName()})";
	public override string Group => "building";
	public override double TimeoutSeconds => 60.0;

	string PartName()
	{
		var parts = _vehicle?.ConstructionParts;
		return parts is not null && _part < parts.Count ? parts[_part].DisplayName : $"part {_part + 1}";
	}

	public override void Tick( BotRun run, float dt )
	{
		if ( _vehicle is null || !_vehicle.IsValid() )
		{
			Fail( "vehicle gone" );
			return;
		}

		if ( _vehicle.IsPartBuilt( _part ) || !_vehicle.IsUnderConstruction )
		{
			run.Journal.First( $"built skiff part {PartName()}" );
			Done();
			return;
		}

		var status = run.Motor.MoveTo( _vehicle.WorldPosition, 2.8f );
		if ( status == BotMoveStatus.Failed )
		{
			Fail( "unreachable" );
			return;
		}

		if ( status != BotMoveStatus.Arrived )
			return;

		run.Motor.Look( _vehicle.WorldPosition + Vector3.Up * M( 0.6f ) );
		if ( _aimSince < 0 )
			_aimSince = run.Now;

		if ( run.Now < _nextTapAt )
			return;

		_nextTapAt = run.Now + 1.0;
		var interaction = run.Body.Interaction;
		if ( ReferenceEquals( interaction?.FocusedVehicle, _vehicle ) && interaction.FocusedVehiclePartIndex == _part )
			run.Motor.Tap( "Use" );
		else if ( run.Now - _aimSince > 3.0 && !_vehicle.HostTryBuildPart( run.Body.Pawn, _part ) && run.Now - _aimSince > 8.0 )
		{
			run.Journal.Problem( "vehicle_part_refused", PartName() );
			Fail( "refused" );
		}
	}
}

/// <summary>
/// Take the skiff somewhere: walk to it, crank the rotor (hold E on the crank) and let the brake off when it is on, get in at the
/// tiller (E), steer there with W / A / D, get out (E).
/// </summary>
sealed class RideActivity : BotActivity
{
	readonly Vehicle _vehicle;
	readonly Vector3 _to;
	double _stepSince = -1;
	string _step = "";
	bool _arrived;
	double _nextExitTapAt;
	double _nextBoardTapAt;

	public RideActivity( Vehicle vehicle, Vector3 to )
	{
		_vehicle = vehicle;
		_to = to;
	}

	public override string Key => "ride";
	public override string Label => _step == "drive" ? "riding the skiff" : $"getting the skiff going ({_step})";
	public override string Group => "travel";
	public override double TimeoutSeconds => 400.0;

	void Step( BotRun run, string step )
	{
		if ( _step == step )
			return;

		_step = step;
		_stepSince = run.Now;
	}

	public override void Tick( BotRun run, float dt )
	{
		if ( _vehicle is null || !_vehicle.IsValid() )
		{
			Fail( "skiff gone" );
			return;
		}

		var body = run.Body;
		if ( body.IsSeated )
		{
			Step( run, "drive" );
			if ( !_arrived )
			{
				var status = run.Motor.MoveTo( _to, 10f, allowWater: true );
				if ( status == BotMoveStatus.Arrived || status == BotMoveStatus.Failed )
					_arrived = true;
				return;
			}

			run.Motor.Stop();
			Step( run, "get out" );
			if ( run.Now >= _nextExitTapAt )
			{
				_nextExitTapAt = run.Now + 1.2;
				run.Motor.Tap( "Use" );
			}

			if ( run.Now - _stepSince > 3.0 )
				Vehicle.HostEjectIfSeated( body.Pawn );
			return;
		}

		if ( _arrived )
		{
			run.Journal.First( "rode the skiff" );
			Done( "there" );
			return;
		}

		var walk = run.Motor.MoveTo( _vehicle.WorldPosition, 2.2f );
		if ( walk == BotMoveStatus.Failed )
		{
			Fail( "could not reach the skiff" );
			return;
		}

		if ( walk != BotMoveStatus.Arrived )
			return;

		if ( _vehicle.HoverBrakeOn )
			HoldHandle( run, VehicleHandle.Brake, Vehicle.BrakeTag, "brake" );
		else if ( _vehicle.NeedsCrank )
			HoldHandle( run, VehicleHandle.Crank, Vehicle.CrankTag, "crank" );
		else
			Board( run );
	}

	void HoldHandle( BotRun run, VehicleHandle handle, string tag, string step )
	{
		Step( run, step );
		var part = FindTagged( tag );
		var at = part?.WorldPosition ?? _vehicle.WorldPosition;
		run.Motor.Look( at );
		var interaction = run.Body.Interaction;
		if ( ReferenceEquals( interaction?.FocusedVehicle, _vehicle ) && interaction.FocusedVehicleHandle == handle )
		{
			run.Motor.Hold( "Use", 0.3f );
			return;
		}

		// Not under the reticule after a few seconds: the hold the E key sends.
		if ( run.Now - _stepSince > 4.0 )
		{
			_vehicle.HostSetHandleHold( run.Body.Pawn, handle, true );
			if ( run.Now - _stepSince > 4.0 + (handle == VehicleHandle.Crank ? _vehicle.HoverSpinUpSeconds + 0.5 : _vehicle.HoverBrakeHoldSeconds + 0.5) )
			{
				_vehicle.HostSetHandleHold( run.Body.Pawn, handle, false );
				_stepSince = run.Now;
			}
		}
	}

	void Board( BotRun run )
	{
		Step( run, "board" );
		run.Motor.Release( "Use" );
		run.Motor.Look( _vehicle.WorldPosition + Vector3.Up * M( 0.8f ) );
		var interaction = run.Body.Interaction;
		if ( run.Now - _stepSince < 0.5 )
			return;

		if ( ReferenceEquals( interaction?.FocusedVehicle, _vehicle ) && interaction.FocusedVehicleHandle == VehicleHandle.None
		     && interaction.FocusedVehiclePartIndex < 0 && run.Now >= _nextBoardTapAt )
		{
			_nextBoardTapAt = run.Now + 1.2;
			run.Motor.Tap( "Use" );
		}
		else if ( run.Now - _stepSince > 4.0 && _vehicle.CanEnter( run.Body.Pawn ) )
			_vehicle.HostTryEnter( run.Body.Pawn );
	}

	GameObject FindTagged( string tag )
	{
		foreach ( var child in _vehicle.GameObject.GetAllObjects( true ) )
		{
			if ( child.Tags.Has( tag ) )
				return child;
		}

		return null;
	}

	public override void End( BotRun run )
	{
		run.Motor.Release( "Use" );
		base.End( run );
	}
}

/// <summary>
/// Hunt one kind of creature: fight one in sight, else walk to where the bot last saw that kind, else go looking. Ends after a
/// kill so the caller re-checks what it still needs.
/// </summary>
sealed class HuntActivity : BotActivity
{
	readonly string _kind;
	readonly string _what;
	BotActivity _sub;
	MemorySpot _spot;

	readonly HashSet<Guid> _gaveUp = new();

	public HuntActivity( string kind, string what )
	{
		_kind = kind;
		_what = what;
	}

	public override string Key => "hunt:" + _kind;
	public override string Label => _sub is FightActivity or StalkActivity ? _sub.Label : $"hunting {_what}" + (_sub is ExploreActivity ? " (searching)" : "");
	public override string Group => "fighting";
	public override double TimeoutSeconds => 600.0;

	public override void Tick( BotRun run, float dt )
	{
		if ( _sub is FightActivity fight )
		{
			fight.Tick( run, dt );
			if ( fight.Finished )
			{
				var killed = fight.Outcome == "killed";
				fight.End( run );
				_sub = null;
				if ( killed )
				{
					Done( "killed" );
					return;
				}
			}
			else
				return;
		}

		if ( _sub is StalkActivity stalk )
		{
			stalk.Tick( run, dt );
			if ( !stalk.Finished )
				return;
			var killed = stalk.Outcome == "killed";
			if ( !killed && stalk.TargetId is { } lost )
				_gaveUp.Add( lost );
			stalk.End( run );
			_sub = null;
			if ( killed )
			{
				Done( "killed" );
				return;
			}
		}

		var target = FindVisible( run, out var vitals );
		if ( target is not null && !_gaveUp.Contains( target.Id ) )
		{
			_sub?.End( run );
			// Prey that runs (a deer outruns a player, 8.5 m/s against 5.85): circle behind it, sneak in and throw a bola first.
			var brain = target.Components.Get<AnimalBrain>( FindMode.EverythingInSelfAndAncestors );
			_sub = brain is not null && brain.IsCalm && StalkActivity.IsPrey( brain )
				? new StalkActivity( brain, vitals ) { StartedAt = run.Now }
				: new FightActivity( target, vitals ) { StartedAt = run.Now };
			_sub.Begin( run );
			return;
		}

		_spot ??= run.Memory.Nearest( _kind, run.Body.Position );
		if ( _spot is not null )
		{
			if ( _sub is ExploreActivity )
			{
				_sub.End( run );
				_sub = null;
			}

			var status = run.Motor.MoveTo( _spot.Position, 12f );
			if ( status == BotMoveStatus.Arrived || status == BotMoveStatus.Failed )
			{
				// Herds and camps move on; look again later.
				run.Memory.MarkEmpty( _spot, 420 );
				_spot = null;
			}

			return;
		}

		if ( _sub is not ExploreActivity )
		{
			_sub?.End( run );
			_sub = new ExploreActivity( null, $"looking for {_what}" ) { StartedAt = run.Now };
			_sub.Begin( run );
		}

		_sub.Tick( run, dt );
	}

	GameObject FindVisible( BotRun run, out EntityVitals vitals )
	{
		vitals = null;
		var senses = run.Senses;
		if ( _kind.StartsWith( "animal:", StringComparison.Ordinal ) )
		{
			var species = _kind.Substring( "animal:".Length );
			foreach ( var animal in senses.VisibleAnimals )
			{
				if ( animal.IsValid() && animal.Species.ToString().Equals( species, StringComparison.OrdinalIgnoreCase ) && animal.Vitals.IsValid() )
				{
					vitals = animal.Vitals;
					return animal.GameObject;
				}
			}
		}
		else if ( _kind.StartsWith( "feral:", StringComparison.Ordinal ) )
		{
			var type = _kind.Substring( "feral:".Length );
			foreach ( var feral in senses.VisibleFerals )
			{
				if ( feral.IsValid() && feral.EnemyType.ToString().Equals( type, StringComparison.OrdinalIgnoreCase ) )
				{
					vitals = feral;
					return feral.GameObject;
				}
			}
		}
		else if ( _kind.StartsWith( "boss:", StringComparison.Ordinal ) )
		{
			var id = _kind.Substring( "boss:".Length );
			foreach ( var boss in BossEntity.Active )
			{
				if ( boss is null || !boss.IsValid() || boss.IsDefeated || !string.Equals( boss.BossId, id, StringComparison.OrdinalIgnoreCase ) )
					continue;

				if ( Meters( boss.WorldPosition, run.Body.Position ) > BotSenses.CreatureSightMeters )
					continue;

				vitals = boss.Components.Get<EntityVitals>( FindMode.EverythingInSelfAndDescendants );
				if ( vitals is not null )
					return boss.GameObject;
			}
		}

		return null;
	}

	public override void End( BotRun run )
	{
		_sub?.End( run );
		base.End( run );
	}
}

/// <summary>
/// Go somewhere new: pick a point on a ring around the bot that it has not walked near, on dry land unless it has the skiff,
/// biased toward a wanted biome when the quest wants one, held near home until the skiff is built.
/// </summary>
sealed class ExploreActivity : BotActivity
{
	readonly TerrainPreviewBiomeId? _prefer;
	readonly string _label;
	Vector3? _target;
	float _lastYaw;
	BotActivity _ride;
	int _legs;
	readonly List<Vector3> _failed = new();
	readonly Random _rng = new();

	public ExploreActivity( TerrainPreviewBiomeId? prefer, string label )
	{
		_prefer = prefer;
		_label = label;
	}

	public override string Key => "explore:" + (_prefer?.ToString() ?? "any");
	public override string Label => _ride is not null ? $"{_label} by skiff" : _label;
	public override string Group => "exploring";
	public override double TimeoutSeconds => 1e9;

	public override void Tick( BotRun run, float dt )
	{
		if ( _ride is not null )
		{
			_ride.Tick( run, dt );
			if ( !_ride.Finished )
				return;

			_ride.End( run );
			_ride = null;
			_target = null;
		}

		if ( !_target.HasValue )
		{
			_target = PickTarget( run );
			if ( !_target.HasValue )
				return;

			_legs++;
			var skiff = run.Memory.Skiff;
			var skiffReady = skiff.IsValid() && !skiff.IsUnderConstruction;
			if ( skiffReady && Meters( skiff.WorldPosition, run.Body.Position ) < 150f
			     && (!run.World.IsLineWalkable( run.Body.Position, _target.Value ) || _legs % 3 == 0) )
			{
				_ride = new RideActivity( skiff, _target.Value ) { StartedAt = run.Now };
				_ride.Begin( run );
				return;
			}
		}

		var status = run.Motor.MoveTo( _target.Value, 6f );
		if ( status == BotMoveStatus.Arrived )
			_target = null;
		else if ( status == BotMoveStatus.Failed )
		{
			_failed.Add( _target.Value );
			_target = null;
		}
	}

	Vector3? PickTarget( BotRun run )
	{
		var from = run.Body.Position;

		// Plain searching walks the spiral round home (Mark 2026-12-30: "goes out in a direction and slowly wraps around and
		// loops back so it's not just going east then west back home"); looking for another biome keeps the frontier pick below.
		if ( !_prefer.HasValue )
		{
			var hasBoat = run.Memory.Skiff.IsValid() && !run.Memory.Skiff.IsUnderConstruction;
			var next = run.Memory.NextSpiralPoint( from, p => run.World.IsInsideWorld( p ) && (run.World.OnStayLand( p ) || (hasBoat && run.World.InStayBiome( p ))) );
			if ( next.HasValue )
				return next.Value.WithZ( run.World.GroundZ( next.Value, from.z ) );
		}

		var skiff = run.Memory.Skiff;
		var hasSkiff = skiff.IsValid() && !skiff.IsUnderConstruction;
		Vector3? best = null;
		var bestScore = float.MinValue;
		foreach ( var distance in new[] { 90f, 160f, 260f } )
		{
			for ( var i = 0; i < 16; i++ )
			{
				var yaw = i * 22.5f + (float)_rng.NextDouble() * 10f;
				var p = from + Rotation.FromYaw( yaw ).Forward * M( distance );
				if ( !run.World.IsInsideWorld( p ) )
					continue;

				if ( !run.World.InStayBiome( p ) )
					continue;

				var walkable = run.World.IsWalkable( p );
				if ( !walkable && !hasSkiff )
					continue;

				if ( !hasSkiff && !run.World.IsLineWalkable( from, p, 25f ) )
					continue;

				var score = run.Memory.UnvisitedAround( p ) * 3f - distance / 120f + (float)_rng.NextDouble() * 2f;
				score += MathF.Cos( Angles.NormalizeAngle( yaw - _lastYaw ).DegreeToRadian() ) * 1.5f;
				if ( run.Memory.Home is { } home )
				{
					var fromHome = Meters( p, home );
					if ( !hasSkiff && fromHome > 700f )
						score -= (fromHome - 700f) / 100f;
					if ( _prefer.HasValue )
						score += fromHome / 250f;
				}

				if ( _prefer.HasValue && run.World.BiomeAt( p ) == _prefer.Value )
					score += 20f;

				foreach ( var f in _failed )
				{
					if ( Meters( f, p ) < 40f )
						score -= 10f;
				}

				if ( score <= bestScore )
					continue;

				bestScore = score;
				best = p.WithZ( run.World.GroundZ( p, from.z ) );
				_lastYawCandidate = yaw;
			}
		}

		if ( best.HasValue )
			_lastYaw = _lastYawCandidate;
		else
			run.Journal.Problem( "explore_no_target", "nowhere left to walk to from here" );

		return best;
	}

	float _lastYawCandidate;

	public override void End( BotRun run )
	{
		_ride?.End( run );
		base.End( run );
	}
}

/// <summary>
/// Get <paramref name="target"/> of a raw resource: the nearest place the bot remembers for it (a hand node, a tree with the
/// axe, a rock with the pickaxe, a creature that drops it, a container), else go looking. Re-picks a source after each one.
/// </summary>
sealed class GatherActivity : BotActivity
{
	readonly string _resource;
	readonly int _target;
	BotActivity _sub;

	public GatherActivity( string resource, int target )
	{
		_resource = resource;
		_target = target;
	}

	public override string Key => "gather:" + _resource;
	public override string Label => $"gathering {BotSenses.ResourceName( _resource )} ({_have}/{_target})" + (_sub is null ? "" : $": {_sub.Label}");
	public override string Group => _sub?.Group ?? "gathering";
	public override double TimeoutSeconds => 900.0;

	int _have;
	double _nextRepickAt;

	/// <summary>What drops it, for resources that come from creatures (the bestiary's loot, as a player learns it).</summary>
	public static readonly Dictionary<string, (string Kind, string What)> CreatureSources = new( StringComparer.OrdinalIgnoreCase )
	{
		["resource_hide"] = ("animal:whitetail", "whitetail deer"),
		["rawmeat_whitetail"] = ("animal:whitetail", "whitetail deer"),
		["resource_foxPelt"] = ("animal:fox", "foxes"),
		["rawmeat_fox"] = ("animal:fox", "foxes"),
		["resource_feathers"] = ("animal:jay", "blue jays"),
		["resource_spiderSilk"] = ("animal:giantspider", "giant spiders"),
		["resource_claws"] = ("animal:badger", "badgers"),
		["resource_femur"] = ("feral:boneback", "bonebacks"),
		["resource_scrap"] = ("feral:scav", "scavs"),
	};

	public override void Tick( BotRun run, float dt )
	{
		_have = run.Body.Count( _resource );
		if ( _have >= _target )
		{
			Done( "have enough" );
			return;
		}

		// While searching, look again every few seconds: the moment a source comes into sight, go for it.
		if ( _sub is ExploreActivity && run.Now >= _nextRepickAt )
		{
			_nextRepickAt = run.Now + 3.0;
			var found = PickSource( run );
			if ( found is not ExploreActivity )
			{
				_sub.End( run );
				_sub = null;
				found.StartedAt = run.Now;
				found.Begin( run );
				_sub = found;
				return;
			}
		}

		if ( _sub is not null )
		{
			_sub.Tick( run, dt );
			if ( !_sub.Finished && run.Now - _sub.StartedAt < _sub.TimeoutSeconds )
				return;

			_sub.End( run );
			_sub = null;
		}

		_sub = PickSource( run );
		if ( _sub is null )
			return;

		_sub.StartedAt = run.Now;
		_sub.Begin( run );
	}

	BotActivity PickSource( BotRun run )
	{
		var pos = run.Body.Position;
		var options = new List<(float Meters, BotActivity Act)>();

		var node = run.Memory.Nearest( "node:" + _resource, pos );
		if ( node is not null )
			options.Add( (Meters( node.Position, pos ), new HarvestNodeActivity( node, _resource )) );

		if ( _resource == "resource_woodBasic" && BotHands.BestAxe( run.Body ) is not null )
		{
			var tree = run.Memory.Nearest( "tree", pos );
			// The axe gives ten logs a tree: worth a longer walk than a stick.
			if ( tree is not null )
				options.Add( (Meters( tree.Position, pos ) * 0.4f, new ChopActivity( tree )) );
		}

		if ( BotHands.BestPickaxe( run.Body ) is not null )
		{
			var rock = run.Memory.Nearest( "rock:" + _resource, pos );
			if ( rock is not null )
				options.Add( (Meters( rock.Position, pos ) * 0.5f, new MineActivity( rock )) );
		}

		if ( CreatureSources.TryGetValue( _resource, out var creature ) )
		{
			var seen = run.Memory.Nearest( creature.Kind, pos );
			options.Add( (seen is not null ? Meters( seen.Position, pos ) + 30f : 400f, new HuntActivity( creature.Kind, creature.What )) );
		}

		if ( _resource is "resource_scrap" or "resource_femur" )
		{
			var loot = run.Memory.Nearest( "loot", pos );
			if ( loot is not null )
				options.Add( (Meters( loot.Position, pos ), new LootActivity( loot )) );
		}

		if ( options.Count == 0 )
			return new ExploreActivity( null, $"looking for {BotSenses.ResourceName( _resource )}" );

		return options.OrderBy( o => o.Meters ).First().Act;
	}

	public override void End( BotRun run )
	{
		_sub?.End( run );
		base.End( run );
	}
}

/// <summary>
/// Hunting prey that outruns a player, the way a person does it (second run, 2026-12-30: 96 straight chases at deer and not one
/// kill). Circle wide (65 m, outside its sight and hearing) to a spot behind it, then crouch in from behind (crouched it hears a
/// player at 35 % of its 50 m), throw a bola from about 10 m (hold the
/// attack, aim at the legs, let go), then club it while it is snared. It gives up when the animal bolts.
/// </summary>
sealed class StalkActivity : BotActivity
{
	enum Phase { Circle, Sneak, Throw, Shoot, Strike }

	/// <summary>Outside a deer's 60 m sight and its 50 m hearing of a walking player (data/animal_behaviors.json).</summary>
	const float CircleBehindMeters = 65f;
	const float ThrowFromMeters = 8f;
	/// <summary>Bow shots from here: inside a deer's 17.5 m crouched hearing, well inside the bow's 30 m level range.</summary>
	const float ShootFromMeters = 16f;
	/// <summary>A deer that runs is shot at while it is still this close.</summary>
	const float ShootMaxMeters = 28f;

	readonly AnimalBrain _animal;
	readonly EntityVitals _vitals;
	Phase _phase;
	double _phaseAt;
	double _throwHeldAt = -1;
	double _equippedAt = -1;
	int _throwCounterBefore;
	int _bolasBefore;
	bool _spinSeen;
	int _spinRetries;
	double _turnedAt = -1;
	float _throwSeconds;
	int _throws;
	FightActivity _fight;
	double _drawStartedAt = -1;
	float _aimLift;
	int _shots;
	int _shotCounterBefore;
	double _releasedAt = -1;

	/// <summary>A bow that is not worn out and arrows for it (Mark 2027-01-01: "Make it so the bot uses the bow to kill deer").</summary>
	static bool HasBow( BotRun run ) =>
		BotHands.CountUsable( run.Body, "basic_bow" ) > 0 && BotHands.CountUsable( run.Body, "arrow_wood" ) > 0;

	public StalkActivity( AnimalBrain animal, EntityVitals vitals )
	{
		_animal = animal;
		_vitals = vitals;
		TargetId = animal.GameObject.Id;
		_key = "stalk:" + animal.GameObject.Id;
		_what = AnimalBrain.AnimalSpeciesLabel( animal.Species );
	}

	readonly string _key;
	readonly string _what;

	public Guid? TargetId { get; }

	public override string Key => _key;
	public override string Label => $"stalking {_what} ({_phase.ToString().ToLowerInvariant()})";
	public override string Group => "fighting";
	public override double TimeoutSeconds => 240.0;

	/// <summary>Animals that run from a player rather than bite: worth a stalk.</summary>
	public static bool IsPrey( AnimalBrain brain ) => brain.Species is AnimalSpecies.Whitetail;

	public override void Begin( BotRun run )
	{
		run.Motor.Quiet = true;
		_phase = Phase.Circle;
		_phaseAt = run.Now;
	}

	void Go( BotRun run, Phase phase )
	{
		_phase = phase;
		_phaseAt = run.Now;
		run.Journal.Note( "hunt", $"{_what}: {phase.ToString().ToLowerInvariant()} at {Meters( run.Body.Position, _animal.WorldPosition ):0} m" );
	}

	public override void Tick( BotRun run, float dt )
	{
		if ( _animal is null || !_animal.IsValid() || _vitals is null || !_vitals.IsValid() || _vitals.IsDead )
		{
			if ( _vitals is not null && (!_vitals.IsValid() || _vitals.IsDead) )
			{
				run.Journal.First( $"killed a {_what}" );
				Done( "killed" );
			}
			else
				Done( "gone" );
			return;
		}

		var pos = run.Body.Position;
		var at = _animal.WorldPosition;
		var dist = Meters( pos, at );
		var snared = StatusEffects.Has( _animal.GameObject, StatusEffectCatalog.SnaredId );
		var fleeing = _animal.CurrentState == AnimalAiState.Fleeing;

		// With a bow a deer that bolts is still a target while it is in range: shoot after it.
		if ( fleeing && !snared && HasBow( run ) && dist <= ShootMaxMeters && _phase is Phase.Shoot or Phase.Throw or Phase.Sneak )
		{
			if ( _phase != Phase.Shoot )
				Go( run, Phase.Shoot );
		}
		else if ( _phase != Phase.Strike && _phase != Phase.Shoot && fleeing && !snared )
		{
			run.Journal.Problem( "prey_bolted", $"{_what} ran at {dist:0} m while {_phase.ToString().ToLowerInvariant()}" );
			if ( _phase == Phase.Throw && _throwHeldAt >= 0 )
				run.Journal.Note( "hunt", $"{_what}: it ran before the bola landed ({dist:0.0} m, {_throwSeconds:0.0} s spin)" );
			Fail( "it ran" );
			return;
		}

		switch ( _phase )
		{
			case Phase.Circle:
			{
				var behind = at - _animal.WorldRotation.Forward.WithZ( 0f ).Normal * M( CircleBehindMeters );
				// Keep the stand-off on the way round: steer to a point on the ring nearer the bot first.
				var fromAnimal = (pos - at).WithZ( 0f );
				var ring = at + fromAnimal.Normal * M( CircleBehindMeters );
				var target = (ring - behind).Length > M( 12f ) ? at + ((ring - at) + (behind - at)).WithZ( 0f ).Normal * M( CircleBehindMeters ) : behind;
				var status = run.Motor.MoveTo( target, 4f );
				if ( InRearCone( run ) && dist < CircleBehindMeters + 8f )
				{
					Go( run, Phase.Sneak );
					return;
				}

				if ( status == BotMoveStatus.Failed || run.Now - _phaseAt > 120 )
				{
					Fail( "could not get behind it" );
					return;
				}

				return;
			}

			case Phase.Sneak:
			{
				run.Motor.Hold( "Duck", 0.25f );
				if ( !InRearCone( run ) && dist < 25f )
				{
					// It turned: hold still and wait for it to look away again, rather than walk into its view.
					run.Motor.Stop();
					if ( _turnedAt < 0 )
						_turnedAt = run.Now;
					if ( run.Now - _turnedAt > 20 )
					{
						_turnedAt = -1;
						Go( run, Phase.Circle );
					}
					return;
				}

				_turnedAt = -1;

				if ( HasBow( run ) && dist <= ShootFromMeters )
				{
					run.Motor.Stop();
					Go( run, Phase.Shoot );
					return;
				}

				if ( dist <= ThrowFromMeters )
				{
					run.Motor.Stop();
					Go( run, BotHands.AllCarried( run.Body ).Contains( "bola_basic" ) && _throws < 3 ? Phase.Throw : Phase.Strike );
					return;
				}

				if ( run.Motor.MoveTo( at, ThrowFromMeters - 1f ) == BotMoveStatus.Failed )
					Fail( "unreachable" );
				return;
			}

			case Phase.Throw:
			{
				run.Motor.Hold( "Duck", 0.25f );
				run.Motor.Stop();
				var combat = run.Body.Pawn.Components.Get<PlayerCombat>();
				if ( _throwHeldAt < 0 )
				{
					// Out of reach since the last throw: sneak back in rather than throw from 23 m (fourth run).
					if ( dist > ThrowFromMeters + 2f )
					{
						Go( run, Phase.Sneak );
						return;
					}

					if ( !BotHands.Equip( run.Body, "bola_basic" ) )
					{
						Go( run, Phase.Strike );
						return;
					}

					// The bola must be in the hand before the button goes down: the spin starts only on the frame the press
					// lands, and an equip in that same tick is not there yet (fourth run: 18 "misses" from 3 bolas, none spun).
					var equipped = run.Body.Pawn.Components.Get<PlayerEquippedItem>();
					if ( _equippedAt < 0 )
						_equippedAt = run.Now;
					if ( equipped is null || !equipped.HasAction( EquippedItemActions.Bola ) || run.Now - _equippedAt < 0.35 )
					{
						run.Motor.Look( BolaAimPoint( run, at, 2f ) );
						if ( run.Now - _equippedAt > 4 )
						{
							run.Journal.Problem( "bola_not_in_hand", $"main hand {run.Body.Equipment?.GetSlotResourceId( EquipmentSlot.MainHand ) ?? "empty"}" );
							Go( run, Phase.Strike );
						}
						return;
					}

					// Range grows from 4 m at 1 s of spin to 12 m at 3 s (PlayerCombat.Bola).
					_throwSeconds = Math.Clamp( 1f + (dist - 4f) / 8f * 2f + 0.15f, 1.1f, 3f );
					_throwHeldAt = run.Now;
					_throwCounterBefore = combat?.BolaThrowCounter ?? 0;
					_bolasBefore = BotHands.CountUsable( run.Body, "bola_basic" );
					_spinSeen = false;
					_throws++;
				}

				// Aim by the throw's own ballistics: the game launches at the speed that carries a LEVEL throw to the charged
				// range from hand height, 4° above the view. Looking at the legs (the third run) dips the view about 8° at
				// 10 m and every throw fell short or long ("the bola missed" twice).
				run.Motor.Look( BolaAimPoint( run, at, _throwSeconds ) );
				if ( combat is not null && combat.IsBolaCharging )
					_spinSeen = true;
				if ( run.Now - _throwHeldAt < _throwSeconds )
				{
					run.Motor.Hold( "Attack1", 0.2f );
					// No spin after half a second of holding: let go and press again (a fresh press next tick).
					if ( !_spinSeen && run.Now - _throwHeldAt > 0.5 && _spinRetries < 3 )
					{
						_spinRetries++;
						run.Motor.Release( "Attack1" );
						_throwHeldAt = -1;
						_throws--;
					}
					return;
				}

				run.Motor.Release( "Attack1" );
				// Wait for the bola to land, but not a moment past a snare: the root lasts 5 s.
				if ( run.Now - _throwHeldAt < _throwSeconds + 1.2 && !snared )
					return;

				var thrown = combat is not null && combat.BolaThrowCounter > _throwCounterBefore;
				var used = _bolasBefore - BotHands.CountUsable( run.Body, "bola_basic" );
				run.Journal.Note( "hunt", snared
					? $"{_what}: snared by the bola"
					: $"{_what}: the bola missed ({dist:0.0} m, {_throwSeconds:0.0} s spin, {_animal.CurrentState}, spun {(_spinSeen ? "yes" : "no")}, thrown {(thrown ? "yes" : "no")}, bolas used {used})" );
				if ( !thrown )
					run.Journal.Problem( "bola_not_thrown", $"spun {(_spinSeen ? "yes" : "no")}, held {_throwSeconds:0.0} s" );
				if ( snared )
					run.Journal.First( $"snared a {_what} with a bola" );
				_throwHeldAt = -1;
				_equippedAt = -1;
				_spinRetries = 0;
				// A miss that did not spook it: throw again while bolas last and it is still in reach.
				var again = !snared && !fleeing && _throws < 3 && dist <= ThrowFromMeters + 2f && BotHands.CountUsable( run.Body, "bola_basic" ) > 0;
				Go( run, again ? Phase.Throw : snared ? (HasBow( run ) ? Phase.Shoot : Phase.Strike) : Phase.Sneak );
				return;
			}

			case Phase.Shoot:
			{
				TickShoot( run, at, dist, snared, fleeing );
				return;
			}

			default:
			{
				run.Motor.Quiet = false;
				run.Motor.Release( "Duck" );
				if ( _fight is null )
				{
					_fight = new FightActivity( _animal.GameObject, _vitals ) { StartedAt = run.Now };
					_fight.Begin( run );
				}

				_fight.Rush = snared;

				_fight.Tick( run, dt );
				if ( _fight.Finished )
				{
					if ( _fight.Outcome == "killed" )
					{
						Done( "killed" );
						return;
					}

					Fail( _fight.Outcome ?? "lost it" );
				}

				return;
			}
		}
	}

	/// <summary>
	/// The bow: draw to full (accuracy phase included), aim by the shot's own preview (<see cref="PlayerCombat.TryGetBowShotPreview"/>
	/// gives the nock and launch velocity; the bot lifts its aim point until that arc comes down on the chest), loose, and
	/// draw again while it is in range. Out of arrows or out of range: club it if it is held, else sneak again.
	/// </summary>
	void TickShoot( BotRun run, Vector3 at, float dist, bool snared, bool fleeing )
	{
		run.Motor.Stop();
		if ( fleeing || snared )
			run.Motor.Release( "Duck" );
		else
			run.Motor.Hold( "Duck", 0.25f );
		var combat = run.Body.Pawn.Components.Get<PlayerCombat>();
		var chest = at + Vector3.Up * M( 0.75f );

		if ( _drawStartedAt < 0 )
		{
			if ( !HasBow( run ) || dist > ShootMaxMeters || _shots >= 12 )
			{
				if ( fleeing && !snared )
				{
					run.Journal.Problem( "prey_bolted", $"{_what} ran out of bow range at {dist:0} m after {_shots} arrow(s)" );
					Fail( "it ran" );
					return;
				}

				Go( run, snared ? Phase.Strike : Phase.Sneak );
				return;
			}

			if ( !BotHands.Equip( run.Body, "basic_bow" ) )
			{
				run.Journal.Problem( "bow_not_in_hand", BotHands.HoldDiagnosis( run.Body, "basic_bow" ) );
				Go( run, Phase.Strike );
				return;
			}

			var equipped = run.Body.Pawn.Components.Get<PlayerEquippedItem>();
			if ( equipped is null || !equipped.HasAction( EquippedItemActions.PrimaryRanged ) )
			{
				run.Motor.Look( chest );
				return;
			}

			if ( _releasedAt >= 0 && run.Now - _releasedAt < 0.4 )
				return;

			_drawStartedAt = run.Now;
			_shotCounterBefore = combat?.BowShotCounter ?? 0;
		}

		// Aim: the look point is the chest lifted by _aimLift; the preview arc says where that shot would be at the deer's
		// distance, and the lift moves by the miss (about 80 % a tick, so it settles inside the draw).
		if ( combat is not null && combat.TryGetBowShotPreview( out var origin, out var velocity ) )
		{
			var g = Math.Abs( run.Scene?.PhysicsWorld?.Gravity.z ?? -800f );
			var flat = (chest - origin).WithZ( 0f );
			var vxy = Math.Max( 1f, velocity.WithZ( 0f ).Length );
			var t = flat.Length / vxy;
			var zAt = origin.z + velocity.z * t - 0.5f * g * t * t;
			_aimLift = Math.Clamp( _aimLift + (chest.z - zAt) * 0.8f, -M( 2f ), M( 8f ) );
		}

		run.Motor.Look( chest + Vector3.Up * _aimLift );
		var full = combat?.EffectiveBowFullDrawSeconds ?? 1f;
		if ( run.Now - _drawStartedAt < full + 0.35f )
		{
			run.Motor.Hold( "Attack1", 0.2f );
			return;
		}

		run.Motor.Release( "Attack1" );
		_drawStartedAt = -1;
		_releasedAt = run.Now;
		_shots++;
		var loosed = combat is not null && combat.BowShotCounter > _shotCounterBefore;
		run.Journal.Note( "hunt", $"{_what}: arrow {_shots} at {dist:0.0} m ({(snared ? "snared" : fleeing ? "running" : _animal.CurrentState.ToString())}, aim lift {TerrainWorldUnits.EngineToMeters( _aimLift ):0.00} m, {(loosed ? "loosed" : "not loosed")}, health {_vitals.CurrentHealth:0}/{_vitals.MaxHealth:0})" );
		if ( !loosed )
			run.Journal.Problem( "arrow_not_loosed", $"held {full + 0.35f:0.0} s, arrows {BotHands.CountUsable( run.Body, "arrow_wood" )}" );
	}

	/// <summary>
	/// Where to look so a bola let go after <paramref name="holdSeconds"/> lands on the legs at <paramref name="feet"/>: the
	/// launch speed exactly as <c>PlayerCombat.ComputeBolaSpeedForRange</c> works it out (units per metre from the body height,
	/// hand at 55 % of it, scene gravity), then the launch angle that passes through the legs, found by halving, less the 4°
	/// launch lift, as a point straight out along that view.
	/// </summary>
	static Vector3 BolaAimPoint( BotRun run, Vector3 feet, float holdSeconds )
	{
		var controller = run.Body.Controller;
		var bodyHeight = controller is not null && controller.IsValid() ? Math.Max( 24f, controller.BodyHeight ) : 72f;
		var unitsPerMeter = bodyHeight / 1.8f;
		var charge01 = Math.Clamp( (holdSeconds - 1f) / 2f, 0f, 1f );
		var rangeUnits = (4f + 8f * charge01) * unitsPerMeter;
		var g = Math.Abs( run.Scene?.PhysicsWorld?.Gravity.z ?? -800f );
		if ( g < 1f )
			g = 800f;
		var handHeight = bodyHeight * 0.55f;
		var speed = Math.Max( 60f, rangeUnits / Math.Max( 0.05f, MathF.Sqrt( 2f * Math.Max( 8f, handHeight ) / g ) ) );

		var origin = run.Body.Position + Vector3.Up * (bodyHeight * 0.75f);
		var legs = feet + Vector3.Up * (unitsPerMeter * 0.3f);
		var flat = (legs - origin).WithZ( 0f );
		var dx = Math.Max( 1f, flat.Length );
		var dz = legs.z - origin.z;

		float HeightAt( float angle )
		{
			var vx = speed * MathF.Cos( angle );
			var vz = speed * MathF.Sin( angle );
			var t = dx / Math.Max( 1f, vx );
			return vz * t - 0.5f * g * t * t;
		}

		var lo = -0.8f;
		var hi = 0.7f;
		for ( var i = 0; i < 30; i++ )
		{
			var mid = (lo + hi) * 0.5f;
			if ( HeightAt( mid ) < dz )
				lo = mid;
			else
				hi = mid;
		}

		const float liftRadians = 4f * MathF.PI / 180f;
		var view = (lo + hi) * 0.5f - liftRadians;
		return origin + flat.Normal * dx + Vector3.Up * (MathF.Tan( view ) * dx);
	}

	/// <summary>The bot stands within 25° of straight behind the animal: a deer sees 300° round, so only the last 60° are blind.</summary>
	bool InRearCone( BotRun run )
	{
		var forward = _animal.WorldRotation.Forward.WithZ( 0f ).Normal;
		var toBot = (run.Body.Position - _animal.WorldPosition).WithZ( 0f ).Normal;
		return Vector3.Dot( forward, toBot ) < -0.906f;
	}

	public override void End( BotRun run )
	{
		run.Motor.Quiet = false;
		run.Motor.Release( "Duck" );
		run.Motor.Release( "Attack1" );
		_fight?.End( run );
		base.End( run );
	}
}
