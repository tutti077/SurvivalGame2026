using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The wingsuit's wing (Mark 2026-12-01: "a thin band that stretches from elbow to elbow up and around the top of the
/// shoulder blade just below the neck, when the wingsuit is deployed the vinyl wingsuit thing should deploy from that and
/// the player does a kinda t pose position like their arms are their wings. When they turn i want it to kinda twist a
/// little bit, not just be a flat thing").
/// <list type="bullet">
/// <item><b>The band</b> is painted on the pawn's stasis suit (material group <c>wingsuit_band</c>, authored on the
/// prefab; <c>Blender/scripts/create_stasis_suit.py</c>), so it is worn all the time and bends with the body. Players are
/// drawn with the player model (<c>player_body_v3</c>), which has no such suit: there no wing is drawn at all, stowed or
/// out (<see cref="WingsuitMembraneOnPlayerModel"/>, off). Stowed it was a strip rolled up along the band's line, a black
/// line across the back (Mark 2026-12-17, removed then); opened, the same dark sheet unrolled out of the back from that
/// line to the ankles (Mark 2026-12-22: "Wingsuit still has the black thing that comes out of the players back when it
/// deploys, remove that"). The glide pose and the turn twist stay.</item>
/// <item><b>The membrane</b> is one small sheet rebuilt every frame from the body's bones while
/// <see cref="PlayerMovement.IsWingsuitDeployed"/>: its top edge runs along the band (elbow, shoulder, under the neck,
/// shoulder, elbow), its trailing edge is at the ankles, and it bellies up over the back with a light flutter. Opening
/// it unrolls from the band to the ankles in <see cref="WingsuitMembraneDeploySeconds"/>; stowing rolls it back up.</item>
/// <item><b>The twist</b>: in a turn the shoulders roll further into the bank than the hips and the arms further again,
/// the chest also yaws into the turn and the legs swing to the inside of it, so the body curves along the turn
/// (bone overrides on <c>spine_1</c>, the upper arms and the upper legs, read from the animation pose); the band no
/// longer lies in one plane with the ankles and the sheet between them is a twisted surface. The turn is read from the pawn root the
/// movement owner already banks and yaws (its roll plus its yaw rate), which every peer has - nothing new is synced, and
/// the root, the camera and <c>EyeAngles</c> are only read.</item>
/// </list>
/// Presentation only, built locally on every peer (the object is never networked).
/// </summary>
public sealed partial class PlayerAnimation
{
	const string WingsuitMembraneMaterialPath = "models/player/wingsuit/wingsuit_membrane.vmat";

	/// <summary>Quads across the sheet (elbow to elbow) and from the band to the trailing edge.</summary>
	const int WingsuitMembraneColumns = 16;
	const int WingsuitMembraneRows = 8;

	[Property, Group( "Wingsuit Wing" ), Title( "Membrane: deploy time (s)" ), Range( 0.05f, 1.5f ), Step( 0.05f )]
	public float WingsuitMembraneDeploySeconds { get; set; } = 0.35f;

	[Property, Group( "Wingsuit Wing" ), Title( "Membrane: stow time (s)" ), Range( 0.05f, 1.5f ), Step( 0.05f )]
	public float WingsuitMembraneStowSeconds { get; set; } = 0.2f;

	[Property, Group( "Wingsuit Wing" ), Title( "Membrane: belly over the back (m)" ), Range( 0f, 0.4f ), Step( 0.01f ), Description( "How far the middle of the sheet lifts off the line from the band to the ankles." )]
	public float WingsuitMembraneBellyMeters { get; set; } = 0.09f;

	[Property, Group( "Wingsuit Wing" ), Title( "Membrane: flutter (m)" ), Range( 0f, 0.1f ), Step( 0.005f )]
	public float WingsuitMembraneFlutterMeters { get; set; } = 0.02f;

