using Sandbox;
using Sandbox.Clutter;

namespace Survival;

/// <summary>
/// Clutter scatterer for grass clumps, tuned in project meters (40 u/m) instead of the
/// engine's <see cref="SimpleScatterer"/> units. Jittered grid → one ground trace per cell →
/// random yaw and scale. Runs once per patch / tile, never per frame.
/// </summary>
[Title( "Grass Scatterer" )]
public sealed class GrassScatterer : Scatterer
{
	[Property, Title( "Clumps Per m²" ), Range( 0.1f, 12f ), Step( 0.1f )]
	public float ClumpsPerSquareMeter { get; set; } = 3f;

	[Property, Title( "Scale Min" ), Range( 0.25f, 3f ), Step( 0.05f )]
	public float ScaleMin { get; set; } = 0.8f;

	[Property, Title( "Scale Max" ), Range( 0.25f, 3f ), Step( 0.05f )]
	public float ScaleMax { get; set; } = 1.25f;

	[Property, Title( "Jitter (0–1)" ), Range( 0f, 1f ), Step( 0.05f ), Description( "How far a clump may leave its grid cell centre. 0 = visible grid, 1 = fully random." )]
	public float Jitter01 { get; set; } = 0.9f;

	[Property, Title( "Max Slope (degrees)" ), Range( 0f, 90f ), Step( 1f ), Description( "Ground steeper than this gets no grass." )]
	public float MaxSlopeDegrees { get; set; } = 50f;

	[Property, Title( "Ground Tag" ), Description( "Only colliders carrying this tag count as ground. Empty = anything solid. Ignored when a height field is set." )]
	public string GroundTag { get; set; } = "";

	/// <summary>
	/// Runtime-only: hashed with each clump's world cell for its jitter, yaw, model and scale. Every clump is a pure function
	/// of (seed, cell), so a tile that regenerates after a stroke changes only the cells the stroke changed (Mark 2026-11-30:
	/// "it only removes the grass that is inside the circle"). One running random sequence per tile shifted every clump after
	/// the first one a stroke removed.
	/// </summary>
	public int Seed { get; set; }

	Func<Vector3, bool> _worldFilter;
	Func<float, float, (float Z, Vector3 Normal)?> _heightField;

	/// <summary>Runtime-only: skip probes this returns false for (the terrain's biome mask). Not serialized.</summary>
	public void SetWorldFilter( Func<Vector3, bool> filter ) => _worldFilter = filter;

	/// <summary>
	/// Runtime-only: ground from a height grid (world xy → ground z + normal) instead of a physics trace — the
	/// streamed terrain plants on its own mesh heights, so no collider is needed and nothing else can be hit.
	/// </summary>
	public void SetHeightField( Func<float, float, (float Z, Vector3 Normal)?> field ) => _heightField = field;

	static bool _loggedFirstGenerate;

