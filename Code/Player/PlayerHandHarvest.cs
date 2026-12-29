using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Local pawn: hand harvest on <see cref="ResourceItemDefinition"/> within range while looking at it.
/// Press <see cref="HandHarvestInputAction"/> (default E) while the harvest prompt is shown; the yield drops to the ground.
/// World drops magnetize toward the pawn in range, then pick up on contact — run by the host for every pawn,
/// so a client's pawn vacuums too (the drop's synced transform shows the flight).
/// A drop in view within <see cref="DropPickupReachMeters"/> is focused too (<see cref="FocusedDrop"/>): the same key
/// picks it up at once, with no ground delay (Mark 2026-12-02). Settled drops have no collider, so focus is the registry
/// drop nearest the view ray, never a trace; the host re-checks reach once.
/// </summary>
[Title( "Player Hand Harvest" )]
public sealed class PlayerHandHarvest : Component
{
	[Property, Group( "Input" )]
	public string HandHarvestInputAction { get; set; } = "HandHarvest";

	[Property, Group( "Interaction" ), Title( "Look Cone (degrees)" )]
	public float LookConeDegrees { get; set; } = 18f;

	[Property, Group( "Interaction" ), Title( "Pawn Eye Height" )]
	public float PawnEyeHeight { get; set; } = 64f;

	[Property, Group( "Interaction" ), Title( "Focus Scan Interval (seconds)" )]
	public float FocusScanIntervalSeconds { get; set; } = 0.2f;

	[Property, Group( "World Pickup" ), Title( "Magnet Attract Radius (meters)" )]
	public float MagnetAttractRadiusMeters { get; set; } = 2.5f;

	[Property, Group( "World Pickup" ), Title( "Magnet Contact Radius (meters)" )]
	public float MagnetContactRadiusMeters { get; set; } = 0.4f;

	[Property, Group( "World Pickup" ), Title( "Magnet Speed (m/s)" )]
	public float MagnetSpeedMetersPerSecond { get; set; } = 10f;

	[Property, Group( "World Pickup" ), Title( "Magnet Aim Height (meters)" )]
	public float MagnetAimHeightMeters { get; set; } = 0.85f;

	/// <summary>How far from the pawn a looked-at drop can be picked up with the harvest key.</summary>
	[Property, Group( "World Pickup" ), Title( "Look Pickup Reach (meters)" )]
	public float DropPickupReachMeters { get; set; } = 3f;

	[Property, Group( "Debug" )]
	public bool LogHandHarvest { get; set; }

	public ResourceItemDefinition FocusedNode { get; private set; }

	/// <summary>A world drop under the crosshair within reach (wins over <see cref="FocusedNode"/> unless the node is nearer the view ray).</summary>
	public WorldDroppedResource FocusedDrop { get; private set; }

	/// <summary>Prompt text for <see cref="FocusedDrop"/>: "Pick up Stone" / "Pick up Stone (x4)".</summary>
	public string FocusedDropPromptText
	{
		get
		{
			var drop = FocusedDrop;
			if ( drop is null || !drop.IsValid() )
				return string.Empty;

			var name = ResourceCatalog.Resolve( drop.ResourceId ).DisplayName;
			return drop.StackCount > 1 ? $"Pick up {name} (x{drop.StackCount})" : $"Pick up {name}";
		}
	}

	/// <summary>Fires when <see cref="FocusedNode"/> or <see cref="FocusedDrop"/> changes (including to null).</summary>
	public event Action FocusedNodeChanged;

	PlayerVitals _vitals;
	double _nextFocusScanAt;
	readonly List<(string ResourceId, int Amount)> _capacityScratch = new();

