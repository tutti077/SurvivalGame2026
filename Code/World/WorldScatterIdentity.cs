using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Deterministic per-peer world scatter identity (trees/bushes). Same WorldSeed + key ⇒ same object
/// on every peer without NetworkSpawn. Host mutations (harvest/chop) address objects by this key.
/// </summary>
[Title( "World Scatter Identity" )]
public sealed class WorldScatterIdentity : Component
{
	static readonly Dictionary<string, WorldScatterIdentity> ByKey = new( StringComparer.Ordinal );
	/// <summary>
	/// Keys whose tree was felled (stage), whose rock lost sections (<see cref="MineableRock"/>: the broken-section mask) or
	/// whose node was harvested, remembered for the session: a deterministic
	/// scatter object that is destroyed and re-planted (chunk unload / reload, the tree object range) comes back in
	/// that state instead of regrowing (2026-10-20). Cleared with the world.
	/// </summary>
	static readonly Dictionary<string, int> BrokenStages = new( StringComparer.Ordinal );

	/// <summary>
	/// Harvested node keys -> the game hour (<see cref="EnvironmentDayNightCycle.TryGetGameHours"/>) of the pick on this
	/// peer. A node only grows back when it is planted again (<see cref="ReapplyRemembered"/> with <c>replanted</c>) at
	/// least <see cref="ResourceItemDefinition.RegrowAfterDays"/> later - never while it stands loaded in front of a
	/// player (Mark 2026-11-24). NaN = picked with no running clock: never grows back this session.
	/// </summary>
	static readonly Dictionary<string, double> DepletedAtHour = new( StringComparer.Ordinal );

	/// <summary>Rocks with every section mined (a spire brought down): the far ring stops drawing them (<see cref="IsGone"/>).</summary>
	static readonly HashSet<string> GoneKeys = new( StringComparer.Ordinal );

	/// <summary>Raised on this peer when a rock's last section goes: the terrain manager drops it from its far batches.</summary>
	public static event Action<string> RockGone;

	public static void ClearRemembered()
	{
		BrokenStages.Clear();
		DepletedAtHour.Clear();
		GoneKeys.Clear();
	}

	/// <summary>World load (<see cref="WorldScatterSave"/>): a tree felled (its stage) or a rock mined (its section mask) in an earlier session.</summary>
	public static void RememberBroken( string stableKey, int stageOrMask )
	{
		if ( !string.IsNullOrWhiteSpace( stableKey ) )
			BrokenStages[stableKey] = stageOrMask;
	}

	/// <summary>World load (<see cref="WorldScatterSave"/>): a rock brought down in an earlier session.</summary>
	public static void RememberGone( string stableKey )
	{
		if ( !string.IsNullOrWhiteSpace( stableKey ) )
			GoneKeys.Add( stableKey );
	}

	/// <summary>World load (<see cref="WorldScatterSave"/>): a node picked in an earlier session at this game hour (NaN = no clock).</summary>
	public static void RememberPicked( string stableKey, double pickedAtHour )
	{
		if ( !string.IsNullOrWhiteSpace( stableKey ) )
			DepletedAtHour[stableKey] = pickedAtHour;
	}

	/// <summary>World save (<see cref="WorldScatterSave"/>): copy the scatter memory out.</summary>
	public static void CopyRemembered( Dictionary<string, int> broken, List<string> gone, Dictionary<string, double> pickedAtHour )
	{
		foreach ( var (key, stage) in BrokenStages )
			broken[key] = stage;
		gone.AddRange( GoneKeys );
		foreach ( var (key, hour) in DepletedAtHour )
			pickedAtHour[key] = hour;
	}

	/// <summary>Main thread: is the rock with this scatter key mined away completely?</summary>
	public static bool IsGone( string stableKey ) => !string.IsNullOrEmpty( stableKey ) && GoneKeys.Contains( stableKey );

	/// <summary>
	/// Re-apply a remembered felled / harvested state to an object (called right after Configure). <paramref name="replanted"/>:
	/// the object was just planted (its chunk / prop range was entered again), so a harvested node whose regrow time has
	/// passed comes back full and is forgotten; false = it was only re-enabled inside a loaded chunk (a fade), which never
	/// regrows it.
	/// </summary>
	public static void ReapplyRemembered( WorldScatterIdentity identity, bool replanted )
	{
		if ( identity is null || !identity.IsValid() || string.IsNullOrWhiteSpace( identity.StableKey ) )
			return;

		if ( BrokenStages.TryGetValue( identity.StableKey, out var stage ) )
		{
			var tree = identity.Components.Get<ChopableTree>( FindMode.EverythingInSelfAndDescendants );
			if ( tree is not null && tree.IsValid() )
				tree.ApplyStagePresentation( stage );
			var rock = identity.Components.Get<MineableRock>( FindMode.EverythingInSelfAndDescendants );
			if ( rock is not null && rock.IsValid() )
				rock.ApplyBrokenMask( stage, animate: false );   // already broken: no burst, no stone
		}

		if ( !DepletedAtHour.TryGetValue( identity.StableKey, out var pickedAt ) || !TryFindHarvestNode( identity.StableKey, out var node ) )
			return;

		if ( replanted && HasRegrown( node, pickedAt ) )
		{
			DepletedAtHour.Remove( identity.StableKey );   // planted full (Start / ResetToFull), nothing to apply
			if ( node.LogHarvest )
				Log.Info( $"[WorldScatterIdentity] {identity.StableKey}: regrown ({node.DisplayName}, picked at hour {pickedAt:0.0})." );
			return;
		}

		node.ApplyRemoteDepletedPresentation();
	}

