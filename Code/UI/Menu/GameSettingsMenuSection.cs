using System;
using System.Collections.Generic;
using Game;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Settings / pause page: root menu + in-place sub-pages (back ascends to root). A column on the right edge with no backdrop
/// (Mark 2026-12-16: "make the settings menu appear on the right side so i can see the player when paused"); its width follows
/// the page shown (<see cref="PanelWidthFor"/>), so the root list is narrow and the wide pages grow leftwards.
/// </summary>
public sealed class GameSettingsMenuSection : IPlayerMenuSection
{
	public const float ButtonWidth = 360f;
	public const float ButtonGap = 10f;

	public string SectionId => "settings";

	/// <summary>Per instance, not static: a hotload keeps static arrays, so a page added here would not show until a restart.</summary>
	readonly (string Id, string Title)[] SubPages =
	{
		// Not on the root list (Mark 2026-12-16: "get rid of the character page of the settings page"): only the first-join
		// character creator and character_edit open it (PlayerScreenHud.TickCharacterCreatorRequest).
		( "character", "Character" ),
		( "game_settings", "Game settings" ),
		( "controls", "Controls" ),
		( "audio", "Audio" ),
		( "video", "Video" ),
		( "player_stats", "Player stats" ),
		( "dev_tools", "Dev tools" ),
		// Not on the root list: opened from Dev tools → Show all items, and Back returns there.
		( "dev_items", "All items" ),
		// The Bugs button on the root list (above Quit to menu) opens it: the bug report form under the bug icon.
		( "bug_report", "Help" ),
	};

	/// <summary>Material icon button size (Mark's menu rule: icon buttons ≈ 52 px).</summary>
	const float IconButtonSize = 52f;

	/// <summary>Material icon of the bug report (the old footer button's): the Bugs button and the Help page title.</summary>
	const string BugIconName = "bug_report";

	/// <summary>One Dev tools column; the page sets two side by side.</summary>
	const float DevColumnWidth = ButtonWidth + 120f;
	const float DevColumnGap = 48f;
	/// <summary>Inside the Dev tools scroll list, around the two columns.</summary>
	const float DevScrollPadding = 10f;
	/// <summary>The Dev tools page's content: the two columns, the list padding and the scrollbar beside it.</summary>
	static float DevToolsPageWidth => DevColumnWidth * 2f + DevColumnGap + DevScrollPadding * 2f + UiScrollView.BarWidth + UiScrollView.BarGap;

	/// <summary>The root list's column: the buttons plus the section padding, border and some air.</summary>
	const float RootPanelWidth = ButtonWidth + 80f;
	/// <summary>Around a sub-page's content: its body padding (24 a side), the section padding (12 a side), border and spare.</summary>
	const float SubPageChromeWidth = 24f * 2f + 12f * 2f + 12f;

	Panel _sectionRoot;
	Panel _rootHeader;
	Panel _subHeader;
	Label _subHeaderTitle;
	IconPanel _subHeaderIcon;
	Panel _contentHost;
	Panel _rootPage;
	Panel _subPageHost;

	readonly Dictionary<string, Panel> _subPageById = new();
	readonly List<SettingsMenuButtonPanel> _rootButtons = new();
	readonly List<SettingsMenuButtonPanel> _gameSettingButtons = new();
	readonly List<SettingsMenuButtonPanel> _devToolButtons = new();
	readonly List<SettingsMenuButtonPanel> _audioButtons = new();
	VolumeSlider _musicSlider;
	VolumeSlider _sfxSlider;
	/// <summary>The slider whose track was pressed and is still held (Attack1 down).</summary>
	VolumeSlider _dragSlider;
	Label _damageInfoLabel;
	Label _flipSwordLabel;
	Label _hintsLabel;
	Label _hintsResetLabel;
	ControlsMenuPage _controlsPage;
	Label _allCraftingLabel;
	Label _showAllRecipesLabel;
	Label _legacyWeaponsLabel;
	/// <summary>
	/// The Dev tools page's buttons scroll (Mark 2026-12-23: "we ran out of room for the buttons can you add a scroll bar and make
	/// sure they appear on the page entirely"): the HUD forwards the wheel and the scrollbar pointer, and a button only answers
	/// the cursor inside the visible list.
	/// </summary>
	UiScrollView _devToolsScroll;
	Label _showAllItemsLabel;
	DevItemsPage _devItemsPage;
	Label _staminaLabel;
	Label _playtestLabel;
	Label _dayLockLabel;
	Label _carryWeightLabel;
	Label _fallDamageLabel;
	Label _infiniteHealthLabel;
	Label _downedStateLabel;
	Label _slowMotionLabel;
	Label _resyncLabel;
	Label _clearBodiesLabel;
	Label _botLabel;
	Label _botReportLabel;
	Label _duelMatrixLabel;
	Label _duelFeralLabel;
	/// <summary>The root page's Save button: "Save", then what the last click did until the menu opens again.</summary>
	Label _saveLabel;
	Label _scavDifficultyLabel;
	Label _scavEasierLabel;
	Label _scavHarderLabel;
	Label _wingsuitLevelLabel;
	Label _wingsuitLowerLabel;
	Label _wingsuitHigherLabel;
	SettingsMenuButtonPanel _staminaButton;
	SettingsMenuButtonPanel _dayLockButton;
	SettingsMenuBackButtonPanel _backButton;
	BugReportPage _bugReportPage;
	CharacterCreatorPage _characterPage;
	Label _characterCreatorLabel;
	string _activeSubPageId;
	/// <summary>A sub-page to show the next time the panel opens (the first-join character page).</summary>
	string _pendingSubPageId;

	/// <summary>Set by the HUD: closes the whole menu (Done on the character page).</summary>
	public Action CloseMenu { get; set; }

	bool _menuOpen;
	bool _panelVisible;

	public void Build( Panel menuColumn )
	{
		// Saved volumes reach the mixers as soon as the HUD exists, not only when the Audio page opens.
		AudioVolumeSettings.EnsureLoaded();

		_sectionRoot = new Panel { Parent = menuColumn };
		_sectionRoot.Style.Set( "position", "relative" );
		// Width per page (ApplyNavigationState); never wider than the right-side anchor.
		_sectionRoot.Style.Width = Length.Pixels( RootPanelWidth );
		_sectionRoot.Style.Set( "max-width", "100%" );
		_sectionRoot.Style.Set( "flex-shrink", "0" );
		_sectionRoot.Style.Height = Length.Percent( 100 );
		_sectionRoot.Style.Set( "pointer-events", "auto" );
		_sectionRoot.Style.Set( "flex-direction", "column" );
		_sectionRoot.Style.Set( "align-items", "stretch" );
		_sectionRoot.Style.PaddingTop = Length.Pixels( 10f );
		_sectionRoot.Style.PaddingBottom = Length.Pixels( 10f );
		_sectionRoot.Style.PaddingLeft = Length.Pixels( 12f );
		_sectionRoot.Style.PaddingRight = Length.Pixels( 12f );
		UiStyle.Surface( _sectionRoot, UiSurface.Frame );

		_rootHeader = new Panel { Parent = _sectionRoot };
		_rootHeader.Style.Set( "flex-direction", "row" );
		_rootHeader.Style.Set( "align-items", "center" );
		_rootHeader.Style.Set( "justify-content", "center" );
		_rootHeader.Style.Set( "width", "100%" );
		_rootHeader.Style.Set( "margin-bottom", "8px" );
		_rootHeader.Style.Set( "flex-shrink", "0" );

		var rootTitle = new Label { Parent = _rootHeader, Text = "Settings" };
		UiStyle.Text( rootTitle, UiText.Title, CraftingMenuSection.CraftingTitleFontSize );

		_subHeader = new Panel { Parent = _sectionRoot };
		_subHeader.Style.Set( "position", "relative" );
		_subHeader.Style.Set( "width", "100%" );
		_subHeader.Style.Set( "min-height", "44px" );
		_subHeader.Style.Set( "margin-bottom", "8px" );
		_subHeader.Style.Set( "flex-shrink", "0" );
		_subHeader.Style.Set( "display", "none" );

		var subTitleWrap = new Panel { Parent = _subHeader };
		subTitleWrap.Style.Set( "position", "absolute" );
		subTitleWrap.Style.Set( "left", "0" );
		subTitleWrap.Style.Set( "right", "0" );
		subTitleWrap.Style.Set( "top", "0" );
		subTitleWrap.Style.Set( "bottom", "0" );
		subTitleWrap.Style.Set( "flex-direction", "row" );
		subTitleWrap.Style.Set( "align-items", "center" );
		subTitleWrap.Style.Set( "justify-content", "center" );
		subTitleWrap.Style.Set( "pointer-events", "none" );

		// The bug icon beside the title on the Help page only (ApplyNavigationState).
		_subHeaderIcon = new IconPanel { Parent = subTitleWrap, Text = BugIconName };
		_subHeaderIcon.Style.FontSize = Length.Pixels( 30f );
		_subHeaderIcon.Style.FontColor = UiTheme.Colors.TextPrimaryColor;
		_subHeaderIcon.Style.Set( "margin-right", "10px" );
		_subHeaderIcon.Style.Set( "pointer-events", "none" );
		_subHeaderIcon.Style.Set( "display", "none" );

		_subHeaderTitle = new Label { Parent = subTitleWrap, Text = "" };
		UiStyle.Text( _subHeaderTitle, UiText.Title, CraftingMenuSection.CraftingTitleFontSize );
		_subHeaderTitle.Style.Set( "text-align", "center" );

		var subBack = new SettingsMenuBackButtonPanel { Parent = _subHeader, Section = this };
		_backButton = subBack;
		subBack.Style.Set( "position", "absolute" );
		subBack.Style.Set( "left", "0" );
		subBack.Style.Set( "top", "0" );
		subBack.Style.Set( "z-index", "2" );
		subBack.Style.Set( "flex-direction", "row" );
		subBack.Style.Set( "align-items", "center" );
		subBack.Style.Set( "pointer-events", "none" );
		subBack.Style.PaddingTop = Length.Pixels( 6f );
		subBack.Style.PaddingBottom = Length.Pixels( 6f );
		subBack.Style.PaddingLeft = Length.Pixels( 12f );
		subBack.Style.PaddingRight = Length.Pixels( 12f );
		UiStyle.Button( subBack, UiButton.Default );
		subBack.Style.Set( "pointer-events", "none" );

		var subBackLabel = new Label { Parent = subBack, Text = "Back" };
		UiStyle.ButtonLabel( subBackLabel, UiButton.Default, CraftingMenuSection.SectionEntryFontSize );

		_contentHost = new Panel { Parent = _sectionRoot };
		_contentHost.Style.Set( "position", "relative" );
		_contentHost.Style.Set( "flex-grow", "1" );
		_contentHost.Style.Set( "width", "100%" );
		_contentHost.Style.Set( "min-height", "280px" );

		_rootPage = new Panel { Parent = _contentHost };
		_rootPage.Style.Set( "position", "absolute" );
		_rootPage.Style.Set( "left", "0" );
		_rootPage.Style.Set( "top", "0" );
		_rootPage.Style.Set( "right", "0" );
		_rootPage.Style.Set( "bottom", "0" );
		_rootPage.Style.Set( "flex-direction", "column" );
		_rootPage.Style.Set( "align-items", "center" );
		_rootPage.Style.Set( "justify-content", "center" );
		_rootPage.Style.Set( "pointer-events", "auto" );

		var buttonColumn = new Panel { Parent = _rootPage };
		buttonColumn.Style.Set( "flex-direction", "column" );
		buttonColumn.Style.Set( "align-items", "stretch" );
		buttonColumn.Style.Set( "gap", $"{ButtonGap}px" );
		buttonColumn.Style.Width = Length.Pixels( ButtonWidth );

		_rootButtons.Clear();
		AddMenuButton( buttonColumn, "game_settings", "Game settings" );
		AddMenuButton( buttonColumn, "controls", "Controls" );
		AddMenuButton( buttonColumn, "audio", "Audio" );
		AddMenuButton( buttonColumn, "video", "Video" );
		AddMenuButton( buttonColumn, "player_stats", "Player stats" );
		AddMenuButton( buttonColumn, "dev_tools", "Dev tools" );
		_saveLabel = AddMenuButton( buttonColumn, "save_game", "Save" );
		// Above Quit to menu (Mark 2026-12-16); opens the Help page (the bug report). Replaces the old footer bug icon.
		AddMenuButton( buttonColumn, "bug_report", "Bugs", BugIconName );
		AddMenuButton( buttonColumn, "quit_menu", "Quit to menu" );
		AddMenuButton( buttonColumn, "quit_desktop", "Quit to desktop" );

		_subPageHost = new Panel { Parent = _contentHost };
		_subPageHost.Style.Set( "position", "absolute" );
		_subPageHost.Style.Set( "left", "0" );
		_subPageHost.Style.Set( "top", "0" );
		_subPageHost.Style.Set( "right", "0" );
		_subPageHost.Style.Set( "bottom", "0" );
		_subPageHost.Style.Set( "flex-direction", "column" );
		_subPageHost.Style.Set( "align-items", "stretch" );
		_subPageHost.Style.Set( "pointer-events", "auto" );
		_subPageHost.Style.Set( "display", "none" );

		for ( var i = 0; i < SubPages.Length; i++ )
			BuildSubPage( SubPages[i].Id, SubPages[i].Title );

		BuildConfirm();
		NavigateToRoot();
		UpdateVisibility();
	}

