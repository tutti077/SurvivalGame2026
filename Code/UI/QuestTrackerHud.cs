using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// The tracked quest at the top right of the screen, just left of the minimap (Mark 2026-12-17 playtest notes: "Tracked
/// quests should appear top right of the screen to the left of the minimap"; it was at the top centre): its name and each objective with its
/// count. Which quest is <see cref="QuestTracker.TrackedQuestId"/>: the quest line's next active quest by default, or the
/// one picked with Track on the quest page; Untrack there hides it until another is tracked. Hidden while a full-screen
/// page is open and while a boss bar holds the top of the screen. Built and ticked by <see cref="PlayerScreenHud"/>.
/// </summary>
public sealed class QuestTrackerHud : IDisposable
{
	const float TopInset = 16f;
	/// <summary>The minimap frame sits 16px from the right edge and is <see cref="TerrainWorldMapFace.DefaultMinimapSize"/>
	/// wide (<see cref="TerrainMinimapHud"/>); the tracker's right edge stays 14px clear of its left edge.</summary>
	const float RightInset = 16f + TerrainWorldMapFace.DefaultMinimapSize + 14f;
	const float NameFontSize = 17f;
	const float LineFontSize = 14f;
	/// <summary>Under the recipe / quest-complete banner (2700) and the menu (ZGameMenu), above the world.</summary>
	public const int ZIndex = 1500;

	Panel _root;
	Label _name;
	Panel _lines;
	readonly List<Label> _lineLabels = new();
	bool _built;
	bool _dirty = true;
	bool _visible;
	string _shownQuestId;

	public void Build( Panel parent )
	{
		if ( _built )
			return;

		_root = new Panel { Parent = parent };
		_root.Style.Set( "position", "absolute" );
		_root.Style.Set( "top", $"{TopInset}px" );
		_root.Style.Set( "right", $"{RightInset}px" );
		_root.Style.Set( "flex-direction", "column" );
		_root.Style.Set( "align-items", "flex-end" );
		_root.Style.Set( "gap", "2px" );
		_root.Style.Set( "pointer-events", "none" );
		_root.Style.Set( "z-index", ZIndex.ToString() );
		_root.Style.Set( "display", "none" );

		_name = new Label { Parent = _root, Text = string.Empty };
		UiStyle.Text( _name, UiText.Hud, NameFontSize );
		_name.Style.Set( "white-space", "nowrap" );
		_name.Style.Set( "text-shadow", "0px 1px 3px rgba(0,0,0,0.9)" );

		_lines = new Panel { Parent = _root };
		_lines.Style.Set( "flex-direction", "column" );
		_lines.Style.Set( "align-items", "flex-end" );
		_lines.Style.Set( "gap", "1px" );

		QuestTracker.Changed += MarkDirty;
		_built = true;
	}

	public void Dispose()
	{
		if ( !_built )
			return;

		QuestTracker.Changed -= MarkDirty;
		_built = false;
	}

	void MarkDirty() => _dirty = true;

	/// <summary><paramref name="hidden"/>: a full-screen page is open or a boss bar is up.</summary>
	public void Tick( bool hidden )
	{
		if ( !_built || _root is null || !_root.IsValid() )
			return;

		var questId = hidden ? null : QuestTracker.TrackedQuestId;
		var quest = string.IsNullOrWhiteSpace( questId ) ? null : QuestCatalog.Get( questId );
		var show = quest is not null;
		if ( show != _visible )
		{
			_visible = show;
			_root.Style.Set( "display", show ? "flex" : "none" );
		}

		if ( !show )
			return;

		if ( !_dirty && string.Equals( _shownQuestId, quest.Id, StringComparison.OrdinalIgnoreCase ) )
			return;

		_dirty = false;
		_shownQuestId = quest.Id;
		_name.Text = quest.DisplayName;

		var count = quest.Objectives.Count;
		while ( _lineLabels.Count < count )
		{
			var line = new Label { Parent = _lines, Text = string.Empty };
			UiStyle.Text( line, UiText.Hud, LineFontSize );
			line.Style.Set( "white-space", "nowrap" );
			line.Style.Set( "text-shadow", "0px 1px 3px rgba(0,0,0,0.9)" );
			_lineLabels.Add( line );
		}

		for ( var i = 0; i < _lineLabels.Count; i++ )
		{
			var line = _lineLabels[i];
			if ( i >= count )
			{
				line.Style.Set( "display", "none" );
				continue;
			}

			var objective = quest.Objectives[i];
			var required = objective.RequiredCount;
			var progress = Math.Min( required, QuestTracker.GetProgress( quest.Id, i ) );
			var done = progress >= required;
			var label = string.IsNullOrWhiteSpace( objective.Label ) ? objective.Event : objective.Label;
			line.Text = required > 1 ? $"{( done ? "✓" : "•" )} {label}  {progress}/{required}" : $"{( done ? "✓" : "•" )} {label}";
			line.Style.FontColor = done ? UiTheme.Colors.PositiveColor : UiTheme.Colors.TextSecondaryColor;
			line.Style.Set( "display", "flex" );
		}
	}
}
