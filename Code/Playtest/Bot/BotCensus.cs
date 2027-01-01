#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>Everything the bot saw of one type: how many different ones, how often, first time and where.</summary>
sealed class CensusEntry
{
	public string Category;
	public string Type;
	/// <summary>Different individuals / places of this type.</summary>
	public int Distinct;
	/// <summary>Encounters: a new one, or a known one seen again after <see cref="BotCensus.ReencounterSeconds"/> out of sight.</summary>
	public int Encounters;
	public double FirstSeenAt = -1;
	public string FirstBiome = "";
	public float FirstDistanceMeters;
	public float NearestMeters = float.MaxValue;
	public double LastSeenAt;
	public readonly Dictionary<string, int> DistinctByBiome = new();
}

/// <summary>
/// The encounter census for the report (Mark's ask: "how often does it see all the animals, ferals, camps, POIs"). Separate
/// from <see cref="BotMemory"/>, which is what the bot uses to plan; the census only counts. A creature is one individual by its
/// object id; a place (camp, POI, node, tree, rock) by its type and a 4 m position key, so a chunk that reloads does not count
/// the same rock twice.
/// </summary>
sealed class BotCensus
{
	/// <summary>A known individual seen again after this long out of sight is a new encounter.</summary>
	public const double ReencounterSeconds = 60.0;

	readonly BotRun _run;
	readonly Dictionary<string, CensusEntry> _entries = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, double> _lastSeenByKey = new( StringComparer.Ordinal );

	public BotCensus( BotRun run ) => _run = run;

	public int DistinctTotal { get; private set; }

	public IEnumerable<CensusEntry> Entries => _entries.Values;

	public CensusEntry Get( string category, string type ) =>
		_entries.TryGetValue( category + "|" + type, out var e ) ? e : null;

	/// <summary>
	/// A creature, unique by its population slot. Calm animals leave the world past 100 m and come back as a new object
	/// within 90 m (<see cref="EntityChunkMemory"/>), so the object id alone counted one fox again every time it came back.
	/// The slot key stays with the animal through that; a creature with no slot falls back to its object id.
	/// </summary>
	public void SeeCreature( string category, string type, GameObject creature, float distanceMeters )
	{
		// Kept to one biome, what stands across the border is not counted (Mark: "they shouldn't see bear lynx spider etc.").
		if ( !_run.World.InStayBiome( creature.WorldPosition ) )
			return;
		See( category, type, $"{category}|{type}|{CreatureIdentity( creature )}", distanceMeters );
	}

	public static string CreatureIdentity( GameObject creature )
	{
		var slot = creature.Components.Get<BiomePopulationSlot>();
		return slot is not null && !string.IsNullOrWhiteSpace( slot.SlotKey ) ? "slot:" + slot.SlotKey : "obj:" + creature.Id;
	}

	/// <summary>A place or a static thing (unique by type + position).</summary>
	public void SeePlace( string category, string type, Vector3 pos, float distanceMeters, float keyMeters = 4f )
	{
		if ( !_run.World.InStayBiome( pos ) )
			return;
		var m = TerrainWorldUnits.EngineToMeters( pos );
		var k = Math.Max( 1f, keyMeters );
		var key = $"{category}|{type}|{MathF.Round( m.x / k )}|{MathF.Round( m.y / k )}";
		See( category, type, key, distanceMeters );
	}

	void See( string category, string type, string key, float distanceMeters )
	{
		var now = _run.Now;
		var entryKey = category + "|" + type;
		if ( !_entries.TryGetValue( entryKey, out var entry ) )
		{
			entry = new CensusEntry { Category = category, Type = type };
			_entries[entryKey] = entry;
		}

		var biome = _run.CurrentBiome.ToString();
		if ( !_lastSeenByKey.TryGetValue( key, out var last ) )
		{
			entry.Distinct++;
			entry.Encounters++;
			DistinctTotal++;
			entry.DistinctByBiome[biome] = entry.DistinctByBiome.GetValueOrDefault( biome ) + 1;
			if ( entry.FirstSeenAt < 0 )
			{
				entry.FirstSeenAt = _run.Elapsed;
				entry.FirstBiome = biome;
				entry.FirstDistanceMeters = distanceMeters;
				_run.Journal.Note( "first_seen", $"{category} {type} at {distanceMeters:0} m in {biome}" );
			}
		}
		else if ( now - last >= ReencounterSeconds )
		{
			entry.Encounters++;
		}

		_lastSeenByKey[key] = now;
		entry.LastSeenAt = _run.Elapsed;
		if ( distanceMeters < entry.NearestMeters )
			entry.NearestMeters = distanceMeters;
	}
}

