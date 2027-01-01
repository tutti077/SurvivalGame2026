#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// The game as it is meant to be played, for the length of a bot run (Mark 2026-12-30: "Make sure that all the playtest flags are
/// set too, health, stamina etc. I want this bot playing the game as it was intended"). On start it notes every dev convenience,
/// switches each to the release behaviour (playtest mode on, which drains stamina, hides unlearnt recipes, charges real costs and
/// turns on carry weight and the downed state; no infinite health, no fall-damage switch, no locked day, no slow motion, no free
/// build, no dev supply, every augment hidden, no thermal view, god mode off on the pawn) and on stop puts back what was there.
/// </summary>
sealed class BotRules
{
	bool _playtest, _infiniteHealth, _noFallDamage, _dayLocked, _slowMotion, _freeBuild, _devSupply, _allAugments, _thermal, _god;
	bool _applied;

	public List<string> Changed { get; } = new();

	public void Apply( BotBody body )
	{
		_playtest = DevToolsSettings.PlaytestMode;
		_infiniteHealth = DevToolsSettings.InfiniteHealth;
		_noFallDamage = DevToolsSettings.NoFallDamage;
		_dayLocked = DevToolsSettings.DayLocked;
		_slowMotion = DevToolsSettings.SlowMotion;
		_freeBuild = BuildSettings.FreeBuild;
		_devSupply = GameHacks.DevSupply;
		_allAugments = GameHacks.AllAugments;
		_thermal = GameHacks.ThermalView;
		_god = body.Vitals is { } v && v.DevGodMode;

		Set( "playtest mode on", !_playtest, () => DevToolsSettings.HostSetPlaytestMode( true ) );
		Set( "infinite health off", _infiniteHealth, () => DevToolsSettings.HostSetInfiniteHealth( false ) );
		Set( "fall damage on", _noFallDamage, () => DevToolsSettings.HostSetNoFallDamage( false ) );
		Set( "day and night on", _dayLocked, () => DevToolsSettings.HostSetDayLocked( false ) );
		Set( "full speed", _slowMotion, () => DevToolsSettings.HostSetSlowMotion( false ) );
		Set( "free build off", _freeBuild, () => BuildSettings.FreeBuild = false );
		Set( "dev supply off", _devSupply, () => GameHacks.ConCmdDevSupply( "false" ) );
		Set( "hidden augments hidden", _allAugments, () => GameHacks.ConCmdAllAugments( "0" ) );
		Set( "thermal view off", _thermal, () => GameHacks.ConCmdThermalView( "false" ) );
		Set( "god mode off", _god, () => body.Vitals.HostSetDevGodMode( false ) );
		_applied = true;
	}

	/// <summary>Puts every switch the run changed back the way it was.</summary>
	public void Restore( BotBody body )
	{
		if ( !_applied )
			return;
		_applied = false;

		Try( () => { if ( !_playtest ) DevToolsSettings.HostSetPlaytestMode( false ); } );
		Try( () => { if ( _infiniteHealth ) DevToolsSettings.HostSetInfiniteHealth( true ); } );
		Try( () => { if ( _noFallDamage ) DevToolsSettings.HostSetNoFallDamage( true ); } );
		Try( () => { if ( _dayLocked ) DevToolsSettings.HostSetDayLocked( true ); } );
		Try( () => { if ( _slowMotion ) DevToolsSettings.HostSetSlowMotion( true ); } );
		Try( () => { if ( _freeBuild ) BuildSettings.FreeBuild = true; } );
		Try( () => { if ( _devSupply ) GameHacks.ConCmdDevSupply( "true" ); } );
		Try( () => { if ( _allAugments ) GameHacks.ConCmdAllAugments( "1" ); } );
		Try( () => { if ( _thermal ) GameHacks.ConCmdThermalView( "true" ); } );
		Try( () =>
		{
			var vitals = body.Vitals;
			if ( _god && vitals is not null && vitals.IsValid() )
				vitals.HostSetDevGodMode( true );
		} );
	}

	void Set( string what, bool needed, Action set )
	{
		if ( !needed )
			return;
		if ( Try( set ) )
			Changed.Add( what );
	}

	static bool Try( Action a )
	{
		try
		{
			a();
			return true;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"{PlaytestBot.LogTag} could not change a dev setting: {ex.Message}" );
			return false;
		}
	}
}

