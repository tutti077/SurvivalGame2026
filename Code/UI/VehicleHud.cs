using System;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Small pill at the bottom centre while the local pawn sits in a <see cref="Vehicle"/>: speed in mph,
/// fuel units in the tank (labelled by <see cref="Vehicle.FuelLabel"/>), the hover height on a hover
/// vehicle, and the exit key. Reads the vehicle's synced speed / fuel / target height; refreshed on the
/// HUD's passive tick. Seated in the arena stands (<see cref="ArenaStands"/>) it shows only the way to get up.
/// </summary>
public sealed class VehicleHud
{
	Panel _root;
	Label _speed;
	Label _height;
	Label _fuel;
	Label _hint;
	Label _debug;

	/// <summary>Shows the hover build-up line while driving (console <c>vehicle_hud_debug</c>).</summary>
	public static bool ShowHoverBuildUpDebug { get; set; }

	[ConCmd( "vehicle_hud_debug" )]
	static void VehicleHudDebugCommand()
	{
		ShowHoverBuildUpDebug = !ShowHoverBuildUpDebug;
		Log.Info( $"[VehicleHud] build-up line {(ShowHoverBuildUpDebug ? "on" : "off")}" );
	}
	bool _visible;
	bool _standsLook;
	string _appliedSpeed = string.Empty;
	string _appliedHeight = string.Empty;
	string _appliedFuel = string.Empty;
	string _appliedHint = string.Empty;
	string _appliedDebug = string.Empty;

	public void Build( Panel parent )
	{
		if ( _root is not null )
			return;

		_root = new Panel { Parent = parent };
		_root.Style.Set( "position", "absolute" );
		_root.Style.Set( "left", "50%" );
		_root.Style.Set( "bottom", "150px" );
		_root.Style.Set( "transform", "translateX(-50%)" );
		_root.Style.Set( "flex-direction", "row" );
		_root.Style.Set( "align-items", "center" );
		_root.Style.Set( "gap", "18px" );
		_root.Style.Set( "padding", "6px 16px" );
		UiStyle.Surface( _root, UiSurface.Pill );
		_root.Style.Set( "pointer-events", "none" );
		_root.Style.Set( "display", "none" );

		var colors = UiTheme.Colors;
		_speed = MakeLabel( _root, 22f, null );
		_height = MakeLabel( _root, 18f, colors.InfoColor );
		_height.Style.Set( "display", "none" );
		_fuel = MakeLabel( _root, 18f, colors.WarningColor );
		_hint = MakeLabel( _root, 14f, colors.TextSecondaryColor );
		// Temporary skiff build-up readout (Mark 2026-12-17: can't type vehicle_info while driving).
		_debug = MakeLabel( _root, 14f, colors.InfoColor );
		_debug.Style.Set( "display", "none" );
	}

	/// <summary>HUD text at <paramref name="size"/>; <paramref name="color"/> null keeps the theme's primary text colour.</summary>
	static Label MakeLabel( Panel parent, float size, Color? color )
	{
		var label = new Label { Parent = parent, Text = "" };
		UiStyle.Text( label, UiText.Hud, size );
		if ( color is { } tint )
			label.Style.FontColor = tint;
		return label;
	}

	public void Dispose()
	{
		_root?.Delete();
		_root = null;
	}

	public void Tick( GameObject pawn )
	{
		if ( _root is null )
			return;

		var movement = pawn?.Components.Get<PlayerMovement>();
		var vehicle = movement?.SeatedVehicle;
		var stands = movement is { IsSeatedInStands: true };
		var show = stands || (movement is { IsSeated: true } && vehicle is { IsValid: true });
		if ( show != _visible )
		{
			_visible = show;
			_root.Style.Set( "display", show ? "flex" : "none" );
		}

		if ( !show )
			return;

		if ( stands )
		{
			TickStands();
			return;
		}

		if ( _standsLook )
		{
			_standsLook = false;
			_speed.Style.Set( "display", "flex" );
			_fuel.Style.Set( "display", "flex" );
		}

		var speed = $"{Math.Round( vehicle.SpeedMph )} mph";
		if ( speed != _appliedSpeed )
		{
			_appliedSpeed = speed;
			_speed.Text = speed;
		}

		var height = vehicle.IsHover ? $"Alt {vehicle.HoverTargetHeightMeters:0.0} m" : string.Empty;
		if ( height != _appliedHeight )
		{
			_appliedHeight = height;
			_height.Text = height;
			_height.Style.Set( "display", height.Length > 0 ? "flex" : "none" );
		}

		var label = string.IsNullOrWhiteSpace( vehicle.FuelLabel ) ? "Fuel" : vehicle.FuelLabel;
		var fuel = !vehicle.UsesFuel ? string.Empty : vehicle.HasFuel ? $"{label} {vehicle.FuelUnits}" : $"NO {label.ToUpperInvariant()}";
		if ( fuel != _appliedFuel )
		{
			_appliedFuel = fuel;
			_fuel.Text = fuel;
			_fuel.Style.FontColor = vehicle.HasFuel ? UiTheme.Colors.WarningColor : UiTheme.Colors.NegativeColor;
		}

		var hint = movement.IsSeatedDriver
			? ( !vehicle.IsHover ? "W / S drive · A / D steer · E exit"
				: vehicle.UsesVerticalInput ? "W / S thrust · A / D turn (spin when stopped) · Space / Ctrl height · E exit"
				: "W / S thrust · A / D turn (spin when stopped) · E let go" )
			: "Passenger · E exit";
		if ( hint != _appliedHint )
		{
			_appliedHint = hint;
			_hint.Text = hint;
		}

		// Off again since 0.8.3829 (skiff build-up removed); kept for the next time a hover vehicle needs checking.
		var debug = ShowHoverBuildUpDebug && vehicle.IsHover && movement.IsSeatedDriver ? vehicle.HoverBuildUpHudText : string.Empty;
		if ( debug != _appliedDebug )
		{
			_appliedDebug = debug;
			_debug.Text = debug;
			_debug.Style.Set( "display", debug.Length > 0 ? "flex" : "none" );
		}
	}

	/// <summary>Arena stands: no speed, fuel or height, just the hint.</summary>
	void TickStands()
	{
		if ( !_standsLook )
		{
			_standsLook = true;
			_speed.Style.Set( "display", "none" );
			_fuel.Style.Set( "display", "none" );
			_height.Style.Set( "display", "none" );
			_debug.Style.Set( "display", "none" );
			_appliedDebug = string.Empty;
			_appliedSpeed = string.Empty;
			_appliedFuel = string.Empty;
			_appliedHeight = string.Empty;
		}

		const string hint = "Spectating · Space / E stand up";
		if ( hint == _appliedHint )
			return;

		_appliedHint = hint;
		_hint.Text = hint;
	}
}
