using System;
using Sandbox;

namespace Survival;

/// <summary>
/// World pickup: an inventory drop, harvest / chop / mining loot, animal loot, a stuck arrow.
/// The magnet waits until it has lain on the ground: 0.25 s for loot (<see cref="PickupReady"/>). A stack dropped out of an
/// inventory waits 5 s for its dropper only - everyone else's magnet takes it as soon as it lands (Mark 2026-12-02,
/// was 5 s for everyone since 2026-11-16). Anyone can look at a drop and press E to take it once it has been out 2 s (<see cref="LookPickupDelaySeconds"/>)
/// (<see cref="PlayerHandHarvest"/> focus + <see cref="TryPickup(PlayerInventory, bool)"/> by hand).
/// It has a collider and a body only while it falls: once it lies still (<see cref="Settled"/>) both are switched
/// off on every machine, so a loose item never blocks or bumps anything (Mark 2026-11-23). Pickup is the registry
/// magnet (<see cref="PlayerHandHarvest"/>), never a trace.
/// </summary>
[Title( "World Dropped Resource" )]
public sealed class WorldDroppedResource : Component, Component.ICollisionListener
{
	const float LandedPickupDelaySeconds = 0.25f; // Mark 2026-12-17 playtest: 1 s on the ground was too long
	const float InventoryDropPickupDelaySeconds = 5f;
	const float MergeReadyDelaySeconds = 5f;

	/// <summary>Look + E waits this long after the drop appears, so a harvest burst does not flash a "Pick up" prompt while
	/// it flies (Mark 2026-12-16 Game doc prompt: "when we harvest something and it drops into the world that it doesnt
	/// prompt to pick up? That should be delayed by 2s"). Counted on each machine from the drop's own start.</summary>
	public const float LookPickupDelaySeconds = 2f;

	/// <summary>Angular damping from the first touch on, with the spin also cleared every fixed step from then
	/// (<see cref="OnFixedUpdate"/>): the drop slides to a stop where it lands instead of rolling down the slope or tipping
	/// over (Mark 2026-12-15 test: wood and resin rolled at up to 22 rad/s, picked mushrooms tipped over on a 36° slope).
	/// Its rest check then freezes it within a fifth of a second.</summary>
	const float LandedAngularDamping = 30f;

	[Sync, Property, Group( "Pickup" )]
	public string ResourceId { get; set; } = string.Empty;

	[Sync, Property, Group( "Pickup" )]
	public int Count { get; set; }

	/// <summary>Durability wear carried by a dropped tool (0 = fresh / not durable).</summary>
	[Sync, Property, Group( "Pickup" )]
	public int Wear { get; set; }

	/// <summary>Crafter display name carried by dropped equipment (empty = untracked).</summary>
	[Sync, Property, Group( "Pickup" )]
	public string CrafterName { get; set; } = string.Empty;

	/// <summary>Upgrade tier carried by dropped equipment (0 / 1 = as crafted).</summary>
	[Sync, Property, Group( "Pickup" )]
	public int Tier { get; set; }

	/// <summary>Stuck arrows / pinned drops — still magnet-pickupable, but never clump-merged.</summary>
	[Sync, Property, Group( "Pickup" )]
	public bool PreventMerge { get; set; }

	/// <summary>Host destroys this drop after this many seconds (0 = keep forever).</summary>
	[Property, Group( "Pickup" ), Title( "Despawn after (s)" )]
	public float DespawnAfterSeconds { get; set; }

	/// <summary>Host sets this once the drop has lain on the ground for its full pickup delay (the dropper's 5 s on an inventory drop).</summary>
	[Sync]
	public bool PickupReady { get; set; }

	/// <summary>Host sets this when the drop has come to rest (or the magnet takes it): its colliders and body go off everywhere.</summary>
	[Sync, Change( nameof( OnSettledChanged ) )]
	public bool Settled { get; set; }

	public bool IsAvailable => Count > 0 && Active && GameObject.IsValid() && GameObject.Enabled;

	/// <summary>Host, at spawn: the normal of the ground the drop was set down on (up when it started in the air); a scatter
	/// burst tosses it along and off that surface (<see cref="HeldStackWorldDrop.ApplyScatterBurst"/>).</summary>
	internal Vector3 SpawnSurfaceNormal { get; set; } = Vector3.Up;

	double _despawnAt = -1;

	internal bool IsHostAuthority =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	internal bool IsMergeAuthority => IsHostAuthority;

	/// <summary>True once this drop has sat long enough to clump with neighbors.</summary>
	internal bool IsReadyToMerge =>
		IsAvailable
		&& !PreventMerge
		&& _spawnedAt >= 0
		&& Time.NowDouble - _spawnedAt >= MergeReadyDelaySeconds;

	double _spawnedAt = -1;
	double _mergeEligibleAt = -1;
	double _landedAt = -1;
	bool _inventoryDrop;

	/// <summary>Host only: the pawn whose inventory this came out of (its magnet waits the 5 s; empty = nobody).</summary>
	Guid _dropperPawnId;

