using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Stealth and mind augments from Mark's AugmentsList sheet (2026-12-28). Enemy side in <c>EntityBrain.Augments.cs</c>.
/// <list type="bullet">
/// <item><b>Flash Burst</b> (Feet / Toes trigger): "Temporarily blind opponents for 3-5s ... Shoots where players crosshair is
/// pointing" - a flash shot that bursts at what it hits and blinds every enemy within its radius.</item>
/// <item><b>Smoke Vent</b> (Legs / Calves utility): "Release smoke from the player to conceal their location. Smoke lingers
/// and only burns for 5s" - a cloud where you stand; a player inside it is no target.</item>
/// <item><b>Cloak</b> (Head / Cranium utility): "Temporarily become nearly invisible. Ferals and Ascendants only see you if
/// you use an attack or make very loud noises" - other peers draw only your shadow; a swing, a shot, chopping, mining,
/// building or another augment ends it.</item>
/// <item><b>Hackd</b> (Head / Cranium trigger): the robot or augmented feral under the crosshair fights for you
/// (<see cref="EntityBrain.HostHack"/>).</item>
/// <item><b>Null Gaze</b> (Head / Eye utility): "Disable enemy augments for 10s" - the robot or augmented feral you look at
/// loses its special moves, a player you look at loses every augment.</item>
/// </list>
/// </summary>
public sealed partial class PlayerAugments
{
	const float GazeRangeMeters = 25f;
	const float GazeHalfDegrees = 12f;
	const float CloakRescanSeconds = 0.5f;

	/// <summary>Host-authored: Cloak is running. Other peers draw this pawn as a shadow; enemies cannot target it.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsCloaked { get; private set; }

	/// <summary>Host-authored: Null Gaze has switched this pawn's augments off (<see cref="TryGetActiveDefinition"/>).</summary>
	[Sync( SyncFlags.FromHost )] public bool AugmentsNulled { get; private set; }

	double _hostCloakUntil;
	double _hostNulledUntil;

	sealed class SmokeCloud
	{
		public Vector3 Center;
		public float RadiusUnits;
		public double Until;
	}

	/// <summary>Host: every smoke cloud in the world (a player inside one is hidden from enemies).</summary>
	static readonly List<SmokeCloud> HostSmokeClouds = new();

	readonly List<(ModelRenderer Renderer, ModelRenderer.ShadowRenderType Was)> _cloakHidden = new();
	bool _cloakDrawn;
	double _cloakRescanAt;

	sealed class HackedBrain
	{
		public EntityBrain Brain;
		public double Until;
	}

	readonly List<HackedBrain> _hostHacked = new();

	// ── Enemies' view ───────────────────────────────────────────────────────────────────────

	/// <summary>Host: is <paramref name="player"/> hidden from enemies now (Cloak, or standing in a Smoke Vent cloud)?</summary>
	public static bool IsConcealedFromEnemies( GameObject player )
	{
		if ( player is null || !player.IsValid() )
			return false;

		if ( player.Components.Get<PlayerAugments>() is { IsCloaked: true } )
			return true;

		if ( HostSmokeClouds.Count == 0 )
			return false;

		var now = Time.NowDouble;
		var pos = player.WorldPosition;
		for ( var i = HostSmokeClouds.Count - 1; i >= 0; i-- )
		{
			var cloud = HostSmokeClouds[i];
			if ( now >= cloud.Until )
			{
				HostSmokeClouds.RemoveAt( i );
				continue;
			}

			if ( Vector3.DistanceBetween( pos, cloud.Center ) <= cloud.RadiusUnits )
				return true;
		}

		return false;
	}

