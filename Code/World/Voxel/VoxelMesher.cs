namespace Survival;

/// <summary>What the ground at a world xy (m) is made of, for the terrain splat: weights = Clover / Redwood / Amber shares + Mountain, splat = (sand, wet).</summary>
public delegate void VoxelSurfaceStyle( float xMeters, float yMeters, out Color weights, out Vector2 splat );

/// <summary>
/// Naive surface nets over one chunk of a <see cref="VoxelField"/> (no marching-cubes tables, smooth, watertight):
/// every cell whose eight corners straddle the surface gets one vertex at the mean of its edge crossings, and every
/// grid edge that crosses the surface becomes a quad between the four cells around it. A chunk meshes the ring of
/// cells one past its own on the low sides too, so the quads on its border find their vertices without asking the
/// neighbour; those border vertices are duplicated, never shared, and the result has no cracks. Pure data in, pure
/// data out — runs on a worker thread; the Mesh / Model are made on the main thread by <see cref="VoxelChunkSet"/>.
/// <para>
/// Vertex extras for materials/terrain/terrain_ground.vmat (pixel_lit F_TERRAIN_SPLAT): Colors = land shares (from the
/// <see cref="VoxelSurfaceStyle"/>, Clover when there is none) with A = mountain / rock, Extras = (sand, wet): the style's
/// beach / bed sand, a sand pocket, the dunes' topsoil; <see cref="MeshData.Dirt"/> = the dirt tile on dug ground (walls from
/// the original surface down, fresh digs, the hoe's bare / tilled paint). In the live world the underground decides what
/// a dug face is (<see cref="Underground"/>: the 2 m topsoil of dirt, then the layers' rock and pockets - a rock face carries
/// the stone tile as Dirt = 2); the prototype keeps the old depth rule (dirt, rock from ~4–8 m down).
/// </para>
/// <para>
/// Relief (<see cref="UndergroundReliefData"/>, Mark 2026-11-30: "bumps ... through modeling. look at flint in enshrouded"): a
/// dug-ground vertex is pushed in / out along its normal by noise (<see cref="ReliefOffset"/>), and every quad touching one is
/// faceted (about half split round a pushed centre into four triangles, the rest on a random diagonal) (<see cref="FacetReliefQuads"/>). Undug ground and the clip edge
/// never move.
/// </para>
/// <para>
/// <see cref="Clip"/>: a live-world column meshes only its own square. Its field carries a margin of cells past the square
/// (the same ground its neighbours hold), and every vertex of a cell outside the square is moved onto the square's edge —
/// along one axis by interpolating toward the cell inside, at a corner to the corner itself. Two neighbouring columns
/// hold identical samples in the shared margin, so both land the same edge vertices and the seam is watertight; quads
/// whose four cells all lie outside on the same side are dropped.
/// </para>
/// </summary>
public static class VoxelMesher
{
	public sealed class MeshData
	{
		public Vector3[] Positions;   // engine units, chunk-local
		public Vector3[] Normals;
		public Color[] Colors;        // splat weights, a = mountain / rock
		public Vector2[] Extras;      // x = sand, y = wet
		public float[] Tilled;        // the hoe's tilled coverage: TexCoord1.x, the splat's darkening channel (brown over sand / dirt)
		public float[] Dirt;          // the dirt tile's share 0..1, or 2 = the stone tile (dug rock): TexCoord1.y as -dirt (pixel_lit reads the tier there only when > 1.5)
		public float[] SkyDark;       // 1 − the share of sky light reaching the vertex (VoxelSkyLight): TEXCOORD4.x, pixel_lit scales the indirect light by 1 − it
		public int SkyVersion;        // the VoxelSkyLight version it was lit with
		public int[] Indices;
		public int VertexCount => Positions.Length;
	}

	/// <summary>The cells (field indices) a mesh may cover: [MinX, MaxX) × [MinY, MaxY). <see cref="None"/> = the whole field.</summary>
	public readonly record struct Clip( int MinX, int MinY, int MaxX, int MaxY )
	{
		public static readonly Clip None = new( int.MinValue, int.MinValue, int.MaxValue, int.MaxValue );
		public bool IsNone => MinX == int.MinValue;
	}

	static readonly int[,] EdgeCorners =
	{
		{ 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 },   // x edges
		{ 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 },   // y edges
		{ 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 },   // z edges
	};

	const byte OutXLo = 1, OutXHi = 2, OutYLo = 4, OutYHi = 8;

