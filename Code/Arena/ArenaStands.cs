using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The hub coliseum's stands (Mark 2026-12-14: "Only ones in the arena area. Players should be able to leave and come back as
/// they want, but cannot run and jump around the arena area freely is all."). Host-authoritative:
/// <list type="bullet">
/// <item>While a match is live (<see cref="ArenaSession.IsMatchLive"/>: countdown, fight, result hold) every pawn that is not
/// a fighter or the cameraman and has stood in a row's zone (<see cref="ArenaStandRow"/>) for <see cref="SeatDelaySeconds"/>
/// is sat down in the nearest free seat - so is anyone who walks in mid-match.</item>
/// <item>Seating is the vehicle seat state (<see cref="PlayerMovement.HostSetSeatedInStands"/>): chair sit, no move, no jump,
/// no combat, colliders off. Jump or E stands them up a step in front of the seat (<see cref="HostStandUp"/>), and for
/// <see cref="StandUpGraceSeconds"/> they are left alone to walk out or to another seat.</item>
/// <item>When the match ends everyone still seated stands up. Between matches the stands are free to walk.</item>
/// </list>
/// Seats are points worked out from the rows (sorted by name, so every peer numbers them alike); nothing is spawned.
/// The invisible barrier the hub generator puts along the stands' front keeps spectators off the fight floor.
/// </summary>
[Title( "Arena Stands" )]
public sealed class ArenaStands : Component
{
	[Property, Title( "Arena Session (optional, defaults to the scene's)" )]
	public ArenaSession Session { get; set; }

	/// <summary>Seconds a non-fighter stands in the stands during a match before being sat down.</summary>
	[Property, Range( 0f, 30f )]
	public float SeatDelaySeconds { get; set; } = 4f;

	/// <summary>Seconds after getting up before the stands seat them again (time to walk out or pick another seat).</summary>
	[Property, Range( 0f, 60f )]
	public float StandUpGraceSeconds { get; set; } = 10f;

	/// <summary>How far in front of the seat (toward the arena) the feet go on getting up: clear of the bench behind, and
	/// short of the tier's front edge (the bench line is 1 m back from it).</summary>
	[Property, Title( "Stand Up Step (m)" ), Range( 0.3f, 3f )]
	public float StandUpStepMeters { get; set; } = 0.55f;

	[Property, Range( 0.1f, 2f )]
	public float TickSeconds { get; set; } = 0.5f;

	[Property] public bool LogStands { get; set; }

	readonly List<ArenaStandRow> _rows = new();
	readonly List<(ArenaStandRow Row, Vector3 Local)> _seats = new();
	bool _seatsBuilt;

	readonly Dictionary<int, Guid> _occupantOfSeat = new();
	readonly Dictionary<Guid, int> _seatOfPlayer = new();
	readonly Dictionary<Guid, double> _inZoneSince = new();
	readonly Dictionary<Guid, double> _graceUntil = new();
	double _nextTickAt;

	public int SeatCount
	{
		get
		{
			EnsureSeats();
			return _seats.Count;
		}
	}

	public int OccupiedCount => _occupantOfSeat.Count;

	bool HasHostAuthority => !Networking.IsActive || Networking.IsHost;

	ArenaSession ResolveSession() =>
		Session is { IsValid: true } s ? s : ArenaSession.Instance is { IsValid: true } i ? i : null;

	/// <summary>Seat <paramref name="seatIndex"/>'s world transform: the pawn's root, facing the arena. Any peer.</summary>
	public bool TryGetSeatTransform( int seatIndex, out Transform seat )
	{
		EnsureSeats();
		seat = default;
		if ( seatIndex < 0 || seatIndex >= _seats.Count || _seats[seatIndex].Row is not { IsValid: true } row )
			return false;

		seat = new Transform( row.WorldTransform.PointToWorld( _seats[seatIndex].Local ), row.WorldRotation );
		return true;
	}

	/// <summary>Is <paramref name="worldPos"/> inside any row's spectator zone? Any peer.</summary>
	public bool IsInStands( Vector3 worldPos ) => FindRow( worldPos ) is not null;

