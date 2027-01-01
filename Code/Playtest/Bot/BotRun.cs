#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Sandbox;

namespace Survival;

/// <summary>The components of the pawn the bot plays, looked up once and again whenever one goes missing.</summary>
sealed class BotBody
{
	public GameObject Pawn { get; private set; }
	public PlayerController Controller { get; private set; }
	public PlayerVitals Vitals { get; private set; }
	public PlayerMovement Movement { get; private set; }
	public PlayerInventory Inventory { get; private set; }
	public PlayerHotbar Hotbar { get; private set; }
	public PlayerEquipment Equipment { get; private set; }
	public PlayerInventoryInteraction Interaction { get; private set; }
	public PlayerHandHarvest Harvest { get; private set; }
	public PlayerQuests Quests { get; private set; }
	public PlayerGameMenuController Menu { get; private set; }

	public BotBody( GameObject pawn )
	{
		Pawn = pawn;
		Resolve();
	}

	public bool IsAlive => Pawn is not null && Pawn.IsValid() && Controller is not null && Controller.IsValid();

	public void Resolve()
	{
		if ( Pawn is null || !Pawn.IsValid() )
			return;

		Controller = Pawn.Components.Get<PlayerController>();
		Vitals = Pawn.Components.Get<PlayerVitals>();
		Movement = Pawn.Components.Get<PlayerMovement>();
		Inventory = Pawn.Components.Get<PlayerInventory>();
		Hotbar = Pawn.Components.Get<PlayerHotbar>();
		Equipment = Pawn.Components.Get<PlayerEquipment>();
		Interaction = Pawn.Components.Get<PlayerInventoryInteraction>();
		Harvest = Pawn.Components.Get<PlayerHandHarvest>( FindMode.EverythingInSelfAndDescendants );
		Quests = Pawn.Components.Get<PlayerQuests>();
		Menu = Pawn.Components.Get<PlayerGameMenuController>( FindMode.EverythingInSelfAndDescendants );
	}

	public Vector3 Position => Pawn.WorldPosition;

	public Vector3 Eye => Controller is not null ? Controller.EyePosition : Pawn.WorldPosition + Vector3.Up * 64f;

	public int Count( string resourceId ) => Inventory is null ? 0 : Inventory.CountResource( resourceId );

	public float Health01 => Vitals is null || Vitals.CurrentHealthMax <= 0f ? 1f : Vitals.CurrentHealth / Vitals.CurrentHealthMax;

	public bool MenuOpen => Menu is not null && Menu.IsMenuOpen;

	public bool IsSeated => Movement is not null && Movement.IsSeated;

	public bool InBed => Movement is not null && Movement.IsInBed;

	public bool InPod => Movement is not null && Movement.PodLocked;

	public bool Downed => Vitals is not null && Vitals.IsDowned;

	PlayerScreenHud _hud;

	/// <summary>The death screen is open (its Respawn button / E brings the pawn back).</summary>
	public bool DeathScreenUp
	{
		get
		{
			if ( _hud is null || !_hud.IsValid() )
				_hud = Pawn?.Components.Get<PlayerScreenHud>( FindMode.EverythingInSelfAndDescendants )
				       ?? Pawn?.Scene?.GetAllComponents<PlayerScreenHud>().FirstOrDefault();

			return _hud is not null && _hud.IsValid() && _hud.DeathScreenOpen;
		}
	}
}

/// <summary>One bot session: the pawn, its motor, senses, memory, census, planner and journal.</summary>
sealed class BotRun
{
	/// <summary>Seconds between automatic report writes.</summary>
	public const double ReportIntervalSeconds = 300.0;

	/// <summary>Seconds between biome samples at the bot's own position.</summary>
	const double BiomeSampleSeconds = 1.0;

	public Scene Scene { get; }
	public BotBody Body { get; }
	public BotMotor Motor { get; }
	public BotMemory Memory { get; }
	public BotCensus Census { get; }
	public BotSenses Senses { get; }
	public BotPlanner Planner { get; }
	public BotJournal Journal { get; }
	public BotWorld World { get; }

	/// <summary>The job list being tested (<c>bot_jobs</c> / <c>bot_resume</c>); null on the full quest run.</summary>
	public BotJobRunner Jobs { get; set; }

	/// <summary>Saves the world when the bot is stuck, and lists the saves for <c>bot_resume</c>.</summary>
	public BotStuck Stuck { get; }

	/// <summary>The release rules for the run (playtest mode, no god mode ...), put back on stop.</summary>
	public BotRules Rules { get; } = new();

	/// <summary>Samples and events for finding what is broken (the telemetry .jsonl beside the report).</summary>
	public BotTelemetry Telemetry { get; }

