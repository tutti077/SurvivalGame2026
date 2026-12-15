using System;
using Sandbox;
using Sandbox.Citizen;

namespace Survival;

/// <summary>
/// Held light sources (torch, lantern): the prop in the hand, its flame and the point light on it. Driven by
/// the main-hand profile's <c>heldLight</c> block (<see cref="HeldLightData"/>), so every peer builds
/// the same prop from the synced main-hand id. Torch = a vertical stick held in the right hand
/// (Citizen <c>holdtype=HoldItem</c>, right-handed — the <c>HoldItem_RH_Pose_Standing</c> /
/// <c>HoldItem_RH_Hand_Basic</c> clips) with flames (<see cref="FireFlames"/>) and the light at its tip; lantern = an
/// open cage (base, cap, four corner posts) hanging below the relaxed right hand at hip height with a small flame and
/// the light inside it (Mark 2026-11-30: fire on the torch and the lantern). Props are local presentation
/// (<see cref="NetworkMode.Never"/>) exactly like the melee demo stick.
/// </summary>
public sealed partial class PlayerAnimation
{
	const string HeldLightObjectName = "held_light_prop";
	const string HeldLightFlameObjectName = "held_light_flame";
	const string HeldLightLampObjectName = "held_light_lamp";

	[Property, Group( "Held light" ), Title( "Show held light props" )]
	public bool ShowHeldLightProps { get; set; } = true;

	[Property, Group( "Held light" ), Title( "Torch length (m)" ), Range( 0.2f, 1.5f ), Step( 0.01f )]
	public float TorchLengthMeters { get; set; } = 0.6f;

	[Property, Group( "Held light" ), Title( "Torch thickness (m)" ), Range( 0.01f, 0.15f ), Step( 0.005f )]
	public float TorchThicknessMeters { get; set; } = 0.04f;

	/// <summary>Where along the torch the hand sits: 0 = bottom end, 0.5 = middle.</summary>
	[Property, Group( "Held light" ), Title( "Torch grip along length (0=bottom)" ), Range( 0f, 1f ), Step( 0.01f )]
	public float TorchGripAlongLength { get; set; } = 0.25f;

	/// <summary>Width of the torch's fire; its flames climb 2.5x this.</summary>
	[Property, Group( "Held light" ), Title( "Torch flame size (m)" ), Range( 0.02f, 0.3f ), Step( 0.01f )]
	public float TorchFlameSizeMeters { get; set; } = 0.1f;

	[Property, Group( "Held light" ), Title( "Torch wood tint" )]
	public Color TorchWoodTint { get; set; } = new( 0.45f, 0.3f, 0.16f, 1f );

	/// <summary>How far below the hand the lantern body hangs.</summary>
	[Property, Group( "Held light" ), Title( "Lantern hang (m)" ), Range( 0f, 0.8f ), Step( 0.01f )]
	public float LanternHangMeters { get; set; } = 0.28f;

	[Property, Group( "Held light" ), Title( "Lantern size (m)" )]
	public Vector3 LanternSizeMeters { get; set; } = new( 0.16f, 0.16f, 0.22f );

	[Property, Group( "Held light" ), Title( "Lantern tint" )]
	public Color LanternTint { get; set; } = new( 0.3f, 0.3f, 0.33f, 1f );

	GameObject _heldLightProp;
	ModelRenderer _heldLightRenderer;
	GameObject _heldLightFlame;
	PointLight _heldLight;
	HeldLightAnchor _heldLightBuiltAnchor;
	float _heldLightMeshHalfExtent = 0.5f;

	/// <summary>Flame + light are off while the pawn is wet or the flame is under water (Mark 2026-11-02). Probed a few times a second.</summary>
	bool _heldLightDoused;
	double _nextHeldLightDouseProbeAt;
	const float HeldLightDouseProbeInterval = 0.2f;

	/// <summary>Held-light block of whatever this peer knows is in the main hand, or null.</summary>
	HeldLightData ResolveHeldLightProfile()
	{
		var id = ResolvePresentationMainHandId();
		if ( string.IsNullOrWhiteSpace( id ) )
			return null;

		return EquipmentCatalog.TryGet( id, out var profile ) ? profile.HeldLight : null;
	}

	/// <summary>Main-hand id as this peer sees it: local slots on host / owner, host Sync on other peers.</summary>
	string ResolvePresentationMainHandId()
	{
		var networked = GameObject.Network is { Active: true };
		if ( networked && GameObject.IsProxy )
			return Components.Get<PlayerEquipment>()?.NetworkedMainHandResourceId ?? string.Empty;

		_equippedItem ??= Components.Get<PlayerEquippedItem>();
		return _equippedItem is { IsValid: true } ? _equippedItem.EquippedResourceId : string.Empty;
	}

