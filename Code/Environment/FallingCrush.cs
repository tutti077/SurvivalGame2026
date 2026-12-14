using System;
using Sandbox;

namespace Survival;

/// <summary>
/// A heavy physics object that crushes AI entities it falls or rolls through (Mark 2026-12-02, T-029: "hit by really heavy
/// objects (tree falling on them)"). Authored on the felled log and log-half prefabs (<c>elm_felling.write_prefab</c>
/// writes it on every dynamic log). Host only, and only while the body is awake and fast: once per physics step it asks
/// <see cref="EntityRagdoll.SweepCreatures"/> which scav / boss / animal / player its box passes through, and each one met at
/// <see cref="MinSpeedMeters"/> or faster takes <see cref="CrushDamage"/> and is ragdolled (where it can be). A resting or
/// towed-slow log costs one velocity read per step.
/// </summary>
[Title( "Falling Crush" )]
public sealed class FallingCrush : Component
{
	[Property, Title( "Crush Damage" ), Range( 0f, 500f )] public float CrushDamage { get; set; } = 60f;

	/// <summary>The log's speed where it meets the body (a tipping log's top moves far faster than its foot).</summary>
	[Property, Title( "Min Speed (m/s)" ), Range( 0f, 20f )] public float MinSpeedMeters { get; set; } = 3f;

	Rigidbody _body;
	BBox _localBounds;
	bool _boundsCached;

	protected override void OnFixedUpdate()
	{
		if ( CrushDamage <= 0f || (GameObject.Network is { Active: true } && !Networking.IsHost) )
			return;

		_body ??= Components.Get<Rigidbody>();
		if ( _body is null || !_body.IsValid() || !_body.MotionEnabled || _body.PhysicsBody is null || _body.Sleeping )
			return;

		if ( !_boundsCached )
		{
			_boundsCached = true;
			_localBounds = GameObject.GetLocalBounds();
		}

		// Fastest point of the box: linear speed plus the spin times the half length (AngularVelocity is rad/s).
		var minUnits = TerrainWorldUnits.MetersToEngine( MinSpeedMeters );
		var reach = _localBounds.Size.Length * 0.5f * WorldScale.z;
		if ( _body.Velocity.Length + _body.AngularVelocity.Length * reach < minUnits )
			return;

		var body = _body;
		EntityRagdoll.SweepCreatures( GameObject, _localBounds, 10f, p => body.GetVelocityAtPoint( p ), minUnits,
			( victim, v, point ) => EntityRagdoll.HostHeavyImpact( victim, this, CrushDamage, v, point, "tree_crush" ) );
	}
}
