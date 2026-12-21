using System;
using Sandbox;

namespace Survival;

/// <summary>Spawns physics world pickups when a held stack is dropped into the world.</summary>
public static class HeldStackWorldDrop
{
	const string DropPrefabPath = "prefabs/environment/cloverHills/rocks/rock.prefab";
	const float DefaultColliderRadius = 8f;

	/// <summary>
	/// What a falling drop passes through, so the trace that sets it down skips it too: the tags ProjectSettings/Collision.config
	/// sets to Ignore against <c>worlddrop</c> (other drops, pawns, creatures, vehicles, the local rock / crown debris) and triggers.
	/// Keep it in step with those pairs.
	/// </summary>
	static readonly string[] PassThroughTags = { "worlddrop", "player", "enemy", "animal", "vehicle", "debris", "trigger" };

	/// <summary>Gap left under the collider's lowest point, so float error never starts a drop a hair inside the ground.</summary>
	const float RestClearanceMeters = 0.0125f;
	/// <summary>The rest trace starts this far over the asked-for spot (a spot sunk into a slope still finds the top) ...</summary>
	const float RestTraceUpMeters = 2f;
	/// <summary>... and looks this far under it; with no surface in that span the drop starts where it was asked for and falls.</summary>
	const float RestTraceDownMeters = 4f;

	public static bool TryDrop( GameObject owner, ref InventoryCursorStack held ) =>
		TryDrop( owner, ref held, Mouse.Position );

	public static bool TryDropAtPlayer( GameObject owner, ref InventoryCursorStack held, int dropCount = -1 )
	{
		if ( held.IsEmpty || owner is null || !owner.IsValid() )
			return false;

		if ( dropCount < 0 )
			dropCount = held.Count;
		else
			dropCount = Math.Clamp( dropCount, 1, held.Count );

		var scene = owner.Scene.IsValid() ? owner.Scene : Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return false;

		if ( !TryGetPlayerDropSpawnTransform( owner, out var spawnPos, out var forward ) )
			return false;

		var spawned = SpawnInventorySingles( scene, owner, held.ResourceId, dropCount, spawnPos, forward, toss: false, held.Wear, held.CrafterName, held.Tier );
		if ( spawned <= 0 )
			return false;
		// the arm reaches out and lets go (PlayerAnimation.Actions.cs)
		owner.Components.Get<PlayerAnimation>()?.PlayAction( "drop_item" );

		held.Count -= spawned;
		if ( held.Count <= 0 )
			held.Clear();
		return true;
	}

	public static bool TryDrop( GameObject owner, ref InventoryCursorStack held, Vector2 screenPosition )
	{
		if ( held.IsEmpty || owner is null || !owner.IsValid() )
			return false;

		var scene = owner.Scene.IsValid() ? owner.Scene : Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return false;

		if ( !TryBuildAimRay( owner, screenPosition, out var origin, out var direction ) )
			return false;

		var end = origin + direction * 640f;
		var trace = scene.Trace.Ray( origin, end ).IgnoreGameObjectHierarchy( owner ).Run();
		var spawnPos = trace.Hit
			? trace.HitPosition + trace.Normal * 6f
			: owner.WorldPosition + direction * 56f + Vector3.Up * 24f;

		var spawned = SpawnInventorySingles( scene, owner, held.ResourceId, held.Count, spawnPos, direction, toss: true, held.Wear, held.CrafterName, held.Tier );
		if ( spawned <= 0 )
			return false;
		owner.Components.Get<PlayerAnimation>()?.PlayAction( "drop_item" );

		held.Count -= spawned;
		if ( held.Count <= 0 )
			held.Clear();
		return true;
	}

