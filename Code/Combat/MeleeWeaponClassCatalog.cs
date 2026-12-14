using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// One melee weapon class row (oneHanded / twoHanded / spear / dagger …). Edited in the inspector on
/// <see cref="MeleeWeaponTimingLibrary"/>; <c>data/melee_weapon_classes.json</c> is the fallback for
/// scenes without that component. Directional exchange (Mark 2026-11-14, Last Oasis spec v0.1): every swing is
/// windup → release (the only damaging phase) → recovery. A chained follow-up skips the recovery and is otherwise the same
/// swing: the same windup, no cap on how many chain (Mark 2026-12-03: no 3-hit slowdown, no follow-up speed-up).
/// Held past the light windup a swing charges (strikes on release, damage sliding up to PlayerCombat.LightChargeMaxShareOfHeavy of a heavy); held to the heavy windup it turns heavy (its own release / recovery, ×<c>heavyDamageMultiplier</c>).
/// A blocked or chambered swing stops on contact and recovers for <c>recoveryBlockedSeconds</c> (a heavy for
/// <c>recoveryBlockedHeavySeconds</c>). Hits stun the victim (<c>hitStunSeconds</c> / <c>heavyHitStunSeconds</c>),
/// a blocked heavy stuns the blocker (<c>heavyBlockStunSeconds</c>), and the blocker of a light gets one riposte:
/// a light swing that winds up in <c>riposteWindupSeconds</c> and recovers in <c>riposteRecoverySeconds</c>. Each side has its
/// own windup scale (<c>windupScaleLeft / Right / Overhead</c>), and a small weapon's lights stop stunning a victim they
/// just stunned (<c>lightStunProtectionSeconds</c>). The rules that do not depend on the weapon live on
/// <see cref="PlayerCombat"/> (PlayerCombat.Exchange.cs).
/// </summary>
public sealed class MeleeWeaponClassData
{
	[KeyProperty]
	public string ClassId { get; set; } = string.Empty;

	public string DisplayName { get; set; } = string.Empty;

	// --- Light swing: windup → release → recovery ---

	/// <summary>Click → release, for every light swing (a chained one too).</summary>
	public float WindupSeconds { get; set; } = 0.2f;

	/// <summary>Release: the blade sweeps the attack path and deals damage for this long.</summary>
	public float ActiveSeconds { get; set; } = 0.18f;

	/// <summary>Recovery after an unchained swing (hit or miss).</summary>
	public float RecoverySeconds { get; set; } = 0.25f;

	/// <summary>Recovery after a light swing was blocked or chambered (it stops on contact).</summary>
	public float RecoveryBlockedSeconds { get; set; } = 0.25f;

	// --- Heavy (held to the heavy windup; let go sooner it is a charged light) ---

	/// <summary>Click → heavy release, at the earliest (the strike comes on the button release).</summary>
	public float HeavyWindupSeconds { get; set; } = 0.35f;

	public float HeavyActiveSeconds { get; set; } = 0.22f;

	public float HeavyRecoverySeconds { get; set; } = 0.4f;

	/// <summary>Recovery after a heavy was blocked — shorter than the blocker's stun, so the attacker keeps the initiative.</summary>
	public float RecoveryBlockedHeavySeconds { get; set; } = 0.15f;

	/// <summary>Heavy damage = light damage × this.</summary>
	public float HeavyDamageMultiplier { get; set; } = 1.5f;

	// --- What the swing does to the other side ---

	/// <summary>A landed light swing stuns the victim this long (and interrupts its attack).</summary>
	public float HitStunSeconds { get; set; } = 0.15f;

	/// <summary>A landed heavy stuns the victim this long (a hard stun).</summary>
	public float HeavyHitStunSeconds { get; set; } = 0.3f;

	/// <summary>A blocked heavy stuns the blocker this long (no attacks; the guard stays up; a hard stun).</summary>
	public float HeavyBlockStunSeconds { get; set; } = 0.25f;

