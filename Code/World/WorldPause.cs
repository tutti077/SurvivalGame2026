using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The single-player pause (Mark 2026-12-15: "When escape is hit in single player the whole world should stop and we should
/// make the camera rotate around the player. This only happens when the player hits escape and enters the settings page, not
/// any other menu"). <see cref="PlayerGameMenuController"/> holds it while the local player's menu shows the settings page and
/// <see cref="IsSinglePlayer"/>; the scene's time scale is then 0: fixed updates (physics, the pawn, vehicles) take no step and
/// every scene clock (<c>Time.Delta</c> / <c>Time.Now</c>: AI, day/night, weather, vitals, status effects, timers) stands still.
/// What runs on real time keeps going: the UI, the orbit camera (<c>PlayerMovement.PauseOrbit.cs</c>), terrain streaming.
/// Real-time timers that are world time (the autosave) read <see cref="RealNow"/>, which leaves the paused seconds out.
/// Dev slow motion (<see cref="DevToolsSettings"/>) sets its scale through <see cref="SetTimeScale"/>, so a pause keeps it and the
/// resume puts it back. The time scale is the scene's own and is never saved.
/// </summary>
public static class WorldPause
{
	static Scene _pausedScene;
	static float _resumeScale = 1f;
	static double _pausedAtReal;
	static double _pausedRealTotal;

	/// <summary>The active scene is paused.</summary>
	public static bool IsPaused => _pausedScene is { } scene && scene.IsValid() && scene == Sandbox.Game.ActiveScene;

	/// <summary>
	/// Nobody else is in the game: offline, or hosting a lobby nobody has joined. A joined client never pauses, and a host's pause
	/// ends the frame a player joins.
	/// </summary>
	public static bool IsSinglePlayer => !Networking.IsActive || (Networking.IsHost && Connection.All.Count <= 1);

	/// <summary>Real seconds (<see cref="RealTime.GlobalNow"/>) with every pause left out: a timer on this clock stops while the world is paused.</summary>
	public static double RealNow => RealTime.GlobalNow - _pausedRealTotal - PausedRealSeconds;

	/// <summary>Real seconds since the current pause began (0 when not paused).</summary>
	public static double PausedRealSeconds => IsPaused ? Math.Max( 0d, RealTime.GlobalNow - _pausedAtReal ) : 0d;

	/// <summary>Pause <paramref name="scene"/> or let it run again. Idempotent.</summary>
	public static void Set( Scene scene, bool paused )
	{
		if ( paused )
			Pause( scene );
		else
			Resume();
	}

	static void Pause( Scene scene )
	{
		if ( scene is null || !scene.IsValid() || scene.IsEditor )
			return;
		if ( _pausedScene == scene && IsPaused )
			return;

		Resume();
		_pausedScene = scene;
		_resumeScale = scene.TimeScale > 0f ? scene.TimeScale : 1f;
		_pausedAtReal = RealTime.GlobalNow;
		scene.TimeScale = 0f;
	}

	static void Resume()
	{
		if ( _pausedScene is null )
			return;

		var scene = _pausedScene;
		_pausedScene = null;
		_pausedRealTotal += Math.Max( 0d, RealTime.GlobalNow - _pausedAtReal );
		if ( scene.IsValid() )
			scene.TimeScale = _resumeScale;
	}

	/// <summary>Another system's time scale (dev slow motion): applied now, or, while paused, kept for the resume.</summary>
	public static void SetTimeScale( Scene scene, float timeScale )
	{
		if ( scene is null || !scene.IsValid() )
			return;

		if ( _pausedScene == scene && IsPaused )
		{
			_resumeScale = timeScale;
			return;
		}

		scene.TimeScale = timeScale;
	}

	/// <summary>The time scale <paramref name="scene"/> runs at when it is not paused (1 = full speed).</summary>
	public static float RunningTimeScale( Scene scene )
	{
		if ( scene is null || !scene.IsValid() )
			return 1f;
		return _pausedScene == scene && IsPaused ? _resumeScale : scene.TimeScale;
	}
}
