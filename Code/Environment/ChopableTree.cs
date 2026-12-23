using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Hidden HP on a tree: melee hits (via <see cref="DamageReceiver"/>) chop it; at 0 HP the tree
/// hides and drops wood as world pickups. Requires an equipped Axe harvest tool.
/// <para>Felling (optional, <see cref="StumpModel"/> set): the first break swaps the tree to its stump
/// (choppable again for <see cref="StumpWoodMin"/>..<see cref="StumpWoodMax"/> wood) and spawns
/// <see cref="FelledLogPrefab"/> balanced on it, tipped away from the chopper. Splitting (optional,
/// <see cref="SplitPiecePrefab"/> set, used by the log): a break replaces this object with two
/// pieces offset along its long axis. Plain objects (the log halves) drop wood.</para>
/// <para>Crown fall (Mark's "type 2" tree): the break swaps the tree to its stump and releases the
/// authored crown — a child tagged <see cref="CrownTag"/>, one rigidbody whose colliders are its
/// piece children tagged <see cref="PieceTag"/> — which tips over away from the chopper
/// (<see cref="ChopFallingCrown"/>). When it lands it splits: the pieces come apart as short-lived
/// local debris (<see cref="ChopDebris"/>) and the host drops the wood there. Nothing to chop
/// afterwards but the stump. Crown and pieces are cosmetic on every peer; only the wood is networked.</para>
/// </summary>
[Title( "Chopable Tree" )]
public sealed class ChopableTree : Component
{
	[Property, Group( "Chop" ), Title( "Max Health" ), Range( 1f, 500f )]
	public float MaxHealth { get; set; } = 40f;

	[Property, Group( "Chop" ), Title( "Current Health" )]
	public float CurrentHealth { get; private set; }

	[Property, Group( "Loot" ), Title( "Wood Resource Id" )]
	public string WoodResourceId { get; set; } = "resource_woodBasic";

	[Property, Group( "Loot" ), Title( "Wood Drop Min" ), Range( 0, 50 )]
	public int WoodDropMin { get; set; } = 10;

	[Property, Group( "Loot" ), Title( "Wood Drop Max" ), Range( 1, 50 )]
	public int WoodDropMax { get; set; } = 10;

	/// <summary>Plant fiber from the leaves (Mark 2026-11-19: felling a tree drops plant fiber too), dropped once when the
	/// standing tree comes down: with the crown's wood where a crown tree lands, round the trunk for a felled elm or a
	/// sapling. The stump, logs and log halves drop none (0 on their prefabs; <see cref="BecomeStump"/> clears it).</summary>
	[Property, Group( "Loot" ), Title( "Fiber Resource Id" )]
	public string FiberResourceId { get; set; } = "resource_plantFiber";

	[Property, Group( "Loot" ), Title( "Fiber Drop Min" ), Range( 0, 50 )]
	public int FiberDropMin { get; set; }

	[Property, Group( "Loot" ), Title( "Fiber Drop Max" ), Range( 0, 50 )]
	public int FiberDropMax { get; set; }

	/// <summary>Resin (Mark 2026-12-15: "Make trees drop resin as well ... 2-3 per half. 50% chance for 1 with small tree"),
	/// rolled where this object's own wood drops: a log half or a sapling when it breaks, a crown tree's crown where it
	/// lands. <see cref="ResinRolls"/> rolls, each one coming up with <see cref="ResinChancePercent"/> and then giving
	/// <see cref="ResinDropMin"/>..<see cref="ResinDropMax"/>. Elm / redwood / fir halves 2-3 (so 4-6 a tree), the clover
	/// crown two rolls of 2-3 (it has no halves), saplings one 50 % roll of 1; 0 on trees, logs, stumps and fallen logs
	/// (set on the prefabs by their generators; <see cref="BecomeStump"/> clears it).</summary>
	[Property, Group( "Loot" ), Title( "Resin Resource Id" )]
	public string ResinResourceId { get; set; } = "resource_resin";

	[Property, Group( "Loot" ), Title( "Resin Drop Min" ), Range( 0, 20 )]
	public int ResinDropMin { get; set; }

	[Property, Group( "Loot" ), Title( "Resin Drop Max" ), Range( 0, 20 )]
	public int ResinDropMax { get; set; }

	/// <summary>Chance (0-100) that one roll drops any resin at all.</summary>
	[Property, Group( "Loot" ), Title( "Resin Chance (%)" ), Range( 0f, 100f )]
	public float ResinChancePercent { get; set; } = 100f;

	/// <summary>How many times the resin is rolled (the clover crown: 2, the same as an elm's two halves).</summary>
	[Property, Group( "Loot" ), Title( "Resin Rolls" ), Range( 0, 4 )]
	public int ResinRolls { get; set; } = 1;

