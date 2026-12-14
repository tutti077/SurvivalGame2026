using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Wingsuit levels (Mark 2026-11-24: "We should add some different kinds of wingsuits"), picked per machine on
/// Settings → Dev tools (<see cref="DevToolsSettings.WingsuitLevel"/>, <c>wingsuit_level</c>) and locked in when the suit
/// opens (<see cref="WingsuitFlightLevel"/>, synced so every peer poses it):
/// <list type="number">
/// <item><b>Drag suit</b> - no steering: it keeps the momentum the player brought in but does not hold it - horizontal
/// speed tapers off (<see cref="WingsuitChuteHorizontalDrag"/>) until the pawn just falls at
/// <see cref="WingsuitDragFallMetersPerSecond"/> (Mark 2026-11-24: "it slowly tapers off until the player is just
/// falling slowly ... its not a parachute"). WASD does nothing.</item>
/// <item><b>Light wingsuit</b> - the level 3 glide (tip, bank, dive for speed) with a short glide
/// (<see cref="WingsuitLightGlideRatio"/>) and a dearer climb (<see cref="WingsuitLightClimbCostScale"/>): it "just
/// doesnt maintain height very well".</item>
/// <item><b>Wingsuit</b> - the glide in <c>PlayerMovement.Wingsuit.cs</c>, unchanged.</item>
/// <item><b>Powered wingsuit</b> - the glide, plus Shift (the sprint action) pushes along the nose while the player
/// carries fuel: one <see cref="WingsuitFuelResourceId"/> buys <see cref="WingsuitThrustSecondsPerFuel"/> s of thrust
/// (the owner asks the host to burn it, <see cref="RpcHostBurnWingsuitFuel"/>). Thrust also cancels the level-flight
/// glide slope, so powered flight can hold height.</item>
/// <item><b>Hoverboard</b> - not really a wingsuit (Mark 2026-11-24: "the last wingsuit isnt really a wingsuit.. its
/// different. We can kinda hide that for now"), so the Dev tools stepper stops at <see cref="WingsuitMenuLevelCount"/>
/// and only <c>wingsuit_level 5</c> picks it. The pawn stands on the suit: W / S drive along the board's own heading,
/// A / D turn the board in the air (no sideways flight), Shift climbs and Ctrl sinks
/// (<see cref="WingsuitHoverClimbMeters"/>); the mouse only looks. Slower than the glide
/// (<see cref="WingsuitHoverTopSpeedMeters"/>), no fuel, rides <see cref="WingsuitHoverRideHeightMeters"/> over the
/// ground instead of landing; Space steps off.</item>
/// </list>
/// Levels 1 and 5 keep the root upright (yaw = the view / the board's heading); 1 lies the body flat belly-down (the
/// glide pose), 5 stands it on the board (<c>PlayerAnimation.Wingsuit.cs</c>). Designer values here are meters (pawn scale,
/// <c>BodyHeight / 1.8</c>), converted once in <see cref="WingsuitUnitsPerMeter"/>.
/// </summary>
partial class PlayerMovement
{
	public const int WingsuitLevelCount = 5;

	/// <summary>The Dev tools stepper's top level: the hoverboard (5) is hidden there, console only.</summary>
	public const int WingsuitMenuLevelCount = 4;

	public static string WingsuitLevelName( int level ) => level switch
	{
		1 => "Drag suit",
		2 => "Light wingsuit",
		3 => "Wingsuit",
		4 => "Powered wingsuit",
		5 => "Hoverboard",
		_ => "Wingsuit"
	};

	/// <summary>Not a parachute (Mark 2026-11-24: "Slow fall should be a little faster as well") - was 10.</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "1 Drag suit: fall speed (m/s)" ), Range( 2f, 40f ), Step( 0.5f )]
	public float WingsuitDragFallMetersPerSecond { get; set; } = 15f;

	/// <summary>How fast the momentum the player brought in tapers off (1/s; 0.3 = about 3 s to lose two thirds).</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "1 Drag suit: momentum taper (1/s)" ), Range( 0f, 6f ), Step( 0.05f )]
	public float WingsuitChuteHorizontalDrag { get; set; } = 0.3f;

