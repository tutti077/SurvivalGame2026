using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Look v2 (Mark 2026-12-26: a friend's Godot game "looks 10000x better ... make sure it looks good"). Changes to
/// how every frame is lit and graded, all switched together by console <c>look_v2 [0|1]</c> so the old look is one
/// command away for an A/B:
/// <list type="bullet">
/// <item>Sky light shaped by the normal (pixel_lit / grass_blade <c>LookAmbient*</c>): the engine's ambient is one flat
/// colour, so every face in shade got the same blue fill and shade read as flat navy. Now faces turned up take the sky's
/// colour, faces turned sideways the horizon's, faces turned down the sunlit ground's bounce; the brightness still comes
/// from the cycle's fill (night, biome shade and dusk are unchanged in kind).</item>
/// <item>Sun through backlit leaves and plants (pixel_lit <c>PixelTranslucency</c>, cut-out materials only).</item>
/// <item>AgX tonemap in place of Hable filmic: the engine's Hable curve has no exposure bias since the Borealis renderer,
/// so mid grey came out at 81 / 255 and black at 25: every frame dim, grey and flat. AgX keeps blacks black and colour
/// saturated.</item>
/// <item>A light sharpen. (Sun contact shadows are wired up but off: see <see cref="LookContactShadows"/>.)</item>
/// </list>
/// Scenes without this cycle never set <c>LookV2</c>, so their shaders keep the old look.
/// </summary>
public sealed partial class EnvironmentDayNightCycle
{
	/// <summary>Look v2 on (default) or off, for every cycle in every scene. Console <c>look_v2</c>.</summary>
	public static bool LookV2 { get; set; } = true;

	[ConCmd( "look_v2" )]
	static void LookV2Command( int on = -1 )
	{
		LookV2 = on < 0 ? !LookV2 : on != 0;
		Log.Info( $"[Look] look v2 {(LookV2 ? "ON" : "OFF (the look before 2026-12-26)")}" );
	}

	[Property, Group( "Look v2" ), Title( "Sky light from above (x fill)" ), Range( 0.5f, 3f ), Step( 0.05f ), Description( "Faces turned up, in shade: this many times the cycle's ambient fill, in the sky's colour. Default 1.4." )]
	public float LookSkyLift { get; set; } = 1.4f;

	[Property, Group( "Look v2" ), Title( "Sky light from the side (x fill)" ), Range( 0.5f, 3f ), Step( 0.05f ), Description( "Faces turned sideways (walls, trunks, the sides of rocks), in shade: this many times the fill, in the horizon's colour. Default 1.15." )]
	public float LookSideLift { get; set; } = 1.15f;

	[Property, Group( "Look v2" ), Title( "Sky colour share (0-1)" ), Range( 0f, 1f ), Step( 0.05f ), Description( "How far the fill's own colour moves toward the sky's (above) and the horizon's (side). 0 = the fill's colour everywhere. Default 0.4." )]
	public float LookSkyTint { get; set; } = 0.4f;

	[Property, Group( "Look v2" ), Title( "Ground colour (bounce)" ), Description( "Linear colour of the ground the sun and moon bounce off onto faces turned down (the underside of a rock, a chin, a roof's eaves)." )]
	public Color LookGroundAlbedo { get; set; } = new( 0.2f, 0.24f, 0.12f, 1f );

	[Property, Group( "Look v2" ), Title( "Ground bounce strength" ), Range( 0f, 1f ), Step( 0.05f ), Description( "Share of the sun's and moon's light on the ground that comes back up onto faces turned down. Default 0.25 (noon: the underside of a rock gets about 0.85 of the fill, warm green)." )]
	public float LookBounce { get; set; } = 0.25f;

	[Property, Group( "Look v2" ), Title( "Exposure offset (stops)" ), Range( -2f, 2f ), Step( 0.05f ), Description( "Added to the camera's Exposure Compensation while look v2 is on (AgX sits a little darker than Hable at mid grey). Default 0.25." )]
	public float LookExposureOffset { get; set; } = 0.25f;

	[Property, Group( "Look v2" ), Title( "Sharpen" ), Range( 0f, 0.2f ), Step( 0.005f ), Description( "Engine Sharpen scale on the camera while look v2 is on (it is multiplied by 25 on edges only). 0 = none. Default 0.03." )]
	public float LookSharpen { get; set; } = 0.03f;

	[Property, Group( "Look v2" ), Title( "Sun contact shadows" ), Description( "Screen-space contact shadows on the sun and moon while look v2 is on. OFF by default: since s&box 26.11.24a they are Bend screen-space shadows, which drew streaks on far ground and smudges on pawns at a low sun (KNOWLEDGE [lighting] 2026-11-25). Re-test after an engine update before turning on." )]
	public bool LookContactShadows { get; set; } = false;

	readonly Dictionary<Tonemapping, (Tonemapping.TonemappingMode Mode, float Compensation)> _lookAuthoredTonemap = new();
	readonly Dictionary<DirectionalLight, bool> _lookAuthoredContact = new();

	static float Luma( Color c ) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

	/// <summary>The colour of <paramref name="c"/> at brightness 1 (luma), or <paramref name="fallback"/> when it is black.</summary>
	static Color Hue( Color c, Color fallback )
	{
		var l = Luma( c );
		return l > 1e-4f ? new Color( c.r / l, c.g / l, c.b / l, 1f ) : fallback;
	}

	static Vector3 Rgb( Color c ) => new( c.r, c.g, c.b );

	static Color Scale( Color c, float k ) => new( c.r * k, c.g * k, c.b * k, 1f );

	/// <summary>Light on the ground from one directional light: its colour times how high it stands.</summary>
	static Color GroundIrradiance( DirectionalLight light )
	{
		if ( light is null || !light.IsValid() || !light.Enabled )
			return Color.Black;
		var height = MathF.Max( 0f, -light.WorldRotation.Forward.z );
		var c = light.LightColor;
		return new Color( c.r * height, c.g * height, c.b * height, 1f );
	}

	void ApplyLook( in SkyLook look )
	{
		var on = LookV2;
		var attrs = Scene.RenderAttributes;
		attrs.Set( "LookV2", on ? 1f : 0f );

		if ( on && Scene.SceneWorld is { } world && world.IsValid() )
		{
			var fill = world.AmbientLightColor;
			var fillLuma = Luma( fill );
			var white = new Color( 1f, 1f, 1f, 1f );
			var fillHue = Hue( fill, white );
			var tint = Math.Clamp( LookSkyTint, 0f, 1f );
			var skyHue = Hue( Color.Lerp( fillHue, Hue( look.Zenith, fillHue ), tint ), fillHue );
			var horizonHue = Hue( Color.Lerp( fillHue, Hue( look.Horizon, fillHue ), tint ), fillHue );
			var sky = Scale( skyHue, fillLuma * LookSkyLift );
			var horizon = Scale( horizonHue, fillLuma * LookSideLift );
			// Ground bounce: what the sun and moon put on the ground, plus the sky's own fill on it, times its colour
			var sunOnGround = GroundIrradiance( SunLight );
			var moonOnGround = GroundIrradiance( MoonLight );
			var onGround = new Color( sunOnGround.r + moonOnGround.r, sunOnGround.g + moonOnGround.g, sunOnGround.b + moonOnGround.b, 1f );
			var albedo = LookGroundAlbedo;
			var ground = new Color(
				(onGround.r * LookBounce + fill.r * 0.5f) * albedo.r,
				(onGround.g * LookBounce + fill.g * 0.5f) * albedo.g,
				(onGround.b * LookBounce + fill.b * 0.5f) * albedo.b, 1f );
			attrs.Set( "LookAmbientSky", Rgb( sky ) );
			attrs.Set( "LookAmbientHorizon", Rgb( horizon ) );
			attrs.Set( "LookAmbientGround", Rgb( ground ) );
			attrs.Set( "LookAmbientFlat", Rgb( fill ) );
		}

		foreach ( var cam in Scene.GetAllComponents<CameraComponent>() )
		{
			if ( cam is null || !cam.IsValid() )
				continue;
			var tonemap = cam.GetComponent<Tonemapping>();
			if ( tonemap is not null && tonemap.IsValid() )
			{
				if ( !_lookAuthoredTonemap.TryGetValue( tonemap, out var authored ) )
					_lookAuthoredTonemap[tonemap] = authored = (tonemap.Mode, tonemap.ExposureCompensation);
				tonemap.Mode = on ? Tonemapping.TonemappingMode.AgX : authored.Mode;
				tonemap.ExposureCompensation = on ? authored.Compensation + LookExposureOffset : authored.Compensation;
			}

			var sharpen = cam.GetComponent<Sharpen>( true );
			if ( on && LookSharpen > 0f && sharpen is null )
			{
				sharpen = cam.GameObject.Components.Create<Sharpen>();
				sharpen.Flags |= ComponentFlags.NotSaved;
			}
			if ( sharpen is not null && sharpen.IsValid() && sharpen.Flags.HasFlag( ComponentFlags.NotSaved ) )
			{
				sharpen.Scale = LookSharpen;
				sharpen.Enabled = on && LookSharpen > 0f;
			}
		}

		LookContact( SunLight, on );
		LookContact( MoonLight, on );
	}

	void LookContact( DirectionalLight light, bool on )
	{
		if ( light is null || !light.IsValid() )
			return;
		if ( !_lookAuthoredContact.TryGetValue( light, out var authored ) )
			_lookAuthoredContact[light] = authored = light.ContactShadows;
		var want = on ? LookContactShadows || authored : authored;
		if ( light.ContactShadows != want )
			light.ContactShadows = want;
	}
}
