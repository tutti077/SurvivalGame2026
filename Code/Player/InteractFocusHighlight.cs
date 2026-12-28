using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// This machine only: the soft white outline + white wash on whatever the E prompt is showing for (Mark 2026-12-28:
/// "highlight the object at the same time were prompted to pick it up ... a white hue kinda to signify youre focused on
/// that one"). <see cref="PlayerScreenHud"/> picks the target from the same priority chain that writes the prompt line, so
/// the highlight and the prompt can never point at different things. A <see cref="HighlightOutline"/> is created on the
/// target while it is focused and destroyed when focus moves; renderer tints are never touched, so nothing has to be
/// restored. The outline is made on the local peer only (never networked by a refresh, <see cref="ComponentFlags.NotSaved"/>
/// so a world save never writes it). Look in <c>data/interact_highlight.json</c>.
/// </summary>
public sealed class InteractFocusHighlight
{
	GameObject _target;
	HighlightOutline _outline;
	/// <summary>The target carries an outline of its own (a drying rack's hung item): it is left alone.</summary>
	bool _targetHasOwnOutline;

	public GameObject Target => _target;

	/// <summary>Highlight <paramref name="target"/> (null clears). <paramref name="interaction"/> puts the view camera's highlight pass in place.</summary>
	public void SetTarget( GameObject target, PlayerInventoryInteraction interaction )
	{
		if ( target is not null && !target.IsValid() )
			target = null;

		if ( target is not null && !InteractHighlightTuning.Current.Enabled )
			target = null;

		if ( ReferenceEquals( target, _target ) && (target is null || _targetHasOwnOutline || (_outline is not null && _outline.IsValid())) )
			return;

		Clear();
		if ( target is null )
			return;

		_target = target;
		if ( target.Components.Get<HighlightOutline>( FindMode.EverythingInSelf ) is not null )
		{
			_targetHasOwnOutline = true;
			return;
		}

		interaction?.EnsureViewCameraHighlight();

		var tuning = InteractHighlightTuning.Current;
		_outline = target.Components.Create<HighlightOutline>();
		_outline.Flags |= ComponentFlags.NotSaved;
		_outline.Color = tuning.OutlineColorValue;
		_outline.Width = tuning.OutlineWidth;
		_outline.InsideColor = tuning.FillColorValue;
		// Not through walls: only the part of the object the player can see lights up.
		_outline.ObscuredColor = Color.Transparent;
		_outline.InsideObscuredColor = Color.Transparent;
	}

	public void Clear()
	{
		if ( _outline is not null && _outline.IsValid() )
			_outline.Destroy();

		_outline = null;
		_target = null;
		_targetHasOwnOutline = false;
	}
}

/// <summary>
/// Look of the focus highlight from <c>data/interact_highlight.json</c> (<see cref="InteractFocusHighlight"/>). Loaded once;
/// <c>interact_highlight_reload</c> re-reads the file (the next focus change uses it).
/// </summary>
public sealed class InteractHighlightTuning
{
	const string FilePath = "data/interact_highlight.json";

	[JsonPropertyName( "enabled" )] public bool Enabled { get; set; } = true;
	/// <summary>Outline colour, "#rrggbb" or "#rrggbbaa" (alpha = how strong the edge reads).</summary>
	[JsonPropertyName( "outlineColor" )] public string OutlineColor { get; set; } = "#ffffffcc";
	/// <summary>Outline thickness in <see cref="HighlightOutline.Width"/> units (0.25 = the engine default, the drying rack items).</summary>
	[JsonPropertyName( "outlineWidth" )] public float OutlineWidth { get; set; } = 0.25f;
	/// <summary>Colour washed over the object's visible surface.</summary>
	[JsonPropertyName( "fillColor" )] public string FillColor { get; set; } = "#ffffff";
	/// <summary>How much of <see cref="FillColor"/> is washed over the object, 0-1 (0 = outline only).</summary>
	[JsonPropertyName( "fillStrength" )] public float FillStrength { get; set; } = 0.12f;

	[JsonIgnore] public Color OutlineColorValue => UiThemeColors.ParseColor( OutlineColor, new Color( 1f, 1f, 1f, 0.8f ) );

	[JsonIgnore]
	public Color FillColorValue
	{
		get
		{
			var c = UiThemeColors.ParseColor( FillColor, Color.White );
			return c.WithAlpha( c.a * Math.Clamp( FillStrength, 0f, 1f ) );
		}
	}

	static InteractHighlightTuning _current;

	public static InteractHighlightTuning Current
	{
		get
		{
			_current ??= Load() ?? new InteractHighlightTuning();
			return _current;
		}
	}

	[ConCmd( "interact_highlight_reload", Help = "Re-read data/interact_highlight.json (the white outline on what the E prompt points at)." )]
	public static void ReloadCommand()
	{
		_current = null;
		_ = Current;
		Log.Info( "[InteractHighlight] reloaded data/interact_highlight.json" );
	}

	static InteractHighlightTuning Load()
	{
		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;

				var json = FileSystem.Mounted.ReadAllText( path );
				if ( string.IsNullOrWhiteSpace( json ) )
					continue;

				var tuning = JsonSerializer.Deserialize<InteractHighlightTuning>( json );
				if ( tuning is not null )
					return tuning;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[InteractHighlight] could not read {path}: {e.Message}" );
			}
		}

		Log.Warning( "[InteractHighlight] data/interact_highlight.json not found — using built-in defaults." );
		return null;
	}
}