	// ---- Yes / Cancel popup (quit to menu, quit to desktop, reset controls) ----

	Panel _confirmLayer;
	Label _confirmMessage;
	Label _confirmYesLabel;
	SettingsMenuButtonPanel _confirmYes;
	SettingsMenuButtonPanel _confirmCancel;
	Action _confirmAction;

	bool IsConfirmOpen => _confirmAction is not null;

	/// <summary>Covers the whole section; while it is up only its two buttons can be clicked.</summary>
	void BuildConfirm()
	{
		_confirmLayer = new Panel { Parent = _sectionRoot };
		_confirmLayer.Style.Set( "position", "absolute" );
		_confirmLayer.Style.Set( "left", "0" );
		_confirmLayer.Style.Set( "top", "0" );
		_confirmLayer.Style.Set( "right", "0" );
		_confirmLayer.Style.Set( "bottom", "0" );
		_confirmLayer.Style.Set( "z-index", "20" );
		_confirmLayer.Style.Set( "align-items", "center" );
		_confirmLayer.Style.Set( "justify-content", "center" );
		_confirmLayer.Style.Set( "display", "none" );
		UiStyle.Backdrop( _confirmLayer );

		// One button width plus padding, so the popup fits the narrow root column; Yes above Cancel.
		var card = new Panel { Parent = _confirmLayer };
		card.Style.Set( "flex-direction", "column" );
		card.Style.Set( "align-items", "center" );
		card.Style.Width = Length.Pixels( ButtonWidth + 32f );
		card.Style.PaddingTop = Length.Pixels( 24f );
		card.Style.PaddingBottom = Length.Pixels( 20f );
		card.Style.PaddingLeft = Length.Pixels( 16f );
		card.Style.PaddingRight = Length.Pixels( 16f );
		UiStyle.Surface( card, UiSurface.Frame );

		_confirmMessage = new Label { Parent = card, Text = "" };
		UiStyle.Text( _confirmMessage, UiText.Header, CraftingMenuSection.SectionHeaderFontSize );
		_confirmMessage.Style.Set( "text-align", "center" );
		_confirmMessage.Style.Set( "white-space", "normal" );
		_confirmMessage.Style.MarginBottom = Length.Pixels( 20f );

		var row = new Panel { Parent = card };
		row.Style.Set( "flex-direction", "column" );
		row.Style.Set( "gap", $"{ButtonGap}px" );
		row.Style.Width = Length.Percent( 100 );

		_confirmYes = new SettingsMenuButtonPanel { Parent = row, Section = this, ActionId = "confirm_yes" };
		StyleMenuButton( _confirmYes, UiButton.Danger );
		_confirmYes.Style.Set( "justify-content", "center" );
		_confirmYesLabel = new Label { Parent = _confirmYes, Text = "" };
		UiStyle.ButtonLabel( _confirmYesLabel, UiButton.Danger, CraftingMenuSection.ItemNameFontSize );

		_confirmCancel = new SettingsMenuButtonPanel { Parent = row, Section = this, ActionId = "confirm_cancel" };
		StyleMenuButton( _confirmCancel, UiButton.Default );
		_confirmCancel.Style.Set( "justify-content", "center" );
		var cancelLabel = new Label { Parent = _confirmCancel, Text = "Cancel" };
		UiStyle.ButtonLabel( cancelLabel, UiButton.Default, CraftingMenuSection.ItemNameFontSize );
	}

	/// <summary>Asks first: <paramref name="onConfirm"/> runs only on a click of the red button.</summary>
	void ShowConfirm( string message, string confirmLabel, Action onConfirm )
	{
		if ( _confirmLayer is null || onConfirm is null )
			return;

		_confirmAction = onConfirm;
		SetLabel( _confirmMessage, message );
		SetLabel( _confirmYesLabel, confirmLabel );
		_confirmLayer.Style.Set( "display", "flex" );
		SetHoveredButton( null );
	}

	void HideConfirm()
	{
		_confirmAction = null;
		_confirmLayer?.Style.Set( "display", "none" );
	}

