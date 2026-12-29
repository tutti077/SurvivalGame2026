using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save's creatures (<see cref="WorldSave"/>, part 4), in <c>creatures.json</c> (Mark 2026-12-14: "Save everything
/// (time of day, weather, enemies)"; Q23: raids and bosses resume after a reload).
/// <list type="bullet">
/// <item><b>Enemies and animals.</b> Every one alive at the save - in the world (awake or asleep) or held in
/// <see cref="EntityChunkMemory"/> - is written as a memory record: prefab, enemy type / species, tier, max and current
/// health, where it stood and its facing, home, leash rings, its population slot and, for an animal, its calm state and
/// whether it was tamed (and its name). At the next load (<see cref="Load"/>, before any chunk populates) every record is
/// filed back into the entity memory (<see cref="EntityChunkMemory.HostFileSaved"/>): it comes back the way a remembered
/// entity does, once a player is within its kind's return range and its ground is live, so the dormancy and despawn ranges
/// hold from the first frame; its population slot counts as taken, so the chunk's population or camp spawns no second one.
/// Entities without a source prefab (placed in the scene itself, which brings them back) are not written.</item>
/// <item><b>The raid.</b> A raid running at the save (<see cref="BaseRaidSession"/>) is written with its row, ring centre,
/// raiders counted as spawned, wave timer and its living raiders; ended-raid stragglers with how long they have been out.
/// At the end of the load, after the beds are back (<see cref="HostRestore"/>), the raid resumes on the scene's raid
/// session and its raiders are cloned back where they stood. A scene with no raid session, or a raid with no bed left in its
/// ring, gets its raiders back as ordinary enemies (into the entity memory).</item>
/// <item><b>Bosses</b> alive at the save come back at the end of the load where they stood, with their own spawn point,
/// form and hit points (<see cref="BossSpawner.HostRestore"/>); they never go to the entity memory.</item>
/// </list>
/// Written only after the restore ran this session, never while the scene is torn down.
/// </summary>
public static class WorldCreatureSave
{
	public const string FileName = "creatures.json";

	sealed class CreatureFile
	{
		public int Version { get; set; } = 1;
		public List<CreatureRecord> Creatures { get; set; } = new();
		public RaidRecord Raid { get; set; }
		public List<CreatureRecord> Stragglers { get; set; } = new();
		public List<BossRecord> Bosses { get; set; } = new();
	}

	sealed class CreatureRecord
	{
		public string Prefab { get; set; }
		/// <summary>Animal species (null = an enemy).</summary>
		public string Species { get; set; }
		public string AnimalState { get; set; }
		public string EnemyType { get; set; }
		public int Tier { get; set; }
		public float MaxHealth { get; set; }
		/// <summary>0 = full.</summary>
		public float Health { get; set; }
		public float[] P { get; set; }
		public float Yaw { get; set; }
		public float[] Home { get; set; }
		public float[] Leash { get; set; }
		public float LeashWander { get; set; }
		public float LeashMaxTravel { get; set; }
		public string Slot { get; set; }
		public bool SlotRespawn { get; set; }
		public float SlotRespawnDelay { get; set; }
		public bool Tamed { get; set; }
		public string PetName { get; set; }
		/// <summary>Tamed: the owner's save key (the host's player folder name: Steam id + character, matched on Steam id AND player id). Null = nobody.</summary>
		public string Owner { get; set; }
		/// <summary>Tamed: "Follow" / "Stay" (null on saves from before 2026-12-23 = Follow when owned).</summary>
		public string TameMode { get; set; }
		/// <summary>Tamed: where a Stay order holds it.</summary>
		public float[] Stay { get; set; }
		/// <summary>Stragglers: play seconds out since their raid ended.</summary>
		public double SecondsOut { get; set; }
	}

	sealed class RaidRecord
	{
		public string Id { get; set; }
		public float[] Center { get; set; }
		public int Spawned { get; set; }
		public double SecondsToNextWave { get; set; }
		public bool InitialWavePending { get; set; }
		public List<CreatureRecord> Raiders { get; set; } = new();
	}

	sealed class BossRecord
	{
		public string Id { get; set; }
		public float[] P { get; set; }
		public float Yaw { get; set; }
		public float[] Spawn { get; set; }
		public int Form { get; set; } = 1;
		public float Health { get; set; }
	}

	/// <summary>The world whose raid and bosses were put back this session: only then is the part written.</summary>
	static string _restoredWorld;
	/// <summary>Read at load, put back at the end of the load.</summary>
	static RaidRecord _raid;
	static List<CreatureRecord> _stragglers = new();
	static List<BossRecord> _bosses = new();

