using System;
using System.Collections.Generic;
using System.Text;
using Sandbox;

namespace Survival;

/// <summary>
/// Client-local quest progress for the player at this machine. Loads once per player key
/// (Steam id) from <see cref="QuestSaveStore"/>, applies reported events, and writes through on
/// every change so nothing depends on a clean shutdown.
/// <para>
/// Progress is per <b>player</b>, not per world — it follows you between saves/scenes. Host-side
/// actions reach here through <see cref="PlayerQuests"/>, which forwards to the owning client.
/// </para>
/// <para>
/// Nothing is polled for quests (Mark 2026-11-30): gameplay tells the tracker when an action happens, and only while a
/// quest listens for it. <see cref="IsListening"/> is the set of event ids the active quests' unfinished objectives
/// name; it shrinks as quests complete, and <see cref="PlayerQuests"/> mirrors it to the host so emitters skip the
/// report (and the RPC) for events nobody waits on.
/// </para>
/// </summary>
public static class QuestTracker
{
	/// <summary>Raised after any progress, completion or unlock change (UI refresh hook).</summary>
	public static event Action Changed;

	/// <summary>A quest just completed on this machine (rewards, the completion banner).</summary>
	public static event Action<QuestDefinition> QuestCompleted;

	/// <summary>The set of listened event ids changed (a quest completed or unlocked, a reload).</summary>
	public static event Action ListenedChanged;

	sealed class QuestRuntime
	{
		public QuestDefinition Definition;
		public QuestState State;
		public int[] Progress;
		public string CompletedUtc;
		public bool Rewarded;
	}

	/// <summary>A game-type set, not a bare static HashSet: a hotload hands those back empty (<see cref="RecipeIdSet"/>).</summary>
	static readonly RecipeIdSet Listened = new();
	static string _listenedKey = string.Empty;

	static readonly Dictionary<string, QuestRuntime> Runtime = new( StringComparer.OrdinalIgnoreCase );
	static string _loadedKey;
	static bool _loaded;

	public static string PlayerKey => _loadedKey ?? ResolvePlayerKey();

	// ---- Tracking (Mark 2026-12-17 playtest notes) -------------------------------------------------------
	// An active quest shows at the top of the screen by default. The player can track any active quest by hand, or
	// untrack: then nothing shows until they track one again. Otherwise the tracked quest is kept until it completes,
	// then the next active quest of the line takes its place.

	static string _trackedId;
	static bool _trackingOff;

	/// <summary>The quest shown at the top of the screen, or null (tracking switched off, or no active quest).</summary>
	public static string TrackedQuestId
	{
		get
		{
			EnsureLoaded();
			if ( _trackingOff )
				return null;

			if ( !string.IsNullOrWhiteSpace( _trackedId )
			     && Runtime.TryGetValue( _trackedId, out var rt ) && rt.State == QuestState.Active )
				return _trackedId;

			return NextQuestToTrack();
		}
	}

	public static bool IsTracked( string questId ) =>
		!string.IsNullOrWhiteSpace( questId ) && string.Equals( TrackedQuestId, questId, StringComparison.OrdinalIgnoreCase );

	/// <summary>Quest page "Track": show this active quest at the top of the screen (turns tracking back on).</summary>
	public static bool Track( string questId )
	{
		if ( GetState( questId ) != QuestState.Active )
			return false;

		_trackedId = questId;
		_trackingOff = false;
		Save();
		Changed?.Invoke();
		return true;
	}

	/// <summary>Quest page "Untrack": nothing shows until the player tracks a quest by hand.</summary>
	public static void Untrack()
	{
		EnsureLoaded();
		_trackedId = null;
		_trackingOff = true;
		Save();
		Changed?.Invoke();
	}

	/// <summary>First active main-line quest in quests.json order; a side quest only when no main quest is active.</summary>
	static string NextQuestToTrack()
	{
		string side = null;
		foreach ( var quest in QuestCatalog.All )
		{
			if ( !Runtime.TryGetValue( quest.Id, out var rt ) || rt.State != QuestState.Active )
				continue;

			if ( !quest.Side )
				return quest.Id;

			side ??= quest.Id;
		}

		return side;
	}

