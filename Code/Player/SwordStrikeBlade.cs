using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// The strike clips' own blade (<c>data/sword_strike_blade.json</c>, written by
/// <c>Blender/scripts/create_sword_anims.py</c> whenever a Sword_Attack_* clip is exported): the host's hit path
/// (<see cref="MeleeAttackPath"/>) samples it, so the hits follow the blade the clip draws (Mark 2026-11-27: the overhead
/// "should follow the swords path of attack more closely"). Per row: the fist (hold_R) in pawn units - x forward, y up
/// from the feet, z right - and the blade's unit direction; the tip sits one held-weapon blade length along it.
/// Rows are evenly spaced in CLIP TIME from the strike's <c>fromSeconds</c> to <c>swoopSeconds</c>, and the release reads
/// them by its time since it opened (<see cref="TryReleaseProgress"/>) - the strike clip starts with the release, so the
/// damage volume rides on the visible blade (Mark 2026-11-30: "its really easy to tell how broken it is when you turn
/// damage volumes on" - rows spaced in tip travel, swept from the moment the release opened, ran up to 2.3 m ahead of it).
/// A side cut's rows start where the blade clears the shoulder line (tip azimuth 135 deg): the unwinding behind the head
/// before it deals no damage, which keeps the blind spot behind the attacker. The Right rows are the Left strike's blade
/// mirrored, read at the Right clip's pace (create_sword_anims.py <c>HIT_MIRROR_OF</c>; Mark 2026-11-30: "Can you just
/// fudge it? i think its ok if it doesnt match exactly") - the forehand's sweep is the backhand's shape, a few units off
/// its own visible blade.
/// </summary>
public static class SwordStrikeBlade
{
	const string FilePath = "data/sword_strike_blade.json";

	/// <summary>Blade beyond the fist when the held model cannot be measured: the reforged sword (40 u) held 12 % up.</summary>
	public const float FallbackBladeUnits = 35f;

	sealed class BladeFile
	{
		[JsonPropertyName( "clips" )]
		public Dictionary<string, float[][]> Clips { get; set; }

		[JsonPropertyName( "fromSeconds" )]
		public Dictionary<string, float> FromSeconds { get; set; }

		[JsonPropertyName( "swoopSeconds" )]
		public float SwoopSeconds { get; set; }
	}

	readonly struct Frame
	{
		public readonly Vector3 Fist;
		public readonly Vector3 Dir;

		public Frame( Vector3 fist, Vector3 dir )
		{
			Fist = fist;
			Dir = dir;
		}
	}

	static Frame[] _right, _left, _forward, _stab;
	static float _rightFrom, _leftFrom, _forwardFrom, _stabFrom;
	/// <summary>Clip seconds of the strikes' swoop (0 = the table predates clip-time rows: progress runs linearly over the release).</summary>
	static float _swoopSeconds;
	static bool _loaded;
	static readonly Dictionary<string, float> HeldLengthByModel = new( StringComparer.OrdinalIgnoreCase );

