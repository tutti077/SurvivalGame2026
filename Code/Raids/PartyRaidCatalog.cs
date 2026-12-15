using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// Loads <c>data/party_raids.json</c> (one settings block). <see cref="PartyRaidDirector"/> reads <see cref="Settings"/>
/// on its once-a-second check; the tuning editor's save re-reads it through <see cref="Reload"/> (TuningDataReload), and
/// <c>party_raid_status reload</c> does it by hand. A missing or broken file leaves the code defaults in place.
/// </summary>
public static class PartyRaidCatalog
{
	const string FilePath = "data/party_raids.json";

	static PartyRaidData _settings;
	static bool _loaded;

	/// <summary>The live tuning (never null).</summary>
	public static PartyRaidData Settings
	{
		get
		{
			EnsureLoaded();
			return _settings;
		}
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		_settings = TryLoadFromFile() ?? new PartyRaidData();
		_settings.Enemies ??= new List<BaseRaidEnemyData>();
	}

	/// <summary>Drop the cached settings and re-read the file.</summary>
	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	static PartyRaidData TryLoadFromFile()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
			{
				Log.Warning( "[PartyRaidCatalog] No party_raids.json - party raids use the code defaults (and have no ferals to send)." );
				return null;
			}

			var file = JsonSerializer.Deserialize<PartyRaidsFile>( FileSystem.Mounted.ReadAllText( FilePath ), JsonOptions );
			if ( file?.PartyRaid is null )
				Log.Warning( $"[PartyRaidCatalog] {FilePath} has no partyRaid block - using the code defaults." );
			return file?.PartyRaid;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[PartyRaidCatalog] Failed to load {FilePath}: {ex.Message}" );
			return null;
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class PartyRaidsFile
	{
		public PartyRaidData PartyRaid { get; set; }
	}
}
