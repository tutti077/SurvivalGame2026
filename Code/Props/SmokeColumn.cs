using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Rendering;

namespace Survival;

/// <summary>
/// A standing column of smoke that marks a place from far off (Mark 2026-11-19: "a trail of smoke that trails into the air
/// ... smoke trails that lead players to crashed stasis pods"). The column is <see cref="PuffCount"/> soft smoke sprites
/// (Mark 2026-11-24: the old opaque faceted blobs "looks like ass"): engine particles this component emits once and then
/// writes itself every frame - one loop, no spawning or destroying after start, the particle effect only draws them. Each
/// puff rides the column with its own period, spacing, size and spin: it leaves <see cref="OriginMeters"/> small, dark and
/// dense, climbs fast off the source and slows as it cools, swells toward <see cref="TopDiameterMeters"/>, pales, bends
/// downwind (<see cref="WindSystem"/>) the higher it gets with a little turbulence on top, and thins to nothing by
/// <see cref="HeightMeters"/>. The column is thick smoke, not a veil (Mark 2026-12-15: things behind it showed "TOO clearly
/// through it like i have some ir vision"): a puff's core is solid and only its rim is wispy, and it keeps
/// <see cref="Opacity"/> longer on the way up, so the core of the column covers what stands behind it and the edges and
/// the top stay see-through. The sprite (<see cref="PuffTexturePath"/>, <c>Tools/small_textures/make_smoke_puff.py</c>)
/// is point filtered like every texture in the game and lit by the scene, so the column darkens at dusk on its own; depth
/// feathering keeps it from cutting a line where it meets the ground. Purely local on every machine (nothing is networked
/// or saved); a dedicated server builds none.
/// <para>The column is a function of WHERE it stands and the scene clock (puff phases, wander and spin come from a hash of
/// its position and <c>Time.Now</c>), so two columns at one place are the same column: the far stand-in
/// (<c>TerrainWorldManager.FarSmoke.cs</c>, a bare object carrying only this component out to the far-tree range) and the
/// crashed pod's own column swap without a puff moving (Mark 2026-11-23: "make the LOD smoke stack move even from far
/// away"). <see cref="FadeIn"/> grows it from nothing when it appears ("dont make it just pop in").</para>
/// <para>The far-tree ring is drawn after every translucent (it fogs itself after the fog pass), so on its own it painted
/// the far trees behind a column straight over the smoke. Every live column therefore hands its puffs to the ring
/// (<see cref="WriteRingOcclusion"/>, <c>TerrainWorldManager.FarSmoke.cs</c>) and the ring screens its trees out behind
/// them as the smoke would have covered them (pixel_lit.shader, RingSmokeTransmittance).</para>
/// <para>With <see cref="StopWhenMinedOut"/> the column dies down once every section of the <see cref="MineableRock"/> on
/// the same object is gone (the crashed pod has been taken apart).</para>
/// </summary>
[Title( "Smoke Column" )]
public sealed class SmokeColumn : Component
{
	public const string PuffTexturePath = "materials/environment/shared/smoke_puff.png";
	const float SpriteFill = 1.25f;
	/// <summary>The sprites' soft-particle fade against what stands behind them (metres); the ring's occlusion uses the same.</summary>
	const float DepthFeatherMeters = 1.5f;

	/// <summary>Every column that is drawing, for the far-tree ring's occlusion (<see cref="WriteRingOcclusion"/>).</summary>
	internal static readonly List<SmokeColumn> Live = new();

	[Property, Group( "Column" ), Title( "Origin (m)" ), Description( "Where the smoke leaves the object, local metres." )]
	public Vector3 OriginMeters { get; set; } = new( 0f, 0f, 0.8f );

	[Property, Group( "Column" ), Title( "Height (m)" ), Range( 5f, 150f ), Description( "How high a puff climbs before it is gone. 60 m clears the elms and reads from 200 m and more." )]
	public float HeightMeters { get; set; } = 60f;

	[Property, Group( "Column" ), Title( "Rise Time (s)" ), Range( 2f, 120f ), Description( "Seconds an average puff takes from the origin to the top (each puff is up to 15 % faster or slower)." )]
	public float RiseSeconds { get; set; } = 26f;

