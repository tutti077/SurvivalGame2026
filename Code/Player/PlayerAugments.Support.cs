using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Support and utility augments from Mark's AugmentsList sheet (2026-12-28). Host side unless noted.
/// <list type="bullet">
/// <item><b>Healing Touch</b> (Hand / Front, utility): "activate it and just bump into other players in your party, lasts 10
/// seconds" - "20 per heal, 0 to activate the mode" (<see cref="AugmentDefinition.StrataPerUse"/>).</item>
/// <item><b>Healing Fingers</b> (Hand / Fingers, passive): "Touching another player gives them a small heal" - 15 strata a heal.</item>
/// <item><b>Repair Drone</b> (Torso / Back): "a drone to follow a teammate that will apply 5 p/s heals for 10s" - the
/// teammate under the crosshair, else yourself.</item>
/// <item><b>Arc Shield</b> (Torso / Back): "a large spherical shield for your whole team" - a dome where you stand; blows and
/// shots from outside on a player inside are soaked by the dome (<see cref="HostShieldAbsorbs"/>) until it breaks or ends.</item>
/// <item><b>Bastion</b> (Legs / Calves, utility): a wall in front of you, <see cref="AugmentBarrier"/>.</item>
/// <item><b>Strata Generator</b> (Torso / Back, utility): a small one-hit box; players near it recharge strata 10% faster.</item>
/// <item><b>Cover Fire</b> (Arm / Shoulders, utility): "check their inventory while SOMETHING covers them from 360 degrees.
/// Lasts 20s or if player moves turned off" - a turret orbits you and shoots the nearest enemy.</item>
/// <item><b>Slip Stream</b> (Legs / Calves, utility): "run 20% faster and generate a 10m slipstream behind your player for
/// teammates" - <see cref="SlipStreamSprintScale"/>, read by <c>PlayerMovement</c>.</item>
/// <item><b>Recall</b> (Legs / Ankle, utility): "First activation sets down position, Second activation recalls you to that
/// position ... should stick to the skiff/barge".</item>
/// <item><b>Holodex</b> (Head / Eye, utility toggle, owner only): "scanner showing information about targets".</item>
/// </list>
/// </summary>
public sealed partial class PlayerAugments
{
	const float TouchReachMeters = 1.3f;
	const double TouchHealPerTargetSeconds = 2.0;
	const double FingersHealPerTargetSeconds = 5.0;
	const float RepairDroneTickSeconds = 1f;
	const float CoverFireMoveToleranceMeters = 0.75f;
	const float CoverFireShotSeconds = 0.5f;
	const float CoverFireOrbitMeters = 1.2f;
	const float SlipStreamLengthMeters = 10f;
	const float SlipStreamLaneMeters = 2f;
	const float HolodexRangeMeters = 30f;

	// ── Strata per use / per second ─────────────────────────────────────────────────────────

	/// <summary>Host: take <paramref name="amount"/> strata (a heal, a second of a drain). False when the charge cannot pay.</summary>
	bool HostTrySpendStrataAmount( float amount )
	{
		if ( !HasHostAuthority || !HasStrataBattery )
			return false;
		if ( amount <= 0f )
			return true;
		if ( _hostStrata + 1e-3f < amount )
			return false;

		_hostStrata = Math.Max( 0f, _hostStrata - amount );
		PushStrataSync( force: true );
		return true;
	}

	double _drainSentAt;
	float _drainPending;

	/// <summary>
	/// Owner, every frame: toggles with a <see cref="AugmentDefinition.StrataPerSecond"/> drain pay for the time they are on
	/// (Mark's sheet: Thermal Eye "2 p/s", Holodex "1 p/s"); an empty charge switches them off.
	/// </summary>
	void TickStrataDrainsOwner( float dt )
	{
		if ( dt <= 0f )
			return;

		var now = Time.NowDouble;
		foreach ( var (id, state) in _triggerStates )
		{
			if ( !state.On || !AugmentCatalog.TryGet( id, out var def ) || def.StrataPerSecond <= 0f )
				continue;

			if ( StrataCharge <= 0.05f )
			{
				state.On = false;
				state.CooldownUntil = now + def.ResolvedCooldownSeconds;
				ShowAugmentNotice( $"{def.DisplayName} ran out of strata" );
				continue;
			}

			_drainPending += def.StrataPerSecond * dt;
		}

		if ( _drainPending <= 0f || now - _drainSentAt < 0.5 )
			return;

		var amount = _drainPending;
		_drainPending = 0f;
		_drainSentAt = now;
		if ( HasHostAuthority )
			HostTrySpendStrataAmount( Math.Min( amount, StrataCharge ) );
		else
		{
			OwnerPredictStrataSpend( amount );
			RpcHostDrainStrata( amount );
		}
	}

