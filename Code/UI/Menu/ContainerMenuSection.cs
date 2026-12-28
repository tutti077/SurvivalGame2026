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
/// The Upgrades tab lists <see cref="ShipUpgradeCatalog"/> (Mark: "under the upgrades tab we can pay more resources to add
/// upgrades to our ship"): each row's name, what it does, its cost against what the player carries, and a Buy button that
/// asks the host (<see cref="Vehicle.RequestBuyShipUpgrade"/>).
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
	Vehicle _boundVehicle;
	readonly List<UpgradeRowUi> _upgradeRows = new();
	int _builtUpgradeRevision = -1;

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

	/// <summary>The Upgrades tab's list; its rows are built from the catalog when a ship is bound (<see cref="RebuildUpgradeRows"/>).</summary>
	void BuildUpgradesPanel()
	{
		_upgradesPanel = new Panel { Parent = _sectionRoot };
		_upgradesPanel.Style.Set( "flex-direction", "column" );
		_upgradesPanel.Style.Set( "gap", $"{InventoryMenuSection.SlotGap}px" );
		_upgradesPanel.Style.Set( "flex-shrink", "0" );
	}

	const float UpgradeDetailFontSize = InventoryMenuSection.CountFontSize * 0.85f;
	const float UpgradeButtonWidth = 74f * InventoryMenuSection.Scale;

	/// <summary>One row per upgrade in file order: name (and a cosmetic tag), what it does, the cost line, and the Buy button.</summary>
	void RebuildUpgradeRows()
	{
		if ( _upgradesPanel is null )
			return;

		_upgradesPanel.DeleteChildren( true );
		_upgradeRows.Clear();
		_builtUpgradeRevision = ShipUpgradeCatalog.Revision;

		foreach ( var upgrade in ShipUpgradeCatalog.All )
		{
			// Each ship has its own list (the Skiff's raised sides mean nothing on the Barge): ship_upgrades.json "ships".
			if ( _boundVehicle is { IsValid: true } ship && !ship.ShipUpgradeFits( upgrade ) )
				continue;

			var row = new Panel { Parent = _upgradesPanel };
			row.Style.Set( "flex-direction", "row" );
			row.Style.Set( "align-items", "center" );
			row.Style.Set( "flex-shrink", "0" );
			row.Style.Set( "padding-left", "10px" );
			row.Style.Set( "padding-right", "10px" );
			row.Style.Set( "padding-top", "6px" );
			row.Style.Set( "padding-bottom", "6px" );
			row.Style.Set( "gap", "8px" );
			row.Style.Set( "pointer-events", "none" );
			UiStyle.Slot( row );

			var text = new Panel { Parent = row };
			text.Style.Set( "flex-direction", "column" );
			text.Style.Set( "flex-grow", "1" );
			text.Style.Set( "flex-shrink", "1" );
			text.Style.Set( "min-width", "0" );
			text.Style.Set( "pointer-events", "none" );

			var name = new Label { Parent = text, Text = upgrade.IsCosmetic ? $"{upgrade.DisplayName} · cosmetic" : upgrade.DisplayName };
			UiStyle.Text( name, UiText.Body, CraftingMenuSection.SectionEntryFontSize );
			var detail = new Label { Parent = text, Text = upgrade.Description ?? string.Empty };
			UiStyle.Text( detail, UiText.Secondary, UpgradeDetailFontSize );
			var cost = new Label { Parent = text };
			UiStyle.Text( cost, UiText.Muted, UpgradeDetailFontSize );

			var button = new Panel { Parent = row };
			button.Style.Width = Length.Pixels( UpgradeButtonWidth );
			button.Style.Height = Length.Pixels( TabHeight * 0.8f );
			button.Style.Set( "flex-shrink", "0" );
			button.Style.Set( "pointer-events", "none" );
			UiStyle.Button( button );
			var buttonLabel = new Label { Parent = button, Text = "Buy" };
			UiStyle.ButtonLabel( buttonLabel, UiButton.Default, InventoryMenuSection.CountFontSize );

			_upgradeRows.Add( new UpgradeRowUi( upgrade, row, detail, cost, button, buttonLabel ) );
		}

		if ( _upgradeRows.Count == 0 )
		{
			var none = new Label { Parent = _upgradesPanel, Text = "No upgrades" };
			UiStyle.Text( none, UiText.Muted, CraftingMenuSection.SectionEntryFontSize );
			none.Style.Set( "align-self", "center" );
		}
	}

	/// <summary>Each row's state for the local player: owned, locked behind another upgrade, short of the cost, or for sale.</summary>
	void RefreshUpgradeRows()
	{
		if ( _boundVehicle is null || !_boundVehicle.IsValid() )
			return;
		if ( _builtUpgradeRevision != ShipUpgradeCatalog.Revision )
			RebuildUpgradeRows();

		var buyer = _interaction?.Components.Get<PlayerInventory>();
		foreach ( var ui in _upgradeRows )
		{
			var upgrade = ui.Upgrade;
			var state = _boundVehicle.GetShipUpgradeState( upgrade, buyer );

			var costText = CostText( upgrade, buyer );
			var detailText = state == ShipUpgradeState.Locked && ShipUpgradeCatalog.TryGet( upgrade.Requires, out var needed )
				? $"Needs {needed.DisplayName} first"
				: upgrade.Description ?? string.Empty;
			var key = $"{state}|{costText}|{detailText}";
			if ( ui.LastKey == key )
				continue;
			ui.LastKey = key;
			ui.State = state;

			ui.Detail.Text = detailText;
			ui.Cost.Text = state == ShipUpgradeState.Owned ? string.Empty : costText;
			ui.Cost.Style.Set( "display", state == ShipUpgradeState.Owned || costText.Length == 0 ? "none" : "flex" );
			UiStyle.Text( ui.Cost, UiText.Muted, UpgradeDetailFontSize );
			if ( state == ShipUpgradeState.CannotAfford )
				ui.Cost.Style.FontColor = UiStyle.StatusColor( false );

			UiStyle.SetSlotState( ui.Row, state switch
			{
				ShipUpgradeState.Owned => UiSlotState.Active,
				ShipUpgradeState.Locked => UiSlotState.Locked,
				_ => UiSlotState.Idle,
			} );

			var kind = state == ShipUpgradeState.Available ? UiButton.Primary : UiButton.Default;
			UiStyle.SetButtonState( ui.Button, kind, hovered: false, pressed: false, disabled: state != ShipUpgradeState.Available );
			ui.ButtonLabel.Text = state switch
			{
				ShipUpgradeState.Owned => "Owned",
				ShipUpgradeState.Locked => "Locked",
				_ => "Buy",
			};
		}
	}

	/// <summary>"Wood 12/40 · Rope 10/10": what the player carries against each cost (just the amounts with Free Build on).</summary>
	static string CostText( ShipUpgradeDefinition upgrade, PlayerInventory buyer )
	{
		var parts = new List<string>();
		foreach ( var cost in upgrade.Costs )
		{
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) || cost.Amount <= 0 )
				continue;

			var name = ResourceCatalog.Resolve( cost.ResourceId ).DisplayName;
			parts.Add( buyer is { IsValid: true } && !BuildSettings.FreeBuild
				? $"{name} {Math.Min( buyer.CountResource( cost.ResourceId ), cost.Amount )}/{cost.Amount}"
				: $"{name} {cost.Amount}" );
		}

		return string.Join( " · ", parts );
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
		if ( upgrades )
			RefreshUpgradeRows();
	}

	/// <summary>Soft-cursor Attack1 on the inventory page: a press on the Hull Inventory / Upgrades tab switches to it.</summary>
	public bool TryPressAtScreen( Vector2 screenPos )
	{
		if ( !_hasShipTabs || !_menuOpen || !_panelVisible || _boundContainer is null || !_boundContainer.IsValid() )
			return false;

		bool? upgrades = InventoryScreenPointer.PanelBoxContainsScreen( _hullTab, screenPos ) ? false
			: InventoryScreenPointer.PanelBoxContainsScreen( _upgradesTab, screenPos ) ? true
			: null;
		if ( upgrades is not null )
		{
			_showingUpgrades = upgrades.Value;
			ApplyTabs();
			return true;
		}

		if ( !_showingUpgrades || _boundVehicle is null || !_boundVehicle.IsValid() )
			return false;

		// A Buy button: the host checks reach, the requirement and the cost again, and takes the payment.
		foreach ( var ui in _upgradeRows )
		{
			if ( !InventoryScreenPointer.PanelBoxContainsScreen( ui.Button, screenPos ) )
				continue;
			if ( ui.State == ShipUpgradeState.Available )
				_boundVehicle.RequestBuyShipUpgrade( _interaction?.GameObject, ui.Upgrade.Id );
			return true;
		}

		// Anywhere else on the list does nothing (there are no slots under it).
		return InventoryScreenPointer.PanelBoxContainsScreen( _upgradesPanel, screenPos );
	}

	/// <summary>Rebind to the opened container (or null on close); rebuilds the grid when dimensions change.</summary>
	public void BindContainer( ContainerInventory container )
	{
		if ( _boundContainer == container )
			return;

		if ( _boundContainer is not null )
			_boundContainer.ContentsChanged -= Refresh;

		_boundContainer = container;
		_boundVehicle = _boundContainer is not null ? Vehicle.FindOnHierarchy( _boundContainer.GameObject ) : null;
		_hasShipTabs = _boundVehicle is { HasShipUpgrades: true };
		_showingUpgrades = false;
		if ( _hasShipTabs )
			RebuildUpgradeRows();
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
		_upgradesPanel.Style.Set( "min-height", UiStyle.Px( rows * InventoryMenuSection.SlotSize + ( rows - 1 ) * InventoryMenuSection.SlotGap ) );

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

		// A Bigger Hull upgrade grows the hold while it is open (Vehicle.Upgrades.cs): rebuild the grid at the new size.
		EnsureGridMatchesContainer();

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

	/// <summary>The Upgrades tab follows the synced upgrade list and what the player carries (cheap: a row only restyles when its text or state changes).</summary>
	public void TickMenu( bool menuOpen )
	{
		if ( menuOpen && _panelVisible && _hasShipTabs && _showingUpgrades )
			RefreshUpgradeRows();
	}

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

	sealed class UpgradeRowUi
	{
		public ShipUpgradeDefinition Upgrade { get; }
		public Panel Row { get; }
		public Label Detail { get; }
		public Label Cost { get; }
		public Panel Button { get; }
		public Label ButtonLabel { get; }
		public ShipUpgradeState State { get; set; } = ShipUpgradeState.Locked;
		public string LastKey { get; set; }

		public UpgradeRowUi( ShipUpgradeDefinition upgrade, Panel row, Label detail, Label cost, Panel button, Label buttonLabel )
		{
			Upgrade = upgrade;
			Row = row;
			Detail = detail;
			Cost = cost;
			Button = button;
			ButtonLabel = buttonLabel;
		}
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
