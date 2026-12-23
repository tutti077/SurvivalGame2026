using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Chamber window (Mark 2026-11-25: "Its far too hard to land ... If the player hits attack in the mirrored direction of
/// the incoming attack during that blue window then it should block the incoming attack and automatically start attacking
/// with the chambered blow ... the chambered attack needs to arrive late enough to give some time to the new defender to
/// block"). The timed chamber needs the defender's release within ±<see cref="ChamberToleranceSeconds"/> of the contact,
/// which with equal one-handed windups is a press 0.005-0.155 s after the attacker's own click - before the red arrow can
/// be read. So a player pawn now also chambers with a <b>tapped</b> mirrored swing started in the last
/// <see cref="ChamberWindowHostSeconds"/> before the blade lands and still winding up then (MeleeBlockResolution.TryChamber):
/// the blow is stopped and the tapped swing becomes the chambered blow.
/// <para><b>Strike floor</b> (<see cref="HostHoldChamberedStrike"/>, the held chamber too): the chambered blow releases no
/// sooner than a riposte would after a block (<see cref="LightBlockReactionSeconds"/> + the class riposte windup), and late
/// enough that the chambered attacker - locked out for its class blocked recovery (a chambered heavy too) - still has
/// <see cref="ChamberCounterReactSeconds"/> to react once its guard could be up (<see cref="BlockActivationSeconds"/>).
/// One-handed: strikes 0.6 s after the contact, lands ~0.68 s, 0.33 s to react; a dagger countering a two-handed swing
/// waits for the floor instead of leaving 0.08 s.</para>
/// <para><b>Blue arrow</b> (<see cref="TryGetIncomingAttack"/>): the owner's incoming-attack marker knows when the swing
/// is due to release (the host sends it with the latched side - at the windup start, on a morph and when it turns heavy)
/// and reports <see cref="IncomingAttackCue.ChamberWindow"/> from <see cref="ChamberWindowOpenSeconds"/> to
/// <see cref="ChamberWindowCloseSeconds"/> before the blade lands. The crosshair paints it blue only with the
/// <b>Chamber training</b> setting on (<see cref="CombatControlSettings.ChamberTraining"/>); the host rule is the same for
/// everyone. A heavy held past its earliest strike has no known release: no blue.</para>
/// </summary>
public partial class PlayerCombat
{
	/// <summary>A blade reaches the body about this long after its release opens (scavs time their chamber with it too).
	/// The owner's marker reads the swing's own strike clip instead where it has one (<see cref="ContactLeadSecondsFor"/>).</summary>
	public const float ChamberContactLeadSeconds = 0.08f;

	/// <summary>The blue arrow comes on this long before the incoming blade lands …</summary>
	public const float ChamberWindowOpenSeconds = 0.35f;

	/// <summary>… and goes red again this long before it (the tap still has to reach the host).</summary>
	public const float ChamberWindowCloseSeconds = 0.1f;

	/// <summary>Host: a mirrored tap started at most this long before the blade landed chambers it (the blue window plus the trip).</summary>
	public const float ChamberWindowHostSeconds = 0.4f;

	/// <summary>The chambered attacker gets at least this long between its guard being able to stand and the chambered blow landing.</summary>
	public const float ChamberCounterReactSeconds = 0.3f;

	/// <summary>A scav's pawn (it chambers on its own timed rule, EntityCombat.TryChamber).</summary>
	internal bool IsEntityFighter
	{
		get
		{
			EntityWeaponProfileId();
			return _entityCombat.IsValid();
		}
	}

	/// <summary>
	/// Host: this pawn's swing in flight is a tapped windup started within <see cref="ChamberWindowHostSeconds"/> before
	/// <paramref name="contactAtSandbox"/> and still winding up then - the chamber window's swing (its attack type out).
	/// </summary>
	internal bool TryGetServerWindowChamberSwing( double contactAtSandbox, out byte attackType )
	{
		attackType = 0;
		if ( _serverMeleeAttack is not { } runtime || !runtime.IsTappedWindupStartedWithin( contactAtSandbox, ChamberWindowHostSeconds ) )
			return false;

		attackType = runtime.AttackType;
		return true;
	}

	/// <summary>combat_test: how long after its chamber the last chambered blow of this pawn was held (NaN: none yet).</summary>
	internal float LastChamberStrikeDelaySeconds { get; private set; } = float.NaN;

	/// <summary>The delay after a chamber before this pawn's chambered blow may release against <paramref name="attacker"/>.</summary>
	internal float ChamberStrikeDelaySeconds( PlayerCombat attacker )
	{
		var own = GetMeleeWeaponTimings();
		var foe = attacker.IsValid() ? attacker : this;
		var riposteSpeed = Math.Max( 0f, LightBlockReactionSeconds ) + own.RiposteWindupSeconds;
		var reactFloor = foe.GetMeleeWeaponTimings().RecoveryBlockedSeconds + Math.Max( 0f, foe.BlockActivationSeconds )
		                 + ChamberCounterReactSeconds - ChamberContactLeadSeconds;
		return Math.Max( riposteSpeed, reactFloor );
	}

	/// <summary>
	/// Host: this pawn's swing just chambered <paramref name="attacker"/>'s blow - it strikes no sooner than
	/// <see cref="ChamberStrikeDelaySeconds"/> from now; the owner's cocked pose waits the same.
	/// </summary>
	internal void HostHoldChamberedStrike( PlayerCombat attacker )
	{
		if ( _serverMeleeAttack is not { } runtime )
			return;

		var delay = ChamberStrikeDelaySeconds( attacker );
		var strikeAt = Time.NowDouble + delay;
		runtime.HoldStrikeUntil( strikeAt );
		LastChamberStrikeDelaySeconds = delay;
		// This machine's own strike clip waits too: the host sweep follows the rendered blade (MeleeBladeTip), so a clip
		// that struck on the old schedule swung through before the release opened and the blow never landed. A pawn
		// whose clip strikes on the host's cue (every other peer) has nothing scheduled - a no-op.
		Components.Get<PlayerAnimation>()?.RescheduleOwnerStrike( strikeAt );

		var seq = runtime.IntentSequence;
		if ( GameObject.Network is { Active: true, Owner: not null } )
			RpcOwnerChamberStrikeIn( seq, delay );
		else
			OwnerChamberStrikeIn( seq, delay );
	}

	[Rpc.Owner( NetFlags.Reliable )]
	void RpcOwnerChamberStrikeIn( ushort seq, float seconds ) => OwnerChamberStrikeIn( seq, seconds - OwnerOneWayLatencySeconds() );

	/// <summary>Owner: the host holds this swing's strike - the predicted strike and the cocked pose wait for it.</summary>
	void OwnerChamberStrikeIn( ushort seq, float seconds )
	{
		if ( !_ownerSwingTracking || _ownerSwingSeq != seq )
			return;

		if ( _ownerSwingHolding )
			OwnerLetGoOfSwing();

		var at = Time.NowDouble + Math.Max( 0f, seconds );
		if ( at <= _ownerStrikeAt )
			return;

		_ownerStrikeAt = at;
		Components.Get<PlayerAnimation>()?.RescheduleOwnerStrike( at );
	}

	/// <summary>Half this client's ping to the host (0 on the host), capped like the host's give-back.</summary>
	float OwnerOneWayLatencySeconds()
	{
		if ( !Networking.IsActive || Networking.IsHost || Connection.Local is not { } local )
			return 0f;

		return Math.Clamp( local.Ping * 0.0005f, 0f, Math.Max( 0f, OwnerLatencyCompensationMaxSeconds ) );
	}

	// ------------------------------------------------------------------ the arrow's cue

	/// <summary>When the threat the marker shows is due to land on this machine's clock (NaN: unknown).</summary>
	double _incomingIconContactAt = double.NaN;

	/// <summary>When that threat's swing is due to release - the end of its arrow (NaN: unknown).</summary>
	double _incomingIconReleaseAt = double.NaN;

	/// <summary>
	/// Owner HUD: <see cref="TryGetIncomingAttackSide"/> plus what the marker should say now - plain, or inside the chamber
	/// window and / or the parry press window (PlayerCombat.ParryWindow.cs). The two overlap, so the cue is a set of flags.
	/// </summary>
	public bool TryGetIncomingAttack( out byte side, out IncomingAttackCue cue )
	{
		cue = IncomingAttackCue.Plain;
		if ( !TryGetIncomingAttackSide( out side ) )
			return false;

		if ( !double.IsNaN( _incomingIconContactAt ) )
		{
			var toContact = _incomingIconContactAt - Time.NowDouble;
			if ( toContact <= ChamberWindowOpenSeconds && toContact >= ChamberWindowCloseSeconds )
				cue |= IncomingAttackCue.ChamberWindow;
			if ( IsInParryPressWindow( _incomingIconReleaseAt - Time.NowDouble ) )
				cue |= IncomingAttackCue.ParryWindow;
		}

		return true;
	}

	/// <summary>
	/// When <paramref name="attacker"/>'s swing of <paramref name="attackType"/> is due to release: the host reads the swing
	/// itself, a client the release time the host sent with the latched side. NaN when neither knows.
	/// </summary>
	double PredictedIncomingReleaseAt( GameObject attacker, byte attackType )
	{
		if ( !attacker.IsValid() )
			return double.NaN;

		if ( attacker.Components.Get<PlayerCombat>( FindMode.EverythingInSelfAndDescendants ) is { _serverMeleeAttack: { } runtime }
		     && runtime.TryGetLatchedSide( this, out _ ) )
			return runtime.PredictedReleaseSandbox;

		if ( _hostIncomingSides.TryGetValue( attacker.Id, out var sent ) && sent.Type == attackType
		     && Time.Now - sent.At < HostIncomingSideMaxAgeSeconds )
			return sent.ReleaseAt;

		return double.NaN;
	}

	/// <summary>When that swing is due to land here: its release plus the blade's travel (<see cref="ContactLeadSecondsFor"/>).</summary>
	double PredictedIncomingContactAt( GameObject attacker, byte attackType )
	{
		var release = PredictedIncomingReleaseAt( attacker, attackType );
		return double.IsNaN( release ) ? double.NaN : release + ContactLeadSecondsFor( attacker, attackType );
	}

	/// <summary>
	/// How long after its release <paramref name="attacker"/>'s swing reaches a body in front of it. A player's strike
	/// clip says when its blade comes round (the forehand takes ~0.15 s of its 0.2 s release since the 2026-12-19 clips,
	/// the marker's fixed 0.08 s painted the chamber window 0.07 s early); a feral or a path without a table keeps
	/// <see cref="ChamberContactLeadSeconds"/>. The scan is cached per weapon (<see cref="GetMeleeLanding(byte, bool)"/>).
	/// </summary>
	internal static float ContactLeadSecondsFor( GameObject attacker, byte attackType )
	{
		if ( !attacker.IsValid() || attacker.Components.Get<PlayerCombat>( FindMode.EverythingInSelfAndDescendants ) is not { } pc )
			return ChamberContactLeadSeconds;

		var front = pc.GetMeleeLanding( attackType ).FrontProgress01;
		if ( front < 0f )
			return ChamberContactLeadSeconds;

		var heavy = pc.MeleePathIsHeavy;
		var scale = pc._serverMeleeAttack is { } swing ? swing.WindupScale : 1f;
		var release = heavy ? Math.Max( 0.04f, pc.GetMeleeWeaponTimings().HeavyActiveSeconds ) : MeleeAttackPath.GetActiveDurationSeconds( pc );
		return PlayerStrikeBlade.TryReleaseSecondsAt( pc, attackType, front, release, out var seconds )
			? seconds * scale
			: ChamberContactLeadSeconds;
	}

	/// <summary>combat_test: when this pawn's marker expects <paramref name="attacker"/>'s swing to land (NaN: unknown).</summary>
	internal double TestPredictedIncomingContactAt( GameObject attacker, byte attackType ) => PredictedIncomingContactAt( attacker, attackType );

	/// <summary>combat_test: when this pawn's marker expects <paramref name="attacker"/>'s swing to release - the arrow's end (NaN: unknown).</summary>
	internal double TestPredictedIncomingReleaseAt( GameObject attacker, byte attackType ) => PredictedIncomingReleaseAt( attacker, attackType );
}

/// <summary>What the incoming-attack marker says besides its side (each training mode paints its own window; the windows
/// overlap, so test the bit).</summary>
[Flags]
public enum IncomingAttackCue : byte
{
	Plain = 0,
	/// <summary>A mirrored tap now chambers the blow (blue with Chamber training on).</summary>
	ChamberWindow = 1,
	/// <summary>A guard press now parries the blow (yellow with Parry training on, PlayerCombat.ParryWindow.cs).</summary>
	ParryWindow = 2,
}
