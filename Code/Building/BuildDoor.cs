using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>How a <see cref="BuildDoor"/> hangs its leaves.</summary>
public enum BuildDoorLeafLayout
{
	/// <summary>One leaf on <see cref="BuildDoor.HingeChildName"/>, centred in the doorway (<c>build_wood_door</c>).</summary>
	SingleDoor = 0,

	/// <summary>
	/// Two shutters (<c>build_wood_windowWall</c>), each half the window hole, hinged at the outer
	/// sides of the hole on <see cref="BuildDoor.ShutterLeftHingeChildName"/> /
	/// <see cref="BuildDoor.ShutterRightHingeChildName"/>. They open and close together, both to the same face.
	/// </summary>
	WindowShutters = 1,
}

/// <summary>
/// Swinging leaves on the wood door piece (<c>build_wood_door</c>) and the two shutters of the
/// window wall (<c>build_wood_windowWall</c>) — one interaction toggles every leaf the piece has.
/// <para>
/// The frame (two jambs + header) is the piece's static solid — a <see cref="ModelCollider"/>
/// straight from the frame vmdl, so the doorway is a real hole. The old prefab carried a full
/// module <see cref="BoxCollider"/>, which filled the doorway in and made the "door" a wall.
/// </para>
/// <para>
/// The leaf hangs on a hinge child at one jamb and yaws open <b>away from whoever used it</b>:
/// the side is chosen from the user's position in door-local space at the moment it opens, never
/// a fixed hand. The host owns <see cref="IsOpen"/> / <see cref="SwingYawSign"/> (<c>[Sync]</c>);
/// every machine animates the hinge from that state, so proxies never fight a networked
/// transform. The leaf collider is keyframed (never <c>Static</c>) so physics follows the swing —
/// a Static body moved every frame is what made the old collider misbehave.
/// </para>
/// <para>
/// Window shutters (Mark 2026-12-16: "2 shutters. They both open when the player clicks open")
/// follow the same rules: the window frame is the static solid with a real hole (its mesh, or
/// <see cref="BuildModuleDimensions.WindowFrameBlocks"/> until the Blender run), each shutter is
/// a keyframed box on its own hinge at an outer side of the hole, and both swing open together,
/// away from whoever used them (from inside the house that is outward), so the hole is open to
/// sight, arrows and the nav mesh exactly like an open doorway. Closed, they block like a wall.
/// </para>
/// <para>
/// Toggling schedules the same nav rebake a placement does: a closed leaf blocks the mesh (so an
/// entity with no route breaches the door, three hits like any wood piece) and an open one lets
/// the path run through the doorway.
/// </para>
/// </summary>
[Title( "Build Door" )]
public sealed class BuildDoor : Component, IWorldSaveState
{
	public const string HingeChildName = "DoorHinge";
	public const string LeafChildName = "DoorLeaf";

	public const string ShutterLeftHingeChildName = "ShutterHingeLeft";
	public const string ShutterLeftLeafChildName = "ShutterLeft";
	public const string ShutterRightHingeChildName = "ShutterHingeRight";
	public const string ShutterRightLeafChildName = "ShutterRight";

	/// <summary>Built on a shutter (as its child) while its own vmdl is missing — see <see cref="EnsureShutterStandIn"/>.</summary>
	const string ShutterStandInChildName = "ShutterStandIn";

	/// <summary>The door leaf vmdl, scaled to a shutter, stands in until the shutter vmdls exist.</summary>
	const string ShutterStandInModelPath = "models/building/build_wood_door_leaf.vmdl";

	/// <summary>Leaf objects carry this so nav static-promotion leaves the keyframed leaf alone.</summary>
	public const string LeafTag = "doorleaf";

	[Property, Group( "Door" ), Title( "Leaf layout" )]
	public BuildDoorLeafLayout LeafLayout { get; set; } = BuildDoorLeafLayout.SingleDoor;

	[Property, Group( "Door" ), Title( "Open angle (degrees)" ), Range( 45f, 135f )]
	public float OpenAngleDegrees { get; set; } = 90f;

	[Property, Group( "Door" ), Title( "Swing speed (degrees/s)" ), Range( 60f, 720f )]
	public float SwingDegreesPerSecond { get; set; } = 270f;

