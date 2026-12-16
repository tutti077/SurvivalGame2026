using Sandbox;
using Sandbox.Clutter;

namespace Survival;

/// <summary>
/// Tiny decorative meadow plants on the Clover grass ground (Mark 2026-12-16: "Can we add some more types of ground covering
/// fauna? ITs very basic and all the same at the moment, i think we need more variations of tiny plants that arent actually
/// harvestable. Some can spawn in patches, others just alone and does nothing etc." / "add some tiny tiny clover flowers,
/// buttercups, etc.").
///
/// | kind        | models (groundFoliage/groundCover/) | top    | cell | chance | members | patch radius | spreads as        |
/// |-------------|-------------------------------------|--------|------|--------|---------|--------------|-------------------|
/// | whiteclover | clover_white1-3                     | 4-8 cm | 8 m  | 0.22   | 6-14    | 0.5-1.2 m    | patches           |
/// | speedwell   | speedwell1-2                        | 3-4 cm | 12 m | 0.20   | 4-10    | 0.3-0.8 m    | small patches     |
/// | buttercup   | buttercup1-2                        | 10-12 cm | 5 m | 0.12  | 1-3     | 0.35 m       | alone or in twos / threes |
/// | selfheal    | selfheal1-2                         | 6-8 cm | 7 m  | 0.15   | 1       | -            | alone             |
///
/// (chance × <see cref="VegetationGroundCoverDensity"/>; about 1 700 plants in the 77 m ring, ~0.4 M triangles before
/// frustum culling - the grass near ring is ~1.4 M.)
///
/// Drawn like the grass: one engine Clutter component in infinite mode (GPU instanced, frustum culled, no per-frame C#),
/// on the smallest ring the engine streams (77 m), planted on the loaded chunks' own height grids (<see cref="SampleGrassGround"/>)
/// and only where the grass grows (<see cref="IsGrassAllowedAt"/>): no plants on sand, beds, tilled or freshly dug ground,
/// and they come back with the grass. No collider, no prefab, no harvest, nothing to interact with. A dig stroke
/// invalidates their tiles with the grass's (<see cref="InvalidateGrassTiles"/>).
/// Models: Tools/item_models/ground_cover.py (four-sided panels, MODEL_RULES.md). A model that is missing or fails to load is
/// left out (one log line for all of them); a kind with none left is not planted; no models at all = no ring.
/// </summary>
public sealed partial class TerrainWorldManager
{
	[Property, Group( "Vegetation" ), Title( "Ground Cover — Scatter Flowers" ), Description( "Tiny decorative meadow plants (white clover, speedwell, buttercups, self-heal) on the Clover grass ground. Decoration only: no collision, no harvest." )]
	public bool VegetationGroundCoverEnabled { get; set; } = true;

	[Property, Group( "Vegetation" ), Title( "Ground Cover — Density" ), Range( 0f, 4f ), Step( 0.05f ), Description( "Multiplies every ground-cover kind's chance per cell (1 = the table in TerrainWorldManager.GroundCover.cs). 0 plants nothing." )]
	public float VegetationGroundCoverDensity { get; set; } = 1f;

	[Property, Group( "Vegetation" ), Title( "Ground Cover — Range (m)" ), Range( 0f, 320f ), Step( 8f ), Description( "Radius of the ring the engine keeps planted round the camera, snapped like Grass — Range (77 / 153 / 307 m). The plants are a few cm tall: 77 m (the smallest) is plenty." )]
	public float VegetationGroundCoverRangeMeters { get; set; } = 77f;

	const string GroundCoverModelFolder = "models/environment/cloverHills/groundFoliage/groundCover/";

	/// <summary>The kinds and their variants. Entry indices are filled in when the models load.</summary>
	static (string Name, string[] Models, float CellMeters, float Chance01, int MembersMin, int MembersMax, float RadiusMin, float RadiusMax, float ScaleMin, float ScaleMax, int Salt)[] GroundCoverKinds =>
	[
		("whiteclover", ["clover_white1", "clover_white2", "clover_white3"], 8f, 0.22f, 6, 14, 0.5f, 1.2f, 0.9f, 1.25f, 9101),
		("speedwell", ["speedwell1", "speedwell2"], 12f, 0.2f, 4, 10, 0.3f, 0.8f, 0.9f, 1.2f, 9203),
		("buttercup", ["buttercup1", "buttercup2"], 5f, 0.12f, 1, 3, 0.35f, 0.35f, 0.85f, 1.15f, 9307),
		("selfheal", ["selfheal1", "selfheal2"], 7f, 0.15f, 1, 1, 0f, 0f, 0.9f, 1.2f, 9409),
	];

	GameObject _worldGroundCover;
	ClutterComponent _worldGroundCoverClutter;
	List<Model> _groundCoverModels;
	List<GroundCoverScatterer.Kind> _groundCoverKinds;
	bool _groundCoverResolved;

