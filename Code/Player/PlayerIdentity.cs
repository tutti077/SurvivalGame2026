using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// Who a joiner is, for the host's copy of their character (Mark 2026-12-23: "Can you ensure that clients who connect retain
/// their multiplayer Inventory? ... Has to match steam id and player id to actually use the inventory they have saved, if
/// only matches 1 of those then ignore and treat as different player").
/// <para>
/// <b>Player id.</b> A GUID (32 hex) each character makes once on its own machine and keeps in its player folder
/// (<c>players/&lt;key&gt;/player_id.json</c>, <see cref="LocalPlayerId"/>), sent to the host in the join request. The Steam id
/// says whose account it is; the player id says which character of that account, and changes when the character is deleted
/// and made again (deleting the original removes this file with its other character files, <see cref="CharacterRoster.TryDelete"/>),
/// so a deleted character's things on a server never come back to a new one. A client can claim any player id, but not
/// another account's Steam id, so it can only ever reach its own account's records.
/// </para>
/// <para>
/// <b>The host's record</b> (<see cref="ClientSaveRecord"/>, <c>host_client.json</c>) sits in the host's folder for that
/// joiner beside the character file and spots the host already keeps for them (<see cref="PlayerCharacterState"/>,
/// <see cref="PlayerWorldSave"/>), and says whose those files are. <see cref="WorldPlayerSpawn"/> resolves the folder a joiner
/// plays under from it: the record whose Steam id AND player id both match, else a new folder of their own; an old record is
/// never deleted or written over.
/// </para>
/// </summary>
public static class PlayerIdentity
{
	public const string FileName = "player_id.json";

	sealed class IdFile
	{
		[JsonPropertyName( "id" )] public string Id { get; set; } = "";
		[JsonPropertyName( "made" )] public string MadeUtc { get; set; } = "";
	}

	static string _cachedPath;
	static string _cachedId;

	/// <summary>This machine's picked character's player id: read from its folder, made and written the first time it is needed.</summary>
	public static string LocalPlayerId
	{
		get
		{
			var path = $"{QuestSaveStore.GetPlayerFolder( CharacterRoster.LocalKey )}/{FileName}";
			// Cached per path: picking another character or the test character switch gives another folder
			if ( _cachedId is not null && string.Equals( _cachedPath, path, StringComparison.Ordinal ) && FileSystem.Data.FileExists( path ) )
				return _cachedId;

			var id = Read( path );
			if ( id.Length == 0 )
			{
				id = Guid.NewGuid().ToString( "N" );
				try
				{
					FileSystem.Data.CreateDirectory( QuestSaveStore.GetPlayerFolder( CharacterRoster.LocalKey ) );
					FileSystem.Data.WriteAllText( path, JsonSerializer.Serialize( new IdFile { Id = id, MadeUtc = DateTime.UtcNow.ToString( "o" ) } ) );
					Log.Info( $"[PlayerId] made player id {id} for '{CharacterRoster.LocalKey}' ({path})." );
				}
				catch ( Exception e )
				{
					// Not kept: this session still sends one, a host then treats the next session's as a different player
					Log.Warning( $"[PlayerId] could not write {path}: {e.Message}" );
				}
			}

			_cachedPath = path;
			_cachedId = id;
			return id;
		}
	}

	static string Read( string path )
	{
		try
		{
			if ( !FileSystem.Data.FileExists( path ) )
				return "";
			return Sanitize( JsonSerializer.Deserialize<IdFile>( FileSystem.Data.ReadAllText( path ) )?.Id );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[PlayerId] could not read {path}: {e.Message}" );
			return "";
		}
	}

	/// <summary>32 lowercase hex digits, else "" (a join request's id is the client's claim, so anything else is no id).</summary>
	public static string Sanitize( string id )
	{
		if ( string.IsNullOrWhiteSpace( id ) )
			return "";
		id = id.Trim().ToLowerInvariant();
		return id.Length == 32 && id.All( c => c is >= '0' and <= '9' or >= 'a' and <= 'f' ) ? id : "";
	}
}

/// <summary>
/// Host: whose files one of the host's player folders holds - a joiner's Steam id and player id (<see cref="PlayerIdentity"/>),
/// their name and when they were first and last here. Written when the host accepts the joiner, and again on every save of
/// their character (world saves, autosaves, their leave).
/// </summary>
public sealed class ClientSaveRecord
{
	public const int CurrentVersion = 1;
	public const string FileName = "host_client.json";

