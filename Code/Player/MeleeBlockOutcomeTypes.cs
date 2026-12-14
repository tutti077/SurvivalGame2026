using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Survival;

public enum MeleeStunTier : byte
{
	None = 0,
	Light = 1,
	Heavy = 2,
}

/// <summary>One row from <c>data/melee_block_outcomes.json</c> (seconds + point costs).</summary>
public sealed class MeleeBlockOutcomeData
{
	[JsonPropertyName( "tier" )]
	public string Tier { get; set; } = "Light";

	[JsonPropertyName( "durationSeconds" )]
	public float DurationSeconds { get; set; }

	[JsonPropertyName( "healthDamage" )]
	public float HealthDamage { get; set; }

	[JsonPropertyName( "staminaCost" )]
	public float StaminaCost { get; set; }
}

sealed class MeleeBlockOutcomeFile
{
	[JsonPropertyName( "outcomes" )]
	public Dictionary<string, MeleeBlockOutcomeData> Outcomes { get; set; }
}

/// <summary>Resolved block result applied to the defender (duration-based stun + fixed HP/stamina).</summary>
public readonly struct MeleeBlockOutcome
{
	public string OutcomeId { get; init; }
	public MeleeStunTier Tier { get; init; }
	public float DurationSeconds { get; init; }
	public float HealthDamage { get; init; }
	public float StaminaCost { get; init; }
	/// <summary>Not a block at all: the defender's own swing intercepted the blade (a chamber — no cost, no stun).</summary>
	public bool WasChambered { get; init; }
	/// <summary>A timed parry stopped the blow (no parry rule sets it yet - P6 parry training); the block sparks go yellow.</summary>
	public bool WasParried { get; init; }
}
