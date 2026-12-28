using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>One step of the scav difficulty ladder (a row of <c>Assets/data/scav_combat_styles.json</c>; the file documents each field).</summary>
public sealed class ScavCombatStyle
{
	/// <summary>Shown on the Dev tools button.</summary>
	public string Name { get; set; } = "Medium";
	public float ReactionMinSeconds { get; set; } = 0.3f;
	public float ReactionMaxSeconds { get; set; } = 0.5f;
	public float BlockChance { get; set; } = 0.15f;
	public float WrongGuardChance { get; set; } = 0.3f;
	public float DefensiveSeconds { get; set; } = 1.4f;
	public float DefensiveBlockChance { get; set; } = 0.82f;
	public float DefensiveReactionMinSeconds { get; set; } = 0.19f;
	public float DefensiveReactionMaxSeconds { get; set; } = 0.31f;
	public float ChamberChance { get; set; }
	public float BackstepChance { get; set; } = 0.35f;
	public float BackstepReactionMinSeconds { get; set; } = 0.1f;
	public float BackstepReactionMaxSeconds { get; set; } = 0.22f;
	public float BackstepMeters { get; set; } = 0.6f;
	public float BackstepSeconds { get; set; } = 0.5f;
	public float RiposteChance { get; set; } = 0.67f;
	public float HeavyChance { get; set; } = 0.08f;
	public float FeintChance { get; set; }
	public float SecondHitChance { get; set; } = 0.2f;
	public float ThirdHitChance { get; set; }
	public float ThinkMinSeconds { get; set; } = 0.9f;
	public float ThinkMaxSeconds { get; set; } = 2f;
	public float GuardLingerSeconds { get; set; } = 0.2f;
	public float StaminaReserve { get; set; }
	public float BreachSwingGapSeconds { get; set; } = 0.6f;
	public float AfterBlockSwingMinSeconds { get; set; } = 0.35f;
	public float AfterBlockSwingMaxSeconds { get; set; } = 0.7f;
	public float TakeoverPauseMinSeconds { get; set; } = 0.5f;
	public float TakeoverPauseMaxSeconds { get; set; } = 1.0f;

	// ---- ferals only (EntityKind.Feral, EntityCombat.ChargesAttacks). Mark 2026-12-22: "They shouldn't be like rotating
	// around the player, they should just back in and out while they attack ... The ferals should sometimes run away, like
	// when they get pretty hurt. Run to the left/right, then come back so they arrive at a different side of the player."
	// The values below are defaults for Mark to tune (the same on every level for now).

	/// <summary>Between its swings a feral never stands further from the target than this far (m) past the opponent's
	/// reach: you back off, it follows to there and charges its next swing in from there (in the fight's opening and the
	/// main loop; at low health it stays inside its own reach). It only gives ground when you come inside its own strike
	/// ring. Default 0.25 (0.6 before 2026-12-24, when it also stepped out to there after every swing).</summary>
	public float FeralOutStepMeters { get; set; } = 0.25f;