	[Property, Group( "Wingsuit Wing" ), Title( "Twist: shoulders (x bank)" ), Range( 0f, 0.6f ), Step( 0.01f ), Description( "Extra roll of the chest and arms, as a share of the turn's bank." )]
	public float WingsuitTwistShoulders { get; set; } = 0.35f;

	[Property, Group( "Wingsuit Wing" ), Title( "Twist: arms (x bank)" ), Range( 0f, 0.6f ), Step( 0.01f ), Description( "Extra roll of the arms on top of the shoulders." )]
	public float WingsuitTwistArms { get; set; } = 0.3f;

	[Property, Group( "Wingsuit Wing" ), Title( "Twist: chest yaw into the turn (x bank)" ), Range( 0f, 0.6f ), Step( 0.01f ), Description( "The chest and head turn toward the inside of the turn, as a share of the turn's bank." )]
	public float WingsuitTwistChestYaw { get; set; } = 0.25f;

	[Property, Group( "Wingsuit Wing" ), Title( "Twist: legs to the inside (x bank)" ), Range( 0f, 0.6f ), Step( 0.01f ), Description( "The legs swing toward the inside of the turn, so the body curves along it." )]
	public float WingsuitTwistLegs { get; set; } = 0.3f;

	[Property, Group( "Wingsuit Wing" ), Title( "Twist: follow rate (1/s)" ), Range( 2f, 30f ), Step( 1f ), Description( "How fast the twist follows the turn; higher = tighter on the input." )]
	public float WingsuitTwistFollowRate { get; set; } = 10f;

	[Property, Group( "Wingsuit Wing" ), Title( "Twist: bank per turn rate (deg per deg/s)" ), Range( 0f, 1f ), Step( 0.01f ), Description( "A turn with no bank on the root (the drag and drift suits, a flat mouse turn) still twists: this much bank is read from each degree per second of turn." )]
	public float WingsuitTwistYawGain { get; set; } = 0.3f;

	[Property, Group( "Wingsuit Wing" ), Title( "Twist: max bank from turn rate (deg)" ), Range( 0f, 60f ), Step( 1f )]
	public float WingsuitTwistYawMaxDegrees { get; set; } = 25f;

	GameObject _wingsuitMembrane;
	Mesh _wingsuitMembraneMesh;
	ModelRenderer _wingsuitMembraneRenderer;
	bool _ownWingsuitTwistSet;
	/// <summary>The player model's bones the twist turns, by what turns them (built once per body).</summary>
	(BoneCollection.Bone Bone, int Kind)[] _ownWingsuitBones;
	SkinnedModelRenderer _ownWingsuitBonesFor;

	/// <summary>
	/// Draw the wing's sheet on the player model (<c>player_body_v3</c>). Off: the sheet is the old stasis suit's wing, a
	/// dark sheet that unrolled out of the back between the shoulders and down to the ankles on deploy, and Mark asked for it
	/// gone (2026-12-17: "using the Wingsuit thing from the last player model even though it doesn't make sense here";
	/// 2026-12-22: "the black thing that comes out of the players back when it deploys, remove that"). The glide clip, the
	/// laid-flat body and the turn twist do not depend on it. Kept as a switch until the player model has a wing of its own.
	/// </summary>
	[Property, Group( "Wingsuit Wing" ), Title( "Membrane: draw on the player model" )]
	public bool WingsuitMembraneOnPlayerModel { get; set; } = false;

	[Property, Group( "Wingsuit Wing" ), Title( "Band: width when stowed (m)" ), Range( 0.01f, 0.12f ), Step( 0.005f ), Description( "The rolled-up wing worn across the back from elbow to elbow on the player model." )]
	public float WingsuitBandWidthMeters { get; set; } = 0.045f;

	/// <summary>The bones the wing is built from, per body: the engine human's and the player model's (player_body_v3).</summary>
	sealed class WingsuitRig
	{
		public string Spine, UpperL, UpperR, LowerL, LowerR, AnkleL, AnkleR, LegL, LegR;
	}

