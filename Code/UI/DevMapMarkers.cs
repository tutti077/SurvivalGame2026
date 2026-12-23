namespace Survival;

/// <summary>
/// Dev map markers (Mark 2026-12-23: "Can you add a way for me to toggle on the location on the map of: Ferals, animals, scav
/// camps, pois, bismuth spawns? I want buttons for each of these"). One shared set of marker lists for the Map page and the
/// minimap (<see cref="TerrainWorldMapFace"/> draws them), each kind behind its own Dev tools switch (<see cref="DevToolsSettings"/>
/// MapFerals ... MapLevite, host-wide like every dev setting):
/// <list type="bullet">
/// <item><b>Ferals</b> / <b>Animals</b>: live, rescanned every <see cref="LiveRefreshSeconds"/> from the scene - every
/// <see cref="EntityVitals"/> whose type is <see cref="EntityKind.Feral"/> (scavs, Bonebacks, Howlers, feral bosses; not robots)
/// that is not an animal, and every <see cref="AnimalBrain"/>. Only what this machine has: a creature exists only where the
/// host's population streamed it in (inside Collision Range of a player), and a client has only the ones networked to it.
/// Nearest <see cref="MaxLive"/> to the viewer.</item>
/// <item><b>Scav camps</b>, <b>POIs</b>, <b>Levite</b> ("bismuth"): the generator's own seeded planners, read-only, so sites
/// that have not been stamped yet show too - camp cells (<see cref="EnemyCampSites.TryPlanSite"/>, the layout and wall map
/// from <see cref="EnemyCampSites.ResolveLayout"/>), structure POI cells (<see cref="PoiSites.TryPlanSite"/>), landmark POIs
/// (crashed pods) and levite veins per terrain chunk (<see cref="TerrainVegetationScatter.FindClusterCentersInChunk"/>), and the
/// fixed boss spots (<see cref="BossSites.GetSpots"/>, with the POIs). Planned within <see cref="SiteRadiusMeters"/> /
/// <see cref="LeviteRadiusMeters"/> of the viewer, cached per world, a time budget a frame (<see cref="PlanBudgetMs"/>), nearest
/// <see cref="MaxSites"/> per kind. A planned scatter centre can still be dropped by the chunk itself (a trunk in the way, the
/// chunk's cap), so a levite or landmark marker is where one is planned, very nearly always where it stands.</item>
/// </list>
/// </summary>
public static class DevMapMarkers
{
	/// <summary>Draw slots: the five switches, with the boss spots drawn apart from the other POIs.</summary>
	public enum Slot
	{
		Feral = 0,
		Animal = 1,
		Camp = 2,
		Poi = 3,
		Boss = 4,
		Levite = 5,
	}

	public const int SlotCount = 6;

	public readonly struct Marker
	{
		public Vector2 Meters { get; init; }
		public string Label { get; init; }
	}

	public const float LiveRefreshSeconds = 0.5f;
	public const int MaxLive = 150;
	public const int MaxSites = 150;
	/// <summary>Scav camps and POIs (cells of 450-500 m) are planned this far round the viewer.</summary>
	public const float SiteRadiusMeters = 4000f;
	/// <summary>Levite veins (one per ~225 m square) are planned this far round the viewer.</summary>
	public const float LeviteRadiusMeters = 2000f;
	/// <summary>Planner time a frame; the first fill of a 2 km levite disc takes a few seconds.</summary>
	const double PlanBudgetMs = 1.5;

	static readonly List<Marker>[] Lists = CreateLists();

	static List<Marker>[] CreateLists()
	{
		var lists = new List<Marker>[SlotCount];
		for ( var i = 0; i < SlotCount; i++ )
			lists[i] = new List<Marker>();
		return lists;
	}

	/// <summary>Bumps whenever a list is refilled (the map faces re-place their markers then).</summary>
	public static int Version { get; private set; }

	/// <summary>True while seeded sites within reach are still being planned (the legend says so).</summary>
	public static bool Planning { get; private set; }

	public static IReadOnlyList<Marker> Get( Slot slot ) => Lists[(int)slot];

