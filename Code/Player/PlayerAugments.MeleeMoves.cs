using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Host half of the AugmentsList melee moves and grabs (Mark's sheet, 2026-12-28); the owner's motion is in
/// <c>PlayerMovement.AugmentMoves.cs</c>.
/// <list type="bullet">
/// <item><b>Ram Skull</b> (Arm / Shoulders), <b>Upward Slash</b> (Arm / Forearms), <b>Jetblade</b> (Torso / Back),
/// <b>Flying Squirrel</b> (Leg / Quads): the host watches the moving pawn (<see cref="MoveWatch"/>) and hits what it reaches.
/// A Flying Squirrel that meets nothing puts its owner on the ground ("players who miss it just fall on their ass").</item>
/// <item><b>Reel-Strike</b> (Hand / Front): "Auto reel in enemies to snatch em and hit em".</item>
/// <item><b>Choke Hold</b> (Arm / Upper, the sheet's second "Death Grip"): "Grab medium and small enemies by the throat and
/// throw them where youre aiming, can hold for 3s before they break loose ... If we hit other medium/small entities they
/// should ragdoll too".</item>
/// <item><b>Leglock</b> (Feet / Ankle): "a slow to charge but fast traveling bola, should shoot straight out".</item>
/// <item><b>Arm Cannon</b> (Arm / Shoulders): a mortar; the first press shows the arc and the blast zone, a click fires.</item>
/// <item><b>Impact Landing</b> (Leg / Kneecaps passive): "Land on your knees to cause a shockwave from your landing point".</item>
/// </list>
/// </summary>
public sealed partial class PlayerAugments
{
	const float MovePollSeconds = 0.05f;
	const float MoveReachMeters = 1.3f;
	const float ReelStrikeRangeMeters = 15f;
	const float ChokeReachMeters = 2.5f;
	const float ChokeBreakMeters = 4f;
	const float ChokeThrowMetersPerSecond = 14f;
	const float ThrownHitMeters = 1.2f;
	const float ArmCannonAimSeconds = 6f;
	const float ArmCannonRangeMeters = 35f;
	const float ImpactLandingMinSpeedMeters = 9f;
	/// <summary>Leglock's wind-up before the bola leaves ("slow to charge").</summary>
	const float LeglockWindupSeconds = 0.6f;

	// ── Delayed host actions ────────────────────────────────────────────────────────────────

	readonly List<(double At, Action Run)> _hostDelayed = new();

	void HostAfter( float seconds, Action run ) => _hostDelayed.Add( (Time.NowDouble + Math.Max( 0f, seconds ), run) );

	void TickDelayedHost()
	{
		if ( _hostDelayed.Count == 0 )
			return;

		var now = Time.NowDouble;
		for ( var i = _hostDelayed.Count - 1; i >= 0; i-- )
		{
			if ( now < _hostDelayed[i].At )
				continue;

			var run = _hostDelayed[i].Run;
			_hostDelayed.RemoveAt( i );
			run?.Invoke();
		}
	}

	// ── Move watches (Ram Skull, Upward Slash, Jetblade, Flying Squirrel) ───────────────────

	sealed class MoveWatch
	{
		public AugmentAbility Ability;
		public double HitFrom;
		public double Until;
		public double NextPollAt;
		public Vector3 Dir;
		public float Damage;
		public float StunSeconds;
		public float PushMeters;
		public float UpPushMeters;
		/// <summary>Only what stands in front of the pawn (the uppercut).</summary>
		public bool FrontOnly;
		/// <summary>The move ends on its first hit (the ram, the kick).</summary>
		public bool OneHit;
		public bool Connected;
		public readonly HashSet<GameObject> Hit = new();
	}

	MoveWatch _hostMove;

	void HostBeginMoveWatch( AugmentDefinition def )
	{
		var now = Time.NowDouble;
		var w = new MoveWatch { Ability = def.ResolvedAbility, Dir = HostAimFlatForward(), HitFrom = now };
		switch ( def.ResolvedAbility )
		{
			case AugmentAbility.RamSkull:
				w.Until = now + (def.EffectSeconds > 0f ? def.EffectSeconds : 5f) + 0.3;
				w.Damage = def.Damage > 0f ? def.Damage : 40f;
				w.StunSeconds = 2f;
				w.PushMeters = 8f;
				w.UpPushMeters = 2.5f;
				w.OneHit = true;
				break;
			case AugmentAbility.UpwardSlash:
				w.HitFrom = now + 0.15;
				w.Until = now + 0.65;
				w.Damage = def.Damage > 0f ? def.Damage : 30f;
				w.StunSeconds = 0.6f;
				w.PushMeters = 2f;
				w.UpPushMeters = 7f;
				w.FrontOnly = true;
				break;
			case AugmentAbility.Jetblade:
				w.Until = now + (def.EffectSeconds > 0f ? def.EffectSeconds : 0.7f) + 0.2;
				w.Damage = def.Damage > 0f ? def.Damage : 35f;
				w.StunSeconds = 0.5f;
				w.PushMeters = 6f;
				w.UpPushMeters = 2f;
				w.FrontOnly = true;
				break;
			case AugmentAbility.FlyingSquirrel:
				w.Dir = _hostAimDir;
				w.Until = now + 0.85;
				w.Damage = def.Damage > 0f ? def.Damage : 30f;
				w.StunSeconds = 1f;
				w.PushMeters = 10f;
				w.UpPushMeters = 3f;
				w.OneHit = true;
				break;
		}

		_hostMove = w;
	}

	void TickMoveWatchHost()
	{
		var w = _hostMove;
		if ( w is null )
			return;

		var now = Time.NowDouble;
		if ( now >= w.Until )
		{
			_hostMove = null;
			if ( w.Ability == AugmentAbility.FlyingSquirrel && !w.Connected )
				HostKnockSelfDown( w.Dir );
			return;
		}

		if ( now < w.HitFrom || now < w.NextPollAt )
			return;
		w.NextPollAt = now + MovePollSeconds;

		var center = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.9f );
		var victims = new List<AugmentVictim>();
		HostCollectVictims( center, TerrainWorldUnits.MetersToEngine( MoveReachMeters + (w.FrontOnly ? 0.6f : 0f) ), victims );
		var u = TerrainWorldUnits.MetersToEngine( 1f );
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			if ( w.Hit.Contains( v.Root ) || !HostMayAffect( v.Root ) )
				continue;

			var to = (v.Root.WorldPosition - GameObject.WorldPosition).WithZ( 0f );
			if ( w.FrontOnly && to.LengthSquared > 1e-4f && Vector3.Dot( to.Normal, w.Dir.WithZ( 0f ).Normal ) < 0.2f )
				continue;

			w.Hit.Add( v.Root );
			w.Connected = true;
			HostDamageVictim( v.Root, w.Damage, w.Ability.ToString() );
			var push = w.Dir.WithZ( 0f ).Normal * (w.PushMeters * u) + Vector3.Up * (w.UpPushMeters * u);
			if ( v.Size == TrapSize.Small )
				HostKnockDownVictim( v.Root, push, w.StunSeconds );
			else
				HostStunVictim( v.Root, w.StunSeconds );

			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Spark, v.Root.WorldPosition + Vector3.Up * u,
				v.Root.WorldPosition, u * 0.4f, 0.2f );

			if ( w.OneHit )
			{
				_hostMove = null;
				return;
			}
		}
	}

	/// <summary>Host: put this pawn on the ground (a missed Flying Squirrel), one heavy impact per second like any knock-down.</summary>
	void HostKnockSelfDown( Vector3 dir )
	{
		var animation = Components.Get<PlayerAnimation>();
		if ( animation is null || !animation.HostTakeHeavyImpactCooldown( Time.NowDouble ) )
			return;

		var u = TerrainWorldUnits.MetersToEngine( 1f );
		var push = dir.WithZ( 0f ).Normal * (4f * u) + Vector3.Up * u;
		animation.HostKnockDown( push, GameObject.WorldPosition + Vector3.Up * (1.1f * u) );
	}

	// ── Reel-Strike ─────────────────────────────────────────────────────────────────────────

	void HostReelStrike( AugmentDefinition def )
	{
		var target = FindGazeTarget( _hostAimOrigin, _hostAimDir, IsLivingCreatureOrPlayer );
		if ( target is null || !HostMayAffect( target ) )
			return;

		var u = TerrainWorldUnits.MetersToEngine( 1f );
		var range = def.RangeMeters > 0f ? def.RangeMeters : ReelStrikeRangeMeters;
		var offset = GameObject.WorldPosition - target.WorldPosition;
		if ( offset.Length > range * u )
			return;

		// The line snaps tight and yanks it in: a body that can ragdoll flies to you, anything else is pinned.
		var flat = offset.WithZ( 0f );
		var stopShort = Math.Max( 0f, flat.Length - 1.2f * u );
		var pull = flat.LengthSquared > 1e-4f ? flat.Normal * (stopShort / 0.45f) + Vector3.Up * (3.5f * u) : Vector3.Up * (3f * u);
		HostKnockDownVictim( target, pull, 0.8f );
		RpcAugmentFx( (byte)AugmentFxKind.Beam, (byte)AugmentFxColor.Steel, ChestWorldPosition(),
			target.WorldPosition + Vector3.Up * u, 0f, 0.45f );

		var damage = def.Damage > 0f ? def.Damage : 25f;
		HostAfter( 0.5f, () =>
		{
			if ( target is null || !target.IsValid() )
				return;
			if ( Vector3.DistanceBetween( target.WorldPosition, GameObject.WorldPosition ) > 3.5f * u )
				return;

			HostDamageVictim( target, damage, "reel_strike" );
			HostStunVictim( target, 0.5f );
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Spark, target.WorldPosition + Vector3.Up * u,
				target.WorldPosition, u * 0.4f, 0.2f );
		} );
	}

	// ── Choke Hold ──────────────────────────────────────────────────────────────────────────

	/// <summary>Host-authored: holding a creature by the throat (the owner's click throws it).</summary>
	[Sync( SyncFlags.FromHost )] public bool ChokeHolding { get; private set; }

	GameObject _hostChokeTarget;
	double _hostChokeUntil;
	double _hostChokeNextPinAt;

	sealed class ThrownBody
	{
		public GameObject Root;
		public Vector3 Dir;
		public double Until;
		public readonly HashSet<GameObject> Hit = new();
	}

	readonly List<ThrownBody> _hostThrown = new();

	void HostChokeHold( AugmentDefinition def )
	{
		if ( ChokeHolding )
			return;

		var victims = new List<AugmentVictim>();
		HostCollectVictims( ChestWorldPosition(), TerrainWorldUnits.MetersToEngine( ChokeReachMeters ), victims, includePlayers: false );
		var forward = HostAimFlatForward();
		GameObject best = null;
		var bestDot = 0.3f;
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			if ( v.Size != TrapSize.Small || !HostMayAffect( v.Root ) )
				continue;

			var to = (v.Root.WorldPosition - GameObject.WorldPosition).WithZ( 0f );
			var dot = to.LengthSquared > 1e-4f ? Vector3.Dot( to.Normal, forward ) : 1f;
			if ( dot <= bestDot )
				continue;

			bestDot = dot;
			best = v.Root;
		}

		if ( best is null )
			return;

		_hostChokeTarget = best;
		_hostChokeUntil = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 3f);
		_hostChokeNextPinAt = 0;
		ChokeHolding = true;
	}

	void TickChokeHost()
	{
		var now = Time.NowDouble;
		if ( ChokeHolding )
		{
			var t = _hostChokeTarget;
			var alive = t is not null && t.IsValid() && t.Components.Get<EntityVitals>() is { IsDead: false };
			var near = alive && Vector3.DistanceBetween( t.WorldPosition, GameObject.WorldPosition ) <= TerrainWorldUnits.MetersToEngine( ChokeBreakMeters );
			if ( !alive || !near || now >= _hostChokeUntil )
			{
				// "can hold for 3s before they break loose".
				ChokeHolding = false;
				_hostChokeTarget = null;
			}
			else if ( now >= _hostChokeNextPinAt )
			{
				_hostChokeNextPinAt = now + 0.2;
				HostStunVictim( t, 0.35f );
				RpcAugmentFx( (byte)AugmentFxKind.Beam, (byte)AugmentFxColor.Steel, ChestWorldPosition(),
					t.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.4f ), 0f, 0.22f );
			}
		}

		if ( _hostThrown.Count == 0 )
			return;

		var hitRadius = TerrainWorldUnits.MetersToEngine( ThrownHitMeters );
		for ( var i = _hostThrown.Count - 1; i >= 0; i-- )
		{
			var thrown = _hostThrown[i];
			if ( thrown.Root is null || !thrown.Root.IsValid() || now >= thrown.Until )
			{
				_hostThrown.RemoveAt( i );
				continue;
			}

			// Whatever the flying body crashes into goes down with it.
			var victims = new List<AugmentVictim>();
			HostCollectVictims( thrown.Root.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.6f ), hitRadius, victims, includePlayers: false );
			for ( var k = 0; k < victims.Count; k++ )
			{
				var v = victims[k];
				if ( v.Root == thrown.Root || v.Size != TrapSize.Small || !thrown.Hit.Add( v.Root ) || !HostMayAffect( v.Root ) )
					continue;

				var u = TerrainWorldUnits.MetersToEngine( 1f );
				HostDamageVictim( v.Root, 10f, "choke_hold" );
				HostKnockDownVictim( v.Root, thrown.Dir * (ChokeThrowMetersPerSecond * 0.6f * u) + Vector3.Up * (2f * u), 1.5f );
			}
		}
	}

	/// <summary>Owner: is there a medium or small creature within reach in front to grab? (No cost for an empty grab.)</summary>
	bool OwnerHasChokeTarget()
	{
		var controller = Components.Get<PlayerController>();
		var yaw = controller is not null && controller.IsValid() ? controller.EyeAngles.yaw : GameObject.WorldRotation.Yaw();
		var contacts = new List<ChargeContact>();
		CollectChargeContacts( Scene, GameObject, GameObject.WorldPosition, Rotation.FromYaw( yaw ).Forward, ChokeReachMeters, contacts );
		for ( var i = 0; i < contacts.Count; i++ )
		{
			if ( !contacts[i].IsPlayer && contacts[i].Size == TrapSize.Small )
				return true;
		}

		ShowAugmentNotice( "Get close to a medium or small creature to grab it" );
		return false;
	}

	/// <summary>Owner: throw the held creature along the crosshair.</summary>
	void OwnerChokeThrow()
	{
		ResolveOwnerAim( out var origin, out var dir );
		if ( HasHostAuthority )
		{
			HostSetAim( origin, dir );
			HostChokeThrow();
		}
		else
			RpcHostChokeThrow( origin, dir );
	}

	[Rpc.Host]
	void RpcHostChokeThrow( Vector3 aimOrigin, Vector3 aimDir )
	{
		if ( !AcceptsOwnerRpc() )
			return;

		HostSetAim( aimOrigin, aimDir );
		HostChokeThrow();
	}

	void HostChokeThrow()
	{
		if ( !ChokeHolding || _hostChokeTarget is null || !_hostChokeTarget.IsValid() )
			return;

		var target = _hostChokeTarget;
		ChokeHolding = false;
		_hostChokeTarget = null;

		var u = TerrainWorldUnits.MetersToEngine( 1f );
		var dir = _hostAimDir.LengthSquared > 1e-6f ? _hostAimDir.Normal : HostAimFlatForward();
		var push = dir * (ChokeThrowMetersPerSecond * u) + Vector3.Up * (4f * u);
		HostDamageVictim( target, 10f, "choke_hold" );
		HostKnockDownVictim( target, push, 2f );
		var thrown = new ThrownBody { Root = target, Dir = dir.WithZ( 0f ).Normal, Until = Time.NowDouble + 1.5 };
		thrown.Hit.Add( target );
		_hostThrown.Add( thrown );
	}

	// ── Leglock ─────────────────────────────────────────────────────────────────────────────

	void HostLeglock( AugmentDefinition def )
	{
		// "slow to charge": the kick winds up, then the bola flies straight and fast.
		var windup = LeglockWindupSeconds;
		var speed = SpeedUnits( def, 50f );
		var snare = def.EffectSeconds > 0f ? def.EffectSeconds : 3f;
		var damage = def.Damage;
		HostAfter( windup, () =>
		{
			var from = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.7f )
			           + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 0.5f );
			var dir = (HostAimPoint( AugmentAimRangeMeters, out _ ) - from).Normal;
			var p = HostLaunchProjectile( from, dir * speed, 1.5f );
			p.SnareSeconds = snare;
			p.Damage = damage;
			p.RadiusUnits = TerrainWorldUnits.MetersToEngine( 0.25f );
			p.Color = AugmentFxColor.Steel;
			p.VisualSize = 3f;
			p.Kind = "leglock";
		} );
	}

	// ── Arm Cannon (owner aim mode, host mortar) ────────────────────────────────────────────

	double _armCannonAimUntil;

	/// <summary>Owner: an aim mode wants the next left click (Arm Cannon aiming, or a Choke Hold in hand).</summary>
	public bool OwnerHasAimMode => Time.NowDouble < _armCannonAimUntil || ChokeHolding;

	/// <summary>Owner: the left click an aim mode ate (<c>PlayerMovement.TickAugmentAimClicks</c>).</summary>
	public void OwnerAimModeClick()
	{
		if ( ChokeHolding )
		{
			OwnerChokeThrow();
			return;
		}

		if ( Time.NowDouble < _armCannonAimUntil && TryGetActiveDefinition( AugmentAbility.ArmCannon, out var def ) )
			OwnerTryActivate( def.Id );
	}

	/// <summary>Owner, from <see cref="ApplyOwnerEffect"/>: the first press aims (free), the click (or a second press) fires.</summary>
	bool OwnerArmCannonPress()
	{
		if ( Time.NowDouble < _armCannonAimUntil )
		{
			_armCannonAimUntil = 0;
			return true;
		}

		_armCannonAimUntil = Time.NowDouble + ArmCannonAimSeconds;
		ShowAugmentNotice( "Arm Cannon: left click to fire" );
		return false;
	}

	/// <summary>Where a mortar launched from <paramref name="from"/> at <paramref name="target"/> starts and how fast (shared by the preview and the host).</summary>
	static Vector3 MortarVelocity( Vector3 from, Vector3 target, float gravity, out float flightSeconds )
	{
		var flat = (target - from).WithZ( 0f ).Length;
		flightSeconds = Math.Clamp( TerrainWorldUnits.EngineToMeters( flat ) / 14f, 0.7f, 2.6f );
		var t = flightSeconds;
		var d = target - from;
		return new Vector3( d.x / t, d.y / t, (d.z + 0.5f * gravity * t * t) / t );
	}

	Vector3 MortarMuzzle() =>
		GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.8f );

	/// <summary>Owner, every frame while aiming: the arc and the blast zone where it would land.</summary>
	void TickArmCannonAimOwner()
	{
		if ( Time.NowDouble >= _armCannonAimUntil )
			return;

		if ( !TryGetActiveDefinition( AugmentAbility.ArmCannon, out var def ) )
		{
			_armCannonAimUntil = 0;
			return;
		}

		ResolveOwnerAim( out var origin, out var dir );
		var range = TerrainWorldUnits.MetersToEngine( def.RangeMeters > 0f ? def.RangeMeters : ArmCannonRangeMeters );
		var tr = Scene.Trace.Ray( origin, origin + dir * range ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "buildpreview" ).Run();
		var target = tr.Hit ? tr.HitPosition : origin + dir * range;
		var from = MortarMuzzle();
		var velocity = MortarVelocity( from, target, DartGravity, out var flight );

		var color = new Color( 1f, 0.6f, 0.2f );
		var prev = from;
		const int steps = 16;
		for ( var i = 1; i <= steps; i++ )
		{
			var t = flight * i / steps;
			var point = from + velocity * t + Vector3.Down * (0.5f * DartGravity * t * t);
			DebugOverlay.Line( prev, point, color, 0f );
			prev = point;
		}

		DrawRing( target + Vector3.Up * 2f, TerrainWorldUnits.MetersToEngine( def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 3f ), color, 0f );
	}

	void HostArmCannon( AugmentDefinition def )
	{
		var target = HostAimPoint( def.RangeMeters > 0f ? def.RangeMeters : ArmCannonRangeMeters, out _ );
		var from = MortarMuzzle();
		var velocity = MortarVelocity( from, target, DartGravity, out var flight );
		var p = HostLaunchProjectile( from, velocity, flight + 1.5f );
		p.Gravity = DartGravity;
		p.Damage = def.Damage > 0f ? def.Damage : 35f;
		p.SplashMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 3f;
		p.StunSeconds = 0.5f;
		p.Color = AugmentFxColor.Fire;
		p.VisualSize = 4f;
		p.Kind = "arm_cannon";
	}

	// ── Impact Landing ──────────────────────────────────────────────────────────────────────

	/// <summary>Owner: a landing <c>PlayerMovement</c> measured (<see cref="PlayerVitals.OwnerReportFallImpact"/>).</summary>
	public void OwnerNoteLanding( float impactSpeedMeters )
	{
		if ( !IsLocalManagingClient() || !TryGetActiveDefinition( AugmentAbility.ImpactLanding, out var def ) )
			return;

		var min = def.SpeedMeters > 0f ? def.SpeedMeters : ImpactLandingMinSpeedMeters;
		if ( !float.IsFinite( impactSpeedMeters ) || impactSpeedMeters < min )
			return;

		if ( def.StrataPerUse > 0f && StrataCharge + 1e-3f < def.StrataPerUse )
			return;

		if ( HasHostAuthority )
			HostImpactLanding( impactSpeedMeters );
		else
		{
			OwnerPredictStrataSpend( def.StrataPerUse );
			RpcHostImpactLanding( impactSpeedMeters );
		}
	}

	[Rpc.Host]
	void RpcHostImpactLanding( float impactSpeedMeters )
	{
		if ( !AcceptsOwnerRpc() )
			return;

		HostImpactLanding( impactSpeedMeters );
	}

	void HostImpactLanding( float impactSpeedMeters )
	{
		if ( !TryGetActiveDefinition( AugmentAbility.ImpactLanding, out var def ) )
			return;
		if ( !HostTryConsumePassiveCooldown( AugmentAbility.ImpactLanding ) )
			return;
		if ( !HostTrySpendStrataAmount( def.StrataPerUse ) )
			return;

		var min = def.SpeedMeters > 0f ? def.SpeedMeters : ImpactLandingMinSpeedMeters;
		// Harder landings throw a little further.
		var radius = (def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 3f) * Math.Clamp( impactSpeedMeters / Math.Max( 1f, min ), 1f, 1.6f );
		var center = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.5f );
		var victims = new List<AugmentVictim>();
		HostCollectVictims( center, TerrainWorldUnits.MetersToEngine( radius ), victims );
		var u = TerrainWorldUnits.MetersToEngine( 1f );
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			if ( !HostMayAffect( v.Root ) )
				continue;

			HostDamageVictim( v.Root, def.Damage > 0f ? def.Damage : 20f, "impact_landing" );
			var away = (v.Root.WorldPosition - GameObject.WorldPosition).WithZ( 0f );
			if ( v.Size == TrapSize.Small )
				HostKnockDownVictim( v.Root, (away.LengthSquared > 1e-4f ? away.Normal : Vector3.Forward) * (5f * u) + Vector3.Up * (2.5f * u), 1f );
			else
				HostStunVictim( v.Root, def.EffectSeconds > 0f ? def.EffectSeconds : 1f );
		}

		RpcAugmentFx( (byte)AugmentFxKind.Ring, (byte)AugmentFxColor.Steel, GameObject.WorldPosition + Vector3.Up * 3f, center,
			TerrainWorldUnits.MetersToEngine( radius ), 0.35f );
	}
}
