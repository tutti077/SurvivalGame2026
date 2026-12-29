using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The downed state. Mark 2026-12-28: "Can you make it so that when players run out of health they are downed into a
/// crawling state, and they either can die by waiting out the 60s timer, or by forcing death. They can also be revived if
/// teammates have certain augments and carried if players have others." and "add a setting so that during playtests they
/// get downed when they reach 0 health, that should be the standard setting in full release mode btw" (Settings &gt; Dev
/// tools &gt; Downed state, <see cref="DevToolsSettings.DownedState"/>: on by default, forced on by playtest mode).
/// <list type="bullet">
/// <item>The host decides everything. A delta that takes health to 0 asks <see cref="HostTryEnterDowned"/>
/// (<see cref="VitalsAuthority.TryApplyDeltas"/>): with the setting on, outside an arena match, the pawn is downed with
/// health held at 0 instead of the death respawn. Heals and regen do nothing while downed.</item>
/// <item>The bleed-out clock (<see cref="DownedTuning.BleedOutSeconds"/>, 60 s) runs on the host, also while carried, and
/// holds while a teammate revives. At 0 the pawn dies: the normal death (loot bag, death screen, respawn) plus its corpse.
/// Hold <see cref="GiveUpAction"/> (default F) <see cref="DownedTuning.GiveUpHoldSeconds"/> to die now.</item>
/// <item>Hurt again while downed: dead after <see cref="DownedTuning.HitsToKill"/> hits from something else, or at once
/// from one over <see cref="DownedTuning.KillDamage"/> (<see cref="HostDownedTakeDamage"/>). Status ticks and self damage
/// only count past the kill damage.</item>
/// <item>Ferals keep after a downed player for <see cref="DownedTuning.FeralInterestSeconds"/>, then leave them
/// (<see cref="HostFeralsLostInterest"/>, read by <c>EntityBrain.IsValidPlayerTarget</c>).</item>
/// <item>Revive: a teammate whose augments allow it (<see cref="PlayerAugments.CanReviveDowned"/>) holds Use on them for
/// <see cref="DownedTuning.ReviveHoldSeconds"/>; they stand up with <see cref="DownedTuning.ReviveHealthShare"/> of
/// their max health. Carry: one with <see cref="PlayerAugments.CanCarryDowned"/> holds Use
/// <see cref="DownedTuning.CarryPickupHoldSeconds"/> to shoulder them (PlayerMovement.Downed.cs moves both), Use again
/// puts them down. The helper's prompt and hold are <c>PlayerInventoryInteraction.Downed.cs</c>; the HUD is
/// <see cref="DownedHud"/>.</item>
/// <item>Synced from the host: <see cref="IsDowned"/>, <see cref="DownedSecondsLeft"/>, <see cref="ReviverId"/> /
/// <see cref="ReviveProgress"/>, <see cref="CarriedById"/> / <see cref="CarryingId"/>. A downed player who leaves is
/// saved downed and comes back downed with a fresh clock (<see cref="PlayerCharacterState.Downed"/>).</item>
/// </list>
/// Console (host): <c>downed_self</c>, <c>revive_self</c> (optionally a player number / name, as <c>player_god</c>).
/// </summary>
public sealed partial class PlayerVitals
{
	/// <summary>Hold to give up and die now while downed (Controls, Interact group; default F).</summary>
	public const string GiveUpAction = "GiveUp";

	/// <summary>Every peer: at 0 health, waiting to be revived or to bleed out.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsDowned { get; private set; }

	/// <summary>Every peer: bleed-out seconds left as the host last wrote them (every quarter second).</summary>
	[Sync( SyncFlags.FromHost )] public float DownedSecondsLeft { get; private set; }

	/// <summary>Every peer: the teammate reviving this downed player now (their pawn root id), or empty.</summary>
	[Sync( SyncFlags.FromHost )] public Guid ReviverId { get; private set; }

	/// <summary>Every peer: 0..1 of the revive under way.</summary>
	[Sync( SyncFlags.FromHost )] public float ReviveProgress { get; private set; }

