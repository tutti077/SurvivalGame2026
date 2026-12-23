using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Dev commands for the strata charge (<c>PlayerAugments.Strata.cs</c>): fill it, and put the Strata Battery in or take it
/// out without crafting one. Host only, your own pawn. The battery item itself is in the dev item list with the augments
/// (<see cref="DevItemList"/> lists every augment_definitions.json row).
/// </summary>
public static class StrataHacks
{
	/// <summary>Usage: <c>strata_fill [amount]</c> - your charge to full, or to this much.</summary>
	[ConCmd( "strata_fill" )]
	public static void ConCmdStrataFill( string amount = null )
	{
		if ( !TryGetLocalAugments( "strata_fill", out var augments ) )
			return;

		if ( !augments.HasStrataBattery )
		{
			Log.Warning( "[Hacks] strata_fill: no Strata Battery installed (strata_battery 1 puts one in)." );
			return;
		}

		var value = augments.StrataMax;
		if ( !string.IsNullOrWhiteSpace( amount )
		     && !float.TryParse( amount.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value ) )
		{
			Log.Warning( "[Hacks] strata_fill: nothing (full) or an amount such as 30." );
			return;
		}

		augments.HostDevSetStrata( value );
		Log.Info( $"[Hacks] strata: {augments.StrataCharge:0.#}/{augments.StrataMax:0}" );
	}

	/// <summary>Usage: <c>strata_battery [0|1]</c> - install (full charge) or remove your Strata Battery; no argument flips it.</summary>
	[ConCmd( "strata_battery" )]
	public static void ConCmdStrataBattery( string value = null )
	{
		if ( !TryGetLocalAugments( "strata_battery", out var augments ) )
			return;

		var text = value?.Trim().ToLowerInvariant();
		var on = string.IsNullOrEmpty( text ) ? !augments.HasStrataBattery : text is "1" or "on" or "true";
		augments.HostDevSetStrataBattery( on );
		Log.Info( $"[Hacks] Strata Battery {(on ? $"installed, {augments.StrataCharge:0}/{augments.StrataMax:0} strata" : "removed")}." );
	}

	static bool TryGetLocalAugments( string command, out PlayerAugments augments )
	{
		augments = null;
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( $"[Hacks] {command}: host only." );
			return false;
		}

		var scene = Sandbox.Game.ActiveScene;
		if ( scene is not null && scene.IsValid() )
		{
			foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
			{
				if ( vitals is not null && vitals.IsLocalInputOwnedPawn() )
				{
					augments = vitals.Components.Get<PlayerAugments>();
					break;
				}
			}
		}

		if ( augments is null )
			Log.Warning( $"[Hacks] {command}: no local player pawn." );
		return augments is not null;
	}
}
