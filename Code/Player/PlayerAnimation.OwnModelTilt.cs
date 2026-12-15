using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The swing's aim on the player model. On a steep look the host tips a swing's hit path up or down about the pitch
/// pivot (shoulder height) (<see cref="PlayerCombat.GetMeleeSwingPitchDegrees"/>; near level it is the standard swing,
/// <see cref="PlayerCombat.MeleeLookPitchDegrees"/>). The body that is drawn has to aim
/// with it, or the weapon on screen and the hit part by the whole aim angle.
///
/// The body aims the way a body does (Mark 2026-12-04: "our rigging is stretching the player quite a bit when we look up
/// and perform actions"). The first version turned the whole upper body by the full aim - 45 to 50 degrees back when
/// looking 25 degrees up - about one point in the air (the host's pivot): a broken-back lean, and the chest pulled
/// 1.4-3.6 u off the spine. Now:
/// - the TRUNK leans only a share of the pitch (<see cref="OwnTiltTrunkShare"/>, at most
///   <see cref="OwnTiltTrunkMaxDegrees"/>), each spine bone about ITS OWN joint - spine_01 30 % of that, spine_02 up to
///   65 %, the chest all of it - so no bone gets longer or shorter; the HEAD looks up or down a bigger share, at the neck;
/// - the ARMS do the rest: each is turned about its shoulder by the full aim and then solved onto the host's path -
///   wrist where the path wants it, elbow on the side it was on, both arm bones at their own length. The host's pivot
///   sits at shoulder height, so this is what the path was describing all along: arms raised, not a spine folded;
/// - a SHOULDER that leaves its arm short of the path rises on its clavicle, about the clavicle's joint, just far
///   enough (leaning the trunk cannot do it: the shoulder has to go up, and an adaptive lean jumped between frames).
/// The hand keeps the full turn, so the weapon is drawn exactly on the host's path; only when an arm cannot reach does
/// the hand fall short (never stretch) - blade_test reports the stretch and the shortfall of every swing.
/// Bone overrides on the clean pose of the frame, set in OnPreRender; children of an overridden bone do not follow by
/// themselves, so every bone of the upper body is set.
/// </summary>
public partial class PlayerAnimation
{
	/// <summary>How much of the turn each spine bone under the chest has reached (the chest and all above it: all of it).</summary>
	const float OwnTiltSpine01 = 0.3f;
	const float OwnTiltSpine02 = 0.65f;
	/// <summary>Share of the swing's pitch the trunk leans by, and the most it leans (degrees); the arms take the rest.</summary>
	const float OwnTiltTrunkShare = 0.2f;
	const float OwnTiltTrunkMaxDegrees = 10f;
	/// <summary>Share of the swing's pitch the head looks up or down by, at the neck, and the most (degrees, trunk lean included).</summary>
	const float OwnTiltHeadShare = 0.6f;
	const float OwnTiltHeadMaxDegrees = 30f;
	/// <summary>Furthest a clavicle turns to bring its shoulder within the arm's reach of the path, degrees.</summary>
	const float OwnTiltClavicleMaxDegrees = 40f;
	/// <summary>The turn eases in over the start of a wind-up and out after the swing (seconds).</summary>
	const float OwnTiltBlendSeconds = 0.12f;

	enum OwnTiltPart : byte { Spine01, Spine02, Chest, Neck, Clavicle, UpperArm, Forearm, Hand }

	struct OwnTiltBone
	{
		public BoneCollection.Bone Bone;
		public OwnTiltPart Part;
		/// <summary>0 right, 1 left (arm parts).</summary>
		public int Side;
		/// <summary>Index of the parent in the list, -1 when the parent is not turned (the hips).</summary>
		public int Parent;
	}

	/// <summary>One arm this frame: where its joints were posed by the bent trunk and where the solve put them.</summary>
	struct OwnTiltArm
	{
		public bool Valid;
		public Vector3 Shoulder, ShoulderClean, ElbowClean, ElbowPosed, Elbow, Wrist, WristClean;
		public float Length;
		public Vector3 Target;
		public bool HasClavicle;
		public Vector3 ClavicleClean, ClavicleJoint;
		public Rotation ClavicleTurn;
		public Rotation UpperTurn, ForeTurn;
	}

