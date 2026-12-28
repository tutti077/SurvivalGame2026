using System;

using Sandbox;



namespace Survival;



/// <summary>

/// Local pawn: menu open state, active page, and which panels (inventory / crafting) are visible.

/// Each page hotkey opens that page; pressing the same hotkey again while already on that page closes the menu.

/// </summary>

[Title( "Player Game Menu Controller" )]

public sealed class PlayerGameMenuController : Component, PlayerController.IEvents

{

	[Property, Group( "Input" )]

	public string InventoryMenuAction { get; set; } = "InventoryMenu";



	[Property, Group( "Input" )]

	public string CraftingMenuAction { get; set; } = "CraftingMenu";

	[Property, Group( "Input" )]
	public string MapMenuAction { get; set; } = "MapMenu";

	[Property, Group( "Input" )]
	public string SettingsMenuAction { get; set; } = "SettingsMenu";

	public bool IsMenuOpen { get; private set; }



	public string ActivePageId { get; private set; } = MenuPageIds.Inventory;



	public MenuPanelFlags VisiblePanels { get; private set; } = MenuPanelFlags.Inventory;



	public event Action<bool> MenuOpenChanged;



	public event Action MenuLayoutChanged;

	/// <summary>
	/// Receives mouse wheel while the menu is open. Prefer values captured in <see cref="PreInput"/>
	/// before UI clears <see cref="Input.MouseWheel"/>.
	/// </summary>
	public Action<Vector2> MenuMouseWheelSink { get; set; }

	Vector2 _preInputMouseWheel;

	/// <summary>
	/// Asked first when Escape is pressed with the menu open; returning true swallows the press
	/// (a page text entry closing itself) instead of closing the menu.
	/// </summary>
	public Func<bool> EscapeConsumer { get; set; }

	/// <summary>True while a page text entry (pin naming) has the keyboard — page hotkeys stand down.</summary>
	public Func<bool> TextCaptureProbe { get; set; }

	public bool IsTextCaptureActive => IsMenuOpen && TextCaptureProbe?.Invoke() == true;

	/// <summary>This is the menu of the pawn the local player drives (the one Escape opens).</summary>
	public bool IsLocalMenu => IsLocalInputOwnedPawn();

	/// <summary>
	/// An Escape nobody else took this frame (<see cref="MenuEscapeSystem"/>): opens the settings page, where Quit lives, and in
	/// single player that pauses the world (<see cref="TickSettingsPause"/>). A screen that owns the cursor (time trial / arena /
	/// hub menus, the grapple scheme prompt) keeps it instead.
	/// </summary>
	public void OpenFromEscape()
	{
		if ( IsMenuOpen || IsEnginePauseBlockingGameplay() || IsTextCaptureActive )
			return;

		_modalInteraction ??= Components.Get<PlayerInventoryInteraction>();
		if ( _modalInteraction is { IsTimeTrialMenuOpen: true } or { IsArenaMenuOpen: true } or { IsHubMenuOpen: true } )
			return;

		_cursorGateMovement ??= Components.Get<PlayerMovement>();
		if ( GrappleControlSchemeStore.NeedsChoice && _cursorGateMovement is not null && _cursorGateMovement.HasGrappleEquipped() )
			return;

		OpenPage( MenuPageIds.Settings );
	}

	/// <summary>Escape with the menu open: let the page consume it first, otherwise close.</summary>
	public void RequestCloseFromEscape()
	{
		if ( !IsMenuOpen )
			return;

		if ( EscapeConsumer?.Invoke() == true )
			return;

		SetMenuOpen( false );
	}

