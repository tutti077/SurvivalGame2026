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
	/// <summary>How long the host's pawn has been out in the world before the lobby opens.</summary>
	const float LobbyOpenAfterPawnSeconds = 1.5f;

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

		if ( local?.Pawn is not { IsValid: true } pawn || local.SinceSpawn < LobbyOpenAfterPawnSeconds )
			return;
		if ( pawn.Components.Get<PlayerMovement>() is { PodLocked: true } )
			return;   // still riding its pod in (a first visit): open once it has climbed out

		MultiplayerLobby.TryOpenNow();
	}

	bool Component.INetworkListener.AcceptConnection( Connection channel, ref string reason )
	{
		if ( Connection.Local is { } local && channel.Id == local.Id )
			return true;
		_manager ??= Scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( _manager is not null && _manager.IsValid() && _manager.IsWorldReady )
			return true;

		reason = MultiplayerLobby.StillLoadingReason;
		Log.Info( $"[WorldPlayerSpawn] refused {channel.DisplayName}: the world is still loading" );
		return false;
	}
}
