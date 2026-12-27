using Sandbox;

namespace Survival;

/// <summary>The melee exchange outcomes that each get their own sound (Mark 2026-11-14, split 2026-11-16).</summary>
public enum CombatAudioCue : byte
{
	/// <summary>A swing landed on another player.</summary>
	HitPlayer = 0,
	/// <summary>A swing landed on anything else that takes damage (scavs, animals, damageable props).</summary>
	HitOther = 1,
	/// <summary>A light swing stopped by the right guard.</summary>
	Blocked = 2,
	/// <summary>A heavy swing stopped by the right guard (the blocker is stunned).</summary>
	BlockedHeavy = 3,
	/// <summary>A chamber: two blades met, the defender's own swing intercepted the incoming one.</summary>
	Chamber = 4,
	/// <summary>A timed parry: a block pressed just in time (PlayerCombat.ParryWindow.cs).</summary>
	Parry = 5,
}

/// <summary>
/// Combat audio cues (Mark 2026-11-14: "different audio cues for blocked attack, landed a hit, blocked heavy attack,
/// chamber an attack"). The host decides every outcome, so it broadcasts the cue once and every peer plays it at the
/// contact point, always on the <b>attacker's</b> combat component: the swing runtime for a
/// landed hit, <see cref="ServerApplyBlockOutcome"/> for block / heavy block / chamber. A swing that hits nothing has
/// no cue; every swing swooshes as it is unleashed (<see cref="ServerBroadcastSwingSound"/>, Mark 2026-12-21; the old
/// miss-only swoosh was removed 2026-11-16). Each cue has an inspector <see cref="SoundEvent"/> slot; empty slots play the
/// project's own events in <c>Assets/sounds/combat/</c>, synthesised by <c>Tools/combat_sounds/generate_combat_sounds.py</c>:
/// a fleshy thud for a hit on a player and a duller clank for anything else (Mark 2026-11-16: the thud "sounds like we're
/// hitting corrugated metal ... keep that for when we hit anything but another player"; 4 variants each; the player thud
/// is the impact only since 2026-12-22 - its baked-in synthesised "ungh" was a second voice beside the victim's own
/// <see cref="PlayerVitals.HostHurtGrunt"/>, Mark: "Player makes 2 sounds when they get hit ... remove the old one"),
/// a dry stick clack for a block - "CLACK CLACK" (5), clack + wooden clunk for a blocked heavy (3), and a double clack for a
/// chamber, fixed pitch so it is always the same, and a parry "ting" (<c>melee_parry.sound</c>) - two swords meeting - for
/// the timed parry (PlayerCombat.ParryWindow.cs). The events add a little random pitch.
/// </summary>
public partial class PlayerCombat
{
	[Property, Group( "Combat — Audio" ), Title( "Hit a player sound (empty = sounds/combat/melee_hit_player)" )]
	public SoundEvent HitPlayerSound { get; set; }

	[Property, Group( "Combat — Audio" ), Title( "Hit anything else sound (empty = sounds/combat/melee_hit_other)" )]
	public SoundEvent HitOtherSound { get; set; }

	[Property, Group( "Combat — Audio" ), Title( "Blocked sound (empty = sounds/combat/melee_block)" )]
	public SoundEvent BlockedSound { get; set; }

	[Property, Group( "Combat — Audio" ), Title( "Blocked heavy sound (empty = sounds/combat/melee_block_heavy)" )]
	public SoundEvent BlockedHeavySound { get; set; }

	[Property, Group( "Combat — Audio" ), Title( "Chamber sound (empty = sounds/combat/melee_chamber)" )]
	public SoundEvent ChamberSound { get; set; }

	[Property, Group( "Combat — Audio" ), Title( "Parry sound (empty = sounds/combat/melee_parry)" )]
	public SoundEvent ParrySound { get; set; }

	/// <summary>The swoosh of a swing as it is unleashed (Mark's recording, <c>Tools/sound_import/slice_recordings.py</c>).</summary>
	const string SwingSoundPath = "sounds/combat/melee_swing.sound";

