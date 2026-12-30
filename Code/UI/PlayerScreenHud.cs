using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Single <see cref="PanelComponent"/> for local pawn HUD: vitals, harvest prompt, and game menu.
/// Replaces three separate panel roots (each ticked layout/audio separately).
/// </summary>
[Title( "Player Screen HUD" )]
public sealed class PlayerScreenHud : PanelComponent
{
	const float BarWidth = 360f;
	const float BarHeight = 22f;
	const float BarGap = 6f;
	const float FoodSlotSize = 36f;
	const float FoodSlotGap = 6f;
	const float FoodRowTopGap = 8f;
	const float VitalsMargin = 16f;
	/// <summary>
	/// Height of the bottom-left HUD strip (health + stamina bars, the strata bar's row, food slots and the screen margin). It
	/// stays visible over the menu, so the menu side columns end above it instead of running underneath
	/// it (Mark 2026-11-09: the health bar covered the equipment / crafting menu). The buff / debuff
	/// squares live in the top-left corner (<see cref="StatusEffectsHud"/>). The strata bar's row is counted whether or not it
	/// shows, so installing a Strata Battery never pushes the vitals under a menu column.
	/// </summary>
	public const float VitalsStripHeight = VitalsMargin + BarHeight * 3f + BarGap * 2f + FoodRowTopGap + FoodSlotSize;
	/// <summary>Top inset of the menu side anchors, so a full-height column never touches the screen edge.</summary>
	public const float MenuColumnTopInset = 12f;

	/// <summary>Top of the right menu column: below the minimap frame (16 px inset, 180 px map, zoom and wind rows, padding) plus a gap.</summary>
	public const float MenuRightColumnTopInset = 16f + 6f + TerrainWorldMapFace.DefaultMinimapSize + 32f + 26f + 14f;
	/// <summary>Bottom inset of the menu side anchors: the vitals strip plus the same breathing gap.</summary>
	public const float MenuColumnBottomInset = VitalsStripHeight + MenuColumnTopInset;
	/// <summary>The ScreenPanel runs AutoScreenScale, so 100vh is always this many design pixels.</summary>
	public const float DesignScreenHeight = 1080f;
	/// <summary>Vertical padding + border a side menu column adds around its section.</summary>
	public static float MenuColumnChromeHeight => MenuColumnPadding( InventoryMenuColumnWidth ) * 2f + UiTheme.Metrics.BorderWidthStrong * 2f;
	const float InventoryMenuColumnWidth = 400f;
	const float CraftingMenuColumnWidth = 470f;
	const string DefaultHarvestPromptText = "Harvest";
	const int ZGameMenu = 2500;
	/// <summary>
	/// The dim + vignette behind the menus. Above the world HUD (crosshair, nameplates, minimap 1600) and
	/// below the hotbar / augment binds (<see cref="HotbarHud.ZIndex"/>), which stay lit beside the
	/// vitals while a menu is open (Mark 2026-11-10: the hotbar was greyed out under the inventory).
	/// </summary>
	const int ZMenuBackdrop = 1900;

	PlayerVitals _vitals;
	PlayerFood _food;
	PlayerHandHarvest _handHarvest;
	PlayerFarming _farming;
	PlayerEquipment _equipment;
	PlayerGameMenuController _menuController;
	PlayerInventory _inventory;
	PlayerHotbar _hotbar;
	PlayerInventoryInteraction _inventoryInteraction;
	HotbarHud _hotbarHud;
	AugmentBindsHud _augmentBindsHud;
	AugmentWheelHud _augmentWheelHud;
	EmoteWheelHud _emoteWheelHud;
	TerrainMinimapHud _minimapHud;
	/// <summary>Refresh period for passive HUD readouts (minimap, cooldowns, food, status, boss / raid bars).</summary>
	const float PassiveHudTickSeconds = 0.1f;
	RealTimeSince _sincePassiveHudTick;
	PlayerCrafting _crafting;
	InventoryMenuInputOverlay _menuInputOverlay;
	MenuPageNavigator _pageNavigator;
	BuildMenuHud _buildMenuHud;
	HoeMenuHud _hoeMenuHud;
	CultivatorMenuHud _cultivatorMenuHud;
	WireCableMenuHud _wireCableMenuHud;
	BuildSnapReadoutHud _buildSnapReadout;
	BuildSupportReadoutHud _buildSupportReadout;
	BlueprintCostPopupHud _blueprintCostPopup;
	PlayerFishing _fishing;
	FishingMinigameHud _fishingHud;
	ScreenPanel _hudScreen;
	float _styledScreenScale;
	bool _deferScreenPanelCamera;
	bool _built;
	/// <summary>Built hidden: this HUD sits on another player's pawn (or one this machine does not play), so it does nothing.</summary>
	bool _builtForRemotePawn;

	Label _healthText;
	Panel _healthRoot;
	Panel _healthFill;
	Label _staminaText;
	Panel _staminaRoot;
	Panel _staminaFill;
	/// <summary>
	/// The blue strata bar under stamina (Mark 2026-12-23: "We should add a blue bar at the bottom beneath stamina, that's our
	/// strata charge ... This bar is only added when you add the strata battery thing"). PlayerAugments.Strata.cs.
	/// </summary>
	Panel _strataRoot;
	Panel _strataFill;
	Label _strataText;
	Panel _vitalsBarsHost;
	PlayerAugments _strataAugments;
	bool _strataShown;
	float _strataShownFill = -1f;
	string _strataShownText = string.Empty;

	StatusEffectsHud _statusEffectsHud;
	BossHealthBarHud _bossHealthBar;
	OverheadNameplateHud _nameplates;
	BaseRaidHud _baseRaidHud;
	VehicleHud _vehicleHud;
	Panel _foodSlotsRoot;
	readonly Panel[] _foodSlotPanels = new Panel[PlayerFood.MaxFoodSlots];
	readonly Label[] _foodSlotTimers = new Label[PlayerFood.MaxFoodSlots];
	readonly string[] _foodSlotAppliedIds = new string[PlayerFood.MaxFoodSlots];
	readonly string[] _foodSlotAppliedTimers = new string[PlayerFood.MaxFoodSlots];


	Panel _promptRoot;
	/// <summary>The hold bar under the E prompt (setting / opening a trap): hidden unless a hold is filling.</summary>
	Panel _promptHoldTrack;
	Panel _promptHoldFill;
	float _promptHoldShown = -1f;
	Panel _promptKeyCap;
	bool _promptKeyCapHidden;
	Label _promptKeyLabel;
	Label _promptLabel;
	bool _promptWasVisible;
	bool _promptGreyShown;
	/// <summary>White outline + wash on what the prompt is showing for (Mark 2026-12-28), off in build mode.</summary>
	readonly InteractFocusHighlight _focusHighlight = new();
	bool _focusHighlightBuildMode;

	Label _timeTrialCountdown;
	Label _timeTrialTimer;
	Label _timeTrialBanner;
	double _timeTrialBannerUntil;
	TimeTrialMenuPanel _timeTrialMenu;
	ArenaMenuPanel _arenaMenu;
	HubMenuPanel _hubMenu;
	Panel _timeTrialLbRoot;
	Label _timeTrialLbTitle;
	Label _timeTrialLbBody;
	double _timeTrialLbUntil;

	Panel _menuRoot;
	Panel _menuBackdrop;
	Panel _menuLeftRoot;
	Panel _menuRightRoot;
	Panel _menuSkillsCenterRoot;
	Panel _menuSkillsDetailRoot;
	Panel _menuMapRoot;
	/// <summary>The settings / pause page: a column on the right edge so the paused player stays in view (Mark 2026-12-16).</summary>
	Panel _menuSettingsRoot;
	Panel _vitalsHost;
	Panel _menuAugmentRoot;
	Panel _menuAugmentsPageRoot;
	Panel _leftMenuColumn;
	Panel _rightMenuColumn;
	readonly List<IPlayerMenuSection> _sections = new();
	CraftingMenuSection _craftingSection;
	QuestMenuSection _questsSection;
	SkillsMenuSection _skillsSection;
	MapMenuSection _mapSection;
	GameSettingsMenuSection _settingsSection;
	EquipmentPaperdollSection _equipmentSection;
	ContainerMenuSection _containerSection;
	AugmentStationMenuSection _augmentStationSection;
	AugmentsMenuSection _augmentsSection;
	PlayerAugments _augments;
	PickupNotificationHud _pickupNotifications;
	RecipeUnlockHud _recipeUnlocks;
	QuestTrackerHud _questTracker;
	DayBannerHud _dayBanner;
	DeathScreenHud _deathScreen;

	/// <summary>The death screen is up on this HUD (the playtest bot presses E to respawn, as its button says).</summary>
	public bool DeathScreenOpen => _deathScreen is not null && _deathScreen.IsOpen;
	DownedHud _downedHud;
	GrappleControlPromptPanel _grappleControlPrompt;
	PlayerMovement _movement;
	PlayerController _grapplePromptController;
	bool _grapplePromptCaptureActive;
	bool _grapplePromptSavedLook;
	/// <summary>The grapple controls prompt was up this frame (the hint card stands down for it).</summary>
	bool _grapplePromptOpen;
	GameHintsHud _hints;

	protected override void OnTreeFirstBuilt()
	{
		base.OnTreeFirstBuilt();
		TryBuildHud();
	}

	/// <summary>
	/// While crafting is open, any wheel over the HUD scrolls the recipe list.
	/// Prefer this over <see cref="Input.MouseWheel"/> — that signal is cleared when the cursor is visible.
	/// </summary>
	protected override void OnMouseWheel( Vector2 value )
	{
		if ( _menuController is not null && _menuController.IsMenuOpen
		     && string.Equals( _menuController.ActivePageId, MenuPageIds.Crafting, StringComparison.OrdinalIgnoreCase )
		     && _craftingSection is not null )
		{
			_craftingSection.ApplyRecipeListWheel( value );
			return;
		}

		if ( _menuController is not null && _menuController.IsMenuOpen
		     && string.Equals( _menuController.ActivePageId, MenuPageIds.Quests, StringComparison.OrdinalIgnoreCase )
		     && _questsSection is not null )
		{
			_questsSection.ApplyListWheel( value );
			return;
		}

		base.OnMouseWheel( value );
	}

	// hud_profile 1: per-frame cost of every HUD sub-tick, one line a second (perf work: "pawn HUD off" was +2 ms, 2026-10-20).
	internal static bool ProfileEnabled;
	static readonly System.Diagnostics.Stopwatch _profileClock = new();
	static readonly Dictionary<string, double> _profileMs = new();
	static int _profileFrames;
	static double _profileLastLog;

	// A struct scope: no delegate, no closure, nothing allocated per frame when profiling is off.
	readonly struct ProfileScope : IDisposable
	{
		readonly string _name;
		readonly double _start;

		public ProfileScope( string name )
		{
			_name = name;
			_start = ProfileEnabled ? _profileClock.Elapsed.TotalMilliseconds : 0;
		}

		public void Dispose()
		{
			if ( !ProfileEnabled )
				return;
			var ms = _profileClock.Elapsed.TotalMilliseconds - _start;
			_profileMs[_name] = _profileMs.TryGetValue( _name, out var sum ) ? sum + ms : ms;
		}
	}

	static ProfileScope Prof( string name ) => new( name );

	static void ProfileFrameDone()
	{
		if ( !ProfileEnabled )
			return;
		_profileFrames++;
		if ( !_profileClock.IsRunning )
			_profileClock.Start();
		if ( _profileClock.Elapsed.TotalSeconds - _profileLastLog < 1.0 )
			return;
		_profileLastLog = _profileClock.Elapsed.TotalSeconds;
		var frames = Math.Max( 1, _profileFrames );
		var total = 0.0;
		foreach ( var v in _profileMs.Values )
			total += v;
		var parts = _profileMs.OrderByDescending( p => p.Value ).Select( p => $"{p.Key} {p.Value / frames:0.000}" );
		Log.Info( $"[HudProfile] {total / frames:0.000} ms/frame over {frames} frames: {string.Join( ", ", parts )}" );
		_profileMs.Clear();
		_profileFrames = 0;
	}

	[ConCmd( "hud_profile" )]
	public static void ConCmdHudProfile( string on = "1" )
	{
		ProfileEnabled = on?.Trim() is "1" or "on" or "true";
		_profileMs.Clear();
		_profileFrames = 0;
		_profileClock.Restart();
		_profileLastLog = 0;
		Log.Info( $"[HudProfile] {(ProfileEnabled ? "on — one line a second" : "off")}" );
	}

