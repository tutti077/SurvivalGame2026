using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save's bases (<see cref="WorldSave"/>, part 2): every build piece a player placed, every vehicle, what their
/// storage holds and the state of their working parts (doors, campfires, drying racks, bear traps, levers and the circuit
/// wires between them), in <c>bases.json</c>.
/// <para>
/// Only pieces marked <see cref="BuildPiece.InWorldSave"/> are written: a player's placement and a restored piece. Generated
/// pieces (camps, points of interest, dungeon and underground chests) come back from the world generator and are left out.
/// Vehicles are all written (only players make them), except a hammer preview.
/// </para>
/// <para>
/// Restore runs at the end of the world load (<c>TerrainWorldManager.FinishWorldLoad</c>), before the player spawns: vehicles
/// first (pieces on a deck are put back on that vehicle, by local transform), then pieces with their saved grounded state
/// seeded so a base whose ground chunk has not streamed in yet does not read as floating, then health, storage and parts,
/// then circuit wires remapped from the saved object ids to the new ones, then one structural solve for the lot.
/// </para>
/// </summary>
public static class WorldBaseSave
{
	public const string FileName = "bases.json";

	sealed class BasesFile
	{
		public int Version { get; set; } = 1;
		public List<VehicleRecord> Vehicles { get; set; } = new();
		public List<PieceRecord> Pieces { get; set; } = new();
	}

	sealed class TransformRecord
	{
		public float[] P { get; set; }
		public float[] R { get; set; }

		public static TransformRecord Of( Transform t ) => new()
		{
			P = new[] { t.Position.x, t.Position.y, t.Position.z },
			R = new[] { t.Rotation.x, t.Rotation.y, t.Rotation.z, t.Rotation.w },
		};

		public bool TryGet( out Transform transform )
		{
			transform = default;
			if ( P is not { Length: 3 } || R is not { Length: 4 } )
				return false;
			transform = new Transform( new Vector3( P[0], P[1], P[2] ), new Rotation( R[0], R[1], R[2], R[3] ) );
			return true;
		}
	}

	sealed class VehicleRecord
	{
		public string PieceId { get; set; }
		public TransformRecord At { get; set; }
		public float Health { get; set; }
		public float HoverMeters { get; set; }
		/// <summary>Only on a vehicle still under construction: bit i = part i of the piece's vehicleParts is built.</summary>
		public int? BuiltParts { get; set; }
		/// <summary>Only with <see cref="BuiltParts"/>: the parts whose materials were really paid (given back when the blueprint is destroyed).</summary>
		public int? PaidParts { get; set; }
		/// <summary>The ship upgrades it owns (<see cref="Vehicle.ShipUpgrades"/>, the Skiff); null when none.</summary>
		public List<string> Upgrades { get; set; }
		public List<InventorySlot> Slots { get; set; }
		public Dictionary<string, string> State { get; set; }
	}

	sealed class PieceRecord
	{
		public string PieceId { get; set; }
		/// <summary>World transform, or local to <see cref="Deck"/> when the piece rides a vehicle.</summary>
		public TransformRecord At { get; set; }
		/// <summary>Index into <see cref="BasesFile.Vehicles"/> of the vehicle this piece rides; null on the world.</summary>
		public int? Deck { get; set; }
		public bool Blueprint { get; set; }
		public float? Health { get; set; }
		public bool? Grounded { get; set; }
		public List<InventorySlot> Slots { get; set; }
		public Dictionary<string, string> State { get; set; }
		/// <summary>The circuit node's object id when saved, so wires can be remapped on restore.</summary>
		public string NodeId { get; set; }
		/// <summary>The node's wires, encoded as <see cref="CircuitLink.Encode"/> with the saved ids.</summary>
		public string Links { get; set; }
	}

	/// <summary>The world whose bases were put back this session. Until then the scene holds none of them, so nothing is written.</summary>
	static string _restoredWorld;

