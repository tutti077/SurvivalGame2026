using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Survival;

/// <summary>Where a held light sits on the pawn.</summary>
public enum HeldLightAnchor : byte
{
	/// <summary>Vertical stick in the right hand, light at the top (torch).</summary>
	TorchTip = 0,
	/// <summary>Hanging below the relaxed right hand at hip height (lantern).</summary>
	LanternHang = 1,
}

/// <summary>The <c>heldLight</c> block of an equipment profile.</summary>
public sealed class HeldLightData
{
	/// <summary><c>torchTip</c> or <c>lanternHang</c>.</summary>
	[JsonPropertyName( "anchor" )]
	public string Anchor { get; set; } = "torchTip";

	/// <summary>Point light reach in meters (converted once at the read site).</summary>
	[JsonPropertyName( "radiusMeters" )]
	public float RadiusMeters { get; set; } = 6f;

	/// <summary>Light colour as <c>r,g,b[,a]</c> in 0-1.</summary>
	[JsonPropertyName( "color" )]
	public string Color { get; set; } = "1,0.75,0.4,1";

	/// <summary>Multiplies the light colour (1 = the colour as written; 2 = twice as bright). Reach is <see cref="RadiusMeters"/>.</summary>
	[JsonPropertyName( "brightness" )]
	public float Brightness { get; set; } = 1f;

	public HeldLightAnchor ResolveAnchor() =>
		string.Equals( Anchor?.Trim(), "lanternHang", System.StringComparison.OrdinalIgnoreCase )
			? HeldLightAnchor.LanternHang
			: HeldLightAnchor.TorchTip;

	public Color ResolveColor() => BuildPieceCatalog.ParseFallbackColor( Color );

	/// <summary>What the point light is set to: colour x brightness (HDR above 1 is fine for a light).</summary>
	public Color ResolveLightColor()
	{
		var c = ResolveColor();
		var b = System.MathF.Max( 0.05f, Brightness );
		return new Color( c.r * b, c.g * b, c.b * b, 1f );
	}
}

public sealed class EquipmentStatModifiersData
{
	public float Armor { get; set; }
	public float Damage { get; set; }
	public float Speed { get; set; }
}

/// <summary>One equippable item row from <c>data/equipment_profiles.json</c>.</summary>
public sealed class EquipmentProfileData
{
	[JsonPropertyName( "resourceId" )]
	public string ResourceId { get; set; } = string.Empty;

	public string DisplayName { get; set; } = string.Empty;

	public string Slot { get; set; } = string.Empty;

	public List<string> AllowedSlots { get; set; } = new();

	public List<string> Actions { get; set; } = new();

	public bool TwoHanded { get; set; }

	/// <summary>
	/// Melee timing class from <c>data/melee_weapon_classes.json</c> (oneHanded / twoHanded / spear / dagger).
	/// Empty on a PrimaryMelee item falls back to <see cref="MeleeWeaponClassCatalog.DefaultClassId"/>.
	/// </summary>
	[JsonPropertyName( "weaponClass" )]
	public string WeaponClass { get; set; } = string.Empty;

	/// <summary>
	/// What the cursor's up side swings with this weapon: empty = the overhead, <c>stab</c> = a straight thrust
	/// (<see cref="MeleeAttackTypes.Stab"/>) - spears, daggers and fist weapons (Mark 2026-12-02: weapon types "with
	/// special attack patterns"). Left and right stay side cuts.
	/// </summary>
	[JsonPropertyName( "upAttack" )]
	public string UpAttack { get; set; } = string.Empty;

	/// <summary>
	/// Where the left hand holds this weapon, in metres up the handle from the butt (PlayerAnimation.TwoHandGrip.cs).
	/// 0 = not set: a <c>twoHanded</c> weapon is held right under the right fist, any other weapon in one hand.
	/// </summary>
	/// <summary>A weapon worn on both hands (Hand Wraps): the model shown on the left fist. Such a weapon is not a two-hand grip on one handle.</summary>
	[JsonPropertyName( "offHandHeldModel" )]
	public string OffHandHeldModel { get; set; }

