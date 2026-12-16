using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>An on / off setting on the controls page's Options tab.</summary>
public sealed record ControlToggle( string Title, string Hint, Func<bool> Get, Action<bool> Set );

/// <summary>
/// Settings › Controls (Mark 2026-11-25): one tab per <see cref="ControlGroup"/> listing every <see cref="ControlAction"/> with
/// two key boxes, plus an Options tab. Click a box, then press the new key (mouse buttons and the wheel too): Backspace
/// empties the box, Escape cancels. A key may drive any number of actions; only exclusive pairs refuse one, and the line
/// at the bottom says which. Soft-cursor hit tests like the rest of the settings section; every row and line is a fixed
/// size, so nothing reflows when a binding changes.
/// </summary>
public sealed class ControlsMenuPage
{
	/// <summary>The Options tab's on / off rows. A new controls setting (chamber training, parry training …) is one row here.
	/// Skipped by hotload, or a row added in a hotload never shows until the editor restarts (KNOWLEDGE [editor]).</summary>
	[Sandbox.SkipHotload]
	static readonly ControlToggle[] Toggles =
	{
		new( "Fluid block",
			"ON: flick the mouse to move a held guard to another side; hold attack as well to keep it where it is while you turn. OFF: let go of block and press again to change sides.",
			() => CombatControlSettings.FluidBlock, CombatControlSettings.SetFluidBlock ),
		new( "Chamber training",
			"ON: the incoming attack arrow turns blue while a tap in the mirrored direction chambers the blow - it blocks it and your swing strikes back.",
			() => CombatControlSettings.ChamberTraining, CombatControlSettings.SetChamberTraining ),
		new( "Parry training",
			"ON: the incoming attack arrow turns yellow while a block press parries the blow - no stamina, the attacker stuns and your riposte is ready.",
			() => CombatControlSettings.ParryTraining, CombatControlSettings.SetParryTraining ),
	};

	const float RowHeight = 40f;
	const float RowGap = 6f;
	const float TitleWidth = 230f;
	const float SlotWidth = 170f;
	const float CellGap = 10f;
	const float ColumnGap = 48f;
	/// <summary>Rows per column; a group of up to 14 actions fits two columns without scrolling.</summary>
	const int RowsPerColumn = 7;
	const float TabHeight = 44f;
	const float TabWidth = 150f;
	const float OptionRowHeight = 76f;
	const float StepButtonSize = 52f;
	/// <summary>The cancel window: an Escape that ended a key capture must not also close the menu.</summary>
	const float CaptureEscapeGraceSeconds = 0.25f;

	const string BindingHint = "Click a key box, then press the new key. Backspace empties it, Escape cancels. A key can drive as many actions as you like.";
	const string OptionsHint = "How the controls behave. Every setting saves as soon as you click it.";

	static float ColumnWidth => TitleWidth + SlotWidth * 2f + CellGap * 2f;
	/// <summary>Also sizes the settings column on this page (<see cref="GameSettingsMenuSection"/>).</summary>
	public static float PageWidth => ColumnWidth * 2f + ColumnGap;
	static float ListHeight => RowsPerColumn * ( RowHeight + RowGap );
	/// <summary>Rows on the Options tab: winch preset, auto reel-in, the toggles, combat sensitivity.</summary>
	static int OptionRowCount => Toggles.Length + 3;

	sealed class SlotBox
	{
		public Panel Box;
		public Label Label;
		public ControlAction Action;
		public int Slot;
	}

	sealed class Tab
	{
		public Panel Box;
		public int Index;
	}

	sealed class OptionButton
	{
		public Panel Box;
		public Label Label;
		public string Id;
	}

	/// <summary>Asks the settings section for its Yes / Cancel popup (Reset to defaults).</summary>
	public Action<string, string, Action> RequestConfirm { get; set; }

