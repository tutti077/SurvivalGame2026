#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// One job the bot can be tested on by itself (Mark 2026-12-30: "make sure the bot can do all these tasks individually and then
/// saves its world/player if it hits issues, so when we resume we can see if it was resolved"). A job asks the bot's planner for
/// its next step every decision; everything a job needs first (materials, the hammer, the hut) comes from the same chains the
/// full run uses, with real costs.
/// </summary>
sealed class BotJob
{
	public string Id { get; init; }
	public string Label { get; init; }
	public double LimitMinutes { get; init; } = 12;

	/// <summary>The next step. done: the job is finished. why: what stands in the way when there is no step.</summary>
	public Func<BotProgress, (bool Done, BotActivity Act, string Why)> Step { get; init; }
}

sealed class BotJobResult
{
	public string Id { get; set; }
	public string Label { get; set; }
	/// <summary>passed, stuck or skipped.</summary>
	public string Status { get; set; }
	public double Minutes { get; set; }
	public string Detail { get; set; }
	public string SaveFile { get; set; }
	/// <summary>Minutes into the run the job started and ended (<see cref="BotTelemetry.JobFinished"/> fills these and the rest).</summary>
	public double StartMinutes { get; set; }
	public double EndMinutes { get; set; }
	public int Deaths { get; set; }
	public double DamageTaken { get; set; }
	public int Kills { get; set; }
	public int HitsLanded { get; set; }
	public int ItemsGained { get; set; }
	public int Problems { get; set; }
	public double LowestHealthPercent { get; set; }
}

/// <summary>Runs a list of <see cref="BotJob"/>s one by one: each passes, or is stuck past its time limit and the world is saved.</summary>
sealed class BotJobRunner
{
	/// <summary>No step and a reason that is not waiting for this long: stuck without waiting out the whole limit.</summary>
	const double NoStepStuckSeconds = 180;

	readonly BotRun _run;
	readonly Queue<BotJob> _pending;
	BotJob _current;
	double _currentStartedAt;
	double _noStepSince = -1;
	string _lastWhy;
	BotActivity _lastAct;

	public List<BotJobResult> Results { get; } = new();

	/// <summary>Started by <c>bot_resume</c>: jobs that pass are marked resolved in the world's stuck list.</summary>
	public bool Resuming { get; init; }
	public bool Finished { get; private set; }
	public int Total { get; }
	public BotJob Current => _current;

	public BotJobRunner( BotRun run, IEnumerable<BotJob> jobs )
	{
		_run = run;
		_pending = new Queue<BotJob>( jobs );
		Total = _pending.Count;
		run.Telemetry.JobList( _pending.Select( j => j.Id ) );
	}

	public string StatusLine => _current is null
		? $"jobs {Results.Count}/{Total} done"
		: $"job {Results.Count + 1}/{Total} {_current.Id} ({(_run.Now - _currentStartedAt) / 60.0:0.0} of {_current.LimitMinutes:0} min)";

	/// <summary>
	/// Every planner tick: end the current job as stuck once it is past its limit, even while a fight or a flee holds the
	/// planner and <see cref="Step"/> is never asked (eighth run: the 8 min stone job got its verdict after 59.7 min).
	/// </summary>
	public void CheckTime()
	{
		if ( _current is null || Finished )
			return;

		var limit = _current.LimitMinutes * 60.0;
		if ( _lastWhy is not null && _lastWhy.Contains( "doing the quest", StringComparison.Ordinal ) )
			limit *= 3;
		if ( _run.Now - _currentStartedAt > limit )
			Finish( "stuck", $"not done after {_current.LimitMinutes:0} min: {_lastWhy ?? _lastAct?.Label ?? "no step found"} (the planner was busy with {_run.Planner?.CurrentLabel ?? "something else"})" );
	}

