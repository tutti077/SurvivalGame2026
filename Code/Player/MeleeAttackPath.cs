using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Shared player-local combat-space attack path for host hits and debug overlay on <see cref="PlayerCombat"/>.
/// Local axes: +X forward, +Y up from the feet, +Z right — every attack basis carries yaw + camera pitch 1:1 (clamped to the
/// up/down caps), rotating about the shoulder-height pitch pivot (see <see cref="GetPitchPivotHeightLocal"/>), not the pawn origin.
/// The right / left / overhead strikes follow the strike clip's own blade (<see cref="SwordStrikeBlade"/>, baked by
/// <c>create_sword_anims.py</c>) with the tip one held-weapon blade length out (Mark 2026-11-27: the hits "should follow the
/// swords path of attack"). A weapon class with a keyed move for the swing (<see cref="WeaponMoveCatalog"/>) follows
/// that move's strike track; failing that, a weapon class with an
/// enabled <see cref="MeleeArcDesign"/> for the swing follows that designed path instead of the clip.
/// </summary>
public static class MeleeAttackPath
{
	/// <summary>Damage-swoop seconds — one class value for every attack type.</summary>
	public static float GetActiveDurationSeconds( PlayerCombat pc ) =>
		Math.Max( 0.04f, pc.GetMeleeActiveSeconds() );

	public static float GetAttackRange( PlayerCombat pc, byte attackType ) =>
		Math.Max( 8f, pc.GetMeleeAttackRangeUnits( attackType ) );

	/// <summary>
	/// Path samples for the debug overlay along one strike: <paramref name="perFrame"/> per gap between the clip's baked
	/// frames (the overlay knob <see cref="PlayerCombat.MeleeAttackArcDegreeStep"/> picks it: 15 / step).
	/// </summary>
	public static int GetArcPathSampleCount( byte attackType, float degreeStep )
	{
		var frames = Math.Max( 2, SwordStrikeBlade.FrameCount( attackType ) );
		var perFrame = Math.Max( 1, (int)MathF.Round( 15f / Math.Max( 1f, degreeStep ) ) );
		return (frames - 1) * perFrame + 1;
	}

	/// <summary>Stroke progress 0–1 for arc sample index 0…count−1.</summary>
	public static float ArcSampleIndexToProgress01( int sampleCount, int sampleIndex )
	{
		sampleCount = Math.Max( 1, sampleCount );
		sampleIndex = Math.Clamp( sampleIndex, 0, sampleCount - 1 );
		return sampleCount <= 1 ? 0f : sampleIndex / (float)(sampleCount - 1);
	}

	public static int RevealedArcSampleExclusiveEnd( float activeProgress01, int sampleCount )
	{
		if ( activeProgress01 < 1e-5f )
			return 0;

		return Math.Min( sampleCount, Math.Max( 1, (int)MathF.Ceiling( activeProgress01 * sampleCount - 1e-4f ) ) );
	}

	/// <summary>Signed yaw bucket for debug keying; keeps continuous turning steps at <paramref name="degreeStep"/> spacing.</summary>
	public static int QuantizeYawDegrees( float yawDegrees, float degreeStep )
	{
		degreeStep = Math.Max( 1f, degreeStep );
		return (int)MathF.Round( Angles.NormalizeAngle( yawDegrees ) / degreeStep );
	}

	/// <summary>Max rotation debug spokes for a full 360° turn (e.g. 72 at 5°).</summary>
	public static int GetRotationDebugSpokeCount( float degreeStep ) =>
		Math.Max( 1, (int)(360f / Math.Max( 1f, degreeStep )) );

	/// <summary>The swing pivot in world space (debug spokes, the guard ray origin): the pitch pivot over the body at shoulder height.</summary>
	public static Vector3 GetSwingPivotWorld( GameObject attacker, PlayerCombat pc, byte attackType ) =>
		GetSwingPivotWorld( attacker, pc, attackType, pc.GetMeleeCombatBasisRotation( attackType ) );

