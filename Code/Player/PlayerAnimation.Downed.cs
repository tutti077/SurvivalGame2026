using Sandbox;
using Sandbox.Citizen;

namespace Survival;

/// <summary>
/// The carried pose of the downed state (PlayerVitals.Downed.cs; Mark 2026-12-28: downed players can be "carried if players
/// have others"): while <see cref="PlayerVitals.IsCarried"/> the Body renderer child (and the player model on it) is laid
/// belly down across the carrier's shoulders, hips on the shoulder line, head to the carrier's right, in the graph's idle
/// stance - the way the bed lays it on a mattress (<c>PlayerAnimation.Bed.cs</c>). Only the Body child moves; the root
/// rides on the carrier's root (PlayerMovement.Downed.cs). Placed from the carrier as this machine draws them, so it
/// follows them without the network delay of the carried pawn's own transform. Ticks from OnUpdate and OnPreRender on
/// every machine, after the facing pass. There is no draped clip yet: the body lies straight.
/// The crawl itself is the crouch walk (PlayerMovement.Downed.cs holds the crouch).
/// </summary>
public sealed partial class PlayerAnimation
{
	/// <summary>The carrier's shoulder line above their feet, as a share of their body height.</summary>
	const float CarryShoulderHeightShare = 0.8f;
	/// <summary>The carried body's hips above its feet, as a share of its body height.</summary>
	const float CarryHipShare = 0.5f;

	/// <summary>The engine body as it runs under the player model (the corpse's ragdoll copies its pose, PlayerCorpse.cs).</summary>
	internal SkinnedModelRenderer CorpseSourceEngineBody => ResolveBody();

	bool _carriedPoseApplied;
	Vector3 _carriedSavedBodyLocalPosition;
	PlayerVitals _carriedVitals;

	void TickCarriedPose()
	{
		_carriedVitals ??= Components.Get<PlayerVitals>();
		var body = ResolveBody();
		var carrier = _carriedVitals is { IsCarried: true } ? _carriedVitals.Carrier : null;

		if ( carrier is not null && carrier.IsValid() && body is not null && body.IsValid() && body.GameObject != GameObject )
		{
			if ( !_carriedPoseApplied )
			{
				_carriedPoseApplied = true;
				_carriedSavedBodyLocalPosition = body.GameObject.LocalPosition;
				if ( _combatSequenceActive || !body.UseAnimGraph )
				{
					ClearCombatSequencePose();
					ForceRestoreLocomotionGraph();
				}
			}

			var carrierHeight = carrier.Components.Get<PlayerController>() is { } carrierController ? carrierController.BodyHeight : 72f;
			_seatController ??= Components.Get<PlayerController>();
			var myHeight = _seatController is not null ? _seatController.BodyHeight : 72f;

			var facing = Rotation.FromYaw( carrier.WorldRotation.Yaw() );
			var shoulder = carrier.WorldPosition + Vector3.Up * (carrierHeight * CarryShoulderHeightShare);
			// Belly down (the face looks at the ground), head toward the carrier's right.
			var rotation = Rotation.LookAt( Vector3.Down, facing.Right );
			body.GameObject.WorldPosition = shoulder - rotation.Up * (myHeight * CarryHipShare);
			body.GameObject.WorldRotation = rotation;

			if ( IsHitReactionActive )
				return;

			var helper = _animHelper;
			if ( helper is null || !helper.IsValid() )
				return;

			helper.Sitting = CitizenAnimationHelper.SittingStyle.None;
			helper.IsGrounded = true;
			helper.DuckLevel = 0f;
			helper.WithVelocity( Vector3.Zero );
			helper.WithWishVelocity( Vector3.Zero );
			helper.WithLook( rotation.Forward, 1f, 1f, 0f );
			return;
		}

		if ( !_carriedPoseApplied )
			return;

		// Put down: the Body child goes back under the root; the facing pass turns it to the look from the next tick.
		_carriedPoseApplied = false;
		if ( body is not null && body.IsValid() && body.GameObject != GameObject )
		{
			body.GameObject.LocalPosition = _carriedSavedBodyLocalPosition;
			body.GameObject.LocalRotation = Rotation.Identity;
		}
	}
}
