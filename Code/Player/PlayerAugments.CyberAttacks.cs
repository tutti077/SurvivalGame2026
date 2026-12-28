using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Area attacks from Mark's AugmentsList sheet (2026-12-28), host side. Each runs from <see cref="HostApplyEffect"/> after
/// the host has taken its cooldown and strata, with the owner's aim in <see cref="_hostAimOrigin"/> / <see cref="_hostAimDir"/>.
/// Numbers come from the JSON row (effectSeconds / effectRadiusMeters / rangeMeters / damage / count / statusEffect); the
/// constants here are only what a row leaves at 0.
/// <list type="bullet">
/// <item><b>Gravity Well</b> (Hand / Fingers): "Create a miniature black hole that sucks enemies and loose objects toward
/// it, dealing dmg and stun" - at the crosshair, pulsing every <see cref="GravityWellPulseSeconds"/>.</item>
/// <item><b>Lightning Storm</b> (Torso / Chest): "spawns random lightning around the player, large radius but really
/// random".</item>
/// <item><b>Arc Sweep</b> (Arm / Forearms): "Shoot a curved Horizontal blast outward, players who are hit get damaged and
/// stunned".</item>
/// <item><b>Jaw Burst</b> (Head / Jaw): "Jaw upgrade for AOE damage" - a cone of breath, fire by default
/// (<see cref="AugmentDefinition.StatusEffect"/> picks the flavour).</item>
/// <item><b>Bow Sweep</b> (Torso / Abs): "knock medium/small enemies on their ass (ragdoll) for 2 seconds once theyve come
/// too close".</item>
/// <item><b>Kinetic Blast</b> (Arm / Upper): "charges on blocked hits and once ready can trigger a wide aoe stun".</item>
/// </list>
/// </summary>
public sealed partial class PlayerAugments
{
	const float GravityWellPulseSeconds = 0.25f;
	const float GravityWellPullMetersPerSecond = 7f;
	const float LightningStrikeRadiusMeters = 1.6f;
	const float LightningMinDistanceMeters = 2f;
	const float ArcSweepHalfDegrees = 70f;
	const float JawBurstHalfDegrees = 35f;
	const float BowSweepHalfDegrees = 60f;
	const float BowSweepPushMetersPerSecond = 8f;

	sealed class GravityWellState
	{
		public Vector3 Center;
		public double Until;
		public double NextPulseAt;
		public float RadiusMeters;
		public float DamagePerPulse;
		public bool FirstPulse = true;
	}

	sealed class LightningStormState
	{
		public double Until;
		public double NextStrikeAt;
		public float IntervalSeconds;
		public float RadiusMeters;
		public float Damage;
		public float StunSeconds;
	}

	readonly List<GravityWellState> _hostGravityWells = new();
	readonly List<LightningStormState> _hostStorms = new();

	/// <summary>Blocked hits banked for Kinetic Blast (host counts, every peer reads it for the HUD and the press check).</summary>
	[Sync( SyncFlags.FromHost )] public int KineticCharges { get; private set; }

	// ── Gravity Well ────────────────────────────────────────────────────────────────────────

