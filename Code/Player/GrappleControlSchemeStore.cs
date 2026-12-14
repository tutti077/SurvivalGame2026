using System;

namespace Survival;

public enum GrappleControlScheme
{
	Pro = 1,
	TrainingWheels = 2,
}

/// <summary>
/// Pro vs Training Wheels grapple winch: a preset over the <c>GrappleRetract</c> / <c>GrappleDetract</c> bindings
/// (Mark 2026-11-25: "that menu will override the entry in the player's game"). Pro = reel in E, pay out Q; Training
/// Wheels = reel in Space, pay out Ctrl. Picking one writes those keys into <see cref="ControlBindings"/>; the controls
/// page can change them again afterwards. A choice is still requested every time the hook is equipped (playtest-friendly).
/// </summary>
public static class GrappleControlSchemeStore
{
	public const string RetractAction = "GrappleRetract";
	public const string DetractAction = "GrappleDetract";

	static bool _choicePending;

	public static event Action Changed;

	public static bool NeedsChoice => _choicePending;

	/// <summary>
	/// Reel in shares a key with Jump (Training Wheels' Space): the winch eats the jump while hooked and there is no Space ledge
	/// grab — read from the bindings, so a hand-made binding behaves the same as the preset.
	/// </summary>
	public static bool IsTrainingWheels
	{
		get
		{
			foreach ( var retract in ControlBindings.KeysOf( RetractAction ) )
			{
				foreach ( var jump in ControlBindings.KeysOf( "Jump" ) )
				{
					if ( string.Equals( retract, jump, StringComparison.OrdinalIgnoreCase ) )
						return true;
				}
			}

			return false;
		}
	}

	public static void RequestChoice()
	{
		if ( _choicePending )
			return;

		_choicePending = true;
		Changed?.Invoke();
	}

	/// <summary>Writes the preset's keys over both grapple length actions (both slots) and closes the equip prompt.</summary>
	public static void Set( GrappleControlScheme scheme )
	{
		_choicePending = false;
		if ( scheme == GrappleControlScheme.TrainingWheels )
		{
			ControlBindings.SetBoth( RetractAction, "SPACE", null );
			ControlBindings.SetBoth( DetractAction, "CTRL", null );
		}
		else
		{
			ControlBindings.SetBoth( RetractAction, "E", null );
			ControlBindings.SetBoth( DetractAction, "Q", null );
		}

		Changed?.Invoke();
	}
}
