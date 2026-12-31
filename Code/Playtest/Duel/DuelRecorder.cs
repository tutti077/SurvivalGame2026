#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>One defender's read of one incoming swing (or of a heavy morph's side change), filled in as it happens.</summary>
sealed class DuelRead
{
	public int Round;
	public int Defender;
	public ushort AttackerSeq;
	public string Human;
	/// <summary>When the red marker came up (the windup start, or the morph).</summary>
	public double AppearedAt;
	/// <summary>When the person had read it (AppearedAt + the sampled reaction); NaN for a lapse.</summary>
	public double SeenAt = double.NaN;
	public float ReactionSeconds = float.NaN;
	public string Decision = "pending";
	public byte CorrectSide;
	public byte GuardSide = byte.MaxValue;
	public double PressAt = double.NaN;
	public bool PressedWhileLocked;
	public bool DefenderLockedAtTell;
	public double GuardUpAt = double.NaN;
	public float SlackAtDecision = float.NaN;
	public bool Morph;
	public bool Anticipated;
}

/// <summary>One swing from its windup start to its end, with how it ended and what the defender did about it.</summary>
sealed class DuelSwing
{
	public int Round;
	public int Attacker;
	public int Defender;
	public string AttackerLabel;
	public string DefenderLabel;
	public string DefenderHuman;
	public bool AttackerIsFeral;
	public ushort Seq;
	public double StartAt;
	public byte AttackType;
	public int ComboStep;
	public bool Riposte;
	public bool Heavy;
	public int Morphs;
	public double LastMorphAt = double.NaN;
	public bool Feinted;
	public float WindupScheduled;
	public double ReleaseAt = double.NaN;
	public double ContactAt = double.NaN;
	public string Outcome;
	public float Damage;
	public string GuardMissReason;
	public bool AttackerStaggered;
	public bool DefenderStunnedAtStart;
	public double DefenderFreeAt = double.NaN;
	public float DefenderRiseSeconds = 0.15f;
	public float ContactLeadGuess;
	public string Plan;
	public float DistanceMetersAtStart;
	public float AttackerStaminaAtStart = float.NaN;
	public bool DefenderGuardUpAtContact;
	public byte DefenderGuardSideAtContact = byte.MaxValue;
	public byte CorrectSide;
	public DuelRead Read;
	public string Kind;

	public double TellAt => !double.IsNaN( LastMorphAt ) ? LastMorphAt : StartAt;

	/// <summary>Contact as it happened, else as the release + the strike clip's contact said it would be.</summary>
	public double ContactOrPredicted => !double.IsNaN( ContactAt ) ? ContactAt
		: !double.IsNaN( ReleaseAt ) ? ReleaseAt + ContactLeadGuess : double.NaN;

	/// <summary>The time a person had from the tell (or from the end of their own lock) to the last press that still stood in time.</summary>
	public double AvailableSeconds
	{
		get
		{
			var contact = ContactOrPredicted;
			if ( double.IsNaN( contact ) )
				return double.NaN;
			var from = Math.Max( TellAt, double.IsNaN( DefenderFreeAt ) ? TellAt : DefenderFreeAt );
			return contact - DefenderRiseSeconds - from;
		}
	}

	/// <summary>The guard cannot be up before contact even with an instant reaction (stunned or locked too long).</summary>
	public bool TrueCombo
	{
		get
		{
			var contact = ContactOrPredicted;
			return !double.IsNaN( contact ) && !double.IsNaN( DefenderFreeAt ) && DefenderFreeAt + DefenderRiseSeconds > contact;
		}
	}
}

sealed class DuelRoundResult
{
	public int Round;
	public string Matchup;
	public string LabelA;
	public string LabelB;
	public int Winner;
	public string Reason;
	public double Seconds;
	public float HealthA;
	public float HealthB;
	public float DealtA;
	public float DealtB;
	public int SwingsA;
	public int SwingsB;
}

/// <summary>
/// Everything a duel run saw, written as it happens to
/// <c>FileSystem.Data/2Tgames/playtest/duel/duel_&lt;stamp&gt;_v&lt;build&gt;.jsonl</c> (one JSON object per line: press, read,
/// swing, hit, block, guard_miss, round) and summed into the markdown report by <see cref="DuelReport"/>. It watches the
/// fighters' host swings every frame (<see cref="PlayerCombat.TryGetHostSwing"/>) and hears hits and blocks through
/// <see cref="DuelTap"/>.
/// </summary>
sealed class DuelRecorder
{
	public const string Folder = PlaytestLog.Folder + "/duel";