	/// <summary>How fast a fast fall settles to the suit's fall speed after it opens (higher = harder catch).</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "1 Drag suit: fall catch (1/s)" ), Range( 0.1f, 10f ), Step( 0.1f )]
	public float WingsuitChuteCatchRate { get; set; } = 1.5f;

	/// <summary>Level 2's glide ratio (level 3 uses <see cref="WingsuitGlideRatio"/>, 5): level flight sinks this much faster.</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "2 Light wingsuit: glide ratio (distance : height)" ), Range( 1f, 12f ), Step( 0.25f )]
	public float WingsuitLightGlideRatio { get; set; } = 2f;

	/// <summary>Level 2's climb cost (level 3: <see cref="WingsuitClimbCostScale"/>, 1.15) - a pull-up spends speed faster.</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "2 Light wingsuit: climb cost scale" ), Range( 1f, 3f ), Step( 0.05f )]
	public float WingsuitLightClimbCostScale { get; set; } = 1.6f;

	/// <summary>
	/// Keeps gaining speed in a 50 degree climb (Mark 2026-11-24: "when i point the wingsuit up and hit shift then it should
	/// be still increasing speed ... that angle should be like 50 degrees or more"). A climb really costs about
	/// (1 + <see cref="WingsuitClimbCostScale"/>) x g x sin(pitch) - the coded climb cost plus the controller's own air
	/// gravity, which leaks into the glide every tick - plus ~0.17 x speed of drag (the rigidbody's 0.1 linear damping,
	/// base drag, nose-up bleed). Measured at 50 degrees: 15 and 24 lost speed outright, 42 settled at ~42 m/s; 55 keeps
	/// accelerating there and settles near 70 m/s at 70 degrees. Fuel (1 per 5 s) is the limit, not the thrust, and the
	/// thrust fades out under the wingsuit height limit (<c>PlayerMovement.Altitude.cs</c>).
	/// </summary>
	[Property, Group( "Wingsuit Levels" ), Title( "4 Powered: thrust (m/s²)" ), Range( 1f, 100f ), Step( 0.5f )]
	public float WingsuitThrustMetersPerSecondSq { get; set; } = 55f;

	/// <summary>Was 10 (Mark 2026-11-24: "Wingsuit level 4 is basically a plane ... Maybe 1 for every 5 seconds of boost").</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "4 Powered: thrust seconds per fuel" ), Range( 1f, 120f ), Step( 1f )]
	public float WingsuitThrustSecondsPerFuel { get; set; } = 5f;

	[Property, Group( "Wingsuit Levels" ), Title( "4 Powered: fuel resource id" )]
	public string WingsuitFuelResourceId { get; set; } = "crafted_fuel";

	[Property, Group( "Wingsuit Levels" ), Title( "5 Hoverboard: top speed (m/s)" ), Range( 5f, 120f ), Step( 1f )]
	public float WingsuitHoverTopSpeedMeters { get; set; } = 25f;

	[Property, Group( "Wingsuit Levels" ), Title( "5 Hoverboard: accel (m/s²)" ), Range( 1f, 60f ), Step( 0.5f )]
	public float WingsuitHoverAccelMeters { get; set; } = 12f;

	/// <summary>A / D turn the board's heading this fast (the board turns, it never slides sideways).</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "5 Hoverboard: turn rate (deg/s)" ), Range( 20f, 360f ), Step( 5f )]
	public float WingsuitHoverTurnRate { get; set; } = 90f;

	/// <summary>Shift climbs / Ctrl sinks at this speed.</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "5 Hoverboard: climb speed (m/s)" ), Range( 1f, 40f ), Step( 0.5f )]
	public float WingsuitHoverClimbMeters { get; set; } = 8f;

	/// <summary>With no W / S (or no Shift / Ctrl) held the board slows to a hover at this rate.</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "5 Hoverboard: brake (1/s)" ), Range( 0f, 10f ), Step( 0.1f )]
	public float WingsuitHoverBrake { get; set; } = 2f;

	/// <summary>The board never comes lower than this over the ground; it does not land by itself (Space steps off).</summary>
	[Property, Group( "Wingsuit Levels" ), Title( "5 Hoverboard: ride height (m)" ), Range( 0.3f, 5f ), Step( 0.05f )]
	public float WingsuitHoverRideHeightMeters { get; set; } = 1f;

