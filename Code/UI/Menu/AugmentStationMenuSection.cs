using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Full-screen augment station. Left: crafting (info box, Craft, list grouped by socket).
/// Centre: the interactive paper doll (<see cref="AugmentPaperdollView"/> — Enhance buttons, sockets,
/// player preview), the Augment button (gold coins) that commits pending sockets, and the augment
/// bank strip. Right: the bag. Every button is a soft-cursor screen-rect hit-test routed through
/// <see cref="TryPressAtScreen"/>.
/// </summary>
public sealed class AugmentStationMenuSection : IPlayerMenuSection
{
	public const float SlotSize = AugmentPaperdollView.SlotSize;
	public const float SlotGap = AugmentPaperdollView.SlotGap;
	/// <summary>Page title size — the theme's title default, kept as a const so the column-fit arithmetic stays compile-time.</summary>
	const float TitleFont = 28f;
	/// <summary>The accent rule <see cref="UiStyle.AddTitle"/> draws under the title: 1 px plus its 4 px margins.</summary>
	const float TitleRuleHeight = 1f + 2f * 4f;
	const float BodyFont = AugmentPaperdollView.BodyFont;
	const float SmallFont = AugmentPaperdollView.SmallFont;
	const float RowHeight = 44f;
	const float RowGap = 4f;
	const float GroupHeaderHeight = 30f;
	/// <summary>
	/// Fixed height of the selected augment's info box: name, description (up to four wrapped lines in
	/// the 24 % column at 16:9), class / fit / activation / craft cost lines and the pinned gold cost row.
	/// At 250 px the lines were squeezed into each other.
	/// </summary>
	const float InfoBoxHeight = 310f;
	const float ButtonHeight = 36f;

	public string SectionId => "augment_station";

	readonly PlayerAugments _augments;
	readonly PlayerInventory _inventory;
	readonly PlayerInventoryInteraction _interaction;
	readonly PlayerAugmentInstalledGridHost _installedHost;
	readonly PlayerAugmentBankGridHost _bankHost;
	readonly PlayerInventoryGridHost _bagHost;
	readonly AugmentPaperdollView _doll;

	readonly List<AugmentPaperdollView.SlotUi> _bankUi = new();
	readonly List<AugmentPaperdollView.SlotUi> _bagUi = new();
	readonly List<RowUi> _rows = new();
	readonly List<Panel> _bankSlotPanels = new();
	readonly List<Panel> _bankRows = new();

	// Column fit: what sits under the doll at 1× (scales with it) and what never scales.
	const float BankRowCount = 2f;
	const float BankTitleFont = BodyFont;
	const float CommitButtonWidth = 220f;
	const float ExtraScalableNominal = ButtonHeight + BankTitleFont + 6f + BankRowCount * SlotSize + (BankRowCount - 1f) * SlotGap;
	// Title + its rule (one more column child, so one more 8 px gap), gaps and padding.
	const float FixedColumnHeight = TitleFont + TitleRuleHeight + 8f + 6f * 8f + 20f;

	Panel _stationColumn;
	Label _bankTitle;

	Panel _sectionRoot;
	Panel _craftButton;
	Label _craftLabel;
	Label _detailName;
	Panel _detailLines;
	Panel _detailCostRow;
	Label _detailCostLabel;
	UiScrollView _list;
	Panel _listContent;
	Panel _augmentButton;
	Label _augmentLabel;
	Label _augmentCostLabel;
	Panel _augmentCostIcon;
	/// <summary>Install Battery: shown until a Strata Battery powers the body (PlayerAugments.Strata.cs), then hidden.</summary>
	Panel _batteryButton;
	Label _batteryLabel;
	bool _lastHadBattery;

	string _selectedId;
	bool _menuOpen;
	bool _panelVisible;
	int _builtCatalogVersion = -1;
	int _lastAugmentVersion = -1;
	float _contentHeight;

	public AugmentStationMenuSection(
		PlayerAugments augments,
		PlayerInventory inventory,
		PlayerInventoryInteraction interaction )
	{
		_augments = augments;
		_inventory = inventory;
		_interaction = interaction;
		_installedHost = augments is not null && inventory is not null
			? new PlayerAugmentInstalledGridHost( augments, inventory, readOnly: false )
			: null;
		_bankHost = augments is not null && inventory is not null
			? new PlayerAugmentBankGridHost( augments, inventory )
			: null;
		_bagHost = inventory is not null ? new PlayerInventoryGridHost( "player", inventory ) : null;
		_doll = new AugmentPaperdollView( augments, _installedHost, interaction, interactive: true );

		if ( _installedHost is not null )
			_interaction?.RegisterGrid( _installedHost );
		if ( _bankHost is not null )
			_interaction?.RegisterGrid( _bankHost );
	}

