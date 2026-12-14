using Sandbox;

namespace Survival;

/// <summary>
/// Scene-wide wind. The host owns the wind <b>direction</b> and base strength (picked at random
/// on start, then slowly drifting, synced to clients); every client simulates its own gusts on
/// top, because gusts never need to line up between players. Once per frame the result is
/// published to every shader in the scene through <see cref="Scene.RenderAttributes"/> — grass,
/// trees and anything else that sways read the same three values, so there is no per-object cost.
///
/// Shader attributes: <c>WindDirection</c> (unit XY vector), <c>WindStrength</c> (host base, 0–1),
/// <c>WindGust</c> (local gust contribution, 0–1: trees and the sea add the two strengths).
/// <para>
/// Grass does not read the scene-wide gust (Mark 2026-11-18: "it randomly freaks out all together at once, there should be
/// like invisible orbs that float through the fields and make the grass wiggle when it hits them"). Its gusts are
/// <b>orbs</b>: up to <see cref="MaxOrbs"/> discs that appear round the camera, drift downwind and fade, published as
/// <c>WindOrb0..7</c> (centre xy and radius in engine units, strength); grass_blade.shader leans and shivers the clumps
/// inside one. The breeze under them is a noise field that slides downwind by <c>WindFieldOffset</c>, accumulated here so
/// a change of heading only changes where the field goes next (the shader used to multiply the heading by the clock,
/// which swung the whole field faster the longer the session had run). Orbs are local to each client, like every gust.
/// </para>
/// </summary>
[Title( "Wind System" )]
[Icon( "air" )]
public sealed class WindSystem : Component
{
	public static WindSystem Current { get; private set; }

	const string AttrDirection = "WindDirection";
	const string AttrStrength = "WindStrength";
	const string AttrGust = "WindGust";
	const string AttrFieldOffset = "WindFieldOffset";
	static readonly string[] AttrOrbs = { "WindOrb0", "WindOrb1", "WindOrb2", "WindOrb3", "WindOrb4", "WindOrb5", "WindOrb6", "WindOrb7" };
	/// <summary>Orb slots in grass_blade.shader.</summary>
	public const int MaxOrbs = 8;

	[Property, Group( "Wind" ), Title( "Wind Enabled" ), Description( "Off = every tree and grass blade stands still (zero published each frame). Flip live in play; console wind_toggle does the same." )]
	public bool WindEnabled { get; set; } = true;

	[Property, Group( "Direction" ), Title( "Random Heading On Start" ), Description( "Host picks a random heading each session instead of the authored yaw." )]
	public bool RandomHeadingOnStart { get; set; } = true;

	[Property, Group( "Direction" ), Title( "Yaw (degrees)" ), Range( 0f, 360f ), Step( 1f ), Description( "Authored heading, used when Random Heading On Start is off. 0 = +X." )]
	public float YawDegrees { get; set; } = 35f;

	[Property, Group( "Direction" ), Title( "Wander (degrees)" ), Range( 0f, 90f ), Step( 1f ), Description( "How far the host lets the heading drift either side of the session heading." )]
	public float WanderDegrees { get; set; } = 10f;

	[Property, Group( "Direction" ), Title( "Wander Period (s)" ), Range( 5f, 600f ), Step( 5f ), Description( "Roughly how long one full swing of the heading takes." )]
	public float WanderPeriodSeconds { get; set; } = 120f;

	[Property, Group( "Materials" ), Title( "Wind Materials" ), Description( "Materials that receive WindDirection / WindStrength / WindGust directly every frame (Clutter batches do not pick up Scene.RenderAttributes). Add any swaying material here." )]
	public List<Material> WindMaterials { get; set; } = new();

	[Property, Group( "Strength" ), Title( "Base Strength (0–1)" ), Range( 0f, 1f ), Step( 0.05f ), Description( "Steady breeze the grass always leans into, host owned. 0 = dead calm." )]
	public float BaseStrength01 { get; set; } = 0.25f;

	[Property, Group( "Gusts" ), Title( "Gust Strength (0–1)" ), Range( 0f, 1f ), Step( 0.05f ), Description( "Strongest gust added on top of the base. Individual gusts vary between weak and this peak. Simulated locally on every client." )]
	public float GustStrength01 { get; set; } = 0.8f;

	[Property, Group( "Gusts" ), Title( "Gust Period (s)" ), Range( 1f, 60f ), Step( 0.5f ), Description( "Average time between gusts." )]
	public float GustPeriodSeconds { get; set; } = 7f;

