using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// World-object item storage (chest, death loot, etc.) — host-authoritative slot grid.
/// Stack rules come from <see cref="InventoryStackRules"/>. After NetworkSpawn, contents are
/// Broadcast to all peers (shared view). Clients predict locally then host confirms; concurrent
/// takes serialize on the host (first Rpc wins, losers get a full contents resync).
/// A client's RPC carries intent only: what it takes lands on that player's host cursor
/// (<c>PlayerInventory.HostCursor.cs</c>) and what it places is spent from it.
/// </summary>
[Title( "Container Inventory" )]
public sealed class ContainerInventory : Component
{
	[Property] public int SlotCount { get; set; } = InventoryDefaults.DefaultSlotCount;

	[Property] public int Columns { get; set; } = InventoryDefaults.DefaultColumns;

	[Property] public string DisplayName { get; set; } = "Chest";

	/// <summary>Players can only remove items (death loot bags). Host fill still works via <see cref="HostDepositStack"/>.</summary>
	[Property, Title( "Take Only (no deposits)" )]
	public bool TakeOnly { get; set; }

	/// <summary>Destroy the owning object once the last item is removed (death loot bags).</summary>
	[Property, Title( "Destroy When Emptied" )]
	public bool DestroyWhenEmpty { get; set; }

	/// <summary>Bumps when host contents change — remotes can detect a missed Broadcast.</summary>
	/// <summary>
	/// One slot that only accepts <see cref="RestrictedSlotResourceId"/> (a fuel tank, a furnace input).
	/// -1 = no restriction. Prefab-authored, so every peer knows it without a broadcast. Deposits into
	/// that slot are refused for anything else, and stack absorbs / quick-moves skip it unless the item
	/// matches. First user: the vehicle fuel slot (<see cref="Vehicle"/>).
	/// </summary>
	[Property, Group( "Restricted Slot" ), Title( "Restricted Slot Index" )]
	public int RestrictedSlotIndex { get; set; } = -1;

	[Property, Group( "Restricted Slot" ), Title( "Restricted Slot Resource Id" )]
	public string RestrictedSlotResourceId { get; set; } = string.Empty;

	/// <summary>Short label painted on the empty restricted slot ("FUEL").</summary>
	[Property, Group( "Restricted Slot" ), Title( "Restricted Slot Label" )]
	public string RestrictedSlotLabel { get; set; } = string.Empty;

	/// <summary>
	/// Every slot snaps back to the stock set by <see cref="HostStockInfiniteSupply"/> after each take, so
	/// stacks never run out. Only the dev supply (<see cref="GameHacks.DevSupply"/>) uses it; pair with
	/// <see cref="TakeOnly"/>.
	/// </summary>
	[Property, Title( "Infinite Supply" )]
	public bool InfiniteSupply { get; set; }

	[Sync( SyncFlags.FromHost )]
	public int ContentsVersion { get; set; }

	public event Action ContentsChanged;

	InventorySlot[] _slots = Array.Empty<InventorySlot>();
	InventorySlot[] _supplyStock = Array.Empty<InventorySlot>();
	/// <summary>Client: the newest <see cref="ContentsVersion"/> whose contents arrived (carried in the broadcast itself).</summary>
	int _lastAppliedContentsVersion = -1;

	/// <summary>Client: when the synced <see cref="ContentsVersion"/> first ran ahead of the contents we hold (-1 = it is not ahead).</summary>
	double _versionAheadSince = -1;

	/// <summary>
	/// Client: how long the synced version may run ahead of the contents before we ask the host again. The version and the
	/// contents travel separately ([Sync] vs a reliable RPC), so either can land first; asking at once, as before, made
	/// every push trigger another push whenever the RPC won the race.
	/// </summary>
	const double ContentsResyncGraceSeconds = 1.0;

	public bool HasHostAuthority =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	protected override void OnStart()
	{
		base.OnStart();
		EnsureSlotArray();

		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			RpcHostRequestContentsSync();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost || GameObject.Network is not { Active: true } )
			return;