	/// <summary>
	/// Apply wheel for the open menu. Reads PreInput capture, live <see cref="Input.MouseWheel"/>,
	/// and optional MouseWheelUp/Down action bindings (nothing should WantsMouseInput while menu is open).
	/// </summary>
	public void FlushCapturedMenuMouseWheel()
	{
		if ( !IsMenuOpen || MenuMouseWheelSink is null )
		{
			_preInputMouseWheel = default;
			return;
		}

		var scroll = _preInputMouseWheel;
		_preInputMouseWheel = default;

		if ( MathF.Abs( scroll.y ) < 0.01f && MathF.Abs( scroll.x ) < 0.01f )
			scroll = Input.MouseWheel;

		var fromMenuScrollAction = false;
		if ( MathF.Abs( scroll.y ) < 0.01f && MathF.Abs( scroll.x ) < 0.01f )
		{
			if ( GameInput.Pressed( "MenuScrollUp" ) )
			{
				scroll = new Vector2( 0f, -1f ); // panel convention: negative = up
				fromMenuScrollAction = true;
			}
			else if ( GameInput.Pressed( "MenuScrollDown" ) )
			{
				scroll = new Vector2( 0f, 1f );
				fromMenuScrollAction = true;
			}
		}

		if ( MathF.Abs( scroll.y ) < 0.01f && MathF.Abs( scroll.x ) < 0.01f )
			return;

		// Gameplay Input.MouseWheel: positive Y = wheel up (camera zoom). Panel: positive = down.
		if ( !fromMenuScrollAction )
			scroll = new Vector2( scroll.x, -scroll.y );

		MenuMouseWheelSink.Invoke( scroll );
	}

	PlayerVitals _vitals;

	PlayerInventoryInteraction _modalInteraction;

	PlayerMovement _cursorGateMovement;

	PlayerController _controller;

	bool _savedUseLookControls = true;

	MouseVisibility _savedMouseVisibility = MouseVisibility.Hidden;



	protected override void OnStart()

	{

		base.OnStart();

		_vitals = Components.Get<PlayerVitals>();

		ResolveController();

		EnsureGameplayLookControls();

	}



	protected override void OnDisabled()

	{

		ReleaseSettingsPause();

		if ( IsMenuOpen )

			SetMenuOpen( false );

		else

			EnsureGameplayLookControls();

		base.OnDisabled();

	}



	public void PreInput()
	{
		if ( !IsMenuOpen || !IsLocalInputOwnedPawn() )
			return;

		// Capture before UI PanelInput consumes/clears Input.MouseWheel (visible cursor mode).
		_preInputMouseWheel = Input.MouseWheel;

		ResolveController();

		if ( _controller is not null )
			_controller.UseLookControls = false;
	}



	protected override void OnUpdate()

	{

		base.OnUpdate();



		if ( _vitals is null )

			_vitals = Components.Get<PlayerVitals>();

		TickSettingsPause();

		if ( !IsLocalInputOwnedPawn() )
			return;

		if ( IsMenuOpen )
			FlushCapturedMenuMouseWheel();

		// Closing our menu must consume Escape — otherwise the same press also trips the
		// engine pause overlay, then EnsureGameplayLookControls fights it (hidden mouse /
		// forced look) and the host looks "unpossessed" with no usable s&box menu.
		if ( IsMenuOpen && Input.EscapePressed )
		{
			Input.EscapePressed = false;
			RequestCloseFromEscape();
			return;
		}

		// Typing a pin name: letters must not flip pages or close the menu.
		if ( IsTextCaptureActive )
			return;

		if ( IsEnginePauseBlockingGameplay() )
			return;

		if ( WasActionPressed( CraftingMenuAction ) )
		{
			// Build snap next is also C while placing — don't open crafting over snap cycle.
			if ( IsLocalBuildHammerPlacing() )
				return;

			HandlePageHotkey( MenuPageIds.Crafting );
			return;
		}

		if ( WasActionPressed( MapMenuAction ) )
		{
			HandlePageHotkey( MenuPageIds.Map );
			return;
		}

		// A test scene's dev spawner takes O for a boneback (Mark 2026-12-28: "make it so O spawns a boneback where it spawns
		// the scav in testscene1"): that press does not also open Settings there (Escape still does, O still closes the menu).
		if ( WasActionPressed( SettingsMenuAction ) && (IsMenuOpen || !EnemySpawnButton.ClaimsBonebackPressThisFrame( Scene )) )
		{
			HandlePageHotkey( MenuPageIds.Settings );
			return;
		}

		if ( WasInventoryTapReleased() )
			HandlePageHotkey( MenuPageIds.Inventory );

		if ( !IsMenuOpen )
			EnsureGameplayLookControls();

	}



	public void SetMenuOpen( bool open )

