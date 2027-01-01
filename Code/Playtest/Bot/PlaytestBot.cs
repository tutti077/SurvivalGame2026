#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// The playtest bot (Mark 2026-12-30: "a bot that plays our game and gives us data on how frequently it finds given things ...
/// it should do all the quests and actually live at home and use the skiff ... gather resources, work its way up to the armor,
/// the whole 9"; then "It should have to search for them too ... as it finds them it takes mental note on where to look ... and
/// can go back there later").
/// <para>
/// It plays the LOCAL pawn on the host (or offline) the way a person does: keys through <see cref="GameInput.Simulate"/> /
/// <see cref="GameInput.SimulateHeld"/>, the mouse as <c>PlayerController.EyeAngles</c>, E on whatever the interaction
/// component has under the reticule. A step that a person does in a menu calls what the menu calls (crafting, the map pin, a
/// quick move between grids). It only knows what it has seen: <see cref="BotSenses"/> looks around (sight radius + line of sight),
/// writes the encounter census for the report (<see cref="BotCensus"/>) and the bot's own memory of where things are
/// (<see cref="BotMemory"/>), which the planner (<see cref="BotPlanner"/>) routes back to. It never reads spawn tables or world plans
/// to find things.
/// </para>
/// <para>
/// <c>bot_start</c> / <c>bot_stop</c> / <c>bot_status</c> / <c>bot_report</c> / <c>bot_memory</c>, and two buttons on the Dev tools
/// page. The report goes to <c>FileSystem.Data/2Tgames/playtest/bot/</c> as a Markdown summary and a JSON file, every
/// <see cref="BotRun.ReportIntervalSeconds"/> and when the bot stops. Play it on the test character (<c>test_character 1</c>), with
/// playtest mode on so building costs are real; the report header says which rules it ran under.
/// </para>
/// </summary>
public static class PlaytestBot
{
	public const string LogTag = "[Bot]";

	static BotRun _run;

	public static bool Running => _run is not null;

	/// <summary>Last report path written (this session), for the Dev tools label.</summary>
	public static string LastReportPath { get; internal set; }

	/// <summary>One line on what the bot is doing, for <c>bot_status</c> and the Dev tools label.</summary>
	public static string StatusLine => _run is null ? "off" : _run.StatusLine();

	static bool IsHostContext => !Networking.IsActive || Networking.IsHost;

	[ConCmd( "bot_start" )]
	public static void ConCmdStart() => Start();

	[ConCmd( "bot_stop" )]
	public static void ConCmdStop() => Stop();

	[ConCmd( "bot_status" )]
	public static void ConCmdStatus() => Log.Info( $"{LogTag} {StatusLine}" );

	[ConCmd( "bot_report" )]
	public static void ConCmdReport()
	{
		if ( _run is null )
		{
			Log.Warning( $"{LogTag} not running (bot_start first)." );
			return;
		}

		_run.WriteReport( "manual" );
	}

	/// <summary>The biome a new run keeps to (Mark 2026-12-30: "For now make them stay only in the clover hills biome"); null = anywhere.</summary>
	public static TerrainPreviewBiomeId? StayBiome { get; private set; } = TerrainPreviewBiomeId.CloverHills;

	/// <summary>Usage: <c>bot_biome [CloverHills | any]</c> — the biome the bot keeps to (CloverHills by default); no argument prints it.</summary>
	[ConCmd( "bot_biome" )]
	public static void ConCmdBiome( string biome = "" )
	{
		if ( !string.IsNullOrWhiteSpace( biome ) )
		{
			if ( string.Equals( biome, "any", StringComparison.OrdinalIgnoreCase ) )
				StayBiome = null;
			else if ( Enum.TryParse<TerrainPreviewBiomeId>( biome, true, out var b ) && b is not TerrainPreviewBiomeId.None and not TerrainPreviewBiomeId.Water )
				StayBiome = b;
			else
			{
				Log.Warning( $"{LogTag} unknown biome '{biome}': use a biome name such as CloverHills, or any." );
				return;
			}

			if ( _run is not null )
				_run.StayIn = StayBiome;
		}

		Log.Info( $"{LogTag} keeps to: {StayBiome?.ToString() ?? "any biome"}" );
	}

	/// <summary>
	/// Usage: <c>bot_jobs [job,job,...]</c> — tests the jobs one at a time (all of them, in order, with no argument):
	/// wood, stone, fiber, club, hammer, hut, fire, bed, hunt, rack, leather, armor, grapple, pin, sleep, skiff, ride, explore.
	/// Each passes or is stuck past its time limit; a stuck one saves the world and the player (a manual save) and the list moves on.
	/// </summary>
	[ConCmd( "bot_jobs" )]
	public static void ConCmdJobs( string jobs = "" )
	{
		var ids = string.IsNullOrWhiteSpace( jobs )
			? BotProgress.JobOrder
			: jobs.Split( new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries ).Select( j => j.Trim().ToLowerInvariant() ).ToArray();
		StartJobs( ids, null );
	}

