using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Little standing citizen in the middle of the augment station: its own render scene with a
/// camera, a sun and a dressed body (same pattern as the engine menu's avatar card). Presentation
/// only — nothing here touches the pawn.
/// <para>With <see cref="SetLook"/> (the main menu's characters, Settings → Character) it shows the player model the pawn
/// is drawn with instead - body, skin tone, hair and hair colour (<see cref="CharacterLook"/>) - and the engine human and
/// its suit stand aside.</para>
/// </summary>
public sealed class AugmentPlayerPreviewPanel : ScenePanel
{
	const string HumanModelPath = "models/player/human_male_sword.vmdl";

	const float DefaultYaw = -12f;

	SkinnedModelRenderer _body;
	/// <summary>The stasis suit the pawn wears, on the preview body too.</summary>
	SkinnedModelRenderer _suit;
	GameObject _bodyObject;
	float _yaw = DefaultYaw;
	string _appliedClothingKey;
	(string MaterialGroup, int Head)? _skin;
	bool _built;

	CharacterAppearance? _look;
	GameObject _lookObject;
	SkinnedModelRenderer _lookBody;
	SkinnedModelRenderer _lookHair;
	string _lookBodyPath;
	string _lookHairStyle;
	/// <summary>Look mode: the worn pieces' player-model paths (<see cref="PlayerEquipment.NetworkedWornBodyModels"/>).</summary>
	string _wornBodyModels = string.Empty;
	string _lookWornKey;
	List<SkinnedModelRenderer> _lookWorn;

	public AugmentPlayerPreviewPanel()
	{
		Style.Set( "pointer-events", "none" );
	}

	public override bool WantsMouseInput() => false;

	protected override void OnAfterTreeRender( bool firstTime )
	{
		base.OnAfterTreeRender( firstTime );
		if ( _built )
			return;

		_built = true;
		BuildScene();
	}

	void BuildScene()
	{
		var scene = RenderScene;
		if ( scene is null )
			return;

		using ( scene.Push() )
		{
			var cameraObject = new GameObject( true, "Camera" );
			var camera = cameraObject.AddComponent<CameraComponent>();
			camera.BackgroundColor = Color.Transparent;
			// Portrait frame: a narrow field and a close camera fill the box with the body.
			camera.FieldOfView = 26;
			camera.ZNear = 1;
			camera.ZFar = 512;
			cameraObject.WorldPosition = new Vector3( 105, 0, 37 );
			cameraObject.WorldRotation = Rotation.FromYaw( 180 );

			var sunObject = new GameObject( true, "Sun" );
			sunObject.WorldRotation = Rotation.From( 50, 150, 0 );
			var sun = sunObject.AddComponent<DirectionalLight>();
			sun.LightColor = new Color( 1.0f, 0.96f, 0.9f ) * 1.6f;
			sun.SkyColor = new Color( 0.35f, 0.38f, 0.45f );
			scene.SceneWorld.AmbientLightColor = sun.SkyColor;   // SkyColor alone no longer lights anything (Borealis)

			var bodyObject = new GameObject( true, "Body" );
			bodyObject.WorldRotation = Rotation.FromYaw( _yaw );
			_bodyObject = bodyObject;
			_body = bodyObject.AddComponent<SkinnedModelRenderer>();
			_body.Model = Model.Load( HumanModelPath );
			_suit = PlayerAnimation.CreateStasisSuitFor( _body );
			PlayerAnimation.EndStasisSuitDress( _body, _suit );
		}

		if ( !string.IsNullOrWhiteSpace( _appliedClothingKey ) )
			Dress( _appliedClothingKey );
		else
			ApplySkin();
		if ( _look is not null )
			ApplyLook();
	}

	/// <summary>Show the player model with this look (live: every change re-applies only what changed).</summary>
	public void SetLook( CharacterAppearance look )
	{
		look = look.Validated();
		if ( _look == look )
			return;
		_look = look;
		if ( _built )
			ApplyLook();
	}

