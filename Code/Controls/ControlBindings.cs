using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// The local player's key bindings: two slots per <see cref="ControlAction"/>, saved per player under
/// <c>FileSystem.Data/2Tgames/players/&lt;steamid&gt;/controls.json</c> (Mark 2026-11-25), written through on every change.
/// Any key may drive any number of actions; only actions with the same <see cref="ControlAction.Exclusive"/> id refuse to
/// share one. Actions missing from the file (added after it was saved) use their defaults.
/// </summary>
public static class ControlBindings
{
	public const int SlotCount = 2;
	public const string FileName = "controls.json";

	static readonly Dictionary<string, string[]> _slots = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Per action: its non-empty keys, rebuilt on change so a read never allocates.</summary>
	static readonly Dictionary<string, string[]> _keys = new( StringComparer.OrdinalIgnoreCase );
	static string _loadedPlayerKey;
	/// <summary>The table the slots were filled for; a hotload gives a new one (ControlActions.All skips hotload) and reloads them.</summary>
	static ControlAction[] _loadedTable;

	/// <summary>Bumped on every change (page labels compare it instead of polling strings).</summary>
	public static int Version { get; private set; }

	public static event Action Changed;

	/// <summary>Drops the loaded file so the next read loads the player folder again (the test character switch calls this).</summary>
	public static void Invalidate()
	{
		_loadedPlayerKey = null;
		_loadedTable = null;
	}

	/// <summary>Loads the bindings of whoever is signed in; a no-op while that player's file is already loaded.</summary>
	public static void EnsureLoaded()
	{
		var player = ResolvePlayerKey();
		if ( string.Equals( player, _loadedPlayerKey, StringComparison.Ordinal ) && ReferenceEquals( _loadedTable, ControlActions.All ) )
			return;

		_loadedPlayerKey = player;
		_loadedTable = ControlActions.All;
		FillDefaults();
		Load();
		Rebuild();
	}

	/// <summary>The keys bound to <paramref name="action"/> (empty for an unknown or unbound action).</summary>
	public static string[] KeysOf( string action )
	{
		if ( _loadedPlayerKey is null )
			EnsureLoaded();

		return action is not null && _keys.TryGetValue( action, out var keys ) ? keys : Array.Empty<string>();
	}

	public static string Get( string action, int slot )
	{
		if ( _loadedPlayerKey is null )
			EnsureLoaded();

		return action is not null && _slots.TryGetValue( action, out var slots ) && slot >= 0 && slot < SlotCount ? slots[slot] : null;
	}

	/// <summary>
	/// Puts <paramref name="key"/> in <paramref name="action"/>'s slot. Refused (false) when an action that is exclusive with
	/// this one already has the key; <paramref name="conflict"/> names it.
	/// </summary>
	public static bool TryBind( string action, int slot, string key, out ControlAction conflict )
	{
		conflict = null;
		var def = ControlActions.Find( action );
		key = NormalizeKey( key );
		if ( def is null || key is null || slot < 0 || slot >= SlotCount )
			return false;

		EnsureLoaded();
		conflict = FindExclusiveConflict( def, key );
		if ( conflict is not null )
			return false;

		var slots = _slots[def.Name];
		// The same key in both slots is one binding: moving it leaves the other slot empty.
		for ( var i = 0; i < SlotCount; i++ )
		{
			if ( i != slot && string.Equals( slots[i], key, StringComparison.OrdinalIgnoreCase ) )
				slots[i] = null;
		}

		slots[slot] = key;
		Commit();
		return true;
	}

	public static void Clear( string action, int slot )
	{
		var def = ControlActions.Find( action );
		if ( def is null || slot < 0 || slot >= SlotCount )
			return;

		EnsureLoaded();
		_slots[def.Name][slot] = null;
		Commit();
	}

	/// <summary>Writes both slots of an action at once (the grapple Pro / Training Wheels presets).</summary>
	public static void SetBoth( string action, string keyA, string keyB )
	{
		var def = ControlActions.Find( action );
		if ( def is null )
			return;

		EnsureLoaded();
		_slots[def.Name][0] = NormalizeKey( keyA );
		_slots[def.Name][1] = NormalizeKey( keyB );
		Commit();
	}

	public static void ResetAllToDefaults()
	{
		EnsureLoaded();
		FillDefaults();
		Commit();
	}

	/// <summary>Every action bound to <paramref name="key"/> (the page's "also on" line).</summary>
	public static void ActionsUsing( string key, List<ControlAction> into )
	{
		into.Clear();
		key = NormalizeKey( key );
		if ( key is null )
			return;

		foreach ( var action in ControlActions.All )
		{
			foreach ( var bound in KeysOf( action.Name ) )
			{
				if ( string.Equals( bound, key, StringComparison.OrdinalIgnoreCase ) )
				{
					into.Add( action );
					break;
				}
			}
		}
	}

	/// <summary>True when the two actions share an exclusive group (they may not share a key).</summary>
	public static bool AreExclusive( ControlAction a, ControlAction b ) =>
		a is not null && b is not null && !ReferenceEquals( a, b )
		&& !string.IsNullOrEmpty( a.Exclusive )
		&& string.Equals( a.Exclusive, b.Exclusive, StringComparison.OrdinalIgnoreCase );

