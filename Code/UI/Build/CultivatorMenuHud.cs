using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Center-screen seed picker for the cultivator (Attack2 with it out; Mark 2026-11-30: "kinda like the build menu with all seed
/// entries listed (if theyve been picked up before)"). The build menu's frame: a fixed grid window of
/// <see cref="BuildMenuHud.Columns"/> tiles a row behind the theme scrollbar, so the panel is one size however many seeds there
/// are. A tile is a sowable seed this player has ever had (<see cref="ToolCultivator.ListSeeds"/>) with its bag + hotbar count;
/// an empty one is dimmed but can still be picked. Click picks the seed and closes; Escape closes; right-click or a click beside
/// the panel closes and puts the seed away (the wheel goes back to swapping items).
/// </summary>
public sealed class CultivatorMenuHud
{
	const float Scale = BuildMenuHud.Scale;
	const float SlotSize = BuildMenuHud.SlotSize;
	const float SlotGap = BuildMenuHud.SlotGap;
	const int Columns = BuildMenuHud.Columns;
	const float GridPad = BuildMenuHud.GridPad;
	const float RowPitch = BuildMenuHud.RowPitch;
	/// <summary>Rows the grid window shows; more seeds scroll (the build menu shows four, seeds are fewer).</summary>
	const int VisibleRows = 3;
	const float GridViewHeight = VisibleRows * SlotSize + ( VisibleRows - 1 ) * SlotGap + GridPad * 2f + 6f;
	const float CountRefreshSeconds = 0.25f;

	readonly PlayerEquipment _equipment;
	readonly List<SeedSlotUi> _slots = new();
	readonly List<ResourceDefinitionData> _seedScratch = new();

	BuildMenuInputOverlay _overlay;
	Panel _panelRoot;
	Label _subtitle;
	UiScrollView _scroll;
	Panel _grid;
	Label _emptyLabel;
	Label _detailName;
	Label _detailText;
	ToolCultivator _boundTool;
	string _hoveredSeedId;
	int _builtVersion = -1;
	double _nextCountRefresh;
	/// <summary>Polled wheel carried between frames (smooth wheels spread one notch over several frames).</summary>
	float _wheelAccumulator;
	float _lastPanelWheelTime = -1f;
	float _lastPolledWheelTime = -1f;
	/// <summary>A notch that reached the grid by one route keeps the other route out this long.</summary>
	const float WheelRouteHoldSeconds = 0.1f;

	public CultivatorMenuHud( PlayerEquipment equipment ) => _equipment = equipment;

	public void Tick()
	{
		var tool = ResolveTool();
		if ( tool is null || !tool.IsMenuOpen || _grid is null )
		{
			_wheelAccumulator = 0f;
			return;
		}

		if ( _builtVersion != ListVersion )
			RebuildSlots();

		if ( Time.NowDouble >= _nextCountRefresh )
			RefreshCounts();

		PollHoveredSlot();
		PollMouseWheel();
	}

	/// <summary>
	/// Same as <see cref="BuildMenuHud"/>: the picker runs on the OS cursor (MouseVisibility.Auto), where the wheel never
	/// reaches the tiles' OnMouseWheel, so it is read here every frame the menu is open: gameplay Input.MouseWheel, else
	/// the MenuScrollUp / MenuScrollDown bindings.
	/// </summary>
	void PollMouseWheel()
	{
		if ( _scroll is null )
			return;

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

		if ( step == 0 || RealTime.Now - _lastPanelWheelTime < WheelRouteHoldSeconds )
			return;

		_lastPolledWheelTime = RealTime.Now;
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

	/// <summary>Rebuilds when the resource catalog or the player's item history (or Show all recipes) changes.</summary>
	static int ListVersion => ResourceDefinitionCatalog.All.Count ^ (RecipeKnowledge.ListVersion << 8);

	public void Build( Panel hudRoot )
	{
		if ( _equipment is null || hudRoot is null )
			return;

		_overlay = new BuildMenuInputOverlay { Parent = hudRoot };
		_overlay.Bind( _equipment );
		_overlay.EscapeRequested = () => ResolveTool()?.SetMenuOpen( false );
		_overlay.DismissRequested = () => ResolveTool()?.CloseMenuAndPutAway();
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
		_panelRoot.Style.Set( "width", $"{BuildMenuHud.PanelWidth}px" );
		_panelRoot.Style.PaddingLeft = Length.Pixels( 16f * Scale );
		_panelRoot.Style.PaddingRight = Length.Pixels( 16f * Scale );
		_panelRoot.Style.PaddingTop = Length.Pixels( 14f * Scale );
		_panelRoot.Style.PaddingBottom = Length.Pixels( 14f * Scale );
		UiStyle.Surface( _panelRoot, UiSurface.Frame );
		_panelRoot.Style.Set( "pointer-events", "auto" );

		UiStyle.AddTitle( _panelRoot, "Cultivator", BuildMenuHud.TitleFontSize );

		_subtitle = new Label { Parent = _panelRoot };
		UiStyle.Text( _subtitle, UiText.Secondary, BuildMenuHud.BodyFontSize );
		_subtitle.Style.Set( "text-align", "center" );

		_scroll = new UiScrollView { Parent = _panelRoot, OsCursor = true, RowPitch = RowPitch };
		_scroll.Style.Set( "width", "100%" );
		_scroll.Style.Height = Length.Pixels( GridViewHeight );
		_scroll.Style.MinHeight = Length.Pixels( GridViewHeight );
		_scroll.Style.MaxHeight = Length.Pixels( GridViewHeight );
		_scroll.Scrolled = UpdateSlotHittability;
		_scroll.PanelWheelHandler = OnPanelWheel;

		_grid = _scroll.Content;
		_grid.Style.Set( "flex-direction", "column" );
		_grid.Style.Set( "align-items", "center" );
		_grid.Style.Set( "gap", $"{SlotGap}px" );
		_grid.Style.Set( "padding", $"{GridPad}px" );

		var detailRoot = new Panel { Parent = _panelRoot };
		detailRoot.Style.Set( "flex-direction", "column" );
		detailRoot.Style.Set( "align-items", "center" );
		detailRoot.Style.Set( "justify-content", "center" );
		detailRoot.Style.Set( "gap", $"{4f * Scale}px" );
		detailRoot.Style.Set( "width", "100%" );
		detailRoot.Style.Set( "height", $"{BuildMenuHud.DetailPanelHeight}px" );
		detailRoot.Style.Set( "min-height", $"{BuildMenuHud.DetailPanelHeight}px" );
		detailRoot.Style.Set( "flex-shrink", "0" );
		detailRoot.Style.Set( "overflow", "hidden" );
		UiStyle.Surface( detailRoot, UiSurface.Raised );

		_detailName = new Label { Parent = detailRoot };
		UiStyle.Text( _detailName, UiText.Value, BuildMenuHud.DetailNameFontSize );
		_detailName.Style.Set( "text-align", "center" );

		_detailText = new Label { Parent = detailRoot };
		UiStyle.Text( _detailText, UiText.Secondary, BuildMenuHud.BodyFontSize );
		_detailText.Style.Set( "text-align", "center" );
		_detailText.Style.Set( "white-space", "pre-line" );

		_equipment.EquipmentChanged += OnEquipmentChanged;
		RebindTool();
		OnMenuOpenChanged();
	}

	void RebuildSlots()
	{
		if ( _grid is null )
			return;

		_hoveredSeedId = null;
		_grid.DeleteChildren();
		_slots.Clear();
		_emptyLabel = null;

		ToolCultivator.ListSeeds( _seedScratch );
		Panel row = null;
		foreach ( var seed in _seedScratch )
		{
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
			if ( !MenuUiTextures.ApplyBackground( icon, ResourceCatalog.GetIconPath( seed.Id ) ) )
				icon.Style.BackgroundColor = ResourceDefinitionCatalog.ParseFallbackColor( seed.FallbackColor ).WithAlpha( 0.95f );

			var count = new Label { Parent = slotPanel };
			count.Style.Set( "position", "absolute" );
			count.Style.Set( "right", "3px" );
			count.Style.Set( "bottom", "1px" );
			UiStyle.CountBadge( count, InventoryMenuSection.CountFontSize );
			count.Style.Set( "pointer-events", "none" );

			var seedId = seed.Id;
			slotPanel.AddEventListener( "onclick", () => ResolveTool()?.SelectSeed( seedId ) );
			_slots.Add( new SeedSlotUi { Panel = slotPanel, Icon = icon, Count = count, SeedId = seedId, Data = seed } );
		}

		if ( _slots.Count == 0 )
		{
			_emptyLabel = new Label { Parent = _grid, Text = "No seeds found yet.\nPick seeds up from wild plants, or let a crop bolt to seed." };
			UiStyle.Text( _emptyLabel, UiText.Muted, BuildMenuHud.BodyFontSize );
			_emptyLabel.Style.Set( "text-align", "center" );
			_emptyLabel.Style.Set( "white-space", "pre-line" );
			_emptyLabel.Style.Set( "margin-top", $"{24f * Scale}px" );
		}

		_builtVersion = ListVersion;
		_scroll?.ScrollToTop();
		RefreshCounts();
		UpdateSlotHittability();
		UpdateSlotHighlights();
		UpdateDetailPanel();
	}

	void RefreshCounts()
	{
		_nextCountRefresh = Time.NowDouble + CountRefreshSeconds;
		var tool = ResolveTool();
		for ( var i = 0; i < _slots.Count; i++ )
		{
			var slot = _slots[i];
			var n = tool?.CountSeeds( slot.SeedId ) ?? 0;
			if ( n == slot.LastCount )
				continue;
			slot.LastCount = n;
			slot.Count.Text = n.ToString();
			// An empty seed stays listed (picked up before) but reads as spent.
			slot.Icon.Style.Set( "opacity", n > 0 ? "1" : "0.4" );
		}
		if ( _hoveredSeedId is null )
			UpdateDetailPanel();
	}

	void PollHoveredSlot()
	{
		SeedSlotUi hovered = null;
		for ( var i = 0; i < _slots.Count; i++ )
		{
			if ( _slots[i]?.Panel is { HasHovered: true } )
			{
				hovered = _slots[i];
				break;
			}
		}

		var id = hovered?.SeedId;
		if ( string.Equals( _hoveredSeedId, id, StringComparison.OrdinalIgnoreCase ) )
			return;
		_hoveredSeedId = id;
		UpdateSlotHighlights();
		UpdateDetailPanel();
	}

	ToolCultivator ResolveTool() => _equipment?.GetActiveTool<ToolCultivator>();

	void RebindTool()
	{
		if ( _boundTool is not null )
		{
			_boundTool.MenuOpenChanged -= OnMenuOpenChanged;
			_boundTool.SeedChanged -= OnSeedChanged;
		}
		_boundTool = ResolveTool();
		if ( _boundTool is null )
			return;
		_boundTool.MenuOpenChanged += OnMenuOpenChanged;
		_boundTool.SeedChanged += OnSeedChanged;
	}

	void OnEquipmentChanged()
	{
		RebindTool();
		OnMenuOpenChanged();
	}

	void OnSeedChanged()
	{
		UpdateSlotHighlights();
		UpdateDetailPanel();
	}

	void OnMenuOpenChanged()
	{
		var tool = ResolveTool();
		var visible = tool is not null && tool.IsMenuOpen;
		if ( visible )
		{
			RebindTool();
			if ( _builtVersion != ListVersion )
				RebuildSlots();
			else
				RefreshCounts();
		}

		_overlay?.SetOpen( visible );
		_panelRoot?.Style.Set( "display", visible ? "flex" : "none" );
		_hoveredSeedId = null;
		if ( _subtitle is not null && tool is not null )
		{
			var n = tool.SowCount;
			_subtitle.Text = n > 1
				? $"Plants {n} seeds a click in a row - scroll turns them round the middle one"
				: "Plants one seed a click - scroll turns the plant";
		}
		UpdateSlotHighlights();
		UpdateDetailPanel();
	}

	/// <summary>The hovered tile lifts; the seed the cultivator holds keeps the theme's selected frame.</summary>
	void UpdateSlotHighlights()
	{
		var selected = ResolveTool()?.SelectedSeedId;
		for ( var i = 0; i < _slots.Count; i++ )
		{
			var slot = _slots[i];
			if ( slot?.Panel is null )
				continue;
			var isHovered = string.Equals( slot.SeedId, _hoveredSeedId, StringComparison.OrdinalIgnoreCase );
			var isSelected = !string.IsNullOrEmpty( selected ) && string.Equals( slot.SeedId, selected, StringComparison.OrdinalIgnoreCase );
			UiStyle.SetSlotState( slot.Panel, isHovered ? UiSlotState.Hover : isSelected ? UiSlotState.Selected : UiSlotState.Idle );
			slot.Panel.Style.Set( "transform", isHovered ? "scale(1.08)" : "scale(1)" );
		}
	}

	void UpdateDetailPanel()
	{
		if ( _detailName is null || _detailText is null )
			return;

		var tool = ResolveTool();
		var id = _hoveredSeedId ?? tool?.SelectedSeedId;
		if ( string.IsNullOrEmpty( id ) || !ResourceDefinitionCatalog.TryGet( id, out var seed ) )
		{
			_detailName.Text = _slots.Count > 0 ? "Pick a seed" : "No seeds";
			_detailText.Text = "Seeds come straight out of your bag - no need to hold them.";
			return;
		}

		var have = tool?.CountSeeds( id ) ?? 0;
		var name = ResourceCatalog.Resolve( id ).DisplayName;
		_detailName.Text = _hoveredSeedId is null ? $"Holding: {name}" : name;
		var grows = seed.Seed is { } s && !string.IsNullOrWhiteSpace( s.PlantName ) ? $"Grows {s.PlantName}" + (s.IsBush ? " (a bush: picks again)" : string.Empty) : string.Empty;
		_detailText.Text = $"In your bag: {have}\n{grows}".TrimEnd();
	}

	/// <summary>Only rows fully inside the grid window take the mouse (the build menu's rule); runs on scroll and rebuild.</summary>
	void UpdateSlotHittability()
	{
		if ( _scroll is null || _grid is null )
			return;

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
			panel.Style.Set( "pointer-events", _scroll.IsBandFullyVisible( top, slotHeight ) ? "all" : "none" );
		}
	}

	/// <summary>Wheel anywhere on the picker scrolls the grid (the tiles would otherwise swallow it).</summary>
	sealed class WheelForwardPanel : Panel
	{
		public CultivatorMenuHud Owner { get; init; }

		public override void OnMouseWheel( Vector2 value ) => Owner?.OnPanelWheel( value );
	}

	sealed class SeedSlotUi
	{
		public Panel Panel;
		public Panel Icon;
		public Label Count;
		public string SeedId;
		public ResourceDefinitionData Data;
		public int LastCount = -1;
	}
}