	static readonly WingsuitRig WingsuitEngineRig = new()
	{
		Spine = "spine_1", UpperL = "arm_upper_L", UpperR = "arm_upper_R", LowerL = "arm_lower_L", LowerR = "arm_lower_R",
		AnkleL = "ankle_L", AnkleR = "ankle_R", LegL = "leg_upper_L", LegR = "leg_upper_R",
	};

	static readonly WingsuitRig WingsuitOwnRig = new()
	{
		Spine = "spine_02", UpperL = "upperarm_l", UpperR = "upperarm_r", LowerL = "forearm_l", LowerR = "forearm_r",
		AnkleL = "foot_l", AnkleR = "foot_r", LegL = "thigh_l", LegR = "thigh_r",
	};
	float _wingsuitMembraneOpen01;
	/// <summary>The turn as degrees of bank, smoothed.</summary>
	float _wingsuitTwistDegrees;
	float _wingsuitTwistLastYaw;
	bool _wingsuitTwistYawValid;
	bool _wingsuitTwistBonesSet;
	double _wingsuitWingTickTime = -1;
	float _wingsuitWingDelta;

	/// <summary>
	/// From <see cref="TickWingsuitPose"/> (OnUpdate and OnPreRender). <paramref name="open"/> = the suit is out;
	/// <paramref name="posed"/> = the glide clip owns the body this frame (not the hit-reaction flail), so the twist applies.
	/// </summary>
	void TickWingsuitWing( bool open, bool posed )
	{
		// Both ticks run in one frame: time advances once.
		_wingsuitWingDelta = Time.NowDouble != _wingsuitWingTickTime ? Time.Delta : 0f;
		_wingsuitWingTickTime = Time.NowDouble;

		var step = _wingsuitWingDelta / MathF.Max( 0.02f, open ? WingsuitMembraneDeploySeconds : WingsuitMembraneStowSeconds );
		_wingsuitMembraneOpen01 = Math.Clamp( _wingsuitMembraneOpen01 + (open ? step : -step), 0f, 1f );

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		// A player is drawn with the player model, not this body (PlayerAnimation.OwnModel.cs): the twist is put on it, and the
		// wing only when WingsuitMembraneOnPlayerModel is on (the engine suit's painted band is not drawn any more).
		var player = _ownIsFeral == false;
		var own = player && _ownModelObject.IsValid() && _ownModel.IsValid() ? _ownModel : null;

		UpdateWingsuitTwistSignal( open && posed );
		var shoulders = Rotation.Identity;
		var arms = Rotation.Identity;
		var legs = Rotation.Identity;
		if ( !posed || !TryApplyWingsuitTwist( body, out shoulders, out arms, out legs ) )
		{
			shoulders = Rotation.Identity;
			arms = Rotation.Identity;
			legs = Rotation.Identity;
			if ( _wingsuitTwistBonesSet )
			{
				_wingsuitTwistBonesSet = false;
				// The shield, the bow and the first-person grip re-solve after this every frame; nothing else holds an override in the air.
				body.SceneModel?.ClearBoneOverrides();
			}
		}

		if ( own is not null )
		{
			if ( posed )
				ApplyOwnWingsuitTwist( own, shoulders, arms, legs );
			else
				ReleaseOwnWingsuitTwist();
			// Stowed, the wing is not drawn at all (Mark 2026-12-17: "our current player model is using the Wingsuit thing from
			// the last player model even though it doesn't make sense here, there's just a black line on the players back"):
			// the rolled-up band only made sense painted on the old stasis suit. Out, neither (Mark 2026-12-22: "Wingsuit still
			// has the black thing that comes out of the players back when it deploys, remove that"): the same dark sheet
			// unrolling from that band line over the back to the ankles.
			if ( !WingsuitMembraneOnPlayerModel || _wingsuitMembraneOpen01 <= 0f )
			{
				DestroyWingsuitMembrane();
				return;
			}
			UpdateWingsuitMembrane( own, WingsuitOwnRig, shoulders, arms, legs, band: true );
			return;
		}

		ReleaseOwnWingsuitTwist();
		// A player whose player model is not there this frame (being rebuilt for a new body) gets no sheet on the hidden
		// engine body either: a new object there draws until the hidden-body sweep next runs (up to 0.5 s).
		if ( player || _wingsuitMembraneOpen01 <= 0f )
		{
			DestroyWingsuitMembrane();
			return;
		}

		UpdateWingsuitMembrane( body, WingsuitEngineRig, shoulders, arms, legs, band: false );
	}

