using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Console helpers for filming and testing vehicles from the editor, which cannot press keys (same
/// idea as the <c>swing</c> hack): <c>vehicle_spawn</c> drops a dune buggy in front of the local pawn
/// through the normal hammer placement path, <c>vehicle_enter</c> / <c>vehicle_exit</c> seat and
/// unseat the local pawn, <c>vehicle_fuel [n]</c> fills the tank, and
/// <c>vehicle_drive &lt;throttle&gt; &lt;steer&gt; [seconds]</c> holds simulated pedals and wheel for the
/// local driver. Host / offline only, like the other hacks.
/// </summary>
public static partial class VehicleDevCommands
{
	static float _simThrottle;
	static float _simSteer;
	static double _simUntilGlobal;
	static Vehicle _simVehicle;

	/// <summary>
	/// <see cref="Vehicle"/> input tick on the simulating machine: simulated pedals for THIS vehicle while a
	/// <c>vehicle_drive</c> hold or a scripted test targets it. No driver is needed (2026-10-06: the tests
	/// run on an empty buggy so tuning does not borrow Mark's pawn while he plays); other vehicles ignore it.
	/// </summary>
	public static bool TryGetSimulatedInput( Vehicle vehicle, out float throttle, out float steer )
	{
		throttle = 0f;
		steer = 0f;

		if ( _test is not null )
			return ReferenceEquals( _test.Vehicle, vehicle ) && _test.Tick( out throttle, out steer );

		if ( !ReferenceEquals( _simVehicle, vehicle ) || RealTime.GlobalNow >= _simUntilGlobal )
			return false;

		throttle = _simThrottle;
		steer = _simSteer;
		return true;
	}

	static ScriptedTest _test;

	/// <summary>
	/// Usage: <c>vehicle_test</c> — on the local driver's vehicle, runs a timed script and logs the numbers
	/// the console cannot time by hand: (1) full throttle 3 s, (2) S while rolling for 1.2 s — must brake,
	/// never reverse, (3) S from a stop for 3 s — must reverse, (4) W + A for 3 s — turns left, chassis
	/// stays upright, (5) fuel burn with the tank timer shortened to 2 s per unit.
	/// </summary>
	[ConCmd( "vehicle_test" )]
	public static void ConCmdTest()
	{
		var vehicle = FindTestVehicle( "vehicle_test" );
		if ( vehicle is null )
			return;

		_test = new ScriptedTest( vehicle );
		Log.Info( "[Vehicle] test started." );
	}

	/// <summary>The vehicle a scripted test or <c>vehicle_drive</c> acts on: the one the local pawn drives, else the nearest (driverless — the host simulates it).</summary>
	static Vehicle FindTestVehicle( string command )
	{
		var pawn = FindLocalPawn();
		var vehicle = pawn?.Components.Get<PlayerMovement>()?.SeatedVehicle;
		if ( vehicle is null || !vehicle.IsValid() )
			vehicle = FindNearestVehicle( pawn );
		if ( vehicle is null || !vehicle.IsValid() )
		{
			Log.Warning( $"[Vehicle] {command}: no vehicle in the scene (vehicle_spawn first)." );
			return null;
		}

		if ( !vehicle.IsSimulatingMachine )
		{
			Log.Warning( $"[Vehicle] {command}: this machine does not simulate {vehicle.DisplayName} (owned by {vehicle.GameObject.Network?.Owner?.DisplayName ?? "?"})." );
			return null;
		}

		return vehicle;
	}

	class ScriptedTest
	{
		protected readonly Vehicle _vehicle;
		public Vehicle Vehicle => _vehicle;
		readonly float _savedSecondsPerUnit;
		int _fuelAtStart;
		int _phase;
		double _phaseStartedAt = -1;
		float _minSignedSpeedWhileBraking = float.MaxValue;
		float _speedAtBrakeEnd;
		float _reverseSpeed;
		float _yawAtTurnStart;
		float _yawAccumulated;
		float _lastYaw;
		float _minUpZ = 1f;
		float _peakSpeed;
		float _nextSampleAt;

		public ScriptedTest( Vehicle vehicle )
		{
			_vehicle = vehicle;
			_savedSecondsPerUnit = vehicle.SecondsPerFuelUnit;
			_fuelAtStart = -1;

			// Known stretch of testscene1 ground, facing +x: the full-throttle leg covers ~80 m.
			var start = new Vector3( 600f, 0f, 0f );
			var tr = vehicle.Scene.Trace.Ray( start + Vector3.Up * 400f, start - Vector3.Up * 400f )
				.IgnoreGameObjectHierarchy( vehicle.GameObject )
				.WithoutTags( "player", "trigger", "worlddrop" )
				.Run();
			var rest = TerrainWorldUnits.MetersToEngine( vehicle.SuspensionLengthMeters + vehicle.WheelRadiusMeters );
			vehicle.WorldPosition = ( tr.Hit ? tr.HitPosition : start ) + Vector3.Up * rest;
			vehicle.WorldRotation = Rotation.Identity;
			vehicle.GameObject.Transform.ClearInterpolation();
			var body = vehicle.Components.Get<Rigidbody>();
			if ( body is not null && body.IsValid() )
			{
				body.Velocity = Vector3.Zero;
				body.AngularVelocity = Vector3.Zero;
			}
		}

		public bool Tick( out float throttle, out float steer )
		{
			throttle = 0f;
			steer = 0f;
			if ( _vehicle is null || !_vehicle.IsValid() )
			{
				_test = null;
				return false;
			}

			var now = RealTime.GlobalNow;
			if ( _phaseStartedAt < 0 )
			{
				_phaseStartedAt = now;
				_nextSampleAt = 0f;
			}
			var t = (float)( now - _phaseStartedAt );
			var speed = _vehicle.SyncedSpeedMetersPerSecond;
			_minUpZ = Math.Min( _minUpZ, _vehicle.WorldRotation.Up.z );
			if ( _fuelAtStart < 0 )
			{
				_fuelAtStart = _vehicle.FuelUnits;
				_lastYaw = _vehicle.WorldRotation.Yaw();
			}
			var yawNow = _vehicle.WorldRotation.Yaw();
			_yawAccumulated += MathX.DeltaDegrees( _lastYaw, yawNow );
			_lastYaw = yawNow;

			if ( t >= _nextSampleAt )
			{
				_nextSampleAt += 0.5f;
				Log.Info( $"[Vehicle test]   phase {_phase + 1} t={t:0.0}s speed={speed:0.00} m/s yaw={_vehicle.WorldRotation.Yaw():0} up.z={_vehicle.WorldRotation.Up.z:0.00} fuel={_vehicle.FuelUnits} {_vehicle.DebugWheels()}" );
			}

			OnTick( speed );

			if ( GetType() != typeof( ScriptedTest ) )
			{
				var keep = RunPhases( t, speed, out throttle, out steer );
				if ( !keep )
					_test = null;
				return keep;
			}

			switch ( _phase )
			{
				case 0:   // full throttle
					throttle = 1f;
					_peakSpeed = Math.Max( _peakSpeed, speed );
					if ( t >= 3f )
					{
						Log.Info( $"[Vehicle test] 1 throttle 3 s: {speed:0.0} m/s ({speed * 2.23694f:0} mph), peak {_peakSpeed:0.0}" );
						Next();
					}
					return true;
				case 1:   // S while rolling: brake, no reverse
					throttle = -1f;
					_minSignedSpeedWhileBraking = Math.Min( _minSignedSpeedWhileBraking, speed );
					if ( t >= 1.2f )
					{
						_speedAtBrakeEnd = speed;
						Log.Info( $"[Vehicle test] 2 S while rolling 1.2 s: end {speed:0.00} m/s (reverse after the stop is by design when S stays held; the samples above must show speed falling to ~0 before it goes negative)" );
						Next();
					}
					return true;
				case 2:   // let go briefly so the stopped band is clean
					if ( t >= 0.4f )
						Next();
					return true;
				case 3:   // S from a stop: reverse
					throttle = -1f;
					_reverseSpeed = Math.Min( _reverseSpeed, speed );
					if ( t >= 3f )
					{
						var ok = _reverseSpeed < -2f;
						Log.Info( $"[Vehicle test] 3 S from stop 3 s: {speed:0.0} m/s — {( ok ? "OK reverses" : "FAIL no reverse" )}" );
						_yawAtTurnStart = _yawAccumulated;
						Next();
					}
					return true;
				case 4:   // W + A: turn left, stay upright
					throttle = 1f;
					steer = 1f;
					if ( t >= 3f )
					{
						var dyaw = _yawAccumulated - _yawAtTurnStart;   // accumulated, so a spin past 180° still reads right
						Log.Info( $"[Vehicle test] 4 W+A 3 s: yaw change {dyaw:0} deg (positive = left), speed {speed:0.0} m/s, lowest up.z {_minUpZ:0.00} — {( dyaw > 10f ? "OK turns" : "FAIL no turn" )} / {( _minUpZ > 0.9f ? "OK upright" : "FAIL leaned" )}" );
						_vehicle.SecondsPerFuelUnit = 2f;
						Next();
					}
					return true;
				case 5:   // fuel burn at 2 s / unit for 5 s of throttle
					throttle = 1f;
					if ( t >= 5f )
					{
						_vehicle.SecondsPerFuelUnit = _savedSecondsPerUnit;
						Log.Info( $"[Vehicle test] 5 fuel: {_fuelAtStart} -> {_vehicle.FuelUnits} after 5 s at 2 s/unit — {( _vehicle.FuelUnits <= _fuelAtStart - 2 ? "OK burns" : "FAIL no burn" )}" );
						Log.Info( "[Vehicle test] done." );
						_test = null;
					}
					return true;
			}

			_test = null;
			return false;
		}

		protected int Phase => _phase;

		protected void NextPhase() => Next();

		void Next()
		{
			_phase++;
			_phaseStartedAt = -1;
		}

		/// <summary>Per-step hook before the phase switch (the demo moves its camera here).</summary>
		protected virtual void OnTick( float speed ) { }

		/// <summary>Override to replace the phase script; return false when finished.</summary>
		protected virtual bool RunPhases( float t, float speed, out float throttle, out float steer )
		{
			throttle = 0f;
			steer = 0f;
			return false;
		}
	}

	/// <summary>Usage: <c>vehicle_stash &lt;resourceId&gt; [count]</c> — host drops a stack into the nearest vehicle's storage (wreck-drop test).</summary>
	[ConCmd( "vehicle_stash" )]
	public static void ConCmdStash( string resourceId = "resource_woodBasic", int count = 5 )
	{
		if ( Networking.IsActive && !Networking.IsHost )
			return;

		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		var storage = vehicle?.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );
		if ( storage is null )
		{
			Log.Warning( "[Vehicle] vehicle_stash: no vehicle storage nearby." );
			return;
		}

		var placed = storage.HostDepositStack( resourceId, Math.Max( 1, count ) );
		Log.Info( $"[Vehicle] stashed {placed} x {resourceId}." );
	}

	/// <summary>Usage: <c>vehicle_storage</c> — opens the nearest vehicle's storage box on the local pawn's screen (UI check).</summary>
	[ConCmd( "vehicle_storage" )]
	public static void ConCmdStorage()
	{
		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		var storage = vehicle?.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );
		var interaction = pawn?.Components.Get<PlayerInventoryInteraction>();
		if ( storage is null || interaction is null )
		{
			Log.Warning( "[Vehicle] vehicle_storage: no pawn or no vehicle storage nearby." );
			return;
		}

		interaction.DevOpenContainer( storage );
		Log.Info( "[Vehicle] storage opened." );
	}

	/// <summary>
	/// Usage: <c>vehicle_hullnet [slots]</c> — host: the nearest vehicle's hull-net state (slots taken, crates shown); with a
	/// number, its storage is REPLACED by that many slots holding one stone each (the rest emptied), to step through the
	/// crate counts (Mark 2026-12-16: one crate per 20 % of the slots taken).
	/// </summary>
	[ConCmd( "vehicle_hullnet" )]
	public static void ConCmdHullNet( int slots = -1 )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_hullnet: host only." );
			return;
		}

		var vehicle = FindNearestVehicle( FindLocalPawn() );
		var storage = vehicle?.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );
		if ( storage is null || !vehicle.HasHullNet )
		{
			Log.Warning( "[Vehicle] vehicle_hullnet: no vehicle with a hull net nearby." );
			return;
		}

		if ( slots >= 0 )
		{
			var fill = new List<InventorySlot>();
			for ( var i = 0; i < Math.Min( slots, storage.SlotCount ); i++ )
				fill.Add( new InventorySlot { ResourceId = "resource_stone", Count = 1 } );
			storage.HostLoadSlots( fill );
		}

		var used = 0;
		for ( var i = 0; i < storage.SlotCount; i++ )
		{
			if ( !storage.GetSlot( i ).IsEmpty )
				used++;
		}

		Log.Info( $"[Vehicle] hull net: {used} / {storage.SlotCount} slots taken -> {vehicle.HullNetCrates} crates." );
	}

	/// <summary>
	/// Usage: <c>vehicle_upgrade [id|all|clear]</c> — host: the nearest ship's upgrades (Mark 2026-12-16, <c>ship_upgrades.json</c>).
	/// No argument lists them with owned / not; an id gives it for free (its requirement too), <c>all</c> gives every one,
	/// <c>clear</c> takes them all off again (the hold keeps any slot that still holds an item).
	/// </summary>
	[ConCmd( "vehicle_upgrade" )]
	public static void ConCmdUpgrade( string id = "" )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_upgrade: host only." );
			return;
		}

		var vehicle = FindNearestVehicle( FindLocalPawn() );
		if ( vehicle is null || !vehicle.HasShipUpgrades )
		{
			Log.Warning( "[Vehicle] vehicle_upgrade: no ship (a vehicle with a hull net) nearby." );
			return;
		}

		id = id?.Trim() ?? string.Empty;
		if ( string.Equals( id, "clear", StringComparison.OrdinalIgnoreCase ) )
		{
			vehicle.HostClearShipUpgrades();
		}
		else if ( string.Equals( id, "all", StringComparison.OrdinalIgnoreCase ) )
		{
			// File order puts a requirement before what needs it; two passes cover a file that does not.
			for ( var pass = 0; pass < 2; pass++ )
			{
				foreach ( var upgrade in ShipUpgradeCatalog.All )
					vehicle.HostTryBuyShipUpgrade( null, upgrade.Id, free: true );
			}
		}
		else if ( id.Length > 0 )
		{
			if ( !ShipUpgradeCatalog.TryGet( id, out var upgrade ) )
			{
				Log.Warning( $"[Vehicle] vehicle_upgrade: no upgrade '{id}' in ship_upgrades.json." );
				return;
			}

			if ( !string.IsNullOrWhiteSpace( upgrade.Requires ) )
				vehicle.HostTryBuyShipUpgrade( null, upgrade.Requires, free: true );
			vehicle.HostTryBuyShipUpgrade( null, upgrade.Id, free: true );
		}

		var storage = vehicle.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );
		foreach ( var upgrade in ShipUpgradeCatalog.All )
			if ( vehicle.ShipUpgradeFits( upgrade ) )
				Log.Info( $"[Vehicle]   {( vehicle.OwnsShipUpgrade( upgrade.Id ) ? "[x]" : "[ ]" )} {upgrade.Id} - {upgrade.DisplayName}" );
		Log.Info( $"[Vehicle] {vehicle.DisplayName}: hold {storage?.SlotCount ?? 0} slots, top speed {vehicle.MaxSpeedMetersPerSecond * 2.23694f:0.#} mph, hover {vehicle.HoverMinHeightMeters:0.##} m, crank {vehicle.HoverSpinUpSeconds:0.##} s." );
	}

	/// <summary>Usage: <c>vehicle_damage [amount]</c> — hits the nearest vehicle through its DamageReceiver (the melee / arrow path).</summary>
	[ConCmd( "vehicle_damage" )]
	public static void ConCmdDamage( float amount = 10f )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_damage: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		var receiver = vehicle?.Components.Get<DamageReceiver>();
		if ( vehicle is null || receiver is null )
		{
			Log.Warning( "[Vehicle] vehicle_damage: no vehicle with a DamageReceiver." );
			return;
		}

		var removed = receiver.TakeDamage( amount, pawn?.Components.Get<PlayerCombat>() );
		Log.Info( $"[Vehicle] damage {amount:0} -> removed {removed:0}, hp now {( vehicle.IsValid() ? vehicle.Health : 0f ):0}, broken={( vehicle.IsValid() && vehicle.IsBroken )}" );
	}

	/// <summary>Usage: <c>vehicle_blueprint [pieceId] [metersAhead]</c> — lay a vehicle down as a blueprint, the way the hammer does.</summary>
	[ConCmd( "vehicle_blueprint" )]
	public static void ConCmdBlueprint( string pieceId = "vehicle_skiff", float metersAhead = 5f ) => Spawn( pieceId, metersAhead, blueprint: true );

	/// <summary>
	/// Usage: <c>vehicle_build [part|all|pay]</c> — on the nearest vehicle blueprint: build one part by index or
	/// every part for free (default), or <c>pay</c> to build the next open part out of the local pawn's bag
	/// through the same host path as the E press.
	/// </summary>
	[ConCmd( "vehicle_build" )]
	public static void ConCmdBuild( string what = "all" )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_build: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		if ( vehicle is null || !vehicle.IsUnderConstruction )
		{
			Log.Warning( "[Vehicle] vehicle_build: the nearest vehicle is not a blueprint (vehicle_blueprint first)." );
			return;
		}

		if ( string.Equals( what, "pay", StringComparison.OrdinalIgnoreCase ) )
		{
			var parts = vehicle.ConstructionParts;
			var built = false;
			for ( var i = 0; i < parts.Count && !built; i++ )
			{
				if ( vehicle.IsPartBuilt( i ) )
					continue;
				built = vehicle.HostTryBuildPart( pawn, i );
				Log.Info( $"[Vehicle] vehicle_build pay: part {i} '{parts[i].Id}' -> {( built ? "built" : "refused (materials or order)" )}" );
				if ( !built )
					break;
			}
		}
		else
		{
			vehicle.HostDevBuildParts( int.TryParse( what, out var index ) ? index : -1 );
		}

		Log.Info( $"[Vehicle] {( vehicle.IsValid() ? vehicle.DebugConstruction() : "gone" )}" );
	}

	/// <summary>
	/// Usage: <c>vehicle_crank [on|hold|off] [seconds]</c> on the nearest crank-started hover engine (the Skiff): <c>on</c>
	/// (default) puts the rotor at speed at once, <c>hold</c> turns the crank as if E were held for that long (default 3.5 s;
	/// under the crank time it runs back down), <c>off</c> pulls the brake. Logs the engine readout.
	/// </summary>
	[ConCmd( "vehicle_crank" )]
	public static void ConCmdCrank( string mode = "on", float seconds = 3.5f )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_crank: host only." );
			return;
		}

		var vehicle = FindNearestVehicle( FindLocalPawn() );
		if ( vehicle is null || !vehicle.HoverCrankStart )
		{
			Log.Warning( "[Vehicle] vehicle_crank: the nearest vehicle has no crank." );
			return;
		}

		if ( string.Equals( mode, "hold", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( !vehicle.HostDevCrank( seconds ) )
				Log.Warning( $"[Vehicle] vehicle_crank hold: {vehicle.DisplayName} cannot be cranked now (running, braking, wrecked or a blueprint)." );
		}
		else
		{
			vehicle.HostSetHoverEngine( !string.Equals( mode, "off", StringComparison.OrdinalIgnoreCase ) );
		}

		Log.Info( $"[Vehicle] {vehicle.DisplayName} {vehicle.DebugHover()}" );
	}

	[ConCmd( "vehicle_spawn" )]
	public static void ConCmdSpawn( string pieceId = "vehicle_dune_buggy", float metersAhead = 5f ) => Spawn( pieceId, metersAhead, blueprint: false );

	/// <summary>Usage: <c>spawn_barge [metersAhead] [blueprint 0|1]</c> — a finished Barge (or its blueprint) far enough ahead that its 25 m hull clears the pawn.</summary>
	[ConCmd( "spawn_barge" )]
	public static void ConCmdSpawnBarge( float metersAhead = 18f, int blueprint = 0 ) => Spawn( "vehicle_barge", metersAhead, blueprint: blueprint != 0 );

	static void Spawn( string pieceId, float metersAhead, bool blueprint )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_spawn: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		if ( pawn is null )
		{
			Log.Warning( "[Vehicle] vehicle_spawn: no local player pawn." );
			return;
		}

		var forward = pawn.WorldRotation.Forward.WithZ( 0f ).Normal;
		if ( forward.LengthSquared < 0.01f )
			forward = Vector3.Forward;

		var ahead = pawn.WorldPosition + forward * TerrainWorldUnits.MetersToEngine( Math.Max( 2f, metersAhead ) );
		var tr = pawn.Scene.Trace.Ray( ahead + Vector3.Up * 200f, ahead - Vector3.Up * 400f )
			.IgnoreGameObjectHierarchy( pawn )
			.WithoutTags( "player", "trigger" )
			.Run();
		var ground = tr.Hit ? tr.HitPosition : ahead;
		var sit = BuildModuleDimensions.GetGroundSitHalfExtent( pieceId, Rotation.FromYaw( pawn.WorldRotation.Yaw() ) );
		var transform = new Transform( ground + Vector3.Up * sit, Rotation.FromYaw( pawn.WorldRotation.Yaw() ) );

		if ( !BuildAuthority.HostPlacePiece( pawn.Scene, pieceId, transform, blueprint, out var spawned ) || spawned is null )
		{
			Log.Warning( $"[Vehicle] vehicle_spawn: HostPlacePiece failed for '{pieceId}'." );
			return;
		}

		Log.Info( $"[Vehicle] spawned {spawned.Name} at {spawned.WorldPosition}." );
	}

	[ConCmd( "vehicle_enter" )]
	public static void ConCmdEnter()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_enter: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		if ( pawn is null || vehicle is null )
		{
			Log.Warning( "[Vehicle] vehicle_enter: no pawn or no vehicle in the scene." );
			return;
		}

		var ok = vehicle.HostTryEnter( pawn );
		Log.Info( ok ? $"[Vehicle] entered {vehicle.DisplayName} (seat {vehicle.GetSeatIndexOf( pawn.Id )})." : "[Vehicle] vehicle_enter: refused (full, wrecked or already seated)." );
	}

	/// <summary>Usage: <c>vehicle_flip [roof|wheels|front|back]</c> — the local pawn presses "Flip" on the nearest vehicle (host only; same path as E). With a side named, the pawn is first stood 1.2 m off that face of the hull (roof = the side the roof faces, which rolls it onto its wheels) so the shove direction can be tested without a mouse.</summary>
	[ConCmd( "vehicle_flip" )]
	public static void ConCmdFlip( string from = "" )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_flip: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		if ( pawn is null || vehicle is null )
		{
			Log.Warning( "[Vehicle] vehicle_flip: no pawn or no vehicle in the scene." );
			return;
		}

		if ( !string.IsNullOrWhiteSpace( from ) )
		{
			var rot = vehicle.WorldRotation;
			var dir = from.ToLowerInvariant() switch
			{
				"roof" => rot.Up.WithZ( 0f ),
				"wheels" => -rot.Up.WithZ( 0f ),
				"front" => rot.Forward.WithZ( 0f ),
				"back" => -rot.Forward.WithZ( 0f ),
				_ => Vector3.Zero,
			};
			if ( dir.LengthSquared < 1e-3f )
			{
				Log.Warning( $"[Vehicle] vehicle_flip: '{from}' is not a side (roof / wheels / front / back) or that face points straight up." );
				return;
			}

			dir = dir.Normal;
			var bounds = vehicle.GameObject.GetBounds();
			var ext = bounds.Extents;
			var reach = MathF.Abs( dir.x ) * ext.x + MathF.Abs( dir.y ) * ext.y + TerrainWorldUnits.MetersToEngine( 1.2f );
			var at = bounds.Center + dir * reach;
			var tr = pawn.Scene.Trace.Ray( at + Vector3.Up * 100f, at - Vector3.Up * 300f )
				.IgnoreGameObjectHierarchy( vehicle.GameObject )
				.WithoutTags( "player", "trigger", "worlddrop" )
				.Run();
			pawn.WorldPosition = ( tr.Hit ? tr.HitPosition : at ) + Vector3.Up * 2f;
			pawn.Transform.ClearInterpolation();
			var pawnBody = pawn.Components.Get<Rigidbody>();
			if ( pawnBody is not null && pawnBody.IsValid() )
				pawnBody.Velocity = Vector3.Zero;
		}

		var ok = vehicle.HostTryFlip( pawn );
		Log.Info( ok ? $"[Vehicle] flip push on {vehicle.DisplayName} from {pawn.WorldPosition} (up={vehicle.WorldRotation.Up})." : $"[Vehicle] vehicle_flip: refused (flipped={vehicle.IsFlipped}, seated, wrecked or cooling down)." );
	}

	/// <summary>Usage: <c>vehicle_tip [side|roof]</c> — lays the nearest vehicle on its side (roll 90°) or roof (180°), lifted 1.5 m so physics settles it; then <c>vehicle_flip</c> shoves it from where the pawn stands.</summary>
	[ConCmd( "vehicle_tip" )]
	public static void ConCmdTip( string how = "side" )
	{
		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		if ( vehicle is null )
		{
			Log.Warning( "[Vehicle] vehicle_tip: no vehicle in the scene." );
			return;
		}

		var roll = string.Equals( how, "roof", StringComparison.OrdinalIgnoreCase ) ? 180f : 90f;
		vehicle.WorldRotation = Rotation.FromYaw( vehicle.WorldRotation.Yaw() ) * Rotation.FromRoll( roll );
		vehicle.WorldPosition += Vector3.Up * TerrainWorldUnits.MetersToEngine( 1.5f );
		vehicle.GameObject.Transform.ClearInterpolation();
		var body = vehicle.Components.Get<Rigidbody>();
		if ( body is not null && body.IsValid() )
		{
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.Sleeping = false;
		}

		Log.Info( $"[Vehicle] tipped {vehicle.DisplayName} onto its {( roll > 100f ? "roof" : "side" )}." );
	}

	[ConCmd( "vehicle_exit" )]
	public static void ConCmdExit()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_exit: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		if ( pawn is null )
			return;

		Vehicle.HostEjectIfSeated( pawn );
		Log.Info( "[Vehicle] exit requested." );
	}

	[ConCmd( "vehicle_fuel" )]
	public static void ConCmdFuel( int units = 5 )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Vehicle] vehicle_fuel: host only." );
			return;
		}

		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		if ( vehicle is not null && !vehicle.UsesFuel )
		{
			Log.Warning( $"[Vehicle] vehicle_fuel: {vehicle.DisplayName} takes no fuel." );
			return;
		}

		var storage = vehicle?.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );
		if ( vehicle is null || storage is null )
		{
			Log.Warning( "[Vehicle] vehicle_fuel: no vehicle with storage nearby." );
			return;
		}

		var added = storage.HostTryDepositIntoSlot( storage.RestrictedSlotIndex, vehicle.FuelResourceId, Math.Max( 1, units ) );
		Log.Info( $"[Vehicle] tank now holds {storage.GetSlot( storage.RestrictedSlotIndex ).Count} (added {added})." );
	}

	/// <summary>
	/// Usage: <c>vehicle_hover [meters]</c> — on the nearest / driven hover platform: with a number, set the
	/// target height (clamped to its min / max); without, print the hover readout (target, measured
	/// clearance, tilt, spin, speed).
	/// </summary>
	[ConCmd( "vehicle_hover" )]
	public static void ConCmdHover( float meters = -1f )
	{
		var vehicle = FindTestVehicle( "vehicle_hover" );
		if ( vehicle is null )
			return;

		if ( !vehicle.IsHover )
		{
			Log.Warning( $"[Vehicle] vehicle_hover: {vehicle.DisplayName} is not a hover vehicle." );
			return;
		}

		if ( meters >= 0f )
			vehicle.SetHoverTargetHeight( meters );
		Log.Info( $"[Vehicle] {vehicle.DisplayName}: {vehicle.DebugHover()}" );
	}

	[ConCmd( "vehicle_drive" )]
	public static void ConCmdDrive( float throttle = 1f, float steer = 0f, float seconds = 3f )
	{
		_simVehicle = FindTestVehicle( "vehicle_drive" );
		if ( _simVehicle is null )
			return;

		_simThrottle = Math.Clamp( throttle, -1f, 1f );
		_simSteer = Math.Clamp( steer, -1f, 1f );
		_simUntilGlobal = RealTime.GlobalNow + Math.Clamp( seconds, 0.05f, 60f );
		Log.Info( $"[Vehicle] simulated drive throttle={_simThrottle:0.##} steer={_simSteer:0.##} for {seconds:0.##}s." );
	}

	/// <summary>Usage: <c>vehicle_look &lt;pitch&gt; &lt;yaw&gt;</c> — points the local pawn's eyes (seat head-tracking check from the editor, which has no mouse).</summary>
	[ConCmd( "vehicle_look" )]
	public static void ConCmdLook( float pitch = 0f, float yaw = 0f )
	{
		var controller = FindLocalPawn()?.Components.Get<PlayerController>();
		if ( controller is null )
			return;

		controller.EyeAngles = new Angles( pitch, yaw, 0f );
		Log.Info( $"[Vehicle] eyes set to pitch {pitch:0} yaw {yaw:0}." );
	}

	[ConCmd( "vehicle_info" )]
	public static void ConCmdInfo()
	{
		var pawn = FindLocalPawn();
		var vehicle = FindNearestVehicle( pawn );
		if ( vehicle is null )
		{
			Log.Info( "[Vehicle] none in scene." );
			return;
		}

		var body = vehicle.Components.Get<Rigidbody>();
		var store = vehicle.Components.Get<ContainerInventory>( FindMode.EverythingInSelfAndDescendants );
		if ( store is not null )
		{
			var slots = new string[store.SlotCount];
			for ( var i = 0; i < store.SlotCount; i++ )
			{
				var slot = store.GetSlot( i );
				slots[i] = slot.IsEmpty ? "-" : $"{slot.ResourceId}x{slot.Count}";
			}
			Log.Info( $"[Vehicle] storage [{string.Join( " ", slots )}] fuelSlot={store.RestrictedSlotIndex}" );
		}
		// What a look-trace at the storage box reports (the E-on-chest path): from 2 m behind the box, aimed at its centre.
		GameObject storageGo = null;
		foreach ( var child in vehicle.GameObject.GetAllObjects( true ) )
		{
			if ( child.Tags.Has( Vehicle.StorageTag ) )
			{
				storageGo = child;
				break;
			}
		}
		if ( storageGo is not null && storageGo.IsValid() )
		{
			var target = storageGo.WorldPosition;
			var from = target - vehicle.WorldRotation.Forward * 80f + Vector3.Up * 20f;
			var tr = vehicle.Scene.Trace.Ray( from, target ).WithoutTags( "player" ).Run();
			Log.Info( $"[Vehicle] storage trace: hit={tr.Hit} object={tr.GameObject?.Name ?? "-"} at={tr.HitPosition} storageHit={( tr.Hit && Vehicle.IsStorageHit( tr.GameObject, tr.HitPosition ) )}" );
		}

		var open = pawn?.Components.Get<PlayerInventoryInteraction>()?.OpenContainer;
		var storageBox = vehicle.StorageBox;
		Log.Info( $"[Vehicle] chest open={( open is not null ? open.DisplayName : "none" )} pawn->box={( pawn is not null && storageBox is not null ? Vector3.DistanceBetween( pawn.WorldPosition, storageBox.WorldPosition ) / 40f : 0f ):0.0} m pawn->root={( pawn is not null ? Vector3.DistanceBetween( pawn.WorldPosition, vehicle.WorldPosition ) / 40f : 0f ):0.0} m" );

		var driver = vehicle.GetOccupant( 0 );
		var anim = driver is null ? "no driver" : $"{driver.Components.Get<PlayerAnimation>()?.SeatedPoseDebug} parent={driver.Parent?.Name} seated={driver.Components.Get<PlayerMovement>()?.IsSeated}";
		Log.Info( $"[Vehicle] driver anim: {anim}" );
		// Two players aboard (Mark 2026-12-28: "i couldnt drive it. I also couldnt move my camera when i was on it"): who
		// simulates the hull here, this machine's look / input switches, and whether every other pawn's colliders carry the
		// remote tag that lets the hull pass through them on this machine.
		var pawnController = pawn?.Components.Get<PlayerController>();
		var pawnMovement = pawn?.Components.Get<PlayerMovement>();
		var others = new List<string>();
		foreach ( var other in vehicle.Scene.GetAllComponents<PlayerMovement>() )
		{
			if ( other is null || !other.IsValid() || other.GameObject == pawn || other.Components.Get<EntityBrain>() is not null )
				continue;
			var otherColliders = other.Components.Get<PlayerController>()?.ColliderObject;
			others.Add( $"{other.GameObject.Name}(remoteTag={otherColliders?.Tags.Has( PlayerMovement.RemotePawnTag ) ?? false} bodyTag={other.Components.Get<PlayerController>()?.Renderer?.GameObject?.Tags.Has( PlayerMovement.RemotePawnTag ) ?? false} seated={other.IsSeated} aboard={other.IsRidingVehicle( vehicle.GameObject )})" );
		}
		Log.Info( $"[Vehicle] this machine: simulating={vehicle.IsSimulatingMachine} host={Networking.IsHost} seat={pawnMovement?.SeatedSeatIndex ?? -1} look={pawnController?.UseLookControls} input={pawnController?.UseInputControls} camera={pawnController?.UseCameraControls} mouse={Mouse.Visibility} grappleSchemePending={GrappleControlSchemeStore.NeedsChoice} others=[{string.Join( " ", others )}]" );
		// Deck riding (PlayerMovement.DeckRide.cs): is the own pawn carried, what it weighs, and what the controller thinks the ground does.
		Log.Info( $"[Vehicle] own pawn: deckRide={pawnMovement?.IsDeckRiding} aboard={pawnMovement?.IsRidingVehicle( vehicle.GameObject )} mass={pawnController?.BodyMass:0} ground={pawnController?.GroundObject?.Name ?? "-"} groundVel={pawnController?.GroundVelocity} rotateWithGround={pawnController?.RotateWithGround}" );
		if ( vehicle.IsHover )
			Log.Info( $"[Vehicle] hover build-up: {vehicle.HoverBuildUpDebug}" );
		Log.Info( $"[Vehicle] flipped={vehicle.IsFlipped} lastPush={vehicle.LastFlipPushDebug ?? "-"} lastExit={vehicle.LastExitPlacement ?? "-"}" );
		Log.Info( $"[Vehicle] {vehicle.DisplayName} pos={vehicle.WorldPosition} speed={vehicle.SyncedSpeedMetersPerSecond:0.0} m/s ({vehicle.SpeedMph:0} mph) fuel={vehicle.FuelUnits} hp={vehicle.Health:0}/{vehicle.MaxHealth:0} mass={body?.Mass:0} dt={vehicle.LastStepDelta:0.####} seats={string.Join( ",", vehicle.SeatOccupants )} owner={vehicle.GameObject.Network?.Owner?.DisplayName ?? "host"} up={vehicle.WorldRotation.Up} vel={body?.Velocity} {vehicle.DebugWheels()}{( vehicle.IsBike ? " " + vehicle.DebugBike() : "" )}" );
	}

	static GameObject FindLocalPawn()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return null;

		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is not null && vitals.IsLocalInputOwnedPawn() )
				return vitals.GameObject;
		}

		return null;
	}

	static Vehicle FindNearestVehicle( GameObject pawn )
	{
		Vehicle best = null;
		var bestDist = float.MaxValue;
		foreach ( var v in Vehicle.Registered )
		{
			if ( v is null || !v.IsValid() || v.IsPreviewGhost )
				continue;

			var d = pawn is { IsValid: true } ? Vector3.DistanceBetween( pawn.WorldPosition, v.WorldPosition ) : 0f;
			if ( d < bestDist )
			{
				bestDist = d;
				best = v;
			}
		}

		return best;
	}
}