	{

		if ( IsMenuOpen == open )

			return;



		ResolveController();



		if ( _controller is not null )

		{

			if ( open )

			{

				_savedUseLookControls = _controller.UseLookControls;

				_controller.UseLookControls = false;

			}

			else

				_controller.UseLookControls = _savedUseLookControls;

		}



		if ( open )
		{
			_savedMouseVisibility = Mouse.Visibility;
			// Hidden so Input.MouseWheel works (Visible cursor mode swallows the wheel). Soft cursor is drawn by the overlay.
			Mouse.Visibility = MouseVisibility.Hidden;
			InventoryScreenPointer.ClampMouseToView( GameObject );
		}
		else
			Mouse.Visibility = MouseVisibility.Hidden;



		IsMenuOpen = open;

		MenuOpenChanged?.Invoke( IsMenuOpen );



		if ( open )

			MenuLayoutChanged?.Invoke();

		else

			EnsureGameplayLookControls();

	}



	public void OpenInventoryPage() => OpenPage( MenuPageIds.Inventory );



	public void OpenCraftingPage() => OpenPage( MenuPageIds.Crafting );

	public void OpenAugmentStationPage() => OpenPage( MenuPageIds.AugmentStation );



	public void SetActivePage( string pageId )

	{
		if ( IsPageLocked( pageId ) )
			return;


		if ( !IsMenuOpen )

		{

			OpenPage( pageId );

			return;

		}



		if ( IsActivePage( pageId ) )

		{

			SetMenuOpen( false );

			return;

		}



		SwitchToPage( pageId );

	}



	/// <summary>
	/// The map page stays shut while the pawn rides / wakes from its stasis pod (<see cref="PlayerMovement.MapDiscoveryLocked"/>),
	/// and until the quest that unlocks the map tab is done (<see cref="QuestUnlocks.MapTab"/>, Mark 2026-11-30).
	/// </summary>
	bool IsPageLocked( string pageId )
	{
		// Skills: no page until skills do something; Augments: Boss1's reward (Mark 2026-12-17 playtest).
		if ( pageId == MenuPageIds.Skills )
			return true;

		if ( pageId == MenuPageIds.Augments )
			return !QuestTracker.IsUnlocked( QuestUnlocks.AugmentsTab );

		if ( pageId != MenuPageIds.Map )
			return false;

		return !QuestTracker.IsUnlocked( QuestUnlocks.MapTab )
		       || Components.Get<PlayerMovement>() is { IsValid: true, MapDiscoveryLocked: true };
	}

	void HandlePageHotkey( string pageId )

	{
		// Map discovery is locked during the stasis pod arrival (Mark 2026-11-09): the page will not open while the view is dark.
		if ( IsPageLocked( pageId ) )
			return;


		if ( !IsMenuOpen )

		{

			OpenPage( pageId );

			return;

		}



		if ( IsActivePage( pageId ) )

		{

			SetMenuOpen( false );

			return;

		}



		SwitchToPage( pageId );

	}



	void OpenPage( string pageId )

	{
		if ( IsPageLocked( pageId ) )
			return;


		ApplyPage( pageId );

		if ( !IsMenuOpen )

			SetMenuOpen( true );

		else

			MenuLayoutChanged?.Invoke();

	}



	void SwitchToPage( string pageId )

	{

		ApplyPage( pageId );

		MenuLayoutChanged?.Invoke();

	}



	public bool IsActivePage( string pageId ) =>

		!string.IsNullOrWhiteSpace( pageId )

		&& string.Equals( ActivePageId, pageId, StringComparison.OrdinalIgnoreCase );



	void ApplyPage( string pageId )

	{

		var def = MenuPageRegistry.Get( pageId );

		ActivePageId = def.PageId;

		VisiblePanels = def.Panels;

	}



	double _inventoryKeyDownAtReal;

	/// <summary>
	/// Tab is shared with the augment wheel: a tap (released before <see cref="PlayerAugments.WheelHoldSeconds"/>)
	/// toggles the inventory menu, a longer hold is the radial and does nothing here.
	/// </summary>
	bool WasInventoryTapReleased()
	{
		if ( string.IsNullOrWhiteSpace( InventoryMenuAction ) )
			return false;

		if ( GameInput.Pressed( InventoryMenuAction ) )
			_inventoryKeyDownAtReal = RealTime.GlobalNow;

		if ( !GameInput.Released( InventoryMenuAction ) )
			return false;

		var tap = _inventoryKeyDownAtReal > 0d && RealTime.GlobalNow - _inventoryKeyDownAtReal < PlayerAugments.WheelHoldSeconds;
		_inventoryKeyDownAtReal = 0d;
		return tap;
	}

