using System;
using Sandbox;

namespace Survival;

/// <summary>
/// A blocked swing stops at the guard and springs back (Mark 2026-11-25: "when your attack is blocked your sword shouldnt
/// go all the way through the opponent anyway ... the sword should go back to its resting place. Play a weapon recoil or
/// deflection animation instead of allowing the weapon to clip through the defender. If possible I even want my sword to
/// meet up with their sword as we block"). Presentation only, one per swinging body (<see cref="PlayerAnimation"/> for
/// pawns, <see cref="EntityCombat"/> for scavs).
/// <para>
/// The host reports the block and who made it (<see cref="PlayerCombat"/> <c>HostBroadcastSwingDeflected</c>). Where the
/// blades meet is found on each machine from what it shows: every frame of the strike the attacking weapon (heel → tip,
/// as rendered) is recorded, and from the moment the host found the block (its share of the arc on this clip, a lower
/// bound) the recorded weapon is compared with the defender's weapon as rendered: the blade stops on the frame they touch,
/// on the frame they passed closest, on the frame its tip would enter the defender's body, or at
/// <see cref="MaxContactShare"/> of the arc at the latest. A notice that arrives after the blade got there finds the frame in
/// the history. From then the sword hand is held there (<see cref="HoldSeconds"/>) and eased back into the graph over
/// <see cref="ReturnSeconds"/>, while the owner cuts the graph out of the strike into the wind-up clip near its cocked end
/// (the blade rebounds the way it came, <see cref="Phase.Bounce"/>) and then to the waist rest. The defender's side of the
/// meeting is <c>PlayerAnimation.GuardMeet</c>.
/// </para>
/// </summary>
public sealed class SwordDeflectPose
{
	/// <summary>Strike clip time over which the blade crosses the whole damage arc (create_sword_anims.py STRIKE_SWOOP_S).</summary>
	public const float ContactClipSeconds = 0.30f;

	/// <summary>The blade never travels further than this share of the arc on a blocked swing (in front of the defender).</summary>
	public const float MaxContactShare = 0.55f;

	/// <summary>Where the wind-up clip's playhead sits while the blade rebounds (0 waist, 0.5 wind frame, 1 cocked).</summary>
	public const float BounceWind = 0.75f;

	/// <summary>The hand stays exactly where the blades met this long.</summary>
	public const float HoldSeconds = 0.06f;

	/// <summary>Then it eases from the contact back into the graph (rebound, then the waist rest) over this long.</summary>
	public const float ReturnSeconds = 0.26f;

	/// <summary>The graph shows the rebound (wind-up clip near cocked) this long after the contact, then the waist rest.</summary>
	public const float BounceSeconds = 0.12f;

	/// <summary>Blades this close (m, centre lines) touch.</summary>
	const float TouchMeters = 0.08f;

	/// <summary>A closest pass of the two blades nearer than this (m) counts as their meeting.</summary>
	const float NearMeters = 0.45f;

	/// <summary>The defender's body: a vertical cylinder of this radius (m) the attacking tip never enters.</summary>
	const float BodyRadiusMeters = 0.22f;

	/// <summary>A deflect cut short (new swing, guard, hit) fades its hold out over this long.</summary>
	const float ReleaseFadeSeconds = 0.08f;

	/// <summary>A notice for a strike that never shows on this machine is dropped after this long.</summary>
	const float PendingTimeoutSeconds = 1f;

	public enum Phase { None, Bounce, Settle }

	struct Sample
	{
		public double Time;
		public Transform HandLocal;
		public Vector3 HeelLocal;
		public Vector3 TipLocal;
		public bool HasBlade;
	}

	const int HistoryCap = 64;
	readonly Sample[] _history = new Sample[HistoryCap];
	int _historyStart;
	int _historyCount;
	double _historyStrikeAt = double.NaN;

	float _pendingProgress = -1f;
	double _pendingSince;
	double _strikeShownAt = double.NaN;
	GameObject _defender;
	/// <summary>History scan for the contact: next sample to look at (absolute count since the strike) and the closest pass so far.</summary>
	int _scanned;
	float _closest = float.MaxValue;
	Transform _closestHand;
	double _closestTime;
	bool _haveClosest;

