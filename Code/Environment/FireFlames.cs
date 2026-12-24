using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Rendering;

namespace Survival;

/// <summary>
/// Visible fire, built in layers like Valheim's (Mark 2026-11-30: "layer the flames ... look at valheims flames"). Each
/// layer is its own set of engine particle sprites, emitted once and written by hand every frame like
/// <see cref="SmokeColumn"/>, drawn unlit and point-filtered from flipbooks in <see cref="SpriteFolder"/>
/// (<c>Tools/small_textures/make_fire_sprites.py</c>):
/// <list type="bullet">
/// <item><b>Glow</b> - one soft disc on the bed, flickering: the hot coals under the fire.</item>
/// <item><b>Core</b> - a few broad white-yellow flames that stand on the bed and never leave it, flickering in height:
/// the fire always has a solid heart.</item>
/// <item><b>Flames</b> - forked orange flames born in the bed that swell, rise a little and fade: the bulk. Drawn
/// blended, not additive, so they read orange in daylight too.</item>
/// <item><b>Licks</b> - thin red-orange tongues that tear off the top of the bulk and climb to <see cref="HeightMeters"/>.</item>
/// <item><b>Embers</b> - hard little squares that spiral up far above the flames and wink out.</item>
/// <item><b>Smoke</b> - optional dark lit puffs rising above (the campfire).</item>
/// </list>
/// Every flame sprite plays its flipbook (the flame licks upward inside the sprite) from its own frame: the engine's
/// sprite animation runs one clock per renderer (a particle's <c>Frame</c> is ignored), so a flipbook layer is one renderer
/// per frame and each flame shows in the copy for its current frame (the others are drawn at size 0). The layers lean
/// downwind (<see cref="WindSystem"/>) and, on a moving source, trail behind it by <see cref="Follow01"/> (the core and
/// the glow always ride on the source). The light that goes with a fire stays a <see cref="PointLight"/> +
/// <see cref="FireLightFlicker"/> (local lights are stepped by pixel_lit's <c>PixelLightSteps</c>): this component only draws.
/// <para>Enable / disable it with whatever turns the fire on: the particles are built in OnEnabled and removed in
/// OnDisabled. <see cref="BurnSeconds"/> lets a fire die down on its own (a stuck fire arrow). Purely local on every
/// machine; a dedicated server builds nothing. Sizes are metres and do not follow the object's scale.</para>
/// </summary>
[Title( "Fire Flames" )]
public sealed class FireFlames : Component
{
	public const string SpriteFolder = "materials/environment/shared/fire";
	const int FlipbookFrames = 6;

	[Property, Group( "Fire" ), Title( "Origin (m)" ), Description( "Where the fire stands (the bed), local metres (rotation applies, scale does not)." )]
	public Vector3 OriginMeters { get; set; }

	[Property, Group( "Fire" ), Title( "Height (m)" ), Range( 0.02f, 4f ), Description( "How high the licks climb; the core is about two thirds of it." )]
	public float HeightMeters { get; set; } = 0.7f;

	[Property, Group( "Fire" ), Title( "Base Width (m)" ), Range( 0.01f, 3f ), Description( "Diameter of the bed the flames stand in." )]
	public float BaseWidthMeters { get; set; } = 0.45f;

	[Property, Group( "Fire" ), Title( "Flame Life (s)" ), Range( 0.1f, 3f ), Description( "Seconds a flame lives from the bed to gone (each up to 20 % faster or slower); licks live a bit less, embers three times as long." )]
	public float FlameSeconds { get; set; } = 0.8f;

	[Property, Group( "Fire" ), Title( "Follow (0-1)" ), Range( 0f, 1f ), Description( "1 = the flames move with the source; lower = a moving source (an arrow) leaves them behind as a short trail." )]
	public float Follow01 { get; set; } = 1f;

	[Property, Group( "Fire" ), Title( "Wind Lean (m)" ), Range( 0f, 2f ), Description( "How far downwind the top of the fire bends at full wind." )]
	public float WindLeanMeters { get; set; } = 0.15f;