	/// <summary>
	/// Rock share (0..1) of the ground at a point - the ONE rule the mesher paints the rock tile with and the pickaxe's yield
	/// reads (Mark 2026-11-02: "when i destroy rock i should get stone"): the style's mountain weight or rock from 4–8 m under
	/// the original surface, washed out by the hoe's grass / soil paint, and cobblestone paint is rock outright. In the live
	/// world the depth part is replaced by the underground's layers and pockets (<see cref="Underground"/>, Mark 2026-11-18:
	/// "some rock scattered around"): callers pass 0 for the depth there.
	/// </summary>
	public static float RockShare( float styleRock, float underMeters, float grass, float soil, float cobble )
	{
		var rock = MathF.Max( styleRock, Math.Clamp( (underMeters - 4f) / 4f, 0f, 1f ) );
		return (rock * (1f - grass) * (1f - soil) * (1f - cobble)) + cobble;
	}

	/// <summary>
	/// Rock share of the ground at a world point (metres) in <paramref name="field"/>: <see cref="RockShare"/> on the field's
	/// paint, depth and style. In the topsoil band (<see cref="Underground.Topsoil"/>) the style's mountain weight does not
	/// count: under the Ivory Alps' surface is dirt too (Mark 2026-11-30: "for now just treat it like the other biomes").
	/// </summary>
	public static float RockAt( VoxelField field, VoxelSurfaceStyle style, Vector3 pointMeters )
	{
		var sx = (pointMeters.x - field.OriginMeters.x) / field.CellMeters;
		var sy = (pointMeters.y - field.OriginMeters.y) / field.CellMeters;
		var ix = Math.Clamp( (int)MathF.Round( sx ), 0, field.SamplesX - 1 );
		var iy = Math.Clamp( (int)MathF.Round( sy ), 0, field.SamplesY - 1 );
		var under = field.GroundZ( ix, iy ) - pointMeters.z;
		var weights = new Color( 1f, 0f, 0f, 0f );
		style?.Invoke( pointMeters.x, pointMeters.y, out weights, out _ );
		field.PaintAt( sx, sy, out var bare, out var grass, out var tilled, out var cobble );
		var ground = field.UndergroundAt( pointMeters );
		var cliffRock = CliffRock( field, sx, sy, pointMeters.z );
		var styleRock = ground.Look == UndergroundLook.Dirt ? cliffRock : MathF.Max( weights.a, cliffRock );
		// With an underground the "rock from 4–8 m down" depth rule is off: rock is where the layers and pockets put it
		var rock = RockShare( styleRock, field.UndergroundSeed is null ? under : 0f, grass, MathF.Max( bare, tilled ), cobble );
		// Under the ground: a stone pocket or a rock layer is rock, a sand or ore pocket is not (the same rule the mesher paints)
		return ground.Look switch
		{
			UndergroundLook.Rock => MathF.Max( rock, UndergroundBlend( under ) ),
			UndergroundLook.Sand or UndergroundLook.Ore => rock * (1f - UndergroundBlend( under )),
			_ => rock,
		};
	}

	/// <summary>How much the underground's look counts at a depth under the surface: nothing on the surface itself (the top metre is the biome's ground and the hoe's paint), all of it from 1.5 m down.</summary>
	static float UndergroundBlend( float underMeters ) => Math.Clamp( (underMeters - 0.75f) / 0.75f, 0f, 1f );

	/// <summary>Rock share from a generated cliff's body (<see cref="VoxelField.RockFloorZ"/>): 1 half a metre under its floor.</summary>
	static float CliffRock( VoxelField field, float sx, float sy, float zMeters )
	{
		var floor = field.RockFloorZ( sx, sy );
		return float.IsNegativeInfinity( floor ) ? 0f : Math.Clamp( (floor - zMeters) / 0.5f, 0f, 1f );
	}

