using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Placeable furnace (Mark 2026-12-23: "Not a standby station, more like the drying rack, tells you how many in use, 3/20,
/// etc and you press E to insert ore and it just takes any and all ore right out of your inventory, it should prioritize
/// top left slots and go to the right, like reading a book"). No menu. E first collects every finished ingot that fits,
/// then pulls every ore (any item with a row in <c>Assets/data/furnace.json</c>) out of the bag in reading order (top-left
/// slot first, left to right, row by row) and then the hotbar (slot 1 to 0, then the second bank) until the furnace holds
/// <see cref="FurnaceCatalog.Capacity"/> ore (20). It smelts on its own: <see cref="FurnaceSmelt.InputAmount"/> ore (2 iron
/// ore) becomes one ingot every <see cref="FurnaceSmelt.Seconds"/> real seconds of play (10 s, a placeholder), oldest ore
/// first, and stops while <see cref="FurnaceCatalog.OutputCapacity"/> ingots wait. Host-authoritative like the
/// drying rack (<see cref="CraftingSlotStation"/>): the owner sends intent through <c>PlayerInventoryInteraction</c>, the host checks range once
/// and runs <see cref="HostUse"/>; contents live on the host and the synced counts drive every peer's prompt. Saved with
/// the base (<see cref="IWorldSaveState"/>, keys <c>furnace.*</c>). No fuel for now (a fuel item, like the campfire's wood,
/// is a possible later addition).
/// </summary>
[Title( "Furnace" )]
public sealed class Furnace : Component, IWorldSaveState
{
	public const string StationId = "furnace";

	/// <summary>The player must stand within this distance to load or collect (host re-checks with one metre of slack).</summary>
	[Property, Group( "Furnace" ), Title( "Use range (m)" ), Range( 1f, 10f )]
	public float UseRangeMeters { get; set; } = 4f;

	/// <summary>Ore units inside (all kinds), the "3" of "Ore 3/20".</summary>
	[Sync( SyncFlags.FromHost )] public int OreCount { get; private set; }

	/// <summary>Ore units the furnace holds (data), the "20" of "Ore 3/20".</summary>
	[Sync( SyncFlags.FromHost )] public int OreCapacity { get; private set; } = FurnaceCatalog.DefaultCapacity;

	/// <summary>Finished ingots waiting to be collected.</summary>
	[Sync( SyncFlags.FromHost )] public int ReadyCount { get; private set; }

	/// <summary>Whole seconds until the ingot in progress is done; 0 = not smelting.</summary>
	[Sync( SyncFlags.FromHost )] public int SmeltSecondsLeft { get; private set; }

	/// <summary>Why ore inside is not smelting: 0 smelting or empty, 1 too little of any one ore for an ingot, 2 the ingots are full.</summary>
	[Sync( SyncFlags.FromHost )] public int StallReason { get; private set; }

	/// <summary>Light child shown while smelting (local only, every peer builds its own).</summary>
	[Property, Group( "Furnace" ), Title( "Glow colour" )]
	public Color GlowColor { get; set; } = new Color( 1f, 0.55f, 0.2f );

	[Property, Group( "Furnace" ), Title( "Glow radius (m)" ), Range( 0.5f, 10f )]
	public float GlowRadiusMeters { get; set; } = 3.5f;

	/// <summary>Light offset in furnace-local metres: the firebox mouth on the model's -X face (items_stations.py furnace).</summary>
	[Property, Group( "Furnace" ), Title( "Glow offset (m)" )]
	public Vector3 GlowOffsetMeters { get; set; } = new Vector3( -0.7f, 0f, -0.35f );

	sealed class Stack
	{
		public string Id;
		public int Count;
	}

	/// <summary>Host: ore inside, oldest first (one entry per kind, kept in the order the kinds first went in).</summary>
	readonly List<Stack> _ore = new();

	/// <summary>Host: finished outputs waiting, in the order they were made.</summary>
	readonly List<Stack> _output = new();

	/// <summary>Host: seconds smelted toward the next ingot, and the ore they are for (progress is dropped if that changes).</summary>
	double _progressSeconds;
	string _progressInput;

	GameObject _glowObject;

	public bool HasHostAuthority => GameObject.Network is not { Active: true } || Networking.IsHost;

	public bool IsSmelting => SmeltSecondsLeft > 0;

	/// <summary>Prompt line for the HUD, from the synced counts, in the drying rack's style.</summary>
	public string PromptText
	{
		get
		{
			var cap = Math.Max( 1, OreCapacity );
			var ore = $"Ore {OreCount}/{cap}";
			var state = IsSmelting ? $", smelting {SmeltSecondsLeft}s"
				: StallReason == 2 ? ", ingots full"
				: StallReason == 1 ? ", needs more ore"
				: "";
			if ( ReadyCount > 0 )
				return $"Collect from Furnace ({ReadyCount} ready, {ore}{state})";
			if ( OreCount >= cap )
				return $"Furnace ({ore}{state})";
			return $"Load Furnace ({ore}{state})";
		}
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( HasHostAuthority )
		{
			OreCapacity = FurnaceCatalog.Capacity;
			RefreshSynced();
		}

		if ( Application.IsHeadless )
			return;

		_glowObject = new GameObject( false, "furnace_glow" );
		_glowObject.NetworkMode = NetworkMode.Never;
		_glowObject.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_glowObject.Parent = GameObject;
		_glowObject.LocalPosition = new Vector3(
			TerrainWorldUnits.MetersToEngine( GlowOffsetMeters.x ),
			TerrainWorldUnits.MetersToEngine( GlowOffsetMeters.y ),
			TerrainWorldUnits.MetersToEngine( GlowOffsetMeters.z ) );
		_glowObject.LocalRotation = Rotation.Identity;
		var light = _glowObject.Components.Create<PointLight>();
		light.LightColor = GlowColor;
		light.Radius = TerrainWorldUnits.MetersToEngine( GlowRadiusMeters );
		light.Shadows = false;
		_glowObject.Components.Create<FireLightFlicker>();
	}

	protected override void OnDestroy()
	{
		if ( _glowObject is not null && _glowObject.IsValid() )
			_glowObject.Destroy();
		_glowObject = null;
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		if ( _glowObject is null || !_glowObject.IsValid() )
			return;

		var lit = IsSmelting && IsBuilt;
		if ( _glowObject.Enabled != lit )
			_glowObject.Enabled = lit;
	}

	protected override void OnFixedUpdate()
	{
		if ( !HasHostAuthority || !IsBuilt )
			return;

		var smelt = CurrentSmelt( out var stack );
		if ( smelt is null || TotalOutput() + smelt.OutputAmount > Math.Max( 1, FurnaceCatalog.OutputCapacity ) )
		{
			// nothing to smelt, or the ingots are full: hold progress only while the same ore waits
			if ( smelt is null )
			{
				_progressSeconds = 0;
				_progressInput = null;
			}
			RefreshSynced();
			return;
		}

		if ( !string.Equals( _progressInput, smelt.Input, StringComparison.OrdinalIgnoreCase ) )
		{
			_progressInput = smelt.Input;
			_progressSeconds = 0;
		}

		_progressSeconds += Time.Delta;
		if ( _progressSeconds >= smelt.Seconds )
		{
			_progressSeconds = 0;
			stack.Count -= smelt.InputAmount;
			if ( stack.Count <= 0 )
				_ore.Remove( stack );
			AddTo( _output, smelt.Output, smelt.OutputAmount );
		}

		RefreshSynced();
	}

	/// <summary>The oldest ore kind with enough inside for one output, and its smelt row; null when none has.</summary>
	FurnaceSmelt CurrentSmelt( out Stack stack )
	{
		stack = null;
		for ( var i = 0; i < _ore.Count; i++ )
		{
			var candidate = _ore[i];
			if ( !FurnaceCatalog.TryGetSmelt( candidate.Id, out var smelt ) || candidate.Count < smelt.InputAmount )
				continue;

			stack = candidate;
			return smelt;
		}

		return null;
	}

	/// <summary>
	/// Host: collect every finished output that fits into <paramref name="inventory"/> (what does not fit stays in the
	/// furnace), then load ore from the bag in reading order and then the hotbar, up to the free capacity. True when anything moved.
	/// </summary>
	public bool HostUse( PlayerInventory inventory )
	{
		if ( !HasHostAuthority || inventory is null || !inventory.IsValid() )
			return false;

		FurnaceCatalog.EnsureLoaded();
		OreCapacity = FurnaceCatalog.Capacity;
		var moved = false;

		for ( var i = _output.Count - 1; i >= 0; i-- )
		{
			var output = _output[i];
			var fit = Math.Min( output.Count, inventory.PeekAcceptAmount( output.Id, output.Count ) );
			if ( fit <= 0 || !inventory.HostTryAddResource( output.Id, fit ) )
				continue;

			output.Count -= fit;
			if ( output.Count <= 0 )
				_output.RemoveAt( i );
			moved = true;
		}

		var free = OreCapacity - TotalOre();
		if ( free > 0 )
		{
			// Bag first, top-left to bottom-right ("like reading a book").
			var taken = new List<(string ResourceId, int Count)>();
			free -= inventory.HostTakeInReadingOrder( id => FurnaceCatalog.TryGetSmelt( id, out _ ), free, taken );
			foreach ( var (id, count) in taken )
				AddTo( _ore, ResourceCatalog.BaseId( id ), count );
			moved |= taken.Count > 0;

			// Then the hotbar, slot by slot (TryConsumeResource takes from the first matching slots, the same order).
			var hotbar = inventory.Components.Get<PlayerHotbar>();
			for ( var i = 0; hotbar is not null && free > 0 && i < PlayerHotbar.SlotCount; i++ )
			{
				var slot = hotbar.GetSlot( i );
				if ( slot.IsEmpty || slot.Count <= 0 || !FurnaceCatalog.TryGetSmelt( slot.ResourceId, out _ ) )
					continue;

				var want = Math.Min( free, slot.Count );
				var got = want - hotbar.TryConsumeResource( slot.ResourceId, want );
				if ( got <= 0 )
					continue;

				AddTo( _ore, ResourceCatalog.BaseId( slot.ResourceId ), got );
				free -= got;
				moved = true;
			}
		}

		if ( moved )
			RefreshSynced();

		return moved;
	}

	/// <summary>Host: empty the furnace, then put <paramref name="ore"/> of the first smelt's ore in (the <c>furnace_fill</c> hack).</summary>
	public void HostDevFill( int ore )
	{
		if ( !HasHostAuthority )
			return;

		_ore.Clear();
		_output.Clear();
		_progressSeconds = 0;
		_progressInput = null;
		var smelts = FurnaceCatalog.Smelts;
		if ( smelts.Count > 0 && ore > 0 )
			AddTo( _ore, smelts[0].Input, Math.Min( ore, FurnaceCatalog.Capacity ) );
		RefreshSynced();
	}

	static void AddTo( List<Stack> list, string id, int count )
	{
		if ( string.IsNullOrWhiteSpace( id ) || count <= 0 )
			return;

		for ( var i = 0; i < list.Count; i++ )
		{
			if ( !string.Equals( list[i].Id, id, StringComparison.OrdinalIgnoreCase ) )
				continue;
			list[i].Count += count;
			return;
		}

		list.Add( new Stack { Id = id, Count = count } );
	}

	int TotalOre()
	{
		var total = 0;
		for ( var i = 0; i < _ore.Count; i++ )
			total += Math.Max( 0, _ore[i].Count );
		return total;
	}

	int TotalOutput()
	{
		var total = 0;
		for ( var i = 0; i < _output.Count; i++ )
			total += Math.Max( 0, _output[i].Count );
		return total;
	}

	/// <summary>Host: push the counts the prompt reads (assigning an unchanged [Sync] value sends nothing new).</summary>
	void RefreshSynced()
	{
		var ore = TotalOre();
		var ready = TotalOutput();
		var smelt = CurrentSmelt( out _ );
		var full = smelt is not null && ready + smelt.OutputAmount > Math.Max( 1, FurnaceCatalog.OutputCapacity );
		var secondsLeft = smelt is null || full ? 0 : Math.Max( 1, (int)Math.Ceiling( smelt.Seconds - _progressSeconds ) );
		var stall = smelt is null ? ( ore > 0 ? 1 : 0 ) : full ? 2 : 0;

		if ( OreCount != ore )
			OreCount = ore;
		if ( ReadyCount != ready )
			ReadyCount = ready;
		if ( SmeltSecondsLeft != secondsLeft )
			SmeltSecondsLeft = secondsLeft;
		if ( StallReason != stall )
			StallReason = stall;
	}

	/// <summary>
	/// World save (<see cref="WorldBaseSave"/>): the ore and the finished ingots inside (kind + count each) and the seconds
	/// smelted toward the next ingot, so a reload carries on where it stopped.
	/// </summary>
	public void HostWriteSave( Dictionary<string, string> state )
	{
		WriteStacks( state, "furnace.ore", _ore );
		WriteStacks( state, "furnace.out", _output );
		if ( !string.IsNullOrEmpty( _progressInput ) && _progressSeconds > 0 )
		{
			state["furnace.progress"] = SaveState.Of( _progressSeconds );
			state["furnace.progressInput"] = _progressInput;
		}
	}

	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( !HasHostAuthority )
			return;

		ReadStacks( state, "furnace.ore", _ore );
		ReadStacks( state, "furnace.out", _output );
		_progressSeconds = Math.Max( 0.0, SaveState.GetDouble( state, "furnace.progress", 0.0 ) );
		_progressInput = SaveState.GetString( state, "furnace.progressInput", null );
		RefreshSynced();
	}

	static void WriteStacks( Dictionary<string, string> state, string prefix, List<Stack> stacks )
	{
		var n = 0;
		for ( var i = 0; i < stacks.Count; i++ )
		{
			if ( string.IsNullOrEmpty( stacks[i].Id ) || stacks[i].Count <= 0 )
				continue;
			state[$"{prefix}.{n}.id"] = stacks[i].Id;
			state[$"{prefix}.{n}.count"] = SaveState.Of( stacks[i].Count );
			n++;
		}

		if ( n > 0 )
			state[$"{prefix}.n"] = SaveState.Of( n );
	}

	static void ReadStacks( IReadOnlyDictionary<string, string> state, string prefix, List<Stack> stacks )
	{
		stacks.Clear();
		var n = Math.Clamp( SaveState.GetInt( state, $"{prefix}.n", 0 ), 0, 256 );
		for ( var i = 0; i < n; i++ )
		{
			var id = SaveState.GetString( state, $"{prefix}.{i}.id", null );
			var count = SaveState.GetInt( state, $"{prefix}.{i}.count", 0 );
			AddTo( stacks, id, count );
		}
	}

	/// <summary>Is <paramref name="player"/> within use range (plus <paramref name="slackMeters"/>) of this furnace?</summary>
	public bool IsWithinUseRange( GameObject player, float slackMeters = 1f )
	{
		if ( player is null || !player.IsValid() )
			return false;

		var range = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, UseRangeMeters ) + Math.Max( 0f, slackMeters ) );
		return (GameObject.WorldPosition - player.WorldPosition).LengthSquared <= range * range;
	}

	public static bool TryFindOnHierarchy( GameObject hitObject, out Furnace furnace )
	{
		furnace = null;
		if ( hitObject is null || !hitObject.IsValid() )
			return false;

		for ( var current = hitObject; current.IsValid(); current = current.Parent )
		{
			var candidate = current.Components.Get<Furnace>();
			if ( candidate is null || !candidate.Enabled || !candidate.IsBuilt )
				continue;

			furnace = candidate;
			return true;
		}

		return false;
	}

	/// <summary>Not a preview ghost or blueprint.</summary>
	public bool IsBuilt
	{
		get
		{
			if ( GameObject.Tags.Has( "buildpreview" ) )
				return false;

			var piece = Components.Get<BuildPiece>();
			return piece is null || ( !piece.IsPreviewGhost && !piece.IsBlueprint );
		}
	}
}
