using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Activation side of augments: the six key binds (1–6), the F radial wheel, per-augment
/// cooldown / toggle / battery state, and the host effects (Sonic Burst pin, War Cry provoke).
/// <para>
/// Owner drives input and previews cooldowns; effects that touch other pawns go through
/// <see cref="RpcHostActivate"/> where the host re-checks the socket and its own cooldown once.
/// Passives with a once-per-window effect (Death Grip, Armor Plating) use
/// <see cref="HostTryConsumePassiveCooldown"/> on the host.
/// </para>
/// </summary>
public sealed partial class PlayerAugments
{
	public const int BindCount = 6;
	/// <summary>Number row 1–6 — the hotbar no longer listens to these.</summary>
	/// <summary>Trigger bind keys Z X C V G T (Mark 2026-11-02: the number row went back to the hotbar).</summary>
	static readonly string[] BindActions = { "Augment1", "Augment2", "Augment3", "Augment4", "Augment5", "Augment6" };

	/// <summary>Key caps shown on the binds HUD and the Augments page, in bind order.</summary>
	public static readonly string[] BindKeyLabels = { "Z", "X", "C", "V", "G", "T" };

	/// <summary>
	/// Tab is shared: a tap (released before this) toggles the inventory menu, a hold opens the radial.
	/// <see cref="PlayerGameMenuController"/> reads the same constant for the tap side.
	/// </summary>
	public const float WheelHoldSeconds = 0.22f;

	/// <summary>Hold to open the radial (Tab, held past <see cref="WheelHoldSeconds"/>). Its own action — F stays the shove.</summary>
	public const string WheelAction = "AugmentWheel";
	const float WheelDeadZonePixels = 36f;

	/// <summary>Owner: an activatable augment fired or switched on (HUD / feedback).</summary>
	public event Action<AugmentDefinition> AugmentActivated;
	public event Action BindsChanged;

	readonly string[] _binds = new string[BindCount];
	readonly Dictionary<string, TriggerState> _triggerStates = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<AugmentAbility, double> _passiveCooldownUntil = new();
	readonly Dictionary<string, double> _hostCooldownUntil = new( StringComparer.OrdinalIgnoreCase );
	readonly List<AugmentDefinition> _wheelEntries = new();

	int _bindsValidatedVersion = -1;
	int _wheelBuiltVersion = -1;
	double _lastTriggerTickAt;

	PlayerController _wheelController;
	bool _wheelSavedLook;
	Vector2 _wheelVector;

	sealed class TriggerState
	{
		public double CooldownUntil;
		public bool On;
		public float Battery;
	}

	// ── Read ────────────────────────────────────────────────────────────────────────────────

	public string GetBind( int index ) =>
		index < 0 || index >= BindCount ? string.Empty : _binds[index] ?? string.Empty;

	/// <summary>Live ability check: passives while installed + paid, toggles only while switched on, one-shots never.</summary>
	public bool IsAbilityOn( AugmentAbility ability )
	{
		if ( !TryGetActiveDefinition( ability, out var def ) )
			return false;

		if ( def.ResolvedActivation == AugmentActivation.Passive )
			return true;

		if ( def.ResolvedMode != AugmentMode.Toggle )
			return false;

		return _triggerStates.TryGetValue( def.Id, out var state ) && state.On;
	}

	/// <summary>Cooldown left, toggle state and battery fill for the HUD. False when the augment has no runtime state yet.</summary>
	public bool TryGetTriggerState( string augmentId, out float cooldownRemaining, out float cooldownTotal, out bool on, out float battery01 )
	{
		cooldownRemaining = 0f;
		cooldownTotal = 0f;
		on = false;
		battery01 = 1f;
		if ( string.IsNullOrWhiteSpace( augmentId ) || !AugmentCatalog.TryGet( augmentId, out var def ) )
			return false;

		cooldownTotal = def.ResolvedCooldownSeconds;
		if ( !_triggerStates.TryGetValue( def.Id, out var state ) )
			return true;

		cooldownRemaining = (float)Math.Max( 0.0, state.CooldownUntil - Time.NowDouble );
		on = state.On;
		battery01 = def.HasBattery ? Math.Clamp( state.Battery / def.BatterySeconds, 0f, 1f ) : 1f;
		return true;
	}