	[Property, Group( "Gusts" ), Title( "Gust Variation Period (s)" ), Range( 5f, 300f ), Step( 5f ), Description( "Slow envelope that makes some stretches of gusts weak and others strong." )]
	public float GustVariationPeriodSeconds { get; set; } = 45f;

	[Property, Group( "Grass Breeze" ), Title( "Breeze Drift (m/s)" ), Range( 0f, 30f ), Step( 0.5f ), Description( "How fast the grass's patchy breeze field slides downwind at the default wind; stronger wind slides it faster." )]
	public float BreezeDriftMetersPerSecond { get; set; } = 4f;

	[Property, Group( "Gust Orbs" ), Title( "Orb Count" ), Range( 0, MaxOrbs ), Description( "Gust orbs drifting through the grass round the camera at once (0 = none). Each is a patch of wind the grass wiggles in." )]
	public int OrbCount { get; set; } = 6;

	[Property, Group( "Gust Orbs" ), Title( "Orb Radius Min (m)" ), Range( 1f, 40f ), Step( 0.5f )]
	public float OrbRadiusMinMeters { get; set; } = 5f;

	[Property, Group( "Gust Orbs" ), Title( "Orb Radius Max (m)" ), Range( 1f, 40f ), Step( 0.5f )]
	public float OrbRadiusMaxMeters { get; set; } = 12f;

	[Property, Group( "Gust Orbs" ), Title( "Orb Speed (m/s)" ), Range( 0.5f, 40f ), Step( 0.5f ), Description( "How fast an orb travels downwind at the default wind; stronger wind carries it faster." )]
	public float OrbSpeedMetersPerSecond { get; set; } = 7f;

	[Property, Group( "Gust Orbs" ), Title( "Orb Range (m)" ), Range( 10f, 200f ), Step( 5f ), Description( "Orbs appear within this distance of the camera (a little upwind of it) and are replaced once they drift past 1.4x it." )]
	public float OrbRangeMeters { get; set; } = 70f;

	[Property, Group( "Gust Orbs" ), Title( "Orb Life (s)" ), Range( 2f, 60f ), Step( 1f ), Description( "How long an orb lasts before it fades and another appears elsewhere (each rolls 0.7 to 1.3x this)." )]
	public float OrbLifeSeconds { get; set; } = 10f;

	[Property, Group( "Gust Orbs" ), Title( "Orb Strength (0–2)" ), Range( 0f, 2f ), Step( 0.05f ), Description( "How hard the grass leans and shivers at an orb's centre. Scales up with the wind's base strength." )]
	public float OrbStrength { get; set; } = 1f;

	/// <summary>Host → clients: the heading everyone bends toward.</summary>
	[Sync( SyncFlags.FromHost )]
	public float CurrentYawDegrees { get; set; }

	/// <summary>Host → clients: steady strength (0–1).</summary>
	[Sync( SyncFlags.FromHost )]
	public float CurrentBaseStrength01 { get; set; }

	/// <summary>World-space unit vector (XY) the wind blows toward. Read this from gameplay code.</summary>
	public Vector3 Direction { get; private set; } = Vector3.Forward;

	/// <summary>Local gust contribution this frame (0–1 simulated; a windtest can push it past 1).</summary>
	public float Gust01 { get; private set; }

	/// <summary>Base + gust, clamped 0–1.</summary>
	public float Strength01 => Math.Clamp( CurrentBaseStrength01 + Gust01, 0f, 1f );

	float _sessionYaw;
	float _gustSeed;

	/// <summary>How far the grass breeze field has slid, engine units.</summary>
	Vector3 _fieldOffset;

	struct Orb
	{
		public Vector2 PositionMeters;
		public float RadiusMeters;
		/// <summary>This orb's own share of the strength and speed (0.6–1.2), and how far it veers off the wind (radians).</summary>
		public float Power, Pace, Veer;
		public float Age, Life;
	}

	readonly Orb[] _orbs = new Orb[MaxOrbs];
	readonly Vector4[] _orbValues = new Vector4[MaxOrbs];
	const float OrbFadeInSeconds = 1.5f;
	const float OrbFadeOutSeconds = 2.5f;

