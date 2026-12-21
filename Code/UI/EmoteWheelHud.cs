using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// The H radial: the five emotes (<see cref="PlayerAnimation.EmoteWheelEntries"/>) on a ring round screen centre while
/// <see cref="PlayerAnimation.IsEmoteWheelOpen"/>. Entry 0 sits at the top, the rest clockwise, as the pawn turns mouse
/// travel into a pick. The one pointed at is highlighted and named in the middle. Laid out like
/// <see cref="AugmentWheelHud"/>, with names only (no icons yet).
/// </summary>
public sealed class EmoteWheelHud
{
	const float RingRadius = 150f;
	const float EntrySize = 96f;
	const float NameFont = 15f;
	const float CenterFont = 18f;

	readonly List<Panel> _entries = new();
	readonly List<UiSlotState?> _states = new();

	Panel _host;
	Label _center;
	PlayerAnimation _animation;
	bool _shown;

	public void Build( Panel root, PlayerAnimation animation )
	{
		_animation = animation;

		_host = new Panel { Parent = root };
		_host.Style.Set( "position", "absolute" );
		_host.Style.Set( "left", "0" );
		_host.Style.Set( "top", "0" );
		_host.Style.Set( "right", "0" );
		_host.Style.Set( "bottom", "0" );
		_host.Style.Set( "justify-content", "center" );
		_host.Style.Set( "align-items", "center" );
		_host.Style.Set( "pointer-events", "none" );
		_host.Style.Set( "display", "none" );
		_host.Style.Set( "z-index", "50" );

		var ring = new Panel { Parent = _host };
		ring.Style.Set( "position", "relative" );
		ring.Style.Width = Length.Pixels( (RingRadius + EntrySize) * 2f );
		ring.Style.Height = Length.Pixels( (RingRadius + EntrySize) * 2f );
		ring.Style.Set( "pointer-events", "none" );

		_center = new Label { Parent = ring, Text = "" };
		_center.Style.Set( "position", "absolute" );
		_center.Style.Set( "left", "0" );
		_center.Style.Set( "right", "0" );
		_center.Style.Set( "top", $"{RingRadius + EntrySize - CenterFont}px" );
		_center.Style.Set( "text-align", "center" );
		UiStyle.Text( _center, UiText.Hud, CenterFont );
		_center.Style.Set( "pointer-events", "none" );

		var entries = PlayerAnimation.EmoteWheelEntries;
		var centre = RingRadius + EntrySize;
		for ( var i = 0; i < entries.Length; i++ )
		{
			var angle = System.MathF.PI * 2f * i / entries.Length;
			var x = centre + System.MathF.Sin( angle ) * RingRadius - EntrySize * 0.5f;
			var y = centre - System.MathF.Cos( angle ) * RingRadius - EntrySize * 0.5f;

			var entry = new Panel { Parent = ring };
			entry.Style.Set( "position", "absolute" );
			entry.Style.Left = Length.Pixels( x );
			entry.Style.Top = Length.Pixels( y );
			entry.Style.Width = Length.Pixels( EntrySize );
			entry.Style.Height = Length.Pixels( EntrySize );
			entry.Style.Set( "align-items", "center" );
			entry.Style.Set( "justify-content", "center" );
			UiStyle.Slot( entry, UiTheme.Metrics.RadiusLarge );
			entry.Style.Set( "pointer-events", "none" );

			var name = new Label { Parent = entry, Text = entries[i].Name };
			UiStyle.Text( name, UiText.Hud, NameFont );
			name.Style.Set( "text-align", "center" );
			name.Style.Set( "white-space", "normal" );

			_entries.Add( entry );
			_states.Add( null );
		}
	}

	public void Tick()
	{
		if ( _host is null || !_host.IsValid() || _animation is null || !_animation.IsValid() )
			return;

		var open = _animation.IsEmoteWheelOpen;
		if ( open != _shown )
		{
			_shown = open;
			_host.Style.Set( "display", open ? "flex" : "none" );
		}

		if ( !open )
			return;

		var selected = _animation.EmoteWheelSelectedIndex;
		for ( var i = 0; i < _entries.Count; i++ )
		{
			var state = i == selected ? UiSlotState.Selected : UiSlotState.Idle;
			if ( _states[i] == state || _entries[i] is null || !_entries[i].IsValid() )
				continue;

			_states[i] = state;
			UiStyle.SetSlotState( _entries[i], state );
		}

		var entries = PlayerAnimation.EmoteWheelEntries;
		_center.Text = selected >= 0 && selected < entries.Length ? entries[selected].Name : "Move to pick · release H";
	}

	public void Dispose()
	{
		_host?.Delete();
		_host = null;
	}
}
