namespace Survival;

/// <summary>
/// Fly camera speed menu (Mark 2026-11-24: "if i hit tab a dev menu pops up and I can change the speed manually. 2 bars,
/// one for standard and one for shift flying"). Tab (the <c>InventoryMenu</c> action - no pawn menu exists while the fly
/// camera has the input) opens a panel under the altimeter with two bars in m/s. While it is open the mouse moves a soft
/// cursor instead of the view (the mouse stays captured, the menus' pattern) and WASD still flies, so a speed can be
/// felt while it is dragged. The bars write <see cref="MoveSpeed"/> and <see cref="FastMoveMultiplier"/> for this play
/// session only; the scene keeps its saved values.
/// </summary>
public sealed partial class TerrainTestFlyCamera
{
	const float SpeedMenuStandardMinMps = 1f, SpeedMenuStandardMaxMps = 150f;
	const float SpeedMenuShiftMinMps = 10f, SpeedMenuShiftMaxMps = 600f;

	bool _speedMenuOpen;
	Vector2 _speedMenuCursor;
	/// <summary>0 = none, 1 = standard bar, 2 = shift bar: the bar pressed and still held.</summary>
	int _speedMenuDrag;
	CameraComponent _speedMenuCamera;

	float StandardMetersPerSecond => TerrainWorldUnits.EngineToMeters( MoveSpeed );
	float ShiftMetersPerSecond => StandardMetersPerSecond * FastMoveMultiplier;

	static Rect SpeedMenuPanelRect => new( 16f, 84f, 460f, 214f );
	static Rect SpeedMenuTrackRect( int bar ) => new( 36f, bar == 1 ? 164f : 240f, 420f, 26f );

	void ToggleSpeedMenu()
	{
		_speedMenuOpen = !_speedMenuOpen;
		_speedMenuDrag = 0;
		if ( _speedMenuOpen )
			_speedMenuCursor = SpeedMenuPanelRect.Center;
		else
			_viewAngles = WorldRotation.Angles();
	}

	/// <summary>Open menu: the mouse drives the soft cursor and a held click drags a bar.</summary>
	void TickSpeedMenu()
	{
		_speedMenuCursor += Input.MouseDelta;
		_speedMenuCursor = new Vector2(
			Math.Clamp( _speedMenuCursor.x, 0f, Screen.Width - 1f ),
			Math.Clamp( _speedMenuCursor.y, 0f, Screen.Height - 1f ) );

		if ( !GameInput.KeyDown( GameInput.LeftMouse ) )
		{
			_speedMenuDrag = 0;
			return;
		}

		if ( GameInput.KeyPressed( GameInput.LeftMouse ) )
		{
			_speedMenuDrag = 0;
			for ( var bar = 1; bar <= 2; bar++ )
			{
				if ( SpeedMenuTrackRect( bar ).Grow( 6f, 10f ).IsInside( _speedMenuCursor ) )
					_speedMenuDrag = bar;
			}
		}

		if ( _speedMenuDrag == 0 )
			return;

		var track = SpeedMenuTrackRect( _speedMenuDrag );
		var t = Math.Clamp( (_speedMenuCursor.x - track.Left) / track.Width, 0f, 1f );
		if ( _speedMenuDrag == 1 )
			SetFlySpeeds( MathF.Round( SpeedMenuStandardMinMps + (SpeedMenuStandardMaxMps - SpeedMenuStandardMinMps) * t ), ShiftMetersPerSecond );
		else
			SetFlySpeeds( StandardMetersPerSecond, MathF.Round( (SpeedMenuShiftMinMps + (SpeedMenuShiftMaxMps - SpeedMenuShiftMinMps) * t) / 5f ) * 5f );
	}

	/// <summary>Both speeds in m/s. The shift speed is stored as a factor of the standard one, so it is re-derived here and a standard-bar drag leaves it where it was.</summary>
	void SetFlySpeeds( float standardMps, float shiftMps )
	{
		standardMps = Math.Clamp( standardMps, SpeedMenuStandardMinMps, SpeedMenuStandardMaxMps );
		MoveSpeed = TerrainWorldUnits.MetersToEngine( standardMps );
		FastMoveMultiplier = Math.Max( 0.01f, shiftMps ) / standardMps;
	}

	protected override void OnPreRender()
	{
		if ( !_speedMenuOpen )
			return;

		if ( InputLocked || _scripted )
		{
			_speedMenuOpen = false;
			return;
		}

		if ( _speedMenuCamera is null || !_speedMenuCamera.IsValid() )
			_speedMenuCamera = Components.Get<CameraComponent>( FindMode.EverythingInSelf );
		if ( _speedMenuCamera is null || !_speedMenuCamera.Enabled )
			return;

		var c = UiTheme.Colors;
		var m = UiTheme.Metrics;
		var hud = _speedMenuCamera.Overlay;
		var panel = SpeedMenuPanelRect;

		hud.DrawRect( panel, c.PanelColor, new Vector4( m.Radius ), new Vector4( m.BorderWidth ), c.BorderColor );
		hud.DrawText( "Fly camera speed", m.FontHeader, c.AccentColor, new Rect( panel.Left + 20f, panel.Top + 12f, 300f, 28f ), TextFlag.LeftCenter );
		hud.DrawText( "Tab closes", m.FontSmall, c.TextMutedColor, new Rect( panel.Right - 140f, panel.Top + 12f, 120f, 28f ), TextFlag.RightCenter );

		DrawSpeedBar( hud, 1, "Standard", StandardMetersPerSecond, SpeedMenuStandardMinMps, SpeedMenuStandardMaxMps );
		DrawSpeedBar( hud, 2, "Shift", ShiftMetersPerSecond, SpeedMenuShiftMinMps, SpeedMenuShiftMaxMps );

		var cursor = new Rect( _speedMenuCursor.x - 5f, _speedMenuCursor.y - 5f, 10f, 10f );
		hud.DrawRect( cursor, c.SoftCursorColor, new Vector4( 5f ), new Vector4( m.BorderWidth ), c.SoftCursorBorderColor );
	}

	void DrawSpeedBar( Sandbox.Rendering.HudPainter hud, int bar, string title, float mps, float min, float max )
	{
		var c = UiTheme.Colors;
		var m = UiTheme.Metrics;
		var track = SpeedMenuTrackRect( bar );
		var label = new Rect( track.Left, track.Top - 30f, track.Width, 26f );

		hud.DrawText( title, m.FontBody, c.TextPrimaryColor, label, TextFlag.LeftCenter );
		hud.DrawText( $"{mps:0} m/s  ({mps * 2.237f:0} mph)", m.FontBody, c.TextSecondaryColor, label, TextFlag.RightCenter );

		hud.DrawRect( track, c.BarTrackColor, new Vector4( m.RadiusSmall ), new Vector4( m.BorderWidth ), c.BarBorderColor );
		var t = Math.Clamp( (mps - min) / (max - min), 0f, 1f );
		if ( t > 0.001f )
		{
			var fill = new Rect( track.Left, track.Top, track.Width * t, track.Height );
			hud.DrawRect( fill, _speedMenuDrag == bar ? c.AccentBrightColor : c.AccentColor, new Vector4( m.RadiusSmall ), default, default );
		}
	}
}
