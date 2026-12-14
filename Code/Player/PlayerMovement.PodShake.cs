using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Camera shake from a <see cref="StasisPod"/> coming down (Mark 2026-12-02: "add some screenshake to when the player
/// stasis pod crashes down"). A rumble builds over the last <see cref="PodShakeRumbleLeadSeconds"/> of the flight and
/// the impact kicks hard, dying out over <see cref="PodShakeImpactSeconds"/>. Every peer runs the pod from its synced
/// <see cref="StasisPod.LaunchTime"/>, so the shake is computed here, owner-local, with no RPC: the rider feels it at full
/// strength, players watching an arrival feel it fade out to nothing at <see cref="PodShakeRadiusMeters"/>.
/// The shake is an offset on the finished camera transform (<c>PostCameraSetup</c>), never on <c>EyeAngles</c> or the root.
/// </summary>
public sealed partial class PlayerMovement
{
	[Property, Group( "Stasis Pod" ), Title( "Shake - Impact Degrees" ), Range( 0f, 10f )]
	public float PodShakeImpactDegrees { get; set; } = 3.2f;

	[Property, Group( "Stasis Pod" ), Title( "Shake - Impact Seconds" ), Range( 0.1f, 3f )]
	public float PodShakeImpactSeconds { get; set; } = 0.75f;

	[Property, Group( "Stasis Pod" ), Title( "Shake - Rumble Degrees" ), Range( 0f, 5f )]
	public float PodShakeRumbleDegrees { get; set; } = 0.7f;

	[Property, Group( "Stasis Pod" ), Title( "Shake - Rumble Lead Seconds" ), Range( 0f, 6f )]
	public float PodShakeRumbleLeadSeconds { get; set; } = 1.6f;

	/// <summary>Full strength inside this distance of the pod (metres).</summary>
	[Property, Group( "Stasis Pod" ), Title( "Shake - Full Strength Meters" ), Range( 0f, 50f )]
	public float PodShakeFullMeters { get; set; } = 6f;

	/// <summary>No shake beyond this distance of the pod (metres).</summary>
	[Property, Group( "Stasis Pod" ), Title( "Shake - Radius Meters" ), Range( 1f, 300f )]
	public float PodShakeRadiusMeters { get; set; } = 60f;

	/// <summary>Owner, last step of <c>PostCameraSetup</c>: jolt the camera by every arriving pod in range.</summary>
	void ApplyPodShake( CameraComponent camera )
	{
		if ( StasisPod.Registered.Count == 0 )
			return;

		var trauma = 0f;
		var camPos = camera.WorldPosition;
		foreach ( var pod in StasisPod.Registered )
		{
			if ( pod is null || !pod.IsValid() || !pod.Arrival )
				continue;

			var t = pod.SecondsSinceImpact;
			if ( t >= PodShakeImpactSeconds || Time.Now < pod.LaunchTime )
				continue;

			float k;
			if ( t >= 0f )
			{
				var left = 1f - t / MathF.Max( 0.05f, PodShakeImpactSeconds );
				k = left * left;
			}
			else
			{
				var lead = MathF.Max( 0.05f, PodShakeRumbleLeadSeconds );
				if ( t < -lead )
					continue;
				var ramp = 1f + t / lead;
				k = ramp * ramp * (PodShakeRumbleDegrees / MathF.Max( 0.01f, PodShakeImpactDegrees ));
			}

			// The rider is in the pod: distance 0. Watchers measure to the pod (in flight) or the landing point.
			var riding = _podRidden == pod;
			var at = t >= 0f ? pod.LandPos : pod.WorldPosition;
			var meters = riding ? 0f : TerrainWorldUnits.EngineToMeters( Vector3.DistanceBetween( camPos, at ) );
			var full = MathF.Max( 0f, PodShakeFullMeters );
			var radius = MathF.Max( full + 0.5f, PodShakeRadiusMeters );
			var near = 1f - Math.Clamp( (meters - full) / (radius - full), 0f, 1f );
			trauma = MathF.Max( trauma, k * near * near );
		}

		if ( trauma <= 0.0005f )
			return;

		// Smooth pseudo-noise: a few incommensurate sines per axis (no allocation, no Random per frame).
		var n = Time.Now;
		var deg = PodShakeImpactDegrees * trauma;
		var pitch = deg * (0.6f * MathF.Sin( n * 71.3f ) + 0.4f * MathF.Sin( n * 43.1f + 1.7f ));
		var yaw = deg * 0.6f * (0.6f * MathF.Sin( n * 63.7f + 0.4f ) + 0.4f * MathF.Sin( n * 37.9f + 2.9f ));
		var roll = deg * 0.8f * (0.6f * MathF.Sin( n * 57.1f + 2.2f ) + 0.4f * MathF.Sin( n * 29.3f + 0.9f ));
		camera.WorldRotation = camera.WorldRotation * Rotation.From( pitch, yaw, roll );

		var jolt = TerrainWorldUnits.MetersToEngine( 0.035f ) * trauma;
		camera.WorldPosition += camera.WorldRotation.Up * (jolt * MathF.Sin( n * 53.9f + 0.3f ))
			+ camera.WorldRotation.Left * (jolt * 0.6f * MathF.Sin( n * 47.3f + 1.1f ));
	}
}
