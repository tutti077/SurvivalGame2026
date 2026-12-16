using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Wires kit vmdls onto build instances at authored scale. The door leaf is not made here — it is
/// authored on the door prefab and driven by <see cref="BuildDoor"/>.
/// </summary>
static class BuildPieceVisual
{
	public const string VisualChildName = "Visual";

	public static void Ensure( GameObject instance, string pieceId )
	{
		if ( instance is null || !instance.IsValid() || string.IsNullOrWhiteSpace( pieceId ) )
			return;

		if ( !TryGetModelPath( pieceId, out var modelPath ) )
			return;

		var model = Model.Load( modelPath );
		var visualRotation = Rotation.Identity;
		if ( model is null || !model.IsValid() || model.IsError )
		{
			if ( !TryGetStandInModel( pieceId, out model, out visualRotation ) )
				return;
		}

		RemoveDevBoxRenderer( instance );

		var rootRenderer = instance.Components.Get<ModelRenderer>();
		if ( rootRenderer is not null )
			rootRenderer.Destroy();

		var visual = FindOrCreateChild( instance, VisualChildName );
		visual.LocalPosition = Vector3.Zero;
		visual.LocalScale = Vector3.One;
		visual.LocalRotation = visualRotation;

		var renderer = visual.Components.Get<ModelRenderer>() ?? visual.Components.Create<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.On;
		ApplyCatalogTint( renderer, pieceId );
	}

	public static bool TryGetModelPath( string pieceId, out string path )
	{
		path = string.Empty;
		if ( string.IsNullOrWhiteSpace( pieceId ) || !pieceId.StartsWith( "build_wood_", StringComparison.OrdinalIgnoreCase ) )
			return false;

		path = $"models/building/{pieceId.ToLowerInvariant()}.vmdl";
		return true;
	}

	/// <summary>
	/// Pieces that are another piece's mesh turned over, mapped to that piece. The upside-down
	/// gables (2026-12-16) get their own vmdls from create_build_kit.py + split_build_kit.py on
	/// Mark's PC; until those exist the plain gable is drawn flipped top-to-bottom, which is the
	/// same outline. Half a turn about the piece's long horizontal axis — root +Y, since the kit
	/// mesh lies a quarter turn from the size table (<see cref="BuildColliderSnap.KitMeshYaw"/>) —
	/// keeps the tall side where it is and drops the cut corner to the bottom; the cross beams end
	/// up on the other face, which is fine for a stand-in.
	/// </summary>
	static readonly System.Collections.Generic.Dictionary<string, string> FlippedStandIns =
		new( StringComparer.OrdinalIgnoreCase )
		{
			["build_wood_45wallLeftInverted"] = "build_wood_45wallLeft",
			["build_wood_45wallRightInverted"] = "build_wood_45wallRight",
		};

	/// <summary>A drawable model for a piece whose own vmdl is not there yet (see <see cref="FlippedStandIns"/>).</summary>
	static bool TryGetStandInModel( string pieceId, out Model model, out Rotation localRotation )
	{
		model = null;
		localRotation = Rotation.Identity;
		if ( !FlippedStandIns.TryGetValue( pieceId, out var sourceId ) || !TryGetModelPath( sourceId, out var sourcePath ) )
			return false;

		model = Model.Load( sourcePath );
		if ( model is null || !model.IsValid() || model.IsError )
			return false;

		localRotation = Rotation.FromAxis( Vector3.Left, 180f );
		return true;
	}

	/// <summary>
	/// Pieces whose solid is not an axis-aligned box in the root frame, so a <see cref="BoxCollider"/>
	/// cannot describe them:
	/// <list type="bullet">
	/// <item>the pitched plane roof — the mesh is pre-pitched and the root is yaw-only, so a box
	/// stays flat while the roof leans;</item>
	/// <item>the hip / valley corners — folded shells that a full module cube fills in solid;</item>
	/// <item>stairs — a box is a ramp-shaped hole filled in, so you collide with the flight as one
	/// block and cannot walk up the steps. The treads are in the mesh, so the mesh is the solid;</item>
	/// <item>triangles — the gable walls and the triangle floor. A box fills in the half the
	/// hypotenuse cuts away, so a 45° gable tucked under a roof stands proud of the slope and stops
	/// you walking off it.</item>
	/// <item>the door — the frame is two jambs and a header around a hole. A module box fills the
	/// doorway in, which turns the piece back into a wall; the mesh keeps the opening. The leaf is
	/// its own keyframed box on the hinge child (see <see cref="BuildDoor"/>).</item>
	/// </list>
	/// All of these vmdls declare PhysicsMeshFromRender, which is what gets used.
	/// </summary>
	public static bool UsesMeshCollision( string pieceId ) =>
		BuildPieceFamily.IsRoof( pieceId )
		|| BuildPieceFamily.IsStairs( pieceId )
		|| BuildPieceFamily.IsDoor( pieceId )
		|| BuildSnapLayout.GetKind( pieceId ) == BuildSnapLayoutKind.TriangleCorners;

	/// <summary>Pitch is baked into the FBX — root stays yaw-only; snap math adds prefab pitch.</summary>
	public static bool UsesBakedMeshRotation( string pieceId ) =>
		( BuildPieceFamily.IsRoof( pieceId ) && !BuildPieceFamily.IsCorner( pieceId ) )
		|| ( BuildPieceFamily.IsBeam( pieceId ) && pieceId.Contains( "45", StringComparison.OrdinalIgnoreCase ) );

	static void RemoveDevBoxRenderer( GameObject instance )
	{
		var rootRenderer = instance.Components.Get<ModelRenderer>();
		if ( rootRenderer is null || !rootRenderer.IsValid() )
			return;

		var resourcePath = rootRenderer.Model?.ResourcePath ?? string.Empty;
		if ( resourcePath.Contains( "dev/box", StringComparison.OrdinalIgnoreCase ) )
			rootRenderer.Destroy();
	}

	static GameObject FindOrCreateChild( GameObject parent, string name )
	{
		foreach ( var child in parent.Children )
		{
			if ( child.IsValid() && child.Name == name )
				return child;
		}

		var go = new GameObject( true, name );
		go.Parent = parent;
		return go;
	}

	internal static void ApplyCatalogTint( ModelRenderer renderer, string pieceId )
	{
		if ( !BuildPieceCatalog.TryGet( pieceId, out var data ) )
			return;

		renderer.Tint = BuildPieceCatalog.ParseFallbackColor( data.FallbackColor );
	}
}
