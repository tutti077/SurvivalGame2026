using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>Host-authoritative crafting requests from the crafting menu.</summary>
[Title( "Player Crafting" )]
public sealed partial class PlayerCrafting : Component
{
	/// <summary>
	/// Pseudo-station id for the player's personal (inventory) crafting menu. A recipe lists it in
	/// <c>stations</c> to be hand-craftable; everything else defaults to the workbench.
	/// </summary>
	public const string InventoryStationId = "inventory";

	[Property, Group( "Debug" )] public bool LogCrafting { get; set; }

	/// <summary>
	/// Owner's <see cref="GameHacks.AllCrafting"/> mirrored onto the pawn so the host honours it:
	/// every recipe is craftable anywhere and costs nothing.
	/// </summary>
	[Sync] public bool AllCraftingHack { get; private set; }

	PlayerInventory _inventory;
	bool _requestedHostCatalogs;

	protected override void OnStart()
	{
		base.OnStart();
		_inventory = Components.Get<PlayerInventory>();
		CraftingRecipeCatalog.EnsureLoaded();
		ResourceDefinitionCatalog.EnsureLoaded();
		BuildPieceCatalog.EnsureLoaded();
		TryRequestHostCatalogs();
	}

	protected override void OnUpdate()
	{
		// Owner may not be ready on the first OnStart frame after NetworkSpawn.
		if ( !_requestedHostCatalogs )
			TryRequestHostCatalogs();

		PushHackFlags();
		TickRecipes();
	}

	/// <summary>Owner mirrors console hack flags onto the synced pawn state (cheap compare, writes only on change).</summary>
	void PushHackFlags()
	{
		if ( GameObject.Network is { Active: true } net && !net.IsOwner )
			return;

		if ( AllCraftingHack != GameHacks.AllCrafting )
			AllCraftingHack = GameHacks.AllCrafting;
	}

	void TryRequestHostCatalogs()
	{
		if ( _requestedHostCatalogs )
			return;

		if ( GameObject.Network is not { Active: true } net )
			return;

		if ( !net.IsOwner || Networking.IsHost )
		{
			// Host already has disk catalogs; mark done so we don't spam.
			if ( Networking.IsHost || !net.Active )
				_requestedHostCatalogs = true;
			return;
		}

		_requestedHostCatalogs = true;
		RpcHostRequestCatalogs();
	}

	[Rpc.Host]
	void RpcHostRequestCatalogs()
	{
		if ( !Networking.IsHost )
			return;

		if ( Rpc.Caller is { } caller
		     && GameObject.Network is { Active: true, Owner: { } owner }
		     && caller.Id != owner.Id )
		{
			Log.Warning( $"[PlayerCrafting] RpcHostRequestCatalogs ignored: caller ≠ owner." );
			return;
		}

		CraftingRecipeCatalog.EnsureLoaded();
		ResourceDefinitionCatalog.EnsureLoaded();
		BuildPieceCatalog.EnsureLoaded();
		AugmentCatalog.EnsureLoaded();
		RecipeDiscoveryCatalog.EnsureLoaded();

		var recipesJson = CraftingRecipeCatalog.ExportSourceJson();
		var resourcesJson = ResourceDefinitionCatalog.ExportSourceJson();
		var buildPiecesJson = BuildPieceCatalog.ExportSourceJson();
		var augmentsJson = AugmentCatalog.ExportSourceJson();
		var discoveryJson = RecipeDiscoveryCatalog.ExportSourceJson();

		if ( string.IsNullOrWhiteSpace( recipesJson ) && LogCrafting )
			Log.Warning( "[PlayerCrafting] Host has no recipe JSON to sync to client." );

		if ( string.IsNullOrWhiteSpace( buildPiecesJson ) && LogCrafting )
			Log.Warning( "[PlayerCrafting] Host has no build piece JSON to sync to client." );

		RpcOwnerReceiveCatalogs(
			recipesJson ?? string.Empty,
			resourcesJson ?? string.Empty,
			buildPiecesJson ?? string.Empty,
			augmentsJson ?? string.Empty,
			discoveryJson ?? string.Empty );
	}

