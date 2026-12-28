using System;
using Sandbox;

namespace Survival;

public static class BuildAuthority
{
	public static bool TryPlacePiece(
		GameObject placer,
		string pieceId,
		Transform transform,
		bool blueprint,
		out GameObject spawned )
	{
		spawned = null;
		if ( !placer.IsValid() || string.IsNullOrWhiteSpace( pieceId ) )
			return false;

		// Broken build hammer cannot place — repair it at a workbench first.
		if ( ToolDurability.IsActiveToolBroken( placer ) )
			return false;

		if ( !BuildPieceCatalog.TryGet( pieceId, out var data ) || string.IsNullOrWhiteSpace( data.Prefab ) )
			return false;

		// Recipe discovery: only pieces the player knows (or the Show all recipes dev switch).
		if ( !PlayerCrafting.HostPlayerKnowsRecipe( placer, pieceId ) )
			return false;

		// A piece crafted at the bench (the hive box) is placed only in range of a built, roofed workbench; free build waives it.
		if ( data.RequiresWorkbench && !BuildSettings.FreeBuild && !Workbench.IsPlayerNearUsableWorkbench( placer ) )
			return false;

		var scene = placer.Scene.IsValid() ? placer.Scene : Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return false;

		// Everything but the workbench needs a built workbench within 50 m of the spot; free build waives it.
		if ( Workbench.PieceNeedsBenchInRange( pieceId ) && !BuildSettings.FreeBuild
		     && !Workbench.IsBuiltWithinBuildRange( scene, transform.Position ) )
			return false;

		// The hammer never places a finished vehicle: it lays the blueprint down and the parts are built on it.
		if ( data.Vehicle )
			blueprint = true;

		if ( !HostPlacePiece( scene, pieceId, transform, blueprint, out spawned ) )
			return false;

		if ( spawned is null || !spawned.IsValid() )
		{
			// Nothing was actually built — the swing is free (durability only ticks on real effect).
			spawned = null;
			return true;
		}

		// A player's piece (or vehicle) is part of the world save from now on
		if ( spawned.Components.Get<BuildPiece>() is { } built )
			built.InWorldSave = true;

		// Build hammer durability: 1 tick per placement that actually stood.
		ToolDurability.HostAddWearToActiveTool( placer );
		EntityNoiseBus.Emit( scene, spawned.WorldPosition, EntityNoiseKind.Build, placer );

		if ( !blueprint )
		{
			placer.Components.Get<PlayerQuests>()?.HostReport( QuestEventIds.PieceBuilt, pieceId );
			PlaytestLog.HostBuilt( placer, pieceId );
		}

		return true;
	}

	/// <summary>
	/// Host: spawn a catalog piece into the world with every bit of bookkeeping a placement needs —
	/// configure, NetworkSpawn, snap cache, nav rebake and the structural solve. No pawn, no cost,
	/// no durability: this is the shared tail of hammer placement and world-authored structures
	/// (enemy camps). Returns false when the piece could not be spawned at all; returns true with an
	/// invalid <paramref name="spawned"/> when the structural solver collapsed it immediately.
	/// <paramref name="rebakeNav"/> false: the caller places a whole group (an arena layout) and rebakes the nav for all of it at
	/// once afterwards (<see cref="BuildNavMeshSync.OnStructureGroupChanged"/>), so no per-piece bake is queued here.
	/// </summary>
	public static bool HostPlacePiece( Scene scene, string pieceId, Transform transform, bool blueprint, out GameObject spawned, bool rebakeNav = true )
	{
		spawned = null;
		if ( !scene.IsValid() || string.IsNullOrWhiteSpace( pieceId ) )
			return false;

		if ( !BuildPieceCatalog.TryGet( pieceId, out var data ) || string.IsNullOrWhiteSpace( data.Prefab ) )
			return false;

		spawned = BuildPrefabUtility.SpawnPiece( scene, data.Prefab, pieceId, transform );
		if ( spawned is null || !spawned.IsValid() )
		{
			Log.Warning( $"[BuildAuthority] Missing prefab '{data.Prefab}' for piece '{pieceId}'." );
			spawned = null;
			return false;
		}

		if ( data.Vehicle )
		{
			// A vehicle is a physics object the hammer merely drops into the world: no BuildPiece, no
			// static collider, no nav rebake, no structural solve. Host-owned until a driver sits down.
			// As a blueprint it stands still until its parts are built (Vehicle.Construction.cs).
			spawned.Name = pieceId;
			if ( blueprint )
				spawned.Components.Get<Vehicle>()?.HostBeginConstruction( pieceId );
			HostNetworkSpawn.TrySpawn( spawned );
			return true;
		}

		spawned.Name = $"build_{pieceId}";

		// A piece standing on a buildable deck (the hover platform) is parented under that vehicle before
		// it is configured: its colliders then join the hull's body instead of being static, the structural
		// solver treats it as grounded, and it rides along. Decided once here, on the host, per placement.
		var deck = Vehicle.FindBuildHostUnder( scene, spawned, pieceId );
		if ( deck is not null && !deck.AllowsDeckPiece( pieceId, out _ ) )
		{
			// The deck's own rules (the Barge: storage, beds and basic crafting, no furnace or refinery; Vehicle.Deck.cs).
			spawned.Destroy();
			spawned = null;
			return false;
		}
		if ( deck is not null )
			spawned.SetParent( deck.GameObject, true );

		var piece = spawned.Components.Get<BuildPiece>() ?? spawned.Components.Create<BuildPiece>();
		piece.Configure( pieceId, blueprint, previewGhost: false );

		// Host NetworkSpawn so remotes see placed walls/chests (prefabs are already Object mode).
		HostNetworkSpawn.TrySpawn( spawned );

		BuildSnapPlacement.InvalidatePieceCache();
		// Nothing on a moving deck is nav-walkable for entities; the world bake leaves vehicles alone.
		// A blueprint is not an obstacle yet either — its bake comes when it is built.
		if ( deck is null && !blueprint && rebakeNav )
			BuildNavMeshSync.OnBuildPieceChanged( scene, spawned );

		// Valheim-style: placement always succeeds, then the solver may collapse the piece
		// (and anything that only stood because of intermediate state) immediately.
		BuildStructuralIntegrity.HostOnPlaced( piece );
		return true;
	}

