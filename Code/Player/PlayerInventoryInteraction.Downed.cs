using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The helper's side of the downed state (PlayerVitals.Downed.cs; Mark 2026-12-28: downed players "can also be revived if
/// teammates have certain augments and carried if players have others"). Standing within
/// <see cref="DownedTuning.ReachMeters"/> of a downed teammate and facing them:
/// <list type="bullet">
/// <item>with a revive augment (<see cref="PlayerAugments.CanReviveDowned"/>): hold Use - the host runs the
/// <see cref="DownedTuning.ReviveHoldSeconds"/> clock while the hold lasts and the helper stays in reach;</item>
/// <item>with a carry augment (<see cref="PlayerAugments.CanCarryDowned"/>): hold Use <see cref="DownedTuning.CarryPickupHoldSeconds"/>
/// to pick them up (with both augments: hold Crouch + Use to carry, Use alone revives); while carrying, Use puts them down.</item>
/// </list>
/// Use is taken from every other prompt while one of these is on offer. Owner only; the host checks the augment, the reach
/// and the state again. The text and the bar show in <see cref="DownedHud"/> (<see cref="DownedAllyPrompt"/>).
/// </summary>
public sealed partial class PlayerInventoryInteraction
{
	const string DownedUseAction = "Use";
	const float DownedScanSeconds = 0.1f;

	/// <summary>Owner: the downed teammate the helper prompt is about (null: none in reach).</summary>
	public PlayerVitals FocusedDownedAlly { get; private set; }

	/// <summary>Owner: the helper prompt ("Hold E  Revive Mark"), or null.</summary>
	public string DownedAllyPrompt { get; private set; }

	/// <summary>Owner: 0..1 of the hold under way (revive or pick up).</summary>
	public float DownedAllyProgress { get; private set; }

	double _nextDownedScanAt;
	PlayerVitals _downedHoldTarget;
	bool _downedHoldCarry;
	float _downedHeldSeconds;
	bool _downedReviveSent;
	bool _downedPickupSent;
	double _downedReviveResendAt;

