namespace Survival;

/// <summary>
/// Host ground around every remote player (2026-12-14, Mark: "In the playtest I want players going far and wide and
/// having no issues"). The host is the authority for everything that falls, stands or is hit — building integrity,
/// drops, creatures, chopping / mining / picking (host traces and <see cref="WorldScatterIdentity"/> lookups), digging
/// (<see cref="HostVoxelBrush"/> needs the chunk loaded) — but it streamed terrain, colliders and scatter only around
/// its own camera: a client 200+ m away built on nothing (its walls fell), its drops fell through, its scavs had no
/// ground and its trees / rocks / sticks did not exist on the host.
///
/// Now, on the host of a networked session, every remote pawn (<see cref="PlayerMovement.WaterRippleMakers"/> proxies)
/// is a ground anchor: the chunks whose centres are within <see cref="RemotePlayerGroundRadiusMeters"/> + ¾ chunk of it
/// are loaded at full mesh detail with their collider on, their trees, landmarks, props, pickups and saplings planted,
/// their cliff columns built and (with <see cref="EntityPopulationAroundRemotePlayers"/>) their population scattered —
/// exactly what the host's own collision range gets. A chunk stays until it is a chunk further out (hysteresis). The
/// anchors are re-read every 0.5 s; the sets are rebuilt only once an anchor moved 8 m (or joined / left), and a stream
/// refresh runs only when the chunk sets changed. Remote chunks join the host's own stream sets, so loading, unloading,
/// remeshing and the in-flight / per-frame budgets are the existing ones (the host's own chunks keep their order:
/// the load and spawn queues sort by the nearest of host and remote distance).
///
/// The host must not SEE any of this: a chunk kept only for a remote player (outside the host's own keep ring) is
/// "ground only" — tagged <see cref="GroundOnlyTag"/>, which the host camera excludes from rendering (the tag is
/// inherited by the chunk's trees, rocks and pipes, and set on its voxel column), left out of the far tier's coverage,
/// the far-sink rectangle and the merged river surface, and never handed over by the far tree ring, so the far tiers
/// keep drawing that spot exactly as before. Pickups and saplings on any remote chunk stay enabled (so the host can find
/// them by key) and are tagged out of sight instead of switched off once they fade past their visible range.
///
/// Single player, clients and a host with nobody else connected: no anchors, nothing changes. Players more than
/// <see cref="RemoteAnchorMaxHeightMeters"/> above the ground (the hub, 3 km up) get none.
/// </summary>
public sealed partial class TerrainWorldManager
{
	[Property, Group( "Chunks" ), Title( "Remote Player Ground Radius (m)" ), Range( 0f, 256f ), Step( 8f ), Description( "Host only, networked: the ground around every OTHER player is loaded with collision, trees, rocks and pickups (full detail, invisible to the host) so their building, drops, creatures, chopping, mining, picking and digging work wherever they are. 96 m covers the grapple (60 m), building and melee reach and the creatures fighting them; up to 4×4 chunks per player. 0 = off (the old behaviour: only the host's own surroundings exist on the host). Mark 2026-12-14: players go far and wide." )]
	public float RemotePlayerGroundRadiusMeters { get; set; } = 96f;

	[Property, Group( "Entity Population" ), Title( "Populate Around Remote Players" ), Description( "Host only: chunks loaded for another player's ground (Remote Player Ground Radius) also get their biome population, camps and points of interest, as if the host were there. Off = creatures only ever spawn around the host (they still follow and wake for everyone)." )]
	public bool EntityPopulationAroundRemotePlayers { get; set; } = true;

	[Property, Group( "Chunks" ), ReadOnly, Title( "Remote Ground Anchors" )] public int RemoteGroundAnchorCount { get; private set; }
	[Property, Group( "Chunks" ), ReadOnly, Title( "Remote Ground Chunks" )] public int RemoteGroundChunkCount { get; private set; }

	/// <summary>Excluded from the host camera: a chunk (and its children) or a pickup that exists only for another player's ground.</summary>
	public const string GroundOnlyTag = "groundonly";

	const float RemoteGroundTickSeconds = 0.5f;
	/// <summary>An anchor must move this far (horizontal) before the chunk sets are rebuilt.</summary>
	const float RemoteAnchorMoveMeters = 8f;
	/// <summary>A player this far above the ground under them (the hub at 3 km, a high jump) holds no ground.</summary>
	const float RemoteAnchorMaxHeightMeters = 400f;