	public static Vector3 GetSwingPivotWorld( GameObject attacker, PlayerCombat pc, byte attackType, Rotation combatBasis )
	{
		if ( !attacker.IsValid() || pc is null )
			return pc?.GameObject.IsValid() == true ? pc.GameObject.WorldPosition : Vector3.Zero;

		var pivotLocal = new Vector3( 0f, GetPitchPivotHeightLocal( pc, attackType ), 0f );
		TransformLocalToWorld( attacker, pc, attackType, combatBasis, pivotLocal, pivotLocal, out var pivotWorld, out _ );
		return pivotWorld;
	}

	public static void EvaluateWorldBlade(
		GameObject attacker,
		PlayerCombat pc,
		byte attackType,
		float arcProgress01,
		out Vector3 tipWorld,
		out Vector3 heelWorld )
	{
		EvaluateWorldBlade( attacker, pc, attackType, arcProgress01, pc.GetMeleeCombatBasisRotation( attackType ), out tipWorld, out heelWorld );
	}

	public static void EvaluateWorldBlade(
		GameObject attacker,
		PlayerCombat pc,
		byte attackType,
		float arcProgress01,
		Rotation combatBasis,
		out Vector3 tipWorld,
		out Vector3 heelWorld )
	{
		EvaluateLocalBlade( pc, attackType, arcProgress01, out var tipLocal, out var heelLocal );
		TransformLocalToWorld( attacker, pc, attackType, combatBasis, tipLocal, heelLocal, out tipWorld, out heelWorld );
	}

	/// <summary>A design's tip and hilt at swing progress 0–1 in world space on this pawn (the <see cref="WeaponDesign"/> preview).</summary>
	public static void EvaluateWorldDesign( PlayerCombat pc, MeleeArcDesign design, float progress01, out Vector3 tipWorld, out Vector3 hiltWorld )
	{
		var attackType = design.AttackType;
		design.EvaluateLocal( progress01, pc.GetPawnUnitsPerMeter(), GetPitchPivotHeightLocal( pc, attackType ), out var tipLocal, out var hiltLocal );
		TransformLocalToWorld( pc.GameObject, pc, attackType, pc.GetMeleeCombatBasisRotation( attackType ), tipLocal, hiltLocal, out tipWorld, out hiltWorld );
	}

	/// <summary>
	/// Tip and heel at damage-window progress 0–1, pawn-local. A strike: the clip's fist + blade direction at that point of
	/// its swoop, the tip <see cref="PlayerCombat.GetMeleeBladeUnits"/> along the blade, the heel
	/// <see cref="PlayerCombat.MeleeBladeHeelFraction"/> of the way up from the fist; both shifted by
	/// <see cref="PlayerCombat.MeleeAttackPathVerticalOffset"/>.
	/// </summary>
	public static void EvaluateLocalBlade(
		PlayerCombat pc,
		byte attackType,
		float arcProgress01,
		out Vector3 tipLocal,
		out Vector3 heelLocal )
	{
		arcProgress01 = Math.Clamp( arcProgress01, 0f, 1f );

		// A player: the blade the player model's own strike clip draws (PlayerStrikeBlade), unless a designed path is live
		// for this swing. Ferals have none and go on to the engine human's paths below.
		var classId = pc.GetMeleeWeaponTimings().ClassId;
		if ( PlayerStrikeBlade.TryEvaluate( pc, attackType, arcProgress01, out var ownFist, out var ownDir )
			&& !MeleeArcDesignCatalog.TryGetActive( classId, attackType, out _ ) )
		{
			BladeFromFist( pc, ownFist, ownDir, out tipLocal, out heelLocal );
			// the strike's own turn onto the body's centre line (see Landing)
			var aimYaw = pc.GetMeleeAimYawDegrees( attackType );
			if ( aimYaw != 0f )
			{
				tipLocal = YawLocal( tipLocal, aimYaw );
				heelLocal = YawLocal( heelLocal, aimYaw );
			}

			return;
		}

		// A keyed move for this weapon class and swing (data/weapon_moves.json): the hit follows the same strike track the
		// weapon and both arms are posed on (PlayerAnimation WeaponMoves).
		if ( WeaponMoveCatalog.TryGetAttack( classId, attackType, out var move ) )
		{
			var upm = pc.GetPawnUnitsPerMeter();
			var pose = move.Strike.Evaluate( arcProgress01 );
			WeaponMoveCatalog.TipAndHeel( move, pose, pc.GetMeleeWeaponLengthUnits() / upm, pc.GetMeleeBladeUnits() / upm, out var tipM, out var heelM );
			var pivotHeight = GetPitchPivotHeightLocal( pc, attackType );
			tipLocal = new Vector3( tipM.x * upm, pivotHeight + tipM.z * upm, tipM.y * upm );
			heelLocal = new Vector3( heelM.x * upm, pivotHeight + heelM.z * upm, heelM.y * upm );
			return;
		}

		// A designed path for this weapon class and swing (WeaponDesign, data/melee_arc_designs.json) replaces the baked clip.
		if ( MeleeArcDesignCatalog.TryGetActive( classId, attackType, out var design ) )
		{
			design.EvaluateLocal( arcProgress01, pc.GetPawnUnitsPerMeter(), GetPitchPivotHeightLocal( pc, attackType ), out tipLocal, out heelLocal );
			return;
		}

		if ( !SwordStrikeBlade.TryEvaluate( attackType, arcProgress01, out var fist, out var dir ) )
		{
			// No baked table: a point on the pivot, which reaches nothing (SwordStrikeBlade warns once).
			tipLocal = heelLocal = new Vector3( 0f, GetPitchPivotHeightLocal( pc, attackType ), 0f );
			return;
		}

		BladeFromFist( pc, fist, dir, out tipLocal, out heelLocal );
	}

