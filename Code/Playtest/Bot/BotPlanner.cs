#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Decides what the bot does, twice a second, in this order: the pod / death screen / downed; danger (fight or run); eat when
/// hurt; sleep at night when it has a bed; pick up what lies in sight; home chores (drying rack, fire); the quests, in catalog
/// order, each objective turned into a job (<see cref="BotProgress"/>); and when nothing can be done yet, explore. The running
/// activity keeps going while the decision has the same key.
/// </summary>
sealed class BotPlanner
{
	const double DecideSeconds = 0.5;

	readonly BotRun _run;
	readonly Dictionary<string, double> _blockedUntil = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _blockedWhy = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<Guid> _ignoredDrops = new();

	BotActivity _current;
	double _nextDecideAt;
	double _nextEatAt;
	float _lastHealth = -1;
	double _hurtAt = -100;
	int _lastDeathCount = -1;
	Vector3 _lastAlivePos;

	public BotProgress Progress { get; }

	public BotPlanner( BotRun run )
	{
		_run = run;
		Progress = new BotProgress( run, this );
	}

	public string CurrentLabel => _current?.Label ?? "thinking";

	/// <summary>Why each blocked job is waiting (report).</summary>
	public IReadOnlyDictionary<string, string> BlockedReasons => _blockedWhy;

	public bool IsBlocked( string key ) => _blockedUntil.TryGetValue( key, out var until ) && _run.Now < until;

	public void Block( string key, double seconds, string why )
	{
		var first = !IsBlocked( key );
		_blockedUntil[key] = _run.Now + seconds;
		if ( first && (!_blockedWhy.TryGetValue( key, out var old ) || old != why) )
			_run.Journal.Note( "blocked", $"{key}: {why}" );
		_blockedWhy[key] = why;

		// The full run (not a job list) saves the world the fourth time a quest or a home piece is held up for a reason that is
		// not just waiting, so a resumed run (bot_resume) starts right where it got stuck.
		if ( first && _run.Jobs is null && (key.StartsWith( "quest:", StringComparison.Ordinal ) || key.StartsWith( "build:", StringComparison.Ordinal ))
		     && why is not null && !why.StartsWith( "waiting", StringComparison.OrdinalIgnoreCase ) )
		{
			var count = _blockCounts[key] = _blockCounts.GetValueOrDefault( key ) + 1;
			if ( count == StuckBlockCount )
				_run.Stuck.Save( key, why );
		}
	}

	const int StuckBlockCount = 4;
	readonly Dictionary<string, int> _blockCounts = new( StringComparer.Ordinal );

	public void Tick( double now, float dt )
	{
		TrackVitals( now );

		if ( _current is null || _current.Finished || now >= _nextDecideAt )
		{
			_nextDecideAt = now + DecideSeconds;
			Switch( Decide( now ) );
		}

		if ( _current is null )
			return;

		_current.Tick( _run, dt );
		_run.Journal.SetActivity( _current.Group );

		if ( !_current.Finished && now - _current.StartedAt > _current.TimeoutSeconds )
		{
			_run.Journal.Problem( "timeout", _current.Label );
			Block( _current.Key, 120, "took too long last time" );
			_run.Telemetry.ActivityEnded( _current, "timeout" );
			EndCurrent();
		}
		else if ( _current.Finished )
		{
			if ( _current.Failed )
				Block( _current.Key, 45, _current.Outcome ?? "failed" );
			_run.Telemetry.ActivityEnded( _current, _current.Failed ? "failed" : "done" );
			EndCurrent();
		}
	}

	void EndCurrent()
	{
		if ( _current is FleeActivity )
			_fleeEndedAt = _run.Now;
		_current?.End( _run );
		_current = null;
	}

	double _fleeEndedAt = -100;

	void Switch( BotActivity next )
	{
		if ( next is null )
			return;

		if ( _current is not null && !_current.Finished && string.Equals( _current.Key, next.Key, StringComparison.Ordinal ) )
			return;

		if ( _current is FleeActivity )
			_fleeEndedAt = _run.Now;
		if ( _current is not null )
			_run.Telemetry.ActivityEnded( _current, _current.Finished ? (_current.Failed ? "failed" : "done") : "cut off" );
		_current?.End( _run );
		_current = next;
		_current.StartedAt = _run.Now;
		_current.Begin( _run );
	}

	void TrackVitals( double now )
	{
		var vitals = _run.Body.Vitals;
		if ( vitals is null )
			return;

		if ( _lastHealth >= 0 && vitals.CurrentHealth < _lastHealth - 0.5f )
			_hurtAt = now;
		_lastHealth = vitals.CurrentHealth;

		if ( _lastDeathCount < 0 )
			_lastDeathCount = vitals.DeathCount;
		else if ( vitals.DeathCount > _lastDeathCount )
		{
			_lastDeathCount = vitals.DeathCount;
			_run.Journal.Deaths++;
			// Died again before the last bag was reached: whatever killed it is still there. Leave both bags for 10 min
			// (eighth run: 92 walks back for the bag, 3 reached, each one into the same scav).
			if ( _run.Memory.DeathSpot.HasValue )
			{
				Block( "death_bag", 600, "died on the way back for the dropped bag" );
				_run.Memory.DeathSpot = null;
			}
			else
				_run.Memory.DeathSpot = _lastAlivePos;
			var cause = _run.Telemetry.LastDeathCause;
			_run.Journal.Note( "death", $"died in {_run.CurrentBiome} while {CurrentLabel}{(cause is null ? "" : $", killed by {cause}")}" );
		}

		if ( !_run.Body.Downed && !_run.Body.DeathScreenUp )
			_lastAlivePos = _run.Body.Position;
	}

