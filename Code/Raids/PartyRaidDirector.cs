using System;
using System.Collections.Generic;
using System.Text;
using Sandbox;

namespace Survival;

/// <summary>
/// Party raids (Mark 2026-12-15: "if the players interaction with the game dips we can give them something exciting by
/// throwing some enemies at them ... a pack of ferals attacking out of seemingly nowhere"). Host, every scene, once a
/// second: each player is judged on their own against <c>data/party_raids.json</c> (<see cref="PartyRaidCatalog"/>) -
/// world old enough, a day since their last party raid, no death lately, a weapon in the bag or hotbar, far from their
/// bed, and no attack started for <see cref="PartyRaidData.NoAttackSeconds"/>. When all hold, a pack of ferals spawns
/// behind them (outside their view cone, on standable dry ground) and hunts them: each feral is provoked onto that player
/// every check, so it keeps coming even after losing sight. The raid ends when the pack is dead, the player dies, the
/// pack has lost them (all past <see cref="PartyRaidData.GiveUpMeters"/>) or the time runs out; the survivors settle
/// where they stand and vanish once nobody can see them (<see cref="BaseRaidSession"/>'s straggler rule).
/// <para>
/// A separate director from the base raid (<see cref="BaseRaidSession"/>, which besieges a bed); it shares the enemy
/// rows (<see cref="BaseRaidEnemyData"/>), the spawn path (<see cref="EntityEnemySetup.Configure"/> + network spawn)
/// and the straggler sight test. Attacks reach it through <see cref="HostNoteAttack"/> (every host attack start in
/// <see cref="PlayerCombat"/>); deaths are read off <see cref="PlayerVitals.DeathCount"/>. The last raid's day is kept
/// per player per world in their position file (<see cref="WorldPlayerSpawn"/>, main.scene); other scenes keep it for
/// the session. Nothing here is synced: the ferals are ordinary network-spawned entities, so joined clients see them.
/// </para>
/// </summary>
public sealed class PartyRaidDirector : GameObjectSystem
{
	/// <summary>Players are judged this often - not per frame.</summary>
	const double CheckSeconds = 1d;
	/// <summary>No ground for the pack: try that player again after this long instead of every check.</summary>
	const double NoSpotRetrySeconds = 30d;
	/// <summary>A hand-built scene growing its nav for the pack: spawn anyway after this long.</summary>
	const double NavWaitMaxSeconds = 10d;
	const int SpawnPointAttempts = 12;
	/// <summary>Water deeper than this over a spot rules it out (m).</summary>
	const float MaxSpawnWaterMeters = 0.3f;
	/// <summary>Nav grown around the player reaches this far past the spawn ring (m), like the base raid's margin.</summary>
	const float NavMarginMeters = 20f;
	const float ProbeUp = 2048f;
	const float ProbeDown = 4096f;

	sealed class PlayerTrack
	{
		public GameObject Pawn;
		/// <summary>Host time of the last attack started; first sight counts as one, so a fresh arrival gets the full grace.</summary>
		public double LastAttackAt;
		public double LastDeathAt = double.NegativeInfinity;
		public int DeathCount;
		/// <summary>Last raid, in-game days since day 1 dawn (below 0 = never), for a pawn <see cref="WorldPlayerSpawn"/> does not keep.</summary>
		public double SessionLastRaidDays = -1d;
		public double NextTryAt;
		public PartyRaid Raid;
	}

	sealed class PartyRaid
	{
		public PlayerTrack Track;
		/// <summary>party_raid_now: ignores the rules and does not count as the player's raid of the day.</summary>
		public bool Forced;
		public bool Spawned;
		public double StartedAt;
		public double NavWaitUntil;
		public int TargetDeathsAtSpawn;
		public readonly List<GameObject> Ferals = new();
	}

	readonly Dictionary<GameObject, PlayerTrack> _tracks = new();
	readonly List<GameObject> _gone = new();
	/// <summary>Survivors of ended raids, wandering - despawned once out a while and nobody can see them.</summary>
	readonly List<(GameObject feral, double since)> _stragglers = new();
	double _nextCheckAt;

	static bool HasHostAuthority => !Networking.IsActive || Networking.IsHost;