	public static void EnsureLoaded()
	{
		var key = ResolvePlayerKey();
		// A hotload can hand the dictionary back empty while the flags beside it survive: reload then.
		if ( _loaded && string.Equals( _loadedKey, key, StringComparison.Ordinal )
		     && ( Runtime.Count > 0 || QuestCatalog.All.Count == 0 ) )
			return;

		LoadFor( key );
	}

	/// <summary>Drop cached state so the next access re-reads the file (catalog reload, debug).</summary>
	public static void Invalidate()
	{
		_loaded = false;
		_loadedKey = null;
		Runtime.Clear();
		_trackedId = null;
		_trackingOff = false;
	}

	public static QuestState GetState( string questId )
	{
		EnsureLoaded();
		return Runtime.TryGetValue( questId ?? string.Empty, out var rt ) ? rt.State : QuestState.Locked;
	}

	public static int GetProgress( string questId, int objectiveIndex )
	{
		EnsureLoaded();
		if ( !Runtime.TryGetValue( questId ?? string.Empty, out var rt ) )
			return 0;

		return objectiveIndex >= 0 && objectiveIndex < rt.Progress.Length ? rt.Progress[objectiveIndex] : 0;
	}

	public static bool IsObjectiveComplete( string questId, int objectiveIndex )
	{
		var def = QuestCatalog.Get( questId );
		if ( def is null || objectiveIndex < 0 || objectiveIndex >= def.Objectives.Count )
			return false;

		return GetProgress( questId, objectiveIndex ) >= def.Objectives[objectiveIndex].RequiredCount;
	}

	/// <summary>Does any active quest wait on <paramref name="eventId"/>? Emitters check this before doing any work.</summary>
	public static bool IsListening( string eventId )
	{
		EnsureLoaded();
		return !string.IsNullOrWhiteSpace( eventId ) && Listened.Contains( eventId );
	}

	/// <summary>The listened event ids, sorted and comma-joined (what <see cref="PlayerQuests"/> syncs to the host).</summary>
	public static string ListenedKey
	{
		get
		{
			EnsureLoaded();
			return _listenedKey;
		}
	}

	/// <summary>
	/// Has this player unlocked <paramref name="unlockId"/> (<see cref="QuestUnlocks"/>)? True once a quest rewarding it is
	/// complete, and also when no live quest rewards it (a disabled quest must not strand the feature).
	/// </summary>
	public static bool IsUnlocked( string unlockId )
	{
		if ( string.IsNullOrWhiteSpace( unlockId ) )
			return true;

		EnsureLoaded();
		var gated = false;
		foreach ( var rt in Runtime.Values )
		{
			foreach ( var reward in rt.Definition.Rewards )
			{
				if ( !reward.IsUnlock || !string.Equals( reward.Unlock, unlockId, StringComparison.OrdinalIgnoreCase ) )
					continue;

				if ( rt.State == QuestState.Completed )
					return true;
				gated = true;
			}
		}

		return !gated;
	}

	/// <summary>Completed quests whose rewards were not paid yet (a completion with no pawn bound, an older save).</summary>
	public static List<QuestDefinition> UnpaidCompleted()
	{
		EnsureLoaded();
		var list = new List<QuestDefinition>();
		foreach ( var quest in QuestCatalog.All )
		{
			if ( Runtime.TryGetValue( quest.Id, out var rt ) && rt.State == QuestState.Completed && !rt.Rewarded )
				list.Add( quest );
		}

		return list;
	}

	/// <summary>Record that <paramref name="questId"/>'s rewards were paid (written through).</summary>
	public static void MarkRewarded( string questId )
	{
		EnsureLoaded();
		if ( !Runtime.TryGetValue( questId ?? string.Empty, out var rt ) || rt.Rewarded )
			return;

		rt.Rewarded = true;
		Save();
	}

