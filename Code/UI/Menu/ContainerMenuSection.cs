using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Left-column grid for the currently opened world container (chest, etc.) — mirrors
/// <see cref="InventoryMenuSection"/>. Slots render from the interaction's shared
/// <see cref="ContainerInventoryGridHost"/>, so all click modifiers work unchanged.
/// A vehicle with a hull net (<see cref="Vehicle.HasHullNet"/>, the Skiff) gets two tabs at the top, "Hull Inventory" (the
/// slots) and "Upgrades" (Mark 2026-12-16: "when you open the ship inventory it should have a tabs at the top for 'Hull
/// Inventory' and 'Upgrades'"). Tabs are soft-cursor hit rects (<see cref="TryPressAtScreen"/>), like the controls page.
/// </summary>
public sealed class ContainerMenuSection : IPlayerMenuSection
{
	public string SectionId => "container";

	readonly PlayerInventoryInteraction _interaction;
	readonly List<SlotUi> _slotUi = new();

	Panel _sectionRoot;
	Label _title;
	Panel _grid;
	bool _menuOpen;
	bool _panelVisible;
	int _builtSlotCount = -1;
	int _builtColumns = -1;
	ContainerInventory _boundContainer;
	Panel _tabRow;
	Panel _hullTab;
	Panel _upgradesTab;
	Panel _upgradesPanel;
	bool _hasShipTabs;
	bool _showingUpgrades;

	const float TabHeight = 34f * InventoryMenuSection.Scale;

	public ContainerMenuSection( PlayerInventoryInteraction interaction )
	{
		_interaction = interaction;
	}

	public void Build( Panel menuColumn )
	{
		_sectionRoot = new Panel { Parent = menuColumn };
		_sectionRoot.Style.Set( "position", "relative" );
		_sectionRoot.Style.Set( "z-index", "4" );
		_sectionRoot.Style.Set( "pointer-events", "auto" );
		_sectionRoot.Style.Set( "flex-direction", "column" );
		_sectionRoot.Style.Set( "align-items", "center" );
		_sectionRoot.Style.Set( "gap", $"{8f * InventoryMenuSection.Scale}px" );
		_sectionRoot.Style.Width = Length.Percent( 100 );

		_title = UiStyle.AddTitle( _sectionRoot, "Chest", InventoryMenuSection.TitleFontSize );

		_tabRow = new Panel { Parent = _sectionRoot };
		_tabRow.Style.Set( "flex-direction", "row" );
		_tabRow.Style.Set( "gap", $"{InventoryMenuSection.SlotGap}px" );
		_tabRow.Style.Set( "flex-shrink", "0" );
		_hullTab = AddTab( _tabRow, "Hull Inventory" );
		_upgradesTab = AddTab( _tabRow, "Upgrades" );

		_grid = new Panel { Parent = _sectionRoot };
		_grid.Style.Set( "flex-direction", "column" );
		_grid.Style.Set( "gap", $"{InventoryMenuSection.SlotGap}px" );

		BuildUpgradesPanel();
		ApplyTabs();
		UpdateVisibility();
	}

	static Panel AddTab( Panel row, string title )
	{
		var box = new Panel { Parent = row };
		box.Style.Height = Length.Pixels( TabHeight );
		box.Style.Set( "align-items", "center" );
		box.Style.Set( "justify-content", "center" );
		box.Style.Set( "flex-shrink", "0" );
		box.Style.Set( "pointer-events", "none" );
		var label = new Label { Parent = box, Text = title };
		UiStyle.Text( label, UiText.Body, CraftingMenuSection.SectionEntryFontSize );
		return box;
	}

	/// <summary>
	/// The Upgrades tab: Mark's five functional ship upgrades (2026-12-16), greyed out with "Coming soon". Their costs,
	/// looks and effects wait on Mark, so there is no cost line, no buy button and nothing happens yet.
	/// </summary>
	void BuildUpgradesPanel()
	{
		_upgradesPanel = new Panel { Parent = _sectionRoot };
		_upgradesPanel.Style.Set( "flex-direction", "column" );
		_upgradesPanel.Style.Set( "gap", $"{InventoryMenuSection.SlotGap}px" );
		_upgradesPanel.Style.Set( "flex-shrink", "0" );

		var note = new Label { Parent = _upgradesPanel, Text = "Coming soon" };
		UiStyle.Text( note, UiText.Accent, CraftingMenuSection.SectionEntryFontSize );
		note.Style.Set( "align-self", "center" );

		foreach ( var name in Vehicle.ShipUpgradeNames )
		{
			var row = new Panel { Parent = _upgradesPanel };
			row.Style.Set( "flex-direction", "row" );
			row.Style.Set( "align-items", "center" );
			row.Style.Set( "justify-content", "space-between" );
			row.Style.Height = Length.Pixels( TabHeight );
			row.Style.Set( "padding-left", "10px" );
			row.Style.Set( "padding-right", "10px" );
			row.Style.Set( "opacity", "0.5" );
			row.Style.Set( "pointer-events", "none" );
			UiStyle.Slot( row );
			UiStyle.SetSlotState( row, UiSlotState.Locked );

			var label = new Label { Parent = row, Text = name };
			UiStyle.Text( label, UiText.Muted, CraftingMenuSection.SectionEntryFontSize );
			var soon = new Label { Parent = row, Text = "Coming soon" };
			UiStyle.Text( soon, UiText.Muted, InventoryMenuSection.CountFontSize );
		}
	}

