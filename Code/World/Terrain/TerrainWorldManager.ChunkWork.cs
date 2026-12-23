using System;
using System.Diagnostics;

namespace Survival;

/// <summary>
/// Chunk scatter work spread over frames (2026-12-23 perf pass). After a camera jump (teleport, respawn, a perf_suite row
/// change) <see cref="QueueStaleChunkReloads"/> used to plant and populate every chunk round the new spot in one frame:
/// 89 ms in the stale pass, 137 ms for the manager update, one chunk's creature population alone up to 80 ms (perf_watch).
/// A per-frame budget on the pass itself was tried and removed: the full pass over ~350 chunks then re-ran every frame
/// while flying (7.2 -> 13.9 ms at 55 m/s). So the pass only decides what a chunk needs and queues it; this drain runs the
/// queued jobs nearest first within <see cref="ChunkWorkBudgetMs"/>, at least one a frame, one creature population a frame.
/// Ordinary flying queues a few jobs per chunk crossing, which all fit the budget and still land in the same frame.
/// </summary>
public sealed partial class TerrainWorldManager
{
	[Property, Group( "Chunks" ), Title( "Chunk Scatter Budget (ms)" ), Range( 0f, 20f ), Step( 0.5f ),
	 Description( "Main-thread time per frame for queued chunk scatter (vegetation, trees, props, creatures). The nearest chunk goes first and at least one job runs a frame. 0 = run it all in the frame that asks (the old one-frame hitch after a teleport)." )]
	public float ChunkWorkBudgetMs { get; set; } = 3f;

	enum ChunkWorkKind : byte { Vegetation, SmallVegetation, LargeTrees, Props, Population }

	struct ChunkWork
	{
		public TerrainChunkCoord Coord;
		public ChunkWorkKind Kind;
		public int DesiredVerts;
		/// <summary>Distance when queued (the order key), and the population distance for a Population job.</summary>
		public float DistanceMeters;
	}

	readonly List<ChunkWork> _chunkWork = new();
	readonly HashSet<(TerrainChunkCoord, ChunkWorkKind)> _chunkWorkKeys = new();
	bool _chunkWorkSortDirty;
	TerrainPreviewSettings _chunkWorkSettings;

	/// <summary>Queued chunk scatter jobs (readout).</summary>
	public int ChunkWorkPending => _chunkWork.Count;

	/// <summary>
	/// What a loaded, needed chunk still lacks at this distance (vegetation, saplings, tree objects, props, creatures):
	/// queued for <see cref="TickChunkWork"/>, or run now when the budget is 0. The tree hand-back stays immediate (cheap).
	/// </summary>
	void EvaluateChunkScatterWork( LoadedChunk entry, TerrainPreviewSettings settings, int desiredVerts, bool wantVegetation,
		float distance, float hostDistance, float chunkSize )
	{
		if ( wantVegetation && !entry.HasVegetation )
			RunOrQueueChunkWork( entry, settings, ChunkWorkKind.Vegetation, desiredVerts, distance );
		else if ( !_vegetationHidden && entry.HasVegetation && !entry.HasSmallVegetation && WantsSaplings( entry.HasLargeTrees, distance, chunkSize ) )
			RunOrQueueChunkWork( entry, settings, ChunkWorkKind.SmallVegetation, desiredVerts, distance );

		if ( !_vegetationHidden && entry.HasVegetation )
		{
			// Tree objects follow the camera: plant them when the chunk comes inside Tree Objects Range, hand
			// them back to the far ring (overlap, then destroy) once it is a chunk past it.
			if ( !entry.HasLargeTrees && !entry.TreesLeaving && distance <= VegetationObjectRangeMeters )
				RunOrQueueChunkWork( entry, settings, ChunkWorkKind.LargeTrees, desiredVerts, distance );
			else if ( entry.HasLargeTrees && !entry.TreesLeaving && distance > VegetationObjectRangeMeters + chunkSize )
				BeginTreesLeaving( entry );
			else if ( entry.TreesLeaving && distance <= VegetationObjectRangeMeters )
				entry.TreesLeaving = false;   // came straight back: the objects never went

			// Rocks and sticks are what a remote player mines and picks: their whole ground gets them.
			if ( !entry.HasProps && (distance <= VegetationPropRangeMeters || entry.RemoteGround) )
				RunOrQueueChunkWork( entry, settings, ChunkWorkKind.Props, desiredVerts, distance );
		}

		var populationDistance = PopulationDistance( entry.Coord, hostDistance );
		if ( ShouldScatterEntityPopulation( desiredVerts, populationDistance, chunkSize ) && !entry.HasEntityPopulation )
			RunOrQueueChunkWork( entry, settings, ChunkWorkKind.Population, desiredVerts, populationDistance );
	}

