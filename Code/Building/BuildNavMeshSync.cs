using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Navigation;

namespace Survival;

/// <summary>
/// NavMesh comes from the PhysicsWorld (Recast). testscene1 also had a baked .navdata —
/// alert must <see cref="NavMesh.GenerateTiles"/> from live physics (same as stair placement),
/// not only queue RequestTilesGeneration against stale bake.
/// <para>
/// Baked scenes: tiles cache a heightfield, and in a scene that loads baked navdata that cache
/// "originates from baked data rather than live geometry" (<see cref="NavMeshTile.IsBakedHeightField"/>),
/// so incremental GenerateTiles rebuilt tiles from the bake — new walls never carved, new floors
/// never got a mesh (nav_probe on an upper floor: "nav at feet NO", while a full Generate from
/// physics gave "YES"). <see cref="EnsureLiveNavOnce"/> therefore does ONE full physics generate
/// per non-streamed scene on the host at load, after which every tile is live and incremental
/// rebakes rasterise real geometry. Never UnloadTiles before GenerateTiles: unloaded tiles do not
/// come back from an incremental call, which left holes agents got re-projected out of (10 m
/// teleports).
/// </para>
/// </summary>
public static class BuildNavMeshSync
{
	/// <summary>Roofs are exactly 45° — keep a margin so voxelised roof normals still count as walkable.</summary>
	const float BuildTraversalMaxSlope = 55f;
	const float BuildTraversalStepSize = 40f;
	/// <summary>Coalesce chunk/spawn notifies — avoids GenerateTiles thrash while streaming.</summary>
	const double LocalBakeBatchSeconds = 0.85;
	/// <summary>
	/// Hand-built scenes: a structure regenerate waits this long after the LAST placement. Each
	/// regenerate costs a visible hitch (per Mark: "super laggy when they renav"), so a building
	/// session is batched — entities keep tracking on foot meanwhile.
	/// </summary>
	const double StructuralDebounceSeconds = 1.5;
	/// <summary>Tile / request modes rebuild only a few tiles, so a placement lands in nav almost at once (per Mark: keep the mesh current).</summary>
	const double TileDebounceSeconds = 0.25;
	const double TileUrgentSeconds = 0.15;
	const double TileBatchMaxSeconds = 1.0;

	/// <summary>Whole-plane regenerates need the long batch; tile rebakes are cheap enough to run near-immediately.</summary>
	static bool CheapRebake => RebakeMode != StructureRebakeMode.Full;
	/// <summary>
	/// A removed piece opens a way in — entities wait on this bake to resume the chase, so it lands
	/// on the next frames (the destroy is deferred to end of frame; never bake the same frame).
	/// </summary>
	const double UrgentBakeSeconds = 0.5;
	const float ChaseCorridorPadding = 640f;
	/// <summary>Cap deferred bake size so streaming unions cannot Recast half the world at once.</summary>
	const float MaxLocalBakeHalfExtent = 512f;
	/// <summary>
	/// Headroom kept above the tallest build bake in the nav bounds. Nav is only generated inside
	/// <see cref="NavMesh.Bounds"/>; a baked scene computes those from the bare world, so an upper
	/// floor sits above the ceiling and never gets a mesh (nav_probe: "nav at feet NO" on a floor
	/// at z≈102 while the ground below has nav).
	/// </summary>
	const float NavBoundsHeadroom = 512f;

	static readonly Dictionary<Scene, PendingLocalBake> _pendingLocalBakes = new();

	sealed class PendingLocalBake
	{
		public BBox Bounds;
		public double ExecuteAt;
		public double FirstRequestedAt;
		/// <summary>A build piece was placed / removed. Spawn-settle and chunk-load requests are not structural.</summary>
		public bool Structural;
	}

	/// <summary>Hand-built scenes: a burst of placements becomes one full regenerate at most this long after the first.</summary>
	const double StructuralBatchMaxSeconds = 6.0;

	public static void EnsureBuildTraversalSettings( Scene scene )
	{
		if ( !scene.IsValid() )
			return;

		var navMesh = scene.NavMesh;
		if ( navMesh is null || !navMesh.IsEnabled )
			return;

		navMesh.EditorAutoUpdate = false;
		navMesh.IncludeStaticBodies = true;
		navMesh.IncludeKeyframedBodies = true;
		navMesh.DeferGeneration = false;
		// An unbuilt blueprint is walked through, by entities too — it must not carve the mesh.
		navMesh.ExcludedBodies.Add( BuildPiece.BlueprintTag );

		if ( navMesh.AgentMaxSlope < BuildTraversalMaxSlope )
			navMesh.AgentMaxSlope = BuildTraversalMaxSlope;

		if ( navMesh.AgentStepSize < BuildTraversalStepSize )
			navMesh.AgentStepSize = BuildTraversalStepSize;
	}

	/// <summary>
	/// Spawn / chunk load: queue a local tile bake (coalesced). Agents retry via
	/// <see cref="EntityBrain.OnNavBakeComplete"/> — do not sync-GenerateTiles per scav
	/// (that was hitching terrainTest ~once/sec while streaming + populating).
	/// </summary>
	public static void EnsureNavAroundPoint( Scene scene, Vector3 worldPos, float padding = 384f )
	{
		if ( !scene.IsValid() || !IsNavAuthority() )
			return;

		EnsureBuildTraversalSettings( scene );

		var navMesh = scene.NavMesh;
		if ( navMesh is null || !navMesh.IsEnabled )
			return;

		// An agent that still cannot get onto nav after a bake around it would ask again every settle /
		// recovery tick (0.45–1.5 s) forever — a full rebake (plus a scene-wide collider pass) about once
		// a second while the player stands still (Mark's terrainTest: steady "[BuildNav] rebake" lines and
		// a once-a-second hitch). Nothing changed there, so the same bake would give the same result.
		if ( WasRecentlyBaked( worldPos ) )
			return;

		var pad = Math.Max( 128f, padding );
		var bounds = new BBox(
			worldPos - new Vector3( pad, pad, pad ),
			worldPos + new Vector3( pad, pad, pad ) );

		ScheduleLocalBake( scene, bounds );

		// Remember the REQUEST box too, not only what finally bakes. Requests are coalesced into one
		// pending box and then clamped to MaxLocalBakeHalfExtent around the union's centre, so several
		// off-nav entities spread over a chunk each fell outside the box that actually baked, were never
		// counted as covered, and asked again every tick — a steady 0.85 s bake loop on terrainTest even
		// with the bake-side memory above (Mark's log, 2026-09-29).
		RememberRecentBake( bounds );
	}

	/// <summary>How long an executed local bake counts as fresh for <see cref="EnsureNavAroundPoint"/> requests inside it.</summary>
	const double RecentBakeSeconds = 30.0;
	const int RecentBakeMax = 64;
	static readonly List<(BBox Bounds, double At)> _recentBakes = new();

	static void RememberRecentBake( BBox bounds )
	{
		var now = Time.NowDouble;
		_recentBakes.RemoveAll( b => now - b.At > RecentBakeSeconds );
		if ( _recentBakes.Count >= RecentBakeMax )
			_recentBakes.RemoveAt( 0 );
		_recentBakes.Add( (bounds, now) );
	}