	/// <summary>A riposte - the first light swing started inside the riposte window after blocking a light - winds up this fast.</summary>
	public float RiposteWindupSeconds { get; set; } = 0.5f;

	/// <summary>A light riposte recovers this long instead of <see cref="RecoverySeconds"/> (Mark 2026-11-25: the riposter keeps the initiative).</summary>
	public float RiposteRecoverySeconds { get; set; } = 0.4f;

	// --- Reach and arcs ---

	/// <summary>Reach for the overhead/forward attack, in meters (converted once per pawn via BodyHeight/1.8). Only for a
	/// weapon with no measurable held model (fists, a torch): a modelled weapon's reach comes from its blade
	/// (<see cref="PlayerCombat.GetMeleeAttackRangeUnits"/>).</summary>
	public float ReachForwardMeters { get; set; } = 1.54f;

	/// <summary>Blade reach for left/right slashes, in meters.</summary>
	public float ReachLateralMeters { get; set; } = 1.54f;

	// --- Per direction (Mark 2026-12-03) ---

	/// <summary>Windup scale of the left attack: its light, chained and heavy windup x this (1 = the class windup). A riposte
	/// and the counter after a parry keep their own windup.</summary>
	public float WindupScaleLeft { get; set; } = 1f;

	/// <summary>Windup scale of the right attack.</summary>
	public float WindupScaleRight { get; set; } = 1f;

	/// <summary>Windup scale of the up attack (the overhead, or the stab of a weapon whose up side stabs).</summary>
	public float WindupScaleOverhead { get; set; } = 1f;

	/// <summary>Light stun protection: a light hit from this weapon does not stun (or cut the swing of) a victim that was
	/// stunned by a light hit less than this long ago; the damage still lands. 0 = every light hit stuns.</summary>
	public float LightStunProtectionSeconds { get; set; }

	/// <summary>Stamina spent per light swing.</summary>
	public float StaminaCost { get; set; } = 10f;

	/// <summary>Total stamina a heavy costs (the light cost on the click, the rest when it turns heavy).</summary>
	public float StaminaHeavyCost { get; set; } = 20f;

}

/// <summary>Optional per-weapon overrides in <c>equipment_profiles.json</c> — only set fields replace the class value.</summary>
public sealed class MeleeTimingOverridesData
{
	public float? WindupSeconds { get; set; }
	public float? ActiveSeconds { get; set; }
	public float? RecoverySeconds { get; set; }
	public float? RecoveryBlockedSeconds { get; set; }
	public float? HeavyWindupSeconds { get; set; }
	public float? HeavyActiveSeconds { get; set; }
	public float? HeavyRecoverySeconds { get; set; }
	public float? RecoveryBlockedHeavySeconds { get; set; }
	public float? HeavyDamageMultiplier { get; set; }
	public float? HitStunSeconds { get; set; }
	public float? HeavyHitStunSeconds { get; set; }
	public float? HeavyBlockStunSeconds { get; set; }
	public float? RiposteWindupSeconds { get; set; }
	public float? RiposteRecoverySeconds { get; set; }
	public float? WindupScaleLeft { get; set; }
	public float? WindupScaleRight { get; set; }
	public float? WindupScaleOverhead { get; set; }
	public float? LightStunProtectionSeconds { get; set; }
	public float? StaminaCost { get; set; }
	public float? StaminaHeavyCost { get; set; }
}

