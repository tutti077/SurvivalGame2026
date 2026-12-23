using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Charge! augment, host half (Arm / Shoulders trigger, Mark 2026-12-23 AugmentProg: "charge forward for 3s knocking
/// anything medium size or smaller over"). The owner runs the charge (<c>PlayerMovement.Charge.cs</c>); the host, once it
/// has accepted the activation on its own cooldown clock (<see cref="HostApplyEffect"/>), watches the charging pawn for the
/// charge's length and knocks over every creature it reaches whose trap size is <see cref="TrapSize.Small"/> - the
/// project's only size band at or under "medium": players, scavs, howlers, patrol bots, foxes, deer and the like. Large
/// ones (bears, bonebacks) are not knocked over and stop the charge on the owner; size None (birds, fish) are ignored.
/// <para>
/// "Knocked over" is the body's ragdoll where it has one (scavs and bosses: <see cref="EntityRagdoll.HostKnockDown"/>;
/// players: <see cref="PlayerAnimation.HostKnockDown"/>, which a pawn drawn as the project's own player model still
/// refuses) and otherwise the Sonic Burst pin: the <c>snared</c> status plus a brain stun for
/// <see cref="ChargeKnockDownSeconds"/> (animals have no physics bodies to ragdoll). Mark named no damage, so the charge
/// deals none.
/// </para>
/// </summary>
public sealed partial class PlayerAugments
{
	/// <summary>Seconds a creature without a ragdoll stays down after a charge hits it.</summary>
	public const float ChargeKnockDownSeconds = 2f;
	/// <summary>Host polls per second while a charge runs.</summary>
	const float ChargeHostPollHz = 20f;
	/// <summary>The host keeps watching this long past the charge's own length (the owner's pawn reaches it a little late).</summary>
	const float ChargeHostGraceSeconds = 0.3f;
	/// <summary>Half the width of the swept lane beside the charge's line, in meters (the pawn's shoulders plus a creature's flank).</summary>
	const float ChargeLaneHalfWidthMeters = 0.75f;
	/// <summary>How far a creature may stand above or below the charging pawn's feet and still be reached.</summary>
	const float ChargeHeightReachMeters = 1.6f;

	/// <summary>One creature in the charge's path (<see cref="CollectChargeContacts"/>).</summary>
	public readonly struct ChargeContact
	{
		public GameObject Root { get; init; }
		public bool IsPlayer { get; init; }
		public TrapSize Size { get; init; }
	}

	double _hostChargeUntil;
	double _hostChargeNextPollAt;
	Vector3 _hostChargeDir;
	float _hostChargeReachMeters;
	float _hostChargeSpeedMeters;
	bool _hostChargeConnected;
	readonly HashSet<GameObject> _hostChargeKnocked = new();
	readonly List<ChargeContact> _hostChargeContacts = new();

	/// <summary>
	/// Every living creature or other player standing in the lane ahead of <paramref name="origin"/> along the level
	/// <paramref name="dir"/>: from the pawn's middle to <paramref name="reachMeters"/> past its front, within
	/// <see cref="ChargeLaneHalfWidthMeters"/> of the line. Owner and host share it so both agree on a hit.
	/// </summary>
	public static void CollectChargeContacts( Scene scene, GameObject self, Vector3 origin, Vector3 dir, float reachMeters, List<ChargeContact> into )
	{
		if ( scene is null || !scene.IsValid() )
			return;

		var flatDir = dir.WithZ( 0f );
		if ( flatDir.LengthSquared < 1e-6f )
			return;
		flatDir = flatDir.Normal;

		var unitsPerMeter = TerrainWorldUnits.MetersToEngine( 1f );
		// The pawn's own half depth (0.35 m) plus the augment's reach.
		var reach = (0.35f + Math.Max( 0.1f, reachMeters )) * unitsPerMeter;
		var lane = ChargeLaneHalfWidthMeters * unitsPerMeter;
		var height = ChargeHeightReachMeters * unitsPerMeter;

		void Consider( GameObject start )
		{
			if ( start is null || !start.IsValid() || start == self || start.Root == self )
				return;
			if ( !BearTrap.TryResolveVictimRoot( start, out var root, out var isPlayer, out var size ) || root == self )
				return;
			if ( isPlayer ? root.Components.Get<PlayerVitals>() is { CurrentHealth: <= 0.001f } : root.Components.Get<EntityVitals>() is { IsDead: true } )
				return;

			var offset = root.WorldPosition - origin;
			if ( MathF.Abs( offset.z ) > height )
				return;

			var flat = offset.WithZ( 0f );
			var along = Vector3.Dot( flat, flatDir );
			if ( along < 0f || along > reach )
				return;
			if ( (flat - flatDir * along).Length > lane )
				return;

			into.Add( new ChargeContact { Root = root, IsPlayer = isPlayer, Size = size } );
		}

		foreach ( var locomotion in scene.GetAllComponents<EntityLocomotion>() )
			Consider( locomotion?.GameObject );
		foreach ( var movement in scene.GetAllComponents<PlayerMovement>() )
			Consider( movement?.GameObject );
	}

	/// <summary>Host: a charge was accepted (cooldown already spent in <see cref="HostApplyEffect"/>); watch the pawn for its length.</summary>
	void HostBeginCharge( AugmentDefinition def )
	{
		var controller = Components.Get<PlayerController>();
		var yaw = controller is not null && controller.IsValid() ? controller.EyeAngles.yaw : GameObject.WorldRotation.Yaw();
		_hostChargeDir = Rotation.FromYaw( yaw ).Forward.WithZ( 0f ).Normal;
		_hostChargeReachMeters = Math.Max( 0.3f, def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 1f );
		_hostChargeSpeedMeters = def.EffectScale > 1f ? def.EffectScale : 9f;
		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 3f;
		_hostChargeUntil = Time.NowDouble + seconds + ChargeHostGraceSeconds;
		_hostChargeNextPollAt = 0;
		_hostChargeConnected = false;
		_hostChargeKnocked.Clear();
	}

	/// <summary>Host, every frame: while a charge runs, knock over whatever Small creature the pawn reaches (once each).</summary>
	void TickChargeHost()
	{
		var now = Time.NowDouble;
		if ( now >= _hostChargeUntil || now < _hostChargeNextPollAt )
			return;

		_hostChargeNextPollAt = now + 1.0 / ChargeHostPollHz;
		_hostChargeContacts.Clear();
		CollectChargeContacts( Scene, GameObject, GameObject.WorldPosition, _hostChargeDir, _hostChargeReachMeters, _hostChargeContacts );
		for ( var i = 0; i < _hostChargeContacts.Count; i++ )
		{
			var contact = _hostChargeContacts[i];
			if ( contact.Size == TrapSize.None )
				continue;

			if ( contact.Size == TrapSize.Large )
			{
				// Too big to knock over: the owner stops its charge against it; the host stops watching too.
				_hostChargeUntil = now;
				HostNoteChargeConnected();
				return;
			}

			if ( !_hostChargeKnocked.Add( contact.Root ) )
				continue;

			HostKnockOverFromCharge( contact );
			HostNoteChargeConnected();
		}
	}

	void HostKnockOverFromCharge( ChargeContact contact )
	{
		var root = contact.Root;
		var unitsPerMeter = TerrainWorldUnits.MetersToEngine( 1f );
		// The bones take the charge's own speed, a little upward, at chest height.
		var push = (_hostChargeDir * _hostChargeSpeedMeters + Vector3.Up * (_hostChargeSpeedMeters * 0.3f)) * unitsPerMeter;
		var point = root.WorldPosition + Vector3.Up * (1.1f * unitsPerMeter);

		var knocked = false;
		if ( contact.IsPlayer )
		{
			var animation = root.Components.Get<PlayerAnimation>();
			if ( animation is not null && animation.HostTakeHeavyImpactCooldown( Time.NowDouble ) )
				knocked = animation.HostKnockDown( push, point );
		}
		else if ( root.Components.Get<EntityRagdoll>() is { } ragdoll )
		{
			ragdoll.HostKnockDown( push, point );
			knocked = ragdoll.IsDown;
		}

		if ( !knocked && !contact.IsPlayer )
		{
			// No ragdoll (animals), or the ragdoll cap was full: pinned where it stands, like a Sonic Burst.
			StatusEffects.HostApply( root, StatusEffectCatalog.SnaredId, this, ChargeKnockDownSeconds, quiet: true );
			root.Components.Get<EntityBrain>()?.HostStun( ChargeKnockDownSeconds );
		}

		Log.Info( $"[Augments] Charge!: {GameObject.Name} knocked over {root.Name}{(knocked ? " (ragdoll)" : " (pinned)")}" );
	}

	void HostNoteChargeConnected()
	{
		if ( _hostChargeConnected )
			return;

		_hostChargeConnected = true;
		if ( GameObject.Network is { Active: true, Owner: { } owner } && !ConnectionIdentity.SameClient( owner, Connection.Local ) )
			RpcOwnerChargeConnected();
		else
			Components.Get<PlayerMovement>()?.OwnerNoteChargeConnected();
	}

	[Rpc.Owner( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcOwnerChargeConnected() => Components.Get<PlayerMovement>()?.OwnerNoteChargeConnected();
}
