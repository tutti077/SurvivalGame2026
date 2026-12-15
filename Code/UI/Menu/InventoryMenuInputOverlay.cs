using System;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Full-screen layer while the inventory/crafting menu is open.
/// Uses <see cref="MouseVisibility.Hidden"/> so <see cref="Input.MouseWheel"/> stays in gameplay
/// (Visible cursor mode never delivers wheel here). A software cursor + Attack1 hit-tests replace UI mouse.
/// </summary>
public sealed class InventoryMenuInputOverlay : Panel
{
	/// <summary>Converts <see cref="Input.AnalogLook"/> degrees into screen pixels when MouseDelta is empty.</summary>
	const float AnalogLookToPixels = 18f;

	PlayerGameMenuController _menuController;
	PlayerInventoryInteraction _inventoryInteraction;
	Action<Vector2> _craftingWheelSink;
	Func<Vector2, bool, bool> _craftingScrollbarPointer;
	bool _craftingScrollbarDragging;
	Func<Vector2, bool> _craftingRecipeSelect;
	Func<Vector2, bool, bool> _craftingCraftPointer;
	Func<Vector2, bool> _tabSelect;
	Func<Vector2, bool> _pageContentSelect;
	Func<Vector2, bool> _pageSecondarySelect;
	Func<Vector2, bool> _pageMiddleSelect;
	Action<Vector2, bool> _pageDrag;
	Action _menuGlobalMouseUp;
	bool _isOpen;

	Panel _softCursor;
	Vector2 _softCursorPos;
	bool _softCursorReady;

	// Item hover tooltip (Mark 2026-12-15: "the item weights when you hover over it"): name, unit weight and stack total.
	const float TooltipWidth = 300f;
	const float TooltipOffset = 18f;
	Panel _tooltip;
	Label _tooltipName;
	Label _tooltipWeight;
	InventorySlotPanel _tooltipSlot;
	Vector2 _tooltipProbePos = new( float.NaN, float.NaN );
	string _tooltipResourceId;
	int _tooltipCount = -1;
	bool _tooltipShown;

	public void BindMenuController( PlayerGameMenuController controller ) => _menuController = controller;

	public void BindInventoryInteraction( PlayerInventoryInteraction interaction ) => _inventoryInteraction = interaction;

	public void BindCraftingWheel( Action<Vector2> sink ) => _craftingWheelSink = sink;

	public void BindCraftingScrollbar( Func<Vector2, bool, bool> handler ) => _craftingScrollbarPointer = handler;

	public void BindCraftingRecipeSelect( Func<Vector2, bool> handler ) => _craftingRecipeSelect = handler;

	public void BindCraftingCraftPointer( Func<Vector2, bool, bool> handler ) => _craftingCraftPointer = handler;

	public void BindTabSelect( Func<Vector2, bool> handler ) => _tabSelect = handler;

	public void BindPageContentSelect( Func<Vector2, bool> handler ) => _pageContentSelect = handler;

	/// <summary>Soft-cursor Attack2 on page content (map: remove pin) — runs before the inventory right-click path.</summary>
	public void BindPageSecondarySelect( Func<Vector2, bool> handler ) => _pageSecondarySelect = handler;

	/// <summary>Soft-cursor middle mouse on page content (map: ping).</summary>
	public void BindPageMiddleSelect( Func<Vector2, bool> handler ) => _pageMiddleSelect = handler;

	/// <summary>Every frame while open: pointer position + whether Attack1 is held (map pen / eraser drags).</summary>
	public void BindPageDrag( Action<Vector2, bool> handler ) => _pageDrag = handler;

	public void BindMenuGlobalMouseUp( Action handler ) => _menuGlobalMouseUp = handler;

	public override bool WantsMouseInput() => false;

	public void SetOpen( bool open )
	{
		if ( _isOpen == open )
			return;

		_isOpen = open;
		Style.Set( "display", open ? "flex" : "none" );
		Style.Set( "pointer-events", "none" );
		AcceptsFocus = false;
		_softCursorReady = false;
		_craftingScrollbarDragging = false;
		if ( !open )
		{
			InventoryScreenPointer.SetSoftCursor( default, active: false );
			HideItemTooltip( forgetSlot: true );
		}

		if ( _softCursor is not null && _softCursor.IsValid() )
			_softCursor.Style.Set( "display", open ? "flex" : "none" );

		Mouse.Visibility = MouseVisibility.Hidden;
		if ( open )
			InitSoftCursorFromView();
	}

