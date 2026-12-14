using Sandbox;

namespace Survival;

/// <summary>
/// Settings → Dev tools → Show all items (<see cref="DevItemsPage"/>): a click asks for one of an item. The owner only
/// sends the id; the host checks it is a listed item (<see cref="DevItemList.IsListed"/>) and adds it through
/// <see cref="HostTryAddResource"/> like any pickup, so it lands in the hotbar / bag and syncs as usual. Same trust as the
/// other per-player dev switches the host honours (<see cref="PlayerCrafting.AllCraftingHack"/>): any player's own menu.
/// </summary>
public sealed partial class PlayerInventory
{
	/// <summary>Result of the last local grant, for the page's status line (host / offline only; a client just asked).</summary>
	public enum DevGiveResult { Given, Requested, Full, Unknown }

	/// <summary>Local owner: one of <paramref name="itemId"/> into this pawn's hotbar / bag.</summary>
	public DevGiveResult OwnerRequestDevGive( string itemId )
	{
		if ( string.IsNullOrWhiteSpace( itemId ) || !IsLocalManagingClient() )
			return DevGiveResult.Unknown;

		if ( HasHostAuthority )
			return HostDevGive( itemId );

		RpcHostDevGive( itemId );
		return DevGiveResult.Requested;
	}

	[Rpc.Host]
	void RpcHostDevGive( string itemId )
	{
		if ( !AcceptsOwnerRpc() )
			return;

		HostDevGive( itemId );
	}

	DevGiveResult HostDevGive( string itemId )
	{
		if ( !HasHostAuthority )
			return DevGiveResult.Unknown;

		if ( !DevItemList.IsListed( itemId ) )
		{
			Log.Warning( $"[DevItems] refused '{itemId}': not an item." );
			return DevGiveResult.Unknown;
		}

		var id = ResourceCatalog.NormalizeResourceId( itemId );
		if ( !HostTryAddResource( id, 1 ) )
		{
			Log.Info( $"[DevItems] {GameObject.Name}: no room for {id}." );
			return DevGiveResult.Full;
		}

		Log.Info( $"[DevItems] {GameObject.Name}: gave 1 x {id}." );
		return DevGiveResult.Given;
	}
}