	BotActivity Decide( double now )
	{
		var body = _run.Body;
		_run.Jobs?.CheckTime();

		if ( body.InPod )
			return new WaitActivity( "pod", "waiting for the pod to open" );

		if ( body.DeathScreenUp )
			return new RespawnActivity();

		if ( body.Downed )
			return new DownedActivity();

		if ( body.MenuOpen )
			return new WaitActivity( "menu", "a menu is open" );

		// The first time the hook goes on, the game asks which grapple controls to use: answer it the way the prompt's button does.
		if ( GrappleControlSchemeStore.NeedsChoice )
			GrappleControlSchemeStore.Set( GrappleControlScheme.Pro );

		if ( body.InBed && _current is SleepActivity )
			return _current;

		var danger = Danger( now );
		if ( danger is not null )
			return danger;

		// Short chores finish once started: the fourth run began eating 13 times and fuelling the fire 18 times and finished
		// none, because the next decision half a second later picked something else before the click landed.
		if ( _current is EatActivity or FuelFireActivity && !_current.Finished )
			return _current;

		if ( body.Health01 < 0.5f && now >= _nextEatAt )
		{
			var food = BotHands.BestFood( body );
			if ( food is not null )
			{
				_nextEatAt = now + 20;
				return new EatActivity( food );
			}
		}

		// Hurt with nothing to eat: pick berries before going back to the job (the second run went straight back into fights
		// at a third of its health, 35 deaths in an hour).
		if ( body.Health01 < 0.45f && BotHands.BestFood( body ) is null && !IsBlocked( "gather:food_blueberry" )
		     && Progress.Obtain( "food_blueberry", 6, 0, out var berries, out _ ) && berries is not null )
			return berries;

		var sleep = Progress.Sleep();
		if ( sleep is not null )
			return sleep;

		var pickup = Pickup();
		if ( pickup is not null )
			return pickup;

		// A job already under way (a build, a craft, a hunt) is not cut off by the next decision unless something above wins.
		if ( _current is not null && !_current.Finished && _current is not ExploreActivity && _current is not WaitActivity )
		{
			var next = Progress.NextWork();
			return next is not null && next.Key == _current.Key ? _current : next ?? _current;
		}

		return Progress.NextWork() ?? new ExploreActivity( null, "exploring" );
	}

	/// <summary>A feral close by, or something just hurt the bot: fight it while healthy, run while not.</summary>
	BotActivity Danger( double now )
	{
		var body = _run.Body;
		var pos = body.Position;
		EntityVitals threat = null;
		var threatMeters = float.MaxValue;
		foreach ( var feral in _run.Senses.VisibleFerals )
		{
			if ( feral is null || !feral.IsValid() || feral.IsDead )
				continue;

			var d = TerrainWorldUnits.EngineToMeters( (feral.WorldPosition - pos).WithZ( 0f ).Length );
			// Only a feral that is after the bot, or right on it: the seventh run walked into every scav within 16 m and spent
			// 44 of 97 minutes fighting (5 deaths, no hunting), so the rack never got its hides.
			var brain = feral.Components.Get<EntityBrain>( FindMode.EverythingInSelfAndAncestors );
			var chasingMe = brain is not null && brain.ChaseTarget is { } target && target.IsValid()
			                && (target == body.Pawn || target.Root == body.Pawn);
			if ( (chasingMe && d < 16f || d < 5f) && d < threatMeters )
			{
				threat = feral;
				threatMeters = d;
			}
		}

		// An animal that is biting the bot (bear, wolf, badger) counts as a threat too.
		if ( threat is null && now - _hurtAt < 3.0 )
		{
			foreach ( var animal in _run.Senses.VisibleAnimals )
			{
				if ( animal is null || !animal.IsValid() || animal.Vitals is null || !animal.Vitals.IsValid() )
					continue;

				var d = TerrainWorldUnits.EngineToMeters( (animal.WorldPosition - pos).WithZ( 0f ).Length );
				if ( d < 6f && d < threatMeters )
				{
					threat = animal.Vitals;
					threatMeters = d;
				}
			}
		}

		if ( threat is null )
			return _current is FleeActivity { Finished: false } ? _current : null;

		// Bare hands do nothing to a scav (eighth run: 2,612 swings, 0 hits, 89 deaths) and little to a badger: without a
		// weapon the bot runs, whatever its health, and fights only when cornered.
		var unarmed = BotHands.BestWeapon( body ) is null;
		if ( body.Health01 < 0.45f || unarmed )
		{
			if ( _current is FleeActivity { Finished: false } )
				return _current;

			// Cornered: the last run had nowhere to go (it fled to the home it stood in), so it started a new flee every tick,
			// 60 in six seconds, until it went down. A flee that ended under 6 s ago with the threat still this close fights back.
			if ( now - _fleeEndedAt > 6.0 )
				return new FleeActivity( threat.WorldPosition );
		}

		if ( _current is FightActivity fight && !fight.Finished )
			return fight;

		if ( _current is HuntActivity hunt && !hunt.Finished )
			return hunt;

		var root = threat.GameObject;
		var key = "fight:" + root.Id;
		return IsBlocked( key ) ? null : new FightActivity( root, threat );
	}

	BotActivity Pickup()
	{
		WorldDroppedResource best = null;
		var bestSq = float.MaxValue;
		var pos = _run.Body.Position;
		foreach ( var drop in _run.Senses.VisibleDrops )
		{
			if ( drop is null || !drop.IsValid() || !drop.IsAvailable || _ignoredDrops.Contains( drop.GameObject.Id ) )
				continue;

			var sq = (drop.WorldPosition - pos).LengthSquared;
			if ( sq < bestSq )
			{
				best = drop;
				bestSq = sq;
			}
		}

		if ( best is null )
			return _current is PickupActivity { Finished: false } ? _current : null;

		return new PickupActivity( best, d => _ignoredDrops.Add( d.GameObject.Id ) );
	}
}

/// <summary>
/// The progression: home, tools, the quests. Every quest objective becomes a job — craft it, build it, gather it, hunt it,
/// sleep, mark the map, grapple, ride, go to a biome — and every job asks for what it needs first (materials, a sheltered
/// workbench, a lit fire), down to walking to the nearest remembered bush.
/// </summary>
sealed partial class BotProgress
{
	const int MaxDepth = 7;

	readonly BotRun _run;
	readonly BotPlanner _planner;

	/// <summary>Home pieces by layout slot (see <see cref="Layout"/>).</summary>
	readonly Dictionary<string, GameObject> _homePieces = new( StringComparer.Ordinal );

	float _homeGroundZ;
	float _homeYaw;

	public BotProgress( BotRun run, BotPlanner planner )
	{
		_run = run;
		_planner = planner;
	}

	BotBody Body => _run.Body;
	BotMemory Memory => _run.Memory;

	static float M( float meters ) => TerrainWorldUnits.MetersToEngine( meters );

	// ---- The quest driver -----------------------------------------------------------------------------------------------

