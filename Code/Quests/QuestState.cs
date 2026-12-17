using System;
using System.Collections.Generic;

namespace Survival;

public enum QuestState
{
	/// <summary>Prerequisites not met — title visible, description hidden.</summary>
	Locked = 0,

	/// <summary>Available and counting progress.</summary>
	Active = 1,

	Completed = 2,
}

/// <summary>On-disk shape of one player's quest progress (<see cref="QuestSaveStore"/>).</summary>
public sealed class QuestSaveFile
{
	public const int CurrentVersion = 1;

	public int Version { get; set; } = CurrentVersion;

	/// <summary>Steam id the file belongs to ("local" when no Steam identity was available).</summary>
	public string PlayerKey { get; set; } = string.Empty;

	public string UpdatedUtc { get; set; } = string.Empty;

	/// <summary>quests.json's <c>progressReset</c> when this file was written; a lower value than the data's wipes it on load.</summary>
	public int ProgressReset { get; set; }

	/// <summary>The quest the player picked to show at the top of the screen (empty = follow the quest line).</summary>
	public string TrackedQuestId { get; set; } = string.Empty;

	/// <summary>The player untracked their quest: nothing shows until they track one by hand (Mark 2026-12-17).</summary>
	public bool TrackingOff { get; set; }

	public Dictionary<string, QuestSaveEntry> Quests { get; set; } = new( StringComparer.OrdinalIgnoreCase );
}

public sealed class QuestSaveEntry
{
	public bool Completed { get; set; }

	public string CompletedUtc { get; set; } = string.Empty;

	/// <summary>The quest's rewards were paid (<see cref="PlayerQuests"/>). A completed quest without it pays on the next pawn bind.</summary>
	public bool Rewarded { get; set; }

	/// <summary>The quest's own <see cref="QuestDefinition.ProgressReset"/> when this entry was written; lower wipes this quest on load.</summary>
	public int ProgressReset { get; set; }

	/// <summary>Per-objective counts, in <see cref="QuestDefinition.Objectives"/> order.</summary>
	public int[] Progress { get; set; } = Array.Empty<int>();
}
