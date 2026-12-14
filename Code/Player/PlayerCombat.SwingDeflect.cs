using System;
using Sandbox;

namespace Survival;

/// <summary>
/// A blocked / chambered swing ends on contact on the host (<see cref="ServerMeleeAttackRuntime"/>); this tells every
/// peer where on the damage arc that was (Mark 2026-11-25: "Swoosh lines should stop being drawn where the attack was
/// blocked and the sword should go back to its resting place"). Each peer stops its replayed slash ribbon at that share
/// of the arc (trimming what a late notice already drew past it) and the swinging body plays the deflect
/// (<see cref="SwordDeflectPose"/>: <see cref="PlayerAnimation"/> for pawns, <see cref="EntityCombat"/> for scavs).
/// Presentation only - the host already ended the swing and started the blocked recovery.
/// </summary>
public partial class PlayerCombat
{
	/// <summary>Host: this pawn's swing was stopped at <paramref name="progress01"/> of its damage arc by <paramref name="defenderId"/>'s guard.</summary>
	internal void HostBroadcastSwingDeflected( byte attackType, float progress01, Guid defenderId, Vector3 contactWorld )
	{
		if ( GameObject.Network is { Active: true } )
			RpcSwingDeflected( attackType, progress01, defenderId, contactWorld );
		else
			OnSwingDeflectedLocal( attackType, progress01, defenderId, contactWorld );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcSwingDeflected( byte attackType, float progress01, Guid defenderId, Vector3 contactWorld ) =>
		OnSwingDeflectedLocal( attackType, progress01, defenderId, contactWorld );

	/// <summary>combat_test: the share of the arc the last deflect notice reported on this machine (-1 = none).</summary>
	internal float TestLastDeflectProgress { get; set; } = -1f;

	void OnSwingDeflectedLocal( byte attackType, float progress01, Guid defenderId, Vector3 contactWorld )
	{
		var defender = defenderId == Guid.Empty ? null : Scene.Directory.FindByGuid( defenderId );
		TestLastDeflectProgress = progress01;
		_clientSwingTracePlayback?.DeflectAt( progress01, contactWorld );
		// The ribbon (host or replay) ends at the contact: share of the arc and distance from the pivot.
		TrimSwingRibbonTo( attackType, progress01, contactWorld );

		if ( Components.Get<PlayerAnimation>() is { IsValid: true } anim )
			anim.BeginSwingDeflect( attackType, progress01, defender );

		foreach ( var fighter in EntityCombat.Fighters )
		{
			if ( fighter is { IsValid: true } && fighter.Combat == this )
				fighter.OnSwingDeflected( attackType, progress01, defender );
		}
	}
}
