using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>dig_test</c>: regression suite for scav digging (T-038) and the nav of what they dig (Mark 2026-12-02: "I want the scav
/// dugged tunnels to get nav and to allow scavs to go up/down them easily"). Run it in play mode in a scene with the voxel
/// terrain (main, terrainTest). Next to the camera it digs a room 7 m under the ground, spawns one real scav on the surface
/// 14 m away and a godmode <c>basicplayer</c> clone (input, camera and HUD off) beside it; once the scav is fighting the
/// pawn, the pawn drops into the room (a player fleeing into a dug base: the scav is alerted, as Mark's rule asks).
/// <list type="bullet">
/// <item><c>dig_in</c> — the scav finds no nav way in, digs (<see cref="EntityBrain.IsDigging"/>) and reaches the pawn.</item>
/// <item><c>tunnel_nav</c> — after the dug-ground rebake (<see cref="BuildNavMeshSync.NotifyGroundEdited"/>, its delay cut
/// to 2 s for the run) a nav path runs Complete from the surface down the tunnel to the room floor, and back up, and the
/// scav has left its dig for a plain nav chase.</item>
/// <item><c>walk_up</c> / <c>walk_down</c> — the pawn moves to the surface, then back into the room: the scav follows on
/// nav both ways inside the time a walk takes (the path length at its chase speed, plus slack) and never digs again.</item>
/// </list>
/// The room and tunnel stay in the live world until the scene reloads, but are not saved (<see cref="TerrainWorldManager.VoxelSaveEdits"/>
/// off for the run). Console: one <c>[DigTest] PASS|FAIL</c> line per case, then <c>[DigTest] RESULT …</c>.
/// </summary>
public sealed class DigTest : Component
{
	const string Tag = "[DigTest]";
	const string PawnPrefab = "prefabs/player/basicplayer.prefab";
	const string ScavPrefab = "prefabs/entity/scavT1.prefab";

	/// <summary>Room floor this far under the ground top (m).</summary>
	const float RoomDepthMeters = 7f;
	/// <summary>Room radius (m): the dig puck that hollows it out.</summary>
	const float RoomRadiusMeters = 2.5f;
	/// <summary>The scav spawns this far (flat m) from the room.</summary>
	const float ScavSpanMeters = 14f;
	/// <summary>Reached the pawn: within this (engine units, 3D) — a scav's swing reach plus a body.</summary>
	const float ReachUnits = 110f;
	/// <summary>Digging in from scratch (an ~11-cell tunnel took about a minute in the raid test).</summary>
	const float DigInTimeoutSeconds = 240f;
	/// <summary>The dug-ground rebake (2 s delay for the run) plus a slow tile build.</summary>
	const float NavTimeoutSeconds = 45f;
	/// <summary>A nav path end this close (units) to the asked point counts as reaching it (the brain's DigNavReachSlack).</summary>
	const float NavSlackUnits = 64f;

	readonly List<string> _failures = new();
	int _passed;
	GameObject _pawnGo;
	GameObject _scavGo;
	EntityBrain _scav;
	TerrainWorldManager _terrain;
	bool _savedEdits;
	double _savedNavDelay;
	bool _settingsChanged;

	static DigTest _running;

	[ConCmd( "dig_test" )]
	public static void ConCmdDigTest()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() || !Sandbox.Game.IsPlaying )
		{
			Log.Warning( $"{Tag} enter play mode first (a scene with the voxel terrain: main or terrainTest)." );
			return;
		}

		if ( _running.IsValid() )
		{
			Log.Warning( $"{Tag} already running." );
			return;
		}

		var go = scene.CreateObject();
		go.Name = "DigTest";
		go.NetworkMode = NetworkMode.Never;
		_running = go.Components.Create<DigTest>();
	}

	protected override void OnStart() => _ = RunAsync();

	protected override void OnDestroy()
	{
		_scavGo?.Destroy();
		_pawnGo?.Destroy();
		RestoreSettings();
	}

	void RestoreSettings()
	{
		if ( !_settingsChanged )
			return;
		_settingsChanged = false;
		BuildNavMeshSync.DugGroundNavDelaySeconds = _savedNavDelay;
		if ( _terrain.IsValid() )
			_terrain.VoxelSaveEdits = _savedEdits;
	}

	async System.Threading.Tasks.Task RunAsync()
	{
		Log.Info( $"{Tag} starting" );
		try
		{
			await Run();
		}
		catch ( Exception e )
		{
			Fail( "exception", e.ToString() );
		}

		RestoreSettings();
		var total = _passed + _failures.Count;
		var verdict = _failures.Count == 0 ? "ALL PASS" : $"{_failures.Count} FAILED: {string.Join( ", ", _failures )}";
		Log.Info( $"{Tag} RESULT {_passed}/{total} passed — {verdict}" );
		GameObject.Destroy();
	}

	async System.Threading.Tasks.Task Run()
	{
		foreach ( var m in Scene.GetAllComponents<TerrainWorldManager>() )
		{
			_terrain = m;
			break;
		}

		if ( _terrain is null || !((IVoxelBrushTarget)_terrain).IsReady || !_terrain.VoxelDigging )
		{
			Fail( "setup", "no voxel terrain with digging on in this scene (play main or terrainTest)" );
			return;
		}

		_savedEdits = _terrain.VoxelSaveEdits;
		_savedNavDelay = BuildNavMeshSync.DugGroundNavDelaySeconds;
		_settingsChanged = true;
		_terrain.VoxelSaveEdits = false;
		BuildNavMeshSync.DugGroundNavDelaySeconds = 2.0;

		if ( !PickSite( out var roomTop, out var spawnSurface ) )
		{
			Fail( "setup", "no dry, loaded spot with nav on the surface within 60 m of the camera" );
			return;
		}

		// The room: one dig puck whose floor is RoomDepthMeters under the top.
		var lift = RoomRadiusMeters * _terrain.VoxelBrushFlatness;
		var roomCenter = roomTop.WithZ( roomTop.z - RoomDepthMeters + lift );
		if ( !_terrain.RequestBrush( TerrainWorldUnits.MetersToEngine( roomCenter ), RoomRadiusMeters, VoxelBrushMode.Dig ) )
		{
			Fail( "setup", $"the room dig at {roomCenter} was refused" );
			return;
		}

		await Seconds( 1.5f );
		if ( !_terrain.TrySampleVoxelWalkGroundMeters( roomCenter.x, roomCenter.y, roomCenter.z, out var floorZ ) )
		{
			Fail( "setup", "no floor in the dug room" );
			return;
		}

		var roomFloor = TerrainWorldUnits.MetersToEngine( roomCenter.WithZ( floorZ ) );
		var surface = TerrainWorldUnits.MetersToEngine( spawnSurface );
		Log.Info( $"{Tag} room floor {roomCenter.WithZ( floorZ )} m, top {roomTop.z:0.0} m; scav spawn {spawnSurface} m" );

		_scavGo = EnemySpawnButton.HostSpawn( Scene, ScavPrefab, EnemyType.Scav, 1, surface, Rotation.Identity );
		_scav = _scavGo?.Components.Get<EntityBrain>();
		if ( _scav is null )
		{
			Fail( "setup", $"could not spawn {ScavPrefab}" );
			return;
		}

		_scavGo.Name = "DigTest_Scav";
		await Seconds( 3f );   // nav seat, AI start

		// The pawn starts on the surface beside the scav: it is seen and fought (an alerted scav), then drops into its
		// room under the ground - a player fleeing into a dug base. A scav never alerted by them would not dig (Mark).
		var toRoom = (roomFloor - surface).WithZ( 0f ).Normal;
		var meet = Scene.NavMesh.GetClosestPoint( surface + toRoom * TerrainWorldUnits.MetersToEngine( 2.5f ) ) ?? surface;
		_pawnGo = SpawnPawn( meet + Vector3.Up * 8f );
		if ( _pawnGo is null )
		{
			Fail( "setup", $"could not clone {PawnPrefab}" );
			return;
		}

		await Seconds( 0.5f );
		_scav.HostProvoke( _pawnGo );
		var alertBy = Time.NowDouble + 8d;
		while ( Time.NowDouble < alertBy && _scav.CurrentState != EnemyAiState.Attacking )
			await Task.Frame();
		Log.Info( $"{Tag} scav alerted ({_scav.CurrentState}); the pawn drops into the room" );
		_pawnGo.WorldPosition = roomFloor + Vector3.Up * 8f;

		if ( !await RunDigIn() )
			return;
		if ( !await RunTunnelNav( surface, roomFloor ) )
			return;
		await RunWalk( "walk_up", surface );
		await RunWalk( "walk_down", roomFloor );
	}

	/// <summary>Near the camera: a spot whose ground is loaded voxel terrain, and 14 m away a surface spot on nav for the scav.</summary>
	bool PickSite( out Vector3 roomTop, out Vector3 spawnSurface )
	{
		roomTop = default;
		spawnSurface = default;
		var cam = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		var camMeters = TerrainWorldUnits.EngineToMeters( cam );
		foreach ( var dist in new[] { 25f, 40f, 55f } )
		{
			for ( var yaw = 0f; yaw < 360f; yaw += 45f )
			{
				var dir = Rotation.FromYaw( yaw ).Forward;
				var room = camMeters + dir * dist;
				var top = _terrain.TopSurfaceZMeters( room.x, room.y );
				if ( float.IsNaN( top ) )
					continue;
				var spawn = room + dir * ScavSpanMeters;
				var spawnTop = _terrain.TopSurfaceZMeters( spawn.x, spawn.y );
				if ( float.IsNaN( spawnTop ) || MathF.Abs( spawnTop - top ) > 4f )
					continue;
				var spawnEngine = TerrainWorldUnits.MetersToEngine( spawn.WithZ( spawnTop ) );
				var nav = Scene.NavMesh.GetClosestPoint( spawnEngine );
				if ( !nav.HasValue || Vector3.DistanceBetween( nav.Value, spawnEngine ) > NavSlackUnits )
					continue;
				// Already dug or a cave here (a previous run): the room must be solid ground to start with.
				if ( !_terrain.IsGroundSolidMeters( room.WithZ( top - RoomDepthMeters + 1f ) ) )
					continue;
				roomTop = room.WithZ( top );
				spawnSurface = TerrainWorldUnits.EngineToMeters( nav.Value );
				return true;
			}
		}

		return false;
	}

	// ── Cases ────────────────────────────────────────────────────────────────────────────────

	async System.Threading.Tasks.Task<bool> RunDigIn()
	{
		var start = Time.NowDouble;
		var dug = false;
		var nextReport = start + 10d;
		var lastState = _scav.CurrentState;
		var lastDigging = false;
		while ( Time.NowDouble - start < DigInTimeoutSeconds )
		{
			await Task.Frame();
			if ( !_scavGo.IsValid() || !_pawnGo.IsValid() )
				break;
			dug |= _scav.IsDigging;
			if ( _scav.CurrentState != lastState || _scav.IsDigging != lastDigging )
			{
				lastState = _scav.CurrentState;
				lastDigging = _scav.IsDigging;
				Log.Info( $"{Tag}   {Time.NowDouble - start:0.0} s: scav → {lastState}{(lastDigging ? " (digging)" : "")} at {TerrainWorldUnits.EngineToMeters( _scavGo.WorldPosition )} m" );
			}
			if ( Time.NowDouble >= nextReport )
			{
				nextReport += 10d;
				Log.Info( $"{Tag}   {Time.NowDouble - start:0} s: scav {_scav.CurrentState} digging {_scav.IsDigging} at {TerrainWorldUnits.EngineToMeters( _scavGo.WorldPosition )} m, pawn at {TerrainWorldUnits.EngineToMeters( _pawnGo.WorldPosition )} m" );
			}
			if ( Vector3.DistanceBetween( _scavGo.WorldPosition, _pawnGo.WorldPosition ) <= ReachUnits )
			{
				var secs = Time.NowDouble - start;
				if ( dug )
					Pass( "dig_in", $"dug in and reached the pawn in {secs:0} s" );
				else
					Fail( "dig_in", $"reached the pawn in {secs:0} s without digging (the room was reachable on nav?)" );
				return dug;
			}
		}

		Fail( "dig_in", $"not at the pawn after {DigInTimeoutSeconds:0} s (dug {dug}, state {(_scav.IsValid() ? _scav.CurrentState : default)}, " +
			$"scav at {(_scavGo.IsValid() ? TerrainWorldUnits.EngineToMeters( _scavGo.WorldPosition ) : default)} m)" );
		return false;
	}

	async System.Threading.Tasks.Task<bool> RunTunnelNav( Vector3 surface, Vector3 roomFloor )
	{
		var start = Time.NowDouble;
		string down = "", up = "";
		while ( Time.NowDouble - start < NavTimeoutSeconds )
		{
			await Seconds( 1f );
			if ( BuildNavMeshSync.IsNavGenerating( Scene ) )
				continue;
			var okDown = PathReaches( surface, roomFloor, out down );
			var okUp = PathReaches( roomFloor, surface, out up );
			// The scav sees it too: it drops the dig and chases on nav (EntityBrain.Dig.cs, the nav check while digging).
			if ( okDown && okUp && _scavGo.IsValid() && !_scav.IsDigging )
			{
				Pass( "tunnel_nav", $"surface→room {down}; room→surface {up}; the scav is back on nav ({Time.NowDouble - start:0} s after digging in)" );
				return true;
			}
		}

		Fail( "tunnel_nav", $"after {NavTimeoutSeconds:0} s: surface→room {down}; room→surface {up}; scav digging {(_scavGo.IsValid() && _scav.IsDigging)}" );
		return false;
	}

	/// <summary>The pawn moves to <paramref name="to"/>; the scav must follow on nav (no digging) in walking time.</summary>
	async System.Threading.Tasks.Task RunWalk( string name, Vector3 to )
	{
		if ( !_scavGo.IsValid() || !_pawnGo.IsValid() )
		{
			Fail( name, "scav or pawn gone" );
			return;
		}

		var from = _scavGo.WorldPosition;
		_pawnGo.WorldPosition = to + Vector3.Up * 8f;
		if ( _pawnGo.Components.Get<PlayerController>() is { } ctl )
			ctl.WishVelocity = Vector3.Zero;
		_scav.HostProvoke( _pawnGo );

		// Walking time: the nav path at chase speed, doubled, plus the think / repath / swing slack.
		PathReaches( from, to, out _, out var length );
		var limit = 10f + (2f * length / Math.Max( 120f, _scav.ChaseMoveSpeed ));
		var start = Time.NowDouble;
		var dug = false;
		while ( Time.NowDouble - start < limit )
		{
			await Task.Frame();
			if ( !_scavGo.IsValid() || !_pawnGo.IsValid() )
				break;
			dug |= _scav.IsDigging;
			if ( Vector3.DistanceBetween( _scavGo.WorldPosition, _pawnGo.WorldPosition ) <= ReachUnits )
			{
				var secs = Time.NowDouble - start;
				if ( dug )
					Fail( name, $"reached the pawn in {secs:0.0} s but dug on the way (nav should carry it)" );
				else
					Pass( name, $"followed on nav in {secs:0.0} s (path {TerrainWorldUnits.EngineToMeters( length ):0.0} m, limit {limit:0} s)" );
				return;
			}
		}

		Fail( name, $"not at the pawn after {limit:0} s (dug {dug}, state {(_scav.IsValid() ? _scav.CurrentState : default)}, " +
			$"scav at {(_scavGo.IsValid() ? TerrainWorldUnits.EngineToMeters( _scavGo.WorldPosition ) : default)} m, pawn at {(_pawnGo.IsValid() ? TerrainWorldUnits.EngineToMeters( _pawnGo.WorldPosition ) : default)} m)" );
	}

	bool PathReaches( Vector3 a, Vector3 b, out string report ) => PathReaches( a, b, out report, out _ );

	/// <summary>A nav path from a to b: Complete, both ends on the asked points (within the brain's slack).</summary>
	bool PathReaches( Vector3 a, Vector3 b, out string report, out float length )
	{
		length = 0f;
		var nav = Scene.NavMesh;
		var na = nav.GetClosestPoint( a );
		var nb = nav.GetClosestPoint( b );
		if ( !na.HasValue || !nb.HasValue )
		{
			report = $"no nav near {(na.HasValue ? "the end" : "the start")}";
			return false;
		}

		var path = nav.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = na.Value, Target = nb.Value } );
		var points = path.Points;
		if ( points is null || points.Count == 0 )
		{
			report = $"no path ({path.Status})";
			return false;
		}

		for ( var i = 1; i < points.Count; i++ )
			length += Vector3.DistanceBetween( points[i - 1].Position, points[i].Position );
		var startOff = Vector3.DistanceBetween( points[0].Position, a );
		var endOff = Vector3.DistanceBetween( points[^1].Position, b );
		report = $"{path.Status}, {points.Count} pts, {TerrainWorldUnits.EngineToMeters( length ):0.0} m, ends {startOff:0}u / {endOff:0}u off";
		return path.Status == Sandbox.Navigation.NavMeshPathStatus.Complete && startOff <= NavSlackUnits && endOff <= NavSlackUnits;
	}

	// ── Helpers ──────────────────────────────────────────────────────────────────────────────

	/// <summary>A scripted pawn: godmode, no input, look, camera or HUD (as GrappleTest's).</summary>
	static GameObject SpawnPawn( Vector3 at )
	{
		var template = BuildPrefabUtility.GetTemplate( PawnPrefab );
		if ( template is null )
			return null;

		var go = template.Clone( new Transform( at ), name: "DigTest_Pawn" );
		go.NetworkMode = NetworkMode.Never;
		// The live player's PlayerSpawnSeparation culls local-only pawns unless they are tagged as test pawns.
		go.Tags.Add( "test_pawn" );
		if ( go.Components.Get<PlayerController>() is { } controller )
		{
			controller.UseInputControls = false;
			controller.UseLookControls = false;
			controller.UseCameraControls = false;
		}

		if ( go.Components.Get<PlayerHotbar>() is { } hotbar )
			hotbar.UsesSavedBindings = false;
		go.Components.Get<PlayerVitals>()?.HostSetDevGodMode( true );

		DisableAll<CameraComponent>( go );
		DisableAll<ScreenPanel>( go );
		DisableAll<PlayerScreenHud>( go );
		DisableAll<PlayerCrosshair>( go );
		DisableAll<PlayerGameMenuController>( go );
		DisableAll<PlayerHotbarController>( go );
		DisableAll<PlayerInventoryInteraction>( go );
		DisableAll<PlayerSpawnSeparation>( go );
		return go;
	}

	static void DisableAll<T>( GameObject go ) where T : Component
	{
		foreach ( var c in go.Components.GetAll<T>( FindMode.EverythingInSelfAndDescendants ) )
			c.Enabled = false;
	}

	async System.Threading.Tasks.Task Seconds( float seconds )
	{
		var end = Time.NowDouble + seconds;
		while ( Time.NowDouble < end )
			await Task.Frame();
	}

	void Pass( string name, string detail )
	{
		_passed++;
		Log.Info( $"{Tag} PASS {name} — {detail}" );
	}

	void Fail( string name, string detail )
	{
		_failures.Add( name );
		Log.Warning( $"{Tag} FAIL {name} — {detail}" );
	}
}
