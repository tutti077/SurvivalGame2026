using Sandbox;
using Sandbox.Clutter;

namespace Survival;

/// <summary>
/// Grass on the streamed world: engine Clutter components in infinite-streaming mode, so the engine keeps a constant
/// ring of tiles around the camera and regenerates them as it moves — no per-chunk volumes, no pop-in at chunk edges
/// (Mark 2026-10-13). Two rings (Mark 2026-12-01: "add some lod for the grass ... twice as far"): the NEAR ring plants
/// the full tufts, the FAR ring plants their low-poly twins (<c>*_far.vmdl</c>, the same blades without the fold) at a
/// third of the density on bigger tiles. Both draw through grass_blade.vmat — one set of colours — and the shader
/// hands over between them by camera distance (the far models carry vertex colour B = 1).
/// The clumps are planted on the loaded chunks' own meshed height grids (bilinear, no physics traces, nothing else
/// can be hit) and only where the terrain shader draws the Clover grass ground: the chunk's per-vertex splat, the same
/// data pixel_lit's F_TERRAIN_SPLAT reads, is sampled per clump (<see cref="IsGrassAllowedAt"/>) — no sand, no beds,
/// no other biome. A tile over a chunk that is not loaded yet gets no clumps and is invalidated when the chunk arrives
/// (NOT on a LOD remesh — that regenerated the tiles at 128 m / 256 m while travelling and blinked the grass, 2026-10-13).
/// </summary>
public sealed partial class TerrainWorldManager
{
	[Property, Group( "Vegetation" ), Title( "Grass — Scatter Grass" )]
	public bool VegetationGrassEnabled { get; set; } = true;

	/// <summary>The six low-poly tufts from Blender/scripts/create_grass_clump.py — used when the scene lists none.</summary>
	static readonly string[] DefaultGrassClumpModels =
	[
		"models/environment/cloverHills/groundFoliage/grass/grass_clump1_v2.vmdl",
		"models/environment/cloverHills/groundFoliage/grass/grass_clump2_v2.vmdl",
		"models/environment/cloverHills/groundFoliage/grass/grass_clump3_v2.vmdl",
		"models/environment/cloverHills/groundFoliage/grass/grass_clump4_v2.vmdl",
		"models/environment/cloverHills/groundFoliage/grass/grass_clump5_v2.vmdl",
		"models/environment/cloverHills/groundFoliage/grass/grass_clump6_v2.vmdl",
	];

	[Property, Group( "Vegetation" ), Title( "Grass — Clump Models" ), Description( "Picked at random per clump. Empty = the built-in grass_clump1–6_v2 (a scene saved before this property existed loads it as empty)." )]
	public List<string> VegetationGrassClumpModels { get; set; } = [.. DefaultGrassClumpModels];

	[Property, Group( "Vegetation" ), Title( "Grass — Range (m)" ), Range( 0f, 600f ), Step( 8f ), Description( "Radius of the grass ring the engine streams around the camera. The engine's infinite mode always keeps 12 tiles around the camera, so this picks the clutter tile size (snapped to the engine's options: 77 / 153 / 307 / 614 m). Every clump in the ring costs vertex work even when the shader has culled it, so the ring is the grass GPU cost. 77 m since 2026-11-19; the grass_blade material's Thin Cull Range must stay inside it." )]
	public float VegetationGrassRangeMeters { get; set; } = 77f;

	[Property, Group( "Vegetation" ), Title( "Grass — Clumps Per m²" ), Range( 0.1f, 8f ), Step( 0.1f )]
	public float VegetationGrassClumpsPerSquareMeter { get; set; } = 1.5f;

	[Property, Group( "Vegetation" ), Title( "Grass — Far Range (m)" ), Range( 0f, 600f ), Step( 8f ), Description( "Radius of the second ring: the low-poly far tufts (each clump model's *_far.vmdl twin) that carry the grass on past the near ring. Snapped like Grass — Range (m) (77 / 153 / 307 / 614 m); 0 = no far ring. The grass_blade material's Far LOD Cull Range must stay inside it." )]
	public float VegetationGrassFarRangeMeters { get; set; } = 153f;

