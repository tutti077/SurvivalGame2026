using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Placeable campfire: fuel 0–20 (each wood = 60s), auto-lit while fueled (orange / grey),
/// E adds wood from inventory. Proximity unlocks campfire cooking recipes. Walking into a lit fire
/// sets players and creatures on fire (the <c>onFire</c> status, <see cref="StatusEffects"/>).
/// </summary>
[Title( "Campfire" )]
public sealed class Campfire : Component, IWorldSaveState
{
	public const string StationId = "campfire";
	public const string FuelResourceId = "resource_woodBasic";

	static readonly List<Campfire> Active = new();

	[Property, Group( "Campfire" ), Title( "Max fuel units" ), Range( 1, 40 )]
	public int MaxFuelUnits { get; set; } = 20;

	[Property, Group( "Campfire" ), Title( "Seconds per fuel unit" ), Range( 10f, 300f )]
	public float SecondsPerFuelUnit { get; set; } = 60f;

	[Property, Group( "Campfire" ), Title( "Cooking range (m)" ), Range( 1f, 20f )]
	public float CookingRangeMeters { get; set; } = 5f;

	[Property, Group( "Campfire" ), Title( "Add-fuel reach (m)" ), Range( 1f, 8f )]
	public float AddFuelReachMeters { get; set; } = 3f;

	/// <summary>Lit fire warms pawns this far away: first comfort tick on its own, second tick under a roof (see <see cref="PlayerVitals"/> comfort).</summary>
	[Property, Group( "Campfire" ), Title( "Warmth range (m)" ), Range( 1f, 20f )]
	public float WarmthRangeMeters { get; set; } = 5f;

	/// <summary>A player or creature whose FEET come this close to the fire's centre over a lit fire catches fire (Mark 2026-11-30).
	/// 0.4 m is the inside of the stone ring (stones at 0.48-0.64 m, ember bed 0.38 m): walking into the fire burns, touching or
	/// stepping on the stones does not (Mark 2026-12-16: "onFire! Debuff should be applied when the player walks directly into a
	/// campfire, right now i step on the rock and im burning"; it was 0.8 m measured against the pawn's collider).</summary>
	[Property, Group( "Campfire" ), Title( "Burn radius (m)" ), Range( 0.2f, 3f )]
	public float BurnRadiusMeters { get; set; } = 0.4f;

	/// <summary>How high above the fire's base the burn zone reaches (standing on the logs counts).</summary>
	[Property, Group( "Campfire" ), Title( "Burn height (m)" ), Range( 0.2f, 3f )]
	public float BurnHeightMeters { get; set; } = 1.2f;

	[Property, Group( "Campfire" ), Title( "Lit color" )]
	public Color LitColor { get; set; } = new( 1f, 0.45f, 0.12f );

	[Property, Group( "Campfire" ), Title( "Unlit color" )]
	public Color UnlitColor { get; set; } = new( 0.45f, 0.45f, 0.48f );

	/// <summary>Child object carrying the PointLight + FireLightFlicker; enabled only while lit.</summary>
	[Property, Group( "Campfire" ), Title( "Fire light" )]
	public GameObject FireLight { get; set; }

	/// <summary>
	/// The ember bed renderer that takes <see cref="LitColor"/> / <see cref="UnlitColor"/> (the campfire model from
	/// <c>Blender/scripts/create_camp_props.py</c> keeps its stones and logs untinted). Empty = tint the first renderer.
	/// </summary>
	[Property, Group( "Campfire" ), Title( "Ember renderer" )]
	public GameObject Embers { get; set; }

	[Sync] public int FuelUnits { get; private set; }
	[Sync] public bool IsLit { get; private set; }

	/// <summary>Host: a fire that never runs out (a feral camp's centre fire, Mark 2026-12-18: "a campfire in the middle that's lit for all the camps").</summary>
	public bool KeepsBurning { get; private set; }

	/// <summary>Host, from the camp spawner: fill the fire and keep it lit for good.</summary>
	public void HostKeepBurning()
	{
		if ( !HasHostAuthority )
			return;
		KeepsBurning = true;
		FuelUnits = Math.Max( 1, MaxFuelUnits );
		_burnProgress = 0f;
		SetLit( true );
	}

