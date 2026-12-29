using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// A dead player's body (Mark 2026-12-28: "Players dont ragdoll when they die"). The death respawn moves the pawn itself to
/// its bed or landing spot at once (behind the death screen, <see cref="PlayerVitals.HostExecuteDeathRespawnIfDead"/>), so
/// the body that falls is a separate object the host leaves at the death spot, for <see cref="CorpseSystem.BodySeconds"/>
/// (60 s, the creature bodies' rule since 0.8.3948; <c>bodies_clear</c> removes it sooner).
/// <para>
/// The host spawns it networked with only <see cref="SourcePawnId"/>; every peer builds the body itself, the way the House
/// of Mirrors replicas copy their caster (<see cref="AugmentDecoy"/>): the pawn's engine body model with a
/// <see cref="ModelPhysics"/> ragdoll, started from the pawn's engine pose (each body placed where its bone stood relative
/// to the pawn), hidden; and a copy of the player model as drawn (skin, hair, worn pieces) whose bones follow the ragdoll
/// bodies, pinned the way a feral's own body follows its engine ragdoll (<see cref="EntityCombat.OwnLimpAnchors"/>). Each peer
/// simulates its own ragdoll (nothing streams), so a body can settle a little differently on each screen; a client copies
/// the pose its pawn shows then (after the respawn, standing), the host the pose at the moment of death. No own model (a
/// pawn still on the engine human) shows the engine body instead. The body collides with the world, never with pawns
/// (<c>worlddrop</c> tag), and a pawn walking into it pushes it about (<see cref="RagdollWalkPush"/>, on every peer).
/// </para>
/// </summary>
[Title( "Player Corpse" )]
public sealed class PlayerCorpse : Component
{
	public const string Tag = "player_corpse";

	/// <summary>The dead pawn (its root id), read once when the body is built.</summary>
	[Property] public Guid SourcePawnId { get; set; }

	/// <summary>A peer that cannot see the pawn yet keeps looking this long, then shows nothing.</summary>
	const float BuildRetrySeconds = 3f;

	SkinnedModelRenderer _engine;
	ModelPhysics _physics;
	SkinnedModelRenderer _own;
	readonly List<SkinnedModelRenderer> _ownAttached = new();
	/// <summary>The pawn's engine bones and player model bones as they stood, relative to the pawn root.</summary>
	readonly Dictionary<string, Transform> _engineSnapshot = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Transform> _ownSnapshot = new( StringComparer.OrdinalIgnoreCase );

	readonly record struct Pin( BoneCollection.Bone Bone, GameObject Anchor, Vector3 LocalPosition, Rotation LocalRotation, Vector3 Scale );
	readonly List<Pin> _pins = new();

	bool _built;
	bool _posed;
	bool _ownShown;
	RealTimeSince _sinceStart;

	// ── host ──────────────────────────────────────────────────────────────────────────────

	/// <summary>Host, in the death respawn before the pawn moves: leave its body here.</summary>
	public static void HostSpawnFor( PlayerVitals vitals )
	{
		if ( vitals is null || !vitals.IsValid() || (Networking.IsActive && !Networking.IsHost) )
			return;

		var pawn = vitals.GameObject;
		if ( pawn.Components.Get<PlayerAnimation>()?.CorpseSourceEngineBody is not { Model: not null } )
			return;

		var go = new GameObject( false, "player_corpse" );
		go.WorldPosition = pawn.WorldPosition;
		go.WorldRotation = pawn.WorldRotation;
		go.Tags.Add( Tag );
		go.Tags.Add( "worlddrop" );   // world collision only: pawns, creatures and vehicles pass through
		var corpse = go.Components.Create<PlayerCorpse>();
		corpse.SourcePawnId = pawn.Id;
		go.Enabled = true;
		HostNetworkSpawn.TrySpawn( go );
		// Now, while the pawn still stands where it died (the respawn moves it in the same call).
		corpse.TryBuild();
		CorpseSystem.HostAdd( go );
	}

	// ── every peer ────────────────────────────────────────────────────────────────────────

	protected override void OnStart()
	{
		base.OnStart();
		_sinceStart = 0f;
		if ( !_built )
			TryBuild();
	}

	protected override void OnUpdate()
	{
		if ( !_built )
		{
			if ( _sinceStart < BuildRetrySeconds )
				TryBuild();
			return;
		}

		if ( !_posed )
		{
			TryStartRagdoll();
			return;
		}

		PoseOwnFromRagdoll();
	}

	/// <summary>Every peer (each simulates its own copy): pawns walking into the body push it about (Mark 2026-12-29,
	/// <see cref="RagdollWalkPush"/>). It already lets them through (<c>worlddrop</c>).</summary>
	readonly RagdollWalkPush _walkPush = new();

