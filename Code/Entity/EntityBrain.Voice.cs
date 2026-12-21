using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Placeholder feral voices (Mark 2026-12-20, Prompts tab: "Need to add a noise for Scavs bonebacks and feral chieftain to
/// make."). Three events per feral in <c>Assets/sounds/ferals/&lt;feral&gt;_{call,alarm,hurt}.sound</c>, synthesised by
/// <c>Tools/feral_sounds/generate_feral_sounds.py</c>, as the animals have (<see cref="AnimalBrain"/> voices). The host
/// decides when a feral makes a sound and broadcasts it with a position (a static RPC, as a dying feral's object can go
/// the same frame):
/// <list type="bullet">
/// <item><b>call</b>: a mutter now and then while idle or wandering with a player within 40 m (every 20-60 s).</item>
/// <item><b>alarm</b>: a war cry when it starts chasing a player from calm or searching (at most once every 4 s).</item>
/// <item><b>hurt</b>: on a damaging hit (at most once every 0.35 s), and once more, lower, on death.</item>
/// </list>
/// Which voice: the body on the prefab (<see cref="EntityCombat.FeralBody"/>, "Chieftain"), else the enemy type ("Scav",
/// "Boneback"). A type with no sound files (Howler, PatrolBot) stays silent. Console <c>feral_voices_toggle</c> turns them off.
/// </summary>
public sealed partial class EntityBrain
{
	public static bool FeralVoicesEnabled { get; set; } = true;

	const byte FeralVoiceCall = 0;
	const byte FeralVoiceAlarm = 1;
	const byte FeralVoiceHurt = 2;
	const byte FeralVoiceDeath = 3;

	const float FeralVoiceCallPlayerRangeMeters = 40f;
	const double FeralVoiceAlarmCooldownSeconds = 4.0;
	const double FeralVoiceHurtCooldownSeconds = 0.35;

	double _nextFeralCallAt;
	double _nextFeralAlarmAt;
	double _nextFeralHurtAt;

	/// <summary>"scav", "boneback", "chieftain", or null for a feral with no voice.</summary>
	string FeralVoiceName()
	{
		var body = EntityCombat?.FeralBody;
		if ( !string.IsNullOrWhiteSpace( body ) )
			return body.Trim().ToLowerInvariant();

		return Vitals?.EnemyType switch
		{
			EnemyType.Scav => "scav",
			EnemyType.Boneback => "boneback",
			_ => null,
		};
	}

	bool IsFeralVoiceHost()
	{
		if ( !GameObject.IsValid() || GameObject.IsProxy )
			return false;
		return GameObject.Network is not { Active: true } || Networking.IsHost;
	}

	/// <summary>Host, from <see cref="EnterState"/>: a war cry when the chase starts from calm or searching.</summary>
	void FeralVoiceOnEnterState( EnemyAiState next, EnemyAiState previous )
	{
		if ( next != EnemyAiState.Chasing || previous is EnemyAiState.Chasing or EnemyAiState.Attacking )
			return;
		if ( Time.NowDouble < _nextFeralAlarmAt )
			return;

		_nextFeralAlarmAt = Time.NowDouble + FeralVoiceAlarmCooldownSeconds;
		HostFeralVoice( FeralVoiceAlarm );
	}

	/// <summary>Host, from <see cref="OnUpdate"/>: an occasional mutter while calm and someone is near enough to hear it.</summary>
	void TickFeralVoiceIdleCall()
	{
		if ( !FeralVoicesEnabled || _state is not (EnemyAiState.Idle or EnemyAiState.Wander) )
			return;

		var now = Time.NowDouble;
		if ( _nextFeralCallAt <= 0d )
		{
			_nextFeralCallAt = now + Sandbox.Game.Random.Float( 20f, 60f );
			return;
		}
		if ( now < _nextFeralCallAt )
			return;

		_nextFeralCallAt = now + Sandbox.Game.Random.Float( 20f, 60f );
		var range = TerrainWorldUnits.MetersToEngine( FeralVoiceCallPlayerRangeMeters );
		var pos = WorldPosition;
		foreach ( var player in Scene.GetAllComponents<PlayerMovement>() )
		{
			if ( (player.WorldPosition - pos).LengthSquared <= range * range )
			{
				HostFeralVoice( FeralVoiceCall );
				return;
			}
		}
	}

	/// <summary>Host, from <see cref="OnDamaged"/>: a pained bark, not more than one every 0.35 s.</summary>
	void FeralVoiceOnDamaged()
	{
		if ( Vitals is { IsDead: true } || Time.NowDouble < _nextFeralHurtAt )
			return;

		_nextFeralHurtAt = Time.NowDouble + FeralVoiceHurtCooldownSeconds;
		HostFeralVoice( FeralVoiceHurt );
	}

	/// <summary>Host: broadcasts one of this feral's sounds at its head.</summary>
	void HostFeralVoice( byte kind )
	{
		if ( !FeralVoicesEnabled || !IsFeralVoiceHost() )
			return;

		var name = FeralVoiceName();
		if ( name is null )
			return;

		var at = WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.5f );
		if ( GameObject.Network is { Active: true } )
			RpcFeralVoice( at, name, kind );
		else
			PlayFeralVoiceLocal( at, name, kind );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void RpcFeralVoice( Vector3 at, string name, byte kind ) => PlayFeralVoiceLocal( at, name, kind );

	static void PlayFeralVoiceLocal( Vector3 at, string name, byte kind )
	{
		if ( Application.IsHeadless || !FeralVoicesEnabled || string.IsNullOrWhiteSpace( name ) )
			return;

		var suffix = kind switch
		{
			FeralVoiceCall => "call",
			FeralVoiceAlarm => "alarm",
			_ => "hurt",
		};
		var evt = ResourceLibrary.Get<SoundEvent>( $"sounds/ferals/{name}_{suffix}.sound" );
		if ( evt is null )
			return;

		var handle = Sound.Play( evt, at );
		if ( handle is not null && kind == FeralVoiceDeath )
			handle.Pitch *= 0.82f;
	}

	[ConCmd( "feral_voices_toggle" )]
	static void FeralVoicesToggleCommand()
	{
		FeralVoicesEnabled = !FeralVoicesEnabled;
		Log.Info( $"[EntityBrain] feral voices {(FeralVoicesEnabled ? "on" : "off")}" );
	}
}
