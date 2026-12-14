using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Hammer-placed jaw trap: the foot trap (<c>trap_small</c>, small game - players, foxes) and the bear trap
/// (<c>trap_large</c>, anything up to a bear) in <c>data/build_pieces.json</c>. It is placed shut; someone holds E
/// while the prompt's bar fills (<see cref="SetHoldSeconds"/>) to pry the jaws open and set it. Set, it watches its
/// trigger volume on the host at a low poll rate; the first creature whose <see cref="TrapSize"/> fits the
/// [<see cref="MinCatchSize"/>, <see cref="MaxCatchSize"/>] band gets the <c>snared</c> status - players for
/// <see cref="PlayerHoldSeconds"/>, animals and enemies for <see cref="EntityHoldSeconds"/> - and the jaws shut on it.
/// A tap of E springs a set trap shut (disarm); someone other than the victim holds E to open it on a catch.
/// Whoever sets it is ignored until they step off.
/// <para>
/// The hold itself is the status (<see cref="StatusEffectCatalog.SnaredId"/>): the trap only applies it, polls it, and
/// removes it when opened. The snap is the status's start sound, shared with the bola.
/// </para>
/// </summary>
[Title( "Bear Trap" )]
public sealed class BearTrap : Component, IWorldSaveState
{
	/// <summary>Polls of the trigger volume (set) or the victim's snare (holding) per second — a trap is not a hot path.</summary>
	const float PollHz = 10f;

	/// <summary>A held victim this far (m) from the trap has been teleported / respawned — let go.</summary>
	const float VictimLostDistanceMeters = 2.5f;

	static readonly List<BearTrap> Active = new();

	[Property, Group( "Trap" ), Title( "Smallest creature it holds" )]
	public TrapSize MinCatchSize { get; set; } = TrapSize.Small;

	[Property, Group( "Trap" ), Title( "Largest creature it holds" )]
	public TrapSize MaxCatchSize { get; set; } = TrapSize.Small;

	[Property, Group( "Trap" ), Title( "Player hold (seconds)" ), Range( 0.5f, 30f )]
	public float PlayerHoldSeconds { get; set; } = 5f;

	[Property, Group( "Trap" ), Title( "Animal / enemy hold (seconds)" ), Range( 0.5f, 60f )]
	public float EntityHoldSeconds { get; set; } = 10f;

	/// <summary>Bite on the way in. 0 = the trap only holds.</summary>
	[Property, Group( "Trap" ), Title( "Damage on catch" ), Range( 0f, 100f )]
	public float CatchDamage { get; set; }

	[Property, Group( "Trap" ), Title( "Use reach (m)" ), Range( 1f, 8f )]
	public float UseReachMeters { get; set; } = 3f;

	/// <summary>How long E is held (the prompt's bar) to pry the jaws open: to set the trap, or to free someone caught in it.</summary>
	[Property, Group( "Trap" ), Title( "Hold E to open (seconds)" ), Range( 0.2f, 10f )]
	public float SetHoldSeconds { get; set; } = 1.5f;

	[Property, Group( "Debug" ), Title( "Log trap" )]
	public bool LogTrap { get; set; }

	/// <summary>Host → everyone: set, waiting for a foot.</summary>
	[Sync] public bool IsArmed { get; private set; }

	/// <summary>Host → everyone: jaws closed on a victim.</summary>
	[Sync] public bool IsHolding { get; private set; }

	/// <summary>Host → everyone: the held victim's root (empty when none) — the victim cannot open the trap on themselves.</summary>
	[Sync] public Guid VictimId { get; private set; }

	public static IReadOnlyList<BearTrap> All => Active;

	public bool HasHostAuthority =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	/// <summary>Whether <paramref name="user"/>'s E is a hold (the bar fills): setting a shut trap, opening one on someone else. Disarming is a tap.</summary>
	public bool NeedsHold( GameObject user ) => IsHolding ? CanOpen( user ) : !IsArmed;

	/// <summary>The victim cannot open the trap on themselves; that is what the hold is for.</summary>
	public bool CanOpen( GameObject user ) => IsHolding && (user is null || !user.IsValid() || user.Id != VictimId);

	/// <summary>HUD prompt for <paramref name="viewer"/>: "Hold to Set Trap" / "Disarm Trap" / "Hold to Open Trap", or the victim's own line.</summary>
	public string PromptTextFor( GameObject viewer ) =>
		IsHolding ? (CanOpen( viewer ) ? "Hold to Open Trap" : "Snared - someone else can open it") : IsArmed ? "Disarm Trap" : "Hold to Set Trap";