	// ---- ferals only: fight phases (EntityCombat.FightPhase.cs, Mark 2026-12-24: "fightStart ... MidCombat ... LowHealth").
	/// <summary>At or under this share of its max health a feral is in LowHealth: no breathers, no break-off, no dodging
	/// out, inside its own reach, swinging as fast as it can. 0 = never. Default 0.3.</summary>
	public float FeralLowHealthFraction { get; set; } = 0.3f;
	/// <summary>FightStart ends after this many swings it throws even when none landed either way. Default 2.</summary>
	public float FeralOpeningSwingsMax { get; set; } = 2f;
	/// <summary>Chance that an opponent swing which ends its release without landing on it (a whiff) is punished with an
	/// opener into its recovery. 0 = never. Default 0.75.</summary>
	public float FeralPunishChance { get; set; } = 0.75f;
	/// <summary>That punish opener goes out this long (seconds, random between min and max) after the whiff. Defaults 0.05 / 0.2.</summary>
	public float FeralPunishMinSeconds { get; set; } = 0.05f;
	public float FeralPunishMaxSeconds { get; set; } = 0.2f;
	/// <summary>The opponent stands in its reach this long (seconds) without swinging: its think pause is cut and it swings.
	/// 0 = never. Default 0.35.</summary>
	public float FeralPressSeconds { get; set; } = 0.35f;
	/// <summary>LowHealth: its think and takeover pauses are this share of the main loop's. Default 0.35.</summary>
	public float FeralLowHealthPauseScale { get; set; } = 0.35f;
	/// <summary>LowHealth: chance of chaining a 2nd / 3rd swing (the higher of this and the level's own). Defaults 0.5 / 0.25.</summary>
	public float FeralLowHealthSecondHitChance { get; set; } = 0.5f;
	public float FeralLowHealthThirdHitChance { get; set; } = 0.25f;
	/// <summary>"Pretty hurt": at or under this share of its max health a hit it takes may make it break off (only in the
	/// main loop, above <see cref="FeralLowHealthFraction"/>). Default 0.5.</summary>
	public float FeralBreakOffHealthFraction { get; set; } = 0.5f;
	/// <summary>Chance, rolled on each player hit it takes while that hurt, that it breaks off. Default 0.2.</summary>
	public float FeralBreakOffChance { get; set; } = 0.2f;
	/// <summary>After a break-off it does not break off again for this long (seconds). Default 8.</summary>
	public float FeralBreakOffCooldownSeconds { get; set; } = 8f;
	/// <summary>The break-off run: this far (m) off to its left or right, slanted a little away from the target. Default 3.5.</summary>
	public float FeralBreakOffDashMeters { get; set; } = 3.5f;
	/// <summary>It comes back in at this many degrees round the target from where it broke off (random between min and
	/// max, the same way round it ran). Defaults 60 / 120.</summary>
	public float FeralBreakOffArcMinDegrees { get; set; } = 60f;
	public float FeralBreakOffArcMaxDegrees { get; set; } = 120f;

	// ---- ferals only: the swing magnet (Mark 2026-12-22: "Can we somehow magnetize the feral attacks to the player? They
	// miss every now and then when a real player would hit ... like make them lunge forward just a tad"). EntityCombat.Lunge.cs.
	// Defaults, the same on every level, for Mark to tune; 0 in lungeMaxMeters or lungeExtraMeters turns the lunge off,
	// 0 in lungeTurnDegreesPerSecond the turn assist.

	/// <summary>A player standing past its reach by at most this (m), in front, pulls the feral's swing in. Default 0.6.</summary>
	public float LungeExtraMeters { get; set; } = 0.6f;
	/// <summary>The lunge moves it at most this far (m) per swing, just enough to bring the player inside its reach. Default 0.5.</summary>
	public float LungeMaxMeters { get; set; } = 0.5f;
	/// <summary>The player must be within this many degrees of its swing facing for the lunge and the turn assist. Default 35.</summary>
	public float LungeConeDegrees { get; set; } = 35f;
	/// <summary>In the last 0.3 s of a windup the body turns toward the player at most this fast (degrees / second). Default 120.</summary>
	public float LungeTurnDegreesPerSecond { get; set; } = 120f;

	// ---- ferals only: breathers (EntityCombat.Breather.cs, EntityBrain.Breather.cs). Mark 2026-12-22: "The combat is too
	// fast paced, the scav is like ALWAYS trying to attack, there should be some breaks in there where they back up a little
	// bit, stop attacking, that kinda thing. I want them to act like last oasis rupus". Defaults, the same on every level,
	// until the numbers measured from Mark's Rupu videos come in. 0 in breatherAfterSwingsMin or breatherSecondsMax turns
	// breathers off.

