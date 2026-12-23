using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>One process of a <see cref="CraftingSlotStation"/>: an input item in a slot becomes <see cref="OutputAmount"/> of <see cref="Output"/> after <see cref="Hours"/> game-clock hours.</summary>
public sealed class CraftingSlotProcess
{
	[JsonPropertyName( "input" )] public string Input { get; set; } = string.Empty;
	[JsonPropertyName( "output" )] public string Output { get; set; } = string.Empty;
	[JsonPropertyName( "outputAmount" )] public int OutputAmount { get; set; } = 1;
	[JsonPropertyName( "hours" )] public float Hours { get; set; } = 6f;
}

/// <summary>How an item sits in its slot.</summary>
public enum CraftingSlotMount
{
	/// <summary>The item's top touches the anchor; a flat item (a hide) turns to hang as a sheet (drying rack).</summary>
	Hang,
	/// <summary>The item's middle is on the anchor, its long side along the bar (roasting spit).</summary>
	Skewer,
}

/// <summary>One place an item goes on a station, in station-local metres.</summary>
public sealed class CraftingSlotDefinition
{
	[JsonPropertyName( "anchor" )] public float[] Anchor { get; set; }
	[JsonPropertyName( "mount" )] public string MountName { get; set; } = "hang";
	[JsonPropertyName( "size" )] public float[] Size { get; set; }

	[JsonIgnore] public Vector3 AnchorMeters { get; set; }
	[JsonIgnore] public Vector3 SizeMeters { get; set; } = new( 0.4f, 0.5f, 0.7f );
	[JsonIgnore] public CraftingSlotMount Mount { get; set; }

	/// <summary>The box the look has to hit for this slot (station-local metres): under the anchor when hanging, around it on a skewer.</summary>
	[JsonIgnore]
	public Vector3 AreaCentreMeters => Mount == CraftingSlotMount.Hang ? AnchorMeters - Vector3.Up * (SizeMeters.z * 0.5f) : AnchorMeters;
}

/// <summary>One station row of <c>crafting_slot_stations.json</c>.</summary>
public sealed class CraftingSlotStationDefinition
{
	[JsonPropertyName( "id" )] public string Id { get; set; } = string.Empty;
	[JsonPropertyName( "displayName" )] public string DisplayName { get; set; } = string.Empty;
	/// <summary>The word for an item in progress: "drying", "cooking".</summary>
	[JsonPropertyName( "processingWord" )] public string ProcessingWord { get; set; } = "processing";
	/// <summary>&gt; 0: slots only make progress while a lit or fuelled campfire is within this many metres of the station.</summary>
	[JsonPropertyName( "needsLitCampfireMeters" )] public float NeedsLitCampfireMeters { get; set; }
	[JsonPropertyName( "slots" )] public List<CraftingSlotDefinition> Slots { get; set; } = new();
	[JsonPropertyName( "processes" )] public List<CraftingSlotProcess> Processes { get; set; } = new();

	[JsonIgnore] readonly Dictionary<string, CraftingSlotProcess> _byInput = new( StringComparer.OrdinalIgnoreCase );

	public bool TryGetProcess( string inputId, out CraftingSlotProcess process )
	{
		process = null;
		return !string.IsNullOrWhiteSpace( inputId ) && _byInput.TryGetValue( ResourceCatalog.NormalizeResourceId( inputId ), out process );
	}

	public bool AcceptsInput( string itemId ) => TryGetProcess( itemId, out _ );

	internal void Prepare()
	{
		_byInput.Clear();
		Processes ??= new();
		Slots ??= new();
		Processes.RemoveAll( p => p is null || string.IsNullOrWhiteSpace( p.Input ) || string.IsNullOrWhiteSpace( p.Output ) );
		foreach ( var process in Processes )
		{
			process.Input = ResourceCatalog.NormalizeResourceId( process.Input );
			process.Output = ResourceCatalog.NormalizeResourceId( process.Output );
			process.OutputAmount = Math.Max( 1, process.OutputAmount );
			process.Hours = Math.Max( 0.01f, process.Hours );
			_byInput[process.Input] = process;
		}

		Slots.RemoveAll( s => s is null );
		foreach ( var slot in Slots )
		{
			slot.AnchorMeters = ToVector( slot.Anchor, Vector3.Zero );
			var size = ToVector( slot.Size, new Vector3( 0.4f, 0.5f, 0.7f ) );
			slot.SizeMeters = new Vector3( Math.Max( 0.05f, size.x ), Math.Max( 0.05f, size.y ), Math.Max( 0.05f, size.z ) );
			slot.Mount = string.Equals( slot.MountName, "skewer", StringComparison.OrdinalIgnoreCase ) ? CraftingSlotMount.Skewer : CraftingSlotMount.Hang;
		}

		if ( string.IsNullOrWhiteSpace( DisplayName ) )
			DisplayName = Id;
		if ( string.IsNullOrWhiteSpace( ProcessingWord ) )
			ProcessingWord = "processing";
	}

	static Vector3 ToVector( float[] values, Vector3 fallback ) =>
		values is { Length: >= 3 } ? new Vector3( values[0], values[1], values[2] ) : fallback;
}

/// <summary>
/// <c>Assets/data/crafting_slot_stations.json</c>: every physical crafting station (Mark 2026-12-17: "objects must go into
/// places and be on things"): its slots (where items go on the model) and what each input turns into, and how long it
/// takes. Loaded once; a new cooking station is a JSON row plus a <see cref="CraftingSlotStation"/> on its prefab.
/// </summary>
public static class CraftingSlotStationCatalog
{
	const string FilePath = "data/crafting_slot_stations.json";

	static readonly Dictionary<string, CraftingSlotStationDefinition> _byId = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;

	public static bool TryGet( string stationId, out CraftingSlotStationDefinition definition )
	{
		EnsureLoaded();
		definition = null;
		return !string.IsNullOrWhiteSpace( stationId ) && _byId.TryGetValue( stationId, out definition );
	}

	/// <summary>Re-read <c>data/crafting_slot_stations.json</c> (TuningDataReload: the tuning editor saved it).</summary>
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
			Log.Warning( $"[CraftingSlotStationCatalog] {FilePath} not found — the drying rack and roasting spit process nothing." );
			return;
		}

		try
		{
			var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
			var file = JsonSerializer.Deserialize<StationFile>( json, options );
			if ( file?.Stations is null )
				return;

			foreach ( var station in file.Stations )
			{
				if ( station is null || string.IsNullOrWhiteSpace( station.Id ) )
					continue;

				station.Prepare();
				_byId[station.Id] = station;
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[CraftingSlotStationCatalog] failed to parse {FilePath}: {e.Message}" );
		}
	}

	sealed class StationFile
	{
		[JsonPropertyName( "stations" )] public List<CraftingSlotStationDefinition> Stations { get; set; } = new();
	}
}
