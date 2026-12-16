using Sandbox;
using Sandbox.Clutter;

namespace Survival;

/// <summary>
/// Clutter scatterer for tiny decorative ground cover (Mark 2026-12-16: "more variations of tiny plants that arent actually
/// harvestable. Some can spawn in patches, others just alone"). Each <see cref="Kind"/> rolls once per world cell of its
/// own size; a cell that passes plants a patch (several members spread over a disc) or a lone plant (one member at the
/// centre). Every plant is a pure function of (seed, kind, world cell, member), and a tile keeps only the members that
/// fall inside it (half-open bounds), so a patch that crosses a tile edge is planted whole across both tiles and a tile
/// that regenerates after a dig stroke changes only what the stroke changed. Decoration only: no physics, nothing to hit.
/// </summary>
[Title( "Ground Cover Scatterer" )]
public sealed class GroundCoverScatterer : Scatterer
{
	/// <summary>One plant kind: which clutter entries are its variants and how it spreads.</summary>
	public sealed class Kind
	{
		public string Name { get; set; } = "";
		/// <summary>Its variants are <see cref="ClutterDefinition.Entries"/>[FirstEntry .. FirstEntry + EntryCount).</summary>
		public int FirstEntry { get; set; }
		public int EntryCount { get; set; }
		/// <summary>World grid the kind rolls on (one patch or lone plant at most per cell).</summary>
		public float CellMeters { get; set; } = 8f;
		public float Chance01 { get; set; } = 0.3f;
		/// <summary>1 / 1 = a lone plant at the cell's point; more = a patch.</summary>
		public int MembersMin { get; set; } = 1;
		public int MembersMax { get; set; } = 1;
		/// <summary>Radius of a patch's disc (members spread evenly over it).</summary>
		public float RadiusMinMeters { get; set; }
		public float RadiusMaxMeters { get; set; }
		public float ScaleMin { get; set; } = 0.9f;
		public float ScaleMax { get; set; } = 1.1f;
		/// <summary>Mixed into the seed so two kinds never share cells.</summary>
		public int Salt { get; set; }
	}

	/// <summary>Runtime-only: the kinds, set by the terrain before the definition is handed to the clutter component.</summary>
	public List<Kind> Kinds { get; set; } = new();

	/// <summary>Runtime-only: the world seed (hashed with kind, cell and member).</summary>
	public int Seed { get; set; }

	/// <summary>Chance multiplier on every kind (the terrain's Ground Cover — Density).</summary>
	public float DensityScale { get; set; } = 1f;

	public float MaxSlopeDegrees { get; set; } = 35f;

	/// <summary>Share of the ground's tilt a plant takes (0 = upright, 1 = square to the slope): the leaves follow the ground a little, the stems stay near upright.</summary>
	public float GroundTilt01 { get; set; } = 0.5f;

	Func<Vector3, bool> _worldFilter;
	Func<float, float, (float Z, Vector3 Normal)?> _heightField;

	public void SetWorldFilter( Func<Vector3, bool> filter ) => _worldFilter = filter;

	public void SetHeightField( Func<float, float, (float Z, Vector3 Normal)?> field ) => _heightField = field;

	static bool _loggedFirstGenerate;

