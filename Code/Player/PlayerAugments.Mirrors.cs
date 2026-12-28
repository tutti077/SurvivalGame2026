using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// <b>House of Mirrors</b> (Head / Cranium, sheet strata 45, Mark 2026-12-28: "Create 5 additional replicas of the player,
/// who when hit poof into nothingness. Those replicas will attempt to evade at all costs"). A trigger: the host spawns
/// Count (5) <see cref="AugmentDecoy"/> replicas round the pawn for EffectSeconds, each heading off at its own angle, and
/// hands every creature within EffectRadiusMeters that is not on a hacked team a new target picked at random from the
/// six bodies, so five times in six it chases a replica. A hit poofs a replica (<see cref="HostDecoyPoofed"/>).
/// </summary>
public sealed partial class PlayerAugments
{
	readonly List<GameObject> _hostDecoys = new();

	void HostHouseOfMirrors( AugmentDefinition def )
	{
		// A fresh cast replaces the old replicas.
		foreach ( var old in _hostDecoys )
		{
			if ( old.IsValid() )
				old.Destroy();
		}

		_hostDecoys.Clear();

		var count = Math.Clamp( def.Count > 0 ? def.Count : 5, 1, 8 );
		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 20f;
		var u = TerrainWorldUnits.MetersToEngine( 1f );
		var root = GameObject.Root;
		var yaw = root.WorldRotation.Yaw();
		for ( var i = 0; i < count; i++ )
		{
			// Spread evenly round the pawn, never straight on top of it.
			var offset = 360f * (i + 1) / (count + 1);
			var at = HostGroundBelow( root.WorldPosition + Rotation.FromYaw( yaw + offset ).Forward * (1.2f * u) );
			var go = new GameObject( false, "augment_mirror" );
			go.WorldPosition = at;
			go.WorldRotation = Rotation.FromYaw( yaw + offset );
			var decoy = go.Components.Create<AugmentDecoy>();
			decoy.CasterId = root.Id;
			decoy.YawOffset = offset;
			decoy.HostUntil = Time.NowDouble + seconds;
			go.Components.Create<DamageReceiver>();
			go.Enabled = true;
			HostNetworkSpawn.TrySpawn( go );
			_hostDecoys.Add( go );
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Cyber, at + Vector3.Up * 36f, at + Vector3.Up * 36f, 0.6f * u, 0.3f );
		}

		// Everything hunting near by loses track of which one is real.
		var radius = (def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 30f) * u;
		var random = new Random();
		foreach ( var brain in Scene.GetAllComponents<EntityBrain>() )
		{
			if ( brain is null || !brain.IsValid() || !brain.Enabled || brain.BrawlTeam != 0 )
				continue;
			if ( (brain.WorldPosition - root.WorldPosition).Length > radius )
				continue;

			var pick = random.Next( _hostDecoys.Count + 1 );
			if ( pick < _hostDecoys.Count && _hostDecoys[pick].IsValid() )
				brain.HostProvoke( _hostDecoys[pick] );
		}
	}

	/// <summary>Host: a replica was hit (or ran out): the poof every peer sees.</summary>
	public void HostDecoyPoofed( Vector3 at )
	{
		if ( !HasHostAuthority )
			return;

		RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Cyber, at, at, TerrainWorldUnits.MetersToEngine( 0.8f ), 0.4f );
		_hostDecoys.RemoveAll( d => d is null || !d.IsValid() );
	}
}
