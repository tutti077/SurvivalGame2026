using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// Who the pawn is (Mark 2026-12-02, T-023): the character name over their head (<see cref="OverheadNameplateHud"/>), the
/// head + skin pair and the stasis suit colour (applied by <see cref="PlayerAnimation"/> after every dress). Host-synced, so
/// every peer draws the same look; the owner sends its choice once and the host validates it (<see cref="RpcHostSetCharacter"/>).
/// <para>The choice is player-scoped: <c>FileSystem.Data/2Tgames/players/&lt;steamid&gt;/character.json</c>, sent on every join.
/// With no save and the host-wide <see cref="DevToolsSettings.CharacterCreatorOnJoin"/> on, the owner's HUD opens
/// Settings → Character at the first join; with it off (the testing default) the pawn keeps the prefab's look and the
/// Steam name. Settings → Character (and <c>character_edit</c>) reopen the page at any time.</para>
/// </summary>
[Title( "Player Character" )]
public sealed class PlayerCharacter : Component
{
	public const int NameMaxLength = 20;
	public const int NameMinLength = 2;
	public const string FileName = "character.json";

	/// <summary>The engine human's seven heads, each with the body material it pairs with (KNOWLEDGE [model]: head choice i = head_0(i+1), group body_0(i+1)).</summary>
	public static readonly (string Label, int Head, string MaterialGroup)[] Heads =
	{
		( "1", 0, "body_01" ), ( "2", 1, "body_02" ), ( "3", 2, "body_03" ), ( "4", 3, "body_04" ),
		( "5", 4, "body_05" ), ( "6", 5, "body_06" ), ( "7", 6, "body_07" ),
	};

	/// <summary>Stasis suit colours (gamma, ≤ 1): a multiply on the suit's grey fabric through the <c>PixelTint</c> attribute (<see cref="PlayerAnimation.SetSuitTint"/>).</summary>
	public static readonly (string Label, Color Tint)[] SuitColors =
	{
		( "Stasis grey", new Color( 1f, 1f, 1f ) ),
		( "Slate blue", new Color( 0.55f, 0.68f, 0.95f ) ),
		( "Moss green", new Color( 0.62f, 0.8f, 0.5f ) ),
		( "Rust", new Color( 0.95f, 0.58f, 0.42f ) ),
		( "Ochre", new Color( 0.98f, 0.84f, 0.45f ) ),
		( "Plum", new Color( 0.76f, 0.55f, 0.85f ) ),
		( "Teal", new Color( 0.45f, 0.84f, 0.8f ) ),
		( "Charcoal", new Color( 0.42f, 0.42f, 0.45f ) ),
	};

	/// <summary>Host-synced: the chosen name; empty = the connection's Steam name.</summary>
	[Sync( SyncFlags.FromHost )] public string CharacterName { get; private set; } = string.Empty;

	/// <summary>Host-synced: index into <see cref="Heads"/>; -1 = the prefab's authored skin.</summary>
	[Sync( SyncFlags.FromHost )] public int HeadIndex { get; private set; } = -1;

	/// <summary>Host-synced: index into <see cref="SuitColors"/>.</summary>
	[Sync( SyncFlags.FromHost )] public int SuitColorIndex { get; private set; }

	/// <summary>The name shown over the pawn: the chosen one, else the owner's Steam name, else the object name.</summary>
	public string DisplayName => !string.IsNullOrEmpty( CharacterName )
		? CharacterName
		: GameObject.Network?.Owner?.DisplayName ?? GameObject.Name;

	/// <summary>The chosen head + skin, or null for the prefab's own.</summary>
	public (string MaterialGroup, int Head)? Skin =>
		HeadIndex >= 0 && HeadIndex < Heads.Length ? (Heads[HeadIndex].MaterialGroup, Heads[HeadIndex].Head) : null;

	public Color SuitTint => SuitColors[Math.Clamp( SuitColorIndex, 0, SuitColors.Length - 1 )].Tint;

	/// <summary>Bumped when a synced field changes on this peer (the HUD / preview compare it).</summary>
	public string LookKey => $"{HeadIndex}|{SuitColorIndex}";

	bool _ownerSent;
	RealTimeSince _sinceStart;

