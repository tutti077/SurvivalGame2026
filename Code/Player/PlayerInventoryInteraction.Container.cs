using System;
using Sandbox;

namespace Survival;

/// <summary>
/// World-container access (chest, etc.): Use-key look trace opens the container view in the
/// game menu; walking away or closing the menu closes it. The opened container is exposed to
/// the menu grids through a single reusable <see cref="ContainerInventoryGridHost"/>.
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	[Property, Group( "Container" ), Title( "Open Container Action" )]
	public string ContainerUseAction { get; set; } = "Use";

	[Property, Group( "Container" ), Title( "Open Reach (meters)" )]
	public float ContainerReachMeters { get; set; } = 3f;

	[Property, Group( "Container" ), Title( "Keep-Open Range (meters)" )]
	public float ContainerKeepOpenMeters { get; set; } = 4f;

	[Property, Group( "Container" ), Title( "Focus Scan Interval (seconds)" )]
	public float ContainerFocusScanIntervalSeconds { get; set; } = 0.2f;

	/// <summary>Fired on the local client when a container is opened or closed.</summary>
	public event Action ContainerChanged;

	/// <summary>Openable container under the crosshair (drives the "E — Open" HUD prompt).</summary>
	public ContainerInventory FocusedContainer { get; private set; }

	/// <summary>Fires when <see cref="FocusedContainer"/> reference changes (including to null).</summary>
	public event Action FocusedContainerChanged;

	/// <summary>Currently opened world container; null when none.</summary>
	public ContainerInventory OpenContainer =>
		_containerGrid is { IsActive: true } ? _containerGrid.Container : null;

	/// <summary>Shared grid host the container menu section renders from.</summary>
	public ContainerInventoryGridHost ContainerGrid => _containerGrid;

	ContainerInventoryGridHost _containerGrid;
	PlayerController _containerController;
	PlayerMovement _containerMovement;
	double _nextContainerFocusScanAt;

	void InitializeContainerGrid()
	{
		_containerGrid = new ContainerInventoryGridHost();
		_grids.Add( _containerGrid );
	}

	void TickContainerAccess()
	{
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		TickContainerFocusPrompt( menuOpen );

		if ( _containerGrid?.Container is not null )
		{
			if ( !_containerGrid.IsActive )
			{
				// A loot bag emptied (it destroys itself): with the menu still up, go straight on to the next bag in reach
				// instead of leaving an empty page that E cannot fill while the menu is open (Mark 2026-12-28: "I cant pick
				// up my loot once theres 2 loot bags").
				var wasBag = _openContainerIsBag;
				CloseContainer();
				if ( wasBag && menuOpen && TryFindLootBagInReach( out var next ) )
					OpenContainerView( next );
				return;
			}

			if ( !menuOpen )
			{
				CloseContainer();
				return;
			}

			// Use toggles: pressing E again (or walking away) closes the chest with the menu.
			if ( !IsContainerWithinKeepOpenRange() || GameInput.Pressed( ContainerUseAction ) )
				_menu.SetMenuOpen( false ); // cascades to CloseContainer via OnMenuOpenChanged

			return;
		}

		if ( menuOpen || !GameInput.Pressed( ContainerUseAction ) )
			return;

		// E cycles build snap corners while placing — don't open chests.
		if ( IsBuildHammerPreviewing() )
			return;

		// Space doubles as grapple retract while attached — don't pop chests mid-swing.
		if ( IsGrappleRetractActive() )
			return;

		if ( !TryTraceOpenableContainer( out var container ) )
			return;

		OpenContainerView( container );
	}

	/// <summary>Look-trace scan (same cadence pattern as the harvest focus) feeding the HUD prompt.</summary>
	void TickContainerFocusPrompt( bool menuOpen )
	{
		if ( FocusedContainer is not null && !FocusedContainer.IsValid() )
			SetFocusedContainer( null );

		// No prompt while a menu/container is open, while placing a build piece, or while grappled.
		if ( menuOpen || _containerGrid?.Container is not null || IsGrappleRetractActive() || IsBuildHammerPreviewing() )
		{
			SetFocusedContainer( null );
			return;
		}

		if ( Time.NowDouble < _nextContainerFocusScanAt )
			return;

		_nextContainerFocusScanAt = Time.NowDouble + Math.Max( 0.05, ContainerFocusScanIntervalSeconds );
		SetFocusedContainer( TryTraceOpenableContainer( out var container ) ? container : null );
	}

	void SetFocusedContainer( ContainerInventory container )
	{
		if ( ReferenceEquals( FocusedContainer, container ) )
			return;

		FocusedContainer = container;
		FocusedContainerChanged?.Invoke();
	}

	public void OpenContainerView( ContainerInventory container )
	{
		if ( container is null || !container.IsValid() || _containerGrid is null )
			return;

		if ( ReferenceEquals( _containerGrid.Container, container ) )
			return;

		// Swapping straight from one chest to another: the first lid closes.
		ChestLid.FindFor( _containerGrid.Container )?.SetViewing( false );

		_containerGrid.Container = container;
		_openContainerIsBag = container.Components.Get<CorpseBag>() is not null;
		ContainerChanged?.Invoke();
		ChestLid.FindFor( container )?.SetViewing( true );

		if ( _menu is null )
			_menu = Components.Get<PlayerGameMenuController>();

		_menu?.OpenInventoryPage();
	}

	public void CloseContainer()
	{
		if ( _containerGrid?.Container is null )
			return;

		ChestLid.FindFor( _containerGrid.Container )?.SetViewing( false );
		_containerGrid.Container = null;
		_openContainerIsBag = false;
		ContainerChanged?.Invoke();
	}

	/// <summary>The open container is a death loot bag (<see cref="CorpseBag"/>): read when it empties and is gone.</summary>
	bool _openContainerIsBag;

	/// <summary>The nearest other loot bag still holding something within the keep-open range (any owner: anyone may open a bag).</summary>
	bool TryFindLootBagInReach( out ContainerInventory container )
	{
		container = null;
		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 1f, ContainerKeepOpenMeters ) );
		var bestSq = reach * reach;
		foreach ( var bag in CorpseBag.Registered )
		{
			if ( bag is null || !bag.IsValid() || bag.Components.Get<ContainerInventory>() is not { Enabled: true } candidate || candidate.IsEmpty )
				continue;
			var distSq = (bag.WorldPosition - GameObject.WorldPosition).LengthSquared;
			if ( distSq > bestSq )
				continue;
			bestSq = distSq;
			container = candidate;
		}
		return container is not null;
	}

	bool IsContainerWithinKeepOpenRange()
	{
		var container = _containerGrid?.Container;
		if ( container is null || !container.IsValid() )
			return false;

		// The dev supply has no place in the world: it stays open anywhere until the hack is switched off.
		if ( IsDevSupply( container ) )
			return GameHacks.DevSupply;

		// A vehicle's chest is the box on its back: measure to that, not to the chassis root (standing
		// behind the buggy you are already past the keep-open range of the root — it closed at once).
		var anchor = container.GameObject;
		var vehicleBox = Vehicle.FindOnHierarchy( container.GameObject )?.StorageBox;
		if ( vehicleBox is { IsValid: true } )
			anchor = vehicleBox;

		var maxRange = TerrainWorldUnits.MetersToEngine( Math.Max( 1f, ContainerKeepOpenMeters ) );
		return Vector3.DistanceBetween( GameObject.WorldPosition, anchor.WorldPosition ) <= maxRange;
	}

	bool TryTraceOpenableContainer( out ContainerInventory container )
	{
		container = null;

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

		if ( !ContainerInventory.TryFindOnHierarchy( tr.GameObject, out container ) )
			return false;

		// A vehicle's chest is only the storage box on its back; the rest of the hull is "enter". A chest
		// built on the hover platform's deck is its own container (FindOnHierarchy stops at the build piece).
		if ( Vehicle.FindOnHierarchy( container.GameObject ) is not null
		     && !Vehicle.IsStorageHit( tr.GameObject, tr.HitPosition ) )
		{
			container = null;
			return false;
		}

		return true;
	}

	Vector3 ResolveContainerEyePosition()
	{
		_containerController ??= Components.Get<PlayerController>();
		if ( _containerController is not null )
		{
			return GameObject.WorldPosition
			       + Vector3.Up * Math.Max( 8f, _containerController.BodyHeight - _containerController.EyeDistanceFromTop );
		}

		return GameObject.WorldPosition + Vector3.Up * 64f;
	}

	/// <summary>Dev consoles only (<c>vehicle_storage</c>): open a container without the look trace.</summary>
	public void DevOpenContainer( ContainerInventory container )
	{
		if ( container is null || !container.IsValid() || !IsLocalInputOwnedPawn() )
			return;

		OpenContainerView( container );
	}

	bool IsGrappleRetractActive()
	{
		_containerMovement ??= Components.Get<PlayerMovement>();
		return _containerMovement is not null && _containerMovement.GrappleAttached;
	}

	bool IsBuildHammerPreviewing()
	{
		var equipment = Components.Get<PlayerEquipment>();
		var hammer = equipment?.GetActiveTool<ToolBuildHammer>();
		return hammer is not null && hammer.IsPreviewingPlacePiece;
	}
}