/// <summary>Resolved timings for the weapon in hand (class values with per-weapon overrides applied).</summary>
public readonly struct MeleeWeaponTimings
{
	public string ClassId { get; init; }
	public float WindupSeconds { get; init; }
	public float ActiveSeconds { get; init; }
	public float RecoverySeconds { get; init; }
	public float RecoveryBlockedSeconds { get; init; }
	public float HeavyWindupSeconds { get; init; }
	public float HeavyActiveSeconds { get; init; }
	public float HeavyRecoverySeconds { get; init; }
	public float RecoveryBlockedHeavySeconds { get; init; }
	public float HeavyDamageMultiplier { get; init; }
	public float HitStunSeconds { get; init; }
	public float HeavyHitStunSeconds { get; init; }
	public float HeavyBlockStunSeconds { get; init; }
	public float RiposteWindupSeconds { get; init; }
	public float RiposteRecoverySeconds { get; init; }
	public float ReachForwardMeters { get; init; }
	public float ReachLateralMeters { get; init; }
	public float StaminaCost { get; init; }
	public float StaminaHeavyCost { get; init; }
	public float WindupScaleLeft { get; init; }
	public float WindupScaleRight { get; init; }
	public float WindupScaleOverhead { get; init; }
	public float LightStunProtectionSeconds { get; init; }

	/// <summary>Windup scale of a swing of <paramref name="attackType"/> (<see cref="MeleeAttackTypes"/>): left, right, or
	/// the up side (overhead / stab). Scales the light, chained and heavy windup of that swing; 1 when the row has none.</summary>
	public float WindupScaleFor( byte attackType )
	{
		var scale = attackType == MeleeAttackTypes.Left ? WindupScaleLeft
			: attackType == MeleeAttackTypes.Right ? WindupScaleRight
			: WindupScaleOverhead;
		// A row saved before the columns existed (a scene's timing library) reads 0: the class windup then.
		return scale > 1e-3f ? scale : 1f;
	}

	/// <summary>Release length for a light or a heavy swing.</summary>
	public float ActiveFor( bool heavy ) => heavy ? HeavyActiveSeconds : ActiveSeconds;
}

/// <summary>
/// Designer home for ALL melee combat timings: every weapon class row, editable in the inspector
/// (place one on the scene's NetworkManager, next to <see cref="CombatAuthority"/>). Rows resolve
/// LIVE — tweak values in play mode and the very next swing uses them. Scenes without this
/// component fall back to <c>data/melee_weapon_classes.json</c>, then built-in defaults.
/// </summary>
[Title( "Melee Weapon Timings" )]
public sealed class MeleeWeaponTimingLibrary : Component
{
	public static MeleeWeaponTimingLibrary Instance { get; private set; }

	[Property, Group( "Combat Timings" ), Title( "Weapon class timings" )]
	public List<MeleeWeaponClassData> Classes { get; set; } = new();

	protected override void OnEnabled()
	{
		if ( Instance is not null && Instance != this )
			Log.Warning( "[MeleeWeaponTimingLibrary] Multiple enabled libraries — Instance points at the last enabled." );
		Instance = this;
	}

	protected override void OnDisabled()
	{
		if ( Instance == this )
			Instance = null;
	}

	internal bool TryGetClass( string classId, out MeleeWeaponClassData data )
	{
		data = null;
		if ( Classes is null || string.IsNullOrWhiteSpace( classId ) )
			return false;

		foreach ( var row in Classes )
		{
			if ( row is not null && string.Equals( row.ClassId?.Trim(), classId.Trim(), StringComparison.OrdinalIgnoreCase ) )
			{
				data = row;
				return true;
			}
		}

		return false;
	}
}

/// <summary>Resolves weapon class timings: inspector <see cref="MeleeWeaponTimingLibrary"/> first, then <c>data/melee_weapon_classes.json</c>, then built-ins.</summary>
public static class MeleeWeaponClassCatalog
{
	const string FilePath = "data/melee_weapon_classes.json";
	public const string DefaultClassId = "oneHanded";

	static readonly Dictionary<string, MeleeWeaponClassData> ByClassId =
		new( StringComparer.OrdinalIgnoreCase );

	static bool _loaded;
	static int _loadedJsonHash;
	// Same throttled change check as EquipmentCatalog: read + hash the JSON at most every JsonChangeCheckSeconds, never per call
	// (PlayerCombat calls EnsureLoaded every frame on the JSON-file path).
	const float JsonChangeCheckSeconds = 2f;
	static float _lastJsonChangeCheckTime = float.NegativeInfinity;

	/// <summary>Bumped on every reload so cached resolved timings can invalidate.</summary>
	public static int Version { get; private set; }