	void DestroyWingsuitMembrane()
	{
		if ( _wingsuitMembrane is not null && _wingsuitMembrane.IsValid() )
			_wingsuitMembrane.Destroy();
		_wingsuitMembrane = null;
		_wingsuitMembraneMesh = null;
		_wingsuitMembraneRenderer = null;
	}

	/// <summary>
	/// The turn's twist on the player model: everything from <c>spine_02</c> up rolls and yaws by
	/// <paramref name="shoulders"/> about it, each arm rolls further by <paramref name="arms"/> about its shoulder, each leg
	/// swings by <paramref name="legs"/> about its hip. Every bone of each part is written (on this body the children of
	/// an overridden bone do not follow).
	/// </summary>
	void ApplyOwnWingsuitTwist( SkinnedModelRenderer own, Rotation shoulders, Rotation arms, Rotation legs )
	{
		var rig = WingsuitOwnRig;
		var bones = own.Model?.Bones;
		if ( bones is null || bones.GetBone( rig.Spine ) is not { } spineBone || !TryGetWingsuitPose( own, spineBone, out var spineTx ) )
			return;

		if ( _ownWingsuitBones is null || _ownWingsuitBonesFor != own )
		{
			_ownWingsuitBonesFor = own;
			var named = new[] { rig.Spine, rig.UpperL, rig.UpperR, rig.LegL, rig.LegR };
			var list = new System.Collections.Generic.List<(BoneCollection.Bone, int)>();
			foreach ( var bone in bones.AllBones )
			{
				for ( var up = bone; up is not null; up = up.Parent )
				{
					var kind = Array.IndexOf( named, up.Name );
					if ( kind < 0 )
						continue;
					list.Add( (bone, kind) );
					break;
				}
			}

			_ownWingsuitBones = list.ToArray();
		}

		var spine = spineTx.Position;
		var pivots = new Vector3[5];
		var names = new[] { rig.Spine, rig.UpperL, rig.UpperR, rig.LegL, rig.LegR };
		for ( var k = 1; k < 5; k++ )
		{
			if ( bones.GetBone( names[k] ) is not { } b || !TryGetWingsuitPose( own, b, out var t ) )
				return;
			// a shoulder moves with the chest's turn first; a hip stays where it is
			pivots[k] = k <= 2 ? spine + shoulders * (t.Position - spine) : t.Position;
		}

		var world = own.WorldTransform;
		foreach ( var (bone, kind) in _ownWingsuitBones )
		{
			if ( !TryGetWingsuitPose( own, bone, out var tx ) )
				continue;

			Transform drawn;
			if ( kind == 0 )
			{
				drawn = new Transform( spine + shoulders * (tx.Position - spine), shoulders * tx.Rotation, tx.Scale );
			}
			else if ( kind <= 2 )
			{
				var onChest = spine + shoulders * (tx.Position - spine);
				drawn = new Transform( pivots[kind] + arms * (onChest - pivots[kind]), arms * shoulders * tx.Rotation, tx.Scale );
			}
			else
			{
				drawn = new Transform( pivots[kind] + legs * (tx.Position - pivots[kind]), legs * tx.Rotation, tx.Scale );
			}

			own.SetBoneTransform( bone, world.ToLocal( drawn ) );
		}

		_ownWingsuitTwistSet = true;
	}