	[Property, Group( "Chop" ), Title( "Require Axe" )]
	public bool RequireAxe { get; set; } = true;

	[Property, Group( "Felling" ), Title( "Stump Model" )]
	public Model StumpModel { get; set; }

	[Property, Group( "Felling" ), Title( "Stump Top (m)" ), Range( 0f, 3f )]
	public float StumpTopMeters { get; set; } = 0.8f;

	[Property, Group( "Felling" ), Title( "Felled Log Prefab" )]
	public string FelledLogPrefab { get; set; }

	[Property, Group( "Felling" ), Title( "Stump Health" ), Range( 1f, 500f )]
	public float StumpHealth { get; set; } = 12f;

	[Property, Group( "Felling" ), Title( "Stump Wood Min" ), Range( 0, 50 )]
	public int StumpWoodMin { get; set; } = 3;

	[Property, Group( "Felling" ), Title( "Stump Wood Max" ), Range( 0, 50 )]
	public int StumpWoodMax { get; set; } = 4;

	/// <summary>Speed given to the log's top as it is felled; gravity does the rest. Low = a heavy log that hangs a moment before it goes (Mark: 1.5 tipped like it was weightless).</summary>
	[Property, Group( "Felling" ), Title( "Tip Speed (m/s)" ), Range( 0f, 5f )]
	public float FellTipSpeedMeters { get; set; } = 0.3f;

	[Property, Group( "Split" ), Title( "Split Piece Prefab" )]
	public string SplitPiecePrefab { get; set; }

	[Property, Group( "Split" ), Title( "Split Piece Offset (m)" ), Range( 0f, 10f )]
	public float SplitPieceOffsetMeters { get; set; } = 2f;

	/// <summary>Where the split happens, measured from this object's origin along its up axis: a log whose origin is its bottom point splits at half its length, so the pieces land exactly where the log lay (Mark: the halves used to teleport 2 m).</summary>
	[Property, Group( "Split" ), Title( "Split Centre (m from origin)" ), Range( 0f, 20f )]
	public float SplitCenterOffsetMeters { get; set; }

	/// <summary>The child carrying this tag is the crown: authored disabled, with its renderer and rigidbody.</summary>
	public const string CrownTag = "chop_crown";

	/// <summary>Crown children carrying this tag are the pieces: their colliders are the crown's while it falls; their renderer is authored off.</summary>
	public const string PieceTag = "chop_piece";

	/// <summary>Where the felling push lands on the crown, above its origin. Higher = less speed needed, slower lean.</summary>
	/// <summary>The released crown (a type 2 tree) that falls through an AI entity at <see cref="CrushMinSpeedMeters"/> or
	/// faster deals this and ragdolls it (Mark 2026-12-02, T-029: "hit by really heavy objects (tree falling on them)").
	/// Default: a heavy hit. A felled log carries its own <see cref="FallingCrush"/> (on the log prefab).</summary>
	[Property, Group( "Crush" ), Title( "Crush Damage" ), Range( 0f, 500f )]
	public float CrushDamage { get; set; } = 60f;

	[Property, Group( "Crush" ), Title( "Crush Min Speed (m/s)" ), Range( 0f, 20f )]
	public float CrushMinSpeedMeters { get; set; } = 3f;

	[Property, Group( "Crown" ), Title( "Crown Push Height (m)" ), Range( 0.5f, 20f )]
	public float CrownPushHeightMeters { get; set; } = 3f;

	[Property, Group( "Crown" ), Title( "Crown Split Lean (°)" ), Range( 10f, 90f )]
	public float CrownSplitTiltDegrees { get; set; } = 60f;

	/// <summary>Extra push the pieces get when the crown splits, on top of the crown's own motion. Small: they come apart, not fly.</summary>
	[Property, Group( "Crown" ), Title( "Piece Scatter (m/s)" ), Range( 0f, 10f )]
	public float PieceScatterMeters { get; set; } = 1f;

	/// <summary>How long a split piece stays before it is removed — the pieces leave, the wood stays.</summary>
	[Property, Group( "Crown" ), Title( "Piece Lifetime (s)" ), Range( 0.2f, 20f )]
	public float PieceLifetimeSeconds { get; set; } = 3f;

	[Property, Group( "Debug" )]
	public bool LogChop { get; set; }

	/// <summary>Presentation stages broadcast to peers: standing tree, stump, gone.</summary>
	public const int StageStump = 1;
	public const int StageGone = 2;