	/// <summary>
	/// A stack dumped out of an inventory lands as one pickup per unit, fanned out, and never clumps back together
	/// (Mark 2026-11-19: a dumped pile has to be easy to find, not "a tiny stick in the grass"). Returns how many spawned.
	/// </summary>
	static int SpawnInventorySingles( Scene scene, GameObject owner, string resourceId, int count, Vector3 spawnPos, Vector3 direction, bool toss, int wear, string crafterName, int tier )
	{
		var spreadUnits = TerrainWorldUnits.MetersToEngine( 0.2f );
		var spawned = 0;
		for ( var i = 0; i < count; i++ )
		{
			var outward = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
			var at = count > 1 ? spawnPos + outward * Sandbox.Game.Random.Float( 0f, spreadUnits ) : spawnPos;
			var instance = TrySpawnWorldDrop( scene, resourceId, 1, at, owner, inventoryDrop: true, wear: wear, crafterName: crafterName, tier: tier );
			if ( instance is null || !instance.IsValid() )
				break;

			if ( toss )
				ApplyToss( instance, direction );
			else
				ApplyPlayerRelease( instance, direction );

			if ( count > 1 && instance.Components.Get<Rigidbody>() is { } body && body.IsValid() )
				body.Velocity += outward * Sandbox.Game.Random.Float( 10f, 45f ) + Vector3.Up * Sandbox.Game.Random.Float( 0f, 20f );

			spawned++;
		}

		return spawned;
	}

	/// <summary>
	/// Spawn a physics world pickup pile (magnet pickup once it has lain on the ground 1 s). It starts resting on the surface
	/// under <paramref name="worldPosition"/> (<see cref="RestOnSurface"/>; <paramref name="ignoreHierarchy"/> is skipped by
	/// that trace), or at <paramref name="worldPosition"/> when no surface is within reach below it.
	/// Pass <paramref name="inventoryDrop"/> only for a stack dropped out of an inventory (with the dropping pawn as
	/// <paramref name="ignoreHierarchy"/>): that pawn's magnet waits 5 s on the ground so a toss is not scooped straight
	/// back up, everyone else's takes it on landing; loot / harvest leave it false.
	/// </summary>
	public static GameObject TrySpawnWorldDrop(
		Scene scene,
		string resourceId,
		int count,
		Vector3 worldPosition,
		GameObject ignoreHierarchy = null,
		bool inventoryDrop = false,
		int wear = 0,
		string crafterName = null,
		int tier = 0,
		string sourceModelPath = null,
		Vector3? sourceScale = null,
		Rotation? sourceRotation = null )
	{
		if ( !scene.IsValid() || string.IsNullOrWhiteSpace( resourceId ) || count <= 0 )
			return null;

		var instance = SpawnDropPrefab( scene, resourceId, count, worldPosition, ignoreHierarchy, inventoryDrop, wear, crafterName, tier, sourceModelPath, sourceScale, sourceRotation );
		return instance is not null && instance.IsValid() ? instance : null;
	}

