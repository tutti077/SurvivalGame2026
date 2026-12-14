using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Look at a placed <see cref="BearTrap"/> + E. Setting a shut trap and opening one on someone else are holds: E is
/// held while the prompt's bar fills (<see cref="TrapHoldProgress01"/>, <see cref="BearTrap.SetHoldSeconds"/>);
/// disarming a set trap is a tap. Owner traces, fills the bar and sends intent; the host re-checks reach and, for a
/// hold, that E really was held that long (one begin RPC, one commit RPC), then commits through <see cref="BearTrap.HostUse"/>.
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	/// <summary>A held commit may arrive this much earlier than the trap's hold on the host clock (RPC jitter between begin and commit).</summary>
	const double TrapHoldSlackSeconds = 0.3;

	[Property, Group( "Trap" ), Title( "Use Action" )]
	public string TrapUseAction { get; set; } = "Use";

	[Property, Group( "Trap" ), Title( "Focus Scan Interval (seconds)" )]
	public float TrapFocusScanIntervalSeconds { get; set; } = 0.15f;

	/// <summary>Trap under the crosshair (drives the "E — Set Trap / Disarm Trap / Open Trap" HUD prompt).</summary>
	public BearTrap FocusedTrap { get; private set; }

	public event Action FocusedTrapChanged;

	/// <summary>Owner: how full the prompt's hold bar is (0 = not holding). The HUD draws it under the trap prompt.</summary>
	public float TrapHoldProgress01 { get; private set; }

	double _nextTrapFocusScanAt;

	// Owner hold
	BearTrap _trapHoldTarget;
	double _trapHoldStartedAt;
	/// <summary>Set once an E press has done its thing; nothing else happens until E is let go.</summary>
	bool _trapHoldSpent;

	// Host: when this pawn's owner started holding E on which trap (the commit RPC is checked against it).
	Guid _hostTrapHoldId;
	double _hostTrapHoldStartedAt;

	void TickTrapAccess()
	{
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		var pressed = !menuOpen && GameInput.Pressed( TrapUseAction );
		var down = !menuOpen && GameInput.Down( TrapUseAction );
		TickTrapFocusPrompt( menuOpen, force: pressed );

		var blocked = IsBuildHammerPreviewing() || IsGrappleRetractActive();
		var trap = FocusedTrap is { IsValid: true } && !blocked ? FocusedTrap : null;

		if ( !down )
			_trapHoldSpent = false;

		// A fresh press on the trap starts the action: a tap (disarm) fires now, a hold starts filling the bar.
		if ( pressed && trap is not null && !_trapHoldSpent )
		{
			if ( trap.NeedsHold( GameObject ) )
				BeginTrapHold( trap );
			else
			{
				_trapHoldSpent = true;
				OwnerUseTrap( trap );
			}
		}

		if ( _trapHoldTarget is null )
			return;

		// Let go, looked away, or the trap changed under you (someone else set it, it caught something): the bar empties.
		if ( !down || !ReferenceEquals( trap, _trapHoldTarget ) || !trap.NeedsHold( GameObject ) )
		{
			CancelTrapHold();
			return;
		}

		var hold = Math.Max( 0.05, trap.SetHoldSeconds );
		var progress = (float)Math.Clamp( (Time.NowDouble - _trapHoldStartedAt) / hold, 0.0, 1.0 );
		TrapHoldProgress01 = progress;
		if ( progress < 1f )
			return;

		_trapHoldSpent = true;
		CancelTrapHold();
		OwnerUseTrap( trap );
	}

	void BeginTrapHold( BearTrap trap )
	{
		_trapHoldTarget = trap;
		_trapHoldStartedAt = Time.NowDouble;
		TrapHoldProgress01 = 0f;

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			RpcHostBeginTrapHold( trap.GameObject.Id );
	}

	void CancelTrapHold()
	{
		_trapHoldTarget = null;
		TrapHoldProgress01 = 0f;
	}

	void TickTrapFocusPrompt( bool menuOpen, bool force = false )
	{
		if ( FocusedTrap is not null && !FocusedTrap.IsValid() )
			SetFocusedTrap( null );

		if ( menuOpen || IsBuildHammerPreviewing() )
		{
			SetFocusedTrap( null );
			return;
		}

		if ( !force && Time.NowDouble < _nextTrapFocusScanAt )
			return;

		_nextTrapFocusScanAt = Time.NowDouble + Math.Max( 0.05, TrapFocusScanIntervalSeconds );

		// Chest / station / workbench / campfire / door under the reticule keep their prompt.
		if ( FocusedContainer is not null || FocusedAugmentStation is not null || FocusedWorkbench is not null
		     || FocusedCampfire is not null || FocusedDoor is not null || FocusedBlueprint is not null )
		{
			SetFocusedTrap( null );
			return;
		}

		var reach = FocusedTrap is { IsValid: true } ? FocusedTrap.UseReachMeters : 3f;
		if ( BearTrap.TryFindFocusedTrap( GameObject, reach, out var trap ) )
			SetFocusedTrap( trap );
		else
			SetFocusedTrap( null );
	}

	void SetFocusedTrap( BearTrap trap )
	{
		if ( ReferenceEquals( FocusedTrap, trap ) )
			return;

		FocusedTrap = trap;
		FocusedTrapChanged?.Invoke();
	}

	void OwnerUseTrap( BearTrap trap )
	{
		if ( trap is null || !trap.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			trap.HostUse( GameObject );
			return;
		}

		RpcHostUseTrap( trap.GameObject.Id );
	}

	bool IsCallerTheOwner() =>
		GameObject.Network is not { Active: true, Owner: { } owner } || Rpc.Caller is not { } caller || caller.Id == owner.Id;

	[Rpc.Host]
	void RpcHostBeginTrapHold( Guid trapRootId )
	{
		if ( !Networking.IsHost || !IsCallerTheOwner() )
			return;

		_hostTrapHoldId = trapRootId;
		_hostTrapHoldStartedAt = Time.NowDouble;
	}

	[Rpc.Host]
	void RpcHostUseTrap( Guid trapRootId )
	{
		if ( !Networking.IsHost || !IsCallerTheOwner() )
			return;

		var trap = Scene.Directory.FindByGuid( trapRootId )?.Components.Get<BearTrap>();
		if ( trap is null || !trap.IsValid() )
			return;

		// Client sent intent; the host validates once — reach (no setting traps across the map) and, for a hold,
		// that the press began long enough ago (no instant pry-open from a modified client).
		if ( !trap.IsWithinUseReach( GameObject ) )
			return;

		if ( trap.NeedsHold( GameObject ) )
		{
			var held = Time.NowDouble - _hostTrapHoldStartedAt;
			var began = _hostTrapHoldId == trapRootId;
			_hostTrapHoldId = Guid.Empty;
			if ( !began || held < trap.SetHoldSeconds - TrapHoldSlackSeconds )
				return;
		}

		trap.HostUse( GameObject );
	}
}
