using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Which exchange a burst of sparks marks (Mark 2026-11-25: "so if we chamber, parry, reposte, i want the sparks that we make
/// from our weapons to be different colors ... Thats just so i can tell whats going on"). The host decides it and the spark RPC
/// carries it, so every peer draws the same colour: chamber blue, parry yellow, riposte green, an ordinary block white.
/// </summary>
public enum CombatSparkKind : byte
{
	Block = 0,
	Chamber = 1,
	Parry = 2,
	Riposte = 3,
}

/// <summary>
/// Combat presentation that replaced the debug overlay lines (Mark 2026-11-02): a white slash ribbon
/// shows where the swing just dealt damage, and a few white streaks burst off the guard when a block lands.
/// The ribbon is the damage arc itself (<see cref="MeleeAttackPath"/>, the path the host sweeps), fed from
/// <see cref="AdvanceAttackPath"/> on every peer that runs the swing (host authority or client replay) - one clean
/// swoop, never the visible blade's wrist roll (Mark 2026-11-05).
/// </summary>
public partial class PlayerCombat
{
	[Property, Group( "Combat — VFX" ), Title( "Show slash trail" )]
	public bool ShowSwingSlashTrail { get; set; } = true;

	[Property, Group( "Combat — VFX" ), Title( "Slash trail life (s)" ), Range( 0.05f, 0.5f ), Step( 0.01f )]
	public float SwingSlashTrailSeconds { get; set; } = 0.16f;

	/// <summary>How far in from the tip the ribbon reaches, as a fraction of tip to swing pivot (the shoulder).</summary>
	[Property, Group( "Combat — VFX" ), Title( "Slash width (fraction of reach)" ), Range( 0.1f, 0.9f ), Step( 0.05f )]
	public float SwingSlashWidthFraction { get; set; } = 0.45f;

	[Property, Group( "Combat — VFX" ), Title( "Slash colour" )]
	public Color SwingSlashColor { get; set; } = Color.White;

	[Property, Group( "Combat — VFX" ), Title( "Show block sparks" )]
	public bool ShowBlockSparks { get; set; } = true;

	[Property, Group( "Combat — VFX" ), Title( "Block spark length (m)" ), Range( 0.1f, 1.5f ), Step( 0.05f )]
	public float BlockSparkLengthMeters { get; set; } = 0.55f;

	[Property, Group( "Combat — VFX" ), Title( "Block spark count" ), Range( 1, 8 ), Step( 1 )]
	public int BlockSparkCount { get; set; } = 4;

	[Property, Group( "Combat — VFX" ), Title( "Block spark colour" )]
	public Color BlockSparkColor { get; set; } = Color.White;

	[Property, Group( "Combat — VFX" ), Title( "Chamber spark colour" )]
	public Color ChamberSparkColor { get; set; } = new Color( 0.2f, 0.55f, 1f );

	[Property, Group( "Combat — VFX" ), Title( "Parry spark colour" )]
	public Color ParrySparkColor { get; set; } = new Color( 1f, 0.85f, 0.15f );

	/// <summary>A riposte's sparks where it lands or is blocked, and its slash ribbon.</summary>
	[Property, Group( "Combat — VFX" ), Title( "Riposte spark colour" )]
	public Color RiposteSparkColor { get; set; } = new Color( 0.3f, 1f, 0.35f );

	/// <summary>The slash ribbon colour of the swing in flight: green for a riposte, else the slash colour.</summary>
	internal Color CurrentSlashColor => IsRiposteSwing ? RiposteSparkColor : SwingSlashColor;

	/// <summary>The last spark burst this machine played on this pawn and how many so far (combat_test reads them).</summary>
	internal CombatSparkKind TestLastSparkKind { get; private set; }
	internal int TestSparkCount { get; private set; }

	void NoteSparksPlayed( CombatSparkKind kind )
	{
		TestLastSparkKind = kind;
		TestSparkCount++;
	}

	internal Color SparkColorFor( CombatSparkKind kind ) => kind switch
	{
		CombatSparkKind.Chamber => ChamberSparkColor,
		CombatSparkKind.Parry => ParrySparkColor,
		CombatSparkKind.Riposte => RiposteSparkColor,
		_ => BlockSparkColor,
	};

	/// <summary>The glint that runs along the held weapon when a held swing becomes a heavy (at the class heavy windup).</summary>
	[Property, Group( "Combat — VFX" ), Title( "Show heavy-ready flash" )]
	public bool ShowHeavyReadyFlash { get; set; } = true;

	[Property, Group( "Combat — VFX" ), Title( "Heavy-ready flash (s)" ), Range( 0.1f, 0.8f ), Step( 0.02f )]
	public float HeavyReadyFlashSeconds { get; set; } = 0.3f;

	MeleeSwingVfx _swingVfx;

	MeleeSwingVfx ResolveSwingVfx()
	{
		if ( _swingVfx is not null )
			return _swingVfx;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() || scene.SceneWorld is null )
			return null;

		_swingVfx = new MeleeSwingVfx( scene.SceneWorld );
		return _swingVfx;
	}

	/// <summary>Ribbon samples per whole arc: the frames in between are filled so the swoop is a smooth curve at any frame rate.</summary>
	const int SlashArcSteps = 32;

	byte _shownArcType = byte.MaxValue;
	float _shownArcProgress;
	float _shownArcTime = float.MinValue;

	/// <summary>
	/// The damage window's progress as this peer is showing it (fed every tick of the window, ribbon on or off): the
	/// keyed weapon move on screen reads it (<see cref="PlayerAnimation"/> WeaponMoves). False outside a window.
	/// </summary>
	internal bool TryGetShownDamageArcProgress( byte attackType, out float progress01 )
	{
		progress01 = _shownArcProgress;
		return attackType == _shownArcType && Time.Now - _shownArcTime < 0.25f;
	}

	byte _slashArcType = byte.MaxValue;
	float _slashArcProgress = -1f;
	float _slashArcTime;

	/// <summary>
	/// Damage window, once per tick: extends the ribbon along the damage arc from the last fed progress to
	/// <paramref name="progress01"/> (in-between samples on interpolated times). A new swing - progress went back,
	/// another attack type, or a pause - starts a new ribbon at the start of the arc. Stabs have no arc and draw none.
	/// </summary>
	internal void FeedSwingVfxFromDamageArc( byte attackType, float progress01 )
	{
		_shownArcType = attackType;
		_shownArcProgress = Math.Clamp( progress01, 0f, 1f );
		_shownArcTime = Time.Now;

		if ( !ShowSwingSlashTrail || !GameObject.IsValid() )
			return;

		var vfx = ResolveSwingVfx();
		if ( vfx is null )
			return;

		vfx.TrailSeconds = SwingSlashTrailSeconds;
		vfx.TrailColor = CurrentSlashColor;

		var now = Time.Now;
		progress01 = Math.Clamp( progress01, 0f, 1f );
		var basis = GetMeleeCombatBasisRotation( attackType );

		if ( _slashArcProgress < 0f || attackType != _slashArcType || progress01 < _slashArcProgress - 1e-4f
		     || now - _slashArcTime > 0.25f )
		{
			_slashArcType = attackType;
			_slashArcProgress = 0f;
			_slashArcTime = now;
			PushSlashArcSample( vfx, attackType, 0f, basis, now, newRibbon: true );
		}

		var from = _slashArcProgress;
		if ( progress01 - from < 1e-4f )
			return;

		var steps = Math.Max( 1, (int)MathF.Ceiling( (progress01 - from) * SlashArcSteps ) );
		for ( var i = 1; i <= steps; i++ )
		{
			var f = i / (float)steps;
			PushSlashArcSample( vfx, attackType, from + (progress01 - from) * f, basis,
				_slashArcTime + (now - _slashArcTime) * f, newRibbon: false );
		}

		_slashArcProgress = progress01;
		_slashArcTime = now;
	}

	void PushSlashArcSample( MeleeSwingVfx vfx, byte attackType, float progress01, Rotation basis, float time, bool newRibbon )
	{
		MeleeAttackPath.EvaluateWorldBlade( GameObject, this, attackType, progress01, basis, out var tip, out _ );
		var pivot = MeleeAttackPath.GetSwingPivotWorld( GameObject, this, attackType, basis );
		// A replay the host already reported blocked stops its outer edge at the guard (PlayerCombat.SwingDeflect.cs).
		if ( _clientSwingTracePlayback is { DeflectContact: { } contact } )
		{
			var reach = (contact - pivot).Length;
			if ( (tip - pivot).Length > reach )
				tip = pivot + (tip - pivot).Normal * reach;
		}

		var inner = Vector3.Lerp( tip, pivot, Math.Clamp( SwingSlashWidthFraction, 0.05f, 0.95f ) );
		vfx.PushSample( tip, inner, time, newRibbon, progress01 );
	}

	/// <summary>
	/// A blocked swing's replay (<see cref="PlayerCombat"/> SwingDeflect): the ribbon ends at <paramref name="progress01"/>
	/// of the arc - samples fed past it are dropped and the end is closed exactly there.
	/// </summary>
	internal void TrimSwingRibbonTo( byte attackType, float progress01, Vector3? contactWorld = null )
	{
		if ( _swingVfx is not { } vfx || attackType != _slashArcType )
			return;

		if ( _slashArcProgress > progress01 )
		{
			vfx.TrimNewestRibbonPast( progress01 );
			PushSlashArcSample( vfx, attackType, progress01, GetMeleeCombatBasisRotation( attackType ), _slashArcTime, newRibbon: false );
			_slashArcProgress = progress01;
		}

		// Never drawn past the guard either: the outer edge stops at the contact's distance from the swing pivot.
		if ( contactWorld is { } contact )
		{
			var pivot = MeleeAttackPath.GetSwingPivotWorld( GameObject, this, attackType, GetMeleeCombatBasisRotation( attackType ) );
			vfx.ClampNewestRibbonReach( pivot, (contact - pivot).Length );
		}
	}

	/// <summary>Every frame for every pawn (<see cref="TickSceneCombatVisualizations"/>): ages the ribbon and sparks.</summary>
	internal void TickSwingVfx()
	{
		_swingVfx?.Tick( Time.Now );
	}

	/// <summary>
	/// Host: this pawn's held swing just reached the heavy windup as a heavy — every other peer plays the glint
	/// (the driving owner already played it on its own clock, <see cref="TickOwnerHeavyHold"/>).
	/// </summary>
	internal void ServerBroadcastHeavyReady()
	{
		if ( GameObject.Network is { Active: true } )
			RpcPlayHeavyReadyFlash();
		else if ( !IsLocalCombatDriver() )
			PlayHeavyReadyFlashLocal();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcPlayHeavyReadyFlash()
	{
		if ( IsLocalCombatDriver() )
			return;

		PlayHeavyReadyFlashLocal();
	}

	void PlayHeavyReadyFlashLocal()
	{
		if ( !ShowHeavyReadyFlash )
			return;

		if ( ResolveSwingVfx() is not { } vfx )
			return;
		vfx.FlashColor = Color.White;   // a feral's tell glint shares the glint, in its own colour (PlayerCombat.CombatFeel.cs)
		vfx.StartFlash( HeavyReadyFlashSeconds, Time.Now );
	}

	/// <summary>Every rendered frame (<see cref="PlayerAnimation"/>, after the weapon is placed): the glint rides the held weapon.</summary>
	internal void FeedHeavyFlashBlade( Vector3 heel, Vector3 tip )
	{
		if ( _swingVfx is { WantsFlashBlade: true } vfx )
			vfx.SetFlashBlade( heel, tip );
	}

	internal bool WantsHeavyFlashBlade => _swingVfx is { WantsFlashBlade: true };

	/// <summary>Host: a block landed on this pawn - every peer plays the streaks off its guard.</summary>
	/// <param name="meetPush">World offset that carries the guarding weapon to the contact (zero = none; <see cref="PlayerAnimation.StartGuardMeet"/>).</param>
	/// <param name="kind">The host's read of the exchange (the colour), carried so no peer re-reads a flag that may have cleared.</param>
	void ServerBroadcastBlockSparks( Vector3 hitWorld, Vector3 meetPush, CombatSparkKind kind )
	{
		if ( GameObject.Network is { Active: true } )
			RpcPlayBlockSparks( hitWorld, meetPush, kind );
		else
			PlayBlockSparksLocal( hitWorld, meetPush, kind );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcPlayBlockSparks( Vector3 hitWorld, Vector3 meetPush, CombatSparkKind kind ) => PlayBlockSparksLocal( hitWorld, meetPush, kind );

	/// <summary>Host: this pawn's riposte landed - every peer plays a green burst where the blade struck.</summary>
	internal void ServerBroadcastRiposteHitSparks( Vector3 hitWorld )
	{
		if ( GameObject.Network is { Active: true } )
			RpcPlayRiposteHitSparks( hitWorld );
		else
			PlayRiposteHitSparksLocal( hitWorld );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcPlayRiposteHitSparks( Vector3 hitWorld ) => PlayRiposteHitSparksLocal( hitWorld );

	void PlayRiposteHitSparksLocal( Vector3 hitWorld )
	{
		NoteSparksPlayed( CombatSparkKind.Riposte );
		if ( !ShowBlockSparks || ResolveSwingVfx() is not { } vfx )
			return;

		// Back toward the striker, off the struck body.
		var normal = (WorldPosition - hitWorld).WithZ( 0f );
		normal = normal.LengthSquared > 1e-4f ? normal.Normal : -WorldRotation.Forward;
		vfx.AddSparks( hitWorld, normal, Math.Clamp( BlockSparkCount, 1, 8 ), MathF.Max( 0.1f, BlockSparkLengthMeters ) * GetPawnUnitsPerMeter(),
			0.22f, Time.Now, RiposteSparkColor );
	}

	void PlayBlockSparksLocal( Vector3 hitWorld, Vector3 meetPush, CombatSparkKind kind )
	{
		NoteSparksPlayed( kind );
		// The sword reaches out to the contact.
		if ( Components.Get<PlayerAnimation>() is { IsValid: true } meetAnim )
			meetAnim.StartGuardMeet( meetPush );

		if ( !ShowBlockSparks )
			return;

		var vfx = ResolveSwingVfx();
		if ( vfx is null )
			return;

		var center = hitWorld;
		var normal = (hitWorld - WorldPosition).WithZ( 0f );
		normal = normal.LengthSquared > 1e-4f ? normal.Normal : WorldRotation.Forward;

		// The streaks leave the contact point.
		var controller = Components.Get<PlayerController>();
		var unitsPerMeter = (controller is { IsValid: true } ? MathF.Max( 24f, controller.BodyHeight ) : 72f) / 1.8f;
		vfx.AddSparks( center, normal, Math.Clamp( BlockSparkCount, 1, 8 ), MathF.Max( 0.1f, BlockSparkLengthMeters ) * unitsPerMeter, 0.22f, Time.Now,
			SparkColorFor( kind ) );
	}

	protected override void OnDestroy()
	{
		_swingVfx?.Delete();
		_swingVfx = null;
		base.OnDestroy();
	}
}
