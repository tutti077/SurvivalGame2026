// vfx_unlit_tint: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "Unlit VFX for ModelRenderers: mesh vertex colour x renderer Tint (rgb + opacity), alpha blended, no depth write. Circuit node spheres at full brightness whatever the scene light.";
// HEADER: DevShader = true;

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
	ExtraShaderData_t extra = GetExtraPerInstanceShaderData( i.nInstanceTransformID );
	o.vVertexColor = extra.vTint;
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "common/pixel.hlsl"

RenderState( CullMode, NONE );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float alpha = saturate( i.vVertexColor.a );
	clip( alpha - 0.004 );
	return float4( i.vVertexColor.rgb, alpha );
}

#endif // PS

