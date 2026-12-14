using System;
using System.Collections.Generic;
using System.Diagnostics;
using Sandbox;

namespace Survival;

/// <summary>
/// The scavs' way in to a player under the ground (Mark 2026-12-02: "If theres no walking path from the feral spawn to the
/// player base (because its underground) then I want the scavs to pathfind the easiest route in, and dig a hole. I dont
/// want random holes everywhere so path finding through dirt should be the most expensive"). A cheapest-route search over
/// a 1 m grid of the ground around the player, run outward FROM the player until it reaches the scav (when the scav is
/// itself underground) or any spot on the open surface (priced by the straight walk from the scav to it).
/// <para>
/// A node is where feet stand: its foot and head cells (2 m) are walked through, the cell under it must be ground. A step is
/// one of the 8 horizontal neighbours, level or one cell up / down (a ramp of at most 45°). Walking costs
/// <see cref="Tuning.WalkCostPerMeter"/> a metre through air — an existing tunnel, cave or loot room is nearly free — and
/// every solid cell the step enters costs <see cref="Tuning.DirtCostPerCell"/> (topsoil) or <see cref="Tuning.RockCostPerCell"/>
/// (the rock layers, pockets); bedrock and rock above the scavs' pickaxe tier are walls. So the route walks in through any
/// opening the player left and only digs the shortest stretch it has to.
/// </para>
/// <para>
/// A dug stretch also pays a turn (two <see cref="Tuning.DirtCostPerCell"/> for any turn on a slope, one for 90° or more on the level):
/// every shape down to the goal digs the same number of cells, and without it the ties came out as a shaft zigzagging back
/// over itself - the scav's tunnel clearing (EntityBrain.Dig.cs ShapeDugSegment) then cut each floor down to the lowest one
/// near it and left a pit nav could not climb, and a 45° bend half way down a ramp dipped the floor past the nav's 55° slope
/// (dig_test, 2026-12-02). Straight dug ramps, turning on the level, are what the nav mesh walks.
/// Walking through open ground turns for free.
/// </para>
/// <para>
/// Cost: each plan is time-sliced — all planners together spend at most <see cref="FrameBudgetMs"/> of a frame, a plan gives
/// up after <see cref="MaxPops"/> nodes — and a brain only plans when its target went underground or moved off the last
/// route (Infrequent validation: never per frame, never a world trace).
/// </para>
/// </summary>
public sealed class DigRoutePlanner
{
	public enum Result { Running, Found, Failed }

	public readonly record struct Tuning( float WalkCostPerMeter, float DirtCostPerCell, float RockCostPerCell, int PickaxeTier );

	/// <summary>Grid step (m) both ways: a node's foot and head cells make a 2 m tall walk.</summary>
	public const float CellMeters = 1f;
	/// <summary>All planners together, per frame.</summary>
	const double FrameBudgetMs = 1.0;
	/// <summary>A plan that has not reached the scav or the surface after this many nodes gives up.</summary>
	const int MaxPops = 60000;
	/// <summary>Grid reach past the player and the scav (m).</summary>
	const float MarginMeters = 14f;
	/// <summary>The scav further than this (flat m) from the player: the grid covers the player's side only, the surface walk is priced.</summary>
	const float MaxSpanMeters = 70f;

	const byte Unknown = 0, Air = 1, Dirt = 2, Rock = 3, Wall = 4;

	static double s_frameStamp = -1d;
	static double s_frameSpentMs;

	readonly TerrainWorldManager _terrain;
	readonly Tuning _tuning;
	readonly Vector3 _origin;
	readonly int _nx, _ny, _nz;
	readonly int _selfI, _selfJ, _selfK;
	readonly Vector3 _selfMeters;
	readonly bool _selfUnderground;
	readonly bool _selfInGrid;
	readonly int _goalKey;
	readonly Dictionary<int, byte> _cells = new();
	readonly Dictionary<int, float> _tops = new();
	readonly Dictionary<int, float> _g = new();
	readonly Dictionary<int, int> _parent = new();
	readonly HashSet<int> _closed = new();
	readonly PriorityQueue<(int Key, bool Exit), float> _open = new();
	int _pops;

