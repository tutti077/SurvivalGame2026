using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// A quick-grapple point (Mark 2026-12-23, playtest note: "Can we add a quick-grapple point to the 2 sides of the ship
/// right in front of the wings? If a player grapple that point it teleports them to the edge of the ship at that point and
/// does an auto-vault into the ship."). Put it on an edge a player should be able to vault over: the object sits on the
/// edge's top, its local +Y points OUT (away from where the player lands) and +Z up. A grapple whose crosshair ray passes
/// within <see cref="AimAssistMeters"/> of it snaps to it; a hook that lands on it pulls the player to
/// <see cref="HangWorld"/> (just outside and below the edge) and vaults them over onto <see cref="StandWorld"/>
/// (<c>PlayerMovement.GrappleQuick.cs</c>). Everything is in the object's own frame, so it works on a moving vehicle.
/// On the Skiff: <c>QuickGrapple_L</c> / <c>QuickGrapple_R</c> on the gunwales, carrying the eye bolt model.
/// </summary>
public sealed class QuickGrapplePoint : Component
{
	static readonly List<QuickGrapplePoint> Active = new();

	/// <summary>Every enabled point in any scene (the grapple aim filters by scene and <see cref="IsUsable"/>).</summary>
	public static IReadOnlyList<QuickGrapplePoint> All => Active;

	/// <summary>The grapple snaps to this point when the crosshair ray passes within this distance of it.</summary>
	[Property, Title( "Aim Assist (meters)" ), Range( 0.25f, 3f ), Step( 0.05f )]
	public float AimAssistMeters { get; set; } = 1f;

	/// <summary>Where the pull leaves the player's feet: this far out from the edge (local +Y) ...</summary>
	[Property, Group( "Vault" ), Title( "Hang Out (meters)" ), Range( 0.2f, 1.5f ), Step( 0.05f )]
	public float HangOutMeters { get; set; } = 0.5f;

	/// <summary>... and this far below the edge's top (hands on the edge, like the ledge grab's pull-up).</summary>
	[Property, Group( "Vault" ), Title( "Hang Down (meters)" ), Range( 0.3f, 2f ), Step( 0.05f )]
	public float HangDownMeters { get; set; } = 1.1f;

	/// <summary>
	/// Where the vault lands: this far in from the edge (local -Y) ... On the Skiff 0.55 m keeps the 0.4 m player capsule
	/// clear of the brake lever's box beside the crank.
	/// </summary>
	[Property, Group( "Vault" ), Title( "Stand In (meters)" ), Range( 0.3f, 2f ), Step( 0.05f )]
	public float StandInMeters { get; set; } = 0.55f;

	/// <summary>... on the floor this far below the edge's top (the Skiff's gunwale stands 0.18 m over its deck).</summary>
	[Property, Group( "Vault" ), Title( "Floor Below Edge (meters)" ), Range( 0f, 2f ), Step( 0.01f )]
	public float FloorBelowMeters { get; set; } = 0.18f;

	/// <summary>How far over the edge's top the feet clear it on the way in.</summary>
	[Property, Group( "Vault" ), Title( "Edge Clearance (meters)" ), Range( 0.05f, 1f ), Step( 0.05f )]
	public float EdgeClearanceMeters { get; set; } = 0.22f;

	Vehicle _vehicle;
	bool _vehicleLooked;

	protected override void OnEnabled()
	{
		if ( !Active.Contains( this ) )
			Active.Add( this );
	}

	protected override void OnDisabled() => Active.Remove( this );

	protected override void OnDestroy() => Active.Remove( this );

	/// <summary>The vehicle this point is part of, if any (cached).</summary>
	public Vehicle Vehicle
	{
		get
		{
			if ( !_vehicleLooked || (_vehicle is not null && !_vehicle.IsValid()) )
			{
				_vehicle = Components.GetInAncestorsOrSelf<Vehicle>();
				_vehicleLooked = true;
			}

			return _vehicle;
		}
	}

	/// <summary>
	/// Grapple-able right now: switched on, upright (a capsized hull has no deck to vault onto), and its vehicle built - not
	/// a blueprint, a build preview ghost or a wreck.
	/// </summary>
	public bool IsUsable
	{
		get
		{
			if ( !GameObject.IsValid() || !GameObject.Active )
				return false;

			if ( WorldRotation.Up.z < 0.5f )
				return false;

			var vehicle = Vehicle;
			return vehicle is null || !(vehicle.IsUnderConstruction || vehicle.IsPreviewGhost || vehicle.IsBroken);
		}
	}

	/// <summary>The point's name under its vehicle (or scene root), which the grapple sends to the host with the vehicle's id.</summary>
	public string PointName => GameObject.Name;

	/// <summary>The object whose id names this point on the wire: the vehicle's root, else the point's own root.</summary>
	public GameObject NetworkRoot => Vehicle?.GameObject ?? GameObject.Root;

	/// <summary>The pull's end in the point's frame (engine units): out from the edge and down.</summary>
	public Vector3 HangLocal => new(
		0f,
		TerrainWorldUnits.MetersToEngine( HangOutMeters ),
		-TerrainWorldUnits.MetersToEngine( HangDownMeters ) );

	/// <summary>The vault's corner in the point's frame: straight up from the hang until the feet clear the edge.</summary>
	public Vector3 CornerLocal => new(
		0f,
		TerrainWorldUnits.MetersToEngine( HangOutMeters ),
		TerrainWorldUnits.MetersToEngine( EdgeClearanceMeters ) );

	/// <summary>The vault's landing in the point's frame: in from the edge, on the floor.</summary>
	public Vector3 StandLocal => new(
		0f,
		-TerrainWorldUnits.MetersToEngine( StandInMeters ),
		-TerrainWorldUnits.MetersToEngine( FloorBelowMeters ) );

	public Vector3 HangWorld => WorldTransform.PointToWorld( HangLocal );

	public Vector3 StandWorld => WorldTransform.PointToWorld( StandLocal );

	/// <summary>The point under <paramref name="root"/> named <paramref name="name"/> (the host's lookup of a client's pick).</summary>
	public static QuickGrapplePoint Find( GameObject root, string name )
	{
		if ( root is null || !root.IsValid() || string.IsNullOrEmpty( name ) )
			return null;

		foreach ( var p in root.Components.GetAll<QuickGrapplePoint>( FindMode.EnabledInSelfAndDescendants ) )
		{
			if ( p.IsValid() && string.Equals( p.PointName, name, StringComparison.Ordinal ) )
				return p;
		}

		return null;
	}

	protected override void DrawGizmos()
	{
		// The aim assist reach as a cross, the vault path as two lines (hang -> over the edge -> floor).
		var r = TerrainWorldUnits.MetersToEngine( AimAssistMeters );
		Gizmo.Draw.Color = Color.Orange;
		Gizmo.Draw.Line( Vector3.Forward * -r, Vector3.Forward * r );
		Gizmo.Draw.Line( Vector3.Left * -r, Vector3.Left * r );
		Gizmo.Draw.Line( Vector3.Up * -r, Vector3.Up * r );
		Gizmo.Draw.Color = Color.Cyan;
		Gizmo.Draw.Line( HangLocal, CornerLocal );
		Gizmo.Draw.Line( CornerLocal, StandLocal );
	}
}
