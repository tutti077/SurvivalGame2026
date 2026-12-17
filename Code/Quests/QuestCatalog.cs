using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>Loads quest definitions from <c>data/quests.json</c> (file order is display order).</summary>
public static class QuestCatalog
{
	const string QuestsFilePath = "data/quests.json";

	static readonly List<QuestDefinition> Quests = new();
	static bool _loaded;
	static int _loadedJsonHash;
	static int _contentVersion;

	public static IReadOnlyList<QuestDefinition> All
	{
		get
		{
			EnsureLoaded();
			return Quests;
		}
	}

	/// <summary>Bumps whenever the quest list is replaced — UI rebuilds rows when this changes.</summary>
	public static int ContentVersion
	{
		get
		{
			EnsureLoaded();
			return _contentVersion;
		}
	}

	static int _progressReset;

	/// <summary>
	/// quests.json <c>progressReset</c>: raise it to send every player back to the start of the chain on their next load
	/// (<see cref="QuestTracker"/> compares it with the save's).
	/// </summary>
	public static int ProgressReset
	{
		get
		{
			EnsureLoaded();
			return _progressReset;
		}
	}

	public static void ForceReload()
	{
		_loaded = false;
		_loadedJsonHash = 0;
		ReloadFromDisk();
		QuestTracker.Invalidate();
	}

	/// <summary>
	/// Re-read <c>data/quests.json</c> if its text changed since the last load. Called when the quest
	/// menu opens (infrequent) so JSON edits and hot reloads — which keep static state — show up
	/// without a restart.
	/// </summary>
	public static void ReloadIfChanged()
	{
		if ( !_loaded )
		{
			ReloadFromDisk();
			return;
		}

		var hash = TryReadJsonHash();
		if ( hash == 0 || hash == _loadedJsonHash )
			return;

		ForceReload();
	}

	static int TryReadJsonHash()
	{
		if ( !FileSystem.Mounted.FileExists( QuestsFilePath ) )
			return 0;

		try
		{
			return StringComparer.Ordinal.GetHashCode( FileSystem.Mounted.ReadAllText( QuestsFilePath ) );
		}
		catch
		{
			return 0;
		}
	}

	public static QuestDefinition Get( string questId )
	{
		EnsureLoaded();
		if ( string.IsNullOrWhiteSpace( questId ) )
			return null;

		for ( var i = 0; i < Quests.Count; i++ )
		{
			if ( string.Equals( Quests[i].Id, questId, StringComparison.OrdinalIgnoreCase ) )
				return Quests[i];
		}

		return null;
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		ReloadFromDisk();
	}

	static void ReloadFromDisk()
	{
		_loaded = true;
		_contentVersion++;
		Quests.Clear();

		if ( !FileSystem.Mounted.FileExists( QuestsFilePath ) )
		{
			Log.Warning( $"[QuestCatalog] Missing {QuestsFilePath} — no quests loaded." );
			return;
		}

		try
		{
			var json = FileSystem.Mounted.ReadAllText( QuestsFilePath );
			_loadedJsonHash = StringComparer.Ordinal.GetHashCode( json );
			var root = JsonSerializer.Deserialize<QuestFileRoot>( json, JsonOptions );
			if ( root?.Quests is null )
				return;

			_progressReset = root.ProgressReset;

			// Disabled quest id -> its own prerequisites, so the chain can be re-linked across it.
			var disabledIds = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );

			for ( var i = 0; i < root.Quests.Count; i++ )
			{
				var quest = root.Quests[i];
				if ( quest is null || string.IsNullOrWhiteSpace( quest.Id ) )
					continue;

				if ( quest.Disabled )
				{
					disabledIds[quest.Id] = quest.Requires ?? new List<string>();
					continue;
				}

				quest.Requires ??= new List<string>();
				quest.Objectives ??= new List<QuestObjective>();
				quest.Rewards ??= new List<QuestReward>();
				quest.Rewards.RemoveAll( r => r is null || !( r.IsRecipe || r.IsItem || r.IsUnlock ) );

				if ( quest.Objectives.Count == 0 )
					Log.Warning( $"[QuestCatalog] Quest '{quest.Id}' has no objectives and can never complete." );

				Quests.Add( quest );
			}

			// A disabled quest must not block the chain, nor cut it: each prerequisite on one is replaced by that quest's
			// own prerequisites (A -> [B disabled] -> C becomes A -> C), so a sequential chain stays sequential.
			if ( disabledIds.Count > 0 )
			{
				for ( var i = 0; i < Quests.Count; i++ )
					Quests[i].Requires = SkipDisabled( Quests[i].Requires, disabledIds );

				Log.Info( $"[QuestCatalog] Disabled quests skipped: {string.Join( ", ", disabledIds.Keys )}." );
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[QuestCatalog] Failed to parse {QuestsFilePath}: {ex.Message}" );
		}
	}

	static List<string> SkipDisabled( List<string> requires, Dictionary<string, List<string>> disabled )
	{
		var result = new List<string>();
		var pending = new Queue<string>( requires );
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		while ( pending.Count > 0 )
		{
			var id = pending.Dequeue();
			if ( string.IsNullOrWhiteSpace( id ) || !seen.Add( id ) )
				continue;

			if ( disabled.TryGetValue( id, out var through ) )
			{
				foreach ( var next in through )
					pending.Enqueue( next );
				continue;
			}

			result.Add( id );
		}

		return result;
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	sealed class QuestFileRoot
	{
		public int ProgressReset { get; set; }

		public List<QuestDefinition> Quests { get; set; } = new();
	}
}