	public static bool IsOn( Slot slot ) => slot switch
	{
		Slot.Feral => DevToolsSettings.MapFerals,
		Slot.Animal => DevToolsSettings.MapAnimals,
		Slot.Camp => DevToolsSettings.MapCamps,
		Slot.Poi or Slot.Boss => DevToolsSettings.MapPois,
		Slot.Levite => DevToolsSettings.MapLevite,
		_ => false,
	};

	static double _tickedAt = -1;
	static float _chunkSize = 64f;
	static double _nextRefresh;
	static TerrainPreviewSettings _settings;

	// Seeded site caches, per world (cleared when the settings object changes).
	readonly record struct CampRow( TerrainPreviewBiomeId Biome, BiomePopulationEntry Entry, EnemyCampData Camp );
	static readonly List<CampRow> CampRows = new();
	static readonly Dictionary<(int Row, int X, int Y), Marker?> CampCells = new();
	static readonly Dictionary<(int Row, int X, int Y), Marker?> PoiCells = new();
	static readonly Dictionary<(int X, int Y), (Vector2 Meters, string Kind)[]> LeviteChunks = new();
	static readonly Dictionary<(int X, int Y), (Vector2 Meters, string Kind)[]> LandmarkChunks = new();
	static readonly Dictionary<string, string> LandmarkNames = new( StringComparer.OrdinalIgnoreCase );
	static readonly List<(Vector2 Meters, string Kind)> ChunkScratch = new();
	static readonly List<(float DistSq, Marker Marker)> SortScratch = new();
	static readonly HashSet<GameObject> AnimalRoots = new();
	static readonly System.Diagnostics.Stopwatch PlanClock = new();

	/// <summary>
	/// Once a frame, whichever map face asks first: refresh the lists every <see cref="LiveRefreshSeconds"/> and spend the
	/// frame's planner budget. <paramref name="viewerMeters"/> = the map's centre player (world metres).
	/// </summary>
	public static void Tick( Scene scene, TerrainWorldManager manager, Vector2 viewerMeters )
	{
		if ( Time.NowDouble == _tickedAt )
			return;
		_tickedAt = Time.NowDouble;

		if ( !DevToolsSettings.AnyMapMarkers || scene is null || !scene.IsValid() )
		{
			ClearLists();
			return;
		}

		var planning = false;
		TerrainPreviewSettings settings = null;
		ITerrainPreviewBackend backend = null;
		TerrainVegetationScatter.ForestPatchField forest = default;
		var havePlanning = manager is not null && manager.IsValid() && manager.TryGetPoiPlanning( out settings, out backend, out forest );
		if ( havePlanning && !ReferenceEquals( settings, _settings ) )
			ResetWorld( settings );

		if ( havePlanning && (DevToolsSettings.MapCamps || DevToolsSettings.MapPois || DevToolsSettings.MapLevite) )
		{
			PlanClock.Restart();
			if ( DevToolsSettings.MapCamps )
				planning |= PlanCamps( settings, backend, forest, viewerMeters );
			if ( DevToolsSettings.MapPois )
				planning |= PlanPois( settings, backend, forest, viewerMeters );
			if ( DevToolsSettings.MapPois || DevToolsSettings.MapLevite )
				planning |= PlanChunks( manager, settings, backend, forest, viewerMeters );
		}

		Planning = planning;

		if ( Time.NowDouble < _nextRefresh )
			return;
		_nextRefresh = Time.NowDouble + LiveRefreshSeconds;

		RefillLive( scene, viewerMeters );
		RefillSites( havePlanning ? settings : null, backend, forest, viewerMeters );
		Version++;
	}

	static void ClearLists()
	{
		var any = false;
		foreach ( var list in Lists )
		{
			any |= list.Count > 0;
			list.Clear();
		}

		Planning = false;
		if ( any )
			Version++;
	}

