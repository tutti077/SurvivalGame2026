using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// The player model's strike blade (<c>data/player_strike_blade.json</c>, written by
/// <c>Blender/scripts/create_player_anims.py</c> on every export): the host's hit path for PLAYERS
/// (<see cref="MeleeAttackPath"/>) follows the blade the player model's own strike clip draws - one table per clip, so a
/// class, a side and a heavy each sweep their own shape (Mark 2026-12-03: "All animations should be for the new model, all
/// attack patterns, new model only"). Ferals stay on the engine human and its table (<see cref="SwordStrikeBlade"/>).
/// Per row: the weapon fist in pawn units - x forward, y up from the feet, z right - and the blade's unit direction; one
/// row per baked key of the clip (120 a second), so the hit path and the drawn blade fill the time between two keys the
/// same way. The sweep runs from the clip's <c>from</c> (a side cut: where the tip clears the shoulder line) to its
/// <c>seconds</c> (the class's sweep). The clip is picked the way <c>PlayerAnimation.OwnModel.cs</c> picks the one it plays.
/// </summary>
public static class PlayerStrikeBlade
{
	const string FilePath = "data/player_strike_blade.json";

	sealed class ClipRow
	{
		[JsonPropertyName( "seconds" )]
		public float Seconds { get; set; }

		[JsonPropertyName( "from" )]
		public float From { get; set; }

		[JsonPropertyName( "length" )]
		public float Length { get; set; }

		[JsonPropertyName( "t0" )]
		public float T0 { get; set; }

		[JsonPropertyName( "rate" )]
		public float Rate { get; set; }

		[JsonPropertyName( "rows" )]
		public float[][] Rows { get; set; }
	}

	sealed class BladeFile
	{
		[JsonPropertyName( "clips" )]
		public Dictionary<string, ClipRow> Clips { get; set; }
	}

	sealed class Clip
	{
		public float Seconds;
		public float From;
		/// <summary>The whole clip, seconds (the sweep and its follow-through).</summary>
		public float Length;
		/// <summary>Row i is clip time <see cref="T0"/> + i / <see cref="Rate"/>: one row per baked key of the clip.</summary>
		public float T0;
		public float Rate;
		public Vector3[] Fist;
		public Vector3[] Dir;
	}

	static readonly Dictionary<string, Clip> Clips = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Clip per (weapon set, heavy, attack type), resolved once: the lookup the host does every swing tick.</summary>
	static readonly Dictionary<(int, bool, byte), Clip> ByAttack = new();
	static bool _loaded;

