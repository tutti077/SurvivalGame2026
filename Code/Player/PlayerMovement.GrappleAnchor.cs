using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Where a surface hook is tied, and when it lets go.
/// <para>Anchor rule (Mark 2026-12-15: "any time somebody grapples to a moving object ... they grapple to the moving
/// object and it's not just connected to some floating nothingness point where an object used to be ... the grapple
/// should always be stuck to the object not space"): at a surface attach the host picks the collider under the hook and
/// ties the rope to what carries it - an object id (<see cref="GrappleAnchorObjectId"/>), optionally one of its bones
/// (<see cref="GrappleAnchorBone"/>), and the hit in that frame (<see cref="GrappleAttachLocalOffset"/>). Every machine
/// re-evaluates the point from the live transform each time it is read (<see cref="ResolveGrappleAttachWorldPoint"/>),
/// so the owner's rope physics, the host's checks and every peer's drawn rope follow the object. What carries the hook:
/// the first ancestor with a simulated <see cref="Rigidbody"/> (the Skiff, a buggy, a loose prop: a ridden body, always
/// the tow rope of <see cref="ApplyGrappleRideRopeConstraint"/>); else a skinned model's nearest bone (a creature, a
/// boss, anything animated); else the collider's own object (a keyframed / scripted / animated object). A collider that
/// can never move (<see cref="Collider.Static"/>, terrain) keeps the fixed world point it always had. An object anchor
/// that is not a ridden body swings like a fixed anchor while it stands still and switches to the tow rope while it
/// moves (<see cref="TickGrappleAnchorMotion"/>).</para>
/// <para>Anchor loss (Mark 2026-12-02: "If a player grapples to something and then that thing is destroyed their grapple
/// should disconnect too. Like all rocks/trees/player built structures. Remove all grapples when teleporting."): the
/// host drops the rope the tick the anchor object is destroyed or switched off, its bone is gone, it is out of range,
/// or a few times a second when the collider under the hook is destroyed, switched off, or no longer sits under the
/// hook point (a felled tree swaps its trunk for the stump). The owner's rope stands down the moment its own copy of
/// the object goes, so it never pulls toward the empty spot while the host's detach is on its way; peers draw the
/// last point the object gave.</para>
/// <para>Teleport: any jump of the pawn the physics step cannot explain (dev teleport, pads, portals, respawn, cave
/// commands …) is seen on the movement driver itself, so no teleport path can forget it. It drops this pawn's rope and
/// the rope of anyone holding this pawn; the explicit <see cref="DetachGrappleForWorldTeleport"/> calls do the same.</para>
/// </summary>
partial class PlayerMovement
{
	/// <summary>Host-synced: the object a surface hook is tied to (<see cref="Guid.Empty"/> = a fixed world point). The hit in its frame is <see cref="GrappleAttachLocalOffset"/>.</summary>
	[Sync( SyncFlags.FromHost )] public Guid GrappleAnchorObjectId { get; private set; }

	/// <summary>Host-synced: a bone of the anchor object's <see cref="SkinnedModelRenderer"/> the hook rides (empty = the object's own transform).</summary>
	[Sync( SyncFlags.FromHost )] public string GrappleAnchorBone { get; private set; } = string.Empty;

	/// <summary>Host-synced: the anchor object is a simulated rigidbody (vehicle, prop) - always the tow rope.</summary>
	[Sync( SyncFlags.FromHost )] public bool GrappleAnchorRidesBody { get; private set; }

	/// <summary>The rope is tied to an object (ridden body, bone, moving object), not to a world point.</summary>
	public bool IsGrappleAnchorBound => GrappleAttached && GrappleAnchorObjectId != Guid.Empty;

	/// <summary>How far the surface may sit from the hook point before the anchor counts as gone (engine units, ≈0.75 m).</summary>
	const float GrappleAnchorDriftUnits = 30f;

	/// <summary>Probe box half size around the hook point when picking the anchor collider (engine units, ≈0.5 m).</summary>
	const float GrappleAnchorProbeUnits = 20f;

