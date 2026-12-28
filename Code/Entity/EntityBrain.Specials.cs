using System;

namespace Survival;

/// <summary>
/// Feral special moves (2026-12-24, Mark: "add some sample models for all the robot types, entity types I've listed up including
/// all animations for the entity states"; the moves are the design doc's):
/// <list type="bullet">
/// <item><b>Howler call</b>: the first time a Howler starts hunting (Chasing) it stops, cups its hands to its mouth and calls
/// (<c>feral_call</c>, 2 s). Part way in, every living feral within <see cref="HowlerCallRadiusMeters"/> (100 m) is set on the
/// Howler's target (<see cref="HostProvoke"/>). Once per hunt, with a cooldown.</item>
/// <item><b>Rager charge and bash</b>: a Rager (EntityCombat.FeralBody "Rager") hunting a player it can see 5-14 m away
/// charges at 1.7x its run (the run clip), up to 2.5 s; in reach it plants and drives its shoulder in (<c>feral_bash</c>,
/// 0.9 s). At 0.25 s the bash lands if the target is still in reach and in front: heavy, unblockable, a hard stun and a
/// stagger (<see cref="PlayerCombat.HostLandFeralBash"/>). Step aside to dodge it. Cooldown 9 s from the start of the charge.</item>
/// </list>
/// Host only; <see cref="SpecialMove"/> syncs so every peer's own body plays the clip (EntityCombat.OwnBody.cs). Not compiled
/// or tested when written (cloud session): numbers are first guesses.
/// </summary>
public sealed partial class EntityBrain
{
	public const byte SpecialNone = 0;
	public const byte SpecialCall = 1;
	public const byte SpecialCharge = 2;
	public const byte SpecialBash = 3;

	/// <summary>Host → everyone: the special move running now (0 none, 1 Howler call, 2 Rager charge, 3 Rager bash).</summary>
	[Sync( SyncFlags.FromHost )] public byte SpecialMove { get; private set; }

	[Property, Group( "Specials" )] public float HowlerCallSeconds { get; set; } = 2f;
	[Property, Group( "Specials" )] public float HowlerCallAtSeconds { get; set; } = 0.7f;
	[Property, Group( "Specials" )] public float HowlerCallRadiusMeters { get; set; } = 100f;
	[Property, Group( "Specials" )] public float HowlerCallCooldownSeconds { get; set; } = 30f;

	[Property, Group( "Specials" )] public float RagerChargeMinMeters { get; set; } = 5f;
	[Property, Group( "Specials" )] public float RagerChargeMaxMeters { get; set; } = 14f;
	[Property, Group( "Specials" )] public float RagerChargeSpeedScale { get; set; } = 1.7f;
	[Property, Group( "Specials" )] public float RagerChargeMaxSeconds { get; set; } = 2.5f;
	[Property, Group( "Specials" )] public float RagerChargeCooldownSeconds { get; set; } = 9f;
	[Property, Group( "Specials" )] public float RagerBashReachMeters { get; set; } = 1.8f;
	[Property, Group( "Specials" )] public float RagerBashSeconds { get; set; } = 0.9f;
	[Property, Group( "Specials" )] public float RagerBashHitAtSeconds { get; set; } = 0.25f;
	[Property, Group( "Specials" )] public float RagerBashDamage { get; set; } = 40f;
	[Property, Group( "Specials" )] public float RagerBashStunSeconds { get; set; } = 1.6f;
	[Property, Group( "Specials" )] public float RagerBashStaggerSeconds { get; set; } = 2f;

	double _specialStartedAt;
	double _nextHowlerCallAt;
	double _nextRagerChargeAt;
	bool _specialHit;
	bool _howlerCalledThisHunt;

	bool IsHowler => Vitals is { EnemyType: EnemyType.Howler };

	bool IsRager => EntityCombat is not null
	                && string.Equals( EntityCombat.FeralBody?.Trim(), "Rager", StringComparison.OrdinalIgnoreCase );

	/// <summary>Host, each tick before the attack and state logic: true while a special move owns the body.</summary>
	bool TickSpecials()
	{
		var now = Time.NowDouble;
		if ( SpecialMove != SpecialNone )
			return TickRunningSpecial( now );

		// Null Gaze: no special move starts while it holds (EntityBrain.Augments.cs).
		if ( SpecialsNulled )
			return false;

		if ( _state is not (EnemyAiState.Chasing or EnemyAiState.Attacking) )
		{
			_howlerCalledThisHunt = false;
			return false;
		}

		if ( _state != EnemyAiState.Chasing || !_target.IsValid() || !IsValidPlayerTarget( _target ) )
			return false;

		if ( IsHowler && !_howlerCalledThisHunt && now >= _nextHowlerCallAt )
		{
			_howlerCalledThisHunt = true;
			_nextHowlerCallAt = now + HowlerCallCooldownSeconds;
			BeginSpecial( SpecialCall, now );
			return true;
		}

		if ( IsRager && now >= _nextRagerChargeAt && EntityCombat is not { IsMovementLocked: true } )
		{
			var meters = TargetMeters();
			if ( meters >= RagerChargeMinMeters && meters <= RagerChargeMaxMeters && HasGeometricLos( _target ) )
			{
				_nextRagerChargeAt = now + RagerChargeCooldownSeconds;
				BeginSpecial( SpecialCharge, now );
				return true;
			}
		}

		return false;
	}

