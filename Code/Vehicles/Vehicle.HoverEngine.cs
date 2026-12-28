using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>A hand-worked part of a vehicle that is held with E (the Skiff's crank and brake lever).</summary>
public enum VehicleHandle
{
	None,
	Crank,
	Brake,
}

/// <summary>
/// The crank-started hover engine: the Skiff's Levite Drive (Mark 2026-12-13, pull start 2026-12-15: "A hand crank
/// accessible from the deck initiates rotation. Once the assembly reaches a critical rotational speed, Levite's inherent
/// energy-producing properties sustain the rotation and generate lift without consuming fuel. The crank then mechanically
/// disengages. A mechanical brake slows the assembly when shutting down, gradually reducing lift and allowing the Skiff to
/// settle onto the ground." / "Should be a real gameplay mechanic, gotta like pull start the lawnmower" / "No fuel for it at
/// all. Once the player provides the Levite then it's good forever.").
///
/// A hover vehicle with <see cref="HoverCrankStart"/> rests on the ground with its engine off and never uses fuel
/// (<see cref="UsesFuel"/>; the levite is paid once in the Drive Module's build cost). Two handles on the deck, both held
/// with E (<see cref="VehicleHandle"/>), are run by the host:
/// <list type="bullet">
/// <item><b>Crank</b> (<see cref="CrankTag"/>): while a pawn on foot holds E on it the rotor speed
/// <see cref="HoverRotorSpin01"/> climbs from 0 to 1 over <see cref="HoverSpinUpSeconds"/>; let go early and it runs back
/// down over <see cref="HoverCrankLetGoSeconds"/>. At 1 (critical speed) the rotor sustains itself:
/// <see cref="HoverEngineOn"/>, the crank disengages and the hull rises to its hover height.</item>
/// <item><b>Brake lever</b> (<see cref="BrakeTag"/>): held for <see cref="HoverBrakeHoldSeconds"/> while the engine runs it
/// pulls the brake (<see cref="HoverBrakeOn"/>): the engine is off and the rotor spins down over
/// <see cref="HoverSpinDownSeconds"/>; the hover height follows the rotor speed down, so lift fades and the hull settles on
/// its ribcage keel. At rest the lever springs back. <see cref="HoverEngineIdleSeconds"/> with nobody at the tiller pulls the same
/// brake.</item>
/// </list>
///
/// Everything the peers need is host-synced (engine, rotor speed, crank turning, brake), so every machine animates the same
/// crank, rotor, brake lever and shoe; the moving parts are prefab children found by name: <c>Rotor</c> spins about its local
/// Z, <c>Crank</c> turns about its local Z while somebody cranks, <c>BrakeLever</c> pitches about its pivot pin while the
/// brake is on, <c>BrakeShoe</c> swings off the drum while it is off, <c>Tiller</c> yaws with the steering and tilts with the
/// throttle, and <c>Wing_L</c> / <c>Wing_R</c> swing about their local Z (the hinge pin, square to the hull's side): folded
/// toward the bow while nobody drives, swept back <see cref="HoverWingDriveDegrees"/> while driving, the wing on the inside of
/// a turn coming forward toward <see cref="HoverWingTurnDegrees"/>. The engine state rides the world save
/// (<see cref="IWorldSaveState"/>): a running Skiff comes back running at its height, a braking one goes on braking.
/// </summary>
public sealed partial class Vehicle : IWorldSaveState
{
	/// <summary>On the crank's handle child (a box collider): E held there turns the crank.</summary>
	public const string CrankTag = "vehiclecrank";

	/// <summary>On the brake lever's handle child (a box collider): E held there pulls the brake.</summary>
	public const string BrakeTag = "vehiclebrake";

	[Property, Group( "Hover Engine" ), Title( "Crank Start" ), Description( "The engine is off until somebody cranks it to speed (hold E on the crank), runs on its own after that with no fuel, and stops through the brake lever (or the idle timer). Off = always running (the hover platform)." )]
	public bool HoverCrankStart { get; set; }

	[Property, Group( "Hover Engine" ), Title( "Idle Seconds" ), Description( "How long the engine keeps running with nobody at the tiller before it pulls its own brake. 0 = never: it hovers where it was left until somebody pulls the brake (the Barge, a home in the air)." )]
	public float HoverEngineIdleSeconds { get; set; } = 60f;

	[Property, Group( "Hover Engine" ), Title( "Cruise Height (m)" ), Description( "0 = the hull flies at Min Height and Space / Ctrl do nothing (the Skiff). Above 0: once the engine catches the hull rises to this height, and the driver holds Space / Ctrl to climb or sink between Min Height and Max Height (the Barge, Mark 2026-12-28: \"allow us to go up/down in our hover altitude by holding space or ctl\")." )]
	public float HoverCrankCruiseHeightMeters { get; set; }

	[Property, Group( "Hover Engine" ), Title( "Crank To Speed (seconds)" ), Description( "Seconds of holding E on the crank that bring the rotor from rest to critical speed; there it sustains itself and the crank disengages." )]
	public float HoverSpinUpSeconds { get; set; } = 3f;

	[Property, Group( "Hover Engine" ), Title( "Crank Let-Go Run Down (seconds)" ), Description( "Let go of the crank before critical speed: the rotor runs back down to rest over this long (from full speed)." )]
	public float HoverCrankLetGoSeconds { get; set; } = 3f;

	[Property, Group( "Hover Engine" ), Title( "Brake Spin Down (seconds)" ), Description( "The brake brings the rotor from full speed to rest over this long; the hover height (lift) follows the rotor speed down to the ground." )]
	public float HoverSpinDownSeconds { get; set; } = 5f;

	[Property, Group( "Hover Engine" ), Title( "Brake Hold (seconds)" ), Description( "How long E is held on the brake lever before the brake goes on." )]
	public float HoverBrakeHoldSeconds { get; set; } = 1f;

	[Property, Group( "Hover Engine" ), Title( "Rise Rate (m/s)" )]
	public float HoverRiseRateMetersPerSecond { get; set; } = 1f;

	[Property, Group( "Hover Engine" ), Title( "Rotor Speed (deg/s)" )]
	public float HoverRotorDegreesPerSecond { get; set; } = 900f;

	[Property, Group( "Hover Engine" ), Title( "Crank Turn Rate (deg/s)" ), Description( "How fast the crank handle turns while somebody holds it." )]
	public float HoverCrankDegreesPerSecond { get; set; } = 540f;

	[Property, Group( "Hover Engine" ), Title( "Brake Lever Pull (deg)" ), Description( "The brake lever's pitch about its pivot pin while the brake is on (+ = its top swings toward the bow, away from the crank)." )]
	public float HoverBrakeLeverPullDegrees { get; set; } = 25f;

	[Property, Group( "Hover Engine" ), Title( "Brake Shoe Release (deg)" ), Description( "How far the shoe arm swings off the drum while the brake is off (the prefab pose is the shoe on the drum)." )]
	public float HoverBrakeShoeReleaseDegrees { get; set; } = 8f;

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

	/// <summary>The rotor is at speed and sustains itself (host decides). Always true on a vehicle without <see cref="HoverCrankStart"/>.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool HoverEngineOn { get; private set; }

	/// <summary>Rotor speed 0..1 (host): climbs while cranked, 1 while the engine runs, falls under the brake or after an early let-go.</summary>
	[Sync( SyncFlags.FromHost )]
	public float HoverRotorSpin01 { get; private set; }

	/// <summary>Somebody is turning the crank right now (host): the crank handle turns on every machine.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool HoverCrankTurning { get; private set; }

	/// <summary>The brake is on (host): lever pulled, shoe on the drum, rotor spinning down. Springs back off at rest.</summary>
	[Sync( SyncFlags.FromHost )]
	public bool HoverBrakeOn { get; private set; }

	/// <summary>The driver's pedals and bar as the simulating machine read them, for the tiller and drive visuals on every machine.</summary>
	[Sync]
	public float DriveInputThrottle { get; private set; }

	[Sync]
	public float DriveInputSteer { get; private set; }

	public bool IsHoverEngineRunning => !HoverCrankStart || HoverEngineOn;

	/// <summary>Not running (on the ground, being cranked or braking): nobody may take the tiller.</summary>
	public bool NeedsCrank => IsHover && HoverCrankStart && !HoverEngineOn;

	/// <summary>Origin above the ground when a hover vehicle is put down: on the ground for a crank-started one, at its minimum hover height otherwise.</summary>
	float HoverRestOriginHeightMeters => HoverCrankStart ? HoverHullBottomMeters : HoverHullBottomMeters + HoverMinHeightMeters;

	// Host
	float _hostEngineIdleSeconds;
	GameObject _hostHandleHolder;
	VehicleHandle _hostHandleKind;
	double _hostHandleStartedAt;
	double _hostNextHolderCheckAt;
	double _hostDevCrankUntil;

	/// <summary>Rotor speed 0..1 for the visuals on this machine (eases toward the synced speed).</summary>
	float _hoverVisualSpin01;
	/// <summary>Brake lever / shoe 0 (off) .. 1 (on) on this machine.</summary>
	float _brakeVisual01;

	GameObject _rotorVisual, _crankVisual, _tillerVisual, _wingLeftVisual, _wingRightVisual, _brakeLeverVisual, _brakeShoeVisual;
	Rotation _tillerRest, _crankRest, _wingLeftRest, _wingRightRest, _brakeLeverRest, _brakeShoeRest;
	float _rotorDegrees, _crankDegrees, _visualSteer, _visualThrottle;
	/// <summary>Current wing sweeps (deg from square, + toward the stern) on this machine; NaN until collected.</summary>
	float _wingLeftSweep = float.NaN, _wingRightSweep = float.NaN;
	bool _hoverVisualsCollected;

	/// <summary>The handle boxes (crank, brake lever), collected once; their colliders never change.</summary>
	(GameObject Object, BoxCollider Box, VehicleHandle Handle)[] _handleBoxes;

	/// <summary>Which handle (if any) a hit on the hull landed on: the crank box first, then the brake lever box.</summary>
	public VehicleHandle HandleAt( Vector3 hitPosition )
	{
		if ( !HoverCrankStart )
			return VehicleHandle.None;

		if ( _handleBoxes is null )
		{
			var found = new System.Collections.Generic.List<(GameObject, BoxCollider, VehicleHandle)>();
			foreach ( var child in GameObject.GetAllObjects( true ) )
			{
				var handle = child.Tags.Has( CrankTag ) ? VehicleHandle.Crank : child.Tags.Has( BrakeTag ) ? VehicleHandle.Brake : VehicleHandle.None;
				if ( handle == VehicleHandle.None )
					continue;
				var box = child.Components.Get<BoxCollider>();
				if ( box is not null && box.IsValid() )
					found.Add( (child, box, handle) );
			}
			found.Sort( ( a, b ) => a.Item3.CompareTo( b.Item3 ) );
			_handleBoxes = found.ToArray();
		}

		foreach ( var (child, box, handle) in _handleBoxes )
		{
			if ( !child.IsValid() || !box.IsValid() )
				continue;

			var local = child.WorldTransform.PointToLocal( hitPosition ) - box.Center;
			var half = box.Scale * 0.5f + 3f;
			if ( MathF.Abs( local.x ) <= half.x && MathF.Abs( local.y ) <= half.y && MathF.Abs( local.z ) <= half.z )
				return handle;
		}

		return VehicleHandle.None;
	}

	static bool IsOnFoot( GameObject viewer )
		=> viewer is { IsValid: true } && viewer.Components.Get<PlayerMovement>() is { IsSeated: false };

	/// <summary>Can this viewer turn the crank right now? (On the ground or still running down, not braking.)</summary>
	public bool CanCrank( GameObject viewer )
		=> NeedsCrank && !HoverBrakeOn && !IsBroken && !IsUnderConstruction && IsOnFoot( viewer );

	/// <summary>Can this viewer pull the brake right now? (The engine runs.)</summary>
	public bool CanBrake( GameObject viewer )
		=> IsHover && HoverCrankStart && HoverEngineOn && !HoverBrakeOn && !IsBroken && !IsUnderConstruction && IsOnFoot( viewer );

	public bool CanHold( GameObject viewer, VehicleHandle handle )
		=> handle switch
		{
			VehicleHandle.Crank => CanCrank( viewer ),
			VehicleHandle.Brake => CanBrake( viewer ),
			_ => false,
		};

	/// <summary>
	/// Host: a pawn starts (<paramref name="holding"/>) or stops holding E on a handle. One pawn at a time; a release from
	/// anyone else is ignored. The hold itself is run by <see cref="HostTickHoverEngine"/>.
	/// </summary>
	public bool HostSetHandleHold( GameObject pawn, VehicleHandle handle, bool holding )
	{
		if ( !HasHostAuthority || IsPreviewGhost || pawn is null )
			return false;

		if ( !holding )
		{
			if ( ReferenceEquals( _hostHandleHolder, pawn ) )
				HostClearHandleHolder();
			return true;
		}

		if ( !CanHold( pawn, handle ) )
			return false;
		if ( _hostHandleHolder is { IsValid: true } other && !ReferenceEquals( other, pawn ) )
			return false;

		_hostHandleHolder = pawn;
		_hostHandleKind = handle;
		_hostHandleStartedAt = Time.NowDouble;
		_hostNextHolderCheckAt = Time.NowDouble + 0.25;
		return true;
	}

	void HostClearHandleHolder()
	{
		_hostHandleHolder = null;
		_hostHandleKind = VehicleHandle.None;
	}

	/// <summary>Host, a few times a second while somebody holds a handle: still on foot, in reach and allowed (no per-step reach checks).</summary>
	void HostValidateHandleHolder()
	{
		if ( _hostHandleHolder is null )
			return;
		if ( !_hostHandleHolder.IsValid() )
		{
			HostClearHandleHolder();
			return;
		}
		if ( Time.NowDouble < _hostNextHolderCheckAt )
			return;

		_hostNextHolderCheckAt = Time.NowDouble + 0.25;
		if ( !CanHold( _hostHandleHolder, _hostHandleKind ) || !IsWithinUseReach( _hostHandleHolder ) )
			HostClearHandleHolder();
	}

	/// <summary>Host: the brake goes on (lever pull, idle timer, <c>vehicle_crank off</c>). The engine stops; the rotor spins down from where it is.</summary>
	void HostEngageBrake()
	{
		if ( !HasHostAuthority || !HoverCrankStart || HoverBrakeOn )
			return;

		HoverEngineOn = false;
		HoverBrakeOn = true;
		HoverCrankTurning = false;
		_hostEngineIdleSeconds = 0f;
		_hostDevCrankUntil = 0d;
		HostClearHandleHolder();
	}

	/// <summary>Dev (<c>vehicle_crank on|off</c>): on = at speed at once (no crank); off = pull the brake.</summary>
	public void HostSetHoverEngine( bool on )
	{
		if ( !HasHostAuthority || !HoverCrankStart )
			return;

		if ( !on )
		{
			if ( HoverEngineOn )
				HostEngageBrake();
			return;
		}

		HoverBrakeOn = false;
		HoverEngineOn = true;
		HoverRotorSpin01 = 1f;
		HoverCrankTurning = false;
		_hostEngineIdleSeconds = 0f;
		_hostDevCrankUntil = 0d;
		HostClearHandleHolder();
	}

	/// <summary>Dev (<c>vehicle_crank hold [s]</c>): turn the crank as if E were held for this long, without a pawn.</summary>
	public bool HostDevCrank( float seconds )
	{
		if ( !HasHostAuthority || !CanCrankNow )
			return false;

		_hostDevCrankUntil = Time.NowDouble + Math.Max( 0f, seconds );
		return true;
	}

	bool CanCrankNow => NeedsCrank && !HoverBrakeOn && !IsBroken && !IsUnderConstruction;

	/// <summary>
	/// Host, every physics step (not while a blueprint): the crank, the self-sustaining rotor, the brake and the idle timer.
	/// Writes the synced rotor speed / crank / brake that every machine animates and the simulating machine lifts by.
	/// </summary>
	double _nextEngineNoiseAt;

	/// <summary>
	/// Host: a running crank-start hover engine (the skiff's) is a VehicleEngine noise every half second - animals hear it out to
	/// 30 m (birds) and less for the rest (data/action_noise.json, Mark 2026-12-15: "skiff engine is heard from 100 feet away so
	/// 30m they scatter"). No source object: the animals run from the spot.
	/// </summary>
	void HostTickEngineNoise()
	{
		if ( !IsHover || !HoverCrankStart || !HoverEngineOn || IsBroken || IsUnderConstruction )
			return;
		if ( Time.NowDouble < _nextEngineNoiseAt )
			return;
		_nextEngineNoiseAt = Time.NowDouble + 0.5;
		EntityNoiseBus.Emit( Scene, WorldPosition, EntityNoiseKind.VehicleEngine, null );
	}

	void HostTickHoverEngine()
	{
		if ( !IsHover || !HoverCrankStart )
			return;

		var dt = Scene.FixedDelta;
		if ( dt <= 0f )
			return;

		HostValidateHandleHolder();
		var holder = _hostHandleHolder is { IsValid: true } ? _hostHandleKind : VehicleHandle.None;
		var cranking = CanCrankNow && ( holder == VehicleHandle.Crank || Time.NowDouble < _hostDevCrankUntil );
		var spin = HoverRotorSpin01;

		if ( HoverBrakeOn )
		{
			spin = Math.Max( 0f, spin - dt / Math.Max( 0.1f, HoverSpinDownSeconds ) );
			if ( spin <= 0f )
				HoverBrakeOn = false;   // at rest: the lever springs back
		}
		else if ( HoverEngineOn )
		{
			spin = 1f;
			if ( holder == VehicleHandle.Brake && Time.NowDouble - _hostHandleStartedAt >= Math.Max( 0.05f, HoverBrakeHoldSeconds ) )
			{
				HostEngageBrake();
			}
			else if ( HasDriver || VehicleDevCommands.TryGetSimulatedInput( this, out _, out _ ) )
			{
				_hostEngineIdleSeconds = 0f;
			}
			else if ( HoverEngineIdleSeconds > 0f )
			{
				_hostEngineIdleSeconds += dt;
				if ( _hostEngineIdleSeconds >= HoverEngineIdleSeconds )
					HostEngageBrake();
			}
		}
		else if ( cranking )
		{
			spin = Math.Min( 1f, spin + dt / Math.Max( 0.1f, HoverSpinUpSeconds ) );
			if ( spin >= 1f )
			{
				// Critical speed: the levite carries the rotor from here and the crank disengages.
				HoverEngineOn = true;
				_hostEngineIdleSeconds = 0f;
				_hostDevCrankUntil = 0d;
				HostClearHandleHolder();
				cranking = false;
			}
		}
		else if ( spin > 0f )
		{
			spin = Math.Max( 0f, spin - dt / Math.Max( 0.1f, HoverCrankLetGoSeconds ) );
		}

		if ( spin != HoverRotorSpin01 )
			HoverRotorSpin01 = spin;
		if ( HoverCrankTurning != cranking )
			HoverCrankTurning = cranking;
	}

	public float HoverEngineIdleSecondsLeft => HoverEngineOn ? Math.Max( 0f, HoverEngineIdleSeconds - _hostEngineIdleSeconds ) : 0f;

	/// <summary>Host / debug: who holds which handle, "" when nobody.</summary>
	string DebugHandleHolder => _hostHandleHolder is { IsValid: true } holder ? $" {_hostHandleKind.ToString().ToLowerInvariant()}={holder.Name}" : string.Empty;

	/// <summary>Simulating machine: the height a crank hull with a cruise height aims for while it runs (Space / Ctrl move it); NaN until the engine catches.</summary>
	float _crankClimbTargetMeters = float.NaN;

	/// <summary>Simulating machine: the height the hull was at when the brake went on; the lift fades from there with the rotor speed.</summary>
	float _crankBrakeFromMeters = float.NaN;

	/// <summary>When this machine last ran <see cref="TickCrankHoverTarget"/>: after a gap another machine simulated (a driver came and
	/// went), so the heights above are stale and are taken again from the synced target.</summary>
	double _crankLastTickAt;

	/// <summary>
	/// Simulating machine: where a crank-started hull aims. Engine on = up to the hover height (the cruise height, where the
	/// driver's Space / Ctrl then move it, on a hull with <see cref="HoverCrankCruiseHeightMeters"/>); otherwise the height
	/// follows the rotor speed down from where the brake caught it (the brake fades the lift), and a hull on the ground stays
	/// there while it is cranked. Returns false when it sits on the ground and nothing should push it.
	/// </summary>
	bool TickCrankHoverTarget( float vertical, float dt )
	{
		var min = Math.Max( 0.1f, HoverMinHeightMeters );
		var max = Math.Max( min, HoverMaxHeightMeters );
		var climbs = HoverCrankCruiseHeightMeters > 0f && max > min;
		var rise = Math.Max( 0f, HoverRiseRateMetersPerSecond ) * dt;
		if ( Time.NowDouble - _crankLastTickAt > 0.5 )
		{
			_crankClimbTargetMeters = float.NaN;
			_crankBrakeFromMeters = float.NaN;
		}
		_crankLastTickAt = Time.NowDouble;
		if ( HoverEngineOn )
		{
			_crankBrakeFromMeters = float.NaN;
			if ( !climbs )
			{
				HoverTargetHeightMeters = Math.Min( min, HoverTargetHeightMeters + rise );
				return HoverTargetHeightMeters > 0.02f;
			}

			// First step after the engine caught: aim for the cruise height, or keep the height a running hull was saved at.
			if ( float.IsNaN( _crankClimbTargetMeters ) )
				_crankClimbTargetMeters = HoverTargetHeightMeters >= min ? HoverTargetHeightMeters : Math.Clamp( HoverCrankCruiseHeightMeters, min, max );

			if ( MathF.Abs( vertical ) > 0.01f )
			{
				// Holding Space / Ctrl: the target moves at the climb rate (from where the hull is aiming now, so a press during
				// the first rise takes over at once) and stays where it is let go.
				var from = Math.Max( HoverTargetHeightMeters, Math.Min( _crankClimbTargetMeters, min ) );
				_crankClimbTargetMeters = Math.Clamp( from + vertical * Math.Max( 0f, HoverClimbRateMetersPerSecond ) * dt, min, max );
				HoverTargetHeightMeters = _crankClimbTargetMeters;
			}
			else if ( HoverTargetHeightMeters < _crankClimbTargetMeters )
				HoverTargetHeightMeters = Math.Min( _crankClimbTargetMeters, HoverTargetHeightMeters + rise );
			else if ( HoverTargetHeightMeters > _crankClimbTargetMeters )
				HoverTargetHeightMeters = Math.Max( _crankClimbTargetMeters, HoverTargetHeightMeters - rise );

			return HoverTargetHeightMeters > 0.02f;
		}

		_crankClimbTargetMeters = float.NaN;
		if ( HoverTargetHeightMeters > 0f )
		{
			// The lift fades with the rotor: from the height the hull had when the brake went on (a Barge at 40 m comes down
			// over the whole spin-down, not in one drop to the Skiff's 3 m).
			// (Seeded so that x the rotor speed it is the height now, also when this machine takes over halfway down.)
			if ( float.IsNaN( _crankBrakeFromMeters ) )
				_crankBrakeFromMeters = HoverTargetHeightMeters / Math.Max( 0.05f, Math.Clamp( HoverRotorSpin01, 0f, 1f ) );
			var fromHeight = climbs ? _crankBrakeFromMeters : min;
			HoverTargetHeightMeters = Math.Max( 0f, Math.Min( HoverTargetHeightMeters, fromHeight * Math.Clamp( HoverRotorSpin01, 0f, 1f ) ) );
		}
		else
			_crankBrakeFromMeters = float.NaN;

		return HoverTargetHeightMeters > 0.02f;
	}

	/// <summary>May the driver's pedals move a crank-started hull? Only once it has left the ground and while the engine runs.</summary>
	bool HoverDriveReady => !HoverCrankStart || ( HoverEngineOn && HoverTargetHeightMeters >= HoverMinHeightMeters * 0.5f );

	/// <summary>Rotor speed the visuals aim for: the synced speed on a crank-started engine, full on an always-on one.</summary>
	float HoverRotorVisualTarget => IsUnderConstruction ? 0f : HoverCrankStart ? Math.Clamp( HoverRotorSpin01, 0f, 1f ) : 1f;

	public void HostWriteSave( Dictionary<string, string> state )
	{
		if ( !IsHover || !HoverCrankStart )
			return;

		state["hoverEngine.on"] = SaveState.Of( HoverEngineOn );
		state["hoverEngine.spin"] = SaveState.Of( HoverRotorSpin01 );
		state["hoverEngine.brake"] = SaveState.Of( HoverBrakeOn );
	}

	/// <summary>World load: running stays running (at the saved hover height, <see cref="HostApplySaved"/>), braking goes on braking from the saved rotor speed, a part-cranked rotor runs down.</summary>
	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( !HasHostAuthority || !IsHover || !HoverCrankStart )
			return;

		HoverEngineOn = SaveState.GetBool( state, "hoverEngine.on", false );
		HoverBrakeOn = !HoverEngineOn && SaveState.GetBool( state, "hoverEngine.brake", false );
		HoverRotorSpin01 = HoverEngineOn ? 1f : Math.Clamp( SaveState.GetFloat( state, "hoverEngine.spin", 0f ), 0f, 1f );
		HoverCrankTurning = false;
		_hostEngineIdleSeconds = 0f;
		_hoverVisualSpin01 = HoverRotorSpin01;
		_brakeVisual01 = HoverBrakeOn ? 1f : 0f;
	}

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
			else if ( name.Equals( "BrakeLever", StringComparison.OrdinalIgnoreCase ) )
			{
				_brakeLeverVisual = child;
				_brakeLeverRest = child.LocalRotation;
			}
			else if ( name.Equals( "BrakeShoe", StringComparison.OrdinalIgnoreCase ) )
			{
				_brakeShoeVisual = child;
				_brakeShoeRest = child.LocalRotation;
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

		// Start where the synced state already is (a joiner, a restored save): no spin-up or lever swing on arrival.
		_hoverVisualSpin01 = HoverRotorVisualTarget;
		_brakeVisual01 = HoverBrakeOn ? 1f : 0f;
		ApplyBrakeVisuals();
	}

	/// <summary>Brake lever pitched about its pin by the pull, shoe on the drum when on and swung off it when off.</summary>
	void ApplyBrakeVisuals()
	{
		if ( _brakeLeverVisual is { IsValid: true } )
			_brakeLeverVisual.LocalRotation = _brakeLeverRest * Rotation.FromPitch( _brakeVisual01 * HoverBrakeLeverPullDegrees );
		if ( _brakeShoeVisual is { IsValid: true } )
			_brakeShoeVisual.LocalRotation = _brakeShoeRest * Rotation.FromPitch( -( 1f - _brakeVisual01 ) * HoverBrakeShoeReleaseDegrees );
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

	/// <summary>Every machine, every frame: rotor, crank, brake, tiller, wings.</summary>
	void UpdateHoverVisuals( float dt )
	{
		if ( !IsHover )
			return;
		if ( !_hoverVisualsCollected )
			CollectHoverVisuals();
		if ( _rotorVisual is null && _tillerVisual is null && _wingLeftVisual is null && _wingRightVisual is null )
			return;

		var spinTarget = HoverRotorVisualTarget;
		var brakeTarget = HoverBrakeOn ? 1f : 0f;
		var cranking = HoverCrankTurning && !IsUnderConstruction;

		// Steer +1 = left: turning left brings the left wing forward, turning right the right one.
		var steerTarget = IsUnderConstruction ? 0f : DriveInputSteer;
		var throttleTarget = IsUnderConstruction ? 0f : DriveInputThrottle;
		var leftTarget = WingSweepTarget( _visualSteer );
		var rightTarget = WingSweepTarget( -_visualSteer );

		// Parked, wings folded, brake off and nobody steering or cranking: nothing moves, nothing to write.
		if ( spinTarget <= 0f && _hoverVisualSpin01 <= 0f && !cranking && _brakeVisual01 == brakeTarget
			 && MathF.Abs( steerTarget - _visualSteer ) < 0.001f && MathF.Abs( throttleTarget - _visualThrottle ) < 0.001f
			 && leftTarget == _wingLeftSweep && rightTarget == _wingRightSweep )
			return;

		// The synced speed arrives at the network rate: ease toward it so the rotor never steps.
		var spinFollow = Math.Min( 1f, dt * 6f );
		_hoverVisualSpin01 += ( spinTarget - _hoverVisualSpin01 ) * spinFollow;
		if ( MathF.Abs( spinTarget - _hoverVisualSpin01 ) < 0.002f )
			_hoverVisualSpin01 = spinTarget;
		var spin = _hoverVisualSpin01;

		var follow = Math.Min( 1f, dt * 8f );
		_visualSteer += ( steerTarget - _visualSteer ) * follow;
		_visualThrottle += ( throttleTarget - _visualThrottle ) * follow;

		_rotorDegrees = ( _rotorDegrees + spin * HoverRotorDegreesPerSecond * dt ) % 360f;
		if ( _rotorVisual is { IsValid: true } )
			_rotorVisual.LocalRotation = Rotation.FromYaw( _rotorDegrees );

		// The crank turns only while somebody holds it; at critical speed it disengages and stays where it stopped.
		if ( _crankVisual is { IsValid: true } && cranking )
		{
			_crankDegrees = ( _crankDegrees + Math.Max( 0f, HoverCrankDegreesPerSecond ) * dt ) % 360f;
			_crankVisual.LocalRotation = _crankRest * Rotation.FromYaw( _crankDegrees );
		}

		// Brake lever and shoe: a quarter second to throw either way.
		if ( _brakeVisual01 != brakeTarget )
		{
			var brakeStep = dt / 0.25f;
			_brakeVisual01 = MathF.Abs( brakeTarget - _brakeVisual01 ) <= brakeStep ? brakeTarget : _brakeVisual01 + MathF.Sign( brakeTarget - _brakeVisual01 ) * brakeStep;
			ApplyBrakeVisuals();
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