	/// <summary>The current job's next step; null when the planner should look around (explore) or the list is done.</summary>
	public BotActivity Step( BotProgress progress )
	{
		for ( var guard = 0; guard < 4; guard++ )
		{
			if ( _current is null && !StartNext() )
				return null;

			var now = _run.Now;
			(bool Done, BotActivity Act, string Why) step;
			try
			{
				step = _current.Step( progress );
			}
			catch ( Exception ex )
			{
				Finish( "stuck", $"error: {ex.Message}" );
				continue;
			}

			if ( step.Done )
			{
				Finish( "passed", step.Why );
				continue;
			}

			if ( step.Why is not null )
				_lastWhy = step.Why;
			if ( step.Act is not null )
				_lastAct = step.Act;

			// A job working through the quests that teach its recipe gets up to three times its limit (the third run ran out
			// of time on the bed at 15 minutes, and Woodchuck finished at 44.7).
			var limit = _current.LimitMinutes * 60.0;
			if ( _lastWhy is not null && _lastWhy.Contains( "doing the quest", StringComparison.Ordinal ) )
				limit *= 3;
			if ( now - _currentStartedAt > limit )
			{
				Finish( "stuck", $"not done after {_current.LimitMinutes:0} min: {_lastWhy ?? _lastAct?.Label ?? "no step found"}" );
				continue;
			}

			if ( step.Act is null )
			{
				var waiting = step.Why is not null && step.Why.StartsWith( "waiting", StringComparison.OrdinalIgnoreCase );
				if ( _noStepSince < 0 )
					_noStepSince = now;
				if ( !waiting && now - _noStepSince > NoStepStuckSeconds )
				{
					Finish( "stuck", step.Why ?? "no step found" );
					continue;
				}
			}
			else
				_noStepSince = -1;

			return step.Act;
		}

		return null;
	}

	bool StartNext()
	{
		if ( _pending.Count == 0 )
		{
			if ( !Finished )
			{
				Finished = true;
				var passed = Results.Count( r => r.Status == "passed" );
				_run.Journal.Note( "milestone", $"job list done: {passed} of {Results.Count} passed" );
				if ( Resuming )
					BotStuck.MarkResolved( WorldSessionState.ActiveWorldName, Results.Where( r => r.Status == "passed" ).Select( r => r.Id ) );
				_run.WriteReport( "job list done" );
			}

			return false;
		}

		_current = _pending.Dequeue();
		_currentStartedAt = _run.Now;
		_noStepSince = -1;
		_lastWhy = null;
		_lastAct = null;
		_run.Journal.Note( "job", $"start {_current.Id}: {_current.Label}" );
		_run.Telemetry.JobStarted( _current.Id, _current.LimitMinutes );
		return true;
	}

	void Finish( string status, string detail )
	{
		var job = _current;
		_current = null;
		var result = new BotJobResult
		{
			Id = job.Id,
			Label = job.Label,
			Status = status,
			Minutes = (_run.Now - _currentStartedAt) / 60.0,
			Detail = detail,
		};
		Results.Add( result );
		_run.Telemetry.JobFinished( result );
		_run.Journal.Note( status == "passed" ? "milestone" : "job", $"{job.Id} {status} in {result.Minutes:0.0} min{(detail is null ? "" : $": {detail}")}" );
		if ( status == "stuck" )
			result.SaveFile = _run.Stuck.Save( job.Id, detail );
	}
}

/// <summary>
/// Saves the world and the player when the bot is stuck (a manual save file, which the game never deletes) and lists each one in
/// <c>stuck_&lt;world&gt;.json</c> beside the reports, with the bot's home, so <c>bot_resume</c> after loading that save picks the
/// same home back up and tries the stuck jobs again.
/// </summary>
sealed class BotStuck
{
	/// <summary>At most one save this often (a run stuck on many things at once does not write a save each).</summary>
	const double MinSecondsBetweenSaves = 240;

	public sealed class Entry
	{
		public string Job { get; set; }
		public string Reason { get; set; }
		public string World { get; set; }
		public string SaveFile { get; set; }
		public string Build { get; set; }
		public string AtLocal { get; set; }
		public double RunMinutes { get; set; }
		public float[] Home { get; set; }
		public float HomeYaw { get; set; }
		public float HomeGroundZ { get; set; }
		public bool Resolved { get; set; }
		public string ResolvedAtLocal { get; set; }
	}

	sealed class FileDto
	{
		public List<Entry> Entries { get; set; } = new();
	}

	readonly BotRun _run;
	readonly HashSet<string> _savedThisRun = new( StringComparer.Ordinal );
	double _lastSaveAt = -1e9;

