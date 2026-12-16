using System;
using System.Collections.Generic;
using System.Text;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>Center-screen build piece picker (not a tab on the main game menu).</summary>
public sealed class BuildMenuHud
{
	public const float Scale = InventoryMenuSection.Scale;
	public const float SlotSize = InventoryMenuSection.SlotSize;
	public const float SlotGap = InventoryMenuSection.SlotGap;
	public const float TitleFontSize = CraftingMenuSection.CraftingTitleFontSize;
	public const float BodyFontSize = CraftingMenuSection.SectionEntryFontSize;
	public const float DetailNameFontSize = CraftingMenuSection.ItemNameFontSize;
	public const int Columns = 8;
	/// <summary>
	/// Rows the grid window shows. The picker is the same size on every tab (Mark 2026-11-30); a tab
	/// with more pieces scrolls in whole rows behind the scrollbar instead of growing the panel.
	/// </summary>
	public const int VisibleRows = 4;
	/// <summary>Inset of the slots inside the grid window — room for the hovered tile's 1.08 lift.</summary>
	public const float GridPad = 6f;
	public const float RowPitch = SlotSize + SlotGap;
	/// <summary>
	/// The UI rounds every tile and gap up to whole screen pixels, so at a 0.9 or 0.5 scale a row of eight
	/// is up to ~3 % longer and a row ~3 % taller than the design numbers. The grid window keeps this much
	/// spare room so eight tiles and four rows still fit at any window size.
	/// </summary>
	const float RoundingSlackWidth = 24f;
	const float RoundingSlackHeight = 6f;
	public const float GridWidth = Columns * SlotSize + ( Columns - 1 ) * SlotGap + GridPad * 2f + RoundingSlackWidth;
	public const float GridViewHeight = VisibleRows * SlotSize + ( VisibleRows - 1 ) * SlotGap + GridPad * 2f + RoundingSlackHeight;

	public const float DetailPanelHeight = 72f * Scale;
	/// <summary>Grid window + scrollbar + the frame's side padding.</summary>
	public const float PanelWidth = GridWidth + UiScrollView.BarWidth + UiScrollView.BarGap + 32f * Scale;

	readonly PlayerEquipment _equipment;
	readonly List<PieceSlotUi> _slots = new();

	BuildMenuInputOverlay _overlay;
	Panel _panelRoot;
	UiScrollView _scroll;
	Panel _grid;
	Panel _detailRoot;
	Label _detailName;
	Label _detailCosts;
	Panel _blueprintToggleRow;
	Panel _blueprintToggleBox;
	Label _blueprintToggleCheck;
	Label _blueprintToggleLabel;
	ToolBuildHammer _boundHammer;
	string _hoveredPieceId;
	int _builtPieceContentVersion = -1;
	Panel _tabRow;
	readonly List<(string Id, Panel Button)> _tabButtons = new();
	string _activeTab = BuildMenuTabs.All;
	/// <summary>Polled wheel carried between frames: smooth / high-resolution wheels spread one notch over several frames.</summary>
	float _wheelAccumulator;
	float _lastPanelWheelTime = -1f;
	float _lastPolledWheelTime = -1f;
	/// <summary>A notch that reached the grid by one route keeps the other route out this long (same notch, two routes).</summary>
	const float WheelRouteHoldSeconds = 0.1f;

	public BuildMenuHud( PlayerEquipment equipment ) => _equipment = equipment;

	public void Tick()
	{
		EnsureSlotsMatchCatalog();
		PollHoveredSlot();
		PollMouseWheel();
	}