	bool _broken;
	bool _isStump;
	bool _crownReleased;
	Component _crownFellerComponent;
	int _crownWood;
	int _crownFiber;
	int _crownResin;
	/// <summary>Host: who felled the crown — the quest report waits for the crown to land and become wood.</summary>
	PlayerQuests _crownFeller;
	GameObject _crown;
	readonly List<GameObject> _pieces = new();

	bool CanFell => StumpModel is not null && !_isStump;

	bool CanFellCrown => _crown is { IsValid: true } && !_crownReleased && !_isStump;

	public bool IsBroken => _broken;

	/// <summary>A whole standing tree: not felled to a stump, its crown not released, not broken (a planted tree's save, <see cref="PlantedTree"/>).</summary>
	public bool IsStanding => !_broken && !_isStump && !_crownReleased;

	bool IsHostAuthority =>
		!Networking.IsActive || Networking.IsHost;

	protected override void OnStart()
	{
		base.OnStart();
		if ( CurrentHealth <= 0f || CurrentHealth > MaxHealth )
			CurrentHealth = Math.Max( 1f, MaxHealth );

		// Authored once on the prefab; cached once here.
		foreach ( var child in GameObject.Children )
		{
			if ( !child.IsValid() || !child.Tags.Has( CrownTag ) )
				continue;

			_crown = child;
			foreach ( var piece in child.Children )
			{
				if ( piece.IsValid() && piece.Tags.Has( PieceTag ) )
					_pieces.Add( piece );
			}

			break;
		}
	}

	/// <summary>Host: apply chop damage from a melee hit. Returns HP removed.</summary>
	public float ApplyChopDamage( float amount, Component attacker )
	{
		if ( !IsHostAuthority || _broken || amount <= 0f )
			return 0f;

		// Physics / impact also hits <see cref="IDamageable"/> — only melee may chop.
		if ( attacker is not PlayerCombat )
			return 0f;

		if ( RequireAxe && !AttackerHasAxe( attacker ) )
		{
			if ( LogChop )
				Log.Info( $"[ChopableTree] {GameObject.Name}: hit ignored — axe required." );
			return 0f;
		}

		var before = CurrentHealth;
		CurrentHealth = Math.Max( 0f, CurrentHealth - amount );
		var dealt = before - CurrentHealth;

		if ( LogChop )
			Log.Info( $"[ChopableTree] {GameObject.Name}: -{dealt:0.#} HP ({CurrentHealth:0.#}/{MaxHealth:0.#})." );

		if ( CurrentHealth <= 1e-3f )
		{
			if ( CanFellCrown )
				FellCrown( attacker );
			else if ( CanFell )
				FellToStump( attacker );
			else if ( !string.IsNullOrWhiteSpace( SplitPiecePrefab ) )
				SplitIntoPieces( attacker );
			else
				BreakAndDrop( attacker );
		}
		else if ( dealt > 0f && GameObject.IsValid() )
		{
			// An axe hit that leaves it standing (the fall / split / break above emits ChopTree).
			EntityNoiseBus.Emit( GameObject.Scene, GameObject.WorldPosition, EntityNoiseKind.Chop, NoiseIgnore( attacker ) );
		}

		return dealt;
	}

	/// <summary>Host: the ground under it was dug away (<see cref="FallenLog"/>): straight to raw wood - no axe, no chopper.</summary>
	public void HostBreakFromGround()
	{
		if ( !IsHostAuthority || _broken )
			return;
		if ( LogChop )
			Log.Info( $"[ChopableTree] {GameObject.Name}: ground dug away under it." );
		BreakAndDrop( null );
	}

	/// <summary>
	/// Host: every bit of dirt under the trunk's base was dug away (Mark 2026-12-14: "digging up a tree = removing all dirt
	/// beneath it"; <see cref="HostUprootUndermined"/>). The tree comes down the way the axe brings it down - an elm or redwood
	/// fells into its log, a clover tree drops its crown - and then its stump goes as raw wood too, so nothing is left
	/// standing over the hole. Every step is the chop path's, so the drops, the broadcast, the builds it anchored
	/// (<see cref="BuildStructuralIntegrity.HostOnWorldAnchorChanged"/>) and the world save (gone for good, like a chopped
	/// stump) are the same. No axe, no chopper, no quest credit.
	/// </summary>
	public void HostUprootFromGround()
	{
		if ( !IsHostAuthority || _broken )
			return;
		if ( LogChop )
			Log.Info( $"[ChopableTree] {GameObject.Name}: dug out from under." );

		if ( CanFellCrown )
			FellCrown( null );
		else if ( CanFell )
			FellToStump( null );

		// The stump (or a tree with no felling) goes too; a crown tree with no stump is already gone.
		if ( !_broken )
			BreakAndDrop( null );
	}

