using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>Placed or preview build piece instance.</summary>
[Title( "Build Piece" )]
public sealed class BuildPiece : Component
{
	/// <summary>
	/// What a blueprint is drawn with: a see-through blue frame, the lines of a world grid plus each face's edge-on rim
	/// (Mark 2026-12-14: "they should literally be see through, with a slight blue hue to show the structure"). A material
	/// override, because <c>pixel_lit</c> ignores a renderer's tint: the old blue tint never showed and its alpha only
	/// moved the piece to the translucent pass, where other objects drew through a solid-looking wall. Alpha tested, not
	/// blended: a blended pane is painted out by the grass, leaves and sky in the terrain world (blueprint_ghost.shader).
	/// </summary>
	public const string BlueprintGhostMaterialPath = "materials/building/blueprint_ghost.vmat";

	static Material _blueprintGhostMaterial;

	/// <summary>The hammer preview on a spot it can't place on: the same ghost in red, in standard and blueprint mode alike
	/// (Mark's playtest notes, 2026-12-17: the standard-mode preview must be a solid object, so "can't place" can no longer
	/// be a see-through red tint; see <see cref="SetPreviewValid"/>).</summary>
	public const string InvalidGhostMaterialPath = "materials/building/blueprint_ghost_invalid.vmat";

	static Material _invalidGhostMaterial;

	/// <summary>
	/// Every machine: give the renderers under <paramref name="root"/> the blueprint ghost (no shadow), or hand them back
	/// to their own materials. Also used for a vehicle blueprint's unbuilt parts (<see cref="Vehicle"/>).
	/// </summary>
	public static void ApplyBlueprintGhost( GameObject root, bool ghost )
	{
		if ( ghost )
			_blueprintGhostMaterial ??= Material.Load( BlueprintGhostMaterialPath );

		ApplyGhostMaterial( root, ghost ? _blueprintGhostMaterial : null );
	}

	/// <summary>The red "can't place here" ghost on the hammer preview.</summary>
	static void ApplyInvalidGhost( GameObject root )
	{
		_invalidGhostMaterial ??= Material.Load( InvalidGhostMaterialPath );
		ApplyGhostMaterial( root, _invalidGhostMaterial );
	}

	static bool IsGhostMaterial( Material material ) =>
		material is not null && ( material == _blueprintGhostMaterial || material == _invalidGhostMaterial );

	/// <summary>
	/// A renderer's own material override and shadow mode from before it first wore a ghost, handed back when the ghost
	/// comes off. Taking the ghost back to <c>null</c> lost a prefab's own override (vehicle_dune_buggy's chest_brown), so
	/// the standard-mode preview after a red spot, or a built part, was not the piece as it stands (Mark's playtest notes:
	/// "before we place a piece it should show it as a solid object if were in std mode").
	/// </summary>
	static readonly Dictionary<ModelRenderer, (Material Override, ModelRenderer.ShadowRenderType Shadows)> _ownLook = new();
	static int _ownLookPruneAt = 512;

	/// <summary>Swap every renderer to <paramref name="ghost"/>, or (null) take back whichever ghost it wore.</summary>
	static void ApplyGhostMaterial( GameObject root, Material ghost )
	{
		if ( !root.IsValid() )
			return;

		if ( _ownLook.Count > _ownLookPruneAt )
			PruneOwnLook();

		foreach ( var renderer in root.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer is null || !renderer.IsValid() )
				continue;

			if ( ghost is not null )
			{
				if ( !IsGhostMaterial( renderer.MaterialOverride ) )
					_ownLook[renderer] = (renderer.MaterialOverride, renderer.RenderType);

				renderer.MaterialOverride = ghost;
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
			else if ( IsGhostMaterial( renderer.MaterialOverride ) )
			{
				if ( _ownLook.Remove( renderer, out var own ) )
				{
					renderer.MaterialOverride = own.Override;
					renderer.RenderType = own.Shadows;
				}
				else
				{
					renderer.MaterialOverride = null;
					renderer.RenderType = ModelRenderer.ShadowRenderType.On;
				}
			}
		}
	}

