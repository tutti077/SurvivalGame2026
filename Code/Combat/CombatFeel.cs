using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Hit stop (Mark 2026-12-27, the combat feel pass: "Yeah can you add all of these?"): on a clean hit the attacker's and the
/// victim's drawn bodies freeze for a few frames, so the blow reads as having connected. Presentation only, on every peer
/// from the host's impact notice (<c>PlayerCombat.CombatFeel.cs</c>): the host's swing clock, damage and timings never
/// stop. The drawn bodies (<c>PlayerAnimation.OwnModel.cs</c>, <c>EntityCombat.OwnBody.cs</c>) ask <see cref="IsFrozen"/>
/// each frame: while frozen their animation rate is 0 and their strike playhead clock is pushed on by the frame time, so the
/// blade holds where it struck and then carries on from there (it ends that much later, inside the follow-through).
/// </summary>
public static class CombatHitStop
{
	/// <summary>Root object → this machine's time its freeze ends.</summary>
	static readonly Dictionary<GameObject, double> Until = new();

	/// <summary>Freeze <paramref name="go"/>'s pawn (its root) for <paramref name="seconds"/> from now (a longer freeze already running wins).</summary>
	public static void Freeze( GameObject go, float seconds )
	{
		if ( go is null || !go.IsValid() || seconds <= 0f )
			return;

		var root = go.Root ?? go;
		var end = Time.NowDouble + seconds;
		if ( !Until.TryGetValue( root, out var was ) || was < end )
			Until[root] = end;

		// Nothing else clears the table: forget the stale ones whenever it grows.
		if ( Until.Count > 32 )
			Prune();
	}

	/// <summary>True while <paramref name="go"/>'s pawn is held in a hit stop on this machine.</summary>
	public static bool IsFrozen( GameObject go )
	{
		if ( Until.Count == 0 || go is null || !go.IsValid() )
			return false;

		var root = go.Root ?? go;
		if ( !Until.TryGetValue( root, out var end ) )
			return false;
		if ( Time.NowDouble < end )
			return true;

		Until.Remove( root );
		return false;
	}

	static readonly List<GameObject> Stale = new();

	static void Prune()
	{
		var now = Time.NowDouble;
		Stale.Clear();
		foreach ( var (go, end) in Until )
		{
			if ( end <= now || go is null || !go.IsValid() )
				Stale.Add( go );
		}

		foreach ( var go in Stale )
			Until.Remove( go );
	}
}

/// <summary>
/// The bounce of a blocked swing on the drawn body (Mark 2026-12-27: "when we block an attack the sword shouldn't just stop
/// where it's blocked but like bounce off, it'll help make it feel more realistic"). Until then the cut on contact
/// (<c>PlayerAnimation.CutMeleeStrikeOnContact</c>) only let the strike layer fade out over 0.28 s while its playhead ran on,
/// so the blade came to a soft stop and drifted back to the carry - it read as stopping. Now the strike stays fully shown and
/// its playhead runs BACKWARDS from where the blades met: a short hold at the contact, then a fast kick back the way it came
/// that slows as it goes (<see cref="Playhead"/>), and only then the strike layer fades out, held on that rebound frame.
/// Presentation only; the host's blocked recovery and lockout are unchanged. One per drawn body: the player model and the
/// ferals' own bodies call the same numbers.
/// </summary>
public static class CombatBounce
{
	/// <summary>The blade stays where the blades met this long (a tiny hit stop of its own).</summary>
	public const float ContactHoldSeconds = 0.04f;

	/// <summary>Then it kicks back over this long, fast at first and slowing (ease-out).</summary>
	public const float ReboundSeconds = 0.16f;

	/// <summary>How far back along its own path the blade goes: this much of the strike clip's time at class pace (the
	/// one-handed light sweep is 0.2 s, so about half of it).</summary>
	public const float ReboundClipSeconds = 0.1f;

	/// <summary>Hold + rebound: while it runs the drawn strike stays fully shown.</summary>
	public static float TotalSeconds => ContactHoldSeconds + ReboundSeconds;

	/// <summary>True while a bounce started at <paramref name="startedAt"/> still owns the strike layer.</summary>
	public static bool IsRunning( double startedAt, double now ) =>
		!double.IsNaN( startedAt ) && now >= startedAt && now < startedAt + TotalSeconds;

	/// <summary>
	/// The strike playhead (seconds since the release at class pace, as <c>PlayerStrikeBlade.TryPlayhead</c> takes it) of a
	/// bounce that started at <paramref name="startedAt"/> from <paramref name="contactSince"/>: held, kicked back, then held on
	/// the rebound frame for as long as the layer still fades.
	/// </summary>
	public static float Playhead( double startedAt, double now, float contactSince )
	{
		var t = (float)(now - startedAt) - ContactHoldSeconds;
		if ( t <= 0f )
			return contactSince;

		var back = Math.Min( ReboundClipSeconds, Math.Max( 0f, contactSince ) );
		var u = Math.Clamp( t / ReboundSeconds, 0f, 1f );
		var ease = 1f - (1f - u) * (1f - u) * (1f - u);
		return contactSince - back * ease;
	}
}