	public static void ForceReload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		_right = _left = _forward = _stab = null;
		_rightFrom = _leftFrom = _forwardFrom = _stabFrom = _swoopSeconds = 0f;

		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;
				var file = JsonSerializer.Deserialize<BladeFile>( FileSystem.Mounted.ReadAllText( path ) );
				if ( file?.Clips is null )
					continue;
				_right = Parse( file.Clips, "Right" );
				_left = Parse( file.Clips, "Left" );
				_forward = Parse( file.Clips, "Forward" );
				_stab = Parse( file.Clips, "Stab" );
				if ( file.SwoopSeconds > 0.01f && file.FromSeconds is not null )
				{
					_swoopSeconds = file.SwoopSeconds;
					_rightFrom = From( file.FromSeconds, "Right" );
					_leftFrom = From( file.FromSeconds, "Left" );
					_forwardFrom = From( file.FromSeconds, "Forward" );
					_stabFrom = From( file.FromSeconds, "Stab" );
				}

				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[SwordStrikeBlade] Failed reading '{path}': {e.Message}" );
			}
		}

		Log.Warning( "[SwordStrikeBlade] No strike blade table: swings deal no damage until create_sword_anims.py exports it." );
	}

	static Frame[] Parse( Dictionary<string, float[][]> clips, string side )
	{
		if ( !clips.TryGetValue( side, out var rows ) || rows is null || rows.Length < 2 )
			return null;
		var frames = new Frame[rows.Length];
		for ( var i = 0; i < rows.Length; i++ )
		{
			var r = rows[i];
			if ( r is null || r.Length < 6 )
				return null;
			var dir = new Vector3( r[3], r[4], r[5] );
			if ( dir.LengthSquared < 1e-6f )
				return null;
			frames[i] = new Frame( new Vector3( r[0], r[1], r[2] ), dir.Normal );
		}

		return frames;
	}

	static float From( Dictionary<string, float> from, string side ) =>
		from.TryGetValue( side, out var s ) ? Math.Clamp( s, 0f, _swoopSeconds * 0.9f ) : 0f;

	static Frame[] FramesFor( byte attackType )
	{
		EnsureLoaded();
		return attackType switch
		{
			MeleeAttackTypes.Left => _left,
			MeleeAttackTypes.Forward => _forward,
			MeleeAttackTypes.Stab => _stab,
			_ => _right
		};
	}

	/// <summary>
	/// Damage-arc progress <paramref name="releaseElapsed"/> seconds into a release of <paramref name="releaseSeconds"/>:
	/// the strike clip starts when the release opens, so this is where its blade is at that clip time. False (progress 0)
	/// while a side cut's blade is still behind the shoulder line - nothing to sweep yet. A release longer than the swoop
	/// (a heavy) holds the end of the arc once the blade is through; a shorter one (the dagger) plays the swoop faster.
	/// </summary>
	public static bool TryReleaseProgress( byte attackType, float releaseElapsed, float releaseSeconds, out float progress01 )
	{
		EnsureLoaded();
		releaseSeconds = Math.Max( 1e-4f, releaseSeconds );
		if ( _swoopSeconds <= 0f || FramesFor( attackType ) is null )
		{
			progress01 = Math.Clamp( releaseElapsed / releaseSeconds, 0f, 1f );
			return true;
		}

		var clipSeconds = releaseElapsed * Math.Max( 1f, _swoopSeconds / releaseSeconds );
		var from = attackType switch
		{
			MeleeAttackTypes.Left => _leftFrom,
			MeleeAttackTypes.Forward => _forwardFrom,
			MeleeAttackTypes.Stab => _stabFrom,
			_ => _rightFrom
		};
		progress01 = Math.Clamp( (clipSeconds - from) / Math.Max( 1e-4f, _swoopSeconds - from ), 0f, 1f );
		return clipSeconds >= from;
	}

	/// <summary>Rows in the table for this attack type (0 = no table).</summary>
	public static int FrameCount( byte attackType ) => FramesFor( attackType )?.Length ?? 0;

	/// <summary>
	/// Fist and blade direction (pawn-local, x forward, y up from the feet, z right) at damage-arc progress 0..1: the
	/// fist lerps between the table's rows, the direction slerps.
	/// </summary>
	public static bool TryEvaluate( byte attackType, float progress01, out Vector3 fist, out Vector3 dir )
	{
		var frames = FramesFor( attackType );
		if ( frames is null )
		{
			fist = default;
			dir = default;
			return false;
		}

		var f = Math.Clamp( progress01, 0f, 1f ) * (frames.Length - 1);
		var i = Math.Min( (int)f, frames.Length - 2 );
		var u = f - i;
		var a = frames[i];
		var b = frames[i + 1];
		fist = Vector3.Lerp( a.Fist, b.Fist, u );
		dir = Rotation.Lerp( Rotation.Identity, Rotation.FromToRotation( a.Dir, b.Dir ), u ) * a.Dir;
		return true;
	}

	/// <summary>
	/// Blade length beyond the fist for a held model (its <see cref="HeldModelFit"/> length, held
	/// <paramref name="gripAlong"/> of the way up from the butt), measured once per model path.
	/// </summary>
	public static float HeldBladeUnits( string modelPath, float gripAlong ) =>
		TryHeldBladeUnits( modelPath, gripAlong, out var units ) ? units : FallbackBladeUnits;

	/// <summary><see cref="HeldBladeUnits"/> without the fallback: false when there is no model or it has no measurable length.</summary>
	public static bool TryHeldBladeUnits( string modelPath, float gripAlong, out float units )
	{
		units = 0f;
		if ( string.IsNullOrWhiteSpace( modelPath ) )
			return false;

		modelPath = modelPath.Trim();
		if ( !HeldLengthByModel.TryGetValue( modelPath, out var length ) )
		{
			var fit = HeldModelFit.FromModel( Model.Load( modelPath ) );
			length = fit.Valid && fit.Length > 1f ? fit.Length : 0f;
			HeldLengthByModel[modelPath] = length;
		}

		if ( length <= 1f )
			return false;

		units = length * (1f - Math.Clamp( gripAlong, 0f, 0.9f ));
		return true;
	}

	/// <summary>Meters from the body to the fist over the cut (pivot to fist plus the forward push), measured from the baked
	/// strike clips (<c>create_sword_anims.py -- path</c>).</summary>
	public const float HandReachMeters = 0.53f;

	/// <summary>The strike tip lands this many reaches out, so reach = tip distance / this.</summary>
	public const float TipPerReach = 1.14f;

	/// <summary>
	/// Melee reach for a blade of <paramref name="bladeUnits"/> beyond the fist, units: the number the
	/// entity engage distance and the tooltip use. Derived from the same measured blade the strike tip uses, so it cannot
	/// drift from the model (Mark 2026-11-28: every damage arc comes from the tip of the weapon).
	/// </summary>
	public static float ReachUnitsForBlade( float bladeUnits, float unitsPerMeter ) =>
		(HandReachMeters * unitsPerMeter + bladeUnits) / TipPerReach;
}
