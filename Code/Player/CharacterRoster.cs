using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// Several characters on one Steam account (Mark 2026-12-16, main menu prompt: "Start Game, it brings you to your characters,
/// scroll left and right to view different characters, you can create a new character or delete a character"). Each character
/// is a player key and so a player folder of its own (<see cref="QuestSaveStore.GetPlayerFolder"/>): the look
/// (<see cref="PlayerCharacter"/>), the carried character (<see cref="PlayerCharacterState"/>), quests, known recipes, map
/// markup and the per-world spot (<see cref="PlayerWorldSave"/>). Controls and hints stay with the Steam account.
/// <para>
/// The original character (id "") keeps the account's own key, the Steam id, so every save made before characters keeps
/// working. A new character's key is <c>&lt;steamid&gt;-&lt;id&gt;</c> (id: 8 hex digits), its folder
/// <c>players/&lt;steamid&gt;-&lt;id&gt;/</c> (with <see cref="TestCharacter"/> on: <c>players/test_&lt;steamid&gt;-&lt;id&gt;/</c>).
/// The picked character is kept on this machine (<c>selected_character.json</c>) and sent to a host when joining
/// (<see cref="WorldPlayerSpawn"/> join request), so the host keeps a joiner's spot per character too.
/// </para>
/// </summary>
public static class CharacterRoster
{
	const string SelectedFileName = "selected_character.json";
	public const int MaxIdLength = 12;

	public sealed class Entry
	{
		/// <summary>"" = the original character (the Steam id's own folder).</summary>
		public string Id { get; init; } = "";
		public string Key { get; init; } = "";
		/// <summary>The saved name; "" = none saved (the Steam name is shown).</summary>
		public string Name { get; init; } = "";
		public int Head { get; init; } = -1;
		public int SuitColor { get; init; }
		/// <summary>Body, skin tone, hair style and hair colour (<see cref="CharacterLook"/>); the default look when none is saved.</summary>
		public CharacterAppearance Appearance { get; init; } = CharacterAppearance.Default;
		public string LastWorld { get; init; } = "";
		/// <summary>"This world only" (<see cref="CharacterWorldLock"/>): the lock id of the one world it may start or join ("" = none), and that world's name.</summary>
		public string LockedWorldId { get; init; } = "";
		public string LockedWorldName { get; init; } = "";
		/// <summary>Freed from this lock with <c>character_unlock</c> ("" = never): coming back to that world is announced.</summary>
		public string LeftLockedWorldId { get; init; } = "";
		public string LeftLockedWorldName { get; init; } = "";
		/// <summary>Has been in a world: it has a carried character (character_state.json, or its temp copy) or a spot in some world (worlds/).</summary>
		public bool HasPlayed { get; init; }
		/// <summary>Never in any world and never locked: may start or join a "this world only" world for the first time (and gets locked to it).</summary>
		public bool IsFresh => !HasPlayed && string.IsNullOrEmpty( LockedWorldId ) && string.IsNullOrEmpty( LeftLockedWorldId );
		public bool IsLocked => !string.IsNullOrEmpty( LockedWorldId );
		public string DisplayName => !string.IsNullOrEmpty( Name ) ? Name : AccountDisplayName;
	}

	sealed class SelectedFile
	{
		[JsonPropertyName( "account" )] public string Account { get; set; } = "";
		[JsonPropertyName( "id" )] public string Id { get; set; } = "";
	}

	static bool _loaded;
	static string _selectedId = "";
	static string _selectedAccount = "";

	public static event Action Changed;

	/// <summary>The Steam account's key ("local" with no Steam).</summary>
	public static string AccountKey
	{
		get
		{
			var steam = Connection.Local?.SteamId.ValueUnsigned ?? 0UL;
			return steam != 0UL ? steam.ToString() : "local";
		}
	}

	static string AccountDisplayName
	{
		get
		{
			try
			{
				var name = Sandbox.Utility.Steam.PersonaName;
				return string.IsNullOrWhiteSpace( name ) ? "Survivor" : name;
			}
			catch
			{
				return "Survivor";
			}
		}
	}

