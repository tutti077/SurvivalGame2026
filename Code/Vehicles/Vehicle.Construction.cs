using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Vehicle blueprints (Mark 2026-12-13: "no matter what just creates the blueprint of the vehicle. All
/// vehicles must be crafted like this"). The build hammer only lays a vehicle down as a blueprint; it then
/// stands still (<see cref="Rigidbody.MotionEnabled"/> off) until every part in the piece's
/// <c>"vehicleParts"</c> (<see cref="VehiclePartData"/>, <c>build_pieces.json</c>) is built. A part is built
/// by looking at it and pressing E: the owner sends intent, the host checks reach and order once, takes
/// that part's materials out of the bag and sets its bit in <see cref="BuiltPartsMask"/>.
///
/// The <b>scaffold</b> part (the construction supports) goes first; after it any part in any order. When
/// the last part is built the scaffold is taken away, its materials are put on the ground and the vehicle
/// becomes a normal vehicle. A blueprint that is destroyed before that drops the materials of every part
/// built so far (<see cref="HostDropConstructionMaterials"/>).
///
/// Each part's renderers and colliders live under one prefab child (<see cref="VehiclePartData.Object"/>):
/// an unbuilt part is drawn with the blueprint tint and carries the <see cref="BuildPiece.BlueprintTag"/>,
/// so players walk through it while traces still find it. The scaffold child carries
/// <see cref="ScaffoldTag"/> so a finished vehicle never shows it, however it was spawned.
/// </summary>
public sealed partial class Vehicle
{
	/// <summary>On the prefab child that is the construction supports: shown only while the vehicle is being built.</summary>
	public const string ScaffoldTag = "vehiclescaffold";

	[Property, Group( "Construction" ), Title( "Blueprint Origin Height (m)" ), Description( "Where the origin stands above the ground while the vehicle is a blueprint (on its supports). Below zero = the vehicle's normal rest height." )]
	public float ConstructionOriginHeightMeters { get; set; } = -1f;

	/// <summary>Still a blueprint: no physics, no boarding, parts are built one at a time.</summary>
	[Sync( SyncFlags.FromHost ), Change]
	public bool IsUnderConstruction { get; private set; }

	/// <summary>Bit i = part i of the piece's <c>vehicleParts</c> is built.</summary>
	[Sync( SyncFlags.FromHost ), Change]
	public int BuiltPartsMask { get; private set; }

	/// <summary>The <c>build_pieces.json</c> id this blueprint was laid down from (empty on a vehicle that was spawned whole).</summary>
	[Sync( SyncFlags.FromHost ), Change]
	public string ConstructionPieceId { get; private set; } = string.Empty;

	/// <summary>Host only: parts whose materials really left a bag (Free build pays nothing, so it gives nothing back).</summary>
	int _hostPaidPartsMask;
	List<VehiclePartData> _constructionParts;
	bool _constructionLookApplied;

	/// <summary>
	/// The parts this blueprint is built from. A vehicle piece without <c>vehicleParts</c> is one part: the
	/// whole prefab, paid for with the piece's own costs.
	/// </summary>
	public IReadOnlyList<VehiclePartData> ConstructionParts
	{
		get
		{
			if ( _constructionParts is not null )
				return _constructionParts;

			_constructionParts = new List<VehiclePartData>();
			if ( !BuildPieceCatalog.TryGet( ConstructionPieceId, out var data ) )
				return _constructionParts;

			if ( data.VehicleParts is { Count: > 0 } )
			{
				_constructionParts.AddRange( data.VehicleParts );
			}
			else
			{
				_constructionParts.Add( new VehiclePartData
				{
					Id = data.Id,
					DisplayName = data.DisplayName,
					Costs = data.Costs ?? new List<BuildPieceCost>(),
				} );
			}

			return _constructionParts;
		}
	}

	public bool IsPartBuilt( int index ) => index >= 0 && index < 31 && ( BuiltPartsMask & ( 1 << index ) ) != 0;

	int ScaffoldPartIndex()
	{
		var parts = ConstructionParts;
		for ( var i = 0; i < parts.Count; i++ )
		{
			if ( parts[i].Scaffold )
				return i;
		}

		return -1;
	}

	/// <summary>Host: turn a just-spawned vehicle into a blueprint (before it is network-spawned).</summary>
	public void HostBeginConstruction( string pieceId )
	{
		if ( !HasHostAuthority )
			return;

		_constructionParts = null;
		_hostPaidPartsMask = 0;
		ConstructionPieceId = pieceId ?? string.Empty;
		BuiltPartsMask = 0;
		IsUnderConstruction = true;
		ApplyConstructionLook();
	}

	/// <summary>
	/// The part a viewer may build when the crosshair rests on <paramref name="hitObject"/> at
	/// <paramref name="hitPosition"/>, or -1. Until the supports stand, every look at the blueprint is the
	/// supports. A trace against a body made of several colliders can report the root object, so the hit
	/// point against each unbuilt part's bounds decides when the object does not.
	/// </summary>
	public int FindBuildablePartAt( GameObject hitObject, Vector3 hitPosition )
	{
		if ( !IsUnderConstruction )
			return -1;

		var parts = ConstructionParts;
		if ( parts.Count == 0 )
			return -1;

		var scaffold = ScaffoldPartIndex();
		if ( scaffold >= 0 && !IsPartBuilt( scaffold ) )
			return scaffold;

		for ( var go = hitObject; go is not null && go.IsValid() && go != GameObject; go = go.Parent )
		{
			if ( go.Parent != GameObject )
				continue;

			for ( var i = 0; i < parts.Count; i++ )
			{
				if ( !string.IsNullOrEmpty( parts[i].Object ) && string.Equals( go.Name, parts[i].Object, StringComparison.OrdinalIgnoreCase ) )
					return IsPartBuilt( i ) ? NearestUnbuiltPart( hitPosition, 6f ) : i;
			}
		}

		return NearestUnbuiltPart( hitPosition, 10f );
	}

	int NearestUnbuiltPart( Vector3 worldPosition, float maxDistanceUnits )
	{
		var parts = ConstructionParts;
		var best = -1;
		var bestDistance = maxDistanceUnits;
		for ( var i = 0; i < parts.Count; i++ )
		{
			if ( IsPartBuilt( i ) )
				continue;

			var go = PartObject( parts[i] );
			if ( go is null || !go.IsValid() )
				continue;

			var bounds = go.GetBounds();
			var distance = Vector3.DistanceBetween( bounds.ClosestPoint( worldPosition ), worldPosition );
			if ( distance < bestDistance )
			{
				bestDistance = distance;
				best = i;
			}
		}

		return best;
	}

	GameObject PartObject( VehiclePartData part )
		=> string.IsNullOrEmpty( part.Object ) ? GameObject : FindChildByName( part.Object );

	/// <summary>Host: the builder pays for part <paramref name="index"/> and it is built. The last part finishes the vehicle.</summary>
	public bool HostTryBuildPart( GameObject builder, int index )
	{
		if ( !HasHostAuthority || IsPreviewGhost || IsBroken || !IsUnderConstruction )
			return false;

		var parts = ConstructionParts;
		if ( index < 0 || index >= parts.Count || index >= 31 || IsPartBuilt( index ) )
			return false;

		// The supports go first; after them any part.
		var scaffold = ScaffoldPartIndex();
		if ( scaffold >= 0 && scaffold != index && !IsPartBuilt( scaffold ) )
			return false;

		var part = parts[index];
		if ( !BuildSettings.FreeBuild && part.Costs is { Count: > 0 } )
		{
			if ( !BuildAuthority.HostChargeCosts( builder, part.Costs ) )
				return false;
			_hostPaidPartsMask |= 1 << index;
		}

		BuiltPartsMask |= 1 << index;

		for ( var i = 0; i < parts.Count; i++ )
		{
			if ( !IsPartBuilt( i ) )
				return true;
		}

		HostCompleteConstruction( builder );
		return true;
	}

	void HostCompleteConstruction( GameObject builder )
	{
		// The supports come down: their materials lie beside the finished vehicle.
		var scaffold = ScaffoldPartIndex();
		if ( scaffold >= 0 )
			HostDropPartMaterials( scaffold );

		_hostPaidPartsMask = 0;
		IsUnderConstruction = false;
		ApplyConstructionLook();

		if ( builder is { IsValid: true } )
		{
			builder.Components.Get<PlayerQuests>()?.HostReport( QuestEventIds.PieceBuilt, ConstructionPieceId );
			PlaytestLog.HostBuilt( builder, ConstructionPieceId );
		}
	}

	/// <summary>Host, a blueprint is destroyed before it is finished: every built part's materials go on the ground.</summary>
	void HostDropConstructionMaterials()
	{
		if ( !IsUnderConstruction )
			return;

		var parts = ConstructionParts;
		for ( var i = 0; i < parts.Count; i++ )
		{
			if ( IsPartBuilt( i ) )
				HostDropPartMaterials( i );
		}
	}

	void HostDropPartMaterials( int index )
	{
		if ( ( _hostPaidPartsMask & ( 1 << index ) ) == 0 )
			return;
		_hostPaidPartsMask &= ~( 1 << index );

		var part = ConstructionParts[index];
		if ( part.Costs is null )
			return;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var origin = WorldPosition + Vector3.Up * 24f;
		var bounds = GameObject.GetBounds();
		var ring = Math.Max( 40f, Math.Min( bounds.Size.x, bounds.Size.y ) * 0.5f );
		for ( var i = 0; i < part.Costs.Count; i++ )
		{
			var cost = part.Costs[i];
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) || cost.Amount <= 0 )
				continue;

			var left = cost.Amount;
			var maxStack = Math.Max( 1, ResourceDefinitionCatalog.GetMaxStack( cost.ResourceId ) );
			while ( left > 0 )
			{
				var count = Math.Min( left, maxStack );
				left -= count;

				var outward = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
				var offset = outward * ( ring + Sandbox.Game.Random.Float( 10f, 40f ) ) + Vector3.Up * Sandbox.Game.Random.Float( 10f, 30f );
				var drop = HeldStackWorldDrop.TrySpawnWorldDrop( scene, cost.ResourceId, count, origin + offset, GameObject );
				if ( drop is not null && drop.IsValid() )
					HeldStackWorldDrop.ApplyScatterBurst( drop, outward );
			}
		}
	}

	void OnIsUnderConstructionChanged( bool oldValue, bool newValue ) => ApplyConstructionLook();
	void OnBuiltPartsMaskChanged( int oldValue, int newValue ) => ApplyConstructionLook();

	void OnConstructionPieceIdChanged( string oldValue, string newValue )
	{
		_constructionParts = null;
		ApplyConstructionLook();
	}

	/// <summary>
	/// Every machine, on spawn and whenever the construction state changes: the body stands still while a
	/// blueprint, unbuilt parts get the blueprint tint + tag, built ones their own look, and the supports
	/// show only while the vehicle is being built.
	/// </summary>
	void ApplyConstructionLook()
	{
		if ( IsPreviewGhost )
			return;

		foreach ( var child in GameObject.Children )
		{
			if ( child.IsValid() && child.Tags.Has( ScaffoldTag ) && child.Enabled != IsUnderConstruction )
				child.Enabled = IsUnderConstruction;
		}

		// A vehicle that never was a blueprint keeps the prefab's own tints, tags and body state.
		if ( !IsUnderConstruction && !_constructionLookApplied )
			return;
		_constructionLookApplied = true;

		_body ??= Components.Get<Rigidbody>();
		if ( _body is { IsValid: true } && _body.MotionEnabled == IsUnderConstruction )
		{
			_body.MotionEnabled = !IsUnderConstruction;
			if ( !IsUnderConstruction )
				_body.Sleeping = false;
		}

		var parts = ConstructionParts;
		for ( var i = 0; i < parts.Count; i++ )
		{
			var go = PartObject( parts[i] );
			if ( go is null || !go.IsValid() )
				continue;

			var built = !IsUnderConstruction || IsPartBuilt( i );
			var tint = built ? Color.White : BuildPiece.BlueprintTint;
			foreach ( var renderer in go.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( renderer is not null && renderer.IsValid() )
					renderer.Tint = tint;
			}

			if ( built )
				go.Tags.Remove( BuildPiece.BlueprintTag );
			else
				go.Tags.Add( BuildPiece.BlueprintTag );
		}
	}

	/// <summary>Dev (<c>vehicle_build</c>): build every part for free, or one part by index.</summary>
	public void HostDevBuildParts( int index = -1 )
	{
		if ( !HasHostAuthority || !IsUnderConstruction )
			return;

		var parts = ConstructionParts;
		for ( var i = 0; i < parts.Count; i++ )
		{
			if ( index >= 0 && i != index )
				continue;
			BuiltPartsMask |= 1 << i;
		}

		for ( var i = 0; i < parts.Count; i++ )
		{
			if ( !IsPartBuilt( i ) )
				return;
		}

		HostCompleteConstruction( null );
	}

	public string DebugConstruction()
	{
		if ( !IsUnderConstruction )
			return "complete";

		var parts = ConstructionParts;
		var text = new System.Text.StringBuilder( $"blueprint '{ConstructionPieceId}':" );
		for ( var i = 0; i < parts.Count; i++ )
			text.Append( ' ' ).Append( parts[i].Id ).Append( IsPartBuilt( i ) ? "=built" : "=open" );
		return text.ToString();
	}
}