	public static MeshData Build( VoxelField field, int cx, int cy, int cz, VoxelSurfaceStyle style = null, Clip clip = default )
	{
		if ( clip == default )
			clip = Clip.None;
		const int n = VoxelField.ChunkCells;
		const int span = n + 1;   // cells -1 .. n-1
		var cell = field.CellMeters;
		var chunkOrigin = field.OriginMeters + (new Vector3( cx, cy, cz ) * field.ChunkMeters);
		var gx0 = cx * n;
		var gy0 = cy * n;
		var gz0 = cz * n;
		var cellsX = field.CellsX;
		var cellsY = field.CellsY;
		var cellsZ = field.CellsZ;

		var vmap = new int[span * span * span];
		Array.Fill( vmap, -1 );
		var outside = new byte[span * span * span];
		var raw = new List<Vector3>();      // sample units, before clipping
		var normals = new List<Vector3>();
		var colors = new List<Color>();
		var extras = new List<Vector2>();
		var tilledOut = new List<float>();
		var dirtOut = new List<float>();
		var reliefOut = new List<float>();   // how far this vertex may move in / out (m): dug ground only (Relief)
		var facetOut = new List<float>();    // how faceted its faces shade (0 = the field's smooth normal)
		var relief = Underground.Relief;
		var corner = new float[8];
		var cornerPos = new Vector3[8];

		for ( var k = -1; k < n; k++ )
		{
			var gz = gz0 + k;
			if ( gz < 0 || gz >= cellsZ )
				continue;
			for ( var j = -1; j < n; j++ )
			{
				var gy = gy0 + j;
				if ( gy < 0 || gy >= cellsY )
					continue;
				for ( var i = -1; i < n; i++ )
				{
					var gxi = gx0 + i;
					if ( gxi < 0 || gxi >= cellsX )
						continue;
					var solid = 0;
					for ( var c = 0; c < 8; c++ )
					{
						var dx = c & 1;
						var dy = (c >> 1) & 1;
						var dz = (c >> 2) & 1;
						corner[c] = field.Get( gxi + dx, gy + dy, gz + dz );
						cornerPos[c] = new Vector3( gxi + dx, gy + dy, gz + dz );
						if ( corner[c] > 0f )
							solid++;
					}
					if ( solid == 0 || solid == 8 )
						continue;
					var sum = Vector3.Zero;
					var count = 0;
					for ( var e = 0; e < 12; e++ )
					{
						var a = EdgeCorners[e, 0];
						var b = EdgeCorners[e, 1];
						var fa = corner[a];
						var fb = corner[b];
						if ( (fa > 0f) == (fb > 0f) )
							continue;
						var t = fa / (fa - fb);
						sum += cornerPos[a] + ((cornerPos[b] - cornerPos[a]) * t);
						count++;
					}
					var p = sum / Math.Max( count, 1 );   // in sample units
					var normal = -field.GradientAt( p ).Normal;
					var worldMeters = field.OriginMeters + (p * cell);
					var under = field.GroundZAt( p.x, p.y ) - worldMeters.z;
					// Dug ground (Mark 2026-11-30: "a dirt material ... the brownish layer just under the surface"): the dirt tile on a
					// wall from the original surface down, full half a metre under it (the depth is against the bilinear original
					// surface, so undug ground stays clean; over the old 1.5 m ramp a pit's top half metre showed the slope rock tile)
					var soil = Math.Clamp( (under - 0.1f) / 0.4f, 0f, 1f );
					// Ground a stroke moved (VoxelField exposure): fresh = bare dirt all over (Mark 2026-11-30: "when we dig into the
					// ground with the pickaxe i dont want to see grass underneath it"); regrown = the biome's ground again on faces
					// that look up (grass grew back on it), the depth rule on the walls
					field.ExposureAtSample( p.x, p.y, out var freshDug, out var regrownDug );
					soil = MathF.Max( soil * (1f - (regrownDug * Math.Clamp( (normal.z - 0.5f) / 0.3f, 0f, 1f ))), freshDug );
					var weights = new Color( 1f, 0f, 0f, 0f );
					var splat = Vector2.Zero;
					style?.Invoke( worldMeters.x, worldMeters.y, out weights, out splat );
					// The hoe's paint blends over the seed style and the depth rule by its coverage at this vertex (bilinear between
					// columns, so a circle's rim reads round): grass = the biome ground, clean; bare = dirt
					field.PaintAt( p.x, p.y, out var bare, out var grass, out var tilled, out var cobble );
					var cover = MathF.Max( bare, tilled );   // dirt of either kind; tilled is the same dirt darkened to earth brown
					var tilledPaint = tilled;
					// A generated cliff's body is rock: no dirt on a cut into it (the steep cut shows the cliff tile by its slope, a
					// flat floor the ground's own tile — the mountain tile read as snow there), and the pickaxe gets stone (RockAt)
					var cliffRock = CliffRock( field, p.x, p.y, worldMeters.z );
					var keep = (1f - grass) * (1f - cover);
					var sandHere = splat.x * (1f - cliffRock) * keep * (1f - cobble);
					var dirtHere = ((soil * (1f - cliffRock) * keep) + cover) * (1f - cobble);
					// Amber Dunes: their topsoil is sand, not dirt (the one land biome Mark did not name)
					var dune = Underground.DuneShare( weights );
					sandHere = MathF.Max( sandHere, dirtHere * dune );
					dirtHere *= 1f - dune;
					// (with an underground the depth rule is off - Underground.Sample below says where the rock is)
					var rockHere = RockShare( weights.a, field.UndergroundSeed is null ? under : 0f, grass, cover, cobble );   // cobblestone = the rock tile
					// The underground (Underground.Sample) under the topsoil: a rock layer or pocket shows on the dug face - stone as
					// the rock tile, sand as the sand tile, scrap ore as the sand tile darkened to rust-brown (the tilled channel)
					var ore = 0f;
					var stone = 0f;   // a rock layer or stone pocket: the stone tile (the dirt channel's 2), not the mountain scree
					if ( under > 0.75f && field.UndergroundSeed is not null )
					{
						var blend = UndergroundBlend( under ) * (1f - cobble);
						switch ( field.UndergroundAt( worldMeters ).Look )
						{
							case UndergroundLook.Rock:
								rockHere = MathF.Max( rockHere, blend );
								sandHere *= 1f - blend;
								dirtHere *= 1f - blend;
								stone = blend;
								break;
							case UndergroundLook.Sand:
								sandHere = MathF.Max( sandHere, blend );
								dirtHere *= 1f - blend;
								rockHere *= 1f - blend;
								break;
							case UndergroundLook.Ore:
								sandHere = MathF.Max( sandHere, blend );
								dirtHere *= 1f - blend;
								rockHere *= 1f - blend;
								ore = blend;
								break;
						}
					}
					tilled = MathF.Max( tilled, ore );
					// Modelled bumps on dug ground only (Relief): how deep under the original surface, a fresh dig, a cliff's body. The
					// undug surface, cobblestone and tilled beds stay as they are (the column swap stays invisible, a farm plot flat)
					var dug = MathF.Max( MathF.Max( Math.Clamp( (under - 0.1f) / 0.4f, 0f, 1f ), freshDug ), cliffRock )
						* (1f - cobble) * (1f - tilledPaint);
					var rockish = MathF.Min( MathF.Max( rockHere, ore ), 1f );
					var reliefHere = dug * MathF.Max( MathF.Max( rockish * relief.RockMeters, dirtHere * relief.DirtMeters ), sandHere * relief.SandMeters );
					var facetHere = dug * Math.Clamp( rockish + (dirtHere * 0.85f) + (sandHere * 0.5f), 0f, 1f );
					var li = (((k + 1) * span) + (j + 1)) * span + (i + 1);
					vmap[li] = raw.Count;
					outside[li] = (byte)((gxi < clip.MinX ? OutXLo : 0) | (gxi >= clip.MaxX ? OutXHi : 0) | (gy < clip.MinY ? OutYLo : 0) | (gy >= clip.MaxY ? OutYHi : 0));
					raw.Add( p );
					normals.Add( normal );
					colors.Add( new Color( weights.r, weights.g, weights.b, rockHere ) );
					extras.Add( new Vector2( sandHere, splat.y ) );
					tilledOut.Add( tilled );
					// The dirt channel carries the stone too, past the dirt's 0..1 (pixel_lit: stone = saturate( dirt - 1 )): one vertex
					// is one or the other, and a triangle from a dirt vertex to a stone one blends dirt into stone
					dirtOut.Add( stone >= 0.5f ? 2f : dirtHere );
					reliefOut.Add( reliefHere );
					facetOut.Add( facetHere );
				}
			}
		}

		// Clip: vertices of cells outside the square move onto its edge (see the class summary)
		var positions = new Vector3[raw.Count];
		for ( var k = -1; k < n; k++ )
		{
			for ( var j = -1; j < n; j++ )
			{
				for ( var i = -1; i < n; i++ )
				{
					var li = (((k + 1) * span) + (j + 1)) * span + (i + 1);
					var v = vmap[li];
					if ( v < 0 )
						continue;
					var p = raw[v];
					var o = outside[li];
					if ( o != 0 )
					{
						var planeX = (o & OutXLo) != 0 ? clip.MinX : (o & OutXHi) != 0 ? clip.MaxX : int.MinValue;
						var planeY = (o & OutYLo) != 0 ? clip.MinY : (o & OutYHi) != 0 ? clip.MaxY : int.MinValue;
						if ( planeX != int.MinValue && planeY != int.MinValue )
							p = new Vector3( planeX, planeY, p.z );
						else if ( planeX != int.MinValue )
							p = ClipToward( p, planeX, 0, vmap, outside, raw, span, i + ((o & OutXLo) != 0 ? 1 : -1), j, k );
						else
							p = ClipToward( p, planeY, 1, vmap, outside, raw, span, i, j + ((o & OutYLo) != 0 ? 1 : -1), k );
						reliefOut[v] = 0f;   // the clip edge never moves: both columns (or the heightfield's border) land the same line
						facetOut[v] = 0f;
					}
					var worldMeters = field.OriginMeters + (p * cell);
					if ( reliefOut[v] > 0f )
						worldMeters += ReliefOffset( worldMeters, normals[v], reliefOut[v], relief, cell );
					positions[v] = (worldMeters - chunkOrigin) * TerrainWorldUnits.UnitsPerMeter;
				}
			}
		}

		var quads = new List<int>();   // four vertices per quad, in winding order
		if ( raw.Count > 0 )
		{
			for ( var k = 0; k < n; k++ )
			{
				var gz = gz0 + k;
				if ( gz >= field.SamplesZ )
					break;
				for ( var j = 0; j < n; j++ )
				{
					var gy = gy0 + j;
					if ( gy >= field.SamplesY )
						break;
					for ( var i = 0; i < n; i++ )
					{
						var gxi = gx0 + i;
						if ( gxi >= field.SamplesX )
							break;
						var f0 = field.Get( gxi, gy, gz );
						var s0 = f0 > 0f;
						// x edge: cells (i,j,k) (i,j,k-1) (i,j-1,k-1) (i,j-1,k) around it
						if ( gxi + 1 < field.SamplesX && (field.Get( gxi + 1, gy, gz ) > 0f) != s0 )
							Quad( vmap, outside, span, quads, s0, i, j, k, i, j, k - 1, i, j - 1, k - 1, i, j - 1, k );
						// y edge: cells (i,j,k) (i-1,j,k) (i-1,j,k-1) (i,j,k-1)
						if ( gy + 1 < field.SamplesY && (field.Get( gxi, gy + 1, gz ) > 0f) != s0 )
							Quad( vmap, outside, span, quads, s0, i, j, k, i - 1, j, k, i - 1, j, k - 1, i, j, k - 1 );
						// z edge: cells (i,j,k) (i,j-1,k) (i-1,j-1,k) (i-1,j,k)
						if ( gz + 1 < field.SamplesZ && (field.Get( gxi, gy, gz + 1 ) > 0f) != s0 )
							Quad( vmap, outside, span, quads, s0, i, j, k, i, j - 1, k, i - 1, j - 1, k, i - 1, j, k );
					}
				}
			}
		}

		var positionList = new List<Vector3>( positions );
		var indices = new List<int>( quads.Count * 3 / 2 );
		for ( var q = 0; q < quads.Count; q += 4 )
		{
			indices.Add( quads[q] ); indices.Add( quads[q + 1] ); indices.Add( quads[q + 2] );
			indices.Add( quads[q] ); indices.Add( quads[q + 2] ); indices.Add( quads[q + 3] );
		}
		AddClipSkirt( vmap, outside, positionList, normals, colors, extras, tilledOut, dirtOut, indices );
		FacetReliefQuads( field, chunkOrigin, quads, indices, positionList, normals, colors, extras, tilledOut, dirtOut, reliefOut, facetOut, relief );

		var skyVersion = field.SkyLight.Prepare();
		var skyDark = new float[positionList.Count];
		for ( var v = 0; v < skyDark.Length; v++ )
			skyDark[v] = SkyDarkAt( field, chunkOrigin + (positionList[v] / TerrainWorldUnits.UnitsPerMeter) );

		return new MeshData
		{
			SkyDark = skyDark,
			SkyVersion = skyVersion,
			Positions = positionList.ToArray(),
			Normals = normals.ToArray(),
			Colors = colors.ToArray(),
			Extras = extras.ToArray(),
			Tilled = tilledOut.ToArray(),
			Dirt = dirtOut.ToArray(),
			Indices = indices.ToArray(),
		};
	}