	protected override void OnFixedUpdate()
	{
		if ( _posed && _physics is not null && _physics.IsValid() )
			_walkPush.Tick( _physics, Scene.FixedDelta );
	}

	protected override void OnDestroy()
	{
		foreach ( var attached in _ownAttached )
		{
			if ( attached.IsValid() )
				attached.GameObject.Destroy();
		}

		_ownAttached.Clear();
		if ( _own.IsValid() )
			_own.GameObject.Destroy();
		if ( _engine.IsValid() )
			_engine.GameObject.Destroy();
		base.OnDestroy();
	}

	GameObject CreateLocalChild( string name, bool enabled )
	{
		var go = new GameObject( false, name );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.SetParent( GameObject );
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		go.Enabled = enabled;
		return go;
	}

	/// <summary>Snapshot the pawn's pose and build the hidden ragdoll body and the drawn copy.</summary>
	void TryBuild()
	{
		if ( _built )
			return;

		var pawn = Scene.Directory.FindByGuid( SourcePawnId );
		var anim = pawn?.Components.Get<PlayerAnimation>();
		var engineSource = anim?.CorpseSourceEngineBody;
		if ( engineSource is null || !engineSource.IsValid() || engineSource.Model is null )
			return;

		_built = true;
		var sourceRoot = new Transform( pawn.WorldPosition, pawn.WorldRotation, 1f );
		Snapshot( engineSource, sourceRoot, _engineSnapshot );

		// The ragdoll body: the engine model, its physics switched on once its bodies exist (TryStartRagdoll).
		var engineGo = CreateLocalChild( "Corpse Engine Body", enabled: false );
		_engine = engineGo.Components.Create<SkinnedModelRenderer>();
		_engine.Model = engineSource.Model;
		_engine.MaterialGroup = engineSource.MaterialGroup;
		_engine.BodyGroups = engineSource.BodyGroups;
		_engine.UseAnimGraph = false;
		_engine.RenderType = ModelRenderer.ShadowRenderType.On;
		_physics = engineGo.Components.Create<ModelPhysics>();
		_physics.Model = engineSource.Model;
		_physics.Renderer = _engine;
		_physics.IgnoreRoot = true;
		_physics.MotionEnabled = true;
		engineGo.Enabled = true;
		// Hidden until the ragdoll starts (it would stand in its bind pose for a frame); then shown only with no drawn copy.
		if ( _engine.SceneObject is { } hiddenEngine )
			hiddenEngine.RenderingEnabled = false;

		// The drawn copy of the player model (none for a pawn still drawn as the engine human).
		var ownSource = anim.MirrorSourceBody;
		if ( ownSource is null || !ownSource.IsValid() || ownSource.Model is null )
			return;

		Snapshot( ownSource, sourceRoot, _ownSnapshot );
		var ownGo = CreateLocalChild( "Corpse Body", enabled: true );
		ownGo.WorldTransform = WorldTransform.ToWorld( sourceRoot.ToLocal( ownSource.WorldTransform ) );
		_own = ownGo.Components.Create<SkinnedModelRenderer>();
		_own.Model = ownSource.Model;
		_own.UseAnimGraph = false;
		_own.CreateBoneObjects = false;
		_own.RenderType = ModelRenderer.ShadowRenderType.On;
		var look = anim.MirrorSourceLook;
		CharacterLook.ApplySkin( _own, anim.MirrorSourcePath, look.SkinTone );

		// Hair and worn pieces bone-merged on the model (a held weapon stays with the player).
		foreach ( var from in ownSource.GameObject.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( from is null || !from.IsValid() || from == ownSource || from.Model is null || from.BoneMergeTarget != ownSource )
				continue;
			if ( !from.Enabled || !from.GameObject.Active )
				continue;

			var copy = CreateLocalChild( "Corpse " + from.GameObject.Name, enabled: true ).Components.Create<SkinnedModelRenderer>();
			copy.Model = from.Model;
			copy.UseAnimGraph = false;
			copy.BoneMergeTarget = _own;
			copy.MaterialGroup = from.MaterialGroup;
			copy.BodyGroups = from.BodyGroups;
			copy.MaterialOverride = from.MaterialOverride;
			copy.Tint = from.Tint;
			copy.RenderType = ModelRenderer.ShadowRenderType.On;
			if ( from.GameObject.Name == "Hair" )
				CharacterLook.SetHairColor( copy, look.HairColor );
			_ownAttached.Add( copy );
		}

		// Stand it as the pawn stood until the ragdoll takes it.
		foreach ( var bone in _own.Model.Bones.AllBones )
		{
			if ( _ownSnapshot.TryGetValue( bone.Name, out var local ) )
				_own.SetBoneTransform( bone, _own.WorldTransform.ToLocal( WorldTransform.ToWorld( local ) ) );
		}
	}

