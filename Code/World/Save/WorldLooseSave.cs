using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save's loose things (<see cref="WorldSave"/>, part 3), in <c>loose.json</c>: item piles lying on the ground
/// (<see cref="WorldDroppedResource"/>, with the despawn time they had left), corpse bags with their contents, tilled soil and
/// the crops sown on it (seed, stage and how long each had grown), and the trees grown from sown tree seeds (<see cref="PlantedTree"/>).
/// <para>
/// Restored with the bases at the end of the world load (<see cref="WorldSave.HostRestoreBases"/>): soil first, then crops,
/// then bags and piles. A pile comes back settled (frozen where it lay), so one far from the player does not fall through
/// ground that has not streamed in. Piles held inside something else (an arrow stuck in a creature) are not saved: only
/// those lying in the scene itself. Growth counts play time only: nothing grows while nobody is in the world.
/// </para>
/// </summary>
public static class WorldLooseSave
{
	public const string FileName = "loose.json";

	static string _restoredWorld;

	sealed class LooseFile
	{
		public int Version { get; set; } = 1;
		public List<DropRecord> Drops { get; set; } = new();
		public List<BagRecord> Bags { get; set; } = new();
		public List<float[]> Soil { get; set; } = new();
		public List<PlantRecord> Plants { get; set; } = new();
		/// <summary>Trees grown from sown seeds (<see cref="PlantedTree"/>, Mark 2026-12-23). Missing in older saves: none.</summary>
		public List<TreeRecord> Trees { get; set; } = new();
	}

	sealed class TreeRecord
	{
		public string Prefab { get; set; }
		public float[] P { get; set; }
		public float[] R { get; set; }
	}

	sealed class DropRecord
	{
		public InventorySlot Stack { get; set; }
		public float[] P { get; set; }
		public float[] R { get; set; }
		public float Scale { get; set; } = 1f;
		public string Model { get; set; }
		public bool PreventMerge { get; set; }
		public float? DespawnLeft { get; set; }
	}

	sealed class BagRecord
	{
		public float[] P { get; set; }
		public float[] R { get; set; }
		public string OwnerName { get; set; }
		public ulong OwnerSteamId { get; set; }
		public List<InventorySlot> Slots { get; set; }
	}

	sealed class PlantRecord
	{
		public string SeedId { get; set; }
		public float[] P { get; set; }
		public float[] R { get; set; }
		public int Stage { get; set; }
		public double GrowthSeconds { get; set; }
	}

	/// <summary>Host / offline: write every loose thing in the scene. Skipped before this world's were restored and while the scene is torn down.</summary>
	public static bool Save( string worldName, Scene scene, bool sceneClosing )
	{
		if ( sceneClosing || scene is null || !scene.IsValid() )
			return true;
		if ( !string.Equals( _restoredWorld, worldName, StringComparison.OrdinalIgnoreCase ) )
			return true;

		var file = new LooseFile();

		foreach ( var drop in scene.GetAllComponents<WorldDroppedResource>() )
		{
			if ( drop is null || !drop.IsValid() || drop.Count <= 0 || string.IsNullOrWhiteSpace( drop.ResourceId ) )
				continue;
			if ( drop.GameObject.Parent != scene )
				continue;

			var renderer = drop.Components.Get<ModelRenderer>();
			file.Drops.Add( new DropRecord
			{
				Stack = new InventorySlot { ResourceId = drop.ResourceId, Count = drop.Count, Wear = drop.Wear, CrafterName = string.IsNullOrEmpty( drop.CrafterName ) ? null : drop.CrafterName, Tier = drop.Tier },
				P = Pos( drop.WorldPosition ),
				R = Rot( drop.WorldRotation ),
				Scale = drop.GameObject.LocalScale.x,
				Model = renderer?.Model?.ResourcePath,
				PreventMerge = drop.PreventMerge,
				DespawnLeft = drop.DespawnSecondsLeft,
			} );
		}

		foreach ( var bag in CorpseBag.Registered )
		{
			if ( bag is null || !bag.IsValid() )
				continue;
			var container = bag.Components.Get<ContainerInventory>();
			if ( container is null )
				continue;
			var slots = container.HostCopySlots();
			if ( slots.All( s => s.IsEmpty ) )
				continue;

			file.Bags.Add( new BagRecord
			{
				P = Pos( bag.WorldPosition ),
				R = Rot( bag.WorldRotation ),
				OwnerName = bag.OwnerName,
				OwnerSteamId = bag.OwnerSteamId,
				Slots = slots.ToList(),
			} );
		}

		foreach ( var tile in TilledSoil.All )
		{
			if ( tile is not null && tile.IsValid() )
				file.Soil.Add( Pos( tile.WorldPosition ) );
		}

		foreach ( var plant in FarmPlant.All )
		{
			if ( plant is null || !plant.IsValid() || string.IsNullOrWhiteSpace( plant.SeedId ) )
				continue;

			file.Plants.Add( new PlantRecord
			{
				SeedId = plant.SeedId,
				P = Pos( plant.WorldPosition ),
				R = Rot( plant.WorldRotation ),
				Stage = plant.StageIndex,
				GrowthSeconds = plant.GrowthSeconds,
			} );
		}

		// Planted trees that still stand whole; a felled or chopped one is not kept (its stump and log are not saved either).
		foreach ( var tree in PlantedTree.All )
		{
			if ( tree is null || !tree.IsValid() || string.IsNullOrWhiteSpace( tree.PrefabPath ) || !tree.IsStanding )
				continue;

			file.Trees.Add( new TreeRecord
			{
				Prefab = tree.PrefabPath,
				P = Pos( tree.WorldPosition ),
				R = Rot( tree.WorldRotation ),
			} );
		}

		return WorldSave.WriteFile( worldName, FileName, file );
	}