	/// <summary>The jaw children (<c>JawA</c>, <c>JawB</c>: one mesh, the second yawed 180 deg) lie flat open while set
	/// and swing up about their local X to meet while shut (disarmed or holding). Blender/scripts/create_build_props.py.</summary>
	const float JawShutDegrees = 84f;
	const float JawSnapDegreesPerSecond = 1400f;   // sprung: as good as instant
	const float JawOpenDegreesPerSecond = 240f;    // opened by hand to set it or to free a victim

	Collider _trigger;
	readonly List<(GameObject Jaw, Rotation Open)> _jaws = new();
	float _jawDegrees = -1f;

	// Host state
	double _nextPollAt;
	GameObject _victimRoot;
	readonly HashSet<Guid> _ignoreWhileTouching = new();
	readonly List<Guid> _scratchIds = new();
	/// <summary>First poll after setting only records who is already on the plate — a fresh trigger's Touching list is empty on the set frame.</summary>
	bool _seedIgnoreOnNextPoll;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !Active.Contains( this ) )
			Active.Add( this );
	}

	protected override void OnDisabled()
	{
		Active.Remove( this );
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		Active.Remove( this );
		if ( HasHostAuthority && IsHolding )
			HostRelease( "trap destroyed" );
		base.OnDestroy();
	}

	protected override void OnStart()
	{
		base.OnStart();
		_trigger = FindTrigger();
		FindJaws();

		if ( Components.Get<BuildPiece>() is { IsPreviewGhost: true } )
			return;

		// A freshly built trap sits shut (disarmed): someone holds E to pry it open and set it.
		if ( HasHostAuthority && _trigger is null )
			Log.Warning( $"[BearTrap] {GameObject.Name}: no trigger collider under this object — author a BoxCollider child with Is Trigger on the trap prefab." );

		TickJaws( snap: true );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		TickJaws( snap: false );

		if ( !HasHostAuthority || Components.Get<BuildPiece>() is { IsPreviewGhost: true } )
			return;

		if ( (!IsArmed && !IsHolding) || Time.NowDouble < _nextPollAt )
			return;

		_nextPollAt = Time.NowDouble + 1.0 / PollHz;
		if ( IsHolding )
			PollHold();
		else
			PollForVictim();
	}

	// ------------------------------------------------------------------
	// Set / disarm / open (host)
	// ------------------------------------------------------------------

	/// <summary>World save (<see cref="WorldBaseSave"/>): armed or open. A creature held in it is not kept (it is part of the creature save).</summary>
	public void HostWriteSave( Dictionary<string, string> state )
	{
		state["trap.armed"] = SaveState.Of( IsArmed );
	}

	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( SaveState.GetBool( state, "trap.armed", false ) )
			HostSetArmed( true, null );
	}

	/// <summary>Host: set (jaws pried open) or disarm (sprung shut, with the snap). Ignored while holding — use <see cref="HostOpen"/> for that.</summary>
	public bool HostSetArmed( bool armed, GameObject by )
	{
		if ( !HasHostAuthority || IsHolding )
			return false;

		if ( IsArmed == armed )
			return false;

		IsArmed = armed;
		_ignoreWhileTouching.Clear();

		if ( armed )
		{
			// Whoever is standing on the plate right now (usually the one setting it) is not a catch
			// until they step off and back on. The plate is read on the first poll, not here — a
			// just-placed trigger has nothing in Touching yet.
			if ( by.IsValid() )
				_ignoreWhileTouching.Add( by.Id );

			_seedIgnoreOnNextPoll = true;
			_nextPollAt = Time.NowDouble + 1.0 / PollHz;
		}
		else
		{
			PlaySnap();
		}

		if ( LogTrap )
			Log.Info( $"[BearTrap] {GameObject.Name}: {(armed ? "set" : "disarmed")}{(by.IsValid() ? $" by {by.Name}" : string.Empty)}" );

		return true;
	}

	/// <summary>Host: someone pried the jaws open — the victim's snare ends now, the trap stays shut.</summary>
	public bool HostOpen( GameObject by )
	{
		if ( !HasHostAuthority || !IsHolding || !CanOpen( by ) )
			return false;

		HostRelease( by.IsValid() ? $"opened by {by.Name}" : "opened" );
		return true;
	}

	/// <summary>
	/// Host: E on the trap — set it when shut, disarm it when set, open it when holding. Whether a hold action was
	/// really held is checked once by the caller (<see cref="PlayerInventoryInteraction"/>'s host RPC).
	/// </summary>
	public void HostUse( GameObject user )
	{
		if ( !HasHostAuthority )
			return;

		if ( IsHolding )
		{
			HostOpen( user );
			return;
		}

		HostSetArmed( !IsArmed, user );
	}

	public bool IsWithinUseReach( GameObject user )
	{
		if ( user is null || !user.IsValid() )
			return false;

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, UseReachMeters ) ) + 48f;
		return (user.WorldPosition - GameObject.WorldPosition).LengthSquared <= reach * reach;
	}

	// ------------------------------------------------------------------
	// Catch / hold / release (host)
	// ------------------------------------------------------------------

	void PollForVictim()
	{
		_trigger ??= FindTrigger();
		if ( _trigger is null || !_trigger.IsValid() || !_trigger.Enabled )
			return;

		_scratchIds.Clear();
		GameObject catchRoot = null;
		var catchIsPlayer = false;
		TrapSize catchSize = TrapSize.None;

		foreach ( var other in _trigger.Touching )
		{
			if ( other is null || !other.GameObject.IsValid() )
				continue;

			if ( !TryResolveVictimRoot( other.GameObject, out var root, out var isPlayer, out var size ) )
				continue;

			_scratchIds.Add( root.Id );
			if ( catchRoot is not null || _ignoreWhileTouching.Contains( root.Id ) )
				continue;

			if ( !FitsBand( size ) )
				continue;

			catchRoot = root;
			catchIsPlayer = isPlayer;
			catchSize = size;
		}

		if ( _seedIgnoreOnNextPoll )
		{
			_seedIgnoreOnNextPoll = false;
			foreach ( var id in _scratchIds )
				_ignoreWhileTouching.Add( id );
			return;
		}

		// Anyone the trap was ignoring who has stepped off is fair game again.
		if ( _ignoreWhileTouching.Count > 0 )
			_ignoreWhileTouching.RemoveWhere( id => !_scratchIds.Contains( id ) );

		if ( catchRoot is not null )
			HostCatch( catchRoot, catchIsPlayer, catchSize );
	}

	bool FitsBand( TrapSize size ) =>
		size != TrapSize.None && size >= MinCatchSize && size <= MaxCatchSize;

	void HostCatch( GameObject root, bool isPlayer, TrapSize size )
	{
		var hold = Math.Max( 0.1f, isPlayer ? PlayerHoldSeconds : EntityHoldSeconds );
		IsArmed = false;
		_ignoreWhileTouching.Clear();

		// The status is the hold (Heat Breaker halves it there) and its start sound is the snap. A body that cannot
		// take statuses just springs the jaws.
		if ( !StatusEffects.HostApply( root, StatusEffectCatalog.SnaredId, this, hold ) )
		{
			PlaySnap();
			return;
		}

		_victimRoot = root;
		VictimId = root.Id;
		IsHolding = true;

		if ( LogTrap )
			Log.Info( $"[BearTrap] {GameObject.Name}: caught {root.Name} ({size}) for {hold:0.#}s" );

		if ( CatchDamage > 0f )
			ApplyCatchDamage( root, isPlayer );
	}

	/// <summary>Host, at the poll rate: the jaws stay shut on the victim while the snare runs and let go when it ends.</summary>
	void PollHold()
	{
		if ( !_victimRoot.IsValid() )
		{
			HostRelease( "victim gone" );
			return;
		}

		if ( !StatusEffects.Has( _victimRoot, StatusEffectCatalog.SnaredId ) )
		{
			HostRelease( "snare ended" );
			return;
		}

		var lost = TerrainWorldUnits.MetersToEngine( VictimLostDistanceMeters );
		if ( (_victimRoot.WorldPosition - GameObject.WorldPosition).WithZ( 0f ).LengthSquared > lost * lost )
			HostRelease( "victim left" );
	}

	/// <summary>Host: let go of the victim — its snare ends here if it has not already. The jaws stay shut (disarmed).</summary>
	void HostRelease( string reason )
	{
		if ( _victimRoot.IsValid() )
		{
			StatusEffects.HostRemove( _victimRoot, StatusEffectCatalog.SnaredId );
			if ( LogTrap )
				Log.Info( $"[BearTrap] {GameObject.Name}: released {_victimRoot.Name} ({reason})" );
		}

		_victimRoot = null;
		VictimId = Guid.Empty;
		IsHolding = false;
		IsArmed = false;
	}

	/// <summary>The jaws springing shut with nobody in them (disarmed, or a body the snare refused): the snare's own snap.</summary>
	void PlaySnap()
	{
		if ( GameObject.Network is { Active: true } )
			RpcPlaySnap();
		else
			PlaySnapLocal();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcPlaySnap() => PlaySnapLocal();

	void PlaySnapLocal()
	{
		if ( !StatusEffectCatalog.TryGet( StatusEffectCatalog.SnaredId, out var snare ) || string.IsNullOrWhiteSpace( snare.ApplySound ) )
			return;

		var evt = ResourceLibrary.Get<SoundEvent>( snare.ApplySound );
		if ( evt is not null )
			Sound.Play( evt, GameObject.WorldPosition + Vector3.Up * 4f );
	}

	void ApplyCatchDamage( GameObject root, bool isPlayer )
	{
		var amount = Math.Abs( CatchDamage );
		if ( isPlayer )
		{
			var vitals = root.Components.Get<PlayerVitals>();
			if ( vitals is null )
				return;

			var auth = VitalsAuthority.Instance;
			if ( auth is not null )
				auth.TryApplyDeltas( root, -amount, 0f, vitals, damageSource: this );
			else if ( !root.IsProxy )
				vitals.RequestVitalsDelta( -amount, 0f );
			return;
		}

		root.Components.Get<EntityVitals>()?.ApplyDamage( amount, this );
	}

	// ------------------------------------------------------------------
	// Victim resolution
	// ------------------------------------------------------------------

	/// <summary>Walks up from a hit object to the creature root: entities by <see cref="EntityLocomotion"/>, players by <see cref="PlayerMovement"/>; the bola shares it.</summary>
	internal static bool TryResolveVictimRoot( GameObject start, out GameObject root, out bool isPlayer, out TrapSize size )
	{
		root = null;
		isPlayer = false;
		size = TrapSize.None;

		for ( var go = start; go.IsValid(); go = go.Parent )
		{
			if ( go.Components.Get<EntityLocomotion>() is not null )
			{
				root = go;
				size = ResolveEntityTrapSize( go );
				return true;
			}

			if ( go.Components.Get<PlayerMovement>() is not null )
			{
				root = go;
				isPlayer = true;
				size = TrapSize.Small;
				return true;
			}
		}

		return false;
	}

	static TrapSize ResolveEntityTrapSize( GameObject root )
	{
		var animal = root.Components.Get<AnimalBrain>();
		if ( animal is not null )
			return animal.TrapSize;

		var vitals = root.Components.Get<EntityVitals>();
		if ( vitals is not null )
			return EntityArchetype.Get( vitals.EnemyType ).TrapSize;

		return TrapSize.None;
	}

	Collider FindTrigger()
	{
		foreach ( var collider in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( collider is not null && collider.IsTrigger )
				return collider;
		}

		return null;
	}

	// ------------------------------------------------------------------
	// Visual (every machine)
	// ------------------------------------------------------------------

	void FindJaws()
	{
		_jaws.Clear();
		foreach ( var child in GameObject.Children )
		{
			if ( child.IsValid() && child.Name.StartsWith( "Jaw", StringComparison.Ordinal ) )
				_jaws.Add( (child, child.LocalRotation) );
		}
	}

	/// <summary>Open while set (and on the placement ghost), shut otherwise; springs shut fast, opens slowly.</summary>
	void TickJaws( bool snap )
	{
		if ( _jaws.Count == 0 )
			return;

		var ghost = Components.Get<BuildPiece>() is { IsPreviewGhost: true };
		var target = ghost || ( IsArmed && !IsHolding ) ? 0f : JawShutDegrees;
		if ( !snap && _jawDegrees == target )
			return;

		var rate = target > _jawDegrees ? JawSnapDegreesPerSecond : JawOpenDegreesPerSecond;
		_jawDegrees = snap || _jawDegrees < 0f ? target : _jawDegrees.Approach( target, rate * Time.Delta );
		var swing = Rotation.FromAxis( Vector3.Forward, _jawDegrees );
		foreach ( var (jaw, open) in _jaws )
		{
			if ( jaw.IsValid() )
				jaw.LocalRotation = open * swing;
		}
	}

	// ------------------------------------------------------------------
	// Focus (owner)
	// ------------------------------------------------------------------

	public static bool TryFindFocusedTrap( GameObject viewer, float reachMeters, out BearTrap trap )
	{
		trap = null;
		if ( viewer is null || !viewer.IsValid() )
			return false;

		if ( !BuildViewCamera.TryGetViewRay( viewer, out var origin, out var direction ) )
			return false;

		var scene = viewer.Scene.IsValid() ? viewer.Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return false;

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, reachMeters ) );
		var tr = scene.Trace.Ray( origin, origin + direction * reach )
			.IgnoreGameObjectHierarchy( viewer )
			.Run();

		if ( !tr.Hit || !tr.GameObject.IsValid() )
			return false;

		for ( var go = tr.GameObject; go.IsValid(); go = go.Parent )
		{
			var t = go.Components.Get<BearTrap>();
			if ( t is not null && t.Enabled && go.Components.Get<BuildPiece>() is not { IsPreviewGhost: true } )
			{
				trap = t;
				return true;
			}
		}

		return false;
	}
}
