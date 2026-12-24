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

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		Levels.Clear();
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
		Log.Info( $"[ScavCombatStyleCatalog] {Levels.Count} levels loaded; scavs fight at {DevToolsSettings.ScavDifficulty} {Current.Name}." );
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
	}
}