	public int Version { get; set; } = CurrentVersion;
	public string SteamId { get; set; } = "";
	public string PlayerId { get; set; } = "";
	public string Name { get; set; } = "";
	public string FirstSeenUtc { get; set; } = "";
	public string LastSeenUtc { get; set; } = "";
	/// <summary>The world they were last in on this host (for a human reading the file).</summary>
	public string LastWorld { get; set; } = "";

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = true,
		PropertyNameCaseInsensitive = true,
		AllowTrailingCommas = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
	};

	/// <summary>Both ids match (Mark: "if only matches 1 of those then ignore and treat as different player").</summary>
	public bool Matches( string steamId, string playerId )
		=> string.Equals( SteamId, steamId, StringComparison.Ordinal )
			&& !string.IsNullOrEmpty( PlayerId )
			&& string.Equals( PlayerId, playerId, StringComparison.Ordinal );

	public static string FilePath( string playerKey ) => $"{QuestSaveStore.GetPlayerFolder( playerKey )}/{FileName}";

	/// <summary>The record in <paramref name="playerKey"/>'s folder; null when there is none (or it cannot be read: logged).</summary>
	public static ClientSaveRecord Load( string playerKey ) => LoadPath( FilePath( playerKey ) );

	static ClientSaveRecord LoadPath( string path )
	{
		try
		{
			if ( !FileSystem.Data.FileExists( path ) )
				return null;
			return JsonSerializer.Deserialize<ClientSaveRecord>( FileSystem.Data.ReadAllText( path ), JsonOptions );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[ClientSaves] could not read {path}: {e.Message}" );
			return null;
		}
	}

	/// <summary>Does <paramref name="playerKey"/>'s folder on this machine hold anything of a player (a carried character, its temp copy, a spot in some world)?</summary>
	public static bool FolderHasPlayerData( string playerKey )
	{
		try
		{
			var folder = QuestSaveStore.GetPlayerFolder( playerKey );
			return FileSystem.Data.FileExists( $"{folder}/{PlayerCharacterState.FileName}" )
				|| FileSystem.Data.FileExists( $"{folder}/{PlayerCharacterState.TempFileName}" )
				|| (FileSystem.Data.DirectoryExists( $"{folder}/{PlayerWorldSave.WorldsFolder}" )
					&& FileSystem.Data.FindFile( $"{folder}/{PlayerWorldSave.WorldsFolder}", "*.json" ).Any());
		}
		catch ( Exception e )
		{
			Log.Warning( $"[ClientSaves] could not look in '{playerKey}''s folder: {e.Message}" );
			return false;
		}
	}

	/// <summary>Write the record for <paramref name="playerKey"/> (first seen kept from the file already there).</summary>
	public static bool Write( string playerKey, string steamId, string playerId, string name, string worldName )
	{
		try
		{
			var now = DateTime.UtcNow.ToString( "o" );
			var record = Load( playerKey ) ?? new ClientSaveRecord { FirstSeenUtc = now };
			record.Version = CurrentVersion;
			record.SteamId = steamId ?? "";
			record.PlayerId = playerId ?? "";
			if ( !string.IsNullOrWhiteSpace( name ) )
				record.Name = name;
			if ( string.IsNullOrEmpty( record.FirstSeenUtc ) )
				record.FirstSeenUtc = now;
			record.LastSeenUtc = now;
			record.LastWorld = worldName ?? "";
			FileSystem.Data.CreateDirectory( QuestSaveStore.GetPlayerFolder( playerKey ) );
			FileSystem.Data.WriteAllText( FilePath( playerKey ), JsonSerializer.Serialize( record, JsonOptions ) );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[ClientSaves] could not write '{playerKey}''s record: {e.Message}" );
			return false;
		}
	}

	/// <summary>Every client record on this machine (each player folder holding <see cref="FileName"/>), with its folder's key.</summary>
	public static List<(string Key, ClientSaveRecord Record)> ListAll()
	{
		var list = new List<(string, ClientSaveRecord)>();
		try
		{
			if ( !FileSystem.Data.DirectoryExists( QuestSaveStore.PlayersFolder ) )
				return list;
			foreach ( var folder in FileSystem.Data.FindDirectory( QuestSaveStore.PlayersFolder ) )
			{
				// Only the folders this switch state reads: test_ folders with the test character on, the others with it off
				var isTest = folder.StartsWith( TestCharacter.FolderPrefix, StringComparison.Ordinal );
				if ( isTest != TestCharacter.On )
					continue;
				if ( LoadPath( $"{QuestSaveStore.PlayersFolder}/{folder}/{FileName}" ) is not { } record )
					continue;
				list.Add( (isTest ? folder.Substring( TestCharacter.FolderPrefix.Length ) : folder, record) );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[ClientSaves] could not list the client records: {e.Message}" );
		}
		return list;
	}
}