	[Property, Group( "Fire" ), Title( "Burn Time (s)" ), Range( 0f, 600f ), Description( "0 = burns while enabled; otherwise dies down after this long." )]
	public float BurnSeconds { get; set; }

	[Property, Group( "Layers" ), Title( "Core Flames" ), Range( 0, 8 ), Description( "Broad white-yellow flames that stand on the bed." )]
	public int CoreCount { get; set; } = 3;

	[Property, Group( "Layers" ), Title( "Flames" ), Range( 0, 30 ), Description( "Forked orange flames that swell, rise a little and fade: the bulk of the fire." )]
	public int FlameCount { get; set; } = 8;

	[Property, Group( "Layers" ), Title( "Licks" ), Range( 0, 30 ), Description( "Thin tongues that tear off the top and climb to the full height." )]
	public int LickCount { get; set; } = 6;

	[Property, Group( "Layers" ), Title( "Embers" ), Range( 0, 40 ), Description( "Sparks that spiral up far above the flames." )]
	public int EmberCount { get; set; } = 6;

	[Property, Group( "Layers" ), Title( "Ember Rise (m)" ), Range( 0f, 10f ), Description( "How far above the bed an ember climbs before it is gone." )]
	public float EmberRiseMeters { get; set; } = 2f;

	[Property, Group( "Layers" ), Title( "Smoke Puffs" ), Range( 0, 20 ), Description( "Dark lit puffs rising above the fire (0 = none)." )]
	public int SmokeCount { get; set; }

	[Property, Group( "Layers" ), Title( "Smoke Rise (m)" ), Range( 0f, 10f )]
	public float SmokeRiseMeters { get; set; } = 2.5f;

	[Property, Group( "Layers" ), Title( "Glow (0-1)" ), Range( 0f, 1f ), Description( "The soft hot disc on the bed (0 = none)." )]
	public float GlowStrength { get; set; } = 0.35f;

	[Property, Group( "Look" ), Title( "Brightness" ), Range( 0.1f, 4f ), Description( "Multiplies the flame colours (bloom picks up the bright core)." )]
	public float Brightness { get; set; } = 1.6f;

	[Property, Group( "Look" ), Title( "Flipbook (fps)" ), Range( 1f, 30f ), Description( "How fast each flame plays its 6 frames." )]
	public float FlipbookFps { get; set; } = 12f;

	[Property, Group( "Look" ), Title( "Core Tint" )]
	public Color CoreTint { get; set; } = new( 1f, 0.92f, 0.65f );

	[Property, Group( "Look" ), Title( "Flame Tint" )]
	public Color FlameTint { get; set; } = new( 1f, 0.52f, 0.14f );

	[Property, Group( "Look" ), Title( "Lick Tint" )]
	public Color LickTint { get; set; } = new( 0.9f, 0.24f, 0.05f );

	[Property, Group( "Look" ), Title( "Ember Tint" )]
	public Color EmberTint { get; set; } = new( 1f, 0.78f, 0.35f );

	[Property, Group( "Look" ), Title( "Smoke Tint" ), Description( "Albedo of the lit smoke puffs." )]
	public Color SmokeTint { get; set; } = new( 0.12f, 0.11f, 0.1f );

	enum LayerKind { Glow, Core, Flame, Lick, Ember, Smoke }

	sealed class Layer
	{
		public LayerKind Kind;
		public int Count;
		/// <summary>[frame][particle]: one renderer per flipbook frame, every particle in each (1 frame = no flipbook).</summary>
		public Particle[][] Copies;
		/// <summary>Per particle: the bed centre it was born over (trails a moving source) and its spot in the bed.</summary>
		public Vector3[] Birth, Spot;
		public float[] Period, Offset, Seed, LastT;
	}

	/// <summary>Sprites are shared by every fire (arrows light one per shot): built once per texture set.</summary>
	static readonly Dictionary<string, Sprite> SpriteCache = new();

	GameObject _effectRoot;
	readonly List<Layer> _layers = new();
	float _age;
	float _strength;
	Vector3 _lastOrigin;

	Vector3 OriginWorld => WorldPosition + (WorldRotation * (OriginMeters * TerrainWorldUnits.MetersToEngine( 1f )));

