using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Look-at drying rack: E collects what is ready and loads free slots straight from the inventory
/// (<see cref="DryingRack.HostUse"/>). No menu. Owner sends intent; the host checks range once.
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	/// <summary>Drying rack under the crosshair (drives the "E — Load / Collect" HUD prompt).</summary>
	public DryingRack FocusedDryingRack { get; private set; }

	/// <summary>The hung item under the crosshair on <see cref="FocusedDryingRack"/>, or -1 when the look is on the rack itself.</summary>
	public int FocusedDryingRackSlot { get; private set; } = -1;

	/// <summary>HUD line for the drying rack focus: one hung item's pick-up line, or the rack's load / collect line.</summary>
	public string FocusedDryingRackPrompt =>
		FocusedDryingRack is null || !FocusedDryingRack.IsValid() ? null
		: FocusedDryingRackSlot >= 0 ? FocusedDryingRack.SlotPromptText( FocusedDryingRackSlot )
		: FocusedDryingRack.PromptText;

	public event Action FocusedDryingRackChanged;

	double _nextDryingRackFocusScanAt;

	void TickDryingRackAccess()
	{
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		TickDryingRackFocusPrompt( menuOpen );

		if ( menuOpen || !GameInput.Pressed( ContainerUseAction ) )
			return;

		if ( IsBuildHammerPreviewing() || IsGrappleRetractActive() )
			return;

		if ( FocusedDryingRack is null || !FocusedDryingRack.IsValid() )
			return;

		if ( FocusedDryingRackSlot >= 0 )
			OwnerTryTakeDryingRackSlot( FocusedDryingRack, FocusedDryingRackSlot );
		else
			OwnerTryUseDryingRack( FocusedDryingRack );
	}

	void TickDryingRackFocusPrompt( bool menuOpen )
	{
		if ( FocusedDryingRack is not null && !FocusedDryingRack.IsValid() )
			SetFocusedDryingRack( null );

		if ( menuOpen || IsBuildHammerPreviewing() || IsGrappleRetractActive() )
		{
			SetFocusedDryingRack( null );
			return;
		}

		// a slot can empty (another player took it) between scans
		if ( FocusedDryingRack is not null && FocusedDryingRackSlot >= 0 && !FocusedDryingRack.TryGetSlot( FocusedDryingRackSlot, out _, out _ ) )
			SetFocusedDryingRack( FocusedDryingRack );

		if ( Time.NowDouble < _nextDryingRackFocusScanAt )
			return;

		_nextDryingRackFocusScanAt = Time.NowDouble + Math.Max( 0.05, ContainerFocusScanIntervalSeconds );

		// Chest / augment station / workbench / campfire keep the prompt when they are what is under the reticule.
		if ( FocusedContainer is not null || FocusedAugmentStation is not null || FocusedWorkbench is not null || FocusedCampfire is not null )
		{
			SetFocusedDryingRack( null );
			return;
		}

		var traced = TryTraceDryingRack( out var rack, out var eye, out var direction, out var reach, out var blockedAt );
		if ( TryPickDryingRackSlot( eye, direction, reach, blockedAt, traced ? rack : null, out var slotRack, out var slot ) )
		{
			SetFocusedDryingRack( slotRack, slot );
			return;
		}

		SetFocusedDryingRack( traced ? rack : null );
	}

	void SetFocusedDryingRack( DryingRack rack, int slot = -1 )
	{
		if ( rack is null )
			slot = -1;

		if ( ReferenceEquals( FocusedDryingRack, rack ) && FocusedDryingRackSlot == slot )
			return;

		if ( FocusedDryingRack is not null && FocusedDryingRack.IsValid() && !ReferenceEquals( FocusedDryingRack, rack ) )
			FocusedDryingRack.SetLocalHighlight( -1 );

		FocusedDryingRack = rack;
		FocusedDryingRackSlot = slot;
		if ( rack is not null && rack.IsValid() )
		{
			if ( slot >= 0 )
				EnsureViewCameraHighlight();
			rack.SetLocalHighlight( slot );
		}

		FocusedDryingRackChanged?.Invoke();
	}

	/// <summary>The white outline on a hung item needs the view camera's highlight pass (added once, on first use).</summary>
	void EnsureViewCameraHighlight()
	{
		var cam = BuildViewCamera.Resolve( GameObject );
		if ( cam.IsValid() && cam.Components.Get<Highlight>() is null )
			cam.Components.Create<Highlight>();
	}

	bool TryTraceDryingRack( out DryingRack rack, out Vector3 eye, out Vector3 direction, out float reach, out float blockedAt )
	{
		rack = null;

		eye = ResolveContainerEyePosition();
		direction = GameObject.WorldRotation.Forward;
		var cam = BuildViewCamera.Resolve( GameObject );
		if ( cam.IsValid() )
			direction = cam.WorldRotation.Forward.Normal;

		reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, ContainerReachMeters ) );
		var tr = Scene.Trace.Ray( eye, eye + direction * reach )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.Run();

		blockedAt = tr.Hit ? tr.Distance : reach;
		if ( !tr.Hit || tr.GameObject is null || !tr.GameObject.IsValid() )
			return false;

		return DryingRack.TryFindOnHierarchy( tr.GameObject, out rack );
	}

	/// <summary>
	/// The hung item the look ray passes nearest, on any rack within reach. The rack's own box collider wraps its items, so
	/// the rack the trace hit is searched to full reach; any other rack only up to what the trace hit first.
	/// </summary>
	bool TryPickDryingRackSlot( Vector3 eye, Vector3 direction, float reach, float blockedAt, DryingRack tracedRack,
		out DryingRack rack, out int slot )
	{
		rack = null;
		slot = -1;
		var scene = Scene;
		if ( scene is null || !scene.IsValid() )
			return false;

		var near = reach + TerrainWorldUnits.MetersToEngine( 2f );
		var best = float.MaxValue;
		foreach ( var candidate in scene.GetAllComponents<DryingRack>() )
		{
			if ( candidate is null || !candidate.IsValid() || !candidate.Enabled || candidate.IsEmpty )
				continue;

			if ( (candidate.WorldPosition - eye).LengthSquared > near * near )
				continue;

			var limit = ReferenceEquals( candidate, tracedRack ) ? reach : blockedAt;
			if ( !candidate.TryPickSlot( eye, direction, limit, out var s, out var along ) || along >= best )
				continue;

			best = along;
			rack = candidate;
			slot = s;
		}

		return rack is not null;
	}

	void OwnerTryTakeDryingRackSlot( DryingRack rack, int slot )
	{
		if ( rack is null || !rack.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			if ( rack.IsWithinUseRange( GameObject ) )
				rack.HostTakeSlot( slot, _inventory );
			return;
		}

		RpcHostTakeDryingRackSlot( rack.GameObject.Id, slot );
	}

	[Rpc.Host]
	void RpcHostTakeDryingRackSlot( Guid rackRootId, int slot )
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && caller.Id != owner.Id )
			return;

		var scene = Scene.IsValid() ? Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		foreach ( var rack in scene.GetAllComponents<DryingRack>() )
		{
			if ( rack is null || !rack.GameObject.IsValid() || rack.GameObject.Id != rackRootId )
				continue;

			if ( !rack.IsBuilt || !rack.IsWithinUseRange( GameObject ) )
				return;

			rack.HostTakeSlot( slot, Components.Get<PlayerInventory>() );
			return;
		}
	}

	void OwnerTryUseDryingRack( DryingRack rack )
	{
		if ( rack is null || !rack.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			if ( rack.IsWithinUseRange( GameObject ) )
				rack.HostUse( _inventory );
			return;
		}

		RpcHostUseDryingRack( rack.GameObject.Id );
	}

	[Rpc.Host]
	void RpcHostUseDryingRack( Guid rackRootId )
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && caller.Id != owner.Id )
			return;

		var scene = Scene.IsValid() ? Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		foreach ( var rack in scene.GetAllComponents<DryingRack>() )
		{
			if ( rack is null || !rack.GameObject.IsValid() || rack.GameObject.Id != rackRootId )
				continue;

			if ( !rack.IsBuilt || !rack.IsWithinUseRange( GameObject ) )
				return;

			rack.HostUse( Components.Get<PlayerInventory>() );
			return;
		}
	}
}
