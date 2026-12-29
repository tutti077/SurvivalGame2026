using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Riding in a <see cref="StasisPod"/> (the arrival flight). Same shape as the vehicle seat: the host writes
/// <see cref="PodLockId"/>, the owner parents its root under the pod's occupant anchor, turns the body keyframed,
/// switches its colliders and input off, and the pawn flies with the pod's synced transform. The owner rides in
/// first person, the camera glued inside the pod at eye height so the flight is seen through the door window, mouse
/// look relative to the pod (Mark 2026-11-10: "put us in first person mode so we can see out the pod but when it lands
/// you can swap to third person"); the view toggle is held off until the pod lets go, and the release puts the camera
/// back to the mode the pawn had before the ride (third person on basicplayer). The view starts black (a fresh
/// pawn waiting for the host's lock, <see cref="PodBlackout01"/>, drawn by <see cref="PlayerScreenHud"/>) and fades
/// in over <see cref="PodBlackoutFadeSeconds"/> once the pawn is in the pod - waking from the coma. Map discovery stays
/// locked while riding (<see cref="MapDiscoveryLocked"/>): the map page will not open and the minimap hides.
/// </summary>
public sealed partial class PlayerMovement
{
	public const float PodBlackoutFadeSeconds = 3f;
	/// <summary>A fresh pawn stays dark this long while it waits for the host's pod lock to arrive (coma fade-in otherwise).</summary>
	const float PodSpawnGraceSeconds = 2f;

	/// <summary>Host-synced: the pod this pawn rides in (<see cref="Guid.Empty"/> = none).</summary>
	[Sync( SyncFlags.FromHost )]
	public Guid PodLockId { get; private set; }

	public bool PodLocked => PodLockId != Guid.Empty;

	/// <summary>Owner-local: 1 = fully black, 0 = clear.</summary>
	public float PodBlackout01 { get; private set; }

	/// <summary>Owner-local: the map page stays shut and the minimap hidden while this is true.</summary>
	public bool MapDiscoveryLocked => PodLocked || PodBlackout01 > 0.02f;

	bool _podAppliedLocal;
	GameObject _podDisabledColliderObject;
	readonly List<Collider> _podDisabledColliders = new();
	bool _podSavedGravity = true;
	bool _podSavedUseInput = true;
	float _podSpawnGraceUntil = -1f;
	bool _podGraceDecided;
	StasisPod _podRidden;
	/// <summary>World yaw the camera faces when looking straight out of the pod once it stands upright (the occupant anchor's).</summary>
	float _podRestYaw;
	/// <summary>The camera mode the pawn had before the ride; the release puts it back (third person on the prefab).</summary>
	bool _podSavedThirdPerson = true;

	/// <summary>Host: lock this pawn into the pod (it rides the pod's transform until <see cref="HostReleasePod"/>).</summary>
	public void HostSetPodLocked( StasisPod pod )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;
		if ( pod is null || !pod.IsValid() )
			return;

