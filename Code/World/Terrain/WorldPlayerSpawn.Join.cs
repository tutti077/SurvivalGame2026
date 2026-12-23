using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// Joining the host's main.scene world (2026-12-14; a PC playtest had both joiners connect but get no pawn and no
/// ground). A joining client knows nothing of the host's save, so it asks, and the host answers that one connection:
/// <list type="number">
/// <item>The client's <see cref="TerrainWorldManager"/> waits (load screen "Joining World") and asks the host
/// (<see cref="RpcHostJoinRequest"/>, again every <see cref="JoinRetrySeconds"/> until answered - a request sent while
/// the join was still settling, or while the host was still loading, is simply not answered).</item>
/// <item>The host, once its own world is ready, answers once per connection: the world's name, seed, game ID and the
/// host's resolved generation settings (the joiner has no copy of the host's world.json and must not read its own save
/// of the same name), where this player starts (their saved spot from <see cref="PlayerWorldSave"/> on the host's disk,
/// or the pod landing centre on a first visit), then the world's changes so far: every voxel stroke and the scatter
/// memory (felled trees, mined rocks, picked bushes). Changes made after that reach the client as they happen.</item>
/// <item>The client loads its world streamed around its start spot (ground and colliders under it), and when its load
/// screen has gone tells the host (<see cref="RpcHostJoinWorldReady"/>, repeated until its pawn exists).</item>
/// <item>The host clones the player prefab, network-spawns it owned by that connection and either leaves it at the
/// saved spot or lets the <see cref="StasisPodSpawner"/> fly it in, exactly like its own pawn.</item>
/// </list>
/// The joiner's machine then streams its own ground around its own camera wherever it goes; the host loads ground around
/// every remote pawn too (TerrainWorldManager.RemoteGround.cs), so host-side physics works there as well.
/// </summary>
public sealed partial class WorldPlayerSpawn
{
	const float JoinRetrySeconds = 2f;
	/// <summary>Voxel strokes per join message (about 25 KB of JSON).</summary>
	const int JoinEditBatch = 100;
	/// <summary>Scatter memory rows per join message.</summary>
	const int JoinScatterBatch = 400;

	/// <summary>The host's world as a joining client received it.</summary>
	public sealed class JoinedWorld
	{
		public string WorldName = "";
		public int WorldSeed;
		public string WorldId = "";
		/// <summary>The host's generation settings (null if they could not be read: the client then resolves its own).</summary>
		public TerrainPreviewSettings Settings;
	}

	/// <summary>One scatter memory row on the wire: T 0 = felled / mined (S = stage or section mask), 1 = rock gone, 2 = picked (H = game hour, -1 = no clock).</summary>
	sealed class ScatterRow
	{
		public string K { get; set; } = "";
		public int T { get; set; }
		public int S { get; set; }
		public double H { get; set; }
	}

	static readonly JsonSerializerOptions WireJson = new() { WriteIndented = false };

	// ---- client state: one join per world scene load (ClientJoinReset from TerrainWorldManager.OnStart) ----

	/// <summary>Asking for the world; Password: the host wants the world's password (prompt up); PasswordSent: typed, "Connecting..." (WorldPlayerSpawn.Password.cs).</summary>
	enum JoinStage { Asking, Password, PasswordSent, Receiving, Received, Taken }

	static JoinStage _joinStage;
	static RealTimeSince _sinceJoinAsk;
	static JoinedWorld _joined;
	static string _joinSettingsJson;
	static Vector3 _joinStart;
	static bool _joinReturning;
	static int _joinEditsExpected, _joinEditsGot, _joinScatterExpected, _joinScatterGot;

	/// <summary>Client: its own pawn arrived (the host spawned it).</summary>
	bool _clientPawnSeen;
	RealTimeSince _sinceReadySent;
	RealTimeSince _sinceOwnPawnScan;

	/// <summary>Client, world scene start: forget any earlier join and start asking.</summary>
	public static void ClientJoinReset()
	{
		_joinStage = JoinStage.Asking;
		_sinceJoinAsk = JoinRetrySeconds;
		_joined = null;
		_joinSettingsJson = null;
		_joinStart = default;
		_joinReturning = false;
		_joinEditsExpected = _joinEditsGot = _joinScatterExpected = _joinScatterGot = 0;
		ClientCharacterReset();
		ClientPasswordReset();
		ClientCharacterLockReset();
	}

