using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Look-at beehive box: E takes all the honey that fits (<see cref="BeehiveBox.HostUse"/>). No menu. Owner sends intent;
/// the host checks range once. The same shape as the drying rack (<c>PlayerInventoryInteraction.CraftingSlots.cs</c>).
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	/// <summary>Beehive box under the crosshair (drives the "E — Take Honey" HUD prompt).</summary>
	public BeehiveBox FocusedBeehiveBox { get; private set; }

	public event Action FocusedBeehiveBoxChanged;

	double _nextBeehiveBoxFocusScanAt;

	void TickBeehiveBoxAccess()
	{
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		TickBeehiveBoxFocusPrompt( menuOpen );

		if ( menuOpen || !GameInput.Pressed( ContainerUseAction ) )
			return;

		if ( IsBuildHammerPreviewing() || IsGrappleRetractActive() )
			return;

		if ( FocusedBeehiveBox is null || !FocusedBeehiveBox.IsValid() )
			return;

		OwnerTryUseBeehiveBox( FocusedBeehiveBox );
	}

	void TickBeehiveBoxFocusPrompt( bool menuOpen )
	{
		if ( FocusedBeehiveBox is not null && !FocusedBeehiveBox.IsValid() )
			SetFocusedBeehiveBox( null );

		if ( menuOpen || IsBuildHammerPreviewing() || IsGrappleRetractActive() )
		{
			SetFocusedBeehiveBox( null );
			return;
		}

		if ( Time.NowDouble < _nextBeehiveBoxFocusScanAt )
			return;

		_nextBeehiveBoxFocusScanAt = Time.NowDouble + Math.Max( 0.05, ContainerFocusScanIntervalSeconds );

		// Chest / augment station / workbench / campfire / drying rack keep the prompt when they are what is under the reticule.
		if ( FocusedContainer is not null || FocusedAugmentStation is not null || FocusedWorkbench is not null || FocusedCampfire is not null
		     || FocusedCraftingStation is not null )
		{
			SetFocusedBeehiveBox( null );
			return;
		}

		SetFocusedBeehiveBox( TryTraceBeehiveBox( out var box ) ? box : null );
	}

	void SetFocusedBeehiveBox( BeehiveBox box )
	{
		if ( ReferenceEquals( FocusedBeehiveBox, box ) )
			return;

		FocusedBeehiveBox = box;
		FocusedBeehiveBoxChanged?.Invoke();
	}

	bool TryTraceBeehiveBox( out BeehiveBox box )
	{
		box = null;

		var eye = ResolveContainerEyePosition();
		var direction = GameObject.WorldRotation.Forward;
		var cam = BuildViewCamera.Resolve( GameObject );
		if ( cam.IsValid() )
			direction = cam.WorldRotation.Forward.Normal;

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, ContainerReachMeters ) );
		var tr = Scene.Trace.Ray( eye, eye + direction * reach )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.Run();

		if ( !tr.Hit || tr.GameObject is null || !tr.GameObject.IsValid() )
			return false;

		return BeehiveBox.TryFindOnHierarchy( tr.GameObject, out box );
	}

	void OwnerTryUseBeehiveBox( BeehiveBox box )
	{
		if ( box is null || !box.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			if ( box.IsWithinUseRange( GameObject ) )
				box.HostUse( _inventory );
			return;
		}

		RpcHostUseBeehiveBox( box.GameObject.Id );
	}

	[Rpc.Host]
	void RpcHostUseBeehiveBox( Guid boxRootId )
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && caller.Id != owner.Id )
			return;

		var scene = Scene.IsValid() ? Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		foreach ( var box in scene.GetAllComponents<BeehiveBox>() )
		{
			if ( box is null || !box.GameObject.IsValid() || box.GameObject.Id != boxRootId )
				continue;

			if ( !box.IsBuilt || !box.IsWithinUseRange( GameObject ) )
				return;

			box.HostUse( Components.Get<PlayerInventory>() );
			return;
		}
	}
}
