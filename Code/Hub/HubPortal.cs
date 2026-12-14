using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

public enum HubPortalKind
{
	/// <summary>The buildable ring gate in a survival world: dial it up, walk in, arrive in the hub.</summary>
	ToHub,
	/// <summary>The hub fountain: back to the portal you came through (or your spawn when there is none).</summary>
	ToWorld,
	/// <summary>A pad inside the hub that moves you to <see cref="HubPortal.Target"/> (time trial exit, etc.).</summary>
	Teleport,
}

/// <summary>Power state of a portal that has to be dialled up (<see cref="HubPortal.NeedsPower"/>).</summary>
public enum HubPortalPower
{
	Dormant,
	/// <summary>Dialled: lamps light one by one, the liquid sheet forms (<see cref="HubPortal.PowerUpSeconds"/>).</summary>
	Charging,
	/// <summary>Walk in to travel (for <see cref="HubPortal.StayOpenSeconds"/>, restarted by each dial).</summary>
	Open,
	/// <summary>The sheet drains back into the centre (<see cref="HubPortal.CloseSeconds"/>).</summary>
	Closing,
}

/// <summary>
/// Walk-in portal. The local pawn notices it is inside one (<see cref="PlayerInventoryInteraction"/>'s hub tick, a few
/// times a second against this small static list) and asks the host, which re-checks the distance once and moves it.
/// <para>
/// The buildable ring gate (<see cref="NeedsPower"/>, Mark 2026-11-30) is dormant until someone presses E on its dial
/// pedestal (a <see cref="HubKioskKind.PortalDial"/> kiosk): the host sets <see cref="Power"/> to Charging, every peer
/// plays the power-up from the moment it saw the change (clamp lamps, power cell, light, and the liquid sheet's
/// <c>PortalForm</c> in <c>shaders/hub_portal_surface.shader</c>), and only an Open portal lets anyone through.
/// </para>
/// </summary>
[Title( "Hub Portal" )]
public sealed class HubPortal : Component
{
	static readonly List<HubPortal> Active = new();
	public static IReadOnlyList<HubPortal> All => Active;

	[Property] public HubPortalKind Kind { get; set; } = HubPortalKind.ToHub;

	/// <summary>Inside this distance of the portal's centre (pawn body centre) you go through.</summary>
	[Property, Title( "Radius (m)" ), Range( 0.5f, 10f )]
	public float RadiusMeters { get; set; } = 1.4f;

	/// <summary>Height of the portal's centre above its origin.</summary>
	[Property, Title( "Centre Height (m)" ), Range( -2f, 10f )]
	public float CentreHeightMeters { get; set; } = 1.4f;

	/// <summary>
	/// 0 = a sphere of <see cref="RadiusMeters"/>. Above 0 the volume is a disc across the portal's forward axis:
	/// within the radius of the centre and this far either side of the surface, so a ring gate takes you as you step
	/// into the sheet, not a metre in front of it.
	/// </summary>
	[Property, Title( "Slab Depth (m)" ), Range( 0f, 3f )]
	public float SlabDepthMeters { get; set; }

	[Property, Group( "To Hub" )] public GameObject HubPrefab { get; set; }

	/// <summary>Where the hub is placed in the world, in metres (far below the playable map, <see cref="HubWorld.DefaultPositionMeters"/>).</summary>
	[Property, Group( "To Hub" ), Title( "Hub Position (m)" )]
	public Vector3 HubPositionMeters { get; set; } = HubWorld.DefaultPositionMeters;

	[Property, Group( "Teleport" )] public GameObject Target { get; set; }

	/// <summary>Closed until dialled on its pedestal (the buildable gate). Off = always open (the hub's own portals).</summary>
	[Property, Group( "Power" )] public bool NeedsPower { get; set; }

	[Property, Group( "Power" ), Title( "Power Up (s)" ), Range( 0.5f, 20f )]
	public float PowerUpSeconds { get; set; } = 5f;

