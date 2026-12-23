using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>One furnace smelt: <see cref="InputAmount"/> of <see cref="Input"/> becomes <see cref="OutputAmount"/> of <see cref="Output"/> every <see cref="Seconds"/> seconds.</summary>
public sealed class FurnaceSmelt
{
	[JsonPropertyName( "input" )] public string Input { get; set; } = string.Empty;
	[JsonPropertyName( "inputAmount" )] public int InputAmount { get; set; } = 2;
	[JsonPropertyName( "output" )] public string Output { get; set; } = string.Empty;
	[JsonPropertyName( "outputAmount" )] public int OutputAmount { get; set; } = 1;
	[JsonPropertyName( "seconds" )] public float Seconds { get; set; } = 10f;
}

/// <summary>
/// <c>Assets/data/furnace.json</c>: what a <see cref="Furnace"/> smelts, how much ore it holds and how long an ingot takes
/// (Mark 2026-12-23: "Not a standby station, more like the drying rack, tells you how many in use, 3/20, etc"; the Game
/// sheet: Iron Ingot, Furnace, 2 iron ore). Loaded once; every item with a row here counts as ore the furnace takes.
/// </summary>
public static class FurnaceCatalog
{
	const string FilePath = "data/furnace.json";

	public const int DefaultCapacity = 20;

	static readonly List<FurnaceSmelt> _smelts = new();
	static readonly Dictionary<string, FurnaceSmelt> _byInput = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;
	static int _capacity = DefaultCapacity;
	static int _outputCapacity = DefaultCapacity;

	/// <summary>Ore units one furnace holds (the "3/20" on its prompt).</summary>
	public static int Capacity
	{
		get
		{
			EnsureLoaded();
			return _capacity;
		}
	}

	/// <summary>Finished outputs a furnace keeps before it stops smelting.</summary>
	public static int OutputCapacity
	{
		get
		{
			EnsureLoaded();
			return _outputCapacity;
		}
	}

	public static IReadOnlyList<FurnaceSmelt> Smelts
	{
		get
		{
			EnsureLoaded();
			return _smelts;
		}
	}

	/// <summary>The smelt row for an ore id (a variant id is read as its base item).</summary>
	public static bool TryGetSmelt( string inputId, out FurnaceSmelt smelt )
	{
		EnsureLoaded();
		smelt = null;
		if ( string.IsNullOrWhiteSpace( inputId ) )
			return false;
		return _byInput.TryGetValue( ResourceCatalog.BaseId( inputId ), out smelt );
	}

	/// <summary>Re-read <c>data/furnace.json</c> (TuningDataReload: the tuning editor saved it).</summary>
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
		_smelts.Clear();
		_byInput.Clear();
		_capacity = DefaultCapacity;
		_outputCapacity = DefaultCapacity;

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
			Log.Warning( $"[FurnaceCatalog] {FilePath} not found — the furnace smelts nothing." );
			return;
		}

		try
		{
			var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
			var file = JsonSerializer.Deserialize<FurnaceFile>( json, options );
			if ( file is null )
				return;

			_capacity = Math.Max( 1, file.Capacity );
			_outputCapacity = Math.Max( 1, file.OutputCapacity );
			if ( file.Smelts is null )
				return;

			foreach ( var smelt in file.Smelts )
			{
				if ( smelt is null || string.IsNullOrWhiteSpace( smelt.Input ) || string.IsNullOrWhiteSpace( smelt.Output ) )
					continue;

				smelt.Input = ResourceCatalog.NormalizeResourceId( smelt.Input );
				smelt.Output = ResourceCatalog.NormalizeResourceId( smelt.Output );
				smelt.InputAmount = Math.Max( 1, smelt.InputAmount );
				smelt.OutputAmount = Math.Max( 1, smelt.OutputAmount );
				smelt.Seconds = Math.Max( 0.1f, smelt.Seconds );
				_smelts.Add( smelt );
				_byInput[smelt.Input] = smelt;
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[FurnaceCatalog] failed to parse {FilePath}: {e.Message}" );
		}
	}

	sealed class FurnaceFile
	{
		[JsonPropertyName( "capacity" )] public int Capacity { get; set; } = DefaultCapacity;
		[JsonPropertyName( "outputCapacity" )] public int OutputCapacity { get; set; } = DefaultCapacity;
		[JsonPropertyName( "smelts" )] public List<FurnaceSmelt> Smelts { get; set; } = new();
	}
}
