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

		if ( !GameSceneLoader.Load( MainMenuScenePath ) )
			Log.Warning( "[GameSettings] Quit to menu failed — is scenes/mainmenu.scene present?" );
	}

	/// <summary>The game closes without unloading the scene, so the world is saved here first.</summary>
	public static void QuitToDesktop()
	{
		WorldSave.HostSaveNow( "quit to desktop" );
		Sandbox.Game.Close();
	}
}