	void BuildSubPage( string pageId, string titleText )
	{
		var page = new Panel { Parent = _subPageHost };
		page.Style.Set( "position", "absolute" );
		page.Style.Set( "left", "0" );
		page.Style.Set( "top", "0" );
		page.Style.Set( "right", "0" );
		page.Style.Set( "bottom", "0" );
		page.Style.Set( "flex-direction", "column" );
		page.Style.Set( "align-items", "stretch" );
		page.Style.Set( "display", "none" );
		page.Style.Set( "pointer-events", "auto" );

		var body = new Panel { Parent = page };
		body.Style.Set( "flex-grow", "1" );
		body.Style.Set( "flex-direction", "column" );
		body.Style.Set( "align-items", "center" );
		body.Style.Set( "justify-content", "center" );
		body.Style.Set( "width", "100%" );
		body.Style.PaddingLeft = Length.Pixels( 24f );
		body.Style.PaddingRight = Length.Pixels( 24f );

		if ( string.Equals( pageId, "controls", StringComparison.OrdinalIgnoreCase ) )
		{
			// Key bindings (two per action) + the Options tab: ControlsMenuPage.
			_controlsPage = new ControlsMenuPage { RequestConfirm = ShowConfirm };
			_controlsPage.Build( body );
		}
		else if ( string.Equals( pageId, "game_settings", StringComparison.OrdinalIgnoreCase ) )
		{
			var column = new Panel { Parent = body };
			column.Style.Set( "flex-direction", "column" );
			column.Style.Set( "align-items", "stretch" );
			column.Style.Set( "gap", $"{ButtonGap}px" );
			column.Style.Width = Length.Pixels( ButtonWidth + 120f );

			AddDevToolHint( column, "Practice readout under the crosshair: the damage of your last hit and the bonus or penalty from turning with or against the swing." );
			var row = new SettingsMenuButtonPanel { Parent = column, Section = this, ActionId = "damage_info" };
			StyleMenuButton( row, UiButton.Default );
			_gameSettingButtons.Add( row );
			_damageInfoLabel = new Label { Parent = row, Text = "" };
			UiStyle.ButtonLabel( _damageInfoLabel, UiButton.Default, CraftingMenuSection.ItemNameFontSize );

			// Combat: which side the mouse picks (CombatControlSettings.FlipSwordDirections, on by default).
			AddDevToolHint( column, "Combat: with flip on, moving the mouse right swings the right attack and left the left one. Off swaps them." ).Style.Set( "margin-top", "14px" );
			_flipSwordLabel = AddGameSettingButton( column, "flip_sword_directions" );

			// First-time hints (GameHintsHud, saved per player in hints.json): on / off, and show every card once more.
			AddDevToolHint( column, "Hints: a tool's controls the first time it is out, and the getting-started tips after the pod." ).Style.Set( "margin-top", "14px" );
			_hintsLabel = AddGameSettingButton( column, "hints_toggle" );
			_hintsResetLabel = AddGameSettingButton( column, "hints_reset" );
			RefreshGameSettingLabels();
		}
		else if ( string.Equals( pageId, "dev_tools", StringComparison.OrdinalIgnoreCase ) )
		{
			// Dev toggles (DevToolsSettings): one fixed-width button per flag, its label reads the current state.
			// Two fixed-width columns side by side: the flags on the left, the player controls on the right.
			// Playtest mode sits above both (Mark 2026-12-17): one press for the real game's rules, host only.
			// All of it in one scroll list, so no button is cut off however short the window (Mark 2026-12-23).
			_devToolsScroll = new UiScrollView { Parent = body };
			_devToolsScroll.Style.Set( "width", "100%" );
			_devToolsScroll.Style.Set( "flex-grow", "1" );
			_devToolsScroll.Style.Set( "flex-shrink", "1" );
			_devToolsScroll.Style.Set( "flex-basis", "0px" );
			_devToolsScroll.Style.MinHeight = Length.Pixels( 200f );
			_devToolsScroll.Content.Style.Set( "align-items", "stretch" );
			_devToolsScroll.Content.Style.Set( "padding", $"{DevScrollPadding}px" );
			var scrollContent = _devToolsScroll.Content;

			_playtestLabel = AddDevToolButton( scrollContent, "dev_playtest", out var playtestButton );
			playtestButton.Style.Set( "margin-bottom", "14px" );
			var columns = new Panel { Parent = scrollContent };
			columns.Style.Set( "flex-direction", "row" );
			columns.Style.Set( "align-items", "center" );
			columns.Style.Set( "justify-content", "center" );
			columns.Style.Set( "gap", $"{DevColumnGap}px" );

			var column = AddDevToolColumn( columns );
			BuildDevPlayersColumn( AddDevToolColumn( columns ) );

			AddDevToolHint( column, "Crafting menu: every recipe in your pocket and free (dev), or only where it belongs - workbench and stations." );
			_allCraftingLabel = AddDevToolButton( column, "dev_all_crafting", out _ );
			// No hint of its own (the column is full): the label says what OFF means.
			_showAllRecipesLabel = AddDevToolButton( column, "dev_show_all_recipes", out _ );
			// Legacy weapons (Mark 2026-12-23): the weapons off his Items sheet, crafted only with this on. Host-wide.
			_legacyWeaponsLabel = AddDevToolButton( column, "dev_legacy_weapons", out _ );

			AddDevToolHint( column, "Your wingsuit (next time you open it): 1 drag suit, 2 light wingsuit, 3 wingsuit, 4 powered (Shift burns fuel)." ).Style.Set( "margin-top", "14px" );
			_wingsuitLevelLabel = AddDevStepperRow( column, "dev_wingsuit_lower", "dev_wingsuit_higher", out _wingsuitLowerLabel, out _wingsuitHigherLabel );

			AddDevToolHint( column, "Everyone on the server (host only):" ).Style.Set( "margin-top", "14px" );
			_staminaLabel = AddDevToolButton( column, "dev_stamina", out _staminaButton );
			_infiniteHealthLabel = AddDevToolButton( column, "dev_infinite_health", out _ );
			_dayLockLabel = AddDevToolButton( column, "dev_day_lock", out _dayLockButton );
			_carryWeightLabel = AddDevToolButton( column, "dev_carry_weight", out _ );
			_fallDamageLabel = AddDevToolButton( column, "dev_fall_damage", out _ );
			// Downed state (Mark 2026-12-28: "the standard setting in full release mode"): on by default, forced on by playtest mode.
			_downedStateLabel = AddDevToolButton( column, "dev_downed_state", out _ );
			_slowMotionLabel = AddDevToolButton( column, "dev_slow_motion", out _ );
			_characterCreatorLabel = AddDevToolButton( column, "dev_character_creator", out _ );
			_scavDifficultyLabel = AddDevStepperRow( column, "dev_scav_easier", "dev_scav_harder", out _scavEasierLabel, out _scavHarderLabel );

			AddDevToolHint( column, "Out of sync after a code change: the host sends everything to everyone again." ).Style.Set( "margin-top", "14px" );
			_resyncLabel = AddDevToolButton( column, "dev_resync", out _ );

			// Killed bodies lie a minute (CorpseSystem, Mark 2026-12-27); this removes them all now. Anyone asks, the host does it.
			AddDevToolHint( column, $"Killed enemies and animals lie {CorpseSystem.BodySeconds:0} s (at most {CorpseSystem.MaxBodies}). Remove them all now:" ).Style.Set( "margin-top", "14px" );
			_clearBodiesLabel = AddDevToolButton( column, "dev_clear_bodies", out _ );

			// The playtest bot (Mark 2026-12-30): plays this pawn and counts what it finds. It waits while this menu is open.
			AddDevToolHint( column, "Playtest bot: plays your pawn and writes a report of what it saw (use the test character):" ).Style.Set( "margin-top", "14px" );
			_botLabel = AddDevToolButton( column, "dev_bot_toggle", out _ );
			_botReportLabel = AddDevToolButton( column, "dev_bot_report", out _ );

			// Human-like duel bots (Mark 2026-12-30): two bots with human reaction times fight to find gaps in the combat.
			AddDevToolHint( column, "Duel bots: human-like fighters, report on spam and reaction gaps (data/2Tgames/playtest/duel):" ).Style.Set( "margin-top", "14px" );
			_duelMatrixLabel = AddDevToolButton( column, "dev_duel_matrix", out _ );
			_duelFeralLabel = AddDevToolButton( column, "dev_duel_feral", out _ );
			RefreshDevToolLabels();
		}
		else if ( string.Equals( pageId, "dev_items", StringComparison.OrdinalIgnoreCase ) )
		{
			_devItemsPage = new DevItemsPage();
			_devItemsPage.Build( body );
		}
		else if ( string.Equals( pageId, "audio", StringComparison.OrdinalIgnoreCase ) )
		{
			var column = new Panel { Parent = body };
			column.Style.Set( "flex-direction", "column" );
			column.Style.Set( "align-items", "stretch" );
			column.Style.Set( "gap", $"{ButtonGap + 8f}px" );
			column.Style.Width = Length.Pixels( AudioRowWidth );

			_audioButtons.Clear();
			_musicSlider = AddVolumeSlider( column, "Music", "audio_music", isMusic: true );
			_sfxSlider = AddVolumeSlider( column, "Sound effects", "audio_sfx", isMusic: false );
			RefreshVolumeSliders();
		}
		else if ( string.Equals( pageId, "bug_report", StringComparison.OrdinalIgnoreCase ) )
		{
			_bugReportPage = new BugReportPage();
			_bugReportPage.Build( body );
		}
		else if ( string.Equals( pageId, "character", StringComparison.OrdinalIgnoreCase ) )
		{
			_characterPage = new CharacterCreatorPage { Finished = () => CloseMenu?.Invoke() };
			_characterPage.Build( body );
		}
		else
		{
			var placeholder = new Label { Parent = body, Text = $"{titleText} options coming soon." };
			UiStyle.Text( placeholder, UiText.Secondary, CraftingMenuSection.SectionEntryFontSize );
			placeholder.Style.Set( "text-align", "center" );
			placeholder.Style.Set( "white-space", "normal" );
		}

		_subPageById[pageId] = page;
	}

	Label AddMenuButton( Panel parent, string actionId, string labelText, string iconName = null )
	{
		var row = new SettingsMenuButtonPanel
		{
			Parent = parent,
			Section = this,
			ActionId = actionId
		};
		var kind = ButtonKindFor( actionId );
		StyleMenuButton( row, kind );
		_rootButtons.Add( row );

		if ( !string.IsNullOrEmpty( iconName ) )
		{
			var icon = new IconPanel { Parent = row, Text = iconName };
			icon.Style.FontSize = Length.Pixels( CraftingMenuSection.ItemNameFontSize * 1.4f );
			icon.Style.FontColor = UiTheme.Colors.TextPrimaryColor;
			icon.Style.Set( "margin-right", "8px" );
			icon.Style.Set( "pointer-events", "none" );
		}

		var label = new Label { Parent = row, Text = labelText };
		UiStyle.ButtonLabel( label, kind, CraftingMenuSection.ItemNameFontSize );
		return label;
	}

	/// <summary>Game settings page: the toggle labels read the saved state.</summary>
	void RefreshGameSettingLabels()
	{
		SetLabel( _damageInfoLabel, $"Show damage information: {OnOff( CombatControlSettings.ShowDamageInfo )}" );
		SetLabel( _flipSwordLabel, $"Flip sword directions: {OnOff( CombatControlSettings.FlipSwordDirections )}" );
		SetLabel( _hintsLabel, $"Show hints: {OnOff( GameHintsStore.Enabled )}" );
		SetLabel( _hintsResetLabel, "Show all hints again" );
	}

	Label AddGameSettingButton( Panel column, string actionId )
	{
		var row = new SettingsMenuButtonPanel { Parent = column, Section = this, ActionId = actionId };
		StyleMenuButton( row, UiButton.Default );
		_gameSettingButtons.Add( row );
		var label = new Label { Parent = row, Text = "" };
		UiStyle.ButtonLabel( label, UiButton.Default, CraftingMenuSection.ItemNameFontSize );
		return label;
	}

