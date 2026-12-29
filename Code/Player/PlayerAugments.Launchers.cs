using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Projectile augments from Mark's AugmentsList sheet (2026-12-28), host side, on the toolkit in
/// <c>PlayerAugments.Abilities.cs</c> (<see cref="HostLaunchProjectile"/>): the host flies them and every peer draws the
/// trail it broadcasts. The row's speedMeters / damage / count / effectRadiusMeters / statusEffect / effectSeconds tune
/// each one; the constants are only for a row that leaves them at 0.
/// <list type="bullet">
/// <item><b>Palm Blaster</b> (Hand / Front): "shoots small blast from palm of hand".</item>
/// <item><b>Venom Dart</b> (Hand / Back): "Deploys small poison dart from hand cannon".</item>
/// <item><b>Spike Launcher</b> (Arm / Forearms): "a single heavy hitting shot ... causes stagger and 1s of stun".</item>
/// <item><b>Flechette</b> (Hand / Front): "Shoot a fan of small projectiles in an arc toward the opponents".</item>
/// <item><b>Knee Missiles</b> (Leg / Kneecaps): "a pair of heat seaking missles from the players kneecaps".</item>
/// <item><b>Shoulder Rockets</b> (Arm / Shoulders): "Opens a rack of shoulder mounted missiles" - fired one after another
/// at the crosshair.</item>
/// </list>
/// </summary>
public sealed partial class PlayerAugments
{
	const float FlechetteFanDegrees = 50f;
	const float RocketIntervalSeconds = 0.12f;
	const float RocketSpreadMeters = 1.2f;
	const float MissileSeekRangeMeters = 35f;
	const float MissileSeekHalfDegrees = 60f;
	/// <summary>Engine gravity for the darts' drop (the arrows' world gravity, about 800 u/s²).</summary>
	const float DartGravity = 800f;

	sealed class PendingRocket
	{
		public double At;
		public Vector3 Target;
		public AugmentDefinition Def;
		public int Index;
	}

	readonly List<PendingRocket> _hostPendingRockets = new();

	float SpeedUnits( AugmentDefinition def, float fallbackMeters ) =>
		TerrainWorldUnits.MetersToEngine( def.SpeedMeters > 0f ? def.SpeedMeters : fallbackMeters );

	// ── Palm Blaster ────────────────────────────────────────────────────────────────────────