	static bool WasRecentlyBaked( Vector3 point )
	{
		var now = Time.NowDouble;
		for ( var i = 0; i < _recentBakes.Count; i++ )
		{
			var (b, at) = _recentBakes[i];
			if ( now - at <= RecentBakeSeconds
			     && point.x >= b.Mins.x && point.x <= b.Maxs.x
			     && point.y >= b.Mins.y && point.y <= b.Maxs.y
			     && point.z >= b.Mins.z && point.z <= b.Maxs.z )
				return true;
		}

		return false;
	}

	/// <summary>
	/// On alert: rebuild chase-corridor tiles from the live PhysicsWorld so static cubes/walls
	/// carve holes. Uses <see cref="NavMesh.GenerateTiles"/> (same path as walkable build pieces),
	/// not a fire-and-forget request against stale baked.navdata.
	/// </summary>
	public static void RefreshChaseCorridor( Scene scene, Vector3 from, Vector3 to )
	{
		if ( !scene.IsValid() || !IsNavAuthority() )
			return;

		EnsureBuildTraversalSettings( scene );

		var navMesh = scene.NavMesh;
		if ( navMesh is null || !navMesh.IsEnabled )
			return;

		var mins = Vector3.Min( from, to ) - new Vector3( ChaseCorridorPadding, ChaseCorridorPadding, ChaseCorridorPadding );
		var maxs = Vector3.Max( from, to ) + new Vector3( ChaseCorridorPadding, ChaseCorridorPadding, ChaseCorridorPadding );
		var bounds = ClampBakeBounds( new BBox( mins, maxs ) );

		// Alert path still needs live carve — only promote non-static solids (trees already Static).
		MarkSolidCollidersStaticInBounds( scene, bounds );

		var physics = scene.PhysicsWorld;
		if ( physics is not null )
		{
			RegenerateTilesFromPhysics( navMesh, physics, bounds );
			NotifyEnemiesNavUpdated( scene );
			return;
		}

		navMesh.RequestTilesGeneration( bounds );
	}

	/// <summary>Incremental rebuild of the tiles under <paramref name="bounds"/> from the live physics world.</summary>
	static void RegenerateTilesFromPhysics( NavMesh navMesh, PhysicsWorld physics, BBox bounds )
	{
		navMesh.GenerateTiles( physics, bounds );
	}

	/// <summary>How a hand-built scene rebuilds nav after a structure change — runtime A/B via `nav_mode`.</summary>
	public enum StructureRebakeMode
	{
		/// <summary>Whole-mesh Generate after a local unload. Known correct; one hitch per bake.</summary>
		Full,
		/// <summary>Unload + GenerateTiles for just the tiles around the change. Cheap if the engine rebuilds them from physics.</summary>
		Tiles,
		/// <summary>Unload + RequestTilesGeneration: the engine rebuilds those tiles incrementally over frames — no single hitch.</summary>
		Request
	}

	/// <summary>
	/// Default is Tiles: a synchronous GenerateTiles from live physics for just the tiles around the
	/// change (~20 ms) — the engine's "small nav update". Request mode was tried while a raid rebaked
	/// once a second (it builds across frames) but its tiles can come from the stale bake, which left
	/// walls uncarved and scavs running against them (Mark, 2026-09-23). Rebakes are rare now (only
	/// the wall someone is working on, the rest deferred), so the 20 ms is affordable. `nav_mode` for A/B.
	/// </summary>
	public static StructureRebakeMode RebakeMode = StructureRebakeMode.Tiles;

	/// <summary>Streamed terrain chunks coming online bake incrementally (RequestTilesGeneration) instead of a synchronous physics bake. Console <c>nav_stream_request 0|1</c>.</summary>
	public static bool StreamedChunksUseRequest = true;

	[ConCmd( "nav_stream_request" )]
	public static void ConCmdStreamRequest( string on = "1" )
	{
		StreamedChunksUseRequest = on != "0" && !string.Equals( on, "false", StringComparison.OrdinalIgnoreCase );
		Log.Info( $"[BuildNav] streamed chunk bakes: {(StreamedChunksUseRequest ? "incremental (RequestTilesGeneration)" : "synchronous (GenerateTiles from physics)")}" );
	}

	/// <summary>Pending verification of a tile rebake: the area must contain nav again once generation settles.</summary>
	static BBox _tileVerifyBounds;
	static double _tileVerifyAt = -1d;
	static Scene _tileVerifyScene;
	const double TileVerifyDelaySeconds = 1.5;

	static readonly HashSet<Scene> _liveNavScenes = new();
	static double _liveNavFirstTryAt = -1d;
	/// <summary>Hand-built scenes mesh only this far (units) around the player at load — 150 m — so a structure regenerate stays quick.</summary>
	const float HandBuiltNavBubbleUnits = 6000f;
	/// <summary>How long the load-time pass waits for a player pawn to centre the bubble on before using the scene origin.</summary>
	const double LiveNavPawnWaitSeconds = 15d;
	static readonly Dictionary<Scene, bool> _streamedScene = new();
	static double _fullRegenStartedAt = -1d;
	/// <summary>What <see cref="TickFullRegenTiming"/> reports: a tile rebake used to log as "full regenerate finished".</summary>
	static string _regenKind = "full regenerate";

	/// <summary>
	/// Drop scenes that have ended from the static per-scene tables. They used to be kept forever: every play session
	/// stayed alive in the editor, and a later code hotload tripped over their old-assembly components ("Couldn't
	/// resolve package.local.survivalgamebasics"), which left the cached basicplayer prefab's PlayerMovement with
	/// 40 zeroed tunings - walk ground angle 0 → 1°, so the pawn never grounded and skated (2026-11-11).
	/// </summary>
	static void PruneDeadScenes()
	{
		_liveNavScenes.RemoveWhere( s => s is null || !s.IsValid() );
		foreach ( var dead in _streamedScene.Keys.Where( s => s is null || !s.IsValid() ).ToList() )
			_streamedScene.Remove( dead );
		foreach ( var dead in _pendingLocalBakes.Keys.Where( s => s is null || !s.IsValid() ).ToList() )
			_pendingLocalBakes.Remove( dead );
		foreach ( var dead in _pendingGroupBakes.Keys.Where( s => s is null || !s.IsValid() ).ToList() )
			_pendingGroupBakes.Remove( dead );
		if ( _tileVerifyScene is not null && !_tileVerifyScene.IsValid() )
			_tileVerifyScene = null;
		if ( _bakeTickScene is not null && !_bakeTickScene.IsValid() )
			_bakeTickScene = null;
	}

	/// <summary>Streamed world (chunks bake their own tiles as they load) vs a hand-built scene.</summary>
	static bool IsStreamedScene( Scene scene )
	{
		if ( _streamedScene.TryGetValue( scene, out var streamed ) )
			return streamed;

		streamed = false;
		foreach ( var manager in scene.GetAllComponents<TerrainWorldManager>() )
		{
			if ( manager is not null && manager.IsValid() )
			{
				streamed = true;
				break;
			}
		}

		_streamedScene[scene] = streamed;
		return streamed;
	}