	[Property, Group( "Door" ), Title( "Use reach (m)" ), Range( 1f, 6f )]
	public float UseReachMeters { get; set; } = 3f;

	[Sync] public bool IsOpen { get; private set; }

	/// <summary>Hinge yaw sign for the current / last opening (+1 or -1) — picked per open from the user's side.</summary>
	[Sync] public int SwingYawSign { get; private set; } = 1;

	/// <summary>A hinge and the factor its yaw takes of the shared swing (+1, or -1 for the mirrored shutter).</summary>
	readonly struct Hinge
	{
		public Hinge( GameObject pivot, float yawFactor )
		{
			Pivot = pivot;
			YawFactor = yawFactor;
		}

		public GameObject Pivot { get; }
		public float YawFactor { get; }
	}

	readonly List<Hinge> _hinges = new();
	BuildPiece _piece;

	/// <summary>Leaf width runs along local Y (thin on X) — the kit's mesh frame. Measured from the door leaf; the shutters are laid out in that frame.</summary>
	bool _widthOnY = true;
	float _yaw;

	public bool HasHostAuthority =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	bool IsPreviewGhost => _piece is { IsPreviewGhost: true } || GameObject.Tags.Has( "buildpreview" );

	/// <summary>World save (<see cref="WorldBaseSave"/>): open or shut, and which way it swings.</summary>
	public void HostWriteSave( Dictionary<string, string> state )
	{
		state["door.open"] = SaveState.Of( IsOpen );
		state["door.swing"] = SaveState.Of( SwingYawSign );
	}

