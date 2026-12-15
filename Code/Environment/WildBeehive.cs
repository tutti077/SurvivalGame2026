using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The bees of a wild hive hanging in a large Clover tree (Mark 2026-12-15, trees brief). Gathering stays the ordinary
/// hand harvest on the sibling <see cref="ResourceItemDefinition"/> (E for honey); this component adds the bees:
/// <list type="bullet">
/// <item>While the hive stands, every peer draws a soft yellow glow (<see cref="GlowColor"/>, a small point light, only
/// within <see cref="GlowDrawMeters"/> of the camera) and plays a looping buzz that fades to nothing at
/// <see cref="BuzzHearMeters"/> (<see cref="BeeBuzzLoop"/>, <c>Tools/bee_sounds/generate_bee_sounds.py</c>).</item>
/// <item>When the hive is destroyed - its last harvest press, or a <see cref="ChopableTree"/> within
/// <see cref="TreeReachMeters"/> coming down (<see cref="HostNotifyTreeDown"/>, which spills the honey left in it
/// first) - the host drops <see cref="QueenResourceId"/> under it and lets a <see cref="BeeSwarm"/> loose.</item>
/// </list>
/// The hive regrows like any picked node (<see cref="ResourceItemDefinition.RegrowAfterDays"/>), with a new queen and
/// new bees. Hives register in a static list so a falling tree scans a handful of hives, never the scene.
/// </summary>
[Title( "Wild Beehive" )]
public sealed class WildBeehive : Component
{
	public const string HiveBuzzSound = "sounds/bees/bee_hive_buzz.sound";

	/// <summary>Horizontal distance from a felled trunk within which this hive is "in that tree" (hives hang 1-1.8 m out).</summary>
	[Property, Title( "Tree Reach (m)" ), Range( 1f, 10f ), Step( 0.5f )]
	public float TreeReachMeters { get; set; } = 4f;

	/// <summary>Dropped under the hive when it is destroyed (Mark: "drop queen_bee"; replaces the old resource_beehive yield).</summary>
	[Property, Title( "Queen Item" )]
	public string QueenResourceId { get; set; } = "resource_queenBee";

	/// <summary>Let a swarm loose when the hive is destroyed.</summary>
	[Property, Title( "Release Swarm" )]
	public bool ReleaseSwarm { get; set; } = true;

	[Property, Group( "Glow" ), Title( "Colour" )]
	public Color GlowColor { get; set; } = new( 0.85f, 0.66f, 0.22f );

	[Property, Group( "Glow" ), Title( "Radius (m)" ), Range( 0.5f, 8f )]
	public float GlowRadiusMeters { get; set; } = 2.5f;

	/// <summary>The light is only on within this distance of the camera (a hive is in one Clover tree in fifty).</summary>
	[Property, Group( "Glow" ), Title( "Draw Distance (m)" ), Range( 10f, 200f )]
	public float GlowDrawMeters { get; set; } = 60f;

	/// <summary>Mark: the buzz is audible to about 4.6 m, fading with distance.</summary>
	[Property, Group( "Buzz" ), Title( "Hear Distance (m)" ), Range( 1f, 20f )]
	public float BuzzHearMeters { get; set; } = 4.6f;

	[Property, Group( "Buzz" ), Title( "Volume (0-1)" ), Range( 0f, 1f )]
	public float BuzzVolume { get; set; } = 0.8f;

	static readonly List<WildBeehive> Live = new();

	ResourceItemDefinition _node;
	GameObject _glowObject;
	PointLight _glow;
	readonly BeeBuzzLoop _buzz = new( HiveBuzzSound );
	bool _released;