	/// <summary>Every peer: the pawn carrying this downed player (root id), or empty.</summary>
	[Sync( SyncFlags.FromHost )] public Guid CarriedById { get; private set; }

	/// <summary>Every peer: the downed player this pawn carries (root id), or empty.</summary>
	[Sync( SyncFlags.FromHost )] public Guid CarryingId { get; private set; }

	public bool IsCarried => CarriedById != Guid.Empty;
	public bool IsCarrying => CarryingId != Guid.Empty;

	/// <summary>This machine's own pawn is downed / carries someone (the input gate reads these, <see cref="DownedInputGate"/>).</summary>
	internal static bool LocalDowned { get; private set; }
	internal static bool LocalCarrying { get; private set; }
	internal static double LocalFlagsAt { get; private set; } = double.NegativeInfinity;

	// ── host state ──────────────────────────────────────────────────────────────────────────

	double _hostDownedAt = double.NegativeInfinity;
	float _hostBleedLeft;
	int _hostDownedHits;
	bool _hostDownedDeathPending;
	string _hostDownedDeathWhy;
	float _hostReviveElapsed;
	/// <summary>Set around a status effect tick (<see cref="HostApplyStatusDamage"/>): a tick is not a hit.</summary>
	bool _hostInStatusTick;

	// ── owner state ─────────────────────────────────────────────────────────────────────────

	float _ownerGiveUpHeld;
	bool _ownerGiveUpSent;

	/// <summary>Owner: 0..1 of the give-up hold (the HUD's bar).</summary>
	public float OwnerGiveUpProgress =>
		IsDowned ? Math.Clamp( _ownerGiveUpHeld / Math.Max( 0.1f, DownedTuning.Current.GiveUpHoldSeconds ), 0f, 1f ) : 0f;

	static float Meters( float m ) => TerrainWorldUnits.MetersToEngine( m );

	static PlayerVitals FindPawnVitals( Scene scene, Guid id ) =>
		id == Guid.Empty || scene is null ? null : scene.Directory.FindByGuid( id )?.Components.Get<PlayerVitals>();

	/// <summary>The pawn carrying this one, on this machine (null when not carried or not streamed in).</summary>
	public PlayerVitals Carrier => FindPawnVitals( Scene, CarriedById );

	/// <summary>The downed pawn this one carries, on this machine.</summary>
	public PlayerVitals CarriedPlayer => FindPawnVitals( Scene, CarryingId );

	/// <summary>Host: ferals have had their few seconds on this downed player and look for someone else.</summary>
	public bool HostFeralsLostInterest =>
		IsDowned && Time.NowDouble - _hostDownedAt >= Math.Max( 0f, DownedTuning.Current.FeralInterestSeconds );

	// ── host: going down ────────────────────────────────────────────────────────────────────

	/// <summary>
	/// Host, from <see cref="VitalsAuthority.TryApplyDeltas"/> when a delta took health to 0: downed instead of dead when the
	/// setting is on and the pawn is not in an arena match (the arena keeps its own deaths). True = downed, no death.
	/// </summary>
	internal bool HostTryEnterDowned( Component source )
	{
		if ( !IsHostOrOffline )
			return false;
		if ( IsDowned )
			return true;
		if ( !DevToolsSettings.DownedState || ArenaSession.HostIsInMatch( GameObject ) )
			return false;

		HostBeginDowned();
		return true;
	}

	/// <summary>Host: down this pawn from any health (dev <c>downed_self</c>, a downed player back from a save).</summary>
	public bool HostForceDowned()
	{
		if ( !IsHostOrOffline || IsDowned )
			return false;

		HostBeginDowned();
		if ( VitalsAuthority.Instance is { } auth )
			auth.HostForceHealth( this, 0f );
		else
			ApplyLocalSnapshot( new VitalsSnapshot( 0f, CurrentHealthMax, CurrentStamina, CurrentStaminaMax ), allowDeathRespawn: false );
		return true;
	}