	protected override void OnUpdate()
	{
		if ( !_profileClock.IsRunning )
			_profileClock.Start();
		using ( Prof( "base" ) ) base.OnUpdate();
		if ( !_built )
			TryBuildHud();
		// Every pawn carries this HUD, so the other players' copies tick on this machine too. Those are hidden and must not
		// touch anything shared: their grapple controls prompt pass wrote the local cursor (Mouse.Visibility) and swallowed
		// Attack1 for this machine whenever the other player held a grapple while this machine still owed its scheme choice
		// (Mark 2026-12-28 playtest with a joined buddy: "I also couldnt move my camera when i was on it").
		if ( _builtForRemotePawn )
			return;

		// View resized: hidden menus missed the engine's rescale pass (UiStyle.RestyleTree).
		var screenScale = Panel?.ScaleToScreen ?? 0f;
		if ( _built && screenScale > 0f && MathF.Abs( screenScale - _styledScreenScale ) > 0.0005f )
		{
			if ( _styledScreenScale > 0f )
				UiStyle.RestyleTree( Panel );
			_styledScreenScale = screenScale;
		}

		if ( _menuController is not null && _menuController.IsMenuOpen )
		{
			_menuInputOverlay?.PollMenuPointer();
			for ( var i = 0; i < _sections.Count; i++ )
				_sections[i].TickMenu( true );
		}

		using ( Prof( "pickups" ) ) _pickupNotifications?.Tick();
		using ( Prof( "recipeUnlocks" ) ) _recipeUnlocks?.Tick();
		using ( Prof( "augmentWheel" ) ) _augmentWheelHud?.Tick();
		using ( Prof( "emoteWheel" ) ) _emoteWheelHud?.Tick();
		using ( Prof( "buildMenu" ) ) _buildMenuHud?.Tick();
		using ( Prof( "hoeMenu" ) ) _hoeMenuHud?.Tick();
		using ( Prof( "cultivatorMenu" ) ) _cultivatorMenuHud?.Tick();
		using ( Prof( "wireMenu" ) ) _wireCableMenuHud?.Tick();
		using ( Prof( "snapReadout" ) ) _buildSnapReadout?.Tick();
		using ( Prof( "supportReadout" ) ) _buildSupportReadout?.Tick();
		using ( Prof( "blueprintCost" ) ) _blueprintCostPopup?.Tick();
		using ( Prof( "fishing" ) ) _fishingHud?.Tick( _fishing );
		using ( Prof( "minimapInput" ) ) _minimapHud?.TickInput();
		using ( Prof( "podBlackout" ) ) TickPodBlackout();
		TickActionNotice();
		TickStrataBar();
		_dayBanner?.Tick();
		_deathScreen?.Tick();
		_downedHud?.Tick();
		TickCharacterCreatorRequest();

		// Passive readouts (Mark: HUD was the biggest player-mode cost; "static unless the player does
		// something"): refreshed at PassiveHudTickSeconds instead of every frame. Anything the player
		// drives directly (menus, wheel, build / fishing readouts, prompts) stays per frame above.
		if ( _sincePassiveHudTick >= PassiveHudTickSeconds )
		{
			_sincePassiveHudTick = 0f;
			using ( Prof( "minimapVisuals" ) ) _minimapHud?.TickVisuals();
			using ( Prof( "augmentBinds" ) ) _augmentBindsHud?.Tick();
			using ( Prof( "foodSlots" ) ) RefreshFoodSlots();
			using ( Prof( "statusEffects" ) ) _statusEffectsHud?.Tick( _menuController is { IsMenuOpen: true } );
			if ( _vitals is not null && _vitals.GameObject.IsValid() )
			{
				using ( Prof( "bossBar" ) ) _bossHealthBar?.Tick( _vitals.GameObject.WorldPosition );
				using ( Prof( "raidHud" ) ) _baseRaidHud?.Tick( _vitals.GameObject );
				using ( Prof( "vehicleHud" ) ) _vehicleHud?.Tick( _vitals.GameObject );
			}

			using ( Prof( "questTracker" ) ) _questTracker?.Tick( IsFullscreenMenuOpen() || _bossHealthBar is { IsVisible: true } );
		}
		if ( _inventoryInteraction?.FocusedCampfire is not null
		     || _inventoryInteraction?.FocusedDoor is not null
		     || _inventoryInteraction?.FocusedBlueprint is not null
		     || _inventoryInteraction?.FocusedTrap is not null
		     || _inventoryInteraction?.FocusedAnimal is not null
	     || _inventoryInteraction?.FocusedLever is not null
		     || _inventoryInteraction?.FocusedBed is not null
		     || _inventoryInteraction?.FocusedVehicle is not null
		     || _inventoryInteraction?.FocusedPodScooter is not null
		     || _inventoryInteraction?.FocusedTimeTrialStand is not null
		     || _inventoryInteraction?.FocusedArenaMenuButton is not null
		     || _inventoryInteraction?.FocusedHubKiosk is not null
		     || _inventoryInteraction?.FocusedBeehiveBox is not null
		     || _inventoryInteraction?.FocusedFurnace is not null
		     || _inventoryInteraction?.FocusedCraftingStation is not null )
			using ( Prof( "interactionPrompt" ) ) OnInteractionPromptChanged();

		// Picking up the build hammer (or putting it away) fires no focus event: re-pick the highlight on the flip.
		var buildMode = IsFocusHighlightBuildMode();
		if ( buildMode != _focusHighlightBuildMode )
		{
			_focusHighlightBuildMode = buildMode;
			OnInteractionPromptChanged();
		}

		if ( _timeTrialMenu is not null && _inventoryInteraction is { IsTimeTrialMenuOpen: true } )
			_timeTrialMenu.TickOpen();

		if ( _arenaMenu is not null && _inventoryInteraction is { IsArenaMenuOpen: true } )
			_arenaMenu.TickOpen();

		if ( _hubMenu is not null && _inventoryInteraction is { IsHubMenuOpen: true } )
			_hubMenu.TickOpen();

		using ( Prof( "grapplePrompt" ) ) TickGrappleControlPrompt();
		using ( Prof( "hints" ) ) _hints?.Tick( IsHintScreenTaken() );
		ProfileFrameDone();

		if ( _timeTrialBanner is not null && _timeTrialBannerUntil > 0 && Time.NowDouble >= _timeTrialBannerUntil )
		{
			_timeTrialBannerUntil = 0;
			_timeTrialBanner.Style.Set( "display", "none" );
		}

		if ( _timeTrialLbRoot is not null && _timeTrialLbUntil > 0 && Time.NowDouble >= _timeTrialLbUntil )
		{
			_timeTrialLbUntil = 0;
			_timeTrialLbRoot.Style.Set( "display", "none" );
		}

		if ( !_deferScreenPanelCamera || _hudScreen is null || !_hudScreen.IsValid() )
			return;

		if ( TryBindScreenPanelCamera( _hudScreen ) )
		{
			_hudScreen.Enabled = true;
			_deferScreenPanelCamera = false;
		}
	}

	/// <summary>After every camera moved this frame: overhead nameplates follow their projected head points without lag.</summary>
	protected override void OnPreRender()
	{
		base.OnPreRender();
		using ( Prof( "nameplates" ) )
			_nameplates?.Tick( Scene, _vitals?.GameObject, _menuController is { IsMenuOpen: true } );
	}

	protected override void OnDestroy()
	{
		_focusHighlight.Clear();
		if ( _vitals is not null )
			_vitals.OnVitalsChanged -= RefreshVitals;
		if ( _food is not null )
			_food.FoodChanged -= RefreshFoodSlots;
		if ( _inventoryInteraction is not null )
		{
			_inventoryInteraction.ContainerChanged -= OnContainerChanged;
			_inventoryInteraction.FocusedContainerChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedAugmentStationChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedCampfireChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedDoorChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedBlueprintChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedTrapChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedAnimalChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedLeverChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedVehicleChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedTimeTrialStandChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.TimeTrialMenuOpenChanged -= OnTimeTrialMenuOpenChanged;
			_inventoryInteraction.FocusedArenaButtonChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.ArenaMenuOpenChanged -= OnArenaMenuOpenChanged;
			_inventoryInteraction.FocusedHubKioskChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.HubMenuOpenChanged -= OnHubMenuOpenChanged;
			_inventoryInteraction.AugmentStationChanged -= OnAugmentStationChanged;
			_inventoryInteraction.FocusedWorkbenchChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedCraftingStationChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedBeehiveBoxChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedFurnaceChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.WorkbenchChanged -= OnWorkbenchChanged;
		}
		if ( _handHarvest is not null )
			_handHarvest.FocusedNodeChanged -= OnInteractionPromptChanged;
		if ( _farming is not null )
			_farming.PromptChanged -= OnInteractionPromptChanged;
		ArenaSession.LocalArenaTextChanged -= OnTimeTrialBanner;
		WorldPlayerSpawn.WorldAnnouncement -= OnTimeTrialBanner;
		TimeTrialSession.LocalCountdownTextChanged -= OnTimeTrialCountdown;
		TimeTrialSession.LocalRaceElapsedChanged -= OnTimeTrialElapsed;
		TimeTrialSession.LocalFinishBannerChanged -= OnTimeTrialBanner;
		TimeTrialSession.LocalFinishResultsChanged -= OnTimeTrialFinishResults;
		if ( _equipment is not null )
			_equipment.EquipmentChanged -= OnEquipmentToolChanged;
		if ( _inventory is not null )
		{
			_inventory.InventoryChanged -= OnInventoryChanged;
			_inventory.ResourcePickedUp -= OnResourcePickedUp;
		}

		_hotbarHud?.Dispose();
		_recipeUnlocks?.Dispose();
		_recipeUnlocks = null;
		_augmentBindsHud?.Dispose();
		_augmentWheelHud?.Dispose();
		_emoteWheelHud?.Dispose();
		_statusEffectsHud?.Dispose();
		_statusEffectsHud = null;
		_bossHealthBar?.Dispose();
		_deathScreen?.Dispose();
		_deathScreen = null;
		_downedHud?.Dispose();
		_downedHud = null;
		_bossHealthBar = null;
		_questTracker?.Dispose();
		_questTracker = null;
		_nameplates?.Dispose();
		_nameplates = null;
		_baseRaidHud?.Dispose();
		_baseRaidHud = null;
		_vehicleHud?.Dispose();
		_vehicleHud = null;
		_buildMenuHud = null;
		_hoeMenuHud = null;
		_cultivatorMenuHud = null;
		_wireCableMenuHud = null;
		_buildSnapReadout = null;
		RestoreGrapplePromptCapture();
		_hints?.Dispose();
		_hints = null;
		if ( _menuController is not null )
		{
			_menuController.MenuOpenChanged -= OnMenuOpenChanged;
			_menuController.MenuLayoutChanged -= OnMenuLayoutChanged;
		}
		base.OnDestroy();
	}

	PlayerCharacter _character;

	/// <summary>The pawn asked for Settings -> Character (first join with the creator on, or <c>character_edit</c>).</summary>
	void TickCharacterCreatorRequest()
	{
		if ( _menuController is null || _settingsSection is null )
			return;
		_character ??= FindOnAncestors<PlayerCharacter>();
		if ( _character is null || !_character.CreatorRequested )
			return;

		_character.CreatorRequested = false;
		_settingsSection.OpenSubPageWhenShown( "character" );
		// SetActivePage on the page already open closes the menu (the tab hotkey toggle).
		if ( !_menuController.IsMenuOpen || !_menuController.IsActivePage( MenuPageIds.Settings ) )
			_menuController.SetActivePage( MenuPageIds.Settings );
	}

	void TryBuildHud()
	{
		if ( _built )
			return;

		_vitals = FindOnAncestors<PlayerVitals>();
		if ( _vitals is null || !_vitals.IsLocalInputOwnedPawn() )
		{
			if ( _vitals is null )
				Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerVitals — HUD hidden." );
			Panel.Style.Set( "display", "none" );
			_built = true;
			_builtForRemotePawn = true;
			return;
		}

		var screen = Components.Get<ScreenPanel>();
		_hudScreen = screen;
		if ( screen is not null )
			screen.Enabled = false;

		Panel.Style.Set( "position", "absolute" );
		Panel.Style.Set( "left", "0" );
		Panel.Style.Set( "top", "0" );
		Panel.Style.Set( "width", "100%" );
		Panel.Style.Set( "height", "100%" );
		Panel.Style.Set( "pointer-events", "none" );

		_inventory = FindOnAncestors<PlayerInventory>();
		_hotbar = FindOnAncestors<PlayerHotbar>();
		_equipment = FindOnAncestors<PlayerEquipment>();
		_augments = FindOnAncestors<PlayerAugments>();

		_inventoryInteraction = FindOnAncestors<PlayerInventoryInteraction>();
		_inventoryInteraction?.SetDragLayerRoot( Panel );
		if ( _equipment is not null && _inventory is not null )
			_inventoryInteraction?.RegisterGrid( new PlayerEquipmentPaperdollGridHost( _equipment, _inventory ) );

		BuildVitals( Panel );
		BuildBossHealthBar( Panel );
		BuildBaseRaidHud( Panel );
		BuildHarvestPrompt( Panel );
		BuildTimeTrialHud( Panel );
		BuildPickupNotifications( Panel );
		_recipeUnlocks = new RecipeUnlockHud();
		_recipeUnlocks.Build( Panel );
		_questTracker = new QuestTrackerHud();
		_questTracker.Build( Panel );
		_dayBanner = new DayBannerHud();
		_dayBanner.Build( Panel );
		_deathScreen = new DeathScreenHud( _vitals );
		_deathScreen.Build( Panel );
		_downedHud = new DownedHud( _vitals );
		_downedHud.Build( Panel );
		BuildMinimap( Panel );
		BuildGameMenu( Panel );
		BuildPodBlackout( Panel );
		BuildActionNotice( Panel );
		BuildHotbar( Panel );
		BuildBuildMenu( Panel );
		BuildGrappleControlPrompt( Panel );
		BuildGameHints( Panel );
		BuildFishingMinigame( Panel );

		if ( screen is not null )
		{
			if ( TryBindScreenPanelCamera( screen ) )
			{
				screen.Enabled = true;
				_deferScreenPanelCamera = false;
			}
			else
			{
				_deferScreenPanelCamera = true;
				Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: ScreenPanel.TargetCamera not bound yet — will retry." );
			}
		}

		_vitals.OnVitalsChanged += RefreshVitals;
		RefreshVitals();

		_built = true;
	}