	/// <summary>
	/// Host, as a strike starts (<see cref="ServerOnStrikeStarted"/>: the windup is over and the blade is let go): the
	/// swoosh on every peer, at the attacker's chest (Mark 2026-12-21: "whenever an attack is unleashed"). Not a
	/// <see cref="CombatAudioCue"/>: those are exchange outcomes, and a swing that hits nothing still has none.
	/// </summary>
	void ServerBroadcastSwingSound()
	{
		TestSwingSoundCount++;
		var heavy = _serverMeleeAttack is { IsHeavy: true };
		if ( GameObject.Network is { Active: true } )
			RpcPlaySwingSound( heavy );
		else
			PlaySwingSoundLocal( heavy );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcPlaySwingSound( bool heavy ) => PlaySwingSoundLocal( heavy );

	/// <summary>The swoosh; a heavy's is deeper and louder with the swing weight part on (PlayerCombat.CombatFeel.cs).</summary>
	void PlaySwingSoundLocal( bool heavy )
	{
		if ( Application.IsHeadless || ResourceLibrary.Get<SoundEvent>( SwingSoundPath ) is not { } evt )
			return;
		var handle = Sound.Play( evt, WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.2f ) );
		var (pitch, volume) = SwingSoundFor( heavy );
		if ( handle is not null && (pitch != 1f || volume != 1f) )
		{
			handle.Pitch = pitch;
			handle.Volume = volume;
		}
	}

	/// <summary>Host, tests only: how many swings this component has sounded.</summary>
	internal int TestSwingSoundCount { get; private set; }

	/// <summary>Host, tests only: the last cue this component broadcast and how many it has.</summary>
	internal CombatAudioCue TestLastCue { get; private set; }
	internal int TestCueCount { get; private set; }

	/// <summary>The fleshy thud of a weapon landing on a player (no voice: the victim's grunt is <see cref="PlayerVitals.HostHurtGrunt"/>).</summary>
	internal const string HitPlayerSoundDefaultPath = "sounds/combat/melee_hit_player.sound";

	/// <summary>The project event each cue plays when its inspector slot is empty.</summary>
	static string CueDefaultPath( CombatAudioCue cue ) => cue switch
	{
		CombatAudioCue.HitPlayer => HitPlayerSoundDefaultPath,
		CombatAudioCue.HitOther => "sounds/combat/melee_hit_other.sound",
		CombatAudioCue.Blocked => "sounds/combat/melee_block.sound",
		CombatAudioCue.BlockedHeavy => "sounds/combat/melee_block_heavy.sound",
		CombatAudioCue.Parry => "sounds/combat/melee_parry.sound",
		_ => "sounds/combat/melee_chamber.sound",
	};

	SoundEvent CueOverride( CombatAudioCue cue ) => cue switch
	{
		CombatAudioCue.HitPlayer => HitPlayerSound,
		CombatAudioCue.HitOther => HitOtherSound,
		CombatAudioCue.Blocked => BlockedSound,
		CombatAudioCue.BlockedHeavy => BlockedHeavySound,
		CombatAudioCue.Parry => ParrySound,
		_ => ChamberSound,
	};

	/// <summary>Host: play <paramref name="cue"/> at <paramref name="at"/> on every peer.</summary>
	internal void ServerBroadcastCombatCue( CombatAudioCue cue, Vector3 at )
	{
		TestLastCue = cue;
		TestCueCount++;
		if ( GameObject.Network is { Active: true } )
			RpcPlayCombatCue( (byte)cue, at );
		else
			PlayCombatCueLocal( cue, at );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcPlayCombatCue( byte cue, Vector3 at ) => PlayCombatCueLocal( (CombatAudioCue)cue, at );

	void PlayCombatCueLocal( CombatAudioCue cue, Vector3 at )
	{
		DrawCueDebugMarker( cue, at );

		// The event carries its own variants, random pitch and volume.
		var evt = CueOverride( cue ) ?? ResourceLibrary.Get<SoundEvent>( CueDefaultPath( cue ) );
		if ( evt is null )
			return;
		Sound.Play( evt, at );
	}
}
