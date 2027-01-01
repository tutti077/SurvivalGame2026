#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Game;
using Sandbox;

namespace Survival;

/// <summary>
/// The bot's report: <c>bot_&lt;stamp&gt;_v&lt;build&gt;.md</c> (read it) and <c>.json</c> (the same numbers for a script) under
/// <c>FileSystem.Data/2Tgames/playtest/bot/</c>, rewritten in place every time the run reports (every 5 minutes, on
/// <c>bot_report</c> and when it stops).
/// </summary>
static class BotReport
{
	public const string Folder = PlaytestLog.Folder + "/bot";

	/// <summary>What the report lists as "not seen yet" when the bot never met it (the creatures and places that exist).</summary>
	static readonly (string Category, string Type)[] Expected =
	{
		("Animal", "Badger"), ("Animal", "Black Bear"), ("Animal", "Blue Jay"), ("Animal", "Coyote"), ("Animal", "Fox"),
		("Animal", "GiantSpider"), ("Animal", "Lynx"), ("Animal", "Otter"), ("Animal", "Whitetail Deer"), ("Animal", "Wolf"),
		("Feral", "Scav"), ("Feral", "Boneback"), ("Feral", "Howler"), ("Feral", "Rager"), ("Feral", "Mangler"),
		("Feral", "Slinger"), ("Feral", "Slasher"), ("Feral", "Spitter"), ("Feral", "Chieftain"),
		("Robot", "PatrolBot"), ("Robot", "Welder"), ("Robot", "Hauler"),
		("Camp", "Scav Camp"),
		("POI", "Abandoned structure"), ("POI", "Crashed stasis pod"), ("POI", "Pipe system"), ("POI", "Underground loot room"),
		("Nature", "Wild beehive"), ("Nature", "Bird nest"),
	};

	/// <summary>
	/// What lives in Clover Hills (data/biome_population.json, enemy_camps.json, boss_sites.json, pois.json, pipe_systems.json,
	/// the beehive scatter): the "not seen yet" list while the bot keeps to that biome, so the bear, lynx and spider of the other
	/// biomes are not listed as missed.
	/// </summary>
	static readonly (string Category, string Type)[] ExpectedCloverHills =
	{
		("Animal", "Badger"), ("Animal", "Blue Jay"), ("Animal", "Coyote"), ("Animal", "Fox"), ("Animal", "Otter"), ("Animal", "Whitetail Deer"),
		("Feral", "Scav"), ("Feral", "Boneback"),
		("Camp", "Scav Camp"),
		("POI", "Abandoned structure"), ("POI", "Crashed stasis pod"), ("POI", "Pipe system"), ("POI", "Underground loot room"),
		("Nature", "Wild beehive"), ("Nature", "Bird nest"),
	};

	static (string Category, string Type)[] ExpectedFor( BotRun run ) =>
		run.StayIn == TerrainPreviewBiomeId.CloverHills ? ExpectedCloverHills : Expected;

	sealed class EntryDto
	{
		public string Category { get; set; }
		public string Type { get; set; }
		public int Distinct { get; set; }
		public int Encounters { get; set; }
		public double FirstSeenMinutes { get; set; }
		public string FirstBiome { get; set; }
		public double FirstDistanceMeters { get; set; }
		public double EncountersPerHour { get; set; }
		public Dictionary<string, int> DistinctByBiome { get; set; }
	}

