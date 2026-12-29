using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Shared host toolkit for the AugmentsList combat augments (Mark 2026-12-28: "creating all the augments on my augment
/// page ... Not just with items and ui shit but like the attack methods etc."). Every ability built on it follows the
/// Sonic Burst path: the owner presses, <see cref="OwnerTryActivate"/> sends the press with the owner's aim
/// (<see cref="RpcHostActivate"/>), and the host - on its own cooldown clock and strata charge - runs the effect here.
/// <list type="bullet">
/// <item><b>Victims</b>: <see cref="HostCollectVictims"/> finds every living creature and other player in a sphere (the
/// same roots Charge! and the bear trap resolve, <see cref="BearTrap.TryResolveVictimRoot"/>).</item>
/// <item><b>Damage / stun / knock down</b>: <see cref="HostDamageVictim"/> (PvP rules through
/// <see cref="CombatAuthority.MayApplyMeleeDamageFromAttackerToReceiver"/>), <see cref="HostStunVictim"/> (the Sonic Burst
/// pin), <see cref="HostKnockDownVictim"/> (ragdoll where the body has one).</item>
/// <item><b>Projectiles</b>: <see cref="HostLaunchProjectile"/>, simulated on the host only (straight, ballistic or homing),
/// drawn on every peer from the trail segments it broadcasts (<see cref="RpcAugmentFx"/>).</item>
/// <item><b>Looks</b>: placeholders drawn with the debug overlay like Laser Eyes' beams (spheres, lines, bolts), no models.</item>
/// </list>
/// </summary>
public sealed partial class PlayerAugments
{
	/// <summary>Furthest a remote owner's aim origin may sit from its pawn (a third-person camera boom is a few meters).</summary>
	const float AimOriginMaxMeters = 8f;
	/// <summary>Range of the owner's aim trace when an ability needs a point (Gravity Well, Arm Cannon...).</summary>
	public const float AugmentAimRangeMeters = 40f;

	Vector3 _hostAimOrigin;
	Vector3 _hostAimDir;

	// ── Aim ─────────────────────────────────────────────────────────────────────────────────

	/// <summary>Owner: the crosshair ray (camera), or the eyes along the body when no camera resolves.</summary>
	void ResolveOwnerAim( out Vector3 origin, out Vector3 direction )
	{
		if ( BuildViewCamera.TryGetViewRay( GameObject, out origin, out direction ) && direction.LengthSquared > 1e-8f )
		{
			direction = direction.Normal;
			return;
		}

		origin = EyeWorldPosition();
		direction = AimForwardFromBody();
	}

	/// <summary>Host: store the aim an activation came with, falling back to the body when it is implausible.</summary>
	void HostSetAim( Vector3 origin, Vector3 direction )
	{
		var maxDistance = TerrainWorldUnits.MetersToEngine( AimOriginMaxMeters );
		if ( direction.LengthSquared < 1e-6f || Vector3.DistanceBetween( origin, GameObject.WorldPosition ) > maxDistance )
		{
			_hostAimOrigin = EyeWorldPosition();
			_hostAimDir = AimForwardFromBody();
			return;
		}

		_hostAimOrigin = origin;
		_hostAimDir = direction.Normal;
	}

	Vector3 EyeWorldPosition()
	{
		var controller = Components.Get<PlayerController>();
		var bodyHeight = controller is not null && controller.IsValid() ? Math.Max( 24f, controller.BodyHeight ) : 72f;
		return GameObject.WorldPosition + Vector3.Up * (bodyHeight * 0.92f);
	}

	/// <summary>Chest height, where launchers fire from.</summary>
	Vector3 ChestWorldPosition() => GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.3f );

	Vector3 AimForwardFromBody()
	{
		var controller = Components.Get<PlayerController>();
		var angles = controller is not null && controller.IsValid() ? controller.EyeAngles : GameObject.WorldRotation.Angles();
		return angles.ToRotation().Forward.Normal;
	}

	/// <summary>Host: where the stored aim ray lands within <paramref name="rangeMeters"/> (its end when it hits nothing).</summary>
	Vector3 HostAimPoint( float rangeMeters, out bool hit )
	{
		var range = TerrainWorldUnits.MetersToEngine( Math.Max( 1f, rangeMeters ) );
		var end = _hostAimOrigin + _hostAimDir * range;
		var tr = Scene.Trace.Ray( _hostAimOrigin, end )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "buildpreview" )
			.Run();
		hit = tr.Hit;
		return tr.Hit ? tr.HitPosition : end;
	}

	/// <summary>Host: the level forward of the stored aim (sweeps and cones are flat).</summary>
	Vector3 HostAimFlatForward()
	{
		var flat = _hostAimDir.WithZ( 0f );
		return flat.LengthSquared > 1e-6f ? flat.Normal : AimForwardFromBody().WithZ( 0f ).Normal;
	}

	// ── Victims ─────────────────────────────────────────────────────────────────────────────

	/// <summary>One living creature or other player an effect reaches.</summary>
	public readonly struct AugmentVictim
	{
		public GameObject Root { get; init; }
		public bool IsPlayer { get; init; }
		public TrapSize Size { get; init; }
		public bool IsMachineOrAscended { get; init; }
	}

	/// <summary>
	/// Host: every living creature and every other living player whose root lies within <paramref name="radiusUnits"/> of
	/// <paramref name="center"/> (engine units). Never this pawn.
	/// </summary>
	void HostCollectVictims( Vector3 center, float radiusUnits, List<AugmentVictim> into, bool includePlayers = true )
	{
		into.Clear();
		var seen = new HashSet<GameObject>();

		void Consider( GameObject start )
		{
			if ( start is null || !start.IsValid() || start == GameObject || start.Root == GameObject.Root )
				return;
			if ( !BearTrap.TryResolveVictimRoot( start, out var root, out var isPlayer, out var size ) || root == GameObject )
				return;
			if ( isPlayer && !includePlayers )
				return;
			if ( !seen.Add( root ) )
				return;

			EntityVitals entity = null;
			if ( isPlayer )
			{
				if ( root.Components.Get<PlayerVitals>() is { CurrentHealth: <= 0.001f } )
					return;
			}
			else
			{
				entity = root.Components.Get<EntityVitals>();
				if ( entity is { IsDead: true } )
					return;
			}

			// Measured to the middle of the body, not the feet, so a sphere at chest height reaches a standing pawn.
			var mid = root.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.9f );
			if ( Vector3.DistanceBetween( mid, center ) > radiusUnits && Vector3.DistanceBetween( root.WorldPosition, center ) > radiusUnits )
				return;

			into.Add( new AugmentVictim
			{
				Root = root,
				IsPlayer = isPlayer,
				Size = size,
				IsMachineOrAscended = entity is not null && entity.IsMachineOrAscended,
			} );
		}

		foreach ( var locomotion in Scene.GetAllComponents<EntityLocomotion>() )
			Consider( locomotion?.GameObject );
		if ( includePlayers )
		{
			foreach ( var movement in Scene.GetAllComponents<PlayerMovement>() )
				Consider( movement?.GameObject );
		}
	}

	/// <summary>Attacker credited with augment damage (the pawn's combat, so kills, crews and PvP rules read it as a hit).</summary>
	Component AugmentAttacker => Components.Get<PlayerCombat>() ?? (Component)this;

	/// <summary>
	/// Host: deal <paramref name="amount"/> to whatever damageable <paramref name="target"/> belongs to (creature, player,
	/// build piece, tree...). Follows the melee PvP rules. Returns the damage dealt (0 when refused or dead).
	/// </summary>
	float HostDamageVictim( GameObject target, float amount, string playtestKind = "augment" )
	{
		if ( !HasHostAuthority || amount <= 0f || target is null || !target.IsValid() )
			return 0f;

		if ( !CombatAuthority.TryFindDamageable( target, out var receiver ) || receiver is not DamageReceiver dmg )
			return 0f;

		if ( !CombatAuthority.MayApplyMeleeDamageFromAttackerToReceiver( GameObject, dmg ) || !CombatAuthority.IsDamageVictimAlive( dmg ) )
			return 0f;

		using ( PlaytestLog.Kind( playtestKind ) )
			return dmg.TakeDamage( amount, AugmentAttacker );
	}

	/// <summary>Host: may this pawn's augments touch <paramref name="root"/> at all (the PvP / crew rules of a melee hit)?</summary>
	bool HostMayAffect( GameObject root )
	{
		if ( root is null || !root.IsValid() )
			return false;

		if ( !CombatAuthority.TryFindDamageable( root, out var receiver ) || receiver is not DamageReceiver dmg )
			return true;

		return CombatAuthority.MayApplyMeleeDamageFromAttackerToReceiver( GameObject, dmg );
	}

	/// <summary>Host: the Sonic Burst pin - the <c>snared</c> status and, on a creature, a brain stun.</summary>
	void HostStunVictim( GameObject root, float seconds )
	{
		if ( !HasHostAuthority || seconds <= 0f || !HostMayAffect( root ) )
			return;

		StatusEffects.HostApply( root, StatusEffectCatalog.SnaredId, this, seconds, quiet: true );
		root.Components.Get<EntityBrain>()?.HostStun( seconds );
	}

	/// <summary>
	/// Host: knock <paramref name="root"/> over with <paramref name="push"/> (engine units / s): ragdoll for scavs, bosses and
	/// players (one heavy impact per second, <see cref="PlayerAnimation.HostTakeHeavyImpactCooldown"/>), the stun pin for
	/// bodies with no ragdoll (animals). True when it went down or was pinned.
	/// </summary>
	bool HostKnockDownVictim( GameObject root, Vector3 push, float pinSeconds = ChargeKnockDownSeconds )
	{
		if ( !HasHostAuthority || root is null || !root.IsValid() || !HostMayAffect( root ) )
			return false;

		var point = root.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.1f );
		if ( root.Components.Get<PlayerMovement>() is not null )
		{
			var animation = root.Components.Get<PlayerAnimation>();
			return animation is not null && animation.HostTakeHeavyImpactCooldown( Time.NowDouble ) && animation.HostKnockDown( push, point );
		}

		if ( root.Components.Get<EntityRagdoll>() is { } ragdoll )
		{
			ragdoll.HostKnockDown( push, point );
			if ( ragdoll.IsDown )
				return true;
		}

		StatusEffects.HostApply( root, StatusEffectCatalog.SnaredId, this, pinSeconds, quiet: true );
		root.Components.Get<EntityBrain>()?.HostStun( pinSeconds );
		return true;
	}

	/// <summary>Host: hit every victim within <paramref name="radiusMeters"/> of <paramref name="center"/> (area attacks).</summary>
	int HostAreaHit( Vector3 center, float radiusMeters, float damage, float stunSeconds, string statusId, float statusSeconds,
		string playtestKind, Func<AugmentVictim, bool> filter = null )
	{
		var victims = new List<AugmentVictim>();
		HostCollectVictims( center, TerrainWorldUnits.MetersToEngine( Math.Max( 0.2f, radiusMeters ) ), victims );
		var count = 0;
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			if ( filter is not null && !filter( v ) )
				continue;
			if ( !HostMayAffect( v.Root ) )
				continue;

			HostDamageVictim( v.Root, damage, playtestKind );
			if ( !string.IsNullOrWhiteSpace( statusId ) )
				StatusEffects.HostApply( v.Root, statusId, AugmentAttacker, statusSeconds );
			HostStunVictim( v.Root, stunSeconds );
			count++;
		}

		return count;
	}

	// ── Projectiles (host simulation, peers draw the broadcast trail) ───────────────────────

	/// <summary>One augment projectile in flight on the host.</summary>
	sealed class AugmentProjectile
	{
		public Vector3 Position;
		public Vector3 Velocity;
		/// <summary>Engine units / s² of drop (0 = straight).</summary>
		public float Gravity;
		public GameObject HomingTarget;
		/// <summary>How quickly a homing projectile turns onto its target (1 / s).</summary>
		public float TurnRate;
		public float RadiusUnits = 4f;
		public double Until;
		public float Damage;
		/// <summary>Meters of splash on impact (0 = only what it struck).</summary>
		public float SplashMeters;
		public string StatusId = string.Empty;
		/// <summary>How long the status lasts (0 = the effect's own default).</summary>
		public float StatusSeconds;
		public float StunSeconds;
		/// <summary>Knock the struck creature over along the flight (engine units / s of push; 0 = none).</summary>
		public float KnockdownPush;
		/// <summary>Heals the first player it touches instead of damaging (Revival Dart).</summary>
		public bool HealsPlayers;
		public float Heal;
		/// <summary>A downed player it strikes gets up (Revival Dart, PlayerVitals.Downed.cs).</summary>
		public bool RevivesDowned;
		/// <summary>Snares like a bola (Leglock).</summary>
		public float SnareSeconds;
		/// <summary>Blinds every enemy in the splash for this long (Flash Burst).</summary>
		public float BlindSeconds;
		public AugmentFxColor Color = AugmentFxColor.White;
		public float VisualSize = 2f;
		public Vector3 LastFxAt;
		public double NextFxAt;
		public string Kind = "augment";
		public bool Done;
	}

	readonly List<AugmentProjectile> _hostProjectiles = new();
	const double ProjectileFxSeconds = 0.06;

	/// <summary>Host: start a projectile at <paramref name="from"/> with <paramref name="velocity"/> (engine units / s).</summary>
	AugmentProjectile HostLaunchProjectile( Vector3 from, Vector3 velocity, float lifetimeSeconds )
	{
		var p = new AugmentProjectile
		{
			Position = from,
			Velocity = velocity,
			Until = Time.NowDouble + Math.Max( 0.1f, lifetimeSeconds ),
			LastFxAt = from,
		};
		_hostProjectiles.Add( p );
		return p;
	}

	/// <summary>Host, every frame: fly, home, hit, burst.</summary>
	void TickProjectilesHost()
	{
		if ( _hostProjectiles.Count == 0 )
			return;

		var dt = Math.Clamp( Time.Delta, 0f, 0.1f );
		var now = Time.NowDouble;
		for ( var i = _hostProjectiles.Count - 1; i >= 0; i-- )
		{
			var p = _hostProjectiles[i];
			if ( !p.Done )
				StepProjectile( p, dt, now );
			if ( p.Done )
				_hostProjectiles.RemoveAt( i );
		}
	}

	void StepProjectile( AugmentProjectile p, float dt, double now )
	{
		if ( now >= p.Until )
		{
			HostBurstProjectile( p, p.Position, null );
			return;
		}

		if ( p.HomingTarget is not null && p.HomingTarget.IsValid() && p.TurnRate > 0f )
		{
			var speed = p.Velocity.Length;
			var aimAt = p.HomingTarget.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.9f );
			var want = (aimAt - p.Position).Normal;
			var dir = Vector3.Lerp( p.Velocity.Normal, want, Math.Clamp( p.TurnRate * dt, 0f, 1f ) ).Normal;
			p.Velocity = dir * speed;
		}

		if ( p.Gravity > 0f )
			p.Velocity += Vector3.Down * (p.Gravity * dt);

		var start = p.Position;
		var end = start + p.Velocity * dt;
		var tr = Scene.Trace.Ray( start, end )
			.Radius( Math.Max( 0.5f, p.RadiusUnits ) )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "buildpreview" )
			.Run();

		var to = tr.Hit ? tr.HitPosition : end;
		p.Position = to;

		if ( now >= p.NextFxAt || tr.Hit )
		{
			RpcAugmentFx( (byte)AugmentFxKind.Trail, (byte)p.Color, p.LastFxAt, to, p.VisualSize, 0.25f );
			p.LastFxAt = to;
			p.NextFxAt = now + ProjectileFxSeconds;
		}

		if ( tr.Hit )
			HostBurstProjectile( p, tr.HitPosition, tr.GameObject );
	}

	void HostBurstProjectile( AugmentProjectile p, Vector3 at, GameObject struck )
	{
		p.Done = true;

		if ( p.HealsPlayers )
		{
			// Revival Dart: the first player it touches is healed; anything else just stops it.
			if ( struck is not null && BearTrap.TryResolveVictimRoot( struck, out var root, out var isPlayer, out _ ) && isPlayer
			     && root.Components.Get<PlayerVitals>() is { } vitals )
			{
				if ( vitals.IsDowned )
				{
					if ( p.RevivesDowned )
						vitals.HostReviveFromDart( Components.Get<PlayerVitals>() );
				}
				else
					HostHealPlayer( vitals, p.Heal );
			}
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)p.Color, at, at, TerrainWorldUnits.MetersToEngine( 0.6f ), 0.35f );
			return;
		}

		if ( struck is not null && p.SplashMeters <= 0f )
		{
			HostDamageVictim( struck, p.Damage, p.Kind );
			if ( BearTrap.TryResolveVictimRoot( struck, out var root, out _, out _ ) && HostMayAffect( root ) )
			{
				if ( !string.IsNullOrWhiteSpace( p.StatusId ) )
					StatusEffects.HostApply( root, p.StatusId, AugmentAttacker, p.StatusSeconds );
				if ( p.SnareSeconds > 0f )
					StatusEffects.HostApply( root, StatusEffectCatalog.SnaredId, this, p.SnareSeconds );
				if ( p.KnockdownPush > 0f )
					HostKnockDownVictim( root, p.Velocity.Normal * p.KnockdownPush + Vector3.Up * (p.KnockdownPush * 0.25f), Math.Max( 1f, p.StunSeconds ) );
				else
					HostStunVictim( root, p.StunSeconds );
			}
		}
		else if ( p.BlindSeconds > 0f )
		{
			// Flash Burst: the flash itself hurts nothing unless the row gives it damage.
			if ( p.Damage > 0f )
				HostAreaHit( at, p.SplashMeters, p.Damage, 0f, p.StatusId, p.StatusSeconds, p.Kind );
			HostBlindArea( at, p.SplashMeters, p.BlindSeconds );
		}
		else if ( p.SplashMeters > 0f )
		{
			// A direct hit on a building or tree still counts once; creatures and players take the splash.
			if ( struck is not null && !BearTrap.TryResolveVictimRoot( struck, out _, out _, out _ ) )
				HostDamageVictim( struck, p.Damage, p.Kind );
			HostAreaHit( at, p.SplashMeters, p.Damage, p.StunSeconds, p.StatusId, p.StatusSeconds, p.Kind );
		}

		var burst = p.SplashMeters > 0f ? TerrainWorldUnits.MetersToEngine( p.SplashMeters ) : p.VisualSize * 2.5f;
		RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)p.Color, at, at, burst, 0.3f );
	}

	/// <summary>Host: raise <paramref name="vitals"/>' health by <paramref name="amount"/> (no further than its max).</summary>
	static void HostHealPlayer( PlayerVitals vitals, float amount )
	{
		if ( vitals is null || !vitals.IsValid() || amount <= 0f || vitals.CurrentHealth <= 0.001f )
			return;

		var room = Math.Max( 0f, vitals.CurrentHealthMax - vitals.CurrentHealth );
		if ( room <= 0f )
			return;

		var heal = Math.Min( room, amount );
		// The host may not issue a delta for a client's pawn (it is a proxy here), so it goes straight to the authority.
		if ( VitalsAuthority.Instance is { } authority
		     && authority.TryApplyDeltas( vitals.GameObject, heal, 0f, vitals, mergePendingSprintDebtForNegativeStamina: false ) )
			return;

		vitals.RequestVitalsDelta( heal, 0f, mergePendingSprintDebt: false );
	}

	// ── Looks (every peer) ──────────────────────────────────────────────────────────────────

	public enum AugmentFxKind : byte
	{
		/// <summary>A projectile's flight from a to b.</summary>
		Trail = 0,
		/// <summary>A sphere of radius size at a.</summary>
		Burst = 1,
		/// <summary>A jagged bolt from the sky down to a.</summary>
		Bolt = 2,
		/// <summary>A flat arc in front of a, facing b (direction), radius size.</summary>
		Arc = 3,
		/// <summary>A cone from a along b (direction), length size.</summary>
		Cone = 4,
		/// <summary>A ring on the ground at a, radius size.</summary>
		Ring = 5,
		/// <summary>A straight beam a to b.</summary>
		Beam = 6,
	}

	public enum AugmentFxColor : byte
	{
		White = 0,
		Fire = 1,
		Venom = 2,
		Cyber = 3,
		Void = 4,
		Spark = 5,
		Heal = 6,
		Steel = 7,
	}

	static Color FxColor( AugmentFxColor c ) => c switch
	{
		AugmentFxColor.Fire => new Color( 1f, 0.45f, 0.1f ),
		AugmentFxColor.Venom => new Color( 0.35f, 0.9f, 0.3f ),
		AugmentFxColor.Cyber => new Color( 0.3f, 0.75f, 1f ),
		AugmentFxColor.Void => new Color( 0.55f, 0.2f, 0.9f ),
		AugmentFxColor.Spark => new Color( 0.95f, 0.95f, 0.55f ),
		AugmentFxColor.Heal => new Color( 0.4f, 1f, 0.6f ),
		AugmentFxColor.Steel => new Color( 0.75f, 0.78f, 0.82f ),
		_ => Color.White,
	};

	/// <summary>Every peer: draw one placeholder effect for <paramref name="seconds"/>.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcAugmentFx( byte kind, byte color, Vector3 a, Vector3 b, float size, float seconds )
	{
		var col = FxColor( (AugmentFxColor)color );
		var life = Math.Clamp( seconds, 0.05f, 30f );
		switch ( (AugmentFxKind)kind )
		{
			case AugmentFxKind.Trail:
				DebugOverlay.Line( a, b, col, life );
				DebugOverlay.Sphere( new Sphere( b, Math.Max( 0.5f, size ) ), col, Math.Min( life, 0.08f ) );
				break;

			case AugmentFxKind.Burst:
				DebugOverlay.Sphere( new Sphere( a, Math.Max( 1f, size ) ), col, life );
				DebugOverlay.Sphere( new Sphere( a, Math.Max( 0.5f, size * 0.5f ) ), col.WithAlpha( 0.6f ), life * 0.6f );
				break;

			case AugmentFxKind.Bolt:
				DrawBolt( a, col, life );
				break;

			case AugmentFxKind.Arc:
				DrawArc( a, b, size, col, life );
				break;

			case AugmentFxKind.Cone:
				DrawCone( a, b, size, col, life );
				break;

			case AugmentFxKind.Ring:
				DrawRing( a, size, col, life );
				break;

			case AugmentFxKind.Beam:
				DebugOverlay.Line( a, b, col, life );
				DebugOverlay.Line( a + Vector3.Up * 1.5f, b + Vector3.Up * 1.5f, col.WithAlpha( 0.6f ), life );
				break;
		}
	}

	void DrawBolt( Vector3 ground, Color col, float life )
	{
		var top = ground + Vector3.Up * TerrainWorldUnits.MetersToEngine( 25f );
		var prev = top;
		const int segments = 7;
		var rng = new Random( HashCode.Combine( (int)ground.x, (int)ground.y ) );
		for ( var i = 1; i <= segments; i++ )
		{
			var t = i / (float)segments;
			var jitter = i == segments ? Vector3.Zero : new Vector3( (rng.NextSingle() - 0.5f) * 60f, (rng.NextSingle() - 0.5f) * 60f, 0f );
			var next = Vector3.Lerp( top, ground, t ) + jitter;
			DebugOverlay.Line( prev, next, col, life );
			prev = next;
		}

		DrawRing( ground + Vector3.Up * 2f, TerrainWorldUnits.MetersToEngine( 1.2f ), col, life );
	}

	void DrawArc( Vector3 center, Vector3 forward, float radius, Color col, float life )
	{
		var flat = forward.WithZ( 0f );
		if ( flat.LengthSquared < 1e-6f )
			return;
		flat = flat.Normal;

		const int steps = 14;
		const float halfDegrees = 70f;
		var prev = center;
		for ( var i = 0; i <= steps; i++ )
		{
			var angle = -halfDegrees + 2f * halfDegrees * i / steps;
			var dir = Rotation.FromYaw( angle ) * flat;
			var point = center + dir * radius;
			if ( i > 0 )
				DebugOverlay.Line( prev, point, col, life );
			prev = point;
		}
	}

	void DrawCone( Vector3 apex, Vector3 forward, float length, Color col, float life )
	{
		if ( forward.LengthSquared < 1e-6f )
			return;
		forward = forward.Normal;
		var side = Vector3.Cross( forward, Vector3.Up );
		if ( side.LengthSquared < 1e-6f )
			side = Vector3.Left;
		side = side.Normal;
		var up = Vector3.Cross( side, forward ).Normal;
		var spread = length * 0.55f;
		var tip = apex + forward * length;
		DebugOverlay.Line( apex, tip + side * spread, col, life );
		DebugOverlay.Line( apex, tip - side * spread, col, life );
		DebugOverlay.Line( apex, tip + up * spread, col, life );
		DebugOverlay.Line( apex, tip - up * spread, col, life );
		DrawRingAround( tip, forward, spread, col, life );
	}

	void DrawRing( Vector3 center, float radius, Color col, float life ) => DrawRingAround( center, Vector3.Up, radius, col, life );

	void DrawRingAround( Vector3 center, Vector3 normal, float radius, Color col, float life )
	{
		var a = Vector3.Cross( normal, MathF.Abs( normal.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;
		var b = Vector3.Cross( normal, a ).Normal;
		const int steps = 20;
		var prev = center + a * radius;
		for ( var i = 1; i <= steps; i++ )
		{
			var t = MathF.PI * 2f * i / steps;
			var point = center + (a * MathF.Cos( t ) + b * MathF.Sin( t )) * radius;
			DebugOverlay.Line( prev, point, col, life );
			prev = point;
		}
	}
}