	/// <summary>
	/// The picker runs on the OS cursor (<see cref="BuildMenuInputOverlay"/> sets <see cref="MouseVisibility.Auto"/>), and in
	/// that mode the wheel never reached the tiles' <c>OnMouseWheel</c> — the game menu went Hidden + soft cursor for the same
	/// reason — so only the drag bar moved the grid. The wheel is read here every frame the picker is open, the game menu's
	/// way (<see cref="PlayerGameMenuController.FlushCapturedMenuMouseWheel"/>): gameplay <see cref="Input.MouseWheel"/>, else
	/// the MenuScrollUp / MenuScrollDown bindings (the wheel by default). The hotbar, the hammer's rotation and the camera
	/// zoom leave the wheel alone while the picker is open.
	/// </summary>
	void PollMouseWheel()
	{
		if ( _scroll is null )
			return;

		var hammer = ResolveBuildHammer();
		if ( hammer is null || !hammer.IsBuildMenuOpen )
		{
			_wheelAccumulator = 0f;
			return;
		}

		// Gameplay convention: positive y = wheel up. One detent = one step, the remainder carried (the hammer's rule).
		var wheel = Input.MouseWheel.y;
		var step = 0;
		_wheelAccumulator += wheel;
		var notches = (int)MathF.Truncate( _wheelAccumulator );
		if ( notches != 0 )
		{
			_wheelAccumulator -= notches;
			step = Math.Sign( notches );
		}
		else if ( MathF.Abs( wheel ) < 0.01f )
		{
			if ( GameInput.Pressed( "MenuScrollUp" ) )
				step = 1;
			else if ( GameInput.Pressed( "MenuScrollDown" ) )
				step = -1;
		}

		if ( step == 0 )
			return;

		// The same notch may also arrive as a panel wheel event: the route that took it first keeps it.
		if ( RealTime.Now - _lastPanelWheelTime < WheelRouteHoldSeconds )
			return;

		_lastPolledWheelTime = RealTime.Now;
		// Panel convention: positive = down, so wheel up scrolls toward the first rows. A notch moves whole rows (RowPitch).
		_scroll.ApplyWheel( new Vector2( 0f, -step ) );
	}

	/// <summary>Panel wheel event over the picker (tiles, frame, grid window, bar).</summary>
	void OnPanelWheel( Vector2 value )
	{
		if ( _scroll is null || RealTime.Now - _lastPolledWheelTime < WheelRouteHoldSeconds )
			return;

		_lastPanelWheelTime = RealTime.Now;
		_scroll.ApplyWheel( value );
	}

	/// <summary>
	/// Hover is polled rather than event-driven. Mouse-out bubbles from a slot up to the grid, so
	/// the grid's own handler cleared the hover again the moment the pointer crossed between two
	/// slots — the name panel and highlight never settled on anything.
	/// </summary>
	void PollHoveredSlot()
	{
		if ( _grid is null )
			return;

		var hammer = ResolveBuildHammer();
		if ( hammer is null || !hammer.IsBuildMenuOpen )
			return;

		PieceSlotUi hovered = null;
		for ( var i = 0; i < _slots.Count; i++ )
		{
			var slot = _slots[i];
			if ( slot?.Panel is null || !slot.Panel.HasHovered )
				continue;

			hovered = slot;
			break;
		}

		SetHoveredSlot( hovered );
	}

