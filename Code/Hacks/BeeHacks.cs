using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Dev commands for the bees (trees brief, Mark 2026-12-15): let a <see cref="BeeSwarm"/> loose in front of you, and fill
/// the nearest <see cref="BeehiveBox"/>, so the swarm and the honey prompt can be checked without hunting a wild hive or
/// waiting game days. Host only.
/// </summary>
public static class BeeHacks
{
	/// <summary>Usage: <c>bee_swarm</c> - host lets a swarm loose 8 m in front of your pawn, at chest height.</summary>
	[ConCmd( "bee_swarm" )]
	public static void ConCmdBeeSwarm()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] bee_swarm: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		if ( pawn is null )
		{
			Log.Warning( "[Hacks] bee_swarm: no local player pawn." );
			return;
		}

		var forward = pawn.WorldRotation.Forward.WithZ( 0f );
		if ( forward.LengthSquared < 1e-6f )
			forward = Vector3.Forward;

		var at = pawn.WorldPosition + (forward.Normal * TerrainWorldUnits.MetersToEngine( 8f )) + (Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.5f ));
		var swarm = BeeSwarm.HostSpawn( pawn.Scene, at );
		Log.Info( swarm is not null ? "[Hacks] bee_swarm: a swarm is loose 8 m ahead." : "[Hacks] bee_swarm failed." );
	}

	/// <summary>Usage: <c>hive_honey [n]</c> - host sets the honey in the nearest built hive box (no argument: fills it).</summary>
	[ConCmd( "hive_honey" )]
	public static void ConCmdHiveHoney( int count = -1 )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] hive_honey: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		if ( pawn is null )
		{
			Log.Warning( "[Hacks] hive_honey: no local player pawn." );
			return;
		}

		BeehiveBox nearest = null;
		var best = float.MaxValue;
		foreach ( var box in pawn.Scene.GetAllComponents<BeehiveBox>() )
		{
			if ( box is null || !box.IsValid() || !box.IsBuilt )
				continue;
			var d = (box.WorldPosition - pawn.WorldPosition).LengthSquared;
			if ( d >= best )
				continue;
			best = d;
			nearest = box;
		}

		if ( nearest is null )
		{
			Log.Warning( "[Hacks] hive_honey: no built hive box in the world." );
			return;
		}

		nearest.HostSetHoney( count < 0 ? nearest.MaxHoney : count );
		var meters = MathF.Sqrt( best ) / TerrainWorldUnits.MetersToEngine( 1f );
		Log.Info( $"[Hacks] hive_honey: the hive box {meters:0} m away holds {nearest.HoneyCount}/{nearest.MaxHoney}." );
	}

	static GameObject FindLocalPawn()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return null;

		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is not null && vitals.IsLocalInputOwnedPawn() )
				return vitals.GameObject;
		}

		return null;
	}
}