	/// <summary>Citizen right-handed item hold (torch). The sword is never up at the same time.</summary>
	void ApplyHoldItemRightHold()
	{
		DestroyMeleeDemoStick();

		if ( _animHelper is not null && _animHelper.IsValid() )
		{
			_animHelper.HoldType = CitizenAnimationHelper.HoldTypes.HoldItem;
			_animHelper.Handedness = CitizenAnimationHelper.Hand.Right;
			_animHelper.IsWeaponLowered = false;
		}

		var body = ResolveBody();
		if ( body is null )
			return;

		body.Set( "holdtype", (int)CitizenAnimationHelper.HoldTypes.HoldItem );
		body.Set( "holdtype_handedness", (int)CitizenAnimationHelper.Hand.Right );
		body.Set( "holdtype_pose", 0f );
		body.Set( "b_weapon_lower", false );
	}

	/// <summary>OnPreRender, after the sword: place the torch / lantern on the right hand bone.</summary>
	void TickHeldLightProp()
	{
		var data = ResolveHeldLightProfile();
		if ( data is null || !ShowHeldLightProps || _hitReactionPoseActive || _ledgeMantlePoseActive
		     || _appliedHoldPose == HoldPose.MeleeTwoHand )
		{
			DestroyHeldLightProp();
			return;
		}

		var anchor = data.ResolveAnchor();
		EnsureHeldLightProp( data, anchor );
		if ( _heldLightProp is null || !_heldLightProp.IsValid() )
			return;

		var body = ResolveBody();
		if ( body is null || !body.IsValid()
		     || !TryGetFirstBoneTransform( body, DemoStickRightBoneCandidates, out var handTx ) )
			return;

		// placed once the player model has its pose (PlaceHeldLightProp): a player is drawn with that body, not this one
		_heldLightEngineHand = handTx;
		_heldLightAnchorNow = anchor;
		_heldLightPlaceReady = true;
	}

	bool _heldLightPlaceReady;
	Transform _heldLightEngineHand;
	HeldLightAnchor _heldLightAnchorNow;

	/// <summary>
	/// After <see cref="TickOwnModel"/>: the torch or lantern in the right fist of the body that is drawn (the player
	/// model's grip; ferals and the owner in first person keep the engine body's hand). Its stick, cage and flame are
	/// left drawn by the player model's sweep (<see cref="IsHeldLightObject"/>).
	/// </summary>
	void PlaceHeldLightProp()
	{
		if ( !_heldLightPlaceReady )
			return;

		_heldLightPlaceReady = false;
		if ( _heldLightProp is null || !_heldLightProp.IsValid() )
			return;

		var handTx = TryGetOwnRightGrip( out var drawn ) ? drawn : _heldLightEngineHand;
		MatchOwnViewRenderType( _heldLightProp, ModelRenderer.ShadowRenderType.Off );
		var anchor = _heldLightAnchorNow;
		var unitsPerMeter = ResolvePawnUnitsPerMeter();

		if ( anchor == HeldLightAnchor.LanternHang )
		{
			// Body hangs straight down from the hand; the lamp sits inside it.
			var size = new Vector3(
				MathF.Max( 0.02f, LanternSizeMeters.x ),
				MathF.Max( 0.02f, LanternSizeMeters.y ),
				MathF.Max( 0.02f, LanternSizeMeters.z ) ) * unitsPerMeter;
			var center = handTx.Position + Vector3.Down * (LanternHangMeters * unitsPerMeter + size.z * 0.5f);

			// the cage pieces and the flame are children in the box's own -h..h space, so this one scale sizes them all
			_heldLightProp.WorldRotation = Rotation.Identity;
			_heldLightProp.WorldPosition = center;
			_heldLightProp.LocalScale = size / (_heldLightMeshHalfExtent * 2f);

			if ( _heldLight is { IsValid: true } )
				_heldLight.GameObject.WorldPosition = center;

			return;
		}

		// Torch: vertical stick, hand at TorchGripAlongLength from the bottom, flame + light on the tip.
		var length = MathF.Max( 0.1f, TorchLengthMeters ) * unitsPerMeter;
		var thickness = MathF.Max( 0.01f, TorchThicknessMeters ) * unitsPerMeter;
		var bottom = handTx.Position + Vector3.Down * (length * Math.Clamp( TorchGripAlongLength, 0f, 1f ));
		var tip = bottom + Vector3.Up * length;
		var stickCenter = (bottom + tip) * 0.5f;

		_heldLightProp.WorldRotation = Rotation.Identity;
		_heldLightProp.WorldPosition = stickCenter;
		_heldLightProp.LocalScale = new Vector3( thickness, thickness, length ) / (_heldLightMeshHalfExtent * 2f);

		// the flame object is a child on the stick's top face, so it rides the tip on its own
		var flame = MathF.Max( 0.02f, TorchFlameSizeMeters ) * unitsPerMeter;
		if ( _heldLight is { IsValid: true } )
			_heldLight.GameObject.WorldPosition = tip + Vector3.Up * (flame * 0.5f);

		ApplyHeldLightDoused( tip + Vector3.Up * (flame * 0.5f) );
	}

