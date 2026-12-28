using System;
using System.Collections.Generic;

namespace Survival;

/// <summary>
/// Strict build piece sizes in literal meters (X, Y, Z). Z-up.
/// Build pieces live at the world's <see cref="UnitsPerMeter"/> (40 u/m — the same factor as the
/// terrain and, within rounding, the 72-unit pawn; the kit's old 50 u/m was retired 2026-11-08 so a
/// 2 m wall stands 80 units, just over the pawn's head, Valheim-style). The kit vmdls import at 0.4
/// to match. Piece <see cref="GetColliderScale"/> bakes meters into <see cref="BoxCollider.Scale"/>
/// while the root stays at scale 1. Snap/overlap world sizes read that collider half-extent directly.
/// </summary>
public static class BuildModuleDimensions
{
	/// <summary>Engine units per meter, world-wide (see <see cref="TerrainWorldUnits"/>). Build colliders, snaps and camp layouts all convert through this one number.</summary>
	public const float UnitsPerMeter = 40f;
	/// <summary>Floor / wall module edge length (m). Floors are Module×Module; walls Module tall × Module wide.</summary>
	public const float ModuleMeters = 2f;
	public const float HalfModuleMeters = 1f;
	/// <summary>Floor / wall / roof plate thickness (m). Valheim-chunky; was 0.06 until 2026-11-08 (Mark: "3–5 times thicker").</summary>
	public const float ThinMeters = 0.25f;
	/// <summary>Square section of every post / beam (m) — equal to <see cref="ThinMeters"/> so a post sits flush in a wall.</summary>
	public const float BeamMeters = 0.25f;
	/// <summary>
	/// Doorway height (m) measured up from the wall bottom — mirrors <c>DOOR_OPENING_HEIGHT</c> in
	/// <c>Blender/scripts/create_build_kit.py</c>. <see cref="BuildDoor"/> hangs the leaf so its
	/// sill gap and head gap split whatever the leaf model leaves over. 1.9 because the pawn is
	/// 1.8 m: at 40 u/m a 1.8 m hole is exactly his 72-unit hull and he jams in it.
	/// </summary>
	public const float DoorOpeningHeightMeters = 1.9f;

	// Window wall (build_wood_windowWall, Mark 2026-12-16: "Wide window, should be almost the whole
	// width of the wall is window. Should have 2 shutters"). Mirrors the WINDOW_* constants in
	// Blender/scripts/create_build_kit.py. A 0.2 m post each side (10 % of the wall each), a 0.2 m
	// header on top and the wall below the sill, so the hole is 1.6 x 1.0 m and runs 0.8 - 1.8 m
	// up the wall: the pawn's eye (about 1.6 m) looks out through its upper half.

	/// <summary>Window hole width (m), centred on the wall: <see cref="ModuleMeters"/> less a 0.2 m post each side.</summary>
	public const float WindowOpeningWidthMeters = 1.6f;
	/// <summary>Window hole bottom (m) measured up from the wall bottom — the top of the sill.</summary>
	public const float WindowSillHeightMeters = 0.8f;
	/// <summary>Window hole height (m); the header fills the remaining 0.2 m to the wall top.</summary>
	public const float WindowOpeningHeightMeters = 1.0f;
	/// <summary>Shutter board thickness (m) — lighter than the 0.08 m door leaf.</summary>
	public const float WindowShutterThicknessMeters = 0.06f;
	/// <summary>Gap (m) between a shutter and the frame on its hinge side, top and bottom; twice this where the two meet.</summary>
	public const float WindowShutterGapMeters = 0.01f;

	/// <summary>One shutter (width, thickness, height) in meters: half the hole less its gaps.</summary>
	public static Vector3 WindowShutterSizeMeters => new(
		( WindowOpeningWidthMeters - 4f * WindowShutterGapMeters ) * 0.5f,
		WindowShutterThicknessMeters,
		WindowOpeningHeightMeters - 2f * WindowShutterGapMeters );

