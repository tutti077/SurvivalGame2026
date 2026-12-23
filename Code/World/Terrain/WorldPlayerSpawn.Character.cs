namespace Survival;

/// <summary>
/// The players' characters (<see cref="PlayerCharacterState"/>; Mark 2026-12-14, Q24: "character carried across worlds").
/// The host owns every pawn's items, so it keeps every player's character file on its own disk, keyed by Steam id, beside
/// their position files: read when the player arrives, put on the pawn a moment after it spawns
/// (<see cref="CharacterApplyDelaySeconds"/>: its parts have started and a joiner's machine has the pawn to receive the
/// pushes), captured in memory on every position-save tick, written on every world save, when a joiner leaves and when the
/// scene ends. Nothing is written for a player until their saved character is on the pawn, so an early save never replaces
/// a file with an empty pawn. A joined client keeps a copy of its own character (see <see cref="ClientSaveOwnCharacter"/>).
/// <para>
/// A joiner's kept character is given back only to the same Steam id AND player id (Mark 2026-12-23: "if only matches 1 of
/// those then ignore and treat as different player"; <see cref="PlayerIdentity"/>, <see cref="HostLookupClientKey"/>), and it
/// is captured again the frame its items change (<see cref="HostWatchCharacter"/>), so a leave writes what the pawn really held.
/// </para>
/// </summary>
public sealed partial class WorldPlayerSpawn
{
	const float CharacterApplyDelaySeconds = 0.5f;

	/// <summary>Host: the save key (Steam id) of the player <paramref name="pawn"/> belongs to; null when no file is kept for it (not a main.scene player, a second connection on one account).</summary>
	public static string SaveKeyOf( GameObject pawn )
	{
		var player = FindRecord( pawn );
		return player is { Persist: true } ? player.Key : null;
	}

	/// <summary>
	/// Host: the pawn of the player whose save key is <paramref name="saveKey"/> (<see cref="SaveKeyOf"/>), when they are in the
	/// world now; null otherwise. A tame finds its owner again by this after a load or a reconnect (AnimalBrain.Companion.cs).
	/// </summary>
	public static GameObject PawnOfSaveKey( string saveKey )
	{
		var spawn = Current;
		if ( string.IsNullOrEmpty( saveKey ) || spawn is null || !spawn.IsValid() )
			return null;
		foreach ( var player in spawn._players.Values )
		{
			if ( player.Persist && player.Pawn is { IsValid: true } pawn && string.Equals( player.Key, saveKey, StringComparison.Ordinal ) )
				return pawn;
		}
		return null;
	}

	/// <summary>Host / offline: read the player's character file when they arrive (none for a connection whose files are not kept).</summary>
	static void LoadCharacter( PlayerRecord player )
	{
		if ( !player.Persist )
			return;

		player.Character = PlayerCharacterState.Load( player.Key, out player.CharacterUnreadable );
		if ( player.Character is null )
			player.CharacterApplied = true;   // a fresh character: the pawn as it spawns is theirs
	}

	/// <summary>
	/// Host, every frame: once the pawn has been out <see cref="CharacterApplyDelaySeconds"/>, put the saved character on it
	/// (if there is one) and tell a joiner whose files are kept that its pawn now carries its character.
	/// </summary>
	void TickApplyCharacter( PlayerRecord player )
	{
		if ( player.CharacterSettled || player.Pawn is not { IsValid: true } pawn || player.SinceSpawn < CharacterApplyDelaySeconds )
			return;

		player.CharacterSettled = true;
		if ( player.Character is { } saved )
		{
			saved.HostApply( pawn );
			player.CharacterLive = saved;
			player.Character = null;
			player.CharacterApplied = true;
			Log.Info( $"[Character] '{player.Key}' is back: {saved.Describe()}." );
		}

		if ( player.Persist && player.Connection is { } connection && !player.IsLocal )
		{
			using ( Rpc.FilterInclude( connection ) )
				RpcOwnerCharacterApplied();
		}
	}

