using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>Where both hands and the weapon are at one moment of a move (meters from the swing pivot: x forward, y right, z up).</summary>
public struct WeaponMovePose
{
	public Vector3 Right;
	public Vector3 Left;
	/// <summary>Where the weapon's head points when it is not laid through both hands (a rigid weapon, a sliding left hand).</summary>
	public Vector3 Dir;
	/// <summary>Hand places along a shaft, meters from the butt.</summary>
	public float RightGrip, LeftGrip;

	public static WeaponMovePose Lerp( in WeaponMovePose a, in WeaponMovePose b, float t ) => new()
	{
		Right = Vector3.Lerp( a.Right, b.Right, t ),
		Left = Vector3.Lerp( a.Left, b.Left, t ),
		Dir = Vector3.Lerp( a.Dir, b.Dir, t ),
		RightGrip = a.RightGrip + (b.RightGrip - a.RightGrip) * t,
		LeftGrip = a.LeftGrip + (b.LeftGrip - a.LeftGrip) * t,
	};
}

/// <summary>How a move's weapon is carried.</summary>
public enum WeaponMoveHold
{
	/// <summary>A pole laid through both hands: each key places both fists and how far up the shaft they sit.</summary>
	Shaft,
	/// <summary>A pole in the right fist pointing along the key's direction; the left hand slides on it as far as it reaches.</summary>
	ShaftSlide,
	/// <summary>The weapon is rigid in the right fist and points along the key's direction; the left arm is the clip's.</summary>
	Rigid,
	/// <summary>Both fists are placed, the weapon rides the right fist as the clip holds it (fist weapons, a two-fist guard).</summary>
	Fists
}

/// <summary>One keyed track: poses at shares 0..1, read with a smooth spline through the keys.</summary>
public sealed class WeaponMoveTrack
{
	public float[] Times = Array.Empty<float>();
	public WeaponMovePose[] Poses = Array.Empty<WeaponMovePose>();

	public bool Valid => Poses.Length > 0;

	public WeaponMovePose Evaluate( float t )
	{
		var n = Poses.Length;
		if ( n == 1 || t <= Times[0] )
			return Poses[0];
		if ( t >= Times[n - 1] )
			return Poses[n - 1];

		var i = 0;
		while ( i < n - 2 && t > Times[i + 1] )
			i++;

		var s = (t - Times[i]) / MathF.Max( 1e-5f, Times[i + 1] - Times[i] );
		ref readonly var p0 = ref Poses[Math.Max( 0, i - 1 )];
		ref readonly var p1 = ref Poses[i];
		ref readonly var p2 = ref Poses[i + 1];
		ref readonly var p3 = ref Poses[Math.Min( n - 1, i + 2 )];
		return new WeaponMovePose
		{
			Right = Spline( p0.Right, p1.Right, p2.Right, p3.Right, s ),
			Left = Spline( p0.Left, p1.Left, p2.Left, p3.Left, s ),
			Dir = Spline( p0.Dir, p1.Dir, p2.Dir, p3.Dir, s ),
			RightGrip = p1.RightGrip + (p2.RightGrip - p1.RightGrip) * s,
			LeftGrip = p1.LeftGrip + (p2.LeftGrip - p1.LeftGrip) * s,
		};
	}

	/// <summary>Catmull-Rom through p1..p2: the weapon keeps its speed across a key instead of stopping on it.</summary>
	static Vector3 Spline( Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float s )
	{
		var s2 = s * s;
		var s3 = s2 * s;
		return 0.5f * ((2f * p1) + (p2 - p0) * s + (2f * p0 - 5f * p1 + 4f * p2 - p3) * s2 + (3f * p1 - p0 - 3f * p2 + p3) * s3);
	}
}

/// <summary>One attack of a weapon class: the wind-up it is drawn through and the strike the hit follows.</summary>
public sealed class WeaponAttackMove
{
	public WeaponMoveHold Hold;
	/// <summary>Wind-up, 0 = the press, 1 = fully drawn. The weapon keeps moving the whole way (Mark 2026-12-02: "an animated windup, not just snap to a position and wait out a timer").</summary>
	public WeaponMoveTrack Windup = new();
	/// <summary>Strike, 0..1 of the damage window. The host hits along this track.</summary>
	public WeaponMoveTrack Strike = new();
	/// <summary>Which point does the damage: the weapon's head, or a fist ("left" / "right").</summary>
	public string Tip = "weapon";
	/// <summary>Body clip under the arms: "stab" plays the thrust clips, anything else the side's own.</summary>
	public string Clip = string.Empty;
}