	/// <summary>
	/// The window wall's solid frame as boxes (centre, size) in engine units, in the frame the kit
	/// mesh occupies (thin on X, width on Y, height on Z, origin at the wall centre —
	/// <see cref="BuildColliderSnap.KitMeshYaw"/>): left post, right post, header, and the wall below
	/// the hole. The real vmdl collides with its own mesh; these stand in for it until the Blender
	/// run makes it (<see cref="BuildPieceCollider"/>, <see cref="BuildPieceVisual"/>).
	/// </summary>
	public static IReadOnlyList<(Vector3 Center, Vector3 Size)> WindowFrameBlocks { get; } = BuildWindowFrameBlocks();

	static (Vector3 Center, Vector3 Size)[] BuildWindowFrameBlocks()
	{
		var u = UnitsPerMeter;
		var half = ModuleMeters * 0.5f * u;
		var thin = ThinMeters * u;
		var openHalf = WindowOpeningWidthMeters * 0.5f * u;
		var postWidth = half - openHalf;
		var openBottom = -half + WindowSillHeightMeters * u;
		var openTop = openBottom + WindowOpeningHeightMeters * u;

		var postHeight = openTop + half;
		var postCenterZ = ( -half + openTop ) * 0.5f;
		var headerHeight = half - openTop;
		var lowerHeight = openBottom + half;

		return
		[
			( new Vector3( 0f, -( openHalf + postWidth * 0.5f ), postCenterZ ), new Vector3( thin, postWidth, postHeight ) ),
			( new Vector3( 0f, openHalf + postWidth * 0.5f, postCenterZ ), new Vector3( thin, postWidth, postHeight ) ),
			( new Vector3( 0f, 0f, ( openTop + half ) * 0.5f ), new Vector3( thin, half * 2f, headerHeight ) ),
			( new Vector3( 0f, 0f, ( -half + openBottom ) * 0.5f ), new Vector3( thin, openHalf * 2f, lowerHeight ) ),
		];
	}
	/// <summary>
	/// 45° roof slope length (m): √(Module²+Module²) so one roof covers the run+rise of a module
	/// and two roofs meet in the middle across a 2-module span. Width stays <see cref="ModuleMeters"/>.
	/// Rounded to 2.82 this landed the pitched corner snaps at ±0.997 m instead of ±1 m, which is a
	/// 3 mm seam per module — the Blender kit already builds the hypotenuse at the exact value.
	/// </summary>
	public const float RoofSlopeMeters = 2.8284271f;

	/// <summary>Half module in snap/collider world units (UnitsPerMeter×ModuleMeters/2).</summary>
	public static float SnapModuleHalfUnits => HalfUnitsFor( ModuleMeters );

	/// <summary>Half thin axis in snap/collider world units.</summary>
	public static float SnapThinHalfUnits => HalfUnitsFor( ThinMeters );


	/// <summary>Tiny lift so pieces sit on the surface instead of clipping through.</summary>
	public const float SurfaceContactBias = 0.25f;

	public static readonly Rotation RoofPrefabLocalRotation = new( -0.3826834f, 0f, 0f, 0.9238795f );

	/// <summary>45° about local Y so a length-on-X beam rises as it runs forward.</summary>
	public static readonly Rotation Beam45PrefabLocalRotation = new( 0f, -0.3826834f, 0f, 0.9238795f );

	public static Vector3 FloorSizeMeters => new( ModuleMeters, ModuleMeters, ThinMeters );

	public static Vector3 FloorHalfExtents => HalfExtentsFor( FloorSizeMeters );

	public static Vector3 WallSizeMeters => new( ModuleMeters, ThinMeters, ModuleMeters );

	public static Vector3 WallHalfExtents => HalfExtentsFor( WallSizeMeters );

	/// <summary>X = wall width (module), Y = slope hypotenuse, Z = thickness.</summary>
	public static Vector3 RoofSizeMeters => new( ModuleMeters, RoofSlopeMeters, ThinMeters );

	public static Vector3 RoofHalfExtents => HalfExtentsFor( RoofSizeMeters );

	/// <summary>Campfire: small uniform sphere (meters on each axis).</summary>
	public static Vector3 CampfireSizeMeters => new( 0.35f, 0.35f, 0.35f );

