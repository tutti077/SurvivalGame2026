using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>How a designed attack moves the blade tip.</summary>
public enum MeleeArcShape
{
	/// <summary>The tip sweeps an arc (optionally a spiral) round the arc centre.</summary>
	Arc,
	/// <summary>The tip runs straight from its origin point to its end point (a straight thrust).</summary>
	Line
}

/// <summary>Which way a designed arc sweeps, seen from behind the attacker.</summary>
public enum MeleeArcDirection
{
	RightToLeft,
	LeftToRight,
	TopToBottom,
	BottomToTop
}

public enum MeleeArcSpiral
{
	/// <summary>A plain circle arc.</summary>
	None,
	/// <summary>The tip starts close to the centre and opens out to the full diameter.</summary>
	Outward,
	/// <summary>The tip starts at the full diameter and closes in.</summary>
	Inward
}

/// <summary>
/// One designed attack path for a weapon class and swing direction (Mark 2026-11-28: "we need a way to set the blade tip
/// origin point, blade tip end point, weapon hilt start/end points, the diameter of the arc, the direction of the arcs, the
/// overall degrees ... which way it spirals ... if it has the fibonacci layout"). Authored live on <see cref="WeaponDesign"/>,
/// stored in <c>data/melee_arc_designs.json</c>, sampled by <see cref="MeleeAttackPath"/> in place of the baked sword clip
/// (<see cref="SwordStrikeBlade"/>) while <see cref="Enabled"/>.
/// Every point is in meters from the swing pivot (over the body at shoulder height): x forward, y right, z up. Converted
/// to pawn units once, in <see cref="EvaluateLocal"/>.
/// </summary>
public sealed class MeleeArcDesign
{
	public string ClassId = string.Empty;
	public byte AttackType = MeleeAttackTypes.Right;
	public bool Enabled;
	public MeleeArcShape Shape = MeleeArcShape.Arc;

	public Vector3 TipStartMeters = new( 0.6f, 0.9f, 0f );
	public Vector3 TipEndMeters = new( 1.5f, 0f, 0f );
	public Vector3 HiltStartMeters = new( 0.3f, 0.3f, -0.2f );
	public Vector3 HiltEndMeters = new( 0.4f, -0.2f, -0.2f );

	public Vector3 ArcCenterMeters = new( 0.1f, 0f, -0.15f );
	public float DiameterMeters = 3f;
	public float ArcDegrees = 180f;
	public float AimDegrees;
	public MeleeArcDirection Direction = MeleeArcDirection.RightToLeft;
	public float PlaneTiltDegrees;
	public float PlanePitchDegrees;
	public MeleeArcSpiral Spiral = MeleeArcSpiral.None;
	public bool Fibonacci = true;
	public float SpiralStartShare = 0.62f;

	/// <summary>The golden ratio: a Fibonacci spiral's radius grows by this every quarter turn.</summary>
	const float Phi = 1.6180339f;

	/// <summary>Changes whenever any value does (the design component's "did the designer touch something" test).</summary>
	public int Signature()
	{
		var a = HashCode.Combine( ClassId, AttackType, Enabled, Shape, TipStartMeters, TipEndMeters, HiltStartMeters, HiltEndMeters );
		var b = HashCode.Combine( ArcCenterMeters, DiameterMeters, ArcDegrees, AimDegrees, Direction, PlaneTiltDegrees, PlanePitchDegrees, Spiral );
		return HashCode.Combine( a, b, Fibonacci, SpiralStartShare );
	}

