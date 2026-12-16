using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// Who the pawn is (Mark 2026-12-02, T-023): the character name over their head (<see cref="OverheadNameplateHud"/>), the
/// head + skin pair and the stasis suit colour (applied by <see cref="PlayerAnimation"/> after every dress), and since
/// 2026-12-16 the look (<see cref="CharacterAppearance"/>: body, skin tone, hair style, hair colour; drawn on the player model
/// by <see cref="CharacterLook"/>). The engine head is no longer picked by hand: it follows the skin tone
/// (<see cref="CharacterLook.EngineHeadFor"/>) for the hidden engine body and the first-person arms. Host-synced, so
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

	/// <summary>Host-synced: <see cref="CharacterLook.Male"/> or <see cref="CharacterLook.Female"/>.</summary>
	[Sync( SyncFlags.FromHost )] public int Body { get; private set; } = CharacterLook.Male;

	/// <summary>Host-synced: index into <see cref="CharacterLook.SkinTones"/>.</summary>
	[Sync( SyncFlags.FromHost )] public int SkinTone { get; private set; } = CharacterLook.DefaultSkinTone;

	/// <summary>Host-synced: a style id on the body's list (<see cref="CharacterLook.HairStylesFor"/>), e.g. "short_crop" or "bald".</summary>
	[Sync( SyncFlags.FromHost )] public string HairStyle { get; private set; } = CharacterLook.DefaultMaleHair;

	/// <summary>Host-synced: index into <see cref="CharacterLook.HairColors"/>.</summary>
	[Sync( SyncFlags.FromHost )] public int HairColor { get; private set; } = CharacterLook.DefaultHairColor;

	/// <summary>The synced look, validated (a value still in flight from the host may be out of range for a frame).</summary>
	public CharacterAppearance Appearance => new CharacterAppearance( Body, SkinTone, HairStyle, HairColor ).Validated();

	/// <summary>The name shown over the pawn: the chosen one, else the owner's Steam name, else the object name.</summary>
	public string DisplayName => !string.IsNullOrEmpty( CharacterName )
		? CharacterName
		: GameObject.Network?.Owner?.DisplayName ?? GameObject.Name;

	/// <summary>The chosen head + skin, or null for the prefab's own.</summary>
	public (string MaterialGroup, int Head)? Skin =>
		HeadIndex >= 0 && HeadIndex < Heads.Length ? (Heads[HeadIndex].MaterialGroup, Heads[HeadIndex].Head) : null;

	public Color SuitTint => SuitColors[Math.Clamp( SuitColorIndex, 0, SuitColors.Length - 1 )].Tint;

	/// <summary>Bumped when a synced field changes on this peer (the HUD / preview compare it).</summary>
	public string LookKey => $"{HeadIndex}|{SuitColorIndex}|{Appearance.Key}";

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
			Submit( saved.Name, saved.Head, saved.SuitColor, saved.Appearance, save: false );
			return;
		}

		if ( DevToolsSettings.CharacterCreatorOnJoin )
			CreatorRequested = true;
	}

	/// <summary>Owner's HUD: open Settings → Character (set once at the first join, cleared by the HUD).</summary>
	public bool CreatorRequested { get; set; }

	/// <summary>Owner: commit a choice — saved to <c>character.json</c> and sent to the host.</summary>
	public void Submit( string name, int head, int suitColor, CharacterAppearance look, bool save = true )
	{
		name = SanitizeName( name );
		head = Math.Clamp( head, -1, Heads.Length - 1 );
		suitColor = Math.Clamp( suitColor, 0, SuitColors.Length - 1 );
		look = look.Validated();
		if ( save )
			SaveLocal( new SaveFile { Name = name, Head = head, SuitColor = suitColor }.WithAppearance( look ) );

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			RpcHostSetCharacter( name, head, suitColor, look.Body, look.SkinTone, look.HairStyle, look.HairColor );
		else
			HostApply( name, head, suitColor, look );
	}

	[Rpc.Host( NetFlags.Reliable )]
	void RpcHostSetCharacter( string name, int head, int suitColor, int body, int skinTone, string hairStyle, int hairColor )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		// Only the pawn's own client names it.
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;
		HostApply( name, head, suitColor, new CharacterAppearance( body, skinTone, hairStyle, hairColor ) );
	}

	/// <summary>Host: the one validation (length, characters, table ranges, the hair on the body's list); the owner's file is never trusted.</summary>
	void HostApply( string name, int head, int suitColor, CharacterAppearance look )
	{
		CharacterName = SanitizeName( name );
		HeadIndex = Math.Clamp( head, -1, Heads.Length - 1 );
		SuitColorIndex = Math.Clamp( suitColor, 0, SuitColors.Length - 1 );
		look = look.Validated();
		Body = look.Body;
		SkinTone = look.SkinTone;
		HairStyle = look.HairStyle;
		HairColor = look.HairColor;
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
		/// <summary>The look (2026-12-16). A file written before it has none of these: male, the painted (middle) tone, short crop, medium brown.</summary>
		[JsonPropertyName( "body" )] public int Body { get; set; } = CharacterLook.Male;
		[JsonPropertyName( "skinTone" )] public int SkinTone { get; set; } = CharacterLook.DefaultSkinTone;
		[JsonPropertyName( "hairStyle" )] public string HairStyle { get; set; } = CharacterLook.DefaultMaleHair;
		[JsonPropertyName( "hairColor" )] public int HairColor { get; set; } = CharacterLook.DefaultHairColor;
		/// <summary>"This world only" (<see cref="CharacterWorldLock"/>): the lock id of the one world this character may start or join; "" = none.</summary>
		[JsonPropertyName( "lockedWorldId" )] public string LockedWorldId { get; set; } = string.Empty;
		/// <summary>That world's name when the lock was written (for "Locked to ..." on the menu).</summary>
		[JsonPropertyName( "lockedWorldName" )] public string LockedWorldName { get; set; } = string.Empty;
		/// <summary>The back door (<c>character_unlock</c>): the lock id it was freed from. Coming back to that world is announced to everyone there.</summary>
		[JsonPropertyName( "leftLockedWorldId" )] public string LeftLockedWorldId { get; set; } = string.Empty;
		[JsonPropertyName( "leftLockedWorldName" )] public string LeftLockedWorldName { get; set; } = string.Empty;

		/// <summary>The file's look, validated.</summary>
		[JsonIgnore] public CharacterAppearance Appearance => new CharacterAppearance( Body, SkinTone, HairStyle, HairColor ).Validated();

		/// <summary>Set the look fields (validated); returns this file.</summary>
		public SaveFile WithAppearance( CharacterAppearance look )
		{
			look = look.Validated();
			Body = look.Body;
			SkinTone = look.SkinTone;
			HairStyle = look.HairStyle;
			HairColor = look.HairColor;
			return this;
		}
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
			var file = JsonSerializer.Deserialize<SaveFile>( FileSystem.Data.ReadAllText( path ), JsonOptions );
			return file?.WithAppearance( file.Appearance );     // out of range or a hair of the other body: clamped on load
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
			file.WithAppearance( file.Appearance );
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

	[ConCmd( "character_edit", Help = "Open Settings → Character: name, body, skin tone, hair, hair colour and suit colour of your character." )]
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

	[ConCmd( "character_info", Help = "Every player pawn's synced character: name, body, skin tone, hair, hair colour, engine head, suit colour." )]
	public static void ConCmdInfo()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null )
			return;
		foreach ( var c in scene.GetAllComponents<PlayerCharacter>() )
		{
			var look = c.Appearance;
			Log.Info( $"[Character] {c.GameObject.Name}: name '{c.DisplayName}' (chosen '{c.CharacterName}'), {CharacterLook.BodyLabels[look.Body]}, skin {look.SkinTone} {CharacterLook.SkinLabel( look.SkinTone )}, "
				+ $"hair {look.HairStyle} {CharacterLook.HairColorLabel( look.HairColor )}, head {c.HeadIndex}, suit {c.SuitColorIndex} {SuitColors[Math.Clamp( c.SuitColorIndex, 0, SuitColors.Length - 1 )].Label}" );
		}
	}

	/// <summary>
	/// Try a look on your own pawn without the menu (saved like Settings → Character's Done). Arguments left out keep what
	/// the character has; the hair is an id (short_crop, buzz_cut, shaggy, long_tied_back, long_loose, ponytail, braid, bob, bald).
	/// </summary>
	[ConCmd( "character_look", Help = "Set your character's look: character_look [body 0|1] [skin 0-9] [hair id] [hair colour 0-9]. No argument prints the lists." )]
	public static void ConCmdLook( string body = "", string skin = "", string hair = "", string hairColor = "" )
	{
		if ( string.IsNullOrWhiteSpace( body ) )
		{
			Log.Info( "[Character] body: 0 Male, 1 Female" );
			Log.Info( "[Character] skin: " + string.Join( ", ", CharacterLook.SkinTones.Select( ( t, i ) => $"{i} {t.Label}" ) ) );
			Log.Info( "[Character] hair (male): " + string.Join( ", ", CharacterLook.HairStylesFor( CharacterLook.Male ).Select( h => h.Id ) ) );
			Log.Info( "[Character] hair (female): " + string.Join( ", ", CharacterLook.HairStylesFor( CharacterLook.Female ).Select( h => h.Id ) ) );
			Log.Info( "[Character] hair colour: " + string.Join( ", ", CharacterLook.HairColors.Select( ( t, i ) => $"{i} {t.Label}" ) ) );
			return;
		}
		if ( FindLocal( Sandbox.Game.ActiveScene ) is not { } c )
		{
			Log.Warning( "[Character] no local player pawn." );
			return;
		}
		var look = c.Appearance;
		var newBody = int.TryParse( body, out var b ) ? CharacterLook.ClampBody( b ) : look.Body;
		var newSkin = int.TryParse( skin, out var s ) ? s : look.SkinTone;
		var newHair = string.IsNullOrWhiteSpace( hair ) ? CharacterLook.HairForNewBody( newBody, look.HairStyle ) : hair;
		var newColor = int.TryParse( hairColor, out var h ) ? h : look.HairColor;
		look = new CharacterAppearance( newBody, newSkin, newHair, newColor ).Validated();
		c.Submit( c.CharacterName, CharacterLook.EngineHeadFor( look.SkinTone ), c.SuitColorIndex, look );
		Log.Info( $"[Character] look: {CharacterLook.BodyLabels[look.Body]}, {CharacterLook.SkinLabel( look.SkinTone )}, {CharacterLook.HairLabel( look.HairStyle )}, {CharacterLook.HairColorLabel( look.HairColor )}." );
	}
}
