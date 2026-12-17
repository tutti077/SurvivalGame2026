using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Placeholder outdoor ambience (Mark 2026-12-17, Playtest notes "sounds"): a wind loop whose volume follows
/// <see cref="WindSystem.Strength01"/> (gusts included), and a leaves-rustling loop that follows the wind times how many
/// trees (<see cref="ChopableTree"/>) stand within 15 m of the camera. Both are 2D loops on the default (sound effects)
/// mixer, so the Settings sound effects slider scales them. Client-local; only runs in scenes with a
/// <see cref="WindSystem"/> (the game world), muffled under water. The loops are
/// <c>Assets/sounds/ambient/*_loop.wav</c>, synthesised by <c>Tools/world_sounds/generate_world_sounds.py</c>.
/// </summary>
public sealed class WorldAmbienceSystem : GameObjectSystem
{
	const string WindPath = "sounds/ambient/wind_loop.wav";
	const string LeavesPath = "sounds/ambient/leaves_loop.wav";

	/// <summary>Loudest the wind loop gets (at wind strength 1).</summary>
	public static float WindMaxVolume { get; set; } = 0.45f;

	/// <summary>Loudest the leaves loop gets (strong wind, deep in a wood).</summary>
	public static float LeavesMaxVolume { get; set; } = 0.5f;

	/// <summary>Off = both loops silent (console <c>ambience_toggle</c>).</summary>
	public static bool Enabled { get; set; } = true;

	const float TreeRadiusMeters = 15f;
	const int TreesForFullRustle = 10;
	const float FadePerSecond = 0.6f;

	MusicPlayer _wind;
	MusicPlayer _leaves;
	float _windVolume;
	float _leavesVolume;
	float _treeFactor;
	TimeSince _sinceTreeCount = 999f;
	TimeSince _sinceStartTry = 999f;
	readonly HashSet<GameObject> _treeRoots = new();

	public WorldAmbienceSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 1, Tick, "WorldAmbience" );
	}

	/// <summary>For the console and tests.</summary>
	public static string Describe( Scene scene )
	{
		var system = scene?.GetSystem<WorldAmbienceSystem>();
		if ( system is null )
			return "no WorldAmbienceSystem";
		return $"wind {(system._wind is null ? "off" : $"{system._windVolume:0.00}")}, leaves {(system._leaves is null ? "off" : $"{system._leavesVolume:0.00}")}, trees {system._treeFactor:0.00}";
	}

	void Tick()
	{
		if ( Scene is null || !Scene.IsValid() || Scene.IsEditor || Application.IsHeadless )
		{
			Stop();
			return;
		}

		var wind = WindSystem.Current;
		if ( !Enabled || wind is null || !wind.IsValid() || wind.Scene != Scene || Scene.Camera is null )
		{
			Stop();
			return;
		}

		var cam = Scene.Camera.WorldPosition;
		var strength = wind.WindEnabled ? wind.Strength01 : 0f;
		var muffle = WaterProbe.IsPointUnderWater( Scene, cam ) ? 0.15f : 1f;

		if ( _sinceTreeCount > 1f )
		{
			_sinceTreeCount = 0f;
			_treeFactor = Math.Clamp( CountTreesNear( cam ) / (float)TreesForFullRustle, 0f, 1f );
		}

		var windTarget = WindMaxVolume * (0.25f + 0.75f * strength) * muffle;
		var leavesTarget = LeavesMaxVolume * _treeFactor * (0.2f + 0.8f * strength) * muffle;

		var step = FadePerSecond * Time.Delta;
		_windVolume = Approach( _windVolume, windTarget, step );
		_leavesVolume = Approach( _leavesVolume, leavesTarget, step );

		// A missing or unplayable file is tried again every few seconds, not every frame.
		if ( (_wind is null || _leaves is null) && _sinceStartTry > 5f )
		{
			_sinceStartTry = 0f;
			_wind ??= StartLoop( WindPath );
			_leaves ??= StartLoop( LeavesPath );
		}

		if ( _wind is not null )
			_wind.Volume = _windVolume;
		if ( _leaves is not null )
			_leaves.Volume = _leavesVolume;
	}

	int CountTreesNear( Vector3 at )
	{
		_treeRoots.Clear();
		var radius = TerrainWorldUnits.MetersToEngine( TreeRadiusMeters );
		foreach ( var go in Scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			var tree = go.Components.GetInAncestorsOrSelf<ChopableTree>();
			if ( tree is not null )
				_treeRoots.Add( tree.GameObject );
		}
		return _treeRoots.Count;
	}

	static float Approach( float value, float target, float step )
		=> value < target ? Math.Min( target, value + step ) : Math.Max( target, value - step );

	static MusicPlayer StartLoop( string path )
	{
		if ( !FileSystem.Mounted.FileExists( path ) )
			return null;

		var player = MusicPlayer.Play( FileSystem.Mounted, path );
		if ( player is null )
			return null;

		player.ListenLocal = true;
		player.Repeat = true;
		player.Volume = 0f;
		return player;
	}

	void Stop()
	{
		_wind?.Stop();
		_wind?.Dispose();
		_wind = null;
		_leaves?.Stop();
		_leaves?.Dispose();
		_leaves = null;
		_windVolume = 0f;
		_leavesVolume = 0f;
	}

	[ConCmd( "ambience_toggle" )]
	static void AmbienceToggleCommand()
	{
		Enabled = !Enabled;
		Log.Info( $"[Ambience] {(Enabled ? "on" : "off")} - {Describe( Sandbox.Game.ActiveScene )}" );
	}

	[ConCmd( "ambience_info" )]
	static void AmbienceInfoCommand() => Log.Info( $"[Ambience] {Describe( Sandbox.Game.ActiveScene )}" );

	public override void Dispose()
	{
		Stop();
		base.Dispose();
	}
}