	void BuildVitals( Panel root )
	{
		var vitalsHost = new Panel { Parent = root };
		_vitalsHost = vitalsHost;
		vitalsHost.Style.Set( "position", "absolute" );
		vitalsHost.Style.Set( "left", $"{VitalsMargin}px" );
		vitalsHost.Style.Set( "bottom", $"{VitalsMargin}px" );
		vitalsHost.Style.Set( "flex-direction", "column" );
		vitalsHost.Style.Set( "align-items", "flex-start" );
		vitalsHost.Style.Set( "pointer-events", "none" );
		vitalsHost.Style.Set( "z-index", ( ZGameMenu + 100 ).ToString() );

		// Buff / debuff squares: top-left corner of the screen, under the menu (they stand down while it is open).
		_statusEffectsHud = new StatusEffectsHud( _vitals );
		_statusEffectsHud.Build( root, ZGameMenu - 100 );

		var hostHeight = BarHeight * 2f + BarGap + FoodRowTopGap + FoodSlotSize;
		var barsHost = new Panel { Parent = vitalsHost };
		_vitalsBarsHost = barsHost;
		barsHost.Style.Width = Length.Pixels( BarWidth );
		barsHost.Style.Height = Length.Pixels( hostHeight );
		barsHost.Style.Set( "position", "relative" );

		_healthRoot = new Panel { Parent = barsHost };
		_healthRoot.Style.Set( "position", "absolute" );
		_healthRoot.Style.Set( "left", "0" );
		_healthRoot.Style.Set( "top", "0" );
		_healthRoot.Style.Width = Length.Pixels( BarWidth );
		_healthRoot.Style.Height = Length.Pixels( BarHeight );

		_healthFill = new Panel { Parent = _healthRoot };
		_healthFill.Style.Set( "position", "absolute" );
		_healthFill.Style.Set( "top", "0" );
		_healthFill.Style.Set( "left", "0" );
		_healthFill.Style.Set( "height", "100%" );
		_healthFill.Style.Set( "z-index", "0" );
		UiStyle.Bar( _healthRoot, _healthFill, UiTheme.Colors.HealthColor, UiTheme.Colors.HealthDepletedColor );
		UiStyle.AddBarGloss( _healthFill );

		_healthText = new Label { Parent = _healthRoot };
		_healthText.Style.Set( "position", "absolute" );
		_healthText.Style.Set( "width", "100%" );
		_healthText.Style.Set( "height", "100%" );
		_healthText.Style.Set( "align-items", "center" );
		_healthText.Style.Set( "justify-content", "center" );
		_healthText.Style.Set( "z-index", "1" );
		UiStyle.BarLabel( _healthText, 14f );

		_staminaRoot = new Panel { Parent = barsHost };
		_staminaRoot.Style.Set( "position", "absolute" );
		_staminaRoot.Style.Set( "left", "0" );
		_staminaRoot.Style.Set( "top", $"{BarHeight + BarGap}px" );
		_staminaRoot.Style.Width = Length.Pixels( BarWidth );
		_staminaRoot.Style.Height = Length.Pixels( BarHeight );

		_staminaFill = new Panel { Parent = _staminaRoot };
		_staminaFill.Style.Set( "position", "absolute" );
		_staminaFill.Style.Set( "top", "0" );
		_staminaFill.Style.Set( "left", "0" );
		_staminaFill.Style.Set( "height", "100%" );
		_staminaFill.Style.Set( "z-index", "0" );
		UiStyle.Bar( _staminaRoot, _staminaFill, UiTheme.Colors.StaminaColor, UiTheme.Colors.StaminaDepletedColor );
		UiStyle.AddBarGloss( _staminaFill );

		_staminaText = new Label { Parent = _staminaRoot };
		_staminaText.Style.Set( "position", "absolute" );
		_staminaText.Style.Set( "width", "100%" );
		_staminaText.Style.Set( "height", "100%" );
		_staminaText.Style.Set( "align-items", "center" );
		_staminaText.Style.Set( "justify-content", "center" );
		_staminaText.Style.Set( "z-index", "1" );
		UiStyle.BarLabel( _staminaText, 14f );

		// Strata: the stamina bar's twin one row down, hidden until a Strata Battery is installed (TickStrataBar).
		_strataRoot = new Panel { Parent = barsHost };
		_strataRoot.Style.Set( "position", "absolute" );
		_strataRoot.Style.Set( "left", "0" );
		_strataRoot.Style.Set( "top", $"{(BarHeight + BarGap) * 2f}px" );
		_strataRoot.Style.Width = Length.Pixels( BarWidth );
		_strataRoot.Style.Height = Length.Pixels( BarHeight );
		_strataRoot.Style.Set( "display", "none" );

		_strataFill = new Panel { Parent = _strataRoot };
		_strataFill.Style.Set( "position", "absolute" );
		_strataFill.Style.Set( "top", "0" );
		_strataFill.Style.Set( "left", "0" );
		_strataFill.Style.Set( "height", "100%" );
		_strataFill.Style.Set( "z-index", "0" );
		UiStyle.Bar( _strataRoot, _strataFill, UiTheme.Colors.StrataColor, UiTheme.Colors.StrataDepletedColor );
		UiStyle.AddBarGloss( _strataFill );

		_strataText = new Label { Parent = _strataRoot };
		_strataText.Style.Set( "position", "absolute" );
		_strataText.Style.Set( "width", "100%" );
		_strataText.Style.Set( "height", "100%" );
		_strataText.Style.Set( "align-items", "center" );
		_strataText.Style.Set( "justify-content", "center" );
		_strataText.Style.Set( "z-index", "1" );
		UiStyle.BarLabel( _strataText, 14f );

		_food = FindOnAncestors<PlayerFood>();
		_foodSlotsRoot = new Panel { Parent = barsHost };
		_foodSlotsRoot.Style.Set( "position", "absolute" );
		_foodSlotsRoot.Style.Set( "left", "0" );
		_foodSlotsRoot.Style.Set( "top", $"{BarHeight * 2f + BarGap + FoodRowTopGap}px" );
		_foodSlotsRoot.Style.Set( "flex-direction", "row" );
		_foodSlotsRoot.Style.Set( "gap", $"{FoodSlotGap}px" );
		_foodSlotsRoot.Style.Set( "pointer-events", "none" );

		for ( var i = 0; i < PlayerFood.MaxFoodSlots; i++ )
		{
			var slot = new Panel { Parent = _foodSlotsRoot };
			slot.Style.Width = Length.Pixels( FoodSlotSize );
			slot.Style.Height = Length.Pixels( FoodSlotSize );
			UiStyle.Slot( slot );

			var timer = new Label { Parent = slot, Text = "" };
			timer.Style.Set( "position", "absolute" );
			timer.Style.Set( "left", "0" );
			timer.Style.Set( "right", "0" );
			timer.Style.Set( "bottom", "1px" );
			timer.Style.Set( "align-items", "center" );
			timer.Style.Set( "justify-content", "center" );
			timer.Style.Set( "z-index", "2" );
			UiStyle.Text( timer, UiText.Hud, UiTheme.Metrics.FontMicro );

			_foodSlotPanels[i] = slot;
			_foodSlotTimers[i] = timer;
			_foodSlotAppliedIds[i] = string.Empty;
			_foodSlotAppliedTimers[i] = string.Empty;
		}

		if ( _food is not null )
			_food.FoodChanged += RefreshFoodSlots;

		RefreshFoodSlots();
		_strataShown = true;
		ApplyStrataRowShown( false );
	}

	/// <summary>Shows or hides the strata row; the food row sits under the last bar showing.</summary>
	void ApplyStrataRowShown( bool shown )
	{
		if ( _strataShown == shown || _strataRoot is null || !_strataRoot.IsValid() )
			return;

		_strataShown = shown;
		_strataRoot.Style.Set( "display", shown ? "flex" : "none" );
		var bars = shown ? 3f : 2f;
		var barsHeight = BarHeight * bars + BarGap * (bars - 1f);
		if ( _foodSlotsRoot is not null && _foodSlotsRoot.IsValid() )
			_foodSlotsRoot.Style.Set( "top", $"{barsHeight + FoodRowTopGap}px" );
		if ( _vitalsBarsHost is not null && _vitalsBarsHost.IsValid() )
			_vitalsBarsHost.Style.Height = Length.Pixels( barsHeight + FoodRowTopGap + FoodSlotSize );
	}

	/// <summary>Every frame: the strata bar follows the battery and its charge (only what changed is written).</summary>
	void TickStrataBar()
	{
		if ( _strataRoot is null || !_strataRoot.IsValid() )
			return;

		if ( _strataAugments is null || !_strataAugments.IsValid() )
			_strataAugments = FindOnAncestors<PlayerAugments>();

		var augments = _strataAugments;
		var shown = augments is not null && augments.IsValid() && augments.HasStrataBattery;
		ApplyStrataRowShown( shown );
		if ( !shown )
			return;

		var fill = MathF.Round( BarWidth * augments.StrataCharge01 * 2f ) / 2f;
		if ( MathF.Abs( fill - _strataShownFill ) > 0.01f )
		{
			_strataShownFill = fill;
			_strataFill.Style.Width = Length.Pixels( fill );
		}

		var text = $"{augments.StrataCharge:0}/{augments.StrataMax:0}";
		if ( text != _strataShownText )
		{
			_strataShownText = text;
			_strataText.Text = text;
		}
	}

	void RefreshFoodSlots()
	{
		if ( _foodSlotsRoot is null )
			return;

		_food ??= FindOnAncestors<PlayerFood>();
		FoodCatalog.EnsureLoaded();

		for ( var i = 0; i < PlayerFood.MaxFoodSlots; i++ )
		{
			var panel = _foodSlotPanels[i];
			var timer = _foodSlotTimers[i];
			if ( panel is null || timer is null )
				continue;

			var id = _food?.GetSlotResourceId( i ) ?? string.Empty;
			var remaining = _food?.GetSlotRemainingSeconds( i ) ?? -1f;
			var active = !string.IsNullOrWhiteSpace( id ) && remaining > 0f;

			if ( !string.Equals( _foodSlotAppliedIds[i], active ? id : string.Empty, StringComparison.OrdinalIgnoreCase ) )
			{
				_foodSlotAppliedIds[i] = active ? id : string.Empty;
				_foodSlotAppliedTimers[i] = string.Empty;
				if ( active && FoodCatalog.TryGet( id, out var food ) )
				{
					panel.Style.BackgroundColor = FoodCatalog.ResolveFallbackColor( food );
					ApplyFoodSlotIcon( panel, id );
					panel.Style.Set( "opacity", "1" );
				}
				else
				{
					panel.Style.BackgroundColor = UiTheme.Colors.SlotColor;
					panel.Style.SetBackgroundImage( (Texture)null );
					panel.Style.Set( "background-image", "none" );
					panel.Style.Set( "opacity", "0.55" );
				}
			}

			if ( !active )
			{
				if ( !string.IsNullOrEmpty( _foodSlotAppliedTimers[i] ) )
				{
					_foodSlotAppliedTimers[i] = string.Empty;
					timer.Text = "";
				}

				continue;
			}

			var label = FormatFoodRemainingMinutes( remaining );
			if ( string.Equals( _foodSlotAppliedTimers[i], label, StringComparison.Ordinal ) )
				continue;

			_foodSlotAppliedTimers[i] = label;
			timer.Text = label;
		}
	}

	static void ApplyFoodSlotIcon( Panel panel, string resourceId )
	{
		if ( panel is null )
			return;

		var path = ResourceDefinitionCatalog.GetIconPath( resourceId );
		if ( string.IsNullOrWhiteSpace( path ) )
			path = $"ui/items/{ResourceCatalog.BaseId( resourceId )}.png";

		if ( !MenuUiTextures.ApplyBackground( panel, path ) )
			panel.Style.Set( "background-image", "none" );
	}

	/// <summary>Whole minutes only (e.g. 9m). No live second countdown.</summary>
	static string FormatFoodRemainingMinutes( float seconds )
	{
		if ( seconds <= 0f )
			return "0m";

		var minutes = Math.Max( 1, (int)Math.Ceiling( seconds / 60.0 ) );
		return $"{minutes}m";
	}

	/// <summary>Screen-top boss name + bar (<see cref="BossHealthBarHud"/>); hidden until a boss engages this viewer.</summary>
	void BuildBossHealthBar( Panel root )
	{
		_bossHealthBar = new BossHealthBarHud();
		_bossHealthBar.Build( root );
		// Overhead entity / player nameplates share the root (screen space, under every other HUD element built later).
		_nameplates = new OverheadNameplateHud();
		_nameplates.Build( root );
	}

	/// <summary>Base raid banner + status line (<see cref="BaseRaidHud"/>); hidden until a raid starts.</summary>
	void BuildBaseRaidHud( Panel root )
	{
		_baseRaidHud = new BaseRaidHud();
		_baseRaidHud.Build( root );
		_vehicleHud = new VehicleHud();
		_vehicleHud.Build( root );
	}

