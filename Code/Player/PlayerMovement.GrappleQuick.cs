using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Quick grapple (Mark 2026-12-23, playtest note: "Can we add a quick-grapple point to the 2 sides of the ship right in front
/// of the wings? If a player grapple that point it teleports them to the edge of the ship at that point and does an
/// auto-vault into the ship."). A hook on a <see cref="QuickGrapplePoint"/> is not a swing: the owner is pulled to the
/// point's hang spot just outside the edge over <see cref="QuickGrapplePullSeconds"/> (a quick pull rather than a hard pop),
/// then the ledge grab's pull-up vaults them over the edge onto the floor, both in the point's own frame, so a moving
/// Skiff carries the whole move with it. The rope lets go as the vault starts, like the ledge grab's.
/// <list type="bullet">
/// <item>Aim: the crosshair ray passing within <see cref="QuickGrapplePoint.AimAssistMeters"/> of a point in range and in
/// sight snaps the lock onto it, ahead of any other surface (<see cref="TryUpdateQuickGrappleAim"/>).</item>
/// <item>Host-authoritative like the hook: the owner names the point (its vehicle's id + its name, the same on every
/// machine), the host checks range / lockout / stamina with the grapple's own rules and sets the synced attach, tied to the
/// vehicle's body so every peer draws the rope to the eye; <see cref="GrappleQuickRootId"/> marks it as a quick hook.</item>
/// <item>The pull and the vault are owner motion like the swing and the ledge grab; the mantle clip is broadcast as for
/// the ledge grab, so every peer sees the vault.</item>
/// </list>
/// </summary>
partial class PlayerMovement
{
	/// <summary>How long the pull from the hook shot to the edge takes.</summary>
	[Property, Group( "Grapple Quick Point" ), Title( "Pull Time (s)" ), Range( 0.05f, 1f ), Step( 0.01f )]
	public float QuickGrapplePullSeconds { get; set; } = 0.2f;

	/// <summary>Host: a quick hook the owner never turned into a vault (a dropped packet, a client gone) lets go after this.</summary>
	const double QuickGrappleHostTimeoutSeconds = 2.5;

	/// <summary>Host-synced: the root (vehicle) of the <see cref="QuickGrapplePoint"/> this rope is on; empty = a normal hook.</summary>
	[Sync( SyncFlags.FromHost )] public Guid GrappleQuickRootId { get; private set; }

	/// <summary>Host-synced: that point's name under its root.</summary>
	[Sync( SyncFlags.FromHost )] public string GrappleQuickPointName { get; private set; } = string.Empty;

	/// <summary>The rope is on a quick-grapple point: no swing, no winch - a pull and a vault.</summary>
	public bool IsQuickGrappleAttach => GrappleAttached && GrappleQuickRootId != Guid.Empty;

	/// <summary>Owner: the pull to the edge is running (the vault after it is <see cref="IsLedgePulling"/>).</summary>
	public bool IsQuickGrapplePulling => _quickPullActive;

	/// <summary>Owner: the point the crosshair lock sits on this frame (null = a normal target or none).</summary>
	QuickGrapplePoint _aimQuickPoint;

	bool _quickPullActive;
	bool _quickPullHandled;
	double _quickPullStartedAt;
	QuickGrapplePoint _quickPullPoint;
	Vector3 _quickPullFromLocal;
	double _quickGrappleHostExpiresAt;

	// ----------------------------------------------------------------------------------------------------------- aim

	/// <summary>
	/// Owner, from <see cref="UpdateAimTrace"/>: the nearest usable point (along the crosshair ray) that the ray passes within
	/// its aim assist of, in grapple range and in sight. True = the lock is on it and the normal target search is skipped.
	/// </summary>
	bool TryUpdateQuickGrappleAim()
	{
		_aimQuickPoint = null;
		if ( QuickGrapplePoint.All.Count == 0 )
			return false;

		if ( !TryGetAimRayFromPlayer( out var eyeOrigin, out var dir ) )
			return false;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return false;

		// The same ray the normal aim casts: from the view camera through the crosshair.
		var cam = BuildViewCamera.Resolve( GameObject );
		var origin = cam.IsValid() ? cam.WorldPosition : eyeOrigin;
		if ( cam.IsValid() )
		{
			var rect = cam.ScreenRect;
			if ( rect.Width >= 1f && rect.Height >= 1f
			     && TryGetAimDirectionFromScreen( cam, new Vector2( rect.Left + rect.Width * 0.5f, rect.Top + rect.Height * 0.5f ), out var centerDir ) )
				dir = centerDir;
		}

		QuickGrapplePoint best = null;
		var bestAlong = float.MaxValue;
		var points = QuickGrapplePoint.All;
		for ( var i = 0; i < points.Count; i++ )
		{
			var p = points[i];
			if ( p is null || !p.IsValid() || p.Scene != scene || !p.IsUsable )
				continue;

			var at = p.WorldPosition;
			if ( !IsWithinGrappleRange( at ) )
				continue;

			var along = Vector3.Dot( at - origin, dir );
			if ( along <= 0f || along >= bestAlong )
				continue;

			var perp = (at - (origin + dir * along)).Length;
			if ( perp > TerrainWorldUnits.MetersToEngine( Math.Max( 0.05f, p.AimAssistMeters ) ) )
				continue;

			if ( !HasQuickGrappleLineOfSight( scene, origin, p ) )
				continue;

			best = p;
			bestAlong = along;
		}

		if ( best is null )
			return false;

		_aimQuickPoint = best;
		AimHitWorldPoint = best.WorldPosition;
		HasValidAimTarget = true;

		// Leave the normal lock so it re-picks once the ray moves off; keep the reticle's smoothing so it slides onto the eye.
		_hasStickyAim = false;
		_stickyAimObject = null;
		if ( cam.IsValid() && TryWorldToScreen( cam, AimHitWorldPoint, out var screen ) )
		{
			if ( !_displayAimScreenInit )
			{
				_displayAimScreen = screen;
				_displayAimScreenInit = true;
			}
			else
			{
				var t = 1f - MathF.Exp( -Math.Max( 1f, AssistLockSmooth ) * Math.Max( 1e-4f, Time.Delta ) );
				_displayAimScreen = Vector2.Lerp( _displayAimScreen, screen, t );
			}

			_aimHitScreenPoint = _displayAimScreen;
			_aimHitScreenValid = true;
		}

		return true;
	}

	/// <summary>
	/// Nothing solid between the view and the point - except the point's own vehicle right at the point (the hull under the
	/// eye) - so a ship behind a hill or a tree is not a target.
	/// </summary>
	bool HasQuickGrappleLineOfSight( Scene scene, Vector3 origin, QuickGrapplePoint point )
	{
		var at = point.WorldPosition;
		var tr = scene.Trace.Ray( origin, at )
			.IgnoreGameObjectHierarchy( GameObject )
			.Run();

		if ( !tr.Hit || tr.GameObject is null || !tr.GameObject.IsValid() )
			return true;

		var nearPoint = TerrainWorldUnits.MetersToEngine( 0.75f );
		if ( Vector3.DistanceBetween( tr.HitPosition, at ) <= nearPoint )
			return true;

		var root = point.NetworkRoot;
		return root.IsValid() && IsUnderGrappleRoot( tr.GameObject, root )
		       && Vector3.DistanceBetween( tr.HitPosition, at ) <= nearPoint * 2f;
	}

	// ---------------------------------------------------------------------------------------------------- the request

	/// <summary>Owner: fire at the locked point. Same stamina gate as <see cref="RequestAttach"/>.</summary>
	void RequestQuickGrapple( QuickGrapplePoint point )
	{
		var root = point.NetworkRoot;
		if ( root is null || !root.IsValid() )
			return;

		if ( AttachStaminaCost > 0f && _vitals is not null && !_vitals.CanAffordStamina( AttachStaminaCost ) )
		{
			if ( LogGrapple )
				Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: quick grapple failed - stamina." );
			return;
		}

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			ServerTryQuickGrapple( root.Id, point.PointName );
			return;
		}

		RpcRequestQuickGrapple( root.Id, point.PointName );
	}

	[Rpc.Host]
	void RpcRequestQuickGrapple( Guid rootId, string pointName )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		ServerTryQuickGrapple( rootId, pointName );
	}

	/// <summary>
	/// Host: the hook's own gates (attached, lockout, held, equipped, stamina), then a point that exists under that root, is
	/// usable and is in range (plus a little slack: the owner saw a moving ship a moment ago). The rope is tied to the body
	/// that carries the point, so it rides the Skiff on every machine.
	/// </summary>
	void ServerTryQuickGrapple( Guid rootId, string pointName )
	{
		if ( GrappleAttached || IsGrappleLockedOut() || IsHeldByPlayerGrapple || IsSeated )
			return;

		if ( !HasGrappleEquipped() )
			return;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var root = scene.IsValid() && rootId != Guid.Empty ? scene.Directory.FindByGuid( rootId ) : null;
		var point = QuickGrapplePoint.Find( root, pointName );
		if ( point is null || !point.IsUsable )
		{
			if ( LogGrapple )
				Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: host rejected quick grapple - no usable point '{pointName}'." );
			PlaytestLog.HostGrappleRejected( this, "quick point" );
			return;
		}

		var at = point.WorldPosition;
		var dist = Vector3.DistanceBetween( GameObject.WorldPosition, at );
		if ( dist > GetMaxRangeEngine() + TerrainWorldUnits.MetersToEngine( 3f ) )
		{
			if ( LogGrapple )
				Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: host rejected quick grapple - out of range ({TerrainWorldUnits.EngineToMeters( dist ):0.#} m)." );
			PlaytestLog.HostGrappleRejected( this, "quick range" );
			return;
		}

		if ( !HostTrySpendAttachStamina() )
		{
			PlaytestLog.HostGrappleRejected( this, "stamina" );
			return;
		}

		GrappleAttached = true;
		GrappleAttachWorldPoint = at;
		GrappleRopeLengthEngine = Math.Max( GetMinLengthEngine(), dist );
		ClearGrapplePlayerAttachState();
		ClearGrappleTowAttachState();
		ClearGrappleAnchorState();
		Components.Get<PlayerQuests>()?.HostReport( QuestEventIds.GrappleAttached );

		// Tied to what carries the eye (the Skiff's body), not to a world point: the rope follows the ship everywhere.
		var carrier = FindSimulatedBodyOnHierarchy( point.GameObject );
		var anchorGo = carrier ?? point.GameObject;
		SetGrappleAnchor( anchorGo, string.Empty, anchorGo.WorldTransform.PointToLocal( at ), ridesBody: carrier is not null );

		GrappleQuickRootId = rootId;
		GrappleQuickPointName = pointName ?? string.Empty;
		_quickGrappleHostExpiresAt = Time.NowDouble + QuickGrappleHostTimeoutSeconds;

		if ( LogGrapple )
			Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: attached (quick point '{pointName}') len={TerrainWorldUnits.EngineToMeters( dist ):0.##}m" );
		PlaytestLog.HostGrappleAttached( this, "quick point", dist );
	}

	/// <summary>Host: every attach and detach clears the quick marker (<c>ServerTryAttach</c>, <c>ServerDetach</c>).</summary>
	void ClearGrappleQuickAttachState()
	{
		GrappleQuickRootId = Guid.Empty;
		GrappleQuickPointName = string.Empty;
	}

	/// <summary>Host, each physics step: a quick hook that outlived its pull and vault lets go.</summary>
	void HostTickQuickGrappleTimeout()
	{
		if ( !GrappleAttached || GrappleQuickRootId == Guid.Empty )
			return;

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		if ( Time.NowDouble >= _quickGrappleHostExpiresAt )
			ServerDetach( "quick grapple timeout" );
	}

	// -------------------------------------------------------------------------------------------- the pull and vault

	/// <summary>
	/// Owner, each physics step before the rope: start the pull once per quick hook, move the pawn along it in the point's
	/// frame, and at its end hand over to the framed ledge pull (the vault), which lets go of the rope.
	/// </summary>
	void TickQuickGrapplePull( float dt )
	{
		if ( !IsQuickGrappleAttach )
		{
			_quickPullHandled = false;
			if ( _quickPullActive )
				EndQuickGrapplePull();
			return;
		}

		if ( !_quickPullHandled )
		{
			_quickPullHandled = true;
			TryStartQuickGrapplePull();
		}

		if ( !_quickPullActive )
			return;

		var point = _quickPullPoint;
		var body = ResolveGrappleBody();
		if ( IsHitReactionActive() || point is null || !point.IsValid() || !point.IsUsable || body is null || !body.IsValid() )
		{
			EndQuickGrapplePull();
			RequestDetach();
			return;
		}

		dt = Math.Max( 1e-4f, dt );
		var duration = Math.Max( 0.05f, QuickGrapplePullSeconds );
		var t = Math.Clamp( (float)((Time.NowDouble - _quickPullStartedAt) / duration), 0f, 1f );
		var eased = t * t * (3f - 2f * t);

		// The ship's own motion at the pawn, so it arrives moving with the hull and the vault starts from there.
		var frameVel = SampleLedgeFrameVelocity( point.GameObject, GameObject.WorldPosition, dt );
		var local = Vector3.Lerp( _quickPullFromLocal, point.HangLocal, eased );
		GameObject.WorldPosition = point.WorldTransform.PointToWorld( local );

		if ( body.Sleeping )
			body.Sleeping = false;
		body.Velocity = frameVel;

		_controller ??= Components.Get<PlayerController>();
		_controller?.PreventGrounding( 0.1f );

		if ( t < 1f )
			return;

		// At the edge: the auto-vault, the ledge grab's pull-up in the point's frame; it breaks the rope as it starts.
		_quickPullActive = false;
		StartFramedLedgePull( point.GameObject, point.CornerLocal, point.StandLocal + Vector3.Up * 1f, breakRope: true );
		if ( LogGrapple )
			Log.Info( $"[PlayerMovement.Grapple] {GameObject.Name}: quick grapple at the edge of '{point.PointName}' - vaulting in." );
	}

	void TryStartQuickGrapplePull()
	{
		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var root = scene.IsValid() ? scene.Directory.FindByGuid( GrappleQuickRootId ) : null;
		var point = QuickGrapplePoint.Find( root, GrappleQuickPointName );
		if ( point is null || IsLedgePulling || IsHitReactionActive() )
		{
			// Nothing to pull to here (the ship is gone on this machine): just let go.
			RequestDetach();
			return;
		}

		_quickPullPoint = point;
		_quickPullFromLocal = point.WorldTransform.PointToLocal( GameObject.WorldPosition );
		_quickPullStartedAt = Time.NowDouble;
		_quickPullActive = true;
		_autoReelIn = false;
		_ledgeFrameVelocityFrame = null;
	}

	void EndQuickGrapplePull()
	{
		_quickPullActive = false;
		_quickPullPoint = null;
	}
}
