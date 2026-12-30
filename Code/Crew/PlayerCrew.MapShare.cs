using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Coop map sharing (see <see cref="CrewMapShare"/>): the owner mirrors its "show my location"
/// settings (to the crew, to everyone) and its pins onto <c>[Sync]</c> properties every half second
/// when they changed, so crew mates (or everyone) can draw this player and crew mates their pins.
/// </summary>
public sealed partial class PlayerCrew
{
	/// <summary>Owner → everyone: crew mates may draw this pawn on their maps.</summary>
	[Sync] public bool ShareLocation { get; set; } = true;

	/// <summary>
	/// Owner → everyone: every player in the game (crew or not) may draw this pawn on their map and minimap.
	/// Off unless the owner turns on "Show location to everyone" / <c>share_location 1</c> (Mark 2026-12-30:
	/// "It'll automatically put them on the map of any other players in game"). Only the flag travels: the
	/// position is the pawn transform every peer already gets (player pawns are not range-culled, only
	/// creatures are, <see cref="EntityNetworkVisibility"/>), and facing is the synced controller yaw.
	/// </summary>
	[Sync] public bool ShareLocationWithAll { get; set; }

	/// <summary>Owner → everyone: this player's pins (<see cref="CrewMapShare.EncodePins"/>).</summary>
	[Sync] public string SharedPinsBlob { get; set; } = string.Empty;

	double _nextSharePushAt;
	int _pushedMarkupVersion = -1;
	string _decodedPinsFrom;
	readonly List<CrewMapShare.RemotePin> _decodedPins = new();

	/// <summary>This player's shared pins, decoded once per synced change.</summary>
	public IReadOnlyList<CrewMapShare.RemotePin> SharedPins
	{
		get
		{
			var blob = SharedPinsBlob ?? string.Empty;
			if ( !ReferenceEquals( _decodedPinsFrom, blob ) && !string.Equals( _decodedPinsFrom, blob, StringComparison.Ordinal ) )
			{
				CrewMapShare.DecodePins( blob, _decodedPins );
				_decodedPinsFrom = blob;
			}

			return _decodedPins;
		}
	}

	/// <summary>Owner side, throttled: push the local map settings + pins when they changed.</summary>
	void TickOwnerMapShare()
	{
		if ( Time.NowDouble < _nextSharePushAt )
			return;

		_nextSharePushAt = Time.NowDouble + 0.5;
		if ( GameObject.IsProxy )
			return;

		var vitals = Components.Get<PlayerVitals>();
		if ( vitals is null || !vitals.IsLocalInputOwnedPawn() )
			return;

		LocalMapMarkup.EnsureLoaded();
		var share = LocalMapMarkup.ShareLocation;
		if ( ShareLocation != share )
			ShareLocation = share;

		var shareAll = LocalMapMarkup.ShareLocationWithAll;
		if ( ShareLocationWithAll != shareAll )
			ShareLocationWithAll = shareAll;

		if ( _pushedMarkupVersion == LocalMapMarkup.Version )
			return;

		_pushedMarkupVersion = LocalMapMarkup.Version;
		var blob = CrewMapShare.EncodePins( LocalMapMarkup.Pins );
		if ( !string.Equals( blob, SharedPinsBlob, StringComparison.Ordinal ) )
			SharedPinsBlob = blob;
	}
}
