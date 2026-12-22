using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// The player body's live motion layer from <c>data/player_motion.json</c> (Mark 2026-12-21: running, jumping and the
/// grapple sway "seem too light ... I want them like exaggerated so the player FEELS like theyre playing a game"):
/// how far the drawn body leans into a speed-up, a stop and a turn, how softly the walk / run blend follows the speed,
/// and how the hanging body swings on the rope. Read by <see cref="PlayerAnimation"/> (PlayerAnimation.OwnModelMotion.cs).
/// Speeds are metres per second, heights metres, angles degrees, times seconds, springs Hz with a damping ratio
/// (1 = no overshoot, lower swings past and settles). Loaded once; <c>player_motion reload</c> and the tuning editor
/// re-read the file.
/// </summary>
public sealed class PlayerMotionTuning
{
	const string FilePath = "data/player_motion.json";

	/// <summary>The whole layer on / off (<c>player_motion 0|1</c> overrides it on this machine to compare).</summary>
	[JsonPropertyName( "enabled" )] public bool Enabled { get; set; } = true;

	// ---- the walk / run blend
	/// <summary>The walk / run blend follows the pawn's speed over about this long (0 = at once, as before).</summary>
	[JsonPropertyName( "moveBlendSeconds" )] public float MoveBlendSeconds { get; set; } = 0.12f;

	// ---- leaning on the ground
	/// <summary>How far behind the pawn's real velocity the body's "felt" velocity runs; the gap between the two is what it
	/// leans into (a speed-up leans forward, a stop leans back, a turn banks).</summary>
	[JsonPropertyName( "leanLagSeconds" )] public float LeanLagSeconds { get; set; } = 0.25f;
	/// <summary>Forward / back lean per m/s of that gap, degrees.</summary>
	[JsonPropertyName( "leanDegreesPerMps" )] public float LeanDegreesPerMps { get; set; } = 4.0f;
	/// <summary>Steady forward lean per m/s of forward speed (on top of what the run clip leans), degrees.</summary>
	[JsonPropertyName( "speedLeanDegreesPerMps" )] public float SpeedLeanDegreesPerMps { get; set; } = 1.5f;
	[JsonPropertyName( "leanForwardMaxDegrees" )] public float LeanForwardMaxDegrees { get; set; } = 20f;
	[JsonPropertyName( "leanBackMaxDegrees" )] public float LeanBackMaxDegrees { get; set; } = 15f;
	/// <summary>Side bank into a turn or a strafe start, per m/s of the sideways gap, degrees. 4 until 2026-12-22 (Mark: "The
	/// player seems to lean left/right while turning a SHITLOAD. Can you make that minimal?"), now a quarter of that.</summary>
	[JsonPropertyName( "bankDegreesPerMps" )] public float BankDegreesPerMps { get; set; } = 1.0f;
	/// <summary>The bank's limit, degrees (20 until 2026-12-22); the code never shows more than
	/// <c>PlayerAnimation.OwnMotionBankCapDegrees</c> (3) whatever this says, the spring's swing past included.</summary>
	[JsonPropertyName( "bankMaxDegrees" )] public float BankMaxDegrees { get; set; } = 3f;
	/// <summary>Share of the ground lean kept in the air (not on the rope).</summary>
	[JsonPropertyName( "airLeanShare" )] public float AirLeanShare { get; set; } = 0.5f;
	/// <summary>The lean's spring: how quickly it follows (Hz) and how much it swings past (damping ratio).</summary>
	[JsonPropertyName( "leanSpringHz" )] public float LeanSpringHz { get; set; } = 3.5f;
	[JsonPropertyName( "leanSpringDamping" )] public float LeanSpringDamping { get; set; } = 0.4f;
	/// <summary>A landing tips the body forward by this much per m/s of fall speed past <see cref="LandMinSpeedMps"/>, degrees.</summary>
	[JsonPropertyName( "landPitchDegreesPerMps" )] public float LandPitchDegreesPerMps { get; set; } = 1.6f;
	[JsonPropertyName( "landPitchMaxDegrees" )] public float LandPitchMaxDegrees { get; set; } = 18f;
	[JsonPropertyName( "landMinSpeedMps" )] public float LandMinSpeedMps { get; set; } = 3.0f;

