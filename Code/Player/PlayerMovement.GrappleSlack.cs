using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Slack reel (Mark 2026-12-02): "While the grapple is connected but its not supporting the player weight … retract
/// speed should be greatly sped up so when i connect the grapple while moving toward the anchor point the slack doesnt
/// just remain, it should go schwoooop right back into the reel so it perfectly goes taut right as we need it to."
/// <para>Owner, every physics step: while the rope hangs slack (the pawn is closer to the anchor than the rope is
/// long) the winch takes the slack in at <see cref="SlackReelMetersPerSecond"/>, down to just short of taut, so the
/// rope catches the moment the pawn starts away again. Paying out (Q) is left alone - that slack is wanted. A rope that
/// is taut never moves through here, so the normal winch (<see cref="RetractMetersPerSecond"/>) still owns hauling up.
/// The owner asks for an absolute length (idempotent, so a request repeated before the host's answer syncs back never
/// over-reels); the host takes it only when it is shorter and not inside the distance it sees.</para>
/// </summary>
partial class PlayerMovement
{
	/// <summary>How fast a slack rope reels itself in (m/s). Only slack: a taut rope is the normal winch's.</summary>
	[Property, Group( "Grapple Rope" ), Title( "Slack Reel (m/s)" ), Range( 0f, 120f ), Step( 1f )]
	public float SlackReelMetersPerSecond { get; set; } = 40f;

	/// <summary>Host: how far inside the pawn's host-seen distance a slack reel request may land (latency, ≈5 m).</summary>
	const float SlackReelHostToleranceUnits = 200f;

	/// <summary>Owner: the length this owner last asked for, so the reel keeps its speed before the host's value syncs back.</summary>
	float _slackReelAskedLength;

	/// <summary>
	/// Owner, physics step: take in slack. The target stops one unit outside the constraint's taut band
	/// (<see cref="ApplyGrappleRopeConstraint"/>), so a slack reel never counts as a winch pull on a taut rope.
	/// </summary>
	void ApplySlackReel( float dt )
	{
		var synced = GrappleRopeLengthEngine;
		if ( SlackReelMetersPerSecond <= 0f || IsDetractingRope || IsMovingTargetAttach || synced <= 1e-3f )
		{
			_slackReelAskedLength = 0f;
			return;
		}

		var dist = Vector3.DistanceBetween( GameObject.WorldPosition, ResolveGrappleAttachWorldPoint() );
		var current = _slackReelAskedLength > 1e-3f ? Math.Min( _slackReelAskedLength, synced ) : synced;
		var target = Math.Max( GetMinLengthEngine(), SlackReelTarget( dist ) );
		if ( current <= target + 0.5f )
		{
			_slackReelAskedLength = 0f;
			return;
		}

		var next = Math.Max( target, current - TerrainWorldUnits.MetersToEngine( SlackReelMetersPerSecond ) * dt );
		_slackReelAskedLength = next;
		RequestSlackReel( next );
	}

	/// <summary>The rope length that is just slack at <paramref name="dist"/>: one unit past the constraint's taut band.</summary>
	static float SlackReelTarget( float dist )
	{
		// Constraint: taut when dist >= len - max(2, 0.02 len). Solve for len just above that, plus one unit.
		var len = Math.Max( dist + 2f, dist / 0.98f );
		return len + 1f;
	}

	void RequestSlackReel( float lengthEngine )
	{
		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			HostApplySlackReel( lengthEngine );
			return;
		}

		RpcRequestSlackReel( lengthEngine );
	}

	[Rpc.Host]
	void RpcRequestSlackReel( float lengthEngine )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostApplySlackReel( lengthEngine );
	}

	/// <summary>Host: shorten to the asked length - never longer, never well inside the distance the host sees.</summary>
	void HostApplySlackReel( float lengthEngine )
	{
		if ( !GrappleAttached || IsMovingTargetAttach || !float.IsFinite( lengthEngine ) )
			return;

		var hostDist = Vector3.DistanceBetween( GameObject.WorldPosition, ResolveGrappleAttachWorldPoint() );
		var floor = Math.Max( GetMinLengthEngine(), hostDist - SlackReelHostToleranceUnits );
		var next = Math.Clamp( lengthEngine, floor, GetHardMaxLengthEngine() );
		if ( next < GrappleRopeLengthEngine )
			GrappleRopeLengthEngine = next;
	}

	/// <summary><c>grapple_test</c> only: one owner slack-reel step of <paramref name="dt"/> seconds.</summary>
	internal void TestApplySlackReel( float dt ) => ApplySlackReel( dt );
}