	public void Build( Panel hudRoot )
	{
		if ( _equipment is null || hudRoot is null )
			return;

		_overlay = new BuildMenuInputOverlay { Parent = hudRoot };
		_overlay.Bind( _equipment );
		_overlay.EscapeRequested = () => ResolveBuildHammer()?.SetBuildMenuOpen( false );
		_overlay.DismissRequested = () => ResolveBuildHammer()?.CloseBuildMenuAndPutAway();
		_overlay.ButtonInput = PanelInputType.UI;
		_overlay.Style.Set( "position", "absolute" );
		_overlay.Style.Set( "left", "0" );
		_overlay.Style.Set( "top", "0" );
		_overlay.Style.Set( "width", "100%" );
		_overlay.Style.Set( "height", "100%" );
		_overlay.Style.Set( "z-index", "3500" );
		_overlay.Style.Set( "display", "none" );
		_overlay.Style.Set( "pointer-events", "none" );
		_overlay.SetOpen( false );

		_panelRoot = new WheelForwardPanel { Parent = _overlay, Owner = this };
		_panelRoot.Style.Set( "position", "absolute" );
		_panelRoot.Style.Set( "left", "50%" );
		_panelRoot.Style.Set( "top", "50%" );
		_panelRoot.Style.Set( "transform", "translate(-50%, -50%)" );
		_panelRoot.Style.Set( "flex-direction", "column" );
		_panelRoot.Style.Set( "align-items", "stretch" );
		_panelRoot.Style.Set( "gap", $"{8f * Scale}px" );
		_panelRoot.Style.Set( "width", $"{PanelWidth}px" );
		_panelRoot.Style.PaddingLeft = Length.Pixels( 16f * Scale );
		_panelRoot.Style.PaddingRight = Length.Pixels( 16f * Scale );
		_panelRoot.Style.PaddingTop = Length.Pixels( 14f * Scale );
		_panelRoot.Style.PaddingBottom = Length.Pixels( 14f * Scale );
		UiStyle.Surface( _panelRoot, UiSurface.Frame );
		_panelRoot.Style.Set( "pointer-events", "auto" );

		UiStyle.AddTitle( _panelRoot, "Build", TitleFontSize );

		// Tabs (Mark 2026-11-10, prompt 30): All / Crafting / Building / Furniture / Vehicles, from each piece's "tab".
		_tabRow = new Panel { Parent = _panelRoot };
		_tabRow.Style.Set( "flex-direction", "row" );
		_tabRow.Style.Set( "justify-content", "center" );
		_tabRow.Style.Set( "gap", $"{6f * Scale}px" );
		_tabButtons.Clear();
		foreach ( var (id, title) in BuildMenuTabs.Order )
		{
			var button = new Panel { Parent = _tabRow };
			button.Style.Set( "padding-left", $"{14f * Scale}px" );
			button.Style.Set( "padding-right", $"{14f * Scale}px" );
			button.Style.Set( "padding-top", $"{5f * Scale}px" );
			button.Style.Set( "padding-bottom", $"{5f * Scale}px" );
			button.Style.Set( "pointer-events", "auto" );
			button.Style.Set( "cursor", "pointer" );
			button.Style.Set( "flex-shrink", "0" );
			UiStyle.Tab( button, false );
			var label = new Label { Parent = button, Text = title };
			UiStyle.Text( label, UiText.Value, BodyFontSize );
			label.Style.Set( "pointer-events", "none" );
			label.Style.Set( "white-space", "nowrap" );
			var tabId = id;
			button.AddEventListener( "onclick", () => SetActiveTab( tabId ) );
			_tabButtons.Add( (id, button) );
		}
		UpdateTabVisual();

		_blueprintToggleRow = new Panel { Parent = _panelRoot };
		_blueprintToggleRow.Style.Set( "flex-direction", "row" );
		_blueprintToggleRow.Style.Set( "align-items", "center" );
		_blueprintToggleRow.Style.Set( "gap", $"{6f * Scale}px" );
		_blueprintToggleRow.AddEventListener( "onclick", () => ResolveBuildHammer()?.ToggleBlueprintMode() );

		_blueprintToggleBox = new Panel { Parent = _blueprintToggleRow };
		_blueprintToggleBox.Style.Width = Length.Pixels( 18f * Scale );
		_blueprintToggleBox.Style.Height = Length.Pixels( 18f * Scale );
		UiStyle.Slot( _blueprintToggleBox );
		_blueprintToggleBox.Style.Set( "align-items", "center" );
		_blueprintToggleBox.Style.Set( "justify-content", "center" );

		_blueprintToggleCheck = new Label { Parent = _blueprintToggleBox, Text = "✓" };
		UiStyle.Text( _blueprintToggleCheck, UiText.Accent, 14f * Scale );
		_blueprintToggleCheck.Style.Set( "display", "none" );

		_blueprintToggleLabel = new Label { Parent = _blueprintToggleRow, Text = "Blueprint mode: ON" };
		UiStyle.Text( _blueprintToggleLabel, UiText.Body, BodyFontSize );

		// Fixed grid window (VisibleRows high) with the theme scrollbar: the OS cursor is live here, so the bar
		// takes real mouse events; the wheel is polled in Tick (PollMouseWheel); rows outside the window are made unhittable.
		_scroll = new UiScrollView { Parent = _panelRoot, OsCursor = true, RowPitch = RowPitch };
		_scroll.Style.Set( "width", "100%" );
		_scroll.Style.Height = Length.Pixels( GridViewHeight );
		_scroll.Style.MinHeight = Length.Pixels( GridViewHeight );
		_scroll.Style.MaxHeight = Length.Pixels( GridViewHeight );
		_scroll.Scrolled = UpdateSlotHittability;
		_scroll.PanelWheelHandler = OnPanelWheel;

		// Explicit rows of Columns tiles (no flex-wrap): with pixel rounding a wrapped row dropped to seven.
		_grid = _scroll.Content;
		_grid.Style.Set( "flex-direction", "column" );
		_grid.Style.Set( "align-items", "center" );
		_grid.Style.Set( "gap", $"{SlotGap}px" );
		_grid.Style.Set( "padding", $"{GridPad}px" );

		_detailRoot = new Panel { Parent = _panelRoot };
		_detailRoot.Style.Set( "flex-direction", "column" );
		_detailRoot.Style.Set( "align-items", "center" );
		_detailRoot.Style.Set( "justify-content", "center" );
		_detailRoot.Style.Set( "gap", $"{4f * Scale}px" );
		_detailRoot.Style.Set( "width", "100%" );
		_detailRoot.Style.Set( "height", $"{DetailPanelHeight}px" );
		_detailRoot.Style.Set( "min-height", $"{DetailPanelHeight}px" );
		_detailRoot.Style.Set( "flex-shrink", "0" );
		_detailRoot.Style.Set( "overflow", "hidden" );
		UiStyle.Surface( _detailRoot, UiSurface.Raised );

		_detailName = new Label { Parent = _detailRoot };
		UiStyle.Text( _detailName, UiText.Value, DetailNameFontSize );
		_detailName.Style.Set( "text-align", "center" );

		_detailCosts = new Label { Parent = _detailRoot };
		UiStyle.Text( _detailCosts, UiText.Secondary, BodyFontSize );
		_detailCosts.Style.Set( "text-align", "center" );
		_detailCosts.Style.Set( "white-space", "pre-line" );

		UpdateDetailPanel( null );
		RebuildSlots();

		_equipment.EquipmentChanged += OnEquipmentChanged;
		RebindHammerEvents();
		OnBuildMenuOpenChanged();
		OnBlueprintModeChanged();
	}

