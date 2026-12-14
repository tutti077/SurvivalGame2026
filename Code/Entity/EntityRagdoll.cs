using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Ragdoll for humanoid AI entities on big hits only (Mark 2026-12-02, T-029: "Only big hits can make them rag doll. Hit by
/// vehicle, hit by really heavy objects (tree falling on them), special attacks"). Authored on the entity root next to a
/// disabled <see cref="ModelPhysics"/> on the Body child (scavT1, bossT1); animals carry none - their models have no physics
/// shapes, so a vehicle or a tree only hurts them. Players ragdoll through <see cref="PlayerAnimation"/>
/// (<c>PlayerAnimation.Ragdoll.cs</c>); the static hit entries here route a player victim there.
/// <list type="bullet">
/// <item>Knock-down (host): the root colliders, locomotion and nav agent switch off, the brain stands down
/// (<see cref="IsDown"/>), the body's bones go to <see cref="ModelPhysics"/> with the hit's velocity, and every peer turns its
/// copy on (<see cref="RpcSetDown"/>; the engine streams the body transforms). The root follows the pelvis over the ground so
/// the health bar and nav stay with the body.</item>
/// <item>Getting up: after <see cref="DownSeconds"/> an alive entity snaps back to its animated pose where the pelvis lies
/// and the AI resumes. Dead: the limp corpse stays <see cref="CorpseSeconds"/>, then the brain's destroy runs.</item>
/// <item>Weapon push (the Downward Strike, the surviving overhead special): <see cref="RagdollWeaponPush"/> decides when the
/// body goes limp - the moment the striker's blade path reaches it - and keeps pushing the bones near the blade.</item>
/// </list>
/// </summary>
[Title( "Entity Ragdoll" )]
public sealed class EntityRagdoll : Component
{
	/// <summary>The Body child's ragdoll, authored disabled (Model = the body model, Renderer = the Body renderer).</summary>
	[Property] public ModelPhysics Physics { get; set; }

	[Property, Title( "Down (s)" ), Range( 0.5f, 10f )] public float DownSeconds { get; set; } = 3f;

	[Property, Title( "Corpse stays (s)" ), Range( 0f, 30f )] public float CorpseSeconds { get; set; } = 5f;

	/// <summary>Never more than this many limp AI bodies at once (perf target 5 ms): past it a big hit only hurts.</summary>
	const int MaxConcurrent = 8;
	/// <summary>One victim takes one heavy impact per this long (a vehicle grinding over a body reports every contact).</summary>
	public const double ImpactCooldownSeconds = 1.0;
	const float RootFollowIntervalSeconds = 0.1f;

	static readonly HashSet<EntityRagdoll> _active = new();

	/// <summary>Host: limp right now (the brain stands down while this is true).</summary>
	public bool IsDown { get; private set; }

	/// <summary>Host: limp, or armed to go limp when a special's blade reaches it.</summary>
	public bool IsDownOrPending => IsDown || _push.IsArmed;

	double _downUntil;
	double _destroyAt = double.PositiveInfinity;
	double _lastImpactAt = double.NegativeInfinity;
	double _nextRootFollowAt;
	readonly List<Collider> _disabledColliders = new();
	bool _locomotionWasEnabled;
	bool _agentWasEnabled;
	readonly RagdollWeaponPush _push = new();

	bool IsHostAuthority => GameObject.Network is not { Active: true } || Networking.IsHost;

	/// <summary>
	/// Host: a big hit from a vehicle or a heavy falling object. Finds the AI entity or player under
	/// <paramref name="hitObject"/>, knocks it down when it can ragdoll, then deals <paramref name="damage"/> through its
	/// <see cref="DamageReceiver"/>. One impact per victim per second. <paramref name="velocity"/> is the hitter's velocity in
	/// engine units.
	/// </summary>
	public static bool HostHeavyImpact( GameObject hitObject, Component attacker, float damage, Vector3 velocity, Vector3 point, string kind )
	{
		if ( hitObject is null || !hitObject.IsValid() )
			return false;
		if ( hitObject.Network is { Active: true } && !Networking.IsHost )
			return false;

		var root = hitObject.Root ?? hitObject;
		var receiver = root.Components.Get<DamageReceiver>( FindMode.EverythingInSelfAndDescendants );
		var now = Time.NowDouble;
		bool knocked;

		var playerVitals = root.Components.Get<PlayerVitals>();
		if ( playerVitals is not null && playerVitals.Enabled )
		{
			if ( playerVitals.CurrentHealth <= 0.001f || receiver is null )
				return false;
			var animation = root.Components.Get<PlayerAnimation>();
			if ( animation is null || !animation.HostTakeHeavyImpactCooldown( now ) )
				return false;

			// Damage first: a death respawns the pawn at once, so only a survivor goes limp.
			float playerDealt;
			using ( PlaytestLog.Kind( kind ) )
				playerDealt = receiver.TakeDamage( damage, attacker );
			knocked = playerVitals.CurrentHealth > 0.001f && animation.HostKnockDown( velocity, point );
			Log.Info( $"[Ragdoll] {root.Name}: {kind} for {playerDealt:0.#} at {TerrainWorldUnits.EngineToMeters( velocity.Length ):0.#} m/s"
			          + (knocked ? ", knocked down" : "") );
			return true;
		}
		else
		{
			var vitals = root.Components.Get<EntityVitals>();
			if ( vitals is null || !vitals.IsValid() || vitals.IsDead )
				return false;

			var ragdoll = root.Components.Get<EntityRagdoll>();
			if ( ragdoll is not null )
			{
				if ( now < ragdoll._lastImpactAt + ImpactCooldownSeconds )
					return false;
				ragdoll._lastImpactAt = now;
				ragdoll.HostKnockDown( velocity, point );
				knocked = ragdoll.IsDown;
			}
			else if ( !HostAnimalImpactAllowed( root, now ) )
				return false;
			else
				knocked = false;

			if ( receiver is null )
			{
				float direct;
				using ( PlaytestLog.Kind( kind ) )
					direct = vitals.ApplyDamage( damage, attacker );
				Log.Info( $"[Ragdoll] {root.Name}: {kind} for {direct:0.#} at {TerrainWorldUnits.EngineToMeters( velocity.Length ):0.#} m/s" );
				return true;
			}
		}

		float dealt;
		using ( PlaytestLog.Kind( kind ) )
			dealt = receiver.TakeDamage( damage, attacker );

		Log.Info( $"[Ragdoll] {root.Name}: {kind} for {dealt:0.#} at {TerrainWorldUnits.EngineToMeters( velocity.Length ):0.#} m/s"
		          + (knocked ? ", knocked down" : "") );
		return true;
	}

	/// <summary>
	/// Every live AI entity (scav, boss, animal) or player whose body overlaps <paramref name="hitter"/>'s box — its
	/// <paramref name="localBounds"/> grown by <paramref name="padUnits"/>, in its own space — and that the hitter meets at
	/// <paramref name="minSpeedUnits"/> or faster goes to <paramref name="onHit"/> (root, hitter velocity there, point); the
	/// host turns it into <see cref="HostHeavyImpact"/>. Moving rigidbodies pass straight through a standing entity (its
	/// capsule is on a kinematic body and makes no contact), so vehicles and falling trees use this overlap instead of
	/// collision events; callers run it only while they are moving that fast. A pawn riding the hitter (seated: it shares
	/// the root; standing on its deck) is never its victim.
	/// </summary>
	public static void SweepCreatures( GameObject hitter, BBox localBounds, float padUnits, Func<Vector3, Vector3> velocityAt,
		float minSpeedUnits, Action<GameObject, Vector3, Vector3> onHit )
	{
		if ( hitter is null || !hitter.IsValid() || !hitter.Scene.IsValid() )
			return;

		var world = hitter.WorldTransform;
		var grown = localBounds.Grow( padUnits );
		var area = grown.Transform( world );
		_sweepSeen.Clear();
		foreach ( var go in hitter.Scene.FindInPhysics( area ) )
		{
			if ( go is null || !go.IsValid() )
				continue;
			var root = go.Root ?? go;
			if ( root == hitter.Root || !_sweepSeen.Add( root ) )
				continue;
			if ( !IsLiveCreature( root ) )
				continue;
			// A player standing on the hitter (the hover platform's deck) rides it.
			if ( root.Components.Get<PlayerController>() is { GroundObject: { } ground } && (ground.Root ?? ground) == hitter.Root )
				continue;

			// Feet, waist and head of the standing body: inside the hitter's box, and one of the hitter's own colliders
			// within reach of it (a falling crown's box covers the ground under its leaves long before they arrive).
			var hit = false;
			var point = root.WorldPosition;
			var reach = Math.Max( 24f, padUnits );
			for ( var i = 0; i < 3 && !hit; i++ )
			{
				point = root.WorldPosition + Vector3.Up * (30f * i);
				hit = grown.Contains( world.PointToLocal( point ) ) && HitterColliderNear( hitter, point, reach );
			}
			if ( !hit )
				continue;

			var velocity = velocityAt( point );
			if ( velocity.Length < minSpeedUnits )
				continue;

			onHit( root, velocity, point );
		}
	}

	static readonly HashSet<GameObject> _sweepSeen = new();

	static bool IsLiveCreature( GameObject root )
	{
		if ( root.Components.Get<EntityVitals>() is { IsDead: false } )
			return true;
		return root.Components.Get<PlayerVitals>() is { Enabled: true, CurrentHealth: > 0.001f };
	}

	static bool HitterColliderNear( GameObject hitter, Vector3 point, float reach )
	{
		foreach ( var go in hitter.Scene.FindInPhysics( BBox.FromPositionAndSize( point, reach * 2f ) ) )
		{
			if ( go is not null && go.IsValid() && (go.Root ?? go) == hitter.Root )
				return true;
		}

		return false;
	}

	// Animals have no ragdoll, so their per-victim cooldown lives here.
	static readonly Dictionary<GameObject, double> _animalImpactAt = new();

	static bool HostAnimalImpactAllowed( GameObject root, double now )
	{
		if ( _animalImpactAt.TryGetValue( root, out var at ) && now < at + ImpactCooldownSeconds )
			return false;
		if ( _animalImpactAt.Count > 64 )
			_animalImpactAt.Clear();
		_animalImpactAt[root] = now;
		return true;
	}

	/// <summary>
	/// Host, from the Downward Strike's landing: <paramref name="victimRoot"/> goes limp when <paramref name="striker"/>'s blade
	/// path reaches it and is pushed along by the blade until the swing ends (an AI body here; a player's on its owning
	/// machine, <see cref="PlayerAnimation.HostArmWeaponPush"/>). Call before the damage, so a killing blow keeps its corpse.
	/// False when the victim cannot ragdoll.
	/// </summary>
	public static bool HostArmWeaponPush( GameObject victimRoot, PlayerCombat striker, byte attackType )
	{
		if ( victimRoot is null || !victimRoot.IsValid() || striker is null || !striker.IsValid() )
			return false;

		if ( victimRoot.Components.Get<PlayerVitals>() is { Enabled: true } )
			return victimRoot.Components.Get<PlayerAnimation>()?.HostArmWeaponPush( striker, attackType ) ?? false;

		var ragdoll = victimRoot.Components.Get<EntityRagdoll>();
		if ( ragdoll is null || !ragdoll.IsHostAuthority || ragdoll.Physics is null )
			return false;
		if ( !ragdoll.IsDown && _active.Count >= MaxConcurrent )
			return false;

		var now = Time.NowDouble;
		ragdoll._push.Arm( striker, attackType, now );
		ragdoll._lastImpactAt = now;
		// The brain stands down from the slam on: the blade is already on its way.
		Components_StopAi( ragdoll, ragdoll._push.TotalSeconds + ragdoll.DownSeconds );
		return true;
	}

	/// <summary>Host, from the brain's death: true when this body keeps its limp corpse and destroys itself later.</summary>
	public bool HostHoldCorpse()
	{
		if ( !IsHostAuthority || !IsDownOrPending )
			return false;

		_destroyAt = Time.NowDouble + Math.Max( 0f, CorpseSeconds ) + (IsDown ? 0f : _push.TotalSeconds);
		return true;
	}

	/// <summary>Host: go limp now with <paramref name="velocity"/> (engine units) on the bones, strongest near <paramref name="point"/>.</summary>
	public void HostKnockDown( Vector3 velocity, Vector3 point )
	{
		if ( !IsHostAuthority || Physics is null || !Physics.IsValid() )
			return;

		var now = Time.NowDouble;
		_downUntil = Math.Max( _downUntil, now + Math.Max( 0.5f, DownSeconds ) );
		if ( IsDown )
		{
			RagdollWeaponPush.AddImpactVelocity( Physics, velocity, point );
			return;
		}

		if ( _active.Count >= MaxConcurrent )
			return;

		IsDown = true;
		_active.Add( this );
		Components_StopAi( this, DownSeconds );

		// The standing body's own colliders would fight the bones; the bones carry the hits while it is down.
		_disabledColliders.Clear();
		foreach ( var col in Components.GetAll<Collider>( FindMode.EnabledInSelfAndDescendants ) )
		{
			if ( col.GameObject.Flags.Contains( GameObjectFlags.PhysicsBone ) )
				continue;
			col.Enabled = false;
			_disabledColliders.Add( col );
		}

		var locomotion = Components.Get<EntityLocomotion>();
		_locomotionWasEnabled = locomotion is { Enabled: true };
		if ( locomotion is not null )
			locomotion.Enabled = false;

		var agent = Components.Get<NavMeshAgent>();
		_agentWasEnabled = agent is { Enabled: true };
		if ( agent is not null )
		{
			agent.Stop();
			agent.Enabled = false;
		}

		RagdollWeaponPush.BeginPhysics( Physics );
		RagdollWeaponPush.AddImpactVelocity( Physics, velocity, point );
		_nextRootFollowAt = now;
		RpcSetDown( true );
	}

	static void Components_StopAi( EntityRagdoll ragdoll, float seconds )
	{
		var combat = ragdoll.Components.Get<EntityCombat>();
		combat?.ResetCycle();
		combat?.HostOnStunned( seconds );
	}

	/// <summary>Every peer: a proxy turns its copy of the ragdoll on / off (the host already did its own).</summary>
	[Rpc.Broadcast]
	void RpcSetDown( bool down )
	{
		if ( !IsProxy || Physics is null || !Physics.IsValid() )
			return;
		if ( down )
		{
			Physics.IgnoreRoot = true;
			Physics.Enabled = true;
		}
		else
			RagdollWeaponPush.EndPhysics( Physics );
	}

	protected override void OnFixedUpdate()
	{
		if ( !IsHostAuthority )
			return;

		var now = Time.NowDouble;
		if ( _push.IsArmed )
			_push.Tick( now, Scene.FixedDelta, Physics, IsDown, WorldPosition, ( v, p ) =>
			{
				HostKnockDown( v, p );
				return IsDown;
			} );

		if ( now >= _destroyAt )
		{
			_destroyAt = double.PositiveInfinity;
			_push.Clear();
			HostEnd();
			GameObject.Destroy();
			return;
		}

		if ( !IsDown )
			return;

		if ( now >= _nextRootFollowAt )
		{
			_nextRootFollowAt = now + RootFollowIntervalSeconds;
			FollowPelvis();
		}

		var vitals = Components.Get<EntityVitals>();
		if ( vitals is { IsDead: true } )
			return;

		if ( now >= _downUntil && !_push.IsArmed )
			HostGetUp();
	}

	/// <summary>The root (health bar, nav anchor, network position) stands on the ground under the pelvis.</summary>
	void FollowPelvis()
	{
		WorldPosition = GroundUnderPelvis( Physics, GameObject );
	}

	/// <summary>The ground under a limp body's centre of mass (a downward trace that skips the body and other pawns).</summary>
	public static Vector3 GroundUnderPelvis( ModelPhysics physics, GameObject owner )
	{
		var pelvis = physics.MassCenter;
		var from = pelvis + Vector3.Up * 20f;
		var tr = owner.Scene.Trace.Ray( from, pelvis - Vector3.Up * TerrainWorldUnits.MetersToEngine( 2.5f ) )
			.IgnoreGameObjectHierarchy( owner )
			.WithoutTags( "player", "enemy", "trigger" )
			.Run();
		return tr.Hit ? tr.HitPosition : pelvis - Vector3.Up * 36f;
	}

	void HostGetUp()
	{
		FollowPelvis();
		HostEnd();

		// Both were switched off at the knock-down: a plain Get would not find them.
		var locomotion = Components.Get<EntityLocomotion>( FindMode.EverythingInSelf );
		if ( locomotion is not null && _locomotionWasEnabled )
		{
			locomotion.Enabled = true;
			locomotion.SyncAgentFromRoot();
		}

		var agent = Components.Get<NavMeshAgent>( FindMode.EverythingInSelf );
		if ( agent is not null && _agentWasEnabled )
		{
			agent.Enabled = true;
			agent.SetAgentPosition( WorldPosition );
		}

		Components.Get<EntityBrain>()?.RequestImmediateRepath();
		Log.Info( $"[Ragdoll] {GameObject.Name}: got up" );
	}

	void HostEnd()
	{
		if ( !IsDown )
			return;
		IsDown = false;
		_active.Remove( this );
		RagdollWeaponPush.EndPhysics( Physics );
		foreach ( var col in _disabledColliders )
		{
			if ( col is not null && col.IsValid() )
				col.Enabled = true;
		}
		_disabledColliders.Clear();
		RpcSetDown( false );
	}

	protected override void OnDestroy()
	{
		_active.Remove( this );
	}
}
