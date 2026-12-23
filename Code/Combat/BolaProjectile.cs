using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Host-simulated thrown bola (Mark 2026-11-02, prompt 15). Flies a forward-and-down arc under gravity, drawn
/// <see cref="FlightScale"/>x so it reads in the air, spinning flat round its knot like a real bola (2026-12-23, Mark asked
/// for the bolas to spin): the knot in the middle and the three cords out to their stones a third of a turn apart, built on
/// every peer from the held bola's parts (<see cref="BuildSpinStar"/>) and turned about the vertical (<see cref="OnUpdate"/>).
/// It used to draw the old hanging model (<c>bola_basic</c>: the stones bunched under the knot) rolled round the flight
/// axis, a stick turning like a wheel. It catches as wide as
/// the spinning model is (<see cref="CatchRadiusUnits"/>, read from the model's bounds - Mark 2026-11-30: "its
/// catch-range should be as wide as the model is"): if any part of the spread reaches the LEGS (lower
/// <see cref="LegHeightFraction"/> of the body) of a <see cref="TrapSize.Small"/> creature (a player, a fox, a scav -
/// the same size band the foot trap takes, resolved through <see cref="BearTrap.TryResolveVictimRoot"/>), or it comes
/// down within that reach of one's feet, the victim gets the <c>snared</c> status for the thrower's root seconds
/// (<see cref="StatusEffects.HostApply"/>: the hold, the HUD square, the snap sound). The wrapped bola sits at the
/// feet meanwhile and drops as a <c>bola_basic</c> pickup when the snare ends. Anything else it lands on just drops
/// the pickup. Clients see the networked transform; only the host decides.
/// </summary>
[Title( "Bola Projectile" )]
public sealed class BolaProjectile : Component
{
	public const string BolaResourceId = "bola_basic";
	/// <summary>The old hanging bola: only its bounds are read now, for <see cref="CatchRadiusUnits"/> (unchanged catch width).</summary>
	const string BolaModelPath = "models/weapons/bola_basic.vmdl";
	/// <summary>The bola item on the ground (data/item_world_models.json), for the fallback pickup.</summary>
	const string BolaWorldModelPath = "models/weapons/bola/bola.vmdl";
	// the held bola's parts (Tools/item_models/itemgen/items_held.py; PlayerAnimation.Bola.cs): a knot and a stone, each on
	// its own origin, and 1 m of cord along +X from its origin
	const string BolaKnotModelPath = "models/weapons/bola_knot/bola_knot.vmdl";
	const string BolaStoneModelPath = "models/weapons/bola_stone/bola_stone.vmdl";
	const string BolaCordModelPath = "models/weapons/bola_cord/bola_cord.vmdl";
	/// <summary>bola_stone's radius (itemgen 0.055 m, 40 u/m).</summary>
	const float StoneRadiusUnits = 0.055f * 40f;
	/// <summary>A hit in this lower fraction of the victim's height is on the legs; higher bounces off.</summary>
	const float LegHeightFraction = 0.45f;
	/// <summary>Legs reach at least this high on a squat body (units; 0.6 m).</summary>
	const float MinLegHeightUnits = 24f;
	/// <summary>Model scale while flying (Mark 2026-11-02: "a bit bigger as they fly so players can see them").</summary>
	const float FlightScale = 2f;
	/// <summary>Catch radius (units) if the model's bounds cannot be read.</summary>
	const float FallbackCatchRadiusUnits = 16f;
	/// <summary>Polls of the victim's snare per second while wrapped.</summary>
	const float HoldPollHz = 10f;

	[Property] public float LifetimeSeconds { get; set; } = 8f;
	[Property] public float SpinDegreesPerSecond { get; set; } = 900f;

	/// <summary>Host → every peer: the bola has caught someone and sits at their ankles, so it stops spinning.</summary>
	[Sync] public bool Wrapped { get; set; }

