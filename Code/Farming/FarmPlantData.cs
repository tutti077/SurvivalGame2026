using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Survival;

/// <summary>Growth form of a sown plant. Order matters — stages advance in declaration order.</summary>
public enum FarmPlantStage
{
	FreshlySown = 0,
	Seedling = 1,
	Juvenile = 2,
	Matured = 3,
	/// <summary>Left unharvested too long (single-harvest plants only): the crop is gone, harvesting yields seeds.</summary>
	Bolting = 4,
}

/// <summary>How a plant behaves once matured.</summary>
public enum FarmPlantKind
{
	/// <summary>Radish / daisy: one harvest removes the plant. Can bolt.</summary>
	Single = 0,
	/// <summary>Blueberry / raspberry: harvest leaves the bush standing and it regrows. Never bolts.</summary>
	Bush = 1,
	/// <summary>Elm / ash seed (<c>"type": "tree"</c>): grows like a single plant, then becomes a real tree (<see cref="FarmPlantData.GrowsIntoPrefabs"/>). Never harvested, never bolts.</summary>
	Tree = 2,
}

/// <summary>
/// The <c>"seed": { … }</c> block on a seed row in <c>data/resources.json</c>. A resource with this
/// block is sowable on tilled soil; the block describes the plant that grows from it. Seed rows
/// live in resources.json (same convention as fish) rather than in their own catalog file.
/// </summary>
public sealed class FarmPlantData
{
	public const int StageCount = 5;

	/// <summary>Name of the grown plant ("Radish"). Falls back to the seed row's display name.</summary>
	[JsonPropertyName( "plantName" )]
	public string PlantName { get; set; } = string.Empty;

	/// <summary><c>single</c> (one harvest, then gone), <c>bush</c> (harvest repeatedly, regrows) or <c>tree</c> (grows into one of <see cref="GrowsIntoPrefabs"/>).</summary>
	[JsonPropertyName( "type" )]
	public string Type { get; set; } = "single";

	/// <summary>Seconds from sowing to <see cref="FarmPlantStage.Matured"/>. The three transitions sit at 1/3, 2/3 and 3/3.</summary>
	[JsonPropertyName( "matureSeconds" )]
	public float MatureSeconds { get; set; } = 10f;

	/// <summary>Item a matured harvest gives.</summary>
	[JsonPropertyName( "harvestResourceId" )]
	public string HarvestResourceId { get; set; } = string.Empty;

	[JsonPropertyName( "harvestAmountLow" )]
	public int HarvestAmountLow { get; set; } = 1;

	[JsonPropertyName( "harvestAmountHigh" )]
	public int HarvestAmountHigh { get; set; } = 1;

	/// <summary>Bush only: seconds after a harvest until the bush is matured again. 0 = a third of <see cref="MatureSeconds"/>.</summary>
	[JsonPropertyName( "regrowSeconds" )]
	public float RegrowSeconds { get; set; }

	/// <summary>Single only: seconds a plant may sit matured before it bolts. 0 = never bolts.</summary>
	[JsonPropertyName( "boltAfterSeconds" )]
	public float BoltAfterSeconds { get; set; }

	/// <summary>Seeds handed back when a bolted plant is harvested.</summary>
	[JsonPropertyName( "boltSeedAmount" )]
	public int BoltSeedAmount { get; set; } = 1;

	/// <summary>Tint for the placeholder plant visual and the sow ghost, "r,g,b,a".</summary>
	[JsonPropertyName( "color" )]
	public string Color { get; set; } = "0.35,0.65,0.25,1";

	/// <summary>Placeholder height of the matured plant, in meters.</summary>
	[JsonPropertyName( "matureHeightMeters" )]
	public float MatureHeightMeters { get; set; } = 0.3f;

	/// <summary>
	/// Optional model per stage (FreshlySown, Seedling, Juvenile, Matured, Bolting). Empty / missing
	/// entries render the built-in placeholder for that stage. Slot for the real low-poly plant models.
	/// </summary>
	[JsonPropertyName( "stageModels" )]
	public List<string> StageModels { get; set; } = new();

	/// <summary>
	/// Tree seeds (Mark 2026-12-23: "Can you check that the cultivator lists the trees as a plantable object"): prefabs the
	/// plant becomes on the host the moment it reaches <see cref="FarmPlantStage.Matured"/> - the Clover Hills elm / ash prefabs
	/// the world scatters, so a grown tree chops, fells and drops like a wild one. One is picked by the plant's position, so a
	/// reload or a peer picks the same one. Empty = an ordinary crop.
	/// </summary>
	[JsonPropertyName( "growsIntoPrefabs" )]
	public List<string> GrowsIntoPrefabs { get; set; } = new();

	public FarmPlantKind Kind =>
		string.Equals( Type, "bush", StringComparison.OrdinalIgnoreCase ) ? FarmPlantKind.Bush
		: string.Equals( Type, "tree", StringComparison.OrdinalIgnoreCase ) || GrowsIntoTree ? FarmPlantKind.Tree
		: FarmPlantKind.Single;

	public bool IsBush => Kind == FarmPlantKind.Bush;

	/// <summary>Matures into a tree prefab instead of a crop to pick.</summary>
	public bool GrowsIntoTree => GrowsIntoPrefabs is { Count: > 0 };

	public bool CanBolt => Kind == FarmPlantKind.Single && BoltAfterSeconds > 0f;

	/// <summary>The tree prefab for a plant whose position hashes to <paramref name="hash"/>; empty when none is listed.</summary>
	public string PickTreePrefab( int hash )
	{
		if ( !GrowsIntoTree )
			return string.Empty;

		var index = (int)((uint)hash % (uint)GrowsIntoPrefabs.Count);
		return GrowsIntoPrefabs[index] ?? string.Empty;
	}

	public float EffectiveRegrowSeconds => RegrowSeconds > 0f ? RegrowSeconds : Math.Max( 0.1f, MatureSeconds ) / 3f;

	public string GetStageModel( FarmPlantStage stage )
	{
		var index = (int)stage;
		if ( StageModels is null || index < 0 || index >= StageModels.Count )
			return string.Empty;

		return StageModels[index] ?? string.Empty;
	}

	/// <summary>Stage reached after <paramref name="elapsedSeconds"/> of growth since sowing (or since a bush regrow reset).</summary>
	public FarmPlantStage StageAt( double elapsedSeconds )
	{
		var total = Math.Max( 0.1f, MatureSeconds );
		if ( CanBolt && elapsedSeconds >= total + BoltAfterSeconds )
			return FarmPlantStage.Bolting;

		var fraction = elapsedSeconds / total;
		if ( fraction >= 1.0 )
			return FarmPlantStage.Matured;
		if ( fraction >= 2.0 / 3.0 )
			return FarmPlantStage.Juvenile;
		if ( fraction >= 1.0 / 3.0 )
			return FarmPlantStage.Seedling;
		return FarmPlantStage.FreshlySown;
	}
}