	OwnTiltBone[] _ownTiltBones;
	Vector3[] _ownTiltDrawn;
	Vector3[] _ownTiltClean;
	BoneCollection.Bone _ownGripRBone, _ownGripLBone, _ownHandRBone, _ownHandLBone;
	BoneCollection.Bone _ownSpine01Bone, _ownSpine02Bone, _ownChestBone;
	BoneCollection.Bone _ownNeckBone;
	readonly BoneCollection.Bone[] _ownClavicleBones = new BoneCollection.Bone[2];
	readonly BoneCollection.Bone[] _ownUpperBones = new BoneCollection.Bone[2];
	readonly BoneCollection.Bone[] _ownForeBones = new BoneCollection.Bone[2];
	readonly BoneCollection.Bone[] _ownHandBones = new BoneCollection.Bone[2];
	readonly OwnTiltArm[] _ownTiltArms = new OwnTiltArm[2];
	float _ownTilt;
	float _ownTiltPitch;
	float _ownTiltAimYaw;
	float _ownTiltYaw;
	Vector3 _ownTiltPivot;
	bool _ownTiltApplied;

	// this frame's turn
	Rotation _ownTurn01, _ownTurn02, _ownTurnTrunk, _ownTurnFull, _ownTurnHead;
	Vector3 _ownJointNeck;
	Vector3 _ownJoint01, _ownJoint02, _ownJoint02Drawn, _ownJointChest, _ownJointChestDrawn;

	/// <summary>The grips and hands as drawn this frame (world, the tilt included): where the held weapon is placed and what
	/// <see cref="TryGetOwnBladeWorld"/> reads.</summary>
	Transform _ownGripRWorld, _ownGripLWorld, _ownHandRWorld, _ownHandLWorld;
	bool _ownGripsValid;
	Vector3 _ownElbowLWorld;
	bool _ownElbowLValid;
	Vector3 _ownElbowRWorld;
	bool _ownElbowRValid;
	Vector3 _ownHeldLocalPosition;
	Rotation _ownHeldLocalRotation = Rotation.Identity;

	/// <summary>
	/// blade_test: since the last <see cref="ResetOwnTiltPeaks"/>, the most any upper-body bone was drawn longer or shorter
	/// than its animated length (units; 0 = nothing stretched), and the furthest a hand fell short of the host's path
	/// because its arm could not reach (units): the hand that holds the weapon, and the other one. Only kept while
	/// swing_path_watch is on.
	/// </summary>
	internal float OwnTiltStretchPeak { get; private set; }
	internal float OwnTiltReachShortPeak { get; private set; }
	internal float OwnTiltOffHandShortPeak { get; private set; }
	internal string OwnTiltStretchBone { get; private set; } = "";
	internal void ResetOwnTiltPeaks()
	{
		OwnTiltStretchPeak = 0f;
		OwnTiltReachShortPeak = 0f;
		OwnTiltOffHandShortPeak = 0f;
		OwnTiltStretchBone = "";
		OwnStrikeWhileHeldPeak = 0f;
	}

