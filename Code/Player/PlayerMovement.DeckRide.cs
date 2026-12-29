using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Standing on a vehicle's deck (the Skiff, the Barge) - Mark's playtest with John, 2026-12-28:
/// "I couldnt ride the skiff at the same time as john steering it ... My body should cause no physics on the skiff, little
/// to none. I can walk into the side rail of it and it moves", "When we lift the barge it make john bounce up and down, it
/// just needs to apply upward lift to him too somehow nice and cleanly", "Were sliding around on these ships can you make
/// us like glued to it??" and "Can't move camera while on the skiff at all."
/// <list type="bullet">
/// <item><b>Why the stock controller could not do it.</b> It follows moving ground only through
/// <see cref="PlayerController.GroundVelocity"/>, read off the ground collider's physics body. Only the machine driving a
/// hull simulates it; everyone else holds a network copy whose body is keyframed to the synced pose, and its velocity is
/// unreliable (often nothing), so a passenger was simply left behind by a moving deck. Where the velocity did come
/// through, it only reaches the body while a move key is held (<c>MoveMode.AddVelocity</c>); with no input the pawn kept its
/// own speed on a frictionless capsule (the pawn's colliders have 0 friction) and slid as the deck turned or sped up, and a
/// rising Barge shoved the feet up out of the floor every step (the bounce).</item>
/// <item><b>What happens now</b> (the local pawn only, every physics step, before anything else moves it): the hull under
/// the feet - or under a pawn that jumped off it, while it is still below within <see cref="DeckRideAirReachMeters"/> - is
/// tracked by its own transform on this machine, the very pose its colliders stand at. The pawn is moved by exactly the
/// hull's motion since the last step (position about the hull, so a turn swings it round with the deck; a climb lifts it),
/// and its look and body turn with the hull's yaw every frame (<see cref="TickDeckRideYaw"/>). The controller's ground
/// velocity is zeroed while it stands there, so its own walking, braking and jumping all happen in the deck's frame. The
/// stock "rotate with ground" is off meanwhile (it would turn the look a second time). Stepping or falling off keeps the
/// hull's speed (<see cref="EndDeckRide"/>); landing on it from elsewhere drops whatever speed the pawn brought that is
/// faster than a run (glued, not skidding). Owner-synced <see cref="DeckRideVehicleId"/> tells every machine who is aboard
/// (the ram sweep spares them).</item>
/// <item><b>No push on the hull.</b> Other players' copies already pass through vehicles (<c>remotepawn</c>,
/// <c>PlayerMovement.Vehicle.cs</c>). The own pawn must still stand on and lean on the rails, so on the machine that
/// simulates a hull the pawn weighs <see cref="DeckRiderBodyMass"/> while it is at or on it (<see cref="TickDeckRiderMass"/>):
/// 25 kg against the Skiff's 2500 is 1 % of the old shove.</item>
/// </list>
/// </summary>
public sealed partial class PlayerMovement
{
	[Property, Group( "Vehicle Deck" ), Title( "Air carry reach (m)" ), Range( 0.5f, 10f ), Step( 0.5f ),
	 Description( "A pawn that jumped or stepped up off a deck is still carried while that hull is within this far below its feet." )]
	public float DeckRideAirReachMeters { get; set; } = 4f;

	[Property, Group( "Vehicle Deck" ), Title( "Air carry max (s)" ), Range( 0.25f, 10f ), Step( 0.25f ),
	 Description( "Longest a pawn is carried off the deck's floor (a jump, a hop onto a crate) before it flies on its own." )]
	public float DeckRideAirMaxSeconds { get; set; } = 2.5f;

	[Property, Group( "Vehicle Deck" ), Title( "Body mass at a hull (kg)" ), Range( 1f, 500f ), Step( 1f ),
	 Description( "The pawn's body mass while it touches or stands on a hull this machine simulates, so walking into a rail or standing on the deck barely moves it." )]
	public float DeckRiderBodyMass { get; set; } = 25f;

	[Property, Group( "Vehicle Deck" ), Title( "Seat camera turns with vehicle" ),
	 Description( "Seated, the camera's yaw turns with the vehicle (the mouse still looks around on top of it)." )]
	public bool SeatCameraTurnsWithVehicle { get; set; } = true;