	static Label AddDevToolHint( Panel parent, string text )
	{
		var hint = new Label { Parent = parent, Text = text };
		UiStyle.Text( hint, UiText.Secondary, CraftingMenuSection.SectionEntryFontSize );
		hint.Style.Set( "text-align", "center" );
		hint.Style.Set( "white-space", "normal" );
		hint.Style.Set( "margin-bottom", "4px" );
		return hint;
	}

	static Panel AddDevToolColumn( Panel parent )
	{
		var column = new Panel { Parent = parent };
		column.Style.Set( "flex-direction", "column" );
		column.Style.Set( "align-items", "stretch" );
		column.Style.Set( "gap", $"{ButtonGap}px" );
		column.Style.Set( "flex-shrink", "0" );
		column.Style.Width = Length.Pixels( DevColumnWidth );
		return column;
	}

	// ---- Dev tools: players (DevPlayerControls) — [<] name [>] cycler, then bring / go to / respawn ----

	/// <summary>The scene is scanned for pawns this often while the page is open, never per frame.</summary>
	const float DevPlayerListRefreshSeconds = 0.5f;

	readonly List<PlayerVitals> _devPlayers = new();
	RealTimeSince _sinceDevPlayerScan = 999f;
	/// <summary>The cycler's pick, by pawn id, so it survives players joining and leaving.</summary>
	Guid _devPlayerId;
	string _devPlayerStatus = "";
	Label _devPlayerNameLabel;
	Label _unstuckLabel;
	Label _completeQuestLabel;
	Label _devPlayerPrevLabel;
	Label _devPlayerNextLabel;
	Label _devPlayerBringLabel;
	Label _devPlayerGoToLabel;
	Label _devPlayerRespawnLabel;
	Label _devPlayerStatusLabel;

	void BuildDevPlayersColumn( Panel column )
	{
		// Across from Show all recipes (the left column is full): opens the All items page (DevItemsPage).
		AddDevToolHint( column, "Every item in the game: click one to get it." );
		_showAllItemsLabel = AddDevToolButton( column, "dev_show_all_items", out _ );
		// Anyone, host or client: your own pawn to spawn, once per world load (row 226, PlayerMovement.FallRescue.cs).
		// No hint of its own (the column is full): the label says it.
		_unstuckLabel = AddDevToolButton( column, "dev_unstuck", out _ );
		// Complete quest (Mark 2026-12-27): your own tracked quest, rewards paid as usual (QuestTracker.CompleteTracked).
		_completeQuestLabel = AddDevToolButton( column, "dev_complete_quest", out _ );

		AddDevToolHint( column, "Players (host only): pick one, then move or respawn them." ).Style.Set( "margin-top", "14px" );

		var row = new Panel { Parent = column };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "align-items", "center" );
		row.Style.Set( "gap", $"{ButtonGap}px" );
		row.Style.Set( "width", "100%" );

		_devPlayerPrevLabel = AddStepButton( row, "dev_player_prev", "<" );
		_devPlayerNameLabel = new Label { Parent = row, Text = "" };
		UiStyle.Text( _devPlayerNameLabel, UiText.Body, CraftingMenuSection.ItemNameFontSize );
		// Zero basis + hidden overflow: a long name is cut, the arrows never move.
		_devPlayerNameLabel.Style.Set( "flex-grow", "1" );
		_devPlayerNameLabel.Style.Set( "flex-basis", "0" );
		_devPlayerNameLabel.Style.Set( "overflow", "hidden" );
		_devPlayerNameLabel.Style.Set( "text-align", "center" );
		_devPlayerNameLabel.Style.Set( "white-space", "nowrap" );
		_devPlayerNextLabel = AddStepButton( row, "dev_player_next", ">" );

		_devPlayerBringLabel = AddDevToolButton( column, "dev_player_bring", out _ );
		_devPlayerGoToLabel = AddDevToolButton( column, "dev_player_goto", out _ );
		_devPlayerRespawnLabel = AddDevToolButton( column, "dev_player_respawn", out _ );

		// What the last press did; a fixed height so the column never reflows.
		_devPlayerStatusLabel = new Label { Parent = column, Text = "" };
		UiStyle.Text( _devPlayerStatusLabel, UiText.Secondary, CraftingMenuSection.SectionEntryFontSize );
		_devPlayerStatusLabel.Style.Set( "text-align", "center" );
		_devPlayerStatusLabel.Style.Set( "white-space", "nowrap" );
		_devPlayerStatusLabel.Style.Set( "overflow", "hidden" );
		_devPlayerStatusLabel.Style.Height = Length.Pixels( 24f );

		// Combat debug volumes (host-wide; PlayerCombat.DebugVolumes.cs).
		AddDevToolHint( column, "Combat debug (everyone): the swing's damage sweep, the guard's block volumes, every pawn's hit colliders." )
			.Style.Set( "margin-top", "14px" );
		_damageVolumesLabel = AddDevToolButton( column, "dev_damage_volumes", out _ );
		_blockVolumesLabel = AddDevToolButton( column, "dev_block_volumes", out _ );
		_hitboxesLabel = AddDevToolButton( column, "dev_hitboxes", out _ );

