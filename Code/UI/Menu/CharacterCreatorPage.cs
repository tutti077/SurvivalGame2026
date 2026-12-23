using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Settings → Character (Mark 2026-12-02, T-023): the character's name, look (2026-12-16: body, skin tone, hair style, hair
/// colour - <see cref="CharacterLook"/>) and stasis suit colour, with a live preview of the player model. The engine head
/// row is gone: it follows the skin tone (<see cref="CharacterLook.EngineHeadFor"/>). Opened by itself at a first join when the host's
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
	const float ChoiceSize = 42f;
	const float ChoiceGap = 6f;
	const float DoneWidth = 200f;
	const float PreviewFormGap = 40f;

	/// <summary>Preview + gap + form; also sizes the settings column on this page (<see cref="GameSettingsMenuSection"/>).</summary>
	public static float PageWidth => PreviewWidth + PreviewFormGap + FormWidth;

	static float BodySize => CraftingMenuSection.SectionEntryFontSize;
	static float HeaderSize => CraftingMenuSection.SectionHeaderFontSize;

	/// <summary>Done was clicked: the section closes the menu.</summary>
	public Action Finished { get; set; }

	AugmentPlayerPreviewPanel _preview;
	TextEntry _name;
	readonly List<Panel> _bodyButtons = new();
	readonly List<Panel> _skinButtons = new();
	readonly List<Panel> _hairButtons = new();
	readonly List<Label> _hairLabels = new();
	readonly List<Panel> _hairColorButtons = new();
	readonly List<Panel> _colorButtons = new();
	Label _skinHeader;
	Label _hairColorHeader;
	Label _colorHeader;
	Panel _doneButton;
	Label _status;
	Panel _hovered;

	int _color;
	int _body;
	int _skin = CharacterLook.DefaultSkinTone;
	string _hair = CharacterLook.DefaultMaleHair;
	int _hairColor = CharacterLook.DefaultHairColor;

	CharacterAppearance Look => new CharacterAppearance( _body, _skin, _hair, _hairColor ).Validated();

	public void Build( Panel body )
	{
		var row = new Panel { Parent = body };
		row.Style.Set( "flex-direction", "row" );
		row.Style.Set( "align-items", "center" );
		row.Style.Set( "gap", $"{PreviewFormGap}px" );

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

		AddFieldLabel( form, "Body" );
		var bodies = AddChoiceRow( form );
		for ( var i = 0; i < CharacterLook.BodyLabels.Length; i++ )
			AddTextChoice( bodies, _bodyButtons, CharacterLook.BodyLabels[i], 120f );

		_skinHeader = AddFieldLabel( form, "Skin" );
		var skins = AddChoiceRow( form );
		for ( var i = 0; i < CharacterLook.SkinTones.Length; i++ )
			AddSwatch( skins, _skinButtons, CharacterLook.SkinTones[i].Color );

		AddFieldLabel( form, "Hair" );
		var hairs = AddChoiceRow( form );
		var hairCount = Math.Max( CharacterLook.HairStylesFor( CharacterLook.Male ).Count, CharacterLook.HairStylesFor( CharacterLook.Female ).Count );
		var hairWidth = (FormWidth - ChoiceGap * (hairCount - 1)) / hairCount;
		for ( var i = 0; i < hairCount; i++ )
			_hairLabels.Add( AddTextChoice( hairs, _hairButtons, "", hairWidth ) );

		_hairColorHeader = AddFieldLabel( form, "Hair colour" );
		var hairColors = AddChoiceRow( form );
		for ( var i = 0; i < CharacterLook.HairColors.Length; i++ )
			AddSwatch( hairColors, _hairColorButtons, CharacterLook.HairColors[i].Color );
		FitRow( _hairColorButtons );
		FitRow( _skinButtons );

		_colorHeader = AddFieldLabel( form, "Suit colour" );
		var colors = AddChoiceRow( form );
		for ( var i = 0; i < PlayerCharacter.SuitColors.Length; i++ )
			AddSwatch( colors, _colorButtons, SwatchColor( PlayerCharacter.SuitColors[i].Tint ) );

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

	static Label AddFieldLabel( Panel form, string text, bool first = false )
	{
		var label = new Label { Parent = form, Text = text };
		UiStyle.Text( label, UiText.Header, HeaderSize );
		label.Style.Set( "margin-top", first ? "0px" : "12px" );
		label.Style.Set( "margin-bottom", "5px" );
		return label;
	}

	static void AddSwatch( Panel row, List<Panel> into, Color color )
	{
		var button = AddChoice( row, into );
		var swatch = new Panel { Parent = button };
		swatch.Style.Width = Length.Pixels( ChoiceSize - 14f );
		swatch.Style.Height = Length.Pixels( ChoiceSize - 14f );
		swatch.Style.Set( "border-radius", "4px" );
		swatch.Style.Set( "pointer-events", "none" );
		swatch.Style.Set( "background-color", UiStyle.Css( color ) );
	}

	/// <summary>A row of square choices wider than the form (eleven hair colours since White was added) narrows its buttons to fit.</summary>
	static void FitRow( List<Panel> buttons )
	{
		var n = buttons.Count;
		if ( n == 0 )
			return;
		var width = (FormWidth - ChoiceGap * (n - 1)) / n;
		if ( width >= ChoiceSize )
			return;
		foreach ( var button in buttons )
			button.Style.Width = Length.Pixels( width );
	}

	static Label AddTextChoice( Panel row, List<Panel> into, string text, float width )
	{
		var button = AddChoice( row, into );
		button.Style.Width = Length.Pixels( width );
		var label = new Label { Parent = button, Text = text };
		UiStyle.ButtonLabel( label, UiButton.Ghost, BodySize );
		return label;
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

	/// <summary>The page became visible: start from the pawn's current character (else the save, else the default look / grey).</summary>
	public void OnShown()
	{
		var c = LocalCharacter;
		var saved = PlayerCharacter.LoadLocal();
		_color = c?.SuitColorIndex ?? saved?.SuitColor ?? 0;
		_color = Math.Clamp( _color, 0, PlayerCharacter.SuitColors.Length - 1 );
		var look = c?.Appearance ?? saved?.Appearance ?? CharacterAppearance.Default;
		_body = look.Body;
		_skin = look.SkinTone;
		_hair = look.HairStyle;
		_hairColor = look.HairColor;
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

		if ( HitIndex( _bodyButtons, screenPos ) is { } body )
		{
			_body = body;
			_hair = CharacterLook.HairForNewBody( _body, _hair );
			RefreshChoices();
			return true;
		}
		if ( HitIndex( _skinButtons, screenPos ) is { } skin )
		{
			_skin = skin;
			RefreshChoices();
			return true;
		}
		if ( HitIndex( _hairButtons, screenPos ) is { } hair )
		{
			var styles = CharacterLook.HairStylesFor( _body );
			if ( hair < styles.Count )
				_hair = styles[hair].Id;
			RefreshChoices();
			return true;
		}
		if ( HitIndex( _hairColorButtons, screenPos ) is { } hairColor )
		{
			_hairColor = hairColor;
			RefreshChoices();
			return true;
		}
		if ( HitIndex( _colorButtons, screenPos ) is { } color )
		{
			_color = color;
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

		var look = Look;
		c.Submit( clean, CharacterLook.EngineHeadFor( look.SkinTone ), _color, look );
		OnHidden();
		Finished?.Invoke();
	}

	// ------------------------------------------------------------------ styling

	static int? HitIndex( List<Panel> buttons, Vector2 screenPos )
	{
		for ( var i = 0; i < buttons.Count; i++ )
		{
			if ( InventoryScreenPointer.PanelBoxContainsScreen( buttons[i], screenPos ) )
				return i;
		}
		return null;
	}

	Panel FindClickable( Vector2 screenPos )
	{
		foreach ( var list in new[] { _bodyButtons, _skinButtons, _hairButtons, _hairColorButtons, _colorButtons } )
		{
			if ( HitIndex( list, screenPos ) is { } i )
				return list[i];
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
		var look = Look;
		_body = look.Body;
		_hair = look.HairStyle;
		var styles = CharacterLook.HairStylesFor( _body );
		var hairIndex = 0;
		for ( var i = 0; i < _hairLabels.Count; i++ )
		{
			if ( _hairLabels[i] is { } label && label.IsValid() )
				label.Text = i < styles.Count ? styles[i].Label : "";
			if ( i < styles.Count && styles[i].Id == _hair )
				hairIndex = i;
		}

		StyleChoices( _bodyButtons, _body );
		StyleChoices( _skinButtons, look.SkinTone );
		StyleChoices( _hairButtons, hairIndex );
		StyleChoices( _hairColorButtons, look.HairColor );
		StyleChoices( _colorButtons, _color );
		SetHeader( _skinHeader, $"Skin: {CharacterLook.SkinLabel( look.SkinTone )}" );
		SetHeader( _hairColorHeader, $"Hair colour: {CharacterLook.HairColorLabel( look.HairColor )}" );
		SetHeader( _colorHeader, $"Suit colour: {PlayerCharacter.SuitColors[Math.Clamp( _color, 0, PlayerCharacter.SuitColors.Length - 1 )].Label}" );
		if ( _doneButton is not null && _doneButton.IsValid() )
			UiStyle.SetButtonState( _doneButton, UiButton.Primary, hovered: ReferenceEquals( _hovered, _doneButton ), pressed: false, disabled: false );

		_preview?.SetSkin( (PlayerCharacter.Heads[CharacterLook.EngineHeadFor( look.SkinTone )].MaterialGroup, PlayerCharacter.Heads[CharacterLook.EngineHeadFor( look.SkinTone )].Head) );
		_preview?.SetSuitTint( PlayerCharacter.SuitColors[Math.Clamp( _color, 0, PlayerCharacter.SuitColors.Length - 1 )].Tint );
		_preview?.SetLook( look );
	}

	static void SetHeader( Label label, string text )
	{
		if ( label is not null && label.IsValid() )
			label.Text = text;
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
