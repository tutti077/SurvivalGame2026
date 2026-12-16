using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Keyed weapon moves on screen (Mark 2026-12-02: the staff "should be like bo staff animations", the spear jabs, the
/// Hand Wraps punch with either arm, the dagger guards like a boxer; "an animated windup, not just snap to a position").
/// A weapon class with a row in <c>data/weapon_moves.json</c> (<see cref="WeaponMoveCatalog"/>) is posed on that row's keys
/// instead of the sword clip's arms:
/// <list type="bullet">
/// <item><b>Wind-up:</b> the wind-up track read at the swing's own draw share (<see cref="_windShown"/>), so the weapon
/// keeps moving from the press to the cocked pose. <b>Strike:</b> the strike track at the damage window's progress - the
/// track the host hits along (<see cref="MeleeAttackPath"/>). <b>Guard:</b> the class's keyed guard pose for the side.</item>
/// <item>Both arms are solved onto the keys (<see cref="SolveTwoBoneArm"/>, bone overrides) and the weapon is laid
/// through / in the fists per the move's <see cref="WeaponMoveHold"/>; the body under them is the clip's.</item>
/// <item>The pose is eased in pivot space (fast in a swing, slower between guards), and blended against the clip over
/// <see cref="WeaponMoveBlendInSeconds"/> / <see cref="WeaponMoveBlendOutSeconds"/>, so nothing snaps.</item>
/// </list>
/// Render-only and per peer. Third person only (the first-person arms keep the clip).
/// </summary>
public sealed partial class PlayerAnimation
{
	const float WeaponMoveBlendInSeconds = 0.12f, WeaponMoveBlendOutSeconds = 0.2f;

	/// <summary>How fast the shown pose chases the keyed one, 1/s: a swing follows almost exactly, a guard change glides.</summary>
	const float WeaponMoveSwingFollow = 45f, WeaponMoveGuardFollow = 14f;

	/// <summary>How far each joint of the left hand's fingers closes: round a pole, and into a fist (degrees per joint).</summary>
	const float WeaponMoveShaftCurlDegrees = 58f, WeaponMoveFistCurlDegrees = 72f;

	float _moveWeight;
	float _moveStrikeProgress;
	bool _movePoseValid;
	WeaponMovePose _movePose;
	WeaponMoveHold _moveHold;
	byte _moveBasisType = MeleeAttackTypes.Forward;
	bool _moveIsGuard;

	/// <summary>The left hand as a keyed move solved it this frame (the off-hand model rides it).</summary>
	Transform? _moveLeftHandSolved;

	GameObject _offHandHeld;
	string _offHandHeldModelPath;
	HeldModelFit _offHandFit;

	/// <summary>How far the arms and weapon are on a keyed move this frame on this peer, 0..1 (tests and films read it).</summary>
	public float WeaponMove01 => _moveWeight;

	/// <summary>True when this swing has a keyed move that asks for the thrust body clips.</summary>
	bool SwingMoveUsesStabClip( byte attackType ) =>
		ResolveCombat() is { IsValid: true } combat
		&& WeaponMoveCatalog.TryGetAttack( combat.GetMeleeWeaponTimings().ClassId, attackType, out var move )
		&& move.Clip == "stab";

	/// <summary>OnPreRender, after the weapon is placed in the right fist and before the plain two-hand grip.</summary>
	void TickWeaponMoves()
	{
		_moveLeftHandSolved = null;
		var combat = ResolveCombat();
		var body = ResolveBody();
		var usable = combat is not null && combat.IsValid() && body is not null && body.IsValid()
		             && MeleeOneHandedGrip && _demoStickIsHeldModel && _demoStickFit.Valid
		             && _meleeDemoStick is not null && _meleeDemoStick.IsValid()
		             && !_firstPersonShown && !_hitReactionPoseActive && !_ledgeMantlePoseActive
		             && !HasPickaxeShown;

		var active = false;
		WeaponMovePose target = default;
		var hold = _moveHold;
		var classId = usable ? combat.GetMeleeWeaponTimings().ClassId : null;
		if ( usable && HasActiveMeleeSwingPresentation && WeaponMoveCatalog.TryGetAttack( classId, _swordAttackType, out var move ) )
		{
			active = true;
			hold = move.Hold;
			_moveIsGuard = false;
			_moveBasisType = _swordAttackType;
			if ( !_swordStrikeStarted )
			{
				_moveStrikeProgress = 0f;
				target = move.Windup.Valid ? move.Windup.Evaluate( _windShown ) : move.Strike.Evaluate( 0f );
			}
			else
			{
				if ( combat.TryGetShownDamageArcProgress( _swordAttackType, out var shown ) )
					_moveStrikeProgress = MathF.Max( _moveStrikeProgress, shown );
				target = move.Strike.Evaluate( _moveStrikeProgress );
			}
		}
		else if ( usable && IsGuardStanceShown()
		          && WeaponMoveCatalog.TryGetGuard( classId, _appliedSwordGuardDir is >= 0 and <= 2 ? (byte)_appliedSwordGuardDir : SwingDirs.Up, out target, out hold ) )
		{
			active = true;
			_moveIsGuard = true;
			_moveBasisType = MeleeAttackTypes.Forward;
		}

		var step = Time.Delta / (active ? WeaponMoveBlendInSeconds : WeaponMoveBlendOutSeconds);
		_moveWeight = usable ? Math.Clamp( _moveWeight + (active ? step : -step), 0f, 1f ) : 0f;
		if ( _moveWeight <= 1e-3f )
		{
			_movePoseValid = false;
			return;
		}

		if ( active )
		{
			var follow = _movePoseValid ? 1f - MathF.Exp( -Time.Delta * (_moveIsGuard ? WeaponMoveGuardFollow : WeaponMoveSwingFollow) ) : 1f;
			_movePose = WeaponMovePose.Lerp( _movePose, target, follow );
			_moveHold = hold;
			_movePoseValid = true;
		}

		if ( !_movePoseValid
		     || !TryGetFirstAnimationBoneTransform( body, DemoStickRightBoneCandidates, out var animRight )
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "hand_L" }, out var animLeft ) )
			return;

		var w = _moveWeight * _moveWeight * (3f - 2f * _moveWeight);
		var upm = ResolvePawnUnitsPerMeter();
		var basis = combat.GetMeleeCombatBasisRotation( _moveBasisType );
		Vector3 ToWorld( Vector3 meters ) => MeleeAttackPath.PivotMetersToWorld( combat, _moveBasisType, basis, meters );
		Vector3 DirToWorld( Vector3 d ) => (basis.Forward * d.x + basis.Right * d.y + basis.Up * d.z).Normal;

		var bodyRot = body.GameObject.WorldRotation;
		// A guard tucks the elbows in under the fists (a boxer's cover); a swing lets them out.
		var spread = _moveIsGuard ? 0.12f : 0.6f;
		var rightPole = bodyRot.Right * spread + Vector3.Down * 0.8f;
		var leftPole = bodyRot.Left * spread + Vector3.Down * 0.8f;

		ResolveHeldStickTransform( animRight, out var clipRot, out _, out var clipGrip );
		var rightTarget = Vector3.Lerp( animRight.Position, ToWorld( _movePose.Right ), w );
		_twoHandIkActive = true;

		if ( _moveHold == WeaponMoveHold.Fists )
		{
			// Both fists placed; each hand keeps its animated set on the forearm, and the weapon rides the right fist.
			if ( SolveTwoBoneArm( body, "arm_upper_R", "arm_lower_R", "hand_R", rightTarget, rightPole, null ) is { } fist )
			{
				ResolveHeldStickTransform( fist, out var rot, out var pos, out _ );
				_meleeDemoStick.WorldRotation = rot;
				_meleeDemoStick.WorldPosition = pos;
			}

			_moveLeftHandSolved = SolveTwoBoneArm( body, "arm_upper_L", "arm_lower_L", "hand_L",
				Vector3.Lerp( animLeft.Position, ToWorld( _movePose.Left ), w ), leftPole, null );
			if ( _moveLeftHandSolved is { } leftFist )
				CurlFingers( body, "L", animLeft, leftFist, WeaponMoveFistCurlDegrees * w );
			return;
		}

		var shaft = _moveHold == WeaponMoveHold.Shaft;
		var headDir = shaft ? DirToWorld( WeaponMoveCatalog.ShaftDirection( _movePose ) ) : DirToWorld( _movePose.Dir );
		var keyedRot = Rotation.FromToRotation( clipRot * _demoStickFit.HeadDir, headDir ) * clipRot;
		var weaponRot = Rotation.Slerp( clipRot, keyedRot, w );
		// Where the right fist holds the weapon, in the model's space: a shaft at the key's place along it, else the clip's grip.
		var grip = shaft
			? Vector3.Lerp( clipGrip, _demoStickFit.ButtPoint + _demoStickFit.HeadDir * Math.Min( _movePose.RightGrip * upm, _demoStickFit.Length ) - MeleeDemoStickLocalOffset, w )
			: clipGrip;

		if ( SolveTwoBoneArm( body, "arm_upper_R", "arm_lower_R", "hand_R", rightTarget, rightPole,
			    weaponRot * clipRot.Inverse * animRight.Rotation ) is not { } right )
			return;

		var along = weaponRot * _demoStickFit.HeadDir;
		if ( _moveHold == WeaponMoveHold.Rigid )
		{
			_meleeDemoStick.WorldRotation = weaponRot;
			_meleeDemoStick.WorldPosition = right.Position - weaponRot * grip;
			return;
		}

		// A pole: the left hand takes its key's place on the shaft (Shaft) or the furthest point up it that it reaches (ShaftSlide).
		var rightAlong = Vector3.Dot( grip + MeleeDemoStickLocalOffset - _demoStickFit.ButtPoint, _demoStickFit.HeadDir );
		var leftAlong = Math.Min( _movePose.LeftGrip * upm, _demoStickFit.Length );
		if ( !shaft && TryGetFirstAnimationBoneTransform( body, new[] { "arm_upper_L" }, out var shoulder )
		     && TryGetFirstAnimationBoneTransform( body, new[] { "arm_lower_L" }, out var elbow ) )
		{
			var reach = (shoulder.Position.Distance( elbow.Position ) + elbow.Position.Distance( animLeft.Position )) * TwoHandReachShare;
			var rel = right.Position - shoulder.Position;
			var b = Vector3.Dot( rel, along );
			var disc = b * b - (rel.LengthSquared - reach * reach);
			var furthest = rightAlong + (disc >= 0f ? -b + MathF.Sqrt( disc ) : -b);
			leftAlong = Math.Clamp( furthest, Math.Min( leftAlong, rightAlong + 0.2f * upm ), leftAlong );
		}

		var leftTarget = Vector3.Lerp( animLeft.Position, right.Position + along * (leftAlong - rightAlong), w );
		// The left fist turns onto the shaft: the smallest turn that lines its handle axis up with the pole.
		var handAxis = animLeft.Rotation.Up;
		var leftRot = Rotation.FromToRotation( handAxis, Vector3.Dot( handAxis, along ) >= 0f ? along : -along ) * animLeft.Rotation;
		var left = SolveTwoBoneArm( body, "arm_upper_L", "arm_lower_L", "hand_L", leftTarget, leftPole,
			Rotation.Slerp( animLeft.Rotation, leftRot, w ) );
		_moveLeftHandSolved = left;
		if ( left is { } gripping )
			CurlFingers( body, "L", animLeft, gripping, WeaponMoveShaftCurlDegrees * w );

		// Lay the pole through the fists as they were solved (an arm at full stretch falls short of its key).
		if ( shaft && left is { } solvedLeft && MathF.Abs( leftAlong - rightAlong ) > 1f )
		{
			var through = (solvedLeft.Position - right.Position) * MathF.Sign( leftAlong - rightAlong );
			if ( through.LengthSquared > 1f )
				weaponRot = Rotation.Slerp( weaponRot, Rotation.FromToRotation( along, through.Normal ) * weaponRot, w );
		}

		_meleeDemoStick.WorldRotation = weaponRot;
		_meleeDemoStick.WorldPosition = right.Position - weaponRot * grip;
	}

	/// <summary>
	/// OnPreRender, after every arm solve: a weapon worn on both hands (Hand Wraps, profile <c>offHandHeldModel</c>) shows
	/// its second piece on the left fist, placed the way the right fist holds the first.
	/// </summary>
	void TickOffHandHeldModel()
	{
		var path = ResolvePresentationMainHandProfile()?.OffHandHeldModel;
		var body = ResolveBody();
		if ( string.IsNullOrWhiteSpace( path ) || body is null || !body.IsValid() || _meleeDemoStick is null || !_meleeDemoStick.IsValid() )
		{
			if ( _offHandHeld is not null && _offHandHeld.IsValid() )
				_offHandHeld.Destroy();
			_offHandHeld = null;
			_offHandHeldModelPath = null;
			return;
		}

		if ( _offHandHeld is null || !_offHandHeld.IsValid() || !string.Equals( _offHandHeldModelPath, path, StringComparison.OrdinalIgnoreCase ) )
		{
			if ( _offHandHeld is not null && _offHandHeld.IsValid() )
				_offHandHeld.Destroy();

			var model = Model.Load( path.Trim() );
			_offHandHeldModelPath = path;
			_offHandFit = HeldModelFit.FromModel( model );
			_offHandHeld = new GameObject( true, "OffHandHeld" );
			_offHandHeld.NetworkMode = NetworkMode.Never;   // local presentation, like the main-hand model
			_offHandHeld.Parent = GameObject;
			_offHandHeld.Tags.Add( "ignore" );
			var renderer = _offHandHeld.Components.Create<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		_offHandHeld.Enabled = _meleeDemoStick.Enabled;
		if ( !_offHandFit.Valid )
			return;

		Transform hold;
		if ( _moveLeftHandSolved is { } solved )
			hold = solved;
		else if ( !TryGetFirstBoneTransform( body, new[] { "hand_L" }, out hold ) )
			return;

		// The left hand is the right hand's mirror: the same grip with the knuckle side flipped across the fist.
		var frame = Rotation.LookAt( hold.Rotation.Up, hold.Rotation * -HoldEdgeLocal );
		var rot = frame * MeleeDemoStickLocalAngles.ToRotation() * Rotation.LookAt( _offHandFit.HeadDir, _offHandFit.EdgeDir ).Inverse;
		var gripLocal = _offHandFit.ButtPoint + _offHandFit.HeadDir * (_offHandFit.Length * Math.Clamp( MeleeDemoStickGripAlongLength, 0f, 1f ));
		_offHandHeld.WorldRotation = rot;
		_offHandHeld.WorldPosition = hold.Position - rot * gripLocal;
	}

	/// <summary>The Hand Wraps drawn on the player model's fists: [0] right (grip_r), [1] left (grip_l).</summary>
	readonly GameObject[] _ownWraps = new GameObject[2];
	string _ownWrapsModelPath;
	HeldModelFit _ownWrapsFit;

	/// <summary>
	/// Hand Wraps on the player model (Mark 2026-12-15, a wrap on each fist as before). The fist set draws nothing in the
	/// player model's grip (<see cref="PlaceOwnHeld"/>: weapon set 5 is a bare fist, and the blade, glint and swing tilt
	/// all read that grip as empty), and the two wraps sat on the hidden engine body's hands, so a player wearing them
	/// showed bare fists. Here they are drawn as dress on the drawn grips only - never as the held weapon, so nothing the
	/// hit path or the trail reads changes. Shown exactly while the engine body shows its off-hand wrap
	/// (<see cref="TickOffHandHeldModel"/>), the main-hand profile's held model on the right fist, the off-hand model on
	/// the left; held like any weapon in the grip, butt down, <see cref="PlayerStrikeBlade.GripUpUnits"/> of the fist set
	/// below the fist, studs on the edge side (the knuckles). Children of the player model, so its sweep leaves them drawn
	/// and they draw as it does (shadow only in first person). OnPreRender from <see cref="TickOwnModel"/>, after the grips
	/// are final.
	/// </summary>
	/// <summary>Degrees the model's grip_r leans its blade off square toward the fingers (create_player_model GRIP_SLANT:
	/// a hilt sits at a slant across the palm). grip_l stays square, for the bow.</summary>
	const float OwnGripSlantDegrees = 35f;  // the diagonal grip (Mark 2026-12-16), matching create_player_model GRIP_SLANT

	/// <summary>Turns the slanted right grip back to square about its own X, so a wrap sits across the fist as before:
	/// the square blade is Y cos - Z sin, the square edge Y sin + Z cos (grip-local).</summary>
	static Rotation OwnWrapUnslant => Rotation.LookAt( new Vector3( 1f, 0f, 0f ),
		new Vector3( 0f, MathF.Sin( OwnGripSlantDegrees * MathF.PI / 180f ), MathF.Cos( OwnGripSlantDegrees * MathF.PI / 180f ) ) );

	void PlaceOwnHandWraps()
	{
		var profile = ResolvePresentationMainHandProfile();
		var show = _offHandHeld is { IsValid: true, Enabled: true } && _ownHeldWanted == 5 && profile is not null
		           && !string.IsNullOrWhiteSpace( profile.HeldModel ) && !string.IsNullOrWhiteSpace( profile.OffHandHeldModel )
		           && _ownGripsValid && _ownModelObject.IsValid();
		if ( !show )
		{
			DestroyOwnHandWraps();
			return;
		}

		var paths = new[] { profile.HeldModel.Trim(), profile.OffHandHeldModel.Trim() };
		var key = paths[0] + "|" + paths[1];
		if ( !string.Equals( key, _ownWrapsModelPath, StringComparison.OrdinalIgnoreCase ) || _ownWraps[0] is not { IsValid: true } || _ownWraps[1] is not { IsValid: true } )
		{
			DestroyOwnHandWraps();
			_ownWrapsModelPath = key;
			for ( var side = 0; side < 2; side++ )
			{
				var wrap = new GameObject( true, side == 0 ? "OwnModelWrapR" : "OwnModelWrapL" );
				wrap.Flags |= GameObjectFlags.NotSaved;
				wrap.NetworkMode = NetworkMode.Never;
				wrap.SetParent( _ownModelObject );
				wrap.Tags.Add( "ignore" );
				var renderer = wrap.Components.Create<ModelRenderer>();
				renderer.Model = Model.Load( paths[side] );
				if ( side == 0 )
					_ownWrapsFit = HeldModelFit.FromModel( renderer.Model );
				_ownWraps[side] = wrap;
			}
		}

		var localRot = _ownWrapsFit.Valid
			? Rotation.LookAt( OwnGripUp, OwnGripEdge ) * Rotation.LookAt( _ownWrapsFit.HeadDir, _ownWrapsFit.EdgeDir ).Inverse
			: Rotation.Identity;
		var localPos = OwnGripUp * -PlayerStrikeBlade.GripUpUnits( 5 ) - localRot * (_ownWrapsFit.Valid ? _ownWrapsFit.ButtPoint : Vector3.Zero);
		for ( var side = 0; side < 2; side++ )
		{
			var wrap = _ownWraps[side];
			var grip = side == 0 ? _ownGripRWorld : _ownGripLWorld;
			var turn = side == 0 ? grip.Rotation * OwnWrapUnslant : grip.Rotation;   // the right grip slants like a hilt; a wrap sits square
			wrap.WorldRotation = turn * localRot;
			wrap.WorldPosition = grip.Position + turn * localPos;
			if ( wrap.Components.Get<ModelRenderer>() is { IsValid: true } renderer && renderer.RenderType != _ownModel.RenderType )
				renderer.RenderType = _ownModel.RenderType;
		}
	}

	void DestroyOwnHandWraps()
	{
		for ( var side = 0; side < 2; side++ )
		{
			if ( _ownWraps[side] is { IsValid: true } wrap )
				wrap.Destroy();
			_ownWraps[side] = null;
		}

		_ownWrapsModelPath = null;
	}
}
