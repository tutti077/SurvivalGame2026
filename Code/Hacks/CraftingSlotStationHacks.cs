using System;
using Sandbox;

namespace Survival;

/// <summary>Dev command for the <see cref="CraftingSlotStation"/>s (drying rack, roasting spit): finish what is in the nearest one so the swap to the output and its prompt can be checked without waiting. Host only.</summary>
public static class CraftingSlotStationHacks
{
	/// <summary>Usage: <c>station_finish</c> - host marks every item in progress on the nearest built drying rack / roasting spit done.</summary>
	[ConCmd( "station_finish" )]
	public static void ConCmdStationFinish()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Hacks] station_finish: host only." );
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
			Log.Warning( "[Hacks] station_finish: no local player pawn." );
			return;
		}

		CraftingSlotStation nearest = null;
		var best = float.MaxValue;
		foreach ( var station in pawn.Scene.GetAllComponents<CraftingSlotStation>() )
		{
			if ( station is null || !station.IsValid() || !station.IsBuilt )
				continue;
			var d = (station.WorldPosition - pawn.WorldPosition).LengthSquared;
			if ( d >= best )
				continue;
			best = d;
			nearest = station;
		}

		if ( nearest is null )
		{
			Log.Warning( "[Hacks] station_finish: no built drying rack or roasting spit in the world." );
			return;
		}

		var finished = nearest.HostDevFinishAll();
		var meters = MathF.Sqrt( best ) / TerrainWorldUnits.MetersToEngine( 1f );
		Log.Info( $"[Hacks] station_finish: {finished} item(s) done on the {nearest.DisplayName} {meters:0} m away." );
	}
}