	void BuildHarvestPrompt( Panel root )
	{
		_handHarvest = FindOnAncestors<PlayerHandHarvest>();
		_farming = FindOnAncestors<PlayerFarming>();
		_equipment ??= FindOnAncestors<PlayerEquipment>();

		if ( _handHarvest is null )
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerHandHarvest — harvest prompt text only; E prompt still built for containers / campfire / time trial." );

		var promptHost = new Panel { Parent = root };
		promptHost.Style.Set( "position", "absolute" );
		promptHost.Style.Set( "left", "50%" );
		promptHost.Style.Set( "top", "58%" );
		promptHost.Style.Set( "transform", "translate(-50%, -50%)" );
		promptHost.Style.Set( "pointer-events", "none" );

		_promptRoot = new Panel { Parent = promptHost };
		_promptRoot.Style.Set( "flex-direction", "row" );
		_promptRoot.Style.Set( "align-items", "center" );
		_promptRoot.Style.Set( "justify-content", "center" );
		_promptRoot.Style.Set( "gap", "10px" );
		_promptRoot.Style.PaddingLeft = Length.Pixels( 14f );
		_promptRoot.Style.PaddingRight = Length.Pixels( 14f );
		_promptRoot.Style.PaddingTop = Length.Pixels( 8f );
		_promptRoot.Style.PaddingBottom = Length.Pixels( 8f );
		UiStyle.Surface( _promptRoot, UiSurface.Pill );
		_promptRoot.Style.Set( "display", "none" );

		var keyCap = new Panel { Parent = _promptRoot };
		_promptKeyCap = keyCap;
		_promptKeyLabel = new Label { Parent = keyCap, Text = "E" };
		UiStyle.KeyCap( keyCap, _promptKeyLabel );

		_promptLabel = new Label { Parent = _promptRoot, Text = DefaultHarvestPromptText };
		UiStyle.Text( _promptLabel, UiText.Hud, 18f );

		// Hold bar: a thin strip along the pill's bottom edge, absolutely placed so the pill never reflows.
		_promptRoot.Style.Set( "position", "relative" );
		_promptHoldTrack = new Panel { Parent = _promptRoot };
		_promptHoldTrack.Style.Set( "position", "absolute" );
		_promptHoldTrack.Style.Set( "left", "14px" );
		_promptHoldTrack.Style.Set( "right", "14px" );
		_promptHoldTrack.Style.Set( "bottom", "3px" );
		_promptHoldTrack.Style.Height = Length.Pixels( 5f );
		_promptHoldTrack.Style.Set( "overflow", "hidden" );
		UiStyle.Surface( _promptHoldTrack, UiSurface.Sunken, UiTheme.Metrics.RadiusSmall );
		_promptHoldTrack.Style.Set( "display", "none" );
		_promptHoldFill = new Panel { Parent = _promptHoldTrack };
		_promptHoldFill.Style.Set( "position", "absolute" );
		_promptHoldFill.Style.Set( "left", "0" );
		_promptHoldFill.Style.Set( "top", "0" );
		_promptHoldFill.Style.Set( "bottom", "0" );
		_promptHoldFill.Style.Width = Length.Percent( 0f );
		_promptHoldFill.Style.BackgroundColor = UiTheme.Colors.AccentBrightColor;

		_handHarvest?.FocusedNodeChanged += OnInteractionPromptChanged;
		_farming?.PromptChanged += OnInteractionPromptChanged;
		if ( _inventoryInteraction is not null )
		{
			_inventoryInteraction.FocusedContainerChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedAugmentStationChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedCampfireChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedDoorChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedBlueprintChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedTrapChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedAnimalChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedLeverChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedBedChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedVehicleChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedTimeTrialStandChanged += OnInteractionPromptChanged;
			_inventoryInteraction.TimeTrialMenuOpenChanged += OnTimeTrialMenuOpenChanged;
			_inventoryInteraction.FocusedArenaButtonChanged += OnInteractionPromptChanged;
		}
		if ( _equipment is not null )
			_equipment.EquipmentChanged += OnEquipmentToolChanged;
		OnInteractionPromptChanged();
	}

	void BuildTimeTrialHud( Panel root )
	{
		var host = new Panel { Parent = root };
		host.Style.Set( "position", "absolute" );
		host.Style.Set( "left", "50%" );
		host.Style.Set( "top", "18%" );
		host.Style.Set( "transform", "translateX(-50%)" );
		host.Style.Set( "flex-direction", "column" );
		host.Style.Set( "align-items", "center" );
		host.Style.Set( "gap", "8px" );
		host.Style.Set( "pointer-events", "none" );

		_timeTrialCountdown = new Label { Parent = host, Text = "" };
		UiStyle.Text( _timeTrialCountdown, UiText.Title, 72f );
		_timeTrialCountdown.Style.Set( "display", "none" );

		_timeTrialTimer = new Label { Parent = host, Text = "" };
		UiStyle.Text( _timeTrialTimer, UiText.Hud, 28f );
		_timeTrialTimer.Style.FontColor = UiTheme.Colors.AccentBrightColor;
		_timeTrialTimer.Style.Set( "display", "none" );

		_timeTrialBanner = new Label { Parent = host, Text = "" };
		UiStyle.Text( _timeTrialBanner, UiText.Title, 26f );
		_timeTrialBanner.Style.Set( "display", "none" );

		_timeTrialLbRoot = new Panel { Parent = root };
		_timeTrialLbRoot.Style.Set( "position", "absolute" );
		_timeTrialLbRoot.Style.Set( "left", "50%" );
		_timeTrialLbRoot.Style.Set( "top", "58%" );
		_timeTrialLbRoot.Style.Set( "transform", "translate(-50%, 0)" );
		_timeTrialLbRoot.Style.Set( "flex-direction", "column" );
		_timeTrialLbRoot.Style.Set( "gap", "6px" );
		_timeTrialLbRoot.Style.Width = Length.Pixels( 340f );
		_timeTrialLbRoot.Style.PaddingLeft = Length.Pixels( 14f );
		_timeTrialLbRoot.Style.PaddingRight = Length.Pixels( 14f );
		_timeTrialLbRoot.Style.PaddingTop = Length.Pixels( 10f );
		_timeTrialLbRoot.Style.PaddingBottom = Length.Pixels( 10f );
		UiStyle.Surface( _timeTrialLbRoot, UiSurface.Frame );
		_timeTrialLbRoot.Style.Set( "pointer-events", "none" );
		_timeTrialLbRoot.Style.Set( "display", "none" );

		_timeTrialLbTitle = new Label { Parent = _timeTrialLbRoot, Text = "Top 10" };
		UiStyle.Text( _timeTrialLbTitle, UiText.Header, 16f );

		_timeTrialLbBody = new Label { Parent = _timeTrialLbRoot, Text = "" };
		UiStyle.Text( _timeTrialLbBody, UiText.Secondary );
		_timeTrialLbBody.Style.Set( "font-family", UiTheme.Fonts.Mono );
		_timeTrialLbBody.Style.Set( "white-space", "pre" );

		if ( _inventoryInteraction is not null )
		{
			_timeTrialMenu = new TimeTrialMenuPanel( _inventoryInteraction ) { Parent = root };
			_inventoryInteraction.TimeTrialMenuOpenChanged += OnTimeTrialMenuOpenChanged;
			_arenaMenu = new ArenaMenuPanel( _inventoryInteraction ) { Parent = root };
			_inventoryInteraction.ArenaMenuOpenChanged += OnArenaMenuOpenChanged;
			_hubMenu = new HubMenuPanel( _inventoryInteraction ) { Parent = root };
			_inventoryInteraction.HubMenuOpenChanged -= OnHubMenuOpenChanged;
			_inventoryInteraction.HubMenuOpenChanged += OnHubMenuOpenChanged;
			_inventoryInteraction.FocusedHubKioskChanged -= OnInteractionPromptChanged;
			_inventoryInteraction.FocusedHubKioskChanged += OnInteractionPromptChanged;
		}

		ArenaSession.LocalArenaTextChanged += OnTimeTrialBanner;
		// The host's lines to everyone in the world ("<name> left this world and came back.", WorldPlayerSpawn.CharacterLock.cs) use the same banner
		WorldPlayerSpawn.WorldAnnouncement += OnTimeTrialBanner;
		TimeTrialSession.LocalCountdownTextChanged += OnTimeTrialCountdown;
		TimeTrialSession.LocalRaceElapsedChanged += OnTimeTrialElapsed;
		TimeTrialSession.LocalFinishBannerChanged += OnTimeTrialBanner;
		TimeTrialSession.LocalFinishResultsChanged += OnTimeTrialFinishResults;
	}

	void BuildGrappleControlPrompt( Panel root )
	{
		_movement = FindOnAncestors<PlayerMovement>();
		_grapplePromptController = FindOnAncestors<PlayerController>();
		_grappleControlPrompt = new GrappleControlPromptPanel { Parent = root };
	}

	/// <summary>First-time hint cards: tool controls on first equip, getting-started tips after the pod (<see cref="GameHintsHud"/>).</summary>
	void BuildGameHints( Panel root )
	{
		_movement ??= FindOnAncestors<PlayerMovement>();
		_equipment ??= FindOnAncestors<PlayerEquipment>();
		_hints = new GameHintsHud();
		_hints.Build( root, _movement, _equipment, FindOnAncestors<PlayerCombat>() );
	}

	/// <summary>A menu, an event menu or the grapple controls prompt owns the screen: the hint card hides and its clock stops.</summary>
	bool IsHintScreenTaken() =>
		_menuController is { IsMenuOpen: true }
		|| _grapplePromptOpen
		|| _inventoryInteraction is { IsTimeTrialMenuOpen: true }
		|| _inventoryInteraction is { IsArenaMenuOpen: true } or { IsHubMenuOpen: true };

	void TickGrappleControlPrompt()
	{
		using ( Prof( "gp.find" ) )
		{
			_movement ??= FindOnAncestors<PlayerMovement>();
			_equipment ??= FindOnAncestors<PlayerEquipment>();
		}

		var menuOpen = _menuController is { IsMenuOpen: true };
		var trialOpen = _inventoryInteraction is { IsTimeTrialMenuOpen: true };
		var arenaOpen = _inventoryInteraction is { IsArenaMenuOpen: true } or { IsHubMenuOpen: true };
		var equipped = false;
		using ( Prof( "gp.equipped" ) ) equipped = _movement is not null && _movement.HasGrappleEquipped();
		var needs = false;
		using ( Prof( "gp.needs" ) ) needs = GrappleControlSchemeStore.NeedsChoice;
		var want = equipped && needs && !menuOpen && !trialOpen && !arenaOpen;

		using ( Prof( "gp.setOpen" ) ) _grappleControlPrompt?.SetOpen( want );
		_grapplePromptOpen = want;

		if ( want )
			using ( Prof( "gp.apply" ) ) ApplyGrapplePromptCapture();
		else
			using ( Prof( "gp.restore" ) ) RestoreGrapplePromptCapture();
	}

	void ApplyGrapplePromptCapture()
	{
		_grapplePromptController ??= FindOnAncestors<PlayerController>();
		if ( !_grapplePromptCaptureActive )
		{
			if ( _grapplePromptController is not null && _grapplePromptController.IsValid() )
			{
				_grapplePromptSavedLook = _grapplePromptController.UseLookControls;
				_grapplePromptController.UseLookControls = false;
			}

			_grapplePromptCaptureActive = true;
		}
		else if ( _grapplePromptController is not null && _grapplePromptController.IsValid() )
		{
			_grapplePromptController.UseLookControls = false;
		}

		if ( Mouse.Visibility != MouseVisibility.Auto )
			Mouse.Visibility = MouseVisibility.Auto;

		InventoryScreenPointer.ClampMouseToView( GameObject );

		if ( GameInput.Pressed( "Attack1" ) || GameInput.Down( "Attack1" ) )
			GameInput.Suppress( "Attack1" );
	}

	void RestoreGrapplePromptCapture()
	{
		if ( !_grapplePromptCaptureActive )
			return;

		_grapplePromptCaptureActive = false;

		if ( _menuController is { IsMenuOpen: true } )
			return;

		if ( _inventoryInteraction is { IsTimeTrialMenuOpen: true } )
			return;

		// Arena / hub menus own the cursor the same way the time trial menu does.
		if ( _inventoryInteraction is { IsArenaMenuOpen: true } or { IsHubMenuOpen: true } )
			return;

		if ( _grapplePromptController is not null && _grapplePromptController.IsValid() )
			_grapplePromptController.UseLookControls = _grapplePromptSavedLook;

		Mouse.Visibility = MouseVisibility.Hidden;
	}

	void OnTimeTrialMenuOpenChanged()
	{
		_timeTrialMenu?.SetOpen( _inventoryInteraction is { IsTimeTrialMenuOpen: true } );
		OnInteractionPromptChanged();
	}

	void OnHubMenuOpenChanged()
	{
		_hubMenu?.SetOpen( _inventoryInteraction is { IsHubMenuOpen: true } );
		OnInteractionPromptChanged();
	}

	void OnArenaMenuOpenChanged()
	{
		_arenaMenu?.SetOpen( _inventoryInteraction is { IsArenaMenuOpen: true } );
		OnInteractionPromptChanged();
	}

	void OnTimeTrialFinishResults( TimeTrialFinishResults results )
	{
		if ( _timeTrialLbRoot is null || results is null )
			return;

		var title = string.IsNullOrWhiteSpace( results.VariationDisplayName )
			? "Top 10"
			: $"Top 10 — {results.VariationDisplayName}";
		if ( results.YourRank > 0 && results.YourTimeSeconds > 0f )
			title += $"  (You #{results.YourRank} · {TimeTrialSession.FormatTime( results.YourTimeSeconds )})";

		_timeTrialLbTitle.Text = title;

		if ( results.Entries is null || results.Entries.Count == 0 )
		{
			_timeTrialLbBody.Text = "No times yet";
		}
		else
		{
			var lines = new System.Text.StringBuilder();
			for ( var i = 0; i < results.Entries.Count; i++ )
			{
				var e = results.Entries[i];
				if ( i > 0 )
					lines.Append( '\n' );
				lines.Append( $"{i + 1,2}.  {e.DisplayName,-18}  {TimeTrialSession.FormatTime( e.TimeSeconds )}" );
			}

			_timeTrialLbBody.Text = lines.ToString();
		}

		_timeTrialLbRoot.Style.Set( "display", "flex" );
		_timeTrialLbUntil = Time.NowDouble + 10.0;
	}

	void OnTimeTrialCountdown( string text )
	{
		if ( _timeTrialCountdown is null )
			return;

		var show = !string.IsNullOrWhiteSpace( text );
		_timeTrialCountdown.Text = text ?? "";
		_timeTrialCountdown.Style.Set( "display", show ? "flex" : "none" );
	}

	void OnTimeTrialElapsed( float seconds )
	{
		if ( _timeTrialTimer is null )
			return;

		if ( seconds < 0f )
		{
			_timeTrialTimer.Style.Set( "display", "none" );
			return;
		}

		_timeTrialTimer.Text = seconds >= 60f
			? $"{(int)(seconds / 60f)}:{seconds % 60f:00.00}"
			: $"{seconds:0.00}s";
		_timeTrialTimer.Style.Set( "display", "flex" );
	}