	void HostPalmBlaster( AugmentDefinition def )
	{
		var from = ChestWorldPosition() + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 0.5f );
		var dir = (HostAimPoint( AugmentAimRangeMeters, out _ ) - from).Normal;
		var p = HostLaunchProjectile( from, dir * SpeedUnits( def, 60f ), 1.5f );
		p.Damage = def.Damage > 0f ? def.Damage : 20f;
		p.SplashMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 1f;
		p.StunSeconds = 0.3f;
		p.Color = AugmentFxColor.Cyber;
		p.VisualSize = 3f;
		p.Kind = "palm_blaster";
	}

	// ── Venom Dart ──────────────────────────────────────────────────────────────────────────

	void HostVenomDart( AugmentDefinition def )
	{
		var from = ChestWorldPosition() + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 0.4f );
		var dir = (HostAimPoint( AugmentAimRangeMeters, out _ ) - from).Normal;
		var p = HostLaunchProjectile( from, dir * SpeedUnits( def, 45f ), 2.5f );
		p.Gravity = DartGravity * 0.3f;
		p.Damage = def.Damage > 0f ? def.Damage : 7f;
		p.StatusId = string.IsNullOrWhiteSpace( def.StatusEffect ) ? "poisoned" : def.StatusEffect;
		p.StatusSeconds = def.EffectSeconds > 0f ? def.EffectSeconds : 6f;
		p.RadiusUnits = 2f;
		p.Color = AugmentFxColor.Venom;
		p.VisualSize = 1.2f;
		p.Kind = "venom_dart";
	}

	// ── Revival Dart ────────────────────────────────────────────────────────────────────────

	/// <summary>
	/// Revival Dart (Hand / Fingers, sheet: "shoot a reviving-dart from their fingertips. Has surprisingly little physics drop
	/// as it travels"): a downed player it strikes gets up as a held revive would leave them
	/// (<see cref="PlayerVitals.HostReviveFromDart"/>); a hurt player standing is healed Damage.
	/// </summary>
	void HostRevivalDart( AugmentDefinition def )
	{
		var from = ChestWorldPosition() + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 0.4f );
		var dir = (HostAimPoint( AugmentAimRangeMeters, out _ ) - from).Normal;
		var p = HostLaunchProjectile( from, dir * SpeedUnits( def, 50f ), 2.5f );
		p.Gravity = DartGravity * 0.12f;
		p.HealsPlayers = true;
		p.RevivesDowned = true;
		p.Heal = def.Damage > 0f ? def.Damage : 15f;
		p.RadiusUnits = 3f;
		p.Color = AugmentFxColor.Heal;
		p.VisualSize = 1.2f;
		p.Kind = "revival_dart";
	}

	// ── Spike Launcher ──────────────────────────────────────────────────────────────────────

	void HostSpikeLauncher( AugmentDefinition def )
	{
		var from = ChestWorldPosition() + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 0.5f );
		var dir = (HostAimPoint( AugmentAimRangeMeters, out _ ) - from).Normal;
		var p = HostLaunchProjectile( from, dir * SpeedUnits( def, 70f ), 1.5f );
		p.Damage = def.Damage > 0f ? def.Damage : 45f;
		p.StunSeconds = def.EffectSeconds > 0f ? def.EffectSeconds : 1f;
		// The stagger: the struck body is shoved along the flight (a ragdoll where it has one).
		p.KnockdownPush = TerrainWorldUnits.MetersToEngine( 5f );
		p.RadiusUnits = 3f;
		p.Color = AugmentFxColor.Steel;
		p.VisualSize = 2.5f;
		p.Kind = "spike_launcher";
	}

	// ── Flechette ───────────────────────────────────────────────────────────────────────────

	void HostFlechette( AugmentDefinition def )
	{
		var count = Math.Max( 1, def.Count > 0 ? def.Count : 7 );
		var from = ChestWorldPosition() + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 0.4f );
		var aim = (HostAimPoint( AugmentAimRangeMeters, out _ ) - from).Normal;
		var speed = SpeedUnits( def, 55f );
		for ( var i = 0; i < count; i++ )
		{
			var t = count == 1 ? 0.5f : i / (float)(count - 1);
			var yaw = -FlechetteFanDegrees * 0.5f + FlechetteFanDegrees * t;
			var dir = Rotation.FromYaw( yaw ) * aim;
			var p = HostLaunchProjectile( from, dir * speed, 1f );
			p.Gravity = DartGravity * 0.15f;
			p.Damage = def.Damage > 0f ? def.Damage : 8f;
			p.RadiusUnits = 1.5f;
			p.Color = AugmentFxColor.Steel;
			p.VisualSize = 1f;
			p.Kind = "flechette";
		}
	}

	// ── Knee Missiles ───────────────────────────────────────────────────────────────────────

	void HostKneeMissiles( AugmentDefinition def )
	{
		var target = HostFindSeekTarget();
		var knee = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.5f );
		var side = Vector3.Cross( HostAimFlatForward(), Vector3.Up ).Normal * TerrainWorldUnits.MetersToEngine( 0.15f );
		var speed = SpeedUnits( def, 25f );
		var count = Math.Max( 1, def.Count > 0 ? def.Count : 2 );
		for ( var i = 0; i < count; i++ )
		{
			var offset = (i % 2 == 0 ? side : -side);
			// Out and up first, then they turn onto the target.
			var launch = (HostAimFlatForward() + Vector3.Up * 0.6f + offset.Normal * 0.3f).Normal;
			var p = HostLaunchProjectile( knee + offset, launch * speed, 4f );
			p.HomingTarget = target;
			p.TurnRate = target is not null ? 4f : 0f;
			p.Damage = def.Damage > 0f ? def.Damage : 20f;
			p.SplashMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 1.5f;
			p.Color = AugmentFxColor.Fire;
			p.VisualSize = 2f;
			p.Kind = "knee_missiles";
		}
	}

	/// <summary>Host: the nearest living creature or player in front of the aim, within the missiles' seek range.</summary>
	GameObject HostFindSeekTarget()
	{
		var victims = new List<AugmentVictim>();
		HostCollectVictims( GameObject.WorldPosition, TerrainWorldUnits.MetersToEngine( MissileSeekRangeMeters ), victims );
		var minDot = MathF.Cos( MissileSeekHalfDegrees * MathF.PI / 180f );
		GameObject best = null;
		var bestScore = float.MaxValue;
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			if ( !HostMayAffect( v.Root ) )
				continue;

			var to = v.Root.WorldPosition - _hostAimOrigin;
			var distance = to.Length;
			if ( distance < 1f || Vector3.Dot( to / distance, _hostAimDir ) < minDot )
				continue;

			// Nearest to the crosshair line first, distance second.
			var off = (to - _hostAimDir * Vector3.Dot( to, _hostAimDir )).Length;
			var score = off * 2f + distance;
			if ( score >= bestScore )
				continue;

			bestScore = score;
			best = v.Root;
		}

		return best;
	}

	// ── Shoulder Rockets ────────────────────────────────────────────────────────────────────

	void HostShoulderRockets( AugmentDefinition def )
	{
		var target = HostAimPoint( AugmentAimRangeMeters, out _ );
		var count = Math.Max( 1, def.Count > 0 ? def.Count : 6 );
		var now = Time.NowDouble;
		for ( var i = 0; i < count; i++ )
			_hostPendingRockets.Add( new PendingRocket { At = now + i * RocketIntervalSeconds, Target = target, Def = def, Index = i } );
	}

	void TickRocketRackHost()
	{
		if ( _hostPendingRockets.Count == 0 )
			return;

		var now = Time.NowDouble;
		for ( var i = _hostPendingRockets.Count - 1; i >= 0; i-- )
		{
			var r = _hostPendingRockets[i];
			if ( now < r.At )
				continue;

			_hostPendingRockets.RemoveAt( i );
			HostFireRocket( r );
		}
	}

	void HostFireRocket( PendingRocket r )
	{
		var def = r.Def;
		var shoulderSide = r.Index % 2 == 0 ? 1f : -1f;
		var side = Vector3.Cross( HostAimFlatForward(), Vector3.Up ).Normal;
		var from = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.6f )
		           + side * (shoulderSide * TerrainWorldUnits.MetersToEngine( 0.25f ));
		// Each rocket lands a little apart around the crosshair point.
		var spread = TerrainWorldUnits.MetersToEngine( RocketSpreadMeters );
		var scatter = new Vector3( (Random.Shared.NextSingle() - 0.5f) * 2f * spread, (Random.Shared.NextSingle() - 0.5f) * 2f * spread, 0f );
		var dir = (r.Target + scatter - from).Normal;
		var p = HostLaunchProjectile( from, dir * SpeedUnits( def, 35f ), 3f );
		p.Damage = def.Damage > 0f ? def.Damage : 12f;
		p.SplashMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 2f;
		p.Color = AugmentFxColor.Fire;
		p.VisualSize = 2f;
		p.Kind = "shoulder_rockets";
	}
}