	public static Vector3 CampfireHalfExtents => HalfExtentsFor( CampfireSizeMeters );

	/// <summary>
	/// Authoritative size table for the wood kit. Ids match <c>Assets/data/build_pieces.json</c>.
	/// Beams are <see cref="BeamMeters"/> square with their length on the axis they run along, so a
	/// vertical post is tall on Z and a horizontal beam is long on X.
	/// </summary>
	// SkipHotload: hotload copied the old dictionary into the new type, so a new row only took effect after an editor
	// restart (the beehive and hub_portal rows both read as missing in play until then).
	[Sandbox.SkipHotload]
	static readonly Dictionary<string, Vector3> SizesMeters = new( StringComparer.OrdinalIgnoreCase )
	{
		// Floors — thin on Z.
		["build_wood_floor"] = new( ModuleMeters, ModuleMeters, ThinMeters ),
		["build_wood_floor_2m1m"] = new( ModuleMeters, HalfModuleMeters, ThinMeters ),
		["build_wood_floor_1m1m"] = new( HalfModuleMeters, HalfModuleMeters, ThinMeters ),
		["build_wood_triangleFloor"] = new( ModuleMeters, ModuleMeters, ThinMeters ),

		// Walls — thin on Y, height on Z.
		["build_wood_wall"] = new( ModuleMeters, ThinMeters, ModuleMeters ),
		["build_wood_wall_2m1m"] = new( ModuleMeters, ThinMeters, HalfModuleMeters ),
		["build_wood_wall_1m1m"] = new( HalfModuleMeters, ThinMeters, HalfModuleMeters ),
		["build_wood_door"] = new( ModuleMeters, ThinMeters, ModuleMeters ),
		["build_wood_45wallLeft"] = new( ModuleMeters, ThinMeters, ModuleMeters ),
		["build_wood_45wallRight"] = new( ModuleMeters, ThinMeters, ModuleMeters ),
		// Upside-down gables (Mark 2026-12-16): the same box, full-width edge on top.
		["build_wood_45wallLeftInverted"] = new( ModuleMeters, ThinMeters, ModuleMeters ),
		["build_wood_45wallRightInverted"] = new( ModuleMeters, ThinMeters, ModuleMeters ),
		// Window wall (Mark 2026-12-16): a plain wall's box with a 1.6 x 1.0 m hole and two shutters.
		["build_wood_windowWall"] = new( ModuleMeters, ThinMeters, ModuleMeters ),

		// Roofs — width on X, slope on Y, thin on Z, pitched by RoofPrefabLocalRotation.
		["build_wood_45roof"] = new( ModuleMeters, RoofSlopeMeters, ThinMeters ),
		// Folded corners fill the 2×2×2 module cube; mesh carries the hip / valley shape.
		["build_wood_45roofInsideCorner"] = new( ModuleMeters, ModuleMeters, ModuleMeters ),
		["build_wood_45roofOutsideCorner"] = new( ModuleMeters, ModuleMeters, ModuleMeters ),

		// Stairs — module footprint, half-module rise: 1 m climb per piece, so two stack into a
		// storey and a flight can turn part way up. The two spirals are quarter turns in the same
		// box, one each way.
		["build_wood_stairs"] = new( ModuleMeters, ModuleMeters, HalfModuleMeters ),
		["build_wood_stairsSpiralLeft"] = new( ModuleMeters, ModuleMeters, HalfModuleMeters ),
		["build_wood_stairsSpiralRight"] = new( ModuleMeters, ModuleMeters, HalfModuleMeters ),

		// Beams / posts — BeamMeters square section.
		["build_wood_horizontalBeam_1m"] = new( HalfModuleMeters, BeamMeters, BeamMeters ),
		["build_wood_horizontalBeam_2m"] = new( ModuleMeters, BeamMeters, BeamMeters ),
		["build_wood_verticalBeam_1m"] = new( BeamMeters, BeamMeters, HalfModuleMeters ),
		["build_wood_verticalBeam_2m"] = new( BeamMeters, BeamMeters, ModuleMeters ),
		["build_wood_45Beam_1m"] = new( HalfModuleMeters, BeamMeters, BeamMeters ),
		["build_wood_45Beam_2m"] = new( ModuleMeters, BeamMeters, BeamMeters ),

		// Furniture / stations (unchanged by the wood rename). When a real model lands, use the bounds
		// printed by Blender/scripts/import_artist_pack.py (building category: bbox centred on the
		// origin, width X / depth Y / height Z), so the box collider and ground-sit match the mesh.
		// Chest: Rumple's chest shut and bbox-centred by Blender/scripts/split_chest_lid.py (chest_body + chest_lid), size it prints.
		["chest"] = new( 0.826f, 0.614f, 0.491f ),
		// Feral camp pieces (Tools/item_models/feral_camp_models.py, bbox-centred): the size it prints (engine Y, X, Z).
		["feral_hut_a"] = new( 2.574f, 3.154f, 2.697f ),
		["feral_hut_b"] = new( 2.919f, 2.704f, 2.745f ),
		["feral_fence_a"] = new( 0.377f, 2.695f, 1.493f ),
		["feral_fence_b"] = new( 0.716f, 2.737f, 1.416f ),
		["feral_banner"] = new( 1.240f, 0.770f, 3.517f ),
		["feral_basket"] = new( 0.761f, 0.608f, 0.440f ),
		// Feral wall map (Tools/item_models/feral_wall_map.py): a 0.9 x 0.6 m hide sheet 3 cm thick, front = local +X.
		["feral_wall_map"] = new( 0.900f, 0.030f, 0.600f ),
		["vehicle_dune_buggy"] = new( 4.2f, 2.5f, 1.7f ),   // ghost / placement box only; the prefab authors the real colliders
		// Hover platform: 3 × 2 build tiles of deck (6 × 4 m, create_hover_platform.py) plus the console; ghost box only.
		["vehicle_hover_platform"] = new( 6f, 4f, 1.5f ),
		["vehicle_pod_scooter"] = new( 1.6f, 0.6f, 1.1f ),   // never placed with the hammer (hidden piece): the size is for vehicle_spawn's ground sit
		// Skiff: 3.5 m hull, and from the feet of its construction supports to the tiller bar; ghost / placement box only.
		["vehicle_skiff"] = new( 8f, 3f, 2.4f ),
		// Barge (Tools/item_models/barge_models.py): 24.8 m pontoons with the bow scrolls, 10.4 m over the rails, keel to the stern
		// lanterns' tops; ghost / placement box only.
		["vehicle_barge"] = new( 25.2f, 10.4f, 6.6f ),
		["furniture_campfire"] = new( 0.35f, 0.35f, 0.35f ),
		// Standing torch (Mark 2026-12-17): items_stations.py standing_torch, a 1.5 m post on a 0.22 m foot.
		["furniture_standing_torch"] = new( 0.22f, 0.22f, 1.5f ),
		// Foot traps (BearTrap): flat plates you walk onto. The solid is the thin base; the
		// catch volume is the trigger child on the prefab.
		["trap_small"] = new( 0.6f, 0.6f, 0.06f ),
		["trap_large"] = new( 1.2f, 1.2f, 0.08f ),
		// Crafting stations (2026-11-08): temp models from Tools/item_models/itemgen/items_stations.py; each row is
		// the size the generator prints (width along engine Y = this table's X, depth, height). Prefab box colliders match.
		["workbench"] = new( 2.02f, 0.98f, 1.0f ),
		["drying_rack"] = new( 2.2f, 0.87f, 1.86f ),
		["furnace"] = new( 1.25f, 1.38f, 2.0f ),
		["anvil"] = new( 0.94f, 0.57f, 0.95f ),
		["refinery"] = new( 2.06f, 1.24f, 2.45f ),
		["cauldron"] = new( 1.12f, 1.09f, 1.33f ),
		["fabricator"] = new( 1.66f, 0.97f, 1.91f ),
		["chemistry_station"] = new( 1.62f, 0.74f, 1.65f ),
		["augment_station"] = new( 1.88f, 1.63f, 1.69f ),
		// Roasting spit (create_camp_props.py): pole length, depth, height; stands over a campfire.
		["roasting_spit"] = new( 2f, 0.3f, 1.2f ),
		// Beehive box (create_camp_props.py `-- hive`, bbox-centred): width along engine Y, depth along X (landing board
		// included), height - the size it prints. Without a row the placed piece fell back to a 2 m floor plate.
		["beehive_box"] = new( 0.489f, 0.733f, 0.929f ),
		// Bed (Blender/scripts/create_build_props.py): 2 m long, 1 m wide, 0.4 m to the mattress top, where BuildBed lays the
		// sleeper — the headboard rises above the box. Claimable respawn point and the base-raid target.
		["bed"] = new( 2f, 1f, 0.4f ),
		// Hub ring gate (Tools/hub/generate_hub.py): the PLINTH only - 5.4 m wide (engine Y), 1.8 m deep, 0.3 m tall -
		// so the placer sits it on the ground and the solid stays out of the ring's opening; the ring, dial pedestal and
		// power cell rise above the box with their own mesh collider (like the bed's headboard). Without a row the gate
		// was placed as a 2 m floor plate with its origin mid-ring, half sunk in the ground.
		["hub_portal"] = new( 5.4f, 1.8f, 0.3f ),
		// Circuit pieces: a 0.3 m bulb cube and a 0.2 x 0.2 x 0.3 m lever box. Gates will be 0.15 m cubes.
		["circuit_light"] = new( 0.3f, 0.3f, 0.3f ),
		["circuit_lever"] = new( 0.2f, 0.2f, 0.3f ),
	};

