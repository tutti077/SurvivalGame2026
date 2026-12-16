using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// The local player's first-time hints (sheet rows 138 / 229, Mark 2026-12-14: "a hint panel on first equip + pod-exit
/// tips"): which hint cards this player has already been shown and whether hints are on at all. Saved per player under
/// <c>FileSystem.Data/2Tgames/players/&lt;steamid&gt;/hints.json</c> (beside <c>controls.json</c>), written through on every
/// change. Client-local UI state: the host never reads it, nothing is networked.
/// <para>Reset (Settings > Game settings > Show all hints again, or <c>hints_reset</c>) clears the seen list so every card
/// shows once more; <c>hints 0|1</c> turns them off / on (also on that page).</para>
/// </summary>
public static class GameHintsStore
{
	public const string FileName = "hints.json";

	static readonly HashSet<string> _seen = new( StringComparer.OrdinalIgnoreCase );
	static bool _enabled = true;
	static string _loadedPlayerKey;
	static ulong _loadedSteamId;

	/// <summary>A console request to show one card now (<c>hints_show</c>); the local HUD takes it.</summary>
	public static event Action<string> ShowRequested;

	public static bool Enabled
	{
		get
		{
			EnsureLoaded();
			return _enabled;
		}
	}

	public static bool IsSeen( string hintId )
	{
		EnsureLoaded();
		return !string.IsNullOrWhiteSpace( hintId ) && _seen.Contains( hintId );
	}

	/// <summary>Records the card as shown (once it is on screen) and saves.</summary>
	public static void MarkSeen( string hintId )
	{
		EnsureLoaded();
		if ( string.IsNullOrWhiteSpace( hintId ) || !_seen.Add( hintId ) )
			return;

		Save();
	}

	public static void SetEnabled( bool on )
	{
		EnsureLoaded();
		if ( _enabled == on )
			return;

		_enabled = on;
		Save();
	}

	/// <summary>Forget every card shown, so each shows once more (Mark re-tests).</summary>
	public static void ResetSeen()
	{
		EnsureLoaded();
		_seen.Clear();
		Save();
	}

	/// <summary>Drops the loaded file so the next read loads the player folder again (the test character switch calls this).</summary>
	public static void Invalidate()
	{
		_loadedPlayerKey = null;
		_loadedSteamId = 0UL;
	}

	/// <summary>Loads the file of whoever is signed in; a no-op while that player's file is loaded.</summary>
	public static void EnsureLoaded()
	{
		// Compared as a number first: the HUD asks ten times a second, and a key string every time would allocate.
		var steam = Connection.Local?.SteamId.ValueUnsigned ?? 0UL;
		if ( _loadedPlayerKey is not null && steam == _loadedSteamId )
			return;

		_loadedSteamId = steam;
		_loadedPlayerKey = steam != 0UL ? steam.ToString() : "local";
		_seen.Clear();
		_enabled = true;
		Load();
	}

	static string FilePath => $"{QuestSaveStore.GetPlayerFolder( _loadedPlayerKey )}/{FileName}";

	sealed class HintsFile
	{
		[JsonPropertyName( "version" )] public int Version { get; set; } = 1;
		[JsonPropertyName( "enabled" )] public bool Enabled { get; set; } = true;
		[JsonPropertyName( "seen" )] public List<string> Seen { get; set; } = new();
	}

	static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	static void Load()
	{
		var path = FilePath;
		try
		{
			if ( !FileSystem.Data.FileExists( path ) )
				return;

			var file = JsonSerializer.Deserialize<HintsFile>( FileSystem.Data.ReadAllText( path ), JsonOptions );
			if ( file is null )
				return;

			_enabled = file.Enabled;
			if ( file.Seen is not null )
			{
				foreach ( var id in file.Seen )
				{
					if ( !string.IsNullOrWhiteSpace( id ) )
						_seen.Add( id );
				}
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Hints] Could not read '{path}': {ex.Message} - every hint shows again." );
		}
	}

	static void Save()
	{
		if ( _loadedPlayerKey is null )
			return;

		var path = FilePath;
		try
		{
			var folder = QuestSaveStore.GetPlayerFolder( _loadedPlayerKey );
			if ( !FileSystem.Data.DirectoryExists( folder ) )
				FileSystem.Data.CreateDirectory( folder );

			var file = new HintsFile { Enabled = _enabled, Seen = new List<string>( _seen ) };
			file.Seen.Sort( StringComparer.OrdinalIgnoreCase );
			FileSystem.Data.WriteAllText( path, JsonSerializer.Serialize( file, JsonOptions ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Hints] Could not save '{path}': {ex.Message}" );
		}
	}

	// ---- console (client-local: each machine runs its own) ----

	[ConCmd( "hints_reset" )]
	public static void ConCmdHintsReset()
	{
		ResetSeen();
		Log.Info( "[Hints] Every hint will show once more: each tool card the next time that tool is out, the getting-started tips after a pod exit (right away if you came out of one this session). hints_show start shows them now." );
	}

	[ConCmd( "hints" )]
	public static void ConCmdHints( string on = "" )
	{
		var value = on?.Trim().ToLowerInvariant();
		if ( string.IsNullOrEmpty( value ) )
		{
			Log.Info( $"[Hints] {(Enabled ? "on" : "off")}; seen: {(_seen.Count == 0 ? "none" : string.Join( ", ", _seen ))}." );
			return;
		}

		SetEnabled( value is "1" or "on" or "true" );
		Log.Info( $"[Hints] {(Enabled ? "on" : "off")}." );
	}

	[ConCmd( "hints_show" )]
	public static void ConCmdHintsShow( string id = "" )
	{
		if ( !GameHintCatalog.IsKnownTrigger( id ) )
		{
			Log.Info( $"[Hints] hints_show <{string.Join( "|", GameHintCatalog.TriggerNames )}> - shows that card now (start = the getting-started tips in order); seen flags are not changed." );
			return;
		}

		if ( ShowRequested is null )
		{
			Log.Info( "[Hints] No local player HUD to show it on." );
			return;
		}

		ShowRequested.Invoke( id.Trim().ToLowerInvariant() );
	}
}
