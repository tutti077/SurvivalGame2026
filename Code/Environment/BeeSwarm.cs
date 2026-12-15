using System;
using Sandbox;
using Sandbox.Rendering;

namespace Survival;

/// <summary>
/// The swarm out of a destroyed wild hive (Mark 2026-12-15, trees brief: "a thin translucent yellow cloud with tiny black
/// dots orbiting ... it flies to the nearest player and sticks to them; while a player is inside, they get the stung
/// debuff ... once the player gets out of range it disperses"). Spawned by <see cref="WildBeehive.HostOnDestroyed"/>
/// (and the <c>bee_swarm</c> hack) as a code-built networked object.
/// <para>Host: picks the nearest living player within <see cref="AggroMeters"/> and flies at them at
/// <see cref="ApproachSpeed"/>; once it has reached them it follows at <see cref="FollowSpeed"/>, a little under a walk,
/// so a player who keeps moving slowly leaves the cloud and a runner leaves it fast. Every
/// <see cref="StingIntervalSeconds"/> each living player within <see cref="CloudRadiusMeters"/> of the cloud's centre gets
/// the <c>stung</c> status effect for <see cref="StingSeconds"/> (3 hp/s, <c>status_effects.json</c>; the status system
/// shows it in the HUD). It disperses when its player is more than <see cref="LoseMeters"/> away, dies or leaves, when
/// no player came within reach for <see cref="IdleSeconds"/>, or after <see cref="MaxLifeSeconds"/> at most; it then
/// fades out for <see cref="DisperseSeconds"/> and the host destroys it. Nothing is saved: a swarm does not outlive the
/// session.</para>
/// <para>Every peer: the position is the networked transform; the look is engine particles this component emits once and
/// writes every frame (the <see cref="SmokeColumn"/> pattern) - a few faint yellow puffs for the cloud and
/// <see cref="BeeCount"/> tiny dark bees (<c>materials/environment/shared/bee_dot.png</c>,
/// <c>Tools/small_textures/make_bee_sprite.py</c>) circling the centre each on its own tilted orbit - plus a swarm buzz
/// that fades out at <see cref="BuzzHearMeters"/>. A dedicated server draws nothing.</para>
/// </summary>
[Title( "Bee Swarm" )]
public sealed class BeeSwarm : Component
{
	public const string SwarmBuzzSound = "sounds/bees/bee_swarm_buzz.sound";
	/// <summary>The smoke column's soft puff (<c>Tools/small_textures/make_smoke_puff.py</c>), tinted yellow.</summary>
	const string PuffTexturePath = "materials/environment/shared/smoke_puff.png";
	const string BeeTexturePath = "materials/environment/shared/bee_dot.png";
	/// <summary>The cloud centres on a player's chest, this far over the pawn's feet.</summary>
	const float ChestMeters = 1.1f;
	const int PuffCount = 7;

	[Property, Title( "Cloud Radius (m)" ), Range( 0.5f, 5f )]
	public float CloudRadiusMeters { get; set; } = 1.5f;

	[Property, Title( "Aggro Range (m)" ), Range( 2f, 60f )]
	public float AggroMeters { get; set; } = 20f;

	/// <summary>Mark: "once the player gets out of range it disperses" (outrun beyond about 15 m).</summary>
	[Property, Title( "Lose Range (m)" ), Range( 2f, 60f )]
	public float LoseMeters { get; set; } = 15f;

	[Property, Title( "Approach Speed (m/s)" ), Range( 0.5f, 20f )]
	public float ApproachSpeed { get; set; } = 6f;

	/// <summary>After it has reached its player: under the 4.5 m/s walk, so walking away slowly works and running works well.</summary>
	[Property, Title( "Follow Speed (m/s)" ), Range( 0.5f, 20f )]
	public float FollowSpeed { get; set; } = 4f;

	[Property, Title( "Sting Interval (s)" ), Range( 0.2f, 5f )]
	public float StingIntervalSeconds { get; set; } = 1f;

	[Property, Title( "Sting Seconds" ), Range( 0.5f, 30f )]
	public float StingSeconds { get; set; } = 5f;

	[Property, Title( "Idle Seconds" ), Range( 1f, 120f ), Description( "Disperse when no player came within the aggro range for this long." )]
	public float IdleSeconds { get; set; } = 10f;

