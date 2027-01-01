#nullable disable
using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Player fall damage (Mark 2026-12-02: "distance/speed based. If the player full out whips themselves against the ground
/// then they should get really hurt. Fall damage is ignored while the player has a grapple connected ... reduced with a
/// glider active, maybe 25% less if you were gliding at a reasonable angle to the landing area").
/// <para>
/// The owner's <see cref="PlayerMovement"/> measures the touchdown (<c>PlayerMovement.FallDamage.cs</c>: speed into the
/// ground along its normal, grapple / seat / water skips, the glide angle) and reports it here once per landing. This
/// component owns the tuning and the loss of health: the host turns the speed into damage — a share of max health,
/// nothing up to <see cref="FallSafeImpactSpeedMeters"/>, all of it at <see cref="FallLethalImpactSpeedMeters"/> — and
/// spends it through <see cref="VitalsAuthority.TryApplyDeltas"/> (godmode and the death path live
/// there). Armor does not soften a fall.
/// </para>
/// </summary>
public sealed partial class PlayerVitals
{
	// Prefabs saved before these knobs existed load them as 0: the getters below fall back to these.
	const float DefaultFallSafeSpeed = 16f;
	const float DefaultFallLethalSpeed = 32f;
	const float DefaultGlideLandingScale = 0.75f;
	const float DefaultGlideLandingMaxAngle = 30f;

	/// <summary>
	/// Speed into the ground (m/s) a landing takes with no damage. 16 m/s is a 6 m drop at the scenes' gravity (850 u/s² ≈
	/// 21 m/s²) — a jump lands at 7.5 m/s, the drag suit settles at 15 m/s and lands clean.
	/// </summary>
	[Property, Group( "Fall Damage" ), Title( "Safe Impact Speed (m/s)" ), Range( 0f, 60f ), Step( 0.5f )]
	public float FallSafeImpactSpeedMeters { get; set; } = DefaultFallSafeSpeed;

	/// <summary>Speed into the ground (m/s) that takes all of max health; damage rises in a straight line from the safe speed. 32 m/s ≈ a 24 m drop.</summary>
	[Property, Group( "Fall Damage" ), Title( "Lethal Impact Speed (m/s)" ), Range( 1f, 120f ), Step( 0.5f )]
	public float FallLethalImpactSpeedMeters { get; set; } = DefaultFallLethalSpeed;

	/// <summary>Damage kept when the wingsuit is open and the descent meets the ground at a shallow angle (Mark: "maybe 25% less").</summary>
	[Property, Group( "Fall Damage" ), Title( "Glide Landing Damage (x)" ), Range( 0f, 1f ), Step( 0.05f )]
	public float FallGlideLandingDamageScale { get; set; } = DefaultGlideLandingScale;

	/// <summary>
	/// Steepest descent (degrees between the flight path and the ground) that still counts as gliding in to land. A level
	/// glide sinks at about 11° (glide ratio 5); a dive into the ground is steeper and takes full damage.
	/// </summary>
	[Property, Group( "Fall Damage" ), Title( "Glide Landing Max Angle (deg)" ), Range( 0f, 90f ), Step( 1f )]
	public float FallGlideLandingMaxAngleDegrees { get; set; } = DefaultGlideLandingMaxAngle;

	[Property, Group( "Fall Damage" ), Title( "Log Fall Damage" )]
	public bool LogFallDamage { get; set; } = true;

	float FallSafeSpeed => FallSafeImpactSpeedMeters > 0f ? FallSafeImpactSpeedMeters : DefaultFallSafeSpeed;
	float FallLethalSpeed => FallLethalImpactSpeedMeters > FallSafeSpeed ? FallLethalImpactSpeedMeters : Math.Max( DefaultFallLethalSpeed, FallSafeSpeed + 1f );
	float GlideLandingScale => FallGlideLandingDamageScale > 0f ? FallGlideLandingDamageScale : DefaultGlideLandingScale;

	/// <summary>Movement reads this to decide whether a wingsuit touchdown was a glide landing.</summary>
	public float FallGlideLandingMaxAngle => FallGlideLandingMaxAngleDegrees > 0f ? FallGlideLandingMaxAngleDegrees : DefaultGlideLandingMaxAngle;

	/// <summary>Share of max health (0-1) a landing at <paramref name="impactSpeedMeters"/> takes.</summary>
	public float FallDamageFraction( float impactSpeedMeters, bool glideLanding )
	{
		var safe = FallSafeSpeed;
		if ( impactSpeedMeters <= safe )
			return 0f;

		var frac = Math.Clamp( (impactSpeedMeters - safe) / (FallLethalSpeed - safe), 0f, 1f );
		return glideLanding ? frac * GlideLandingScale : frac;
	}

	/// <summary>Owner: a landing measured by <see cref="PlayerMovement"/>. Harmless speeds stop here; the host applies the rest.</summary>
	public void OwnerReportFallImpact( float impactSpeedMeters, bool glideLanding )
	{
		if ( !IsLocalInputOwnedPawn() || FallDamageFraction( impactSpeedMeters, glideLanding ) <= 0f )
			return;

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			RpcHostFallImpact( impactSpeedMeters, glideLanding );
		else
			HostApplyFallImpact( impactSpeedMeters, glideLanding );
	}

	[Rpc.Host]
	void RpcHostFallImpact( float impactSpeedMeters, bool glideLanding )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostApplyFallImpact( impactSpeedMeters, glideLanding );
	}

	/// <summary>Fall damage kept with Impact Heels in an active socket (its <see cref="AugmentDefinition.EffectScale"/>, 0.5); 1 without.</summary>
	float ImpactHeelsFallDamageScale()
	{
		var augments = Components.Get<PlayerAugments>();
		if ( augments is null || !augments.TryGetActiveDefinition( AugmentAbility.ImpactHeels, out var def ) )
			return 1f;

		return Math.Clamp( def.EffectScale, 0f, 1f );
	}

	/// <summary>Host / offline: the damage, once per reported landing. Godmode is honoured by the authority.</summary>
	void HostApplyFallImpact( float impactSpeedMeters, bool glideLanding )
	{
		if ( !float.IsFinite( impactSpeedMeters ) || CurrentHealth <= 0.001f || EventInvulnerable )
			return;

		// The host's own rule: a client grappled here (synced from the host) is not hurt whatever it reports.
		var move = Components.Get<PlayerMovement>();
		if ( move is not null && (move.GrappleAttached || move.IsHeldByPlayerGrapple) )
			return;

		var frac = FallDamageFraction( impactSpeedMeters, glideLanding );
		if ( frac <= 0f )
			return;

		// Dev tools "Fall damage: OFF" / console fall_damage 0 (Mark 2026-12-27), the host's own switch.
		if ( DevToolsSettings.NoFallDamage )
		{
			if ( LogFallDamage )
				Log.Info( $"[FallDamage] {GameObject.Name}: {impactSpeedMeters:0.0} m/s into the ground, no damage (dev: fall damage off)" );
			return;
		}

		var damage = frac * Math.Max( 1f, CurrentHealthMax );

		// Impact Heels (Feet / Heel passive, Mark 2026-12-23: "50% less damage taken from falls"): the host's own copy of the
		// sockets decides, so a client cannot claim it.
		var heelsScale = ImpactHeelsFallDamageScale();
		var heels = heelsScale < 1f;
		damage *= heelsScale;

		if ( LogFallDamage )
			Log.Info( $"[FallDamage] {GameObject.Name}: {impactSpeedMeters:0.0} m/s into the ground{(glideLanding ? " (glide landing)" : "")}{(heels ? " (impact heels)" : "")} → {damage:0.#} damage ({frac * 100f:0}% of {CurrentHealthMax:0} max)" );

		var auth = VitalsAuthority.Instance;
		if ( auth is not null )
		{
			_hostDamageCauseOverride = "a fall";
			// The playtest logs (and the bot's telemetry) read the kind: the source alone is the pawn itself.
			using var fallKind = PlaytestLog.Kind( "fall" );
			try { auth.TryApplyDeltas( GameObject, -damage, 0f, this, damageSource: this ); }
			finally { _hostDamageCauseOverride = null; }
			return;
		}

		if ( NoHealthLoss )
			return;
		ApplyLocalSnapshot( new VitalsSnapshot( Math.Max( 0f, CurrentHealth - damage ), CurrentHealthMax, CurrentStamina, CurrentStaminaMax ) );
	}
}