	void HostBeginDowned()
	{
		var tuning = DownedTuning.Current;
		IsDowned = true;
		_hostDownedAt = Time.NowDouble;
		_hostBleedLeft = Math.Max( 1f, tuning.BleedOutSeconds );
		DownedSecondsLeft = _hostBleedLeft;
		_hostDownedHits = 0;
		_hostDownedDeathPending = false;
		_hostDownedDeathWhy = null;
		_hostReviveElapsed = 0f;
		ReviverId = Guid.Empty;
		ReviveProgress = 0f;

		// Nothing to hold on to: out of a seat or a bed, the guard down, and whoever they carried is put down.
		HostDropCarried();
		Vehicle.HostEjectIfSeated( GameObject );
		Components.Get<PlayerMovement>()?.HostLeaveBed();
		Components.Get<PlayerCombat>()?.HostBreakGuard();

		if ( LogDamageAppliedToConsole )
			Log.Info( $"[Downed] {GameObject.Name} is downed ({_hostBleedLeft:0} s to bleed out)" );
	}

	// ── host: hurt while down, dying ────────────────────────────────────────────────────────

	/// <summary>
	/// Host, from <see cref="VitalsAuthority.TryApplyDeltas"/>: <paramref name="amount"/> damage reached a downed pawn. One
	/// over the kill damage kills; otherwise a hit from something other than the pawn itself (a creature, a player, a trap)
	/// counts, status ticks and self damage do not. The death runs once the delta is written
	/// (<see cref="HostRunPendingDownedDeath"/>).
	/// </summary>
	internal void HostDownedTakeDamage( float amount, Component source )
	{
		if ( !IsHostOrOffline || !IsDowned || amount <= 1e-3f || _hostDownedDeathPending )
			return;

		var tuning = DownedTuning.Current;
		if ( amount > tuning.KillDamage )
		{
			HostQueueDownedDeath( "a heavy hit while downed" );
			return;
		}

		var fromSelf = source is null || !source.IsValid() || source.GameObject is not { } sourceGo || !sourceGo.IsValid()
		               || sourceGo == GameObject || sourceGo.Root == GameObject;
		if ( fromSelf || _hostInStatusTick )
			return;

		_hostDownedHits++;
		if ( _hostDownedHits >= Math.Max( 1, tuning.HitsToKill ) )
			HostQueueDownedDeath( $"{_hostDownedHits} hits while downed" );
	}

	void HostQueueDownedDeath( string why )
	{
		_hostDownedDeathPending = true;
		_hostDownedDeathWhy = why;
	}

	/// <summary>Host: a death queued by <see cref="HostDownedTakeDamage"/> or the give-up runs now.</summary>
	internal void HostRunPendingDownedDeath()
	{
		if ( !_hostDownedDeathPending )
			return;

		_hostDownedDeathPending = false;
		HostDieFromDowned( _hostDownedDeathWhy ?? "downed" );
	}

	void HostDieFromDowned( string why )
	{
		if ( !IsHostOrOffline || !IsDowned )
			return;

		if ( LogDamageAppliedToConsole )
			Log.Info( $"[Downed] {GameObject.Name} dies ({why})" );

		HostClearDownedState();
		// The death respawn wants 0 health, which a downed pawn already has; make sure of it.
		if ( CurrentHealth > 0.001f && VitalsAuthority.Instance is { } auth )
			auth.HostForceHealth( this, 0f );
		PlaytestLog.HostPlayerDied( this );
		HostExecuteDeathRespawnIfDead();
	}

	/// <summary>Host: back to normal (dead or revived): the clock, the reviver and any carry are cleared.</summary>
	void HostClearDownedState()
	{
		if ( !IsHostOrOffline )
			return;

		IsDowned = false;
		DownedSecondsLeft = 0f;
		ReviverId = Guid.Empty;
		ReviveProgress = 0f;
		_hostReviveElapsed = 0f;
		_hostDownedHits = 0;
		_hostDownedDeathPending = false;

		if ( IsCarried )
		{
			if ( Carrier is { } carrier && carrier.CarryingId == GameObject.Id )
				carrier.CarryingId = Guid.Empty;
			CarriedById = Guid.Empty;
		}
	}