	/// <summary>Drop the kept looks of renderers that were destroyed while still a ghost (placed blueprints that were
	/// torn down, hammer previews).</summary>
	static void PruneOwnLook()
	{
		List<ModelRenderer> gone = null;
		foreach ( var renderer in _ownLook.Keys )
		{
			if ( renderer is null || !renderer.IsValid() )
				( gone ??= new List<ModelRenderer>() ).Add( renderer );
		}

		if ( gone is not null )
		{
			foreach ( var renderer in gone )
				_ownLook.Remove( renderer );
		}

		// A big base of live blueprints keeps many entries; prune again only once the table has doubled.
		_ownLookPruneAt = Math.Max( 512, _ownLook.Count * 2 );
	}

	// Opaque on purpose: a tint with alpha below 1 moves the piece into the translucent pass, where other objects draw
	// through it (KNOWLEDGE [building] 2026-12-14), which is the see-through standard-mode preview of Mark's 2026-12-17
	// playtest notes. A valid standard-mode preview is the solid piece as it will stand; a bad spot wears the red ghost.
	public static readonly Color ValidPreviewTint = Color.White;
	public static readonly Color InvalidPreviewTint = new( 0.92f, 0.18f, 0.14f, 1f );

	/// <summary>
	/// On an unbuilt blueprint. Players and enemies ignore it (ProjectSettings/Collision.config pairs),
	/// the nav bake excludes it (<see cref="BuildNavMeshSync.EnsureBuildTraversalSettings"/>), so a
	/// blueprint is something you walk through until it is built. Traces still hit it, which is how
	/// the hammer snaps to it and the E prompt finds it.
	/// </summary>
	public const string BlueprintTag = "blueprint";

	[Property] public string PieceId { get; set; } = string.Empty;
	/// <summary>
	/// Placed but not built yet: the piece keeps the blue ghost look it had on the hammer until a
	/// player finishes it (E on the piece, or the hammer's repair tool). Host-owned and synced, so
	/// every client sees the same ghost and the same moment it turns solid.
	/// </summary>
	[Property, Sync, Change] public bool IsBlueprint { get; set; }

	/// <summary>Structural support (host-solved, see <see cref="BuildStructuralIntegrity"/>) — synced for client hover display.</summary>
	[Sync] public float Support { get; set; }

	/// <summary>
	/// Host-set on pieces a world camp stamped (<see cref="EnemyCampSpawner"/>): every machine stops drawing the piece
	/// (models and lights) past <see cref="EnemyCampCatalog.DetailViewMeters"/> from its own camera and draws its low-detail
	/// far twin from there out to <see cref="EnemyCampCatalog.FarViewMeters"/> (<see cref="CampPieceDistanceCull"/>).
	/// Colliders, nav and health stay, so nothing about the camp changes for the host.
	/// </summary>
	[Sync, Change] public bool WorldCampPiece { get; set; }

	/// <summary>[Change] callback for <see cref="WorldCampPiece"/>: the far version of a camp not yet stamped hides the same
	/// frame its real pieces stand, on host and clients, rather than at the far view's next check.</summary>
	void OnWorldCampPieceChanged( bool oldValue, bool newValue )
	{
		if ( newValue )
			Scene?.GetSystem<CampPieceDistanceCull>()?.RealPieceStood( WorldPosition );
	}

	/// <summary>
	/// Host-set on pieces a structure point of interest stamped (<see cref="PoiSpawner"/>): every machine draws the piece only
	/// within <see cref="PoiFarView.HideMeters"/> of its own camera, the same distance the structure's far version uses.
	/// </summary>
	[Sync, Change] public bool WorldPoiPiece { get; set; }