	/// <summary>Puffs in the column. The foot is solid when the sprite's solid core (about half its square) is wider than the
	/// gap between puffs there, about Height x 1.1 / Puffs: the crashed pod's 100 m column needs about 70 at a 2.6 m base.</summary>
	[Property, Group( "Column" ), Title( "Puffs" ), Range( 4, 80 )]
	public int PuffCount { get; set; } = 26;

	[Property, Group( "Column" ), Title( "Base Diameter (m)" ), Range( 0.1f, 10f )]
	public float BaseDiameterMeters { get; set; } = 1.1f;

	[Property, Group( "Column" ), Title( "Top Diameter (m)" ), Range( 0.5f, 40f )]
	public float TopDiameterMeters { get; set; } = 11f;

	[Property, Group( "Column" ), Title( "Downwind Lean (m)" ), Range( 0f, 80f ), Description( "How far downwind the top of the column stands from its foot at full wind." )]
	public float LeanMeters { get; set; } = 22f;

	[Property, Group( "Column" ), Title( "Wander (m)" ), Range( 0f, 10f ), Description( "Turbulent drift of each puff off the centre line near the top." )]
	public float WanderMeters { get; set; } = 2.5f;

	[Property, Group( "Look" ), Title( "Opacity (0-1)" ), Range( 0.05f, 1f ), Description( "How solid a puff is just above the source; it thins steadily from there to nothing at the top. 1 = the core of the column covers what is behind it (Mark 2026-12-15: at 0.8 things behind read too clearly)." )]
	public float Opacity { get; set; } = 1f;

	[Property, Group( "Look" ), Title( "Tint At The Foot" )]
	public Color FootTint { get; set; } = new( 0.1f, 0.095f, 0.095f );

	[Property, Group( "Look" ), Title( "Tint At The Top" )]
	public Color TopTint { get; set; } = new( 0.45f, 0.45f, 0.47f );

	[Property, Group( "Column" ), Title( "Fade In" ), Description( "Start from nothing and grow in over a few seconds (the far stand-in entering range); off = standing at once." )]
	public bool FadeIn { get; set; }

	[Property, Group( "Column" ), Title( "Stop When Mined Out" ), Description( "The column dies down once the Mineable Rock on this object has no section left." )]
	public bool StopWhenMinedOut { get; set; }

	GameObject _effectObject;
	ParticleEffect _effect;
	Particle[] _puffs;
	/// <summary>Per puff: period scale, phase offset, size scale, spin seed, turbulence seed.</summary>
	float[] _period, _offset, _size, _spin, _seed;
	MineableRock _rock;
	/// <summary>Offset of this column's clock from the scene clock, from its position.</summary>
	float _phase;
	float _strength = 1f;