	[Property, Group( "Vegetation" ), Title( "Grass — Far Clumps Per m²" ), Range( 0.05f, 4f ), Step( 0.05f ), Description( "Density of the far ring. 0.5 is what the near ring still shows where it hands over (1.5 x Thin Far Keep 0.35), so the field does not change density at the seam." )]
	public float VegetationGrassFarClumpsPerSquareMeter { get; set; } = 0.5f;

	[Property, Group( "Vegetation" ), Title( "Grass — Max Slope (degrees)" ), Range( 0f, 90f ), Step( 1f )]
	public float VegetationGrassMaxSlopeDegrees { get; set; } = 40f;

	[Property, Group( "Vegetation" ), Title( "Grass — Regrow On Dug Ground (game days)" ), Range( 0.25f, 10f ), Step( 0.25f ), Description( "Ground a stroke dug, filled, raked or raised shows bare soil with no grass for this many game days, then grass grows back on it where it is dirt (not rock). Mark 2026-11-30: 3 days." )]
	public float VegetationGrassRegrowDays { get; set; } = 3f;

	[Property, Group( "Vegetation" ), Title( "Grass — Scale Min" ), Range( 0.25f, 3f ), Step( 0.05f )]
	public float VegetationGrassScaleMin { get; set; } = 0.8f;

	[Property, Group( "Vegetation" ), Title( "Grass — Scale Max" ), Range( 0.25f, 3f ), Step( 0.05f )]
	public float VegetationGrassScaleMax { get; set; } = 1.25f;

	/// <summary>Tag on every terrain chunk GameObject.</summary>
	public const string TerrainTag = "terrain";

	/// <summary>Dev: flip world grass on / off live (the Scatter Grass checkbox) — the quickest fps bisect.</summary>
	[ConCmd( "grass_toggle" )]
	static void GrassToggleCommand()
	{
		var manager = Sandbox.Game.ActiveScene?.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( manager is null )
		{
			Log.Info( "[TerrainWorldManager] no terrain world in the active scene" );
			return;
		}

		manager.VegetationGrassEnabled = !manager.VegetationGrassEnabled;
		manager.EnsureWorldGrass();
		Log.Info( $"[TerrainWorldManager] grass {(manager.VegetationGrassEnabled ? "ON" : "OFF")}" );
	}

	// Measured 2026-10-20: ClutterComponent.Infinite ignores ClutterDefinition.TileRadius and streams 12 tiles around the
	// camera whatever we ask (565 generation jobs at 40 m, 150 m and 300 m alike), so the only ring-size lever is the tile size.
	const int InfiniteRingTiles = 12;

	List<Model> _grassModels;
	List<Model> _grassFarModels;
	GameObject _worldGrass;
	ClutterComponent _worldGrassClutter;
	ClutterComponent _worldGrassFarClutter;
	bool _loggedFirstGrass;

	/// <summary>Create (or drop) the world grass to match the Scatter Grass flag. Cheap when nothing changes — called every update after load.</summary>
	void EnsureWorldGrass()
	{
		EnsureWorldGroundCover();   // the tiny meadow plants ride the grass's ground and tiles (TerrainWorldManager.GroundCover.cs)

		var want = VegetationGrassEnabled && !_vegetationHidden && !_isWorldLoading && _loadSettings is not null;
		var has = _worldGrass is not null && _worldGrass.IsValid();
		if ( want == has )
			return;

		if ( !want )
		{
			DestroyGrassRings();
			return;
		}

		ResolveGrassModels();
		if ( _grassModels.Count == 0 )
		{
			LogFirstGrass( "no clump models loaded" );
			VegetationGrassEnabled = false;
			return;
		}

		_worldGrass = new GameObject( true, "WorldGrass" );
		_worldGrass.Flags |= GameObjectFlags.NotSaved;
		_worldGrass.Parent = GameObject;
		_worldGrass.LocalPosition = Vector3.Zero;
		_worldGrass.LocalRotation = Rotation.Identity;

		_worldGrassClutter = CreateGrassRing( _worldGrass, _grassModels, VegetationGrassClumpsPerSquareMeter, VegetationGrassRangeMeters, WorldSeed, out var nearMeters );
		var farMeters = 0f;
		if ( VegetationGrassFarRangeMeters > 0f && _grassFarModels.Count > 0 )
		{
			// Its own child object (one ClutterComponent each) and its own seed: the far tufts are other plants than the near ones
			var far = new GameObject( true, "WorldGrassFar" );
			far.Flags |= GameObjectFlags.NotSaved;
			far.Parent = _worldGrass;
			far.LocalPosition = Vector3.Zero;
			far.LocalRotation = Rotation.Identity;
			_worldGrassFarClutter = CreateGrassRing( far, _grassFarModels, VegetationGrassFarClumpsPerSquareMeter, VegetationGrassFarRangeMeters, WorldSeed ^ 0x5F3759DF, out farMeters );
		}

		LogFirstGrass( $"near ring {nearMeters:0} m (asked {VegetationGrassRangeMeters:0} m) at {VegetationGrassClumpsPerSquareMeter:0.0}/m², {_grassModels.Count} clump models; far ring {farMeters:0} m at {VegetationGrassFarClumpsPerSquareMeter:0.00}/m², {_grassFarModels.Count} far models" );
	}