	/// <summary>After a death: walk back for the dropped bag (it shows up in memory as loot once it is in sight).</summary>
	BotActivity DeathBagStep()
	{
		if ( Memory.DeathSpot is not { } deathSpot )
			return null;

		if ( _planner.IsBlocked( "death_bag" ) )
		{
			Memory.DeathSpot = null;
			return null;
		}

		if ( TerrainWorldUnits.EngineToMeters( (deathSpot - Body.Position).WithZ( 0f ).Length ) < 6f )
		{
			Memory.DeathSpot = null;
			// Empty the bag there and then: the job run never reached the Baseline loot step.
			var bag = Memory.Nearest( "loot", deathSpot, 20f );
			return bag is null ? null : new LootActivity( bag );
		}

		return new GoToActivity( deathSpot, 5f, "going back for the dropped bag" );
	}

	public BotActivity Next()
	{
		var chore = HomeChores();
		if ( chore is not null )
			return chore;

		var bag = DeathBagStep();
		if ( bag is not null )
			return bag;

		foreach ( var quest in QuestCatalog.All )
		{
			if ( quest is null || QuestTracker.GetState( quest.Id ) != QuestState.Active )
				continue;

			var key = "quest:" + quest.Id;
			if ( _planner.IsBlocked( key ) )
				continue;

			var act = ForQuest( quest, out var why );
			if ( act is not null && !_planner.IsBlocked( act.Key ) )
				return act;

			_planner.Block( key, act is null ? 90 : 30, act is null ? why ?? "nothing it can do yet" : $"next step ({act.Key}) failed recently" );
		}

		return Baseline();
	}

	BotActivity ForQuest( QuestDefinition quest, out string why )
	{
		why = null;
		for ( var i = 0; i < quest.Objectives.Count; i++ )
		{
			if ( QuestTracker.IsObjectiveComplete( quest.Id, i ) )
				continue;

			var obj = quest.Objectives[i];
			var act = ForObjective( quest, i, obj, out why );
			if ( act is not null )
				return act;
		}

		return null;
	}