	double _frozenAt = double.NaN;
	Transform _frozenLocal;
	double _releasedAt = double.NaN;
	float _releasedWeight;
	int _historyDropped;

	/// <summary>The rebound has started (the blade met the guard on this machine).</summary>
	public bool IsFrozen => !double.IsNaN( _frozenAt );

	/// <summary>A notice arrived and the blade has not reached the contact yet on this machine.</summary>
	public bool IsPending => _pendingProgress >= 0f && !IsFrozen;

	/// <summary>Time the rebound is over (NaN before the contact).</summary>
	public double EndsAt => IsFrozen ? _frozenAt + HoldSeconds + ReturnSeconds : double.NaN;

	/// <summary>What the graph should show this frame (<see cref="Phase.None"/>: the deflect does not own it).</summary>
	public Phase GraphPhase( double now )
	{
		if ( !IsFrozen || !double.IsNaN( _releasedAt ) || now >= EndsAt )
			return Phase.None;
		return now < _frozenAt + BounceSeconds ? Phase.Bounce : Phase.Settle;
	}

	/// <summary>
	/// The host stopped the swing at <paramref name="progress01"/> of its arc against <paramref name="defender"/> (null when
	/// unknown). <paramref name="strikeShownAt"/>: when this machine's strike clip started (NaN: not yet).
	/// </summary>
	public void Begin( float progress01, double strikeShownAt, double now, GameObject defender )
	{
		Reset();
		_pendingProgress = Math.Clamp( progress01, 0f, 1f );
		_pendingSince = now;
		_strikeShownAt = strikeShownAt;
		_defender = defender;
		_scanned = 0;
		_closest = float.MaxValue;
		_haveClosest = false;
	}

	/// <summary>This machine's strike clip just started: a notice that came first now knows its clip.</summary>
	public void OnStrikeStarted( double strikeShownAt )
	{
		if ( IsPending && double.IsNaN( _strikeShownAt ) )
			_strikeShownAt = strikeShownAt;
		else if ( IsFrozen )
			Release( strikeShownAt );   // a new swing: the old rebound lets go
	}

	/// <summary>
	/// Every frame of a strike on this machine, after the weapon was placed: the sword hand's animated pose and the weapon
	/// (world, <paramref name="hasBlade"/> false without one), both kept body-local.
	/// </summary>
	public void Record( SkinnedModelRenderer body, string handBone, bool hasBlade, Vector3 heel, Vector3 tip, double strikeShownAt, double now )
	{
		if ( IsFrozen || body is null )
			return;

		if ( strikeShownAt != _historyStrikeAt )
		{
			_historyStrikeAt = strikeShownAt;
			_historyStart = 0;
			_historyCount = 0;
			_historyDropped = 0;
			_scanned = 0;
			_closest = float.MaxValue;
			_haveClosest = false;
		}

		var bone = body.Model?.Bones?.GetBone( handBone );
		if ( bone is null || !body.TryGetBoneTransformAnimation( bone, out var hand ) )
			return;

		if ( _historyCount == HistoryCap )
		{
			_historyStart = (_historyStart + 1) % HistoryCap;
			_historyCount--;
			_historyDropped++;
		}

		var world = body.Transform.World;
		_history[(_historyStart + _historyCount) % HistoryCap] = new Sample
		{
			Time = now,
			HandLocal = world.ToLocal( hand ),
			HeelLocal = world.PointToLocal( heel ),
			TipLocal = world.PointToLocal( tip ),
			HasBlade = hasBlade
		};
		_historyCount++;
	}

