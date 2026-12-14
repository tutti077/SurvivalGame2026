using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Timed parry (Mark 2026-11-25, parry training: "make the attack arrow perfectly yellow for the split second that if the
/// player clicks block in that time then it'll be a parry"). A parry is a perfectly timed <b>block</b> (AGENTS: a chamber
/// is two attacks meeting): a guard pressed in the last <see cref="ParryWindowSeconds"/> of the incoming arrow - the
/// arrow shows the attacker's windup and ends when the swing releases, <see cref="ChamberContactLeadSeconds"/> before the
/// blade lands. Mark 2026-11-28: "parry window is far too large, i pretty much only hit parries ... make it the very end
/// of the red arrow? if i even click while its yellow then it should be parried" - it was any press up to rise + 0.15 s =
/// 0.30 s before the contact, with the yellow on the first half of that. Mark 2026-12-01: 0.1 s still made about half the
/// blocks parries - "make the parry window the last .02s". A parry press covers its side at once, without
/// the <see cref="BlockActivationSeconds"/> rise (<see cref="MeleeBlockResolution"/>). A guard raised earlier is a plain
/// block; one pressed after the arrow has gone is late (it stops only a blade that runs into it on its way up). Player
/// pawns only: a scav's guard never parries. Heavies parry too.
/// <para><b>What it does</b> (<see cref="ServerApplyBlockOutcome"/>): no stamina, no chip damage; the attacker is stunned
/// for its class <c>heavyBlockStunSeconds</c> (the stun a blocked heavy gives its blocker - no attack, no guard);
/// the parrier's counter window opens at once with no block reaction lock (a parried heavy does not stun it); the
/// parry ting plays (<c>melee_parry.sound</c>), the sparks go yellow and the Parry Recharge augment pays out.</para>
/// <para><b>Counter</b> (Mark 2026-12-01: "the first attack after a parry should be a heavy attack with no heavy windup
/// requirement. as fast as a light with the damage of a heavy"): the first unchained click inside
/// <see cref="RiposteWindowSeconds"/> of the parry is a heavy from the start - nothing to hold. It winds up in the class
/// <c>riposteWindupSeconds</c> (the light a block is answered with), costs the light's stamina and is a heavy in every other
/// way: heavy release, damage, recovery, hit stun, and blocked it stuns its blocker. Never held, so no charge, morph
/// or feint. It is shown as a heavy: the draw goes fully back over the windup (<see cref="IsCounterSwing"/>) and the
/// heavy-ready glint plays as it starts. The host decides (<see cref="HostTryStartPlayerSwing"/>), the owner predicts it from the same window
/// (<c>RpcOwnerDefenseWindows</c>), peers replay it from <see cref="AttackReleaseIntent.IsCounter"/>.</para>
/// <para><b>Yellow arrow</b> (<see cref="TryGetIncomingAttack"/>, <see cref="IncomingAttackCue.ParryWindow"/>): the same
/// window - the last <see cref="ParryWindowSeconds"/> before the predicted release, so every press while it is yellow
/// parries. The crosshair paints it yellow only with <b>Parry training</b> on
/// (<see cref="CombatControlSettings.ParryTraining"/>); the host rule is the same for everyone. A client sees the swing
/// one trip late and the host credits its press a full round trip (HostAcceptBlockState), so its window sits one trip
/// later on the shared clock - the end of the arrow it sees.</para>
/// </summary>
public partial class PlayerCombat
{
	/// <summary>A guard pressed at most this long before the incoming swing releases (the arrow's end) parries it.</summary>
	public const float ParryWindowSeconds = 0.02f;

	/// <summary>The riposte window now open came from a parry: the first click in it is a counter (see the class summary).</summary>
	bool _riposteWindowIsCounter;

	/// <summary>A click now is a counter on this machine's clock (host: the authority; owner: its prediction).</summary>
	internal bool CounterWindowOpen => _riposteWindowIsCounter && RiposteWindowOpen;

	/// <summary>Owner: the predicted swing is a counter.</summary>
	bool _ownerSwingCounter;

	/// <summary>Host-synced: the swing in flight on this pawn is a counter (for the full draw on every peer).</summary>
	[Sync( SyncFlags.FromHost )]
	public bool CounterSwingShown { get; private set; }

	/// <summary>
	/// The swing in flight on this pawn is a counter, as this machine knows it: the host's runtime, a peer's replay, the
	/// owner's own prediction, else the host-synced flag. <see cref="PlayerAnimation"/> draws it as a heavy: fully cocked
	/// over its own windup (a tapped light fires from most of the way back).
	/// </summary>
	public bool IsCounterSwing
	{
		get
		{
			if ( _serverMeleeAttack is { } runtime )
				return runtime.IsCounter;
			if ( _clientSwingTracePlayback is { } replay )
				return replay.IsCounter;
			if ( _ownerSwingTracking && IsLocalCombatDriver() )
				return _ownerSwingCounter;
			return CounterSwingShown;
		}
	}

	/// <summary>Host, every tick: publish whether the swing in flight is a counter (<see cref="CounterSwingShown"/>).</summary>
	void HostPublishCounterSwing()
	{
		var counter = _serverMeleeAttack is { IsCounter: true };
		if ( CounterSwingShown != counter )
			CounterSwingShown = counter;
	}

	/// <summary>combat_test: the host swing in flight is a counter.</summary>
	internal bool TestSwingIsCounter => _serverMeleeAttack is { IsCounter: true };

	/// <summary>combat_test: open the counter window as a parry does.</summary>
	internal void TestOpenCounterWindow() => HostApplyDefenseWindows( 0f, RiposteWindowSeconds, 0f, counter: true );

	/// <summary>Host time this pawn's swing released (NaN: none, or still winding up).</summary>
	internal double HostSwingReleasedAtSandbox => _serverMeleeAttack is { } swing ? swing.ReleasedAtSandbox : double.NaN;

	/// <summary>
	/// The host's swing on this machine is releasing - or is a tapped light whose windup has just run out, which the swing's
	/// tick opens this very frame: the time its release clock reads zero. What the player model starts its strike clip on
	/// (PlayerAnimation.OwnModel.cs), so the first frame of a release is already drawn as the strike.
	/// </summary>
	internal bool TryGetHostReleaseClock( byte attackType, out double zeroAtSandbox )
	{
		zeroAtSandbox = double.NaN;
		if ( _serverMeleeAttack is not { } swing || swing.AttackType != attackType || swing.ReleaseEnded )
			return false;
		zeroAtSandbox = swing.ReleaseClockZeroSandbox;
		if ( !double.IsNaN( zeroAtSandbox ) )
			return true;
		// (a swing still held at the end of its windup does not strike: it charges, and its tick says so this frame - shown
		// as a strike for that one frame, the light's clip then faded out over the held wind-up: "the spear is like
		// animating twice", Mark 2026-12-04)
		if ( swing.StrikesWhenWindupEnds && swing.ReleaseStartSandbox is { } due && Time.NowDouble >= due )
		{
			zeroAtSandbox = due;
			return true;
		}

		return false;
	}

	/// <summary>
	/// Host: this player pawn's guard is a parry press for a blow whose arrow ended at <paramref name="arrowEndAtSandbox"/>
	/// (the attacker's release) - pressed within <see cref="ParryWindowSeconds"/> before it (a client's press already
	/// carries the guard's round-trip credit).
	/// </summary>
	internal bool HostIsParryPress( double arrowEndAtSandbox )
	{
		if ( IsEntityFighter || !IsAuthoritativeMeleeBlocking )
			return false;

		var age = arrowEndAtSandbox - _serverBlockStartedAtSandbox;
		return age >= -1e-4 && age <= ParryWindowSeconds + 1e-4;
	}

	/// <summary>combat_test: the last block this pawn made was a parry.</summary>
	internal bool LastBlockWasParry { get; private set; }

	/// <summary>
	/// Host: this pawn parried <paramref name="attacker"/>'s blow - stun the attacker (no attack, no guard, for its class
	/// heavy-block stun), open this pawn's counter window now and pay the Parry Recharge augment.
	/// </summary>
	void HostOnParried( PlayerCombat attacker )
	{
		if ( attacker.IsValid() && attacker != this )
		{
			var stun = attacker.GetMeleeWeaponTimings().HeavyBlockStunSeconds;
			// The swing's own blocked recovery (same pose, shorter) no longer cuts this short, whichever comes first.
			attacker.ServerBeginCombatRecovery( stun, CombatRecoveryAnim.Rpg2hAttackMoving );
		}

		HostClearStagger( "parried" );
		HostApplyDefenseWindows( 0f, RiposteWindowSeconds, 0f, counter: true );
		HostPayParryRechargeAugment();
		LogMeleePhasePulse( "Parry", $"{GameObject.Name} parried {(attacker.IsValid() ? attacker.GameObject.Name : "?")}" );
	}

	// ------------------------------------------------------------------ the arrow's cue

	/// <summary>The incoming blow's arrow is in its parry press window on this machine (see the class summary).</summary>
	bool IsInParryPressWindow( double toHostContactSeconds )
	{
		// A client's press counts a round trip early on the host and it sees the swing a trip late: one trip later here.
		var toArrowEnd = toHostContactSeconds - ChamberContactLeadSeconds + OwnerOneWayLatencySeconds();
		return toArrowEnd <= ParryWindowSeconds && toArrowEnd >= 0.0;
	}
}