	readonly List<Tab> _tabs = new();
	readonly List<Panel> _tabPages = new();
	readonly List<List<SlotBox>> _slotsByTab = new();
	readonly List<OptionButton> _optionButtons = new();
	readonly List<Label> _toggleLabels = new();
	/// <summary>Off / Scroll / Double tap, indexed by <see cref="GrappleAutoReelMode"/>; the chosen one is lit.</summary>
	readonly Label[] _autoReelLabels = new Label[3];
	readonly List<ControlAction> _scratchActions = new();
	int _tabIndex;
	int _optionsTabIndex;

	Label _statusLabel;
	Label _hintLabel;
	Label _sensitivityLabel;
	Label _grappleStateLabel;
	Panel _resetButton;
	Panel _hovered;
	int _shownVersion = -1;

	SlotBox _capturing;
	/// <summary>The box was clicked; capture starts once the left mouse is up again, so the click itself is not the key.</summary>
	bool _captureWaitingForMouseUp;
	IReadOnlyList<string> _capturedKeys;
	bool _captureFinished;
	RealTimeSince _sinceCaptureCancelled = 999f;

	public bool IsCapturing => _capturing is not null;

	public void Build( Panel body )
	{
		var page = new Panel { Parent = body };
		page.Style.Set( "flex-direction", "column" );
		page.Style.Set( "align-items", "stretch" );
		page.Style.Width = Length.Pixels( PageWidth );
		page.Style.Set( "flex-shrink", "0" );

		var tabRow = new Panel { Parent = page };
		tabRow.Style.Set( "flex-direction", "row" );
		tabRow.Style.Set( "justify-content", "center" );
		tabRow.Style.Set( "gap", $"{CellGap}px" );
		tabRow.Style.Set( "flex-shrink", "0" );
		tabRow.Style.MarginBottom = Length.Pixels( 14f );

		_hintLabel = new Label { Parent = page, Text = BindingHint };
		UiStyle.Text( _hintLabel, UiText.Secondary, CraftingMenuSection.SectionEntryFontSize );
		_hintLabel.Style.Set( "text-align", "center" );
		_hintLabel.Style.Set( "white-space", "nowrap" );
		_hintLabel.Style.Height = Length.Pixels( 26f );
		_hintLabel.Style.Set( "flex-shrink", "0" );
		_hintLabel.Style.MarginBottom = Length.Pixels( 10f );

		var listHost = new Panel { Parent = page };
		listHost.Style.Set( "position", "relative" );
		listHost.Style.Height = Length.Pixels( Math.Max( ListHeight, OptionRowHeight * OptionRowCount + RowGap * ( OptionRowCount - 1 ) ) );
		listHost.Style.Set( "flex-shrink", "0" );

		foreach ( ControlGroup group in Enum.GetValues( typeof( ControlGroup ) ) )
		{
			AddTab( tabRow, ControlActions.GroupTitle( group ) );
			BuildGroupPage( listHost, group );
		}

		_optionsTabIndex = _tabs.Count;
		AddTab( tabRow, "Options" );
		BuildOptionsPage( listHost );

		var footer = new Panel { Parent = page };
		footer.Style.Set( "flex-direction", "row" );
		footer.Style.Set( "align-items", "center" );
		footer.Style.Set( "gap", $"{CellGap}px" );
		footer.Style.Set( "flex-shrink", "0" );
		footer.Style.Height = Length.Pixels( StepButtonSize );
		footer.Style.MarginTop = Length.Pixels( 12f );

		// What the last key press did (bound, refused, also used by …): one fixed line, long text is cut.
		_statusLabel = new Label { Parent = footer, Text = "" };
		UiStyle.Text( _statusLabel, UiText.Body, CraftingMenuSection.SectionEntryFontSize );
		_statusLabel.Style.Set( "flex-grow", "1" );
		_statusLabel.Style.Set( "flex-basis", "0" );
		_statusLabel.Style.Set( "overflow", "hidden" );
		_statusLabel.Style.Set( "white-space", "nowrap" );

		_resetButton = new Panel { Parent = footer };
		_resetButton.Style.Width = Length.Pixels( 240f );
		_resetButton.Style.Height = Length.Pixels( StepButtonSize );
		_resetButton.Style.Set( "flex-shrink", "0" );
		_resetButton.Style.Set( "align-items", "center" );
		_resetButton.Style.Set( "justify-content", "center" );
		_resetButton.Style.Set( "pointer-events", "none" );
		UiStyle.Button( _resetButton, UiButton.Default );
		var resetLabel = new Label { Parent = _resetButton, Text = "Reset to defaults" };
		UiStyle.ButtonLabel( resetLabel, UiButton.Default, CraftingMenuSection.SectionEntryFontSize );

		SelectTab( 0 );
		Refresh();
	}