	protected override List<ClutterInstance> Generate( BBox bounds, ClutterDefinition clutter, Scene scene )
	{
		var result = new List<ClutterInstance>();
		if ( clutter is null || clutter.IsEmpty )
			return result;

		int probes = 0, filtered = 0, misses = 0, steep = 0;
		string error = null;

		var density = Math.Max( 0.01f, ClumpsPerSquareMeter );
		var wantedSpacing = TerrainWorldUnits.MetersToEngine( 1f / MathF.Sqrt( density ) );
		// Round UP and stretch the grid to the bounds: the engine hands this method one 512-unit tile at a
		// time, and flooring left an unplanted strip at the end of every tile — a visible grid of bare lines.
		var cellsX = Math.Max( 1, (int)MathF.Ceiling( bounds.Size.x / wantedSpacing ) );
		var cellsY = Math.Max( 1, (int)MathF.Ceiling( bounds.Size.y / wantedSpacing ) );
		var spacingX = bounds.Size.x / cellsX;
		var spacingY = bounds.Size.y / cellsY;
		var jitterX = Math.Clamp( Jitter01, 0f, 1f ) * spacingX * 0.5f;
		var jitterY = Math.Clamp( Jitter01, 0f, 1f ) * spacingY * 0.5f;
		var minNormalZ = MathF.Cos( Math.Clamp( MaxSlopeDegrees, 0f, 90f ).DegreeToRadian() );
		var scaleMin = Math.Min( ScaleMin, ScaleMax );
		var scaleMax = Math.Max( ScaleMin, ScaleMax );

		// The tiles sit on a world grid of their own size, so the cells do too: (tile corner / spacing) + index is the cell's world index
		var cellX0 = (int)MathF.Round( bounds.Mins.x / spacingX );
		var cellY0 = (int)MathF.Round( bounds.Mins.y / spacingY );

		for ( var iy = 0; iy < cellsY; iy++ )
		{
			for ( var ix = 0; ix < cellsX; ix++ )
			{
				var cx = cellX0 + ix;
				var cy = cellY0 + iy;
				var x = bounds.Mins.x + ((ix + 0.5f) * spacingX) + (((CellRandom( cx, cy, 0 ) * 2f) - 1f) * jitterX);
				var y = bounds.Mins.y + ((iy + 0.5f) * spacingY) + (((CellRandom( cx, cy, 1 ) * 2f) - 1f) * jitterY);
				var probe = new Vector3( x, y, bounds.Maxs.z );
				probes++;
				if ( _worldFilter is not null && !_worldFilter( probe ) )
				{
					filtered++;
					continue;
				}

				Vector3 groundPos;
				Vector3 groundNormal;
				if ( _heightField is not null )
				{
					var ground = _heightField( x, y );
					if ( ground is null )
					{
						misses++;
						continue;
					}
					groundPos = new Vector3( x, y, ground.Value.Z );
					groundNormal = ground.Value.Normal;
				}
				else
				{
					SceneTraceResult trace;
					try
					{
						trace = string.IsNullOrEmpty( GroundTag )
							? TraceGround( scene, probe, bounds )
							: scene.Trace.Ray( probe, probe.WithZ( bounds.Mins.z ) ).WithTag( GroundTag ).Run();
					}
					catch ( Exception e )
					{
						error ??= e.GetType().Name + ": " + e.Message;
						break;
					}

					if ( !trace.Hit )
					{
						misses++;
						continue;
					}
					groundPos = trace.EndPosition;
					groundNormal = trace.Normal;
				}

				if ( groundNormal.z < minNormalZ )
				{
					steep++;
					continue;
				}

				var yaw = CellRandom( cx, cy, 2 ) * 360f;
				// The instance is tilted onto the ground normal only to carry that normal to grass_blade.shader, which
				// stands the blades back up and lights them with it — the same normal the terrain under them is lit with
				// (Mark 2026-10-21: the grass must take the terrain's lighting so it does not stand out).
				var rotation = GetAlignedRotation( groundNormal, yaw );

				// Uniform pick from the cell hash — every clump model gets an equal share.
				var pick = Math.Min( clutter.Entries.Count - 1, (int)(CellRandom( cx, cy, 3 ) * clutter.Entries.Count) );
				var entry = clutter.Entries[pick];
				if ( entry is null || !entry.HasAsset )
					continue;

				result.Add( new ClutterInstance
				{
					Transform = new Transform( groundPos, rotation, scaleMin + ((scaleMax - scaleMin) * CellRandom( cx, cy, 4 )) ),
					Entry = entry,
				} );
			}
		}

		if ( !_loggedFirstGenerate )
		{
			_loggedFirstGenerate = true;
			Log.Info( $"[GrassScatterer] first generate: bounds {bounds.Mins} … {bounds.Maxs}, {cellsX}×{cellsY} cells, {probes} probes, {filtered} filtered, {misses} missed, {steep} too steep, {result.Count} clumps, {(_heightField is null ? "traced" : "height field")}, main thread {ThreadSafe.IsMainThread}{(error is null ? "" : ", ERROR " + error)}" );
		}

		return result;
	}

	/// <summary>A uniform 0..1 from (seed, world cell, channel): integer hash, no state.</summary>
	float CellRandom( int cx, int cy, int channel )
	{
		unchecked
		{
			var h = (uint)Seed * 0x9E3779B1u;
			h ^= (uint)cx * 0x85EBCA77u;
			h = (h << 13) | (h >> 19);
			h ^= (uint)cy * 0xC2B2AE3Du;
			h = (h << 17) | (h >> 15);
			h ^= (uint)channel * 0x27D4EB2Fu;
			h ^= h >> 16;
			h *= 0x7FEB352Du;
			h ^= h >> 15;
			h *= 0x846CA68Bu;
			h ^= h >> 16;
			return (h >> 8) * (1f / 16777216f);
		}
	}
}
