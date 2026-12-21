using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// One row of <c>data/boss_sites.json</c> (Mark 2026-12-21: "Yes I want a fixed spawn ... I want many spawns per map, like
/// 10"): a boss from <c>bosses.json</c> standing at <see cref="Count"/> fixed spots of its biome, planned from the world seed
/// (<see cref="BossSites"/>).
/// </summary>
public sealed class BossSiteData
{
	/// <summary>The <c>bosses.json</c> id that stands at these spots.</summary>
	public string BossId { get; set; } = string.Empty;
	/// <summary>A <see cref="TerrainPreviewBiomeId"/> name: every spot lies in this biome.</summary>
	public string Biome { get; set; } = "CloverHills";
	/// <summary>How many spots a world gets (fewer only when the biome cannot fit them at <see cref="MinSpacingMeters"/>).</summary>
	public int Count { get; set; } = 10;
	/// <summary>No two spots closer than this (metres).</summary>
	public float MinSpacingMeters { get; set; } = 1000f;
	/// <summary>In-game days a killed spot stays empty before its boss stands there again.</summary>
	public float RespawnAfterDays { get; set; } = 7f;
	/// <summary>Added to the planner's hash seed, so two rows never plan the same points.</summary>
	public int SeedSalt { get; set; }

	public TerrainPreviewBiomeId ResolveBiome() =>
		!string.IsNullOrWhiteSpace( Biome ) && Enum.TryParse( Biome.Trim(), ignoreCase: true, out TerrainPreviewBiomeId parsed )
			? parsed
			: TerrainPreviewBiomeId.None;
}

/// <summary>Loads <c>data/boss_sites.json</c>. Re-read at every world load and when the tuning editor saves it.</summary>
public static class BossSiteCatalog
{
	const string FilePath = "data/boss_sites.json";

	static readonly List<BossSiteData> Rows = new();
	static bool _loaded;

	/// <summary>Bumps on every (re)load, so <see cref="BossSites"/> plans again with the new rows.</summary>
	public static int Version { get; private set; }

	public static IReadOnlyList<BossSiteData> All
	{
		get
		{
			EnsureLoaded();
			return Rows;
		}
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
		Version++;
		Rows.Clear();
		if ( !TryLoadFromFile() )
			Log.Warning( "[BossSiteCatalog] No boss_sites.json rows - no fixed boss spots." );
	}

	static bool TryLoadFromFile()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
				return false;

			var file = JsonSerializer.Deserialize<BossSitesFile>( FileSystem.Mounted.ReadAllText( FilePath ), JsonOptions );
			foreach ( var row in file?.Sites ?? new List<BossSiteData>() )
			{
				if ( row is null || string.IsNullOrWhiteSpace( row.BossId ) || row.Count <= 0 )
					continue;
				row.BossId = row.BossId.Trim();
				Rows.Add( row );
			}

			return Rows.Count > 0;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[BossSiteCatalog] Failed to load {FilePath}: {ex.Message}" );
			return false;
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class BossSitesFile
	{
		public List<BossSiteData> Sites { get; set; } = new();
	}
}
