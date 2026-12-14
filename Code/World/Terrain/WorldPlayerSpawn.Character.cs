namespace Survival;

/// <summary>
/// The players' characters (<see cref="PlayerCharacterState"/>; Mark 2026-12-14, Q24: "character carried across worlds").
/// The host owns every pawn's items, so it keeps every player's character file on its own disk, keyed by Steam id, beside
/// their position files: read when the player arrives, put on the pawn a moment after it spawns
/// (<see cref="CharacterApplyDelaySeconds"/>: its parts have started and a joiner's machine has the pawn to receive the
/// pushes), captured in memory on every position-save tick, written on every world save, when a joiner leaves and when the
/// scene ends. Nothing is written for a player until their saved character is on the pawn, so an early save never replaces
/// a file with an empty pawn. A joined client keeps a copy of its own character (see <see cref="ClientSaveOwnCharacter"/>).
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
		PlayerCharacterState.Write( player.Key, player.CharacterLive, _manager?.WorldName );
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
