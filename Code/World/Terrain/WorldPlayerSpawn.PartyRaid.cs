using Sandbox;

namespace Survival;

/// <summary>
/// main.scene: each player's last party raid (<see cref="PartyRaidDirector"/>) rides in their per-world position file
/// (<see cref="PlayerWorldSave.LastPartyRaidDays"/>), in in-game days since this world's day 1 dawn - the world's own
/// clock, so it belongs to this world and not to the character. Read when the player arrives, written with every
/// position save and at once when a raid fires. A session-only player (a second connection on one Steam account) keeps
/// it for the session alone, like their position.
/// </summary>
public sealed partial class WorldPlayerSpawn
{
	/// <summary>Copy the last party raid out of the player's file when it has one.</summary>
	static void ReadPartyRaid( PlayerRecord player )
	{
		if ( player?.Saved is { } saved )
			player.LastPartyRaidDays = saved.LastPartyRaidDays;
	}

	/// <summary>Host / offline: <paramref name="pawn"/>'s last party raid in this world (in-game days since day 1 dawn); false when it is not a main.scene player of this spawner.</summary>
	public static bool HostTryGetLastPartyRaid( GameObject pawn, out double days )
	{
		days = -1d;
		var player = FindRecord( pawn );
		if ( player is null || !IsAuthority )
			return false;
		days = player.LastPartyRaidDays;
		return true;
	}

	/// <summary>Host / offline: a party raid just came for <paramref name="pawn"/> - remember the day and write their file now, so a quit right after keeps it.</summary>
	public static void HostNotePartyRaid( GameObject pawn, double days )
	{
		var player = FindRecord( pawn );
		if ( player is null || !IsAuthority )
			return;
		player.LastPartyRaidDays = days;
		Current.SavePosition( player, force: true );
	}
}
