namespace Survival;

/// <summary>
/// In-game map only: the water off an Azure Coast beach turns a clear shallow blue that fades into the deep sea over
/// <see cref="ReachMeters"/> (Mark 2026-12-02: "make the water near there a bright blue color and the land that's azure
/// coast can be like white sandyness"). A chamfer distance from the raster's Azure Coast pixels, carried through water
/// pixels only so it never jumps a headland. Runs once per map bake.
/// </summary>
public static class TerrainMapLagoon
{
	public const float ReachMeters = 1100f;

	public static void Apply(
		int resolution,
		float metersPerPixel,
		bool[] insideWorld,
		bool[] isWater,
		TerrainPreviewBiomeId[] biomeMap,
		Color[] colors )
	{
		var count = resolution * resolution;
		if ( resolution < 3 || metersPerPixel <= 0f || insideWorld is null || isWater is null || biomeMap is null
			|| colors is null || colors.Length != count || isWater.Length != count || biomeMap.Length != count )
			return;

		var dist = new float[count];
		var any = false;
		for ( var i = 0; i < count; i++ )
		{
			var source = insideWorld[i] && !isWater[i] && biomeMap[i] == TerrainPreviewBiomeId.AzureCoast;
			dist[i] = source ? 0f : float.MaxValue;
			any |= source;
		}

		if ( !any )
			return;

		const float Diagonal = 1.41421356f;
		var res = resolution;

		// Forward pass: left, up-left, up, up-right.
		for ( var y = 0; y < res; y++ )
		{
			for ( var x = 0; x < res; x++ )
			{
				var i = (y * res) + x;
				if ( !isWater[i] || !insideWorld[i] )
					continue;
				var d = dist[i];
				if ( x > 0 ) d = Math.Min( d, dist[i - 1] + 1f );
				if ( y > 0 )
				{
					d = Math.Min( d, dist[i - res] + 1f );
					if ( x > 0 ) d = Math.Min( d, dist[i - res - 1] + Diagonal );
					if ( x < res - 1 ) d = Math.Min( d, dist[i - res + 1] + Diagonal );
				}
				dist[i] = d;
			}
		}

		// Backward pass: right, down-right, down, down-left.
		for ( var y = res - 1; y >= 0; y-- )
		{
			for ( var x = res - 1; x >= 0; x-- )
			{
				var i = (y * res) + x;
				if ( !isWater[i] || !insideWorld[i] )
					continue;
				var d = dist[i];
				if ( x < res - 1 ) d = Math.Min( d, dist[i + 1] + 1f );
				if ( y < res - 1 )
				{
					d = Math.Min( d, dist[i + res] + 1f );
					if ( x < res - 1 ) d = Math.Min( d, dist[i + res + 1] + Diagonal );
					if ( x > 0 ) d = Math.Min( d, dist[i + res - 1] + Diagonal );
				}
				dist[i] = d;
			}
		}

		var reachPixels = ReachMeters / metersPerPixel;
		var lagoon = TerrainPreviewBiomeColors.GameLagoon;
		for ( var i = 0; i < count; i++ )
		{
			if ( !isWater[i] || !insideWorld[i] || dist[i] >= reachPixels )
				continue;
			var t = Math.Clamp( dist[i] / reachPixels, 0f, 1f );
			var weight = 1f - (t * t * (3f - (2f * t)));
			colors[i] = Color.Lerp( colors[i], lagoon, weight );
		}
	}
}
