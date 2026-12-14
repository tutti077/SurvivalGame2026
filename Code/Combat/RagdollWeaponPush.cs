using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The Downward Strike's "the weapon keeps pushing the limp body" (Mark 2026-12-02, T-029: "the special's contact makes them
/// go limp but the sword pushes on their player model where the sword actually is ... as the club continues downward it
/// should kinda push them into the ground"). One per ragdoll owner: <see cref="EntityRagdoll"/> on the host for AI bodies,
/// <see cref="PlayerAnimation"/> on the victim's owning machine for player bodies (that machine simulates the bones).
/// <para>
/// Armed when the slam lands, it replays the striker's designed blade path (<see cref="MeleeAttackPath.EvaluateWorldBlade"/>,
/// never a weapon collider) over the swoop. The standing body is a vertical capsule; the moment the blade segment reaches it
/// the owner goes limp with the blade's motion. From then on every bone near the blade moves with it and is pressed into the
/// ground until the blade has rested a moment at the bottom. The damage is not here: it is the host's phased attack.
/// </para>
/// </summary>
public sealed class RagdollWeaponPush
{
	/// <summary>Bones within this of the blade segment are pushed (pawn meters).</summary>
	const float PushReachMeters = 0.45f;
	/// <summary>The press into the ground on every pushed bone (pawn m/s), on top of the blade's own motion.</summary>
	const float PushDownMetersPerSecond = 3f;
	/// <summary>The blade rests at the bottom of its path this long after the swoop, still pressing.</summary>
	public const float HoldSeconds = 0.3f;
	/// <summary>The victim's standing body is a vertical capsule of this radius for "the blade reached it" (pawn meters).</summary>
	const float ContactRadiusMeters = 0.35f;

	PlayerCombat _striker;
	byte _attackType;
	double _startAt;
	float _swoopSeconds;
	Vector3 _prevTip;
	bool _hasPrev;

	public bool IsArmed => _striker is not null;

	/// <summary>Swoop plus hold: how long an armed push can still run.</summary>
	public float TotalSeconds => _swoopSeconds + HoldSeconds;

	public void Arm( PlayerCombat striker, byte attackType, double now )
	{
		_striker = striker;
		_attackType = attackType;
		_startAt = now;
		// A staggered striker's release runs slower by its swing's tempo (PlayerCombat.Stagger.cs).
		_swoopSeconds = MeleeAttackPath.GetActiveDurationSeconds( striker ) * Math.Max( 1f, striker.SwingWindupScale );
		_hasPrev = false;
	}

	public void Clear() => _striker = null;

	/// <summary>
	/// One physics step. While the body stands (<paramref name="isDown"/> false) it waits for the blade to reach the capsule
	/// standing on <paramref name="feet"/>, then calls <paramref name="knockDown"/> (blade velocity, contact point) - which
	/// returns whether the body is now limp. Once limp, pushes <paramref name="physics"/>' bones near the blade. Clears itself
	/// when the blade has rested, or when the body could not go limp.
	/// </summary>
	public void Tick( double now, float fixedDelta, ModelPhysics physics, bool isDown, Vector3 feet,
		Func<Vector3, Vector3, bool> knockDown )
	{
		var striker = _striker;
		if ( striker is null || !striker.IsValid() || !striker.GameObject.IsValid() )
		{
			_striker = null;
			return;
		}

		var upm = striker.GetPawnUnitsPerMeter();
		var down = Vector3.Down * (PushDownMetersPerSecond * upm);
		var elapsed = (float)(now - _startAt);
		var swoop = Math.Max( 0.05f, _swoopSeconds );
		if ( elapsed > swoop + HoldSeconds )
		{
			// The blade never met the capsule (it stood just off the path): the slam still drops it.
			if ( !isDown )
				knockDown( down, feet );
			_striker = null;
			return;
		}

		var progress = Math.Clamp( elapsed / swoop, 0f, 1f );
		MeleeAttackPath.EvaluateWorldBlade( striker.GameObject, striker, _attackType, progress, out var tip, out var heel );
		var dt = Math.Max( fixedDelta, 1e-3f );
		var bladeVelocity = _hasPrev ? (tip - _prevTip) / dt : Vector3.Zero;
		_prevTip = tip;
		_hasPrev = true;

		if ( !isDown )
		{
			// "The special's contact makes them go limp": the blade segment against the standing body's capsule.
			var head = feet + Vector3.Up * (1.8f * upm);
			if ( SegmentSegmentDistance( heel, tip, feet, head, out var onBlade ) > ContactRadiusMeters * upm && progress < 1f )
				return;

			if ( !knockDown( bladeVelocity + down, onBlade ) )
			{
				_striker = null;
				return;
			}
		}

		if ( physics is null || !physics.IsValid() )
			return;

		// The weapon keeps going: bones within reach of the blade take its motion, and are pressed down.
		var reach = PushReachMeters * upm;
		var want = bladeVelocity + down;
		var dir = want.Normal;
		var target = want.Length;
		foreach ( var body in physics.Bodies )
		{
			var rb = body.Component;
			if ( rb is null || !rb.IsValid() )
				continue;
			var p = rb.WorldPosition;
			if ( (p - ClosestOnSegment( heel, tip, p )).Length > reach )
				continue;

			// Only ever add along the push: a bone already moving faster that way keeps its speed.
			var v = rb.Velocity;
			var along = Vector3.Dot( v, dir );
			if ( along < target )
				rb.Velocity = v + dir * (target - along);
		}
	}