	/// <summary>True once <see cref="ResourceItemDefinition.RegrowAfterDays"/> game days passed since <paramref name="pickedAtHour"/>.</summary>
	static bool HasRegrown( ResourceItemDefinition node, double pickedAtHour )
	{
		if ( node.RegrowAfterDays <= 0f || double.IsNaN( pickedAtHour ) )
			return false;
		if ( !EnvironmentDayNightCycle.TryGetGameHours( out var now ) )
			return false;
		return now - pickedAtHour >= node.RegrowAfterDays * 24.0;
	}

	[Property] public string StableKey { get; set; } = string.Empty;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		Register();
	}

	protected override void OnDisabled()
	{
		Unregister();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		Unregister();
		base.OnDestroy();
	}

	public void Configure( string stableKey )
	{
		Unregister();
		StableKey = stableKey ?? string.Empty;
		Register();
	}

	void Register()
	{
		if ( string.IsNullOrWhiteSpace( StableKey ) )
			return;
		ByKey[StableKey] = this;
	}

	void Unregister()
	{
		if ( string.IsNullOrWhiteSpace( StableKey ) )
			return;
		if ( ByKey.TryGetValue( StableKey, out var existing ) && existing == this )
			ByKey.Remove( StableKey );
	}

	public static bool TryFind( string stableKey, out WorldScatterIdentity identity )
	{
		identity = null;
		if ( string.IsNullOrWhiteSpace( stableKey ) )
			return false;
		return ByKey.TryGetValue( stableKey, out identity ) && identity is not null && identity.IsValid();
	}

	public static bool TryFindHarvestNode( string stableKey, out ResourceItemDefinition node )
	{
		node = null;
		if ( !TryFind( stableKey, out var identity ) )
			return false;
		node = identity.Components.Get<ResourceItemDefinition>( FindMode.EverythingInSelfAndDescendants );
		return node is not null && node.IsValid();
	}

	/// <summary>Host→peers: move the local deterministic tree matching this key to <paramref name="stage"/>
	/// (<see cref="ChopableTree.StageStump"/> or <see cref="ChopableTree.StageGone"/>), or a <see cref="MineableRock"/> to
	/// its broken-section mask.</summary>
	public static void HostBroadcastBroken( string stableKey, int stage )
	{
		if ( string.IsNullOrWhiteSpace( stableKey ) || !Networking.IsHost )
			return;

		var auth = CombatAuthority.Instance;
		if ( auth is null || !auth.IsValid() )
		{
			ApplyBrokenLocal( stableKey, stage );
			return;
		}

		auth.HostBroadcastScatterBroken( stableKey, stage );
	}

	public static void HostBroadcastHarvestDepleted( string stableKey )
	{
		if ( string.IsNullOrWhiteSpace( stableKey ) || !Networking.IsHost )
			return;

		var auth = CombatAuthority.Instance;
		if ( auth is null || !auth.IsValid() )
		{
			ApplyHarvestDepletedLocal( stableKey );
			return;
		}

		auth.HostBroadcastScatterHarvestDepleted( stableKey );
	}

	internal static void ApplyBrokenLocal( string stableKey, int stage )
	{
		if ( !string.IsNullOrWhiteSpace( stableKey ) )
			BrokenStages[stableKey] = stage;
		if ( !TryFind( stableKey, out var identity ) )
			return;

		var tree = identity.Components.Get<ChopableTree>( FindMode.EverythingInSelfAndDescendants );
		if ( tree is not null && tree.IsValid() )
			tree.ApplyStagePresentation( stage );
		var rock = identity.Components.Get<MineableRock>( FindMode.EverythingInSelfAndDescendants );
		if ( rock is not null && rock.IsValid() )
		{
			rock.ApplyBrokenMask( stage, animate: true );
			if ( rock.IsFullyBroken && GoneKeys.Add( stableKey ) )
				RockGone?.Invoke( stableKey );
		}
	}

	internal static void ApplyHarvestDepletedLocal( string stableKey )
	{
		if ( !string.IsNullOrWhiteSpace( stableKey ) )
			DepletedAtHour[stableKey] = EnvironmentDayNightCycle.TryGetGameHours( out var hour ) ? hour : double.NaN;
		if ( !TryFindHarvestNode( stableKey, out var node ) )
			return;

		node.ApplyRemoteDepletedPresentation();
	}
}
