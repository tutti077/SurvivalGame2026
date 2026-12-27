using System;
using Sandbox;

namespace Survival;

/// <summary>
/// A feral's tell (Mark 2026-12-27, the combat feel pass: a playtesting friend found the fights hard to read; "ferals pause and
/// pose before they swing, so your friend can see the attack coming and answer it" - "Yeah can you add all of these?").
/// A feral's opener is a charge it holds while it runs in and lets go once the target is in reach (<c>TickChargeRelease</c>);
/// with the tell on, that moment does not let go at once: the feral plants its feet (the brain stops it,
/// <see cref="IsHoldingTell"/>), stays cocked, its blade glints amber on every peer, and the charge goes
/// <see cref="FeralTellSeconds"/> later. Host gameplay: the swing really strikes that much later, so a player who reads it can
/// guard or step out. A light charge never turns into a heavy because of the wait: the tell is cut short to end
/// <see cref="TellHeavyMarginSeconds"/> before the heavy windup, and a tell left shorter than <see cref="TellMinSeconds"/>
/// (a charge already held long while it ran in) is skipped. The extra hold adds a little charged-light damage, as any hold does.
/// Switch: <c>combat_tell</c> (host).
/// </summary>
public sealed partial class EntityCombat
{
	/// <summary>How long a feral plants and glints before it lets a charged swing go.</summary>
	const float FeralTellSeconds = 0.25f;

	/// <summary>A light charge's tell ends at least this long before its heavy windup (it stays a light).</summary>
	const float TellHeavyMarginSeconds = 0.04f;

	/// <summary>A tell shorter than this is not worth it: the charge goes at once.</summary>
	const float TellMinSeconds = 0.08f;

	/// <summary>Host: the planted tell ends then (NaN: none), for the swing <see cref="_tellSeq"/>.</summary>
	double _tellUntil = double.NaN;
	ushort _tellSeq;

	/// <summary>Host: planted in its tell right now (the brain keeps its feet still).</summary>
	public bool IsHoldingTell =>
		!double.IsNaN( _tellUntil ) && Time.NowDouble < _tellUntil && _chargePlanned && !_releaseSent
		&& Combat is not null && Combat.TryGetHostSwing( out var own ) && own.Sequence == _tellSeq
		&& own.Phase == MeleeSwingPhase.Windup;

	/// <summary>Host, the charge is due: plant for the tell first (with the tell on), else let it go now.</summary>
	void LetGoAfterTell( double now, double elapsed, in HostSwingView own, string why )
	{
		if ( !GameHacks.CombatFeelOn( CombatFeelPart.FeralTell ) || Combat is null )
		{
			LetGoOfCharge( own.Sequence, elapsed, why );
			return;
		}

		var tell = (double)FeralTellSeconds;
		if ( !_heavyPlanned )
		{
			// The light turns heavy at the heavy windup (the stagger and the side scale it as on the host).
			var t = Combat.GetMeleeWeaponTimings();
			var heavyAt = own.StartedAt + t.HeavyWindupSeconds * Combat.SwingWindupScale * Combat.SwingDirectionScale;
			tell = Math.Min( tell, heavyAt - TellHeavyMarginSeconds - now );
		}

		if ( tell < TellMinSeconds )
		{
			LetGoOfCharge( own.Sequence, elapsed, why + ", no room for a tell" );
			return;
		}

		_tellSeq = own.Sequence;
		_tellUntil = now + tell;
		Combat.ServerBroadcastFeralTell( (float)tell );
		Duel( $"tell {tell:0.00}s before the charge ({why})" );
	}

	/// <summary>Host, every tick of a charge winding up: true while its tell runs (the charge goes the tick it ends).</summary>
	bool TickFeralTell( double now, double elapsed, in HostSwingView own )
	{
		if ( double.IsNaN( _tellUntil ) )
			return false;

		if ( own.Sequence != _tellSeq )
		{
			_tellUntil = double.NaN;
			return false;
		}

		if ( now < _tellUntil )
			return true;

		_tellUntil = double.NaN;
		LetGoOfCharge( own.Sequence, elapsed, "after its tell" );
		return true;
	}
}