	/// <summary>
	/// Every limp bone takes <paramref name="velocity"/> (engine units): full speed at <paramref name="point"/>, 60 % a body
	/// length away, so the hit folds the body round it.
	/// </summary>
	public static void AddImpactVelocity( ModelPhysics physics, Vector3 velocity, Vector3 point )
	{
		if ( physics is null || !physics.IsValid() || velocity.LengthSquared < 1f )
			return;

		var bodyLength = TerrainWorldUnits.MetersToEngine( 1.8f );
		foreach ( var body in physics.Bodies )
		{
			var rb = body.Component;
			if ( rb is null || !rb.IsValid() )
				continue;
			var d = (rb.WorldPosition - point).Length / bodyLength;
			rb.Velocity += velocity * Math.Clamp( 1f - 0.4f * d, 0.6f, 1f );
		}
	}

	/// <summary>The bones take the renderer's current pose and motion, then simulate (<see cref="ModelPhysics.IgnoreRoot"/>: the
	/// GameObject it sits on is not dragged by the pelvis).</summary>
	public static void BeginPhysics( ModelPhysics physics )
	{
		var renderer = physics.Renderer;
		if ( renderer is not null && renderer.IsValid() )
			physics.CopyBonesFrom( renderer, true );
		physics.IgnoreRoot = true;
		physics.MotionEnabled = true;
		physics.Enabled = true;
	}

	/// <summary>Bones back to the animation: the physics off, and the renderer's bone overrides dropped.</summary>
	public static void EndPhysics( ModelPhysics physics )
	{
		if ( physics is null || !physics.IsValid() )
			return;
		physics.Enabled = false;
		physics.Renderer?.SceneModel?.ClearBoneOverrides();
	}

	static Vector3 ClosestOnSegment( Vector3 a, Vector3 b, Vector3 p )
	{
		var ab = b - a;
		var len2 = ab.LengthSquared;
		if ( len2 < 1e-6f )
			return a;
		var t = Math.Clamp( Vector3.Dot( p - a, ab ) / len2, 0f, 1f );
		return a + ab * t;
	}

	/// <summary>Distance between segments a0-a1 and b0-b1 (sampled along a: the blade is short), and the point on a.</summary>
	static float SegmentSegmentDistance( Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1, out Vector3 onA )
	{
		var best = float.MaxValue;
		onA = a1;
		for ( var i = 0; i <= 8; i++ )
		{
			var p = Vector3.Lerp( a0, a1, i / 8f );
			var d = (p - ClosestOnSegment( b0, b1, p )).Length;
			if ( d < best )
			{
				best = d;
				onA = p;
			}
		}

		return best;
	}
}