	/// <summary>The wheel always shows this many segments; installed wheel augments fill them in socket order.</summary>
	public const int WheelSlotCount = 6;

	public bool HasWheelAugments => WheelEntries.Count > 0;

	/// <summary>Installed + paid wheel augments, in socket order.</summary>
	public IReadOnlyList<AugmentDefinition> WheelEntries
	{
		get
		{
			if ( _wheelBuiltVersion != ContentsVersion )
			{
				_wheelBuiltVersion = ContentsVersion;
				_wheelEntries.Clear();
				for ( var i = 0; i < AugmentSlots.Count; i++ )
				{
					if ( !IsSlotActive( (AugmentSlot)i ) )
						continue;

					if ( AugmentCatalog.TryGet( _installed[i].ResourceId, out var def )
					     && def.ResolvedActivation == AugmentActivation.Wheel )
						_wheelEntries.Add( def );
				}
			}

			return _wheelEntries;
		}
	}

	public bool IsWheelOpen { get; private set; }
	public int WheelSelectedIndex { get; private set; } = -1;
	/// <summary>Accumulated mouse travel since the wheel opened (HUD pointer dot).</summary>
	public Vector2 WheelVector => _wheelVector;

	// ── Binds (owner-local) ─────────────────────────────────────────────────────────────────

	/// <summary>Assign a trigger augment to key <paramref name="index"/>+1. The augment must be installed and paid for.</summary>
	public bool OwnerTrySetBind( int index, string augmentId )
	{
		if ( !IsLocalManagingClient() || index < 0 || index >= BindCount )
			return false;

		if ( !AugmentCatalog.TryGet( augmentId, out var def ) || def.ResolvedActivation != AugmentActivation.Trigger )
			return false;

		if ( !IsInstalledActive( def.Id ) )
			return false;

		// One key per augment — moving it clears its old slot.
		for ( var i = 0; i < BindCount; i++ )
		{
			if ( i != index && ResourceCatalog.ResourceIdsMatch( _binds[i], def.Id ) )
				_binds[i] = string.Empty;
		}

		_binds[index] = def.Id;
		BindsChanged?.Invoke();
		return true;
	}

	public bool OwnerClearBind( int index )
	{
		if ( !IsLocalManagingClient() || index < 0 || index >= BindCount || string.IsNullOrWhiteSpace( _binds[index] ) )
			return false;

		_binds[index] = string.Empty;
		BindsChanged?.Invoke();
		return true;
	}

	/// <summary>Binds only point at augments that are still installed + paid; re-checked when the sockets change, not per frame.</summary>
	void ValidateBindsIfChanged()
	{
		if ( _bindsValidatedVersion == ContentsVersion )
			return;

		_bindsValidatedVersion = ContentsVersion;
		var changed = false;
		for ( var i = 0; i < BindCount; i++ )
		{
			if ( string.IsNullOrWhiteSpace( _binds[i] ) || IsInstalledActive( _binds[i] ) )
				continue;

			_binds[i] = string.Empty;
			changed = true;
		}

		changed |= AutoBindNewTriggers();

		// A toggle that lost its socket switches off with it.
		foreach ( var (id, state) in _triggerStates )
		{
			if ( state.On && !IsInstalledActive( id ) )
			{
				state.On = false;
				changed = true;
			}
		}

		if ( changed )
			BindsChanged?.Invoke();
	}