	public static int CountByState( QuestState state )
	{
		EnsureLoaded();
		var n = 0;
		foreach ( var rt in Runtime.Values )
		{
			if ( rt.State == state )
				n++;
		}

		return n;
	}

	/// <summary>
	/// Apply one gameplay event to every active quest. <paramref name="match"/> is compared to the
	/// objective's <see cref="QuestObjective.Match"/> (empty objective match accepts anything).
	/// </summary>
	public static void Report( string eventId, string match = null, int amount = 1 )
	{
		if ( string.IsNullOrWhiteSpace( eventId ) || amount <= 0 )
			return;

		EnsureLoaded();
		if ( !Listened.Contains( eventId ) )
			return;

		var changed = false;
		var objectiveDone = false;
		List<QuestDefinition> completed = null;

		foreach ( var quest in QuestCatalog.All )
		{
			if ( !Runtime.TryGetValue( quest.Id, out var rt ) || rt.State != QuestState.Active )
				continue;

			for ( var i = 0; i < quest.Objectives.Count; i++ )
			{
				var objective = quest.Objectives[i];
				if ( !string.Equals( objective.Event, eventId, StringComparison.OrdinalIgnoreCase ) )
					continue;

				if ( !string.IsNullOrWhiteSpace( objective.Match ) && !MatchesAny( objective.Match, match ) )
					continue;

				var required = objective.RequiredCount;
				if ( rt.Progress[i] >= required )
					continue;

				rt.Progress[i] = Math.Min( required, rt.Progress[i] + amount );
				changed = true;
				objectiveDone |= rt.Progress[i] >= required;
			}

			if ( AllObjectivesDone( rt ) )
			{
				rt.State = QuestState.Completed;
				rt.CompletedUtc = DateTime.UtcNow.ToString( "o" );
				( completed ??= new List<QuestDefinition>() ).Add( quest );
				Log.Info( $"[Quests] Completed '{quest.DisplayName}'." );
			}
		}

		if ( completed is not null )
			RecomputeLocks();
		else if ( objectiveDone )
			RebuildListened();   // a finished objective stops listening even while its quest has others left

		if ( !changed )
			return;

		Save();
		RaiseCompleted( completed );
		Changed?.Invoke();
	}

	/// <summary>Dev / test: complete <paramref name="questId"/> now, objectives filled, rewards paid as usual.</summary>
	public static bool ForceComplete( string questId )
	{
		EnsureLoaded();
		if ( !Runtime.TryGetValue( questId ?? string.Empty, out var rt ) || rt.State == QuestState.Completed )
			return false;

		for ( var i = 0; i < rt.Progress.Length; i++ )
			rt.Progress[i] = rt.Definition.Objectives[i].RequiredCount;

		rt.State = QuestState.Completed;
		rt.CompletedUtc = DateTime.UtcNow.ToString( "o" );
		RecomputeLocks();
		Save();
		RaiseCompleted( new List<QuestDefinition> { rt.Definition } );
		Changed?.Invoke();
		return true;
	}

	/// <summary>
	/// Dev tools "Complete quest" / console <c>quests_complete</c> with no id (Mark 2026-12-27: "Can you add an auto complete
	/// quest button?"): completes the quest shown at the top of the screen (<see cref="TrackedQuestId"/>), objectives filled and
	/// rewards paid as usual. Returns it, or null when nothing is tracked.
	/// </summary>
	public static QuestDefinition CompleteTracked()
	{
		var id = TrackedQuestId;
		if ( string.IsNullOrWhiteSpace( id ) || !Runtime.TryGetValue( id, out var rt ) )
			return null;

		return ForceComplete( id ) ? rt.Definition : null;
	}

	static void RaiseCompleted( List<QuestDefinition> completed )
	{
		if ( completed is null )
			return;

		foreach ( var quest in completed )
			QuestCompleted?.Invoke( quest );
	}

	static bool _resetPending;