		PodLockId = pod.GameObject.Id;
		ApplyPodLockLocal( PodLockId, default, 0f );
		if ( GameObject.Network is { Active: true } )
			RpcOwnerApplyPodLock( PodLockId, default, 0f );
	}

	/// <summary>Owner, before the first tick: this pawn does not arrive by pod (main.scene restoring a saved position) - no dark spawn grace.</summary>
	public void SkipPodSpawnGrace()
	{
		_podGraceDecided = true;
		_podSpawnGraceUntil = -1f;
		PodBlackout01 = 0f;
	}

	/// <summary>Host: let the pawn out at <paramref name="exitWorldPos"/>, facing <paramref name="exitYaw"/>.</summary>
	public void HostReleasePod( Vector3 exitWorldPos, float exitYaw )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		PodLockId = Guid.Empty;
		ApplyPodLockLocal( Guid.Empty, exitWorldPos, exitYaw );
		if ( GameObject.Network is { Active: true } )
			RpcOwnerApplyPodLock( Guid.Empty, exitWorldPos, exitYaw );
	}

	[Rpc.Owner]
	void RpcOwnerApplyPodLock( Guid podId, Vector3 exitWorldPos, float exitYaw )
	{
		ApplyPodLockLocal( podId, exitWorldPos, exitYaw );
	}

	void ApplyPodLockLocal( Guid podId, Vector3 exitWorldPos, float exitYaw )
	{
		// The pawn's transform is owner-authored: only the owner parents / unparents.
		if ( !IsLocalMovementDriver() )
			return;

		if ( podId == Guid.Empty )
		{
			if ( !_podAppliedLocal && exitWorldPos != default )
			{
				// Released without ever riding here (a joined client that took its lock only after the release, or whose
				// synced lock cleared before this RPC): still stand at the pod's door, not where the pawn waited for the
				// pod (Mark 2026-12-28: "John fell out of his escape pod when loading in for the first time, he was 5m
				// away when he spawned in").
				PlaceAtPodExitLocal( exitWorldPos, exitYaw );
				return;
			}
			ExitPodLocal( exitWorldPos, exitYaw );
			return;
		}

		var pod = Scene.Directory.FindByGuid( podId )?.Components.Get<StasisPod>();
		if ( pod is null || !pod.IsValid() )
			return;

		var anchor = pod.OccupantAnchor is { IsValid: true } ? pod.OccupantAnchor : pod.GameObject;
		EnterPodLocal( pod, anchor );
	}

	void EnterPodLocal( StasisPod pod, GameObject anchor )
	{
		if ( _podAppliedLocal )
			return;

		_podAppliedLocal = true;
		PodBlackout01 = 1f;
		_controller ??= Components.Get<PlayerController>();

		// First person, looking straight out of the door: the anchor's yaw once the pod has landed upright.
		_podRidden = pod;
		_podRestYaw = pod.LandYaw + (pod.WorldRotation.Inverse * anchor.WorldRotation).Yaw();
		if ( _controller is not null )
		{
			_podSavedThirdPerson = _controller.ThirdPerson;
			_controller.ThirdPerson = false;
			_controller.EyeAngles = new Angles( 0f, _podRestYaw, 0f );
		}
		var body = _controller?.Body ?? Components.Get<Rigidbody>();

		if ( GrappleAttached )
			DetachGrappleForHitReaction();

		// The stock controller re-enables the colliders on its ColliderObject every frame: switch the object off.
		_podDisabledColliderObject = null;
		var colliderObject = _controller?.ColliderObject;
		if ( colliderObject is { IsValid: true, Enabled: true } )
		{
			_podDisabledColliderObject = colliderObject;
			colliderObject.Enabled = false;
		}

		_podDisabledColliders.Clear();
		foreach ( var collider in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( collider is null || !collider.IsValid() || !collider.Enabled )
				continue;
			_podDisabledColliders.Add( collider );
			collider.Enabled = false;
		}

		if ( body is not null && body.IsValid() )
		{
			_podSavedGravity = body.Gravity;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.Gravity = false;
			body.MotionEnabled = false;   // keyframed: follows the pod, no simulation
		}

		if ( _controller is not null )
		{
			_podSavedUseInput = _controller.UseInputControls;
			_controller.UseInputControls = false;
		}

		GameObject.SetParent( anchor, false );
		GameObject.LocalPosition = Vector3.Zero;
		GameObject.LocalRotation = Rotation.Identity;
		GameObject.Transform.ClearInterpolation();
		GameObject.Network?.ClearInterpolation();
	}

	void ExitPodLocal( Vector3 exitWorldPos, float exitYaw )
	{
		if ( !_podAppliedLocal )
			return;

		_podAppliedLocal = false;
		_podRidden = null;
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();

		GameObject.SetParent( Scene, true );
		if ( exitWorldPos != default )
			GameObject.WorldPosition = exitWorldPos;
		GameObject.WorldRotation = Rotation.FromYaw( exitYaw );

		for ( var i = 0; i < _podDisabledColliders.Count; i++ )
		{
			if ( _podDisabledColliders[i] is { IsValid: true } collider )
				collider.Enabled = true;
		}
		_podDisabledColliders.Clear();

		if ( _podDisabledColliderObject is { IsValid: true } )
			_podDisabledColliderObject.Enabled = true;
		_podDisabledColliderObject = null;

		if ( body is not null && body.IsValid() )
		{
			body.MotionEnabled = true;
			body.Gravity = _podSavedGravity;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			if ( body.Sleeping )
				body.Sleeping = false;
		}

		if ( _controller is not null )
		{
			_controller.UseInputControls = _podSavedUseInput;
			// Out of the pod: back to the camera the pawn had before the ride (Mark 2026-11-11: "after the pod opens it doesnt go in third person").
			_controller.ThirdPerson = _podSavedThirdPerson;
		}

		GameObject.Transform.ClearInterpolation();
		GameObject.Network?.ClearInterpolation();
	}

	/// <summary>Owner: put a pawn that is not riding at the pod's exit (no-op when it already stands there, e.g. the synced lock let it out a moment ago).</summary>
	void PlaceAtPodExitLocal( Vector3 exitWorldPos, float exitYaw )
	{
		if ( GameObject.Parent is { IsValid: true } parent && parent != Scene )
			return;   // seated / parented to something else: not ours to move
		if ( WorldPosition.Distance( exitWorldPos ) < TerrainWorldUnits.MetersToEngine( 1f ) )
			return;

		_controller ??= Components.Get<PlayerController>();
		WorldPosition = exitWorldPos;
		WorldRotation = Rotation.FromYaw( exitYaw );
		if ( _controller is not null )
			_controller.EyeAngles = new Angles( 0f, exitYaw, 0f );
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( body is not null && body.IsValid() )
		{
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
		}
		GameObject.Transform.ClearInterpolation();
		GameObject.Network?.ClearInterpolation();
		Log.Info( $"[StasisPod] {GameObject.Name}: released without riding (the lock reached this machine late) - placed at the pod's exit {exitWorldPos}." );
	}

	/// <summary>Owner, every frame: glue to the anchor while locked, run the blackout curve, cover a late-arriving lock.</summary>
	void TickPodLock()
	{
		if ( !IsLocalMovementDriver() )
			return;

		if ( !_podGraceDecided )
		{
			_podGraceDecided = true;
			// Arrivals on: a fresh pawn starts in the dark so the frames before the host's lock lands never show the world.
			if ( GameHacks.PodArrivals && StasisPodSpawner.Current is { IsValid: true } )
			{
				_podSpawnGraceUntil = Time.Now + PodSpawnGraceSeconds;
				PodBlackout01 = 1f;
			}
		}

		if ( PodLocked )
		{
			if ( !_podAppliedLocal )
				ApplyPodLockLocal( PodLockId, default, 0f );
			else if ( GameObject.LocalPosition.LengthSquared > 0.0001f )
				GameObject.LocalPosition = Vector3.Zero;
			// First person until the pod lets go (the controller's view toggle would flip it back).
			if ( _podAppliedLocal && _controller is { ThirdPerson: true } )
				_controller.ThirdPerson = false;
			if ( _podAppliedLocal && PodBlackout01 > 0f )
				PodBlackout01 = MathF.Max( 0f, PodBlackout01 - Time.Delta / PodBlackoutFadeSeconds );
			return;
		}

		if ( _podAppliedLocal )
		{
			// Host cleared the lock (pod gone) before an exit position reached us.
			ExitPodLocal( GameObject.WorldPosition, GameObject.WorldRotation.Yaw() );
		}

		if ( Time.Now < _podSpawnGraceUntil )
		{
			PodBlackout01 = 1f;
			return;
		}

		if ( PodBlackout01 > 0f )
			PodBlackout01 = MathF.Max( 0f, PodBlackout01 - Time.Delta / PodBlackoutFadeSeconds );
	}

	/// <summary>
	/// Owner, from <c>PostCameraSetup</c>: while riding, the eye sits inside the pod at the occupant's eye height and
	/// turns with the pod (tumbling through the flight, upright after landing); mouse look is relative to the pod,
	/// zero = straight out of the door. Once landed the result equals the plain first-person view, so the release
	/// does not jump. False when not riding.
	/// </summary>
	bool PlacePodCamera( CameraComponent camera )
	{
		if ( !_podAppliedLocal || GameObject.Parent is not { IsValid: true } anchor )
			return false;

		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() )
			return false;

		var eyeHeight = _controller.BodyHeight - _controller.EyeDistanceFromTop;
		var look = _controller.EyeAngles;
		var podRest = Rotation.FromYaw( _podRestYaw );
		var podNow = _podRidden is { IsValid: true } ? anchor.WorldRotation : podRest;
		// The anchor's rotation relative to its landed pose, applied to the world-space look.
		var tumble = podNow * podRest.Inverse;
		camera.WorldPosition = anchor.WorldPosition + podNow.Up * eyeHeight;
		camera.WorldRotation = tumble * Rotation.From( look.pitch, look.yaw, 0f );
		return true;
	}
}
