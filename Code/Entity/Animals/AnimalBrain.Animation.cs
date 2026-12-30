using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Animal animation presentation, every peer. The host writes the coarse state (<see cref="AnimState"/>,
/// <see cref="BiteSerial"/>); each machine picks the clip on its <see cref="SkinnedModelRenderer"/> by
/// sequence name (no anim graph: <c>idle</c> / <c>walk</c> / <c>run</c> / <c>sneak</c> / <c>graze</c> /
/// <c>alert</c> / <c>bite</c> / <c>hurt</c> / <c>death</c> + the species' long rests (<see cref="RestClip"/>: sit, curl, howl ...),
/// authored in <c>create_deer.py</c>, <c>create_black_bear.py</c> ...) and matches the playback rate to the measured
/// ground speed against the clip's authored speed (the json walk / run / sneak m/s), so the feet plant.
/// A model without those clips (the dev box) just ignores the names. The jay has no skinned model since 2026-12-23: its
/// rigid parts are posed from <see cref="AnimState"/> by <see cref="AnimalBirdAnimator"/>.
/// </summary>
public sealed partial class AnimalBrain
{
	/// <summary>AnimState value for a fly-away bird (the other values are the <see cref="AnimalAiState"/> ids).</summary>
	public const byte AnimStateFlyAway = 10;

	/// <summary>Host → everyone: what the body should be doing (an <see cref="AnimalAiState"/> id, or <see cref="AnimStateFlyAway"/>).</summary>
	[Sync] public byte AnimState { get; private set; }

	/// <summary>Host → everyone: bumps once per bite windup, so each peer plays the one-shot.</summary>
	[Sync] public int BiteSerial { get; private set; }

	/// <summary>Host → everyone: bumps once per hit taken, so each peer plays the "hurt" flinch.</summary>
	[Sync] public int HurtSerial { get; private set; }

	/// <summary>
	/// Host → everyone: the long rest clip this Idle / Graze stint shows instead (bear sit, lynx / fox curl, wolf howl ...),
	/// null for the plain clip. Picked by <see cref="HostPickRest"/> from the species' <c>restBehaviors</c> rows.
	/// </summary>
	[Sync] public string RestClip { get; private set; }

	SkinnedModelRenderer _animRenderer;
	bool _animRendererSearched;
	string _animSequence;
	int _animBiteSeen;
	int _animHurtSeen;
	readonly System.Collections.Generic.HashSet<string> _animMissing = new( StringComparer.Ordinal );
	bool _animDeathPlayed;
	byte _animLastState = 255;
	double _animOneShotUntil;
	Vector3 _animPrevPos;
	double _animPrevAt;
	float _animSpeed;

	const float AnimSpeedSampleSeconds = 0.05f;
	const float BiteClipSeconds = 0.5f;
	const float TakeoffClipSeconds = 0.4f;
	const float HurtClipSeconds = 0.4f;

	/// <summary>Called from OnUpdate on every machine, before the host-only gate.</summary>
	void TickAnimationPresentation()
	{
		if ( !_animRendererSearched )
		{
			_animRendererSearched = true;
			_animRenderer = Components.Get<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants );
			if ( _animRenderer is not null && _animRenderer.IsValid() )
				_animRenderer.UseAnimGraph = false;
			_animPrevPos = WorldPosition;
			_animPrevAt = Time.NowDouble;
		}

		if ( _animRenderer is null || !_animRenderer.IsValid() )
			return;

		var now = Time.NowDouble;
		var dt = now - _animPrevAt;
		if ( dt >= AnimSpeedSampleSeconds )
		{
			var planar = (WorldPosition - _animPrevPos).WithZ( 0f ).Length / (float)dt;
			_animSpeed = MathX.Lerp( _animSpeed, planar, 0.5f );
			_animPrevPos = WorldPosition;
			_animPrevAt = now;
		}

		if ( IsDead() )
		{
			// The collapse plays once and holds its last frame; a model without it keeps the old standing idle.
			if ( !_animDeathPlayed )
			{
				_animDeathPlayed = true;
				PlaySequence( "death", false, 1f, "idle" );
			}
			return;
		}
		_animDeathPlayed = false;

		if ( HurtSerial != _animHurtSeen )
		{
			_animHurtSeen = HurtSerial;
			if ( PlaySequence( "hurt", false, 1f, null ) )
			{
				_animOneShotUntil = now + HurtClipSeconds;
				return;
			}
		}

		// One-shots win while they run.
		if ( BiteSerial != _animBiteSeen )
		{
			_animBiteSeen = BiteSerial;
			PlaySequence( "bite", false, 1f );
			_animOneShotUntil = now + BiteClipSeconds;
			return;
		}

		if ( AnimState != _animLastState )
		{
			var wasFlying = _animLastState == AnimStateFlyAway;
			_animLastState = AnimState;
			if ( AnimState == AnimStateFlyAway && !wasFlying )
			{
				PlaySequence( "takeoff", false, 1f );
				_animOneShotUntil = now + TakeoffClipSeconds;
				return;
			}
		}

		if ( now < _animOneShotUntil )
			return;

		var moving = _animSpeed > _behavior.WalkSpeed * 0.25f;
		string name;
		var rate = 1f;

		// Afloat (swimming species, the synced swim pose): a water rest such as the otter's float, else the swim stroke.
		if ( AnimState != AnimStateFlyAway && Locomotion is { SwimPose: true } )
		{
			if ( !string.IsNullOrEmpty( RestClip ) && !moving )
				PlaySequence( RestClip, true, 1f, "swim" );
			else
				PlaySequence( "swim", true, moving ? 1f : 0.5f, "walk" );
			return;
		}

		switch ( AnimState )
		{
			case AnimStateFlyAway:
				name = "fly";
				break;
			case (byte)AnimalAiState.Graze when !string.IsNullOrEmpty( RestClip ) && !moving:
			case (byte)AnimalAiState.Idle when !string.IsNullOrEmpty( RestClip ) && !moving:
				PlaySequence( RestClip, true, 1f, AnimState == (byte)AnimalAiState.Graze ? "graze" : "idle" );
				return;
			case (byte)AnimalAiState.Graze:
			case (byte)AnimalAiState.Eating:
				name = "graze";
				break;
			case (byte)AnimalAiState.Alerted:
				// Head up, ears pricked (the species' alertClip, e.g. the whitetail's stamp); a model without it holds the idle.
				PlaySequence( _behavior.AlertClip ?? "alert", true, 1f, "idle" );
				return;
			case (byte)AnimalAiState.Tracking:
				name = moving ? "sneak" : "idle";
				rate = moving ? _animSpeed / MathF.Max( 1f, _behavior.SneakSpeed ) : 1f;
				break;
			case (byte)AnimalAiState.Attacking:
			case (byte)AnimalAiState.Fleeing:
				name = moving ? "run" : "idle";
				rate = moving ? _animSpeed / MathF.Max( 1f, _behavior.RunSpeed ) : 1f;
				break;
			default:
				if ( !moving )
				{
					name = "idle";
				}
				else if ( _animSpeed > (_behavior.WalkSpeed + _behavior.RunSpeed) * 0.5f )
				{
					name = "run";
					rate = _animSpeed / MathF.Max( 1f, _behavior.RunSpeed );
				}
				else
				{
					name = "walk";
					rate = _animSpeed / MathF.Max( 1f, _behavior.WalkSpeed );
				}
				break;
		}

		PlaySequence( name, true, rate );
	}

	/// <summary>
	/// Plays a clip by name. With a <paramref name="fallback"/> the model is checked for the clip first (a missing name
	/// gives a zero <c>Sequence.Duration</c>): the fallback plays instead, or nothing changes when it is null.
	/// Returns false when the clip is missing.
	/// </summary>
	bool PlaySequence( string name, bool looping, float rate, string fallback = "" )
	{
		// A renderer whose scene model is not built yet (a fresh clone, or one coming back from memory) threw a null
		// reference here on Sequence.Time over and over (playtest bot run 2026-12-30). Nothing is recorded, so the clip
		// plays on the next call once the model exists.
		if ( _animRenderer is null || !_animRenderer.IsValid() || _animRenderer.SceneModel is null )
			return false;

		if ( fallback != "" && _animMissing.Contains( name ) )
		{
			if ( fallback is null )
				return false;
			name = fallback;
			looping = true;
		}

		if ( !string.Equals( _animSequence, name, StringComparison.Ordinal ) )
		{
			var previous = _animSequence;
			_animRenderer.Sequence.Name = name;
			_animRenderer.Sequence.Looping = looping;
			_animRenderer.Sequence.Time = 0f;
			_animSequence = name;
			if ( fallback != "" && _animRenderer.Sequence.Duration <= 1e-4f )
			{
				_animMissing.Add( name );      // checked once per clip name on this model
				if ( fallback is null )
				{
					_animRenderer.Sequence.Name = previous;
					_animSequence = previous;
					return false;
				}

				_animRenderer.Sequence.Name = fallback;
				_animRenderer.Sequence.Looping = true;
				_animSequence = fallback;
			}
		}

		_animRenderer.PlaybackRate = Math.Clamp( rate, 0.6f, 1.8f );
		return true;
	}

	/// <summary>
	/// Host, entering Idle or Graze: maybe turn the stint into one of the species' long rests (sit, curl, preen, howl,
	/// float on its back). The stint is stretched to the rest's length; any state change ends it.
	/// </summary>
	void HostPickRest( string during )
	{
		var rows = _behavior.RestBehaviors;
		if ( rows is null || rows.Length == 0 || IsTamed )
			return;
		var inWater = Locomotion is not null && Locomotion.IsValid() && Locomotion.IsSwimming;
		foreach ( var row in rows )
		{
			if ( row.During != "any" && !string.Equals( row.During, during, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( row.Water is bool water && water != inWater )
				continue;
			if ( Sandbox.Game.Random.Float( 0f, 1f ) >= row.Chance )
				continue;
			RestClip = row.Clip;
			_stateEndsAt = Time.NowDouble + Sandbox.Game.Random.Float( row.MinSeconds, Math.Max( row.MinSeconds, row.MaxSeconds ) );
			if ( string.Equals( row.Clip, "howl", StringComparison.OrdinalIgnoreCase ) )
				HostVoice( VoiceHowl );      // sounds/animals/<species>_howl.sound, timed with the howl clip
			return;
		}
	}

	/// <summary>Host: publish the coarse body state for the presentation on every peer.</summary>
	void PublishAnimState( byte state )
	{
		if ( AnimState != state )
			AnimState = state;
	}
}