	void EnsureSlotsMatchCatalog()
	{
		BuildPieceCatalog.EnsureLoaded();
		if ( _builtPieceContentVersion == PieceListVersion )
			return;

		RebuildSlots();
	}

	/// <summary>The grid rebuilds when the catalog or the player's known recipes change (RecipeKnowledge).</summary>
	static int PieceListVersion => BuildPieceCatalog.ContentVersion ^ (RecipeKnowledge.ListVersion << 10);

	void RebuildSlots()
	{
		if ( _grid is null )
			return;

		_hoveredPieceId = null;
		_grid.DeleteChildren();
		_slots.Clear();

		BuildPieceCatalog.EnsureLoaded();
		Panel row = null;
		foreach ( var piece in BuildPieceCatalog.All )
		{
			if ( piece is null || string.IsNullOrWhiteSpace( piece.Id ) )
				continue;
			if ( !BuildMenuTabs.Shows( piece, _activeTab ) || !RecipeKnowledge.IsListed( piece.Id ) )
				continue;

			if ( _slots.Count % Columns == 0 )
			{
				row = new WheelForwardPanel { Parent = _grid, Owner = this };
				row.Style.Set( "flex-direction", "row" );
				row.Style.Set( "flex-shrink", "0" );
				row.Style.Set( "gap", $"{SlotGap}px" );
			}

			var slotPanel = new WheelForwardPanel { Parent = row, Owner = this };
			slotPanel.Style.Width = Length.Pixels( SlotSize );
			slotPanel.Style.Height = Length.Pixels( SlotSize );
			slotPanel.Style.Set( "flex-shrink", "0" );
			UiStyle.Slot( slotPanel );
			slotPanel.Style.Set( "align-items", "center" );
			slotPanel.Style.Set( "justify-content", "center" );
			slotPanel.Style.Set( "cursor", "pointer" );
			slotPanel.Style.Set( "position", "relative" );

			var iconInset = 4f * Scale;
			var icon = new Panel { Parent = slotPanel };
			icon.Style.Set( "position", "absolute" );
			icon.Style.Set( "left", $"{iconInset}px" );
			icon.Style.Set( "top", $"{iconInset}px" );
			icon.Style.Set( "right", $"{iconInset}px" );
			icon.Style.Set( "bottom", $"{iconInset}px" );
			icon.Style.Set( "background-size", "contain" );
			icon.Style.Set( "background-position", "center" );
			icon.Style.Set( "background-repeat", "no-repeat" );
			icon.Style.Set( "pointer-events", "none" );

			var slotUi = new PieceSlotUi { Panel = slotPanel, Icon = icon, PieceId = piece.Id, Data = piece };

			var iconPath = piece.Icon;
			if ( !MenuUiTextures.ApplyBackground( icon, iconPath ) )
			{
				icon.Style.BackgroundColor = BuildPieceCatalog.ParseFallbackColor( piece.FallbackColor ).WithAlpha( 0.95f );
			}

			var pieceId = piece.Id;
			slotPanel.AddEventListener( "onclick", () =>
			{
				var hammer = ResolveBuildHammer();
				if ( hammer is null )
					return;

				hammer.SelectPiece( pieceId );
				hammer.SetBuildMenuOpen( false );
			} );

			_slots.Add( slotUi );
		}

		_builtPieceContentVersion = PieceListVersion;
		_scroll?.ScrollToTop();
		UpdateSlotHittability();
		UpdateSlotHighlights( null );
		UpdateDetailPanel( null );
		ApplyBlueprintModeUi();
	}