	void BuildOwnTiltBones()
	{
		var bones = _ownModel.Model.Bones;
		_ownSpine01Bone = bones.GetBone( "spine_01" );
		_ownSpine02Bone = bones.GetBone( "spine_02" );
		_ownChestBone = bones.GetBone( "chest" );
		_ownNeckBone = bones.GetBone( "neck" );
		_ownClavicleBones[0] = bones.GetBone( "clavicle_r" );
		_ownClavicleBones[1] = bones.GetBone( "clavicle_l" );
		_ownUpperBones[0] = bones.GetBone( "upperarm_r" );
		_ownUpperBones[1] = bones.GetBone( "upperarm_l" );
		_ownForeBones[0] = bones.GetBone( "forearm_r" );
		_ownForeBones[1] = bones.GetBone( "forearm_l" );
		_ownHandBones[0] = bones.GetBone( "hand_r" );
		_ownHandBones[1] = bones.GetBone( "hand_l" );

		var list = new List<OwnTiltBone>();
		foreach ( var bone in bones.AllBones )
		{
			// the nearest of the named bones at or above this one decides how it is placed
			for ( var up = bone; up is not null; up = up.Parent )
			{
				var found = true;
				var entry = new OwnTiltBone { Bone = bone, Parent = -1 };
				if ( up == _ownHandBones[0] || up == _ownHandBones[1] ) { entry.Part = OwnTiltPart.Hand; entry.Side = up == _ownHandBones[1] ? 1 : 0; }
				else if ( up == _ownForeBones[0] || up == _ownForeBones[1] ) { entry.Part = OwnTiltPart.Forearm; entry.Side = up == _ownForeBones[1] ? 1 : 0; }
				else if ( up == _ownUpperBones[0] || up == _ownUpperBones[1] ) { entry.Part = OwnTiltPart.UpperArm; entry.Side = up == _ownUpperBones[1] ? 1 : 0; }
				else if ( up == _ownClavicleBones[0] || up == _ownClavicleBones[1] ) { entry.Part = OwnTiltPart.Clavicle; entry.Side = up == _ownClavicleBones[1] ? 1 : 0; }
				else if ( up == _ownNeckBone ) entry.Part = OwnTiltPart.Neck;
				else if ( up == _ownChestBone ) entry.Part = OwnTiltPart.Chest;
				else if ( up == _ownSpine02Bone ) entry.Part = OwnTiltPart.Spine02;
				else if ( up == _ownSpine01Bone ) entry.Part = OwnTiltPart.Spine01;
				else found = false;

				if ( !found )
					continue;
				list.Add( entry );
				break;
			}
		}

		_ownTiltBones = list.ToArray();
		for ( var i = 0; i < _ownTiltBones.Length; i++ )
		{
			for ( var j = 0; j < _ownTiltBones.Length; j++ )
			{
				if ( _ownTiltBones[j].Bone == _ownTiltBones[i].Bone.Parent )
					_ownTiltBones[i].Parent = j;
			}
		}

		_ownTiltDrawn = new Vector3[_ownTiltBones.Length];
		_ownTiltClean = new Vector3[_ownTiltBones.Length];
		_ownGripRBone = bones.GetBone( "grip_r" );
		_ownGripLBone = bones.GetBone( "grip_l" );
		_ownHandRBone = _ownHandBones[0];
		_ownHandLBone = _ownHandBones[1];
	}

	/// <summary>The turn of one share of the aim, world space: the host's basis( pitch, yaw ) x the strike's own turn onto
	/// the centre line, against the body's yaw.</summary>
	Rotation OwnTiltTurn( float degrees, float aimYaw, float share )
		=> new Angles( degrees * share, _ownTiltYaw, 0f ).ToRotation() * Rotation.FromYaw( aimYaw * share ) * Rotation.FromYaw( _ownTiltYaw ).Inverse;

	static Rotation OwnTurnBetween( Vector3 from, Vector3 to )
	{
		var a = from.Normal;
		var b = to.Normal;
		var axis = Vector3.Cross( a, b );
		var sin = axis.Length;
		var cos = Vector3.Dot( a, b );
		if ( sin < 1e-5f )
			return Rotation.Identity;
		return Rotation.FromAxis( axis / sin, MathF.Atan2( sin, cos ) * 180f / MathF.PI );
	}

	/// <summary>The chest and everything on it, placed by the bent trunk (before the arms are solved).</summary>
	Vector3 OwnChestPoint( Vector3 clean ) => _ownJointChestDrawn + _ownTurnTrunk * (clean - _ownJointChest);

	/// <summary>A point of an arm turned about its shoulder by the full aim (before the solve).</summary>
	static Vector3 OwnArmPoint( in OwnTiltArm arm, Rotation full, Vector3 clean ) => arm.Shoulder + full * (clean - arm.ShoulderClean);