	[Property, Title( "Max Life (s)" ), Range( 10f, 600f )]
	public float MaxLifeSeconds { get; set; } = 90f;

	[Property, Title( "Disperse Seconds" ), Range( 0.5f, 10f )]
	public float DisperseSeconds { get; set; } = 2.5f;

	[Property, Group( "Look" ), Title( "Bees" ), Range( 4, 120 )]
	public int BeeCount { get; set; } = 48;

	[Property, Group( "Look" ), Title( "Bee Size (m)" ), Range( 0.01f, 0.3f )]
	public float BeeSizeMeters { get; set; } = 0.06f;

	[Property, Group( "Look" ), Title( "Cloud Tint" )]
	public Color CloudTint { get; set; } = new( 1f, 0.86f, 0.3f );

	[Property, Group( "Look" ), Title( "Cloud Opacity (0-1)" ), Range( 0.01f, 1f )]
	public float CloudOpacity { get; set; } = 0.14f;

	[Property, Group( "Look" ), Title( "Buzz Hear Distance (m)" ), Range( 1f, 40f )]
	public float BuzzHearMeters { get; set; } = 10f;

	/// <summary>Host -> peers: the swarm is breaking up (fading out); the host destroys it after <see cref="DisperseSeconds"/>.</summary>
	[Sync( SyncFlags.FromHost )] public bool Dispersing { get; set; }

	// host
	GameObject _target;
	bool _reached;
	float _age;
	float _idle;
	float _disperseAge;
	double _nextStingAt;

	// every peer
	GameObject _effectObject;
	ParticleEffect _cloudEffect;
	ParticleEffect _beeEffect;
	Particle[] _puffs;
	Particle[] _bees;
	float[] _orbitRadius, _orbitSpeed, _orbitPhase, _bob;
	Rotation[] _orbitPlane;
	float _shown;
	float _scatter;
	readonly BeeBuzzLoop _buzz = new( SwarmBuzzSound );

	static bool IsHostAuthority => !Networking.IsActive || Networking.IsHost;

