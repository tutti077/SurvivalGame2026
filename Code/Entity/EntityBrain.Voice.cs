using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Feral voices (Mark 2026-12-20, Prompts tab: "Need to add a noise for Scavs bonebacks and feral chieftain to make.";
/// 2026-12-21 Playtest notes: his own recordings for the alert, the spot and the hurt). The host decides when a feral
/// makes a sound and broadcasts it with a position (a static RPC, as a dying feral's object can go the same frame):
/// <list type="bullet">
/// <item><b>call</b>: a mutter now and then while idle or wandering with a player within 40 m (every 20-60 s). Still the
/// synthesised placeholder, one set per feral: <c>sounds/ferals/&lt;feral&gt;_call.sound</c>
/// (<c>Tools/feral_sounds/generate_feral_sounds.py</c>).</item>
/// <item><b>alert</b>: when it first notices something, as the "?" comes up over its head (<see cref="Awareness"/> 0 to 1;
/// at most once every 4 s). <c>sounds/ferals/feral_alert.sound</c>.</item>
/// <item><b>spot</b>: when it sees the player and the "!" comes up (<see cref="Awareness"/> to 2; at most once every 4 s).
/// <c>sounds/ferals/feral_spot.sound</c>.</item>
/// <item><b>hurt</b>: on a damaging hit (at most once every 0.35 s), and once more, lower, on death.
/// <c>sounds/ferals/feral_hurt.sound</c>.</item>
/// </list>
/// Alert, spot and hurt are one recording each for every feral (cut by <c>Tools/sound_import/slice_recordings.py</c>),
/// pitched by who makes it (<see cref="FeralVoicePitch"/>: the scav a little higher, the chieftain lowest). Which feral:
/// the body on the prefab (<see cref="EntityCombat.FeralBody"/>, "Chieftain"), else the enemy type ("Scav", "Boneback").
/// A type with no voice (Howler, PatrolBot) stays silent. Console <c>feral_voices_toggle</c> turns them off.
/// </summary>
public sealed partial class EntityBrain
{
	public static bool FeralVoicesEnabled { get; set; } = true;

	const byte FeralVoiceCall = 0;
	const byte FeralVoiceSpot = 1;
	const byte FeralVoiceHurt = 2;
	const byte FeralVoiceDeath = 3;
	const byte FeralVoiceAlert = 4;

	const float FeralVoiceCallPlayerRangeMeters = 40f;
	const double FeralVoiceAwarenessCooldownSeconds = 4.0;
	const double FeralVoiceHurtCooldownSeconds = 0.35;

	double _nextFeralCallAt;
	double _nextFeralAlertAt;
	double _nextFeralSpotAt;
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

	/// <summary>
	/// Host, from <see cref="TickAwareness"/> as the overhead mark changes: the alert noise when the "?" comes up from
	/// nothing, the spot noise when the "!" comes up.
	/// </summary>
	void FeralVoiceOnAwareness( byte previous, byte level )
	{
		var now = Time.NowDouble;
		if ( level == 1 && previous == 0 )
		{
			if ( now < _nextFeralAlertAt )
				return;
			_nextFeralAlertAt = now + FeralVoiceAwarenessCooldownSeconds;
			HostFeralVoice( FeralVoiceAlert );
		}
		else if ( level == 2 && previous < 2 )
		{
			if ( now < _nextFeralSpotAt )
				return;
			_nextFeralSpotAt = now + FeralVoiceAwarenessCooldownSeconds;
			HostFeralVoice( FeralVoiceSpot );
		}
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

		var path = kind switch
		{
			FeralVoiceCall => $"sounds/ferals/{name}_call.sound",
			FeralVoiceAlert => "sounds/ferals/feral_alert.sound",
			FeralVoiceSpot => "sounds/ferals/feral_spot.sound",
			_ => "sounds/ferals/feral_hurt.sound",
		};
		var evt = ResourceLibrary.Get<SoundEvent>( path );
		if ( evt is null )
			return;

		var handle = Sound.Play( evt, at );
		if ( handle is null || kind == FeralVoiceCall )
			return;

		// One recording for every feral: who makes it sets the pitch, and a death is lower still.
		handle.Pitch *= FeralVoicePitch( name ) * (kind == FeralVoiceDeath ? 0.82f : 1f);
	}

	/// <summary>The pitch of the shared recordings per feral: the skinny scav a little higher, the chieftain lowest.</summary>
	static float FeralVoicePitch( string name ) => name switch
	{
		"scav" => 1.06f,
		"boneback" => 0.94f,
		"chieftain" => 0.8f,
		_ => 1f,
	};

	[ConCmd( "feral_voices_toggle" )]
	static void FeralVoicesToggleCommand()
	{
		FeralVoicesEnabled = !FeralVoicesEnabled;
		Log.Info( $"[EntityBrain] feral voices {(FeralVoicesEnabled ? "on" : "off")}" );
	}
}