	/// <summary>A landing at this fall speed or faster plays the deep land_hard crouch in place of land (m/s; a 4 m drop
	/// lands at about 8.9).</summary>
	[JsonPropertyName( "landHardSpeedMps" )] public float LandHardSpeedMps { get; set; } = 9.0f;
	/// <summary>How long land_hard holds the body (its clip is 0.86 s).</summary>
	[JsonPropertyName( "landHardSeconds" )] public float LandHardSeconds { get; set; } = 0.8f;

	// ---- hanging on the grapple
	/// <summary>Share of the rope's angle the hanging body takes (1 = it hangs straight along the rope from the hand).</summary>
	[JsonPropertyName( "ropeAlignShare" )] public float RopeAlignShare { get; set; } = 1.0f;
	/// <summary>The most the whole body tilts toward the rope, degrees, in any direction (60 until 2026-12-22, Mark: "can you make
	/// that like 5-10 degree lean at most?"). The code never shows more than 8 minus the dangle clip's own lean (3), so 5,
	/// whatever this says (<c>PlayerAnimation.OwnGrappleTiltCapDegrees</c>).</summary>
	[JsonPropertyName( "ropeMaxDegrees" )] public float RopeMaxDegrees { get; set; } = 5f;
	/// <summary>The hanging body's spring: a slow one with little damping lets the legs trail the swing and swing past the bottom.</summary>
	[JsonPropertyName( "ropeSpringHz" )] public float RopeSpringHz { get; set; } = 1.6f;
	[JsonPropertyName( "ropeSpringDamping" )] public float RopeSpringDamping { get; set; } = 0.3f;
	/// <summary>The body turns about the hand on the rope: its height above the feet, metres.</summary>
	[JsonPropertyName( "ropePivotMeters" )] public float RopePivotMeters { get; set; } = 1.85f;

	/// <summary>The layer fades in or out over this long (combat, seats, swimming, the wingsuit hand the body back).</summary>
	[JsonPropertyName( "fadeSeconds" )] public float FadeSeconds { get; set; } = 0.15f;

	/// <summary><c>player_motion 0|1</c>: this machine's override of <see cref="Enabled"/> (null = the file decides).</summary>
	public static bool? EnabledOverride { get; private set; }

	public bool IsOn => EnabledOverride ?? Enabled;

	static PlayerMotionTuning _current;

	public static PlayerMotionTuning Current
	{
		get
		{
			EnsureLoaded();
			return _current;
		}
	}

	public static void EnsureLoaded()
	{
		if ( _current is not null )
			return;

		_current = Load() ?? new PlayerMotionTuning();
	}

	public static void ForceReload()
	{
		_current = null;
		EnsureLoaded();
	}

	[ConCmd( "player_motion", Help = "The player body's live lean / bank / rope swing (data/player_motion.json): 0 off, 1 on, reload re-reads the file; no argument prints it." )]
	public static void MotionCommand( string arg = "" )
	{
		switch ( arg.Trim().ToLowerInvariant() )
		{
			case "0":
			case "off":
				EnabledOverride = false;
				break;
			case "1":
			case "on":
				EnabledOverride = true;
				break;
			case "reload":
				EnabledOverride = null;
				ForceReload();
				break;
		}

		var t = Current;
		Log.Info( $"[PlayerMotion] {(t.IsOn ? "on" : "off")}{(EnabledOverride.HasValue ? " (console override)" : "")} - lean {t.LeanDegreesPerMps} deg per m/s (max {t.LeanForwardMaxDegrees} fwd / {t.LeanBackMaxDegrees} back), bank {t.BankDegreesPerMps} (max {t.BankMaxDegrees}), spring {t.LeanSpringHz} Hz x {t.LeanSpringDamping}, rope {t.RopeAlignShare} of the rope angle at {t.RopeSpringHz} Hz x {t.RopeSpringDamping}, move blend {t.MoveBlendSeconds} s" );
	}

	static PlayerMotionTuning Load()
	{
		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;

				var json = FileSystem.Mounted.ReadAllText( path );
				if ( string.IsNullOrWhiteSpace( json ) )
					continue;

				var tuning = JsonSerializer.Deserialize<PlayerMotionTuning>( json );
				if ( tuning is not null )
					return tuning;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[PlayerMotion] could not read {path}: {e.Message}" );
			}
		}

		Log.Warning( "[PlayerMotion] data/player_motion.json not found - using built-in defaults." );
		return null;
	}
}