	/// <summary>This frame's clean arm: joints, length, and where the host's path wants the wrist.</summary>
	void ReadOwnTiltArm( int side )
	{
		ref var arm = ref _ownTiltArms[side];
		arm.Valid = false;
		if ( _ownUpperBones[side] is null || _ownForeBones[side] is null || _ownHandBones[side] is null
		     || !_ownModel.TryGetBoneTransformAnimation( _ownUpperBones[side], out var upper )
		     || !_ownModel.TryGetBoneTransformAnimation( _ownForeBones[side], out var fore )
		     || !_ownModel.TryGetBoneTransformAnimation( _ownHandBones[side], out var hand ) )
			return;

		arm.ShoulderClean = upper.Position;
		arm.ElbowClean = fore.Position;
		arm.WristClean = hand.Position;
		arm.Length = (fore.Position - upper.Position).Length + (hand.Position - fore.Position).Length;
		arm.Target = _ownTiltPivot + _ownTurnFull * (hand.Position - _ownTiltPivot);
		arm.Valid = arm.Length > 0.02f;
	}

	/// <summary>Set the trunk's turns for a lean of <paramref name="trunk"/> degrees of pitch (the aim yaw rides on it).</summary>
	void SetOwnTrunkLean( float trunk, float aimYaw )
	{
		// each spine bone turns about its own joint; the joint above it rides on it
		_ownTurn01 = OwnTiltTurn( trunk, aimYaw, OwnTiltSpine01 );
		_ownTurn02 = OwnTiltTurn( trunk, aimYaw, OwnTiltSpine02 );
		_ownTurnTrunk = OwnTiltTurn( trunk, aimYaw, 1f );
		_ownJoint02Drawn = _ownJoint01 + _ownTurn01 * (_ownJoint02 - _ownJoint01);
		_ownJointChestDrawn = _ownJoint02Drawn + _ownTurn02 * (_ownJointChest - _ownJoint02);
	}

	/// <summary>
	/// Raise (or draw in) one shoulder on its clavicle, about the clavicle's own joint, just far enough for the arm to
	/// reach the host's path - what a shoulder does when the hand goes up. No further than <see cref="OwnTiltClavicleMaxDegrees"/>.
	/// </summary>
	void SolveOwnTiltClavicle( int side )
	{
		ref var arm = ref _ownTiltArms[side];
		arm.ClavicleTurn = Rotation.Identity;
		arm.HasClavicle = false;
		if ( !arm.Valid )
			return;
		var posed = OwnChestPoint( arm.ShoulderClean );
		arm.Shoulder = posed;
		if ( _ownClavicleBones[side] is null || !_ownModel.TryGetBoneTransformAnimation( _ownClavicleBones[side], out var clavicle ) )
			return;

		arm.HasClavicle = true;
		arm.ClavicleClean = clavicle.Position;
		arm.ClavicleJoint = OwnChestPoint( clavicle.Position );
		var reach = arm.Length - 0.05f;
		if ( (arm.Target - posed).Length <= reach )
			return;

		var from = posed - arm.ClavicleJoint;
		var to = arm.Target - arm.ClavicleJoint;
		if ( from.Length < 0.05f || to.Length < 0.05f )
			return;
		var axis = Vector3.Cross( from.Normal, to.Normal );
		if ( axis.Length < 1e-4f )
			return;
		axis = axis.Normal;
		var most = MathF.Min( OwnTiltClavicleMaxDegrees, MathF.Acos( Math.Clamp( Vector3.Dot( from.Normal, to.Normal ), -1f, 1f ) ) * 180f / MathF.PI );
		// the smallest turn that reaches (the distance to the target only falls as the shoulder turns toward it)
		float low = 0f, high = most;
		if ( (arm.Target - (arm.ClavicleJoint + Rotation.FromAxis( axis, most ) * from)).Length <= reach )
		{
			for ( var i = 0; i < 7; i++ )
			{
				var mid = (low + high) * 0.5f;
				if ( (arm.Target - (arm.ClavicleJoint + Rotation.FromAxis( axis, mid ) * from)).Length <= reach )
					high = mid;
				else
					low = mid;
			}
		}

		arm.ClavicleTurn = Rotation.FromAxis( axis, high );
		arm.Shoulder = arm.ClavicleJoint + arm.ClavicleTurn * from;
	}