	[Property, Group( "Vehicle Deck" ), Title( "Show others on the deck" ),
	 Description( "Other machines draw a carried player at its spot on the deck as that machine shows the hull, instead of where its owner's (delayed) position puts it." )]
	public bool DeckRideProxyPlacement { get; set; } = true;

	/// <summary>Owner-synced: the vehicle root whose deck carries this pawn right now (<see cref="Guid.Empty"/> = none).</summary>
	[Sync] public Guid DeckRideVehicleId { get; private set; }

	/// <summary>Owner-synced while carried: the pawn's feet in the carrying hull's own frame.</summary>
	[Sync] public Vector3 DeckRideLocalPosition { get; private set; }

	/// <summary>Owner: this pawn is being carried by a deck this physics step.</summary>
	public bool IsDeckRiding => _deckRiding && _deckTrack is { IsValid: true };

	/// <summary>A hull moves this far in one step only when it was put somewhere (a respawn, a dev move): start over, no carry.</summary>
	const float DeckRideMaxStepMeters = 12f;

	/// <summary>The hull being followed: the one under the feet, below a pawn carried through a jump, or under the rope.</summary>
	Vehicle _deckTrack;
	Transform _deckTrackLastTx;
	/// <summary>The tracked hull's velocity at the pawn (units/s, smoothed): kept on stepping off, dropped on stepping on.</summary>
	Vector3 _deckTrackVelocity;
	bool _deckTrackHasVelocity;
	bool _deckRiding;
	double _deckLastFloorAt = double.NegativeInfinity;
	bool _deckSavedRotateWithGround = true;
	float _deckYawLast = float.NaN;
	Vehicle _deckYawVehicle;
	float _deckSavedBodyMass = -1f;
	bool _deckMassLowered;

	/// <summary>
	/// Any machine: is this pawn riding <paramref name="vehicleRoot"/> - carried by its deck, or on a rope or quick grapple
	/// tied to it? The ram sweep spares such a pawn (a hook on a moving Skiff used to run its holder over, and the limp body
	/// it left on the hull stopped the hull dead on the driver's machine).
	/// </summary>
	public bool IsRidingVehicle( GameObject vehicleRoot )
	{
		if ( vehicleRoot is null || !vehicleRoot.IsValid() )
			return false;

		var id = vehicleRoot.Id;
		if ( DeckRideVehicleId == id )
			return true;
		if ( !GrappleAttached )
			return false;
		if ( GrappleQuickRootId == id )
			return true;
		if ( GrappleAnchorObjectId == Guid.Empty || !Scene.IsValid() )
			return false;

		var anchor = Scene.Directory.FindByGuid( GrappleAnchorObjectId );
		return anchor is not null && anchor.IsValid() && anchor.Root == vehicleRoot;
	}

	/// <summary>The rope's anchor is on the hull this pawn is carried by: the rope is then solved in the deck's frame.</summary>
	bool IsDeckRidingGrappleAnchor()
	{
		if ( !IsDeckRiding || !GrappleAttached || GrappleAnchorObjectId == Guid.Empty || !Scene.IsValid() )
			return false;

		var anchor = Scene.Directory.FindByGuid( GrappleAnchorObjectId );
		return anchor is not null && anchor.IsValid() && anchor.Root == _deckTrack.GameObject.Root;
	}

	/// <summary>The walk / run speed in the body's frame for the animation: relative to the deck while carried (owner).</summary>
	public Vector3 AnimationGroundVelocity( PlayerController controller )
	{
		if ( IsDeckRiding && controller.Body is { IsValid: true } body )
			return body.Velocity;
		return controller.Velocity;
	}

