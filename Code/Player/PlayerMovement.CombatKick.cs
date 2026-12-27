using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The combat feel's camera moves (Mark 2026-12-27, "Yeah can you add all of these?"), on the camera of the machine that
/// drives this pawn only, as an offset on the finished camera transform (<c>PostCameraSetup</c>, after the pod shake), never
/// on <c>EyeAngles</c> or the root - the aim does not move.
/// <list type="bullet">
/// <item><b>Kick</b> (<see cref="AddCombatKick"/>, from the host's impact notice, PlayerCombat.CombatFeel.cs): a sharp jolt
/// in about 0.03 s that dies out over <see cref="CombatKickSeconds"/> - small when this pawn landed the hit, bigger when it took
/// it, the view thrown back and rolled away from the side the blade came in on.</item>
/// <item><b>Swing sway</b> (<see cref="AddSwingSway"/>, as this pawn's own strike shows): the view leans a little along the
/// blade's travel and back, so a swing that hits nothing still carries some momentum.</item>
/// </list>
/// </summary>
public sealed partial class PlayerMovement
{
	[Property, Group( "Combat Feel" ), Title( "Camera kick: seconds" ), Range( 0.05f, 0.6f ), Step( 0.01f )]
	public float CombatKickSeconds { get; set; } = 0.22f;

	[Property, Group( "Combat Feel" ), Title( "Swing sway: light (deg)" ), Range( 0f, 4f ), Step( 0.1f )]
	public float SwingSwayDegrees { get; set; } = 0.9f;

	[Property, Group( "Combat Feel" ), Title( "Swing sway: heavy (deg)" ), Range( 0f, 6f ), Step( 0.1f )]
	public float SwingSwayHeavyDegrees { get; set; } = 1.5f;

	[Property, Group( "Combat Feel" ), Title( "Swing sway: seconds" ), Range( 0.1f, 1f ), Step( 0.01f )]
	public float SwingSwaySeconds { get; set; } = 0.38f;

	const float KickRiseSeconds = 0.03f;

	double _kickAt = double.NegativeInfinity;
	float _kickDegrees;
	float _kickSide;
	bool _kickLanding;

	double _swayAt = double.NegativeInfinity;
	float _swayYaw;
	float _swayPitch;

	/// <summary>
	/// A kick of <paramref name="degrees"/> on this pawn's camera (only where this machine drives it).
	/// <paramref name="side"/> rolls it (+1 toward the pawn's left, -1 its right, 0 straight); <paramref name="landing"/>: this
	/// pawn landed the blow (the view is pushed on into it) rather than took it (thrown back).
	/// </summary>
	public void AddCombatKick( float degrees, float side, bool landing )
	{
		if ( degrees <= 0f || !IsLocalMovementDriver() )
			return;

		// A kick still strong keeps its strength when a weaker one lands on top.
		var left = CombatKickLeft( Time.NowDouble );
		if ( left * _kickDegrees > degrees )
			return;

		_kickAt = Time.NowDouble;
		_kickDegrees = degrees;
		_kickSide = Math.Clamp( side, -1f, 1f );
		_kickLanding = landing;
	}

	/// <summary>This pawn's own strike just showed (PlayerAnimation): the view sways along the blade's travel.</summary>
	public void AddSwingSway( byte attackType, bool heavy )
	{
		if ( !GameHacks.CombatFeelOn( CombatFeelPart.SwingWeight ) || !IsLocalMovementDriver() )
			return;

		var deg = heavy ? SwingSwayHeavyDegrees : SwingSwayDegrees;
		// A right swing's blade travels right to left (toward +yaw), a left swing the other way; an overhead comes down.
		_swayYaw = attackType == MeleeAttackTypes.Right ? deg : attackType == MeleeAttackTypes.Left ? -deg : 0f;
		_swayPitch = attackType == MeleeAttackTypes.Right || attackType == MeleeAttackTypes.Left ? deg * 0.25f : deg;
		_swayAt = Time.NowDouble;
	}

	/// <summary>0..1: what is left of the running kick.</summary>
	float CombatKickLeft( double now )
	{
		var t = (float)(now - _kickAt);
		var seconds = Math.Max( 0.05f, CombatKickSeconds );
		if ( t < 0f || t >= seconds )
			return 0f;
		if ( t < KickRiseSeconds )
			return t / KickRiseSeconds;
		var u = 1f - (t - KickRiseSeconds) / Math.Max( 0.01f, seconds - KickRiseSeconds );
		return u * u;
	}

	void ApplyCombatKick( CameraComponent camera )
	{
		var now = Time.NowDouble;
		var pitch = 0f;
		var yaw = 0f;
		var roll = 0f;

		if ( GameHacks.CombatFeelOn( CombatFeelPart.CameraKick ) )
		{
			var k = CombatKickLeft( now ) * _kickDegrees;
			if ( k > 1e-3f )
			{
				// Taking a blow throws the view up and rolls it away from the side it came in on; landing one dips it into the blow.
				pitch += _kickLanding ? k * 0.6f : -k;
				roll += k * 0.8f * _kickSide;
				yaw += k * 0.3f * _kickSide;
			}
		}

		var swayT = (float)(now - _swayAt);
		var swaySeconds = Math.Max( 0.1f, SwingSwaySeconds );
		if ( swayT >= 0f && swayT < swaySeconds && GameHacks.CombatFeelOn( CombatFeelPart.SwingWeight ) )
		{
			// out and back: quick out with the blade, slower back
			var u = swayT / swaySeconds;
			var bump = MathF.Sin( MathF.PI * MathF.Pow( u, 0.6f ) );
			yaw += _swayYaw * bump;
			pitch += _swayPitch * bump;
		}

		if ( MathF.Abs( pitch ) + MathF.Abs( yaw ) + MathF.Abs( roll ) < 1e-3f )
			return;

		camera.WorldRotation = camera.WorldRotation * Rotation.From( pitch, yaw, roll );
	}
}