	public static void ForceReload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	/// <summary>Counts the table's loads: what was worked out from it (a strike's landing point) is redone after a reload.</summary>
	public static int Version { get; private set; }

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		Version++;
		Clips.Clear();
		ByAttack.Clear();

		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;
				var file = JsonSerializer.Deserialize<BladeFile>( FileSystem.Mounted.ReadAllText( path ) );
				if ( file?.Clips is null )
					continue;
				foreach ( var (name, row) in file.Clips )
				{
					var clip = Parse( row );
					if ( clip is not null )
						Clips[name] = clip;
				}

				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[PlayerStrikeBlade] Failed reading '{path}': {e.Message}" );
			}
		}

		Log.Warning( "[PlayerStrikeBlade] No strike blade table: player swings fall back to the engine human's until create_player_anims.py exports it." );
	}

	static Clip Parse( ClipRow row )
	{
		if ( row?.Rows is null || row.Rows.Length < 2 || row.Seconds < 0.01f || row.Rate < 1f )
			return null;
		var clip = new Clip
		{
			Seconds = row.Seconds,
			From = Math.Clamp( row.From, 0f, row.Seconds * 0.9f ),
			Length = Math.Max( row.Length, row.Seconds ),
			T0 = row.T0,
			Rate = row.Rate,
			Fist = new Vector3[row.Rows.Length],
			Dir = new Vector3[row.Rows.Length]
		};
		for ( var i = 0; i < row.Rows.Length; i++ )
		{
			var r = row.Rows[i];
			if ( r is null || r.Length < 6 )
				return null;
			var dir = new Vector3( r[3], r[4], r[5] );
			if ( dir.LengthSquared < 1e-6f )
				return null;
			clip.Fist[i] = new Vector3( r[0], r[1], r[2] );
			clip.Dir[i] = dir.Normal;
		}

		return clip;
	}

	/// <summary>The clip prefix of a melee class: the same grouping as the own model's <c>weapon</c> graph value.</summary>
	static string ClassPrefix( string classId ) => classId switch
	{
		"dagger" or "wristBlade" => "dagger",
		"spear" => "spear",
		"twoHanded" => "twohand",
		"fist" => "fist",
		_ => "onehand"
	};

	/// <summary>The player model's <c>weapon</c> graph value for what is in the hand (0 none, 1 one-handed, 2 dagger, 3 spear,
	/// 4 two-handed, 5 fist): ONE rule for the body that is drawn (<c>PlayerAnimation.OwnModel.cs</c>) and for the hit path
	/// here. An item with no held model (bare hands, a torch, the wrist blade) is drawn with the fist set, so it hits with it.</summary>
	public static int WeaponSet( string classId, string heldModel ) =>
		string.IsNullOrEmpty( heldModel ) ? 5 : ClassPrefix( classId ) switch { "dagger" => 2, "spear" => 3, "twohand" => 4, "fist" => 5, _ => 1 };

	static string SetPrefix( int weaponSet ) => weaponSet switch { 2 => "dagger", 3 => "spear", 4 => "twohand", 5 => "fist", _ => "onehand" };

	/// <summary>Handle below the fist, units, per weapon set: where the player model's grip bone holds the model. The drawn
	/// weapon is placed with it and the hit path's blade is the model's length less it - the same number, so the tip the
	/// host sweeps is the tip that is drawn.</summary>
	public static float GripUpUnits( int weaponSet ) => weaponSet switch { 2 => 3f, 3 => 5f, 4 => 10f, 6 => 25f, _ => 3.2f };

	/// <summary>A fist is its own blade: wrist to just past the knuckles, units.</summary>
	public const float FistBladeUnits = 6f;

	/// <summary>Blade beyond the fist for a player, units: the fist's own reach, or the held model's measured length less the
	/// handle below the grip. False when the model cannot be measured.</summary>
	public static bool TryBladeUnits( string classId, string heldModel, out float units )
	{
		var set = WeaponSet( classId, heldModel );
		if ( set == 5 )
		{
			units = FistBladeUnits;
			return true;
		}

		if ( !SwordStrikeBlade.TryHeldBladeUnits( heldModel, 0f, out var length ) )
		{
			units = 0f;
			return false;
		}

		units = Math.Max( 1f, length - GripUpUnits( set ) );
		return true;
	}

	static Clip ClipFor( PlayerCombat pc, byte attackType )
	{
		if ( pc is null || pc.IsEntityFighter )
			return null;
		return ClipFor( WeaponSet( pc.GetMeleeWeaponTimings().ClassId ?? "", pc.MeleeHeldModelPath ), pc.MeleePathIsHeavy, attackType );
	}

	static Clip ClipFor( int set, bool heavy, byte attackType )
	{
		EnsureLoaded();
		if ( Clips.Count == 0 )
			return null;

		var key = (set, heavy, attackType);
		if ( ByAttack.TryGetValue( key, out var clip ) )
			return clip;

		var prefix = SetPrefix( set );
		// only the dagger and the spear have a thrust clip; every other class thrusts with its up attack
		if ( attackType == MeleeAttackTypes.Stab && prefix is "dagger" or "spear" )
			Clips.TryGetValue( prefix + "_stab", out clip );
		else
		{
			var side = attackType == MeleeAttackTypes.Left ? "l" : attackType == MeleeAttackTypes.Right ? "r" : "up";
			Clips.TryGetValue( $"{prefix}_{(heavy ? "heavy" : "light")}_{side}", out clip );
		}

		ByAttack[key] = clip;
		return clip;
	}

	/// <summary>Rows in this pawn's table for the attack (0 = not a player, or no table: use <see cref="SwordStrikeBlade"/>).</summary>
	public static int FrameCount( PlayerCombat pc, byte attackType ) => ClipFor( pc, attackType )?.Fist.Length ?? 0;

	/// <summary>
	/// Damage-arc progress <paramref name="releaseElapsed"/> seconds into a release of <paramref name="releaseSeconds"/>,
	/// read on the strike clip's clock (it starts when the release opens). <paramref name="sweeping"/> is false while a side
	/// cut's blade is still behind the shoulder line. A release longer than the clip's sweep holds the end of the arc; a
	/// shorter one plays it faster. Returns false when this pawn has no table for the attack.
	/// </summary>
	public static bool TryReleaseProgress( PlayerCombat pc, byte attackType, float releaseElapsed, float releaseSeconds, out float progress01, out bool sweeping )
	{
		var clip = ClipFor( pc, attackType );
		if ( clip is null )
		{
			progress01 = 0f;
			sweeping = false;
			return false;
		}

		var clipSeconds = releaseElapsed * Math.Max( 1f, clip.Seconds / Math.Max( 1e-4f, releaseSeconds ) );
		progress01 = Math.Clamp( (clipSeconds - clip.From) / Math.Max( 1e-4f, clip.Seconds - clip.From ), 0f, 1f );
		sweeping = clipSeconds >= clip.From;
		return true;
	}

	/// <summary>
	/// The inverse of <see cref="TryReleaseProgress"/>: how long into a release of <paramref name="releaseSeconds"/> the
	/// damage arc reaches <paramref name="progress01"/>. False when this pawn has no table for the attack.
	/// </summary>
	public static bool TryReleaseSecondsAt( PlayerCombat pc, byte attackType, float progress01, float releaseSeconds, out float releaseElapsed )
	{
		var clip = ClipFor( pc, attackType );
		if ( clip is null )
		{
			releaseElapsed = 0f;
			return false;
		}

		var clipSeconds = clip.From + Math.Clamp( progress01, 0f, 1f ) * (clip.Seconds - clip.From);
		releaseElapsed = clipSeconds / Math.Max( 1f, clip.Seconds / Math.Max( 1e-4f, releaseSeconds ) );
		return true;
	}

	/// <summary>
	/// The strike clip's playhead (0..1 over the whole clip: the graph's <c>swing</c>) <paramref name="sinceRelease"/>
	/// seconds after the release opened, on the clock <see cref="TryReleaseProgress"/> reads the hit path with: a release of
	/// <paramref name="releaseSeconds"/> shorter than the clip's sweep plays it faster, and the follow-through keeps that
	/// pace. Both values are at the class's own pace (a staggered swing's tempo already divided out).
	/// </summary>
	public static bool TryPlayhead( int weaponSet, bool heavy, byte attackType, float sinceRelease, float releaseSeconds, out float playhead01 )
	{
		var clip = ClipFor( weaponSet, heavy, attackType );
		if ( clip is null )
		{
			playhead01 = 0f;
			return false;
		}

		var rate = releaseSeconds > 1e-4f ? Math.Max( 1f, clip.Seconds / releaseSeconds ) : 1f;
		var clipSeconds = Math.Max( 0f, sinceRelease ) * rate;
		if ( GameHacks.CombatFeelOn( CombatFeelPart.SwingTail ) )
			clipSeconds = TailWarp( clipSeconds, clip.Seconds, clip.Length );
		playhead01 = Math.Clamp( clipSeconds / Math.Max( 1e-4f, clip.Length ), 0f, 1f );
		return true;
	}

	/// <summary>The slowed end of the swing path lasts this much clip time after the sweep (at most to the follow-through hold).</summary>
	const float TailWindowClipSeconds = 0.3f;

	/// <summary>How much the blade slows at the slowest point of the tail: 0.7 = it moves at 0.3 of the clip's pace there.</summary>
	const float TailSlowdown = 0.7f;

	/// <summary>Share of the clip where its follow-through hold is reached (create_sword_anims.py FOLLOW_HOLD 0.47 of 0.64); the tail never runs past it.</summary>
	const float TailHoldShare = 0.72f;

	/// <summary>
	/// The slow tail of a swing (Mark 2026-12-27: "make the tail end of the attacks slower. It should feel like you've somewhat
	/// over extended", then "the tail end of the animation ... where the sword is nearing the end of its swing path but not
	/// during the recovery animation"). Up to the end of the damage sweep (<paramref name="sweepEnd"/>) the clip time is left
	/// exactly as it is, so the drawn blade still IS the hit path (blade_test). From there the clip's remaining travel into the
	/// follow-through is shown slower: its pace drops smoothly to 1 - <see cref="TailSlowdown"/> a quarter of the way into the
	/// window and comes back up, and the second half of the window (the blade already settling into the held follow-through,
	/// barely moving) runs as much faster, so the clip is back on its own clock when the window ends: the follow-through,
	/// settle and recovery keep their timing. Pace = 1 - k sin(2 pi tau / T): continuous with the sweep at both ends, never
	/// below 0.3, never backwards. Presentation only - nothing here is read by the host's hit path
	/// (<see cref="TryReleaseProgress"/> keeps the plain clock).
	/// </summary>
	internal static float TailWarp( float clipSeconds, float sweepEnd, float clipLength )
	{
		var window = Math.Min( TailWindowClipSeconds, clipLength * TailHoldShare - sweepEnd );
		var tau = clipSeconds - sweepEnd;
		if ( window < 0.05f || tau <= 0f || tau >= window )
			return clipSeconds;

		return clipSeconds - TailSlowdown * window / (2f * MathF.PI) * (1f - MathF.Cos( 2f * MathF.PI * tau / window ));
	}

	/// <summary>Fist and blade direction (pawn-local) at damage-arc progress 0..1; false when this pawn has no table for the attack.</summary>
	public static bool TryEvaluate( PlayerCombat pc, byte attackType, float progress01, out Vector3 fist, out Vector3 dir )
	{
		var clip = ClipFor( pc, attackType );
		if ( clip is null )
		{
			fist = default;
			dir = default;
			return false;
		}

		var clipSeconds = clip.From + Math.Clamp( progress01, 0f, 1f ) * (clip.Seconds - clip.From);
		var f = Math.Clamp( (clipSeconds - clip.T0) * clip.Rate, 0f, clip.Fist.Length - 1 );
		var i = Math.Min( (int)f, clip.Fist.Length - 2 );
		var u = f - i;
		fist = Vector3.Lerp( clip.Fist[i], clip.Fist[i + 1], u );
		dir = Rotation.Lerp( Rotation.Identity, Rotation.FromToRotation( clip.Dir[i], clip.Dir[i + 1] ), u ) * clip.Dir[i];
		return true;
	}
}