	/// <summary>Usage: <c>bot_job &lt;job&gt;</c> — one job by itself (see <c>bot_jobs</c> for the names).</summary>
	[ConCmd( "bot_job" )]
	public static void ConCmdJob( string job )
	{
		if ( string.IsNullOrWhiteSpace( job ) )
		{
			Log.Info( $"{LogTag} jobs: {string.Join( ", ", BotProgress.JobOrder )}" );
			return;
		}

		StartJobs( new[] { job.Trim().ToLowerInvariant() }, null );
	}

	/// <summary>
	/// Usage: <c>bot_resume</c> — after loading a save the bot wrote when it was stuck: picks its home back up and tries every
	/// stuck job of this world again, then marks the ones that pass as resolved in <c>stuck_&lt;world&gt;.json</c>.
	/// </summary>
	[ConCmd( "bot_resume" )]
	public static void ConCmdResume()
	{
		var world = WorldSessionState.ActiveWorldName;
		var open = BotStuck.Open( world );
		if ( open.Count == 0 )
		{
			Log.Info( $"{LogTag} nothing stuck in world '{world}' ({BotStuck.PathFor( world )})." );
			return;
		}

		var ids = open.Select( e => e.Job ).Distinct().ToArray();
		Log.Info( $"{LogTag} resuming {ids.Length} stuck job(s) in '{world}': {string.Join( ", ", ids )}" );
		StartJobs( ids, open[^1] );
	}

	static void StartJobs( IReadOnlyList<string> ids, BotStuck.Entry resumeFrom )
	{
		var list = new List<BotJob>();
		foreach ( var id in ids )
		{
			var job = BotProgress.Job( id );
			if ( job is null )
				Log.Warning( $"{LogTag} no job named '{id}' (jobs: {string.Join( ", ", BotProgress.JobOrder )})" );
			else
				list.Add( job );
		}

		if ( list.Count == 0 )
			return;

		if ( _run is not null )
		{
			Log.Info( $"{LogTag} stopping the running bot to start the job list." );
			Stop();
		}

		Start();
		if ( _run is null )
			return;

		if ( resumeFrom is not null )
			_run.Planner.Progress.AdoptHome( resumeFrom );
		_run.Jobs = new BotJobRunner( _run, list ) { Resuming = resumeFrom is not null };
		Log.Info( $"{LogTag} job list: {string.Join( ", ", list.Select( j => j.Id ) )}" );
	}

	/// <summary>
	/// Usage: <c>bot_fresh</c>, at the main menu with the test character on — a brand-new test character for the next run
	/// (fourth run, 2026-12-31: the test character kept its worn-out club and axe and its finished quests from the run before,
	/// and moving its files by hand left the quests finished, because they are also held in memory). Every file of the test
	/// character's folder moves to <c>players/test_&lt;id&gt;_archive_&lt;stamp&gt;/</c> (nothing is deleted for good), then the quests
	/// and the learnt recipes are wiped in memory too. Refused for the real character and inside a world.
	/// </summary>
	[ConCmd( "bot_fresh" )]
	public static void ConCmdFresh()
	{
		if ( !TestCharacter.On )
		{
			Log.Warning( $"{LogTag} bot_fresh only resets the test character: run test_character 1 first." );
			return;
		}

		if ( _run is not null || (Sandbox.Game.ActiveScene is { IsValid: true } scene && scene.GetAllComponents<WorldPlayerSpawn>().Any()) )
		{
			Log.Warning( $"{LogTag} bot_fresh runs at the main menu: quit the world first." );
			return;
		}

		var folder = QuestSaveStore.GetPlayerFolder( CharacterRoster.LocalKey );
		var name = folder[(folder.LastIndexOf( '/' ) + 1)..];
		if ( !name.StartsWith( TestCharacter.FolderPrefix, StringComparison.Ordinal ) )
		{
			Log.Warning( $"{LogTag} bot_fresh: '{folder}' is not a test character's folder, nothing changed." );
			return;
		}

		var archive = $"{folder}_archive_{DateTime.Now:yyyyMMdd_HHmmss}";
		var moved = 0;
		try
		{
			if ( FileSystem.Data.DirectoryExists( folder ) )
			{
				FileSystem.Data.CreateDirectory( archive );
				foreach ( var file in FileSystem.Data.FindFile( folder, "*" ).ToList() )
				{
					var fileName = file.Replace( '\\', '/' );
					fileName = fileName[(fileName.LastIndexOf( '/' ) + 1)..];
					var from = $"{folder}/{fileName}";
					FileSystem.Data.WriteAllText( $"{archive}/{fileName}", FileSystem.Data.ReadAllText( from ) );
					FileSystem.Data.DeleteFile( from );
					moved++;
				}
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"{LogTag} bot_fresh stopped after {moved} file(s): {ex.Message}" );
			return;
		}

		QuestTracker.ResetAll();
		RecipeKnowledge.ResetAll();
		Log.Info( $"{LogTag} fresh test character: {moved} file(s) moved to {archive}, quests and recipes wiped. Start a new world, then bot_jobs." );
	}

