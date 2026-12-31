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
/// Everything the run can record about the game, for finding what is broken (Mark 2026-12-30: "It should record as much info about
/// the game as it can so you can parse and learn what's broken and needs fixing"). Writes <c>bot_&lt;stamp&gt;_telemetry.jsonl</c>
/// beside the report, one JSON object a line: a sample every 5 s (where, biome, activity, health, stamina, armor, frame time,
/// creatures near), and events (damage taken with the nearest likely source, exhausted stamina, frame hitches, every activity
/// with how it ended and why, journal lines). It also keeps the totals the report's "Game health" section prints.
/// </summary>
sealed class BotTelemetry
{
	const double SampleSeconds = 5.0;
	const double FlushSeconds = 10.0;
	const float HitchMs = 100f;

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

	readonly BotRun _run;
	readonly StringBuilder _pending = new();
	readonly List<float> _frameMs = new();
	string _path;
	double _nextSampleAt;
	double _nextFlushAt;
	float _lastHealth = -1;
	bool _exhausted;

	public Dictionary<string, ActivityStat> Activities { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, float> DamageBySource { get; } = new( StringComparer.Ordinal );
	public int Hitches { get; private set; }
	public float WorstFrameMs { get; private set; }
	public int Exhaustions { get; private set; }
	public int Samples { get; private set; }
	public double FrameMsTotal { get; private set; }
	public int Frames { get; private set; }

	public string FileName => _path is null ? null : _path[(_path.LastIndexOf( '/' ) + 1)..];

	public BotTelemetry( BotRun run ) => _run = run;

	public void Open( string stamp )
	{
		try
		{
			FileSystem.Data.CreateDirectory( BotReport.Folder );
			_path = $"{BotReport.Folder}/bot_{stamp}_v{(global::Game.GameBuildLabel.Display)}_telemetry.jsonl";
			FileSystem.Data.WriteAllText( _path, "" );
		}
		catch ( Exception ex )
		{
			_path = null;
			Log.Warning( $"{PlaytestBot.LogTag} telemetry file not opened: {ex.Message}" );
		}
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
			var hp = vitals.CurrentHealth;
			if ( _lastHealth >= 0 && hp < _lastHealth - 0.5f )
			{
				var lost = _lastHealth - hp;
				var source = LikelySource();
				DamageBySource[source] = DamageBySource.GetValueOrDefault( source ) + lost;
				Event( "hurt", new { amount = Math.Round( lost, 1 ), hp = Math.Round( hp, 1 ), source, activity = _run.Planner.CurrentLabel } );
			}
			_lastHealth = hp;

			var out0 = vitals.CurrentStamina <= 0.5f;
			if ( out0 && !_exhausted )
			{
				Exhaustions++;
				Event( "exhausted", new { activity = _run.Planner.CurrentLabel } );
			}
			_exhausted = out0;
		}

		if ( now >= _nextSampleAt )
		{
			_nextSampleAt = now + SampleSeconds;
			Sample();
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
		var m = TerrainWorldUnits.EngineToMeters( body.Position );
		var recent = _frameMs.Skip( Math.Max( 0, _frameMs.Count - 300 ) ).ToList();
		Event( "sample", new
		{
			x = Math.Round( m.x, 1 ),
			y = Math.Round( m.y, 1 ),
			z = Math.Round( m.z, 1 ),
			biome = _run.CurrentBiome.ToString(),
			activity = _run.Planner.CurrentLabel,
			jobs = _run.Jobs?.StatusLine,
			hp = v is null ? 0 : Math.Round( v.CurrentHealth, 1 ),
			hpMax = v is null ? 0 : Math.Round( v.CurrentHealthMax, 1 ),
			stamina = v is null ? 0 : Math.Round( v.CurrentStamina, 1 ),
			staminaMax = v is null ? 0 : Math.Round( v.CurrentStaminaMax, 1 ),
			armor = v is null ? 0 : Math.Round( v.CurrentArmor, 1 ),
			inBed = body.InBed,
			downed = body.Downed,
			frameMsAvg = recent.Count == 0 ? 0 : Math.Round( recent.Average(), 1 ),
			frameMsMax = recent.Count == 0 ? 0 : Math.Round( recent.Max(), 1 ),
			animalsInSight = _run.Senses.VisibleAnimals.Count,
			feralsInSight = _run.Senses.VisibleFerals.Count,
			walkedM = Math.Round( _run.DistanceMeters, 0 ),
			spots = _run.Memory.SpotCount,
		} );
	}

	/// <summary>The creature closest to the bot when it lost health (within 8 m), else "fall or other".</summary>
	string LikelySource()
	{
		var pos = _run.Body.Position;
		string best = null;
		var bestD = TerrainWorldUnits.MetersToEngine( 8f );
		foreach ( var f in _run.Senses.VisibleFerals )
		{
			if ( f is null || !f.IsValid() )
				continue;
			var d = (f.WorldPosition - pos).Length;
			if ( d < bestD )
			{
				bestD = d;
				best = BotSenses.FeralLabel( f );
			}
		}

		foreach ( var a in _run.Senses.VisibleAnimals )
		{
			if ( a is null || !a.IsValid() )
				continue;
			var d = (a.WorldPosition - pos).Length;
			if ( d < bestD )
			{
				bestD = d;
				best = AnimalBrain.AnimalSpeciesLabel( a.Species );
			}
		}

		return best ?? "fall or other";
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

		Event( "activity", new { key = act.Key, label = act.Label, how, seconds = Math.Round( seconds, 1 ), outcome = act.Outcome } );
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
}