	/// <summary>Host / offline, end of the world load: put every saved loose thing back.</summary>
	public static void HostRestore( string worldName, Scene scene )
	{
		if ( !WorldSave.IsAuthority || scene is null || !scene.IsValid() )
			return;

		_restoredWorld = worldName;
		var file = WorldSave.ReadFile<LooseFile>( worldName, FileName );
		if ( file is null )
			return;

		var soil = 0;
		var soilPrefab = GameObject.GetPrefab( FarmingRules.TilledSoilPrefab );
		foreach ( var p in file.Soil ?? new() )
		{
			if ( soilPrefab is null || !soilPrefab.IsValid() || !TryPos( p, out var at ) )
				continue;
			var tile = soilPrefab.Clone( new Transform( at, Rotation.Identity ) );
			tile.Name = "tilled_soil";
			HostNetworkSpawn.TrySpawn( tile );
			soil++;
		}

		var plants = 0;
		var plantPrefab = GameObject.GetPrefab( FarmingRules.FarmPlantPrefab );
		foreach ( var record in file.Plants ?? new() )
		{
			if ( plantPrefab is null || !plantPrefab.IsValid() || record is null || !TryPos( record.P, out var at ) )
				continue;
			if ( !ResourceDefinitionCatalog.TryGetSeed( record.SeedId, out _ ) )
				continue;

			var go = plantPrefab.Clone( new Transform( at, TryRot( record.R ) ) );
			go.Name = $"plant_{record.SeedId}";
			var plant = go.Components.Get<FarmPlant>();
			if ( plant is null )
			{
				go.Destroy();
				continue;
			}

			plant.HostRestore( record.SeedId, record.Stage, record.GrowthSeconds );
			HostNetworkSpawn.TrySpawn( go );
			plants++;
		}

		var trees = 0;
		foreach ( var record in file.Trees ?? new() )
		{
			if ( record is null || !TryPos( record.P, out var at ) )
				continue;
			if ( PlantedTree.HostSpawn( record.Prefab, at, TryRot( record.R ) ) is not null )
				trees++;
		}

		var bags = 0;
		foreach ( var record in file.Bags ?? new() )
		{
			if ( record?.Slots is null || !TryPos( record.P, out var at ) )
				continue;
			if ( DeathLootBag.HostRestoreBag( scene, new Transform( at, TryRot( record.R ) ), record.OwnerName, record.OwnerSteamId, record.Slots ) is not null )
				bags++;
		}

		var drops = 0;
		foreach ( var record in file.Drops ?? new() )
		{
			if ( record is null || record.Stack.IsEmpty || !TryPos( record.P, out var at ) )
				continue;
			var scale = Math.Clamp( record.Scale, 0.05f, 8f );
			if ( HeldStackWorldDrop.HostRestoreDrop( scene, record.Stack, new Transform( at, TryRot( record.R ) ), Vector3.One * scale, record.Model, record.PreventMerge, record.DespawnLeft ) is not null )
				drops++;
		}

		Log.Info( $"[WorldSave] restored {drops} ground piles, {bags} corpse bags, {soil} tilled tiles, {plants} crops and {trees} planted trees in '{worldName}'." );
	}

	/// <summary>The world scene closed: the next world restores its own before it saves any.</summary>
	public static void Forget() => _restoredWorld = null;

	static float[] Pos( Vector3 v ) => new[] { v.x, v.y, v.z };

	static float[] Rot( Rotation r ) => new[] { r.x, r.y, r.z, r.w };

	static bool TryPos( float[] p, out Vector3 v )
	{
		v = default;
		if ( p is not { Length: 3 } )
			return false;
		v = new Vector3( p[0], p[1], p[2] );
		return true;
	}

	static Rotation TryRot( float[] r ) => r is { Length: 4 } ? new Rotation( r[0], r[1], r[2], r[3] ) : Rotation.Identity;
}
