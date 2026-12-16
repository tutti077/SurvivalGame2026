using System;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// The test character (Mark 2026-12-15: test runs on his PC played as his own Steam id and saved a full test kit onto his real
/// character; he chose "Tests use their own character"). While it is on, every player-scoped file - the carried character
/// (<see cref="PlayerCharacterState"/>), the look (<see cref="PlayerCharacter"/>), the per-world spot (<see cref="PlayerWorldSave"/>),
/// quests, known recipes, hints, controls and map markup - reads and writes <c>2Tgames/players/test_&lt;steamid&gt;/</c> instead of
/// <c>players/&lt;steamid&gt;/</c>, so the real character is never read into a test or written by one. All of those stores build
/// their paths through <see cref="QuestSaveStore.GetPlayerFolder"/>, the one place the prefix goes in.
/// <para>
/// Kept on this machine in <c>test_character.json</c> (FileSystem.Data), so it outlives an editor restart. Not a host-wide dev
/// setting: each machine decides for its own disk (the host's files for joiners follow the host's switch).
/// Turning it on is allowed any time (a world already running keeps the character it loaded, and from then on saves only to the
/// test folder); turning it off is refused while a main.scene world is running, because that world would then write the
/// test character over the real one. The build label in the corner says "test character" while it is on.
/// <c>Tools/run_tests.py</c> turns it on before any suite.
/// </para>
/// </summary>
public static class TestCharacter
{
	const string FileName = "test_character.json";
	public const string FolderPrefix = "test_";

	static bool _loaded;
	static bool _on;

	public static event Action Changed;

	public static bool On
	{
		get
		{
			EnsureLoaded();
			return _on;
		}
	}

	/// <summary>The player folder name for <paramref name="sanitizedKey"/> under the current switch.</summary>
	public static string FolderName( string sanitizedKey ) => On ? FolderPrefix + sanitizedKey : sanitizedKey;

	/// <summary>Set the switch. False with <paramref name="reason"/> when refused (turning off inside a running world).</summary>
	public static bool TrySet( bool on, out string reason )
	{
		reason = null;
		EnsureLoaded();
		if ( on == _on )
			return true;

		if ( !on && IsWorldRunning() )
		{
			reason = "a world is loaded: quit to the main menu first, or it would save the test character over your real one";
			return false;
		}

		_on = on;
		Write();
		// Every store that caches the player's file by key reloads from the other folder on its next read.
		QuestTracker.Invalidate();
		RecipeKnowledge.Invalidate();
		GameHintsStore.Invalidate();
		ControlBindings.Invalidate();
		Changed?.Invoke();
		return true;
	}

	static bool IsWorldRunning()
		=> Sandbox.Game.ActiveScene is { IsValid: true } scene && scene.GetAllComponents<WorldPlayerSpawn>().Any();

	static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		try
		{
			if ( FileSystem.Data.FileExists( FileName ) )
				_on = FileSystem.Data.ReadAllText( FileName ).Replace( " ", "" ).Contains( "\"on\":true", StringComparison.OrdinalIgnoreCase );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[TestCharacter] could not read {FileName}: {ex.Message}" );
		}
	}

	static void Write()
	{
		try
		{
			FileSystem.Data.WriteAllText( FileName, $"{{ \"on\": {(_on ? "true" : "false")} }}" );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[TestCharacter] could not write {FileName}: {ex.Message}" );
		}
	}

	[ConCmd( "test_character" )]
	public static void ConCmdTestCharacter( string value = null )
	{
		if ( !string.IsNullOrWhiteSpace( value ) )
		{
			var on = value.Trim() is "1" or "on" or "true";
			if ( !TrySet( on, out var reason ) )
				Log.Warning( $"[TestCharacter] not turned off: {reason}." );
		}
		Log.Info( $"[TestCharacter] {(On ? "ON - player files go to players/test_<steamid>/, your real character is not touched" : "off - player files are your real character's")}" );
	}
}
