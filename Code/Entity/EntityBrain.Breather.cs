using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Attacking, a feral taking a breather (<see cref="EntityCombat.IsTakingBreather"/>, <c>EntityCombat.Breather.cs</c>;
/// Mark 2026-12-22: "there should be some breaks in there where they back up a little bit, stop attacking, that kinda
/// thing. I want them to act like last oasis rupus"). First it walks backwards along the line to the target, facing it
/// (the combat turns the body), until it stands <see cref="ScavCombatStyle.BreatherBackOffMeters"/> further out than it
/// stood (at least that far past <see cref="EntityCombat.OutOfReachUnits"/>), at
/// <see cref="ScavCombatStyle.BreatherBackOffMetersPerSecond"/>. Then, with
/// <see cref="ScavCombatStyle.BreatherStrafeMetersPerSecond"/> above 0, it sidesteps round the target on that ring, a random
/// side, switching once at most (half the breathers, partway through; also when a packmate holds that side or the nav mesh
/// ends there); otherwise it stands on the ring. It keeps that distance if the target moves. Every move goes through the
/// nav agent to a point projected on the nav mesh at the target's level, so it never backs off a cliff: no such point, it
/// holds where it is.
/// </summary>
public sealed partial class EntityBrain
{
	/// <summary>Breather: the sidestep goal leads the body by this long of strafing (seconds), at least
	/// <see cref="BreatherStrafeLeadMinUnits"/>.</summary>
	const float BreatherStrafeLeadSeconds = 0.5f, BreatherStrafeLeadMinUnits = 24f;
	/// <summary>Breather: the walk back counts as done this much (seconds) after the time it should take, wherever it got.</summary>
	const float BreatherBackOffSlackSeconds = 0.6f;
	/// <summary>Breather: a goal the nav mesh only has more than this (units) above or below the target is not walked to.</summary>
	const float BreatherNavLevelUnits = 48f;

	/// <summary>The <see cref="EntityCombat.BreatherStartedAt"/> its moves were set up for.</summary>
	double _breatherSetUpFor = -1d;
	/// <summary>The breather's ring (units, centre to centre before the body radius, like <see cref="FeralStepOnLine"/>).</summary>
	float _breatherRingUnits;
	double _breatherBackOffUntil;
	int _breatherStrafeDir = 1;
	double _breatherSwitchAt = double.MaxValue;
	bool _breatherSwitched;

	/// <summary>Set the breather's moves up once per breather (also before the leave-range check reads its ring).</summary>
	void EnsureBreatherSetUp( float dist )
	{
		var combat = EntityCombat;
		if ( combat is null || _breatherSetUpFor == combat.BreatherStartedAt )
			return;

		var st = combat.CurrentStyle;
		_breatherSetUpFor = combat.BreatherStartedAt;
		// Rolled per breather: hop out, or stay put in reach and wait (BreatherHopChance).
		var hop = Sandbox.Game.Random.Float( 0f, 1f ) < Math.Clamp( st.BreatherHopChance, 0f, 1f );
		var backMeters = hop ? Math.Max( 0f, st.BreatherBackOffMeters ) : 0f;
		var back = TerrainWorldUnits.MetersToEngine( backMeters );
		_breatherRingUnits = hop
			? Math.Max( dist - TargetBodyRadiusUnits, combat.OutOfReachUnits ) + back
			: Math.Max( 0f, dist - TargetBodyRadiusUnits );
		combat.BreatherStaysPut = !hop;
		var pace = Math.Max( 0.1f, st.BreatherBackOffMetersPerSecond );
		_breatherBackOffUntil = Time.NowDouble + backMeters / pace + BreatherBackOffSlackSeconds;
		_breatherStrafeDir = Sandbox.Game.Random.Int( 0, 1 ) == 0 ? -1 : 1;
		_breatherSwitched = false;
		var length = combat.BreatherSeconds;
		_breatherSwitchAt = Sandbox.Game.Random.Float( 0f, 1f ) < 0.5f
			? Time.NowDouble + length * Sandbox.Game.Random.Float( 0.35f, 0.75f )
			: double.MaxValue;
		_nextStepInAt = 0d;
		// +1 walks the bearing round counter-clockwise (seen from above): to its right while it faces the target.
		combat.Duel( $"breather moves: back to {(_breatherRingUnits + TargetBodyRadiusUnits) / 40f:0.0} m, then {(st.BreatherStrafeMetersPerSecond > 0f ? $"sidestep to its {(_breatherStrafeDir > 0 ? "right" : "left")}{(_breatherSwitchAt < double.MaxValue ? ", one switch" : "")}" : "stand")}" );
	}

	/// <summary>Attacking, a feral taking a breather: the walk back, then the slow sidestep (see the class summary).</summary>
	void TickFeralBreather( float dist )
	{
		EnsureBreatherSetUp( dist );
		var st = EntityCombat.CurrentStyle;
		var now = Time.NowDouble;
		var want = _breatherRingUnits + TargetBodyRadiusUnits;
		var backPace = TerrainWorldUnits.MetersToEngine( Math.Max( 0.1f, st.BreatherBackOffMetersPerSecond ) );
		var strafe = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, st.BreatherStrafeMetersPerSecond ) );

		var backingOff = now < _breatherBackOffUntil && dist < want - FeralLineToleranceUnits;
		var offRing = MathF.Abs( dist - want ) > TerrainWorldUnits.MetersToEngine( FeralLineRunMeters );
		if ( backingOff || offRing || strafe <= 0f )
		{
			// Along the line: back out (or keep the ring if the target moved), standing still once there.
			var far = dist > want + TerrainWorldUnits.MetersToEngine( FeralLineRunMeters );
			ApplyAgentSpeedUnits( far ? Math.Max( 160f, ChaseMoveSpeed ) : backPace );
			if ( MathF.Abs( dist - want ) <= FeralLineToleranceUnits )
			{
				if ( Agent is { IsNavigating: true } )
					Agent.Stop();
				return;
			}

			if ( now < _nextStepInAt || !IsNavAgentReady() )
				return;

			_nextStepInAt = now + FeralLineRepathSeconds;
			if ( TryBreatherRingPoint( CurrentSideBearing(), _breatherRingUnits, out var linePoint ) )
				Agent.MoveTo( linePoint );
			else if ( Agent is { IsNavigating: true } )
				Agent.Stop();   // nothing on the nav mesh behind it at the target's level (a drop): it holds
			return;
		}

		if ( !_breatherSwitched && now >= _breatherSwitchAt )
			SwitchBreatherSide( "partway" );

		if ( now < _nextStepInAt || !IsNavAgentReady() )
			return;

		_nextStepInAt = now + FeralLineRepathSeconds;
		ApplyAgentSpeedUnits( strafe );
		var lead = Math.Max( BreatherStrafeLeadMinUnits, strafe * BreatherStrafeLeadSeconds );
		for ( var attempt = 0; attempt < 2; attempt++ )
		{
			var bearing = CurrentSideBearing() + _breatherStrafeDir * lead / Math.Max( want, 1f ) * 180f / MathF.PI;
			if ( EntityAttackSlots.TryMoveBearing( _target, this, bearing )
			     && TryBreatherRingPoint( bearing, _breatherRingUnits, out var goal ) )
			{
				Agent.MoveTo( goal );
				return;
			}

			// A packmate holds that side, or the nav mesh ends there: the other way (its one switch), else it stands.
			if ( _breatherSwitched )
				break;
			SwitchBreatherSide( "blocked" );
		}

		if ( Agent is { IsNavigating: true } )
			Agent.Stop();
	}

	void SwitchBreatherSide( string why )
	{
		_breatherSwitched = true;
		_breatherStrafeDir = -_breatherStrafeDir;
		_nextStepInAt = 0d;
		EntityCombat?.Duel( $"breather sidestep switches to its {(_breatherStrafeDir > 0 ? "right" : "left")} ({why})" );
	}

	/// <summary>World yaw from the target out to where it stands (the way it faces, reversed, when on top of it).</summary>
	float CurrentSideBearing()
	{
		var from = (GameObject.WorldPosition - _target.WorldPosition).WithZ( 0f );
		return from.LengthSquared > 1f
			? MathF.Atan2( from.y, from.x ) * 180f / MathF.PI
			: GameObject.WorldRotation.Angles().yaw + 180f;
	}

	/// <summary>The point <paramref name="ringUnits"/> out from the target on <paramref name="bearing"/>, on the nav mesh at
	/// the target's level. False when there is none (off a ledge, into water) or the target is not on the nav mesh.</summary>
	bool TryBreatherRingPoint( float bearing, float ringUnits, out Vector3 point )
	{
		point = default;
		var live = GetLiveChasePoint( _target );
		if ( !_chaseGoalReachesTarget || !Scene.IsValid() )
			return false;

		var rad = bearing * MathF.PI / 180f;
		var goal = live + new Vector3( MathF.Cos( rad ), MathF.Sin( rad ), 0f ) * ringUnits;
		if ( !EntityNavMeshUtility.TryProjectToNavMesh( Scene, goal, out var onNav, NavProjectTier.Fast )
		     || MathF.Abs( onNav.z - live.z ) > BreatherNavLevelUnits )
			return false;

		point = onNav;
		return true;
	}
}