/// <summary>
/// Everything the run can record about the game, for finding what is broken and for comparing runs months apart (Mark
/// 2026-12-30: "It should record as much info about the game as it can so you can parse and learn what's broken and needs
/// fixing"; 2027-01-01: "you definitely need to be logging as much information from these runs as you possibly can. Just so you
/// can compare now and in 6 months, and report on any gameplay gaps or bugs").
/// <para>
/// Writes <c>bot_&lt;stamp&gt;_v&lt;build&gt;_telemetry.jsonl</c> beside the report, one JSON object a line
/// (<c>{"t": seconds into the run, "type": ..., "data": {...}}</c>), schema <see cref="SchemaVersion"/>: a <c>run</c> header (build,
/// world, seed, start time, rules, the playtest log file); a <c>sample</c> every 5 s (where, biome, activity, job, health, stamina,
/// armor, status effects, comfort, carry weight, game hour, held item, free bag slots, frame times, creatures in sight); an
/// <c>inventory</c> snapshot every minute (every stack and the wear of each tool); and events: <c>damage</c> (the real source from
/// the host's damage path through <see cref="BotTap"/>, the kind, health after), <c>downed</c>, <c>death</c> (cause, where, doing
/// what, in which job, the hits of the last 15 s), <c>hit</c> / <c>kill</c> / <c>swing</c> / <c>swing_blocked</c> / <c>blocked</c>
/// (the bot's own combat), <c>gain</c> / <c>craft</c> / <c>build</c>, <c>problem</c> (every kind with where it happened; at most one
/// line a kind per 2 s, with the number left out), <c>error</c> (the bot's tick faults), <c>job_list</c> / <c>job_start</c> /
/// <c>job_end</c> (with what happened during the job), <c>activity</c> (how each ended and why), <c>exhausted</c>, <c>hitch</c> and
/// every journal line. It keeps the totals the report prints, and rewrites <c>bot_live.json</c> (what the run is doing now) on
/// every flush, so a session following the run reads one fixed file instead of the editor log (which rotates when another
/// editor starts).
/// </para>
/// </summary>
sealed class BotTelemetry
{
	/// <summary>Bumped whenever a line's shape changes, so <c>Tools/bot_runs.py</c> can read old runs.</summary>
	public const int SchemaVersion = 2;

	const double SampleSeconds = 5.0;
	const double InventorySeconds = 60.0;
	const double FlushSeconds = 10.0;
	const float HitchMs = 100f;
	/// <summary>The hits a death record lists (and counts as its damage).</summary>
	const double RecentDamageSeconds = 15.0;
	/// <summary>A hit older than this at the death is not named as its cause (the death screen's window).</summary>
	const double DeathCauseSeconds = 10.0;
	/// <summary>At most one <c>problem</c> line per kind this often (the second run had 28,310 chase_lost).</summary>
	const double ProblemLineSeconds = 2.0;
	/// <summary>Stuck spots are counted on a grid this fine.</summary>
	const float StuckCellMeters = 10f;

	public sealed class ActivityStat
	{
		public string Kind { get; set; }
		public int Started { get; set; }
		public int Done { get; set; }
		public int Failed { get; set; }
		public int TimedOut { get; set; }
		public int CutOff { get; set; }
		public double Seconds { get; set; }
		public Dictionary<string, int> Reasons { get; set; } = new( StringComparer.Ordinal );
	}

	/// <summary>One death: what did it and what the bot was doing.</summary>
	public sealed class DeathRecord
	{
		public double Minutes { get; set; }
		public string Cause { get; set; }
		public string CauseKind { get; set; }
		public string DamageKind { get; set; }
		public double LastHitSecondsBefore { get; set; }
		public double DamageLast15s { get; set; }
		public List<string> RecentHits { get; set; } = new();
		public bool WasDowned { get; set; }
		public string Biome { get; set; }
		public string Activity { get; set; }
		public string Job { get; set; }
		public double X { get; set; }
		public double Y { get; set; }
		public double Z { get; set; }
		public double AliveMinutes { get; set; }
		public string Held { get; set; }
		public double Armor { get; set; }
		public double Stamina { get; set; }
		public int FeralsInSight { get; set; }
		public int AnimalsInSight { get; set; }
		public double GameHour { get; set; }
	}

	/// <summary>The bot's fights against one kind of creature.</summary>
	public sealed class CombatStat
	{
		public string Target { get; set; }
		public int Swings { get; set; }
		public int Hits { get; set; }
		public double Damage { get; set; }
		public int Kills { get; set; }
		public int SwingsBlocked { get; set; }
		public double KillSecondsTotal { get; set; }
		public int HitsOnKilled { get; set; }
	}

	/// <summary>One stuck spot on the <see cref="StuckCellMeters"/> grid.</summary>
	public sealed class StuckCell
	{
		public double X { get; set; }
		public double Y { get; set; }
		public int Count { get; set; }
		public string LastDetail { get; set; }
	}

	sealed class HitTaken
	{
		public double At;
		public string Source;
		public string SourceKind;
		public string Kind;
		public float Amount;
	}

	sealed class Victim
	{
		public double FirstHitAt;
		public int Hits;
	}

	sealed class JobMark
	{
		public string Id;
		public double At;
		public int Deaths;
		public double Damage;
		public int Kills;
		public int Hits;
		public int Gained;
		public int Problems;
		public float LowestHealth01 = 1f;
	}

