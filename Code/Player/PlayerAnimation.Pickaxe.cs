using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The pickaxe in both hands and its strike (Mark 2026-11-24: "long drawn out windup and then a big slam onto the object
/// theyre aimed at", one strike a second). While a <c>Mine</c> item with a <c>heldModel</c> is in the main
/// hand every peer builds a local prop (<see cref="NetworkMode.Never"/>, like the shield and the torch) and both arms are
/// solved onto its haft with the shield's two-bone IK (<see cref="SolveTwoBoneArm"/>, bone overrides after the animation).
/// The pick moves on one arc in the body's forward / up plane: arm angle <c>phi</c> (hands round a pivot between the
/// shoulders) and haft angle <c>psi</c>. Carried, it rests across the front; a strike (<see cref="BeginPickaxeStrike"/>,
/// owner → every peer) lifts it slowly over the head with the head hanging behind the back, then whips it over and down
/// in the last 0.12 s before the hit lands, holds the impact a moment and comes back to the carry. The impact follows
/// the aim pitch (a rock at chest height or the ground at the feet). Hit landing and timing live on <see cref="ToolPickaxe"/>.
/// </summary>
public sealed partial class PlayerAnimation
{
	const string PickaxePropObjectName = "held_pickaxe_prop";

	/// <summary>Seconds of the strike spent whipping from over the head to the impact (the rest of the time to the hit is wind-up).</summary>
	const float PickaxeSlamSeconds = 0.12f;
	/// <summary>Seconds the pick rests at the impact before it comes back.</summary>
	const float PickaxeImpactHoldSeconds = 0.06f;
	/// <summary>Hands from the pivot between the shoulders, metres.</summary>
	const float PickaxeArmReachMeters = 0.5f;
	/// <summary>The pivot this far right of the shoulders' middle (a right-handed swing), metres.</summary>
	const float PickaxePivotRightMeters = 0.08f;
	/// <summary>Lower (left) and upper (right) hand along the haft from the butt, metres.</summary>
	const float PickaxeLeftGripMeters = 0.07f;
	const float PickaxeRightGripMeters = 0.27f;

	// (arm angle phi, haft angle psi) in degrees in the forward / up plane: 0 = straight ahead, 90 = straight up
	const float PickaxeCarryPhi = -55f, PickaxeCarryPsi = 15f;
	const float PickaxePeakPhi = 105f, PickaxePeakPsi = 200f;
	/// <summary>Impact for an aim 30° down (the ground a few metres ahead); the aim pitch moves the arms up or down. The haft
	/// is level at the hit whatever the aim, so the head strikes straight down (Mark 2026-12-21: "Make sure pickaxe strikes
	/// the ground while the tool head is perfectly vertical, no slant"; it was -15°, tilting the head 15°).</summary>
	const float PickaxeImpactPhi = -40f, PickaxeImpactPsi = 0f;

	GameObject _pickaxeProp;
	string _pickaxePropModelPath;
	HeldModelFit _pickaxeFit;
	bool _pickaxeIkActive;
	double _pickaxeStrikeStartedAt = -1d;
	float _pickaxeStrikeLandsSeconds = 0.8f;
	float _pickaxeStrikeTotalSeconds = 1f;
	PlayerController _pickaxeController;

	/// <summary>Owner (<see cref="ToolPickaxe"/>): a strike starts now, its hit lands <paramref name="landsSeconds"/> in, ready again at <paramref name="totalSeconds"/>.</summary>
	internal void BeginPickaxeStrike( float landsSeconds, float totalSeconds )
	{
		if ( GameObject.Network is { Active: true } )
			RpcBroadcastPickaxeStrike( landsSeconds, totalSeconds );
		else
			ApplyPickaxeStrike( landsSeconds, totalSeconds );
	}

	/// <summary>Owner-initiated and cosmetic (the host checks the hit itself).</summary>
	[Rpc.Broadcast( NetFlags.Reliable )]
	void RpcBroadcastPickaxeStrike( float landsSeconds, float totalSeconds ) => ApplyPickaxeStrike( landsSeconds, totalSeconds );

	void ApplyPickaxeStrike( float landsSeconds, float totalSeconds )
	{
		_pickaxeStrikeTotalSeconds = Math.Clamp( totalSeconds, 0.5f, 4f );
		_pickaxeStrikeLandsSeconds = Math.Clamp( landsSeconds, PickaxeSlamSeconds + 0.05f, _pickaxeStrikeTotalSeconds - 0.05f );
		_pickaxeStrikeStartedAt = Time.NowDouble;
		// the whole body into it (Mark 2026-12-21): pickaxe_slam is timed to the 0.8 s hit and one swing a second; the arms
		// stay on the haft through the IK below
		ApplyActionLocally( "pickaxe_slam", _pickaxeStrikeTotalSeconds );
	}

	/// <summary>
	/// The pickaxe strike on the drawn body (the own model, which hides the engine body and its pick): the weapon set's
	/// overhead and only that, wherever the click (Mark 2026-12-17: "Pickaxe shouldn't have left/right/overhead ... only
	/// do overheads no matter where you click"). False when no strike runs. <paramref name="wind"/> is the wind-up clip's
	/// playhead (to the heavy's cocked frame, or the light's when the set has no heavy overhead); once
	/// <paramref name="striking"/> the strike clip plays its sweep in the slam and its follow-through to the ready again.
	/// </summary>
	internal bool TryGetPickaxeStrikeShown( int weaponSet, float lightWind, out float wind, out bool striking, out bool heavy, out float playhead )
	{
		wind = 0f;
		striking = false;
		heavy = true;
		playhead = 0f;
		if ( _pickaxeStrikeStartedAt < 0d || ResolvePickaxeProfile() is null )
			return false;

		var t = (float)(Time.NowDouble - _pickaxeStrikeStartedAt);
		if ( t < 0f || t >= _pickaxeStrikeTotalSeconds )
			return false;

		if ( !PlayerStrikeBlade.TryPlayhead( weaponSet, true, MeleeAttackTypes.Forward, 0f, PickaxeSlamSeconds, out _ ) )
		{
			heavy = false;
			if ( !PlayerStrikeBlade.TryPlayhead( weaponSet, false, MeleeAttackTypes.Forward, 0f, PickaxeSlamSeconds, out _ ) )
				return false;
		}

		var lands = _pickaxeStrikeLandsSeconds;
		var windup = lands - PickaxeSlamSeconds;
		if ( t < windup )
		{
			// slow and heavy, as on the engine body's arc: eased in and out, the last tenth held at the top
			var u = Math.Clamp( t / (windup * 0.9f), 0f, 1f );
			wind = u * u * (3f - 2f * u) * (heavy ? 1f : lightWind);
			return true;
		}

		striking = true;
		wind = heavy ? 1f : lightWind;
		PlayerStrikeBlade.TryPlayhead( weaponSet, heavy, MeleeAttackTypes.Forward, Math.Min( t - windup, PickaxeSlamSeconds ), PickaxeSlamSeconds, out playhead );
		// the impact held a moment, then the follow-through runs out to the clip's end by the time the next swing may start
		var backFrom = lands + PickaxeImpactHoldSeconds;
		if ( t > backFrom )
		{
			var b = Math.Clamp( (t - backFrom) / MathF.Max( 0.05f, _pickaxeStrikeTotalSeconds - backFrom ), 0f, 1f );
			playhead = MathX.Lerp( playhead, 1f, b * b * (3f - 2f * b) );
		}
		return true;
	}

	/// <summary>The main-hand pickaxe profile when it carries a held model, else null.</summary>
	EquipmentProfileData ResolvePickaxeProfile()
	{
		var id = ResolvePresentationMainHandId();
		if ( string.IsNullOrWhiteSpace( id ) || !EquipmentCatalog.TryGet( id, out var profile ) )
			return null;

		return EquipmentCatalog.HasAction( id, EquippedItemActions.Mine ) && !string.IsNullOrWhiteSpace( profile.HeldModel ) ? profile : null;
	}

	/// <summary>True while the pickaxe is in this pawn's hands as this peer sees it (the shield stays off then).</summary>
	internal bool HasPickaxeShown => _pickaxeProp is not null && _pickaxeProp.IsValid();

	/// <summary>OnPreRender, after the bow and before the grapple: place the pick on its arc and solve both arms onto it.</summary>
	void TickPickaxeProp()
	{
		var profile = ResolvePickaxeProfile();
		_seatMovement ??= Components.Get<PlayerMovement>();
		if ( profile is null || _hitReactionPoseActive || _ledgeMantlePoseActive
		     || _seatMovement is { IsSeated: true } || _seatMovement is { IsWingsuitDeployed: true } )
		{
			DestroyPickaxeProp();
			return;
		}

		EnsurePickaxeProp( profile.HeldModel.Trim() );
		var body = ResolveBody();
		if ( _pickaxeProp is null || !_pickaxeProp.IsValid() || !_pickaxeFit.Valid || body is null || !body.IsValid() )
			return;

		if ( !TryGetFirstAnimationBoneTransform( body, new[] { "arm_upper_R" }, out var shoulderR )
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "arm_upper_L" }, out var shoulderL ) )
			return;

		var unitsPerMeter = ResolvePawnUnitsPerMeter();
		var bodyRot = body.GameObject.WorldRotation;
		var forward = bodyRot.Forward;
		var up = bodyRot.Up;

		SamplePickaxeArc( out var phi, out var psi );
		var phiRad = MathX.DegreeToRadian( phi );
		var psiRad = MathX.DegreeToRadian( psi );
		var armDir = forward * MathF.Cos( phiRad ) + up * MathF.Sin( phiRad );
		var haft = forward * MathF.Cos( psiRad ) + up * MathF.Sin( psiRad );
		// In the swing plane, square to the haft: the side the head turns toward as psi grows. The slam turns psi down,
		// so the head's leading point is -across.
		var across = forward * -MathF.Sin( psiRad ) + up * MathF.Cos( psiRad );

		var pivot = (shoulderR.Position + shoulderL.Position) * 0.5f + bodyRot.Right * (PickaxePivotRightMeters * unitsPerMeter);
		var handsMid = pivot + armDir * (PickaxeArmReachMeters * unitsPerMeter);
		var midGrip = (PickaxeLeftGripMeters + PickaxeRightGripMeters) * 0.5f;
		var butt = handsMid - haft * (midGrip * unitsPerMeter);
		var leftHand = butt + haft * (PickaxeLeftGripMeters * unitsPerMeter);
		var rightHand = butt + haft * (PickaxeRightGripMeters * unitsPerMeter);

		// Model frame (HeldModelFit): HeadDir up the handle, EdgeDir toward the head's far point -> haft and the leading side
		var modelFrame = Rotation.LookAt( _pickaxeFit.HeadDir, _pickaxeFit.EdgeDir );
		var worldFrame = Rotation.LookAt( haft, -across );
		var rot = worldFrame * modelFrame.Inverse;
		_pickaxeProp.WorldRotation = rot;
		_pickaxeProp.WorldPosition = butt - rot * _pickaxeFit.ButtPoint;
		_pickaxeProp.LocalScale = Vector3.One;

		SolveTwoBoneArm( body, "arm_upper_R", "arm_lower_R", "hand_R", rightHand, bodyRot.Right * 0.7f + Vector3.Down * 0.7f, null );
		SolveTwoBoneArm( body, "arm_upper_L", "arm_lower_L", "hand_L", leftHand, bodyRot.Left * 0.7f + Vector3.Down * 0.7f, null );
		_pickaxeIkActive = true;
	}

	/// <summary>Where on the arc the pick is now: the carry, or the strike under way (wind-up, slam, impact hold, return).</summary>
	void SamplePickaxeArc( out float phi, out float psi )
	{
		phi = PickaxeCarryPhi;
		psi = PickaxeCarryPsi;
		if ( _pickaxeStrikeStartedAt < 0d )
			return;

		var t = (float)(Time.NowDouble - _pickaxeStrikeStartedAt);
		if ( t >= _pickaxeStrikeTotalSeconds )
		{
			_pickaxeStrikeStartedAt = -1d;
			return;
		}

		// The impact follows the aim: 30° down is the base, looking level lifts it onto a rock at chest height
		_pickaxeController ??= Components.Get<PlayerController>( FindMode.EverythingInSelfAndAncestors );
		var pitch = _pickaxeController is { IsValid: true } ? Math.Clamp( _pickaxeController.EyeAngles.pitch, -30f, 70f ) : 30f;
		var lift = (30f - pitch) * 0.8f;
		var impactPhi = PickaxeImpactPhi + lift;
		var impactPsi = PickaxeImpactPsi;

		var lands = _pickaxeStrikeLandsSeconds;
		var windup = lands - PickaxeSlamSeconds;
		if ( t < windup )
		{
			// slow and heavy: eased in and out, the last tenth held at the top
			var u = Math.Clamp( t / (windup * 0.9f), 0f, 1f );
			var e = u * u * (3f - 2f * u);
			phi = MathX.Lerp( PickaxeCarryPhi, PickaxePeakPhi, e );
			psi = MathX.Lerp( PickaxeCarryPsi, PickaxePeakPsi, e );
			return;
		}

		if ( t < lands )
		{
			// the slam: accelerating over the top and down, angles lerped so it goes OVER the head, never back
			var u = (t - windup) / PickaxeSlamSeconds;
			var e = u * u;
			phi = MathX.Lerp( PickaxePeakPhi, impactPhi, e );
			psi = MathX.Lerp( PickaxePeakPsi, impactPsi, e );
			return;
		}

		if ( t < lands + PickaxeImpactHoldSeconds )
		{
			phi = impactPhi;
			psi = impactPsi;
			return;
		}

		var back = Math.Clamp( (t - lands - PickaxeImpactHoldSeconds) / MathF.Max( 0.05f, _pickaxeStrikeTotalSeconds - lands - PickaxeImpactHoldSeconds ), 0f, 1f );
		var b = back * back * (3f - 2f * back);
		phi = MathX.Lerp( impactPhi, PickaxeCarryPhi, b );
		psi = MathX.Lerp( impactPsi, PickaxeCarryPsi, b );
	}

	void EnsurePickaxeProp( string modelPath )
	{
		if ( _pickaxeProp is { IsValid: true } && string.Equals( _pickaxePropModelPath, modelPath, StringComparison.OrdinalIgnoreCase ) )
			return;

		DestroyPickaxeProp();
		var model = Model.Load( modelPath );
		if ( model is null || model.IsError )
		{
			Log.Warning( $"[PlayerAnimation] pickaxe heldModel '{modelPath}' failed to load." );
			return;
		}

		_pickaxePropModelPath = modelPath;
		_pickaxeFit = HeldModelFit.FromModel( model );
		_pickaxeProp = new GameObject( true, PickaxePropObjectName );
		_pickaxeProp.NetworkMode = NetworkMode.Never;
		_pickaxeProp.Parent = GameObject;
		_pickaxeProp.Tags.Add( "ignore" );
		var renderer = _pickaxeProp.Components.Create<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.On;
	}

	void DestroyPickaxeProp()
	{
		if ( _pickaxeIkActive )
		{
			_pickaxeIkActive = false;
			// No per-bone clear exists; the arms go back to the animation
			ResolveBody()?.SceneModel?.ClearBoneOverrides();
		}

		if ( _pickaxeProp is not null && _pickaxeProp.IsValid() )
			_pickaxeProp.Destroy();

		_pickaxeProp = null;
		_pickaxePropModelPath = null;
		_pickaxeStrikeStartedAt = -1d;
	}
}