	/// <summary>How far under the trunk's base the dirt is checked (m): the base itself sits on the surface.</summary>
	const float UprootProbeDepthMeters = 0.3f;

	/// <summary>
	/// Host, just before a voxel stroke that takes ground away (<c>TerrainWorldManager.HostVoxelBrush</c>: dig, pickaxe chip,
	/// rake): the standing trees and stumps whose base the stroke can reach and that still have dirt under their base. Null
	/// when there are none. Hand the list to <see cref="HostUprootUndermined"/> once the stroke is applied: only a tree that
	/// had dirt under it before this stroke and has none after is dug out, so a trunk the field already reads as hanging
	/// (a scarp where the original mesh and the field disagree) is never pulled out by a dig that did not touch its roots.
	/// Fallen logs have their own rule (<see cref="FallenLog"/>); felled logs and crowns are physics and never checked.
	/// Only trees near the stroke are looked at (a physics query round it), never all of them.
	/// </summary>
	public static List<ChopableTree> HostFindRootedNear( Scene scene, Vector3 centreEngine, float reachEngine, Func<Vector3, bool> isGroundSolidMeters )
	{
		if ( Networking.IsActive && !Networking.IsHost )
			return null;
		if ( scene is null || !scene.IsValid() || isGroundSolidMeters is null )
			return null;

		// A stump is at most ~1.5 m across its half (redwoods): a trunk whose base is further than that past the carve is untouched.
		var slack = TerrainWorldUnits.MetersToEngine( 2f );
		List<ChopableTree> rooted = null;
		foreach ( var go in scene.FindInPhysics( new Sphere( centreEngine, reachEngine + slack ) ) )
		{
			var tree = go?.Components.Get<ChopableTree>( FindMode.EverythingInSelfAndAncestors );
			if ( tree is null || !tree.IsValid() || tree._broken || !tree.IsHostAuthority || (rooted?.Contains( tree ) ?? false) )
				continue;
			if ( tree.Components.Get<Rigidbody>( FindMode.EverythingInSelfAndAncestors ) is not null
			     || tree.Components.Get<FallenLog>( FindMode.EverythingInSelf ) is not null )
				continue;

			var radius = tree.BaseFootprintRadiusUnits();
			var toBase = tree.WorldPosition - centreEngine;
			if ( toBase.WithZ( 0f ).Length > reachEngine + radius + TerrainWorldUnits.MetersToEngine( 0.5f )
			     || MathF.Abs( toBase.z ) > reachEngine + slack )
				continue;

			if ( tree.HasDirtUnderBase( radius, isGroundSolidMeters ) )
				(rooted ??= new()).Add( tree );
		}

		return rooted;
	}

	/// <summary>
	/// Host, right after the stroke <see cref="HostFindRootedNear"/> was asked about (the field is already changed on the host):
	/// every tree on the list with no dirt left under its base at all - the middle and a ring at half the stump's width,
	/// <see cref="UprootProbeDepthMeters"/> under the base - is dug out (<see cref="HostUprootFromGround"/>).
	/// </summary>
	public static void HostUprootUndermined( List<ChopableTree> rooted, Func<Vector3, bool> isGroundSolidMeters )
	{
		if ( rooted is null || isGroundSolidMeters is null )
			return;

		foreach ( var tree in rooted )
		{
			if ( tree is null || !tree.IsValid() || tree._broken )
				continue;
			if ( tree.HasDirtUnderBase( tree.BaseFootprintRadiusUnits(), isGroundSolidMeters ) )
				continue;
			tree.HostUprootFromGround();
		}
	}

	/// <summary>Half the stump's narrower width (world units), clamped to 0.15-1.5 m; 0.3 m for a tree with no stump model.</summary>
	float BaseFootprintRadiusUnits()
	{
		var meters = 0.3f;
		if ( StumpModel is not null && !StumpModel.IsError )
		{
			var size = StumpModel.Bounds.Size;
			var scale = MathF.Max( WorldScale.x, WorldScale.y );
			// Half the stump's half width: the root flare and the render bounds' padding stay outside the footprint.
			meters = TerrainWorldUnits.EngineToMeters( MathF.Min( size.x, size.y ) * 0.25f * scale );
		}

		return TerrainWorldUnits.MetersToEngine( Math.Clamp( meters, 0.15f, 1.5f ) );
	}