	static void ResetWorld( TerrainPreviewSettings settings )
	{
		_settings = settings;
		CampCells.Clear();
		PoiCells.Clear();
		LeviteChunks.Clear();
		LandmarkChunks.Clear();
		_chunksDone = false;

		CampRows.Clear();
		foreach ( TerrainPreviewBiomeId biome in Enum.GetValues<TerrainPreviewBiomeId>() )
		{
			if ( biome is TerrainPreviewBiomeId.None or TerrainPreviewBiomeId.Water )
				continue;
			foreach ( var entry in BiomePopulationCatalog.GetEntries( biome ) )
			{
				if ( entry.CampId is null || !EnemyCampCatalog.TryGet( entry.CampId, out var camp ) )
					continue;
				CampRows.Add( new CampRow( biome, entry, camp ) );
			}
		}

		LandmarkNames.Clear();
		foreach ( var landmark in PoiCatalog.Landmarks )
		{
			if ( !string.IsNullOrWhiteSpace( landmark.Id ) )
				LandmarkNames[landmark.Id] = string.IsNullOrWhiteSpace( landmark.DisplayName ) ? landmark.Id : landmark.DisplayName;
		}
	}

	static bool OverBudget => PlanClock.Elapsed.TotalMilliseconds > PlanBudgetMs;

	// ---- Live creatures --------------------------------------------------------------------------------------------

	static void RefillLive( Scene scene, Vector2 viewer )
	{
		var ferals = Lists[(int)Slot.Feral];
		var animals = Lists[(int)Slot.Animal];
		ferals.Clear();
		animals.Clear();
		if ( !DevToolsSettings.MapFerals && !DevToolsSettings.MapAnimals )
			return;

		// Animals carry an EntityVitals too (their health), so they are taken out of the feral pass by their root.
		AnimalRoots.Clear();
		SortScratch.Clear();
		foreach ( var animal in scene.GetAllComponents<AnimalBrain>() )
		{
			if ( animal is null || !animal.IsValid() )
				continue;
			AnimalRoots.Add( animal.GameObject );
			if ( animal.Vitals is { } vitals && vitals.IsValid() )
			{
				AnimalRoots.Add( vitals.GameObject );
				// Health is the host's (not synced): only the host can tell a dead one.
				if ( !vitals.IsProxy && vitals.IsDead )
					continue;
			}

			if ( DevToolsSettings.MapAnimals )
				AddSorted( animal.WorldPosition, viewer, null );
		}

		TakeNearest( animals, MaxLive );

		if ( !DevToolsSettings.MapFerals )
			return;

		SortScratch.Clear();
		foreach ( var vitals in scene.GetAllComponents<EntityVitals>() )
		{
			if ( vitals is null || !vitals.IsValid() || AnimalRoots.Contains( vitals.GameObject ) )
				continue;
			if ( !vitals.IsProxy && vitals.IsDead )
				continue;
			// The synced type, not Kind (Kind is set on the host at spawn and not synced).
			if ( EntityArchetype.Get( vitals.EnemyType ).Kind != EntityKind.Feral )
				continue;
			AddSorted( vitals.WorldPosition, viewer, null );
		}

		TakeNearest( ferals, MaxLive );
	}

	static void AddSorted( Vector3 worldPosition, Vector2 viewer, string label )
	{
		var meters = TerrainWorldUnits.EngineToMeters( worldPosition );
		AddSorted( new Vector2( meters.x, meters.y ), viewer, label );
	}

	static void AddSorted( Vector2 meters, Vector2 viewer, string label )
		=> SortScratch.Add( ((meters - viewer).LengthSquared, new Marker { Meters = meters, Label = label }) );

	/// <summary>The nearest <paramref name="max"/> of <see cref="SortScratch"/> into <paramref name="into"/>.</summary>
	static void TakeNearest( List<Marker> into, int max )
	{
		SortScratch.Sort( static ( a, b ) => a.DistSq.CompareTo( b.DistSq ) );
		var count = Math.Min( max, SortScratch.Count );
		for ( var i = 0; i < count; i++ )
			into.Add( SortScratch[i].Marker );
		SortScratch.Clear();
	}

	// ---- Seeded sites ----------------------------------------------------------------------------------------------

