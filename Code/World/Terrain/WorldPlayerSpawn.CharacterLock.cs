using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// "This world only" worlds on the host (<see cref="CharacterWorldLock"/>, Mark 2026-12-16): the main menu already refuses a
/// character that does not qualify, but a joiner can also arrive through a Steam invite or the friends list, so the host checks
/// again at the start of every join answer (<see cref="HostAnswerJoin"/>, right after the password gate and before anything of
/// the world is sent), and checks its own character when its world starts (<see cref="SpawnLocal"/>). The rule holds for the
/// host too: the point (Mark: "it only takes 1 to ruin it!") is that nobody, host included, brings an over-levelled character.
/// <list type="bullet">
/// <item>Refused joiner: told why (<see cref="RpcJoinCharacterRefused"/>: it leaves for the main menu, which shows the reason)
/// and kicked <see cref="KickAfterLockRefusalSeconds"/> later if still connected.</item>
/// <item>Accepted into a locked world: <see cref="RpcJoinCharacterLock"/> with the join answer; the joiner's machine writes the
/// lock into its character.json.</item>
/// <item>A character back after <c>character_unlock</c> (its left-world flag is this world's lock): accepted, locked again, and
/// "&lt;name&gt; left this world and came back." goes to everyone in the world (<see cref="RpcWorldAnnouncement"/>, the HUD's
/// centre banner) a moment after its pawn spawns.</item>
/// </list>
/// A joiner's "fresh" is its own claim (never in any world, no lock); the host also counts it as not fresh when the host's disk
/// already holds a carried character in the folder that joiner plays under.
/// </summary>
public sealed partial class WorldPlayerSpawn
{
	/// <summary>Host: a joiner refused for its character is kicked this long after the refusal, if it has not left by itself.</summary>
	const double KickAfterLockRefusalSeconds = 6d;
	/// <summary>Host: the return announcement waits this long after the pawn spawns, so the player's own HUD is up to see it too.</summary>
	const float AnnounceAfterSpawnSeconds = 3f;

	/// <summary>What a joiner says about its character's lock in its join request.</summary>
	sealed class JoinCharacterLock
	{
		public string Name = "";
		public string LockId = "";
		public string LockName = "";
		public string LeftLockId = "";
		public bool Fresh;
	}

	/// <summary>Host: each joiner's character lock state, from its join request.</summary>
	static readonly Dictionary<Guid, JoinCharacterLock> _joinCharacterLocks = new();

	/// <summary>Every machine in the world: a line the host says to everyone (the HUD shows it as its centre banner).</summary>
	public static event Action<string> WorldAnnouncement;

	bool _hostLockRead;
	string _hostLockId = "";
	/// <summary>Host: joiners refused for their character, with when they get kicked and why.</summary>
	readonly Dictionary<Guid, (double KickAt, string Reason)> _pendingLockKicks = new();
	readonly List<Guid> _lockKickScratch = new();

	/// <summary>Host: this world's character lock id ("" = any character), read from world.json once per world scene.</summary>
	string HostWorldCharacterLockId()
	{
		if ( _hostLockRead || _manager is null || !_manager.IsValid() )
			return _hostLockId;
		_hostLockRead = true;
		_hostLockId = WorldSaveIO.ReadCharacterLockId( _manager.WorldName );
		if ( _hostLockId.Length > 0 )
			Log.Info( $"[CharacterLock] '{_manager.WorldName}' is this world only (lock {_hostLockId}): only characters made for it join." );
		return _hostLockId;
	}

	/// <summary>Host, start of a join answer (after the password): may this joiner's character come in? Refuses (and schedules the kick) when not.</summary>
	bool HostCharacterLockAllows( Connection caller, out CharacterWorldLock.Verdict verdict )
	{
		verdict = CharacterWorldLock.Verdict.Free;
		if ( _pendingLockKicks.ContainsKey( caller.Id ) )
			return false;   // refused already: it is on its way out

		var info = _joinCharacterLocks.GetValueOrDefault( caller.Id ) ?? new JoinCharacterLock { Fresh = true };
		var fresh = info.Fresh;
		if ( fresh )
		{
			// The host's own disk may know better: a carried character kept here means it has played on this host. The folder is
			// the one the join would use (Steam id and player id both matching, HostLookupClientKey): another player's is not theirs.
			var key = HostLookupClientKey( caller, out _, out _ );
			try
			{
				if ( FileSystem.Data.FileExists( PlayerCharacterState.FilePath( key ) ) )
					fresh = false;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[CharacterLock] could not look for '{key}''s carried character: {e.Message}" );
			}
		}

		verdict = CharacterWorldLock.Check( HostWorldCharacterLockId(), info.LockId, info.LeftLockId, fresh );
		if ( CharacterWorldLock.Allowed( verdict ) )
		{
			if ( verdict == CharacterWorldLock.Verdict.Return )
				Log.Info( $"[CharacterLock] {ConnectionIdentity.Format( caller )} ('{info.Name}') comes back to '{_manager?.WorldName}' after unlocking from it: announced once their pawn is in." );
			return true;
		}

		var reason = verdict == CharacterWorldLock.Verdict.LockedElsewhere
			? CharacterWorldLock.LockedToText( info.LockName )
			: CharacterWorldLock.HostRefusalText;
		using ( Rpc.FilterInclude( caller ) )
			RpcJoinCharacterRefused( reason );
		_pendingLockKicks[caller.Id] = (RealTime.Now + KickAfterLockRefusalSeconds, reason);
		Log.Info( $"[CharacterLock] refused {ConnectionIdentity.Format( caller )} ('{info.Name}'): {verdict} ({reason})." );
		return false;
	}

