using System;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// "Day N" fades in at midnight, holds, and fades out (Mark 2026-12-17 playtest notes: "At midnight every day it should fade
/// in Day XYZ then fade out"). The calendar day is counted from the game clock (<see cref="EnvironmentDayNightCycle.TryGetGameHours"/>:
/// hours since day 1's 06:00 dawn), so midnight is where the new calendar day begins. Never shown on the first frame of a
/// session, only when the clock crosses a midnight. Built and ticked by <see cref="PlayerScreenHud"/>.
/// <para>The day number comes from this machine's clock; a client's counter is not synced from the host yet.</para>
/// </summary>
public sealed class DayBannerHud
{
	const float FadeInSeconds = 1.2f;
	const float HoldSeconds = 2.5f;
	const float FadeOutSeconds = 1.5f;
	const float FontSize = 44f;
	/// <summary>Above the world HUD, under the menus' banners.</summary>
	const int ZIndex = 1550;

	Panel _root;
	Label _label;
	int _lastCalendarDay = -1;
	double _lastHours = -1;
	double _shownAt = -1;
	float _appliedOpacity = -1f;

	public void Build( Panel parent )
	{
		_root = new Panel { Parent = parent };
		_root.Style.Set( "position", "absolute" );
		_root.Style.Set( "left", "0" );
		_root.Style.Set( "width", "100%" );
		_root.Style.Set( "top", "26%" );
		_root.Style.Set( "justify-content", "center" );
		_root.Style.Set( "pointer-events", "none" );
		_root.Style.Set( "z-index", ZIndex.ToString() );
		_root.Style.Set( "display", "none" );

		_label = new Label { Parent = _root, Text = string.Empty };
		UiStyle.Text( _label, UiText.Title, FontSize );
		_label.Style.Set( "letter-spacing", "6px" );
		_label.Style.Set( "text-shadow", "0px 2px 6px rgba(0,0,0,0.9)" );
	}

	/// <summary>Calendar day of an absolute game-clock reading (day 1 runs from its 06:00 start to the first midnight).</summary>
	public static int CalendarDay( double gameHours ) => (int)Math.Floor( ( gameHours + 6.0 ) / 24.0 ) + 1;

	public void Tick()
	{
		if ( _root is null || !_root.IsValid() )
			return;

		if ( EnvironmentDayNightCycle.TryGetGameHours( out var hours ) )
		{
			var day = CalendarDay( hours );
			// Only a real midnight crossing: one day on, and the clock moved forward by less than a few hours since the
			// last frame (a world load that sets the saved clock is a jump, not a midnight; sleep fast-forward is not).
			if ( _lastCalendarDay > 0 && day == _lastCalendarDay + 1 && hours - _lastHours is > 0.0 and < 4.0 )
			{
				_label.Text = $"Day {day}";
				_shownAt = Time.NowDouble;
			}

			_lastCalendarDay = day;
			_lastHours = hours;
		}

		var opacity = 0f;
		if ( _shownAt >= 0 )
		{
			var t = (float)( Time.NowDouble - _shownAt );
			if ( t < FadeInSeconds )
				opacity = t / FadeInSeconds;
			else if ( t < FadeInSeconds + HoldSeconds )
				opacity = 1f;
			else if ( t < FadeInSeconds + HoldSeconds + FadeOutSeconds )
				opacity = 1f - ( t - FadeInSeconds - HoldSeconds ) / FadeOutSeconds;
			else
				_shownAt = -1;
		}

		if ( MathF.Abs( opacity - _appliedOpacity ) < 0.01f )
			return;

		_appliedOpacity = opacity;
		_root.Style.Set( "display", opacity > 0.01f ? "flex" : "none" );
		_root.Style.Set( "opacity", opacity.ToString( "0.00", System.Globalization.CultureInfo.InvariantCulture ) );
	}
}