	/// <summary>Plan camp cells within reach until the frame's budget runs out. True while cells are left.</summary>
	static bool PlanCamps( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, in TerrainVegetationScatter.ForestPatchField forest, Vector2 viewer )
	{
		for ( var r = 0; r < CampRows.Count; r++ )
		{
			var row = CampRows[r];
			var spacing = Math.Clamp( row.Entry.SpacingMeters, 64f, 4000f );
			GetCellRange( viewer, SiteRadiusMeters, spacing, out var loX, out var hiX, out var loY, out var hiY );
			for ( var cy = loY; cy <= hiY; cy++ )
			{
				for ( var cx = loX; cx <= hiX; cx++ )
				{
					var key = (r, cx, cy);
					if ( CampCells.ContainsKey( key ) )
						continue;
					if ( OverBudget )
						return true;

					Marker? planned = null;
					if ( EnemyCampSites.TryPlanSite( settings, backend, settings.WorldSeed, row.Entry, row.Biome, forest, cx, cy, out var site ) )
					{
						var layout = EnemyCampSites.ResolveLayout( row.Camp, row.Entry, settings.WorldSeed, cx, cy, out _, out var wallMap );
						var name = string.IsNullOrWhiteSpace( layout.DisplayName ) ? layout.Id : layout.DisplayName;
						planned = new Marker { Meters = new Vector2( site.X, site.Y ), Label = wallMap ? $"{name} (wall map)" : name };
					}

					CampCells[key] = planned;
				}
			}
		}

		return false;
	}

	/// <summary>Plan structure POI cells within reach until the frame's budget runs out. True while cells are left.</summary>
	static bool PlanPois( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, in TerrainVegetationScatter.ForestPatchField forest, Vector2 viewer )
	{
		var rows = PoiCatalog.Structures;
		for ( var r = 0; r < rows.Count; r++ )
		{
			var row = rows[r];
			var spacing = Math.Clamp( row.SpacingMeters, 64f, 4000f );
			GetCellRange( viewer, SiteRadiusMeters, spacing, out var loX, out var hiX, out var loY, out var hiY );
			for ( var cy = loY; cy <= hiY; cy++ )
			{
				for ( var cx = loX; cx <= hiX; cx++ )
				{
					var key = (r, cx, cy);
					if ( PoiCells.ContainsKey( key ) )
						continue;
					if ( OverBudget )
						return true;

					Marker? planned = null;
					if ( PoiSites.TryPlanSite( settings, backend, settings.WorldSeed, row, forest, cx, cy, out var site ) )
					{
						var name = string.IsNullOrWhiteSpace( row.DisplayName ) ? row.Id : row.DisplayName;
						planned = new Marker { Meters = new Vector2( site.X, site.Y ), Label = $"{name} ({site.LayoutId})" };
					}

					PoiCells[key] = planned;
				}
			}
		}

		return false;
	}