	public void Build( Panel parent )
	{
		_sectionRoot = new Panel { Parent = parent };
		_sectionRoot.Style.Set( "position", "relative" );
		_sectionRoot.Style.Set( "width", "100%" );
		_sectionRoot.Style.Set( "height", "100%" );
		_sectionRoot.Style.Set( "flex-direction", "row" );
		_sectionRoot.Style.Set( "gap", "16px" );
		_sectionRoot.Style.Set( "pointer-events", "auto" );
		_sectionRoot.Style.Set( "display", "none" );

		BuildCraftColumn( _sectionRoot );
		BuildStationColumn( _sectionRoot );
		BuildBagColumn( _sectionRoot );

		Refresh();
		UpdateVisibility();
	}

	// ── Left: crafting ──────────────────────────────────────────────────────────────────────

	void BuildCraftColumn( Panel parent )
	{
		var col = MakeColumn( parent, "24%" );

		AddTitle( col, "Augment Crafting" );

		var info = new Panel { Parent = col };
		info.Style.Set( "flex-direction", "column" );
		info.Style.Set( "width", "100%" );
		info.Style.Height = Length.Pixels( InfoBoxHeight );
		info.Style.Set( "flex-shrink", "0" );
		info.Style.Set( "overflow", "hidden" );
		info.Style.Set( "gap", "4px" );
		info.Style.Set( "padding", "10px" );
		UiStyle.Surface( info, UiSurface.Raised );

		_detailName = new Label { Parent = info, Text = "Select an augment" };
		UiStyle.Text( _detailName, UiText.Header, BodyFont + 2f );
		_detailName.Style.Set( "pointer-events", "none" );
		_detailName.Style.Set( "flex-shrink", "0" );

		_detailLines = new Panel { Parent = info };
		_detailLines.Style.Set( "flex-direction", "column" );
		_detailLines.Style.Set( "gap", "3px" );
		_detailLines.Style.Set( "flex-grow", "1" );
		_detailLines.Style.Set( "overflow", "hidden" );
		_detailLines.Style.Set( "pointer-events", "none" );

		// Augment (gold) cost pinned to the bottom of the box: "Augment cost  150 [coin]".
		_detailCostRow = new Panel { Parent = info };
		_detailCostRow.Style.Set( "flex-direction", "row" );
		_detailCostRow.Style.Set( "align-items", "center" );
		_detailCostRow.Style.Set( "gap", "8px" );
		_detailCostRow.Style.Set( "flex-shrink", "0" );
		_detailCostRow.Style.Height = Length.Pixels( 26f );
		_detailCostRow.Style.Set( "border-top-width", UiStyle.Px( UiTheme.Metrics.BorderWidth ) );
		_detailCostRow.Style.Set( "border-color", UiStyle.Css( UiTheme.Colors.BorderSubtleColor ) );
		_detailCostRow.Style.Set( "pointer-events", "none" );

		var costTitle = new Label { Parent = _detailCostRow, Text = "Augment cost" };
		UiStyle.Text( costTitle, UiText.Secondary, BodyFont - 2f );
		costTitle.Style.Set( "pointer-events", "none" );

		_detailCostLabel = new Label { Parent = _detailCostRow, Text = "" };
		UiStyle.Text( _detailCostLabel, UiText.Accent, BodyFont );
		_detailCostLabel.Style.Set( "margin-left", "auto" );
		_detailCostLabel.Style.Set( "pointer-events", "none" );

		AugmentPaperdollView.MakeCostIcon( _detailCostRow, "ui/items/currency_goldCoins.png" );

		_craftButton = MakeButton( col, "Craft", out _craftLabel );
		_craftButton.Style.Set( "width", "100%" );

		// The recipe list takes the rest of the column and scrolls behind the theme scrollbar
		// (soft cursor: the HUD forwards the wheel and Attack1 to it).
		_list = new UiScrollView { Parent = col };
		_list.Style.Set( "width", "100%" );
		_list.Style.Set( "flex-grow", "1" );
		_list.Style.Set( "flex-shrink", "1" );
		_list.Style.Set( "flex-basis", "0px" );
		_list.Style.Set( "min-height", $"{RowHeight * 2f + RowGap}px" );

		_listContent = _list.Content;
		_listContent.Style.Set( "gap", $"{RowGap}px" );
		_listContent.Style.Set( "padding", "6px" );

		PopulateRows();
	}

