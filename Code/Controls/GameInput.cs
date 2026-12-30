using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The one place gameplay reads player actions (Mark 2026-11-25: rebindable controls, two keys per action). An action is
/// down while any key bound to it (<see cref="ControlBindings"/>) is down. Edges come from the engine's per-context key
/// state, so <see cref="Pressed"/> / <see cref="Released"/> are right in OnUpdate and in OnFixedUpdate alike.
/// <para>
/// The engine's own action list (Input.config) only keeps the actions engine components read (<see cref="ControlAction.Engine"/>);
/// <see cref="GameInputSystem"/> writes their bits and Input.AnalogMove from these bindings at the start of every frame and tick.
/// Gameplay never calls <c>Input.Down / Pressed / Released</c> — the engine packs actions into 64 bits, and 67 actions had
/// already aliased the arrow keys onto WASD.
/// </para>
/// </summary>
public static class GameInput
{
	/// <summary>Fixed UI pointer buttons (soft-cursor menus click with the mouse whatever attack is bound to).</summary>
	public const string LeftMouse = "MOUSE1";
	public const string RightMouse = "MOUSE2";
	public const string MiddleMouse = "MOUSE3";

	/// <summary>True between StartFixedUpdate and FinishFixedUpdate (set by <see cref="GameInputSystem"/>).</summary>
	internal static bool InFixedUpdate { get; set; }

	static int Ctx => InFixedUpdate ? 1 : 0;

	/// <summary><see cref="Release"/>d actions: read as up until every key bound to them has been let go.</summary>
	static readonly HashSet<string> _released = new( StringComparer.OrdinalIgnoreCase );

	/// <summary><see cref="Suppress"/>ed actions, per context (frame / fixed tick), cleared when that context's next stage starts.</summary>
	static readonly HashSet<string>[] _suppressed =
	{
		new( StringComparer.OrdinalIgnoreCase ),
		new( StringComparer.OrdinalIgnoreCase ),
	};

	sealed class SimulatedHold
	{
		public double UntilGlobal;
		public int Serial;
	}

	sealed class SimulatedState
	{
		public bool Down;
		public bool WasDown;
		public int SeenSerial;
	}

	static readonly Dictionary<string, SimulatedHold> _simulated = new( StringComparer.OrdinalIgnoreCase );

	static readonly Dictionary<string, SimulatedState>[] _simulatedState =
	{
		new( StringComparer.OrdinalIgnoreCase ),
		new( StringComparer.OrdinalIgnoreCase ),
	};

	/// <summary>The action is held.</summary>
	public static bool Down( string action )
	{
		Evaluate( action, out var down, out _ );
		return down;
	}

	/// <summary>The action went down this frame (or this tick, read from OnFixedUpdate).</summary>
	public static bool Pressed( string action )
	{
		Evaluate( action, out var down, out var wasDown );
		return down && !wasDown;
	}

	/// <summary>The action came up this frame / tick.</summary>
	public static bool Released( string action )
	{
		Evaluate( action, out var down, out var wasDown );
		return !down && wasDown;
	}

	/// <summary>
	/// Lets go of the action: it reads as up until every key bound to it is released and pressed again (stamina-out sprint,
	/// a jump the grapple ate).
	/// </summary>
	public static void Release( string action )
	{
		if ( string.IsNullOrWhiteSpace( action ) )
			return;

		_released.Add( action );
		GameInputSystem.ReleaseEngineAction( action );
	}

	/// <summary>The action reads as up for the rest of this frame (or tick); a held key counts again from the next one.</summary>
	public static void Suppress( string action )
	{
		if ( string.IsNullOrWhiteSpace( action ) )
			return;

		_suppressed[Ctx].Add( action );
		GameInputSystem.SuppressEngineAction( action );
	}

	/// <summary>
	/// Dev / tests: hold the action down for <paramref name="seconds"/> exactly as a key would (console swing / block / input_hold /
	/// jump_press / sneak). A new hold while one runs is a fresh press, so a second <c>swing</c> is a second click.
	/// </summary>
	public static void Simulate( string action, float seconds )
	{
		if ( string.IsNullOrWhiteSpace( action ) )
			return;

		if ( !_simulated.TryGetValue( action, out var hold ) )
			_simulated[action] = hold = new SimulatedHold();

		hold.UntilGlobal = RealTime.GlobalNow + Math.Max( 0.01f, seconds );
		hold.Serial++;
	}