	public string Stamp { get; } = DateTime.Now.ToString( "yyyyMMdd_HHmmss" );
	public string Mode { get; set; } = "bots";
	public string Rules { get; set; } = "";
	public List<DuelSwing> Swings { get; } = new();
	public List<DuelRead> Reads { get; } = new();
	public List<DuelRoundResult> Rounds { get; } = new();
	public List<string> Notes { get; } = new();
	public Dictionary<string, int> PressRejects { get; } = new();

	public string JsonlPath => $"{Folder}/duel_{Stamp}_v{(global::Game.GameBuildLabel.Display)}.jsonl";
	public string ReportPath => $"{Folder}/duel_{Stamp}_v{(global::Game.GameBuildLabel.Display)}.md";

	readonly StringBuilder _pending = new();
	readonly DuelSide[] _sides = new DuelSide[2];
	readonly DuelSwing[] _current = new DuelSwing[2];
	readonly double[] _lastDamagedAt = { double.NegativeInfinity, double.NegativeInfinity };
	readonly float[] _dealt = new float[2];
	readonly int[] _swings = new int[2];
	int _round;
	double _roundStartedAt;

	public int Round => _round;

	public void BeginRound( int round, DuelSide a, DuelSide b, double now )
	{
		_round = round;
		_sides[0] = a;
		_sides[1] = b;
		_current[0] = _current[1] = null;
		_lastDamagedAt[0] = _lastDamagedAt[1] = double.NegativeInfinity;
		_dealt[0] = _dealt[1] = 0f;
		_swings[0] = _swings[1] = 0;
		_roundStartedAt = now;
		Emit( "round_start", now, ("a", a.Label), ("b", b.Label), ("distanceM", F( a.MetersTo( b ) )) );
	}

	DuelSide Other( int index ) => _sides[1 - index];

	int IndexOfRoot( GameObject root )
	{
		if ( root is null )
			return -1;
		for ( var i = 0; i < 2; i++ )
		{
			if ( _sides[i] is { } s && s.Root == root )
				return i;
		}

		return -1;
	}

	int IndexOfSource( Component source ) =>
		source is not null && source.GameObject.IsValid() ? IndexOfRoot( source.GameObject.Root ) : -1;

	// ── per frame ─────────────────────────────────────────────────────────────────────

	/// <summary>Host, every frame of a round: open, update and close each fighter's swing record.</summary>
	public void Poll( double now )
	{
		for ( var i = 0; i < 2; i++ )
		{
			var side = _sides[i];
			if ( side is null || !side.IsValid )
				continue;

			var cur = _current[i];
			if ( side.Combat.TryGetHostSwing( out var v ) )
			{
				if ( cur is null || cur.Seq != v.Sequence )
				{
					if ( cur is not null )
						Close( cur, now );
					cur = _current[i] = Open( i, in v, now );
				}

				cur.Heavy |= v.IsHeavy;
				if ( !double.IsNaN( v.ReleaseStartAt ) )
					cur.ReleaseAt = v.ReleaseStartAt;
				if ( Other( i ) is { } def && def.IsValid )
				{
					var latched = side.IncomingSideFor( def, v.AttackType );
					if ( latched != cur.CorrectSide && v.Phase == MeleeSwingPhase.Windup && now > cur.StartAt + 0.02 )
					{
						cur.CorrectSide = latched;
						cur.Morphs++;
						cur.LastMorphAt = now;
						cur.DefenderFreeAt = def.IsLocked ? double.NaN : now;
					}

					if ( double.IsNaN( cur.DefenderFreeAt ) && !def.IsLocked )
						cur.DefenderFreeAt = now;
				}
			}
			else if ( cur is not null )
			{
				Close( cur, now );
				_current[i] = null;
			}
		}
	}

