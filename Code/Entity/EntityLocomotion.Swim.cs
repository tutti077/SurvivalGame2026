using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Swimming for bodies whose brain asks for it (<see cref="CanSwim"/>: scavs; animals keep to the ground).
/// Mark 2026-12-01: scavs "primarily travel across the top of the water where they can then submerge and dive deep
/// to follow players trying to get away", with no swim stamina — there is no pool here at all, a scav swims for as
/// long as it likes.
///
/// A water probe (<see cref="WaterProbe.TryGetSurfaceZ"/>, 2 Hz dry / ~7 Hz wet, staggered) reads the surface over the
/// body. Water deeper than <see cref="SwimEnterDepthMeters"/> over the ground lifts the body off the nav agent: it
/// floats with its feet <see cref="SwimFloatDepthMeters"/> under the surface (head and shoulders out, riding the waves)
/// and steers straight at the goal the brain gives it (<see cref="SetSwimGoal"/>) — open water needs no path. With
/// <c>dive</c> set and the goal within <see cref="SwimDiveStartMeters"/> on the flat, it goes down to the goal's
/// height (never under the bed). Coming out, the feet meet the bed where it rises above the float line and the body
/// wades on, still steered directly, until the water is only <see cref="SwimExitDepthMeters"/> deep — the nav mesh
/// has holes under water (probed 2026-12-01: a scav handed back to its agent waist-deep stood there for good) —
/// and only then does the nav agent take the body back. <see cref="SwimPose"/> is on while the feet are off the bed.
/// </summary>
public sealed partial class EntityLocomotion
{
	/// <summary>Water this deep over the ground floats the body (chest-deep).</summary>
	const float SwimEnterDepthMeters = 1.3f;
	/// <summary>The water keeps the body (wading on the bed, steered directly) until it is this shallow; then the nav agent drives again.</summary>
	const float SwimExitDepthMeters = 0.25f;
	/// <summary>Feet this far off the bed = afloat (swim pose on), and back on it (pose off), engine units.</summary>
	const float AfloatOnUnits = 10f, AfloatOffUnits = 3f;
	/// <summary>Feet this far under the surface while floating: head and shoulders out.</summary>
	const float SwimFloatDepthMeters = 1.35f;
	/// <summary>Surface speed hunting / fleeing, and at ease (heading back to shore, searching), m/s. Run speed on land is 5.5.</summary>
	const float SwimFastMetersPerSecond = 3.5f, SwimCalmMetersPerSecond = 2f;
	/// <summary>Dive and rise speed, m/s.</summary>
	const float SwimVerticalMetersPerSecond = 2.5f;
	/// <summary>It stays on top until the goal is this close on the flat, then goes under for it.</summary>
	const float SwimDiveStartMeters = 6f;
	/// <summary>How fast the swim velocity follows the wish (m/s²).</summary>
	const float SwimAccelMeters = 8f;
	const float WaterProbeDrySeconds = 0.5f, WaterProbeWetSeconds = 0.15f;

	/// <summary>The brain turns this on for bodies that swim (scavs). Off: water is ignored, the body walks the bed.</summary>
	public bool CanSwim { get; set; }

	/// <summary>Feet this far under the surface while floating, metres (scavs: head and shoulders out). Animals that swim set
	/// their own from animal_behaviors.json (otter 2026-12-24: <c>swimFloatDepthMeters</c>, back at the surface).</summary>
	public float SwimFloatDepth { get; set; } = SwimFloatDepthMeters;

	/// <summary>Water this deep over the ground floats the body, metres (scavs chest-deep; an otter floats far sooner).</summary>
	public float SwimEnterDepth { get; set; } = SwimEnterDepthMeters;

	/// <summary>Host: in the water (floating, diving, or wading out on the bed) — the nav agent does not drive, <see cref="SetSwimGoal"/> does.</summary>
	public bool IsSwimming { get; private set; }

	/// <summary>Host → everyone: play the swim pose (proxies only get the transform).</summary>
	[Sync( SyncFlags.FromHost )] public bool SwimPose { get; set; }

	/// <summary>Water over the ground under the body at the last probe (engine units); 0 or less = dry.</summary>
	public float WaterDepthUnits { get; private set; }

	/// <summary>Where the feet last stood out of the water — the way back to shore.</summary>
	public Vector3 LastDryPosition { get; private set; }
	public bool HasLastDryPosition { get; private set; }

	/// <summary>Swimming with the head under.</summary>
	public bool IsSubmerged => IsSwimming
		&& _swimSurfaceZ - GameObject.WorldPosition.z > TerrainWorldUnits.MetersToEngine( SwimFloatDepth + 0.4f );