	/// <summary>Call from HUD Component OnUpdate so MouseDelta/AnalogLook are fresh.</summary>
	public void PollMenuPointer()
	{
		if ( !_isOpen )
			return;

		if ( Mouse.Visibility != MouseVisibility.Hidden )
			Mouse.Visibility = MouseVisibility.Hidden;

		TickSoftCursor();
		PollAttack1MenuPointer();
		PollAttack2MenuPointer();
		PollMiddleMenuPointer();
		_pageDrag?.Invoke( _softCursorPos, GameInput.KeyDown( GameInput.LeftMouse ) );
		PollItemTooltip();

		// A text entry on the page (pin naming) owns the keyboard — no E-to-equip while typing.
		if ( _menuController is not { IsTextCaptureActive: true } )
			PollEquipAmmoOnUse();
	}

	/// <summary>
	/// The slot under the soft cursor: re-hit-tested only when the cursor moved; the stack in it is re-read every frame (a
	/// drop can change it under a still cursor) and the text is rebuilt only when the item or the count changed.
	/// Hidden while a stack is being dragged.
	/// </summary>
	void PollItemTooltip()
	{
		if ( _inventoryInteraction is null || _inventoryInteraction.IsDragging )
		{
			HideItemTooltip( forgetSlot: true );
			return;
		}

		if ( _softCursorPos != _tooltipProbePos )
		{
			_tooltipProbePos = _softCursorPos;
			_tooltipSlot = _inventoryInteraction.FindPlayerBagSlotAtScreenPosition( _softCursorPos )
				?? _inventoryInteraction.FindHotbarSlotAtScreenPosition( _softCursorPos );
		}

		var slot = _tooltipSlot;
		if ( slot is null || !slot.IsValid() || slot.GridHost is null )
		{
			HideItemTooltip();
			return;
		}

		var stack = slot.GridHost.GetSlot( slot.SlotIndex );
		if ( stack.IsEmpty )
		{
			HideItemTooltip();
			return;
		}

		EnsureItemTooltipPanel();
		if ( !_tooltipShown || stack.ResourceId != _tooltipResourceId || stack.Count != _tooltipCount )
		{
			_tooltipResourceId = stack.ResourceId;
			_tooltipCount = stack.Count;
			var unit = InventoryWeight.UnitWeight( stack.ResourceId );
			_tooltipName.Text = ResourceCatalog.Resolve( stack.ResourceId ).DisplayName ?? stack.ResourceId;
			_tooltipWeight.Text = stack.Count > 1
				? $"Weight {unit:0.#} each, {InventoryWeight.StackWeight( stack ):0.#} total"
				: $"Weight {unit:0.#}";
		}

		if ( !_tooltipShown )
		{
			_tooltipShown = true;
			_tooltip.Style.Set( "display", "flex" );
		}

		PlaceItemTooltip();
	}

	void EnsureItemTooltipPanel()
	{
		if ( _tooltip is not null && _tooltip.IsValid() )
			return;

		_tooltip = new Panel { Parent = this };
		_tooltip.Style.Set( "position", "absolute" );
		_tooltip.Style.Set( "flex-direction", "column" );
		_tooltip.Style.Set( "width", $"{TooltipWidth}px" );
		_tooltip.Style.Set( "gap", "4px" );
		_tooltip.Style.Set( "padding", "10px 12px" );
		_tooltip.Style.Set( "pointer-events", "none" );
		_tooltip.Style.Set( "z-index", "9999" );
		_tooltip.Style.Set( "display", "none" );
		UiStyle.Surface( _tooltip, UiSurface.Tooltip );

		_tooltipName = UiStyle.AddLabel( _tooltip, string.Empty, UiText.Header, 20f );
		_tooltipName.Style.Set( "white-space", "nowrap" );
		_tooltipWeight = UiStyle.AddLabel( _tooltip, string.Empty, UiText.Body, 17f );
		_tooltipWeight.Style.Set( "white-space", "nowrap" );
		_tooltipShown = false;
	}