	/// <summary>The bot turned the playtest log on for this run (and turns it off again on stop).</summary>
	public bool StartedPlaytestLog { get; set; }

	/// <summary>The one biome the bot keeps to (Mark 2026-12-30: "For now make them stay only in the clover hills biome"); null = anywhere.</summary>
	public TerrainPreviewBiomeId? StayIn
	{
		get => World.StayIn;
		set => World.StayIn = value;
	}

	public double StartedAt { get; }
	public string Stamp { get; }

	public double Now => RealTime.GlobalNow;
	public double Elapsed => Now - StartedAt;

	/// <summary>The biome the bot is standing in (sampled once a second).</summary>
	public TerrainPreviewBiomeId CurrentBiome { get; private set; } = TerrainPreviewBiomeId.None;

	/// <summary>Seconds the bot spent in each biome (for per-hour rates in the report).</summary>
	public Dictionary<string, double> SecondsInBiome { get; } = new();

	/// <summary>Exceptions caught in the tick (the bot stops past 200).</summary>
	public int Errors { get; set; }

	/// <summary>Meters walked / ridden, horizontal.</summary>
	public double DistanceMeters { get; private set; }

	double _nextBiomeSampleAt;
	double _nextReportAt;
	double _lastTickAt;
	Vector3 _lastPos;

	public BotRun( Scene scene, GameObject pawn )
	{
		Scene = scene;
		Body = new BotBody( pawn );
		World = new BotWorld( scene );
		Journal = new BotJournal( this );
		Memory = new BotMemory( this );
		Census = new BotCensus( this );
		Motor = new BotMotor( this );
		Senses = new BotSenses( this );
		Planner = new BotPlanner( this );
		Stuck = new BotStuck( this );
		Telemetry = new BotTelemetry( this );
		StartedAt = Now;
		Stamp = DateTime.Now.ToString( "yyyyMMdd_HHmmss" );
		_lastTickAt = Now;
		_lastPos = Body.Position;
		_nextReportAt = Now + ReportIntervalSeconds;
		Journal.Note( "start", $"build {GameBuildLabel.Display}, playtest mode {(DevToolsSettings.PlaytestMode ? "on" : "off")}, free build {(BuildSettings.FreeBuild ? "on" : "off")}" );
	}

	public void Tick()
	{
		var now = Now;
		var realDt = (float)Math.Max( 0.0, now - _lastTickAt );
		var dt = Math.Clamp( realDt, 0f, 0.25f );
		_lastTickAt = now;
		Telemetry.Tick( now, realDt );

		if ( Body.Controller is null || !Body.Controller.IsValid() || Body.Inventory is null )
			Body.Resolve();

		var pos = Body.Position;
		var step = (pos - _lastPos).WithZ( 0f ).Length;
		// A respawn or a teleport is not distance travelled.
		if ( step < TerrainWorldUnits.MetersToEngine( 30f ) )
			DistanceMeters += TerrainWorldUnits.EngineToMeters( step );
		_lastPos = pos;

		if ( now >= _nextBiomeSampleAt )
		{
			_nextBiomeSampleAt = now + BiomeSampleSeconds;
			var biome = World.BiomeAt( pos );
			if ( biome != TerrainPreviewBiomeId.None )
			{
				if ( biome != CurrentBiome )
					Journal.Note( "biome", $"entered {biome}" );
				CurrentBiome = biome;
			}
		}

		if ( CurrentBiome != TerrainPreviewBiomeId.None )
		{
			var key = CurrentBiome.ToString();
			SecondsInBiome[key] = SecondsInBiome.GetValueOrDefault( key ) + dt;
		}

		Senses.Tick( now );
		Planner.Tick( now, dt );
		Motor.Tick( dt );
		Journal.Tick( now );

		if ( now >= _nextReportAt )
		{
			_nextReportAt = now + ReportIntervalSeconds;
			WriteReport( "auto" );
		}
	}

	public string StatusLine()
	{
		var mins = Elapsed / 60.0;
		var jobs = Jobs is null ? "" : $"{Jobs.StatusLine} · ";
		return $"running {mins:0.0} min · {jobs}{Planner.CurrentLabel} · biome {CurrentBiome} · seen {Census.DistinctTotal} things · remembers {Memory.SpotCount} spots · walked {DistanceMeters:0} m";
	}

	/// <summary>This run's own report, once the first one is written (null before: <see cref="PlaytestBot.LastReportPath"/> may still be the last run's).</summary>
	public string ReportPath { get; private set; }

	public void WriteReport( string reason )
	{
		var path = BotReport.Write( this, reason );
		if ( !string.IsNullOrEmpty( path ) )
		{
			ReportPath = path;
			PlaytestBot.LastReportPath = path;
			Log.Info( $"{PlaytestBot.LogTag} report ({reason}) → {path}" );
		}
	}