	void AddTab( Panel row, string title )
	{
		var box = new Panel { Parent = row };
		box.Style.Width = Length.Pixels( TabWidth );
		box.Style.Height = Length.Pixels( TabHeight );
		box.Style.Set( "align-items", "center" );
		box.Style.Set( "justify-content", "center" );
		box.Style.Set( "flex-shrink", "0" );
		box.Style.Set( "pointer-events", "none" );
		var label = new Label { Parent = box, Text = title };
		UiStyle.Text( label, UiText.Body, CraftingMenuSection.SectionEntryFontSize );
		_tabs.Add( new Tab { Box = box, Index = _tabs.Count } );
	}

	Panel AddTabPage( Panel host )
	{
		var page = new Panel { Parent = host };
		page.Style.Set( "position", "absolute" );
		page.Style.Set( "left", "0" );
		page.Style.Set( "top", "0" );
		page.Style.Set( "right", "0" );
		page.Style.Set( "bottom", "0" );
		page.Style.Set( "display", "none" );
		_tabPages.Add( page );
		return page;
	}

	void BuildGroupPage( Panel host, ControlGroup group )
	{
		var page = AddTabPage( host );
		page.Style.Set( "flex-direction", "row" );
		page.Style.Set( "align-items", "flex-start" );
		page.Style.Set( "gap", $"{ColumnGap}px" );

		var slots = new List<SlotBox>();
		_slotsByTab.Add( slots );

		Panel column = null;
		var rowsInColumn = 0;
		foreach ( var action in ControlActions.All )
		{
			if ( action.Group != group )
				continue;

			if ( column is null || rowsInColumn >= RowsPerColumn )
			{
				column = new Panel { Parent = page };
				column.Style.Set( "flex-direction", "column" );
				column.Style.Set( "gap", $"{RowGap}px" );
				column.Style.Width = Length.Pixels( ColumnWidth );
				column.Style.Set( "flex-shrink", "0" );
				rowsInColumn = 0;
			}

			rowsInColumn++;
			var row = new Panel { Parent = column };
			row.Style.Set( "flex-direction", "row" );
			row.Style.Set( "align-items", "center" );
			row.Style.Set( "gap", $"{CellGap}px" );
			row.Style.Height = Length.Pixels( RowHeight );
			row.Style.Set( "flex-shrink", "0" );

			var title = new Label { Parent = row, Text = action.Title };
			UiStyle.Text( title, UiText.Body, CraftingMenuSection.SectionEntryFontSize );
			title.Style.Width = Length.Pixels( TitleWidth );
			title.Style.Set( "flex-shrink", "0" );
			title.Style.Set( "white-space", "nowrap" );
			title.Style.Set( "overflow", "hidden" );

			for ( var slot = 0; slot < ControlBindings.SlotCount; slot++ )
				slots.Add( AddSlotBox( row, action, slot ) );
		}
	}

	static SlotBox AddSlotBox( Panel row, ControlAction action, int slot )
	{
		var box = new Panel { Parent = row };
		box.Style.Width = Length.Pixels( SlotWidth );
		box.Style.Height = Length.Pixels( RowHeight );
		box.Style.Set( "flex-shrink", "0" );
		box.Style.Set( "align-items", "center" );
		box.Style.Set( "justify-content", "center" );
		box.Style.Set( "overflow", "hidden" );
		box.Style.Set( "pointer-events", "none" );
		UiStyle.Slot( box );

		var label = new Label { Parent = box, Text = "" };
		UiStyle.Text( label, UiText.Value, CraftingMenuSection.SectionEntryFontSize );
		label.Style.Set( "white-space", "nowrap" );
		return new SlotBox { Box = box, Label = label, Action = action, Slot = slot };
	}