	/// <summary>Client, every frame while its terrain waits: ask the host for its world until the answer starts arriving (not while the password prompt is up).</summary>
	public static void ClientTickJoinRequest()
	{
		if ( ClientTickPasswordFailed() || _characterRefused )
			return;
		if ( _joinStage is not (JoinStage.Asking or JoinStage.PasswordSent) || _sinceJoinAsk < JoinRetrySeconds )
			return;
		_sinceJoinAsk = 0f;
		// The character's "this world only" state goes along: the host checks it before anything of the world is sent (WorldPlayerSpawn.CharacterLock.cs)
		var character = CharacterRoster.Selected;
		// The player id goes along too: the host gives back a kept character only when Steam id and player id both match (PlayerIdentity)
		RpcHostJoinRequest( character.Id, PlayerIdentity.LocalPlayerId, character.DisplayName, character.LockedWorldId, character.LockedWorldName, character.LeftLockedWorldId, character.IsFresh );
	}

	/// <summary>Client: the host's whole answer is in - take the world once (the terrain then loads it).</summary>
	public static bool TryTakeJoinedWorld( out JoinedWorld world )
	{
		world = null;
		if ( _joinStage != JoinStage.Received || _joined is null )
			return false;

		if ( !string.IsNullOrWhiteSpace( _joinSettingsJson ) )
		{
			try
			{
				_joined.Settings = JsonSerializer.Deserialize<TerrainPreviewSettings>( _joinSettingsJson, WorldSaveRecipe.JsonOptions );
			}
			catch ( Exception e )
			{
				Log.Warning( $"[WorldPlayerSpawn] the host's generation settings were unreadable ({e.Message}); generating from this machine's own settings, the ground may not match the host's." );
			}
		}

		_joinSettingsJson = null;
		_joinStage = JoinStage.Taken;
		world = _joined;
		return true;
	}

	/// <summary>Client: where the host said this player starts (metres, xy). False before the answer.</summary>
	static bool TryGetJoinStartMeters( out Vector2 xyMeters )
	{
		xyMeters = default;
		if ( _joinStage is JoinStage.Asking or JoinStage.Receiving )
			return false;
		var meters = TerrainWorldUnits.EngineToMeters( _joinStart );
		xyMeters = new Vector2( meters.x, meters.y );
		return true;
	}

	/// <summary>Client, every frame: once its world is ready, tell the host until its own pawn shows up.</summary>
	void ClientTickJoin( TerrainWorldManager manager )
	{
		if ( _clientPawnSeen || _joinStage != JoinStage.Taken || manager is null || !manager.IsValid() || !manager.IsWorldReady )
			return;

		if ( _sinceOwnPawnScan >= 0.25f )
		{
			_sinceOwnPawnScan = 0f;
			if ( FindOwnPawn() is { } own )
			{
				_clientPawnSeen = true;
				// Put back at its saved spot: no dark pod-arrival grace (the host can only set that on its own pawns).
				if ( _joinReturning )
					own.Components.Get<PlayerMovement>()?.SkipPodSpawnGrace();
				Log.Info( $"[WorldPlayerSpawn] joined '{manager.WorldName}': own pawn '{own.Name}' at {own.WorldPosition} ({(_joinReturning ? "back at the saved spot" : "arriving by pod")})." );
				return;
			}
		}

		if ( _sinceReadySent < JoinRetrySeconds )
			return;
		_sinceReadySent = 0f;
		RpcHostJoinWorldReady();
	}

	GameObject FindOwnPawn()
	{
		foreach ( var vitals in Scene.GetAllComponents<PlayerVitals>() )
		{
			var go = vitals?.GameObject;
			if ( go is null || !go.IsValid() || go.Network is not { Active: true } || go.IsProxy )
				continue;
			if ( go.Components.Get<PlayerController>() is null )
				continue;
			return go;
		}
		return null;
	}

	// ---- host ----

	/// <summary>Host: each joiner's picked character (<see cref="CharacterRoster"/> id, "" = their original), from their join request.</summary>
	static readonly Dictionary<Guid, string> _joinCharacterIds = new();
	/// <summary>Host: each joiner's player id (<see cref="PlayerIdentity"/>, "" = none or not a valid one), from their join request.</summary>
	static readonly Dictionary<Guid, string> _joinPlayerIds = new();