	[Rpc.Host]
	void RpcHostDrainStrata( float amount )
	{
		if ( !AcceptsOwnerRpc() || amount <= 0f )
			return;

		// Never more than a few seconds of the dearest drain at once (the owner sends twice a second).
		HostTrySpendStrataAmount( Math.Min( Math.Min( amount, 20f ), _hostStrata ) );
	}

	// ── Healing Touch / Healing Fingers ─────────────────────────────────────────────────────

	double _hostTouchUntil;
	double _hostTouchNextPollAt;
	readonly Dictionary<GameObject, double> _hostTouchHealedAt = new();

	void HostBeginHealingTouch( AugmentDefinition def ) =>
		_hostTouchUntil = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 10f);

	/// <summary>Host: Healing Touch while it runs, Healing Fingers always - heal the hurt players you bump into.</summary>
	void TickHealingTouchHost()
	{
		var now = Time.NowDouble;
		if ( now < _hostTouchNextPollAt )
			return;
		_hostTouchNextPollAt = now + 0.2;

		var touch = now < _hostTouchUntil && TryGetActiveDefinition( AugmentAbility.HealingTouch, out var touchDef ) ? touchDef : null;
		var fingers = TryGetActiveDefinition( AugmentAbility.HealingFingers, out var fingersDef ) ? fingersDef : null;
		if ( touch is null && fingers is null )
			return;

		var reach = TerrainWorldUnits.MetersToEngine( TouchReachMeters );
		foreach ( var vitals in Scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is null || !vitals.IsValid() || vitals.GameObject == GameObject || vitals.CurrentHealth <= 0.001f )
				continue;
			if ( vitals.CurrentHealth >= vitals.CurrentHealthMax - 0.5f )
				continue;
			if ( Vector3.DistanceBetween( vitals.GameObject.WorldPosition, GameObject.WorldPosition ) > reach )
				continue;

			var def = touch ?? fingers;
			var wait = touch is not null ? TouchHealPerTargetSeconds : FingersHealPerTargetSeconds;
			if ( _hostTouchHealedAt.TryGetValue( vitals.GameObject, out var last ) && now - last < wait )
				continue;
			if ( !HostTrySpendStrataAmount( def.StrataPerUse ) )
				continue;

			_hostTouchHealedAt[vitals.GameObject] = now;
			HostHealPlayer( vitals, def.Damage > 0f ? def.Damage : (touch is not null ? 15f : 8f) );
			var at = vitals.GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.2f );
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Heal, at, at, TerrainWorldUnits.MetersToEngine( 0.4f ), 0.4f );
		}
	}

	// ── Repair Drone ────────────────────────────────────────────────────────────────────────

	sealed class RepairDroneState
	{
		public PlayerVitals Target;
		public double Until;
		public double NextHealAt;
		public float HealPerTick;
	}

	readonly List<RepairDroneState> _hostDrones = new();

	void HostRepairDrone( AugmentDefinition def )
	{
		var aimed = FindGazeTarget( _hostAimOrigin, _hostAimDir, root => root.Components.Get<PlayerVitals>() is not null );
		var target = aimed?.Components.Get<PlayerVitals>() ?? Components.Get<PlayerVitals>();
		if ( target is null )
			return;

		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 10f;
		_hostDrones.Add( new RepairDroneState
		{
			Target = target,
			Until = Time.NowDouble + seconds,
			NextHealAt = Time.NowDouble + RepairDroneTickSeconds,
			HealPerTick = (def.Damage > 0f ? def.Damage : 5f) * RepairDroneTickSeconds,
		} );
	}

	void TickRepairDronesHost()
	{
		if ( _hostDrones.Count == 0 )
			return;

		var now = Time.NowDouble;
		for ( var i = _hostDrones.Count - 1; i >= 0; i-- )
		{
			var d = _hostDrones[i];
			if ( d.Target is null || !d.Target.IsValid() || now >= d.Until || d.Target.CurrentHealth <= 0.001f )
			{
				_hostDrones.RemoveAt( i );
				continue;
			}

			if ( now < d.NextHealAt )
				continue;

			d.NextHealAt = now + RepairDroneTickSeconds;
			HostHealPlayer( d.Target, d.HealPerTick );
			// The drone hovers over the teammate's shoulder.
			var over = d.Target.GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 2.1f )
			           + Vector3.Left * TerrainWorldUnits.MetersToEngine( 0.4f );
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Heal, over, over, TerrainWorldUnits.MetersToEngine( 0.2f ), RepairDroneTickSeconds );
			RpcAugmentFx( (byte)AugmentFxKind.Beam, (byte)AugmentFxColor.Heal, over,
				d.Target.GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.2f ), 0f, 0.3f );
		}
	}

	// ── Arc Shield ──────────────────────────────────────────────────────────────────────────

	sealed class ArcShieldState
	{
		public Vector3 Center;
		public float RadiusUnits;
		public double Until;
		public float Health;
		public double NextFxAt;
	}

	/// <summary>Host: every dome in the world (any player's) - <see cref="HostShieldAbsorbs"/> reads them all.</summary>
	static readonly List<ArcShieldState> HostShields = new();

	void HostArcShield( AugmentDefinition def )
	{
		HostShields.Add( new ArcShieldState
		{
			Center = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.5f ),
			RadiusUnits = TerrainWorldUnits.MetersToEngine( def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 4f ),
			Until = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 8f),
			Health = def.Damage > 0f ? def.Damage : 300f,
		} );
	}

	void TickArcShieldsHost()
	{
		var now = Time.NowDouble;
		for ( var i = HostShields.Count - 1; i >= 0; i-- )
		{
			var s = HostShields[i];
			if ( now >= s.Until || s.Health <= 0f )
			{
				HostShields.RemoveAt( i );
				continue;
			}

			if ( now < s.NextFxAt )
				continue;

			// Redrawn every half second so a broken dome vanishes with it.
			s.NextFxAt = now + 0.5;
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Cyber, s.Center, s.Center, s.RadiusUnits, 0.55f );
		}
	}

	/// <summary>
	/// Host, from <see cref="PlayerVitals.ApplyDamageAfterArmor"/>: does an Arc Shield soak this blow? It does when the
	/// victim stands inside a dome and the attacker outside it; the dome loses that much health.
	/// </summary>
	public static bool HostShieldAbsorbs( GameObject victim, Component attacker, float amount )
	{
		if ( HostShields.Count == 0 || victim is null || !victim.IsValid() || amount <= 0f )
			return false;

		var attackerPos = attacker is not null && attacker.IsValid() ? attacker.GameObject.Root.WorldPosition : (Vector3?)null;
		var now = Time.NowDouble;
		for ( var i = 0; i < HostShields.Count; i++ )
		{
			var s = HostShields[i];
			if ( now >= s.Until || s.Health <= 0f )
				continue;
			if ( Vector3.DistanceBetween( victim.WorldPosition, s.Center ) > s.RadiusUnits )
				continue;
			// A blow from inside the dome (or from nothing: fire, falls) is not stopped.
			if ( attackerPos is not { } from || Vector3.DistanceBetween( from, s.Center ) <= s.RadiusUnits )
				continue;

			s.Health -= amount;
			return true;
		}

		return false;
	}

	// ── Bastion / Strata Generator ──────────────────────────────────────────────────────────

	void HostBastion( AugmentDefinition def )
	{
		var forward = HostAimFlatForward();
		var at = HostGroundBelow( GameObject.WorldPosition + forward * TerrainWorldUnits.MetersToEngine( 1.5f ) );
		HostSpawnBarrier( "augment_bastion", at, Rotation.LookAt( forward, Vector3.Up ),
			new Vector3( TerrainWorldUnits.MetersToEngine( 0.3f ), TerrainWorldUnits.MetersToEngine( 3.2f ), TerrainWorldUnits.MetersToEngine( 2.2f ) ),
			health: def.Damage > 0f ? def.Damage : 1000f,
			seconds: def.EffectSeconds > 0f ? def.EffectSeconds : 60f,
			riseSeconds: 2f,
			tint: new Color( 0.55f, 0.6f, 0.68f, 1f ),
			generator: false, regenRadiusMeters: 0f, regenBonus: 0f );
	}

	void HostStrataGenerator( AugmentDefinition def )
	{
		var at = HostGroundBelow( GameObject.WorldPosition + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 1f ) );
		var size = TerrainWorldUnits.MetersToEngine( 0.5f );
		HostSpawnBarrier( "augment_strata_generator", at, Rotation.LookAt( HostAimFlatForward(), Vector3.Up ),
			new Vector3( size, size, size ),
			health: 1f,
			seconds: def.EffectSeconds > 0f ? def.EffectSeconds : 30f,
			riseSeconds: 0.3f,
			tint: new Color( 0.3f, 0.6f, 1f, 1f ),
			generator: true,
			regenRadiusMeters: def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 8f,
			regenBonus: def.EffectScale > 1f ? def.EffectScale - 1f : 0.1f );
	}

	Vector3 HostGroundBelow( Vector3 position )
	{
		var from = position + Vector3.Up * TerrainWorldUnits.MetersToEngine( 2f );
		var tr = Scene.Trace.Ray( from, from + Vector3.Down * TerrainWorldUnits.MetersToEngine( 6f ) )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "buildpreview", "player" )
			.Run();
		return tr.Hit ? tr.HitPosition : position;
	}

	void HostSpawnBarrier( string name, Vector3 at, Rotation rotation, Vector3 size, float health, float seconds, float riseSeconds,
		Color tint, bool generator, float regenRadiusMeters, float regenBonus )
	{
		var go = new GameObject( false, name );
		go.WorldPosition = at;
		go.WorldRotation = rotation;
		// Local size: x along the facing (the wall's thickness), y across it, z up.
		var barrier = go.Components.Create<AugmentBarrier>();
		barrier.SizeUnits = size;
		barrier.RiseSeconds = riseSeconds;
		barrier.Tint = tint;
		barrier.IsStrataGenerator = generator;
		barrier.RegenRadiusUnits = TerrainWorldUnits.MetersToEngine( regenRadiusMeters );
		barrier.RegenBonus = regenBonus;
		barrier.MaxHealth = health;
		barrier.Health = health;
		barrier.HostUntil = Time.NowDouble + seconds;
		go.Components.Create<DamageReceiver>();
		go.Enabled = true;
		HostNetworkSpawn.TrySpawn( go );
	}

	// ── Cover Fire ──────────────────────────────────────────────────────────────────────────

	double _hostCoverUntil;
	double _hostCoverNextShotAt;
	double _hostCoverNextFxAt;
	Vector3 _hostCoverAnchor;
	float _hostCoverRangeMeters;
	float _hostCoverDamage;

	void HostBeginCoverFire( AugmentDefinition def )
	{
		_hostCoverUntil = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 20f);
		_hostCoverAnchor = GameObject.WorldPosition;
		_hostCoverRangeMeters = def.RangeMeters > 0f ? def.RangeMeters : 15f;
		_hostCoverDamage = def.Damage > 0f ? def.Damage : 8f;
		_hostCoverNextShotAt = Time.NowDouble + CoverFireShotSeconds;
	}

	void TickCoverFireHost()
	{
		var now = Time.NowDouble;
		if ( now >= _hostCoverUntil )
			return;

		// "if player moves turned off".
		if ( (GameObject.WorldPosition - _hostCoverAnchor).WithZ( 0f ).Length > TerrainWorldUnits.MetersToEngine( CoverFireMoveToleranceMeters ) )
		{
			_hostCoverUntil = 0;
			return;
		}

		var angle = (float)(now * 2.5);
		var turret = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 2.2f )
		             + new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0f ) * TerrainWorldUnits.MetersToEngine( CoverFireOrbitMeters );
		if ( now >= _hostCoverNextFxAt )
		{
			_hostCoverNextFxAt = now + 0.1;
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Steel, turret, turret, TerrainWorldUnits.MetersToEngine( 0.15f ), 0.12f );
		}

		if ( now < _hostCoverNextShotAt )
			return;
		_hostCoverNextShotAt = now + CoverFireShotSeconds;

		var target = HostNearestEnemy( turret, _hostCoverRangeMeters );
		if ( target is null )
			return;

		var aim = target.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );
		var p = HostLaunchProjectile( turret, (aim - turret).Normal * TerrainWorldUnits.MetersToEngine( 60f ), 1f );
		p.Damage = _hostCoverDamage;
		p.RadiusUnits = 2f;
		p.Color = AugmentFxColor.Steel;
		p.VisualSize = 1f;
		p.Kind = "cover_fire";
	}

	/// <summary>Host: the nearest living enemy (a creature with a combat brain) in sight of <paramref name="from"/>.</summary>
	GameObject HostNearestEnemy( Vector3 from, float rangeMeters )
	{
		var victims = new List<AugmentVictim>();
		HostCollectVictims( from, TerrainWorldUnits.MetersToEngine( rangeMeters ), victims, includePlayers: false );
		GameObject best = null;
		var bestDistance = float.MaxValue;
		for ( var i = 0; i < victims.Count; i++ )
		{
			var root = victims[i].Root;
			if ( root.Components.Get<EntityBrain>() is not { IsHacked: false } )
				continue;

			var mid = root.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );
			var distance = Vector3.DistanceBetween( from, mid );
			if ( distance >= bestDistance )
				continue;

			var tr = Scene.Trace.Ray( from, mid )
				.IgnoreGameObjectHierarchy( GameObject.Root )
				.IgnoreGameObjectHierarchy( root )
				.WithoutTags( "buildpreview" )
				.Run();
			if ( tr.Hit )
				continue;

			bestDistance = distance;
			best = root;
		}

		return best;
	}

	// ── Slip Stream ─────────────────────────────────────────────────────────────────────────

	/// <summary>Host-authored: Slip Stream is running on this pawn (its owner sprints faster, teammates behind it too).</summary>
	[Sync( SyncFlags.FromHost )] public bool SlipStreaming { get; private set; }

	/// <summary>Host-authored: the sprint multiplier Slip Stream gives (1.2 = 20% faster).</summary>
	[Sync( SyncFlags.FromHost )] public float SlipStreamScale { get; private set; } = 1f;

	double _hostSlipUntil;
	double _slipScanAt;
	float _slipScaleCached = 1f;

	void HostBeginSlipStream( AugmentDefinition def )
	{
		_hostSlipUntil = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 10f);
		SlipStreamScale = def.EffectScale > 1f ? def.EffectScale : 1.2f;
		SlipStreaming = true;
	}

	void TickSlipStreamHost()
	{
		if ( SlipStreaming && Time.NowDouble >= _hostSlipUntil )
			SlipStreaming = false;
	}

	/// <summary>
	/// Owner (<c>PlayerMovement</c>'s sprint speed): Slip Stream's multiplier - your own while it runs, or a teammate's while
	/// you run in the 10 m lane behind them. 1 otherwise. Re-scanned a few times a second.
	/// </summary>
	public float SlipStreamSprintScale()
	{
		if ( RealTime.GlobalNow < _slipScanAt )
			return _slipScaleCached;
		_slipScanAt = RealTime.GlobalNow + 0.2;

		var scale = SlipStreaming ? Math.Max( 1f, SlipStreamScale ) : 1f;
		var length = TerrainWorldUnits.MetersToEngine( SlipStreamLengthMeters );
		var lane = TerrainWorldUnits.MetersToEngine( SlipStreamLaneMeters );
		foreach ( var other in Scene.GetAllComponents<PlayerAugments>() )
		{
			if ( other is null || other == this || !other.SlipStreaming )
				continue;

			var controller = other.Components.Get<PlayerController>();
			var yaw = controller is not null && controller.IsValid() ? controller.EyeAngles.yaw : other.GameObject.WorldRotation.Yaw();
			var forward = Rotation.FromYaw( yaw ).Forward.WithZ( 0f ).Normal;
			var offset = (GameObject.WorldPosition - other.GameObject.WorldPosition).WithZ( 0f );
			var behind = -Vector3.Dot( offset, forward );
			if ( behind < 0f || behind > length )
				continue;
			if ( (offset + forward * behind).Length > lane )
				continue;

			scale = Math.Max( scale, other.SlipStreamScale );
		}

		_slipScaleCached = scale;
		return scale;
	}

	// ── Recall ──────────────────────────────────────────────────────────────────────────────

	/// <summary>Host-authored: a Recall disc is down, at <see cref="RecallDiscAt"/>. Every peer draws it.</summary>
	[Sync( SyncFlags.FromHost )] public bool HasRecallDisc { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 RecallDiscAt { get; private set; }

	GameObject _hostRecallAnchor;
	Vector3 _hostRecallLocal;

	void HostRecall()
	{
		if ( !HasRecallDisc )
		{
			// Down at your feet; on a vehicle's deck it rides along with the vehicle.
			var feet = GameObject.WorldPosition + Vector3.Up * 4f;
			var tr = Scene.Trace.Ray( feet, feet + Vector3.Down * TerrainWorldUnits.MetersToEngine( 3f ) )
				.IgnoreGameObjectHierarchy( GameObject.Root )
				.WithoutTags( "buildpreview", "player" )
				.Run();
			var at = tr.Hit ? tr.HitPosition : GameObject.WorldPosition;
			var vehicle = tr.Hit && tr.GameObject.IsValid() ? Vehicle.FindOnHierarchy( tr.GameObject ) : null;
			_hostRecallAnchor = vehicle?.GameObject;
			_hostRecallLocal = _hostRecallAnchor is not null ? _hostRecallAnchor.WorldTransform.PointToLocal( at ) : at;
			RecallDiscAt = at;
			HasRecallDisc = true;
			return;
		}

		var target = HostRecallWorld();
		HasRecallDisc = false;
		_hostRecallAnchor = null;
		Components.Get<PlayerMovement>()?.HostDevTeleport( target + Vector3.Up * 2f );
		RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Cyber, target + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f ),
			target, TerrainWorldUnits.MetersToEngine( 0.8f ), 0.35f );
	}

	Vector3 HostRecallWorld() =>
		_hostRecallAnchor is not null && _hostRecallAnchor.IsValid()
			? _hostRecallAnchor.WorldTransform.PointToWorld( _hostRecallLocal )
			: RecallDiscAt;

	void TickRecallHost()
	{
		if ( !HasRecallDisc || _hostRecallAnchor is null )
			return;

		if ( !_hostRecallAnchor.IsValid() )
		{
			_hostRecallAnchor = null;
			return;
		}

		var at = HostRecallWorld();
		if ( (at - RecallDiscAt).LengthSquared > 4f )
			RecallDiscAt = at;
	}

	/// <summary>Every peer: the small silver disc where Recall will bring its owner back.</summary>
	void DrawRecallDisc()
	{
		if ( !HasRecallDisc )
			return;

		var silver = new Color( 0.82f, 0.85f, 0.9f );
		DrawRing( RecallDiscAt + Vector3.Up * 1f, TerrainWorldUnits.MetersToEngine( 0.3f ), silver, 0f );
		DrawRing( RecallDiscAt + Vector3.Up * 1f, TerrainWorldUnits.MetersToEngine( 0.15f ), silver, 0f );
	}

	// ── Holodex (owner only) ────────────────────────────────────────────────────────────────

	/// <summary>Owner, every frame while Holodex is on: what is under the crosshair, written beside it.</summary>
	void TickHolodexOwner()
	{
		if ( !IsAbilityOn( AugmentAbility.Holodex ) )
			return;

		ResolveOwnerAim( out var origin, out var dir );
		var range = TerrainWorldUnits.MetersToEngine( HolodexRangeMeters );
		var tr = Scene.Trace.Ray( origin, origin + dir * range )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "buildpreview" )
			.Run();
		if ( !tr.Hit || !tr.GameObject.IsValid() )
			return;

		var text = DescribeForHolodex( tr.GameObject, Vector3.DistanceBetween( origin, tr.HitPosition ) );
		if ( string.IsNullOrEmpty( text ) )
			return;

		var size = Screen.Size;
		DebugOverlay.ScreenText( new Vector2( size.x * 0.5f + 40f, size.y * 0.5f - 30f ), text, size: 15f );
	}

	static string DescribeForHolodex( GameObject hit, float distanceUnits )
	{
		var meters = TerrainWorldUnits.EngineToMeters( distanceUnits );
		if ( BearTrap.TryResolveVictimRoot( hit, out var root, out var isPlayer, out var size ) )
		{
			if ( isPlayer && root.Components.Get<PlayerVitals>() is { } pv )
				return $"{root.Name}\nPlayer  ·  {pv.CurrentHealth:0}/{pv.CurrentHealthMax:0} hp  ·  {meters:0} m";

			if ( root.Components.Get<EntityVitals>() is { } ev )
			{
				var kind = ev.Kind.ToString();
				var hacked = root.Components.Get<EntityBrain>() is { IsHacked: true } ? "  ·  hacked" : "";
				return $"{ev.GetDisplayName()}\n{kind}  ·  {ev.CurrentHealth:0}/{ev.CurrentHealthMax:0} hp  ·  size {size}  ·  {meters:0} m{hacked}";
			}

			return $"{root.Name}\nCreature  ·  size {size}  ·  {meters:0} m";
		}

		if ( hit.Components.GetInAncestorsOrSelf<AugmentBarrier>() is { } barrier )
			return $"Augment barrier\n{barrier.Health:0}/{barrier.MaxHealth:0} hp  ·  {meters:0} m";

		if ( hit.Components.GetInAncestorsOrSelf<BuildPiece>() is { } piece )
			return $"{piece.PieceId}\nBuild piece  ·  {piece.Health:0}/{piece.MaxHealth:0} hp  ·  {meters:0} m";

		return string.Empty;
	}
}