	/// <summary>
	/// Host, world load (<see cref="WorldBaseSave"/>): put a saved piece back where it stood. Unlike <see cref="HostPlacePiece"/>
	/// it does not look for a deck under it (the save names the vehicle it rides, <paramref name="deck"/>, and the transform is
	/// then local to it) and runs no structural solve: the save seeds every piece's grounded state and solves the batch once.
	/// Returns null when the piece is no longer in the catalog or its prefab is missing.
	/// </summary>
	public static BuildPiece HostRestorePiece( Scene scene, string pieceId, Transform transform, bool blueprint, GameObject deck )
	{
		if ( !scene.IsValid() || string.IsNullOrWhiteSpace( pieceId ) )
			return null;
		if ( !BuildPieceCatalog.TryGet( pieceId, out var data ) || string.IsNullOrWhiteSpace( data.Prefab ) || data.Vehicle )
			return null;

		var onDeck = deck is not null && deck.IsValid();
		var world = onDeck ? deck.WorldTransform.ToWorld( transform ) : transform;
		var spawned = BuildPrefabUtility.SpawnPiece( scene, data.Prefab, pieceId, world );
		if ( spawned is null || !spawned.IsValid() )
		{
			Log.Warning( $"[BuildAuthority] Missing prefab '{data.Prefab}' for saved piece '{pieceId}'." );
			return null;
		}

		spawned.Name = $"build_{pieceId}";
		if ( onDeck )
			spawned.SetParent( deck, true );

		var piece = spawned.Components.Get<BuildPiece>() ?? spawned.Components.Create<BuildPiece>();
		piece.Configure( pieceId, blueprint, previewGhost: false );
		piece.InWorldSave = true;
		HostNetworkSpawn.TrySpawn( spawned );
		if ( !onDeck && !blueprint )
			BuildNavMeshSync.OnBuildPieceChanged( scene, spawned );
		return piece;
	}

	/// <summary>Hammer repair tool: click a blueprint to finish it. Costs one hammer durability tick.</summary>
	public static bool TryRepairBuildPiece( GameObject placer, BuildPiece target )
	{
		if ( !placer.IsValid() || ToolDurability.IsActiveToolBroken( placer ) )
			return false;

		if ( !HostFinishBlueprint( placer, target ) )
			return false;
		EntityNoiseBus.Emit( placer.Scene, target.IsValid() ? target.WorldPosition : placer.WorldPosition, EntityNoiseKind.Build, placer );

		// Build hammer durability: 1 tick per successful structure repair.
		ToolDurability.HostAddWearToActiveTool( placer );
		return true;
	}

	/// <summary>
	/// "E — Build" on a blueprint: any player, no hammer needed. The client already checked reach
	/// for its prompt; the host checks it once more here (with a metre of slack for the walk that
	/// happened while the RPC was in flight) so nobody finishes blueprints across the map.
	/// </summary>
	public static bool TryBuildBlueprint( GameObject builder, BuildPiece target, float reachMeters )
	{
		if ( !builder.IsValid() || target is null || !target.IsValid() )
			return false;

		if ( !IsWithinBlueprintReach( builder, target, reachMeters + 1f ) )
			return false;

		if ( !HostFinishBlueprint( builder, target ) )
			return false;
		EntityNoiseBus.Emit( builder.Scene, target.IsValid() ? target.WorldPosition : builder.WorldPosition, EntityNoiseKind.Build, builder );
		return true;
	}

