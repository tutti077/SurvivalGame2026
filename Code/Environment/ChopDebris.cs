using Sandbox;

namespace Survival;

/// <summary>
/// A burst tree piece or rock debris in flight: cosmetic, local to every peer, never networked or saved.
/// <see cref="ChopableTree"/> (crown pieces) and <see cref="MineableRock"/> (rock pieces, stone bits, hit chips) set it up;
/// the launch waits for the physics body (it exists only after the first fixed step), then the piece goes once
/// <see cref="LifetimeSeconds"/> has passed - <see cref="OnExpired"/> gets where it ended up (the host drops a rock's
/// stone there). Going is <see cref="LocalObjectPool.ReturnOrDestroy"/>: the rock's pieces come from the pool
/// (<c>rock_debris</c>) and are parked for the next burst, a tree's crown pieces (its own children) are destroyed.
/// The clock starts on the first fixed step, not in OnStart, because a pooled piece is reused and OnStart runs once.
/// </summary>
[Title( "Chop Debris" )]
public sealed class ChopDebris : Component
{
	public Vector3 Velocity { get; set; }
	public Vector3 AngularVelocity { get; set; }
	public float LifetimeSeconds { get; set; } = 2.5f;
	public System.Action<Vector3> OnExpired { get; set; }

	bool _launched;
	bool _armed;
	TimeUntil _expires;

	/// <summary>Pool reset (<see cref="LocalObjectPool"/>): forget the last flight so the next one starts clean.</summary>
	public void ResetForPool()
	{
		Velocity = Vector3.Zero;
		AngularVelocity = Vector3.Zero;
		OnExpired = null;
		_launched = false;
		_armed = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !_armed )
		{
			_expires = LifetimeSeconds;
			_armed = true;
		}

		if ( !_launched )
		{
			var body = Components.Get<Rigidbody>();
			if ( body is null || body.PhysicsBody is null )
				return;

			body.MotionEnabled = true;
			body.Sleeping = false;
			body.Velocity = Velocity;
			body.AngularVelocity = AngularVelocity;
			_launched = true;
		}

		if ( !_expires )
			return;
		var expired = OnExpired;
		OnExpired = null;
		expired?.Invoke( WorldPosition );
		LocalObjectPool.ReturnOrDestroy( GameObject );
	}
}
