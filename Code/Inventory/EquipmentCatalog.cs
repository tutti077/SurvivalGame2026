using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>Loads equipment profiles from <c>data/equipment_profiles.json</c>.</summary>
public static class EquipmentCatalog
{
	const string EquipmentProfilesFilePath = "data/equipment_profiles.json";

	static readonly List<EquipmentProfileData> Profiles = new();
	static readonly Dictionary<string, EquipmentProfileData> ByResourceId =
		new( StringComparer.OrdinalIgnoreCase );

	static bool _loaded;
	static int _loadedJsonHash;
	// A JSON edit is picked up without a restart, but the file is read + hashed at most every JsonChangeCheckSeconds —
	// never per call. HasGrappleEquipped → TryGet runs every frame from the HUD; the per-call hash was 1.1 ms a
	// frame and ~36 MB/s of string garbage with the pawn standing (perf_suite, 2026-10-20).
	const float JsonChangeCheckSeconds = 2f;
	static float _lastJsonChangeCheckTime = float.NegativeInfinity;

	public static IReadOnlyList<EquipmentProfileData> All
	{
		get
		{
			EnsureLoaded();
			return Profiles;
		}
	}

	public static void ForceReload()
	{
		_loaded = false;
		_loadedJsonHash = 0;
		ReloadFromDisk();
	}

	public static void EnsureLoaded()
	{
		if ( _loaded && RealTime.Now - _lastJsonChangeCheckTime < JsonChangeCheckSeconds )
			return;

		_lastJsonChangeCheckTime = RealTime.Now;
		var jsonHash = TryReadJsonHash();
		if ( _loaded && jsonHash == _loadedJsonHash )
			return;

		ReloadFromDisk();
	}

	static void ReloadFromDisk()
	{
		var jsonHash = TryReadJsonHash();
		_loaded = true;
		_loadedJsonHash = jsonHash;
		Profiles.Clear();
		ByResourceId.Clear();

		if ( !TryLoadFromFile() )
		{
			Profiles.AddRange( CreateFallbackProfiles() );
			RebuildLookup();
			Log.Warning( "[EquipmentCatalog] Using built-in fallback equipment profiles." );
		}

		EnsureRequiredProfiles();
	}

