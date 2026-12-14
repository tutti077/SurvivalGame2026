// hub_portal_surface: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Hub portal liquid sheet (Tools/hub/generate_hub.py writes the disc, Code/Hub/HubPortal.cs drives it, Mark 2026-11-30).
// A faceted, glowing, water-like surface standing in the ring gate. HubPortal sets two per-renderer attributes:
//   PortalForm  0 -> 1 over the 5 s power-up: the sheet runs in from the rim with a boiling lip (0 - 0.5), bubbles
//               all over, surges out through the ring as a bulge (0.45 - 0.8) and settles in damped wobbles to a calm
//               swirling swell (1 = open).
//   PortalClose 0 -> 1 when it shuts: the sheet drains back into the centre.
// Water look rules (CLAUDE.md): no pattern lines (the swell is swirled value noise, the ripples are noise-broken and
// only bend the facets), no mirrored objects (no reflection at all) - deeper and bluer toward the middle, brighter at
// grazing angles (Fresnel). The disc UV is its own coordinate: radius 1 = the ring's inner lip.
// Opaque with an alpha-tested edge, writing depth: a translucent sheet let the grass behind the gate draw over it, and the
// liquid hides what is behind it anyway.
// HEADER: Description = "Hub portal liquid sheet: forms, bubbles, surges and settles (HubPortal PortalForm / PortalClose)";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "common/features.hlsl"

#include "common/shared.hlsl"

float PortalHash( float2 p )
{
	p = frac( p * float2( 123.34, 456.21 ) );
	p += dot( p, p + 45.32 );
	return frac( p.x * p.y );
}

float PortalNoise( float2 p )
{
	float2 c = floor( p );
	float2 f = frac( p );
	f = f * f * ( 3.0 - 2.0 * f );
	float a = PortalHash( c );
	float b = PortalHash( c + float2( 1.0, 0.0 ) );
	float d = PortalHash( c + float2( 0.0, 1.0 ) );
	float e = PortalHash( c + float2( 1.0, 1.0 ) );
	return lerp( lerp( a, b, f.x ), lerp( d, e, f.x ), f.y );
}

float2 PortalRotate( float2 p, float a )
{
	float s = sin( a );
	float c = cos( a );
	return float2( c * p.x - s * p.y, s * p.x + c * p.y );
}

// Height of the sheet along its front normal (metres) at disc coords d; also its coverage and extra glow.
float PortalSheet( float2 d, float t, float form, float close, out float mask, out float glow, out float depth )
{
	float r = length( d );
	float settle = smoothstep( 0.75, 1.0, form );
	float forming = 1.0 - settle;

	// The sheet runs in from the rim while it forms, and drains back to the centre when it closes.
	float front = 1.06 - 1.14 * smoothstep( 0.0, 0.5, form );
	float edge = 1.06 * ( 1.0 - close );
	mask = smoothstep( front - 0.03, front + 0.03, r ) * ( 1.0 - smoothstep( edge - 0.04, edge + 0.02, r ) );

	// Swirl: fast and tightly wound while forming, a slow turn once open.
	float twist = lerp( 0.7, 5.0, forming );
	float2 ds = PortalRotate( d, t * lerp( 0.3, 1.7, forming ) + twist * ( 1.0 - r ) );
	float n = PortalNoise( ds * 3.0 + t * 0.25 ) * 0.65 + PortalNoise( ds * 7.0 - t * 0.45 ) * 0.35;
	depth = n;

	float h = ( n - 0.5 ) * 0.05;
	// Small ripples running out from the middle, their phase broken by the swell so they never read as rings.
	h += sin( r * 15.0 - t * 3.0 + n * 4.0 ) * 0.01 * smoothstep( 0.05, 0.3, r );

	// Bubbling while it forms: blobs over the sheet and a boiling lip at the running front.
	float bub = PortalNoise( ds * 6.0 + float2( t * 2.1, -t * 1.7 ) );
	bub = bub * bub * bub;
	float lip = saturate( 1.0 - abs( r - front ) / 0.16 ) * ( 1.0 - smoothstep( 0.45, 0.55, form ) );
	h += forming * ( bub * 0.16 + lip * ( 0.05 + bub * 0.3 ) );

	// The surge: the middle bulges out through the ring and falls back.
	float surge = smoothstep( 0.45, 0.58, form ) * ( 1.0 - smoothstep( 0.6, 0.8, form ) );
	h += surge * 1.1 * exp( -r * r * 3.5 ) * ( 0.85 + 0.3 * n );

	// Then a few damped wobbles.
	float wob = smoothstep( 0.62, 0.7, form ) * ( 1.0 - settle );
	h += wob * sin( t * 11.0 ) * 0.07 * exp( -r * r * 2.0 );

	// Draining: the last of it boils as it goes.
	h += close * bub * 0.12;

	// The ring holds the rim still.
	h *= 1.0 - smoothstep( 0.86, 1.02, r );
	glow = forming * ( lip * 1.4 + bub * 0.5 ) + surge * 0.5 + close * 0.8;
	return h;
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

float PortalForm < Attribute( "PortalForm" ); Default( 1.0 ); >;
float PortalClose < Attribute( "PortalClose" ); Default( 0.0 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o = ProcessVertex( i );
	float mask, glow, depth;
	float h = PortalSheet( o.vTextureCoords.xy, g_flTime, PortalForm, PortalClose, mask, glow, depth );
	o.vPositionWs.xyz += normalize( o.vNormalWs.xyz ) * h * 40.0;
	o.vPositionPs.xyzw = Position3WsToPs( o.vPositionWs.xyz );
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "common/pixel.hlsl"

RenderState( CullMode, NONE );

float PortalForm < Attribute( "PortalForm" ); Default( 1.0 ); >;
float PortalClose < Attribute( "PortalClose" ); Default( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float mask, glow, depth;
	float2 d = i.vTextureCoords.xy;
	PortalSheet( d, g_flTime, PortalForm, PortalClose, mask, glow, depth );
	clip( mask - 0.5 );

	// Faceted: the triangle's own plane (the pixel look is in the mesh, like PixelFlatShading).
	float3 rel = i.vPositionWithOffsetWs.xyz;
	float3 N = normalize( cross( ddy( rel ), ddx( rel ) ) );
	float3 V = normalize( -rel );
	if ( dot( N, V ) < 0.0 )
		N = -N;
	float facing = saturate( dot( N, V ) );
	float fresnel = pow( 1.0 - facing, 3.0 );

	// Deep blue-violet in the middle, lighter toward the lip; the swell shifts it a little (no hue bands).
	float r = length( d );
	float3 deep = float3( 0.05, 0.07, 0.36 );
	float3 mid = float3( 0.22, 0.2, 0.86 );
	float3 pale = float3( 0.72, 0.68, 1.0 );
	float3 body = lerp( deep, mid, saturate( r * r * 0.8 + ( depth - 0.5 ) * 0.5 ) );

	// A soft key light from over the viewer's shoulder so the facets read; a narrow glint off the crests.
	float3 L = normalize( V + float3( 0.0, 0.0, 0.7 ) );
	float shade = 0.6 + 0.4 * saturate( dot( N, L ) );
	float glint = pow( saturate( dot( N, normalize( L + V ) ) ), 40.0 );

	float3 colour = body * shade * 1.7 + pale * ( glint * 0.9 + fresnel * 0.7 + glow * 0.6 );
	return float4( colour, 1.0 );
}

#endif // PS