	/// <summary>Revoke every recipe a quest awards (a progress reset), so the replayed chain teaches them again.</summary>
	static void ForgetQuestRecipes()
	{
		foreach ( var quest in QuestCatalog.All )
		{
			foreach ( var reward in quest.Rewards )
			{
				if ( reward.IsRecipe )
					RecipeKnowledge.Revoke( reward.Recipe );
			}
		}
	}

	/// <summary>Wipe this player's progress (console: <c>quests_reset</c>).</summary>
	public static void ResetAll()
	{
		var key = ResolvePlayerKey();
		QuestSaveStore.Delete( key );
		// Also re-read the JSON: hot reload keeps static state, so a reset is the manual refresh path.
		QuestCatalog.ForceReload();
		EnsureLoaded();
		Changed?.Invoke();
	}

	static void LoadFor( string key )
	{
		Runtime.Clear();
		_loaded = true;
		_loadedKey = key;

		var file = QuestSaveStore.Load( key );
		if ( file is not null && file.ProgressReset < QuestCatalog.ProgressReset )
		{
			// quests.json "progressReset" went up (Mark 2026-12-17: "Reset mine I can recomplete them"): this player starts the
			// chain over. Recipes the quests award are forgotten too, so finishing them again means something; recipes known
			// another way (defaults, found items) stay known.
			Log.Info( $"[Quests] Player '{key}': quest progress reset (save {file.ProgressReset} < data {QuestCatalog.ProgressReset})." );
			file = null;
			_resetPending = true;
		}

		_trackedId = string.IsNullOrWhiteSpace( file?.TrackedQuestId ) ? null : file.TrackedQuestId;
		_trackingOff = file?.TrackingOff ?? false;

		List<QuestDefinition> questsReset = null;
		foreach ( var quest in QuestCatalog.All )
		{
			QuestSaveEntry saved = null;
			file?.Quests?.TryGetValue( quest.Id, out saved );

			var rt = new QuestRuntime
			{
				Definition = quest,
				State = QuestState.Locked,
				Progress = new int[quest.Objectives.Count],
			};

			if ( saved is not null && saved.ProgressReset < quest.ProgressReset )
			{
				// this one quest's "progressReset" went up: it starts over (the rest of the chain keeps its progress)
				Log.Info( $"[Quests] Player '{key}': '{quest.Id}' reset (save {saved.ProgressReset} < data {quest.ProgressReset})." );
				questsReset ??= new List<QuestDefinition>();
				questsReset.Add( quest );
				saved = null;
			}

			if ( saved is not null )
			{
				var n = Math.Min( rt.Progress.Length, saved.Progress?.Length ?? 0 );
				for ( var i = 0; i < n; i++ )
					rt.Progress[i] = Math.Max( 0, saved.Progress[i] );

				if ( saved.Completed || AllObjectivesDone( rt ) )
				{
					rt.State = QuestState.Completed;
					rt.CompletedUtc = saved.CompletedUtc;
					rt.Rewarded = saved.Rewarded;
				}
			}

			Runtime[quest.Id] = rt;
		}

		if ( questsReset is not null )
		{
			foreach ( var quest in questsReset )
			{
				foreach ( var reward in quest.Rewards )
				{
					if ( reward.IsRecipe )
						RecipeKnowledge.Revoke( reward.Recipe );
				}

				PlayerQuests.HostClearPaidClaimsFor( quest.Id );
			}
		}

		RecomputeLocks();

		if ( _resetPending )
		{
			_resetPending = false;
			ForgetQuestRecipes();
			PlayerQuests.HostClearPaidClaims();
			Save();
		}
		else if ( questsReset is not null )
			Save();

		var completed = CountByState( QuestState.Completed );
		var active = CountByState( QuestState.Active );
		Log.Info( $"[Quests] Loaded player '{key}': {completed} completed, {active} active, {Runtime.Count - completed - active} locked ({QuestSaveStore.GetFilePath( key )})." );
	}