	/// <summary>True when a profile marks this held model's cutting edge as the side opposite the one its mesh suggests
	/// (<c>heldEdgeFlip</c>). Asked once per model by <see cref="HeldModelFit.FromModel"/>.</summary>
	public static bool HeldEdgeFlipped( string modelPath )
	{
		if ( string.IsNullOrWhiteSpace( modelPath ) )
			return false;
		EnsureLoaded();
		// Read from the profiles themselves, not a second cache: a set filled only on load stayed empty after a hotload
		// added it (the JSON hash had not changed), and the bone sword was held by its back (2026-12-09).
		modelPath = modelPath.Trim();
		for ( var i = 0; i < Profiles.Count; i++ )
		{
			var entry = Profiles[i];
			if ( entry is not null && entry.HeldEdgeFlip && !string.IsNullOrWhiteSpace( entry.HeldModel )
			     && string.Equals( entry.HeldModel.Trim(), modelPath, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	public static bool TryGet( string resourceId, out EquipmentProfileData profile )
	{
		EnsureLoaded();
		profile = null;
		if ( string.IsNullOrWhiteSpace( resourceId ) )
			return false;

		resourceId = ResourceCatalog.BaseId( resourceId );
		return ByResourceId.TryGetValue( resourceId, out profile );
	}

	public static EquippedItemActions GetActions( string resourceId )
	{
		if ( !TryGet( resourceId, out var profile ) || profile.Actions is null )
			return EquippedItemActions.None;

		var actions = EquippedItemActions.None;
		for ( var i = 0; i < profile.Actions.Count; i++ )
		{
			if ( TryParseAction( profile.Actions[i], out var flag ) )
				actions |= flag;
		}

		return actions;
	}

	public static bool HasAction( string resourceId, EquippedItemActions action )
	{
		if ( action == EquippedItemActions.None )
			return false;

		return ( GetActions( resourceId ) & action ) == action;
	}

	public static bool TryParseSlot( string value, out EquipmentSlot slot )
	{
		slot = default;
		if ( string.IsNullOrWhiteSpace( value ) )
			return false;

		value = value.Trim();
		if ( Enum.TryParse( value, ignoreCase: true, out slot ) )
			return true;

		// equipment_profiles.json uses camelCase ("mainHand") — keep an explicit map so tools
		// are never dropped as "not a MainHand item" if Enum.TryParse quirks show up.
		switch ( value.Replace( "_", string.Empty ).ToLowerInvariant() )
		{
			case "mainhand":
			case "main":
				slot = EquipmentSlot.MainHand;
				return true;
			case "offhand":
			case "off":
				slot = EquipmentSlot.OffHand;
				return true;
			case "head":
				slot = EquipmentSlot.Head;
				return true;
			case "chest":
				slot = EquipmentSlot.Chest;
				return true;
			case "arms":
				slot = EquipmentSlot.Arms;
				return true;
			case "hands":
				slot = EquipmentSlot.Hands;
				return true;
			case "legs":
				slot = EquipmentSlot.Legs;
				return true;
			case "feet":
				slot = EquipmentSlot.Feet;
				return true;
			case "backpack":
			case "pack":
				slot = EquipmentSlot.Backpack;
				return true;
			case "grapple":
			case "hook":
				slot = EquipmentSlot.Grapple;
				return true;
			case "wingsuit":
			case "wing":
				slot = EquipmentSlot.Wingsuit;
				return true;
			case "cloak":
			case "cape":
				slot = EquipmentSlot.Cloak;
				return true;
			default:
				return false;
		}
	}

	/// <summary><c>armorWeight</c> JSON value → band. Unknown / empty = <see cref="ArmorWeightClass.None"/>.</summary>
	public static ArmorWeightClass ParseArmorWeight( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) )
			return ArmorWeightClass.None;

		switch ( value.Trim().ToLowerInvariant() )
		{
			case "light":
				return ArmorWeightClass.Light;
			case "medium":
				return ArmorWeightClass.Medium;
			case "heavy":
				return ArmorWeightClass.Heavy;
			default:
				return ArmorWeightClass.None;
		}
	}

	/// <summary>Armor points this profile adds while worn (0 for weapons / tools / unarmoured items).</summary>
	public static float GetArmor( EquipmentProfileData profile ) =>
		profile?.StatModifiers is { } stats ? Math.Max( 0f, stats.Armor ) : 0f;

	/// <summary>Weapons/tools that live on the hotbar and mirror into MainHand — not paperdoll storage.</summary>
	public static bool IsHotbarMainHandItem( EquipmentProfileData profile ) =>
		profile is not null && IsSlotAllowed( profile, EquipmentSlot.MainHand );

	/// <summary>Hotbar items that mirror into OffHand (allowed there, not in the main hand). No item uses this since the shields were removed (2026-12-06).</summary>
	public static bool IsHotbarOffHandItem( EquipmentProfileData profile ) =>
		profile is not null && IsSlotAllowed( profile, EquipmentSlot.OffHand ) && !IsSlotAllowed( profile, EquipmentSlot.MainHand );

	/// <summary>Anything the hotbar equips into a hand (main or off) — never paperdoll storage.</summary>
	public static bool IsHotbarHandItem( EquipmentProfileData profile ) =>
		IsHotbarMainHandItem( profile ) || IsHotbarOffHandItem( profile );

	/// <summary>True when the resource is a hotbar offhand item; false for empty / unknown ids.</summary>
	public static bool IsHotbarOffHandResource( string resourceId ) =>
		TryGet( resourceId, out var profile ) && IsHotbarOffHandItem( profile );

	public static EquipmentSlot GetPrimarySlot( EquipmentProfileData profile )
	{
		if ( profile is null )
			return EquipmentSlot.MainHand;

		if ( TryParseSlot( profile.Slot, out var slot ) )
			return slot;

		return EquipmentSlot.MainHand;
	}

	public static bool IsSlotAllowed( EquipmentProfileData profile, EquipmentSlot slot )
	{
		if ( profile is null )
			return false;

		if ( profile.AllowedSlots is null || profile.AllowedSlots.Count == 0 )
			return GetPrimarySlot( profile ) == slot;

		for ( var i = 0; i < profile.AllowedSlots.Count; i++ )
		{
			if ( TryParseSlot( profile.AllowedSlots[i], out var allowed ) && allowed == slot )
				return true;
		}

		return false;
	}

	static bool TryParseAction( string value, out EquippedItemActions action )
	{
		action = EquippedItemActions.None;
		if ( string.IsNullOrWhiteSpace( value ) )
			return false;

		return Enum.TryParse( value, ignoreCase: true, out action );
	}

	static int TryReadJsonHash()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( EquipmentProfilesFilePath ) )
				return 0;

			return StringComparer.Ordinal.GetHashCode( FileSystem.Mounted.ReadAllText( EquipmentProfilesFilePath ) );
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
			if ( !FileSystem.Mounted.FileExists( EquipmentProfilesFilePath ) )
				return false;

			var json = FileSystem.Mounted.ReadAllText( EquipmentProfilesFilePath );
			var file = JsonSerializer.Deserialize<EquipmentProfilesFile>( json, JsonOptions );
			if ( file?.Profiles is null || file.Profiles.Count == 0 )
				return false;

			for ( var i = 0; i < file.Profiles.Count; i++ )
			{
				var entry = file.Profiles[i];
				if ( entry is null || string.IsNullOrWhiteSpace( entry.ResourceId ) )
					continue;

				Profiles.Add( entry );
			}

			if ( Profiles.Count == 0 )
				return false;

			RebuildLookup();
			return true;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[EquipmentCatalog] Failed to load {EquipmentProfilesFilePath}: {ex.Message}" );
			return false;
		}
	}

	static void RebuildLookup()
	{
		ByResourceId.Clear();
		for ( var i = 0; i < Profiles.Count; i++ )
		{
			var entry = Profiles[i];
			if ( entry is null || string.IsNullOrWhiteSpace( entry.ResourceId ) )
				continue;
			entry.ResourceId = ResourceCatalog.NormalizeResourceId( entry.ResourceId );
			ByResourceId[entry.ResourceId] = entry;

			// Hand items (MainHand tools, OffHand items) must stay selectable from the hotbar even if JSON omitted the flag.
			if ( IsSlotAllowed( entry, EquipmentSlot.MainHand ) || IsSlotAllowed( entry, EquipmentSlot.OffHand ) )
				entry.HotbarEquipable = true;
			else if ( GetPrimarySlot( entry ) == EquipmentSlot.Grapple
			          || GetPrimarySlot( entry ) == EquipmentSlot.Wingsuit )
				entry.HotbarEquipable = false;
		}
	}

	/// <summary>
	/// Upsert built-in profiles so craft ids (build_hammer, basic_wingsuit, …) always resolve
	/// even if mounted JSON is stale or missing a row.
	/// </summary>
	static void EnsureRequiredProfiles()
	{
		foreach ( var fallback in CreateFallbackProfiles() )
		{
			if ( fallback is null || string.IsNullOrWhiteSpace( fallback.ResourceId ) )
				continue;

			var id = ResourceCatalog.NormalizeResourceId( fallback.ResourceId );
			fallback.ResourceId = id;

			if ( ByResourceId.TryGetValue( id, out var existing ) && existing is not null )
			{
				if ( IsSlotAllowed( fallback, EquipmentSlot.MainHand )
				     || GetPrimarySlot( fallback ) == EquipmentSlot.MainHand )
				{
					existing.HotbarEquipable = true;
				}

				if ( string.IsNullOrWhiteSpace( existing.Slot ) )
					existing.Slot = fallback.Slot;
				if ( existing.AllowedSlots is null || existing.AllowedSlots.Count == 0 )
					existing.AllowedSlots = fallback.AllowedSlots;
				if ( existing.Actions is null || existing.Actions.Count == 0 )
					existing.Actions = fallback.Actions;
				if ( string.IsNullOrWhiteSpace( existing.ToolPrefab ) )
					existing.ToolPrefab = fallback.ToolPrefab;
				continue;
			}

			Profiles.Add( fallback );
			ByResourceId[id] = fallback;
		}

		RebuildLookup();
	}

	static IEnumerable<EquipmentProfileData> CreateFallbackProfiles()
	{
		yield return new EquipmentProfileData
		{
			ResourceId = "club_wood",
			DisplayName = "Wooden Club",
			Slot = "mainHand",
			AllowedSlots = { "mainHand" },
			Actions = { "PrimaryMelee", "Block" },
			HotbarEquipable = true,
		};

		yield return new EquipmentProfileData
		{
			ResourceId = "build_hammer",
			DisplayName = "Build Hammer",
			Slot = "mainHand",
			AllowedSlots = { "mainHand" },
			Actions = { "BuildHammer" },
			HotbarEquipable = true,
			ToolPrefab = "prefabs/tools/build_hammer_tool.prefab",
		};

		yield return new EquipmentProfileData
		{
			ResourceId = "basic_hook",
			DisplayName = "Basic Grapple",
			Slot = "grapple",
			AllowedSlots = { "grapple" },
			Actions = { "Grapple" },
			HotbarEquipable = false,
			GrappleMaxRangeMeters = 60f,
			GrappleHardMaxLengthMeters = 60f,
			GrappleRetractMetersPerSecond = 8f,
			GrappleAttachStaminaCost = 0f,
			GrappleAirborneStaminaPerSecond = 3f,
			GrappleNoInputSwingLossPerSecond = 0.35f,
		};

		yield return new EquipmentProfileData
		{
			ResourceId = "basic_wingsuit",
			DisplayName = "Basic Wingsuit",
			Slot = "wingsuit",
			AllowedSlots = { "wingsuit", "wing" },
			Actions = { "Wingsuit" },
			HotbarEquipable = false,
		};

		yield return new EquipmentProfileData
		{
			ResourceId = "axe_stone",
			DisplayName = "Stone Axe",
			Slot = "mainHand",
			AllowedSlots = { "mainHand" },
			Actions = { "PrimaryMelee" },
			HotbarEquipable = true,
			HarvestToolType = "Axe",
			HarvestToolTier = 0,
		};

		yield return new EquipmentProfileData
		{
			ResourceId = "fishing_rod",
			DisplayName = "Iron Fishing Rod", // Mark 2026-12-23 Items tab
			Slot = "mainHand",
			AllowedSlots = { "mainHand" },
			Actions = { "Fish" },
			HotbarEquipable = true,
		};

		yield return new EquipmentProfileData
		{
			ResourceId = "basic_bow",
			DisplayName = "Simple Bow",
			Slot = "mainHand",
			AllowedSlots = { "mainHand" },
			Actions = { "PrimaryRanged" },
			TwoHanded = true,
			HotbarEquipable = true,
			AmmoType = "bow",
			StatModifiers = new EquipmentStatModifiersData { Damage = 10f },
		};
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class EquipmentProfilesFile
	{
		public List<EquipmentProfileData> Profiles { get; set; } = new();
	}
}
