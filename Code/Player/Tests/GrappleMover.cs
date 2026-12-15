using System;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Dev fixture for the grapple's object anchor (Mark 2026-12-15: "the grapple should always be stuck to the object not
/// space"): a grapple-tagged 2 m box with no rigidbody, slid back and forth along one axis by the host - what a scripted
/// platform, a swaying tree or an animated boss is to the hook. It is network-spawned, so a joined client sees it move
/// and can hook it too. <c>grapple_mover</c> makes one, <c>grapple_anchor</c> prints where every rope is tied.
/// </summary>
public sealed class GrappleMover : Component
{
	/// <summary>How fast the box slides (m/s); 0 parks it.</summary>
	[Property] public float SpeedMetersPerSecond { get; set; } = 4f;

	/// <summary>End to end length of the slide (m).</summary>
	[Property] public float TravelMeters { get; set; } = 12f;

	/// <summary>World direction of the slide.</summary>
	[Property] public Vector3 Axis { get; set; } = Vector3.Right;

	Vector3 _origin;
	bool _originSet;
	float _along;
	float _dir = 1f;

	/// <summary>Host (or offline) moves it; peers get the networked transform.</summary>
	protected override void OnFixedUpdate()
	{
		if ( IsProxy )
			return;

		if ( !_originSet )
		{
			_origin = WorldPosition;
			_originSet = true;
		}

		var speed = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, SpeedMetersPerSecond ) );
		if ( speed <= 1e-3f )
			return;

		var half = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, TravelMeters ) * 0.5f );
		_along += _dir * speed * Time.Delta;
		if ( _along > half )
		{
			_along = half;
			_dir = -1f;
		}
		else if ( _along < -half )
		{
			_along = -half;
			_dir = 1f;
		}

		var axis = Axis.LengthSquared > 1e-6f ? Axis.Normal : Vector3.Right;
		WorldPosition = _origin + axis * _along;
	}

	/// <summary>
	/// Usage: <c>grapple_mover [m/s]</c> puts a sliding grapple box 10 m ahead of the local pawn, 5 m up (default 4 m/s,
	/// 12 m end to end across the view); with one up, the number re-times every box (0 parks them). <c>grapple_mover off</c>
	/// removes them. Host / offline only.
	/// </summary>
	[ConCmd( "grapple_mover" )]
	public static void ConCmdGrappleMover( string arg = "" )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Grapple] grapple_mover: host only." );
			return;
		}

		var scene = Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return;

		var existing = scene.GetAllComponents<GrappleMover>().ToArray();
		if ( string.Equals( arg, "off", StringComparison.OrdinalIgnoreCase ) )
		{
			var n = 0;
			foreach ( var m in existing )
			{
				m.GameObject.Destroy();
				n++;
			}

			Log.Info( $"[Grapple] grapple_mover: removed {n}." );
			return;
		}

		var hasSpeed = float.TryParse( arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var speed );
		var retimed = 0;
		if ( hasSpeed )
		{
			foreach ( var m in existing )
			{
				m.SpeedMetersPerSecond = Math.Max( 0f, speed );
				retimed++;
			}
		}

		if ( retimed > 0 )
		{
			Log.Info( $"[Grapple] grapple_mover: {retimed} box(es) now at {Math.Max( 0f, speed ):0.##} m/s." );
			return;
		}

		var pawn = PlayerMovement.FindLocalDevPawn( scene );
		if ( pawn is null )
		{
			Log.Warning( "[Grapple] grapple_mover: no local player pawn." );
			return;
		}

		var forward = pawn.WorldRotation.Forward.WithZ( 0f );
		forward = forward.LengthSquared > 1e-6f ? forward.Normal : Vector3.Forward;
		var right = Vector3.Cross( forward, Vector3.Up ).Normal;
		var size = TerrainWorldUnits.MetersToEngine( 2f );

		var go = scene.CreateObject();
		go.Name = "GrappleMover";
		go.Tags.Add( PlayerMovement.GrappleSurfaceTag );
		go.WorldPosition = pawn.WorldPosition + forward * TerrainWorldUnits.MetersToEngine( 10f ) + Vector3.Up * TerrainWorldUnits.MetersToEngine( 5f );
		go.WorldRotation = Rotation.LookAt( forward, Vector3.Up );
		go.WorldScale = new Vector3( size / 50f, size / 50f, size / 50f );   // dev box is 50^3

		var renderer = go.Components.Create<ModelRenderer>();
		renderer.Model = Model.Load( "models/dev/box.vmdl" );
		renderer.Tint = new Color( 0.85f, 0.25f, 0.2f );
		var collider = go.Components.Create<BoxCollider>();
		collider.Scale = new Vector3( 50f, 50f, 50f );
		collider.Static = false;   // moved by its transform: a keyframed collider, not a body

		var mover = go.Components.Create<GrappleMover>();
		mover.Axis = right;
		mover.SpeedMetersPerSecond = hasSpeed ? Math.Max( 0f, speed ) : 4f;
		HostNetworkSpawn.TrySpawn( go );
		Log.Info( $"[Grapple] grapple_mover: box at {mover.SpeedMetersPerSecond:0.##} m/s, {mover.TravelMeters:0} m across the view, 10 m ahead, 5 m up." );
	}

	/// <summary>
	/// Usage: <c>grapple_anchor</c> prints, for every pawn with a rope, where it is tied as THIS machine sees it: a world
	/// point, a ridden body, a bone or an object (and whether this machine has that object: Found / NotHere / Lost), the
	/// anchor's world position and whether the rope is the tow rope. Run it on the host and on a client to compare.
	/// </summary>
	[ConCmd( "grapple_anchor" )]
	public static void ConCmdGrappleAnchor()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() )
			return;

		var n = 0;
		foreach ( var m in scene.GetAllComponents<PlayerMovement>() )
		{
			if ( !m.IsValid() || !m.GrappleAttached )
				continue;

			n++;
			Log.Info( $"[Grapple] {m.GameObject.Name}: {m.DescribeGrappleAnchorForConsole()}" );
		}

		if ( n == 0 )
			Log.Info( "[Grapple] grapple_anchor: no pawn has a rope." );
	}
}
