using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Physical crafting station (Mark 2026-12-17: "I want some visual feedback for when we use the roasting spit or the leather
/// drying rack, by default those models should be empty but when we look at the area where meat/leather goes we should be
/// prompted to add items to it if theyre in our inventory. If not just a grey popup that says "No items available". This
/// will be our physical crafting system, like objects must go into places and be on things etc. WE'll eventually use this
/// for almost all cooking recipes etc."). The station's row in <c>Assets/data/crafting_slot_stations.json</c>
/// (<see cref="StationId"/>) lists its slots, places on the model where one item goes (the rack's hang points, the spit's
/// pole), and what each input turns into after how many game-clock hours. Looking at a slot's box
/// (<see cref="TryPickSlot"/>) prompts "Add &lt;item&gt;" when the player carries a valid input, else the grey
/// "No items available"; E puts one item there (<see cref="HostAddToSlot"/>), and it shows on the model at that spot, the
/// input while it processes and the output once ready (<c>CraftingSlotStation.Visuals.cs</c>); E on a filled slot takes it
/// (the output, or the input back before it is done). The models carry nothing baked on.
/// Host-authoritative like the furnace: the owner sends intent through <c>PlayerInventoryInteraction</c>, the host checks
/// range once; slot contents live on the host and <see cref="SlotsState"/> carries them to every peer. Saved with the base
/// (<see cref="IWorldSaveState"/>, keys <c>craftslot.*</c>; the drying rack's old <c>rack.*</c> keys still load).
/// Hours come from <see cref="EnvironmentDayNightCycle.TryGetGameHours"/>; a scene without a cycle counts
/// <see cref="FallbackSecondsPerHour"/> real seconds per hour.
/// </summary>
[Title( "Crafting Slot Station" )]
public sealed partial class CraftingSlotStation : Component, IWorldSaveState
{
	public const string DryingRackId = "drying_rack";
	public const string RoastingSpitId = "roasting_spit";
	public const float FallbackSecondsPerHour = 60f;

	/// <summary>Row id in <c>crafting_slot_stations.json</c> ("drying_rack", "roasting_spit").</summary>
	[Property, Group( "Crafting Slots" ), Title( "Station id" )]
	public string StationId { get; set; } = DryingRackId;

	/// <summary>The player must stand within this distance to add or take (host re-checks with one metre of slack).</summary>
	[Property, Group( "Crafting Slots" ), Title( "Use range (m)" ), Range( 1f, 10f )]
	public float UseRangeMeters { get; set; } = 4f;

	/// <summary>Slots holding an item that is still processing.</summary>
	[Sync( SyncFlags.FromHost )] public int ProcessingCount { get; private set; }

	/// <summary>Slots holding a finished output waiting to be collected.</summary>
	[Sync( SyncFlags.FromHost )] public int ReadyCount { get; private set; }

	/// <summary>
	/// Every slot for every peer, joined by ';': empty, or the input id followed by '!' once ready, '#' while it waits for a
	/// lit fire, or '~' and its progress in percent (steps of 5) while it processes.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string SlotsState { get; private set; } = "";

	string[] _inputs = Array.Empty<string>();
	double[] _doneHours = Array.Empty<double>();
	bool[] _ready = Array.Empty<bool>();
	bool _stalled;
	double _lastClockHours = double.NaN;
	double _nextCheckAt;
	bool _warnedMissing;

	public bool HasHostAuthority => GameObject.Network is not { Active: true } || Networking.IsHost;

	/// <summary>This station's data row, or null when <see cref="StationId"/> has none.</summary>
	public CraftingSlotStationDefinition Definition
	{
		get
		{
			if ( CraftingSlotStationCatalog.TryGet( StationId, out var definition ) )
				return definition;

			if ( !_warnedMissing )
			{
				_warnedMissing = true;
				Log.Warning( $"[CraftingSlotStation] {GameObject.Name}: no row \"{StationId}\" in crafting_slot_stations.json." );
			}

			return null;
		}
	}

	public int SlotCount => Definition?.Slots.Count ?? 0;

	public string DisplayName => Definition?.DisplayName ?? StationId;

	public bool IsEmpty => ProcessingCount == 0 && ReadyCount == 0;

	/// <summary>HUD line for the station itself (the look is on the frame, not on a slot), from the synced counts.</summary>
	public string FramePromptText
	{
		get
		{
			if ( ReadyCount > 0 )
				return $"Collect from {DisplayName} ({ReadyCount} ready)";
			var word = Definition?.ProcessingWord ?? "processing";
			if ( ProcessingCount > 0 )
				return $"{DisplayName} ({ProcessingCount}/{SlotCount} {word})";
			return DisplayName;
		}
	}

	/// <summary>The frame prompt has an E (collect every finished item) only when something is ready.</summary>
	public bool FramePromptIsInfoOnly => ReadyCount <= 0;

	protected override void OnStart()
	{
		EnsureSlotArrays();
		if ( HasHostAuthority )
			RefreshState();
	}

	protected override void OnFixedUpdate()
	{
		if ( !HasHostAuthority || !IsBuilt || Time.NowDouble < _nextCheckAt )
			return;

		_nextCheckAt = Time.NowDouble + 0.5;
		var definition = Definition;
		if ( definition is null )
			return;

		EnsureSlotArrays();
		var now = NowHours();
		var delta = double.IsNaN( _lastClockHours ) ? 0.0 : Math.Max( 0.0, now - _lastClockHours );
		_lastClockHours = now;

		var stalled = !IsHeatSatisfied( definition );
		_stalled = stalled;

		for ( var i = 0; i < _inputs.Length; i++ )
		{
			if ( string.IsNullOrEmpty( _inputs[i] ) || _ready[i] )
				continue;

			if ( !definition.TryGetProcess( _inputs[i], out var process ) )
				continue;

			if ( !stalled )
				_doneHours[i] += delta;
			if ( _doneHours[i] >= process.Hours )
				_ready[i] = true;
		}

		RefreshState();
	}

	/// <summary>Does the station's heat rule hold (no rule, or a lit / fuelled campfire within reach)?</summary>
	bool IsHeatSatisfied( CraftingSlotStationDefinition definition )
	{
		if ( definition.NeedsLitCampfireMeters <= 0f )
			return true;

		var range = TerrainWorldUnits.MetersToEngine( definition.NeedsLitCampfireMeters );
		var fires = Campfire.All;
		for ( var i = 0; i < fires.Count; i++ )
		{
			var fire = fires[i];
			if ( fire is null || !fire.IsValid() || !fire.Enabled || !fire.GameObject.IsValid() )
				continue;

			// the campfire menu's rule: cooking while the fire has fuel (auto-lit) or still shows lit
			if ( !fire.IsLit && fire.FuelUnits <= 0 )
				continue;

			if ( (fire.GameObject.WorldPosition - GameObject.WorldPosition).LengthSquared <= range * range )
				return true;
		}

		return false;
	}

	/// <summary>
	/// Host: put one <paramref name="itemId"/> from <paramref name="inventory"/> into the empty <paramref name="slot"/>
	/// (null id: the first valid input in the bag's reading order, then the hotbar). False when the slot is taken, the
	/// item is not an input here or the player has none.
	/// </summary>
	public bool HostAddToSlot( int slot, string itemId, PlayerInventory inventory )
	{
		if ( !HasHostAuthority || inventory is null || !inventory.IsValid() || !IsBuilt )
			return false;

		var definition = Definition;
		EnsureSlotArrays();
		if ( definition is null || slot < 0 || slot >= _inputs.Length || !string.IsNullOrEmpty( _inputs[slot] ) )
			return false;

		if ( string.IsNullOrWhiteSpace( itemId ) )
			itemId = FirstCarriedInput( inventory, definition );

		if ( !definition.TryGetProcess( itemId, out var process ) || inventory.CountResource( process.Input ) <= 0 )
			return false;

		var one = new List<CraftingIngredient> { new() { ResourceId = process.Input, Amount = 1 } };
		if ( !inventory.HostTryConsumeResources( one ) )
			return false;

		_inputs[slot] = process.Input;
		_doneHours[slot] = 0;
		_ready[slot] = false;
		RefreshState();
		return true;
	}

	/// <summary>
	/// Host: hand the item in <paramref name="slot"/> to <paramref name="inventory"/>: the output when it is ready, otherwise
	/// the input back (taken off before it was done). False when the slot is empty or the item does not fit.
	/// </summary>
	public bool HostTakeSlot( int slot, PlayerInventory inventory )
	{
		if ( !HasHostAuthority || inventory is null || !inventory.IsValid() )
			return false;

		EnsureSlotArrays();
		if ( slot < 0 || slot >= _inputs.Length || string.IsNullOrEmpty( _inputs[slot] ) )
			return false;

		var definition = Definition;
		if ( _ready[slot] && definition is not null && definition.TryGetProcess( _inputs[slot], out var process ) )
		{
			// HostTryAddResource keeps a partial add and drops the rest: a 2-leather hide with room for 1 lost the other.
			if ( !inventory.CanAcceptResource( process.Output, process.OutputAmount )
			     || !inventory.HostTryAddResource( process.Output, process.OutputAmount ) )
				return false;
		}
		else if ( !inventory.CanAcceptResource( _inputs[slot], 1 ) || !inventory.HostTryAddResource( _inputs[slot], 1 ) )
		{
			return false;
		}

		ClearSlot( slot );
		RefreshState();
		return true;
	}

	/// <summary>Host: collect every finished output that fits (the E on the frame). True when anything moved.</summary>
	public bool HostCollectReady( PlayerInventory inventory )
	{
		if ( !HasHostAuthority || inventory is null || !inventory.IsValid() )
			return false;

		EnsureSlotArrays();
		var moved = false;
		for ( var i = 0; i < _inputs.Length; i++ )
		{
			if ( !string.IsNullOrEmpty( _inputs[i] ) && _ready[i] && HostTakeSlot( i, inventory ) )
				moved = true;
		}

		return moved;
	}

	/// <summary>Dev (<c>station_finish</c>): every item in progress is done now.</summary>
	public int HostDevFinishAll()
	{
		if ( !HasHostAuthority )
			return 0;

		EnsureSlotArrays();
		var finished = 0;
		for ( var i = 0; i < _inputs.Length; i++ )
		{
			if ( string.IsNullOrEmpty( _inputs[i] ) || _ready[i] )
				continue;
			_ready[i] = true;
			finished++;
		}

		RefreshState();
		return finished;
	}

	/// <summary>The first item in <paramref name="inventory"/> this station takes: bag in reading order (top-left first), then the hotbar.</summary>
	public static string FirstCarriedInput( PlayerInventory inventory, CraftingSlotStationDefinition definition )
	{
		var carried = CarriedInputs( inventory, definition, 1 );
		return carried.Count > 0 ? carried[0] : null;
	}

	/// <summary>
	/// Every distinct input <paramref name="inventory"/> carries for this station, in the bag's reading order (top-left
	/// first, the furnace's rule) and then the hotbar, at most <paramref name="max"/>. Works on the owner (prompt) and the host.
	/// </summary>
	public static List<string> CarriedInputs( PlayerInventory inventory, CraftingSlotStationDefinition definition, int max = 8 )
	{
		var found = new List<string>();
		if ( inventory is null || !inventory.IsValid() || definition is null )
			return found;

		var bag = inventory.Slots;
		for ( var i = 0; i < bag.Length && found.Count < max; i++ )
			AddIfInput( bag[i], definition, found );

		var hotbar = inventory.GameObject.Components.Get<PlayerHotbar>();
		if ( hotbar is not null && hotbar.IsValid() )
		{
			var bar = hotbar.Slots;
			for ( var i = 0; i < bar.Length && found.Count < max; i++ )
				AddIfInput( bar[i], definition, found );
		}

		return found;
	}

	static void AddIfInput( in InventorySlot slot, CraftingSlotStationDefinition definition, List<string> found )
	{
		if ( slot.IsEmpty || !definition.TryGetProcess( slot.ResourceId, out var process ) )
			return;

		for ( var i = 0; i < found.Count; i++ )
		{
			if ( string.Equals( found[i], process.Input, StringComparison.OrdinalIgnoreCase ) )
				return;
		}

		found.Add( process.Input );
	}

	/// <summary>
	/// World save (<see cref="WorldBaseSave"/>): each slot's input, the hours it has processed and whether it is done.
	/// Progress counts on the saved game clock, so it carries on where it stopped.
	/// </summary>
	public void HostWriteSave( Dictionary<string, string> state )
	{
		EnsureSlotArrays();
		for ( var i = 0; i < _inputs.Length; i++ )
		{
			if ( string.IsNullOrEmpty( _inputs[i] ) )
				continue;
			state[$"craftslot.{i}.input"] = _inputs[i];
			state[$"craftslot.{i}.done"] = SaveState.Of( _doneHours[i] );
			state[$"craftslot.{i}.ready"] = SaveState.Of( _ready[i] );
		}
	}

	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( !HasHostAuthority )
			return;

		EnsureSlotArrays();
		var definition = Definition;
		var now = NowHours();
		for ( var i = 0; i < _inputs.Length; i++ )
		{
			var input = SaveState.GetString( state, $"craftslot.{i}.input", null );
			if ( !string.IsNullOrEmpty( input ) )
			{
				_inputs[i] = input;
				_doneHours[i] = SaveState.GetDouble( state, $"craftslot.{i}.done", 0.0 );
				_ready[i] = SaveState.GetBool( state, $"craftslot.{i}.ready", false );
				continue;
			}

			// a drying rack saved before 2026-12-23 kept the game hour each slot would be ready at
			input = SaveState.GetString( state, $"rack.{i}.input", null );
			if ( string.IsNullOrEmpty( input ) )
			{
				ClearSlot( i );
				continue;
			}

			_inputs[i] = input;
			_ready[i] = SaveState.GetBool( state, $"rack.{i}.ready", false );
			var readyAt = SaveState.GetDouble( state, $"rack.{i}.readyAt", now );
			var hours = definition is not null && definition.TryGetProcess( input, out var process ) ? process.Hours : 0f;
			_doneHours[i] = Math.Max( 0.0, hours - (readyAt - now) );
		}

		_lastClockHours = double.NaN;
		RefreshState();
	}

	void EnsureSlotArrays()
	{
		var count = SlotCount;
		if ( _inputs.Length == count )
			return;

		Array.Resize( ref _inputs, count );
		Array.Resize( ref _doneHours, count );
		Array.Resize( ref _ready, count );
	}

	void ClearSlot( int i )
	{
		_inputs[i] = null;
		_doneHours[i] = 0;
		_ready[i] = false;
	}

	void RefreshState()
	{
		var definition = Definition;
		var processing = 0;
		var ready = 0;
		var parts = new string[_inputs.Length];
		for ( var i = 0; i < _inputs.Length; i++ )
		{
			var input = _inputs[i];
			if ( string.IsNullOrEmpty( input ) )
			{
				parts[i] = "";
				continue;
			}

			if ( _ready[i] )
			{
				ready++;
				parts[i] = input + "!";
				continue;
			}

			processing++;
			if ( _stalled )
			{
				parts[i] = input + "#";
				continue;
			}

			var hours = definition is not null && definition.TryGetProcess( input, out var process ) ? process.Hours : 1f;
			var percent = (int)Math.Clamp( _doneHours[i] / Math.Max( 0.01, hours ) * 100.0, 0.0, 99.0 );
			parts[i] = $"{input}~{percent / 5 * 5}";
		}

		var slots = string.Join( ";", parts );
		if ( ProcessingCount != processing )
			ProcessingCount = processing;
		if ( ReadyCount != ready )
			ReadyCount = ready;
		if ( SlotsState != slots )
			SlotsState = slots;
	}

	/// <summary>Game-clock hours; without a day cycle in the scene, real time at <see cref="FallbackSecondsPerHour"/>.</summary>
	public static double NowHours() =>
		EnvironmentDayNightCycle.TryGetGameHours( out var hours ) ? hours : Time.NowDouble / FallbackSecondsPerHour;

	/// <summary>Is <paramref name="player"/> within use range (plus <paramref name="slackMeters"/>) of this station?</summary>
	public bool IsWithinUseRange( GameObject player, float slackMeters = 1f )
	{
		if ( player is null || !player.IsValid() )
			return false;

		var range = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, UseRangeMeters ) + Math.Max( 0f, slackMeters ) );
		return (GameObject.WorldPosition - player.WorldPosition).LengthSquared <= range * range;
	}

	public static bool TryFindOnHierarchy( GameObject hitObject, out CraftingSlotStation station )
	{
		station = null;
		if ( hitObject is null || !hitObject.IsValid() )
			return false;

		for ( var current = hitObject; current.IsValid(); current = current.Parent )
		{
			var candidate = current.Components.Get<CraftingSlotStation>();
			if ( candidate is null || !candidate.Enabled || !candidate.IsBuilt )
				continue;

			station = candidate;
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
