using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Wrist Blade augment, what you see (Mark 2026-12-02: "dagger/blades come out of the tops of their arms, like from their
/// forearms"): while the main hand holds the <c>wrist_blade</c> profile (<c>PlayerCombat.WristBlade.cs</c>) a blade grows
/// out of the top of each forearm, past the fist, over <see cref="WristBladeDeploySeconds"/>, and shrinks back in over
/// <see cref="WristBladeRetractSeconds"/> when the hand goes back to the hotbar. Render-only and local to every peer: the
/// owner and host read their own equipment, other peers the host-synced main hand. The jab itself is the sword stab clip,
/// the damage the host's phased sweep - the blades never touch anything.
/// Model conventions (Blender/scripts/create_wrist_blade.py): +X along the blade, +Z out of the top of the forearm, origin
/// at the root where it leaves the arm.
/// </summary>
public sealed partial class PlayerAnimation
{
	const string WristBladeModelPath = "models/player/wrist_blade/wrist_blade_v1.vmdl";

	static readonly string[] RightForearmBoneCandidates =
	{
		"arm_lower_R",
		"arm_lower_r",
		"RightForeArm",
	};

	/// <summary>Where along the forearm the blade's root sits: 0 = at the wrist, 1 = at the elbow.</summary>
	[Property, Group( "Wrist Blade" ), Title( "Root along forearm (0 wrist - 1 elbow)" ), Range( 0f, 1f ), Step( 0.05f )]
	public float WristBladeAlongForearm { get; set; } = 0.35f;

	/// <summary>How far above the forearm's centre line the root sits (m): the top of the arm.</summary>
	[Property, Group( "Wrist Blade" ), Title( "Root above forearm centre (m)" ), Range( 0f, 0.15f ), Step( 0.005f )]
	public float WristBladeTopMeters { get; set; } = 0.045f;

	[Property, Group( "Wrist Blade" ), Title( "Deploy (s)" ), Range( 0.02f, 1f ), Step( 0.01f )]
	public float WristBladeDeploySeconds { get; set; } = 0.12f;

	[Property, Group( "Wrist Blade" ), Title( "Retract (s)" ), Range( 0.02f, 1f ), Step( 0.01f )]
	public float WristBladeRetractSeconds { get; set; } = 0.15f;

	[Property, Group( "Wrist Blade" ), Title( "Blade scale" ), Range( 0.5f, 2f ), Step( 0.05f )]
	public float WristBladeScale { get; set; } = 1.1f;

	GameObject _wristBladeRight;
	GameObject _wristBladeLeft;
	float _wristBladeOut01;

	/// <summary>The main hand this peer sees is the forearm blades.</summary>
	bool IsWristBladeHand() =>
		string.Equals( ResolvePresentationMainHandId(), PlayerCombat.WristBladeResourceId, StringComparison.OrdinalIgnoreCase );

	/// <summary>OnPreRender, after every arm solve: grow / shrink the blades and put them on the forearms as posed this frame.</summary>
	void TickWristBlades()
	{
		var want = IsWristBladeHand();
		if ( !want && _wristBladeOut01 <= 0f && _wristBladeRight is null && _wristBladeLeft is null )
			return;

		var step = Time.Delta / (want ? Math.Max( 0.02f, WristBladeDeploySeconds ) : -Math.Max( 0.02f, WristBladeRetractSeconds ));
		_wristBladeOut01 = Math.Clamp( _wristBladeOut01 + step, 0f, 1f );
		var body = ResolveBody();
		if ( (!want && _wristBladeOut01 <= 0f) || body is null || !body.IsValid() )
		{
			DestroyWristBlades();
			return;
		}

		// First person: the arms renderer is what the owner sees; it carries the same bones, solved for the view.
		var arms = _firstPersonShown && _firstPersonArms is { IsValid: true } ? _firstPersonArms : body;
		var bodyRot = body.GameObject.WorldRotation;
		_wristBladeBodyRot = bodyRot;
		_wristBladeOnFirstPersonArms = arms == _firstPersonArms;
		EnsureWristBlade( ref _wristBladeRight, "wrist_blade_R", arms );
		EnsureWristBlade( ref _wristBladeLeft, "wrist_blade_L", arms );
		var renderType = _wristBladeOnFirstPersonArms ? ModelRenderer.ShadowRenderType.Off : ModelRenderer.ShadowRenderType.On;
		SetWristBladeRenderType( _wristBladeRight, renderType );
		SetWristBladeRenderType( _wristBladeLeft, renderType );
		PlaceWristBlade( _wristBladeRight, arms, DemoStickRightBoneCandidates, RightForearmBoneCandidates, bodyRot.Right, bodyRot );
		PlaceWristBlade( _wristBladeLeft, arms, DemoStickLeftBoneCandidates, LeftForearmBoneCandidates, bodyRot.Left, bodyRot );
	}

	Rotation _wristBladeBodyRot = Rotation.Identity;
	bool _wristBladeOnFirstPersonArms;

	static void SetWristBladeRenderType( GameObject blade, ModelRenderer.ShadowRenderType type )
	{
		if ( blade is null || !blade.IsValid() || blade.Components.Get<ModelRenderer>() is not { IsValid: true } renderer )
			return;
		if ( renderer.RenderType != type )
			renderer.RenderType = type;
	}

	/// <summary>
	/// A player is drawn with the project's own body (<see cref="TickOwnModel"/>) and the engine human under it is hidden:
	/// the blades placed on its forearms floated off the drawn arms and were swept hidden with it. OnPreRender after
	/// <see cref="TickOwnModel"/>: the same placement on the drawn wrists and elbows. The owner in first person keeps them on
	/// the view arms (nothing here); a feral keeps the engine body.
	/// </summary>
	void PlaceWristBladesOnDrawnBody()
	{
		if ( _wristBladeOnFirstPersonArms || (_wristBladeRight is null && _wristBladeLeft is null) )
			return;

		var bodyRot = _wristBladeBodyRot;
		if ( TryGetOwnRightForearm( out var wristR, out var elbowR ) )
			PlaceWristBladeAt( _wristBladeRight, wristR, elbowR, bodyRot.Right, bodyRot );
		if ( TryGetOwnLeftForearm( out var wristL, out var elbowL ) )
			PlaceWristBladeAt( _wristBladeLeft, wristL, elbowL, bodyRot.Left, bodyRot );
	}

	/// <summary>The two forearm blades: the player model's sweep leaves them drawn (<see cref="HideEngineBody"/>).</summary>
	bool IsWristBladeObject( GameObject go ) =>
		go.IsValid() && ((_wristBladeRight is not null && go == _wristBladeRight) || (_wristBladeLeft is not null && go == _wristBladeLeft));

	void EnsureWristBlade( ref GameObject blade, string name, SkinnedModelRenderer arms )
	{
		if ( blade is { IsValid: true } )
			return;

		blade = new GameObject( true, name );
		blade.Flags |= GameObjectFlags.NotSaved;
		blade.NetworkMode = NetworkMode.Never;
		blade.Parent = GameObject;
		blade.Tags.Add( "ignore" );
		var renderer = blade.Components.Create<ModelRenderer>();
		renderer.Model = Model.Load( WristBladeModelPath );
		renderer.RenderType = arms == _firstPersonArms ? ModelRenderer.ShadowRenderType.Off : ModelRenderer.ShadowRenderType.On;
	}

	/// <summary>
	/// Root on the top of the forearm between wrist and elbow, blade along elbow → wrist and on past the fist; "top" is up
	/// leaning to the arm's outer side, square to the forearm (the outer side alone when the forearm hangs straight down).
	/// </summary>
	void PlaceWristBlade( GameObject blade, SkinnedModelRenderer arms, string[] handBones, string[] forearmBones, Vector3 outward, Rotation bodyRot )
	{
		if ( blade is null || !blade.IsValid() )
			return;

		var u = ResolvePawnUnitsPerMeter();
		if ( !TryGetFirstBoneTransform( arms, handBones, out var handTx ) )
		{
			blade.Enabled = false;
			return;
		}

		var hand = handTx.Position;
		var elbow = TryGetFirstBoneTransform( arms, forearmBones, out var elbowTx ) ? elbowTx.Position : hand + bodyRot.Up * (0.26f * u);
		PlaceWristBladeAt( blade, hand, elbow, outward, bodyRot );
	}

	/// <summary>The placement itself, from a wrist and an elbow (world).</summary>
	void PlaceWristBladeAt( GameObject blade, Vector3 hand, Vector3 elbow, Vector3 outward, Rotation bodyRot )
	{
		if ( blade is null || !blade.IsValid() )
			return;

		var u = ResolvePawnUnitsPerMeter();
		var along = hand - elbow;
		along = along.LengthSquared < 1e-4f ? bodyRot.Forward : along.Normal;

		var top = bodyRot.Up + outward * 0.6f;
		top -= along * Vector3.Dot( top, along );
		if ( top.LengthSquared < 0.05f )
		{
			top = outward - along * Vector3.Dot( outward, along );
			if ( top.LengthSquared < 1e-4f )
				top = bodyRot.Forward;
		}

		top = top.Normal;
		var root = Vector3.Lerp( hand, elbow, Math.Clamp( WristBladeAlongForearm, 0f, 1f ) ) + top * (WristBladeTopMeters * u);
		var scale = Math.Clamp( WristBladeScale, 0.5f, 2f );
		// Ease out: the blade snaps most of the way out at once and settles.
		var t = _wristBladeOut01;
		var grow = 1f - (1f - t) * (1f - t);

		blade.Enabled = true;
		blade.WorldRotation = Rotation.LookAt( along, top );
		blade.WorldPosition = root;
		blade.LocalScale = new Vector3( Math.Max( 0.02f, grow ) * scale, scale, scale );
	}

	void DestroyWristBlades()
	{
		_wristBladeRight?.Destroy();
		_wristBladeLeft?.Destroy();
		_wristBladeRight = null;
		_wristBladeLeft = null;
		_wristBladeOut01 = 0f;
	}
}