	[Rpc.Owner]
	void RpcOwnerReceiveCatalogs( string recipesJson, string resourcesJson, string buildPiecesJson, string augmentsJson, string discoveryJson )
	{
		RecipeDiscoveryCatalog.ReplaceFromJson( discoveryJson );
		var recipesOk = CraftingRecipeCatalog.ReplaceFromJson( recipesJson );
		var resourcesOk = ResourceDefinitionCatalog.ReplaceFromJson( resourcesJson );
		var buildOk = BuildPieceCatalog.ReplaceFromJson( buildPiecesJson );
		var augmentsOk = AugmentCatalog.ReplaceFromJson( augmentsJson );

		if ( LogCrafting || !recipesOk || !buildOk )
			Log.Info( $"[PlayerCrafting] Client catalog sync recipesOk={recipesOk} resourcesOk={resourcesOk} buildOk={buildOk} augmentsOk={augmentsOk} recipeCount={CraftingRecipeCatalog.All.Count} buildCount={BuildPieceCatalog.All.Count} augmentCount={AugmentCatalog.All.Count}" );
	}

	/// <summary>Request a craft from the local player. Returns true when applied on host, or when the RPC was sent.</summary>
	public bool OwnerTryCraft( string recipeId )
	{
		if ( _inventory is null )
			_inventory = Components.Get<PlayerInventory>();

		return _inventory is not null && _inventory.OwnerTryCraftRecipe( recipeId );
	}

