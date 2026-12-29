using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Seated-in-vehicle state (the <see cref="Vehicle"/> seats the pawn; this is the pawn's half). Host
/// writes <see cref="SeatedVehicleId"/> / <see cref="SeatedSeatIndex"/> and tells the owner to apply:
/// the owner parents its root under the seat object (the pawn then rides the vehicle's synced
/// transform with no lag on any machine), turns the physics body keyframed, disables its colliders and
/// the controller's input, and re-pins to the seat each frame. On exit the owner is put down beside the
/// vehicle where the host said. The owner RPC is sent at once and the synced id only goes out with the
/// next network tick, so on a remote owner the RPC lands first: the owner applies the RPC and waits for
/// the synced id to agree (<see cref="_seatAwaitingSync"/>) instead of reading the stale id as "the host
/// cleared my seat". No move / jump / roll / grapple / augment while seated; the driver also
/// loses Attack1 / Attack2 (passengers keep them — <see cref="PlayerCombat"/> gates the driver too).
/// Same shape as the snare hold (<see cref="IsSnared"/>).
/// <para>The hub coliseum's stands seat spectators through the same state (Mark 2026-12-14): <see cref="SeatedVehicleId"/>
/// is then the <see cref="ArenaStands"/> object, <see cref="SeatedSeatIndex"/> its seat and <see cref="SeatedInStands"/>
/// true. A stand seat is not an object (the seats are worked out from the stand rows), so the owner pins the root to the
/// seat's world transform each frame instead of parenting it; everything else (colliders off, keyframed body, input off,
/// the chair sit in PlayerAnimation.Vehicle, E to get up) is the vehicle path. Jump also stands a spectator up
/// (<see cref="OwnerRequestStandUp"/>), and a spectator is hands-off combat like a driver (<see cref="IsSeatedHandsOff"/>).</para>
/// </summary>
public sealed partial class PlayerMovement
{
	/// <summary>Host-synced: the vehicle root this pawn sits in (<see cref="Guid.Empty"/> = on foot).</summary>
	[Sync( SyncFlags.FromHost )]
	public Guid SeatedVehicleId { get; private set; }

	/// <summary>Host-synced: seat index on that vehicle (0 = driver), -1 when on foot.</summary>
	[Sync( SyncFlags.FromHost )]
	public int SeatedSeatIndex { get; private set; } = -1;

	/// <summary>Host-synced: the seat is in the arena stands (<see cref="SeatedVehicleId"/> = the <see cref="ArenaStands"/> object), not a vehicle.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool SeatedInStands { get; private set; }

	public bool IsSeated => SeatedVehicleId != Guid.Empty;
	public bool IsSeatedDriver => IsSeated && !SeatedInStands && SeatedSeatIndex == 0;
	public bool IsSeatedPassenger => IsSeated && !SeatedInStands && SeatedSeatIndex > 0;
	public bool IsSeatedInStands => IsSeated && SeatedInStands;
	/// <summary>No swing, bow, bola or shove: driving a vehicle, or sitting in the arena stands.</summary>
	public bool IsSeatedHandsOff => IsSeatedDriver || IsSeatedInStands;

	Vehicle _seatedVehicle;
	Guid _seatedVehicleCacheId;

	bool _seatAppliedLocal;
	/// <summary>Owner: the vehicle this pawn is parented into right now (<see cref="Guid.Empty"/> = on foot).</summary>
	Guid _seatAppliedVehicleId;
	/// <summary>Owner: an owner RPC was applied and <see cref="SeatedVehicleId"/> has not caught up with it yet.</summary>
	bool _seatAwaitingSync;
	/// <summary>Owner: the vehicle whose seat refused this pawn as a child (warned once).</summary>
	Guid _seatParentRefusedFor;
	readonly List<Collider> _seatDisabledColliders = new();
	GameObject _seatDisabledColliderObject;
	bool _seatSavedGravity = true;
	bool _seatSavedUseInput = true;
	bool _seatSavedUseAnimator = true;
	Rotation _seatSavedRootRotation = Rotation.Identity;
	GameObject _seatBodyObject;
	/// <summary>Owner: seated by pinning the root to <see cref="_seatPin"/> (a stand seat) rather than parenting it under a seat object.</summary>
	bool _seatPinned;
	Transform _seatPin;
	ArenaStands _seatedStands;
	Guid _seatedStandsCacheId;
	double _nextStandUpRequestAt;

	public Vehicle SeatedVehicle
	{
		get
		{
			if ( !IsSeated || SeatedInStands )
				return null;

			if ( _seatedVehicle is { IsValid: true } && _seatedVehicleCacheId == SeatedVehicleId )
				return _seatedVehicle;

			_seatedVehicle = Scene.Directory.FindByGuid( SeatedVehicleId )?.Components.Get<Vehicle>();
			_seatedVehicleCacheId = SeatedVehicleId;
			return _seatedVehicle;
		}
	}

	/// <summary>The arena stands this pawn sits in (null = not in the stands). Any peer.</summary>
	public ArenaStands SeatedStands
	{
		get
		{
			if ( !IsSeatedInStands )
				return null;

			if ( _seatedStands is { IsValid: true } && _seatedStandsCacheId == SeatedVehicleId )
				return _seatedStands;

			_seatedStands = Scene.Directory.FindByGuid( SeatedVehicleId )?.Components.Get<ArenaStands>();
			_seatedStandsCacheId = SeatedVehicleId;
			return _seatedStands;
		}
	}

	/// <summary>Host: seat (vehicle + index) or unseat (null; <paramref name="exitWorldPos"/> is where the feet go). Unseats from the stands too.</summary>
	public void HostSetSeated( Vehicle vehicle, int seatIndex, Vector3 exitWorldPos )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		var id = vehicle is { IsValid: true } && seatIndex >= 0 ? vehicle.GameObject.Id : Guid.Empty;
		HostWriteSeat( id, seatIndex, inStands: false, exitWorldPos );
	}

	/// <summary>Host: sit in seat <paramref name="seatIndex"/> of the arena stands. Getting up goes through <see cref="HostSetSeated"/> (null).</summary>
	public void HostSetSeatedInStands( ArenaStands stands, int seatIndex )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		var id = stands is { IsValid: true } && seatIndex >= 0 ? stands.GameObject.Id : Guid.Empty;
		HostWriteSeat( id, seatIndex, inStands: id != Guid.Empty, default );
	}

	void HostWriteSeat( Guid id, int seatIndex, bool inStands, Vector3 exitWorldPos )
	{
		SeatedVehicleId = id;
		SeatedSeatIndex = id == Guid.Empty ? -1 : seatIndex;
		SeatedInStands = id != Guid.Empty && inStands;

		ApplySeatedLocal( id, SeatedSeatIndex, exitWorldPos );
		if ( GameObject.Network is { Active: true } )
			RpcOwnerApplySeated( id, SeatedSeatIndex, exitWorldPos );
	}

	[Rpc.Owner]
	void RpcOwnerApplySeated( Guid vehicleId, int seatIndex, Vector3 exitWorldPos )
	{
		ApplySeatedLocal( vehicleId, seatIndex, exitWorldPos );
	}

	void ApplySeatedLocal( Guid vehicleId, int seatIndex, Vector3 exitWorldPos )
	{
		// The pawn's transform is owner-authored: only the owner parents / unparents.
		if ( !IsLocalMovementDriver() )
			return;

		if ( vehicleId == Guid.Empty )
		{
			ExitSeatLocal( exitWorldPos );
		}
		else
		{
			var seatRoot = Scene.Directory.FindByGuid( vehicleId );
			var stands = seatRoot?.Components.Get<ArenaStands>();
			if ( stands is not null )
			{
				if ( stands.TryGetSeatTransform( seatIndex, out var pin ) )
					EnterSeatLocal( null, vehicleId, pin );
			}
			else
			{
				var vehicle = seatRoot?.Components.Get<Vehicle>();
				var seatGo = vehicle?.GetSeatObject( seatIndex );
				if ( seatGo is not null && seatGo.IsValid() )
					EnterSeatLocal( seatGo, vehicleId );
			}
		}

		// Applied what was asked while the synced id still shows the state before it: the sync is in flight.
		// (A failed enter does not wait - TickSeatedPin retries it from the synced id once that arrives.)
		_seatAwaitingSync = _seatAppliedVehicleId == vehicleId && SeatedVehicleId != _seatAppliedVehicleId;
	}

	/// <summary>Owner: sit. <paramref name="seatGo"/> = parent under that seat object (vehicles); null = pin the root to <paramref name="pin"/> (the stands).</summary>
	void EnterSeatLocal( GameObject seatGo, Guid vehicleId, Transform pin = default )
	{
		if ( _seatAppliedLocal )
			return;

		// Parent first: the engine refuses (silently) to parent a client's pawn under a network object that client
		// does not control. The seats are Snapshot children of the vehicle so this works; if a seat ever becomes its
		// own host-owned network object again, stay on foot rather than zeroing LocalPosition against the scene,
		// which put the pawn at the world origin = spawn (T-025).
		// The stands pass no seat object (the root is pinned, never parented): skip the parent step. SetParent( null )
		// parents to the scene, so Parent never equals null and the old check below threw on seatGo.Name (PC test 2026-12-14).
		var rootRotationOnFoot = GameObject.WorldRotation;
		if ( seatGo is not null )
		{
			GameObject.SetParent( seatGo, false );
			if ( GameObject.Parent != seatGo )
			{
				if ( _seatParentRefusedFor != vehicleId )
					Log.Warning( $"[Vehicle] {GameObject.Name}: could not parent to seat '{seatGo.Name}' (network mode {seatGo.NetworkMode}, own network object {seatGo.IsNetworkRoot}) - staying on foot." );
				_seatParentRefusedFor = vehicleId;
				return;
			}
		}

		_seatParentRefusedFor = Guid.Empty;
		_seatAppliedLocal = true;
		_seatAppliedVehicleId = vehicleId;
		_seatPinned = seatGo is null;
		_seatPin = pin;
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();

		if ( GrappleAttached )
			DetachGrappleForHitReaction();

		_seatSavedRootRotation = rootRotationOnFoot;
		_seatYawLast = float.NaN;
		_seatLookStoredValid = false;

		// The stock controller owns the colliders on its ColliderObject and re-enables them every frame,
		// so disabling the components is not enough: switch the whole object off (the controller leaves
		// that alone). Any collider outside that object is disabled individually.
		_seatDisabledColliderObject = null;
		var colliderObject = _controller?.ColliderObject;
		if ( colliderObject is { IsValid: true, Enabled: true } )
		{
			_seatDisabledColliderObject = colliderObject;
			colliderObject.Enabled = false;
		}

		_seatDisabledColliders.Clear();
		foreach ( var collider in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( collider is null || !collider.IsValid() || !collider.Enabled )
				continue;
			_seatDisabledColliders.Add( collider );
			collider.Enabled = false;
		}

		if ( body is not null && body.IsValid() )
		{
			_seatSavedGravity = body.Gravity;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.Gravity = false;
			body.MotionEnabled = false;   // keyframed: follows the seat, no simulation
		}

		if ( _controller is not null )
		{
			_seatSavedUseInput = _controller.UseInputControls;
			_controller.UseInputControls = false;
			// The controller's animator pass rewrites the graph every frame on the simulating machine and
			// would stand the pawn back up; PlayerAnimation owns the pose while seated.
			_seatSavedUseAnimator = _controller.UseAnimatorControls;
			_controller.UseAnimatorControls = false;
		}

		if ( _seatPinned )
		{
			GameObject.WorldPosition = _seatPin.Position;
			GameObject.WorldRotation = _seatPin.Rotation;
		}
		else
		{
			GameObject.SetParent( seatGo, false );
			GameObject.LocalPosition = Vector3.Zero;
			GameObject.LocalRotation = Rotation.Identity;
		}

		GameObject.Transform.ClearInterpolation();
		GameObject.Network?.ClearInterpolation();

		// The controller turns the Body child toward the look yaw, not the root; with its animator pass
		// off that child would keep whatever facing it had on entry. Square it to the seat (the head
		// still follows the camera through the animgraph look-at, see PlayerAnimation.Vehicle).
		_seatBodyObject = _controller?.Renderer?.GameObject;
		if ( _seatBodyObject is { IsValid: true } )
		{
			_seatBodyObject.LocalRotation = Rotation.Identity;
			_seatBodyObject.Transform.ClearInterpolation();
		}
	}

	void ExitSeatLocal( Vector3 exitWorldPos )
	{
		if ( !_seatAppliedLocal )
			return;

		_seatAppliedLocal = false;
		_seatAppliedVehicleId = Guid.Empty;
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();

		if ( !_seatPinned )
			GameObject.SetParent( Scene, true );
		_seatPinned = false;
		if ( exitWorldPos != default )
			GameObject.WorldPosition = exitWorldPos;
		GameObject.WorldRotation = _seatSavedRootRotation;

		if ( _seatBodyObject is { IsValid: true } && _controller is not null )
			_seatBodyObject.WorldRotation = Rotation.FromYaw( _controller.EyeAngles.yaw );
		_seatBodyObject = null;

		for ( var i = 0; i < _seatDisabledColliders.Count; i++ )
		{
			if ( _seatDisabledColliders[i] is { IsValid: true } collider )
				collider.Enabled = true;
		}
		_seatDisabledColliders.Clear();

		if ( _seatDisabledColliderObject is { IsValid: true } )
			_seatDisabledColliderObject.Enabled = true;
		_seatDisabledColliderObject = null;

		if ( body is not null && body.IsValid() )
		{
			body.MotionEnabled = true;
			body.Gravity = _seatSavedGravity;
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			if ( body.Sleeping )
				body.Sleeping = false;
		}

		if ( _controller is not null )
		{
			_controller.UseInputControls = _seatSavedUseInput;
			_controller.UseAnimatorControls = _seatSavedUseAnimator;
		}

		GameObject.Transform.ClearInterpolation();
		GameObject.Network?.ClearInterpolation();
	}

	/// <summary>Owner, every frame: keep the local seat in step with the host's synced one, and stay glued to the seat while in it.</summary>
	void TickSeatedPin()
	{
		if ( SeatedVehicleId == _seatAppliedVehicleId )
		{
			_seatAwaitingSync = false;
		}
		else if ( !_seatAwaitingSync )
		{
			// The synced seat changed with no owner RPC applied here: the host cleared it (vehicle wrecked /
			// despawned) before an exit position reached us, or the enter RPC could not find the vehicle yet.
			if ( _seatAppliedLocal )
				ExitSeatLocal( GameObject.WorldPosition );
			if ( IsSeated )
				ApplySeatedLocal( SeatedVehicleId, SeatedSeatIndex, default );
		}

		if ( !_seatAppliedLocal )
			return;

		// While the sync is in flight SeatedVehicle still answers for the state before the RPC.
		if ( !_seatAwaitingSync )
		{
			var seatHolderGone = _seatPinned
				? SeatedStands is not { IsValid: true }
				: SeatedVehicle is not { IsValid: true };
			if ( seatHolderGone )
			{
				ExitSeatLocal( GameObject.WorldPosition );
				return;
			}
		}

		if ( _seatPinned )
		{
			if ( (GameObject.WorldPosition - _seatPin.Position).LengthSquared > 0.0001f )
				GameObject.WorldPosition = _seatPin.Position;
			if ( GameObject.WorldRotation != _seatPin.Rotation )
				GameObject.WorldRotation = _seatPin.Rotation;
		}
		else
		{
			if ( GameObject.LocalPosition.LengthSquared > 0.0001f )
				GameObject.LocalPosition = Vector3.Zero;
			if ( GameObject.LocalRotation != Rotation.Identity )
				GameObject.LocalRotation = Rotation.Identity;
		}
		if ( _seatBodyObject is { IsValid: true } && _seatBodyObject.LocalRotation != Rotation.Identity )
			_seatBodyObject.LocalRotation = Rotation.Identity;

		// Belt and braces: nothing of the pawn may collide with the chassis while it rides.
		if ( _seatDisabledColliderObject is { IsValid: true, Enabled: true } )
			_seatDisabledColliderObject.Enabled = false;
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( body is not null && body.IsValid() && body.MotionEnabled )
			body.MotionEnabled = false;
	}

	void PreInputSeated()
	{
		TickSeatedLook();

		// Arena stands: Jump gets up as E does (the bed's rule), so a spectator can walk out whenever they like.
		if ( IsSeatedInStands && !string.IsNullOrWhiteSpace( JumpInputAction ) && Input.Pressed( JumpInputAction ) )
			OwnerRequestStandUp();

		// The hover platform's driver flies on jump / sneak (Space up, Ctrl down): the Vehicle reads those
		// actions itself, so they stay live for that one pawn. Everyone else seated loses them.
		var flying = IsSeatedDriver && SeatedVehicle is { UsesVerticalInput: true };
		if ( !flying )
		{
			ClearActionIfPressed( JumpInputAction );
			ClearActionIfPressed( SneakInputAction );
		}
		if ( !string.IsNullOrWhiteSpace( SprintInputAction ) )
			ClearActionIfPressed( SprintInputAction );

		if ( IsSeatedDriver )
		{
			// Hands on the wheel: no swing, block, tool or bow for the driver (passengers keep theirs).
			ClearActionIfPressed( "Attack1" );
			ClearActionIfPressed( "Attack2" );
		}

		TickSeatedPin();
	}

	Angles _seatLookStored;
	Angles _seatLookLastInput;
	bool _seatLookStoredValid;
	bool _seatLookHadInput;
	/// <summary>Owner: this engine build turns the eyes in a seat by itself after all (seen once): the seat look stands down.</summary>
	bool _controllerTurnsSeatedEyes;
	float _seatYawLast = float.NaN;
	Guid _seatYawVehicleId;

	/// <summary>
	/// Owner, every seated frame (from <see cref="PreInput"/>, which the controller calls before its own input): mouse look in
	/// a seat. Mark 2026-12-28 (playtest with John): "Can't move camera while on the skiff at all." A seat switches the
	/// controller's <see cref="PlayerController.UseInputControls"/> off (no walking, jumping or crouching out of the seat), and
	/// the stock controller only turns <see cref="PlayerController.EyeAngles"/> from the mouse while that is on ("Requires
	/// UseInputControls to be enabled"), so a driver or passenger could not look round at all. This does the stock look
	/// (sensitivity, pitch clamp, <see cref="PlayerController.UseLookControls"/> for menus) and, with
	/// <see cref="SeatCameraTurnsWithVehicle"/>, turns the view with the vehicle's yaw. Should the controller turn the eyes
	/// itself in a seat on some engine build, the first such frame is noticed and this look stands down (no double speed).
	/// </summary>
	void TickSeatedLook()
	{
		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() )
			return;

		// The controller's own look runs after PreInput on the same frame's mouse: the eyes then moved since last frame by
		// exactly the input this look also applied.
		var eyes = _controller.EyeAngles;
		if ( _seatLookStoredValid && _seatLookHadInput && !_controllerTurnsSeatedEyes
		     && MathF.Abs( Angles.NormalizeAngle( eyes.yaw - _seatLookStored.yaw ) - _seatLookLastInput.yaw ) < 0.01f
		     && MathF.Abs( (eyes.pitch - _seatLookStored.pitch) - _seatLookLastInput.pitch ) < 0.01f )
			_controllerTurnsSeatedEyes = true;

		if ( SeatCameraTurnsWithVehicle && !SeatedInStands && SeatedVehicle is { IsValid: true } vehicle )
		{
			var yaw = FlatYawDegrees( vehicle.GameObject.WorldRotation );
			if ( !float.IsNaN( yaw ) && !float.IsNaN( _seatYawLast ) && _seatYawVehicleId == SeatedVehicleId )
			{
				var delta = Angles.NormalizeAngle( yaw - _seatYawLast );
				if ( MathF.Abs( delta ) < 45f )
					eyes.yaw += delta;
			}

			_seatYawLast = yaw;
			_seatYawVehicleId = SeatedVehicleId;
		}
		else
			_seatYawLast = float.NaN;

		_seatLookHadInput = false;
		if ( !_controllerTurnsSeatedEyes && !_controller.UseInputControls && _controller.UseLookControls )
		{
			var look = Input.AnalogLook;
			look *= _controller.LookSensitivity;
			if ( MathF.Abs( look.yaw ) > 1e-5f || MathF.Abs( look.pitch ) > 1e-5f )
			{
				eyes.yaw += look.yaw;
				eyes.pitch += look.pitch;
				_seatLookHadInput = true;
				_seatLookLastInput = look;
			}
		}

		eyes.roll = 0f;
		if ( _controller.PitchClamp > 0f )
			eyes.pitch = Math.Clamp( eyes.pitch, -_controller.PitchClamp, _controller.PitchClamp );
		_controller.EyeAngles = eyes;
		_seatLookStored = eyes;
		_seatLookStoredValid = true;
	}

	/// <summary>
	/// On a pawn's collider object on every machine that does not move that pawn (a network proxy).
	/// <c>ProjectSettings/Collision.config</c> has it ignore <see cref="Vehicle.VehicleTag"/>: see <see cref="TickRemotePawnVehicleTag"/>.
	/// </summary>
	public const string RemotePawnTag = "remotepawn";

	/// <summary>
	/// Every machine, every frame and physics step: tag this pawn's colliders <see cref="RemotePawnTag"/> where it is a proxy, so vehicles pass
	/// through other players' copies. Mark 2026-12-28 (playtest, testscene1): "I had my buddy jump in the game and when he
	/// was on the skiff at the same time as me i couldnt drive it. I also couldnt move my camera when i was on it". A proxy's
	/// body is keyframed (infinite mass) and placed where its owner was a network delay ago, so on the machine that simulates
	/// the Skiff (the driver's) the other player standing on the deck was an immovable post on it, always a little behind the
	/// moving deck: the hull was pinned or shoved off it, and the other player's machine (which only shows the hull) saw it
	/// jerk under their feet. Each player's own machine still stands them on the hull (their own pawn is never tagged), so
	/// collisions between a pawn and a vehicle are settled where that pawn is simulated. Re-asserted every frame and physics
	/// step (a cheap check) because the collider object is its own network object and a snapshot from its owner, or the stock
	/// controller, may rewrite its tags.
	/// </summary>
	void TickRemotePawnVehicleTag()
	{
		if ( GameObject.Network is not { Active: true } )
			return;

		var remote = !IsLocalMovementDriver();
		_controller ??= Components.Get<PlayerController>();
		var colliders = _controller?.ColliderObject;
		if ( colliders is not null && colliders.IsValid() && colliders != GameObject )
			SetRemotePawnTag( colliders, remote );

		// The Body (renderer) object too (Mark 2026-12-28, the next playtest: "Grapple hooking to a skiff while john steered it
		// cause the boat to stop dead in its tracks"): the ragdoll's ModelPhysics sits there, and tags pass down to the bones it
		// builds. On this machine those bones are keyframed from their owner's stream - a hook on a moving hull could get its
		// holder rammed, and the limp body then jammed the hull. Not the root: the stock controller's ground traces use the
		// root's tags, and a copy that could no longer see the deck under it would play the fall on every other screen.
		var bodyObject = _controller?.Renderer?.GameObject;
		if ( bodyObject is not null && bodyObject.IsValid() && bodyObject != GameObject )
			SetRemotePawnTag( bodyObject, remote );
	}

	static void SetRemotePawnTag( GameObject go, bool remote )
	{
		if ( go.Tags.Has( RemotePawnTag ) == remote )
			return;

		if ( remote )
			go.Tags.Add( RemotePawnTag );
		else
			go.Tags.Remove( RemotePawnTag );
	}

	/// <summary>Owner: leave the arena stands seat (Jump while seated there). The host puts the feet down in front of the seat.</summary>
	public void OwnerRequestStandUp()
	{
		if ( !IsSeatedInStands || Time.NowDouble < _nextStandUpRequestAt )
			return;

		_nextStandUpRequestAt = Time.NowDouble + 0.5;
		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			SeatedStands?.HostStandUp( GameObject );
			return;
		}

		RpcHostStandUpFromStands();
	}

	[Rpc.Host]
	void RpcHostStandUpFromStands()
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		SeatedStands?.HostStandUp( GameObject );
	}
}