	/// <summary>Seconds between host collider checks (a cached collider read, not a world trace).</summary>
	const double GrappleAnchorCheckSeconds = 0.2;

	/// <summary>A driver-side jump this far past what the velocity explains is a teleport (engine units, ≈6 m).</summary>
	const float GrappleTeleportJumpUnits = 240f;

	/// <summary>An object anchor (not a ridden body) faster than this switches the rope to the tow rope (units/s, 1 m/s).</summary>
	const float GrappleAnchorMoveEnterSpeed = 40f;

	/// <summary>... and back to the fixed-anchor swing after this long under <see cref="GrappleAnchorMoveExitSpeed"/>.</summary>
	const double GrappleAnchorStillSeconds = 0.5;

	/// <summary>Units/s (0.5 m/s): below this an object anchor counts as standing still.</summary>
	const float GrappleAnchorMoveExitSpeed = 20f;

	/// <summary>Host: the collider the hook sits on; null = not tracked (player / tow hook, or nothing found).</summary>
	Collider _grappleAnchorCollider;

	/// <summary>Host: hook point to that collider's surface at attach, the baseline the drift is measured from.</summary>
	float _grappleAnchorBaseGap;

	double _nextGrappleAnchorCheckAt;

	// Resolve cache (every machine): the anchor object by id, its renderer for a bone anchor, the last point it gave.
	Guid _anchorCacheId;
	GameObject _anchorCacheGo;
	SkinnedModelRenderer _anchorCacheRenderer;
	bool _anchorSeenHere;
	Vector3 _anchorLastWorld;

	/// <summary>Driver: an object anchor (not a ridden body) is moving, so the rope is the tow rope.</summary>
	bool _anchorMovingMode;
	double _anchorStillSince;

	/// <summary>Driver: the anchor (id + offset) the motion history above belongs to.</summary>
	Guid _anchorMotionId;
	Vector3 _anchorMotionLocal;

	/// <summary>Driver: where the pawn stood at the previous physics step, for the teleport check.</summary>
	Vector3 _grappleTeleportLastPos;
	bool _grappleTeleportLastPosValid;

	/// <summary>
	/// Driver: a teleport dropped the rope, but the host's detach has not synced back yet. The rope constraint stands
	/// down meanwhile so it does not drag the pawn back to the old anchor.
	/// </summary>
	bool _grappleTeleportReleasePending;
	double _grappleTeleportReleaseUntil;

	enum GrappleAnchorLookup
	{
		/// <summary>The object (and bone) is here: the point is live.</summary>
		Found,
		/// <summary>This machine never had the object (a machine-local copy with its own id): the synced world point stands.</summary>
		NotHere,
		/// <summary>The object was here and is gone, switched off, or lost its bone: the anchor is gone.</summary>
		Lost,
	}

	/// <summary>
	/// The bound anchor's world point on this machine. <see cref="GrappleAnchorLookup.NotHere"/> answers the synced world
	/// point, <see cref="GrappleAnchorLookup.Lost"/> the last point the object gave (never a spot it left long ago).
	/// </summary>
	GrappleAnchorLookup LookupGrappleAnchorPoint( out Vector3 world )
	{
		var id = GrappleAnchorObjectId;
		if ( id != _anchorCacheId )
		{
			_anchorCacheId = id;
			_anchorCacheGo = null;
			_anchorCacheRenderer = null;
			_anchorSeenHere = false;
		}

		if ( !_anchorCacheGo.IsValid() )
		{
			var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
			_anchorCacheGo = scene.IsValid() ? scene.Directory.FindByGuid( id ) : null;
		}

		var go = _anchorCacheGo;
		var frame = default( Transform );
		var ok = go.IsValid() && go.Active;
		if ( ok )
		{
			var bone = GrappleAnchorBone;
			if ( string.IsNullOrEmpty( bone ) )
				frame = go.WorldTransform;
			else
			{
				if ( !_anchorCacheRenderer.IsValid() )
					_anchorCacheRenderer = go.Components.Get<SkinnedModelRenderer>();
				ok = _anchorCacheRenderer.IsValid() && _anchorCacheRenderer.TryGetBoneTransform( bone, out frame );
			}
		}

		if ( !ok )
		{
			world = _anchorSeenHere ? _anchorLastWorld : GrappleAttachWorldPoint;
			return _anchorSeenHere ? GrappleAnchorLookup.Lost : GrappleAnchorLookup.NotHere;
		}

		world = frame.PointToWorld( GrappleAttachLocalOffset );
		_anchorSeenHere = true;
		_anchorLastWorld = world;
		return GrappleAnchorLookup.Found;
	}

