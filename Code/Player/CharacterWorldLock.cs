using System;
using Sandbox;

namespace Survival;

/// <summary>
/// "This world only" worlds (Mark 2026-12-16, Game doc: "somebody has 20 more free time hours a week and their character over
/// levels and they just totally outrank us. I want a way for the host to set a flag on the world save that makes it so that they
/// need to make a new character to join that world for the first time and that character cannot join any other worlds ... it only
/// takes 1 to ruin it!"; then: "If they log out they're not allowed to use that player character in any other world, says
/// "locked to xyz world" in red. I think the player should have a back door to unlock the character in case the save file breaks
/// (maybe some cmd prompt they can enter) but their character will be flagged for "left this world" and it'll be announced when
/// they rejoin the world it was locked to.").
/// <para>
/// The world: <see cref="WorldSaveRecipe.CharacterLockId"/> (set on the main menu's Characters row). The character: its
/// character.json (<see cref="PlayerCharacter.SaveFile"/>) holds <c>lockedWorldId</c> / <c>lockedWorldName</c> (the lock) and
/// <c>leftLockedWorldId</c> / <c>leftLockedWorldName</c> (the back door's flag), read into <see cref="CharacterRoster.Entry"/>.
/// The rules (<see cref="Check"/>) run on the main menu before Start / Create / Join, again on the host for every joiner
/// (WorldPlayerSpawn.CharacterLock.cs) and for the host's own character when its world starts. They hold for the host too: the
/// point is that nobody, host included, brings an over-levelled character into the world.
/// </para>
/// </summary>
public static class CharacterWorldLock
{
	/// <summary>Lobby data key: the world's lock id when it is "this world only" (absent = any character).</summary>
	public const string LobbyKey = "charlock";

	/// <summary>What the menu says when the picked character does not qualify for a "this world only" world.</summary>
	public const string NeedsNewCharacterText = "This world needs a new character.";

	/// <summary>What the host tells a joiner whose character does not qualify.</summary>
	public const string HostRefusalText = "This world needs a character made for it.";

	/// <summary>The menu's stand-in for a lock id that is made at launch (the Characters row turned on for a world that had none).</summary>
	public const string NewLockPlaceholder = "(new lock)";

	public enum Verdict
	{
		/// <summary>The world takes any character and this one is not locked.</summary>
		Free,
		/// <summary>Locked to this world already.</summary>
		AlreadyLocked,
		/// <summary>A fresh character: allowed, and locked to this world once the world starts / the join is accepted.</summary>
		LockNow,
		/// <summary>Freed from this world's lock with the back door and now coming back: allowed, announced to everyone there, locked again.</summary>
		Return,
		/// <summary>Locked to another world: refused ("Locked to ...").</summary>
		LockedElsewhere,
		/// <summary>A "this world only" world and a character that has played elsewhere: refused ("This world needs a new character.").</summary>
		NeedsNewCharacter,
	}

	public static bool Allowed( Verdict verdict ) => verdict is Verdict.Free or Verdict.AlreadyLocked or Verdict.LockNow or Verdict.Return;

	/// <summary>The one rule set (menu, host and the host's own character use it).</summary>
	public static Verdict Check( string worldLockId, string characterLockId, string leftLockId, bool fresh )
	{
		worldLockId ??= "";
		characterLockId ??= "";
		leftLockId ??= "";
		if ( characterLockId.Length > 0 )
			return string.Equals( characterLockId, worldLockId, StringComparison.Ordinal ) ? Verdict.AlreadyLocked : Verdict.LockedElsewhere;
		if ( worldLockId.Length == 0 )
			return Verdict.Free;
		if ( string.Equals( leftLockId, worldLockId, StringComparison.Ordinal ) )
			return Verdict.Return;
		return fresh ? Verdict.LockNow : Verdict.NeedsNewCharacter;
	}

	public static Verdict Check( string worldLockId, CharacterRoster.Entry character )
		=> Check( worldLockId, character?.LockedWorldId, character?.LeftLockedWorldId, character?.IsFresh ?? true );

	/// <summary>"Locked to &lt;world&gt;" (red on the Characters page and in the Worlds page's status).</summary>
	public static string LockedToText( string worldName )
		=> $"Locked to {(string.IsNullOrWhiteSpace( worldName ) ? "another world" : worldName)}";

