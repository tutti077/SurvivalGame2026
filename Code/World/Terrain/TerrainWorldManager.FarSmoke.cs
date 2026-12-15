using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Smoke columns seen from far off (Mark 2026-11-23: "make an LOD of the smoke poi so that we can see it from 1000m away",
/// then "make the LOD smoke stack move even from far away. When it comes in range dont make it just pop in, make it fade in").
/// <para>A far-ring landmark whose prefab carries a <see cref="SmokeColumn"/> (the crashed pod) is planned by the far-tree
/// ring like a spire, but it draws no model there: while its chunk is inside Far Trees - Range and its real object does not
/// stand yet, a bare object with only the column stands at the site - the prefab's own column, copied property for
/// property, with Fade In on. The column is a function of its position and the scene clock, so when the real pod arrives
/// (Tree Objects Range) its column is already the same column and the stand-in is simply removed.</para>
/// <para>Sites come with the chunk's far plan (<see cref="BuildFarBatches"/>); the stand-ins follow the ring's own rebuild
/// (<see cref="BuildFarCommandList"/>), so nothing here runs per frame. Local on every machine, never saved or networked.</para>
/// <para>SMOKE IN FRONT OF THE RING (Mark 2026-12-15: "we can see objects through it but like TOO clearly through it like i
/// have some ir vision"). The ring is drawn after the fog pass, which comes after every translucent, so its trees were
/// painted straight over any smoke in front of them: behind a column the far forest stood crisp and unsmoked while the
/// ground around it was veiled. Every frame the columns nearest the camera (<see cref="FarSmokeOcclusionColumns"/>) hand
/// their puffs, as drawn, to one small buffer that the ring's draws read (<c>RingSmokeData</c>, with <c>RingSmoke</c> 1 on
/// the ring's attributes only), and pixel_lit.shader screens a ring tree's pixel out by the share of it the puffs in
/// front would have covered: the smoke drawn over the ground behind it shows there instead.</para>
/// </summary>
public sealed partial class TerrainWorldManager
{
	/// <summary>One smoke site of a far chunk: the landmark's prefab and where it stands (engine units).</summary>
	readonly record struct FarSmokeSite( string PrefabPath, Transform Transform );

	readonly Dictionary<TerrainChunkCoord, List<FarSmokeSite>> _farSmokeSites = new();
	readonly Dictionary<TerrainChunkCoord, List<GameObject>> _farSmokeObjects = new();
	readonly HashSet<TerrainChunkCoord> _farSmokeWanted = new();
	readonly List<TerrainChunkCoord> _farSmokeScratch = new();
	/// <summary>Columns whose puffs the ring screens its trees behind: the nearest ones (crashed pods are a few per km²).</summary>
	const int FarSmokeOcclusionColumns = 6;
	/// <summary>Puff entries a column may use in the buffer (Smoke Column - Puffs is at most 80).</summary>
	const int FarSmokeOcclusionMaxPuffs = 80;
	/// <summary>pixel_lit.shader's RING_SMOKE_* limits must match these two.</summary>
	const int FarSmokeOcclusionCapacity = 1 + (FarSmokeOcclusionColumns * (2 + (FarSmokeOcclusionMaxPuffs * 2)));

	GpuBuffer<Vector4> _farSmokeOcclusionBuffer;
	readonly Vector4[] _farSmokeOcclusionData = new Vector4[FarSmokeOcclusionCapacity];
	readonly List<(float DistSq, SmokeColumn Column)> _farSmokeOcclusionPick = new();
	int _farSmokeOcclusionColumnsSent = -1;

	/// <summary>Prefab path → its column template, or null when the prefab has none. Resolved once per prefab.</summary>
	readonly Dictionary<string, SmokeColumn> _farSmokeTemplates = new( StringComparer.OrdinalIgnoreCase );

	SmokeColumn FarSmokeTemplate( string prefabPath )
	{
		if ( string.IsNullOrEmpty( prefabPath ) )
			return null;
		if ( _farSmokeTemplates.TryGetValue( prefabPath, out var cached ) )
			return cached;
		var template = GameObject.GetPrefab( prefabPath );
		var column = template is not null && template.IsValid
			? template.Components.Get<SmokeColumn>( FindMode.EverythingInSelfAndDescendants )
			: null;
		_farSmokeTemplates[prefabPath] = column;
		return column;
	}

	bool IsFarSmokePrefab( string prefabPath ) => FarSmokeTemplate( prefabPath ) is not null;

	/// <summary>A chunk's far plan landed (or left): remember its smoke sites.</summary>
	void SetFarSmokeSites( TerrainChunkCoord coord, List<FarSmokeSite> sites )
	{
		if ( sites is { Count: > 0 } )
		{
			_farSmokeSites[coord] = sites;
			return;
		}
		if ( _farSmokeSites.Remove( coord ) )
			DestroyFarSmoke( coord );
	}

	/// <summary>The ring's rebuild found this chunk in range without its real objects: its columns should stand.</summary>
	void WantFarSmoke( TerrainChunkCoord coord )
	{
		if ( _farSmokeSites.ContainsKey( coord ) )
			_farSmokeWanted.Add( coord );
	}

	/// <summary>End of the ring's rebuild: stand the wanted columns, remove the rest.</summary>
	void SyncFarSmoke()
	{
		if ( _farSmokeObjects.Count > 0 )
		{
			_farSmokeScratch.Clear();
			foreach ( var coord in _farSmokeObjects.Keys )
			{
				if ( !_farSmokeWanted.Contains( coord ) )
					_farSmokeScratch.Add( coord );
			}
			foreach ( var coord in _farSmokeScratch )
				DestroyFarSmoke( coord );
		}

		foreach ( var coord in _farSmokeWanted )
		{
			if ( _farSmokeObjects.ContainsKey( coord ) || !_farSmokeSites.TryGetValue( coord, out var sites ) )
				continue;
			var objects = new List<GameObject>( sites.Count );
			foreach ( var site in sites )
			{
				var source = FarSmokeTemplate( site.PrefabPath );
				if ( source is null )
					continue;
				var go = new GameObject( true, "far_smoke" );
				go.NetworkMode = NetworkMode.Never;
				go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				go.WorldPosition = site.Transform.Position;
				go.WorldRotation = site.Transform.Rotation;
				var column = go.Components.Create<SmokeColumn>( false );
				column.OriginMeters = source.OriginMeters;
				column.HeightMeters = source.HeightMeters;
				column.RiseSeconds = source.RiseSeconds;
				column.PuffCount = source.PuffCount;
				column.BaseDiameterMeters = source.BaseDiameterMeters;
				column.TopDiameterMeters = source.TopDiameterMeters;
				column.LeanMeters = source.LeanMeters;
				column.WanderMeters = source.WanderMeters;
				column.Opacity = source.Opacity;
				column.FootTint = source.FootTint;
				column.TopTint = source.TopTint;
				column.StopWhenMinedOut = false;
				column.FadeIn = true;
				column.Enabled = true;
				objects.Add( go );
			}
			_farSmokeObjects[coord] = objects;
		}
		_farSmokeWanted.Clear();
	}

	void DestroyFarSmoke( TerrainChunkCoord coord )
	{
		if ( !_farSmokeObjects.Remove( coord, out var objects ) )
			return;
		foreach ( var go in objects )
		{
			if ( go.IsValid() )
				go.Destroy();
		}
	}

	/// <summary>The buffer the ring's draws read; made once, so the attributes that hold it never change.</summary>
	GpuBuffer<Vector4> FarSmokeOcclusionBuffer
	{
		get
		{
			if ( _farSmokeOcclusionBuffer is null )
			{
				_farSmokeOcclusionBuffer = new GpuBuffer<Vector4>( FarSmokeOcclusionCapacity );
				_farSmokeOcclusionData[0] = Vector4.Zero;
				_farSmokeOcclusionBuffer.SetData( _farSmokeOcclusionData.AsSpan() );
				_farSmokeOcclusionColumnsSent = 0;
				// bound scene-wide too, so every pixel_lit draw in the world has it (only the ring's read it: RingSmoke 1)
				Scene.RenderAttributes.Set( "RingSmokeData", _farSmokeOcclusionBuffer );
			}
			return _farSmokeOcclusionBuffer;
		}
	}

	/// <summary>
	/// Per frame while the ring is up: the puffs of the columns nearest the camera, out to the ring's range, into the
	/// buffer. A handful of registered columns, no scene query; nothing is uploaded while there is no column near.
	/// </summary>
	void TickFarSmokeOcclusion( Vector3 cameraEngine )
	{
		var range = TerrainWorldUnits.MetersToEngine( Math.Max( 600f, VegetationFarCardRangeMeters ) + 200f );
		_farSmokeOcclusionPick.Clear();
		foreach ( var column in SmokeColumn.Live )
		{
			if ( column is null || !column.IsValid() || !column.Active )
				continue;
			var d = (column.FootPosition - cameraEngine).WithZ( 0f ).LengthSquared;
			if ( d <= range * range )
				_farSmokeOcclusionPick.Add( (d, column) );
		}

		var columns = 0;
		if ( _farSmokeOcclusionPick.Count > 0 )
		{
			_farSmokeOcclusionPick.Sort( ( a, b ) => a.DistSq.CompareTo( b.DistSq ) );
			var at = 1;
			for ( var k = 0; k < _farSmokeOcclusionPick.Count && columns < FarSmokeOcclusionColumns; k++ )
			{
				var written = _farSmokeOcclusionPick[k].Column.WriteRingOcclusion( _farSmokeOcclusionData, at );
				if ( written <= 0 )
					continue;
				at += written;
				columns++;
			}
			_farSmokeOcclusionPick.Clear();
		}

		if ( columns == 0 && _farSmokeOcclusionColumnsSent == 0 )
			return;
		_farSmokeOcclusionData[0] = new Vector4( columns, 0f, 0f, 0f );
		FarSmokeOcclusionBuffer.SetData( _farSmokeOcclusionData.AsSpan() );
		_farSmokeOcclusionColumnsSent = columns;
	}

	void ClearFarSmoke()
	{
		foreach ( var objects in _farSmokeObjects.Values )
		{
			foreach ( var go in objects )
			{
				if ( go.IsValid() )
					go.Destroy();
			}
		}
		_farSmokeObjects.Clear();
		_farSmokeSites.Clear();
		_farSmokeWanted.Clear();
	}
}
