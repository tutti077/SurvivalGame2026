// blueprint_ghost: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Blueprint build pieces and unbuilt vehicle parts (BuildPiece.ApplyBlueprintGhost): a see-through blue frame that shows
// the structure (Mark 2026-12-14). Opaque, alpha-tested and writing depth: every face keeps only the lines of a world
// grid (GhostCellUnits apart) and its edge-on rim, the rest is cut away, so what stands behind shows through the holes.
// It cannot be an alpha-blended pane: in the terrain world the grass, the leaves and the sky draw after a pane that
// leaves no depth and paint it out (the Skiff blueprint was invisible in terrainTest, 2026-12-15), and a blended pane
// that does write depth cuts those same late draws out behind it and reads as a flat fill. KNOWLEDGE [vfx] / [building].
// Between the lines a screen-space dither keeps GhostFill of the pixels in a darker blue, so a flat wall reads as a
// see-through blue sheet like the curved Skiff hull does (Mark 2026-12-16 Game doc prompt: "The building blueprint
// shader is weird, can you make it have a blue hue like the skiff?"; before, a flat face kept only its sparse grid).
// HEADER: Description = "Blueprint ghost: blue world-grid lines and rim over a dithered blue fill, alpha tested, depth written";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "common/features.hlsl"

#include "common/shared.hlsl"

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

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o = ProcessVertex( i );
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "common/pixel.hlsl"

RenderState( CullMode, NONE );

float3 GhostTint < UiType( Color ); Default3( 0.35, 0.6, 1.0 ); UiGroup( "Material,10/10" ); >;
float GhostCellUnits < Default( 10.0 ); Range( 2.0, 80.0 ); UiGroup( "Material,10/20" ); >;
float GhostLineUnits < Default( 0.7 ); Range( 0.1, 8.0 ); UiGroup( "Material,10/30" ); >;
float GhostRimFacing < Default( 0.18 ); Range( 0.0, 1.0 ); UiGroup( "Material,10/40" ); >;
float GhostFill < Default( 0.4 ); Range( 0.0, 1.0 ); UiGroup( "Material,10/50" ); >;
float GhostFillShade < Default( 0.6 ); Range( 0.0, 1.0 ); UiGroup( "Material,10/60" ); >;

// 4x4 ordered (Bayer) threshold in [0,1) for a screen pixel.
float BayerThreshold( float2 vPixel )
{
	static const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
	uint2 p = uint2( vPixel ) & 3;
	return ( m[p.y * 4 + p.x] + 0.5 ) / 16.0;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 vPositionWs = i.vPositionWithOffsetWs + g_vCameraPositionWs;
	float3 N = normalize( i.vNormalWs );
	float3 V = normalize( g_vCameraPositionWs - vPositionWs );
	float flFacing = abs( dot( N, V ) );

	// distance to the nearest grid plane on each axis, in units; an axis the face looks along is skipped (its
	// coordinate is the same all over the face). Lines never get thinner than a pixel and a half.
	float3 vCell = vPositionWs / GhostCellUnits;
	float3 vDist = abs( frac( vCell + 0.5 ) - 0.5 ) * GhostCellUnits;
	float3 vWidth = max( GhostLineUnits * 0.5, fwidth( vPositionWs ) * 0.75 );
	float3 vOnLine = step( vDist, vWidth ) * step( abs( N ), 0.8 );
	float flKeep = max( max( vOnLine.x, vOnLine.y ), vOnLine.z );
	flKeep = max( flKeep, step( flFacing, GhostRimFacing ) );
	float flFill = step( BayerThreshold( i.vPositionSs.xy ), GhostFill ) * ( 1.0 - flKeep );
	clip( flKeep + flFill - 0.5 );
	return float4( GhostTint * lerp( 1.0, GhostFillShade, flFill ), 1.0 );
}

#endif // PS