	/// <summary>
	/// Hand-built scenes: the only regenerate ever observed to carve placed walls or mesh an upper
	/// floor is a full <see cref="NavMesh.Generate"/> from physics — incremental GenerateTiles kept
	/// reporting paths through fresh walls even after every tile was live. So structure changes in
	/// those scenes regenerate the whole mesh (coalesced by the pending-bake batch). Streamed worlds
	/// keep tile bakes: a full generate there would rebuild every loaded chunk.
	/// Returns false when a generate is already running (the caller keeps its request pending).
	/// <paramref name="dropCaches"/> unloads every tile first. This is NOT optional for structure
	/// changes: Generate without it reuses each tile's cached heightfield, which predates the new
	/// pieces — nav_show then draws nothing on any build piece, not even a floor slab on the ground.
	/// The mesh is absent for the ~0.7 s the rebuild takes; settle requests are dropped in hand-built
	/// scenes so that gap cannot re-trigger a regenerate.
	/// </summary>
	/// <summary>
	/// <paramref name="unloadBounds"/>: which tiles to drop before generating. Generate rebuilds
	/// only MISSING tiles from physics and reuses every cached one (no unload: 0.7 s and stale — no
	/// mesh on any new piece; unload everything: correct but 6 s over this scene's 1 km² bounds).
	/// So a structure change unloads just the tiles around it and generates: correct and quick.
	/// Null = all tiles (load-time pass, nav_regen).
	/// </summary>
	static bool RegenerateFullFromPhysics( Scene scene, NavMesh navMesh, PhysicsWorld physics, string why, BBox? unloadBounds )
	{
		if ( navMesh.IsGenerating )
			return false;

		var bounds = navMesh.Bounds;
		if ( bounds.Size.LengthSquared < 1f )
		{
			Log.Warning( "[BuildNav] nav bounds are empty — mesh not initialised yet, skipping full regenerate" );
			return true;
		}

		var unload = unloadBounds ?? bounds;
		MarkSolidCollidersStaticInBounds( scene, unload );
		_fullRegenStartedAt = Time.NowDouble;
		_regenKind = "full regenerate";
		Log.Info( $"[BuildNav] regenerate from physics ({why}) — dropping tiles around {unload.Center} size {unload.Size}" );
		navMesh.UnloadTiles( unload );
		navMesh.Generate( physics );
		return true;
	}

	/// <summary>Logs how long a full regenerate took once <see cref="NavMesh.IsGenerating"/> clears. Ticked by <see cref="BuildNavBakeSystem"/>.</summary>
	/// <summary>
	/// After a tile rebake: the unloaded area must hold nav again. If GenerateTiles did not bring the
	/// tiles back (observed once while the mesh was still baked), fall back to a full regenerate and
	/// stay on Full for the session — a hole under an entity is worse than one hitch.
	/// </summary>
	public static void TickTileVerify( Scene scene )
	{
		if ( _tileVerifyAt < 0d || _tileVerifyScene != scene || !scene.IsValid() )
			return;

		var navMesh = scene.NavMesh;
		if ( navMesh is null || navMesh.IsGenerating || Time.NowDouble < _tileVerifyAt )
			return;

		_tileVerifyAt = -1d;
		// Sample a flattened slice of the bake area around ground level where the tiles were.
		var probe = new BBox(
			new Vector3( _tileVerifyBounds.Mins.x, _tileVerifyBounds.Mins.y, _tileVerifyBounds.Center.z - 300f ),
			new Vector3( _tileVerifyBounds.Maxs.x, _tileVerifyBounds.Maxs.y, _tileVerifyBounds.Center.z + 300f ) );
		var found = false;
		for ( var i = 0; i < 6 && !found; i++ )
			found = navMesh.GetRandomPoint( probe ).HasValue;

		if ( found )
			return;

		var physics = scene.PhysicsWorld;
		Log.Warning( "[BuildNav] tile rebake left its area without nav — falling back to full regenerate for this session (nav_mode full)" );
		RebakeMode = StructureRebakeMode.Full;
		if ( physics is not null )
			RegenerateFullFromPhysics( scene, navMesh, physics, "tile rebake verify failed", unloadBounds: _tileVerifyBounds );
	}

	public static void TickFullRegenTiming( Scene scene )
	{
		if ( _fullRegenStartedAt < 0d || !scene.IsValid() )
			return;

		var navMesh = scene.NavMesh;
		if ( navMesh is not null && navMesh.IsGenerating )
			return;

		Log.Info( $"[BuildNav] {_regenKind} finished in {Time.NowDouble - _fullRegenStartedAt:0.00}s" );
		_fullRegenStartedAt = -1d;
		NotifyEnemiesNavUpdated( scene );
	}

	/// <summary>
	/// Hand-built scenes: make sure nav exists within <paramref name="radius"/> of <paramref name="center"/>.
	/// The load-time bubble (<see cref="HandBuiltNavBubbleUnits"/> around the first pawn) ends where it
	/// ends — a base raid on a bed past its edge spawned raiders that could never get onto nav and just
	/// stood there. Grows the bounds to include the area and generates only the missing tiles (cached
	/// tiles are reused, nothing is unloaded). No-op when already covered and in streamed worlds, which
	/// bake tiles per chunk. Host, rare (raid start) — never per frame.
	/// </summary>
	public static void EnsureNavCoversArea( Scene scene, Vector3 center, float radius )
	{
		if ( !scene.IsValid() || !IsNavAuthority() || IsStreamedScene( scene ) )
			return;

		var navMesh = scene.NavMesh;
		var physics = scene.PhysicsWorld;
		if ( navMesh is null || !navMesh.IsEnabled || physics is null )
			return;

		var current = navMesh.Bounds;
		if ( current.Size.LengthSquared < 1f )
			return;

		var need = new BBox(
			new Vector3( center.x - radius, center.y - radius, current.Mins.z ),
			new Vector3( center.x + radius, center.y + radius, current.Maxs.z ) );
		var covered = current.Mins.x <= need.Mins.x && current.Mins.y <= need.Mins.y
		              && current.Maxs.x >= need.Maxs.x && current.Maxs.y >= need.Maxs.y;
		if ( covered )
			return;

		navMesh.CustomBounds = true;
		navMesh.Bounds = new BBox( Vector3.Min( current.Mins, need.Mins ), Vector3.Max( current.Maxs, need.Maxs ) );

		// The tile grid is laid out from the XY bounds (see EnsureNavBoundsCover): growing them and
		// generating only the new strips left that side without usable tiles — every raider from there
		// stood on no nav, or on tiles that never joined the old mesh (partial paths at ~900 u). The one
		// thing known to build a correct mesh here is the load-time full regenerate from physics, so
		// that is what a grown bubble gets: drop everything and rebuild (~0.5 s for this bubble; the
		// raid's first wave waits for IsGenerating to clear, so nothing spawns onto a half-built mesh).
		Log.Info( $"[BuildNav] nav grown to cover {center} ±{radius:0}u — full regenerate, bounds now {navMesh.Bounds.Mins} → {navMesh.Bounds.Maxs}" );
		if ( !navMesh.IsGenerating )
			RegenerateFullFromPhysics( scene, navMesh, physics, "nav grown for a raid", unloadBounds: null );
	}

