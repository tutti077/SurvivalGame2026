using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Settings → Character (Mark 2026-12-02, T-023): the character's name, head (each engine head with its own skin) and stasis
/// suit colour, with a live preview body. Opened by itself at a first join when the host's
/// <see cref="DevToolsSettings.CharacterCreatorOnJoin"/> is on and the player has no saved character
/// (<see cref="PlayerCharacter"/>); always reachable from the Settings root. Done saves <c>character.json</c>, sends the choice
/// to the host and closes the menu. Built once with fixed sizes (nothing reflows); clicks are soft-cursor hit tests from
/// <see cref="GameSettingsMenuSection"/>.
/// </summary>
public sealed class CharacterCreatorPage
{
	const float PreviewWidth = 300f;
	const float PreviewHeight = 470f;
	const float FormWidth = 520f;
	const float ChoiceSize = 52f;
	const float ChoiceGap = 8f;
	const float DoneWidth = 200f;

	static float BodySize => CraftingMenuSection.SectionEntryFontSize;
	static float HeaderSize => CraftingMenuSection.SectionHeaderFontSize;

	/// <summary>Done was clicked: the section closes the menu.</summary>
	public Action Finished { get; set; }

	AugmentPlayerPreviewPanel _preview;
	TextEntry _name;
	readonly List<Panel> _headButtons = new();
	readonly List<Panel> _colorButtons = new();
	Label _colorName;
	Panel _doneButton;
	Label _status;
	Panel _hovered;

	int _head;
	int _color;

	public void Build( Panel body )
	{
		var row = new Panel { Parent = body };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "align-items", "center" );
		row.Style.Set( "gap", "40px" );

		var frame = new Panel { Parent = row };
		frame.Style.Width = Length.Pixels( PreviewWidth );
		frame.Style.Height = Length.Pixels( PreviewHeight );
		frame.Style.Set( "flex-shrink", "0" );
		UiStyle.Surface( frame, UiSurface.Sunken );
		_preview = new AugmentPlayerPreviewPanel { Parent = frame };
		_preview.Style.Width = Length.Percent( 100 );
		_preview.Style.Height = Length.Percent( 100 );

		var form = new Panel { Parent = row };
		form.Style.Set( "flex-direction", "column" );
		form.Style.Set( "align-items", "stretch" );
		form.Style.Width = Length.Pixels( FormWidth );
		form.Style.Set( "flex-shrink", "0" );

		AddFieldLabel( form, "Name", first: true );
		_name = new TextEntry { Parent = form };
		_name.Style.Height = Length.Pixels( 38f );
		_name.Style.Set( "flex-shrink", "0" );
		_name.Style.PaddingLeft = Length.Pixels( 10f );
		_name.Style.PaddingRight = Length.Pixels( 10f );
		_name.Style.Set( "overflow", "hidden" );
		UiStyle.Field( _name );
		_name.Style.FontSize = Length.Pixels( BodySize );
		_name.Placeholder = "Your character's name";
		_name.MaxLength = PlayerCharacter.NameMaxLength;
		var nameHint = new Label { Parent = form, Text = $"{PlayerCharacter.NameMinLength}-{PlayerCharacter.NameMaxLength} letters or digits. Left empty, your Steam name shows." };
		UiStyle.Text( nameHint, UiText.Muted, BodySize );
		nameHint.Style.Set( "margin-top", "4px" );

		AddFieldLabel( form, "Head" );
		var heads = AddChoiceRow( form );
		for ( var i = 0; i < PlayerCharacter.Heads.Length; i++ )
		{
			var button = AddChoice( heads, _headButtons );
			var label = new Label { Parent = button, Text = PlayerCharacter.Heads[i].Label };
			UiStyle.ButtonLabel( label, UiButton.Ghost, HeaderSize );
		}

		AddFieldLabel( form, "Suit colour" );
		var colors = AddChoiceRow( form );
		for ( var i = 0; i < PlayerCharacter.SuitColors.Length; i++ )
		{
			var button = AddChoice( colors, _colorButtons );
			var swatch = new Panel { Parent = button };
			swatch.Style.Width = Length.Pixels( ChoiceSize - 16f );
			swatch.Style.Height = Length.Pixels( ChoiceSize - 16f );
			swatch.Style.Set( "border-radius", "4px" );
			swatch.Style.Set( "pointer-events", "none" );
			swatch.Style.Set( "background-color", UiStyle.Css( SwatchColor( PlayerCharacter.SuitColors[i].Tint ) ) );
		}