/// <summary>
/// Keyed weapon moves per melee class (<c>data/weapon_moves.json</c>, Mark 2026-12-02): the staff's two-handed strikes,
/// the spear's jabs, punches, the dagger's side stab, and the guard poses that need both hands placed. One row is read
/// twice: the host hits along the strike track (<see cref="MeleeAttackPath"/>) and every peer poses the weapon and both
/// arms on the same keys (<see cref="PlayerAnimation"/> WeaponMoves), so what is drawn is what hits.
/// Every point is in meters from the swing pivot (over the body at shoulder height): x forward, y right, z up.
/// </summary>
public static class WeaponMoveCatalog
{
	const string FilePath = "data/weapon_moves.json";

	sealed class KeyRow
	{
		public float T { get; set; }
		public float[] R { get; set; }
		public float[] L { get; set; }
		public float[] Dir { get; set; }
		public float? Rg { get; set; }
		public float? Lg { get; set; }
	}

	sealed class AttackRow
	{
		public string Hold { get; set; }
		public string Tip { get; set; }
		public string Clip { get; set; }
		public List<KeyRow> Windup { get; set; }
		public List<KeyRow> Strike { get; set; }
	}

	sealed class GuardRow
	{
		public string Hold { get; set; }
		public KeyRow Pose { get; set; }
	}

	sealed class ClassRow
	{
		public string ClassId { get; set; }
		public float RightGripMeters { get; set; }
		public float LeftGripMeters { get; set; }
		public Dictionary<string, AttackRow> Attacks { get; set; }
		public Dictionary<string, GuardRow> Guards { get; set; }
	}

	sealed class MoveFile
	{
		public List<ClassRow> Classes { get; set; } = new();
	}