	void OnTimeTrialBanner( string text )
	{
		if ( _timeTrialBanner is null )
			return;

		_timeTrialBanner.Text = text ?? "";
		_timeTrialBanner.Style.Set( "display", string.IsNullOrWhiteSpace( text ) ? "none" : "flex" );
		_timeTrialBannerUntil = Time.NowDouble + 5.0;
	}

	void OnEquipmentToolChanged() => _equipmentSection?.Refresh();

	void BuildPickupNotifications( Panel root )
	{
		if ( _inventory is null )
		{
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerInventory — pickup toasts skipped." );
			return;
		}

		_pickupNotifications = new PickupNotificationHud();
		_pickupNotifications.Build( root );
		_inventory.ResourcePickedUp += OnResourcePickedUp;
	}

	void OnResourcePickedUp( ResourcePickupNotice notice ) => _pickupNotifications?.Enqueue( notice );

	void BuildMinimap( Panel root )
	{
		_minimapHud = new TerrainMinimapHud();
		_minimapHud.Build( root );
		UpdateMinimapVisibility();
	}

	void BuildHotbar( Panel root )
	{
		_hotbar ??= FindOnAncestors<PlayerHotbar>();
		_inventoryInteraction ??= FindOnAncestors<PlayerInventoryInteraction>();

		if ( _hotbar is null )
		{
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerHotbar — hotbar HUD skipped." );
			return;
		}

		if ( _inventoryInteraction is null )
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerInventoryInteraction — hotbar drag disabled." );

		_hotbarHud = new HotbarHud();
		_hotbarHud.Build( root, _hotbar, _inventoryInteraction );

		_augmentBindsHud = new AugmentBindsHud();
		_augmentBindsHud.Build( root, _augments );
		_augmentWheelHud = new AugmentWheelHud();
		_augmentWheelHud.Build( root, _augments );
		// H: the emote wheel (PlayerAnimation.Emotes.cs)
		if ( FindOnAncestors<PlayerAnimation>() is { } animation )
		{
			_emoteWheelHud = new EmoteWheelHud();
			_emoteWheelHud.Build( root, animation );
		}
	}

	void BuildBuildMenu( Panel root )
	{
		_equipment ??= FindOnAncestors<PlayerEquipment>();
		if ( _equipment is null )
		{
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerEquipment — build menu skipped." );
			return;
		}

		_buildMenuHud = new BuildMenuHud( _equipment );
		_buildMenuHud.Build( root );

		_hoeMenuHud = new HoeMenuHud( _equipment );
		_hoeMenuHud.Build( root );

		_cultivatorMenuHud = new CultivatorMenuHud( _equipment );
		_cultivatorMenuHud.Build( root );

		_wireCableMenuHud = new WireCableMenuHud( _equipment );
		_wireCableMenuHud.Build( root );

		_buildSnapReadout = new BuildSnapReadoutHud( _equipment );
		_buildSnapReadout.Build( root );

		_buildSupportReadout = new BuildSupportReadoutHud( _equipment );
		_buildSupportReadout.Build( root );

		_blueprintCostPopup = new BlueprintCostPopupHud( _inventoryInteraction );
		_blueprintCostPopup.Build( root );
	}

	void BuildFishingMinigame( Panel root )
	{
		_fishing = FindOnAncestors<PlayerFishing>();
		if ( _fishing is null )
		{
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerFishing — fishing minigame HUD skipped." );
			return;
		}

		_fishingHud = new FishingMinigameHud();
		_fishingHud.Build( root );
	}

	void BuildGameMenu( Panel root )
	{
		_menuController = FindOnAncestors<PlayerGameMenuController>();
		_inventory = FindOnAncestors<PlayerInventory>();
		_equipment ??= FindOnAncestors<PlayerEquipment>();
		_inventoryInteraction = FindOnAncestors<PlayerInventoryInteraction>();
		_crafting = FindOnAncestors<PlayerCrafting>();
		if ( _menuController is null || _inventory is null )
		{
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: missing menu controller or inventory — menu skipped." );
			return;
		}

		if ( _inventoryInteraction is null )
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerInventoryInteraction — inventory clicks disabled." );

		if ( _crafting is null )
			Log.Warning( $"[PlayerScreenHud] {GameObject.Name}: no PlayerCrafting — craft button disabled." );

		_inventoryInteraction?.BindMenu( _menuController );

		// Its own panel under the hotbar, not a background on the menu overlay: the overlay (and the
		// soft cursor / dragged stack inside it) has to stay above the hotbar, the dim below it.
		_menuBackdrop = new Panel { Parent = Panel };
		_menuBackdrop.Style.Set( "position", "absolute" );
		_menuBackdrop.Style.Set( "left", "0" );
		_menuBackdrop.Style.Set( "top", "0" );
		_menuBackdrop.Style.Set( "width", "100%" );
		_menuBackdrop.Style.Set( "height", "100%" );
		_menuBackdrop.Style.Set( "pointer-events", "none" );
		_menuBackdrop.Style.Set( "display", "none" );
		_menuBackdrop.Style.Set( "z-index", ZMenuBackdrop.ToString() );
		UiStyle.Backdrop( _menuBackdrop );

		_menuInputOverlay = new InventoryMenuInputOverlay { Parent = Panel };
		_menuInputOverlay.BindMenuController( _menuController );
		_menuInputOverlay.BindInventoryInteraction( _inventoryInteraction );
		_menuInputOverlay.BindMenuGlobalMouseUp( OnMenuGlobalMouseUp );
		_menuInputOverlay.ButtonInput = PanelInputType.UI;
		_menuInputOverlay.Style.Set( "position", "absolute" );
		_menuInputOverlay.Style.Set( "left", "0" );
		_menuInputOverlay.Style.Set( "top", "0" );
		_menuInputOverlay.Style.Set( "width", "100%" );
		_menuInputOverlay.Style.Set( "height", "100%" );
		_menuInputOverlay.Style.Set( "z-index", ZGameMenu.ToString() );
		_menuInputOverlay.SetOpen( false );

		_pageNavigator = new MenuPageNavigator( _menuController );
		_pageNavigator.Build( _menuInputOverlay );

		_menuRoot = new Panel { Parent = _menuInputOverlay };
		_menuRoot.Style.Set( "position", "absolute" );
		_menuRoot.Style.Set( "left", "0" );
		_menuRoot.Style.Set( "top", "0" );
		_menuRoot.Style.Set( "right", "0" );
		_menuRoot.Style.Set( "bottom", "0" );
		_menuRoot.Style.Set( "pointer-events", "none" );
		_menuRoot.Style.Set( "display", "none" );

		_menuMapRoot = CreateMapCenterAnchor( _menuRoot );
		_menuSettingsRoot = CreateSettingsSideAnchor( _menuRoot );
		_menuAugmentRoot = CreateMapCenterAnchor( _menuRoot );
		_menuAugmentsPageRoot = CreateMapCenterAnchor( _menuRoot );
		_menuSkillsCenterRoot = CreateSkillsCenterAnchor( _menuRoot );
		_menuSkillsDetailRoot = CreateSkillsDetailAnchor( _menuRoot );
		_menuLeftRoot = CreateMenuSideAnchor( _menuRoot, alignLeft: true );
		_menuRightRoot = CreateMenuSideAnchor( _menuRoot, alignLeft: false );

		_leftMenuColumn = CreateMenuColumn( _menuLeftRoot, InventoryMenuColumnWidth );
		_rightMenuColumn = CreateMenuColumn( _menuRightRoot, InventoryMenuColumnWidth );

		_equipmentSection = new EquipmentPaperdollSection( _equipment, _inventory, _inventoryInteraction );
		_sections.Add( _equipmentSection );
		_equipmentSection.Build( _leftMenuColumn );

		_skillsSection = new SkillsMenuSection( _menuSkillsDetailRoot );
		_sections.Add( _skillsSection );
		_skillsSection.Build( _menuSkillsCenterRoot );

		_mapSection = new MapMenuSection( _inventoryInteraction );
		_sections.Add( _mapSection );
		_mapSection.Build( _menuMapRoot );

		_settingsSection = new GameSettingsMenuSection { CloseMenu = () => _menuController?.SetMenuOpen( false ) };
		_sections.Add( _settingsSection );
		_settingsSection.Build( _menuSettingsRoot );

		_craftingSection = new CraftingMenuSection( _inventory, _crafting );
		_sections.Add( _craftingSection );
		_craftingSection.Build( _leftMenuColumn );
		_menuInputOverlay.BindCraftingWheel( OnMenuMouseWheel );
		_menuInputOverlay.BindCraftingScrollbar( OnMenuScrollbarPointer );
		_menuInputOverlay.BindCraftingRecipeSelect( OnMenuRecipeSelectAtScreen );
		_menuInputOverlay.BindCraftingCraftPointer( OnMenuCraftPointerAtScreen );
		_menuInputOverlay.BindTabSelect( _pageNavigator.TrySelectTabAtScreen );
		_menuInputOverlay.BindPageContentSelect( TryMenuPageContentAtScreen );
		_menuInputOverlay.BindPageSecondarySelect( TryMenuPageSecondaryAtScreen );
		_menuInputOverlay.BindPageMiddleSelect( TryMenuPageMiddleAtScreen );
		_menuInputOverlay.BindPageDrag( OnMenuPageDrag );
		_menuController.EscapeConsumer = () => ( _mapSection?.TryConsumeEscape() ?? false ) || ( _settingsSection?.TryConsumeEscape() ?? false );
		_menuController.TextCaptureProbe = () => ( _mapSection?.IsCapturingText ?? false ) || ( _settingsSection?.IsCapturingText ?? false );
		_menuController.MenuMouseWheelSink = OnMenuMouseWheel;

		_augmentStationSection = new AugmentStationMenuSection( _augments, _inventory, _inventoryInteraction );
		_sections.Add( _augmentStationSection );
		_augmentStationSection.Build( _menuAugmentRoot );

		_augmentsSection = new AugmentsMenuSection( _augments, _inventory, _inventoryInteraction );
		_sections.Add( _augmentsSection );
		_augmentsSection.Build( _menuAugmentsPageRoot );

		_questsSection = new QuestMenuSection();
		_sections.Add( _questsSection );
		_questsSection.Build( _leftMenuColumn );

		_containerSection = new ContainerMenuSection( _inventoryInteraction );
		_sections.Add( _containerSection );
		_containerSection.Build( _leftMenuColumn );
		if ( _inventoryInteraction is not null )
		{
			_inventoryInteraction.ContainerChanged += OnContainerChanged;
			_inventoryInteraction.FocusedContainerChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedAugmentStationChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedCampfireChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedDoorChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedBlueprintChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedTrapChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedAnimalChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedLeverChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedBedChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedVehicleChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedTimeTrialStandChanged += OnInteractionPromptChanged;
			_inventoryInteraction.TimeTrialMenuOpenChanged += OnTimeTrialMenuOpenChanged;
			_inventoryInteraction.FocusedArenaButtonChanged += OnInteractionPromptChanged;
			_inventoryInteraction.ArenaMenuOpenChanged += OnArenaMenuOpenChanged;
			_inventoryInteraction.AugmentStationChanged += OnAugmentStationChanged;
			_inventoryInteraction.FocusedWorkbenchChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedCraftingStationChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedBeehiveBoxChanged += OnInteractionPromptChanged;
			_inventoryInteraction.FocusedFurnaceChanged += OnInteractionPromptChanged;
			_inventoryInteraction.WorkbenchChanged += OnWorkbenchChanged;
		}

		var inventorySection = new InventoryMenuSection( _inventory, _inventoryInteraction );
		_sections.Add( inventorySection );
		inventorySection.Build( _rightMenuColumn );

		_inventory.InventoryChanged += OnInventoryChanged;
		_menuController.MenuOpenChanged += OnMenuOpenChanged;
		_menuController.MenuLayoutChanged += OnMenuLayoutChanged;
		ApplyMenuOpenState( _menuController.IsMenuOpen );
	}

	static Panel CreateMapCenterAnchor( Panel parent )
	{
		var anchor = new Panel { Parent = parent };
		anchor.Style.Set( "position", "absolute" );
		anchor.Style.Set( "left", "6%" );
		anchor.Style.Set( "right", "6%" );
		anchor.Style.Set( "top", "8%" );
		anchor.Style.Set( "bottom", "6%" );
		anchor.Style.Set( "display", "none" );
		anchor.Style.Set( "flex-direction", "column" );
		anchor.Style.Set( "align-items", "stretch" );
		anchor.Style.Set( "justify-content", "center" );
		anchor.Style.Set( "pointer-events", "auto" );
		anchor.Style.Set( "z-index", "2" );
		return anchor;
	}

	/// <summary>
	/// The settings page's column: anchored to the right edge, the map anchor's top and bottom, so the pause orbit (which
	/// frames the player in the middle of the screen) stays visible beside it. <see cref="GameSettingsMenuSection"/> sets its
	/// own width per page and grows leftwards; the empty rest of the anchor lets clicks through.
	/// </summary>
	static Panel CreateSettingsSideAnchor( Panel parent )
	{
		var anchor = new Panel { Parent = parent };
		anchor.Style.Set( "position", "absolute" );
		anchor.Style.Set( "left", "2%" );
		anchor.Style.Set( "right", "40px" );
		anchor.Style.Set( "top", "8%" );
		anchor.Style.Set( "bottom", "6%" );
		anchor.Style.Set( "display", "none" );
		anchor.Style.Set( "flex-direction", "column" );
		anchor.Style.Set( "align-items", "flex-end" );
		anchor.Style.Set( "justify-content", "center" );
		anchor.Style.Set( "pointer-events", "none" );
		anchor.Style.Set( "z-index", "2" );
		return anchor;
	}