	/// <summary>Create (or drop) the ground-cover ring to match its flag. Cheap when nothing changes; runs beside the grass's.</summary>
	void EnsureWorldGroundCover()
	{
		var want = VegetationGroundCoverEnabled && VegetationGroundCoverDensity > 0f && !_vegetationHidden && !_isWorldLoading && _loadSettings is not null;
		var has = _worldGroundCover is not null && _worldGroundCover.IsValid();
		if ( want == has )
			return;

		if ( !want )
		{
			DestroyWorldGroundCover();
			return;
		}

		ResolveGroundCoverModels();
		if ( _groundCoverModels.Count == 0 || _groundCoverKinds.Count == 0 )
			return;   // nothing built yet (Tools/item_models/ground_cover.py): no ring, no errors - ResolveGroundCoverModels logged it once

		_worldGroundCover = new GameObject( true, "WorldGroundCover" );
		_worldGroundCover.Flags |= GameObjectFlags.NotSaved;
		_worldGroundCover.Parent = GameObject;
		_worldGroundCover.LocalPosition = Vector3.Zero;
		_worldGroundCover.LocalRotation = Rotation.Identity;

		var seed = WorldSeed ^ 0x2C1B3C6D;
		var scatterer = new GroundCoverScatterer
		{
			Kinds = _groundCoverKinds,
			Seed = seed,
			DensityScale = VegetationGroundCoverDensity,
			MaxSlopeDegrees = Math.Min( 35f, VegetationGrassMaxSlopeDegrees ),
		};
		scatterer.SetHeightField( SampleGrassGround );
		scatterer.SetWorldFilter( IsGrassAllowedAt );

		var definition = new ClutterDefinition
		{
			Entries = new List<ClutterEntry>(),
			Scatterer = scatterer,
		};
		foreach ( var model in _groundCoverModels )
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

		// the same tile-size pick as the grass rings: the ring is always InfiniteRingTiles tiles, so the range picks the tile
		var wantedTile = TerrainWorldUnits.MetersToEngine( Math.Max( 8f, VegetationGroundCoverRangeMeters ) ) / InfiniteRingTiles;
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

		_worldGroundCoverClutter = _worldGroundCover.Components.Create<ClutterComponent>();
		_worldGroundCoverClutter.Clutter = definition;
		_worldGroundCoverClutter.Seed = seed;
		_worldGroundCoverClutter.Mode = ClutterComponent.ClutterMode.Infinite;

		var ringMeters = TerrainWorldUnits.EngineToMeters( InfiniteRingTiles * Math.Max( definition.TileSize, 64f ) );
		Log.Info( $"[TerrainWorldManager] ground cover: ring {ringMeters:0} m, {_groundCoverKinds.Count} kinds ({string.Join( ", ", _groundCoverKinds.Select( k => $"{k.Name} x{k.EntryCount}" ) )}), density x{VegetationGroundCoverDensity:0.##}" );
	}

	void DestroyWorldGroundCover()
	{
		if ( _worldGroundCover is not null && _worldGroundCover.IsValid() )
			_worldGroundCover.Destroy();
		_worldGroundCover = null;
		_worldGroundCoverClutter = null;
	}

	/// <summary>
	/// Loads every kind's variants once per session. A model whose file is not there (the generator has not run on this
	/// machine) is not loaded at all, so the engine prints nothing; one that fails to load is dropped. Either way the kind
	/// keeps the variants it has, a kind with none is left out, and one log line names what is missing.
	/// </summary>
	void ResolveGroundCoverModels()
	{
		if ( _groundCoverResolved )
			return;
		_groundCoverResolved = true;
		_groundCoverModels = new List<Model>();
		_groundCoverKinds = new List<GroundCoverScatterer.Kind>();
		var missing = new List<string>();

		foreach ( var spec in GroundCoverKinds )
		{
			var first = _groundCoverModels.Count;
			foreach ( var name in spec.Models )
			{
				var path = GroundCoverModelFolder + name + ".vmdl";
				if ( !FileSystem.Mounted.FileExists( path ) && !FileSystem.Mounted.FileExists( path + "_c" ) )
				{
					missing.Add( name );
					continue;
				}
				var model = Model.Load( path );
				if ( model is null || model.IsError )
				{
					missing.Add( name );
					continue;
				}
				_groundCoverModels.Add( model );
			}

			var count = _groundCoverModels.Count - first;
			if ( count == 0 )
				continue;
			_groundCoverKinds.Add( new GroundCoverScatterer.Kind
			{
				Name = spec.Name,
				FirstEntry = first,
				EntryCount = count,
				CellMeters = spec.CellMeters,
				Chance01 = spec.Chance01,
				MembersMin = spec.MembersMin,
				MembersMax = spec.MembersMax,
				RadiusMinMeters = spec.RadiusMin,
				RadiusMaxMeters = spec.RadiusMax,
				ScaleMin = spec.ScaleMin,
				ScaleMax = spec.ScaleMax,
				Salt = spec.Salt,
			} );
		}

		if ( missing.Count > 0 )
			Log.Info( $"[TerrainWorldManager] ground cover: {missing.Count} model(s) not built or not loadable, left out: {string.Join( ", ", missing )} (python Tools/item_models/ground_cover.py builds them)" );
	}

	/// <summary>Dev: flip the ground cover on / off live.</summary>
	[ConCmd( "groundcover_toggle" )]
	static void GroundCoverToggleCommand()
	{
		var manager = Sandbox.Game.ActiveScene?.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( manager is null )
		{
			Log.Info( "[TerrainWorldManager] no terrain world in the active scene" );
			return;
		}

		manager.VegetationGroundCoverEnabled = !manager.VegetationGroundCoverEnabled;
		manager.EnsureWorldGroundCover();
		Log.Info( $"[TerrainWorldManager] ground cover {(manager.VegetationGroundCoverEnabled ? "ON" : "OFF")}" );
	}
}
