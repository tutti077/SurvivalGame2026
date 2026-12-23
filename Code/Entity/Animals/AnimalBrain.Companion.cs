using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Tamed companions: owner, Follow / Stay, and fighting for the owner. Mark 2026-12-23: "Can you check the taming ability? We
/// may need to develop it" - taming stopped at hearts and a name; this basic loop is the default next step.
/// <list type="bullet">
/// <item><b>Owner.</b> The player who tamed it (<see cref="HostFinishTaming"/>), kept by their save key
/// (<see cref="WorldPlayerSpawn.SaveKeyOf"/>: the host's player folder, which only that Steam id AND player id reach,
/// <see cref="PlayerIdentity"/>) and saved with the animal, so it outlives save / load and reconnects. While the owner is in
/// the world the synced <see cref="OwnerPawnId"/> is their pawn (re-found from the key every second when it is not).
/// A tame with no owner (one saved before owners were kept, or a key-less test pawn's after a reload) stays where it is
/// and the first player to command it claims it.</item>
/// <item><b>Follow</b> (the default after taming): trails the owner at <c>tameFollowMin..MaxMeters</c> (2-4 m) on the
/// navmesh, runs past <c>tameFollowRunMeters</c> (10 m), idles beside them when they stop, and is put down just behind them
/// when it is further than <c>tameFollowTeleportMeters</c> (60 m) or stuck, while no player sees it. A following animal whose
/// owner is here never goes dormant.</item>
/// <item><b>Stay</b>: keeps to the spot it was told, pottering within <c>tameStayWanderMeters</c> (2 m).</item>
/// <item><b>Fight.</b> A following tame bites creatures that hit its owner within <c>tameDefendOwnerRangeMeters</c>, and any
/// tame bites creatures that hit it - through the species' own bite (<see cref="TickAttacking"/> / <see cref="LandBite"/>),
/// never a player or another tame. It gives up once the target is dead or past <c>tameDefendGiveUpMeters</c> (20 m) and goes
/// back to its order; at <c>tameRetreatHealthFraction</c> (25 %) it stops fighting and runs to its owner. It can die like any
/// animal (its <see cref="EntityVitals"/>).</item>
/// </list>
/// Commands: R (the Reload / stow key, <c>PlayerInventoryInteraction.Animal.cs</c>) toggles Follow / Stay; tap E still pets,
/// hold E still names. Only the owner can command it. The nameplate reads "Name (Following)" / "Name (Staying)". Tuning is the
/// <c>tame*</c> block of <c>"shared"</c> in <c>data/animal_behaviors.json</c>. Host owns every decision.
/// </summary>
public sealed partial class AnimalBrain
{
	/// <summary>Host → everyone: the owner's order.</summary>
	[Sync] public AnimalTameMode TameMode { get; private set; }

	/// <summary>Host → everyone: someone owns this tame (they may be offline: <see cref="OwnerPawnId"/> is then empty).</summary>
	[Sync] public bool IsOwned { get; private set; }

	/// <summary>Host: the owner's save key (<see cref="WorldPlayerSpawn.SaveKeyOf"/>), "" when none is kept. Saved.</summary>
	public string OwnerKey => _ownerKey;

	/// <summary>Host: where a Stay order holds it. Saved.</summary>
	public Vector3 StayPoint => _stayPoint;

	public bool HasStayPoint => _hasStayPoint;

	string _ownerKey = string.Empty;
	Vector3 _stayPoint;
	bool _hasStayPoint;
	double _nextOwnerResolveAt;

	/// <summary>In <see cref="AnimalAiState.Attacking"/> for its owner (or itself), not hunting.</summary>
	bool _defending;
	/// <summary>Hurt past the retreat line: running to its owner (Following whatever the order) until it reaches them.</summary>
	bool _retreating;
	/// <summary>Hurt with no owner to run to: an ordinary flee, allowed for a tame only while this is set.</summary>
	bool _companionFleeing;

	bool _followMoving;
	bool _followRunning;
	Vector3 _followProgressPos;
	double _followProgressAt;
	double _nextTeleportTryAt;

	bool _stayWalking;
	Vector3 _stayGoal;
	double _stayNextLegAt;

