using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The player's ragdoll on big hits (Mark 2026-12-02: "Players should ragdoll too, the camera should remain untouched and
/// just show our player model rag dolling"; the hits are T-029's: a vehicle, a falling tree, the Downward Strike).
/// <list type="bullet">
/// <item>The host decides the hit (<see cref="EntityRagdoll.HostHeavyImpact"/>, the Downward Strike landing) and tells the
/// pawn's owner. The owner simulates the bones - a <see cref="ModelPhysics"/> on the Body, authored disabled on basicplayer -
/// and the engine streams them to everyone else, who only switch their copy on and off (<see cref="RpcSetRagdolled"/>).</item>
/// <item>The camera is not touched: <see cref="PlayerMovement"/> stops the controller and keeps the root on the ground under the
/// limp pelvis, so the controller's own camera keeps framing the body (<c>PlayerMovement.Ragdoll.cs</c>).</item>
/// <item>While limp every animation pass here stands down (they would clear the bone overrides the ragdoll writes, and
/// <c>LookAim</c>, which drives the graph in place of the controller's animator pass, would turn the Body). Combat is
/// locked.</item>
/// <item>After <see cref="RagdollDownSeconds"/> the body snaps back to its animated pose where it lies; a death respawns
/// the pawn as always and ends the ragdoll there (<see cref="EndRagdollForRespawn"/>).</item>
/// <item>The Downward Strike: the body goes limp when the striker's blade path reaches it and is pushed along by the blade
/// (<see cref="RagdollWeaponPush"/>, on the owner).</item>
/// </list>
/// </summary>
public sealed partial class PlayerAnimation
{
	/// <summary>The Body's ragdoll, authored disabled (Model = the body model, Renderer = the Body renderer).</summary>
	[Property, Group( "Ragdoll" ), Title( "Ragdoll physics" )]
	public ModelPhysics RagdollPhysics { get; set; }

	[Property, Group( "Ragdoll" ), Title( "Down (s)" ), Range( 0.5f, 10f ), Step( 0.1f )]
	public float RagdollDownSeconds { get; set; } = 3f;

	/// <summary>Every machine: the body is limp (from the owner's broadcast).</summary>
	public bool IsRagdolled { get; private set; }

	double _hostLastHeavyImpactAt = double.NegativeInfinity;
	double _ragdollUntil;
	readonly RagdollWeaponPush _ragdollPush = new();
	bool _ragdollLocalApplied;

	bool IsRagdollOwner => !IsProxy;

	/// <summary>Host: one heavy impact per <see cref="EntityRagdoll.ImpactCooldownSeconds"/>; true takes the slot.</summary>
	internal bool HostTakeHeavyImpactCooldown( double now )
	{
		if ( now < _hostLastHeavyImpactAt + EntityRagdoll.ImpactCooldownSeconds )
			return false;
		_hostLastHeavyImpactAt = now;
		return true;
	}

	/// <summary>Host: knock this pawn down with <paramref name="velocity"/> (engine units) on the bones near <paramref name="point"/>.</summary>
	internal bool HostKnockDown( Vector3 velocity, Vector3 point )
	{
		if ( RagdollPhysics is null || (Networking.IsActive && !Networking.IsHost) )
			return false;
		RpcOwnerKnockDown( velocity, point );
		return true;
	}

	/// <summary>Host, from the Downward Strike's landing: limp when <paramref name="striker"/>'s blade reaches the body, then pushed.</summary>
	internal bool HostArmWeaponPush( PlayerCombat striker, byte attackType )
	{
		if ( RagdollPhysics is null || striker is null || !striker.IsValid() || (Networking.IsActive && !Networking.IsHost) )
			return false;
		_hostLastHeavyImpactAt = Time.NowDouble;
		RpcOwnerArmWeaponPush( striker.GameObject.Id, attackType );
		return true;
	}