	/// <summary>World load: set before OnStart, which snaps the leaf to it (no swing on load).</summary>
	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( !HasHostAuthority )
			return;
		IsOpen = SaveState.GetBool( state, "door.open", IsOpen );
		SwingYawSign = SaveState.GetInt( state, "door.swing", SwingYawSign ) < 0 ? -1 : 1;
	}

	protected override void OnStart()
	{
		base.OnStart();
		_piece = Components.Get<BuildPiece>();
		LayoutLeaf();
		// Late joiners: snap to the synced state instead of swinging from closed.
		_yaw = TargetYaw;
		ApplyHingeYaw();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsPreviewGhost || _hinges.Count == 0 )
			return;

		var target = TargetYaw;
		if ( Math.Abs( _yaw - target ) < 0.01f )
			return;

		_yaw = _yaw.Approach( target, SwingDegreesPerSecond * Time.Delta );
		ApplyHingeYaw();
	}

	float TargetYaw => IsOpen ? OpenAngleDegrees * Math.Sign( SwingYawSign == 0 ? 1 : SwingYawSign ) : 0f;

	/// <summary>Prompt for the HUD: "Open Door" / "Close Shutters" …</summary>
	public string PromptText
	{
		get
		{
			var noun = LeafLayout == BuildDoorLeafLayout.WindowShutters ? "Shutters" : "Door";
			return IsOpen ? $"Close {noun}" : $"Open {noun}";
		}
	}

	void ApplyHingeYaw()
	{
		foreach ( var hinge in _hinges )
		{
			if ( hinge.Pivot.IsValid() )
				hinge.Pivot.LocalRotation = Rotation.FromYaw( _yaw * hinge.YawFactor );
		}
	}

	/// <summary>
	/// Host: open toward the far side of <paramref name="user"/>, or close. Reach is the caller's
	/// job (owner trace, host re-check in the RPC) — this only commits the state.
	/// </summary>
	public void HostToggle( GameObject user )
	{
		if ( !HasHostAuthority || IsPreviewGhost || !GameObject.IsValid() )
			return;

		if ( !IsOpen && user.IsValid() )
		{
			// Which face of the door is the user on? Then yaw the leaf toward the other face.
			// Leaf extends along +width from the hinge; yaw +90° turns +Y onto -X (and +X onto +Y).
			// The right shutter runs -Y from its hinge and yaws the other way, so it lands on -X too.
			var local = WorldTransform.PointToLocal( user.WorldPosition );
			var userSide = (_widthOnY ? local.x : local.y) >= 0f ? 1 : -1;
			SwingYawSign = _widthOnY ? userSide : -userSide;
		}

		IsOpen = !IsOpen;
		user?.Components.Get<PlayerAnimation>()?.PlayAction( "use_reach" );

		// Same bake a placement gets — the leaf is part of the piece's solid for entities.
		BuildNavMeshSync.OnBuildPieceChanged( Scene, GameObject );
	}

	/// <summary>Host re-validation for a client toggle: pawn within use reach plus one module of slack.</summary>
	public bool IsWithinUseReach( GameObject pawn )
	{
		if ( !pawn.IsValid() || !GameObject.IsValid() )
			return false;

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, UseReachMeters ) + BuildModuleDimensions.ModuleMeters );
		return Vector3.DistanceBetween( pawn.WorldPosition, GameObject.WorldPosition ) <= reach;
	}

	/// <summary>Hangs the leaves for <see cref="LeafLayout"/> and fills <see cref="_hinges"/>.</summary>
	void LayoutLeaf()
	{
		_hinges.Clear();
		if ( LeafLayout == BuildDoorLeafLayout.WindowShutters )
			LayoutShutters();
		else
			LayoutDoorLeaf();
	}

	/// <summary>
	/// Hinge at one jamb, leaf hanging off it so it sits centred in the doorway with an equal gap
	/// each side, bottom on the sill. Sizes come from the authored models — nothing typed by hand.
	/// </summary>
	void LayoutDoorLeaf()
	{
		var hinge = FindChild( GameObject, HingeChildName );
		var leaf = hinge is not null ? FindChild( hinge, LeafChildName ) : null;
		if ( hinge is null || leaf is null )
		{
			Log.Warning( $"[BuildDoor] {GameObject.Name} is missing its {HingeChildName}/{LeafChildName} children — author them on the prefab." );
			return;
		}

		_hinges.Add( new Hinge( hinge, 1f ) );

		var leafModel = leaf.Components.Get<ModelRenderer>()?.Model;
		if ( leafModel is null || !leafModel.IsValid() )
			return;

		var pieceId = _piece?.PieceId ?? string.Empty;
		var frameHalf = BuildPieceModelCache.GetHalfExtents( pieceId );
		var frameCenter = BuildPieceModelCache.GetCenter( pieceId );

		var leafSize = leafModel.Bounds.Size;
		var leafHalf = leafSize * 0.5f;
		_widthOnY = leafSize.y >= leafSize.x;
		// Explicit axes — s&box's Vector3.Forward is +X and Right is -Y, so the named constants mislead here.
		var widthAxis = _widthOnY ? new Vector3( 0f, 1f, 0f ) : new Vector3( 1f, 0f, 0f );
		var halfWidth = _widthOnY ? leafHalf.y : leafHalf.x;

		// Convert the doorway height once, here (40 u/m like every build piece).
		var openingHeight = BuildModuleDimensions.DoorOpeningHeightMeters * BuildModuleDimensions.UnitsPerMeter;
		var sillGap = Math.Max( 0f, (openingHeight - leafSize.z) * 0.5f );

		hinge.LocalPosition = frameCenter + widthAxis * -halfWidth + new Vector3( 0f, 0f, -frameHalf.z + sillGap + leafHalf.z );
		hinge.LocalScale = Vector3.One;

		leaf.LocalPosition = widthAxis * halfWidth;
		leaf.LocalRotation = Rotation.Identity;
		leaf.LocalScale = Vector3.One;
		leaf.Tags.Add( LeafTag );

		SetUpLeafCollider( leaf, leafSize );
	}

	/// <summary>
	/// Two shutters, each half the window hole, hinged at the hole's outer sides and meeting in the
	/// middle, in the kit mesh frame (thin on X, width on Y — <see cref="BuildColliderSnap.KitMeshYaw"/>,
	/// the same frame the frame vmdl and its stand-in blocks use). Sizes come from
	/// <see cref="BuildModuleDimensions"/>, which mirrors the Blender kit, so the boxes are right
	/// before and after the shutter vmdls exist. The left leaf runs +Y from its hinge and the right
	/// one -Y, so the right hinge yaws by the opposite sign: both leaves land on the same face.
	/// </summary>
	void LayoutShutters()
	{
		_widthOnY = true;
		var u = BuildModuleDimensions.UnitsPerMeter;
		var leafSize = new Vector3(
			BuildModuleDimensions.WindowShutterThicknessMeters,
			BuildModuleDimensions.WindowShutterSizeMeters.x,
			BuildModuleDimensions.WindowShutterSizeMeters.z ) * u;
		var leafHalfWidth = leafSize.y * 0.5f;
		var hingeY = BuildModuleDimensions.WindowOpeningWidthMeters * 0.5f * u - BuildModuleDimensions.WindowShutterGapMeters * u;
		var wallHalfHeight = BuildModuleDimensions.ModuleMeters * 0.5f * u;
		var centerZ = -wallHalfHeight + ( BuildModuleDimensions.WindowSillHeightMeters + BuildModuleDimensions.WindowOpeningHeightMeters * 0.5f ) * u;

		var sides = new[]
		{
			( HingeName: ShutterLeftHingeChildName, LeafName: ShutterLeftLeafChildName, Side: -1f ),
			( HingeName: ShutterRightHingeChildName, LeafName: ShutterRightLeafChildName, Side: 1f ),
		};

		foreach ( var side in sides )
		{
			var hinge = FindChild( GameObject, side.HingeName );
			var leaf = hinge is not null ? FindChild( hinge, side.LeafName ) : null;
			if ( hinge is null || leaf is null )
			{
				Log.Warning( $"[BuildDoor] {GameObject.Name} is missing its {side.HingeName}/{side.LeafName} children — author them on the prefab." );
				continue;
			}

			// Left (Side -1): hinge at -Y, leaf runs +Y, yaw +1 x the swing. Right: mirrored.
			hinge.LocalPosition = new Vector3( 0f, side.Side * hingeY, centerZ );
			hinge.LocalScale = Vector3.One;
			_hinges.Add( new Hinge( hinge, -side.Side ) );

			leaf.LocalPosition = new Vector3( 0f, -side.Side * leafHalfWidth, 0f );
			leaf.LocalRotation = Rotation.Identity;
			leaf.LocalScale = Vector3.One;
			leaf.Tags.Add( LeafTag );

			EnsureShutterStandIn( leaf, leafSize );
			SetUpLeafCollider( leaf, leafSize );
		}
	}

	/// <summary>Keyframed box the size of the leaf, centred on it; ghosts keep theirs off.</summary>
	void SetUpLeafCollider( GameObject leaf, Vector3 leafSize )
	{
		var box = leaf.Components.Get<BoxCollider>();
		if ( box is null )
			return;

		box.Center = Vector3.Zero;
		box.Scale = leafSize;
		if ( IsPreviewGhost )
			return;

		// Keyframed: the body follows the hinge. Static would freeze the solid at the closed pose.
		box.Static = false;
		box.IsTrigger = false;
		box.Enabled = true;
	}

	/// <summary>
	/// The shutter vmdls come from create_build_kit.py + split_build_kit.py on Mark's PC. Until
	/// then the shutter's own renderer would draw the engine's error model, so it is switched off
	/// and the door leaf vmdl, scaled to the shutter, is drawn on a child instead (the leaf itself
	/// stays at scale 1, or its box would scale with it). Once the real model loads nothing is made.
	/// </summary>
	static void EnsureShutterStandIn( GameObject leaf, Vector3 leafSize )
	{
		var renderer = leaf.Components.Get<ModelRenderer>( FindMode.EverythingInSelf );
		if ( renderer is null || ( renderer.Model is not null && renderer.Model.IsValid() && !renderer.Model.IsError ) )
			return;

		var source = Model.Load( ShutterStandInModelPath );
		if ( source is null || !source.IsValid() || source.IsError )
			return;

		var sourceSize = source.Bounds.Size;
		if ( sourceSize.x < 0.01f || sourceSize.y < 0.01f || sourceSize.z < 0.01f )
			return;

		renderer.Enabled = false;

		var standIn = FindChild( leaf, ShutterStandInChildName );
		if ( standIn is null )
		{
			standIn = new GameObject( true, ShutterStandInChildName );
			standIn.Parent = leaf;
		}

		standIn.LocalPosition = Vector3.Zero;
		standIn.LocalRotation = Rotation.Identity;
		// The door leaf vmdl is thin on X like the shutter box; scale each axis onto the shutter.
		standIn.LocalScale = new Vector3( leafSize.x / sourceSize.x, leafSize.y / sourceSize.y, leafSize.z / sourceSize.z );

		var standInRenderer = standIn.Components.Get<ModelRenderer>() ?? standIn.Components.Create<ModelRenderer>();
		standInRenderer.Model = source;
		standInRenderer.Tint = renderer.Tint;
		// A blueprint's ghost material may already be on the shutter's renderer; carry it over.
		standInRenderer.MaterialOverride = renderer.MaterialOverride;
		standInRenderer.RenderType = renderer.RenderType;
	}

	static GameObject FindChild( GameObject parent, string name )
	{
		foreach ( var child in parent.Children )
		{
			if ( child.IsValid() && child.Name == name )
				return child;
		}

		return null;
	}

	/// <summary>
	/// Forgiveness around the crosshair for the door prompt (units, ≈0.2 m at build scale). The
	/// open leaf is 3 units thick edge-on, so a hairline ray needs a perfect angle to catch it.
	/// </summary>
	const float FocusSweepRadius = 8f;

	/// <summary>
	/// Placed door whose <b>leaf</b> is under the viewer's crosshair within <paramref name="reachMeters"/>.
	/// A short sphere sweep rather than a ray, so the skinny edge of an open leaf still reads from
	/// any side. The door's own frame never blocks its leaf; anything else in front does. Ghosts never count.
	/// </summary>
	public static bool TryFindFocusedDoor( GameObject viewer, float reachMeters, out BuildDoor door )
	{
		door = null;
		if ( viewer is null || !viewer.IsValid() )
			return false;

		// Direction from the camera, origin from the pawn's eye (same as the chest prompt). The camera
		// itself ends up inside the 3-unit leaf when the pawn is pressed against the door, and the
		// third-person "push past the pawn" origin lands beyond the door — a sweep that starts inside
		// or behind a solid never hits it. The eye is always inside the capsule, so never inside the leaf.
		var cam = BuildViewCamera.Resolve( viewer );
		if ( !cam.IsValid() )
			return false;

		var direction = cam.WorldRotation.Forward.Normal;
		if ( direction.LengthSquared < 1e-8f )
			return false;

		var origin = ResolveEyeOrigin( viewer );

		var scene = viewer.Scene.IsValid() ? viewer.Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return false;

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, reachMeters ) );
		FocusHits.Clear();
		FocusHits.AddRange( scene.Trace.Ray( origin, origin + direction * reach )
			.Radius( FocusSweepRadius )
			.IgnoreGameObjectHierarchy( viewer )
			.RunAll() );
		FocusHits.Sort( ( a, b ) => a.Distance.CompareTo( b.Distance ) );

		for ( var i = 0; i < FocusHits.Count; i++ )
		{
			var hit = FocusHits[i];
			if ( !hit.Hit || hit.GameObject is null || !hit.GameObject.IsValid() )
				continue;

			var candidate = ResolveHit( hit.GameObject, out var onLeaf );

			// Something that is not a door is nearer than any leaf — the view is blocked.
			if ( candidate is null )
				return false;

			// Frame (jamb / header) of a door: just wall, but it never hides its own leaf.
			if ( !onLeaf )
				continue;

			if ( !candidate.Enabled || candidate.IsPreviewGhost )
				continue;

			door = candidate;
			return true;
		}

		return false;
	}

	static readonly List<SceneTraceResult> FocusHits = new();

	/// <summary>Door on the hit hierarchy, and whether the walk up passed the leaf on the way (else it was the frame).</summary>
	static BuildDoor ResolveHit( GameObject hitObject, out bool onLeaf )
	{
		onLeaf = false;
		for ( var go = hitObject; go.IsValid(); go = go.Parent )
		{
			if ( go.Name == LeafChildName || go.Tags.Has( LeafTag ) )
				onLeaf = true;

			var candidate = go.Components.Get<BuildDoor>();
			if ( candidate is not null )
				return candidate;
		}

		onLeaf = false;
		return null;
	}

	/// <summary>Pawn eye point: inside the capsule whatever the camera does (mirrors the container prompt).</summary>
	static Vector3 ResolveEyeOrigin( GameObject viewer )
	{
		var pc = viewer.Components.Get<PlayerController>();
		var eyeHeight = pc is not null && pc.IsValid()
			? Math.Max( 8f, pc.BodyHeight - pc.EyeDistanceFromTop )
			: 64f;

		return viewer.WorldPosition + Vector3.Up * eyeHeight;
	}
}
