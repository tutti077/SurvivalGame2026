using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Look-at furnace: E collects finished ingots and loads every ore from the bag (reading order) and hotbar
/// (<see cref="Furnace.HostUse"/>). No menu. Owner sends intent; the host checks range once. The same shape as the
/// drying rack and beehive box (<c>PlayerInventoryInteraction.CraftingSlots.cs</c>, <c>.BeehiveBox.cs</c>).
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	/// <summary>Furnace under the crosshair (drives the "E — Load Furnace (Ore 3/20)" HUD prompt).</summary>
	public Furnace FocusedFurnace { get; private set; }

	public event Action FocusedFurnaceChanged;

	double _nextFurnaceFocusScanAt;

	void TickFurnaceAccess()
	{
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		TickFurnaceFocusPrompt( menuOpen );

		if ( menuOpen || !GameInput.Pressed( ContainerUseAction ) )
			return;

		if ( IsBuildHammerPreviewing() || IsGrappleRetractActive() )
			return;

		if ( FocusedFurnace is null || !FocusedFurnace.IsValid() )
			return;

		OwnerTryUseFurnace( FocusedFurnace );
	}

	void TickFurnaceFocusPrompt( bool menuOpen )
	{
		if ( FocusedFurnace is not null && !FocusedFurnace.IsValid() )
			SetFocusedFurnace( null );

		if ( menuOpen || IsBuildHammerPreviewing() || IsGrappleRetractActive() )
		{
			SetFocusedFurnace( null );
			return;
		}

		if ( Time.NowDouble < _nextFurnaceFocusScanAt )
			return;

		_nextFurnaceFocusScanAt = Time.NowDouble + Math.Max( 0.05, ContainerFocusScanIntervalSeconds );

		// Chest / augment station / workbench / campfire / drying rack / hive box keep the prompt when they are under the reticule.
		if ( FocusedContainer is not null || FocusedAugmentStation is not null || FocusedWorkbench is not null || FocusedCampfire is not null
		     || FocusedCraftingStation is not null || FocusedBeehiveBox is not null )
		{
			SetFocusedFurnace( null );
			return;
		}

		SetFocusedFurnace( TryTraceFurnace( out var furnace ) ? furnace : null );
	}

	void SetFocusedFurnace( Furnace furnace )
	{
		if ( ReferenceEquals( FocusedFurnace, furnace ) )
			return;

		FocusedFurnace = furnace;
		FocusedFurnaceChanged?.Invoke();
	}

	bool TryTraceFurnace( out Furnace furnace )
	{
		furnace = null;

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

		return Furnace.TryFindOnHierarchy( tr.GameObject, out furnace );
	}

	void OwnerTryUseFurnace( Furnace furnace )
	{
		if ( furnace is null || !furnace.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			if ( furnace.IsWithinUseRange( GameObject ) )
				furnace.HostUse( _inventory );
			return;
		}

		RpcHostUseFurnace( furnace.GameObject.Id );
	}

	[Rpc.Host]
	void RpcHostUseFurnace( Guid furnaceRootId )
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && caller.Id != owner.Id )
			return;

		var scene = Scene.IsValid() ? Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		foreach ( var furnace in scene.GetAllComponents<Furnace>() )
		{
			if ( furnace is null || !furnace.GameObject.IsValid() || furnace.GameObject.Id != furnaceRootId )
				continue;

			if ( !furnace.IsBuilt || !furnace.IsWithinUseRange( GameObject ) )
				return;

			furnace.HostUse( Components.Get<PlayerInventory>() );
			return;
		}
	}
}