	static Panel CreateSkillsCenterAnchor( Panel parent )
	{
		var anchor = new Panel { Parent = parent };
		anchor.Style.Set( "position", "absolute" );
		anchor.Style.Set( "left", "7%" );
		anchor.Style.Set( "right", "26%" );
		anchor.Style.Set( "top", "9%" );
		// The skills page keeps the vitals and hotbar on screen, so it ends above that strip like the side columns.
		anchor.Style.Set( "bottom", $"{MenuColumnBottomInset}px" );
		anchor.Style.Set( "display", "none" );
		anchor.Style.Set( "flex-direction", "column" );
		anchor.Style.Set( "align-items", "stretch" );
		anchor.Style.Set( "justify-content", "center" );
		anchor.Style.Set( "pointer-events", "auto" );
		anchor.Style.Set( "z-index", "2" );
		return anchor;
	}

	static Panel CreateSkillsDetailAnchor( Panel parent )
	{
		var anchor = new Panel { Parent = parent };
		anchor.Style.Set( "position", "absolute" );
		anchor.Style.Set( "right", "2%" );
		anchor.Style.Set( "top", "9%" );
		anchor.Style.Set( "bottom", $"{MenuColumnBottomInset}px" );
		anchor.Style.Set( "width", "22%" );
		anchor.Style.Set( "display", "none" );
		anchor.Style.Set( "flex-direction", "column" );
		anchor.Style.Set( "pointer-events", "auto" );
		anchor.Style.Set( "z-index", "2" );
		return anchor;
	}

	static Panel CreateMenuSideAnchor( Panel parent, bool alignLeft )
	{
		var anchor = new Panel { Parent = parent };
		anchor.Style.Set( "position", "absolute" );
		anchor.Style.Set( "top", $"{MenuColumnTopInset}px" );
		// Columns live above the bottom HUD strip (vitals left, hotbar banks centre).
		anchor.Style.Set( "bottom", $"{MenuColumnBottomInset}px" );
		anchor.Style.Set( "width", "33%" );
		anchor.Style.Set( "display", "none" );
		anchor.Style.Set( "flex-direction", "column" );
		anchor.Style.Set( "align-items", "center" );
		anchor.Style.Set( "justify-content", "center" );
		anchor.Style.Set( "pointer-events", "auto" );

		if ( alignLeft )
		{
			anchor.Style.Set( "left", "0" );
			anchor.Style.Set( "width", "38%" );
			anchor.Style.Set( "align-items", "flex-start" );
			anchor.Style.Set( "justify-content", "center" );
			anchor.Style.PaddingLeft = Length.Pixels( 8f );
			anchor.Style.PaddingRight = Length.Pixels( 10f );
		}
		else
		{
			// The right column (the inventory) sits under the minimap and its zoom / wind rows, never over them (Mark 2026-12-17
			// playtest: "I dont have a way to zoom our minimap in/out anymore. Can you tuck inventory under the map(not covering it
			// at all?)").
			anchor.Style.Set( "top", $"{MenuRightColumnTopInset}px" );
			anchor.Style.Set( "justify-content", "flex-start" );
			anchor.Style.Set( "right", "0" );
			anchor.Style.PaddingRight = Length.Pixels( 20f );
			anchor.Style.PaddingLeft = Length.Pixels( 12f );
		}

		return anchor;
	}

	static float MenuColumnPadding( float widthPixels ) => widthPixels > 400f ? 20f : 16f;

	static Panel CreateMenuColumn( Panel parent, float widthPixels )
	{
		var pad = MenuColumnPadding( widthPixels );
		var gap = widthPixels > 400f ? 16f : 14f;

		var column = new Panel { Parent = parent };
		column.Style.Set( "position", "relative" );
		column.Style.Width = Length.Pixels( widthPixels );
		column.Style.Set( "flex-direction", "column" );
		column.Style.Set( "gap", $"{gap}px" );
		column.Style.Set( "flex-shrink", "0" );
		column.Style.Set( "pointer-events", "auto" );
		column.Style.PaddingTop = Length.Pixels( pad );
		column.Style.PaddingBottom = Length.Pixels( pad );
		column.Style.PaddingLeft = Length.Pixels( pad );
		column.Style.PaddingRight = Length.Pixels( pad );
		UiStyle.Surface( column, UiSurface.Frame );
		return column;
	}

	void OnInteractionPromptChanged()
	{
		if ( _promptRoot is null )
			return;

		// Container / augment station / workbench wins over time trial / campfire / harvest.
		var focusedContainer = _inventoryInteraction?.FocusedContainer;
		var focusedStation = _inventoryInteraction?.FocusedAugmentStation;
		var focusedWorkbench = _inventoryInteraction?.FocusedWorkbench;
		var focusedStand = _inventoryInteraction?.FocusedTimeTrialStand;
		var menuOpen = _inventoryInteraction is { IsTimeTrialMenuOpen: true };
		var focusedArenaButton = _inventoryInteraction?.FocusedArenaMenuButton;
		var arenaMenuOpen = _inventoryInteraction is { IsArenaMenuOpen: true };
		var focusedCampfire = _inventoryInteraction?.FocusedCampfire;
		var showOpen = (focusedContainer is not null && focusedContainer.IsValid())
		               || (focusedStation is not null && focusedStation.IsValid())
		               || (focusedWorkbench is not null && focusedWorkbench.IsValid());
		var showTrial = !menuOpen && !showOpen && focusedStand is not null && focusedStand.IsValid();
		var showArena = !arenaMenuOpen && !showOpen && !showTrial
		                && focusedArenaButton is not null && focusedArenaButton.IsValid();
		var showCampfire = !showOpen && !showTrial && !showArena && focusedCampfire is not null && focusedCampfire.IsValid();
		var focusedSlotStation = _inventoryInteraction?.FocusedCraftingStation;
		var focusedHiveBox = _inventoryInteraction?.FocusedBeehiveBox;
		var focusedFurnace = _inventoryInteraction?.FocusedFurnace;
		// the crafting slot stations (drying rack, roasting spit), the beehive box and the furnace share one line (one E, one text from the station)
		var slotStationFocused = focusedSlotStation is not null && focusedSlotStation.IsValid();
		var rackPrompt = slotStationFocused ? _inventoryInteraction.FocusedCraftingStationPrompt
			: focusedHiveBox is not null && focusedHiveBox.IsValid() ? focusedHiveBox.PromptText
			: focusedFurnace is not null && focusedFurnace.IsValid() ? focusedFurnace.PromptText : null;
		var showRack = !showOpen && !showTrial && !showArena && !showCampfire && rackPrompt is not null;
		var focusedDoor = _inventoryInteraction?.FocusedDoor;
		var showDoor = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && focusedDoor is not null && focusedDoor.IsValid();
		var focusedTrap = _inventoryInteraction?.FocusedTrap;
		var showTrap = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && !showDoor && focusedTrap is not null && focusedTrap.IsValid();
		var focusedLever = _inventoryInteraction?.FocusedLever;
		var showLever = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && !showDoor && !showTrap && focusedLever is not null && focusedLever.IsValid();
		var focusedBed = _inventoryInteraction?.FocusedBed;
		var showBed = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && !showDoor && !showTrap && !showLever && focusedBed is not null && focusedBed.IsValid();
		var focusedVehicle = _inventoryInteraction?.FocusedVehicle;
		var focusedPodScooter = _inventoryInteraction?.FocusedPodScooter;
		// A vehicle blueprint has no E prompt row: its parts are priced by the blueprint cost popup.
		var showVehicle = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && !showDoor && !showTrap && !showLever && !showBed
		                  && ( focusedVehicle is { IsValid: true, IsUnderConstruction: false } || focusedPodScooter is { IsValid: true } );
		var focusedAnimal = _inventoryInteraction?.FocusedAnimal;
		var showAnimal = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && !showDoor && !showTrap && !showLever && !showBed && !showVehicle && focusedAnimal is not null && focusedAnimal.IsValid();
		var farmingPrompt = _farming?.PromptText ?? string.Empty;
		var showFarming = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && !showDoor && !showTrap && !showLever && !showBed && !showVehicle && !showAnimal && farmingPrompt.Length > 0;
		var showHarvest = !showOpen && !showTrial && !showArena && !showCampfire && !showRack && !showDoor && !showTrap && !showLever && !showBed && !showVehicle && !showAnimal && !showFarming && (_handHarvest?.FocusedNode is not null || _handHarvest?.FocusedDrop is not null);
		var show = showOpen || showTrial || showArena || showCampfire || showRack || showDoor || showTrap || showLever || showBed || showVehicle || showAnimal || showFarming || showHarvest;

		// Hub kiosks (bet NPC, stratagem cabinet; a ring gate's dial in the world): any prompt above wins over them.
		var focusedKiosk = _inventoryInteraction?.FocusedHubKiosk;
		var showHub = !showOpen && _inventoryInteraction is { IsHubMenuOpen: false } && focusedKiosk is not null && focusedKiosk.IsValid();
		if ( showHub )
			show = true;

		// An unbuilt blueprint under the crosshair is priced and built through the blueprint cost popup
		// (BlueprintCostPopupHud) — the door / bed / trap / lever / campfire prompts stand down for it in
		// their own ticks, and this row stays hidden.
		var focusedBlueprint = _inventoryInteraction?.FocusedBlueprint;
		if ( !showOpen && focusedBlueprint is not null && focusedBlueprint.IsValid() && focusedBlueprint.IsBlueprint )
			show = false;

		if ( _promptKeyLabel is not null )
			_promptKeyLabel.Text = showFarming ? (_farming?.PromptKey ?? "E") : "E";

		// Someone else's bed only says whose it is — there is nothing to press.
		var bedIsInfoOnly = showBed && _inventoryInteraction is { } interaction && !focusedBed.CanUse( interaction.GameObject );
		var vehicleIsInfoOnly = showVehicle && focusedVehicle is { IsValid: true } && _inventoryInteraction is { } vInteraction
		                        && !focusedVehicle.CanUse( vInteraction.GameObject, vInteraction.FocusedVehicleHandle );
		// A trap's own victim cannot open it: the prompt only says so.
		var trapIsInfoOnly = showTrap && _inventoryInteraction is { } tInteraction && focusedTrap.IsHolding && !focusedTrap.CanOpen( tInteraction.GameObject );
		// Mark 2026-12-17: nothing to put in the slot is "just a grey popup that says "No items available"" (no E either).
		var slotStationIsInfoOnly = showRack && slotStationFocused && _inventoryInteraction.FocusedCraftingStationInfoOnly;
		var infoOnly = bedIsInfoOnly || vehicleIsInfoOnly || trapIsInfoOnly || slotStationIsInfoOnly;
		SetPromptGrey( show && slotStationIsInfoOnly );
		if ( _promptKeyCap is not null && infoOnly != _promptKeyCapHidden )
		{
			_promptKeyCapHidden = infoOnly;
			_promptKeyCap.Style.Set( "display", infoOnly ? "none" : "flex" );
		}

		if ( _promptLabel is not null )
		{
			if ( focusedContainer is not null && focusedContainer.IsValid() )
			{
				_promptLabel.Text = string.IsNullOrWhiteSpace( focusedContainer.DisplayName )
					? "Open"
					: $"Open {focusedContainer.DisplayName}";
			}
			else if ( focusedStation is not null && focusedStation.IsValid() )
			{
				_promptLabel.Text = string.IsNullOrWhiteSpace( focusedStation.DisplayName )
					? "Open Augment Station"
					: $"Open {focusedStation.DisplayName}";
			}
			else if ( focusedWorkbench is not null && focusedWorkbench.IsValid() )
			{
				_promptLabel.Text = focusedWorkbench.IsSheltered ? "Open Workbench" : "Workbench needs a roof";
			}
			else if ( showHub )
			{
				_promptLabel.Text = focusedKiosk.PromptText;
			}
			else if ( showTrial )
			{
				_promptLabel.Text = focusedStand.Phase == TimeTrialPhase.WaitingForPlayers
					? "Open Time Trial Queue"
					: "Time Trials";
			}
			else if ( showArena )
			{
				_promptLabel.Text = "Arena";
			}
			else if ( showCampfire )
			{
				var fuel = focusedCampfire.FuelUnits;
				var max = Math.Max( 1, focusedCampfire.MaxFuelUnits );
				_promptLabel.Text = $"Add Wood ({fuel}/{max})";
			}
			else if ( showRack )
			{
				_promptLabel.Text = rackPrompt;
			}
			else if ( showDoor )
			{
				_promptLabel.Text = focusedDoor.PromptText;
			}
			else if ( showTrap )
			{
				_promptLabel.Text = focusedTrap.PromptTextFor( _inventoryInteraction.GameObject );
			}
			else if ( showLever )
			{
				_promptLabel.Text = focusedLever.PromptText;
			}
			else if ( showBed )
			{
				_promptLabel.Text = focusedBed.PromptTextFor( _inventoryInteraction.GameObject );
			}
			else if ( showVehicle )
			{
				_promptLabel.Text = focusedVehicle is { IsValid: true }
					? focusedVehicle.PromptTextFor( _inventoryInteraction.GameObject, _inventoryInteraction.FocusedVehicleHandle )
					: focusedPodScooter.ScooterPromptText;
			}
			else if ( showAnimal )
			{
				// Pet / name on E, and the owner's Follow / Stay order on R (Mark 2026-12-23, AnimalBrain.Companion.cs).
				_promptLabel.Text = focusedAnimal.PromptTextFor( _inventoryInteraction.GameObject, _inventoryInteraction.AnimalCommandAction );
			}
			else if ( showFarming )
			{
				_promptLabel.Text = farmingPrompt;
			}
			else if ( _handHarvest?.FocusedDrop is not null )
			{
				_promptLabel.Text = _handHarvest.FocusedDropPromptText;
			}
			else
			{
				_promptLabel.Text = DefaultHarvestPromptText;
			}
		}

		// Held prompts fill the bar: setting / opening a trap, cranking or braking the Skiff.
		SetPromptHold( !show ? 0f
			: showTrap ? _inventoryInteraction?.TrapHoldProgress01 ?? 0f
			: showVehicle && focusedVehicle is { IsValid: true } ? _inventoryInteraction?.VehicleHoldProgress01 ?? 0f
			: 0f );

		// The highlight follows the same chain as the label above, so it is always on the thing the prompt names.
		GameObject highlightTarget = null;
		if ( show && !_focusHighlightBuildMode )
		{
			if ( focusedContainer is not null && focusedContainer.IsValid() )
				highlightTarget = focusedContainer.GameObject;
			else if ( focusedStation is not null && focusedStation.IsValid() )
				highlightTarget = focusedStation.GameObject;
			else if ( focusedWorkbench is not null && focusedWorkbench.IsValid() )
				highlightTarget = focusedWorkbench.GameObject;
			else if ( showHub )
				highlightTarget = focusedKiosk.GameObject;
			else if ( showTrial )
				highlightTarget = focusedStand.GameObject;
			else if ( showArena )
				highlightTarget = focusedArenaButton.GameObject;
			else if ( showCampfire )
				highlightTarget = focusedCampfire.GameObject;
			else if ( showRack )
			{
				// A looked-at hung item already has the rack's own white outline (CraftingSlotStation.SetLocalHighlight).
				if ( slotStationFocused )
					highlightTarget = _inventoryInteraction.FocusedCraftingSlot >= 0 ? null : focusedSlotStation.GameObject;
				else if ( focusedHiveBox is not null && focusedHiveBox.IsValid() )
					highlightTarget = focusedHiveBox.GameObject;
				else if ( focusedFurnace is not null && focusedFurnace.IsValid() )
					highlightTarget = focusedFurnace.GameObject;
			}
			else if ( showDoor )
				highlightTarget = focusedDoor.GameObject;
			else if ( showTrap )
				highlightTarget = focusedTrap.GameObject;
			else if ( showLever )
				highlightTarget = focusedLever.GameObject;
			else if ( showBed )
				highlightTarget = focusedBed.GameObject;
			else if ( showVehicle )
				highlightTarget = focusedVehicle is { IsValid: true } ? focusedVehicle.GameObject : focusedPodScooter.Scooter;
			else if ( showAnimal )
				highlightTarget = focusedAnimal.GameObject;
			else if ( showFarming )
				highlightTarget = _farming?.FocusedPlant is { IsValid: true } plant ? plant.GameObject : null;
			else if ( _handHarvest?.FocusedDrop is { IsValid: true } drop )
				highlightTarget = drop.GameObject;
			else if ( _handHarvest?.FocusedNode is { IsValid: true } node )
				highlightTarget = node.GameObject;
		}

		_focusHighlight.SetTarget( highlightTarget, _inventoryInteraction );

		if ( show == _promptWasVisible )
			return;

		_promptWasVisible = show;
		_promptRoot.Style.Set( "display", show ? "flex" : "none" );
	}

