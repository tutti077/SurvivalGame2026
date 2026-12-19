using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Worn pieces that are a plain model on the head rather than citizen clothing (the headdress: equipment profile
/// <c>wornModel</c>), with whatever the player attached to them (<see cref="ItemAttachmentCatalog"/>: its feathers).
/// Presentation only, built on every peer from <see cref="PlayerEquipment.NetworkedWornModels"/>; rebuilt only when
/// that string changes, placed on the head bone every frame. The objects are children of the Body object, so first
/// person hides them with the rest of the body.
/// </summary>
public sealed partial class PlayerAnimation
{
	struct WornModel
	{
		public GameObject Object;
		public float HeightUnits;
		public float YawDegrees;
	}

	string _appliedWornModelsKey = string.Empty;
	SkinnedModelRenderer _appliedWornModelsBody;
	readonly List<WornModel> _wornModels = new();

	void TickWornModels()
	{
		if ( _clothingEquipment is null || !_clothingEquipment.IsValid() )
			return;

		// The player's own model hides every renderer of the engine body (HideEngineBody), these included, so a cowl,
		// bandana or headdress worn on the engine head never showed on a player (playtest 2026-12-19: "Cant equip the
		// bandana, or cowl"). While the own model draws, they sit on its head bone as its children, which that sweep keeps.
		var onOwnModel = _ownModel is not null && _ownModel.IsValid() && _ownModelObject.IsValid();
		var body = onOwnModel ? _ownModel : ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		var key = _clothingEquipment.NetworkedWornModels ?? string.Empty;
		if ( !string.Equals( key, _appliedWornModelsKey, StringComparison.Ordinal ) || _appliedWornModelsBody != body )
		{
			_appliedWornModelsKey = key;
			_appliedWornModelsBody = body;
			RebuildWornModels( body, key );
		}

		// first person: like the own model, they only cast a shadow
		if ( onOwnModel )
		{
			for ( var i = 0; i < _wornModels.Count; i++ )
			{
				if ( _wornModels[i].Object.IsValid() && _wornModels[i].Object.Components.Get<ModelRenderer>() is { } r && r.RenderType != _ownModel.RenderType )
					r.RenderType = _ownModel.RenderType;
			}
		}

		if ( _wornModels.Count == 0 || !TryGetFirstBoneTransform( body, HeadBoneCandidates, out var head ) )
			return;

		var facing = body.WorldRotation;
		for ( var i = 0; i < _wornModels.Count; i++ )
		{
			var worn = _wornModels[i];
			if ( !worn.Object.IsValid() )
				continue;
			worn.Object.WorldPosition = head.Position + Vector3.Up * worn.HeightUnits;
			worn.Object.WorldRotation = facing * Rotation.FromYaw( worn.YawDegrees );
		}
	}

	void RebuildWornModels( SkinnedModelRenderer body, string key )
	{
		for ( var i = 0; i < _wornModels.Count; i++ )
		{
			if ( _wornModels[i].Object.IsValid() )
				_wornModels[i].Object.Destroy();
		}

		_wornModels.Clear();
		if ( key.Length == 0 )
			return;

		var unitsPerMeter = ResolvePawnUnitsPerMeter();
		foreach ( var itemId in key.Split( '|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) )
		{
			if ( !EquipmentCatalog.TryGet( itemId, out var profile ) || string.IsNullOrWhiteSpace( profile.WornModel ) )
				continue;
			if ( Model.Load( profile.WornModel.Trim() ) is not { IsError: false } model )
				continue;

			// Local presentation only, like the worn clothing: a plain child of a networked pawn would replicate.
			var go = new GameObject( true, "worn_" + ItemVariants.BaseId( itemId ) );
			go.Parent = body.GameObject;
			go.NetworkMode = NetworkMode.Never;
			go.Flags |= GameObjectFlags.NotSaved;
			go.Components.Create<ModelRenderer>().Model = model;
			ItemAttachmentCatalog.SpawnAttachmentRenderers( go, itemId, localOnly: true );

			_wornModels.Add( new WornModel
			{
				Object = go,
				HeightUnits = profile.WornHeightMeters * unitsPerMeter,
				YawDegrees = profile.WornYawDegrees,
			} );
		}
	}
}
