using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Movement;

namespace Survival;

/// <summary>Who brings a main.scene pawn in: the pod (first visit to the save) or nobody (put back at its saved spot).</summary>
public enum WorldPlayerArrival
{
	/// <summary>Not a pawn this spawner made (terrainTest's L pawn, scripted test pawns).</summary>
	Unmanaged,
	/// <summary>First visit to this save: the <see cref="StasisPodSpawner"/> flies it in.</summary>
	Pod,
	/// <summary>Back where the player last stood: no pod.</summary>
	Placed,
}

/// <summary>
/// main.scene: every player's pawn - the host's (or the offline player's) once its world has loaded and the load screen
/// has gone, and each joining player's once THEIR world is ready (the join handshake, WorldPlayerSpawn.Join.cs).
/// Mark 2026-11-10: "when i load into the world i want it to do the stasis pod crash landing and start from there, main
/// should NOT use the flycamera ever" - the scene camera has no fly control, the pawn's controller owns it from the
/// frame the pawn exists. terrainTest keeps <see cref="TerrainTestPlayerSpawn"/> (L).
/// <para>
/// <b>Networked</b> (a lobby is open): every pawn is network-spawned and owned by its player's connection, so everyone
/// sees everyone; offline the pawn stays <see cref="NetworkMode.Never"/>, as before. The host is the authority: it
/// decides each player's arrival and keeps each player's position file.
/// </para>
/// <para>
/// <b>Position save</b> (Mark 2026-11-11: "add player position saver"): where each pawn stands goes to that player's
/// <see cref="PlayerWorldSave"/> for this save's game ID (on the host's disk, keyed by the player's Steam id) - every
/// <see cref="SaveIntervalSeconds"/> when it has moved, when the player leaves, and when the scene ends (quit to menu).
/// A player's first visit to a save (no file) arrives by stasis pod; every later visit puts the pawn back where it
/// stood, and the terrain load (the host's own, or the joiner's) streams around that spot first
/// (<see cref="TryGetStartMeters"/>) so the ground is there under it.
/// </para>
/// </summary>
[Title( "World Player Spawn" )]
public sealed partial class WorldPlayerSpawn : Component
{
	[Property] public string PlayerPrefabPath { get; set; } = "prefabs/player/basicplayer.prefab";

	[Property, Title( "Position save interval (s)" ), Range( 1f, 60f ), Step( 1f )]
	public float SaveIntervalSeconds { get; set; } = 5f;

	/// <summary>A save is only rewritten once the pawn has moved this far (m) since the last one.</summary>
	const float SaveMinMoveMeters = 0.5f;

	/// <summary>The spawner of the running world scene (null outside main.scene).</summary>
	public static WorldPlayerSpawn Current { get; private set; }

