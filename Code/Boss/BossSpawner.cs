using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Host: spawns a boss from <c>data/bosses.json</c> — clones its prefab, tunes it through the
/// shared <see cref="EntityEnemySetup"/> path, then binds the <see cref="BossEntity"/> row.
/// The debug key and (later) biome / quest triggers both end here, and so does a boss coming back
/// from the world save (<see cref="HostRestore"/>).
/// </summary>
public static class BossSpawner
{
	public static bool TrySpawn( Scene scene, string bossId, Vector3 origin, float yawDegrees )
		=> TrySpawn( scene, bossId, origin, yawDegrees, out _ );

	/// <summary>As above, handing back the spawned boss (the fixed boss spots, <see cref="BossSites"/>, track theirs).</summary>
	public static bool TrySpawn( Scene scene, string bossId, Vector3 origin, float yawDegrees, out BossEntity spawned )
	{
		spawned = null;
		if ( !scene.IsValid() )
			return false;

		if ( !BossCatalog.TryGet( bossId, out var boss ) )
		{
			Log.Warning( $"[BossSpawner] Unknown boss '{bossId}'." );
			return false;
		}

		var instance = Spawn( scene, boss, origin, yawDegrees, origin, null );
		if ( instance is null )
			return false;
		spawned = instance.Components.Get<BossEntity>();

		var secondForm = boss.HasSecondForm ? $" + form 2 {boss.SecondFormHealth:0} HP" : string.Empty;
		Log.Info( $"[BossSpawner] Boss '{boss.Id}' ({boss.DisplayName}) at {instance.WorldPosition}: {boss.Health:0} HP{secondForm}." );
		return true;
	}

	/// <summary>
	/// Host, world load (<see cref="WorldCreatureSave"/>): a boss that was alive when the world was saved, where it stood, with
	/// its own spawn point (its leash), form and hit points. Null when the row is gone from bosses.json.
	/// </summary>
	public static BossEntity HostRestore( Scene scene, string bossId, Vector3 at, float yawDegrees, Vector3 spawnPosition, int form, float health )
	{
		if ( !scene.IsValid() )
			return null;

		if ( !BossCatalog.TryGet( bossId, out var boss ) )
		{
			Log.Warning( $"[BossSpawner] Saved boss '{bossId}' is not in data/bosses.json - not restored." );
			return null;
		}

		var instance = Spawn( scene, boss, at, yawDegrees, spawnPosition, entity => entity.HostRestoreForm( form, health ) );
		return instance?.Components.Get<BossEntity>();
	}

	/// <summary>Usage: <c>boss_spawn [id] [metersAhead]</c> — host: a boss from data/bosses.json on the ground ahead of the camera (any scene; the world save keeps it).</summary>
	[ConCmd( "boss_spawn" )]
	public static void ConCmdSpawn( string bossId = "scav_warlord", float metersAhead = 15f )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[BossSpawner] boss_spawn: host only." );
			return;
		}

		var scene = Sandbox.Game.ActiveScene;
		var cam = scene?.Camera;
		if ( scene is null || !scene.IsValid() || cam is null )
		{
			Log.Warning( "[BossSpawner] boss_spawn: no scene camera." );
			return;
		}

		var forward = cam.WorldRotation.Forward.WithZ( 0f ).Normal;
		if ( forward.LengthSquared < 0.01f )
			forward = Vector3.Forward;
		var origin = cam.WorldPosition + forward * TerrainWorldUnits.MetersToEngine( Math.Max( 3f, metersAhead ) );
		var tr = scene.Trace.Ray( origin + Vector3.Up * 400f, origin - Vector3.Up * 2000f ).WithoutTags( "player", "trigger" ).Run();
		TrySpawn( scene, bossId, tr.Hit ? tr.HitPosition : origin, cam.WorldRotation.Yaw() + 180f );
	}

	static GameObject Spawn( Scene scene, BossData boss, Vector3 origin, float yawDegrees, Vector3 spawnPosition, Action<BossEntity> beforeNetworkSpawn )
	{
		BuildNavMeshSync.EnsureBuildTraversalSettings( scene );

		var instance = BuildPrefabUtility.GetTemplate( boss.Prefab )?.Clone();
		if ( instance is null || !instance.IsValid() )
		{
			Log.Warning( $"[BossSpawner] Failed to clone prefab '{boss.Prefab}' for boss '{boss.Id}'." );
			return null;
		}

		instance.Parent = scene;
		instance.WorldPosition = origin;
		instance.WorldRotation = Rotation.FromYaw( yawDegrees );

		var bossEntity = instance.Components.Get<BossEntity>();
		if ( bossEntity is null )
		{
			Log.Warning( $"[BossSpawner] Prefab '{boss.Prefab}' has no BossEntity — add it to the boss prefab; spawn skipped." );
			instance.Destroy();
			return null;
		}

		EntityEnemySetup.Configure( instance, boss.ResolveEnemyType(), boss.Tier, boss.Health, boss.Prefab );
		bossEntity.HostConfigure( boss, spawnPosition );
		beforeNetworkSpawn?.Invoke( bossEntity );
		instance.Name = $"boss_{boss.Id}";

		// Clone alone is host-local — remotes never see the boss without NetworkSpawn.
		if ( MultiplayerLobby.WorldIsNetworked && !HostNetworkSpawn.TrySpawn( instance ) )
		{
			Log.Warning( $"[BossSpawner] NetworkSpawn failed for '{boss.Prefab}' — destroying local clone." );
			instance.Destroy();
			return null;
		}

		return instance;
	}
}
