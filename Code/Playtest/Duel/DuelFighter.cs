#nullable disable
using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// A duel bot: plays one scripted <c>basicplayer</c> pawn the way a person does, through the same host intake a remote
/// player's click and guard report take (<see cref="CombatAuthority.ValidateAndApplyPrimaryMelee"/>, the guard on
/// <see cref="PlayerCombat"/>), so every rule of the directional exchange applies unchanged.
/// <para>What makes it human (<see cref="DuelHuman"/>, <c>Assets/data/duel_bots.json</c>): it only learns of a swing when the
/// red marker would show it (the windup start, or a heavy morph's side change) and answers after a sampled reaction time
/// (ex-Gaussian simple RT + Hick's-law side choice + mouse + lag), sometimes on the wrong side (more often when rushed),
/// sometimes not at all (a lapse), now and then a guess. Ripostes and punishes wait a click reaction too. How it chooses
/// to fight is its <see cref="DuelStyle"/>: spammer, blocker, counter, mixed.</para>
/// Ticked by <see cref="DuelArena"/> (host only); every read and press goes to the <see cref="DuelRecorder"/>.
/// </summary>
public sealed class DuelFighter : Component
{
	/// <summary>A duel bot's pawn (the root carries a <see cref="DuelFighter"/>): ferals treat it as a player to fight.</summary>
	public static bool IsDuelPawn( GameObject go ) =>
		go.IsValid() && (go.Root ?? go).Components.Get<DuelFighter>( FindMode.EverythingInSelf ) is not null;

	internal DuelHuman Human { get; private set; }
	internal DuelStyle Style { get; private set; }
	internal DuelSide Me { get; private set; }
	internal DuelSide Foe { get; private set; }
	DuelRecorder _rec;
	/// <summary>Bot vs feral: walk the ground (re-trace the height); bot vs bot fights on a line in the air.</summary>
	bool _onGround;
	Vector3 _lineAxis = Vector3.Forward;

	PlayerController _controller;
	ushort _intentSequence;

	/// <summary>A chamber meets the incoming release within about this much (the chamber window is ±0.075 s).</summary>
	const float ChamberSlackSeconds = 0.075f;

	// ── perception / defence ─────────────────────────────────────────────────────────
	sealed class Threat
	{
		public ushort Seq;
		public byte Side;
		public byte AttackType;
		public double AppearedAt;
		public double SeeAt;
		public bool Decided;
		public DuelRead Read;
	}

	Threat _threat;
	ushort _lastSeenFoeSeq;
	bool _hadFoeSwing;

	bool _wantGuard;
	/// <summary>The guard is held between swings out of habit (a turtle), not against a swing it saw.</summary>
	bool _idleGuard;
	byte _guardSide = SwingDirs.Up;
	double _guardReleaseAt = double.NaN;
	DuelRead _guardRead;

	// ── offence ──────────────────────────────────────────────────────────────────────
	sealed class PlannedAttack
	{
		public double At;
		public byte Dir;
		public string Plan;
		public double GiveUpAt;
	}

	PlannedAttack _pending;
	double _nextOpenerAt;
	int _sequenceLength;
	int _sequenceThrown;
	ushort _ownSeq;
	bool _ownHeld;
	bool _heavyPlanned;
	bool _morphPlanned;
	double _morphedAt = double.NaN;
	bool _morphReleaseHeavy;
	float _heavyExtra;
	bool _feintPlanned;
	float _feintAtShare;
	bool _feintDone;
	ushort _chainPressedForSeq;
	bool _hadOwnSwing;
	byte _lastDir = SwingDirs.Right;
	readonly Dictionary<ushort, string> _planBySeq = new();

	// ── footwork ─────────────────────────────────────────────────────────────────────
	double _backoffUntil;
	double _backstepUntil;
	double _nextGroundTraceAt;
	float _groundZ;