	/// <summary>Client → host: send me your world (answered once per connection, when the host's world is ready), with the picked character, its player id and its "this world only" state.</summary>
	[Rpc.Host( NetFlags.Reliable )]
	static void RpcHostJoinRequest( string characterId, string playerId, string characterName, string lockId, string lockName, string leftLockId, bool fresh )
	{
		if ( !Networking.IsHost || Rpc.Caller is not { } caller )
			return;
		_joinCharacterIds[caller.Id] = CharacterRoster.SanitizeId( characterId );
		_joinPlayerIds[caller.Id] = PlayerIdentity.Sanitize( playerId );
		_joinCharacterLocks[caller.Id] = new JoinCharacterLock
		{
			Name = PlayerCharacter.SanitizeName( characterName ),
			LockId = lockId ?? "",
			LockName = lockName ?? "",
			LeftLockId = leftLockId ?? "",
			Fresh = fresh,
		};
		Current?.HostAnswerJoin( caller );
	}

	/// <summary>Client → host: my world is loaded around my start spot - spawn my pawn.</summary>
	[Rpc.Host( NetFlags.Reliable )]
	static void RpcHostJoinWorldReady()
	{
		if ( !Networking.IsHost || Rpc.Caller is not { } caller )
			return;
		Current?.HostSpawnJoined( caller );
	}

	void HostAnswerJoin( Connection caller )
	{
		if ( Connection.Local is { } local && caller.Id == local.Id )
			return;
		_manager ??= Scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( _manager is null || !_manager.IsValid() || !_manager.IsWorldReady )
			return;   // still loading: the client asks again
		if ( _players.ContainsKey( caller.Id ) )
			return;   // answered already (a repeat sent before the answer landed)
		if ( !HostJoinAllowed( caller ) )
			return;   // a password-protected world: nothing of it goes out before the right password (WorldPlayerSpawn.Password.cs)
		if ( !HostCharacterLockAllows( caller, out var lockVerdict ) )
			return;   // "this world only": a character not made for this world, or one locked to another (WorldPlayerSpawn.CharacterLock.cs)

		var key = HostKeyFor( caller, out var persist, out var keyNote );
		var saved = persist ? PlayerWorldSave.Load( key, _manager.WorldId ) : null;
		var player = new PlayerRecord { Connection = caller, Key = key, Persist = persist, Saved = saved };
		if ( lockVerdict == CharacterWorldLock.Verdict.Return )
			player.AnnounceAfterSpawn = CharacterWorldLock.ReturnAnnouncement( _joinCharacterLocks.GetValueOrDefault( caller.Id )?.Name );
		_players[caller.Id] = player;
		HostStampClientRecord( player, caller );
		Log.Info( $"[ClientSaves] {ConnectionIdentity.Format( caller )} plays as '{key}': {keyNote}." );
		ReadLanding( player );
		ReadPartyRaid( player );
		LoadCharacter( player );
		var start = saved?.Position ?? PodCentre();

		string settingsJson;
		try
		{
			settingsJson = JsonSerializer.Serialize( _manager.BuildGenerationSettings(), WorldSaveRecipe.JsonOptions );
		}
		catch ( Exception e )
		{
			settingsJson = "";
			Log.Warning( $"[WorldPlayerSpawn] could not write the generation settings for '{key}': {e.Message}" );
		}

		var edits = _manager.HostVoxelEditsForJoin();
		var scatter = HostScatterRows();
		var worldLockId = HostWorldCharacterLockId();
		using ( Rpc.FilterInclude( caller ) )
		{
			// Accepted into a "this world only" world: the joiner's character is locked to it from now on (written on the joiner's machine)
			if ( worldLockId.Length > 0 )
				RpcJoinCharacterLock( worldLockId, _manager.WorldName );
			RpcJoinBegin( _manager.WorldName, _manager.WorldSeed, _manager.WorldId, settingsJson, start, saved is not null, edits.Count, scatter.Count );
			for ( var i = 0; i < edits.Count; i += JoinEditBatch )
				RpcJoinVoxelEdits( JsonSerializer.Serialize( edits.GetRange( i, Math.Min( JoinEditBatch, edits.Count - i ) ), WireJson ) );
			for ( var i = 0; i < scatter.Count; i += JoinScatterBatch )
				RpcJoinScatter( JsonSerializer.Serialize( scatter.GetRange( i, Math.Min( JoinScatterBatch, scatter.Count - i ) ), WireJson ) );
			RpcJoinEnd();
		}

		Log.Info( $"[WorldPlayerSpawn] {ConnectionIdentity.Format( caller )} ('{key}'{(persist ? "" : ", this session only")}) joining '{_manager.WorldName}': "
			+ $"{(saved is not null ? $"back at {saved.Position}" : "first visit, pod")}; sent {edits.Count} voxel strokes, {scatter.Count} scatter rows." );
	}

