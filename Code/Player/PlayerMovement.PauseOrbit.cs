using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The camera while the world is paused on the settings page (<see cref="WorldPause"/>, Mark 2026-12-15: "the whole world should
/// stop and we should make the camera rotate around the player"). Owner only: the camera circles the pawn at
/// <see cref="PauseOrbitDistanceMeters"/>, looking down <see cref="PauseOrbitPitchDegrees"/>, turning
/// <see cref="PauseOrbitDegreesPerSecond"/> on real time (the scene's clock is stopped). It starts from the view the player had
/// and eases out to the orbit over <see cref="PauseOrbitEaseSeconds"/>. A first-person player is put in third person for the
/// pause so the body shows, and gets first person back on resume. Not while riding the stasis pod (its camera stays).
/// Like every camera write here, this places the finished camera only: never <c>EyeAngles</c> or the root.
/// </summary>
public sealed partial class PlayerMovement
{
	[Property, Group( "Camera" ), Title( "Pause orbit: distance (m)" ), Description( "How far the camera circles from the player while the world is paused on the settings page." ), Range( 1f, 10f ), Step( 0.25f )]
	public float PauseOrbitDistanceMeters { get; set; } = 3.5f;

	[Property, Group( "Camera" ), Title( "Pause orbit: speed (deg/s)" ), Description( "How fast the paused camera circles (real time). 6 = one turn a minute." ), Range( 0f, 90f ), Step( 1f )]
	public float PauseOrbitDegreesPerSecond { get; set; } = 6f;

	[Property, Group( "Camera" ), Title( "Pause orbit: look down (deg)" ), Range( -30f, 60f ), Step( 1f )]
	public float PauseOrbitPitchDegrees { get; set; } = 15f;

	[Property, Group( "Camera" ), Title( "Pause orbit: ease in (s)" ), Description( "Real seconds from the player's view out to the orbit." ), Range( 0f, 3f ), Step( 0.05f )]
	public float PauseOrbitEaseSeconds { get; set; } = 0.8f;

	bool _pauseOrbitActive;
	bool _pauseOrbitRestoreFirstPerson;
	double _pauseOrbitStartReal;
	float _pauseOrbitStartYaw;
	float _pauseOrbitStartPitch;
	float _pauseOrbitStartDistance;

	/// <summary>Owner, every frame (OnUpdate runs at time scale 0): start or end the orbit with the pause.</summary>
	void TickPauseOrbit()
	{
		var want = WorldPause.IsPaused && !_podAppliedLocal;
		if ( want == _pauseOrbitActive )
			return;

		if ( want )
			BeginPauseOrbit();
		else
			EndPauseOrbit();
	}

	void BeginPauseOrbit()
	{
		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() )
			return;

		_pauseOrbitActive = true;
		_pauseOrbitStartReal = RealTime.GlobalNow;
		_pauseOrbitStartYaw = _controller.EyeAngles.yaw;
		_pauseOrbitStartPitch = Math.Clamp( _controller.EyeAngles.pitch, -60f, 75f );
		_pauseOrbitStartDistance = _controller.ThirdPerson ? Math.Max( 0f, _cameraZoomDistance ) : 0f;

		_pauseOrbitRestoreFirstPerson = !_controller.ThirdPerson;
		if ( _pauseOrbitRestoreFirstPerson )
			_controller.ThirdPerson = true;
	}

	void EndPauseOrbit()
	{
		_pauseOrbitActive = false;
		if ( _pauseOrbitRestoreFirstPerson && _controller is not null && _controller.IsValid() )
			_controller.ThirdPerson = false;
		_pauseOrbitRestoreFirstPerson = false;
	}

	/// <summary>Owner, from <c>PostCameraSetup</c>: place the paused camera. False when not orbiting (the normal camera stays).</summary>
	bool PlacePauseOrbitCamera( CameraComponent camera )
	{
		if ( !_pauseOrbitActive || !WorldPause.IsPaused || _controller is null || !_controller.IsValid() )
			return false;

		var unitsPerMeter = MathF.Max( 1f, _controller.BodyHeight ) / 1.8f;
		var elapsed = (float)(RealTime.GlobalNow - _pauseOrbitStartReal);
		var ease = PauseOrbitEaseSeconds <= 0f ? 1f : Math.Clamp( elapsed / PauseOrbitEaseSeconds, 0f, 1f );
		ease = ease * ease * (3f - 2f * ease);

		var root = GameObject.WorldPosition;
		var eye = root + Vector3.Up * Math.Max( 8f, _controller.BodyHeight - _controller.EyeDistanceFromTop );
		var chest = root + Vector3.Up * (_controller.BodyHeight * 0.6f);
		var pivot = Vector3.Lerp( eye, chest, ease );

		var distance = MathX.Lerp( _pauseOrbitStartDistance, Math.Max( 0.5f, PauseOrbitDistanceMeters ) * unitsPerMeter, ease );
		var pitch = MathX.Lerp( _pauseOrbitStartPitch, PauseOrbitPitchDegrees, ease );
		var yaw = _pauseOrbitStartYaw + elapsed * PauseOrbitDegreesPerSecond;
		var rot = Rotation.From( pitch, yaw, 0f );
		var target = pivot - rot.Forward * distance;

		// The same wall / ground sweep as the gameplay camera: the orbit never ends up inside a hill, a tree or a wall.
		var radius = Math.Max( 6f, _controller.BodyRadius * 0.45f );
		var tr = Scene.Trace.Sphere( radius, pivot, target )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "player", "trigger" )
			.Run();

		camera.WorldPosition = tr.Hit && tr.GameObject.IsValid() ? tr.HitPosition + tr.Normal * Math.Max( 4f, radius ) : target;
		camera.WorldRotation = rot;
		return true;
	}
}
