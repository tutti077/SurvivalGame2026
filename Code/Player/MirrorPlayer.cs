using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// The test scene's mirror player (Mark 2026-12-16: "spawn a player character that's locked to standing directly in front
/// of me, facing me, and does the exact same actions I do as I do them? I need to see animations from both sides").
/// The <c>MirrorPlayer</c> dev key toggles it, only in a scene with an <see cref="EnemySpawnButton"/> (testscene1), so no
/// scene file changes. It is a client-only copy of the local player's model (<see cref="PlayerAnimation.MirrorSourceBody"/>):
/// every frame each bone gets the pose the player's own body drew, the root stands
/// <see cref="DistanceMeters"/> ahead along the view's yaw, turned 180 degrees to face the player, and what the body wears
/// and holds is copied on (bone-merged pieces merge onto the mirror, rigid props keep their place relative to the root).
/// It is a copy, not a reflection: its right hand is on the player's left. Nothing networks, collides, saves or fights.
/// </summary>
public sealed class MirrorPlayerSystem : GameObjectSystem
{
	public const string Action = "MirrorPlayer";
	const float DistanceMeters = 2.5f;
	const float UnitsPerMeter = 40f;

	GameObject _root;
	SkinnedModelRenderer _body;
	string _bodyPath;
	string _lookKey;
	readonly Dictionary<ModelRenderer, ModelRenderer> _copies = new();
	bool? _isTestScene;
	RealTimeUntil _nextSceneCheck;
	PlayerAnimation _source;