	void HostSpawnJoined( Connection caller )
	{
		if ( _manager is null || !_manager.IsValid() || !_players.TryGetValue( caller.Id, out var player ) || player.IsLocal )
			return;
		if ( player.Pawn is not null )
			return;   // spawned already (a repeat)
		SpawnPawn( _manager, player );
	}

	/// <summary>
	/// The joiner's player key (<see cref="PlayerWorldSave"/>, <see cref="PlayerCharacterState"/>, beds): which of the host's player
	/// folders they play under (<see cref="HostLookupClientKey"/>). Two connections on one key (local test clients share the host's
	/// Steam id) cannot share one file - the later one plays this session under a key of its own and nothing of it is kept
	/// (<paramref name="persist"/> false: no file is read or written).
	/// </summary>
	string HostKeyFor( Connection caller, out bool persist, out string note )
	{
		var key = HostLookupClientKey( caller, out persist, out note );
		if ( !persist )
			return key;
		foreach ( var other in _players.Values )
		{
			if ( !string.Equals( other.Key, key, StringComparison.Ordinal ) )
				continue;
			persist = false;
			note = $"'{key}' is already playing (a second connection on one account): this session only";
			return $"{key}_{caller.Id:N}";
		}
		return key;
	}

	/// <summary>A connection's Steam id as a key ("local" with none).</summary>
	static string SteamKeyOf( Connection connection )
	{
		var steam = connection?.SteamId.ValueUnsigned ?? 0UL;
		return steam != 0UL ? steam.ToString() : "local";
	}

	/// <summary>
	/// Host: which of its player folders a joiner's files are kept in (no file is written here). Mark 2026-12-23: "Has to match
	/// steam id and player id to actually use the inventory they have saved, if only matches 1 of those then ignore and treat
	/// as different player". The folder of their Steam id and character (<see cref="CharacterRoster.KeyFor"/>, as before) is
	/// theirs when its <see cref="ClientSaveRecord"/> names both their Steam id and their player id (<see cref="PlayerIdentity"/>),
	/// or when it has no record yet (first time here, or files kept before player ids - those were already keyed by Steam id and
	/// character, and are taken as theirs). A record naming another player id is someone else's: they get a folder of their own,
	/// <c>&lt;key&gt;_p&lt;player id&gt;</c>, and the old one is left as it is. Joiners on the host's own Steam account are not
	/// looked up: those folders are the host's own characters (local test clients), kept as before.
	/// <paramref name="keep"/> false: nothing of this connection is kept (no player id sent, or a damaged record).
	/// </summary>
	string HostLookupClientKey( Connection caller, out bool keep, out string note )
	{
		keep = true;
		var steam = SteamKeyOf( caller );
		var baseKey = CharacterRoster.KeyFor( steam, _joinCharacterIds.GetValueOrDefault( caller.Id, "" ) );
		if ( string.Equals( steam, CharacterRoster.AccountKey, StringComparison.Ordinal ) )
		{
			note = "the host's own Steam account (its folders are the host's own characters)";
			return baseKey;
		}

		var playerId = _joinPlayerIds.GetValueOrDefault( caller.Id, "" );
		if ( playerId.Length == 0 )
		{
			keep = false;
			note = "no player id in the join request: a fresh character, nothing kept";
			return $"{baseKey}_{caller.Id:N}";
		}

		var record = ClientSaveRecord.Load( baseKey );
		if ( record is null )
		{
			note = ClientSaveRecord.FolderHasPlayerData( baseKey )
				? "files kept here before player ids, taken as theirs"
				: "first time on this host";
			return baseKey;
		}
		if ( record.Matches( steam, playerId ) )
		{
			note = "Steam id and player id match, their kept character";
			return baseKey;
		}

		var own = $"{baseKey}_p{playerId}";
		var ownRecord = ClientSaveRecord.Load( own );
		if ( ownRecord is null || ownRecord.Matches( steam, playerId ) )
		{
			note = $"'{baseKey}' belongs to {(record.SteamId == steam ? $"player id {record.PlayerId}" : $"Steam id {record.SteamId}")}, not this one: "
				+ (ownRecord is null ? "a different player, starting fresh in a folder of their own" : "their own folder for this player id");
			return own;
		}

		keep = false;
		note = $"'{own}' holds a record that matches neither id: a fresh character, nothing kept";
		return $"{own}_{caller.Id:N}";
	}