	internal void Setup( DuelHuman human, DuelStyle style, DuelSide me, DuelSide foe, DuelRecorder recorder, bool onGround, double now )
	{
		Human = human;
		Style = style ?? new DuelStyle();
		Me = me;
		Foe = foe;
		_rec = recorder;
		_onGround = onGround;
		_controller = GameObject.Components.Get<PlayerController>( FindMode.EverythingInSelf );
		_nextOpenerAt = now + Human.Range( 0.3f, 0.9f );
		_groundZ = GameObject.WorldPosition.z;
		if ( foe?.Root is { } f && f.IsValid() )
		{
			var axis = (f.WorldPosition - GameObject.WorldPosition).WithZ( 0f );
			_lineAxis = axis.LengthSquared > 1f ? axis.Normal : Vector3.Forward;
		}
	}

	/// <summary>The read its held guard answers (for the recorder's guard-up time), or null.</summary>
	internal DuelRead ActiveGuardRead => _wantGuard ? _guardRead : null;

	/// <summary>The plan behind one of its own swings ("opener", "chain", "riposte", "punish", "feint-follow", "chamber").</summary>
	internal string PlanFor( ushort seq ) => _planBySeq.TryGetValue( seq, out var p ) ? p : "opener";

	PlayerCombat Combat => Me?.Combat;

	float UnitsPerMeter => _controller is not null ? Math.Max( 24f, _controller.BodyHeight ) / 1.8f : 40f;

	float ReachMeters => Combat.IsValid() ? Combat.GetMeleeAttackRangeUnits( MeleeAttackTypes.Right ) / UnitsPerMeter : 1.2f;

	float YawToFoe()
	{
		if ( Foe?.Root is not { } f || !f.IsValid() )
			return GameObject.WorldRotation.Yaw();
		var d = (f.WorldPosition - GameObject.WorldPosition).WithZ( 0f );
		return d.LengthSquared < 1f ? GameObject.WorldRotation.Yaw() : MathF.Atan2( d.y, d.x ) * 180f / MathF.PI;
	}

	// ─────────────────────────────────────────────────────────────────────────────────

	/// <summary>One frame of the person (host).</summary>
	internal void Tick( double now, float dt )
	{
		if ( Me is null || Foe is null || !Me.IsValid || !Foe.IsValid || Me.IsDown )
			return;

		FaceFoe();
		Perceive( now );
		Defend( now );
		Offend( now );
		Footwork( now, dt );
		_rec?.ObserveGuard( this, now );
	}

	void FaceFoe()
	{
		// Turning only between its own swings: the swing basis was pinned at the click, as for a player.
		if ( Combat.ServerHasActiveMeleeAttackAction )
			return;
		var yaw = YawToFoe();
		GameObject.WorldRotation = Rotation.FromYaw( yaw );
		if ( _controller is not null )
			_controller.EyeAngles = new Angles( 0f, yaw, 0f );
		GameObject.Components.Get<PlayerMovement>( FindMode.EverythingInSelf )?.SnapBodyYawToLook();
	}

	// ── perception ───────────────────────────────────────────────────────────────────

	void Perceive( double now )
	{
		if ( !Foe.Combat.TryGetHostSwing( out var fv ) )
		{
			if ( _hadFoeSwing )
				EndThreat( now );
			_hadFoeSwing = false;
			return;
		}

		_hadFoeSwing = true;
		var side = Foe.IncomingSideFor( Me, fv.AttackType );
		var isNew = fv.Sequence != _lastSeenFoeSeq;
		var morphed = !isNew && _threat is not null && _threat.Seq == fv.Sequence && side != _threat.Side
		              && fv.Phase == MeleeSwingPhase.Windup;
		if ( !isNew && !morphed )
		{
			// The blade went past: the threat is over once the release ended.
			if ( fv.Phase == MeleeSwingPhase.Recovery && _threat is not null && _threat.Seq == fv.Sequence )
				EndThreat( now );
			return;
		}

		if ( isNew && _threat is not null )
			EndThreat( now );

		_lastSeenFoeSeq = fv.Sequence;
		var t = new Threat { Seq = fv.Sequence, Side = side, AttackType = fv.AttackType, AppearedAt = now };
		t.Read = new DuelRead
		{
			Defender = Me.Index,
			AttackerSeq = fv.Sequence,
			AppearedAt = now,
			CorrectSide = side,
			Morph = morphed,
			DefenderLockedAtTell = Me.IsLocked,
			Human = Human.Profile.Name
		};

		if ( Human.Lapse() )
		{
			t.SeeAt = double.PositiveInfinity;
			t.Decided = true;
			t.Read.Decision = "lapse";
		}
		else if ( Human.Anticipates() && !morphed )
		{
			// A guess before the tell: it pre-guards a side it expects (right a third of the time).
			t.SeeAt = now + 0.1;
			t.Read.Anticipated = true;
		}
		else
		{
			t.Read.ReactionSeconds = Human.SideRead();
			t.SeeAt = now + t.Read.ReactionSeconds;
		}

		_threat = t;
		_rec?.NoteRead( t.Read );
	}

