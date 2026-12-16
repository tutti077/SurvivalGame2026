using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Settings → Dev tools → Show all items (Mark 2026-11-30): every item in the game (<see cref="DevItemList"/>) as icon
/// tiles in groups, in the shared <see cref="UiScrollView"/>. A click puts one of that item in your hotbar / bag through the
/// host (<see cref="PlayerInventory.OwnerRequestDevGive"/>). Soft-cursor page: <see cref="GameSettingsMenuSection"/>
/// forwards hover, Attack1, the wheel and the scrollbar pointer. Tiles are built when the page first opens and rebuilt only
/// when the item list changed (a catalog reload).
/// </summary>
public sealed class DevItemsPage
{
	const int Columns = 8;
	const float TileWidth = 128f;
	const float TileHeight = 120f;
	const float TileGap = 8f;
	const float IconSize = 64f;
	const float ContentPadding = 8f;
	const float HeaderHeight = 34f;
	const float NameFontSize = 15f;
	/// <summary>A little spare width so pixel rounding never wraps a row (KNOWLEDGE [ui] 2026-11-30).</summary>
	const float RowSpare = 6f;

	static float RowWidth => Columns * TileWidth + ( Columns - 1 ) * TileGap + RowSpare;

	/// <summary>The list column's width; also sizes the settings column on this page (<see cref="GameSettingsMenuSection"/>).</summary>
	public static float PageWidth => RowWidth + ContentPadding * 2f + UiScrollView.BarWidth + UiScrollView.BarGap;

	sealed class Tile
	{
		public Panel Panel;
		public DevItem Item;
	}

	sealed class Row
	{
		public Panel Panel;
		public readonly List<Tile> Tiles = new();
	}

	UiScrollView _list;
	Label _status;
	readonly List<Row> _rows = new();
	Tile _hovered;
	int _signature;

	public void Build( Panel body )
	{
		var column = new Panel { Parent = body };
		column.Style.Set( "flex-direction", "column" );
		column.Style.Set( "align-items", "stretch" );
		column.Style.Set( "flex-grow", "1" );
		column.Style.Set( "height", "100%" );
		column.Style.Width = Length.Pixels( PageWidth );

		// What the last click did; a fixed height so the list never moves.
		_status = new Label { Parent = column, Text = "" };
		UiStyle.Text( _status, UiText.Secondary, CraftingMenuSection.SectionEntryFontSize );
		_status.Style.Set( "text-align", "center" );
		_status.Style.Set( "white-space", "nowrap" );
		_status.Style.Set( "overflow", "hidden" );
		_status.Style.Set( "flex-shrink", "0" );
		_status.Style.Height = Length.Pixels( 28f );
		_status.Style.MarginBottom = Length.Pixels( 6f );

		_list = new UiScrollView { Parent = column };
		_list.Style.Set( "width", "100%" );
		_list.Style.Set( "flex-grow", "1" );
		_list.Style.Set( "flex-shrink", "1" );
		_list.Style.Set( "flex-basis", "0px" );
		_list.Style.MinHeight = Length.Pixels( 200f );
		_list.Content.Style.Set( "gap", $"{TileGap}px" );
		_list.Content.Style.Set( "padding", $"{ContentPadding}px" );
	}

	/// <summary>The page was opened: (re)build the tiles if the item list changed since the last time.</summary>
	public void OnShown()
	{
		var items = DevItemList.Collect();
		var signature = items.Count;
		foreach ( var item in items )
			signature = HashCode.Combine( signature, item.Id, item.Name, item.Group );

		if ( signature != _signature || _rows.Count == 0 )
		{
			_signature = signature;
			BuildTiles( items );
		}

		SetStatus( $"{items.Count} items. Click one: it goes into your hotbar or bag." );
	}

	public void OnHidden() => SetHovered( null );

	void BuildTiles( List<DevItem> items )
	{
		_hovered = null;
		_rows.Clear();
		_list.Content.DeleteChildren( true );
		_list.ScrollToTop();

		var height = ContentPadding * 2f;
		Row row = null;
		DevItemGroup? group = null;
		var first = true;

		foreach ( var item in items )
		{
			if ( group != item.Group )
			{
				group = item.Group;
				row = null;
				var header = new Label { Parent = _list.Content, Text = DevItemList.GroupTitle( item.Group ) };
				UiStyle.Text( header, UiText.Header, CraftingMenuSection.SectionHeaderFontSize );
				header.Style.Set( "flex-shrink", "0" );
				header.Style.Set( "pointer-events", "none" );
				header.Style.Height = Length.Pixels( HeaderHeight );
				header.Style.Set( "align-items", "flex-end" );
				height += HeaderHeight + ( first ? 0f : TileGap );
				first = false;
			}

			if ( row is null || row.Tiles.Count >= Columns )
			{
				row = new Row { Panel = new Panel { Parent = _list.Content } };
				row.Panel.Style.Set( "flex-direction", "row" );
				row.Panel.Style.Set( "gap", $"{TileGap}px" );
				row.Panel.Style.Set( "flex-shrink", "0" );
				row.Panel.Style.Set( "pointer-events", "none" );
				row.Panel.Style.Width = Length.Pixels( RowWidth );
				row.Panel.Style.Height = Length.Pixels( TileHeight );
				_rows.Add( row );
				height += TileHeight + TileGap;
			}

			row.Tiles.Add( BuildTile( row.Panel, item ) );
		}

		_list.SetContentHeightHint( height );
	}