	public bool HostTryCraft( string recipeId )
	{
		if ( _inventory is null )
			_inventory = Components.Get<PlayerInventory>();

		if ( _inventory is null || !_inventory.HasHostAuthority )
			return false;

		var recipe = CraftingRecipeCatalog.Get( recipeId );
		if ( recipe is null )
		{
			if ( LogCrafting )
				Log.Warning( $"[PlayerCrafting] Unknown recipe '{recipeId}'." );
			return false;
		}

		if ( recipe.Disabled )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] Recipe '{recipeId}' is disabled (crafting_recipes.json)." );
			return false;
		}

		// Legacy weapons (Mark 2026-12-23): the host's own Dev tools → Legacy weapons switch decides, whatever the client sent.
		if ( CraftingRecipeCatalog.IsLegacyHidden( recipe.Id ) )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] {GameObject.Name}: '{recipeId}' is a legacy weapon (Dev tools → Legacy weapons is off)." );
			return false;
		}

		// Recipe discovery: the player must know the recipe (or run the Show all recipes dev switch).
		if ( !HostKnowsRecipe( recipe.Id ) )
		{
			if ( LogCrafting )
				Log.Warning( $"[PlayerCrafting] Recipe '{recipeId}' is not known to {GameObject.Name}." );
			return false;
		}

		// allCrafting hack: the owner's flag (synced onto the pawn) waives station and cost.
		var free = AllCraftingHack;

		if ( !free && recipe.RequiresStation
		     && !CraftingStations.IsPlayerNear( GameObject, recipe.RequiredStation ) )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] {GameObject.Name}: need station '{recipe.RequiredStation}' for '{recipeId}'." );
			return false;
		}

		// Bench recipes (not hand-craftable, not campfire-gated) need a sheltered workbench in reach —
		// an exposed bench does not work, and the client only ever sends intent.
		if ( !free && !recipe.RequiresStation
		     && !recipe.AppearsAtStation( InventoryStationId )
		     && !Workbench.IsPlayerNearUsableWorkbench( GameObject ) )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] {GameObject.Name}: need a sheltered workbench for '{recipeId}'." );
			return false;
		}

		var scaledIngredients = BuildIngredients( recipe );
		var outputTotal = recipe.TotalOutputAmount;

		// A recipe with no ingredients is free by design (augment cores while the economy is built out).
		if ( scaledIngredients.Count == 0 )
			free = true;

		if ( !free && !_inventory.HasResources( scaledIngredients ) )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] {GameObject.Name}: missing materials for '{recipeId}'." );
			return false;
		}

		if ( !_inventory.HostCanFitResource( recipe.Id, outputTotal ) )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] {GameObject.Name}: no room for craft output '{recipe.Id}' x{outputTotal}." );
			return false;
		}

		if ( !free && !_inventory.HostTryConsumeResources( scaledIngredients ) )
			return false;

		// Equipment remembers its maker (shown in the item tooltip); bulk resources stay untagged.
		var crafterName = EquipmentCatalog.TryGet( recipe.Id, out _ ) ? ResolveCrafterName() : null;

		var tier = EquipmentUpgrade.IsUpgradable( recipe.Id ) ? EquipmentUpgrade.BaseTier : 0;
		bool outputAdded;
		using ( PlaytestLog.Gain( "craft" ) )
			outputAdded = _inventory.HostTryAddResource( recipe.Id, outputTotal, wear: 0, crafterName: crafterName, tier: tier );
		if ( !outputAdded )
		{
			if ( LogCrafting )
				Log.Warning( $"[PlayerCrafting] {GameObject.Name}: crafted '{recipeId}' but inventory could not fit output." );
			return false;
		}

		if ( LogCrafting )
			Log.Info( $"[PlayerCrafting] {GameObject.Name}: crafted {outputTotal} {recipe.Id}{(free ? " (allCrafting hack, free)" : string.Empty)}." );

		Components.Get<PlayerQuests>()?.HostReport( QuestEventIds.ItemCrafted, recipe.Id, outputTotal );
		PlaytestLog.HostCrafted( GameObject, recipe.Id, outputTotal );
		// tying it together (PlayerAnimation.Actions.cs)
		Components.Get<PlayerAnimation>()?.PlayAction( "craft_loop" );
		EntityNoiseBus.Emit( GameObject.Scene, GameObject.WorldPosition, EntityNoiseKind.Craft, GameObject );

		return true;
	}

	/// <summary>Display name of the player who owns this pawn (host resolves at craft time).</summary>
	string ResolveCrafterName()
	{
		if ( GameObject.Network is { Active: true, Owner: { } owner } )
			return owner.DisplayName ?? string.Empty;

		return Connection.Local?.DisplayName ?? string.Empty;
	}

	/// <summary>Local UI check: any tool in hotbar or bag with wear (drives the workbench repair button).</summary>
	public bool HasDamagedTool()
	{
		var hotbar = Components.Get<PlayerHotbar>();
		if ( hotbar is not null )
		{
			for ( var i = 0; i < PlayerHotbar.SlotCount; i++ )
			{
				if ( ToolDurability.IsDamaged( hotbar.GetSlot( i ) ) )
					return true;
			}
		}

		if ( _inventory is null )
			_inventory = Components.Get<PlayerInventory>();

		if ( _inventory is not null )
		{
			for ( var i = 0; i < _inventory.SlotCount; i++ )
			{
				if ( ToolDurability.IsDamaged( _inventory.GetSlot( i ) ) )
					return true;
			}
		}

		return false;
	}

	/// <summary>Workbench repair click: restore the most-damaged tool (hotbar + bag) to full, for free.</summary>
	public bool OwnerTryRepairDamagedTool()
	{
		if ( _inventory is null )
			_inventory = Components.Get<PlayerInventory>();

		if ( _inventory is null || !_inventory.IsLocalManagingClient() )
			return false;

		if ( _inventory.HasHostAuthority )
			return HostTryRepairMostDamagedTool();

		RpcHostRepairDamagedTool();
		return true;
	}

	[Rpc.Host]
	void RpcHostRepairDamagedTool()
	{
		if ( !Networking.IsHost )
			return;

		if ( Rpc.Caller is { } caller
		     && GameObject.Network is { Active: true, Owner: { } owner }
		     && caller.Id != owner.Id )
			return;

		HostTryRepairMostDamagedTool();
	}

	public bool HostTryRepairMostDamagedTool()
	{
		if ( _inventory is null )
			_inventory = Components.Get<PlayerInventory>();

		if ( _inventory is null || !_inventory.HasHostAuthority )
			return false;

		var hotbar = Components.Get<PlayerHotbar>();
		var bestWear = 0;
		var bestHotbarIndex = -1;
		var bestBagIndex = -1;

		if ( hotbar is not null )
		{
			for ( var i = 0; i < PlayerHotbar.SlotCount; i++ )
			{
				var slot = hotbar.GetSlot( i );
				if ( ToolDurability.IsDamaged( slot ) && slot.Wear > bestWear )
				{
					bestWear = slot.Wear;
					bestHotbarIndex = i;
				}
			}
		}

		for ( var i = 0; i < _inventory.SlotCount; i++ )
		{
			var slot = _inventory.GetSlot( i );
			if ( ToolDurability.IsDamaged( slot ) && slot.Wear > bestWear )
			{
				bestWear = slot.Wear;
				bestHotbarIndex = -1;
				bestBagIndex = i;
			}
		}

		if ( bestHotbarIndex >= 0 )
			return hotbar.HostClearWear( bestHotbarIndex );

		if ( bestBagIndex >= 0 )
			return _inventory.HostClearWear( bestBagIndex );

		return false;
	}

	/// <summary>
	/// Workbench upgrade click: raise the stack at <paramref name="slotIndex"/> of the hotbar
	/// (<see cref="EquipmentUpgrade.HotbarGridId"/>) or bag (<see cref="EquipmentUpgrade.BagGridId"/>)
	/// one tier. The resource id guards against the slot changing under the click.
	/// </summary>
	public bool OwnerTryUpgradeEquipment( string gridId, int slotIndex, string resourceId )
	{
		if ( _inventory is null )
			_inventory = Components.Get<PlayerInventory>();

		if ( _inventory is null || !_inventory.IsLocalManagingClient() || string.IsNullOrWhiteSpace( gridId ) )
			return false;

		if ( _inventory.HasHostAuthority )
			return HostTryUpgradeEquipment( gridId, slotIndex, resourceId );

		RpcHostUpgradeEquipment( gridId, slotIndex, resourceId ?? string.Empty );
		return true;
	}

	[Rpc.Host]
	void RpcHostUpgradeEquipment( string gridId, int slotIndex, string resourceId )
	{
		if ( !Networking.IsHost )
			return;

		if ( Rpc.Caller is { } caller
		     && GameObject.Network is { Active: true, Owner: { } owner }
		     && caller.Id != owner.Id )
			return;

		HostTryUpgradeEquipment( gridId, slotIndex, resourceId );
	}

	/// <summary>
	/// Host: validate once (sheltered workbench in reach, upgradable stack below max tier, recipe
	/// materials in hand), consume the recipe cost and bump the stack's tier. <c>allCrafting</c>
	/// waives the bench and the cost like it does for crafting.
	/// </summary>
	public bool HostTryUpgradeEquipment( string gridId, int slotIndex, string resourceId )
	{
		if ( _inventory is null )
			_inventory = Components.Get<PlayerInventory>();

		if ( _inventory is null || !_inventory.HasHostAuthority )
			return false;

		var hotbar = Components.Get<PlayerHotbar>();
		var isHotbar = string.Equals( gridId, EquipmentUpgrade.HotbarGridId, StringComparison.OrdinalIgnoreCase );
		var isBag = string.Equals( gridId, EquipmentUpgrade.BagGridId, StringComparison.OrdinalIgnoreCase );
		if ( !isHotbar && !isBag )
			return false;

		var slot = isHotbar
			? ( hotbar?.GetSlot( slotIndex ) ?? InventorySlot.Empty )
			: _inventory.GetSlot( slotIndex );

		if ( slot.IsEmpty || !EquipmentUpgrade.CanUpgradeFurther( slot ) )
			return false;

		if ( !string.IsNullOrWhiteSpace( resourceId ) && !ResourceCatalog.ResourceIdsMatch( slot.ResourceId, resourceId ) )
			return false;

		var free = AllCraftingHack;

		if ( !free && !Workbench.IsPlayerNearUsableWorkbench( GameObject ) )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] {GameObject.Name}: need a sheltered workbench to upgrade '{slot.ResourceId}'." );
			return false;
		}

		var cost = EquipmentUpgrade.BuildCost( slot.ResourceId );
		if ( cost is null )
			return false;

		if ( cost.Count == 0 )
			free = true;

		if ( !free && !_inventory.HasResources( cost ) )
		{
			if ( LogCrafting )
				Log.Info( $"[PlayerCrafting] {GameObject.Name}: missing materials to upgrade '{slot.ResourceId}'." );
			return false;
		}

		if ( !free && !_inventory.HostTryConsumeResources( cost ) )
			return false;

		var nextTier = EquipmentUpgrade.NormalizeTier( slot.Tier ) + 1;
		var applied = isHotbar ? hotbar.HostSetTier( slotIndex, nextTier ) : _inventory.HostSetTier( slotIndex, nextTier );

		if ( LogCrafting )
			Log.Info( $"[PlayerCrafting] {GameObject.Name}: upgraded {slot.ResourceId} to tier {EquipmentUpgrade.ToRoman( nextTier )} (applied={applied}{(free ? ", free" : string.Empty)})." );

		return applied;
	}

	static List<CraftingIngredient> BuildIngredients( CraftingRecipe recipe )
	{
		var list = new List<CraftingIngredient>();
		if ( recipe.Ingredients is null )
			return list;

		for ( var i = 0; i < recipe.Ingredients.Count; i++ )
		{
			var ing = recipe.Ingredients[i];
			if ( ing is null )
				continue;

			list.Add( new CraftingIngredient
			{
				ResourceId = ing.ResourceId,
				Amount = Math.Max( 1, ing.Amount ),
			} );
		}

		return list;
	}
}