	public List<Entry> SavedThisRun { get; } = new();

	public BotStuck( BotRun run ) => _run = run;

	public static string PathFor( string world ) => $"{BotReport.Folder}/stuck_{Safe( world )}.json";

	static string Safe( string s )
	{
		var chars = (s ?? "world").Select( c => char.IsLetterOrDigit( c ) || c is '-' or '_' ? c : '_' ).ToArray();
		return new string( chars );
	}

	/// <summary>Save now for <paramref name="job"/> (once per job per run). Returns the save file's name, or null.</summary>
	public string Save( string job, string reason )
	{
		if ( !_savedThisRun.Add( job ) )
			return null;

		var now = _run.Now;
		var world = WorldSessionState.ActiveWorldName;
		string saveFile = null;
		if ( now - _lastSaveAt >= MinSecondsBetweenSaves )
		{
			_lastSaveAt = now;
			if ( WorldSave.HostSaveNow( $"playtest bot stuck on {job}", WorldSaveKind.Manual ) )
				saveFile = WorldSaveSlots.List( world ).FirstOrDefault( s => !s.IsAutosave )?.FileName;
		}

		var entry = new Entry
		{
			Job = job,
			Reason = reason,
			World = world,
			SaveFile = saveFile ?? "(no new save: one was written under 4 min ago)",
			Build = global::Game.GameBuildLabel.Display,
			AtLocal = DateTime.Now.ToString( "yyyy-MM-dd HH:mm:ss" ),
			RunMinutes = _run.Elapsed / 60.0,
		};
		_run.Planner.Progress.DescribeHome( entry );
		SavedThisRun.Add( entry );

		var file = Read( world );
		file.Entries.Add( entry );
		Write( world, file );
		_run.Journal.Note( "milestone", $"saved the world for {job}: {entry.SaveFile}" );
		Log.Info( $"{PlaytestBot.LogTag} stuck on {job} ({reason}); saved {entry.SaveFile}" );
		return entry.SaveFile;
	}

	/// <summary>The stuck entries of this world not yet resolved, newest last.</summary>
	public static List<Entry> Open( string world ) => Read( world ).Entries.Where( e => !e.Resolved ).ToList();

	/// <summary>Marks entries of these jobs resolved (a resumed run passed them).</summary>
	public static void MarkResolved( string world, IEnumerable<string> jobs )
	{
		var set = new HashSet<string>( jobs, StringComparer.Ordinal );
		if ( set.Count == 0 )
			return;

		var file = Read( world );
		foreach ( var e in file.Entries.Where( e => !e.Resolved && set.Contains( e.Job ) ) )
		{
			e.Resolved = true;
			e.ResolvedAtLocal = DateTime.Now.ToString( "yyyy-MM-dd HH:mm:ss" );
		}

		Write( world, file );
	}

	static FileDto Read( string world )
	{
		try
		{
			var path = PathFor( world );
			if ( FileSystem.Data.FileExists( path ) )
				return JsonSerializer.Deserialize<FileDto>( FileSystem.Data.ReadAllText( path ) ) ?? new FileDto();
		}
		catch ( Exception ex )
		{
			Log.Warning( $"{PlaytestBot.LogTag} could not read the stuck list: {ex.Message}" );
		}

		return new FileDto();
	}

	static void Write( string world, FileDto file )
	{
		try
		{
			FileSystem.Data.CreateDirectory( BotReport.Folder );
			FileSystem.Data.WriteAllText( PathFor( world ), JsonSerializer.Serialize( file, new JsonSerializerOptions { WriteIndented = true } ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"{PlaytestBot.LogTag} could not write the stuck list: {ex.Message}" );
		}
	}
}

/// <summary>The job list (<c>bot_jobs</c>), home adoption for <c>bot_resume</c>, and the step the planner asks for.</summary>
sealed partial class BotProgress
{
	/// <summary>Every job, in the order <c>bot_jobs</c> runs them: each one leans on the ones before it only through its own chain.</summary>
	public static readonly string[] JobOrder =
	{
		"wood", "club", "stone", "fiber", "hammer", "hut", "fire", "bed", "hunt", "rack", "leather", "armor",
		"grapple", "pin", "sleep", "bow", "arrows", "bowhunt", "skiff", "ride", "explore",
	};