	/// <summary>Host, every frame: kick refused joiners that are still here once their time is up.</summary>
	void HostTickCharacterLockKicks()
	{
		if ( _pendingLockKicks.Count == 0 )
			return;

		var now = RealTime.Now;
		_lockKickScratch.Clear();
		foreach ( var (id, pending) in _pendingLockKicks )
		{
			if ( now >= pending.KickAt )
				_lockKickScratch.Add( id );
		}

		foreach ( var id in _lockKickScratch )
		{
			var reason = _pendingLockKicks[id].Reason;
			_pendingLockKicks.Remove( id );
			foreach ( var connection in Connection.All )
			{
				if ( connection is null || connection.Id != id )
					continue;
				connection.Kick( reason );
				Log.Info( $"[CharacterLock] kicked {ConnectionIdentity.Format( connection )} (refused character, still connected)." );
				break;
			}
		}
	}

	/// <summary>
	/// Host / offline, its world just became ready: may the host's own picked character be here? A fresh one is locked to this
	/// world now; one back after <c>character_unlock</c> is locked again and announced (<paramref name="announce"/>). Refused: back
	/// to the main menu with the reason (the menu refuses first, so this only catches a launch that skipped it).
	/// </summary>
	bool HostLocalCharacterLockAllows( TerrainWorldManager manager, out string announce )
	{
		announce = null;
		var worldLockId = HostWorldCharacterLockId();
		var character = CharacterRoster.Selected;
		var verdict = CharacterWorldLock.Check( worldLockId, character );
		if ( CharacterWorldLock.Allowed( verdict ) )
		{
			if ( worldLockId.Length > 0 )
				CharacterWorldLock.LockLocal( worldLockId, manager?.WorldName );
			if ( verdict == CharacterWorldLock.Verdict.Return )
				announce = CharacterWorldLock.ReturnAnnouncement( character.DisplayName );
			return true;
		}

		var reason = CharacterWorldLock.RefusalText( verdict, character.LockedWorldName );
		Log.Warning( $"[CharacterLock] {character.DisplayName} may not be in '{manager?.WorldName}' ({verdict}: {reason}); back to the main menu." );
		CharacterWorldLock.SetMenuMessage( reason );
		MultiplayerLobby.Close( "the host's character does not qualify for this world" );
		GameSettingsMenuActions.QuitToMainMenu();
		return false;
	}

	/// <summary>Host, every frame per player: say its pending line once its pawn has been in the world a moment.</summary>
	void TickAnnounceAfterSpawn( PlayerRecord player )
	{
		if ( player.AnnounceAfterSpawn is null || player.Pawn is not { IsValid: true } || player.SinceSpawn < AnnounceAfterSpawnSeconds )
			return;
		var text = player.AnnounceAfterSpawn;
		player.AnnounceAfterSpawn = null;
		HostAnnounce( text );
	}

	/// <summary>Host / offline: a line to everyone in the world (offline: this machine only).</summary>
	public static void HostAnnounce( string text )
	{
		if ( string.IsNullOrWhiteSpace( text ) || !IsAuthority )
			return;
		if ( Networking.IsActive )
			RpcWorldAnnouncement( text );
		else
			ShowAnnouncement( text );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcWorldAnnouncement( string text ) => ShowAnnouncement( text );

	static void ShowAnnouncement( string text )
	{
		Log.Info( $"[World] {text}" );
		WorldAnnouncement?.Invoke( text ?? "" );
	}

	// ---- client ----

	/// <summary>Client: the host turned this character away; no more join requests.</summary>
	static bool _characterRefused;

	static void ClientCharacterLockReset() => _characterRefused = false;

	/// <summary>Host → the joiner it accepted into a "this world only" world: its character is locked to that world now.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinCharacterLock( string lockId, string worldName )
	{
		if ( Networking.IsHost )
			return;
		CharacterWorldLock.LockLocal( lockId, worldName );
	}

	/// <summary>Host → a refused joiner: why. It leaves for the main menu, which shows the reason.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinCharacterRefused( string reason )
	{
		if ( Networking.IsHost || _characterRefused )
			return;
		_characterRefused = true;
		Log.Info( $"[CharacterLock] the host refused this character: {reason}" );
		CharacterWorldLock.SetMenuMessage( string.IsNullOrWhiteSpace( reason ) ? CharacterWorldLock.HostRefusalText : reason );
		ClientLeaveJoin();
	}
}