	/// <summary>The player model's twist comes off; the arm and tilt solves of this frame run after this and write their bones again.</summary>
	void ReleaseOwnWingsuitTwist()
	{
		if ( !_ownWingsuitTwistSet )
			return;

		_ownWingsuitTwistSet = false;
		if ( _ownModel.IsValid() )
			_ownModel.SceneModel?.ClearBoneOverrides();
	}

	/// <summary>The turn, as degrees of bank: the root's own roll plus a share of its yaw rate, eased.</summary>
	void UpdateWingsuitTwistSignal( bool active )
	{
		if ( _wingsuitWingDelta <= 0f )
			return;

		var angles = GameObject.WorldRotation.Angles();
		var target = 0f;
		if ( active )
		{
			var yawRate = _wingsuitTwistYawValid ? WingsuitSignedDegrees( angles.yaw - _wingsuitTwistLastYaw ) / _wingsuitWingDelta : 0f;
			// A bank to +roll turns toward -yaw (PlayerMovement.Wingsuit: yaw -= bank fraction x turn rate).
			var fromYaw = Math.Clamp( -yawRate * WingsuitTwistYawGain, -WingsuitTwistYawMaxDegrees, WingsuitTwistYawMaxDegrees );
			target = WingsuitSignedDegrees( angles.roll ) + fromYaw;
		}

		_wingsuitTwistLastYaw = angles.yaw;
		_wingsuitTwistYawValid = active;
		_wingsuitTwistDegrees += (target - _wingsuitTwistDegrees) * (1f - MathF.Exp( -WingsuitTwistFollowRate * _wingsuitWingDelta ));
	}

	/// <summary>
	/// A bone's animation pose in world space AS THE BODY STANDS NOW. The animation getter's world transforms belong to
	/// the scene model's transform at its last update; at glide speed the pawn has moved a metre or more since, and a
	/// pose converted with the object's current transform put the chest that far from the hips (filmed 2026-12-01: the
	/// torso stretched into a pole on some frames). Rebased through the scene model's own transform, every pose here is
	/// in one frame of reference.
	/// </summary>
	static bool TryGetWingsuitPose( SkinnedModelRenderer body, BoneCollection.Bone bone, out Transform pose )
	{
		if ( !body.TryGetBoneTransformAnimation( bone, out pose ) )
			return false;
		if ( body.SceneModel is { } sceneModel )
			pose = body.Transform.World.ToWorld( sceneModel.Transform.ToLocal( pose ) );
		return true;
	}

	/// <summary>An angle wrapped to -180..180.</summary>
	static float WingsuitSignedDegrees( float degrees ) => degrees - 360f * MathF.Round( degrees / 360f );

	/// <summary>A world rotation about the glide direction by <paramref name="degrees"/> of bank, in the root's own roll sense.</summary>
	Rotation WingsuitBankRotation( float degrees )
	{
		var level = Rotation.LookAt( GameObject.WorldRotation.Forward, Vector3.Up );
		return (level * Rotation.FromRoll( degrees )) * level.Inverse;
	}

	/// <summary>A world rotation about the glide's up (the laid body's back) by <paramref name="degrees"/> of yaw: positive turns the nose left.</summary>
	Rotation WingsuitYawRotation( float degrees ) => Rotation.FromAxis( GameObject.WorldRotation.Up, degrees );