	float _nextWaterProbeAt;
	float _swimSurfaceZ;
	float _swimSurfaceTargetZ;
	float _swimBedZ;
	Vector3 _swimVelocity;
	Vector3 _swimGoal;
	bool _hasSwimGoal;
	bool _swimFast;
	bool _swimDive;
	float _swimStopWithin;

	/// <summary>
	/// Brain, every frame it wants movement while <see cref="IsSwimming"/>: swim at <paramref name="goal"/>, stopping
	/// <paramref name="stopWithin"/> short on the flat. <paramref name="dive"/> lets it go under for a goal below the surface.
	/// </summary>
	public void SetSwimGoal( Vector3 goal, bool fast, float stopWithin, bool dive )
	{
		_swimGoal = goal;
		_hasSwimGoal = true;
		_swimFast = fast;
		_swimStopWithin = Math.Max( 0f, stopWithin );
		_swimDive = dive;
	}

	/// <summary>
	/// Swimming and level with <paramref name="target"/> (within <paramref name="toleranceUnits"/>), or as close to its
	/// height as the water allows (a target above the float line or under the bed). Mark 2026-12-01: a scav floating
	/// above a diver swung left / right over their head — it lines up before it swings.
	/// </summary>
	public bool IsAtSwimHeightOf( Vector3 target, float toleranceUnits )
	{
		var floatZ = _swimSurfaceZ - TerrainWorldUnits.MetersToEngine( SwimFloatDepth );
		var reachable = Math.Max( Math.Min( target.z, floatZ ), _swimBedZ );
		return MathF.Abs( GameObject.WorldPosition.z - reachable ) <= toleranceUnits;
	}

	/// <summary>Tread water where it is.</summary>
	public void ClearSwimGoal() => _hasSwimGoal = false;

	/// <summary>Host, each frame: read the water over the body now and then, and start / end the swim on it.</summary>
	void TickWaterSense()
	{
		if ( !CanSwim )
			return;

		var now = Time.Now;
		if ( now < _nextWaterProbeAt )
			return;

		var wet = IsSwimming || WaterDepthUnits > 0f;
		_nextWaterProbeAt = now + (wet ? WaterProbeWetSeconds : WaterProbeDrySeconds) * (0.8f + 0.4f * Random.Shared.Float());

		var pos = GameObject.WorldPosition;
		if ( !WaterProbe.TryGetSurfaceZ( Scene, pos + Vector3.Up * 40f, out var surfaceZ ) )
		{
			WaterDepthUnits = 0f;
			if ( IsSwimming )
				EndSwim();
			else if ( !_isFalling )
				NoteDryPosition( pos );
			return;
		}

		_swimSurfaceTargetZ = surfaceZ;

		if ( !IsSwimming )
		{
			// Walking: the feet are on the ground, so the water over the feet is the depth (a dock above the water reads dry).
			WaterDepthUnits = surfaceZ - pos.z;
			if ( _isFalling )
				return;

			if ( WaterDepthUnits <= 0f )
			{
				NoteDryPosition( pos );
				return;
			}

			if ( WaterDepthUnits >= TerrainWorldUnits.MetersToEngine( SwimEnterDepth ) && !IsSnared )
				BeginSwim( surfaceZ, pos.z );
			return;
		}

		_swimBedZ = SampleSwimBedZ( pos );
		WaterDepthUnits = surfaceZ - _swimBedZ;
		if ( WaterDepthUnits <= TerrainWorldUnits.MetersToEngine( SwimExitDepthMeters ) )
			EndSwim();
	}

	void NoteDryPosition( Vector3 pos )
	{
		LastDryPosition = pos;
		HasLastDryPosition = true;
	}

	/// <summary>The bed under a swimmer: the meshed terrain height, else (test scenes) a trace straight down.</summary>
	float SampleSwimBedZ( Vector3 pos )
	{
		if ( TrySampleTerrainGroundZ( pos, out var groundZ ) )
			return groundZ;

		var trace = TraceGround( pos + Vector3.Up * StepProbeLift, pos - Vector3.Up * 4000f );
		return trace.Hit && !trace.StartedSolid ? trace.HitPosition.z : pos.z - 4000f;
	}

	void BeginSwim( float surfaceZ, float bedZ )
	{
		IsSwimming = true;
		_swimSurfaceZ = surfaceZ;
		_swimBedZ = bedZ;
		_hasSwimGoal = false;
		_coasting = false;
		_coastResumeIssued = false;

		// Carry the walking speed into the water instead of stopping dead at the drop.
		_swimVelocity = Time.NowDouble - _lastWishAt < 0.3
			? _lastWishDir * Math.Min( _lastWishSpeed, TerrainWorldUnits.MetersToEngine( SwimFastMetersPerSecond ) )
			: Vector3.Zero;

		Agent ??= Components.Get<NavMeshAgent>();
		if ( Agent is not null && Agent.IsValid() )
		{
			Agent.Stop();
			Agent.UpdatePosition = false;
		}

		_agentAttached = false;
	}