	/// <summary>
	/// 1 − the sky light share at a mesh point (metres, world): the cheapest light path (<see cref="VoxelSkyLight"/>) over the air
	/// corners of the cell it lies in, or of the cells round it when the relief pushed it into solid cells. A pure function of
	/// the point, so a vertex on a chunk border gets the same value from both chunks.
	/// </summary>
	static float SkyDarkAt( VoxelField field, Vector3 worldMeters )
	{
		var p = (worldMeters - field.OriginMeters) / field.CellMeters;
		var x0 = (int)MathF.Floor( p.x );
		var y0 = (int)MathF.Floor( p.y );
		var z0 = (int)MathF.Floor( p.z );
		var sky = field.SkyLight;
		for ( var ring = 0; ring <= 1; ring++ )
		{
			var best = float.PositiveInfinity;
			var anyAir = false;
			for ( var z = z0 - ring; z <= z0 + 1 + ring; z++ )
			{
				for ( var y = y0 - ring; y <= y0 + 1 + ring; y++ )
				{
					for ( var x = x0 - ring; x <= x0 + 1 + ring; x++ )
					{
						if ( x < 0 || y < 0 || z < 0 || x >= field.SamplesX || y >= field.SamplesY || z >= field.SamplesZ || field.Get( x, y, z ) > 0f )
							continue;
						anyAir = true;
						best = MathF.Min( best, sky.CostMetersAt( x, y, z ) );
						if ( best <= 0f )
							return 0f;
					}
				}
			}
			if ( anyAir )
				return 1f - VoxelSkyLight.Visibility( best );
		}
		return 0f;
	}