	/// <summary>Host / offline, at world load (before any chunk populates): file the saved creatures into the entity memory.</summary>
	public static void Load( string worldName, Scene scene )
	{
		Forget();
		var file = WorldSave.ReadFile<CreatureFile>( worldName, FileName );
		if ( file is null )
			return;

		var memory = EntityChunkMemory.Get( scene );
		if ( memory is null )
		{
			Log.Warning( $"[WorldSave] no entity memory in the scene - the creatures of '{worldName}' are not restored." );
			return;
		}

		var filed = 0;
		foreach ( var creature in file.Creatures ?? new() )
		{
			if ( ToMemory( creature ) is { } record )
			{
				memory.HostFileSaved( record );
				filed++;
			}
		}
		_raid = file.Raid;
		_stragglers = file.Stragglers ?? new();
		_bosses = file.Bosses ?? new();
		// filed counts what was offered; wild animals from before the spacing-keyed grid are dropped (EntityChunkMemory)
		Log.Info( $"[WorldSave] creatures: {filed} back into entity memory ({memory.DroppedOldGridAnimals} old-grid wild animals dropped), raid {(_raid is null ? "none" : $"'{_raid.Id}' with {_raid.Raiders?.Count ?? 0} raiders")}, {_stragglers.Count} stragglers, {_bosses.Count} bosses." );
	}

	/// <summary>Host / offline, end of the world load (after the bases, so a raid finds its beds): the raid and the bosses.</summary>
	public static void HostRestore( string worldName, Scene scene )
	{
		if ( !WorldSave.IsAuthority || scene is null || !scene.IsValid() )
			return;

		_restoredWorld = worldName;
		var memory = EntityChunkMemory.Get( scene );
		var session = BaseRaidSession.Instance is { } s && s.IsValid() && s.Scene == scene ? s : null;

		var raiders = 0;
		var asEnemies = 0;
		if ( _raid is not null )
		{
			var center = ToVector( _raid.Center );
			var resumed = session is not null && center is { } c
				&& session.HostResumeRaid( _raid.Id, c, _raid.Spawned, _raid.SecondsToNextWave, _raid.InitialWavePending );
			foreach ( var raider in _raid.Raiders ?? new() )
			{
				if ( resumed )
				{
					var go = CloneLive( raider, scene, beforeSpawn: instance => session.HostAdoptRaider( instance ) );
					if ( go is not null )
						raiders++;
				}
				else if ( ToMemory( raider ) is { } record && memory is not null )
				{
					memory.HostFileSaved( record );
					asEnemies++;
				}
			}
		}

		foreach ( var straggler in _stragglers )
		{
			if ( session is not null )
			{
				if ( CloneLive( straggler, scene, beforeSpawn: null ) is { } go )
					session.HostAdoptStraggler( go, straggler.SecondsOut );
			}
			else if ( ToMemory( straggler ) is { } record && memory is not null )
			{
				memory.HostFileSaved( record );
				asEnemies++;
			}
		}

		var bosses = 0;
		foreach ( var boss in _bosses )
		{
			if ( boss is null || string.IsNullOrWhiteSpace( boss.Id ) || ToVector( boss.P ) is not { } at )
				continue;
			var spawn = ToVector( boss.Spawn ) ?? at;
			if ( BossSpawner.HostRestore( scene, boss.Id, at, boss.Yaw, spawn, boss.Form, boss.Health ) is not null )
				bosses++;
		}

		if ( _raid is not null || _stragglers.Count > 0 || _bosses.Count > 0 )
			Log.Info( $"[WorldSave] restored {raiders} raiders{(asEnemies > 0 ? $" ({asEnemies} raiders back as ordinary enemies: no raid to resume)" : "")}, {bosses} bosses in '{worldName}'." );
		_raid = null;
		_stragglers = new();
		_bosses = new();
	}