	void EnsureSeats()
	{
		if ( _seatsBuilt )
			return;

		_seatsBuilt = true;
		_rows.Clear();
		_seats.Clear();
		foreach ( var row in Components.GetAll<ArenaStandRow>( FindMode.EnabledInSelfAndDescendants ) )
		{
			if ( row is not null && row.IsValid() )
				_rows.Add( row );
		}

		_rows.Sort( ( a, b ) => string.CompareOrdinal( a.GameObject.Name, b.GameObject.Name ) );
		var locals = new List<Vector3>();
		foreach ( var row in _rows )
		{
			locals.Clear();
			row.AppendLocalSeats( locals );
			foreach ( var local in locals )
				_seats.Add( (row, local) );
		}
	}

	ArenaStandRow FindRow( Vector3 worldPos )
	{
		EnsureSeats();
		foreach ( var row in _rows )
		{
			if ( row is { IsValid: true } && row.ContainsWorld( worldPos ) )
				return row;
		}

		return null;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !HasHostAuthority || Time.NowDouble < _nextTickAt )
			return;

		_nextTickAt = Time.NowDouble + Math.Max( 0.1f, TickSeconds );
		HostTick();
	}

	protected override void OnDisabled()
	{
		if ( HasHostAuthority )
			HostReleaseAll();
		base.OnDisabled();
	}

	void HostTick()
	{
		var session = ResolveSession();
		PruneOccupants();
		if ( session is null || !session.IsMatchLive )
		{
			HostReleaseAll();
			_inZoneSince.Clear();
			_graceUntil.Clear();
			return;
		}

		var now = Time.NowDouble;
		foreach ( var movement in Scene.GetAllComponents<PlayerMovement>() )
		{
			if ( movement is null || !movement.IsValid() )
				continue;

			var pawn = movement.GameObject;
			var playerId = TimeTrialSession.ResolvePlayerKey( pawn );
			if ( playerId == Guid.Empty || _seatOfPlayer.ContainsKey( playerId ) )
				continue;

			if ( !MaySeat( session, movement ) || FindRow( pawn.WorldPosition ) is null )
			{
				_inZoneSince.Remove( playerId );
				continue;
			}

			if ( _graceUntil.TryGetValue( playerId, out var graceEnd ) && now < graceEnd )
				continue;

			if ( !_inZoneSince.TryGetValue( playerId, out var since ) )
			{
				_inZoneSince[playerId] = now;
				continue;
			}

			if ( now - since < SeatDelaySeconds )
				continue;

			var seat = NearestFreeSeat( pawn.WorldPosition );
			if ( seat < 0 )
				continue;

			HostSeat( movement, playerId, seat );
		}
	}

	static bool MaySeat( ArenaSession session, PlayerMovement movement )
	{
		var pawn = movement.GameObject;
		if ( movement.IsSeated || movement.IsInBed || movement.PodLocked || movement.IsSnared || movement.EventInputLocked )
			return false;
		if ( pawn.Components.Get<PlayerVitals>() is { } vitals && vitals.CurrentHealth <= 0f )
			return false;
		return !session.HostIsFighterOrCameraman( pawn );
	}

	int NearestFreeSeat( Vector3 worldPos )
	{
		EnsureSeats();
		var best = -1;
		var bestDistance = float.MaxValue;
		for ( var i = 0; i < _seats.Count; i++ )
		{
			if ( _occupantOfSeat.ContainsKey( i ) || !TryGetSeatTransform( i, out var seat ) )
				continue;

			var distance = (seat.Position - worldPos).LengthSquared;
			if ( distance >= bestDistance )
				continue;

			bestDistance = distance;
			best = i;
		}

		return best;
	}

	void HostSeat( PlayerMovement movement, Guid playerId, int seat )
	{
		_occupantOfSeat[seat] = playerId;
		_seatOfPlayer[playerId] = seat;
		_inZoneSince.Remove( playerId );
		movement.HostSetSeatedInStands( this, seat );
		if ( LogStands )
			Log.Info( $"[ArenaStands] {CrewRegistry.ResolvePawnDisplayName( movement.GameObject )} seated in seat {seat}." );
	}

	/// <summary>Host: <paramref name="pawn"/> gets up (Jump / E / death / a teleport). Feet go a step in front of the seat.</summary>
	public void HostStandUp( GameObject pawn )
	{
		if ( !HasHostAuthority || pawn is null || !pawn.IsValid() )
			return;

		var movement = pawn.Components.Get<PlayerMovement>();
		if ( movement is null )
			return;

		var playerId = TimeTrialSession.ResolvePlayerKey( pawn );
		var seat = _seatOfPlayer.TryGetValue( playerId, out var mapped ) ? mapped : movement.SeatedSeatIndex;
		FreeSeatOf( playerId );
		_graceUntil[playerId] = Time.NowDouble + StandUpGraceSeconds;
		_inZoneSince.Remove( playerId );

		if ( !movement.IsSeatedInStands )
			return;

		var exit = TryGetSeatTransform( seat, out var t )
			? t.Position + t.Rotation.Forward * TerrainWorldUnits.MetersToEngine( StandUpStepMeters ) + Vector3.Up * 4f
			: pawn.WorldPosition + Vector3.Up * 4f;
		movement.HostSetSeated( null, -1, exit );
		if ( LogStands )
			Log.Info( $"[ArenaStands] {CrewRegistry.ResolvePawnDisplayName( pawn )} stood up from seat {seat}." );
	}

	/// <summary>Host: everyone seated stands up (the match is over, or the stands are going away).</summary>
	public void HostReleaseAll()
	{
		if ( _seatOfPlayer.Count == 0 )
			return;

		var pawns = new List<GameObject>();
		foreach ( var movement in Scene.GetAllComponents<PlayerMovement>() )
		{
			if ( movement is { IsValid: true } && _seatOfPlayer.ContainsKey( TimeTrialSession.ResolvePlayerKey( movement.GameObject ) ) )
				pawns.Add( movement.GameObject );
		}

		foreach ( var pawn in pawns )
			HostStandUp( pawn );

		_occupantOfSeat.Clear();
		_seatOfPlayer.Clear();
		_graceUntil.Clear();
	}

	/// <summary>Forget seats whose pawn left the game or is no longer sitting here (death, dev teleport, another seat).</summary>
	void PruneOccupants()
	{
		if ( _seatOfPlayer.Count == 0 )
			return;

		var stillSeated = new HashSet<Guid>();
		foreach ( var movement in Scene.GetAllComponents<PlayerMovement>() )
		{
			if ( movement is { IsValid: true, IsSeatedInStands: true } && movement.SeatedVehicleId == GameObject.Id )
				stillSeated.Add( TimeTrialSession.ResolvePlayerKey( movement.GameObject ) );
		}

		var gone = new List<Guid>();
		foreach ( var playerId in _seatOfPlayer.Keys )
		{
			if ( !stillSeated.Contains( playerId ) )
				gone.Add( playerId );
		}

		foreach ( var playerId in gone )
			FreeSeatOf( playerId );
	}

	void FreeSeatOf( Guid playerId )
	{
		if ( !_seatOfPlayer.TryGetValue( playerId, out var seat ) )
			return;

		_seatOfPlayer.Remove( playerId );
		if ( _occupantOfSeat.TryGetValue( seat, out var occupant ) && occupant == playerId )
			_occupantOfSeat.Remove( seat );
	}

	/// <summary>Host dev readout (<c>arena_stands_info</c>).</summary>
	public string HostDescribe()
	{
		EnsureSeats();
		var session = ResolveSession();
		return $"[ArenaStands] rows={_rows.Count} seats={_seats.Count} occupied={_occupantOfSeat.Count} waiting={_inZoneSince.Count} " +
		       $"grace={_graceUntil.Count} matchLive={session?.IsMatchLive ?? false} seatDelay={SeatDelaySeconds:0.#}s grace={StandUpGraceSeconds:0.#}s";
	}
}
