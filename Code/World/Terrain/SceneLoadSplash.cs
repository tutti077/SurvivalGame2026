using System;

namespace Survival;

/// <summary>
/// The splash between the menu and a world (Mark 2026-12-17 playtest notes: "Need a splash page for when we load into/out of
/// the world. Something that shows some dummy loading bar if needed and a pretty page that shows our main menu page").
/// <see cref="GameSceneLoader.LoadWithSplash"/> puts the world load screen (<see cref="TerrainWorldLoadScreen"/>, the main
/// menu's art behind it) on the current camera, runs its bar up for <see cref="FillSeconds"/>, then changes scene. The scene
/// change itself runs without the engine's own loading screen, so the splash is what stays on screen while the next scene
/// loads; in a world the world's own load screen then carries the real progress.
/// </summary>
public sealed class SceneLoadSplash : Component
{
	/// <summary>How long the dummy bar takes to fill before the scene change starts.</summary>
	public const float FillSeconds = 0.9f;

	string _scenePath;
	string _title;
	string _status;
	TerrainWorldLoadScreenHost _screen;
	TimeSince _started;
	bool _loaded;

	public static void Begin( Scene scene, string scenePath, string title, string status )
	{
		var go = scene.CreateObject();
		go.Name = "Scene Load Splash";
		var splash = go.Components.Create<SceneLoadSplash>();
		splash._scenePath = scenePath;
		splash._title = title;
		splash._status = status;
	}

	protected override void OnStart()
	{
		_started = 0f;
		var camera = Scene.Camera;
		if ( camera is not null && camera.IsValid() )
		{
			_screen = camera.Components.Get<TerrainWorldLoadScreenHost>()
			          ?? camera.Components.Create<TerrainWorldLoadScreenHost>();
		}

		_screen?.Show( _title, _status, 0f );

		// Over the player HUD's own screen panel too (it can sit above the camera's on leaving a world).
		var panel = camera is not null && camera.IsValid() ? camera.Components.Get<ScreenPanel>() : null;
		if ( panel is not null && panel.IsValid() && panel.ZIndex < SplashZIndex )
			panel.ZIndex = SplashZIndex;
	}

	const int SplashZIndex = 5000;

	protected override void OnUpdate()
	{
		if ( _loaded )
			return;

		var t = Math.Clamp( _started / FillSeconds, 0f, 1f );
		// Eased, and held short of full: the real load is still to come.
		var shown = 0.9f * ( 1f - ( 1f - t ) * ( 1f - t ) );
		_screen?.Show( _title, _status, shown );

		if ( t < 1f )
			return;

		_loaded = true;
		if ( !GameSceneLoader.Load( _scenePath, engineLoadingScreen: false ) )
		{
			_screen?.Hide();
			GameObject.Destroy();
		}
	}
}
