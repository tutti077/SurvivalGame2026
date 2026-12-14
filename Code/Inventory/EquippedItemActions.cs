using System;

namespace Survival;

/// <summary>Input / behavior flags for the item in the active hotbar slot.</summary>
[Flags]
public enum EquippedItemActions
{
	None = 0,
	PrimaryMelee = 1 << 0,
	Block = 1 << 1,
	BuildHammer = 1 << 2,
	Grapple = 1 << 3,
	Wingsuit = 1 << 4,
	/// <summary>Hold-to-charge ranged fire (bow). Does not enable melee teardrop / sword paths.</summary>
	PrimaryRanged = 1 << 5,
	/// <summary>Fishing rod cast / minigame (<see cref="PlayerFishing"/>). No melee or ranged paths.</summary>
	Fish = 1 << 6,
	/// <summary>Hoe: till dirt into farm soil (<see cref="ToolHoe"/>). No melee or ranged paths.</summary>
	Till = 1 << 7,
	/// <summary>Wire stripper: link circuit-enabled objects (<see cref="ToolWireStripper"/>). No melee or ranged paths.</summary>
	Wire = 1 << 8,
	/// <summary>Pickaxe: chip discs off the voxel ground (<see cref="ToolPickaxe"/>). No melee or ranged paths.</summary>
	Mine = 1 << 9,
	/// <summary>Bola: hold the block button to wind up, release to throw (<c>PlayerCombat.Bola.cs</c>). No melee or ranged paths.</summary>
	Bola = 1 << 10,
	/// <summary>Cultivator: sow seeds picked from its menu straight from the bag (<see cref="ToolCultivator"/>). No melee or ranged paths.</summary>
	Sow = 1 << 11,
}
