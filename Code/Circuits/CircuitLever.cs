using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Hammer-placed lever (<c>circuit_lever</c> in <c>data/build_pieces.json</c>). Look + E flips it;
/// the host owns <see cref="IsOn"/> (<c>[Sync]</c>); while it is on, every circuit its
/// <see cref="CircuitNode"/> is wired into is live. A source: its wired input is ignored.
/// </summary>
[Title( "Circuit Lever" )]
public sealed class CircuitLever : Component, ICircuitDevice, IWorldSaveState
{
	[Property, Group( "Lever" ), Title( "Use reach (m)" ), Range( 1f, 8f )]
	public float UseReachMeters { get; set; } = 3f;

	[Property, Group( "Debug" ), Title( "Log lever" )]
	public bool LogLever { get; set; }

	/// <summary>Host → everyone: the lever is thrown.</summary>
	[Sync] public bool IsOn { get; private set; }

	public string PromptText => IsOn ? "Switch Off" : "Switch On";

	public bool HasHostAuthority =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	/// <summary>The <c>Handle</c> child (origin at the pivot, Blender/scripts/create_build_props.py) leans forward (+X)
	/// while on and back while off.</summary>
	const float HandleTiltDegrees = 35f;
	const float HandleDegreesPerSecond = 420f;

	GameObject _handle;
	Rotation _handleRest;
	float _handleDegrees = float.NaN;

	bool IsPreviewGhost => Components.Get<BuildPiece>() is { IsPreviewGhost: true } || GameObject.Tags.Has( "buildpreview" );

	public bool ComputeOutput( bool powered ) => IsOn;

	protected override void OnStart()
	{
		base.OnStart();
		foreach ( var child in GameObject.Children )
		{
			if ( child.IsValid() && child.Name == "Handle" )
			{
				_handle = child;
				_handleRest = child.LocalRotation;
				break;
			}
		}

		TickHandle( snap: true );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		TickHandle( snap: false );
	}

	/// <summary>Host: E on the lever. Reach is the caller's job (owner trace, host re-check in the RPC).</summary>
	public void HostToggle( GameObject user )
	{
		if ( !HasHostAuthority || IsPreviewGhost )
			return;

		IsOn = !IsOn;
		CircuitRegistry.MarkDirty();
		user?.Components.Get<PlayerAnimation>()?.PlayAction( "use_reach" );

		if ( LogLever )
			Log.Info( $"[CircuitLever] {GameObject.Name}: {(IsOn ? "on" : "off")}{(user.IsValid() ? $" by {user.Name}" : string.Empty)}" );
	}

	/// <summary>World save (<see cref="WorldBaseSave"/>): thrown or not.</summary>
	public void HostWriteSave( Dictionary<string, string> state )
	{
		state["lever.on"] = SaveState.Of( IsOn );
	}

	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( !HasHostAuthority )
			return;
		IsOn = SaveState.GetBool( state, "lever.on", IsOn );
		CircuitRegistry.MarkDirty();
	}

	public bool IsWithinUseReach( GameObject user )
	{
		if ( user is null || !user.IsValid() )
			return false;

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, UseReachMeters ) ) + 48f;
		return (user.WorldPosition - GameObject.WorldPosition).LengthSquared <= reach * reach;
	}

	void TickHandle( bool snap )
	{
		if ( _handle is null || !_handle.IsValid() )
			return;

		var target = IsOn && !IsPreviewGhost ? HandleTiltDegrees : -HandleTiltDegrees;
		if ( !snap && _handleDegrees == target )
			return;

		_handleDegrees = snap || float.IsNaN( _handleDegrees ) ? target : _handleDegrees.Approach( target, HandleDegreesPerSecond * Time.Delta );
		_handle.LocalRotation = _handleRest * Rotation.FromAxis( Vector3.Left, _handleDegrees );
	}

	/// <summary>Placed lever under the viewer's crosshair within <paramref name="reachMeters"/> (ghosts never count).</summary>
	public static bool TryFindFocusedLever( GameObject viewer, float reachMeters, out CircuitLever lever )
	{
		lever = null;
		if ( viewer is null || !viewer.IsValid() )
			return false;

		if ( !BuildViewCamera.TryGetViewRay( viewer, out var origin, out var direction ) )
			return false;

		var scene = viewer.Scene.IsValid() ? viewer.Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return false;

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, reachMeters ) );
		var tr = scene.Trace.Ray( origin, origin + direction * reach )
			.IgnoreGameObjectHierarchy( viewer )
			.Run();

		if ( !tr.Hit || !tr.GameObject.IsValid() )
			return false;

		for ( var go = tr.GameObject; go.IsValid(); go = go.Parent )
		{
			var candidate = go.Components.Get<CircuitLever>();
			if ( candidate is not null && candidate.Enabled && !candidate.IsPreviewGhost )
			{
				lever = candidate;
				return true;
			}
		}

		return false;
	}
}