		// Map markers (Mark 2026-12-23: "toggle on the location on the map of: Ferals, animals, scav camps, pois, bismuth
		// spawns? I want buttons for each of these"). Host-wide; drawn on the Map page and the minimap (DevMapMarkers).
		AddDevToolHint( column, "Map markers (everyone): live creatures only where they are streamed in; camps, POIs and levite from the world seed, spawned or not." )
			.Style.Set( "margin-top", "14px" );
		_mapFeralsLabel = AddDevToolButton( column, "dev_map_ferals", out _ );
		_mapAnimalsLabel = AddDevToolButton( column, "dev_map_animals", out _ );
		_mapCampsLabel = AddDevToolButton( column, "dev_map_camps", out _ );
		_mapPoisLabel = AddDevToolButton( column, "dev_map_pois", out _ );
		_mapLeviteLabel = AddDevToolButton( column, "dev_map_levite", out _ );
	}

	Label _damageVolumesLabel;
	Label _blockVolumesLabel;
	Label _hitboxesLabel;
	Label _mapFeralsLabel;
	Label _mapAnimalsLabel;
	Label _mapCampsLabel;
	Label _mapPoisLabel;
	Label _mapLeviteLabel;

	int DevPlayerIndex()
	{
		for ( var i = 0; i < _devPlayers.Count; i++ )
		{
			if ( _devPlayers[i].IsValid() && _devPlayers[i].GameObject.Id == _devPlayerId )
				return i;
		}

		return -1;
	}

	/// <summary>The picked pawn; a pick that left the game falls back to the first player.</summary>
	PlayerVitals SelectedDevPlayer( bool rescan = false )
	{
		if ( rescan || _sinceDevPlayerScan > DevPlayerListRefreshSeconds )
		{
			_sinceDevPlayerScan = 0f;
			DevPlayerControls.CollectPlayers( _devPlayers );
		}

		if ( _devPlayers.Count == 0 )
			return null;

		var index = DevPlayerIndex();
		if ( index < 0 )
		{
			index = 0;
			_devPlayerId = _devPlayers[0].GameObject.Id;
		}

		var player = _devPlayers[index];
		return player.IsValid() ? player : null;
	}

	void StepDevPlayer( int delta )
	{
		if ( SelectedDevPlayer( rescan: true ) is null )
			return;

		var index = ( DevPlayerIndex() + delta + _devPlayers.Count ) % _devPlayers.Count;
		_devPlayerId = _devPlayers[index].GameObject.Id;
		_devPlayerStatus = "";
	}

	void RefreshDevPlayerLabels()
	{
		var host = DevPlayerControls.CanUse;
		var selected = SelectedDevPlayer();
		var local = DevPlayerControls.FindLocal();
		var isSelf = selected is not null && ReferenceEquals( selected, local );

		string name;
		if ( selected is null )
			name = "No players";
		else
		{
			name = $"{DevPlayerControls.NameOf( selected, local )}  {DevPlayerIndex() + 1}/{_devPlayers.Count}";
			if ( isSelf )
				name += "  (you)";
			else if ( local is not null )
				name += $"  {TerrainWorldUnits.EngineToMeters( selected.WorldPosition.Distance( local.WorldPosition ) ):0} m";
		}

		SetLabel( _devPlayerNameLabel, name );
		SetLabel( _devPlayerBringLabel, "Bring them to me" );
		SetLabel( _devPlayerGoToLabel, "Bring me to them" );
		SetLabel( _devPlayerRespawnLabel, isSelf ? "Respawn me" : "Respawn them" );
		SetLabel( _devPlayerStatusLabel, host ? _devPlayerStatus : "Host only" );

		// Greyed = a press does nothing: a client, nobody picked, or moving yourself to yourself.
		var canAct = host && selected is not null;
		var canMove = canAct && !isSelf && local is not null;
		TintDevLabel( _devPlayerNameLabel, host );
		TintDevLabel( _devPlayerPrevLabel, host && _devPlayers.Count > 1 );
		TintDevLabel( _devPlayerNextLabel, host && _devPlayers.Count > 1 );
		TintDevLabel( _devPlayerBringLabel, canMove );
		TintDevLabel( _devPlayerGoToLabel, canMove );
		TintDevLabel( _devPlayerRespawnLabel, canAct );
	}

	static void TintDevLabel( Label label, bool active )
	{
		if ( label is not null && label.IsValid() )
			label.Style.FontColor = active ? UiTheme.Colors.TextPrimaryColor : UiTheme.Colors.TextMutedColor;
	}

	/// <summary>A stepper (scav difficulty, wingsuit level): [-] value [+] on one row, the label a fixed width so the row never reflows.</summary>
	Label AddDevStepperRow( Panel parent, string downActionId, string upActionId, out Label down, out Label up )
	{
		var row = new Panel { Parent = parent };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "align-items", "center" );
		row.Style.Set( "gap", $"{ButtonGap}px" );
		row.Style.Set( "width", "100%" );

		down = AddStepButton( row, downActionId, "-" );
		var value = new Label { Parent = row, Text = "" };
		UiStyle.Text( value, UiText.Body, CraftingMenuSection.ItemNameFontSize );
		value.Style.Set( "flex-grow", "1" );
		value.Style.Set( "text-align", "center" );
		value.Style.Set( "white-space", "nowrap" );
		up = AddStepButton( row, upActionId, "+" );
		return value;
	}

	Label AddStepButton( Panel row, string actionId, string text )
	{
		var label = AddDevToolButton( row, actionId, out var button );
		button.Style.Set( "width", "52px" );
		button.Style.Set( "height", "52px" );
		button.Style.Set( "flex-shrink", "0" );
		button.Style.Set( "justify-content", "center" );
		button.Style.Set( "align-items", "center" );
		button.Style.PaddingLeft = Length.Pixels( 0f );
		button.Style.PaddingRight = Length.Pixels( 0f );
		label.Text = text;
		label.Style.Set( "text-align", "center" );
		return label;
	}

	Label AddDevToolButton( Panel parent, string actionId, out SettingsMenuButtonPanel button )
	{
		var row = new SettingsMenuButtonPanel
		{
			Parent = parent,
			Section = this,
			ActionId = actionId
		};
		StyleMenuButton( row, UiButton.Default );
		_devToolButtons.Add( row );
		button = row;

		var label = new Label { Parent = row, Text = "" };
		UiStyle.ButtonLabel( label, UiButton.Default, CraftingMenuSection.ItemNameFontSize );
		return label;
	}

	// ---- Audio page: [name] [-] [track] [+] [value], every cell a fixed width so nothing reflows ----

	const float AudioRowWidth = 640f;
	/// <summary>[-] / [+] and a click or drag on the track all land on 5 % steps.</summary>
	const float VolumeStep = 0.05f;

	sealed class VolumeSlider
	{
		public bool IsMusic;
		public Panel Track;
		public Panel Fill;
		public Label Value;
	}

	VolumeSlider AddVolumeSlider( Panel parent, string title, string actionPrefix, bool isMusic )
	{
		var row = new Panel { Parent = parent };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "align-items", "center" );
		row.Style.Set( "gap", $"{ButtonGap}px" );
		row.Style.Set( "width", "100%" );
		row.Style.Height = Length.Pixels( IconButtonSize );

		var name = new Label { Parent = row, Text = title };
		UiStyle.Text( name, UiText.Body, CraftingMenuSection.ItemNameFontSize );
		name.Style.Width = Length.Pixels( 170f );
		name.Style.Set( "flex-shrink", "0" );
		name.Style.Set( "white-space", "nowrap" );

		AddVolumeStepButton( row, $"{actionPrefix}_down", "-" );

		// The whole 52 px tall cell is the hit area; the bar inside is the thin visible part.
		var track = new Panel { Parent = row };
		track.Style.Set( "flex-grow", "1" );
		track.Style.Set( "flex-direction", "row" );
		track.Style.Set( "align-items", "center" );
		track.Style.Height = Length.Pixels( IconButtonSize );
		track.Style.Set( "pointer-events", "none" );

		var bar = new Panel { Parent = track };
		bar.Style.Set( "width", "100%" );
		bar.Style.Height = Length.Pixels( 14f );
		bar.Style.Set( "flex-direction", "row" );
		bar.Style.Set( "overflow", "hidden" );
		bar.Style.Set( "border-radius", "4px" );
		bar.Style.BackgroundColor = UiTheme.Colors.BarTrackColor;

		var fill = new Panel { Parent = bar };
		fill.Style.Height = Length.Percent( 100 );
		fill.Style.BackgroundColor = UiTheme.Colors.AccentColor;

		AddVolumeStepButton( row, $"{actionPrefix}_up", "+" );

		var value = new Label { Parent = row, Text = "" };
		UiStyle.Text( value, UiText.Body, CraftingMenuSection.ItemNameFontSize );
		value.Style.Width = Length.Pixels( 64f );
		value.Style.Set( "flex-shrink", "0" );
		value.Style.Set( "text-align", "right" );
		value.Style.Set( "white-space", "nowrap" );

		return new VolumeSlider { IsMusic = isMusic, Track = track, Fill = fill, Value = value };
	}

	void AddVolumeStepButton( Panel row, string actionId, string text )
	{
		var button = new SettingsMenuButtonPanel { Parent = row, Section = this, ActionId = actionId };
		StyleMenuButton( button, UiButton.Default );
		button.Style.Set( "width", $"{IconButtonSize}px" );
		button.Style.Set( "height", $"{IconButtonSize}px" );
		button.Style.Set( "flex-shrink", "0" );
		button.Style.Set( "justify-content", "center" );
		button.Style.Set( "align-items", "center" );
		button.Style.PaddingLeft = Length.Pixels( 0f );
		button.Style.PaddingRight = Length.Pixels( 0f );
		_audioButtons.Add( button );

		var label = new Label { Parent = button, Text = text };
		UiStyle.ButtonLabel( label, UiButton.Default, CraftingMenuSection.ItemNameFontSize );
		label.Style.Set( "text-align", "center" );
	}

	static float VolumeOf( VolumeSlider slider ) =>
		slider.IsMusic ? AudioVolumeSettings.MusicVolume : AudioVolumeSettings.SfxVolume;

	/// <summary>Snaps to the 5 % grid and applies live; the file is written by the caller once the change is final.</summary>
	void SetVolume( VolumeSlider slider, float value )
	{
		value = MathF.Round( Math.Clamp( value, 0f, 1f ) / VolumeStep ) * VolumeStep;
		if ( MathF.Abs( value - VolumeOf( slider ) ) < 0.001f )
			return;

		if ( slider.IsMusic )
			AudioVolumeSettings.SetMusicVolume( value );
		else
			AudioVolumeSettings.SetSfxVolume( value );

		RefreshVolumeSliders();
	}

	void StepVolume( VolumeSlider slider, float delta )
	{
		if ( slider is null )
			return;

		SetVolume( slider, VolumeOf( slider ) + delta );
		AudioVolumeSettings.Save();
	}

	void SetVolumeFromPointer( VolumeSlider slider, Vector2 screenPos )
	{
		var rect = slider.Track.Box.Rect;
		if ( rect.Width <= 1f )
			return;

		SetVolume( slider, ( screenPos.x - rect.Left ) / rect.Width );
	}

	bool TryBeginVolumeDrag( Vector2 screenPos )
	{
		foreach ( var slider in new[] { _musicSlider, _sfxSlider } )
		{
			if ( slider is null || !InventoryScreenPointer.PanelBoxContainsScreen( slider.Track, screenPos ) )
				continue;

			_dragSlider = slider;
			SetVolumeFromPointer( slider, screenPos );
			return true;
		}

		return false;
	}

	/// <summary>Follows the pointer while Attack1 stays down; letting go (or leaving the page) saves.</summary>
	void TickVolumeDrag()
	{
		if ( _dragSlider is null )
			return;

		if ( GameInput.KeyDown( GameInput.LeftMouse ) )
			SetVolumeFromPointer( _dragSlider, InventoryScreenPointer.GetMenuOrMousePosition() );
		else
			EndVolumeDrag();
	}

	void EndVolumeDrag()
	{
		if ( _dragSlider is null )
			return;

		_dragSlider = null;
		AudioVolumeSettings.Save();
	}

	void RefreshVolumeSliders()
	{
		foreach ( var slider in new[] { _musicSlider, _sfxSlider } )
		{
			if ( slider is null )
				continue;

			var percent = MathF.Round( VolumeOf( slider ) * 100f );
			slider.Fill.Style.Width = Length.Percent( percent );
			SetLabel( slider.Value, $"{percent:0}%" );
		}
	}

	/// <summary>Quit actions are destructive; everything else is a plain menu button.</summary>
	static UiButton ButtonKindFor( string actionId ) =>
		actionId switch
		{
			"quit_menu" or "quit_desktop" or "confirm_yes" => UiButton.Danger,
			_ => UiButton.Default,
		};

	bool OnBugReportPage => string.Equals( _activeSubPageId, "bug_report", StringComparison.OrdinalIgnoreCase );

	bool OnCharacterPage => string.Equals( _activeSubPageId, "character", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Show Settings -> <paramref name="pageId"/> on the next menu tick with the panel up (opening the menu resets to the root
	/// from more than one callback, so the jump waits for the tick after them).
	/// </summary>
	public void OpenSubPageWhenShown( string pageId ) => _pendingSubPageId = pageId;

	void TakePendingSubPage()
	{
		if ( _pendingSubPageId is null || !_menuOpen || !_panelVisible )
			return;
		var page = _pendingSubPageId;
		_pendingSubPageId = null;
		NavigateToSubPage( page );
	}

	bool OnControlsPage => string.Equals( _activeSubPageId, "controls", StringComparison.OrdinalIgnoreCase );

	bool OnDevItemsPage => string.Equals( _activeSubPageId, "dev_items", StringComparison.OrdinalIgnoreCase );

	/// <summary>Back from a sub-page: the All items page returns to Dev tools, every other page to the root list.</summary>
	void NavigateBack()
	{
		if ( OnDevItemsPage )
			NavigateToSubPage( "dev_tools" );
		else
			NavigateToRoot();
	}

	// ---- Scrolled lists (Dev tools, All items): the HUD forwards the wheel and the scrollbar pointer while Settings is open ----

	bool OnDevToolsPage => string.Equals( _activeSubPageId, "dev_tools", StringComparison.OrdinalIgnoreCase );

	/// <summary>Is the cursor over the visible part of the Dev tools list (true before it has laid out, so nothing is lost).</summary>
	bool DevToolsListContains( Vector2 screenPos ) =>
		_devToolsScroll is null || !_devToolsScroll.IsValid() || _devToolsScroll.ViewRect.Width <= 1f || _devToolsScroll.ViewContains( screenPos );

	public void ApplyListWheel( Vector2 wheel )
	{
		if ( !_menuOpen || !_panelVisible || IsConfirmOpen )
			return;

		if ( OnDevItemsPage )
			_devItemsPage?.ApplyWheel( wheel );
		else if ( OnDevToolsPage && _devToolsScroll is not null && _devToolsScroll.IsValid() )
			_devToolsScroll.ApplyWheel( wheel );
	}

	public bool TryHandleScrollbarPointer( Vector2 screenPos, bool pressed )
	{
		var canPress = _menuOpen && _panelVisible && !IsConfirmOpen;

		// A release always reaches both lists, so a drag never outlives the page flip that hid it.
		var handled = false;
		if ( _devToolsScroll is not null && _devToolsScroll.IsValid() && ( !pressed || ( canPress && OnDevToolsPage ) ) )
			handled = _devToolsScroll.TryHandlePointer( screenPos, pressed );

		if ( _devItemsPage is not null && ( !pressed || ( canPress && OnDevItemsPage ) ) )
			handled |= _devItemsPage.TryHandleScrollbarPointer( screenPos, pressed );

		return handled;
	}

	/// <summary>True while a bug report box has the keyboard or a key box waits for its key — the menu's page hotkeys and hotbar keys stand down.</summary>
	public bool IsCapturingText => _menuOpen && _panelVisible
		&& ( ( OnBugReportPage && ( _bugReportPage?.HasTextFocus ?? false ) ) || ( OnControlsPage && ( _controlsPage?.IsCapturing ?? false ) )
			|| ( OnCharacterPage && ( _characterPage?.HasTextFocus ?? false ) ) );

	/// <summary>
	/// Escape first closes a Yes / Cancel popup, cancels a key capture, or lets go of a report box; only the next one closes
	/// the menu.
	/// </summary>
	public bool TryConsumeEscape()
	{
		if ( !_menuOpen || !_panelVisible )
			return false;

		if ( IsConfirmOpen )
		{
			HideConfirm();
			return true;
		}

		if ( OnControlsPage && ( _controlsPage?.TryConsumeEscape() ?? false ) )
			return true;

		if ( OnCharacterPage && ( _characterPage?.HasTextFocus ?? false ) )
		{
			_characterPage.OnHidden();
			return true;
		}

		if ( !OnBugReportPage || !( _bugReportPage?.HasTextFocus ?? false ) )
			return false;

		_bugReportPage.OnHidden();
		return true;
	}

	/// <summary>Button labels read the live state (host-wide ones arrive by sync, so this also runs while the page is open).</summary>
	void RefreshDevToolLabels()
	{
		// Every dev setting is host-wide (Mark 2026-12-04): clients see the host's state greyed out; only the host's click changes it.
		var host = DevToolsSettings.CanChangeHostSettings;
		var suffix = host ? "" : "  (host only)";
		SetLabel( _allCraftingLabel, (GameHacks.AllCrafting ? "Recipes: all in pocket, free" : "Recipes: stations only") + suffix );
		SetLabel( _showAllRecipesLabel, (DevToolsSettings.ShowAllRecipes ? "Show all recipes: ON" : "Show all recipes: OFF (discovered only)")
			+ (DevToolsSettings.PlaytestMode ? "  (playtest)" : "") + suffix );
		SetLabel( _legacyWeaponsLabel, $"Legacy weapons: {(DevToolsSettings.LegacyWeapons ? "ON (craftable)" : "OFF (hidden)")}{suffix}" );
		SetLabel( _showAllItemsLabel, "Show all items" );
		var unstuckStatus = PlayerMovement.LocalUnstuckStatus;
		SetLabel( _unstuckLabel, PlayerMovement.LocalUnstuckUsed
			? $"Unstuck: {(string.IsNullOrEmpty( unstuckStatus ) ? "used in this world" : unstuckStatus)}"
			: string.IsNullOrEmpty( unstuckStatus ) ? "Unstuck: back to spawn (once per world)" : $"Unstuck: {unstuckStatus}" );
		TintDevLabel( _unstuckLabel, !PlayerMovement.LocalUnstuckUsed );
		var trackedQuest = QuestCatalog.Get( QuestTracker.TrackedQuestId );
		SetLabel( _completeQuestLabel, trackedQuest is not null ? $"Complete quest: {trackedQuest.DisplayName}" : "Complete quest: none tracked" );
		TintDevLabel( _completeQuestLabel, trackedQuest is not null );
		var wingsuit = DevToolsSettings.WingsuitLevel;
		SetLabel( _wingsuitLevelLabel, $"Wingsuit level: {wingsuit} {PlayerMovement.WingsuitLevelName( wingsuit )}{suffix}" );
		var playtest = DevToolsSettings.PlaytestMode;
		SetLabel( _playtestLabel, playtest
			? $"Playtest mode: ON (stamina, map discovery, learnt recipes, build costs, carry weight, downed){suffix}"
			: $"Playtest mode: OFF{suffix}" );
		var byPlaytest = playtest ? "  (playtest)" : "";
		SetLabel( _staminaLabel, $"Stamina drain: {OnOff( !DevToolsSettings.InfiniteStamina )}{byPlaytest}{suffix}" );
		SetLabel( _dayLockLabel, $"Lock daytime: {OnOff( DevToolsSettings.DayLocked )}{suffix}" );
		SetLabel( _carryWeightLabel, $"Carry weight limit ({PlayerMovement.DefaultMaxCarryWeight:0}): {OnOff( DevToolsSettings.CarryWeightLimit )}{byPlaytest}{suffix}" );
		SetLabel( _infiniteHealthLabel, $"Infinite health: {OnOff( DevToolsSettings.InfiniteHealth )}{suffix}" );
		SetLabel( _fallDamageLabel, $"Fall damage: {OnOff( !DevToolsSettings.NoFallDamage )}{suffix}" );
		SetLabel( _downedStateLabel, $"Downed state: {OnOff( DevToolsSettings.DownedState )}{byPlaytest}{suffix}" );
		SetLabel( _slowMotionLabel, DevToolsSettings.SlowMotion
			? $"Slow motion: ON ({DevToolsSettings.SlowMotionScale:0.##}x){suffix}"
			: $"Slow motion: OFF{suffix}" );
		SetLabel( _characterCreatorLabel, $"Character creator on first join: {OnOff( DevToolsSettings.CharacterCreatorOnJoin )}{suffix}" );
		SetLabel( _resyncLabel, "Resync players" );
		SetLabel( _clearBodiesLabel, "Clear dead bodies" );
		SetLabel( _botLabel, PlaytestBot.Running ? "Playtest bot: ON (click to stop)" : "Playtest bot: OFF (click to start)" );
		SetLabel( _botReportLabel, "Write the bot's report now" );
		SetLabel( _duelMatrixLabel, DuelArena.Running ? "Duel bots: running (click to stop)" : "Duel bots: every style vs every style" );
		SetLabel( _duelFeralLabel, DuelArena.Running ? "Duel bots: running (click to stop)" : "Duel bots: a bot vs a feral, 30 m ahead" );
		SetLabel( _damageVolumesLabel, $"Weapon damage volumes: {OnOff( DevToolsSettings.ShowDamageVolumes )}{suffix}" );
		SetLabel( _blockVolumesLabel, $"Block volumes: {OnOff( DevToolsSettings.ShowBlockVolumes )}{suffix}" );
		SetLabel( _hitboxesLabel, $"Player hitboxes: {OnOff( DevToolsSettings.ShowHitboxes )}{suffix}" );
		SetLabel( _mapFeralsLabel, $"Map: ferals (red): {OnOff( DevToolsSettings.MapFerals )}{suffix}" );
		SetLabel( _mapAnimalsLabel, $"Map: animals (green): {OnOff( DevToolsSettings.MapAnimals )}{suffix}" );
		SetLabel( _mapCampsLabel, $"Map: scav camps (orange): {OnOff( DevToolsSettings.MapCamps )}{suffix}" );
		SetLabel( _mapPoisLabel, $"Map: POIs + boss spots (blue): {OnOff( DevToolsSettings.MapPois )}{suffix}" );
		SetLabel( _mapLeviteLabel, $"Map: bismuth / levite (purple): {OnOff( DevToolsSettings.MapLevite )}{suffix}" );
		var level = DevToolsSettings.ScavDifficulty;
		SetLabel( _scavDifficultyLabel, $"Scav difficulty: {level}/{ScavCombatStyleCatalog.LevelCount} {ScavCombatStyleCatalog.Get( level ).Name}{suffix}" );
		var tint = host ? UiTheme.Colors.TextPrimaryColor : UiTheme.Colors.TextMutedColor;
		if ( _staminaLabel is not null && _staminaLabel.IsValid() )
			_staminaLabel.Style.FontColor = tint;
		if ( _dayLockLabel is not null && _dayLockLabel.IsValid() )
			_dayLockLabel.Style.FontColor = tint;
		if ( _slowMotionLabel is not null && _slowMotionLabel.IsValid() )
			_slowMotionLabel.Style.FontColor = tint;
		if ( _characterCreatorLabel is not null && _characterCreatorLabel.IsValid() )
			_characterCreatorLabel.Style.FontColor = tint;
		foreach ( var label in new[] { _playtestLabel, _carryWeightLabel, _fallDamageLabel, _downedStateLabel, _infiniteHealthLabel, _scavDifficultyLabel, _scavEasierLabel, _scavHarderLabel, _allCraftingLabel, _showAllRecipesLabel,
			_legacyWeaponsLabel, _wingsuitLevelLabel, _wingsuitLowerLabel, _wingsuitHigherLabel, _damageVolumesLabel, _blockVolumesLabel, _hitboxesLabel,
			_mapFeralsLabel, _mapAnimalsLabel, _mapCampsLabel, _mapPoisLabel, _mapLeviteLabel } )
		{
			if ( label is not null && label.IsValid() )
				label.Style.FontColor = tint;
		}

		RefreshDevPlayerLabels();
	}

	static string OnOff( bool on ) => on ? "ON" : "OFF";

	static void SetLabel( Label label, string text )
	{
		if ( label is not null && label.IsValid() && label.Text != text )
			label.Text = text;
	}

	static void StyleMenuButton( Panel row, UiButton kind )
	{
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "width", "100%" );
		row.Style.PaddingTop = Length.Pixels( 10f );
		row.Style.PaddingBottom = Length.Pixels( 10f );
		row.Style.PaddingLeft = Length.Pixels( 14f );
		row.Style.PaddingRight = Length.Pixels( 14f );
		UiStyle.Button( row, kind );
		row.Style.Set( "pointer-events", "none" );
	}

	// ---- Soft-cursor hover (polled from TickMenu; the overlay never sends real mouse events) ----

	Panel _hoveredButton;

	/// <summary>The buttons the current page can click: root list, or Back + the open sub-page's list.</summary>
	void PollHover()
	{
		var pos = InventoryScreenPointer.GetMenuOrMousePosition();
		Panel hit = null;

		if ( IsConfirmOpen )
		{
			if ( InventoryScreenPointer.PanelBoxContainsScreen( _confirmYes, pos ) )
				hit = _confirmYes;
			else if ( InventoryScreenPointer.PanelBoxContainsScreen( _confirmCancel, pos ) )
				hit = _confirmCancel;
		}
		else if ( string.IsNullOrEmpty( _activeSubPageId ) )
		{
			hit = FindButtonAt( _rootButtons, pos );
		}
		else
		{
			if ( _backButton is not null && _backButton.IsValid() && InventoryScreenPointer.PanelBoxContainsScreen( _backButton, pos ) )
				hit = _backButton;
			else if ( string.Equals( _activeSubPageId, "game_settings", StringComparison.OrdinalIgnoreCase ) )
				hit = FindButtonAt( _gameSettingButtons, pos );
			else if ( OnDevToolsPage )
				hit = DevToolsListContains( pos ) ? FindButtonAt( _devToolButtons, pos ) : null;
			else if ( string.Equals( _activeSubPageId, "audio", StringComparison.OrdinalIgnoreCase ) )
				hit = FindButtonAt( _audioButtons, pos );
		}

		SetHoveredButton( hit );
	}

	static Panel FindButtonAt( List<SettingsMenuButtonPanel> buttons, Vector2 screenPos )
	{
		for ( var i = 0; i < buttons.Count; i++ )
		{
			var button = buttons[i];
			if ( button is null || !button.IsValid() )
				continue;

			if ( InventoryScreenPointer.PanelBoxContainsScreen( button, screenPos ) )
				return button;
		}

		return null;
	}

	void SetHoveredButton( Panel hit )
	{
		if ( ReferenceEquals( hit, _hoveredButton ) )
			return;

		if ( _hoveredButton is not null && _hoveredButton.IsValid() )
			UiStyle.SetButtonState( _hoveredButton, KindOf( _hoveredButton ), hovered: false, pressed: false, disabled: false );

		_hoveredButton = hit;

		if ( _hoveredButton is not null && _hoveredButton.IsValid() )
			UiStyle.SetButtonState( _hoveredButton, KindOf( _hoveredButton ), hovered: true, pressed: false, disabled: false );
	}

	static UiButton KindOf( Panel button ) =>
		button is SettingsMenuButtonPanel menuButton ? ButtonKindFor( menuButton.ActionId ) : UiButton.Default;

	/// <summary>Soft-cursor Attack1 — OS mouse is Hidden while the menu is open.</summary>
	public bool TryInvokeAtScreen( Vector2 screenPos )
	{
		if ( !_menuOpen || !_panelVisible )
			return false;

		// The popup is modal: a click outside its two buttons does nothing.
		if ( IsConfirmOpen )
		{
			if ( InventoryScreenPointer.PanelBoxContainsScreen( _confirmYes, screenPos ) )
			{
				var action = _confirmAction;
				HideConfirm();
				action?.Invoke();
			}
			else if ( InventoryScreenPointer.PanelBoxContainsScreen( _confirmCancel, screenPos ) )
				HideConfirm();

			return true;
		}

		var onRoot = string.IsNullOrEmpty( _activeSubPageId );
		if ( !onRoot )
		{
			if ( _backButton is not null && _backButton.IsValid()
			     && InventoryScreenPointer.PanelBoxContainsScreen( _backButton, screenPos ) )
			{
				NavigateBack();
				return true;
			}

			if ( OnDevItemsPage )
				return _devItemsPage?.TryClick( screenPos ) ?? false;

			if ( OnBugReportPage )
				return _bugReportPage?.TryClick( screenPos ) ?? false;

			if ( OnCharacterPage )
				return _characterPage?.TryClick( screenPos ) ?? false;

			if ( OnControlsPage )
				return _controlsPage?.TryClick( screenPos ) ?? false;

			if ( string.Equals( _activeSubPageId, "game_settings", StringComparison.OrdinalIgnoreCase ) )
				return TryInvokeButtonAt( _gameSettingButtons, screenPos );

			// A button scrolled out of the list keeps its box: only the visible part of the list takes a click.
			if ( OnDevToolsPage )
				return DevToolsListContains( screenPos ) && TryInvokeButtonAt( _devToolButtons, screenPos );

			if ( string.Equals( _activeSubPageId, "audio", StringComparison.OrdinalIgnoreCase ) )
				return TryInvokeButtonAt( _audioButtons, screenPos ) || TryBeginVolumeDrag( screenPos );

			return false;
		}

		return TryInvokeButtonAt( _rootButtons, screenPos );
	}

	bool TryInvokeButtonAt( List<SettingsMenuButtonPanel> buttons, Vector2 screenPos )
	{
		for ( var i = 0; i < buttons.Count; i++ )
		{
			var button = buttons[i];
			if ( button is null || !button.IsValid() )
				continue;

			if ( !InventoryScreenPointer.PanelBoxContainsScreen( button, screenPos ) )
				continue;

			InvokeAction( button.ActionId );
			return true;
		}

		return false;
	}

	public void InvokeAction( string actionId )
	{
		switch ( actionId )
		{
			case "game_settings":
			case "controls":
			case "audio":
			case "video":
			case "player_stats":
			case "dev_tools":
			case "bug_report":
				NavigateToSubPage( actionId );
				break;
			case "dev_all_crafting":
				GameHacks.SetAllCrafting( !GameHacks.LocalAllCrafting );
				RefreshDevToolLabels();
				break;
			case "dev_show_all_recipes":
				DevToolsSettings.HostSetShowAllRecipes( !DevToolsSettings.SavedShowAllRecipes );
				RefreshDevToolLabels();
				break;
			case "dev_legacy_weapons":
				DevToolsSettings.HostSetLegacyWeapons( !DevToolsSettings.LegacyWeapons );
				RefreshDevToolLabels();
				break;
			case "dev_show_all_items":
				NavigateToSubPage( "dev_items" );
				break;
			case "dev_unstuck":
				DevPlayerControls.RequestLocalUnstuck();
				RefreshDevToolLabels();
				break;
			case "dev_complete_quest":
				QuestTracker.CompleteTracked();
				RefreshDevToolLabels();
				break;
			case "dev_playtest":
				DevToolsSettings.HostSetPlaytestMode( !DevToolsSettings.PlaytestMode );
				RefreshDevToolLabels();
				break;
			case "dev_stamina":
				DevToolsSettings.HostSetInfiniteStamina( !DevToolsSettings.SavedInfiniteStamina );
				RefreshDevToolLabels();
				break;
			case "dev_day_lock":
				DevToolsSettings.HostSetDayLocked( !DevToolsSettings.DayLocked );
				RefreshDevToolLabels();
				break;
			case "dev_slow_motion":
				DevToolsSettings.HostSetSlowMotion( !DevToolsSettings.SlowMotion );
				RefreshDevToolLabels();
				break;
			case "dev_carry_weight":
				DevToolsSettings.HostSetCarryWeightLimit( !DevToolsSettings.SavedCarryWeightLimit );
				RefreshDevToolLabels();
				break;
			case "dev_infinite_health":
				DevToolsSettings.HostSetInfiniteHealth( !DevToolsSettings.InfiniteHealth );
				RefreshDevToolLabels();
				break;
			case "dev_fall_damage":
				DevToolsSettings.HostSetNoFallDamage( !DevToolsSettings.NoFallDamage );
				RefreshDevToolLabels();
				break;
			case "dev_downed_state":
				DevToolsSettings.HostSetDownedState( !DevToolsSettings.SavedDownedState );
				RefreshDevToolLabels();
				break;
			case "dev_character_creator":
				DevToolsSettings.HostSetCharacterCreatorOnJoin( !DevToolsSettings.CharacterCreatorOnJoin );
				RefreshDevToolLabels();
				break;
			case "dev_damage_volumes":
				DevToolsSettings.HostSetShowDamageVolumes( !DevToolsSettings.ShowDamageVolumes );
				RefreshDevToolLabels();
				break;
			case "dev_block_volumes":
				DevToolsSettings.HostSetShowBlockVolumes( !DevToolsSettings.ShowBlockVolumes );
				RefreshDevToolLabels();
				break;
			case "dev_hitboxes":
				DevToolsSettings.HostSetShowHitboxes( !DevToolsSettings.ShowHitboxes );
				RefreshDevToolLabels();
				break;
			case "dev_map_ferals":
				DevToolsSettings.HostSetMapFerals( !DevToolsSettings.MapFerals );
				RefreshDevToolLabels();
				break;
			case "dev_map_animals":
				DevToolsSettings.HostSetMapAnimals( !DevToolsSettings.MapAnimals );
				RefreshDevToolLabels();
				break;
			case "dev_map_camps":
				DevToolsSettings.HostSetMapCamps( !DevToolsSettings.MapCamps );
				RefreshDevToolLabels();
				break;
			case "dev_map_pois":
				DevToolsSettings.HostSetMapPois( !DevToolsSettings.MapPois );
				RefreshDevToolLabels();
				break;
			case "dev_map_levite":
				DevToolsSettings.HostSetMapLevite( !DevToolsSettings.MapLevite );
				RefreshDevToolLabels();
				break;
			case "dev_resync":
				DevToolsSettings.RequestResync();
				break;
			case "dev_clear_bodies":
				CorpseSystem.RequestClearAll();
				break;
			case "dev_bot_toggle":
				PlaytestBot.Toggle();
				RefreshDevToolLabels();
				break;
			case "dev_bot_report":
				PlaytestBot.WriteReportNow();
				break;
			case "dev_duel_matrix":
				DuelArena.ToggleMatrix();
				RefreshDevToolLabels();
				break;
			case "dev_duel_feral":
				DuelArena.ToggleFeral();
				RefreshDevToolLabels();
				break;
			case "dev_wingsuit_lower":
				DevToolsSettings.HostSetWingsuitLevel( Math.Min( DevToolsSettings.WingsuitLevel - 1, PlayerMovement.WingsuitMenuLevelCount ) );
				RefreshDevToolLabels();
				break;
			case "dev_wingsuit_higher":
				// The hoverboard (5) is hidden from the stepper - console wingsuit_level 5 only.
				DevToolsSettings.HostSetWingsuitLevel( Math.Min( DevToolsSettings.WingsuitLevel + 1, PlayerMovement.WingsuitMenuLevelCount ) );
				RefreshDevToolLabels();
				break;
			case "dev_scav_easier":
				DevToolsSettings.HostSetScavDifficulty( DevToolsSettings.ScavDifficulty - 1 );
				RefreshDevToolLabels();
				break;
			case "dev_scav_harder":
				DevToolsSettings.HostSetScavDifficulty( DevToolsSettings.ScavDifficulty + 1 );
				RefreshDevToolLabels();
				break;
			case "dev_player_prev":
				StepDevPlayer( -1 );
				RefreshDevToolLabels();
				break;
			case "dev_player_next":
				StepDevPlayer( 1 );
				RefreshDevToolLabels();
				break;
			case "dev_player_bring":
				_devPlayerStatus = DevPlayerControls.BringToMe( SelectedDevPlayer( rescan: true ) );
				RefreshDevToolLabels();
				break;
			case "dev_player_goto":
				_devPlayerStatus = DevPlayerControls.GoTo( SelectedDevPlayer( rescan: true ) );
				RefreshDevToolLabels();
				break;
			case "dev_player_respawn":
				_devPlayerStatus = DevPlayerControls.Respawn( SelectedDevPlayer( rescan: true ) );
				RefreshDevToolLabels();
				break;
			case "audio_music_down":
				StepVolume( _musicSlider, -VolumeStep );
				break;
			case "audio_music_up":
				StepVolume( _musicSlider, VolumeStep );
				break;
			case "audio_sfx_down":
				StepVolume( _sfxSlider, -VolumeStep );
				break;
			case "audio_sfx_up":
				StepVolume( _sfxSlider, VolumeStep );
				break;
			case "damage_info":
				CombatControlSettings.SetShowDamageInfo( !CombatControlSettings.ShowDamageInfo );
				RefreshGameSettingLabels();
				break;
			case "flip_sword_directions":
				CombatControlSettings.SetFlipSwordDirections( !CombatControlSettings.FlipSwordDirections );
				RefreshGameSettingLabels();
				break;
			case "hints_toggle":
				GameHintsStore.SetEnabled( !GameHintsStore.Enabled );
				RefreshGameSettingLabels();
				break;
			case "hints_reset":
				GameHintsStore.ResetSeen();
				SetLabel( _hintsResetLabel, "Hints reset: each shows once more" );
				break;
			// Writes the world save and a manual save file at once (no confirm: nothing is lost by a click)
			case "save_game":
				SetLabel( _saveLabel, GameSettingsMenuActions.SaveGame() );
				break;
			// Quitting asks first (Mark 2026-11-25: the quit buttons were hit by accident).
			case "quit_menu":
				ShowConfirm( "Quit to the main menu?", "Quit to menu", GameSettingsMenuActions.QuitToMainMenu );
				break;
			case "quit_desktop":
				ShowConfirm( "Quit to desktop?", "Quit to desktop", GameSettingsMenuActions.QuitToDesktop );
				break;
		}
	}

	public void NavigateToRoot()
	{
		_activeSubPageId = null;
		ApplyNavigationState();
	}

	void NavigateToSubPage( string pageId )
	{
		if ( !_subPageById.ContainsKey( pageId ) )
			return;

		_activeSubPageId = pageId;
		ApplyNavigationState();
	}

	/// <summary>The column's width for a page: the root list is narrow; a sub-page gets its content's width plus the chrome.</summary>
	static float PanelWidthFor( string pageId )
	{
		if ( string.IsNullOrEmpty( pageId ) )
			return RootPanelWidth;

		var content = pageId switch
		{
			"controls" => ControlsMenuPage.PageWidth,
			"audio" => AudioRowWidth,
			"dev_tools" => DevToolsPageWidth,
			"dev_items" => DevItemsPage.PageWidth,
			"bug_report" => BugReportPage.FormWidth,
			"character" => CharacterCreatorPage.PageWidth,
			// Game settings, and the Video / Player stats placeholders.
			_ => DevColumnWidth,
		};
		return content + SubPageChromeWidth;
	}

	string ResolveSubPageTitle( string pageId )
	{
		for ( var i = 0; i < SubPages.Length; i++ )
		{
			if ( string.Equals( SubPages[i].Id, pageId, StringComparison.OrdinalIgnoreCase ) )
				return SubPages[i].Title;
		}

		return "";
	}

	void ApplyNavigationState()
	{
		var onRoot = string.IsNullOrEmpty( _activeSubPageId );

		EndVolumeDrag();
		RefreshVolumeSliders();
		HideConfirm();

		if ( _bugReportPage is not null )
		{
			if ( OnBugReportPage && _menuOpen && _panelVisible )
				_bugReportPage.OnShown();
			else
				_bugReportPage.OnHidden();
		}

		if ( _characterPage is not null )
		{
			if ( OnCharacterPage && _menuOpen && _panelVisible )
				_characterPage.OnShown();
			else
				_characterPage.OnHidden();
		}

		if ( _controlsPage is not null )
		{
			if ( OnControlsPage && _menuOpen && _panelVisible )
				_controlsPage.OnShown();
			else
				_controlsPage.OnHidden();
		}

		_devToolsScroll?.EndDrag();

		if ( _devItemsPage is not null )
		{
			_devItemsPage.EndDrag();
			if ( OnDevItemsPage && _menuOpen && _panelVisible )
				_devItemsPage.OnShown();
			else
				_devItemsPage.OnHidden();
		}

		if ( _rootHeader is not null )
			_rootHeader.Style.Set( "display", onRoot ? "flex" : "none" );

		if ( _subHeader is not null )
			_subHeader.Style.Set( "display", onRoot ? "none" : "flex" );

		if ( _subHeaderTitle is not null )
			_subHeaderTitle.Text = onRoot ? "" : ResolveSubPageTitle( _activeSubPageId );

		_subHeaderIcon?.Style.Set( "display", OnBugReportPage ? "flex" : "none" );

		if ( _sectionRoot is not null )
			_sectionRoot.Style.Width = Length.Pixels( PanelWidthFor( _activeSubPageId ) );

		if ( _rootPage is not null )
			_rootPage.Style.Set( "display", onRoot ? "flex" : "none" );

		if ( _subPageHost is not null )
			_subPageHost.Style.Set( "display", onRoot ? "none" : "flex" );

		foreach ( var pair in _subPageById )
			pair.Value.Style.Set( "display", pair.Key == _activeSubPageId ? "flex" : "none" );
	}

	public void Refresh()
	{
		SetLabel( _saveLabel, "Save" );
		RefreshDevToolLabels();
	}

	public void SetMenuOpen( bool isOpen )
	{
		_menuOpen = isOpen;
		if ( isOpen )
		{
			NavigateToRoot();
			Refresh();
		}
		else
		{
			_bugReportPage?.OnHidden();
			_controlsPage?.OnHidden();
			_characterPage?.OnHidden();
			HideConfirm();
		}

		UpdateVisibility();
	}

	public void SetPanelVisible( bool visible )
	{
		_panelVisible = visible;
		if ( visible )
		{
			NavigateToRoot();
		}
		else
		{
			_bugReportPage?.OnHidden();
			_controlsPage?.OnHidden();
			_characterPage?.OnHidden();
			HideConfirm();
		}

		UpdateVisibility();
	}

	public void TickMenu( bool menuOpen )
	{
		if ( !menuOpen || !_panelVisible )
		{
			SetHoveredButton( null );
			EndVolumeDrag();
			_devToolsScroll?.EndDrag();
			_devItemsPage?.EndDrag();
			_devItemsPage?.OnHidden();
			return;
		}

		TakePendingSubPage();
		PollHover();
		TickVolumeDrag();

		if ( IsConfirmOpen )
			return;

		if ( string.Equals( _activeSubPageId, "dev_tools", StringComparison.OrdinalIgnoreCase ) )
			RefreshDevToolLabels();
		else if ( OnBugReportPage )
			_bugReportPage?.Tick( InventoryScreenPointer.GetMenuOrMousePosition() );
		else if ( OnCharacterPage )
			_characterPage?.Tick( InventoryScreenPointer.GetMenuOrMousePosition() );
		else if ( OnControlsPage )
			_controlsPage?.Tick( InventoryScreenPointer.GetMenuOrMousePosition() );
		else if ( OnDevItemsPage )
			_devItemsPage?.Tick( InventoryScreenPointer.GetMenuOrMousePosition() );
	}

	public void OnMenuGlobalMouseUp() { }

	void UpdateVisibility()
	{
		if ( _sectionRoot is null )
			return;

		_sectionRoot.Style.Set( "display", _menuOpen && _panelVisible ? "flex" : "none" );
	}
}