	void TickDownedAllyAccess()
	{
		var me = _vitals ??= Components.Get<PlayerVitals>();
		var menuOpen = _menu is not null && _menu.IsMenuOpen;
		if ( me is null || !me.IsValid() || me.IsDowned || me.IsCarried )
		{
			EndDownedHold();
			FocusedDownedAlly = null;
			DownedAllyPrompt = null;
			return;
		}

		var use = GameInput.KeyLabel( DownedUseAction );

		// Carrying: Use puts them down, and does nothing else meanwhile.
		if ( me.IsCarrying )
		{
			EndDownedHold();
			FocusedDownedAlly = null;
			var carried = me.CarriedPlayer;
			DownedAllyPrompt = $"{use}  Put {(carried is not null ? HubIdentity.DisplayName( carried.GameObject ) : "them")} down";
			DownedAllyProgress = 0f;
			if ( !menuOpen && GameInput.Pressed( DownedUseAction ) )
				me.OwnerRequestDrop();
			GameInput.Suppress( DownedUseAction );
			GameInput.Suppress( "HandHarvest" );
			return;
		}

		if ( menuOpen )
		{
			EndDownedHold();
			FocusedDownedAlly = null;
			DownedAllyPrompt = null;
			return;
		}

		if ( Time.NowDouble >= _nextDownedScanAt || FocusedDownedAlly is { IsValid: false } )
		{
			_nextDownedScanAt = Time.NowDouble + DownedScanSeconds;
			FocusedDownedAlly = FindDownedAllyInReach( me );
		}

		var target = FocusedDownedAlly;
		if ( target is null || !target.IsValid() || !target.IsDowned || target.IsCarried )
		{
			EndDownedHold();
			DownedAllyPrompt = null;
			return;
		}

		var name = HubIdentity.DisplayName( target.GameObject );
		var augments = Components.Get<PlayerAugments>();
		var canRevive = augments is { CanReviveDowned: true };
		var canCarry = augments is { CanCarryDowned: true };
		if ( !canRevive && !canCarry )
		{
			EndDownedHold();
			DownedAllyPrompt = $"{name} is down - a revive or carry augment can help";
			DownedAllyProgress = 0f;
			return;
		}

		var carryMode = canCarry && (!canRevive || GameInput.Down( "Duck" ));
		var holding = GameInput.Down( DownedUseAction );
		GameInput.Suppress( DownedUseAction );
		GameInput.Suppress( "HandHarvest" );

		if ( !holding || !ReferenceEquals( target, _downedHoldTarget ) || carryMode != _downedHoldCarry )
			EndDownedHold();

		var tuning = DownedTuning.Current;
		var both = canRevive && canCarry ? $"  ({GameInput.KeyLabel( "Duck" )} + {use} to {(carryMode ? "revive instead" : "carry")})" : "";
		if ( !holding )
		{
			DownedAllyPrompt = carryMode ? $"Hold {use}  Pick up {name}{both}" : $"Hold {use}  Revive {name}{both}";
			DownedAllyProgress = 0f;
			return;
		}

		_downedHoldTarget = target;
		_downedHoldCarry = carryMode;
		_downedHeldSeconds += Time.Delta;

		if ( carryMode )
		{
			// Gurney picks up quickly (sheet: "can quickly pick up downed but not dead players").
			var need = Math.Max( 0.05f, augments is not null && augments.TryGetGurney( out var gurney ) && gurney.EffectSeconds > 0f
				? gurney.EffectSeconds
				: tuning.CarryPickupHoldSeconds );
			DownedAllyPrompt = $"Picking up {name}...";
			DownedAllyProgress = Math.Clamp( _downedHeldSeconds / need, 0f, 1f );
			if ( !_downedPickupSent && _downedHeldSeconds >= need )
			{
				_downedPickupSent = true;
				me.OwnerRequestPickUp( target );
			}
			return;
		}

		// Asked once, and again every half second while the host has not taken it (out of reach for a moment, someone
		// else was on them): the host only runs the clock for a reviver it accepted.
		if ( !_downedReviveSent || (target.ReviverId != me.GameObject.Id && Time.NowDouble >= _downedReviveResendAt) )
		{
			_downedReviveSent = true;
			_downedReviveResendAt = Time.NowDouble + 0.5;
			me.OwnerSetReviving( target, true );
		}

		DownedAllyPrompt = $"Reviving {name}...";
		// The host's clock once it has taken the revive (it holds while someone else revives them); this hold until then.
		DownedAllyProgress = target.ReviverId == me.GameObject.Id
			? Math.Max( target.ReviveProgress, 0f )
			: Math.Clamp( _downedHeldSeconds / Math.Max( 0.1f, tuning.ReviveHoldSeconds ), 0f, 1f );
	}

	/// <summary>Let go of a revive or pick-up hold (the host stops a revive clock it was running for us).</summary>
	void EndDownedHold()
	{
		if ( _downedReviveSent && _downedHoldTarget is { } target && target.IsValid() )
			(_vitals ??= Components.Get<PlayerVitals>())?.OwnerSetReviving( target, false );

		_downedHoldTarget = null;
		_downedHeldSeconds = 0f;
		_downedReviveSent = false;
		_downedPickupSent = false;
		DownedAllyProgress = 0f;
	}

	/// <summary>The nearest other downed, uncarried player within reach and in front of the camera.</summary>
	PlayerVitals FindDownedAllyInReach( PlayerVitals me )
	{
		var tuning = DownedTuning.Current;
		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, tuning.ReachMeters ) );
		var look = (Scene.Camera is { } camera ? camera.WorldRotation.Forward : me.WorldRotation.Forward).WithZ( 0f );
		look = look.LengthSquared > 1e-4f ? look.Normal : me.WorldRotation.Forward;

		PlayerVitals best = null;
		var bestDistance = float.MaxValue;
		foreach ( var other in Scene.GetAllComponents<PlayerVitals>() )
		{
			if ( other is null || !other.IsValid() || other == me || !other.IsDowned || other.IsCarried )
				continue;

			var to = other.WorldPosition - me.WorldPosition;
			var distance = to.Length;
			if ( distance > reach || distance >= bestDistance )
				continue;

			var flat = to.WithZ( 0f );
			if ( flat.LengthSquared > 1f && Vector3.Dot( flat.Normal, look ) < tuning.ReachFacingDot )
				continue;

			best = other;
			bestDistance = distance;
		}

		return best;
	}
}
