using Sandbox;

namespace Survival;

/// <summary>
/// The world save's sky part (<c>WorldSaves/&lt;world&gt;/world_state.json</c>, Mark 2026-12-14: "Even the time of day and what
/// weather is occurring"): the calendar day and the time of day (<see cref="EnvironmentDayNightCycle"/>), the weather state
/// with the time it has left (<see cref="WeatherSystem"/>) and the wind's heading (<see cref="WindSystem"/>).
/// <para>
/// The world load reads the file before the sky components may have started, so each value waits here until it is taken:
/// the load pushes it to a component that already runs, and a component that starts later takes it itself (the cycle's
/// OnStart, the weather's and the wind's OnEnabled). A value is taken once, so a component switched off and on again later
/// (cycle_toggle, wind_toggle) keeps the live sky. A value still waiting when the world saves is written back as it was.
/// </para>
/// </summary>
public static class WorldClockSave
{
	public const string FileName = "world_state.json";

	sealed class StateFile
	{
		/// <summary>Calendar day (world.json holds it too and is set from here, so the two cannot disagree after a crash).</summary>
		public int? DayNumber { get; set; }
		/// <summary>Time of day, 0-1 of the whole cycle counted from 06:00 (<see cref="EnvironmentDayNightCycle.CycleTimeSeconds"/>).</summary>
		public float? Cycle01 { get; set; }
		public string WeatherId { get; set; }
		public float? WeatherSecondsLeft { get; set; }
		public float? WindYawDegrees { get; set; }
	}

	static StateFile _pending;
	/// <summary>What the file held at load or was last written with: kept for a save made while the scene is being torn down (the sky components may already be gone).</summary>
	static StateFile _lastWritten;
	static string _worldName;

	public static void Load( string worldName )
	{
		_worldName = worldName;
		_pending = WorldSave.ReadFile<StateFile>( worldName, FileName );
		_lastWritten = Copy( _pending );
		if ( _pending is null )
			return;

		Log.Info( $"[WorldSave] sky: day {_pending.DayNumber?.ToString() ?? "-"}, cycle {_pending.Cycle01?.ToString( "0.000" ) ?? "-"}, weather '{_pending.WeatherId ?? "-"}' ({_pending.WeatherSecondsLeft?.ToString( "0" ) ?? "-"} s left), wind {_pending.WindYawDegrees?.ToString( "0" ) ?? "-"}°" );
		EnvironmentDayNightCycle.HostTakeSavedClock();
		WeatherSystem.Current?.HostTakeSavedWeather();
		WindSystem.Current?.HostTakeSavedHeading();
	}

	public static void Forget()
	{
		_pending = null;
		_lastWritten = null;
		_worldName = null;
	}

	static StateFile Copy( StateFile f ) => f is null ? null : new StateFile
	{
		DayNumber = f.DayNumber,
		Cycle01 = f.Cycle01,
		WeatherId = f.WeatherId,
		WeatherSecondsLeft = f.WeatherSecondsLeft,
		WindYawDegrees = f.WindYawDegrees,
	};

	/// <summary>The saved day and time of day, once (null fields when the save has none or it was taken).</summary>
	public static bool TryTakeClock( out int? dayNumber, out float cycle01 )
	{
		dayNumber = null;
		cycle01 = 0f;
		if ( _pending?.Cycle01 is not { } c )
			return false;

		dayNumber = _pending.DayNumber;
		cycle01 = c;
		_pending.Cycle01 = null;
		_pending.DayNumber = null;
		if ( dayNumber is { } day && !string.IsNullOrWhiteSpace( _worldName ) )
			WorldSaveIO.TrySetDayNumber( _worldName, day );
		return true;
	}

	public static bool TryTakeWeather( out string weatherId, out float secondsLeft )
	{
		weatherId = _pending?.WeatherId;
		secondsLeft = _pending?.WeatherSecondsLeft ?? 0f;
		if ( string.IsNullOrWhiteSpace( weatherId ) )
			return false;

		_pending.WeatherId = null;
		_pending.WeatherSecondsLeft = null;
		return true;
	}

	public static bool TryTakeWindYaw( out float yawDegrees )
	{
		yawDegrees = 0f;
		if ( _pending?.WindYawDegrees is not { } yaw )
			return false;

		yawDegrees = yaw;
		_pending.WindYawDegrees = null;
		return true;
	}

	public static bool Save( string worldName )
	{
		var file = new StateFile();

		if ( _pending?.Cycle01 is not null )
		{
			file.DayNumber = _pending.DayNumber;
			file.Cycle01 = _pending.Cycle01;
		}
		else if ( EnvironmentDayNightCycle.TryGetSaveClock( out var day, out var cycle01 ) )
		{
			file.DayNumber = day;
			file.Cycle01 = cycle01;
		}
		else if ( _lastWritten is not null )
		{
			file.DayNumber = _lastWritten.DayNumber;
			file.Cycle01 = _lastWritten.Cycle01;
		}

		if ( !string.IsNullOrWhiteSpace( _pending?.WeatherId ) )
		{
			file.WeatherId = _pending.WeatherId;
			file.WeatherSecondsLeft = _pending.WeatherSecondsLeft;
		}
		else if ( WeatherSystem.Current is { } weather && weather.IsValid() && weather.TryGetSaveState( out var id, out var left ) )
		{
			file.WeatherId = id;
			file.WeatherSecondsLeft = left;
		}
		else if ( _lastWritten is not null )
		{
			file.WeatherId = _lastWritten.WeatherId;
			file.WeatherSecondsLeft = _lastWritten.WeatherSecondsLeft;
		}

		if ( _pending?.WindYawDegrees is not null )
			file.WindYawDegrees = _pending.WindYawDegrees;
		else if ( WindSystem.Current is { } wind && wind.IsValid() )
			file.WindYawDegrees = wind.HeadingYawDegrees;
		else
			file.WindYawDegrees = _lastWritten?.WindYawDegrees;

		if ( !WorldSave.WriteFile( worldName, FileName, file ) )
			return false;
		_lastWritten = file;
		return true;
	}
}