	/// <summary>
	/// Reach from the pawn's eye to the nearest point of the piece — the whole piece counts, so a
	/// tall wall is buildable from the ground as long as any part of it is within reach. The same
	/// measure drives the prompt (owner) and the validation (host).
	/// </summary>
	public static bool IsWithinBlueprintReach( GameObject pawn, BuildPiece target, float reachMeters )
	{
		if ( !pawn.IsValid() || target is null || !target.IsValid() )
			return false;

		var controller = pawn.Components.Get<PlayerController>();
		var eyeHeight = controller is not null && controller.IsValid()
			? Math.Max( 8f, controller.BodyHeight - controller.EyeDistanceFromTop )
			: 64f;
		var eye = pawn.WorldPosition + Vector3.Up * eyeHeight;

		var bounds = target.GameObject.GetBounds();
		var nearest = bounds.Size.LengthSquared < 1f ? target.GameObject.WorldPosition : bounds.ClosestPoint( eye );
		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, reachMeters ) );
		return Vector3.DistanceBetween( eye, nearest ) <= reach;
	}

	/// <summary>
	/// Host: blueprint to built. The shared tail of the hammer repair click and the E prompt: flips
	/// the synced flag (every client's ghost turns solid-coloured through the change callback),
	/// rebakes nav for the now-real obstacle and credits the builder exactly like a direct placement.
	/// </summary>
	static bool HostFinishBlueprint( GameObject builder, BuildPiece target )
	{
		if ( target is null || !target.IsValid() || target.IsPreviewGhost || !target.IsBlueprint )
			return false;

		// Placing a blueprint is free; this is the moment the materials leave the bag.
		if ( !HostChargeMaterials( builder, target.PieceId ) )
			return false;

		target.Configure( target.PieceId, blueprint: false, previewGhost: false );
		if ( !Vehicle.IsDeckMounted( target.GameObject ) )
			BuildNavMeshSync.OnBuildPieceChanged( target.Scene, target.GameObject );

		if ( builder.IsValid() )
		{
			builder.Components.Get<PlayerQuests>()?.HostReport( QuestEventIds.PieceBuilt, target.PieceId );
			PlaytestLog.HostBuilt( builder, target.PieceId );
		}

		return true;
	}

	/// <summary>Host: take the piece's catalog costs out of the builder's bag + hotbar, all or nothing.</summary>
	static bool HostChargeMaterials( GameObject builder, string pieceId )
	{
		if ( BuildSettings.FreeBuild || !BuildPieceCatalog.TryGet( pieceId, out var data ) || data.Costs is null || data.Costs.Count == 0 )
			return true;

		return HostChargeCosts( builder, data.Costs );
	}

	/// <summary>Host: take a cost list out of the builder's bag + hotbar, all or nothing (a build piece, or one part of a vehicle blueprint).</summary>
	public static bool HostChargeCosts( GameObject builder, System.Collections.Generic.IReadOnlyList<BuildPieceCost> costs )
	{
		if ( costs is null || costs.Count == 0 )
			return true;

		var inventory = builder.IsValid() ? builder.Components.Get<PlayerInventory>() : null;
		if ( inventory is null )
			return false;

		var ingredients = new System.Collections.Generic.List<CraftingIngredient>( costs.Count );
		for ( var i = 0; i < costs.Count; i++ )
		{
			var cost = costs[i];
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) || cost.Amount <= 0 )
				continue;

			ingredients.Add( new CraftingIngredient { ResourceId = cost.ResourceId, Amount = cost.Amount } );
		}

		return ingredients.Count == 0 || inventory.HostTryConsumeResources( ingredients );
	}

	public static bool TryDestroyBuildPiece( GameObject placer, BuildPiece target )
	{
		if ( !placer.IsValid() || target is null || !target.IsValid() || target.IsPreviewGhost )
			return false;

		// Arena layout cover belongs to the match, not to whoever swings a hammer; it goes when the match ends.
		if ( ArenaLayoutStamper.IsArenaPiece( target.GameObject ) )
			return false;

		var at = target.WorldPosition;
		HostRemovePiece( target );
		EntityNoiseBus.Emit( placer.Scene, at, EntityNoiseKind.Build, placer );
		return true;
	}

	/// <summary>
	/// Host: take a placed piece out of the world with every bit of bookkeeping a removal needs —
	/// snap cache, nav rebake (which also tells entities the structure changed) and the structural
	/// re-solve that collapses whatever the piece solely held up. Hammer demolish and entity
	/// damage (<see cref="BuildPiece.HostApplyDamage"/>) both end here.
	/// </summary>
	public static void HostRemovePiece( BuildPiece target )
	{
		if ( target is null || !target.IsValid() || target.IsPreviewGhost )
			return;

		var scene = target.Scene;
		var removedRoot = target.GameObject;
		var bounds = target.GameObject.GetBounds();
		if ( bounds.Size.LengthSquared < 1f )
			bounds = BBox.FromPositionAndSize( target.GameObject.WorldPosition, 120f );

		var deckMounted = Vehicle.IsDeckMounted( removedRoot );
		target.GameObject.Destroy();
		BuildSnapPlacement.InvalidatePieceCache();
		if ( scene.IsValid() && !deckMounted )
			BuildNavMeshSync.OnBuildPieceBoundsChanged( scene, bounds, target );

		// Re-solve what the piece used to touch — collapses anything it solely held up. The root is
		// passed so the deferred-destroyed piece can't keep supporting the structure this frame.
		BuildStructuralIntegrity.HostOnRemoved( scene, bounds, removedRoot );
	}
}