	/// <summary>Host / offline: one player of this world - the local player, or a joined connection.</summary>
	sealed class PlayerRecord
	{
		/// <summary>The player's connection; null offline.</summary>
		public Connection Connection;
		public bool IsLocal;
		/// <summary><see cref="PlayerWorldSave"/> key (Steam id).</summary>
		public string Key = "";
		/// <summary>False for a second connection on an account already playing (local test clients): no file is read or written for it.</summary>
		public bool Persist = true;
		/// <summary>A joiner's Steam id, player id and character name as read while its connection was live (HostStampClientRecord).</summary>
		public string JoinSteamKey = "";
		public string JoinPlayerId = "";
		public string JoinCharacterName;
		/// <summary>Their file for this save, read once when they arrived (null = first visit: pod).</summary>
		public PlayerWorldSave Saved;
		public GameObject Pawn;
		public Vector3 LastSavedPos;
		/// <summary>Where the pawn stood last frame (out of the pod): the leave / scene-end save uses it, the pawn may already be gone by then.</summary>
		public Vector3 LivePos;
		public float LiveYaw;
		public bool HasLive;
		/// <summary>Where their pod set them down (first visit), kept in their file for Unstuck / respawn without a bed.</summary>
		public bool HasLanding;
		public Vector3 LandingPos;
		public float LandingYaw;
		/// <summary>Their last party raid in this world, in-game days since day 1 dawn (below 0 = never); kept in their file (WorldPlayerSpawn.PartyRaid.cs).</summary>
		public double LastPartyRaidDays = -1d;
		/// <summary>Their saved character, read when they arrived (null = none yet: a fresh character); put on the pawn once (WorldPlayerSpawn.Character.cs).</summary>
		public PlayerCharacterState Character;
		/// <summary>Their character file is there but unreadable: never written over this session.</summary>
		public bool CharacterUnreadable;
		/// <summary>The saved character is on the pawn (or there was none): from now on the pawn is what gets saved.</summary>
		public bool CharacterApplied;
		/// <summary>The spawn's character step ran (applied, and a joiner told).</summary>
		public bool CharacterSettled;
		/// <summary>The pawn's character at the last capture (every position-save tick and every save): what a leave or the scene end writes once the pawn is gone.</summary>
		public PlayerCharacterState CharacterLive;
		/// <summary>The pawn's bag, hotbar, worn gear or augments changed on the host since the last capture: captured at the end of this frame (WorldPlayerSpawn.Character.cs).</summary>
		public bool CharacterDirty;
		public RealTimeSince SinceSpawn;
		/// <summary>The bed the pawn lies in, and the spot beside it that is saved in place of the mattress (TrackPawn).</summary>
		public Guid BedSpotFor;
		public Vector3 BedSpot;
		/// <summary>Host: said to everyone a moment after the pawn spawns (a "this world only" character back after <c>character_unlock</c>, WorldPlayerSpawn.CharacterLock.cs); null = nothing.</summary>
		public string AnnounceAfterSpawn;
	}

	/// <summary>Host / offline: every player, by connection id (<see cref="Guid.Empty"/> offline).</summary>
	readonly Dictionary<Guid, PlayerRecord> _players = new();
	/// <summary>Pawn id → how it arrives; read by <see cref="StasisPodSpawner"/>.</summary>
	readonly Dictionary<Guid, WorldPlayerArrival> _arrivals = new();
	readonly List<Guid> _leftScratch = new();

	bool _localSpawned;
	bool _localSavedResolved;
	PlayerWorldSave _localSaved;
	TerrainWorldManager _manager;
	TimeUntil _nextSave;
	TimeUntil _nextLeaveCheck;