	protected override void OnStart()
	{
		base.OnStart();
		_vitals = Components.Get<PlayerVitals>();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		// Loot magnet is a background behavior — keep it running even while the menu is open.
		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			TickWorldDropMagnet();

		if ( _vitals is null )
			_vitals = Components.Get<PlayerVitals>();

		if ( _vitals is null || !_vitals.IsLocalInputOwnedPawn() )
		{
			ClearFocus();
			return;
		}

		var menu = Components.Get<PlayerGameMenuController>();
		if ( menu is not null && menu.IsMenuOpen )
		{
			ClearFocus();
			return;
		}

		// Build Q/E snap cycle owns E while the hammer preview is up; farming owns it over a sow spot / ready plant.
		if ( IsBuildHammerPreviewing() || FarmingOwnsUseKey() )
		{
			ClearFocus();
			return;
		}

		if ( Time.NowDouble >= _nextFocusScanAt )
			UpdateFocusedNode();

		if ( !GameInput.Pressed( HandHarvestInputAction ) )
			return;

		// E from a vehicle seat is "get out", not "pick".
		if ( Components.Get<PlayerMovement>() is { IsSeated: true } )
			return;

		if ( FocusedDrop is not null )
		{
			RequestDropPickup( FocusedDrop );
			return;
		}

		if ( FocusedNode is null )
		{
			if ( LogHandHarvest )
				Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: {HandHarvestInputAction} pressed with no harvest target in view/range." );
			return;
		}

		RequestHandHarvest( FocusedNode );
	}

	bool IsBuildHammerPreviewing()
	{
		var hammer = Components.Get<PlayerEquipment>()?.GetActiveTool<ToolBuildHammer>();
		return hammer is not null && hammer.IsPreviewingPlacePiece;
	}

	bool FarmingOwnsUseKey()
	{
		var farming = Components.Get<PlayerFarming>();
		return farming is not null && farming.OwnsUseKey;
	}