	/// <summary>One infinite clutter ring of grass on <paramref name="host"/>: the scatterer on the terrain's heights and ground mask, the tile size picked from the range.</summary>
	ClutterComponent CreateGrassRing( GameObject host, List<Model> models, float clumpsPerSquareMeter, float rangeMeters, int seed, out float ringMeters )
	{
		var scatterer = new GrassScatterer
		{
			ClumpsPerSquareMeter = clumpsPerSquareMeter,
			ScaleMin = VegetationGrassScaleMin,
			ScaleMax = VegetationGrassScaleMax,
			MaxSlopeDegrees = VegetationGrassMaxSlopeDegrees,
			Seed = seed,
		};
		scatterer.SetHeightField( SampleGrassGround );
		scatterer.SetWorldFilter( IsGrassAllowedAt );

		var definition = new ClutterDefinition
		{
			Entries = new List<ClutterEntry>(),
			Scatterer = scatterer,
		};
		foreach ( var model in models )
		{
			definition.Entries.Add( new ClutterEntry
			{
				Model = model,
				Weight = 1f,
				LocalScale = 1f,
				CastShadows = false,
				EnablePhysics = false,
			} );
		}

		// The ring is InfiniteRingTiles tiles whatever TileRadius says, so the range picks the tile size: the engine option
		// nearest range / 12 (150 m → 512 u tiles → a 153 m ring; 300 m → 1024 u → 307 m).
		var wantedTile = TerrainWorldUnits.MetersToEngine( Math.Max( 8f, rangeMeters ) ) / InfiniteRingTiles;
		var bestOption = definition.TileSizeEnum;
		var bestDelta = float.MaxValue;
		foreach ( ClutterDefinition.TileSizeOption option in Enum.GetValues( typeof( ClutterDefinition.TileSizeOption ) ) )
		{
			definition.TileSizeEnum = option;
			var delta = MathF.Abs( definition.TileSize - wantedTile );
			if ( delta < bestDelta )
			{
				bestDelta = delta;
				bestOption = option;
			}
		}
		definition.TileSizeEnum = bestOption;
		definition.TileRadius = InfiniteRingTiles;
		ringMeters = TerrainWorldUnits.EngineToMeters( InfiniteRingTiles * Math.Max( definition.TileSize, 64f ) );

		var clutter = host.Components.Create<ClutterComponent>();
		clutter.Clutter = definition;
		clutter.Seed = seed;
		clutter.Mode = ClutterComponent.ClutterMode.Infinite;
		return clutter;
	}

	/// <summary>The grass rings and the ground cover (the world unloads).</summary>
	void DestroyWorldGrass()
	{
		DestroyWorldGroundCover();
		DestroyGrassRings();
	}

	/// <summary>The grass rings only (Scatter Grass switched off): the ground cover has its own switch.</summary>
	void DestroyGrassRings()
	{
		if ( _worldGrass is not null && _worldGrass.IsValid() )
			_worldGrass.Destroy();
		_worldGrass = null;
		_worldGrassClutter = null;
		_worldGrassFarClutter = null;
	}