	/// <summary>Host: a noise this pawn made (<see cref="EntityNoiseBus.Emit"/>). A loud one ends Cloak.</summary>
	public static void HostNoteNoise( GameObject source, EntityNoiseKind kind )
	{
		if ( source is null || !source.IsValid() )
			return;

		if ( kind is not (EntityNoiseKind.Swing or EntityNoiseKind.Bow or EntityNoiseKind.ChopTree or EntityNoiseKind.Chop
		     or EntityNoiseKind.Mine or EntityNoiseKind.Build) )
			return;

		var augments = source.Components.Get<PlayerAugments>() ?? source.Root?.Components.Get<PlayerAugments>();
		augments?.HostBreakCloak();
	}

	// ── Cloak ───────────────────────────────────────────────────────────────────────────────

	void HostBeginCloak( AugmentDefinition def )
	{
		_hostCloakUntil = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 10f);
		IsCloaked = true;
		RpcAugmentFx( (byte)AugmentFxKind.Ring, (byte)AugmentFxColor.Cyber, GameObject.WorldPosition + Vector3.Up * 4f,
			GameObject.WorldPosition, TerrainWorldUnits.MetersToEngine( 1f ), 0.4f );
	}

	/// <summary>Host: end Cloak now (an attack or a loud noise gave the player away).</summary>
	public void HostBreakCloak()
	{
		if ( !HasHostAuthority || !IsCloaked )
			return;

		IsCloaked = false;
		_hostCloakUntil = 0;
	}

	void TickStealthHost()
	{
		var now = Time.NowDouble;
		if ( IsCloaked && now >= _hostCloakUntil )
			IsCloaked = false;

		if ( AugmentsNulled && now >= _hostNulledUntil )
			AugmentsNulled = false;

		for ( var i = _hostHacked.Count - 1; i >= 0; i-- )
		{
			var h = _hostHacked[i];
			if ( h.Brain is null || !h.Brain.IsValid() || now >= h.Until || !h.Brain.IsHacked )
				_hostHacked.RemoveAt( i );
		}
	}

	/// <summary>Every peer: while cloaked, everyone but the owner sees only the pawn's shadow.</summary>
	void TickCloakVisual()
	{
		var hide = IsCloaked && !IsLocalManagingClient();
		if ( !hide )
		{
			if ( _cloakDrawn )
			{
				for ( var i = 0; i < _cloakHidden.Count; i++ )
				{
					var (renderer, was) = _cloakHidden[i];
					if ( renderer is not null && renderer.IsValid() )
						renderer.RenderType = was;
				}

				_cloakHidden.Clear();
				_cloakDrawn = false;
			}

			return;
		}

		// New pieces (a weapon drawn, armor put on) are caught by the rescan.
		if ( _cloakDrawn && RealTime.GlobalNow < _cloakRescanAt )
			return;

		_cloakDrawn = true;
		_cloakRescanAt = RealTime.GlobalNow + CloakRescanSeconds;
		foreach ( var renderer in GameObject.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer is null || !renderer.IsValid() || renderer.RenderType == ModelRenderer.ShadowRenderType.ShadowsOnly )
				continue;

			var known = false;
			for ( var i = 0; i < _cloakHidden.Count; i++ )
			{
				if ( _cloakHidden[i].Renderer == renderer )
				{
					known = true;
					break;
				}
			}

			if ( !known )
				_cloakHidden.Add( (renderer, renderer.RenderType) );
			renderer.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
		}
	}

	// ── Smoke Vent ──────────────────────────────────────────────────────────────────────────

	void HostSmokeVent( AugmentDefinition def )
	{
		var radius = TerrainWorldUnits.MetersToEngine( def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 4f );
		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 5f;
		var center = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.8f );
		HostSmokeClouds.Add( new SmokeCloud { Center = center, RadiusUnits = radius, Until = Time.NowDouble + seconds } );

		// The placeholder cloud: a few grey puffs for its life.
		for ( var i = 0; i < 6; i++ )
		{
			var angle = i / 6f * MathF.PI * 2f;
			var offset = new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0.2f ) * (radius * 0.45f);
			RpcAugmentFx( (byte)AugmentFxKind.Burst, (byte)AugmentFxColor.Steel, center + offset, center, radius * 0.55f, seconds );
		}
	}

	// ── Flash Burst ─────────────────────────────────────────────────────────────────────────

	void HostFlashBurst( AugmentDefinition def )
	{
		var from = GameObject.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.6f ) + HostAimFlatForward() * TerrainWorldUnits.MetersToEngine( 0.5f );
		var dir = (HostAimPoint( AugmentAimRangeMeters, out _ ) - from).Normal;
		var p = HostLaunchProjectile( from, dir * SpeedUnits( def, 40f ), 1.5f );
		p.SplashMeters = def.EffectRadiusMeters > 0f ? def.EffectRadiusMeters : 5f;
		p.BlindSeconds = def.EffectSeconds > 0f ? def.EffectSeconds : 4f;
		p.Damage = def.Damage;
		p.Color = AugmentFxColor.White;
		p.VisualSize = 2f;
		p.Kind = "flash_burst";
	}

	/// <summary>Host: blind every enemy within <paramref name="radiusMeters"/>; players caught in it are dazed briefly.</summary>
	void HostBlindArea( Vector3 center, float radiusMeters, float seconds )
	{
		var victims = new List<AugmentVictim>();
		HostCollectVictims( center, TerrainWorldUnits.MetersToEngine( radiusMeters ), victims );
		for ( var i = 0; i < victims.Count; i++ )
		{
			var v = victims[i];
			if ( !HostMayAffect( v.Root ) )
				continue;

			if ( v.IsPlayer )
			{
				HostStunVictim( v.Root, Math.Min( 1f, seconds * 0.25f ) );
				continue;
			}

			v.Root.Components.Get<EntityBrain>()?.HostBlind( seconds );
		}
	}

	// ── Gaze targets (Hackd, Null Gaze) ─────────────────────────────────────────────────────

	/// <summary>
	/// The creature or player nearest the crosshair line within <see cref="GazeRangeMeters"/> and
	/// <see cref="GazeHalfDegrees"/>, in sight. <paramref name="filter"/> narrows it. Owner (pre-check) and host share it.
	/// </summary>
	GameObject FindGazeTarget( Vector3 origin, Vector3 dir, Func<GameObject, bool> filter )
	{
		if ( dir.LengthSquared < 1e-6f )
			return null;
		dir = dir.Normal;

		var range = TerrainWorldUnits.MetersToEngine( GazeRangeMeters );
		var minDot = MathF.Cos( GazeHalfDegrees * MathF.PI / 180f );
		GameObject best = null;
		var bestDot = minDot;

		void Consider( GameObject root )
		{
			if ( root is null || !root.IsValid() || root == GameObject || root == GameObject.Root )
				return;
			if ( filter is not null && !filter( root ) )
				return;

			var mid = root.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 0.9f );
			var to = mid - origin;
			var distance = to.Length;
			if ( distance < 1f || distance > range )
				return;

			var dot = Vector3.Dot( to / distance, dir );
			if ( dot <= bestDot )
				return;

			var tr = Scene.Trace.Ray( origin, mid )
				.IgnoreGameObjectHierarchy( GameObject.Root )
				.IgnoreGameObjectHierarchy( root )
				.WithoutTags( "buildpreview", "player" )
				.Run();
			if ( tr.Hit )
				return;

			bestDot = dot;
			best = root;
		}

		foreach ( var locomotion in Scene.GetAllComponents<EntityLocomotion>() )
		{
			if ( locomotion?.GameObject is { } go && go.Components.Get<EntityVitals>() is { IsDead: false } )
				Consider( go );
		}

		foreach ( var movement in Scene.GetAllComponents<PlayerMovement>() )
		{
			if ( movement?.GameObject is { } go && go.Components.Get<PlayerVitals>() is { CurrentHealth: > 0.001f } )
				Consider( go );
		}

		return best;
	}

	static bool IsMachineOrAscendedEnemy( GameObject root ) =>
		root.Components.Get<EntityVitals>() is { IsMachineOrAscended: true } && root.Components.Get<EntityBrain>() is not null;

	static bool IsNullGazeTarget( GameObject root ) =>
		IsMachineOrAscendedEnemy( root ) || root.Components.Get<PlayerAugments>() is not null;

	static bool IsLivingCreatureOrPlayer( GameObject root ) =>
		root.Components.Get<EntityVitals>() is not null || root.Components.Get<PlayerVitals>() is not null;

	/// <summary>Owner: refuse a Hackd / Null Gaze / Reel-Strike press with nothing to aim it at (no cooldown, no strata).</summary>
	bool OwnerHasGazeTarget( AugmentDefinition def )
	{
		ResolveOwnerAim( out var origin, out var dir );
		Func<GameObject, bool> filter = IsLivingCreatureOrPlayer;
		if ( def.ResolvedAbility == AugmentAbility.Hackd )
			filter = IsMachineOrAscendedEnemy;
		else if ( def.ResolvedAbility == AugmentAbility.NullGaze )
			filter = IsNullGazeTarget;
		if ( FindGazeTarget( origin, dir, filter ) is not null )
			return true;

		ShowAugmentNotice( def.ResolvedAbility switch
		{
			AugmentAbility.Hackd => "Look at a robot or an augmented feral to hack it",
			AugmentAbility.NullGaze => "Look at a robot, an augmented feral or a player",
			_ => "Look at something to reel in",
		} );
		return false;
	}

	// ── Hackd ───────────────────────────────────────────────────────────────────────────────

	void HostHackd( AugmentDefinition def )
	{
		var target = FindGazeTarget( _hostAimOrigin, _hostAimDir, IsMachineOrAscendedEnemy );
		var brain = target?.Components.Get<EntityBrain>();
		if ( brain is null )
			return;

		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 15f;
		if ( !brain.HostHack( GameObject, seconds ) )
			return;

		_hostHacked.Add( new HackedBrain { Brain = brain, Until = Time.NowDouble + seconds } );
		var mid = target.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f );
		RpcAugmentFx( (byte)AugmentFxKind.Beam, (byte)AugmentFxColor.Cyber, EyeWorldPosition(), mid, 0f, 0.5f );
		RpcAugmentFx( (byte)AugmentFxKind.Ring, (byte)AugmentFxColor.Cyber, target.WorldPosition + Vector3.Up * 4f, mid,
			TerrainWorldUnits.MetersToEngine( 0.8f ), seconds );
	}

	// ── Null Gaze ───────────────────────────────────────────────────────────────────────────

	void HostNullGaze( AugmentDefinition def )
	{
		var target = FindGazeTarget( _hostAimOrigin, _hostAimDir, IsNullGazeTarget );
		if ( target is null || !HostMayAffect( target ) )
			return;

		var seconds = def.EffectSeconds > 0f ? def.EffectSeconds : 10f;
		if ( target.Components.Get<PlayerAugments>() is { } other )
			other.HostNullify( seconds );
		else
			target.Components.Get<EntityBrain>()?.HostNullSpecials( seconds );

		RpcAugmentFx( (byte)AugmentFxKind.Beam, (byte)AugmentFxColor.Void, EyeWorldPosition(),
			target.WorldPosition + Vector3.Up * TerrainWorldUnits.MetersToEngine( 1f ), 0f, 0.5f );
	}

	/// <summary>Host: every augment of this pawn stops working for <paramref name="seconds"/> (Null Gaze); Cloak drops too.</summary>
	public void HostNullify( float seconds )
	{
		if ( !HasHostAuthority || seconds <= 0f )
			return;

		_hostNulledUntil = Math.Max( _hostNulledUntil, Time.NowDouble + seconds );
		AugmentsNulled = true;
		HostBreakCloak();
	}
}
