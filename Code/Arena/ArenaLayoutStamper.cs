using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Host: stands one <see cref="ArenaLayoutData"/> up on the arena floor for a match and takes it down again afterwards
/// (Mark 2026-12-14: "they are added when a match starts and removed when it ends"). Owned by <see cref="ArenaSession"/>.
/// <list type="bullet">
/// <item>Every piece goes through <see cref="PoiSpawner.HostPlaceLayoutPiece"/> → <see cref="BuildAuthority.HostPlacePiece"/>, the
/// path a POI structure takes: a real <see cref="BuildPiece"/>, network-spawned to every client (late joiners too), nav-baked and
/// structurally solved. <see cref="BuildPiece.InWorldSave"/> stays false, so none of it is written to the world save.</item>
/// <item>The pieces stand on the arena floor (a static collider), so the structural solve grounds them; layouts are listed
/// bottom-up and stay well inside the wood budget (16 straight up), so nothing collapses. No decay system exists.</item>
/// <item>A few pieces a frame (<see cref="PiecesPerFrame"/>), so a 70-piece layout never lands as one hitch.</item>
/// <item>Nav: no piece queues its own bake. Once the whole layout stands, and once it is cleared, the layout's piece boxes go to
/// <see cref="BuildNavMeshSync.OnStructureGroupChanged"/> as one batch: only the tiles under the pieces are rebuilt, and nothing at
/// all where the nav mesh does not reach (a hand-built scene's nav bubble ends long before the hub, 3 km under the map).</item>
/// <item>A piece whose footprint comes within <see cref="ArenaLayoutCatalog.SpawnClearanceMeters"/> of a team or cameraman
/// spawn is skipped (logged), whatever the JSON says.</item>
/// <item>Pieces carry <see cref="PieceTag"/>; <see cref="BuildAuthority.TryDestroyBuildPiece"/> refuses those, so a hammer
/// cannot take arena cover down.</item>
/// <item>Removal destroys every piece with the bookkeeping a collapse uses (<see cref="BuildStructuralIntegrity.HostDestroyCollapsed"/>:
/// network destroy, grounded cache, snap cache; nav as one batch, above) and, one frame later when the destroys have landed, re-solves the
/// layout's bounds once, so anything a player built against the cover falls instead of floating.</item>
/// </list>
/// </summary>
public sealed class ArenaLayoutStamper
{
	/// <summary>On every stamped arena piece (host-side marker for the hammer refusal).</summary>
	public const string PieceTag = "arenalayout";

	/// <summary>Pieces stood up per frame while a layout is going in.</summary>
	public int PiecesPerFrame { get; set; } = 12;

	/// <summary>The layout standing (or going in) right now; empty = the floor is clear.</summary>
	public string ActiveLayoutId { get; private set; } = string.Empty;

	public int StandingCount => _pieces.Count;
	public bool IsPlacing => _pendingIndex < _pending.Count;

	readonly List<GameObject> _pieces = new();
	readonly List<PoiPieceData> _pending = new();
	int _pendingIndex;
	string _layoutId = string.Empty;
	Vector3 _floor;
	float _yaw;
	readonly List<Vector3> _keepClear = new();
	float _clearUnits;

	bool _resolvePending;
	BBox _resolveBounds;
	double _resolveAfter;

	/// <summary>Is this a piece an arena layout stamped? (Host; the hammer's demolish asks.)</summary>
	public static bool IsArenaPiece( GameObject pieceRoot ) =>
		pieceRoot is not null && pieceRoot.IsValid() && pieceRoot.Tags.Has( PieceTag );

	/// <summary>
	/// Host: clear whatever stands and start putting <paramref name="layout"/> down, origin on <paramref name="floorCentre"/>
	/// (the floor's surface under the arena centre), turned by <paramref name="yawDegrees"/>. <paramref name="keepClear"/> are
	/// the spawn points nothing may cover.
	/// </summary>
	public void HostBegin( Scene scene, ArenaLayoutData layout, Vector3 floorCentre, float yawDegrees, IReadOnlyList<Vector3> keepClear )
	{
		HostClear( scene );
		if ( layout is null || !scene.IsValid() )
			return;

		BuildNavMeshSync.EnsureBuildTraversalSettings( scene );
		ActiveLayoutId = layout.Id;
		_layoutId = layout.Id;
		_floor = floorCentre;
		_yaw = yawDegrees;
		_keepClear.Clear();
		if ( keepClear is not null )
			_keepClear.AddRange( keepClear );
		_clearUnits = TerrainWorldUnits.MetersToEngine( ArenaLayoutCatalog.SpawnClearanceMeters );
		_pending.Clear();
		_pending.AddRange( layout.Pieces );
		_pendingIndex = 0;
	}