	/// <summary>The build hammer is out: no focus highlight (the build preview owns the look).</summary>
	bool IsFocusHighlightBuildMode() => _equipment?.GetActiveTool<ToolBuildHammer>() is not null;

	/// <summary>Grey the prompt pill out (a station slot with nothing to add). Style writes only when it flips.</summary>
	void SetPromptGrey( bool grey )
	{
		if ( grey == _promptGreyShown || _promptRoot is null || _promptLabel is null )
			return;

		_promptGreyShown = grey;
		_promptLabel.Style.FontColor = grey ? UiTheme.Colors.TextSecondaryColor : UiTheme.Colors.TextPrimaryColor;
		_promptRoot.Style.Set( "opacity", grey ? "0.8" : "1" );
	}

	/// <summary>Fill the prompt's hold bar (0 hides it). Style writes only when the value moves.</summary>
	void SetPromptHold( float progress01 )
	{
		if ( _promptHoldTrack is null || _promptHoldFill is null )
			return;

		progress01 = Math.Clamp( progress01, 0f, 1f );
		if ( Math.Abs( progress01 - _promptHoldShown ) < 0.005f )
			return;

		var wasShown = _promptHoldShown > 0f;
		_promptHoldShown = progress01;
		if ( (progress01 > 0f) != wasShown )
			_promptHoldTrack.Style.Set( "display", progress01 > 0f ? "flex" : "none" );
		_promptHoldFill.Style.Width = Length.Percent( progress01 * 100f );
	}

	void OnInventoryChanged()
	{
		if ( _menuController is null || !_menuController.IsMenuOpen )
			return;

		RefreshInventoryDependentSections();
	}

	void RefreshInventoryDependentSections()
	{
		for ( var i = 0; i < _sections.Count; i++ )
		{
			var id = _sections[i].SectionId;
			if ( id is "inventory" or "crafting" or "equipment" or "augment_station" or "augments" )
				_sections[i].Refresh();
		}
	}

	void OnMenuOpenChanged( bool isOpen ) => ApplyMenuOpenState( isOpen );

	void OnMenuLayoutChanged() => ApplyMenuLayout();

	void OnContainerChanged()
	{
		_containerSection?.BindContainer( _inventoryInteraction?.OpenContainer );

		if ( _menuController is not null && _menuController.IsMenuOpen )
			ApplyMenuLayout();
	}

	void OnAugmentStationChanged()
	{
		if ( _menuController is not null && _menuController.IsMenuOpen )
			ApplyMenuLayout();

		_augmentStationSection?.Refresh();
	}

	void OnWorkbenchChanged()
	{
		// Workbench open/close swaps the crafting list between the bench set and the player set.
		if ( _menuController is not null && _menuController.IsMenuOpen )
			ApplyMenuLayout();

		_craftingSection?.Refresh();
	}

	bool OnMenuRecipeSelectAtScreen( Vector2 screenPos ) =>
		_craftingSection is not null && _craftingSection.TrySelectRecipeAtScreen( screenPos );

	bool OnMenuCraftPointerAtScreen( Vector2 screenPos, bool pressed ) =>
		_craftingSection is not null && _craftingSection.TryCraftPointerAtScreen( screenPos, pressed );

	void ApplyMenuOpenState( bool isOpen )
	{
		if ( _menuRoot is null )
			return;

		Panel.Style.Set( "pointer-events", isOpen ? "auto" : "none" );

		_menuInputOverlay?.SetOpen( isOpen );
		_pageNavigator?.SetMenuOpen( isOpen );

		_menuRoot.Style.Set( "display", isOpen ? "flex" : "none" );
		if ( !isOpen )
			_menuBackdrop?.Style.Set( "display", "none" );
		// Keep none so empty areas don't eat wheel/clicks; interactive children still use pointer-events: auto.
		_menuRoot.Style.Set( "pointer-events", "none" );

		foreach ( var section in _sections )
			section.SetMenuOpen( isOpen );

		UpdateHotbarVisibility();
		UpdateMinimapVisibility();
		UpdateVitalsVisibility();

		if ( isOpen )
		{
			ApplyMenuLayout();
			RefreshAllSections();
		}
		else
		{
			if ( _menuLeftRoot is not null )
				_menuLeftRoot.Style.Set( "display", "none" );
			if ( _menuRightRoot is not null )
				_menuRightRoot.Style.Set( "display", "none" );
			if ( _menuSkillsCenterRoot is not null )
				_menuSkillsCenterRoot.Style.Set( "display", "none" );
			if ( _menuSkillsDetailRoot is not null )
				_menuSkillsDetailRoot.Style.Set( "display", "none" );
			if ( _menuMapRoot is not null )
				_menuMapRoot.Style.Set( "display", "none" );
			if ( _menuSettingsRoot is not null )
				_menuSettingsRoot.Style.Set( "display", "none" );
			if ( _menuAugmentRoot is not null )
				_menuAugmentRoot.Style.Set( "display", "none" );
			if ( _menuAugmentsPageRoot is not null )
				_menuAugmentsPageRoot.Style.Set( "display", "none" );
		}
	}

	void ApplyMenuLayout()
	{
		if ( _menuController is null )
			return;

		var panels = _menuController.VisiblePanels;
		var showMap = (panels & MenuPanelFlags.Map) != 0;
		var showSettings = (panels & MenuPanelFlags.Settings) != 0;
		var showAugmentStation = (panels & MenuPanelFlags.AugmentStation) != 0;
		var showAugmentsPage = (panels & MenuPanelFlags.Augments) != 0;
		var showFullscreen = showMap || showSettings || showAugmentStation || showAugmentsPage;
		var showSkills = !showFullscreen && (panels & MenuPanelFlags.Skills) != 0;
		var showQuests = !showFullscreen && !showSkills && (panels & MenuPanelFlags.Quests) != 0;
		var showCrafting = !showFullscreen && !showSkills && !showQuests && (panels & MenuPanelFlags.Crafting) != 0;
		var showInventory = !showFullscreen && !showSkills && (panels & MenuPanelFlags.Inventory) != 0;
		var containerOpen = _inventoryInteraction?.OpenContainer is not null;
		var showContainer = showInventory && !showCrafting && !showQuests && containerOpen;
		var showPaperdoll = showInventory && !showCrafting && !showQuests && !containerOpen;
		var showLeftColumn = showCrafting || showQuests || showPaperdoll || showContainer;

		if ( _menuMapRoot is not null )
			_menuMapRoot.Style.Set( "display", showMap ? "flex" : "none" );

		if ( _menuSettingsRoot is not null )
			_menuSettingsRoot.Style.Set( "display", showSettings ? "flex" : "none" );

		// No dim / vignette behind the settings page: the paused world and the player show round it (Mark 2026-12-16). Nor behind
		// inventory, crafting or quests (Mark 2026-12-17 playtest: "Can you make it not darken the game when i open inventory menu? The
		// point of them not covering the whole screen is so we can see it."): only the full-screen pages keep the dim.
		_menuBackdrop?.Style.Set( "display", _menuController.IsMenuOpen && showFullscreen && !showSettings ? "flex" : "none" );

		if ( _menuAugmentRoot is not null )
			_menuAugmentRoot.Style.Set( "display", showAugmentStation ? "flex" : "none" );

		if ( _menuAugmentsPageRoot is not null )
			_menuAugmentsPageRoot.Style.Set( "display", showAugmentsPage ? "flex" : "none" );

		if ( _menuSkillsCenterRoot is not null )
			_menuSkillsCenterRoot.Style.Set( "display", showSkills ? "flex" : "none" );

		if ( _menuSkillsDetailRoot is not null )
			_menuSkillsDetailRoot.Style.Set( "display", showSkills ? "flex" : "none" );

		if ( _menuLeftRoot is not null )
			_menuLeftRoot.Style.Set( "display", showLeftColumn ? "flex" : "none" );

		if ( _menuRightRoot is not null )
			_menuRightRoot.Style.Set( "display", showInventory ? "flex" : "none" );

		_craftingSection?.SetPanelVisible( showCrafting );
		_questsSection?.SetPanelVisible( showQuests );
		_equipmentSection?.SetPanelVisible( showPaperdoll );
		_containerSection?.SetPanelVisible( showContainer );
		_skillsSection?.SetPanelVisible( showSkills );
		_mapSection?.SetPanelVisible( showMap );
		_settingsSection?.SetPanelVisible( showSettings );
		_augmentStationSection?.SetPanelVisible( showAugmentStation );
		_augmentsSection?.SetPanelVisible( showAugmentsPage );

		for ( var i = 0; i < _sections.Count; i++ )
		{
			if ( _sections[i].SectionId == "inventory" )
				_sections[i].SetPanelVisible( showInventory );
		}

		_pageNavigator?.RefreshHighlight();
		UpdateHotbarVisibility();
		UpdateMinimapVisibility();
		UpdateVitalsVisibility();
	}

	/// <summary>Health / stamina / buffs sit above the menu columns (buff tooltip), but never over a fullscreen page like the map.</summary>
	void UpdateVitalsVisibility()
	{
		if ( _vitalsHost is null || !_vitalsHost.IsValid() )
			return;

		if ( _menuController is null || !_menuController.IsMenuOpen )
		{
			_vitalsHost.Style.Set( "display", "flex" );
			return;
		}

		var panels = _menuController.VisiblePanels;
		var hideForFullscreen = (panels & MenuPanelFlags.Map) != 0
		                        || (panels & MenuPanelFlags.Settings) != 0
		                        || (panels & MenuPanelFlags.AugmentStation) != 0
		                        || (panels & MenuPanelFlags.Augments) != 0;
		_vitalsHost.Style.Set( "display", hideForFullscreen ? "none" : "flex" );
	}

	void UpdateHotbarVisibility()
	{
		if ( _hotbarHud is null )
			return;

		if ( _menuController is null || !_menuController.IsMenuOpen )
		{
			_hotbarHud.SetShowBothBanks( false );
			_hotbarHud.SetVisible( true );
			_augmentBindsHud?.SetVisible( true );
			return;
		}

		var panels = _menuController.VisiblePanels;
		var hideForFullscreen = (panels & MenuPanelFlags.Map) != 0
		                        || (panels & MenuPanelFlags.Settings) != 0
		                        || (panels & MenuPanelFlags.AugmentStation) != 0
		                        || (panels & MenuPanelFlags.Augments) != 0;
		// Inventory / equipment pages show both hotbar banks stacked (Mark 2026-11-02).
		_hotbarHud.SetShowBothBanks( !hideForFullscreen && (panels & MenuPanelFlags.Inventory) != 0 );
		_hotbarHud.SetVisible( !hideForFullscreen );
		_augmentBindsHud?.SetVisible( !hideForFullscreen );
	}

	// ---- screen blackout: the stasis pod arrival ("coming to out of a coma": black until the pod door is open) and sleeping in a bed ----

	Panel _podBlackout;
	float _podBlackoutApplied = -1f;

