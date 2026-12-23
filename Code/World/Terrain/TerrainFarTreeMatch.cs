using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>far_tree_match [cards|ring] [save]</c>: measures the colour step between two tree tiers at the same spots (Mark
/// 2026-11-24: "the LOD models for the different kinds of trees are drastically different colors so the popping is so
/// obvious"). Renders the scene camera three times, a few frames apart, with only one tier drawn everywhere:
/// <list type="bullet">
/// <item><c>cards</c> (default): X = the instanced LOD3 ring over every chunk (scatter objects hidden), Y = the far
/// impostor cards in every far chunk (ring hidden), Z = neither. The cards stand where the ring's trees stand.</item>
/// <item><c>ring</c>: X = the real tree objects, Y = the ring drawn over the loaded chunks (the SAME mesh at the SAME
/// transforms), Z = neither.</item>
/// </list>
/// Per screen band it prints each tier's cover and mean colour over its own tree pixels, and the mean of the whole
/// forest region (every pixel either tier touches, the ground between included — what the eye averages at a
/// distance) under X and under Y with the Y / X ratio: 1.000 is an invisible hand-over. <c>save</c> writes the three
/// captures as data/fartreematch_{x,y,z}.ppm. Stand still while it runs (~2 s); wind is held. Dev only; never saved.
/// </summary>
public sealed class TerrainFarTreeMatch : Component
{
	const int Width = 960, Height = 540, Bands = 6;

	Texture _target;
	TerrainWorldManager _manager;
	Color32[] _x, _y, _z;
	int _phase, _wait;
	bool _save, _cards;
	/// <summary>Cards mode, apply: which species' colour key the measured ratio moves (null = measure only).</summary>
	string _applySpecies;
	bool _windWasOn;
	RealTimeSince _sincePlanWait;

	/// <summary>The last run's Y / X luminance ratio over the shared bands, for scripted iterations.</summary>
	public static float LastRegionRatio { get; private set; } = -1f;
	public static string LastSummary { get; private set; } = "";

	/// <summary>Cards mode: both tiers draw only beyond this distance (m) — the hand-over distances, not the near forest that is always real.</summary>
	public static float MinMeters { get; set; } = 600f;

	public static void Start( Scene scene, bool cards, bool save, string applySpecies = null )
	{
		var manager = scene?.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( manager is null || !manager.IsValid() )
		{
			Log.Warning( "[TreeMatch] no terrain world in this scene" );
			return;
		}
		foreach ( var old in scene.GetAllComponents<TerrainFarTreeMatch>() )
			old.GameObject.Destroy();

		var go = new GameObject( true, "FarTreeMatch" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		var probe = go.Components.Create<TerrainFarTreeMatch>();
		probe._manager = manager;
		probe._save = save;
		probe._cards = cards;
		probe._applySpecies = cards ? applySpecies : null;
		probe._wait = 3;
		LastRegionRatio = -1f;
		LastSummary = "";
		// Leaves sway (F_WIND) between the captures and would read as neither tree nor background: hold the wind.
		if ( WindSystem.Current.IsValid() )
		{
			probe._windWasOn = WindSystem.Current.WindEnabled;
			WindSystem.Current.WindEnabled = false;
		}
		Log.Info( cards ? "[TreeMatch] measuring the LOD3 ring vs the far impostor cards — stand still" : "[TreeMatch] measuring real trees vs their far-ring stand-ins — stand still" );
	}

	protected override void OnUpdate()
	{
		if ( _manager is null || !_manager.IsValid() )
		{
			GameObject.Destroy();
			return;
		}
		if ( --_wait > 0 )
			return;

		switch ( _phase )
		{
			case 0:
				if ( _cards )
				{
					// X = the ring everywhere: no objects, no cards
					_manager.VegetationObjectsHidden = true;
					_manager.FarRingOverReal = true;
					_manager.FarImpostorsEnabled = false;
					_manager.FarMatchMinMeters = MinMeters;
				}
				else
				{
					_x = Capture();
					_manager.FarRingOverReal = true;
					_manager.VegetationObjectsHidden = true;
				}
				_sincePlanWait = 0f;
				_wait = 16;    // the ring list rebuilds at most every FarRebuildMinFrames (10) frames after going dirty
				break;
			case 1:
				// The chunks deep inside the loaded square have no cached plan until now: wait for the workers (max 8 s).
				if ( _manager.FarPlansPending && _sincePlanWait < 8f )
				{
					_wait = 4;
					return;
				}
				_manager.MarkFarRingDirty();
				_wait = 16;
				break;
			case 2:
				if ( _cards )
				{
					_x = Capture();
					// Y = the cards everywhere
					_manager.FarRingHidden = true;
					_manager.FarCardsForceShown = true;
					_manager.FarImpostorsEnabled = true;
				}
				else
				{
					_y = Capture();
					_manager.FarRingHidden = true;
				}
				_wait = 16;
				break;
			case 3:
				if ( _cards )
				{
					_y = Capture();
					_manager.FarImpostorsEnabled = false;
					_wait = 4;
				}
				else
				{
					_z = Capture();
					Restore();
					_wait = 2;
					_phase = 5;
					return;
				}
				break;
			case 4:
				_z = Capture();
				Restore();
				_wait = 2;
				break;
			default:
				Report();
				if ( _windWasOn && WindSystem.Current.IsValid() )
					WindSystem.Current.WindEnabled = true;
				GameObject.Destroy();
				return;
		}
		_phase++;
	}

	void Restore()
	{
		if ( _manager is null || !_manager.IsValid() )
			return;
		_manager.FarRingOverReal = false;
		_manager.FarRingHidden = false;
		_manager.FarCardsForceShown = false;
		_manager.FarMatchMinMeters = 0f;
		_manager.FarImpostorsEnabled = true;
		_manager.VegetationObjectsHidden = false;
	}

	protected override void OnDestroy() => Restore();

	Color32[] Capture()
	{
		var cam = Scene.Camera;
		if ( cam is null || !cam.IsValid() )
			return null;
		_target ??= Texture.CreateRenderTarget( "treematch", ImageFormat.RGBA8888, new Vector2( Width, Height ) );
		cam.RenderToTexture( _target );
		var pixels = _target.GetPixels();
		return pixels is not null && pixels.Length == Width * Height ? pixels : null;
	}

	static bool Differs( Color32 a, Color32 b ) =>
		Math.Abs( a.r - b.r ) > 4 || Math.Abs( a.g - b.g ) > 4 || Math.Abs( a.b - b.b ) > 4;

	/// <summary>The mask grown by <paramref name="radius"/> pixels (separable box max).</summary>
	static bool[] Dilate( bool[] mask, int radius )
	{
		var rows = new bool[mask.Length];
		for ( var y = 0; y < Height; y++ )
		{
			var run = -1;   // last set column seen
			for ( var x = 0; x < Width + radius; x++ )
			{
				if ( x < Width && mask[(y * Width) + x] )
					run = x;
				var o = x - radius;
				if ( o >= 0 && o < Width )
					rows[(y * Width) + o] = run >= 0 && run >= o - radius;
			}
		}
		var result = new bool[mask.Length];
		for ( var x = 0; x < Width; x++ )
		{
			var run = -1;
			for ( var y = 0; y < Height + radius; y++ )
			{
				if ( y < Height && rows[(y * Width) + x] )
					run = y;
				var o = y - radius;
				if ( o >= 0 && o < Height )
					result[(o * Width) + x] = run >= 0 && run >= o - radius;
			}
		}
		return result;
	}

	static float Luma( double r, double g, double b ) => (float)((0.299 * r) + (0.587 * g) + (0.114 * b));

	void Report()
	{
		if ( _x is null || _y is null || _z is null )
		{
			Log.Warning( "[TreeMatch] a capture failed (no scene camera?)" );
			return;
		}

		var xName = _cards ? "ring" : "real";
		var yName = _cards ? "cards" : "ring";
		// per band: [0..2] X own-pixel sum, [3] X own count, [4..6] Y own sum, [7] Y own count, [8..10] X region sum, [11..13] Y region sum, [14] region count
		var s = new double[Bands, 15];
		double gn = 0;
		var maskX = new bool[Width * Height];
		var maskY = new bool[Width * Height];
		for ( var i = 0; i < maskX.Length; i++ )
		{
			maskX[i] = Differs( _x[i], _z[i] );
			maskY[i] = Differs( _y[i], _z[i] );
		}
		// Each tier's pixels count only where the other tier stands too (its mask grown by a few pixels: the silhouettes
		// differ, the places do not). A screen band also holds the land behind the ring's range, where only cards stand,
		// and those farther, foggier cards read as a colour step that is not there (2026-11-24: 1.11 looking one way, 0.99 the other).
		var nearX = Dilate( maskX, 6 );
		var nearY = Dilate( maskY, 6 );
		for ( var row = 0; row < Height; row++ )
		{
			var band = row * Bands / Height;
			for ( var col = 0; col < Width; col++ )
			{
				var i = (row * Width) + col;
				var x = _x[i];
				var y = _y[i];
				var inX = maskX[i] && nearY[i];
				var inY = maskY[i] && nearX[i];
				if ( inX ) { s[band, 0] += x.r; s[band, 1] += x.g; s[band, 2] += x.b; s[band, 3]++; }
				if ( inY ) { s[band, 4] += y.r; s[band, 5] += y.g; s[band, 6] += y.b; s[band, 7]++; }
				if ( inX || inY )
				{
					s[band, 8] += x.r; s[band, 9] += x.g; s[band, 10] += x.b;
					s[band, 11] += y.r; s[band, 12] += y.g; s[band, 13] += y.b;
					s[band, 14]++;
					gn++;
				}
			}
		}

		var bandPixels = Width * Height / Bands;
		Log.Info( $"[TreeMatch] band (top→bottom): {xName} cover% RGB | {yName} cover% RGB | region: {xName} RGB → {yName} RGB, {yName}/{xName} luma" );
		for ( var b = 0; b < Bands; b++ )
		{
			string Own( int o ) => s[b, o + 3] > 0 ? $"{100 * s[b, o + 3] / bandPixels,5:0.0}% {s[b, o] / s[b, o + 3],4:0} {s[b, o + 1] / s[b, o + 3],4:0} {s[b, o + 2] / s[b, o + 3],4:0}" : "   —             ";
			var n = s[b, 14];
			var region = n > 0
				? $"{s[b, 8] / n,4:0} {s[b, 9] / n,4:0} {s[b, 10] / n,4:0} → {s[b, 11] / n,4:0} {s[b, 12] / n,4:0} {s[b, 13] / n,4:0}, {Luma( s[b, 11], s[b, 12], s[b, 13] ) / Math.Max( 1f, Luma( s[b, 8], s[b, 9], s[b, 10] ) ):0.000}"
				: "—";
			Log.Info( $"[TreeMatch]   {b}: {xName} {Own( 0 )} | {yName} {Own( 4 )} | {region}" );
		}
		if ( gn < 50 )
		{
			Log.Warning( $"[TreeMatch] too few tree pixels ({gn:0}) — look at a forest" );
			return;
		}

		// The verdict: each tier's own tree pixels, over the bands where BOTH cover at least 3 % (the same distances, so
		// the same fog; the cards run on past the ring's range and the ring is drawn nearer than any card is ever seen)
		double ox0 = 0, ox1 = 0, ox2 = 0, oxn = 0, oy0 = 0, oy1 = 0, oy2 = 0, oyn = 0;
		for ( var b = 0; b < Bands; b++ )
		{
			if ( s[b, 3] < bandPixels * 0.03 || s[b, 7] < bandPixels * 0.03 )
				continue;
			// each band weighs the same on both sides: the mean of the band means
			ox0 += s[b, 0] / s[b, 3]; ox1 += s[b, 1] / s[b, 3]; ox2 += s[b, 2] / s[b, 3]; oxn++;
			oy0 += s[b, 4] / s[b, 7]; oy1 += s[b, 5] / s[b, 7]; oy2 += s[b, 6] / s[b, 7]; oyn++;
		}
		if ( oxn < 1 )
		{
			Log.Warning( "[TreeMatch] no band holds both tiers — aim at a forest from higher up" );
			return;
		}
		ox0 /= oxn; ox1 /= oxn; ox2 /= oxn; oy0 /= oyn; oy1 /= oyn; oy2 /= oyn;
		LastRegionRatio = Luma( oy0, oy1, oy2 ) / Math.Max( 1f, Luma( ox0, ox1, ox2 ) );
		LastSummary = $"{oxn:0} shared bands: {xName} {ox0:0} {ox1:0} {ox2:0} | {yName} {oy0:0} {oy1:0} {oy2:0} | {yName}/{xName} R {oy0 / Math.Max( 1, ox0 ):0.000} G {oy1 / Math.Max( 1, ox1 ):0.000} B {oy2 / Math.Max( 1, ox2 ):0.000} luma {LastRegionRatio:0.000}";
		Log.Info( $"[TreeMatch] overall {LastSummary}" );
		if ( _applySpecies is not null )
			Apply( new Vector3( (float)(oy0 / Math.Max( 1, ox0 )), (float)(oy1 / Math.Max( 1, ox1 )), (float)(oy2 / Math.Max( 1, ox2 )) ) );

		if ( !_save )
			return;
		WritePpm( "fartreematch_x.ppm", _x );
		WritePpm( "fartreematch_y.ppm", _y );
		WritePpm( "fartreematch_z.ppm", _z );
		Log.Info( $"[TreeMatch] wrote data/fartreematch_{{x,y,z}}.ppm (x {xName}, y {yName}, z neither)" );
	}

	/// <summary>The previous apply per species and sun elevation: its scale and the ratio it measured, for the secant step.</summary>
	static readonly Dictionary<string, (Vector3 Scale, Vector3 Ratio)> _lastApply = new();

	/// <summary>
	/// Moves one species' card colour key at the current sun elevation (data/far_card_light.json, runtime copy) toward the
	/// ring by the measured cards / ring ratio, as ONE grey scale from the luma ratio (Mark 2026-12-23: "I want our LOD to
	/// match the colors 100% of the time, no weird colours just for faraway objects": the cards' texels are the LOD0
	/// textures, so a key moves brightness only; per-channel keys turned the redwood cards' trunks red). How far the screen
	/// moves per scale change depends on the fog and the light, so the step is a secant: the slope comes from this key's previous run when there is one, else a first
	/// guess. Run it 3-4 times on a view that holds only that species beyond 600 m, the cycle paused; the rows to paste into
	/// the file are printed each time.
	/// </summary>
	void Apply( Vector3 ratio )
	{
		var conifer = _applySpecies == "conifer";
		var elevation = _manager.SunElevationNow;
		var was = FarCardLightCatalog.Evaluate( conifer, elevation );
		var key = $"{_applySpecies} {MathF.Round( elevation )}";
		_lastApply.TryGetValue( key, out var last );
		static float Channel( float k, float r, float k0, float r0 )
		{
			var slope = 0.6f;   // first guess: the screen moves ~0.6 of a scale change (2026-11-24)
			if ( k0 > 0f && MathF.Abs( MathF.Log( k / k0 ) ) > 0.01f && r0 > 0f )
			{
				var measured = MathF.Log( r / r0 ) / MathF.Log( k / k0 );
				if ( measured > 0.05f && measured < 3f )
					slope = measured;
			}
			var step = Math.Clamp( MathF.Pow( 1f / Math.Max( 0.05f, r ), 1f / slope ), 0.7f, 1.4f );
			return Math.Clamp( k * step, 0.05f, 4f );
		}
		var wasGrey = Luma( was.x, was.y, was.z );
		var ratioGrey = Luma( ratio.x, ratio.y, ratio.z );
		var next = new Vector3( Channel( wasGrey, ratioGrey, last.Scale.x, last.Ratio.x ) );
		_lastApply[key] = (new Vector3( wasGrey ), new Vector3( ratioGrey ));
		FarCardLightCatalog.SetKey( conifer, elevation, next );
		Log.Info( $"[TreeMatch] applied: {_applySpecies} cards at sun {elevation:0.0}° {was.x:0.000} {was.y:0.000} {was.z:0.000} → {next.x:0.000} {next.y:0.000} {next.z:0.000}; data/far_card_light.json \"{_applySpecies}\" rows now:\n{FarCardLightCatalog.Describe( conifer )}" );
	}

	static void WritePpm( string name, Color32[] pixels )
	{
		var header = System.Text.Encoding.ASCII.GetBytes( $"P6\n{Width} {Height}\n255\n" );
		var bytes = new byte[header.Length + (pixels.Length * 3)];
		Array.Copy( header, bytes, header.Length );
		var o = header.Length;
		foreach ( var p in pixels )
		{
			bytes[o++] = p.r;
			bytes[o++] = p.g;
			bytes[o++] = p.b;
		}
		FileSystem.Data.WriteAllBytes( name, bytes );
	}

	/// <summary>
	/// <c>far_tree_match [cards|ring] [save] [apply elm|conifer] | reload</c>: cards = LOD3 ring vs far impostor cards
	/// (default), ring = real trees vs the ring; save writes the captures; apply moves one species' colour key at the
	/// current sun elevation; reload re-reads data/far_card_light.json.
	/// </summary>
	[ConCmd( "far_tree_match" )]
	public static void ConCmdMatch( string a = "", string b = "", string c = "", string d = "", string e = "" )
	{
		var words = new[] { a, b, c, d, e }.Select( w => w?.Trim().ToLowerInvariant() ?? "" ).Where( w => w.Length > 0 ).ToList();
		var cards = !words.Contains( "ring" );
		var save = words.Contains( "save" );
		if ( words.Contains( "reload" ) )
		{
			FarCardLightCatalog.Reload();
			Log.Info( "[TreeMatch] data/far_card_light.json reloaded" );
			return;
		}
		string species = null;
		if ( words.Contains( "apply" ) )
			species = words.Contains( "conifer" ) || words.Contains( "redwood" ) ? "conifer" : "elm";
		Start( Sandbox.Game.ActiveScene, cards, save, species );
	}
}