	public static BotJob Job( string id )
	{
		switch ( id )
		{
			case "wood": return Have( id, "gather 30 wood", "resource_woodBasic", 30, 8 );
			case "stone": return Have( id, "gather 20 stone", "resource_stone", 20, 8 );
			case "fiber": return Have( id, "gather 20 plant fiber", "resource_plantFiber", 20, 8 );
			case "club": return Have( id, "craft a wooden club", "club_wood", 1, 8 );
			case "hammer": return Have( id, "craft the build hammer", "build_hammer", 1, 8 );
			case "hut": return new BotJob { Id = id, Label = "build the hut: workbench, walls and roof, bench sheltered", LimitMinutes = 20, Step = p => p.JobHut() };
			case "fire": return new BotJob { Id = id, Label = "build and fuel the campfire", LimitMinutes = 12, Step = p => p.JobFire() };
			case "bed": return new BotJob { Id = id, Label = "build and claim a bed in the hut (the Woodchuck quest teaches it)", LimitMinutes = 40, Step = p => p.JobBed() };
			case "hunt": return new BotJob { Id = id, Label = "find and kill a whitetail deer for its hide", LimitMinutes = 25, Step = p => p.JobHunt() };
			case "rack": return new BotJob { Id = id, Label = "build the drying rack (20 wood and a hide)", LimitMinutes = 30, Step = p => p.JobRack() };
			case "leather": return Have( id, "dry 2 leather on the rack", "crafted_leather", 2, 30 );
			case "armor": return new BotJob { Id = id, Label = "craft and wear the leather head, chest and legs", LimitMinutes = 45, Step = p => p.JobArmor() };
			case "grapple": return new BotJob { Id = id, Label = "craft the hook and grapple a tree", LimitMinutes = 12, Step = p => p.JobFirst( "grappled", p.Grapple( out var w ), w ) };
			case "pin": return new BotJob { Id = id, Label = "put a pin on the map", LimitMinutes = 3, Step = p => p.JobFirst( "pinned", new MapPinActivity(), null ) };
			case "sleep": return new BotJob { Id = id, Label = "sleep through a night in the bed", LimitMinutes = 25, Step = p => p.JobSleep() };
			// Rest Easy (sleep) teaches the bow and its arrows; the bow takes 4 leather, so it comes after the leather and armor.
			case "bow": return Have( id, "craft the simple bow", "basic_bow", 1, 30 );
			case "arrows": return Have( id, "craft 20 wooden arrows", "arrow_wood", 20, 6 );
			case "bowhunt": return new BotJob { Id = id, Label = "kill a whitetail deer with the bow", LimitMinutes = 25, Step = p => p.JobHunt() };
			case "skiff": return new BotJob { Id = id, Label = "lay the skiff blueprint and build every part", LimitMinutes = 40, Step = p => p.JobSkiff() };
			case "ride": return new BotJob { Id = id, Label = "board the skiff, drive it somewhere and get off", LimitMinutes = 10, Step = p => p.JobRide() };
			case "explore": return new BotJob { Id = id, Label = "search the spiral round home for 8 minutes", LimitMinutes = 9, Step = p => p.JobExplore() };
		}

		// "quest:<id>": a quest the full run got stuck on (bot_resume).
		if ( id.StartsWith( "quest:", StringComparison.Ordinal ) )
		{
			var questId = id["quest:".Length..];
			var quest = QuestCatalog.All.FirstOrDefault( q => q is not null && q.Id == questId );
			if ( quest is null )
				return null;
			return new BotJob { Id = id, Label = $"finish the quest {quest.DisplayName}", LimitMinutes = 25, Step = p => p.JobQuest( quest ) };
		}

		// "build:<slot>": a home piece the full run could not build.
		if ( id.StartsWith( "build:", StringComparison.Ordinal ) )
			return Job( id is "build:bed" ? "bed" : id is "build:fire" ? "fire" : id is "build:rack" ? "rack" : "hut" ) is { } j
				? new BotJob { Id = id, Label = j.Label, LimitMinutes = j.LimitMinutes, Step = j.Step }
				: null;

		return null;
	}

