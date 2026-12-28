using System.Collections.Generic;

namespace Survival;

public sealed class BuildPieceCost
{
	public string ResourceId { get; set; } = string.Empty;
	public int Amount { get; set; }
}

/// <summary>
/// One craftable part of a vehicle blueprint (<c>"vehicleParts"</c> on a vehicle piece). The hammer only lays
/// the blueprint down; each part is then paid for and built on its own by looking at it and pressing E
/// (<c>Vehicle.Construction.cs</c>).
/// </summary>
public sealed class VehiclePartData
{
	public string Id { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	/// <summary>Name of the prefab child that holds this part's renderers and colliders. Empty = the whole prefab.</summary>
	public string Object { get; set; } = string.Empty;
	/// <summary>
	/// The construction supports: must be built before any other part, taken away when the last part is
	/// built, and its materials are put on the ground beside the finished vehicle.
	/// </summary>
	public bool Scaffold { get; set; }
	public List<BuildPieceCost> Costs { get; set; } = new();
}

/// <summary>
/// What may be built on a vehicle's deck (<c>"deckBuildRules"</c> on a <see cref="Vehicle.BuildableDeck"/> vehicle's row; the
/// Barge, Mark 2026-12-28: "players should be able to build on this boat. They cannot build furnaces, refiners that kinda
/// stuff, just things to store and craft basic, not refine or smelt etc. so theres a reason to go home every now and then").
/// A piece is allowed when its id is in <see cref="AllowIds"/> or its tab is in <see cref="AllowTabs"/>, and its id is not in
/// <see cref="BlockIds"/>; vehicles never. A deck vehicle whose row has no rules takes anything (the hover platform).
/// </summary>
public sealed class DeckBuildRules
{
	public List<string> AllowTabs { get; set; } = new();
	public List<string> AllowIds { get; set; } = new();
	public List<string> BlockIds { get; set; } = new();
	/// <summary>The notice a refused piece shows the builder.</summary>
	public string BlockedNotice { get; set; } = string.Empty;

	public bool Allows( BuildPieceData piece )
	{
		if ( piece is null || piece.Vehicle )
			return false;
		if ( Contains( BlockIds, piece.Id ) )
			return false;
		return Contains( AllowIds, piece.Id ) || Contains( AllowTabs, piece.Tab );
	}

	static bool Contains( List<string> list, string value )
	{
		if ( list is null || string.IsNullOrWhiteSpace( value ) )
			return false;
		foreach ( var entry in list )
		{
			if ( string.Equals( entry?.Trim(), value, System.StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}
}

public sealed class BuildPieceData
{
	public string Id { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public string Icon { get; set; } = string.Empty;
	public string Prefab { get; set; } = string.Empty;
	public string FallbackColor { get; set; } = "0.55,0.52,0.48,1";
	/// <summary>Menu tool entry (repair) — no ghost prefab placement.</summary>
	public bool IsRepairTool { get; set; }
	/// <summary>Structural material id (see <see cref="BuildMaterialData"/>). Empty = exempt from structural integrity (furniture, stations).</summary>
	public string MaterialId { get; set; } = string.Empty;
	public bool AllowTerrainPlacement { get; set; } = true;
	/// <summary>May join a wire circuit (<c>"circuitEnabled": true</c>). The prefab must also carry a <see cref="CircuitNode"/> + its device.</summary>
	public bool CircuitEnabled { get; set; }
	/// <summary>
	/// Hammer-placed vehicle (<c>"vehicle": true</c>): the prefab is a networked <see cref="Rigidbody"/> with a
	/// <see cref="Vehicle"/> component, not a <see cref="BuildPiece"/> — no static box, no nav bake, no
	/// structural solve. Placement validity and the ghost still come from <see cref="BuildModuleDimensions.SizesMeters"/>.
	/// </summary>
	public bool Vehicle { get; set; }
	/// <summary>
	/// The parts a vehicle blueprint is built from, in menu order (<c>"vehicleParts"</c>). A vehicle with
	/// none is one part: the whole prefab, paid for with <see cref="Costs"/>.
	/// </summary>
	public List<VehiclePartData> VehicleParts { get; set; } = new();
	/// <summary>On a vehicle with a buildable deck: which pieces may stand on it (<c>"deckBuildRules"</c>). Null = any.</summary>
	public DeckBuildRules DeckBuildRules { get; set; }
	/// <summary>
	/// Build menu tab (<c>"tab"</c>): <c>building</c> (walls, floors, roofs, stairs, beams, doors), <c>crafting</c>
	/// (stations, machines, the beehive), <c>furniture</c> (chest, bed, campfire, traps, circuit parts) or
	/// <c>vehicles</c> (every vehicle: the hammer lays down its blueprint, the parts are built on it).
	/// The menu's All tab shows every tab; the repair tool shows on all of them.
	/// </summary>
	public string Tab { get; set; } = BuildMenuTabs.Building;
	/// <summary>Not offered in the build menu (<c>"hidden": true</c>): camp dressing the world stamps, never a hammer piece.</summary>
	public bool Hidden { get; set; }
	/// <summary>Placed only while in range of a built, roofed workbench (<c>"requiresWorkbench": true</c>; the hive box, Mark
	/// 2026-12-15: "craft the bee box while in range of the crafting bench"). <see cref="Workbench.IsPlayerNearUsableWorkbench"/>:
	/// the hammer's ghost goes red away from one, and the host refuses the placement.</summary>
	public bool RequiresWorkbench { get; set; }
	public BuildSnapRole AnchorSnapRole { get; set; } = BuildSnapRole.CornerNorthEast;
	public float HalfWidth { get; set; } = 30f;
	public float HalfHeight { get; set; } = 4f;
	public float HalfDepth { get; set; } = 30f;
	public List<BuildSnapPointData> SnapPoints { get; set; } = new();
	public List<BuildPieceCost> Costs { get; set; } = new();

	public Vector3 PlacementHalfExtents => new( HalfWidth, HalfHeight, HalfDepth );

	/// <summary>Participates in structural integrity (has a material).</summary>
	public bool IsStructural => !string.IsNullOrWhiteSpace( MaterialId );
}

/// <summary>The build menu's tab ids (<see cref="BuildPieceData.Tab"/>) in display order.</summary>
public static class BuildMenuTabs
{
	public const string All = "all";
	public const string Crafting = "crafting";
	public const string Building = "building";
	public const string Furniture = "furniture";
	public const string Vehicles = "vehicles";

	public static readonly (string Id, string Title)[] Order =
	[
		(All, "All"),
		(Crafting, "Crafting"),
		(Building, "Building"),
		(Furniture, "Furniture"),
		(Vehicles, "Vehicles"),
	];

	/// <summary>Does <paramref name="piece"/> belong on <paramref name="tab"/>? The repair tool is on every tab.</summary>
	public static bool Shows( BuildPieceData piece, string tab )
	{
		if ( piece is null || piece.Hidden )
			return false;
		if ( string.IsNullOrWhiteSpace( tab ) || tab == All || piece.IsRepairTool )
			return true;
		return string.Equals( piece.Tab, tab, System.StringComparison.OrdinalIgnoreCase );
	}
}
