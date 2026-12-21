using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Cultivator (spawned from <c>prefabs/tools/cultivator_tool.prefab</c> while a <c>Sow</c> item is in the active hotbar slot;
/// Mark 2026-11-30: "plant them all without swapping them into their hotbar"). Attack2 opens its seed menu
/// (<see cref="CultivatorMenuHud"/>, the build menu's grid): every sowable seed this player has ever had. The picked seed comes
/// straight out of the bag / hotbar. Aimed at tilled soil, translucent matured plants show the pattern one click sows - the
/// profile's <c>sowCount</c> seeds on a line through the aim point (scrap 1, iron 3), each plant-coloured where it can go and red
/// where it cannot; the wheel turns the plants and the line round the middle seed (the build hammer's steps: 45°, Ctrl 15°).
/// Attack1 sows through <see cref="PlayerFarming.OwnerRequestCultivate"/>; the host lays the pattern from the cultivator it sees
/// (<see cref="FarmingAuthority.TryCultivate"/>). Seeds in the hand still sow the old way, and E still harvests.
/// </summary>
[Title( "Tool Cultivator" )]
public sealed class ToolCultivator : Component
{
	[Property, Group( "Input" ), Title( "Sow Action" )] public string SowAction { get; set; } = "Attack1";
	[Property, Group( "Input" ), Title( "Open Menu Action" )] public string OpenMenuAction { get; set; } = "Attack2";

	[Property, Group( "Sowing" ), Title( "Reach (m)" ), Range( 1f, 10f ), Step( 0.5f )]
	public float ReachMeters { get; set; } = 4f;

	[Property, Group( "Sowing" ), Title( "Scroll Rotate Step (deg)" )]
	public float ScrollYawStep { get; set; } = 45f;

	[Property, Group( "Sowing" ), Title( "Ctrl Scroll Rotate Step (deg)" )]
	public float FineYawStep { get; set; } = 15f;

	[Property, Group( "Debug" )] public bool LogSowing { get; set; }

	/// <summary>The seed the menu picked (kept on this machine across equips, so the cultivator comes back out ready).</summary>
	public string SelectedSeedId => _lastSeedId ?? string.Empty;

	/// <summary>Plant / pattern yaw the wheel sets.</summary>
	public float YawDegrees { get; private set; }

	public bool IsMenuOpen { get; private set; }

	/// <summary>The pattern's ghosts are up (aim on tilled soil, a seed picked): the wheel turns the plants instead of swapping items.</summary>
	public bool IsPreviewing { get; private set; }

	/// <summary>The hotbar leaves the wheel alone while this is true (menu grid scroll, or turning the plants).</summary>
	public bool OwnsMouseWheel => IsMenuOpen || IsPreviewing;

	/// <summary>HUD prompt the pawn's <see cref="PlayerFarming"/> shows ("Sow 3 Radish", "Pick seeds"); empty = farming's own (harvest).</summary>
	public string PromptText { get; private set; } = string.Empty;

	public string PromptKey { get; private set; } = "LMB";

	public event Action MenuOpenChanged;
	public event Action SeedChanged;

	/// <summary>Client-local: the last seed picked on this machine.</summary>
	static string _lastSeedId;

	GameObject _pawn;
	PlayerVitals _vitals;
	PlayerGameMenuController _menu;
	PlayerEquipment _equipment;
	PlayerInventory _inventory;
	PlayerHotbar _hotbar;

	readonly List<GameObject> _ghosts = new();
	readonly List<Vector3> _pattern = new();
	string _ghostSeedId;
	Vector3 _aimCenter;
	int _validCount;
	float _wheelAccumulator;
	int _cachedStock;
	double _nextStockAt;

	public void BindPawn( GameObject pawn ) => _pawn = pawn;

	protected override void OnDestroy()
	{
		DestroyGhosts();
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsLocalDriver() )
			return;

		if ( (_menu is not null && _menu.IsMenuOpen) || _vitals.CurrentHealth <= 0f )
		{
			ClearAim();
			if ( IsMenuOpen )
				SetMenuOpen( false );
			return;
		}

		if ( !string.IsNullOrWhiteSpace( OpenMenuAction ) && GameInput.Pressed( OpenMenuAction ) )
			SetMenuOpen( !IsMenuOpen );

		if ( IsMenuOpen )
		{
			ClearAim();
			return;
		}

		UpdatePattern();
		PollWheel();

		if ( _validCount > 0 && GameInput.Pressed( SowAction ) )
			RequestSow();
	}

	// ---- menu

	public void SetMenuOpen( bool open )
	{
		if ( IsMenuOpen == open )
			return;
		IsMenuOpen = open;
		if ( open )
			ClearAim();
		MenuOpenChanged?.Invoke();
	}

	/// <summary>The menu's pick: hold this seed and close the menu.</summary>
	public void SelectSeed( string seedId )
	{
		seedId = ResourceCatalog.NormalizeResourceId( seedId ?? string.Empty );
		if ( !ResourceDefinitionCatalog.IsSeed( seedId ) )
			return;
		if ( !string.Equals( _lastSeedId, seedId, StringComparison.OrdinalIgnoreCase ) )
		{
			_lastSeedId = seedId;
			_nextStockAt = 0;
			SeedChanged?.Invoke();
		}
		SetMenuOpen( false );
	}

	/// <summary>Right-click / a click beside the menu: close it and put the seed away, so the wheel swaps items again.</summary>
	public void CloseMenuAndPutAway()
	{
		SetMenuOpen( false );
		if ( string.IsNullOrEmpty( _lastSeedId ) )
			return;
		_lastSeedId = null;
		ClearAim();
		SeedChanged?.Invoke();
	}

	/// <summary>Seeds the cultivator plants per click (the main-hand item's <c>sowCount</c>).</summary>
	public int SowCount => ResolveProfile() is { } p ? Math.Clamp( p.SowCount, 1, FarmingRules.MaxSowCount ) : 1;

	/// <summary>Sowable seeds a player can pick: every resource row with a <c>seed</c> block they have ever had (or all of them with Show all recipes on), in catalog order.</summary>
	public static void ListSeeds( List<ResourceDefinitionData> into )
	{
		into.Clear();
		foreach ( var row in ResourceDefinitionCatalog.All )
		{
			if ( row?.Seed is null || string.IsNullOrWhiteSpace( row.Id ) )
				continue;
			if ( RecipeKnowledge.ShowAll || RecipeKnowledge.HasHadItem( row.Id ) )
				into.Add( row );
		}
	}

	/// <summary>Seeds of <paramref name="seedId"/> in this pawn's bag + hotbar.</summary>
	public int CountSeeds( string seedId )
	{
		if ( string.IsNullOrWhiteSpace( seedId ) )
			return 0;
		_inventory ??= Pawn.Components.Get<PlayerInventory>();
		_hotbar ??= Pawn.Components.Get<PlayerHotbar>();
		return (_inventory?.CountResource( seedId ) ?? 0) + (_hotbar?.CountResource( seedId ) ?? 0);
	}

	// ---- aim and ghosts

	void UpdatePattern()
	{
		var seedId = SelectedSeedId;
		var scene = Pawn.Scene.IsValid() ? Pawn.Scene : Sandbox.Game.ActiveScene;
		if ( !BuildViewCamera.TryGetViewRay( Pawn, out var origin, out var direction ) || scene is null || !scene.IsValid() )
		{
			ClearAim();
			return;
		}

		var reach = TerrainWorldUnits.MetersToEngine( Math.Max( 0.5f, ReachMeters ) );
		var tr = FarmingRules.TraceView( scene, Pawn, origin, direction, reach );
		var onSoil = tr.Hit && !FarmPlant.TryFindOnHierarchy( tr.GameObject, out _ )
		             && FarmingRules.TryResolveSowSurface( scene, Pawn, tr.HitPosition, out _ );
		if ( !onSoil )
		{
			// Off the soil (or on a plant: E harvests it) - nothing to show, farming's own prompt runs.
			ClearAim();
			return;
		}

		if ( string.IsNullOrEmpty( seedId ) )
		{
			ClearAim();
			SetPrompt( "Pick seeds to sow", "RMB" );
			return;
		}

		var stock = SeedStock( seedId );
		ResourceDefinitionCatalog.TryGetSeed( seedId, out var data );
		var plantName = !string.IsNullOrWhiteSpace( data?.PlantName ) ? data.PlantName : ResourceCatalog.Resolve( seedId ).DisplayName;
		if ( ToolDurability.IsActiveToolBroken( Pawn ) )
		{
			ClearAim();
			SetPrompt( "Cultivator broken - repair at a workbench", "RMB" );
			return;
		}

		_aimCenter = tr.HitPosition;
		var profile = ResolveProfile();
		FarmingRules.SowPattern( _aimCenter, YawDegrees, SowCount, profile?.SowSpacingMeters ?? 0.5f, _pattern );
		EnsureGhosts( scene, seedId, data, _pattern.Count );

		var validTint = FarmingRules.ParseColor( data?.Color, new Color( 0.35f, 0.65f, 0.25f ) ).WithAlpha( 0.45f );
		var rotation = Rotation.FromYaw( YawDegrees );
		_validCount = 0;
		for ( var i = 0; i < _pattern.Count; i++ )
		{
			var ghost = _ghosts[i];
			var resolved = FarmingRules.TryResolveSowSurface( scene, Pawn, _pattern[i], out var surface );
			// Seeds go in left to right while the bag lasts, as the host plants them
			var valid = resolved && FarmingRules.CanSowAt( surface, out _, out _ ) && _validCount < stock;
			if ( valid )
				_validCount++;
			ghost.Enabled = true;
			ghost.WorldPosition = surface;
			ghost.WorldRotation = rotation;
			var tint = valid ? validTint : FarmingRules.InvalidGhostTint;
			foreach ( var renderer in ghost.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
				renderer.Tint = tint;
		}

		IsPreviewing = true;
		if ( stock <= 0 )
			SetPrompt( $"Out of {ResourceCatalog.Resolve( seedId ).DisplayName}", "RMB" );
		else if ( _validCount <= 0 )
			SetPrompt( string.Empty );
		else
			SetPrompt( _validCount == 1 ? $"Sow {plantName}" : $"Sow {_validCount} {plantName}", "LMB" );
	}

	/// <summary>One wheel detent = one step, a fractional wheel carried over (the build hammer's rule).</summary>
	void PollWheel()
	{
		if ( !IsPreviewing )
		{
			_wheelAccumulator = 0f;
			return;
		}

		_wheelAccumulator += Input.MouseWheel.y;
		var notches = (int)MathF.Truncate( _wheelAccumulator );
		if ( notches == 0 )
			return;
		_wheelAccumulator -= notches;
		var step = GameInput.Down( "BuildFineRotate" ) ? FineYawStep : ScrollYawStep;
		YawDegrees = ((YawDegrees + notches * step) % 360f + 360f) % 360f;
	}

	void RequestSow()
	{
		var farming = Pawn.Components.Get<PlayerFarming>();
		if ( farming is null )
		{
			Log.Warning( "[ToolCultivator] Pawn has no PlayerFarming component — add it to the player prefab." );
			return;
		}

		farming.OwnerRequestCultivate( SelectedSeedId, _aimCenter, YawDegrees );
		Pawn.Components.Get<PlayerAnimation>()?.PlayAction( "cultivator_plant" );
		_nextStockAt = 0;
		if ( LogSowing )
			Log.Info( $"[ToolCultivator] sow {SelectedSeedId} x{_validCount} at {_aimCenter} yaw {YawDegrees:0}" );
	}

	/// <summary>Bag + hotbar count of the picked seed, re-read a few times a second (preview only; the host counts for real).</summary>
	int SeedStock( string seedId )
	{
		if ( Time.NowDouble < _nextStockAt )
			return _cachedStock;
		_nextStockAt = Time.NowDouble + 0.15;
		_cachedStock = CountSeeds( seedId );
		return _cachedStock;
	}

	void EnsureGhosts( Scene scene, string seedId, FarmPlantData data, int count )
	{
		if ( _ghosts.Count == count && string.Equals( _ghostSeedId, seedId, StringComparison.OrdinalIgnoreCase ) && _ghosts.TrueForAll( g => g.IsValid() ) )
			return;

		DestroyGhosts();
		_ghostSeedId = seedId;
		for ( var i = 0; i < count; i++ )
		{
			var ghost = new GameObject( true, "cultivator_ghost" );
			ghost.Parent = scene;
			ghost.Tags.Add( "farmpreview" );
			FarmPlant.BuildStageVisual( ghost, data, FarmPlantStage.Matured, tintOverride: FarmingRules.InvalidGhostTint, previewGhost: true );
			_ghosts.Add( ghost );
		}
	}

	void ClearAim()
	{
		IsPreviewing = false;
		_validCount = 0;
		for ( var i = 0; i < _ghosts.Count; i++ )
		{
			if ( _ghosts[i].IsValid() )
				_ghosts[i].Enabled = false;
		}
		SetPrompt( string.Empty );
	}

	void DestroyGhosts()
	{
		for ( var i = 0; i < _ghosts.Count; i++ )
		{
			if ( _ghosts[i].IsValid() )
				_ghosts[i].Destroy();
		}
		_ghosts.Clear();
		_ghostSeedId = null;
	}

	void SetPrompt( string text, string key = "LMB" )
	{
		PromptText = text ?? string.Empty;
		PromptKey = key;
	}

	EquipmentProfileData ResolveProfile()
	{
		_equipment ??= Pawn.Components.Get<PlayerEquipment>();
		var id = _equipment?.GetSlotResourceId( EquipmentSlot.MainHand );
		return EquipmentCatalog.TryGet( id, out var profile ) ? profile : null;
	}

	// ---- dev console

	/// <summary>Usage: <c>cultivator_menu</c> - open / close the local pawn's cultivator seed menu (dev: screenshots).</summary>
	[ConCmd( "cultivator_menu" )]
	public static void ConCmdCultivatorMenu()
	{
		var tool = FindLocal();
		if ( tool is null )
			return;
		tool.SetMenuOpen( !tool.IsMenuOpen );
		Log.Info( $"[ToolCultivator] menu {(tool.IsMenuOpen ? "open" : "closed")}" );
	}

	/// <summary>Usage: <c>cultivator_seed &lt;seed id&gt; [yaw]</c> - pick the seed (and the plant yaw) without the menu (dev / tests).</summary>
	[ConCmd( "cultivator_seed" )]
	public static void ConCmdCultivatorSeed( string seedId, float yaw = -1f )
	{
		var tool = FindLocal();
		if ( tool is null )
			return;
		tool.SelectSeed( seedId );
		if ( yaw >= 0f )
			tool.YawDegrees = yaw % 360f;
		Log.Info( $"[ToolCultivator] seed '{tool.SelectedSeedId}', {tool.SowCount} per click, yaw {tool.YawDegrees:0}" );
	}

	static ToolCultivator FindLocal()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is not null && scene.IsValid() )
		{
			foreach ( var tool in scene.GetAllComponents<ToolCultivator>() )
			{
				if ( tool is not null && tool.IsValid() && tool.IsLocalDriver() )
					return tool;
			}
		}
		Log.Warning( "[ToolCultivator] no cultivator in the local pawn's hand (equip cultivator_scrap or cultivator_iron)." );
		return null;
	}

	GameObject Pawn => _pawn is { IsValid: true } ? _pawn : GameObject;

	bool IsLocalDriver()
	{
		if ( _pawn is null || !_pawn.IsValid() )
			return false;

		_vitals ??= _pawn.Components.Get<PlayerVitals>();
		_menu ??= _pawn.Components.Get<PlayerGameMenuController>();
		return _vitals is not null && _vitals.IsLocalInputOwnedPawn();
	}
}
