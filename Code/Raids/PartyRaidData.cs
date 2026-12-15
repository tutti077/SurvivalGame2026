using System.Collections.Generic;

namespace Survival;

/// <summary>
/// Party raid tuning from <c>data/party_raids.json</c> (<see cref="PartyRaidCatalog"/>): when a quiet player gets jumped
/// by a feral pack and how the pack comes in. Distances are world meters (40 u/m, <see cref="TerrainWorldUnits"/>),
/// times real seconds, ages in-game days - converted once in <see cref="PartyRaidDirector"/>.
/// </summary>
public sealed class PartyRaidData
{
	/// <summary>No party raid before the world is this many in-game days old (game hours since day 1 dawn / 24).</summary>
	public float MinWorldAgeDays { get; set; } = 5f;
	/// <summary>In-game days between two party raids on the same player.</summary>
	public float DaysBetweenRaids { get; set; } = 1f;
	/// <summary>A player who died this recently is left alone.</summary>
	public float NoDeathSeconds { get; set; } = 600f;
	/// <summary>A player who started no attack for this long is fair game.</summary>
	public float NoAttackSeconds { get; set; } = 300f;
	/// <summary>Only this far (or further) from the player's bed - no bed: their pod landing, else the scene spawn.</summary>
	public float MinDistanceFromBedMeters { get; set; } = 500f;

	/// <summary>Ferals per pack with one player connected (Mark 2026-12-15: "5 ferals for now").</summary>
	public int PackSize { get; set; } = 5;
	/// <summary>Extra ferals for each connected player beyond the first (Mark 2026-12-15: "add 3 per additional player"; "go based on how many connected clients we have").</summary>
	public int PackPerExtraPlayer { get; set; } = 3;
	/// <summary>The pack spawns this far from the player.</summary>
	public float SpawnMinDistanceMeters { get; set; } = 25f;
	public float SpawnMaxDistanceMeters { get; set; } = 40f;
	/// <summary>Pack members stand within this of the pack's spawn point.</summary>
	public float PackSpreadMeters { get; set; } = 3f;
	/// <summary>The pack spawns outside this half-angle around where the player looks (behind and to the sides).</summary>
	public float ViewConeHalfDegrees { get; set; } = 60f;

	/// <summary>The raid ends when every feral is further than this from the player.</summary>
	public float GiveUpMeters { get; set; } = 120f;
	/// <summary>The raid ends after this long whatever happens.</summary>
	public float MaxRaidSeconds { get; set; } = 180f;

	/// <summary>The pack's mix: each feral picks a row by weight (same rows as a base raid's).</summary>
	public List<BaseRaidEnemyData> Enemies { get; set; } = new();
}
