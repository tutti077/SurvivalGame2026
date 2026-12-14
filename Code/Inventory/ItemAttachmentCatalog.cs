using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// An item id can carry a variant: <c>headdress#5</c> is the headdress with attachment bits 0 and 2 on. The variant rides
/// in the id itself, so it travels through every grid, the cursor, drops, loot bags and saves with no extra field; the
/// catalogs look an item up by <see cref="BaseId"/>.
/// </summary>
public static class ItemVariants
{
	public const char Separator = '#';

	/// <summary>The id without its variant (<c>headdress#5</c> → <c>headdress</c>).</summary>
	public static string BaseId( string id )
	{
		if ( id is null )
			return null;
		var at = id.IndexOf( Separator );
		return at < 0 ? id : id.Substring( 0, at );
	}

	/// <summary>The variant bits of an id (0 = plain).</summary>
	public static int Mask( string id )
	{
		if ( id is null )
			return 0;
		var at = id.IndexOf( Separator );
		return at >= 0 && int.TryParse( id.AsSpan( at + 1 ), out var mask ) && mask > 0 ? mask : 0;
	}

	public static string WithMask( string id, int mask ) =>
		mask <= 0 ? BaseId( id ) : $"{BaseId( id )}{Separator}{mask}";
}

/// <summary>
/// Things a player adds to an item by dropping them on it in the inventory (Mark 2026-11-28: the headdress starts with
/// no feathers and takes one of each allowed bird's feather). <c>data/item_attachments.json</c>: per item, an ordered
/// list of attachments - the resource that is used up and the model drawn on the item, already placed in the item
/// model's own frame. An attachment's place in the list is its variant bit (<see cref="ItemVariants"/>), so the list is
/// append-only. Attaching is permanent.
/// </summary>
public static class ItemAttachmentCatalog
{
	const string FilePath = "data/item_attachments.json";

	public sealed class Attachment
	{
		public string ResourceId { get; set; } = string.Empty;
		public string Model { get; set; } = string.Empty;
	}

	sealed class ItemRow
	{
		public string ItemId { get; set; } = string.Empty;
		public List<Attachment> Attachments { get; set; } = new();
	}

	sealed class AttachmentFile
	{
		public List<ItemRow> Items { get; set; } = new();
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	static readonly Dictionary<string, List<Attachment>> ByItem = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;

	/// <summary>Re-read <c>data/item_attachments.json</c> (TuningDataReload: the tuning editor saved it).</summary>
	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		ByItem.Clear();

		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;
				var file = JsonSerializer.Deserialize<AttachmentFile>( FileSystem.Mounted.ReadAllText( path ), JsonOptions );
				if ( file?.Items is null )
					continue;
				foreach ( var row in file.Items )
				{
					if ( row is null || string.IsNullOrWhiteSpace( row.ItemId ) || row.Attachments is null )
						continue;
					foreach ( var a in row.Attachments )
						a.ResourceId = ResourceCatalog.NormalizeResourceId( a.ResourceId?.Trim() ?? string.Empty );
					ByItem[ResourceCatalog.NormalizeResourceId( row.ItemId.Trim() )] = row.Attachments;
				}

				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[ItemAttachmentCatalog] Failed reading '{path}': {e.Message}" );
			}
		}
	}

	/// <summary>The item's attachment list (bit order), or null when it takes none.</summary>
	public static IReadOnlyList<Attachment> For( string itemId )
	{
		EnsureLoaded();
		if ( ByItem.Count == 0 || string.IsNullOrWhiteSpace( itemId ) )
			return null;
		return ByItem.TryGetValue( ResourceCatalog.BaseId( itemId ), out var list ) ? list : null;
	}

	/// <summary>
	/// The id <paramref name="itemId"/> becomes when one <paramref name="addedResourceId"/> is attached. False when the
	/// item does not take that resource or already carries it.
	/// </summary>
	public static bool TryAttach( string itemId, string addedResourceId, out string newItemId )
	{
		newItemId = null;
		var list = For( itemId );
		if ( list is null || string.IsNullOrWhiteSpace( addedResourceId ) )
			return false;

		var added = ResourceCatalog.NormalizeResourceId( addedResourceId );
		var mask = ItemVariants.Mask( itemId );
		for ( var bit = 0; bit < list.Count && bit < 30; bit++ )
		{
			if ( !string.Equals( list[bit].ResourceId, added, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( (mask & (1 << bit)) != 0 )
				return false;

			newItemId = ItemVariants.WithMask( itemId, mask | (1 << bit) );
			return true;
		}

		return false;
	}

	/// <summary>The attachments this id carries, in list order (models to draw, names for the tooltip).</summary>
	public static void GetAttached( string itemId, List<Attachment> into )
	{
		into.Clear();
		var mask = ItemVariants.Mask( itemId );
		if ( mask == 0 )
			return;
		var list = For( itemId );
		if ( list is null )
			return;
		for ( var bit = 0; bit < list.Count && bit < 30; bit++ )
		{
			if ( (mask & (1 << bit)) != 0 )
				into.Add( list[bit] );
		}
	}

	/// <summary>
	/// Draw an item's attachments on the object that draws the item: one child renderer per attachment at the item's own
	/// origin (the attachment models are authored in the item model's frame). Children are returned so a caller that
	/// rebuilds can destroy them.
	/// </summary>
	public static void SpawnAttachmentRenderers( GameObject itemObject, string itemId, List<GameObject> spawned = null, bool localOnly = false )
	{
		var mask = ItemVariants.Mask( itemId );
		if ( mask == 0 || !itemObject.IsValid() )
			return;
		var list = For( itemId );
		if ( list is null )
			return;

		for ( var bit = 0; bit < list.Count && bit < 30; bit++ )
		{
			if ( (mask & (1 << bit)) == 0 || string.IsNullOrWhiteSpace( list[bit].Model ) )
				continue;
			if ( Model.Load( list[bit].Model ) is not { IsError: false } model )
				continue;

			var child = new GameObject( true, "attachment" );
			child.Parent = itemObject;
			child.LocalTransform = global::Transform.Zero;
			if ( localOnly )
			{
				child.NetworkMode = NetworkMode.Never;
				child.Flags |= GameObjectFlags.NotSaved;
			}

			child.Components.Create<ModelRenderer>().Model = model;
			spawned?.Add( child );
		}
	}
}
