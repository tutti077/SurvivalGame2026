using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Placeholder footstep sounds (Mark 2026-12-17, Playtest notes "sounds"). The player model has no anim graph, so the
/// engine's own footstep events never fire; instead every machine counts the distance its copy of each pawn walks on the
/// ground and plays one step per stride. The stride grows with speed (about 0.6 m walking, 1.3 m sprinting). The surface
/// comes from a short trace down: water, wood (build pieces), stone (rocks, boulders, caves) or dirt (everything else).
/// Sneaking plays them at a third of the volume. The events are <c>Assets/sounds/footsteps/footstep_*.sound</c>,
/// synthesised by <c>Tools/world_sounds/generate_world_sounds.py</c>.
/// </summary>
public partial class PlayerMovement
{
	[Property, Group( "Audio" ), Title( "Footstep sounds" )]
	public bool FootstepSoundsEnabled { get; set; } = true;

	const string FootstepEventDir = "sounds/footsteps/footstep_";

	Vector3 _footstepLastPos;
	bool _footstepHavePos;
	float _footstepDistanceMeters;

	/// <summary>Tests and the console: steps this machine has played for this pawn, and the last surface.</summary>
	internal int TestFootstepCount { get; private set; }
	internal string TestLastFootstepSurface { get; private set; }

	/// <summary>Every machine, every frame: plays a footstep each stride while the pawn walks on the ground.</summary>
	void TickFootstepAudio()
	{
		if ( !FootstepSoundsEnabled || Application.IsHeadless || Scene is null || Scene.IsEditor )
			return;

		var pos = WorldPosition;
		if ( !_footstepHavePos )
		{
			_footstepLastPos = pos;
			_footstepHavePos = true;
			return;
		}

		var delta = (pos - _footstepLastPos).WithZ( 0f );
		_footstepLastPos = pos;
		var meters = delta.Length / TerrainWorldUnits.MetersToEngine( 1f );

		// A teleport, respawn or fast travel is not a walk.
		if ( meters > 3f )
		{
			_footstepDistanceMeters = 0f;
			return;
		}

		if ( IsSeated || IsInBed || PodLocked || WingsuitDeployed || GrappleAttached || IsSnared )
		{
			_footstepDistanceMeters = 0f;
			return;
		}

		_controller ??= Components.Get<PlayerController>();
		var swimming = _controller is { IsValid: true, IsSwimming: true };

		if ( !swimming && !TraceFootstepGround( pos, out _ ) )
		{
			// In the air: the first step after landing comes a short way in, not at once.
			_footstepDistanceMeters = Math.Min( _footstepDistanceMeters, 0.3f );
			return;
		}

		var dt = Math.Max( Time.Delta, 0.0001f );
		var speed = meters / dt;
		if ( speed < 0.3f )
			return;

		_footstepDistanceMeters += meters;
		var stride = Math.Clamp( 0.45f + 0.17f * speed, 0.5f, 1.5f );
		if ( _footstepDistanceMeters < stride )
			return;

		_footstepDistanceMeters = 0f;
		PlayFootstep( pos, swimming );
	}

	bool TraceFootstepGround( Vector3 pos, out SceneTraceResult hit )
	{
		var up = TerrainWorldUnits.MetersToEngine( 0.3f );
		var down = TerrainWorldUnits.MetersToEngine( 0.45f );
		hit = Scene.Trace.Ray( pos + Vector3.Up * up, pos - Vector3.Up * down )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "trigger", "ignore" )
			.Run();
		return hit.Hit;
	}

	void PlayFootstep( Vector3 pos, bool swimming )
	{
		var surface = "dirt";
		if ( swimming || WaterProbe.IsPointUnderWater( Scene, pos + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.05f ) ) )
			surface = "water";
		else if ( TraceFootstepGround( pos, out var hit ) )
			surface = FootstepSurfaceOf( hit.GameObject );

		var evt = ResourceLibrary.Get<SoundEvent>( FootstepEventDir + surface + ".sound" );
		if ( evt is null )
			return;

		var handle = Sound.Play( evt, pos + Vector3.Up * 2f );
		if ( handle is not null && IsSneakingForNoise() )
			handle.Volume *= 0.35f;

		TestFootstepCount++;
		TestLastFootstepSurface = surface;
	}

	/// <summary>wood for build pieces, stone for rocks and caves, dirt for the rest (terrain, logs, props).</summary>
	static string FootstepSurfaceOf( GameObject go )
	{
		if ( go is null || !go.IsValid() )
			return "dirt";

		if ( go.Components.GetInAncestorsOrSelf<BuildPiece>() is not null )
			return "wood";

		var depth = 0;
		for ( var g = go; g is not null && g.IsValid() && depth < 5; g = g.Parent, depth++ )
		{
			var name = g.Name ?? "";
			if ( name.Contains( "rock", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "stone", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "boulder", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "cave", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "voxel", StringComparison.OrdinalIgnoreCase )
				|| g.Tags.Has( "rock" ) || g.Tags.Has( "stone" ) )
				return "stone";
			if ( g.Tags.Has( "wood" ) )
				return "wood";
		}

		return "dirt";
	}
}
