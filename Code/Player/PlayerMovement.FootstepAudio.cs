using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Footstep sounds (Mark 2026-12-17, Playtest notes "sounds"; 2026-12-21: "far too loud and slightly off time"). Every
/// machine plays the steps of its copy of each pawn, timed to the feet of the body as it is drawn: a foot that was lifted
/// and comes back down to the ground level of the stride is a step (<see cref="TickFootLandings"/>), so the sound falls on
/// the landing in the walk and run clips at any speed. When the body is not being animated (hidden, culled) the feet do
/// not move, and one step per stride of distance walked is played instead (about 0.6 m walking, 1.3 m sprinting). The
/// surface comes from a short trace down: water, wood (build pieces), stone (rocks, boulders, caves), grass (terrain where
/// the ground is Clover grass, <see cref="TerrainWorldManager.IsGrassFootingAt"/>; Mark 2026-12-29: "use this sound effect
/// instead for grass", ripped from his video, <c>footstep_grass</c>) or dirt (everything else). A surface whose event is
/// missing plays dirt. Sneaking plays them at a third of the volume. The events are <c>Assets/sounds/footsteps/footstep_*.sound</c>:
/// dirt, stone and water synthesised by <c>Tools/world_sounds/generate_world_sounds.py</c>, wood cut from Mark's
/// recording by <c>Tools/sound_import/slice_recordings.py</c>, grass from his ripped grass walk by
/// <c>Tools/sound_import/slice_grass_steps.py</c>. The water steps (wading and every swim stroke) are off
/// since 2026-12-28 (Mark, playtest notes: "Water noise is horrific! Remove that for now"): <see cref="WaterStepSounds"/>,
/// console <c>water_steps 1</c> brings them back; the event and its wavs are kept.
/// </summary>
public partial class PlayerMovement
{
	[Property, Group( "Audio" ), Title( "Footstep sounds" )]
	public bool FootstepSoundsEnabled { get; set; } = true;

	const string FootstepEventDir = "sounds/footsteps/footstep_";

	/// <summary>Off = no footstep_water while wading or swimming (Mark 2026-12-28: "Water noise is horrific! Remove that for
	/// now"); every other surface still plays. Console <c>water_steps [0|1]</c>.</summary>
	public static bool WaterStepSounds { get; set; } = false;

	Vector3 _footstepLastPos;
	bool _footstepHavePos;
	float _footstepDistanceMeters;

	/// <summary>A foot has landed when it has come down at least this far from the top of its swing, has slowed to under
	/// <see cref="FootSettleMetersPerSecond"/> (a swinging foot comes down at 2-4 m/s) ...</summary>
	const float FootDropMeters = 0.07f;
	const float FootSettleMetersPerSecond = 0.8f;
	/// <summary>... within this of the stride's ground level (the lower foot, see <see cref="TickFootLandings"/>).</summary>
	const float FootNearGroundMeters = 0.06f;
	/// <summary>The feet have not moved for this long while the pawn walks: the body is not animating, count distance instead.</summary>
	const double FootStillSeconds = 0.35;
	/// <summary>Never two steps closer together than this.</summary>
	const double FootstepMinGapSeconds = 0.12;

	PlayerAnimation _footstepAnimation;
	float _footGroundMeters = float.MaxValue;
	float _footLastLeft;
	float _footLastRight;
	float _footPeakLeft;
	float _footPeakRight;
	double _footMovedAt;
	double _footstepPlayedAt;

	/// <summary>Tests and the console: steps this machine has played for this pawn, and the last surface.</summary>
	internal int TestFootstepCount { get; private set; }
	internal string TestLastFootstepSurface { get; private set; }
	/// <summary>Tests: how many of those steps were timed to a foot landing (the rest counted distance).</summary>
	internal int TestFootLandingCount { get; private set; }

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

		var now = Time.NowDouble;
		if ( !swimming && TickFootLandings( pos, dt, now, out var landed ) )
		{
			_footstepDistanceMeters = 0f;
			if ( landed && now - _footstepPlayedAt >= FootstepMinGapSeconds )
			{
				_footstepPlayedAt = now;
				TestFootLandingCount++;
				PlayFootstep( pos, false );
			}
			return;
		}

