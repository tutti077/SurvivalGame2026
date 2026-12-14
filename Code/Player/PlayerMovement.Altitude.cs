using System;
using Sandbox;

namespace Survival;

/// <summary>
/// How high a player can go, in world height (terrain 0 m = world z 0, the same scale as the terrain's 700 m
/// Max Terrain Height; converted once with <see cref="TerrainWorldUnits"/>):
/// <list type="bullet">
/// <item><b>World ceiling</b> (Mark 2026-11-24: "players bounce off the 1000m ceiling", then "dont make them literally
/// bounce just make their momentum 0 and prevent them from going any higher"): a pawn whose head rises through
/// <see cref="WorldCeilingMeters"/> is put back under it with zero velocity; while it stays against the ceiling only
/// its upward speed is cancelled, so it can still slide along or fall away. Only a crossing from below counts, so the
/// hub (3000 m up) and anything else placed above the ceiling is left alone. Not while seated (vehicles are not
/// players).</item>
/// <item><b>Wingsuit height limit</b> (Mark 2026-11-24: "players who are wingsuiting cant go past 600m high, like it
/// just kinda peters out and does nothing even if theyre boosting"): over the last
/// <see cref="WingsuitAltitudeFadeMeters"/> under <see cref="WingsuitMaxAltitudeMeters"/> the suit's climb and the
/// powered suit's thrust fade to nothing (<see cref="WingsuitAltitudeLift"/>). A glide pointed up there bleeds speed
/// until it stalls; the hoverboard's Shift climb stops. Every suit level.</item>
/// </list>
/// </summary>
partial class PlayerMovement
{
	[Property, Group( "Altitude" ), Title( "World ceiling (m)" ), Description( "World height that stops players dead: momentum zeroed, no higher (0 = none)." ), Range( 0f, 5000f ), Step( 50f )]
	public float WorldCeilingMeters { get; set; } = 1000f;

	[Property, Group( "Altitude" ), Title( "Wingsuit: max height (m)" ), Description( "World height where a wingsuit stops climbing and thrust does nothing (0 = no limit)." ), Range( 0f, 5000f ), Step( 25f )]
	public float WingsuitMaxAltitudeMeters { get; set; } = 600f;

	[Property, Group( "Altitude" ), Title( "Wingsuit: height fade (m)" ), Description( "Climb and thrust fade out over this band under the max height." ), Range( 1f, 300f ), Step( 5f )]
	public float WingsuitAltitudeFadeMeters { get; set; } = 60f;

	/// <summary>The head's world z on the previous fixed tick (NaN = none yet).</summary>
	float _worldCeilingPrevTopZ = float.NaN;

	/// <summary>The head was held at the ceiling last tick (then only the climb is cancelled, not all momentum).</summary>
	bool _worldCeilingTouching;

	/// <summary>
	/// 1 below the wingsuit's fade band, 0 at and above <see cref="WingsuitMaxAltitudeMeters"/>: scales the suit's
	/// climb and thrust.
	/// </summary>
	float WingsuitAltitudeLift()
	{
		if ( WingsuitMaxAltitudeMeters <= 0f )
			return 1f;

		var heightMeters = TerrainWorldUnits.EngineToMeters( GameObject.WorldPosition.z );
		var fade = Math.Max( 1f, WingsuitAltitudeFadeMeters );
		return Math.Clamp( (WingsuitMaxAltitudeMeters - heightMeters) / fade, 0f, 1f );
	}

	/// <summary>Caps a suit velocity's climb by <see cref="WingsuitAltitudeLift"/> (none at the max height).</summary>
	Vector3 ApplyWingsuitAltitudeLimit( Vector3 vel, float lift )
	{
		if ( vel.z <= 0f || lift >= 1f )
			return vel;
		return vel.WithZ( Math.Min( vel.z, vel.Length * lift * lift ) );
	}

	/// <summary>Owner, after the movement modes ran this fixed tick: stop the head at the world ceiling.</summary>
	void TickWorldCeiling()
	{
		if ( _controller is null )
			_controller = Components.Get<PlayerController>();

		var height = _controller is not null ? Math.Max( 24f, _controller.BodyHeight ) : 72f;
		var top = GameObject.WorldPosition.z + height;
		var prevTop = _worldCeilingPrevTopZ;
		_worldCeilingPrevTopZ = top;

		if ( WorldCeilingMeters <= 0f || IsSeated || float.IsNaN( prevTop ) )
			return;

		var ceiling = TerrainWorldUnits.MetersToEngine( WorldCeilingMeters );
		var touching = _worldCeilingTouching;
		_worldCeilingTouching = false;
		if ( prevTop > ceiling || top <= ceiling )
			return;

		var body = Components.Get<Rigidbody>();
		if ( body is null || !body.IsValid() )
			return;

		// First contact: all momentum gone. Held against it: only the climb is cancelled.
		var vel = touching ? body.Velocity.WithZ( Math.Min( body.Velocity.z, 0f ) ) : Vector3.Zero;
		body.Velocity = vel;

		// The hoverboard carries its own velocity tick to tick: hand it the stop.
		if ( _wingsuitHoverVel is not null )
		{
			_wingsuitHoverVel = vel;
			_wingsuitHoverHoldZ = null;
		}

		GameObject.WorldPosition = GameObject.WorldPosition.WithZ( ceiling - height - 1f );
		_worldCeilingPrevTopZ = ceiling - 1f;
		_worldCeilingTouching = true;
	}
}