	protected override List<ClutterInstance> Generate( BBox bounds, ClutterDefinition clutter, Scene scene )
	{
		var result = new List<ClutterInstance>();
		if ( clutter is null || clutter.IsEmpty || Kinds is null || Kinds.Count == 0 || _heightField is null )
			return result;

		var minNormalZ = MathF.Cos( Math.Clamp( MaxSlopeDegrees, 0f, 90f ).DegreeToRadian() );
		var tilt = Math.Clamp( GroundTilt01, 0f, 1f );
		int cells = 0, patches = 0, rejected = 0;

		for ( var k = 0; k < Kinds.Count; k++ )
		{
			var kind = Kinds[k];
			if ( kind is null || kind.EntryCount <= 0 || kind.FirstEntry < 0 || kind.FirstEntry + kind.EntryCount > clutter.Entries.Count )
				continue;
			var chance = Math.Clamp( kind.Chance01 * Math.Max( 0f, DensityScale ), 0f, 1f );
			if ( chance <= 0f )
				continue;

			var cell = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, kind.CellMeters ) );
			var radiusMin = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, Math.Min( kind.RadiusMinMeters, kind.RadiusMaxMeters ) ) );
			var radiusMax = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, Math.Max( kind.RadiusMinMeters, kind.RadiusMaxMeters ) ) );
			var membersMin = Math.Max( 1, Math.Min( kind.MembersMin, kind.MembersMax ) );
			var membersMax = Math.Max( membersMin, Math.Max( kind.MembersMin, kind.MembersMax ) );
			var scaleMin = Math.Min( kind.ScaleMin, kind.ScaleMax );
			var scaleMax = Math.Max( kind.ScaleMin, kind.ScaleMax );
			var salt = kind.Salt;

			// every cell whose patch can reach into this tile (centre jittered inside the cell, members out to the radius)
			var cx0 = (int)MathF.Floor( (bounds.Mins.x - radiusMax) / cell );
			var cx1 = (int)MathF.Floor( (bounds.Maxs.x + radiusMax) / cell );
			var cy0 = (int)MathF.Floor( (bounds.Mins.y - radiusMax) / cell );
			var cy1 = (int)MathF.Floor( (bounds.Maxs.y + radiusMax) / cell );

			for ( var cy = cy0; cy <= cy1; cy++ )
			{
				for ( var cx = cx0; cx <= cx1; cx++ )
				{
					cells++;
					if ( CellRandom( salt, cx, cy, 0 ) >= chance )
						continue;
					patches++;
					var centreX = (cx + 0.1f + (0.8f * CellRandom( salt, cx, cy, 1 ))) * cell;
					var centreY = (cy + 0.1f + (0.8f * CellRandom( salt, cx, cy, 2 ))) * cell;
					var count = membersMin + Math.Min( membersMax - membersMin, (int)(CellRandom( salt, cx, cy, 3 ) * (membersMax - membersMin + 1)) );
					var radius = radiusMin + ((radiusMax - radiusMin) * CellRandom( salt, cx, cy, 4 ));
					// one variant leads the patch, the others mix in (a patch reads as one clump of one plant)
					var lead = Math.Min( kind.EntryCount - 1, (int)(CellRandom( salt, cx, cy, 5 ) * kind.EntryCount) );

					for ( var m = 0; m < count; m++ )
					{
						var ch = 8 + (m * 8);
						float x, y;
						if ( count == 1 )
						{
							x = centreX;
							y = centreY;
						}
						else
						{
							var a = CellRandom( salt, cx, cy, ch ) * MathF.PI * 2f;
							var d = radius * MathF.Sqrt( CellRandom( salt, cx, cy, ch + 1 ) );
							x = centreX + (MathF.Cos( a ) * d);
							y = centreY + (MathF.Sin( a ) * d);
						}

						// half-open: a member on a shared tile edge belongs to exactly one tile
						if ( x < bounds.Mins.x || x >= bounds.Maxs.x || y < bounds.Mins.y || y >= bounds.Maxs.y )
							continue;
						var ground = _heightField( x, y );
						if ( ground is null )
						{
							rejected++;
							continue;
						}
						var normal = ground.Value.Normal;
						if ( normal.z < minNormalZ )
						{
							rejected++;
							continue;
						}
						var pos = new Vector3( x, y, ground.Value.Z );
						if ( _worldFilter is not null && !_worldFilter( pos ) )
						{
							rejected++;
							continue;
						}

						var pick = CellRandom( salt, cx, cy, ch + 2 ) < 0.6f
							? lead
							: Math.Min( kind.EntryCount - 1, (int)(CellRandom( salt, cx, cy, ch + 3 ) * kind.EntryCount) );
						var entry = clutter.Entries[kind.FirstEntry + pick];
						if ( entry is null || !entry.HasAsset )
							continue;

						var yaw = CellRandom( salt, cx, cy, ch + 4 ) * 360f;
						var up = Vector3.Lerp( Vector3.Up, normal, tilt ).Normal;
						var scale = scaleMin + ((scaleMax - scaleMin) * CellRandom( salt, cx, cy, ch + 5 ));
						result.Add( new ClutterInstance
						{
							Transform = new Transform( pos, GetAlignedRotation( up, yaw ), scale ),
							Entry = entry,
						} );
					}
				}
			}
		}

		if ( !_loggedFirstGenerate )
		{
			_loggedFirstGenerate = true;
			Log.Info( $"[GroundCoverScatterer] first generate: bounds {bounds.Mins} … {bounds.Maxs}, {Kinds.Count} kinds, {cells} cells, {patches} patches / lone plants rolled, {rejected} spots rejected (no grass ground / too steep), {result.Count} plants" );
		}

		return result;
	}

	/// <summary>A uniform 0..1 from (seed, kind salt, world cell, channel): integer hash, no state.</summary>
	float CellRandom( int salt, int cx, int cy, int channel )
	{
		unchecked
		{
			var h = ((uint)Seed * 0x9E3779B1u) ^ ((uint)salt * 0x632BE5ABu);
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