	/// <summary>
	/// Host / offline: write every saved piece and vehicle of the scene. Skipped (the file is left as it is) before this
	/// world's bases were restored, and while the scene is being torn down (<paramref name="sceneClosing"/>): pieces may
	/// already be gone then, and the save made just before the scene change already holds them.
	/// </summary>
	public static bool Save( string worldName, Scene scene, bool sceneClosing )
	{
		if ( sceneClosing || scene is null || !scene.IsValid() )
			return true;
		if ( !string.Equals( _restoredWorld, worldName, StringComparison.OrdinalIgnoreCase ) )
			return true;

		var file = new BasesFile();
		var vehicleIndex = new Dictionary<Vehicle, int>();

		foreach ( var vehicle in Vehicle.Registered )
		{
			if ( vehicle is null || !vehicle.IsValid() || vehicle.IsPreviewGhost || vehicle.IsBroken )
				continue;

			vehicleIndex[vehicle] = file.Vehicles.Count;
			var blueprint = vehicle.TryGetSavedConstruction( out var builtParts, out var paidParts );
			file.Vehicles.Add( new VehicleRecord
			{
				PieceId = vehicle.GameObject.Name,
				At = TransformRecord.Of( vehicle.WorldTransform ),
				Health = vehicle.Health,
				HoverMeters = vehicle.HoverTargetHeightMeters,
				BuiltParts = blueprint ? builtParts : null,
				PaidParts = blueprint ? paidParts : null,
				Upgrades = vehicle.OwnedShipUpgradeIds() is { Count: > 0 } upgrades ? upgrades : null,
				Slots = CopySlots( vehicle.GameObject ),
				State = CopyState( vehicle.GameObject ),
			} );
		}

		foreach ( var piece in scene.GetAllComponents<BuildPiece>() )
		{
			if ( piece is null || !piece.IsValid() || !piece.InWorldSave || piece.IsPreviewGhost || piece.IsBroken )
				continue;

			var record = new PieceRecord
			{
				PieceId = piece.PieceId,
				Blueprint = piece.IsBlueprint,
				Health = piece.IsDestructible ? piece.Health : null,
				Slots = CopySlots( piece.GameObject ),
				State = CopyState( piece.GameObject ),
			};

			var deck = DeckOf( piece );
			if ( deck is not null && vehicleIndex.TryGetValue( deck, out var index ) )
			{
				record.Deck = index;
				record.At = TransformRecord.Of( deck.WorldTransform.ToLocal( piece.WorldTransform ) );
			}
			else
			{
				record.At = TransformRecord.Of( piece.WorldTransform );
				if ( BuildStructuralIntegrity.TryGetGrounded( piece, out var grounded ) )
					record.Grounded = grounded;
			}

			if ( piece.Components.Get<CircuitNode>( FindMode.EverythingInSelfAndDescendants ) is { } node && node.IsValid() )
			{
				record.NodeId = node.GameObject.Id.ToString( "N" );
				var links = node.LinksEncoded;
				record.Links = string.IsNullOrEmpty( links ) ? null : links;
			}

			file.Pieces.Add( record );
		}

		return WorldSave.WriteFile( worldName, FileName, file );
	}

	/// <summary>Host / offline, end of the world load: put every saved vehicle and piece back.</summary>
	public static void HostRestore( string worldName, Scene scene )
	{
		if ( !WorldSave.IsAuthority || scene is null || !scene.IsValid() )
			return;

		_restoredWorld = worldName;
		var file = WorldSave.ReadFile<BasesFile>( worldName, FileName );
		if ( file is null )
			return;

		var vehicles = new List<Vehicle>( file.Vehicles?.Count ?? 0 );
		foreach ( var record in file.Vehicles ?? new() )
		{
			Vehicle vehicle = null;
			if ( record?.At is not null && record.At.TryGet( out var at ) )
			{
				vehicle = Vehicle.HostRestore( scene, record.PieceId, at );
				if ( vehicle is not null )
				{
					// Upgrades first: a bigger hull's extra slots must exist before the slots load, and a higher hover's height before the saved one is clamped to it.
					vehicle.HostApplySavedUpgrades( record.Upgrades );
					vehicle.HostApplySaved( record.Health, record.HoverMeters );
					if ( record.BuiltParts is int built )
						vehicle.HostApplySavedConstruction( record.PieceId, built, record.PaidParts ?? 0 );
					LoadSlots( vehicle.GameObject, record.Slots );
					LoadState( vehicle.GameObject, record.State );
				}
			}

			// Keep the index lined up with the file so a piece's Deck still points at its vehicle.
			vehicles.Add( vehicle );
		}

		var restored = new List<BuildPiece>( file.Pieces?.Count ?? 0 );
		var nodeIds = new Dictionary<Guid, Guid>();
		var wires = new List<(CircuitNode node, string links)>();
		var skipped = 0;

		foreach ( var record in file.Pieces ?? new() )
		{
			if ( record?.At is null || !record.At.TryGet( out var at ) )
			{
				skipped++;
				continue;
			}

			GameObject deck = null;
			if ( record.Deck is int index )
			{
				var vehicle = index >= 0 && index < vehicles.Count ? vehicles[index] : null;
				if ( vehicle is null || !vehicle.IsValid() )
				{
					// Its vehicle could not come back, and the local transform means nothing without it.
					skipped++;
					continue;
				}

				deck = vehicle.GameObject;
			}

			var piece = BuildAuthority.HostRestorePiece( scene, record.PieceId, at, record.Blueprint, deck );
			if ( piece is null )
			{
				skipped++;
				continue;
			}

			if ( deck is null && record.Grounded is bool grounded )
				BuildStructuralIntegrity.HostSeedGrounded( piece, grounded );
			if ( record.Health is float health )
				piece.HostRestoreHealth( health );
			LoadSlots( piece.GameObject, record.Slots );
			LoadState( piece.GameObject, record.State );

			if ( piece.Components.Get<CircuitNode>( FindMode.EverythingInSelfAndDescendants ) is { } node && node.IsValid() )
			{
				if ( Guid.TryParseExact( record.NodeId ?? string.Empty, "N", out var oldId ) )
					nodeIds[oldId] = node.GameObject.Id;
				if ( !string.IsNullOrEmpty( record.Links ) )
					wires.Add( (node, record.Links) );
			}

			restored.Add( piece );
		}

		// Wires last: every target has its new id by now. A wire to a piece that did not come back is dropped.
		var decoded = new List<CircuitLink>();
		foreach ( var (node, links) in wires )
		{
			CircuitLink.Decode( links, decoded );
			var remapped = new List<CircuitLink>( decoded.Count );
			foreach ( var link in decoded )
			{
				if ( nodeIds.TryGetValue( link.TargetId, out var newId ) )
					remapped.Add( new CircuitLink( newId, link.Cable ) );
			}

			node.HostRestoreLinks( remapped );
		}

		if ( restored.Count > 0 )
		{
			BuildSnapPlacement.InvalidatePieceCache();
			BuildStructuralIntegrity.HostResolve( scene, restored );
		}

		Log.Info( $"[WorldSave] restored {vehicles.Count( v => v is not null )} vehicles and {restored.Count} build pieces in '{worldName}'{(skipped > 0 ? $" ({skipped} could not come back, see the warnings above)" : "")}." );
	}