	public Result State { get; private set; } = Result.Running;
	/// <summary>Feet points (m) from where the scav starts (the surface spot or its own spot) to the player.</summary>
	public List<Vector3> RouteMeters { get; } = new();
	/// <summary>Per <see cref="RouteMeters"/> node: its foot or head cell was ground when planned (the scav digs there).</summary>
	public List<bool> RouteDug { get; } = new();
	/// <summary>The route starts on the open surface (walk there on nav first), not where the scav stands.</summary>
	public bool StartsOnSurface { get; private set; }
	public float Cost { get; private set; }
	public int DigCells { get; private set; }
	public int Pops => _pops;
	public string FailReason { get; private set; } = string.Empty;

	public DigRoutePlanner( TerrainWorldManager terrain, Vector3 goalMeters, Vector3 selfMeters, bool selfUnderground, Tuning tuning )
	{
		_terrain = terrain;
		_tuning = tuning;
		_selfMeters = selfMeters;
		_selfUnderground = selfUnderground;

		var flatSpan = (selfMeters - goalMeters).WithZ( 0f ).Length;
		_selfInGrid = flatSpan <= MaxSpanMeters;
		var lo = _selfInGrid ? Vector3.Min( goalMeters, selfMeters ) : goalMeters;
		var hi = _selfInGrid ? Vector3.Max( goalMeters, selfMeters ) : goalMeters;
		var reach = _selfInGrid ? MarginMeters : MaxSpanMeters * 0.5f;
		var top = Math.Max( hi.z, TopOr( goalMeters, hi.z ) );
		if ( _selfInGrid )
			top = Math.Max( top, TopOr( selfMeters, hi.z ) );
		_origin = new Vector3( MathF.Floor( lo.x - reach ), MathF.Floor( lo.y - reach ), MathF.Floor( lo.z - 6f ) );
		_nx = (int)MathF.Ceiling( hi.x + reach - _origin.x ) + 1;
		_ny = (int)MathF.Ceiling( hi.y + reach - _origin.y ) + 1;
		_nz = (int)MathF.Ceiling( top + 4f - _origin.z ) + 1;

		ToCell( selfMeters, out _selfI, out _selfJ, out _selfK );
		ToCell( goalMeters, out var gi, out var gj, out var gk );
		if ( !InGrid( gi, gj, gk ) || (selfUnderground && !_selfInGrid) )
		{
			Fail( selfUnderground && !_selfInGrid ? "the scav is underground and too far from the player" : "the player is outside the grid" );
			return;
		}

		_goalKey = Key( gi, gj, gk );
		_g[_goalKey] = 0f;
		_open.Enqueue( (_goalKey, false), 0f );
	}

	float TopOr( Vector3 m, float fallback )
	{
		var z = _terrain.TopSurfaceZMeters( m.x, m.y );
		return float.IsNaN( z ) ? fallback : z;
	}

	void ToCell( Vector3 m, out int i, out int j, out int k )
	{
		i = (int)MathF.Round( (m.x - _origin.x) / CellMeters );
		j = (int)MathF.Round( (m.y - _origin.y) / CellMeters );
		k = (int)MathF.Floor( ((m.z - _origin.z) / CellMeters) + 0.25f );   // feet a hair under a cell line still stand on it
	}

	bool InGrid( int i, int j, int k ) => i >= 0 && j >= 0 && k >= 1 && i < _nx && j < _ny && k < _nz - 2;
	int Key( int i, int j, int k ) => (((k * _ny) + j) * _nx) + i;
	Vector3 FeetMeters( int i, int j, int k ) => _origin + new Vector3( i * CellMeters, j * CellMeters, k * CellMeters );

	void Fail( string why )
	{
		State = Result.Failed;
		FailReason = why;
	}

