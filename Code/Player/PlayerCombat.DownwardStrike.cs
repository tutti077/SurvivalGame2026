using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Downward Strike augment, the combat half (Mark 2026-12-02: "a big overhead attack straight downward ... with the sword
/// strike held so if they land on top of another player or entity then its a guaranteed hit ... The downward strike thing
/// should have a kinda AOE for 2m in front of the player"). <see cref="PlayerMovement"/> owns the dive itself
/// (<c>PlayerMovement.DownwardStrike.cs</c>); this file holds the overhead pose and the landing hit.
/// <list type="bullet">
/// <item>Activation: needs a melee weapon in hand, unbroken, nothing swinging or locked. The owner cocks the overhead
/// (<see cref="MeleeAttackTypes.Forward"/>) and holds it; the host broadcasts the same cock to everyone else and keeps it up
/// through <see cref="HeavyHoldShown"/> while the dive lasts.</item>
/// <item>Landing: the owner strikes and tells the host once. The host checks the dive it started itself (its own augment
/// cooldown clock, <see cref="PlayerAugments"/>), then hits every player / creature within
/// <see cref="AugmentDefinition.EffectRadiusMeters"/> of the feet on the front half, plus anyone under the feet.</item>
/// <item>Each victim takes a heavy overhead: the weapon's heavy damage, the class heavy stun (a hard stun), then a
/// <see cref="DownwardStrikeStaggerSeconds"/> stagger (Mark 2026-12-02: "it should be considered a heavy blow so ragdoll the
/// player and make them staggered so they have 2s of slow attack" - PlayerCombat.Stagger.cs). A guard
/// facing it stops it as it stops a heavy overhead (Mark 2026-12-02: "the strike can be blocked with an overhead"): block
/// row <c>blockHeavy</c>, and the blocker takes a blocked heavy's stun and stagger. One durability tick when anything was
/// struck.</item>
/// <item>A scav, boss or player goes limp when the overhead's blade path reaches it and is pushed on into the ground by the
/// blade (<see cref="EntityRagdoll.HostArmWeaponPush"/>, <see cref="RagdollWeaponPush"/>, T-029).</item>
/// <item>A dive cancelled in the air (3 s timeout, water, rope) drops the pose and hits nothing.</item>
/// </list>
/// </summary>
public partial class PlayerCombat
{
	const float DownwardStrikeDefaultRadiusMeters = 2f;
	/// <summary>The overhead's draw to the cocked pose at activation.</summary>
	const float DownwardStrikeCockSeconds = 0.2f;
	/// <summary>The owner re-cocks this often so the held pose outlives the animation's 2 s strike-cue timeout.</summary>
	const float DownwardStrikePoseRefreshSeconds = 1.25f;
	/// <summary>Host: a dive's landing report is honoured up to this long past its timeout (the report's trip).</summary>
	const float DownwardStrikeHostSlackSeconds = 1f;
	/// <summary>Anyone this close to the feet is "under" the striker and is hit whatever the facing.</summary>
	const float DownwardStrikeUnderRadiusMeters = 0.75f;
	/// <summary>How far below the feet a victim may stand (landing on someone's head) and above them.</summary>
	const float DownwardStrikeBelowMeters = 2.5f;
	const float DownwardStrikeAboveMeters = 1.5f;
	/// <summary>The stagger a landed Downward Strike leaves (Mark 2026-12-02: "2s of slow attack").</summary>
	const float DownwardStrikeStaggerSeconds = 2f;

	// Owner.
	bool _ownerDownwardStrike;
	double _ownerDownwardStrikePoseAt;

	// Host.
	double _hostDownwardStrikeUntil = double.NegativeInfinity;
	float _hostDownwardStrikeRadiusMeters;
	bool _hostDownwardStrikeResolving;

	/// <summary>Host: a Downward Strike dive this host accepted is still in the air.</summary>
	bool HostDownwardStrikeDiving => Time.NowDouble < _hostDownwardStrikeUntil;

	/// <summary>Owner: free to start a Downward Strike — a melee weapon in hand, unbroken, nothing swinging or locked.</summary>
	public bool OwnerCanBeginDownwardStrike()
	{
		if ( !IsLocalCombatDriver() || _ownerDownwardStrike || IsHandsOffCombat || IsAttackLocked )
			return false;

		if ( Components.Get<PlayerEquippedItem>() is not { } equipped || !equipped.HasAction( EquippedItemActions.PrimaryMelee )
		     || IsActiveMainHandBroken() )
			return false;

		if ( _ownerSwingTracking || IsBlockPreventingAttack() )
			return false;

		return Components.Get<PlayerAnimation>() is not { IsMeleeSwingAnimBusy: true };
	}

	/// <summary>Owner: the dive started — cock the overhead and hold it (the host shows the same to everyone else).</summary>
	public void OwnerBeginDownwardStrike()
	{
		_ownerDownwardStrike = true;
		OwnerCockDownwardStrike();
	}

	/// <summary>Owner, every dive frame (from movement): keep the held overhead up however long the dive lasts.</summary>
	public void OwnerTickDownwardStrike()
	{
		if ( _ownerDownwardStrike && Time.NowDouble >= _ownerDownwardStrikePoseAt + DownwardStrikePoseRefreshSeconds )
			OwnerCockDownwardStrike();
	}

	void OwnerCockDownwardStrike()
	{
		_ownerDownwardStrikePoseAt = Time.NowDouble;
		Components.Get<PlayerAnimation>()?.PlayMeleeSwingAttack( MeleeAttackTypes.Forward, broadcastFromHost: false,
			PlayerAnimation.StrikeOnCueAfter( DownwardStrikeCockSeconds ) );
	}

	/// <summary>Owner: the dive ended — on the ground the overhead strikes and the host resolves the hit; in the air it is dropped.</summary>
	public void OwnerEndDownwardStrike( bool landed, string reason )
	{
		if ( !_ownerDownwardStrike )
			return;

		_ownerDownwardStrike = false;
		var animation = Components.Get<PlayerAnimation>();
		if ( landed )
			animation?.PlayMeleeSwingAttack( MeleeAttackTypes.Forward, broadcastFromHost: false, windupRemainingSeconds: 0f );
		else
			animation?.AbortMeleeAttackAnimClip( $"downward strike cancelled ({reason})" );

		LogMeleePhasePulse( "Downward strike", landed ? "landed" : $"cancelled: {reason}" );

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			HostEndDownwardStrike( landed );
		else
			RpcHostEndDownwardStrike( landed );
	}

	[Rpc.Host]
	void RpcHostEndDownwardStrike( bool landed )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostEndDownwardStrike( landed );
	}

	/// <summary>
	/// Host, from <see cref="PlayerAugments"/> once its own cooldown clock let the activation through: accept the dive when
	/// the pawn can swing a melee weapon, and show the held overhead to everyone but the owner.
	/// </summary>
	internal void HostBeginDownwardStrike( AugmentDefinition def )
	{
		if ( def is null || !IsServerSideForMeleeAuthority() )
			return;

		var weaponId = ResolveEquippedMainHandId();
		if ( !EquipmentCatalog.HasAction( weaponId, EquippedItemActions.PrimaryMelee ) || IsActiveMainHandBroken()
		     || ServerHasActiveMeleeAttackAction || IsCombatActionLocked )
			return;

		var timeout = def.EffectSeconds > 0f ? def.EffectSeconds : 3f;
		_hostDownwardStrikeUntil = Time.NowDouble + timeout + DownwardStrikeHostSlackSeconds;
		_hostDownwardStrikeRadiusMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : DownwardStrikeDefaultRadiusMeters;
		PartyRaidDirector.HostNoteAttack( GameObject );

		Components.Get<PlayerAnimation>()?.PlayMeleeSwingAttack( MeleeAttackTypes.Forward, broadcastFromHost: true,
			PlayerAnimation.StrikeOnCueAfter( DownwardStrikeCockSeconds ), applyLocally: !IsLocalCombatDriver() );
		HostPublishHeavyHold();
	}

	/// <summary>Host: the owner's dive ended. Only a dive this host accepted and that has not run out counts — once.</summary>
	void HostEndDownwardStrike( bool landed )
	{
		if ( !IsServerSideForMeleeAuthority() || !HostDownwardStrikeDiving )
			return;

		_hostDownwardStrikeUntil = double.NegativeInfinity;
		HostPublishHeavyHold();

		var animation = Components.Get<PlayerAnimation>();
		if ( !landed )
		{
			if ( !IsLocalCombatDriver() )
				animation?.AbortMeleeAttackAnimClip( "downward strike cancelled" );
			return;
		}

		// The strike shows everywhere (the owner already struck on its own clock).
		animation?.PlayMeleeSwingAttack( MeleeAttackTypes.Forward, broadcastFromHost: true, windupRemainingSeconds: 0f,
			applyLocally: !IsLocalCombatDriver() );

		_hostDownwardStrikeResolving = true;
		try
		{
			HostLandDownwardStrike();
		}
		finally
		{
			_hostDownwardStrikeResolving = false;
		}
	}

	/// <summary>Host, every tick: a dive whose landing never reported lets go of its held pose.</summary>
	void HostTickDownwardStrike()
	{
		if ( _hostDownwardStrikeUntil > double.NegativeInfinity && !HostDownwardStrikeDiving )
		{
			_hostDownwardStrikeUntil = double.NegativeInfinity;
			HostPublishHeavyHold();
		}
	}

	/// <summary>Host: the slam — every player / creature in the area takes a heavy overhead (or blocks it).</summary>
	void HostLandDownwardStrike()
	{
		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		// Pawn distances: BodyHeight 72 ≈ 1.8 m (CLAUDE.md meters table) — converted once, here.
		var upm = GetPawnUnitsPerMeter();
		var radius = Math.Max( 0.5f, _hostDownwardStrikeRadiusMeters ) * upm;
		var under = DownwardStrikeUnderRadiusMeters * upm;
		var below = DownwardStrikeBelowMeters * upm;
		var above = DownwardStrikeAboveMeters * upm;
		var feet = GameObject.WorldPosition;
		var forward = GetServerPunchForward();
		var head = feet + Vector3.Up * (1.8f * upm);

		var box = new BBox( feet - new Vector3( radius, radius, below ), feet + new Vector3( radius, radius, above + 1.8f * upm ) );
		var seen = new HashSet<Guid>();
		var damage = GetMeleeDamage( isHeavy: true );
		var stun = GetMeleeWeaponTimings().HeavyHitStunSeconds;
		var thickness = Math.Max( 2f, MeleeHitVolumeThickness );
		var anyHit = false;
		var struck = 0;

		foreach ( var go in scene.FindInPhysics( box ) )
		{
			if ( go is null || !go.IsValid() || CombatAuthority.IsGameObjectUnderHierarchy( GameObject, go ) )
				continue;

			if ( !CombatAuthority.TryFindDamageable( go, out var receiver ) || receiver is not DamageReceiver dmg )
				continue;

			if ( !IsDownwardStrikeVictim( dmg ) || !CombatAuthority.MayApplyMeleeDamageFromAttackerToReceiver( GameObject, dmg )
			     || !CombatAuthority.IsDamageVictimAlive( dmg ) )
				continue;

			if ( !seen.Add( CombatAuthority.ResolveMeleeVictimDedupId( dmg ) ) )
				continue;

			var victimRoot = dmg.GameObject.Root ?? dmg.GameObject;
			var offset = victimRoot.WorldPosition - feet;
			if ( offset.z < -below || offset.z > above )
				continue;

			var flat = offset.WithZ( 0f );
			var dist = flat.Length;
			if ( dist > radius )
				continue;

			// "2m in front of the player": the front half — anyone under the feet counts whatever the facing.
			if ( dist > under && Vector3.Dot( flat / dist, forward ) < 0f )
				continue;

			anyHit = true;
			struck++;
			var hitPos = victimRoot.WorldPosition + Vector3.Up * (0.9f * upm);

			if ( MeleeAttackResolution.TryGetBlockOutcome( GameObject, dmg, hitPos, MeleeAttackTypes.Forward, SwingDirs.Up,
				     head, hitPos, thickness, out var blockOutcome, out var blockingCombat, out _ ) )
			{
				blockingCombat?.NotifyAuthoritativeMeleeBlockIntercepted();
				blockingCombat?.ServerApplyBlockOutcome( in blockOutcome, this, hitPos );
				HostReportDamageInfo( blockOutcome.HealthDamage, 1f, heavy: true, blocked: true, blockOutcome.WasChambered );
				Log.Info( $"[DownwardStrike] {GameObject.Name}: blocked by {victimRoot.Name} ({blockOutcome.OutcomeId})" );
				continue;
			}

			// The special's blade makes the body go limp where it meets it and pushes it on into the ground (RagdollWeaponPush,
			// T-029). An AI body is armed before the damage so a killing blow keeps its corpse; a player only when the blow
			// leaves it standing (a death respawns the pawn at once).
			var isPlayer = CombatAuthority.ResolvePlayerVitalsForDamageReceiver( dmg ) is not null;
			if ( !isPlayer )
				EntityRagdoll.HostArmWeaponPush( victimRoot, this, MeleeAttackTypes.Forward );

			float dealt;
			using ( PlaytestLog.Kind( "downward_strike" ) )
				dealt = dmg.TakeDamage( damage, this );
			ApplyMeleeStunToVictim( dmg, stun, DownwardStrikeStaggerSeconds );
			HostReportDamageInfo( dealt, 1f, heavy: true, blocked: false, chambered: false );
			if ( isPlayer && CombatAuthority.IsDamageVictimAlive( dmg ) )
				EntityRagdoll.HostArmWeaponPush( victimRoot, this, MeleeAttackTypes.Forward );

			ServerBroadcastCombatCue( isPlayer ? CombatAudioCue.HitPlayer : CombatAudioCue.HitOther, hitPos );
			Log.Info( $"[DownwardStrike] {GameObject.Name}: hit {victimRoot.Name} for {dealt:0.#} (heavy, stun {stun:0.##}s, stagger {DownwardStrikeStaggerSeconds:0.#}s)" );
		}

		// Durability only when the slam did something (CLAUDE.md: tools lose durability only when the action worked).
		if ( anyHit )
			HostAddWearToActiveMainHand();

		LogMeleePhasePulse( "Downward strike", $"slam radius={_hostDownwardStrikeRadiusMeters:0.#}m struck={struck}" );
	}

	/// <summary>Players and creatures — not trees, rocks, build pieces or props.</summary>
	static bool IsDownwardStrikeVictim( DamageReceiver dmg )
	{
		if ( CombatAuthority.ResolvePlayerVitalsForDamageReceiver( dmg ) is not null )
			return true;

		var root = dmg.GameObject.Root ?? dmg.GameObject;
		return root.Components.Get<EntityBrain>( FindMode.EverythingInSelfAndDescendants ) is not null
		       || root.Components.Get<AnimalBrain>( FindMode.EverythingInSelfAndDescendants ) is not null;
	}
}
