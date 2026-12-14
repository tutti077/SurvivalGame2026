using System;
using System.Collections.Generic;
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
/// The moving parts are prefab children found by name: <c>Rotor</c> and <c>Core</c> spin,
/// <c>Petal_*</c> hinge open about their local Y axis, <c>Crank</c> turns while the rotor spins up,
/// <c>Tiller</c> yaws with the steering and tilts with the throttle, <c>DriveAssembly</c> leans into the
/// turn and <c>Linkage</c> follows the tiller. Every machine animates them from the synced engine flag
/// and the driver's synced input.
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

	[Property, Group( "Hover Engine" ), Title( "Petal Open Angle (deg)" ), Description( "How far each Petal_* child swings out about its local Y axis when the rotor is at speed. The prefab's pose is the closed bud." )]
	public float HoverPetalOpenDegrees { get; set; } = 70f;

	[Property, Group( "Hover Engine" ), Title( "Tiller Swing (deg)" )]
	public float HoverTillerSwingDegrees { get; set; } = 22f;

	[Property, Group( "Hover Engine" ), Title( "Tiller Tilt (deg)" )]
	public float HoverTillerTiltDegrees { get; set; } = 10f;

	[Property, Group( "Hover Engine" ), Title( "Drive Lean (deg)" ), Description( "How far the drive assembly leans into a turn and toward the throttle." )]
	public float HoverDriveLeanDegrees { get; set; } = 9f;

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

	GameObject _rotorVisual, _coreVisual, _crankVisual, _tillerVisual, _driveAssemblyVisual, _linkageVisual;
	Rotation _tillerRest, _driveAssemblyRest, _linkageRest;
	readonly List<(GameObject Object, Rotation Closed)> _petalVisuals = new();
	float _rotorDegrees, _crankDegrees, _visualSteer, _visualThrottle;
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
		_petalVisuals.Clear();
		foreach ( var child in GameObject.GetAllObjects( true ) )
		{
			if ( !child.IsValid() || child == GameObject )
				continue;

			var name = child.Name ?? string.Empty;
			if ( name.StartsWith( "Petal_", StringComparison.OrdinalIgnoreCase ) )
				_petalVisuals.Add( (child, child.LocalRotation) );
			else if ( name.Equals( "Rotor", StringComparison.OrdinalIgnoreCase ) )
				_rotorVisual = child;
			else if ( name.Equals( "Core", StringComparison.OrdinalIgnoreCase ) )
				_coreVisual = child;
			else if ( name.Equals( "Crank", StringComparison.OrdinalIgnoreCase ) )
				_crankVisual = child;
			else if ( name.Equals( "Tiller", StringComparison.OrdinalIgnoreCase ) )
			{
				_tillerVisual = child;
				_tillerRest = child.LocalRotation;
			}
			else if ( name.Equals( "DriveAssembly", StringComparison.OrdinalIgnoreCase ) )
			{
				_driveAssemblyVisual = child;
				_driveAssemblyRest = child.LocalRotation;
			}
			else if ( name.Equals( "Linkage", StringComparison.OrdinalIgnoreCase ) )
			{
				_linkageVisual = child;
				_linkageRest = child.LocalRotation;
			}
		}
	}

	/// <summary>Every machine, every frame: rotor, core, petals, crank, tiller, drive lean.</summary>
	void UpdateHoverVisuals( float dt )
	{
		if ( !IsHover )
			return;
		if ( !_hoverVisualsCollected )
			CollectHoverVisuals();
		if ( _rotorVisual is null && _petalVisuals.Count == 0 && _tillerVisual is null )
			return;

		var spinBefore = _hoverVisualSpin01;
		_hoverVisualSpin01 = IsUnderConstruction ? 0f : AdvanceSpin( _hoverVisualSpin01, dt );
		var spin = _hoverVisualSpin01;

		// Parked with the bud closed and nobody steering: nothing moves, nothing to write.
		var steerTarget = IsUnderConstruction ? 0f : DriveInputSteer;
		var throttleTarget = IsUnderConstruction ? 0f : DriveInputThrottle;
		if ( spin <= 0f && spinBefore <= 0f && MathF.Abs( steerTarget - _visualSteer ) < 0.001f && MathF.Abs( throttleTarget - _visualThrottle ) < 0.001f )
			return;

		var follow = Math.Min( 1f, dt * 8f );
		_visualSteer += ( steerTarget - _visualSteer ) * follow;
		_visualThrottle += ( throttleTarget - _visualThrottle ) * follow;

		_rotorDegrees = ( _rotorDegrees + spin * HoverRotorDegreesPerSecond * dt ) % 360f;
		if ( _rotorVisual is { IsValid: true } )
			_rotorVisual.LocalRotation = Rotation.FromYaw( _rotorDegrees );
		if ( _coreVisual is { IsValid: true } )
			_coreVisual.LocalRotation = Rotation.FromYaw( -_rotorDegrees * 0.35f );

		// The crank is turned by hand while the rotor comes up to speed, then it is let go.
		if ( _crankVisual is { IsValid: true } && IsHoverEngineRunning && spin < 1f )
		{
			_crankDegrees = ( _crankDegrees + 360f * dt ) % 360f;
			_crankVisual.LocalRotation = Rotation.FromPitch( _crankDegrees );
		}

		// The petals open late in the spin-up and close late in the wind-down.
		var open = Math.Clamp( ( spin - 0.25f ) / 0.6f, 0f, 1f );
		open = open * open * ( 3f - 2f * open );
		for ( var i = 0; i < _petalVisuals.Count; i++ )
		{
			var (petal, rest) = _petalVisuals[i];
			if ( petal.IsValid() )
				petal.LocalRotation = rest * Rotation.FromPitch( -open * HoverPetalOpenDegrees );
		}

		if ( _tillerVisual is { IsValid: true } )
			_tillerVisual.LocalRotation = _tillerRest * Rotation.FromYaw( _visualSteer * HoverTillerSwingDegrees ) * Rotation.FromPitch( _visualThrottle * HoverTillerTiltDegrees );
		if ( _linkageVisual is { IsValid: true } )
			_linkageVisual.LocalRotation = _linkageRest * Rotation.FromYaw( _visualSteer * HoverTillerSwingDegrees * 0.3f );
		if ( _driveAssemblyVisual is { IsValid: true } )
			_driveAssemblyVisual.LocalRotation = _driveAssemblyRest * Rotation.FromRoll( -_visualSteer * HoverDriveLeanDegrees * spin ) * Rotation.FromPitch( _visualThrottle * HoverDriveLeanDegrees * spin );
	}
}