	/// <summary>
	/// Looks through the strike frames not yet checked for the one where the blades meet (see the class summary) and
	/// freezes the hand there. <paramref name="strikeGone"/>: the strike clip no longer plays - freeze on the best frame
	/// seen, or drop a notice that never found its strike. <paramref name="unitsPerMeter"/>: the attacker's pawn scale.
	/// </summary>
	public void TryFreeze( SkinnedModelRenderer body, double now, bool strikeGone, float unitsPerMeter )
	{
		if ( !IsPending )
			return;

		if ( double.IsNaN( _strikeShownAt ) || _historyCount == 0 || body is null )
		{
			if ( (strikeGone && !double.IsNaN( _strikeShownAt )) || now - _pendingSince > PendingTimeoutSeconds )
				Reset();
			return;
		}

		var earliest = _strikeShownAt + _pendingProgress * ContactClipSeconds;
		var latest = _strikeShownAt + Math.Max( _pendingProgress, MaxContactShare ) * ContactClipSeconds;
		var world = body.Transform.World;
		var haveGuard = TryGetGuardWeapon( _defender, out var guardHeel, out var guardTip );
		var haveBody = _defender.IsValid();
		var touch = TouchMeters * unitsPerMeter;
		var near = NearMeters * unitsPerMeter;
		var bodyRadius = BodyRadiusMeters * unitsPerMeter;

		var first = Math.Max( 0, _scanned - _historyDropped );
		for ( var i = first; i < _historyCount; i++ )
		{
			var s = _history[(_historyStart + i) % HistoryCap];
			_scanned = _historyDropped + i + 1;
			if ( s.Time < earliest )
				continue;

			if ( s.Time >= latest )
			{
				FreezeAt( _haveClosest ? _closestHand : s.HandLocal, now, "furthest", _haveClosest ? _closestTime : s.Time,
					_haveClosest ? _closest : -1f );
				return;
			}

			if ( !s.HasBlade || (!haveGuard && !haveBody) )
				continue;

			var heel = world.PointToWorld( s.HeelLocal );
			var tip = world.PointToWorld( s.TipLocal );
			if ( haveBody && EntersBody( tip, _defender.WorldPosition, bodyRadius, unitsPerMeter ) )
			{
				FreezeAt( _haveClosest ? _closestHand : s.HandLocal, now, "body", _haveClosest ? _closestTime : s.Time,
					_haveClosest ? _closest : -1f );
				return;
			}

			if ( !haveGuard )
				continue;

			var d = SegmentDistance( heel, tip, guardHeel, guardTip );
			if ( d <= touch )
			{
				FreezeAt( s.HandLocal, now, "touch", s.Time, d );
				return;
			}

			if ( d < _closest )
			{
				_closest = d;
				_closestHand = s.HandLocal;
				_closestTime = s.Time;
				_haveClosest = true;
			}
			else if ( _haveClosest && _closest <= near && d > _closest + 0.25f * touch )
			{
				FreezeAt( _closestHand, now, "closest pass", _closestTime, _closest );   // the blades passed each other closest a frame ago
				return;
			}
		}

		if ( strikeGone )
		{
			var newest = _history[(_historyStart + _historyCount - 1) % HistoryCap];
			FreezeAt( _haveClosest ? _closestHand : newest.HandLocal, now, "strike gone", _haveClosest ? _closestTime : newest.Time );
		}
	}

	/// <summary>Why and where the blade stopped (for the swing log): touch / closest pass / body / furthest, and the clip time.</summary>
	public string FreezeNote { get; private set; } = "";

	void FreezeAt( Transform handLocal, double now, string reason, double sampleTime, float distanceUnits = -1f )
	{
		FreezeNote = $"{reason} at {(sampleTime - _strikeShownAt) / ContactClipSeconds:0.00} of the swoop"
		             + (distanceUnits >= 0f ? $", blades {distanceUnits:0.#} u apart" : "");
		_frozenLocal = handLocal;
		_frozenAt = now;
		_pendingProgress = -1f;
	}

	/// <summary>The tip inside the defender's body cylinder (feet to the top of a 1.9 m pawn).</summary>
	static bool EntersBody( Vector3 tip, Vector3 feet, float radius, float unitsPerMeter )
	{
		var up = tip.z - feet.z;
		return up > 0f && up < 1.9f * unitsPerMeter && (tip - feet).WithZ( 0f ).Length < radius;
	}

	/// <summary>The defender's weapon as rendered on this machine: a pawn's held sword, or a scav's sword.</summary>
	static bool TryGetGuardWeapon( GameObject defender, out Vector3 heel, out Vector3 tip )
	{
		heel = default;
		tip = default;
		if ( !defender.IsValid() )
			return false;

		if ( defender.Components.Get<PlayerAnimation>() is { IsValid: true } anim )
		{
			if ( anim.TryGetHeldBladeWorld( out heel, out tip ) )
				return true;
		}

		foreach ( var fighter in EntityCombat.Fighters )
		{
			if ( fighter is { IsValid: true } && (fighter.GameObject == defender || fighter.Combat?.GameObject == defender)
			     && fighter.TryGetHeldBladeWorld( out heel, out tip ) )
				return true;
		}

		return false;
	}