	static bool IsHostAuthority => !Networking.IsActive || Networking.IsHost;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		Live.Add( this );
	}

	protected override void OnDisabled()
	{
		Live.Remove( this );
		_buzz.Stop( 0.2f );
		if ( _glow.IsValid() )
			_glow.Enabled = false;
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		_buzz.Stop( 0.2f );
		if ( _glowObject.IsValid() )
			_glowObject.Destroy();
		base.OnDestroy();
	}

	protected override void OnStart()
	{
		base.OnStart();
		_node = Components.Get<ResourceItemDefinition>();
		if ( Application.IsHeadless )
			return;

		_glowObject = new GameObject( true, "hive_glow" );
		_glowObject.NetworkMode = NetworkMode.Never;
		_glowObject.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_glowObject.Parent = GameObject;
		_glowObject.LocalPosition = Vector3.Zero;
		_glowObject.LocalRotation = Rotation.Identity;
		_glow = _glowObject.Components.Create<PointLight>();
		_glow.LightColor = GlowColor;
		_glow.Radius = TerrainWorldUnits.MetersToEngine( GlowRadiusMeters );
		_glow.Shadows = false;
		_glow.Enabled = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var standing = _node is null || !_node.IsValid() || !_node.IsDepleted;
		if ( standing )
			_released = false;   // regrown in place: a new queen, new bees

		if ( Application.IsHeadless )
			return;

		var camera = Scene.Camera;
		if ( !standing || camera is null || !camera.IsValid() )
		{
			if ( _glow.IsValid() && _glow.Enabled )
				_glow.Enabled = false;
			_buzz.Stop( 0.4f );
			return;
		}

		var listener = camera.WorldPosition;
		if ( _glow.IsValid() )
		{
			var near = (WorldPosition - listener).Length <= TerrainWorldUnits.MetersToEngine( GlowDrawMeters );
			if ( _glow.Enabled != near )
				_glow.Enabled = near;
		}

		_buzz.Update( WorldPosition, listener, BuzzHearMeters, BuzzVolume );
	}

	/// <summary>Host: a tree at <paramref name="tree"/> is down - every hive it carried comes down with it.</summary>
	public static void HostNotifyTreeDown( GameObject tree )
	{
		if ( !IsHostAuthority || tree is null || !tree.IsValid() || Live.Count == 0 )
			return;

		var trunk = tree.WorldPosition;
		for ( var i = Live.Count - 1; i >= 0; i-- )
		{
			var hive = Live[i];
			if ( hive is null || !hive.IsValid() )
			{
				Live.RemoveAt( i );
				continue;
			}

			var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 1f, hive.TreeReachMeters ) );
			if ( (hive.WorldPosition - trunk).WithZ( 0f ).Length > reach )
				continue;

			hive.HostFallDown();
		}
	}

	/// <summary>Host: spill what is left in the hive as world drops, through the normal harvest path (so peers hide it and
	/// the last tick lands in <see cref="HostOnDestroyed"/>).</summary>
	void HostFallDown()
	{
		var node = Components.Get<ResourceItemDefinition>();
		if ( node is null || !node.IsValid() || node.IsDepleted )
			return;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		for ( var guard = 0; guard < 16 && !node.IsDepleted; guard++ )
		{
			var result = node.TryPerformHarvestTick( HarvestToolType.Hand, 0 );
			if ( !result.Success )
				break;
			if ( result.Loot is { Length: > 0 } )
				HeldStackWorldDrop.SpawnLootBurst( scene, result.Loot, WorldPosition, GameObject );
		}
	}

	/// <summary>
	/// Host: the hive is gone (called by <see cref="ResourceItemDefinition"/> when it depletes, on whatever path). Drops
	/// the queen under it and lets the swarm loose, once per standing hive.
	/// </summary>
	public void HostOnDestroyed()
	{
		if ( !IsHostAuthority || _released )
			return;
		_released = true;

		var scene = GameObject.Scene.IsValid() ? GameObject.Scene : Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		if ( !string.IsNullOrWhiteSpace( QueenResourceId ) )
		{
			var outward = Rotation.FromYaw( Sandbox.Game.Random.Float( 0f, 360f ) ).Forward;
			var drop = HeldStackWorldDrop.TrySpawnWorldDrop( scene, QueenResourceId, 1, WorldPosition + (outward * 12f), GameObject );
			if ( drop is not null && drop.IsValid() )
				HeldStackWorldDrop.ApplyScatterBurst( drop, outward );
		}

		if ( ReleaseSwarm )
			BeeSwarm.HostSpawn( scene, WorldPosition );
	}
}

/// <summary>
/// One looping bee buzz on this peer: started when the listener comes within the hearing distance, its volume falling
/// off as <c>(1 - d / hear)²</c> to nothing at that distance, stopped past it. The .sound events turn the engine's own
/// distance attenuation off so the falloff here is the only one. If the clip ends (a build that did not keep the wav's
/// loop points) it is simply started again.
/// </summary>
internal sealed class BeeBuzzLoop
{
	readonly string _path;
	SoundHandle _handle;

	public BeeBuzzLoop( string path ) => _path = path;

	public void Update( Vector3 at, Vector3 listener, float hearMeters, float volume )
	{
		var hear = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, hearMeters ) );
		var d = (at - listener).Length;
		var fall = d >= hear ? 0f : 1f - (d / hear);
		var gain = fall * fall * Math.Clamp( volume, 0f, 1f );
		if ( gain <= 0.002f )
		{
			Stop( 0.3f );
			return;
		}

		if ( _handle is not { IsValid: true } )
		{
			var evt = ResourceLibrary.Get<SoundEvent>( _path );
			if ( evt is null )
				return;
			_handle = Sound.Play( evt, at );
		}

		if ( _handle is { IsValid: true } )
		{
			_handle.Position = at;
			_handle.Volume = gain;
		}
	}

	public void Stop( float fadeSeconds )
	{
		if ( _handle is { IsValid: true } )
			_handle.Stop( fadeSeconds );
		_handle = null;
	}
}
