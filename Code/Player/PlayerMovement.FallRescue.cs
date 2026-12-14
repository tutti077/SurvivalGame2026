using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Players never stay lost in the ground or under the world (row 226, Mark 2026-12-14: "Mess around with underground
/// digging and building dirt to ensure my players dont get lost in space"; yes to a fall rescue, "plus an Unstuck button
/// on the dev tools page of settings -> teleport to spawn, once per world load").
/// <list type="bullet">
/// <item><b>Fall rescue</b> (host, every pawn, once every <see cref="FallRescueCheckSeconds"/>): a pawn is lost when the
/// ground is solid at its feet, at its chest AND <see cref="FallRescueBuriedHeadroomMeters"/> over its feet (fell through
/// a terrain collider, buried by a stroke) on two checks in a row, or when there is no ground loaded under it at all and it
/// is under <see cref="FallRescueLostBelowMeters"/> (fell off the world). It is put on top of the ground at its own xy -
/// the first upward-facing surface a ray finds from 40 m over it, so a roof over the spot counts - or, when that is
/// unknown or it was rescued less than <see cref="FallRescueRepeatSeconds"/> ago, at its spawn (bed, else the world
/// spawn). Read from <see cref="TerrainWorldManager.IsSurelyInsideGroundMeters"/>: a dug tunnel, an underground room or a
/// pit is air, and a chunk still loading or a dug chunk still being rebuilt counts as not sure (never rescued). Not while
/// seated, in bed, in a stasis pod, dead or in the hub (the hub has its own under-floor check, <see cref="HubWorld"/>).
/// No fall damage on arrival (<see cref="ApplyDevTeleportLocal"/> clears the fall record).</item>
/// <item><b>Unstuck</b> (Settings → Dev tools, <c>unstuck</c> in the console): any player, host or client, asks the host
/// to put their own pawn at their spawn - once per world load per connection (<see cref="HostUnstuck"/>). For the
/// cases the rescue leaves alone: wedged in a build, a few metres deep in a hole, stuck on a rock.</item>
/// </list>
/// Both move the pawn with <see cref="HostDevTeleport"/> (lets go of snare, seat, bed and grapple first; the owner places
/// itself), so they work the same for the host's pawn and a client's.
/// </summary>
partial class PlayerMovement
{
	[Property, Group( "Fall Rescue" ), Title( "Fall rescue" ), Description( "Host: put players back on the ground when they end up inside it or fall under the world." )]
	public bool FallRescueEnabled { get; set; } = true;

	[Property, Group( "Fall Rescue" ), Title( "Check every (s)" ), Description( "How often the host checks each player. Two lost checks in a row move them." ), Range( 0.25f, 5f ), Step( 0.25f )]
	public float FallRescueCheckSeconds { get; set; } = 1f;

	[Property, Group( "Fall Rescue" ), Title( "Buried: solid up to (m)" ), Description( "A player counts as buried only when the ground is solid at the feet, the chest and this far above the feet. Higher = fewer false alarms near steep ground." ), Range( 2f, 10f ), Step( 0.5f )]
	public float FallRescueBuriedHeadroomMeters { get; set; } = 4f;

	[Property, Group( "Fall Rescue" ), Title( "Lost below (m)" ), Description( "World height under which a player with no ground loaded under them is lost (fell off the world)." ), Range( 200f, 5000f ), Step( 50f )]
	public float FallRescueLostBelowMeters { get; set; } = 1000f;

	[Property, Group( "Fall Rescue" ), Title( "Repeat → spawn (s)" ), Description( "Rescued again this soon after the last rescue: go to spawn instead of the spot overhead." ), Range( 1f, 120f ), Step( 1f )]
	public float FallRescueRepeatSeconds { get; set; } = 15f;

	/// <summary>Height over the landing surface the pawn is put at (m).</summary>
	const float FallRescueLiftMeters = 0.25f;

	/// <summary>How far over the ground the landing ray starts (m): a roof over the spot is landed on, not under.</summary>
	const float FallRescueLandingRayMeters = 40f;

	double _nextFallRescueCheckAt;
	int _fallRescueLostChecks;
	double _lastFallRescueAt = double.MinValue;
	TerrainWorldManager _fallRescueTerrain;

	/// <summary>Host, every fixed tick for every pawn (before the local-driver gate): the throttled check.</summary>
	void HostTickFallRescue()
	{
		if ( !FallRescueEnabled || (GameObject.Network is { Active: true } && !Networking.IsHost) )
			return;
		if ( Time.NowDouble < _nextFallRescueCheckAt )
			return;
		_nextFallRescueCheckAt = Time.NowDouble + Math.Max( 0.25f, FallRescueCheckSeconds );

		var terrain = FallRescueTerrain();
		if ( terrain is null || IsSeated || IsInBed || PodLocked || _ragdollFrozen || _vitals is { CurrentHealth: <= 0f }
		     || HubWorld.HoldsColumn( WorldPosition ) )
		{
			_fallRescueLostChecks = 0;
			return;
		}

		var feetMeters = TerrainWorldUnits.EngineToMeters( WorldPosition );
		var surfaceMeters = terrain.TopSurfaceZMeters( feetMeters.x, feetMeters.y );
		bool lost;
		if ( float.IsNaN( surfaceMeters ) )
			lost = feetMeters.z < -FallRescueLostBelowMeters;
		else
			lost = terrain.IsSurelyInsideGroundMeters( feetMeters + Vector3.Up * 0.4f )
			       && terrain.IsSurelyInsideGroundMeters( feetMeters + Vector3.Up * 1.2f )
			       && terrain.IsSurelyInsideGroundMeters( feetMeters + Vector3.Up * FallRescueBuriedHeadroomMeters );

		_fallRescueLostChecks = lost ? _fallRescueLostChecks + 1 : 0;
		if ( _fallRescueLostChecks < 2 )
			return;
		_fallRescueLostChecks = 0;

		var repeat = Time.NowDouble - _lastFallRescueAt < FallRescueRepeatSeconds;
		Vector3 target;
		string where;
		if ( !repeat && !float.IsNaN( surfaceMeters ) )
		{
			target = FallRescueLandingOver( feetMeters, surfaceMeters );
			where = "the ground above";
		}
		else if ( _vitals is not null && _vitals.TryResolveSpawnTransform( out var spawn, out _ ) )
		{
			target = spawn + Vector3.Up * TerrainWorldUnits.MetersToEngine( FallRescueLiftMeters );
			where = "spawn";
		}
		else
		{
			Log.Warning( $"[FallRescue] {GameObject.Name}: lost at {feetMeters.x:0},{feetMeters.y:0},{feetMeters.z:0} m with no ground and no spawn to go to." );
			return;
		}

		if ( !HostDevTeleport( target ) )
			return;
		_lastFallRescueAt = Time.NowDouble;
		Log.Info( $"[FallRescue] {GameObject.Name}: lost at {feetMeters.x:0},{feetMeters.y:0},{feetMeters.z:0} m - moved to {where}." );
	}

	/// <summary>The landing over a spot: the first upward-facing surface (not a tree) a ray finds coming down from 40 m over the ground, else the ground.</summary>
	Vector3 FallRescueLandingOver( Vector3 feetMeters, float surfaceMeters )
	{
		var ground = TerrainWorldUnits.MetersToEngine( new Vector3( feetMeters.x, feetMeters.y, surfaceMeters ) );
		var lift = Vector3.Up * TerrainWorldUnits.MetersToEngine( FallRescueLiftMeters );
		var from = ground + Vector3.Up * TerrainWorldUnits.MetersToEngine( FallRescueLandingRayMeters );
		var to = ground - Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );

		var hits = Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger", "worlddrop", "debris", "buildpreview" )
			.RunAll();
		foreach ( var hit in hits.OrderBy( h => h.Fraction ) )
		{
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < 0.5f )
				continue;
			if ( hit.GameObject is { } go && go.Components.Get<ChopableTree>( FindMode.EverythingInSelfAndAncestors ) is not null )
				continue;
			return hit.HitPosition + lift;
		}

		return ground + lift;
	}

	TerrainWorldManager FallRescueTerrain()
	{
		if ( _fallRescueTerrain is { IsValid: true } && _fallRescueTerrain.Scene == Scene )
			return _fallRescueTerrain;
		_fallRescueTerrain = Scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		return _fallRescueTerrain;
	}

	// ---- Unstuck (Settings → Dev tools)

	/// <summary>Host: the connections (owner ids; <see cref="Guid.Empty"/> = an offline / ownerless pawn) that used Unstuck in <see cref="_unstuckUsedScene"/>.</summary>
	static readonly HashSet<Guid> UnstuckUsedHost = new();
	static Scene _unstuckUsedScene;

	/// <summary>This machine: the world (scene) its player used Unstuck in, and what the last press did.</summary>
	static Scene _unstuckLocalScene;
	static string _unstuckLocalStatus = "";

	/// <summary>This machine's player has used Unstuck in the world that is loaded now (the button greys out).</summary>
	public static bool LocalUnstuckUsed =>
		_unstuckLocalScene is not null && ReferenceEquals( _unstuckLocalScene, Sandbox.Game.ActiveScene );

	/// <summary>What the last Unstuck press on this machine did (empty after a world load).</summary>
	public static string LocalUnstuckStatus =>
		_unstuckLocalScene is not null && !ReferenceEquals( _unstuckLocalScene, Sandbox.Game.ActiveScene ) ? "" : _unstuckLocalStatus;

	/// <summary>Owner (this machine's pawn): ask the host to put it at its spawn. The answer comes back to <see cref="LocalUnstuckStatus"/>.</summary>
	public void OwnerRequestUnstuck()
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
		{
			_unstuckLocalStatus = "Asking the host...";
			RpcHostRequestUnstuck();
			return;
		}

		var moved = HostUnstuck( out var message );
		OwnerTakeUnstuckResult( moved, message );
	}

	[Rpc.Host]
	void RpcHostRequestUnstuck()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		var moved = HostUnstuck( out var message );
		RpcOwnerUnstuckResult( moved, message );
	}

	[Rpc.Owner]
	void RpcOwnerUnstuckResult( bool moved, string message ) => OwnerTakeUnstuckResult( moved, message );

	static void OwnerTakeUnstuckResult( bool usedUp, string message )
	{
		_unstuckLocalStatus = message ?? "";
		if ( usedUp )
			_unstuckLocalScene = Sandbox.Game.ActiveScene;
	}

	/// <summary>
	/// Host: this pawn to its spawn (claimed bed, else the world spawn), once per world load per connection. True when the
	/// use is spent (moved now, or already used this world); <paramref name="message"/> says which, or why not.
	/// </summary>
	public bool HostUnstuck( out string message )
	{
		message = "";
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return false;

		if ( !ReferenceEquals( _unstuckUsedScene, Scene ) )
		{
			UnstuckUsedHost.Clear();
			_unstuckUsedScene = Scene;
		}

		var key = GameObject.Network is { Active: true, Owner: { } owner } ? owner.Id : Guid.Empty;
		if ( UnstuckUsedHost.Contains( key ) )
		{
			message = "Already used in this world";
			return true;
		}

		if ( PodLocked )
		{
			message = "Not while in the stasis pod";
			return false;
		}

		if ( _vitals is null || !_vitals.TryResolveSpawnTransform( out var spawn, out _ ) )
		{
			message = "No spawn to go to";
			return false;
		}

		if ( !HostDevTeleport( spawn + Vector3.Up * TerrainWorldUnits.MetersToEngine( FallRescueLiftMeters ) ) )
		{
			message = "Can't move you right now";
			return false;
		}

		UnstuckUsedHost.Add( key );
		_lastFallRescueAt = Time.NowDouble;
		message = "Moved to spawn";
		Log.Info( $"[Unstuck] {GameObject.Name}: moved to spawn (once per world)." );
		return true;
	}
}