	DuelSwing Open( int i, in HostSwingView v, double now )
	{
		var a = _sides[i];
		var d = Other( i );
		var s = new DuelSwing
		{
			Round = _round,
			Attacker = i,
			Defender = 1 - i,
			AttackerLabel = a.Label,
			DefenderLabel = d?.Label,
			DefenderHuman = d?.Human ?? "feral",
			AttackerIsFeral = a.IsFeral,
			Seq = v.Sequence,
			StartAt = now,
			AttackType = v.AttackType,
			ComboStep = v.ComboStep,
			Riposte = v.IsRiposte,
			Heavy = v.IsHeavy,
			WindupScheduled = v.WindupSeconds,
			ReleaseAt = v.ReleaseStartAt,
			AttackerStaggered = a.Combat.IsStaggered,
			DefenderStunnedAtStart = d is not null && d.Combat.IsValid() && d.Combat.IsHitReactionActive,
			DefenderFreeAt = d is not null && d.IsLocked ? double.NaN : now,
			DefenderRiseSeconds = d?.Combat is { } dc && dc.IsValid() ? dc.BlockActivationSeconds : 0.15f,
			ContactLeadGuess = PlayerCombat.ContactLeadSecondsFor( a.Root, v.AttackType ),
			Plan = a.Bot is { } bot ? bot.PlanFor( v.Sequence ) : "feral",
			DistanceMetersAtStart = d is null ? float.NaN : a.MetersTo( d ),
			AttackerStaminaAtStart = a.PlayerVitals?.CurrentStamina ?? a.EntityVitals?.CurrentStamina ?? float.NaN,
			CorrectSide = d is not null ? a.IncomingSideFor( d, v.AttackType ) : SwingDirs.Up
		};
		_swings[i]++;
		return s;
	}

	void Close( DuelSwing s, double now )
	{
		var released = !double.IsNaN( s.ReleaseAt ) && now >= s.ReleaseAt - 0.005;
		if ( s.Outcome is null )
		{
			if ( !released )
				s.Outcome = s.Feinted ? "feinted" : _lastDamagedAt[s.Attacker] >= s.StartAt ? "interrupted" : "cancelled";
			else
				s.Outcome = "whiff";
		}

		s.Read = FindRead( s.Defender, s.Seq );
		s.Kind = KindOf( s );
		Swings.Add( s );

		Emit( "swing", now,
			("who", s.AttackerLabel), ("vs", s.DefenderLabel), ("seq", s.Seq), ("kind", s.Kind), ("plan", s.Plan),
			("type", MeleeAttackTypes.Label( s.AttackType )), ("combo", s.ComboStep), ("riposte", s.Riposte), ("heavy", s.Heavy),
			("morphs", s.Morphs), ("feinted", s.Feinted), ("startT", F( s.StartAt - _roundStartedAt )),
			("windupS", F( s.WindupScheduled )), ("releaseT", F( s.ReleaseAt - _roundStartedAt )),
			("contactT", F( s.ContactAt - _roundStartedAt )), ("contactLeadS", F( s.ContactAt - s.ReleaseAt )),
			("outcome", s.Outcome), ("dmg", F( s.Damage )), ("guardMiss", s.GuardMissReason),
			("atkStaggered", s.AttackerStaggered), ("defStunned", s.DefenderStunnedAtStart),
			("availS", F( s.AvailableSeconds )), ("trueCombo", s.TrueCombo), ("distM", F( s.DistanceMetersAtStart )),
			("atkStamina", F( s.AttackerStaminaAtStart )), ("side", SwingDirs.Letter( s.CorrectSide )),
			("defGuardUp", s.DefenderGuardUpAtContact), ("defGuardSide", SwingDirs.Letter( s.DefenderGuardSideAtContact )),
			("defHuman", s.DefenderHuman),
			("readDecision", s.Read?.Decision), ("readRtS", F( s.Read?.ReactionSeconds ?? float.NaN )),
			("readSlackS", F( s.Read?.SlackAtDecision ?? float.NaN )), ("readGuard", s.Read is null ? null : SwingDirs.Letter( s.Read.GuardSide )),
			("readPressT", F( (s.Read?.PressAt ?? double.NaN) - _roundStartedAt )),
			("readGuardUpT", F( (s.Read?.GuardUpAt ?? double.NaN) - _roundStartedAt )),
			("readLockedAtTell", s.Read?.DefenderLockedAtTell ?? false), ("readAnticipated", s.Read?.Anticipated ?? false) );

		// The defender may punish a swing that touched nothing.
		if ( s.Outcome == "whiff" && _sides[s.Defender]?.Bot is { } bot )
			bot.OnFoeWhiff( now );
	}

