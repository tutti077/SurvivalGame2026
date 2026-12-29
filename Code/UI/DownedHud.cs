using System;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// The downed state's HUD (PlayerVitals.Downed.cs; Mark 2026-12-28: "they either can die by waiting out the 60s timer, or by
/// forcing death"). Downed: a red wash at the screen's edge, "Downed", the bleed-out seconds, the give-up hold with its
/// bar, and who is reviving or carrying them. Helping: the prompt for the downed teammate in reach (revive, pick up, put
/// down) with the hold's bar (<see cref="PlayerInventoryInteraction.DownedAllyPrompt"/>). Built and ticked by
/// <see cref="PlayerScreenHud"/>, owner only.
/// </summary>
public sealed class DownedHud : IDisposable
{
	/// <summary>Over the world HUD, under the death screen (4800).</summary>
	const int ZIndex = 4700;

	readonly PlayerVitals _vitals;
	PlayerInventoryInteraction _interaction;

	Panel _downedRoot;
	Label _downedTitle;
	Label _bleedLabel;
	Label _helpLabel;
	Panel _helpTrack;
	Panel _helpFill;
	Label _giveUpLabel;
	Panel _giveUpTrack;
	Panel _giveUpFill;

	Panel _promptRoot;
	Label _promptLabel;
	Panel _promptTrack;
	Panel _promptFill;

	string _lastBleed;
	string _lastHelp;
	string _lastGiveUp;
	string _lastPrompt;

	public DownedHud( PlayerVitals vitals ) => _vitals = vitals;

	public void Build( Panel parent )
	{
		_downedRoot = new Panel { Parent = parent };
		_downedRoot.Style.Set( "position", "absolute" );
		_downedRoot.Style.Set( "left", "0" );
		_downedRoot.Style.Set( "top", "0" );
		_downedRoot.Style.Set( "width", "100%" );
		_downedRoot.Style.Set( "height", "100%" );
		_downedRoot.Style.Set( "flex-direction", "column" );
		_downedRoot.Style.Set( "justify-content", "flex-end" );
		_downedRoot.Style.Set( "align-items", "center" );
		_downedRoot.Style.Set( "padding-bottom", "220px" );
		_downedRoot.Style.Set( "gap", "8px" );
		_downedRoot.Style.Set( "pointer-events", "none" );
		_downedRoot.Style.Set( "z-index", ZIndex.ToString() );
		_downedRoot.Style.Set( "display", "none" );
		// A dark red rim round the screen while down.
		_downedRoot.Style.Set( "box-shadow", "inset 0px 0px 180px rgba(150, 10, 10, 0.75)" );

		_downedTitle = AddLabel( _downedRoot, "Downed", UiText.Title, 46f );
		_downedTitle.Style.Set( "color", "rgb(214, 64, 52)" );
		_downedTitle.Style.Set( "letter-spacing", "6px" );
		_bleedLabel = AddLabel( _downedRoot, string.Empty, UiText.Hud, 22f );
		_helpLabel = AddLabel( _downedRoot, string.Empty, UiText.Hud, 18f );
		(_helpTrack, _helpFill) = AddBar( _downedRoot, new Color( 0.35f, 0.85f, 0.45f ) );
		_giveUpLabel = AddLabel( _downedRoot, string.Empty, UiText.Hud, 16f );
		_giveUpLabel.Style.Set( "margin-top", "10px" );
		(_giveUpTrack, _giveUpFill) = AddBar( _downedRoot, new Color( 0.85f, 0.2f, 0.18f ) );

		_promptRoot = new Panel { Parent = parent };
		_promptRoot.Style.Set( "position", "absolute" );
		_promptRoot.Style.Set( "left", "0" );
		_promptRoot.Style.Set( "top", "58%" );
		_promptRoot.Style.Set( "width", "100%" );
		_promptRoot.Style.Set( "flex-direction", "column" );
		_promptRoot.Style.Set( "align-items", "center" );
		_promptRoot.Style.Set( "gap", "6px" );
		_promptRoot.Style.Set( "pointer-events", "none" );
		_promptRoot.Style.Set( "z-index", ZIndex.ToString() );
		_promptRoot.Style.Set( "display", "none" );
		_promptLabel = AddLabel( _promptRoot, string.Empty, UiText.Hud, 20f );
		(_promptTrack, _promptFill) = AddBar( _promptRoot, new Color( 0.35f, 0.85f, 0.45f ) );
	}

