using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// One tier row of the hub coliseum stands (authored by Tools/hub/generate_hub.py under the <see cref="ArenaStands"/> node).
/// The object sits on the tier's walking surface, at the middle of its depth, local +X facing the arena floor. Its box
/// (<see cref="LengthMeters"/> along local Y, <see cref="DepthMeters"/> along X, <see cref="StandingRoomMeters"/> up) is the
/// spectator zone a pawn must be in to be seated during a match; its seats are invisible points along the row,
/// <see cref="SeatSpacingMeters"/> apart, on the bench line (<see cref="SeatOffsetMeters"/>), leaving the aisles clear.
/// </summary>
[Title( "Arena Stand Row" )]
public sealed class ArenaStandRow : Component
{
	[Property, Title( "Length (m)" ), Range( 2f, 300f )]
	public float LengthMeters { get; set; } = 100f;

	[Property, Title( "Depth (m)" ), Range( 1f, 10f )]
	public float DepthMeters { get; set; } = 3f;

	[Property, Title( "Seat Spacing (m)" ), Range( 0.8f, 4f )]
	public float SeatSpacingMeters { get; set; } = 1.5f;

	/// <summary>Local X of the seat points (the pawn's root, feet on the tier; the chair sit puts the pelvis on the bench behind).</summary>
	[Property, Title( "Seat Offset X (m)" ), Range( -5f, 5f )]
	public float SeatOffsetMeters { get; set; } = -0.6f;

	/// <summary>Local Y of each aisle (the stair runs); no seat within half an aisle width + half a seat of one.</summary>
	[Property, Title( "Aisles Along (m)" )]
	public List<float> AislesAlongMeters { get; set; } = new();

	[Property, Title( "Aisle Width (m)" ), Range( 0f, 6f )]
	public float AisleWidthMeters { get; set; } = 2f;

	[Property, Title( "Standing Room (m)" ), Range( 1f, 10f )]
	public float StandingRoomMeters { get; set; } = 4f;

	/// <summary>Is <paramref name="worldPos"/> (a pawn's feet) inside this row's spectator zone?</summary>
	public bool ContainsWorld( Vector3 worldPos )
	{
		var local = WorldTransform.PointToLocal( worldPos );
		var halfDepth = TerrainWorldUnits.MetersToEngine( DepthMeters * 0.5f );
		var halfLength = TerrainWorldUnits.MetersToEngine( LengthMeters * 0.5f );
		var height = TerrainWorldUnits.MetersToEngine( StandingRoomMeters );
		// A little below the surface too: the feet of a pawn on a 0.45 m bench or a stair step still count.
		return MathF.Abs( local.x ) <= halfDepth && MathF.Abs( local.y ) <= halfLength
		       && local.z >= -TerrainWorldUnits.MetersToEngine( 0.5f ) && local.z <= height;
	}

	/// <summary>The row's seat points in local space (engine units), in order along local Y. Same answer on every peer.</summary>
	public void AppendLocalSeats( List<Vector3> seats )
	{
		var spacing = MathF.Max( 0.8f, SeatSpacingMeters );
		var half = LengthMeters * 0.5f;
		var count = (int)MathF.Floor( LengthMeters / spacing );
		var start = -half + (LengthMeters - count * spacing) * 0.5f + spacing * 0.5f;
		for ( var i = 0; i < count; i++ )
		{
			var y = start + i * spacing;
			if ( InAisle( y, spacing ) )
				continue;

			seats.Add( new Vector3(
				TerrainWorldUnits.MetersToEngine( SeatOffsetMeters ),
				TerrainWorldUnits.MetersToEngine( y ),
				0f ) );
		}
	}

	bool InAisle( float y, float spacing )
	{
		if ( AislesAlongMeters is null )
			return false;

		foreach ( var aisle in AislesAlongMeters )
		{
			if ( MathF.Abs( y - aisle ) < AisleWidthMeters * 0.5f + spacing * 0.5f )
				return true;
		}

		return false;
	}
}