	/// <summary>
	/// The relief push of one dug-ground point (metres, world): along the field's normal by lumps of <see cref="UndergroundReliefData.LumpMeters"/>
	/// with a finer grain on top, sharpened toward plateaus so rock reads as chipped facets; a small slide along the
	/// surface breaks the 0.5 m grid's regular rows (varied face sizes). Faces that look up only dip, so whatever stands on
	/// a floor (a room's chest, the pawn) never floats over a hollow. A pure function of the point and its normal: every
	/// chunk holding a copy of a border vertex moves it the same way.
	/// </summary>
	static Vector3 ReliefOffset( Vector3 worldMeters, Vector3 normal, float amplitude, UndergroundReliefData relief, float cell )
	{
		var lump = relief.LumpMeters;
		var w = worldMeters;
		var s = (((Underground.ValueNoise( 7211, w.x / lump, w.y / lump, w.z / lump ) * 2f) - 1f) * 0.7f)
			+ (((Underground.ValueNoise( 7212, w.x / 0.6f, w.y / 0.6f, w.z / 0.6f ) * 2f) - 1f) * 0.4f);
		s = Math.Clamp( MathF.Sign( s ) * MathF.Pow( MathF.Abs( s ), 0.6f ), -1f, 1f );
		var up = Math.Clamp( (normal.z - 0.6f) / 0.3f, 0f, 1f );
		s += ((0.5f * (s - 1f)) - s) * up;   // floors: [-1, 0]
		var t1 = MathF.Abs( normal.z ) < 0.9f ? Vector3.Cross( normal, Vector3.Up ).Normal : Vector3.Cross( normal, Vector3.Forward ).Normal;
		var t2 = Vector3.Cross( normal, t1 );
		var slide = cell * 0.22f * Math.Clamp( amplitude / MathF.Max( relief.RockMeters, 0.01f ), 0f, 1f );
		var a = (Underground.ValueNoise( 7213, w.x / 0.37f, w.y / 0.37f, w.z / 0.37f ) * 2f) - 1f;
		var b = (Underground.ValueNoise( 7214, w.x / 0.37f, w.y / 0.37f, w.z / 0.37f ) * 2f) - 1f;
		return (normal * (amplitude * s)) + (t1 * (a * slide)) + (t2 * (b * slide));
	}