	void EndThreat( double now )
	{
		if ( _threat is null )
			return;
		if ( _wantGuard && _guardRead == _threat.Read && double.IsNaN( _guardReleaseAt ) )
			_guardReleaseAt = now + Human.GuardReleaseDelay();
		_threat = null;
	}

	// ── defence ──────────────────────────────────────────────────────────────────────

	void Defend( double now )
	{
		if ( _threat is { Decided: false } t && now >= t.SeeAt )
			Decide( t, now );

		// The guard button comes up again a moment after the swing is over (or stays: a turtle holds it).
		if ( _wantGuard && !double.IsNaN( _guardReleaseAt ) && now >= _guardReleaseAt && _threat is null )
		{
			_guardReleaseAt = double.NaN;
			if ( Human.Roll( Style.IdleGuardChance ) )
				_idleGuard = true;
			else
				LowerGuard();
		}

		// A held guard is re-reported each frame by an owner; the host keeps the last report, so only a side change needs a send.
		if ( _wantGuard && Combat.IsAuthoritativeMeleeBlocking && Combat.AuthoritativeMeleeBlockDirection != _guardSide )
			Combat.TestSubmitBlockIntent( true, YawToFoe(), _guardSide );
	}

	void Decide( Threat t, double now )
	{
		t.Decided = true;
		var read = t.Read;
		read.SeenAt = now;

		if ( !Foe.Combat.TryGetHostSwing( out var fv ) || fv.Sequence != t.Seq )
		{
			read.Decision = "gone";
			return;
		}

		var contact = PredictContact( Foe, in fv );
		var slack = (float)(contact - Combat.BlockActivationSeconds - now);
		read.SlackAtDecision = slack;

		var side = t.Side;
		if ( read.Anticipated )
			side = (byte)Human.Pick( 3 );
		else if ( Human.WrongSide( slack ) )
			side = OtherSide( side );
		read.GuardSide = side;

		// Its own swing in flight: trade (it lands first), or guard (a feint in the windup, a held guard after it).
		if ( Combat.TryGetHostSwing( out var ov ) )
		{
			var ownContact = PredictContact( Me, in ov );
			if ( ov.Phase == MeleeSwingPhase.Windup && ownContact < contact - 0.05 )
			{
				read.Decision = "trade (lands first)";
				return;
			}

			if ( !Human.Roll( Style.GuardChance ) )
			{
				read.Decision = "trade";
				return;
			}

			_sequenceLength = _sequenceThrown;   // no chained follow-up: it is defending now
			if ( ov.Phase == MeleeSwingPhase.Windup )
			{
				read.Decision = "guard (feinted own swing)";
				RaiseGuard( side, read, now, feint: true );
			}
			else
			{
				read.Decision = "guard (after own swing)";
				RaiseGuard( side, read, now, feint: false );
			}

			return;
		}

		if ( Human.Roll( Style.GuardChance ) )
		{
			read.Decision = read.Anticipated ? "guard (guess)" : "guard";
			RaiseGuard( side, read, now, feint: false );
			return;
		}

		// A same-side swing timed to meet it: only a light, and only when its own windup still fits after the reaction.
		if ( !fv.IsHeavy && Human.Roll( Style.ChamberChance ) )
		{
			var dir = CursorDirForGuardSide( t.Side, fv.AttackType );
			var t0 = Combat.GetMeleeWeaponTimings();
			var ownWindup = t0.WindupSeconds * Combat.AttackWindupScale * t0.WindupScaleFor( Combat.ResolveAttackTypeFromCursorDir( dir ) );
			var releaseIn = (float)(contact - now);
			if ( ownWindup <= releaseIn + ChamberSlackSeconds && !Combat.IsCombatActionLocked )
			{
				read.Decision = "chamber";
				var wait = Math.Max( 0f, releaseIn - ownWindup );
				_pending = new PlannedAttack { At = now + wait, Dir = dir, Plan = "chamber", GiveUpAt = now + wait + 0.2 };
				return;
			}
		}

		if ( Human.Roll( Style.BackstepChance ) )
		{
			read.Decision = "backstep";
			_backstepUntil = now + 0.6;
			return;
		}

		read.Decision = "ignore";
	}

