using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// The build label, small in the bottom-right corner (Mark 2026-12-15: "put game version at the bottom right when we launch the
/// game in any version"). One component on its own <see cref="ScreenPanel"/> object ("BuildLabel") in main, mainmenu,
/// terrainTest and testscene1; its ScreenPanel sorts above the pawn HUD and the menus, so it shows on every screen, loading
/// and the main menu included. Text from <see cref="Game.GameBuildLabel.Display"/> (Assets/data/build_label.txt), look from the
/// theme (<see cref="UiText.Hud"/> at the small size, half see-through). Takes no input.
/// </summary>
[Title( "Game Build Label Hud" )]
public sealed class GameBuildLabelHud : PanelComponent
{
	/// <summary>See-through enough to stay out of the way, readable over sky and snow (the Hud text has the theme shadow).</summary>
	const float LabelOpacity = 0.6f;

	/// <summary>The label text is read again this often (real seconds; <see cref="Game.GameBuildLabel"/> itself re-reads the file every 5 s).</summary>
	const float RefreshSeconds = 1f;

	Label _label;
	int _themeVersion = -1;
	RealTimeSince _sinceRefresh;

	protected override void OnTreeFirstBuilt()
	{
		base.OnTreeFirstBuilt();
		EnsureBuilt();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		EnsureBuilt();
		if ( _label is null || _sinceRefresh < RefreshSeconds )
			return;

		_sinceRefresh = 0f;
		Refresh();
	}

	void EnsureBuilt()
	{
		if ( _label is not null && _label.IsValid() )
			return;

		Panel.Style.Set( "position", "absolute" );
		Panel.Style.Set( "left", "0" );
		Panel.Style.Set( "top", "0" );
		Panel.Style.Set( "width", "100%" );
		Panel.Style.Set( "height", "100%" );
		Panel.Style.Set( "pointer-events", "none" );

		_label = new Label { Parent = Panel };
		_label.Style.Set( "position", "absolute" );
		_label.Style.Set( "right", "10px" );
		_label.Style.Set( "bottom", "6px" );
		_label.Style.Set( "pointer-events", "none" );
		_label.Style.Opacity = LabelOpacity;
		_themeVersion = -1;
		Refresh();
	}

	void Refresh()
	{
		if ( _themeVersion != UiTheme.Version )
		{
			_themeVersion = UiTheme.Version;
			UiStyle.Text( _label, UiText.Hud, UiTheme.Metrics.FontSmall );
		}

		// not inside the interpolation: there the ':' of 'global::' starts a format specifier
		var text = "v" + global::Game.GameBuildLabel.Display;
		if ( TestCharacter.On )
			text += " · test character";
		if ( _label.Text != text )
			_label.Text = text;
	}
}