	/// <summary>
	/// Roll and yaw the chest (<c>spine_1</c> and everything above it) into the turn, roll the upper arms further, and swing
	/// the upper legs to the inside. Returns the world rotations applied about the chest, about each shoulder and about each
	/// hip joint, for the membrane's anchors.
	/// </summary>
	bool TryApplyWingsuitTwist( SkinnedModelRenderer body, out Rotation shoulders, out Rotation arms, out Rotation legs )
	{
		// A bank to +roll turns toward -yaw: the chest (ahead of its pivot) yaws that way, the legs (behind theirs) the other
		// way, so head and feet both go to the inside of the turn.
		shoulders = WingsuitYawRotation( -_wingsuitTwistDegrees * WingsuitTwistChestYaw ) * WingsuitBankRotation( _wingsuitTwistDegrees * WingsuitTwistShoulders );
		arms = WingsuitBankRotation( _wingsuitTwistDegrees * WingsuitTwistArms );
		legs = WingsuitYawRotation( _wingsuitTwistDegrees * WingsuitTwistLegs );
		var bones = body.Model?.Bones;
		if ( bones?.GetBone( "spine_1" ) is not { } spineBone || !TryGetWingsuitPose( body, spineBone, out var spine ) )
			return false;

		var world = body.Transform.World;
		body.SetBoneTransform( spineBone, world.ToLocal( spine.WithRotation( shoulders * spine.Rotation ) ) );
		foreach ( var name in WingsuitUpperArmBones )
		{
			if ( bones.GetBone( name ) is not { } bone || !TryGetWingsuitPose( body, bone, out var arm ) )
				continue;
			var position = spine.Position + shoulders * (arm.Position - spine.Position);
			body.SetBoneTransform( bone, world.ToLocal( new Transform( position, arms * shoulders * arm.Rotation, arm.Scale ) ) );
		}

		foreach ( var name in WingsuitUpperLegBones )
		{
			if ( bones.GetBone( name ) is not { } bone || !TryGetWingsuitPose( body, bone, out var leg ) )
				continue;
			body.SetBoneTransform( bone, world.ToLocal( leg.WithRotation( legs * leg.Rotation ) ) );
		}

		_wingsuitTwistBonesSet = true;
		return true;
	}

	static readonly string[] WingsuitUpperArmBones = { "arm_upper_L", "arm_upper_R" };
	static readonly string[] WingsuitUpperLegBones = { "leg_upper_L", "leg_upper_R" };

	/// <summary>An ankle in this frame's glide pose with the legs' swing applied about its hip joint.</summary>
	static bool TryGetWingsuitAnkle( SkinnedModelRenderer body, string ankleName, string legName, Rotation legs, out Vector3 position )
	{
		position = default;
		var bones = body.Model?.Bones;
		if ( bones?.GetBone( ankleName ) is not { } ankleBone || !TryGetWingsuitPose( body, ankleBone, out var ankle ) )
			return false;

		position = ankle.Position;
		if ( bones.GetBone( legName ) is { } legBone && TryGetWingsuitPose( body, legBone, out var leg ) )
			position = leg.Position + legs * (position - leg.Position);
		return true;
	}
	readonly Vector3[] _wingsuitBandLine = new Vector3[5];
	readonly Vector3[] _wingsuitTrailLine = new Vector3[5];

	/// <summary>World position of a bone in this frame's glide pose with the twist applied (the overrides land a frame late in the getters).</summary>
	bool TryGetWingsuitBone( SkinnedModelRenderer body, string name, Vector3 spine, Rotation shoulders, Rotation arms, string shoulderName, out Vector3 position )
	{
		position = default;
		var bones = body.Model?.Bones;
		if ( bones?.GetBone( name ) is not { } bone || !TryGetWingsuitPose( body, bone, out var tx ) )
			return false;

		position = spine + shoulders * (tx.Position - spine);
		if ( shoulderName is null || bones.GetBone( shoulderName ) is not { } shoulderBone || !TryGetWingsuitPose( body, shoulderBone, out var shoulder ) )
			return true;

		var pivot = spine + shoulders * (shoulder.Position - spine);
		position = pivot + arms * (position - pivot);
		return true;
	}