	void BuildOptionsPage( Panel host )
	{
		var page = AddTabPage( host );
		page.Style.Set( "flex-direction", "column" );
		page.Style.Set( "align-items", "stretch" );
		page.Style.Set( "gap", $"{RowGap}px" );

		// Grapple winch preset: writes the reel in / pay out keys (Combat tab), Mark 2026-11-25.
		var grapple = AddOptionRow( page, "Grapple winch preset", "Pro: reel in E, pay out Q. Training Wheels: reel in Space (the jump waits while you reel), pay out Ctrl. Change them after on the Combat tab." );
		AddOptionButton( grapple, "grapple_pro", "Pro (E / Q)", 200f );
		AddOptionButton( grapple, "grapple_training", "Training Wheels", 200f );
		_grappleStateLabel = new Label { Parent = grapple, Text = "" };
		UiStyle.Text( _grappleStateLabel, UiText.Secondary, CraftingMenuSection.SectionEntryFontSize );
		_grappleStateLabel.Style.Width = Length.Pixels( 150f );
		_grappleStateLabel.Style.Set( "flex-shrink", "0" );
		_grappleStateLabel.Style.Set( "white-space", "nowrap" );

		// Auto reel-in (Mark 2026-11-28): the winch keeps reeling without the key held.
		var autoReel = AddOptionRow( page, "Grapple auto reel-in", "Scroll: roll the wheel either way in the first second after firing the hook (the wheel does not change your item in that second). Double tap: tap reel in twice. Reel in once more or pay out stops it." );
		_autoReelLabels[0] = AddOptionButton( autoReel, "autoreel_off", "Off", 100f );
		_autoReelLabels[1] = AddOptionButton( autoReel, "autoreel_scroll", "Scroll", 130f );
		_autoReelLabels[2] = AddOptionButton( autoReel, "autoreel_doubletap", "Double tap", 160f );

		for ( var i = 0; i < Toggles.Length; i++ )
		{
			var row = AddOptionRow( page, Toggles[i].Title, Toggles[i].Hint );
			_toggleLabels.Add( AddOptionButton( row, $"toggle_{i}", "", 140f ) );
		}

		var sensitivity = AddOptionRow( page, "Combat sensitivity", "How much mouse movement flips the attack / guard direction. 1 is the quickest; 10 needs a long, deliberate movement." );
		AddOptionButton( sensitivity, "sensitivity_down", "-", StepButtonSize );
		_sensitivityLabel = new Label { Parent = sensitivity, Text = "" };
		UiStyle.Text( _sensitivityLabel, UiText.Value, CraftingMenuSection.SectionEntryFontSize );
		_sensitivityLabel.Style.Width = Length.Pixels( 60f );
		_sensitivityLabel.Style.Set( "flex-shrink", "0" );
		_sensitivityLabel.Style.Set( "text-align", "center" );
		AddOptionButton( sensitivity, "sensitivity_up", "+", StepButtonSize );
	}

	/// <summary>[title + hint] then the row's buttons; a fixed height so a long hint is cut, never pushes the rows below.</summary>
	static Panel AddOptionRow( Panel page, string title, string hint )
	{
		var row = new Panel { Parent = page };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "align-items", "center" );
		row.Style.Set( "gap", $"{CellGap}px" );
		row.Style.Height = Length.Pixels( OptionRowHeight );
		row.Style.Set( "flex-shrink", "0" );

		var text = new Panel { Parent = row };
		text.Style.Set( "flex-direction", "column" );
		text.Style.Set( "flex-grow", "1" );
		text.Style.Set( "flex-basis", "0" );
		text.Style.Height = Length.Pixels( OptionRowHeight );
		text.Style.Set( "overflow", "hidden" );
		text.Style.Set( "justify-content", "center" );

