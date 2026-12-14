using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The two-bone arm solve shared by every arm pose written on top of the animation graph (the pawn's shield, bow,
/// guard meet, blocked-swing deflect, and the scav's deflect): the upper arm and forearm swing (minimal rotation from
/// their animated direction, so their roll is kept) until the hand reaches the target, and the hand takes the target
/// rotation. The chain is read from the ANIMATION pose (<c>TryGetBoneTransformAnimation</c>, world space) - the plain
/// bone getters return last frame's override, which compounds frame over frame - and <c>SetBoneTransform</c> takes
/// RENDERER-LOCAL transforms (measured 2026-11-02: a world-space write lands root-offset away). Out-of-reach targets
/// straighten the arm toward them; the elbow goes toward <c>pole</c>.
/// </summary>
public static class TwoBoneArmIk
{
	/// <summary>The chain as the animation had it and as the solve left it (world).</summary>
	public struct Result
	{
		public Transform UpperAnim;
		public Transform LowerAnim;
		public Transform HandAnim;
		public Transform Upper;
		public Transform Lower;
		public Transform Hand;
	}

	/// <param name="handRotTarget">Null = the hand keeps its animated rotation relative to the forearm.</param>
	/// <returns>False when the chain is missing (nothing was written).</returns>
	public static bool TrySolve( SkinnedModelRenderer body, string upperName, string lowerName, string handName,
		Vector3 handTarget, Vector3 pole, Rotation? handRotTarget, out Result result )
	{
		result = default;
		var bones = body?.Model?.Bones;
		if ( bones is null )
			return false;

		var upperBone = bones.GetBone( upperName );
		var lowerBone = bones.GetBone( lowerName );
		var handBone = bones.GetBone( handName );
		if ( upperBone is null || lowerBone is null || handBone is null )
			return false;

		if ( !body.TryGetBoneTransformAnimation( upperBone, out var upperTx )
		     || !body.TryGetBoneTransformAnimation( lowerBone, out var lowerTx )
		     || !body.TryGetBoneTransformAnimation( handBone, out var handTx ) )
			return false;

		var shoulder = upperTx.Position;
		var elbow = lowerTx.Position;
		var hand = handTx.Position;
		var l1 = (elbow - shoulder).Length;
		var l2 = (hand - elbow).Length;
		if ( l1 < 1e-3f || l2 < 1e-3f )
			return false;

		var toTarget = handTarget - shoulder;
		var d = Math.Clamp( toTarget.Length, MathF.Abs( l1 - l2 ) + 0.05f, l1 + l2 - 0.05f );
		if ( toTarget.LengthSquared < 1e-6f )
			return false;

		var dir = toTarget.Normal;
		var poleSide = pole - dir * Vector3.Dot( pole, dir );
		if ( poleSide.LengthSquared < 1e-4f )
			poleSide = Vector3.Down - dir * Vector3.Dot( Vector3.Down, dir );
		poleSide = poleSide.Normal;

		// Law of cosines: distance of the elbow along the shoulder→target line, and its height off it.
		var a = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
		var h = MathF.Sqrt( MathF.Max( 0f, l1 * l1 - a * a ) );
		var newElbow = shoulder + dir * a + poleSide * h;
		var newHand = shoulder + dir * d;

		var newUpperRot = Rotation.FromToRotation( (elbow - shoulder).Normal, (newElbow - shoulder).Normal ) * upperTx.Rotation;
		var newLowerRot = Rotation.FromToRotation( (hand - elbow).Normal, (newHand - newElbow).Normal ) * lowerTx.Rotation;
		var newHandRot = handRotTarget ?? newLowerRot * lowerTx.Rotation.Inverse * handTx.Rotation;

		result = new Result
		{
			UpperAnim = upperTx,
			LowerAnim = lowerTx,
			HandAnim = handTx,
			Upper = new Transform( shoulder, newUpperRot ),
			Lower = new Transform( newElbow, newLowerRot ),
			Hand = new Transform( newHand, newHandRot )
		};

		var world = body.Transform.World;
		body.SetBoneTransform( upperBone, world.ToLocal( result.Upper ) );
		body.SetBoneTransform( lowerBone, world.ToLocal( result.Lower ) );
		body.SetBoneTransform( handBone, world.ToLocal( result.Hand ) );
		return true;
	}
}
