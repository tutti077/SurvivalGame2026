using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Look-at physical crafting stations (<see cref="CraftingSlotStation"/>: the drying rack, the roasting spit). Mark
/// 2026-12-17: "when we look at the area where meat/leather goes we should be prompted to add items to it if theyre in our
/// inventory. If not just a grey popup that says "No items available"". The look picks one slot's box: an empty slot
/// prompts "Add &lt;item&gt;" (the first input in the bag's reading order, naming the other kinds carried) or the grey
/// "No items available"; a filled one outlines its item in white and E takes it. A look at the frame only collects what is
/// finished. Owner sends intent; the host checks range once.
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	/// <summary>Crafting slot station under the crosshair (drives the shared station HUD line).</summary>
	public CraftingSlotStation FocusedCraftingStation { get; private set; }

	/// <summary>The slot under the crosshair on <see cref="FocusedCraftingStation"/>, or -1 when the look is on the frame.</summary>
	public int FocusedCraftingSlot { get; private set; } = -1;

	/// <summary>HUD line for the station focus (null when none): add / no items / pick up / take, or the frame's line.</summary>
	public string FocusedCraftingStationPrompt
	{
		get
		{
			var station = FocusedCraftingStation;
			if ( station is null || !station.IsValid() )
				return null;

			if ( FocusedCraftingSlot < 0 )
				return station.FramePromptText;

			if ( station.IsSlotFilled( FocusedCraftingSlot ) )
				return station.FilledSlotPromptText( FocusedCraftingSlot );

			var carried = CraftingSlotStation.CarriedInputs( _inventory, station.Definition, 4 );
			if ( carried.Count == 0 )
				return "No items available";

			var line = $"Add {ResourceCatalog.Resolve( carried[0] ).DisplayName}";
			if ( carried.Count == 1 )
				return line;

			var others = new string[carried.Count - 1];
			for ( var i = 1; i < carried.Count; i++ )
				others[i - 1] = ResourceCatalog.Resolve( carried[i] ).DisplayName;
			return $"{line} (or {string.Join( ", ", others )})";
		}
	}

	/// <summary>The station line has nothing to press: the grey "No items available", or a frame with nothing finished.</summary>
	public bool FocusedCraftingStationInfoOnly
	{
		get
		{
			var station = FocusedCraftingStation;
			if ( station is null || !station.IsValid() )
				return false;

			if ( FocusedCraftingSlot < 0 )
				return station.FramePromptIsInfoOnly;

			return !station.IsSlotFilled( FocusedCraftingSlot )
			       && CraftingSlotStation.FirstCarriedInput( _inventory, station.Definition ) is null;
		}
	}

	public event Action FocusedCraftingStationChanged;

	double _nextCraftingStationFocusScanAt;

	void TickCraftingStationAccess()
	{
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		TickCraftingStationFocusPrompt( menuOpen );

		if ( menuOpen || !GameInput.Pressed( ContainerUseAction ) )
			return;

		if ( IsBuildHammerPreviewing() || IsGrappleRetractActive() )
			return;

		var station = FocusedCraftingStation;
		if ( station is null || !station.IsValid() )
			return;

		var slot = FocusedCraftingSlot;
		if ( slot < 0 )
		{
			if ( station.ReadyCount > 0 )
				OwnerSendCraftingStation( station, CraftingSlotAction.CollectReady, -1, null );
			return;
		}

		if ( station.IsSlotFilled( slot ) )
		{
			OwnerSendCraftingStation( station, CraftingSlotAction.Take, slot, null );
			return;
		}

		// what the prompt showed is what goes in
		var itemId = CraftingSlotStation.FirstCarriedInput( _inventory, station.Definition );
		if ( itemId is not null )
			OwnerSendCraftingStation( station, CraftingSlotAction.Add, slot, itemId );
	}

	void TickCraftingStationFocusPrompt( bool menuOpen )
	{
		if ( FocusedCraftingStation is not null && !FocusedCraftingStation.IsValid() )
			SetFocusedCraftingStation( null );

		if ( menuOpen || IsBuildHammerPreviewing() || IsGrappleRetractActive() )
		{
			SetFocusedCraftingStation( null );
			return;
		}

		if ( Time.NowDouble < _nextCraftingStationFocusScanAt )
			return;

		_nextCraftingStationFocusScanAt = Time.NowDouble + Math.Max( 0.05, ContainerFocusScanIntervalSeconds );

		// Chest / augment station / workbench / campfire keep the prompt when they are what is under the reticule.
		if ( FocusedContainer is not null || FocusedAugmentStation is not null || FocusedWorkbench is not null || FocusedCampfire is not null )
		{
			SetFocusedCraftingStation( null );
			return;
		}

		var traced = TryTraceCraftingStation( out var station, out var eye, out var direction, out var reach, out var blockedAt );
		if ( TryPickCraftingSlot( eye, direction, reach, blockedAt, traced ? station : null, out var slotStation, out var slot ) )
		{
			SetFocusedCraftingStation( slotStation, slot );
			return;
		}

		SetFocusedCraftingStation( traced ? station : null );
	}

	void SetFocusedCraftingStation( CraftingSlotStation station, int slot = -1 )
	{
		if ( station is null )
			slot = -1;

		if ( ReferenceEquals( FocusedCraftingStation, station ) && FocusedCraftingSlot == slot )
			return;

		if ( FocusedCraftingStation is not null && FocusedCraftingStation.IsValid() && !ReferenceEquals( FocusedCraftingStation, station ) )
			FocusedCraftingStation.SetLocalHighlight( -1 );

		FocusedCraftingStation = station;
		FocusedCraftingSlot = slot;
		if ( station is not null && station.IsValid() )
		{
			if ( slot >= 0 )
				EnsureViewCameraHighlight();
			station.SetLocalHighlight( slot );
		}

		FocusedCraftingStationChanged?.Invoke();
	}

	/// <summary>The white outlines (a slot's item, the E prompt's focus highlight) need the view camera's highlight pass (added once, on first use).</summary>
	internal void EnsureViewCameraHighlight()
	{
		var cam = BuildViewCamera.Resolve( GameObject );
		if ( cam.IsValid() && cam.Components.Get<Highlight>() is null )
			cam.Components.Create<Highlight>();
	}

	bool TryTraceCraftingStation( out CraftingSlotStation station, out Vector3 eye, out Vector3 direction, out float reach, out float blockedAt )
	{
		station = null;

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

		return CraftingSlotStation.TryFindOnHierarchy( tr.GameObject, out station );
	}

	/// <summary>
	/// The slot box the look ray enters first, on any station within reach. A station's own box collider wraps its slots, so
	/// the station the trace hit is searched to full reach; any other only up to what the trace hit first.
	/// </summary>
	bool TryPickCraftingSlot( Vector3 eye, Vector3 direction, float reach, float blockedAt, CraftingSlotStation tracedStation,
		out CraftingSlotStation station, out int slot )
	{
		station = null;
		slot = -1;
		var scene = Scene;
		if ( scene is null || !scene.IsValid() )
			return false;

		var near = reach + TerrainWorldUnits.MetersToEngine( 2f );
		var best = float.MaxValue;
		foreach ( var candidate in scene.GetAllComponents<CraftingSlotStation>() )
		{
			if ( candidate is null || !candidate.IsValid() || !candidate.Enabled )
				continue;

			if ( (candidate.WorldPosition - eye).LengthSquared > near * near )
				continue;

			var limit = ReferenceEquals( candidate, tracedStation ) ? reach : blockedAt;
			if ( !candidate.TryPickSlot( eye, direction, limit, out var s, out var along ) || along >= best )
				continue;

			best = along;
			station = candidate;
			slot = s;
		}

		return station is not null;
	}

	enum CraftingSlotAction
	{
		Add,
		Take,
		CollectReady,
	}

	void OwnerSendCraftingStation( CraftingSlotStation station, CraftingSlotAction action, int slot, string itemId )
	{
		if ( station is null || !station.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			if ( station.IsWithinUseRange( GameObject ) )
				RunCraftingStationAction( station, action, slot, itemId, _inventory );
			return;
		}

		RpcHostCraftingStation( station.GameObject.Id, (int)action, slot, itemId ?? "" );
	}

	static void RunCraftingStationAction( CraftingSlotStation station, CraftingSlotAction action, int slot, string itemId, PlayerInventory inventory )
	{
		switch ( action )
		{
			case CraftingSlotAction.Add:
				station.HostAddToSlot( slot, itemId, inventory );
				break;
			case CraftingSlotAction.Take:
				station.HostTakeSlot( slot, inventory );
				break;
			case CraftingSlotAction.CollectReady:
				station.HostCollectReady( inventory );
				break;
		}
	}

	[Rpc.Host]
	void RpcHostCraftingStation( Guid stationRootId, int action, int slot, string itemId )
	{
		if ( !Networking.IsHost )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && caller.Id != owner.Id )
			return;

		if ( action < (int)CraftingSlotAction.Add || action > (int)CraftingSlotAction.CollectReady )
			return;

		var scene = Scene.IsValid() ? Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		foreach ( var station in scene.GetAllComponents<CraftingSlotStation>() )
		{
			if ( station is null || !station.GameObject.IsValid() || station.GameObject.Id != stationRootId )
				continue;

			if ( !station.IsBuilt || !station.IsWithinUseRange( GameObject ) )
				return;

			RunCraftingStationAction( station, (CraftingSlotAction)action, slot, string.IsNullOrEmpty( itemId ) ? null : itemId,
				Components.Get<PlayerInventory>() );
			return;
		}
	}
}
