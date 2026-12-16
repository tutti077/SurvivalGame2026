using System.Collections.Generic;
using Sandbox.Network;

namespace Survival;

/// <summary>
/// The main menu's Multiplayer choice (Mark 2026-12-15: "From the main menu you either click single player then load the world
/// or click multiplayer and load the world"; "Open it up to friends after it loads fully ... We'll never want to do the reverse";
/// "Don't let them join until we're loaded in, they shouldn't see it's a viable server until we're running around in game";
/// "Make multiplayer worlds have 8 player limit for now").
/// The world loads offline but is built as a networked world (<see cref="WorldIsNetworked"/>: every host spawn goes through
/// <see cref="HostNetworkSpawn"/> and the host's pawn is network-spawned to <see cref="Connection.Local"/>, whose id a host keeps
/// when it opens a lobby), so no lobby exists while it loads and nobody can see or join it. Once the host's pawn is out in the
/// world (WorldPlayerSpawn) the lobby opens and the engine sends joiners the snapshot of those networked objects; the join
/// handshake (WorldPlayerSpawn.Join.cs) sends the rest. Single player and the main menu close any lobby.
/// </summary>
public static class MultiplayerLobby
{
	/// <summary>Mark 2026-12-15: "8 player limit for now".</summary>
	public const int MaxPlayers = 8;

	/// <summary>Multiplayer was picked in the menu: the world loading now opens a lobby once the host is in it.</summary>
	public static bool HostAfterLoad { get; private set; }

	/// <summary>The world's Who can join (Mark 2026-12-15: "a setting when you host, private, steam friends allowed to join"; 2026-12-16: Only me).</summary>
	static WorldJoinAccess _access = WorldJoinAccess.SteamFriends;

	/// <summary>A Steam friends world the host keeps off the Join game list (<see cref="WorldSaveRecipe.JoinHidden"/>).</summary>
	static bool _hidden;

	/// <summary>The lobby open now (or about to open) lets in Steam friends only (<see cref="AllowsJoiner"/>).</summary>
	public static WorldJoinAccess Access => _access;

	/// <summary>Spawns made now must be networked objects: a lobby is open, or will open once this world has loaded.</summary>
	public static bool WorldIsNetworked => Networking.IsActive || HostAfterLoad;

	/// <summary>What a refused joiner reads (a connection that somehow arrives before the world is ready).</summary>
	public const string StillLoadingReason = "World still loading. Try again in a moment.";

	/// <summary>The menu's launch: Only me leaves any network game and stays offline; Steam friends / Private open a lobby once loaded.</summary>
	public static void PrepareLaunch( WorldJoinAccess access, bool hideFromList = false )
	{
		_access = access;
		_hidden = hideFromList;
		if ( access == WorldJoinAccess.OnlyMe )
		{
			HostAfterLoad = false;
			Close( "Only me picked" );
			return;
		}

		if ( Networking.IsActive && !Networking.IsHost )
			Close( "Multiplayer picked while joined to someone else's game" );
		// Already hosting (the editor's own lobby): the world loads networked as it always has.
		HostAfterLoad = !Networking.IsActive;
	}

	/// <summary>
	/// Host: may this connection join? A Steam friends world is listed where every player of the game can see it (the main menu's
	/// Join game tab lists only friends' worlds), so the host itself turns away anyone who is not a Steam friend. The same Steam
	/// account (a local test client) is always let in. Private worlds are not listed; Steam invites bring joiners in.
	/// </summary>
	public static bool AllowsJoiner( Connection channel, out string reason )
	{
		reason = null;
		if ( _access != WorldJoinAccess.SteamFriends || !Networking.IsHost )
			return true;
		var steam = channel?.SteamId.ValueUnsigned ?? 0UL;
		if ( steam == 0UL )
			return true;   // no Steam (editor tools): nothing to check against
		try
		{
			var friend = new Friend( steam );
			if ( friend.IsMe || friend.IsFriend )
				return true;
		}
		catch ( System.Exception e )
		{
			Log.Warning( $"[MultiplayerLobby] could not check whether {channel?.DisplayName} is a Steam friend ({e.Message}); letting them in." );
			return true;
		}

		reason = NotAFriendReason;
		return false;
	}

	/// <summary>What a joiner who is not the host's Steam friend reads.</summary>
	public const string NotAFriendReason = "This world is open to the host's Steam friends only.";