		_colorName = new Label { Parent = form, Text = "" };
		UiStyle.Text( _colorName, UiText.Secondary, BodySize );
		_colorName.Style.Height = Length.Pixels( 24f );
		_colorName.Style.Set( "margin-top", "6px" );

		var footer = new Panel { Parent = form };
		footer.Style.Set( "flex-direction", "row" );
		footer.Style.Set( "align-items", "center" );
		footer.Style.Set( "margin-top", "22px" );
		footer.Style.Height = Length.Pixels( 48f );

		_status = new Label { Parent = footer, Text = "" };
		UiStyle.Text( _status, UiText.Secondary, BodySize );
		_status.Style.Set( "flex-grow", "1" );
		_status.Style.Set( "flex-shrink", "1" );
		_status.Style.Set( "white-space", "normal" );
		_status.Style.Set( "margin-right", "12px" );

		_doneButton = new Panel { Parent = footer };
		_doneButton.Style.Width = Length.Pixels( DoneWidth );
		_doneButton.Style.Height = Length.Pixels( 48f );
		_doneButton.Style.Set( "flex-shrink", "0" );
		_doneButton.Style.Set( "justify-content", "center" );
		_doneButton.Style.Set( "align-items", "center" );
		UiStyle.Button( _doneButton, UiButton.Primary );
		_doneButton.Style.Set( "pointer-events", "none" );
		var doneLabel = new Label { Parent = _doneButton, Text = "Done" };
		UiStyle.ButtonLabel( doneLabel, UiButton.Primary, CraftingMenuSection.ItemNameFontSize );

