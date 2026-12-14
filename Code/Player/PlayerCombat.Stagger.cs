using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Stagger: the slow spell after a hit (Mark 2026-12-02: "Stun Is what its called when you get hit, youre stunned for a
/// split second(doing the fall animation), and then your player is staggered which means their actions are slower until you
/// lose your stagger. Stagger should effect run speed, windup times(sword movement speed during active damage phase as
/// well)"). The stun is the hit reaction's lock (<see cref="HostTryStun"/>, PlayerAnimation.HitReaction.cs); this file is
/// what follows it. Earlier rules this keeps: "if you take a hit you're staggered and your next attack will be slower so
/// you always need to block after taking a hit ... A charged heavy attack will stagger you even if you block it".
/// <list type="bullet">
/// <item><b>Staggered by</b> — a landed melee hit (light or heavy, hard-stun protection or not) and a blocked heavy.</item>
/// <item><b>While staggered</b> — every swing it starts runs <see cref="StaggeredWindupScale"/> slower: the light, chained
/// and special windups, the heavy windup of that swing, and its release (the active damage phase - the host's sweep and
/// the strike clip on every machine, <see cref="SwingTempoShown"/>). The pawn also runs slower
/// (<see cref="PlayerMovement.FootworkStaggeredScale"/>). Recovery, damage and stamina are unchanged.</item>
/// <item><b>Cleared by</b> — stopping a blade: a blocked light (arrows too), a timed parry (a parried heavy included) or a
/// chamber; and landing a melee hit on a pawn or scav (Mark 2026-12-02: "if i land a hit while i have slow windup i should
/// be rewarded for it"), or having its own swing blocked or parried ("A blocked or parried swing should remove your 2s
/// stagger as well") - any swing that reaches the other pawn. Otherwise it wears off by itself
/// <see cref="StaggeredForgetSeconds"/> after the last hit (a special can give its own length: the Downward Strike's 2 s).</item>
/// </list>
/// Players and scavs alike (one <see cref="PlayerCombat"/> each). The host decides and scales the swing once, where it
/// starts (<see cref="ServerStartMeleeAttackAction"/>); the owner predicts the same windup, release and run speed from the
/// same window (<see cref="RpcOwnerStagger"/>, sent before the block's defence windows); peers replay the host's swing.
/// </summary>
public partial class PlayerCombat
{
	// Mark 2026-12-02: "Make the stagger ware off after 2s. Make it 1.2x windup time".
	const float StaggeredWindupScaleDefault = 1.2f;
	const float StaggeredForgetSecondsDefault = 2f;

	[Property, Group( "Combat — Exchange" ), Title( "Staggered: swing tempo (x)" ), Description( "After taking a hit (or blocking a heavy) every swing winds up and releases this much slower until the pawn stops a blade (a blocked light, a parry or a chamber) or its own swing connects: lands, is blocked or is parried." ), Range( 1f, 3f ), Step( 0.05f )]
	public float StaggeredWindupScale { get; set; } = StaggeredWindupScaleDefault;

	[Property, Group( "Combat — Exchange" ), Title( "Staggered: forgets after (s)" ), Description( "With no block, the stagger wears off by itself this long after the last hit taken." ), Range( 1f, 30f ), Step( 0.5f )]
	public float StaggeredForgetSeconds { get; set; } = StaggeredForgetSecondsDefault;

	/// <summary>Staggered until then on this machine's clock (host: the authority; owner: its prediction).</summary>
	double _staggeredUntilSandbox;

	/// <summary>This pawn took a hit (or blocked a heavy) and has not stopped a blade since: its swings and its legs are slower.</summary>
	public bool IsStaggered => Time.NowDouble < _staggeredUntilSandbox;

	/// <summary>Windup scale of a swing started now: <see cref="StaggeredWindupScale"/> while staggered, else 1.</summary>
	public float AttackWindupScale
	{
		get
		{
			if ( !IsStaggered )
				return 1f;
			// A prefab saved before the property existed can load it as 0: the default then.
			return StaggeredWindupScale >= 1f ? StaggeredWindupScale : StaggeredWindupScaleDefault;
		}
	}

	/// <summary>Owner: the windup scale its predicted swing started with (the heavy turn and the morph floor follow it).</summary>
	float _ownerSwingWindupScale = 1f;

	/// <summary>Owner: the heavy windup of the predicted swing.</summary>
	float OwnerHeavyWindupSeconds => GetMeleeWeaponTimings().HeavyWindupSeconds * Math.Max( 1f, _ownerSwingWindupScale ) * _ownerSwingDirectionScale;

	/// <summary>Host: a hit landed on this pawn, or it blocked a heavy - its swings and its legs are slower from now, for
	/// <paramref name="seconds"/> (or <see cref="StaggeredForgetSeconds"/>) unless it stops a blade first. Never shortens a
	/// longer stagger already running.</summary>
	internal void HostStagger( string why, float seconds = -1f )
	{
		if ( !IsServerSideForMeleeAuthority() )
			return;

		if ( seconds <= 1e-3f )
			seconds = StaggeredForgetSeconds > 1e-3f ? StaggeredForgetSeconds : StaggeredForgetSecondsDefault;
		var remaining = (float)(_staggeredUntilSandbox - Time.NowDouble);
		if ( remaining >= seconds )
			return;
		HostSetStagger( seconds );
		LogMeleePhasePulse( "Staggered", $"{GameObject.Name}: {why} (x{AttackWindupScale:0.##} swing tempo, {seconds:0.#} s or the next block)" );
	}

	/// <summary>Host: this pawn stopped a blade (blocked light, parry, chamber) or landed a hit - its swings are the class speed again.</summary>
	internal void HostClearStagger( string why )
	{
		if ( !IsServerSideForMeleeAuthority() || !IsStaggered )
			return;

		HostSetStagger( 0f );
		LogMeleePhasePulse( "Stagger cleared", $"{GameObject.Name}: {why}" );
	}

	void HostSetStagger( float seconds )
	{
		ApplyStaggerLocal( seconds );
		if ( GameObject.Network is { Active: true } && Networking.IsHost && !IsLocalCombatDriver() )
			RpcOwnerStagger( seconds );
	}

	void ApplyStaggerLocal( float seconds ) =>
		_staggeredUntilSandbox = seconds > 1e-4f ? Time.NowDouble + seconds : 0;

	/// <summary>Host → owner: the stagger window, so the owner predicts the tempo the host will give its next swing and slows its legs.</summary>
	[Rpc.Owner]
	void RpcOwnerStagger( float seconds )
	{
		if ( Networking.IsHost )
			return;
		ApplyStaggerLocal( seconds );
	}

	/// <summary>Host: the tempo scale the swing in flight started with (1 when none).</summary>
	internal float SwingWindupScale => _serverMeleeAttack?.WindupScale ?? 1f;

	/// <summary>Host → everyone: the tempo of the swing in flight, so peers play its strike clip at the same slower pace.</summary>
	[Sync( SyncFlags.FromHost )]
	public float SwingTempoShown { get; private set; } = 1f;

	/// <summary>Host, every tick: publish <see cref="SwingTempoShown"/> (a change only when a swing starts or ends).</summary>
	void HostPublishSwingTempo()
	{
		var tempo = _serverMeleeAttack is { } attack ? attack.WindupScale : 1f;
		if ( Math.Abs( SwingTempoShown - tempo ) > 1e-3f )
			SwingTempoShown = tempo;
	}

	/// <summary>
	/// This machine's tempo for the swing on screen (1 = class pace): the host's own swing runtime, else the owner's
	/// prediction, else what the host published.
	/// </summary>
	public float ShownSwingTempo
	{
		get
		{
			if ( _serverMeleeAttack is { } attack )
				return attack.WindupScale;
			if ( IsLocalCombatDriver() )
				return Math.Max( 1f, _ownerSwingWindupScale );
			return Math.Max( 1f, SwingTempoShown );
		}
	}
}