		_footstepDistanceMeters += meters;
		var stride = Math.Clamp( 0.45f + 0.17f * speed, 0.5f, 1.5f );
		if ( _footstepDistanceMeters < stride )
			return;

		_footstepDistanceMeters = 0f;
		_footstepPlayedAt = now;
		PlayFootstep( pos, swimming );
	}

	/// <summary>
	/// Reads both feet of the drawn body. False when there is no body or its feet have stood still for
	/// <see cref="FootStillSeconds"/> (not animating: the caller counts distance). <paramref name="landed"/>: a foot came
	/// down from its swing and stopped at the ground this frame. The ground level follows the lower foot: it drops with it
	/// at once and rises 0.3 m/s between plants, so it holds through the flight of a run and finds a new pose's level quickly.
	/// </summary>
	bool TickFootLandings( Vector3 pos, float dt, double now, out bool landed )
	{
		landed = false;
		_footstepAnimation ??= Components.Get<PlayerAnimation>();
		var body = _footstepAnimation?.MirrorSourceBody;
		if ( body is null || !body.TryGetBoneTransform( "foot_l", out var leftTx ) || !body.TryGetBoneTransform( "foot_r", out var rightTx ) )
			return false;

		var perMeter = TerrainWorldUnits.MetersToEngine( 1f );
		var left = (leftTx.Position.z - pos.z) / perMeter;
		var right = (rightTx.Position.z - pos.z) / perMeter;
		var lastLeft = _footLastLeft;
		var lastRight = _footLastRight;
		_footLastLeft = left;
		_footLastRight = right;

		if ( MathF.Abs( left - lastLeft ) > 0.002f || MathF.Abs( right - lastRight ) > 0.002f )
			_footMovedAt = now;
		if ( now - _footMovedAt > FootStillSeconds )
		{
			_footGroundMeters = float.MaxValue;
			_footPeakLeft = left;
			_footPeakRight = right;
			return false;
		}

		_footGroundMeters = Math.Min( _footGroundMeters + 0.3f * dt, Math.Min( left, right ) );
		var settle = FootSettleMetersPerSecond * dt;
		landed = FootLanded( left, lastLeft, settle, _footGroundMeters, ref _footPeakLeft )
			| FootLanded( right, lastRight, settle, _footGroundMeters, ref _footPeakRight );
		return true;
	}

	static bool FootLanded( float height, float last, float settle, float ground, ref float peak )
	{
		peak = Math.Max( peak, height );
		if ( peak - height < FootDropMeters || height < last - settle || height - ground > FootNearGroundMeters )
			return false;

		peak = height;
		return true;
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
		{
			surface = FootstepSurfaceOf( hit.GameObject );
			if ( surface != "wood" && ToolPickaxe.IsGround( hit.GameObject ) && IsGrassFooting( hit.HitPosition ) )
				surface = "grass";
		}

		if ( surface == "water" && !WaterStepSounds )
			return;

		var evt = ResourceLibrary.Get<SoundEvent>( FootstepEventDir + surface + ".sound" );
		if ( evt is null && surface == "grass" )
			evt = ResourceLibrary.Get<SoundEvent>( FootstepEventDir + "dirt.sound" );
		if ( evt is null )
			return;

		var handle = Sound.Play( evt, pos + Vector3.Up * 2f );
		if ( handle is not null && IsSneakingForNoise() )
			handle.Volume *= 0.35f;

		TestFootstepCount++;
		TestLastFootstepSurface = surface;
	}

	TerrainWorldManager _footstepTerrain;

	/// <summary>The terrain under a dirt step is Clover grass (the world's terrain manager decides; none = not grass).</summary>
	bool IsGrassFooting( Vector3 point )
	{
		if ( _footstepTerrain is null || !_footstepTerrain.IsValid() )
		{
			_footstepTerrain = null;
			foreach ( var manager in Scene.GetAllComponents<TerrainWorldManager>() )
			{
				_footstepTerrain = manager;
				break;
			}
		}

		return _footstepTerrain is not null && _footstepTerrain.IsGrassFootingAt( point );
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

	[ConCmd( "water_steps" )]
	static void WaterStepsCommand( int on = -1 )
	{
		WaterStepSounds = on < 0 ? !WaterStepSounds : on != 0;
		Log.Info( $"[Footsteps] water steps (wading, swim strokes) {(WaterStepSounds ? "ON" : "OFF")}" );
	}
}
