using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Look at a <see cref="Vehicle"/>: the prompt says "Drive Dune Buggy" / "Ride in Dune Buggy" / "… is
/// full"; E gets in (first in drives). A rolled vehicle reads "Flip Dune Buggy" and E pushes it toward
/// upright (<see cref="Vehicle.HostTryFlip"/>). While seated, E gets out. Looking at the vehicle's storage box
/// is the chest, not the vehicle (see <see cref="Vehicle.StorageTag"/>). Owner traces and sends intent;
/// the host re-checks reach once and commits through <see cref="Vehicle.HostTryEnter"/> /
/// <see cref="Vehicle.HostExit"/>.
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

	/// <summary>The crosshair rests on the focused vehicle's crank.</summary>
	public bool FocusedVehicleCrank { get; private set; }

	public event Action FocusedVehicleChanged;

	double _nextVehicleFocusScanAt;
	PlayerMovement _vehicleMovement;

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

		if ( IsSeatedInVehicle )
		{
			SetFocusedVehicle( null );
			SetFocusedPodScooter( null );
			if ( pressed )
				OwnerExitVehicle();
			return;
		}

		TickVehicleFocusPrompt( menuOpen, force: pressed );
		TickVehicleStowAndDeploy( menuOpen );

		if ( !pressed )
			return;

		if ( IsBuildHammerPreviewing() || IsGrappleRetractActive() )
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

		if ( FocusedVehicleCrank && FocusedVehicle.CanCrank( GameObject ) )
		{
			OwnerCrankVehicle( FocusedVehicle );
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
			var crank = !vehicle.IsUnderConstruction && vehicle.IsCrankHit( hitPosition );
			SetFocusedVehicle( vehicle, part, crank );
		}
		else
		{
			SetFocusedVehicle( null );
		}

		// The folded scooter docked in a stasis pod (only looked for while a pod stands in the scene).
		SetFocusedPodScooter( FocusedVehicle is null && StasisPod.TryFindFocusedScooter( GameObject, 3f, out var scooterPod ) ? scooterPod : null );
	}

	void SetFocusedVehicle( Vehicle vehicle, int partIndex = -1, bool crank = false )
	{
		if ( ReferenceEquals( FocusedVehicle, vehicle ) && FocusedVehiclePartIndex == partIndex && FocusedVehicleCrank == crank )
			return;

		FocusedVehicle = vehicle;
		FocusedVehiclePartIndex = partIndex;
		FocusedVehicleCrank = crank;
		FocusedVehicleChanged?.Invoke();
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

	void OwnerCrankVehicle( Vehicle vehicle )
	{
		if ( vehicle is null || !vehicle.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			vehicle.HostTryCrank( GameObject );
		else
			RpcHostCrankVehicle( vehicle.GameObject.Id );

		_nextVehicleFocusScanAt = 0d;
	}

	/// <summary>Host side of both intents: the caller owns this pawn, the vehicle exists and is within reach.</summary>
	bool HostResolveVehicleIntent( Guid vehicleRootId, out Vehicle vehicle )
	{
		vehicle = null;
		if ( !Networking.IsHost )
			return false;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return false;

		vehicle = Scene.Directory.FindByGuid( vehicleRootId )?.Components.Get<Vehicle>();
		return vehicle is not null && vehicle.IsValid() && vehicle.IsWithinUseReach( GameObject );
	}

	[Rpc.Host]
	void RpcHostBuildVehiclePart( Guid vehicleRootId, int partIndex )
	{
		if ( HostResolveVehicleIntent( vehicleRootId, out var vehicle ) )
			vehicle.HostTryBuildPart( GameObject, partIndex );
	}

	[Rpc.Host]
	void RpcHostCrankVehicle( Guid vehicleRootId )
	{
		if ( HostResolveVehicleIntent( vehicleRootId, out var vehicle ) )
			vehicle.HostTryCrank( GameObject );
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