	/// <summary>Closest distance between segments p1-q1 and p2-q2.</summary>
	static float SegmentDistance( Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2 )
	{
		var d1 = q1 - p1;
		var d2 = q2 - p2;
		var r = p1 - p2;
		var a = Vector3.Dot( d1, d1 );
		var e = Vector3.Dot( d2, d2 );
		var f = Vector3.Dot( d2, r );
		float s, t;
		if ( a <= 1e-6f && e <= 1e-6f )
			return (p1 - p2).Length;

		if ( a <= 1e-6f )
		{
			s = 0f;
			t = Math.Clamp( f / e, 0f, 1f );
		}
		else
		{
			var c = Vector3.Dot( d1, r );
			if ( e <= 1e-6f )
			{
				t = 0f;
				s = Math.Clamp( -c / a, 0f, 1f );
			}
			else
			{
				var b = Vector3.Dot( d1, d2 );
				var denom = a * e - b * b;
				s = denom > 1e-6f ? Math.Clamp( (b * f - c * e) / denom, 0f, 1f ) : 0f;
				t = (b * s + f) / e;
				if ( t < 0f )
				{
					t = 0f;
					s = Math.Clamp( -c / a, 0f, 1f );
				}
				else if ( t > 1f )
				{
					t = 1f;
					s = Math.Clamp( (b - c) / a, 0f, 1f );
				}
			}
		}

		return ((p1 + d1 * s) - (p2 + d2 * t)).Length;
	}

	/// <summary>0..1: how much of the hand comes from the contact pose (1 through the hold, eased to 0 by the end).</summary>
	float Weight( double now )
	{
		if ( !IsFrozen )
			return 0f;

		float w;
		var t = (float)(now - _frozenAt);
		if ( t < HoldSeconds )
			w = 1f;
		else
		{
			var u = Math.Clamp( (t - HoldSeconds) / ReturnSeconds, 0f, 1f );
			w = 1f - u * u * (3f - 2f * u);
		}

		if ( !double.IsNaN( _releasedAt ) )
			w = MathF.Min( w, _releasedWeight * (1f - Math.Clamp( (float)(now - _releasedAt) / ReleaseFadeSeconds, 0f, 1f )) );
		return w;
	}

	/// <summary>
	/// Where the sword hand goes this frame (world): the contact pose blended into the animated one. False when the
	/// deflect does not move the hand (nothing to solve; the caller clears its overrides once).
	/// </summary>
	public bool TryGetHandTarget( SkinnedModelRenderer body, string handBone, double now, out Vector3 position, out Rotation rotation )
	{
		position = default;
		rotation = Rotation.Identity;
		var w = Weight( now );
		if ( w <= 1e-3f || body is null )
		{
			if ( IsFrozen && (now >= EndsAt || !double.IsNaN( _releasedAt )) )
				Reset();
			return false;
		}

		var bone = body.Model?.Bones?.GetBone( handBone );
		if ( bone is null || !body.TryGetBoneTransformAnimation( bone, out var anim ) )
			return false;

		var frozen = body.Transform.World.ToWorld( _frozenLocal );
		position = Vector3.Lerp( anim.Position, frozen.Position, w );
		rotation = Rotation.Slerp( anim.Rotation, frozen.Rotation, w );
		return true;
	}

	/// <summary>Something else takes the sword arm (a new swing, the guard): the held contact fades out quickly.</summary>
	public void Release( double now )
	{
		if ( !IsFrozen )
		{
			Reset();
			return;
		}

		if ( !double.IsNaN( _releasedAt ) )
			return;

		_releasedWeight = Weight( now );
		_releasedAt = now;
	}

	public void Reset()
	{
		_pendingProgress = -1f;
		_strikeShownAt = double.NaN;
		_defender = null;
		_frozenAt = double.NaN;
		_releasedAt = double.NaN;
		_releasedWeight = 0f;
	}
}