	readonly HashSet<string> _activeTriggersSeen = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// A trigger augment that has just become active takes the first free key (Z X C V G T) if it has none. The Augments
	/// page, where keys are assigned, stays locked until the first boss (augments_tab), but Charge! is a Clover Hills
	/// augment (Mark 2026-12-23 AugmentProg) - without this it could not be fired before then. A key cleared by hand stays
	/// cleared until the sockets change again.
	/// </summary>
	bool AutoBindNewTriggers()
	{
		var changed = false;
		var nowActive = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( var s = 0; s < AugmentSlots.Count; s++ )
		{
			if ( !IsSlotActive( (AugmentSlot)s ) || !AugmentCatalog.TryGet( _installed[s].ResourceId, out var def )
			     || def.ResolvedActivation != AugmentActivation.Trigger )
				continue;

			nowActive.Add( def.Id );
			if ( _activeTriggersSeen.Contains( def.Id ) )
				continue;

			var bound = false;
			var free = -1;
			for ( var i = 0; i < BindCount; i++ )
			{
				if ( ResourceCatalog.ResourceIdsMatch( _binds[i], def.Id ) )
					bound = true;
				else if ( free < 0 && string.IsNullOrWhiteSpace( _binds[i] ) )
					free = i;
			}

			if ( bound || free < 0 )
				continue;

			_binds[free] = def.Id;
			changed = true;
		}

		_activeTriggersSeen.Clear();
		_activeTriggersSeen.UnionWith( nowActive );
		return changed;
	}

	// ── Tick ────────────────────────────────────────────────────────────────────────────────

	protected override void OnUpdate()
	{
		base.OnUpdate();

		// Every peer draws the synced beams; the host alone deals their damage.
		DrawLaserEyes();
		// Cloak: everyone but the owner sees only the shadow (PlayerAugments.Stealth.cs).
		TickCloakVisual();
		DrawRecallDisc();
		if ( HasHostAuthority )
		{
			TickLaserEyesHost();
			TickChargeHost();
			TickProjectilesHost();
			TickGravityWellsHost();
			TickStormsHost();
			TickRocketRackHost();
			TickStealthHost();
			TickHealingTouchHost();
			TickRepairDronesHost();
			TickArcShieldsHost();
			TickCoverFireHost();
			TickSlipStreamHost();
			TickRecallHost();
			TickDelayedHost();
			TickMoveWatchHost();
			TickChokeHost();
			TickPowerDrawHost();
			TickStrataHost();
			PushWornGear();
		}

		if ( !IsLocalManagingClient() )
			return;

		PushHackFlags();

		// Eye augments' screen filter (one shared path, EyeVision.cs) — client-local rendering for this pawn's viewer.
		EyeVision.Tick( Scene, ResolveEyeFilter() );

		var now = Time.NowDouble;
		var dt = _lastTriggerTickAt > 0 ? (float)Math.Clamp( now - _lastTriggerTickAt, 0.0, 0.25 ) : 0f;
		_lastTriggerTickAt = now;

		ValidateBindsIfChanged();
		TickBatteries( dt );
		TickStrataDrainsOwner( dt );
		TickHolodexOwner();
		TickArmCannonAimOwner();
		TickTrajectoryGuideOwner();
		TickDeadshot();
		TickLaserEyesOwner();
		TickMedusaEye();

		var menuOpen = Components.Get<PlayerGameMenuController>() is { IsMenuOpen: true };
		TickWheel( menuOpen );
		if ( !menuOpen && !IsWheelOpen )
			TickBindKeys();
	}

	/// <summary>
	/// The screen filter this pawn's eye augments want now (Mark 2026-12-23: "reuse the same game filter system for all the
	/// eye augments"): each eye that has a view maps to its <see cref="EyeFilter"/> here, the strongest wins
	/// (<see cref="EyeVision.Stronger"/>). Thermal Eye (wheel toggle) or the <c>thermalView</c> hack → Thermal.
	/// </summary>
	public EyeFilter ResolveEyeFilter()
	{
		var filter = EyeFilter.None;
		if ( IsAbilityOn( AugmentAbility.ThermalEye ) || GameHacks.ThermalView )
			filter = EyeVision.Stronger( filter, EyeFilter.Thermal );
		return filter;
	}