	/// <summary>
	/// Host, once per scene: if this scene is not a streamed world (no <see cref="TerrainWorldManager"/>),
	/// regenerate the whole nav mesh from physics so no tile keeps a baked heightfield. Small
	/// hand-built scenes only — a streamed world builds its tiles live as chunks load anyway.
	/// </summary>
	public static bool EnsureLiveNavOnce( Scene scene )
	{
		PruneDeadScenes();
		if ( !scene.IsValid() || !IsNavAuthority() )
			return true;

		if ( _liveNavScenes.Contains( scene ) )
			return true;

		var navMesh = scene.NavMesh;
		var physics = scene.PhysicsWorld;
		if ( navMesh is null || !navMesh.IsEnabled || physics is null )
			return true;

		if ( IsStreamedScene( scene ) )
		{
			_liveNavScenes.Add( scene );
			return true;
		}

		// Nav data is still loading right after SceneLoaded — bounds read as empty. Retry later.
		if ( navMesh.Bounds.Size.LengthSquared < 1f )
			return false;

		// Bubble (per Mark): a test scene's whole-world bounds made every structure regenerate ~5 s.
		// Centre 150 m of nav on the first player; wait a little for one to spawn.
		if ( _liveNavFirstTryAt < 0d )
			_liveNavFirstTryAt = Time.NowDouble;

		var centre = Vector3.Zero;
		var havePawn = false;
		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is null || !vitals.GameObject.IsValid() )
				continue;

