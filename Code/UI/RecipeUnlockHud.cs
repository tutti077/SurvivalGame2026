using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// "XYZ Recipe Unlocked" popup (Mark 2026-11-30): a banner at the top centre, the recipe name, and beneath it in a small
/// font where it is made ("Workbench", "Build Hammer", "Augment Station" — <see cref="RecipeKnowledge.LocationText"/>).
/// One banner at a time from a queue; a burst (a pickup that reveals a whole group) shows the first few and folds the
/// rest into one "N more recipes unlocked" banner. Fed by <see cref="RecipeKnowledge.RecipeUnlocked"/>; drawn above the
/// menus, so an unlock while crafting is seen too. Built and ticked by <see cref="PlayerScreenHud"/>.
/// <para>
/// A completed quest (<see cref="QuestTracker.QuestCompleted"/>) shows "Quest Complete: name" with its rewards on the small
/// line, ahead of the recipe banners its rewards raise.
/// </para>
/// </summary>
public sealed class RecipeUnlockHud : IDisposable
{
	public const float ShowSeconds = 3.2f;
	public const float FadeSeconds = 0.35f;
	/// <summary>Banners queued beyond this fold into one summary banner.</summary>
	public const int MaxQueuedBanners = 3;
	/// <summary>Above the menu backdrop (1900), the menu overlay (2500) and the vitals (2600).</summary>
	public const int ZIndex = 2700;

	readonly Queue<string> _pending = new();
	readonly Queue<string> _pendingQuests = new();
	Panel _banner;
	Label _title;
	Label _where;
	double _shownAt = -1;
	bool _built;

	public void Build( Panel root )
	{
		if ( _built )
			return;

		_banner = new Panel { Parent = root };
		_banner.Style.Set( "position", "absolute" );
		_banner.Style.Set( "top", "11%" );
		_banner.Style.Set( "left", "50%" );
		_banner.Style.Set( "transform", "translateX( -50% )" );
		_banner.Style.Set( "flex-direction", "column" );
		_banner.Style.Set( "align-items", "center" );
		_banner.Style.Set( "gap", "4px" );
		_banner.Style.Set( "min-width", "340px" );
		_banner.Style.Set( "pointer-events", "none" );
		_banner.Style.Set( "z-index", ZIndex.ToString() );
		_banner.Style.Set( "display", "none" );
		UiStyle.Surface( _banner, UiSurface.Frame );
		UiStyle.Padding( _banner, 1f );

		_title = new Label { Parent = _banner, Text = "" };
		UiStyle.Text( _title, UiText.Header, UiTheme.Metrics.FontHeader );
		_title.Style.Set( "white-space", "nowrap" );

		_where = new Label { Parent = _banner, Text = "" };
		UiStyle.Text( _where, UiText.Secondary, UiTheme.Metrics.FontSmall );
		_where.Style.Set( "white-space", "nowrap" );

		RecipeKnowledge.RecipeUnlocked += Enqueue;
		QuestTracker.QuestCompleted += EnqueueQuest;
		_built = true;
	}

	public void Dispose()
	{
		if ( !_built )
			return;

		RecipeKnowledge.RecipeUnlocked -= Enqueue;
		QuestTracker.QuestCompleted -= EnqueueQuest;
		_built = false;
	}

	public void Enqueue( string recipeId )
	{
		if ( !string.IsNullOrWhiteSpace( recipeId ) )
			_pending.Enqueue( recipeId );
	}

	void EnqueueQuest( QuestDefinition quest )
	{
		if ( quest is not null )
			_pendingQuests.Enqueue( quest.Id );
	}

	public void Tick()
	{
		if ( !_built || _banner is null || !_banner.IsValid() )
			return;

		var now = Time.NowDouble;
		if ( _shownAt >= 0 )
		{
			var age = (float)( now - _shownAt );
			if ( age < ShowSeconds )
			{
				var fadeIn = Math.Clamp( age / FadeSeconds, 0f, 1f );
				var fadeOut = Math.Clamp( ( ShowSeconds - age ) / FadeSeconds, 0f, 1f );
				_banner.Style.Set( "opacity", Math.Min( fadeIn, fadeOut ).ToString( "0.###" ) );
				return;
			}

			_shownAt = -1;
			_banner.Style.Set( "display", "none" );
		}

		if ( _pendingQuests.Count > 0 )
		{
			ShowQuest( _pendingQuests.Dequeue() );
			return;
		}

		if ( _pending.Count == 0 )
			return;

		if ( _pending.Count > MaxQueuedBanners + 1 )
		{
			// Show one now, then a single banner for everything else.
			var first = _pending.Dequeue();
			var rest = _pending.Count;
			_pending.Clear();
			_pending.Enqueue( SummaryPrefix + rest );
			Show( first );
			return;
		}

		Show( _pending.Dequeue() );
	}

	const string SummaryPrefix = "#more:";

	void ShowQuest( string questId )
	{
		var quest = QuestCatalog.Get( questId );
		if ( quest is null )
			return;

		_title.Text = $"Quest Complete: {quest.DisplayName}";
		var rewards = quest.Rewards.ConvertAll( r => r.DisplayText );
		_where.Text = rewards.Count > 0 ? string.Join( " · ", rewards ) : "Quests";
		_banner.Style.Set( "display", "flex" );
		_banner.Style.Set( "opacity", "0" );
		_shownAt = Time.NowDouble;
	}

	void Show( string recipeId )
	{
		if ( recipeId.StartsWith( SummaryPrefix, StringComparison.Ordinal ) )
		{
			var count = recipeId[SummaryPrefix.Length..];
			_title.Text = $"{count} more recipes unlocked";
			_where.Text = "Crafting menus · Build Hammer · Augment Station";
		}
		else
		{
			_title.Text = $"{RecipeKnowledge.DisplayName( recipeId )} Recipe Unlocked";
			_where.Text = RecipeKnowledge.LocationText( recipeId );
		}

		_banner.Style.Set( "display", "flex" );
		_banner.Style.Set( "opacity", "0" );
		_shownAt = Time.NowDouble;
	}
}