	public PartyRaidDirector( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, Tick, "PartyRaidDirector" );
	}

	/// <summary>
	/// Host, from every attack start in <see cref="PlayerCombat"/> (a swing, a bow shot, a bola throw, a shove, the Deadshot
	/// volley, the Downward Strike dive): this player is busy, their quiet clock starts over. Entities and anything that is
	/// not a tracked player are ignored.
	/// </summary>
	public static void HostNoteAttack( GameObject pawn )
	{
		if ( pawn is null || !pawn.IsValid() || !HasHostAuthority )
			return;

		var director = pawn.Scene?.GetSystem<PartyRaidDirector>();
		if ( director is not null && director._tracks.TryGetValue( pawn, out var track ) )
			track.LastAttackAt = Time.NowDouble;
	}

	void Tick()
	{
		if ( Scene is null || !Scene.IsValid() || Scene.IsEditor || !HasHostAuthority )
			return;

		var now = Time.NowDouble;
		if ( now < _nextCheckAt )
			return;
		_nextCheckAt = now + CheckSeconds;

		var data = PartyRaidCatalog.Settings;
		RefreshTracks( now );

		foreach ( var track in _tracks.Values )
		{
			if ( track.Raid is not null )
			{
				TickRaid( track.Raid, data, now );
				continue;
			}

			if ( now >= track.NextTryAt && Evaluate( track, data, now, null ) )
				StartRaid( track, data, now, forced: false );
		}

		if ( _stragglers.Count > 0 )
			TickStragglers( now );
	}

	// ------------------------------------------------------------------
	// Players
	// ------------------------------------------------------------------

	static bool IsPlayerPawn( GameObject pawn ) =>
		pawn is not null && pawn.IsValid()
		&& pawn.Components.Get<EntityBrain>() is null
		&& pawn.Components.Get<PlayerController>() is not null;

	/// <summary>Start tracking new player pawns, notice deaths, drop pawns that are gone (their raid ends).</summary>
	void RefreshTracks( double now )
	{
		foreach ( var vitals in Scene.GetAllComponents<PlayerVitals>() )
		{
			var pawn = vitals?.GameObject;
			if ( !IsPlayerPawn( pawn ) )
				continue;

			if ( !_tracks.TryGetValue( pawn, out var track ) )
			{
				_tracks[pawn] = new PlayerTrack { Pawn = pawn, LastAttackAt = now, DeathCount = vitals.DeathCount };
				continue;
			}

			if ( vitals.DeathCount != track.DeathCount )
			{
				track.DeathCount = vitals.DeathCount;
				track.LastDeathAt = now;
			}
		}

		_gone.Clear();
		foreach ( var pawn in _tracks.Keys )
		{
			if ( pawn is null || !pawn.IsValid() )
				_gone.Add( pawn );
		}

		foreach ( var pawn in _gone )
		{
			if ( _tracks.Remove( pawn, out var track ) && track.Raid is not null )
				EndRaid( track.Raid, "the player left", now );
		}
	}

	/// <summary>In-game days since day 1 dawn; false when the scene has no running day cycle.</summary>
	static bool TryGetWorldDays( out double days )
	{
		days = 0d;
		if ( !EnvironmentDayNightCycle.TryGetGameHours( out var hours ) )
			return false;
		days = hours / 24d;
		return true;
	}

	static double LastRaidDays( PlayerTrack track ) =>
		WorldPlayerSpawn.HostTryGetLastPartyRaid( track.Pawn, out var days ) ? days : track.SessionLastRaidDays;

	static void NoteRaidDay( PlayerTrack track, double days )
	{
		track.SessionLastRaidDays = days;
		WorldPlayerSpawn.HostNotePartyRaid( track.Pawn, days );
	}

	/// <summary>A blocking melee weapon (not a torch or lantern), a bow or a bola - anything the player could fight a pack with.</summary>
	static bool IsWeapon( in InventorySlot slot )
	{
		if ( slot.IsEmpty || string.IsNullOrWhiteSpace( slot.ResourceId ) )
			return false;

		var id = slot.ResourceId;
		return EquipmentCatalog.HasAction( id, EquippedItemActions.PrimaryRanged )
			|| EquipmentCatalog.HasAction( id, EquippedItemActions.Bola )
			|| (EquipmentCatalog.HasAction( id, EquippedItemActions.PrimaryMelee ) && EquipmentCatalog.HasAction( id, EquippedItemActions.Block ));
	}

	static bool TryFindWeapon( GameObject pawn, out string weaponId )
	{
		weaponId = null;
		if ( pawn.Components.Get<PlayerHotbar>() is { } hotbar )
		{
			foreach ( var slot in hotbar.Slots )
			{
				if ( !IsWeapon( slot ) )
					continue;
				weaponId = slot.ResourceId;
				return true;
			}
		}

		if ( pawn.Components.Get<PlayerInventory>() is { } inventory )
		{
			foreach ( var slot in inventory.Slots )
			{
				if ( !IsWeapon( slot ) )
					continue;
				weaponId = slot.ResourceId;
				return true;
			}
		}

		return false;
	}

	/// <summary>Where "home" is for the distance rule: the claimed standing bed, else the pod landing (main.scene), else the scene spawn, else the world origin.</summary>
	static Vector3 ResolveHome( GameObject pawn, PlayerVitals vitals, out string kind )
	{
		if ( BuildBed.TryFindClaimedBy( pawn, out var bed ) )
		{
			kind = "bed";
			return bed.GameObject.WorldPosition;
		}

		if ( WorldPlayerSpawn.TryGetLanding( pawn, out var landing, out _ ) )
		{
			kind = "pod landing";
			return landing;
		}

		if ( vitals is not null && vitals.TryResolveSpawnTransform( out var spawn, out _ ) )
		{
			kind = "spawn point";
			return spawn;
		}

		kind = "world origin";
		return Vector3.Zero;
	}

	/// <summary>
	/// Does every rule hold for <paramref name="track"/> right now? With <paramref name="lines"/> each rule is also written
	/// out (party_raid_status); without it the check stops at the first rule that fails.
	/// </summary>
	bool Evaluate( PlayerTrack track, PartyRaidData data, double now, List<string> lines )
	{
		var pawn = track.Pawn;
		var vitals = pawn.Components.Get<PlayerVitals>();
		var all = true;

		bool Rule( bool ok, string text )
		{
			lines?.Add( $"  {(ok ? "ok " : "NO ")} {text}" );
			all &= ok;
			return ok || lines is not null;
		}

		// Can be raided at all: alive, out of the pod, not in the hub (3 km under the map).
		var alive = vitals is not null && vitals.CurrentHealth > 0.001f;
		var inPod = pawn.Components.Get<PlayerMovement>() is { PodLocked: true };
		var inHub = HubWorld.Encloses( pawn.WorldPosition );
		if ( !Rule( alive && !inPod && !inHub, alive ? inPod ? "in the stasis pod" : inHub ? "in the hub" : "alive, in the world" : "dead" ) )
			return false;

		var hasClock = TryGetWorldDays( out var worldDays );
		if ( !Rule( hasClock && worldDays >= data.MinWorldAgeDays,
			hasClock ? $"world age {worldDays:0.00} / {data.MinWorldAgeDays:0.##} days" : "world age unknown (no day cycle in this scene)" ) )
			return false;

		var last = LastRaidDays( track );
		// A last raid "in the future" is an older save loaded over a newer one: count it as never.
		var sinceLast = last < 0d || last > worldDays ? double.PositiveInfinity : worldDays - last;
		if ( !Rule( sinceLast >= data.DaysBetweenRaids,
			double.IsPositiveInfinity( sinceLast ) ? "no party raid yet" : $"last party raid {sinceLast:0.00} / {data.DaysBetweenRaids:0.##} days ago" ) )
			return false;

		var sinceDeath = now - track.LastDeathAt;
		if ( !Rule( sinceDeath >= data.NoDeathSeconds,
			double.IsNegativeInfinity( track.LastDeathAt ) ? "no death this session" : $"last death {sinceDeath:0} / {data.NoDeathSeconds:0} s ago" ) )
			return false;

		var armed = TryFindWeapon( pawn, out var weaponId );
		if ( !Rule( armed, armed ? $"weapon in bag / hotbar ({weaponId})" : "no weapon in bag / hotbar" ) )
			return false;

		var home = ResolveHome( pawn, vitals, out var homeKind );
		var fromHomeMeters = TerrainWorldUnits.EngineToMeters( (pawn.WorldPosition - home).WithZ( 0f ).Length );
		if ( !Rule( fromHomeMeters >= data.MinDistanceFromBedMeters, $"{fromHomeMeters:0} / {data.MinDistanceFromBedMeters:0} m from their {homeKind}" ) )
			return false;

		var quiet = now - track.LastAttackAt;
		Rule( quiet >= data.NoAttackSeconds, $"no attack for {quiet:0} / {data.NoAttackSeconds:0} s" );
		return all;
	}

	// ------------------------------------------------------------------
	// Raid
	// ------------------------------------------------------------------

	void StartRaid( PlayerTrack track, PartyRaidData data, double now, bool forced )
	{
		var pawn = track.Pawn;
		BuildNavMeshSync.EnsureBuildTraversalSettings( Scene );
		// Hand-built scenes only mesh a bubble round the first pawn; streamed worlds bake per chunk (a no-op there).
		BuildNavMeshSync.EnsureNavCoversArea( Scene, pawn.WorldPosition,
			TerrainWorldUnits.MetersToEngine( Math.Max( 1f, data.SpawnMaxDistanceMeters ) + NavMarginMeters ) );

		track.Raid = new PartyRaid { Track = track, Forced = forced, StartedAt = now, NavWaitUntil = now + NavWaitMaxSeconds };
		TrySpawnPack( track.Raid, data, now );
	}

	/// <summary>Players connected right now: every connection on a networked world (the host included), 1 offline.</summary>
	static int ConnectedPlayers() => Networking.IsActive ? Math.Max( 1, Connection.All.Count ) : 1;

	/// <summary>Pack size: packSize, plus packPerExtraPlayer for each connected player beyond the first.</summary>
	static int PackSizeNow( PartyRaidData data )
		=> Math.Max( 1, data.PackSize + Math.Max( 0, data.PackPerExtraPlayer ) * ( ConnectedPlayers() - 1 ) );

	/// <summary>The pack comes in once the nav is not generating (or the wait ran out).</summary>
	void TrySpawnPack( PartyRaid raid, PartyRaidData data, double now )
	{
		if ( raid.Spawned || (BuildNavMeshSync.IsNavGenerating( Scene ) && now < raid.NavWaitUntil) )
			return;

		var track = raid.Track;
		var pawn = track.Pawn;
		if ( !TryPickPackCentre( pawn, data, out var centre ) )
		{
			Log.Warning( $"[PartyRaid] No standable dry ground {data.SpawnMinDistanceMeters:0}-{data.SpawnMaxDistanceMeters:0} m behind {pawn.Name} - trying again in {NoSpotRetrySeconds:0} s." );
			track.Raid = null;
			track.NextTryAt = now + NoSpotRetrySeconds;
			return;
		}

		var spread = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, data.PackSpreadMeters ) );
		var size = PackSizeNow( data );
		for ( var i = 0; i < size; i++ )
		{
			var enemy = BaseRaidEnemyData.PickByWeight( data.Enemies );
			if ( enemy is null )
			{
				Log.Warning( "[PartyRaid] data/party_raids.json has no enemies with weight > 0 - no pack." );
				break;
			}

			var at = i == 0 ? centre : PickPackMemberSpot( centre, spread );
			if ( TrySpawnFeral( enemy, at, pawn ) is { } feral )
				raid.Ferals.Add( feral );
		}

		if ( raid.Ferals.Count == 0 )
		{
			track.Raid = null;
			track.NextTryAt = now + NoSpotRetrySeconds;
			return;
		}

		raid.Spawned = true;
		raid.StartedAt = now;
		raid.TargetDeathsAtSpawn = pawn.Components.Get<PlayerVitals>()?.DeathCount ?? 0;
		var hasClock = TryGetWorldDays( out var worldDays );
		if ( !raid.Forced && hasClock )
			NoteRaidDay( track, worldDays );
		var day = hasClock ? $"world day {worldDays:0.00}" : "no day clock";
		Log.Info( $"[PartyRaid] {(raid.Forced ? "Forced pack" : "Pack")} of {raid.Ferals.Count} on {pawn.Name} at {centre} ({TerrainWorldUnits.EngineToMeters( (centre - pawn.WorldPosition).WithZ( 0f ).Length ):0} m behind, {day})." );
	}

	void TickRaid( PartyRaid raid, PartyRaidData data, double now )
	{
		if ( !raid.Spawned )
		{
			TrySpawnPack( raid, data, now );
			return;
		}

		raid.Ferals.RemoveAll( f => f is null || !f.IsValid() || f.Components.Get<EntityVitals>() is { IsDead: true } );

		var target = raid.Track.Pawn;
		var vitals = target.IsValid() ? target.Components.Get<PlayerVitals>() : null;
		string over = null;
		if ( raid.Ferals.Count == 0 )
			over = "the pack is dead";
		else if ( vitals is null || vitals.CurrentHealth <= 0.001f || vitals.DeathCount != raid.TargetDeathsAtSpawn )
			over = "the player died";
		else if ( now - raid.StartedAt >= data.MaxRaidSeconds )
			over = $"time ran out ({data.MaxRaidSeconds:0} s)";
		else if ( !AnyFeralWithin( raid, target.WorldPosition, TerrainWorldUnits.MetersToEngine( Math.Max( 1f, data.GiveUpMeters ) ) ) )
			over = $"the pack lost the player (all past {data.GiveUpMeters:0} m)";

		if ( over is not null )
		{
			EndRaid( raid, over, now );
			return;
		}

		// Keep them on this player: a feral that lost sight (searching, idle, wandering) is put back on the chase. One that
		// is already fighting (maybe someone who stepped in), breaching or retreating hurt is left to its own AI.
		foreach ( var feral in raid.Ferals )
		{
			if ( feral.Components.Get<EntityBrain>() is { } brain
			     && brain.CurrentState is EnemyAiState.Idle or EnemyAiState.Wander or EnemyAiState.Searching )
				brain.HostProvoke( target );
		}
	}

	static bool AnyFeralWithin( PartyRaid raid, Vector3 point, float units )
	{
		var sq = units * units;
		foreach ( var feral in raid.Ferals )
		{
			if ( (feral.WorldPosition - point).LengthSquared <= sq )
				return true;
		}
		return false;
	}

	/// <summary>The survivors settle where they stand (ordinary feral AI from here) and later vanish out of sight.</summary>
	void EndRaid( PartyRaid raid, string why, double now )
	{
		foreach ( var feral in raid.Ferals )
		{
			if ( feral is null || !feral.IsValid() )
				continue;
			feral.Components.Get<EntityBrain>()?.SetHomePosition( feral.WorldPosition );
			_stragglers.Add( (feral, now) );
		}

		var pawnName = raid.Track.Pawn.IsValid() ? raid.Track.Pawn.Name : "a player who left";
		Log.Info( $"[PartyRaid] Raid on {pawnName} over: {why}; {raid.Ferals.Count} feral(s) left to wander." );
		raid.Ferals.Clear();
		if ( raid.Track.Raid == raid )
			raid.Track.Raid = null;
	}

	void TickStragglers( double now )
	{
		for ( var i = _stragglers.Count - 1; i >= 0; i-- )
		{
			var (feral, since) = _stragglers[i];
			// Gone, or dead (its body is the entity's own business: loot, ragdoll).
			if ( feral is null || !feral.IsValid() || feral.Components.Get<EntityVitals>() is { IsDead: true } )
			{
				_stragglers.RemoveAt( i );
				continue;
			}

			var running = now - since;
			if ( running < BaseRaidSession.StragglerMinSeconds )
				continue;
			if ( running < BaseRaidSession.StragglerMaxSeconds && BaseRaidSession.IsSeenByAnyPlayer( Scene, feral ) )
				continue;

			feral.Destroy();
			_stragglers.RemoveAt( i );
		}
	}

	// ------------------------------------------------------------------
	// Spawning
	// ------------------------------------------------------------------

	/// <summary>A spot spawnMin..spawnMax out, outside the player's view cone (behind and to the sides), on standable dry ground.</summary>
	bool TryPickPackCentre( GameObject pawn, PartyRaidData data, out Vector3 centre )
	{
		centre = default;
		var min = TerrainWorldUnits.MetersToEngine( Math.Max( 1f, data.SpawnMinDistanceMeters ) );
		var max = Math.Max( min, TerrainWorldUnits.MetersToEngine( data.SpawnMaxDistanceMeters ) );
		var controller = pawn.Components.Get<PlayerController>();
		var eyeYaw = controller is not null ? controller.EyeAngles.yaw : pawn.WorldRotation.Yaw();
		// Degrees either side of straight behind that stay outside the view cone.
		var behindSpread = 180f - Math.Clamp( data.ViewConeHalfDegrees, 0f, 179f );
		var origin = pawn.WorldPosition;

		for ( var attempt = 0; attempt < SpawnPointAttempts; attempt++ )
		{
			var yaw = eyeYaw + 180f + Sandbox.Game.Random.Float( -behindSpread, behindSpread );
			var flat = origin + Rotation.FromYaw( yaw ) * Vector3.Forward * Sandbox.Game.Random.Float( min, max );
			if ( TryGroundSpot( flat, origin.z, out centre ) )
				return true;
		}

		return false;
	}

	/// <summary>A pack member's own spot within <paramref name="spreadUnits"/> of the pack's; the pack's spot itself when none is found.</summary>
	Vector3 PickPackMemberSpot( Vector3 centre, float spreadUnits )
	{
		if ( spreadUnits <= 1f )
			return centre;

		for ( var attempt = 0; attempt < 3; attempt++ )
		{
			var offset = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ) * Vector3.Forward
				* Sandbox.Game.Random.Float( spreadUnits * 0.4f, spreadUnits );
			if ( TryGroundSpot( centre + offset, centre.z, out var spot ) )
				return spot;
		}

		return centre;
	}

	bool TryGroundSpot( Vector3 flat, float referenceZ, out Vector3 spot )
	{
		spot = default;
		var tr = Scene.Trace.Ray( flat.WithZ( referenceZ + ProbeUp ), flat.WithZ( referenceZ - ProbeDown ) )
			.Radius( 8f )
			.UsePhysicsWorld()
			.WithoutTags( "player", "enemy", "animal", "buildpreview", ShelterProbe.BuildPieceTag, "water" )
			.Run();

		if ( !tr.Hit || tr.Normal.z < 0.35f )
			return false;

		// The trace looks through water to the bed: a spot under more than ankle-deep water is no ambush spot.
		if ( WaterProbe.TryGetSurfaceZ( Scene, tr.HitPosition, out var surfaceZ )
		     && surfaceZ - tr.HitPosition.z > TerrainWorldUnits.MetersToEngine( MaxSpawnWaterMeters ) )
			return false;

		if ( HubWorld.Encloses( tr.HitPosition ) )
			return false;

		spot = tr.HitPosition;
		return true;
	}

	/// <summary>One feral, set up like a base raider (<see cref="EntityEnemySetup.Configure"/>), facing and provoked onto <paramref name="target"/>.</summary>
	GameObject TrySpawnFeral( BaseRaidEnemyData enemy, Vector3 position, GameObject target )
	{
		var enemyType = enemy.ResolveEnemyType();
		var instance = BuildPrefabUtility.GetTemplate( enemy.Prefab )?.Clone();
		if ( instance is null || !instance.IsValid() )
		{
			Log.Warning( $"[PartyRaid] Failed to clone prefab '{enemy.Prefab}' for {enemyType}." );
			return null;
		}

		instance.Parent = Scene;
		instance.WorldPosition = position;
		instance.WorldRotation = Rotation.LookAt( (target.WorldPosition - position).WithZ( 0f ), Vector3.Up );

		EntityEnemySetup.Configure( instance, enemyType, enemy.Tier, enemy.Health, enemy.Prefab );
		instance.Components.Get<EntityBrain>()?.HostProvoke( target );

		// Clone alone is host-local - remotes never see the entity without NetworkSpawn.
		if ( MultiplayerLobby.WorldIsNetworked && !HostNetworkSpawn.TrySpawn( instance ) )
		{
			Log.Warning( $"[PartyRaid] NetworkSpawn failed for '{enemy.Prefab}' - destroying local clone." );
			instance.Destroy();
			return null;
		}

		return instance;
	}

	// ------------------------------------------------------------------
	// Console
	// ------------------------------------------------------------------

	static PartyRaidDirector FindHostDirector( string command )
	{
		if ( !HasHostAuthority )
		{
			Log.Warning( $"[PartyRaid] {command}: host only (the host judges every player)." );
			return null;
		}

		var director = Sandbox.Game.ActiveScene?.GetSystem<PartyRaidDirector>();
		if ( director is null )
			Log.Warning( $"[PartyRaid] {command}: no scene running." );
		return director;
	}

	/// <summary><c>party_raid_status [reload]</c>: every player's rules, one line each, and whether a raid runs on them.</summary>
	[ConCmd( "party_raid_status" )]
	public static void ConCmdStatus( string arg = null )
	{
		if ( string.Equals( arg?.Trim(), "reload", StringComparison.OrdinalIgnoreCase ) )
			PartyRaidCatalog.Reload();

		var director = FindHostDirector( "party_raid_status" );
		if ( director is null )
			return;

		var now = Time.NowDouble;
		var data = PartyRaidCatalog.Settings;
		director.RefreshTracks( now );

		var sb = new StringBuilder();
		sb.AppendLine( $"[PartyRaid] pack {PackSizeNow( data )} ({data.PackSize} + {data.PackPerExtraPlayer} per extra player, {ConnectedPlayers()} connected) from {data.SpawnMinDistanceMeters:0}-{data.SpawnMaxDistanceMeters:0} m outside a {data.ViewConeHalfDegrees:0}° view cone; gives up past {data.GiveUpMeters:0} m or after {data.MaxRaidSeconds:0} s; {director._stragglers.Count} survivor(s) wandering." );
		if ( director._tracks.Count == 0 )
			sb.AppendLine( "  no player pawns in this scene." );

		var lines = new List<string>();
		foreach ( var track in director._tracks.Values )
		{
			if ( track.Raid is { } raid )
			{
				sb.AppendLine( raid.Spawned
					? $"{track.Pawn.Name}: RAID RUNNING{(raid.Forced ? " (forced)" : "")} - {raid.Ferals.Count} feral(s), {now - raid.StartedAt:0} s in."
					: $"{track.Pawn.Name}: RAID STARTING - waiting for nav." );
				continue;
			}

			lines.Clear();
			var ready = director.Evaluate( track, data, now, lines );
			var retry = now < track.NextTryAt ? $" (no ground found last try - again in {track.NextTryAt - now:0} s)" : "";
			sb.AppendLine( $"{track.Pawn.Name}: {(ready ? "READY - a pack comes on the next check" : "no raid yet")}{retry}" );
			foreach ( var line in lines )
				sb.AppendLine( line );
		}

		Log.Info( sb.ToString().TrimEnd() );
	}

	/// <summary><c>party_raid_now [name]</c>: a pack on your own pawn (or the first player whose pawn name holds <c>name</c>) now, whatever the rules say.</summary>
	[ConCmd( "party_raid_now" )]
	public static void ConCmdNow( string who = null )
	{
		var director = FindHostDirector( "party_raid_now" );
		if ( director is null )
			return;

		var now = Time.NowDouble;
		director.RefreshTracks( now );

		PlayerTrack pick = null;
		foreach ( var track in director._tracks.Values )
		{
			var match = string.IsNullOrWhiteSpace( who )
				? track.Pawn.Components.Get<PlayerVitals>() is { } vitals && vitals.IsLocalInputOwnedPawn()
				: track.Pawn.Name.Contains( who.Trim(), StringComparison.OrdinalIgnoreCase );
			if ( match )
			{
				pick = track;
				break;
			}
		}

		if ( pick is null )
		{
			Log.Warning( string.IsNullOrWhiteSpace( who ) ? "[PartyRaid] party_raid_now: you have no pawn in this scene." : $"[PartyRaid] party_raid_now: no player pawn named like '{who}'." );
			return;
		}

		if ( pick.Raid is not null )
		{
			Log.Warning( $"[PartyRaid] party_raid_now: a raid already runs on {pick.Pawn.Name}." );
			return;
		}

		pick.NextTryAt = 0d;
		director.StartRaid( pick, PartyRaidCatalog.Settings, now, forced: true );
		if ( pick.Raid is { Spawned: false } )
			Log.Info( $"[PartyRaid] party_raid_now: pack for {pick.Pawn.Name} waits for the nav to finish generating." );
	}
}