			centre = vitals.GameObject.WorldPosition;
			havePawn = true;
			break;
		}

		if ( !havePawn && Time.NowDouble - _liveNavFirstTryAt < LiveNavPawnWaitSeconds )
			return false;

		var current = navMesh.Bounds;
		navMesh.CustomBounds = true;
		navMesh.Bounds = new BBox(
			new Vector3( centre.x - HandBuiltNavBubbleUnits, centre.y - HandBuiltNavBubbleUnits, current.Mins.z ),
			new Vector3( centre.x + HandBuiltNavBubbleUnits, centre.y + HandBuiltNavBubbleUnits, current.Maxs.z ) );
		Log.Info( $"[BuildNav] hand-built scene: nav bubble ±{HandBuiltNavBubbleUnits:0}u around {(havePawn ? "the player" : "the origin")} {centre}" );

		_liveNavScenes.Add( scene );
		EnsureBuildTraversalSettings( scene );
		RegenerateFullFromPhysics( scene, navMesh, physics, "scene load — baked tiles become live", unloadBounds: null );
		return true;
	}

	/// <summary>
	/// Editor cubes default to Static=false (physics collision only). Build pieces force Static=true.
	/// Nav generation only includes Static/Keyframed bodies — so we promote solids before bake.
	/// Already-static colliders (terrain + vegetation) are skipped before GetBounds — critical with
	/// thousands of trees, or every bake hitch becomes a full-scene scan.
	/// </summary>
	static bool IsVehicleHierarchy( GameObject go )
	{
		for ( var p = go; p is not null && p.IsValid(); p = p.Parent )
		{
			if ( p.Tags.Has( Vehicle.VehicleTag ) )
				return true;
		}

		return false;
	}

	public static void MarkSolidCollidersStaticInBounds( Scene scene, BBox bounds )
	{
		if ( !scene.IsValid() )
			return;

		foreach ( var col in scene.GetAllComponents<Collider>() )
		{
			if ( col is null || !col.Enabled || !col.GameObject.IsValid() )
				continue;

			if ( col.IsTrigger )
				continue;

			// Fast path: vegetation / terrain chunks are already Static — never GetBounds them.
			if ( col is BoxCollider alreadyBox && alreadyBox.Static )
				continue;
			if ( col is ModelCollider alreadyModel && alreadyModel.Static )
				continue;
			if ( col is not BoxCollider and not ModelCollider )
				continue;

			var go = col.GameObject;
			if ( IsPawnOrEnemyHierarchy( go ) )
				continue;

			// Door leaves are keyframed on purpose (they swing) — nav already includes keyframed bodies.
			if ( go.Tags.Has( BuildDoor.LeafTag ) )
				continue;

			// Vehicles drive off; freezing their hull would nail them to the ground.
			if ( IsVehicleHierarchy( go ) )
				continue;

			var goBounds = go.GetBounds();
			if ( goBounds.Size.LengthSquared < 1f )
				goBounds = BBox.FromPositionAndSize( go.WorldPosition, 80f );

			if ( !BoundsOverlap( bounds, goBounds ) )
				continue;

			if ( col is BoxCollider box )
				box.Static = true;
			else if ( col is ModelCollider model )
				model.Static = true;
		}
	}

	static bool BoundsOverlap( BBox a, BBox b ) =>
		a.Mins.x <= b.Maxs.x && a.Maxs.x >= b.Mins.x
		&& a.Mins.y <= b.Maxs.y && a.Maxs.y >= b.Mins.y
		&& a.Mins.z <= b.Maxs.z && a.Maxs.z >= b.Mins.z;

	static bool IsPawnOrEnemyHierarchy( GameObject go )
	{
		for ( var current = go; current.IsValid(); current = current.Parent )
		{
			if ( current.Components.Get<PlayerVitals>() is not null )
				return true;
			if ( current.Components.Get<PlayerController>() is not null )
				return true;
			if ( current.Components.Get<EntityBrain>() is not null )
				return true;
			if ( current.Components.Get<EntityVitals>() is not null )
				return true;
			if ( current.Tags.Has( "enemy" ) || current.Tags.Has( "player" ) )
				return true;
		}

		return false;
	}

	public static void NotifyTerrainChunkLoaded( Scene scene, BBox chunkBounds )
	{
		if ( !scene.IsValid() || !IsNavAuthority() )
			return;

		EnsureBuildTraversalSettings( scene );
		ScheduleLocalBake( scene, chunkBounds );
	}

	/// <summary>
	/// Dug ground (Mark 2026-12-02: "make the nav rebake after some time so they can leave the area or chase other players
	/// back out the hole"): the area a voxel stroke changed is rebaked once no stroke has landed there for this long, so a
	/// tunnel being dug is not rebaked swing by swing (console <c>nav_dig_delay</c>).
	/// </summary>
	public static double DugGroundNavDelaySeconds = 10.0;
	/// <summary>Digging that never pauses (a player shaping a base) still rebakes at least this often.</summary>
	const double DugGroundMaxWaitSeconds = 45.0;
	/// <summary>Half extent cap of one dug-ground bake (units): a tunnel and its room, never half a chunk set.</summary>
	const float MaxDugBakeHalfExtent = 1600f;

	static readonly Dictionary<Scene, PendingLocalBake> _pendingDugBakes = new();

	/// <summary>Host: a voxel stroke changed the ground inside <paramref name="bounds"/> (engine units).</summary>
	public static void NotifyGroundEdited( Scene scene, BBox bounds )
	{
		if ( !scene.IsValid() || !IsNavAuthority() )
			return;

		var now = Time.NowDouble;
		if ( !_pendingDugBakes.TryGetValue( scene, out var pending ) )
		{
			pending = new PendingLocalBake { Bounds = bounds, FirstRequestedAt = now };
			_pendingDugBakes[scene] = pending;
		}
		else
			pending.Bounds = UnionBounds( pending.Bounds, bounds );

		pending.ExecuteAt = Math.Min( now + DugGroundNavDelaySeconds, pending.FirstRequestedAt + DugGroundMaxWaitSeconds );
	}

	[ConCmd( "nav_dig_delay" )]
	public static void ConCmdDugGroundDelay( float seconds = 10f )
	{
		DugGroundNavDelaySeconds = Math.Max( 0.5f, seconds );
		Log.Info( $"[BuildNav] dug ground rebakes {DugGroundNavDelaySeconds:0.#} s after the last stroke there (at most {DugGroundMaxWaitSeconds:0} s after the first)" );
	}

	/// <summary>
	/// The dug area's tiles again, from the voxel chunks' colliders (static, so the bake rasterises them). Incremental
	/// (<see cref="NavMesh.RequestTilesGeneration"/>, no hitch) and without an unload, so the old tiles stand until the new
	/// ones land. Entities are told so a digging scav can hand back to nav.
	/// </summary>
	static void TickDugGroundBake( Scene scene )
	{
		if ( !_pendingDugBakes.TryGetValue( scene, out var pending ) || Time.NowDouble < pending.ExecuteAt )
			return;

		var navMesh = scene.NavMesh;
		if ( navMesh is null || !navMesh.IsEnabled )
		{
			_pendingDugBakes.Remove( scene );
			return;
		}

		if ( navMesh.IsGenerating )
			return;

		_pendingDugBakes.Remove( scene );
		var b = pending.Bounds;
		var center = b.Center;
		var half = Vector3.Min( b.Size * 0.5f, new Vector3( MaxDugBakeHalfExtent ) );
		var bounds = new BBox( center - half, center + half );
		EnsureBuildTraversalSettings( scene );
		EnsureNavBoundsCover( navMesh, bounds );
		RememberRecentBake( bounds );
		Log.Info( $"[BuildNav] dug ground rebake around {bounds.Center} size {bounds.Size}" );
		navMesh.RequestTilesGeneration( bounds );
		NotifyEnemiesNavUpdated( scene );
	}

	static Scene _bakeTickScene;
	static double _bakeTickAt;

	/// <summary>Executes the coalesced local bake once its deadline passes. Ticked every frame by <see cref="BuildNavBakeSystem"/>.</summary>
	public static void TickPendingLocalBakes( Scene scene )
	{
		if ( !scene.IsValid() || !IsNavAuthority() )
			return;

		var now = Time.NowDouble;
		if ( _bakeTickScene == scene && now - _bakeTickAt < 1.0 / 30.0 )
			return;

		_bakeTickScene = scene;
		_bakeTickAt = now;

		TickDeferredRemovalBakes( scene );
		TickDugGroundBake( scene );
		TickGroupBakes( scene );

		if ( !_pendingLocalBakes.TryGetValue( scene, out var pending ) )
			return;

		if ( Time.NowDouble < pending.ExecuteAt )
			return;

		var navMesh = scene.NavMesh;
		if ( navMesh is null || !navMesh.IsEnabled )
		{
			_pendingLocalBakes.Remove( scene );
			return;
		}

		var physics = scene.PhysicsWorld;
		if ( physics is not null && !IsStreamedScene( scene ) )
		{
			if ( !pending.Structural )
			{
				_pendingLocalBakes.Remove( scene );
				return;
			}

			// One regenerate at a time — a request that lands mid-generate simply waits its turn.
			// Only the part inside the nav XY bounds: no nav generates outside them, so baking there gave an empty area, the
			// tile verify read that as a broken rebake and switched the session to full regenerates (the hub arena, 3 km
			// under the map and past the nav bubble: ~0.55 s on every layout stamp and clear).
			if ( !TryClipToNavXY( navMesh, ClampBakeBounds( pending.Bounds ), out var local ) )
			{
				_pendingLocalBakes.Remove( scene );
				LogOutsideNav( navMesh, $"structure change around {pending.Bounds.Center}" );
				NotifyEnemiesNavUpdated( scene );
				return;
			}

			EnsureNavBoundsCover( navMesh, local );
			switch ( RebakeMode )
			{
				case StructureRebakeMode.Tiles:
					if ( navMesh.IsGenerating )
						return;
					MarkSolidCollidersStaticInBounds( scene, local );
					_fullRegenStartedAt = Time.NowDouble;
					_regenKind = "tile regenerate";
					Log.Info( $"[BuildNav] tile regenerate (unload + GenerateTiles) around {local.Center} size {local.Size}" );
					navMesh.UnloadTiles( local );
					navMesh.GenerateTiles( physics, local );
					_pendingLocalBakes.Remove( scene );
					_tileVerifyBounds = local;
					_tileVerifyScene = scene;
					_tileVerifyAt = Time.NowDouble + TileVerifyDelaySeconds;
					return;
				case StructureRebakeMode.Request:
					MarkSolidCollidersStaticInBounds( scene, local );
					_fullRegenStartedAt = Time.NowDouble;
					_regenKind = "tile request";
					Log.Info( $"[BuildNav] tile request (unload + RequestTilesGeneration) around {local.Center} size {local.Size}" );
					navMesh.UnloadTiles( local );
					navMesh.RequestTilesGeneration( local );
					_pendingLocalBakes.Remove( scene );
					_tileVerifyBounds = local;
					_tileVerifyScene = scene;
					_tileVerifyAt = Time.NowDouble + TileVerifyDelaySeconds;
					return;
			}

			if ( RegenerateFullFromPhysics( scene, navMesh, physics, "structure changed", unloadBounds: local ) )
				_pendingLocalBakes.Remove( scene );
			return;
		}

		_pendingLocalBakes.Remove( scene );
		if ( !TryClipToNavXY( navMesh, ClampBakeBounds( pending.Bounds ), out var bounds ) )
		{
			LogOutsideNav( navMesh, $"rebake around {pending.Bounds.Center}" );
			return;
		}

		RememberRecentBake( bounds );
		MarkSolidCollidersStaticInBounds( scene, bounds );
		EnsureNavBoundsCover( navMesh, bounds );

		// Streamed terrain: chunks coming online once a second used to run a synchronous GenerateTiles from physics
		// (100-150 ms, the once-per-second hitch while flying at 55 m/s, perf_watch 2026-10-14). New ground has no
		// stale tiles to worry about, so the engine's incremental RequestTilesGeneration spreads it over frames.
		// nav_stream_request 0 restores the synchronous bake for A/B.
		var incremental = StreamedChunksUseRequest || physics is null;
		Log.Info( $"[BuildNav] rebake tiles {(incremental ? "incrementally" : "from physics")} around {bounds.Center} size {bounds.Size} (slope={navMesh.AgentMaxSlope} step={navMesh.AgentStepSize} height={navMesh.AgentHeight})" );
		if ( incremental )
			navMesh.RequestTilesGeneration( bounds );
		else
			RegenerateTilesFromPhysics( navMesh, physics, bounds );

		NotifyEnemiesNavUpdated( scene );
	}

	/// <summary>
	/// Raise the nav ceiling so tiles regenerated around a tall structure include it. Only the
	/// vertical extent grows: the tile grid is laid out from the XY bounds, and moving those would
	/// orphan every existing tile. Structure bakes are clipped to the XY bounds before they get here (<see cref="TryClipToNavXY"/>);
	/// the warning below is left for the dug-ground bake.
	/// </summary>
	static void EnsureNavBoundsCover( NavMesh navMesh, BBox bake )
	{
		var current = navMesh.Bounds;
		if ( current.Size.LengthSquared < 1f )
			return;

		var neededTop = bake.Maxs.z + NavBoundsHeadroom;
		var neededBottom = bake.Mins.z - 64f;
		var grow = neededTop > current.Maxs.z || neededBottom < current.Mins.z;
		if ( !grow )
			return;

		var mins = current.Mins.WithZ( Math.Min( current.Mins.z, neededBottom ) );
		var maxs = current.Maxs.WithZ( Math.Max( current.Maxs.z, neededTop ) );
		navMesh.CustomBounds = true;
		navMesh.Bounds = new BBox( mins, maxs );
		Log.Info( $"[BuildNav] nav bounds raised to z {mins.z:0}..{maxs.z:0} (was {current.Mins.z:0}..{current.Maxs.z:0}) so tiles above the baked ceiling can generate" );

		if ( bake.Mins.x < current.Mins.x || bake.Mins.y < current.Mins.y
		     || bake.Maxs.x > current.Maxs.x || bake.Maxs.y > current.Maxs.y )
			Log.Warning( $"[BuildNav] structure at {bake.Center} lies outside the nav XY bounds {current.Mins}..{current.Maxs} — no nav will generate there (needs a full regenerate: nav_regen)." );
	}

	/// <summary>Full regenerate with bounds grown by <paramref name="extraHeight"/> — console `nav_regen`; small scenes only.</summary>
	public static void RegenerateWithHeadroom( Scene scene, float extraHeight )
	{
		if ( !scene.IsValid() )
			return;

		var navMesh = scene.NavMesh;
		var physics = scene.PhysicsWorld;
		if ( navMesh is null || !navMesh.IsEnabled || physics is null )
			return;

		EnsureBuildTraversalSettings( scene );
		if ( !navMesh.CustomBounds )
		{
			var current = navMesh.Bounds;
			navMesh.CustomBounds = true;
			navMesh.Bounds = new BBox( current.Mins - Vector3.Up * 64f, current.Maxs + Vector3.Up * extraHeight );
		}

		RegenerateFullFromPhysics( scene, navMesh, physics, "nav_regen", unloadBounds: null );
	}

	/// <summary>
	/// True while the mesh is stale: a structural rebake is queued (debounce window) or a generate is
	/// running. Path results in this window are not trusted — a path through a wall placed a moment
	/// ago is not a leak to detour around, it is a mesh that has not caught up yet.
	/// </summary>
	public static bool IsNavStale( Scene scene )
	{
		if ( !scene.IsValid() )
			return false;

		if ( IsNavGenerating( scene ) )
			return true;

		if ( _pendingGroupBakes.ContainsKey( scene ) )
			return true;

		return _pendingLocalBakes.TryGetValue( scene, out var pending ) && pending.Structural;
	}

	/// <summary>Console A/B: unload + incremental GenerateTiles around <paramref name="center"/> instead of a full Generate.</summary>
	public static void RegenerateLocalTiles( Scene scene, Vector3 center, float halfExtent )
	{
		if ( !scene.IsValid() )
			return;

		var navMesh = scene.NavMesh;
		var physics = scene.PhysicsWorld;
		if ( navMesh is null || !navMesh.IsEnabled || physics is null )
			return;

		var bounds = new BBox( center - new Vector3( halfExtent ), center + new Vector3( halfExtent ) );
		MarkSolidCollidersStaticInBounds( scene, bounds );
		_fullRegenStartedAt = Time.NowDouble;
		_regenKind = "local tile regenerate";
		Log.Info( $"[BuildNav] local tile regenerate (unload + GenerateTiles) around {center} ±{halfExtent:0}" );
		navMesh.UnloadTiles( bounds );
		navMesh.GenerateTiles( physics, bounds );
	}

	public static bool IsNavGenerating( Scene scene )
	{
		if ( !scene.IsValid() )
			return false;

		var navMesh = scene.NavMesh;
		return navMesh is not null && navMesh.IsEnabled && navMesh.IsGenerating;
	}

	public static void OnBuildPieceChanged( Scene scene, GameObject pieceRoot )
	{
		if ( !scene.IsValid() || pieceRoot is null || !pieceRoot.IsValid() )
			return;

		EnsureBuildTraversalSettings( scene );

		var bounds = pieceRoot.GetBounds();
		if ( bounds.Size.LengthSquared < 1f )
			bounds = BBox.FromPositionAndSize( pieceRoot.WorldPosition, 120f );

		ScheduleLocalBake( scene, BuildPieceNavPolicy.ExpandForLocalBake( bounds ), structural: true );
		NotifyEnemiesStructureChanged( scene );
	}

	/// <summary>
	/// A piece was removed (hammer, collapse, entity damage) — rebake soon: this may open a route. <paramref name="removed"/>
	/// is the piece itself (already <c>Destroy()</c>ed, so no longer valid): its own claims are read straight from
	/// <see cref="BreachClaims.HasClaimants"/>, since <see cref="BreachClaims.AnyClaimNear"/> skips invalid pieces.
	/// </summary>
	public static void OnBuildPieceBoundsChanged( Scene scene, BBox bounds, BuildPiece removed = null )
	{
		if ( !scene.IsValid() )
			return;

		EnsureBuildTraversalSettings( scene );
		var local = BuildPieceNavPolicy.ExpandForLocalBake( bounds );

		// Per Mark (minimise rebakes): a removal rebakes at once only when it is a piece an entity is
		// hitting, or one next to it — that is the hole someone is waiting to walk through. Any other
		// removal just dirties its area; dirty areas are rebaked together later (DeferredRemovalSeconds).
		// The piece's own claims first (Mark 2026-12-28: "On raids the scav didnt know he knocked the wall down"): the
		// destroyed piece already reads invalid, so AnyClaimNear alone missed the very wall being hit.
		if ( BreachClaims.HasClaimants( removed ) || BreachClaims.AnyClaimNear( bounds, ClaimedNeighbourPadding ) )
		{
			ScheduleLocalBake( scene, local, urgent: true, structural: true );
			NotifyEnemiesStructureChanged( scene );
			return;
		}

		QueueDeferredRemovalBake( scene, local );
	}

	/// <summary>A removed piece this close (units) to a claimed piece counts as "the wall next to it" — one module plus a margin.</summary>
	const float ClaimedNeighbourPadding = 160f;
	/// <summary>Dirty (unclaimed) removals are rebaked together no sooner than this after the first one.</summary>
	const double DeferredRemovalSeconds = 8d;
	/// <summary>Then one dirty area at a time, this far apart — never a burst (the burst when the bed fell was the hitch).</summary>
	const double DeferredRemovalSpacingSeconds = 3d;
	static readonly Dictionary<Scene, List<BBox>> _deferredRemovals = new();
	static readonly Dictionary<Scene, double> _deferredFlushAt = new();

	static void QueueDeferredRemovalBake( Scene scene, BBox local )
	{
		if ( !_deferredRemovals.TryGetValue( scene, out var list ) )
		{
			list = new List<BBox>();
			_deferredRemovals[scene] = list;
			_deferredFlushAt[scene] = Time.NowDouble + DeferredRemovalSeconds;
		}

		// Merge into an overlapping dirty area so a wall of removals becomes one bake.
		for ( var i = 0; i < list.Count; i++ )
		{
			if ( BoundsOverlap( list[i], local ) )
			{
				list[i] = UnionBounds( list[i], local );
				return;
			}
		}

		list.Add( local );
	}

	/// <summary>One dirty area per tick, only while no structural bake is pending and the mesh is not generating.</summary>
	static void TickDeferredRemovalBakes( Scene scene )
	{
		if ( !_deferredRemovals.TryGetValue( scene, out var list ) || list.Count == 0 )
			return;

		if ( Time.NowDouble < _deferredFlushAt[scene] )
			return;

		if ( _pendingLocalBakes.TryGetValue( scene, out var pending ) && pending.Structural )
			return;

		if ( IsNavGenerating( scene ) )
			return;

		var area = list[0];
		list.RemoveAt( 0 );
		if ( list.Count == 0 )
		{
			_deferredRemovals.Remove( scene );
			_deferredFlushAt.Remove( scene );
		}
		else
			_deferredFlushAt[scene] = Time.NowDouble + DeferredRemovalSpacingSeconds;

		Log.Info( $"[BuildNav] deferred removal rebake around {area.Center} ({list.Count} dirty area(s) left)" );
		ScheduleLocalBake( scene, area, urgent: true, structural: true );
		NotifyEnemiesStructureChanged( scene );
	}

	public static void ScheduleObstacleBake( Scene scene, GameObject obstacle )
	{
		if ( !scene.IsValid() || obstacle is null || !obstacle.IsValid() )
			return;

		EnsureBuildTraversalSettings( scene );

		var bounds = obstacle.GetBounds();
		if ( bounds.Size.LengthSquared < 1f && obstacle.Parent.IsValid() )
			bounds = obstacle.Parent.GetBounds();

		if ( bounds.Size.LengthSquared < 1f )
			bounds = BBox.FromPositionAndSize( obstacle.WorldPosition, 160f );

		ScheduleLocalBake( scene, BuildPieceNavPolicy.ExpandForLocalBake( bounds ), structural: true );
	}

	static void ScheduleLocalBake( Scene scene, BBox bounds, bool urgent = false, bool structural = false )
	{
		if ( !IsNavAuthority() )
			return;

		// Hand-built scenes regenerate the whole mesh, and only when a piece actually changed. A
		// spawn-settle or chunk request there is noise — after the load-time generate the mesh
		// already covers the scene. (Treating those as regenerates put an off-nav entity into a
		// loop: settle → regenerate → tiles rebuilding → still off-nav → settle …)
		if ( !structural && scene.IsValid() && !IsStreamedScene( scene ) )
			return;

		var now = Time.NowDouble;
		var handBuilt = structural && !IsStreamedScene( scene );
		var batch = handBuilt ? (CheapRebake ? TileDebounceSeconds : StructuralDebounceSeconds) : LocalBakeBatchSeconds;
		var urgentDelay = handBuilt && CheapRebake ? TileUrgentSeconds : UrgentBakeSeconds;
		var deadline = now + (urgent ? urgentDelay : batch);
		if ( _pendingLocalBakes.TryGetValue( scene, out var pending ) )
		{
			pending.Bounds = pending.Bounds.Size.LengthSquared < 1f
				? bounds
				: UnionBounds( pending.Bounds, bounds );
			pending.Structural |= structural;

			if ( structural && !IsStreamedScene( scene ) )
			{
				// Debounce a building session into one regenerate, but never past the batch cap.
				pending.ExecuteAt = Math.Min( pending.FirstRequestedAt + (CheapRebake ? TileBatchMaxSeconds : StructuralBatchMaxSeconds), deadline );
				return;
			}

			// Keep the first deadline — resetting on every chunk load during streaming postpones bake
			// forever. An urgent request may only pull it earlier.
			if ( deadline < pending.ExecuteAt )
				pending.ExecuteAt = deadline;
			return;
		}

		_pendingLocalBakes[scene] = new PendingLocalBake
		{
			Bounds = bounds,
			ExecuteAt = deadline,
			FirstRequestedAt = now,
			Structural = structural
		};
	}

	/// <summary>
	/// <paramref name="bake"/> cut down to the nav mesh's XY bounds (Z untouched). False when it lies wholly outside them: no nav
	/// generates there, so there is nothing to rebake. Only fixed (<see cref="NavMesh.CustomBounds"/>) bounds clip: a hand-built
	/// scene's bubble (<see cref="EnsureLiveNavOnce"/>) or bounds <see cref="EnsureNavBoundsCover"/> already pinned. Engine-computed
	/// bounds (a streamed world that never pinned them) and bounds not set up yet leave the bake as it is, as before.
	/// </summary>
	static bool TryClipToNavXY( NavMesh navMesh, BBox bake, out BBox clipped )
	{
		clipped = bake;
		var nav = navMesh.Bounds;
		if ( !navMesh.CustomBounds || nav.Size.LengthSquared < 1f )
			return true;

		var minX = Math.Max( bake.Mins.x, nav.Mins.x );
		var minY = Math.Max( bake.Mins.y, nav.Mins.y );
		var maxX = Math.Min( bake.Maxs.x, nav.Maxs.x );
		var maxY = Math.Min( bake.Maxs.y, nav.Maxs.y );
		if ( minX >= maxX || minY >= maxY )
			return false;

		clipped = new BBox( new Vector3( minX, minY, bake.Mins.z ), new Vector3( maxX, maxY, bake.Maxs.z ) );
		return true;
	}

	static void LogOutsideNav( NavMesh navMesh, string what ) =>
		Log.Info( $"[BuildNav] {what} lies outside the nav XY bounds {navMesh.Bounds.Mins}..{navMesh.Bounds.Maxs} — no nav there, nothing to rebake" );

	// ── Group bakes ─────────────────────────────────────────────────────────────────────────────────

	/// <summary>A group of pieces placed or removed together (an arena layout): its own areas, baked in one tick.</summary>
	sealed class PendingGroupBake
	{
		public readonly List<BBox> Areas = new();
		public readonly List<string> What = new();
		public double ExecuteAt;
	}

	static readonly Dictionary<Scene, PendingGroupBake> _pendingGroupBakes = new();
	/// <summary>A removal's destroys land at the end of its frame — the group bake runs a few frames later.</summary>
	const double GroupBakeDelaySeconds = 0.15;

	/// <summary>
	/// Host: a whole group of build pieces went in or came out at once (an <see cref="ArenaLayoutStamper"/> layout stood up or
	/// cleared) — instead of one bake per piece. Each piece box is padded like a single placement and overlapping boxes merge,
	/// so the tiles rebuilt are exactly those under the pieces (a layout spread over 100 m is never one giant box, and never
	/// cut down to <see cref="MaxLocalBakeHalfExtent"/> either, which dropped the outer pieces of a coalesced bake). Areas
	/// outside the nav XY bounds are skipped. Runs in the mode the session uses (<see cref="RebakeMode"/>; a group in
	/// <c>nav_mode full</c> is one full regenerate). <paramref name="what"/> names the group in the log.
	/// </summary>
	public static void OnStructureGroupChanged( Scene scene, IReadOnlyList<BBox> pieceBounds, string what )
	{
		if ( !scene.IsValid() || !IsNavAuthority() || pieceBounds is null || pieceBounds.Count == 0 )
			return;

		EnsureBuildTraversalSettings( scene );
		if ( !_pendingGroupBakes.TryGetValue( scene, out var group ) )
		{
			group = new PendingGroupBake();
			_pendingGroupBakes[scene] = group;
		}

		foreach ( var bounds in pieceBounds )
		{
			if ( bounds.Size.LengthSquared >= 1f )
				MergeArea( group.Areas, BuildPieceNavPolicy.ExpandForLocalBake( bounds ) );
		}

		group.What.Add( what );
		group.ExecuteAt = Time.NowDouble + GroupBakeDelaySeconds;
		NotifyEnemiesStructureChanged( scene );
	}

	/// <summary>Add <paramref name="area"/> to <paramref name="areas"/>, merging it with every area it overlaps (and those with each other).</summary>
	static void MergeArea( List<BBox> areas, BBox area )
	{
		var merged = true;
		while ( merged )
		{
			merged = false;
			for ( var i = 0; i < areas.Count; i++ )
			{
				if ( !BoundsOverlap( areas[i], area ) )
					continue;

				area = UnionBounds( areas[i], area );
				areas.RemoveAt( i );
				merged = true;
				break;
			}
		}

		areas.Add( area );
	}

	/// <summary>The XY of <paramref name="bounds"/> as a full-height column (as <see cref="ClampBakeBounds"/>, without its XY cap).</summary>
	static BBox ToBakeColumn( BBox bounds )
	{
		var center = (bounds.Mins + bounds.Maxs) * 0.5f;
		var half = (bounds.Maxs - bounds.Mins) * 0.5f;
		half = half.WithZ( Math.Max( half.z, MaxLocalBakeHalfExtent ) );
		return new BBox( center - half, center + half );
	}

	/// <summary>Executes a pending group bake once its deadline passes and no generate is running. Ticked from <see cref="TickPendingLocalBakes"/>.</summary>
	static void TickGroupBakes( Scene scene )
	{
		if ( !_pendingGroupBakes.TryGetValue( scene, out var group ) || Time.NowDouble < group.ExecuteAt )
			return;

		var navMesh = scene.NavMesh;
		if ( navMesh is null || !navMesh.IsEnabled )
		{
			_pendingGroupBakes.Remove( scene );
			return;
		}

		if ( navMesh.IsGenerating )
			return;

		_pendingGroupBakes.Remove( scene );
		var what = string.Join( " + ", group.What );
		var areas = new List<BBox>( group.Areas.Count );
		var outside = 0;
		foreach ( var area in group.Areas )
		{
			if ( TryClipToNavXY( navMesh, ToBakeColumn( area ), out var clipped ) )
				areas.Add( clipped );
			else
				outside++;
		}

		if ( areas.Count == 0 )
		{
			LogOutsideNav( navMesh, $"{what}: all {outside} area(s)" );
			NotifyEnemiesNavUpdated( scene );
			return;
		}

		var union = areas[0];
		for ( var i = 1; i < areas.Count; i++ )
			union = UnionBounds( union, areas[i] );

		MarkSolidCollidersStaticInBounds( scene, union );
		EnsureNavBoundsCover( navMesh, union );

		var physics = scene.PhysicsWorld;
		var skipped = outside > 0 ? $"; {outside} area(s) outside the nav XY bounds skipped" : "";
		if ( physics is not null && !IsStreamedScene( scene ) && RebakeMode == StructureRebakeMode.Full )
		{
			// nav_mode full (by hand, or after a failed tile verify): one regenerate for the whole group, never one per piece.
			Log.Info( $"[BuildNav] {what}: {areas.Count} area(s) in one full regenerate (nav_mode full){skipped}" );
			RegenerateFullFromPhysics( scene, navMesh, physics, what, unloadBounds: union );
			return;
		}

		var watch = System.Diagnostics.Stopwatch.StartNew();
		string how;
		if ( physics is not null && !IsStreamedScene( scene ) )
		{
			var request = RebakeMode == StructureRebakeMode.Request;
			how = request ? "unload + RequestTilesGeneration" : "unload + GenerateTiles";
			foreach ( var area in areas )
			{
				navMesh.UnloadTiles( area );
				if ( request )
					navMesh.RequestTilesGeneration( area );
				else
					navMesh.GenerateTiles( physics, area );
			}

			_tileVerifyBounds = union;
			_tileVerifyScene = scene;
			_tileVerifyAt = Time.NowDouble + TileVerifyDelaySeconds;
		}
		else
		{
			var incremental = StreamedChunksUseRequest || physics is null;
			how = incremental ? "RequestTilesGeneration" : "GenerateTiles";
			foreach ( var area in areas )
			{
				RememberRecentBake( area );
				if ( incremental )
					navMesh.RequestTilesGeneration( area );
				else
					navMesh.GenerateTiles( physics, area );
			}
		}

		Log.Info( $"[BuildNav] {what}: tiles under {areas.Count} area(s) rebuilt ({how}) in {watch.Elapsed.TotalMilliseconds:0.0} ms{skipped}" );
		NotifyEnemiesNavUpdated( scene );
	}

	static BBox ClampBakeBounds( BBox bounds )
	{
		var center = (bounds.Mins + bounds.Maxs) * 0.5f;
		var half = (bounds.Maxs - bounds.Mins) * 0.5f;
		var max = MaxLocalBakeHalfExtent;
		// Full-height columns: a terrain-chunk rebake whose bounds stopped 2.5 m up regenerated the
		// tiles under a base without the stairs / roof geometry above that line in range, and the
		// polys entities had been climbing vanished until the next piece edit baked them back.
		half = new Vector3(
			Math.Min( half.x, max ),
			Math.Min( half.y, max ),
			max );
		return new BBox( center - half, center + half );
	}

	static BBox UnionBounds( BBox a, BBox b )
	{
		if ( a.Size.LengthSquared < 1f )
			return b;

		if ( b.Size.LengthSquared < 1f )
			return a;

		return new BBox(
			Vector3.Min( a.Mins, b.Mins ),
			Vector3.Max( a.Maxs, b.Maxs ) );
	}

	static void NotifyEnemiesStructureChanged( Scene scene )
	{
		foreach ( var brain in scene.GetAllComponents<EntityBrain>() )
		{
			if ( brain is null || !brain.Enabled || !brain.GameObject.IsValid() )
				continue;

			brain.OnStructureBlockerChanged();
		}
	}

	static void NotifyEnemiesNavUpdated( Scene scene )
	{
		foreach ( var brain in scene.GetAllComponents<EntityBrain>() )
		{
			if ( brain is null || !brain.Enabled || !brain.GameObject.IsValid() )
				continue;

			brain.OnNavBakeComplete();
		}
	}

	static bool IsNavAuthority()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return true;

		return scene.Network is not { Active: true } || Networking.IsHost;
	}
}
