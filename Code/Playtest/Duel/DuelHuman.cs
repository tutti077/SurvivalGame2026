#nullable disable
using System;

namespace Survival;

/// <summary>
/// One person's timing, drawn from a <see cref="DuelHumanProfile"/>: an ex-Gaussian simple reaction time (normal + an
/// exponential tail, the right-skewed shape real reaction times have), plus Hick's-law choice cost for the 3-way side read,
/// the mouse move and the screen / input lag. Seeded, so a run can be repeated.
/// </summary>
sealed class DuelHuman
{
	static readonly float Log2Of3 = MathF.Log2( 3f );

	readonly Random _rng;

	public DuelHumanProfile Profile { get; }

	public DuelHuman( DuelHumanProfile profile, int seed )
	{
		Profile = profile ?? new DuelHumanProfile();
		_rng = new Random( seed );
	}

	public float Uniform() => (float)_rng.NextDouble();

	public bool Roll( float chance ) => chance > 0f && _rng.NextDouble() < chance;

	public float Range( float min, float max ) => max <= min ? min : min + (max - min) * Uniform();

	public int Pick( int count ) => count <= 1 ? 0 : _rng.Next( count );

	float Gauss( float mean, float sd )
	{
		// Box-Muller.
		var u1 = 1.0 - _rng.NextDouble();
		var u2 = _rng.NextDouble();
		var z = Math.Sqrt( -2.0 * Math.Log( u1 ) ) * Math.Sin( 2.0 * Math.PI * u2 );
		return mean + sd * (float)z;
	}

	float Exponential( float mean ) => mean <= 0f ? 0f : -mean * MathF.Log( 1f - Uniform() * 0.999999f );

	/// <summary>Simple visual reaction: seeing one expected thing happen (floored at 0.1 s, faster is a guess).</summary>
	public float SimpleReaction() =>
		MathF.Max( 0.1f, Gauss( Profile.RtMuSeconds, Profile.RtSigmaSeconds ) + Exponential( Profile.RtTauSeconds ) );

	/// <summary>The red marker comes up -> pick one of three sides -> mouse to it -> the press reaches the game.</summary>
	public float SideRead() =>
		SimpleReaction() + Profile.HickSecondsPerBit * Log2Of3 + Profile.MotorSeconds + Profile.SystemLagSeconds;

	/// <summary>An expected event answered with one click (a riposte after your own block, a punish): no side choice.</summary>
	public float Click() => SimpleReaction() + Profile.MotorSeconds * 0.5f + Profile.SystemLagSeconds;

	/// <summary>The mean of <see cref="SideRead"/> (for the report).</summary>
	public float MeanSideRead =>
		Profile.RtMuSeconds + Profile.RtTauSeconds + Profile.HickSecondsPerBit * Log2Of3 + Profile.MotorSeconds + Profile.SystemLagSeconds;

	/// <summary>Speed-accuracy: a read with under 0.15 s to spare goes to the wrong side more often.</summary>
	public bool WrongSide( float slackSeconds )
	{
		var pressure = Math.Clamp( 1f - slackSeconds / 0.15f, 0f, 1f );
		return Roll( Profile.WrongSideBase + Profile.WrongSidePressure * pressure );
	}

	public bool Lapse() => Roll( Profile.LapseChance );

	public bool Anticipates() => Roll( Profile.AnticipateChance );

	public float GuardReleaseDelay() => Range( Profile.GuardReleaseMinSeconds, Profile.GuardReleaseMaxSeconds );
}