	static string[] Ids( string match ) =>
		string.IsNullOrWhiteSpace( match )
			? Array.Empty<string>()
			: match.Split( '|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );

	BotActivity ForObjective( QuestDefinition quest, int index, QuestObjective obj, out string why )
	{
		why = null;
		var ids = Ids( obj.Match );
		var remaining = Math.Max( 1, obj.RequiredCount - QuestTracker.GetProgress( quest.Id, index ) );
		switch ( obj.Event )
		{
			case QuestEventIds.ItemCrafted:
				return CraftCheapest( ids, out why );

			case QuestEventIds.PieceBuilt:
				foreach ( var piece in ids )
				{
					var act = piece == "vehicle_skiff" ? Skiff( out why ) : BuildExtra( piece, out why );
					if ( act is not null )
						return act;
				}

				return null;

			case QuestEventIds.ResourceCollected:
			case QuestEventIds.FoodCollected:
			{
				var id = ids.FirstOrDefault() ?? "resource_woodBasic";
				return Obtain( id, Body.Count( id ) + remaining, 0, out var act, out why ) ? act : null;
			}

			case QuestEventIds.LogChopped:
				return Obtain( "resource_woodBasic", Body.Count( "resource_woodBasic" ) + 10, 0, out var chop, out why ) ? chop : null;

			case QuestEventIds.EntityKilled:
				return Hunt( ids, out why );

			case QuestEventIds.GrappleAttached:
				return Grapple( out why );

			case QuestEventIds.MapMarkerPlaced:
				return new MapPinActivity();

			case QuestEventIds.SleptInBed:
			{
				var bed = EnsureBed( out why );
				if ( bed is not null )
					return bed;
				why = "waiting for night to sleep";
				return null;
			}

			case QuestEventIds.ArmorSetEquipped:
				return ArmorSet( out why );

			case QuestEventIds.BiomeEntered:
			{
				var biome = Enum.TryParse<TerrainPreviewBiomeId>( ids.FirstOrDefault() ?? "", true, out var b ) ? b : (TerrainPreviewBiomeId?)null;
				if ( biome == TerrainPreviewBiomeId.None || biome is null )
				{
					why = $"unknown biome '{obj.Match}'";
					return null;
				}

				// Mark 2026-12-30: "For now make them stay only in the clover hills biome".
				if ( _run.StayIn is { } stay && biome != stay )
				{
					why = $"staying in {stay} for now (bot_biome any lets it travel)";
					return null;
				}

				return new ExploreActivity( biome, $"looking for the {biome} biome" );
			}

			case QuestEventIds.AugmentInstalled:
				why = "the augment station costs resource_leather, which only drops in dungeons";
				return null;

			case QuestEventIds.WingsuitDeployed:
				return Wingsuit( out why );

			default:
				why = $"the bot has no plan for '{obj.Event}' objectives yet";
				return null;
		}
	}

	/// <summary>Of several items that satisfy an objective, craft the one missing the fewest materials.</summary>
	BotActivity CraftCheapest( string[] ids, out string why )
	{
		why = null;
		var ordered = ids
			.Select( id => (Id: id, Recipe: CraftingRecipeCatalog.Get( id )) )
			.Where( r => r.Recipe is not null && !r.Recipe.Disabled )
			.OrderBy( r => r.Recipe.Ingredients.Sum( i => Math.Max( 0, i.Amount - Body.Count( i.ResourceId ) ) ) )
			.ToList();

		foreach ( var (id, recipe) in ordered )
		{
			if ( _planner.IsBlocked( "craft:" + id ) )
				continue;

			if ( PrepareCraft( recipe, 0, out var act, out why ) )
				return act ?? CraftNow( recipe );
		}

		why ??= ordered.Count == 0 ? "no craftable recipe for it" : why;
		return null;
	}

	// ---- Getting things ---------------------------------------------------------------------------------------------------

	/// <summary>
	/// Get <paramref name="count"/> of <paramref name="id"/>. True with <paramref name="act"/> null: already have it. True with an
	/// activity: do that next. False: blocked (<paramref name="why"/>).
	/// </summary>
	public bool Obtain( string id, int count, int depth, out BotActivity act, out string why )
	{
		act = null;
		why = null;
		if ( BotHands.CountUsable( Body, id ) >= count )
			return true;

		if ( depth > MaxDepth )
		{
			why = $"too many steps to get {id}";
			return false;
		}

		if ( string.Equals( id, "crafted_leather", StringComparison.OrdinalIgnoreCase ) )
			return Leather( count, out act, out why );

		var recipe = CraftingRecipeCatalog.Get( id );
		if ( recipe is not null && !recipe.Disabled )
		{
			if ( !PrepareCraft( recipe, depth + 1, out act, out why ) )
				return false;

			act ??= CraftNow( recipe );
			return true;
		}

		if ( _planner.IsBlocked( "gather:" + id ) )
		{
			why = $"gathering {id} failed recently";
			return false;
		}

		// Hides come from deer: bolas first (Obtain on the bola itself never comes back here).
		if ( string.Equals( id, "resource_hide", StringComparison.OrdinalIgnoreCase ) && depth < MaxDepth && BolasFirst() is { } bolas )
		{
			act = bolas;
			return true;
		}

		act = new GatherActivity( id, count );
		return true;
	}

	/// <summary>Everything a recipe needs before the craft button: its materials, the recipe known, the station.</summary>
	bool PrepareCraft( CraftingRecipe recipe, int depth, out BotActivity act, out string why )
	{
		act = null;
		why = null;
		foreach ( var ingredient in recipe.Ingredients )
		{
			if ( ingredient is null || string.IsNullOrWhiteSpace( ingredient.ResourceId ) )
				continue;

			if ( !Obtain( ingredient.ResourceId, ingredient.Amount, depth, out act, out why ) )
				return false;

			if ( act is not null )
				return true;
		}

		if ( !Knows( recipe.Id ) )
		{
			why = $"recipe {recipe.Id} not discovered yet";
			act = Discover( recipe.Id, depth, ref why );
			return act is not null;
		}

		if ( string.Equals( recipe.RequiredStation, "campfire", StringComparison.OrdinalIgnoreCase ) )
			return EnsureLitFire( out act, out why );

		if ( !recipe.Stations.Any( s => string.Equals( s, "inventory", StringComparison.OrdinalIgnoreCase ) ) )
			return EnsureUsableBench( out act, out why );

		return true;
	}

	static bool Knows( string recipeId ) => DevToolsSettings.ShowAllRecipes || GameHacks.AllCrafting || RecipeKnowledge.IsKnown( recipeId );

	CraftActivity CraftNow( CraftingRecipe recipe )
	{
		if ( string.Equals( recipe.RequiredStation, "campfire", StringComparison.OrdinalIgnoreCase ) && Memory.HomeFire.IsValid() )
			return new CraftActivity( recipe.Id, Memory.HomeFire.GameObject, Approach( Memory.HomeFire.WorldPosition, 1.6f ) );

		var inHand = recipe.Stations.Any( s => string.Equals( s, "inventory", StringComparison.OrdinalIgnoreCase ) );
		if ( !inHand && Memory.HomeBench.IsValid() )
			return new CraftActivity( recipe.Id, Memory.HomeBench.GameObject, DoorInside() ) { Via = DoorOutside() };

		return new CraftActivity( recipe.Id, null, null );
	}

	/// <summary>A point <paramref name="meters"/> from <paramref name="target"/> on the bot's side.</summary>
	Vector3 Approach( Vector3 target, float meters )
	{
		var dir = (Body.Position - target).WithZ( 0f );
		dir = dir.Length < 1f ? Vector3.Forward : dir.Normal;
		return target + dir * M( meters );
	}

	BotActivity Hunt( string[] ids, out string why )
	{
		why = null;
		foreach ( var id in ids )
		{
			var kind = KillKind( id, out var what );
			if ( kind is null )
				continue;

			if ( kind.StartsWith( "boss:", StringComparison.Ordinal ) && Body.Health01 < 0.8f )
			{
				why = "waiting for full health before the boss";
				continue;
			}

			if ( kind == "animal:whitetail" && BolasFirst() is { } bolas )
				return bolas;

			var act = new HuntActivity( kind, what );
			if ( !_planner.IsBlocked( act.Key ) )
				return act;
		}

		why ??= "nothing to hunt";
		return null;
	}

	/// <summary>A kill objective's match (<c>scav</c>, <c>whitetail</c>, <c>feral_chieftain</c>, <c>boss_1</c>) as a memory kind.</summary>
	static string KillKind( string match, out string what )
	{
		what = match;
		if ( Enum.TryParse<AnimalSpecies>( match, true, out var species ) )
		{
			what = AnimalBrain.AnimalSpeciesLabel( species );
			return "animal:" + species.ToString().ToLowerInvariant();
		}

		if ( Enum.TryParse<EnemyType>( match, true, out var enemy ) )
		{
			what = enemy + "s";
			return "feral:" + enemy.ToString().ToLowerInvariant();
		}

		what = match.Replace( '_', ' ' );
		return "boss:" + match;
	}

	// ---- Home --------------------------------------------------------------------------------------------------------------

	/// <summary>
	/// The home layout, in metres from the home centre (Mark's "actually live at home"): a 4 × 4 m hut of seven 2 m walls with a
	/// door gap on the south side and four floor pieces as the roof, the workbench and the bed inside, the campfire and the drying
	/// rack in front, the skiff yard further out.
	/// </summary>
	static readonly (string Slot, string Piece, float X, float Y, float Yaw, string Part)[] Layout =
	{
		("bench", "workbench", -1f, 1f, 0f, "inside"),
		("wall_n1", "build_wood_wall", -1f, 2f, 0f, "wall"),
		("wall_n2", "build_wood_wall", 1f, 2f, 0f, "wall"),
		("wall_s1", "build_wood_wall", -1f, -2f, 0f, "wall"),
		("wall_e1", "build_wood_wall", 2f, -1f, 90f, "wall"),
		("wall_e2", "build_wood_wall", 2f, 1f, 90f, "wall"),
		("wall_w1", "build_wood_wall", -2f, -1f, 90f, "wall"),
		("wall_w2", "build_wood_wall", -2f, 1f, 90f, "wall"),
		("roof_1", "build_wood_floor", -1f, -1f, 0f, "roof"),
		("roof_2", "build_wood_floor", 1f, -1f, 0f, "roof"),
		("roof_3", "build_wood_floor", -1f, 1f, 0f, "roof"),
		("roof_4", "build_wood_floor", 1f, 1f, 0f, "roof"),
	};

	Vector3 HomePoint( float x, float y, float zUp = 0f )
	{
		var home = Memory.Home ?? Body.Position;
		var offset = Rotation.FromYaw( _homeYaw ) * new Vector3( M( x ), M( y ), 0f );
		return new Vector3( home.x + offset.x, home.y + offset.y, _homeGroundZ + M( zUp ) );
	}

	/// <summary>Where a piece stands on the ground at a home point: the ground under it plus the piece's own sit height (the hammer's rule).</summary>
	Vector3 Sit( string pieceId, float x, float y, Rotation rot )
	{
		var p = HomePoint( x, y );
		// Start the trace under the hut's roof (1.2 m up), so a bed inside finds the floor, not the roof.
		var ground = _run.World.TraceGroundZ( p, Body.Pawn, M( 1.2f ) );
		return p.WithZ( ground + BuildModuleDimensions.GetGroundSitHalfExtent( pieceId, rot ) );
	}

	/// <summary>Which walls each roof piece rests on (the door gap leaves the south-east piece one).</summary>
	static readonly Dictionary<string, string[]> RoofRestsOn = new()
	{
		["roof_1"] = new[] { "wall_s1", "wall_w1" },
		["roof_2"] = new[] { "wall_e1" },
		["roof_3"] = new[] { "wall_n1", "wall_w2" },
		["roof_4"] = new[] { "wall_n2", "wall_e2" },
	};

	/// <summary>
	/// Where one hut wall stands: its bottom on the LOWEST ground under its two ends and its middle, plus the hammer's contact
	/// bias, the way the hammer drops a piece onto the ground. The first run put every wall at the site's lowest corner sunk
	/// 10 cm, so each bottom corner started inside the terrain, the structural ground probe (a ray from 4 units above the
	/// corner) never found it, and the walls collapsed as floating (46 collapses, wall_n2 never stood). A wall on a slope now
	/// stands on its low end and runs into the ground at the high end, which the probe reads as grounded.
	/// </summary>
	Vector3 WallPosition( string slot )
	{
		var (_, piece, x, y, yaw, _) = Layout.First( l => l.Slot == slot );
		var rot = Rotation.FromYaw( _homeYaw + yaw );
		var along = Rotation.FromYaw( _homeYaw ) * (Rotation.FromYaw( yaw ) * Vector3.Forward);
		var center = HomePoint( x, y );
		var halfLen = M( BuildModuleDimensions.WallSizeMeters.x * 0.5f - 0.1f );
		var bottom = float.MaxValue;
		foreach ( var t in new[] { -1f, 0f, 1f } )
			bottom = Math.Min( bottom, _run.World.TraceTerrainZ( center + along * (halfLen * t), Body.Pawn ) );
		return center.WithZ( bottom + BuildModuleDimensions.GetGroundSitHalfExtent( piece, rot ) );
	}

	/// <summary>Top of a hut wall as <see cref="WallPosition"/> puts it.</summary>
	float WallTopZ( string slot ) => WallPosition( slot ).z + M( BuildModuleDimensions.WallSizeMeters.z * 0.5f );

	/// <summary>A roof piece lies on the tallest wall it rests on (never inside a wall, which would refuse it).</summary>
	Vector3 RoofPosition( string slot )
	{
		var (_, _, x, y, _, _) = Layout.First( l => l.Slot == slot );
		var top = RoofRestsOn[slot].Max( WallTopZ );
		return HomePoint( x, y ).WithZ( top + M( BuildModuleDimensions.FloorSizeMeters.z * 0.5f ) );
	}

	Vector3 DoorOutside() => HomePoint( 1f, -3.5f );

	Vector3 DoorInside() => HomePoint( 1f, -0.9f );

	bool EnsureHome()
	{
		if ( Memory.Home.HasValue )
			return true;

		var site = PickHomeSite();
		Memory.Home = site;
		_homeYaw = 0f;
		// The hut stands on the lowest corner: walls sink a little into higher ground rather than float over lower ground.
		_homeGroundZ = float.MaxValue;
		foreach ( var (dx, dy) in new[] { (0f, 0f), (-2f, -2f), (2f, -2f), (-2f, 2f), (2f, 2f) } )
			_homeGroundZ = Math.Min( _homeGroundZ, _run.World.TraceGroundZ( site + new Vector3( M( dx ), M( dy ), 0f ), Body.Pawn ) );
		if ( _homeGroundZ >= float.MaxValue * 0.5f )
			_homeGroundZ = site.z;

		_run.Journal.Note( "milestone", $"chose a home site at {Fmt( site )} in {_run.World.BiomeAt( site )}" );
		return true;
	}

	/// <summary>The flattest dry patch within 30 m with no tree or building on it.</summary>
	Vector3 PickHomeSite()
	{
		var from = Body.Position;
		var trees = _run.Scene.GetAllComponents<ChopableTree>()
			.Where( t => t.IsValid() && (t.WorldPosition - from).Length < M( 45f ) )
			.Select( t => t.WorldPosition ).ToList();
		var pieces = _run.Scene.GetAllComponents<BuildPiece>()
			.Where( p => p.IsValid() && (p.WorldPosition - from).Length < M( 45f ) )
			.Select( p => p.WorldPosition ).ToList();

		var best = from;
		var bestScore = float.MaxValue;
		for ( var gx = -5; gx <= 5; gx++ )
		for ( var gy = -5; gy <= 5; gy++ )
		{
			var c = from + new Vector3( M( gx * 6f ), M( gy * 6f ), 0f );
			var lo = float.MaxValue;
			var hi = float.MinValue;
			var dry = true;
			foreach ( var (dx, dy) in new[] { (0f, 0f), (-3f, -3f), (3f, -3f), (-3f, 3f), (3f, 3f), (1f, -6f) } )
			{
				var p = c + new Vector3( M( dx ), M( dy ), 0f );
				if ( !_run.World.IsWalkable( p ) )
				{
					dry = false;
					break;
				}

				var z = _run.World.GroundZ( p, c.z );
				lo = Math.Min( lo, z );
				hi = Math.Max( hi, z );
			}

			if ( !dry )
				continue;

			if ( trees.Any( t => (t - c).WithZ( 0f ).Length < M( 5f ) ) || pieces.Any( p => (p - c).WithZ( 0f ).Length < M( 8f ) ) )
				continue;

			var score = TerrainWorldUnits.EngineToMeters( hi - lo ) * 4f + TerrainWorldUnits.EngineToMeters( (c - from).Length ) / 15f;
			if ( score < bestScore )
			{
				bestScore = score;
				best = c.WithZ( lo );
			}
		}

		return best;
	}

	bool PieceStands( string slot ) => _homePieces.TryGetValue( slot, out var go ) && go.IsValid();

	/// <summary>Lay and finish one home piece (its materials first).</summary>
	bool BuildHomePiece( string slot, string pieceId, Vector3 pos, Rotation rot, Vector3 standAt, Action<GameObject> onBuilt, out BotActivity act, out string why, Vector3? via = null )
	{
		act = null;
		if ( !Knows( pieceId ) )
		{
			why = $"{pieceId} not discovered yet";
			act = Discover( pieceId, 1, ref why );
			return act is not null;
		}

		if ( !Costs( pieceId, out act, out why ) )
			return false;

		if ( act is not null )
			return true;

		if ( !Obtain( "build_hammer", 1, 1, out act, out why ) )
			return false;

		if ( act is not null )
			return true;

		var key = "build:" + slot;
		if ( _planner.IsBlocked( key ) )
		{
			why = $"building {pieceId} failed recently";
			return false;
		}

		act = new BuildPieceActivity( pieceId, slot, pos, rot, standAt, go =>
		{
			_homePieces[slot] = go;
			onBuilt?.Invoke( go );
		} ) { Via = via };
		return true;
	}

	/// <summary>A piece's materials (charged when the blueprint is finished; nothing when free build is on).</summary>
	bool Costs( string pieceId, out BotActivity act, out string why )
	{
		act = null;
		why = null;
		if ( BuildSettings.FreeBuild || !BuildPieceCatalog.TryGet( pieceId, out var data ) || data.Costs is null )
			return true;

		foreach ( var cost in data.Costs )
		{
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) )
				continue;

			if ( !Obtain( cost.ResourceId, cost.Amount, 1, out act, out why ) )
				return false;

			if ( act is not null )
				return true;
		}

