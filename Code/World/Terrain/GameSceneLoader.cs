namespace Survival;

/// <summary>Replaces the active scene (menu ↔ world) without additive loading.</summary>
public static class GameSceneLoader
{
	/// <summary>
	/// The splash first (<see cref="SceneLoadSplash"/>: the menu art and a loading bar), then the scene change. Used for the
	/// menu → world and world → menu trips; falls back to a plain load when there is no scene to draw the splash in.
	/// </summary>
	public static bool LoadWithSplash( string scenePath, string title, string status )
	{
		if ( string.IsNullOrWhiteSpace( scenePath ) )
			return false;

		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() || scene.Camera is null || !scene.Camera.IsValid() )
			return Load( scenePath );

		if ( !ResourceLibrary.Get<SceneFile>( scenePath ).IsValid() )
		{
			Log.Warning( $"[GameSceneLoader] Scene not found: {scenePath}" );
			return false;
		}

		// A second click while the splash runs changes nothing.
		if ( scene.GetAllComponents<SceneLoadSplash>().Any() )
			return true;

		SceneLoadSplash.Begin( scene, scenePath, title, status );
		return true;
	}

	/// <param name="engineLoadingScreen">False when <see cref="SceneLoadSplash"/> is already covering the screen.</param>
	public static bool Load( string scenePath, bool engineLoadingScreen = true )
	{
		if ( string.IsNullOrWhiteSpace( scenePath ) )
			return false;

		var sceneFile = ResourceLibrary.Get<SceneFile>( scenePath );
		if ( !sceneFile.IsValid() )
		{
			Log.Warning( $"[GameSceneLoader] Scene not found: {scenePath}" );
			return false;
		}

		var options = new SceneLoadOptions
		{
			IsAdditive = false,
			DeleteEverything = true,
			ShowLoadingScreen = engineLoadingScreen,
		};

		if ( !options.SetScene( sceneFile ) )
		{
			Log.Warning( $"[GameSceneLoader] Failed to set scene: {scenePath}" );
			return false;
		}

		// Leaving a world (quit to menu, another save): the host saves it while every part is still running, as an autosave
		// file too (Mark 2026-12-14: quitting writes an autosave). Nothing happens when no world is loaded (the main menu).
		WorldSave.HostSaveNow( $"leaving for {scenePath}", WorldSaveKind.Autosave );
		// A joined client keeps its own copy of the character it had on the server (WorldPlayerSpawn.Character.cs).
		WorldPlayerSpawn.ClientSaveOwnCharacter( $"leaving for {scenePath}" );
		// Back to the menu leaves the network game first: a host changing scene with a lobby up would take its joiners to the
		// menu with it, and the menu's Single player must start with no lobby (MultiplayerLobby).
		if ( string.Equals( scenePath, GameSceneIdentity.MainMenuScenePath, System.StringComparison.OrdinalIgnoreCase ) )
			MultiplayerLobby.Close( "back to the main menu" );
		return Sandbox.Game.ChangeScene( options );
	}
}
