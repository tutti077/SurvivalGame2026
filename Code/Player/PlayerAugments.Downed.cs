using System;
using Sandbox;

namespace Survival;

/// <summary>
/// What augments let a player do for a DOWNED teammate (Mark 2026-12-28: "They can also be revived if teammates have
/// certain augments and carried if players have others"). Data-driven: an augment definition with <c>"revive": true</c> /
/// <c>"carry": true</c> (<see cref="AugmentDefinition.Revive"/> / <see cref="AugmentDefinition.Carry"/>) grants it while it
/// sits in an active (paid-for) socket, the same rule as every other augment effect: no Strata Battery or a Null Gaze
/// switches it off. Healing Fingers and Healing Touch revive, Endurance Assist carries (augment_definitions.json). Every peer
/// reads its own copy of the sockets: the owner for its prompt, the host for the real check (PlayerVitals.Downed.cs).
/// </summary>
public sealed partial class PlayerAugments
{
	/// <summary>An active augment lets this player revive a downed teammate (hold Use on them).</summary>
	public bool CanReviveDowned => HasActiveDownedCapability( static d => d.Revive );

	/// <summary>An active augment lets this player pick up and carry a downed teammate.</summary>
	public bool CanCarryDowned => HasActiveDownedCapability( static d => d.Carry );

	/// <summary>Gurney in an active socket (it also carries the <c>carry</c> flag): its quick pick-up and carry speed.</summary>
	public bool TryGetGurney( out AugmentDefinition definition ) => TryGetActiveDefinition( AugmentAbility.Gurney, out definition );

	bool HasActiveDownedCapability( Func<AugmentDefinition, bool> grants )
	{
		if ( !HasStrataBattery || AugmentsNulled )
			return false;

		for ( var i = 0; i < AugmentSlots.Count; i++ )
		{
			if ( !IsSlotActive( (AugmentSlot)i ) )
				continue;
			if ( AugmentCatalog.TryGet( _installed[i].ResourceId, out var def ) && grants( def ) )
				return true;
		}

		return false;
	}
}