	/// <summary>The anchor object this machine had is gone: the driver's rope stands down until the host's detach lands.</summary>
	bool IsGrappleAnchorLostHere => IsGrappleAnchorBound && LookupGrappleAnchorPoint( out _ ) == GrappleAnchorLookup.Lost;

	/// <summary>The rope is solved as the tow rope right now: a ridden body, or an object anchor that is moving.</summary>
	bool UsesGrappleRideRope => IsGrappleAnchorBound && (GrappleAnchorRidesBody || _anchorMovingMode);

	/// <summary>
	/// Driver, each physics step with an object anchor (not a ridden body): switch to the tow rope while the anchor moves
	/// and back to the fixed-anchor swing once it has stood still for <see cref="GrappleAnchorStillSeconds"/> - only
	/// with the rope inside its length, so the hard sphere never snaps a stretched rope back in one step.
	/// </summary>
	void TickGrappleAnchorMotion( Vector3 anchorVel, float dist, float maxLen )
	{
		var speed = anchorVel.Length;
		if ( !_anchorMovingMode )
		{
			if ( speed > GrappleAnchorMoveEnterSpeed )
			{
				_anchorMovingMode = true;
				_anchorStillSince = double.MaxValue;
			}

			return;
		}

		if ( speed >= GrappleAnchorMoveExitSpeed )
		{
			_anchorStillSince = double.MaxValue;
			return;
		}

		if ( _anchorStillSince == double.MaxValue )
			_anchorStillSince = Time.NowDouble;
		if ( Time.NowDouble - _anchorStillSince >= GrappleAnchorStillSeconds && dist <= maxLen + 1f )
			_anchorMovingMode = false;
	}

