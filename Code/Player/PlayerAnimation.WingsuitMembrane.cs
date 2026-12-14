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
/// prefab; <c>Blender/scripts/create_stasis_suit.py</c>), so it is worn all the time and bends with the body.</item>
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

		if ( _wingsuitMembraneOpen01 <= 0f )
		{
			if ( _wingsuitMembrane is not null && _wingsuitMembrane.IsValid() )
				_wingsuitMembrane.Destroy();
			_wingsuitMembrane = null;
			_wingsuitMembraneMesh = null;
			return;
		}

		UpdateWingsuitMembrane( body, shoulders, arms, legs );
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

	void UpdateWingsuitMembrane( SkinnedModelRenderer body, Rotation shoulders, Rotation arms, Rotation legs )
	{
		var bones = body.Model?.Bones;
		if ( bones?.GetBone( "spine_1" ) is not { } spineBone || !TryGetWingsuitPose( body, spineBone, out var spineTx )
		     || !TryGetWingsuitAnkle( body, "ankle_L", "leg_upper_L", legs, out var anklePosL )
		     || !TryGetWingsuitAnkle( body, "ankle_R", "leg_upper_R", legs, out var anklePosR ) )
			return;

		var spine = spineTx.Position;
		if ( !TryGetWingsuitBone( body, "arm_lower_L", spine, shoulders, arms, "arm_upper_L", out var elbowL )
		     || !TryGetWingsuitBone( body, "arm_lower_R", spine, shoulders, arms, "arm_upper_R", out var elbowR )
		     || !TryGetWingsuitBone( body, "arm_upper_L", spine, shoulders, arms, null, out var shoulderL )
		     || !TryGetWingsuitBone( body, "arm_upper_R", spine, shoulders, arms, null, out var shoulderR ) )
			return;

		var u = ResolvePawnUnitsPerMeter();
		var bodyRot = body.GameObject.WorldRotation;
		// The body's back (the model faces +x) and its feet-to-head line; the chest's and the arms' turn with the twist.
		var back = -bodyRot.Forward;
		var chestBack = shoulders * back;
		var armBack = arms * chestBack;
		var headward = shoulders * bodyRot.Up;

		// The band's line: where it is painted on the suit (create_stasis_suit.py), a little off the surface.
		var band = _wingsuitBandLine;
		band[0] = elbowL + armBack * (0.055f * u);
		band[1] = shoulderL + chestBack * (0.075f * u);
		band[2] = (shoulderL + shoulderR) * 0.5f + chestBack * (0.105f * u) + headward * (0.025f * u);
		band[3] = shoulderR + chestBack * (0.075f * u);
		band[4] = elbowR + armBack * (0.055f * u);

		// The trailing edge: outside each ankle, the ankles, and a scallop between them.
		var ankleL = anklePosL + back * (0.05f * u);
		var ankleR = anklePosR + back * (0.05f * u);
		var outward = (ankleL - ankleR).Normal;
		var trail = _wingsuitTrailLine;
		trail[0] = ankleL + outward * (0.07f * u);
		trail[1] = ankleL;
		trail[2] = Vector3.Lerp( (ankleL + ankleR) * 0.5f, band[2], 0.14f );
		trail[3] = ankleR;
		trail[4] = ankleR - outward * (0.07f * u);

		EnsureWingsuitMembrane( body );
		if ( _wingsuitMembraneMesh is null || _wingsuitMembrane is null || !_wingsuitMembrane.IsValid() )
			return;

		var open = _wingsuitMembraneOpen01;
		open = open * open * (3f - 2f * open);
		var belly = WingsuitMembraneBellyMeters * u * open;
		// Half open it snaps about more than it does full.
		var flutter = WingsuitMembraneFlutterMeters * u * (0.6f + 1.4f * (1f - open));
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
					var top = WingsuitPolyline( band, across );
					var bottom = WingsuitPolyline( trail, across );
					// The lift direction turns from the chest's back at the band to the hips' back at the trailing edge.
					var lift = Vector3.Lerp( chestBack, back, v ).Normal;
					var swell = MathF.Sin( MathF.PI * v ) * (0.35f + 0.65f * MathF.Sin( MathF.PI * across ));
					var wave = MathF.Sin( time * 9f + v * 7f + across * 11f ) * v;
					var position = Vector3.Lerp( top, bottom, v * open ) + lift * (belly * swell + flutter * wave);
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
			return;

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
		_wingsuitMembraneMesh = mesh;
	}
}
