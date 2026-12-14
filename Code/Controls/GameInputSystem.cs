using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Steps <see cref="GameInput"/> at the start of every frame and every fixed tick, and feeds the engine the actions its own
/// components read (PlayerController jump / duck / run / use / view, voice chat) plus Input.AnalogMove from WASD. Input.config
/// carries no keyboard codes, so these bindings are the only keyboard path — an old engine binds file cannot add keys either:
/// the bits are overwritten here every stage. Gamepad bits live in the engine's controller context and are left alone.
/// </summary>
public sealed class GameInputSystem : GameObjectSystem
{
	/// <summary>Before every other StartUpdate / StartFixedUpdate listener and every component.</summary>
	const int Order = -100000;

	public GameInputSystem( Scene scene ) : base( scene )
	{
		// Statics survive hotload: re-read Input.config's action list with every scene.
		_engineActions = null;
		Listen( Stage.StartFixedUpdate, Order, BeginFixed, "GameInputFixed" );
		Listen( Stage.FinishFixedUpdate, Order, EndFixed, "GameInputFixedEnd" );
		Listen( Stage.StartUpdate, Order, BeginFrame, "GameInputFrame" );
	}

	void BeginFixed()
	{
		if ( Scene is null || Scene.IsEditor )
			return;

		GameInput.BeginStage( fixedUpdate: true );
		FeedEngine();
	}

	void EndFixed() => GameInput.InFixedUpdate = false;

	void BeginFrame()
	{
		if ( Scene is null || Scene.IsEditor )
			return;

		ControlBindings.EnsureLoaded();
		GameInput.BeginStage( fixedUpdate: false );
		FeedEngine();
	}

	// ---- Engine actions -----------------------------------------------------------------------------------------

	/// <summary>Engine-read actions that Input.config declares (a missing one would make SetAction write bit 63).</summary>
	static string[] _engineActions;

	static Vector3 _lastWrittenMove;
	static Vector3 _lastBaseMove;

	static string[] EngineActions
	{
		get
		{
			if ( _engineActions is not null )
				return _engineActions;

			var declared = new HashSet<string>( Input.ActionNames, StringComparer.OrdinalIgnoreCase );
			var list = new List<string>();
			foreach ( var action in ControlActions.All.Where( a => a.Engine ) )
			{
				if ( declared.Contains( action.Name ) )
					list.Add( action.Name );
				else
					Log.Error( $"[Controls] '{action.Name}' is read by the engine but Input.config does not declare it — add it there (no keyboard code)." );
			}

			return _engineActions = list.ToArray();
		}
	}

	static bool IsEngineAction( string action )
	{
		foreach ( var name in EngineActions )
		{
			if ( string.Equals( name, action, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	static void FeedEngine()
	{
		foreach ( var action in EngineActions )
		{
			var down = GameInput.Down( action );
			var wasDown = down ? !GameInput.Pressed( action ) : GameInput.Released( action );
			Input.SetAction( action, down );
			Input.SetLastAction( action, wasDown );
		}

		// AnalogMove: the engine sums the stick in once per frame (Input.Process); the keys are added on top here. A value
		// still equal to what this wrote last is the same frame (a later fixed tick or the frame stage), so the stick part is
		// the base remembered then — never the stick plus the keys twice.
		var current = Input.AnalogMove;
		var baseMove = current == _lastWrittenMove ? _lastBaseMove : current;
		var keys = new Vector3(
			( GameInput.Down( "Forward" ) ? 1f : 0f ) - ( GameInput.Down( "Backward" ) ? 1f : 0f ),
			( GameInput.Down( "Left" ) ? 1f : 0f ) - ( GameInput.Down( "Right" ) ? 1f : 0f ),
			0f );
		_lastBaseMove = baseMove;
		_lastWrittenMove = baseMove + keys;
		Input.AnalogMove = _lastWrittenMove;
	}

	/// <summary><see cref="GameInput.Suppress"/> on an engine-read action: the engine controller must not see it this stage either.</summary>
	internal static void SuppressEngineAction( string action )
	{
		if ( IsEngineAction( action ) )
			Input.SetAction( action, false );
	}

	/// <summary><see cref="GameInput.Release"/> on an engine-read action: off in every engine context until pressed again.</summary>
	internal static void ReleaseEngineAction( string action )
	{
		if ( IsEngineAction( action ) )
			Input.ReleaseAction( action );
	}
}
