using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Hammer-placed standing torch (<c>furniture_standing_torch</c> in <c>data/build_pieces.json</c>; Mark 2026-12-17: "Yes
/// please" to a simple post with a flame and a light, in the build menu once the hammer unlocks). Always lit once built:
/// a <see cref="FireFlames"/> fire on the head and a flickering <see cref="PointLight"/> above it, both built here at run
/// time so the build ghost and an unfunded blueprint show neither. No fuel, no save state. Every machine builds its own
/// (purely visual, never networked).
/// </summary>
[Title( "Standing Torch" )]
public sealed class StandingTorch : Component
{
	const string FireChildName = "TorchFire";

	[Property, Group( "Fire" ), Title( "Head top (m)" ), Description( "Height of the head's top face above the piece origin (the origin is the foot's underside, the post is 1.5 m tall)." )]
	public float HeadTopMeters { get; set; } = 1.5f;

	[Property, Group( "Fire" ), Title( "Flame height (m)" ), Range( 0.1f, 2f )]
	public float FlameHeightMeters { get; set; } = 0.45f;

	[Property, Group( "Light" ), Title( "Light color" )]
	public Color LightColor { get; set; } = new( 1f, 0.72f, 0.35f );

	[Property, Group( "Light" ), Title( "Light radius (m)" ), Range( 1f, 40f ), Step( 0.5f )]
	public float LightRadiusMeters { get; set; } = 12f;

	GameObject _fire;
	bool _lit;
	bool _applied;

	BuildPiece Piece => Components.Get<BuildPiece>();

	bool IsPreviewGhost => Piece is { IsPreviewGhost: true } || GameObject.Tags.Has( "buildpreview" );

	/// <summary>Burns while it is a real, built piece: not the placement ghost and not a blueprint waiting for materials.</summary>
	bool ShouldBurn => !IsPreviewGhost && Piece is not { IsBlueprint: true };

	protected override void OnStart()
	{
		base.OnStart();
		Apply( force: true );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		Apply( force: false );
	}

	protected override void OnDestroy()
	{
		if ( _fire.IsValid() )
			_fire.Destroy();
		base.OnDestroy();
	}

	void Apply( bool force )
	{
		var lit = ShouldBurn;
		if ( !force && _applied && _lit == lit )
			return;

		_applied = true;
		_lit = lit;

		if ( !lit )
		{
			if ( _fire.IsValid() )
				_fire.Enabled = false;
			return;
		}

		EnsureFire();
		if ( _fire.IsValid() )
			_fire.Enabled = true;
	}

	void EnsureFire()
	{
		if ( _fire.IsValid() )
			return;

		_fire = new GameObject( false, FireChildName );
		_fire.NetworkMode = NetworkMode.Never;
		_fire.Parent = GameObject;
		_fire.Tags.Add( "ignore" );
		_fire.LocalPosition = new Vector3( 0f, 0f, TerrainWorldUnits.MetersToEngine( HeadTopMeters ) );

		// FireFlames builds its layers in OnEnabled, so the sizes go in while the object is still disabled
		var flames = _fire.Components.Create<FireFlames>();
		var h = MathF.Max( 0.1f, FlameHeightMeters );
		flames.HeightMeters = h;
		flames.BaseWidthMeters = h * 0.3f;
		flames.CoreCount = 1;
		flames.FlameCount = 4;
		flames.LickCount = 3;
		flames.EmberCount = 3;
		flames.EmberRiseMeters = h * 2.5f;
		flames.FlameSeconds = 0.6f;
		flames.WindLeanMeters = h * 0.2f;

		var lamp = new GameObject( true, "TorchLight" );
		lamp.NetworkMode = NetworkMode.Never;
		lamp.Parent = _fire;
		lamp.LocalPosition = new Vector3( 0f, 0f, TerrainWorldUnits.MetersToEngine( h * 0.5f ) );
		var light = lamp.Components.Create<PointLight>();
		light.LightColor = LightColor;
		light.Radius = TerrainWorldUnits.MetersToEngine( LightRadiusMeters );
		light.Shadows = false;

		var flicker = lamp.Components.Create<FireLightFlicker>();
		flicker.Flicker01 = 0.3f;
		flicker.SpeedHz = 8f;
		flicker.RadiusSwing01 = 0.06f;
		flicker.Seed = GameObject.Id.GetHashCode() & 0xFFFF;
	}
}
