using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// One buff / debuff definition from <c>data/status_effects.json</c>. Every modifier is a stat
/// change the pawn feels while the effect is active; a zero field means "no change".
/// </summary>
public sealed class StatusEffectData
{
	public string Id { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	/// <summary>Flavour line (what it is, how to end it). Data only today - the HUD square shows the name and seconds.</summary>
	public string Description { get; set; } = string.Empty;
	/// <summary>Project-relative icon (e.g. <c>ui/status/rested.png</c>).</summary>
	public string Icon { get; set; } = string.Empty;
	/// <summary>Slot tint behind the icon, "r,g,b[,a]" in 0–1.</summary>
	public string FallbackColor { get; set; } = "0.5,0.5,0.5,1";
	/// <summary>True = buff (green frame on the HUD square), false = debuff (red frame).</summary>
	public bool IsBuff { get; set; } = true;

	/// <summary>Percent change to max health (20 = +20%).</summary>
	public float MaxHealthPercent { get; set; }
	/// <summary>Percent change to max stamina.</summary>
	public float MaxStaminaPercent { get; set; }
	/// <summary>Percent change to how long eaten food lasts (20 = food buffs last 20% longer).</summary>
	public float FoodDurationPercent { get; set; }
	/// <summary>Health per second while active (negative = damage over time).</summary>
	public float HealthPerSecond { get; set; }
	/// <summary>Stamina per second while active.</summary>
	public float StaminaPerSecond { get; set; }

	/// <summary>
	/// How long the effect lasts when the source does not say (a campfire, a fire arrow). Sources that time it
	/// themselves (a trap's hold, the wet dry-off) pass their own seconds.
	/// </summary>
	public float DefaultSeconds { get; set; } = 5f;
	/// <summary>
	/// Damage per second dealt to anything that has the effect - players, animals, raiders - through its
	/// <see cref="DamageReceiver"/>, credited to whoever applied it (<see cref="StatusEffectTicker"/>). Players take it
	/// without armor. Unlike <see cref="HealthPerSecond"/>, which only moves a player's own pool.
	/// </summary>
	public float DamagePerSecond { get; set; }
	/// <summary>Getting into water ends the effect (on fire).</summary>
	public bool RemovedByWater { get; set; }
	/// <summary>Sound event played at the target, on every peer, when the effect starts (not on a refresh): the snare snap.</summary>
	public string ApplySound { get; set; } = string.Empty;
}

/// <summary>Loads <c>data/status_effects.json</c>. Adding a buff or debuff is a JSON edit.</summary>
public static class StatusEffectCatalog
{
	const string FilePath = "data/status_effects.json";

	/// <summary>Comfort / shelter buff id (see <see cref="PlayerVitals"/> comfort partial).</summary>
	public const string RestedId = "rested";

	/// <summary>Burning: a lit campfire underfoot, a fire arrow (<see cref="StatusEffects.HostApply"/>).</summary>
	public const string OnFireId = "onFire";

	/// <summary>
	/// Feet caught: the one hold every snare uses - foot trap / bear trap (<see cref="BearTrap"/>), bola
	/// (<see cref="BolaProjectile"/>), Sonic Burst and Medusa Eye. While it runs a player cannot move, jump, roll or
	/// grapple (<see cref="PlayerMovement.IsSnared"/>) and a creature is pinned (<see cref="EntityLocomotion.IsSnared"/>);
	/// the status timer is the hold, so ending the status frees the victim.
	/// </summary>
	public const string SnaredId = "snared";

	static readonly List<StatusEffectData> Effects = new();
	static readonly Dictionary<string, StatusEffectData> ById = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;
	static int _loadedJsonHash;
	// A JSON edit is picked up without a restart (same pattern as EquipmentCatalog): the file is read + hashed at
	// most every JsonChangeCheckSeconds, never per call.
	const float JsonChangeCheckSeconds = 2f;
	static float _lastJsonChangeCheckTime = float.NegativeInfinity;

	public static IReadOnlyList<StatusEffectData> All
	{
		get
		{
			EnsureLoaded();
			return Effects;
		}
	}

	public static void EnsureLoaded()
	{
		if ( _loaded && RealTime.Now - _lastJsonChangeCheckTime < JsonChangeCheckSeconds )
			return;

		_lastJsonChangeCheckTime = RealTime.Now;
		var jsonHash = TryReadJsonHash();
		if ( _loaded && jsonHash == _loadedJsonHash )
			return;

		_loaded = true;
		_loadedJsonHash = jsonHash;
		Effects.Clear();
		ById.Clear();

		if ( !TryLoadFromFile() )
			Log.Warning( "[StatusEffectCatalog] No status_effects.json — buffs / debuffs unavailable." );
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

	public static bool TryGet( string id, out StatusEffectData effect )
	{
		EnsureLoaded();
		effect = null;
		return !string.IsNullOrWhiteSpace( id ) && ById.TryGetValue( id.Trim(), out effect );
	}

	public static Color ResolveFallbackColor( StatusEffectData effect )
	{
		var fallback = new Color( 0.5f, 0.5f, 0.5f );
		if ( effect is null || string.IsNullOrWhiteSpace( effect.FallbackColor ) )
			return fallback;

		var parts = effect.FallbackColor.Split( ',' );
		if ( parts.Length < 3 )
			return fallback;

		if ( !float.TryParse( parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var r )
		     || !float.TryParse( parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var g )
		     || !float.TryParse( parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b ) )
			return fallback;

		var a = 1f;
		if ( parts.Length >= 4 )
			float.TryParse( parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a );

		return new Color( r, g, b, a );
	}

	static bool TryLoadFromFile()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
				return false;

			var json = FileSystem.Mounted.ReadAllText( FilePath );
			var file = JsonSerializer.Deserialize<StatusEffectsFile>( json, JsonOptions );
			if ( file?.Effects is null || file.Effects.Count == 0 )
				return false;

			for ( var i = 0; i < file.Effects.Count; i++ )
			{
				var entry = file.Effects[i];
				if ( entry is null || string.IsNullOrWhiteSpace( entry.Id ) )
					continue;

				entry.Id = entry.Id.Trim();
				Effects.Add( entry );
				ById[entry.Id] = entry;
			}

			return Effects.Count > 0;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[StatusEffectCatalog] Failed to load {FilePath}: {ex.Message}" );
			return false;
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class StatusEffectsFile
	{
		public List<StatusEffectData> Effects { get; set; } = new();
	}
}