	float TargetMeters() =>
		_target.IsValid() ? Vector3.DistanceBetween( GameObject.WorldPosition.WithZ( 0f ), _target.WorldPosition.WithZ( 0f ) )
		                    / Math.Max( 1f, TerrainWorldUnits.MetersToEngine( 1f ) ) : float.MaxValue;

	void BeginSpecial( byte move, double now )
	{
		SpecialMove = move;
		_specialStartedAt = now;
		_specialHit = false;
		if ( move == SpecialCharge )
			ApplyAgentSpeedUnits( Math.Max( 160f, ChaseMoveSpeed ) * RagerChargeSpeedScale );
		else
			Agent?.Stop();
		if ( _target.IsValid() )
			Locomotion?.SetLookTarget( _target );
	}

	/// <summary>Host: stop any special move (stunned, knocked down, dead, target gone).</summary>
	void CancelSpecial()
	{
		if ( SpecialMove == SpecialNone )
			return;
		SpecialMove = SpecialNone;
		ApplyAgentSpeed( run: true );
	}

	bool TickRunningSpecial( double now )
	{
		var t = (float)(now - _specialStartedAt);
		switch ( SpecialMove )
		{
			case SpecialCall:
				Agent?.Stop();
				if ( !_specialHit && t >= HowlerCallAtSeconds )
				{
					_specialHit = true;
					HostHowlerCall();
				}
				if ( t >= HowlerCallSeconds )
				{
					CancelSpecial();
					return false;
				}
				return true;

			case SpecialCharge:
				if ( !_target.IsValid() || !IsValidPlayerTarget( _target ) || t >= RagerChargeMaxSeconds )
				{
					CancelSpecial();
					return false;
				}
				if ( TargetMeters() <= RagerBashReachMeters )
				{
					BeginSpecial( SpecialBash, now );
					return true;
				}
				if ( IsNavAgentReady() )
					Agent.MoveTo( _target.WorldPosition );
				return true;

			case SpecialBash:
				Agent?.Stop();
				if ( !_specialHit && t >= RagerBashHitAtSeconds )
				{
					_specialHit = true;
					HostLandRagerBash();
				}
				if ( t >= RagerBashSeconds )
				{
					CancelSpecial();
					return false;
				}
				return true;
		}

		CancelSpecial();
		return false;
	}

	void HostHowlerCall()
	{
		if ( !_target.IsValid() || Scene is null )
			return;

		var radius = TerrainWorldUnits.MetersToEngine( HowlerCallRadiusMeters );
		var called = 0;
		foreach ( var other in Scene.GetAllComponents<EntityBrain>() )
		{
			if ( other == this || !other.IsValid() || other.Vitals is null || other.Vitals.IsDead || other.Vitals.Kind != EntityKind.Feral )
				continue;
			if ( Vector3.DistanceBetween( other.GameObject.WorldPosition, GameObject.WorldPosition ) > radius )
				continue;
			other.HostProvoke( _target );
			called++;
		}

		Log.Info( $"[Howler] {GameObject.Name}: called {called} feral(s) within {HowlerCallRadiusMeters:0} m onto {_target.Name}" );
	}

	void HostLandRagerBash()
	{
		if ( !_target.IsValid() || EntityCombat?.Combat is not { IsValid: true } combat )
			return;

		var offset = (_target.WorldPosition - GameObject.WorldPosition).WithZ( 0f );
		var meters = offset.Length / Math.Max( 1f, TerrainWorldUnits.MetersToEngine( 1f ) );
		// A little slack past the reach for the lunge; in front only, so a sidestep dodges it.
		if ( meters > RagerBashReachMeters + 0.5f || (offset.Length > 1f && Vector3.Dot( offset.Normal, GameObject.WorldRotation.Forward.WithZ( 0f ).Normal ) < 0.35f) )
		{
			Log.Info( $"[Rager] {GameObject.Name}: bash missed ({meters:0.0} m)" );
			return;
		}

		if ( !CombatAuthority.TryFindDamageable( _target, out var receiver ) || receiver is not DamageReceiver dmg )
			return;

		combat.HostLandFeralBash( dmg, RagerBashDamage, RagerBashStunSeconds, RagerBashStaggerSeconds );
	}
}