	static float HalfUnitsFor( float meters ) =>
		UnitsPerMeter * 0.5f * meters;

	/// <summary>Collider-space half extents (world units) for a size in meters.</summary>
	public static Vector3 HalfExtentsFor( Vector3 sizeMeters ) =>
		sizeMeters * ( UnitsPerMeter * 0.5f );

	public static bool TryGetSizeMeters( string pieceId, out Vector3 sizeMeters )
	{
		sizeMeters = default;
		return !string.IsNullOrWhiteSpace( pieceId ) && SizesMeters.TryGetValue( pieceId, out sizeMeters );
	}

	/// <summary>
	/// Index of the axis a piece is flat on (0=X, 1=Y, 2=Z), or -1 when it is chunky on every axis.
	/// <para>
	/// Measured from the extents the snap system actually places corners with — the authored mesh,
	/// or the size table for baked-pitch pieces — so it can never disagree with where those corners
	/// land. It used to look the piece up in the size table by id, which returned -1 for any id the
	/// table missed and silently dropped that piece onto the <b>floor</b> corner layout: harmless for
	/// a floor, which is what that layout describes, and wrong for every wall.
	/// </para>
	/// </summary>
	public static int GetThinAxis( string pieceId ) =>
		ResolveThinAxis( BuildColliderSnap.GetColliderHalfForPiece( pieceId ) );