	/// <summary>Host: write (or refresh) a kept joiner's <see cref="ClientSaveRecord"/> - who they are and when they were last here.</summary>
	void HostStampClientRecord( PlayerRecord player, Connection caller = null )
	{
		caller ??= player.Connection;
		if ( !player.Persist || player.IsLocal )
			return;

		// The ids are taken while the connection is live and kept on the record: the leave save runs with the connection
		// already gone, and a gone connection reads Steam id 0 - that stamped "local" over the record on every leave, so
		// the next join matched neither id and started fresh (0.8.3902 to 0.8.3914: a rejoin lost the inventory).
		if ( caller is not null && SteamKeyOf( caller ) is var live && live != "local" )
		{
			player.JoinSteamKey = live;
			player.JoinPlayerId = _joinPlayerIds.GetValueOrDefault( caller.Id, player.JoinPlayerId );
			player.JoinCharacterName = _joinCharacterLocks.GetValueOrDefault( caller.Id )?.Name ?? player.JoinCharacterName;
		}

		if ( player.JoinSteamKey.Length == 0 || string.Equals( player.JoinSteamKey, CharacterRoster.AccountKey, StringComparison.Ordinal ) )
			return;   // never seen live, or the host's own account: its own folders, no client record
		ClientSaveRecord.Write( player.Key, player.JoinSteamKey, player.JoinPlayerId, player.JoinCharacterName, _manager?.WorldName );
	}

	static List<ScatterRow> HostScatterRows()
	{
		var broken = new Dictionary<string, int>( StringComparer.Ordinal );
		var gone = new List<string>();
		var picked = new Dictionary<string, double>( StringComparer.Ordinal );
		WorldScatterIdentity.CopyRemembered( broken, gone, picked );

		var rows = new List<ScatterRow>( broken.Count + gone.Count + picked.Count );
		foreach ( var (key, stage) in broken )
			rows.Add( new ScatterRow { K = key, T = 0, S = stage } );
		foreach ( var key in gone )
			rows.Add( new ScatterRow { K = key, T = 1 } );
		foreach ( var (key, hour) in picked )
			rows.Add( new ScatterRow { K = key, T = 2, H = double.IsNaN( hour ) ? -1d : hour } );
		return rows;
	}