	/// <summary>Tip and hilt at swing progress 0..1 in design space (meters from the swing pivot: forward, right, up).</summary>
	public void EvaluateMeters( float progress01, out Vector3 tip, out Vector3 hilt )
	{
		var p = Math.Clamp( progress01, 0f, 1f );
		hilt = Vector3.Lerp( HiltStartMeters, HiltEndMeters, p );

		if ( Shape == MeleeArcShape.Line )
		{
			tip = Vector3.Lerp( TipStartMeters, TipEndMeters, p );
			return;
		}

		var vertical = Direction is MeleeArcDirection.TopToBottom or MeleeArcDirection.BottomToTop;
		var sign = Direction is MeleeArcDirection.RightToLeft or MeleeArcDirection.TopToBottom ? 1f : -1f;
		var roll = ((vertical ? 90f : 0f) + PlaneTiltDegrees) * (MathF.PI / 180f);
		var pitch = PlanePitchDegrees * (MathF.PI / 180f);

		// The sweep plane's two axes: "ahead" and "side". Side is right for a level cut and up for a vertical one
		// (plus the tilt); the pitch then noses the whole plane down.
		var side = new Vector3( 0f, MathF.Cos( roll ), MathF.Sin( roll ) );
		var ahead = new Vector3( MathF.Cos( pitch ), 0f, -MathF.Sin( pitch ) );
		side = new Vector3( side.z * MathF.Sin( pitch ), side.y, side.z * MathF.Cos( pitch ) );

		var arc = Math.Max( 0f, ArcDegrees );
		var theta = (AimDegrees + sign * (0.5f - p) * arc) * (MathF.PI / 180f);
		var radius = Math.Max( 0f, DiameterMeters ) * 0.5f * SpiralFactor( p, arc );
		tip = ArcCenterMeters + (ahead * MathF.Cos( theta ) + side * MathF.Sin( theta )) * radius;
	}

	/// <summary>Share of the full radius at swing progress <paramref name="p"/>.</summary>
	float SpiralFactor( float p, float arcDegrees )
	{
		if ( Spiral == MeleeArcSpiral.None )
			return 1f;

		var open = Spiral == MeleeArcSpiral.Outward ? p : 1f - p; // 0 = tightest, 1 = full radius
		if ( Fibonacci )
			return MathF.Pow( Phi, -(1f - open) * arcDegrees / 90f );

		return Math.Clamp( SpiralStartShare, 0f, 1f ) + (1f - Math.Clamp( SpiralStartShare, 0f, 1f )) * open;
	}

	/// <summary>
	/// Tip and heel in <see cref="MeleeAttackPath"/>'s pawn-local frame (x forward, y up from the feet, z right; units).
	/// The one place design meters become units.
	/// </summary>
	public void EvaluateLocal( float progress01, float unitsPerMeter, float pivotHeightUnits, out Vector3 tipLocal, out Vector3 heelLocal )
	{
		EvaluateMeters( progress01, out var tip, out var hilt );
		tipLocal = new Vector3( tip.x * unitsPerMeter, pivotHeightUnits + tip.z * unitsPerMeter, tip.y * unitsPerMeter );
		heelLocal = new Vector3( hilt.x * unitsPerMeter, pivotHeightUnits + hilt.z * unitsPerMeter, hilt.y * unitsPerMeter );
	}
}

/// <summary>
/// The designed attack paths by weapon class and swing direction (<c>data/melee_arc_designs.json</c>). A class with no
/// enabled design keeps the baked sword clip path. <see cref="WeaponDesign"/> edits rows live through <see cref="Set"/>
/// and <see cref="Save"/>; the file is written by the editor (<see cref="ProjectWriter"/>,
/// <c>Editor/MeleeArcDesignProjectWriter.cs</c>), never from a shipped game.
/// </summary>
public static class MeleeArcDesignCatalog
{
	const string FilePath = "data/melee_arc_designs.json";
	const int AttackTypeCount = 3;

	/// <summary>Set by the editor: writes the JSON text to <c>Assets/data/melee_arc_designs.json</c> in the project.</summary>
	public static Action<string> ProjectWriter { get; set; }

	static readonly Dictionary<string, MeleeArcDesign[]> ByClass = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;
	static bool _anyEnabled;

