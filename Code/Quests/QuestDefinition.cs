using System.Collections.Generic;

namespace Survival;

/// <summary>
/// One quest from <c>data/quests.json</c>. <see cref="Requires"/> gates when the quest becomes
/// active (all listed quests must be completed first); <see cref="Objectives"/> are all required.
/// </summary>
public sealed class QuestDefinition
{
	public string Id { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;

	/// <summary>One-line task shown in the list / detail ("Craft an axe").</summary>
	public string Summary { get; set; } = string.Empty;

	/// <summary>Flavor text — hidden while the quest is locked.</summary>
	public string Description { get; set; } = string.Empty;

	/// <summary>Quest ids that must be completed before this one unlocks. Empty = available from the start.</summary>
	public List<string> Requires { get; set; } = new();

	/// <summary>
	/// Side quest (repeat-kill tallies etc.): listed under its own header, always visible with full
	/// details, and never part of the main chain. Main quests hide everything until unlocked.
	/// </summary>
	public bool Side { get; set; }

	/// <summary>
	/// Authored but not live: the catalog drops it and re-links other quests' <see cref="Requires"/> through it (a
	/// quest after it waits on the quest before it), so the chain heals around it. Its rewards are never paid. Flip to
	/// false when the content it needs exists.
	/// </summary>
	public bool Disabled { get; set; }

	/// <summary>
	/// Raise it to send every player back to the start of this one quest on their next load (Mark 2026-12-17: "Can you
	/// reset my gearing up quest?"): its progress is wiped, the recipes it awards are forgotten and its item reward can be
	/// paid again. Other quests keep their progress; quests.json's root <c>progressReset</c> resets them all.
	/// </summary>
	public int ProgressReset { get; set; }

	public List<QuestObjective> Objectives { get; set; } = new();

	/// <summary>Paid once on completion (<see cref="QuestReward"/>): recipes on this machine, items by the host, unlocks.</summary>
	public List<QuestReward> Rewards { get; set; } = new();
}