	void ApplyTabs()
	{
		if ( _tabRow is null )
			return;

		var upgrades = _hasShipTabs && _showingUpgrades;
		_tabRow.Style.Set( "display", _hasShipTabs ? "flex" : "none" );
		_grid.Style.Set( "display", upgrades ? "none" : "flex" );
		_upgradesPanel.Style.Set( "display", upgrades ? "flex" : "none" );
		UiStyle.Tab( _hullTab, !upgrades );
		UiStyle.Tab( _upgradesTab, upgrades );
	}

	/// <summary>Soft-cursor Attack1 on the inventory page: a press on the Hull Inventory / Upgrades tab switches to it.</summary>
	public bool TryPressAtScreen( Vector2 screenPos )
	{
		if ( !_hasShipTabs || !_menuOpen || !_panelVisible || _boundContainer is null || !_boundContainer.IsValid() )
			return false;

		bool? upgrades = InventoryScreenPointer.PanelBoxContainsScreen( _hullTab, screenPos ) ? false
			: InventoryScreenPointer.PanelBoxContainsScreen( _upgradesTab, screenPos ) ? true
			: null;
		if ( upgrades is null )
			return false;

		_showingUpgrades = upgrades.Value;
		ApplyTabs();
		return true;
	}

	/// <summary>Rebind to the opened container (or null on close); rebuilds the grid when dimensions change.</summary>
	public void BindContainer( ContainerInventory container )
	{
		if ( _boundContainer == container )
			return;

		if ( _boundContainer is not null )
			_boundContainer.ContentsChanged -= Refresh;

		_boundContainer = container;
		_hasShipTabs = _boundContainer is not null && Vehicle.FindOnHierarchy( _boundContainer.GameObject ) is { HasHullNet: true };
		_showingUpgrades = false;
		ApplyTabs();

		if ( _boundContainer is not null )
		{
			_boundContainer.ContentsChanged += Refresh;
			_title.Text = string.IsNullOrWhiteSpace( _boundContainer.DisplayName ) ? "Chest" : _boundContainer.DisplayName;
			EnsureGridMatchesContainer();
			Refresh();
		}

		UpdateVisibility();
	}

	void EnsureGridMatchesContainer()
	{
		if ( _grid is null || _boundContainer is null )
			return;

		var slotCount = Math.Max( 1, _boundContainer.SlotCount );
		var columns = Math.Max( 1, _boundContainer.Columns );
		if ( _builtSlotCount == slotCount && _builtColumns == columns )
			return;

		_grid.DeleteChildren( true );
		_slotUi.Clear();

		var gridHost = _interaction?.ContainerGrid;
		var rows = (int)Math.Ceiling( slotCount / (float)columns );
		var gridWidth = columns * InventoryMenuSection.SlotSize + (columns - 1) * InventoryMenuSection.SlotGap;
		_grid.Style.Width = Length.Pixels( gridWidth );
		_grid.Style.Set( "align-self", "center" );

		// Tabs split the grid's width; the Upgrades list takes the grid's place at its size, so the page does not jump.
		var tabWidth = ( gridWidth - InventoryMenuSection.SlotGap ) / 2f;
		_hullTab.Style.Width = Length.Pixels( tabWidth );
		_upgradesTab.Style.Width = Length.Pixels( tabWidth );
		_upgradesPanel.Style.Width = Length.Pixels( gridWidth );
		_upgradesPanel.Style.Height = Length.Pixels( rows * InventoryMenuSection.SlotSize + ( rows - 1 ) * InventoryMenuSection.SlotGap );

		var slotIndex = 0;
		for ( var row = 0; row < rows; row++ )
		{
			var rowPanel = new Panel { Parent = _grid };
			rowPanel.Style.Set( "flex-direction", "row" );
			rowPanel.Style.Set( "gap", $"{InventoryMenuSection.SlotGap}px" );
			rowPanel.Style.Set( "flex-shrink", "0" );

			for ( var col = 0; col < columns; col++ )
			{
				if ( slotIndex >= slotCount )
					break;

				var slotPanel = new InventorySlotPanel( slotIndex, gridHost, _interaction ) { Parent = rowPanel };
				slotPanel.Style.Width = Length.Pixels( InventoryMenuSection.SlotSize );
				slotPanel.Style.Height = Length.Pixels( InventoryMenuSection.SlotSize );
				slotPanel.Style.Set( "flex-shrink", "0" );
				slotPanel.Style.Set( "flex-grow", "0" );
				slotPanel.Style.Set( "position", "relative" );
				UiStyle.Slot( slotPanel );
				slotPanel.Style.Set( "pointer-events", "auto" );
				slotPanel.Style.Set( "z-index", "10" );

				if ( _boundContainer.IsSlotRestricted( slotIndex ) )
				{
					// Fuel tank / furnace input: amber (pending) frame and a label so it reads as "only this goes here".
					UiStyle.SetSlotState( slotPanel, UiSlotState.Pending );
					var tag = new Label { Parent = slotPanel, Text = _boundContainer.RestrictedSlotLabel ?? string.Empty };
					tag.Style.Set( "position", "absolute" );
					tag.Style.Set( "left", "0" );
					tag.Style.Set( "right", "0" );
					tag.Style.Set( "top", "2px" );
					tag.Style.Set( "text-align", "center" );
					UiStyle.Text( tag, UiText.Accent, InventoryMenuSection.CountFontSize );
					tag.Style.Set( "pointer-events", "none" );
				}

				_interaction?.RegisterSlot( slotPanel );
				_slotUi.Add( CreateSlotUi( slotPanel ) );
				slotIndex++;
			}
		}

		_builtSlotCount = slotCount;
		_builtColumns = columns;
	}