	public void Shutdown()
	{
		if ( ReferenceEquals( BotTap.Active, this ) )
			BotTap.Active = null;
		Motor.StopAll();
		Journal.Note( "stop", StatusLine() );
		if ( Jobs is { Resuming: true, Finished: false } )
			BotStuck.MarkResolved( WorldSessionState.ActiveWorldName, Jobs.Results.Where( r => r.Status == "passed" ).Select( r => r.Id ) );
		Telemetry.Ended();
		WriteReport( "stop" );
		Telemetry.Flush();
		if ( StartedPlaytestLog && PlaytestLog.Enabled )
			PlaytestLog.Stop();
		Journal.Detach();
		Rules.Restore( Body );
	}
}

/// <summary>World lookups the bot is allowed: the ground and water under a point (what a player sees), never spawn plans.</summary>
sealed class BotWorld
{
	readonly Scene _scene;
	TerrainWorldManager _manager;
	TerrainPreviewSettings _settings;
	bool _searched;

	public BotWorld( Scene scene ) => _scene = scene;

	public TerrainPreviewBiomeId? StayIn { get; set; }

	readonly Dictionary<(int, int), TerrainPreviewBiomeId> _biomeCells = new();

	/// <summary><see cref="BiomeAt"/> on a 16 m grid, cached: memory and the spiral ask it for thousands of points.</summary>
	public TerrainPreviewBiomeId BiomeAtCached( Vector3 enginePos )
	{
		var m = TerrainWorldUnits.EngineToMeters( enginePos );
		var cell = ((int)MathF.Floor( m.x / 16f ), (int)MathF.Floor( m.y / 16f ));
		if ( _biomeCells.TryGetValue( cell, out var biome ) )
			return biome;
		biome = BiomeAt( enginePos );
		if ( _biomeCells.Count > 200000 )
			_biomeCells.Clear();
		_biomeCells[cell] = biome;
		return biome;
	}

	/// <summary>Inside the biome the bot keeps to (water and unknown ground count as inside: rivers and lakes run through it).</summary>
	public bool InStayBiome( Vector3 enginePos )
	{
		if ( StayIn is not { } stay )
			return true;
		var biome = BiomeAtCached( enginePos );
		return biome == stay || biome is TerrainPreviewBiomeId.None or TerrainPreviewBiomeId.Water;
	}

	/// <summary>Dry land inside the kept biome (a spiral or explore point must be that, not a lake in the middle of it).</summary>
	public bool OnStayLand( Vector3 enginePos )
	{
		if ( StayIn is not { } stay )
			return IsWalkable( enginePos );
		return BiomeAtCached( enginePos ) == stay && IsWalkable( enginePos );
	}

	public TerrainWorldManager Manager
	{
		get
		{
			if ( _manager is not null && _manager.IsValid() )
				return _manager;

			if ( _searched && _manager is null )
				return null;

			_searched = true;
			_manager = _scene?.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
			return _manager;
		}
	}

	public int Seed => Manager?.WorldSeed ?? 0;

	TerrainPreviewSettings Settings
	{
		get
		{
			if ( _settings is not null )
				return _settings;

			var manager = Manager;
			if ( manager is null || !manager.IsValid() )
				return null;

			_settings = manager.BuildGenerationSettings();
			return _settings;
		}
	}

	bool TrySample( Vector3 enginePos, out TerrainPreviewSample sample, out float xM, out float yM )
	{
		sample = default;
		xM = TerrainWorldUnits.EngineToMeters( enginePos.x );
		yM = TerrainWorldUnits.EngineToMeters( enginePos.y );
		var settings = Settings;
		if ( settings is null )
			return false;

		var backend = TerrainPreviewBackendRegistry.Active;
		sample = backend is not null ? backend.Sample( settings, xM, yM ) : TerrainPreviewPipeline.Sample( settings, xM, yM );
		return true;
	}

	/// <summary>The biome under a point, the same way the quest biome poll reads it (Water over shore-coloured water).</summary>
	public TerrainPreviewBiomeId BiomeAt( Vector3 enginePos )
	{
		if ( !TrySample( enginePos, out var sample, out var xM, out var yM ) || !sample.IsInsideWorld )
			return TerrainPreviewBiomeId.None;

		var settings = Settings;
		if ( TerrainShorelineDisplay.IsDisplayWaterColor( settings, xM, yM ) )
			return TerrainPreviewBiomeId.Water;

		return TerrainPreviewBiomeResolver.ResolveLandOverlay( settings, sample, xM, yM ).BiomeId;
	}