	/// <summary>A chunk meshed for the first time (or its voxel column changed): the grass tiles over it regenerate.</summary>
	void NotifyGrassChunkChanged( LoadedChunk entry )
	{
		if ( entry.GameObject is null || !entry.GameObject.IsValid() || _loadSettings is null )
			return;

		var origin = entry.GameObject.WorldPosition;
		var size = TerrainWorldUnits.MetersToEngine( Math.Max( 32f, ChunkSizeMeters ) );
		InvalidateGrassTiles( new BBox( origin + new Vector3( 0f, 0f, -4000f ), origin + new Vector3( size, size, 30000f ) ) );
	}

	/// <summary>
	/// The ground changed inside a circle (metres): only the grass tiles under it regenerate. An invalidated tile drops its
	/// clumps at once and the engine refills 8 tiles a frame, so a whole chunk (~36 tiles) blinked for several frames
	/// (Mark 2026-11-03: "the whole chunks grass gets reloaded and is flashing"); a stroke's 1–4 tiles refill in the same frame.
	/// </summary>
	void NotifyGrassAreaChanged( float xMeters, float yMeters, float radiusMeters )
	{
		var r = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, radiusMeters ) );
		var c = TerrainWorldUnits.MetersToEngine( new Vector3( xMeters, yMeters, 0f ) );
		InvalidateGrassTiles( new BBox( c + new Vector3( -r, -r, -40000f ), c + new Vector3( r, r, 40000f ) ) );
	}

	void InvalidateGrassTiles( BBox bounds )
	{
		if ( _worldGrassClutter is not null && _worldGrassClutter.IsValid() )
			_worldGrassClutter.InvalidateTilesInBounds( bounds );
		if ( _worldGrassFarClutter is not null && _worldGrassFarClutter.IsValid() )
			_worldGrassFarClutter.InvalidateTilesInBounds( bounds );
		if ( _worldGroundCoverClutter is not null && _worldGroundCoverClutter.IsValid() )
			_worldGroundCoverClutter.InvalidateTilesInBounds( bounds );
	}

	/// <summary>Suffix of a clump model's far twin: grass_clump1_v2.vmdl → grass_clump1_v2_far.vmdl (Blender/scripts/create_grass_clump.py writes both).</summary>
	const string GrassFarModelSuffix = "_far.vmdl";

	/// <summary>Loads the near clump models and, for each, its far twin (a near model without one simply has no far version).</summary>
	void ResolveGrassModels()
	{
		if ( _grassModels is not null )
			return;

		_grassModels = new List<Model>();
		_grassFarModels = new List<Model>();
		IEnumerable<string> paths = VegetationGrassClumpModels is { Count: > 0 } ? VegetationGrassClumpModels : DefaultGrassClumpModels;
		foreach ( var path in paths )
		{
			if ( string.IsNullOrWhiteSpace( path ) )
				continue;
			var model = Model.Load( path );
			if ( model is null || model.IsError )
			{
				Log.Warning( $"[TerrainWorldManager] grass clump model '{path}' failed to load." );
				continue;
			}
			_grassModels.Add( model );

			if ( !path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var farPath = path[..^".vmdl".Length] + GrassFarModelSuffix;
			var far = Model.Load( farPath );
			if ( far is null || far.IsError )
				Log.Warning( $"[TerrainWorldManager] grass clump '{path}' has no far model '{farPath}': it stops at the near ring." );
			else
				_grassFarModels.Add( far );
		}
	}

	/// <summary>The loaded chunk under a world point (engine units), or null.</summary>
	LoadedChunk FindLoadedChunkAt( float wx, float wy )
	{
		if ( _loadSettings is null )
			return null;
		var chunkSize = Math.Max( 32f, ChunkSizeMeters );
		var worldRadius = _loadSettings.TotalWorldRadiusMeters;
		var cx = (int)MathF.Floor( (TerrainWorldUnits.EngineToMeters( wx ) + worldRadius) / chunkSize );
		var cy = (int)MathF.Floor( (TerrainWorldUnits.EngineToMeters( wy ) + worldRadius) / chunkSize );
		return _loaded.TryGetValue( new TerrainChunkCoord { X = cx, Y = cy }, out var entry ) ? entry : null;
	}

	/// <summary>Bilinear ground sample on the chunk's meshed height grid: world xy → (ground z, ground normal). Null off the loaded world.</summary>
	(float Z, Vector3 Normal)? SampleGrassGround( float wx, float wy )
	{
		var entry = FindLoadedChunkAt( wx, wy );
		if ( entry is null || entry.GrassHeightsZ is null || entry.GrassHeightsSide < 2 || entry.GameObject is null || !entry.GameObject.IsValid() )
			return null;
		if ( entry.Voxel is { Swapped: true } voxel )
		{
			// Voxel ground: the clumps stand on the voxel surface. Grass only where the world generated it, where the hoe
			// painted it, or where dug ground has grown it back on dirt (Mark 2026-11-30) - none on bare / tilled / cobble paint
			var field = voxel.Set.Field;
			var xm = TerrainWorldUnits.EngineToMeters( wx );
			var ym = TerrainWorldUnits.EngineToMeters( wy );
			if ( field.GroundCoverAt( xm, ym ) >= 0.5f )
				return null;   // painted bare, tilled or cobble: no clumps
			var painted = field.GrassPaintAt( xm, ym ) >= 0.5f;
			field.ExposureAt( xm, ym, out var fresh, out var regrown );
			if ( !painted && fresh >= 0.5f )
				return null;   // freshly dug / raked / raised ground: bare soil until it regrows
			if ( !field.TrySurface( xm, ym, field.OriginMeters.z, field.BoundsMeters.Maxs.z, out var zm, out var n ) )
				return null;
			if ( !painted && regrown >= 0.5f && VoxelMesher.RockAt( field, voxel.Set.Style, new Vector3( xm, ym, zm ) ) >= 0.5f )
				return null;   // regrown only on dirt: an exposed rock face stays bare
			return (TerrainWorldUnits.MetersToEngine( zm ), n);
		}
		if ( entry.GroundPatches is not null
		     && TerrainGroundPatch.CoverageAt( entry.GroundPatches, TerrainWorldUnits.EngineToMeters( wx ), TerrainWorldUnits.EngineToMeters( wy ) ) >= 0.5f )
			return null;   // a generated tilled bed (wild wheat): bare soil, no clumps — the same 0.5 rule as the hoe's paint

		var heights = entry.GrassHeightsZ;
		var side = entry.GrassHeightsSide;
		var step = Math.Max( entry.GrassStepUnits, 1f );
		var origin = entry.GameObject.WorldPosition;
		var last = side - 1;
		var fx = Math.Clamp( (wx - origin.x) / step, 0f, last - 0.001f );
		var fy = Math.Clamp( (wy - origin.y) / step, 0f, last - 0.001f );
		var ix = (int)fx;
		var iy = (int)fy;
		var tx = fx - ix;
		var ty = fy - iy;
		var h00 = heights[(iy * side) + ix];
		var h10 = heights[(iy * side) + ix + 1];
		var h01 = heights[((iy + 1) * side) + ix];
		var h11 = heights[((iy + 1) * side) + ix + 1];
		var z = ((h00 * (1f - tx)) + (h10 * tx)) * (1f - ty) + ((h01 * (1f - tx)) + (h11 * tx)) * ty;
		var gx = (((h10 - h00) * (1f - ty)) + ((h11 - h01) * ty)) / step;
		var gy = (((h01 - h00) * (1f - tx)) + ((h11 - h10) * tx)) / step;
		return (origin.z + z, new Vector3( -gx, -gy, 1f ).Normal);
	}

	// The grass rule, from the same per-vertex splat pixel_lit's F_TERRAIN_SPLAT draws the ground with (TerrainGroundSplat).
	// The shader breaks every edge up with a noise texture this code does not have, so each limit sits on the grass side
	// of the shader's own: a clump never stands where the noise could have drawn something else.
	/// <summary>Clover share must lead Redwood and Amber by this much: the shader's softmax is pushed about by ± Splat Edge Wander / 2 per share (0.35: a lead of up to 0.35 can flip; past 0.2 the other tile shows only in thin tongues).</summary>
	const float GrassCloverLead = 0.2f;
	/// <summary>Mountain weight limit: the shader's rock comes in from 0.47 minus up to 0.1 of noise.</summary>
	const float GrassMountainMax = 0.35f;
	/// <summary>Sand limit: the shader's sand starts at 0.3 after ± 0.25 of noise, so the first sand pixel can sit at 0.05; beds are 1.</summary>
	const float GrassSandMax = 0.06f;
	/// <summary>Wet limit (the smoothed <see cref="TerrainPreviewSample.Wet01"/>): the darkened waterline and everything under water.</summary>
	const float GrassWetMax = 0.35f;

	/// <summary>
	/// Footsteps (PlayerMovement.FootstepAudio.cs): the ground under this world point is grass - the shader draws Clover
	/// grass ground there and the clumps may stand there (not painted bare, tilled or cobble, not freshly dug), at the height
	/// of <paramref name="world"/> (a cave under a meadow is not grass).
	/// </summary>
	public bool IsGrassFootingAt( Vector3 world ) =>
		IsGrassAllowedAt( world ) && SampleGrassGround( world.x, world.y ) is { } ground
		&& MathF.Abs( ground.Z - world.z ) < TerrainWorldUnits.MetersToEngine( 1f );

	/// <summary>
	/// Does the terrain shader draw Clover grass ground here? Bilinear on the chunk's splat grid, like the rasteriser:
	/// Clover leads the other land biomes, no mountain rock, no sand (beach band, lake / river / sea bed), not wet.
	/// Per clump, at generation only (Mark 2026-12-01: an 8×8 biome grid per chunk planted square patches out onto the
	/// sand and into the water).
	/// </summary>
	bool IsGrassAllowedAt( Vector3 world )
	{
		var entry = FindLoadedChunkAt( world.x, world.y );
		if ( entry is null || entry.GameObject is null || !entry.GameObject.IsValid() )
			return false;
		var weights = entry.SplatWeights;
		var extras = entry.SplatExtras;
		var side = entry.GrassHeightsSide;
		if ( weights is null || extras is null || side < 2 || weights.Length < side * side || extras.Length < side * side )
			return false;

		var step = Math.Max( entry.GrassStepUnits, 1f );
		var origin = entry.GameObject.WorldPosition;
		var last = side - 1;
		var fx = Math.Clamp( (world.x - origin.x) / step, 0f, last - 0.001f );
		var fy = Math.Clamp( (world.y - origin.y) / step, 0f, last - 0.001f );
		var ix = (int)fx;
		var iy = (int)fy;
		var tx = fx - ix;
		var ty = fy - iy;
		var i00 = (iy * side) + ix;
		var i01 = i00 + side;
		var w00 = (1f - tx) * (1f - ty);
		var w10 = tx * (1f - ty);
		var w01 = (1f - tx) * ty;
		var w11 = tx * ty;

		var e00 = extras[i00];
		var e10 = extras[i00 + 1];
		var e01 = extras[i01];
		var e11 = extras[i01 + 1];
		if ( (e00.x * w00) + (e10.x * w10) + (e01.x * w01) + (e11.x * w11) > GrassSandMax )
			return false;
		if ( (e00.y * w00) + (e10.y * w10) + (e01.y * w01) + (e11.y * w11) > GrassWetMax )
			return false;

		var c00 = weights[i00];
		var c10 = weights[i00 + 1];
		var c01 = weights[i01];
		var c11 = weights[i01 + 1];
		if ( (c00.a * w00) + (c10.a * w10) + (c01.a * w01) + (c11.a * w11) > GrassMountainMax )
			return false;
		var clover = (c00.r * w00) + (c10.r * w10) + (c01.r * w01) + (c11.r * w11);
		var redwood = (c00.g * w00) + (c10.g * w10) + (c01.g * w01) + (c11.g * w11);
		var amber = (c00.b * w00) + (c10.b * w10) + (c01.b * w01) + (c11.b * w11);
		if ( clover - Math.Max( redwood, amber ) < GrassCloverLead )
			return false;
		// Clover's bare slopes: no clumps on the rocky soil, thinned on the dirt (TerrainWorldManager.SlopeGrass.cs)
		return IsCloverSlopeGrassy( world );
	}

	/// <summary>One line per session so the first play tells us what the grass did.</summary>
	void LogFirstGrass( string message )
	{
		if ( _loggedFirstGrass )
			return;
		_loggedFirstGrass = true;
		Log.Info( $"[TerrainWorldManager] grass: {message}" );
	}
}