	/// <summary>Any ground left under the base: the middle and eight points round it, just under the trunk's origin.</summary>
	bool HasDirtUnderBase( float radiusUnits, Func<Vector3, bool> isGroundSolidMeters )
	{
		var probe = WorldPosition - Vector3.Up * TerrainWorldUnits.MetersToEngine( UprootProbeDepthMeters );
		if ( isGroundSolidMeters( TerrainWorldUnits.EngineToMeters( probe ) ) )
			return true;

		for ( var i = 0; i < 8; i++ )
		{
			var around = probe + Rotation.FromYaw( i * 45f ).Forward * radiusUnits;
			if ( isGroundSolidMeters( TerrainWorldUnits.EngineToMeters( around ) ) )
				return true;
		}

		return false;
	}

	/// <summary>Host: the tree becomes its stump and a physics log is stood on the stump top.</summary>
	void FellToStump( Component attacker )
	{
		BirdNest.HostNotifyTreeDown( GameObject );   // nests in this tree spill their eggs (prompt 28)
		WildBeehive.HostNotifyTreeDown( GameObject );   // a hive in this tree comes down: honey, queen bee, swarm
		var standingBounds = GameObject.GetBounds();
		var fiber = RollCount( FiberDropMin, FiberDropMax );   // the leaves come down round the trunk; the log carries the wood
		BecomeStump();
		DropLootAt( WorldPosition, FiberResourceId, fiber, attacker );

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		BuildStructuralIntegrity.HostOnWorldAnchorChanged( scene, standingBounds );   // builds anchored above the stump let go
		var log = string.IsNullOrWhiteSpace( FelledLogPrefab ) ? null : BuildPrefabUtility.GetTemplate( FelledLogPrefab )?.Clone();
		if ( log is not null && log.IsValid() )
		{
			log.NetworkMode = NetworkMode.Object;
			log.Parent = scene;
			// A scaled tree (the 3x Clover test elms) fells into a log of its own scale, stood on its scaled stump
			var treeScale = WorldScale.z;
			log.WorldScale = log.WorldScale * treeScale;
			log.WorldPosition = WorldPosition + WorldRotation.Up * TerrainWorldUnits.MetersToEngine( StumpTopMeters ) * treeScale;
			log.WorldRotation = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) );
			log.Enabled = true;
			HostNetworkSpawn.TrySpawn( log );