	static BotJob Have( string id, string label, string item, int count, double minutes ) => new()
	{
		Id = id,
		Label = label,
		LimitMinutes = minutes,
		Step = p =>
		{
			if ( BotHands.CountUsable( p.Body, item ) >= count )
				return (true, null, $"has {count} {item}");
			var ok = p.Obtain( item, count, 0, out var act, out var why );
			return (false, ok ? act : null, why);
		},
	};

	(bool, BotActivity, string) JobHut()
	{
		var ok = EnsureUsableBench( out var act, out var why );
		if ( ok && act is null && Memory.HomeBench.IsValid() && Memory.HomeBench.IsSheltered )
			return (true, null, "the workbench stands under the roof");
		return (false, act, why);
	}

	(bool, BotActivity, string) JobFire()
	{
		var ok = EnsureLitFire( out var act, out var why );
		if ( ok && act is null && Memory.HomeFire.IsValid() )
			return (true, null, "the fire has fuel");
		return (false, act, why);
	}

	(bool, BotActivity, string) JobBed()
	{
		var act = EnsureBed( out var why );
		if ( act is null && Memory.HomeBed.IsValid() )
			return (true, null, "the bed stands in the hut");
		return (false, act, why);
	}

	int _jobHidesAtStart = -1;

	(bool, BotActivity, string) JobHunt()
	{
		if ( _jobHidesAtStart < 0 )
			_jobHidesAtStart = Body.Count( "resource_hide" );
		if ( Body.Count( "resource_hide" ) > _jobHidesAtStart )
		{
			_jobHidesAtStart = -1;
			return (true, null, "picked up a hide");
		}

		if ( BotHands.BestWeapon( Body ) is null && Obtain( "club_wood", 1, 0, out var club, out var clubWhy ) )
			return (false, club, clubWhy);

		if ( BolasFirst() is { } bolas )
			return (false, bolas, "making bolas for the deer");

		if ( Memory.Knows( "animal:whitetail" ) && !_planner.IsBlocked( "hunt:animal:whitetail" ) )
			return (false, new HuntActivity( "animal:whitetail", "whitetail deer" ), null);

		return (false, null, "no deer remembered yet, searching");
	}

	/// <summary>Two bolas in the bag before a deer hunt (a deer outruns a player; the bola roots it). Null when it has them or cannot make them.</summary>
	public BotActivity BolasFirst()
	{
		if ( Body.Count( "bola_basic" ) >= 2 || _planner.IsBlocked( "bolas" ) )
			return null;
		if ( Obtain( "bola_basic", 2, 0, out var act, out var why ) && act is not null )
			return act;
		_planner.Block( "bolas", 300, why ?? "could not make bolas" );
		return null;
	}

	(bool, BotActivity, string) JobRack()
	{
		if ( Memory.HomeRack.IsValid() )
			return (true, null, "the drying rack stands");
		Leather( 1, out var act, out var why );
		return (false, act, why);
	}

	(bool, BotActivity, string) JobArmor()
	{
		if ( LeatherSet.All( s => BotHands.IsWorn( Body, s.Slot, s.Item ) ) )
			return (true, null, "wearing the leather set");
		var act = ArmorSet( out var why );
		return (false, act, why);
	}

	(bool, BotActivity, string) JobFirst( string firstPrefix, BotActivity act, string why )
	{
		if ( _run.Journal.Firsts.Keys.Any( k => k.StartsWith( firstPrefix, StringComparison.OrdinalIgnoreCase ) ) )
			return (true, null, firstPrefix);
		return (false, act, why);
	}

	(bool, BotActivity, string) JobSleep()
	{
		if ( _run.Journal.Firsts.ContainsKey( "slept through a night" ) )
			return (true, null, "slept through a night");
		var bed = EnsureBed( out var why );
		if ( bed is not null )
			return (false, bed, why);
		if ( !Memory.HomeBed.IsValid() )
			return (false, null, why ?? "no bed");
		var sleep = Sleep();
		return (false, sleep, sleep is null ? "waiting for night to sleep" : null);
	}

	(bool, BotActivity, string) JobSkiff()
	{
		var skiff = Memory.Skiff;
		if ( skiff.IsValid() && !skiff.IsUnderConstruction )
			return (true, null, "the skiff is built");
		var act = Skiff( out var why );
		return (false, act, why);
	}

