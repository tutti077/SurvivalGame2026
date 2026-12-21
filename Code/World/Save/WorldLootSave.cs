using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save's generated loot and its leftovers (<see cref="WorldSave"/>, part 3b), in <c>loot.json</c> (Mark
/// 2026-12-14, Q25: "everything stays": a generated chest, scav camp, point of interest or stasis pod that was looted stays
/// looted after a reload, partial contents too).
/// <list type="bullet">
/// <item><b>Generated pieces.</b> The world generator stands camps (<see cref="EnemyCampSpawner"/>), point-of-interest
/// structures (<see cref="PoiSpawner"/>) and underground room chests (<c>TerrainWorldManager.Underground</c>) up again every
/// session from the seed, so they are not in the bases part. Each generated piece has a stable key from its generation
/// (<see cref="PoiKey"/>, <see cref="CampKey"/>, <see cref="RoomKey"/>: site / cell / room and its layout row, never a runtime
/// id). The generator asks <see cref="IsGone"/> before placing it (a piece that was broken or taken down stays gone) and hands
/// the placed piece to <see cref="HostAdoptGenerated"/>, which puts back its storage (an empty list = looted), its
/// <see cref="IWorldSaveState"/> parts (door, campfire, ...) and its hit points; the generator rolls its own loot only when
/// nothing was saved. A site not stamped this session keeps its saved records.</item>
/// <item><b>Dead population slots.</b> A killed scav, camp guard or animal of the biome population waits out its respawn
/// (<see cref="BiomePopulationRegistry"/>: 300 s for camp guards) in play time: the seconds left are saved, so a cleared
/// camp stays cleared after a reload until its timer runs out, and a permanent death stays permanent.</item>
/// <item><b>Stasis pods.</b> Every pod standing in the world (serial, where, door, power, whether its scooter was taken)
/// comes back standing where it landed; an arrival pod comes back as its landing ends, open and powered down.</item>
/// <item><b>The pod serial counter</b> (<see cref="StasisPodSerials"/>), which was its own live-written pod_serials.json.</item>
/// <item><b>Killed fixed bosses</b> (<see cref="BossSites"/>, Mark 2026-12-21): each spot whose boss died, with the in-game hour
/// it died, so the spot stays empty for its respawn days after a reload.</item>
/// </list>
/// Read at the world load (<see cref="Load"/>, before any chunk populates); the pods come back with the bases
/// (<see cref="HostRestore"/>). Written only after that restore this session, never while the scene is torn down.
/// A world without loot.json reads the old pod_serials.json and underground_rooms.json once (a room found there had its
/// chest taken away for good, so it stays gone); they are left on disk and ignored after.
/// </summary>
public static class WorldLootSave
{
	public const string FileName = "loot.json";

	/// <summary>The underground rooms a player had stood in, before 2026-12-14: those rooms got no chest again.</summary>
	public const string LegacyRoomsFileName = "underground_rooms.json";

	/// <summary>A point-of-interest structure's layout row <paramref name="index"/> (site key from <see cref="PoiSites"/>).</summary>
	public static string PoiKey( string siteKey, int index ) => $"poi:{siteKey}:{index}";

	/// <summary>A generated camp's layout row <paramref name="index"/> (the camp's population slot prefix, <see cref="EnemyCampSites"/>).</summary>
	public static string CampKey( string slotPrefix, int index ) => $"camp:{slotPrefix}:{index}";

	/// <summary>An underground room's chest (<see cref="UndergroundRoom.Key"/>).</summary>
	public static string RoomKey( string roomKey ) => $"room:{roomKey}";

	sealed class LootFile
	{
		public int Version { get; set; } = 1;
		/// <summary>Generated piece key -> what it holds now.</summary>
		public Dictionary<string, GeneratedRecord> Generated { get; set; } = new();
		/// <summary>Generated piece keys that were broken or taken down: never stood up again.</summary>
		public List<string> Gone { get; set; } = new();
		public List<DeadSlotRecord> DeadSlots { get; set; } = new();
		public List<PodRecord> Pods { get; set; } = new();
		public long? NextPodSerial { get; set; }
		/// <summary>Fixed boss spots whose boss was killed (<see cref="BossSites"/>): spot key -> game hours of the kill.</summary>
		public Dictionary<string, double> BossSiteKills { get; set; }
	}

	sealed class GeneratedRecord
	{
		/// <summary>Every slot of its storage; all empty = looted. Null on a piece with no storage.</summary>
		public List<InventorySlot> Slots { get; set; }
		public Dictionary<string, string> State { get; set; }
		/// <summary>Only when below full.</summary>
		public float? Health { get; set; }
	}