	DuelRead FindRead( int defender, ushort seq )
	{
		for ( var i = Reads.Count - 1; i >= 0 && i >= Reads.Count - 40; i-- )
		{
			var r = Reads[i];
			if ( r.Round == _round && r.Defender == defender && r.AttackerSeq == seq )
				return r;
		}

		return null;
	}

	static string KindOf( DuelSwing s )
	{
		var prefix = s.AttackerIsFeral ? "feral " : "";
		string kind;
		if ( s.Riposte )
			kind = "riposte";
		else if ( s.Morphs > 0 )
			kind = s.Heavy ? "heavy morphed" : "morphed heavy let go as a light";
		else if ( s.Heavy )
			kind = "heavy";
		else if ( s.Plan == "feint-follow" )
			kind = "swing after a feint";
		else if ( s.Plan == "chamber" )
			kind = "chamber swing";
		else if ( s.ComboStep > 1 )
			kind = s.DefenderStunnedAtStart ? "chained light after a hit" : "chained light";
		else if ( s.AttackerStaggered )
			kind = "opener while staggered";
		else
			kind = "opener " + (s.AttackType == MeleeAttackTypes.Left ? "left" : s.AttackType == MeleeAttackTypes.Right ? "right" : "overhead");
		return prefix + kind;
	}

	// ── host events (DuelTap) ─────────────────────────────────────────────────────────

	public void OnDamaged( GameObject victimRoot, Component source, float amount )
	{
		var v = IndexOfRoot( victimRoot );
		if ( v < 0 )
			return;

		var now = Time.NowDouble;
		_lastDamagedAt[v] = now;
		var a = IndexOfSource( source );
		var swing = a >= 0 ? _current[a] : null;
		if ( a >= 0 )
			_dealt[a] += amount;

		if ( swing is not null && swing.Defender == v )
		{
			if ( swing.Outcome != "hit" )
			{
				swing.Outcome = "hit";
				swing.ContactAt = now;
				swing.DefenderGuardUpAtContact = _sides[v].GuardUp;
				swing.DefenderGuardSideAtContact = _sides[v].GuardUp ? _sides[v].GuardSide : byte.MaxValue;
			}

			swing.Damage += amount;
		}

		Emit( "hit", now, ("victim", _sides[v].Label), ("by", a >= 0 ? _sides[a].Label : source?.GameObject?.Name), ("dmg", F( amount )),
			("hp", F( _sides[v].Health )), ("seq", swing?.Seq ?? 0), ("guardUp", _sides[v].GuardUp),
			("guardSide", _sides[v].GuardUp ? SwingDirs.Letter( _sides[v].GuardSide ) : null) );
	}

	public void OnBlocked( GameObject defenderRoot, Component attacker, bool chamber, string outcomeId )
	{
		var d = IndexOfRoot( defenderRoot );
		if ( d < 0 )
			return;

		var now = Time.NowDouble;
		var a = IndexOfSource( attacker );
		if ( a < 0 )
			a = 1 - d;
		var swing = _current[a];
		var heavy = false;
		if ( swing is not null && swing.Defender == d && swing.Outcome is null )
		{
			swing.Outcome = chamber ? "chambered" : "blocked";
			swing.ContactAt = now;
			swing.DefenderGuardUpAtContact = !chamber;
			swing.DefenderGuardSideAtContact = _sides[d].GuardSide;
			heavy = swing.Heavy;
		}

		Emit( "block", now, ("def", _sides[d].Label), ("atk", _sides[a].Label), ("chamber", chamber), ("outcome", outcomeId),
			("seq", swing?.Seq ?? 0), ("heavy", heavy) );

		if ( _sides[d].Bot is { } bot )
			bot.OnOwnBlock( heavy, chamber, now );
	}

	public void OnGuardMiss( GameObject defenderRoot, Component attacker, string reason )
	{
		var d = IndexOfRoot( defenderRoot );
		if ( d < 0 )
			return;
		var a = IndexOfSource( attacker );
		if ( a < 0 )
			a = 1 - d;
		if ( _current[a] is { } swing && swing.Defender == d && swing.GuardMissReason is null )
		{
			swing.GuardMissReason = reason;
			Emit( "guard_miss", Time.NowDouble, ("def", _sides[d].Label), ("seq", swing.Seq), ("reason", reason) );
		}
	}

