using Sandbox;

namespace Survival;

/// <summary>
/// The player's pained noise on a damaging hit (Mark 2026-12-17 playtest notes: "When player gets hurt they should make an
/// enngh sound"; since 2026-12-22 his own recordings: 12 takes cut by <c>Tools/sound_import/slice_recordings.py</c>, one
/// picked at random). The host plays it on every peer from <see cref="VitalsAuthority.TryApplyDeltas"/>, at most once per
/// <see cref="HurtGruntMinGapSeconds"/>, and not for a scratch below <see cref="HurtGruntMinDamage"/> (a status tick, a graze).
/// </summary>
public sealed partial class PlayerVitals
{
	public const string HurtGruntSoundPath = "sounds/player/hurt_grunt.sound";
	const float HurtGruntMinGapSeconds = 0.6f;
	const float HurtGruntMinDamage = 3f;

	double _hostNextHurtGruntAt;

	/// <summary>Host: a hit took <paramref name="damage"/> health; grunt unless one just played or it is too small.</summary>
	internal void HostHurtGrunt( float damage )
	{
		if ( !IsHostOrOffline || damage < HurtGruntMinDamage )
			return;

		var now = RealTime.GlobalNow;
		if ( now < _hostNextHurtGruntAt )
			return;
		_hostNextHurtGruntAt = now + HurtGruntMinGapSeconds;

		if ( GameObject.Network is { Active: true } )
			RpcHurtGrunt();
		else
			PlayHurtGruntLocal();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcHurtGrunt() => PlayHurtGruntLocal();

	void PlayHurtGruntLocal()
	{
		var evt = ResourceLibrary.Get<SoundEvent>( HurtGruntSoundPath );
		if ( evt is null )
			return;

		// At the head: a voice, not a body thud.
		var height = Components.Get<PlayerController>() is { IsValid: true } controller ? controller.BodyHeight * 0.9f : 64f;
		Sound.Play( evt, WorldPosition + Vector3.Up * height );
	}
}