	/// <summary>
	/// The wing's sheet on <paramref name="body"/>. With <paramref name="band"/> (the player model) a stowed wing is still
	/// drawn, rolled up into a strip along the band's line; without it the sheet only exists while it is out.
	/// </summary>
	void UpdateWingsuitMembrane( SkinnedModelRenderer body, WingsuitRig rig, Rotation shoulders, Rotation arms, Rotation legs, bool band )
	{
		var bones = body.Model?.Bones;
		if ( bones?.GetBone( rig.Spine ) is not { } spineBone || !TryGetWingsuitPose( body, spineBone, out var spineTx )
		     || !TryGetWingsuitAnkle( body, rig.AnkleL, rig.LegL, legs, out var anklePosL )
		     || !TryGetWingsuitAnkle( body, rig.AnkleR, rig.LegR, legs, out var anklePosR ) )
			return;

		var spine = spineTx.Position;
		if ( !TryGetWingsuitBone( body, rig.LowerL, spine, shoulders, arms, rig.UpperL, out var elbowL )
		     || !TryGetWingsuitBone( body, rig.LowerR, spine, shoulders, arms, rig.UpperR, out var elbowR )
		     || !TryGetWingsuitBone( body, rig.UpperL, spine, shoulders, arms, null, out var shoulderL )
		     || !TryGetWingsuitBone( body, rig.UpperR, spine, shoulders, arms, null, out var shoulderR ) )
			return;

		var u = ResolvePawnUnitsPerMeter();
		var bodyRot = body.GameObject.WorldRotation;
		// The body's back (the model faces +x) and its feet-to-head line; the chest's and the arms' turn with the twist.
		var back = -bodyRot.Forward;
		var chestBack = shoulders * back;
		var armBack = arms * chestBack;
		var headward = shoulders * bodyRot.Up;

		// The band's line: where it is painted on the suit (create_stasis_suit.py), a little off the surface.
		var bandLine = _wingsuitBandLine;
		bandLine[0] = elbowL + armBack * (0.055f * u);
		bandLine[1] = shoulderL + chestBack * (0.075f * u);
		bandLine[2] = (shoulderL + shoulderR) * 0.5f + chestBack * (0.105f * u) + headward * (0.025f * u);
		bandLine[3] = shoulderR + chestBack * (0.075f * u);
		bandLine[4] = elbowR + armBack * (0.055f * u);

		// The trailing edge: outside each ankle, the ankles, and a scallop between them.
		var ankleL = anklePosL + back * (0.05f * u);
		var ankleR = anklePosR + back * (0.05f * u);
		var outward = (ankleL - ankleR).Normal;
		var trail = _wingsuitTrailLine;
		trail[0] = ankleL + outward * (0.07f * u);
		trail[1] = ankleL;
		trail[2] = Vector3.Lerp( (ankleL + ankleR) * 0.5f, bandLine[2], 0.14f );
		trail[3] = ankleR;
		trail[4] = ankleR - outward * (0.07f * u);

		EnsureWingsuitMembrane( body );
		if ( _wingsuitMembraneMesh is null || _wingsuitMembrane is null || !_wingsuitMembrane.IsValid() )
			return;

		// the player model's own view: shadows only for the owner in first person, like the body
		if ( _wingsuitMembraneRenderer.IsValid() )
			_wingsuitMembraneRenderer.RenderType = band ? body.RenderType : ModelRenderer.ShadowRenderType.On;

		var open = _wingsuitMembraneOpen01;
		open = open * open * (3f - 2f * open);
		var belly = WingsuitMembraneBellyMeters * u * open;
		// Half open it snaps about more than it does full; a rolled-up band lies still.
		var flutter = WingsuitMembraneFlutterMeters * u * (0.6f + 1.4f * (1f - open)) * (band ? Math.Min( 1f, open * 5f ) : 1f);
		var bandWidth = band ? WingsuitBandWidthMeters * u : 0f;
		var time = Time.Now;
		var toLocal = _wingsuitMembrane.WorldTransform;

		_wingsuitMembraneMesh.LockVertexBuffer<Vertex>( vertices =>
		{
			var i = 0;
			for ( var row = 0; row <= WingsuitMembraneRows; row++ )
			{
				var v = row / (float)WingsuitMembraneRows;
				for ( var column = 0; column <= WingsuitMembraneColumns; column++ )
				{
					var across = column / (float)WingsuitMembraneColumns;
					var top = WingsuitPolyline( bandLine, across );
					var bottom = WingsuitPolyline( trail, across );
					var span = (bottom - top).Length;
					var spread = span > 1f ? MathF.Max( open, Math.Min( 1f, bandWidth / span ) ) : open;
					// The lift direction turns from the chest's back at the band to the hips' back at the trailing edge.
					var lift = Vector3.Lerp( chestBack, back, v ).Normal;
					var swell = MathF.Sin( MathF.PI * v ) * (0.35f + 0.65f * MathF.Sin( MathF.PI * across ));
					var wave = MathF.Sin( time * 9f + v * 7f + across * 11f ) * v;
					var position = Vector3.Lerp( top, bottom, v * spread ) + lift * (belly * swell + flutter * wave);
					vertices[i++] = new Vertex
					{
						Position = toLocal.PointToLocal( position ),
						Normal = toLocal.Rotation.Inverse * lift,
						Tangent = new Vector4( 1f, 0f, 0f, 1f ),
						TexCoord0 = new Vector2( across, v ),
						Color = Color.White,
					};
				}
			}
		} );
	}

