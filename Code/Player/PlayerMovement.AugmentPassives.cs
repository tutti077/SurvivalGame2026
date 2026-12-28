using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Movement passives from Mark's AugmentsList sheet (2026-12-28), owner side:
/// <list type="bullet">
/// <item><b>Swim Fins</b> (Feet / Toes): "Webbed Feet for Faster underwater travel" - swim speed × EffectScale while the
/// battery pays its StrataPerSecond.</item>
/// <item><b>Climbing Claws</b> (Hand / Fingers): "Ability to scale walls up to 80 degrees" - ground up to
/// <see cref="ClimbingClawsGroundAngleDegrees"/> is walkable and the steep-slope slide never starts.</item>
/// <item><b>Ledge Grip</b> (Hand / Front): ledge grabs reach EffectScale × higher and further and pull up faster (everyone
/// keeps the plain ledge grab).</item>
/// <item><b>Perch Grip</b> (Feet / Toes): "Latch onto next surface you touch so you can shoot from above" - in the air
/// against a wall with Sneak held, the pawn sticks there until Sneak is let go, Jump is pressed or EffectSeconds pass;
/// StrataPerUse each latch.</item>
/// </list>
/// </summary>
public sealed partial class PlayerMovement
{
	const float ClimbingClawsGroundAngleDegrees = 80f;
	const float PerchWallReachMeters = 0.55f;

	bool _perchActive;
	double _perchUntil;
	bool _perchArmed = true;
	bool _swimFinsPowered;
	bool _perchSavedGravity = true;

	/// <summary>Swim Fins: the swim speed multiplier while swimming (1 otherwise).</summary>
	float SwimFinsSpeedScale()
	{
		if ( !_swimFinsPowered || _controller is null || !_controller.IsValid() || !_controller.IsSwimming )
			return 1f;

		var augments = ResolveAugments();
		if ( augments is null || !augments.TryGetActiveDefinition( AugmentAbility.SwimFins, out var def ) )
			return 1f;

		return Math.Clamp( def.EffectScale, 1f, 3f );
	}

	/// <summary>Climbing Claws in an active socket (every peer reads its own pawn's sockets; only the owner moves).</summary>
	bool ClimbingClawsActive() => ResolveAugments() is { } augments && augments.TryGetActiveDefinition( AugmentAbility.ClimbingClaws, out _ );

	/// <summary>Ledge Grip: how much further and faster ledge grabs work (1 without it).</summary>
	float LedgeGripScale()
	{
		var augments = ResolveAugments();
		if ( augments is null || !augments.TryGetActiveDefinition( AugmentAbility.LedgeGrip, out var def ) )
			return 1f;

		return Math.Clamp( def.EffectScale, 1f, 3f );
	}

	/// <summary>Owner, every PreInput: the walk mode's ground angle follows Climbing Claws; Perch Grip latches and lets go.</summary>
	void TickAugmentPassives()
	{
		var walk = Components.Get<Sandbox.Movement.MoveModeWalk>();
		if ( walk is not null && walk.IsValid() )
		{
			var want = ClimbingClawsActive() ? ClimbingClawsGroundAngleDegrees : Math.Clamp( WalkableGroundAngleDegrees, 1f, 89f );
			if ( MathF.Abs( walk.GroundAngle - want ) > 0.01f )
				walk.GroundAngle = want;
		}

		TickSwimFins();
		TickPerchGrip();
	}

	void TickSwimFins()
	{
		_swimFinsPowered = false;
		if ( _controller is null || !_controller.IsValid() || !_controller.IsSwimming )
			return;

		var augments = ResolveAugments();
		if ( augments is null || !augments.TryGetActiveDefinition( AugmentAbility.SwimFins, out var def ) )
			return;

		_swimFinsPowered = augments.OwnerDrainWhile( def, Time.Delta );
	}

	void TickPerchGrip()
	{
		_controller ??= Components.Get<PlayerController>();
		var body = _controller?.Body ?? Components.Get<Rigidbody>();
		if ( _controller is null || !_controller.IsValid() || body is null || !body.IsValid() )
			return;

		var sneak = !string.IsNullOrWhiteSpace( SneakInputAction ) && GameInput.Down( SneakInputAction );
		if ( _controller.IsOnGround || !sneak )
			_perchArmed = true;

		if ( _perchActive )
		{
			var jump = !string.IsNullOrWhiteSpace( JumpInputAction ) && GameInput.Pressed( JumpInputAction );
			if ( !sneak || jump || Time.NowDouble >= _perchUntil || _controller.IsOnGround || _controller.IsSwimming || GrappleAttached
			     || IsSeated || IsSnared || WingsuitDeployed )
			{
				_perchActive = false;
				body.Gravity = _perchSavedGravity;
				return;
			}

			// Held to the surface: no fall, no drift.
			body.Velocity = Vector3.Zero;
			return;
		}

		if ( !sneak || !_perchArmed || _controller.IsOnGround || _controller.IsSwimming || GrappleAttached || IsSeated || WingsuitDeployed
		     || IsAugmentMoveActive || IsChargeActive )
			return;

		var augments = ResolveAugments();
		if ( augments is null || !augments.TryGetActiveDefinition( AugmentAbility.PerchGrip, out var def ) )
			return;

		if ( !TouchingPerchSurface() )
			return;

		if ( !augments.OwnerTryPayPerUse( def ) )
		{
			_perchArmed = false;
			return;
		}

		_perchArmed = false;
		_perchActive = true;
		_perchUntil = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 8f);
		_perchSavedGravity = body.Gravity;
		body.Gravity = false;
		body.Velocity = Vector3.Zero;
	}

	/// <summary>A wall, tree or rock face within reach on any side at chest height (not another pawn).</summary>
	bool TouchingPerchSurface()
	{
		var reach = PerchWallReachMeters * PawnUnitsPerMeter();
		var chest = GameObject.WorldPosition + Vector3.Up * (1.1f * PawnUnitsPerMeter());
		for ( var i = 0; i < 8; i++ )
		{
			var dir = Rotation.FromYaw( i * 45f ).Forward;
			var tr = Scene.Trace.Ray( chest, chest + dir * reach )
				.IgnoreGameObjectHierarchy( GameObject.Root )
				.WithoutTags( "buildpreview", "player", "trigger" )
				.Run();
			if ( tr.Hit && tr.GameObject.IsValid() && tr.GameObject.Components.GetInAncestorsOrSelf<PlayerMovement>() is null
			     && MathF.Abs( tr.Normal.z ) < 0.7f )
				return true;
		}

		return false;
	}
}