	/// <summary>Local driver, first thing every physics step: follow the hull under the pawn (see the class summary).</summary>
	void TickDeckRide( float dt )
	{
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body;
		if ( _controller is null || !_controller.IsValid() || body is null || !body.IsValid() || dt <= 0f )
			return;

		// A seat, the stasis pod, a bed or a ragdoll carry the pawn their own way: let go without the hull's speed.
		if ( IsSeated || PodLocked || IsInBed || _ragdollFrozen || !body.MotionEnabled )
		{
			EndDeckRide( body, keepSpeed: false );
			ClearDeckTrack();
			return;
		}

		var floor = ResolveDeckUnderFeet();
		var candidate = floor ?? FindDeckBelow() ?? FindGrappleAnchorVehicle();
		var pos = GameObject.WorldPosition;
		var move = Vector3.Zero;
		var sampled = false;

		if ( candidate != _deckTrack )
		{
			if ( _deckRiding )
				EndDeckRide( body, keepSpeed: true );
			_deckTrack = candidate;
			_deckTrackHasVelocity = false;
			_deckTrackVelocity = Vector3.Zero;
			if ( candidate is not null )
				_deckTrackLastTx = candidate.GameObject.WorldTransform;
		}
		else if ( candidate is not null )
		{
			var tx = candidate.GameObject.WorldTransform;
			move = tx.PointToWorld( _deckTrackLastTx.PointToLocal( pos ) ) - pos;
			_deckTrackLastTx = tx;
			if ( move.Length > TerrainWorldUnits.MetersToEngine( DeckRideMaxStepMeters ) )
			{
				// The hull was put somewhere else: follow it from here on, but do not drag the pawn across the map.
				move = Vector3.Zero;
				_deckTrackHasVelocity = false;
				_deckTrackVelocity = Vector3.Zero;
			}
			else
			{
				var measured = move / dt;
				// A network copy of a hull moves with the frames, not the physics steps, so one step can see two frames of travel
				// and the next none: smooth over ~0.15 s.
				_deckTrackVelocity = _deckTrackHasVelocity
					? Vector3.Lerp( _deckTrackVelocity, measured, Math.Clamp( dt / 0.15f, 0f, 1f ) )
					: measured;
				_deckTrackHasVelocity = true;
				sampled = true;
			}
		}

		if ( floor is not null )
			_deckLastFloorAt = Time.NowDouble;

		var ride = candidate is not null
		           && (floor == candidate
		               || (_deckRiding && !GrappleAttached && !_controller.IsSwimming && !IsWingsuitDeployed
		                   && Time.NowDouble - _deckLastFloorAt <= Math.Max( 0.1f, DeckRideAirMaxSeconds )
		                   && IsDeckBelow( candidate )));
		// A pull to a quick-grapple point and the vault after it move the pawn in the hull's frame themselves.
		if ( IsQuickGrapplePulling || IsLedgePulling )
			ride = false;

		if ( ride && !_deckRiding )
			BeginDeckRide( body, candidate );
		else if ( !ride && _deckRiding )
			EndDeckRide( body, keepSpeed: true );

		if ( !_deckRiding )
			return;

		if ( sampled && move.LengthSquared > 1e-6f )
			GameObject.WorldPosition = pos + move;

		var local = candidate.GameObject.WorldTransform.PointToLocal( GameObject.WorldPosition );
		if ( (local - DeckRideLocalPosition).LengthSquared > 0.25f )
			DeckRideLocalPosition = local;

		// The deck's motion is in the carry: the controller walks, brakes and jumps relative to the deck.
		if ( floor == candidate && _controller.IsOnGround )
			_controller.GroundVelocity = Vector3.Zero;
	}

	/// <summary>The vehicle whose deck (or a piece built on it) the feet stand on; null on anything else or in the air.</summary>
	Vehicle ResolveDeckUnderFeet()
	{
		if ( !_controller.IsOnGround )
			return null;

		var ground = _controller.GroundObject;
		if ( ground is null || !ground.IsValid() )
			return null;

		var vehicle = ground.Components.GetInAncestorsOrSelf<Vehicle>();
		return vehicle is { IsValid: true, IsPreviewGhost: false } ? vehicle : null;
	}

	/// <summary>In the air over the hull already being followed (a jump on the deck): that hull, else null.</summary>
	Vehicle FindDeckBelow()
	{
		if ( _controller.IsOnGround || _deckTrack is not { IsValid: true } )
			return null;
		return IsDeckBelow( _deckTrack ) ? _deckTrack : null;
	}

