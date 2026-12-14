using Sandbox;

namespace Survival;

/// <summary>
/// Riposte (Mark 2026-11-25: "if the player attacks within a certain timeframe after blocking an attack then that attack
/// should be slightly sped up ... so players can punish those who are slamming attacks at them"). Blocking a light locks
/// the blocker's attacks for <see cref="LightBlockReactionSeconds"/>, then opens <see cref="RiposteWindowSeconds"/>: the
/// first light swing started in it is a riposte - it winds up in the class <c>riposteWindupSeconds</c> and recovers in
/// <c>riposteRecoverySeconds</c> (both in <c>melee_weapon_classes.json</c> / <c>combat_timings.csv</c>; one-handed 0.5 / 0.4
/// against 0.6 / 0.5). A chained swing never is one; a riposte held into a heavy is a plain heavy (heavy timings, no flag).
/// Blocking a heavy stuns the blocker instead (no riposte). A parry opens the same window as a counter window: its
/// first click is a heavy from the start, not a riposte (PlayerCombat.ParryWindow.cs). The host decides (<see cref="HostSubmitPlayerSwing"/>), the
/// owner predicts the same window from <c>RpcOwnerDefenseWindows</c>, peers replay the host's windup.
/// Effects read the outcome: <see cref="IsRiposteSwing"/> on every machine, <see cref="MeleeHitResult.WasRiposte"/> on the host.
/// </summary>
public partial class PlayerCombat
{
	[Property, Group( "Combat — Exchange" ), Title( "Riposte window (s)" ), Description( "After blocking a light (and its block reaction), the first light swing started in this window is a riposte: class riposte windup and recovery." ), Range( 0f, 2f ), Step( 0.05f )]
	public float RiposteWindowSeconds { get; set; } = 0.5f;

	/// <summary>Host-synced: the swing in flight on this pawn is a riposte (for effects on every peer).</summary>
	[Sync( SyncFlags.FromHost )]
	public bool RiposteSwingShown { get; private set; }

	/// <summary>Blocked a light: the first swing started before this is a riposte.</summary>
	double _riposteWindowUntilSandbox;

	/// <summary>Owner: the predicted swing was fired inside the riposte window.</summary>
	bool _ownerSwingRiposte;

	/// <summary>The riposte window is open on this machine's clock (host: the authority; owner: its prediction).</summary>
	internal bool RiposteWindowOpen => Time.NowDouble < _riposteWindowUntilSandbox;

	/// <summary>Host: blocked a light a moment ago - the next light swing is a riposte.</summary>
	internal bool HostRiposteWindowOpen => RiposteWindowOpen;

	bool OwnerSwingIsRiposte => _ownerSwingRiposte && !_ownerSwingHeavy;

	/// <summary>
	/// The swing in flight on this pawn is a riposte. The host reads its own runtime; every other machine reads the
	/// host-synced <see cref="RiposteSwingShown"/>. An effect fired from a host RPC should carry the host's value
	/// (<see cref="MeleeHitResult.WasRiposte"/>) rather than read this after the swing ended.
	/// </summary>
	public bool IsRiposteSwing =>
		IsServerSideForMeleeAuthority() ? _serverMeleeAttack is { IsRiposte: true } : RiposteSwingShown;

	/// <summary>Host, every tick: publish whether the swing in flight is a riposte (<see cref="RiposteSwingShown"/>).</summary>
	void HostPublishRiposteSwing()
	{
		var riposte = _serverMeleeAttack is { IsRiposte: true };
		if ( RiposteSwingShown != riposte )
			RiposteSwingShown = riposte;
	}

	/// <summary>combat_test: the host swing in flight is a riposte.</summary>
	internal bool TestSwingIsRiposte => _serverMeleeAttack is { IsRiposte: true };

	/// <summary>combat_test: the recovery the host swing in flight got (NaN before its release ended).</summary>
	internal float TestSwingRecoverySeconds => _serverMeleeAttack?.RecoverySecondsScheduled ?? float.NaN;
}