	void PopulateRows()
	{
		if ( _listContent is null || !_listContent.IsValid() )
			return;

		AugmentCatalog.EnsureLoaded();
		_listContent.DeleteChildren();
		_rows.Clear();
		_contentHeight = 12f;

		// The Strata Battery first: its own "Power" group (it has no body socket).
		var anyPower = false;
		foreach ( var def in AugmentCatalog.All )
		{
			if ( def is null || !def.IsPowerSource || string.IsNullOrWhiteSpace( def.Id ) || !RecipeKnowledge.IsListed( def.Id ) )
				continue;

			if ( !anyPower )
			{
				anyPower = true;
				AddGroupHeader( "Power" );
			}

			AddRow( def );
		}

		// One group per socket, in socket order — "Head - Eye", "Head - Jaw", …
		for ( var s = 0; s < AugmentSlots.Count; s++ )
		{
			var slot = (AugmentSlot)s;
			var any = false;
			foreach ( var def in AugmentCatalog.All )
			{
				if ( def is null || string.IsNullOrWhiteSpace( def.Id ) || !RecipeKnowledge.IsListed( def.Id ) )
					continue;

				if ( !def.TryGetPrimarySlot( out var primary ) || primary != slot )
					continue;

				if ( !any )
				{
					any = true;
					AddGroupHeader( AugmentSlots.Label( slot ) );
				}

				AddRow( def );
			}
		}

		_builtCatalogVersion = AugmentListVersion;
		_list?.SetContentHeightHint( _contentHeight );
		_list?.ScrollToTop();

		if ( _rows.Count > 0 )
			SelectRecipe( string.IsNullOrWhiteSpace( _selectedId ) ? _rows[0].Id : _selectedId );
		else
			RefreshDetail();
	}

	void AddGroupHeader( string text )
	{
		var header = new Label { Parent = _listContent, Text = text };
		UiStyle.Text( header, UiText.Header, BodyFont );
		header.Style.Height = Length.Pixels( GroupHeaderHeight );
		header.Style.Set( "width", "100%" );
		header.Style.Set( "flex-shrink", "0" );
		header.Style.Set( "border-bottom-width", UiStyle.Px( UiTheme.Metrics.BorderWidth ) );
		header.Style.Set( "border-color", UiStyle.Css( UiTheme.Colors.BorderColor ) );
		header.Style.Set( "pointer-events", "none" );
		_contentHeight += GroupHeaderHeight + RowGap;
	}

	void AddRow( AugmentDefinition def )
	{
		var row = new Panel { Parent = _listContent };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "align-items", "center" );
		row.Style.Set( "gap", "8px" );
		row.Style.Height = Length.Pixels( RowHeight );
		row.Style.Set( "width", "100%" );
		row.Style.Set( "flex-shrink", "0" );
		row.Style.Set( "box-sizing", "border-box" );
		row.Style.Set( "border-radius", UiStyle.Px( UiTheme.Metrics.RadiusSmall ) );
		row.Style.Set( "border-width", UiStyle.Px( UiTheme.Metrics.BorderWidth ) );
		StyleRow( row, selected: false );
		row.Style.PaddingLeft = Length.Pixels( 6f );
		row.Style.Set( "pointer-events", "all" );

		var icon = new Panel { Parent = row };
		icon.Style.Width = Length.Pixels( 30f );
		icon.Style.Height = Length.Pixels( 30f );
		icon.Style.Set( "flex-shrink", "0" );
		icon.Style.Set( "pointer-events", "none" );
		MenuUiTextures.ApplyBackground( icon, def.Icon );

		var name = new Label { Parent = row, Text = def.DisplayName };
		UiStyle.Text( name, UiText.Body, BodyFont );
		name.Style.Set( "pointer-events", "none" );