	void TickBindKeys()
	{
		for ( var i = 0; i < BindCount; i++ )
		{
			if ( string.IsNullOrWhiteSpace( _binds[i] ) || !GameInput.Pressed( BindActions[i] ) )
				continue;

			OwnerTryActivate( _binds[i] );
		}
	}

	void TickBatteries( float dt )
	{
		if ( dt <= 0f )
			return;

		var now = Time.NowDouble;
		foreach ( var (id, state) in _triggerStates )
		{
			if ( !AugmentCatalog.TryGet( id, out var def ) || !def.HasBattery )
				continue;

			if ( state.On )
			{
				state.Battery -= dt;
				if ( state.Battery > 0f )
					continue;

				state.Battery = 0f;
				state.On = false;
				state.CooldownUntil = now + def.ResolvedCooldownSeconds;
				continue;
			}

			if ( state.Battery < def.BatterySeconds )
				state.Battery = Math.Min( def.BatterySeconds, state.Battery + dt * def.BatterySeconds / def.ResolvedBatteryRechargeSeconds );
		}
	}

	// ── Wheel (hold Tab, release to pick) ───────────────────────────────────────────────────

	double _wheelPressedAtReal;
	bool _wheelPressTracking;

	void TickWheel( bool menuOpen )
	{
		if ( !IsWheelOpen )
		{
			if ( menuOpen )
			{
				_wheelPressTracking = false;
				return;
			}

			if ( GameInput.Pressed( WheelAction ) )
			{
				_wheelPressedAtReal = RealTime.GlobalNow;
				_wheelPressTracking = true;
				return;
			}

			if ( !GameInput.Down( WheelAction ) )
			{
				_wheelPressTracking = false;
				return;
			}

			// Held past the tap window: this press is the radial, not the menu.
			if ( _wheelPressTracking && RealTime.GlobalNow - _wheelPressedAtReal >= WheelHoldSeconds )
			{
				_wheelPressTracking = false;
				OpenWheel();
			}

			return;
		}

		_wheelVector += ReadWheelDelta();
		// Six segments whatever is installed — an empty segment (or the centre) is a deliberate "nothing".
		WheelSelectedIndex = ResolveWheelIndex( _wheelVector, WheelSlotCount );

		if ( menuOpen )
		{
			CloseWheel( pick: false );
			return;
		}

		if ( GameInput.Released( WheelAction ) )
			CloseWheel( pick: true );
	}

	void OpenWheel()
	{
		IsWheelOpen = true;
		_wheelVector = Vector2.Zero;
		WheelSelectedIndex = -1;

		_wheelController = Components.Get<PlayerController>();
		if ( _wheelController is not null && _wheelController.IsValid() )
		{
			_wheelSavedLook = _wheelController.UseLookControls;
			_wheelController.UseLookControls = false;
		}
	}

	void CloseWheel( bool pick )
	{
		var picked = pick ? WheelSelectedIndex : -1;
		IsWheelOpen = false;
		WheelSelectedIndex = -1;

		if ( _wheelController is not null && _wheelController.IsValid() )
			_wheelController.UseLookControls = _wheelSavedLook;
		_wheelController = null;

		if ( !pick )
			return;

		var entries = WheelEntries;
		if ( picked >= 0 && picked < entries.Count )
			OwnerTryActivate( entries[picked].Id );
	}

	static Vector2 ReadWheelDelta()
	{
		var delta = Input.MouseDelta;
		if ( delta.LengthSquared > 1e-6f )
			return delta;

		return Mouse.Delta;
	}

	/// <summary>Segment 0 sits at the top, then clockwise. Inside the dead zone nothing is selected.</summary>
	static int ResolveWheelIndex( Vector2 v, int count )
	{
		if ( count <= 0 || v.Length < WheelDeadZonePixels )
			return -1;

		var angle = MathF.Atan2( v.x, -v.y );
		if ( angle < 0f )
			angle += MathF.PI * 2f;

		var step = MathF.PI * 2f / count;
		return (int)MathF.Round( angle / step ) % count;
	}

