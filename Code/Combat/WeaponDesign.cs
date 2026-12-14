using System;
using Sandbox;

namespace Survival;

public enum WeaponDesignAttack
{
	Left = MeleeAttackTypes.Left,
	Right = MeleeAttackTypes.Right,
	Overhead = MeleeAttackTypes.Forward
}

/// <summary>
/// The attack path designer (Mark 2026-11-28). Select this object while the scene is playing, pick a weapon class and a
/// swing, and edit the values: the path is drawn on the local pawn every frame and, while <see cref="UseForHits"/> is on,
/// the very next swing of that class follows it (hits, guard tests and the slash ribbon all read
/// <see cref="MeleeAttackPath"/>). Every edit is written through to <c>data/melee_arc_designs.json</c> half a second after
/// the last change and again when play ends, so the scene itself never needs saving - the values shown here are loaded
/// from that file at start, not from the scene.
/// All points are meters from the swing pivot (over the body at shoulder height): x forward, y right, z up.
/// </summary>
[Title( "Weapon Design (attack paths)" )]
public sealed class WeaponDesign : Component
{
	[Property, Group( "Which attack" ), Title( "Weapon class (melee_weapon_classes.json classId)" )]
	public string ClassId { get; set; } = MeleeWeaponClassCatalog.DefaultClassId;

	[Property, Group( "Which attack" ), Title( "Swing" )]
	public WeaponDesignAttack Attack { get; set; } = WeaponDesignAttack.Right;

	[Property, Group( "Which attack" ), Title( "Use this design for hits (off = the baked sword clip)" )]
	public bool UseForHits { get; set; }

	[Property, Group( "Shape" ), Title( "Shape (Arc sweeps, Line runs tip origin to tip end)" )]
	public MeleeArcShape Shape { get; set; } = MeleeArcShape.Arc;

	[Property, Group( "Points (m: forward, right, up)" ), Title( "Blade tip origin (Line shape)" )]
	public Vector3 TipStartMeters { get; set; }

	[Property, Group( "Points (m: forward, right, up)" ), Title( "Blade tip end (Line shape)" )]
	public Vector3 TipEndMeters { get; set; }

	[Property, Group( "Points (m: forward, right, up)" ), Title( "Hilt start" )]
	public Vector3 HiltStartMeters { get; set; }

	[Property, Group( "Points (m: forward, right, up)" ), Title( "Hilt end" )]
	public Vector3 HiltEndMeters { get; set; }

	[Property, Group( "Arc" ), Title( "Arc centre (m: forward, right, up)" )]
	public Vector3 ArcCenterMeters { get; set; }

	[Property, Group( "Arc" ), Title( "Diameter (m)" ), Range( 0.2f, 8f )]
	public float DiameterMeters { get; set; } = 3f;

	[Property, Group( "Arc" ), Title( "Total sweep (degrees)" ), Range( 0f, 360f )]
	public float ArcDegrees { get; set; } = 180f;

	[Property, Group( "Arc" ), Title( "Aim: middle of the sweep (degrees right of straight ahead)" ), Range( -180f, 180f )]
	public float AimDegrees { get; set; }

	[Property, Group( "Arc" ), Title( "Direction" )]
	public MeleeArcDirection Direction { get; set; } = MeleeArcDirection.RightToLeft;

	[Property, Group( "Arc" ), Title( "Plane tilt (degrees, + raises the right side)" ), Range( -90f, 90f )]
	public float PlaneTiltDegrees { get; set; }

	[Property, Group( "Arc" ), Title( "Plane pitch (degrees, + noses the sweep down)" ), Range( -90f, 90f )]
	public float PlanePitchDegrees { get; set; }

	[Property, Group( "Spiral" ), Title( "Spiral (which way the arc opens)" )]
	public MeleeArcSpiral Spiral { get; set; } = MeleeArcSpiral.None;

	[Property, Group( "Spiral" ), Title( "Fibonacci layout (golden spiral)" )]
	public bool Fibonacci { get; set; } = true;

	[Property, Group( "Spiral" ), Title( "Tight end radius share (Fibonacci off)" ), Range( 0f, 1f )]
	public float SpiralStartShare { get; set; } = 0.62f;

	[Property, Group( "Preview" ), Title( "Draw the path on the pawn" )]
	public bool ShowPreview { get; set; }

	[Property, Group( "Preview" ), Title( "Preview samples" ), Range( 4, 64 )]
	public int PreviewSamples { get; set; } = 32;

	/// <summary>Edits settle this long before the file is written (dragging a slider writes once, not per frame).</summary>
	const float SaveDelaySeconds = 0.5f;

	string _loadedClassId;
	WeaponDesignAttack _loadedAttack;
	int _pushedSignature;
	bool _dirty;
	RealTimeSince _sinceEdit;
	bool _warnedNoWriter;
	PlayerCombat _previewPawn;
	RealTimeSince _sincePawnSearch = 10f;

	protected override void OnStart()
	{
		MeleeArcDesignCatalog.ForceReload();
		LoadSelected();
	}