	static Sprite LoadSprite( string path )
	{
		if ( SpriteCache.TryGetValue( path, out var cached ) && cached is not null )
			return cached;
		var texture = Texture.Load( FileSystem.Mounted, path );
		if ( texture is null || !texture.IsValid() )
		{
			Log.Warning( $"FireFlames: no sprite at {path}" );
			return null;
		}

		var sprite = Sprite.FromTexture( texture );
		SpriteCache[path] = sprite;
		return sprite;
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_culled = false;
		_nextCullCheck = 0;
		if ( Application.IsHeadless )
			return;

		var origin = OriginWorld;
		// Parented to the scene, not this object: a scaled parent (an arrow visual, the torch stick) would scale the sprites.
		_effectRoot = new GameObject( true, "fire_flames" );
		_effectRoot.NetworkMode = NetworkMode.Never;
		_effectRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_effectRoot.Parent = Scene;
		_effectRoot.WorldPosition = origin;

		var seed0 = (GameObject.Id.GetHashCode() & 0xFFFF) * 0.0137f;
		// draw order: blended bulk first, then the additive layers over it, smoke last
		AddLayer( LayerKind.Glow, GlowStrength > 0f ? 1 : 0, "fire_glow", 1, additive: true, origin, seed0 );
		AddLayer( LayerKind.Flame, Math.Clamp( FlameCount, 0, 30 ), "flame_body", FlipbookFrames, additive: false, origin, seed0 );
		AddLayer( LayerKind.Core, Math.Clamp( CoreCount, 0, 8 ), "flame_core", FlipbookFrames, additive: true, origin, seed0 );
		AddLayer( LayerKind.Lick, Math.Clamp( LickCount, 0, 30 ), "flame_lick", FlipbookFrames, additive: true, origin, seed0 );
		AddLayer( LayerKind.Ember, Math.Clamp( EmberCount, 0, 40 ), "fire_spark", 1, additive: true, origin, seed0 );
		AddLayer( LayerKind.Smoke, Math.Clamp( SmokeCount, 0, 20 ), null, 1, additive: false, origin, seed0 );

		_age = 0f;
		_strength = 1f;
		_lastOrigin = origin;
	}

	void AddLayer( LayerKind kind, int count, string spriteName, int frames, bool additive, Vector3 origin, float seed0 )
	{
		if ( count <= 0 )
			return;
		var smoke = kind == LayerKind.Smoke;
		var sprites = new Sprite[frames];
		for ( var k = 0; k < frames; k++ )
		{
			sprites[k] = LoadSprite( smoke ? SmokeColumn.PuffTexturePath
				: frames == 1 ? $"{SpriteFolder}/{spriteName}.png" : $"{SpriteFolder}/{spriteName}_{k}.png" );
			if ( sprites[k] is null )
				return;
		}

		var layer = new Layer
		{
			Kind = kind,
			Count = count,
			Copies = new Particle[frames][],
			Birth = new Vector3[count],
			Spot = new Vector3[count],
			Period = new float[count],
			Offset = new float[count],
			Seed = new float[count],
			LastT = new float[count],
		};
		var name = $"fire_{kind.ToString().ToLowerInvariant()}";
		for ( var k = 0; k < frames; k++ )
			layer.Copies[k] = BuildRenderer( frames > 1 ? $"{name}_{k}" : name, sprites[k], count, additive, smoke, origin );

		var k0 = ((int)kind + 1) * 101;
		var unit = TerrainWorldUnits.MetersToEngine( 1f );
		for ( var i = 0; i < count; i++ )
		{
			layer.Period[i] = 0.8f + (0.4f * Hash( seed0, k0 + (i * 3) + 1 ));
			layer.Offset[i] = (i + (0.7f * Hash( seed0, k0 + (i * 3) + 2 ))) / count;
			layer.Seed[i] = Hash( seed0, k0 + (i * 3) + 3 ) * 100f;
			layer.LastT[i] = 1f;
			layer.Birth[i] = origin;
			// the core keeps one spot for good, spread round the middle of the bed
			if ( kind == LayerKind.Core )
			{
				var a = ((i + (0.5f * Hash( seed0, k0 + i ))) / count) * MathF.Tau;
				var r = (count == 1 ? 0f : 0.18f) * BaseWidthMeters;
				layer.Spot[i] = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0f ) * (r * unit);
			}
		}

