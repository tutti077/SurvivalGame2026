#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>One place the bot remembers: what was there, where, when it was last seen and whether it was empty last visit.</summary>
sealed class MemorySpot
{
	public string Kind;
	public Vector3 Position;
	public double FirstSeen;
	public double LastSeen;
	public int TimesSeen;
	/// <summary>Visited and found nothing (or used up): skipped until then.</summary>
	public double EmptyUntil;
	/// <summary>The last object seen here (may be gone by now).</summary>
	public GameObject LastObject;
}

/// <summary>
/// The bot's own mental map (Mark 2026-12-30: "as it finds them it takes mental note on where to look ... and can go back there
/// later"). Filled only by <see cref="BotSenses"/> from what came into sight; the planner asks it for the nearest place it
/// remembers a kind of thing, and marks a place empty when it went there and found nothing. Kinds are strings:
/// <c>node:resource_woodBasic</c> (a hand node that yields it), <c>tree</c>, <c>rock:resource_stone</c>, <c>animal:whitetail</c>,
/// <c>feral:scav</c>, <c>camp</c>, <c>poi</c>, <c>loot</c>, <c>boss:feral_chieftain</c>, <c>water</c> …
/// </summary>
sealed class BotMemory
{
	readonly BotRun _run;
	readonly Dictionary<string, List<MemorySpot>> _byKind = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>48 m cells the bot has walked through (exploration frontier).</summary>
	readonly HashSet<long> _visitedCells = new();

	public const float VisitCellMeters = 48f;

	public BotMemory( BotRun run ) => _run = run;

	public int SpotCount { get; private set; }

	public int VisitedCellCount => _visitedCells.Count;

	// ---- Home and own things (set by the planner when it builds them) ------------------------------------------------

	public Vector3? Home;
	public Workbench HomeBench;
	public BuildBed HomeBed;
	public Campfire HomeFire;
	public CraftingSlotStation HomeRack;
	public Vehicle Skiff;
	public Vector3? DeathSpot;

	// ---- Spiral search (Mark 2026-12-30: "goes out in a direction and slowly wraps around and loops back so it's not just going
	// east then west back home ... so it covers more ground") ---------------------------------------------------------------

	/// <summary>Metres between one turn of the spiral and the next: under twice the 90 m creature sight, so each turn's view
	/// overlaps the last one's and nothing between them goes unseen.</summary>
	public const float SpiralGapMeters = 150f;

	/// <summary>Past this radius the spiral starts again from the middle, turned a golden angle, so the next loop crosses new ground.</summary>
	public const float SpiralMaxRadiusMeters = 1600f;

	const float SpiralStepMeters = 55f;
	const float SpiralStartRadiusMeters = 60f;

	public Vector3? SpiralCenter;
	public float SpiralTheta;
	public float SpiralYaw;
	public int SpiralLoops;

	public float SpiralRadiusMeters => SpiralStartRadiusMeters + SpiralGapMeters * SpiralTheta / (2f * MathF.PI);

	/// <summary>
	/// The next point along the outward spiral round home (or where the run started), skipping points that fail
	/// <paramref name="usable"/> (water, outside the world, another biome). Null when no point on a whole loop is usable.
	/// The spiral keeps its place between calls, so a trip home for chores picks the search up where it left off.
	/// </summary>
	public Vector3? NextSpiralPoint( Vector3 from, Func<Vector3, bool> usable )
	{
		var center = SpiralCenter ??= Home ?? from;
		if ( Home.HasValue && (Home.Value - center).WithZ( 0f ).Length > TerrainWorldUnits.MetersToEngine( 30f ) && SpiralTheta <= 0f )
			center = (SpiralCenter = Home).Value;

		var misses = 0;
		for ( var guard = 0; guard < 600; guard++ )
		{
			var r = SpiralRadiusMeters;
			SpiralTheta += Math.Clamp( SpiralStepMeters / Math.Max( r, 1f ), 0.04f, 0.9f );
			r = SpiralRadiusMeters;
			if ( r > SpiralMaxRadiusMeters || misses > 140 )
			{
				SpiralLoops++;
				SpiralTheta = 0f;
				SpiralYaw += 137.5f;
				SpiralCenter = Home ?? center;
				center = SpiralCenter.Value;
				_run.Journal.Note( "explore", $"spiral loop {SpiralLoops} done, starting the next from home" );
				if ( misses > 140 && SpiralLoops > 6 )
					return null;
				misses = 0;
				continue;
			}

			var yaw = SpiralYaw + SpiralTheta.RadianToDegree();
			var p = center + Rotation.FromYaw( yaw ).Forward * TerrainWorldUnits.MetersToEngine( r );
			if ( usable( p ) )
				return p;

			misses++;
		}

		return null;
	}

	// ---- Spots ------------------------------------------------------------------------------------------------------

	/// <summary>
	/// Something of <paramref name="kind"/> is at <paramref name="pos"/>. Merged into a remembered spot within
	/// <paramref name="mergeMeters"/>, so a grove or a herd is one place, not fifty.
	/// </summary>
	public MemorySpot Note( string kind, Vector3 pos, GameObject obj, float mergeMeters )
	{
		// Kept to one biome, it does not remember what it saw across the border: nothing would send it there.
		if ( !_run.World.InStayBiome( pos ) )
			return null;

		var now = _run.Now;
		if ( !_byKind.TryGetValue( kind, out var list ) )
			_byKind[kind] = list = new List<MemorySpot>();

		var merge = TerrainWorldUnits.MetersToEngine( mergeMeters );
		var mergeSq = merge * merge;
		foreach ( var spot in list )
		{
			if ( (spot.Position - pos).WithZ( 0f ).LengthSquared > mergeSq )
				continue;

			spot.LastSeen = now;
			spot.TimesSeen++;
			spot.LastObject = obj;
			// Seen again with something in it: it is not empty any more.
			spot.EmptyUntil = 0;
			return spot;
		}

		var added = new MemorySpot
		{
			Kind = kind,
			Position = pos,
			FirstSeen = now,
			LastSeen = now,
			TimesSeen = 1,
			LastObject = obj,
		};
		list.Add( added );
		SpotCount++;
		return added;
	}