	/// <summary>A point along a five-point line, <paramref name="t"/> 0..1 over its four spans.</summary>
	static Vector3 WingsuitPolyline( Vector3[] points, float t )
	{
		var f = Math.Clamp( t, 0f, 1f ) * (points.Length - 1);
		var i = Math.Min( (int)f, points.Length - 2 );
		return Vector3.Lerp( points[i], points[i + 1], f - i );
	}

	/// <summary>The sheet's object and mesh: a transient local prop of the pawn that owns the wingsuit, like the board and the shield.</summary>
	void EnsureWingsuitMembrane( SkinnedModelRenderer body )
	{
		if ( _wingsuitMembrane is not null && _wingsuitMembrane.IsValid() && _wingsuitMembraneMesh is not null )
		{
			// first person and back, or the player model rebuilt: the sheet goes with the body that is drawn
			if ( _wingsuitMembrane.Parent == body.GameObject )
				return;
			DestroyWingsuitMembrane();
		}

		var material = Material.Load( WingsuitMembraneMaterialPath );
		if ( material is null )
			return;

		var columns = WingsuitMembraneColumns;
		var rows = WingsuitMembraneRows;
		var mesh = new Mesh( material, MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer<Vertex>( (columns + 1) * (rows + 1) );
		mesh.CreateIndexBuffer( columns * rows * 6 );
		mesh.LockIndexBuffer( indices =>
		{
			var n = 0;
			for ( var row = 0; row < rows; row++ )
			{
				for ( var column = 0; column < columns; column++ )
				{
					var a = row * (columns + 1) + column;
					var b = a + 1;
					var c = a + columns + 1;
					var d = c + 1;
					indices[n++] = a; indices[n++] = c; indices[n++] = b;
					indices[n++] = b; indices[n++] = c; indices[n++] = d;
				}
			}
		} );
		// The sheet moves with the pose: bounds that hold the whole spread body, so it is never culled early.
		var reach = 2.5f * ResolvePawnUnitsPerMeter();
		mesh.Bounds = new BBox( new Vector3( -reach ), new Vector3( reach ) );

		_wingsuitMembrane = new GameObject( true, "WingsuitMembrane" );
		_wingsuitMembrane.NetworkMode = NetworkMode.Never;
		_wingsuitMembrane.Flags |= GameObjectFlags.NotSaved;
		_wingsuitMembrane.Tags.Add( "ignore" );
		_wingsuitMembrane.SetParent( body.GameObject, false );
		var renderer = _wingsuitMembrane.Components.Create<ModelRenderer>();
		renderer.Model = new ModelBuilder().AddMesh( mesh ).Create();
		renderer.RenderType = ModelRenderer.ShadowRenderType.On;
		_wingsuitMembraneRenderer = renderer;
		_wingsuitMembraneMesh = mesh;
	}
}