	/// <summary>Keep ring: chunk → horizontal distance (m) from its centre to the nearest remote anchor.</summary>
	readonly Dictionary<TerrainChunkCoord, float> _remoteDistance = new();
	readonly HashSet<TerrainChunkCoord> _remoteNeeded = new();
	readonly HashSet<TerrainChunkCoord> _remoteKeep = new();
	readonly HashSet<TerrainChunkCoord> _remoteNeededScratch = new();
	readonly HashSet<TerrainChunkCoord> _remoteKeepScratch = new();
	/// <summary>The host's own keep ring as of the last stream refresh (before the remote chunks were merged in).</summary>
	readonly HashSet<TerrainChunkCoord> _hostKeep = new();
	readonly List<Vector3> _remoteAnchors = new();
	readonly List<Vector3> _remoteAnchorsBuilt = new();
	float _remoteGroundTimer;
	bool _remoteRefreshPending;
	/// <summary>Some loaded chunk carries a remote flag (so the flag pass must run even once the anchors are gone).</summary>
	bool _remoteFlagsLive;
	/// <summary>The host camera has been told to skip <see cref="GroundOnlyTag"/> (kept on for the session).</summary>
	bool _groundOnlyCameraTag;

	static bool IsRemoteGroundHost() => Networking.IsActive && Networking.IsHost;

	/// <summary>Per frame, before the stream refresh: re-read the anchors twice a second and flag a refresh when the chunk sets changed.</summary>
	void TickRemoteGround()
	{
		if ( _groundOnlyCameraTag )
			KeepGroundOnlyOffCamera();

		_remoteGroundTimer -= Time.Delta;
		if ( _remoteGroundTimer > 0f )
			return;
		_remoteGroundTimer = RemoteGroundTickSeconds;

		CollectRemoteAnchors();
		RemoteGroundAnchorCount = _remoteAnchors.Count;
		if ( !RemoteAnchorsMoved() )
			return;

		_remoteAnchorsBuilt.Clear();
		_remoteAnchorsBuilt.AddRange( _remoteAnchors );
		RebuildRemoteGroundSets();
	}

	void CollectRemoteAnchors()
	{
		_remoteAnchors.Clear();
		if ( !IsRemoteGroundHost() || _loadSettings is null || _backend is null || RemotePlayerGroundRadiusMeters <= 0f )
			return;

		foreach ( var pawn in PlayerMovement.WaterRippleMakers )
		{
			if ( pawn is null || !pawn.IsValid() || !pawn.GameObject.IsValid() || !pawn.GameObject.IsProxy )
				continue;   // the host's own pawn: its camera streams already

			var meters = TerrainWorldUnits.EngineToMeters( pawn.GameObject.WorldPosition );
			var sample = _backend.Sample( _loadSettings, meters.x, meters.y );
			var groundZ = sample.IsInsideWorld ? sample.HeightMeters : _loadSettings.SeaLevelMeters;
			if ( meters.z - groundZ > RemoteAnchorMaxHeightMeters )
				continue;
			_remoteAnchors.Add( meters );
		}
	}

	bool RemoteAnchorsMoved()
	{
		if ( _remoteAnchors.Count != _remoteAnchorsBuilt.Count )
			return true;
		const float moveSq = RemoteAnchorMoveMeters * RemoteAnchorMoveMeters;
		for ( var i = 0; i < _remoteAnchors.Count; i++ )
		{
			var a = _remoteAnchors[i];
			var b = _remoteAnchorsBuilt[i];
			var dx = a.x - b.x;
			var dy = a.y - b.y;
			if ( (dx * dx) + (dy * dy) > moveSq )
				return true;
		}
		return false;
	}