		RefreshChoices();
	}

	/// <summary>The suit's grey fabric times the tint: what the swatch should read as on the body.</summary>
	static Color SwatchColor( Color tint ) => new( 0.62f * tint.r, 0.62f * tint.g, 0.62f * tint.b, 1f );

	static void AddFieldLabel( Panel form, string text, bool first = false )
	{
		var label = new Label { Parent = form, Text = text };
		UiStyle.Text( label, UiText.Header, HeaderSize );
		label.Style.Set( "margin-top", first ? "0px" : "18px" );
		label.Style.Set( "margin-bottom", "6px" );
	}

	static Panel AddChoiceRow( Panel form )
	{
		var row = new Panel { Parent = form };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "gap", $"{ChoiceGap}px" );
		row.Style.Height = Length.Pixels( ChoiceSize );
		return row;
	}

	static Panel AddChoice( Panel row, List<Panel> into )
	{
		var button = new Panel { Parent = row };
		button.Style.Width = Length.Pixels( ChoiceSize );
		button.Style.Height = Length.Pixels( ChoiceSize );
		button.Style.Set( "flex-shrink", "0" );
		button.Style.Set( "justify-content", "center" );
		button.Style.Set( "align-items", "center" );
		UiStyle.Button( button, UiButton.Ghost );
		button.Style.Set( "pointer-events", "none" );
		into.Add( button );
		return button;
	}

	// ------------------------------------------------------------------ lifecycle

	PlayerCharacter LocalCharacter => PlayerCharacter.FindLocal( Sandbox.Game.ActiveScene );

	/// <summary>The page became visible: start from the pawn's current character (else the save, else head 3 / grey).</summary>
	public void OnShown()
	{
		var c = LocalCharacter;
		var saved = PlayerCharacter.LoadLocal();
		_head = c is not null && c.HeadIndex >= 0 ? c.HeadIndex : saved is { Head: >= 0 } ? saved.Head : 2;
		_color = c?.SuitColorIndex ?? saved?.SuitColor ?? 0;
		_head = Math.Clamp( _head, 0, PlayerCharacter.Heads.Length - 1 );
		_color = Math.Clamp( _color, 0, PlayerCharacter.SuitColors.Length - 1 );
		if ( _name is not null && _name.IsValid() )
			_name.Text = !string.IsNullOrEmpty( c?.CharacterName ) ? c.CharacterName : saved?.Name ?? "";

		var worn = c?.Components.Get<PlayerEquipment>()?.NetworkedWornClothing ?? string.Empty;
		_preview?.SetClothing( worn );
		SetStatus( "" );
		RefreshChoices();
		_name?.Focus();
	}

	public bool HasTextFocus => _name is not null && _name.IsValid() && _name.HasFocus;

	public void OnHidden()
	{
		SetHovered( null );
		if ( _name is not null && _name.IsValid() && _name.HasFocus )
			_name.Blur();
		if ( InputFocus.Current is TextEntry focused && ReferenceEquals( focused, _name ) )
			InputFocus.Clear();
	}

	public void Tick( Vector2 screenPos )
	{
		SetHovered( FindClickable( screenPos ) );
	}

	/// <summary>Soft-cursor click. Always true: a click anywhere on the page belongs to the page.</summary>
	public bool TryClick( Vector2 screenPos )
	{
		if ( InventoryScreenPointer.PanelBoxContainsScreen( _name, screenPos ) )
		{
			_name.Focus();
			return true;
		}

		for ( var i = 0; i < _headButtons.Count; i++ )
		{
			if ( !InventoryScreenPointer.PanelBoxContainsScreen( _headButtons[i], screenPos ) )
				continue;
			_head = i;
			RefreshChoices();
			return true;
		}

		for ( var i = 0; i < _colorButtons.Count; i++ )
		{
			if ( !InventoryScreenPointer.PanelBoxContainsScreen( _colorButtons[i], screenPos ) )
				continue;
			_color = i;
			RefreshChoices();
			return true;
		}

		if ( InventoryScreenPointer.PanelBoxContainsScreen( _doneButton, screenPos ) )
		{
			Done();
			return true;
		}

		// Empty space drops the keyboard so menu keys work again.
		if ( HasTextFocus )
			_name.Blur();
		return true;
	}

	void Done()
	{
		var typed = _name?.Text ?? "";
		var clean = PlayerCharacter.SanitizeName( typed );
		if ( !string.IsNullOrWhiteSpace( typed ) && string.IsNullOrEmpty( clean ) )
		{
			SetStatus( $"A name needs {PlayerCharacter.NameMinLength}-{PlayerCharacter.NameMaxLength} letters or digits." );
			_name?.Focus();
			return;
		}

		if ( LocalCharacter is not { } c )
		{
			SetStatus( "No player to apply this to yet." );
			return;
		}

		c.Submit( clean, _head, _color );
		OnHidden();
		Finished?.Invoke();
	}

	// ------------------------------------------------------------------ styling

	Panel FindClickable( Vector2 screenPos )
	{
		foreach ( var b in _headButtons )
		{
			if ( InventoryScreenPointer.PanelBoxContainsScreen( b, screenPos ) )
				return b;
		}
		foreach ( var b in _colorButtons )
		{
			if ( InventoryScreenPointer.PanelBoxContainsScreen( b, screenPos ) )
				return b;
		}
		return InventoryScreenPointer.PanelBoxContainsScreen( _doneButton, screenPos ) ? _doneButton : null;
	}

	void SetHovered( Panel hit )
	{
		if ( ReferenceEquals( hit, _hovered ) )
			return;
		_hovered = hit;
		RefreshChoices();
	}

	void RefreshChoices()
	{
		StyleChoices( _headButtons, _head );
		StyleChoices( _colorButtons, _color );
		if ( _colorName is not null && _colorName.IsValid() )
			_colorName.Text = PlayerCharacter.SuitColors[Math.Clamp( _color, 0, PlayerCharacter.SuitColors.Length - 1 )].Label;
		if ( _doneButton is not null && _doneButton.IsValid() )
			UiStyle.SetButtonState( _doneButton, UiButton.Primary, hovered: ReferenceEquals( _hovered, _doneButton ), pressed: false, disabled: false );

		var head = PlayerCharacter.Heads[Math.Clamp( _head, 0, PlayerCharacter.Heads.Length - 1 )];
		_preview?.SetSkin( (head.MaterialGroup, head.Head) );
		_preview?.SetSuitTint( PlayerCharacter.SuitColors[Math.Clamp( _color, 0, PlayerCharacter.SuitColors.Length - 1 )].Tint );
	}

	void StyleChoices( List<Panel> buttons, int selected )
	{
		for ( var i = 0; i < buttons.Count; i++ )
		{
			var button = buttons[i];
			if ( button is null || !button.IsValid() )
				continue;
			var on = i == selected;
			UiStyle.SetButtonState( button, UiButton.Ghost, hovered: ReferenceEquals( _hovered, button ), pressed: on, disabled: false );
			button.Style.Set( "border-color", on ? UiStyle.Css( UiTheme.Colors.AccentColor ) : "transparent" );
			button.Style.Set( "border-width", "2px" );
		}
	}

	void SetStatus( string text )
	{
		if ( _status is not null && _status.IsValid() )
			_status.Text = text;
	}
}