	/// <summary>Beside the soft cursor (down-right), flipped to its left near the right edge of the screen.</summary>
	void PlaceItemTooltip()
	{
		if ( _tooltip is null || !_tooltip.IsValid() )
			return;

		var origin = PanelPositionToScreenPosition( Vector2.Zero );
		var scale = ScaleToScreen > 0.001f ? ScaleToScreen : 1f;
		var local = ( _softCursorPos - origin ) / scale;
		var screenWidthLocal = Screen.Size.x / scale;
		var left = local.x + TooltipOffset + TooltipWidth > screenWidthLocal
			? local.x - TooltipOffset - TooltipWidth
			: local.x + TooltipOffset;
		_tooltip.Style.Left = Length.Pixels( Math.Max( 0f, left ) );
		_tooltip.Style.Top = Length.Pixels( local.y + TooltipOffset );
	}

	/// <summary>Hide the tooltip; <paramref name="forgetSlot"/> also drops the cached slot so the next poll hit-tests again.</summary>
	void HideItemTooltip( bool forgetSlot = false )
	{
		if ( forgetSlot )
		{
			_tooltipSlot = null;
			_tooltipProbePos = new Vector2( float.NaN, float.NaN );
		}

		if ( !_tooltipShown )
			return;

		_tooltipShown = false;
		if ( _tooltip is not null && _tooltip.IsValid() )
			_tooltip.Style.Set( "display", "none" );
	}

	void PollMiddleMenuPointer()
	{
		if ( !GameInput.KeyPressed( GameInput.MiddleMouse ) )
			return;

		_pageMiddleSelect?.Invoke( _softCursorPos );
	}

	/// <summary>Inventory soft-cursor + E (HandHarvest): mark hovered ammo stack as preferred.</summary>
	void PollEquipAmmoOnUse()
	{
		if ( !GameInput.Pressed( "HandHarvest" ) )
			return;

		if ( _inventoryInteraction is null )
			return;

		var slot = _inventoryInteraction.FindPlayerBagSlotAtScreenPosition( _softCursorPos )
			?? _inventoryInteraction.FindHotbarSlotAtScreenPosition( _softCursorPos );
		if ( slot?.GridHost is null )
			return;

		var stack = slot.GridHost.GetSlot( slot.SlotIndex );
		if ( stack.IsEmpty || !AmmoCatalog.IsAmmo( stack.ResourceId ) )
			return;

		var pref = _inventoryInteraction.Components.Get<PlayerAmmoPreference>();
		pref?.OwnerTryEquipAmmoFromSlot( stack.ResourceId );
	}

	public override void Tick()
	{
		base.Tick();
		// Pointer is polled from PlayerScreenHud.OnUpdate (fresher input). Keep cursor drawn here.
		if ( !_isOpen )
			return;

		EnsureSoftCursorPanel();
		ApplySoftCursorVisual();
	}

	void InitSoftCursorFromView()
	{
		if ( _menuController is not null && _menuController.GameObject.IsValid() )
			_softCursorPos = InventoryScreenPointer.GetCrosshairScreenPosition( _menuController.GameObject );
		else
			_softCursorPos = Screen.Size * 0.5f;

		_softCursorReady = true;
		Mouse.Position = _softCursorPos;
		InventoryScreenPointer.SetSoftCursor( _softCursorPos, active: true );
	}

	void TickSoftCursor()
	{
		EnsureSoftCursorPanel();

		if ( !_softCursorReady )
			InitSoftCursorFromView();

		_softCursorPos += ReadSoftCursorDelta();

		// Full screen — camera ScreenRect clamping kept the soft cursor out of the top tab strip.
		var size = Screen.Size;
		_softCursorPos = new Vector2(
			_softCursorPos.x.Clamp( 0f, Math.Max( 0f, size.x - 1f ) ),
			_softCursorPos.y.Clamp( 0f, Math.Max( 0f, size.y - 1f ) ) );

		// Authoritative hit-test position for slots / scrollbar / tabs / drag ghost.
		Mouse.Position = _softCursorPos;
		InventoryScreenPointer.SetSoftCursor( _softCursorPos, active: true );
		ApplySoftCursorVisual();
	}

