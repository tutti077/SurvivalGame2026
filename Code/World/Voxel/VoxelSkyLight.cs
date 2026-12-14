using System;
using System.Collections.Generic;

namespace Survival;

/// <summary>
/// How much of the sky's light reaches dug ground (Mark 2026-12-02: "when digging underground the world is still fully lit,
/// it should be dark underground because the ground is covering the sun ... if the player digs a deep vertical hole it
/// shouldnt be pitch black at the bottom (unless really really deep), because the atmosphere provides some light").
/// <para>
/// The sun is already shadowed by the dug walls; what lit a tunnel was the sky's ambient fill, which has no occlusion. This
/// is the occlusion: a light walk through the field's <b>dug air</b> (air samples under the generated surface,
/// <see cref="VoxelField.GeneratedTopZ"/>). Every dug air sample next to open air is lit; from there light travels sample by
/// sample. Sideways it is dear (<c>sidewaysCost</c> metres per metre: a tunnel goes dark a few metres in). Up or down it
/// costs as much as the hole is narrow there: a sample with ground on every side within <see cref="EnclosureMeters"/> pays a
/// metre per metre (a 2 m shaft is half as bright 5 m down), one in a wide pit or beside a graded cut pays almost nothing
/// (it sees most of the sky). The cheapest path is the sample's cost; <see cref="Visibility"/> turns it into the share of the
/// sky's light left (tuning: <c>underground.json</c> <c>skyLight</c>, <see cref="UndergroundSkyLightData"/>).
/// </para>
/// <para>
/// The mesher writes 1 − that share on each vertex (<see cref="VoxelMesher.MeshData.SkyDark"/>) and pixel_lit scales the
/// engine's indirect light by it: the darkness comes from the light, never a screen dim (Mark's lighting recipe). Undug
/// ground touches open air and keeps the full sky.
/// </para>
/// <para>
/// Computed once per field geometry version, the first time a mesh build asks (on the build thread, under a lock), never per
/// frame. A recompute that changes the light of samples outside the stroke's own chunks (a tunnel's mouth opened, a shaft
/// broke through) lists those chunks in <see cref="TakeRelitChunks"/> so the chunk set meshes them again.
/// </para>
/// </summary>
public sealed class VoxelSkyLight
{
	/// <summary>How far round a sample (m) the vertical cost looks for ground: walls closer than this narrow the sky.</summary>
	public const float EnclosureMeters = 3f;
	/// <summary>Cost units per cell: a vertical step costs 0..this by enclosure, a sideways step this × sidewaysCost.</summary>
	const int UnitsPerCell = 4;

	readonly VoxelField _field;
	readonly object _lock = new();
	int _version = -1;
	/// <summary>Light cost (units of <see cref="_unitMeters"/>) per dug air sample index; int.MaxValue = dug air out of the light's reach.</summary>
	Dictionary<int, int> _cost = new();
	float _unitMeters = 0.125f;
	/// <summary>Chunks to mesh again, with the light version that relit them.</summary>
	Dictionary<(int X, int Y, int Z), int> _relit = new();

	public VoxelSkyLight( VoxelField field ) => _field = field;

	/// <summary>The light version (field geometry version) the costs were last computed for; -1 = never.</summary>
	public int Version
	{
		get
		{
			lock ( _lock )
				return _version;
		}
	}

	/// <summary>The share of the sky's light (0..1) for a path to the sky this many metres long (cost metres).</summary>
	public static float Visibility( float costMeters )
	{
		if ( costMeters <= 0f )
			return 1f;
		var t = Underground.SkyLight;
		var dark = MathF.Max( 1f, t.DarkMeters );
		if ( costMeters >= dark )
			return 0f;
		var fade = Math.Clamp( (dark - costMeters) / (dark * 0.4f), 0f, 1f );
		return fade / (1f + (costMeters / MathF.Max( 0.1f, t.HalfLightMeters )));
	}

	/// <summary>Bring the light up to the field's geometry and return the version a mesh build is lit with.</summary>
	public int Prepare()
	{
		lock ( _lock )
		{
			Ensure();
			return _version;
		}
	}

