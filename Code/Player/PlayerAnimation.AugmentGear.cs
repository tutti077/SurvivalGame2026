using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// External augments drawn on the body (Mark 2026-12-23: "All the augments in the first 3 biomes will be mechanical
/// external upgrades, so like the reduced fall damage one would have a kinda brace on the heel" - the sheet's External
/// type "Renders over clothing or armor"). For every id in <see cref="PlayerAugments.WornAugmentGear"/> (host-synced, so
/// every peer sees it) the augment's <see cref="AugmentDefinition.GearModel"/> is put on BOTH sides of the drawn body at its
/// <see cref="AugmentDefinition.GearMount"/>.
/// <para>
/// Presentation only, local objects (never networked). Placement reads joint POSITIONS, not bone axes, so the same code
/// fits the project's player model (thigh / shin / foot / toe, upperarm / forearm) and the engine human (leg_upper /
/// leg_lower / ankle / ball, arm_upper / arm_lower): each part's frame has its origin at a joint, +z up the limb (distal
/// joint to proximal), +x to the front of the limb (square to the body's left-right hinge axis) and +y to the body's left.
/// The models are built in that frame, in metres (<c>Tools/item_models/augment_gear_models.py</c>), sized a little wider
/// than a clothed limb so they sit over clothing and armour. They are children of the drawn body, so the player model's
/// hide sweep keeps them and first person turns them to shadow-only with the body.
/// </para>
/// </summary>
public sealed partial class PlayerAnimation
{
	// Joint candidates: the project's player model first, then the engine human.
	static readonly string[] GearHipL = { "thigh_l", "leg_upper_L" };
	static readonly string[] GearHipR = { "thigh_r", "leg_upper_R" };
	static readonly string[] GearKneeL = { "shin_l", "leg_lower_L" };
	static readonly string[] GearKneeR = { "shin_r", "leg_lower_R" };
	static readonly string[] GearAnkleL = { "foot_l", "ankle_L" };
	static readonly string[] GearAnkleR = { "foot_r", "ankle_R" };
	static readonly string[] GearToeL = { "toe_l", "ball_L" };
	static readonly string[] GearToeR = { "toe_r", "ball_R" };
	static readonly string[] GearShoulderL = { "upperarm_l", "arm_upper_L" };
	static readonly string[] GearShoulderR = { "upperarm_r", "arm_upper_R" };
	static readonly string[] GearElbowL = { "forearm_l", "arm_lower_L" };
	static readonly string[] GearElbowR = { "forearm_r", "arm_lower_R" };

	/// <summary>The gear models are authored at this many engine units per metre (vmdl import_scale).</summary>
	const float GearModelUnitsPerMeter = 40f;

	struct AugmentGearPiece
	{
		public GameObject Object;
		public AugmentGearMount Mount;
		public bool Left;
	}

	string _appliedGearKey = string.Empty;
	SkinnedModelRenderer _appliedGearBody;
	readonly List<AugmentGearPiece> _gearPieces = new();
	PlayerAugments _gearAugments;

	/// <summary>OnPreRender, after the body is posed and drawn (with the wrist blades): rebuild on change, then place every part.</summary>
	void PlaceAugmentGear()
	{
		_gearAugments ??= Components.Get<PlayerAugments>();
		var key = _gearAugments?.WornAugmentGear ?? string.Empty;

		var onOwnModel = _ownModel is not null && _ownModel.IsValid() && _ownModelObject.IsValid();
		var body = onOwnModel ? _ownModel : ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		if ( !string.Equals( key, _appliedGearKey, StringComparison.Ordinal ) || _appliedGearBody != body )
		{
			_appliedGearKey = key;
			_appliedGearBody = body;
			RebuildAugmentGear( body, key );
		}

		if ( _gearPieces.Count == 0 )
			return;

		var bodyRot = body.WorldRotation;
		var scale = ResolvePawnUnitsPerMeter() / GearModelUnitsPerMeter;
		for ( var i = 0; i < _gearPieces.Count; i++ )
		{
			var piece = _gearPieces[i];
			if ( !piece.Object.IsValid() )
				continue;

			// first person: like the body they ride, they only cast a shadow
			if ( onOwnModel && piece.Object.Components.Get<ModelRenderer>() is { } r && r.RenderType != _ownModel.RenderType )
				r.RenderType = _ownModel.RenderType;

			if ( !TryGearFrame( body, piece.Mount, piece.Left, bodyRot, out var origin, out var rotation ) )
			{
				piece.Object.Enabled = false;
				continue;
			}

			piece.Object.Enabled = true;
			piece.Object.WorldPosition = origin;
			piece.Object.WorldRotation = rotation;
			piece.Object.WorldScale = Vector3.One * scale;
		}
	}