		_rows.Add( new RowUi( row, def.Id ) );
		_contentHeight += RowHeight + RowGap;
	}

	/// <summary>Recipe row fill + border: raised card at rest, the selected-tab tone with the accent border when picked.</summary>
	static void StyleRow( Panel row, bool selected )
	{
		if ( row is null || !row.IsValid() )
			return;

		row.Style.BackgroundColor = selected ? UiTheme.Colors.TabSelectedColor : UiTheme.Colors.PanelRaisedColor;
		row.Style.Set( "border-color", UiStyle.Css( selected ? UiTheme.Colors.AccentColor : UiTheme.Colors.BorderSubtleColor ) );
	}

	public void SelectRecipe( string id )
	{
		_selectedId = id;
		for ( var i = 0; i < _rows.Count; i++ )
		{
			var selected = string.Equals( _rows[i].Id, id, StringComparison.OrdinalIgnoreCase );
			StyleRow( _rows[i].Root, selected );
		}

		RefreshDetail();
	}

	void RefreshDetail()
	{
		if ( _detailName is null || _detailLines is null )
			return;

		_detailLines.DeleteChildren();
		if ( !AugmentCatalog.TryGet( _selectedId, out var def ) )
		{
			_detailName.Text = "Select an augment";
			_detailCostLabel.Text = "";
			_detailCostRow.Style.Set( "display", "none" );
			SetButtonEnabled( _craftButton, _craftLabel, false );
			return;
		}

		_detailName.Text = def.DisplayName;
		_detailCostLabel.Text = GameHacks.FreeAugments ? "free" : AugmentInfo.DescribeInstallCost( def ).Replace( " gold", "" );
		// The battery is installed with its own button and costs no gold.
		_detailCostRow.Style.Set( "display", def.IsPowerSource ? "none" : "flex" );
		foreach ( var (text, kind) in AugmentInfo.BuildLines( def ) )
		{
			// The gold price has its own coin row under the lines.
			if ( kind == AugmentInfoLineKind.InstallCost )
				continue;

			var line = new Label { Parent = _detailLines, Text = text };
			UiStyle.Text( line, UiText.Secondary, kind == AugmentInfoLineKind.Description ? BodyFont - 2f : BodyFont - 3f );
			line.Style.FontColor = kind switch
			{
				AugmentInfoLineKind.Slot or AugmentInfoLineKind.Activation => UiTheme.Colors.InfoColor,
				AugmentInfoLineKind.Cost => UiTheme.Colors.AccentBrightColor,
				AugmentInfoLineKind.Stat or AugmentInfoLineKind.Description => UiTheme.Colors.TextSecondaryColor,
				AugmentInfoLineKind.Warning => UiTheme.Colors.NegativeColor,
				_ => UiTheme.Colors.TextMutedColor,
			};
			line.Style.Set( "white-space", "normal" );
			line.Style.Set( "pointer-events", "none" );
			// Lines keep their height; anything past the box is clipped, never drawn over its neighbour.
			line.Style.Set( "flex-shrink", "0" );
		}

		SetButtonEnabled( _craftButton, _craftLabel, _augments?.CanCraft( def.Id ) ?? false );
	}

	/// <summary>Wheel over the station: scroll the augment list (half a page per notch).</summary>
	public void ApplyListWheel( Vector2 wheel )
	{
		if ( !_menuOpen || !_panelVisible )
			return;

		_list?.ApplyWheel( wheel );
	}

	/// <summary>Overlay Attack1 routed here while the station is open: press on the bar to jump / drag, release to end.</summary>
	public bool TryHandleScrollbarPointer( Vector2 screenPos, bool pressed )
	{
		if ( _list is null || !_list.IsValid() )
			return false;

		if ( pressed && !_list.IsDragging && ( !_menuOpen || !_panelVisible ) )
			return false;

		return _list.TryHandlePointer( screenPos, pressed );
	}

	// ── Centre: paper doll + bank ───────────────────────────────────────────────────────────

	void BuildStationColumn( Panel parent )
	{
		var col = MakeColumn( parent, "52%" );
		col.Style.Set( "align-items", "center" );
		_stationColumn = col;

		AddTitle( col, "Augment Station" );

		_doll.Build( col );
		_doll.ScaleApplied += ApplyExtraScale;

		// Augment (commit) button + its gold cost readout.
		var commitRow = new Panel { Parent = col };
		commitRow.Style.Set( "flex-direction", "row" );
		commitRow.Style.Set( "align-items", "center" );
		commitRow.Style.Set( "gap", "10px" );
		commitRow.Style.Set( "flex-shrink", "0" );

		// Install Battery sits left of Augment until the battery is in (Mark 2026-12-23: "Before a player can be augmented
		// they need to install their power source").
		_batteryButton = MakeButton( commitRow, "Install Battery", out _batteryLabel );
		_batteryButton.Style.Width = Length.Pixels( CommitButtonWidth );

		_augmentButton = MakeButton( commitRow, "Augment", out _augmentLabel );
		_augmentButton.Style.Width = Length.Pixels( 220f );

		_augmentCostLabel = new Label { Parent = commitRow, Text = "" };
		UiStyle.Text( _augmentCostLabel, UiText.Accent, BodyFont );
		_augmentCostLabel.Style.Set( "pointer-events", "none" );

		_augmentCostIcon = AugmentPaperdollView.MakeCostIcon( commitRow, "ui/items/currency_goldCoins.png" );

		// Bank: fixed 2 × 8 rows (no wrap — a wrapped grid left a stray pair eating the column), scaled with the doll.
		_bankTitle = new Label { Parent = col, Text = "Augment Bank" };
		UiStyle.Text( _bankTitle, UiText.Header, BankTitleFont );
		_bankTitle.Style.Set( "flex-shrink", "0" );
		_bankTitle.Style.Set( "pointer-events", "none" );

		var bankGrid = new Panel { Parent = col };
		bankGrid.Style.Set( "flex-direction", "column" );
		bankGrid.Style.Set( "gap", $"{SlotGap}px" );
		bankGrid.Style.Set( "align-items", "center" );
		bankGrid.Style.Set( "flex-shrink", "0" );

		_bankUi.Clear();
		_bankSlotPanels.Clear();
		_bankRows.Clear();
		Panel row = null;
		for ( var i = 0; i < PlayerAugments.BankSlotCount; i++ )
		{
			if ( i % PlayerAugments.BankColumns == 0 )
			{
				row = new Panel { Parent = bankGrid };
				row.Style.Set( "flex-direction", "row" );
				row.Style.Set( "gap", $"{SlotGap}px" );
				row.Style.Set( "flex-shrink", "0" );
				_bankRows.Add( row );
			}

			var slotPanel = new InventorySlotPanel( i, _bankHost, _interaction ) { Parent = row };
			AugmentPaperdollView.StyleSlot( slotPanel );
			_interaction?.RegisterSlot( slotPanel );
			_bankSlotPanels.Add( slotPanel );
			_bankUi.Add( AugmentPaperdollView.CreateSlotUi( slotPanel ) );
		}
	}

	/// <summary>Doll fit changed: the Augment button, bank title and bank slots follow the same scale.</summary>
	void ApplyExtraScale( float s )
	{
		if ( _augmentButton is not null && _augmentButton.IsValid() )
		{
			_augmentButton.Style.Width = Length.Pixels( CommitButtonWidth * s );
			_augmentButton.Style.Height = Length.Pixels( ButtonHeight * s );
		}

		if ( _augmentLabel is not null && _augmentLabel.IsValid() )
			_augmentLabel.Style.FontSize = Length.Pixels( BodyFont * s );

		if ( _batteryButton is not null && _batteryButton.IsValid() )
		{
			_batteryButton.Style.Width = Length.Pixels( CommitButtonWidth * s );
			_batteryButton.Style.Height = Length.Pixels( ButtonHeight * s );
		}

		if ( _batteryLabel is not null && _batteryLabel.IsValid() )
			_batteryLabel.Style.FontSize = Length.Pixels( BodyFont * s );

		if ( _augmentCostLabel is not null && _augmentCostLabel.IsValid() )
			_augmentCostLabel.Style.FontSize = Length.Pixels( BodyFont * s );

		if ( _bankTitle is not null && _bankTitle.IsValid() )
			_bankTitle.Style.FontSize = Length.Pixels( BankTitleFont * s );

		for ( var i = 0; i < _bankSlotPanels.Count; i++ )
		{
			var slot = _bankSlotPanels[i];
			if ( slot is null || !slot.IsValid() )
				continue;

			slot.Style.Width = Length.Pixels( SlotSize * s );
			slot.Style.Height = Length.Pixels( SlotSize * s );
		}

		for ( var i = 0; i < _bankRows.Count; i++ )
		{
			if ( _bankRows[i] is { } bankRow && bankRow.IsValid() )
				bankRow.Style.Set( "gap", $"{SlotGap * s:0.#}px" );
		}
	}

	// ── Right: bag ──────────────────────────────────────────────────────────────────────────

	void BuildBagColumn( Panel parent )
	{
		var col = MakeColumn( parent, "24%" );
		col.Style.Set( "align-items", "center" );

		AddTitle( col, "Inventory" );

		var columns = Math.Max( 1, _inventory?.Columns ?? InventoryDefaults.DefaultColumns );
		var slotCount = Math.Max( 1, _inventory?.SlotCount ?? InventoryDefaults.DefaultSlotCount );
		var grid = new Panel { Parent = col };
		grid.Style.Set( "flex-direction", "row" );
		grid.Style.Set( "flex-wrap", "wrap" );
		grid.Style.Set( "gap", $"{SlotGap}px" );
		grid.Style.Width = Length.Pixels( columns * SlotSize + (columns - 1) * SlotGap );

		_bagUi.Clear();
		for ( var i = 0; i < slotCount; i++ )
		{
			var slotPanel = new InventorySlotPanel( i, _bagHost, _interaction ) { Parent = grid };
			AugmentPaperdollView.StyleSlot( slotPanel );
			_interaction?.RegisterSlot( slotPanel );
			_bagUi.Add( AugmentPaperdollView.CreateSlotUi( slotPanel ) );
		}
	}

	// ── Input ───────────────────────────────────────────────────────────────────────────────

	/// <summary>Soft-cursor press anywhere on the page: buttons and list rows. False = not ours (slots handle themselves).</summary>
	public bool TryPressAtScreen( Vector2 screenPos )
	{
		if ( !_menuOpen || !_panelVisible || _augments is null )
			return false;

		if ( IsInside( _craftButton, screenPos ) )
		{
			if ( !string.IsNullOrWhiteSpace( _selectedId ) )
				_augments.OwnerTryCraft( _selectedId );
			return true;
		}

		if ( !_augments.HasStrataBattery && IsInside( _batteryButton, screenPos ) )
		{
			_augments.OwnerTryInstallStrataBattery();
			return true;
		}

		if ( IsInside( _augmentButton, screenPos ) )
		{
			_augments.OwnerTryCommitAugments();
			return true;
		}

		if ( _doll.TryPressEnhanceAtScreen( screenPos ) )
			return true;

		// The scrollbar is the overlay's next handler — leave its presses alone.
		if ( _list is not null && _list.IsOverBar( screenPos ) )
			return false;

		// Rows scrolled out of the list frame are clipped — never clickable.
		if ( _list is not null && _list.ViewContains( screenPos ) )
		{
			for ( var i = 0; i < _rows.Count; i++ )
			{
				if ( !IsInside( _rows[i].Root, screenPos ) )
					continue;

				SelectRecipe( _rows[i].Id );
				return true;
			}

			return true;
		}

		return false;
	}

	/// <summary>Overlay page drag (pointer + Attack1 held): click-drag on the preview spins the body.</summary>
	public void TickPointerDrag( Vector2 screenPos, bool held )
	{
		if ( !_menuOpen || !_panelVisible )
			return;

		_doll.TickPointerDrag( screenPos, held );
	}

	static bool IsInside( Panel panel, Vector2 screenPos ) =>
		panel is not null && panel.IsValid() && panel.IsInside( screenPos );

	// ── Refresh ─────────────────────────────────────────────────────────────────────────────

	/// <summary>The list rebuilds when the catalog or the player's known recipes change.</summary>
	static int AugmentListVersion => AugmentCatalog.ContentVersion ^ (RecipeKnowledge.ListVersion << 10);

	public void Refresh()
	{
		if ( AugmentListVersion != _builtCatalogVersion )
			PopulateRows();
		else
			RefreshDetail();

		_doll.Refresh();
		RefreshCommitButton();
		RefreshSlotList( _bankUi, i => _augments?.GetBankSlot( i ) ?? InventorySlot.Empty );
		RefreshSlotList( _bagUi, i => _inventory?.GetSlot( i ) ?? InventorySlot.Empty );

		_lastAugmentVersion = _augments?.ContentsVersion ?? -1;
		_lastHadBattery = _augments?.HasStrataBattery ?? false;
	}

	void RefreshCommitButton()
	{
		if ( _augmentButton is null || _augments is null )
			return;

		var pending = _augments.HasPendingInstalls();
		var cost = _augments.ComputePendingGoldCost();
		_augmentCostLabel.Text = pending ? cost.ToString() : "";
		_augmentCostIcon.Style.Set( "display", pending ? "flex" : "none" );
		SetButtonEnabled( _augmentButton, _augmentLabel, _augments.CanCommitAugments() );

		// No power source: the Augment button says why, and Install Battery is live once a battery is in the bank or bag.
		var powered = _augments.HasStrataBattery;
		_augmentLabel.Text = powered ? "Augment" : "Needs Strata Battery";
		if ( _batteryButton is not null && _batteryButton.IsValid() )
		{
			_batteryButton.Style.Set( "display", powered ? "none" : "flex" );
			_batteryLabel.Text = _augments.HasStrataBatteryItem() ? "Install Battery" : "Craft a Strata Battery";
			SetButtonEnabled( _batteryButton, _batteryLabel, _augments.CanInstallStrataBattery() );
		}
	}

	static void RefreshSlotList( List<AugmentPaperdollView.SlotUi> list, Func<int, InventorySlot> getter )
	{
		for ( var i = 0; i < list.Count; i++ )
			ResourceCatalog.ApplyStackVisual( list[i].IconPanel, list[i].CountLabel, getter( i ) );
	}

	public void SetMenuOpen( bool isOpen )
	{
		_menuOpen = isOpen;
		if ( isOpen )
		{
			AugmentCatalog.EnsureLoaded();
			Refresh();
		}

		UpdateVisibility();
	}

	public void SetPanelVisible( bool visible )
	{
		_panelVisible = visible;
		UpdateVisibility();
	}

	public void TickMenu( bool menuOpen )
	{
		if ( !menuOpen || !_panelVisible )
			return;

		// Bag changes arrive through the HUD's InventoryChanged refresh; this catches socket / bank / enhance edits.
		// HasStrataBattery is synced on its own, so it can land after the sockets' push.
		if ( (_augments?.ContentsVersion ?? -1) != _lastAugmentVersion || (_augments?.HasStrataBattery ?? false) != _lastHadBattery )
			Refresh();

		_doll.TickLayout( _stationColumn, ExtraScalableNominal, FixedColumnHeight );
	}

	public void OnMenuGlobalMouseUp() { }

	void UpdateVisibility()
	{
		if ( _sectionRoot is null )
			return;

		_sectionRoot.Style.Set( "display", _menuOpen && _panelVisible ? "flex" : "none" );
	}

	// ── Widgets ─────────────────────────────────────────────────────────────────────────────

	static Panel MakeColumn( Panel parent, string width )
	{
		var col = new Panel { Parent = parent };
		col.Style.Set( "flex-direction", "column" );
		col.Style.Set( "width", width );
		col.Style.Set( "height", "100%" );
		// Padding inside the 100% box — otherwise the column runs 20 px past the page and clips its bottom.
		col.Style.Set( "box-sizing", "border-box" );
		col.Style.Set( "gap", "8px" );
		col.Style.Set( "overflow", "hidden" );
		col.Style.Set( "padding", "10px" );
		UiStyle.Surface( col, UiSurface.Frame );
		return col;
	}

	/// <summary>Column title + accent rule; <see cref="FixedColumnHeight"/> counts both.</summary>
	static void AddTitle( Panel parent, string text )
	{
		var title = UiStyle.AddTitle( parent, text, TitleFont );
		title.Style.Set( "pointer-events", "none" );
	}

	/// <summary>Craft / Augment: the page's commit buttons, both primary.</summary>
	static Panel MakeButton( Panel parent, string text, out Label label )
	{
		var button = new Panel { Parent = parent };
		button.Style.Height = Length.Pixels( ButtonHeight );
		UiStyle.Button( button, UiButton.Primary );
		button.Style.Set( "flex-shrink", "0" );
		button.Style.Set( "pointer-events", "all" );

		label = new Label { Parent = button, Text = text };
		UiStyle.ButtonLabel( label, UiButton.Primary, BodyFont );
		return button;
	}

	static void SetButtonEnabled( Panel button, Label label, bool enabled )
	{
		if ( button is null || !button.IsValid() )
			return;

		UiStyle.SetButtonState( button, UiButton.Primary, hovered: false, pressed: false, disabled: !enabled );
		if ( label is not null )
			label.Style.FontColor = enabled ? UiTheme.Colors.TextPrimaryColor : UiTheme.Colors.TextMutedColor;
	}

	readonly struct RowUi
	{
		public Panel Root { get; }
		public string Id { get; }
		public RowUi( Panel root, string id )
		{
			Root = root;
			Id = id;
		}
	}
}