	void SetActiveTab( string tab )
	{
		if ( string.Equals( _activeTab, tab, StringComparison.OrdinalIgnoreCase ) )
			return;

		_activeTab = tab;
		UpdateTabVisual();
		RebuildSlots();
	}

	void UpdateTabVisual()
	{
		for ( var i = 0; i < _tabButtons.Count; i++ )
		{
			var (id, button) = _tabButtons[i];
			if ( button is null || !button.IsValid() )
				continue;
			var active = string.Equals( id, _activeTab, StringComparison.OrdinalIgnoreCase );
			UiStyle.Tab( button, active );
			button.Style.Set( "opacity", active ? "1" : "0.8" );
		}
	}

	void SetHoveredSlot( PieceSlotUi hovered )
	{
		var hoveredId = hovered?.PieceId;
		if ( string.Equals( _hoveredPieceId, hoveredId, StringComparison.OrdinalIgnoreCase ) )
			return;

		_hoveredPieceId = hoveredId;
		UpdateSlotHighlights( hovered );
		UpdateDetailPanel( hovered?.Data );
		ApplyBlueprintModeUi();
	}

	ToolBuildHammer ResolveBuildHammer() => _equipment?.GetActiveTool<ToolBuildHammer>();

	void RebindHammerEvents()
	{
		if ( _boundHammer is not null )
		{
			_boundHammer.BuildMenuOpenChanged -= OnBuildMenuOpenChanged;
			_boundHammer.BlueprintModeChanged -= OnBlueprintModeChanged;
		}

		_boundHammer = ResolveBuildHammer();
		if ( _boundHammer is null )
			return;

		_boundHammer.BuildMenuOpenChanged += OnBuildMenuOpenChanged;
		_boundHammer.BlueprintModeChanged += OnBlueprintModeChanged;
		ApplyBlueprintModeUi();
	}

	void OnEquipmentChanged()
	{
		RebindHammerEvents();
		OnBuildMenuOpenChanged();
	}

