using System;
using System.Collections.Generic;

namespace Survival;

/// <summary>
/// Taking stacks out of the bag in reading order for the <see cref="Furnace"/> (Mark 2026-12-23: "it should prioritize top
/// left slots and go to the right, like reading a book"). Bag slots are laid out row-major (<see cref="Columns"/> wide,
/// <c>InventoryMenuSection</c> builds row by row from index 0), so slot index order is reading order.
/// </summary>
public sealed partial class PlayerInventory
{
	/// <summary>
	/// Host: walk the bag top-left to bottom-right and take every stack <paramref name="accepts"/> says yes to, up to
	/// <paramref name="maxTotal"/> items in all. Each take is added to <paramref name="taken"/> as (item id, count) in the
	/// order it came out. One inventory change for the whole walk. Returns the number of items taken.
	/// </summary>
	public int HostTakeInReadingOrder( Func<string, bool> accepts, int maxTotal, List<(string ResourceId, int Count)> taken )
	{
		if ( !HasHostAuthority || accepts is null || maxTotal <= 0 )
			return 0;

		EnsureSlotArray();
		var total = 0;
		for ( var i = 0; i < _slots.Length && total < maxTotal; i++ )
		{
			ref var slot = ref _slots[i];
			if ( slot.IsEmpty || slot.Count <= 0 || !accepts( slot.ResourceId ) )
				continue;

			var take = Math.Min( slot.Count, maxTotal - total );
			taken?.Add( (slot.ResourceId, take) );
			slot.Count -= take;
			total += take;
			if ( slot.Count <= 0 )
				slot = InventorySlot.Empty;
		}

		if ( total > 0 )
			NotifyInventoryChanged();

		return total;
	}
}