		return true;
	}

	/// <summary>A built workbench at home with a roof over it (crafting needs the shelter).</summary>
	bool EnsureUsableBench( out BotActivity act, out string why )
	{
		act = null;
		why = null;
		EnsureHome();

		foreach ( var (slot, piece, x, y, yaw, part) in Layout )
		{
			if ( PieceStands( slot ) )
				continue;

			// Once the roof is on and the bench stands, the hut is done (a lost wall can wait).
			if ( part != "inside" && Memory.HomeBench.IsValid() && Memory.HomeBench.IsSheltered )
				break;

			var rot = Rotation.FromYaw( _homeYaw + yaw );
			Vector3 pos;
			Vector3 stand;
			switch ( part )
			{
				case "inside":
					pos = Sit( piece, x, y, rot );
					stand = HomePoint( -1f, -2.6f );
					break;
				case "wall":
					pos = WallPosition( slot );
					stand = HomePoint( x * 2.2f, y * 2.2f );
					break;
				default:
					pos = RoofPosition( slot );
					stand = HomePoint( x * 3f, y * 3f );
					break;
			}

			Action<GameObject> onBuilt = null;
			if ( piece == "workbench" )
				onBuilt = go => Memory.HomeBench = go.Components.Get<Workbench>( FindMode.EverythingInSelfAndDescendants );

			return BuildHomePiece( slot, piece, pos, rot, stand, onBuilt, out act, out why );
		}

		if ( !Memory.HomeBench.IsValid() )
		{
			why = "the workbench is gone";
			return false;
		}

		if ( !Memory.HomeBench.IsSheltered )
		{
			why = "the hut's roof does not shelter the workbench";
			_planner.Block( "shelter", 600, why );
			return false;
		}

		return true;
	}

	/// <summary>A second (or first) piece of a kind, for "build a workbench / a campfire" objectives.</summary>
	BotActivity BuildExtra( string pieceId, out string why )
	{
		why = null;
		EnsureHome();
		switch ( pieceId )
		{
			case "workbench":
				if ( !Memory.HomeBench.IsValid() )
					return EnsureUsableBench( out var benchAct, out why ) ? benchAct : null;
				break;
			case "furniture_campfire":
				if ( !Memory.HomeFire.IsValid() )
					return EnsureFire( out why );
				break;
			case "bed":
				if ( !Memory.HomeBed.IsValid() )
					return EnsureBed( out why );
				break;
		}

		// The objective wants one built while it is active: one more beside the hut.
		var n = _homePieces.Keys.Count( k => k.StartsWith( "extra_" + pieceId, StringComparison.Ordinal ) );
		var slot = $"extra_{pieceId}_{n}";
		var pos = Sit( pieceId, -4f - n * 2f, -5f, Rotation.FromYaw( _homeYaw ) );
		return BuildHomePiece( slot, pieceId, pos, Rotation.FromYaw( _homeYaw ), HomePoint( -4f - n * 2f, -7.5f ), null, out var act, out why ) ? act : null;
	}

	BotActivity EnsureFire( out string why )
	{
		why = null;
		EnsureHome();
		if ( Memory.HomeFire.IsValid() )
			return null;

		return BuildHomePiece( "fire", "furniture_campfire", Sit( "furniture_campfire", 3.5f, -5f, Rotation.FromYaw( _homeYaw ) ), Rotation.FromYaw( _homeYaw ), HomePoint( 3.5f, -7f ),
			go => Memory.HomeFire = go.Components.Get<Campfire>( FindMode.EverythingInSelfAndDescendants ), out var act, out why ) ? act : null;
	}

	bool EnsureLitFire( out BotActivity act, out string why )
	{
		act = EnsureFire( out why );
		if ( act is not null || !Memory.HomeFire.IsValid() )
			return act is not null || why is null;

		if ( Memory.HomeFire.FuelUnits > 0 || Memory.HomeFire.IsLit )
			return true;

		if ( !Obtain( Campfire.FuelResourceId, 3, 1, out act, out why ) )
			return false;

		act ??= new FuelFireActivity( Memory.HomeFire, 3 );
		return true;
	}

	/// <summary>A bed in the hut, claimed (the respawn point). Null when it already has one.</summary>
	BotActivity EnsureBed( out string why )
	{
		why = null;
		if ( Memory.HomeBed.IsValid() )
			return null;

		if ( BuildBed.TryFindClaimedBy( Body.Pawn, out var claimed ) && claimed.IsValid() )
		{
			Memory.HomeBed = claimed;
			return null;
		}

		if ( !EnsureUsableBench( out var benchAct, out why ) )
			return null;

		if ( benchAct is not null )
			return benchAct;

		return BuildHomePiece( "bed", "bed", Sit( "bed", 1f, 1f, Rotation.FromYaw( _homeYaw + 90f ) ), Rotation.FromYaw( _homeYaw + 90f ), DoorInside(),
			go => Memory.HomeBed = go.Components.Get<BuildBed>( FindMode.EverythingInSelfAndDescendants ), out var act, out why, DoorOutside() ) ? act : null;
	}

	/// <summary>Night with a bed in reach: go to sleep (and the claim on the bed makes it the respawn point).</summary>
	public BotActivity Sleep()
	{
		if ( !Memory.HomeBed.IsValid() || _planner.IsBlocked( "sleep" ) || !EnvironmentDayNightCycle.CanSleepNow( out _ ) )
			return null;

		if ( TerrainWorldUnits.EngineToMeters( (Memory.HomeBed.WorldPosition - Body.Position).WithZ( 0f ).Length ) > 900f )
		{
			_planner.Block( "sleep", 600, "too far from home to walk back tonight" );
			return null;
		}

		return new SleepActivity( Memory.HomeBed, DoorInside() ) { Via = DoorOutside() };
	}

	/// <summary>The drying rack wants hides or has leather ready; the fire is out and there is wood to spare.</summary>
	BotActivity HomeChores()
	{
		if ( !Memory.Home.HasValue )
			return null;

		var nearHome = TerrainWorldUnits.EngineToMeters( (Memory.Home.Value - Body.Position).WithZ( 0f ).Length ) < 60f;
		var rack = Memory.HomeRack;
		if ( rack.IsValid() && (rack.ReadyCount > 0 || (Body.Count( "resource_hide" ) > 0 && rack.ProcessingCount < rack.SlotCount)) && nearHome
		     && !_planner.IsBlocked( "rack" ) )
			return new RackActivity( rack, HomePoint( -3f, -7f ) );

		var fire = Memory.HomeFire;
		if ( fire.IsValid() && nearHome && fire.FuelUnits < 2 && Body.Count( Campfire.FuelResourceId ) >= 12 && !_planner.IsBlocked( "fuel" ) )
			return new FuelFireActivity( fire, 4 );

		return null;
	}

	// ---- Leather and armor ------------------------------------------------------------------------------------------------

	bool Leather( int count, out BotActivity act, out string why )
	{
		act = null;
		why = null;
		EnsureHome();
		var rack = Memory.HomeRack;
		if ( !rack.IsValid() )
		{
			if ( !Knows( "drying_rack" ) )
			{
				// Holding a hide reveals the rack: get one first.
				if ( !Obtain( "resource_hide", 1, 1, out act, out why ) )
					return false;
				if ( act is not null )
					return true;
				why = "drying rack not discovered yet";
				act = Discover( "drying_rack", 1, ref why );
				return act is not null;
			}

			return BuildHomePiece( "rack", "drying_rack", Sit( "drying_rack", -3f, -5f, Rotation.FromYaw( _homeYaw ) ), Rotation.FromYaw( _homeYaw ), HomePoint( -3f, -7f ),
				go => Memory.HomeRack = go.Components.Get<CraftingSlotStation>( FindMode.EverythingInSelfAndDescendants ), out act, out why );
		}

		var have = Body.Count( "crafted_leather" );
		var coming = rack.ProcessingCount * 2 + rack.ReadyCount;
		if ( rack.ReadyCount > 0 )
		{
			act = new RackActivity( rack, HomePoint( -3f, -7f ) );
			return true;
		}

		var hidesNeeded = Math.Max( 0, (count - have - coming + 1) / 2 );
		if ( hidesNeeded > 0 )
		{
			var hides = Body.Count( "resource_hide" );
			if ( hides > 0 && rack.ProcessingCount < rack.SlotCount )
			{
				act = new RackActivity( rack, HomePoint( -3f, -7f ) );
				return true;
			}

			return Obtain( "resource_hide", hides + hidesNeeded, 1, out act, out why );
		}

		why = "waiting for hides to dry into leather";
		return false;
	}

	static readonly (string Item, EquipmentSlot Slot)[] LeatherSet =
	{
		("armor_leather_head", EquipmentSlot.Head),
		("armor_leather_chest", EquipmentSlot.Chest),
		("armor_leather_legs", EquipmentSlot.Legs),
	};

	BotActivity ArmorSet( out string why )
	{
		why = null;
		foreach ( var (item, slot) in LeatherSet )
		{
			if ( BotHands.IsWorn( Body, slot, item ) )
				continue;

			if ( Body.Count( item ) > 0 )
				return new WearActivity( item );

			if ( Obtain( item, 1, 0, out var act, out why ) )
				return act;

			return null;
		}

		why = "the set is worn but the quest did not count it";
		return null;
	}

	// ---- Grapple, wingsuit, skiff -----------------------------------------------------------------------------------------

	BotActivity Grapple( out string why )
	{
		why = null;
		var movement = Body.Movement;
		if ( movement is not null && !movement.HasGrappleEquipped() )
		{
			if ( Body.Count( "basic_hook" ) > 0 )
				return new WearActivity( "basic_hook" );

			return Obtain( "basic_hook", 1, 0, out var act, out why ) ? act : null;
		}

		var tree = Memory.Nearest( "tree", Body.Position );
		if ( tree is null )
		{
			why = "no tree remembered to hook";
			return new ExploreActivity( null, "looking for a tree to grapple" );
		}

		return new GrappleActivity( tree );
	}

	BotActivity Wingsuit( out string why )
	{
		why = null;
		var movement = Body.Movement;
		if ( !BotHands.IsWorn( Body, EquipmentSlot.Wingsuit, "basic_wingsuit" ) )
		{
			if ( Body.Count( "basic_wingsuit" ) > 0 )
				return new WearActivity( "basic_wingsuit" );

			return Obtain( "basic_wingsuit", 1, 0, out var act, out why ) ? act : null;
		}

		why = "deploying needs a long fall; the bot does not climb to a jumping-off point yet";
		return null;
	}

	/// <summary>The skiff: lay the blueprint in the yard, then build its parts in order (each part's materials first).</summary>
	BotActivity Skiff( out string why )
	{
		why = null;
		EnsureHome();
		var skiff = Memory.Skiff;
		if ( skiff.IsValid() && !skiff.IsUnderConstruction )
		{
			why = "the skiff is built";
			return null;
		}

		if ( !skiff.IsValid() )
		{
			skiff = FindOwnSkiffBlueprint();
			Memory.Skiff = skiff;
		}

		if ( !skiff.IsValid() )
		{
			if ( !Knows( "vehicle_skiff" ) )
			{
				why = "the skiff blueprint is not discovered yet";
				return Discover( "vehicle_skiff", 1, ref why );
			}

			if ( !Obtain( "build_hammer", 1, 1, out var hammer, out why ) )
				return null;
			if ( hammer is not null )
				return hammer;

			var yard = SkiffYard();
			var yardRot = Rotation.FromYaw( _homeYaw );
			yard = yard.WithZ( _run.World.TraceGroundZ( yard, Body.Pawn ) + BuildModuleDimensions.GetGroundSitHalfExtent( "vehicle_skiff", yardRot ) );
			return new PlaceVehicleActivity( "vehicle_skiff", yard, yardRot, v => Memory.Skiff = v );
		}

		var parts = skiff.ConstructionParts;
		for ( var i = 0; parts is not null && i < parts.Count; i++ )
		{
			if ( skiff.IsPartBuilt( i ) )
				continue;

			if ( !BuildSettings.FreeBuild && parts[i].Costs is not null )
			{
				foreach ( var cost in parts[i].Costs )
				{
					if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) )
						continue;

					if ( !Obtain( cost.ResourceId, cost.Amount, 1, out var act, out why ) )
						return null;
					if ( act is not null )
						return act;
				}
			}

			return new VehiclePartActivity( skiff, i );
		}

		why = "every skiff part is built";
		return null;
	}

	Vector3 SkiffYard()
	{
		// The flattest dry spot 12-25 m south of the hut.
		var best = HomePoint( 0f, -16f );
		var bestSpread = float.MaxValue;
		foreach ( var (x, y) in new[] { (0f, -16f), (8f, -16f), (-8f, -16f), (0f, -24f), (12f, -10f), (-12f, -10f) } )
		{
			var c = HomePoint( x, y );
			if ( !_run.World.IsWalkable( c ) )
				continue;

			var lo = float.MaxValue;
			var hi = float.MinValue;
			foreach ( var (dx, dy) in new[] { (0f, 0f), (-3f, -4f), (3f, -4f), (-3f, 4f), (3f, 4f) } )
			{
				var z = _run.World.GroundZ( c + new Vector3( M( dx ), M( dy ), 0f ), c.z );
				lo = Math.Min( lo, z );
				hi = Math.Max( hi, z );
			}

			if ( hi - lo < bestSpread )
			{
				bestSpread = hi - lo;
				best = c.WithZ( lo );
			}
		}

		return best;
	}

	Vehicle FindOwnSkiffBlueprint()
	{
		if ( !Memory.Home.HasValue )
			return null;

		foreach ( var vehicle in Vehicle.Registered )
		{
			if ( vehicle is null || !vehicle.IsValid() || !vehicle.IsHover )
				continue;

			if ( TerrainWorldUnits.EngineToMeters( (vehicle.WorldPosition - Memory.Home.Value).WithZ( 0f ).Length ) < 60f )
				return vehicle;
		}

		return null;
	}

	// ---- When no quest can move -------------------------------------------------------------------------------------------

	/// <summary>
	/// Nothing quest-wise to do right now (waiting on leather, on night, blocked): keep the basics stocked, gear up for the next
	/// fights, and otherwise explore so the census keeps growing.
	/// </summary>
	BotActivity Baseline()
	{
		if ( BotHands.BestWeapon( Body ) is null && Obtain( "club_wood", 1, 0, out var club, out _ ) && club is not null )
			return club;

		if ( Body.Count( "resource_woodBasic" ) < 20 && Obtain( "resource_woodBasic", 30, 0, out var wood, out _ ) && wood is not null
		     && !_planner.IsBlocked( wood.Key ) )
			return wood;

		// Hides are the long pole of the armor: keep hunting deer whenever the rack has room.
		if ( Memory.HomeRack.IsValid() && Body.Count( "crafted_leather" ) < 15 && Memory.Knows( "animal:whitetail" ) && !_planner.IsBlocked( "hunt:animal:whitetail" ) )
			return BolasFirst() ?? new HuntActivity( "animal:whitetail", "whitetail deer" );

		var loot = Memory.Nearest( "loot", Body.Position, 250f );
		if ( loot is not null && !_planner.IsBlocked( "loot:" + (loot.LastObject?.Id.ToString() ?? loot.Position.ToString()) ) )
			return new LootActivity( loot );

		return null;
	}

	static string Fmt( Vector3 enginePos )
	{
		var m = TerrainWorldUnits.EngineToMeters( enginePos );
		return $"({m.x:0}, {m.y:0}) m";
	}
}