	void OnBuildMenuOpenChanged()
	{
		var hammer = ResolveBuildHammer();
		var visible = hammer is not null && hammer.IsBuildMenuOpen;

		if ( visible )
		{
			EnsureSlotsMatchCatalog();
			RebindHammerEvents();
		}

		_overlay?.SetOpen( visible );
		if ( _panelRoot is not null )
			_panelRoot.Style.Set( "display", visible ? "flex" : "none" );

		if ( visible )
		{
			// The piece the hammer already holds gets the selected frame the moment the menu opens.
			UpdateSlotHighlights( null );
			ApplyBlueprintModeUi();
		}
		else
		{
			_hoveredPieceId = null;
			UpdateSlotHighlights( null );
			UpdateDetailPanel( null );
		}
	}

	void OnBlueprintModeChanged() => ApplyBlueprintModeUi();

	void ApplyBlueprintModeUi()
	{
		var hammer = ResolveBuildHammer();
		var enabled = hammer?.BlueprintModeEnabled ?? true;
		var hideBlueprintToggle = hammer is not null && hammer.IsRepairMode
		                          || BuildPieceCatalog.TryGet( _hoveredPieceId, out var hovered )
		                          && hovered.IsRepairTool;

		// Hidden in place (never display:none) so the picker keeps one size whatever is hovered.
		if ( _blueprintToggleRow is not null )
		{
			_blueprintToggleRow.Style.Set( "opacity", hideBlueprintToggle ? "0" : "1" );
			_blueprintToggleRow.Style.Set( "pointer-events", hideBlueprintToggle ? "none" : "all" );
		}

		if ( _blueprintToggleLabel is not null )
			_blueprintToggleLabel.Text = enabled ? "Blueprint mode: ON" : "Blueprint mode: OFF";

		if ( _blueprintToggleBox is not null )
			UiStyle.SetSlotState( _blueprintToggleBox, enabled ? UiSlotState.Selected : UiSlotState.Idle );

		if ( _blueprintToggleCheck is not null )
			_blueprintToggleCheck.Style.Set( "display", enabled ? "flex" : "none" );
	}

	void UpdateSlotHighlights( PieceSlotUi hovered )
	{
		var selectedId = ResolveBuildHammer()?.SelectedPieceId;
		for ( var i = 0; i < _slots.Count; i++ )
		{
			var slot = _slots[i];
			if ( slot?.Panel is null )
				continue;

			// Theme slot states carry the colours; a border recolour alone was too subtle to read at
			// slot size, so the hovered tile still lifts.
			var isHovered = hovered is not null && slot == hovered;
			var isSelected = !string.IsNullOrEmpty( selectedId )
			                 && string.Equals( slot.PieceId, selectedId, StringComparison.OrdinalIgnoreCase );
			UiStyle.SetSlotState( slot.Panel, isHovered ? UiSlotState.Hover : isSelected ? UiSlotState.Selected : UiSlotState.Idle );
			slot.Panel.Style.Set( "transform", isHovered ? "scale(1.08)" : "scale(1)" );
		}
	}

	void UpdateDetailPanel( BuildPieceData piece )
	{
		if ( _detailRoot is null || _detailName is null || _detailCosts is null )
			return;

		if ( piece is null )
		{
			_detailName.Text = "Hover a piece";
			_detailCosts.Text = "Material costs appear here.";
			return;
		}

		_detailName.Text = piece.DisplayName ?? piece.Id;
		if ( piece.IsRepairTool )
		{
			_detailCosts.Text = BuildSettings.FreeBuild
				? "Click blueprint pieces to finish them.\nMaterials: Free build"
				: $"Click blueprint pieces to finish them.\n{FormatMaterialLines( piece )}";
			return;
		}

		_detailCosts.Text = FormatMaterialLines( piece );
	}