	/// <summary>
	/// Every quad with a moved corner is faceted: about half become four triangles round a centre vertex that takes its own
	/// relief push (finer detail than the 0.5 m cells), the rest split on a random diagonal, so the faces come in mixed sizes
	/// and never read as a grid. Each triangle gets its own vertices: normals lean
	/// from the field's smooth normal to the triangle's own plane by the corner's facet weight (rock fully, dirt mostly), so a
	/// lump catches the sun on one face and shadows the next - the Valheim recipe's faceted normals, in the mesh. A corner that
	/// does not move keeps weight 0 there, so a faceted quad meets the smooth ground beside it without a shading seam.
	/// <see cref="AddClipSkirt"/> runs first, on the shared vertices (the clip edge never moves). Quads with no moved corner keep
	/// their shared triangles.
	/// </summary>
	static void FacetReliefQuads( VoxelField field, Vector3 chunkOrigin, List<int> quads, List<int> indices, List<Vector3> positions,
		List<Vector3> normals, List<Color> colors, List<Vector2> extras, List<float> tilled, List<float> dirt, List<float> reliefs,
		List<float> facets, UndergroundReliefData relief )
	{
		var any = false;
		foreach ( var r in reliefs )
		{
			if ( r > 0f )
			{
				any = true;
				break;
			}
		}
		if ( !any )
			return;
		// The skirt's triangles (appended after the quads' two each) stay; the quads are emitted again below
		var quadIndexCount = quads.Count * 3 / 2;
		var skirt = indices.GetRange( quadIndexCount, indices.Count - quadIndexCount );
		indices.Clear();
		var corner = new int[4];
		for ( var q = 0; q < quads.Count; q += 4 )
		{
			var moved = 0f;
			for ( var c = 0; c < 4; c++ )
			{
				corner[c] = quads[q + c];
				moved = MathF.Max( moved, reliefs[corner[c]] );
			}
			if ( moved <= 0f )
			{
				indices.Add( corner[0] ); indices.Add( corner[1] ); indices.Add( corner[2] );
				indices.Add( corner[0] ); indices.Add( corner[2] ); indices.Add( corner[3] );
				continue;
			}
			// The centre: the corners' mean, pushed by its own relief (the corners' mean amplitude and normal)
			var centre = Vector3.Zero;
			var normal = Vector3.Zero;
			var amp = 0f;
			var facet = 0f;
			for ( var c = 0; c < 4; c++ )
			{
				centre += positions[corner[c]];
				normal += normals[corner[c]];
				amp += reliefs[corner[c]];
				facet += facets[corner[c]];
			}
			centre /= 4f;
			normal = normal.Normal;
			amp /= 4f;
			facet /= 4f;
			var centreMeters = chunkOrigin + (centre / TerrainWorldUnits.UnitsPerMeter);
			// Not every quad gets a centre: about half split on one diagonal or the other instead, so the faces come in mixed
			// sizes and the fans never line up into a quilted grid of little pyramids (seen on a steep pit wall, 2026-11-30)
			var pick = Underground.ValueNoise( 7215, centreMeters.x * 3.1f, centreMeters.y * 3.1f, centreMeters.z * 3.1f );
			if ( pick < 0.45f )
			{
				var d = pick < 0.225f ? 0 : 1;
				FacetTriangle( positions, normals, colors, extras, tilled, dirt, facets, indices, normal, corner[d], corner[d + 1], corner[d + 2] );
				FacetTriangle( positions, normals, colors, extras, tilled, dirt, facets, indices, normal, corner[d], corner[d + 2], corner[(d + 3) % 4] );
				continue;
			}
			centre += ReliefOffset( centreMeters, normal, amp, relief, field.CellMeters ) * TerrainWorldUnits.UnitsPerMeter;
			var centreColor = Mean( colors, corner );
			var centreExtras = MeanExtras( extras, corner );
			var centreTilled = Mean( tilled, corner );
			var centreDirt = Mean( dirt, corner );
			for ( var c = 0; c < 4; c++ )
			{
				var a = corner[c];
				var b = corner[(c + 1) % 4];
				var face = Vector3.Cross( positions[b] - positions[a], centre - positions[a] ).Normal;
				if ( Vector3.Dot( face, normal ) < 0f )
					face = -face;
				var first = positions.Count;
				AddFacetVertex( positions, normals, colors, extras, tilled, dirt, positions[a], normals[a], face, facets[a], colors[a], extras[a], tilled[a], dirt[a] );
				AddFacetVertex( positions, normals, colors, extras, tilled, dirt, positions[b], normals[b], face, facets[b], colors[b], extras[b], tilled[b], dirt[b] );
				AddFacetVertex( positions, normals, colors, extras, tilled, dirt, centre, normal, face, facet, centreColor, centreExtras, centreTilled, centreDirt );
				indices.Add( first ); indices.Add( first + 1 ); indices.Add( first + 2 );
			}
		}
		indices.AddRange( skirt );
	}

