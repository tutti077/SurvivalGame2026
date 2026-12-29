using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Movement of the downed state (PlayerVitals.Downed.cs; Mark 2026-12-28: players at 0 health are "downed into a crawling
/// state" and can be "carried if players have others"):
/// <list type="bullet">
/// <item>Downed (owner): crouched the whole time (the Duck action is held for it, so the camera sits low), moving at
/// <see cref="DownedTuning.CrawlSpeedMeters"/>, no jump or sprint, the rope and the wingsuit let go. No crawl clip exists
/// yet, so the crouch walk is the crawl.</item>
/// <item>Carried (owner): the controller is stopped as for a ragdoll (<see cref="OwnerBeginRagdollFreeze"/>: no input,
/// colliders off, root keyframed) and the root rides on the carrier's; put down, the pawn is set down beside them. Every
/// other machine switches the carried pawn's collider off too, so the carrier never walks into it.
/// PlayerAnimation.Downed.cs lays the body over the carrier's shoulder.</item>
/// <item>Carrying (owner): <see cref="DownedTuning.CarrySpeedScale"/> of the walk speed and no sprint.</item>
/// </list>
/// </summary>
public sealed partial class PlayerMovement
{
	bool _downedDuckHeld;
	double _downedDuckRearmAt;
	bool _downedDuckedSpeedSaved;
	float _downedSavedDuckedSpeed;
	bool _carriedFrozen;
	Vector3 _carriedLastCarrierPos;
	Rotation _carriedLastCarrierRot = Rotation.Identity;
	GameObject _carriedProxyColliderObject;
	/// <summary>Died while carried: the respawn has placed the pawn, so the carry is ignored until the host's release arrives.</summary>
	bool _carriedIgnoreUntilReleased;

	bool IsDownedCrawling => _vitals is { IsDowned: true, IsCarried: false };

	/// <summary>This pawn carries a downed player: slower, no sprint.</summary>
	public bool IsCarryingDowned => _vitals is { IsCarrying: true };

	/// <summary>The walk-speed share while carrying (1 otherwise).</summary>
	float CarryDownedSpeedScale()
	{
		if ( !IsCarryingDowned )
			return 1f;
		// Gurney (PlayerAugments.Downed.cs): the sheet's "run speed should be decreased by 25%".
		if ( ResolveAugments() is { } augments && augments.TryGetGurney( out var gurney ) )
			return Math.Clamp( gurney.EffectScale, 0.1f, 1f );
		return Math.Clamp( DownedTuning.Current.CarrySpeedScale, 0.1f, 1f );
	}

	/// <summary>Gurney: the grapple reels in slower while a downed player rides on the shoulder ("grapple should feel slower").</summary>
	float GurneyReelScale() =>
		IsCarryingDowned && ResolveAugments() is { } augments && augments.TryGetGurney( out var gurney )
			? Math.Clamp( gurney.EffectScale, 0.1f, 1f )
			: 1f;

	/// <summary>Owner input while downed (not carried): crouched, no jump / sprint / rope / wingsuit. True = nothing else runs.</summary>
	bool PreInputDowned()
	{
		if ( !IsDownedCrawling )
		{
			ReleaseDownedDuck();
			return false;
		}

		// Crouched for the whole of it: the Duck action is held (the controller and the camera read it as a key).
		var now = RealTime.GlobalNow;
		if ( !_downedDuckHeld || now >= _downedDuckRearmAt )
		{
			GameInput.Simulate( "Duck", 0.5f );
			_downedDuckHeld = true;
			_downedDuckRearmAt = now + 0.25;
		}

		ClearActionIfPressed( JumpInputAction );
		if ( !string.IsNullOrWhiteSpace( SprintInputAction ) )
			ClearActionIfPressed( SprintInputAction );
		if ( GrappleAttached )
			DetachGrappleForHitReaction();
		if ( WingsuitDeployed )
			StowWingsuit( keepMomentum: false );

		ApplyBlockedSprintRunSpeedOverride();
		return true;
	}

	void ReleaseDownedDuck()
	{
		if ( !_downedDuckHeld )
			return;
		_downedDuckHeld = false;
		GameInput.StopSimulating( "Duck" );
	}

	/// <summary>
	/// From <see cref="ApplyBlockedSprintRunSpeedOverride"/>: downed, the walk, run and crouch speeds are all the crawl.
	/// True = the crawl is set (nothing else may change the speeds). The crouch speed is put back once they are up.
	/// </summary>
	bool ApplyDownedCrawlSpeed()
	{
		_controller ??= Components.Get<PlayerController>();
		if ( _controller is null || !_controller.IsValid() )
			return false;

		if ( !IsDownedCrawling )
		{
			if ( _downedDuckedSpeedSaved )
			{
				_downedDuckedSpeedSaved = false;
				_controller.DuckedSpeed = _downedSavedDuckedSpeed;
			}
			return false;
		}

		// Any mute / melee slow snapshot from before going down is dropped first, so it never restores over the crawl.
		RestoreBlockedSprintRunSpeed();
		if ( !_downedDuckedSpeedSaved )
		{
			_downedDuckedSpeedSaved = true;
			_downedSavedDuckedSpeed = _controller.DuckedSpeed;
		}

		var crawl = Math.Max( 0.1f, DownedTuning.Current.CrawlSpeedMeters ) * Math.Max( 1f, _controller.BodyHeight ) / 1.8f;
		_controller.WalkSpeed = crawl;
		_controller.RunSpeed = crawl;
		_controller.DuckedSpeed = crawl;
		return true;
	}

	/// <summary>Owner, every frame: ride on the carrier while carried; set down beside them when let go.</summary>
	void TickCarriedOwner()
	{
		var carried = _vitals is { IsCarried: true };
		if ( !carried )
			_carriedIgnoreUntilReleased = false;
		if ( _carriedIgnoreUntilReleased )
			return;
		var carrier = carried ? _vitals.Carrier : null;
		if ( carried && carrier is not null && carrier.IsValid() )
		{
			if ( !_carriedFrozen )
			{
				_carriedFrozen = true;
				ReleaseDownedDuck();
				OwnerBeginRagdollFreeze();
			}

			_carriedLastCarrierPos = carrier.WorldPosition;
			_carriedLastCarrierRot = Rotation.FromYaw( carrier.WorldRotation.Yaw() );
			WorldPosition = _carriedLastCarrierPos;
			var body = _controller?.Body;
			if ( body is not null && body.IsValid() && body.MotionEnabled )
				body.MotionEnabled = false;
			return;
		}

		if ( !_carriedFrozen )
			return;

		// Put down (or the carrier is gone): on the ground beside where the carrier stood, then the controller again.
		_carriedFrozen = false;
		var side = _carriedLastCarrierPos + _carriedLastCarrierRot.Right * TerrainWorldUnits.MetersToEngine( 0.8f );
		var from = side + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );
		var ground = Scene.Trace.Ray( from, from + Vector3.Down * TerrainWorldUnits.MetersToEngine( 3f ) )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger", "worlddrop" )
			.Run();
		WorldPosition = ground.Hit ? ground.HitPosition : _carriedLastCarrierPos;
		Transform.ClearInterpolation();
		OwnerEndRagdollFreeze();
	}

	/// <summary>
	/// Every machine, from the death respawn (<see cref="PlayerVitals"/>): a pawn that died on a carrier's shoulder stops
	/// riding before the respawn places it, and is not set down beside the carrier when the release arrives.
	/// </summary>
	internal void EndCarriedForRespawn()
	{
		if ( IsProxy )
			return;

		_carriedIgnoreUntilReleased = _vitals is { IsCarried: true } || _carriedFrozen;
		if ( !_carriedFrozen )
			return;
		_carriedFrozen = false;
		OwnerEndRagdollFreeze();
	}

	/// <summary>Every machine but the owner's: a carried pawn's collider is off, so the carrier never walks into it.</summary>
	void TickCarriedProxyCollider()
	{
		if ( !IsProxy )
			return;

		var carried = _vitals is { IsCarried: true };
		if ( carried )
		{
			_controller ??= Components.Get<PlayerController>();
			var colliderObject = _controller?.ColliderObject;
			if ( colliderObject is { IsValid: true, Enabled: true } )
			{
				_carriedProxyColliderObject = colliderObject;
				colliderObject.Enabled = false;
			}
			return;
		}

		if ( _carriedProxyColliderObject is { IsValid: true } )
			_carriedProxyColliderObject.Enabled = true;
		_carriedProxyColliderObject = null;
	}
}