	/// <summary>"60 Wood, 10 Rope" for one cost list.</summary>
	static string FormatCostList( List<BuildPieceCost> costs )
	{
		var sb = new StringBuilder();
		for ( var i = 0; costs is not null && i < costs.Count; i++ )
		{
			var cost = costs[i];
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) || cost.Amount <= 0 )
				continue;
			if ( sb.Length > 0 )
				sb.Append( ", " );
			sb.Append( cost.Amount ).Append( ' ' ).Append( ResourceCatalog.Resolve( cost.ResourceId ).DisplayName );
		}

		return sb.Length == 0 ? "free" : sb.ToString();
	}

	static string FormatMaterialLines( BuildPieceData piece )
	{
		if ( BuildSettings.FreeBuild )
			return "Materials: Free build";

		// A vehicle is only laid down as a blueprint here; its parts are paid for one by one on the blueprint.
		if ( piece is { Vehicle: true } )
		{
			var vehicleLines = new StringBuilder();
			vehicleLines.AppendLine( "Places the blueprint (free). Parts are built on it:" );
			if ( piece.VehicleParts is { Count: > 0 } )
			{
				for ( var p = 0; p < piece.VehicleParts.Count; p++ )
				{
					var part = piece.VehicleParts[p];
					vehicleLines.Append( "  " ).Append( part.DisplayName ).Append( ": " ).AppendLine( FormatCostList( part.Costs ) );
				}
			}
			else
			{
				vehicleLines.Append( "  " ).Append( piece.DisplayName ).Append( ": " ).AppendLine( FormatCostList( piece.Costs ) );
			}

			return vehicleLines.ToString().TrimEnd();
		}

		if ( piece?.Costs is null || piece.Costs.Count == 0 )
			return "Materials: None";

		var sb = new StringBuilder();
		sb.AppendLine( "Materials:" );
		for ( var i = 0; i < piece.Costs.Count; i++ )
		{
			var cost = piece.Costs[i];
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) || cost.Amount <= 0 )
				continue;

			var resource = ResourceCatalog.Resolve( cost.ResourceId );
			sb.AppendLine( $"  {resource.DisplayName} x{cost.Amount}" );
		}

		return sb.ToString().TrimEnd();
	}

	/// <summary>
	/// Only the rows fully inside the grid window take the mouse — a row scrolled under the tabs or the
	/// detail block must not be hovered or clicked through them. Runs on scroll and rebuild, not per frame.
	/// </summary>
	void UpdateSlotHittability()
	{
		if ( _scroll is null )
			return;

		// Real row pitch and first-row offset off the laid-out tiles (relative to the grid box, so the
		// frame of lag after a scroll cancels out). Pixel rounding at small windows makes rows a little
		// taller than the nominal pitch; scroll snapping and this test both follow the measured one.
		var pitch = RowPitch;
		var firstTop = GridPad;
		var slotHeight = SlotSize;
		var scale = _scroll.ScaleToScreen > 0.001f ? _scroll.ScaleToScreen : 1f;
		var gridTop = _grid.Box.Rect.Top;
		if ( _slots.Count > Columns && _slots[0]?.Panel is { } first && _slots[Columns]?.Panel is { } below
		     && first.Box.Rect.Height > 1f && below.Box.Rect.Height > 1f )
		{
			pitch = ( below.Box.Rect.Top - first.Box.Rect.Top ) / scale;
			firstTop = ( first.Box.Rect.Top - gridTop ) / scale;
			slotHeight = first.Box.Rect.Height / scale;
			if ( MathF.Abs( pitch - _scroll.RowPitch ) > 0.05f )
				_scroll.RowPitch = pitch;
		}

		for ( var i = 0; i < _slots.Count; i++ )
		{
			var panel = _slots[i]?.Panel;
			if ( panel is null || !panel.IsValid() )
				continue;

			var top = firstTop + ( i / Columns ) * pitch;
			var hittable = _scroll.IsBandFullyVisible( top, slotHeight );
			panel.Style.Set( "pointer-events", hittable ? "all" : "none" );
		}
	}

	/// <summary>Wheel anywhere on the picker scrolls the grid (the tiles would otherwise swallow it).</summary>
	sealed class WheelForwardPanel : Panel
	{
		public BuildMenuHud Owner { get; init; }

		public override void OnMouseWheel( Vector2 value ) => Owner?.OnPanelWheel( value );
	}

	sealed class PieceSlotUi
	{
		public Panel Panel;
		public Panel Icon;
		public string PieceId;
		public BuildPieceData Data;
	}
}