	public MirrorPlayerSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 50000, Tick, "MirrorPlayer" );
	}

	bool IsTestScene()
	{
		if ( _isTestScene is null || _nextSceneCheck )
		{
			_nextSceneCheck = 2f;
			_isTestScene = Scene.GetAllComponents<EnemySpawnButton>().Any();
		}
		return _isTestScene == true;
	}

	void Tick()
	{
		if ( Scene is null || !Scene.IsValid() || Scene.IsEditor || Application.IsHeadless )
			return;
		if ( !IsTestScene() )
		{
			Remove();
			return;
		}

		if ( GameInput.Pressed( Action ) )
		{
			if ( _root.IsValid() )
			{
				Remove();
				return;
			}
			if ( !Spawn() )
				Log.Info( "[Mirror] no local player model to copy yet." );
			return;
		}

		_source = _root.IsValid() ? FindSource() : null;
	}

	/// <summary>Called by the local player's <see cref="PlayerAnimation"/> at the end of its OnPreRender, once every bone
	/// override of the frame (the swing's aim, the arm solves, the wingsuit twist) is on its body: the mirror copies the
	/// pose that is actually drawn (copied at FinishUpdate it showed the clip before those overrides, so it disagreed
	/// with the player's own body).</summary>
	internal void AfterDrawn( PlayerAnimation anim )
	{
		if ( _root.IsValid() && anim is not null && anim == _source )
			Follow( anim );
	}

	PlayerAnimation FindSource() =>
		PlayerCharacter.FindLocal( Scene )?.Components.Get<PlayerAnimation>();

	bool Spawn()
	{
		if ( FindSource()?.MirrorSourceBody is not { } source )
			return false;
		_root = Scene.CreateObject();
		_root.Name = "MirrorPlayer";
		_root.NetworkMode = NetworkMode.Never;
		_root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_bodyPath = null;
		_source = FindSource();
		Follow( _source );
		return _root.IsValid();
	}

	void Remove()
	{
		if ( _root.IsValid() )
			_root.Destroy();
		_root = null;
		_body = null;
		_source = null;
		_bodyPath = null;
		_lookKey = null;
		_copies.Clear();
	}

	void Follow( PlayerAnimation anim )
	{
		var source = anim?.MirrorSourceBody;
		if ( source is null || source.Model is null )
			return;     // the player is mid respawn or between models: the mirror holds its last pose

		if ( !_body.IsValid() || _bodyPath != anim.MirrorSourcePath )
			BuildBody( source, anim.MirrorSourcePath );

		// Stand ahead of the player along the view, facing back at them
		var sourceRoot = source.WorldTransform;
		var yaw = anim.Components.Get<PlayerController>() is { IsValid: true } controller
			? controller.EyeAngles.yaw
			: sourceRoot.Rotation.Yaw();
		_root.WorldPosition = sourceRoot.Position + Rotation.FromYaw( yaw ).Forward * (DistanceMeters * UnitsPerMeter);
		_root.WorldRotation = Rotation.FromAxis( Vector3.Up, 180f ) * sourceRoot.Rotation;
		_root.WorldScale = sourceRoot.Scale;
		var mirrorRoot = _root.WorldTransform;

		ApplyLook( anim );

		// The same pose, bone by bone, relative to the root
		foreach ( var bone in source.Model.Bones.AllBones )
		{
			if ( source.TryGetBoneTransform( bone.Name, out var drawn ) )
				_body.SetBoneTransform( bone, sourceRoot.ToLocal( drawn ) );
		}

		CopyAttached( source, sourceRoot, mirrorRoot );
	}

	void BuildBody( SkinnedModelRenderer source, string path )
	{
		foreach ( var child in _root.Children.ToList() )
			child.Destroy();
		_copies.Clear();
		_lookKey = null;
		_body = _root.Components.Get<SkinnedModelRenderer>() ?? _root.Components.Create<SkinnedModelRenderer>();
		_body.Model = source.Model;
		_body.UseAnimGraph = false;
		_body.CreateBoneObjects = false;
		_body.RenderType = ModelRenderer.ShadowRenderType.On;
		_bodyPath = path;
	}

	void ApplyLook( PlayerAnimation anim )
	{
		var look = anim.MirrorSourceLook;
		var key = $"{_bodyPath}#{look.Key}";
		if ( key == _lookKey )
			return;
		_lookKey = key;
		CharacterLook.ApplySkin( _body, _bodyPath, look.SkinTone );
		foreach ( var (from, copy) in _copies )
		{
			if ( from.IsValid() && copy is SkinnedModelRenderer hair && from.GameObject.Name == "Hair" )
				CharacterLook.SetHairColor( hair, look.HairColor );
		}
	}

	/// <summary>Hair, worn pieces and the held prop under the player model, copied onto the mirror.</summary>
	void CopyAttached( SkinnedModelRenderer source, Transform sourceRoot, Transform mirrorRoot )
	{
		var seen = new HashSet<ModelRenderer>();
		foreach ( var from in source.GameObject.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( !from.IsValid() || from == source || from.Model is null )
				continue;
			seen.Add( from );
			var merged = from is SkinnedModelRenderer skinned && skinned.BoneMergeTarget == source;
			if ( !_copies.TryGetValue( from, out var copy ) || !copy.IsValid() || copy.Model != from.Model )
			{
				if ( copy.IsValid() )
					copy.GameObject.Destroy();
				copy = CreateCopy( from, merged );
				_copies[from] = copy;
				_lookKey = null;     // hair colour goes on again
			}

			copy.Enabled = from.Enabled && from.GameObject.Active;
			copy.Tint = from.Tint;
			copy.MaterialOverride = from.MaterialOverride;
			if ( !merged )
				copy.GameObject.WorldTransform = mirrorRoot.ToWorld( sourceRoot.ToLocal( from.WorldTransform ) );
		}

		foreach ( var gone in _copies.Keys.Where( k => !seen.Contains( k ) ).ToList() )
		{
			if ( _copies[gone].IsValid() )
				_copies[gone].GameObject.Destroy();
			_copies.Remove( gone );
		}
	}

	ModelRenderer CreateCopy( ModelRenderer from, bool merged )
	{
		var go = Scene.CreateObject();
		go.Name = "Mirror " + from.GameObject.Name;
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.SetParent( _root );
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		ModelRenderer copy;
		if ( merged )
		{
			var skinned = go.Components.Create<SkinnedModelRenderer>();
			skinned.Model = from.Model;
			skinned.UseAnimGraph = false;
			skinned.BoneMergeTarget = _body;
			copy = skinned;
		}
		else if ( from is SkinnedModelRenderer )
		{
			var skinned = go.Components.Create<SkinnedModelRenderer>();
			skinned.Model = from.Model;
			copy = skinned;
		}
		else
		{
			copy = go.Components.Create<ModelRenderer>();
			copy.Model = from.Model;
		}

		copy.MaterialGroup = from.MaterialGroup;
		copy.BodyGroups = from.BodyGroups;
		copy.RenderType = ModelRenderer.ShadowRenderType.On;
		return copy;
	}
}