	/// <summary>The picked character's id ("" = the original).</summary>
	public static string SelectedId
	{
		get
		{
			EnsureLoaded();
			// A selection made on another account on this machine is not this account's
			return string.Equals( _selectedAccount, AccountKey, StringComparison.Ordinal ) ? _selectedId : "";
		}
	}

	/// <summary>The player key every character-scoped store reads and writes for this machine's player.</summary>
	public static string LocalKey => KeyFor( AccountKey, SelectedId );

	/// <summary>The player key of character <paramref name="id"/> on account <paramref name="accountKey"/> (the host builds joiners' keys here too).</summary>
	public static string KeyFor( string accountKey, string id )
	{
		id = SanitizeId( id );
		return string.IsNullOrEmpty( id ) ? accountKey : $"{accountKey}-{id}";
	}

	/// <summary>Lowercase hex, at most <see cref="MaxIdLength"/>; anything else is the original character ("").</summary>
	public static string SanitizeId( string id )
	{
		if ( string.IsNullOrWhiteSpace( id ) || id.Length > MaxIdLength )
			return "";
		id = id.Trim().ToLowerInvariant();
		return id.All( c => c is >= '0' and <= '9' or >= 'a' and <= 'f' ) ? id : "";
	}

	/// <summary>This account's characters on this machine: the original first (when it has any file), then the others by name.</summary>
	public static List<Entry> List()
	{
		var list = new List<Entry>();
		var account = AccountKey;
		var baseFolder = TestCharacter.FolderName( QuestSaveStore.SanitizeKey( account ) );
		try
		{
			if ( FileSystem.Data.DirectoryExists( QuestSaveStore.PlayersFolder ) )
			{
				foreach ( var folder in FileSystem.Data.FindDirectory( QuestSaveStore.PlayersFolder ) )
				{
					string id;
					if ( string.Equals( folder, baseFolder, StringComparison.Ordinal ) )
						id = "";
					else if ( folder.StartsWith( baseFolder + "-", StringComparison.Ordinal ) )
					{
						id = SanitizeId( folder.Substring( baseFolder.Length + 1 ) );
						if ( id.Length == 0 )
							continue;
					}
					else
						continue;

					if ( BuildEntry( account, id, $"{QuestSaveStore.PlayersFolder}/{folder}" ) is { } entry )
						list.Add( entry );
				}
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Characters] could not list the characters: {e.Message}" );
		}

		return list
			.OrderBy( e => e.Id.Length == 0 ? 0 : 1 )
			.ThenBy( e => e.DisplayName, StringComparer.OrdinalIgnoreCase )
			.ToList();
	}

	/// <summary>One character's entry from its folder; null when the folder holds neither character.json nor character_state.json.</summary>
	static Entry BuildEntry( string account, string id, string path )
	{
		var key = KeyFor( account, id );
		var hasLook = FileSystem.Data.FileExists( $"{path}/{PlayerCharacter.FileName}" );
		var hasState = FileSystem.Data.FileExists( $"{path}/{PlayerCharacterState.FileName}" );
		if ( !hasLook && !hasState )
			return null;
		var look = hasLook ? PlayerCharacter.LoadFor( key ) : null;
		var state = hasState ? PlayerCharacterState.Load( key, out _ ) : null;
		return new Entry
		{
			Id = id,
			Key = key,
			Name = look?.Name ?? "",
			Head = look?.Head ?? -1,
			SuitColor = look?.SuitColor ?? 0,
			Appearance = look?.Appearance ?? CharacterAppearance.Default,
			LastWorld = state?.LastWorld ?? "",
			LockedWorldId = look?.LockedWorldId ?? "",
			LockedWorldName = look?.LockedWorldName ?? "",
			LeftLockedWorldId = look?.LeftLockedWorldId ?? "",
			LeftLockedWorldName = look?.LeftLockedWorldName ?? "",
			HasPlayed = HasPlayedIn( path ),
		};
	}