	/// <summary>Host: this pawn puts down whoever it carries (they stay downed where the carrier stands).</summary>
	void HostDropCarried()
	{
		if ( !IsHostOrOffline || !IsCarrying )
			return;

		if ( CarriedPlayer is { } carried && carried.CarriedById == GameObject.Id )
			carried.CarriedById = Guid.Empty;
		CarryingId = Guid.Empty;
	}

	void HostRevive( PlayerVitals reviver )
	{
		var share = Math.Clamp( DownedTuning.Current.ReviveHealthShare, 0.01f, 1f );
		HostClearDownedState();
		var health = Math.Max( 1f, CurrentHealthMax * share );
		if ( VitalsAuthority.Instance is { } auth )
			auth.HostSetPools( this, health, CurrentStamina );
		else
			ApplyLocalSnapshot( new VitalsSnapshot( health, CurrentHealthMax, CurrentStamina, CurrentStaminaMax ), allowDeathRespawn: false );

		if ( LogDamageAppliedToConsole )
			Log.Info( $"[Downed] {GameObject.Name} revived by {reviver?.GameObject.Name ?? "dev"} at {health:0} health" );
	}

	// ── every frame ─────────────────────────────────────────────────────────────────────────

	void TickDowned()
	{
		if ( IsHostOrOffline )
			TickDownedHost( Time.Delta );

		if ( IsLocalInputOwnedPawn() )
			TickDownedOwner( Time.Delta );
	}

	void TickDownedHost( float dt )
	{
		HostRunPendingDownedDeath();

		// The carrier side: drop a carry that no longer holds (they got up, died, left, someone else has them, or the
		// carrier took a seat).
		if ( IsCarrying && (CarriedPlayer is not { } carried || !carried.IsDowned || carried.CarriedById != GameObject.Id || IsDowned
		                    || Components.Get<PlayerMovement>() is { IsSeated: true }) )
			HostDropCarried();

		if ( !IsDowned )
			return;

		// A downed pawn that got its health back some other way (a dev heal, a save restore) stands up.
		if ( CurrentHealth > 0.001f )
		{
			HostClearDownedState();
			return;
		}

		if ( IsCarried && (Carrier is not { } carrier || carrier.IsDowned || carrier.CarryingId != GameObject.Id) )
			CarriedById = Guid.Empty;

		var tuning = DownedTuning.Current;
		if ( ReviverId != Guid.Empty )
		{
			var reviver = FindPawnVitals( Scene, ReviverId );
			if ( !HostMayRevive( reviver ) )
			{
				ReviverId = Guid.Empty;
				ReviveProgress = 0f;
				_hostReviveElapsed = 0f;
			}
			else
			{
				_hostReviveElapsed += dt;
				var progress = Math.Clamp( _hostReviveElapsed / Math.Max( 0.1f, tuning.ReviveHoldSeconds ), 0f, 1f );
				if ( progress >= 1f )
				{
					HostRevive( reviver );
					return;
				}

				if ( MathF.Abs( progress - ReviveProgress ) >= 0.05f )
					ReviveProgress = progress;
				// The clock holds while a teammate works on them.
				return;
			}
		}

		_hostBleedLeft -= dt;
		if ( MathF.Abs( _hostBleedLeft - DownedSecondsLeft ) >= 0.25f )
			DownedSecondsLeft = Math.Max( 0f, _hostBleedLeft );
		if ( _hostBleedLeft <= 0f )
			HostDieFromDowned( "bled out" );
	}