	Rigidbody _body;
	double _settledSince = -1;
	bool _touchedDown;
	bool _magnetBaseScaleCached;
	Vector3 _magnetBaseScale = Vector3.One;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		WorldDroppedResourceRegistry.Register( this );
	}

	protected override void OnDisabled()
	{
		WorldDroppedResourceRegistry.Unregister( this );
		base.OnDisabled();
	}

	public void Configure( string resourceId, int count, int wear = 0, string crafterName = null, int tier = 0 )
	{
		ResourceId = ResourceCatalog.NormalizeResourceId( resourceId );
		Count = Math.Max( 1, count );
		Wear = Math.Max( 0, wear );
		CrafterName = crafterName ?? string.Empty;
		Tier = Math.Max( 0, tier );
		MarkSpawnedIfNeeded();
		RefreshDespawnDeadline();
	}

	/// <summary>Host: seconds until this pile despawns, or null when it never does (world save).</summary>
	public float? DespawnSecondsLeft => _despawnAt > 0 ? (float)Math.Max( 0.0, _despawnAt - Time.NowDouble ) : null;

	/// <summary>Host: auto-delete after <paramref name="seconds"/> (stuck arrows, etc.).</summary>
	public void SetDespawnAfterSeconds( float seconds )
	{
		DespawnAfterSeconds = Math.Max( 0f, seconds );
		RefreshDespawnDeadline();
	}

	void RefreshDespawnDeadline()
	{
		if ( DespawnAfterSeconds <= 0f )
		{
			_despawnAt = -1;
			return;
		}

		_despawnAt = Time.NowDouble + DespawnAfterSeconds;
	}

	/// <summary>
	/// Host: a unit dropped out of an inventory waits <see cref="InventoryDropPickupDelaySeconds"/> on the ground, not 1 s,
	/// and never clumps with its neighbours (a dumped stack stays a visible spread of singles).
	/// </summary>
	public void MarkInventoryDrop( GameObject dropperPawn = null )
	{
		_inventoryDrop = true;
		_dropperPawnId = dropperPawn.IsValid() ? dropperPawn.Id : Guid.Empty;
		PreventMerge = true;
	}

	public void OnCollisionStart( Collision collision )
	{
		MarkLanded();
		HoldRotationOnFirstTouch();
	}

	/// <summary>Host, first touch: stop the spin and keep it from building up again, so a round piece (a log, a resin lump)
	/// can't roll and a tall one (a picked mushroom) can't tip before it settles.</summary>
	void HoldRotationOnFirstTouch()
	{
		if ( _touchedDown || !IsHostAuthority )
			return;

		_touchedDown = true;
		if ( _body is null || !_body.IsValid() )
			_body = Components.Get<Rigidbody>();
		if ( _body is null || !_body.IsValid() || !_body.MotionEnabled )
			return;

		_body.AngularVelocity = Vector3.Zero;
		_body.AngularDamping = LandedAngularDamping;
	}

	void MarkLanded()
	{
		if ( _landedAt < 0 && IsHostAuthority )
			_landedAt = Time.NowDouble;
	}

	void TickPickupReady()
	{
		// No moving body (stuck arrow, frozen pile) = already lying where it will be picked up.
		if ( _landedAt < 0 && (_body is null || !_body.IsValid() || !_body.MotionEnabled) )
			MarkLanded();

		if ( PickupReady || _landedAt < 0 )
			return;

		var delay = _inventoryDrop ? InventoryDropPickupDelaySeconds : LandedPickupDelaySeconds;
		if ( Time.NowDouble - _landedAt >= delay )
			PickupReady = true;
	}

	public int StackCount => Math.Max( 0, Count );

	protected override void OnStart()
	{
		base.OnStart();
		_body = Components.Get<Rigidbody>();
		MarkSpawnedIfNeeded();
		if ( Settled )
			DisablePhysics();   // joined after it landed
	}

	void MarkSpawnedIfNeeded()
	{
		if ( _spawnedAt >= 0 )
			return;

		_spawnedAt = Time.NowDouble;
		_mergeEligibleAt = _spawnedAt + MergeReadyDelaySeconds;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();

		if ( !IsHostAuthority || Count <= 0 )
			return;

		if ( _despawnAt > 0 && Time.NowDouble >= _despawnAt )
		{
			Count = 0;
			if ( GameObject.IsValid() )
				GameObject.Destroy();
			return;
		}

		if ( _mergeEligibleAt > 0 && Time.NowDouble >= _mergeEligibleAt )
		{
			_mergeEligibleAt = -1;
			WorldDroppedResourceMerge.TryMergeCluster( this );
		}

		if ( _body is null || !_body.IsValid() )
			_body = Components.Get<Rigidbody>();

		TickPickupReady();

		if ( _body is null || !_body.IsValid() || !_body.MotionEnabled )
			return;

		// Once it has touched down it slides and never turns: damping alone still let a log or resin lump that hit the
		// ground moving fast turn over (PC test 2026-12-15, 9 of 22 past 90 degrees), so the spin is cleared every step.
		if ( _touchedDown )
			_body.AngularVelocity = Vector3.Zero;

		if ( _body.Sleeping )
		{
			FreezeMotion();
			return;
		}

		var speed = _body.Velocity.Length;
		var spin = _body.AngularVelocity.Length;
		if ( speed > 10f || spin > 25f )
		{
			_settledSince = -1;
			return;
		}

		if ( _settledSince < 0 )
			_settledSince = Time.NowDouble;

		if ( Time.NowDouble - _settledSince < 0.2 )
			return;

		FreezeMotion();
	}

	void FreezeMotion()
	{
		if ( _body is null || !_body.IsValid() )
			return;

		_body.Velocity = Vector3.Zero;
		_body.AngularVelocity = Vector3.Zero;
		_body.MotionEnabled = false;
		_settledSince = -1;
		MarkLanded();
		Settle();
		WorldDroppedResourceMerge.TryMergeCluster( this );
	}

	/// <summary>Host: the fall is over - from here the drop is a model with no collider and no body.</summary>
	void Settle()
	{
		Settled = true;
		DisablePhysics();
	}

	void OnSettledChanged( bool oldValue, bool newValue )
	{
		if ( newValue )
			DisablePhysics();
	}

	void DisablePhysics()
	{
		foreach ( var collider in Components.GetAll<Collider>( FindMode.EverythingInSelf ) )
		{
			if ( collider is not null && collider.IsValid() )
				collider.Enabled = false;
		}

		var body = Components.Get<Rigidbody>( FindMode.EverythingInSelf );
		if ( body is not null && body.IsValid() )
			body.Enabled = false;
	}

	/// <summary>
	/// Host: stop the fall and move toward a magnet target (loot vacuum). Safe to call every frame.
	/// </summary>
	public void AttractToward( Vector3 worldTarget, float maxStep, float shrinkStartDistance )
	{
		if ( !IsAvailable || maxStep <= 0f )
			return;

		if ( _body is null || !_body.IsValid() )
			_body = Components.Get<Rigidbody>();

		if ( !Settled )
		{
			if ( _body is not null && _body.IsValid() )
			{
				_body.Velocity = Vector3.Zero;
				_body.AngularVelocity = Vector3.Zero;
				_body.MotionEnabled = false;
			}

			Settle();
		}

		if ( !_magnetBaseScaleCached )
		{
			_magnetBaseScale = GameObject.LocalScale;
			_magnetBaseScaleCached = true;
		}

		var pos = GameObject.WorldPosition;
		var delta = worldTarget - pos;
		var dist = delta.Length;
		if ( dist <= 1e-4f )
		{
			GameObject.WorldPosition = worldTarget;
			return;
		}

		var step = Math.Min( dist, maxStep );
		GameObject.WorldPosition = pos + (delta / dist) * step;

		if ( shrinkStartDistance > 1e-3f )
		{
			var shrink = Math.Clamp( dist / shrinkStartDistance, 0.2f, 1f );
			GameObject.LocalScale = _magnetBaseScale * shrink;
		}
	}

	/// <summary>
	/// Host: may this inventory's magnet take the drop now? Loot after its 1 s on the ground; an inventory drop as soon as it
	/// lands for everyone but its dropper, who waits the 5 s so a toss is not scooped straight back up.
	/// </summary>
	public bool CanPickupInto( PlayerInventory inventory ) =>
		IsMagnetReadyFor( inventory )
		&& CanTakeInto( inventory );

	/// <summary>Room and availability only, no delay: what the magnet checks after its own ground delay.</summary>
	public bool CanTakeInto( PlayerInventory inventory ) =>
		IsAvailable
		&& inventory is not null
		&& inventory.CanAcceptResource( ResourceId, StackCount );

	/// <summary>Has the drop been out for <see cref="LookPickupDelaySeconds"/>? Gates the look + E prompt and its host check.</summary>
	public bool LookPickupOpen =>
		_spawnedAt >= 0 && Time.NowDouble - _spawnedAt >= LookPickupDelaySeconds;

	/// <summary>What a look + E pickup needs (client prompt + host check): room, and the 2 s since the drop appeared.</summary>
	public bool CanTakeByHandInto( PlayerInventory inventory ) =>
		LookPickupOpen && CanTakeInto( inventory );

	bool IsMagnetReadyFor( PlayerInventory inventory )
	{
		if ( PickupReady )
			return true;

		return _inventoryDrop && _landedAt >= 0 && inventory is not null && !IsDropper( inventory.GameObject );
	}

	bool IsDropper( GameObject pawn ) =>
		_dropperPawnId != Guid.Empty && pawn.IsValid() && pawn.Id == _dropperPawnId;

	/// <summary>Host: bank the drop. <paramref name="byHand"/> = a look + E pickup, which skips the magnet's ground delay.</summary>
	public bool TryPickup( PlayerInventory inventory, bool byHand = false )
	{
		if ( !IsHostAuthority || !(byHand ? CanTakeByHandInto( inventory ) : CanPickupInto( inventory )) )
			return false;

		if ( !inventory.HostTryAddResource( ResourceId, StackCount, Wear, CrafterName, Tier ) )
			return false;

		Count = 0;
		GameObject.Destroy();
		return true;
	}
}