	/// <summary>Host: remember the pawn's character now (no disk write); kept when the pawn is gone or half torn down.</summary>
	void CaptureCharacter( PlayerRecord player )
	{
		if ( !player.CharacterApplied || !player.Persist )
			return;
		if ( PlayerCharacterState.Capture( player.Pawn ) is { } live )
			player.CharacterLive = live;
	}

	/// <summary>Host: write the player's character file - the pawn now (<paramref name="capture"/>, when it is still whole), else the last capture.</summary>
	void SaveCharacter( PlayerRecord player, bool capture )
	{
		if ( !player.Persist || !player.CharacterApplied || player.CharacterUnreadable )
			return;
		if ( capture )
			CaptureCharacter( player );
		if ( player.CharacterLive is null )
			return;
		if ( PlayerCharacterState.Write( player.Key, player.CharacterLive, _manager?.WorldName ) )
			HostStampClientRecord( player );   // a joiner's record: last seen now (client_saves)
	}

	/// <summary>
	/// Host: capture the pawn's character whenever its bag, hotbar, worn gear or augments change (once, at the end of the
	/// frame, so a move between two grids is seen whole). Without it a leave wrote the capture of up to
	/// <see cref="SaveIntervalSeconds"/> ago (the pawn is destroyed with the connection), so items dropped just before
	/// leaving came back in the bag on a rejoin while also lying on the ground.
	/// </summary>
	void HostWatchCharacter( PlayerRecord player, GameObject pawn )
	{
		if ( !player.Persist || pawn is null || !pawn.IsValid() )
			return;
		void Changed() => player.CharacterDirty = true;
		if ( pawn.Components.Get<PlayerInventory>() is { } inventory )
			inventory.InventoryChanged += Changed;
		if ( pawn.Components.Get<PlayerHotbar>() is { } hotbar )
			hotbar.HotbarChanged += Changed;
		if ( pawn.Components.Get<PlayerEquipment>() is { } equipment )
			equipment.EquipmentChanged += Changed;
		if ( pawn.Components.Get<PlayerAugments>() is { } augments )
			augments.AugmentsChanged += Changed;
	}

	/// <summary>Host, every frame: a pawn whose items changed this frame is captured now (<see cref="HostWatchCharacter"/>).</summary>
	void TickCaptureChangedCharacter( PlayerRecord player )
	{
		if ( !player.CharacterDirty )
			return;
		player.CharacterDirty = false;
		CaptureCharacter( player );
	}

	// ---- a joined client's own copy ----

	/// <summary>Client: the host has put this player's character on its pawn (from then on the pawn is worth keeping).</summary>
	static bool _clientCharacterArmed;
	static PlayerCharacterState _clientCharacterLive;
	static RealTimeSince _sinceClientCharacterCapture;