	/// <summary>Level of the suit that is open now (owner writes it at deploy); presentation reads it on every peer.</summary>
	[Sync] public int WingsuitFlightLevel { get; private set; } = 3;

	/// <summary>Owner: true on the fixed ticks the powered suit is pushing (debug readout).</summary>
	public bool IsWingsuitThrusting { get; private set; }

	/// <summary>Open, standing on the board (level 5) - every peer.</summary>
	public bool IsWingsuitHoverboard => WingsuitDeployed && WingsuitFlightLevel == 5;

	/// <summary>Levels 2, 3 and 4 fly the pitched glide; 1 and 5 stay upright.</summary>
	bool WingsuitLevelGlides => WingsuitFlightLevel is 2 or 3 or 4;

	/// <summary>The glide's level-flight slope for this level (the light wingsuit sinks faster).</summary>
	float WingsuitLevelGlideRatio => WingsuitFlightLevel == 2 ? WingsuitLightGlideRatio : WingsuitGlideRatio;

	/// <summary>The glide's climb cost for this level (the light wingsuit pays more to pull up).</summary>
	float WingsuitLevelClimbCostScale => WingsuitFlightLevel == 2 ? WingsuitLightClimbCostScale : WingsuitClimbCostScale;

	/// <summary>
	/// Drag suit vertical speed (u/s), carried tick to tick by the suit itself: the controller still adds its
	/// own air gravity to the body each step, so re-reading <c>body.Velocity.z</c> settled 1.67x too fast (16.7 m/s for
	/// a 10 m/s suit, measured 2026-11-24). NaN = take the body's on the first tick after opening.
	/// </summary>
	float _wingsuitChuteVz = float.NaN;

	/// <summary>Hoverboard velocity (u/s), carried by the board for the same reason; null = take the body's.</summary>
	Vector3? _wingsuitHoverVel;

	/// <summary>
	/// Idle hoverboard: the height it holds once braked to a stop. The controller's own air gravity still reaches the body
	/// a little each step (an idle board sank 0.25 m/s on velocity alone, 2026-11-24), so idle holds a height, not a speed.
	/// </summary>
	float? _wingsuitHoverHoldZ;

	/// <summary>Thrust already paid for (s) - kept across deploys, so a burnt fuel unit is never lost.</summary>
	float _wingsuitThrustBankSeconds;

	float WingsuitUnitsPerMeter()
	{
		if ( _controller is null )
			_controller = Components.Get<PlayerController>();
		return (_controller is not null ? Math.Max( 24f, _controller.BodyHeight ) : 72f) / 1.8f;
	}

	/// <summary>Owner, at deploy: lock in this machine's dev level for the whole flight.</summary>
	void PickWingsuitFlightLevel()
	{
		WingsuitFlightLevel = Math.Clamp( DevToolsSettings.WingsuitLevel, 1, WingsuitLevelCount );
		_wingsuitChuteVz = float.NaN;
		_wingsuitHoverVel = null;
		_wingsuitHoverHoldZ = null;
		IsWingsuitThrusting = false;
	}


	float GetWingsuitViewYaw( out Rotation look )
	{
		var cam = BuildViewCamera.Resolve( GameObject );
		look = cam.IsValid() ? cam.WorldRotation : Rotation.FromYaw( _wingsuitYaw );
		return look.Angles().yaw;
	}

	/// <summary>Upright modes: the root turns with the view (yaw only), like the glide's pitched root.</summary>
	void FaceWingsuitRootUpright( float yaw )
	{
		_wingsuitYaw = yaw;
		_wingsuitPitch = 0f;
		_wingsuitRoll = 0f;
		GameObject.WorldRotation = Rotation.FromYaw( yaw );
		Transform.ClearInterpolation();
	}