	public static void EnsureLoaded()
	{
		if ( _loaded && RealTime.Now - _lastJsonChangeCheckTime < JsonChangeCheckSeconds )
			return;

		_lastJsonChangeCheckTime = RealTime.Now;
		var jsonHash = TryReadJsonHash();
		if ( _loaded && jsonHash == _loadedJsonHash )
			return;

		ReloadFromDisk( jsonHash );
	}

	static void ReloadFromDisk( int jsonHash )
	{
		_loaded = true;
		_loadedJsonHash = jsonHash;
		Version++;
		ByClassId.Clear();

		if ( !TryLoadFromFile() )
			Log.Warning( "[MeleeWeaponClassCatalog] Using built-in fallback weapon class timings." );

		// Built-in defaults fill any class missing from JSON so a bad edit never leaves a weapon timing-less.
		foreach ( var fallback in CreateFallbackClasses() )
		{
			if ( !ByClassId.ContainsKey( fallback.ClassId ) )
				ByClassId[fallback.ClassId] = fallback;
		}
	}

	/// <summary>Resolved timings for a class id, with optional per-weapon overrides. Inspector library first, then JSON; unknown/empty ids fall back to <see cref="DefaultClassId"/>.</summary>
	public static MeleeWeaponTimings Resolve( string classId, MeleeTimingOverridesData overrides = null )
	{
		MeleeWeaponClassData data = null;

		// A class the scene's library has no row for (one added to the JSON later, e.g. wristBlade) comes from the JSON;
		// only a class neither knows falls back to the default class - the library's row first.
		var library = MeleeWeaponTimingLibrary.Instance is { } lib && lib.IsValid() ? lib : null;
		library?.TryGetClass( classId, out data );
		if ( data is null )
		{
			EnsureLoaded();
			if ( string.IsNullOrWhiteSpace( classId ) || !ByClassId.TryGetValue( classId.Trim(), out data ) )
			{
				data = null;
				library?.TryGetClass( DefaultClassId, out data );
				data ??= ByClassId[DefaultClassId];
			}
		}

		var windup = Math.Max( 0f, overrides?.WindupSeconds ?? data.WindupSeconds );
		// A heavy can never wind up faster than the light it grows out of.
		var heavyWindup = Math.Max( windup, overrides?.HeavyWindupSeconds ?? data.HeavyWindupSeconds );

		return new MeleeWeaponTimings
		{
			ClassId = data.ClassId,
			WindupSeconds = windup,
			ActiveSeconds = Math.Max( 0.04f, overrides?.ActiveSeconds ?? data.ActiveSeconds ),
			RecoverySeconds = Math.Max( 0f, overrides?.RecoverySeconds ?? data.RecoverySeconds ),
			RecoveryBlockedSeconds = Math.Max( 0f, overrides?.RecoveryBlockedSeconds ?? data.RecoveryBlockedSeconds ),
			HeavyWindupSeconds = heavyWindup,
			HeavyActiveSeconds = Math.Max( 0.04f, overrides?.HeavyActiveSeconds ?? data.HeavyActiveSeconds ),
			HeavyRecoverySeconds = Math.Max( 0f, overrides?.HeavyRecoverySeconds ?? data.HeavyRecoverySeconds ),
			RecoveryBlockedHeavySeconds = Math.Max( 0f, overrides?.RecoveryBlockedHeavySeconds ?? data.RecoveryBlockedHeavySeconds ),
			HeavyDamageMultiplier = Math.Max( 0f, overrides?.HeavyDamageMultiplier ?? data.HeavyDamageMultiplier ),
			HitStunSeconds = Math.Max( 0f, overrides?.HitStunSeconds ?? data.HitStunSeconds ),
			HeavyHitStunSeconds = Math.Max( 0f, overrides?.HeavyHitStunSeconds ?? data.HeavyHitStunSeconds ),
			HeavyBlockStunSeconds = Math.Max( 0f, overrides?.HeavyBlockStunSeconds ?? data.HeavyBlockStunSeconds ),
			RiposteWindupSeconds = Math.Max( 0f, overrides?.RiposteWindupSeconds ?? data.RiposteWindupSeconds ),
			RiposteRecoverySeconds = Math.Max( 0f, overrides?.RiposteRecoverySeconds ?? data.RiposteRecoverySeconds ),
			ReachForwardMeters = Math.Max( 0.3f, data.ReachForwardMeters ),
			ReachLateralMeters = Math.Max( 0.3f, data.ReachLateralMeters ),
			StaminaCost = Math.Max( 0f, overrides?.StaminaCost ?? data.StaminaCost ),
			StaminaHeavyCost = Math.Max( 0f, overrides?.StaminaHeavyCost ?? data.StaminaHeavyCost ),
			WindupScaleLeft = overrides?.WindupScaleLeft ?? data.WindupScaleLeft,
			WindupScaleRight = overrides?.WindupScaleRight ?? data.WindupScaleRight,
			WindupScaleOverhead = overrides?.WindupScaleOverhead ?? data.WindupScaleOverhead,
			LightStunProtectionSeconds = Math.Max( 0f, overrides?.LightStunProtectionSeconds ?? data.LightStunProtectionSeconds ),
		};
	}

