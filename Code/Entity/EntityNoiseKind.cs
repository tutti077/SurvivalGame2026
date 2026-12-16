namespace Survival;

/// <summary>
/// Player-made noises that can alert entities. Animals hear each kind out to its distance in <c>data/action_noise.json</c>
/// (<see cref="ActionNoiseCatalog"/>); ferals and ascended use their perception JSON ranges, hear walk/sneak steps only
/// through this bus (a <see cref="Swim"/> counts as a walk step), and ignore the kinds after <see cref="Swim"/> (they already
/// hear the swing behind a chop, and sprint through their own polling).
/// </summary>
public enum EntityNoiseKind : byte
{
	Run = 0,
	/// <summary>A tree felled, split or broken up (and hand-harvesting a tree node).</summary>
	ChopTree = 1,
	Swing = 2,
	Footstep = 3,
	SneakFootstep = 4,
	/// <summary>Moving while swimming (fish notice it within 3 m).</summary>
	Swim = 5,
	/// <summary>Touching down from a jump or fall.</summary>
	Land = 6,
	/// <summary>An arrow loosed.</summary>
	Bow = 7,
	/// <summary>A recipe crafted.</summary>
	Craft = 8,
	/// <summary>An axe hit on a tree that leaves it standing.</summary>
	Chop = 9,
	/// <summary>A pickaxe hit on a rock.</summary>
	Mine = 10,
	/// <summary>A build piece placed, built from a blueprint or torn down.</summary>
	Build = 11,
	/// <summary>A running vehicle engine (the skiff's), every half second.</summary>
	VehicleEngine = 12,
}