	/// <summary>Swings thrown (landed, blocked or missed: every release) before a breather starts, a whole number rolled
	/// between min and max again after each breather; the breather waits for the attack sequence to end. Defaults 2 / 3.</summary>
	public float BreatherAfterSwingsMin { get; set; } = 2f;
	public float BreatherAfterSwingsMax { get; set; } = 3f;
	/// <summary>At the start of a breather it walks backwards (facing the target) this much further out (m) than where it
	/// stood, at least this far past the opponent's reach + <see cref="FeralOutStepMeters"/>. Default 1.5.</summary>
	public float BreatherBackOffMeters { get; set; } = 1.5f;
	/// <summary>Chance, rolled at each breather, that it hops out at all; otherwise it stays where it stands, in reach, and
	/// waits (Mark's Last Oasis clip: the Rupu hopped 2-3 m out after 9 of 14 strikes and stayed within about 1 m after the
	/// other 5). Default 1.</summary>
	public float BreatherHopChance { get; set; } = 1f;
	/// <summary>The pace of that walk backwards (m/s). Default 2.</summary>
	public float BreatherBackOffMetersPerSecond { get; set; } = 2f;
	/// <summary>How long the breather holds off its attacks, counted from its start (random between min and max, seconds).
	/// Defaults 1.5 / 3.</summary>
	public float BreatherSecondsMin { get; set; } = 1.5f;
	public float BreatherSecondsMax { get; set; } = 3f;
	/// <summary>Chance, rolled at each breather's start, that it holds its guard up through the breather. Default 0.5.</summary>
	public float BreatherGuardChance { get; set; } = 0.5f;
	/// <summary>Once backed off it sidesteps round the target this fast (m/s; a random side, maybe one switch), facing in;
	/// 0 = it stands still. Default 0.8.</summary>
	public float BreatherStrafeMetersPerSecond { get; set; } = 0.8f;
	/// <summary>The opponent in its own reach this long (seconds) ends the breather early and it fights again; 0 = never
	/// cut short this way. Default 1.</summary>
	public float BreatherCrowdedSeconds { get; set; } = 1f;

	// ---- ferals only: holding off (EntityCombat.TypeTuning.cs). Mark 2026-12-28: "the rupus really didnt hit me all that
	// often, like they attacked far less frequently than the recovery and timers would allow, i think our scavs should be
	// very similar". Not on the levels: a feral type's row in "types" sets it (FeralTypeTuning).

	/// <summary>Chance, rolled once each time a plain opener is ready to go out (in reach, facing, token in hand), that it
	/// holds off a while longer instead. Never in LowHealth, never a riposte, a feint follow-up or a swing at a wall; at
	/// most once per opener. 0 = off (every level).</summary>
	public float HoldOffChance { get; set; }
	/// <summary>That hold-off lasts this long (seconds, random between min and max).</summary>
	public float HoldOffMinSeconds { get; set; }
	public float HoldOffMaxSeconds { get; set; }
}

/// <summary>
/// One feral type's row of <c>"types"</c> in <c>Assets/data/scav_combat_styles.json</c> (keyed by <see cref="EnemyType"/>
/// name: "Scav", "Boneback"). The pace scales multiply the difficulty level's own values, so the ladder keeps its order for
/// every type; a type with no row fights exactly as the level says. Bosses (a <see cref="BossEntity"/>) and animals never
/// read a row. Mark 2026-12-28: scavs attack far less often (like a Last Oasis Rupu), bonebacks a little more often, and
/// arrows kill a scav in a sensible number.
/// </summary>
public sealed class FeralTypeTuning
{
	/// <summary>Think pause after its own attack sequence (thinkMin/MaxSeconds) x this.</summary>
	public float ThinkScale { get; set; } = 1f;
	/// <summary>Pause an attack token it hands back stays shut to the others (takeoverPauseMin/MaxSeconds) x this.</summary>
	public float TakeoverPauseScale { get; set; } = 1f;
	/// <summary>Its swing back after blocking a light without a riposte (afterBlockSwingMin/MaxSeconds) x this.</summary>
	public float AfterBlockSwingScale { get; set; } = 1f;
	/// <summary>How long a breather holds off attacking (breatherSecondsMin/Max) x this.</summary>
	public float BreatherSecondsScale { get; set; } = 1f;
	/// <summary>How long you stand in its reach before a breather ends early (breatherCrowdedSeconds) x this.</summary>
	public float BreatherCrowdedScale { get; set; } = 1f;
	/// <summary>How long you stand in its reach without swinging before it presses (feralPressSeconds) x this.</summary>
	public float PressScale { get; set; } = 1f;
	/// <summary>Chance to punish a whiffed swing (feralPunishChance) x this.</summary>
	public float PunishChanceScale { get; set; } = 1f;
	/// <summary>Sets <see cref="ScavCombatStyle.HoldOffChance"/> (and its seconds) for this type on every level.</summary>
	public float HoldOffChance { get; set; }
	public float HoldOffMinSeconds { get; set; }
	public float HoldOffMaxSeconds { get; set; }
	/// <summary>Arrows that hit it (bow shots and the Deadshot volley) deal x this before its armour.</summary>
	public float ArrowDamageScale { get; set; } = 1f;
	/// <summary>Share (0-1) of its flat armour an arrow still has to get through: 0 = arrows pierce it, 1 = like a blade.</summary>
	public float ArrowArmorShare { get; set; } = 1f;
}