	static float _catchRadiusUnits = -1f;

	/// <summary>Half the spinning bola's widest extent as it is drawn in flight (model bounds x <see cref="FlightScale"/>), read once.</summary>
	internal static float CatchRadiusUnits
	{
		get
		{
			if ( _catchRadiusUnits > 0f )
				return _catchRadiusUnits;

			var model = Model.Load( BolaModelPath );
			var size = model is { IsError: false } ? model.Bounds.Size : Vector3.Zero;
			var radius = Math.Max( size.x, Math.Max( size.y, size.z ) ) * 0.5f * FlightScale;
			if ( radius < 1f )
				return FallbackCatchRadiusUnits;

			_catchRadiusUnits = radius;
			return radius;
		}
	}

	GameObject _attackerRoot;
	Vector3 _velocity;
	float _rootSeconds = 5f;
	float _age;
	bool _spent;
	bool _authority;
	float _spinAngle;
	GameObject _spin;

	// Hold bookkeeping (host)
	GameObject _victimRoot;
	double _nextHoldPollAt;

	public void Configure( GameObject attackerRoot, Vector3 velocity, float rootSeconds, bool hostAuthority )
	{
		_attackerRoot = attackerRoot;
		_velocity = velocity;
		_rootSeconds = Math.Max( 0.5f, rootSeconds );
		_authority = hostAuthority;
		_age = 0f;
		_spent = false;
		// Level, facing the way it flies: the spin below turns the star about the vertical, so it flies flat.
		var heading = velocity.WithZ( 0f );
		if ( heading.LengthSquared > 1e-6f )
			WorldRotation = Rotation.LookAt( heading.Normal, Vector3.Up );
	}

	protected override void OnStart()
	{
		base.OnStart();
		BuildSpinStar();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _spent || Wrapped || !GameObject.IsValid() )
			return;