	void RunOrQueueChunkWork( LoadedChunk entry, TerrainPreviewSettings settings, ChunkWorkKind kind, int desiredVerts, float distance )
	{
		var job = new ChunkWork { Coord = entry.Coord, Kind = kind, DesiredVerts = desiredVerts, DistanceMeters = distance };
		if ( ChunkWorkBudgetMs <= 0f )
		{
			RunChunkWork( entry, settings, job );
			return;
		}

		if ( !_chunkWorkKeys.Add( (entry.Coord, kind) ) )
			return;
		_chunkWork.Add( job );
		_chunkWorkSettings = settings;
		_chunkWorkSortDirty = true;
	}

	/// <summary>Each frame, after the stale pass: run queued scatter jobs nearest first within the budget.</summary>
	void TickChunkWork()
	{
		if ( _chunkWork.Count == 0 || _isWorldLoading )
			return;

		if ( _chunkWorkSortDirty )
		{
			_chunkWork.Sort( static ( a, b ) => a.DistanceMeters.CompareTo( b.DistanceMeters ) );
			_chunkWorkSortDirty = false;
		}

		var settings = _chunkWorkSettings ?? BuildGenerationSettings();
		var chunkSize = Math.Max( 32f, ChunkSizeMeters );
		var budget = Math.Max( 0.1, ChunkWorkBudgetMs );
		var sw = Stopwatch.StartNew();
		var done = 0;
		var populated = false;
		var i = 0;
		for ( ; i < _chunkWork.Count; i++ )
		{
			if ( done > 0 && sw.Elapsed.TotalMilliseconds >= budget )
				break;

			var job = _chunkWork[i];
			if ( job.Kind == ChunkWorkKind.Population && populated )
			{
				// One creature population a frame (one chunk reached 80 ms): leave it at the front for next frame.
				break;
			}

			_chunkWorkKeys.Remove( (job.Coord, job.Kind) );
			if ( !_loaded.TryGetValue( job.Coord, out var entry ) || !ChunkWorkStillValid( entry ) )
				continue;

			RunChunkWork( entry, settings, job );
			done++;
			if ( job.Kind == ChunkWorkKind.Population )
				populated = true;

			// A chunk that just got its vegetation needs its trees / props / saplings decided now, not at the next
			// chunk crossing (the pass that queued it ran before it had any).
			if ( job.Kind == ChunkWorkKind.Vegetation && entry.HasVegetation
			     && TryGetStreamTransform( out var streamPosEngine, out _ ) )
			{
				var streamPos = TerrainWorldUnits.EngineToMeters( streamPosEngine );
				var hostDistance = ChunkDistanceMeters( entry.Coord, streamPos, settings.TotalWorldRadiusMeters, chunkSize );
				var distance = AuthorityDistance( entry.Coord, hostDistance );
				EvaluateChunkScatterWork( entry, settings, job.DesiredVerts, wantVegetation: false, distance, hostDistance, chunkSize );
			}
		}

		if ( i > 0 )
			_chunkWork.RemoveRange( 0, Math.Min( i, _chunkWork.Count ) );
		if ( _chunkWork.Count == 0 )
			_chunkWorkSettings = null;
	}

	bool ChunkWorkStillValid( LoadedChunk entry )
		=> entry is not null && !entry.Unloading && entry.GameObject is not null && entry.GameObject.IsValid()
		   && _streamNeeded.Contains( entry.Coord ) && !_unloadQueued.Contains( entry.Coord );

	void RunChunkWork( LoadedChunk entry, TerrainPreviewSettings settings, ChunkWork job )
	{
		switch ( job.Kind )
		{
			case ChunkWorkKind.Vegetation:
				if ( !entry.HasVegetation )
					ScatterVegetationOnChunk( entry, settings, job.DesiredVerts );
				break;
			case ChunkWorkKind.SmallVegetation:
				if ( !_vegetationHidden && entry.HasVegetation && !entry.HasSmallVegetation )
					ScatterSmallVegetationOnChunk( entry, settings );
				break;
			case ChunkWorkKind.LargeTrees:
				if ( !_vegetationHidden && entry.HasVegetation && !entry.HasLargeTrees && !entry.TreesLeaving )
					ScatterLargeTreesOnChunk( entry, settings, job.DesiredVerts );
				break;
			case ChunkWorkKind.Props:
				if ( !_vegetationHidden && entry.HasVegetation && !entry.HasProps )
					ScatterPropsOnChunk( entry, settings, job.DesiredVerts );
				break;
			case ChunkWorkKind.Population:
				if ( !entry.HasEntityPopulation )
					TryPopulateEntitiesOnChunk( entry, settings, job.DistanceMeters, Math.Max( 32f, ChunkSizeMeters ) );
				break;
		}
	}

	void ClearChunkWork()
	{
		_chunkWork.Clear();
		_chunkWorkKeys.Clear();
		_chunkWorkSortDirty = false;
		_chunkWorkSettings = null;
	}
}
