// star_unlit: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "Unlit stars/celestials — texture × tint, alpha from renderer Tint.a for night fade.";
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
	// Ignore grey mesh verts — use ModelRenderer.Tint (rgb + opacity).
	ExtraShaderData_t extra = GetExtraPerInstanceShaderData( i.nInstanceTransformID );
	o.vVertexColor = extra.vTint;
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "common/utils/Material.CommonInputs.hlsl"
#include "common/pixel.hlsl"

RenderState( CullMode, NONE );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float alpha = saturate( i.vVertexColor.a );
	clip( alpha - 0.008 );

	float4 tex = g_tColor.Sample( TextureFiltering, i.vTextureCoords.xy );
	float3 color = tex.rgb * g_flTintColor.rgb * i.vVertexColor.rgb;
	return float4( color, alpha );
}

#endif // PS

