using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The hive box makes honey (Mark 2026-12-15, trees brief): built from a queen bee and 12 wood at a crafting bench
/// (<c>build_pieces.json</c> <c>beehive_box</c>, <c>requiresWorkbench</c>), it fills with <see cref="HoneyPerDay"/> honey
/// per game day up to <see cref="MaxHoney"/>. Production pauses while it is full; the next honey is a full interval
/// after the box has room again. E takes all the honey that fits in the inventory - no menu, like the
/// drying rack (<see cref="CraftingSlotStation"/>): the owner sends intent through <c>PlayerInventoryInteraction</c>, the host checks range
/// and runs <see cref="HostUse"/>. The count is synced for every peer's prompt (<see cref="PromptText"/>) and saved with
/// the base (<see cref="IWorldSaveState"/>, keys <c>hive.*</c>). Hours come from
/// <see cref="EnvironmentDayNightCycle.TryGetGameHours"/>; a scene without a cycle counts
/// <see cref="CraftingSlotStation.FallbackSecondsPerHour"/> real seconds per hour.
/// </summary>
[Title( "Beehive Box" )]
public sealed class BeehiveBox : Component, IWorldSaveState
{
	[Property, Group( "Beehive" ), Title( "Honey Item" )]
	public string HoneyResourceId { get; set; } = "resource_honey";

	/// <summary>Mark: 2 honey per in-game day.</summary>
	[Property, Group( "Beehive" ), Title( "Honey Per Day" ), Range( 0.1f, 24f )]
	public float HoneyPerDay { get; set; } = 2f;

	/// <summary>Mark: the box holds at most 10.</summary>
	[Property, Group( "Beehive" ), Title( "Max Honey" ), Range( 1, 100 )]
	public int MaxHoney { get; set; } = 10;

	/// <summary>The player must stand within this distance to take honey (host re-checks with one metre of slack).</summary>
	[Property, Group( "Beehive" ), Title( "Use range (m)" ), Range( 1f, 10f )]
	public float UseRangeMeters { get; set; } = 3f;

	/// <summary>Honey waiting in the box.</summary>
	[Sync( SyncFlags.FromHost )] public int HoneyCount { get; private set; }

	/// <summary>Host: the game hour the next honey is ready (NaN = not counting yet: first tick, or full).</summary>
	double _nextHoneyAtHours = double.NaN;
	double _nextCheckAt;

	public bool HasHostAuthority => GameObject.Network is not { Active: true } || Networking.IsHost;

	double HoursPerHoney => 24.0 / Math.Max( 0.1, HoneyPerDay );

	/// <summary>Prompt line for the HUD, from the synced count.</summary>
	public string PromptText => HoneyCount > 0
		? $"Take Honey ({HoneyCount}/{Math.Max( 1, MaxHoney )})"
		: $"Beehive (Honey 0/{Math.Max( 1, MaxHoney )})";

	protected override void OnFixedUpdate()
	{
		if ( !HasHostAuthority || !IsBuilt || Time.NowDouble < _nextCheckAt )
			return;

		_nextCheckAt = Time.NowDouble + 1.0;
		var now = NowHours();
		var max = Math.Max( 1, MaxHoney );
		if ( HoneyCount >= max )
		{
			_nextHoneyAtHours = double.NaN;   // full: the bees wait for room
			return;
		}

		if ( double.IsNaN( _nextHoneyAtHours ) )
		{
			_nextHoneyAtHours = now + HoursPerHoney;
			return;
		}

		var count = HoneyCount;
		while ( count < max && now >= _nextHoneyAtHours )
		{
			count++;
			_nextHoneyAtHours += HoursPerHoney;
		}

		if ( count >= max )
			_nextHoneyAtHours = double.NaN;
		if ( count != HoneyCount )
			HoneyCount = count;
	}

	/// <summary>Host: move all the honey that fits into <paramref name="inventory"/>. True when any moved.</summary>
	public bool HostUse( PlayerInventory inventory )
	{
		if ( !HasHostAuthority || inventory is null || !inventory.IsValid() || HoneyCount <= 0 )
			return false;

		// all or as much as fits: the inventory adds a stack whole or not at all
		for ( var take = HoneyCount; take > 0; take-- )
		{
			if ( !inventory.HostTryAddResource( HoneyResourceId, take ) )
				continue;

			var wasFull = HoneyCount >= Math.Max( 1, MaxHoney );
			HoneyCount -= take;
			if ( wasFull )
				_nextHoneyAtHours = NowHours() + HoursPerHoney;
			return true;
		}

		return false;
	}

	/// <summary>Host: set the honey in the box (the <c>hive_honey</c> hack).</summary>
	public void HostSetHoney( int count )
	{
		if ( !HasHostAuthority )
			return;
		HoneyCount = Math.Clamp( count, 0, Math.Max( 1, MaxHoney ) );
		_nextHoneyAtHours = HoneyCount >= Math.Max( 1, MaxHoney ) ? double.NaN : NowHours() + HoursPerHoney;
	}

	/// <summary>World save (<see cref="WorldBaseSave"/>): the honey and the game hour the next one is ready.</summary>
	public void HostWriteSave( Dictionary<string, string> state )
	{
		state["hive.honey"] = SaveState.Of( HoneyCount );
		if ( !double.IsNaN( _nextHoneyAtHours ) )
			state["hive.next"] = SaveState.Of( _nextHoneyAtHours );
	}

	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( !HasHostAuthority )
			return;
		HoneyCount = Math.Clamp( SaveState.GetInt( state, "hive.honey", 0 ), 0, Math.Max( 1, MaxHoney ) );
		_nextHoneyAtHours = SaveState.GetDouble( state, "hive.next", double.NaN );
	}

	static double NowHours() =>
		EnvironmentDayNightCycle.TryGetGameHours( out var hours ) ? hours : Time.NowDouble / CraftingSlotStation.FallbackSecondsPerHour;

	/// <summary>Is <paramref name="player"/> within use range (plus <paramref name="slackMeters"/>) of this box?</summary>
	public bool IsWithinUseRange( GameObject player, float slackMeters = 1f )
	{
		if ( player is null || !player.IsValid() )
			return false;

		var range = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, UseRangeMeters ) + Math.Max( 0f, slackMeters ) );
		return (GameObject.WorldPosition - player.WorldPosition).LengthSquared <= range * range;
	}

	public static bool TryFindOnHierarchy( GameObject hitObject, out BeehiveBox box )
	{
		box = null;
		if ( hitObject is null || !hitObject.IsValid() )
			return false;

		for ( var current = hitObject; current.IsValid(); current = current.Parent )
		{
			var candidate = current.Components.Get<BeehiveBox>();
			if ( candidate is null || !candidate.Enabled || !candidate.IsBuilt )
				continue;

			box = candidate;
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
