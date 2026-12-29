using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Survival;

/// <summary>
/// Which gameplay hook an augment drives. Only abilities listed here have code behind them;
/// every other augment in the catalog is data-only (<see cref="AugmentDefinition.Implemented"/> = false).
/// </summary>
public enum AugmentAbility
{
	None = 0,
	/// <summary>
	/// Passive (Legs / Calves): every jump rises EffectScale × as high (Mark 2026-12-23 AugmentProg: "jump height increased
	/// 50%"). Was a grounded trigger launch until then; the value stays so saved augments keep their number.
	/// </summary>
	SpringLegs = 1,
	// 2 was LateralDash — retired; the value stays unused so saved augments keep their numbers.
	/// <summary>Passive: one mid-air hop per flight (Jump key).</summary>
	DoubleJump = 3,
	/// <summary>Passive: sneaking costs no stamina.</summary>
	SneakyFeet = 4,
	/// <summary>Trigger: brief slide while sprinting that refunds EffectScale stamina.</summary>
	RecoverySlide = 5,
	/// <summary>Passive: sprint held while winching = EffectScale × winch rate.</summary>
	GrappleDrive = 6,
	/// <summary>Passive: the first hit per cooldown does not drop the grapple.</summary>
	DeathGrip = 7,
	/// <summary>Passive: trap holds last half as long.</summary>
	HeatBreaker = 8,
	/// <summary>Passive: EffectChance to ignore a whole hit, once per cooldown.</summary>
	ArmorPlating = 9,
	/// <summary>Passive: a perfect parry boosts stamina regen × EffectScale for EffectSeconds.</summary>
	ParryRecharge = 10,
	/// <summary>Trigger: pins every enemy within EffectRadiusMeters for EffectSeconds.</summary>
	SonicBurst = 11,
	/// <summary>Trigger: every enemy within EffectRadiusMeters targets you.</summary>
	WarCry = 12,
	/// <summary>Wheel toggle: cold blue world, creatures as heat signatures (the shared eye filter, <see cref="EyeVision"/>).</summary>
	ThermalEye = 13,
	/// <summary>Wheel toggle (ranged weapon out): tag up to EffectScale enemies by looking, then a guaranteed volley on every tag.</summary>
	Deadshot = 14,
	/// <summary>Trigger one-shot: two eye beams to the crosshair for EffectSeconds, EffectScale damage every 0.2 s.</summary>
	LaserEyes = 15,
	/// <summary>Passive: stare at a robot / ascended entity for EffectSeconds to pin it for EffectScale seconds, once per cooldown.</summary>
	MedusaEye = 16,
	/// <summary>
	/// Trigger one-shot, airborne with a melee weapon: momentum cancelled, dive straight down at EffectScale m/s with the
	/// overhead held; landing hits everyone within EffectRadiusMeters in front (and under the feet) with a heavy overhead.
	/// Cancelled after EffectSeconds in the air.
	/// </summary>
	DownwardStrike = 17,
	/// <summary>
	/// Trigger one-shot, grounded with a bow and ammo: a backflipping leap up and back to EffectScale × the jump's height, a
	/// full-draw shot along the aim EffectSeconds after the press, then the flip lands in a crouch and stands.
	/// </summary>
	AcrobaticShot = 18,
	/// <summary>
	/// Trigger one-shot: the hands are emptied and a blade drives out of each forearm for EffectSeconds - every swing is a
	/// stab, held attack = a flurry of jabs, no heavy (melee class <c>wristBlade</c>). Picking a hotbar slot retracts early.
	/// </summary>
	WristBlade = 19,
	/// <summary>Passive (Feet / Heel): fall damage × EffectScale (Mark 2026-12-23: "50% less damage taken from falls").</summary>
	ImpactHeels = 20,
	/// <summary>Passive (Feet / Ankle): sprint speed × EffectScale (Mark 2026-12-23: "sprint speed 10% faster").</summary>
	Quickstep = 21,
	/// <summary>
	/// Passive (Legs / Quads): every stamina cost the player spends × EffectScale, flat costs and per-second drains alike,
	/// rounded to <see cref="PlayerVitals.EnduranceAssistRoundTo"/> (Mark 2026-12-23: "stamina consumption reduced 10% (that
	/// should work for flat cost and per second, rounded)").
	/// </summary>
	EnduranceAssist = 22,
	/// <summary>
	/// Trigger one-shot (Arm / Shoulders, "Charge!"): charge forward at EffectScale m/s for EffectSeconds, knocking over
	/// every creature of trap size Small (the "medium size or smaller" band) it runs into; a charge that meets nothing roots
	/// the player for <see cref="PlayerMovement.ChargeMissRootSeconds"/> (Mark 2026-12-23: "If the player misses the charge
	/// then theyre stuck stationary for 2s"). <c>PlayerMovement.Charge.cs</c> / <c>PlayerAugments.Charge.cs</c>.
	/// </summary>
	ShoulderCharge = 23,
	/// <summary>Passive (Arm / Upper): the bow's full draw time × EffectScale (Mark 2026-12-23: "make bow draw 10% faster").</summary>
	QuickDraw = 24,

