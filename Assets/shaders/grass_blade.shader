// grass_blade: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
//
// grass_blade — low-poly grass tufts for SurvivalGame2026 (Blender/scripts/create_grass_clump.py).
//
// Geometry blades (no alpha test), folded along the midrib and standing round the root, rendered double-sided. Wind is a
// vertex-shader bend driven by what WindSystem publishes every frame:
//
//   * vertex colour R = height along the blade (0 root → 1 tip). Displacement scales by
//     R^BendPower, so roots are pinned and tips carry the motion.
//   * UV: u across the blade (0 edge, 0.5 midrib, 1 edge), v up it. TextureDetail (grass_blade_detail.png, 128 px,
//     point sampled) multiplies the Base -> Tip colour x2: lengthwise fibres, a pale midrib, dry nicks (Mark 2026-11-23:
//     "theres no textures on the grass either, can you add some?").
//   * vertex colour B = which LOD the model is: 0.5 the near tuft, 1.0 its far twin (grass_clump<N>_v2_far: the same
//     blades without the fold, half the triangles). The far twins are planted by a second, wider clutter ring; this shader
//     hands over between the two by camera distance (the "Far LOD" group) and draws both with the same colours, so there
//     is one material and nothing to keep in step (Mark 2026-12-01: "make sure the silhouette and color matches").
//   * vertex colour G = per-blade phase. Everything "per clump" (size, colour, distance thinning) is hashed from the
//     instance's root position here, so two copies of one model never look alike (B used to carry it: it was baked per
//     MODEL, so each of the four models had one colour and one thinning rank - Mark 2026-11-18: "too similar").
//   * the breeze (WindStrength) is a gentle patchy lean: a value-noise field sliding downwind by WindFieldOffset, which
//     WindSystem accumulates (the old t x direction product swung the whole field round whenever the heading wandered).
//   * gusts are ORBS (Mark 2026-11-18: "invisible orbs that float through the fields and make the grass wiggle when it
//     hits them"): up to eight drifting discs (WindOrb0..7: centre xy, radius, strength). Grass inside one leans with
//     the wind and shivers; grass outside only has the breeze. No scene-wide gust: that pumped every clump at once.
//   * pushers (Mark 2026-12-28: "Can you make it so grass moves away from the player as they walk on it?"): up to eight
//     feet positions (GrassPusher0..7: xyz feet, w radius, 0 = unused) that GrassPushSystem publishes from the players
//     and creatures nearest the camera. A blade inside one bends away from it about its root (tip most, root not at
//     all) by up to GrassPushParams.x degrees, and stops swaying while it is trodden down.
//
// Lit like the ground it stands on (Mark 2026-10-21: "it should have the same properties as the terrain so it
// doesn't stand out"): GrassScatterer tilts every instance onto the ground normal, the vertex stage stands the
// blades back upright about their root and hands that normal to the pixel stage, which lights it the way
// pixel_lit.shader lights terrain_ground.vmat — Lambert sun / moon + local lights (6 bands, like the ground), no
// specular, roughness 1, the engine's sky ambient and AO. Only the albedo (Base → Tip) and the root AO differ.
//
// Written against the "common/*.hlsl" path like tempwater.shader; the vertex block follows
// the core foliage.shader pattern (bend in world space after the instance transform, so the
// same shader works on Clutter batches and on ordinary ModelRenderers).
//
// HEADER: Description = "Grass blade clump with wind sway";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );
#include "common/features.hlsl"

#include "common/shared.hlsl"

struct VertexInput
{
	#include "common/vertexinput.hlsl"

	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"