	// ── Activation ──────────────────────────────────────────────────────────────────────────

	/// <summary>
	/// Owner: fire / toggle an installed trigger or wheel augment. False when locked, cooling down, empty, not built yet, or
	/// short of strata (no Strata Battery, or less charge than its price - the action notice says which; PlayerAugments.Strata.cs).
	/// </summary>
	public bool OwnerTryActivate( string augmentId )
	{
		if ( !IsLocalManagingClient() || !AugmentCatalog.TryGet( augmentId, out var def ) )
			return false;

		if ( !def.IsActivatable || !def.Implemented || !IsInstalledActive( def.Id ) )
			return false;

		var now = Time.NowDouble;
		var state = GetOrCreateState( def );

		if ( def.ResolvedMode == AugmentMode.Toggle )
		{
			// Switching off is free (Mark 2026-12-23: utility augments are "just a set price to turn it on").
			if ( state.On )
			{
				state.On = false;
				state.CooldownUntil = now + def.ResolvedCooldownSeconds;
				return true;
			}

			if ( now < state.CooldownUntil || ( def.HasBattery && state.Battery <= 0.05f ) )
				return false;

			// Equipment prerequisite (Deadshot needs a bow / rifle / pistol out).
			if ( !CanActivateAbility( def ) )
				return false;

			if ( !OwnerCheckStrata( def, out var toggleCost ) )
				return false;

			state.On = true;
			OwnerSpendStrata( def, toggleCost );
			AugmentActivated?.Invoke( def );
			return true;
		}

		if ( now < state.CooldownUntil )
			return false;

		// Power before the effect: a trigger the charge cannot pay for does nothing (and starts no cooldown).
		if ( !OwnerCheckStrata( def, out var cost ) )
			return false;

		// Owner-side effects only count when they actually happened (no cooldown for a no-op).
		if ( !ApplyOwnerEffect( def ) )
			return false;

		state.CooldownUntil = now + def.ResolvedCooldownSeconds;
		AugmentActivated?.Invoke( def );

		if ( NeedsHostEffect( def.ResolvedAbility ) )
		{
			// The host takes the strata as it runs the effect (HostApplyEffect). The crosshair goes with the press: aimed
			// abilities (launchers, Gravity Well, cones) fire where the owner looked (PlayerAugments.Abilities.cs).
			ResolveOwnerAim( out var aimOrigin, out var aimDir );
			if ( HasHostAuthority )
			{
				HostSetAim( aimOrigin, aimDir );
				HostApplyEffect( def );
			}
			else
			{
				OwnerPredictStrataSpend( cost );
				RpcHostActivate( def.Id, aimOrigin, aimDir );
			}
		}
		else
			OwnerSpendStrata( def, cost );

		return true;
	}

	TriggerState GetOrCreateState( AugmentDefinition def )
	{
		if ( _triggerStates.TryGetValue( def.Id, out var state ) )
			return state;

		state = new TriggerState { Battery = def.BatterySeconds };
		_triggerStates[def.Id] = state;
		return state;
	}