	/// <summary>Host, every frame from the session: place the next few pieces; run the deferred re-solve after a removal.</summary>
	public void HostTick( Scene scene )
	{
		if ( !scene.IsValid() )
			return;

		if ( _resolvePending && Time.NowDouble > _resolveAfter )
		{
			_resolvePending = false;
			// The layout's own pieces are gone by now (engine destroys land at the end of the frame they were asked in).
			BuildStructuralIntegrity.HostOnRemoved( scene, _resolveBounds, null );
		}

		if ( !IsPlacing )
			return;

		var budget = Math.Max( 1, PiecesPerFrame );
		while ( budget-- > 0 && _pendingIndex < _pending.Count )
		{
			var index = _pendingIndex++;
			var row = _pending[index];
			if ( row is null || string.IsNullOrWhiteSpace( row.PieceId ) )
				continue;

			if ( CoversSpawn( row, out var spawnIndex ) )
			{
				Log.Warning( $"[Arena] Layout '{_layoutId}' piece {index} '{row.PieceId}' at ({row.X:0.#}, {row.Y:0.#}) m is within {ArenaLayoutCatalog.SpawnClearanceMeters:0.#} m of spawn {spawnIndex} - skipped." );
				continue;
			}

			if ( !PoiSpawner.HostPlaceLayoutPiece( scene, row, _floor, _yaw, $"Arena layout '{_layoutId}' piece {index}", out var spawned, rebakeNav: false ) )
				continue;

			spawned.Tags.Add( PieceTag );
			_pieces.Add( spawned );
		}

		if ( IsPlacing )
			return;

		Log.Info( $"[Arena] Layout '{_layoutId}' stands: {_pieces.Count}/{_pending.Count} pieces." );
		var standing = new List<BBox>( _pieces.Count );
		foreach ( var go in _pieces )
		{
			if ( go is not null && go.IsValid() )
				standing.Add( go.GetBounds() );
		}

		BuildNavMeshSync.OnStructureGroupChanged( scene, standing, $"arena layout '{_layoutId}' stood up" );
	}

	/// <summary>Host: take the layout down (match over, voided, or the session going away). Safe when nothing stands.</summary>
	public void HostClear( Scene scene )
	{
		_pending.Clear();
		_pendingIndex = 0;
		ActiveLayoutId = string.Empty;
		if ( _pieces.Count == 0 )
			return;

		var bounds = default( BBox );
		var any = false;
		var removedBounds = new List<BBox>( _pieces.Count );
		foreach ( var go in _pieces )
		{
			if ( go is null || !go.IsValid() )
				continue;

			var pieceBounds = go.GetBounds();
			bounds = any ? bounds.AddBBox( pieceBounds ) : pieceBounds;
			any = true;
			removedBounds.Add( pieceBounds );
			var piece = go.Components.Get<BuildPiece>();
			if ( piece is not null && scene.IsValid() )
				BuildStructuralIntegrity.HostDestroyCollapsed( scene, piece, rebakeNav: false );
			else
				go.Destroy();
		}

		var removed = _pieces.Count;
		_pieces.Clear();
		if ( !any )
			return;

		if ( scene.IsValid() )
			BuildNavMeshSync.OnStructureGroupChanged( scene, removedBounds, $"arena layout '{_layoutId}' cleared" );

		_resolvePending = true;
		_resolveBounds = bounds;
		_resolveAfter = Time.NowDouble;
		Log.Info( $"[Arena] Layout '{_layoutId}' cleared: {removed} pieces removed." );
	}

	/// <summary>Would this row's footprint (its flat half-diagonal) come within the clearance of a spawn?</summary>
	bool CoversSpawn( PoiPieceData row, out int spawnIndex )
	{
		spawnIndex = -1;
		if ( _keepClear.Count == 0 || _clearUnits <= 0f )
			return false;

		var size = BuildModuleDimensions.TryGetSizeMeters( row.PieceId, out var meters ) ? meters : new Vector3( 2f, 2f, 2f );
		var halfFlat = TerrainWorldUnits.MetersToEngine( 0.5f * MathF.Sqrt( size.x * size.x + size.y * size.y ) );
		var centre = _floor + PoiSpawner.ToWorldOffset( row.X, row.Y, 0f, Rotation.FromYaw( _yaw ) );
		for ( var i = 0; i < _keepClear.Count; i++ )
		{
			if ( (_keepClear[i] - centre).WithZ( 0f ).Length < _clearUnits + halfFlat )
			{
				spawnIndex = i;
				return true;
			}
		}

		return false;
	}
}