	/// <summary>What the cell above the feet line k holds (sampled once at its centre, cached for the plan).</summary>
	byte Cell( int i, int j, int k )
	{
		var key = Key( i, j, k );
		if ( _cells.TryGetValue( key, out var c ) )
			return c;
		var p = FeetMeters( i, j, k ) + new Vector3( 0f, 0f, CellMeters * 0.5f );
		if ( !_terrain.IsGroundSolidMeters( p ) )
			c = Air;
		else
		{
			var ground = _terrain.UndergroundAt( TerrainWorldUnits.MetersToEngine( p ) );
			c = ground.Bedrock || ground.PickaxeTier > _tuning.PickaxeTier ? Wall
				: ground.RockBase || !string.IsNullOrEmpty( ground.ResourceId ) ? Rock
				: Dirt;
		}
		_cells[key] = c;
		return c;
	}

	float CellCost( byte c ) => c switch
	{
		Dirt => _tuning.DirtCostPerCell,
		Rock => _tuning.RockCostPerCell,
		_ => 0f,
	};

	/// <summary>Feet can be at (i, j, k): ground under it, nothing undiggable in its 2 m.</summary>
	bool Standable( int i, int j, int k )
	{
		if ( Cell( i, j, k - 1 ) == Air )
			return false;
		return Cell( i, j, k ) != Wall && Cell( i, j, k + 1 ) != Wall;
	}

	/// <summary>The node's feet are on the open top surface (nothing but sky above its head).</summary>
	bool OnSurface( int i, int j, int k )
	{
		var col = (j * _nx) + i;
		if ( !_tops.TryGetValue( col, out var top ) )
		{
			var m = FeetMeters( i, j, 0 );
			top = _terrain.TopSurfaceZMeters( m.x, m.y );
			_tops[col] = top;
		}
		return !float.IsNaN( top ) && top < _origin.z + (k * CellMeters) + 0.75f;
	}

	/// <summary>Advance the search within this frame's shared budget. Call once a frame until it is not Running.</summary>
	public Result Step()
	{
		if ( State != Result.Running )
			return State;
		var now = Time.NowDouble;
		if ( now != s_frameStamp )
		{
			s_frameStamp = now;
			s_frameSpentMs = 0d;
		}
		if ( s_frameSpentMs >= FrameBudgetMs )
			return State;

		var watch = Stopwatch.StartNew();
		var batch = 0;
		while ( _open.TryDequeue( out var item, out var priority ) )
		{
			if ( item.Exit )
			{
				Finish( item.Key, priority );
				break;
			}

			if ( !_closed.Add( item.Key ) )
				continue;
			if ( ++_pops > MaxPops )
			{
				Fail( $"no way in within {MaxPops} nodes" );
				break;
			}

			Expand( item.Key );

			if ( (++batch & 31) == 0 && s_frameSpentMs + watch.Elapsed.TotalMilliseconds >= FrameBudgetMs )
				break;
		}

		if ( State == Result.Running && _open.Count == 0 )
			Fail( "the search ran out of ground (the player is sealed in by bedrock or harder rock)" );
		s_frameSpentMs += watch.Elapsed.TotalMilliseconds;
		return State;
	}

