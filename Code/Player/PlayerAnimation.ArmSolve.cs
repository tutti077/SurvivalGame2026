using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Arm solving shared by the pawn's arm poses (bow stance, pickaxe, two-hand grip, grapple arm, guard meet, first-person
/// rest grip): the left forearm bone names, the two-bone solve with the pawn's bookkeeping, and reading a bone from the
/// animation pose. The math itself is <see cref="TwoBoneArmIk"/>.
/// </summary>
public sealed partial class PlayerAnimation
{
	static readonly string[] LeftForearmBoneCandidates =
	{
		"arm_lower_L",
		"arm_lower_l",
		"LeftForeArm",
	};

	/// <summary>
	/// The two-bone arm solve shared by every arm pose written over the animation (bow, pickaxe, grapple, guard meet): the math is
	/// <see cref="TwoBoneArmIk"/>; this adds the pawn's bookkeeping (the left forearm for the gauntlet, the first-person arms).
	/// <paramref name="handRotTarget"/> null = the hand keeps its animated rotation relative to the forearm.
	/// </summary>
	/// <returns>The solved hand bone (world), or null when the chain is missing.</returns>
	Transform? SolveTwoBoneArm( SkinnedModelRenderer body, string upperName, string lowerName, string handName,
		Vector3 handTarget, Vector3 pole, Rotation? handRotTarget )
	{
		if ( !TwoBoneArmIk.TrySolve( body, upperName, lowerName, handName, handTarget, pole, handRotTarget, out var r ) )
			return null;

		// The forearm as this solve leaves it, for what is strapped to it (the grapple gauntlet).
		if ( lowerName == "arm_lower_L" && body == ResolveBody() )
		{
			_leftArmSolveTime = Time.NowDouble;
			_leftArmSolveAnimElbow = r.LowerAnim.Position;
			_leftArmSolveElbow = r.Lower.Position;
			_leftArmSolveDelta = r.Lower.Rotation * r.LowerAnim.Rotation.Inverse;
		}

		// First person: the owner sees the arms-only renderer (FirstPerson.cs), posed from the animation - it takes the solve too
		if ( _firstPersonShown && body == ResolveBody() )
			MirrorArmSolveToFirstPerson( body, upperName, lowerName, handName, r.UpperAnim, r.LowerAnim, r.HandAnim,
				r.Upper, r.Lower, r.Hand );
		return r.Hand;
	}

	/// <summary>First bone of the candidates, read from the animation pose (world space, before any override this frame).</summary>
	static bool TryGetFirstAnimationBoneTransform( SkinnedModelRenderer body, string[] candidates, out Transform tx )
	{
		tx = default;
		var bones = body.Model?.Bones;
		if ( bones is null )
			return false;

		for ( var i = 0; i < candidates.Length; i++ )
		{
			var bone = bones.GetBone( candidates[i] );
			if ( bone is null || !body.TryGetBoneTransformAnimation( bone, out tx ) )
				continue;
			if ( tx.Position.LengthSquared <= 1e-6f )
				continue;
			return true;
		}

		return false;
	}
}