	// windtest: a forced gust held on top of the simulated one (local, like every gust); may exceed 1 (hurricane).
	float _testGustStrength;
	float _testGustStart = float.MinValue;
	float _testGustEnd = float.MinValue;
	const float TestGustRampSeconds = 0.6f;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		Current = this;
		_gustSeed = Random.Shared.Float( 0f, 1000f );
		if ( IsAuthority )
		{
			_sessionYaw = RandomHeadingOnStart ? Random.Shared.Float( 0f, 360f ) : YawDegrees;
			CurrentYawDegrees = _sessionYaw;
			CurrentBaseStrength01 = Math.Clamp( BaseStrength01, 0f, 1f );
			Log.Info( $"[Wind] heading {_sessionYaw:0}° (blows toward {Rotation.FromYaw( _sessionYaw ).Forward.WithZ( 0f ).Normal}), base {CurrentBaseStrength01:0.00}, gusts up to {GustStrength01:0.00}." );
			HostTakeSavedHeading();   // the world save's heading, when the world load already read it (WorldClockSave)
		}
	}

	/// <summary>The heading the wind wanders around this session (degrees). The world save keeps it (<see cref="WorldClockSave"/>).</summary>
	public float HeadingYawDegrees => _sessionYaw;

	/// <summary>World load (<see cref="WorldClockSave"/>), host: blow from the saved heading again. Taken once.</summary>
	public void HostTakeSavedHeading()
	{
		if ( !IsAuthority || !WorldClockSave.TryTakeWindYaw( out var yaw ) )
			return;

		_sessionYaw = yaw;
		CurrentYawDegrees = yaw;
		Log.Info( $"[Wind] back to the saved heading {yaw:0}°" );
	}

	protected override void OnDisabled()
	{
		if ( Current == this )
			Current = null;
		// Leave no wind behind: the attributes outlive the component (play stop, scene unload), and the
		// tree / grass shaders would keep swaying on whatever was last published.
		Array.Clear( _orbValues, 0, _orbValues.Length );
		Publish( Direction, 0f, 0f );
		base.OnDisabled();
	}

	void Publish( Vector3 direction, float strength, float gust )
	{
		var attrs = Scene.RenderAttributes;
		attrs.Set( AttrDirection, direction );
		attrs.Set( AttrStrength, strength );
		attrs.Set( AttrGust, gust );
		attrs.Set( AttrFieldOffset, _fieldOffset );
		for ( var i = 0; i < MaxOrbs; i++ )
			attrs.Set( AttrOrbs[i], _orbValues[i] );

		if ( WindMaterials is null )
			return;

		foreach ( var material in WindMaterials )
		{
			if ( material is null || !material.IsValid )
				continue;

			material.Set( AttrDirection, direction );
			material.Set( AttrStrength, strength );
			material.Set( AttrGust, gust );
			material.Set( AttrFieldOffset, _fieldOffset );
			for ( var i = 0; i < MaxOrbs; i++ )
				material.Set( AttrOrbs[i], _orbValues[i] );
		}
	}

	/// <summary>How much harder than the default breeze (0.25) the wind blows: 0.6 in a calm, 1 at the default, 2.2 in a storm. Orbs and the breeze drift scale by it.</summary>
	float WindVigor => 0.6f + (1.6f * Math.Clamp( CurrentBaseStrength01, 0f, 1f ));

	/// <summary>
	/// The gust orbs, once per frame: each drifts downwind (veering a little), fades in and out over its life, and is
	/// replaced round the camera when it dies or leaves the range. Fills <see cref="_orbValues"/> for the shader.
	/// </summary>
	void TickOrbs( float now )
	{
		var count = WindEnabled ? Math.Clamp( OrbCount, 0, MaxOrbs ) : 0;
		var camera = Scene?.Camera;
		if ( count == 0 || !camera.IsValid() )
		{
			Array.Clear( _orbValues, 0, _orbValues.Length );
			return;
		}
		var eye = TerrainWorldUnits.EngineToMeters( camera.WorldPosition );
		var eyeXy = new Vector2( eye.x, eye.y );
		var wind = new Vector2( Direction.x, Direction.y );
		var side = new Vector2( -wind.y, wind.x );
		var range = Math.Max( 10f, OrbRangeMeters );
		var vigor = WindVigor;
		// windtest: a forced gust makes every orb bigger and harder
		var forced = now < _testGustEnd ? _testGustStrength * TestGustEnvelope( now ) : 0f;
		var dt = Time.Delta;
		for ( var i = 0; i < MaxOrbs; i++ )
		{
			ref var orb = ref _orbs[i];
			if ( i >= count )
			{
				_orbValues[i] = default;
				continue;
			}
			orb.Age += dt;
			if ( orb.Life <= 0f || orb.Age >= orb.Life || (orb.PositionMeters - eyeXy).Length > range * 1.4f )
			{
				var first = orb.Life <= 0f;
				// A new one somewhere in the range disc, pushed upwind so most of its life is spent crossing the view
				var angle = Random.Shared.Float( 0f, MathF.PI * 2f );
				var dist = MathF.Sqrt( Random.Shared.Float( 0f, 1f ) ) * range;
				orb.PositionMeters = eyeXy + (new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * dist) - (wind * range * 0.3f);
				orb.RadiusMeters = Random.Shared.Float( Math.Min( OrbRadiusMinMeters, OrbRadiusMaxMeters ), Math.Max( OrbRadiusMinMeters, OrbRadiusMaxMeters ) );
				orb.Power = Random.Shared.Float( 0.6f, 1.2f );
				orb.Pace = Random.Shared.Float( 0.7f, 1.3f );
				orb.Veer = Random.Shared.Float( -0.3f, 0.3f );
				// The first batch starts part-way through its life so they do not all fade in together
				orb.Life = Math.Max( 2f, OrbLifeSeconds ) * Random.Shared.Float( 0.7f, 1.3f );
				orb.Age = first ? Random.Shared.Float( 0f, orb.Life * 0.5f ) : 0f;
			}
			var heading = (wind * MathF.Cos( orb.Veer )) + (side * MathF.Sin( orb.Veer ));
			orb.PositionMeters += heading * (Math.Max( 0.5f, OrbSpeedMetersPerSecond ) * orb.Pace * vigor * dt);
			var fade = Math.Min( Math.Clamp( orb.Age / OrbFadeInSeconds, 0f, 1f ), Math.Clamp( (orb.Life - orb.Age) / OrbFadeOutSeconds, 0f, 1f ) );
			fade = fade * fade * (3f - (2f * fade));
			var strength = Math.Max( 0f, OrbStrength ) * orb.Power * (0.5f + (0.5f * vigor) + forced) * fade;
			var radius = orb.RadiusMeters * (0.8f + (0.2f * vigor) + (0.5f * forced));
			_orbValues[i] = new Vector4(
				TerrainWorldUnits.MetersToEngine( orb.PositionMeters.x ),
				TerrainWorldUnits.MetersToEngine( orb.PositionMeters.y ),
				TerrainWorldUnits.MetersToEngine( radius ),
				strength );
		}
	}

	/// <summary>Single player or listen-server host; clients only read the synced values.</summary>
	bool IsAuthority => !Networking.IsActive || Networking.IsHost;

	protected override void OnUpdate()
	{
		var now = Time.Now;

		if ( IsAuthority )
		{
			// Slow, smooth heading wander: two incommensurate sines so it never visibly loops.
			var period = Math.Max( 5f, WanderPeriodSeconds );
			var w = (2f * MathF.PI) / period;
			var wander = (MathF.Sin( now * w ) * 0.7f) + (MathF.Sin( (now * w * 0.37f) + 1.9f ) * 0.3f);
			CurrentYawDegrees = _sessionYaw + (wander * WanderDegrees);
			CurrentBaseStrength01 = Math.Clamp( BaseStrength01, 0f, 1f );
		}

		Direction = Rotation.FromYaw( CurrentYawDegrees ).Forward.WithZ( 0f ).Normal;
		Gust01 = SampleGust( now + _gustSeed ) * Math.Clamp( GustStrength01, 0f, 1f );
		if ( now < _testGustEnd )
			Gust01 = Math.Max( Gust01, _testGustStrength * TestGustEnvelope( now ) );

		_fieldOffset += Direction * (TerrainWorldUnits.MetersToEngine( Math.Max( 0f, BreezeDriftMetersPerSecond ) ) * WindVigor * Time.Delta);
		TickOrbs( now );

		if ( WindEnabled )
			Publish( Direction, CurrentBaseStrength01, Gust01 );
		else
			Publish( Direction, 0f, 0f );
	}

	/// <summary>0–1 ramp in, hold, ramp out for the windtest gust.</summary>
	float TestGustEnvelope( float now )
	{
		var rampIn = Math.Clamp( (now - _testGustStart) / TestGustRampSeconds, 0f, 1f );
		var rampOut = Math.Clamp( (_testGustEnd - now) / TestGustRampSeconds, 0f, 1f );
		return Math.Min( rampIn, rampOut );
	}

	/// <summary>
	/// Dev: <c>windtest 1..5</c> turns the wind perpendicular to the camera (blowing toward the camera's RIGHT — face
	/// north and it blows east) and holds a forced gust of that strength until <c>windtest</c> alone switches it off.
	/// 1 = a stiff breeze (0.4), 3 = past the normal gust ceiling (1.3), 5 = hurricane (2.5 — the usable maximum,
	/// Mark 2026-10-13; the shaders are not capped at 1, every term scales). Heading changes are local to this machine.
	/// </summary>
	[ConCmd( "windtest" )]
	static void WindTestCommand( int level = 0 )
	{
		if ( !Current.IsValid() )
		{
			Log.Info( "[Wind] no WindSystem in the active scene" );
			return;
		}

		var wind = Current;
		var now = Time.Now;
		if ( level <= 0 )
		{
			if ( wind._testGustEnd <= now )
			{
				Log.Info( "[Wind] windtest: nothing to stop (windtest 1..5 starts one)" );
				return;
			}

			wind._testGustEnd = now + TestGustRampSeconds;
			Log.Info( "[Wind] windtest: off" );
			return;
		}

		level = Math.Clamp( level, 1, 5 );
		var camera = wind.Scene?.Camera;
		if ( camera.IsValid() )
		{
			// Perpendicular to the view: the camera's right (yaw − 90°).
			var yaw = (camera.WorldRotation.Yaw() - 90f + 360f) % 360f;
			wind._sessionYaw = yaw;
			wind.CurrentYawDegrees = yaw;
		}

		wind._testGustStrength = level switch { 1 => 0.4f, 2 => 0.8f, 3 => 1.3f, 4 => 1.9f, _ => 2.5f };
		if ( wind._testGustEnd <= now )
			wind._testGustStart = now; // a running test just changes strength, no re-ramp
		wind._testGustEnd = float.MaxValue;
		Log.Info( $"[Wind] windtest {level}: gust {wind._testGustStrength:0.0} held until 'windtest', blowing toward {Rotation.FromYaw( wind.CurrentYawDegrees ).Forward.WithZ( 0f ).Normal}" );
	}

	/// <summary>Dev: flip the scene wind on / off (the same as the Wind Enabled checkbox).</summary>
	/// <summary>Usage: <c>wind_base &lt;0–1&gt;</c> — host: set the steady wind (0 calm, 0.25 default, 1 storm; the sea's swell follows it) where no WeatherSystem owns it.</summary>
	[ConCmd( "wind_base" )]
	static void WindBaseCommand( float strength01 = -1f )
	{
		if ( !Current.IsValid() )
		{
			Log.Info( "[Wind] no WindSystem in the active scene" );
			return;
		}

		if ( strength01 >= 0f && WeatherSystem.Current.IsValid() )
		{
			Log.Info( "[Wind] the weather owns the wind in this scene: use weather <id> (weather lists the states)" );
			return;
		}

		if ( strength01 >= 0f && (!Networking.IsActive || Networking.IsHost) )
			Current.BaseStrength01 = Current.CurrentBaseStrength01 = Math.Clamp( strength01, 0f, 1f );
		Log.Info( $"[Wind] base strength {Current.CurrentBaseStrength01:0.00}" );
	}

	[ConCmd( "wind_toggle" )]
	static void WindToggleCommand()
	{
		if ( !Current.IsValid() )
		{
			Log.Info( "[Wind] no WindSystem in the active scene" );
			return;
		}

		Current.WindEnabled = !Current.WindEnabled;
		Log.Info( $"[Wind] {(Current.WindEnabled ? "enabled" : "disabled")}" );
	}

	/// <summary>
	/// 0–1 gust envelope: mostly calm with rounded peaks that come and go every ~Gust Period,
	/// multiplied by a slow envelope so some gusts are weak and some hit the full peak.
	/// </summary>
	float SampleGust( float t )
	{
		var period = Math.Max( 1f, GustPeriodSeconds );
		var w = (2f * MathF.PI) / period;
		var raw = (MathF.Sin( t * w ) * 0.5f)
			+ (MathF.Sin( (t * w * 1.73f) + 0.8f ) * 0.3f)
			+ (MathF.Sin( (t * w * 0.41f) + 2.6f ) * 0.2f);
		var gust = Math.Clamp( (raw + 1f) * 0.5f, 0f, 1f );
		gust *= gust; // bias toward calm, sharper peaks

		var slowW = (2f * MathF.PI) / Math.Max( 5f, GustVariationPeriodSeconds );
		var envelope = 0.35f + (0.65f * (0.5f + (0.5f * MathF.Sin( (t * slowW) + 0.4f ))));
		return gust * envelope;
	}
}