	/// <summary>The world scene closed: the next world restores its own bases before it saves any.</summary>
	public static void Forget() => _restoredWorld = null;

	/// <summary>The vehicle a piece rides (its nearest ancestor with a <see cref="Vehicle"/>), or null on the world.</summary>
	static Vehicle DeckOf( BuildPiece piece )
	{
		for ( var parent = piece.GameObject.Parent; parent is not null && parent.IsValid() && parent is not Scene; parent = parent.Parent )
		{
			if ( parent.Components.Get<Vehicle>() is { } vehicle && vehicle.IsValid() )
				return vehicle;
		}

		return null;
	}

	/// <summary>The storage directly on this object (a chest, a vehicle's hold); null when it has none or it is empty.</summary>
	static List<InventorySlot> CopySlots( GameObject root )
	{
		var container = ContainerOf( root );
		if ( container is null )
			return null;

		var slots = container.HostCopySlots();
		return slots.Any( s => !s.IsEmpty ) ? slots.ToList() : null;
	}

	static void LoadSlots( GameObject root, List<InventorySlot> slots )
	{
		if ( slots is null )
			return;
		ContainerOf( root )?.HostLoadSlots( slots );
	}

	/// <summary>
	/// The object's own storage (also a generated piece's, <see cref="WorldLootSave"/>). A vehicle's hold sits on the hull or a child of it; pieces riding the deck are children too,
	/// so the search stops at any child that is its own build piece.
	/// </summary>
	internal static ContainerInventory ContainerOf( GameObject root )
	{
		var own = root.Components.Get<ContainerInventory>();
		if ( own is not null && own.IsValid() )
			return own;

		foreach ( var child in root.Children )
		{
			if ( child.Components.Get<BuildPiece>() is not null )
				continue;
			var found = ContainerOf( child );
			if ( found is not null )
				return found;
		}

		return null;
	}

	/// <summary>Every <see cref="IWorldSaveState"/> part of the object (not of pieces riding it); null when none wrote anything.</summary>
	internal static Dictionary<string, string> CopyState( GameObject root )
	{
		var state = new Dictionary<string, string>( StringComparer.Ordinal );
		foreach ( var part in StateParts( root ) )
			part.HostWriteSave( state );
		return state.Count > 0 ? state : null;
	}

	internal static void LoadState( GameObject root, Dictionary<string, string> state )
	{
		if ( state is null || state.Count == 0 )
			return;
		foreach ( var part in StateParts( root ) )
			part.HostReadSave( state );
	}

	static IEnumerable<IWorldSaveState> StateParts( GameObject root )
	{
		foreach ( var component in root.Components.GetAll<Component>() )
		{
			if ( component is IWorldSaveState part )
				yield return part;
		}

		foreach ( var child in root.Children )
		{
			if ( child.Components.Get<BuildPiece>() is not null )
				continue;
			foreach ( var part in StateParts( child ) )
				yield return part;
		}
	}
}