	/// <summary>Solve one arm: wrist onto the host's path (the clean wrist turned about the host's pivot), bones at their length.</summary>
	void SolveOwnTiltArm( int side, int weaponSide )
	{
		ref var arm = ref _ownTiltArms[side];
		if ( !arm.Valid )
			return;
		arm.Valid = false;

		arm.ElbowPosed = OwnArmPoint( arm, _ownTurnFull, arm.ElbowClean );
		var wristPosed = OwnArmPoint( arm, _ownTurnFull, arm.WristClean );
		var target = arm.Target;

		var l1 = (arm.ElbowPosed - arm.Shoulder).Length;
		var l2 = (wristPosed - arm.ElbowPosed).Length;
		var reach = target - arm.Shoulder;
		var wanted = reach.Length;
		if ( l1 < 0.01f || l2 < 0.01f || wanted < 0.01f )
			return;

		var n = reach / wanted;
		var dist = Math.Clamp( wanted, MathF.Abs( l1 - l2 ) + 0.01f, l1 + l2 - 0.01f );
		var along = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist);
		var out2 = MathF.Sqrt( MathF.Max( 0f, l1 * l1 - along * along ) );
		// the elbow stays on the side of the shoulder-wrist line it was posed on
		var pole = arm.ElbowPosed - arm.Shoulder;
		pole -= n * Vector3.Dot( pole, n );
		if ( pole.Length < 0.05f )
			pole = Vector3.Cross( n, Vector3.Up );
		if ( pole.Length < 0.05f )
			pole = Vector3.Cross( n, Vector3.Forward );
		arm.Elbow = arm.Shoulder + n * along + pole.Normal * out2;
		arm.Wrist = arm.Shoulder + n * dist;
		arm.UpperTurn = OwnTurnBetween( arm.ElbowPosed - arm.Shoulder, arm.Elbow - arm.Shoulder );
		arm.ForeTurn = OwnTurnBetween( wristPosed - arm.ElbowPosed, arm.Wrist - arm.Elbow );
		arm.Valid = true;

