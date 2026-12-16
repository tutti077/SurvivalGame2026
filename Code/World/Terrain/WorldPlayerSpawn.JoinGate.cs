namespace Survival;

/// <summary>
/// Host: nobody sees or joins a Multiplayer world before the host is in it (Mark 2026-12-15: "Don't let them join until we're
/// loaded in, they shouldn't see it's a viable server until we're running around in game"). The world loads with no lobby
/// (MultiplayerLobby builds it networked offline); <see cref="HostTickOpenLobby"/> opens the lobby once the host's pawn is out in
/// the loaded world (out of its pod on a first visit). The connection check below is a second guard for any connection that
/// arrives while the world is not ready (the editor's own lobby, opened before loading).
/// </summary>
public sealed partial class WorldPlayerSpawn : Component.INetworkListener
{
	/// <summary>How long the host's pawn has been free in the world (spawned, and out of its pod on a first visit) before the
	/// lobby opens.</summary>
	const float LobbyOpenAfterPawnSeconds = 1.5f;

	/// <summary>Whether the host's pawn was free last frame; <see cref="_hostFreeSince"/> counts from the frame it became free.</summary>
	bool _hostFreeLastFrame;
	TimeSince _hostFreeSince;

	void HostTickOpenLobby()
	{
		if ( !MultiplayerLobby.HostAfterLoad || Networking.IsActive )
			return;
		PlayerRecord local = null;
		foreach ( var player in _players.Values )
		{
			if ( player.IsLocal )
			{
				local = player;
				break;
			}
		}

		// Free = spawned and out of its pod (a first visit rides a pod in). The delay counts from the moment it became free, so a
		// pod ride longer than the delay still gets the full delay after the pod lets go (PC test 2026-12-15 found it opening at once).
		var free = local?.Pawn is { IsValid: true } pawn && pawn.Components.Get<PlayerMovement>() is not { PodLocked: true };
		if ( !free )
		{
			_hostFreeLastFrame = false;
			return;
		}

		if ( !_hostFreeLastFrame )
		{
			_hostFreeLastFrame = true;
			_hostFreeSince = 0;
		}

		if ( _hostFreeSince < LobbyOpenAfterPawnSeconds )
			return;

		_hostFreeLastFrame = false;
		MultiplayerLobby.TryOpenNow();
	}

	bool Component.INetworkListener.AcceptConnection( Connection channel, ref string reason )
	{
		if ( Connection.Local is { } local && channel.Id == local.Id )
			return true;
		if ( !MultiplayerLobby.AllowsJoiner( channel, out var notFriend ) )
		{
			reason = notFriend;
			Log.Info( $"[WorldPlayerSpawn] refused {channel.DisplayName}: not a Steam friend of the host" );
			return false;
		}
		_manager ??= Scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( _manager is not null && _manager.IsValid() && _manager.IsWorldReady )
			return true;

		reason = MultiplayerLobby.StillLoadingReason;
		Log.Info( $"[WorldPlayerSpawn] refused {channel.DisplayName}: the world is still loading" );
		return false;
	}
}