	// ---- host → the joining client ----

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinBegin( string worldName, int worldSeed, string worldId, string settingsJson, Vector3 startEngine, bool returning, int editCount, int scatterCount )
	{
		if ( Networking.IsHost || _joinStage is JoinStage.Received or JoinStage.Taken || _passwordRejected )
			return;

		_joined = new JoinedWorld { WorldName = worldName ?? "", WorldSeed = worldSeed, WorldId = worldId ?? "" };
		_joinSettingsJson = settingsJson;
		_joinStart = startEngine;
		_joinReturning = returning;
		_joinEditsExpected = editCount;
		_joinScatterExpected = scatterCount;
		_joinEditsGot = _joinScatterGot = 0;
		_joinStage = JoinStage.Receiving;

		// The host's changes replace whatever this machine remembered (an earlier world, its own save of the same name)
		WorldScatterIdentity.ClearRemembered();
		ClientManager()?.ClientJoinClearVoxelEdits();
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinVoxelEdits( string json )
	{
		if ( Networking.IsHost || _joinStage != JoinStage.Receiving )
			return;
		try
		{
			var edits = JsonSerializer.Deserialize<List<VoxelEdit>>( json, WireJson );
			if ( edits is null )
				return;
			ClientManager()?.ClientJoinAddVoxelEdits( edits );
			_joinEditsGot += edits.Count;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldPlayerSpawn] unreadable voxel strokes from the host: {e.Message}" );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinScatter( string json )
	{
		if ( Networking.IsHost || _joinStage != JoinStage.Receiving )
			return;
		try
		{
			var rows = JsonSerializer.Deserialize<List<ScatterRow>>( json, WireJson );
			if ( rows is null )
				return;
			foreach ( var row in rows )
			{
				switch ( row.T )
				{
					case 0: WorldScatterIdentity.RememberBroken( row.K, row.S ); break;
					case 1: WorldScatterIdentity.RememberGone( row.K ); break;
					default: WorldScatterIdentity.RememberPicked( row.K, row.H < 0d ? double.NaN : row.H ); break;
				}
			}
			_joinScatterGot += rows.Count;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldPlayerSpawn] unreadable scatter memory from the host: {e.Message}" );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinEnd()
	{
		if ( Networking.IsHost || _joinStage != JoinStage.Receiving )
			return;
		_joinStage = JoinStage.Received;
		var complete = _joinEditsGot == _joinEditsExpected && _joinScatterGot == _joinScatterExpected;
		var message = $"[WorldPlayerSpawn] host world '{_joined?.WorldName}' seed {_joined?.WorldSeed}: start {_joinStart} ({(_joinReturning ? "saved spot" : "first visit, pod")}), "
			+ $"{_joinEditsGot}/{_joinEditsExpected} voxel strokes, {_joinScatterGot}/{_joinScatterExpected} scatter rows.";
		if ( complete )
			Log.Info( message );
		else
			Log.Warning( message + " Some of the host's changes did not arrive." );
	}

	/// <summary>Console: the host lists every player of this world (key, arrival, pawn, where it stands); a client prints its join.</summary>
	[ConCmd( "world_players" )]
	public static void ConCmdWorldPlayers()
	{
		var spawn = Current;
		if ( spawn is null || !spawn.IsValid() )
		{
			Log.Info( "[WorldPlayerSpawn] no World Player Spawn in this scene (main.scene has one)." );
			return;
		}

		if ( !IsAuthority )
		{
			var manager = spawn._manager;
			var own = spawn.FindOwnPawn();
			Log.Info( $"[WorldPlayerSpawn] client join: {_joinStage}; world '{_joined?.WorldName}' seed {_joined?.WorldSeed} id {_joined?.WorldId}; start {_joinStart} ({(_joinReturning ? "saved spot" : "pod")}); "
				+ $"{_joinEditsGot}/{_joinEditsExpected} voxel strokes, {_joinScatterGot}/{_joinScatterExpected} scatter rows; world ready {manager is { IsValid: true, IsWorldReady: true }}; "
				+ $"own pawn {(own is null ? "none yet" : $"'{own.Name}' at {own.WorldPosition}")}." );
			return;
		}

		Log.Info( $"[WorldPlayerSpawn] {spawn._players.Count} player(s) in '{spawn._manager?.WorldName}' ({(Networking.IsActive ? "networked" : "offline")}):" );
		foreach ( var player in spawn._players.Values )
		{
			var pawn = player.Pawn;
			var arrival = pawn is { IsValid: true } ? ArrivalOf( pawn ) : WorldPlayerArrival.Unmanaged;
			var pod = pawn is { IsValid: true } && pawn.Components.Get<PlayerMovement>() is { PodLocked: true };
			Log.Info( $"  {(player.IsLocal ? "local" : ConnectionIdentity.Format( player.Connection ))} key '{player.Key}'{(player.Persist ? "" : " (not saved)")}: "
				+ $"{(pawn is { IsValid: true } ? $"pawn '{pawn.Name}' {arrival}{(pod ? " in the pod" : "")} at {pawn.WorldPosition}, owner {ConnectionIdentity.Format( pawn.Network?.Owner )}" : "no pawn yet (waiting for their world)")}; "
				+ $"last saved {player.LastSavedPos}." );
		}
	}

	static TerrainWorldManager ClientManager()
	{
		var scene = Sandbox.Game.ActiveScene;
		return scene is { IsValid: true } ? scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault( m => m is { IsValid: true } ) : null;
	}
}
