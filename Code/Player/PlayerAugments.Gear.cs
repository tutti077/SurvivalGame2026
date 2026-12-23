using System.Text;
using Sandbox;

namespace Survival;

/// <summary>
/// Which External augments show on this player's body (Mark 2026-12-23: "All the augments in the first 3 biomes will be
/// mechanical external upgrades, so like the reduced fall damage one would have a kinda brace on the heel"). The sockets
/// live on the host and the owner only, so the host mirrors the ids of every ACTIVE socket whose augment has a gear model
/// into <see cref="WornAugmentGear"/> for every peer; <c>PlayerAnimation.AugmentGear.cs</c> draws them. A pending (unpaid)
/// augment shows nothing.
/// </summary>
public sealed partial class PlayerAugments
{
	/// <summary>Host → every peer: "|"-joined ids of the active augments that wear a part, in socket order.</summary>
	[Sync( SyncFlags.FromHost )] public string WornAugmentGear { get; private set; } = string.Empty;

	int _wornGearVersion = -1;
	int _wornGearCatalogVersion = -1;

	/// <summary>Host, every frame: rebuild the string only when the sockets or the catalog changed.</summary>
	void PushWornGear()
	{
		if ( _wornGearVersion == ContentsVersion && _wornGearCatalogVersion == AugmentCatalog.ContentVersion )
			return;

		_wornGearVersion = ContentsVersion;
		_wornGearCatalogVersion = AugmentCatalog.ContentVersion;

		var sb = new StringBuilder();
		for ( var i = 0; i < AugmentSlots.Count; i++ )
		{
			if ( !IsSlotActive( (AugmentSlot)i ) || !AugmentCatalog.TryGet( _installed[i].ResourceId, out var def ) || !def.HasGear )
				continue;

			if ( sb.Length > 0 )
				sb.Append( '|' );
			sb.Append( def.Id );
		}

		var key = sb.ToString();
		if ( key != WornAugmentGear )
			WornAugmentGear = key;
	}
}