	static void ClientCharacterReset()
	{
		_clientCharacterArmed = false;
		_clientCharacterLive = null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcOwnerCharacterApplied()
	{
		if ( Networking.IsHost )
			return;
		_clientCharacterArmed = true;
		_sinceClientCharacterCapture = 0f;
	}

	/// <summary>Client, every frame: remember its own pawn's character every few seconds once the host has put it on.</summary>
	void ClientTickCharacter()
	{
		if ( !_clientCharacterArmed || _sinceClientCharacterCapture < SaveIntervalSeconds )
			return;
		_sinceClientCharacterCapture = 0f;
		if ( PlayerCharacterState.Capture( FindOwnPawn(), withTimers: false ) is { } live )
			_clientCharacterLive = live;
	}

	/// <summary>
	/// A joined client leaving the server (quit to menu, quit to desktop, the world scene closing): write its own character
	/// to its own disk, so the character it had on this server comes along into a world it hosts or plays offline. Food and
	/// status effects are left out (their timers are on the host's clock). Only after the host said the pawn carries this
	/// player's character (<see cref="RpcOwnerCharacterApplied"/>), which it never says to a connection whose files it does not
	/// keep (a second connection on one Steam account: local test clients share the host's files).
	/// </summary>
	public static bool ClientSaveOwnCharacter( string reason )
	{
		if ( !Networking.IsActive || Networking.IsHost || !_clientCharacterArmed )
			return false;

		if ( Current is { IsValid: true } spawn && PlayerCharacterState.Capture( spawn.FindOwnPawn(), withTimers: false ) is { } live )
			_clientCharacterLive = live;
		if ( _clientCharacterLive is null )
			return false;

		if ( !PlayerCharacterState.Write( QuestTracker.PlayerKey, _clientCharacterLive, _joined?.WorldName ) )
			return false;
		Log.Info( $"[Character] kept this player's character from the server ({reason}): {_clientCharacterLive.Describe()}." );
		return true;
	}

	// ---- console ----

	[ConCmd( "character_save" )]
	public static void ConCmdCharacterSave()
	{
		if ( !IsAuthority )
		{
			if ( !ClientSaveOwnCharacter( "character_save" ) )
				Log.Info( $"[Character] nothing written: a client keeps its own copy once the host has said its pawn carries its character ({(_clientCharacterArmed ? "it has" : "not yet, or this connection's files are not kept")})." );
			return;
		}

		var spawn = Current;
		if ( spawn is null || !spawn.IsValid() )
		{
			Log.Info( "[Character] no World Player Spawn in this scene (main.scene has one)." );
			return;
		}

		foreach ( var player in spawn._players.Values )
		{
			spawn.SaveCharacter( player, capture: true );
			Log.Info( $"[Character] '{player.Key}'{(player.Persist ? "" : " (not saved: second connection on one account)")}{(player.CharacterUnreadable ? " (not saved: file unreadable)" : "")}: "
				+ $"{(player.CharacterLive is { } live ? live.Describe() : "nothing captured yet")} -> {PlayerCharacterState.FilePath( player.Key )}" );
		}
	}

	/// <summary>
	/// Console: the joiners' characters this machine keeps as a host (<see cref="ClientSaveRecord"/>): folder key, Steam id,
	/// player id, name, what the kept character holds, when they were last here and in which world, and whether they are
	/// in this world now. Works on the main menu too (it reads the disk).
	/// </summary>
	[ConCmd( "client_saves" )]
	public static void ConCmdClientSaves()
	{
		var records = ClientSaveRecord.ListAll();
		if ( records.Count == 0 )
		{
			Log.Info( $"[ClientSaves] no joiner's character kept on this machine{(TestCharacter.On ? " (test character on: only test_ folders are read)" : "")}." );
			return;
		}

		var spawn = Current;
		Log.Info( $"[ClientSaves] {records.Count} joiner record(s) kept on this machine (newest first); a joiner gets one back only when Steam id AND player id match:" );
		foreach ( var (key, record) in records.OrderByDescending( r => r.Record.LastSeenUtc, StringComparer.Ordinal ) )
		{
			var state = PlayerCharacterState.Load( key, out var unreadable );
			var (stacks, items) = state?.CountItems() ?? (0, 0);
			var here = spawn is { IsValid: true } && IsAuthority && spawn._players.Values.Any( p => string.Equals( p.Key, key, StringComparison.Ordinal ) );
			Log.Info( $"  '{key}': Steam id {record.SteamId}, player id {(record.PlayerId.Length > 0 ? record.PlayerId : "-")}, '{record.Name}'; "
				+ $"{(state is not null ? $"{items} items in {stacks} stacks" : unreadable ? "character file unreadable" : "no character kept yet")}; "
				+ $"last seen {record.LastSeenUtc} in '{record.LastWorld}' (first {record.FirstSeenUtc}){(here ? "; in this world now" : "")}." );
		}
	}

	[ConCmd( "character_state" )]
	public static void ConCmdCharacterState( string playerKey = "" )
	{
		var key = string.IsNullOrWhiteSpace( playerKey ) ? QuestTracker.PlayerKey : playerKey.Trim();
		var file = PlayerCharacterState.Load( key, out var unreadable );
		Log.Info( file is not null
			? $"[Character] {PlayerCharacterState.FilePath( key )}: {file.Describe()}"
			: $"[Character] {PlayerCharacterState.FilePath( key )}: {(unreadable ? "unreadable" : "none (a fresh character)")}." );
	}
}