	static Vector2 ReadSoftCursorDelta()
	{
		// Prefer pixel deltas (same signal combat uses).
		var delta = Input.MouseDelta;
		if ( delta.LengthSquared > 1e-6f )
			return delta;

		delta = Mouse.Delta;
		if ( delta.LengthSquared > 1e-6f )
			return delta;

		// Fallback: look analog still updates while UseLookControls is false.
		// Negate pitch so mouse-down moves the soft cursor down (matches screen +Y).
		var look = Input.AnalogLook;
		return new Vector2( -look.yaw, -look.pitch ) * AnalogLookToPixels;
	}

	void EnsureSoftCursorPanel()
	{
		if ( _softCursor is not null && _softCursor.IsValid() )
			return;

		_softCursor = new Panel { Parent = this };
		_softCursor.Style.Set( "position", "absolute" );
		_softCursor.Style.Width = Length.Pixels( 14f );
		_softCursor.Style.Height = Length.Pixels( 14f );
		_softCursor.Style.Set( "border-radius", "7px" );
		_softCursor.Style.Set( "pointer-events", "none" );
		_softCursor.Style.Set( "z-index", "10000" );
		UiStyle.SoftCursor( _softCursor );
	}

	void ApplySoftCursorVisual()
	{
		if ( _softCursor is null || !_softCursor.IsValid() )
			return;

		_softCursor.Style.Set( "display", "flex" );

		// Same screen→local mapping as inventory drag ghosts (PanelPositionToScreenPosition + ScaleToScreen).
		// ScreenPositionToPanelPosition was placing the dot above the real hit point → “clicks item far below”.
		var origin = PanelPositionToScreenPosition( Vector2.Zero );
		var scale = ScaleToScreen > 0.001f ? ScaleToScreen : 1f;
		var local = ( _softCursorPos - origin ) / scale;
		_softCursor.Style.Left = Length.Pixels( local.x - 7f );
		_softCursor.Style.Top = Length.Pixels( local.y - 7f );
	}

	void PollAttack1MenuPointer()
	{
		var pos = _softCursorPos;

		if ( GameInput.KeyPressed( GameInput.LeftMouse ) )
		{
			if ( _tabSelect is not null && _tabSelect.Invoke( pos ) )
				return;

			if ( _pageContentSelect is not null && _pageContentSelect.Invoke( pos ) )
				return;

			if ( _craftingScrollbarPointer is not null && _craftingScrollbarPointer.Invoke( pos, true ) )
			{
				_craftingScrollbarDragging = true;
				return;
			}

			if ( _craftingRecipeSelect is not null && _craftingRecipeSelect.Invoke( pos ) )
				return;

			if ( _craftingCraftPointer is not null && _craftingCraftPointer.Invoke( pos, true ) )
				return;

			if ( TryInventoryPress( pressed: true ) )
				return;

			TryHotbarPress( pressed: true );
			return;
		}

		// While held: keep scrollbar drag alive even if cursor leaves the thin strip.
		if ( _craftingScrollbarDragging && GameInput.KeyDown( GameInput.LeftMouse ) )
			_craftingScrollbarPointer?.Invoke( pos, true );

		if ( GameInput.KeyReleased( GameInput.LeftMouse ) )
		{
			if ( _craftingScrollbarDragging )
			{
				_craftingScrollbarPointer?.Invoke( pos, false );
				_craftingScrollbarDragging = false;
			}

			_craftingCraftPointer?.Invoke( pos, false );

			if ( _inventoryInteraction is not null && _inventoryInteraction.IsDragging )
			{
				var dropTarget = _inventoryInteraction.FindHotbarSlotAtScreenPosition( pos )
					?? _inventoryInteraction.FindPlayerBagSlotAtScreenPosition( pos );

				if ( dropTarget is not null )
				{
					_inventoryInteraction.ProcessSlotPress( dropTarget, "Attack1", pressed: false );
					_menuGlobalMouseUp?.Invoke();
					return;
				}

				if ( TryForwardPlayerDropZoneAttack1() )
				{
					_menuGlobalMouseUp?.Invoke();
					return;
				}

				// Released over empty space — return held to source.
				_inventoryInteraction.ProcessSlotPress( null, "Attack1", pressed: false );
				_menuGlobalMouseUp?.Invoke();
				return;
			}

			if ( TryForwardPlayerDropZoneAttack1() )
			{
				_menuGlobalMouseUp?.Invoke();
				return;
			}

			TryInventoryPress( pressed: false );
			TryHotbarPress( pressed: false );
			_inventoryInteraction?.OnGlobalMouseUp();
			_menuGlobalMouseUp?.Invoke();
		}
	}

