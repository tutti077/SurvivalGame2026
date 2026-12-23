using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The bola in the hand, built from parts (Mark 2026-12-15: "click and hold left click and itll lift it over the players
/// head and start spinning them ... They should also hang down when not being spun, not a stiff rope right?"): the knot
/// in the right hand, three stones, and a cord from the knot to each stone. At rest each stone is a pendulum on its cord
/// (Verlet, rigid cord length, gravity, a little drag), so the stones hang and swing with the body. While the bola spins
/// (<see cref="PlayerCombat.PresentationBolaSpin01"/>, synced, so every peer sees it) the right arm is solved up over the
/// head, the hand turns a small circle and the stones swing out into a flat ring that turns faster with the charge, up to
/// the full-charge speed (Mark: "reward the longer spin, it should top out at a certain speed which dictates its
/// distance"; the range follows the same charge in PlayerCombat.Bola.cs). When the spin stops the stones keep their speed
/// and fall back into hanging. A throw (<see cref="PlayerCombat.BolaThrowCounter"/>) empties the hand for a moment.
/// Local presentation (<see cref="NetworkMode.Never"/>); the models are itemgen's bola_knot / bola_stone / bola_cord
/// (Tools/item_models/itemgen/items_held.py), the same look as the world bola.
/// </summary>
public sealed partial class PlayerAnimation
{
	const string BolaKnotModelPath = "models/weapons/bola_knot/bola_knot.vmdl";
	const string BolaStoneModelPath = "models/weapons/bola_stone/bola_stone.vmdl";
	const string BolaCordModelPath = "models/weapons/bola_cord/bola_cord.vmdl";
	const int BolaStoneCount = 3;
	/// <summary>bola_stone's radius (itemgen 0.055 m): the cord ends at the stone's surface.</summary>
	const float BolaStoneRadiusMeters = 0.055f;

	[Property, Group( "Bola" ), Title( "Spin at the start of the wind-up (°/s)" ), Range( 60f, 720f ), Step( 10f )]
	public float BolaSpinStartDegreesPerSecond { get; set; } = 360f;

	[Property, Group( "Bola" ), Title( "Spin at full charge (°/s)" ), Description( "The top speed, reached at the full charge that throws farthest." ), Range( 360f, 2400f ), Step( 10f )]
	public float BolaSpinFullDegreesPerSecond { get; set; } = 1260f;

	[Property, Group( "Bola" ), Title( "Lift and swing-out time (s)" ), Range( 0.05f, 1f ), Step( 0.05f )]
	public float BolaSwingOutSeconds { get; set; } = 0.35f;

	[Property, Group( "Bola" ), Title( "Cord length (m)" ), Description( "Knot centre to stone centre; the world model's is 0.37 m." ), Range( 0.15f, 1.2f ), Step( 0.01f )]
	public float BolaCordLengthMeters { get; set; } = 0.37f;

	[Property, Group( "Bola" ), Title( "Hand above the shoulder while spinning (m)" ), Range( 0.1f, 0.8f ), Step( 0.01f )]
	public float BolaOverheadMeters { get; set; } = 0.55f;

	[Property, Group( "Bola" ), Title( "Hand circle while spinning (m)" ), Description( "Radius of the small circle the hand turns to drive the spin." ), Range( 0f, 0.2f ), Step( 0.01f )]
	public float BolaHandCircleMeters { get; set; } = 0.05f;

	[Property, Group( "Bola" ), Title( "Ring droop at full swing-out (°)" ), Description( "How far below level the spinning stones ride once swung out." ), Range( 0f, 45f ), Step( 1f )]
	public float BolaRingDroopDegrees { get; set; } = 8f;

	[Property, Group( "Bola" ), Title( "Hanging swing damping (per s)" ), Description( "Fraction of the stones' swing speed lost each second while they hang." ), Range( 0f, 0.99f ), Step( 0.01f )]
	public float BolaHangDampingPerSecond { get; set; } = 0.85f;

	[Property, Group( "Bola" ), Title( "Hanging swing limit (°)" ), Description( "How far from straight down a hanging stone may swing (the spin takes them out past it)." ), Range( 5f, 90f ), Step( 1f )]
	public float BolaHangMaxSwingDegrees { get; set; } = 40f;

	[Property, Group( "Bola" ), Title( "Hanging sway" ), Description( "How much the hanging stones lag the hand when it speeds up, slows down or turns: 0 = carried stiffly under the fist, 1 = free pendulums (those streamed out level while running)." ), Range( 0f, 1f ), Step( 0.05f )]
	public float BolaHangSway { get; set; } = 0.2f;

	[Property, Group( "Bola" ), Title( "Hand empty after a throw (s)" ), Range( 0f, 2f ), Step( 0.05f )]
	public float BolaThrowHiddenSeconds { get; set; } = 0.5f;

	GameObject _bolaKnot;
	readonly GameObject[] _bolaStones = new GameObject[BolaStoneCount];
	readonly GameObject[] _bolaCords = new GameObject[BolaStoneCount];
	readonly Vector3[] _bolaStonePos = new Vector3[BolaStoneCount];
	readonly Vector3[] _bolaStonePrev = new Vector3[BolaStoneCount];
	bool _bolaSimReady;
	Vector3 _bolaLastKnot;
	Vector3 _bolaLastKnotStep;
	float _bolaSpinAngle;
	float _bolaSwingOut01;
	bool _bolaIkActive;
	int _bolaSeenThrowCounter = -1;
	double _bolaHiddenUntil = -1d;
	// what TickBolaProp worked out for PlaceBolaProp, which runs once the player model has its pose
	bool _bolaPlaceReady;
	Transform _bolaEngineHand;
	Vector3 _bolaEngineForward;
	Vector3 _bolaEngineRight;
	float _bolaUnitsPerMeter = 40f;
	float _bolaArmEase;
	bool _ownBolaArmApplied;

	static readonly string[] BolaShoulderBone = { "arm_upper_R" };
	static readonly string[] BolaHandBone = { "hand_R" };

	EquipmentProfileData ResolveBolaProfile()
	{
		var id = ResolvePresentationMainHandId();
		if ( string.IsNullOrWhiteSpace( id ) || !EquipmentCatalog.TryGet( id, out var profile ) )
			return null;

		return EquipmentCatalog.HasAction( id, EquippedItemActions.Bola ) ? profile : null;
	}

	/// <summary>OnPreRender, after the torch: lift the arm while spinning, then place the knot, the cords and the stones.</summary>
	void TickBolaProp()
	{
		var profile = ResolveBolaProfile();
		_seatMovement ??= Components.Get<PlayerMovement>();
		if ( profile is null || _hitReactionPoseActive || _ledgeMantlePoseActive
		     || _seatMovement is { IsSeated: true } || _seatMovement is { IsWingsuitDeployed: true } )
		{
			DestroyBolaProp();
			return;
		}

		if ( !EnsureBolaParts() )
			return;

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		var combat = ResolveCombat();
		var spin01 = combat is { IsValid: true } ? combat.PresentationBolaSpin01 : 0f;
		var spinning = spin01 > 0f;

		// A throw: the bola leaves the hand; the next one (if the stack has more) hangs fresh after a moment.
		if ( combat is { IsValid: true } )
		{
			if ( _bolaSeenThrowCounter < 0 )
				_bolaSeenThrowCounter = combat.BolaThrowCounter;
			else if ( combat.BolaThrowCounter != _bolaSeenThrowCounter )
			{
				_bolaSeenThrowCounter = combat.BolaThrowCounter;
				_bolaHiddenUntil = Time.NowDouble + BolaThrowHiddenSeconds;
				_bolaSwingOut01 = 0f;
				_bolaSimReady = false;
			}
		}

		var hidden = Time.NowDouble < _bolaHiddenUntil;
		SetBolaPartsShown( !hidden );

		var step = Time.Delta / MathF.Max( 0.02f, BolaSwingOutSeconds );
		_bolaSwingOut01 = spinning && !hidden ? MathF.Min( 1f, _bolaSwingOut01 + step ) : MathF.Max( 0f, _bolaSwingOut01 - step * 1.5f );
		var ease = _bolaSwingOut01 * _bolaSwingOut01 * (3f - 2f * _bolaSwingOut01);

		var unitsPerMeter = ResolvePawnUnitsPerMeter();
		var bodyRot = body.GameObject.WorldRotation;
		var forward = bodyRot.Forward;
		var right = bodyRot.Right;

		if ( spinning )
		{
			var degreesPerSecond = MathX.Lerp( BolaSpinStartDegreesPerSecond, BolaSpinFullDegreesPerSecond, Math.Clamp( spin01, 0f, 1f ) );
			_bolaSpinAngle = (_bolaSpinAngle + degreesPerSecond * _bolaSwingOut01 * Time.Delta) % 360f;
		}

		// The arm: up over the head while spinning, the hand turning a small circle that leads the stones.
		Transform handTx;
		if ( _bolaSwingOut01 > 0.001f
		     && TryGetFirstAnimationBoneTransform( body, BolaShoulderBone, out var shoulderR )
		     && TryGetFirstAnimationBoneTransform( body, BolaHandBone, out var handAnim ) )
		{
			var spinRad = MathX.DegreeToRadian( _bolaSpinAngle );
			var circle = (forward * MathF.Cos( spinRad ) + right * MathF.Sin( spinRad )) * (BolaHandCircleMeters * unitsPerMeter);
			var overhead = shoulderR.Position + Vector3.Up * (BolaOverheadMeters * unitsPerMeter) + forward * (0.08f * unitsPerMeter) + circle;
			var target = Vector3.Lerp( handAnim.Position, overhead, ease );
			var solved = SolveTwoBoneArm( body, "arm_upper_R", "arm_lower_R", "hand_R", target, right * 0.8f + forward * 0.2f, null );
			_bolaIkActive = true;
			handTx = solved ?? handAnim;
		}
		else
		{
			ReleaseBolaArm();
			if ( !TryGetFirstBoneTransform( body, DemoStickRightBoneCandidates, out handTx ) )
				return;
		}

		// The knot and the stones are placed after the player model has its pose (PlaceBolaProp): a player is drawn with
		// that body, not this one, so the hand to hang from is its hand.
		_bolaEngineHand = handTx;
		_bolaEngineForward = forward;
		_bolaEngineRight = right;
		_bolaUnitsPerMeter = unitsPerMeter;
		_bolaArmEase = ease;
		_bolaPlaceReady = true;
	}

	/// <summary>
	/// After <see cref="TickOwnModel"/>: the knot in the right fist of the body that is drawn (the player model's grip,
	/// its arm already lifted by <see cref="ApplyOwnBolaArm"/>; ferals and the owner in first person keep the engine
	/// body's hand), then one step of the stones and the cords to them.
	/// </summary>
	void PlaceBolaProp()
	{
		if ( !_bolaPlaceReady )
			return;

		_bolaPlaceReady = false;
		if ( _bolaKnot is null || !_bolaKnot.IsValid() )
			return;

		var hand = _bolaEngineHand;
		var forward = _bolaEngineForward;
		var right = _bolaEngineRight;
		if ( TryGetOwnRightGrip( out var drawn ) )
		{
			hand = drawn;
			var bodyRot = _ownModel.WorldRotation;
			forward = bodyRot.Forward;
			right = bodyRot.Right;
		}

		_bolaKnot.WorldPosition = hand.Position;
		_bolaKnot.WorldRotation = hand.Rotation;
		StepBolaStones( hand.Position, forward, right, _bolaUnitsPerMeter, _bolaArmEase );
		PlaceBolaStonesAndCords( hand.Position, _bolaUnitsPerMeter );
		MatchOwnViewRenderType( _bolaKnot, ModelRenderer.ShadowRenderType.Off );
		for ( var i = 0; i < BolaStoneCount; i++ )
		{
			MatchOwnViewRenderType( _bolaStones[i], ModelRenderer.ShadowRenderType.Off );
			MatchOwnViewRenderType( _bolaCords[i], ModelRenderer.ShadowRenderType.Off );
		}
	}

	/// <summary>The player model's right grip as drawn this frame. False for a feral, before the body exists, and for the
	/// owner in first person (they see the engine arms).</summary>
	bool TryGetOwnRightGrip( out Transform grip )
	{
		grip = _ownGripRWorld;
		return _ownIsFeral == false && !_ownFirstPerson && _ownModel.IsValid() && _ownModelObject.IsValid() && _ownGripsValid;
	}

	/// <summary>The knot, stones and cords: the player model's sweep leaves them drawn (<see cref="HideEngineBody"/>).</summary>
	bool IsBolaPartObject( GameObject go )
	{
		if ( !go.IsValid() || _bolaKnot is null )
			return false;
		if ( go == _bolaKnot )
			return true;
		for ( var i = 0; i < BolaStoneCount; i++ )
		{
			if ( go == _bolaStones[i] || go == _bolaCords[i] )
				return true;
		}

		return false;
	}

	/// <summary>The bola's spin as the baked <c>bola_spin</c> loop on the upper body (Mark 2026-12-21 approved it: elbow
	/// bent, the whirl beside and a little behind the head, the chest swinging with each turn). False brings back the IK arm
	/// below. The knot follows the drawn grip either way (<see cref="PlaceBolaProp"/>).</summary>
	static readonly bool OwnBolaClip = true;

	/// <summary>The spin clip shows: a bola wound up on a drawn third-person player body.</summary>
	bool OwnBolaClipShown => OwnBolaClip && _bolaKnot is not null && _bolaKnot.IsValid() && _bolaArmEase > 0.05f && !_ownFirstPerson;

	/// <summary>
	/// The player model's right arm up over the head while the bola spins. <see cref="SolveTwoBoneArm"/> in
	/// <see cref="TickBolaProp"/> only poses the engine body, which a player does not show. Same rule as the grapple's
	/// left arm (<see cref="ApplyOwnGrappleArm"/>): wrist onto the target (above the drawn shoulder, turning the hand
	/// circle that leads the stones), elbow out to the right, both bones keep their length, blended in by the swing-out.
	/// Called from <see cref="TickOwnModel"/> after the swing tilt and before the grapple arm, so a release's clear never
	/// wipes the grapple's left arm.
	/// </summary>
	void ApplyOwnBolaArm()
	{
		// the baked spin (bola_spin) draws the arm now; this IK only runs if that clip is switched off
		var weight = !OwnBolaClip && _bolaKnot is not null && _bolaKnot.IsValid() ? _bolaArmEase : 0f;
		if ( weight <= 1e-3f || _ownFirstPerson || _ownTiltBones is null
		     || _ownUpperBones[0] is null || _ownForeBones[0] is null || _ownHandBones[0] is null )
		{
			if ( _ownBolaArmApplied )
			{
				_ownBolaArmApplied = false;
				// the swing tilt writes its own bones again next frame if it is on
				if ( !_ownTilting )
					_ownModel.SceneModel?.ClearBoneOverrides();
			}

			return;
		}

		if ( !_ownModel.TryGetBoneTransformAnimation( _ownUpperBones[0], out var upperTx )
		     || !_ownModel.TryGetBoneTransformAnimation( _ownForeBones[0], out var foreTx )
		     || !_ownModel.TryGetBoneTransformAnimation( _ownHandBones[0], out var handTx ) )
			return;

		var tilting = _ownTilting;
		var shoulder = (tilting ? OwnTiltDrawn( OwnTiltPart.UpperArm, 0, upperTx ) : upperTx).Position;
		var elbow = (tilting ? OwnTiltDrawn( OwnTiltPart.Forearm, 0, foreTx ) : foreTx).Position;
		var wrist = (tilting ? OwnTiltDrawn( OwnTiltPart.Hand, 0, handTx ) : handTx).Position;
		var l1 = (elbow - shoulder).Length;
		var l2 = (wrist - elbow).Length;
		if ( l1 < 0.01f || l2 < 0.01f )
			return;

		var bodyRot = _ownModel.WorldRotation;
		var unitsPerMeter = ResolvePawnUnitsPerMeter();
		var spinRad = MathX.DegreeToRadian( _bolaSpinAngle );
		var circle = (bodyRot.Forward * MathF.Cos( spinRad ) + bodyRot.Right * MathF.Sin( spinRad )) * (BolaHandCircleMeters * unitsPerMeter);
		var overhead = shoulder + Vector3.Up * (BolaOverheadMeters * unitsPerMeter) + bodyRot.Forward * (0.08f * unitsPerMeter) + circle;
		var target = Vector3.Lerp( wrist, overhead, Math.Clamp( weight, 0f, 1f ) );
		var reach = target - shoulder;
		var wanted = reach.Length;
		if ( wanted < 0.01f )
			return;

		var n = reach / wanted;
		var dist = Math.Clamp( wanted, MathF.Abs( l1 - l2 ) + 0.01f, l1 + l2 - 0.01f );
		var along = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist);
		var out2 = MathF.Sqrt( MathF.Max( 0f, l1 * l1 - along * along ) );
		// elbow out to the right and a little forward, eased in from where the clip has it
		var braced = bodyRot.Right * 0.8f + bodyRot.Forward * 0.2f;
		braced -= n * Vector3.Dot( braced, n );
		var posed = elbow - shoulder;
		posed -= n * Vector3.Dot( posed, n );
		var pole = posed.Length < 0.05f ? braced : Vector3.Lerp( posed.Normal, braced.Length < 0.05f ? posed.Normal : braced.Normal, weight );
		if ( pole.Length < 0.05f )
			pole = Vector3.Cross( bodyRot.Forward, n );
		var newElbow = shoulder + n * along + pole.Normal * out2;
		var newWrist = shoulder + n * dist;
		var upperTurn = OwnTurnBetween( elbow - shoulder, newElbow - shoulder );
		var foreTurn = OwnTurnBetween( wrist - elbow, newWrist - newElbow );

		var world = _ownModel.WorldTransform;
		for ( var i = 0; i < _ownTiltBones.Length; i++ )
		{
			var entry = _ownTiltBones[i];
			// shoulderfold_r sits on the clavicle at the shoulder joint and carries half the upper arm's turn (the clips bake it)
			var fold = entry.Part == OwnTiltPart.Clavicle && entry.Bone.Name == "shoulderfold_r";
			if ( entry.Side != 0 || (!fold && entry.Part is not (OwnTiltPart.UpperArm or OwnTiltPart.Forearm or OwnTiltPart.Hand))
			     || !_ownModel.TryGetBoneTransformAnimation( entry.Bone, out var tx ) )
				continue;

			if ( tilting )
				tx = OwnTiltDrawn( entry.Part, 0, tx );
			var drawnTx = entry.Part switch
			{
				OwnTiltPart.Clavicle => new Transform( tx.Position, Rotation.Slerp( Rotation.Identity, upperTurn, 0.5f ) * tx.Rotation, tx.Scale ),
				OwnTiltPart.UpperArm => new Transform( shoulder + upperTurn * (tx.Position - shoulder), upperTurn * tx.Rotation, tx.Scale ),
				OwnTiltPart.Forearm => new Transform( newElbow + foreTurn * (tx.Position - elbow), foreTurn * tx.Rotation, tx.Scale ),
				_ => new Transform( newWrist + foreTurn * (tx.Position - wrist), foreTurn * tx.Rotation, tx.Scale ),
			};
			_ownModel.SetBoneTransform( entry.Bone, world.ToLocal( drawnTx ) );
		}

		_ownBolaArmApplied = true;
		if ( _ownGripsValid )
		{
			_ownHandRWorld = new Transform( newWrist + foreTurn * (_ownHandRWorld.Position - wrist), foreTurn * _ownHandRWorld.Rotation, _ownHandRWorld.Scale );
			_ownGripRWorld = new Transform( newWrist + foreTurn * (_ownGripRWorld.Position - wrist), foreTurn * _ownGripRWorld.Rotation, _ownGripRWorld.Scale );
		}
	}

	/// <summary>
	/// Each stone: a Verlet pendulum on a rigid cord from the knot (gravity, drag), pulled toward its slot on the spinning
	/// ring by the swing-out. The previous position always trails the drawn one, so letting go keeps the stones' speed.
	/// </summary>
	void StepBolaStones( Vector3 knot, Vector3 forward, Vector3 right, float unitsPerMeter, float ease )
	{
		var length = MathF.Max( 1f, BolaCordLengthMeters * unitsPerMeter );
		var dt = Math.Clamp( Time.Delta, 0f, 0.05f );

		// Fresh (first frame, after a throw, or teleported): hang the stones still, a little apart.
		var fresh = !_bolaSimReady || (knot - _bolaLastKnot).Length > 100f;
		// How far the hand moved this frame and last frame. The stones are damped against the HAND's motion, not the world:
		// damped in the world they dragged behind like a flag whenever the player walked, ran or turned, so the cords stood
		// out sideways and whirled about (Mark 2026-12-17: "3 completely disconnected ropes that hang horizontally and spin
		// about"). Now only the hand speeding up, slowing down or turning swings them, by BolaHangSway (2026-12-23, the same note
		// again: "Bola looks really bad, when held in hand ..."; they should hang down and only sway a little): a stone keeps that share of the hand's
		// last step, so a start, a stop or a turn leaves it behind a little and it swings back under the fist. Offline test
		// of this step (60 fps, 5 m/s start / stop, arm swing, 180° turn in 0.3 s): about 10° from straight down at rest (the
		// three stones touching), up to ~20° while walking and turning at 0.2; 0 was stiff, 1 hit the 40° limit.
		var knotStep = fresh ? Vector3.Zero : knot - _bolaLastKnot;
		var lastKnotStep = fresh ? Vector3.Zero : _bolaLastKnotStep;
		_bolaLastKnotStep = knotStep;
		if ( fresh )
		{
			for ( var i = 0; i < BolaStoneCount; i++ )
			{
				var a = MathX.DegreeToRadian( 90f + 120f * i );
				var dir = (Vector3.Down + (forward * MathF.Cos( a ) + right * MathF.Sin( a )) * 0.18f).Normal;
				_bolaStonePos[i] = knot + dir * length;
				_bolaStonePrev[i] = _bolaStonePos[i];
			}

			_bolaSimReady = true;
		}

		_bolaLastKnot = knot;
		var gravity = GameObject.Scene?.PhysicsWorld?.Gravity ?? new Vector3( 0f, 0f, -800f );
		if ( gravity.LengthSquared < 1f )
			gravity = new Vector3( 0f, 0f, -800f );

		var keep = MathF.Pow( 1f - Math.Clamp( BolaHangDampingPerSecond, 0f, 0.99f ), dt );
		var droopRad = MathX.DegreeToRadian( MathX.Lerp( 80f, BolaRingDroopDegrees, ease ) );
		var minGap = 2f * BolaStoneRadiusMeters * unitsPerMeter;

		for ( var i = 0; i < BolaStoneCount; i++ )
		{
			var pos = _bolaStonePos[i];
			var relative = (pos - _bolaStonePrev[i]) - lastKnotStep;
			var carried = lastKnotStep + (knotStep - lastKnotStep) * (1f - Math.Clamp( BolaHangSway, 0f, 1f ));
			var velocity = carried + relative * keep;
			var next = pos + velocity + gravity * (dt * dt);

			// The cord stays taut under the stone's weight: back onto the sphere round the knot.
			var fromKnot = next - knot;
			var dir = fromKnot.LengthSquared > 1e-4f ? fromKnot.Normal : Vector3.Down;

			// At rest a stone swings no further than BolaHangMaxSwingDegrees from straight down (a sharp turn or a jump can
			// no longer fling the cords out level); the spin below takes them out to the ring as it eases in.
			if ( ease < 0.999f )
				dir = ClampBolaHang( dir, BolaHangMaxSwingDegrees + (90f - BolaHangMaxSwingDegrees) * ease );

			next = knot + dir * length;

			if ( ease > 0.001f )
			{
				var a = MathX.DegreeToRadian( _bolaSpinAngle + 120f * i );
				var radial = forward * MathF.Cos( a ) + right * MathF.Sin( a );
				var slot = knot + (radial * MathF.Cos( droopRad ) + Vector3.Down * MathF.Sin( droopRad )) * length;
				next = Vector3.Lerp( next, slot, ease );
			}

			_bolaStonePrev[i] = pos;
			_bolaStonePos[i] = next;
		}

		// The stones knock apart rather than sit inside each other.
		for ( var i = 0; i < BolaStoneCount; i++ )
		for ( var j = i + 1; j < BolaStoneCount; j++ )
		{
			var d = _bolaStonePos[j] - _bolaStonePos[i];
			var dist = d.Length;
			if ( dist >= minGap || dist < 1e-4f )
				continue;

			var push = d / dist * ((minGap - dist) * 0.5f);
			_bolaStonePos[i] -= push;
			_bolaStonePos[j] += push;
		}
	}

	/// <summary>The direction, no more than <paramref name="maxDegrees"/> from straight down (kept on the side it swung to).</summary>
	static Vector3 ClampBolaHang( Vector3 dir, float maxDegrees )
	{
		var maxRad = MathX.DegreeToRadian( Math.Clamp( maxDegrees, 0f, 90f ) );
		var down = -dir.z;
		if ( down >= MathF.Cos( maxRad ) )
			return dir;

		var side = dir.WithZ( 0f );
		if ( side.LengthSquared < 1e-6f )
			return Vector3.Down;

		return (Vector3.Down * MathF.Cos( maxRad ) + side.Normal * MathF.Sin( maxRad )).Normal;
	}

	void PlaceBolaStonesAndCords( Vector3 knot, float unitsPerMeter )
	{
		for ( var i = 0; i < BolaStoneCount; i++ )
		{
			var stone = _bolaStonePos[i];
			var dir = stone - knot;
			var length = dir.Length;
			var n = length > 1e-3f ? dir / length : Vector3.Down;
			var up = MathF.Abs( n.z ) > 0.99f ? Vector3.Forward : Vector3.Up;
			var rot = Rotation.LookAt( n, up );

			if ( _bolaStones[i] is { IsValid: true } s )
			{
				s.WorldPosition = stone;
				s.WorldRotation = rot;
			}

			if ( _bolaCords[i] is { IsValid: true } c )
			{
				// bola_cord is 1 m along +X from its origin: stretch it from the knot into the stone's middle, so the cord's end
				// is always inside the stone (cut at the surface, a stone the push-apart nudged or a lumpy blob left a gap and
				// the cord read as loose).
				var cordLength = MathF.Max( 0.5f, length );
				c.WorldPosition = knot;
				c.WorldRotation = rot;
				c.LocalScale = new Vector3( cordLength / unitsPerMeter, 1f, 1f );
			}
		}
	}

	bool IsLocalOwnerForPresentation()
	{
		var networked = GameObject.Network is { Active: true };
		return !networked || !GameObject.IsProxy;
	}

	bool EnsureBolaParts()
	{
		if ( _bolaKnot is { IsValid: true } )
			return true;

		DestroyBolaProp();
		_bolaKnot = CreateBolaPart( BolaKnotModelPath, "held_bola_knot" );
		if ( _bolaKnot is null )
			return false;

		for ( var i = 0; i < BolaStoneCount; i++ )
		{
			_bolaStones[i] = CreateBolaPart( BolaStoneModelPath, "held_bola_stone" );
			_bolaCords[i] = CreateBolaPart( BolaCordModelPath, "held_bola_cord" );
		}

		_bolaSimReady = false;
		return true;
	}

	GameObject CreateBolaPart( string modelPath, string name )
	{
		var model = Model.Load( modelPath );
		if ( model is null || model.IsError )
			return null;

		var go = new GameObject( true, name );
		go.NetworkMode = NetworkMode.Never;
		go.Parent = GameObject;
		go.Tags.Add( "ignore" );
		var renderer = go.Components.Create<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		return go;
	}

	void SetBolaPartsShown( bool shown )
	{
		SetBolaPartShown( _bolaKnot, shown );
		for ( var i = 0; i < BolaStoneCount; i++ )
		{
			SetBolaPartShown( _bolaStones[i], shown );
			SetBolaPartShown( _bolaCords[i], shown );
		}
	}

	static void SetBolaPartShown( GameObject go, bool shown )
	{
		if ( go is { IsValid: true } && go.Components.Get<ModelRenderer>() is { } r && r.Enabled != shown )
			r.Enabled = shown;
	}

	/// <summary>The arm goes back to the animation once the spin has eased out (same release as the pickaxe).</summary>
	void ReleaseBolaArm()
	{
		if ( !_bolaIkActive )
			return;

		_bolaIkActive = false;
		ResolveBody()?.SceneModel?.ClearBoneOverrides();
	}

	void DestroyBolaProp()
	{
		ReleaseBolaArm();
		_bolaPlaceReady = false;
		_bolaArmEase = 0f;
		_bolaSwingOut01 = 0f;

		if ( _bolaKnot is not null && _bolaKnot.IsValid() )
			_bolaKnot.Destroy();
		_bolaKnot = null;

		for ( var i = 0; i < BolaStoneCount; i++ )
		{
			if ( _bolaStones[i] is not null && _bolaStones[i].IsValid() )
				_bolaStones[i].Destroy();
			if ( _bolaCords[i] is not null && _bolaCords[i].IsValid() )
				_bolaCords[i].Destroy();
			_bolaStones[i] = null;
			_bolaCords[i] = null;
		}

		_bolaSwingOut01 = 0f;
		_bolaSimReady = false;
	}
}