	void RebuildRemoteGroundSets()
	{
		_remoteNeededScratch.Clear();
		_remoteKeepScratch.Clear();
		_remoteDistance.Clear();

		if ( _remoteAnchors.Count > 0 && _loadSettings is not null )
		{
			var chunkSize = Math.Max( 32f, ChunkSizeMeters );
			var worldRadius = _loadSettings.TotalWorldRadiusMeters;
			// Centre within radius + ¾ chunk: every point within the radius of the player lies on a loaded chunk.
			var need = Math.Max( 0f, RemotePlayerGroundRadiusMeters ) + (chunkSize * 0.75f);
			var keep = need + chunkSize;   // one chunk of hysteresis: walking along a border never thrashes
			var reach = (int)MathF.Ceiling( keep / chunkSize ) + 1;

			foreach ( var anchor in _remoteAnchors )
			{
				var center = TerrainChunkStreaming.WorldToChunkCoord( anchor.x, anchor.y, worldRadius, chunkSize );
				for ( var dy = -reach; dy <= reach; dy++ )
				{
					for ( var dx = -reach; dx <= reach; dx++ )
					{
						var coord = new TerrainChunkCoord( center.X + dx, center.Y + dy );
						if ( !TerrainChunkStreaming.IsChunkInsideWorld( coord, _loadSettings, chunkSize ) )
							continue;
						var distance = ChunkDistanceMeters( coord, anchor, worldRadius, chunkSize );
						if ( distance > keep )
							continue;
						if ( !_remoteDistance.TryGetValue( coord, out var nearest ) || distance < nearest )
							_remoteDistance[coord] = distance;
						_remoteKeepScratch.Add( coord );
						if ( distance <= need )
							_remoteNeededScratch.Add( coord );
					}
				}
			}
		}

		var changed = !_remoteNeeded.SetEquals( _remoteNeededScratch ) || !_remoteKeep.SetEquals( _remoteKeepScratch );
		_remoteNeeded.Clear();
		_remoteNeeded.UnionWith( _remoteNeededScratch );
		_remoteKeep.Clear();
		_remoteKeep.UnionWith( _remoteKeepScratch );
		RemoteGroundChunkCount = _remoteNeeded.Count;
		if ( _remoteKeep.Count > 0 )
			_groundOnlyCameraTag = true;
		if ( changed )
			_remoteRefreshPending = true;
	}

	/// <summary>True once (and clears it): the remote chunk sets changed since the last stream refresh.</summary>
	bool ConsumeRemoteRefresh()
	{
		var pending = _remoteRefreshPending;
		_remoteRefreshPending = false;
		return pending;
	}

	/// <summary>Inside a stream refresh, right after the host's own sets were collected: remember the host's keep ring, then add the remote chunks.</summary>
	void MergeRemoteGroundIntoStreamSets()
	{
		_hostKeep.Clear();
		_hostKeep.UnionWith( _streamKeep );
		if ( _remoteKeep.Count == 0 )
			return;
		_streamNeeded.UnionWith( _remoteNeeded );
		_streamKeep.UnionWith( _remoteKeep );
	}

	/// <summary>Inside a remote player's ground keep ring (loaded and held for them, full detail, colliders and scatter on).</summary>
	bool IsRemoteGround( TerrainChunkCoord coord ) => _remoteKeep.Count > 0 && _remoteKeep.Contains( coord );

	/// <summary>
	/// The distance the authority rules (collision range, tree / prop / sapling planting, cliff columns) read: the nearer of
	/// the host's own and the nearest remote anchor's. Without anchors it is the host distance, unchanged.
	/// </summary>
	float AuthorityDistance( TerrainChunkCoord coord, float hostDistanceMeters )
		=> _remoteDistance.Count > 0 && _remoteDistance.TryGetValue( coord, out var remote ) ? MathF.Min( hostDistanceMeters, remote ) : hostDistanceMeters;

	/// <summary>The distance the entity population rule reads: remote anchors count only with Populate Around Remote Players on.</summary>
	float PopulationDistance( TerrainChunkCoord coord, float hostDistanceMeters )
		=> EntityPopulationAroundRemotePlayers ? AuthorityDistance( coord, hostDistanceMeters ) : hostDistanceMeters;

	/// <summary>Mesh detail the vegetation rule reads: a remote chunk is always full detail (it is meshed that way too).</summary>
	int VegetationDetailVerts( TerrainChunkCoord coord, float lodDistanceMeters, float chunkSize )
		=> IsRemoteGround( coord ) ? Math.Clamp( ChunkVerticesPerSide, 4, 256 ) : ResolveChunkVerticesPerSide( lodDistanceMeters, chunkSize, useStreamLod: true );

	/// <summary>A loaded chunk the host camera must draw (the far tier, the far sink and the river surface stand in for the rest).</summary>
	bool IsNearChunkDrawn( TerrainChunkCoord coord ) => _loaded.TryGetValue( coord, out var entry ) && !entry.GroundOnly;

	/// <summary>Set every loaded chunk's remote / ground-only flags from the current sets (after the merge, before the stale pass).</summary>
	void ApplyRemoteGroundFlags()
	{
		if ( _remoteKeep.Count == 0 && !_remoteFlagsLive )
			return;

		var any = false;
		foreach ( var entry in _loaded.Values )
		{
			ApplyRemoteGroundFlags( entry );
			any |= entry.RemoteGround || entry.GroundOnly;
		}
		_remoteFlagsLive = any;
	}

	void ApplyRemoteGroundFlags( LoadedChunk entry )
	{
		var remote = IsRemoteGround( entry.Coord );
		entry.RemoteGround = remote;
		var groundOnly = remote && !_hostKeep.Contains( entry.Coord );
		if ( groundOnly != entry.GroundOnly )
			SetChunkGroundOnly( entry, groundOnly );
		if ( remote )
			_remoteFlagsLive = true;
	}

