using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Walking into a limp body pushes it about (Mark 2026-12-29, Playtest notes: "Make it so when theyre in ragdoll i can kinda
/// walk into them and push them around, right now they like block where i can walk").
/// <para>
/// Two halves. <b>Pass through</b>: while a body lies limp its ragdoll bones carry the <see cref="Tag"/> tag, and
/// ProjectSettings/Collision.config ignores <c>player</c> against it, so no pawn's controller stops on a bone (on a
/// client the bones are a streamed copy, keyframed, so they stood like a wall). <b>Push</b>: the machine that simulates the
/// bones (<see cref="Tick"/>, one instance per ragdoll owner) moves every bone a walking pawn's body reaches along with that
/// pawn, and a little out to its side, so the body slides and folds out of the way at about the pawn's pace. The pawn's own
/// body (a knocked-down player) is never pushed by itself. Owners: <see cref="EntityRagdoll"/> on the host (ferals, robots,
/// the boss, knocked down or dead), <see cref="PlayerAnimation"/> on a knocked-down player's owner, and
/// <see cref="PlayerCorpse"/> on every peer (each simulates its own copy; it already passes through pawns, <c>worlddrop</c>).
/// </para>
/// </summary>
public sealed class RagdollWalkPush
{
	public const string Tag = "ragdoll";

	/// <summary>Only pawns this close to the body's centre are looked at (meters).</summary>
	const float NearMeters = 2.5f;
	/// <summary>A bone this far out from the pawn's body radius is still reached (meters): a bone's own shape has some size.</summary>
	const float ReachMeters = 0.18f;
	/// <summary>A pawn slower than this does not push (m/s): standing on or next to a body leaves it alone.</summary>
	const float MinPawnSpeedMetersPerSecond = 0.35f;
	/// <summary>The bones go this much faster than the pawn, so the body clears its path instead of riding against it.</summary>
	const float PushOverPawnSpeed = 1.15f;
	const float MaxPushMetersPerSecond = 5f;
	/// <summary>Share of the push that goes out from the pawn's side rather than straight ahead (the body folds aside).</summary>
	const float AsideShare = 0.45f;
	/// <summary>A little lift so a bone slides over the ground instead of digging in.</summary>
	const float LiftShare = 0.12f;

	readonly Dictionary<PlayerMovement, Vector3> _lastFeet = new();

	/// <summary>Every peer that shows the limp body: the bones take (or drop) <see cref="Tag"/>.</summary>
	public static void SetTagged( ModelPhysics physics, bool on )
	{
		if ( physics is null || !physics.IsValid() )
			return;

		Apply( physics.GameObject, on );
		foreach ( var body in physics.Bodies )
		{
			var rb = body.Component;
			if ( rb is not null && rb.IsValid() && rb.GameObject.IsValid() )
				Apply( rb.GameObject, on );
		}
	}

	/// <summary>
	/// The engine makes the bones a frame or so after the physics is switched on: call this while the body lies limp, and
	/// it tags bones that have appeared since (<paramref name="taggedCount"/>: how many were there last time; cheap when
	/// nothing changed).
	/// </summary>
	public static void EnsureTagged( ModelPhysics physics, ref int taggedCount )
	{
		if ( physics is null || !physics.IsValid() || !physics.Enabled )
			return;

		var count = 0;
		foreach ( var _ in physics.Bodies )
			count++;
		if ( count == taggedCount )
			return;

		taggedCount = count;
		SetTagged( physics, true );
	}

	static void Apply( GameObject go, bool on )
	{
		if ( on )
			go.Tags.Add( Tag );
		else
			go.Tags.Remove( Tag );
	}

	/// <summary>Forget the pawns' last positions (the body stood up, or was handed over).</summary>
	public void Clear() => _lastFeet.Clear();

	/// <summary>
	/// One physics step on the machine that simulates <paramref name="physics"/>: every bone a walking pawn's body reaches
	/// takes that pawn's motion. <paramref name="dt"/> is the step (the pawns' speed comes from where they stood last step).
	/// </summary>
	public void Tick( ModelPhysics physics, float dt )
	{
		if ( physics is null || !physics.IsValid() || !physics.Enabled || dt <= 1e-5f )
			return;

		var scene = physics.Scene;
		if ( scene is null || !scene.IsValid() )
			return;

		var self = physics.GameObject.Root;
		var centre = physics.MassCenter;
		var seen = 0;
		foreach ( var pawn in scene.GetAllComponents<PlayerMovement>() )
		{
			if ( pawn is null || !pawn.IsValid() || pawn.GameObject.Root == self )
				continue;

			var feet = pawn.WorldPosition;
			var had = _lastFeet.TryGetValue( pawn, out var last );
			_lastFeet[pawn] = feet;
			seen++;
			if ( !had )
				continue;

			var controller = pawn.Components.Get<PlayerController>();
			var height = controller is not null && controller.IsValid() ? controller.BodyHeight : 72f;
			var radius = controller is not null && controller.IsValid() ? controller.BodyRadius : 16f;
			var upm = Math.Max( 1f, height ) / 1.8f;   // pawn distances: BodyHeight 72 ≈ 1.8 m (CLAUDE.md meters table)

			if ( (centre - feet).WithZ( 0f ).Length > NearMeters * upm )
				continue;

			var step = (feet - last).WithZ( 0f );
			if ( step.Length > 3f * upm )
				continue;   // a teleport, not a walk
			var speed = step.Length / dt / upm;
			if ( speed < MinPawnSpeedMetersPerSecond )
				continue;

			PushBones( physics, feet, step.Normal, speed, height, radius, upm );
		}

		// Pawns that left the scene: forget them now and then.
		if ( _lastFeet.Count > seen + 8 )
			_lastFeet.Clear();
	}

	static void PushBones( ModelPhysics physics, Vector3 feet, Vector3 heading, float pawnSpeed, float height, float radius, float upm )
	{
		var reach = radius + ReachMeters * upm;
		var target = Math.Min( pawnSpeed * PushOverPawnSpeed, MaxPushMetersPerSecond ) * upm;
		foreach ( var body in physics.Bodies )
		{
			var rb = body.Component;
			if ( rb is null || !rb.IsValid() || !rb.MotionEnabled )
				continue;

			var offset = rb.WorldPosition - feet;
			if ( offset.z < -0.2f * upm || offset.z > height + 0.1f * upm )
				continue;

			var flat = offset.WithZ( 0f );
			var dist = flat.Length;
			if ( dist > reach )
				continue;

			// Only what is in front of (or beside) the walk: a pawn walking away from a body never drags it.
			var ahead = Vector3.Dot( flat, heading );
			if ( ahead < -0.5f * radius )
				continue;

			var aside = dist > 1e-3f ? (flat - heading * ahead).WithZ( 0f ) : Vector3.Zero;
			aside = aside.LengthSquared > 1e-6f ? aside.Normal : Vector3.Zero;
			var dir = (heading + aside * AsideShare + Vector3.Up * LiftShare).Normal;

			// Only ever add along the push: a bone already moving faster that way keeps its speed.
			var v = rb.Velocity;
			var along = Vector3.Dot( v, dir );
			if ( along < target )
				rb.Velocity = v + dir * (target - along);
			if ( rb.Sleeping )
				rb.Sleeping = false;
		}
	}
}