	void RebuildAugmentGear( SkinnedModelRenderer body, string key )
	{
		DestroyAugmentGear();
		if ( key.Length == 0 )
			return;

		foreach ( var id in key.Split( '|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) )
		{
			if ( !AugmentCatalog.TryGet( id, out var def ) || !def.HasGear )
				continue;

			var mount = def.ResolvedGearMount;
			for ( var side = 0; side < 2; side++ )
			{
				var left = side == 0;
				var path = def.GearModel.Trim();
				if ( def.GearSided && !left )
					path = path.Replace( "_l.vmdl", "_r.vmdl", StringComparison.OrdinalIgnoreCase );
				if ( Model.Load( path ) is not { IsError: false } model )
					continue;

				// Local presentation only, like the worn models: a plain child of a networked pawn would replicate.
				var go = new GameObject( true, $"augment_gear_{ItemVariants.BaseId( def.Id )}_{(left ? "l" : "r")}" );
				go.Parent = body.GameObject;
				go.NetworkMode = NetworkMode.Never;
				go.Flags |= GameObjectFlags.NotSaved;
				go.Tags.Add( "ignore" );
				var renderer = go.Components.Create<ModelRenderer>();
				renderer.Model = model;
				_gearPieces.Add( new AugmentGearPiece { Object = go, Mount = mount, Left = left } );
			}
		}
	}

	void DestroyAugmentGear()
	{
		for ( var i = 0; i < _gearPieces.Count; i++ )
		{
			if ( _gearPieces[i].Object.IsValid() )
				_gearPieces[i].Object.Destroy();
		}

		_gearPieces.Clear();
	}

	/// <summary>The part's frame on one side of <paramref name="body"/> (see the class summary). False when a joint is missing.</summary>
	static bool TryGearFrame( SkinnedModelRenderer body, AugmentGearMount mount, bool left, Rotation bodyRot, out Vector3 origin, out Rotation rotation )
	{
		origin = default;
		rotation = Rotation.Identity;

		string[] fromBones, toBones;
		switch ( mount )
		{
			case AugmentGearMount.Heel:
			case AugmentGearMount.Ankle:
			case AugmentGearMount.Calf:
				fromBones = left ? GearAnkleL : GearAnkleR;
				toBones = left ? GearKneeL : GearKneeR;
				break;
			case AugmentGearMount.Quad:
				fromBones = left ? GearKneeL : GearKneeR;
				toBones = left ? GearHipL : GearHipR;
				break;
			case AugmentGearMount.Shoulder:
				// Origin at the shoulder joint, still up the upper arm (elbow → shoulder).
				fromBones = left ? GearShoulderL : GearShoulderR;
				toBones = left ? GearElbowL : GearElbowR;
				break;
			case AugmentGearMount.UpperArm:
				fromBones = left ? GearElbowL : GearElbowR;
				toBones = left ? GearShoulderL : GearShoulderR;
				break;
			default:
				return false;
		}

		if ( !TryGetFirstBoneTransform( body, fromBones, out var from ) || !TryGetFirstBoneTransform( body, toBones, out var to ) )
			return false;

		var up = mount == AugmentGearMount.Shoulder ? from.Position - to.Position : to.Position - from.Position;
		if ( up.LengthSquared < 1e-4f )
			return false;
		up = up.Normal;

		// Front of the limb: square to the body's left-right hinge axis (knees, ankles and a hanging arm all bend about it).
		var hinge = bodyRot.Left;
		var forward = Vector3.Cross( hinge, up );
		if ( forward.LengthSquared < 0.09f )
		{
			// The limb lies along the hinge axis (an arm held out sideways): fall back to the body's own front.
			var f = bodyRot.Forward;
			forward = f - up * Vector3.Dot( f, up );
		}
		if ( forward.LengthSquared < 1e-4f )
			return false;

		// The foot points the heel / ankle parts the way the foot does, where it can.
		if ( (mount is AugmentGearMount.Heel or AugmentGearMount.Ankle)
		     && TryGetFirstBoneTransform( body, left ? GearToeL : GearToeR, out var toe ) )
		{
			var along = toe.Position - from.Position;
			along -= up * Vector3.Dot( along, up );
			if ( along.LengthSquared > 1e-2f )
				forward = along;
		}

		origin = from.Position;
		rotation = Rotation.LookAt( forward.Normal, up );
		return true;
	}
}