	void EndSwim()
	{
		IsSwimming = false;
		SwimPose = false;
		_hasSwimGoal = false;
		_swimVelocity = Vector3.Zero;

		var pos = GameObject.WorldPosition;
		_smoothedGroundZ = pos.z;
		_hasSmoothedGroundZ = true;
		_clipFromPosition = pos;
		_lastPosition = pos;

		// Back on its feet: seat the agent where the body is and let it drive again (as after a fall).
		Agent ??= Components.Get<NavMeshAgent>();
		if ( Agent is not null && Agent.IsValid() )
		{
			Agent.SetAgentPosition( pos );
			if ( Scene.IsValid() )
				EntityNavMeshUtility.EnsureAgentOnNavMesh( Scene, Agent, pos );
			Agent.UpdatePosition = true;
		}

		Components.Get<EntityBrain>()?.RequestImmediateRepath();
	}

	/// <summary>Host, each frame while swimming: steer at the goal, hold the float / dive height, clip against solids.</summary>
	void TickSwimMove()
	{
		// Brain code that hands the body to the agent (bake complete, manual chase end) must not move a swimmer.
		if ( Agent is not null && Agent.IsValid() && Agent.UpdatePosition )
			Agent.UpdatePosition = false;
		_agentAttached = false;

		var dt = Math.Max( Time.Delta, 1e-4f );
		var pos = GameObject.WorldPosition;
		var locked = IsSnared || Components.Get<EntityCombat>() is { IsMovementLocked: true };

		// Follow the probed surface smoothly (waves bob the body; the probe itself is a few times a second).
		_swimSurfaceZ += (_swimSurfaceTargetZ - _swimSurfaceZ) * (1f - MathF.Exp( -6f * dt ));
		if ( TrySampleTerrainGroundZ( pos, out var bedZ ) )
			_swimBedZ = bedZ;

		var wish = Vector3.Zero;
		var flatToGoal = float.MaxValue;
		if ( _hasSwimGoal )
		{
			var to = (_swimGoal - pos).WithZ( 0f );
			flatToGoal = to.Length;
			if ( !locked && flatToGoal > Math.Max( 1f, _swimStopWithin ) )
				wish = to / flatToGoal * TerrainWorldUnits.MetersToEngine( _swimFast ? SwimFastMetersPerSecond : SwimCalmMetersPerSecond );
		}

		var maxDelta = TerrainWorldUnits.MetersToEngine( SwimAccelMeters ) * dt;
		var dv = wish - _swimVelocity;
		_swimVelocity = dv.Length <= maxDelta ? wish : _swimVelocity + dv.Normal * maxDelta;

		var next = pos + _swimVelocity * dt;

		// On top by default; under for a goal below the surface once it is close. Never under the bed.
		var floatZ = _swimSurfaceZ - TerrainWorldUnits.MetersToEngine( SwimFloatDepth );
		var wantZ = floatZ;
		if ( _hasSwimGoal && _swimDive && flatToGoal <= TerrainWorldUnits.MetersToEngine( SwimDiveStartMeters ) )
			wantZ = Math.Min( floatZ, _swimGoal.z );
		wantZ = Math.Max( wantZ, _swimBedZ );
		var maxRise = TerrainWorldUnits.MetersToEngine( SwimVerticalMetersPerSecond ) * dt;
		// The height is followed through a swing too (only the flat movement is planted), so the blade stays level with them.
		next.z = IsSnared ? pos.z : pos.z + Math.Clamp( wantZ - pos.z, -maxRise, maxRise );
		next.z = Math.Max( next.z, _swimBedZ );

		GameObject.WorldPosition = next;
		ClipMovementAgainstSolids();
		_clipFromPosition = GameObject.WorldPosition;

		// Swim pose while the feet are off the bed; wading on it is a walk.
		var offBed = GameObject.WorldPosition.z - _swimBedZ;
		if ( !SwimPose && offBed > AfloatOnUnits )
			SwimPose = true;
		else if ( SwimPose && offBed < AfloatOffUnits )
			SwimPose = false;

		// Facing: the combat cycle owns yaw while it fights; otherwise the way it swims, else what it looks at.
		if ( _combatStrafe || locked )
			return;

		if ( wish.LengthSquared > 1f )
			SmoothFaceBodyToward( wish.Normal, TurnDegreesPerSecond );
		else if ( _lookTarget.IsValid() )
		{
			var toLook = (_lookTarget.WorldPosition - pos).WithZ( 0f );
			if ( toLook.LengthSquared > 1f )
				SmoothFaceBodyToward( toLook.Normal, TurnDegreesPerSecond );
		}
	}
}
