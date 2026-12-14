using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Acrobatic Shot presentation (<see cref="PlayerMovement"/> AcrobaticShot): two in-place clips authored by
/// Blender/scripts/create_dodge_leap_anims.py, played as <c>UseAnimGraph=false</c> sequences (same contract as the ledge mantle).
/// <list type="bullet">
/// <item><c>Acrobatic_Shot_Air</c>: springs up and leans back into a floating archer pose (bow arm out along the facing,
/// string hand at the cheek) for the shot, looses, then the backflip and the legs reaching for the ground — fitted to
/// the predicted flight; a finished clip holds its last frame until the touchdown;</item>
/// <item><c>Acrobatic_Shot_Land</c>: the hero landing (one knee down, a hand on the ground, the bow out to the side),
/// then up to the rest stance — fitted to the landing lockout.</item>
/// </list>
/// The owner broadcasts clip + seconds; every peer runs the same local deadline, and the pose ticks from OnUpdate and
/// OnPreRender so proxies expire it. While it runs the body tracker holds the facing (<see cref="IsAcrobaticShotActive"/>),
/// and the bow rides the clip's left hand (<see cref="TickAcrobaticShotBow"/>) instead of the archer stance's arm solve.
/// </summary>
public sealed partial class PlayerAnimation
{
	public enum AcrobaticShotClip : byte { None = 0, Air = 1, Land = 2 }

	static readonly string[] AcrobaticShotSequences = { "", "Acrobatic_Shot_Air", "Acrobatic_Shot_Land" };

	/// <summary>Seconds into the air clip at which it looses the arrow (create_dodge_leap_anims.py ACRO_SHOT_AT, fitted to the window).</summary>
	const float AcrobaticShotClipShotFraction = 0.2f / 0.8f;

	/// <summary>Air hold on top of the predicted flight: a touchdown that comes late (downhill) still finds the clip up.</summary>
	const float AcrobaticShotAirSlackSeconds = 2.5f;

	double _acroEndsAtSandbox;
	double _acroStartedAtSandbox;
	float _acroFitSeconds;
	AcrobaticShotClip _acroClip;
	bool _acroPoseActive;

	/// <summary>The flip or its landing is on screen (every peer): the body holds its facing.</summary>
	public bool IsAcrobaticShotActive => _acroClip != AcrobaticShotClip.None && Time.NowDouble < _acroEndsAtSandbox;

	/// <summary>Movement entry point on the machine driving the leap: <see cref="AcrobaticShotClip.None"/> stops the pose.</summary>
	internal void BeginAcrobaticShot( AcrobaticShotClip clip, float seconds )
	{
		if ( GameObject.Network is { Active: true } )
			RpcBroadcastAcrobaticShot( (byte)clip, seconds );
		else
			ApplyAcrobaticShotLocally( (byte)clip, seconds );
	}

	/// <summary>Owner-initiated (the leap is owner motion) — cosmetic only, so no host gate.</summary>
	[Rpc.Broadcast( NetFlags.Reliable | NetFlags.SendImmediate )]
	void RpcBroadcastAcrobaticShot( byte clip, float seconds ) => ApplyAcrobaticShotLocally( clip, seconds );

	void ApplyAcrobaticShotLocally( byte clip, float seconds )
	{
		var kind = (AcrobaticShotClip)Math.Min( clip, (byte)AcrobaticShotClip.Land );
		if ( kind == AcrobaticShotClip.None || IsHitReactionActive )
		{
			_acroClip = AcrobaticShotClip.None;
			_acroEndsAtSandbox = 0;
			return;
		}

		var now = Time.NowDouble;
		_acroClip = kind;
		_acroFitSeconds = Math.Clamp( seconds, 0.3f, 2.5f );
		_acroStartedAtSandbox = now;
		// The air clip stays up past its fit until the landing replaces it (or the owner cancels it).
		_acroEndsAtSandbox = now + _acroFitSeconds + (kind == AcrobaticShotClip.Air ? AcrobaticShotAirSlackSeconds : 0f);
		_acroPoseActive = false; // restart the clip
		ApplyAcrobaticShotPose();
	}