	/// <summary>Host: pull ready drops in range toward this pawn and bank them on contact.</summary>
	void TickWorldDropMagnet()
	{
		var inventory = Components.Get<PlayerInventory>();
		if ( inventory is null )
			return;

		// Overweight (carry weight limit on, Mark 2026-12-15): no walk-over pickup; E on a drop still takes it.
		if ( Components.Get<PlayerMovement>() is { IsOverweight: true } )
			return;

		var attractRadius = TerrainWorldUnits.MetersToEngine( Math.Max( 0.25f, MagnetAttractRadiusMeters ) );
		var contactRadius = TerrainWorldUnits.MetersToEngine( Math.Max( 0.05f, MagnetContactRadiusMeters ) );
		contactRadius = Math.Min( contactRadius, attractRadius );

		var speed = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, MagnetSpeedMetersPerSecond ) );
		var aim = GameObject.WorldPosition
		          + Vector3.Up * TerrainWorldUnits.MetersToEngine( Math.Max( 0.1f, MagnetAimHeightMeters ) );
		var maxStep = speed * Time.Delta;

		foreach ( var candidate in WorldDroppedResourceRegistry.Drops )
		{
			if ( candidate is null || !candidate.IsAvailable )
				continue;

			// Distance first: the fit check walks the bag and hotbar, and every drop in the world paid it every frame.
			var pos = candidate.GameObject.WorldPosition;
			var dist = Vector3.DistanceBetween( aim, pos );
			if ( dist > attractRadius )
				continue;

			if ( !candidate.CanPickupInto( inventory ) )
				continue;

			if ( dist <= contactRadius )
			{
				if ( !candidate.TryPickup( inventory ) && LogHandHarvest )
					Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: world pickup rejected — inventory full or blocked." );
				continue;
			}

			candidate.AttractToward( aim, maxStep, attractRadius );
		}
	}

	void UpdateFocusedNode()
	{
		var interval = Math.Max( 0.05, FocusScanIntervalSeconds );
		_nextFocusScanAt = Time.NowDouble + interval;

		var cam = ResolveViewCamera();
		if ( !cam.IsValid() )
		{
			ClearFocus();
			return;
		}

		var viewPos = cam.WorldPosition;
		var look = cam.WorldRotation.Forward.Normal;
		if ( look.LengthSquared < 1e-8f )
		{
			ClearFocus();
			return;
		}

		UpdateFocusedHarvestNode( viewPos, look );

		// A drop wins unless the harvest node sits nearer the middle of the view.
		var drop = FindFocusedDrop( viewPos, look, out var dropDot );
		if ( drop is not null && FocusedNode is not null
		     && Vector3.Dot( look, (FocusedNode.GameObject.WorldPosition - viewPos).Normal ) > dropDot )
			drop = null;

		SetFocusedDrop( drop );
	}

	void UpdateFocusedHarvestNode( Vector3 viewPos, Vector3 look )
	{
		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
		{
			SetFocusedNode( null );
			return;
		}

		if ( TryFindFocusedNodeFromRay( scene, viewPos, look, out var rayNode ) )
		{
			SetFocusedNode( rayNode );
			return;
		}

		ResourceItemDefinition best = null;
		var bestDist = float.MaxValue;

		foreach ( var candidate in ResourceHarvestRegistry.Nodes )
		{
			if ( candidate is null || !candidate.GameObject.IsValid() )
				continue;

			if ( !HandHarvestTargeting.PassesQuickFocusCheck( candidate, GameObject, viewPos, look, LookConeDegrees ) )
				continue;

			if ( !HandHarvestTargeting.TryValidateFocus( candidate, GameObject, viewPos, look, LookConeDegrees, PawnEyeHeight, out _ ) )
				continue;

			if ( !CanReceiveHarvestYield( candidate ) )
				continue;

			var dist = Vector3.DistanceBetween( GameObject.WorldPosition, candidate.GameObject.WorldPosition );
			if ( dist >= bestDist )
				continue;

			best = candidate;
			bestDist = dist;
		}

		SetFocusedNode( best );
	}

	void SetFocusedNode( ResourceItemDefinition node )
	{
		if ( FocusedNode == node )
			return;

		FocusedNode = node;
		FocusedNodeChanged?.Invoke();
	}

	void SetFocusedDrop( WorldDroppedResource drop )
	{
		if ( FocusedDrop == drop )
			return;

		FocusedDrop = drop;
		FocusedNodeChanged?.Invoke();
	}

	void ClearFocus()
	{
		SetFocusedNode( null );
		SetFocusedDrop( null );
	}

	/// <summary>Client focus: the available drop within reach nearest the view ray, inside the look cone (registry, no trace).</summary>
	WorldDroppedResource FindFocusedDrop( Vector3 viewPos, Vector3 look, out float bestDot )
	{
		bestDot = MathF.Cos( Math.Clamp( LookConeDegrees, 1f, 89f ) * MathF.PI / 180f );
		var inventory = Components.Get<PlayerInventory>();
		if ( inventory is null )
			return null;

		var reach = DropPickupReachUnits;
		var pawnPos = GameObject.WorldPosition;
		WorldDroppedResource best = null;
		foreach ( var drop in WorldDroppedResourceRegistry.Drops )
		{
			if ( drop is null || !drop.IsAvailable )
				continue;

			var pos = drop.GameObject.WorldPosition;
			if ( !InDropReach( pawnPos, pos, reach ) )
				continue;

			var to = pos - viewPos;
			if ( to.LengthSquared < 1e-6f )
				continue;

			var dot = Vector3.Dot( look, to.Normal );
			if ( dot <= bestDot || !drop.CanTakeByHandInto( inventory ) )
				continue;

			best = drop;
			bestDot = dot;
		}

		return best;
	}

	float DropPickupReachUnits => TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, DropPickupReachMeters ) );

	/// <summary>Reach is measured from the pawn's middle, so a drop at the feet and one at chest height both count.</summary>
	bool InDropReach( Vector3 pawnPos, Vector3 dropPos, float reach ) =>
		Vector3.DistanceBetween( pawnPos + Vector3.Up * (PawnEyeHeight * 0.5f), dropPos ) <= reach;

	void RequestDropPickup( WorldDroppedResource drop )
	{
		if ( drop is null || !drop.IsValid() )
			return;

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			HostTryPickupDrop( drop.GameObject.Id );
			return;
		}

		RpcRequestDropPickup( drop.GameObject.Id );
	}

	[Rpc.Host]
	void RpcRequestDropPickup( Guid dropObjectId )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		HostTryPickupDrop( dropObjectId );
	}

	/// <summary>
	/// Host: a look + E pickup, no ground delay. Checks reach once (with slack for the client's lag); the drop itself checks
	/// room and availability and carries wear / crafter / tier into the inventory.
	/// </summary>
	internal bool HostTryPickupDrop( Guid dropObjectId )
	{
		var inventory = Components.Get<PlayerInventory>();
		if ( inventory is null )
			return false;

		WorldDroppedResource drop = null;
		foreach ( var candidate in WorldDroppedResourceRegistry.Drops )
		{
			if ( candidate is not null && candidate.GameObject.IsValid() && candidate.GameObject.Id == dropObjectId )
			{
				drop = candidate;
				break;
			}
		}

		if ( drop is null || !InDropReach( GameObject.WorldPosition, drop.GameObject.WorldPosition, DropPickupReachUnits * 1.5f ) )
		{
			if ( LogHandHarvest )
				Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: look pickup rejected — drop gone or out of reach." );
			return false;
		}

		var dropZ = drop.GameObject.WorldPosition.z;
		var ok = drop.TryPickup( inventory, byHand: true );
		// reach for it: bend over for the ground, lean at the waist, reach up at eye level (PlayerAnimation.Actions.cs)
		if ( ok && Components.Get<PlayerAnimation>() is { } pickAnim )
			pickAnim.PlayAction( pickAnim.HarvestClipFor( dropZ ) );
		if ( !ok && LogHandHarvest )
			Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: look pickup rejected — inventory full." );
		return ok;
	}

	bool TryFindFocusedNodeFromRay( Scene scene, Vector3 eye, Vector3 dir, out ResourceItemDefinition node )
	{
		node = null;

		var end = eye + dir * 320f;
		var tr = scene.Trace.Ray( eye, end ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( !tr.Hit || tr.GameObject is null || !tr.GameObject.IsValid() )
		{
			tr = scene.Trace.Ray( eye, end ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().Run();
			if ( !tr.Hit || tr.GameObject is null || !tr.GameObject.IsValid() )
				return false;
		}

		if ( !ResourceHarvestTrace.TryFindOnHierarchy( tr.GameObject, out node ) )
			return false;

		if ( !HandHarvestTargeting.TryValidateFocus( node, GameObject, eye, dir, LookConeDegrees, PawnEyeHeight, out _ ) )
			return false;

		return CanReceiveHarvestYield( node );
	}

	bool CanReceiveHarvestYield( ResourceItemDefinition node )
	{
		if ( node is null || !node.HasAnyPossibleLoot() )
			return false;

		var inventory = Components.Get<PlayerInventory>();
		if ( inventory is null )
			return false;

		node.CollectGuaranteedCapacityNeeds( _capacityScratch );
		if ( _capacityScratch.Count > 0 )
			return inventory.CanAcceptResourceBundle( _capacityScratch );

		return true;
	}

	void RequestHandHarvest( ResourceItemDefinition node )
	{
		if ( node is null || !node.GameObject.IsValid() )
			return;

		var cam = ResolveViewCamera();
		if ( !cam.IsValid() )
			return;

		var viewPos = cam.WorldPosition;
		var look = cam.WorldRotation.Forward.Normal;
		var identity = node.Components.Get<WorldScatterIdentity>( FindMode.EverythingInSelfAndAncestors );
		var nodeKey = identity is not null && !string.IsNullOrWhiteSpace( identity.StableKey )
			? identity.StableKey
			: node.GameObject.Id.ToString();

		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
		{
			ServerTryHandHarvest( nodeKey, viewPos, look );
			return;
		}

		RpcRequestHandHarvest( nodeKey, viewPos, look );
	}

	[Rpc.Host]
	void RpcRequestHandHarvest( string nodeKey, Vector3 clientViewPos, Vector3 clientLookDir )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true, Owner: { } owner } && Rpc.Caller is { } caller
		     && !ConnectionIdentity.SameClient( caller, owner ) )
			return;

		ServerTryHandHarvest( nodeKey, clientViewPos, clientLookDir );
	}

	/// <summary>Host: extra reach (m) over a plant's hand range for a joined client's pick, to cover its pawn's lag on the host.</summary>
	const float RemoteHarvestRangeSlackMeters = 1.25f;

	/// <summary>Plant models already warned about (once each per session: sticks and pebbles would warn on every pick).</summary>
	static readonly HashSet<string> _unlistedPlantModelsWarned = new( StringComparer.OrdinalIgnoreCase );

	void ServerTryHandHarvest( string nodeKey, Vector3 viewPos, Vector3 lookDir )
	{
		if ( !TryResolveHarvestNode( nodeKey, out var node ) )
		{
			if ( LogHandHarvest )
				Log.Warning( $"[PlayerHandHarvest] {GameObject.Name}: harvest node '{nodeKey}' not found." );
			return;
		}

		// A joined client's pawn reaches the host a trip and an interpolation late: the host checked its range with 4 u
		// (10 cm) of slack, so a pick pressed while walking up to the plant - in range on the client's screen - was refused
		// with no word, and nothing dropped (Mark 2026-12-28: "John cant pick up anything when he first loaded in, when he
		// hits e to harvest they dont drop"). The same lag slack the look pickup of a drop gets (HostTryPickupDrop, x1.5).
		var rangeSlack = GameObject.IsProxy ? TerrainWorldUnits.MetersToEngine( RemoteHarvestRangeSlackMeters ) : 4f;
		if ( !HandHarvestTargeting.TryValidateFocus( node, GameObject, viewPos, lookDir, LookConeDegrees, PawnEyeHeight, out var failReason, rangeSlack ) )
		{
			if ( LogHandHarvest )
				Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: hand harvest rejected — {failReason}." );
			return;
		}

		var inventory = Components.Get<PlayerInventory>();
		if ( inventory is null )
		{
			if ( LogHandHarvest )
				Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: hand harvest rejected — no inventory." );
			return;
		}

		node.CollectGuaranteedCapacityNeeds( _capacityScratch );
		if ( _capacityScratch.Count > 0 && !inventory.CanAcceptResourceBundle( _capacityScratch ) )
		{
			if ( LogHandHarvest )
				Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: hand harvest rejected — inventory and hotbar full." );
			return;
		}

		var result = node.TryPerformHarvestTick( HarvestToolType.Hand, 0 );
		if ( result.Success )
		{
			var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
			// The plant's own model, rotation and size go with the drop, so what lands is what was standing there. The transform
			// is the renderer's object: it is the plant root on every scatter prefab today, and a child that carries its own
			// scale or turn still hands over what is drawn.
			var plant = node.GameObject.Components.Get<ModelRenderer>( FindMode.EnabledInSelfAndDescendants );
			var plantObject = plant is not null && plant.IsValid() ? plant.GameObject : node.GameObject;
			var plantModelPath = plant?.Model?.ResourcePath;
			if ( !HeldStackWorldDrop.SpawnHandPicked( scene, result.Loot, plantObject, plantModelPath ) && !string.IsNullOrWhiteSpace( plantModelPath )
			     && _unlistedPlantModelsWarned.Add( plantModelPath ) )
				Log.Warning( $"[PlayerHandHarvest] '{plantModelPath}' is not listed under any of this harvest's items in data/item_world_models.json, so the picked item drops as its catalog model and size, not as this plant." );
			EmitHarvestNoise( node );
			// reach for the plant at its own height (the middle of what is drawn)
			if ( Components.Get<PlayerAnimation>() is { } pickAnim )
				pickAnim.PlayAction( pickAnim.HarvestClipFor( plant is not null && plant.IsValid() ? plant.Bounds.Center.z : node.GameObject.WorldPosition.z ) );
		}

		if ( LogHandHarvest )
		{
			if ( result.Success )
				Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: {FormatLootLog( result.Loot )}." );
			else
				Log.Info( $"[PlayerHandHarvest] {GameObject.Name}: harvest failed — {result.FailReason}." );
		}
	}

	void EmitHarvestNoise( ResourceItemDefinition node )
	{
		if ( node is null )
			return;

		// Chop / axe nodes use the longer hear range; soft hand-only gather stays quiet for now.
		if ( node.ToolTypeRequired != HarvestToolType.Axe && !LooksLikeTree( node ) )
			return;

		EntityNoiseBus.Emit( GameObject.Scene, GameObject.WorldPosition, EntityNoiseKind.ChopTree, GameObject );
	}

	static bool LooksLikeTree( ResourceItemDefinition node )
	{
		var id = node.ResourceId ?? string.Empty;
		var name = node.DisplayName ?? string.Empty;
		return id.Contains( "tree", StringComparison.OrdinalIgnoreCase )
		       || id.Contains( "wood", StringComparison.OrdinalIgnoreCase )
		       || id.Contains( "log", StringComparison.OrdinalIgnoreCase )
		       || name.Contains( "tree", StringComparison.OrdinalIgnoreCase )
		       || name.Contains( "wood", StringComparison.OrdinalIgnoreCase );
	}

	static string FormatLootLog( HarvestLootItem[] loot )
	{
		if ( loot is null || loot.Length == 0 )
			return "no loot";

		var parts = new string[loot.Length];
		for ( var i = 0; i < loot.Length; i++ )
			parts[i] = $"+{loot[i].Amount} {loot[i].ResourceId}";

		return string.Join( ", ", parts );
	}

	bool TryResolveHarvestNode( string nodeKey, out ResourceItemDefinition node )
	{
		node = null;
		if ( string.IsNullOrWhiteSpace( nodeKey ) )
			return false;

		if ( WorldScatterIdentity.TryFindHarvestNode( nodeKey, out node ) )
			return true;

		// Offline / non-scatter nodes: fall back to Guid string match.
		if ( Guid.TryParse( nodeKey, out var nodeRootId ) )
		{
			foreach ( var n in ResourceHarvestRegistry.Nodes )
			{
				if ( n is null || !n.GameObject.IsValid() || n.GameObject.Id != nodeRootId )
					continue;

				node = n;
				return true;
			}
		}

		return false;
	}

	CameraComponent ResolveViewCamera()
	{
		for ( var go = GameObject; go.IsValid(); go = go.Parent )
		{
			var pc = go.Components.Get<PlayerController>();
			if ( pc is null )
				continue;

			var embedded = pc.Components.Get<CameraComponent>();
			if ( embedded.IsValid() )
				return embedded;
		}

		if ( TryFindFirstCameraInHierarchy( GameObject, out var cam ) && cam.IsValid() )
			return cam;

		var sceneCam = Scene?.Camera;
		return sceneCam.IsValid() ? sceneCam : default;
	}

	static bool TryFindFirstCameraInHierarchy( GameObject go, out CameraComponent cam )
	{
		cam = default;
		if ( !go.IsValid() )
			return false;

		var self = go.Components.Get<CameraComponent>();
		if ( self.IsValid() )
		{
			cam = self;
			return true;
		}

		foreach ( var ch in go.Children )
		{
			if ( TryFindFirstCameraInHierarchy( ch, out cam ) )
				return true;
		}

		return false;
	}
}