/// <summary>
/// The scav difficulty ladder from <c>Assets/data/scav_combat_styles.json</c>, easiest first, loaded once. Level 1 is the
/// scav's real difficulty; <see cref="Current"/> follows the host's Dev tools level (<see cref="DevToolsSettings.ScavDifficulty"/>).
/// <see cref="Get(int)"/> is the hook for other melee fighters to pick their own level later.
/// </summary>
public static class ScavCombatStyleCatalog
{
	const string FilePath = "data/scav_combat_styles.json";

	static readonly List<ScavCombatStyle> Levels = new();
	static readonly Dictionary<string, FeralTypeTuning> Types = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Level x type styles built from <see cref="Levels"/> and <see cref="Types"/>, once each.</summary>
	static readonly Dictionary<(int Level, string Type), ScavCombatStyle> TypedLevels = new();
	static bool _loaded;

	/// <summary>How many levels the ladder has (at least 1).</summary>
	public static int LevelCount
	{
		get { EnsureLoaded(); return Math.Max( 1, Levels.Count ); }
	}

	/// <summary>The level scavs fight at right now (host: its own Dev tools level).</summary>
	public static ScavCombatStyle Current => Get( DevToolsSettings.ScavDifficulty );

	/// <summary>Level <paramref name="level"/> (1 = easiest), clamped to the ladder.</summary>
	public static ScavCombatStyle Get( int level )
	{
		EnsureLoaded();
		if ( Levels.Count == 0 )
			return Fallback;
		return Levels[Math.Clamp( level, 1, Levels.Count ) - 1];
	}

	static readonly ScavCombatStyle Fallback = new();

	/// <summary>Level <paramref name="level"/> as a feral of <paramref name="typeKey"/> fights it (<see cref="TypeKeyFor"/>):
	/// the level with that type's row of <c>"types"</c> applied, or the plain level when the type has no row.</summary>
	public static ScavCombatStyle Get( int level, string typeKey )
	{
		var plain = Get( level );
		if ( string.IsNullOrEmpty( typeKey ) || !Types.TryGetValue( typeKey, out var tuning ) || tuning is null )
			return plain;

		var key = (Math.Clamp( level, 1, Math.Max( 1, Levels.Count ) ), typeKey);
		if ( TypedLevels.TryGetValue( key, out var typed ) )
			return typed;

		typed = ApplyType( plain, tuning );
		TypedLevels[key] = typed;
		return typed;
	}

	/// <summary>The type row of <paramref name="typeKey"/>, or null.</summary>
	public static FeralTypeTuning GetTypeTuning( string typeKey )
	{
		EnsureLoaded();
		return !string.IsNullOrEmpty( typeKey ) && Types.TryGetValue( typeKey, out var t ) ? t : null;
	}

	/// <summary>
	/// Which <c>"types"</c> row a fighter reads: its <see cref="EntityVitals.EnemyType"/> name, for a host-fought enemy only
	/// (it has an <see cref="EntityCombat"/>). Null for animals (their EntityVitals keeps the default Scav type), bosses
	/// (<see cref="BossEntity"/>: the Feral Chieftain is a Scav by type) and anything without vitals.
	/// </summary>
	public static string TypeKeyFor( GameObject root )
	{
		if ( root is null || !root.IsValid() )
			return null;

		var vitals = root.Components.Get<EntityVitals>();
		if ( vitals is null || root.Components.Get<EntityCombat>() is null || root.Components.Get<BossEntity>() is not null )
			return null;

		return vitals.EnemyType.ToString();
	}