	(bool, BotActivity, string) JobRide()
	{
		if ( _run.Journal.Firsts.ContainsKey( "rode the skiff" ) )
			return (true, null, "rode the skiff");
		var skiff = Memory.Skiff;
		if ( !skiff.IsValid() || skiff.IsUnderConstruction )
		{
			var build = Skiff( out var why );
			return (false, build, why ?? "the skiff is not built");
		}

		var to = Memory.NextSpiralPoint( skiff.WorldPosition, p => _run.World.IsInsideWorld( p ) && _run.World.InStayBiome( p ) );
		return to is null ? (false, null, "nowhere to drive to") : (false, new RideActivity( skiff, to.Value ), null);
	}

	double _jobExploreStartedAt = -1;
	double _jobExploreFromMeters;

	(bool, BotActivity, string) JobExplore()
	{
		if ( _jobExploreStartedAt < 0 )
		{
			_jobExploreStartedAt = _run.Now;
			_jobExploreFromMeters = _run.DistanceMeters;
		}

		if ( _run.Now - _jobExploreStartedAt > 8 * 60 )
		{
			var walked = _run.DistanceMeters - _jobExploreFromMeters;
			_jobExploreStartedAt = -1;
			return (true, null, $"walked {walked:0} m of spiral, radius {Memory.SpiralRadiusMeters:0} m");
		}

		return (false, new ExploreActivity( null, "searching the spiral" ), null);
	}

	(bool, BotActivity, string) JobQuest( QuestDefinition quest )
	{
		if ( QuestTracker.GetState( quest.Id ) == QuestState.Completed )
			return (true, null, "quest completed");
		if ( QuestTracker.GetState( quest.Id ) != QuestState.Active )
			return (false, Next(), "waiting for the quest to unlock");
		var act = ForQuest( quest, out var why );
		return (false, act, why);
	}

	/// <summary>What the planner does when nothing urgent is on: the job list's step when one runs, else the quest run.</summary>
	public BotActivity NextWork()
	{
		var jobs = _run.Jobs;
		if ( jobs is null || jobs.Finished )
			return Next();

		var chore = HomeChores();
		if ( chore is not null )
			return chore;

		// The job run skipped the walk back for the dropped bag, so a death emptied the hunt's hides (seventh run: the rack
		// went from 1 of 4 hides to 0 of 4 after the death at 54.3 min).
		var bag = DeathBagStep();
		if ( bag is not null )
			return bag;

		return jobs.Step( this ) ?? (jobs.Finished ? Next() : new ExploreActivity( null, "searching" ));
	}

	// ---- Learning a recipe -----------------------------------------------------------------------------------------------

	/// <summary>
	/// A recipe it does not know yet, the way a player learns it: hold an item that reveals its discovery group
	/// (data/recipe_discovery.json "foundAny"), or do the quest that awards it, and the quests before that one. The second run
	/// stood still on "bed not discovered yet" because the bed is the reward of Woodchuck, two quests on. Null when neither
	/// way is open (<paramref name="why"/> says so).
	/// </summary>
	BotActivity Discover( string recipeId, int depth, ref string why )
	{
		if ( depth > MaxDepth )
			return null;

		var groups = RecipeDiscoveryCatalog.Groups.Where( g => g.Recipes.Contains( recipeId ) ).ToList();
		foreach ( var group in groups )
		{
			foreach ( var item in group.FoundAny )
			{
				if ( string.IsNullOrWhiteSpace( item ) || item == recipeId )
					continue;
				if ( Obtain( item, 1, depth + 1, out var act, out _ ) && act is not null )
				{
					why = $"{recipeId}: getting {item} to discover it";
					return act;
				}
			}
		}

		var ids = new HashSet<string>( groups.Select( g => g.Id ) ) { recipeId };
		var quest = QuestCatalog.All.FirstOrDefault( q => q is not null && !q.Disabled && q.Rewards.Any( r => r.IsRecipe && ids.Contains( r.Recipe ) ) );
		if ( quest is null )
		{
			why = $"{recipeId} not discovered yet, and no item or quest found that teaches it";
			return null;
		}

		var step = QuestChainStep( quest, 0, out var questWhy );
		why = step is null ? $"{recipeId} comes from the quest {quest.DisplayName}: {questWhy}" : $"{recipeId}: doing the quest {quest.DisplayName} that teaches it";
		return step;
	}