	static bool NeedsHostEffect( AugmentAbility ability ) =>
		ability is AugmentAbility.SonicBurst or AugmentAbility.WarCry or AugmentAbility.DownwardStrike or AugmentAbility.WristBlade
			or AugmentAbility.ShoulderCharge
			or AugmentAbility.GravityWell or AugmentAbility.LightningStorm or AugmentAbility.ArcSweep or AugmentAbility.JawBurst
			or AugmentAbility.BowSweep or AugmentAbility.KineticBlast
			or AugmentAbility.PalmBlaster or AugmentAbility.VenomDart or AugmentAbility.SpikeLauncher or AugmentAbility.Flechette
			or AugmentAbility.KneeMissiles or AugmentAbility.ShoulderRockets
			or AugmentAbility.FlashBurst or AugmentAbility.SmokeVent or AugmentAbility.Cloak or AugmentAbility.Hackd
			or AugmentAbility.NullGaze
			or AugmentAbility.HealingTouch or AugmentAbility.RepairDrone or AugmentAbility.ArcShield or AugmentAbility.Bastion
			or AugmentAbility.StrataGenerator or AugmentAbility.CoverFire or AugmentAbility.SlipStream or AugmentAbility.Recall
			or AugmentAbility.RamSkull or AugmentAbility.UpwardSlash or AugmentAbility.Jetblade or AugmentAbility.FlyingSquirrel
			or AugmentAbility.ReelStrike or AugmentAbility.ChokeHold or AugmentAbility.Leglock or AugmentAbility.ArmCannon
			or AugmentAbility.PowerDraw or AugmentAbility.HouseOfMirrors or AugmentAbility.RevivalDart;

	/// <summary>Owner-local one-shot effects. Host-side effects return true here and run on the host.</summary>
	bool ApplyOwnerEffect( AugmentDefinition def )
	{
		var movement = Components.Get<PlayerMovement>();
		switch ( def.ResolvedAbility )
		{
			case AugmentAbility.RecoverySlide:
				return movement is not null && movement.TryAugmentRecoverySlide( def );
			case AugmentAbility.LaserEyes:
				return StartLaserEyes( def );
			case AugmentAbility.DownwardStrike:
				return movement is not null && movement.TryAugmentDownwardStrike( def );
			case AugmentAbility.AcrobaticShot:
				// Owner leap; the shot goes through the normal bow fire path, so the host spends the arrow (PlayerCombat.AcrobaticShot.cs).
				return movement is not null && movement.TryAugmentAcrobaticShot( def );
			case AugmentAbility.WristBlade:
				// Owner swaps its hands to the blades; the host does the same on its own clock (PlayerCombat.WristBlade.cs).
				return Components.Get<PlayerCombat>() is { } combat && combat.OwnerBeginWristBlade( def );
			case AugmentAbility.ShoulderCharge:
				// Owner runs the charge; the host knocks over what it reaches (PlayerMovement.Charge.cs / PlayerAugments.Charge.cs).
				return movement is not null && movement.TryAugmentCharge( def );
			case AugmentAbility.KineticBlast:
				// Blocked hits charge it (PlayerAugments.CyberAttacks.cs); an uncharged press costs nothing.
				return OwnerKineticBlastReady( def );
			case AugmentAbility.Hackd:
			case AugmentAbility.NullGaze:
			case AugmentAbility.ReelStrike:
				// Nothing under the crosshair to aim it at: no cooldown, no strata (PlayerAugments.Stealth.cs).
				return OwnerHasGazeTarget( def );
			case AugmentAbility.RamSkull:
			case AugmentAbility.UpwardSlash:
			case AugmentAbility.Jetblade:
			case AugmentAbility.FlyingSquirrel:
				// Owner runs the move; the host hits what it reaches (PlayerMovement.AugmentMoves.cs / PlayerAugments.MeleeMoves.cs).
				return movement is not null && movement.TryAugmentMove( def );
			case AugmentAbility.ArmCannon:
				// First press aims (free), the click or a second press fires.
				return OwnerArmCannonPress();
			case AugmentAbility.ChokeHold:
				// A second press while holding throws, like the click.
				if ( ChokeHolding )
				{
					OwnerChokeThrow();
					return false;
				}

				return OwnerHasChokeTarget();
			default:
				return true;
		}
	}

	// ── Host effects + passive cooldowns ────────────────────────────────────────────────────

