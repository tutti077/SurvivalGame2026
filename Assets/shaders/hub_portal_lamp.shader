// hub_portal_lamp: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Hub ring gate lamp lens (Tools/hub/generate_hub.py, Code/Hub/HubPortal.cs): opaque, unlit, its colour is the per-renderer
// PortalLampGlow attribute. An attribute, not the renderer Tint: tints are 8 bits per channel and wrap above 1 (an HDR violet
// came out yellow), and a lit lamp needs to be brighter than 1 to bloom.
// HEADER: Description = "Hub portal lamp: unlit glow from the PortalLampGlow attribute (HDR)";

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

float3 PortalLampGlow < Attribute( "PortalLampGlow" ); Default3( 0.07, 0.06, 0.09 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	return float4( PortalLampGlow, 1.0 );
}

#endif // PS