	// ── AugmentsList combat augments (Mark 2026-12-28: "creating all the augments on my augment page ... the attack methods
	// etc."). Host effects in PlayerAugments.Abilities.cs (shared toolkit), .CyberAttacks.cs and .Launchers.cs. ──

	/// <summary>Trigger (Hand / Fingers): a black hole at the crosshair for EffectSeconds pulls, stuns and hurts everything within EffectRadiusMeters.</summary>
	GravityWell = 25,
	/// <summary>Trigger (Torso / Chest): Count lightning strikes land at random within EffectRadiusMeters of you over EffectSeconds.</summary>
	LightningStorm = 26,
	/// <summary>Trigger (Arm / Forearms): a curved flat blast in front, RangeMeters deep, damaging and stunning for EffectSeconds.</summary>
	ArcSweep = 27,
	/// <summary>Trigger (Head / Jaw): a cone of breath RangeMeters long, Damage plus the StatusEffect (fire by default).</summary>
	JawBurst = 28,
	/// <summary>Trigger (Torso / Abs): knocks every small / medium creature within RangeMeters in front onto its back.</summary>
	BowSweep = 29,
	/// <summary>Trigger (Arm / Upper): Count blocked hits charge it; then a wide stun of EffectRadiusMeters for EffectSeconds.</summary>
	KineticBlast = 30,
	/// <summary>Trigger (Hand / Front): a fast palm shot, small splash.</summary>
	PalmBlaster = 31,
	/// <summary>Trigger (Hand / Back): a dart that poisons (StatusEffect) for EffectSeconds.</summary>
	VenomDart = 32,
	/// <summary>Trigger (Arm / Forearms): one heavy spike that knocks the target back and stuns it for EffectSeconds.</summary>
	SpikeLauncher = 33,
	/// <summary>Trigger (Hand / Front): a fan of Count small darts.</summary>
	Flechette = 34,
	/// <summary>Trigger (Leg / Kneecaps): two heat-seeking missiles at the nearest enemy you face.</summary>
	KneeMissiles = 35,
	/// <summary>Trigger (Arm / Shoulders): a rack of Count rockets at the crosshair.</summary>
	ShoulderRockets = 36,
	/// <summary>Trigger (Feet / Toes): a flash shot at the crosshair; enemies within EffectRadiusMeters are blind for EffectSeconds.</summary>
	FlashBurst = 37,
	/// <summary>Wheel (Legs / Calves): a smoke cloud of EffectRadiusMeters for EffectSeconds; players inside are hidden from enemies.</summary>
	SmokeVent = 38,
	/// <summary>Wheel (Head / Cranium): nearly invisible for EffectSeconds; an attack, a loud noise or another augment ends it.</summary>
	Cloak = 39,
	/// <summary>Trigger (Head / Cranium): the robot or augmented feral under the crosshair fights for you for EffectSeconds.</summary>
	Hackd = 40,
	/// <summary>Wheel (Head / Eye): the robot / augmented feral you look at loses its specials, a player its augments, for EffectSeconds.</summary>
	NullGaze = 41,
	/// <summary>Wheel (Hand / Front): for EffectSeconds, bumping into a hurt player heals them Damage, StrataPerUse a heal.</summary>
	HealingTouch = 42,
	/// <summary>Passive (Hand / Fingers): standing against a hurt player heals them Damage every few seconds, StrataPerUse a heal.</summary>
	HealingFingers = 43,
	/// <summary>Trigger (Torso / Back): a drone over the teammate you aim at (else you) heals Damage a second for EffectSeconds.</summary>
	RepairDrone = 44,
	/// <summary>Trigger (Torso / Back): a dome of EffectRadiusMeters for EffectSeconds; blows from outside on players inside are soaked (Damage = its health).</summary>
	ArcShield = 45,
	/// <summary>Wheel (Legs / Calves): a wall in front, rising over 2 s, Damage health, gone after EffectSeconds.</summary>
	Bastion = 46,
	/// <summary>Wheel (Torso / Back): a one-hit box; players within EffectRadiusMeters recharge strata × EffectScale, for EffectSeconds.</summary>
	StrataGenerator = 47,
	/// <summary>Wheel (Arm / Shoulders): an orbiting turret shoots enemies within RangeMeters for EffectSeconds, until you move.</summary>
	CoverFire = 48,
	/// <summary>Wheel (Legs / Calves): sprint × EffectScale for EffectSeconds, and so do teammates in the lane 10 m behind you.</summary>
	SlipStream = 49,
	/// <summary>Wheel (Legs / Ankle): first press puts a disc down (riding a vehicle it stands on), the next brings you back to it.</summary>
	Recall = 50,
	/// <summary>Wheel toggle (Head / Eye): name, kind and health of what is under the crosshair; StrataPerSecond while on.</summary>
	Holodex = 51,
	/// <summary>Trigger (Arm / Shoulders): a ram at SpeedMeters for up to EffectSeconds, steering dulled; the first body met takes Damage and a stun.</summary>
	RamSkull = 52,
	/// <summary>Trigger (Arm / Forearms): a high leap with an uppercut that knocks what is in front upward.</summary>
	UpwardSlash = 53,
	/// <summary>Trigger (Torso / Back): thrust up and forward, striking everything passed on the way.</summary>
	Jetblade = 54,
	/// <summary>Trigger (Leg / Quads), sprinting only: a flying kick RangeMeters along the aim; a miss knocks you down.</summary>
	FlyingSquirrel = 55,
	/// <summary>Trigger (Hand / Front): reel in the creature or player under the crosshair, then hit it for Damage.</summary>
	ReelStrike = 56,
	/// <summary>Trigger (Arm / Upper): grab a small / medium creature in front for EffectSeconds; a click throws it along the aim.</summary>
	ChokeHold = 57,
	/// <summary>Trigger (Feet / Ankle): after a short wind-up, a fast straight bola that snares for EffectSeconds.</summary>
	Leglock = 58,
	/// <summary>Trigger (Arm / Shoulders): the first press shows the mortar's arc and blast zone, a click fires it.</summary>
	ArmCannon = 59,
	/// <summary>Passive (Leg / Kneecaps): a landing faster than SpeedMeters sends out a shockwave of EffectRadiusMeters; StrataPerUse each.</summary>
	ImpactLanding = 60,