	/// <summary>Host / offline: let a swarm loose at <paramref name="at"/> (engine units).</summary>
	public static GameObject HostSpawn( Scene scene, Vector3 at )
	{
		if ( !IsHostAuthority || scene is null || !scene.IsValid() )
			return null;

		var go = new GameObject( true, "bee_swarm" );
		go.NetworkMode = NetworkMode.Object;
		go.Flags |= GameObjectFlags.NotSaved;
		go.Parent = scene;
		go.WorldPosition = at;
		go.Components.Create<BeeSwarm>();
		go.Enabled = true;
		HostNetworkSpawn.TrySpawn( go );
		return go;
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Application.IsHeadless )
			BuildLook();
	}

	protected override void OnDestroy()
	{
		_buzz.Stop( 0.3f );
		if ( _effectObject.IsValid() )
			_effectObject.Destroy();
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsHostAuthority && !IsProxy )
			HostTick( Time.Delta );
		if ( !Application.IsHeadless )
			UpdateLook( Time.Delta );
	}

	// ------------------------------------------------------------------
	// Host
	// ------------------------------------------------------------------

	void HostTick( float dt )
	{
		if ( Dispersing )
		{
			_disperseAge += dt;
			if ( _disperseAge >= DisperseSeconds )
				GameObject.Destroy();
			return;
		}

		_age += dt;
		if ( _age >= MaxLifeSeconds )
		{
			HostDisperse( "tired out" );
			return;
		}

		var unit = TerrainWorldUnits.MetersToEngine( 1f );
		var centre = WorldPosition;
		if ( _target is not null && !IsLivingPlayer( _target ) )
		{
			HostDisperse( "its player is gone" );
			return;
		}

		if ( _target is null )
		{
			_target = FindNearestPlayer( centre, AggroMeters * unit );
			if ( _target is null )
			{
				_idle += dt;
				if ( _idle >= IdleSeconds )
					HostDisperse( "nobody near" );
				return;
			}
		}

		var goal = Chest( _target );
		var toGoal = goal - centre;
		var dist = toGoal.Length;
		if ( dist > LoseMeters * unit )
		{
			HostDisperse( "outrun" );
			return;
		}

		if ( dist < CloudRadiusMeters * unit * 0.5f )
			_reached = true;
		var speed = (_reached ? FollowSpeed : ApproachSpeed) * unit;
		if ( dist > 1f )
			WorldPosition = centre + (toGoal / dist * MathF.Min( dist, speed * dt ));

		if ( Time.NowDouble >= _nextStingAt )
		{
			_nextStingAt = Time.NowDouble + Math.Max( 0.2f, StingIntervalSeconds );
			HostStingInside();
		}
	}

	void HostStingInside()
	{
		var radius = CloudRadiusMeters * TerrainWorldUnits.MetersToEngine( 1f );
		foreach ( var vitals in Scene.GetAllComponents<PlayerVitals>() )
		{
			var pawn = vitals?.GameObject;
			if ( !IsLivingPlayer( pawn ) )
				continue;
			if ( (Chest( pawn ) - WorldPosition).Length > radius )
				continue;
			StatusEffects.HostApply( pawn, "stung", null, StingSeconds );
		}
	}

	void HostDisperse( string why )
	{
		if ( Dispersing )
			return;
		Dispersing = true;
		_disperseAge = 0f;
		_target = null;
		Log.Info( $"[BeeSwarm] disperses ({why}) after {_age:0.0} s." );
	}

	/// <summary>Host: break the swarm up now (the hack, a future smoke pot).</summary>
	public void HostDisperseNow() => HostDisperse( "told to" );

	GameObject FindNearestPlayer( Vector3 from, float range )
	{
		GameObject best = null;
		var bestDist = range;
		foreach ( var vitals in Scene.GetAllComponents<PlayerVitals>() )
		{
			var pawn = vitals?.GameObject;
			if ( !IsLivingPlayer( pawn ) )
				continue;
			var d = (Chest( pawn ) - from).Length;
			if ( d > bestDist )
				continue;
			bestDist = d;
			best = pawn;
		}

		return best;
	}

	static bool IsLivingPlayer( GameObject pawn )
	{
		if ( pawn is null || !pawn.IsValid() || pawn.Components.Get<EntityBrain>() is not null )
			return false;
		var vitals = pawn.Components.Get<PlayerVitals>();
		return vitals is not null && vitals.CurrentHealth > 0.001f;
	}

	static Vector3 Chest( GameObject pawn ) => pawn.WorldPosition + (Vector3.Up * TerrainWorldUnits.MetersToEngine( ChestMeters ));

	// ------------------------------------------------------------------
	// Every peer: the look and the buzz
	// ------------------------------------------------------------------

	void BuildLook()
	{
		var puffTexture = Texture.Load( FileSystem.Mounted, PuffTexturePath );
		var beeTexture = Texture.Load( FileSystem.Mounted, BeeTexturePath );
		if ( puffTexture is null || !puffTexture.IsValid() || beeTexture is null || !beeTexture.IsValid() )
		{
			Log.Warning( $"BeeSwarm: missing sprite ({PuffTexturePath} / {BeeTexturePath})" );
			return;
		}

		_effectObject = new GameObject( true, "bee_swarm_look" );
		_effectObject.NetworkMode = NetworkMode.Never;
		_effectObject.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_effectObject.Parent = GameObject;
		_effectObject.LocalPosition = Vector3.Zero;
		_effectObject.LocalRotation = Rotation.Identity;

		var bees = Math.Clamp( BeeCount, 4, 120 );
		_cloudEffect = CreateEffect( "cloud", PuffCount, puffTexture, lit: false );
		_beeEffect = CreateEffect( "bees", bees, beeTexture, lit: true );

		var at = WorldPosition;
		_puffs = new Particle[PuffCount];
		for ( var i = 0; i < PuffCount; i++ )
			_puffs[i] = _cloudEffect.Emit( at, 0f );

		_bees = new Particle[bees];
		_orbitRadius = new float[bees];
		_orbitSpeed = new float[bees];
		_orbitPhase = new float[bees];
		_bob = new float[bees];
		_orbitPlane = new Rotation[bees];
		var rng = new Random( GameObject.Id.GetHashCode() );
		for ( var i = 0; i < bees; i++ )
		{
			_bees[i] = _beeEffect.Emit( at, 0f );
			_orbitRadius[i] = 0.25f + (0.75f * MathF.Sqrt( (float)rng.NextDouble() ));
			_orbitSpeed[i] = (2.2f + (3.5f * (float)rng.NextDouble())) * (rng.NextDouble() < 0.5 ? -1f : 1f);
			_orbitPhase[i] = (float)rng.NextDouble() * MathF.Tau;
			_bob[i] = (float)rng.NextDouble() * 100f;
			_orbitPlane[i] = Rotation.From( ((float)rng.NextDouble() * 140f) - 70f, (float)rng.NextDouble() * 360f, 0f );
		}
	}

	ParticleEffect CreateEffect( string name, int count, Texture texture, bool lit )
	{
		var go = new GameObject( true, name );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.Parent = _effectObject;
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;

		// the effect only stores and draws the particles: no emitter, no motion, no curves - UpdateLook writes every field
		var effect = go.Components.Create<ParticleEffect>( false );
		effect.MaxParticles = count;
		effect.Lifetime = 1e7f;
		effect.StartVelocity = 0f;
		effect.Damping = 0f;
		effect.ApplyColor = false;
		effect.ApplyAlpha = false;
		effect.ApplyShape = false;
		effect.ApplyRotation = false;
		effect.Collision = false;
		var renderer = go.Components.Create<ParticleSpriteRenderer>( false );
		renderer.Sprite = Sprite.FromTexture( texture );
		renderer.TextureFilter = FilterMode.Point;
		renderer.Lighting = lit;
		renderer.Shadows = false;
		renderer.Additive = false;
		renderer.Opaque = false;
		renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		renderer.FogStrength = 1f;
		effect.Enabled = true;
		renderer.Enabled = true;
		return effect;
	}

	void UpdateLook( float dt )
	{
		var centre = WorldPosition;
		var camera = Scene.Camera;
		if ( Dispersing )
			_buzz.Stop( DisperseSeconds );
		else if ( camera is not null && camera.IsValid() )
			_buzz.Update( centre, camera.WorldPosition, BuzzHearMeters, 1f );

		if ( _bees is null )
			return;

		// grows in over half a second; on dispersal the bees fly outward and everything fades
		_shown = MathX.Approach( _shown, Dispersing ? 0f : 1f, dt / (Dispersing ? MathF.Max( 0.5f, DisperseSeconds ) : 0.5f) );
		if ( Dispersing )
			_scatter += dt;

		var unit = TerrainWorldUnits.MetersToEngine( 1f );
		var radius = CloudRadiusMeters * unit;
		var clock = Time.Now;

		for ( var i = 0; i < _puffs.Length; i++ )
		{
			var p = _puffs[i];
			if ( p is null )
				continue;
			var seed = i * 1.7f;
			var drift = new Vector3(
				MathF.Sin( (clock * 0.7f) + seed ),
				MathF.Sin( (clock * 0.53f) + (seed * 2.1f) ),
				0.6f * MathF.Sin( (clock * 0.61f) + (seed * 3.3f) ) ) * (radius * 0.35f);
			p.Position = centre + drift;
			p.Velocity = Vector3.Zero;
			p.Size = Vector3.One * (radius * (1.5f + (0.35f * MathF.Sin( (clock * 0.4f) + seed ))) * (1f + (0.6f * _scatter)));
			p.Angles = new Angles( 0f, 0f, (seed * 50f) + (clock * 8f * (i % 2 == 0 ? 1f : -1f)) );
			p.Color = CloudTint;
			p.Alpha = CloudOpacity * _shown;
		}

		var spread = 1f + (2.5f * _scatter);
		var size = BeeSizeMeters * unit;
		for ( var i = 0; i < _bees.Length; i++ )
		{
			var b = _bees[i];
			if ( b is null )
				continue;
			var angle = _orbitPhase[i] + (clock * _orbitSpeed[i]);
			var r = _orbitRadius[i] * radius * spread;
			var local = new Vector3( MathF.Cos( angle ) * r, MathF.Sin( angle ) * r, 0.15f * radius * MathF.Sin( (clock * 3.1f) + _bob[i] ) );
			b.Position = centre + (_orbitPlane[i] * local);
			b.Velocity = Vector3.Zero;
			b.Size = Vector3.One * size;
			b.Angles = new Angles( 0f, 0f, 0f );
			b.Color = Color.White;
			b.Alpha = _shown;
		}
	}
}