	void TickDownedOwner( float dt )
	{
		// Only the pawn this machine's player owns (not an ownerless test pawn the host also drives) feeds the input gate.
		if ( GameObject.Network is not { Active: true } net || net.IsOwner )
		{
			LocalDowned = IsDowned || IsCarried;
			LocalCarrying = IsCarrying;
			LocalFlagsAt = RealTime.GlobalNow;
		}

		if ( !IsDowned )
		{
			_ownerGiveUpHeld = 0f;
			_ownerGiveUpSent = false;
			return;
		}

		if ( !GameInput.Down( GiveUpAction ) )
		{
			_ownerGiveUpHeld = 0f;
			_ownerGiveUpSent = false;
			return;
		}

		_ownerGiveUpHeld += dt;
		if ( _ownerGiveUpSent || _ownerGiveUpHeld < Math.Max( 0.1f, DownedTuning.Current.GiveUpHoldSeconds ) )
			return;

		_ownerGiveUpSent = true;
		if ( IsHostOrOffline )
			HostGiveUp();
		else
			RpcHostGiveUp();
	}

	void HostGiveUp()
	{
		if ( IsDowned )
			HostDieFromDowned( "gave up" );
	}

	[Rpc.Host]
	void RpcHostGiveUp()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;
		HostGiveUp();
	}

	// ── helpers: revive and carry (called on the helper's own vitals) ───────────────────────

	/// <summary>Host: <paramref name="helper"/> can reach this downed pawn (distance with some slack for latency).</summary>
	bool HostWithinHelperReach( PlayerVitals helper, float slack )
	{
		var reach = Meters( Math.Max( 0.5f, DownedTuning.Current.ReachMeters ) ) * slack;
		return (helper.WorldPosition - WorldPosition).Length <= reach;
	}

	bool HostMayRevive( PlayerVitals reviver ) =>
		reviver is not null && reviver.IsValid() && reviver != this && !reviver.IsDowned && !reviver.IsCarried
		&& reviver.CurrentHealth > 0.001f && !IsCarried && IsDowned
		&& reviver.Components.Get<PlayerAugments>() is { CanReviveDowned: true }
		&& HostWithinHelperReach( reviver, 1.5f );

	/// <summary>Helper's owner: start (or stop) reviving <paramref name="target"/> - the host runs the clock while it holds.</summary>
	public void OwnerSetReviving( PlayerVitals target, bool holding )
	{
		if ( target is null || !target.IsValid() || !IsLocalInputOwnedPawn() )
			return;

		if ( IsHostOrOffline )
			HostSetReviving( target, holding );
		else
			RpcHostSetReviving( target.GameObject.Id, holding );
	}

	[Rpc.Host]
	void RpcHostSetReviving( Guid targetId, bool holding )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;
		HostSetReviving( FindPawnVitals( Scene, targetId ), holding );
	}

	void HostSetReviving( PlayerVitals target, bool holding )
	{
		if ( target is null || !target.IsValid() || !target.IsDowned )
			return;

		if ( !holding )
		{
			if ( target.ReviverId == GameObject.Id )
			{
				target.ReviverId = Guid.Empty;
				target.ReviveProgress = 0f;
				target._hostReviveElapsed = 0f;
			}
			return;
		}

		// One reviver at a time; the first one keeps it.
		if ( target.ReviverId != Guid.Empty && target.ReviverId != GameObject.Id )
			return;
		if ( !target.HostMayRevive( this ) )
			return;

		if ( target.ReviverId != GameObject.Id )
		{
			target.ReviverId = GameObject.Id;
			target.ReviveProgress = 0f;
			target._hostReviveElapsed = 0f;
		}
	}

	/// <summary>Helper's owner: pick <paramref name="target"/> up onto the shoulder (the hold was timed on this machine).</summary>
	public void OwnerRequestPickUp( PlayerVitals target )
	{
		if ( target is null || !target.IsValid() || !IsLocalInputOwnedPawn() )
			return;

		if ( IsHostOrOffline )
			HostPickUp( target );
		else
			RpcHostPickUp( target.GameObject.Id );
	}

	[Rpc.Host]
	void RpcHostPickUp( Guid targetId )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;
		HostPickUp( FindPawnVitals( Scene, targetId ) );
	}

	void HostPickUp( PlayerVitals target )
	{
		if ( target is null || !target.IsValid() || target == this || !target.IsDowned || target.IsCarried )
			return;
		if ( IsDowned || IsCarried || IsCarrying || CurrentHealth <= 0.001f )
			return;
		if ( Components.Get<PlayerAugments>() is not { CanCarryDowned: true } || !target.HostWithinHelperReach( this, 1.5f ) )
			return;
		if ( Components.Get<PlayerMovement>() is { IsSeated: true } )
			return;

		target.ReviverId = Guid.Empty;
		target.ReviveProgress = 0f;
		target._hostReviveElapsed = 0f;
		target.CarriedById = GameObject.Id;
		CarryingId = target.GameObject.Id;
		if ( LogDamageAppliedToConsole )
			Log.Info( $"[Downed] {GameObject.Name} picks up {target.GameObject.Name}" );
	}

	/// <summary>Helper's owner: put down whoever this pawn carries.</summary>
	public void OwnerRequestDrop()
	{
		if ( !IsLocalInputOwnedPawn() || !IsCarrying )
			return;

		if ( IsHostOrOffline )
			HostDropCarried();
		else
			RpcHostDrop();
	}

	[Rpc.Host]
	void RpcHostDrop()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;
		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller && !ConnectionIdentity.SameClient( caller, owner ) )
			return;
		HostDropCarried();
	}

	/// <summary>Host: a Revival Dart struck this downed pawn (PlayerAugments.Launchers.cs): it gets up as a held revive leaves it.</summary>
	public bool HostReviveFromDart( PlayerVitals reviver )
	{
		if ( !IsHostOrOffline || !IsDowned )
			return false;
		HostRevive( reviver );
		return true;
	}

	// ── dev ────────────────────────────────────────────────────────────────────────────────

	/// <summary>Host / dev: stand a downed pawn up as a revive would (no augment, no hold).</summary>
	public bool HostDevRevive()
	{
		if ( !IsHostOrOffline || !IsDowned )
			return false;
		HostRevive( null );
		return true;
	}

	static PlayerVitals ResolveDevTarget( string command, string who ) =>
		string.IsNullOrWhiteSpace( who ) ? DevPlayerControls.FindLocal() : DevPlayerControls.ResolveForCommand( command, who );

	/// <summary><c>downed_self</c>: down your own player now (host; <c>downed_self 2</c> downs player 2 of <c>player_list</c>).</summary>
	[ConCmd( "downed_self" )]
	public static void ConCmdDownedSelf( string who = null )
	{
		if ( !DevPlayerControls.CanUse )
		{
			Log.Warning( "[Downed] downed_self: host only." );
			return;
		}

		var target = ResolveDevTarget( "downed_self", who );
		if ( target is null )
		{
			Log.Warning( "[Downed] downed_self: no such player in the world." );
			return;
		}

		Log.Info( target.HostForceDowned()
			? $"[Downed] {target.GameObject.Name} is downed ({DownedTuning.Current.BleedOutSeconds:0} s; hold {GameInput.KeyLabel( GiveUpAction )} to give up)."
			: $"[Downed] {target.GameObject.Name}: already downed." );
	}

	/// <summary><c>revive_self</c>: stand your own downed player up (host; <c>revive_self 2</c> for player 2).</summary>
	[ConCmd( "revive_self" )]
	public static void ConCmdReviveSelf( string who = null )
	{
		if ( !DevPlayerControls.CanUse )
		{
			Log.Warning( "[Downed] revive_self: host only." );
			return;
		}

		var target = ResolveDevTarget( "revive_self", who );
		if ( target is null )
		{
			Log.Warning( "[Downed] revive_self: no such player in the world." );
			return;
		}

		Log.Info( target.HostDevRevive()
			? $"[Downed] {target.GameObject.Name} is back up."
			: $"[Downed] {target.GameObject.Name}: not downed." );
	}
}