	/// <summary>
	/// Level 1 (after the ground / water / grapple checks of <see cref="TickWingsuitFlight"/>): gravity is integrated
	/// here, so the fall settles to the suit's speed instead of the ~80 m/s freefall; the horizontal momentum carried in
	/// tapers off with no steering.
	/// </summary>
	void TickWingsuitChute( float dt, Rigidbody body )
	{
		SetWingsuitGlideGravity( body, glideNoGravity: true );

		var unitsPerMeter = WingsuitUnitsPerMeter();
		var fall = Math.Max( 0.5f, WingsuitDragFallMetersPerSecond ) * unitsPerMeter;
		var gravity = Scene.IsValid() ? Scene.PhysicsWorld.Gravity.Length : 800f;

		var vel = body.Velocity;
		// Slower than the suit's fall: gravity, capped at it. Faster (opened mid-freefall): settle down to it.
		var vz = float.IsNaN( _wingsuitChuteVz ) ? vel.z : _wingsuitChuteVz;
		if ( vz > -fall )
			vz = Math.Max( vz - gravity * dt, -fall );
		else
			vz = -fall + (vz + fall) * MathF.Exp( -WingsuitChuteCatchRate * dt );

		var yaw = GetWingsuitViewYaw( out _ );
		var flat = vel.WithZ( 0f ) * MathF.Exp( -WingsuitChuteHorizontalDrag * dt );

		_wingsuitChuteVz = vz;
		body.Velocity = flat.WithZ( vz );
		FaceWingsuitRootUpright( yaw );
	}

	/// <summary>
	/// Level 5, the whole tick (it skips the glide's ground stow - the board rides over the ground). W / S drive along the
	/// board's heading (<see cref="_wingsuitYaw"/>, set from the view when it opens), A / D turn that heading, Shift climbs,
	/// Ctrl sinks; with no W / S it brakes, with no Shift / Ctrl it holds its height. The mouse only looks.
	/// </summary>
	void TickWingsuitHoverboard( float dt )
	{
		if ( _controller is not null && _controller.IsSwimming )
		{
			StowWingsuitIntoWater();
			return;
		}

		if ( GrappleAttached )
		{
			StowWingsuit( keepMomentum: true );
			return;
		}

		var body = Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return;

		SetWingsuitGlideGravity( body, glideNoGravity: true );

		var unitsPerMeter = WingsuitUnitsPerMeter();
		var forward = (GameInput.Down( "Forward" ) ? 1f : 0f) - (GameInput.Down( "Backward" ) ? 1f : 0f);
		var turn = (GameInput.Down( "Left" ) ? 1f : 0f) - (GameInput.Down( "Right" ) ? 1f : 0f);
		var climb = (!string.IsNullOrWhiteSpace( SprintInputAction ) && GameInput.Down( SprintInputAction ) ? 1f : 0f)
		            - (!string.IsNullOrWhiteSpace( SneakInputAction ) && GameInput.Down( SneakInputAction ) ? 1f : 0f);

		var yaw = _wingsuitYaw + turn * WingsuitHoverTurnRate * dt;
		var heading = Rotation.FromYaw( yaw ).Forward;

		var vel = _wingsuitHoverVel ?? body.Velocity;
		var brake = MathF.Exp( -WingsuitHoverBrake * dt );

		var flat = vel.WithZ( 0f );
		if ( MathF.Abs( forward ) > 0f )
		{
			var target = heading * (forward * WingsuitHoverTopSpeedMeters * unitsPerMeter);
			var delta = target - flat;
			var step = WingsuitHoverAccelMeters * unitsPerMeter * dt;
			flat += delta.Length > step ? delta.Normal * step : delta;
		}
		else
			flat *= brake;

		var vz = vel.z;
		// Under the wingsuit height limit Shift's climb fades out (PlayerMovement.Altitude.cs).
		var lift = WingsuitAltitudeLift();
		if ( climb > 0f )
			climb *= lift;

		if ( MathF.Abs( climb ) > 0f )
		{
			var target = climb * WingsuitHoverClimbMeters * unitsPerMeter;
			var step = WingsuitHoverAccelMeters * unitsPerMeter * dt;
			vz += Math.Clamp( target - vz, -step, step );
			_wingsuitHoverHoldZ = null;
		}
		else
		{
			vz *= brake;

			// Braked to (almost) still vertically: hold this height.
			if ( _wingsuitHoverHoldZ is null && MathF.Abs( vz ) < unitsPerMeter )
				_wingsuitHoverHoldZ = GameObject.WorldPosition.z;
			if ( _wingsuitHoverHoldZ is { } holdZ )
				vz = Math.Clamp( (holdZ - GameObject.WorldPosition.z) * 4f, -unitsPerMeter * 2f, unitsPerMeter * 2f );
		}

		vel = ApplyWingsuitAltitudeLimit( flat.WithZ( vz ), lift );

		// Ride height: one short ray under the feet; inside the band the board pushes up (never pulls down).
		var ride = Math.Max( 0.1f, WingsuitHoverRideHeightMeters ) * unitsPerMeter;
		var feet = GameObject.WorldPosition;
		var tr = Scene.Trace.Ray( feet + Vector3.Up * 8f, feet + Vector3.Down * ride )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger" )
			.Run();
		if ( tr.Hit )
		{
			var above = feet.z - tr.HitPosition.z;
			vel.z = Math.Max( vel.z, (ride - above) * 6f );
			// An idle hold under the ride height would fight the push: hold at the ride height instead.
			if ( _wingsuitHoverHoldZ is { } low && low < tr.HitPosition.z + ride )
				_wingsuitHoverHoldZ = tr.HitPosition.z + ride;
		}

		_wingsuitHoverVel = vel;
		body.Velocity = vel;
		FaceWingsuitRootUpright( yaw );
	}

