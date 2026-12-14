using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Running AI entities over (Mark 2026-12-02, T-029: "Only big hits can make them rag doll. Hit by vehicle ..."). While
/// the chassis moves at <see cref="RamMinSpeedMeters"/> or faster, the simulating machine checks once per physics step
/// which scav / boss / animal / player its box (grown by the step's travel) overlaps; the host deals the damage and ragdolls the
/// body (<see cref="EntityRagdoll.HostHeavyImpact"/>, one hit per victim per second). Collision events cannot do this: a
/// standing entity's capsule is on a kinematic body and the chassis drives through it without a contact.
/// Players are rammed too (PlayerAnimation.Ragdoll.cs); the pawns riding this vehicle share its root and never are.
/// </summary>
public sealed partial class Vehicle
{
	[Property, Group( "Ram" ), Title( "Ram Min Speed (m/s)" ), Range( 0f, 40f )]
	public float RamMinSpeedMeters { get; set; } = 8f;

	[Property, Group( "Ram" ), Title( "Ram Damage At Min Speed" ), Range( 0f, 200f )]
	public float RamBaseDamage { get; set; } = 10f;

	[Property, Group( "Ram" ), Title( "Ram Damage Per m/s Over" ), Range( 0f, 50f )]
	public float RamDamagePerMeterPerSecond { get; set; } = 6f;

	/// <summary>Host: a client's ram report may claim at most the synced speed plus this (m/s), within this reach (m).</summary>
	const float RamReportSpeedSlackMeters = 4f;
	const float RamReportReachMeters = 6f;
	/// <summary>The chassis box is grown by this (m) so a body brushed by the bumper counts.</summary>
	const float RamPadMeters = 0.3f;

	BBox _ramLocalBounds;
	bool _ramBoundsCached;

	/// <summary>Simulating machine, every physics step: at ram speed, look for creatures in the chassis' path.</summary>
	void TickRamSweep( float dt )
	{
		if ( IsPreviewGhost || _body is null || !_body.IsValid() )
			return;

		var velocity = _body.Velocity;
		var minUnits = TerrainWorldUnits.MetersToEngine( RamMinSpeedMeters );
		if ( velocity.Length < minUnits )
			return;

		if ( !_ramBoundsCached )
		{
			_ramBoundsCached = true;
			_ramLocalBounds = GameObject.GetLocalBounds();
		}

		var pad = TerrainWorldUnits.MetersToEngine( RamPadMeters ) + velocity.Length * dt;
		EntityRagdoll.SweepCreatures( GameObject, _ramLocalBounds, pad, _ => velocity, minUnits, ( victim, v, point ) =>
		{
			if ( HasHostAuthority )
				HostRam( victim, v, point );
			else
				RpcHostRam( victim.Id, v, point );
		} );
	}

	[Rpc.Host]
	void RpcHostRam( Guid victimId, Vector3 velocity, Vector3 point )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		// Only the machine driving this vehicle reports its rams.
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		var victim = Scene.Directory.FindByGuid( victimId );
		if ( victim is null || !victim.IsValid() )
			return;

		if ( (victim.WorldPosition - WorldPosition).Length > TerrainWorldUnits.MetersToEngine( RamReportReachMeters ) )
			return;

		var claimed = TerrainWorldUnits.EngineToMeters( velocity.Length );
		var allowed = MathF.Abs( SyncedSpeedMetersPerSecond ) + RamReportSpeedSlackMeters;
		if ( claimed > allowed )
			velocity = velocity.Normal * TerrainWorldUnits.MetersToEngine( allowed );

		HostRam( victim, velocity, point );
	}

	void HostRam( GameObject victim, Vector3 velocity, Vector3 point )
	{
		var speed = TerrainWorldUnits.EngineToMeters( velocity.Length );
		if ( speed < RamMinSpeedMeters )
			return;

		var damage = RamBaseDamage + (speed - RamMinSpeedMeters) * RamDamagePerMeterPerSecond;
		// Kill credit goes to the driver.
		Component attacker = GetOccupant( 0 )?.Components.Get<PlayerCombat>();
		EntityRagdoll.HostHeavyImpact( victim, attacker ?? this, damage, velocity, point, "vehicle_ram" );
	}
}