	/// <summary>[Change] callback for <see cref="WorldPoiPiece"/>: the far version of this structure hides the same frame the
	/// real piece stands, on host and clients, rather than at the far view's next check (a half-second double-up).</summary>
	void OnWorldPoiPieceChanged( bool oldValue, bool newValue )
	{
		if ( newValue )
			Scene?.GetSystem<PoiFarView>()?.RealPieceStood( WorldPosition );
	}

	/// <summary>
	/// Hit points left (host-owned, synced for the hammer hover readout). Seeded from the material's
	/// <see cref="BuildMaterialData.Health"/> when the piece is placed; furniture without a material
	/// never takes damage. Only entities damage structures — see <see cref="HostApplyDamage"/>.
	/// </summary>
	[Sync, Change] public float Health { get; set; }

	/// <summary>Colour a piece drifts toward as it loses hit points (blended by missing fraction).</summary>
	static readonly Color DamageTint = new( 0.32f, 0.1f, 0.08f, 1f );

	public bool IsPreviewGhost { get; private set; }

	/// <summary>
	/// Host only, not synced: a piece a player built, or one the world save put back (<see cref="WorldBaseSave"/>). The world
	/// save keeps exactly these; camp, POI, dungeon and underground pieces are made again by their own spawners.
	/// </summary>
	public bool InWorldSave { get; set; }

	/// <summary>
	/// Bumps whenever a placed piece enters or leaves the world on this machine (host and clients
	/// alike — pieces network-spawn everywhere). Shelter caches (<see cref="Workbench.IsSheltered"/>)
	/// re-probe only when this moves.
	/// </summary>
	public static int WorldVersion { get; private set; }

	/// <summary>Has a structural material, so it can be attacked and can collapse.</summary>
	public bool IsDestructible => BuildPieceCatalog.GetMaterialForPiece( PieceId ) is not null;

	/// <summary>Material hit points, or 0 for furniture.</summary>
	public float MaxHealth => BuildPieceCatalog.GetMaterialForPiece( PieceId )?.Health ?? 0f;

	/// <summary>Host: health has been seeded and drained to nothing — the piece is being removed.</summary>
	public bool IsBroken => _hostHealthSeeded && Health <= 0.001f;

	bool _supportTintApplied;
	bool _hostHealthSeeded;

	Vector3 _halfExtents = BuildModuleDimensions.FloorHalfExtents;
	readonly List<BuildSnapPoint> _snapPoints = new();

	public Vector3 HalfExtents => _halfExtents;
	public IReadOnlyList<BuildSnapPoint> SnapPoints => _snapPoints;