	sealed class DesignRow
	{
		public string ClassId { get; set; }
		public string Attack { get; set; }
		public bool Enabled { get; set; }
		public string Shape { get; set; }
		public float[] TipStartMeters { get; set; }
		public float[] TipEndMeters { get; set; }
		public float[] HiltStartMeters { get; set; }
		public float[] HiltEndMeters { get; set; }
		public float[] ArcCenterMeters { get; set; }
		public float DiameterMeters { get; set; }
		public float ArcDegrees { get; set; }
		public float AimDegrees { get; set; }
		public string Direction { get; set; }
		public float PlaneTiltDegrees { get; set; }
		public float PlanePitchDegrees { get; set; }
		public string Spiral { get; set; }
		public bool Fibonacci { get; set; }
		public float SpiralStartShare { get; set; }
	}

	sealed class DesignFile
	{
		public List<DesignRow> Designs { get; set; } = new();
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
		WriteIndented = true,
	};

	public static string AttackName( byte attackType ) => attackType switch
	{
		MeleeAttackTypes.Left => "Left",
		MeleeAttackTypes.Forward => "Overhead",
		_ => "Right"
	};

	static byte AttackFromName( string name ) => name?.Trim().ToLowerInvariant() switch
	{
		"left" => MeleeAttackTypes.Left,
		"overhead" or "forward" => MeleeAttackTypes.Forward,
		_ => MeleeAttackTypes.Right
	};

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
		_anyEnabled = false;

		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;
				var file = JsonSerializer.Deserialize<DesignFile>( FileSystem.Mounted.ReadAllText( path ), JsonOptions );
				if ( file?.Designs is null )
					continue;
				foreach ( var row in file.Designs )
				{
					if ( row is null || string.IsNullOrWhiteSpace( row.ClassId ) )
						continue;
					Store( FromRow( row ) );
				}

				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[MeleeArcDesignCatalog] Failed reading '{path}': {e.Message}" );
			}
		}
	}

	static void Store( MeleeArcDesign design )
	{
		var classId = design.ClassId.Trim();
		if ( !ByClass.TryGetValue( classId, out var rows ) )
			ByClass[classId] = rows = new MeleeArcDesign[AttackTypeCount];
		rows[Math.Min( design.AttackType, (byte)(AttackTypeCount - 1) )] = design;

		_anyEnabled = false;
		foreach ( var set in ByClass.Values )
		{
			foreach ( var d in set )
				_anyEnabled |= d is { Enabled: true };
		}
	}

	/// <summary>The stored design for this class and swing, enabled or not (the design component loads it to edit).</summary>
	public static bool TryGet( string classId, byte attackType, out MeleeArcDesign design )
	{
		EnsureLoaded();
		design = null;
		if ( string.IsNullOrWhiteSpace( classId ) || attackType >= AttackTypeCount )
			return false;
		if ( !ByClass.TryGetValue( classId.Trim(), out var rows ) )
			return false;
		design = rows[attackType];
		return design is not null;
	}

	/// <summary>The design the hit path should follow: only an enabled one. One flag test when nothing is designed.</summary>
	public static bool TryGetActive( string classId, byte attackType, out MeleeArcDesign design )
	{
		design = null;
		if ( !_loaded )
			EnsureLoaded();
		if ( !_anyEnabled || classId is null || attackType >= AttackTypeCount )
			return false;
		if ( !ByClass.TryGetValue( classId, out var rows ) )
			return false;
		design = rows[attackType];
		return design is { Enabled: true };
	}

	/// <summary>Replace (or add) a design in memory: the very next swing follows it. <see cref="Save"/> writes the file.
	/// The catalog keeps the object, so the caller hands over a fresh one each time.</summary>
	public static void Set( MeleeArcDesign design )
	{
		if ( design is null || string.IsNullOrWhiteSpace( design.ClassId ) )
			return;
		EnsureLoaded();
		Store( design );
	}

	/// <summary>Write every stored design to the project's JSON. False outside the editor (nothing can write it there).</summary>
	public static bool Save()
	{
		EnsureLoaded();
		if ( ProjectWriter is null )
			return false;

		var file = new DesignFile();
		foreach ( var set in ByClass.Values )
		{
			foreach ( var d in set )
			{
				if ( d is not null )
					file.Designs.Add( ToRow( d ) );
			}
		}

		file.Designs.Sort( ( a, b ) =>
		{
			var byClass = string.Compare( a.ClassId, b.ClassId, StringComparison.OrdinalIgnoreCase );
			return byClass != 0 ? byClass : string.Compare( a.Attack, b.Attack, StringComparison.Ordinal );
		} );

		try
		{
			ProjectWriter( JsonSerializer.Serialize( file, JsonOptions ) );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[MeleeArcDesignCatalog] Could not write '{FilePath}': {e.Message}" );
			return false;
		}
	}

	static float[] ToArray( Vector3 v ) => new[] { v.x, v.y, v.z };

	static Vector3 ToVector( float[] a, Vector3 fallback ) =>
		a is { Length: >= 3 } ? new Vector3( a[0], a[1], a[2] ) : fallback;

	static T ParseEnum<T>( string text, T fallback ) where T : struct, Enum =>
		Enum.TryParse<T>( text, true, out var value ) ? value : fallback;

	static DesignRow ToRow( MeleeArcDesign d ) => new()
	{
		ClassId = d.ClassId,
		Attack = AttackName( d.AttackType ),
		Enabled = d.Enabled,
		Shape = d.Shape.ToString(),
		TipStartMeters = ToArray( d.TipStartMeters ),
		TipEndMeters = ToArray( d.TipEndMeters ),
		HiltStartMeters = ToArray( d.HiltStartMeters ),
		HiltEndMeters = ToArray( d.HiltEndMeters ),
		ArcCenterMeters = ToArray( d.ArcCenterMeters ),
		DiameterMeters = d.DiameterMeters,
		ArcDegrees = d.ArcDegrees,
		AimDegrees = d.AimDegrees,
		Direction = d.Direction.ToString(),
		PlaneTiltDegrees = d.PlaneTiltDegrees,
		PlanePitchDegrees = d.PlanePitchDegrees,
		Spiral = d.Spiral.ToString(),
		Fibonacci = d.Fibonacci,
		SpiralStartShare = d.SpiralStartShare,
	};

	static MeleeArcDesign FromRow( DesignRow r )
	{
		var d = new MeleeArcDesign();
		d.ClassId = r.ClassId.Trim();
		d.AttackType = AttackFromName( r.Attack );
		d.Enabled = r.Enabled;
		d.Shape = ParseEnum( r.Shape, d.Shape );
		d.TipStartMeters = ToVector( r.TipStartMeters, d.TipStartMeters );
		d.TipEndMeters = ToVector( r.TipEndMeters, d.TipEndMeters );
		d.HiltStartMeters = ToVector( r.HiltStartMeters, d.HiltStartMeters );
		d.HiltEndMeters = ToVector( r.HiltEndMeters, d.HiltEndMeters );
		d.ArcCenterMeters = ToVector( r.ArcCenterMeters, d.ArcCenterMeters );
		d.DiameterMeters = r.DiameterMeters;
		d.ArcDegrees = r.ArcDegrees;
		d.AimDegrees = r.AimDegrees;
		d.Direction = ParseEnum( r.Direction, d.Direction );
		d.PlaneTiltDegrees = r.PlaneTiltDegrees;
		d.PlanePitchDegrees = r.PlanePitchDegrees;
		d.Spiral = ParseEnum( r.Spiral, d.Spiral );
		d.Fibonacci = r.Fibonacci;
		d.SpiralStartShare = r.SpiralStartShare;
		return d;
	}
}