	/// <summary>
	/// An objective's <c>match</c> may list several ids split by <c>|</c> ("any armor piece", Mark 2026-12-17); each is an
	/// exact, case-insensitive compare.
	/// </summary>
	static bool MatchesAny( string objectiveMatch, string match )
	{
		match ??= string.Empty;
		foreach ( var part in objectiveMatch.Split( '|' ) )
		{
			if ( string.Equals( part.Trim(), match, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	static bool AllObjectivesDone( QuestRuntime rt )
	{
		var objectives = rt.Definition.Objectives;
		if ( objectives.Count == 0 )
			return false;

		for ( var i = 0; i < objectives.Count; i++ )
		{
			if ( rt.Progress[i] < objectives[i].RequiredCount )
				return false;
		}

		return true;
	}

	/// <summary>Locked ↔ Active from prerequisites; completed quests never move. Rebuilds the listened event set.</summary>
	static void RecomputeLocks()
	{
		foreach ( var rt in Runtime.Values )
		{
			if ( rt.State == QuestState.Completed )
				continue;

			rt.State = PrerequisitesMet( rt.Definition ) ? QuestState.Active : QuestState.Locked;
		}

		RebuildListened();
	}

	/// <summary>Event ids of unfinished objectives in active quests — everything else goes unreported.</summary>
	static void RebuildListened()
	{
		Listened.Clear();
		foreach ( var rt in Runtime.Values )
		{
			if ( rt.State != QuestState.Active )
				continue;

			var objectives = rt.Definition.Objectives;
			for ( var i = 0; i < objectives.Count; i++ )
			{
				if ( rt.Progress[i] < objectives[i].RequiredCount && !string.IsNullOrWhiteSpace( objectives[i].Event ) )
					Listened.Add( objectives[i].Event.Trim() );
			}
		}

		var sorted = new List<string>( Listened.Ids );
		sorted.Sort( StringComparer.OrdinalIgnoreCase );
		var key = string.Join( ",", sorted );
		if ( string.Equals( key, _listenedKey, StringComparison.Ordinal ) )
			return;

		_listenedKey = key;
		ListenedChanged?.Invoke();
	}

	static bool PrerequisitesMet( QuestDefinition def )
	{
		var requires = def.Requires;
		if ( requires is null || requires.Count == 0 )
			return true;

		for ( var i = 0; i < requires.Count; i++ )
		{
			var id = requires[i];
			if ( string.IsNullOrWhiteSpace( id ) )
				continue;

			if ( !Runtime.TryGetValue( id, out var req ) || req.State != QuestState.Completed )
				return false;
		}

		return true;
	}

	static void Save()
	{
		var file = new QuestSaveFile
		{
			PlayerKey = _loadedKey,
			ProgressReset = QuestCatalog.ProgressReset,
			TrackedQuestId = _trackedId ?? string.Empty,
			TrackingOff = _trackingOff,
		};

		foreach ( var rt in Runtime.Values )
		{
			var touched = rt.State == QuestState.Completed;
			if ( !touched )
			{
				for ( var i = 0; i < rt.Progress.Length; i++ )
				{
					if ( rt.Progress[i] > 0 )
					{
						touched = true;
						break;
					}
				}
			}

			// Untouched quests are omitted so a fresh file stays tiny and new quests need no migration.
			if ( !touched )
				continue;

			file.Quests[rt.Definition.Id] = new QuestSaveEntry
			{
				Completed = rt.State == QuestState.Completed,
				CompletedUtc = rt.CompletedUtc ?? string.Empty,
				Rewarded = rt.Rewarded,
				ProgressReset = rt.Definition.ProgressReset,
				Progress = CopyProgress( rt.Progress ),
			};
		}

		QuestSaveStore.Save( _loadedKey, file );
	}

	/// <summary><c>Array.Clone</c> is not on the s&amp;box whitelist — copy by hand.</summary>
	static int[] CopyProgress( int[] source )
	{
		var copy = new int[source.Length];
		for ( var i = 0; i < source.Length; i++ )
			copy[i] = source[i];
		return copy;
	}

	/// <summary>The picked character's key (<see cref="CharacterRoster"/>: the Steam id for the original character).</summary>
	static string ResolvePlayerKey() => CharacterRoster.LocalKey;

	[ConCmd( "quests_reset" )]
	public static void ConCmdReset()
	{
		ResetAll();
		PlayerQuests.HostClearPaidClaims();
		Log.Info( $"[Quests] Progress reset for player '{PlayerKey}'." );
	}

	[ConCmd( "quests_list" )]
	public static void ConCmdList()
	{
		EnsureLoaded();
		var sb = new StringBuilder();
		sb.AppendLine( $"[Quests] Player '{PlayerKey}' — {QuestSaveStore.GetFilePath( PlayerKey )}" );

		foreach ( var quest in QuestCatalog.All )
		{
			if ( !Runtime.TryGetValue( quest.Id, out var rt ) )
				continue;

			sb.Append( "  " ).Append( rt.State.ToString().PadRight( 9 ) ).Append( ' ' ).Append( quest.Id );
			for ( var i = 0; i < quest.Objectives.Count; i++ )
				sb.Append( $"  [{rt.Progress[i]}/{quest.Objectives[i].RequiredCount}]" );
			sb.AppendLine();
		}

		Log.Info( sb.ToString() );
	}

	/// <summary>
	/// Send one quest back to the start for this player now (Mark 2026-12-17: "The quest still isn't cleared for my player"):
	/// re-reads quests.json, wipes the quest's progress, forgets the recipes it awards and lets the host pay its items again.
	/// Other quests keep their progress. Returns false for an unknown id.
	/// </summary>
	public static bool ResetQuest( string questId )
	{
		QuestCatalog.ForceReload();
		EnsureLoaded();
		if ( !Runtime.TryGetValue( questId?.Trim() ?? string.Empty, out var rt ) )
			return false;

		for ( var i = 0; i < rt.Progress.Length; i++ )
			rt.Progress[i] = 0;
		rt.State = QuestState.Locked;
		rt.CompletedUtc = null;
		rt.Rewarded = false;

		foreach ( var reward in rt.Definition.Rewards )
		{
			if ( reward.IsRecipe )
				RecipeKnowledge.Revoke( reward.Recipe );
		}

		PlayerQuests.HostClearPaidClaimsFor( rt.Definition.Id );
		RecomputeLocks();
		Save();
		Changed?.Invoke();
		return true;
	}

	/// <summary>Usage: <c>quests_reset_one gearing_up</c>.</summary>
	[ConCmd( "quests_reset_one" )]
	public static void ConCmdResetOne( string questId )
	{
		Log.Info( ResetQuest( questId )
			? $"[Quests] '{questId}' reset for player '{PlayerKey}': it starts over, its recipes are forgotten until it is done again."
			: $"[Quests] '{questId}' is no live quest." );
	}

	/// <summary>Usage: <c>quests_complete even_the_odds</c> — completes it and pays its rewards (testing the chain). No id: the tracked quest.</summary>
	[ConCmd( "quests_complete" )]
	public static void ConCmdComplete( string questId = null )
	{
		if ( string.IsNullOrWhiteSpace( questId ) )
		{
			var done = CompleteTracked();
			Log.Info( done is not null
				? $"[Quests] Completed the tracked quest '{done.Id}' ({done.DisplayName}) by hand."
				: "[Quests] No quest is tracked: track one on the Quests page, or name it (quests_complete <questId>)." );
			return;
		}

		Log.Info( ForceComplete( questId )
			? $"[Quests] Completed '{questId}' by hand."
			: $"[Quests] '{questId}' is no live quest, or already complete." );
	}

	/// <summary>Usage: <c>quests_report entity_killed fox 5</c> (pass "" for match when unused).</summary>
	[ConCmd( "quests_report" )]
	public static void ConCmdReport( string eventId, string match, int amount )
	{
		Report( eventId, match, amount );
		Log.Info( $"[Quests] Reported '{eventId}' match='{match}' x{amount}." );
	}
}
