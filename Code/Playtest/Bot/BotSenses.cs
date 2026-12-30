#nullable disable
using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// What the bot can see, the way a player would: things inside a sight radius with a clear line from the bot's eye. Each sighting
/// goes to the census (the report's counts) and to memory (where to go back to). Scans are staggered and capped so the look
/// costs a handful of traces a frame: creatures twice a second, places every two seconds, resources every three.
/// </summary>
sealed class BotSenses
{
	public const float CreatureSightMeters = 90f;
	public const float PlaceSightMeters = 170f;
	public const float ResourceSightMeters = 45f;
	public const float PipeSightMeters = 80f;

	const double CreatureScanSeconds = 0.5;
	const double PlaceScanSeconds = 2.0;
	const double ResourceScanSeconds = 3.0;
	const double PipeScanSeconds = 6.0;

	/// <summary>Line-of-sight traces per resource scan (nearest first); the rest wait for the next scan.</summary>
	const int MaxResourceTraces = 48;

	readonly BotRun _run;
	readonly HashSet<GameObject> _animalRoots = new();
	readonly List<(float DistSq, Component Thing)> _scratch = new();

	double _nextCreatureAt;
	double _nextPlaceAt;
	double _nextResourceAt;
	double _nextPipeAt;

	public BotSenses( BotRun run ) => _run = run;

	/// <summary>Live hostile creatures seen in the last creature scan (nearest first), for the planner's danger check.</summary>
	public List<EntityVitals> VisibleFerals { get; } = new();

	/// <summary>Live animals seen in the last creature scan.</summary>
	public List<AnimalBrain> VisibleAnimals { get; } = new();

	/// <summary>Item drops lying in sight within 15 m (the planner walks over them).</summary>
	public List<WorldDroppedResource> VisibleDrops { get; } = new();

	public void Tick( double now )
	{
		if ( _run.Body.InPod )
			return;

		_run.Memory.MarkVisited( _run.Body.Position );

		if ( now >= _nextCreatureAt )
		{
			_nextCreatureAt = now + CreatureScanSeconds;
			ScanCreatures();
		}

		if ( now >= _nextPlaceAt )
		{
			_nextPlaceAt = now + PlaceScanSeconds;
			ScanPlaces();
		}

		if ( now >= _nextResourceAt )
		{
			_nextResourceAt = now + ResourceScanSeconds;
			ScanResources();
		}

		if ( now >= _nextPipeAt )
		{
			_nextPipeAt = now + PipeScanSeconds;
			ScanPipes();
		}
	}

	bool InSight( Vector3 point, GameObject root, float rangeMeters, out float distMeters )
	{
		var eye = _run.Body.Eye;
		var d = (point - eye).Length;
		distMeters = TerrainWorldUnits.EngineToMeters( d );
		if ( distMeters > rangeMeters )
			return false;

		return _run.World.CanSee( _run.Body.Pawn, eye, point, root );
	}