	sealed class DeadSlotRecord
	{
		public string Key { get; set; }
		/// <summary>Never respawns (a population row without respawn).</summary>
		public bool Permanent { get; set; }
		/// <summary>Play seconds until it may respawn.</summary>
		public double SecondsLeft { get; set; }
	}

	sealed class PodRecord
	{
		public long Serial { get; set; }
		public float[] P { get; set; }
		public float Yaw { get; set; }
		public bool Open { get; set; }
		public bool PoweredDown { get; set; }
		public bool ScooterTaken { get; set; }
	}

	sealed class LegacySerialFile
	{
		public long NextSerial { get; set; } = StasisPodSerials.FirstSerial;
	}

	sealed class LegacyRoomsFile
	{
		public List<string> Found { get; set; } = new();
	}

	/// <summary>The world whose loot.json was read this session (null = no world save: nothing is tracked).</summary>
	static string _loadedWorld;
	/// <summary>The world whose pods were put back this session: only then is the part written.</summary>
	static string _restoredWorld;
	/// <summary>Saved records of generated pieces (from the file, updated by every save so a site not stamped this session keeps its own).</summary>
	static readonly Dictionary<string, GeneratedRecord> _saved = new( StringComparer.Ordinal );
	static readonly HashSet<string> _gone = new( StringComparer.Ordinal );
	/// <summary>Generated pieces standing this session, by key.</summary>
	static readonly Dictionary<string, GameObject> _live = new( StringComparer.Ordinal );
	static List<PodRecord> _pods = new();

	/// <summary>Host / offline, at world load (before any chunk populates): read the part.</summary>
	public static void Load( string worldName )
	{
		Forget();
		_loadedWorld = worldName;

		var file = WorldSave.ReadFile<LootFile>( worldName, FileName );
		long? nextSerial = null;
		if ( file is null )
		{
			// A world saved before this part: the live-written files it replaces
			nextSerial = ReadLegacy<LegacySerialFile>( worldName, StasisPodSerials.FileName )?.NextSerial;
			foreach ( var room in ReadLegacy<LegacyRoomsFile>( worldName, LegacyRoomsFileName )?.Found ?? new() )
			{
				if ( !string.IsNullOrWhiteSpace( room ) )
					_gone.Add( RoomKey( room ) );
			}
		}
		else
		{
			nextSerial = file.NextPodSerial;
			foreach ( var (key, record) in file.Generated ?? new() )
			{
				if ( !string.IsNullOrWhiteSpace( key ) && record is not null )
					_saved[key] = record;
			}
			foreach ( var key in file.Gone ?? new() )
			{
				if ( !string.IsNullOrWhiteSpace( key ) )
					_gone.Add( key );
			}
			foreach ( var slot in file.DeadSlots ?? new() )
			{
				if ( slot is not null && !string.IsNullOrWhiteSpace( slot.Key ) )
					BiomePopulationRegistry.HostRestoreDead( slot.Key, slot.Permanent, slot.SecondsLeft );
			}
			_pods = file.Pods?.Where( p => p is not null ).ToList() ?? new();
			BossSites.HostRestoreKills( file.BossSiteKills );
		}

		StasisPodSerials.HostSetNext( nextSerial ?? StasisPodSerials.FirstSerial );
		Log.Info( $"[WorldSave] loot: {_saved.Count} generated pieces kept, {_gone.Count} gone, {file?.DeadSlots?.Count ?? 0} dead population slots, {_pods.Count} pods, next pod serial {StasisPodSerials.Peek()}." );
	}

	static T ReadLegacy<T>( string worldName, string fileName ) where T : class
	{
		var path = WorldSave.PathOf( worldName, fileName );
		try
		{
			if ( FileSystem.Data.FileExists( path ) )
				return JsonSerializer.Deserialize<T>( FileSystem.Data.ReadAllText( path ), WorldSaveRecipe.JsonOptions );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[WorldSave] could not read {path}: {e.Message}" );
		}
		return null;
	}

	static bool Tracking => _loadedWorld is not null && WorldSave.IsAuthority;

	/// <summary>Host: this generated piece was broken or taken down in an earlier session (or earlier in this one): do not place it.</summary>
	public static bool IsGone( string key ) => Tracking && !string.IsNullOrWhiteSpace( key ) && _gone.Contains( key );

	/// <summary>
	/// Host, right after a generator placed a piece (before its OnStart): track it under <paramref name="key"/> and put back what
	/// the save holds for it. True when its storage came from the save, so the generator must not roll its loot into it.
	/// </summary>
	public static bool HostAdoptGenerated( string key, GameObject piece )
	{
		if ( !Tracking || string.IsNullOrWhiteSpace( key ) || piece is null || !piece.IsValid() )
			return false;

		_live[key] = piece;
		if ( !_saved.TryGetValue( key, out var record ) )
			return false;

		if ( record.Health is float health && piece.Components.Get<BuildPiece>() is { } buildPiece )
			buildPiece.HostRestoreHealth( health );
		WorldBaseSave.LoadState( piece, record.State );
		if ( record.Slots is null )
			return false;

		var container = WorldBaseSave.ContainerOf( piece );
		if ( container is null )
			return false;
		container.HostLoadSlots( record.Slots );
		return true;
	}