	/// <summary>A pawn-local point (x forward, y up, z right) turned about the body's vertical axis, + to the left.</summary>
	static Vector3 YawLocal( Vector3 p, float degrees )
	{
		var a = degrees * MathF.PI / 180f;
		float c = MathF.Cos( a ), s = MathF.Sin( a );
		return new Vector3( p.x * c + p.z * s, p.y, -p.x * s + p.z * c );
	}

	/// <summary>
	/// The turn that puts a player's strike on the body's centre line. A side cut crosses that line in front by itself;
	/// an overhead or a thrust is furthest forward a little to one side (the weapon hand), so the whole path is turned by
	/// <see cref="YawDegrees"/> to land it on the line (the drawn body turns with it, PlayerAnimation.OwnModelTilt.cs).
	/// </summary>
	internal struct Landing
	{
		public float YawDegrees;

		/// <summary>Damage-arc progress (0..1) at which the tip first comes onto a body standing straight ahead; below 0 =
		/// the path never does (or a feral / designed path): callers fall back to
		/// <see cref="PlayerCombat.ChamberContactLeadSeconds"/>.</summary>
		public float FrontProgress01;
	}

	/// <summary>Half the width of the body the front-contact scan aims at (pawn units), and the height the tip must be under.</summary>
	const float FrontContactHalfWidthUnits = 10f;
	const float FrontContactMaxHeightUnits = 80f;

	/// <summary>Largest turn an overhead or thrust is given to land on the centre line, degrees.</summary>
	const float LandingYawLimitDegrees = 15f;