	// ── AugmentsList movement and bow passives (PlayerMovement.AugmentPassives.cs, PlayerAugments.Passives.cs). ──

	/// <summary>Passive (Feet / Toes): swim speed × EffectScale; StrataPerSecond while swimming.</summary>
	SwimFins = 61,
	/// <summary>Trigger (Arm / Forearm): for EffectSeconds every bow shot hits EffectScale × as hard.</summary>
	PowerDraw = 62,
	/// <summary>Passive (Head / Cranium): while the bow draws, the arrow's first RangeMeters of flight are drawn.</summary>
	TrajectoryGuide = 63,
	/// <summary>Passive (Hand / Fingers): ground up to 80° is walkable and nothing slides you off it.</summary>
	ClimbingClaws = 64,
	/// <summary>Passive (Hand / Front): ledge grabs reach EffectScale × higher and further and pull up EffectScale × faster.</summary>
	LedgeGrip = 65,
	/// <summary>Passive (Feet / Toes): in the air against a wall with Sneak held, stick there for EffectSeconds; StrataPerUse a latch.</summary>
	PerchGrip = 66,
	/// <summary>Trigger (Head / Cranium): Count replicas of you that run and poof on any hit (<see cref="AugmentDecoy"/>).</summary>
	HouseOfMirrors = 67,
	/// <summary>Trigger (Hand / Fingers): a dart with little drop; a downed player it strikes gets up (the downed state's revive),
	/// any other hurt player is healed Damage.</summary>
	RevivalDart = 68,
	/// <summary>
	/// Passive (Torso / Back, the row carries <c>carry</c>): pick up a downed teammate in EffectSeconds instead of the downed
	/// tuning's hold, carry them at EffectScale of the walk speed and reel the grapple in at EffectScale while carrying.
	/// </summary>
	Gurney = 69,
}