	/// <summary>Host time the blade reaches the defender: the release start (or the windup end) plus the strike clip's contact.</summary>
	static double PredictContact( DuelSide attacker, in HostSwingView v )
	{
		var release = !double.IsNaN( v.ReleaseStartAt ) ? v.ReleaseStartAt : v.StartedAt + v.WindupSeconds;
		return release + PlayerCombat.ContactLeadSecondsFor( attacker.Root, v.AttackType );
	}

	void RaiseGuard( byte side, DuelRead read, double now, bool feint )
	{
		_wantGuard = true;
		_idleGuard = false;
		_guardSide = side;
		_guardRead = read;
		_guardReleaseAt = double.NaN;
		_pending = null;
		read.PressAt = now;
		read.PressedWhileLocked = Me.IsLocked;
		// A guard press in its own windup is a feint (the right click a player has); otherwise the report is held, and the
		// host raises the guard the moment any lock or its own swing ends.
		if ( feint )
			Combat.HostSubmitGuard( true, side, YawToFoe() );
		else
			Combat.TestSubmitBlockIntent( true, YawToFoe(), side );
	}

	void LowerGuard()
	{
		if ( !_wantGuard )
			return;
		_wantGuard = false;
		_idleGuard = false;
		_guardRead = null;
		Combat.TestSubmitBlockIntent( false, YawToFoe(), _guardSide );
	}

	/// <summary>Recorder: its guard stopped a swing of the foe (<paramref name="heavy"/>: the foe's swing was a heavy).</summary>
	internal void OnOwnBlock( bool heavy, bool chamber, double now )
	{
		if ( chamber || heavy )
			return;
		if ( Human.Roll( Style.RiposteChance ) )
		{
			var at = now + Human.Click();
			_pending = new PlannedAttack { At = at, Dir = ChooseDir(), Plan = "riposte", GiveUpAt = at + 0.4 };
		}
	}

	/// <summary>Recorder: the foe's swing ended its release without touching anything.</summary>
	internal void OnFoeWhiff( double now )
	{
		if ( _pending is not null || Combat.ServerHasActiveMeleeAttackAction )
			return;
		if ( Me.MetersTo( Foe ) > ReachMeters + 0.6f || !Human.Roll( Style.PunishWhiffChance ) )
			return;
		var at = now + Human.Click();
		_pending = new PlannedAttack { At = at, Dir = ChooseDir(), Plan = "punish", GiveUpAt = at + 0.5 };
	}

	// ── offence ──────────────────────────────────────────────────────────────────────