	/// <summary>
	/// The playtest bot: keep the action held for at least <paramref name="seconds"/> more. Unlike <see cref="Simulate"/> a hold
	/// that is still running is only extended, never pressed again, so a key held every frame reads as one long press (one
	/// Pressed edge), the way a held W does.
	/// </summary>
	public static void SimulateHeld( string action, float seconds )
	{
		if ( string.IsNullOrWhiteSpace( action ) )
			return;

		if ( !_simulated.TryGetValue( action, out var hold ) )
			_simulated[action] = hold = new SimulatedHold();

		var now = RealTime.GlobalNow;
		if ( now >= hold.UntilGlobal )
			hold.Serial++;

		hold.UntilGlobal = Math.Max( hold.UntilGlobal, now + Math.Max( 0.01f, seconds ) );
	}

	/// <summary>Lets go of a <see cref="Simulate"/>d hold early.</summary>
	public static void StopSimulating( string action )
	{
		if ( !string.IsNullOrWhiteSpace( action ) && _simulated.TryGetValue( action, out var hold ) )
			hold.UntilGlobal = 0;
	}

	public static bool IsSimulating( string action ) =>
		!string.IsNullOrWhiteSpace( action ) && _simulated.TryGetValue( action, out var hold ) && RealTime.GlobalNow < hold.UntilGlobal;

	/// <summary>A raw key / mouse button by KeyTranslation name — UI pointer buttons and modifiers only, never a gameplay action.</summary>
	public static bool KeyDown( string key ) => Input.Keyboard.Down( key );

	public static bool KeyPressed( string key ) => Input.Keyboard.Pressed( key );

	public static bool KeyReleased( string key ) => Input.Keyboard.Released( key );

	/// <summary>The first key bound to the action, for prompts ("[E] Open"); "—" when nothing is bound.</summary>
	public static string KeyLabel( string action )
	{
		var keys = ControlBindings.KeysOf( action );
		return keys.Length > 0 ? ControlBindings.DisplayName( keys[0] ) : "—";
	}

	static void Evaluate( string action, out bool down, out bool wasDown )
	{
		down = false;
		wasDown = false;
		if ( string.IsNullOrWhiteSpace( action ) )
			return;

		if ( _released.Count > 0 && _released.Contains( action ) )
			return;

		var ctx = Ctx;
		if ( _suppressed[ctx].Count > 0 && _suppressed[ctx].Contains( action ) )
			return;

		var keys = ControlBindings.KeysOf( action );
		for ( var i = 0; i < keys.Length; i++ )
		{
			var key = keys[i];
			if ( Input.Keyboard.Down( key ) )
			{
				down = true;
				if ( !Input.Keyboard.Pressed( key ) )
					wasDown = true;
			}
			else if ( Input.Keyboard.Released( key ) )
				wasDown = true;
		}

		if ( _simulatedState[ctx].Count > 0 && _simulatedState[ctx].TryGetValue( action, out var simulated ) )
		{
			down |= simulated.Down;
			wasDown |= simulated.WasDown;
		}
	}

	static bool AnyKeyDown( string action )
	{
		var keys = ControlBindings.KeysOf( action );
		for ( var i = 0; i < keys.Length; i++ )
		{
			if ( Input.Keyboard.Down( keys[i] ) )
				return true;
		}

		return IsSimulating( action );
	}

	static readonly List<string> _scratch = new();

	/// <summary>Start of a frame (fixed = false) or of a fixed tick: per-context state moves on one step.</summary>
	internal static void BeginStage( bool fixedUpdate )
	{
		InFixedUpdate = fixedUpdate;
		var ctx = Ctx;
		_suppressed[ctx].Clear();

		if ( _simulated.Count > 0 )
		{
			var now = RealTime.GlobalNow;
			var states = _simulatedState[ctx];
			foreach ( var pair in _simulated )
			{
				if ( !states.TryGetValue( pair.Key, out var state ) )
					states[pair.Key] = state = new SimulatedState();

				var active = now < pair.Value.UntilGlobal;
				state.WasDown = state.Down;
				// A new hold is a new press even while the last one is still down: one stage reads as a rising edge.
				if ( active && pair.Value.Serial != state.SeenSerial )
				{
					state.WasDown = false;
					state.SeenSerial = pair.Value.Serial;
				}

				state.Down = active;
			}
		}

		if ( _released.Count > 0 )
		{
			_scratch.Clear();
			foreach ( var action in _released )
			{
				if ( !AnyKeyDown( action ) )
					_scratch.Add( action );
			}

			foreach ( var action in _scratch )
				_released.Remove( action );
		}
	}
}