	static int TryReadJsonHash()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
				return 0;

			return StringComparer.Ordinal.GetHashCode( FileSystem.Mounted.ReadAllText( FilePath ) );
		}
		catch
		{
			return 0;
		}
	}

	static bool TryLoadFromFile()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
				return false;

			var json = FileSystem.Mounted.ReadAllText( FilePath );
			var file = JsonSerializer.Deserialize<MeleeWeaponClassesFile>( json, JsonOptions );
			if ( file?.Classes is null || file.Classes.Count == 0 )
				return false;

			foreach ( var entry in file.Classes )
			{
				if ( entry is null || string.IsNullOrWhiteSpace( entry.ClassId ) )
					continue;

				ByClassId[entry.ClassId.Trim()] = entry;
			}

			return ByClassId.Count > 0;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[MeleeWeaponClassCatalog] Failed to load {FilePath}: {ex.Message}" );
			return false;
		}
	}

	static IEnumerable<MeleeWeaponClassData> CreateFallbackClasses()
	{
		yield return new MeleeWeaponClassData
		{
			ClassId = "oneHanded",
			DisplayName = "One-Handed",
			WindupSeconds = 0.6f,
			ActiveSeconds = 0.2f,
			RecoverySeconds = 0.5f,
			RecoveryBlockedSeconds = 0.2f,
			HeavyWindupSeconds = 0.9f,
			HeavyActiveSeconds = 0.25f,
			HeavyRecoverySeconds = 0.75f,
			RecoveryBlockedHeavySeconds = 0.4f,
			HeavyDamageMultiplier = 1.5f,
			HitStunSeconds = 0.4f,
			HeavyHitStunSeconds = 0.75f,
			HeavyBlockStunSeconds = 0.6f,
			RiposteWindupSeconds = 0.5f,
			RiposteRecoverySeconds = 0.4f,
			ReachForwardMeters = 1.54f,
			ReachLateralMeters = 1.54f,
			StaminaCost = 9f,
			StaminaHeavyCost = 13f,
			WindupScaleLeft = 0.9f,
			WindupScaleRight = 1f,
			WindupScaleOverhead = 1.15f,
		};

		yield return new MeleeWeaponClassData
		{
			ClassId = "twoHanded",
			DisplayName = "Two-Handed",
			WindupSeconds = 0.9f,
			ActiveSeconds = 0.25f,
			RecoverySeconds = 0.7f,
			RecoveryBlockedSeconds = 0.3f,
			HeavyWindupSeconds = 1.3f,
			HeavyActiveSeconds = 0.3f,
			HeavyRecoverySeconds = 0.95f,
			RecoveryBlockedHeavySeconds = 0.55f,
			HeavyDamageMultiplier = 1.5f,
			HitStunSeconds = 0.55f,
			HeavyHitStunSeconds = 0.85f,
			HeavyBlockStunSeconds = 0.7f,
			RiposteWindupSeconds = 0.75f,
			RiposteRecoverySeconds = 0.55f,
			ReachForwardMeters = 1.78f,
			ReachLateralMeters = 1.78f,
			StaminaCost = 11f,
			StaminaHeavyCost = 17f,
			WindupScaleLeft = 0.9f,
			WindupScaleRight = 1f,
			WindupScaleOverhead = 1.15f,
		};

		yield return new MeleeWeaponClassData
		{
			ClassId = "spear",
			DisplayName = "Spear",
			WindupSeconds = 0.8f,
			ActiveSeconds = 0.2f,
			RecoverySeconds = 0.6f,
			RecoveryBlockedSeconds = 0.25f,
			HeavyWindupSeconds = 1.15f,
			HeavyActiveSeconds = 0.25f,
			HeavyRecoverySeconds = 0.85f,
			RecoveryBlockedHeavySeconds = 0.5f,
			HeavyDamageMultiplier = 1.5f,
			HitStunSeconds = 0.4f,
			HeavyHitStunSeconds = 0.75f,
			HeavyBlockStunSeconds = 0.6f,
			RiposteWindupSeconds = 0.65f,
			RiposteRecoverySeconds = 0.5f,
			ReachForwardMeters = 2.11f,
			ReachLateralMeters = 1.94f,
			StaminaCost = 10f,
			StaminaHeavyCost = 15f,
			WindupScaleLeft = 1f,
			WindupScaleRight = 0.9f,
			WindupScaleOverhead = 1.15f,
		};

		yield return new MeleeWeaponClassData
		{
			ClassId = "trainingDummy",
			DisplayName = "Training Dummy",
			WindupSeconds = 0.6f,
			ActiveSeconds = 0.2f,
			RecoverySeconds = 0.5f,
			RecoveryBlockedSeconds = 0.2f,
			HeavyWindupSeconds = 0.9f,
			HeavyActiveSeconds = 0.25f,
			HeavyRecoverySeconds = 0.75f,
			RecoveryBlockedHeavySeconds = 0.4f,
			HeavyDamageMultiplier = 1.5f,
			HitStunSeconds = 0.4f,
			HeavyHitStunSeconds = 0.75f,
			HeavyBlockStunSeconds = 0.6f,
			RiposteWindupSeconds = 0.5f,
			RiposteRecoverySeconds = 0.4f,
			ReachForwardMeters = 1.71f,
			ReachLateralMeters = 1.71f,
			StaminaCost = 9f,
			StaminaHeavyCost = 13f,
		};

		yield return new MeleeWeaponClassData
		{
			ClassId = "dagger",
			DisplayName = "Dagger",
			WindupSeconds = 0.45f,
			ActiveSeconds = 0.15f,
			RecoverySeconds = 0.35f,
			RecoveryBlockedSeconds = 0.15f,
			HeavyWindupSeconds = 0.7f,
			HeavyActiveSeconds = 0.15f,
			HeavyRecoverySeconds = 0.55f,
			RecoveryBlockedHeavySeconds = 0.3f,
			HeavyDamageMultiplier = 1.5f,
			HitStunSeconds = 0.2f,
			HeavyHitStunSeconds = 0.65f,
			HeavyBlockStunSeconds = 0.5f,
			RiposteWindupSeconds = 0.35f,
			RiposteRecoverySeconds = 0.3f,
			ReachForwardMeters = 1.05f,
			ReachLateralMeters = 0.97f,
			StaminaCost = 7f,
			StaminaHeavyCost = 11f,
			WindupScaleLeft = 0.9f,
			WindupScaleRight = 1f,
			WindupScaleOverhead = 1.15f,
			LightStunProtectionSeconds = 1f,
		};
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class MeleeWeaponClassesFile
	{
		public List<MeleeWeaponClassData> Classes { get; set; } = new();
	}
}