	void Expand( int key )
	{
		var g = _g[key];
		var i = key % _nx;
		var j = (key / _nx) % _ny;
		var k = key / (_nx * _ny);

		// Terminals: the scav itself (underground, or walked into the grid), or - for a scav on the surface - the open ground.
		if ( _selfInGrid && Math.Abs( i - _selfI ) <= 1 && Math.Abs( j - _selfJ ) <= 1 && Math.Abs( k - _selfK ) <= 1 )
		{
			_open.Enqueue( (key, true), g );
			return;
		}
		if ( !_selfUnderground && key != _goalKey && OnSurface( i, j, k ) )
		{
			var walk = (FeetMeters( i, j, k ) - _selfMeters).WithZ( 0f ).Length * _tuning.WalkCostPerMeter;
			_open.Enqueue( (key, true), g + walk );
			return;
		}

		// The scav steps from the neighbour INTO this node: it pays for this node's cells.
		var enter = CellCost( Cell( i, j, k ) ) + CellCost( Cell( i, j, k + 1 ) );
		// The step that led here (away from the goal): a dug step that turns 90° or more off it pays a turn.
		int pdx = 0, pdy = 0, pdk = 0;
		if ( _parent.TryGetValue( key, out var pkey ) )
		{
			pdx = i - (pkey % _nx);
			pdy = j - ((pkey / _nx) % _ny);
			pdk = k - (pkey / (_nx * _ny));
		}
		for ( var dy = -1; dy <= 1; dy++ )
		{
			for ( var dx = -1; dx <= 1; dx++ )
			{
				if ( dx == 0 && dy == 0 )
					continue;
				for ( var dk = -1; dk <= 1; dk++ )
				{
					int ni = i + dx, nj = j + dy, nk = k + dk;
					if ( !InGrid( ni, nj, nk ) )
						continue;
					var nkey = Key( ni, nj, nk );
					if ( _closed.Contains( nkey ) || !Standable( ni, nj, nk ) )
						continue;
					var step = (dx != 0 && dy != 0 ? 1.4142f : 1f) * (dk != 0 ? 1.25f : 1f) * CellMeters;
					var turn = enter > 0f && (pdx != 0 || pdy != 0) ? TurnCost( dx, dy, dk, pdx, pdy, pdk ) : 0f;
					var cost = g + (step * _tuning.WalkCostPerMeter) + enter + turn;
					if ( _g.TryGetValue( nkey, out var old ) && old <= cost )
						continue;
					_g[nkey] = cost;
					_parent[nkey] = key;
					_open.Enqueue( (nkey, false), cost + Heuristic( ni, nj, nk ) );
				}
			}
		}
	}

	/// <summary>
	/// A dug step turning off the step before it: on a slope any turn costs two dirt cells (the two stretches' floor planes
	/// disagree at the bend and the later one dips the earlier past the nav's 55° slope; at one cell a scav standing over the
	/// room still spiralled down rather than walk out to a straight ramp - both measured in dig_test), on the level a turn of
	/// 90° or more costs one.
	/// </summary>
	float TurnCost( int dx, int dy, int dk, int pdx, int pdy, int pdk )
	{
		if ( dx == pdx && dy == pdy )
			return 0f;
		if ( dk != 0 || pdk != 0 )
			return 2f * _tuning.DirtCostPerCell;
		return (dx * pdx) + (dy * pdy) <= 0 ? _tuning.DirtCostPerCell : 0f;
	}

	/// <summary>Toward an underground scav: one metre of walk per cell of Chebyshev distance (never more than the real cost).</summary>
	float Heuristic( int i, int j, int k )
	{
		if ( !_selfUnderground )
			return 0f;
		var d = Math.Max( Math.Abs( i - _selfI ), Math.Max( Math.Abs( j - _selfJ ), Math.Abs( k - _selfK ) ) );
		return d * CellMeters * _tuning.WalkCostPerMeter;
	}

	void Finish( int startKey, float cost )
	{
		RouteMeters.Clear();
		RouteDug.Clear();
		DigCells = 0;
		var key = startKey;
		var guard = 0;
		while ( guard++ < 100000 )
		{
			var i = key % _nx;
			var j = (key / _nx) % _ny;
			var k = key / (_nx * _ny);
			RouteMeters.Add( FeetMeters( i, j, k ) );
			var foot = Cell( i, j, k ) != Air;
			var head = Cell( i, j, k + 1 ) != Air;
			RouteDug.Add( foot || head );
			DigCells += (foot ? 1 : 0) + (head ? 1 : 0);
			if ( key == _goalKey || !_parent.TryGetValue( key, out key ) )
				break;
		}

		StartsOnSurface = !_selfUnderground && !(_selfInGrid && RouteMeters.Count > 0
			&& (RouteMeters[0] - _selfMeters).WithZ( 0f ).Length <= 1.5f * CellMeters);
		Cost = cost;
		State = Result.Found;
	}
}
