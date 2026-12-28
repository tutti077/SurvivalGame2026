using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>A tint an upgrade puts on some of the ship's renderers (a cosmetic: dyed sails, a tarred hull).</summary>
public sealed class ShipUpgradeTint
{
	/// <summary>Names of the vehicle's child objects whose own <see cref="ModelRenderer"/> takes the tint (not their children).</summary>
	[JsonPropertyName( "objects" )] public List<string> Objects { get; set; } = new();
	/// <summary>"r,g,b" or "r,g,b,a", 0-1. Alpha is kept at 1 (a tint below 1 moves a renderer into the translucent pass).</summary>
	[JsonPropertyName( "color" )] public string Color { get; set; } = "1,1,1";
}

/// <summary>
/// One ship upgrade (<c>Assets/data/ship_upgrades.json</c>). Bought once on the Upgrades tab of a hull-net vehicle's storage
/// (the Skiff), paid from the buyer's inventory on the host, kept with the vehicle in the world save.
/// </summary>
public sealed class ShipUpgradeDefinition
{
	[JsonPropertyName( "id" )] public string Id { get; set; } = string.Empty;
	[JsonPropertyName( "displayName" )] public string DisplayName { get; set; } = string.Empty;
	/// <summary>One short line under the name ("+8 hold slots, raised sides").</summary>
	[JsonPropertyName( "description" )] public string Description { get; set; } = string.Empty;
	/// <summary>"functional" or "cosmetic" (only shown as a tag on the row).</summary>
	[JsonPropertyName( "kind" )] public string Kind { get; set; } = "functional";
	/// <summary>Another upgrade's id that must be owned first (Even Bigger Hull needs Bigger Hull); empty = none.</summary>
	[JsonPropertyName( "requires" )] public string Requires { get; set; } = string.Empty;
	[JsonPropertyName( "costs" )] public List<BuildPieceCost> Costs { get; set; } = new();

	/// <summary>Hold slots with this upgrade (0 = no change). The largest of the owned upgrades wins.</summary>
	[JsonPropertyName( "holdSlots" )] public int HoldSlots { get; set; }
	/// <summary>Hold columns with <see cref="HoldSlots"/> (0 = keep the prefab's).</summary>
	[JsonPropertyName( "holdColumns" )] public int HoldColumns { get; set; }
	/// <summary>Top speed (straight and in a turn) and acceleration multiplier. Owned upgrades multiply together.</summary>
	[JsonPropertyName( "speedMultiplier" )] public float SpeedMultiplier { get; set; } = 1f;
	/// <summary>Hover height multiplier (the crank hull's one cruise height, and the platform's min / max).</summary>
	[JsonPropertyName( "hoverMultiplier" )] public float HoverMultiplier { get; set; } = 1f;
	/// <summary>How much faster the hand crank brings the rotor to speed (2 = half the seconds, the handle turns twice as fast).</summary>
	[JsonPropertyName( "crankMultiplier" )] public float CrankMultiplier { get; set; } = 1f;

	/// <summary>
	/// Which ships sell it (<see cref="Vehicle.ShipUpgradeSet"/>: "skiff", "barge"). Empty = the Skiff only, so the rows written
	/// before the Barge (2026-12-28) stay the Skiff's.
	/// </summary>
	[JsonPropertyName( "ships" )] public List<string> Ships { get; set; } = new();

	/// <summary>Child objects (by name, anywhere under the vehicle) switched on while owned: the upgrade's look.</summary>
	[JsonPropertyName( "show" )] public List<string> Show { get; set; } = new();
	/// <summary>Child objects switched off while owned.</summary>
	[JsonPropertyName( "hide" )] public List<string> Hide { get; set; } = new();
	[JsonPropertyName( "tint" )] public ShipUpgradeTint Tint { get; set; }

	public bool IsCosmetic => string.Equals( Kind, "cosmetic", StringComparison.OrdinalIgnoreCase );