	[JsonPropertyName( "leftGripMeters" )]
	public float LeftGripMeters { get; set; }

	/// <summary>Optional per-weapon melee timing overrides — only fields present in JSON replace the class value.</summary>
	[JsonPropertyName( "meleeOverrides" )]
	public MeleeTimingOverridesData MeleeOverrides { get; set; }

	[JsonPropertyName( "hotbarEquipable" )]
	public bool HotbarEquipable { get; set; } = true;

	public EquipmentStatModifiersData StatModifiers { get; set; } = new();

	/// <summary>Carry weight of the item (0.1 steps); wins over the resources.json row. Unset (negative) = <see cref="InventoryWeight.DefaultGearWeight"/> (5).</summary>
	[JsonPropertyName( "weight" )]
	public float Weight { get; set; } = -1f;

	/// <summary>Weight band for worn pieces: <c>light</c> / <c>medium</c> / <c>heavy</c>. Empty = weightless (no run-speed cost).</summary>
	[JsonPropertyName( "armorWeight" )]
	public string ArmorWeight { get; set; } = string.Empty;

	/// <summary>Set id shared by every piece of one armor set (e.g. <c>leather</c>). Empty = not part of a set.</summary>
	[JsonPropertyName( "armorSet" )]
	public string ArmorSet { get; set; } = string.Empty;

	/// <summary>Citizen clothing resource dressed onto the pawn while this piece is worn (any paperdoll slot). Empty = no visual.</summary>
	[JsonPropertyName( "clothing" )]
	public string Clothing { get; set; } = string.Empty;

	/// <summary>The same piece on the player model (the project's own body): a skinned model on that body's
	/// skeleton, bone-merged onto it while the piece is worn (models/player/leather_armor/). Empty = nothing drawn there.</summary>
	[JsonPropertyName( "ownBodyModel" )]
	public string OwnBodyModel { get; set; } = string.Empty;

	/// <summary>
	/// A worn piece that is a plain model on the head instead of citizen clothing (the headdress): the model path.
	/// Its attachments (<see cref="ItemAttachmentCatalog"/>) are drawn on it. Empty = no head model.
	/// Placed by <c>PlayerAnimation.WornModels.cs</c>.
	/// </summary>
	[JsonPropertyName( "wornModel" )]
	public string WornModel { get; set; } = string.Empty;

	/// <summary>Where the <see cref="WornModel"/>'s origin sits above (+) or below (-) the head bone, meters.</summary>
	[JsonPropertyName( "wornHeightMeters" )]
	public float WornHeightMeters { get; set; }

	/// <summary>Yaw of the <see cref="WornModel"/> against the body's facing, degrees (turns its front to the pawn's front).</summary>
	[JsonPropertyName( "wornYawDegrees" )]
	public float WornYawDegrees { get; set; }

	/// <summary>
	/// Ammo family this weapon accepts (e.g. <c>bow</c>). Empty = not a ranged ammo weapon.
	/// Must match ammo item <c>ammoType</c> from crafting recipes.
	/// </summary>
	[JsonPropertyName( "ammoType" )]
	public string AmmoType { get; set; } = string.Empty;

	public string ToolPrefab { get; set; } = string.Empty;

	/// <summary>Light source carried in the main hand (torch / lantern). Null = no held light. Read by <c>PlayerAnimation.HeldLight.cs</c>.</summary>
	[JsonPropertyName( "heldLight" )]
	public HeldLightData HeldLight { get; set; }

	/// <summary>
	/// Model shown in the hands instead of the dev-box sword while this melee item is equipped
	/// (e.g. <c>models/weapons/axe_reforged.vmdl</c>). Empty = the box sword. Built per peer by
	/// <c>PlayerAnimation.EnsureMeleeDemoStick</c>; the model's own import scale sets its size and
	/// <see cref="HeldModelFit"/> works out handle / head / edge from the mesh - no angles to tune.
	/// </summary>
	[JsonPropertyName( "heldModel" )]
	public string HeldModel { get; set; } = string.Empty;

