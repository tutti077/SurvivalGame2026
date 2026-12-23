namespace Survival;

/// <summary>
/// What the dev map markers (<see cref="DevMapMarkers"/>, Mark 2026-12-23: "a way for me to toggle on the location on the map
/// of: Ferals, animals, scav camps, pois, bismuth spawns") plan the seeded sites with: this world's settings, sampler, Clover
/// Hills forest field and chunk size, plus the scatter kinds of the levite veins and the landmark POIs (crashed pods). Built
/// once per world load. Read-only: nothing is spawned.
/// </summary>
public sealed partial class TerrainWorldManager
{
	TerrainPreviewSettings _devMapClustersSettings;
	TerrainVegetationScatter.PropClusterOptions[] _devMapLeviteClusters;
	TerrainVegetationScatter.PropClusterOptions[] _devMapLandmarkClusters;

	/// <summary>Terrain chunk edge (m) the scatter plans its cluster cells on.</summary>
	internal float DevMapChunkSizeMeters => Math.Max( 32f, ChunkSizeMeters );

	/// <summary>
	/// The levite vein kind (the <c>levite</c> label only: the rocks and pebbles round a vein share its centre) and the landmark
	/// kinds of every biome, for <see cref="TerrainVegetationScatter.FindClusterCentersInChunk"/>. False until a world is loaded.
	/// </summary>
	internal bool TryGetDevMapClusters(
		out TerrainVegetationScatter.PropClusterOptions[] levite,
		out TerrainVegetationScatter.PropClusterOptions[] landmarks )
	{
		levite = null;
		landmarks = null;
		if ( _loadSettings is null || _backend is null )
			return false;

		if ( _devMapLeviteClusters is null || !ReferenceEquals( _devMapClustersSettings, _loadSettings ) )
		{
			_devMapLeviteClusters = BuildLeviteClusters().Where( c => string.Equals( c.KindLabel, "levite", StringComparison.OrdinalIgnoreCase ) ).ToArray();
			_devMapLandmarkClusters = BuildPoiClusters();
			_devMapClustersSettings = _loadSettings;
		}

		levite = _devMapLeviteClusters;
		landmarks = _devMapLandmarkClusters;
		return true;
	}
}