	void Offend( double now )
	{
		var hasOwn = Combat.TryGetHostSwing( out var ov );
		if ( hasOwn )
		{
			_hadOwnSwing = true;
			TickOwnSwing( now, in ov );
			return;
		}

		if ( _hadOwnSwing )
		{
			// A sequence is over: think, maybe step out.
			_hadOwnSwing = false;
			_ownHeld = false;
			if ( _sequenceThrown >= _sequenceLength )
			{
				_nextOpenerAt = now + Human.Range( Style.OpenerPauseMinSeconds, Style.OpenerPauseMaxSeconds );
				if ( Human.Roll( Style.BackoffAfterSwingChance ) )
					_backoffUntil = now + 0.8;
			}
		}

		if ( _pending is { } p )
		{
			if ( now > p.GiveUpAt )
			{
				_pending = null;
				return;
			}

			if ( now < p.At )
				return;

			// A person lets go of the guard button before clicking; the host keeps the guard up its minimum hold.
			if ( _wantGuard )
				LowerGuard();
			if ( Combat.IsAuthoritativeMeleeBlocking || Combat.IsCombatActionLocked )
				return;
			if ( Me.MetersTo( Foe ) > ReachMeters + 0.4f )
				return;

			if ( PressAttack( p.Dir, 1, hold: false, p.Plan ) )
			{
				_pending = null;
				_sequenceLength = 1 + (Human.Roll( Style.ChainChance ) ? 1 : 0);
				_sequenceThrown = 1;
			}

			return;
		}

		// A guard held out of habit comes down when it is time to swing (the host keeps it up its minimum hold).
		if ( _idleGuard && _threat is null && now >= _nextOpenerAt )
			LowerGuard();

		if ( now < _nextOpenerAt || _wantGuard || _threat is { Decided: false } || Combat.IsCombatActionLocked )
			return;
		if ( Me.MetersTo( Foe ) > ReachMeters * 1.02f )
			return;

		// A new sequence: how long, heavy, feint, morph.
		_sequenceLength = 1;
		while ( _sequenceLength < Math.Max( 1, Style.MaxChain ) && Human.Roll( Style.ChainChance ) )
			_sequenceLength++;
		_heavyPlanned = Human.Roll( Style.HeavyChance );
		_morphPlanned = _heavyPlanned && Human.Roll( Style.MorphChance );
		_morphReleaseHeavy = Human.Roll( 0.5f );
		_morphedAt = double.NaN;
		_heavyExtra = Human.Range( Style.HeavyHoldExtraMinSeconds, Style.HeavyHoldExtraMaxSeconds );
		_feintPlanned = !_heavyPlanned && Human.Roll( Style.FeintChance );
		_feintAtShare = Human.Range( 0.3f, 0.7f );
		_feintDone = false;
		if ( _heavyPlanned )
			_sequenceLength = 1;
		if ( PressAttack( ChooseDir(), 1, hold: _heavyPlanned, _heavyPlanned ? "heavy" : "opener" ) )
			_sequenceThrown = 1;
		else
			_nextOpenerAt = now + 0.1;
	}

	void TickOwnSwing( double now, in HostSwingView ov )
	{
		var t = Combat.GetMeleeWeaponTimings();
		var elapsed = (float)(now - ov.StartedAt);

		// Heavy: hold past the glint (a person waits to see it), maybe morph, then let go.
		if ( _ownHeld && ov.Sequence == _ownSeq )
		{
			var heavyAt = t.HeavyWindupSeconds * Combat.AttackWindupScale * t.WindupScaleFor( ov.AttackType );
			if ( _morphPlanned && double.IsNaN( _morphedAt ) && elapsed >= heavyAt + _heavyExtra )
			{
				var to = OtherAttackDir( ov.AttackType );
				if ( Combat.HostTryHeavyMorph( ov.Sequence, to ) )
				{
					_morphedAt = now;
					_lastDir = to;
					_rec?.NoteMorph( this, ov.Sequence, now );
				}
				else
					_morphPlanned = false;
			}

			var releaseAt = !double.IsNaN( _morphedAt )
				? _morphedAt + (_morphReleaseHeavy ? Combat.HeavyMorphRearmSeconds : Combat.HeavyMorphSettleSeconds) + 0.03
				: ov.StartedAt + heavyAt + _heavyExtra;
			if ( !_morphPlanned || !double.IsNaN( _morphedAt ) )
			{
				if ( now >= releaseAt )
				{
					Combat.HostNotePrimaryAttackReleased( ov.Sequence );
					_ownHeld = false;
				}
			}

			return;
		}

		// Feint in the windup, then throw again from another side once the feint lock is over.
		if ( _feintPlanned && !_feintDone && ov.Phase == MeleeSwingPhase.Windup && ov.Sequence == _ownSeq
		     && elapsed >= ov.WindupSeconds * _feintAtShare )
		{
			_feintDone = true;
			_rec?.NoteFeint( this, ov.Sequence, now );
			Combat.HostSubmitGuard( true, SwingDirs.Up, YawToFoe() );
			Combat.TestSubmitBlockIntent( false, YawToFoe(), SwingDirs.Up );
			var at = now + Combat.FeintRecoverySeconds + Human.Click() * 0.5f;
			_pending = new PlannedAttack { At = at, Dir = OtherAttackDir( ov.AttackType ), Plan = "feint-follow", GiveUpAt = at + 0.4 };
			_sequenceLength = _sequenceThrown;
			return;
		}

		// Chain: a person clicks during the swing; the owner sends it as the release ends and the next swing skips the recovery.
		if ( _sequenceThrown < _sequenceLength && _chainPressedForSeq != ov.Sequence && !_wantGuard
		     && (ov.Phase == MeleeSwingPhase.Recovery
		         || (ov.Phase == MeleeSwingPhase.Release && !double.IsNaN( ov.ReleaseStartAt )
		             && now >= ov.ReleaseStartAt + t.ActiveSeconds - Combat.ChainInputWindowSeconds * 0.5f)) )
		{
			if ( Me.MetersTo( Foe ) > ReachMeters + 0.5f )
			{
				_sequenceLength = _sequenceThrown;
				return;
			}

			if ( PressAttack( ChooseDir(), ov.ComboStep + 1, hold: false, "chain" ) )
			{
				_chainPressedForSeq = ov.Sequence;
				_sequenceThrown++;
			}
		}
	}

