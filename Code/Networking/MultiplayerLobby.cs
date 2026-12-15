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

	/// <summary>The world's Who can join (Mark 2026-12-15: "a setting when you host, private, steam friends allowed to join"): Private = invited through Steam only, else Steam friends.</summary>
	static bool _private;

	/// <summary>Spawns made now must be networked objects: a lobby is open, or will open once this world has loaded.</summary>
	public static bool WorldIsNetworked => Networking.IsActive || HostAfterLoad;

	/// <summary>What a refused joiner reads (a connection that somehow arrives before the world is ready).</summary>
	public const string StillLoadingReason = "World still loading. Try again in a moment.";

	/// <summary>The menu's Single player / Multiplayer launch. Single player leaves any network game first.</summary>
	public static void PrepareLaunch( bool multiplayer, bool joinPrivate )
	{
		_private = joinPrivate;
		if ( !multiplayer )
		{
			HostAfterLoad = false;
			Close( "Single player picked" );
			return;
		}

		if ( Networking.IsActive && !Networking.IsHost )
			Close( "Multiplayer picked while joined to someone else's game" );
		// Already hosting (the editor's own lobby): the world loads networked as it always has.
		HostAfterLoad = !Networking.IsActive;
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
			// No public server list (Mark 2026-12-15 picked just Steam friends and Private). The editor swaps in its own privacy.
			Privacy = _private ? LobbyPrivacy.Private : LobbyPrivacy.FriendsOnly,
			Hidden = true,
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