/// <summary>Lay a vehicle blueprint (the hammer places vehicles only as blueprints) and remember it.</summary>
sealed class PlaceVehicleActivity : BotActivity
{
	readonly string _pieceId;
	readonly Vector3 _pos;
	readonly Rotation _rot;
	readonly Action<Vehicle> _onPlaced;
	int _tries;
	double _placedAt = -1;

	public PlaceVehicleActivity( string pieceId, Vector3 pos, Rotation rot, Action<Vehicle> onPlaced )
	{
		_pieceId = pieceId;
		_pos = pos;
		_rot = rot;
		_onPlaced = onPlaced;
	}

	public override string Key => "place_vehicle:" + _pieceId;
	public override string Label => "laying the skiff blueprint";
	public override string Group => "building";
	public override double TimeoutSeconds => 60.0;

	public override void Tick( BotRun run, float dt )
	{
		var status = run.Motor.MoveTo( _pos, 5f );
		if ( status == BotMoveStatus.Failed )
		{
			Fail( "could not reach the yard" );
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
		foreach ( var vehicle in Vehicle.Registered )
		{
			if ( vehicle is null || !vehicle.IsValid() || (vehicle.WorldPosition - _pos).WithZ( 0f ).Length > M( 4f ) )
				continue;

			run.Journal.First( $"laid the {_pieceId} blueprint" );
			_onPlaced?.Invoke( vehicle );
			Done();
			return;
		}

		if ( _placedAt > 0 && run.Now - _placedAt < 2.0 )
			return;

		if ( _tries++ >= 3 )
		{
			run.Journal.Problem( "place_refused", _pieceId );
			Fail( "refused" );
			return;
		}

		_placedAt = run.Now;
		run.Body.Equipment.OwnerRequestPlacePiece( _pieceId, _pos, _rot, true );
	}
}
