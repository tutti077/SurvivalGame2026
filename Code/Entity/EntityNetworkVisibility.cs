using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Network range cull for creatures (2026-12-24 network pass, Mark's Prompts line: "check RPCs in use to minimize game
/// overhead ... make them go far away to see how the game performs"). Nothing implemented <see cref="Component.INetworkVisible"/>,
/// so every scav and animal the host simulated streamed its transform, [Sync] state and ragdoll to every client - two
/// players far apart each received the other's whole population. A creature is now sent to a connection only while that
/// connection's pawn is within its stay range (<see cref="EntityChunkMemory"/>) plus a margin. A connection with no pawn
/// in the world (menu, dead, loading) still sees everything. <c>net_cull 0</c> turns it off for an A/B.
/// </summary>
public static class EntityNetworkVisibility
{
	/// <summary>Kept beyond the despawn range, so a creature never pops at the edge of a client's world.</summary>
	public const float MarginMeters = 50f;

	public static bool Enabled { get; set; } = true;

	[ConCmd( "net_cull" )]
	static void NetCullCommand( int on = -1 )
	{
		Enabled = on < 0 ? !Enabled : on != 0;
		Log.Info( $"[NetCull] creature network range cull {(Enabled ? "ON" : "OFF")}" );
	}

	static readonly Dictionary<Guid, Vector3> PawnByConnection = new();
	static double _builtAt = -1;
	static Scene _builtScene;

	/// <summary>True when <paramref name="connection"/> should get updates of a creature at <paramref name="position"/>.</summary>
	public static bool VisibleTo( Scene scene, Connection connection, Vector3 position, float rangeMeters )
	{
		if ( !Enabled || connection is null || scene is null || !scene.IsValid() )
			return true;

		RefreshPawns( scene );
		if ( !PawnByConnection.TryGetValue( connection.Id, out var pawn ) )
			return true;   // no pawn of theirs in the world: nothing to measure from

		var range = TerrainWorldUnits.MetersToEngine( rangeMeters + MarginMeters );
		return (pawn - position).WithZ( 0f ).LengthSquared <= range * range;
	}

	/// <summary>Once a frame: where each connection's pawn stands (the engine asks per creature per connection).</summary>
	static void RefreshPawns( Scene scene )
	{
		var now = Time.NowDouble;
		if ( now == _builtAt && _builtScene == scene )
			return;
		_builtAt = now;
		_builtScene = scene;

		PawnByConnection.Clear();
		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is null || !vitals.IsValid() || vitals.GameObject.Network is not { Active: true } net || net.Owner is not { } owner )
				continue;
			PawnByConnection[owner.Id] = vitals.WorldPosition;
		}
	}
}

public sealed partial class EntityBrain : Component.INetworkVisible
{
	bool Component.INetworkVisible.IsVisibleToConnection( Connection connection, in BBox worldBounds )
		=> EntityNetworkVisibility.VisibleTo( Scene, connection, WorldPosition, EntityChunkMemory.EnemyDespawnRangeMeters );
}

public sealed partial class AnimalBrain : Component.INetworkVisible
{
	// A tame follows its owner across the map: it stays visible to everyone (there are few of them).
	bool Component.INetworkVisible.IsVisibleToConnection( Connection connection, in BBox worldBounds )
		=> IsTamed || EntityNetworkVisibility.VisibleTo( Scene, connection, WorldPosition, EntityChunkMemory.AnimalDespawnRangeMeters );
}