/// <summary>
/// Where an External augment's mechanical part is worn on the body (Mark 2026-12-23: "All the augments in the first 3
/// biomes will be mechanical external upgrades, so like the reduced fall damage one would have a kinda brace on the heel").
/// <c>PlayerAnimation.AugmentGear.cs</c> places the part on both sides of the drawn body every frame.
/// </summary>
public enum AugmentGearMount
{
	None = 0,
	/// <summary>Frame at the ankle joint, up along the shin, forward along the foot.</summary>
	Heel = 1,
	/// <summary>Same frame as <see cref="Heel"/> (the ankle joint).</summary>
	Ankle = 2,
	/// <summary>Frame at the ankle joint, up along the shin to the knee.</summary>
	Calf = 3,
	/// <summary>Frame at the knee, up along the thigh to the hip.</summary>
	Quad = 4,
	/// <summary>Frame at the shoulder joint, up from the elbow through the shoulder.</summary>
	Shoulder = 5,
	/// <summary>Frame at the elbow, up along the upper arm to the shoulder.</summary>
	UpperArm = 6,
}

/// <summary>How the player turns an augment on.</summary>
public enum AugmentActivation
{
	/// <summary>Always on while installed and paid for.</summary>
	Passive = 0,
	/// <summary>Assigned to one of the six key binds (1–6) on the Augments page.</summary>
	Trigger = 1,
	/// <summary>Picked from the F radial wheel.</summary>
	Wheel = 2,
}

/// <summary>What a trigger / wheel activation does.</summary>
public enum AugmentMode
{
	/// <summary>Fires once, then the cooldown runs.</summary>
	OneShot = 0,
	/// <summary>Turns on and stays on (draining its battery if it has one) until picked again or empty.</summary>
	Toggle = 1,
}

/// <summary>
/// What an augment is for the strata charge (Mark 2026-12-23: "stupid silly augments only cost a little bit so you can cast
/// them over and over. Utility augments should cost like medium amount, just a set price to turn it on. The triggered ones
/// are what eat a lot"). Empty <c>kind</c> in the JSON = from the activation (<see cref="AugmentDefinition.ResolvedKind"/>).
/// </summary>
public enum AugmentKind
{
	/// <summary>Always on while paid for; costs no strata.</summary>
	Passive = 0,
	/// <summary>Cheap, spammable novelty augment (<see cref="StrataTuning.SillyCost"/>).</summary>
	Silly = 1,
	/// <summary>Toggle / wheel utility: a set price to switch on (<see cref="StrataTuning.UtilityCost"/>), nothing to switch off.</summary>
	Utility = 2,
	/// <summary>Big trigger one-shot (<see cref="StrataTuning.TriggeredCost"/>), Charge! and the like.</summary>
	Triggered = 3,
	/// <summary>The Strata Battery: the power source every other augment needs. Has no body socket of its own.</summary>
	Power = 4,
}

/// <summary>
/// The strata charge (<c>"strata"</c> block of augment_definitions.json; <c>PlayerAugments.Strata.cs</c>). The bar exists only
/// once a Strata Battery is installed.
/// </summary>
public sealed class StrataTuning
{
	[JsonPropertyName( "batteryId" )]
	public string BatteryId { get; set; } = "augment_strata_battery";

	[JsonPropertyName( "maxCharge" )]
	public float MaxCharge { get; set; } = 100f;

	/// <summary>Strata per second, always running while the battery is installed (2/s: a 70-cost trigger is back in 35 s).</summary>
	[JsonPropertyName( "rechargePerSecond" )]
	public float RechargePerSecond { get; set; } = 2f;

	[JsonPropertyName( "triggeredCost" )]
	public float TriggeredCost { get; set; } = 70f;

	[JsonPropertyName( "utilityCost" )]
	public float UtilityCost { get; set; } = 25f;