	/// <summary>0-1 from a position (engine units, rounded to the metre) and a salt: the same place gives the same column.</summary>
	static float PlaceHash( Vector3 position, float salt )
	{
		var m = position / TerrainWorldUnits.MetersToEngine( 1f );
		var v = MathF.Sin( (MathF.Round( m.x ) * 12.9898f) + (MathF.Round( m.y ) * 78.233f) + (MathF.Round( m.z ) * 37.719f) + (salt * 4.1414f) ) * 43758.5453f;
		return v - MathF.Floor( v );
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( Application.IsHeadless )
			return;
		var texture = Texture.Load( FileSystem.Mounted, PuffTexturePath );
		if ( texture is null || !texture.IsValid() )
		{
			Log.Warning( $"SmokeColumn: no puff texture at {PuffTexturePath}" );
			return;
		}

		_rock = StopWhenMinedOut ? Components.Get<MineableRock>() : null;
		var count = Math.Clamp( PuffCount, 4, 80 );

		// the effect only stores and draws the puffs: no emitter, no motion, no curves - OnUpdate writes every field
		_effectObject = new GameObject( true, "smoke_puffs" );
		_effectObject.NetworkMode = NetworkMode.Never;
		_effectObject.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_effectObject.Parent = GameObject;
		_effectObject.LocalPosition = Vector3.Zero;
		_effectObject.LocalRotation = Rotation.Identity;
		_effect = _effectObject.Components.Create<ParticleEffect>( false );
		_effect.MaxParticles = count;
		_effect.Lifetime = 1e7f;
		_effect.StartVelocity = 0f;
		_effect.Damping = 0f;
		_effect.ApplyColor = false;
		_effect.ApplyAlpha = false;
		_effect.ApplyShape = false;
		_effect.ApplyRotation = false;
		_effect.Collision = false;
		var renderer = _effectObject.Components.Create<ParticleSpriteRenderer>( false );
		renderer.Sprite = Sprite.FromTexture( texture );
		renderer.TextureFilter = FilterMode.Point;
		renderer.Lighting = true;
		renderer.Shadows = false;
		renderer.Additive = false;
		renderer.Opaque = false;
		renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		renderer.DepthFeather = TerrainWorldUnits.MetersToEngine( DepthFeatherMeters );
		renderer.FogStrength = 1f;
		_effect.Enabled = true;
		renderer.Enabled = true;

		_puffs = new Particle[count];
		_period = new float[count];
		_offset = new float[count];
		_size = new float[count];
		_spin = new float[count];
		_seed = new float[count];
		var foot = WorldPosition + (WorldRotation * (OriginMeters * TerrainWorldUnits.MetersToEngine( 1f )));
		for ( var i = 0; i < count; i++ )
		{
			_puffs[i] = _effect.Emit( foot, 0f );
			// one period for every puff and a small jitter on the start, so they stay spread evenly up the column: periods of
			// 0.85-1.15 drifted the puffs into bunches with pale gaps between them (PC test 2026-12-15, seen from 320 m)
			_period[i] = 1f;
			_offset[i] = (i + (0.35f * PlaceHash( WorldPosition, (i * 5) + 2 ))) / count;
			_size[i] = 0.75f + (0.5f * PlaceHash( WorldPosition, (i * 5) + 3 ));
			_spin[i] = PlaceHash( WorldPosition, (i * 5) + 4 );
			_seed[i] = PlaceHash( WorldPosition, (i * 5) + 5 ) * 100f;
		}
		_phase = PlaceHash( WorldPosition, 0f ) * RiseSeconds;
		if ( FadeIn )
			_strength = 0f;
		Live.Add( this );
	}

	protected override void OnDestroy()
	{
		Live.Remove( this );
		if ( _effectObject.IsValid() )
			_effectObject.Destroy();
		base.OnDestroy();
	}

	/// <summary>Where the column stands (engine units), for picking the ones nearest the camera.</summary>
	internal Vector3 FootPosition => WorldPosition + (WorldRotation * (OriginMeters * TerrainWorldUnits.MetersToEngine( 1f )));

	/// <summary>
	/// The column as the far-tree ring's occlusion reads it (pixel_lit.shader RingSmokeTransmittance), into
	/// <paramref name="data"/> from <paramref name="at"/>: ( bounds min, depth feather ), ( bounds max, puff count ), then
	/// per puff ( centre, half the sprite's size ) and ( alpha, 0, 0, 0 ), engine units. The puffs as drawn this frame, so
	/// the ring screens its trees out exactly behind the smoke that is there. Returns the entries written (0 when the
	/// column is not drawing or does not fit).
	/// </summary>
	internal int WriteRingOcclusion( Vector4[] data, int at )
	{
		if ( _puffs is null || !Active || _effectObject is null || !_effectObject.IsValid() )
			return 0;
		var needed = 2 + (_puffs.Length * 2);
		if ( at + needed > data.Length )
			return 0;

		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		var n = 0;
		for ( var i = 0; i < _puffs.Length; i++ )
		{
			var p = _puffs[i];
			if ( p is null || p.Alpha < 0.01f )
				continue;
			var half = p.Size.x * 0.5f;
			var extent = new Vector3( half );
			min = Vector3.Min( min, p.Position - extent );
			max = Vector3.Max( max, p.Position + extent );
			data[at + 2 + (n * 2)] = new Vector4( p.Position, half );
			data[at + 3 + (n * 2)] = new Vector4( p.Alpha, 0f, 0f, 0f );
			n++;
		}
		if ( n == 0 )
			return 0;
		data[at] = new Vector4( min, TerrainWorldUnits.MetersToEngine( DepthFeatherMeters ) );
		data[at + 1] = new Vector4( max, n );
		return 2 + (n * 2);
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _puffs is null )
			return;