	/// <summary>The stick, the lantern's cage pieces and the flame: the player model's sweep leaves them drawn.</summary>
	bool IsHeldLightObject( GameObject go )
	{
		if ( _heldLightProp is null || !_heldLightProp.IsValid() )
			return false;
		for ( var at = go; at.IsValid(); at = at.Parent )
		{
			if ( at == _heldLightProp )
				return true;
		}

		return false;
	}

	/// <summary>
	/// A wet pawn (<see cref="PlayerVitals.WetStatusId"/>, synced from the host) or a flame under the water
	/// surface puts the torch out: the light and the flames go out, the stick stays in the hand. Lanterns
	/// are glass-shielded and keep burning (only the open flame anchor is checked).
	/// </summary>
	void ApplyHeldLightDoused( Vector3 flameWorld )
	{
		if ( Time.NowDouble >= _nextHeldLightDouseProbeAt )
		{
			_nextHeldLightDouseProbeAt = Time.NowDouble + HeldLightDouseProbeInterval;
			var wet = Components.Get<PlayerVitals>() is { IsValid: true } vitals && vitals.HasStatusEffect( PlayerVitals.WetStatusId );
			_heldLightDoused = wet || WaterProbe.IsPointUnderWater( Scene, flameWorld );
		}

		var lit = !_heldLightDoused;
		if ( _heldLight is { IsValid: true } && _heldLight.GameObject.Enabled != lit )
			_heldLight.GameObject.Enabled = lit;
		if ( _heldLightFlame is { IsValid: true } && _heldLightFlame.Enabled != lit )
			_heldLightFlame.Enabled = lit;
	}

	/// <summary>Pawn distances: Citizen BodyHeight 72 ≈ 1.8 m (commandment #5).</summary>
	float ResolvePawnUnitsPerMeter()
	{
		var controller = Components.Get<PlayerController>();
		var bodyHeight = controller is { IsValid: true } ? controller.BodyHeight : 72f;
		return MathF.Max( 1f, bodyHeight ) / 1.8f;
	}