	[JsonPropertyName( "sillyCost" )]
	public float SillyCost { get; set; } = 5f;

	public float ResolvedMaxCharge => Math.Max( 1f, MaxCharge );
	public float ResolvedRechargePerSecond => Math.Max( 0f, RechargePerSecond );
}

public sealed class AugmentDefinitionFile
{
	[JsonPropertyName( "strata" )]
	public StrataTuning Strata { get; set; }

	[JsonPropertyName( "augments" )]
	public List<AugmentDefinition> Augments { get; set; } = new();
}

public sealed class AugmentDefinition
{
	public const float DefaultCooldownSeconds = 10f;

	/// <summary>Canonical item id (bank / bag / installed slot ResourceId).</summary>
	public string Id { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	[JsonPropertyName( "icon" )]
	public string Icon { get; set; } = string.Empty;
	public string Description { get; set; } = string.Empty;

	/// <summary>Design tree: Melee / Ranged / Cyber, or empty for the general (N/A) pool.</summary>
	[JsonPropertyName( "school" )]
	public string School { get; set; } = string.Empty;

	/// <summary>Movement or Combat.</summary>
	[JsonPropertyName( "category" )]
	public string Category { get; set; } = string.Empty;

	/// <summary>
	/// Sockets this augment may install into (e.g. <c>["LegQuads"]</c>). Most augments list one;
	/// later augments may list several. An augment never fits a socket that is not listed here.
	/// </summary>
	[JsonPropertyName( "slots" )]
	public List<string> Slots { get; set; } = new();

	[JsonPropertyName( "ability" )]
	public string Ability { get; set; } = string.Empty;

	/// <summary>passive / trigger / wheel — see <see cref="AugmentActivation"/>.</summary>
	[JsonPropertyName( "activation" )]
	public string Activation { get; set; } = "passive";

	/// <summary>oneshot / toggle — see <see cref="AugmentMode"/>. Ignored for passives.</summary>
	[JsonPropertyName( "mode" )]
	public string Mode { get; set; } = "oneshot";

	/// <summary>Seconds before the augment can fire (or be switched on) again. Passives with a cooldown use it for their once-per-window effect.</summary>
	[JsonPropertyName( "cooldownSeconds" )]
	public float CooldownSeconds { get; set; } = DefaultCooldownSeconds;

	/// <summary>Toggle battery: seconds it can stay on. 0 = unlimited.</summary>
	[JsonPropertyName( "batterySeconds" )]
	public float BatterySeconds { get; set; }

	/// <summary>Seconds to recharge an empty battery while off. 0 = twice <see cref="BatterySeconds"/>.</summary>
	[JsonPropertyName( "batteryRechargeSeconds" )]
	public float BatteryRechargeSeconds { get; set; }

	/// <summary>Generic effect duration (slide length, stun length, regen window…).</summary>
	[JsonPropertyName( "effectSeconds" )]
	public float EffectSeconds { get; set; }

	/// <summary>Generic effect magnitude (jump multiplier, stamina refund, winch scale, regen multiplier…).</summary>
	[JsonPropertyName( "effectScale" )]
	public float EffectScale { get; set; } = 1f;

	/// <summary>Generic effect radius in designer meters (sonic burst, war cry).</summary>
	[JsonPropertyName( "effectRadiusMeters" )]
	public float EffectRadiusMeters { get; set; }

	/// <summary>Generic effect chance 0..1 (armor plating).</summary>
	[JsonPropertyName( "effectChance" )]
	public float EffectChance { get; set; } = 1f;

	/// <summary>Damage one hit of the ability deals (projectile, strike, pulse total...). 0 = the ability's own default.</summary>
	[JsonPropertyName( "damage" )]
	public float Damage { get; set; }

	/// <summary>Status effect id the ability puts on what it hits (<c>onFire</c>, <c>poisoned</c>...), for EffectSeconds.</summary>
	[JsonPropertyName( "statusEffect" )]
	public string StatusEffect { get; set; } = string.Empty;

	/// <summary>How many: projectiles in a fan or rack, lightning strikes, blocked hits to charge... 0 = the ability's default.</summary>
	[JsonPropertyName( "count" )]
	public int Count { get; set; }

	/// <summary>Reach in designer meters (a cone's length, a sweep's depth, how far the crosshair point may be).</summary>
	[JsonPropertyName( "rangeMeters" )]
	public float RangeMeters { get; set; }

	/// <summary>Projectile speed in designer meters per second.</summary>
	[JsonPropertyName( "speedMeters" )]
	public float SpeedMeters { get; set; }

	/// <summary>Strata each use spends on top of the activation price (a Healing Touch heal: Mark's sheet "20 per heal").</summary>
	[JsonPropertyName( "strataPerUse" )]
	public float StrataPerUse { get; set; }

	/// <summary>Strata per second a toggle spends while it is on (Mark's sheet: Thermal Eye "2 p/s", Holodex "1 p/s").</summary>
	[JsonPropertyName( "strataPerSecond" )]
	public float StrataPerSecond { get; set; }

	/// <summary>
	/// A teammate with this augment in an active socket may revive a DOWNED player: hold Use on them (Mark 2026-12-28: "They
	/// can also be revived if teammates have certain augments"; <see cref="PlayerAugments.CanReviveDowned"/>, PlayerVitals.Downed.cs).
	/// </summary>
	[JsonPropertyName( "revive" )]
	public bool Revive { get; set; }

	/// <summary>
	/// A player with this augment in an active socket may pick a DOWNED teammate up and carry them on the shoulder (Mark
	/// 2026-12-28: "and carried if players have others"; <see cref="PlayerAugments.CanCarryDowned"/>).
	/// </summary>
	[JsonPropertyName( "carry" )]
	public bool Carry { get; set; }

	/// <summary>False = crafts and installs, but has no gameplay effect yet (shown in its info block).</summary>
	[JsonPropertyName( "implemented" )]
	public bool Implemented { get; set; } = true;

	/// <summary>
	/// True = kept in the data and still works if one is already owned, but never listed, announced or craftable
	/// (<see cref="AugmentCatalog.IsHidden"/>). Mark 2026-12-23 (AugmentProg): "hide all the others, only these 6 for now".
	/// </summary>
	[JsonPropertyName( "hidden" )]
	public bool Hidden { get; set; }

	/// <summary>
	/// The mechanical part an External augment shows on the body (a .vmdl under <c>models/player/augment_gear/</c>), drawn
	/// while the augment sits in an active socket. Empty = nothing worn. <c>_l</c> / <c>_r</c> in the path is swapped per
	/// side when <see cref="GearSided"/> is set.
	/// </summary>
	[JsonPropertyName( "gearModel" )]
	public string GearModel { get; set; } = string.Empty;

	/// <summary>heel / ankle / calf / quad / shoulder / upperArm — see <see cref="AugmentGearMount"/>.</summary>
	[JsonPropertyName( "gearMount" )]
	public string GearMount { get; set; } = string.Empty;

	/// <summary>The gear model has a left and a right build (<c>..._l.vmdl</c> / <c>..._r.vmdl</c>; the path names the left).</summary>
	[JsonPropertyName( "gearSided" )]
	public bool GearSided { get; set; }

	public AugmentGearMount ResolvedGearMount =>
		!string.IsNullOrWhiteSpace( GearMount ) && Enum.TryParse( GearMount.Trim(), ignoreCase: true, out AugmentGearMount mount )
			? mount
			: AugmentGearMount.None;

	public bool HasGear => !string.IsNullOrWhiteSpace( GearModel ) && ResolvedGearMount != AugmentGearMount.None;

	/// <summary>
	/// passive / silly / utility / triggered / power — see <see cref="AugmentKind"/>. Empty = from the activation: passive
	/// stays passive, a trigger one-shot is triggered, anything else (a toggle, a wheel pick) is utility.
	/// </summary>
	[JsonPropertyName( "kind" )]
	public string Kind { get; set; } = string.Empty;

	/// <summary>Strata one activation (or one switch-on) spends. Below 0 = the kind's price from <see cref="StrataTuning"/>.</summary>
	[JsonPropertyName( "strataCost" )]
	public float StrataCost { get; set; } = -1f;

	public AugmentKind ResolvedKind
	{
		get
		{
			if ( !string.IsNullOrWhiteSpace( Kind ) && Enum.TryParse( Kind.Trim(), ignoreCase: true, out AugmentKind kind ) )
				return kind;

			if ( ResolvedActivation == AugmentActivation.Passive )
				return AugmentKind.Passive;

			return ResolvedActivation == AugmentActivation.Trigger && ResolvedMode == AugmentMode.OneShot
				? AugmentKind.Triggered
				: AugmentKind.Utility;
		}
	}

	/// <summary>The Strata Battery itself (installed with the station's Install Battery button, not into a body socket).</summary>
	public bool IsPowerSource => ResolvedKind == AugmentKind.Power;

	/// <summary>Strata an activation costs: <see cref="StrataCost"/> when set, else the kind's price. Passives and the battery cost nothing.</summary>
	public float ResolvedStrataCost( StrataTuning tuning )
	{
		if ( !IsActivatable || IsPowerSource )
			return 0f;

		if ( StrataCost >= 0f )
			return StrataCost;

		tuning ??= new StrataTuning();
		return ResolvedKind switch
		{
			AugmentKind.Silly => tuning.SillyCost,
			AugmentKind.Utility => tuning.UtilityCost,
			AugmentKind.Triggered => tuning.TriggeredCost,
			_ => 0f,
		};
	}

	public List<CraftingIngredient> Ingredients { get; set; } = new();
	public List<CraftingStatLine> Stats { get; set; } = new();

	[JsonPropertyName( "maxStack" )]
	public int MaxStack { get; set; } = 1;

	public int ResolvedMaxStack => MaxStack > 0 ? MaxStack : 1;
	public float ResolvedCooldownSeconds => Math.Max( 0f, CooldownSeconds );
	public bool HasBattery => BatterySeconds > 0f;
	public float ResolvedBatteryRechargeSeconds =>
		BatteryRechargeSeconds > 0f ? BatteryRechargeSeconds : Math.Max( 1f, BatterySeconds * 2f );

	public AugmentActivation ResolvedActivation => Activation?.Trim().ToLowerInvariant() switch
	{
		"trigger" => AugmentActivation.Trigger,
		"wheel" => AugmentActivation.Wheel,
		_ => AugmentActivation.Passive,
	};

	public AugmentMode ResolvedMode => Mode?.Trim().ToLowerInvariant() switch
	{
		"toggle" => AugmentMode.Toggle,
		_ => AugmentMode.OneShot,
	};

	/// <summary>Trigger or wheel — something the player activates.</summary>
	public bool IsActivatable => ResolvedActivation != AugmentActivation.Passive;

	List<AugmentSlot> _parsedSlots;

	/// <summary>Parsed <see cref="Slots"/> (unparseable entries dropped). Cached after the first read.</summary>
	public IReadOnlyList<AugmentSlot> AllowedSlots
	{
		get
		{
			if ( _parsedSlots is not null )
				return _parsedSlots;

			var list = new List<AugmentSlot>();
			if ( Slots is not null )
			{
				for ( var i = 0; i < Slots.Count; i++ )
				{
					if ( AugmentSlots.TryParse( Slots[i], out var slot ) && !list.Contains( slot ) )
						list.Add( slot );
				}
			}

			_parsedSlots = list;
			return list;
		}
	}

	public bool AllowsSlot( AugmentSlot slot )
	{
		var allowed = AllowedSlots;
		for ( var i = 0; i < allowed.Count; i++ )
		{
			if ( allowed[i] == slot )
				return true;
		}

		return false;
	}

	/// <summary>First listed socket — used as the list-group key and the quick-move fallback.</summary>
	public bool TryGetPrimarySlot( out AugmentSlot slot )
	{
		var allowed = AllowedSlots;
		slot = allowed.Count > 0 ? allowed[0] : default;
		return allowed.Count > 0;
	}

	/// <summary>Gold coins the augment step charges to put this augment into <paramref name="slot"/> (price belongs to the socket).</summary>
	public int InstallGoldCost( AugmentSlot slot ) => AugmentBodyParts.InstallGoldCost( slot );

	public AugmentAbility ResolvedAbility
	{
		get
		{
			if ( string.IsNullOrWhiteSpace( Ability ) )
				return AugmentAbility.None;

			return Enum.TryParse( Ability.Trim(), ignoreCase: true, out AugmentAbility ability )
				? ability
				: AugmentAbility.None;
		}
	}
}