	/// <summary>How long it stays open after powering up (each dial while open starts the clock again).</summary>
	[Property, Group( "Power" ), Title( "Stay Open (s)" ), Range( 5f, 600f )]
	public float StayOpenSeconds { get; set; } = 60f;

	[Property, Group( "Power" ), Title( "Close (s)" ), Range( 0.2f, 5f )]
	public float CloseSeconds { get; set; } = 1.2f;

	/// <summary>The liquid sheet (hub_portal_surface.shader); shown while charging, open and closing.</summary>
	[Property, Group( "Power Visuals" )] public ModelRenderer Surface { get; set; }

	/// <summary>Clamp lamps in lighting order (pairs share a step: the front and back lens of one clamp).</summary>
	[Property, Group( "Power Visuals" )] public List<ModelRenderer> RingLamps { get; set; } = new();

	/// <summary>The dial button: breathes while dormant, lit while powered.</summary>
	[Property, Group( "Power Visuals" )] public ModelRenderer PadLamp { get; set; }

	/// <summary>The power cell window: fills with a flicker while charging.</summary>
	[Property, Group( "Power Visuals" )] public ModelRenderer CellLamp { get; set; }

	[Property, Group( "Power Visuals" )] public PointLight Glow { get; set; }

	/// <summary>Host-owned power state; peers time the visuals from when they saw it change.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnPowerChanged ) )]
	public HubPortalPower Power { get; set; }

	/// <summary>Walk-in allowed (always, for a portal that needs no power).</summary>
	public bool IsOpen => !NeedsPower || Power == HubPortalPower.Open;

	/// <summary>The dial's prompt for this moment.</summary>
	public string DialPrompt => Power switch
	{
		HubPortalPower.Charging => "Portal powering up",
		HubPortalPower.Open => "Keep Portal Open",
		HubPortalPower.Closing => "Portal shutting down",
		_ => "Power Portal",
	};

	// Lens glow goes through hub_portal_lamp.shader's PortalLampGlow attribute, not the renderer Tint: tints are 8 bits per
	// channel and wrap above 1 (an HDR violet came out yellow), and a lit lens has to go past 1 to bloom.
	static readonly Vector3 LampOff = new( 0.07f, 0.06f, 0.09f );
	static readonly Vector3 LampOn = new( 0.85f, 0.42f, 1.9f );
	static readonly Color GlowColour = new( 0.55f, 0.4f, 1f );