	protected override void OnStart()
	{
		base.OnStart();
		_sinceStart = 0f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !_ownerSent )
			TickOwnerFirstSend();
	}

	/// <summary>
	/// Owner, once: send the saved character, or ask for the creator page. Waits (at most 5 s) for the host's dev settings so a
	/// client follows the host's <see cref="DevToolsSettings.CharacterCreatorOnJoin"/>, not its own saved value.
	/// </summary>
	void TickOwnerFirstSend()
	{
		var vitals = Components.Get<PlayerVitals>();
		if ( vitals is null || !vitals.IsLocalInputOwnedPawn() )
			return;
		if ( !DevToolsSettings.HostSettingsKnown && _sinceStart < 5f )
			return;

		_ownerSent = true;
		var saved = LoadLocal();
		if ( saved is not null )
		{
			Submit( saved.Name, saved.Head, saved.SuitColor, save: false );
			return;
		}

		if ( DevToolsSettings.CharacterCreatorOnJoin )
			CreatorRequested = true;
	}

	/// <summary>Owner's HUD: open Settings → Character (set once at the first join, cleared by the HUD).</summary>
	public bool CreatorRequested { get; set; }

	/// <summary>Owner: commit a choice — saved to <c>character.json</c> and sent to the host.</summary>
	public void Submit( string name, int head, int suitColor, bool save = true )
	{
		name = SanitizeName( name );
		head = Math.Clamp( head, -1, Heads.Length - 1 );
		suitColor = Math.Clamp( suitColor, 0, SuitColors.Length - 1 );
		if ( save )
			SaveLocal( new SaveFile { Name = name, Head = head, SuitColor = suitColor } );

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			RpcHostSetCharacter( name, head, suitColor );
		else
			HostApply( name, head, suitColor );
	}

	[Rpc.Host( NetFlags.Reliable )]
	void RpcHostSetCharacter( string name, int head, int suitColor )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		// Only the pawn's own client names it.
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;
		HostApply( name, head, suitColor );
	}

	/// <summary>Host: the one validation (length, characters, table ranges); the owner's file is never trusted.</summary>
	void HostApply( string name, int head, int suitColor )
	{
		CharacterName = SanitizeName( name );
		HeadIndex = Math.Clamp( head, -1, Heads.Length - 1 );
		SuitColorIndex = Math.Clamp( suitColor, 0, SuitColors.Length - 1 );
	}

	/// <summary>Letters, digits, space, - _ ' . only; runs of spaces collapse; 2–20 characters, else empty (the Steam name).</summary>
	public static string SanitizeName( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) )
			return string.Empty;

		var sb = new StringBuilder( NameMaxLength );
		var space = false;
		foreach ( var ch in name.Trim() )
		{
			if ( sb.Length >= NameMaxLength )
				break;
			if ( char.IsWhiteSpace( ch ) )
			{
				space = sb.Length > 0;
				continue;
			}
			if ( !char.IsLetterOrDigit( ch ) && ch is not ('-' or '_' or '\'' or '.') )
				continue;
			if ( space && sb.Length < NameMaxLength - 1 )
				sb.Append( ' ' );
			space = false;
			sb.Append( ch );
		}

		return sb.Length >= NameMinLength ? sb.ToString() : string.Empty;
	}

	// ---- player-scoped save ----

	public sealed class SaveFile
	{
		[JsonPropertyName( "name" )] public string Name { get; set; } = string.Empty;
		[JsonPropertyName( "head" )] public int Head { get; set; } = -1;
		[JsonPropertyName( "suitColor" )] public int SuitColor { get; set; }
		/// <summary>"This world only" (<see cref="CharacterWorldLock"/>): the lock id of the one world this character may start or join; "" = none.</summary>
		[JsonPropertyName( "lockedWorldId" )] public string LockedWorldId { get; set; } = string.Empty;
		/// <summary>That world's name when the lock was written (for "Locked to ..." on the menu).</summary>
		[JsonPropertyName( "lockedWorldName" )] public string LockedWorldName { get; set; } = string.Empty;
		/// <summary>The back door (<c>character_unlock</c>): the lock id it was freed from. Coming back to that world is announced to everyone there.</summary>
		[JsonPropertyName( "leftLockedWorldId" )] public string LeftLockedWorldId { get; set; } = string.Empty;
		[JsonPropertyName( "leftLockedWorldName" )] public string LeftLockedWorldName { get; set; } = string.Empty;
	}

	static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	/// <summary>The picked character's key (<see cref="CharacterRoster"/>: the Steam id for the original character).</summary>
	static string LocalPlayerKey() => CharacterRoster.LocalKey;

	static string FilePathFor( string playerKey ) => $"{QuestSaveStore.GetPlayerFolder( playerKey )}/{FileName}";

	static string LocalFilePath => FilePathFor( LocalPlayerKey() );

	/// <summary>This machine's player's saved character; null = none yet.</summary>
	public static SaveFile LoadLocal() => LoadFor( LocalPlayerKey() );

	/// <summary>The saved look of character <paramref name="playerKey"/>; null = none (the main menu's character list reads every character's).</summary>
	public static SaveFile LoadFor( string playerKey )
	{
		var path = FilePathFor( playerKey );
		try
		{
			if ( !FileSystem.Data.FileExists( path ) )
				return null;
			return JsonSerializer.Deserialize<SaveFile>( FileSystem.Data.ReadAllText( path ), JsonOptions );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Character] could not read '{path}': {ex.Message}" );
			return null;
		}
	}

	static void SaveLocal( SaveFile file ) => SaveFor( LocalPlayerKey(), file );

	/// <summary>
	/// Write character <paramref name="playerKey"/>'s look (sanitized here). The world lock fields already in the file are kept
	/// (a look edit never frees or locks a character); <see cref="WriteLockFor"/> is the one writer of those.
	/// </summary>
	public static void SaveFor( string playerKey, SaveFile file )
	{
		if ( LoadFor( playerKey ) is { } existing )
		{
			file.LockedWorldId = existing.LockedWorldId ?? string.Empty;
			file.LockedWorldName = existing.LockedWorldName ?? string.Empty;
			file.LeftLockedWorldId = existing.LeftLockedWorldId ?? string.Empty;
			file.LeftLockedWorldName = existing.LeftLockedWorldName ?? string.Empty;
		}
		else
		{
			file.LockedWorldId = file.LockedWorldName = file.LeftLockedWorldId = file.LeftLockedWorldName = string.Empty;
		}
		WriteFile( playerKey, file );
	}

	/// <summary>Write character <paramref name="playerKey"/>'s world lock fields (<see cref="CharacterWorldLock"/>), keeping its look (a blank look when it has no character.json yet).</summary>
	public static bool WriteLockFor( string playerKey, string lockedId, string lockedName, string leftId, string leftName )
	{
		var file = LoadFor( playerKey ) ?? new SaveFile();
		file.LockedWorldId = lockedId ?? string.Empty;
		file.LockedWorldName = lockedName ?? string.Empty;
		file.LeftLockedWorldId = leftId ?? string.Empty;
		file.LeftLockedWorldName = leftName ?? string.Empty;
		return WriteFile( playerKey, file );
	}

	static bool WriteFile( string playerKey, SaveFile file )
	{
		var path = FilePathFor( playerKey );
		try
		{
			file.Name = SanitizeName( file.Name );
			file.Head = Math.Clamp( file.Head, -1, Heads.Length - 1 );
			file.SuitColor = Math.Clamp( file.SuitColor, 0, SuitColors.Length - 1 );
			file.LockedWorldId ??= string.Empty;
			file.LockedWorldName ??= string.Empty;
			file.LeftLockedWorldId ??= string.Empty;
			file.LeftLockedWorldName ??= string.Empty;
			var folder = QuestSaveStore.GetPlayerFolder( playerKey );
			if ( !FileSystem.Data.DirectoryExists( folder ) )
				FileSystem.Data.CreateDirectory( folder );
			FileSystem.Data.WriteAllText( path, JsonSerializer.Serialize( file, JsonOptions ) );
			return true;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Character] could not save '{path}': {ex.Message}" );
			return false;
		}
	}

	/// <summary>The local player's pawn character (the one this machine's input drives).</summary>
	public static PlayerCharacter FindLocal( Scene scene )
	{
		if ( scene is null || !scene.IsValid() )
			return null;
		foreach ( var c in scene.GetAllComponents<PlayerCharacter>() )
		{
			if ( c.Components.Get<PlayerVitals>() is { } v && v.IsLocalInputOwnedPawn() )
				return c;
		}
		return null;
	}

	[ConCmd( "character_edit", Help = "Open Settings → Character: name, head and suit colour of your character." )]
	public static void ConCmdEdit()
	{
		if ( FindLocal( Sandbox.Game.ActiveScene ) is not { } c )
		{
			Log.Warning( "[Character] no local player pawn." );
			return;
		}
		c.CreatorRequested = true;
	}

	[ConCmd( "character_reset", Help = "Delete your saved character (character.json): the next join asks again when the creator setting is on." )]
	public static void ConCmdReset()
	{
		var path = LocalFilePath;
		// A "this world only" lock lives in this file too: it is not a back door (character_unlock is), so it stays, with a blank look
		if ( LoadLocal() is { } saved && (!string.IsNullOrEmpty( saved.LockedWorldId ) || !string.IsNullOrEmpty( saved.LeftLockedWorldId )) )
		{
			WriteFile( LocalPlayerKey(), new SaveFile
			{
				LockedWorldId = saved.LockedWorldId, LockedWorldName = saved.LockedWorldName,
				LeftLockedWorldId = saved.LeftLockedWorldId, LeftLockedWorldName = saved.LeftLockedWorldName,
			} );
			Log.Info( $"[Character] {path}: look cleared; its world lock kept (character_unlock frees it)." );
			return;
		}
		if ( FileSystem.Data.FileExists( path ) )
			FileSystem.Data.DeleteFile( path );
		Log.Info( $"[Character] {path} removed." );
	}

	[ConCmd( "character_info", Help = "Every player pawn's synced character: name, head, suit colour." )]
	public static void ConCmdInfo()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null )
			return;
		foreach ( var c in scene.GetAllComponents<PlayerCharacter>() )
			Log.Info( $"[Character] {c.GameObject.Name}: name '{c.DisplayName}' (chosen '{c.CharacterName}'), head {c.HeadIndex}, suit {c.SuitColorIndex} {SuitColors[Math.Clamp( c.SuitColorIndex, 0, SuitColors.Length - 1 )].Label}" );
	}
}