	/// <summary>Hide (or show again) a chunk that exists only for a remote player's ground.</summary>
	void SetChunkGroundOnly( LoadedChunk entry, bool groundOnly )
	{
		entry.GroundOnly = groundOnly;
		SetGroundOnlyTag( entry.GameObject, groundOnly );
		if ( entry.Voxel is { } column )
		{
			SetGroundOnlyTag( column.Root, groundOnly );
			if ( column.Old is { } old )
				SetGroundOnlyTag( old.Root, groundOnly );
		}
		_farDirty = true;   // the far ring reads GroundOnly (ChunkHasRealTrees): it draws this chunk's trees again, or hands them over
		if ( _riverSegmentsByChunk.ContainsKey( entry.Coord ) )
			_riverSurfaceDirty = true;
		_nearChunkRectAt = float.MinValue;
	}

	static void SetGroundOnlyTag( GameObject go, bool on )
	{
		if ( go is null || !go.IsValid() )
			return;
		if ( on )
			go.Tags.Add( GroundOnlyTag );
		else
			go.Tags.Remove( GroundOnlyTag );
	}

	void KeepGroundOnlyOffCamera()
	{
		var cam = ResolveStreamCamera();
		if ( cam.IsValid() && !cam.RenderExcludeTags.Has( GroundOnlyTag ) )
			cam.RenderExcludeTags.Add( GroundOnlyTag );
	}

	void ClearRemoteGround()
	{
		_remoteDistance.Clear();
		_remoteNeeded.Clear();
		_remoteKeep.Clear();
		_hostKeep.Clear();
		_remoteAnchors.Clear();
		_remoteAnchorsBuilt.Clear();
		_remoteRefreshPending = false;
		_remoteFlagsLive = false;
		RemoteGroundAnchorCount = 0;
		RemoteGroundChunkCount = 0;
	}

	/// <summary><c>terrain_remote_ground</c>: the host's ground anchors (every other player) and the chunks it holds for them.</summary>
	[ConCmd( "terrain_remote_ground" )]
	public static void ConCmdRemoteGround()
	{
		var scene = global::Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return;
		var manager = scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( manager is null || !manager.IsValid() )
		{
			Log.Warning( "[RemoteGround] needs a TerrainWorldManager in the scene" );
			return;
		}
		manager.LogRemoteGround();
	}

	void LogRemoteGround()
	{
		if ( !IsRemoteGroundHost() )
		{
			Log.Info( "[RemoteGround] not the host of a networked session: the host's own camera is the only ground anchor." );
			return;
		}

		int loaded = 0, groundOnly = 0, colliders = 0, trees = 0, props = 0, populated = 0, fullDetail = 0;
		foreach ( var entry in _loaded.Values )
		{
			if ( !entry.RemoteGround )
				continue;
			loaded++;
			if ( entry.GroundOnly ) groundOnly++;
			if ( entry.Collider is not null && entry.Collider.IsValid() && entry.Collider.Enabled ) colliders++;
			if ( entry.HasLargeTrees ) trees++;
			if ( entry.HasProps ) props++;
			if ( entry.HasEntityPopulation ) populated++;
			if ( entry.VerticesPerSide >= ChunkVerticesPerSide ) fullDetail++;
		}

		Log.Info( $"[RemoteGround] radius {RemotePlayerGroundRadiusMeters:0} m, {_remoteAnchors.Count} anchor(s), {_remoteNeeded.Count} chunks wanted ({_remoteKeep.Count} kept); loaded {loaded} (hidden from the host {groundOnly}, collider on {colliders}, trees {trees}, props {props}, full detail {fullDetail}, populated {populated}); population around remote players {(EntityPopulationAroundRemotePlayers ? "on" : "off")}." );
		foreach ( var anchor in _remoteAnchors )
		{
			var chunkSize = Math.Max( 32f, ChunkSizeMeters );
			var coord = _loadSettings is null ? default : TerrainChunkStreaming.WorldToChunkCoord( anchor.x, anchor.y, _loadSettings.TotalWorldRadiusMeters, chunkSize );
			var under = _loaded.TryGetValue( coord, out var e ) ? (e.Collider is not null && e.Collider.IsValid() && e.Collider.Enabled ? "ground with collision" : "ground, collider still off") : "no chunk yet";
			Log.Info( $"[RemoteGround]   anchor at {anchor.x:0}, {anchor.y:0}, {anchor.z:0} m — chunk {coord}: {under}" );
		}
	}
}
