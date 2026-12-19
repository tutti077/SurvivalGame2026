using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Solid size matches <see cref="BuildPieceModelCache"/> — the same extents snap corners use.
/// Preview ghosts stay fully disabled (no physics thrash while aiming).
/// </summary>
static class BuildPieceCollider
{
	public static void Ensure( GameObject instance, string pieceId, bool previewGhost )
	{
		if ( instance is null || !instance.IsValid() )
			return;

		if ( previewGhost )
		{
			DisableAll( instance );
			// A vehicle ghost must not fall through the floor while you aim it.
			foreach ( var body in instance.Components.GetAll<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( body is not null )
					body.Enabled = false;
			}
			return;
		}

		if ( string.IsNullOrWhiteSpace( pieceId ) )
			return;

		// Vehicles author their own dynamic colliders on the prefab (chassis box, storage box).
		if ( instance.Components.Get<Vehicle>() is not null )
			return;

		// A piece riding a buildable deck is part of that vehicle's compound body: a Static collider
		// under a Rigidbody would stay nailed to the world while the platform flew off without it.
		var deckMounted = Vehicle.IsDeckMounted( instance );

		if ( BuildPieceVisual.UsesMeshCollision( pieceId ) && TryApplyMeshCollider( instance, pieceId, !deckMounted ) )
			return;

		// Window wall before its vmdl exists: one wall box would fill the hole in, so the frame's
		// four blocks stand in for the mesh until the Blender run.
		if ( BuildPieceFamily.IsWindow( pieceId ) )
		{
			ApplyBoxBlocks( instance, BuildModuleDimensions.WindowFrameBlocks, !deckMounted );
			return;
		}

		// Same extents the snap corners use, turned into the frame the mesh occupies, so the solid
		// and the seams can never disagree.
		var size = BuildColliderSnap.GetColliderSizeInMeshFrame( pieceId );

		// One solid: box sized to the same bounds as snaps. Prefer this over ModelCollider so
		// empty PhysicsShapeList vmdls still block, and we never fight a second shape.
		foreach ( var col in instance.Components.GetAll<ModelCollider>( FindMode.EverythingInSelf ) )
		{
			if ( col is not null )
				col.Enabled = false;
		}

		var box = instance.Components.Get<BoxCollider>() ?? instance.Components.Create<BoxCollider>();
		// Origin-centred like the snap corners — see BuildColliderSnap.GetCornerSnapLocal; a base-origin piece (the
		// standing torch) stands its box on the origin instead (BuildModuleDimensions.GetSolidCenterLocal).
		box.Center = BuildModuleDimensions.GetSolidCenterLocal( pieceId );
		box.Scale = size;
		box.Static = !deckMounted;
		box.IsTrigger = false;
		box.Enabled = true;
	}

	/// <summary>
	/// Solid straight from the vmdl for pieces a box cannot describe (see
	/// <see cref="BuildPieceVisual.UsesMeshCollision"/>). The pitched roof plane and the folded hip /
	/// valley corners carry their shape in the mesh, so the mesh is the only honest solid: a box on
	/// the yaw-only root stays flat under a leaning roof, and fills a corner's open underside.
	/// Returns false when the model has no usable physics geometry so the caller keeps the box.
	/// </summary>
	static bool TryApplyMeshCollider( GameObject instance, string pieceId, bool isStatic )
	{
		// All three roof vmdls declare PhysicsMeshFromRender; a model that ever loses it falls back to the box.
		if ( !BuildPieceModelCache.TryGetModel( pieceId, out var model ) )
			return false;

		foreach ( var box in instance.Components.GetAll<BoxCollider>( FindMode.EverythingInSelf ) )
		{
			if ( box is not null )
				box.Enabled = false;
		}

		var mesh = instance.Components.Get<ModelCollider>() ?? instance.Components.Create<ModelCollider>();
		mesh.Model = model;
		mesh.Static = isStatic;
		mesh.IsTrigger = false;
		mesh.Enabled = true;
		return true;
	}

	/// <summary>
	/// One root <see cref="BoxCollider"/> per block (centre, size in the mesh frame, final units),
	/// reusing the boxes already there so a second call only re-lays them out. Extra boxes and any
	/// mesh collider are switched off. Children (a door leaf, the shutters) are left alone.
	/// </summary>
	static void ApplyBoxBlocks( GameObject instance, IReadOnlyList<(Vector3 Center, Vector3 Size)> blocks, bool isStatic )
	{
		foreach ( var col in instance.Components.GetAll<ModelCollider>( FindMode.EverythingInSelf ) )
		{
			if ( col is not null )
				col.Enabled = false;
		}

		var boxes = new List<BoxCollider>();
		foreach ( var existing in instance.Components.GetAll<BoxCollider>( FindMode.EverythingInSelf ) )
		{
			if ( existing is not null )
				boxes.Add( existing );
		}

		while ( boxes.Count < blocks.Count )
			boxes.Add( instance.Components.Create<BoxCollider>() );

		for ( var i = 0; i < boxes.Count; i++ )
		{
			var box = boxes[i];
			if ( i >= blocks.Count )
			{
				box.Enabled = false;
				continue;
			}

			box.Center = blocks[i].Center;
			box.Scale = blocks[i].Size;
			box.Static = isStatic;
			box.IsTrigger = false;
			box.Enabled = true;
		}
	}

	static void DisableAll( GameObject root )
	{
		foreach ( var col in root.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( col is null )
				continue;

			col.Enabled = false;
			col.IsTrigger = true;
			col.Static = false;
		}
	}
}
