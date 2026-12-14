using System;
using System.Collections.Generic;

namespace Survival;

/// <summary>
/// The groups the Settings → Dev tools → Show all items page lists, top to bottom. The catalogs carry no item category, so
/// the split is by data: gear = an equipment profile, ammo, or an item that does not stack (crafted weapons and armor
/// without a profile yet, trinkets, techniques).
/// </summary>
public enum DevItemGroup
{
	Gear,
	Food,
	Materials,
	Augments,
}

/// <summary>One item the dev items page can hand out: the id given (a variant id for a dressed item) and its shown name.</summary>
public readonly record struct DevItem( string Id, string Name, DevItemGroup Group );

/// <summary>
/// Every item in the game, for the dev "Show all items" page (<see cref="DevItemsPage"/>) and the host check on its grant
/// (<see cref="PlayerInventory.OwnerRequestDevGive"/>). The union of every item catalog: resources.json (materials, feathers,
/// seeds, wearables), food_items.json, equipment_profiles.json, crafting outputs and ingredients, augment_definitions.json.
/// An item that takes attachments (<see cref="ItemAttachmentCatalog"/>: the headdress and its feathers) is also listed once
/// fully dressed (<see cref="ItemVariants"/>, every attachment bit on). Built on demand: the page builds it when it opens,
/// the host once per grant.
/// </summary>
public static class DevItemList
{
	public static string GroupTitle( DevItemGroup group ) => group switch
	{
		DevItemGroup.Gear => "Weapons, tools & gear",
		DevItemGroup.Food => "Food",
		DevItemGroup.Materials => "Materials",
		DevItemGroup.Augments => "Augments",
		_ => group.ToString(),
	};

	/// <summary>Every item, grouped (<see cref="DevItemGroup"/> order) and sorted by name inside a group.</summary>
	public static List<DevItem> Collect()
	{
		var ids = CollectBaseIds();
		var items = new List<DevItem>( ids.Count + 4 );

		foreach ( var id in ids )
		{
			var name = ResourceCatalog.Resolve( id ).DisplayName;
			if ( string.IsNullOrWhiteSpace( name ) )
				name = id;

			var group = GroupOf( id );
			items.Add( new DevItem( id, name, group ) );

			// Dressed variant: one of each attachment already on (headdress with all six feathers).
			var attachments = ItemAttachmentCatalog.For( id );
			if ( attachments is { Count: > 0 and < 31 } )
			{
				var full = ItemVariants.WithMask( id, ( 1 << attachments.Count ) - 1 );
				items.Add( new DevItem( full, $"{name} (all {attachments.Count})", group ) );
			}
		}

		items.Sort( ( a, b ) =>
		{
			var byGroup = a.Group.CompareTo( b.Group );
			return byGroup != 0 ? byGroup : string.Compare( a.Name, b.Name, StringComparison.OrdinalIgnoreCase );
		} );
		return items;
	}

	/// <summary>Host, before a grant: is this id one the page lists (base item or its dressed variant)?</summary>
	public static bool IsListed( string id )
	{
		if ( string.IsNullOrWhiteSpace( id ) )
			return false;

		var baseId = ResourceCatalog.BaseId( id );
		if ( !CollectBaseIds().Contains( baseId ) )
			return false;

		var mask = ItemVariants.Mask( id );
		if ( mask == 0 )
			return string.Equals( ResourceCatalog.NormalizeResourceId( id ), baseId, StringComparison.OrdinalIgnoreCase );

		var attachments = ItemAttachmentCatalog.For( baseId );
		return attachments is { Count: > 0 and < 31 } && mask == ( 1 << attachments.Count ) - 1;
	}

	static DevItemGroup GroupOf( string id )
	{
		if ( AugmentCatalog.IsAugment( id ) )
			return DevItemGroup.Augments;
		if ( FoodCatalog.TryGet( id, out _ ) )
			return DevItemGroup.Food;
		if ( AmmoCatalog.IsAmmo( id ) || EquipmentCatalog.TryGet( id, out _ ) || ResourceCatalog.GetMaxStack( id ) <= 1 )
			return DevItemGroup.Gear;
		return DevItemGroup.Materials;
	}

	static HashSet<string> CollectBaseIds()
	{
		var ids = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		void Add( string raw )
		{
			var id = ResourceCatalog.NormalizeResourceId( raw?.Trim() ?? string.Empty );
			if ( !string.IsNullOrWhiteSpace( id ) )
				ids.Add( ItemVariants.BaseId( id ) );
		}

		foreach ( var data in ResourceDefinitionCatalog.All )
			Add( data?.Id );
		foreach ( var food in FoodCatalog.All )
			Add( food?.ResourceId );
		foreach ( var profile in EquipmentCatalog.All )
			Add( profile?.ResourceId );
		foreach ( var augment in AugmentCatalog.All )
			Add( augment?.Id );
		foreach ( var recipe in CraftingRecipeCatalog.All )
		{
			if ( recipe is null )
				continue;
			Add( recipe.Id );
			if ( recipe.Ingredients is null )
				continue;
			foreach ( var ingredient in recipe.Ingredients )
				Add( ingredient?.ResourceId );
		}

		return ids;
	}
}
