using System;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// The death screen (Mark 2026-12-17 playtest notes: "We need a screen for when players die"; he chose "You died", the
/// cause, and a Respawn button that takes you to your bed or the pod). Opens on the owner when the host reports the death
/// (<see cref="PlayerVitals.OwnerDied"/>). The host has already moved the pawn to its bed or landing spot with full pools;
/// while the screen is up the pawn takes no input and the cursor is free, and Respawn (click it, or press Use) hands the
/// controls back. Built and ticked by <see cref="PlayerScreenHud"/>.
/// </summary>
public sealed class DeathScreenHud : IDisposable
{
	/// <summary>Over the world HUD and the day banner, under the pause menu's popups.</summary>
	const int ZIndex = 4800;
	const float FadeInSeconds = 0.6f;

	sealed class Overlay : Panel
	{
		public bool Open;
		public override bool WantsMouseInput() => Open;
	}

	readonly PlayerVitals _vitals;
	Overlay _root;
	Label _cause;
	Panel _button;
	bool _open;
	double _openedAt;
	PlayerController _controller;
	bool _savedInput = true;
	bool _savedLook = true;

	public DeathScreenHud( PlayerVitals vitals )
	{
		_vitals = vitals;
		PlayerVitals.OwnerDied += OnOwnerDied;
	}

	public void Build( Panel parent )
	{
		_root = new Overlay { Parent = parent };
		_root.ButtonInput = PanelInputType.UI;
		_root.Style.Set( "position", "absolute" );
		_root.Style.Set( "left", "0" );
		_root.Style.Set( "top", "0" );
		_root.Style.Set( "width", "100%" );
		_root.Style.Set( "height", "100%" );
		_root.Style.Set( "flex-direction", "column" );
		_root.Style.Set( "justify-content", "center" );
		_root.Style.Set( "align-items", "center" );
		_root.Style.Set( "gap", "18px" );
		_root.Style.Set( "background-color", "rgba(8, 4, 4, 0.82)" );
		_root.Style.Set( "z-index", ZIndex.ToString() );
		_root.Style.Set( "display", "none" );
		_root.Style.Set( "pointer-events", "none" );

		var title = new Label { Parent = _root, Text = "You died" };
		UiStyle.Text( title, UiText.Title, 64f );
		title.Style.Set( "color", "rgb(214, 64, 52)" );
		title.Style.Set( "letter-spacing", "8px" );
		title.Style.Set( "text-shadow", "0px 3px 10px rgba(0,0,0,0.9)" );
		title.Style.Set( "pointer-events", "none" );

		_cause = new Label { Parent = _root, Text = string.Empty };
		UiStyle.Text( _cause, UiText.Body, 22f );
		_cause.Style.Set( "pointer-events", "none" );

		_button = new Panel { Parent = _root };
		UiStyle.Button( _button, UiButton.Primary );
		_button.Style.Set( "pointer-events", "auto" );
		_button.Style.Set( "margin-top", "20px" );
		_button.Style.PaddingLeft = Length.Pixels( 34f );
		_button.Style.PaddingRight = Length.Pixels( 34f );
		_button.Style.PaddingTop = Length.Pixels( 10f );
		_button.Style.PaddingBottom = Length.Pixels( 10f );
		var label = new Label { Parent = _button, Text = "Respawn" };
		UiStyle.ButtonLabel( label, UiButton.Primary, 22f );
		label.Style.Set( "pointer-events", "none" );
		_button.AddEventListener( "onclick", Respawn );

		var hint = new Label { Parent = _root, Text = "or press E" };
		UiStyle.Text( hint, UiText.Muted, 14f );
		hint.Style.Set( "pointer-events", "none" );
	}

	void OnOwnerDied( PlayerVitals vitals, string cause )
	{
		if ( !ReferenceEquals( vitals, _vitals ) || _root is null || !_root.IsValid() )
			return;

		_cause.Text = string.IsNullOrWhiteSpace( cause ) ? string.Empty : $"Killed by {cause}";
		_cause.Style.Set( "display", string.IsNullOrWhiteSpace( cause ) ? "none" : "flex" );
		if ( _open )
			return;

		_open = true;
		_openedAt = Time.NowDouble;
		_root.Open = true;
		_root.Style.Set( "display", "flex" );
		_root.Style.Set( "pointer-events", "all" );
		_root.Style.Set( "opacity", "0" );

		_controller = _vitals.Components.Get<PlayerController>();
		if ( _controller is not null && _controller.IsValid() )
		{
			_savedInput = _controller.UseInputControls;
			_savedLook = _controller.UseLookControls;
		}
	}

	/// <summary>True while the death screen is up (the HUD keeps other prompts out of its way).</summary>
	public bool IsOpen => _open;

	public void Tick()
	{
		if ( !_open || _root is null || !_root.IsValid() )
			return;

		var t = (float)( Time.NowDouble - _openedAt );
		_root.Style.Set( "opacity", MathF.Min( 1f, t / FadeInSeconds ).ToString( "0.###", System.Globalization.CultureInfo.InvariantCulture ) );

		if ( _controller is not null && _controller.IsValid() )
		{
			_controller.UseInputControls = false;
			_controller.UseLookControls = false;
			// With its input off the controller keeps the wish it had when the player died (a held W), and the respawned
			// pawn walked off from its bed behind this screen (Mark 2026-12-28: "John spawns in on his bed already walking").
			_controller.WishVelocity = Vector3.Zero;
		}

		if ( Mouse.Visibility != MouseVisibility.Auto )
			Mouse.Visibility = MouseVisibility.Auto;

		// Half a second before it takes a press, so a swing or a jump held at the moment of death does not skip it.
		if ( t < 0.5f )
		{
			GameInput.Suppress( "Attack1" );
			return;
		}

		if ( GameInput.Pressed( "Use" )
		     || ( GameInput.Pressed( "Attack1" ) && _button is not null && _button.IsValid() && _button.IsInside( Mouse.Position ) ) )
			Respawn();

		GameInput.Suppress( "Attack1" );
	}

	void Respawn()
	{
		if ( !_open )
			return;

		_open = false;
		if ( _root is not null && _root.IsValid() )
		{
			_root.Open = false;
			_root.Style.Set( "display", "none" );
			_root.Style.Set( "pointer-events", "none" );
		}

		if ( _controller is not null && _controller.IsValid() )
		{
			_controller.UseInputControls = _savedInput;
			_controller.UseLookControls = _savedLook;
		}

		Mouse.Visibility = MouseVisibility.Hidden;
	}

	public void Dispose()
	{
		PlayerVitals.OwnerDied -= OnOwnerDied;
		if ( _open )
			Respawn();
		_root?.Delete();
		_root = null;
	}
}