	[Rpc.Owner( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcOwnerKnockDown( Vector3 velocity, Vector3 point ) => OwnerKnockDown( velocity, point );

	[Rpc.Owner( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcOwnerArmWeaponPush( Guid strikerId, byte attackType )
	{
		var striker = Scene.Directory.FindByGuid( strikerId )?.Components.Get<PlayerCombat>();
		if ( striker is null || !striker.IsValid() || !OwnerCanRagdoll() && !IsRagdolled )
			return;
		_ragdollPush.Arm( striker, attackType, Time.NowDouble );
	}

	bool OwnerCanRagdoll() =>
		RagdollPhysics is not null && RagdollPhysics.IsValid()
		&& !DrawsOwnModel
		&& Components.Get<PlayerMovement>() is not { CanBeRagdolled: false }
		&& Components.Get<PlayerVitals>() is not { CurrentHealth: <= 0.001f };

	/// <summary>
	/// The pawn is drawn as the project's own player model (<c>PlayerAnimation.OwnModel.cs</c>), not the engine body. The
	/// ragdoll only moves the engine body, which is hidden, while the own model keeps its standing pose: a big hit stopped
	/// the controller for <see cref="RagdollDownSeconds"/> with the visible body standing still (Mark's playtest notes,
	/// 2026-12-17: "I got hit by a tree and my player was just kinda frozen"). Until the own model has a ragdoll of its
	/// own, such a pawn takes the hit's damage and is not knocked down.
	/// </summary>
	bool DrawsOwnModel => _ownIsFeral == false && _ownModelObject.IsValid();

	/// <summary>Owner: go limp now (or, already limp, take the extra hit and stay down longer).</summary>
	bool OwnerKnockDown( Vector3 velocity, Vector3 point )
	{
		if ( !IsRagdollOwner )
			return false;

		if ( IsRagdolled )
		{
			_ragdollUntil = Math.Max( _ragdollUntil, Time.NowDouble + Math.Max( 0.5f, RagdollDownSeconds ) );
			RagdollWeaponPush.AddImpactVelocity( RagdollPhysics, velocity, point );
			return true;
		}

		if ( !OwnerCanRagdoll() )
			return false;

		_ragdollUntil = Time.NowDouble + Math.Max( 0.5f, RagdollDownSeconds );
		Components.Get<PlayerMovement>()?.OwnerBeginRagdollFreeze();
		ApplyRagdolledLocal( true );
		RagdollWeaponPush.BeginPhysics( RagdollPhysics );
		RagdollWeaponPush.AddImpactVelocity( RagdollPhysics, velocity, point );
		if ( GameObject.Network is { Active: true } )
			RpcSetRagdolled( true );
		return true;
	}

	/// <summary>Owner: stand back up where the root is (the ground under the pelvis).</summary>
	void OwnerGetUp()
	{
		_ragdollPush.Clear();
		if ( !IsRagdolled )
			return;

		RagdollWeaponPush.EndPhysics( RagdollPhysics );
		Components.Get<PlayerMovement>()?.OwnerEndRagdollFreeze();
		ApplyRagdolledLocal( false );
		if ( GameObject.Network is { Active: true } )
			RpcSetRagdolled( false );
	}

	/// <summary>Every machine, from the respawn after a death: the body stands up at the spawn.</summary>
	internal void EndRagdollForRespawn()
	{
		if ( IsRagdollOwner )
			OwnerGetUp();
	}

	/// <summary>The owner tells everyone else: a proxy turns its copy of the bones on / off (the engine streams them).</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly | NetFlags.Reliable )]
	void RpcSetRagdolled( bool down )
	{
		if ( !IsProxy )
			return;

		ApplyRagdolledLocal( down );
		if ( RagdollPhysics is null || !RagdollPhysics.IsValid() )
			return;
		if ( down )
		{
			RagdollPhysics.IgnoreRoot = true;
			RagdollPhysics.Enabled = true;
		}
		else
			RagdollWeaponPush.EndPhysics( RagdollPhysics );
	}

	/// <summary>Every machine: the presentation side of limp / standing.</summary>
	void ApplyRagdolledLocal( bool down )
	{
		if ( _ragdollLocalApplied == down )
			return;
		_ragdollLocalApplied = down;
		IsRagdolled = down;
		// limp bones: other pawns walk through and push them (RagdollWalkPush)
		RagdollWalkPush.SetTagged( RagdollPhysics, down );
		_ragdollWalkTaggedBones = 0;
		_ragdollWalkPush.Clear();

		if ( down )
		{
			ClearMeleeTwoHandHold();
			// First person: the arms renderer would hang in front of the camera; the body itself is what falls.
			if ( _firstPersonShown )
			{
				_firstPersonShown = false;
				DestroyFirstPersonArms();
				if ( ResolveBody() is { } body && body.IsValid() )
					SetBodyShadowOnly( body, false );
			}
			return;
		}

		// Back to the animated pose on the spot: locomotion graph, held weapon, the body facing the look.
		ClearHitReactionPose();
		if ( ResolveBody() is { } standing && standing.IsValid() && standing.GameObject != GameObject
		     && Components.Get<PlayerController>() is { } controller )
			standing.GameObject.WorldRotation = Rotation.FromYaw( controller.EyeAngles.yaw );
	}

	/// <summary>
	/// OnUpdate / OnPreRender while limp, instead of every other pose pass: those clear and rewrite bone overrides, which
	/// would stand the ragdoll back up for a frame. The owner eases the root onto the ground under the pelvis.
	/// </summary>
	void TickRagdollPresentation( bool fromUpdate )
	{
		if ( fromUpdate && RagdollPhysics is not null && RagdollPhysics.IsValid() )
			RagdollWalkPush.EnsureTagged( RagdollPhysics, ref _ragdollWalkTaggedBones );

		if ( !fromUpdate || !IsRagdollOwner || RagdollPhysics is null || !RagdollPhysics.IsValid() )
			return;

		Components.Get<PlayerMovement>()?.OwnerFollowRagdoll( EntityRagdoll.GroundUnderPelvis( RagdollPhysics, GameObject ), Time.Delta );
	}

	protected override void OnFixedUpdate()
	{
		if ( !IsRagdollOwner )
			return;

		var now = Time.NowDouble;
		if ( _ragdollPush.IsArmed )
			_ragdollPush.Tick( now, Scene.FixedDelta, RagdollPhysics, IsRagdolled, GameObject.WorldPosition,
				( v, p ) => OwnerKnockDown( v, p ) );

		// other pawns walking into the limp body push it (Mark 2026-12-29; the owner simulates the bones)
		if ( IsRagdolled )
			_ragdollWalkPush.Tick( RagdollPhysics, Scene.FixedDelta );

		if ( IsRagdolled && now >= _ragdollUntil && !_ragdollPush.IsArmed )
			OwnerGetUp();
	}

	readonly RagdollWalkPush _ragdollWalkPush = new();
	int _ragdollWalkTaggedBones;
}