		var minedOut = _rock is not null && IsMinedOut( _rock );
		_strength = MathX.Approach( _strength, minedOut ? 0f : 1f, Time.Delta / 6f );
		var clock = Time.Now + _phase;

		var unit = TerrainWorldUnits.MetersToEngine( 1f );
		var wind = WindSystem.Current;
		var windDir = wind is not null ? wind.Direction.WithZ( 0f ).Normal : Vector3.Forward;
		var windStrength = wind is not null ? 0.35f + (0.65f * wind.Strength01) : 0.5f;
		var side = new Vector3( -windDir.y, windDir.x, 0f );
		var foot = WorldPosition + (WorldRotation * (OriginMeters * unit));
		var rise = MathF.Max( 2f, RiseSeconds );
		// the whole column sways a little as gusts come and go
		var sway = MathF.Sin( clock * 0.13f ) * 0.25f;

		for ( var i = 0; i < _puffs.Length; i++ )
		{
			var p = _puffs[i];
			if ( p is null )
				continue;

			var t = ((clock / (rise * _period[i])) + _offset[i]) % 1f;
			var seed = _seed[i];
			// hot off the source it climbs a little faster, then slows as it cools and spreads (a stronger ease strings
			// the small puffs at the foot out into beads: at 1.25 trees showed through the lowest few metres)
			var climb = 1f - MathF.Pow( 1f - t, 1.1f );
			// bends downwind more the higher it stands; turbulence grows with age
			var lean = LeanMeters * windStrength * (1f + sway) * MathF.Pow( t, 1.5f );
			var wander = WanderMeters * t * (MathF.Sin( (clock * 0.37f) + seed ) + (0.5f * MathF.Sin( (clock * 0.91f) + (seed * 2.3f) )));
			var bob = WanderMeters * 0.6f * t * MathF.Sin( (clock * 0.29f) + (seed * 1.7f) );
			var position = foot + (Vector3.Up * (HeightMeters * climb * unit)) + (windDir * ((lean + bob) * unit)) + (side * (wander * unit));

			var swell = BaseDiameterMeters + ((TopDiameterMeters - BaseDiameterMeters) * MathF.Pow( t, 0.6f ));
			// the sprite's smoke fills about 80 % of its square: draw the square that much larger than the puff
			// every puff is full size at the foot, where they are smallest and a small one leaves a hole, and takes its own
			// size by a tenth of the way up
			var size = 1f + ((_size[i] - 1f) * MathF.Min( 1f, t / 0.1f ));
			var meters = swell * size * SpriteFill * (0.6f + (0.4f * _strength));
			// fades in over the first 1.5 % (no pop at the source, but dense right at it), then thins steadily to nothing at
			// the top: (1 - t)^1.3 gave up a third of a puff's density by mid-height, and the whole column read as a veil
			var birth = MathF.Min( 1f, t / 0.015f );
			var alpha = Opacity * birth * (1f - t) * _strength;

			// spin: either way, quick near the source, lazy near the top
			var spinRate = ((_spin[i] * 2f) - 1f) * 14f;
			var roll = (_spin[i] * 360f) + (clock * spinRate * (1f - (0.6f * t)));

			p.Position = position;
			p.Velocity = Vector3.Zero;
			p.Size = Vector3.One * (meters * unit);
			p.Angles = new Angles( 0f, 0f, roll );
			p.Color = Color.Lerp( FootTint, TopTint, MathF.Min( 1f, t * 1.6f ) );
			p.Alpha = alpha;
		}
	}

	static bool IsMinedOut( MineableRock rock )
	{
		var count = rock.Sections.Count;
		if ( count == 0 )
			return false;
		var all = count >= 31 ? -1 : (1 << count) - 1;
		return (rock.BrokenMask & all) == all;
	}
}