	void ApplyLook()
	{
		var scene = RenderScene;
		if ( scene is null || _look is not { } look )
			return;

		using ( scene.Push() )
		{
			// the engine human, its suit and clothing stand aside
			if ( _bodyObject is not null && _bodyObject.IsValid() )
				_bodyObject.Enabled = false;

			var path = CharacterLook.BodyModelPath( look.Body );
			if ( _lookBody is null || !_lookBody.IsValid() || !string.Equals( path, _lookBodyPath, StringComparison.Ordinal ) )
			{
				if ( _lookObject is not null && _lookObject.IsValid() )
					_lookObject.Destroy();
				_lookObject = new GameObject( true, "LookBody" );
				_lookObject.WorldRotation = Rotation.FromYaw( _yaw );
				_lookBody = _lookObject.AddComponent<SkinnedModelRenderer>();
				_lookBody.Model = Model.Load( path );
				_lookBodyPath = path;
				_lookHair = null;
				_lookHairStyle = null;
				_lookWorn = null;
				_lookWornKey = null;
			}

			CharacterLook.ApplySkin( _lookBody, path, look.SkinTone );

			// a cap or helmet hides the hair, as on the pawn (PlayerAnimation.OwnModel.cs ApplyOwnLook)
			var style = CharacterLook.HidesHair( _wornBodyModels ) ? CharacterLook.Bald : look.HairStyle;
			if ( _lookHair is not null && _lookHair.IsValid() && string.Equals( _lookHairStyle, style, StringComparison.Ordinal ) )
				CharacterLook.SetHairColor( _lookHair, look.HairColor );
			else
			{
				if ( _lookHair is not null && _lookHair.IsValid() )
					_lookHair.GameObject.Destroy();
				_lookHairStyle = style;
				_lookHair = CharacterLook.CreateHair( _lookBody, style, look.HairColor );
			}

			// the worn pieces as the pawn's player model wears them (PlayerAnimation.OwnModel.cs DressOwnModel)
			if ( !string.Equals( _lookWornKey, _wornBodyModels, StringComparison.Ordinal ) )
			{
				if ( _lookWorn is not null )
				{
					foreach ( var worn in _lookWorn )
					{
						if ( worn.IsValid() )
							worn.GameObject.Destroy();
					}
				}

				_lookWornKey = _wornBodyModels;
				_lookWorn = _wornBodyModels.Length == 0 ? null : PlayerModelDemo.Dress( _lookBody, CharacterLook.WornModelsFor( _wornBodyModels, _lookBodyPath ) );
			}
		}
	}

	/// <summary>
	/// Look mode: dress the player model in the pawn's worn pieces (<see cref="PlayerEquipment.NetworkedWornBodyModels"/> key).
	/// Re-dresses only on change; without a look (the engine human) it is kept for when one is set.
	/// </summary>
	public void SetWornBodyModels( string key )
	{
		key ??= string.Empty;
		if ( string.Equals( key, _wornBodyModels, StringComparison.Ordinal ) )
			return;

		_wornBodyModels = key;
		if ( _built && _look is not null )
			ApplyLook();
	}

	/// <summary>Spin the body about its feet (click-drag on the frame). Degrees, positive = clockwise from above.</summary>
	public void RotateBy( float degrees )
	{
		if ( MathF.Abs( degrees ) < 1e-4f )
			return;

		_yaw = (_yaw + degrees) % 360f;
		if ( _bodyObject is not null && _bodyObject.IsValid() )
			_bodyObject.WorldRotation = Rotation.FromYaw( _yaw );
		if ( _lookObject is not null && _lookObject.IsValid() )
			_lookObject.WorldRotation = Rotation.FromYaw( _yaw );
	}

	/// <summary>Mirror the pawn's skin (<see cref="PlayerAnimation.BodySkin"/>); null (pawn not dressed yet) leaves the body as it is.</summary>
	public void SetSkin( (string MaterialGroup, int Head)? skin )
	{
		if ( skin == _skin )
			return;

		_skin = skin;
		// A head already set is never replaced by ApplyBodySkin (a worn piece may have hidden it): re-dress, which resets it.
		if ( _body is not null && _body.IsValid() )
			Dress( _appliedClothingKey ?? string.Empty );
	}

	/// <summary>Colour the preview's stasis suit (<see cref="PlayerAnimation.SuitTint"/>).</summary>
	public void SetSuitTint( Color tint )
	{
		_suitTint = tint;
		PlayerAnimation.SetSuitTint( _suit, tint );
	}

	Color _suitTint = Color.White;

	void ApplySkin()
	{
		PlayerAnimation.SetSuitTint( _suit, _suitTint );
		if ( _skin is not { } skin || _body is null || !_body.IsValid() )
			return;
		PlayerAnimation.ApplyBodySkin( _body, skin.MaterialGroup, skin.Head, _suit );
	}

	/// <summary>Mirror the pawn's worn outfit (<see cref="PlayerEquipment.NetworkedWornClothing"/> key). Re-dresses only on change.</summary>
	public void SetClothing( string key )
	{
		key ??= string.Empty;
		if ( string.Equals( key, _appliedClothingKey, StringComparison.Ordinal ) )
			return;

		_appliedClothingKey = key;
		if ( _body is not null && _body.IsValid() )
			Dress( key );
	}

	void Dress( string key )
	{
		var scene = RenderScene;
		if ( scene is null || _body is null || !_body.IsValid() )
			return;

		var container = new ClothingContainer();
		foreach ( var path in key.Split( '|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) )
		{
			if ( ResourceLibrary.TryGet<Clothing>( path, out var clothing ) && clothing is not null )
				container.Add( clothing );
		}

		using ( scene.Push() )
		{
			PlayerAnimation.BeginStasisSuitDress( _body, _suit );
			container.Apply( _body );
		}
		ApplySkin();
		PlayerAnimation.EndStasisSuitDress( _body, _suit );
	}
}