	/// <summary>
	/// Level 4, from the glide tick: extra airspeed along the nose (u/s²) while Shift is held and fuel lasts. An empty
	/// bank buys <see cref="WingsuitThrustSecondsPerFuel"/> s for one fuel the owner can see in its bag or hotbar; the
	/// host burns it. Not while stalled (the wing has quit flying).
	/// </summary>
	float TickWingsuitThrust( float dt )
	{
		IsWingsuitThrusting = false;
		if ( WingsuitFlightLevel != 4 || _wingsuitGravityPlummet || string.IsNullOrWhiteSpace( SprintInputAction ) )
			return 0f;
		if ( !GameInput.Down( SprintInputAction ) )
			return 0f;

		// Fades out under the wingsuit height limit and does nothing above it (no fuel burnt there either).
		var lift = WingsuitAltitudeLift();
		if ( lift <= 0f )
			return 0f;

		if ( _wingsuitThrustBankSeconds <= 0f )
		{
			var inventory = Components.Get<PlayerInventory>();
			if ( inventory is null || inventory.CountResource( WingsuitFuelResourceId ) <= 0 )
				return 0f;

			_wingsuitThrustBankSeconds += Math.Max( 0.1f, WingsuitThrustSecondsPerFuel );
			RpcHostBurnWingsuitFuel();
		}

		_wingsuitThrustBankSeconds -= dt;
		IsWingsuitThrusting = true;
		return WingsuitThrustMetersPerSecondSq * WingsuitUnitsPerMeter() * lift;
	}

	/// <summary>Owner → host: burn one fuel for powered-suit thrust (the host takes it from the bag / hotbar once).</summary>
	[Rpc.Host]
	void RpcHostBurnWingsuitFuel()
	{
		if ( Rpc.Caller is { } caller && GameObject.Network.Owner is { } owner && caller.Id != owner.Id )
			return;

		var inventory = Components.Get<PlayerInventory>();
		if ( inventory is null )
			return;

		inventory.HostTryConsumeResources( new[] { new CraftingIngredient { ResourceId = WingsuitFuelResourceId, Amount = 1 } } );
	}

	/// <summary>Debug readout line for the level (and the powered suit's fuel).</summary>
	string GetWingsuitLevelDebugText()
	{
		var text = $"level {WingsuitFlightLevel} {WingsuitLevelName( WingsuitFlightLevel )}";
		if ( WingsuitFlightLevel == 4 )
		{
			var fuel = Components.Get<PlayerInventory>()?.CountResource( WingsuitFuelResourceId ) ?? 0;
			text += $"  {(IsWingsuitThrusting ? "THRUST" : "Shift = thrust")}  {Math.Max( 0f, _wingsuitThrustBankSeconds ):0.0} s paid, {fuel} fuel";
		}
		return text;
	}
}
