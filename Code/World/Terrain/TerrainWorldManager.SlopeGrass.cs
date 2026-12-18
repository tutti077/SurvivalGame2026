using System;
using Sandbox;

namespace Survival;

/// <summary>
/// No grass on the bare Clover slopes (Mark 2026-12-17 playtest notes: "The slope driven texturing should also remove
/// some of the vegetation, grass doesnt grow on rocks"). pixel_lit's Clover slope rule turns grass ground to dirt from
/// 13° and to rocky soil from 19°, pushed about by its splat noise so the bare ground comes in patches. This is the same
/// rule on the CPU, read from a copy of that noise (data/splat_noise_rg.txt, baked from sky_clouds.png's r and g by
/// Tools/splat_noise/bake_splat_noise.py), so a clump is left out exactly where the shader draws rock, and thinned where
/// it draws dirt. Ground cover uses the same filter, so the flowers and plants go too.
/// </summary>
public sealed partial class TerrainWorldManager
{
	const string SplatNoisePath = "data/splat_noise_rg.txt";
	const int SplatNoiseSide = 256;

	// pixel_lit defaults (terrain_ground.vmat sets none of these): keep in step with the shader
	const float SlopeNoiseMeters = 40f;              // SplatNoiseMeters
	const float SlopeEdgeWanderDeg = 5f;             // SlopeEdgeWanderDegrees
	const float SlopeCloverPatchDeg = 4f;            // SlopeCloverPatchDegrees
	const float SlopeCloverDirtStartDeg = 13f;       // SlopeCloverDirtStartDegrees
	const float SlopeCloverDirtFullDeg = 21f;        // SlopeCloverDirtFullDegrees
	const float SlopeCloverRockStartDeg = 19f;       // SlopeCloverRockStartDegrees
	const float SlopeCloverRockFullDeg = 27f;        // SlopeCloverRockFullDegrees

	/// <summary>Rocky soil share past which no clump grows at all.</summary>
	const float SlopeGrassRockCutoff = 0.5f;
	/// <summary>Share of the clumps a fully dirt pixel loses (the rest stand in thin tufts on the bank).</summary>
	const float SlopeGrassDirtThin = 0.75f;

	static byte[] _splatNoise;
	static bool _splatNoiseTried;

	static byte[] SplatNoise
	{
		get
		{
			if ( _splatNoiseTried )
				return _splatNoise;
			_splatNoiseTried = true;
			try
			{
				if ( FileSystem.Mounted.FileExists( SplatNoisePath ) )
				{
					var bytes = Convert.FromBase64String( FileSystem.Mounted.ReadAllText( SplatNoisePath ).Trim() );
					if ( bytes.Length == SplatNoiseSide * SplatNoiseSide * 2 )
						_splatNoise = bytes;
				}
			}
			catch ( Exception e )
			{
				Log.Warning( $"[TerrainWorldManager] slope grass: could not read {SplatNoisePath} ({e.Message}); grass grows on every slope" );
			}
			if ( _splatNoise is null )
				Log.Warning( $"[TerrainWorldManager] slope grass: {SplatNoisePath} missing; grass grows on every slope" );
			return _splatNoise;
		}
	}

	/// <summary>The shader's bilinear, wrapping sample of the noise's r and g at a uv (Linear, no sRGB).</summary>
	static (float R, float G) SampleSplatNoise( byte[] noise, float u, float v )
	{
		var fx = (u * SplatNoiseSide) - 0.5f;
		var fy = (v * SplatNoiseSide) - 0.5f;
		var x0f = MathF.Floor( fx );
		var y0f = MathF.Floor( fy );
		var tx = fx - x0f;
		var ty = fy - y0f;
		var x0 = (((int)x0f % SplatNoiseSide) + SplatNoiseSide) % SplatNoiseSide;
		var y0 = (((int)y0f % SplatNoiseSide) + SplatNoiseSide) % SplatNoiseSide;
		var x1 = (x0 + 1) % SplatNoiseSide;
		var y1 = (y0 + 1) % SplatNoiseSide;
		float R( int x, int y ) => noise[((y * SplatNoiseSide) + x) * 2] / 255f;
		float G( int x, int y ) => noise[(((y * SplatNoiseSide) + x) * 2) + 1] / 255f;
		var r = ((R( x0, y0 ) * (1f - tx)) + (R( x1, y0 ) * tx)) * (1f - ty) + ((R( x0, y1 ) * (1f - tx)) + (R( x1, y1 ) * tx)) * ty;
		var g = ((G( x0, y0 ) * (1f - tx)) + (G( x1, y0 ) * tx)) * (1f - ty) + ((G( x0, y1 ) * (1f - tx)) + (G( x1, y1 ) * tx)) * ty;
		return (r, g);
	}

	static float SlopeSmoothStep( float a, float b, float x )
	{
		var t = Math.Clamp( (x - a) / Math.Max( b - a, 0.1f ), 0f, 1f );
		return t * t * (3f - (2f * t));
	}

	/// <summary>
	/// True when the shader draws grass ground under this Clover clump (not rocky soil, and the clump survives the
	/// thinning on dirt). Called only where <see cref="IsGrassAllowedAt"/> already found Clover leading, so the shader's
	/// Clover share there is close to 1 and the Clover thresholds apply as they are.
	/// </summary>
	bool IsCloverSlopeGrassy( Vector3 world )
	{
		var noise = SplatNoise;
		if ( noise is null )
			return true;
		if ( SampleGrassGround( world.x, world.y ) is not { } ground )
			return true;

		var nz = Math.Clamp( MathF.Abs( ground.Normal.z ), 0f, 1f );
		var slopeRaw = MathF.Acos( nz ) * (180f / MathF.PI);

		var mu = world.x / 40f / SlopeNoiseMeters;
		var mv = world.y / 40f / SlopeNoiseMeters;
		var n1 = SampleSplatNoise( noise, mu, mv );
		var n2 = SampleSplatNoise( noise, (mu * 0.37f) + 0.31f, (mv * 0.37f) + 0.67f );
		var n3 = SampleSplatNoise( noise, (mu * 0.11f) + 0.73f, (mv * 0.11f) + 0.19f );

		var slopeWander = ((n1.G * 0.5f) + (n2.R * 0.5f) - 0.5f) * 2f * SlopeEdgeWanderDeg;
		var slopeDeg = slopeRaw + slopeWander + ((n3.G - 0.5f) * 2f * SlopeCloverPatchDeg);

		var rock = SlopeSmoothStep( SlopeCloverRockStartDeg, SlopeCloverRockFullDeg, slopeDeg );
		if ( rock >= SlopeGrassRockCutoff )
			return false;
		var dirt = SlopeSmoothStep( SlopeCloverDirtStartDeg, SlopeCloverDirtFullDeg, slopeDeg );
		var keep = (1f - (SlopeGrassDirtThin * dirt)) * (1f - rock);
		if ( keep >= 0.999f )
			return true;
		return SlopeGrassHash01( world.x, world.y ) < keep;
	}

	/// <summary>Deterministic 0..1 per spot (10 cm cells), so a tile regenerates the same clumps every time it streams in.</summary>
	static float SlopeGrassHash01( float wx, float wy )
	{
		unchecked
		{
			var x = (uint)(int)MathF.Floor( wx / 4f );
			var y = (uint)(int)MathF.Floor( wy / 4f );
			var h = (x * 374761393u) + (y * 668265263u) + 0x9E3779B9u;
			h = (h ^ (h >> 13)) * 1274126177u;
			h ^= h >> 16;
			return (h & 0xFFFFFF) / 16777216f;
		}
	}
}