	bool IsDeckBelow( Vehicle vehicle )
	{
		if ( vehicle is null || !vehicle.IsValid() )
			return false;
		if ( _controller.IsOnGround )
			return ResolveDeckUnderFeet() == vehicle;

		var from = GameObject.WorldPosition + Vector3.Up * 4f;
		var to = from - Vector3.Up * TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, DeckRideAirReachMeters ) );
		var tr = Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "player", "trigger" )
			.Run();
		return tr.Hit && tr.GameObject.IsValid() && tr.GameObject.Components.GetInAncestorsOrSelf<Vehicle>() == vehicle;
	}

	/// <summary>The vehicle the rope is tied to (only tracked, so landing on it from the rope keeps the speed right).</summary>
	Vehicle FindGrappleAnchorVehicle()
	{
		if ( !GrappleAttached || !Scene.IsValid() )
			return null;

		var id = GrappleQuickRootId != Guid.Empty ? GrappleQuickRootId : GrappleAnchorObjectId;
		if ( id == Guid.Empty )
			return null;

		var go = Scene.Directory.FindByGuid( id );
		var vehicle = go is not null && go.IsValid() ? go.Components.GetInAncestorsOrSelf<Vehicle>() : null;
		return vehicle is { IsValid: true, IsPreviewGhost: false } ? vehicle : null;
	}

	void BeginDeckRide( Rigidbody body, Vehicle deck )
	{
		_deckRiding = true;
		_deckLastFloorAt = Time.NowDouble;
		_deckSavedRotateWithGround = _controller.RotateWithGround;
		_controller.RotateWithGround = false;
		_deckYawLast = float.NaN;

		// From here the body's own speed means speed over the deck. Take the hull's speed off what the pawn brought (a rope
		// pulled it along at the hull's speed); anything left that is faster than a run - jumped on from the ground beside a
		// moving hull - is dropped, so the pawn is glued, not skidding down the deck.
		var deckVelocity = _deckTrackHasVelocity
			? _deckTrackVelocity
			: deck.IsSimulatingMachine && deck.Components.Get<Rigidbody>() is { IsValid: true, MotionEnabled: true } rb
				? rb.GetVelocityAtPoint( GameObject.WorldPosition )
				: Vector3.Zero;
		var rel = body.Velocity - deckVelocity;
		var flat = rel.WithZ( 0f );
		if ( flat.Length > DesignGroundMaxSpeed() )
			rel = new Vector3( 0f, 0f, rel.z );
		body.Velocity = rel;

		var id = deck.GameObject.Id;
		if ( DeckRideVehicleId != id )
			DeckRideVehicleId = id;
	}

	/// <summary>Stop carrying. <paramref name="keepSpeed"/>: the pawn leaves with the hull's speed (stepped, jumped or fell off).</summary>
	void EndDeckRide( Rigidbody body, bool keepSpeed )
	{
		if ( !_deckRiding )
			return;

		_deckRiding = false;
		_deckYawLast = float.NaN;
		if ( _controller is { IsValid: true } )
			_controller.RotateWithGround = _deckSavedRotateWithGround;

		if ( keepSpeed && _deckTrackHasVelocity && body is { IsValid: true, MotionEnabled: true } )
		{
			body.Velocity += _deckTrackVelocity;
			if ( body.Sleeping )
				body.Sleeping = false;
		}

		if ( DeckRideVehicleId != Guid.Empty )
			DeckRideVehicleId = Guid.Empty;
	}

	void ClearDeckTrack()
	{
		_deckTrack = null;
		_deckTrackHasVelocity = false;
		_deckTrackVelocity = Vector3.Zero;
	}

	Vehicle _proxyDeck;
	Guid _proxyDeckId;
	Vector3 _proxyDeckLocal;

	/// <summary>
	/// Every machine that does not move this pawn, every frame: a carried player is drawn at its synced spot on the deck, on
	/// the hull as this machine shows it. Its owner places it against the hull as the owner sees it - a network delay behind
	/// the driver's - and its position reaches here a delay later again, so at 50 mph the driver saw a passenger metres
	/// behind the boat. The spot is eased (it comes in at the network rate); off the deck the normal network position returns.
	/// </summary>
	void TickDeckRideProxyPlacement()
	{
		if ( IsLocalMovementDriver() || !DeckRideProxyPlacement || IsSeated || DeckRideVehicleId == Guid.Empty || !Scene.IsValid() )
		{
			_proxyDeckId = Guid.Empty;
			return;
		}

		var id = DeckRideVehicleId;
		if ( _proxyDeckId != id || _proxyDeck is not { IsValid: true } )
		{
			_proxyDeck = Scene.Directory.FindByGuid( id )?.Components.Get<Vehicle>();
			_proxyDeckId = id;
			_proxyDeckLocal = DeckRideLocalPosition;
		}

		if ( _proxyDeck is not { IsValid: true } )
			return;

		var target = DeckRideLocalPosition;
		_proxyDeckLocal = (target - _proxyDeckLocal).Length > TerrainWorldUnits.MetersToEngine( 4f )
			? target
			: Vector3.Lerp( _proxyDeckLocal, target, Math.Clamp( Time.Delta * 15f, 0f, 1f ) );
		GameObject.WorldPosition = _proxyDeck.GameObject.WorldTransform.PointToWorld( _proxyDeckLocal );
	}

	/// <summary>
	/// Local driver, every frame: the look and the body turn with the deck's yaw (the position swings round in the physics
	/// step). Every frame rather than every step so a turning hull does not judder the view.
	/// </summary>
	void TickDeckRideYaw()
	{
		if ( !IsDeckRiding || IsSeated || _controller is not { IsValid: true } )
		{
			_deckYawLast = float.NaN;
			return;
		}

		var yaw = FlatYawDegrees( _deckTrack.GameObject.WorldRotation );
		if ( float.IsNaN( yaw ) )
		{
			_deckYawLast = float.NaN;
			return;
		}

		if ( !float.IsNaN( _deckYawLast ) && _deckYawVehicle == _deckTrack )
			TurnLookWithVehicle( Angles.NormalizeAngle( yaw - _deckYawLast ) );

		_deckYawLast = yaw;
		_deckYawVehicle = _deckTrack;
	}

	/// <summary>Turn the look (and the body with it, at once) by a vehicle's yaw change; a jump of the hull's pose is skipped.</summary>
	void TurnLookWithVehicle( float deltaYaw )
	{
		if ( MathF.Abs( deltaYaw ) < 1e-4f || MathF.Abs( deltaYaw ) > 45f )
			return;

		CarryBodyYaw( deltaYaw );
		var eyes = _controller.EyeAngles;
		eyes.yaw += deltaYaw;
		_controller.EyeAngles = eyes;
	}

	/// <summary>Yaw (deg) of a rotation's forward laid flat; NaN when it points almost straight up or down.</summary>
	static float FlatYawDegrees( Rotation rotation )
	{
		var forward = rotation.Forward.WithZ( 0f );
		if ( forward.Length < 0.2f )
			return float.NaN;
		return MathF.Atan2( forward.y, forward.x ) * (180f / MathF.PI);
	}

	/// <summary>
	/// Local driver, every physics step: light at a hull this machine simulates (on its deck, against its rail, under its
	/// rope), the prefab's mass anywhere else. Mark 2026-12-28: "My body should cause no physics on the skiff, little to
	/// none. I can walk into the side rail of it and it moves." The controller drives the pawn by velocity, so its own
	/// walking does not change; only what the contact hands the hull does.
	/// </summary>
	void TickDeckRiderMass()
	{
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body;
		if ( _controller is null || !_controller.IsValid() || body is null || !body.IsValid() )
			return;

		var light = false;
		if ( !IsSeated && DeckRiderBodyMass > 0f )
		{
			var pad = TerrainWorldUnits.MetersToEngine( 1f );
			var pos = GameObject.WorldPosition;
			foreach ( var vehicle in Vehicle.Registered )
			{
				if ( vehicle is null || !vehicle.IsValid() || vehicle.IsPreviewGhost || !vehicle.IsSimulatingMachine )
					continue;
				if ( vehicle == _deckTrack || vehicle.IsNearHull( pos, pad ) )
				{
					light = true;
					break;
				}
			}
		}

		if ( light )
		{
			if ( !_deckMassLowered )
			{
				_deckSavedBodyMass = _controller.BodyMass;
				_deckMassLowered = true;
			}

			var mass = Math.Min( DeckRiderBodyMass, _deckSavedBodyMass > 0f ? _deckSavedBodyMass : DeckRiderBodyMass );
			if ( _controller.BodyMass != mass )
				_controller.BodyMass = mass;
			if ( body.MassOverride != mass )
				body.MassOverride = mass;
			return;
		}

		if ( !_deckMassLowered )
			return;

		_deckMassLowered = false;
		if ( _deckSavedBodyMass > 0f )
		{
			_controller.BodyMass = _deckSavedBodyMass;
			body.MassOverride = _deckSavedBodyMass;
		}
	}
}