	/// <summary>A click like a player's (the host picks the windup: class, riposte, chained); a light lets go at once.</summary>
	bool PressAttack( byte dir, int comboStep, bool hold, string plan )
	{
		var yaw = YawToFoe();
		var rot = Rotation.FromYaw( yaw );
		if ( !Combat.ServerHasActiveMeleeAttackAction )
		{
			GameObject.WorldRotation = rot;
			if ( _controller is not null )
				_controller.EyeAngles = new Angles( 0f, yaw, 0f );
		}

		var go = GameObject;
		var view = rot.Forward;
		var cam = go.WorldPosition + Vector3.Up * 64f;
		var now = RealTime.GlobalNow;
		var flat = new Vector2( view.x, view.z );
		flat = flat.LengthSquared < 1e-8f ? new Vector2( 0f, 1f ) : flat.Normal;
		var swingFrom = new Vector2( flat.y, -flat.x );
		var seq = ++_intentSequence;
		var intent = new AttackReleaseIntent
		{
			PressedGlobalSeconds = now,
			ReleasedGlobalSeconds = now,
			ClientCameraPressX = cam.x,
			ClientCameraPressY = cam.y,
			ClientCameraPressZ = cam.z,
			ClientCameraReleaseX = cam.x,
			ClientCameraReleaseY = cam.y,
			ClientCameraReleaseZ = cam.z,
			ViewForwardOnPress = view,
			ViewForwardOnRelease = view,
			ClientPlayerWorldPosition = go.WorldPosition,
			ClientPlayerWorldRotation = rot,
			IntentSequence = seq,
			SwingFromX = swingFrom.x,
			SwingFromY = swingFrom.y,
			SwingVerticalHint = dir == SwingDirs.Up ? 1f : 0f,
			SwingDir = dir,
			AttackType = Combat.ResolveAttackTypeFromCursorDir( dir ),
			CombatBasisYawDegrees = yaw,
			CombatBasisPitchDegrees = 0f,
			ComboStep = (byte)Math.Clamp( comboStep, 1, 250 )
		};

		if ( CombatAuthority.Instance is not { } authority || !authority.IsValid() )
			return false;

		var result = authority.ValidateAndApplyPrimaryMelee( go, intent );
		_rec?.NotePress( this, seq, plan, dir, comboStep, result.Accepted, result.DebugDetail );
		if ( !result.Accepted )
			return false;

		_planBySeq[seq] = plan;
		_lastDir = dir;
		if ( !hold )
			Combat.HostNotePrimaryAttackReleased( seq );
		else
		{
			_ownHeld = true;
			_ownSeq = seq;
		}

		if ( comboStep == 1 )
			_ownSeq = seq;
		return true;
	}

	/// <summary>A side for the next swing: not the last one when it can help it, rarely the side the foe guards (it sees the guard).</summary>
	byte ChooseDir()
	{
		Span<byte> dirs = stackalloc byte[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up };
		Span<float> weight = stackalloc float[3];
		var guarded = Foe.GuardUp ? Foe.GuardSide : byte.MaxValue;
		var total = 0f;
		for ( var i = 0; i < 3; i++ )
		{
			var w = dirs[i] == _lastDir ? 0.5f : 1f;
			if ( guarded != byte.MaxValue && Me.IncomingSideFor( Foe, Combat.ResolveAttackTypeFromCursorDir( dirs[i] ) ) == guarded )
				w *= 0.25f;
			weight[i] = w;
			total += w;
		}

		var pick = Human.Uniform() * total;
		for ( var i = 0; i < 3; i++ )
		{
			pick -= weight[i];
			if ( pick <= 0f )
				return dirs[i];
		}

		return dirs[2];
	}

