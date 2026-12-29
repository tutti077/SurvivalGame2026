using System;
using Sandbox;

namespace Survival;

/// <summary>
/// A big walkable deck (the Barge, Mark 2026-12-28): what may be built on it, and where on it E takes the helm.
///
/// <b>Build rules</b>: a <see cref="BuildableDeck"/> vehicle's own row in <c>build_pieces.json</c> (looked up by the vehicle's
/// piece id, the root object's name) may carry <c>"deckBuildRules"</c> (<see cref="DeckBuildRules"/>). The host refuses a piece
/// standing on the deck that the rules leave out (<see cref="BuildAuthority.HostPlacePiece"/>), and the hammer's ghost goes red
/// over it (<c>ToolBuildHammer</c>). Mark: "They cannot build furnaces, refiners that kinda stuff, just things to store and craft
/// basic, not refine or smelt etc. so theres a reason to go home every now and then." No rules = anything (the hover platform).
///
/// <b>Helm</b>: with <see cref="BoardingReachMeters"/> above 0 the hull is not one big "Drive" button: a look at the deck, walls
/// or stairs focuses nothing, and only a look within that distance of the driver's seat (or at the crank / brake) does. Players
/// walk about the Barge pressing E on chests and beds without being pulled to the wheel.
/// </summary>
public sealed partial class Vehicle
{
	[Property, Group( "Vehicle" ), Title( "Board Only Near Seat (m)" ), Description( "0 = E anywhere on the hull boards (small vehicles). Above 0: only a look within this distance of the driver's seat (the helm) boards; elsewhere the hull is just a deck to walk and build on (the Barge)." )]
	public float BoardingReachMeters { get; set; }

	/// <summary>This vehicle's catalog piece id: the prefab root's name, which placement, the save and <c>vehicle_spawn</c> all keep.</summary>
	public string CatalogPieceId => !string.IsNullOrWhiteSpace( ConstructionPieceId ) ? ConstructionPieceId : GameObject.Name;

	/// <summary>The deck's build rules from this vehicle's catalog row, null when it has none.</summary>
	public DeckBuildRules DeckRules
		=> BuildPieceCatalog.TryGet( CatalogPieceId, out var data ) ? data.DeckBuildRules : null;

	/// <summary>May <paramref name="pieceId"/> stand on this deck? <paramref name="notice"/> = what to tell the builder when not.</summary>
	public bool AllowsDeckPiece( string pieceId, out string notice )
	{
		notice = string.Empty;
		var rules = DeckRules;
		if ( rules is null )
			return true;
		if ( BuildPieceCatalog.TryGet( pieceId, out var piece ) && rules.Allows( piece ) )
			return true;

		var name = string.IsNullOrWhiteSpace( DisplayName ) ? "this vehicle" : $"the {DisplayName}";
		notice = string.IsNullOrWhiteSpace( rules.BlockedNotice ) ? $"Can't build that on {name}" : rules.BlockedNotice;
		return false;
	}

	BBox _nearHullLocalBounds;
	bool _nearHullBoundsCached;

	/// <summary>
	/// Is <paramref name="worldPoint"/> inside the hull's local bounds grown by <paramref name="padUnits"/>? The pawn's light
	/// body at a hull uses it (PlayerMovement.DeckRide.cs). The bounds are read once.
	/// </summary>
	public bool IsNearHull( Vector3 worldPoint, float padUnits )
	{
		if ( !_nearHullBoundsCached )
		{
			_nearHullBoundsCached = true;
			_nearHullLocalBounds = GameObject.GetLocalBounds();
		}

		return _nearHullLocalBounds.Grow( padUnits ).Contains( WorldTransform.PointToLocal( worldPoint ) );
	}

	/// <summary>Does a look that lands at <paramref name="hitPosition"/> take the helm? Always, unless <see cref="BoardingReachMeters"/> limits it to near the driver's seat.</summary>
	public bool IsBoardingSpot( Vector3 hitPosition )
	{
		if ( BoardingReachMeters <= 0f )
			return true;
		var seat = GetSeatObject( 0 );
		if ( seat is null || !seat.IsValid() )
			return true;
		return Vector3.DistanceBetween( seat.WorldPosition, hitPosition ) <= TerrainWorldUnits.MetersToEngine( BoardingReachMeters );
	}
}
