namespace Survival;

/// <summary>
/// The Rager's shoulder bash (EntityBrain.Specials.cs, 2026-12-24; design doc: "special charge-and-bash causing major stun"):
/// the host lands it through the feral's own PlayerCombat as a heavy, unblockable blow - damage, a hard stun, a stagger and
/// the limp-where-it-hits push a Downward Strike gives (PlayerCombat.DownwardStrike.cs). It is dodged, not blocked: the brain
/// only calls this when the target is still in reach and in front at the moment of impact.
/// </summary>
public partial class PlayerCombat
{
	internal float HostLandFeralBash( DamageReceiver dmg, float damage, float stunSeconds, float staggerSeconds )
	{
		if ( dmg is null || !dmg.IsValid() || !CombatAuthority.IsDamageVictimAlive( dmg )
		     || !CombatAuthority.MayApplyMeleeDamageFromAttackerToReceiver( GameObject, dmg ) )
			return 0f;

		var victimRoot = dmg.GameObject.Root ?? dmg.GameObject;
		var hitPos = victimRoot.WorldPosition + Vector3.Up * (0.9f * GetPawnUnitsPerMeter());
		var isPlayer = CombatAuthority.ResolvePlayerVitalsForDamageReceiver( dmg ) is not null;
		float dealt;
		// The stun path reads this flag as "a hard blow" (as for the Downward Strike landing).
		_hostDownwardStrikeResolving = true;
		try
		{
			using ( PlaytestLog.Kind( "feral_bash" ) )
				dealt = dmg.TakeDamage( damage, this );
			ApplyMeleeStunToVictim( dmg, stunSeconds, staggerSeconds );
		}
		finally
		{
			_hostDownwardStrikeResolving = false;
		}

		if ( isPlayer && CombatAuthority.IsDamageVictimAlive( dmg ) )
			EntityRagdoll.HostArmWeaponPush( victimRoot, this, MeleeAttackTypes.Forward );
		ServerBroadcastCombatCue( isPlayer ? CombatAudioCue.HitPlayer : CombatAudioCue.HitOther, hitPos );
		Log.Info( $"[FeralBash] {GameObject.Name}: bashed {victimRoot.Name} for {dealt:0.#} (stun {stunSeconds:0.##}s, stagger {staggerSeconds:0.#}s)" );
		return dealt;
	}
}
