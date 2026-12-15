using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// How far each player action is heard by each animal hearing group, from <c>data/action_noise.json</c> (Mark 2026-12-15:
/// "some kinda action noise system that assigns the volume produced given the action"). Whole metres per action and group
/// (bird, prey, hunter, water); 0 = never heard. Animals go by sound alone (<see cref="AnimalBrain.TryHearNoise"/>);
/// ferals and ascended keep their own sight and alert meter (<see cref="EntityBrain"/>), which this table does not touch.
/// A missing or broken file leaves the code defaults below, which match the file as agreed.
/// </summary>
public static class ActionNoiseCatalog
{
	const string FilePath = "data/action_noise.json";

	public const string Bird = "bird";
	public const string Prey = "prey";
	public const string Hunter = "hunter";
	public const string Water = "water";

	static Dictionary<EntityNoiseKind, Dictionary<string, float>> _meters;
	static Dictionary<string, string> _speciesGroup;
	static bool _loaded;

	/// <summary>The hearing group of a species: bird, prey, hunter or water (unlisted = prey).</summary>
	public static string GroupOf( AnimalSpecies species )
	{
		EnsureLoaded();
		return _speciesGroup.TryGetValue( species.ToString(), out var g ) ? g : Prey;
	}

	/// <summary>Metres at which <paramref name="group"/> hears <paramref name="kind"/>; 0 = never.</summary>
	public static float HearMeters( EntityNoiseKind kind, string group )
	{
		EnsureLoaded();
		if ( !_meters.TryGetValue( kind, out var row ) )
			return 0f;
		return row.TryGetValue( group ?? Prey, out var m ) ? Math.Max( 0f, m ) : 0f;
	}

	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		BuildDefaults();
		TryLoadFromFile();
	}

	static void BuildDefaults()
	{
		_meters = new Dictionary<EntityNoiseKind, Dictionary<string, float>>();
		void Row( EntityNoiseKind k, float bird, float prey, float hunter, float water )
			=> _meters[k] = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase ) { [Bird] = bird, [Prey] = prey, [Hunter] = hunter, [Water] = water };

		Row( EntityNoiseKind.SneakFootstep, 2, 0, 0, 0 );
		Row( EntityNoiseKind.Footstep, 7, 6, 5, 3 );
		Row( EntityNoiseKind.Swim, 7, 6, 5, 3 );
		Row( EntityNoiseKind.Run, 15, 12, 10, 6 );
		Row( EntityNoiseKind.Land, 15, 12, 10, 6 );
		Row( EntityNoiseKind.Swing, 15, 12, 10, 6 );
		Row( EntityNoiseKind.Bow, 15, 12, 10, 6 );
		Row( EntityNoiseKind.Craft, 15, 12, 10, 6 );
		Row( EntityNoiseKind.Chop, 25, 20, 18, 10 );
		Row( EntityNoiseKind.ChopTree, 25, 20, 18, 10 );
		Row( EntityNoiseKind.Mine, 25, 20, 18, 10 );
		Row( EntityNoiseKind.Build, 25, 20, 18, 10 );
		Row( EntityNoiseKind.VehicleEngine, 30, 24, 21, 12 );

		_speciesGroup = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["Jay"] = Bird, ["Raven"] = Bird, ["Vulture"] = Bird, ["Eagle"] = Bird, ["Seagull"] = Bird,
			["Whitetail"] = Prey, ["Jackrabbit"] = Prey, ["SnowHare"] = Prey, ["Otter"] = Prey, ["Iguana"] = Prey,
			["Fox"] = Hunter, ["Coyote"] = Hunter, ["Lynx"] = Hunter, ["Wolf"] = Hunter, ["BlackBear"] = Hunter,
			["Dunewyrm"] = Hunter, ["WildBoar"] = Hunter, ["Badger"] = Hunter, ["GiantSpider"] = Hunter,
			["Stingray"] = Water, ["Crab"] = Water, ["Largemouth"] = Water,
		};
	}

	static void TryLoadFromFile()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
			{
				Log.Warning( $"[ActionNoiseCatalog] No {FilePath} - using the code defaults." );
				return;
			}

			var file = JsonSerializer.Deserialize<ActionNoiseFile>( FileSystem.Mounted.ReadAllText( FilePath ), JsonOptions );
			if ( file?.Kinds is not null )
			{
				foreach ( var (name, row) in file.Kinds )
				{
					if ( row is null || !Enum.TryParse<EntityNoiseKind>( name, true, out var kind ) )
					{
						Log.Warning( $"[ActionNoiseCatalog] {FilePath}: unknown action '{name}' ignored." );
						continue;
					}
					_meters[kind] = new Dictionary<string, float>( row, StringComparer.OrdinalIgnoreCase );
				}
			}

			if ( file?.Species is not null )
			{
				foreach ( var (species, group) in file.Species )
				{
					if ( !string.IsNullOrWhiteSpace( species ) && !string.IsNullOrWhiteSpace( group ) )
						_speciesGroup[species.Trim()] = group.Trim().ToLowerInvariant();
				}
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[ActionNoiseCatalog] Failed to load {FilePath}: {ex.Message}" );
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class ActionNoiseFile
	{
		public Dictionary<string, Dictionary<string, float>> Kinds { get; set; }
		public Dictionary<string, string> Species { get; set; }
	}
}