		// Spin flat round the knot - every peer, it is only looks; the networked root keeps its level heading.
		_spinAngle = (_spinAngle + SpinDegreesPerSecond * Time.Delta) % 360f;
		if ( _spin is { IsValid: true } )
			_spin.LocalRotation = Rotation.FromYaw( _spinAngle );
	}

	/// <summary>
	/// Every peer, once: the knot at the origin and three cords out level to their stones, 120° apart, under a local child
	/// that <see cref="OnUpdate"/> turns. Its reach (cord + stone) is <see cref="CatchRadiusUnits"/> at the flight scale, so
	/// the drawn bola is exactly as wide as it catches (Mark 2026-11-30: "its catch-range should be as wide as the model
	/// is"). Local presentation (<see cref="NetworkMode.Never"/>), like the held bola's parts.
	/// </summary>
	void BuildSpinStar()
	{
		if ( _spin is { IsValid: true } )
			return;

		_spin = new GameObject( true, "bola_spin" );
		_spin.NetworkMode = NetworkMode.Never;
		_spin.Parent = GameObject;
		_spin.LocalPosition = Vector3.Zero;
		_spin.LocalRotation = Rotation.Identity;
		_spin.LocalScale = Vector3.One;

		// knot centre to stone centre, in the bola's own (unscaled) units
		var reach = Math.Max( StoneRadiusUnits * 2f, CatchRadiusUnits / FlightScale - StoneRadiusUnits );
		AddSpinPart( BolaKnotModelPath, Vector3.Zero, Rotation.Identity, Vector3.One );
		for ( var i = 0; i < 3; i++ )
		{
			var turn = Rotation.FromYaw( 120f * i );
			// the cord runs into the stone's middle, so it never shows a gap
			AddSpinPart( BolaCordModelPath, Vector3.Zero, turn, new Vector3( reach / 40f, 1f, 1f ) );
			AddSpinPart( BolaStoneModelPath, turn.Forward * reach, turn, Vector3.One );
		}
	}

	void AddSpinPart( string modelPath, Vector3 localPosition, Rotation localRotation, Vector3 localScale )
	{
		var model = Model.Load( modelPath );
		if ( model is null || model.IsError )
			return;

		var go = new GameObject( true, "bola_part" );
		go.NetworkMode = NetworkMode.Never;
		go.Parent = _spin;
		go.LocalPosition = localPosition;
		go.LocalRotation = localRotation;
		go.LocalScale = localScale;
		go.Tags.Add( "ignore" );
		go.Components.Create<ModelRenderer>().Model = model;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !GameObject.IsValid() )
			return;

		if ( !_authority && GameObject.Network is { Active: true } && !Networking.IsHost )
			return;

		if ( _spent )
		{
			TickHold();
			return;
		}

		var dt = Math.Max( 0f, Time.Delta );
		if ( dt <= 1e-6f )
			return;

		_age += dt;
		if ( _age >= LifetimeSeconds )
		{
			DropPickupAndDestroy( WorldPosition );
			return;
		}

		var scene = Scene.IsValid() ? Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
		{
			GameObject.Destroy();
			return;
		}

		var gravity = scene.PhysicsWorld?.Gravity ?? new Vector3( 0f, 0f, -800f );
		_velocity += gravity * dt;

		var radius = CatchRadiusUnits;
		var start = WorldPosition;
		var end = start + _velocity * dt;
		var trace = scene.Trace.Ray( start, end )
			.Radius( radius )
			.IgnoreGameObjectHierarchy( GameObject );
		if ( _attackerRoot is not null && _attackerRoot.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( _attackerRoot );

		var tr = trace.Run();
		if ( !tr.Hit )
		{
			WorldPosition = end;
			return;
		}

		// The spread reaching the legs counts: the lowest point of the spinning bola, not its centre.
		if ( tr.GameObject.IsValid() && TryWrapVictim( tr.GameObject, tr.EndPosition.z - radius ) )
			return;

		// Came down short (the ground, a rock): a creature whose feet are inside the spread still gets wrapped.
		if ( TryWrapNearLanding( scene, tr.EndPosition, radius ) )
			return;

		DropPickupAndDestroy( tr.HitPosition + tr.Normal * 2f );
	}

	/// <summary>A small creature reached by the spread at or under its leg band is wrapped.</summary>
	bool TryWrapVictim( GameObject hit, float lowestZ )
	{
		if ( !BearTrap.TryResolveVictimRoot( hit, out var root, out _, out var size ) || size != TrapSize.Small )
			return false;

		if ( lowestZ - root.WorldPosition.z > LegHeightUnits( root ) )
			return false;

		return HostWrapFeet( root );
	}

	/// <summary>Once, where the bola comes down: any small creature inside the spread's sphere is a catch.</summary>
	bool TryWrapNearLanding( Scene scene, Vector3 centre, float radius )
	{
		var near = scene.Trace.Sphere( radius, centre, centre )
			.IgnoreGameObjectHierarchy( GameObject );
		if ( _attackerRoot is not null && _attackerRoot.IsValid() )
			near = near.IgnoreGameObjectHierarchy( _attackerRoot );

		foreach ( var hit in near.RunAll() )
		{
			if ( hit.GameObject.IsValid() && TryWrapVictim( hit.GameObject, centre.z - radius ) )
				return true;
		}

		return false;
	}

	/// <summary>Leg band of the victim, from its bounds once at the hit (not per frame).</summary>
	static float LegHeightUnits( GameObject root )
	{
		var height = root.GetBounds().Size.z;
		return Math.Max( MinLegHeightUnits, height * LegHeightFraction );
	}

	/// <summary>Host: snare the victim (the status is the hold) and ride its ankles. False when it cannot take the status.</summary>
	bool HostWrapFeet( GameObject root )
	{
		if ( !StatusEffects.HostApply( root, StatusEffectCatalog.SnaredId, this, _rootSeconds ) )
			return false;

		_spent = true;
		_victimRoot = root;
		_nextHoldPollAt = Time.NowDouble + 1.0 / HoldPollHz;

		// The wrapped bola sits round the ankles and rides the victim.
		_velocity = Vector3.Zero;
		Wrapped = true;
		GameObject.SetParent( root, true );
		WorldScale = Vector3.One;
		WorldPosition = root.WorldPosition + Vector3.Up * 6f;
		// lying level round the ankles, stones out round the feet (it was stood on end for the old hanging model)
		WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		return true;
	}

	/// <summary>Host, at the poll rate: the bola stays wrapped while the snare runs and drops as a pickup when it ends.</summary>
	void TickHold()
	{
		var gone = _victimRoot is null || !_victimRoot.IsValid();
		if ( !gone && Time.NowDouble < _nextHoldPollAt )
			return;

		_nextHoldPollAt = Time.NowDouble + 1.0 / HoldPollHz;
		if ( !gone && StatusEffects.Has( _victimRoot, StatusEffectCatalog.SnaredId ) )
			return;

		var dropAt = gone ? WorldPosition : _victimRoot.WorldPosition + Vector3.Up * 4f;
		GameObject.SetParent( null, true );
		DropPickupAndDestroy( dropAt );
	}

	void DropPickupAndDestroy( Vector3 at )
	{
		_spent = true;
		var scene = Scene.IsValid() ? Scene : Sandbox.Game.ActiveScene;
		if ( scene is not null && scene.IsValid() && (_authority || GameObject.Network is not { Active: true } || Networking.IsHost) )
			HostSpawnPickup( scene, at );
		GameObject.Destroy();
	}

	static void HostSpawnPickup( Scene scene, Vector3 at )
	{
		// A bola that came down lies on the ground as the bola item: its own world model (the flat bola with its three
		// stones), resting on the surface with a collider like any other drop. It used to be the old hanging model with its
		// origin at the knot and no collider, set 2 units over the hit, so the cords and stones were drawn under the ground
		// and it looked as if it had vanished (Mark 2026-12-17: "when dropped on the ground it just disappears").
		var landed = HeldStackWorldDrop.TrySpawnWorldDrop( scene, BolaResourceId, 1, at );
		if ( landed is not null && landed.IsValid() )
		{
			landed.Components.Get<WorldDroppedResource>()?.SetDespawnAfterSeconds( 120f );
			return;
		}

		var go = new GameObject( true, "drop_" + BolaResourceId );
		go.NetworkMode = NetworkMode.Object;
		go.Parent = scene;
		go.WorldPosition = at;
		var renderer = go.Components.Create<ModelRenderer>();
		renderer.Model = Model.Load( ItemWorldModelCatalog.TryGetModelPath( BolaResourceId, out var worldModel ) ? worldModel : BolaWorldModelPath );
		var drop = go.Components.Create<WorldDroppedResource>();
		drop.Configure( BolaResourceId, 1 );
		drop.SetDespawnAfterSeconds( 120f );
		go.Tags.Add( "worlddrop" );   // no collider: the magnet takes it through the drop registry
		HostNetworkSpawn.TrySpawn( go );
	}

	public static GameObject HostSpawn( Scene scene, Vector3 origin, Vector3 velocity, GameObject attackerRoot, float rootSeconds )
	{
		if ( scene is null || !scene.IsValid() )
			return null;

		var go = new GameObject( true, "bola_projectile" );
		go.NetworkMode = NetworkMode.Object;
		go.Parent = scene;
		go.WorldPosition = origin;
		go.WorldScale = FlightScale;

		// no renderer on the networked root: every peer builds the spinning bola under it (BuildSpinStar)
		var bola = go.Components.Create<BolaProjectile>();
		bola.Configure( attackerRoot, velocity, rootSeconds, hostAuthority: true );
		go.Enabled = true;
		HostNetworkSpawn.TrySpawn( go );
		return go;
	}
}