	/// <summary>
	/// Flattest axis of a half-extent vector (0=X, 1=Y, 2=Z). Always names one — unlike
	/// <see cref="ResolveThinAxis"/> this asks no "is it flat enough" question, because the corners
	/// of a plate are on its two widest axes whatever the ratio happens to be.
	/// </summary>
	public static int ResolveFlattestAxis( Vector3 half )
	{
		if ( half.x <= half.y && half.x <= half.z )
			return 0;

		return half.y <= half.z ? 1 : 2;
	}

	/// <summary>Flat axis of a half-extent vector, or -1 when no side is thin enough to be a plate.</summary>
	public static int ResolveThinAxis( Vector3 half )
	{
		var thin = 0;
		if ( half.y < half.x ) thin = 1;
		if ( half.z < (thin == 1 ? half.y : half.x) ) thin = 2;

		var thinValue = thin switch { 0 => half.x, 1 => half.y, _ => half.z };
		var otherMin = thin switch
		{
			0 => Math.Min( half.y, half.z ),
			1 => Math.Min( half.x, half.z ),
			_ => Math.Min( half.x, half.y ),
		};

		// Only a genuine plate counts — needs to be well under half the next-smallest side.
		return thinValue < otherMin * 0.5f ? thin : -1;
	}

	/// <summary>Wall-like: flat on local Y, so corner snaps live on the X/Z face.</summary>
	public static bool IsThinOnY( string pieceId ) => GetThinAxis( pieceId ) == 1;

