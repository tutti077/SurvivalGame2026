using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Placeholder animal voices (Mark 2026-12-17, Playtest notes "sounds"). Three events per species in
/// <c>Assets/sounds/animals/&lt;species&gt;_{call,alarm,hurt}.sound</c>, synthesised by
/// <c>Tools/world_sounds/generate_world_sounds.py</c>. The host decides when an animal makes a sound and broadcasts it
/// with a position (a static RPC, because a dying animal's object is destroyed the same frame):
/// <list type="bullet">
/// <item><b>call</b>: now and then while idle, wandering or grazing with a player within 60 m (birds every 8-25 s, the rest every 30-120 s).</item>
/// <item><b>alarm</b>: on becoming alerted, tracking, attacking or fleeing (at most once every 1.5 s).</item>
/// <item><b>hurt</b>: on taking damage, and once more, lower, on death.</item>
/// </list>
/// Stingrays and largemouth bass are silent. Console <c>animal_voices_toggle</c> turns them off.
/// </summary>
public sealed partial class AnimalBrain
{
	public static bool VoicesEnabled { get; set; } = true;

	const byte VoiceCall = 0;
	const byte VoiceAlarm = 1;
	const byte VoiceHurt = 2;
	const byte VoiceDeath = 3;
	/// <summary>The long howl played when a restBehaviors row starts the "howl" clip (wolf, coyote; 2026-12-24).</summary>
	const byte VoiceHowl = 4;

	const float VoiceCallPlayerRangeMeters = 60f;
	const double VoiceAlarmCooldownSeconds = 1.5;

	double _nextVoiceCallAt;
	double _nextVoiceAlarmAt;

	static bool IsSilentSpecies( AnimalSpecies species )
		=> species is AnimalSpecies.Stingray or AnimalSpecies.Largemouth;

	static bool IsBirdSpecies( AnimalSpecies species )
		=> species is AnimalSpecies.Jay or AnimalSpecies.Raven or AnimalSpecies.Vulture or AnimalSpecies.Eagle
			or AnimalSpecies.Seagull;

	static string VoiceEventPath( AnimalSpecies species, byte kind )
	{
		var name = species.ToString().ToLowerInvariant();
		var suffix = kind switch
		{
			VoiceCall => "call",
			VoiceAlarm => "alarm",
			VoiceHowl => "howl",
			_ => "hurt",
		};
		return $"sounds/animals/{name}_{suffix}.sound";
	}

	/// <summary>Host: the state machine just entered <paramref name="next"/>.</summary>
	void VoiceOnEnterState( AnimalAiState next, AnimalAiState previous )
	{
		if ( next == previous )
			return;
		if ( next is not (AnimalAiState.Alerted or AnimalAiState.Tracking or AnimalAiState.Attacking or AnimalAiState.Fleeing) )
			return;
		if ( Time.NowDouble < _nextVoiceAlarmAt )
			return;

		_nextVoiceAlarmAt = Time.NowDouble + VoiceAlarmCooldownSeconds;
		HostVoice( VoiceAlarm );
	}

	/// <summary>Host, from <see cref="OnUpdate"/>: an occasional call while calm and someone is near enough to hear it.</summary>
	void TickVoiceIdleCall()
	{
		if ( !VoicesEnabled || IsSilentSpecies( Species ) )
			return;
		if ( _state is not (AnimalAiState.Idle or AnimalAiState.Wander or AnimalAiState.Graze) )
			return;

		var now = Time.NowDouble;
		if ( _nextVoiceCallAt <= 0d )
		{
			_nextVoiceCallAt = now + NextCallGapSeconds();
			return;
		}
		if ( now < _nextVoiceCallAt )
			return;

		_nextVoiceCallAt = now + NextCallGapSeconds();
		if ( !AnyPlayerWithin( TerrainWorldUnits.MetersToEngine( VoiceCallPlayerRangeMeters ) ) )
			return;

		HostVoice( VoiceCall );
	}

	double NextCallGapSeconds()
		=> IsBirdSpecies( Species ) ? Sandbox.Game.Random.Float( 8f, 25f ) : Sandbox.Game.Random.Float( 30f, 120f );

	bool AnyPlayerWithin( float rangeEngine )
	{
		var pos = WorldPosition;
		var rangeSq = rangeEngine * rangeEngine;
		foreach ( var player in Scene.GetAllComponents<PlayerMovement>() )
		{
			if ( (player.WorldPosition - pos).LengthSquared <= rangeSq )
				return true;
		}
		return false;
	}

	/// <summary>Host: broadcasts one of this animal's sounds at its position.</summary>
	void HostVoice( byte kind )
	{
		if ( !VoicesEnabled || IsSilentSpecies( Species ) || (!CanRunHostLogic() && kind != VoiceDeath) )
			return;

		var at = WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.5f );
		if ( GameObject.Network is { Active: true } )
			RpcAnimalVoice( at, (int)Species, kind );
		else
			PlayVoiceLocal( at, Species, kind );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void RpcAnimalVoice( Vector3 at, int species, byte kind )
		=> PlayVoiceLocal( at, (AnimalSpecies)species, kind );

	static void PlayVoiceLocal( Vector3 at, AnimalSpecies species, byte kind )
	{
		if ( Application.IsHeadless || !VoicesEnabled )
			return;

		var evt = ResourceLibrary.Get<SoundEvent>( VoiceEventPath( species, kind ) );
		if ( evt is null )
			return;

		var handle = Sound.Play( evt, at );
		if ( handle is not null && kind == VoiceDeath )
			handle.Pitch *= 0.85f;
	}

	[ConCmd( "animal_voices_toggle" )]
	static void AnimalVoicesToggleCommand()
	{
		VoicesEnabled = !VoicesEnabled;
		Log.Info( $"[AnimalBrain] voices {(VoicesEnabled ? "on" : "off")}" );
	}
}