	/// <summary>One faceted triangle over three shared vertices (their own copies, normals leaning to the triangle's plane).</summary>
	static void FacetTriangle( List<Vector3> positions, List<Vector3> normals, List<Color> colors, List<Vector2> extras, List<float> tilled,
		List<float> dirt, List<float> facets, List<int> indices, Vector3 outward, int a, int b, int c )
	{
		var face = Vector3.Cross( positions[b] - positions[a], positions[c] - positions[a] ).Normal;
		if ( Vector3.Dot( face, outward ) < 0f )
			face = -face;
		var first = positions.Count;
		foreach ( var v in new[] { a, b, c } )
			AddFacetVertex( positions, normals, colors, extras, tilled, dirt, positions[v], normals[v], face, facets[v], colors[v], extras[v], tilled[v], dirt[v] );
		indices.Add( first ); indices.Add( first + 1 ); indices.Add( first + 2 );
	}

	static void AddFacetVertex( List<Vector3> positions, List<Vector3> normals, List<Color> colors, List<Vector2> extras, List<float> tilled,
		List<float> dirt, Vector3 position, Vector3 smooth, Vector3 face, float facet, Color color, Vector2 extra, float till, float soil )
	{
		positions.Add( position );
		normals.Add( Vector3.Lerp( smooth, face, facet ).Normal );
		colors.Add( color );
		extras.Add( extra );
		tilled.Add( till );
		dirt.Add( soil );
	}

	static Color Mean( List<Color> list, int[] corner ) =>
		new( (list[corner[0]].r + list[corner[1]].r + list[corner[2]].r + list[corner[3]].r) * 0.25f,
			(list[corner[0]].g + list[corner[1]].g + list[corner[2]].g + list[corner[3]].g) * 0.25f,
			(list[corner[0]].b + list[corner[1]].b + list[corner[2]].b + list[corner[3]].b) * 0.25f,
			(list[corner[0]].a + list[corner[1]].a + list[corner[2]].a + list[corner[3]].a) * 0.25f );

	static Vector2 MeanExtras( List<Vector2> list, int[] corner ) => (list[corner[0]] + list[corner[1]] + list[corner[2]] + list[corner[3]]) * 0.25f;

	static float Mean( List<float> list, int[] corner ) => (list[corner[0]] + list[corner[1]] + list[corner[2]] + list[corner[3]]) * 0.25f;

	/// <summary>Depth of the skirt hung from a clipped column's edge (m).</summary>
	const float ClipSkirtMeters = 1.5f;

