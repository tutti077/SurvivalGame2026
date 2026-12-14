using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The felled crown of a type 2 tree while it is one body: tipped at the top once its physics
/// body exists, then watched until it has leaned past <see cref="SplitTiltDegrees"/> and touched
/// something — that is the landing, and <see cref="OnLanded"/> fires once. Cosmetic and local;
/// <see cref="ChopableTree"/> creates it on the detached crown and splits the crown in the callback.
/// </summary>
[Title( "Chop Falling Crown" )]
public sealed class ChopFallingCrown : Component, Component.ICollisionListener
{
	/// <summary>Flat direction the crown is pushed toward (away from the chopper).</summary>
	public Vector3 PushDirection { get; set; } = Vector3.Forward;

	/// <summary>Speed given to the push point, in engine units per second; gravity does the rest.</summary>
	public float PushSpeedUnits { get; set; }

	/// <summary>Where the push lands, in engine units above the crown's origin.</summary>
	public float PushHeightUnits { get; set; }

	/// <summary>Lean past this (from vertical) before a touch counts as landing.</summary>
	public float SplitTiltDegrees { get; set; } = 60f;

	/// <summary>Landing is forced after this long, so a crown wedged on something still splits.</summary>
	public float MaxFallSeconds { get; set; } = 8f;

	public Action<ChopFallingCrown> OnLanded { get; set; }

	/// <summary>Host: damage dealt to a creature or player the falling crown hits at <see cref="CrushMinSpeedUnits"/> or faster (it
	/// also ragdolls it, <see cref="EntityRagdoll.HostHeavyImpact"/>). 0 = the crown hurts nobody.</summary>
	public float CrushDamage { get; set; }

	public float CrushMinSpeedUnits { get; set; }

	/// <summary>Who felled it (kill credit for a crushed entity).</summary>
	public Component Feller { get; set; }

	bool _launched;
	bool _landed;
	bool _touched;
	TimeUntil _deadline;

	Rigidbody Body => Components.Get<Rigidbody>();

	bool IsLeaning => WorldRotation.Up.z < MathF.Cos( SplitTiltDegrees.DegreeToRadian() );

	protected override void OnStart()
	{
		base.OnStart();
		_deadline = MaxFallSeconds;
	}

	protected override void OnFixedUpdate()
	{
		if ( _landed )
			return;

		var body = Body;
		if ( body is null || body.PhysicsBody is null )
			return;

		if ( !_launched )
		{
			_launched = true;
			body.MotionEnabled = true;
			body.Sleeping = false;
			var point = WorldPosition + Vector3.Up * PushHeightUnits;
			body.ApplyImpulseAt( point, PushDirection.WithZ( 0f ).Normal * body.Mass * PushSpeedUnits );
			return;
		}

		HostTickCrush( body );

		// Leaning over and in contact, or leaning over and come to rest, or out of time.
		if ( (IsLeaning && (_touched || body.Velocity.Length < 2f)) || _deadline )
			Land();

		_touched = false;
	}

	public void OnCollisionStart( Collision collision ) => _touched = true;

	BBox _crushBounds;
	bool _crushBoundsCached;

	/// <summary>Host only (the crown falls on every peer): an AI entity the falling crown sweeps through fast is crushed
	/// (T-029, <see cref="EntityRagdoll.SweepCreatures"/>).</summary>
	void HostTickCrush( Rigidbody body )
	{
		if ( CrushDamage <= 0f || (Networking.IsActive && !Networking.IsHost) )
			return;
		if ( body.Velocity.Length + body.AngularVelocity.Length * 100f < CrushMinSpeedUnits )
			return;

		if ( !_crushBoundsCached )
		{
			_crushBoundsCached = true;
			_crushBounds = GameObject.GetLocalBounds();
		}

		var attacker = Feller is { IsValid: true } ? Feller : this;
		EntityRagdoll.SweepCreatures( GameObject, _crushBounds, 10f, p => body.GetVelocityAtPoint( p ), CrushMinSpeedUnits,
			( victim, v, point ) => EntityRagdoll.HostHeavyImpact( victim, attacker, CrushDamage, v, point, "tree_crush" ) );
	}

	public void OnCollisionUpdate( Collision collision ) => _touched = true;

	public void OnCollisionStop( CollisionStop _ ) { }

	void Land()
	{
		if ( _landed )
			return;

		_landed = true;
		OnLanded?.Invoke( this );
	}
}