		var titleLabel = new Label { Parent = text, Text = title };
		UiStyle.Text( titleLabel, UiText.Header, CraftingMenuSection.SectionHeaderFontSize );
		var hintLabel = new Label { Parent = text, Text = hint };
		UiStyle.Text( hintLabel, UiText.Secondary, CraftingMenuSection.SectionEntryFontSize );
		hintLabel.Style.Set( "white-space", "normal" );
		return row;
	}

	Label AddOptionButton( Panel row, string id, string text, float width )
	{
		var box = new Panel { Parent = row };
		box.Style.Width = Length.Pixels( width );
		box.Style.Height = Length.Pixels( StepButtonSize );
		box.Style.Set( "flex-shrink", "0" );
		box.Style.Set( "align-items", "center" );
		box.Style.Set( "justify-content", "center" );
		box.Style.Set( "pointer-events", "none" );
		UiStyle.Button( box, UiButton.Default );

		var label = new Label { Parent = box, Text = text };
		UiStyle.ButtonLabel( label, UiButton.Default, CraftingMenuSection.SectionEntryFontSize );
		label.Style.Set( "white-space", "nowrap" );
		_optionButtons.Add( new OptionButton { Box = box, Label = label, Id = id } );
		return label;
	}

	// ---- Per tick ------------------------------------------------------------------------------------------------

	/// <summary>Per menu tick while the page is open: hover, a pending key capture, labels after a binding change.</summary>
	public void Tick( Vector2 screenPos )
	{
		TickCapture();
		SetHovered( IsCapturing ? null : FindClickable( screenPos ) );

		if ( _shownVersion != ControlBindings.Version )
			Refresh();
	}

	/// <summary>Soft-cursor click; true when it landed on something of this page.</summary>
	public bool TryClick( Vector2 screenPos )
	{
		if ( IsCapturing )
			return true;

		var hit = FindClickable( screenPos );
		if ( hit is null )
			return false;

		foreach ( var tab in _tabs )
		{
			if ( ReferenceEquals( tab.Box, hit ) )
			{
				SelectTab( tab.Index );
				return true;
			}
		}

		if ( ReferenceEquals( hit, _resetButton ) )
		{
			RequestConfirm?.Invoke( "Reset every key to its default?", "Reset", () =>
			{
				ControlBindings.ResetAllToDefaults();
				SetStatus( "Every key is back to its default." );
			} );
			return true;
		}

		foreach ( var option in _optionButtons )
		{
			if ( ReferenceEquals( option.Box, hit ) )
			{
				InvokeOption( option.Id );
				return true;
			}
		}

		if ( _tabIndex < _slotsByTab.Count )
		{
			foreach ( var slot in _slotsByTab[_tabIndex] )
			{
				if ( ReferenceEquals( slot.Box, hit ) )
				{
					BeginCapture( slot );
					return true;
				}
			}
		}

		return false;
	}

	Panel FindClickable( Vector2 pos )
	{
		foreach ( var tab in _tabs )
		{
			if ( InventoryScreenPointer.PanelBoxContainsScreen( tab.Box, pos ) )
				return tab.Box;
		}

		if ( InventoryScreenPointer.PanelBoxContainsScreen( _resetButton, pos ) )
			return _resetButton;

		if ( _tabIndex == _optionsTabIndex )
		{
			foreach ( var option in _optionButtons )
			{
				if ( InventoryScreenPointer.PanelBoxContainsScreen( option.Box, pos ) )
					return option.Box;
			}

			return null;
		}

		if ( _tabIndex < _slotsByTab.Count )
		{
			foreach ( var slot in _slotsByTab[_tabIndex] )
			{
				if ( InventoryScreenPointer.PanelBoxContainsScreen( slot.Box, pos ) )
					return slot.Box;
			}
		}

		return null;
	}

	void SetHovered( Panel hit )
	{
		if ( ReferenceEquals( hit, _hovered ) )
			return;

		var previous = _hovered;
		_hovered = hit;
		RestyleBox( previous );
		RestyleBox( _hovered );
	}

	void RestyleBox( Panel box )
	{
		if ( box is null || !box.IsValid() )
			return;

		var hovered = ReferenceEquals( box, _hovered );
		foreach ( var tab in _tabs )
		{
			if ( ReferenceEquals( tab.Box, box ) )
			{
				UiStyle.Tab( box, tab.Index == _tabIndex || hovered );
				return;
			}
		}

		if ( _tabIndex < _slotsByTab.Count )
		{
			foreach ( var slot in _slotsByTab[_tabIndex] )
			{
				if ( !ReferenceEquals( slot.Box, box ) )
					continue;

				UiStyle.SetSlotState( box, ReferenceEquals( slot, _capturing ) ? UiSlotState.Active : hovered ? UiSlotState.Hover : UiSlotState.Idle );
				return;
			}
		}

		UiStyle.SetButtonState( box, UiButton.Default, hovered, pressed: false, disabled: false );
	}

	void SelectTab( int index )
	{
		CancelCapture();
		_tabIndex = Math.Clamp( index, 0, _tabPages.Count - 1 );
		for ( var i = 0; i < _tabPages.Count; i++ )
			_tabPages[i].Style.Set( "display", i == _tabIndex ? "flex" : "none" );

		foreach ( var tab in _tabs )
			UiStyle.Tab( tab.Box, tab.Index == _tabIndex );

		SetText( _hintLabel, _tabIndex == _optionsTabIndex ? OptionsHint : BindingHint );
		_hovered = null;
	}

	// ---- Key capture -----------------------------------------------------------------------------------------------

	void BeginCapture( SlotBox slot )
	{
		CancelCapture();
		_capturing = slot;
		_captureWaitingForMouseUp = true;
		_captureFinished = false;
		_capturedKeys = null;
		slot.Label.Text = "Press a key…";
		RestyleBox( slot.Box );
		SetStatus( $"{slot.Action.Title}, key {slot.Slot + 1}: press the new key (Backspace empties it, Escape cancels)." );
	}

	void TickCapture()
	{
		if ( _capturing is null )
			return;

		if ( _captureWaitingForMouseUp )
		{
			if ( GameInput.KeyDown( GameInput.LeftMouse ) )
				return;

			_captureWaitingForMouseUp = false;
			Input.Keyboard.Capture( keys =>
			{
				_capturedKeys = keys;
				_captureFinished = true;
			} );
			return;
		}

		if ( !_captureFinished )
			return;

		var slot = _capturing;
		var keys = _capturedKeys;
		_capturing = null;
		_captureFinished = false;
		_capturedKeys = null;
		RestyleBox( slot.Box );

		if ( keys is null || keys.Count == 0 )
		{
			// Escape (or the window losing focus) backs out; the same Escape must not close the menu.
			_sinceCaptureCancelled = 0f;
			SetStatus( "Cancelled — nothing changed." );
			Refresh();
			return;
		}

		ApplyCapturedKey( slot, keys[keys.Count - 1] );
	}

	void ApplyCapturedKey( SlotBox slot, string rawKey )
	{
		var key = ControlBindings.NormalizeKey( rawKey );
		if ( key == "BACKSPACE" )
		{
			ControlBindings.Clear( slot.Action.Name, slot.Slot );
			SetStatus( $"{slot.Action.Title}: key {slot.Slot + 1} emptied." );
			Refresh();
			return;
		}

		if ( !ControlBindings.TryBind( slot.Action.Name, slot.Slot, key, out var conflict ) )
		{
			SetStatus( conflict is not null
				? $"{ControlBindings.DisplayName( key )} is on {conflict.Title} — {slot.Action.Title} and {conflict.Title} can't share a key."
				: $"{ControlBindings.DisplayName( key )} can't be bound." );
			Refresh();
			return;
		}

		ControlBindings.ActionsUsing( key, _scratchActions );
		var others = new List<string>();
		foreach ( var action in _scratchActions )
		{
			if ( !ReferenceEquals( action, slot.Action ) )
				others.Add( action.Title );
		}

		SetStatus( others.Count == 0
			? $"{slot.Action.Title}: {ControlBindings.DisplayName( key )}."
			: $"{slot.Action.Title}: {ControlBindings.DisplayName( key )} — also {string.Join( ", ", others )}." );
		Refresh();
	}

	void CancelCapture()
	{
		if ( _capturing is null )
			return;

		var slot = _capturing;
		_capturing = null;
		if ( !_captureWaitingForMouseUp )
			Input.Keyboard.CancelCapture();
		_captureWaitingForMouseUp = false;
		_captureFinished = false;
		RestyleBox( slot.Box );
		Refresh();
	}

	/// <summary>An Escape that cancelled a key capture (this frame or a moment ago) is spent: the menu stays open.</summary>
	public bool TryConsumeEscape()
	{
		if ( IsCapturing )
		{
			CancelCapture();
			SetStatus( "Cancelled — nothing changed." );
			return true;
		}

		return _sinceCaptureCancelled < CaptureEscapeGraceSeconds;
	}

	public void OnShown()
	{
		SetStatus( "" );
		Refresh();
	}

	public void OnHidden()
	{
		CancelCapture();
		SetHovered( null );
	}

	// ---- Options ---------------------------------------------------------------------------------------------------

	void InvokeOption( string id )
	{
		switch ( id )
		{
			case "grapple_pro":
				GrappleControlSchemeStore.Set( GrappleControlScheme.Pro );
				SetStatus( "Grapple: reel in E, pay out Q." );
				break;
			case "grapple_training":
				GrappleControlSchemeStore.Set( GrappleControlScheme.TrainingWheels );
				SetStatus( "Grapple: reel in Space, pay out Ctrl." );
				break;
			case "autoreel_off":
				CombatControlSettings.SetGrappleAutoReel( GrappleAutoReelMode.Off );
				SetStatus( "Grapple auto reel-in: off." );
				break;
			case "autoreel_scroll":
				CombatControlSettings.SetGrappleAutoReel( GrappleAutoReelMode.Scroll );
				SetStatus( "Grapple auto reel-in: scroll right after firing the hook." );
				break;
			case "autoreel_doubletap":
				CombatControlSettings.SetGrappleAutoReel( GrappleAutoReelMode.DoubleTap );
				SetStatus( "Grapple auto reel-in: double tap reel in." );
				break;
			case "sensitivity_down":
				CombatControlSettings.SetSensitivity( CombatControlSettings.Sensitivity - 1 );
				break;
			case "sensitivity_up":
				CombatControlSettings.SetSensitivity( CombatControlSettings.Sensitivity + 1 );
				break;
			default:
				if ( id.StartsWith( "toggle_", StringComparison.Ordinal ) && int.TryParse( id.AsSpan( 7 ), out var index )
				     && index >= 0 && index < Toggles.Length )
					Toggles[index].Set( !Toggles[index].Get() );
				break;
		}

		Refresh();
	}

	void Refresh()
	{
		_shownVersion = ControlBindings.Version;

		foreach ( var slots in _slotsByTab )
		{
			foreach ( var slot in slots )
			{
				if ( ReferenceEquals( slot, _capturing ) )
					continue;

				SetText( slot.Label, ControlBindings.DisplayName( ControlBindings.Get( slot.Action.Name, slot.Slot ) ) );
				slot.Label.Style.FontColor = ControlBindings.Get( slot.Action.Name, slot.Slot ) is null
					? UiTheme.Colors.TextMutedColor
					: UiTheme.Colors.TextPrimaryColor;
			}
		}

		for ( var i = 0; i < Toggles.Length && i < _toggleLabels.Count; i++ )
			SetText( _toggleLabels[i], Toggles[i].Get() ? "ON" : "OFF" );

		for ( var i = 0; i < _autoReelLabels.Length; i++ )
		{
			if ( _autoReelLabels[i] is { } label && label.IsValid() )
				label.Style.FontColor = i == (int)CombatControlSettings.GrappleAutoReel ? UiTheme.Colors.TextPrimaryColor : UiTheme.Colors.TextMutedColor;
		}

		SetText( _sensitivityLabel, $"{CombatControlSettings.Sensitivity}" );
		SetText( _grappleStateLabel, GrappleControlSchemeStore.IsTrainingWheels ? "Now: Training" : "Now: Pro / own" );
	}

	void SetStatus( string text ) => SetText( _statusLabel, text );

	static void SetText( Label label, string text )
	{
		if ( label is not null && label.IsValid() && label.Text != text )
			label.Text = text;
	}
}
