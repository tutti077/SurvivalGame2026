using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Fixed boss spots (Mark 2026-12-21: "Yes I want a fixed spawn, maybe we have it so like 10% of feral camps have a map
/// somewhere on the wall that you read that tells you where the nearest one is? I want many spawns per map, like 10"). Each
/// <c>data/boss_sites.json</c> row (<see cref="BossSiteData"/>) gets <c>count</c> spots per world, planned once per world
/// load from the seed (<see cref="GetSpots"/>, pure and cached, so the host and every client agree):
/// <list type="bullet">
/// <item><b>Where.</b> Seeded points spread evenly over the land disc (outside the world spawn's clearance) are tested
/// against the scav camps' own site rules (<see cref="EnemyCampSites.TryCheckSite"/>: in the row's biome, open, flat, dry, a
/// forest clearing in Clover Hills); the ones that pass form a candidate pool, and the spots are picked from it by
/// best-candidate sampling - each new spot is the candidate of the next <see cref="CandidatesPerPick"/> that lies farthest
/// from the spots already picked, and never nearer than <c>minSpacingMeters</c> - so they spread over the whole biome. When
/// the pool runs dry, up to <see cref="Rounds"/> more rounds of points with a new salt are drawn; a world that still has
/// fewer spots than <c>count</c> logs it.</item>
/// <item><b>Standing the boss.</b> The host's chunk population pass (<see cref="BiomePopulationScatter"/>, inside Collision
/// Range, collider up) stands the boss of each spot in that chunk through <see cref="BossSpawner"/>, once per session,
/// keyed <c>boss_site:{bossId}:{index}</c>. A boss already standing for that spot (restored from the world save: matched by
/// its spawn point, <see cref="MatchMeters"/>) or still waiting in the save to be restored at the end of the load is not
/// doubled. Fixed bosses never abandon-despawn (their <c>bosses.json</c> row has <c>abandonDespawnSeconds</c> 0).</item>
/// <item><b>Killed.</b> <see cref="BossEntity"/>'s death tells <see cref="HostBossDied"/>; the spot keeps the in-game hour of
/// the kill (<see cref="EnvironmentDayNightCycle.TryGetGameHours"/>; kept in the world save, <see cref="WorldLootSave"/>) and
/// stands its boss again at the first population pass after <c>respawnAfterDays</c> in-game days.</item>
/// </list>
/// A feral camp's wall map (<see cref="HubKioskKind.WallMap"/>) reads the nearest spot from here to pin it on the reader's map.
/// </summary>
public static class BossSites
{
	/// <summary>The Clover Hills boss the feral camps' wall maps point to.</summary>
	public const string ChieftainId = "feral_chieftain";

	/// <summary>Base of every planner hash (plus the row's <c>seedSalt</c>); scav camps use 4700, POIs 5300.</summary>
	const int SeedBase = 6100;
	/// <summary>Seeded points tried per round (each costs a few sampler reads; the whole plan runs once per world).</summary>
	const int AttemptsPerRound = 6000;
	/// <summary>Candidate points gathered per round before picking starts (more = a more even spread).</summary>
	const int CandidatesPerSpot = 12;
	const int Rounds = 3;
	/// <summary>Each spot is the farthest of this many fresh candidates from the spots already picked.</summary>
	const int CandidatesPerPick = 12;
	/// <summary>A boss whose spawn point lies this close (horizontally) to a spot belongs to it.</summary>
	const float MatchMeters = 5f;

	/// <summary>A planned boss spot: metres, ground height from the sampler, facing.</summary>
	public readonly struct Spot
	{
		public string BossId { get; init; }
		public int Index { get; init; }
		public float X { get; init; }
		public float Y { get; init; }
		public float HeightMeters { get; init; }
		public float YawDegrees { get; init; }
		public string Key { get; init; }
		public float RespawnAfterDays { get; init; }

		/// <summary>The spot's ground point in engine units (the boss's spawn point).</summary>
		public Vector3 Origin => TerrainWorldUnits.MetersToEngine( new Vector3( X, Y, HeightMeters ) );
	}

	static readonly List<Spot> Planned = new();
	static TerrainPreviewSettings _plannedSettings;
	static int _plannedSeed;
	static int _plannedCatalogVersion = -1;

	/// <summary>Host: bosses stood this session, by spot key. Cleared with the world (<see cref="ClearWorld"/>).</summary>
	static readonly Dictionary<string, BossEntity> Stamped = new( StringComparer.Ordinal );

	/// <summary>Host: spots whose boss was killed -> game hours of the kill (world save: <see cref="WorldLootSave"/>).</summary>
	static readonly Dictionary<string, double> KilledAtGameHours = new( StringComparer.Ordinal );

	/// <summary>Every planned spot of this world (cached per world load and catalog version). Pure: sampler + hashes only.</summary>
	public static IReadOnlyList<Spot> GetSpots( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, TerrainVegetationScatter.ForestPatchField forest )
	{
		if ( settings is null || backend is null )
			return Array.Empty<Spot>();

		var catalog = BossSiteCatalog.All;
		if ( ReferenceEquals( settings, _plannedSettings ) && settings.WorldSeed == _plannedSeed && BossSiteCatalog.Version == _plannedCatalogVersion )
			return Planned;

		Planned.Clear();
		_plannedSettings = settings;
		_plannedSeed = settings.WorldSeed;
		_plannedCatalogVersion = BossSiteCatalog.Version;

		var sw = System.Diagnostics.Stopwatch.StartNew();
		foreach ( var row in catalog )
			PlanRow( settings, backend, forest, row, Planned );
		if ( catalog.Count > 0 )
			Log.Info( $"[BossSites] planned {Planned.Count} boss spots for seed {settings.WorldSeed} in {sw.ElapsedMilliseconds} ms." );
		return Planned;
	}

	/// <summary>The spots of the world loaded in <paramref name="scene"/> (its terrain manager's own planning inputs, as the POI far view uses). False until a world is loaded.</summary>
	public static bool TryGetSpots( Scene scene, out IReadOnlyList<Spot> spots )
	{
		spots = Array.Empty<Spot>();
		var manager = scene is not null && scene.IsValid() ? scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault() : null;
		if ( manager is null || !manager.IsValid() || !manager.TryGetPoiPlanning( out var settings, out var backend, out var forest ) )
			return false;
		spots = GetSpots( settings, backend, forest );
		return true;
	}

	/// <summary>The planned spot of <paramref name="bossId"/> nearest to a point (world metres). False when there is none.</summary>
	public static bool TryFindNearest( Scene scene, string bossId, Vector2 fromMeters, out Spot nearest )
	{
		nearest = default;
		if ( !TryGetSpots( scene, out var spots ) )
			return false;

		var found = false;
		var bestSq = float.MaxValue;
		foreach ( var spot in spots )
		{
			if ( !string.Equals( spot.BossId, bossId, StringComparison.OrdinalIgnoreCase ) )
				continue;
			var dx = spot.X - fromMeters.x;
			var dy = spot.Y - fromMeters.y;
			var dSq = (dx * dx) + (dy * dy);
			if ( dSq >= bestSq )
				continue;
			bestSq = dSq;
			nearest = spot;
			found = true;
		}
		return found;
	}

	static void PlanRow( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, TerrainVegetationScatter.ForestPatchField forest, BossSiteData row, List<Spot> into )
	{
		var biome = row.ResolveBiome();
		if ( biome is TerrainPreviewBiomeId.None or TerrainPreviewBiomeId.Water )
		{
			Log.Warning( $"[BossSites] boss_sites.json row '{row.BossId}': unknown biome '{row.Biome}' - no spots." );
			return;
		}

		var count = Math.Clamp( row.Count, 1, 64 );
		var minSpacingSq = MathF.Pow( Math.Max( 0f, row.MinSpacingMeters ), 2f );
		var salt = settings.WorldSeed + SeedBase + row.SeedSalt;
		var inner = EnemyCampSites.SpawnClearanceMeters;
		var outer = Math.Max( inner + 1f, settings.LandRadiusMeters );

		var pool = new List<Vector3>();
		var picks = new List<Vector3>();
		var next = 0;
		for ( var round = 0; round < Rounds && picks.Count < count; round++ )
		{
			// Gather: seeded points spread evenly by area over the ring between the spawn clearance and the land's edge
			var roundSalt = salt + (round * 97);
			var want = pool.Count + (count * CandidatesPerSpot);
			for ( var i = 0; i < AttemptsPerRound && pool.Count < want; i++ )
			{
				var u = TerrainPreviewNoise.Hash01( roundSalt + 1, i, round );
				var v = TerrainPreviewNoise.Hash01( roundSalt + 2, i, round );
				var r = MathF.Sqrt( (inner * inner) + (u * ((outer * outer) - (inner * inner))) );
				var a = v * MathF.Tau;
				var x = r * MathF.Cos( a );
				var y = r * MathF.Sin( a );
				if ( EnemyCampSites.TryCheckSite( settings, backend, biome, forest, x, y, out var height ) )
					pool.Add( new Vector3( x, y, height ) );
			}

			// Pick: the farthest of each batch of fresh candidates from the spots already picked (best-candidate sampling)
			while ( picks.Count < count && next < pool.Count )
			{
				var end = Math.Min( pool.Count, next + CandidatesPerPick );
				if ( end - next < CandidatesPerPick && round < Rounds - 1 )
					break;   // a short batch: wait for the next round's candidates

				var best = -1;
				var bestSq = -1f;
				for ( var i = next; i < end; i++ )
				{
					var dSq = NearestSq( pool[i], picks );
					if ( dSq > bestSq )
					{
						bestSq = dSq;
						best = i;
					}
				}
				next = end;
				if ( best < 0 || (picks.Count > 0 && bestSq < minSpacingSq) )
					continue;
				picks.Add( pool[best] );
			}
		}

		if ( picks.Count < count )
			Log.Warning( $"[BossSites] '{row.BossId}': only {picks.Count} of {count} spots fit {biome} at {row.MinSpacingMeters:0} m apart (seed {settings.WorldSeed}, {pool.Count} candidate points)." );

		for ( var i = 0; i < picks.Count; i++ )
		{
			into.Add( new Spot
			{
				BossId = row.BossId,
				Index = i,
				X = picks[i].x,
				Y = picks[i].y,
				HeightMeters = picks[i].z,
				YawDegrees = TerrainPreviewNoise.Hash01( salt + 30, i, 0 ) * 360f,
				Key = $"boss_site:{row.BossId}:{i}",
				RespawnAfterDays = Math.Max( 0f, row.RespawnAfterDays ),
			} );
		}
	}

	static float NearestSq( Vector3 p, List<Vector3> picks )
	{
		if ( picks.Count == 0 )
			return float.MaxValue;
		var best = float.MaxValue;
		foreach ( var q in picks )
		{
			var dx = p.x - q.x;
			var dy = p.y - q.y;
			best = Math.Min( best, (dx * dx) + (dy * dy) );
		}
		return best;
	}

	// ---- Host: standing the bosses -------------------------------------------------------------

	/// <summary>Host, per chunk population pass: stand the boss of every spot in this chunk that has none and is not waiting out a kill.</summary>
	public static int ScatterChunk( GameObject chunkRoot, float chunkSize, float chunkMinX, float chunkMinY )
	{
		if ( chunkRoot is null || !chunkRoot.IsValid() || !WorldSave.IsAuthority )
			return 0;
		var scene = chunkRoot.Scene;
		if ( !TryGetSpots( scene, out var spots ) || spots.Count == 0 )
			return 0;

		var stood = 0;
		foreach ( var spot in spots )
		{
			if ( spot.X < chunkMinX || spot.X >= chunkMinX + chunkSize || spot.Y < chunkMinY || spot.Y >= chunkMinY + chunkSize )
				continue;   // another chunk owns it
			if ( TryStand( scene, spot ) )
				stood++;
		}
		return stood;
	}

	static bool TryStand( Scene scene, in Spot spot )
	{
		if ( KilledAtGameHours.TryGetValue( spot.Key, out var killedAt ) )
		{
			if ( !EnvironmentDayNightCycle.TryGetGameHours( out var now ) || now - killedAt < spot.RespawnAfterDays * 24.0 )
				return false;
			KilledAtGameHours.Remove( spot.Key );
			Stamped.Remove( spot.Key );
			Log.Info( $"[BossSites] {spot.Key}: {spot.RespawnAfterDays:0.#} in-game days since its boss died - it stands again." );
		}
		else if ( Stamped.TryGetValue( spot.Key, out var prior ) && prior is not null && prior.IsValid() )
			return false;   // standing already; a boss whose object went away (not killed) stands again

		var origin = spot.Origin;
		var tolerance = TerrainWorldUnits.MetersToEngine( MatchMeters );
		if ( FindStanding( spot.BossId, origin, tolerance ) is { } standing )
		{
			Stamped[spot.Key] = standing;   // came back from the world save
			return false;
		}
		if ( WorldCreatureSave.HostHasPendingBoss( spot.BossId, origin, tolerance ) )
			return false;   // comes back from the world save at the end of the load

		if ( !BossSpawner.TrySpawn( scene, spot.BossId, origin, spot.YawDegrees, out var boss ) || boss is null )
			return false;
		Stamped[spot.Key] = boss;
		return true;
	}

	static BossEntity FindStanding( string bossId, Vector3 origin, float toleranceUnits )
	{
		foreach ( var boss in BossEntity.Active )
		{
			if ( boss is null || !boss.IsValid() || boss.IsDefeated || !string.Equals( boss.BossId, bossId, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( (boss.SpawnPosition - origin).WithZ( 0f ).Length <= toleranceUnits )
				return boss;
		}
		return null;
	}

	/// <summary>Host, from <see cref="BossEntity"/>'s death: a boss of a fixed spot leaves the spot empty for its respawn days.</summary>
	public static void HostBossDied( BossEntity boss )
	{
		if ( boss is null || !boss.IsValid() || string.IsNullOrWhiteSpace( boss.BossId ) || !TryGetSpots( boss.Scene, out var spots ) )
			return;

		var tolerance = TerrainWorldUnits.MetersToEngine( MatchMeters );
		foreach ( var spot in spots )
		{
			if ( !string.Equals( spot.BossId, boss.BossId, StringComparison.OrdinalIgnoreCase )
			     || (boss.SpawnPosition - spot.Origin).WithZ( 0f ).Length > tolerance )
				continue;

			// No day cycle in the scene: hour 0, so the spot fills again once the world's clock passes the respawn days
			var now = EnvironmentDayNightCycle.TryGetGameHours( out var hours ) ? hours : 0d;
			KilledAtGameHours[spot.Key] = now;
			Stamped.Remove( spot.Key );
			Log.Info( $"[BossSites] {spot.Key} killed at game hour {now:0.#}: empty for {spot.RespawnAfterDays:0.#} in-game days." );
			return;
		}
	}

	/// <summary>World reset (host): forget which bosses this session stood; the next populate stands them again where none is standing.</summary>
	public static void ClearWorld()
	{
		Stamped.Clear();
	}

	/// <summary>World save (<see cref="WorldLootSave"/>), host at load: the killed spots of this world (null = none).</summary>
	public static void HostRestoreKills( Dictionary<string, double> kills )
	{
		KilledAtGameHours.Clear();
		if ( kills is null )
			return;
		foreach ( var (key, hours) in kills )
		{
			if ( !string.IsNullOrWhiteSpace( key ) )
				KilledAtGameHours[key] = hours;
		}
	}

	/// <summary>World save (<see cref="WorldLootSave"/>): the killed spots to write (null when there are none).</summary>
	public static Dictionary<string, double> CopyKills()
		=> KilledAtGameHours.Count == 0 ? null : new Dictionary<string, double>( KilledAtGameHours, StringComparer.Ordinal );

	/// <summary>Usage: <c>boss_sites_list</c> - the fixed boss spots of this world (data/boss_sites.json), nearest the camera first.</summary>
	[ConCmd( "boss_sites_list" )]
	public static void ConCmdList()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( !TryGetSpots( scene, out var spots ) )
		{
			Log.Info( "[BossSites] no world is loaded." );
			return;
		}

		var cam = scene.Camera is { } camera && camera.IsValid() ? TerrainWorldUnits.EngineToMeters( camera.WorldPosition ) : Vector3.Zero;
		var hasClock = EnvironmentDayNightCycle.TryGetGameHours( out var now );
		var rows = spots.OrderBy( s => ((s.X - cam.x) * (s.X - cam.x)) + ((s.Y - cam.y) * (s.Y - cam.y)) ).ToList();
		Log.Info( $"[BossSites] {rows.Count} spots (data/boss_sites.json), nearest the camera first:" );
		foreach ( var spot in rows )
		{
			var dist = MathF.Sqrt( ((spot.X - cam.x) * (spot.X - cam.x)) + ((spot.Y - cam.y) * (spot.Y - cam.y)) );
			var state = KilledAtGameHours.TryGetValue( spot.Key, out var killedAt )
				? $"killed at game hour {killedAt:0.#}{(hasClock ? $", back in {Math.Max( 0d, (spot.RespawnAfterDays * 24.0) - (now - killedAt) ):0.#} h" : "")}"
				: Stamped.TryGetValue( spot.Key, out var boss ) && boss.IsValid() ? "standing" : "not stood this session";
			Log.Info( $"  {spot.Key}: X {spot.X:0} m Y {spot.Y:0} m Z {spot.HeightMeters:0.#} m, {dist:0} m away - {state}" );
		}
	}
}