	byte OtherAttackDir( byte attackType )
	{
		var current = MeleeAttackTypes.ToCursorDir( attackType );
		var a = current == SwingDirs.Left ? SwingDirs.Right : SwingDirs.Left;
		var b = current == SwingDirs.Up ? SwingDirs.Right : SwingDirs.Up;
		return Human.Roll( 0.5f ) ? a : b;
	}

	byte OtherSide( byte side )
	{
		var a = side == SwingDirs.Left ? SwingDirs.Right : SwingDirs.Left;
		var b = side == SwingDirs.Up ? SwingDirs.Right : SwingDirs.Up;
		return Human.Roll( 0.5f ) ? a : b;
	}

	/// <summary>The cursor side whose swing meets an incoming one on <paramref name="guardSide"/> (a chamber is a same-side swing).</summary>
	byte CursorDirForGuardSide( byte guardSide, byte incomingType )
	{
		foreach ( var d in new[] { SwingDirs.Left, SwingDirs.Right, SwingDirs.Up } )
		{
			if ( Me.IncomingSideFor( Foe, Combat.ResolveAttackTypeFromCursorDir( d ) ) == guardSide )
				return d;
		}

		return MeleeAttackTypes.ToCursorDir( incomingType );
	}

	// ── footwork ─────────────────────────────────────────────────────────────────────

	void Footwork( double now, float dt )
	{
		if ( Combat.IsHitReactionActive || (Combat.TryGetHostSwing( out var ov ) && ov.Phase == MeleeSwingPhase.Release) )
			return;

		var reach = ReachMeters;
		var want = reach * Math.Clamp( Style.RangeShare, 0.3f, 1.2f );
		if ( now < _backstepUntil )
			want = reach + 0.6f;
		else if ( now < _backoffUntil )
			want = reach + Math.Max( 0.2f, Style.BackoffMeters );
		else if ( _pending is not null || now >= _nextOpenerAt )
			want = Math.Min( want, reach * 0.85f );
		want = Math.Max( 0.6f, want );

		var toFoe = (Foe.Root.WorldPosition - GameObject.WorldPosition).WithZ( 0f );
		var dist = TerrainWorldUnits.EngineToMeters( toFoe.Length );
		var error = dist - want;
		if ( MathF.Abs( error ) < 0.08f )
			return;

		var dirToFoe = _onGround ? (toFoe.LengthSquared > 1f ? toFoe.Normal : _lineAxis) : _lineAxis * MathF.Sign( Vector3.Dot( toFoe, _lineAxis ) );
		var walk = 4.5f;
		var backward = 0.7f;
		if ( GameObject.Components.Get<PlayerMovement>( FindMode.EverythingInSelf ) is { } movement )
		{
			walk = movement.WalkSpeedMetersPerSecond;
			backward = movement.BackwardSpeedScale;
		}

		if ( Combat.IsStaggered )
			walk *= 0.8f;
		// Backing away is the pawn's backpedal speed, so a retreating fighter can be caught.
		if ( error < 0f )
			walk *= backward;
		var stepMeters = MathF.Min( MathF.Abs( error ), walk * dt );
		var step = dirToFoe * (MathF.Sign( error ) * TerrainWorldUnits.MetersToEngine( stepMeters ));
		var next = GameObject.WorldPosition + step;
		if ( _onGround )
		{
			if ( now >= _nextGroundTraceAt )
			{
				_nextGroundTraceAt = now + 0.1;
				var tr = Scene.Trace.Ray( next.WithZ( next.z + 80f ), next.WithZ( next.z - 200f ) )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "trigger" )
					.Run();
				if ( tr.Hit )
					_groundZ = tr.HitPosition.z;
			}

			next = next.WithZ( _groundZ );
		}

		GameObject.WorldPosition = next;
	}

	internal void StopAll()
	{
		_pending = null;
		if ( _wantGuard && Combat.IsValid() )
			LowerGuard();
	}
}