	[Rpc.Host]
	void RpcHostActivate( string augmentId, Vector3 aimOrigin, Vector3 aimDir )
	{
		if ( !Networking.IsHost || !GameObject.IsValid() || !IsCallerOwner() )
			return;

		if ( !AugmentCatalog.TryGet( augmentId, out var def ) )
			return;

		HostSetAim( aimOrigin, aimDir );
		HostApplyEffect( def );
	}

	void HostApplyEffect( AugmentDefinition def )
	{
		if ( !HasHostAuthority || def is null || !IsInstalledActive( def.Id ) )
			return;

		// The host keeps its own clock — a modified client cannot spam past the cooldown.
		var now = Time.NowDouble;
		if ( _hostCooldownUntil.TryGetValue( def.Id, out var until ) && now < until )
			return;

		// Kinetic Blast fires only once blocked hits have charged it; an early press spends nothing.
		if ( def.ResolvedAbility == AugmentAbility.KineticBlast && KineticCharges < KineticChargesNeeded( def ) )
			return;

		// The host's charge pays for it, or nothing happens (PlayerAugments.Strata.cs).
		if ( !HostTrySpendStrata( def ) )
			return;

		_hostCooldownUntil[def.Id] = now + def.ResolvedCooldownSeconds;

		// Cloak: using any other augment gives the player away (PlayerAugments.Stealth.cs).
		if ( IsCloaked && def.ResolvedAbility != AugmentAbility.Cloak )
			HostBreakCloak();

		var radius = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, def.EffectRadiusMeters ) );
		var origin = GameObject.WorldPosition;

		switch ( def.ResolvedAbility )
		{
			case AugmentAbility.SonicBurst:
				foreach ( var locomotion in Scene.GetAllComponents<EntityLocomotion>() )
				{
					if ( locomotion is null || !locomotion.IsValid() )
						continue;

					if ( Vector3.DistanceBetween( origin, locomotion.GameObject.WorldPosition ) > radius )
						continue;

					StatusEffects.HostApply( locomotion.GameObject, StatusEffectCatalog.SnaredId, this, Math.Max( 0.5f, def.EffectSeconds ), quiet: true );
					locomotion.Components.Get<EntityBrain>()?.HostStun( Math.Max( 0.5f, def.EffectSeconds ) );
				}
				break;

			case AugmentAbility.WarCry:
				foreach ( var brain in Scene.GetAllComponents<EntityBrain>() )
				{
					if ( brain is null || !brain.IsValid() )
						continue;

					if ( Vector3.DistanceBetween( origin, brain.GameObject.WorldPosition ) > radius )
						continue;

					brain.HostProvoke( GameObject );
				}
				break;

			case AugmentAbility.DownwardStrike:
				// The dive is the owner's movement; the host accepts it and resolves the landing (PlayerCombat.DownwardStrike.cs).
				Components.Get<PlayerCombat>()?.HostBeginDownwardStrike( def );
				break;

			case AugmentAbility.WristBlade:
				Components.Get<PlayerCombat>()?.HostBeginWristBlade( def );
				break;

			case AugmentAbility.ShoulderCharge:
				HostBeginCharge( def );
				break;

			// AugmentsList combat augments (PlayerAugments.CyberAttacks.cs / .Launchers.cs).
			case AugmentAbility.GravityWell:
				HostBeginGravityWell( def );
				break;
			case AugmentAbility.LightningStorm:
				HostBeginLightningStorm( def );
				break;
			case AugmentAbility.ArcSweep:
				HostArcSweep( def );
				break;
			case AugmentAbility.JawBurst:
				HostJawBurst( def );
				break;
			case AugmentAbility.BowSweep:
				HostBowSweep( def );
				break;
			case AugmentAbility.KineticBlast:
				HostKineticBlast( def );
				break;
			case AugmentAbility.PalmBlaster:
				HostPalmBlaster( def );
				break;
			case AugmentAbility.VenomDart:
				HostVenomDart( def );
				break;
			case AugmentAbility.SpikeLauncher:
				HostSpikeLauncher( def );
				break;
			case AugmentAbility.Flechette:
				HostFlechette( def );
				break;
			case AugmentAbility.KneeMissiles:
				HostKneeMissiles( def );
				break;
			case AugmentAbility.ShoulderRockets:
				HostShoulderRockets( def );
				break;

			// Stealth and mind augments (PlayerAugments.Stealth.cs).
			case AugmentAbility.FlashBurst:
				HostFlashBurst( def );
				break;
			case AugmentAbility.SmokeVent:
				HostSmokeVent( def );
				break;
			case AugmentAbility.Cloak:
				HostBeginCloak( def );
				break;
			case AugmentAbility.Hackd:
				HostHackd( def );
				break;
			case AugmentAbility.NullGaze:
				HostNullGaze( def );
				break;

			// Support and utility augments (PlayerAugments.Support.cs).
			case AugmentAbility.HealingTouch:
				HostBeginHealingTouch( def );
				break;
			case AugmentAbility.RepairDrone:
				HostRepairDrone( def );
				break;
			case AugmentAbility.ArcShield:
				HostArcShield( def );
				break;
			case AugmentAbility.Bastion:
				HostBastion( def );
				break;
			case AugmentAbility.StrataGenerator:
				HostStrataGenerator( def );
				break;
			case AugmentAbility.CoverFire:
				HostBeginCoverFire( def );
				break;
			case AugmentAbility.SlipStream:
				HostBeginSlipStream( def );
				break;
			case AugmentAbility.Recall:
				HostRecall();
				break;

			// Melee moves and grabs (PlayerAugments.MeleeMoves.cs).
			case AugmentAbility.RamSkull:
			case AugmentAbility.UpwardSlash:
			case AugmentAbility.Jetblade:
			case AugmentAbility.FlyingSquirrel:
				HostBeginMoveWatch( def );
				break;
			case AugmentAbility.ReelStrike:
				HostReelStrike( def );
				break;
			case AugmentAbility.ChokeHold:
				HostChokeHold( def );
				break;
			case AugmentAbility.Leglock:
				HostLeglock( def );
				break;
			case AugmentAbility.ArmCannon:
				HostArmCannon( def );
				break;
			case AugmentAbility.PowerDraw:
				HostPowerDraw( def );
				break;
			case AugmentAbility.HouseOfMirrors:
				HostHouseOfMirrors( def );
				break;
			case AugmentAbility.RevivalDart:
				HostRevivalDart( def );
				break;
		}
	}

	/// <summary>
	/// Host: a passive with a once-per-window effect (Death Grip, Armor Plating). True = the effect
	/// applies now and its cooldown starts; false = not installed or still cooling down.
	/// </summary>
	public bool HostTryConsumePassiveCooldown( AugmentAbility ability )
	{
		if ( !HasHostAuthority || !IsAbilityOn( ability ) || !TryGetActiveDefinition( ability, out var def ) )
			return false;

		var now = Time.NowDouble;
		if ( _passiveCooldownUntil.TryGetValue( ability, out var until ) && now < until )
			return false;

		_passiveCooldownUntil[ability] = now + def.ResolvedCooldownSeconds;
		return true;
	}

	/// <summary>Host: Armor Plating roll — EffectChance to ignore the hit, then its cooldown.</summary>
	public bool HostTryArmorPlatingBlock()
	{
		if ( !HasHostAuthority || !IsAbilityOn( AugmentAbility.ArmorPlating )
		     || !TryGetActiveDefinition( AugmentAbility.ArmorPlating, out var def ) )
			return false;

		var now = Time.NowDouble;
		if ( _passiveCooldownUntil.TryGetValue( AugmentAbility.ArmorPlating, out var until ) && now < until )
			return false;

		if ( Random.Shared.NextSingle() >= Math.Clamp( def.EffectChance, 0f, 1f ) )
			return false;

		_passiveCooldownUntil[AugmentAbility.ArmorPlating] = now + def.ResolvedCooldownSeconds;
		return true;
	}
}