	static void Snapshot( SkinnedModelRenderer renderer, Transform root, Dictionary<string, Transform> into )
	{
		into.Clear();
		foreach ( var bone in renderer.Model.Bones.AllBones )
		{
			if ( renderer.TryGetBoneTransform( bone.Name, out var world ) )
				into[bone.Name] = root.ToLocal( world );
		}
	}

	/// <summary>Once the physics has made its bodies: put each where its bone stood, pin the drawn copy, let it fall.</summary>
	void TryStartRagdoll()
	{
		if ( _physics is null || !_physics.IsValid() )
			return;

		var bodies = new Dictionary<string, GameObject>( StringComparer.OrdinalIgnoreCase );
		foreach ( var body in _physics.Bodies )
		{
			var rb = body.Component;
			if ( rb is not null && rb.IsValid() && rb.GameObject.IsValid() )
				bodies.TryAdd( rb.GameObject.Name, rb.GameObject );
		}

		if ( bodies.Count == 0 )
		{
			// No bodies after the wait: no physics shapes on this model - the copy just lies as it stood.
			if ( _sinceStart > BuildRetrySeconds )
			{
				_posed = true;
				if ( !_own.IsValid() && _engine.IsValid() && _engine.SceneObject is { } shown )
					shown.RenderingEnabled = true;
			}
			return;
		}

		_posed = true;
		var root = new Transform( WorldPosition, WorldRotation, 1f );
		foreach ( var body in _physics.Bodies )
		{
			var rb = body.Component;
			if ( rb is null || !rb.IsValid() || !_engineSnapshot.TryGetValue( rb.GameObject.Name, out var local ) )
				continue;
			var placed = root.ToWorld( local );
			rb.GameObject.WorldPosition = placed.Position;
			rb.GameObject.WorldRotation = placed.Rotation;
			rb.Velocity = Vector3.Zero;
			rb.AngularVelocity = Vector3.Zero;
		}

		PinOwnToBodies( bodies );
		_ownShown = _own.IsValid() && _pins.Count > 0;
		if ( _engine.IsValid() && _engine.SceneObject is { } engineObject )
			engineObject.RenderingEnabled = !_ownShown;
		if ( _own.IsValid() && !_ownShown )
		{
			_own.Enabled = false;
			foreach ( var attached in _ownAttached )
			{
				if ( attached.IsValid() )
					attached.Enabled = false;
			}
		}
	}

	/// <summary>
	/// Every bone of the drawn copy is tied to the ragdoll body of the nearest anchored bone at or above it, as the two
	/// skeletons stood in the snapshot (the feral own-body rule, <see cref="EntityCombat.OwnLimpAnchors"/>).
	/// </summary>
	void PinOwnToBodies( Dictionary<string, GameObject> bodies )
	{
		_pins.Clear();
		if ( !_own.IsValid() || _own.Model is null || _engine is null || _engine.Model is null )
			return;

		foreach ( var bone in _own.Model.Bones.AllBones )
		{
			GameObject anchor = null;
			var anchorName = (string)null;
			for ( var up = bone; up is not null && anchor is null; up = up.Parent )
			{
				if ( !EntityCombat.OwnLimpAnchors.TryGetValue( up.Name, out var candidates ) )
					continue;
				foreach ( var name in candidates )
				{
					if ( !bodies.TryGetValue( name, out var go ) || !_engineSnapshot.ContainsKey( name ) )
						continue;
					anchor = go;
					anchorName = name;
					break;
				}
			}

			if ( anchor is null || !_ownSnapshot.TryGetValue( bone.Name, out var ownPose ) )
				continue;

			var enginePose = _engineSnapshot[anchorName];
			var inverse = enginePose.Rotation.Inverse;
			_pins.Add( new Pin( bone, anchor, inverse * (ownPose.Position - enginePose.Position), inverse * ownPose.Rotation, ownPose.Scale ) );
		}
	}

	/// <summary>Each frame: the drawn copy's bones where their ragdoll bodies are now.</summary>
	void PoseOwnFromRagdoll()
	{
		if ( !_ownShown || !_own.IsValid() )
			return;

		// The snapshot is root-relative at scale 1, so the pins are too; the bodies are in world space.
		var world = _own.WorldTransform;
		foreach ( var pin in _pins )
		{
			if ( pin.Anchor is null || !pin.Anchor.IsValid() )
				continue;
			var anchorRotation = pin.Anchor.WorldRotation;
			var placed = new Transform( pin.Anchor.WorldPosition + anchorRotation * pin.LocalPosition, anchorRotation * pin.LocalRotation, pin.Scale );
			_own.SetBoneTransform( pin.Bone, world.ToLocal( placed ) );
		}

		// Keep the engine body hidden (its scene object can come a frame late).
		if ( _engine.IsValid() && _engine.SceneObject is { RenderingEnabled: true } engineObject )
			engineObject.RenderingEnabled = false;
	}
}