		if ( ContentsVersion <= _lastAppliedContentsVersion )
		{
			_versionAheadSince = -1;
			return;
		}

		// The host changed the contents: the broadcast is normally already on its way, so only ask again if it never came
		if ( _versionAheadSince < 0 )
		{
			_versionAheadSince = RealTime.Now;
			return;
		}
		if ( RealTime.Now - _versionAheadSince < ContentsResyncGraceSeconds )
			return;

		_versionAheadSince = RealTime.Now;
		RpcHostRequestContentsSync();
	}

	public InventorySlot GetSlot( int index )
	{
		EnsureSlotArray();
		if ( index < 0 || index >= _slots.Length )
			return InventorySlot.Empty;
		return _slots[index];
	}

	public bool HasRestrictedSlot => RestrictedSlotIndex >= 0 && !string.IsNullOrWhiteSpace( RestrictedSlotResourceId );

	public bool IsSlotRestricted( int slotIndex ) => HasRestrictedSlot && slotIndex == RestrictedSlotIndex;

	/// <summary>May this resource sit in this slot? Everything is fine outside the restricted slot.</summary>
	public bool SlotAccepts( int slotIndex, string resourceId )
	{
		if ( !IsSlotRestricted( slotIndex ) )
			return true;
		if ( string.IsNullOrWhiteSpace( resourceId ) )
			return true;
		return ResourceCatalog.ResourceIdsMatch( resourceId, RestrictedSlotResourceId );
	}

	/// <summary>Drag / drop between <paramref name="sourceSlotIndex"/> and <paramref name="targetSlotIndex"/> with <paramref name="held"/> landing on the target: both ends must accept what they receive.</summary>
	bool DragAccepts( int sourceSlotIndex, int targetSlotIndex, in InventoryCursorStack held )
	{
		if ( !HasRestrictedSlot )
			return true;

		EnsureSlotArray();
		if ( !SlotAccepts( targetSlotIndex, held.ResourceId ) )
			return false;

		// Whatever sits on the target moves back to the source.
		if ( targetSlotIndex >= 0 && targetSlotIndex < _slots.Length && !_slots[targetSlotIndex].IsEmpty
		     && !SlotAccepts( sourceSlotIndex, _slots[targetSlotIndex].ResourceId ) )
			return false;

		return true;
	}

	/// <summary>Absorb into every slot the stack may use (the restricted slot only when it matches).</summary>
	bool AbsorbRespectingRestriction( ref InventoryCursorStack held )
	{
		EnsureSlotArray();
		if ( !HasRestrictedSlot || RestrictedSlotIndex >= _slots.Length )
			return InventoryStackRules.AbsorbStack( _slots, ref held );

		if ( SlotAccepts( RestrictedSlotIndex, held.ResourceId ) )
		{
			// The matching item fills its own slot first (fuel goes in the tank), then spills over.
			var single = new[] { _slots[RestrictedSlotIndex] };
			var changedFirst = InventoryStackRules.AbsorbStack( single, ref held );
			if ( changedFirst )
				_slots[RestrictedSlotIndex] = single[0];
			if ( held.IsEmpty )
				return changedFirst;
			return InventoryStackRules.AbsorbStack( _slots, ref held ) || changedFirst;
		}

		var view = new InventorySlot[_slots.Length - 1];
		for ( int i = 0, j = 0; i < _slots.Length; i++ )
		{
			if ( i == RestrictedSlotIndex )
				continue;
			view[j++] = _slots[i];
		}

		var changed = InventoryStackRules.AbsorbStack( view, ref held );
		if ( changed )
		{
			for ( int i = 0, j = 0; i < _slots.Length; i++ )
			{
				if ( i == RestrictedSlotIndex )
					continue;
				_slots[i] = view[j++];
			}
		}

		return changed;
	}

	/// <summary>Host: put up to <paramref name="count"/> of a resource straight into one slot (dev fuel fill). Returns the amount placed.</summary>
	public int HostTryDepositIntoSlot( int slotIndex, string resourceId, int count )
	{
		if ( !HasHostAuthority || count <= 0 || string.IsNullOrWhiteSpace( resourceId ) )
			return 0;

		EnsureSlotArray();
		if ( slotIndex < 0 || slotIndex >= _slots.Length )
			return 0;

		var id = ResourceCatalog.NormalizeResourceId( resourceId );
		if ( !SlotAccepts( slotIndex, id ) )
			return 0;

		ref var slot = ref _slots[slotIndex];
		if ( !slot.IsEmpty && !ResourceCatalog.ResourceIdsMatch( slot.ResourceId, id ) )
			return 0;

		var add = ResourceCatalog.ClampAddToStack( id, slot.IsEmpty ? 0 : slot.Count, count );
		if ( add <= 0 )
			return 0;

		if ( slot.IsEmpty )
			slot = new InventorySlot { ResourceId = id, Count = add };
		else
			slot.Count += add;

		Apply( true );
		return add;
	}

	/// <summary>Host: take up to <paramref name="count"/> out of one slot (fuel burn, furnace input). Returns the amount removed.</summary>
	public int HostTryRemoveFromSlot( int slotIndex, int count )
	{
		if ( !HasHostAuthority || count <= 0 )
			return 0;

		EnsureSlotArray();
		if ( slotIndex < 0 || slotIndex >= _slots.Length || _slots[slotIndex].IsEmpty )
			return 0;

		ref var slot = ref _slots[slotIndex];
		var take = Math.Min( count, slot.Count );
		slot.Count -= take;
		if ( slot.Count <= 0 )
			slot = InventorySlot.Empty;

		Apply( true );
		return take;
	}

	/// <summary>Owner/client entry: predict locally, host confirms and Broadcasts shared truth.</summary>
	public bool OwnerTryPickupAll( int slotIndex, out InventorySlot picked )
	{
		picked = InventorySlot.Empty;
		EnsureSlotArray();
		if ( HasHostAuthority )
			return TryPickupAll( slotIndex, out picked );

		var ok = InventoryStackRules.PickupAll( _slots, slotIndex, out picked );
		if ( ok )
			ContentsChanged?.Invoke();
		RpcHostPickupAll( slotIndex );
		return ok;
	}

	public bool OwnerTryPlaceHeld( int slotIndex, ref InventoryCursorStack held )
	{
		EnsureSlotArray();
		if ( HasHostAuthority )
			return TryPlaceHeld( slotIndex, ref held );

		if ( TakeOnly || !SlotAccepts( slotIndex, held.ResourceId ) )
			return false;

		var ok = InventoryStackRules.PlaceHeld( _slots, slotIndex, ref held );
		if ( ok )
			ContentsChanged?.Invoke();
		RpcHostPlaceHeld( slotIndex );
		return ok;
	}

	public bool OwnerTryFinishDragDrop( int sourceSlotIndex, int targetSlotIndex, ref InventoryCursorStack held )
	{
		EnsureSlotArray();
		if ( HasHostAuthority )
			return TryFinishDragDrop( sourceSlotIndex, targetSlotIndex, ref held );

		if ( TakeOnly )
			return false;

		if ( !DragAccepts( sourceSlotIndex, targetSlotIndex, held ) )
			return false;

		var ok = InventoryStackRules.FinishDragDrop( _slots, sourceSlotIndex, targetSlotIndex, ref held );
		if ( ok )
			ContentsChanged?.Invoke();
		RpcHostFinishDragDrop( sourceSlotIndex, targetSlotIndex );
		return ok;
	}

	public bool OwnerTryTakeOne( int slotIndex, out InventorySlot taken )
	{
		taken = InventorySlot.Empty;
		EnsureSlotArray();
		if ( HasHostAuthority )
			return TryTakeOne( slotIndex, out taken );

		var ok = InventoryStackRules.TakeOne( _slots, slotIndex, out taken );
		if ( ok )
			ContentsChanged?.Invoke();
		RpcHostTakeOne( slotIndex );
		return ok;
	}

	public bool OwnerTryDropOne( int slotIndex, in InventoryCursorStack held, out int placedCount )
	{
		placedCount = 0;
		EnsureSlotArray();
		if ( HasHostAuthority )
			return TryDropOne( slotIndex, held, out placedCount );

		if ( TakeOnly )
			return false;

		if ( !SlotAccepts( slotIndex, held.ResourceId ) )
			return false;

		var ok = InventoryStackRules.DropOne( _slots, slotIndex, held, out placedCount );
		if ( ok )
			ContentsChanged?.Invoke();
		RpcHostDropOne( slotIndex );
		return ok;
	}

	public bool OwnerTryTakeHalf( int slotIndex, out InventorySlot taken )
	{
		taken = InventorySlot.Empty;
		EnsureSlotArray();
		if ( HasHostAuthority )
			return TryTakeHalf( slotIndex, out taken );

		var ok = InventoryStackRules.TakeHalf( _slots, slotIndex, out taken );
		if ( ok )
			ContentsChanged?.Invoke();
		RpcHostTakeHalf( slotIndex );
		return ok;
	}

	public bool OwnerTryPlaceHalf( int slotIndex, ref InventoryCursorStack held )
	{
		EnsureSlotArray();
		if ( HasHostAuthority )
			return TryPlaceHalf( slotIndex, ref held );

		if ( TakeOnly )
			return false;

		if ( !SlotAccepts( slotIndex, held.ResourceId ) )
			return false;

		var ok = InventoryStackRules.PlaceHalf( _slots, slotIndex, ref held );
		if ( ok )
			ContentsChanged?.Invoke();
		RpcHostPlaceHalf( slotIndex );
		return ok;
	}

	public bool TryPickupAll( int slotIndex, out InventorySlot picked )
	{
		picked = InventorySlot.Empty;
		if ( !HasHostAuthority )
			return false;

		EnsureSlotArray();
		return Apply( InventoryStackRules.PickupAll( _slots, slotIndex, out picked ) );
	}

	public bool TryPlaceHeld( int slotIndex, ref InventoryCursorStack held )
	{
		if ( !HasHostAuthority || TakeOnly || !SlotAccepts( slotIndex, held.ResourceId ) )
			return false;

		EnsureSlotArray();
		return Apply( InventoryStackRules.PlaceHeld( _slots, slotIndex, ref held ) );
	}

	public bool TryFinishDragDrop( int sourceSlotIndex, int targetSlotIndex, ref InventoryCursorStack held )
	{
		if ( !HasHostAuthority || TakeOnly || !DragAccepts( sourceSlotIndex, targetSlotIndex, held ) )
			return false;

		EnsureSlotArray();
		return Apply( InventoryStackRules.FinishDragDrop( _slots, sourceSlotIndex, targetSlotIndex, ref held ) );
	}

	public bool TryTakeOne( int slotIndex, out InventorySlot taken )
	{
		taken = InventorySlot.Empty;
		if ( !HasHostAuthority )
			return false;

		EnsureSlotArray();
		return Apply( InventoryStackRules.TakeOne( _slots, slotIndex, out taken ) );
	}

	public bool TryDropOne( int slotIndex, in InventoryCursorStack held, out int placedCount )
	{
		placedCount = 0;
		if ( !HasHostAuthority || TakeOnly || !SlotAccepts( slotIndex, held.ResourceId ) )
			return false;

		EnsureSlotArray();
		return Apply( InventoryStackRules.DropOne( _slots, slotIndex, held, out placedCount ) );
	}

	public bool TryTakeHalf( int slotIndex, out InventorySlot taken )
	{
		taken = InventorySlot.Empty;
		if ( !HasHostAuthority )
			return false;

		EnsureSlotArray();
		return Apply( InventoryStackRules.TakeHalf( _slots, slotIndex, out taken ) );
	}

	public bool TryPlaceHalf( int slotIndex, ref InventoryCursorStack held )
	{
		if ( !HasHostAuthority || TakeOnly || !SlotAccepts( slotIndex, held.ResourceId ) )
			return false;

		EnsureSlotArray();
		return Apply( InventoryStackRules.PlaceHalf( _slots, slotIndex, ref held ) );
	}

	public bool TryFindQuickMoveTarget( in InventorySlot stack, out int targetSlotIndex )
	{
		targetSlotIndex = -1;
		if ( TakeOnly )
			return false;

		EnsureSlotArray();
		if ( HasRestrictedSlot && RestrictedSlotIndex < _slots.Length && !stack.IsEmpty
		     && ResourceCatalog.ResourceIdsMatch( stack.ResourceId, RestrictedSlotResourceId ) )
		{
			// Fuel shift-clicked into the buggy lands in the tank when there is room.
			var tank = _slots[RestrictedSlotIndex];
			if ( tank.IsEmpty || ( ResourceCatalog.ResourceIdsMatch( tank.ResourceId, stack.ResourceId ) && tank.Count < ResourceCatalog.GetMaxStack( stack.ResourceId ) ) )
			{
				targetSlotIndex = RestrictedSlotIndex;
				return true;
			}
		}

		var excluded = HasRestrictedSlot && !SlotAccepts( RestrictedSlotIndex, stack.ResourceId ) ? RestrictedSlotIndex : -1;
		return InventoryStackRules.TryFindQuickMoveTarget( _slots, stack, excluded, out targetSlotIndex );
	}

	public int HostDepositStack( string resourceId, int count )
	{
		if ( !HasHostAuthority || count <= 0 || string.IsNullOrWhiteSpace( resourceId ) )
			return 0;

		EnsureSlotArray();
		var held = new InventoryCursorStack();
		held.Set( ResourceCatalog.NormalizeResourceId( resourceId ), count );
		Apply( AbsorbRespectingRestriction( ref held ) );
		return count - held.Count;
	}

	/// <summary>Host: one full stack of each id, one per slot; with <see cref="InfiniteSupply"/> the grid refills to this after every take.</summary>
	public void HostStockInfiniteSupply( IReadOnlyList<string> resourceIds )
	{
		if ( !HasHostAuthority || resourceIds is null )
			return;

		SlotCount = Math.Max( 1, resourceIds.Count );
		EnsureSlotArray();
		_supplyStock = new InventorySlot[_slots.Length];
		for ( var i = 0; i < resourceIds.Count; i++ )
		{
			var id = ResourceCatalog.NormalizeResourceId( resourceIds[i] );
			_supplyStock[i] = new InventorySlot { ResourceId = id, Count = Math.Max( 1, ResourceCatalog.GetMaxStack( id ) ) };
		}

		Array.Copy( _supplyStock, _slots, _slots.Length );
		ContentsChanged?.Invoke();
		PushContentsToPeers();
	}

	public bool IsEmpty
	{
		get
		{
			EnsureSlotArray();
			for ( var i = 0; i < _slots.Length; i++ )
			{
				if ( !_slots[i].IsEmpty )
					return false;
			}

			return true;
		}
	}

	public static bool TryFindOnHierarchy( GameObject hitObject, out ContainerInventory container )
	{
		container = null;
		if ( hitObject is null || !hitObject.IsValid() )
			return false;

		for ( var current = hitObject; current.IsValid(); current = current.Parent )
		{
			var candidate = current.Components.Get<ContainerInventory>();
			if ( candidate is null || !candidate.Enabled )
				continue;

			if ( candidate.GameObject.Tags.Has( "buildpreview" ) )
				continue;

			var piece = candidate.Components.Get<BuildPiece>();
			if ( piece is not null && (piece.IsPreviewGhost || piece.IsBlueprint) )
				continue;

			container = candidate;
			return true;
		}

		return false;
	}

	bool Apply( bool changed )
	{
		if ( !changed )
			return false;

		if ( InfiniteSupply && _supplyStock.Length == _slots.Length )
			Array.Copy( _supplyStock, _slots, _slots.Length );

		ContentsChanged?.Invoke();
		PushContentsToPeers();

		if ( DestroyWhenEmpty && IsEmpty && GameObject.IsValid() )
			GameObject.Destroy();

		return true;
	}

	/// <summary>World save: a copy of every slot (empty ones included, in order).</summary>
	public InventorySlot[] HostCopySlots()
	{
		EnsureSlotArray();
		// Copied by hand: Array.Clone is not on the s&box whitelist.
		var copy = new InventorySlot[_slots.Length];
		for ( var i = 0; i < _slots.Length; i++ )
			copy[i] = _slots[i];
		return copy;
	}

	/// <summary>World load (<see cref="WorldBaseSave"/>), host: the slots as they were saved; anything past the slot count is dropped.</summary>
	public void HostLoadSlots( IReadOnlyList<InventorySlot> slots )
	{
		if ( !HasHostAuthority || slots is null )
			return;

		EnsureSlotArray();
		for ( var i = 0; i < _slots.Length; i++ )
		{
			var saved = i < slots.Count ? slots[i] : InventorySlot.Empty;
			_slots[i] = saved.IsEmpty
				? InventorySlot.Empty
				: new InventorySlot { ResourceId = ResourceCatalog.NormalizeResourceId( saved.ResourceId ), Count = saved.Count, Wear = saved.Wear, CrafterName = saved.CrafterName, Tier = saved.Tier };
		}

		PushContentsToPeers();
		ContentsChanged?.Invoke();
	}

	/// <summary>
	/// Host: give the container <paramref name="slotCount"/> slots in <paramref name="columns"/> columns (the Skiff's Bigger Hull
	/// upgrades, <see cref="Vehicle"/>). Never drops an item: it keeps at least as many slots as reach the last filled one.
	/// The new size goes to every peer with the contents.
	/// </summary>
	public void HostResize( int slotCount, int columns )
	{
		if ( !HasHostAuthority )
			return;

		EnsureSlotArray();
		var lastFilled = -1;
		for ( var i = 0; i < _slots.Length; i++ )
		{
			if ( !_slots[i].IsEmpty )
				lastFilled = i;
		}

		var count = Math.Max( Math.Max( 1, slotCount ), lastFilled + 1 );
		var cols = Math.Max( 1, columns );
		if ( count == SlotCount && cols == Columns )
			return;

		SlotCount = count;
		Columns = cols;
		EnsureSlotArray();
		PushContentsToPeers();
		ContentsChanged?.Invoke();
	}

	void PushContentsToPeers() => SendContents( bumpVersion: true );

	void SendContents( bool bumpVersion )
	{
		if ( !HasHostAuthority || GameObject.Network is not { Active: true } )
			return;

		EnsureSlotArray();
		var ids = new string[_slots.Length];
		var counts = new int[_slots.Length];
		var wears = new int[_slots.Length];
		var crafters = new string[_slots.Length];
		var tiers = new int[_slots.Length];
		for ( var i = 0; i < _slots.Length; i++ )
		{
			ids[i] = _slots[i].ResourceId ?? string.Empty;
			counts[i] = _slots[i].Count;
			wears[i] = _slots[i].Wear;
			crafters[i] = _slots[i].CrafterName ?? string.Empty;
			tiers[i] = _slots[i].Tier;
		}

		if ( bumpVersion )
			ContentsVersion++;
		RpcBroadcastContents( ids, counts, wears, crafters, tiers, DisplayName ?? string.Empty, TakeOnly, SlotCount, Columns, ContentsVersion );
	}

	void ApplyNetworkedContents( string[] ids, int[] counts, int[] wears, string[] crafters, int[] tiers, string displayName, bool takeOnly, int slotCount, int columns, int version )
	{
		if ( ids is null || counts is null )
			return;

		// An older broadcast that arrives late must not put back items taken since (reliable RPCs keep order, but be safe)
		if ( version < _lastAppliedContentsVersion )
			return;

		SlotCount = Math.Max( 1, slotCount );
		Columns = Math.Max( 1, columns );
		DisplayName = displayName ?? DisplayName;
		TakeOnly = takeOnly;
		EnsureSlotArray();

		var n = Math.Min( _slots.Length, Math.Min( ids.Length, counts.Length ) );
		for ( var i = 0; i < n; i++ )
		{
			var id = ids[i];
			var c = counts[i];
			var w = wears is not null && i < wears.Length ? wears[i] : 0;
			var maker = crafters is not null && i < crafters.Length ? crafters[i] : null;
			var tier = tiers is not null && i < tiers.Length ? tiers[i] : 0;
			_slots[i] = string.IsNullOrWhiteSpace( id ) || c <= 0
				? InventorySlot.Empty
				: new InventorySlot { ResourceId = ResourceCatalog.NormalizeResourceId( id ), Count = c, Wear = w, CrafterName = maker, Tier = tier };
		}

		for ( var i = n; i < _slots.Length; i++ )
			_slots[i] = InventorySlot.Empty;

		_lastAppliedContentsVersion = version;
		_versionAheadSince = -1;
		ContentsChanged?.Invoke();
	}

	void EnsureSlotArray()
	{
		var count = Math.Max( 1, SlotCount );
		if ( _slots.Length == count )
			return;

		var next = new InventorySlot[count];
		if ( _slots.Length > 0 )
			Array.Copy( _slots, next, Math.Min( _slots.Length, next.Length ) );
		_slots = next;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcBroadcastContents( string[] ids, int[] counts, int[] wears, string[] crafters, int[] tiers, string displayName, bool takeOnly, int slotCount, int columns, int version )
	{
		if ( Networking.IsHost )
			return;

		ApplyNetworkedContents( ids, counts, wears, crafters, tiers, displayName, takeOnly, slotCount, columns, version );
	}

	[Rpc.Host]
	void RpcHostRequestContentsSync()
	{
		if ( !Networking.IsHost )
			return;

		// Only the asker gets the contents, at the current version (2026-12-24 network pass): every client's OnStart asked,
		// and each answer was a full broadcast to all players plus a version bump, so K chests x 8 players on a join.
		var caller = Rpc.Caller;
		if ( caller is null )
		{
			PushContentsToPeers();
			return;
		}

		using ( Rpc.FilterInclude( caller ) )
			SendContents( bumpVersion: false );
	}

	// ── Client intent: slots acted on with the calling player's host cursor (PlayerInventory.HostCursor.cs) ──

	/// <summary>
	/// Host, inside an RPC: the pawn inventory of the client that sent it (its cursor is the item in transit), or null when that
	/// pawn is not within reach of this container. A client could otherwise move items in and out of any chest or loot bag on
	/// the map (Mark 2026-12-14: "Yes please change that range"); a refused request re-sends the contents so the client's
	/// screen drops whatever it showed moving.
	/// </summary>
	PlayerInventory ResolveCallerCursor()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return null;

		var cursor = PlayerInventory.FindForConnection( Scene, Rpc.Caller );
		if ( cursor is null || !cursor.IsValid() )
			return null;

		if ( GameObject.Network is { Active: true } && !IsWithinHostReach( cursor.GameObject ) )
		{
			PushContentsToPeers();
			return null;
		}

		return cursor;
	}

	/// <summary>Slack over the pawn's keep-open range for the host's check (latency: the client closes its own view at that range).</summary>
	const float HostReachSlackMeters = 1.5f;

	/// <summary>
	/// Host: is this pawn close enough to act on the container? The same reach that keeps the container open on the pawn
	/// (<see cref="PlayerInventoryInteraction.ContainerKeepOpenMeters"/>, 4 m) plus <see cref="HostReachSlackMeters"/>,
	/// measured from the nearest point of the container's bounds (a vehicle's: its storage box).
	/// </summary>
	public bool IsWithinHostReach( GameObject pawn )
	{
		if ( pawn is null || !pawn.IsValid() )
			return false;

		var anchor = GameObject;
		var vehicleBox = Vehicle.FindOnHierarchy( GameObject )?.StorageBox;
		if ( vehicleBox is { IsValid: true } )
			anchor = vehicleBox;

		var keepOpen = pawn.Components.Get<PlayerInventoryInteraction>( FindMode.EverythingInSelfAndDescendants )?.ContainerKeepOpenMeters ?? 4f;
		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 1f, keepOpen ) + HostReachSlackMeters );
		var closest = anchor.GetBounds().ClosestPoint( pawn.WorldPosition );
		return Vector3.DistanceBetween( closest, pawn.WorldPosition ) <= reach;
	}

	public void HostCursorPickupAll( PlayerInventory cursor, int slotIndex )
	{
		cursor.HostCursorMakeRoomFor( GetSlot( slotIndex ).ResourceId );
		if ( TryPickupAll( slotIndex, out var picked ) )
			cursor.HostCursorCredit( picked );
		else
			PushContentsToPeers();
	}

	public void HostCursorTakeOne( PlayerInventory cursor, int slotIndex )
	{
		cursor.HostCursorMakeRoomFor( GetSlot( slotIndex ).ResourceId );
		if ( TryTakeOne( slotIndex, out var taken ) )
			cursor.HostCursorCredit( taken );
		else
			PushContentsToPeers();
	}

	public void HostCursorTakeHalf( PlayerInventory cursor, int slotIndex )
	{
		cursor.HostCursorMakeRoomFor( GetSlot( slotIndex ).ResourceId );
		if ( TryTakeHalf( slotIndex, out var taken ) )
			cursor.HostCursorCredit( taken );
		else
			PushContentsToPeers();
	}

	public void HostCursorPlaceHeld( PlayerInventory cursor, int slotIndex )
	{
		if ( !TryPlaceHeld( slotIndex, ref cursor.HostCursor ) )
			PushContentsToPeers();
	}

	public void HostCursorFinishDragDrop( PlayerInventory cursor, int sourceSlotIndex, int targetSlotIndex )
	{
		if ( !TryFinishDragDrop( sourceSlotIndex, targetSlotIndex, ref cursor.HostCursor ) )
			PushContentsToPeers();
	}

	public void HostCursorDropOne( PlayerInventory cursor, int slotIndex )
	{
		if ( TryDropOne( slotIndex, cursor.HostCursor, out var placed ) && placed > 0 )
			cursor.HostCursorSpend( placed );
		else
			PushContentsToPeers();
	}

	public void HostCursorPlaceHalf( PlayerInventory cursor, int slotIndex )
	{
		if ( !TryPlaceHalf( slotIndex, ref cursor.HostCursor ) )
			PushContentsToPeers();
	}

	[Rpc.Host]
	void RpcHostPickupAll( int slotIndex )
	{
		if ( ResolveCallerCursor() is { } cursor )
			HostCursorPickupAll( cursor, slotIndex );
	}

	[Rpc.Host]
	void RpcHostPlaceHeld( int slotIndex )
	{
		if ( ResolveCallerCursor() is { } cursor )
			HostCursorPlaceHeld( cursor, slotIndex );
	}

	[Rpc.Host]
	void RpcHostFinishDragDrop( int sourceSlotIndex, int targetSlotIndex )
	{
		if ( ResolveCallerCursor() is { } cursor )
			HostCursorFinishDragDrop( cursor, sourceSlotIndex, targetSlotIndex );
	}

	[Rpc.Host]
	void RpcHostTakeOne( int slotIndex )
	{
		if ( ResolveCallerCursor() is { } cursor )
			HostCursorTakeOne( cursor, slotIndex );
	}

	[Rpc.Host]
	void RpcHostDropOne( int slotIndex )
	{
		if ( ResolveCallerCursor() is { } cursor )
			HostCursorDropOne( cursor, slotIndex );
	}

	[Rpc.Host]
	void RpcHostTakeHalf( int slotIndex )
	{
		if ( ResolveCallerCursor() is { } cursor )
			HostCursorTakeHalf( cursor, slotIndex );
	}

	[Rpc.Host]
	void RpcHostPlaceHalf( int slotIndex )
	{
		if ( ResolveCallerCursor() is { } cursor )
			HostCursorPlaceHalf( cursor, slotIndex );
	}
}