	/// <summary>The next step toward finishing <paramref name="quest"/>: its own objectives once active, else the first quest it waits on.</summary>
	BotActivity QuestChainStep( QuestDefinition quest, int depth, out string why )
	{
		why = null;
		if ( depth > 12 )
		{
			why = "quest chain too long";
			return null;
		}

		var state = QuestTracker.GetState( quest.Id );
		if ( state == QuestState.Completed )
		{
			why = "already completed";
			return null;
		}

		if ( state == QuestState.Active )
			return ForQuest( quest, out why );

		foreach ( var reqId in quest.Requires )
		{
			var req = QuestCatalog.All.FirstOrDefault( q => q is not null && q.Id == reqId );
			if ( req is null || QuestTracker.GetState( req.Id ) == QuestState.Completed )
				continue;
			var act = QuestChainStep( req, depth + 1, out why );
			if ( act is not null )
				return act;
			why = $"{req.DisplayName}: {why}";
			return null;
		}

		why = "the quest is not active yet";
		return null;
	}

	// ---- Home, saved and picked back up -----------------------------------------------------------------------------------

	public void DescribeHome( BotStuck.Entry entry )
	{
		if ( Memory.Home is not { } home )
			return;
		entry.Home = new[] { home.x, home.y, home.z };
		entry.HomeYaw = _homeYaw;
		entry.HomeGroundZ = _homeGroundZ;
	}

	/// <summary>
	/// <c>bot_resume</c>, after the stuck save was loaded: the home the run had (centre, turn, ground height), and every piece of
	/// it that stands, matched by piece and spot, so the bot carries on with the same hut instead of building a second one.
	/// </summary>
	public void AdoptHome( BotStuck.Entry entry )
	{
		if ( entry?.Home is not { Length: 3 } h )
			return;

		Memory.Home = new Vector3( h[0], h[1], h[2] );
		_homeYaw = entry.HomeYaw;
		_homeGroundZ = entry.HomeGroundZ;

		var pieces = _run.Scene.GetAllComponents<BuildPiece>()
			.Where( p => p.IsValid() && !p.IsPreviewGhost && (p.WorldPosition - Memory.Home.Value).WithZ( 0f ).Length < M( 25f ) )
			.ToList();

		BuildPiece Near( string pieceId, Vector3 at ) => pieces
			.Where( p => p.PieceId == pieceId && (p.WorldPosition - at).WithZ( 0f ).Length < M( 0.8f ) )
			.OrderBy( p => (p.WorldPosition - at).WithZ( 0f ).Length )
			.FirstOrDefault();

		var adopted = 0;
		foreach ( var (slot, piece, x, y, _, _) in Layout )
		{
			if ( Near( piece, HomePoint( x, y ) ) is not { } found )
				continue;
			_homePieces[slot] = found.GameObject;
			adopted++;
			if ( piece == "workbench" )
				Memory.HomeBench = found.Components.Get<Workbench>( FindMode.EverythingInSelfAndDescendants );
		}

		if ( Near( "furniture_campfire", HomePoint( 3.5f, -5f ) ) is { } fire )
		{
			Memory.HomeFire = fire.Components.Get<Campfire>( FindMode.EverythingInSelfAndDescendants );
			adopted++;
		}

		if ( Near( "bed", HomePoint( 1f, 1f ) ) is { } bed )
		{
			Memory.HomeBed = bed.Components.Get<BuildBed>( FindMode.EverythingInSelfAndDescendants );
			adopted++;
		}

		if ( Near( "drying_rack", HomePoint( -3f, -5f ) ) is { } rack )
		{
			Memory.HomeRack = rack.Components.Get<CraftingSlotStation>( FindMode.EverythingInSelfAndDescendants );
			adopted++;
		}

		Memory.Skiff = FindOwnSkiffBlueprint();
		_run.Journal.Note( "milestone", $"picked the saved home back up: {adopted} piece(s) standing" );
	}
}
