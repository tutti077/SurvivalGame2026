using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The second hand on a long weapon (Mark 2026-12-02: the first-biome weapon set, "two-handed first"). The body, the
/// right arm and the weapon still play the one-handed sword clips (the weapon is rigid in the right fist,
/// <see cref="TickOneHandedSwordTransform"/>); while the main hand holds a profile with <c>twoHanded: true</c> or a
/// <c>leftGripMeters</c> of its own, the left arm is solved onto the handle after the animation with the shared two-bone
/// IK (<see cref="SolveTwoBoneArm"/>, bone overrides - the pickaxe's and the shield's solver).
/// <list type="bullet">
/// <item>The left fist sits <c>leftGripMeters</c> up the handle from the butt (default
/// <see cref="TwoHandLeftGripDefaultMeters"/>: right under the right fist, a bat grip; a spear puts it further up the shaft).</item>
/// <item>Where the one-handed clip carries the handle out of the left arm's reach (the cocked pose over the right shoulder),
/// the right fist and the weapon are drawn in toward the left shoulder by the shortfall, up to
/// <see cref="TwoHandDrawInMaxMeters"/>, so both hands stay on it.</item>
/// <item>Past that the grip follows reach, not a timer: where the handle is further from the left shoulder than the arm is long (a
/// swing at its widest), the hand lets go by distance and takes hold again on the way back, so it never snaps.</item>
/// <item>Render-only and local to every peer; nothing is networked and the hit path is untouched. A shield, the bow, the
/// pickaxe, a hit reaction and the grapple rope keep the left arm for themselves.</item>
/// </list>
/// </summary>
public sealed partial class PlayerAnimation
{
	/// <summary>Left fist from the butt when the profile gives no <c>leftGripMeters</c>: under the right fist (which sits 12 % up the handle).</summary>
	const float TwoHandLeftGripDefaultMeters = 0.07f;

	/// <summary>The left arm gives the handle up over this much distance past its own reach, metres (0 = at full reach, 1 = let go).</summary>
	const float TwoHandReleaseBandMeters = 0.22f;

	/// <summary>Share of the arm's straight length the hand will hold at (a locked elbow reads as a stick).</summary>
	const float TwoHandReachShare = 0.96f;

	/// <summary>
	/// How far the right fist (and the weapon with it) is drawn toward the left shoulder so the left hand can keep hold,
	/// metres. The one-handed clips cock the weapon out past the right shoulder, further than the left arm is long; a
	/// two-handed weapon is carried closer in. Past this the left hand lets go by distance (a strike at full extension).
	/// </summary>
	const float TwoHandDrawInMaxMeters = 0.3f;

	bool _twoHandIkActive;

	/// <summary>How firmly the left hand holds the handle this frame on this peer, 0..1 (tests and films read it).</summary>
	public float TwoHandGrip01 { get; private set; }

	/// <summary>Left-hand grip point for the main-hand weapon in metres from the butt, or -1 when the weapon is held in one hand.</summary>
	float ResolveTwoHandLeftGripMeters()
	{
		var id = ResolvePresentationMainHandId();
		if ( string.IsNullOrWhiteSpace( id ) || !EquipmentCatalog.TryGet( id, out var profile ) || string.IsNullOrWhiteSpace( profile.WeaponClass ) )
			return -1f;

		if ( !string.IsNullOrWhiteSpace( profile.OffHandHeldModel ) )
			return -1f;   // worn on both hands (Hand Wraps), not one handle held by two
		if ( profile.LeftGripMeters > 0f )
			return profile.LeftGripMeters;
		return profile.TwoHanded ? TwoHandLeftGripDefaultMeters : -1f;
	}

	/// <summary>OnPreRender, before any arm solve of the frame: give the left arm back to the animation once the grip is no longer wanted.</summary>
	void TickTwoHandGripRelease()
	{
		if ( !_twoHandIkActive || TwoHandGrip01 > 1e-3f )
			return;

		_twoHandIkActive = false;
		var body = ResolveBody();
		if ( body is not null && body.IsValid() )
			body.SceneModel?.ClearBoneOverrides();
	}