	sealed class ReportDto
	{
		/// <summary><see cref="BotTelemetry.SchemaVersion"/>: which fields a script can expect.</summary>
		public int Schema { get; set; }
		public string Stamp { get; set; }
		public string World { get; set; }
		public string StartedLocal { get; set; }
		public string EndedLocal { get; set; }
		public string PlaytestLogFile { get; set; }
		public string Build { get; set; }
		public int WorldSeed { get; set; }
		public string Reason { get; set; }
		public double Minutes { get; set; }
		public double DistanceMeters { get; set; }
		public int Deaths { get; set; }
		public bool PlaytestMode { get; set; }
		public bool FreeBuild { get; set; }
		public Dictionary<string, double> MinutesInBiome { get; set; }
		public List<EntryDto> Encounters { get; set; }
		public List<string> NeverSeen { get; set; }
		public Dictionary<string, string> Quests { get; set; }
		public Dictionary<string, double> FirstsMinutes { get; set; }
		public Dictionary<string, double> ActivityMinutes { get; set; }
		public Dictionary<string, int> Problems { get; set; }
		public Dictionary<string, string> Blocked { get; set; }
		public Dictionary<string, int> MemorySpots { get; set; }
		public string StayIn { get; set; }
		public List<BotJobResult> Jobs { get; set; }
		public List<BotStuck.Entry> StuckSaves { get; set; }
		public int SpiralLoops { get; set; }
		public double SpiralRadiusMeters { get; set; }
		public List<string> RulesChanged { get; set; }
		public string TelemetryFile { get; set; }
		public double FrameMsAverage { get; set; }
		public double FrameMsP95 { get; set; }
		public double FrameMsWorst { get; set; }
		public int Hitches { get; set; }
		public int Exhaustions { get; set; }
		public Dictionary<string, double> DamageTakenBySource { get; set; }
		public List<BotTelemetry.ActivityStat> Activities { get; set; }
		public double DamageTakenTotal { get; set; }
		public Dictionary<string, double> DamageTakenByKind { get; set; }
		public Dictionary<string, int> HitsTakenBySource { get; set; }
		public List<BotTelemetry.DeathRecord> DeathList { get; set; }
		public int Downs { get; set; }
		public List<BotTelemetry.CombatStat> Combat { get; set; }
		public Dictionary<string, int> BlocksBySource { get; set; }
		public Dictionary<string, int> ItemsGained { get; set; }
		public Dictionary<string, int> ItemsGainedBySource { get; set; }
		public Dictionary<string, int> Crafted { get; set; }
		public Dictionary<string, int> Built { get; set; }
		public List<BotTelemetry.StuckCell> StuckSpots { get; set; }
		public int ProblemsTotal { get; set; }
		public Dictionary<string, int> BotErrors { get; set; }
		public double HealthAveragePercent { get; set; }
		public double LowestHealthPercent { get; set; }
	}

	static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	public static string Write( BotRun run, string reason )
	{
		try
		{
			FileSystem.Data.CreateDirectory( Folder );
			var baseName = $"{Folder}/bot_{run.Stamp}_v{GameBuildLabel.Display}";
			var dto = Build( run, reason );
			FileSystem.Data.WriteAllText( baseName + ".json", JsonSerializer.Serialize( dto, JsonOptions ) );
			FileSystem.Data.WriteAllText( baseName + ".md", Markdown( run, dto ) );
			return baseName + ".md";
		}
		catch ( Exception ex )
		{
			Log.Warning( $"{PlaytestBot.LogTag} report write failed: {ex.Message}" );
			return null;
		}
	}