	void HostBeginGravityWell( AugmentDefinition def )
	{
		var center = HostAimPoint( def.RangeMeters > 0f ? def.RangeMeters : 20f, out _ );
		center += Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );
		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 3f;
		var pulses = Math.Max( 1f, seconds / GravityWellPulseSeconds );
		_hostGravityWells.Add( new GravityWellState
		{
			Center = center,
			Until = Time.NowDouble + seconds,
			RadiusMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 6f,
			DamagePerPulse = (def.Damage > 0f ? def.Damage : 40f) / pulses,
		} );
		RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Void, center, center, TerrainWorldUnits.MetersToEngine( 0.8f ), seconds );
	}

	void TickGravityWellsHost()
	{
		if ( _hostGravityWells.Count == 0 )
			return;

		var now = Time.NowDouble;
		for ( var i = _hostGravityWells.Count - 1; i >= 0; i-- )
		{
			var well = _hostGravityWells[i];
			if ( now >= well.Until )
			{
				_hostGravityWells.RemoveAt( i );
				continue;
			}

			if ( now < well.NextPulseAt )
				continue;

			well.NextPulseAt = now + GravityWellPulseSeconds;
			HostPulseGravityWell( well );
		}
	}

	void HostPulseGravityWell( GravityWellState well )
	{
		var radius = TerrainWorldUnits.MetersToEngine( well.RadiusMeters );
		var victims = new List<AugmentVictim>();
		HostCollectVictims( well.Center, radius, victims );
		var pull = TerrainWorldUnits.MetersToEngine( GravityWellPullMetersPerSecond );
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			if ( !HostMayAffect( v.Root ) )
				continue;

			// The first pulse throws what it can toward the middle; after that the stun holds them there.
			if ( well.FirstPulse && v.Size == TrapSize.Small )
			{
				var toward = (well.Center - v.Root.WorldPosition).Normal;
				HostKnockDownVictim( v.Root, toward * pull + Vector3.Up * (pull * 0.3f), GravityWellPulseSeconds * 2f );
			}

			HostDamageVictim( v.Root, well.DamagePerPulse, "gravity_well" );
			HostStunVictim( v.Root, GravityWellPulseSeconds * 2f );
		}

		// Loose objects: every simulated body inside the sphere (dropped items, debris, limp ragdolls) drifts in.
		foreach ( var body in Scene.GetAllComponents<Rigidbody>() )
		{
			if ( body is null || !body.IsValid() || !body.MotionEnabled )
				continue;

			var offset = well.Center - body.WorldPosition;
			var distance = offset.Length;
			if ( distance > radius || distance < 1f )
				continue;

			body.Velocity = Vector3.Lerp( body.Velocity, offset.Normal * pull, 0.5f );
		}

		well.FirstPulse = false;
		RpcAugmentFx( (byte)AugmentFxKind.Ring, (byte)AugmentFxColor.Void, well.Center, well.Center, radius, GravityWellPulseSeconds );
	}

	// ── Lightning Storm ─────────────────────────────────────────────────────────────────────

	void HostBeginLightningStorm( AugmentDefinition def )
	{
		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 6f;
		var strikes = def.Count > 0 ? def.Count : 16;
		_hostStorms.Add( new LightningStormState
		{
			Until = Time.NowDouble + seconds,
			NextStrikeAt = Time.NowDouble + 0.2,
			IntervalSeconds = seconds / Math.Max( 1, strikes ),
			RadiusMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 12f,
			Damage = def.Damage > 0f ? def.Damage : 25f,
			StunSeconds = 0.75f,
		} );
	}

	void TickStormsHost()
	{
		if ( _hostStorms.Count == 0 )
			return;

		var now = Time.NowDouble;
		for ( var i = _hostStorms.Count - 1; i >= 0; i-- )
		{
			var storm = _hostStorms[i];
			if ( now >= storm.Until )
			{
				_hostStorms.RemoveAt( i );
				continue;
			}

			if ( now < storm.NextStrikeAt )
				continue;

			storm.NextStrikeAt = now + storm.IntervalSeconds;
			HostLightningStrike( storm );
		}
	}

	void HostLightningStrike( LightningStormState storm )
	{
		// Anywhere in the ring around the caster (it follows you), dropped onto the ground below.
		var angle = Random.Shared.NextSingle() * MathF.PI * 2f;
		var distanceMeters = LightningMinDistanceMeters + MathF.Sqrt( Random.Shared.NextSingle() ) * Math.Max( 0.5f, storm.RadiusMeters - LightningMinDistanceMeters );
		var flat = new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0f ) * TerrainWorldUnits.MetersToEngine( distanceMeters );
		var above = GameObject.WorldPosition + flat + Vector3.Up * TerrainWorldUnits.MetersToEngine( 20f );
		var tr = Scene.Trace.Ray( above, above + Vector3.Down * TerrainWorldUnits.MetersToEngine( 60f ) )
			.WithoutTags( "buildpreview" )
			.Run();
		var ground = tr.Hit ? tr.HitPosition : GameObject.WorldPosition + flat;

		if ( tr.Hit && tr.GameObject.IsValid() && !BearTrap.TryResolveVictimRoot( tr.GameObject, out _, out _, out _ ) )
			HostDamageVictim( tr.GameObject, storm.Damage, "lightning" );
		HostAreaHit( ground, LightningStrikeRadiusMeters, storm.Damage, storm.StunSeconds, null, 0f, "lightning" );
		RpcAugmentFx( (byte)AugmentFxKind.Bolt, (byte)AugmentFxColor.Cyber, ground, ground, 0f, 0.25f );
	}

	// ── Arc Sweep ───────────────────────────────────────────────────────────────────────────

	void HostArcSweep( AugmentDefinition def )
	{
		var range = def.RangeMeters > 0f ? def.RangeMeters : 8f;
		var origin = ChestWorldPosition();
		var forward = HostAimFlatForward();
		HostConeHit( origin, forward, range, ArcSweepHalfDegrees, flatOnly: true,
			def.Damage > 0f ? def.Damage : 30f, def.EffectSeconds > 0f ? def.EffectSeconds : 1.5f, def.StatusEffect, 0f, "arc_sweep" );

		var units = TerrainWorldUnits.MetersToEngine( range );
		for ( var r = 0.35f; r <= 1.001f; r += 0.325f )
			RpcAugmentFx( (byte)AugmentFxKind.Arc, (byte)AugmentFxColor.Cyber, origin, forward, units * r, 0.35f );
	}

	/// <summary>
	/// Host: hit every victim within <paramref name="rangeMeters"/> of <paramref name="origin"/> whose direction is inside
	/// <paramref name="halfDegrees"/> of <paramref name="forward"/> (on the level when <paramref name="flatOnly"/>).
	/// </summary>
	int HostConeHit( Vector3 origin, Vector3 forward, float rangeMeters, float halfDegrees, bool flatOnly, float damage,
		float stunSeconds, string statusId, float statusSeconds, string kind )
	{
		var victims = new List<AugmentVictim>();
		HostCollectVictims( origin, TerrainWorldUnits.MetersToEngine( rangeMeters ), victims );
		var minDot = MathF.Cos( halfDegrees * MathF.PI / 180f );
		var dir = flatOnly ? forward.WithZ( 0f ).Normal : forward.Normal;
		var count = 0;
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			var to = v.Root.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.9f ) - origin;
			if ( flatOnly )
				to = to.WithZ( 0f );
			if ( to.LengthSquared > 1e-4f && Vector3.Dot( to.Normal, dir ) < minDot )
				continue;
			if ( !HostMayAffect( v.Root ) )
				continue;

			HostDamageVictim( v.Root, damage, kind );
			if ( !string.IsNullOrWhiteSpace( statusId ) )
				StatusEffects.HostApply( v.Root, statusId, AugmentAttacker, statusSeconds );
			HostStunVictim( v.Root, stunSeconds );
			count++;
		}

		return count;
	}

	// ── Jaw Burst ───────────────────────────────────────────────────────────────────────────

	void HostJawBurst( AugmentDefinition def )
	{
		var range = def.RangeMeters > 0f ? def.RangeMeters : 5f;
		var status = string.IsNullOrWhiteSpace( def.StatusEffect ) ? StatusEffectCatalog.OnFireId : def.StatusEffect;
		var origin = EyeWorldPosition();
		HostConeHit( origin, _hostAimDir, range, JawBurstHalfDegrees, flatOnly: false,
			def.Damage > 0f ? def.Damage : 20f, 0f, status, def.EffectSeconds, "jaw_burst" );
		var color = status == StatusEffectCatalog.OnFireId ? AugmentFxColor.Fire
			: status == "poisoned" ? AugmentFxColor.Venom
			: AugmentFxColor.Cyber;
		RpcAugmentFx( (byte)AugmentFxKind.Cone, (byte)color, origin, _hostAimDir, TerrainWorldUnits.MetersToEngine( range ), 0.4f );
	}

	// ── Bow Sweep ───────────────────────────────────────────────────────────────────────────

	void HostBowSweep( AugmentDefinition def )
	{
		var range = def.RangeMeters > 0f ? def.RangeMeters : 3f;
		var origin = GameObject.WorldPosition;
		var forward = HostAimFlatForward();
		var victims = new List<AugmentVictim>();
		HostCollectVictims( origin, TerrainWorldUnits.MetersToEngine( range ), victims );
		var minDot = MathF.Cos( BowSweepHalfDegrees * MathF.PI / 180f );
		var push = TerrainWorldUnits.MetersToEngine( BowSweepPushMetersPerSecond );
		var down = def.EffectSeconds > 0f ? def.EffectSeconds : 2f;
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			// Medium sized or smaller: the trap's Small band (Charge! reads it the same way).
			if ( v.Size != TrapSize.Small )
				continue;

			var to = (v.Root.WorldPosition - origin).WithZ( 0f );
			if ( to.LengthSquared > 1e-4f && Vector3.Dot( to.Normal, forward ) < minDot )
				continue;

			var away = to.LengthSquared > 1e-4f ? to.Normal : forward;
			if ( def.Damage > 0f )
				HostDamageVictim( v.Root, def.Damage, "bow_sweep" );
			HostKnockDownVictim( v.Root, away * push + Vector3.Up * (push * 0.35f), down );
		}

		RpcAugmentFx( (byte)AugmentFxKind.Arc, (byte)AugmentFxColor.Steel, origin + Vector3.Up * 20f, forward,
			TerrainWorldUnits.MetersToEngine( range ), 0.3f );
	}

	// ── Kinetic Blast ───────────────────────────────────────────────────────────────────────

	/// <summary>Blocked hits Kinetic Blast needs before it can fire.</summary>
	int KineticChargesNeeded( AugmentDefinition def ) => def.Count > 0 ? def.Count : 3;

	/// <summary>Host: the pawn blocked or parried a melee blow - bank one Kinetic Blast charge (<c>PlayerCombat.Block.cs</c>).</summary>
	public void HostNoteBlockedHit()
	{
		if ( !HasHostAuthority || !TryGetActiveDefinition( AugmentAbility.KineticBlast, out var def ) )
			return;

		KineticCharges = Math.Min( KineticChargesNeeded( def ), KineticCharges + 1 );
	}

	/// <summary>Owner: refuses the press (no cooldown, no strata) until the blocks have charged it.</summary>
	bool OwnerKineticBlastReady( AugmentDefinition def )
	{
		if ( KineticCharges >= KineticChargesNeeded( def ) )
			return true;

		ShowAugmentNotice( $"Kinetic Blast needs {KineticChargesNeeded( def )} blocked hits ({KineticCharges} so far)" );
		return false;
	}

	void HostKineticBlast( AugmentDefinition def )
	{
		if ( KineticCharges < KineticChargesNeeded( def ) )
			return;

		KineticCharges = 0;
		var radius = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 5f;
		var stun = def.EffectSeconds > 0f ? def.EffectSeconds : 2.5f;
		var center = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );
		HostAreaHit( center, radius, def.Damage, stun, def.StatusEffect, 0f, "kinetic_blast" );
		var units = TerrainWorldUnits.MetersToEngine( radius );
		RpcAugmentFx( (byte)AugmentFxKind.Ring, (byte)AugmentFxColor.Spark, GameObject.WorldPosition + Vector3.Up * 4f, center, units, 0.4f );
		RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Spark, center, center, units * 0.5f, 0.25f );
	}
}
