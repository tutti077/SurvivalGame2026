using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The F punch on the player model (Mark 2026-12-28: "make the punch animation only move the left arm, and make it
/// telegraph that hit too? We should pull back for .3s then release a quick hit"). With the punch tell on
/// (<c>combat_punch</c>, a combat feel part) the body keeps whatever it was showing (the carry, the stance, the held
/// weapon in the right fist) and only the left arm moves, as a bone override after the swing tilt, like the grapple arm:
/// <list type="bullet">
/// <item>the pull back: from where the clip holds the left wrist to a fist drawn back beside the ribs, the elbow back and
/// down, over the punch windup less <see cref="PunchReleaseSeconds"/> (0.3 of the 0.4 s), with the windup tell's shape
/// (80 % of the way in the first 20 %, then the creep: <see cref="WindupTellShape"/>);</item>
/// <item>the release: out to a nearly straight arm at shoulder height in <see cref="PunchReleaseSeconds"/>, speeding up, so
/// the fist arrives as the host lands the hit (<see cref="PlayerCombat.PunchWindupSeconds"/> after the press);</item>
/// <item>held out <see cref="PunchHoldSeconds"/>, then eased back to the clip over <see cref="PunchReturnSeconds"/>.</item>
/// </list>
/// The clock is the punch sequence's own time on the hidden engine body (every peer plays it from the press). Off, the
/// punch shows the fist set's left hook on the whole upper body, as before (PlayerAnimation.OwnModel.cs).
/// </summary>
public sealed partial class PlayerAnimation
{
	/// <summary>The release: chamber to full reach in this long, ending as the hit lands.</summary>
	const float PunchReleaseSeconds = 0.1f;
	const float PunchHoldSeconds = 0.12f;
	const float PunchReturnSeconds = 0.28f;

	// Wrist targets about the left shoulder, as shares of the arm's length (forward, left, up of the body).
	static readonly Vector3 PunchChamber = new( -0.18f, 0.20f, -0.36f );     // fist drawn back beside the ribs
	static readonly Vector3 PunchReach = new( 0.97f, -0.16f, 0.04f );        // out in front at shoulder height, a little in
	// Where the elbow leans (forward, left, up): back and down in the chamber, down under the arm at full reach.
	static readonly Vector3 PunchChamberElbow = new( -0.7f, 0.35f, -0.65f );
	static readonly Vector3 PunchReachElbow = new( 0f, 0.35f, -0.95f );

	bool _ownPunchArmApplied;
	/// <summary>When the punch being drawn started (local clock; NaN = none), and its windup then.</summary>
	double _ownPunchStartAt = double.NaN;
	float _ownPunchWindup = 0.4f;

	/// <summary>The punch tell is on and the punch sequence is playing: the body is not switched to the fist set for it.</summary>
	bool OwnPunchArmShown =>
		GameHacks.CombatFeelOn( CombatFeelPart.PunchTell ) && IsPlayingCombatSequence( CombatRecoveryAnims.MeleePunchLeft );

	/// <summary>
	/// The punch's own clock: started from the punch sequence's time on the engine body (so a peer that heard of it late
	/// is as far in as the clip), restarted when a new punch restarts that clip, and run on past the clip's end until the
	/// arm has eased back.
	/// </summary>
	float OwnPunchSeconds( SkinnedModelRenderer body, PlayerCombat combat )
	{
		var now = Time.NowDouble;
		if ( OwnPunchArmShown )
		{
			var clip = Math.Max( 0f, body.Sequence.Time );
			var mine = double.IsNaN( _ownPunchStartAt ) ? double.MaxValue : now - _ownPunchStartAt;
			if ( double.IsNaN( _ownPunchStartAt ) || clip + 0.05f < mine )
			{
				_ownPunchStartAt = now - clip;
				_ownPunchWindup = combat.PunchWindupSeconds;
			}
		}

		if ( double.IsNaN( _ownPunchStartAt ) )
			return -1f;
		var t = (float)(now - _ownPunchStartAt);
		if ( t > _ownPunchWindup + PunchHoldSeconds + PunchReturnSeconds + 0.1f )
		{
			_ownPunchStartAt = double.NaN;
			return -1f;
		}

		return t;
	}

	/// <summary>
	/// The punch's left wrist (shares of the arm's length about the shoulder, body axes), its elbow lean and how much of
	/// the override shows, <paramref name="t"/> s into the punch. False once it has eased back out.
	/// </summary>
	internal static bool PunchArmAt( float t, float windup, out Vector3 wrist, out Vector3 elbow, out float weight,
		out float fromClip )
	{
		var pull = Math.Max( 0.05f, windup - PunchReleaseSeconds );
		var hit = pull + PunchReleaseSeconds;
		wrist = PunchChamber;
		elbow = PunchChamberElbow;
		weight = 1f;
		fromClip = 0f;
		if ( t < 0f )
		{
			weight = 0f;
			return false;
		}

		if ( t < pull )
		{
			// from the clip's wrist to the chamber: the windup tell's shape (fromClip = how much of the clip is left)
			var s = WindupTellShape( t / pull );
			fromClip = 1f - s;
			return true;
		}

		if ( t < hit )
		{
			var u = (t - pull) / PunchReleaseSeconds;
			var k = u * u;                                   // speeding up: fastest at the hit
			wrist = Vector3.Lerp( PunchChamber, PunchReach, k );
			elbow = Vector3.Lerp( PunchChamberElbow, PunchReachElbow, k );
			return true;
		}

		wrist = PunchReach;
		elbow = PunchReachElbow;
		var back = t - hit - PunchHoldSeconds;
		if ( back <= 0f )
			return true;
		var w = 1f - Math.Clamp( back / PunchReturnSeconds, 0f, 1f );
		weight = w * w * (3f - 2f * w);
		return weight > 1e-3f;
	}

	/// <summary>OnPreRender, after the swing tilt and the grapple arm: the punch's left arm (see the type's summary).</summary>
	void ApplyOwnPunchArm()
	{
		var body = ResolveBody();
		var combat = ResolveCombat();
		var t = body.IsValid() && combat.IsValid() && GameHacks.CombatFeelOn( CombatFeelPart.PunchTell ) ? OwnPunchSeconds( body, combat ) : -1f;
		var shown = t >= 0f && !_ownFirstPerson && !_grappleAnchorValid
		            && _ownTiltBones is not null && _ownUpperBones[1] is not null && _ownForeBones[1] is not null
		            && _ownHandBones[1] is not null;
		var weight = 0f;
		Vector3 wristShare = default, elbowShare = default;
		var fromClip = 0f;
		if ( shown )
			shown = PunchArmAt( t, _ownPunchWindup, out wristShare, out elbowShare, out weight, out fromClip );

		if ( !shown || weight <= 1e-3f )
		{
			if ( _ownPunchArmApplied )
			{
				_ownPunchArmApplied = false;
				// the swing tilt writes its own bones again next frame if it is on
				if ( !_ownTilting )
					_ownModel.SceneModel?.ClearBoneOverrides();
			}

			return;
		}

		if ( !_ownModel.TryGetBoneTransformAnimation( _ownUpperBones[1], out var upperTx )
		     || !_ownModel.TryGetBoneTransformAnimation( _ownForeBones[1], out var foreTx )
		     || !_ownModel.TryGetBoneTransformAnimation( _ownHandBones[1], out var handTx ) )
			return;

		var tilting = _ownTilting;
		var shoulder = (tilting ? OwnTiltDrawn( OwnTiltPart.UpperArm, 1, upperTx ) : upperTx).Position;
		var elbow = (tilting ? OwnTiltDrawn( OwnTiltPart.Forearm, 1, foreTx ) : foreTx).Position;
		var wrist = (tilting ? OwnTiltDrawn( OwnTiltPart.Hand, 1, handTx ) : handTx).Position;
		var l1 = (elbow - shoulder).Length;
		var l2 = (wrist - elbow).Length;
		if ( l1 < 0.01f || l2 < 0.01f )
			return;

		var bodyRot = _ownModel.WorldRotation;
		Vector3 Axes( Vector3 v ) => bodyRot.Forward * v.x + bodyRot.Left * v.y + bodyRot.Up * v.z;
		var length = l1 + l2;
		var goal = shoulder + Axes( wristShare ) * length;
		// the pull back starts from where the clip holds the hand; the whole override fades out on the way back
		var target = Vector3.Lerp( wrist, Vector3.Lerp( goal, wrist, fromClip ), weight );
		var reach = target - shoulder;
		var wanted = reach.Length;
		if ( wanted < 0.01f )
			return;

		var n = reach / wanted;
		var dist = Math.Clamp( wanted, MathF.Abs( l1 - l2 ) + 0.01f, l1 + l2 - 0.01f );
		var along = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist);
		var out2 = MathF.Sqrt( MathF.Max( 0f, l1 * l1 - along * along ) );
		var lean = Axes( elbowShare );
		lean -= n * Vector3.Dot( lean, n );
		var posed = elbow - shoulder;
		posed -= n * Vector3.Dot( posed, n );
		var mix = weight * (1f - fromClip);
		var pole = posed.Length < 0.05f ? lean : Vector3.Lerp( posed.Normal, lean.Length < 0.05f ? posed.Normal : lean.Normal, mix );
		if ( pole.Length < 0.05f )
			pole = Vector3.Cross( n, bodyRot.Forward );
		var newElbow = shoulder + n * along + pole.Normal * out2;
		var newWrist = shoulder + n * dist;
		var upperTurn = OwnTurnBetween( elbow - shoulder, newElbow - shoulder );
		var foreTurn = OwnTurnBetween( wrist - elbow, newWrist - newElbow );

		var world = _ownModel.WorldTransform;
		for ( var i = 0; i < _ownTiltBones.Length; i++ )
		{
			var entry = _ownTiltBones[i];
			// shoulderfold_l sits on the clavicle at the shoulder joint and carries half the upper arm's turn (the clips bake it)
			var fold = entry.Part == OwnTiltPart.Clavicle && entry.Bone.Name == "shoulderfold_l";
			if ( entry.Side != 1 || (!fold && entry.Part is not (OwnTiltPart.UpperArm or OwnTiltPart.Forearm or OwnTiltPart.Hand))
			     || !_ownModel.TryGetBoneTransformAnimation( entry.Bone, out var tx ) )
				continue;

			if ( tilting )
				tx = OwnTiltDrawn( entry.Part, 1, tx );
			var drawn = entry.Part switch
			{
				OwnTiltPart.Clavicle => new Transform( tx.Position, Rotation.Slerp( Rotation.Identity, upperTurn, 0.5f ) * tx.Rotation, tx.Scale ),
				OwnTiltPart.UpperArm => new Transform( shoulder + upperTurn * (tx.Position - shoulder), upperTurn * tx.Rotation, tx.Scale ),
				OwnTiltPart.Forearm => new Transform( newElbow + foreTurn * (tx.Position - elbow), foreTurn * tx.Rotation, tx.Scale ),
				_ => new Transform( newWrist + foreTurn * (tx.Position - wrist), foreTurn * tx.Rotation, tx.Scale ),
			};
			_ownModel.SetBoneTransform( entry.Bone, world.ToLocal( drawn ) );
		}

		_ownPunchArmApplied = true;
		if ( _ownGripsValid )
		{
			_ownHandLWorld = new Transform( newWrist + foreTurn * (_ownHandLWorld.Position - wrist), foreTurn * _ownHandLWorld.Rotation, _ownHandLWorld.Scale );
			_ownGripLWorld = new Transform( newWrist + foreTurn * (_ownGripLWorld.Position - wrist), foreTurn * _ownGripLWorld.Rotation, _ownGripLWorld.Scale );
		}

		_ownElbowLWorld = newElbow;
		_ownElbowLValid = true;
	}
}