	/// <summary>The refusal line for a refused verdict ("" when allowed).</summary>
	public static string RefusalText( Verdict verdict, string characterLockName )
		=> verdict switch
		{
			Verdict.LockedElsewhere => LockedToText( characterLockName ),
			Verdict.NeedsNewCharacter => NeedsNewCharacterText,
			_ => "",
		};

	/// <summary>"&lt;name&gt; left this world and came back." - the host announces it to everyone in the world.</summary>
	public static string ReturnAnnouncement( string characterName )
		=> $"{(string.IsNullOrWhiteSpace( characterName ) ? "Someone" : characterName)} left this world and came back.";

	/// <summary>
	/// This machine's picked character, now in <paramref name="worldLockId"/>'s world (the host's world started, or the host
	/// accepted the join): lock it there. The left-world flag is kept (shown by <c>character_list</c>; a later unlock sets it again).
	/// </summary>
	public static void LockLocal( string worldLockId, string worldName )
	{
		if ( string.IsNullOrEmpty( worldLockId ) )
			return;
		var character = CharacterRoster.Selected;
		if ( string.Equals( character.LockedWorldId, worldLockId, StringComparison.Ordinal )
			&& string.Equals( character.LockedWorldName, worldName ?? "", StringComparison.Ordinal ) )
			return;
		if ( PlayerCharacter.WriteLockFor( character.Key, worldLockId, worldName ?? "", character.LeftLockedWorldId, character.LeftLockedWorldName ) )
			Log.Info( $"[CharacterLock] {character.DisplayName} ({character.Key}) is locked to '{worldName}' ({worldLockId})." );
		ClearMadeFor();
	}

	// ---- "New character for this world" (main menu) ----

	static string _madeForCharacterId;
	static string _madeForWorldName;

	/// <summary>The main menu made character <paramref name="characterId"/> for a "this world only" world it goes on to start or join (shown on the Characters page until the lock is written).</summary>
	public static void MarkMadeFor( string characterId, string worldName )
	{
		_madeForCharacterId = CharacterRoster.SanitizeId( characterId );
		_madeForWorldName = worldName ?? "";
	}

	/// <summary>The world a still unlocked character was made for on this run of the game; null when none.</summary>
	public static string MadeForWorld( string characterId )
		=> _madeForCharacterId is not null && string.Equals( _madeForCharacterId, CharacterRoster.SanitizeId( characterId ), StringComparison.Ordinal ) ? _madeForWorldName : null;

	static void ClearMadeFor()
	{
		_madeForCharacterId = null;
		_madeForWorldName = null;
	}

	// ---- a refusal carried back to the main menu ----

	static string _menuMessage;

	/// <summary>A refusal (the host turned the join down, or the host's own character did not qualify) for the main menu to show once it is up.</summary>
	public static void SetMenuMessage( string message ) => _menuMessage = message;

	public static string TakeMenuMessage()
	{
		var message = _menuMessage;
		_menuMessage = null;
		return message;
	}

	// ---- the back door ----

	[ConCmd( "character_unlock", Help = "Main menu only: frees the picked character from its \"this world only\" lock (for a broken save). It is flagged as having left that world, and coming back there is announced to everyone." )]
	public static void ConCmdUnlock()
	{
		if ( CharacterRoster.IsWorldRunning() )
		{
			Log.Info( "[CharacterLock] refused: a world is loaded: quit to the main menu to unlock a character." );
			return;
		}

		var character = CharacterRoster.Selected;
		if ( !character.IsLocked )
		{
			Log.Info( $"[CharacterLock] {character.DisplayName} is not locked to any world." );
			return;
		}

		if ( !PlayerCharacter.WriteLockFor( character.Key, "", "", character.LockedWorldId, character.LockedWorldName ) )
		{
			Log.Warning( $"[CharacterLock] could not write {character.DisplayName}'s character.json; still locked." );
			return;
		}
		Log.Info( $"[CharacterLock] {character.DisplayName} unlocked from '{character.LockedWorldName}' ({character.LockedWorldId}) and flagged as having left it: "
			+ "it can start or join any world now, and coming back to that world is announced to everyone there." );
	}
}