	/// <summary>
	/// Host, during the world load: a boss of <paramref name="bossId"/> saved with its spawn point within
	/// <paramref name="toleranceUnits"/> (horizontally) of <paramref name="spawnPosition"/> waits to come back at the end of the
	/// load, so a fixed boss spot (<see cref="BossSites"/>) must not stand a second one there.
	/// </summary>
	public static bool HostHasPendingBoss( string bossId, Vector3 spawnPosition, float toleranceUnits )
	{
		foreach ( var boss in _bosses )
		{
			if ( boss is null || !string.Equals( boss.Id, bossId, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( (ToVector( boss.Spawn ) ?? ToVector( boss.P )) is { } spawn && (spawn - spawnPosition).WithZ( 0f ).Length <= toleranceUnits )
				return true;
		}
		return false;
	}

	/// <summary>
	/// Host / offline: write the part. Skipped (the section is left as it is) before this world's restore ran, and while the
	/// scene is torn down: entities may already be gone then.
	/// </summary>
	public static bool Save( string worldName, Scene scene, bool sceneClosing )
	{
		if ( sceneClosing || scene is null || !scene.IsValid() )
			return true;
		if ( !string.Equals( _restoredWorld, worldName, StringComparison.OrdinalIgnoreCase ) )
			return true;

		var file = new CreatureFile();
		var session = BaseRaidSession.Instance is { } s && s.IsValid() && s.Scene == scene ? s : null;
		if ( session?.HostActiveRaidId is { } raidId )
		{
			file.Raid = new RaidRecord
			{
				Id = raidId,
				Center = FromVector( session.RaidCenter ),
				Spawned = session.HostSpawnedCount,
				SecondsToNextWave = session.HostSecondsToNextWave,
				InitialWavePending = session.HostInitialWavePending,
			};
		}

		foreach ( var brain in scene.GetAllComponents<EntityBrain>() )
		{
			if ( !IsSavable( brain, brain?.Vitals ) || brain.Components.Get<PlayerVitals>() is not null )
				continue;

			if ( brain.Components.Get<BossEntity>() is { } boss )
			{
				if ( !boss.IsDefeated && !string.IsNullOrWhiteSpace( boss.BossId ) )
				{
					file.Bosses.Add( new BossRecord
					{
						Id = boss.BossId,
						P = FromVector( brain.WorldPosition ),
						Yaw = brain.WorldRotation.Yaw(),
						Spawn = FromVector( boss.SpawnPosition ),
						Form = boss.Form,
						Health = brain.Vitals?.CurrentHealth ?? 0f,
					} );
				}
				continue;
			}

			var record = FromMemory( EntityChunkMemory.Describe( brain ) );
			if ( record is null )
				continue;
			if ( brain.IsRaider && file.Raid is not null )
				file.Raid.Raiders.Add( record );
			else if ( brain.WasRaider )
			{
				record.SecondsOut = session?.HostStragglerSeconds( brain.GameObject ) ?? 0d;
				file.Stragglers.Add( record );
			}
			else
				file.Creatures.Add( record );
		}

		foreach ( var animal in scene.GetAllComponents<AnimalBrain>() )
		{
			if ( IsSavable( animal, animal?.Vitals ) && FromMemory( EntityChunkMemory.Describe( animal ) ) is { } record )
				file.Creatures.Add( record );
		}

		var memory = EntityChunkMemory.Get( scene );
		if ( memory is not null )
		{
			foreach ( var remembered in memory.SnapshotRecords() )
			{
				if ( FromMemory( remembered ) is { } record )
					file.Creatures.Add( record );
			}
		}

		return WorldSave.WriteFile( worldName, FileName, file );
	}

	/// <summary>The world scene closed (or another load starts).</summary>
	public static void Forget()
	{
		_restoredWorld = null;
		_raid = null;
		_stragglers = new();
		_bosses = new();
	}

	static bool IsSavable( Component brain, EntityVitals vitals ) =>
		brain is not null && brain.IsValid() && brain.Enabled && brain.GameObject.IsValid() && vitals is not null && !vitals.IsDead;

	/// <summary>Raiders and stragglers come back live (their raid session owns them): cloned where they stood, health and all.</summary>
	static GameObject CloneLive( CreatureRecord creature, Scene scene, Action<GameObject> beforeSpawn )
	{
		var record = ToMemory( creature );
		if ( record is null || record.Species is not null )
			return null;

		var instance = BiomePopulationScatter.ClonePrefab( record.PrefabPath );
		if ( instance is null || !instance.IsValid() )
		{
			Log.Warning( $"[WorldSave] could not clone '{record.PrefabPath}' - a saved raider is not restored." );
			return null;
		}

		instance.Parent = scene;
		instance.WorldPosition = record.WorldPosition;
		instance.WorldRotation = Rotation.FromYaw( record.YawDegrees );
		EntityEnemySetup.Configure( instance, record.EnemyType, record.Tier, record.MaxHealth, record.PrefabPath );
		instance.Components.Get<EntityBrain>()?.SetHomePosition( record.HomePosition );
		if ( record.CurrentHealth > 0f )
			instance.Components.Get<EntityVitals>()?.RestoreHealth( record.CurrentHealth );
		beforeSpawn?.Invoke( instance );

		if ( MultiplayerLobby.WorldIsNetworked && !HostNetworkSpawn.TrySpawn( instance ) )
		{
			Log.Warning( $"[WorldSave] NetworkSpawn failed for '{record.PrefabPath}' - destroying local clone." );
			instance.Destroy();
			return null;
		}
		return instance;
	}

	static CreatureRecord FromMemory( EntityMemoryRecord m )
	{
		if ( m is null || string.IsNullOrWhiteSpace( m.PrefabPath ) )
			return null;
		return new CreatureRecord
		{
			Prefab = m.PrefabPath,
			Species = m.Species?.ToString(),
			AnimalState = m.Species is null ? null : m.AnimalState.ToString(),
			EnemyType = m.EnemyType.ToString(),
			Tier = m.Tier,
			MaxHealth = m.MaxHealth,
			Health = m.CurrentHealth,
			P = FromVector( m.WorldPosition ),
			Yaw = m.YawDegrees,
			Home = FromVector( m.HomePosition ),
			Leash = m.LeashWanderDistance > 0f ? FromVector( m.LeashCenter ) : null,
			LeashWander = m.LeashWanderDistance,
			LeashMaxTravel = m.LeashMaxTravelDistance,
			Slot = string.IsNullOrWhiteSpace( m.SlotKey ) ? null : m.SlotKey,
			SlotRespawn = m.SlotRespawn,
			SlotRespawnDelay = m.SlotRespawnDelaySeconds,
			Tamed = m.Tamed,
			PetName = m.Tamed ? m.PetName : null,
			Owner = m.Tamed && !string.IsNullOrWhiteSpace( m.OwnerKey ) ? m.OwnerKey : null,
			TameMode = m.Tamed ? m.TameMode.ToString() : null,
			Stay = m.Tamed && m.StayPoint is { } stay ? FromVector( stay ) : null,
		};
	}

	static EntityMemoryRecord ToMemory( CreatureRecord c )
	{
		if ( c is null || string.IsNullOrWhiteSpace( c.Prefab ) || ToVector( c.P ) is not { } at )
			return null;

		AnimalSpecies? species = null;
		if ( !string.IsNullOrWhiteSpace( c.Species ) )
		{
			if ( !Enum.TryParse<AnimalSpecies>( c.Species, true, out var parsed ) )
			{
				Log.Warning( $"[WorldSave] unknown animal species '{c.Species}' in the save - skipped." );
				return null;
			}
			species = parsed;
		}

		var enemyType = default( EnemyType );
		if ( !string.IsNullOrWhiteSpace( c.EnemyType ) && !Enum.TryParse( c.EnemyType, true, out enemyType ) )
		{
			Log.Warning( $"[WorldSave] unknown enemy type '{c.EnemyType}' in the save - skipped." );
			return null;
		}

		var record = new EntityMemoryRecord
		{
			PrefabPath = c.Prefab.Trim(),
			Species = species,
			EnemyType = enemyType,
			Tier = Math.Max( 1, c.Tier ),
			MaxHealth = Math.Max( 0f, c.MaxHealth ),
			CurrentHealth = Math.Max( 0f, c.Health ),
			WorldPosition = at,
			YawDegrees = c.Yaw,
			HomePosition = ToVector( c.Home ) ?? at,
			LeashCenter = ToVector( c.Leash ) ?? default,
			LeashWanderDistance = c.Leash is null ? 0f : c.LeashWander,
			LeashMaxTravelDistance = c.Leash is null ? 0f : c.LeashMaxTravel,
			SlotKey = string.IsNullOrWhiteSpace( c.Slot ) ? null : c.Slot,
			SlotRespawn = c.SlotRespawn,
			SlotRespawnDelaySeconds = c.SlotRespawnDelay,
			RememberedAt = Time.NowDouble,
			Tamed = species is not null && c.Tamed,
			PetName = c.PetName,
			OwnerKey = string.IsNullOrWhiteSpace( c.Owner ) ? null : c.Owner.Trim(),
			StayPoint = ToVector( c.Stay ),
		};
		if ( !string.IsNullOrWhiteSpace( c.TameMode ) && Enum.TryParse<AnimalTameMode>( c.TameMode, true, out var tameMode ) )
			record.TameMode = tameMode;
		if ( species is not null && !string.IsNullOrWhiteSpace( c.AnimalState ) && Enum.TryParse<AnimalAiState>( c.AnimalState, true, out var state ) )
			record.AnimalState = state;
		return record;
	}

	static float[] FromVector( Vector3 v ) => new[] { v.x, v.y, v.z };

	static Vector3? ToVector( float[] a ) => a is { Length: 3 } ? new Vector3( a[0], a[1], a[2] ) : null;
}
