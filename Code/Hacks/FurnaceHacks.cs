using System;
using Sandbox;

namespace Survival;

/// <summary>Dev command for the <see cref="Furnace"/>: fill the nearest built furnace with ore so smelting and its prompt can be checked without mining. Host only.</summary>
public static class FurnaceHacks
{
	/// <summary>Usage: <c>furnace_fill [ore]</c> - host empties the nearest built furnace and puts this much of the first smelt's ore (iron) in (no argument: full).</summary>
	[ConCmd( "furnace_fill" )]
	public static void ConCmdFurnaceFill( int ore = -1 )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] furnace_fill: host only." );
			return;
		}

		var scene = Sandbox.Game.ActiveScene;
		GameObject pawn = null;
		if ( scene is not null && scene.IsValid() )
		{
			foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
			{
				if ( vitals is not null && vitals.IsLocalInputOwnedPawn() )
				{
					pawn = vitals.GameObject;
					break;
				}
			}
		}

		if ( pawn is null )
		{
			Log.Warning( "[Hacks] furnace_fill: no local player pawn." );
			return;
		}

		Furnace nearest = null;
		var best = float.MaxValue;
		foreach ( var furnace in pawn.Scene.GetAllComponents<Furnace>() )
		{
			if ( furnace is null || !furnace.IsValid() || !furnace.IsBuilt )
				continue;
			var d = (furnace.WorldPosition - pawn.WorldPosition).LengthSquared;
			if ( d >= best )
				continue;
			best = d;
			nearest = furnace;
		}

		if ( nearest is null )
		{
			Log.Warning( "[Hacks] furnace_fill: no built furnace in the world." );
			return;
		}

		nearest.HostDevFill( ore < 0 ? FurnaceCatalog.Capacity : ore );
		var meters = MathF.Sqrt( best ) / TerrainWorldUnits.MetersToEngine( 1f );
		Log.Info( $"[Hacks] furnace_fill: the furnace {meters:0} m away holds Ore {nearest.OreCount}/{nearest.OreCapacity}." );
	}
}