	/// <summary>Usage: <c>bot_memory [kind filter]</c> — what the bot remembers and where.</summary>
	[ConCmd( "bot_memory" )]
	public static void ConCmdMemory( string filter = null )
	{
		if ( _run is null )
		{
			Log.Warning( $"{LogTag} not running." );
			return;
		}

		foreach ( var line in _run.Memory.Describe( filter ) )
			Log.Info( $"{LogTag} {line}" );
	}

	public static void Toggle()
	{
		if ( Running )
			Stop();
		else
			Start();
	}

	public static void Start()
	{
		if ( !IsHostContext )
		{
			Log.Warning( $"{LogTag} the bot plays the host's own pawn: start it on the host (or offline)." );
			return;
		}

		if ( _run is not null )
		{
			Log.Info( $"{LogTag} already running: {StatusLine}" );
			return;
		}

		var scene = Sandbox.Game.ActiveScene;
		var vitals = DevPlayerControls.FindLocal();
		if ( scene is null || !scene.IsValid() || vitals is null )
		{
			Log.Warning( $"{LogTag} no local pawn yet: start it once you are in a world." );
			return;
		}

		_run = new BotRun( scene, vitals.GameObject ) { StayIn = StayBiome };
		_run.Telemetry.Open( _run.Stamp );
		_run.Rules.Apply( _run.Body );
		// The host-wide playtest log too (hits, kills, blocks, guard misses with the attacker's pools), unless it is already on.
		if ( !PlaytestLog.Enabled )
		{
			PlaytestLog.Start();
			_run.StartedPlaytestLog = PlaytestLog.Enabled;
		}
		_run.Telemetry.PlaytestLogFile = PlaytestLog.Enabled ? PlaytestLog.CurrentFilePath : null;
		_run.Telemetry.Header();
		BotTap.Active = _run;
		_run.Journal.Note( "start", _run.Rules.Changed.Count == 0
			? "rules: already as released (playtest mode on, no dev conveniences)"
			: $"rules set for the run: {string.Join( ", ", _run.Rules.Changed )} (put back on stop)" );
		Log.Info( $"{LogTag} started on {vitals.GameObject.Name}. Report folder: {BotReport.Folder}" );
	}

	public static void Stop()
	{
		if ( _run is null )
			return;

		var run = _run;
		_run = null;
		run.Shutdown();
		Log.Info( $"{LogTag} stopped." );
	}

	/// <summary>Writes the report now (Dev tools button).</summary>
	public static void WriteReportNow()
	{
		if ( _run is null )
		{
			Log.Warning( $"{LogTag} not running (bot_start first)." );
			return;
		}

		_run.WriteReport( "manual" );
	}

	internal static void Tick( Scene scene )
	{
		var run = _run;
		if ( run is null )
			return;

		if ( scene is null || !ReferenceEquals( scene, run.Scene ) || !run.Body.IsAlive )
		{
			// The world closed (back to the menu) or the pawn went away: keep the data, end the run.
			_run = null;
			run.Shutdown();
			Log.Info( $"{LogTag} stopped: the world or the pawn went away." );
			return;
		}

		try
		{
			run.Tick();
		}
		catch ( Exception ex )
		{
			run.Errors++;
			run.Telemetry.Error( ex );
			run.Journal.Problem( "error", ex.Message );
			if ( run.Errors <= 3 )
				Log.Warning( $"{LogTag} tick error: {ex.Message}\n{ex.StackTrace}" );
			run.Motor.StopAll();

			// A fault that repeats every frame would only spam: stop, keep the data.
			if ( run.Errors >= 200 )
			{
				_run = null;
				run.Shutdown();
				Log.Warning( $"{LogTag} stopped after {run.Errors} errors (first ones above)." );
			}
		}
	}
}

/// <summary>Ticks <see cref="PlaytestBot"/> once a frame after every component updated; its keys and look land next frame.</summary>
public sealed class PlaytestBotSystem : GameObjectSystem
{
	public PlaytestBotSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 10, Tick, "PlaytestBot" );
	}

	void Tick()
	{
		if ( Scene is null || Scene.IsEditor || !PlaytestBot.Running )
			return;

		PlaytestBot.Tick( Scene );
	}
}