	/// <summary>
	/// Plan the scatter kinds (levite veins, landmark POIs) one terrain chunk at a time, nearest ring first, until the frame's
	/// budget runs out. True while chunks are left. Each kind's chunks are cached apart, so turning one switch on later still
	/// plans it.
	/// </summary>
	static bool PlanChunks( TerrainWorldManager manager, TerrainPreviewSettings settings, ITerrainPreviewBackend backend, in TerrainVegetationScatter.ForestPatchField forest, Vector2 viewer )
	{
		if ( !manager.TryGetDevMapClusters( out var levite, out var landmarks ) )
			return false;

		var chunkSize = manager.DevMapChunkSizeMeters;
		_chunkSize = chunkSize;
		var worldRadius = settings.TotalWorldRadiusMeters;
		var center = TerrainChunkStreaming.WorldToChunkCoord( viewer.x, viewer.y, worldRadius, chunkSize );
		var wantLevite = DevToolsSettings.MapLevite;
		var wantLandmarks = DevToolsSettings.MapPois && landmarks is { Length: > 0 };
		// Landmark POIs are planned out to the camp / POI reach, levite veins to their own (shorter) one.
		var rings = (int)MathF.Ceiling( (wantLandmarks ? SiteRadiusMeters : LeviteRadiusMeters) / chunkSize );
		var leviteRings = (int)MathF.Ceiling( LeviteRadiusMeters / chunkSize );
		// Everything in reach of this chunk is planned already: skip the ~16 000 lookups until the viewer changes chunk.
		var doneKey = (center.X, center.Y, wantLevite, wantLandmarks);
		if ( _chunksDone && _chunksDoneKey == doneKey )
			return false;

		for ( var ring = 0; ring <= rings; ring++ )
		{
			// Walk only this ring's border: the top and bottom rows, then the two sides between them.
			var side = ring == 0 ? 1 : 2 * ring + 1;
			var cellsOnRing = ring == 0 ? 1 : 8 * ring;
			for ( var i = 0; i < cellsOnRing; i++ )
			{
				int dx, dy;
				if ( ring == 0 )
					(dx, dy) = (0, 0);
				else if ( i < side )
					(dx, dy) = (i - ring, -ring);
				else if ( i < 2 * side )
					(dx, dy) = (i - side - ring, ring);
				else
				{
					var k = i - 2 * side;   // 0 .. 2 * (side - 2) - 1
					var rows = side - 2;
					(dx, dy) = (k < rows ? -ring : ring, (k % rows) - ring + 1);
				}

				var key = (center.X + dx, center.Y + dy);
				var doLevite = wantLevite && ring <= leviteRings && !LeviteChunks.ContainsKey( key );
				var doLandmarks = wantLandmarks && !LandmarkChunks.ContainsKey( key );
				if ( !doLevite && !doLandmarks )
					continue;
				if ( OverBudget )
					return true;

				if ( doLevite )
					LeviteChunks[key] = PlanChunk( settings, backend, levite, forest, key.Item1, key.Item2, chunkSize );
				if ( doLandmarks )
					LandmarkChunks[key] = PlanChunk( settings, backend, landmarks, forest, key.Item1, key.Item2, chunkSize );
			}
		}

		_chunksDone = true;
		_chunksDoneKey = doneKey;
		return false;
	}

	static bool _chunksDone;
	static (int X, int Y, bool Levite, bool Landmarks) _chunksDoneKey;

	static readonly (Vector2 Meters, string Kind)[] NoCentres = Array.Empty<(Vector2, string)>();

	static (Vector2 Meters, string Kind)[] PlanChunk( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, TerrainVegetationScatter.PropClusterOptions[] clusters, in TerrainVegetationScatter.ForestPatchField forest, int chunkX, int chunkY, float chunkSize )
	{
		ChunkScratch.Clear();
		TerrainVegetationScatter.FindClusterCentersInChunk( settings, backend, clusters, forest, chunkX, chunkY, chunkSize, ChunkScratch );
		return ChunkScratch.Count == 0 ? NoCentres : ChunkScratch.ToArray();
	}

	static void GetCellRange( Vector2 viewer, float radius, float spacing, out int loX, out int hiX, out int loY, out int hiY )
	{
		loX = (int)MathF.Floor( (viewer.x - radius) / spacing );
		hiX = (int)MathF.Floor( (viewer.x + radius) / spacing );
		loY = (int)MathF.Floor( (viewer.y - radius) / spacing );
		hiY = (int)MathF.Floor( (viewer.y + radius) / spacing );
	}