	/// <summary>
	/// Host, once at attach (surface hooks; a player or tow hook has its own anchor): remember the collider under the
	/// hook so its loss drops the rope, and tie the rope to what carries that collider (see the class summary).
	/// </summary>
	void HostBindGrappleAnchor( Vector3 point )
	{
		_grappleAnchorCollider = null;
		_grappleAnchorBaseGap = 0f;
		_nextGrappleAnchorCheckAt = Time.NowDouble + GrappleAnchorCheckSeconds;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return;

		Collider best = null;
		var bestGap = float.MaxValue;
		var bestTagged = false;
		foreach ( var go in scene.FindInPhysics( BBox.FromPositionAndSize( point, GrappleAnchorProbeUnits * 2f ) ) )
		{
			if ( go is null || !go.IsValid() || go.Root == GameObject.Root )
				continue;
			if ( TryGetGrapplePlayerRoot( go, out _ ) )
				continue;

			var tagged = HierarchyHasGrappleTag( go );
			// Children too: the query names the object that owns the physics body, whose colliders may sit on its
			// children (the Skiff's colliders are all on its Part_* children).
			foreach ( var col in go.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( col is null || !col.IsValid() || !col.Active || col.IsTrigger )
					continue;

				var gap = Vector3.DistanceBetween( col.FindClosestPoint( point ), point );
				// A grapple-tagged surface (tree, rock, build piece, vehicle) wins over untagged ground beside it.
				if ( bestTagged && !tagged )
					continue;
				if ( tagged == bestTagged && gap >= bestGap )
					continue;

				best = col;
				bestGap = gap;
				bestTagged = tagged;
			}
		}

		if ( best is null )
			return;

		_grappleAnchorCollider = best;
		_grappleAnchorBaseGap = bestGap;
		HostTieGrappleAnchor( best, point );
		if ( LogGrapple )
			Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: anchor collider '{best.GameObject.Name}' (gap {bestGap:0.#}u), {DescribeGrappleAnchor()}." );
	}

	/// <summary>Host: tie the rope to whatever carries <paramref name="col"/> (ridden body, bone, the object) - or leave the world point.</summary>
	void HostTieGrappleAnchor( Collider col, Vector3 point )
	{
		var body = FindSimulatedBodyOnHierarchy( col.GameObject );
		if ( body is not null )
		{
			SetGrappleAnchor( body, string.Empty, body.WorldTransform.PointToLocal( point ), ridesBody: true );
			return;
		}

		// Static colliders never move (rocks, build pieces on the ground, terrain, cave walls): a world point, as always.
		if ( col.Static || HierarchyHasTag( col.GameObject, TerrainWorldManager.TerrainTag ) )
			return;

		if ( TryFindNearestAnchorBone( col.GameObject, point, out var renderer, out var bone, out var boneFrame ) )
		{
			SetGrappleAnchor( renderer.GameObject, bone, boneFrame.PointToLocal( point ), ridesBody: false );
			return;
		}

		SetGrappleAnchor( col.GameObject, string.Empty, col.GameObject.WorldTransform.PointToLocal( point ), ridesBody: false );
	}

	void SetGrappleAnchor( GameObject go, string bone, Vector3 local, bool ridesBody )
	{
		GrappleAnchorObjectId = go.Id;
		GrappleAnchorBone = bone ?? string.Empty;
		GrappleAnchorRidesBody = ridesBody;
		GrappleAttachLocalOffset = local;
	}

	/// <summary>
	/// The bone nearest <paramref name="point"/> of the skinned model on <paramref name="go"/> (its own or a child's
	/// renderer: a creature's capsule on the root, its body model on a child) or on the nearest ancestor that has one
	/// (a collider parented to a bone). Once at attach.
	/// </summary>
	static bool TryFindNearestAnchorBone( GameObject go, Vector3 point, out SkinnedModelRenderer renderer, out string bone, out Transform frame )
	{
		bone = null;
		frame = default;
		renderer = go.Components.Get<SkinnedModelRenderer>( FindMode.EnabledInSelfAndDescendants );
		for ( var cur = go.Parent; !renderer.IsValid() && cur is not null && cur.IsValid(); cur = cur.Parent )
			renderer = cur.Components.Get<SkinnedModelRenderer>();

		if ( !renderer.IsValid() || renderer.Model is null )
			return false;

		var bestDist = float.MaxValue;
		foreach ( var b in renderer.Model.Bones.AllBones )
		{
			if ( b is null || !renderer.TryGetBoneTransform( b.Name, out var tx ) )
				continue;

			var d = Vector3.DistanceBetween( tx.Position, point );
			if ( d >= bestDist )
				continue;

			bestDist = d;
			bone = b.Name;
			frame = tx;
		}

		return bone is not null;
	}

	/// <summary>The object that moves this one: the first ancestor (or itself) with an enabled, simulated rigidbody.</summary>
	static GameObject FindSimulatedBodyOnHierarchy( GameObject go )
	{
		for ( var cur = go; cur is not null && cur.IsValid(); cur = cur.Parent )
		{
			var body = cur.Components.Get<Rigidbody>();
			if ( body is not null && body.Enabled && body.MotionEnabled )
				return cur;
		}

		return null;
	}

	static bool HierarchyHasGrappleTag( GameObject go ) => HierarchyHasTag( go, GrappleSurfaceTag );

	static bool HierarchyHasTag( GameObject go, string tag )
	{
		for ( var cur = go; cur is not null && cur.IsValid(); cur = cur.Parent )
		{
			if ( cur.Tags.Has( tag ) )
				return true;
		}

		return false;
	}

	void ClearGrappleAnchorState()
	{
		_grappleAnchorCollider = null;
		_grappleAnchorBaseGap = 0f;
		GrappleAnchorObjectId = Guid.Empty;
		GrappleAnchorBone = string.Empty;
		GrappleAnchorRidesBody = false;
	}

	/// <summary>
	/// Host tick: the anchor object is gone, switched off or lost its bone (every tick: one cached lookup), or out of
	/// reach; the collider under the hook was destroyed, switched off, or no longer sits under the hook point (every
	/// <see cref="GrappleAnchorCheckSeconds"/>).
	/// </summary>
	void TickGrappleAnchorValidity()
	{
		if ( !GrappleAttached )
			return;

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		var anchor = ResolveGrappleAttachWorldPoint();
		if ( GrappleAnchorObjectId != Guid.Empty )
		{
			if ( LookupGrappleAnchorPoint( out anchor ) != GrappleAnchorLookup.Found )
			{
				ServerDetach( "anchor object lost" );
				return;
			}

			var reach = Math.Max( GetMaxRangeEngine(), GetHardMaxLengthEngine() ) * 1.25f;
			if ( Vector3.DistanceBetween( GameObject.WorldPosition, anchor ) > reach )
			{
				ServerDetach( "anchor object out of range" );
				return;
			}
		}

		if ( _grappleAnchorCollider is null || Time.NowDouble < _nextGrappleAnchorCheckAt )
			return;

		_nextGrappleAnchorCheckAt = Time.NowDouble + GrappleAnchorCheckSeconds;

		var col = _grappleAnchorCollider;
		if ( !col.IsValid() || !col.Active )
		{
			ServerDetach( "anchor destroyed" );
			return;
		}

		// A bone swings away from the collider under it (a creature's capsule): only the object and bone checks above count.
		if ( !string.IsNullOrEmpty( GrappleAnchorBone ) )
			return;

		if ( Vector3.DistanceBetween( col.FindClosestPoint( anchor ), anchor ) > _grappleAnchorBaseGap + GrappleAnchorDriftUnits )
			ServerDetach( "anchor gone" );
	}

	/// <summary><c>grapple_anchor</c>: where the rope is tied as this machine sees it, the point, and the rope kind (driver only).</summary>
	internal string DescribeGrappleAnchorForConsole()
	{
		var at = ResolveGrappleAttachWorldPoint();
		var rope = IsLocalMovementDriver() ? (UsesGrappleRideRope ? ", tow rope" : ", fixed-anchor swing") : string.Empty;
		return $"{DescribeGrappleAnchor()} at ({at.x:0}, {at.y:0}, {at.z:0}){rope}";
	}

	/// <summary>One line on where the rope is tied, for logs and <c>grapple_anchor</c>.</summary>
	string DescribeGrappleAnchor()
	{
		if ( !GrappleAttached )
			return "not attached";
		if ( IsPlayerGrappleAttach )
			return $"player {GrappleAttachPlayerId}";
		if ( IsTowGrappleAttach )
			return $"tow {GrappleAttachTowId}";
		if ( GrappleAnchorObjectId == Guid.Empty )
			return "world point (static)";

		var lookup = LookupGrappleAnchorPoint( out _ );
		var name = _anchorCacheGo.IsValid() ? _anchorCacheGo.Name : GrappleAnchorObjectId.ToString();
		var kind = GrappleAnchorRidesBody ? "ridden body" : string.IsNullOrEmpty( GrappleAnchorBone ) ? "object" : $"bone '{GrappleAnchorBone}'";
		return $"{kind} on '{name}' ({lookup})";
	}

	/// <summary>
	/// Driver, every physics step before the rope constraint: a jump the velocity cannot explain is a teleport, and a
	/// teleport drops every rope this pawn is part of.
	/// </summary>
	void TickGrappleTeleportCheck( float dt )
	{
		if ( _grappleTeleportReleasePending && (!GrappleAttached || Time.NowDouble >= _grappleTeleportReleaseUntil) )
			_grappleTeleportReleasePending = false;

		var pos = GameObject.WorldPosition;
		var hadLast = _grappleTeleportLastPosValid;
		var last = _grappleTeleportLastPos;
		_grappleTeleportLastPos = pos;
		_grappleTeleportLastPosValid = true;

		// The quick grapple's pull moves the pawn by position on purpose (PlayerMovement.GrappleQuick.cs).
		if ( !hadLast || !(GrappleAttached || IsHeldByPlayerGrapple) || IsQuickGrapplePulling )
			return;

		var speed = ResolveGrappleBody()?.Velocity.Length ?? 0f;
		if ( Vector3.DistanceBetween( pos, last ) <= speed * Math.Max( dt, 1e-3f ) * 2f + GrappleTeleportJumpUnits )
			return;

		if ( LogGrapple )
			Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: teleport seen ({TerrainWorldUnits.EngineToMeters( Vector3.DistanceBetween( pos, last ) ):0.#} m jump) - dropping ropes." );
		DetachGrappleForWorldTeleport();
	}

	/// <summary>
	/// Every teleport: drop this pawn's rope and the rope of anyone holding it, so nobody is yanked back across the world.
	/// Safe from any peer - a client asks the host.
	/// </summary>
	public void DetachGrappleForWorldTeleport()
	{
		if ( !GrappleAttached && !IsHeldByPlayerGrapple )
			return;

		if ( GrappleAttached && IsLocalMovementDriver() )
		{
			_grappleTeleportReleasePending = true;
			_grappleTeleportReleaseUntil = Time.NowDouble + 1.0;
		}

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			HostDropGrapplesForTeleport();
			return;
		}

		RpcRequestDropGrapplesForTeleport();
	}

	[Rpc.Host]
	void RpcRequestDropGrapplesForTeleport()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostDropGrapplesForTeleport();
	}

	void HostDropGrapplesForTeleport()
	{
		ServerDetach( "teleport" );

		if ( GrappledByPlayerId != Guid.Empty
		     && TryResolveGrapplePlayerTarget( GrappledByPlayerId, out var holderGo )
		     && holderGo.Components.Get<PlayerMovement>() is { } holder
		     && holder.GrappleAttachPlayerId == GameObject.Id )
			holder.ServerDetach( "target teleported" );
	}

	/// <summary>The driver's own constraint stands down between a teleport and the host's detach arriving.</summary>
	bool IsGrappleTeleportReleasePending => _grappleTeleportReleasePending;

	/// <summary><c>grapple_test</c> only: the rope is solved as the tow rope right now (ridden body, or a moving object anchor).</summary>
	internal bool TestUsesGrappleRideRope => UsesGrappleRideRope;

	/// <summary><c>grapple_test</c> only: the host's anchor collider for this rope (null = untracked).</summary>
	internal Collider TestGrappleAnchorCollider => _grappleAnchorCollider;

	/// <summary>
	/// <c>grapple_test</c> only: lend this pawn a grapple and run the host attach a client's <c>RpcRequestAttach</c> runs
	/// at a point on a fixed surface. True = hooked.
	/// </summary>
	internal bool TestHostHookSurface( Vector3 point )
	{
		_grappleWasEquippedForControlPrompt = true;
		HostSetEventGrappleLoan( true );
		ServerTryAttach( point );
		return GrappleAttached && !IsMovingTargetAttach;
	}

	/// <summary><c>grapple_test</c> only: set the rope length on the host, as if paid out.</summary>
	internal void TestHostSetRopeLength( float lengthEngine ) =>
		GrappleRopeLengthEngine = Math.Clamp( lengthEngine, GetMinLengthEngine(), GetHardMaxLengthEngine() );

	/// <summary><c>grapple_test</c> only: run the anchor check now instead of on its next 0.2 s slot.</summary>
	internal void TestTickGrappleAnchorNow()
	{
		_nextGrappleAnchorCheckAt = 0;
		TickGrappleAnchorValidity();
	}
}