	/// <summary>The nearest remembered spot of <paramref name="kind"/> that was not found empty recently.</summary>
	public MemorySpot Nearest( string kind, Vector3 from, float maxMeters = float.MaxValue )
	{
		if ( !_byKind.TryGetValue( kind, out var list ) )
			return null;

		var now = _run.Now;
		var max = maxMeters >= float.MaxValue * 0.5f ? float.MaxValue : TerrainWorldUnits.MetersToEngine( maxMeters );
		var maxSq = max >= float.MaxValue * 0.5f ? float.MaxValue : max * max;
		MemorySpot best = null;
		var bestSq = float.MaxValue;
		foreach ( var spot in list )
		{
			if ( spot.EmptyUntil > now )
				continue;

			var sq = (spot.Position - from).WithZ( 0f ).LengthSquared;
			if ( sq > maxSq || sq >= bestSq )
				continue;

			best = spot;
			bestSq = sq;
		}

		return best;
	}

	/// <summary>The nearest spot of any kind starting with <paramref name="prefix"/> (<c>animal:</c>, <c>feral:</c>).</summary>
	public MemorySpot NearestWithPrefix( string prefix, Vector3 from, Func<string, bool> kindFilter = null )
	{
		MemorySpot best = null;
		var bestSq = float.MaxValue;
		var now = _run.Now;
		foreach ( var pair in _byKind )
		{
			if ( !pair.Key.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( kindFilter is not null && !kindFilter( pair.Key ) )
				continue;

			foreach ( var spot in pair.Value )
			{
				if ( spot.EmptyUntil > now )
					continue;

				var sq = (spot.Position - from).WithZ( 0f ).LengthSquared;
				if ( sq >= bestSq )
					continue;

				best = spot;
				bestSq = sq;
			}
		}

		return best;
	}

	/// <summary>Went there, nothing of that kind: skip the spot for <paramref name="seconds"/> (resources regrow, herds wander back).</summary>
	public void MarkEmpty( MemorySpot spot, double seconds )
	{
		if ( spot is null )
			return;

		spot.EmptyUntil = _run.Now + seconds;
	}

	public bool Knows( string kind ) => _byKind.TryGetValue( kind, out var list ) && list.Count > 0;

	public int CountOf( string kind ) => _byKind.TryGetValue( kind, out var list ) ? list.Count : 0;

	public IEnumerable<string> Kinds => _byKind.Keys;

	// ---- Exploration --------------------------------------------------------------------------------------------------

	static long CellKey( int cx, int cy ) => ((long)cx << 32) ^ (uint)cy;

	public static (int X, int Y) CellOf( Vector3 enginePos )
	{
		var m = TerrainWorldUnits.EngineToMeters( enginePos );
		return ((int)MathF.Floor( m.x / VisitCellMeters ), (int)MathF.Floor( m.y / VisitCellMeters ));
	}

	public void MarkVisited( Vector3 enginePos )
	{
		var (cx, cy) = CellOf( enginePos );
		_visitedCells.Add( CellKey( cx, cy ) );
	}

	public bool IsVisited( int cx, int cy ) => _visitedCells.Contains( CellKey( cx, cy ) );

	/// <summary>How many of the 3×3 cells around a point the bot has not been through yet.</summary>
	public int UnvisitedAround( Vector3 enginePos )
	{
		var (cx, cy) = CellOf( enginePos );
		var n = 0;
		for ( var dx = -1; dx <= 1; dx++ )
		for ( var dy = -1; dy <= 1; dy++ )
		{
			if ( !IsVisited( cx + dx, cy + dy ) )
				n++;
		}

		return n;
	}

	// ---- Debug / report -----------------------------------------------------------------------------------------------

	public IEnumerable<string> Describe( string filter )
	{
		yield return $"home {(Home.HasValue ? Fmt( Home.Value ) : "none")} · bench {(HomeBench.IsValid() ? "yes" : "no")} · bed {(HomeBed.IsValid() ? "yes" : "no")} · skiff {(Skiff.IsValid() ? "yes" : "no")} · cells walked {VisitedCellCount}";
		foreach ( var pair in _byKind.OrderBy( p => p.Key, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !string.IsNullOrWhiteSpace( filter ) && pair.Key.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0 )
				continue;

			var near = pair.Value.OrderBy( s => (s.Position - _run.Body.Position).LengthSquared ).Take( 3 )
				.Select( s => $"{Fmt( s.Position )}{(s.EmptyUntil > _run.Now ? " (empty)" : "")}" );
			yield return $"{pair.Key}: {pair.Value.Count} spot(s), nearest {string.Join( ", ", near )}";
		}
	}

	public IEnumerable<(string Kind, int Spots)> KindCounts() =>
		_byKind.OrderBy( p => p.Key, StringComparer.OrdinalIgnoreCase ).Select( p => (p.Key, p.Value.Count) );

	static string Fmt( Vector3 enginePos )
	{
		var m = TerrainWorldUnits.EngineToMeters( enginePos );
		return $"({m.x:0}, {m.y:0}) m";
	}
}
