using Sandbox;

namespace Survival;

/// <summary>Press K (SpawnEnemy) to spawn a test enemy at the configured spawn point; O (SpawnBoneback) spawns a boneback at
/// the same spot (Mark 2026-12-28: "Can you make it so O spawns a boneback where it spawns the scav in testscene1?").</summary>
[Title( "Enemy Spawn Button" )]
public sealed class EnemySpawnButton : Component
{
	/// <summary>The dev action that spawns <see cref="BonebackPrefabPath"/> (default key O, ControlActions).</summary>
	public const string BonebackAction = "SpawnBoneback";

	[Property] public GameObject SpawnPoint { get; set; }

	/// <summary>What <see cref="BonebackAction"/> spawns at the spawn point (Boneback stats, tier <see cref="Tier"/>).</summary>
	[Property] public string BonebackPrefabPath { get; set; } = "prefabs/entity/bonebackT1.prefab";

	[Property] public string PrefabPath { get; set; } = "prefabs/entity/scavT1.prefab";

	[Property] public EnemyType EnemyType { get; set; } = EnemyType.Scav;

	[Property] public int Tier { get; set; } = 1;

	[Property, Title( "Override max HP (0 = archetype default)" )]
	public float SpawnHealth { get; set; }

	protected override void OnUpdate()
	{
		if ( !Active || !GameObject.IsValid() )
			return;

		if ( !SpawnsHere )
			return;

		if ( GameInput.Pressed( "SpawnEnemy" ) )
			SpawnEnemy();

		if ( GameInput.Pressed( BonebackAction ) )
			SpawnAtPoint( BonebackPrefabPath, EnemyType.Boneback, 0f );
	}

	/// <summary>This machine spawns from this button (the host, or offline).</summary>
	bool SpawnsHere => !(GameObject.Network is { Active: true } && !Networking.IsHost);

	/// <summary>
	/// The boneback key went down this frame and an active spawn button in <paramref name="scene"/> spawns from it here. O is
	/// also the Settings key by default; the menu controller reads this so that press does not open Settings as well.
	/// </summary>
	public static bool ClaimsBonebackPressThisFrame( Scene scene )
	{
		if ( scene is null || !scene.IsValid() || !GameInput.Pressed( BonebackAction ) )
			return false;

		foreach ( var button in scene.GetAllComponents<EnemySpawnButton>() )
		{
			if ( button is not null && button.Active && button.SpawnsHere )
				return true;
		}

		return false;
	}

	void SpawnEnemy() => SpawnAtPoint( PrefabPath, EnemyType, SpawnHealth );

	void SpawnAtPoint( string prefabPath, EnemyType enemyType, float healthOverride )
	{
		var spawnPos = SpawnPoint is { IsValid: true }
			? SpawnPoint.WorldPosition
			: GameObject.WorldPosition;
		var spawnRot = SpawnPoint is { IsValid: true } ? SpawnPoint.WorldRotation : GameObject.WorldRotation;

		HostSpawn( Scene, prefabPath, enemyType, Tier, spawnPos, spawnRot, healthOverride );
	}

	/// <summary>Host: stamp one enemy of <paramref name="enemyType"/> from <paramref name="prefabPath"/> at a spot. Console spawners use this too.</summary>
	public static GameObject HostSpawn( Scene scene, string prefabPath, EnemyType enemyType, int tier, Vector3 position, Rotation rotation, float healthOverride = 0f )
	{
		if ( scene is null || !scene.IsValid() )
			return null;

		if ( Networking.IsActive && !Networking.IsHost )
			return null;

		BuildNavMeshSync.EnsureBuildTraversalSettings( scene );

		var instance = BuildPrefabUtility.GetTemplate( prefabPath )?.Clone();
		if ( instance is null || !instance.IsValid() )
		{
			Log.Warning( $"[EnemySpawnButton] Failed to clone prefab '{prefabPath}'." );
			return null;
		}

		instance.Parent = scene;
		instance.WorldPosition = position;
		instance.WorldRotation = rotation;

		EntityEnemySetup.Configure( instance, enemyType, tier, healthOverride, prefabPath );

		// Clone alone is host-local — remotes never see the enemy without NetworkSpawn.
		if ( MultiplayerLobby.WorldIsNetworked && !HostNetworkSpawn.TrySpawn( instance ) )
		{
			Log.Warning( $"[EnemySpawnButton] NetworkSpawn failed for '{prefabPath}' — destroying local clone." );
			instance.Destroy();
			return null;
		}

		return instance;
	}
}