	/// <summary>
	/// Index of the axis a piece runs along (0=X, 1=Y, 2=Z) — the length of a beam or post.
	/// Used to place the two <see cref="BuildSnapRole.AxisStart"/> / <see cref="BuildSnapRole.AxisEnd"/>
	/// snaps, so a vertical post gets bottom/top and a horizontal beam gets its two ends.
	/// </summary>
	public static int GetLongAxis( string pieceId ) =>
		ResolveLongAxis( BuildColliderSnap.GetColliderHalfForPiece( pieceId ) );

	/// <summary>Longest axis of a half-extent vector — the run of a beam or post.</summary>
	public static int ResolveLongAxis( Vector3 half )
	{
		if ( half.z >= half.x && half.z >= half.y )
			return 2;

		return half.x >= half.y ? 0 : 1;
	}

	public static bool TryGetHalfExtents( string pieceId, out Vector3 halfExtents )
	{
		halfExtents = default;
		if ( !TryGetSizeMeters( pieceId, out var size ) )
			return false;

		halfExtents = HalfExtentsFor( size );
		return true;
	}

	public static Vector3 GetHalfExtents( string pieceId ) =>
		TryGetHalfExtents( pieceId, out var half ) ? half : FloorHalfExtents;

	public static Vector3 GetSizeMeters( string pieceId ) =>
		TryGetSizeMeters( pieceId, out var size ) ? size : FloorSizeMeters;

	public static Rotation GetPrefabLocalRotation( string pieceId )
	{
		// Hip / valley corners are already folded in the mesh — pitching them again would double-rotate.
		if ( BuildPieceFamily.IsCorner( pieceId ) )
			return Rotation.Identity;

		if ( BuildPieceFamily.IsRoof( pieceId ) )
			return RoofPrefabLocalRotation;

		if ( BuildPieceFamily.IsBeam( pieceId ) && pieceId.Contains( "45", StringComparison.OrdinalIgnoreCase ) )
			return Beam45PrefabLocalRotation;

		return Rotation.Identity;
	}

	public static float GetGroundSitHalfExtent( string pieceId ) =>
		GetGroundSitHalfExtent( pieceId, Rotation.Identity );

	/// <summary>Distance from piece center to ground contact along world up.</summary>
	public static float GetGroundSitHalfExtent( string pieceId, Rotation placementRotation )
	{
		var minZ = BuildColliderSnap.GetLowestWorldZOffset( pieceId, placementRotation );
		return Math.Max( 0f, -minZ ) + SurfaceContactBias;
	}

	/// <summary>
	/// Corners within this many units of the lowest count as ground contact — a whole plate
	/// thickness plus a unit of slack, so a pitched plate's low edge keeps both its corner rows.
	/// </summary>
	static float GroundContactCornerTolerance => SnapThinHalfUnits * 2f + 1f;

