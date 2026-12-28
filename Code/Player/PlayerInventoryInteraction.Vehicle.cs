using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Look at a <see cref="Vehicle"/>: the prompt says "Drive Dune Buggy" / "Ride in Dune Buggy" / "… is
/// full"; E gets in (first in drives). A rolled vehicle reads "Flip Dune Buggy" and E pushes it toward
/// upright (<see cref="Vehicle.HostTryFlip"/>). While seated, E gets out. Looking at the vehicle's storage box
/// is the chest, not the vehicle (see <see cref="Vehicle.StorageTag"/>). Owner traces and sends intent;
/// the host re-checks reach once and commits through <see cref="Vehicle.HostTryEnter"/> /
/// <see cref="Vehicle.HostExit"/>. The Skiff's crank and brake lever (<see cref="VehicleHandle"/>) are held, not pressed:
/// the owner sends one begin and one end, the host runs the hold (<see cref="Vehicle.HostSetHandleHold"/>).
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	[Property, Group( "Vehicle" ), Title( "Use Action" )]
	public string VehicleUseAction { get; set; } = "Use";

	[Property, Group( "Vehicle" ), Title( "Focus Scan Interval (seconds)" )]
	public float VehicleFocusScanIntervalSeconds { get; set; } = 0.15f;

	/// <summary>Vehicle under the crosshair (drives the enter prompt). Null while seated.</summary>
	public Vehicle FocusedVehicle { get; private set; }

	/// <summary>Part of the focused vehicle blueprint the crosshair would build (index into <see cref="Vehicle.ConstructionParts"/>), or -1.</summary>
	public int FocusedVehiclePartIndex { get; private set; } = -1;

	/// <summary>The handle of the focused vehicle the crosshair rests on (crank, brake lever), or the one E is held on.</summary>
	public VehicleHandle FocusedVehicleHandle { get; private set; }

	/// <summary>
	/// Owner: how full the prompt's hold bar is for the focused vehicle (0 = no bar). Crank: the rotor's synced speed (so a
	/// let-go shows it running back down). Brake: how long E has been held against the lever's hold.
	/// </summary>
	public float VehicleHoldProgress01
	{
		get
		{
			var vehicle = FocusedVehicle;
			if ( vehicle is null || !vehicle.IsValid() )
				return 0f;
			if ( FocusedVehicleHandle == VehicleHandle.Crank && vehicle.NeedsCrank && !vehicle.HoverBrakeOn )
				return vehicle.HoverRotorSpin01;
			if ( FocusedVehicleHandle == VehicleHandle.Brake && ReferenceEquals( _vehicleHoldTarget, vehicle ) && _vehicleHoldHandle == VehicleHandle.Brake )
				return (float)Math.Clamp( (Time.NowDouble - _vehicleHoldStartedAt) / Math.Max( 0.05, vehicle.HoverBrakeHoldSeconds ), 0.0, 1.0 );
			return 0f;
		}
	}

	public event Action FocusedVehicleChanged;

	double _nextVehicleFocusScanAt;
	PlayerMovement _vehicleMovement;

	// Owner: E held on a vehicle handle.
	Vehicle _vehicleHoldTarget;
	VehicleHandle _vehicleHoldHandle;
	double _vehicleHoldStartedAt;

	/// <summary>The local pawn sits in a vehicle (E exits; chests, beds, doors are not reachable from a seat).</summary>
	public bool IsSeatedInVehicle
	{
		get
		{
			_vehicleMovement ??= Components.Get<PlayerMovement>();
			return _vehicleMovement is { IsSeated: true };
		}
	}

	void TickVehicleAccess()
	{
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		var pressed = !menuOpen && GameInput.Pressed( VehicleUseAction );
		var down = !menuOpen && GameInput.Down( VehicleUseAction );

		if ( IsSeatedInVehicle )
		{
			EndVehicleHandleHold();
			SetFocusedVehicle( null );
			SetFocusedPodScooter( null );
			if ( pressed )
				OwnerExitVehicle();
			return;
		}

		TickVehicleFocusPrompt( menuOpen, force: pressed );
		TickVehicleStowAndDeploy( menuOpen );

		var blocked = IsBuildHammerPreviewing() || IsGrappleRetractActive();
		if ( TickVehicleHandleHold( pressed, down && !blocked ) )
			return;

		if ( !pressed || blocked )
			return;

		if ( FocusedPodScooter is { IsValid: true } pod )
		{
			OwnerTakePodScooter( pod );
			return;
		}

		if ( FocusedVehicle is null || !FocusedVehicle.IsValid() )
			return;

		if ( FocusedVehicle.IsUnderConstruction )
		{
			if ( FocusedVehiclePartIndex >= 0 )
				OwnerBuildVehiclePart( FocusedVehicle, FocusedVehiclePartIndex );
			return;
		}

		if ( FocusedVehicle.CanFlip( GameObject ) )
		{
			OwnerFlipVehicle( FocusedVehicle );
			return;
		}

		if ( FocusedVehicle.CanEnter( GameObject ) )
			OwnerEnterVehicle( FocusedVehicle );
	}

	void TickVehicleFocusPrompt( bool menuOpen, bool force = false )
	{
		if ( FocusedVehicle is not null && !FocusedVehicle.IsValid() )
			SetFocusedVehicle( null );

		if ( menuOpen || IsBuildHammerPreviewing() )
		{
			SetFocusedVehicle( null );
			SetFocusedPodScooter( null );
			return;
		}

		if ( !force && Time.NowDouble < _nextVehicleFocusScanAt )
			return;

		_nextVehicleFocusScanAt = Time.NowDouble + Math.Max( 0.05, VehicleFocusScanIntervalSeconds );

		// The storage box on the back is a chest: that prompt wins, as do the other focused things.
		if ( FocusedContainer is not null || FocusedAugmentStation is not null || FocusedWorkbench is not null
		     || FocusedCampfire is not null || FocusedDoor is not null || FocusedTrap is not null )
		{
			SetFocusedVehicle( null );
			SetFocusedPodScooter( null );
			return;
		}

		// A vehicle blueprint is pointed at from as far as any other blueprint (Blueprint Build Reach, 6 m: the ray starts at
		// the camera behind the pawn and a hull can be 8 m long); a finished vehicle only from its own Use Reach.
		var reach = FocusedVehicle is { IsValid: true } ? FocusedVehicle.UseReachMeters : 3f;
		var found = Vehicle.TryFindFocusedVehicle( GameObject, Math.Max( reach, BlueprintBuildReachMeters ), out var vehicle, out var hitObject, out var hitPosition );
		if ( found && !vehicle.IsUnderConstruction )
			found = Vehicle.TryFindFocusedVehicle( GameObject, vehicle.UseReachMeters, out vehicle, out hitObject, out hitPosition );
		if ( found )
		{
			var part = vehicle.IsUnderConstruction ? vehicle.FindBuildablePartAt( hitObject, hitPosition ) : -1;
			// While E is held on a handle the crosshair may wander over the hull: the hold keeps its handle.
			var handle = vehicle.IsUnderConstruction ? VehicleHandle.None
				: ReferenceEquals( _vehicleHoldTarget, vehicle ) ? _vehicleHoldHandle
				: vehicle.HandleAt( hitPosition );
			// A big deck (the Barge) is boarded at the helm only: a look at its deck, walls or stairs is no vehicle focus.
			if ( !vehicle.IsUnderConstruction && handle == VehicleHandle.None && !vehicle.IsBoardingSpot( hitPosition ) )
				SetFocusedVehicle( null );
			else
				SetFocusedVehicle( vehicle, part, handle );
		}
		else
		{
			SetFocusedVehicle( null );
		}

		// The folded scooter docked in a stasis pod (only looked for while a pod stands in the scene).
		SetFocusedPodScooter( FocusedVehicle is null && StasisPod.TryFindFocusedScooter( GameObject, 3f, out var scooterPod ) ? scooterPod : null );
	}

	void SetFocusedVehicle( Vehicle vehicle, int partIndex = -1, VehicleHandle handle = VehicleHandle.None )
	{
		if ( ReferenceEquals( FocusedVehicle, vehicle ) && FocusedVehiclePartIndex == partIndex && FocusedVehicleHandle == handle )
			return;

		FocusedVehicle = vehicle;
		FocusedVehiclePartIndex = partIndex;
		FocusedVehicleHandle = handle;
		FocusedVehicleChanged?.Invoke();
	}

	/// <summary>
	/// E held on the focused vehicle's crank or brake lever. A fresh press on a handle the pawn may work begins the hold
	/// (one RPC); letting go, looking off the vehicle, the hold no longer allowed (engine caught, brake on) or the vehicle
	/// gone ends it (one RPC). True while a hold runs or was just begun, so the press does nothing else (no boarding).
	/// </summary>
	bool TickVehicleHandleHold( bool pressed, bool down )
	{
		var vehicle = FocusedVehicle is { IsValid: true } focused ? focused : null;

		if ( _vehicleHoldTarget is not null )
		{
			var keep = down && _vehicleHoldTarget.IsValid() && ReferenceEquals( vehicle, _vehicleHoldTarget )
			           && _vehicleHoldTarget.CanHold( GameObject, _vehicleHoldHandle );
			if ( keep )
				return true;

			EndVehicleHandleHold();
			return pressed;
		}

		if ( !pressed || vehicle is null || vehicle.IsUnderConstruction )
			return false;

		var handle = FocusedVehicleHandle;
		if ( handle == VehicleHandle.None || !vehicle.CanHold( GameObject, handle ) )
			return false;

		_vehicleHoldTarget = vehicle;
		_vehicleHoldHandle = handle;
		_vehicleHoldStartedAt = Time.NowDouble;
		SendVehicleHandleHold( vehicle, handle, true );
		return true;
	}

	void EndVehicleHandleHold()
	{
		if ( _vehicleHoldTarget is null )
			return;

		var vehicle = _vehicleHoldTarget;
		_vehicleHoldTarget = null;
		_vehicleHoldHandle = VehicleHandle.None;
		if ( vehicle.IsValid() )
			SendVehicleHandleHold( vehicle, VehicleHandle.None, false );
		_nextVehicleFocusScanAt = 0d;
	}

	void SendVehicleHandleHold( Vehicle vehicle, VehicleHandle handle, bool holding )
	{
		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			vehicle.HostSetHandleHold( GameObject, handle, holding );
		else
			RpcHostVehicleHandleHold( vehicle.GameObject.Id, (int)handle, holding );
	}

	void OwnerBuildVehiclePart( Vehicle vehicle, int partIndex )
	{
		if ( vehicle is null || !vehicle.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			vehicle.HostTryBuildPart( GameObject, partIndex );
		else
			RpcHostBuildVehiclePart( vehicle.GameObject.Id, partIndex );

		// Host: the part is already built — move the popup on this frame instead of a scan later.
		_nextVehicleFocusScanAt = 0d;
	}

	/// <summary>Host side of both intents: the caller owns this pawn, the vehicle exists and (unless <paramref name="needsReach"/> is false) is within reach.</summary>
	bool HostResolveVehicleIntent( Guid vehicleRootId, out Vehicle vehicle, bool needsReach = true )
	{
		vehicle = null;
		if ( !Networking.IsHost )
			return false;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return false;

		vehicle = Scene.Directory.FindByGuid( vehicleRootId )?.Components.Get<Vehicle>();
		return vehicle is not null && vehicle.IsValid() && ( !needsReach || vehicle.IsWithinUseReach( GameObject ) );
	}

	[Rpc.Host]
	void RpcHostBuildVehiclePart( Guid vehicleRootId, int partIndex )
	{
		if ( HostResolveVehicleIntent( vehicleRootId, out var vehicle ) )
			vehicle.HostTryBuildPart( GameObject, partIndex );
	}

	/// <summary>Begin (in reach, checked once here) or end (always) a hold on a vehicle handle; the host runs the hold from there.</summary>
	[Rpc.Host( NetFlags.Reliable )]
	void RpcHostVehicleHandleHold( Guid vehicleRootId, int handle, bool holding )
	{
		if ( handle < (int)VehicleHandle.None || handle > (int)VehicleHandle.Brake )
			return;
		if ( HostResolveVehicleIntent( vehicleRootId, out var vehicle, needsReach: holding ) )
			vehicle.HostSetHandleHold( GameObject, (VehicleHandle)handle, holding );
	}

	void OwnerEnterVehicle( Vehicle vehicle )
	{
		if ( vehicle is null || !vehicle.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			vehicle.HostTryEnter( GameObject );
			return;
		}

		RpcHostEnterVehicle( vehicle.GameObject.Id );
	}

	void OwnerFlipVehicle( Vehicle vehicle )
	{
		if ( vehicle is null || !vehicle.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			vehicle.HostTryFlip( GameObject );
			return;
		}

		RpcHostFlipVehicle( vehicle.GameObject.Id );
	}

	void OwnerExitVehicle()
	{
		_vehicleMovement ??= Components.Get<PlayerMovement>();
		if ( _vehicleMovement is null || !_vehicleMovement.IsSeated )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			Vehicle.HostEjectIfSeated( GameObject );
			return;
		}

		RpcHostExitVehicle();
	}

	[Rpc.Host]
	void RpcHostEnterVehicle( Guid vehicleRootId )
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		var vehicle = Scene.Directory.FindByGuid( vehicleRootId )?.Components.Get<Vehicle>();
		if ( vehicle is null || !vehicle.IsValid() )
			return;

		// Client sent intent; the host validates reach once — no boarding from across the map.
		if ( !vehicle.IsWithinUseReach( GameObject ) )
			return;

		vehicle.HostTryEnter( GameObject );
	}

	[Rpc.Host]
	void RpcHostFlipVehicle( Guid vehicleRootId )
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		var vehicle = Scene.Directory.FindByGuid( vehicleRootId )?.Components.Get<Vehicle>();
		if ( vehicle is null || !vehicle.IsValid() || !vehicle.IsWithinUseReach( GameObject ) )
			return;

		vehicle.HostTryFlip( GameObject );
	}

	[Rpc.Host]
	void RpcHostExitVehicle()
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		Vehicle.HostEjectIfSeated( GameObject );
	}
}