	/// <summary>
	/// Host: what an arrow of <paramref name="damage"/> should hand <paramref name="receiver"/>'s
	/// <see cref="DamageReceiver.TakeDamage"/> so the hit lands as the victim's type row says (<see cref="FeralTypeTuning.ArrowDamageScale"/>,
	/// <see cref="FeralTypeTuning.ArrowArmorShare"/>): the armour an arrow pierces is added back before the receiver
	/// subtracts it. Anything with no row (players, animals, robots, bosses) takes <paramref name="damage"/> unchanged.
	/// </summary>
	public static float ArrowDamageFor( DamageReceiver receiver, float damage )
	{
		if ( receiver is null || damage <= 0f )
			return damage;

		var vitals = CombatAuthority.ResolveEntityVitalsForDamageReceiver( receiver );
		var tuning = vitals is null ? null : GetTypeTuning( TypeKeyFor( vitals.GameObject ) );
		if ( tuning is null )
			return damage;

		var scaled = damage * Math.Max( 0f, tuning.ArrowDamageScale );
		var pierced = vitals.ArmorFlat * (1f - Math.Clamp( tuning.ArrowArmorShare, 0f, 1f ));
		var multiplier = receiver.DamageMultiplier > 1e-3f ? receiver.DamageMultiplier : 1f;
		return scaled + Math.Max( 0f, pierced ) / multiplier;
	}

	static ScavCombatStyle ApplyType( ScavCombatStyle level, FeralTypeTuning t )
	{
		// A copy of the level (every field), then the type's scales on top.
		var s = JsonSerializer.Deserialize<ScavCombatStyle>( JsonSerializer.Serialize( level ) ) ?? new ScavCombatStyle();
		var think = Math.Max( 0f, t.ThinkScale );
		s.ThinkMinSeconds *= think;
		s.ThinkMaxSeconds *= think;
		var takeover = Math.Max( 0f, t.TakeoverPauseScale );
		s.TakeoverPauseMinSeconds *= takeover;
		s.TakeoverPauseMaxSeconds *= takeover;
		var afterBlock = Math.Max( 0f, t.AfterBlockSwingScale );
		s.AfterBlockSwingMinSeconds *= afterBlock;
		s.AfterBlockSwingMaxSeconds *= afterBlock;
		var breather = Math.Max( 0f, t.BreatherSecondsScale );
		s.BreatherSecondsMin *= breather;
		s.BreatherSecondsMax *= breather;
		s.BreatherCrowdedSeconds *= Math.Max( 0f, t.BreatherCrowdedScale );
		s.FeralPressSeconds *= Math.Max( 0f, t.PressScale );
		s.FeralPunishChance = Math.Clamp( s.FeralPunishChance * Math.Max( 0f, t.PunishChanceScale ), 0f, 1f );
		s.HoldOffChance = Math.Clamp( t.HoldOffChance, 0f, 1f );
		s.HoldOffMinSeconds = Math.Max( 0f, t.HoldOffMinSeconds );
		s.HoldOffMaxSeconds = Math.Max( s.HoldOffMinSeconds, t.HoldOffMaxSeconds );
		return s;
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		Levels.Clear();
		Types.Clear();
		TypedLevels.Clear();
		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;

				var file = JsonSerializer.Deserialize<LadderFile>( FileSystem.Mounted.ReadAllText( path ), JsonOptions );
				if ( file?.Levels is null || file.Levels.Count == 0 )
					continue;

				foreach ( var level in file.Levels )
				{
					if ( level is not null )
						Levels.Add( level );
				}

				if ( file.Types is not null )
				{
					foreach ( var pair in file.Types )
					{
						if ( pair.Value is not null && !string.IsNullOrWhiteSpace( pair.Key ) )
							Types[pair.Key.Trim()] = pair.Value;
					}
				}
				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[ScavCombatStyleCatalog] Failed reading '{path}': {e.Message}" );
			}
		}

		Log.Warning( "[ScavCombatStyleCatalog] No difficulty file - scavs use the built-in medium level." );
	}

	[ConCmd( "scav_styles_reload" )]
	public static void ConCmdReload()
	{
		_loaded = false;
		EnsureLoaded();
		Log.Info( $"[ScavCombatStyleCatalog] {Levels.Count} levels and {Types.Count} feral type rows loaded; scavs fight at {DevToolsSettings.ScavDifficulty} {Current.Name}." );
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	sealed class LadderFile
	{
		public List<ScavCombatStyle> Levels { get; set; }
		/// <summary>Per feral type (<see cref="EnemyType"/> name) on top of every level (<see cref="FeralTypeTuning"/>).</summary>
		public Dictionary<string, FeralTypeTuning> Types { get; set; }
	}
}
