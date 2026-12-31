#nullable disable
using System;
using Sandbox;

namespace Survival;

/// <summary>One fighter of a duel round as the referee, the recorder and the other fighter see it: a duel bot's pawn
/// (<see cref="DuelFighter"/>) or a feral (<see cref="EntityCombat"/> on its own <see cref="PlayerCombat"/>).</summary>
sealed class DuelSide
{
	public int Index { get; init; }
	public GameObject Root { get; init; }
	public PlayerCombat Combat { get; init; }
	/// <summary>Null for a feral.</summary>
	public DuelFighter Bot { get; init; }
	/// <summary>Shown in the report: "spammer/average", "feral L1".</summary>
	public string Label { get; init; }
	public string Style { get; init; }
	public string Human { get; init; }
	public bool IsFeral => Bot is null;

	public PlayerVitals PlayerVitals { get; init; }
	public EntityVitals EntityVitals { get; init; }

	public bool IsValid => Root.IsValid() && Combat.IsValid();

	public float Health => PlayerVitals is not null ? PlayerVitals.CurrentHealth
		: EntityVitals is not null ? EntityVitals.CurrentHealth : 0f;

	public bool IsDown =>
		!IsValid
		|| (PlayerVitals is not null && (PlayerVitals.IsDowned || PlayerVitals.CurrentHealth <= 0.001f))
		|| (EntityVitals is not null && (EntityVitals.IsDead || EntityVitals.CurrentHealth <= 0.001f));

	/// <summary>Stunned or locked out: a guard pressed now waits (the host raises a held guard the moment the lock ends).</summary>
	public bool IsLocked => Combat.IsValid() && Combat.IsCombatActionLocked;

	public bool GuardUp => Combat.IsValid() && Combat.IsAuthoritativeMeleeBlocking;

	public byte GuardSide => Combat.IsValid() ? Combat.AuthoritativeMeleeBlockDirection : SwingDirs.Up;

	/// <summary>Horizontal distance to <paramref name="other"/> in metres (pawn space, 40 u / m).</summary>
	public float MetersTo( DuelSide other ) =>
		other is null || !Root.IsValid() || !other.Root.IsValid()
			? float.MaxValue
			: TerrainWorldUnits.EngineToMeters( (other.Root.WorldPosition - Root.WorldPosition).WithZ( 0f ).Length );

	/// <summary>The guard side this side's swing at <paramref name="defender"/> asks for (what the red marker shows).</summary>
	public byte IncomingSideFor( DuelSide defender, byte attackType )
	{
		if ( Combat.IsValid() && defender?.Combat is { } d && d.IsValid() && Combat.TryGetLatchedIncomingSide( d, out var latched ) )
			return latched;
		return defender?.Combat is { } dc && dc.IsValid() ? MeleeBlockResolution.ResolveIncomingSide( dc, Root, attackType ) : SwingDirs.Up;
	}
}