/// <summary>The run's timeline (milestones, quest completions, deaths, problems) and the seconds spent on each activity.</summary>
sealed class BotJournal
{
	public sealed class Line
	{
		public double At;
		public string Kind;
		public string Text;
	}

	/// <summary>Kept in memory for the report; the oldest go first past this.</summary>
	const int MaxLines = 4000;

	readonly BotRun _run;
	readonly List<Line> _lines = new();

	public BotJournal( BotRun run )
	{
		_run = run;
		QuestTracker.QuestCompleted += OnQuestCompleted;
	}

	public IReadOnlyList<Line> Lines => _lines;

	/// <summary>Seconds spent per planner activity label.</summary>
	public Dictionary<string, double> ActivitySeconds { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Counts of things that went wrong (stuck, unreachable, craft refused …).</summary>
	public Dictionary<string, int> Problems { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>First time each item was crafted / each piece built (seconds into the run).</summary>
	public Dictionary<string, double> Firsts { get; } = new( StringComparer.OrdinalIgnoreCase );

	public int Deaths { get; set; }

	string _activity;
	double _activitySince;

	public void Note( string kind, string text )
	{
		var t = _run is null ? 0 : (_run.StartedAt > 0 ? _run.Elapsed : 0);
		// The same line again within 5 s adds nothing (the first run logged one flee line 60 times in six seconds).
		if ( _lines.Count > 0 && _lines[^1].Kind == kind && _lines[^1].Text == text && t - _lines[^1].At < 5 )
			return;
		_lines.Add( new Line { At = t, Kind = kind, Text = text } );
		_run?.Telemetry?.JournalLine( kind, text );
		if ( _lines.Count > MaxLines )
			_lines.RemoveAt( 0 );

		if ( kind is "first_seen" or "quest" or "milestone" or "death" or "blocked" or "start" or "stop" )
			Log.Info( $"{PlaytestBot.LogTag} {kind}: {text}" );
	}

	public void Problem( string kind, string detail )
	{
		Problems[kind] = Problems.GetValueOrDefault( kind ) + 1;
		// Every one goes to the telemetry with where it happened (the timeline below keeps only the first twelve of a kind).
		_run?.Telemetry?.Problem( kind, detail );
		// The first few of each kind go in the timeline; after that only the count grows.
		if ( Problems[kind] <= 12 )
			Note( "problem", $"{kind}: {detail}" );
	}

	public void First( string what )
	{
		if ( Firsts.ContainsKey( what ) )
			return;

		Firsts[what] = _run.Elapsed;
		Note( "milestone", what );
	}

	public void SetActivity( string label )
	{
		if ( string.Equals( _activity, label, StringComparison.Ordinal ) )
			return;

		Flush();
		_activity = label;
		_activitySince = _run.Now;
	}

	void Flush()
	{
		if ( string.IsNullOrEmpty( _activity ) )
			return;

		ActivitySeconds[_activity] = ActivitySeconds.GetValueOrDefault( _activity ) + (_run.Now - _activitySince);
		_activitySince = _run.Now;
	}

	public void Tick( double now )
	{
		// Keeps the open activity's seconds current for a report written mid-run.
		if ( !string.IsNullOrEmpty( _activity ) && now - _activitySince > 5.0 )
			Flush();
	}

	void OnQuestCompleted( QuestDefinition quest )
	{
		if ( quest is null || !PlaytestBot.Running )
			return;

		Note( "quest", $"completed {quest.Id} ({quest.DisplayName})" );
		Firsts[$"quest {quest.Id}"] = _run.Elapsed;
	}

	public void Detach() => QuestTracker.QuestCompleted -= OnQuestCompleted;
}
