using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Pickaxe tool (spawned from <c>prefabs/tools/pickaxe_tool.prefab</c> while a <c>Mine</c> item is in the active hotbar slot).
/// Mark 2026-11-02: "like the tool we used in the voxeltest scene, where it removes just a little bit at a time in a circle
/// projected onto the surface of where you're looking. not a sphere! Thats how pickaxes work." Aim at the ground within
/// reach: a ring shows the circle the pick will take, lying on the surface (flat on a floor, upright on a cliff). Attack1
/// chips a shallow disc of that radius and <see cref="ChipDepthMeters"/> deep out of it (<see cref="VoxelBrushMode.Chip"/>);
/// holding the button swings again every <see cref="SwingSeconds"/>. A swing is a strike (Mark 2026-11-24: "long drawn out windup
/// and then a big slam onto the object theyre aimed at", one strike a second - 2 s was "far too slow"): the click starts the
/// wind-up (<see cref="PlayerAnimation.BeginPickaxeStrike"/>, seen by every peer) and the chip / rock hit lands
/// <see cref="StrikeLandsSeconds"/> later on whatever the view aims at then. The stroke goes through <see cref="PlayerTerraform"/>
/// (host re-checks reach and tool, one durability tick per stroke that changed the ground). Does nothing to the ground in a
/// scene without voxel ground. Aimed at a <see cref="MineableRock"/> it hits the rock instead (one hit per swing, the host
/// counts them: PlayerTerraform.Rock.cs).
/// </summary>
[Title( "Tool Pickaxe" )]
public sealed class ToolPickaxe : Component
{
	[Property, Group( "Input" )] public string SwingAction { get; set; } = "Attack1";

	[Property, Group( "Chip" ), Title( "Reach (m)" ), Range( 1f, 10f ), Step( 0.5f )]
	public float ReachMeters { get; set; } = 4f;

	[Property, Group( "Chip" ), Title( "Chip Radius (m)" ), Range( 0.25f, 2f ), Step( 0.05f ), Description( "Radius of the circle the pick takes off the surface." )]
	public float ChipRadiusMeters { get; set; } = 0.6f;

	[Property, Group( "Chip" ), Title( "Chip Depth (m)" ), Range( 0.1f, 1f ), Step( 0.05f ), Description( "How deep under the surface one swing cuts - a little bit at a time." )]
	public float ChipDepthMeters { get; set; } = 0.3f;

	[Property, Group( "Chip" ), Title( "Swing Interval (s)" ), Range( 0.5f, 4f ), Step( 0.05f ), Description( "One whole strike, wind-up to ready again: holding the button swings again this often." )]
	public float SwingSeconds { get; set; } = 1f;

	[Property, Group( "Chip" ), Title( "Strike Lands At (s)" ), Range( 0.2f, 3.5f ), Step( 0.05f ), Description( "Seconds from the click to the slam: the wind-up, then the hit lands on what the view aims at." )]
	public float StrikeLandsSeconds { get; set; } = 0.8f;

	[Property, Group( "Chip" ), Title( "Show Ring" )] public bool ShowRing { get; set; } = true;

	[Property, Group( "Debug" )] public bool LogChips { get; set; }

	static readonly Color RingColor = new( 0.95f, 0.85f, 0.4f );

	GameObject _pawn;
	PlayerVitals _vitals;
	PlayerGameMenuController _menu;
	PlayerTerraform _terraform;
	double _nextSwingAt;
	/// <summary>Time the swing under way lands its hit; 0 = none.</summary>
	double _strikeLandsAt;