	/// <summary>
	/// XY offset from the piece origin to the centroid of its ground-contact corners — the lowest
	/// corners of the solid in the snap frame (yaw × kit quarter-turn × baked pitch). Zero for
	/// axis-aligned pieces, whose contact sits under the origin; for pitched roofs and 45° beams
	/// it names the low edge / low tip, i.e. the part that actually rests on the ground. Free
	/// placement holds the ghost by this point so the contact spot rides the crosshair instead of
	/// the piece hanging a meter to one side of it.
	/// </summary>
	public static Vector3 GetGroundContactOffsetXY( string pieceId, Rotation placementRotation )
	{
		var half = BuildColliderSnap.GetColliderHalfForPiece( pieceId );

		// Hip / valley corners fill a full module cube in the size table, so box corners see no
		// tilt — their real resting points are the authored fold vertices (a valley rests on its
		// single low gutter vertex, a hip on its low ring). Same source and composition
		// GetLowestWorldZOffset uses, so the hold point and the ground-sit height always agree.
		if ( BuildSnapLayout.GetKind( pieceId ) == BuildSnapLayoutKind.FoldedRoofCorners )
		{
			var roles = BuildSnapLayout.GetRoles( pieceId );
			var fullRot = BuildColliderSnap.GetSnapFrame( pieceId, placementRotation );
			var foldOffsets = new Vector3[roles.Count];
			for ( var i = 0; i < roles.Count; i++ )
				foldOffsets[i] = BuildColliderSnap.GetCornerSnapWorldOffset( pieceId, roles[i], fullRot, Vector3.One, half );

			return ContactCentroidXY( foldOffsets );
		}

		var rotation = BuildColliderSnap.GetSnapFrame( pieceId, placementRotation );
		var solidCenter = GetSolidCenterLocal( pieceId );
		var offsets = new Vector3[8];
		var index = 0;
		for ( var xi = -1; xi <= 1; xi += 2 )
		for ( var yi = -1; yi <= 1; yi += 2 )
		for ( var zi = -1; zi <= 1; zi += 2 )
			offsets[index++] = rotation * (solidCenter + new Vector3( xi * half.x, yi * half.y, zi * half.z ));

		return ContactCentroidXY( offsets );
	}

	/// <summary>XY centroid of the lowest offsets (within the contact tolerance of the minimum).</summary>
	static Vector3 ContactCentroidXY( Vector3[] offsets )
	{
		var minZ = float.MaxValue;
		foreach ( var offset in offsets )
			minZ = Math.Min( minZ, offset.z );

		var sum = Vector3.Zero;
		var count = 0;
		foreach ( var offset in offsets )
		{
			if ( offset.z > minZ + GroundContactCornerTolerance )
				continue;

			sum += offset;
			count++;
		}

		if ( count == 0 )
			return Vector3.Zero;

		var centroid = sum / count;
		return new Vector3( centroid.x, centroid.y, 0f );
	}

	public static Vector3 RotateLocalOffset( Rotation rotation, Vector3 local ) => rotation * local;

	/// <summary>Root transform scale — always 1; sizing lives on the box collider.</summary>
	public static Vector3 GetPieceLocalScale( string pieceId ) => Vector3.One;

	/// <summary>BoxCollider.Scale per axis: the piece's meters × <see cref="UnitsPerMeter"/>, table frame.</summary>
	public static Vector3 GetColliderScale( string pieceId ) =>
		GetSizeMeters( pieceId ) * UnitsPerMeter;

	/// <summary>Collider-local half extents (same space as snap corner math).</summary>
	public static Vector3 GetColliderHalfLocal( string pieceId ) =>
		GetColliderScale( pieceId ) * 0.5f;

	/// <summary>
	/// Pieces whose origin is the middle of their base, not the middle of their box (Mark 2026-12-19: "The origin of the
	/// standing torch should be the bottom of it"). Their model is authored standing on z = 0, and their solid is the same
	/// table box lifted by its half height (<see cref="GetSolidCenterLocal"/>). Every other piece stays origin-centred.
	/// </summary>
	[Sandbox.SkipHotload]
	static readonly HashSet<string> BaseOriginPieces = new( StringComparer.OrdinalIgnoreCase )
	{
		"furniture_standing_torch",
	};

	public static bool HasBaseOrigin( string pieceId ) =>
		!string.IsNullOrWhiteSpace( pieceId ) && BaseOriginPieces.Contains( pieceId );

	/// <summary>
	/// Where the middle of the piece's solid box sits from its origin, in the snap frame (the same frame as the half
	/// extents): zero for origin-centred pieces, straight up by the half height for a <see cref="HasBaseOrigin"/> piece.
	/// The kit quarter turn is a yaw, so this offset is the same in the frame the mesh occupies.
	/// </summary>
	public static Vector3 GetSolidCenterLocal( string pieceId ) =>
		HasBaseOrigin( pieceId )
			? new Vector3( 0f, 0f, BuildColliderSnap.GetColliderHalfForPiece( pieceId ).z )
			: Vector3.Zero;
}