	/// <summary>
	/// The cheapest path to the sky (m) from an air sample; 0 for open air, +∞ for solid or unlit dug air. Call
	/// <see cref="Prepare"/> once first (the mesher does): this reads the costs as they are.
	/// </summary>
	public float CostMetersAt( int x, int y, int z )
	{
		var f = _field;
		if ( x < 0 || y < 0 || z < 0 || x >= f.SamplesX || y >= f.SamplesY || z >= f.SamplesZ )
			return float.PositiveInfinity;
		if ( f.Get( x, y, z ) > 0f )
			return float.PositiveInfinity;
		if ( !IsDug( x, y, z ) )
			return 0f;
		lock ( _lock )
			return _cost.TryGetValue( f.Index( x, y, z ), out var c ) && c != int.MaxValue ? c * _unitMeters : float.PositiveInfinity;
	}

	/// <summary>Chunks whose light changed in a recompute and that need meshing again (with that light version); null = none.</summary>
	public Dictionary<(int X, int Y, int Z), int> TakeRelitChunks()
	{
		lock ( _lock )
		{
			if ( _relit.Count == 0 )
				return null;
			var taken = _relit;
			_relit = new();
			return taken;
		}
	}

	/// <summary>Under the column's generated surface (cliffs and ledges included): air there was dug.</summary>
	bool IsDug( int x, int y, int z )
		=> _field.OriginMeters.z + (z * _field.CellMeters) < _field.GeneratedTopZ( x, y ) - 0.01f;

	/// <summary>Callers hold the lock.</summary>
	void Ensure()
	{
		if ( _version == _field.GeometryVersion )
			return;
		var old = _version < 0 ? null : _cost;
		_version = _field.GeometryVersion;
		_cost = Build();
		if ( old is not null )
			NoteChanges( old, _cost );
	}