	static Tile BuildTile( Panel parent, DevItem item )
	{
		var tile = new Panel { Parent = parent };
		tile.Style.Width = Length.Pixels( TileWidth );
		tile.Style.Height = Length.Pixels( TileHeight );
		tile.Style.Set( "flex-shrink", "0" );
		tile.Style.Set( "flex-direction", "column" );
		tile.Style.Set( "align-items", "center" );
		tile.Style.Set( "pointer-events", "none" );
		tile.Style.PaddingTop = Length.Pixels( 8f );
		tile.Style.PaddingLeft = Length.Pixels( 4f );
		tile.Style.PaddingRight = Length.Pixels( 4f );
		UiStyle.Slot( tile );

		var icon = new Panel { Parent = tile };
		icon.Style.Width = Length.Pixels( IconSize );
		icon.Style.Height = Length.Pixels( IconSize );
		icon.Style.Set( "flex-shrink", "0" );
		icon.Style.Set( "pointer-events", "none" );
		ResourceCatalog.ApplyStackVisual( icon, null, new InventorySlot { ResourceId = item.Id, Count = 1 } );

		// Two lines at most, cut below: the tile never grows.
		var name = new Label { Parent = tile, Text = item.Name };
		UiStyle.Text( name, UiText.Body, NameFontSize );
		name.Style.Set( "text-align", "center" );
		name.Style.Set( "white-space", "normal" );
		name.Style.Set( "overflow", "hidden" );
		name.Style.Set( "pointer-events", "none" );
		name.Style.Width = Length.Percent( 100 );
		name.Style.MaxHeight = Length.Pixels( 38f );
		name.Style.MarginTop = Length.Pixels( 4f );

		return new Tile { Panel = tile, Item = item };
	}

	Tile TileAt( Vector2 screenPos )
	{
		if ( _list is null || !_list.ViewContains( screenPos ) )
			return null;

		foreach ( var row in _rows )
		{
			if ( !InventoryScreenPointer.PanelBoxContainsScreen( row.Panel, screenPos ) )
				continue;

			foreach ( var tile in row.Tiles )
			{
				if ( InventoryScreenPointer.PanelBoxContainsScreen( tile.Panel, screenPos ) )
					return tile;
			}

			return null;
		}

		return null;
	}

	/// <summary>Per frame while the page is open: the tile under the soft cursor lights up.</summary>
	public void Tick( Vector2 screenPos ) => SetHovered( _list is { IsDragging: true } ? null : TileAt( screenPos ) );

	void SetHovered( Tile tile )
	{
		if ( ReferenceEquals( tile, _hovered ) )
			return;

		if ( _hovered?.Panel is { } old && old.IsValid() )
			UiStyle.SetSlotState( old, UiSlotState.Idle );

		_hovered = tile;

		if ( _hovered?.Panel is { } now && now.IsValid() )
			UiStyle.SetSlotState( now, UiSlotState.Hover );
	}

	/// <summary>Soft-cursor Attack1: a tile asks the host for one of its item.</summary>
	public bool TryClick( Vector2 screenPos )
	{
		var tile = TileAt( screenPos );
		if ( tile is null )
			return false;

		var inventory = DevPlayerControls.FindLocal()?.Components.Get<PlayerInventory>();
		if ( inventory is null )
		{
			SetStatus( "No player to give it to." );
			return true;
		}

		var name = tile.Item.Name;
		SetStatus( inventory.OwnerRequestDevGive( tile.Item.Id ) switch
		{
			PlayerInventory.DevGiveResult.Given => $"Gave 1 x {name}.",
			PlayerInventory.DevGiveResult.Requested => $"Asked the host for 1 x {name}.",
			PlayerInventory.DevGiveResult.Full => $"No room for {name}: hotbar and bag are full.",
			_ => $"Could not give {name}.",
		} );
		return true;
	}

	public void ApplyWheel( Vector2 wheel ) => _list?.ApplyWheel( wheel );

	public bool TryHandleScrollbarPointer( Vector2 screenPos, bool pressed ) =>
		_list is not null && _list.IsValid() && _list.TryHandlePointer( screenPos, pressed );

	public void EndDrag() => _list?.EndDrag();

	void SetStatus( string text )
	{
		if ( _status is not null && _status.IsValid() && _status.Text != text )
			_status.Text = text;
	}
}