	/// <summary>OnPreRender, after the weapon is placed in the right fist and after the shield: the left hand onto the handle.</summary>
	void TickTwoHandGrip()
	{
		// A keyed weapon move (PlayerAnimation.WeaponMoves.cs) has already placed both arms this frame.
		if ( _moveWeight > 1e-3f )
		{
			TwoHandGrip01 = 1f;
			return;
		}

		TwoHandGrip01 = 0f;
		var gripMeters = ResolveTwoHandLeftGripMeters();
		if ( gripMeters <= 0f || !MeleeOneHandedGrip || !_demoStickIsHeldModel || !_demoStickFit.Valid
		     || _meleeDemoStick is null || !_meleeDemoStick.IsValid()
		     || _hitReactionPoseActive || _ledgeMantlePoseActive || HasPickaxeShown )
			return;

		var body = ResolveBody();
		if ( body is null || !body.IsValid()
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "arm_upper_L" }, out var shoulder )
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "arm_lower_L" }, out var elbow )
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "hand_L" }, out var hand ) )
			return;

		var unitsPerMeter = ResolvePawnUnitsPerMeter();
		var stick = _meleeDemoStick.WorldTransform;
		var gripUnits = Math.Min( gripMeters * unitsPerMeter, _demoStickFit.Length * 0.9f );
		var grip = stick.Position + stick.Rotation * (_demoStickFit.ButtPoint + _demoStickFit.HeadDir * gripUnits);

		var armLength = shoulder.Position.Distance( elbow.Position ) + elbow.Position.Distance( hand.Position );
		var reach = armLength * TwoHandReachShare;

		var toGrip = grip - shoulder.Position;
		var distance = toGrip.Length;
		var bodyRot = body.GameObject.WorldRotation;

		// Draw the weapon in: where the handle is out of the left arm's reach, the right fist comes toward the left
		// shoulder by the shortfall (up to the cap), keeping its animated rotation, and the weapon moves with it. Past
		// the cap the left hand lets go over the release band and the draw eases back out with it, so a strike at full
		// extension is the one-handed clip untouched. The right arm is solved on every gripping frame, also at zero
		// draw: a bone override stays until it is written again, and a stale one froze the arm.
		var band = MathF.Max( 1f, TwoHandReleaseBandMeters * unitsPerMeter );
		var drawCap = TwoHandDrawInMaxMeters * unitsPerMeter;
		var shortfall = MathF.Max( 0f, distance - reach );
		var hold = 1f - Math.Clamp( (shortfall - drawCap) / band, 0f, 1f );
		hold = hold * hold * (3f - 2f * hold);
		var drawIn = _firstPersonShown ? 0f : MathF.Min( shortfall, drawCap ) * hold;
		if ( !_firstPersonShown
		     && TryGetFirstAnimationBoneTransform( body, new[] { "hand_R" }, out var rightHand )
		     && TryGetFirstBoneTransform( body, DemoStickRightBoneCandidates, out var rightHeld ) )
		{
			var rightTarget = rightHand.Position - toGrip * (drawIn / MathF.Max( 1f, distance ));
			if ( SolveTwoBoneArm( body, "arm_upper_R", "arm_lower_R", "hand_R", rightTarget,
				    bodyRot.Right * 0.6f + Vector3.Down * 0.8f, rightHand.Rotation ) is { } solvedRight )
			{
				_twoHandIkActive = true;
				// The weapon was placed on the fist as the bone stood before this solve; carry it to the solved fist.
				var carry = solvedRight.Position - rightHeld.Position;
				_meleeDemoStick.WorldPosition += carry;
				grip += carry;
				toGrip = grip - shoulder.Position;
				distance = toGrip.Length;
			}
		}

		if ( _firstPersonShown )
		{
			hold = 1f - Math.Clamp( shortfall / band, 0f, 1f );
			hold = hold * hold * (3f - 2f * hold);
		}

		TwoHandGrip01 = hold;
		if ( hold <= 1e-3f )
			return;

		// Past its reach the hand follows the handle at arm's length, then eases back to where the clip has it.
		var held = distance > reach ? shoulder.Position + toGrip * (reach / distance) : grip;
		var target = Vector3.Lerp( hand.Position, held, hold );
		if ( SolveTwoBoneArm( body, "arm_upper_L", "arm_lower_L", "hand_L", target, bodyRot.Left * 0.6f + Vector3.Down * 0.8f, null ) is not null )
			_twoHandIkActive = true;
	}
}