		if ( GameHacks.SwingPathWatch )
		{
			if ( side == weaponSide )
				OwnTiltReachShortPeak = Math.Max( OwnTiltReachShortPeak, wanted - dist );
			else
				OwnTiltOffHandShortPeak = Math.Max( OwnTiltOffHandShortPeak, wanted - dist );
		}
	}

	/// <summary>Where one upper-body bone is drawn this frame, from its clean (animated) world transform.</summary>
	Transform OwnTiltDrawn( OwnTiltPart part, int side, Transform tx )
	{
		switch ( part )
		{
			case OwnTiltPart.Spine01:
				return new Transform( _ownJoint01 + _ownTurn01 * (tx.Position - _ownJoint01), _ownTurn01 * tx.Rotation, tx.Scale );
			case OwnTiltPart.Spine02:
				return new Transform( _ownJoint02Drawn + _ownTurn02 * (tx.Position - _ownJoint02), _ownTurn02 * tx.Rotation, tx.Scale );
			case OwnTiltPart.Chest:
				return new Transform( OwnChestPoint( tx.Position ), _ownTurnTrunk * tx.Rotation, tx.Scale );
			case OwnTiltPart.Neck:
				// the head looks further up or down than the trunk leans, about the neck's own joint
				return new Transform( OwnChestPoint( _ownJointNeck ) + _ownTurnHead * (tx.Position - _ownJointNeck), _ownTurnHead * tx.Rotation, tx.Scale );
		}

		var arm = _ownTiltArms[side];
		if ( !arm.Valid )
			return new Transform( OwnChestPoint( tx.Position ), _ownTurnTrunk * tx.Rotation, tx.Scale );
		switch ( part )
		{
			case OwnTiltPart.Clavicle:
				if ( !arm.HasClavicle )
					return new Transform( OwnChestPoint( tx.Position ), _ownTurnTrunk * tx.Rotation, tx.Scale );
				return new Transform( arm.ClavicleJoint + arm.ClavicleTurn * (OwnChestPoint( tx.Position ) - arm.ClavicleJoint), arm.ClavicleTurn * _ownTurnTrunk * tx.Rotation, tx.Scale );
			case OwnTiltPart.UpperArm:
				return new Transform( arm.Shoulder + arm.UpperTurn * (OwnArmPoint( arm, _ownTurnFull, tx.Position ) - arm.Shoulder), arm.UpperTurn * _ownTurnFull * tx.Rotation, tx.Scale );
			case OwnTiltPart.Forearm:
				return new Transform( arm.Elbow + arm.ForeTurn * (OwnArmPoint( arm, _ownTurnFull, tx.Position ) - arm.ElbowPosed), arm.ForeTurn * _ownTurnFull * tx.Rotation, tx.Scale );
			default:
				// the hand and all it carries: turned exactly as the host's path is
				return new Transform( arm.Wrist + _ownTurnFull * (tx.Position - arm.WristClean), _ownTurnFull * tx.Rotation, tx.Scale );
		}
	}

	/// <summary>OnPreRender, after the frame's bones: aim the upper body with the swing and note where the hands are drawn.</summary>
	void ApplyOwnSwingTilt()
	{
		if ( _ownTiltBones is null )
			BuildOwnTiltBones();

		var combat = ResolveCombat();
		var swinging = combat.IsValid() && (_swordCocked || _swordStrikeStarted);
		if ( swinging )
		{
			// the same pitch, yaw and pivot the host's hit path is placed with (MeleeAttackPath.TransformLocalToWorld)
			_ownTiltPitch = combat.GetMeleeSwingPitchDegrees( _swordAttackType );
			_ownTiltAimYaw = combat.GetMeleeAimYawDegrees( _swordAttackType );
			_ownTiltYaw = combat.GetMeleeCombatBasisYaw( _swordAttackType );
			_ownTiltPivot = WorldPosition + Vector3.Up * MeleeAttackPath.GetPitchPivotHeightLocal( combat, _swordAttackType );
		}

		// held through the strike's follow-through while its layer eases out; eased both ways
		_ownTilt = MathX.Approach( _ownTilt, swinging || _ownStrike > 0f ? 1f : 0f, Time.Delta / OwnTiltBlendSeconds );
		var eased = _ownTilt * _ownTilt * (3f - 2f * _ownTilt);
		var degrees = _ownTiltPitch * eased;
		var aimYaw = _ownTiltAimYaw * eased;
		var tilting = MathF.Abs( degrees ) > 0.02f || MathF.Abs( aimYaw ) > 0.02f;

		_ownTilting = false;
		if ( !tilting && _ownTiltApplied )
		{
			_ownModel.SceneModel?.ClearBoneOverrides();
			_ownTiltApplied = false;
		}

		if ( tilting
		     && _ownModel.TryGetBoneTransformAnimation( _ownSpine01Bone, out var s1 )
		     && _ownModel.TryGetBoneTransformAnimation( _ownSpine02Bone, out var s2 )
		     && _ownModel.TryGetBoneTransformAnimation( _ownChestBone, out var chest ) )
		{
			_ownTurnFull = OwnTiltTurn( degrees, aimYaw, 1f );
			_ownJoint01 = s1.Position;
			_ownJoint02 = s2.Position;
			_ownJointChest = chest.Position;
			var weaponSide = _ownHeld.IsValid() ? (_ownHeldBone == "grip_l" ? 1 : 0) : (_swordAttackType == MeleeAttackTypes.Left ? 1 : 0);
			ReadOwnTiltArm( 0 );
			ReadOwnTiltArm( 1 );
			var lean = Math.Clamp( degrees * OwnTiltTrunkShare, -OwnTiltTrunkMaxDegrees, OwnTiltTrunkMaxDegrees );
			SetOwnTrunkLean( lean, aimYaw );
			_ownTurnHead = OwnTiltTurn( Math.Clamp( degrees * OwnTiltHeadShare, -OwnTiltHeadMaxDegrees, OwnTiltHeadMaxDegrees ), aimYaw, 1f );
			_ownJointNeck = _ownNeckBone is not null && _ownModel.TryGetBoneTransformAnimation( _ownNeckBone, out var neck ) ? neck.Position : _ownJointChest;
			SolveOwnTiltClavicle( 0 );
			SolveOwnTiltClavicle( 1 );
			SolveOwnTiltArm( 0, weaponSide );
			SolveOwnTiltArm( 1, weaponSide );

			var world = _ownModel.WorldTransform;
			var measure = GameHacks.SwingPathWatch;
			for ( var i = 0; i < _ownTiltBones.Length; i++ )
			{
				var entry = _ownTiltBones[i];
				if ( !_ownModel.TryGetBoneTransformAnimation( entry.Bone, out var tx ) )
				{
					_ownTiltDrawn[i] = _ownTiltClean[i] = default;
					continue;
				}

				var drawn = OwnTiltDrawn( entry.Part, entry.Side, tx );
				_ownModel.SetBoneTransform( entry.Bone, world.ToLocal( drawn ) );
				_ownTiltDrawn[i] = drawn.Position;
				_ownTiltClean[i] = tx.Position;
			}

			if ( measure )
				MeasureOwnTiltStretch();
			_ownTiltApplied = true;
			_ownTilting = true;
		}
		else
		{
			tilting = false;
		}

		_ownGripsValid = TiltedOwnBone( _ownGripRBone, 0, tilting, out _ownGripRWorld )
		                 & TiltedOwnBone( _ownGripLBone, 1, tilting, out _ownGripLWorld )
		                 & TiltedOwnBone( _ownHandRBone, 0, tilting, out _ownHandRWorld )
		                 & TiltedOwnBone( _ownHandLBone, 1, tilting, out _ownHandLWorld );

		// the left elbow as drawn: with the wrist, the forearm the grapple gauntlet is strapped to
		_ownElbowLValid = false;
		if ( _ownForeBones[1] is not null && _ownModel.TryGetBoneTransformAnimation( _ownForeBones[1], out var foreL ) )
		{
			_ownElbowLWorld = (tilting ? OwnTiltDrawn( OwnTiltPart.Forearm, 1, foreL ) : foreL).Position;
			_ownElbowLValid = true;
		}

		// the right elbow as drawn: the right wrist blade sits on this forearm (PlayerAnimation.WristBlade.cs)
		_ownElbowRValid = false;
		if ( _ownForeBones[0] is not null && _ownModel.TryGetBoneTransformAnimation( _ownForeBones[0], out var foreR ) )
		{
			_ownElbowRWorld = (tilting ? OwnTiltDrawn( OwnTiltPart.Forearm, 0, foreR ) : foreR).Position;
			_ownElbowRValid = true;
		}
	}

	/// <summary>The swing tilt wrote this frame's upper body (the grapple arm then starts from the tilted bones).</summary>
	bool _ownTilting;
	bool _ownGrappleArmApplied;

	/// <summary>
	/// The player model's left arm down the rope (Mark 2026-11-19: "as the anchor point moves around the player, the
	/// players arm should move to follow it"; 2026-12-10: "the arm doesnt move when were connected and swaying around, its
	/// like cranked behind us"). <see cref="SolveGrappleArm"/> only ever posed the engine body, which a player does not
	/// show; this body kept the clip's arm, straight up over the shoulder whatever the rope did. Same rule here: wrist on
	/// the line from the shoulder to the anchor at nearly full reach, inside what a left arm can do, elbow out and down,
	/// blended in by the same <see cref="_grappleAim01"/>. Both arm bones keep their length; the hand keeps the forearm's
	/// turn. OnPreRender, after <see cref="ApplyOwnSwingTilt"/>, whose drawn left hand / grip / elbow it replaces (the
	/// gauntlet and the rope are placed from those).
	/// </summary>
	void ApplyOwnGrappleArm()
	{
		var weight = _grappleAnchorValid ? _grappleAim01 * _grappleAim01 * (3f - 2f * _grappleAim01) : 0f;
		if ( weight <= 1e-3f || _ownFirstPerson || _ownTiltBones is null
		     || _ownUpperBones[1] is null || _ownForeBones[1] is null || _ownHandBones[1] is null )
		{
			if ( _ownGrappleArmApplied )
			{
				_ownGrappleArmApplied = false;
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
		var toAnchor = _grappleAnchor - shoulder;
		if ( l1 < 0.01f || l2 < 0.01f || toAnchor.LengthSquared < 1f )
			return;

		// what a left arm can do: anywhere within the cone around "forward and out to the left"
		var bodyRot = _ownModel.WorldRotation;
		var comfortable = (bodyRot.Forward * 0.6f + bodyRot.Left * 0.75f + bodyRot.Up * 0.15f).Normal;
		var dir = toAnchor.Normal;
		var maxAngle = Math.Clamp( GrappleArmReachDegrees, 60f, 180f );
		var angle = MathF.Acos( Math.Clamp( Vector3.Dot( dir, comfortable ), -1f, 1f ) ) * (180f / MathF.PI);
		if ( angle > maxAngle )
		{
			var axis = Vector3.Cross( comfortable, dir );
			axis = axis.LengthSquared < 1e-6f ? bodyRot.Up : axis.Normal;
			dir = Rotation.FromAxis( axis, maxAngle ) * comfortable;
		}

		var target = Vector3.Lerp( wrist, shoulder + dir * ((l1 + l2) * 0.97f), Math.Clamp( weight, 0f, 1f ) );
		var reach = target - shoulder;
		var wanted = reach.Length;
		if ( wanted < 0.01f )
			return;

		var n = reach / wanted;
		var dist = Math.Clamp( wanted, MathF.Abs( l1 - l2 ) + 0.01f, l1 + l2 - 0.01f );
		var along = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist);
		var out2 = MathF.Sqrt( MathF.Max( 0f, l1 * l1 - along * along ) );
		// elbow out to the left and down, as a braced arm holds a line; eased in from where the clip has it
		var braced = bodyRot.Left * 0.5f + Vector3.Down * 0.85f;
		braced -= n * Vector3.Dot( braced, n );
		var posed = elbow - shoulder;
		posed -= n * Vector3.Dot( posed, n );
		var pole = posed.Length < 0.05f ? braced : Vector3.Lerp( posed.Normal, braced.Length < 0.05f ? posed.Normal : braced.Normal, weight );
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

		_ownGrappleArmApplied = true;
		if ( _ownGripsValid )
		{
			_ownHandLWorld = new Transform( newWrist + foreTurn * (_ownHandLWorld.Position - wrist), foreTurn * _ownHandLWorld.Rotation, _ownHandLWorld.Scale );
			_ownGripLWorld = new Transform( newWrist + foreTurn * (_ownGripLWorld.Position - wrist), foreTurn * _ownGripLWorld.Rotation, _ownGripLWorld.Scale );
		}

		_ownElbowLWorld = newElbow;
		_ownElbowLValid = true;
	}

	/// <summary>blade_test: how far any drawn bone's distance to its parent is from its animated one.</summary>
	void MeasureOwnTiltStretch()
	{
		for ( var i = 0; i < _ownTiltBones.Length; i++ )
		{
			var entry = _ownTiltBones[i];
			Vector3 parentDrawn, parentClean;
			if ( entry.Parent >= 0 )
			{
				parentDrawn = _ownTiltDrawn[entry.Parent];
				parentClean = _ownTiltClean[entry.Parent];
			}
			else if ( entry.Bone.Parent is not null && _ownModel.TryGetBoneTransformAnimation( entry.Bone.Parent, out var parent ) )
			{
				parentDrawn = parentClean = parent.Position;
			}
			else
			{
				continue;
			}

			var stretch = MathF.Abs( (_ownTiltDrawn[i] - parentDrawn).Length - (_ownTiltClean[i] - parentClean).Length );
			if ( stretch > OwnTiltStretchPeak )
			{
				OwnTiltStretchPeak = stretch;
				OwnTiltStretchBone = entry.Bone.Name;
			}
		}
	}

	bool TiltedOwnBone( BoneCollection.Bone bone, int side, bool tilting, out Transform drawn )
	{
		drawn = default;
		if ( bone is null || !_ownModel.TryGetBoneTransformAnimation( bone, out var tx ) )
			return false;
		drawn = tilting ? OwnTiltDrawn( OwnTiltPart.Hand, side, tx ) : tx;
		return true;
	}

	/// <summary>The held weapon on the grip as it is drawn this frame (the bone object under it does not carry the override).</summary>
	void PlaceOwnHeldOnDrawnGrip()
	{
		if ( !_ownHeld.IsValid() || !_ownGripsValid )
			return;
		var grip = _ownHeldBone == "grip_l" ? _ownGripLWorld : _ownGripRWorld;
		_ownHeld.WorldRotation = grip.Rotation * _ownHeldLocalRotation;
		_ownHeld.WorldPosition = grip.Position + grip.Rotation * _ownHeldLocalPosition;
	}
}