		_layers.Add( layer );
	}

	/// <summary>One particle effect + sprite renderer under the effect root, with <paramref name="count"/> particles emitted once (drawn at size 0 until written).</summary>
	Particle[] BuildRenderer( string name, Sprite sprite, int count, bool additive, bool smoke, Vector3 origin )
	{
		var go = new GameObject( true, name );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.Parent = _effectRoot;
		go.LocalPosition = Vector3.Zero;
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
		renderer.Sprite = sprite;
		renderer.TextureFilter = FilterMode.Point;
		renderer.Lighting = smoke;
		renderer.Shadows = false;
		renderer.Additive = additive;
		renderer.Opaque = false;
		renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;
		renderer.SortMode = smoke ? ParticleSpriteRenderer.ParticleSortMode.ByDistance : ParticleSpriteRenderer.ParticleSortMode.Unsorted;
		renderer.DepthFeather = TerrainWorldUnits.MetersToEngine( smoke ? 0.5f : 0.05f );
		renderer.FogStrength = 1f;
		effect.Enabled = true;
		renderer.Enabled = true;

		var particles = new Particle[count];
		for ( var i = 0; i < count; i++ )
		{
			particles[i] = effect.Emit( origin, 0f );
			particles[i].Size = Vector3.Zero;
		}

		return particles;
	}

	protected override void OnDisabled()
	{
		if ( _effectRoot.IsValid() )
			_effectRoot.Destroy();
		_effectRoot = null;
		_layers.Clear();
		base.OnDisabled();
	}

	static float Hash( float a, float b )
	{
		var v = MathF.Sin( (a * 12.9898f) + (b * 78.233f) ) * 43758.5453f;
		return v - MathF.Floor( v );
	}

	/// <summary>Past this from the camera the flame sprites hold still (not animated).</summary>
	[Property] public float CullMeters { get; set; } = 120f;
	double _nextCullCheck;
	bool _culled;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _layers.Count == 0 || !_effectRoot.IsValid() )
			return;

		_age += Time.Delta;

		// Far fires (camp fires, scav torches, never culled before 2026-12-24): no per-frame sprite work past CullMeters, checked 4 times a second.
		if ( Time.NowDouble >= _nextCullCheck )
		{
			_nextCullCheck = Time.NowDouble + 0.25;
			var camera = Scene?.Camera;
			var cull = TerrainWorldUnits.MetersToEngine( CullMeters );
			// Only the animation stops: the sprites stay as they are (switching the root off would end its particles).
			_culled = camera is { IsValid: true } && (camera.WorldPosition - OriginWorld).LengthSquared > cull * cull;
		}
		if ( _culled )
			return;
		if ( BurnSeconds > 0f )
			_strength = Math.Clamp( 1f - ((_age - BurnSeconds) / 1.5f), 0f, 1f );
		if ( _strength <= 0f )
		{
			Enabled = false;
			return;
		}

		var origin = OriginWorld;
		_effectRoot.WorldPosition = origin;
		var moved = origin - _lastOrigin;
		_lastOrigin = origin;

		var wind = WindSystem.Current;
		var hasWind = wind is not null && wind.IsValid();
		var frame = new FireFrame
		{
			Unit = TerrainWorldUnits.MetersToEngine( 1f ),
			Origin = origin,
			Moved = moved,
			Clock = Time.Now,
			WindDir = hasWind ? wind.Direction.WithZ( 0f ).Normal : Vector3.Forward,
			WindStrength = hasWind ? 0.3f + (0.7f * wind.Strength01) : 0.4f,
			Follow = Math.Clamp( Follow01, 0f, 1f ),
			Life = MathF.Max( 0.1f, FlameSeconds ),
		};
		frame.Side = new Vector3( -frame.WindDir.y, frame.WindDir.x, 0f );
		// one shared flicker for the whole fire: the core and the glow breathe together
		frame.Flicker = (0.55f * MathF.Sin( frame.Clock * 9.3f )) + (0.3f * MathF.Sin( (frame.Clock * 15.7f) + 1.3f )) + (0.15f * MathF.Sin( (frame.Clock * 23.1f) + 2.1f ));

		foreach ( var layer in _layers )
		{
			for ( var i = 0; i < layer.Count; i++ )
				UpdateParticle( layer, i, frame );
		}
	}

	struct FireFrame
	{
		public float Unit, Clock, WindStrength, Follow, Life, Flicker;
		public Vector3 Origin, Moved, WindDir, Side;
	}

	/// <summary>0..1 through this particle's loop; a wrap means it is reborn at a new spot in the bed.</summary>
	float Cycle( Layer layer, int i, float span, float spotRadius01, in FireFrame f )
	{
		var t = ((f.Clock / (span * layer.Period[i])) + layer.Offset[i]) % 1f;
		// the bulk keeps most of the way up with a moving source (the fire stays on it); licks, embers and smoke trail
		var follow = layer.Kind == LayerKind.Flame ? 1f - ((1f - f.Follow) * 0.3f) : f.Follow;
		layer.Birth[i] += f.Moved * follow;
		if ( t < layer.LastT[i] )
		{
			var seed = layer.Seed[i];
			var a = Hash( seed, f.Clock ) * MathF.Tau;
			var r = MathF.Sqrt( Hash( seed + 7f, f.Clock ) ) * 0.5f * BaseWidthMeters * spotRadius01;
			layer.Birth[i] = f.Origin;
			layer.Spot[i] = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0f ) * (r * f.Unit);
		}

		layer.LastT[i] = t;
		return t;
	}

	void UpdateParticle( Layer layer, int i, in FireFrame f )
	{
		var h = HeightMeters;
		var seed = layer.Seed[i];
		var u = f.Unit;
		var lean = WindLeanMeters * f.WindStrength;
		float meters, alpha;
		Color color;
		Vector3 pos;

		switch ( layer.Kind )
		{
			case LayerKind.Glow:
				meters = MathF.Max( BaseWidthMeters * 1.8f, h * 0.6f );
				pos = f.Origin + (Vector3.Up * (h * 0.1f * u));
				alpha = GlowStrength * (0.8f + (0.2f * f.Flicker));
				color = FlameTint;
				break;

			case LayerKind.Core:
			{
				// stands on the bed, breathes in height with the shared flicker plus its own
				var own = MathF.Sin( (f.Clock * 13f) + seed );
				meters = h * 0.62f * (0.85f + (0.3f * Hash( seed, 3f ))) * (1f + (0.1f * f.Flicker) + (0.06f * own));
				var sway = 0.04f * h * MathF.Sin( (f.Clock * 4.1f) + seed );
				pos = f.Origin + layer.Spot[i] + (Vector3.Up * (meters * 0.44f * u)) + (f.WindDir * (lean * 0.35f * u)) + (f.Side * (sway * u));
				alpha = 0.8f;
				color = CoreTint;
				break;
			}

			case LayerKind.Flame:
			{
				var t = Cycle( layer, i, f.Life, 0.8f, f );
				var swell = MathF.Min( 1f, t / 0.15f );
				meters = h * 0.7f * (0.8f + (0.4f * Hash( seed, 5f ))) * swell * (1f - (0.45f * t));
				var rise = 0.3f * h * MathF.Pow( t, 1.1f );
				var pull = 0.35f * t;
				var flick = 0.04f * h * t * MathF.Sin( (f.Clock * 9f) + seed );
				pos = layer.Birth[i] + (layer.Spot[i] * (1f - pull))
					+ (Vector3.Up * (((meters * 0.42f) + rise) * u))
					+ (f.WindDir * (lean * (0.3f + (0.5f * t)) * u)) + (f.Side * (flick * u));
				alpha = 0.9f * swell * MathF.Pow( 1f - t, 1.3f );
				color = Color.Lerp( FlameTint, LickTint, 0.6f * t );
				break;
			}

			case LayerKind.Lick:
			{
				var t = Cycle( layer, i, f.Life * 0.8f, 0.55f, f );
				var appear = MathF.Min( 1f, t / 0.12f );
				meters = h * 0.38f * (0.7f + (0.6f * Hash( seed, 7f ))) * appear * (1f - (0.6f * t));
				var start = h * (0.3f + (0.15f * Hash( seed, 11f )));
				var z = start + ((h - start) * t);
				var flick = 0.07f * h * t * MathF.Sin( (f.Clock * 7f) + seed );
				pos = layer.Birth[i] + (layer.Spot[i] * (1f - (0.4f * t)))
					+ (Vector3.Up * (z * u))
					+ (f.WindDir * (lean * (0.3f + (t * t)) * u)) + (f.Side * (flick * u));
				alpha = appear * MathF.Pow( 1f - t, 1.2f );
				color = Color.Lerp( FlameTint, LickTint, 0.35f + (0.65f * t) );
				break;
			}

			case LayerKind.Ember:
			{
				var t = Cycle( layer, i, f.Life * 3f, 0.7f, f );
				meters = MathF.Max( 0.012f, h * 0.035f ) * (0.7f + (0.6f * Hash( seed, 13f )));
				var z = (h * 0.2f) + (EmberRiseMeters * t);
				// a widening spiral as it climbs
				var swirl = (0.1f * h + (0.25f * EmberRiseMeters * t)) * t;
				var a = (f.Clock * (1.5f + Hash( seed, 17f ))) + seed;
				var curl = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0f ) * swirl;
				pos = layer.Birth[i] + layer.Spot[i] + (Vector3.Up * (z * u)) + (curl * u) + (f.WindDir * (lean * 3f * t * u));
				alpha = MathF.Min( 1f, t / 0.05f ) * (1f - t) * (0.6f + (0.4f * MathF.Sin( (f.Clock * 19f) + seed )));
				color = Color.Lerp( EmberTint, LickTint, t );
				break;
			}

			default: // smoke
			{
				// a thin column off the flame tips that widens and thins as it climbs; a steady climb (an eased one parks the
				// puffs at the top as a cloud), early swell
				var t = Cycle( layer, i, 4f, 0.3f, f );
				meters = (BaseWidthMeters * 0.45f) + (BaseWidthMeters * 1.6f * MathF.Pow( t, 0.6f ));
				var z = (h * 0.8f) + (SmokeRiseMeters * t);
				pos = layer.Birth[i] + (layer.Spot[i] * 0.5f) + (Vector3.Up * (z * u)) + (f.WindDir * (lean * 6f * t * u));
				alpha = 0.3f * MathF.Min( 1f, t / 0.08f ) * MathF.Pow( 1f - t, 1.6f );
				// the puff fills ~80 % of its sprite (SmokeColumn); a lit albedo, so no brightness
				meters *= 1.25f;
				color = SmokeTint;
				break;
			}
		}

		var roll = layer.Kind switch
		{
			LayerKind.Glow or LayerKind.Ember => 0f,
			LayerKind.Smoke => (seed * 3.6f) + (20f * layer.LastT[i]),
			_ => 6f * MathF.Sin( (f.Clock * 2.7f) + seed ),
		};
		var b = layer.Kind switch { LayerKind.Smoke => 1f, LayerKind.Ember => Brightness * 1.5f, _ => Brightness };
		var tint = new Color( color.r * b, color.g * b, color.b * b );
		var size = Vector3.One * (meters * _strength * u);
		var a01 = Math.Clamp( alpha * _strength, 0f, 1f );
		var frames = layer.Copies.Length;
		var shown = frames == 1 ? 0 : (int)((f.Clock * FlipbookFps) + (seed * 7.3f)) % frames;
		for ( var k = 0; k < frames; k++ )
		{
			var p = layer.Copies[k][i];
			p.Position = pos;
			p.Velocity = Vector3.Zero;
			if ( k != shown )
			{
				// another frame's copy: size 0, no fill
				p.Size = Vector3.Zero;
				continue;
			}

			p.Size = size;
			p.Angles = new Angles( 0f, 0f, roll );
			p.Color = tint;
			p.Alpha = a01;
		}
	}
}