	sealed class ClassMoves
	{
		public readonly WeaponAttackMove[] Attacks = new WeaponAttackMove[4];
		public readonly WeaponMovePose?[] Guards = new WeaponMovePose?[3];
		public readonly WeaponMoveHold[] GuardHolds = new WeaponMoveHold[3];
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	static readonly Dictionary<string, ClassMoves> ByClass = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;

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
		ByClass.Clear();

		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;
				var file = JsonSerializer.Deserialize<MoveFile>( FileSystem.Mounted.ReadAllText( path ), JsonOptions );
				if ( file?.Classes is null )
					continue;
				foreach ( var row in file.Classes )
				{
					if ( row is not null && !string.IsNullOrWhiteSpace( row.ClassId ) )
						ByClass[row.ClassId.Trim()] = Build( row );
				}

				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[WeaponMoveCatalog] Failed reading '{path}': {e.Message}" );
			}
		}
	}

	static ClassMoves Build( ClassRow row )
	{
		var moves = new ClassMoves();
		if ( row.Attacks is not null )
		{
			foreach ( var (name, a) in row.Attacks )
			{
				if ( a is null || !TryAttackType( name, out var type ) )
					continue;
				var move = new WeaponAttackMove
				{
					Hold = ParseHold( a.Hold ),
					Tip = string.IsNullOrWhiteSpace( a.Tip ) ? "weapon" : a.Tip.Trim().ToLowerInvariant(),
					Clip = a.Clip?.Trim().ToLowerInvariant() ?? string.Empty,
					Windup = BuildTrack( a.Windup, row ),
					Strike = BuildTrack( a.Strike, row ),
				};
				if ( move.Strike.Valid )
					moves.Attacks[type] = move;
			}
		}

		if ( row.Guards is not null )
		{
			foreach ( var (name, g) in row.Guards )
			{
				if ( g?.Pose is null )
					continue;
				var side = name.Trim().ToLowerInvariant() switch { "left" => SwingDirs.Left, "right" => SwingDirs.Right, _ => SwingDirs.Up };
				moves.Guards[side] = ToPose( g.Pose, row );
				moves.GuardHolds[side] = ParseHold( g.Hold );
			}
		}

		return moves;
	}

	static bool TryAttackType( string name, out byte type )
	{
		type = MeleeAttackTypes.Right;
		switch ( name?.Trim().ToLowerInvariant() )
		{
			case "right": type = MeleeAttackTypes.Right; return true;
			case "left": type = MeleeAttackTypes.Left; return true;
			case "overhead" or "forward": type = MeleeAttackTypes.Forward; return true;
			case "stab": type = MeleeAttackTypes.Stab; return true;
			default: return false;
		}
	}

	static WeaponMoveHold ParseHold( string hold ) => hold?.Trim().ToLowerInvariant() switch
	{
		"shaft" => WeaponMoveHold.Shaft,
		"shaftslide" => WeaponMoveHold.ShaftSlide,
		"fists" => WeaponMoveHold.Fists,
		_ => WeaponMoveHold.Rigid
	};

	static WeaponMoveTrack BuildTrack( List<KeyRow> keys, ClassRow row )
	{
		var track = new WeaponMoveTrack();
		if ( keys is null || keys.Count == 0 )
			return track;

		keys.Sort( ( a, b ) => a.T.CompareTo( b.T ) );
		track.Times = new float[keys.Count];
		track.Poses = new WeaponMovePose[keys.Count];
		for ( var i = 0; i < keys.Count; i++ )
		{
			track.Times[i] = keys[i].T;
			track.Poses[i] = ToPose( keys[i], row );
		}

		return track;
	}

	static WeaponMovePose ToPose( KeyRow key, ClassRow row ) => new()
	{
		Right = ToVector( key.R ),
		Left = ToVector( key.L ),
		Dir = key.Dir is { Length: >= 3 } ? ToVector( key.Dir ) : Vector3.Forward,
		RightGrip = key.Rg ?? row.RightGripMeters,
		LeftGrip = key.Lg ?? row.LeftGripMeters,
	};

	static Vector3 ToVector( float[] v ) => v is { Length: >= 3 } ? new Vector3( v[0], v[1], v[2] ) : Vector3.Zero;

	/// <summary>The keyed move of this class for this attack, if it has one. One dictionary probe when the class has none.</summary>
	public static bool TryGetAttack( string classId, byte attackType, out WeaponAttackMove move )
	{
		move = null;
		if ( !_loaded )
			EnsureLoaded();
		if ( classId is null || attackType >= 4 || !ByClass.TryGetValue( classId, out var moves ) )
			return false;
		move = moves.Attacks[attackType];
		return move is not null;
	}

	/// <summary>The keyed guard pose of this class for a guard side (<see cref="SwingDirs"/> Left / Right / Up), if it has one.</summary>
	public static bool TryGetGuard( string classId, byte side, out WeaponMovePose pose, out WeaponMoveHold hold )
	{
		pose = default;
		hold = WeaponMoveHold.Rigid;
		if ( !_loaded )
			EnsureLoaded();
		if ( classId is null || side >= 3 || !ByClass.TryGetValue( classId, out var moves ) || moves.Guards[side] is not { } found )
			return false;
		pose = found;
		hold = moves.GuardHolds[side];
		return true;
	}

	/// <summary>Unit direction of a shaft laid through both fists, butt toward head.</summary>
	public static Vector3 ShaftDirection( in WeaponMovePose pose )
	{
		var along = pose.Left - pose.Right;
		if ( pose.LeftGrip < pose.RightGrip )
			along = -along;
		return along.LengthSquared > 1e-8f ? along.Normal : Vector3.Forward;
	}

	/// <summary>
	/// The damaging point and the heel of the weapon for a pose, in the same meters: the head of a shaft laid through the
	/// hands, the end of a rigid weapon <paramref name="bladeMeters"/> out of the right fist, or a fist a little ahead of itself.
	/// </summary>
	public static void TipAndHeel( WeaponAttackMove move, in WeaponMovePose pose, float lengthMeters, float bladeMeters, out Vector3 tip, out Vector3 heel )
	{
		if ( move.Tip is "left" or "right" )
		{
			var fist = move.Tip == "left" ? pose.Left : pose.Right;
			var shoulder = new Vector3( 0f, move.Tip == "left" ? -0.19f : 0.19f, -0.05f );
			var reach = fist - shoulder;
			var dir = reach.LengthSquared > 1e-6f ? reach.Normal : Vector3.Forward;
			tip = fist + dir * 0.14f;
			heel = fist - dir * 0.22f;
			return;
		}

		if ( move.Hold == WeaponMoveHold.Shaft )
		{
			var dir = ShaftDirection( pose );
			var butt = pose.Right - dir * pose.RightGrip;
			tip = butt + dir * lengthMeters;
			heel = butt + dir * MathF.Max( pose.RightGrip, pose.LeftGrip );
			return;
		}

		var along = pose.Dir.LengthSquared > 1e-8f ? pose.Dir.Normal : Vector3.Forward;
		tip = pose.Right + along * bladeMeters;
		heel = pose.Right;
	}
}
