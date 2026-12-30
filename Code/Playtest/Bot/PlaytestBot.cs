#nullable disable
using System;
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

		_run = new BotRun( scene, vitals.GameObject );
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