	/// <summary>
	/// A strip hanging <see cref="ClipSkirtMeters"/> down from every triangle edge that lies on the clip square (both windings),
	/// the heightfield chunks' own trick. Where a voxel column meets a chunk that is still heightfield, the two edges are the
	/// same line only to within the 0.5 m cells' rounding; the heightfield's skirt covered a voxel edge lower than its own but
	/// not a higher one, and the sky showed through as a dotted hairline (2026-11-16, the cliff columns made many such borders).
	/// </summary>
	static void AddClipSkirt( int[] vmap, byte[] outside, List<Vector3> positions, List<Vector3> normals, List<Color> colors,
		List<Vector2> extras, List<float> tilled, List<float> dirt, List<int> indices )
	{
		// Which outside side each vertex was clipped onto (0 = inside)
		var side = new byte[positions.Count];
		for ( var li = 0; li < vmap.Length; li++ )
		{
			if ( vmap[li] >= 0 )
				side[vmap[li]] = outside[li];
		}
		var drop = new Vector3( 0f, 0f, ClipSkirtMeters * TerrainWorldUnits.UnitsPerMeter );
		var seen = new HashSet<long>();
		var count = indices.Count;
		for ( var t = 0; t < count; t += 3 )
		{
			for ( var e = 0; e < 3; e++ )
			{
				var a = indices[t + e];
				var b = indices[t + ((e + 1) % 3)];
				var shared = side[a] & side[b];
				if ( shared == 0 )
					continue;   // not both on one face of the square
				var key = ((long)Math.Min( a, b ) << 32) | (uint)Math.Max( a, b );
				if ( !seen.Add( key ) )
					continue;
				var a2 = positions.Count;
				foreach ( var v in new[] { a, b } )
				{
					positions.Add( positions[v] - drop );
					normals.Add( normals[v] );
					colors.Add( colors[v] );
					extras.Add( extras[v] );
					tilled.Add( tilled[v] );
					dirt.Add( dirt[v] );
				}
				var b2 = a2 + 1;
				indices.Add( a ); indices.Add( b ); indices.Add( a2 );
				indices.Add( b ); indices.Add( b2 ); indices.Add( a2 );
				indices.Add( a ); indices.Add( a2 ); indices.Add( b );
				indices.Add( b ); indices.Add( a2 ); indices.Add( b2 );
			}
		}
	}

	/// <summary>Move an outside vertex onto the clip plane along one axis, interpolating toward the inside neighbour's vertex when it has one.</summary>
	static Vector3 ClipToward( Vector3 p, int plane, int axis, int[] vmap, byte[] outside, List<Vector3> raw, int span, int ni, int nj, int nk )
	{
		var pa = axis == 0 ? p.x : p.y;
		var nv = ni >= -1 && nj >= -1 && nk >= -1 && ni < span - 1 && nj < span - 1 && nk < span - 1 ? vmap[(((nk + 1) * span) + (nj + 1)) * span + (ni + 1)] : -1;
		if ( nv >= 0 && outside[(((nk + 1) * span) + (nj + 1)) * span + (ni + 1)] == 0 )
		{
			var q = raw[nv];
			var qa = axis == 0 ? q.x : q.y;
			if ( MathF.Abs( qa - pa ) > 1e-4f )
			{
				var t = Math.Clamp( (plane - pa) / (qa - pa), 0f, 1f );
				var r = p + ((q - p) * t);
				return axis == 0 ? r.WithX( plane ) : r.WithY( plane );
			}
		}
		return axis == 0 ? p.WithX( plane ) : p.WithY( plane );
	}

	static int VertexAt( int[] vmap, int span, int i, int j, int k )
	{
		if ( i < -1 || j < -1 || k < -1 || i >= span - 1 || j >= span - 1 || k >= span - 1 )
			return -1;
		return vmap[(((k + 1) * span) + (j + 1)) * span + (i + 1)];
	}

	static byte OutsideAt( byte[] outside, int span, int i, int j, int k ) => outside[(((k + 1) * span) + (j + 1)) * span + (i + 1)];

	/// <summary>One quad between four cells listed clockwise about the +axis, as its four vertices in winding order (triangles 0 1 2 and 0 2 3); flipped when the base sample is air. Dropped when every cell is outside the clip on the same side.</summary>
	static void Quad( int[] vmap, byte[] outside, int span, List<int> quads, bool solidAtBase,
		int i0, int j0, int k0, int i1, int j1, int k1, int i2, int j2, int k2, int i3, int j3, int k3 )
	{
		var a = VertexAt( vmap, span, i0, j0, k0 );
		var b = VertexAt( vmap, span, i1, j1, k1 );
		var c = VertexAt( vmap, span, i2, j2, k2 );
		var d = VertexAt( vmap, span, i3, j3, k3 );
		if ( a < 0 || b < 0 || c < 0 || d < 0 )
			return;
		if ( (OutsideAt( outside, span, i0, j0, k0 ) & OutsideAt( outside, span, i1, j1, k1 ) & OutsideAt( outside, span, i2, j2, k2 ) & OutsideAt( outside, span, i3, j3, k3 )) != 0 )
			return;
		// Engine winding: the first order below faces the air when the base sample is solid (checked in play — the
		// other way round culled every top face and showed the hills from inside)
		// (solid: the triangles a c b + a d c = the quad a d c b; air: a b c + a c d)
		if ( solidAtBase )
		{
			quads.Add( a ); quads.Add( d ); quads.Add( c ); quads.Add( b );
		}
		else
		{
			quads.Add( a ); quads.Add( b ); quads.Add( c ); quads.Add( d );
		}
	}
}
