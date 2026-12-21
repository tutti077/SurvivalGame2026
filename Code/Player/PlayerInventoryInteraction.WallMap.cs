using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Reading a feral camp's wall map (Mark 2026-12-21: "maybe we have it so like 10% of feral camps have a map somewhere on the
/// wall that you read that tells you where the nearest one is"): look at the map and press E (a <see cref="HubKiosk"/> of kind
/// <see cref="HubKioskKind.WallMap"/> on the <c>feral_wall_map</c> piece). The owning client finds the Feral Chieftain spot
/// nearest the map (<see cref="BossSites"/>, planned the same on every machine) and pins it on this player's own map
/// (<see cref="LocalMapMarkup"/>: a red X named after the boss), unless a pin of theirs already stands within
/// <see cref="WallMapPinMeters"/> of it. Nothing is networked and the map is never used up: every player reads their own copy.
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	/// <summary>A pin of the reader's within this of the spot (metres) means they already marked it.</summary>
	const float WallMapPinMeters = 25f;

	/// <summary>The pin icon the wall map leaves (<see cref="MapPinCatalog"/>: "Red X", like the X painted on the map).</summary>
	const string WallMapPinIcon = "cross";

	void OwnerReadWallMap( HubKiosk map )
	{
		_wallMapMovement ??= Components.Get<PlayerMovement>();
		var at = TerrainWorldUnits.EngineToMeters( map.WorldPosition );
		if ( !BossSites.TryFindNearest( Scene, BossSites.ChieftainId, new Vector2( at.x, at.y ), out var spot ) )
		{
			_wallMapMovement?.ShowActionNoticeLocal( "The markings on this map make no sense." );
			return;
		}

		var name = BossCatalog.TryGet( spot.BossId, out var boss ) ? boss.DisplayName : "Feral Chieftain";
		foreach ( var pin in LocalMapMarkup.Pins )
		{
			var dx = pin.XMeters - spot.X;
			var dy = pin.YMeters - spot.Y;
			if ( (dx * dx) + (dy * dy) <= WallMapPinMeters * WallMapPinMeters )
			{
				_wallMapMovement?.ShowActionNoticeLocal( "You already marked this one." );
				return;
			}
		}

		var created = LocalMapMarkup.AddPin( WallMapPinIcon, new Vector2( spot.X, spot.Y ) );
		LocalMapMarkup.RenamePin( created.Id, name );
		_wallMapMovement?.ShowActionNoticeLocal( $"The map marks where the {name} waits." );
	}

	PlayerMovement _wallMapMovement;
}