	static Label AddLabel( Panel parent, string text, UiText kind, float size )
	{
		var label = new Label { Parent = parent, Text = text };
		UiStyle.Text( label, kind, size );
		label.Style.Set( "pointer-events", "none" );
		return label;
	}

	static (Panel Track, Panel Fill) AddBar( Panel parent, Color color )
	{
		var track = new Panel { Parent = parent };
		track.Style.Width = Length.Pixels( 260f );
		track.Style.Height = Length.Pixels( 10f );
		track.Style.Set( "pointer-events", "none" );
		track.Style.Set( "display", "none" );
		var fill = new Panel { Parent = track };
		fill.Style.Set( "position", "absolute" );
		fill.Style.Set( "left", "0" );
		fill.Style.Set( "top", "0" );
		fill.Style.Set( "bottom", "0" );
		fill.Style.Set( "width", "0%" );
		fill.Style.Set( "pointer-events", "none" );
		UiStyle.Bar( track, fill, color );
		return (track, fill);
	}

	static void Show( Panel panel, bool on )
	{
		if ( panel is not null && panel.IsValid() )
			panel.Style.Set( "display", on ? "flex" : "none" );
	}

	static void SetBar( Panel track, Panel fill, float value )
	{
		var on = value > 0.001f;
		Show( track, on );
		if ( on && fill is not null && fill.IsValid() )
			fill.Style.Set( "width", $"{Math.Clamp( value, 0f, 1f ) * 100f:0.#}%" );
	}

	static void SetText( Label label, ref string last, string text )
	{
		text ??= string.Empty;
		if ( label is null || !label.IsValid() || text == last )
			return;
		last = text;
		label.Text = text;
		label.Style.Set( "display", text.Length > 0 ? "flex" : "none" );
	}

	public void Tick()
	{
		if ( _vitals is null || !_vitals.IsValid() || _downedRoot is null || !_downedRoot.IsValid() )
			return;

		TickDowned();
		TickPrompt();
	}

	void TickDowned()
	{
		var downed = _vitals.IsDowned;
		Show( _downedRoot, downed );
		if ( !downed )
			return;

		var seconds = (int)MathF.Ceiling( Math.Max( 0f, _vitals.DownedSecondsLeft ) );
		var help = "";
		var helpProgress = 0f;
		if ( _vitals.IsCarried )
		{
			var carrier = _vitals.Carrier;
			help = $"Carried by {(carrier is not null ? HubIdentity.DisplayName( carrier.GameObject ) : "a teammate")}";
		}
		else if ( _vitals.ReviverId != Guid.Empty )
		{
			var reviver = _vitals.Scene?.Directory.FindByGuid( _vitals.ReviverId );
			help = $"{(reviver is not null ? HubIdentity.DisplayName( reviver ) : "A teammate")} is reviving you";
			helpProgress = Math.Max( 0.02f, _vitals.ReviveProgress );
		}
		else
			help = "A teammate with a revive augment can get you up";

		SetText( _bleedLabel, ref _lastBleed, _vitals.ReviverId != Guid.Empty ? $"Bleeding out: {seconds} s (held)" : $"Bleeding out: {seconds} s" );
		SetText( _helpLabel, ref _lastHelp, help );
		SetBar( _helpTrack, _helpFill, helpProgress );

		var giveUp = _vitals.OwnerGiveUpProgress;
		SetText( _giveUpLabel, ref _lastGiveUp, $"Hold {GameInput.KeyLabel( PlayerVitals.GiveUpAction )} to give up" );
		SetBar( _giveUpTrack, _giveUpFill, giveUp );
	}

	void TickPrompt()
	{
		_interaction ??= _vitals.Components.Get<PlayerInventoryInteraction>();
		var prompt = !_vitals.IsDowned && !_vitals.IsCarried && _interaction is not null && _interaction.IsValid()
		             && !_interaction.IsSeatedInVehicle && !_interaction.IsLyingInBed
			? _interaction.DownedAllyPrompt
			: null;
		var on = !string.IsNullOrEmpty( prompt );
		Show( _promptRoot, on );
		if ( !on )
			return;

		SetText( _promptLabel, ref _lastPrompt, prompt );
		SetBar( _promptTrack, _promptFill, _interaction.DownedAllyProgress );
	}

	public void Dispose()
	{
		_downedRoot?.Delete();
		_downedRoot = null;
		_promptRoot?.Delete();
		_promptRoot = null;
	}
}
