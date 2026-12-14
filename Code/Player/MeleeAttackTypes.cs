using System;
using Sandbox;

namespace Survival;

/// <summary>Locked attack pattern selected from the directional cursor (see <see cref="FromCursorDir"/>).</summary>
public static class MeleeAttackTypes
{
	public const byte Left = 0;
	public const byte Right = 1;
	public const byte Forward = 2;

	/// <summary>
	/// The stab: a straight thrust at the target with the body leaning into it (the Body pose only - no step, no root
	/// turn). There is no down side (Mark 2026-12-02: "It will only be left right up forever"): it is the Wrist Blade's
	/// jab, whatever side the cursor is on (PlayerCombat.WristBlade.cs), and the up side of a weapon whose profile says
	/// <c>upAttack: stab</c> - spear, dagger, fist (PlayerCombat.ResolveAttackTypeFromCursorDir).
	/// </summary>
	public const byte Stab = 3;

	/// <summary>
	/// Maps cursor cardinal to attack type: right→Right, left→Left, up→Forward (the overhead).
	/// When <paramref name="southpawSwing"/> is true, left/right are swapped (legacy inverted mapping).
	/// </summary>
	public static byte FromCursorDir( byte cursorDir, bool southpawSwing = false )
	{
		if ( cursorDir == SwingDirs.Right )
			return southpawSwing ? Left : Right;
		if ( cursorDir == SwingDirs.Left )
			return southpawSwing ? Right : Left;
		return Forward;
	}

	/// <summary>The cursor side that picks <paramref name="attackType"/> (the inverse of <see cref="FromCursorDir"/>, no southpaw).</summary>
	public static byte ToCursorDir( byte attackType ) => attackType switch
	{
		Left => SwingDirs.Left,
		Right => SwingDirs.Right,
		_ => SwingDirs.Up,
	};

	/// <summary>
	/// The swing that chambers <paramref name="attackType"/> (Mark 2026-11-16: "it needs to mirror the attack. Overhead to
	/// overhead then left attack vs right and right attack vs left"); a Wrist Blade jab is chambered by a jab.
	/// </summary>
	public static byte Mirror( byte attackType ) => attackType switch
	{
		Left => Right,
		Right => Left,
		Stab => Stab,
		_ => Forward,
	};

	public static string Label( byte attackType )
	{
		if ( attackType == Left ) return "LeftAttack";
		if ( attackType == Right ) return "RightAttack";
		if ( attackType == Forward ) return "ForwardAttack";
		if ( attackType == Stab ) return "StabAttack";
		return "?";
	}
}

/// <summary>Attack timeline phases: windup (no damage) → active (the sweep deals damage) → recovery.</summary>
public static class MeleeAttackStates
{
	public const byte Windup = 0;
	public const byte Active = 1;
	public const byte Recovery = 2;

	public static string Label( byte state )
	{
		return state switch
		{
			Windup => "Windup",
			Active => "Active",
			Recovery => "Recovery",
			_ => "?"
		};
	}

	public static bool DealsDamage( byte state ) =>
		state == Active;
}

/// <summary>Server-authoritative hit data for one target during one attack instance.</summary>
public readonly record struct MeleeHitResult
{
	public Guid AttackerId { get; init; }
	public Guid TargetId { get; init; }
	public ushort AttackInstanceId { get; init; }
	public byte AttackType { get; init; }
	public byte AttackState { get; init; }
	public Vector3 HitPosition { get; init; }
	public float DamageApplied { get; init; }
	public int TargetsHitCount { get; init; }
	public bool TargetWasAlreadyHit { get; init; }
	public bool WasBlocked { get; init; }
	/// <summary>True when the defender's own swing intercepted this one (a chamber; subset of <see cref="WasBlocked"/>).</summary>
	public bool WasChambered { get; init; }
	/// <summary>The attacking swing was a riposte (PlayerCombat.Riposte.cs) - effects read it to mark the punish.</summary>
	public bool WasRiposte { get; init; }
	public float IncomingAngleDegrees { get; init; }
}
