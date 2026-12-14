using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Recipe discovery on the pawn (Mark 2026-11-30). The owner feeds <see cref="RecipeKnowledge"/> with what the pawn
/// holds whenever the inventory, hotbar or equipment changes, and reports its known recipe ids to the host, which checks
/// them once per craft / placement / augment (<see cref="HostKnowsRecipe"/>). The owner's dev switch
/// (<see cref="DevToolsSettings.ShowAllRecipes"/>) is mirrored onto the pawn like <see cref="AllCraftingHack"/>.
/// </summary>
public sealed partial class PlayerCrafting
{
	/// <summary>Owner's <see cref="DevToolsSettings.ShowAllRecipes"/>: the host lets this pawn use any recipe, known or not.</summary>
	[Sync] public bool ShowAllRecipesHack { get; private set; }

	PlayerController _recipeController;
	PlayerHotbar _recipeHotbar;
	PlayerEquipment _recipeEquipment;
	bool _recipeOwnerBound;
	bool _recipeScanDirty;
	bool _recipeReportDirty;

	/// <summary>Host: the known recipe ids this pawn's owner reported last (remote owners only).</summary>
	readonly RecipeIdSet _hostKnownRecipes = new();

	bool IsRecipeOwner =>
		GameObject.Network is not { Active: true } net || net.IsOwner;

	/// <summary>Owner: bind once, then scan / report at most once a frame and only after a change.</summary>
	void TickRecipes()
	{
		if ( !IsRecipeOwner )
			return;

		if ( ShowAllRecipesHack != DevToolsSettings.ShowAllRecipes )
			ShowAllRecipesHack = DevToolsSettings.ShowAllRecipes;

		// Only the player's own driven pawn feeds the history: scripted test clones (combat_test, inventory_test …) are
		// host-owned too, but run with their PlayerController off, and must not teach the host's player their items.
		_recipeController ??= Components.Get<PlayerController>();
		if ( _recipeController is not { Enabled: true } )
			return;

		if ( !_recipeOwnerBound )
			BindRecipeOwner();

		if ( _recipeScanDirty )
		{
			_recipeScanDirty = false;
			ScanHeldItems();
		}

		if ( _recipeReportDirty )
		{
			_recipeReportDirty = false;
			ReportKnownToHost();
		}
	}

	void BindRecipeOwner()
	{
		_inventory ??= Components.Get<PlayerInventory>();
		_recipeHotbar = Components.Get<PlayerHotbar>();
		_recipeEquipment = Components.Get<PlayerEquipment>();
		if ( _inventory is null )
			return;

		_recipeOwnerBound = true;
		_inventory.InventoryChanged += MarkRecipeScanDirty;
		if ( _recipeHotbar is not null )
			_recipeHotbar.HotbarChanged += MarkRecipeScanDirty;
		if ( _recipeEquipment is not null )
			_recipeEquipment.EquipmentChanged += MarkRecipeScanDirty;
		RecipeKnowledge.Changed += MarkRecipeReportDirty;

		_recipeScanDirty = true;
		_recipeReportDirty = true;
	}

	void UnbindRecipeOwner()
	{
		if ( !_recipeOwnerBound )
			return;

		_recipeOwnerBound = false;
		if ( _inventory is not null )
			_inventory.InventoryChanged -= MarkRecipeScanDirty;
		if ( _recipeHotbar is not null )
			_recipeHotbar.HotbarChanged -= MarkRecipeScanDirty;
		if ( _recipeEquipment is not null )
			_recipeEquipment.EquipmentChanged -= MarkRecipeScanDirty;
		RecipeKnowledge.Changed -= MarkRecipeReportDirty;
	}

	protected override void OnDestroy()
	{
		UnbindRecipeOwner();
		base.OnDestroy();
	}

	void MarkRecipeScanDirty() => _recipeScanDirty = true;
	void MarkRecipeReportDirty() => _recipeReportDirty = true;

	/// <summary>Everything in the pawn's hands right now joins the item history (new ids only cost anything).</summary>
	void ScanHeldItems()
	{
		var ids = new List<string>();
		if ( _inventory is not null )
		{
			foreach ( var slot in _inventory.Slots )
			{
				if ( !slot.IsEmpty )
					ids.Add( slot.ResourceId );
			}
		}

		if ( _recipeHotbar is not null )
		{
			foreach ( var slot in _recipeHotbar.Slots )
			{
				if ( !slot.IsEmpty )
					ids.Add( slot.ResourceId );
			}
		}

		if ( _recipeEquipment is not null )
		{
			foreach ( var kind in Enum.GetValues<EquipmentSlot>() )
			{
				var slot = _recipeEquipment.GetSlot( kind );
				if ( !slot.IsEmpty )
					ids.Add( slot.ResourceId );
			}
		}

		RecipeKnowledge.RecordItems( ids );
	}

	void ReportKnownToHost()
	{
		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			return;

		RpcHostReportKnownRecipes( string.Join( ",", RecipeKnowledge.CollectKnown() ) );
	}

	[Rpc.Host( NetFlags.Reliable )]
	void RpcHostReportKnownRecipes( string joinedIds )
	{
		if ( !Networking.IsHost )
			return;

		if ( Rpc.Caller is { } caller && GameObject.Network is { Active: true, Owner: { } owner } && caller.Id != owner.Id )
			return;

		_hostKnownRecipes.Clear();
		foreach ( var id in (joinedIds ?? string.Empty).Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) )
			_hostKnownRecipes.Add( id );
	}

	/// <summary>
	/// Host, once per craft / placement / augment: may this pawn's player use <paramref name="recipeId"/>? The host's own
	/// pawn (and offline) asks <see cref="RecipeKnowledge"/> directly; a remote player's answer is the list their machine
	/// reported. The owner's Show all recipes switch waives it.
	/// </summary>
	public bool HostKnowsRecipe( string recipeId )
	{
		if ( ShowAllRecipesHack || string.IsNullOrWhiteSpace( recipeId ) )
			return true;

		if ( IsRecipeOwner )
			return RecipeKnowledge.IsKnown( recipeId );

		return _hostKnownRecipes.Contains( recipeId ) || RecipeDiscoveryCatalog.IsDefault( recipeId );
	}

	/// <summary>Host: <see cref="HostKnowsRecipe"/> for whoever <paramref name="player"/> is; anything without a crafting pawn passes.</summary>
	public static bool HostPlayerKnowsRecipe( GameObject player, string recipeId )
	{
		if ( player is null || !player.IsValid() )
			return true;

		var crafting = player.Components.Get<PlayerCrafting>( FindMode.EverythingInSelfAndAncestors );
		return crafting is null || crafting.HostKnowsRecipe( recipeId );
	}

	/// <summary>
	/// Host: award a recipe (or a discovery group) to this pawn's player — achievements and anything else the host
	/// decides. Lands in that player's own <see cref="RecipeKnowledge"/> (with the unlock popup there).
	/// </summary>
	public void HostAwardRecipe( string recipeOrGroupId )
	{
		if ( string.IsNullOrWhiteSpace( recipeOrGroupId ) )
			return;

		if ( IsRecipeOwner )
		{
			RecipeKnowledge.Award( recipeOrGroupId );
			return;
		}

		if ( Networking.IsHost )
			RpcOwnerAwardRecipe( recipeOrGroupId );
	}

	[Rpc.Owner( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcOwnerAwardRecipe( string recipeOrGroupId ) => RecipeKnowledge.Award( recipeOrGroupId );
}