	void PollAttack2MenuPointer()
	{
		if ( !GameInput.KeyPressed( GameInput.RightMouse ) )
			return;

		var pos = _softCursorPos;
		if ( _pageSecondarySelect is not null && _pageSecondarySelect.Invoke( pos ) )
			return;

		if ( _inventoryInteraction is null )
			return;

		if ( _inventoryInteraction.IsOverPlayerDropZone( pos ) )
		{
			_inventoryInteraction.TryReleaseOneOnPlayerDropZone();
			return;
		}

		var bag = _inventoryInteraction.FindPlayerBagSlotAtScreenPosition( pos );
		if ( bag is not null )
		{
			_inventoryInteraction.ProcessSlotRightClick( bag );
			return;
		}

		var hotbar = _inventoryInteraction.FindHotbarSlotAtScreenPosition( pos );
		if ( hotbar is not null )
			_inventoryInteraction.ProcessSlotRightClick( hotbar );
	}

	bool TryInventoryPress( bool pressed )
	{
		if ( _inventoryInteraction is null )
			return false;

		var slot = _inventoryInteraction.FindPlayerBagSlotAtScreenPosition( _softCursorPos );
		if ( slot is null )
			return false;

		_inventoryInteraction.ProcessSlotPress( slot, "Attack1", pressed );
		return true;
	}

	bool TryHotbarPress( bool pressed )
	{
		if ( _inventoryInteraction is null )
			return false;

		var slot = _inventoryInteraction.FindHotbarSlotAtScreenPosition( _softCursorPos );
		if ( slot is null )
			return false;

		_inventoryInteraction.ProcessSlotPress( slot, "Attack1", pressed );
		return true;
	}

	bool TryForwardPlayerDropZoneAttack1()
	{
		if ( _inventoryInteraction is null )
			return false;

		if ( !_inventoryInteraction.IsOverPlayerDropZone( _softCursorPos ) )
			return false;

		_inventoryInteraction.TryReleaseOnPlayerDropZone();
		return true;
	}

	public override void OnMouseWheel( Vector2 value )
	{
		if ( !_isOpen || _craftingWheelSink is null || _menuController is null )
		{
			base.OnMouseWheel( value );
			return;
		}

		var page = _menuController.ActivePageId;
		var scrollablePage = string.Equals( page, MenuPageIds.Crafting, StringComparison.OrdinalIgnoreCase )
		                     || string.Equals( page, MenuPageIds.Quests, StringComparison.OrdinalIgnoreCase )
		                     || string.Equals( page, MenuPageIds.AugmentStation, StringComparison.OrdinalIgnoreCase );
		if ( !scrollablePage )
		{
			base.OnMouseWheel( value );
			return;
		}

		_craftingWheelSink.Invoke( value );
	}

	protected override void OnEscape( PanelEvent e )
	{
		if ( !_isOpen )
			return;

		// Consume Escape so closing inventory does not also open the engine pause menu.
		Input.EscapePressed = false;
		_menuController?.RequestCloseFromEscape();
	}

	public override void OnButtonEvent( ButtonEvent e )
	{
		base.OnButtonEvent( e );

		if ( !_isOpen || !e.Pressed )
			return;

		if ( e.Button == "escape" )
		{
			Input.EscapePressed = false;
			_menuController?.RequestCloseFromEscape();
		}
	}
}
