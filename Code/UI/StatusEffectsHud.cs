using System;
using System.Collections.Generic;
using System.Text;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Buff / debuff squares in the top-left corner of the screen (Mark 2026-11-30): one square per active
/// <see cref="StatusEffectView"/> naming the effect, its icon, and the seconds it has left. Debuffs are framed
/// red, buffs green (theme negative / positive). The row stands down while a menu is open - the menu's left
/// column fills that corner.
/// </summary>
public sealed class StatusEffectsHud
{
	public const float SquareSize = 68f;
	public const float SquareGap = 8f;
	const float ScreenInset = 16f;
	const float NameFontSize = 13f;
	const float TimerFontSize = 16f;
	const float IconSize = 30f;

	sealed class Slot
	{
		public string Id;
		public Panel Root;
		public Panel Timer;
		public readonly List<Label> TimerChars = new();
		public string AppliedTimer = string.Empty;
	}

	/// <summary>Width of one timer digit cell; a colon gets half. Each character sits centred in its own cell, so the time no
	/// longer shifts sideways as the digits change (Mark 2026-12-17 playtest: "The number characters seem to jump around on every
	/// count like theyre not sure where to be").</summary>
	const float TimerDigitWidth = TimerFontSize * 0.62f;

	static void SetTimerText( Slot slot, string text )
	{
		text ??= string.Empty;
		while ( slot.TimerChars.Count < text.Length )
		{
			var cell = new Label { Parent = slot.Timer, Text = "" };
			UiStyle.Text( cell, UiText.Hud, TimerFontSize );
			cell.Style.Set( "text-align", "center" );
			cell.Style.Set( "flex-shrink", "0" );
			cell.Style.Set( "pointer-events", "none" );
			slot.TimerChars.Add( cell );
		}

		for ( var i = 0; i < slot.TimerChars.Count; i++ )
		{
			var cell = slot.TimerChars[i];
			if ( i >= text.Length )
			{
				cell.Style.Set( "display", "none" );
				continue;
			}

			var c = text[i];
			cell.Style.Set( "display", "flex" );
			cell.Style.Width = Length.Pixels( c == ':' ? TimerDigitWidth * 0.5f : TimerDigitWidth );
			cell.Text = c.ToString();
		}
	}

	readonly PlayerVitals _vitals;
	readonly List<Slot> _slots = new();

	Panel _row;
	string _builtKey = string.Empty;
	bool _rowShown = true;

	public StatusEffectsHud( PlayerVitals vitals )
	{
		_vitals = vitals;
	}

	/// <summary>Builds the row as an absolutely placed child of the HUD root.</summary>
	public void Build( Panel root, int zIndex )
	{
		if ( _row is not null )
			return;

		StatusEffectCatalog.EnsureLoaded();

		_row = new Panel { Parent = root };
		_row.Style.Set( "position", "absolute" );
		_row.Style.Set( "left", $"{ScreenInset}px" );
		_row.Style.Set( "top", $"{ScreenInset}px" );
		_row.Style.Set( "flex-direction", "row" );
		_row.Style.Set( "flex-wrap", "wrap" );
		_row.Style.Set( "gap", $"{SquareGap}px" );
		// Room for a handful of squares before wrapping; it never reaches the minimap in the other corner.
		_row.Style.Set( "max-width", $"{(SquareSize + SquareGap) * 8f}px" );
		_row.Style.Set( "pointer-events", "none" );
		_row.Style.Set( "z-index", zIndex.ToString() );

		if ( _vitals is not null )
			_vitals.StatusEffectsChanged += OnEffectsChanged;

		RebuildSlots();
	}

	public void Dispose()
	{
		if ( _vitals is not null )
			_vitals.StatusEffectsChanged -= OnEffectsChanged;

		_row?.Delete();
		_row = null;
		_slots.Clear();
	}

	void OnEffectsChanged() => RebuildSlots();

	/// <summary>Per frame: the seconds on each square (text written only when it changes).</summary>
	public void Tick( bool menuOpen )
	{
		if ( _row is null || !_row.IsValid() || _vitals is null )
			return;

		var show = !menuOpen;
		if ( show != _rowShown )
		{
			_rowShown = show;
			_row.Style.Set( "display", show ? "flex" : "none" );
		}

		if ( !show )
			return;

		// Reading the mirror parses any host change first, so a rebuild (via StatusEffectsChanged) lands here rather than mid-loop.
		_ = _vitals.ActiveStatusEffects;

		for ( var i = 0; i < _slots.Count; i++ )
		{
			var slot = _slots[i];
			var text = FormatTimer( DisplaySeconds( slot.Id ) );
			if ( string.Equals( slot.AppliedTimer, text, StringComparison.Ordinal ) )
				continue;

			slot.AppliedTimer = text;
			SetTimerText( slot, text );
		}
	}