	/// <summary>Lobby data key: the world's name, shown on the Join game tab.</summary>
	public const string WorldNameKey = "world";

	/// <summary>
	/// The main menu's Join game tab: lobbies of this game whose host is a Steam friend (or this account, for local testing),
	/// newest API only. Empty on any failure (logged).
	/// </summary>
	public static async System.Threading.Tasks.Task<List<LobbyInformation>> QueryFriendLobbies()
	{
		var list = new List<LobbyInformation>();
		try
		{
			foreach ( var lobby in await Networking.QueryLobbies() )
			{
				if ( lobby.IsOutdated || lobby.OwnerId == 0UL )
					continue;
				var owner = new Friend( lobby.OwnerId );
				if ( owner.IsFriend || owner.IsMe )
					list.Add( lobby );
			}
		}
		catch ( System.Exception e )
		{
			Log.Warning( $"[MultiplayerLobby] could not list friends' games: {e.Message}" );
		}
		return list;
	}

	/// <summary>Join game tab: join a friend's lobby. The world, the password prompt and the pawn follow the usual join (WorldPlayerSpawn.Join.cs).</summary>
	public static void Join( ulong lobbyId )
	{
		HostAfterLoad = false;
		_access = WorldJoinAccess.SteamFriends;
		_hidden = false;
		if ( Networking.IsActive )
			Networking.Disconnect();
		Log.Info( $"[MultiplayerLobby] joining lobby {lobbyId}" );
		Networking.Connect( lobbyId );
	}

	/// <summary>Host, once its own pawn is out in the loaded world: open the lobby. False if it could not.</summary>
	public static bool TryOpenNow()
	{
		if ( !HostAfterLoad )
			return false;
		HostAfterLoad = false;
		if ( Networking.IsActive )
			return Networking.IsHost;

		var config = new LobbyConfig
		{
			MaxPlayers = MaxPlayers,
			// Mark 2026-12-15, Q4: "Host migration can come later": the game ends for everyone when the host leaves.
			DestroyWhenHostLeaves = true,
			// Steam friends: listed so friends see it on the Join game tab (Mark 2026-12-16: "1", list them), and AllowsJoiner turns
			// away anyone else. Steam's friends-only lobbies never show in a lobby search, so the listing has to be public. A host who
			// hides it (JoinHidden) gets the old hidden friends-only lobby: friends join through Steam. Private stays unlisted
			// (Steam invites only). The editor swaps in its own privacy.
			Privacy = _access == WorldJoinAccess.Private ? LobbyPrivacy.Private
				: _hidden ? LobbyPrivacy.FriendsOnly : LobbyPrivacy.Public,
			Hidden = _access == WorldJoinAccess.Private || _hidden,
			Name = WorldSave.LoadedWorld ?? "",
		};
		try
		{
			Networking.CreateLobby( config );
		}
		catch ( System.Exception e )
		{
			Log.Warning( $"[MultiplayerLobby] could not open a lobby: {e.Message}" );
		}

		var opened = Networking.IsActive && Networking.IsHost;
		if ( opened )
		{
			try
			{
				Networking.SetData( WorldNameKey, WorldSave.LoadedWorld ?? "" );
				// "This world only": the Join game tab shows "New character only" and checks the picked character before joining
				var lockId = WorldSaveIO.ReadCharacterLockId( WorldSave.LoadedWorld ?? "" );
				if ( lockId.Length > 0 )
					Networking.SetData( CharacterWorldLock.LobbyKey, lockId );
			}
			catch ( System.Exception e )
			{
				Log.Warning( $"[MultiplayerLobby] could not name the lobby: {e.Message}" );
			}
		}
		Log.Info( opened
			? $"[MultiplayerLobby] world loaded and the host is in it: lobby open ({config.Privacy}), up to {MaxPlayers} players"
			: "[MultiplayerLobby] the lobby did not open; the world stays single player" );
		return opened;
	}

	/// <summary>Single player, or back to the menu: no lobby stays open.</summary>
	public static void Close( string why )
	{
		HostAfterLoad = false;
		if ( !Networking.IsActive )
			return;
		Log.Info( $"[MultiplayerLobby] leaving the network game ({why})" );
		Networking.Disconnect();
	}
}