			// The log stands on its point: a push at the top, away from the chopper, tips it over.
			var body = log.Components.Get<Rigidbody>();
			if ( body is not null )
			{
				var from = attacker is not null && attacker.IsValid() ? attacker.WorldPosition : WorldPosition;
				var away = (WorldPosition - from).WithZ( 0f );
				away = away.Length > 1f ? away.Normal : Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
				var top = log.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 6f ) * treeScale;
				body.ApplyImpulseAt( top, away * body.Mass * TerrainWorldUnits.MetersToEngine( FellTipSpeedMeters ) );
			}
		}
		else
			Log.Warning( $"[ChopableTree] {GameObject.Name}: felled log prefab '{FelledLogPrefab}' not found." );

		if ( LogChop )
			Log.Info( $"[ChopableTree] {GameObject.Name}: felled, stump + log." );

		BroadcastStage( StageStump );
		EntityNoiseBus.Emit( scene, GameObject.WorldPosition, EntityNoiseKind.ChopTree, NoiseIgnore( attacker ) );
	}

	/// <summary>Host: the tree becomes its stump and the crown tips over; the wood lands when the crown does.</summary>
	void FellCrown( Component attacker )
	{
		BirdNest.HostNotifyTreeDown( GameObject );   // nests in this tree spill their eggs (prompt 28)
		WildBeehive.HostNotifyTreeDown( GameObject );   // a hive in this tree comes down: honey, queen bee, swarm
		_crownWood = RollCount( WoodDropMin, WoodDropMax );
		_crownFiber = RollCount( FiberDropMin, FiberDropMax );
		_crownResin = RollResin();
		_crownFeller = PlayerQuests.FindOnAttacker( attacker );
		_crownFellerComponent = attacker;
		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var from =attacker is not null && attacker.IsValid() ? attacker.WorldPosition : WorldPosition;
		var standingBounds = GameObject.GetBounds();
		ReleaseCrown( (WorldPosition - from).WithZ( 0f ) );
		BuildStructuralIntegrity.HostOnWorldAnchorChanged( scene, standingBounds );   // re-probed next tick, after the stump swap below

		if ( StumpModel is not null )
			BecomeStump();
		else
		{
			_broken = true;
			CurrentHealth = 0f;
			ApplyBrokenVisual();
		}

		if ( LogChop )
			Log.Info( $"[ChopableTree] {GameObject.Name}: crown released, {_crownWood}x wood + {_crownFiber}x fiber + {_crownResin}x resin on landing." );

		BroadcastStage( StumpModel is not null ? StageStump : StageGone );
		EntityNoiseBus.Emit( scene, GameObject.WorldPosition, EntityNoiseKind.ChopTree, NoiseIgnore( attacker ) );
	}

	/// <summary>Every peer: detach the authored crown, enable it and tip it along <paramref name="away"/> (any direction if zero).</summary>
	void ReleaseCrown( Vector3 away )
	{
		if ( _crownReleased || _crown is not { IsValid: true } )
			return;

		_crownReleased = true;
		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var direction = away.Length > 1f ? away.Normal : Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;

		var transform = _crown.WorldTransform;
		_crown.Parent = scene;
		_crown.WorldTransform = transform;
		_crown.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_crown.Enabled = true;

		var fall = _crown.Components.Create<ChopFallingCrown>();
		fall.PushDirection = direction;
		fall.PushSpeedUnits = TerrainWorldUnits.MetersToEngine( FellTipSpeedMeters );
		fall.PushHeightUnits = TerrainWorldUnits.MetersToEngine( CrownPushHeightMeters );
		fall.SplitTiltDegrees = CrownSplitTiltDegrees;
		fall.OnLanded = SplitCrown;
		fall.CrushDamage = CrushDamage;
		fall.CrushMinSpeedUnits = TerrainWorldUnits.MetersToEngine( CrushMinSpeedMeters );
		fall.Feller = _crownFellerComponent;
	}

	/// <summary>Every peer: the landed crown comes apart into its pieces, which keep its motion and then vanish; the host drops the wood here.</summary>
	void SplitCrown( ChopFallingCrown crown )
	{
		if ( crown is null || !crown.IsValid() || crown.GameObject != _crown )
			return;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var crownBody = _crown.Components.Get<Rigidbody>();
		var linear = crownBody?.PhysicsBody is not null ? crownBody.Velocity : Vector3.Zero;
		var angular = crownBody?.PhysicsBody is not null ? crownBody.AngularVelocity : Vector3.Zero;
		var scatter = TerrainWorldUnits.MetersToEngine( PieceScatterMeters );
		var mass = crownBody is not null ? Math.Max( 1f, crownBody.MassOverride / Math.Max( 1, _pieces.Count ) ) : 100f;
		var landing = _crown.WorldPosition;

		foreach ( var piece in _pieces )
		{
			if ( piece is null || !piece.IsValid() )
				continue;

			var transform = piece.WorldTransform;
			piece.Parent = scene;
			piece.WorldTransform = transform;
			piece.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			// Local debris like the rock's: the crown's wood drops spawn right here, and a falling drop passes through debris
			// (Collision.config) - pieces flying apart used to bat the fresh drops about on the host only.
			piece.Tags.Add( "debris" );
			foreach ( var renderer in piece.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) )
				renderer.Enabled = true;

			// The piece already owns its colliders; the body is the transient physics for its flight.
			var body = piece.Components.GetOrCreate<Rigidbody>();
			body.Gravity = true;
			body.MassOverride = mass;

			var outward = (piece.WorldPosition - landing).WithZ( 0f );
			outward = outward.Length > 1f ? outward.Normal : Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
			var debris = piece.Components.Create<ChopDebris>();
			debris.Velocity = linear + outward * scatter + Vector3.Up * (scatter * 0.5f);
			debris.AngularVelocity = angular + Vector3.Random * 1f;
			debris.LifetimeSeconds = PieceLifetimeSeconds;
		}

		_pieces.Clear();
		_crown.Destroy();
		_crown = null;

		if ( IsHostAuthority )
		{
			DropLootAt( landing, WoodResourceId, _crownWood, null );
			DropLootAt( landing, FiberResourceId, _crownFiber, null );
			DropLootAt( landing, ResinResourceId, _crownResin, null );
			_crownWood = 0;
			_crownFiber = 0;
			_crownResin = 0;

			// The clover crown splits into raw wood on landing: that is its log chopped (quests, Mark 2026-11-30).
			if ( _crownFeller is { IsValid: true } )
				_crownFeller.HostReport( QuestEventIds.LogChopped );
			_crownFeller = null;
		}
	}

	/// <summary>Host: replace this (networked) object with two pieces along its long axis.</summary>
	void SplitIntoPieces( Component attacker )
	{
		BirdNest.HostNotifyTreeDown( GameObject );   // nests in this tree spill their eggs (prompt 28)
		WildBeehive.HostNotifyTreeDown( GameObject );   // a hive in this tree comes down: honey, queen bee, swarm
		_broken = true;
		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var logScale = WorldScale.z;   // a scaled log (from a scaled tree) splits into halves of its scale
		var offset = TerrainWorldUnits.MetersToEngine( SplitPieceOffsetMeters ) * logScale;
		var centre = WorldPosition + WorldRotation.Up * TerrainWorldUnits.MetersToEngine( SplitCenterOffsetMeters ) * logScale;
		var body = Components.Get<Rigidbody>();
		foreach ( var side in new[] { -1f, 1f } )
		{
			var piece = BuildPrefabUtility.GetTemplate( SplitPiecePrefab )?.Clone();
			if ( piece is null || !piece.IsValid() )
			{
				Log.Warning( $"[ChopableTree] {GameObject.Name}: split piece prefab '{SplitPiecePrefab}' not found." );
				break;
			}

			piece.NetworkMode = NetworkMode.Object;
			piece.Parent = scene;
			piece.WorldScale = piece.WorldScale * logScale;
			piece.WorldPosition = centre + WorldRotation.Up * offset * side;
			piece.WorldRotation = WorldRotation;
			piece.Enabled = true;
			HostNetworkSpawn.TrySpawn( piece );
			var pieceBody = piece.Components.Get<Rigidbody>();
			if ( pieceBody is not null && body is not null )
				pieceBody.Velocity = body.Velocity;
		}

		if ( LogChop )
			Log.Info( $"[ChopableTree] {GameObject.Name}: split in two." );

		EntityNoiseBus.Emit( scene, GameObject.WorldPosition, EntityNoiseKind.ChopTree, NoiseIgnore( attacker ) );
		GameObject.Destroy();
	}

	GameObject NoiseIgnore( Component attacker ) =>
		attacker is not null && attacker.GameObject.IsValid() ? attacker.GameObject : GameObject;

	void BecomeStump()
	{
		if ( _isStump || StumpModel is null )
			return;

		_isStump = true;
		_broken = false;
		foreach ( var renderer in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			renderer.Model = StumpModel;
		foreach ( var col in Components.GetAll<ModelCollider>( FindMode.EverythingInSelfAndDescendants ) )
			col.Model = StumpModel;

		MaxHealth = Math.Max( 1f, StumpHealth );
		CurrentHealth = MaxHealth;
		WoodDropMin = StumpWoodMin;
		WoodDropMax = StumpWoodMax;
		FiberDropMin = 0;
		FiberDropMax = 0;
		ResinDropMin = 0;
		ResinDropMax = 0;
	}

	void BroadcastStage( int stage )
	{
		var identity = Components.Get<WorldScatterIdentity>( FindMode.EverythingInSelfAndAncestors );
		if ( identity is not null && !string.IsNullOrWhiteSpace( identity.StableKey ) )
			WorldScatterIdentity.HostBroadcastBroken( identity.StableKey, stage );
		else if ( GameObject.Network is { Active: true } )
			RpcBroadcastStage( stage );
	}

	void BreakAndDrop( Component attacker )
	{
		BirdNest.HostNotifyTreeDown( GameObject );   // nests in this tree spill their eggs (prompt 28)
		WildBeehive.HostNotifyTreeDown( GameObject );   // a hive in this tree comes down: honey, queen bee, swarm
		if ( _broken )
			return;

		_broken = true;
		CurrentHealth = 0f;
		var anchorBounds = GameObject.GetBounds();
		ApplyBrokenVisual();

		var count = RollCount( WoodDropMin, WoodDropMax );
		var fiber = RollCount( FiberDropMin, FiberDropMax );
		var resin = RollResin();
		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		BuildStructuralIntegrity.HostOnWorldAnchorChanged( scene, anchorBounds );   // the tree / stump no longer anchors builds
		var ignore = NoiseIgnore( attacker );
		DropLootAt( GameObject.WorldPosition, WoodResourceId, count, attacker );
		DropLootAt( GameObject.WorldPosition, FiberResourceId, fiber, attacker );
		DropLootAt( GameObject.WorldPosition, ResinResourceId, resin, attacker );

		if ( LogChop )
			Log.Info( $"[ChopableTree] {GameObject.Name}: broken — dropped {count}x wood, {fiber}x fiber, {resin}x resin." );

		// A log (or a tree too small to fell) chopped into raw wood; a stump breaking out is not a log.
		if ( !_isStump )
			PlayerQuests.FindOnAttacker( attacker )?.HostReport( QuestEventIds.LogChopped );

		BroadcastStage( StageGone );

		EntityNoiseBus.Emit( scene, GameObject.WorldPosition, EntityNoiseKind.ChopTree, ignore );
	}

	static int RollCount( int dropMin, int dropMax )
	{
		var min = Math.Max( 0, Math.Min( dropMin, dropMax ) );
		var max = Math.Max( min, dropMax );
		if ( max <= min )
			return min;
		return min + (int)MathF.Floor( Sandbox.Game.Random.Float( 0f, max - min + 0.999f ) );
	}

	/// <summary>Host: the resin this object drops now: <see cref="ResinRolls"/> rolls of <see cref="ResinChancePercent"/>, each
	/// <see cref="ResinDropMin"/>..<see cref="ResinDropMax"/> when it comes up.</summary>
	int RollResin()
	{
		if ( ResinDropMax <= 0 || ResinChancePercent <= 0f || string.IsNullOrWhiteSpace( ResinResourceId ) )
			return 0;

		var total = 0;
		for ( var i = 0; i < Math.Clamp( ResinRolls, 0, 4 ); i++ )
		{
			if ( ResinChancePercent < 100f && Sandbox.Game.Random.Float( 0f, 100f ) >= ResinChancePercent )
				continue;
			total += RollCount( ResinDropMin, ResinDropMax );
		}

		return total;
	}

	/// <summary>Host: scatter <paramref name="count"/> single pickups of <paramref name="resourceId"/> around <paramref name="origin"/>.</summary>
	void DropLootAt( Vector3 origin, string resourceId, int count, Component attacker )
	{
		if ( count <= 0 || string.IsNullOrWhiteSpace( resourceId ) )
			return;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		var ignore = NoiseIgnore( attacker );

		for ( var i = 0; i < count; i++ )
		{
			var yaw = Sandbox.Game.Random.Float( 0f, 360f );
			var dist = Sandbox.Game.Random.Float( 18f, 55f );
			var outward = Rotation.FromYaw( yaw ).Forward;
			var offset = outward * dist + Vector3.Up * Sandbox.Game.Random.Float( 12f, 28f );
			var instance = HeldStackWorldDrop.TrySpawnWorldDrop(
				scene,
				resourceId,
				1,
				origin + offset,
				ignore );
			if ( instance is not null && instance.IsValid() )
				HeldStackWorldDrop.ApplyScatterBurst( instance, outward );
		}
	}

	/// <summary>Presentation for a stage the host reached (peers, and the host's own broadcast
	/// echo): idempotent, so applying the same stage twice changes nothing.</summary>
	public void ApplyStagePresentation( int stage )
	{
		// A crown tree leaves standing only by felling its crown; the host already did, so this is the peers.
		if ( stage >= StageStump && CanFellCrown && !_broken )
			ReleaseCrown( Vector3.Zero );

		if ( stage >= StageStump && CanFell && !_broken )
			BecomeStump();
		if ( stage >= StageGone || (stage >= StageStump && StumpModel is null) )
		{
			_broken = true;
			CurrentHealth = 0f;
			ApplyBrokenVisual();
		}
	}

	void ApplyBrokenVisual()
	{
		foreach ( var renderer in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer is null )
				continue;
			renderer.Enabled = false;
		}

		foreach ( var col in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( col is null || col.IsTrigger )
				continue;
			col.Enabled = false;
		}

		foreach ( var prop in Components.GetAll<Prop>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( prop is not null )
				prop.Enabled = false;
		}

		foreach ( var body in Components.GetAll<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( body is not null )
				body.Enabled = false;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcBroadcastStage( int stage ) => ApplyStagePresentation( stage );

	static bool AttackerHasAxe( Component attacker )
	{
		if ( attacker is null || !attacker.GameObject.IsValid() )
			return false;

		PlayerEquippedItem equipped = null;
		for ( var p = attacker.GameObject; p.IsValid(); p = p.Parent )
		{
			equipped = p.Components.Get<PlayerEquippedItem>();
			if ( equipped is not null )
				break;
		}

		equipped ??= attacker.GameObject.Components.Get<PlayerEquippedItem>( FindMode.EverythingInSelfAndDescendants );
		if ( equipped is null )
			return false;

		var id = equipped.EquippedResourceId;
		if ( string.IsNullOrWhiteSpace( id ) )
			id = equipped.ActiveHotbarResourceId;

		if ( string.IsNullOrWhiteSpace( id ) )
			return false;

		if ( EquipmentCatalog.TryGet( id, out var profile )
		     && string.Equals( profile.HarvestToolType, "Axe", StringComparison.OrdinalIgnoreCase ) )
			return true;

		// Name fallback for ids with no Axe profile. "pickaxe" also contains "axe", so pickaxes are left out here: they mine,
		// they don't chop (2026-12-23, with the Scrap Pickaxe becoming craftable).
		return id.Contains( "axe", StringComparison.OrdinalIgnoreCase )
		       && !id.Contains( "pickaxe", StringComparison.OrdinalIgnoreCase );
	}
}