	static ControlAction FindExclusiveConflict( ControlAction def, string key )
	{
		if ( string.IsNullOrEmpty( def.Exclusive ) )
			return null;

		foreach ( var other in ControlActions.All )
		{
			if ( !AreExclusive( def, other ) )
				continue;

			foreach ( var bound in KeysOf( other.Name ) )
			{
				if ( string.Equals( bound, key, StringComparison.OrdinalIgnoreCase ) )
					return other;
			}
		}

		return null;
	}

	/// <summary>Key names are stored upper-case (KeyTranslation is case-insensitive; one spelling keeps the file tidy).</summary>
	public static string NormalizeKey( string key ) =>
		string.IsNullOrWhiteSpace( key ) ? null : key.Trim().ToUpperInvariant();

	/// <summary>What the controls page and prompts show for a key name.</summary>
	public static string DisplayName( string key )
	{
		key = NormalizeKey( key );
		if ( key is null )
			return "—";

		return key switch
		{
			"MOUSE1" => "Left mouse",
			"MOUSE2" => "Right mouse",
			"MOUSE3" => "Middle mouse",
			"MOUSE4" => "Mouse 4",
			"MOUSE5" => "Mouse 5",
			"MWHEELUP" => "Wheel up",
			"MWHEELDOWN" => "Wheel down",
			"SPACE" => "Space",
			"SHIFT" => "Shift",
			"RSHIFT" => "Right Shift",
			"CTRL" => "Ctrl",
			"RCTRL" => "Right Ctrl",
			"ALT" => "Alt",
			"RALT" => "Right Alt",
			"TAB" => "Tab",
			"CAPSLOCK" => "Caps Lock",
			"ENTER" => "Enter",
			"BACKSPACE" => "Backspace",
			"UPARROW" => "Up arrow",
			"DOWNARROW" => "Down arrow",
			"LEFTARROW" => "Left arrow",
			"RIGHTARROW" => "Right arrow",
			"KP_PLUS" => "Num +",
			"KP_MINUS" => "Num -",
			_ when key.StartsWith( "KP_", StringComparison.Ordinal ) => $"Num {key[3..]}",
			_ => key,
		};
	}

	static void FillDefaults()
	{
		_slots.Clear();
		foreach ( var action in ControlActions.All )
			_slots[action.Name] = new[] { NormalizeKey( action.DefaultA ), NormalizeKey( action.DefaultB ) };
	}

	static void Commit()
	{
		Rebuild();
		Save();
	}

	static void Rebuild()
	{
		_keys.Clear();
		var list = new List<string>( SlotCount );
		foreach ( var pair in _slots )
		{
			list.Clear();
			foreach ( var key in pair.Value )
			{
				if ( key is not null && !list.Contains( key ) )
					list.Add( key );
			}

			_keys[pair.Key] = list.ToArray();
		}

		Version++;
		Changed?.Invoke();
	}

	static string ResolvePlayerKey()
	{
		var steam = Connection.Local?.SteamId.ValueUnsigned ?? 0UL;
		return steam != 0UL ? steam.ToString() : "local";
	}

	static string FilePath => $"{QuestSaveStore.GetPlayerFolder( _loadedPlayerKey )}/{FileName}";

	sealed class SettingsFile
	{
		[JsonPropertyName( "version" )] public int Version { get; set; } = FileVersion;
		/// <summary>Action name → its two slots ("" = empty).</summary>
		[JsonPropertyName( "bindings" )] public Dictionary<string, string[]> Bindings { get; set; } = new();
	}

	/// <summary>2 (2026-12-16): dev supply lost its default B (the test scene's mirror player took B), so a version 1 file's
	/// saved DevSupply slots are dropped on load.</summary>
	const int FileVersion = 2;

	static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	static void Load()
	{
		var path = FilePath;
		try
		{
			if ( !FileSystem.Data.FileExists( path ) )
				return;

			var file = JsonSerializer.Deserialize<SettingsFile>( FileSystem.Data.ReadAllText( path ), JsonOptions );
			if ( file?.Bindings is null )
				return;

			foreach ( var pair in file.Bindings )
			{
				var def = ControlActions.Find( pair.Key );
				if ( def is null || pair.Value is null )
					continue;
				if ( file.Version < 2 && def.Name == "DevSupply" )
					continue;

				var slots = _slots[def.Name];
				for ( var i = 0; i < SlotCount; i++ )
					slots[i] = i < pair.Value.Length ? NormalizeKey( pair.Value[i] ) : null;
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Controls] Could not read '{path}': {ex.Message} — using the defaults." );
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

			var file = new SettingsFile();
			foreach ( var action in ControlActions.All )
			{
				var slots = _slots[action.Name];
				file.Bindings[action.Name] = new[] { slots[0] ?? "", slots[1] ?? "" };
			}

			FileSystem.Data.WriteAllText( path, JsonSerializer.Serialize( file, JsonOptions ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Controls] Could not save '{path}': {ex.Message}" );
		}
	}
}