	/// <summary>Has the character in player folder <paramref name="path"/> been in a world: a carried character (or its temp copy) or a spot in some world.</summary>
	static bool HasPlayedIn( string path )
		=> FileSystem.Data.FileExists( $"{path}/{PlayerCharacterState.FileName}" )
			|| FileSystem.Data.FileExists( $"{path}/{PlayerCharacterState.TempFileName}" )
			|| (FileSystem.Data.DirectoryExists( $"{path}/{PlayerWorldSave.WorldsFolder}" )
				&& FileSystem.Data.FindFile( $"{path}/{PlayerWorldSave.WorldsFolder}", "*.json" ).Any());

	/// <summary>This account's character <paramref name="id"/> as it is on disk now; an empty entry (fresh, no name) when it has no files yet.</summary>
	public static Entry EntryFor( string id )
	{
		id = SanitizeId( id );
		var account = AccountKey;
		var played = false;
		try
		{
			var path = QuestSaveStore.GetPlayerFolder( KeyFor( account, id ) );
			if ( BuildEntry( account, id, path ) is { } entry )
				return entry;
			played = HasPlayedIn( path );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Characters] could not read character '{id}': {e.Message}" );
		}
		return new Entry { Id = id, Key = KeyFor( account, id ), HasPlayed = played };
	}

	/// <summary>The picked character as it is on disk now.</summary>
	public static Entry Selected => EntryFor( SelectedId );

	/// <summary>Pick a character for the next world. Refused while a world is running (it would save one character's world over another's).</summary>
	public static bool TrySelect( string id, out string reason )
	{
		reason = null;
		id = SanitizeId( id );
		if ( string.Equals( id, SelectedId, StringComparison.Ordinal ) )
			return true;
		if ( IsWorldRunning() )
		{
			reason = "a world is loaded: quit to the main menu to change character";
			return false;
		}

		_selectedId = id;
		_selectedAccount = AccountKey;
		Write();
		QuestTracker.Invalidate();
		RecipeKnowledge.Invalidate();
		Changed?.Invoke();
		return true;
	}

	/// <summary>A new character with this look, picked at once. Its folder starts with only <c>character.json</c>.</summary>
	public static bool TryCreate( string name, int head, int suitColor, CharacterAppearance look, out string id, out string reason )
	{
		id = null;
		reason = null;
		if ( IsWorldRunning() )
		{
			reason = "a world is loaded: quit to the main menu to make a character";
			return false;
		}

		name = PlayerCharacter.SanitizeName( name );
		if ( string.IsNullOrEmpty( name ) )
		{
			reason = $"Give the character a name ({PlayerCharacter.NameMinLength}-{PlayerCharacter.NameMaxLength} letters or digits).";
			return false;
		}

		var account = AccountKey;
		for ( var tries = 0; tries < 8; tries++ )
		{
			var candidate = Guid.NewGuid().ToString( "N" ).Substring( 0, 8 );
			if ( FileSystem.Data.DirectoryExists( QuestSaveStore.GetPlayerFolder( KeyFor( account, candidate ) ) ) )
				continue;
			id = candidate;
			break;
		}
		if ( id is null )
		{
			reason = "could not pick a new character id";
			return false;
		}

		PlayerCharacter.SaveFor( KeyFor( account, id ), new PlayerCharacter.SaveFile { Name = name, Head = head, SuitColor = suitColor }.WithAppearance( look ) );
		if ( !TrySelect( id, out reason ) )
			return false;
		Log.Info( $"[Characters] made '{name}' ({KeyFor( account, id )})." );
		return true;
	}

	/// <summary>
	/// Delete a character: a new one's whole folder; the original's character files only (its folder also holds this account's
	/// controls and hints). The pick moves to the original. Its spots inside world save files are left (they are part of the world).
	/// </summary>
	public static bool TryDelete( string id, out string reason )
	{
		reason = null;
		if ( IsWorldRunning() )
		{
			reason = "a world is loaded: quit to the main menu to delete a character";
			return false;
		}

		id = SanitizeId( id );
		var folder = QuestSaveStore.GetPlayerFolder( KeyFor( AccountKey, id ) );
		try
		{
			if ( FileSystem.Data.DirectoryExists( folder ) )
			{
				if ( id.Length > 0 )
					FileSystem.Data.DeleteDirectory( folder, true );
				else
				{
					foreach ( var file in FileSystem.Data.FindFile( folder, "*", recursive: true ).ToList() )
					{
						if ( string.Equals( file, ControlBindings.FileName, StringComparison.OrdinalIgnoreCase )
							|| string.Equals( file, GameHintsStore.FileName, StringComparison.OrdinalIgnoreCase ) )
							continue;
						FileSystem.Data.DeleteFile( $"{folder}/{file}" );
					}
				}
			}
		}
		catch ( Exception e )
		{
			reason = $"could not delete the character's files ({e.Message})";
			Log.Warning( $"[Characters] {reason}" );
			return false;
		}

		Log.Info( $"[Characters] deleted character '{(id.Length == 0 ? "original" : id)}' ({folder})." );
		var wasSelected = string.Equals( id, SelectedId, StringComparison.Ordinal );
		if ( wasSelected )
		{
			_selectedId = "";
			_selectedAccount = AccountKey;
			Write();
		}
		QuestTracker.Invalidate();
		RecipeKnowledge.Invalidate();
		Changed?.Invoke();
		return true;
	}

	internal static bool IsWorldRunning()
		=> Sandbox.Game.ActiveScene is { IsValid: true } scene && scene.GetAllComponents<WorldPlayerSpawn>().Any();

	static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		try
		{
			if ( !FileSystem.Data.FileExists( SelectedFileName ) )
				return;
			var file = JsonSerializer.Deserialize<SelectedFile>( FileSystem.Data.ReadAllText( SelectedFileName ) );
			_selectedAccount = file?.Account ?? "";
			_selectedId = SanitizeId( file?.Id );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Characters] could not read {SelectedFileName}: {e.Message}" );
		}
	}

	static void Write()
	{
		try
		{
			FileSystem.Data.WriteAllText( SelectedFileName, JsonSerializer.Serialize( new SelectedFile { Account = _selectedAccount, Id = _selectedId } ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Characters] could not write {SelectedFileName}: {e.Message}" );
		}
	}

	[ConCmd( "character_list", Help = "This account's characters on this machine (* = picked for the next world), with any world lock and left-world flag." )]
	public static void ConCmdList()
	{
		var list = List();
		if ( list.Count == 0 )
		{
			Log.Info( "[Characters] none yet." );
			return;
		}
		foreach ( var e in list )
		{
			var locked = e.IsLocked ? $"  LOCKED to '{e.LockedWorldName}' ({e.LockedWorldId})" : e.IsFresh ? "  fresh" : "";
			var left = string.IsNullOrEmpty( e.LeftLockedWorldId ) ? "" : $"  left '{e.LeftLockedWorldName}' ({e.LeftLockedWorldId})";
			Log.Info( $"[Characters] {(e.Id == SelectedId ? "*" : " ")} {e.DisplayName}  id '{(e.Id.Length == 0 ? "original" : e.Id)}'  key {e.Key}  last world '{e.LastWorld}'{locked}{left}" );
		}
	}

	[ConCmd( "character_select", Help = "Pick the character for the next world by id (\"original\" or empty for the first one). Main menu only." )]
	public static void ConCmdSelect( string id = "" )
	{
		if ( string.Equals( id, "original", StringComparison.OrdinalIgnoreCase ) )
			id = "";
		Log.Info( TrySelect( id, out var reason )
			? $"[Characters] picked '{(SelectedId.Length == 0 ? "original" : SelectedId)}' (key {LocalKey})."
			: $"[Characters] refused: {reason}" );
	}
}