	static bool IsAuthority => !Networking.IsActive || Networking.IsHost;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		Current = this;
	}

	protected override void OnDisabled()
	{
		if ( Current == this )
			Current = null;
		base.OnDisabled();
	}

	/// <summary>
	/// Host: <paramref name="pawn"/>'s pod just set it down at <paramref name="feet"/> - remember it as that player's landing
	/// spot (only the first one; written with their position file) and save at once so a quit right after keeps it.
	/// </summary>
	public static void HostNoteLanding( GameObject pawn, Vector3 feet, float yaw )
	{
		var player = FindRecord( pawn );
		if ( player is null || player.HasLanding )
			return;
		player.HasLanding = true;
		player.LandingPos = feet;
		player.LandingYaw = yaw;
		player.LivePos = feet;
		player.LiveYaw = yaw;
		player.HasLive = true;
		Current.SavePosition( player, force: true );
	}

	/// <summary>Host / offline: where <paramref name="pawn"/>'s pod first set it down in this save (false when unknown: an old save, or not a main.scene player).</summary>
	public static bool TryGetLanding( GameObject pawn, out Vector3 position, out Rotation rotation )
	{
		position = default;
		rotation = Rotation.Identity;
		var player = FindRecord( pawn );
		if ( player is null || !player.HasLanding )
			return false;
		position = player.LandingPos;
		rotation = Rotation.FromYaw( player.LandingYaw );
		return true;
	}

	/// <summary>Copy the landing spot out of the player's file when it has one.</summary>
	static void ReadLanding( PlayerRecord player )
	{
		if ( player?.Saved is not { HasLanding: true } saved )
			return;
		player.HasLanding = true;
		player.LandingPos = saved.LandingPosition;
		player.LandingYaw = saved.LandYaw;
	}

	static PlayerRecord FindRecord( GameObject pawn )
	{
		var spawn = Current;
		if ( pawn is null || spawn is null || !spawn.IsValid() )
			return null;
		foreach ( var player in spawn._players.Values )
		{
			if ( player.Pawn == pawn )
				return player;
		}
		return null;
	}

	/// <summary>How the pod spawner should treat <paramref name="pawn"/>: fly it in, leave it at its saved spot, or not ours.</summary>
	public static WorldPlayerArrival ArrivalOf( GameObject pawn )
	{
		var spawn = Current;
		if ( pawn is null || spawn is null || !spawn.IsValid() )
			return WorldPlayerArrival.Unmanaged;
		return spawn._arrivals.TryGetValue( pawn.Id, out var arrival ) ? arrival : WorldPlayerArrival.Unmanaged;
	}

	/// <summary>
	/// Where this machine's player starts in this save (metres, xy), for the initial terrain load: on the host / offline
	/// its saved spot (false on a first visit: the load streams around the origin, where the pod lands); on a joining
	/// client the spot the host sent (its saved spot, or the pod landing centre).
	/// </summary>
	public bool TryGetStartMeters( TerrainWorldManager manager, out Vector2 xyMeters )
	{
		xyMeters = default;
		if ( !IsAuthority )
			return TryGetJoinStartMeters( out xyMeters );

		var saved = ResolveLocalSaved( manager );
		if ( saved is null )
			return false;

		var meters = TerrainWorldUnits.EngineToMeters( saved.Position );
		xyMeters = new Vector2( meters.x, meters.y );
		return true;
	}

	PlayerWorldSave ResolveLocalSaved( TerrainWorldManager manager )
	{
		if ( _localSavedResolved || manager is null || string.IsNullOrWhiteSpace( manager.WorldId ) )
			return _localSaved;
		if ( !IsAuthority )
			return null;

		_localSavedResolved = true;
		_localSaved = PlayerWorldSave.Load( QuestTracker.PlayerKey, manager.WorldId );
		return _localSaved;
	}

	protected override void OnUpdate()
	{
		_manager ??= Scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( !IsAuthority )
		{
			ClientTickJoin( _manager );
			ClientTickCharacter();
			return;
		}

		HostTickPasswordKicks();   // refused password: still connected after the refusal (WorldPlayerSpawn.Password.cs)
		HostTickCharacterLockKicks();   // refused "this world only" character: still connected after the refusal (WorldPlayerSpawn.CharacterLock.cs)
		if ( _manager is null || !_manager.IsValid() || !_manager.IsWorldReady )
			return;

		if ( !_localSpawned )
		{
			_localSpawned = true;
			SpawnLocal( _manager );
		}

		HostTickOpenLobby();   // Multiplayer: the lobby opens once the host is out in the loaded world (WorldPlayerSpawn.JoinGate.cs)

		foreach ( var player in _players.Values )
		{
			TrackPawn( player );
			TickApplyCharacter( player );
			TickAnnounceAfterSpawn( player );
			TickCaptureChangedCharacter( player );
		}

		if ( _nextSave <= 0f )
		{
			_nextSave = SaveIntervalSeconds;
			foreach ( var player in _players.Values )
			{
				SavePosition( player, force: false );
				CaptureCharacter( player );
			}
		}

		if ( Networking.IsActive && _nextLeaveCheck <= 0f )
		{
			_nextLeaveCheck = 0.5f;
			HostDropLeftPlayers();
		}
	}

	/// <summary>World save (<see cref="WorldSave.HostSaveNow"/>: autosave, Save, quit): write where every player stands and every player's character, now.</summary>
	public static void SaveAllPlayersNow()
	{
		var spawn = Current;
		if ( spawn is null || !spawn.IsValid() || !IsAuthority )
			return;

		foreach ( var player in spawn._players.Values )
		{
			spawn.TrackPawn( player );
			spawn.SavePosition( player, force: true );
			spawn.SaveCharacter( player, capture: true );
		}
	}

	/// <summary>Scene ends (quit to menu, load another save): write where every player stands and their character as last captured (the pawns may already be gone).</summary>
	protected override void OnDestroy()
	{
		if ( IsAuthority )
		{
			foreach ( var player in _players.Values )
			{
				SavePosition( player, force: true );
				SaveCharacter( player, capture: false );
			}
		}
		else
			ClientSaveOwnCharacter( "world scene closed" );
		base.OnDestroy();
	}

	void TrackPawn( PlayerRecord player )
	{
		var pawn = player.Pawn;
		if ( pawn is null || !pawn.IsValid() )
			return;
		// Riding in the pod: nothing to save yet (no file = the next visit flies in again).
		if ( pawn.Components.Get<PlayerMovement>() is { PodLocked: true } )
			return;

		player.LivePos = pawn.WorldPosition;
		player.LiveYaw = pawn.Components.Get<PlayerController>()?.EyeAngles.yaw ?? pawn.WorldRotation.Yaw();
		// Lying in bed the pawn rests on the mattress: a leave from there came back standing on top of the bed (Mark
		// 2026-12-28: "John spawns in on his bed already walking"). Keep the spot beside it where getting up puts you.
		// (Worked out once per bed lie-down: it traces round the bed.)
		if ( pawn.Components.Get<PlayerMovement>() is { IsInBed: true, OccupiedBed: { IsValid: true } bed } )
		{
			if ( player.BedSpotFor != bed.GameObject.Id )
			{
				bed.GetRespawnTransform( out player.BedSpot, out _ );
				player.BedSpotFor = bed.GameObject.Id;
			}
			player.LivePos = player.BedSpot;
		}
		else
			player.BedSpotFor = Guid.Empty;
		player.HasLive = true;
	}

	void SavePosition( PlayerRecord player, bool force )
	{
		if ( !player.HasLive || !player.Persist || _manager is null || string.IsNullOrWhiteSpace( _manager.WorldId ) )
			return;
		if ( !force && player.LivePos.Distance( player.LastSavedPos ) < TerrainWorldUnits.MetersToEngine( SaveMinMoveMeters ) )
			return;

		if ( PlayerWorldSave.Save( player.Key, _manager.WorldId, _manager.WorldName, player.LivePos, player.LiveYaw,
			player.HasLanding ? player.LandingPos : null, player.LandingYaw, player.LastPartyRaidDays ) )
			player.LastSavedPos = player.LivePos;
	}

	/// <summary>Host: a joined player who left (connection gone, or their pawn gone with it) gets their last spot written and their record dropped.</summary>
	void HostDropLeftPlayers()
	{
		_leftScratch.Clear();
		foreach ( var (id, player) in _players )
		{
			if ( player.IsLocal )
				continue;

			var connected = false;
			foreach ( var connection in Connection.All )
			{
				if ( connection is not null && connection.Id == id )
				{
					connected = true;
					break;
				}
			}

			var pawnGone = player.Pawn is not null && (!player.Pawn.IsValid() || player.Pawn.Network is not { Active: true, Owner: not null });
			if ( connected && !pawnGone )
				continue;

			SavePosition( player, force: true );
			SaveCharacter( player, capture: true );
			_leftScratch.Add( id );
			Log.Info( $"[WorldPlayerSpawn] '{player.Key}' left '{_manager?.WorldName}'{(player.HasLive ? $", last at {player.LivePos}" : "")}." );
		}

		foreach ( var id in _leftScratch )
		{
			if ( _players.Remove( id, out var player ) && player.Pawn is { IsValid: true } pawn )
				_arrivals.Remove( pawn.Id );
		}
	}

	/// <summary>Host / offline: the local player's pawn, once this machine's world is ready.</summary>
	void SpawnLocal( TerrainWorldManager manager )
	{
		// "This world only": the host's own character must qualify too (refused: back to the main menu, no pawn)
		if ( !HostLocalCharacterLockAllows( manager, out var announce ) )
			return;
		var local = MultiplayerLobby.WorldIsNetworked ? Connection.Local : null;
		var player = new PlayerRecord
		{
			Connection = local,
			IsLocal = true,
			Key = QuestTracker.PlayerKey,
			Saved = ResolveLocalSaved( manager ),
			AnnounceAfterSpawn = announce,
		};
		_players[local?.Id ?? Guid.Empty] = player;
		ReadLanding( player );
		ReadPartyRaid( player );
		LoadCharacter( player );
		SpawnPawn( manager, player );
		manager.InvalidateMinimapHostCache();
	}

	/// <summary>Host / offline: clone the player prefab for <paramref name="player"/> at its saved spot (or the pod centre), network-spawned to its owner when a lobby is open.</summary>
	void SpawnPawn( TerrainWorldManager manager, PlayerRecord player )
	{
		var instance = BuildPrefabUtility.GetTemplate( PlayerPrefabPath )?.Clone();
		if ( instance is null || !instance.IsValid() )
		{
			Log.Warning( $"[WorldPlayerSpawn] Failed to clone '{PlayerPrefabPath}'." );
			return;
		}

		// A Multiplayer world loading before its lobby opens is built networked too (MultiplayerLobby): the host keeps this
		// pawn when the lobby opens (a Never pawn would be culled as a ghost, PlayerSpawnSeparation).
		var networked = MultiplayerLobby.WorldIsNetworked;
		instance.Name = player.IsLocal ? "Player" : $"Player - {ConnectionIdentity.Format( player.Connection )}";
		// Offline the pawn is this machine's alone. Networked it keeps the prefab's Object mode: a clone made Never and
		// network-spawned afterwards never appears on a client (KNOWLEDGE [networking]).
		if ( !networked )
			instance.NetworkMode = NetworkMode.Never;
		instance.Parent = Scene;
		// Placed where it belongs: no NetworkHelper-style side step by connection index.
		instance.Components.Get<PlayerSpawnSeparation>( FindMode.EverythingInSelfAndDescendants )?.KeepSpawnPosition();

		var saved = player.Saved;
		var controller = instance.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants );
		Vector3 at;
		WorldPlayerArrival arrival;
		if ( saved is not null )
		{
			// Back where it stood (a hair up so the capsule never starts in the ground); no pod, no dark spawn grace
			// (a joiner's own machine drops the grace itself, ClientTickJoin).
			at = saved.Position;
			instance.WorldPosition = at + Vector3.Up * 4f;
			instance.WorldRotation = Rotation.FromYaw( saved.Yaw );
			if ( controller is not null && controller.IsValid() )
				controller.EyeAngles = new Angles( 0f, saved.Yaw, 0f );
			if ( player.IsLocal )
				instance.Components.Get<PlayerMovement>( FindMode.EverythingInSelfAndDescendants )?.SkipPodSpawnGrace();
			arrival = WorldPlayerArrival.Placed;
		}
		else
		{
			// First visit: the pod spawner picks the pawn up within half a second and parents it into the pod; until
			// then it waits (in the dark - PlayerMovement's spawn grace) on the spawn centre.
			at = PodCentre();
			instance.WorldPosition = at + Vector3.Up * 40f;
			instance.WorldRotation = Rotation.Identity;
			arrival = WorldPlayerArrival.Pod;
		}

		if ( controller is not null && controller.IsValid() )
		{
			controller.Enabled = true;
			controller.UseInputControls = true;
			controller.UseCameraControls = true;
			controller.UseLookControls = true;
		}

		instance.Enabled = true;
		if ( networked && !instance.NetworkSpawn( player.Connection ?? Connection.Local ) )
			Log.Warning( $"[WorldPlayerSpawn] NetworkSpawn failed for '{instance.Name}'." );

		player.Pawn = instance;
		player.SinceSpawn = 0f;
		HostWatchCharacter( player, instance );
		player.LastSavedPos = at;
		// Their bed in this world (a claim kept by the world save, or made before a reconnect) is theirs again.
		if ( player.Persist )
			BuildBed.HostRebindClaims( player.Key, instance );
		_arrivals[instance.Id] = arrival;
		_nextSave = SaveIntervalSeconds;
		Log.Info( saved is not null
			? $"[WorldPlayerSpawn] '{player.Key}' back at saved {at} (yaw {saved.Yaw:0}) in '{manager.WorldName}' ({manager.WorldId}), saved {saved.SavedUtc}."
			: $"[WorldPlayerSpawn] '{player.Key}' first visit to '{manager.WorldName}' ({manager.WorldId}) - {(StasisPodSpawner.Current is { IsValid: true } && GameHacks.PodArrivals ? "arriving by pod" : "no pod spawner / arrivals off")}." );
	}

	/// <summary>Where a first visit waits for its pod: the pod spawner's centre (on the ground), else the origin.</summary>
	static Vector3 PodCentre()
		=> StasisPodSpawner.Current is { IsValid: true } spawner ? spawner.Centre() : Vector3.Zero;
}