	void BuildPodBlackout( Panel root )
	{
		_podBlackout = new Panel { Parent = root };
		_podBlackout.Style.Set( "position", "absolute" );
		_podBlackout.Style.Set( "left", "0" );
		_podBlackout.Style.Set( "top", "0" );
		_podBlackout.Style.Set( "width", "100%" );
		_podBlackout.Style.Set( "height", "100%" );
		_podBlackout.Style.Set( "background-color", "#000000" );
		_podBlackout.Style.Set( "pointer-events", "none" );
		_podBlackout.Style.Set( "z-index", "5000" );
		_podBlackout.Style.Set( "opacity", "0" );
		_podBlackout.Style.Set( "display", "none" );
	}

	void TickPodBlackout()
	{
		if ( _podBlackout is null )
			return;

		_movement ??= FindOnAncestors<PlayerMovement>();
		var amount = _movement is { IsValid: true } ? MathF.Max( _movement.PodBlackout01, _movement.BedBlackout01 ) : 0f;
		if ( MathF.Abs( amount - _podBlackoutApplied ) < 0.004f )
			return;

		var wasDark = _podBlackoutApplied > 0.02f;
		_podBlackoutApplied = amount;
		_podBlackout.Style.Set( "display", amount > 0.004f ? "flex" : "none" );
		_podBlackout.Style.Set( "opacity", amount.ToString( "0.000", System.Globalization.CultureInfo.InvariantCulture ) );
		if ( wasDark != amount > 0.02f )
			UpdateMinimapVisibility();
	}

	// ---- action notice: one line mid-screen saying why an action did not happen (PlayerMovement.ActionNotice.cs) ----

	Panel _actionNotice;
	Label _actionNoticeLabel;
	string _actionNoticeShown = string.Empty;
	float _actionNoticeApplied = -1f;

	void BuildActionNotice( Panel root )
	{
		_actionNotice = new Panel { Parent = root };
		_actionNotice.Style.Set( "position", "absolute" );
		_actionNotice.Style.Set( "left", "0" );
		_actionNotice.Style.Set( "width", "100%" );
		_actionNotice.Style.Set( "top", "58%" );
		_actionNotice.Style.Set( "justify-content", "center" );
		_actionNotice.Style.Set( "pointer-events", "none" );
		_actionNotice.Style.Set( "z-index", "5100" );
		_actionNotice.Style.Set( "display", "none" );
		_actionNoticeLabel = new Label { Parent = _actionNotice };
		_actionNoticeLabel.Style.Set( "font-size", "22px" );
		_actionNoticeLabel.Style.Set( "font-weight", "600" );
		_actionNoticeLabel.Style.Set( "color", "#ffffff" );
		_actionNoticeLabel.Style.Set( "padding", "8px 18px" );
		_actionNoticeLabel.Style.Set( "border-radius", "6px" );
		_actionNoticeLabel.Style.Set( "background-color", "rgba(0,0,0,0.55)" );
		_actionNoticeLabel.Style.Set( "text-shadow", "0px 1px 3px rgba(0,0,0,0.9)" );
	}

	void TickActionNotice()
	{
		if ( _actionNotice is null )
			return;

		_movement ??= FindOnAncestors<PlayerMovement>();
		var amount = _movement is { IsValid: true } ? _movement.ActionNotice01 : 0f;
		var text = _movement is { IsValid: true } ? _movement.ActionNoticeText : string.Empty;
		if ( text != _actionNoticeShown )
		{
			_actionNoticeShown = text;
			_actionNoticeLabel.Text = text;
		}

		if ( MathF.Abs( amount - _actionNoticeApplied ) < 0.01f )
			return;

		_actionNoticeApplied = amount;
		_actionNotice.Style.Set( "display", amount > 0.01f ? "flex" : "none" );
		_actionNotice.Style.Set( "opacity", amount.ToString( "0.00", System.Globalization.CultureInfo.InvariantCulture ) );
	}

	/// <summary>A page that covers the whole screen (map, settings, augments) is open.</summary>
	bool IsFullscreenMenuOpen()
	{
		if ( _menuController is null || !_menuController.IsMenuOpen )
			return false;

		var panels = _menuController.VisiblePanels;
		return (panels & MenuPanelFlags.Map) != 0
		       || (panels & MenuPanelFlags.Settings) != 0
		       || (panels & MenuPanelFlags.AugmentStation) != 0
		       || (panels & MenuPanelFlags.Augments) != 0;
	}

	void UpdateMinimapVisibility()
	{
		if ( _minimapHud is null )
			return;

		// No map discovery while the arrival blackout is up (Mark 2026-11-09: the flight must not give the map away).
		if ( _movement is { IsValid: true, MapDiscoveryLocked: true } )
		{
			_minimapHud.SetVisible( false );
			return;
		}

		if ( _menuController is null || !_menuController.IsMenuOpen )
		{
			_minimapHud.SetAboveMenuDim( false );
			_minimapHud.SetVisible( true );
			return;
		}

		var panels = _menuController.VisiblePanels;
		var hideForFullscreen = (panels & MenuPanelFlags.Map) != 0
		                        || (panels & MenuPanelFlags.Settings) != 0
		                        || (panels & MenuPanelFlags.AugmentStation) != 0
		                        || (panels & MenuPanelFlags.Augments) != 0;
		// Inventory and the other side menus keep the minimap in view, lit above the menu dim, so its +/- can be used
		// there (Mark 2026-12-20).
		_minimapHud.SetAboveMenuDim( !hideForFullscreen );
		_minimapHud.SetVisible( !hideForFullscreen );
	}

	void RefreshAllSections()
	{
		foreach ( var section in _sections )
			section.Refresh();
	}

	/// <summary>Overlay Attack1 on a list scrollbar — whichever scrollable page is open owns it.</summary>
	bool OnMenuScrollbarPointer( Vector2 screenPos, bool pressed )
	{
		if ( _menuController is not null
		     && string.Equals( _menuController.ActivePageId, MenuPageIds.Quests, StringComparison.OrdinalIgnoreCase )
		     && _questsSection is not null )
			return _questsSection.TryHandleScrollbarPointer( screenPos, pressed );

		if ( _menuController is not null
		     && string.Equals( _menuController.ActivePageId, MenuPageIds.AugmentStation, StringComparison.OrdinalIgnoreCase )
		     && _augmentStationSection is not null )
			return _augmentStationSection.TryHandleScrollbarPointer( screenPos, pressed );

		if ( _menuController is not null
		     && string.Equals( _menuController.ActivePageId, MenuPageIds.Settings, StringComparison.OrdinalIgnoreCase )
		     && _settingsSection is not null )
			return _settingsSection.TryHandleScrollbarPointer( screenPos, pressed );

		return _craftingSection is not null && _craftingSection.TryHandleScrollbarPointer( screenPos, pressed );
	}

	void OnMenuMouseWheel( Vector2 wheel )
	{
		if ( _menuController is null )
			return;

		if ( string.Equals( _menuController.ActivePageId, MenuPageIds.Map, StringComparison.OrdinalIgnoreCase ) )
		{
			_mapSection?.ApplyWheel( wheel );
			return;
		}

		if ( string.Equals( _menuController.ActivePageId, MenuPageIds.Quests, StringComparison.OrdinalIgnoreCase ) )
		{
			_questsSection?.ApplyListWheel( wheel );
			return;
		}

		if ( string.Equals( _menuController.ActivePageId, MenuPageIds.AugmentStation, StringComparison.OrdinalIgnoreCase ) )
		{
			_augmentStationSection?.ApplyListWheel( wheel );
			return;
		}

		if ( string.Equals( _menuController.ActivePageId, MenuPageIds.Settings, StringComparison.OrdinalIgnoreCase ) )
		{
			_settingsSection?.ApplyListWheel( wheel );
			return;
		}

		if ( _craftingSection is null )
			return;

		if ( !string.Equals( _menuController.ActivePageId, MenuPageIds.Crafting, StringComparison.OrdinalIgnoreCase ) )
			return;

		_craftingSection.ApplyRecipeListWheel( wheel );
	}

	/// <summary>Soft-cursor Attack1 for skills / quests / settings (crafting has its own binds).</summary>
	bool TryMenuPageContentAtScreen( Vector2 screenPos )
	{
		if ( _menuController is null )
			return false;

		var page = _menuController.ActivePageId;
		if ( string.Equals( page, MenuPageIds.Skills, StringComparison.OrdinalIgnoreCase ) )
			return _skillsSection?.TrySelectNodeAtScreen( screenPos ) ?? false;

		if ( string.Equals( page, MenuPageIds.Quests, StringComparison.OrdinalIgnoreCase ) )
			return _questsSection?.TrySelectQuestAtScreen( screenPos ) ?? false;

		if ( string.Equals( page, MenuPageIds.Settings, StringComparison.OrdinalIgnoreCase ) )
			return _settingsSection?.TryInvokeAtScreen( screenPos ) ?? false;

		if ( string.Equals( page, MenuPageIds.Map, StringComparison.OrdinalIgnoreCase ) )
			return _mapSection?.TrySelectAtScreen( screenPos ) ?? false;

		if ( string.Equals( page, MenuPageIds.AugmentStation, StringComparison.OrdinalIgnoreCase ) )
			return _augmentStationSection?.TryPressAtScreen( screenPos ) ?? false;

		// A ship's storage: the Hull Inventory / Upgrades tabs (Mark 2026-12-16; only while the section shows); a press anywhere else falls through to the slots
		return _containerSection?.TryPressAtScreen( screenPos ) ?? false;
	}

	void OnMenuGlobalMouseUp()
	{
		for ( var i = 0; i < _sections.Count; i++ )
			_sections[i].OnMenuGlobalMouseUp();
	}

	bool IsMapPageActive =>
		_menuController is not null
		&& string.Equals( _menuController.ActivePageId, MenuPageIds.Map, StringComparison.OrdinalIgnoreCase );

	/// <summary>Soft-cursor Attack2 on page content — only the map page uses it (remove pin).</summary>
	bool TryMenuPageSecondaryAtScreen( Vector2 screenPos ) =>
		IsMapPageActive && (_mapSection?.TrySecondaryAtScreen( screenPos ) ?? false);

	/// <summary>Soft-cursor middle mouse on page content — map ping to the crew.</summary>
	bool TryMenuPageMiddleAtScreen( Vector2 screenPos )
	{
		if ( !IsMapPageActive )
			return false;

		var crew = FindOnAncestors<PlayerCrew>();
		return _mapSection?.TryMiddleAtScreen( screenPos, crew ) ?? false;
	}

	/// <summary>Held Attack1 each frame — map pen / eraser drags.</summary>
	void OnMenuPageDrag( Vector2 screenPos, bool held )
	{
		if ( IsMapPageActive )
		{
			_mapSection?.TickPointerDrag( screenPos, held );
			return;
		}

		var page = _menuController?.ActivePageId;
		if ( string.Equals( page, MenuPageIds.AugmentStation, StringComparison.OrdinalIgnoreCase ) )
			_augmentStationSection?.TickPointerDrag( screenPos, held );
		else if ( string.Equals( page, MenuPageIds.Augments, StringComparison.OrdinalIgnoreCase ) )
			_augmentsSection?.TickPointerDrag( screenPos, held );
	}

	void RefreshVitals()
	{
		if ( _vitals is null || _healthFill is null )
			return;

		var hMax = Math.Max( 1f, _vitals.CurrentHealthMax );
		var sMax = Math.Max( 1e-3f, _vitals.CurrentStaminaMax );
		var hFrac = Math.Clamp( _vitals.CurrentHealth / hMax, 0f, 1f );
		var sFrac = Math.Clamp( _vitals.CurrentStamina / sMax, 0f, 1f );

		_healthText.Text = $"{_vitals.CurrentHealth:0}/{_vitals.CurrentHealthMax:0}";
		_healthFill.Style.Width = Length.Pixels( BarWidth * hFrac );

		_staminaText.Text = $"{_vitals.CurrentStamina:0}/{_vitals.CurrentStaminaMax:0}";
		_staminaFill.Style.Width = Length.Pixels( BarWidth * sFrac );
	}

	T FindOnAncestors<T>() where T : Component
	{
		for ( var go = GameObject; go.IsValid(); go = go.Parent )
		{
			var c = go.Components.Get<T>();
			if ( c is not null )
				return c;
		}

		return null;
	}

	bool TryBindScreenPanelCamera( ScreenPanel screen )
	{
		if ( screen is null )
			return true;
		if ( !screen.IsValid() )
			return false;

		try
		{
			if ( TryResolveHudTargetCamera( GameObject, out var cam ) && cam.IsValid() )
			{
				screen.TargetCamera = cam;
				return true;
			}

			var scene = Scene;
			if ( scene is not null )
			{
				var sceneCam = scene.Camera;
				if ( sceneCam is not null && sceneCam.IsValid() )
				{
					screen.TargetCamera = sceneCam;
					return true;
				}
			}

			var existing = screen.TargetCamera;
			return existing is not null && existing.IsValid();
		}
		catch ( NullReferenceException )
		{
			return false;
		}
	}

	static bool TryResolveHudTargetCamera( GameObject from, out CameraComponent found )
	{
		found = default;
		if ( !from.IsValid() )
			return false;

		for ( var go = from; go.IsValid(); go = go.Parent )
		{
			var pc = go.Components.Get<PlayerController>();
			if ( pc is null )
				continue;

			var embedded = pc.Components.Get<CameraComponent>();
			if ( embedded.IsValid() )
			{
				found = embedded;
				return true;
			}
		}

		for ( var go = from; go.IsValid(); go = go.Parent )
		{
			if ( TryFindFirstCameraInHierarchy( go, out found ) && found.IsValid() )
				return true;
		}

		return false;
	}

	static bool TryFindFirstCameraInHierarchy( GameObject go, out CameraComponent found )
	{
		found = default;
		if ( !go.IsValid() )
			return false;

		var self = go.Components.Get<CameraComponent>();
		if ( self.IsValid() )
		{
			found = self;
			return true;
		}

		foreach ( var ch in go.Children )
		{
			if ( TryFindFirstCameraInHierarchy( ch, out found ) )
				return true;
		}

		return false;
	}
}