	/// <summary>The cached sites within reach, nearest <see cref="MaxSites"/> per kind; far cached cells are let go.</summary>
	static void RefillSites( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, in TerrainVegetationScatter.ForestPatchField forest, Vector2 viewer )
	{
		for ( var s = (int)Slot.Camp; s < SlotCount; s++ )
			Lists[s].Clear();
		if ( settings is null )
			return;

		var siteSq = SiteRadiusMeters * SiteRadiusMeters;
		var leviteSq = LeviteRadiusMeters * LeviteRadiusMeters;

		if ( DevToolsSettings.MapCamps )
		{
			foreach ( var planned in CampCells.Values )
			{
				if ( planned is { } m && (m.Meters - viewer).LengthSquared <= siteSq )
					AddSorted( m.Meters, viewer, m.Label );
			}

			TakeNearest( Lists[(int)Slot.Camp], MaxSites );
		}

		if ( DevToolsSettings.MapPois )
		{
			foreach ( var planned in PoiCells.Values )
			{
				if ( planned is { } m && (m.Meters - viewer).LengthSquared <= siteSq )
					AddSorted( m.Meters, viewer, m.Label );
			}

			foreach ( var centres in LandmarkChunks.Values )
			{
				foreach ( var (meters, kind) in centres )
				{
					if ( (meters - viewer).LengthSquared <= siteSq )
						AddSorted( meters, viewer, LandmarkNames.TryGetValue( kind ?? "", out var name ) ? name : kind );
				}
			}

			TakeNearest( Lists[(int)Slot.Poi], MaxSites );

			// The fixed boss spots: planned for the whole world once per load (BossSites caches them), every one shown.
			foreach ( var spot in BossSites.GetSpots( settings, backend, forest ) )
			{
				var name = BossCatalog.TryGet( spot.BossId, out var boss ) && !string.IsNullOrWhiteSpace( boss.DisplayName ) ? boss.DisplayName : spot.BossId;
				Lists[(int)Slot.Boss].Add( new Marker { Meters = new Vector2( spot.X, spot.Y ), Label = $"Boss: {name}" } );
			}
		}

		if ( DevToolsSettings.MapLevite )
		{
			foreach ( var centres in LeviteChunks.Values )
			{
				foreach ( var (meters, _) in centres )
				{
					if ( (meters - viewer).LengthSquared <= leviteSq )
						AddSorted( meters, viewer, null );
				}
			}

			TakeNearest( Lists[(int)Slot.Levite], MaxSites );
		}

		PruneFar( viewer );
	}

	/// <summary>Keep the caches to one and a half times the reach, so a long trip does not grow them without end.</summary>
	static void PruneFar( Vector2 viewer )
	{
		// A full 4 km disc of 64 m chunks is ~12 000 landmark entries plus ~3 900 levite ones.
		const int pruneAbove = 40000;
		if ( CampCells.Count + PoiCells.Count + LeviteChunks.Count + LandmarkChunks.Count < pruneAbove || _settings is null )
			return;

		var keepSq = 2.25f * SiteRadiusMeters * SiteRadiusMeters;
		PruneCells( CampCells, viewer, keepSq, r => r < CampRows.Count ? CampRows[r].Entry.SpacingMeters : 0f );
		var structures = PoiCatalog.Structures;
		PruneCells( PoiCells, viewer, keepSq, r => r < structures.Count ? structures[r].SpacingMeters : 0f );
		// Chunk keys: compare the chunk's corner (a chunk is small next to the keep radius).
		var worldRadius = _settings.TotalWorldRadiusMeters;
		_chunksDone = false;
		PruneChunks( LeviteChunks, viewer, keepSq, worldRadius, _chunkSize );
		PruneChunks( LandmarkChunks, viewer, keepSq, worldRadius, _chunkSize );
	}

	static readonly List<(int, int, int)> CellDrop = new();
	static readonly List<(int, int)> ChunkDrop = new();

	static void PruneCells( Dictionary<(int Row, int X, int Y), Marker?> cells, Vector2 viewer, float keepSq, Func<int, float> spacingOfRow )
	{
		// Measured from the cell's centre, so an empty cell near the viewer is kept like a full one (no re-planning churn).
		CellDrop.Clear();
		foreach ( var key in cells.Keys )
		{
			var spacing = Math.Clamp( spacingOfRow( key.Row ), 64f, 4000f );
			var centre = new Vector2( (key.X + 0.5f) * spacing, (key.Y + 0.5f) * spacing );
			if ( (centre - viewer).LengthSquared > keepSq )
				CellDrop.Add( key );
		}

		foreach ( var key in CellDrop )
			cells.Remove( key );
		CellDrop.Clear();
	}

	static void PruneChunks( Dictionary<(int X, int Y), (Vector2 Meters, string Kind)[]> chunks, Vector2 viewer, float keepSq, float worldRadius, float chunkSize )
	{
		ChunkDrop.Clear();
		foreach ( var key in chunks.Keys )
		{
			var corner = new Vector2( -worldRadius + (key.X * chunkSize), -worldRadius + (key.Y * chunkSize) );
			if ( (corner - viewer).LengthSquared > keepSq )
				ChunkDrop.Add( key );
		}

		foreach ( var key in ChunkDrop )
			chunks.Remove( key );
		ChunkDrop.Clear();
	}
}