	static bool WasActionPressed( string actionName ) => !string.IsNullOrWhiteSpace( actionName ) && GameInput.Pressed( actionName );



	void EnsureGameplayLookControls()

	{

		if ( IsMenuOpen || IsEnginePauseBlockingGameplay() )

			return;

		// The time trial / arena menus own the cursor exactly like this menu does. This method
		// runs every frame while OUR menu is closed, so without this stand-down it re-enables
		// look controls + hides the mouse over their capture — who wins depended on component
		// update order, which is why the fight looked machine-specific.
		_modalInteraction ??= Components.Get<PlayerInventoryInteraction>();
		if ( _modalInteraction is { IsTimeTrialMenuOpen: true } or { IsArenaMenuOpen: true } or { IsHubMenuOpen: true } )
			return;

		// So does the grapple control-scheme prompt (per-machine first-use choice, shown while a
		// grapple is equipped and no scheme has been picked on this machine).
		if ( GrappleControlSchemeStore.NeedsChoice )
		{
			_cursorGateMovement ??= Components.Get<PlayerMovement>();
			if ( _cursorGateMovement is not null && _cursorGateMovement.HasGrappleEquipped() )
				return;
		}

		ResolveController();

		if ( _controller is null )

			return;



		_controller.UseLookControls = true;
		_controller.UseCameraControls = true;

		_savedUseLookControls = true;

		// Only hide the cursor when the engine is not paused. Forcing Hidden every frame
		// while the s&box pause overlay is up steals the mouse and feels like unpossessing.
		if ( !Sandbox.Game.IsPaused && Mouse.Visibility != MouseVisibility.Hidden )
			Mouse.Visibility = MouseVisibility.Hidden;

	}

	/// <summary>
	/// Engine pause / ESC overlay. Prefer <see cref="Sandbox.Game.IsPaused"/> —
	/// nested <c>Game.Overlay</c> pause flags are instance members and are not usable statically.
	/// </summary>
	static bool IsEnginePauseBlockingGameplay() => Sandbox.Game.IsPaused;



	void ResolveController()

	{

		if ( _controller is not null && _controller.IsValid() )

			return;



		for ( var go = GameObject; go.IsValid(); go = go.Parent )

		{

			var pc = go.Components.Get<PlayerController>();

			if ( pc is not null )

			{

				_controller = pc;

				return;

			}

		}

	}



	bool IsLocalInputOwnedPawn()

	{

		if ( _vitals is null )

			_vitals = Components.Get<PlayerVitals>();



		return _vitals is not null && _vitals.IsLocalInputOwnedPawn();

	}

	/// <summary>This menu holds the <see cref="WorldPause"/>.</summary>
	bool _holdsSettingsPause;

	/// <summary>
	/// The world stands still while this local menu shows the settings page in single player (Mark 2026-12-15): Escape opens it
	/// (<see cref="OpenFromEscape"/>), and so does its tab or hotkey from inside the menu. Every other page, closing the menu or a
	/// player joining lets it run again. Checked every frame, so a page change by any route is caught.
	/// </summary>
	void TickSettingsPause()
	{
		var want = IsMenuOpen && IsActivePage( MenuPageIds.Settings ) && WorldPause.IsSinglePlayer && IsLocalInputOwnedPawn();
		if ( want == _holdsSettingsPause )
			return;

		_holdsSettingsPause = want;
		WorldPause.Set( Scene, want );
	}

	void ReleaseSettingsPause()
	{
		if ( !_holdsSettingsPause )
			return;

		_holdsSettingsPause = false;
		WorldPause.Set( Scene, false );
	}

	protected override void OnDestroy()
	{
		ReleaseSettingsPause();
		base.OnDestroy();
	}

	bool IsLocalBuildHammerPlacing()
	{
		var equipment = Components.Get<PlayerEquipment>();
		if ( equipment is null || !equipment.MainHandHasAction( EquippedItemActions.BuildHammer ) )
			return false;

		foreach ( var hammer in Scene.GetAllComponents<ToolBuildHammer>() )
		{
			if ( hammer is null || !hammer.IsValid() )
				continue;

			if ( hammer.GameObject.Root != GameObject.Root )
				continue;

			return hammer.IsPlacingPiece;
		}

		return false;
	}

}


