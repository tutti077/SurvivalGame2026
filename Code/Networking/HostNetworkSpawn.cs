using Sandbox;

namespace Survival;

/// <summary>
/// Host-only NetworkSpawn helper. Listen-server / offline: no-ops when networking is inactive, unless a Multiplayer world is
/// loading offline before its lobby opens (<see cref="MultiplayerLobby.WorldIsNetworked"/>).
/// Runtime clones must call this or remotes never see the object (Clone alone is machine-local).
/// </summary>
public static class HostNetworkSpawn
{
	/// <summary>
	/// Marks the object <see cref="NetworkMode.Object"/> and NetworkSpawns it on the host.
	/// Safe to call offline (returns without spawning).
	/// </summary>
	public static bool TrySpawn( GameObject go )
	{
		if ( go is null || !go.IsValid() )
			return false;

		// Offline too while a Multiplayer world loads: its lobby opens once the host is in it (MultiplayerLobby).
		if ( !MultiplayerLobby.WorldIsNetworked )
			return false;

		if ( !Networking.IsHost )
			return false;

		if ( go.Network is { Active: true } )
			return true;

		go.NetworkMode = NetworkMode.Object;
		go.NetworkSpawn();
		return go.Network is { Active: true };
	}
}