	/// <summary>
	/// True when the held model's cutting edge is on the side <see cref="HeldModelFit"/> would not pick from the mesh: it takes
	/// the side of the head that reaches furthest from the handle, which on a blade that sweeps back (the bone sword) is the
	/// back of the blade. Read once per model through <c>EquipmentCatalog.HeldEdgeFlipped</c>.
	/// </summary>
	[JsonPropertyName( "heldEdgeFlip" )]
	public bool HeldEdgeFlip { get; set; }

	/// <summary>
	/// Length of the part that deals damage, measured back from the tip, meters (0 = the class default: the blade from
	/// <c>PlayerCombat.MeleeBladeHeelFraction</c> up). A spear hits with its head only, never the shaft (Mark 2026-12-03:
	/// "should only be the metal part of the spear"). Read by <c>MeleeAttackPath.BladeFromFist</c>.
	/// </summary>
	[JsonPropertyName( "strikeHeadMeters" )]
	public float StrikeHeadMeters { get; set; }

	/// <summary>Cultivator (<c>Sow</c> action): seeds one click plants, in a line centred on the aim point (Mark 2026-11-30: scrap 1, iron 3).</summary>
	[JsonPropertyName( "sowCount" )]
	public int SowCount { get; set; } = 1;

	/// <summary>Cultivator: gap between neighbouring seeds of one click, designer meters (converted once in <c>FarmingRules.SowPattern</c>).</summary>
	[JsonPropertyName( "sowSpacingMeters" )]
	public float SowSpacingMeters { get; set; } = 0.5f;

	/// <summary>Harvest tool category for world nodes (e.g. <c>Axe</c>). Empty = not a harvest tool.</summary>
	[JsonPropertyName( "harvestToolType" )]
	public string HarvestToolType { get; set; } = string.Empty;

	/// <summary>Total durability uses before the item breaks. 0 = item never wears.</summary>
	[JsonPropertyName( "durabilityMax" )]
	public int DurabilityMax { get; set; }

	/// <summary>
	/// Passive drain: one durability tick per this many seconds while equipped in MainHand
	/// (torch/lantern). 0 = no passive drain; weapon hits still cost 1 tick each.
	/// </summary>
	[JsonPropertyName( "durabilityDrainSecondsEquipped" )]
	public float DurabilityDrainSecondsEquipped { get; set; }

	/// <summary>Minimum tool tier for harvest nodes that require one.</summary>
	[JsonPropertyName( "harvestToolTier" )]
	public int HarvestToolTier { get; set; }

	public int InventorySlotBonus { get; set; }

	/// <summary>Max grapple ray / attach range in meters (converted at runtime).</summary>
	public float GrappleMaxRangeMeters { get; set; } = 60f;

	/// <summary>
	/// How long the rope may be paid out with Q, in meters. Its own value rather than a copy of
	/// <see cref="GrappleMaxRangeMeters"/>, so a short hook shot can still be let out into a long
	/// swing. Zero falls back to the attach range.
	/// </summary>
	public float GrappleHardMaxLengthMeters { get; set; } = 60f;

	/// <summary>E/Q winch rate (meters/sec). Same speed both ways, taut or slack.</summary>
	public float GrappleRetractMetersPerSecond { get; set; } = 8f;

	public float GrappleAttachStaminaCost { get; set; }

	/// <summary>Stamina drained per second while attached and airborne.</summary>
	public float GrappleAirborneStaminaPerSecond { get; set; } = 3f;

	/// <summary>
	/// Share of the swing speed lost per second on a taut rope with no movement / winch input (Mark 2026-12-28: "Grapple
	/// hook spinning forever, add some momentum loss with lack of input."). Negative = keep the pawn's own
	/// <see cref="PlayerMovement.SwingNoInputLossPerSecond"/>.
	/// </summary>
	public float GrappleNoInputSwingLossPerSecond { get; set; } = -1f;
}
