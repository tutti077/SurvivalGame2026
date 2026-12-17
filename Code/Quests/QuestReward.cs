using System;

namespace Survival;

/// <summary>
/// One reward of a quest (<c>data/quests.json</c> → <c>rewards[]</c>), paid once when the quest completes. Exactly one of
/// the three kinds is set:
/// <list type="bullet">
/// <item><see cref="Recipe"/> — a recipe, build piece, augment or discovery group id, awarded on the player's own machine
/// through <see cref="RecipeKnowledge.Award"/> (it stays hidden until then: keep it out of every <c>foundAny</c> group).</item>
/// <item><see cref="Item"/> + <see cref="Count"/> — resources the host adds to the pawn's inventory (dropped at the feet
/// when it is full).</item>
/// <item><see cref="Unlock"/> — a feature the player does not have until the quest is done (<see cref="QuestUnlocks"/>).</item>
/// </list>
/// </summary>
public sealed class QuestReward
{
	public string Recipe { get; set; } = string.Empty;
	public string Item { get; set; } = string.Empty;
	public int Count { get; set; } = 1;
	public string Unlock { get; set; } = string.Empty;

	public bool IsRecipe => !string.IsNullOrWhiteSpace( Recipe );
	public bool IsItem => !string.IsNullOrWhiteSpace( Item );
	public bool IsUnlock => !string.IsNullOrWhiteSpace( Unlock );

	public int ItemCount => Math.Max( 1, Count );

	/// <summary>Line for the quest menu and the completion banner: "Workbench recipe", "3 × Wood", "Map tab".</summary>
	public string DisplayText
	{
		get
		{
			if ( IsRecipe )
			{
				if ( RecipeDiscoveryCatalog.TryGetGroup( Recipe, out var group ) )
					return $"{( string.IsNullOrWhiteSpace( group.DisplayName ) ? group.Id : group.DisplayName )} recipes";
				return $"{RecipeKnowledge.DisplayName( Recipe )} recipe";
			}

			if ( IsItem )
			{
				var name = ResourceCatalog.Resolve( Item ).DisplayName;
				return $"{ItemCount} × {( string.IsNullOrWhiteSpace( name ) ? Item : name )}";
			}

			return IsUnlock ? QuestUnlocks.DisplayName( Unlock ) : string.Empty;
		}
	}
}

/// <summary>Feature ids a quest reward can unlock (<see cref="QuestReward.Unlock"/>).</summary>
public static class QuestUnlocks
{
	/// <summary>The Map page in the menu tab bar (and its hotkey). Mark 2026-11-30: No Roads Needed unlocks it.</summary>
	public const string MapTab = "map_tab";

	/// <summary>The Augments page (paper doll) in the tab bar. Mark 2026-12-17 playtest: "Augments page shouldnt exist when the game
	/// first starts ... That page will be unlocked after first boss is dead" (Boss1 rewards it).</summary>
	public const string AugmentsTab = "augments_tab";

	public static string DisplayName( string unlockId ) => unlockId?.Trim().ToLowerInvariant() switch
	{
		MapTab => "Map tab",
		AugmentsTab => "Augments tab",
		_ => unlockId ?? string.Empty,
	};
}