	public void Configure( string pieceId, bool blueprint, bool previewGhost )
	{
		PieceId = pieceId ?? string.Empty;
		// Preview first: the IsBlueprint [Change] callback skips previews, and set the other way round a fresh hammer
		// preview in blueprint mode briefly took the placed-blueprint tags.
		IsPreviewGhost = previewGhost;
		IsBlueprint = blueprint;

		_halfExtents = BuildColliderSnap.GetColliderHalfForPiece( PieceId );

		RefreshSnapPoints();

		BuildPieceCollider.Ensure( GameObject, PieceId, previewGhost );

		if ( previewGhost )
			GameObject.Tags.Remove( PlayerMovement.GrappleSurfaceTag );
		else
		{
			EnsureGrappleSurfaceTag();
			HostSeedHealth();
		}

		ApplyBlueprintTags();
		ApplyVisualTint();
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !IsPreviewGhost )
			WorldVersion++;
	}

	protected override void OnDisabled()
	{
		if ( !IsPreviewGhost )
			WorldVersion++;
		base.OnDisabled();
	}

	protected override void OnStart()
	{
		if ( IsPreviewGhost || string.IsNullOrWhiteSpace( PieceId ) )
			return;

		_halfExtents = BuildColliderSnap.GetColliderHalfForPiece( PieceId );

		if ( _snapPoints.Count == 0 )
			RefreshSnapPoints();

		BuildPieceCollider.Ensure( GameObject, PieceId, previewGhost: false );
		EnsureGrappleSurfaceTag();
		HostSeedHealth();

		// A client's copy of a blueprint spawns with the prefab's renderers and tags; give it the ghost look
		// and the walk-through tag.
		ApplyBlueprintTags();
		if ( IsBlueprint )
			ApplyBlueprintGhost( GameObject, true );
	}

	bool IsHostAuthority =>
		GameObject.IsValid() && !GameObject.IsProxy
		&& (GameObject.Network is not { Active: true } || Networking.IsHost);

	/// <summary>Host: give a fresh placed piece its material hit points (scene-authored pieces get theirs on start).</summary>
	void HostSeedHealth()
	{
		if ( _hostHealthSeeded || !IsHostAuthority )
			return;

		var max = MaxHealth;
		if ( max <= 0f )
			return;

		if ( Health <= 0f || Health > max )
			Health = max;

		_hostHealthSeeded = true;
	}

	/// <summary>World load (<see cref="WorldBaseSave"/>), host: the hit points the piece had when the world was saved (after Configure seeded full health).</summary>
	public void HostRestoreHealth( float health )
	{
		var max = MaxHealth;
		if ( !IsHostAuthority || max <= 0f )
			return;

		Health = Math.Clamp( health, 0.01f, max );
		_hostHealthSeeded = true;
	}

	/// <summary>
	/// Host: melee damage from an entity swing (routed through <see cref="DamageReceiver"/>). Returns
	/// what was actually taken. At zero the piece is removed through <see cref="BuildAuthority.HostRemovePiece"/>,
	/// so nav rebakes and structural integrity cascades exactly as a hammer demolish would.
	/// </summary>
	public float HostApplyDamage( float amount, Component attacker )
	{
		if ( IsPreviewGhost || amount <= 0f || !IsHostAuthority )
			return 0f;

		HostSeedHealth();
		if ( !_hostHealthSeeded || Health <= 0.001f )
			return 0f;

		var before = Health;
		Health = Math.Max( 0f, Health - amount );
		var dealt = before - Health;
		if ( NavDebugCommands.TraceEnabled )
			Log.Info( $"[BuildPiece] {GameObject.Name} -{dealt:0.#} HP → {Health:0.#}/{MaxHealth:0}" );

		if ( Health <= 0.001f )
			BuildAuthority.HostRemovePiece( this );

		return dealt;
	}

	/// <summary>[Change] callback for <see cref="Health"/> — host and clients darken the piece as it wears down.</summary>
	void OnHealthChanged( float oldValue, float newValue ) => ApplyDamageTint();

	/// <summary>[Change] callback for <see cref="IsBlueprint"/> — host and clients swap ghost look and built look.</summary>
	void OnIsBlueprintChanged( bool oldValue, bool newValue )
	{
		if ( IsPreviewGhost || !GameObject.IsValid() )
			return;

		ApplyBlueprintTags();
		ApplyBlueprintGhost( GameObject, newValue );
		if ( !_supportTintApplied && !newValue )
			ApplyTint( RestingColor() );
	}

	/// <summary>Unbuilt: walk-through tag on, nothing to grapple. Built: the reverse. Ghosts carry neither.</summary>
	void ApplyBlueprintTags()
	{
		if ( !GameObject.IsValid() )
			return;

		if ( IsBlueprint && !IsPreviewGhost )
		{
			GameObject.Tags.Add( BlueprintTag );
			GameObject.Tags.Remove( PlayerMovement.GrappleSurfaceTag );
			return;
		}

		GameObject.Tags.Remove( BlueprintTag );
		if ( !IsPreviewGhost )
			GameObject.Tags.Add( PlayerMovement.GrappleSurfaceTag );
	}

	/// <summary>
	/// Placed-piece resting colour: the catalog fallback pulled toward <see cref="DamageTint"/> by missing health
	/// (a blueprint is drawn with the ghost material instead, <see cref="ApplyBlueprintGhost"/>).
	/// </summary>
	Color RestingColor()
	{
		var restore = BuildPieceCatalog.TryGet( PieceId, out var data )
			? BuildPieceCatalog.ParseFallbackColor( data.FallbackColor )
			: Color.White;

		var max = MaxHealth;
		if ( max <= 0f || Health <= 0f || Health >= max - 0.5f )
			return restore;

		var missing = 1f - Math.Clamp( Health / max, 0f, 1f );
		return Color.Lerp( restore, DamageTint, missing * 0.85f );
	}

	void ApplyDamageTint()
	{
		if ( IsPreviewGhost || _supportTintApplied || !GameObject.IsValid() )
			return;

		ApplyTint( RestingColor() );
	}

	void EnsureGrappleSurfaceTag()
	{
		if ( !GameObject.IsValid() )
			return;

		GameObject.Tags.Add( PlayerMovement.GrappleSurfaceTag );
		// Shelter probes trace on this tag; prefabs carry it, placeholder spawns get it here.
		GameObject.Tags.Add( ShelterProbe.BuildPieceTag );
	}

	public void RefreshSnapPoints()
	{
		_snapPoints.Clear();
		if ( string.IsNullOrWhiteSpace( PieceId ) )
			return;

		if ( !BuildPieceCatalog.TryGet( PieceId, out var data ) )
			return;

		BuildSnapDefaults.EnsureDefaults( data );
		for ( var i = 0; i < data.SnapPoints.Count; i++ )
		{
			var snap = BuildSnapParse.FromData( data.SnapPoints[i] );
			if ( snap.Role == BuildSnapRole.Unknown )
				continue;

			_snapPoints.Add( snap );
		}
	}

	public Transform GetSnapWorldTransform( BuildSnapPoint snap )
	{
		var worldPos = BuildColliderSnap.GetCornerSnapWorld( GameObject, PieceId, snap.Role );
		var worldRot = BuildColliderSnap.GetSnapWorldRotation( GameObject, PieceId );
		return new Transform( worldPos, worldRot * snap.LocalRotation );
	}

	public void ApplyVisualTint()
	{
		if ( !IsPreviewGhost )
		{
			// A placed blueprint stays the ghost it was on the hammer. Built pieces keep whatever
			// BuildPieceVisual / the prefab gave them — nothing to re-tint on a plain placement.
			ApplyBlueprintGhost( GameObject, IsBlueprint );
			return;
		}

		// The hammer's preview in blueprint mode is the blue ghost it will place; in standard mode it is the solid piece
		// (its own materials, its resting colour, fully opaque).
		ApplyBlueprintGhost( GameObject, IsBlueprint );
		if ( !IsBlueprint )
		{
			var solid = RestingColor();
			ApplyTint( solid.WithAlpha( 1f ) );
		}
	}

	public void SetPreviewValid( bool valid )
	{
		if ( !IsPreviewGhost )
			return;

		if ( !valid )
		{
			ApplyInvalidGhost( GameObject );
			ApplyTint( InvalidPreviewTint );
			return;
		}

		ApplyVisualTint();
	}

	/// <summary>Hammer hover: color a placed piece by its support gradient.</summary>
	public void ApplySupportTint( Color tint )
	{
		if ( IsPreviewGhost )
			return;

		_supportTintApplied = true;
		ApplyTint( tint );
	}

	/// <summary>
	/// Restore a placed piece's renderers after hover ends — back to the catalog fallback color,
	/// which is what <see cref="BuildPieceVisual"/> tints placed pieces with.
	/// </summary>
	public void ClearSupportTint()
	{
		if ( !_supportTintApplied )
			return;

		_supportTintApplied = false;
		ApplyTint( RestingColor() );
	}

	void ApplyTint( Color tint )
	{
		foreach ( var renderer in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer is not null )
				renderer.Tint = tint;
		}
	}

	/// <summary>Preview ghosts never participate in physics — snaps are math-only until placed.</summary>
	public static void DisablePreviewPhysics( GameObject root ) =>
		BuildPieceCollider.Ensure( root, root.Components.Get<BuildPiece>()?.PieceId ?? string.Empty, previewGhost: true );
}