	protected override void OnUpdate()
	{
		if ( !string.Equals( _loadedClassId, ClassId?.Trim(), StringComparison.OrdinalIgnoreCase ) || _loadedAttack != Attack )
		{
			// Another class / swing was picked: its stored design replaces what is shown (the last one is already stored).
			SaveIfDirty();
			LoadSelected();
		}

		var design = ToDesign();
		var signature = design.Signature();
		if ( signature != _pushedSignature )
		{
			_pushedSignature = signature;
			MeleeArcDesignCatalog.Set( design );
			_dirty = true;
			_sinceEdit = 0f;
		}

		if ( _dirty && _sinceEdit > SaveDelaySeconds )
			SaveIfDirty();

		if ( ShowPreview )
			DrawPreview( design );
	}

	protected override void OnDisabled() => SaveIfDirty();

	void SaveIfDirty()
	{
		if ( !_dirty )
			return;
		_dirty = false;

		if ( MeleeArcDesignCatalog.Save() )
			return;

		if ( !_warnedNoWriter )
		{
			_warnedNoWriter = true;
			Log.Warning( "[WeaponDesign] Designs are only saved from the editor; this change lives until the game closes." );
		}
	}

	/// <summary>Show the stored design for the picked class and swing (a new one starts from the defaults).</summary>
	void LoadSelected()
	{
		_loadedClassId = ClassId?.Trim() ?? string.Empty;
		_loadedAttack = Attack;

		if ( !MeleeArcDesignCatalog.TryGet( _loadedClassId, (byte)Attack, out var d ) )
		{
			d = new MeleeArcDesign();
			if ( Attack == WeaponDesignAttack.Left )
				d.Direction = MeleeArcDirection.LeftToRight;
			else if ( Attack == WeaponDesignAttack.Overhead )
				d.Direction = MeleeArcDirection.TopToBottom;
		}

		UseForHits = d.Enabled;
		Shape = d.Shape;
		TipStartMeters = d.TipStartMeters;
		TipEndMeters = d.TipEndMeters;
		HiltStartMeters = d.HiltStartMeters;
		HiltEndMeters = d.HiltEndMeters;
		ArcCenterMeters = d.ArcCenterMeters;
		DiameterMeters = d.DiameterMeters;
		ArcDegrees = d.ArcDegrees;
		AimDegrees = d.AimDegrees;
		Direction = d.Direction;
		PlaneTiltDegrees = d.PlaneTiltDegrees;
		PlanePitchDegrees = d.PlanePitchDegrees;
		Spiral = d.Spiral;
		Fibonacci = d.Fibonacci;
		SpiralStartShare = d.SpiralStartShare;

		// What was just loaded is not an edit: nothing to store or write until a value moves.
		_pushedSignature = ToDesign().Signature();
	}

	MeleeArcDesign ToDesign() => new()
	{
		ClassId = ClassId?.Trim() ?? string.Empty,
		AttackType = (byte)Attack,
		Enabled = UseForHits,
		Shape = Shape,
		TipStartMeters = TipStartMeters,
		TipEndMeters = TipEndMeters,
		HiltStartMeters = HiltStartMeters,
		HiltEndMeters = HiltEndMeters,
		ArcCenterMeters = ArcCenterMeters,
		DiameterMeters = DiameterMeters,
		ArcDegrees = ArcDegrees,
		AimDegrees = AimDegrees,
		Direction = Direction,
		PlaneTiltDegrees = PlaneTiltDegrees,
		PlanePitchDegrees = PlanePitchDegrees,
		Spiral = Spiral,
		Fibonacci = Fibonacci,
		SpiralStartShare = SpiralStartShare,
	};

	PlayerCombat FindPreviewPawn()
	{
		if ( _previewPawn.IsValid() )
			return _previewPawn;
		if ( _sincePawnSearch < 1f )
			return null;

		_sincePawnSearch = 0f;
		foreach ( var pc in Scene.GetAllComponents<PlayerCombat>() )
		{
			if ( pc.IsLocalCombatDriver() && pc.Components.Get<PlayerMovement>() is not null )
				return _previewPawn = pc;
		}

		return null;
	}

	/// <summary>White: the tip's path. Yellow: the hilt's. Grey spokes: the blade at a few moments. Green ball = start, red = end.</summary>
	void DrawPreview( MeleeArcDesign design )
	{
		var pawn = FindPreviewPawn();
		if ( pawn is null )
			return;

		var samples = Math.Clamp( PreviewSamples, 4, 64 );
		var spokeEvery = Math.Max( 1, samples / 8 );
		Vector3 lastTip = default, lastHilt = default;
		for ( var i = 0; i <= samples; i++ )
		{
			MeleeAttackPath.EvaluateWorldDesign( pawn, design, i / (float)samples, out var tip, out var hilt );
			if ( i > 0 )
			{
				DebugOverlay.Line( lastTip, tip, Color.White, 0f );
				DebugOverlay.Line( lastHilt, hilt, Color.Yellow, 0f );
			}

			if ( i % spokeEvery == 0 || i == samples )
				DebugOverlay.Line( hilt, tip, Color.Gray.WithAlpha( 0.6f ), 0f );

			if ( i == 0 )
				DebugOverlay.Sphere( new Sphere( tip, 2f ), Color.Green, 0f );
			else if ( i == samples )
				DebugOverlay.Sphere( new Sphere( tip, 2f ), Color.Red, 0f );

			lastTip = tip;
			lastHilt = hilt;
		}
	}
}