	/// <summary>Is it sold on ships of upgrade set <paramref name="ship"/>?</summary>
	public bool AppliesTo( string ship )
	{
		var set = string.IsNullOrWhiteSpace( ship ) ? ShipUpgradeCatalog.DefaultShip : ship.Trim();
		if ( Ships is null || Ships.Count == 0 )
			return string.Equals( set, ShipUpgradeCatalog.DefaultShip, StringComparison.OrdinalIgnoreCase );
		foreach ( var s in Ships )
		{
			if ( string.Equals( s?.Trim(), set, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}

	/// <summary>The tint as a colour (alpha forced to 1); null when the upgrade has none.</summary>
	public Color? TintColor => Tint is null ? null : ShipUpgradeCatalog.ParseRgb( Tint.Color );
}

/// <summary>
/// <c>Assets/data/ship_upgrades.json</c>: the Skiff's upgrades (Mark 2026-12-16, Game doc: "under the upgrades tab we can pay
/// more resources to add upgrades to our ship which will change how it looks. Some will be cosmetic, others functional. The
/// list of functional upgrades is: Bigger hull, Even bigger hull, Faster movement, Higher hover distance, faster hand
/// crank"). File order is the order on the Upgrades tab. Hot-reloads through <see cref="TuningDataReload"/>.
/// </summary>
public static class ShipUpgradeCatalog
{
	const string FilePath = "data/ship_upgrades.json";

	/// <summary>The ship an upgrade row with no "ships" belongs to.</summary>
	public const string DefaultShip = "skiff";

	static readonly List<ShipUpgradeDefinition> _all = new();
	static readonly Dictionary<string, ShipUpgradeDefinition> _byId = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;

	/// <summary>Bumped on every (re)load so a vehicle re-applies its upgrades' effects.</summary>
	public static int Revision { get; private set; }

	public static IReadOnlyList<ShipUpgradeDefinition> All
	{
		get
		{
			EnsureLoaded();
			return _all;
		}
	}

	public static bool TryGet( string id, out ShipUpgradeDefinition upgrade )
	{
		EnsureLoaded();
		upgrade = null;
		return !string.IsNullOrWhiteSpace( id ) && _byId.TryGetValue( id.Trim(), out upgrade );
	}

	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		Revision++;
		_all.Clear();
		_byId.Clear();

		string json = null;
		foreach ( var path in new[] { FilePath, "assets/" + FilePath, "/" + FilePath } )
		{
			try
			{
				// Do NOT gate on FileExists — it returns false on joining clients while ReadAllText still works.
				json = FileSystem.Mounted.ReadAllText( path );
			}
			catch
			{
				json = null;
			}

			if ( !string.IsNullOrWhiteSpace( json ) )
				break;
		}

		if ( string.IsNullOrWhiteSpace( json ) )
		{
			Log.Warning( $"[ShipUpgradeCatalog] {FilePath} not found — ships have no upgrades." );
			return;
		}

		try
		{
			var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
			var file = JsonSerializer.Deserialize<ShipUpgradeFile>( json, options );
			if ( file?.Upgrades is null )
				return;

			foreach ( var upgrade in file.Upgrades )
			{
				if ( upgrade is null || string.IsNullOrWhiteSpace( upgrade.Id ) )
					continue;

				upgrade.Id = upgrade.Id.Trim();
				if ( _byId.ContainsKey( upgrade.Id ) )
				{
					Log.Warning( $"[ShipUpgradeCatalog] duplicate upgrade id '{upgrade.Id}' — the first one is kept." );
					continue;
				}

				if ( string.IsNullOrWhiteSpace( upgrade.DisplayName ) )
					upgrade.DisplayName = upgrade.Id;
				upgrade.Costs ??= new List<BuildPieceCost>();
				foreach ( var cost in upgrade.Costs )
				{
					if ( cost is not null )
						cost.ResourceId = ResourceCatalog.NormalizeResourceId( cost.ResourceId );
				}
				upgrade.Ships ??= new List<string>();
				upgrade.Show ??= new List<string>();
				upgrade.Hide ??= new List<string>();
				upgrade.SpeedMultiplier = upgrade.SpeedMultiplier > 0f ? upgrade.SpeedMultiplier : 1f;
				upgrade.HoverMultiplier = upgrade.HoverMultiplier > 0f ? upgrade.HoverMultiplier : 1f;
				upgrade.CrankMultiplier = upgrade.CrankMultiplier > 0f ? upgrade.CrankMultiplier : 1f;
				upgrade.HoldSlots = Math.Max( 0, upgrade.HoldSlots );
				upgrade.HoldColumns = Math.Max( 0, upgrade.HoldColumns );

				_all.Add( upgrade );
				_byId[upgrade.Id] = upgrade;
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[ShipUpgradeCatalog] failed to parse {FilePath}: {e.Message}" );
		}
	}

	/// <summary>"r,g,b[,a]" (0-1, invariant culture) as an opaque colour; white when it does not parse.</summary>
	public static Color ParseRgb( string text )
	{
		if ( string.IsNullOrWhiteSpace( text ) )
			return Color.White;

		var parts = text.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
		if ( parts.Length < 3 )
			return Color.White;

		var c = new float[3];
		for ( var i = 0; i < 3; i++ )
		{
			if ( !float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out c[i] ) )
				return Color.White;
		}

		return new Color( Math.Clamp( c[0], 0f, 4f ), Math.Clamp( c[1], 0f, 4f ), Math.Clamp( c[2], 0f, 4f ), 1f );
	}

	sealed class ShipUpgradeFile
	{
		[JsonPropertyName( "upgrades" )] public List<ShipUpgradeDefinition> Upgrades { get; set; } = new();
	}
}
