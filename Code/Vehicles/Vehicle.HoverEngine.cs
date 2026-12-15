using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The crank-started hover engine (first user: the Skiff, Mark 2026-12-13: "when the vehicle isn't in use
/// its on the ground but to get it started the player should need to turn a crankshaft near the rear ...
/// once thats going the vehicle lifts off the ground and is driveable ... 60 seconds after the player
/// lets go ... it should start powering down and slowly fall to the ground").
///
/// A hover vehicle with <see cref="HoverCrankStart"/> rests on the ground with its engine off. E on the
/// crank child (<see cref="CrankTag"/>) starts it on the host: the rotor spins up over
/// <see cref="HoverSpinUpSeconds"/>, then the hull rises to its hover height at
/// <see cref="HoverRiseRateMetersPerSecond"/>. It stays running while somebody stands at the tiller;
/// <see cref="HoverEngineIdleSeconds"/> after the driver lets go the host switches it off, the rotor winds
/// down and the hull sinks at <see cref="HoverPowerDownSinkRateMetersPerSecond"/> until it sits on the
/// ground again. Cranking is free and can be done at any time. A vehicle without the flag (the hover
/// platform) is always on.
///
/// The moving parts are prefab children found by name: <c>Rotor</c> (the Levite Drive's inner assembly)
/// spins about its local Z, <c>Crank</c> turns about its local Z while the rotor spins up (then it has
/// disengaged and stops), <c>Tiller</c> yaws with the steering and tilts with the throttle, and
/// <c>Wing_L</c> / <c>Wing_R</c> swing about their local Z (the hinge pin, square to the hull's side):
/// folded toward the bow while nobody drives, swept back <see cref="HoverWingDriveDegrees"/> while
/// driving, the wing on the inside of a turn coming forward toward <see cref="HoverWingTurnDegrees"/>
/// (Mark, Skiff redesign). The Skiff's crank now stands amidships on the deck, over the Levite Drive's
/// axle (the drive hangs under the hull). Every machine animates them from synced state (engine flag, seat occupants, the
/// driver's synced input), so nothing extra is networked.
/// </summary>
public sealed partial class Vehicle
{
	/// <summary>On the crank child (a box collider): E on that part starts the engine.</summary>
	public const string CrankTag = "vehiclecrank";

	[Property, Group( "Hover Engine" ), Title( "Crank Start" ), Description( "The engine is off until somebody turns the crank, and switches itself off after the driver has let go for Idle Seconds. Off = always running (the hover platform)." )]
	public bool HoverCrankStart { get; set; }

	[Property, Group( "Hover Engine" ), Title( "Idle Seconds" ), Description( "How long the engine keeps running with nobody at the tiller before it powers down." )]
	public float HoverEngineIdleSeconds { get; set; } = 60f;

	[Property, Group( "Hover Engine" ), Title( "Spin Up (seconds)" ), Description( "From the crank to the rotor at speed; the hull starts to rise when it gets there." )]
	public float HoverSpinUpSeconds { get; set; } = 3f;

	[Property, Group( "Hover Engine" ), Title( "Spin Down (seconds)" )]
	public float HoverSpinDownSeconds { get; set; } = 8f;

	[Property, Group( "Hover Engine" ), Title( "Rise Rate (m/s)" )]
	public float HoverRiseRateMetersPerSecond { get; set; } = 1f;

	[Property, Group( "Hover Engine" ), Title( "Power Down Sink Rate (m/s)" )]
	public float HoverPowerDownSinkRateMetersPerSecond { get; set; } = 0.4f;

	[Property, Group( "Hover Engine" ), Title( "Rotor Speed (deg/s)" )]
	public float HoverRotorDegreesPerSecond { get; set; } = 900f;

	[Property, Group( "Hover Engine" ), Title( "Tiller Swing (deg)" )]
	public float HoverTillerSwingDegrees { get; set; } = 22f;

	[Property, Group( "Hover Engine" ), Title( "Tiller Tilt (deg)" )]
	public float HoverTillerTiltDegrees { get; set; } = 10f;

	[Property, Group( "Hover Engine" ), Title( "Wing Folded Sweep (deg)" ), Description( "The sweep of the Wing_L / Wing_R pose saved in the prefab, from square to the hull (0) toward the stern; negative = folded toward the bow. Must match the prefab (Tools/item_models/skiff_models.py writes both)." )]
	public float HoverWingFoldedDegrees { get; set; } = -102f;

	[Property, Group( "Hover Engine" ), Title( "Wing Drive Sweep (deg)" ), Description( "Both wings swept this far back from square while somebody drives." )]
	public float HoverWingDriveDegrees { get; set; } = 65f;

	[Property, Group( "Hover Engine" ), Title( "Wing Turn Sweep (deg)" ), Description( "The wing on the inside of a full turn comes forward to this sweep (0 = square to the hull)." )]
	public float HoverWingTurnDegrees { get; set; } = 0f;

	[Property, Group( "Hover Engine" ), Title( "Wing Swing Rate (deg/s)" )]
	public float HoverWingSwingDegreesPerSecond { get; set; } = 90f;

	/// <summary>The rotor is being driven (host decides). Always true on a vehicle without <see cref="HoverCrankStart"/>.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool HoverEngineOn { get; private set; }

	/// <summary>The driver's pedals and bar as the simulating machine read them, for the tiller and drive visuals on every machine.</summary>
	[Sync]
	public float DriveInputThrottle { get; private set; }

	[Sync]
	public float DriveInputSteer { get; private set; }

	public bool IsHoverEngineRunning => !HoverCrankStart || HoverEngineOn;

	/// <summary>Sitting on the ground with the engine off: nothing to drive until it is cranked.</summary>
	public bool NeedsCrank => IsHover && HoverCrankStart && !HoverEngineOn;

	/// <summary>Origin above the ground when a hover vehicle is put down: on the ground for a crank-started one, at its minimum hover height otherwise.</summary>
	float HoverRestOriginHeightMeters => HoverCrankStart ? HoverHullBottomMeters : HoverHullBottomMeters + HoverMinHeightMeters;

	float _hostEngineIdleSeconds;
	/// <summary>Rotor speed 0..1 on the simulating machine (decides when the hull may rise).</summary>
	float _hoverSpin01;
	/// <summary>Rotor speed 0..1 for the visuals on this machine.</summary>
	float _hoverVisualSpin01;

	GameObject _rotorVisual, _crankVisual, _tillerVisual, _wingLeftVisual, _wingRightVisual;
	Rotation _tillerRest, _crankRest, _wingLeftRest, _wingRightRest;
	float _rotorDegrees, _crankDegrees, _visualSteer, _visualThrottle;
	/// <summary>Current wing sweeps (deg from square, + toward the stern) on this machine; NaN until collected.</summary>
	float _wingLeftSweep = float.NaN, _wingRightSweep = float.NaN;
	bool _hoverVisualsCollected;

	public bool IsCrankHit( Vector3 hitPosition )
	{
		if ( !HoverCrankStart )
			return false;

		foreach ( var child in GameObject.GetAllObjects( true ) )
		{
			if ( !child.Tags.Has( CrankTag ) )
				continue;

			var box = child.Components.Get<BoxCollider>();
			if ( box is null || !box.IsValid() )
				continue;

			var local = child.WorldTransform.PointToLocal( hitPosition ) - box.Center;
			var half = box.Scale * 0.5f + 3f;
			if ( MathF.Abs( local.x ) <= half.x && MathF.Abs( local.y ) <= half.y && MathF.Abs( local.z ) <= half.z )
				return true;
		}

		return false;
	}

	/// <summary>Can this viewer turn the crank right now?</summary>
	public bool CanCrank( GameObject viewer )
		=> NeedsCrank && !IsBroken && !IsUnderConstruction && viewer is { IsValid: true }
		   && viewer.Components.Get<PlayerMovement>() is { IsSeated: false };

	/// <summary>Host: start the engine. Free, any time it is off.</summary>
	public bool HostTryCrank( GameObject pawn )
	{
		if ( !HasHostAuthority || IsPreviewGhost || !CanCrank( pawn ) )
			return false;

		HoverEngineOn = true;
		_hostEngineIdleSeconds = 0f;
		return true;
	}

	/// <summary>Dev (<c>vehicle_crank</c>): switch the engine on or off without a pawn.</summary>
	public void HostSetHoverEngine( bool on )
	{
		if ( !HasHostAuthority || !HoverCrankStart )
			return;

		HoverEngineOn = on;
		_hostEngineIdleSeconds = 0f;
	}

	/// <summary>Host, every physics step: the idle timer that powers a crank-started engine down once nobody holds the tiller.</summary>
	void HostTickHoverEngine()
	{
		if ( !IsHover || !HoverCrankStart || !HoverEngineOn )
			return;

		if ( HasDriver || VehicleDevCommands.TryGetSimulatedInput( this, out _, out _ ) )
		{
			_hostEngineIdleSeconds = 0f;
			return;
		}

		_hostEngineIdleSeconds += Scene.FixedDelta;
		if ( _hostEngineIdleSeconds >= Math.Max( 0f, HoverEngineIdleSeconds ) )
			HoverEngineOn = false;
	}

	public float HoverEngineIdleSecondsLeft => HoverEngineOn ? Math.Max( 0f, HoverEngineIdleSeconds - _hostEngineIdleSeconds ) : 0f;

	float AdvanceSpin( float spin, float dt )
	{
		if ( IsHoverEngineRunning )
			return Math.Min( 1f, spin + dt / Math.Max( 0.1f, HoverSpinUpSeconds ) );
		return Math.Max( 0f, spin - dt / Math.Max( 0.1f, HoverSpinDownSeconds ) );
	}

	/// <summary>
	/// Simulating machine: where a crank-started hull aims. Rotor at speed = up to the hover height; engine
	/// off = down to the ground. Returns false when it sits on the ground and nothing should push it.
	/// </summary>
	bool TickCrankHoverTarget( float dt )
	{
		_hoverSpin01 = AdvanceSpin( _hoverSpin01, dt );

		var cruise = Math.Max( 0.1f, HoverMinHeightMeters );
		if ( HoverEngineOn && _hoverSpin01 >= 1f )
			HoverTargetHeightMeters = Math.Min( cruise, HoverTargetHeightMeters + Math.Max( 0f, HoverRiseRateMetersPerSecond ) * dt );
		else if ( !HoverEngineOn && HoverTargetHeightMeters > 0f )
			HoverTargetHeightMeters = Math.Max( 0f, HoverTargetHeightMeters - Math.Max( 0f, HoverPowerDownSinkRateMetersPerSecond ) * dt );

		return HoverTargetHeightMeters > 0.02f;
	}

	/// <summary>May the driver's pedals move a crank-started hull? Only once it has left the ground.</summary>
	bool HoverDriveReady => !HoverCrankStart || ( HoverEngineOn && HoverTargetHeightMeters >= HoverMinHeightMeters * 0.5f );

	void CollectHoverVisuals()
	{
		_hoverVisualsCollected = true;
		foreach ( var child in GameObject.GetAllObjects( true ) )
		{
			if ( !child.IsValid() || child == GameObject )
				continue;

			var name = child.Name ?? string.Empty;
			if ( name.Equals( "Rotor", StringComparison.OrdinalIgnoreCase ) )
				_rotorVisual = child;
			else if ( name.Equals( "Crank", StringComparison.OrdinalIgnoreCase ) )
			{
				_crankVisual = child;
				_crankRest = child.LocalRotation;
			}
			else if ( name.Equals( "Tiller", StringComparison.OrdinalIgnoreCase ) )
			{
				_tillerVisual = child;
				_tillerRest = child.LocalRotation;
			}
			else if ( name.Equals( "Wing_L", StringComparison.OrdinalIgnoreCase ) )
			{
				_wingLeftVisual = child;
				_wingLeftRest = child.LocalRotation;
			}
			else if ( name.Equals( "Wing_R", StringComparison.OrdinalIgnoreCase ) )
			{
				_wingRightVisual = child;
				_wingRightRest = child.LocalRotation;
			}
		}
		_wingLeftSweep = _wingRightSweep = HoverWingFoldedDegrees;
	}

	/// <summary>Are the wings out? While somebody drives a running, finished vehicle (seat occupants and inputs are synced, so every machine agrees).</summary>
	bool WingsDeployed => !IsUnderConstruction && IsHoverEngineRunning
		&& ( HasDriver || MathF.Abs( DriveInputThrottle ) > 0.01f || MathF.Abs( DriveInputSteer ) > 0.01f );

	/// <summary>Where a wing aims: folded, swept back, or (inside of the turn) coming forward toward square. turn01 = how hard this wing's side turns.</summary>
	float WingSweepTarget( float turn01 )
		=> WingsDeployed
			? HoverWingDriveDegrees + ( HoverWingTurnDegrees - HoverWingDriveDegrees ) * Math.Clamp( turn01, 0f, 1f )
			: HoverWingFoldedDegrees;

	/// <summary>A steady swing that eases off over the last 25 degrees and lands exactly on the target.</summary>
	static float SwingTowards( float from, float to, float maxStep )
	{
		var gap = MathF.Abs( to - from );
		var step = maxStep * Math.Clamp( gap / 25f, 0.25f, 1f );
		return gap <= step ? to : from + MathF.Sign( to - from ) * step;
	}

	/// <summary>Every machine, every frame: rotor, crank, tiller, wings.</summary>
	void UpdateHoverVisuals( float dt )
	{
		if ( !IsHover )
			return;
		if ( !_hoverVisualsCollected )
			CollectHoverVisuals();
		if ( _rotorVisual is null && _tillerVisual is null && _wingLeftVisual is null && _wingRightVisual is null )
			return;

		var spinBefore = _hoverVisualSpin01;
		_hoverVisualSpin01 = IsUnderConstruction ? 0f : AdvanceSpin( _hoverVisualSpin01, dt );
		var spin = _hoverVisualSpin01;

		// Steer +1 = left: turning left brings the left wing forward, turning right the right one.
		var steerTarget = IsUnderConstruction ? 0f : DriveInputSteer;
		var throttleTarget = IsUnderConstruction ? 0f : DriveInputThrottle;
		var leftTarget = WingSweepTarget( _visualSteer );
		var rightTarget = WingSweepTarget( -_visualSteer );

		// Parked, wings folded and nobody steering: nothing moves, nothing to write.
		if ( spin <= 0f && spinBefore <= 0f && MathF.Abs( steerTarget - _visualSteer ) < 0.001f && MathF.Abs( throttleTarget - _visualThrottle ) < 0.001f
			 && leftTarget == _wingLeftSweep && rightTarget == _wingRightSweep )
			return;

		var follow = Math.Min( 1f, dt * 8f );
		_visualSteer += ( steerTarget - _visualSteer ) * follow;
		_visualThrottle += ( throttleTarget - _visualThrottle ) * follow;

		_rotorDegrees = ( _rotorDegrees + spin * HoverRotorDegreesPerSecond * dt ) % 360f;
		if ( _rotorVisual is { IsValid: true } )
			_rotorVisual.LocalRotation = Rotation.FromYaw( _rotorDegrees );

		// The crank is turned by hand while the rotor comes up to speed, then it disengages and stops.
		if ( _crankVisual is { IsValid: true } && IsHoverEngineRunning && spin < 1f )
		{
			_crankDegrees = ( _crankDegrees + 360f * dt ) % 360f;
			_crankVisual.LocalRotation = _crankRest * Rotation.FromYaw( _crankDegrees );
		}

		if ( _tillerVisual is { IsValid: true } )
			_tillerVisual.LocalRotation = _tillerRest * Rotation.FromYaw( _visualSteer * HoverTillerSwingDegrees ) * Rotation.FromPitch( _visualThrottle * HoverTillerTiltDegrees );

		// The wings swing about their hinge pins (local Z), rate-limited; the prefab pose is the folded sweep.
		var step = Math.Max( 0f, HoverWingSwingDegreesPerSecond ) * dt;
		_wingLeftSweep = SwingTowards( _wingLeftSweep, leftTarget, step );
		_wingRightSweep = SwingTowards( _wingRightSweep, rightTarget, step );
		if ( _wingLeftVisual is { IsValid: true } )
			_wingLeftVisual.LocalRotation = _wingLeftRest * Rotation.FromYaw( HoverWingFoldedDegrees - _wingLeftSweep );
		if ( _wingRightVisual is { IsValid: true } )
			_wingRightVisual.LocalRotation = _wingRightRest * Rotation.FromYaw( HoverWingFoldedDegrees - _wingRightSweep );
	}
}