	/// <summary>
	/// Dial's shortest path over the dug air samples: integer costs (<see cref="UnitsPerCell"/> per cell), buckets up to
	/// <c>darkMeters</c> (past it nothing is lit).
	/// </summary>
	Dictionary<int, int> Build()
	{
		var f = _field;
		var cell = f.CellMeters;
		_unitMeters = cell / UnitsPerCell;
		var t = Underground.SkyLight;
		var side = UnitsPerCell * Math.Max( 1, (int)MathF.Round( t.SidewaysCost ) );
		var maxUnits = (int)MathF.Ceiling( MathF.Max( 1f, t.DarkMeters ) / _unitMeters );
		var reach = Math.Max( 1, (int)MathF.Round( EnclosureMeters / cell ) );
		var diag = Math.Max( 1, (int)MathF.Round( reach * 0.7071f ) );
		var cost = new Dictionary<int, int>();
		var vertical = new Dictionary<int, int>();
		var buckets = new List<int>[maxUnits + 1];
		var sx = f.SamplesX;
		var sy = f.SamplesY;
		var sz = f.SamplesZ;

		// Seed: every dug air sample next to open air, at the cost of that one step
		for ( var y = 0; y < sy; y++ )
		{
			for ( var x = 0; x < sx; x++ )
			{
				if ( !f.MayHaveDugAir( x, y ) )
					continue;   // never written, no generated overhang: solid under its top
				var top = Math.Min( sz - 1, (int)MathF.Ceiling( (f.GeneratedTopZ( x, y ) - f.OriginMeters.z) / cell ) );
				for ( var z = 0; z <= top; z++ )
				{
					if ( f.Get( x, y, z ) > 0f || !IsDug( x, y, z ) )
						continue;
					var best = int.MaxValue;
					if ( IsOpen( x, y, z + 1 ) || IsOpen( x, y, z - 1 ) )
						best = VerticalCost( x, y, z );
					if ( best > side && (IsOpen( x - 1, y, z ) || IsOpen( x + 1, y, z ) || IsOpen( x, y - 1, z ) || IsOpen( x, y + 1, z )) )
						best = side;
					var i = f.Index( x, y, z );
					if ( best > maxUnits )
					{
						cost[i] = int.MaxValue;   // dug air: lit only if a path below reaches it
						continue;
					}
					cost[i] = best;
					(buckets[best] ??= new List<int>()).Add( i );
				}
			}
		}

		var layer = sx * sy;
		for ( var c = 0; c <= maxUnits; c++ )
		{
			var bucket = buckets[c];
			if ( bucket is null )
				continue;
			// A free vertical step lands in this same bucket: the count is read every pass
			for ( var b = 0; b < bucket.Count; b++ )
			{
				var i = bucket[b];
				if ( cost[i] != c )
					continue;   // reached cheaper since
				var z = i / layer;
				var y = (i % layer) / sx;
				var x = i % sx;
				RelaxVertical( x, y, z + 1, c );
				RelaxVertical( x, y, z - 1, c );
				Relax( x - 1, y, z, c + side );
				Relax( x + 1, y, z, c + side );
				Relax( x, y - 1, z, c + side );
				Relax( x, y + 1, z, c + side );
			}
			buckets[c] = null;
		}
		return cost;

		void RelaxVertical( int x, int y, int z, int c )
		{
			if ( z < 0 || z >= sz || f.Get( x, y, z ) > 0f || !IsDug( x, y, z ) )
				return;
			Relax( x, y, z, c + VerticalCost( x, y, z ) );
		}

		void Relax( int x, int y, int z, int c )
		{
			if ( c > maxUnits || x < 0 || y < 0 || z < 0 || x >= sx || y >= sy || z >= sz )
				return;
			if ( f.Get( x, y, z ) > 0f || !IsDug( x, y, z ) )
				return;
			var i = f.Index( x, y, z );
			if ( cost.TryGetValue( i, out var had ) && had <= c )
				return;
			cost[i] = c;
			(buckets[c] ??= new List<int>()).Add( i );
		}

		bool IsOpen( int x, int y, int z )
			=> x >= 0 && y >= 0 && z >= 0 && x < sx && y < sy && z < sz && f.Get( x, y, z ) <= 0f && !IsDug( x, y, z );

		// Ground in 8 directions within EnclosureMeters at this height: all 8 = a full cell's cost, none = free
		int VerticalCost( int x, int y, int z )
		{
			var i = f.Index( x, y, z );
			if ( vertical.TryGetValue( i, out var known ) )
				return known;
			var walls = Wall( x + reach, y ) + Wall( x - reach, y ) + Wall( x, y + reach ) + Wall( x, y - reach )
				+ Wall( x + diag, y + diag ) + Wall( x - diag, y + diag ) + Wall( x + diag, y - diag ) + Wall( x - diag, y - diag );
			var units = (int)MathF.Round( UnitsPerCell * walls / 8f );
			vertical[i] = units;
			return units;

			// Solid anywhere on the line out to that point (outside the field counts as ground: the heightfield is there)
			int Wall( int px, int py )
			{
				for ( var s = 1; s <= reach; s++ )
				{
					var qx = x + ((px - x) * s / reach);
					var qy = y + ((py - y) * s / reach);
					if ( qx < 0 || qy < 0 || qx >= sx || qy >= sy || f.Get( qx, qy, z ) > 0f )
						return 1;
				}
				return 0;
			}
		}
	}

	/// <summary>
	/// Chunks touching a sample whose light share moved by more than a few percent (a sample on a chunk border touches both).
	/// Only samples that were dug air before and after: a sample a stroke itself dug or filled sits in a chunk the stroke
	/// already marked. Callers hold the lock.
	/// </summary>
	void NoteChanges( Dictionary<int, int> old, Dictionary<int, int> now )
	{
		var f = _field;
		var layer = f.SamplesX * f.SamplesY;
		foreach ( var (i, c) in now )
		{
			if ( !old.TryGetValue( i, out var o ) || o == c )
				continue;
			var va = o == int.MaxValue ? 0f : Visibility( o * _unitMeters );
			var vb = c == int.MaxValue ? 0f : Visibility( c * _unitMeters );
			if ( MathF.Abs( va - vb ) < 0.03f )
				continue;
			var z = i / layer;
			var y = (i % layer) / f.SamplesX;
			var x = i % f.SamplesX;
			for ( var dz = -1; dz <= 0; dz++ )
			{
				for ( var dy = -1; dy <= 0; dy++ )
				{
					for ( var dx = -1; dx <= 0; dx++ )
					{
						var cx = x + dx;
						var cy = y + dy;
						var cz = z + dz;
						if ( cx < 0 || cy < 0 || cz < 0 || cx >= f.CellsX || cy >= f.CellsY || cz >= f.CellsZ )
							continue;
						_relit[(cx / VoxelField.ChunkCells, cy / VoxelField.ChunkCells, cz / VoxelField.ChunkCells)] = _version;
					}
				}
			}
		}
	}
}