	/// <summary>Host / offline, end of the world load (with the bases): put the pods back.</summary>
	public static void HostRestore( string worldName, Scene scene )
	{
		if ( !WorldSave.IsAuthority || scene is null || !scene.IsValid() )
			return;

		_restoredWorld = worldName;
		var pods = 0;
		foreach ( var record in _pods )
		{
			if ( record.P is not { Length: 3 } )
				continue;
			var at = new Vector3( record.P[0], record.P[1], record.P[2] );
			if ( StasisPod.HostRestore( scene, record.Serial, at, record.Yaw, record.Open, record.PoweredDown, record.ScooterTaken ) is not null )
				pods++;
		}
		_pods = new();
		if ( pods > 0 )
			Log.Info( $"[WorldSave] restored {pods} stasis pods in '{worldName}'." );
	}

	/// <summary>
	/// Host / offline: write the part. Skipped (the section is left as it is) before this world's pods were restored, and while
	/// the scene is torn down: generated pieces may already be gone then and would read as broken.
	/// </summary>
	public static bool Save( string worldName, Scene scene, bool sceneClosing )
	{
		if ( sceneClosing || scene is null || !scene.IsValid() )
			return true;
		if ( !string.Equals( _restoredWorld, worldName, StringComparison.OrdinalIgnoreCase ) )
			return true;

		var file = new LootFile();
		foreach ( var (key, piece) in _live.ToList() )
		{
			var buildPiece = piece.IsValid() ? piece.Components.Get<BuildPiece>() : null;
			if ( !piece.IsValid() || buildPiece is { IsBroken: true } )
			{
				// Broken, demolished or collapsed: it stays gone
				_gone.Add( key );
				_saved.Remove( key );
				_live.Remove( key );
				continue;
			}

			var record = Capture( piece, buildPiece );
			if ( record is null )
				_saved.Remove( key );
			else
				_saved[key] = record;
		}

		foreach ( var (key, record) in _saved )
			file.Generated[key] = record;
		file.Gone.AddRange( _gone );
		file.Gone.Sort( StringComparer.Ordinal );

		var now = Time.NowDouble;
		foreach ( var (key, permanent, respawnAt) in BiomePopulationRegistry.CopyDead() )
			file.DeadSlots.Add( new DeadSlotRecord { Key = key, Permanent = permanent, SecondsLeft = permanent ? 0d : Math.Max( 0d, respawnAt - now ) } );

		foreach ( var pod in StasisPod.Registered )
		{
			if ( pod is null || !pod.IsValid() || pod.Serial <= 0 )
				continue;
			// An arrival pod's landing always ends open and powered down: it comes back like that, standing where it lands
			file.Pods.Add( new PodRecord
			{
				Serial = pod.Serial,
				P = new[] { pod.LandPos.x, pod.LandPos.y, pod.LandPos.z },
				Yaw = pod.LandYaw,
				Open = pod.Arrival || pod.IsOpen,
				PoweredDown = pod.Arrival || pod.PoweredDown,
				ScooterTaken = pod.ScooterTaken,
			} );
		}

		file.NextPodSerial = StasisPodSerials.Peek();
		file.BossSiteKills = BossSites.CopyKills();
		return WorldSave.WriteFile( worldName, FileName, file );
	}

	/// <summary>What a generated piece holds now that differs from a fresh one; null when nothing does.</summary>
	static GeneratedRecord Capture( GameObject piece, BuildPiece buildPiece )
	{
		var record = new GeneratedRecord();
		var container = WorldBaseSave.ContainerOf( piece );
		if ( container is not null )
			record.Slots = container.HostCopySlots().ToList();   // kept even when empty: that is the looted state
		record.State = WorldBaseSave.CopyState( piece );
		if ( buildPiece is not null && buildPiece.IsDestructible && buildPiece.Health < buildPiece.MaxHealth - 0.01f )
			record.Health = buildPiece.Health;

		return record.Slots is null && record.State is null && record.Health is null ? null : record;
	}

	/// <summary>The world scene closed (or another load starts): nothing of this world is kept for the next one.</summary>
	public static void Forget()
	{
		_loadedWorld = null;
		_restoredWorld = null;
		_saved.Clear();
		_gone.Clear();
		_live.Clear();
		_pods = new();
		StasisPodSerials.HostSetNext( StasisPodSerials.FirstSerial );
		BossSites.HostRestoreKills( null );
	}
}