	float _burnProgress;
	ModelRenderer _renderer;
	/// <summary>Host: the burn zone is checked this often while lit (the status lasts 5 s, so this only needs to be quick enough to feel instant).</summary>
	const float BurnContactInterval = 0.25f;
	float _burnContactTimer;

	public static IReadOnlyList<Campfire> All => Active;

	public bool HasHostAuthority =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !Active.Contains( this ) )
			Active.Add( this );
	}

	protected override void OnDisabled()
	{
		Active.Remove( this );
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		Active.Remove( this );
		base.OnDestroy();
	}

	protected override void OnStart()
	{
		base.OnStart();
		_renderer = Components.Get<ModelRenderer>( FindMode.EverythingInSelf );
		ApplyLitVisual();
	}

	/// <summary>World save (<see cref="WorldBaseSave"/>): fuel left and how far the burning unit has gone (lit follows the fuel).</summary>
	public void HostWriteSave( Dictionary<string, string> state )
	{
		state["fire.fuel"] = SaveState.Of( FuelUnits );
		state["fire.burn"] = SaveState.Of( _burnProgress );
	}

	public void HostReadSave( IReadOnlyDictionary<string, string> state )
	{
		if ( !HasHostAuthority )
			return;
		FuelUnits = Math.Clamp( SaveState.GetInt( state, "fire.fuel", FuelUnits ), 0, Math.Max( 0, MaxFuelUnits ) );
		_burnProgress = Math.Max( 0f, SaveState.GetFloat( state, "fire.burn", 0f ) );
		IsLit = FuelUnits > 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		// Tint follows [Sync] IsLit on clients too.
		ApplyLitVisual();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !HasHostAuthority )
			return;

		TickBurn( Time.Delta );
		TickBurnContact( Time.Delta );
	}

	/// <summary>Host, while lit: anything living inside the burn zone gets (or keeps) <c>onFire</c>.</summary>
	void TickBurnContact( float dt )
	{
		if ( !IsLit )
		{
			_burnContactTimer = 0f;
			return;
		}

		_burnContactTimer -= dt;
		if ( _burnContactTimer > 0f )
			return;

		_burnContactTimer = BurnContactInterval;
		var scene = Scene;
		if ( scene is null || !scene.IsValid() )
			return;

		var radius = TerrainWorldUnits.MetersToEngine( Math.Max( 0.1f, BurnRadiusMeters ) );
		var height = TerrainWorldUnits.MetersToEngine( Math.Max( 0.1f, BurnHeightMeters ) );
		var origin = WorldPosition;
		var zone = new BBox( origin + new Vector3( -radius, -radius, -4f ), origin + new Vector3( radius, radius, height ) );
		foreach ( var go in scene.FindInPhysics( zone ) )
		{
			// Players and creatures only (StatusEffects rejects build pieces, trees, this fire's own collider).
			if ( go is null || !go.IsValid() || go == GameObject )
				continue;

			// The zone finds anything whose collider reaches it; only feet inside the ring count, so a pawn brushing or
			// standing on the stones stays unburnt.
			if ( !FeetInsideFire( go, origin, radius, height ) )
				continue;

			// A touch that sets a player alight plays the hurt grunt once (Mark 2026-11-30); staying in the fire only tops
			// the 5 s back up, and a pawn's second collider in the zone finds it already burning.
			var alreadyBurning = StatusEffects.Has( go, StatusEffectCatalog.OnFireId );
			if ( StatusEffects.HostApply( go, StatusEffectCatalog.OnFireId ) && !alreadyBurning )
				go.Components.GetInAncestorsOrSelf<PlayerVitals>()?.HostPlayHurtSound();
		}
	}

	/// <summary>True when the player's or creature's own origin (its feet) stands within <paramref name="radius"/> of the fire's
	/// centre, level with or above the base and below the burn height.</summary>
	static bool FeetInsideFire( GameObject go, Vector3 origin, float radius, float height )
	{
		var body = (Component)go.Components.GetInAncestorsOrSelf<PlayerVitals>() ?? go.Components.GetInAncestorsOrSelf<EntityVitals>();
		var feet = body is not null && body.IsValid() ? body.GameObject.WorldPosition : go.WorldPosition;
		var d = feet - origin;
		return d.WithZ( 0f ).Length <= radius && d.z >= -4f && d.z <= height;
	}

	void TickBurn( float dt )
	{
		if ( KeepsBurning )
		{
			FuelUnits = Math.Max( 1, MaxFuelUnits );
			SetLit( true );
			return;
		}

		if ( FuelUnits <= 0 )
		{
			SetLit( false );
			_burnProgress = 0f;
			return;
		}

		SetLit( true );
		_burnProgress += Math.Max( 0f, dt );
		var perUnit = Math.Max( 1f, SecondsPerFuelUnit );
		while ( _burnProgress >= perUnit && FuelUnits > 0 )
		{
			_burnProgress -= perUnit;
			FuelUnits--;
		}

		if ( FuelUnits <= 0 )
		{
			FuelUnits = 0;
			_burnProgress = 0f;
			SetLit( false );
		}
	}

	void SetLit( bool lit )
	{
		if ( IsLit == lit )
		{
			ApplyLitVisual();
			return;
		}

		IsLit = lit;
		ApplyLitVisual();
	}

	/// <summary>The IsLit the light and tint were last set for (null = never): only a change touches them, so the camp
	/// distance cull (CampPieceDistanceCull) can switch a far camp's light off without this turning it on next frame.</summary>
	bool? _appliedLit;

	void ApplyLitVisual()
	{
		if ( _appliedLit == IsLit )
			return;
		_appliedLit = IsLit;

		if ( FireLight is not null && FireLight.IsValid() && FireLight.Enabled != IsLit )
			FireLight.Enabled = IsLit;

		_renderer ??= Embers is { IsValid: true }
			? Embers.Components.Get<ModelRenderer>( FindMode.EverythingInSelf )
			: Components.Get<ModelRenderer>( FindMode.EverythingInSelf );
		if ( _renderer is null || !_renderer.IsValid() )
			return;

		_renderer.Tint = IsLit ? LitColor : UnlitColor;
	}

	public bool HostTryAddFuelFrom( PlayerInventory inventory )
	{
		if ( !HasHostAuthority || inventory is null || !inventory.HasHostAuthority )
			return false;

		if ( FuelUnits >= Math.Max( 1, MaxFuelUnits ) )
			return false;

		var ingredients = new[]
		{
			new CraftingIngredient { ResourceId = FuelResourceId, Amount = 1 }
		};
		if ( !inventory.HostTryConsumeResources( ingredients ) )
			return false;

		FuelUnits = Math.Min( MaxFuelUnits, FuelUnits + 1 );
		SetLit( true );
		return true;
	}

	public static bool IsPlayerNearLitOrFueledStation( GameObject player, string stationId, float? rangeMetersOverride = null )
	{
		if ( player is null || !player.IsValid() )
			return false;

		if ( !string.Equals( stationId, StationId, StringComparison.OrdinalIgnoreCase ) )
			return false;

		var origin = player.WorldPosition;

		for ( var i = 0; i < Active.Count; i++ )
		{
			var fire = Active[i];
			if ( fire is null || !fire.IsValid() || !fire.GameObject.IsValid() )
				continue;

			// Cooking available while the fire has fuel (auto-lit) or still showing lit.
			if ( fire.FuelUnits <= 0 && !fire.IsLit )
				continue;

			var meters = rangeMetersOverride ?? fire.CookingRangeMeters;
			var range = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, meters ) );
			if ( (fire.GameObject.WorldPosition - origin).LengthSquared <= range * range )
				return true;
		}

		return false;
	}

	/// <summary>A lit (fuelled) campfire has <paramref name="worldPosition"/> inside its <see cref="WarmthRangeMeters"/>.</summary>
	public static bool IsLitCampfireWithinWarmth( Vector3 worldPosition )
	{
		for ( var i = 0; i < Active.Count; i++ )
		{
			var fire = Active[i];
			if ( fire is null || !fire.IsValid() || !fire.GameObject.IsValid() )
				continue;

			if ( !fire.IsLit && fire.FuelUnits <= 0 )
				continue;

			var range = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, fire.WarmthRangeMeters ) );
			if ( (fire.GameObject.WorldPosition - worldPosition).LengthSquared <= range * range )
				return true;
		}

		return false;
	}

	public static bool TryFindFocusedCampfire( GameObject viewer, float reachMeters, out Campfire campfire )
	{
		campfire = null;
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
			var c = go.Components.Get<Campfire>();
			if ( c is not null && c.Enabled )
			{
				campfire = c;
				return true;
			}
		}

		return false;
	}
}