	static AnimalBrainSharedData Tame => AnimalBehaviorCatalog.Shared;
	static float FollowMin => TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, Tame.TameFollowMinMeters ) );
	static float FollowMax => Math.Max( FollowMin + 20f, TerrainWorldUnits.MetersToEngine( Tame.TameFollowMaxMeters ) );
	static float FollowRun => Math.Max( FollowMax, TerrainWorldUnits.MetersToEngine( Tame.TameFollowRunMeters ) );
	static float FollowTeleport => Math.Max( FollowRun * 2f, TerrainWorldUnits.MetersToEngine( Tame.TameFollowTeleportMeters ) );
	static float StayWander => TerrainWorldUnits.MetersToEngine( Math.Clamp( Tame.TameStayWanderMeters, 0.5f, 20f ) );
	static float DefendOwnerRange => TerrainWorldUnits.MetersToEngine( Math.Max( 1f, Tame.TameDefendOwnerRangeMeters ) );
	static float DefendGiveUp => TerrainWorldUnits.MetersToEngine( Math.Max( 2f, Tame.TameDefendGiveUpMeters ) );
	static float RetreatFraction => Math.Clamp( Tame.TameRetreatHealthFraction, 0f, 0.9f );

	public string ModeLabel => TameMode == AnimalTameMode.Stay ? "Staying" : "Following";

	/// <summary>Over the head: "Rex (Following)" / "Fox (Staying)" once owned; otherwise <see cref="DisplayNameForPlate"/>.</summary>
	public string PlateLabel
	{
		get
		{
			if ( !IsTamed || !IsOwned )
				return DisplayNameForPlate;
			var name = !string.IsNullOrWhiteSpace( PetName ) ? PetName : AnimalSpeciesLabel( Species );
			return $"{name} ({ModeLabel})";
		}
	}

	/// <summary>Any machine: <paramref name="pawn"/> may give this tame an order (its owner, or anyone while nobody owns it).</summary>
	public bool CanBeCommandedBy( GameObject pawn ) =>
		IsTamed && !IsDead() && pawn.IsValid() && (!IsOwned || OwnerPawnId == pawn.Id);

	/// <summary>The interaction prompt: pet / name, plus the order key for whoever may give one.</summary>
	public string PromptTextFor( GameObject viewer, string commandAction )
	{
		var text = $"Pet {DisplayNameForPlate}  (hold: name)";
		if ( !CanBeCommandedBy( viewer ) )
			return text;
		var next = IsOwned && TameMode == AnimalTameMode.Follow ? "Stay" : "Follow";
		return $"{text}   {GameInput.KeyLabel( commandAction )}: {next}";
	}

	/// <summary>
	/// The save key a pawn is owned by ("" when its files are not kept, e.g. a scripted pawn or a second connection on one account).
	/// In a scene with no <see cref="WorldPlayerSpawn"/> (terrainTest and the other test scenes) a player pawn gets a
	/// <see cref="TestOwnerKeyPrefix"/> key instead (<see cref="TestOwnerKeyOf"/>), so ownership and R still work there.
	/// </summary>
	static string OwnerKeyOf( GameObject pawn )
	{
		var key = WorldPlayerSpawn.SaveKeyOf( pawn );
		if ( !string.IsNullOrEmpty( key ) )
			return key;
		// main.scene keeps its gated save key (Steam id AND player id): no fallback while its spawner runs.
		return WorldPlayerSpawn.Current is { } spawn && spawn.IsValid() ? string.Empty : TestOwnerKeyOf( pawn );
	}

	/// <summary>Starts every test-scene owner key; never a player folder name, so it can't match a real save key.</summary>
	const string TestOwnerKeyPrefix = "test:";

	/// <summary>
	/// A test scene's owner key for a player pawn: "test:&lt;Steam id&gt;:&lt;player id&gt;" for this machine's pawn,
	/// "test:&lt;Steam id&gt;:&lt;connection id&gt;" for a joiner's (two clients on one account stay apart); "" for a scripted
	/// pawn (an <see cref="EntityBrain"/> on it) or no pawn. Mark 2026-12-23 PC test: a fox tamed with <c>tame_nearest</c> in
	/// terrainTest had owner key '' (<see cref="WorldPlayerSpawn.SaveKeyOf"/> is null without the world's spawner).
	/// </summary>
	static string TestOwnerKeyOf( GameObject pawn )
	{
		if ( !pawn.IsValid() || pawn.Components.Get<PlayerVitals>() is null || pawn.Components.Get<EntityBrain>() is not null )
			return string.Empty;

		var owner = pawn.Network.Owner;
		var local = Connection.Local;
		if ( !pawn.IsProxy && (owner is null || (local is not null && owner.Id == local.Id)) )
		{
			var steam = local?.SteamId.ValueUnsigned ?? 0UL;
			return $"{TestOwnerKeyPrefix}{steam}:{PlayerIdentity.LocalPlayerId}";
		}

		return owner is not null ? $"{TestOwnerKeyPrefix}{owner.SteamId.ValueUnsigned}:{owner.Id:N}" : string.Empty;
	}

	/// <summary>Host: the pawn in <paramref name="scene"/> whose test-scene owner key is <paramref name="key"/>, else null.</summary>
	static GameObject PawnOfTestOwnerKey( Scene scene, string key )
	{
		if ( scene is null || !scene.IsValid() || string.IsNullOrEmpty( key ) )
			return null;
		foreach ( var pv in scene.GetAllComponents<PlayerVitals>() )
		{
			var go = pv?.GameObject;
			if ( go.IsValid() && string.Equals( TestOwnerKeyOf( go ), key, StringComparison.Ordinal ) )
				return go;
		}
		return null;
	}

	/// <summary>Host: <paramref name="pawn"/> is this tame's owner (same pawn this session, or the same saved player).</summary>
	public bool IsOwnedBy( GameObject pawn )
	{
		if ( !pawn.IsValid() || !IsOwned )
			return false;
		if ( OwnerPawnId != Guid.Empty && OwnerPawnId == pawn.Id )
			return true;
		return _ownerKey.Length > 0 && string.Equals( _ownerKey, OwnerKeyOf( pawn ), StringComparison.Ordinal );
	}

	void HostSetOwner( GameObject pawn )
	{
		OwnerPawnId = pawn.IsValid() ? pawn.Id : Guid.Empty;
		_ownerKey = pawn.IsValid() ? OwnerKeyOf( pawn ) : string.Empty;
		IsOwned = pawn.IsValid();
	}

	/// <summary>
	/// Host, R from a player (<c>PlayerInventoryInteraction.Animal.cs</c>): toggle Follow / Stay. Nobody owns it → the caller
	/// claims it and it follows. Someone else's tame ignores the order (Mark: other players can't command it).
	/// </summary>
	public void HostToggleCommand( GameObject by )
	{
		if ( !CanRunHostLogic() || !IsTamed || IsDead() || !by.IsValid() )
			return;

		if ( !IsOwned )
		{
			HostSetOwner( by );
			HostSetTameMode( AnimalTameMode.Follow );
			HeartSerial++;
			return;
		}

		if ( !IsOwnedBy( by ) )
			return;

		OwnerPawnId = by.Id;
		HostSetTameMode( TameMode == AnimalTameMode.Follow ? AnimalTameMode.Stay : AnimalTameMode.Follow );
	}

	void HostSetTameMode( AnimalTameMode mode )
	{
		TameMode = mode;
		if ( mode == AnimalTameMode.Stay )
		{
			_stayPoint = GameObject.WorldPosition;
			_hasStayPoint = true;
		}

		// An order ends a fight and a retreat.
		_retreating = false;
		EnterCompanionState();
		RefreshPlateNow();
	}

	void RefreshPlateNow()
	{
		Vitals ??= Components.Get<EntityVitals>();
		if ( Vitals is not null )
			Vitals.DisplayNameOverride = PlateLabel;
	}

	/// <summary>Host: the owner's pawn when it is in the world, else null (re-found from the save key at most once a second).</summary>
	GameObject ResolveOwnerPawn()
	{
		if ( !IsOwned )
			return null;

		if ( OwnerPawnId != Guid.Empty )
		{
			var go = Scene.Directory.FindByGuid( OwnerPawnId );
			if ( go.IsValid() && go.Components.Get<PlayerVitals>() is not null )
				return go;
		}

		if ( Time.NowDouble < _nextOwnerResolveAt )
			return null;
		_nextOwnerResolveAt = Time.NowDouble + 1.0;

		var pawn = _ownerKey.Length == 0 ? null
			: _ownerKey.StartsWith( TestOwnerKeyPrefix, StringComparison.Ordinal ) ? PawnOfTestOwnerKey( Scene, _ownerKey )
			: WorldPlayerSpawn.PawnOfSaveKey( _ownerKey );
		if ( pawn.IsValid() )
		{
			OwnerPawnId = pawn.Id;
			return pawn;
		}

		if ( OwnerPawnId != Guid.Empty )
			OwnerPawnId = Guid.Empty;

		// No key to find them by again (a pawn whose files are not kept, now gone): nobody owns it any more.
		if ( _ownerKey.Length == 0 && IsOwned )
		{
			IsOwned = false;
			RefreshPlateNow();
		}

		return null;
	}

	static bool IsAlivePawn( GameObject pawn ) =>
		pawn.IsValid() && pawn.Components.Get<PlayerVitals>() is { } pv && pv.CurrentHealth > 0.001f;

	/// <summary>Host, dormancy check: a following tame whose owner is in the world stays awake (it has to keep up, or be put down by them).</summary>
	bool CompanionKeepsAwake() =>
		IsTamed && TameMode == AnimalTameMode.Follow && IsAlivePawn( ResolveOwnerPawn() );

	// ------------------------------------------------------------------
	// State plumbing
	// ------------------------------------------------------------------

	/// <summary>Host: back to the owner's order (Following / Staying; Staying when nobody owns it).</summary>
	void EnterCompanionState()
	{
		_defending = false;
		_companionFleeing = false;
		_tameTarget = null;
		_biteLandsAt = 0d;
		var follow = _retreating || (IsOwned && TameMode == AnimalTameMode.Follow);
		EnterState( follow ? AnimalAiState.Following : AnimalAiState.Staying );
	}

	/// <summary>Host, top of the state machine: a tame only ever follows, stays, fights for someone or runs when hurt.</summary>
	void TickCompanionRedirect()
	{
		if ( !IsTamed )
			return;

		var allowed = _state switch
		{
			AnimalAiState.Following or AnimalAiState.Staying => true,
			AnimalAiState.Attacking => _defending,
			AnimalAiState.Fleeing => _companionFleeing,
			_ => false
		};

		if ( !allowed )
			EnterCompanionState();
	}

	/// <summary>EnterState hook for the two companion states.</summary>
	void OnEnterCompanionState( AnimalAiState next )
	{
		Agent?.Stop();
		Locomotion?.ClearTravelHint();
		_followMoving = false;
		_followRunning = false;
		_followProgressPos = GameObject.WorldPosition;
		_followProgressAt = Time.NowDouble;
		_stayWalking = false;
		_stayNextLegAt = Time.NowDouble + Sandbox.Game.Random.Float( 1.5f, 4f );

		if ( next == AnimalAiState.Staying && !_hasStayPoint )
		{
			_stayPoint = GameObject.WorldPosition;
			_hasStayPoint = true;
		}
	}

	// ------------------------------------------------------------------
	// Follow
	// ------------------------------------------------------------------

	void TickFollowing()
	{
		var owner = ResolveOwnerPawn();
		if ( !IsAlivePawn( owner ) )
		{
			// Owner away or down: wait where it is (a retreat with nobody to run to just ends).
			if ( _retreating && !owner.IsValid() )
			{
				_retreating = false;
				EnterCompanionState();
				return;
			}

			Agent?.Stop();
			Locomotion?.ClearTravelHint();
			_followMoving = false;
			return;
		}

		var ownerPos = owner.WorldPosition;
		var dist = FlatDistanceTo( ownerPos );

		// Reached the owner after running from a fight: back to the order (a Stay order now holds it here, beside them).
		if ( _retreating && dist <= FollowMax )
		{
			_retreating = false;
			if ( TameMode == AnimalTameMode.Stay )
			{
				_stayPoint = GameObject.WorldPosition;
				_hasStayPoint = true;
				EnterCompanionState();
				return;
			}
		}

		var stuck = _followMoving && Time.NowDouble - _followProgressAt >= Math.Max( 1f, Tame.TameFollowStuckSeconds );
		if ( (dist > FollowTeleport || (stuck && dist > FollowRun)) && TryTeleportNearOwner( owner ) )
			return;

		// 2-4 m: sets off past the far edge, settles once back inside the middle, so it never twitches at one line.
		if ( !_followMoving && dist > FollowMax )
		{
			_followMoving = true;
			_followProgressPos = GameObject.WorldPosition;
			_followProgressAt = Time.NowDouble;
		}
		else if ( _followMoving && dist <= (FollowMin + FollowMax) * 0.5f )
		{
			_followMoving = false;
			_followRunning = false;
			Agent?.Stop();
			Locomotion?.ClearTravelHint();
		}

		if ( !_followMoving )
		{
			// Idles beside them, turned their way.
			Locomotion?.SmoothFaceTowardWorld( ownerPos, TurnDegreesPerSecond * 0.5f );
			return;
		}

		if ( dist > FollowRun || _retreating )
			_followRunning = true;
		else if ( dist <= FollowMax )
			_followRunning = false;

		// Progress for the stuck test: closing on the owner or simply covering ground both count.
		if ( Vector3.DistanceBetween( GameObject.WorldPosition.WithZ( 0f ), _followProgressPos.WithZ( 0f ) ) > TerrainWorldUnits.MetersToEngine( 0.75f ) )
		{
			_followProgressPos = GameObject.WorldPosition;
			_followProgressAt = Time.NowDouble;
		}

		// A spot just short of them on this side, so it comes up beside the owner rather than into them.
		var away = (GameObject.WorldPosition - ownerPos).WithZ( 0f );
		away = away.LengthSquared > 1f ? away.Normal : -owner.WorldRotation.Forward.WithZ( 0f ).Normal;
		var goal = ownerPos + away * (FollowMin + (FollowMax - FollowMin) * 0.25f);
		var anchor = goal;
		// Owner up a ladder, grappling or on a roof: chase the ground under them.
		if ( anchor.z - GameObject.WorldPosition.z > 96f )
			anchor = anchor.WithZ( GameObject.WorldPosition.z );

		Locomotion?.SetTravelHint( goal );
		TickMoveDebug();
		MoveTowardTarget( goal, EntityLocomotion.GetNavChasePoint( Scene, anchor ), _followRunning ? _behavior.RunSpeed : _behavior.WalkSpeed, 0.5f, 24f );
	}

	/// <summary>
	/// Host: put a following tame down just behind its owner (on the navmesh when there is one) - only while no player sees
	/// it (<see cref="BaseRaidSession.IsSeenByAnyPlayer"/>), and behind the owner's view so it is not seen arriving either.
	/// </summary>
	bool TryTeleportNearOwner( GameObject owner )
	{
		if ( Time.NowDouble < _nextTeleportTryAt || !Scene.IsValid() )
			return false;
		_nextTeleportTryAt = Time.NowDouble + 1.0;

		if ( BaseRaidSession.IsSeenByAnyPlayer( Scene, GameObject ) )
			return false;

		var controller = owner.Components.Get<PlayerController>();
		var forward = (controller is not null ? controller.EyeAngles.ToRotation().Forward : owner.WorldRotation.Forward).WithZ( 0f );
		forward = forward.LengthSquared > 1e-4f ? forward.Normal : Vector3.Forward;
		var back = -forward;
		var ownerPos = owner.WorldPosition;
		var step = FollowMin + (FollowMax - FollowMin) * 0.5f;

		float[] yaws = { 0f, 40f, -40f, 80f, -80f };
		foreach ( var yaw in yaws )
		{
			var candidate = ownerPos + (Rotation.FromYaw( yaw ) * back) * step;
			if ( !EntityNavMeshUtility.TryProjectToNavMesh( Scene, candidate, out var onNav, NavProjectTier.Full, step ) )
				continue;
			if ( Math.Abs( onNav.z - ownerPos.z ) > 160f )
				continue;   // another floor / under the terrain - not beside them
			PlaceAt( onNav, onNav: true );
			return true;
		}

		// No nav near them (fresh tiles, a raft, a build): stand on the ground behind them.
		var behind = ownerPos + back * step;
		Locomotion ??= Components.Get<EntityLocomotion>();
		if ( Locomotion is not null && Locomotion.TrySampleTerrainGroundZ( behind, out var groundZ ) && Math.Abs( groundZ - ownerPos.z ) <= 160f )
		{
			PlaceAt( behind.WithZ( groundZ ), onNav: false );
			return true;
		}

		return false;
	}

	void PlaceAt( Vector3 feet, bool onNav )
	{
		if ( LogStateDebug )
			Log.Info( $"[AnimalBrain] {GameObject.Name} put down beside its owner at {feet} (nav {onNav})" );

		Agent?.Stop();
		GameObject.WorldPosition = feet;
		GameObject.Transform.ClearInterpolation();
		if ( GameObject.Network is { Active: true } )
			GameObject.Network.ClearInterpolation();

		if ( onNav && Agent is not null && Agent.IsValid() && Agent.Enabled
		     && EntityNavMeshUtility.EnsureAgentOnNavMesh( Scene, Agent, feet ) )
		{
			_agentOnNav = true;
			Agent.UpdatePosition = true;
		}
		else
		{
			BenchAgent( "put down beside the owner off nav" );
		}

		_issuedTargetRaw = default;
		_nextRepathAt = 0d;
		_followMoving = false;
		_followRunning = false;
		_followProgressPos = feet;
		_followProgressAt = Time.NowDouble;
		ResetStall();
	}

	// ------------------------------------------------------------------
	// Stay
	// ------------------------------------------------------------------

	void TickStaying()
	{
		if ( !_hasStayPoint )
		{
			_stayPoint = GameObject.WorldPosition;
			_hasStayPoint = true;
		}

		var now = Time.NowDouble;

		// Knocked or chased off its spot (a fight, a retreat): walk back first.
		if ( !_stayWalking && FlatDistanceTo( _stayPoint ) > StayWander * 1.5f )
		{
			_stayGoal = _stayPoint;
			_stayWalking = true;
			ResetStall();
		}

		if ( _stayWalking )
		{
			if ( FlatDistanceTo( _stayGoal ) <= 24f || HasStalled() )
			{
				_stayWalking = false;
				_stayNextLegAt = now + Sandbox.Game.Random.Float( 3f, 8f );
				Agent?.Stop();
				Locomotion?.ClearTravelHint();
				return;
			}

			Locomotion?.SetTravelHint( _stayGoal );
			TickMoveDebug();
			MoveTowardTarget( _stayGoal, EntityLocomotion.GetNavChasePoint( Scene, _stayGoal ), _behavior.WalkSpeed, 1.0f, 16f );
			return;
		}

		if ( now < _stayNextLegAt )
			return;

		// A short potter round the spot, never past the stay radius.
		var dir = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
		_stayGoal = _stayPoint + dir * Sandbox.Game.Random.Float( StayWander * 0.3f, StayWander );
		_stayWalking = true;
		ResetStall();
	}

	// ------------------------------------------------------------------
	// Fight for the owner
	// ------------------------------------------------------------------

	/// <summary>
	/// The creature <paramref name="go"/> belongs to (its root: the GameObject with its vitals), when a tame may bite it: a feral,
	/// a robot, a boss or a wild animal - never a player (or a scripted player pawn) and never a tamed animal.
	/// </summary>
	static bool TryResolveCreature( GameObject go, out GameObject creature )
	{
		creature = null;
		for ( var p = go; p.IsValid(); p = p.Parent )
		{
			if ( p.Components.Get<PlayerVitals>() is not null )
				return false;

			if ( p.Components.Get<AnimalBrain>() is { } animal )
			{
				if ( animal.IsTamed || animal.IsDead() )
					return false;
				creature = p;
				return true;
			}

			if ( p.Components.Get<EntityVitals>() is { } vitals )
			{
				if ( vitals.IsDead )
					return false;
				creature = p;
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Host, <see cref="EntityVitals.ApplyDamage"/>: <paramref name="attacker"/> is a live tamed animal, whose bites (always for its
	/// owner or itself) land whole through the target's <see cref="EntityVitals.ArmorFlat"/>. Wild animals' bites are unchanged.
	/// </summary>
	public static bool AttackSkipsFlatArmor( Component attacker )
	{
		// Mark 2026-12-23 PC test: a tame's 8 bite vs a scav's 10 flat armour did nothing; tamed attacks skip flat armour (default, may retune)
		return attacker is AnimalBrain { IsTamed: true } brain && brain.IsValid() && !brain.IsDead();
	}

	/// <summary>Host: turn on <paramref name="target"/> (it hit this tame, or its owner). False when it will not fight now.</summary>
	bool TryStartDefending( GameObject target )
	{
		if ( !CanRunHostLogic() || !IsTamed || IsDead() || !_aiStarted || !target.IsValid() || target == GameObject )
			return false;

		// Already biting something that is still in range: finish that one first.
		if ( _defending && _state == AnimalAiState.Attacking && _threat.IsValid() && _threat != target
		     && Vector3.DistanceBetween( GameObject.WorldPosition, _threat.WorldPosition ) <= DefendGiveUp )
			return false;

		Vitals ??= Components.Get<EntityVitals>();
		if ( Vitals is not null && Vitals.HealthFraction <= RetreatFraction )
			return false;

		// Too far to have seen it (a hit on the owner from across a field).
		if ( Vector3.DistanceBetween( GameObject.WorldPosition, target.WorldPosition ) > DefendGiveUp )
			return false;

		_retreating = false;
		_companionFleeing = false;
		_threat = target;
		_threatLastPos = target.WorldPosition;
		_threatLastSensedAt = Time.NowDouble;
		_attacksDone = 0;
		_defending = true;
		if ( _state != AnimalAiState.Attacking )
			EnterState( AnimalAiState.Attacking );
		return true;
	}

	/// <summary>Host, top of <see cref="TickAttacking"/> while defending: false when the fight is over (the order has been resumed).</summary>
	bool TickDefendGate()
	{
		var target = _threat;
		var targetDead = !target.IsValid()
		                 || target.Components.Get<EntityVitals>() is { IsDead: true }
		                 || target.Components.Get<AnimalBrain>() is { IsTamed: true };
		if ( targetDead || Vector3.DistanceBetween( GameObject.WorldPosition, target.WorldPosition ) > DefendGiveUp )
		{
			_threat = null;
			EnterCompanionState();
			return false;
		}

		Vitals ??= Components.Get<EntityVitals>();
		if ( Vitals is not null && Vitals.HealthFraction <= RetreatFraction )
		{
			BeginRetreat( target );
			return false;
		}

		return true;
	}

	/// <summary>Host: hurt past the line - run to the owner; with no owner here, an ordinary flee from <paramref name="from"/>.</summary>
	void BeginRetreat( GameObject from )
	{
		_defending = false;
		if ( IsAlivePawn( ResolveOwnerPawn() ) )
		{
			_retreating = true;
			_threat = null;
			EnterCompanionState();
			return;
		}

		_retreating = false;
		_companionFleeing = true;
		if ( from.IsValid() )
		{
			_threat = from;
			_threatLastPos = from.WorldPosition;
		}
		EnterState( AnimalAiState.Fleeing, lowHealth: true );
	}

	/// <summary>Host, from <see cref="OnDamaged"/> on a tame: fight back at a creature, run when hurt; a player's hit is only a yelp.</summary>
	void HostCompanionOnDamaged( GameObject source )
	{
		if ( !CanRunHostLogic() || IsDead() || source is null )
			return;

		if ( !TryResolveCreature( source, out var creature ) )
			return;

		Vitals ??= Components.Get<EntityVitals>();
		if ( Vitals is not null && Vitals.HealthFraction <= RetreatFraction )
		{
			if ( !_retreating && !_companionFleeing )
				BeginRetreat( creature );
			return;
		}

		TryStartDefending( creature );
	}

	/// <summary>
	/// Host, from <see cref="PlayerVitals.ApplyDamageAfterArmor"/>: <paramref name="pawn"/> took a hit from
	/// <paramref name="attacker"/>. Their following tames within <c>tameDefendOwnerRangeMeters</c> turn on it when it is a creature.
	/// </summary>
	public static void HostNotifyPlayerHit( GameObject pawn, Component attacker )
	{
		if ( !pawn.IsValid() || attacker is null || !attacker.IsValid() || !pawn.Scene.IsValid() )
			return;

		if ( !TryResolveCreature( attacker.GameObject, out var creature ) )
			return;

		foreach ( var brain in pawn.Scene.GetAllComponents<AnimalBrain>() )
		{
			if ( brain is null || !brain.IsValid() || !brain.IsTamed || brain.TameMode != AnimalTameMode.Follow
			     || brain.OwnerPawnId != pawn.Id || brain.GameObject == creature )
				continue;

			if ( Vector3.DistanceBetween( brain.WorldPosition, pawn.WorldPosition ) > DefendOwnerRange )
				continue;

			brain.TryStartDefending( creature );
		}
	}

	// ------------------------------------------------------------------
	// Dev (PC checks)
	// ------------------------------------------------------------------

	/// <summary>Host / offline: the local player's pawn (not a scripted test pawn).</summary>
	static GameObject FindLocalPawnForDev( Scene scene )
	{
		foreach ( var pv in scene.GetAllComponents<PlayerVitals>() )
		{
			var go = pv?.GameObject;
			if ( go is { IsValid: true } && !go.IsProxy && go.Components.Get<EntityBrain>() is null
			     && go.Components.Get<PlayerController>() is not null )
				return go;
		}

		return null;
	}

	/// <summary>Usage: <c>tame_nearest</c> - host / offline: the nearest live, hand-tameable animal to your pawn is tamed, owned by you and following (as if it ate from your hand).</summary>
	[ConCmd( "tame_nearest" )]
	public static void ConCmdTameNearest()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() || (Networking.IsActive && !Networking.IsHost) )
		{
			Log.Warning( "[Tame] tame_nearest: host or offline only." );
			return;
		}

		var pawn = FindLocalPawnForDev( scene );
		if ( pawn is null )
		{
			Log.Warning( "[Tame] tame_nearest: no local pawn." );
			return;
		}

		AnimalBrain best = null;
		var bestDist = float.MaxValue;
		foreach ( var brain in scene.GetAllComponents<AnimalBrain>() )
		{
			if ( brain is null || !brain.IsValid() || brain.IsTamed || brain.IsDead() || !brain.CanBeTamedByHand )
				continue;
			var d = Vector3.DistanceBetween( brain.WorldPosition, pawn.WorldPosition );
			if ( d < bestDist )
			{
				bestDist = d;
				best = brain;
			}
		}

		if ( best is null )
		{
			Log.Warning( "[Tame] tame_nearest: no hand-tameable animal in the scene (spawn a fox first)." );
			return;
		}

		// HostFinishTaming without the meal (it would take one of whatever the active hotbar slot holds).
		best.IsTamed = true;
		best.HostSetOwner( pawn );
		best.TameMode = AnimalTameMode.Follow;
		best._hasStayPoint = false;
		best._threat = null;
		best._tameTarget = null;
		best.HeartSerial++;
		best.RefreshPlateNow();
		best.EnterCompanionState();
		Log.Info( $"[Tame] tame_nearest: {best.GameObject.Name} ({best.Species}) {TerrainWorldUnits.EngineToMeters( bestDist ):0.#} m away is tamed, owner key '{best._ownerKey}', {best.TameMode}." );
	}

	/// <summary>Usage: <c>tame_list</c> - every tamed animal: name, order, state, owner (key and pawn), health, distance to your pawn, stay spot.</summary>
	[ConCmd( "tame_list" )]
	public static void ConCmdTameList()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		var pawn = FindLocalPawnForDev( scene );
		var count = 0;
		foreach ( var brain in scene.GetAllComponents<AnimalBrain>() )
		{
			if ( brain is null || !brain.IsValid() || !brain.IsTamed )
				continue;
			count++;
			var dist = pawn is not null ? $"{TerrainWorldUnits.EngineToMeters( Vector3.DistanceBetween( brain.WorldPosition, pawn.WorldPosition ) ):0.#} m" : "-";
			var hp = brain.Vitals is { } v ? $"{v.CurrentHealth:0}/{v.CurrentHealthMax:0}" : "-";
			Log.Info( $"[Tame] '{brain.PlateLabel}' {brain.Species} order={brain.TameMode} state={brain.CurrentState} owned={brain.IsOwned} " +
			          $"ownerKey='{brain._ownerKey}' ownerPawn={brain.OwnerPawnId} defending={brain._defending} retreating={brain._retreating} " +
			          $"hp={hp} dist={dist} stay={(brain._hasStayPoint ? brain._stayPoint.ToString() : "-")} dormant={brain.IsDormant}" );
		}

		Log.Info( $"[Tame] {count} tamed animal(s)." );
	}
}