	static ReportDto Build( BotRun run, string reason )
	{
		var hours = Math.Max( run.Elapsed / 3600.0, 1e-6 );
		var entries = run.Census.Entries
			.OrderBy( e => CategoryOrder( e.Category ) ).ThenBy( e => e.FirstSeenAt )
			.Select( e => new EntryDto
			{
				Category = e.Category,
				Type = e.Type,
				Distinct = e.Distinct,
				Encounters = e.Encounters,
				FirstSeenMinutes = Math.Round( e.FirstSeenAt / 60.0, 1 ),
				FirstBiome = e.FirstBiome,
				FirstDistanceMeters = Math.Round( e.FirstDistanceMeters, 0 ),
				EncountersPerHour = Math.Round( e.Encounters / hours, 1 ),
				DistinctByBiome = new Dictionary<string, int>( e.DistinctByBiome ),
			} ).ToList();

		var never = ExpectedFor( run )
			.Where( x => !run.Census.Entries.Any( e => e.Category == x.Category && Matches( e.Type, x.Type ) ) )
			.Select( x => $"{x.Category}: {x.Type}" ).ToList();

		var quests = new Dictionary<string, string>();
		foreach ( var quest in QuestCatalog.All )
		{
			var state = QuestTracker.GetState( quest.Id );
			var when = run.Journal.Firsts.TryGetValue( $"quest {quest.Id}", out var t ) ? $" at {t / 60.0:0.0} min" : "";
			quests[quest.Id] = state + when;
		}

		var tel = run.Telemetry;
		return new ReportDto
		{
			Schema = BotTelemetry.SchemaVersion,
			Stamp = run.Stamp,
			World = WorldSessionState.ActiveWorldName,
			StartedLocal = tel.StartedLocal,
			EndedLocal = tel.EndedLocal,
			PlaytestLogFile = tel.PlaytestLogFile,
			Build = GameBuildLabel.Display,
			WorldSeed = run.World.Seed,
			Reason = reason,
			Minutes = Math.Round( run.Elapsed / 60.0, 1 ),
			DistanceMeters = Math.Round( run.DistanceMeters, 0 ),
			Deaths = run.Journal.Deaths,
			PlaytestMode = DevToolsSettings.PlaytestMode,
			FreeBuild = BuildSettings.FreeBuild,
			MinutesInBiome = run.SecondsInBiome.ToDictionary( p => p.Key, p => Math.Round( p.Value / 60.0, 1 ) ),
			Encounters = entries,
			NeverSeen = never,
			Quests = quests,
			FirstsMinutes = run.Journal.Firsts.OrderBy( p => p.Value ).ToDictionary( p => p.Key, p => Math.Round( p.Value / 60.0, 1 ) ),
			ActivityMinutes = run.Journal.ActivitySeconds.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => Math.Round( p.Value / 60.0, 1 ) ),
			Problems = new Dictionary<string, int>( run.Journal.Problems ),
			Blocked = run.Planner.BlockedReasons.ToDictionary( p => p.Key, p => p.Value ),
			MemorySpots = run.Memory.KindCounts().ToDictionary( k => k.Kind, k => k.Spots ),
			StayIn = run.StayIn?.ToString() ?? "any",
			Jobs = run.Jobs?.Results.ToList(),
			StuckSaves = run.Stuck.SavedThisRun.ToList(),
			SpiralLoops = run.Memory.SpiralLoops,
			SpiralRadiusMeters = Math.Round( run.Memory.SpiralRadiusMeters, 0 ),
			RulesChanged = run.Rules.Changed.ToList(),
			TelemetryFile = run.Telemetry.FileName,
			FrameMsAverage = run.Telemetry.Frames == 0 ? 0 : Math.Round( run.Telemetry.FrameMsTotal / run.Telemetry.Frames, 1 ),
			FrameMsP95 = Math.Round( run.Telemetry.FrameMsPercentile( 0.95 ), 1 ),
			FrameMsWorst = Math.Round( run.Telemetry.WorstFrameMs, 0 ),
			Hitches = run.Telemetry.Hitches,
			Exhaustions = run.Telemetry.Exhaustions,
			DamageTakenBySource = run.Telemetry.DamageBySource.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => Math.Round( (double)p.Value, 0 ) ),
			Activities = run.Telemetry.Activities.Values.OrderByDescending( a => a.Seconds ).ToList(),
			DamageTakenTotal = Math.Round( tel.DamageTotal, 0 ),
			DamageTakenByKind = tel.DamageByKind.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => Math.Round( (double)p.Value, 0 ) ),
			HitsTakenBySource = tel.HitsTakenBySource.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => p.Value ),
			DeathList = tel.Deaths.ToList(),
			Downs = tel.Downs,
			Combat = tel.Combat.Values.OrderByDescending( c => c.Swings + c.Hits ).ToList(),
			BlocksBySource = tel.BlocksBySource.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => p.Value ),
			ItemsGained = tel.GainedByItem.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => p.Value ),
			ItemsGainedBySource = tel.GainedBySource.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => p.Value ),
			Crafted = tel.CraftedByRecipe.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => p.Value ),
			Built = tel.BuiltByPiece.OrderByDescending( p => p.Value ).ToDictionary( p => p.Key, p => p.Value ),
			StuckSpots = tel.StuckSpots.Take( 15 ).ToList(),
			ProblemsTotal = tel.ProblemsTotal,
			BotErrors = new Dictionary<string, int>( tel.Errors ),
			HealthAveragePercent = tel.Samples == 0 ? 100 : Math.Round( tel.HealthSum01 / tel.Samples * 100.0, 0 ),
			LowestHealthPercent = Math.Round( tel.LowestHealth01 * 100.0, 0 ),
		};
	}

	/// <summary>"Scav T2" counts as "Scav"; "Mineable rock (Stone)" as itself.</summary>
	static bool Matches( string seen, string expected ) =>
		string.Equals( seen, expected, StringComparison.OrdinalIgnoreCase )
		|| seen.StartsWith( expected + " ", StringComparison.OrdinalIgnoreCase )
		|| seen.StartsWith( expected + " (", StringComparison.OrdinalIgnoreCase );

	static int CategoryOrder( string category ) => category switch
	{
		"Animal" => 0,
		"Feral" => 1,
		"Robot" => 2,
		"Ascended" => 3,
		"Boss" => 4,
		"Camp" => 5,
		"POI" => 6,
		"Nature" => 7,
		"Resource" => 8,
		_ => 9,
	};

	static string Markdown( BotRun run, ReportDto r )
	{
		var c = CultureInfo.InvariantCulture;
		var sb = new StringBuilder();
		sb.Append( "# Playtest bot report\n\n" );
		sb.Append( $"Build {r.Build} · world {r.World} (seed {r.WorldSeed}) · {r.Minutes.ToString( "0.0", c )} min played · {r.DistanceMeters:0} m travelled · {r.Deaths} death(s) · written on {r.Reason}\n\n" );
		sb.Append( $"Started {r.StartedLocal ?? "?"}{(r.EndedLocal is null ? " (still running)" : $", ended {r.EndedLocal}")} · report schema {r.Schema}. Compare runs with `python Tools/bot_runs.py import <this folder>` (it files the run under `PlaytestRuns/bot/` in the repo).\n\n" );
		sb.Append( $"Rules: playtest mode {(r.PlaytestMode ? "on" : "off")}, free build {(r.FreeBuild ? "on (building cost nothing)" : "off (real costs)")}. " );
		sb.Append( "The bot only counts what came into its sight (within 90 m for creatures, 170 m for camps and structures, 45 m for resources, with a clear line of sight).\n\n" );
		sb.Append( r.StayIn == "any" ? "Biomes: anywhere. " : $"Biomes: kept to {r.StayIn} (what stands outside it is not counted). " );
		sb.Append( $"Search: spiral round home, {r.SpiralLoops} loop(s) finished, now at {r.SpiralRadiusMeters:0} m out.\n\n" );

		if ( r.RulesChanged is { Count: > 0 } )
			sb.Append( $"Switched for this run (put back on stop): {string.Join( ", ", r.RulesChanged )}.\n\n" );

		sb.Append( "## Game health\n\n" );
		sb.Append( $"- **Frames:** {r.FrameMsAverage.ToString( "0.0", c )} ms average, {r.FrameMsP95.ToString( "0.0", c )} ms at the 95th percentile, worst {r.FrameMsWorst:0} ms, {r.Hitches} hitch(es) of 100 ms or more.\n" );
		sb.Append( $"- **Stamina:** ran out {r.Exhaustions} time(s).\n" );
		if ( r.DamageTakenBySource is { Count: > 0 } )
			sb.Append( $"- **Damage taken:** {string.Join( ", ", r.DamageTakenBySource.Select( p => $"{p.Key} {p.Value:0}" ) )}.\n" );
		sb.Append( $"- **Health:** {r.HealthAveragePercent:0} % on average, lowest {r.LowestHealthPercent:0} %, {r.DamageTakenTotal:0} damage taken, downed {r.Downs} time(s).\n" );
		if ( r.DamageTakenByKind is { Count: > 0 } )
			sb.Append( $"- **Damage by kind:** {string.Join( ", ", r.DamageTakenByKind.Select( p => $"{p.Key} {p.Value:0}" ) )}.\n" );
		if ( r.TelemetryFile is not null )
			sb.Append( $"- **Telemetry:** {r.TelemetryFile} (a sample every 5 s, the bag every minute and every event, one JSON object a line).\n" );
		if ( r.PlaytestLogFile is not null )
			sb.Append( $"- **Playtest log:** {r.PlaytestLogFile} (the host-wide hit, kill and block log, on for the run).\n" );
		sb.Append( $"- **Problems:** {r.ProblemsTotal} in all" );
		sb.Append( r.BotErrors is { Count: > 0 } ? $"; bot errors: {string.Join( "; ", r.BotErrors.OrderByDescending( p => p.Value ).Take( 5 ).Select( p => $"{p.Key} x{p.Value}" ) )}.\n" : ", no bot errors.\n" );
		if ( r.Activities is { Count: > 0 } )
		{
			sb.Append( "\n| Activity | Started | Done | Failed | Timed out | Cut off | Minutes | Top failure reasons |\n|---|---:|---:|---:|---:|---:|---:|---|\n" );
			foreach ( var a in r.Activities )
			{
				var reasons = string.Join( "; ", a.Reasons.OrderByDescending( p => p.Value ).Take( 3 ).Select( p => $"{p.Key} x{p.Value}" ) );
				sb.Append( $"| {a.Kind} | {a.Started} | {a.Done} | {a.Failed} | {a.TimedOut} | {a.CutOff} | {(a.Seconds / 60.0).ToString( "0.0", c )} | {reasons} |\n" );
			}
		}
		sb.Append( '\n' );

		if ( r.Jobs is { Count: > 0 } )
		{
			var passed = r.Jobs.Count( j => j.Status == "passed" );
			sb.Append( $"## Jobs, one at a time ({passed} of {r.Jobs.Count} passed)\n\n" );
			sb.Append( "| Job | Result | Minutes | From - to (min) | Deaths | Damage taken | Kills | Lowest health | Problems | Detail | Save |\n|---|---|---:|---|---:|---:|---:|---:|---:|---|---|\n" );
			foreach ( var j in r.Jobs )
				sb.Append( $"| {j.Id}: {j.Label} | {j.Status} | {j.Minutes.ToString( "0.0", c )} | {j.StartMinutes.ToString( "0.0", c )} - {j.EndMinutes.ToString( "0.0", c )} | {j.Deaths} | {j.DamageTaken:0} | {j.Kills} | {j.LowestHealthPercent:0} % | {j.Problems} | {j.Detail} | {j.SaveFile ?? ""} |\n" );
			if ( run.Jobs?.Current is { } now )
				sb.Append( $"| {now.Id}: {now.Label} | running | | | | | | | | | |\n" );
			sb.Append( '\n' );
		}

		if ( r.DeathList is { Count: > 0 } )
		{
			sb.Append( $"## Deaths ({r.DeathList.Count})\n\n" );
			sb.Append( "| At (min) | Killed by | Kind | Damage in last 15 s | Doing | Job | Biome | Where (m) | Alive (min) | Held | Hits before it |\n|---:|---|---|---:|---|---|---|---|---:|---|---|\n" );
			foreach ( var d in r.DeathList )
				sb.Append( $"| {d.Minutes.ToString( "0.0", c )} | {d.Cause}{(d.WasDowned ? " (downed first)" : "")} | {d.DamageKind ?? d.CauseKind} | {d.DamageLast15s:0} | {d.Activity} | {d.Job ?? ""} | {d.Biome} | {d.X:0}, {d.Y:0}, {d.Z:0} | {d.AliveMinutes.ToString( "0.0", c )} | {d.Held} | {string.Join( "; ", d.RecentHits.TakeLast( 4 ) )} |\n" );
			var byCause = r.DeathList.GroupBy( d => d.Cause ).OrderByDescending( g => g.Count() ).Select( g => $"{g.Key} {g.Count()}" );
			sb.Append( $"\nBy cause: {string.Join( ", ", byCause )}.\n\n" );
		}

		if ( r.Combat is { Count: > 0 } )
		{
			sb.Append( "## Combat (the bot's own swings)\n\n" );
			sb.Append( "| Target | Swings | Hits | Hit rate | Damage dealt | Kills | Seconds per kill | Hits per kill | Swings blocked |\n|---|---:|---:|---:|---:|---:|---:|---:|---:|\n" );
			foreach ( var k in r.Combat )
			{
				var rate = k.Swings > 0 ? $"{Math.Min( 100.0, k.Hits * 100.0 / k.Swings ):0} %" : "";
				var perKill = k.Kills > 0 ? (k.KillSecondsTotal / k.Kills).ToString( "0.0", c ) : "";
				var hitsPerKill = k.Kills > 0 ? ((double)k.HitsOnKilled / k.Kills).ToString( "0.0", c ) : "";
				sb.Append( $"| {k.Target} | {k.Swings} | {k.Hits} | {rate} | {k.Damage:0} | {k.Kills} | {perKill} | {hitsPerKill} | {k.SwingsBlocked} |\n" );
			}
			if ( r.BlocksBySource is { Count: > 0 } )
				sb.Append( $"\nBlows its guard stopped: {string.Join( ", ", r.BlocksBySource.Select( p => $"{p.Key} {p.Value}" ) )}.\n" );
			if ( r.HitsTakenBySource is { Count: > 0 } )
				sb.Append( $"\nHits taken: {string.Join( ", ", r.HitsTakenBySource.Select( p => $"{p.Key} {p.Value}" ) )}.\n" );
			sb.Append( '\n' );
		}

		if ( r.ItemsGained is { Count: > 0 } || r.Crafted is { Count: > 0 } || r.Built is { Count: > 0 } )
		{
			sb.Append( "## Items\n\n" );
			if ( r.ItemsGained is { Count: > 0 } )
				sb.Append( $"- **Gained:** {string.Join( ", ", r.ItemsGained.Select( p => $"{p.Key} {p.Value}" ) )}.\n" );
			if ( r.ItemsGainedBySource is { Count: > 0 } )
				sb.Append( $"- **Gained by way:** {string.Join( ", ", r.ItemsGainedBySource.Select( p => $"{p.Key} {p.Value}" ) )}.\n" );
			if ( r.Crafted is { Count: > 0 } )
				sb.Append( $"- **Crafted:** {string.Join( ", ", r.Crafted.Select( p => $"{p.Key} {p.Value}" ) )}.\n" );
			if ( r.Built is { Count: > 0 } )
				sb.Append( $"- **Built:** {string.Join( ", ", r.Built.Select( p => $"{p.Key} {p.Value}" ) )}.\n" );
			sb.Append( '\n' );
		}

		if ( r.StuckSpots is { Count: > 0 } )
		{
			sb.Append( "## Where it got stuck (10 m squares, most first)\n\n" );
			foreach ( var spot in r.StuckSpots )
				sb.Append( $"- {spot.X:0}, {spot.Y:0} m: {spot.Count} time(s), last {spot.LastDetail}\n" );
			sb.Append( '\n' );
		}

		if ( r.StuckSaves is { Count: > 0 } )
		{
			sb.Append( "## Saved when stuck\n\n" );
			sb.Append( "Load the save on the main menu's Load page, then run bot_resume: it picks the home back up and tries these again.\n\n" );
			foreach ( var e in r.StuckSaves )
				sb.Append( $"- {e.RunMinutes.ToString( "0.0", c )} min · {e.Job}: {e.Reason} · world {e.World} · {e.SaveFile}\n" );
			sb.Append( '\n' );
		}

		if ( r.MinutesInBiome.Count > 0 )
		{
			sb.Append( "Time per biome: " );
			sb.Append( string.Join( ", ", r.MinutesInBiome.OrderByDescending( p => p.Value ).Select( p => $"{p.Key} {p.Value.ToString( "0.0", c )} min" ) ) );
			sb.Append( "\n\n" );
		}

		sb.Append( "## What it saw\n\n" );
		sb.Append( "Distinct = different individuals or places. Encounters = a new one, or one seen again after a minute out of sight.\n\n" );
		sb.Append( "| Category | Type | Distinct | Encounters | Per hour | First seen | First biome | Biomes |\n" );
		sb.Append( "|---|---|---:|---:|---:|---:|---|---|\n" );
		foreach ( var e in r.Encounters )
		{
			var biomes = string.Join( ", ", e.DistinctByBiome.OrderByDescending( p => p.Value ).Select( p => $"{p.Key} {p.Value}" ) );
			sb.Append( $"| {e.Category} | {e.Type} | {e.Distinct} | {e.Encounters} | {e.EncountersPerHour.ToString( "0.0", c )} | {e.FirstSeenMinutes.ToString( "0.0", c )} min | {e.FirstBiome} | {biomes} |\n" );
		}

		if ( r.NeverSeen.Count > 0 )
		{
			sb.Append( "\nNot seen yet: " ).Append( string.Join( ", ", r.NeverSeen ) ).Append( ".\n" );
		}

		sb.Append( "\n## Quests\n\n" );
		foreach ( var (id, state) in r.Quests )
			sb.Append( $"- {id}: {state}\n" );

		if ( r.Blocked.Count > 0 )
		{
			sb.Append( "\n## What held it up\n\n" );
			foreach ( var (key, why) in r.Blocked )
				sb.Append( $"- {key}: {why}\n" );
		}

		sb.Append( "\n## Firsts\n\n" );
		foreach ( var (what, minutes) in r.FirstsMinutes )
			sb.Append( $"- {minutes.ToString( "0.0", c )} min: {what}\n" );

		sb.Append( "\n## Time spent\n\n" );
		foreach ( var (group, minutes) in r.ActivityMinutes )
			sb.Append( $"- {group}: {minutes.ToString( "0.0", c )} min\n" );

		if ( r.Problems.Count > 0 )
		{
			sb.Append( "\n## Problems\n\n" );
			foreach ( var (kind, n) in r.Problems.OrderByDescending( p => p.Value ) )
				sb.Append( $"- {kind}: {n}\n" );
		}

		sb.Append( "\n## What it remembers\n\n" );
		sb.Append( string.Join( ", ", r.MemorySpots.Select( p => $"{p.Key} {p.Value}" ) ) ).Append( '\n' );

		sb.Append( "\n## Last events\n\n" );
		foreach ( var line in run.Journal.Lines.Skip( Math.Max( 0, run.Journal.Lines.Count - 80 ) ) )
			sb.Append( $"- {(line.At / 60.0).ToString( "0.0", c )} min · {line.Kind}: {line.Text}\n" );

		return sb.ToString();
	}
}