	/// <summary>Dry land a pawn can walk on at this point (inside the world, on land, not shore water).</summary>
	public bool IsWalkable( Vector3 enginePos )
	{
		if ( !TrySample( enginePos, out var sample, out var xM, out var yM ) )
			return true;

		if ( !sample.IsInsideWorld || !sample.IsOnLand )
			return false;

		return !TerrainShorelineDisplay.IsDisplayWaterColor( Settings, xM, yM );
	}

	public bool IsInsideWorld( Vector3 enginePos ) => !TrySample( enginePos, out var sample, out _, out _ ) || sample.IsInsideWorld;

	/// <summary>Ground height (engine units) under a point; <paramref name="fallbackZ"/> when there is no terrain sample.</summary>
	public float GroundZ( Vector3 enginePos, float fallbackZ )
	{
		if ( !TrySample( enginePos, out var sample, out _, out _ ) || !sample.IsInsideWorld )
			return fallbackZ;

		return TerrainWorldUnits.MetersToEngine( sample.HeightMeters );
	}

	/// <summary>The ground under a point as the world has it now (a trace down, past players and triggers), the terrain sample when nothing is hit.</summary>
	public float TraceGroundZ( Vector3 enginePos, GameObject ignore, float upUnits = 400f )
	{
		var from = enginePos.WithZ( enginePos.z + upUnits );
		var tr = _scene.Trace.Ray( from, enginePos.WithZ( enginePos.z - 800f ) )
			.IgnoreGameObjectHierarchy( ignore )
			.WithoutTags( "player", "trigger" )
			.Run();
		return tr.Hit ? tr.HitPosition.z : GroundZ( enginePos, enginePos.z );
	}

	/// <summary>
	/// The terrain (or rock / tree) height under a point, looking through build pieces and blueprints: where a new piece's
	/// bottom has to sit for the structural ground probe to find its anchor (a trace that stopped on the next wall's top read
	/// the hut's height, not the ground's).
	/// </summary>
	public float TraceTerrainZ( Vector3 enginePos, GameObject ignore, float upUnits = 400f )
	{
		var top = enginePos.z + upUnits;
		var bottom = enginePos.z - 800f;
		for ( var i = 0; i < 6 && top > bottom; i++ )
		{
			var tr = _scene.Trace.Ray( enginePos.WithZ( top ), enginePos.WithZ( bottom ) )
				.IgnoreGameObjectHierarchy( ignore )
				.WithoutTags( "player", "trigger", ShelterProbe.BuildPieceTag, BuildPiece.BlueprintTag, "buildpreview" )
				.Run();
			if ( !tr.Hit )
				break;

			if ( !IsBuildPieceHit( tr.GameObject ) )
				return tr.HitPosition.z;

			top = tr.HitPosition.z - 1f;
		}

		return GroundZ( enginePos, enginePos.z );
	}

	static bool IsBuildPieceHit( GameObject hit )
	{
		for ( var current = hit; current is not null && current.IsValid(); current = current.Parent )
		{
			if ( current.Components.Get<BuildPiece>() is not null )
				return true;
		}

		return false;
	}

	/// <summary>Every <paramref name="stepMeters"/> along the straight line is walkable.</summary>
	public bool IsLineWalkable( Vector3 from, Vector3 to, float stepMeters = 20f )
	{
		var flat = (to - from).WithZ( 0f );
		var lengthM = TerrainWorldUnits.EngineToMeters( flat.Length );
		var steps = Math.Max( 1, (int)MathF.Ceiling( lengthM / Math.Max( 2f, stepMeters ) ) );
		for ( var i = 1; i <= steps; i++ )
		{
			if ( !IsWalkable( from + flat * (i / (float)steps) ) )
				return false;
		}

		return true;
	}

	/// <summary>A clear line of sight from <paramref name="eye"/> to <paramref name="target"/>: nothing but the target (or within 1 m of it) in between.</summary>
	public bool CanSee( GameObject viewer, Vector3 eye, Vector3 target, GameObject targetRoot )
	{
		var tr = _scene.Trace.Ray( eye, target ).IgnoreGameObjectHierarchy( viewer ).Run();
		if ( !tr.Hit )
			return true;

		if ( IsUnder( tr.GameObject, targetRoot ) )
			return true;

		return Vector3.DistanceBetween( tr.HitPosition, target ) <= TerrainWorldUnits.MetersToEngine( 1f );
	}

	/// <summary><paramref name="child"/> is <paramref name="root"/> or sits somewhere under it.</summary>
	public static bool IsUnder( GameObject child, GameObject root )
	{
		if ( root is null || !root.IsValid() )
			return false;

		for ( var go = child; go is not null && go.IsValid(); go = go.Parent )
		{
			if ( ReferenceEquals( go, root ) )
				return true;
		}

		return false;
	}
}