	public void BindPawn( GameObject pawn ) => _pawn = pawn;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsLocalDriver() )
			return;
		if ( _menu is not null && _menu.IsMenuOpen )
			return;

		// Dev: console `swing` holds the attack action for a few frames (GameHacks) - the tool may update before PlayerCombat does
		GameHacks.ApplySimulatedInput( SwingAction );

		_terraform ??= Pawn.Components.Get<PlayerTerraform>();
		if ( !BuildViewCamera.TryGetViewRay( Pawn, out var origin, out var direction ) )
			return;
		var scene = Pawn.Scene.IsValid() ? Pawn.Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		// A strike under way lands at its slam, on whatever the view aims at by then
		if ( _strikeLandsAt > 0d )
		{
			if ( Time.NowDouble >= _strikeLandsAt )
			{
				_strikeLandsAt = 0d;
				LandStrike( scene, origin, direction );
			}
			else
				DrawAimRing( scene, origin, direction );
			return;
		}

		var aim = DrawAimRing( scene, origin, direction );
		var pressed = Input.Pressed( SwingAction );
		var held = Input.Down( SwingAction ) && Time.NowDouble >= _nextSwingAt;
		if ( LogChips && Input.Down( SwingAction ) )
			Log.Info( $"[ToolPickaxe] down (pressed {pressed}) aim {aim}" );
		if ( (!pressed && !held) || Time.NowDouble < _nextSwingAt || aim == AimKind.None )
			return;

		if ( ToolDurability.IsActiveToolBroken( Pawn ) )
		{
			if ( LogChips )
				Log.Info( "[ToolPickaxe] swing rejected: pickaxe broken - repair at a workbench." );
			return;
		}
		if ( aim == AimKind.Blocked )
		{
			if ( LogChips )
				Log.Info( "[ToolPickaxe] swing rejected: too tired, or this pickaxe cannot break that ground." );
			return;
		}
		if ( _terraform is null )
		{
			Log.Warning( "[ToolPickaxe] Pawn has no PlayerTerraform component - add it to the player prefab." );
			return;
		}

		// The wind-up starts now; the hit lands at the slam
		var swing = Math.Max( 0.5f, SwingSeconds );
		var lands = Math.Clamp( StrikeLandsSeconds, 0.2f, swing - 0.1f );
		_nextSwingAt = Time.NowDouble + swing;
		_strikeLandsAt = Time.NowDouble + lands;
		Pawn.Components.Get<PlayerAnimation>()?.BeginPickaxeStrike( lands, swing );
	}

	enum AimKind { None, Rock, Ground, Blocked }

	/// <summary>What the view aims at within reach: a mineable rock, chippable ground (the ring is drawn on it), or nothing.</summary>
	AimKind DrawAimRing( Scene scene, Vector3 origin, Vector3 direction )
	{
		if ( !TryTraceAim( scene, origin, direction, out var tr ) )
			return AimKind.None;

		// a mineable rock (breakable rock, boulder or spire section) takes the hit before the ground under it
		if ( MineableRock.TryResolve( tr.GameObject, out _, out _ ) )
			return _terraform is null || _terraform.CanAffordStroke( VoxelBrushMode.Chip, out _ ) ? AimKind.Rock : AimKind.Blocked;

		var target = _terraform?.Target;
		if ( target is null || !target.IsReady || !IsGround( tr.GameObject ) )
			return AimKind.None;

		var normal = tr.Normal.LengthSquared > 1e-6f ? tr.Normal.Normal : Vector3.Up;
		var affordable = _terraform is null || _terraform.CanAffordStroke( VoxelBrushMode.Chip, out _ );
		// The ground's own say: a deeper layer needs a better pickaxe, bedrock takes none (red ring, no swing)
		var chippable = _terraform is null || _terraform.CanChipGround( tr.HitPosition, normal, ChipDepthMeters, out _, out _ );
		affordable &= chippable;
		if ( ShowRing )
			VoxelBrushRings.DrawSurfaceRing( scene, tr.HitPosition, normal, ChipRadiusMeters, affordable ? RingColor : VoxelBrushRings.BlockedColor );
		return affordable ? AimKind.Ground : AimKind.Blocked;
	}

	bool TryTraceAim( Scene scene, Vector3 origin, Vector3 direction, out SceneTraceResult tr )
	{
		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, ReachMeters ) );
		tr = FarmingRules.TraceView( scene, Pawn, origin, direction, reach );
		return tr.Hit;
	}

	/// <summary>The slam: one rock hit or one ground chip on what the view aims at now (the host re-checks reach, tool and stamina).</summary>
	void LandStrike( Scene scene, Vector3 origin, Vector3 direction )
	{
		if ( _terraform is null || !TryTraceAim( scene, origin, direction, out var tr ) )
		{
			if ( LogChips )
				Log.Info( "[ToolPickaxe] slam hit nothing in reach" );
			return;
		}
		if ( ToolDurability.IsActiveToolBroken( Pawn ) || !_terraform.CanAffordStroke( VoxelBrushMode.Chip, out _ ) )
		{
			if ( LogChips )
				Log.Info( "[ToolPickaxe] slam rejected: broken or too tired" );
			return;
		}

		if ( MineableRock.TryResolve( tr.GameObject, out var rock, out var section ) )
		{
			var rockNormal = tr.Normal.LengthSquared > 1e-6f ? tr.Normal.Normal : -tr.Direction;
			rock.PlayHitChips( tr.HitPosition, rockNormal );
			_terraform.OwnerRequestMine( rock, section, tr.HitPosition, ReachMeters );
			if ( LogChips )
				Log.Info( $"[ToolPickaxe] hit {rock.GameObject.Name} section {section}" );
			return;
		}

		var target = _terraform.Target;
		if ( target is null || !target.IsReady || !IsGround( tr.GameObject ) )
			return;
		var normal = tr.Normal.LengthSquared > 1e-6f ? tr.Normal.Normal : Vector3.Up;
		if ( !_terraform.CanChipGround( tr.HitPosition, normal, ChipDepthMeters, out _, out _ ) )
			return;
		_terraform.OwnerRequestChip( tr.HitPosition, normal, ChipRadiusMeters, ChipDepthMeters, ReachMeters );
		if ( LogChips )
			Log.Info( $"[ToolPickaxe] chip at {TerrainWorldUnits.EngineToMeters( tr.HitPosition )} m, normal {normal}" );
	}

	/// <summary>Only the world's ground (heightfield chunks and voxel chunks) takes a chip - not build pieces, props or rocks.</summary>
	public static bool IsGround( GameObject hit )
	{
		for ( var g = hit; g.IsValid(); g = g.Parent )
		{
			if ( g.Tags.Has( TerrainWorldManager.TerrainTag ) || g.Tags.Has( "voxel" ) )
				return true;
		}
		return false;
	}

	GameObject Pawn => _pawn is { IsValid: true } ? _pawn : GameObject;

	bool IsLocalDriver()
	{
		if ( _pawn is null || !_pawn.IsValid() )
			return false;
		_vitals ??= _pawn.Components.Get<PlayerVitals>();
		_menu ??= _pawn.Components.Get<PlayerGameMenuController>();
		return _vitals is not null && _vitals.IsLocalInputOwnedPawn();
	}
}