	static Vector3 Chest( GameObject go ) => go.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.6f );

	// ---- Creatures ------------------------------------------------------------------------------------------------------

	void ScanCreatures()
	{
		var scene = _run.Scene;
		VisibleFerals.Clear();
		VisibleAnimals.Clear();
		_animalRoots.Clear();

		foreach ( var animal in scene.GetAllComponents<AnimalBrain>() )
		{
			if ( animal is null || !animal.IsValid() )
				continue;

			_animalRoots.Add( animal.GameObject );
			if ( animal.Vitals is { } v && v.IsValid() )
			{
				_animalRoots.Add( v.GameObject );
				if ( v.IsDead )
					continue;
			}

			if ( !InSight( Chest( animal.GameObject ), animal.GameObject, CreatureSightMeters, out var dist ) )
				continue;

			var label = AnimalBrain.AnimalSpeciesLabel( animal.Species );
			_run.Census.SeeCreature( "Animal", label, animal.GameObject.Id, animal.WorldPosition, dist );
			_run.Memory.Note( "animal:" + animal.Species.ToString().ToLowerInvariant(), animal.WorldPosition, animal.GameObject, 60f );
			VisibleAnimals.Add( animal );
		}

		foreach ( var vitals in scene.GetAllComponents<EntityVitals>() )
		{
			if ( vitals is null || !vitals.IsValid() || vitals.IsDead || _animalRoots.Contains( vitals.GameObject ) )
				continue;

			if ( !InSight( Chest( vitals.GameObject ), vitals.GameObject, CreatureSightMeters, out var dist ) )
				continue;

			var label = FeralLabel( vitals );
			var kind = EntityArchetype.Get( vitals.EnemyType ).Kind;
			_run.Census.SeeCreature( kind == EntityKind.Feral ? "Feral" : kind.ToString(), label, vitals.GameObject.Id, vitals.WorldPosition, dist );
			_run.Memory.Note( "feral:" + vitals.EnemyType.ToString().ToLowerInvariant(), vitals.WorldPosition, vitals.GameObject, 60f );
			VisibleFerals.Add( vitals );
		}

		VisibleFerals.Sort( ( a, b ) =>
			(a.WorldPosition - _run.Body.Position).LengthSquared.CompareTo( (b.WorldPosition - _run.Body.Position).LengthSquared ) );

		foreach ( var boss in BossEntity.Active )
		{
			if ( boss is null || !boss.IsValid() || boss.IsDefeated )
				continue;

			if ( !InSight( Chest( boss.GameObject ), boss.GameObject, CreatureSightMeters, out var dist ) )
				continue;

			var name = string.IsNullOrWhiteSpace( boss.DisplayName ) ? boss.BossId : boss.DisplayName;
			_run.Census.SeeCreature( "Boss", name, boss.GameObject.Id, boss.WorldPosition, dist );
			_run.Memory.Note( "boss:" + boss.BossId, boss.WorldPosition, boss.GameObject, 80f );
		}

		VisibleDrops.Clear();
		var reach = TerrainWorldUnits.MetersToEngine( 15f );
		foreach ( var drop in scene.GetAllComponents<WorldDroppedResource>() )
		{
			if ( drop is null || !drop.IsValid() || !drop.IsAvailable )
				continue;

			if ( (drop.WorldPosition - _run.Body.Position).Length > reach )
				continue;

			if ( _run.World.CanSee( _run.Body.Pawn, _run.Body.Eye, drop.WorldPosition + Vector3.Up * 4f, drop.GameObject ) )
				VisibleDrops.Add( drop );
		}
	}

	/// <summary>"Scav T1", "Rager T2", "Chieftain T1": the variant body when it has one, the enemy type otherwise.</summary>
	public static string FeralLabel( EntityVitals vitals )
	{
		var combat = vitals.Components.Get<EntityCombat>( FindMode.EverythingInSelfAndDescendants );
		var body = combat?.FeralBody;
		var name = string.IsNullOrWhiteSpace( body ) ? vitals.EnemyType.ToString() : body;
		return $"{name} T{Math.Max( 1, vitals.Tier )}";
	}

	// ---- Places -----------------------------------------------------------------------------------------------------------

	void ScanPlaces()
	{
		var scene = _run.Scene;
		foreach ( var camp in scene.GetAllComponents<EnemyCamp>() )
		{
			if ( camp is null || !camp.IsValid() )
				continue;

			// A camp is its huts and fences: look at the nearest piece, not the empty middle.
			var look = NearestPiece( camp ) ?? camp.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.5f );
			if ( !InSight( look, null, PlaceSightMeters, out var dist ) )
				continue;

			var name = EnemyCampCatalog.TryGet( camp.CampId, out var data ) && !string.IsNullOrWhiteSpace( data.DisplayName ) ? data.DisplayName : camp.CampId;
			_run.Census.SeePlace( "Camp", name, camp.WorldPosition, dist, 30f );
			_run.Memory.Note( "camp", camp.WorldPosition, camp.GameObject, 50f );
		}

		foreach ( var piece in scene.GetAllComponents<BuildPiece>() )
		{
			if ( piece is null || !piece.IsValid() )
				continue;

			var underground = piece.GameObject.Name.StartsWith( "underground_chest_", StringComparison.Ordinal );
			if ( !piece.WorldPoiPiece && !underground && !piece.WorldCampPiece )
				continue;

			var center = piece.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.8f );
			var container = piece.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );
			var range = underground ? 25f : PlaceSightMeters;
			if ( !piece.WorldPoiPiece && !underground && container is null )
				continue;

			if ( !InSight( center, piece.GameObject, range, out var dist ) )
				continue;

			if ( underground )
				_run.Census.SeePlace( "POI", "Underground loot room", piece.WorldPosition, dist, 10f );
			else if ( piece.WorldPoiPiece )
			{
				_run.Census.SeePlace( "POI", "Abandoned structure", piece.WorldPosition, dist, 30f );
				_run.Memory.Note( "poi", piece.WorldPosition, piece.GameObject, 40f );
			}

			if ( container is not null && container.IsValid() && !container.IsEmpty )
				_run.Memory.Note( "loot", piece.WorldPosition, piece.GameObject, 1.5f );
		}

		// Corpse bags (the bot's own after a death, anyone's) and other take-only containers lying in sight.
		foreach ( var container in scene.GetAllComponents<ContainerInventory>() )
		{
			if ( container is null || !container.IsValid() || !container.TakeOnly || container.IsEmpty )
				continue;

			if ( InSight( container.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.3f ), container.GameObject, 40f, out _ ) )
				_run.Memory.Note( "loot", container.WorldPosition, container.GameObject, 1.5f );
		}

		foreach ( var smoke in scene.GetAllComponents<SmokeColumn>() )
		{
			if ( smoke is null || !smoke.IsValid() )
				continue;

			// The crashed pod's smoke reads from far off; the pod itself when the bot is close.
			if ( !InSight( smoke.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 2f ), smoke.GameObject, PlaceSightMeters * 1.5f, out var dist ) )
				continue;

			_run.Census.SeePlace( "POI", "Crashed stasis pod", smoke.WorldPosition, dist, 30f );
			_run.Memory.Note( "poi:crashed_pod", smoke.WorldPosition, smoke.GameObject, 40f );
		}

		foreach ( var hive in scene.GetAllComponents<WildBeehive>() )
		{
			if ( hive is null || !hive.IsValid() )
				continue;

			if ( !InSight( hive.WorldPosition, hive.GameObject, ResourceSightMeters, out var dist ) )
				continue;

			_run.Census.SeePlace( "Nature", "Wild beehive", hive.WorldPosition, dist );
			_run.Memory.Note( "beehive", hive.WorldPosition, hive.GameObject, 20f );
		}

		foreach ( var nest in scene.GetAllComponents<BirdNest>() )
		{
			if ( nest is null || !nest.IsValid() )
				continue;

			if ( !InSight( nest.WorldPosition, nest.GameObject, ResourceSightMeters, out var dist ) )
				continue;

			_run.Census.SeePlace( "Nature", "Bird nest (tree)", nest.WorldPosition, dist );
			_run.Memory.Note( "nest", nest.WorldPosition, nest.GameObject, 20f );
		}
	}

	static Vector3? NearestPiece( EnemyCamp camp )
	{
		if ( camp.Pieces is null )
			return null;

		foreach ( var piece in camp.Pieces )
		{
			if ( piece is not null && piece.IsValid() )
				return piece.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );
		}

		return null;
	}

	// ---- Resources --------------------------------------------------------------------------------------------------------

	void ScanResources()
	{
		var pos = _run.Body.Position;
		var range = TerrainWorldUnits.MetersToEngine( ResourceSightMeters );
		var rangeSq = range * range;
		_scratch.Clear();

		foreach ( var node in ResourceHarvestRegistry.Nodes )
		{
			if ( node is null || !node.IsValid() || node.IsDepleted || !node.Harvestable )
				continue;

			var sq = (node.WorldPosition - pos).LengthSquared;
			if ( sq <= rangeSq )
				_scratch.Add( (sq, node) );
		}

		foreach ( var tree in _run.Scene.GetAllComponents<ChopableTree>() )
		{
			if ( tree is null || !tree.IsValid() || !tree.IsStanding )
				continue;

			var sq = (tree.WorldPosition - pos).LengthSquared;
			if ( sq <= rangeSq )
				_scratch.Add( (sq, tree) );
		}

		foreach ( var rock in _run.Scene.GetAllComponents<MineableRock>() )
		{
			if ( rock is null || !rock.IsValid() || rock.IsFullyBroken )
				continue;

			var sq = (rock.WorldPosition - pos).LengthSquared;
			if ( sq <= rangeSq )
				_scratch.Add( (sq, rock) );
		}

		_scratch.Sort( ( a, b ) => a.DistSq.CompareTo( b.DistSq ) );
		var traces = 0;
		foreach ( var (_, thing) in _scratch )
		{
			if ( traces++ >= MaxResourceTraces )
				break;

			var at = thing.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.4f );
			if ( !InSight( at, thing.GameObject, ResourceSightMeters, out var dist ) )
				continue;

			switch ( thing )
			{
				case ResourceItemDefinition node:
					NoteNode( node, dist );
					break;
				case ChopableTree tree:
					_run.Census.SeePlace( "Resource", "Tree", tree.WorldPosition, dist, 2f );
					_run.Memory.Note( "tree", tree.WorldPosition, tree.GameObject, 20f );
					break;
				case MineableRock rock:
					var stone = string.IsNullOrWhiteSpace( rock.StoneResourceId ) ? "resource_stone" : rock.StoneResourceId;
					_run.Census.SeePlace( "Resource", $"Mineable rock ({ResourceName( stone )})", rock.WorldPosition, dist, 2f );
					_run.Memory.Note( "rock:" + stone, rock.WorldPosition, rock.GameObject, 20f );
					break;
			}
		}
	}

	void NoteNode( ResourceItemDefinition node, float dist )
	{
		var id = node.ResourceId ?? "";
		if ( string.Equals( id, "world_bird_nest", StringComparison.OrdinalIgnoreCase ) )
		{
			_run.Census.SeePlace( "Nature", "Bird nest", node.WorldPosition, dist );
			_run.Memory.Note( "nest", node.WorldPosition, node.GameObject, 20f );
		}
		else if ( string.Equals( id, "world_beehive", StringComparison.OrdinalIgnoreCase ) )
		{
			_run.Census.SeePlace( "Nature", "Wild beehive", node.WorldPosition, dist );
			_run.Memory.Note( "beehive", node.WorldPosition, node.GameObject, 20f );
		}
		else
		{
			var name = string.IsNullOrWhiteSpace( node.DisplayName ) ? id : node.DisplayName;
			_run.Census.SeePlace( "Resource", name, node.WorldPosition, dist, 2f );
		}

		// Memory files the node under each thing it yields, so "where do I get fiber" finds bushes and sticks alike.
		if ( node.ToolTypeRequired != HarvestToolType.Hand || node.HarvestYields is null )
			return;

		foreach ( var yield in node.HarvestYields )
		{
			if ( yield is null || string.IsNullOrWhiteSpace( yield.ResourceId ) )
				continue;

			_run.Memory.Note( "node:" + yield.ResourceId, node.WorldPosition, node.GameObject, 20f );
		}
	}

	// ---- Pipes -----------------------------------------------------------------------------------------------------------

	void ScanPipes()
	{
		var pos = _run.Body.Position;
		var radius = TerrainWorldUnits.MetersToEngine( PipeSightMeters );
		var checkedOne = false;
		foreach ( var go in _run.Scene.FindInPhysics( new Sphere( pos, radius ) ) )
		{
			if ( go is null || !go.IsValid() || !go.Name.StartsWith( "pipe_", StringComparison.Ordinal ) )
				continue;

			// One line of sight a scan: the pipe run is one place, any piece of it in view counts.
			if ( checkedOne )
				break;

			checkedOne = true;
			if ( !InSight( go.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.5f ), go, PipeSightMeters, out var dist ) )
				continue;

			_run.Census.SeePlace( "POI", "Pipe system", go.WorldPosition, dist, 120f );
			_run.Memory.Note( "poi:pipes", go.WorldPosition, go, 120f );
		}
	}

	public static string ResourceName( string resourceId )
	{
		if ( string.IsNullOrWhiteSpace( resourceId ) )
			return "";

		var def = ResourceCatalog.Resolve( resourceId );
		return string.IsNullOrWhiteSpace( def.DisplayName ) ? resourceId : def.DisplayName;
	}
}