	/// <summary>Scanned with <see cref="PlayerCombat.MeleePathIsHeavy"/> already set to the clip wanted (PlayerCombat.GetMeleeLanding).</summary>
	internal static Landing ComputeLanding( PlayerCombat pc, byte attackType )
	{
		// ferals and designed paths are not turned
		var classId = pc.GetMeleeWeaponTimings().ClassId;
		if ( PlayerStrikeBlade.FrameCount( pc, attackType ) < 2 || MeleeArcDesignCatalog.TryGetActive( classId, attackType, out _ ) )
			return new Landing { FrontProgress01 = -1f };

		const int steps = 60;
		var side = attackType is MeleeAttackTypes.Left or MeleeAttackTypes.Right;
		var crossed = false;
		Vector3 front = default, previous = default;
		var frontX = float.MinValue;
		var frontProgress = -1f;
		for ( var i = 0; i <= steps; i++ )
		{
			PlayerStrikeBlade.TryEvaluate( pc, attackType, i / (float)steps, out var fist, out var dir );
			BladeFromFist( pc, fist, dir, out var tip, out _ );
			if ( frontProgress < 0f && tip.x > 0f && MathF.Abs( tip.z ) <= FrontContactHalfWidthUnits && tip.y <= FrontContactMaxHeightUnits )
				frontProgress = i / (float)steps;
			if ( tip.x > frontX )
			{
				frontX = tip.x;
				front = tip;
			}

			if ( side && i > 0 && tip.x > 0f && previous.x > 0f && (previous.z > 0f) != (tip.z > 0f) )
				crossed = true;

			previous = tip;
		}

		if ( crossed )
			return new Landing { FrontProgress01 = frontProgress };

		return new Landing { FrontProgress01 = frontProgress, YawDegrees = Math.Clamp( MathF.Atan2( front.z, Math.Max( 1f, front.x ) ) * 180f / MathF.PI, -LandingYawLimitDegrees, LandingYawLimitDegrees ) };
	}

	/// <summary>Tip and heel of the held blade from a clip's fist and blade direction (pawn-local).</summary>
	static void BladeFromFist( PlayerCombat pc, Vector3 fist, Vector3 dir, out Vector3 tipLocal, out Vector3 heelLocal )
	{
		var blade = pc.GetMeleeBladeUnits();
		var lift = new Vector3( 0f, pc.MeleeAttackPathVerticalOffset, 0f );
		tipLocal = fist + dir * blade + lift;
		// an item with a head (a spear) hits with that length at the tip only; every other from the heel fraction up
		var head = pc.MeleeStrikeHeadUnits;
		var heelAlong = head > 0f ? Math.Max( 0f, blade - head ) : blade * Math.Clamp( pc.MeleeBladeHeelFraction, 0f, 0.9f );
		heelLocal = fist + dir * heelAlong + lift;
	}

	/// <summary>A point given in meters from the swing pivot (x forward, y right, z up) in world space on this pawn (keyed weapon moves).</summary>
	public static Vector3 PivotMetersToWorld( PlayerCombat pc, byte attackType, Rotation combatBasis, Vector3 meters )
	{
		var upm = pc.GetPawnUnitsPerMeter();
		var origin = pc.GameObject.WorldPosition + Vector3.Up * GetPitchPivotHeightLocal( pc, attackType );
		return origin + (combatBasis.Forward * meters.x + combatBasis.Right * meters.y + combatBasis.Up * meters.z) * upm;
	}

	/// <summary>Height on the pawn the pitched basis rotates about — shoulder-adjacent so tipping the swing never pushes the
	/// path off the body.</summary>
	internal static float GetPitchPivotHeightLocal( PlayerCombat pc, byte attackType ) =>
		pc.ServerEyeHeight + pc.MeleeAttackZaxisStart + pc.MeleeAttackPathVerticalOffset;

	static void TransformLocalToWorld(
		GameObject attacker,
		PlayerCombat pc,
		byte attackType,
		Rotation combatBasis,
		Vector3 tipLocal,
		Vector3 heelLocal,
		out Vector3 tipWorld,
		out Vector3 heelWorld )
	{
		if ( !attacker.IsValid() )
		{
			tipWorld = tipLocal;
			heelWorld = heelLocal;
			return;
		}

		var pivotY = GetPitchPivotHeightLocal( pc, attackType );
		var origin = attacker.WorldPosition + Vector3.Up * pivotY;
		var forward = combatBasis.Forward;
		var up = combatBasis.Up;
		var right = combatBasis.Right;
		tipWorld = origin + forward * tipLocal.x + up * (tipLocal.y - pivotY) + right * tipLocal.z;
		heelWorld = origin + forward * heelLocal.x + up * (heelLocal.y - pivotY) + right * heelLocal.z;
	}
}
