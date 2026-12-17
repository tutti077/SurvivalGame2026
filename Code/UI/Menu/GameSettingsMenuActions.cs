using Sandbox;

namespace Survival;

/// <summary>Exit / navigation actions from the in-game settings menu.</summary>
public static class GameSettingsMenuActions
{
	/// <summary>Scene path to load for <see cref="QuitToMainMenu"/>.</summary>
	public const string MainMenuScenePath = GameSceneIdentity.MainMenuScenePath;

	public static void QuitToMainMenu()
	{
		if ( string.IsNullOrWhiteSpace( MainMenuScenePath ) )
			return;

		Mouse.Visibility = MouseVisibility.Visible;
		if ( !GameSceneLoader.LoadWithSplash( MainMenuScenePath, "Leaving World", "Saving your world…" ) )
			Log.Warning( "[GameSettings] Quit to menu failed — is scenes/mainmenu.scene present?" );
	}

	/// <summary>The game closes without unloading the scene, so the world is saved here first (an autosave file too; a joined client keeps its own character).</summary>
	public static void QuitToDesktop()
	{
		WorldSave.HostSaveNow( "quit to desktop", WorldSaveKind.Autosave );
		WorldPlayerSpawn.ClientSaveOwnCharacter( "quit to desktop" );
		Sandbox.Game.Close();
	}

	/// <summary>The pause menu's Save button (Mark 2026-12-14: manual saves come from here only): the host writes the world save and a manual save file. Returns the button's new text.</summary>
	public static string SaveGame()
	{
		if ( !WorldSave.IsAuthority )
			return "Only the host can save";
		if ( string.IsNullOrWhiteSpace( WorldSave.LoadedWorld ) )
			return "No world to save here";

		return WorldSave.HostSaveNow( "pause menu Save", WorldSaveKind.Manual )
			? $"Saved - {DateTime.Now.ToString( "h:mm tt", System.Globalization.CultureInfo.InvariantCulture )}"
			: "Save failed - see the console";
	}
}