	void EnsureHeldLightProp( HeldLightData data, HeldLightAnchor anchor )
	{
		if ( _heldLightProp is { IsValid: true } && _heldLightBuiltAnchor == anchor )
		{
			if ( _heldLight is { IsValid: true } )
			{
				_heldLight.LightColor = data.ResolveLightColor();
				_heldLight.Radius = TerrainWorldUnits.MetersToEngine( MathF.Max( 0.5f, data.RadiusMeters ) );
			}

			return;
		}

		DestroyHeldLightProp();
		_heldLightBuiltAnchor = anchor;

		// Local presentation only — a plain child of a networked pawn replicates (see the demo stick).
		_heldLightProp = new GameObject( true, HeldLightObjectName );
		_heldLightProp.NetworkMode = NetworkMode.Never;
		_heldLightProp.Parent = GameObject;
		_heldLightProp.Tags.Add( "ignore" );

		var model = Model.Load( DemoStickModelPath );
		_heldLightMeshHalfExtent = ResolveMeshHalfExtentAlongX( model );

		var h = _heldLightMeshHalfExtent;
		var lantern = anchor == HeldLightAnchor.LanternHang;

		if ( lantern )
		{
			// An open cage so the flame shows: base and cap plates, a vent knob, four corner posts (the prop object is the
			// box -h..h).
			AddHeldLightPiece( model, new Vector3( 0f, 0f, -0.88f * h ), new Vector3( 1f, 1f, 0.24f ) );
			AddHeldLightPiece( model, new Vector3( 0f, 0f, 0.86f * h ), new Vector3( 1.06f, 1.06f, 0.28f ) );
			AddHeldLightPiece( model, new Vector3( 0f, 0f, 1.06f * h ), new Vector3( 0.4f, 0.4f, 0.16f ) );
			for ( var k = 0; k < 4; k++ )
			{
				var x = (k & 1) == 0 ? -0.88f : 0.88f;
				var y = (k & 2) == 0 ? -0.88f : 0.88f;
				AddHeldLightPiece( model, new Vector3( x * h, y * h, 0f ), new Vector3( 0.12f, 0.12f, 1f ) );
			}
		}
		else
		{
			_heldLightRenderer = _heldLightProp.Components.Create<ModelRenderer>();
			_heldLightRenderer.Model = model;
			_heldLightRenderer.Tint = TorchWoodTint;
			_heldLightRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		// The fire: a child on the torch's top face / on the lantern's base plate. FireFlames sizes are metres, so the
		// prop's scale does not stretch it.
		_heldLightFlame = new GameObject( true, HeldLightFlameObjectName );
		_heldLightFlame.NetworkMode = NetworkMode.Never;
		_heldLightFlame.Parent = _heldLightProp;
		_heldLightFlame.Tags.Add( "ignore" );
		_heldLightFlame.LocalPosition = lantern ? new Vector3( 0f, 0f, -0.72f * h ) : new Vector3( 0f, 0f, h );
		// created disabled: FireFlames builds its layers in OnEnabled, so the sizes go in first
		var flames = _heldLightFlame.Components.Create<FireFlames>( false );
		if ( lantern )
		{
			// a wick flame behind the glass: small, steady, no embers, swings with the lantern
			flames.HeightMeters = 0.15f;
			flames.BaseWidthMeters = 0.02f;
			flames.CoreCount = 1;
			flames.FlameCount = 1;
			flames.LickCount = 1;
			flames.EmberCount = 0;
			flames.GlowStrength = 0.3f;
			flames.Brightness = 1.8f;
			flames.FlameSeconds = 0.5f;
			flames.WindLeanMeters = 0f;
			flames.Follow01 = 1f;
		}
		else
		{
			var size = MathF.Max( 0.02f, TorchFlameSizeMeters );
			flames.HeightMeters = size * 3.4f;
			flames.BaseWidthMeters = size * 0.8f;
			flames.CoreCount = 1;
			flames.FlameCount = 4;
			flames.LickCount = 3;
			flames.EmberCount = 3;
			flames.EmberRiseMeters = size * 6f;
			flames.FlameSeconds = 0.5f;
			flames.WindLeanMeters = size * 0.5f;
			// a swung torch leaves its flame behind a little
			flames.Follow01 = 0.8f;
		}

		flames.Enabled = true;

		var lamp = new GameObject( true, HeldLightLampObjectName );
		lamp.NetworkMode = NetworkMode.Never;
		lamp.Parent = _heldLightProp;
		_heldLight = lamp.Components.Create<PointLight>();
		_heldLight.LightColor = data.ResolveLightColor();
		_heldLight.Radius = TerrainWorldUnits.MetersToEngine( MathF.Max( 0.5f, data.RadiusMeters ) );

		// Open flame wanders; a lantern's glass steadies it.
		var flicker = lamp.Components.Create<FireLightFlicker>();
		flicker.Flicker01 = anchor == HeldLightAnchor.LanternHang ? 0.1f : 0.35f;
		flicker.SpeedHz = anchor == HeldLightAnchor.LanternHang ? 5f : 9f;
		flicker.RadiusSwing01 = anchor == HeldLightAnchor.LanternHang ? 0.03f : 0.08f;
		flicker.Seed = GameObject.Id.GetHashCode() & 0xFFFF;

		DestroyStrayHeldLightProps();
	}

	/// <summary>One lantern cage piece: a box child of the prop at a position / scale in the prop's -h..h box space.</summary>
	void AddHeldLightPiece( Model model, Vector3 localPosition, Vector3 localScale )
	{
		var piece = new GameObject( true, "held_light_cage" );
		piece.NetworkMode = NetworkMode.Never;
		piece.Parent = _heldLightProp;
		piece.Tags.Add( "ignore" );
		piece.LocalPosition = localPosition;
		piece.LocalScale = localScale;
		var r = piece.Components.Create<ModelRenderer>();
		r.Model = model;
		r.Tint = LanternTint;
		r.RenderType = ModelRenderer.ShadowRenderType.Off;
	}

	void DestroyStrayHeldLightProps()
	{
		foreach ( var child in GameObject.Children )
		{
			if ( child is null || !child.IsValid() || child == _heldLightProp )
				continue;

			if ( string.Equals( child.Name, HeldLightObjectName, StringComparison.OrdinalIgnoreCase ) )
				child.Destroy();
		}
	}

	void DestroyHeldLightProp()
	{
		if ( _heldLightProp is not null && _heldLightProp.IsValid() )
			_heldLightProp.Destroy();

		_heldLightDoused = false;
		_nextHeldLightDouseProbeAt = 0d;
		_heldLightProp = null;
		_heldLightRenderer = null;
		_heldLightFlame = null;
		_heldLight = null;
	}
}
