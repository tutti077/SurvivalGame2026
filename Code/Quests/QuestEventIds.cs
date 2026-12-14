namespace Survival;

/// <summary>
/// Event ids that quest objectives listen for (<c>data/quests.json</c> → <c>objectives[].event</c>).
/// Emitters call <see cref="PlayerQuests.HostReport"/> (host-validated actions) or
/// <see cref="PlayerQuests.OwnerReport"/> (owner-local actions) on the acting pawn; both return at once unless an active
/// quest listens for the event (<see cref="PlayerQuests.Wants"/>), and an emitter with work of its own to do first asks
/// <see cref="PlayerQuests.Wants"/> before it.
/// </summary>
public static class QuestEventIds
{
	/// <summary>Match = resource id, amount = stack added. <see cref="PlayerInventory.ResourcePickedUp"/>.</summary>
	public const string ResourceCollected = "resource_collected";

	/// <summary>Any edible resource added to inventory (<see cref="FoodCatalog.IsEdible"/>).</summary>
	public const string FoodCollected = "food_collected";

	/// <summary>Match = recipe id, amount = output count. <see cref="PlayerCrafting.HostTryCraft"/>.</summary>
	public const string ItemCrafted = "item_crafted";

	/// <summary>
	/// This pawn's axe turned a log into raw resources: a felled elm's log piece breaking into wood, a clover crown landing
	/// as wood (credited to whoever felled it), or a tree too small to fell breaking. Felling alone does not count.
	/// </summary>
	public const string LogChopped = "log_chopped";

	/// <summary>Host accepted a grapple attach.</summary>
	public const string GrappleAttached = "grapple_attached";

	/// <summary>Match = build piece id. Non-blueprint placement that actually stood.</summary>
	public const string PieceBuilt = "piece_built";

	/// <summary>Match = species / enemy kind id (lower-case: "fox", "whitetail", "scav", …).</summary>
	public const string EntityKilled = "entity_killed";

	/// <summary>Match = augment resource id. Any socket install.</summary>
	public const string AugmentInstalled = "augment_installed";

	/// <summary>Owner deployed the wingsuit.</summary>
	public const string WingsuitDeployed = "wingsuit_deployed";

	/// <summary>Match = <see cref="TerrainPreviewBiomeId"/> name. Owner samples the biome once a second, only while a quest waits on this.</summary>
	public const string BiomeEntered = "biome_entered";

	/// <summary>Owner-local: worn pieces of one armor set reached <see cref="PlayerEquipment.ArmorSetPieceThreshold"/> (match = set id).</summary>
	public const string ArmorSetEquipped = "armor_set_equipped";

	/// <summary>The pawn stepped out of its stasis pod (<see cref="StasisPod"/>).</summary>
	public const string PodExited = "pod_exited";

	/// <summary>Owner-local: a marker was placed on the map page (match = marker icon).</summary>
	public const string MapMarkerPlaced = "map_marker_placed";

	/// <summary>Host: the pawn slept in a bed (<see cref="PlayerMovement"/> bed partial).</summary>
	public const string SleptInBed = "slept_in_bed";
}