	// ── from the bots ────────────────────────────────────────────────────────────────

	public void NoteRead( DuelRead read )
	{
		read.Round = _round;
		Reads.Add( read );
	}

	public void NotePress( DuelFighter bot, ushort seq, string plan, byte dir, int combo, bool accepted, string detail )
	{
		if ( !accepted )
		{
			var key = $"{plan}: {detail}";
			PressRejects[key] = PressRejects.TryGetValue( key, out var n ) ? n + 1 : 1;
		}

		Emit( "press", Time.NowDouble, ("who", bot.Me?.Label), ("seq", seq), ("plan", plan), ("dir", SwingDirs.Letter( dir )),
			("combo", combo), ("ok", accepted), ("detail", accepted ? null : detail) );
	}

	public void NoteMorph( DuelFighter bot, ushort seq, double now ) =>
		Emit( "morph", now, ("who", bot.Me?.Label), ("seq", seq) );

	public void NoteFeint( DuelFighter bot, ushort seq, double now )
	{
		var i = bot.Me?.Index ?? -1;
		if ( i >= 0 && _current[i] is { } s && s.Seq == seq )
			s.Feinted = true;
		Emit( "feint", now, ("who", bot.Me?.Label), ("seq", seq) );
	}

	/// <summary>The first frame a bot's guard stands on the side it chose.</summary>
	public void ObserveGuard( DuelFighter bot, double now )
	{
		if ( bot.ActiveGuardRead is not { } read || !double.IsNaN( read.GuardUpAt ) || bot.Me is null )
			return;
		if ( bot.Me.GuardUp && bot.Me.GuardSide == read.GuardSide )
			read.GuardUpAt = now;
	}

	// ── round end / files ─────────────────────────────────────────────────────────────

	public void EndRound( int winner, string reason, double now )
	{
		for ( var i = 0; i < 2; i++ )
		{
			if ( _current[i] is { } s )
				Close( s, now );
			_current[i] = null;
		}

		var a = _sides[0];
		var b = _sides[1];
		var r = new DuelRoundResult
		{
			Round = _round,
			LabelA = a?.Label,
			LabelB = b?.Label,
			Matchup = $"{a?.Label} vs {b?.Label}",
			Winner = winner,
			Reason = reason,
			Seconds = now - _roundStartedAt,
			HealthA = a?.Health ?? 0f,
			HealthB = b?.Health ?? 0f,
			DealtA = _dealt[0],
			DealtB = _dealt[1],
			SwingsA = _swings[0],
			SwingsB = _swings[1]
		};
		Rounds.Add( r );
		Emit( "round", now, ("a", r.LabelA), ("b", r.LabelB), ("winner", winner < 0 ? "draw" : winner == 0 ? r.LabelA : r.LabelB),
			("reason", reason), ("seconds", F( r.Seconds )), ("hpA", F( r.HealthA )), ("hpB", F( r.HealthB )),
			("dealtA", F( r.DealtA )), ("dealtB", F( r.DealtB )), ("swingsA", r.SwingsA), ("swingsB", r.SwingsB) );
		_sides[0] = _sides[1] = null;
		Flush();
	}

	void Emit( string ev, double now, params (string Key, object Value)[] fields )
	{
		var d = new Dictionary<string, object> { ["ev"] = ev, ["round"] = _round, ["t"] = F( now ) };
		foreach ( var (k, v) in fields )
		{
			if ( v is not null )
				d[k] = v;
		}

		try
		{
			_pending.Append( JsonSerializer.Serialize( d ) ).Append( '\n' );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Duel] could not write a {ev} line: {e.Message}" );
		}
	}

	/// <summary>A number for the JSON (null when it is not a finite number: the serializer refuses NaN).</summary>
	static object F( double v ) => double.IsFinite( v ) ? Math.Round( v, 4 ) : null;

	public void Flush()
	{
		if ( _pending.Length == 0 )
			return;
		try
		{
			FileSystem.Data.CreateDirectory( Folder );
			var old = FileSystem.Data.FileExists( JsonlPath ) ? FileSystem.Data.ReadAllText( JsonlPath ) : "";
			FileSystem.Data.WriteAllText( JsonlPath, old + _pending );
			_pending.Clear();
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Duel] could not write {JsonlPath}: {e.Message}" );
		}
	}
}