	TimeSince _phase;
	bool _settled;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !Active.Contains( this ) )
			Active.Add( this );
		_phase = 0f;
		_settled = false;
	}

	protected override void OnDisabled()
	{
		Active.Remove( this );
		base.OnDisabled();
	}

	void OnPowerChanged( HubPortalPower oldValue, HubPortalPower newValue )
	{
		_phase = 0f;
		_settled = false;
	}

	/// <summary>Host: someone pressed the dial (their reach already checked once by the caller).</summary>
	public void HostDial()
	{
		if ( !NeedsPower )
			return;

		switch ( Power )
		{
			case HubPortalPower.Dormant:
			case HubPortalPower.Closing:
				SetPower( HubPortalPower.Charging );
				break;
			case HubPortalPower.Open:
				_phase = 0f; // keep it open: the stay-open clock starts again
				break;
		}
	}

	void SetPower( HubPortalPower power )
	{
		Power = power;
		// Offline (and on the host) the Change callback is not something to rely on: reset here too.
		_phase = 0f;
		_settled = false;
	}

	protected override void OnUpdate()
	{
		if ( !NeedsPower )
			return;

		// Host: step the state on its own clock; peers only follow Power.
		if ( !IsProxy )
		{
			if ( Power == HubPortalPower.Charging && _phase >= PowerUpSeconds )
				SetPower( HubPortalPower.Open );
			else if ( Power == HubPortalPower.Open && _phase >= StayOpenSeconds )
				SetPower( HubPortalPower.Closing );
			else if ( Power == HubPortalPower.Closing && _phase >= CloseSeconds )
				SetPower( HubPortalPower.Dormant );
		}

		UpdateVisuals();
	}

	/// <summary>
	/// Lamps, cell, light and the sheet's shader inputs. Written every frame only while something moves (charging,
	/// closing, the dormant dial's breath); an open portal writes once and then only the shader's clock animates it.
	/// </summary>
	void UpdateVisuals()
	{
		var power = Power;
		if ( _settled && power == HubPortalPower.Open )
			return;

		var t = (float)_phase;
		var form = power == HubPortalPower.Charging ? Math.Clamp( t / Math.Max( 0.1f, PowerUpSeconds ), 0f, 1f ) : 1f;
		var close = power == HubPortalPower.Closing ? Math.Clamp( t / Math.Max( 0.1f, CloseSeconds ), 0f, 1f ) : 0f;
		var lit = power switch
		{
			HubPortalPower.Charging => form,
			HubPortalPower.Open => 1f,
			HubPortalPower.Closing => 1f - close,
			_ => 0f,
		};

		if ( Surface.IsValid() )
		{
			var show = power != HubPortalPower.Dormant;
			if ( Surface.Enabled != show )
				Surface.Enabled = show;
			if ( show )
			{
				Surface.Attributes.Set( "PortalForm", form );
				Surface.Attributes.Set( "PortalClose", close );
			}
		}

		// Clamp lamps: one clamp (two lenses) per step, the last lit just before the sheet settles.
		var steps = (RingLamps.Count + 1) / 2;
		for ( var i = 0; i < RingLamps.Count; i++ )
		{
			var lamp = RingLamps[i];
			if ( !lamp.IsValid() )
				continue;
			var at = (i / 2 + 1f) / (steps + 1f);
			var on = power == HubPortalPower.Charging ? Math.Clamp( (lit - at) * 12f, 0f, 1f ) : lit;
			SetLamp( lamp, on );
		}

		// Dial button: a slow breath while dormant ("press me"), lit while powered.
		if ( PadLamp.IsValid() )
		{
			var breath = 0.25f + 0.2f * MathF.Sin( Time.Now * 2.2f );
			SetLamp( PadLamp, power == HubPortalPower.Dormant ? breath : Math.Max( 0.6f, lit ) );
		}

		// Power cell: fills with a flicker while charging.
		if ( CellLamp.IsValid() )
		{
			var flicker = power == HubPortalPower.Charging
				? 0.75f + 0.25f * MathF.Sin( Time.Now * 37f ) * MathF.Sin( Time.Now * 13f )
				: 1f;
			SetLamp( CellLamp, lit * flicker );
		}

		if ( Glow.IsValid() )
		{
			// Flares with the surge (form 0.45 - 0.8), then a steady glow.
			var surge = power == HubPortalPower.Charging ? MathF.Max( 0f, 1f - MathF.Abs( form - 0.6f ) / 0.2f ) : 0f;
			Glow.LightColor = GlowColour * (lit * 1.2f + surge * 1.5f);
		}

		_settled = power == HubPortalPower.Open;
	}

	static void SetLamp( ModelRenderer lamp, float on ) =>
		lamp.Attributes.Set( "PortalLampGlow", Vector3.Lerp( LampOff, LampOn, Math.Clamp( on, 0f, 1f ) ) );

	public Vector3 CentreWorld => WorldPosition + WorldRotation.Up * TerrainWorldUnits.MetersToEngine( CentreHeightMeters );

	public float RadiusUnits => TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, RadiusMeters ) );

	/// <summary>Pawn body centre (feet + 0.9 m) inside the portal sphere (or its slab, see <see cref="SlabDepthMeters"/>).</summary>
	public bool Contains( GameObject pawn, float padUnits = 0f )
	{
		if ( pawn is null || !pawn.IsValid() )
			return false;
		var body = pawn.WorldPosition + Vector3.Up * 36f;
		var r = RadiusUnits + padUnits;
		var offset = body - CentreWorld;
		if ( SlabDepthMeters <= 0f )
			return offset.LengthSquared <= r * r;

		var forward = WorldRotation.Forward;
		var along = Vector3.Dot( offset, forward );
		var depth = TerrainWorldUnits.MetersToEngine( SlabDepthMeters ) + padUnits;
		return MathF.Abs( along ) <= depth && (offset - forward * along).LengthSquared <= r * r;
	}

	/// <summary>
	/// Last resort for the fountain (no portal remembered — the hub was respawned — and no bed or SpawnPoint, as in
	/// terrainTest): the ground straight above the hub. The player is standing under it, so that terrain is streamed in.
	/// The ray comes down from 2 km up and stops short of the hub's roof (140 m over the fountain).
	/// </summary>
	bool TryGroundAboveHub( out Transform where )
	{
		var start = WorldPosition.WithZ( TerrainWorldUnits.MetersToEngine( 2000f ) );
		var end = WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 300f );
		var tr = Scene.Trace.Ray( start, end ).WithoutTags( "player", "trigger" ).Run();
		where = new Transform( tr.HitPosition + Vector3.Up * 16f, Rotation.Identity );
		return tr.Hit;
	}

	/// <summary>Host: move this pawn through the portal (distance already re-checked by the caller).</summary>
	public void HostTravel( GameObject pawn )
	{
		var movement = pawn?.Components.Get<PlayerMovement>();
		if ( movement is null || !IsOpen )
			return;

		switch ( Kind )
		{
			case HubPortalKind.ToHub:
			{
				var hub = HubWorld.HostEnsureSpawned( Scene, HubPrefab,
					new Vector3( TerrainWorldUnits.MetersToEngine( HubPositionMeters.x ),
						TerrainWorldUnits.MetersToEngine( HubPositionMeters.y ),
						TerrainWorldUnits.MetersToEngine( HubPositionMeters.z ) ) );
				if ( hub is null )
					return;

				// Come back out 2 m in front of this portal, facing away from it.
				var back = new Transform(
					WorldPosition + WorldRotation.Forward.WithZ( 0f ).Normal * TerrainWorldUnits.MetersToEngine( 2f ) + Vector3.Up * 8f,
					Rotation.LookAt( WorldRotation.Forward.WithZ( 0f ).Normal, Vector3.Up ) );
				hub.HostRememberReturn( pawn, back );
				var arrive = hub.ArrivalTransform;
				movement.HostApplyEventSpawn( arrive.Position + Vector3.Up * 8f, arrive.Rotation );
				pawn.Components.Get<PlayerInventoryInteraction>()?.HostRefreshHubRecord( grantDailyAllowance: true );
				Log.Info( $"[Hub] {HubIdentity.DisplayName( pawn )} entered the hub." );
				break;
			}
			case HubPortalKind.ToWorld:
			{
				Transform back = default;
				var has = HubWorld.Instance is { IsValid: true } hub && hub.HostTakeReturn( pawn, out back );
				if ( !has )
				{
					var vitals = pawn.Components.Get<PlayerVitals>();
					if ( vitals is not null && vitals.TryResolveSpawnTransform( out var pos, out var rot ) )
						back = new Transform( pos, rot );
					else if ( !TryGroundAboveHub( out back ) )
					{
						Log.Warning( "[Hub] No return portal, spawn or ground above the hub for this player." );
						return;
					}
				}

				movement.HostApplyEventSpawn( back.Position, back.Rotation );
				Log.Info( $"[Hub] {HubIdentity.DisplayName( pawn )} went back to their world." );
				break;
			}
			case HubPortalKind.Teleport:
				if ( Target is { IsValid: true } t )
					movement.HostApplyEventSpawn( t.WorldPosition + Vector3.Up * 8f, t.WorldRotation );
				break;
		}
	}
}