	/// <summary>
	/// Seconds shown on a square. Rested sits at its held value while comfort lasts (the host tops it up only every few seconds,
	/// which made the timer saw between 6:00 and 5:55), then counts down from there one second at a time.
	/// </summary>
	float DisplaySeconds( string effectId )
	{
		var remaining = _vitals.GetStatusEffectRemainingSeconds( effectId );
		if ( remaining < 0f || !string.Equals( effectId, StatusEffectCatalog.RestedId, StringComparison.OrdinalIgnoreCase ) )
			return remaining;

		var held = _vitals.ComfortHeldRestedSeconds();
		return held > 0f && remaining <= held + _vitals.RestedTopUpSlackSeconds ? Math.Max( remaining, held ) : remaining;
	}

	string CurrentKey()
	{
		var effects = _vitals.ActiveStatusEffects;
		if ( effects.Count == 0 )
			return string.Empty;

		var sb = new StringBuilder();
		for ( var i = 0; i < effects.Count; i++ )
		{
			if ( i > 0 )
				sb.Append( '|' );
			sb.Append( effects[i].Id );
		}

		return sb.ToString();
	}

	void RebuildSlots()
	{
		if ( _row is null || !_row.IsValid() || _vitals is null )
			return;

		var key = CurrentKey();
		if ( string.Equals( key, _builtKey, StringComparison.Ordinal ) )
			return;

		_builtKey = key;
		for ( var i = 0; i < _slots.Count; i++ )
			_slots[i].Root?.Delete();
		_slots.Clear();

		var effects = _vitals.ActiveStatusEffects;
		for ( var i = 0; i < effects.Count; i++ )
		{
			if ( StatusEffectCatalog.TryGet( effects[i].Id, out var effect ) )
				_slots.Add( BuildSquare( effect ) );
		}
	}

	Slot BuildSquare( StatusEffectData effect )
	{
		var root = new Panel { Parent = _row };
		root.Style.Width = Length.Pixels( SquareSize );
		root.Style.Height = Length.Pixels( SquareSize );
		UiStyle.Slot( root );
		// The effect's own tint shows through the slot; the frame says buff (green) or debuff (red).
		root.Style.BackgroundColor = StatusEffectCatalog.ResolveFallbackColor( effect ).WithAlpha( 0.4f );
		root.Style.Set( "border-width", $"{UiTheme.Metrics.BorderWidthStrong}px" );
		root.Style.Set( "border-color", UiStyle.Css( UiStyle.StatusColor( effect.IsBuff ) ) );
		root.Style.Set( "flex-direction", "column" );
		root.Style.Set( "align-items", "center" );
		root.Style.Set( "justify-content", "space-between" );
		root.Style.Set( "padding-top", "3px" );
		root.Style.Set( "padding-bottom", "2px" );
		root.Style.Set( "flex-shrink", "0" );
		root.Style.Set( "pointer-events", "none" );

		var name = new Label { Parent = root, Text = string.IsNullOrWhiteSpace( effect.DisplayName ) ? effect.Id : effect.DisplayName };
		UiStyle.Text( name, UiText.Hud, NameFontSize );
		name.Style.Set( "white-space", "nowrap" );
		name.Style.Set( "pointer-events", "none" );

		var icon = new Panel { Parent = root };
		icon.Style.Width = Length.Pixels( IconSize );
		icon.Style.Height = Length.Pixels( IconSize );
		icon.Style.Set( "flex-shrink", "0" );
		icon.Style.Set( "background-size", "contain" );
		icon.Style.Set( "background-repeat", "no-repeat" );
		icon.Style.Set( "background-position", "center" );
		icon.Style.Set( "pointer-events", "none" );
		MenuUiTextures.ApplyBackground( icon, effect.Icon );

		var timer = new Panel { Parent = root };
		timer.Style.Set( "flex-direction", "row" );
		timer.Style.Set( "justify-content", "center" );
		timer.Style.Set( "pointer-events", "none" );

		return new Slot { Id = effect.Id, Root = root, Timer = timer };
	}

	/// <summary>Seconds left ("5s"); a minute or more reads m:ss (rested runs for 20 minutes).</summary>
	static string FormatTimer( float seconds )
	{
		if ( seconds < 0f )
			return "";

		var total = (int)Math.Ceiling( seconds );
		if ( total < 60 )
			return $"{total}s";

		return $"{total / 60}:{total % 60:00}";
	}
}