	readonly BotRun _run;
	readonly StringBuilder _pending = new();
	readonly List<float> _frameMs = new();
	readonly List<HitTaken> _recentHits = new();
	readonly Dictionary<Guid, Victim> _victims = new();
	readonly Dictionary<string, double> _problemLineAt = new( StringComparer.Ordinal );
	readonly Dictionary<string, int> _problemHeld = new( StringComparer.Ordinal );
	readonly Dictionary<(int, int), StuckCell> _stuckCells = new();
	string _path;
	string _livePath;
	double _nextSampleAt;
	double _nextInventoryAt;
	double _nextFlushAt;
	double _aliveSince;
	bool _exhausted;
	bool _downed;
	double _downedAt = -1;
	HitTaken _downedBy;
	JobMark _job;

	public Dictionary<string, ActivityStat> Activities { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, float> DamageBySource { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, float> DamageByKind { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, int> HitsTakenBySource { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, CombatStat> Combat { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, int> BlocksBySource { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, int> GainedByItem { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, int> GainedBySource { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, int> CraftedByRecipe { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, int> BuiltByPiece { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, int> Errors { get; } = new( StringComparer.Ordinal );
	public List<DeathRecord> Deaths { get; } = new();
	public int Downs { get; private set; }
	public double DamageTotal { get; private set; }
	public int ProblemsTotal { get; private set; }
	public int Hitches { get; private set; }
	public float WorstFrameMs { get; private set; }
	public int Exhaustions { get; private set; }
	public int Samples { get; private set; }
	public double FrameMsTotal { get; private set; }
	public int Frames { get; private set; }
	public double HealthSum01 { get; private set; }
	public float LowestHealth01 { get; private set; } = 1f;

	/// <summary>The playtest logger file the bot turned on for the run (the host-wide hit / kill / block log), or null.</summary>
	public string PlaytestLogFile { get; set; }

	/// <summary>The cause of the last death ("a badger", "fall"), for the journal line the planner writes.</summary>
	public string LastDeathCause => Deaths.Count == 0 ? null : Deaths[^1].Cause;

	public string FileName => _path is null ? null : _path[(_path.LastIndexOf( '/' ) + 1)..];

	public IEnumerable<StuckCell> StuckSpots => _stuckCells.Values.OrderByDescending( c => c.Count );

	public BotTelemetry( BotRun run ) => _run = run;

	public void Open( string stamp )
	{
		_aliveSince = _run.Now;
		try
		{
			FileSystem.Data.CreateDirectory( BotReport.Folder );
			_path = $"{BotReport.Folder}/bot_{stamp}_v{(global::Game.GameBuildLabel.Display)}_telemetry.jsonl";
			_livePath = $"{BotReport.Folder}/bot_live.json";
			FileSystem.Data.WriteAllText( _path, "" );
		}
		catch ( Exception ex )
		{
			_path = null;
			Log.Warning( $"{PlaytestBot.LogTag} telemetry file not opened: {ex.Message}" );
		}
	}

	/// <summary>Wall-clock start and end of the run (local time, ISO 8601).</summary>
	public string StartedLocal { get; private set; }
	public string EndedLocal { get; private set; }

	/// <summary>The first line: what ran, where and under which rules (after <see cref="BotRules.Apply"/>).</summary>
	public void Header()
	{
		StartedLocal = DateTime.Now.ToString( "o", CultureInfo.InvariantCulture );
		Event( "run", new
		{
			schema = SchemaVersion,
			stamp = _run.Stamp,
			build = global::Game.GameBuildLabel.Display,
			world = WorldSessionState.ActiveWorldName,
			seed = _run.World.Seed,
			stayIn = _run.StayIn?.ToString() ?? "any",
			startedLocal = StartedLocal,
			startedUtc = DateTime.UtcNow.ToString( "o", CultureInfo.InvariantCulture ),
			playtestMode = DevToolsSettings.PlaytestMode,
			freeBuild = BuildSettings.FreeBuild,
			testCharacter = TestCharacter.On,
			rulesChanged = _run.Rules.Changed.ToList(),
			playtestLog = PlaytestLogFile,
			pawn = _run.Body.Pawn?.Name,
		} );
		Flush();
	}

	public void Tick( double now, float realDt )
	{
		var ms = realDt * 1000f;
		if ( ms > 0f )
		{
			Frames++;
			FrameMsTotal += ms;
			_frameMs.Add( ms );
			if ( _frameMs.Count > 20000 )
				_frameMs.RemoveRange( 0, 10000 );
			if ( ms > WorstFrameMs )
				WorstFrameMs = ms;
			if ( ms >= HitchMs )
			{
				Hitches++;
				Event( "hitch", new { ms = Math.Round( ms, 0 ), activity = _run.Planner.CurrentLabel } );
			}
		}

		var vitals = _run.Body.Vitals;
		if ( vitals is not null && vitals.IsValid() )
		{
			var hp01 = _run.Body.Health01;
			if ( hp01 < LowestHealth01 )
				LowestHealth01 = hp01;
			if ( _job is not null && hp01 < _job.LowestHealth01 )
				_job.LowestHealth01 = hp01;

			var out0 = vitals.CurrentStamina <= 0.5f;
			if ( out0 && !_exhausted )
			{
				Exhaustions++;
				Event( "exhausted", new { activity = _run.Planner.CurrentLabel, job = _job?.Id } );
			}
			_exhausted = out0;

			var downed = _run.Body.Downed;
			if ( downed && !_downed )
			{
				Downs++;
				_downedAt = now;
				var last = _recentHits.Count > 0 ? _recentHits[^1] : null;
				_downedBy = last;
				Event( "downed", new { by = last?.Source ?? "unknown", kind = last?.Kind, activity = _run.Planner.CurrentLabel, job = _job?.Id } );
			}
			_downed = downed;
		}

		if ( now >= _nextSampleAt )
		{
			_nextSampleAt = now + SampleSeconds;
			Sample();
		}

		if ( now >= _nextInventoryAt )
		{
			_nextInventoryAt = now + InventorySeconds;
			Inventory();
		}

		if ( now >= _nextFlushAt )
		{
			_nextFlushAt = now + FlushSeconds;
			Flush();
		}
	}

	void Sample()
	{
		Samples++;
		var body = _run.Body;
		var v = body.Vitals;
		HealthSum01 += body.Health01;
		var m = TerrainWorldUnits.EngineToMeters( body.Position );
		var recent = _frameMs.Skip( Math.Max( 0, _frameMs.Count - 300 ) ).ToList();
		var move = body.Movement;
		Event( "sample", new
		{
			x = Math.Round( m.x, 1 ),
			y = Math.Round( m.y, 1 ),
			z = Math.Round( m.z, 1 ),
			biome = _run.CurrentBiome.ToString(),
			activity = _run.Planner.CurrentLabel,
			job = _job?.Id,
			jobs = _run.Jobs?.StatusLine,
			hp = v is null ? 0 : Math.Round( v.CurrentHealth, 1 ),
			hpMax = v is null ? 0 : Math.Round( v.CurrentHealthMax, 1 ),
			stamina = v is null ? 0 : Math.Round( v.CurrentStamina, 1 ),
			staminaMax = v is null ? 0 : Math.Round( v.CurrentStaminaMax, 1 ),
			armor = v is null ? 0 : Math.Round( v.CurrentArmor, 1 ),
			status = v?.ActiveStatusEffectsSync ?? "",
			comfort = v?.ComfortLevel ?? 0,
			carry = move is null ? 0 : Math.Round( move.CarryWeight, 1 ),
			carryMax = move is null ? 0 : Math.Round( move.MaxCarryWeight, 1 ),
			hour = Math.Round( GameHour(), 2 ),
			held = Held(),
			bagFree = FreeBagSlots(),
			inBed = body.InBed,
			downed = body.Downed,
			seated = body.IsSeated,
			frameMsAvg = recent.Count == 0 ? 0 : Math.Round( recent.Average(), 1 ),
			frameMsMax = recent.Count == 0 ? 0 : Math.Round( recent.Max(), 1 ),
			animalsInSight = _run.Senses.VisibleAnimals.Count,
			feralsInSight = _run.Senses.VisibleFerals.Count,
			walkedM = Math.Round( _run.DistanceMeters, 0 ),
			spots = _run.Memory.SpotCount,
		} );
	}

	/// <summary>Every stack the pawn carries (bag and hotbar), and the wear on each worn item.</summary>
	void Inventory()
	{
		var counts = new Dictionary<string, int>( StringComparer.Ordinal );
		var wear = new Dictionary<string, int>( StringComparer.Ordinal );
		var inv = _run.Body.Inventory;
		if ( inv is not null && inv.IsValid() )
		{
			for ( var i = 0; i < inv.SlotCount; i++ )
				Add( inv.GetSlot( i ) );
		}

		var bar = _run.Body.Hotbar;
		if ( bar is not null && bar.IsValid() )
		{
			for ( var i = 0; i < PlayerHotbar.SlotCount; i++ )
				Add( bar.GetSlot( i ) );
		}

		Event( "inventory", new { items = counts, wear, bagFree = FreeBagSlots() } );

		void Add( InventorySlot slot )
		{
			if ( slot.IsEmpty )
				return;
			counts[slot.ResourceId] = counts.GetValueOrDefault( slot.ResourceId ) + slot.Count;
			if ( slot.Wear > 0 )
				wear[slot.ResourceId] = Math.Max( wear.GetValueOrDefault( slot.ResourceId ), slot.Wear );
		}
	}

	int FreeBagSlots()
	{
		var inv = _run.Body.Inventory;
		if ( inv is null || !inv.IsValid() )
			return -1;
		var free = 0;
		for ( var i = 0; i < inv.SlotCount; i++ )
		{
			if ( inv.GetSlot( i ).IsEmpty )
				free++;
		}
		return free;
	}

	string Held()
	{
		var eq = _run.Body.Equipment;
		if ( eq is null || !eq.IsValid() )
			return "";
		return string.IsNullOrWhiteSpace( eq.NetworkedMainHandResourceId ) ? "hands" : eq.NetworkedMainHandResourceId;
	}

	static double GameHour() => EnvironmentDayNightCycle.TryGetGameHours( out var h ) ? h % 24.0 : -1;

	double Minutes => _run.Elapsed / 60.0;

	/// <summary>What a damage source is, the way a designer would name it: the creature, a fall, a status, a tree, a trap.</summary>
	(string Label, string Kind) DescribeSource( Component c )
	{
		var ambient = PlaytestLog.AmbientKind;
		if ( c is null || !c.IsValid() || c.GameObject is null || !c.GameObject.IsValid() )
			return ambient is not null ? (AmbientLabel( ambient ), "env") : ("unknown", "env");

		for ( var go = c.GameObject; go is not null && go.IsValid(); go = go.Parent )
		{
			if ( go.Components.Get<PlayerVitals>() is not null )
			{
				if ( ReferenceEquals( go, _run.Body.Pawn ) )
					return ambient is not null ? (AmbientLabel( ambient ), "self") : ("self (no kind set)", "self");
				return ($"player {go.Name}", "player");
			}

			if ( go.Components.Get<AnimalBrain>() is { } animal )
				return (AnimalBrain.AnimalSpeciesLabel( animal.Species ), "animal");

			if ( go.Components.Get<EntityVitals>() is { } entity )
				return (BotSenses.FeralLabel( entity ), "feral");

			if ( go.Components.Get<ChopableTree>() is not null || go.Components.Get<ChopFallingCrown>() is not null
			     || go.Components.Get<FallingCrush>() is not null )
				return ("falling tree", "tree");

			if ( go.Components.Get<BearTrap>() is not null )
				return ("bear trap", "trap");

			if ( go.Components.Get<DamageOverTimeTrap>() is not null )
				return ($"trap {go.Name}", "trap");

			if ( go.Components.Get<Vehicle>() is not null )
				return ("vehicle", "vehicle");
		}

		return (c.GameObject.Name, "env");
	}

	/// <summary>"status:bleed" → "bleed (status)", "fall" → "fall".</summary>
	static string AmbientLabel( string ambient ) =>
		ambient.StartsWith( "status:", StringComparison.Ordinal ) ? $"{ambient[7..]} (status)" : ambient;

	// ------------------------------------------------------------------ BotTap: the host's events for the bot's pawn

	/// <summary>The bot's pawn lost health (the host's own damage path, so the source is what really did it).</summary>
	public void Damaged( Component source, float removed, float hpAfter, float hpMax )
	{
		var (label, sourceKind) = DescribeSource( source );
		var kind = PlaytestLog.AmbientKind ?? (sourceKind is "animal" or "feral" or "player" ? "melee" : sourceKind);
		DamageTotal += removed;
		DamageBySource[label] = DamageBySource.GetValueOrDefault( label ) + removed;
		DamageByKind[kind] = DamageByKind.GetValueOrDefault( kind ) + removed;
		HitsTakenBySource[label] = HitsTakenBySource.GetValueOrDefault( label ) + 1;
		if ( _job is not null )
			_job.Damage += removed;

		var now = _run.Now;
		_recentHits.Add( new HitTaken { At = now, Source = label, SourceKind = sourceKind, Kind = kind, Amount = removed } );
		_recentHits.RemoveAll( h => now - h.At > RecentDamageSeconds );

		var m = TerrainWorldUnits.EngineToMeters( _run.Body.Position );
		Event( "damage", new
		{
			source = label,
			sourceKind,
			kind,
			amount = Math.Round( removed, 1 ),
			hp = Math.Round( hpAfter, 1 ),
			hpMax = Math.Round( hpMax, 1 ),
			x = Math.Round( m.x, 1 ),
			y = Math.Round( m.y, 1 ),
			activity = _run.Planner.CurrentLabel,
			job = _job?.Id,
			held = Held(),
			blocking = _run.Body.Pawn?.Components.Get<PlayerCombat>()?.IsAuthoritativeMeleeBlocking ?? false,
		} );
	}

	/// <summary>The bot's pawn died for good: what did it (the last hit within 10 s) and what the bot was doing.</summary>
	public void Died()
	{
		var now = _run.Now;
		_recentHits.RemoveAll( h => now - h.At > RecentDamageSeconds );
		var last = _recentHits.Count > 0 ? _recentHits[^1] : null;
		var named = last is not null && now - last.At <= DeathCauseSeconds;
		// A downed pawn that bled out or gave up: the blow that put it down is the cause.
		if ( !named && _downed && _downedBy is not null )
		{
			last = _downedBy;
			named = true;
		}
		var m = TerrainWorldUnits.EngineToMeters( _run.Body.Position );
		var v = _run.Body.Vitals;
		var record = new DeathRecord
		{
			Minutes = Math.Round( Minutes, 2 ),
			Cause = named ? last.Source : "unknown (no damage in the last 10 s)",
			CauseKind = named ? last.SourceKind : "unknown",
			DamageKind = named ? last.Kind : null,
			LastHitSecondsBefore = last is null ? -1 : Math.Round( now - last.At, 1 ),
			DamageLast15s = Math.Round( _recentHits.Sum( h => (double)h.Amount ), 1 ),
			RecentHits = _recentHits.Select( h => $"{h.Source} {h.Amount:0.#} ({h.Kind}) {now - h.At:0.0} s before" ).ToList(),
			WasDowned = _downedAt >= 0 && (_downed || now - _downedAt < 120),
			Biome = _run.CurrentBiome.ToString(),
			Activity = _run.Planner.CurrentLabel,
			Job = _job?.Id,
			X = Math.Round( m.x, 1 ),
			Y = Math.Round( m.y, 1 ),
			Z = Math.Round( m.z, 1 ),
			AliveMinutes = Math.Round( (now - _aliveSince) / 60.0, 2 ),
			Held = Held(),
			Armor = v is null ? 0 : Math.Round( v.CurrentArmor, 1 ),
			Stamina = v is null ? 0 : Math.Round( v.CurrentStamina, 1 ),
			FeralsInSight = _run.Senses.VisibleFerals.Count,
			AnimalsInSight = _run.Senses.VisibleAnimals.Count,
			GameHour = Math.Round( GameHour(), 2 ),
		};
		Deaths.Add( record );
		if ( _job is not null )
			_job.Deaths++;
		_aliveSince = now;
		_downedAt = -1;
		_downedBy = null;
		_recentHits.Clear();
		Event( "death", record );
		Flush();
	}

	CombatStat StatFor( string target )
	{
		if ( !Combat.TryGetValue( target, out var stat ) )
			Combat[target] = stat = new CombatStat { Target = target };
		return stat;
	}

	/// <summary>The bot pressed attack at a creature (<see cref="FightActivity"/>): hits against swings is the hit rate.</summary>
	public void Swung( string target )
	{
		StatFor( target ).Swings++;
		Event( "swing", new { target, held = Held() } );
	}

	/// <summary>One of the bot's blows took health from a creature.</summary>
	public void HitLanded( EntityVitals victim, float dealt )
	{
		var target = FightActivity.Describe( victim.GameObject, victim );
		var stat = StatFor( target );
		stat.Hits++;
		stat.Damage += dealt;
		if ( _job is not null )
			_job.Hits++;

		var id = victim.GameObject.Id;
		if ( !_victims.TryGetValue( id, out var v ) )
			_victims[id] = v = new Victim { FirstHitAt = _run.Now };
		v.Hits++;
		Event( "hit", new
		{
			target,
			dmg = Math.Round( dealt, 1 ),
			hpLeft = Math.Round( victim.CurrentHealth, 1 ),
			hpMax = Math.Round( victim.CurrentHealthMax, 1 ),
			held = Held(),
			kind = PlaytestLog.AmbientKind ?? "melee",
		} );
	}

	/// <summary>The bot killed a creature: how long from its first hit, and in how many.</summary>
	public void Killed( EntityVitals victim )
	{
		var target = FightActivity.Describe( victim.GameObject, victim );
		var stat = StatFor( target );
		stat.Kills++;
		if ( _job is not null )
			_job.Kills++;

		var id = victim.GameObject.Id;
		double seconds = -1;
		var hits = 0;
		if ( _victims.Remove( id, out var v ) )
		{
			seconds = _run.Now - v.FirstHitAt;
			hits = v.Hits;
			stat.KillSecondsTotal += seconds;
			stat.HitsOnKilled += hits;
		}

		Event( "kill", new { target, seconds = Math.Round( seconds, 1 ), hits, held = Held(), activity = _run.Planner.CurrentLabel } );
	}

	/// <summary>The bot's guard took a swing.</summary>
	public void BlockedIncoming( Component attacker, bool chambered )
	{
		var (label, _) = DescribeSource( attacker );
		BlocksBySource[label] = BlocksBySource.GetValueOrDefault( label ) + 1;
		Event( "blocked", new { by = label, chambered } );
	}

	/// <summary>One of the bot's swings was stopped by a guard.</summary>
	public void SwingBlocked( GameObject defender )
	{
		var target = FightActivity.Describe( defender, defender?.Components.Get<EntityVitals>( FindMode.EverythingInSelfAndAncestors ) );
		StatFor( target ).SwingsBlocked++;
		Event( "swing_blocked", new { target } );
	}

	public void Crafted( string recipeId, int amount )
	{
		CraftedByRecipe[recipeId ?? "?"] = CraftedByRecipe.GetValueOrDefault( recipeId ?? "?" ) + amount;
		Event( "craft", new { recipe = recipeId, amount, job = _job?.Id } );
	}

	public void Built( string pieceId )
	{
		BuiltByPiece[pieceId ?? "?"] = BuiltByPiece.GetValueOrDefault( pieceId ?? "?" ) + 1;
		Event( "build", new { piece = pieceId, job = _job?.Id } );
	}

	public void Gained( string resourceId, int amount, string source )
	{
		var id = resourceId ?? "?";
		GainedByItem[id] = GainedByItem.GetValueOrDefault( id ) + amount;
		var src = source ?? "pickup";
		GainedBySource[src] = GainedBySource.GetValueOrDefault( src ) + amount;
		if ( _job is not null )
			_job.Gained += amount;
		Event( "gain", new { item = id, amount, source = src, activity = _run.Planner.CurrentLabel } );
	}

	// ------------------------------------------------------------------ the bot's own events

	/// <summary>Something went wrong (<see cref="BotJournal.Problem"/>): every kind with where it happened, one line per kind per 2 s.</summary>
	public void Problem( string kind, string detail )
	{
		ProblemsTotal++;
		if ( _job is not null )
			_job.Problems++;

		var pos = _run.Body.Position;
		var m = TerrainWorldUnits.EngineToMeters( pos );
		if ( kind is "stuck" or "vehicle_stuck" )
		{
			var cell = ((int)MathF.Floor( m.x / StuckCellMeters ), (int)MathF.Floor( m.y / StuckCellMeters ));
			if ( !_stuckCells.TryGetValue( cell, out var sc ) )
				_stuckCells[cell] = sc = new StuckCell { X = Math.Round( (cell.Item1 + 0.5) * StuckCellMeters, 0 ), Y = Math.Round( (cell.Item2 + 0.5) * StuckCellMeters, 0 ) };
			sc.Count++;
			sc.LastDetail = detail;
		}

		var now = _run.Now;
		if ( _problemLineAt.TryGetValue( kind, out var at ) && now - at < ProblemLineSeconds )
		{
			_problemHeld[kind] = _problemHeld.GetValueOrDefault( kind ) + 1;
			return;
		}

		_problemLineAt[kind] = now;
		var held = _problemHeld.GetValueOrDefault( kind );
		_problemHeld[kind] = 0;
		Event( "problem", new
		{
			kind,
			detail,
			x = Math.Round( m.x, 1 ),
			y = Math.Round( m.y, 1 ),
			z = Math.Round( m.z, 1 ),
			activity = _run.Planner.CurrentLabel,
			job = _job?.Id,
			notLoggedSinceLast = held,
		} );
	}

	/// <summary>The bot's own tick threw (<see cref="PlaytestBot"/>): the message and where.</summary>
	public void Error( Exception ex )
	{
		var message = ex?.Message ?? "?";
		Errors[message] = Errors.GetValueOrDefault( message ) + 1;
		if ( Errors[message] > 20 )
			return;
		var where = ex?.StackTrace?.Split( '\n' ).Select( l => l.Trim() ).FirstOrDefault( l => l.Length > 0 );
		Event( "error", new { message, type = ex?.GetType().Name, where, activity = _run.Planner.CurrentLabel, job = _job?.Id } );
	}

	/// <summary>The last line: when it ended and the totals (written on stop, before the final report).</summary>
	public void Ended()
	{
		EndedLocal = DateTime.Now.ToString( "o", CultureInfo.InvariantCulture );
		Event( "run_end", new
		{
			endedLocal = EndedLocal,
			endedUtc = DateTime.UtcNow.ToString( "o", CultureInfo.InvariantCulture ),
			minutes = Math.Round( Minutes, 2 ),
			deaths = Deaths.Count,
			downs = Downs,
			damageTaken = Math.Round( DamageTotal, 0 ),
			kills = Combat.Values.Sum( c => c.Kills ),
			problems = ProblemsTotal,
			errors = Errors.Values.Sum(),
			walkedM = Math.Round( _run.DistanceMeters, 0 ),
			botErrors = _run.Errors,
		} );
	}

	public void JobList( IEnumerable<string> ids ) => Event( "job_list", new { jobs = ids.ToList() } );

	public void JobStarted( string id, double limitMinutes )
	{
		_job = new JobMark { Id = id, At = _run.Now };
		Event( "job_start", new { id, limitMinutes } );
	}

	/// <summary>A job ended: what happened during it goes on its result and in a <c>job_end</c> line.</summary>
	public void JobFinished( BotJobResult result )
	{
		var mark = _job;
		_job = null;
		if ( result is null )
			return;

		result.EndMinutes = Math.Round( Minutes, 2 );
		result.StartMinutes = mark is null ? Math.Round( result.EndMinutes - result.Minutes, 2 ) : Math.Round( (mark.At - _run.StartedAt) / 60.0, 2 );
		if ( mark is not null )
		{
			result.Deaths = mark.Deaths;
			result.DamageTaken = Math.Round( mark.Damage, 0 );
			result.Kills = mark.Kills;
			result.HitsLanded = mark.Hits;
			result.ItemsGained = mark.Gained;
			result.Problems = mark.Problems;
			result.LowestHealthPercent = Math.Round( mark.LowestHealth01 * 100.0, 0 );
		}

		Event( "job_end", result );
		Flush();
	}

	/// <summary>An activity ended: how (done, failed, timed out, cut off by something more urgent), how long, and why.</summary>
	public void ActivityEnded( BotActivity act, string how )
	{
		if ( act is null )
			return;
		var kind = act.Key;
		var colon = kind.IndexOf( ':' );
		if ( colon > 0 )
			kind = kind[..colon];
		if ( !Activities.TryGetValue( kind, out var stat ) )
			Activities[kind] = stat = new ActivityStat { Kind = kind };

		var seconds = Math.Max( 0, _run.Now - act.StartedAt );
		stat.Started++;
		stat.Seconds += seconds;
		switch ( how )
		{
			case "done": stat.Done++; break;
			case "failed": stat.Failed++; break;
			case "timeout": stat.TimedOut++; break;
			default: stat.CutOff++; break;
		}

		if ( how is "failed" or "timeout" )
		{
			var reason = act.Outcome ?? how;
			stat.Reasons[reason] = stat.Reasons.GetValueOrDefault( reason ) + 1;
		}

		Event( "activity", new { key = act.Key, label = act.Label, how, seconds = Math.Round( seconds, 1 ), outcome = act.Outcome, job = _job?.Id } );
	}

	public void JournalLine( string kind, string text ) => Event( "journal", new { kind, text } );

	public double FrameMsPercentile( double p )
	{
		if ( _frameMs.Count == 0 )
			return 0;
		var sorted = _frameMs.OrderBy( x => x ).ToList();
		var i = (int)Math.Clamp( Math.Round( p * (sorted.Count - 1) ), 0, sorted.Count - 1 );
		return sorted[i];
	}

	void Event( string type, object data )
	{
		if ( _path is null )
			return;
		try
		{
			var t = Math.Round( _run.Elapsed, 2 ).ToString( CultureInfo.InvariantCulture );
			_pending.Append( "{\"t\":" ).Append( t ).Append( ",\"type\":\"" ).Append( type ).Append( "\",\"data\":" )
				.Append( JsonSerializer.Serialize( data ) ).Append( "}\n" );
			if ( _pending.Length > 256 * 1024 )
				Flush();
		}
		catch
		{
			// a line that will not serialize is dropped, never the run
		}
	}

	public void Flush()
	{
		WriteLive();
		if ( _path is null || _pending.Length == 0 )
			return;
		try
		{
			using var stream = FileSystem.Data.OpenWrite( _path, FileMode.Append );
			var bytes = Encoding.UTF8.GetBytes( _pending.ToString() );
			stream.Write( bytes, 0, bytes.Length );
			_pending.Clear();
		}
		catch ( Exception ex )
		{
			Log.Warning( $"{PlaytestBot.LogTag} telemetry write failed: {ex.Message}" );
			_pending.Clear();
		}
	}

	/// <summary><c>bot_live.json</c>: where the run is now, rewritten on every flush.</summary>
	void WriteLive()
	{
		if ( _livePath is null )
			return;
		try
		{
			var live = new
			{
				stamp = _run.Stamp,
				build = global::Game.GameBuildLabel.Display,
				world = WorldSessionState.ActiveWorldName,
				updatedLocal = DateTime.Now.ToString( "o", CultureInfo.InvariantCulture ),
				minutes = Math.Round( Minutes, 1 ),
				running = PlaytestBot.Running,
				status = _run.StatusLine(),
				job = _job?.Id,
				jobs = _run.Jobs?.Results.Select( r => $"{r.Id} {r.Status} {r.Minutes:0.0} min" ).ToList(),
				deaths = Deaths.Count,
				lastDeath = Deaths.Count == 0 ? null : $"{Deaths[^1].Minutes:0.0} min: {Deaths[^1].Cause} while {Deaths[^1].Activity}",
				damageTaken = Math.Round( DamageTotal, 0 ),
				kills = Combat.Values.Sum( c => c.Kills ),
				problems = ProblemsTotal,
				errors = Errors.Values.Sum(),
				telemetry = FileName,
				// This run's report only: until its first one is written (5 min in) there is none, never the last run's.
				report = _run.ReportPath,
				playtestLog = PlaytestLogFile,
			};
			FileSystem.Data.WriteAllText( _livePath, JsonSerializer.Serialize( live ) );
		}
		catch
		{
			// the live file is a convenience, never the run
		}
	}
}