	/// <summary>Ticked from OnUpdate and OnPreRender, right after the mantle tick.</summary>
	void TickAcrobaticShotPose()
	{
		if ( IsHitReactionActive )
		{
			_acroClip = AcrobaticShotClip.None;
			_acroEndsAtSandbox = 0;
			if ( _acroPoseActive )
				_acroPoseActive = false; // the hit reaction owns the body and restores it
			return;
		}

		if ( IsAcrobaticShotActive )
		{
			ApplyAcrobaticShotPose();
			return;
		}

		if ( !_acroPoseActive )
			return;

		_acroClip = AcrobaticShotClip.None;
		_acroEndsAtSandbox = 0;
		_acroPoseActive = false;
		ClearHitReactionPose();
	}

	void ApplyAcrobaticShotPose()
	{
		EnsureAnimTargets();

		var starting = !_acroPoseActive;
		_acroPoseActive = true;

		PlayCombatSequencePose( AcrobaticShotSequences[(int)_acroClip], keepMeleeSwordVisible: false, forceRestart: starting );

		var body = ResolveBody();
		if ( body is not null && body.IsValid() )
		{
			body.Sequence.Looping = false;
			if ( starting )
			{
				var clip = body.Sequence.Duration;
				body.PlaybackRate = clip > 1e-3f ? Math.Clamp( clip / Math.Max( 0.1f, _acroFitSeconds ), 0.25f, 4f ) : 1f;
			}
		}

		DestroyMeleeDemoStick();
	}

	/// <summary>
	/// OnPreRender, from <see cref="TickHeldBow"/> while the pose runs: the bow in the clip's left fist, upright along the
	/// body's length with its belly out along the bow arm, so it turns with the flip. Until the loose the string is drawn
	/// to the right hand with the arrow on it, and the nock is where the arrow leaves from.
	/// </summary>
	void TickAcrobaticShotBow( SkinnedModelRenderer body )
	{
		if ( !TryGetFirstAnimationBoneTransform( body, DemoStickLeftBoneCandidates, out var holdL )
		     || !TryGetFirstAnimationBoneTransform( body, DemoStickRightBoneCandidates, out var holdR )
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "arm_upper_L" }, out var shoulderL )
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "pelvis" }, out var pelvis )
		     || !TryGetFirstAnimationBoneTransform( body, new[] { "neck_0" }, out var neck ) )
			return;

		ClearBowArmIk( body );

		var belly = holdL.Position - shoulderL.Position;
		if ( belly.LengthSquared < 1e-4f )
			belly = body.WorldRotation.Forward;
		belly = belly.Normal;
		var length = neck.Position - pelvis.Position;
		length -= belly * Vector3.Dot( length, belly );
		if ( length.LengthSquared < 1e-4f )
			length = body.WorldRotation.Up;

		PlaceBow( holdL.Position, BowRotation( length, belly ) );

		var u = ResolvePawnUnitsPerMeter();
		var elapsed = (float)(Time.NowDouble - _acroStartedAtSandbox);
		var drawn = _acroClip == AcrobaticShotClip.Air && elapsed < _acroFitSeconds * AcrobaticShotClipShotFraction;
		if ( drawn )
		{
			var dir = holdL.Position - holdR.Position;
			dir = dir.LengthSquared > 1e-4f ? dir.Normal : belly;
			_bowNockWorld = holdL.Position + belly * (0.02f * u);
			_bowNockValid = true;
			PlaceNockedArrow( holdR.Position, dir, u );
			PlaceBowString( holdR.Position );
		}
		else
		{
			HideNockedArrow();
			PlaceBowString( null );
		}
	}
}