	public void Refresh()
	{
		var gridHost = _interaction?.ContainerGrid;
		if ( gridHost is null || !gridHost.IsActive )
			return;

		for ( var i = 0; i < _slotUi.Count; i++ )
			ApplySlot( _slotUi[i], gridHost.GetSlot( i ) );
	}

	public void SetMenuOpen( bool isOpen )
	{
		_menuOpen = isOpen;
		if ( isOpen )
		{
			ResourceDefinitionCatalog.EnsureLoaded();
			Refresh();
		}

		UpdateVisibility();
	}

	public void SetPanelVisible( bool visible )
	{
		_panelVisible = visible;
		UpdateVisibility();
	}

	public void TickMenu( bool menuOpen ) { }

	public void OnMenuGlobalMouseUp() { }

	void UpdateVisibility()
	{
		if ( _sectionRoot is null )
			return;

		var show = _menuOpen && _panelVisible && _boundContainer is not null && _boundContainer.IsValid();
		_sectionRoot.Style.Set( "display", show ? "flex" : "none" );
	}

	static SlotUi CreateSlotUi( Panel parent )
	{
		var inset = 4f * InventoryMenuSection.Scale;
		var icon = new Panel { Parent = parent };
		icon.Style.Set( "position", "absolute" );
		icon.Style.Set( "left", $"{inset}px" );
		icon.Style.Set( "top", $"{inset}px" );
		icon.Style.Set( "right", $"{inset}px" );
		icon.Style.Set( "bottom", $"{inset}px" );
		icon.Style.Set( "background-size", "contain" );
		icon.Style.Set( "background-repeat", "no-repeat" );
		icon.Style.Set( "background-position", "center" );
		icon.Style.Set( "display", "none" );
		icon.Style.Set( "pointer-events", "none" );

		var count = new Label { Parent = parent };
		count.Style.Set( "position", "absolute" );
		count.Style.Set( "right", "3px" );
		count.Style.Set( "bottom", "1px" );
		UiStyle.CountBadge( count, InventoryMenuSection.CountFontSize );
		count.Style.Set( "display", "none" );
		count.Style.Set( "pointer-events", "none" );

		return new SlotUi( icon, count );
	}

	void ApplySlot( SlotUi ui, InventorySlot slot )
	{
		var resourceId = slot.IsEmpty ? string.Empty : slot.ResourceId ?? string.Empty;
		var count = slot.IsEmpty ? 0 : slot.Count;

		var wear = slot.IsEmpty ? 0 : slot.Wear;
		var tier = slot.IsEmpty ? 0 : slot.Tier;
		var iconPath = slot.IsEmpty ? string.Empty : ResourceCatalog.GetIconPath( resourceId );
		if ( ui.LastResourceId == resourceId && ui.LastCount == count && ui.LastIconPath == iconPath
		     && ui.LastWear == wear && ui.LastTier == tier )
			return;

		ui.LastResourceId = resourceId;
		ui.LastCount = count;
		ui.LastIconPath = iconPath;
		ui.LastWear = wear;
		ui.LastTier = tier;
		ResourceCatalog.ApplyStackVisual( ui.IconPanel, ui.CountLabel, slot );
	}

	sealed class SlotUi
	{
		public Panel IconPanel { get; }
		public Label CountLabel { get; }
		public string LastResourceId { get; set; }
		public string LastIconPath { get; set; }
		public int LastCount { get; set; } = -1;
		public int LastWear { get; set; } = -1;
		public int LastTier { get; set; } = -1;

		public SlotUi( Panel iconPanel, Label countLabel )
		{
			IconPanel = iconPanel;
			CountLabel = countLabel;
		}
	}
}