	static GameObject SpawnDropPrefab(
		Scene scene,
		string resourceId,
		int count,
		Vector3 worldPosition,
		GameObject ignoreHierarchy,
		bool inventoryDrop,
		int wear = 0,
		string crafterName = null,
		int tier = 0,
		string sourceModelPath = null,
		Vector3? sourceScale = null,
		Rotation? sourceRotation = null )
	{
		var instance = BuildPrefabUtility.GetTemplate( DropPrefabPath )?.Clone();
		if ( instance is null || !instance.IsValid() )
			instance = CreateFallbackDropObject( scene, resourceId );

		if ( instance is null || !instance.IsValid() )
		{
			Log.Warning( $"[HeldStackWorldDrop] Failed to spawn drop for {count}x {resourceId}." );
			return null;
		}

		instance.NetworkMode = NetworkMode.Object;
		instance.Parent = scene;
		instance.Name = $"drop_{ResourceCatalog.NormalizeResourceId( resourceId )}";
		instance.WorldPosition = worldPosition;
		// A picked plant leaves at the turn it stood at (Mark 2026-12-14: "popped off the terrain in the same orientation and
		// size that it was placed in"); everything else lands at a random yaw.
		instance.WorldRotation = sourceRotation ?? Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) );

		var scale = 0.24f + Sandbox.Game.Random.Float( 0f, 0.1f );
		instance.LocalScale = new Vector3( scale, scale, scale );

		var solid = PrepareSpawnedDrop( instance, resourceId, count, inventoryDrop ? ignoreHierarchy : null, inventoryDrop, wear, crafterName, tier, sourceModelPath, sourceScale );

		// Set down once the model, turn, scale and collider are final: the collider's lowest point rests on the surface.
		// Before 2026-12-15 only the origin was snapped (3 u over the ground under the middle), so on a slope, or with a
		// turned / tilted / sunk-pivot model, part of the collider started inside the terrain and the first physics step
		// kicked it out spinning (Mark: "they kinda spin around and flip about").
		instance.WorldPosition = RestOnSurface( scene, instance, solid, worldPosition, ignoreHierarchy, out var surfaceNormal );
		if ( instance.Components.Get<WorldDroppedResource>() is { } placed )
			placed.SpawnSurfaceNormal = surfaceNormal;

		instance.Enabled = true;
		HostNetworkSpawn.TrySpawn( instance );
		return instance;
	}

	/// <summary>
	/// World load, host (<see cref="WorldLooseSave"/>): put a saved pile back exactly where it lay, already settled (frozen in
	/// place, so one far from the player does not fall before its ground streams in), with its look, merge rule and the
	/// despawn time it had left (null = it never despawns).
	/// </summary>
	public static WorldDroppedResource HostRestoreDrop( Scene scene, InventorySlot stack, Transform at, Vector3 scale, string modelPath, bool preventMerge, float? despawnSecondsLeft )
	{
		if ( !scene.IsValid() || stack.IsEmpty )
			return null;

		var instance = BuildPrefabUtility.GetTemplate( DropPrefabPath )?.Clone();
		if ( instance is null || !instance.IsValid() )
			instance = CreateFallbackDropObject( scene, stack.ResourceId );
		if ( instance is null || !instance.IsValid() )
			return null;

		instance.NetworkMode = NetworkMode.Object;
		instance.Parent = scene;
		instance.Name = $"drop_{ResourceCatalog.NormalizeResourceId( stack.ResourceId )}";
		PrepareSpawnedDrop( instance, stack.ResourceId, stack.Count, null, false, stack.Wear, stack.CrafterName, stack.Tier, modelPath, scale, merge: false );

		if ( !string.IsNullOrWhiteSpace( modelPath ) && instance.Components.Get<ModelRenderer>() is { } renderer
		     && Model.Load( modelPath ) is { IsError: false } model )
		{
			renderer.Model = model;
			renderer.MaterialOverride = null;
			renderer.Tint = Color.White;
		}

		instance.WorldPosition = at.Position;
		instance.WorldRotation = at.Rotation;
		instance.LocalScale = scale;

		var drop = instance.Components.Get<WorldDroppedResource>();
		drop.PreventMerge = preventMerge;
		drop.SetDespawnAfterSeconds( despawnSecondsLeft is float left ? Math.Max( 1f, left ) : 0f );
		drop.Settled = true;
		instance.Enabled = true;
		HostNetworkSpawn.TrySpawn( instance );
		return drop;
	}

	static GameObject CreateFallbackDropObject( Scene scene, string resourceId )
	{
		var go = new GameObject( true, $"drop_{ResourceCatalog.NormalizeResourceId( resourceId )}" );
		go.Parent = scene;

		var renderer = go.Components.Create<ModelRenderer>();
		renderer.Model = Model.Load( "models/dev/sphere.vmdl" );
		renderer.Tint = ResourceCatalog.Resolve( resourceId ).FallbackColor.WithAlpha( 1f );
		return go;
	}

	/// <summary>Make the object a drop of the stack; returns the solid it falls on (null when it has none).</summary>
	static Collider PrepareSpawnedDrop(
		GameObject instance,
		string resourceId,
		int count,
		GameObject dropperPawn,
		bool inventoryDrop,
		int wear = 0,
		string crafterName = null,
		int tier = 0,
		string sourceModelPath = null,
		Vector3? sourceScale = null,
		bool merge = true )
	{
		foreach ( var definition in instance.Components.GetAll<ResourceItemDefinition>( FindMode.EverythingInSelf ) )
			definition?.Destroy();

		var drop = instance.Components.Get<WorldDroppedResource>() ?? instance.Components.Create<WorldDroppedResource>();
		drop.Configure( resourceId, count, wear, crafterName, tier );
		if ( inventoryDrop )
			drop.MarkInventoryDrop( dropperPawn );

		var hasItemModel = ApplyResourceVisual( instance, resourceId, sourceModelPath, sourceScale );
		var solid = EnsurePhysics( instance, hasItemModel );
		instance.Tags.Add( "worlddrop" );
		if ( !inventoryDrop && merge )
			WorldDroppedResourceMerge.TryMergeCluster( drop );
		return solid;
	}

	/// <summary>True when the drop draws an item / plant model; false when it stays the tinted fallback rock.</summary>
	static bool ApplyResourceVisual( GameObject instance, string resourceId, string sourceModelPath = null, Vector3? sourceScale = null )
	{
		var renderer = instance.Components.Get<ModelRenderer>();
		if ( renderer is null )
			return false;

		// A plant picked by hand drops as the plant that stood there (Mark 2026-11-18: "a 1:1 placed model vs physics model
		// after you harvest it"): the same model at the same size, when that model is one of the item's listed world models
		// (a mushroom's cap drops as that mushroom; the daisy seed that comes with a daisy keeps its own model).
		if ( ItemWorldModelCatalog.HasVariant( resourceId, sourceModelPath ) && Model.Load( sourceModelPath ) is { IsError: false } source )
		{
			renderer.Model = source;
			renderer.MaterialOverride = null;
			renderer.Tint = Color.White;
			// The standing plant's own world scale, per axis. No 4x cap here any more (Mark 2026-12-14: mushrooms he had scaled up
			// "were microscopic sitting on the ground" once picked); only a broken (zero or negative) scale falls back to 1.
			instance.LocalScale = SanitizeSourceScale( sourceScale ?? Vector3.One );
			return true;
		}

		// The item's own model when it has one (40 u/m, untinted; an id with variants picks one per drop), at the id's listed
		// drop scale: 1 for most, the standing size for forage that grows over life size. Else the tinted dev rock.
		if ( ItemWorldModelCatalog.TryGetModelPath( resourceId, out var modelPath, Sandbox.Game.Random.Int( 0, 1 << 20 ) ) && Model.Load( modelPath ) is { IsError: false } model )
		{
			renderer.Model = model;
			renderer.MaterialOverride = null;
			renderer.Tint = Color.White;
			instance.LocalScale = Vector3.One * Math.Clamp( ItemWorldModelCatalog.GetDropScale( resourceId ), 0.25f, 4f );
			// What the player added to the item lies on the ground with it (a headdress keeps its feathers).
			ItemAttachmentCatalog.SpawnAttachmentRenderers( instance, resourceId );
			return true;
		}

		var def = ResourceCatalog.Resolve( resourceId );
		renderer.Tint = def.FallbackColor.WithAlpha( 1f );
		return false;
	}

	/// <summary>A source scale as a drop can use it: each axis kept as it was, a zero, negative or broken axis set to 1, the rest capped at 100x.</summary>
	static Vector3 SanitizeSourceScale( Vector3 scale )
	{
		static float Axis( float v ) => float.IsFinite( v ) && v > 0.001f ? Math.Min( v, 100f ) : 1f;
		return new Vector3( Axis( scale.x ), Axis( scale.y ), Axis( scale.z ) );
	}

	static Collider EnsurePhysics( GameObject root, bool hasItemModel )
	{
		foreach ( var collider in root.Components.GetAll<Collider>( FindMode.EverythingInSelf ) )
		{
			if ( collider is null )
				continue;

			if ( collider is ModelCollider )
			{
				collider.Destroy();
				continue;
			}

			if ( collider.IsTrigger )
				continue;

			collider.Destroy();
		}

		// An item model collides with its own convex hull (every item vmdl carries PhysicsHullFromRender), so a sword lies
		// flat and a pouch sits on its base - the old sphere off the biggest dimension held thin items up in the air
		// (Mark 2026-11-05: "they just kinda float"). A plant model has no hull (mushroom, daisy, fiddlehead): it gets a box
		// of its own bounds, in local units so the object's scale sizes it once - the sphere, sized in world units and then
		// scaled again by the object, held a 3.5x mushroom 0.7 m off the ground. Only the tinted fallback rock keeps a sphere.
		var model = root.Components.Get<ModelRenderer>()?.Model;
		Collider solid;
		if ( model is { IsError: false, Physics.Parts.Count: > 0 } )
		{
			var hull = root.Components.Create<ModelCollider>();
			hull.Model = model;
			solid = hull;
		}
		else if ( hasItemModel && model is { IsError: false } )
		{
			var box = root.Components.Create<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size;
			solid = box;
		}
		else
		{
			var sphere = root.Components.Create<SphereCollider>();
			sphere.Radius = EstimateColliderRadius( root );
			solid = sphere;
		}

		solid.Static = false;
		solid.Friction = 0.85f;
		solid.Elasticity = 0.05f;

		var body = root.Components.Get<Rigidbody>() ?? root.Components.Create<Rigidbody>();
		body.MotionEnabled = true;
		body.Gravity = true;
		body.GravityScale = 1f;
		body.EnableImpactDamage = false;
		body.MassOverride = 1.5f;
		body.LinearDamping = 0.45f;
		body.AngularDamping = 3.5f;
		body.SleepThreshold = 12f;
		body.StartAsleep = false;
		body.ResetInertiaTensor();
		return solid;
	}

	static float EstimateColliderRadius( GameObject root )
	{
		var renderer = root.Components.Get<ModelRenderer>();
		if ( renderer?.Model is not null )
		{
			var bounds = renderer.Model.Bounds;
			var scale = root.WorldScale;
			var size = new Vector3(
				bounds.Size.x * MathF.Abs( scale.x ),
				bounds.Size.y * MathF.Abs( scale.y ),
				bounds.Size.z * MathF.Abs( scale.z ) );
			var radius = MathF.Max( size.x, MathF.Max( size.y, size.z ) ) * 0.34f;
			if ( radius > 1f )
				return Math.Clamp( radius, 5f, 14f );
		}

		return DefaultColliderRadius;
	}

	/// <summary>
	/// Host, at spawn: where the drop's origin goes so the lowest point of <paramref name="solid"/>, at the drop's current
	/// rotation and scale, rests on the surface under <paramref name="desired"/>. Rays go down at the collider's bottom points
	/// (<see cref="CollectBottomPoints"/>: the corners, edge middles and face middles of its downward faces, or the bottom of a
	/// sphere); each ray says how high the origin must sit for that point to clear the ground there, and the highest wins, so
	/// nothing starts inside the ground on a slope, a bump or a ledge. The rays skip <paramref name="ignore"/> and whatever a
	/// falling drop passes through (<see cref="PassThroughTags"/>). <paramref name="surfaceNormal"/> is the ground's normal
	/// under the middle (up when nothing was hit). With no surface within reach the drop starts at <paramref name="desired"/>.
	/// </summary>
	static Vector3 RestOnSurface( Scene scene, GameObject drop, Collider solid, Vector3 desired, GameObject ignore, out Vector3 surfaceNormal )
	{
		surfaceNormal = Vector3.Up;
		if ( !scene.IsValid() || drop is null || !drop.IsValid() )
			return desired;

		var points = _bottomPoints;
		points.Clear();
		CollectBottomPoints( points, solid, drop.WorldRotation, drop.WorldScale );

		var top = desired.z + TerrainWorldUnits.MetersToEngine( RestTraceUpMeters );
		var bottom = desired.z - TerrainWorldUnits.MetersToEngine( RestTraceDownMeters );
		var restZ = float.NegativeInfinity;
		for ( var i = 0; i < points.Count; i++ )
		{
			var point = points[i];
			var x = desired.x + point.x;
			var y = desired.y + point.y;
			// Start above the point itself too: a model whose bottom hangs far under its origin still begins over the ground.
			var from = new Vector3( x, y, Math.Max( top, top + point.z ) );
			var to = new Vector3( x, y, Math.Min( bottom, bottom + point.z ) );
			var trace = scene.Trace.Ray( from, to ).WithoutTags( PassThroughTags );
			if ( ignore is not null && ignore.IsValid() )
				trace = trace.IgnoreGameObjectHierarchy( ignore );
			var hit = trace.Run();
			if ( !hit.Hit )
				continue;

			if ( i == 0 )
				surfaceNormal = hit.Normal;
			restZ = Math.Max( restZ, hit.HitPosition.z - point.z );
		}

		if ( float.IsNegativeInfinity( restZ ) )
			return desired;

		return desired.WithZ( restZ + TerrainWorldUnits.MetersToEngine( RestClearanceMeters ) );
	}

	/// <summary>Host only, reused by every spawn (drops are spawned on the main thread).</summary>
	static readonly System.Collections.Generic.List<Vector3> _bottomPoints = new();
	static readonly float[] _faceDown = new float[6];

	/// <summary>
	/// The collider's bottom points as offsets from the drop's origin in world space. The first is the one under the middle.
	/// A box (a <see cref="BoxCollider"/>, or a hull's model bounds) gives the 3 x 3 x 3 points of its surface that lie on a face
	/// turned down (a level box: its 9 bottom points), one per spot seen from above, keeping the lowest. A sphere gives its
	/// bottom and four points round it. No collider: the origin alone.
	/// </summary>
	static void CollectBottomPoints( System.Collections.Generic.List<Vector3> into, Collider solid, Rotation rotation, Vector3 scale )
	{
		scale = new Vector3( MathF.Abs( scale.x ), MathF.Abs( scale.y ), MathF.Abs( scale.z ) );

		if ( solid is SphereCollider sphere )
		{
			var centre = rotation * Mul( sphere.Center, scale );
			var radius = sphere.Radius * MathF.Max( scale.x, MathF.Max( scale.y, scale.z ) );
			into.Add( centre - Vector3.Up * radius );
			var ring = radius * 0.7f;
			var drop = MathF.Sqrt( radius * radius - ring * ring );
			for ( var i = 0; i < 4; i++ )
			{
				var side = Rotation.FromYaw( i * 90f ).Forward * ring;
				into.Add( new Vector3( centre.x + side.x, centre.y + side.y, centre.z - drop ) );
			}

			return;
		}

		BBox local;
		if ( solid is BoxCollider box )
			local = new BBox( box.Center - box.Scale * 0.5f, box.Center + box.Scale * 0.5f );
		else if ( solid is ModelCollider hull && hull.Model is { IsError: false } model )
			local = model.Bounds;   // the hull is built from the render mesh (PhysicsHullFromRender), so it lies inside these bounds
		else
		{
			into.Add( Vector3.Zero );
			return;
		}

		// How far each face (axis a, side s) turns down: only points on a face whose world normal points down can touch first.
		var faceDown = _faceDown;
		for ( var a = 0; a < 3; a++ )
		{
			var normal = rotation * Axis( a );
			faceDown[a * 2] = -normal.z;       // the face at the axis minimum points along -axis
			faceDown[a * 2 + 1] = normal.z;    // the face at the axis maximum points along +axis
		}

		const float downward = -1e-4f;
		var mins = local.Mins;
		var maxs = local.Maxs;
		// the middle of the lowest face first: its ray reads the ground's slope under the drop
		var lowestFace = 0;
		for ( var f = 1; f < 6; f++ )
		{
			if ( faceDown[f] < faceDown[lowestFace] )
				lowestFace = f;
		}

		var middle = new Vector3( (mins.x + maxs.x) * 0.5f, (mins.y + maxs.y) * 0.5f, (mins.z + maxs.z) * 0.5f );
		into.Add( rotation * Mul( WithAxis( middle, lowestFace / 2, lowestFace % 2 == 0 ? Pick( mins, lowestFace / 2 ) : Pick( maxs, lowestFace / 2 ) ), scale ) );

		for ( var i = 0; i < 3; i++ )
		for ( var j = 0; j < 3; j++ )
		for ( var k = 0; k < 3; k++ )
		{
			if ( i == 1 && j == 1 && k == 1 )
				continue;   // the middle of the box

			var onDownFace = (i == 0 && faceDown[0] < downward) || (i == 2 && faceDown[1] < downward)
			                 || (j == 0 && faceDown[2] < downward) || (j == 2 && faceDown[3] < downward)
			                 || (k == 0 && faceDown[4] < downward) || (k == 2 && faceDown[5] < downward);
			if ( !onDownFace )
				continue;

			var p = new Vector3( Lerp3( mins.x, maxs.x, i ), Lerp3( mins.y, maxs.y, j ), Lerp3( mins.z, maxs.z, k ) );
			AddLowest( into, rotation * Mul( p, scale ) );
		}
	}

	/// <summary>Keep one point per spot seen from above (within half a unit): the lowest, which is the one that touches first.</summary>
	static void AddLowest( System.Collections.Generic.List<Vector3> into, Vector3 point )
	{
		for ( var i = 0; i < into.Count; i++ )
		{
			var dx = into[i].x - point.x;
			var dy = into[i].y - point.y;
			if ( dx * dx + dy * dy > 0.25f )
				continue;

			if ( point.z < into[i].z )
				into[i] = point;
			return;
		}

		into.Add( point );
	}

	static Vector3 Mul( Vector3 a, Vector3 b ) => new( a.x * b.x, a.y * b.y, a.z * b.z );
	static float Lerp3( float min, float max, int step ) => step == 0 ? min : step == 2 ? max : (min + max) * 0.5f;
	static Vector3 Axis( int a ) => a == 0 ? Vector3.Forward : a == 1 ? Vector3.Left : Vector3.Up;
	static float Pick( Vector3 v, int a ) => a == 0 ? v.x : a == 1 ? v.y : v.z;
	static Vector3 WithAxis( Vector3 v, int a, float value ) =>
		a == 0 ? new Vector3( value, v.y, v.z ) : a == 1 ? new Vector3( v.x, value, v.z ) : new Vector3( v.x, v.y, value );

	static void ApplyPlayerRelease( GameObject instance, Vector3 forward )
	{
		var body = instance.Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return;

		var dir = forward.WithZ( 0 ).Normal;
		if ( dir.LengthSquared < 1e-8f )
			dir = Vector3.Forward;

		body.Velocity = dir * Sandbox.Game.Random.Float( 6f, 18f )
		                + Vector3.Up * Sandbox.Game.Random.Float( -4f, 10f );
		body.AngularVelocity = Vector3.Zero;
	}

	/// <summary>
	/// Host: harvest loot as single pickups tossed out around <paramref name="origin"/> (hand picking, nests):
	/// it lands, and every pawn's magnet takes it 1 s later.
	/// </summary>
	public static void SpawnLootBurst( Scene scene, HarvestLootItem[] loot, Vector3 origin, GameObject ignoreHierarchy, float minRadius = 6f, float maxRadius = 20f, string sourceModelPath = null, Vector3? sourceScale = null )
	{
		if ( !scene.IsValid() || loot is null )
			return;

		foreach ( var item in loot )
		{
			if ( item.Amount <= 0 || string.IsNullOrWhiteSpace( item.ResourceId ) )
				continue;

			for ( var i = 0; i < item.Amount; i++ )
			{
				var outward = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
				var at = origin + outward * Sandbox.Game.Random.Float( minRadius, maxRadius );
				var instance = TrySpawnWorldDrop( scene, item.ResourceId, 1, at, ignoreHierarchy, sourceModelPath: sourceModelPath, sourceScale: sourceScale ?? Vector3.One );
				if ( instance is not null && instance.IsValid() )
					ApplyScatterBurst( instance, outward );
			}
		}
	}

	/// <summary>
	/// Host: a plant picked by hand (mushroom, daisy, fiddlehead ...). One unit of the item the plant IS (its model is one of that
	/// item's listed world models) pops straight up off the spot it stood on, with the plant's model, world rotation and world
	/// scale, and no spin, so it lands as the very plant that stood there (Mark 2026-12-14: "popped off the terrain in the same
	/// orientation and size that it was placed in"). Every other unit (a seed that comes with it, extra caps) bursts out around
	/// it as before. Returns false when no unit matched the plant's model, so the caller can say why.
	/// </summary>
	public static bool SpawnHandPicked( Scene scene, HarvestLootItem[] loot, GameObject plant, string plantModelPath, float burstMinRadius = 6f, float burstMaxRadius = 20f )
	{
		if ( !scene.IsValid() || loot is null || plant is null || !plant.IsValid() )
			return false;

		// The drop is set down with its collider resting on the ground under the plant (RestOnSurface), however deep the plant
		// was sunk into the slope; the old hand's-width lift was not enough for a big or tilted plant.
		var standAt = plant.WorldPosition;
		var burstOrigin = standAt + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.5f );
		var plantScale = plant.WorldScale;
		var plantRotation = plant.WorldRotation;
		var matched = false;

		foreach ( var item in loot )
		{
			if ( item.Amount <= 0 || string.IsNullOrWhiteSpace( item.ResourceId ) )
				continue;

			for ( var i = 0; i < item.Amount; i++ )
			{
				if ( !matched && ItemWorldModelCatalog.HasVariant( item.ResourceId, plantModelPath ) )
				{
					var instance = SpawnDropPrefab( scene, item.ResourceId, 1, standAt, plant, inventoryDrop: false,
						sourceModelPath: plantModelPath, sourceScale: plantScale, sourceRotation: plantRotation );
					if ( instance is not null && instance.IsValid() )
					{
						matched = true;
						ApplyPop( instance );
						continue;
					}
				}

				var outward = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
				var at = burstOrigin + outward * Sandbox.Game.Random.Float( burstMinRadius, burstMaxRadius );
				var other = TrySpawnWorldDrop( scene, item.ResourceId, 1, at, plant, sourceModelPath: plantModelPath, sourceScale: plantScale );
				if ( other is not null && other.IsValid() )
					ApplyScatterBurst( other, outward );
			}
		}

		return matched;
	}

	/// <summary>A picked plant hops straight up a little and keeps its turn (no spin), so it lands where and as it stood.</summary>
	static void ApplyPop( GameObject instance )
	{
		var body = instance.Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return;

		body.MotionEnabled = true;
		body.Velocity = Vector3.Up * Sandbox.Game.Random.Float( 30f, 45f );
		body.AngularVelocity = Vector3.Zero;
	}

	/// <summary>
	/// Give loot singles a short outward toss so a burst doesn't land as one pile. The toss runs along the surface the drop was
	/// set on and lifts off it (on level ground: outward and up, as always), so on a slope it never drives into the hillside.
	/// It goes out with no spin, and its first touch holds its rotation (<see cref="WorldDroppedResource"/>), so it lands the
	/// way it flew (Mark 2026-12-15: the 1.5-5 rad/s roll still left half the drops turned over).
	/// </summary>
	public static void ApplyScatterBurst( GameObject instance, Vector3 outward )
	{
		var body = instance.Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return;

		var normal = instance.Components.Get<WorldDroppedResource>()?.SpawnSurfaceNormal ?? Vector3.Up;
		if ( normal.z < 0.1f )
			normal = Vector3.Up;   // nothing under it, or a wall: toss as on level ground
		else
			normal = normal.Normal;

		var flat = outward.WithZ( 0 );
		if ( flat.LengthSquared < 1e-8f )
			flat = Vector3.Forward;
		var dir = flat - normal * Vector3.Dot( flat, normal );   // outward, laid along the surface
		dir = dir.LengthSquared < 1e-8f ? Vector3.Forward : dir.Normal;

		body.MotionEnabled = true;
		body.Velocity = dir * Sandbox.Game.Random.Float( 25f, 55f )
		                + normal * Sandbox.Game.Random.Float( 15f, 40f );
		body.AngularVelocity = Vector3.Zero;
	}

	static bool TryGetPlayerDropSpawnTransform( GameObject owner, out Vector3 spawnPos, out Vector3 forward )
	{
		spawnPos = default;
		if ( !BuildViewCamera.TryGetHorizontalFacingForward( owner, out forward ) )
			return false;

		spawnPos = owner.WorldPosition
		           + forward * TerrainWorldUnits.MetersToEngine( 1f )
		           + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.05f );
		return true;
	}

	static void ApplyToss( GameObject instance, Vector3 throwDirection )
	{
		var body = instance.Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return;

		var dir = throwDirection.Normal;
		if ( dir.LengthSquared < 1e-8f )
			dir = Vector3.Forward;

		body.Velocity = dir * Sandbox.Game.Random.Float( 35f, 70f )
		                + Vector3.Up * Sandbox.Game.Random.Float( 18f, 40f );
		body.AngularVelocity = new Vector3(
			Sandbox.Game.Random.Float( -35f, 35f ),
			Sandbox.Game.Random.Float( -35f, 35f ),
			Sandbox.Game.Random.Float( -35f, 35f ) );
	}

	static bool TryBuildAimRay( GameObject owner, Vector2 screenPosition, out Vector3 origin, out Vector3 direction )
	{
		origin = default;
		direction = default;

		var cam = BuildViewCamera.Resolve( owner );
		if ( !cam.IsValid() )
			return BuildViewCamera.TryGetViewRay( owner, out origin, out direction );

		origin = cam.WorldPosition;

		var screenSize = Screen.Size;
		if ( screenSize.x < 1f || screenSize.y < 1f )
		{
			direction = cam.WorldRotation.Forward.Normal;
			return direction.LengthSquared > 1e-8f;
		}

		var ndcX = screenPosition.x / screenSize.x * 2f - 1f;
		var ndcY = 1f - screenPosition.y / screenSize.y * 2f;
		var fovRad = Math.Clamp( cam.FieldOfView, 20f, 110f ) * MathF.PI / 180f;
		var aspect = screenSize.x / screenSize.y;
		var tanHalfFov = MathF.Tan( fovRad * 0.5f );

		direction = (
			cam.WorldRotation.Forward
			+ cam.WorldRotation.Right * ( ndcX * tanHalfFov * aspect )
			+ cam.WorldRotation.Up * ( ndcY * tanHalfFov )
		).Normal;

		return direction.LengthSquared > 1e-8f;
	}
}