	float4 vColor : COLOR0;
	// The ground normal under the clump (the instance's up axis) — the pixel stage lights the blade with it.
	float3 vGroundNormalWs : TEXCOORD9;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

// Set once per frame by Survival.WindSystem — on Scene.RenderAttributes and directly on the grass material.
float3 WindDirection < Attribute( "WindDirection" ); Default3( 1.0, 0.0, 0.0 ); >;
float WindStrength < Attribute( "WindStrength" ); Default( 0.0 ); >;
// How far the breeze field has slid downwind so far, engine units (WindSystem adds direction x speed every frame)
float3 WindFieldOffset < Attribute( "WindFieldOffset" ); Default3( 0.0, 0.0, 0.0 ); >;
// Gust orbs: xy = centre (engine units), z = radius (engine units), w = strength (0 = unused)
float4 WindOrb0 < Attribute( "WindOrb0" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 WindOrb1 < Attribute( "WindOrb1" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 WindOrb2 < Attribute( "WindOrb2" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 WindOrb3 < Attribute( "WindOrb3" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 WindOrb4 < Attribute( "WindOrb4" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 WindOrb5 < Attribute( "WindOrb5" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 WindOrb6 < Attribute( "WindOrb6" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 WindOrb7 < Attribute( "WindOrb7" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;
// Walkers (Survival.GrassPushSystem, data/grass_push.json): xyz = feet (engine units), w = radius (engine units, 0 = unused)
float4 GrassPusher0 < Attribute( "GrassPusher0" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 GrassPusher1 < Attribute( "GrassPusher1" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 GrassPusher2 < Attribute( "GrassPusher2" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 GrassPusher3 < Attribute( "GrassPusher3" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 GrassPusher4 < Attribute( "GrassPusher4" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 GrassPusher5 < Attribute( "GrassPusher5" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 GrassPusher6 < Attribute( "GrassPusher6" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 GrassPusher7 < Attribute( "GrassPusher7" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
// x = how far a tip leans at a walker's feet (degrees), y = feet further than this above / below a root push nothing (engine units)
float4 GrassPushParams < Attribute( "GrassPushParams" ); Default4( 70.0, 48.0, 0.0, 0.0 ); >;

// Material tuning. Distances are engine units (40 u/m): SwayAmount 24 = a 60 cm tip lean at full strength.
float SwayAmount < Default( 24.0 ); Range( 0.0, 60.0 ); UiGroup( "Wind,10/10" ); >;
// Size of the breeze's patches (800 = 20 m). Smaller detail rides on top at 2.3x this frequency.
float BreezePatchLength < Default( 800.0 ); Range( 40.0, 4000.0 ); UiGroup( "Wind,10/30" ); >;
// Tip lean inside a gust orb at strength 1, as a multiple of SwayAmount
float OrbLean < Default( 1.0 ); Range( 0.0, 3.0 ); UiGroup( "Wind,10/40" ); >;
// The shiver inside an orb: blades whip side to side this much (x SwayAmount) at OrbWiggleSpeed
float OrbWiggle < Default( 0.35 ); Range( 0.0, 2.0 ); UiGroup( "Wind,10/42" ); >;
float OrbWiggleSpeed < Default( 9.0 ); Range( 0.0, 30.0 ); UiGroup( "Wind,10/44" ); >;
// The breeze rocks every tuft the way it rocks the trees (pixel_lit F_WIND: lean downwind, swing back past upright):
// RockAmount of the lean comes and goes at RockHz; neighbours within RockWaveMeters swing nearly together (the phase is
// a noise field over the ground, not a wave along the wind: that swung the whole field whenever the heading wandered)
float RockAmount < Default( 0.8 ); Range( 0.0, 1.5 ); UiGroup( "Wind,10/20" ); >;
float RockHz < Default( 0.45 ); Range( 0.0, 3.0 ); UiGroup( "Wind,10/22" ); >;
float RockWaveMeters < Default( 9.0 ); Range( 1.0, 80.0 ); UiGroup( "Wind,10/24" ); >;
float FlutterAmount < Default( 0.8 ); Range( 0.0, 10.0 ); UiGroup( "Wind,10/50" ); >;
float FlutterSpeed < Default( 4.0 ); Range( 0.0, 20.0 ); UiGroup( "Wind,10/60" ); >;
float BendPower < Default( 2.0 ); Range( 1.0, 4.0 ); UiGroup( "Wind,10/70" ); >;

// Distance thinning, in metres from the camera (one density is planted everywhere; this is what the eye sees).
// Every clump stays inside Full Range; between Full and Thin Range the kept share falls to Far Keep; past
// Cull Range nothing. A dropped clump collapses to its root (no pixels) — smooth, per clump, moves with you.
// Cull Range has to sit inside the near clutter ring (Grass — Range (m), 77 m since 2026-11-19) or the ring's edge pops.
float ThinFullMeters < Default( 35.0 ); Range( 0.0, 600.0 ); UiGroup( "Distance,20/10" ); >;
float ThinFarMeters < Default( 58.0 ); Range( 0.0, 600.0 ); UiGroup( "Distance,20/20" ); >;
float ThinFarKeep < Default( 0.35 ); Range( 0.0, 1.0 ); UiGroup( "Distance,20/30" ); >;
float ThinCullMeters < Default( 68.0 ); Range( 0.0, 1000.0 ); UiGroup( "Distance,20/40" ); >;
// A clump about to be kept grows out of the ground instead of appearing whole: this much of the keep share
// (0-1) is spent rising from nothing to full height. 0 = the old hard pop.
float ThinGrowBand < Default( 0.15 ); Range( 0.0, 0.5 ); UiGroup( "Distance,20/50" ); >;

// The far LOD (models with vertex colour B = 1, planted by the far clutter ring at a third of the near density): no
// far tuft inside Start, all of them from Full - the stretch where the near tufts thin out and cull, so the field
// changes hands without a gap or a doubled band. Then every far tuft to Thin Start, the kept share falling to
// Far Keep at Thin End, nothing past Cull. Cull has to sit inside the far ring (Grass — Far Range (m), 153 m).
float FarLodStartMeters < Default( 50.0 ); Range( 0.0, 600.0 ); UiGroup( "Far LOD,25/10" ); >;
float FarLodFullMeters < Default( 68.0 ); Range( 0.0, 600.0 ); UiGroup( "Far LOD,25/20" ); >;
float FarLodThinStartMeters < Default( 95.0 ); Range( 0.0, 1000.0 ); UiGroup( "Far LOD,25/30" ); >;
float FarLodThinEndMeters < Default( 125.0 ); Range( 0.0, 1000.0 ); UiGroup( "Far LOD,25/40" ); >;
float FarLodFarKeep < Default( 0.6 ); Range( 0.0, 1.0 ); UiGroup( "Far LOD,25/50" ); >;
float FarLodCullMeters < Default( 140.0 ); Range( 0.0, 2000.0 ); UiGroup( "Far LOD,25/60" ); >;

// Per-clump size, hashed from the root position: every tuft gets its own height and girth on top of the scatterer's
// uniform scale, so the same model reads as a squat tuft here and a tall thin one there.
float HeightVariation < Default( 0.35 ); Range( 0.0, 0.9 ); UiGroup( "Shape,30/10" ); >;
float WidthVariation < Default( 0.3 ); Range( 0.0, 0.9 ); UiGroup( "Shape,30/20" ); >;

// How deep inside one gust orb a root stands, times the orb's strength (0 outside it)
float OrbAmount( float4 orb, float2 root )
{
	float d = length( root - orb.xy ) / max( orb.z, 1.0 );
	float f = saturate( 1.0 - d );
	return f * f * ( 3.0 - 2.0 * f ) * orb.w;
}

// One walker's push on a blade vertex: the direction away from its feet (taken at the vertex, so a clump it stands in
// splays open) times how deep inside its radius the clump's root stands, faded out when the feet are well above or below
// the root (a jump, a bird, the top of a bank). Zero for an empty slot.
float2 PushFrom( float4 vPusher, float3 vRoot, float2 vVertexXy )
{
	if ( vPusher.w <= 0.0 )
		return float2( 0.0, 0.0 );
	float f = saturate( 1.0 - length( vRoot.xy - vPusher.xy ) / vPusher.w );
	f = f * f * ( 3.0 - 2.0 * f );
	f *= saturate( 1.0 - abs( vRoot.z - vPusher.z ) / max( GrassPushParams.y, 1.0 ) );
	float2 vAway = vVertexXy - vPusher.xy;
	float flAway = length( vAway );
	return flAway > 0.01 ? vAway * ( f / flAway ) : float2( 0.0, 0.0 );
}

// Cheap 2D value noise for the gust field — three octaves of this read as drifting patches of wind
// instead of evenly spaced sine stripes (Mark 2026-10-13: the bands were too regular).
float Hash21( float2 p )
{
	p = frac( p * float2( 123.34, 456.21 ) );
	p += dot( p, p + 45.32 );
	return frac( p.x * p.y );
}

float ValueNoise( float2 p )
{
	float2 i = floor( p );
	float2 f = frac( p );
	f = f * f * ( 3.0 - 2.0 * f );
	float a = Hash21( i );
	float b = Hash21( i + float2( 1.0, 0.0 ) );
	float c = Hash21( i + float2( 0.0, 1.0 ) );
	float d = Hash21( i + float2( 1.0, 1.0 ) );
	return lerp( lerp( a, b, f.x ), lerp( c, d, f.x ), f.y );
}

// Rotate v by the shortest arc that takes the unit vector vUp onto +Z (Rodrigues; vUp.z > 0 — grass never
// grows past Max Slope).
float3 RotateUpToZ( float3 v, float3 vUp )
{
	float3 vAxis = cross( vUp, float3( 0.0, 0.0, 1.0 ) );
	return v * vUp.z + cross( vAxis, v ) + vAxis * ( dot( vAxis, v ) / ( 1.0 + vUp.z ) );
}

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o = ProcessVertex( i );
	o.vColor = i.vColor;

	float3x4 matObjectToWorld = GetTransformMatrix( i.nInstanceTransformID );
	float3 vRootWs = mul( matObjectToWorld, float4( 0.0, 0.0, 0.0, 1.0 ) );
	float3 vPositionWs = mul( matObjectToWorld, float4( i.vPositionOs.xyz, 1.0 ) );

	// The instance leans with the ground only to carry its normal: stand the blades back up about the root.
	float3 vUpWs = normalize( mul( matObjectToWorld, float4( 0.0, 0.0, 1.0, 0.0 ) ) );
	o.vGroundNormalWs = vUpWs;
	vPositionWs = vRootWs + RotateUpToZ( vPositionWs - vRootWs, vUpWs );
	o.vNormalWs = RotateUpToZ( o.vNormalWs, vUpWs );

	// Three per-clump randoms from where the clump stands (stable: a root never moves)
	float flRandA = Hash21( vRootWs.xy * 0.0731 );
	float flRandB = Hash21( vRootWs.yx * 0.0417 + 19.7 );
	float flRandC = Hash21( vRootWs.xy * 0.0293 + 61.3 );
	o.vColor.b = flRandC;   // the pixel stage's colour variation

	// Its own height and girth
	float3 vLocal = vPositionWs - vRootWs;
	vLocal.xy *= 1.0 + ( flRandA * 2.0 - 1.0 ) * WidthVariation;
	vLocal.z *= 1.0 + ( flRandB * 2.0 - 1.0 ) * HeightVariation;
	vPositionWs = vRootWs + vLocal;

	float flHeight01 = saturate( i.vColor.r );
	float flWeight = pow( flHeight01, BendPower );
	float flPhase = i.vColor.g * 6.2831853;

	// Distance thinning by the per-clump random, so the kept share is exact and never flickers.
	float flCamDist = distance( vRootWs, g_vCameraPositionWs ) / 40.0;
	float flKeep = lerp( 1.0, ThinFarKeep, smoothstep( ThinFullMeters, max( ThinFarMeters, ThinFullMeters + 1.0 ), flCamDist ) );
	flKeep *= 1.0 - smoothstep( ThinCullMeters * 0.85, max( ThinCullMeters, 1.0 ), flCamDist );
	// The far twin (vertex colour B = 1; the near tuft bakes 0.5) has its own distances
	if ( i.vColor.b > 0.75 )
	{
		flKeep = smoothstep( FarLodStartMeters, max( FarLodFullMeters, FarLodStartMeters + 1.0 ), flCamDist );
		flKeep *= lerp( 1.0, FarLodFarKeep, smoothstep( FarLodThinStartMeters, max( FarLodThinEndMeters, FarLodThinStartMeters + 1.0 ), flCamDist ) );
		flKeep *= 1.0 - smoothstep( FarLodCullMeters * 0.85, max( FarLodCullMeters, 1.0 ), flCamDist );
	}
	// Dropped clumps collapse onto their root: zero area, nothing rasterised — and nothing else computed. The branch is
	// uniform per clump, so the warp takes it as a whole; from 500 m up every clump is culled and the ring cost ~0.
	// The keep share is stretched by the grow band so that at full keep every clump stands at full height.
	float flBand = max( ThinGrowBand, 1e-4 );
	float flKeepSoft = flKeep * ( 1.0 + flBand );
	if ( flRandC >= flKeepSoft )
	{
		o.vPositionWs.xyz = vRootWs;
		o.vPositionPs.xyzw = Position3WsToPs( vRootWs );
		return FinalizeVertex( o );
	}

	// Fade in: a clump that has just crossed its keep threshold rises out of the ground (and fills out) over the
	// band, so walking forward grows the far grass in rather than popping whole tufts (Mark 2026-11-19).
	float flGrow = saturate( ( flKeepSoft - flRandC ) / flBand );
	flGrow = flGrow * flGrow * ( 3.0 - 2.0 * flGrow );
	vLocal.xy *= lerp( 0.5, 1.0, flGrow );
	vLocal.z *= flGrow;
	vPositionWs = vRootWs + vLocal;

	float2 vWind = normalize( WindDirection.xy + float2( 1e-4, 0.0 ) );
	float2 vSide = float2( -vWind.y, vWind.x );
	float t = g_flTime;

	// The breeze: value noise over the ground, sliding downwind (WindFieldOffset). Two octaves: big patches and mid
	// detail - a third, finer one made every blade flick as the field slid past (Mark 2026-10-13: twitching).
	float2 vFieldPos = ( vRootWs.xy - WindFieldOffset.xy ) / max( BreezePatchLength, 1.0 );
	float flNoise = ValueNoise( vFieldPos ) * 0.65
	              + ValueNoise( vFieldPos * 2.3 + 7.1 ) * 0.35;
	// The lean answers a light wind strongly and levels off in a gale (0.25 -> 0.42, 1.0 -> 0.89): linear in the wind, a
	// clear day's 0.25 moved the tips a few centimetres while the trees beside them swung
	float flBreeze = ( 1.0 - exp( -2.2 * max( WindStrength, 0.0 ) ) ) * ( 0.35 + 0.9 * flNoise );
	// Held still, that lean is a field of bent but motionless grass under swinging trees (Mark 2026-11-18: "grass is
	// barely moving at all while trees are really going"). Rock it on the trees' beat, patch by patch, each
	// tuft a little off its neighbours.
	float flRockPhase = 6.2831853 * ( t * RockHz + 2.0 * ValueNoise( vRootWs.xy / max( RockWaveMeters * 40.0, 1.0 ) + 3.7 ) ) + flRandA * 2.2;
	float flRock = 1.0 + RockAmount * ( sin( flRockPhase ) * 0.75 + sin( flRockPhase * 2.7 + flRandB * 6.2831853 ) * 0.25 );

	// Gust orbs: only grass an orb is passing over gets more than the breeze
	float flOrb = OrbAmount( WindOrb0, vRootWs.xy ) + OrbAmount( WindOrb1, vRootWs.xy )
	            + OrbAmount( WindOrb2, vRootWs.xy ) + OrbAmount( WindOrb3, vRootWs.xy )
	            + OrbAmount( WindOrb4, vRootWs.xy ) + OrbAmount( WindOrb5, vRootWs.xy )
	            + OrbAmount( WindOrb6, vRootWs.xy ) + OrbAmount( WindOrb7, vRootWs.xy );
	flOrb = min( flOrb, 2.5 );

	float flLean = ( flBreeze * flRock + flOrb * OrbLean ) * SwayAmount;
	// Small cross-wind shimmer per blade in the breeze; inside an orb every blade whips on its own beat
	float flFlutter = sin( t * FlutterSpeed + flPhase * 2.0 + flRandA * 6.2831853 ) * FlutterAmount * flBreeze
	                + sin( t * OrbWiggleSpeed * ( 0.8 + 0.4 * flRandB ) + flPhase * 3.0 ) * OrbWiggle * SwayAmount * flOrb;
	// ...and nods along the wind as well, so the patch boils instead of combing flat
	flLean += sin( t * OrbWiggleSpeed * 0.63 * ( 0.8 + 0.4 * flRandA ) + flPhase * 2.0 + 1.7 ) * OrbWiggle * 0.6 * SwayAmount * flOrb;

	float3 vOffset = float3( vWind * flLean + vSide * flFlutter, 0.0 ) * flWeight;
	// A leaning blade does not get longer: drop the tip a little as it moves sideways.
	vOffset.z -= length( vOffset.xy ) * 0.15;

	// Walkers: bend the blade away about its root. The angle grows with the height along the blade, so it curls over
	// (the root stands, the tip lies furthest out and lowest) and keeps its length; a trodden blade stops swaying.
	float2 vPush = PushFrom( GrassPusher0, vRootWs, vPositionWs.xy ) + PushFrom( GrassPusher1, vRootWs, vPositionWs.xy )
	             + PushFrom( GrassPusher2, vRootWs, vPositionWs.xy ) + PushFrom( GrassPusher3, vRootWs, vPositionWs.xy )
	             + PushFrom( GrassPusher4, vRootWs, vPositionWs.xy ) + PushFrom( GrassPusher5, vRootWs, vPositionWs.xy )
	             + PushFrom( GrassPusher6, vRootWs, vPositionWs.xy ) + PushFrom( GrassPusher7, vRootWs, vPositionWs.xy );
	float flPushLen = length( vPush );
	if ( flPushLen > 0.001 )
	{
		float flPush = min( flPushLen, 1.0 );
		float flBend = radians( GrassPushParams.x ) * flPush * flHeight01;
		float flUp = vPositionWs.z - vRootWs.z;
		vPositionWs.xy += ( vPush / flPushLen ) * ( flUp * sin( flBend ) );
		vPositionWs.z += flUp * ( cos( flBend ) - 1.0 );
		vOffset *= 1.0 - 0.8 * flPush;
	}

	o.vPositionWs.xyz = vPositionWs + vOffset;
	o.vPositionPs.xyzw = Position3WsToPs( o.vPositionWs.xyz );

	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "common/pixel.hlsl"
#include "common/classes/Light.hlsl"

// Both faces of every blade: the clump is a single plane and must read from behind.
RenderState( CullMode, NONE );

// The blade's texture: a tint over Base -> Tip, x2 (linear 0.5 = unchanged). Nearest texel, like every other surface.
CreateInputTexture2D( TextureDetail, Srgb, 8, "", "_color", "Grass,10/5", Default3( 0.735, 0.735, 0.735 ) );
Texture2D g_tDetail < Channel( RGB, Box( TextureDetail ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

// Look v2 sky light (EnvironmentDayNightCycle.Look.cs; same attributes and function as pixel_lit.shader, so a clump still
// matches the ground under it). LookV2 0 = the flat engine ambient as before.
float g_flLookV2 < Attribute( "LookV2" ); Default( 0.0 ); >;
float3 g_vLookAmbientSky < Attribute( "LookAmbientSky" ); Default3( 0.0, 0.0, 0.0 ); >;
float3 g_vLookAmbientHorizon < Attribute( "LookAmbientHorizon" ); Default3( 0.0, 0.0, 0.0 ); >;
float3 g_vLookAmbientGround < Attribute( "LookAmbientGround" ); Default3( 0.0, 0.0, 0.0 ); >;
float3 g_vLookAmbientFlat < Attribute( "LookAmbientFlat" ); Default3( 0.0, 0.0, 0.0 ); >;

// Look v2 face light: the sun's angle term as pixel_lit.shader shapes it, so a clump keeps the brightness of the ground
float g_flLookFaceLight < Attribute( "LookFaceLight" ); Default( 0.0 ); >;
float g_flLookSunFloor < Attribute( "LookSunFloor" ); Default( 0.2 ); >;
float g_flLookSunPower < Attribute( "LookSunPower" ); Default( 1.2 ); >;

float LookSunAngle( float flNdotL )
{
	if ( g_flLookV2 < 0.5 || g_flLookFaceLight < 0.5 )
		return flNdotL;
	float flFloor = clamp( g_flLookSunFloor, 0.0, 0.9 );
	return pow( saturate( ( flNdotL - flFloor ) / ( 1.0 - flFloor ) ), max( g_flLookSunPower, 0.1 ) );
}

float3 LookHemiAmbient( float3 N, float3 vEngine )
{
	float t = N.z;
	float3 c = t >= 0.0
		? lerp( g_vLookAmbientHorizon, g_vLookAmbientSky, saturate( t ) )
		: lerp( g_vLookAmbientHorizon, g_vLookAmbientGround, saturate( -t ) );
	const float3 vLuma = float3( 0.2126, 0.7152, 0.0722 );
	float flFlat = max( dot( g_vLookAmbientFlat, vLuma ), 1e-5 );
	return c * ( dot( vEngine, vLuma ) / flFlat );
}
SamplerState g_sDetailSampler < Filter( POINT ); AddressU( WRAP ); AddressV( WRAP ); >;
float DetailStrength < Default( 1.0 ); Range( 0.0, 1.0 ); UiGroup( "Grass,10/6" ); >;

float3 BaseColor < UiType( Color ); Default3( 0.13, 0.30, 0.07 ); UiGroup( "Grass,10/10" ); >;
float3 TipColor < UiType( Color ); Default3( 0.56, 0.74, 0.24 ); UiGroup( "Grass,10/20" ); >;
float ColorVariation < Default( 0.15 ); Range( 0.0, 1.0 ); UiGroup( "Grass,10/30" ); >;
// Some clumps dry out: the per-clump random drifts the hue toward this (yellow-green straw), up to DryAmount
float3 DryColor < UiType( Color ); Default3( 0.13, 0.13, 0.045 ); UiGroup( "Grass,10/40" ); >;
float DryAmount < Default( 0.35 ); Range( 0.0, 1.0 ); UiGroup( "Grass,10/50" ); >;
// Low-poly facets: each flat face is this much brighter / darker by which way it faces round the compass
float FacetShade < Default( 0.22 ); Range( 0.0, 1.0 ); UiGroup( "Grass,10/70" ); >;
float RootDarkening < Default( 0.45 ); Range( 0.0, 1.0 ); UiGroup( "Grass,10/60" ); >;
// Local lights (torches, fires) in brightness bands — pixel_lit's PixelLightSteps, which the ground uses at 6.
float LightSteps < Default( 6.0 ); Range( 0.0, 16.0 ); UiGroup( "Lighting,20/10" ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init( i );
	// Before any branch: derivatives.
	float3 vReceiverNormalWs = ComputeShadowReceiverNormal( m.WorldPosition );

	// The ground's normal, not the blade's: a clump is lit exactly like the terrain under it.
	m.Normal = normalize( i.vGroundNormalWs );

	float flHeight01 = saturate( i.vColor.r );
	float3 vAlbedo = lerp( BaseColor, TipColor, flHeight01 );
	vAlbedo *= lerp( float3( 1.0, 1.0, 1.0 ), g_tDetail.Sample( g_sDetailSampler, i.vTextureCoords.xy ).rgb * 2.0, DetailStrength );
	// Per clump: brightness, and a drift toward dry straw on the clumps whose random lands high
	vAlbedo *= 1.0 + ( i.vColor.b - 0.5 ) * 2.0 * ColorVariation;
	vAlbedo = lerp( vAlbedo, DryColor * ( 0.55 + 0.45 * flHeight01 ), saturate( ( frac( i.vColor.b * 7.31 ) - 0.6 ) * 2.5 ) * DryAmount );
	// Facets: the face's own direction (from the surface derivatives - the vertex normal is the ground's for lighting)
	// against a fixed compass bearing, so the two halves of a folded blade are two tones in any light
	float3 vFace = normalize( cross( ddx( m.WorldPosition ), ddy( m.WorldPosition ) ) + float3( 0.0, 0.0, 1e-6 ) );
	vAlbedo *= 1.0 + ( abs( dot( vFace.xy, float2( 0.8, 0.6 ) ) ) - 0.5 ) * 2.0 * FacetShade;

	m.Albedo = vAlbedo;
	m.Metalness = 0.0;
	m.Roughness = 1.0;   // the ground's PixelSpecular 0: no highlight, flattest sky reflection
	m.AmbientOcclusion = lerp( 1.0 - RootDarkening, 1.0, flHeight01 );
	m.Opacity = 1.0;

	// Direct light as pixel_lit.shader does it for terrain_ground.vmat: Lambert, no specular.
	float3 N = m.Normal;
	float3 vDirectDiffuse = 0.0;
	// The constants hold the primary sun only; any other directional light (an "extra sun" under Borealis) comes in
	// the light list below, which skips just the one drawn here, matched by direction (as pixel_lit.shader does).
	float3 vFastSunDir = 0.0;
	if ( g_DirectionalLightEnabled )
	{
		float3 L = normalize( -g_DirectionalLightDirection.xyz );
		vFastSunDir = L;
		float flVis = 1.0;
		if ( g_DirectionalLightCascadeCount > 0 )
			flVis = DirectionalLightShadow::GetVisibility( m.WorldPosition, vReceiverNormalWs, i.vPositionSs );
		vDirectDiffuse += g_DirectionalLightColor.rgb * ( LookSunAngle( saturate( dot( N, L ) ) ) * flVis );
	}

	uint nLightCount = Light::Count( i.vPositionSs );
	[loop]
	for ( uint n = 0; n < nLightCount; n++ )
	{
		Light light = Light::From( m.WorldPosition, i.vPositionSs, n, i.vLightmapUV, vReceiverNormalWs );
		bool bDirectional = light.LightData.Type == LightType::LightTypeDirectional;
		if ( bDirectional && g_DirectionalLightEnabled && dot( light.Direction, vFastSunDir ) > 0.9999 )
			continue; // already lit through the constants above (an extra sun is drawn here)
		if ( !bDirectional )
		{
			float3 vToLight = light.Position - m.WorldPosition;
			if ( dot( vToLight, vToLight ) > light.LightData.RadiusSquared )
				continue;
		}
		float f = ( bDirectional ? LookSunAngle( saturate( dot( N, light.Direction ) ) ) : saturate( dot( N, light.Direction ) ) ) * light.Attenuation * light.Visibility;
		if ( !bDirectional && LightSteps >= 1.0 )
			f = floor( f * LightSteps + 0.5 ) / LightSteps;
		vDirectDiffuse += light.Color * f;
	}

	// Indirect (sky ambient, probes, AO) from the engine, like the ground.
	CombinerInput ci = ShadingModelStandard::MaterialToCombinerInput( m );
	LightingTerms_t lt = InitLightingTerms();
	CalculateIndirectLighting( lt, ci );
	if ( g_flLookV2 > 0.5 )
		lt.vIndirectDiffuse.rgb = LookHemiAmbient( N, lt.vIndirectDiffuse.rgb );
	float3 vDiffuseAO = CalculateDiffuseAmbientOcclusion( ci, lt );
	lt.vIndirectDiffuse.rgb *= vDiffuseAO;
	vDirectDiffuse *= lerp( float3( 1.0, 1.0, 1.0 ), vDiffuseAO, ci.flAmbientOcclusionDirectDiffuse );

	// No indirect specular: at roughness 1 it was still a flat grey-blue sky term added on top, which washed every blade
	// out to a pale sage beside the ground it stands on (Mark 2026-11-18: "kinda the wrong color")
	float3 vColor = ( vDirectDiffuse + lt.vIndirectDiffuse.rgb ) * ci.vDiffuseColor.rgb;
	return DoAtmospherics( m.WorldPosition, m.ScreenPosition.xy, float4( vColor, 1.0 ) );
}

#endif // PS

