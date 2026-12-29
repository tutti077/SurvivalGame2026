using System;
using System.Collections.Generic;

namespace Survival;

/// <summary>The tabs of the controls page; every action sits on exactly one.</summary>
public enum ControlGroup
{
	Movement,
	Combat,
	Augments,
	Interact,
	Hotbar,
	Menus,
	Dev,
}

/// <summary>
/// One player action. <see cref="Name"/> is what gameplay passes to <see cref="GameInput"/> (case-insensitive, the old
/// Input.config names). Two default keys (KeyTranslation names: "W", "SPACE", "MOUSE1", "MWHEELUP" …). Actions that share an
/// <see cref="Exclusive"/> id refuse to share a key (Mark 2026-11-25: attack / block, opposite moves, grapple in / out,
/// prev / next pairs). <see cref="Engine"/> marks the actions the engine's own components read (PlayerController jump /
/// duck / run / use / view, voice and text chat): those also get the engine action bit, so they must stay listed in Input.config.
/// </summary>
public sealed record ControlAction(
	string Name,
	string Title,
	ControlGroup Group,
	string DefaultA,
	string DefaultB = null,
	string Exclusive = null,
	bool Engine = false );

/// <summary>
/// Every bindable action, in the order the controls page lists them. Adding an action is one row here (and, only for an
/// <see cref="ControlAction.Engine"/> action, an Input.config entry with no keyboard code).
/// </summary>
public static class ControlActions
{
	// SkipHotload: hotload would copy the old array into the new type, so a new row only appeared after an editor restart.
	[Sandbox.SkipHotload]
	public static readonly ControlAction[] All =
	{
		// Movement — WASD also make Input.AnalogMove for the engine controller (GameInputSystem).
		new( "Forward", "Move forward", ControlGroup.Movement, "W", Exclusive: "move_fb" ),
		new( "Backward", "Move back", ControlGroup.Movement, "S", Exclusive: "move_fb" ),
		new( "Left", "Move left", ControlGroup.Movement, "A", Exclusive: "move_lr" ),
		new( "Right", "Move right", ControlGroup.Movement, "D", Exclusive: "move_lr" ),
		new( "Jump", "Jump", ControlGroup.Movement, "SPACE", Engine: true ),
		new( "Run", "Sprint", ControlGroup.Movement, "SHIFT", Engine: true ),
		new( "Walk", "Walk (toggle)", ControlGroup.Movement, "CAPSLOCK" ),
		new( "Duck", "Crouch / sneak", ControlGroup.Movement, "CTRL", Engine: true ),
		new( "View", "Camera view", ControlGroup.Movement, "P", Engine: true ),

		// Combat
		new( "Attack1", "Attack", ControlGroup.Combat, "MOUSE1", Exclusive: "attack_block" ),
		new( "Attack2", "Block", ControlGroup.Combat, "MOUSE2", Exclusive: "attack_block" ),
		// Shares right click with Block by default (Mark 2026-11-25): the press feints a swing at any point of its windup and the
		// held Block raises the guard after it, as before; a second key here feints without raising the guard.
		new( "Feint", "Feint", ControlGroup.Combat, "MOUSE2" ),
		// Also right click by default (Mark 2026-11-25: "morph can be its own keybind"): the press on a held heavy starts the
		// morph and takes that press over from Feint; a second key here morphs without touching the guard.
		new( "Morph", "Heavy morph", ControlGroup.Combat, "MOUSE2" ),
		new( "Shove", "Shove", ControlGroup.Combat, "F" ),
		new( "Grapple", "Fire grapple", ControlGroup.Combat, "MOUSE3" ),
		new( "GrappleRetract", "Grapple: reel in", ControlGroup.Combat, "E", Exclusive: "grapple_length" ),
		new( "GrappleDetract", "Grapple: pay out", ControlGroup.Combat, "Q", Exclusive: "grapple_length" ),
		new( "Reload", "Reload / rake / stow", ControlGroup.Combat, "R" ),

		// Augments
		new( "AugmentWheel", "Augment wheel (hold)", ControlGroup.Augments, "TAB" ),
		new( "Augment1", "Augment 1", ControlGroup.Augments, "Z" ),
		new( "Augment2", "Augment 2", ControlGroup.Augments, "X" ),
		new( "Augment3", "Augment 3", ControlGroup.Augments, "C" ),
		new( "Augment4", "Augment 4", ControlGroup.Augments, "V" ),
		new( "Augment5", "Augment 5", ControlGroup.Augments, "G" ),
		new( "Augment6", "Augment 6", ControlGroup.Augments, "T" ),

		// Interact + tools
		new( "Use", "Use / interact", ControlGroup.Interact, "E", Engine: true ),
		new( "HandHarvest", "Harvest by hand", ControlGroup.Interact, "E" ),
		// Downed (Mark 2026-12-28: "they either can die by waiting out the 60s timer, or by forcing death"): hold to give up and
		// die now. F like the shove, which a downed player cannot use (PlayerVitals.Downed.cs).
		new( PlayerVitals.GiveUpAction, "Give up while downed (hold)", ControlGroup.Interact, "F" ),
		new( "Flashlight", "Flashlight / hoe mode", ControlGroup.Interact, "L" ),
		new( "BuildSnapPrev", "Build: previous snap", ControlGroup.Interact, "Q", Exclusive: "build_snap" ),
		new( "BuildSnapNext", "Build: next snap", ControlGroup.Interact, "E", Exclusive: "build_snap" ),
		new( "BuildFineRotate", "Build: fine rotate", ControlGroup.Interact, "CTRL" ),
		// Mark 2026-12-21: "Make the emote button H"; testscene1 keeps H for its boss spawn button (PlayerAnimation.Emotes.cs)
		new( PlayerAnimation.EmoteWheelAction, "Emote wheel (hold)", ControlGroup.Interact, "H" ),

		// Hotbar
		new( "Slot1", "Hotbar slot 1", ControlGroup.Hotbar, "1" ),
		new( "Slot2", "Hotbar slot 2", ControlGroup.Hotbar, "2" ),
		new( "Slot3", "Hotbar slot 3", ControlGroup.Hotbar, "3" ),
		new( "Slot4", "Hotbar slot 4", ControlGroup.Hotbar, "4" ),
		new( "Slot5", "Hotbar slot 5", ControlGroup.Hotbar, "5" ),
		new( "Slot6", "Hotbar slot 6", ControlGroup.Hotbar, "6" ),
		new( "Slot7", "Hotbar slot 7", ControlGroup.Hotbar, "7" ),
		new( "Slot8", "Hotbar slot 8", ControlGroup.Hotbar, "8" ),
		new( "Slot9", "Hotbar slot 9", ControlGroup.Hotbar, "9" ),
		new( "Slot0", "Hotbar slot 10", ControlGroup.Hotbar, "0" ),
		new( "SlotPrev", "Previous slot", ControlGroup.Hotbar, "MOUSE4", Exclusive: "hotbar_cycle" ),
		new( "SlotNext", "Next slot", ControlGroup.Hotbar, "MOUSE5", Exclusive: "hotbar_cycle" ),
		new( "HotbarBank", "Swap hotbar bank", ControlGroup.Hotbar, "ALT" ),

		// Menus + camera
		new( "InventoryMenu", "Inventory (tap)", ControlGroup.Menus, "TAB" ),
		new( "CraftingMenu", "Crafting", ControlGroup.Menus, null ),
		new( "MapMenu", "Map", ControlGroup.Menus, "M" ),
		new( "SettingsMenu", "Settings", ControlGroup.Menus, "O" ),
		new( "MenuScrollUp", "Menu scroll up", ControlGroup.Menus, "MWHEELUP", Exclusive: "menu_scroll" ),
		new( "MenuScrollDown", "Menu scroll down", ControlGroup.Menus, "MWHEELDOWN", Exclusive: "menu_scroll" ),
		new( "CameraZoomIn", "Camera zoom in", ControlGroup.Menus, "=", "KP_PLUS", Exclusive: "camera_zoom" ),
		new( "CameraZoomOut", "Camera zoom out", ControlGroup.Menus, "-", "KP_MINUS", Exclusive: "camera_zoom" ),
		new( "ArrowUp", "Arcade: up", ControlGroup.Menus, "UPARROW", Exclusive: "arcade_ud" ),
		new( "ArrowDown", "Arcade: down", ControlGroup.Menus, "DOWNARROW", Exclusive: "arcade_ud" ),
		new( "ArrowLeft", "Arcade: left", ControlGroup.Menus, "LEFTARROW", Exclusive: "arcade_lr" ),
		new( "ArrowRight", "Arcade: right", ControlGroup.Menus, "RIGHTARROW", Exclusive: "arcade_lr" ),
		new( "Voice", "Push to talk", ControlGroup.Menus, null, Engine: true ),
		new( "Chat", "Chat", ControlGroup.Menus, "ENTER", Engine: true ),

		// Dev hotkeys (spawn buttons, raids, dev supply) — scenes pick these names on their buttons.
		new( "SpawnEnemy", "Spawn scav", ControlGroup.Dev, "K" ),
		// Mark 2026-12-28: "make it so O spawns a boneback where it spawns the scav in testscene1". O is also Settings: in a
		// scene with the dev spawner (EnemySpawnButton) the press spawns and Settings stays shut (Escape opens it).
		new( EnemySpawnButton.BonebackAction, "Spawn boneback", ControlGroup.Dev, "O" ),
		new( "SpawnAnimal", "Spawn animal", ControlGroup.Dev, "N" ),
		new( "SpawnEnemyCamp", "Spawn scav camp", ControlGroup.Dev, "I" ),
		new( "SpawnPlayer", "Waypoint recall", ControlGroup.Dev, "J" ),
		new( "SpawnPlayablePlayer", "Spawn test pawn", ControlGroup.Dev, "L" ),
		new( "SpawnBoss", "Spawn boss", ControlGroup.Dev, "H" ),
		new( "StartBaseRaid", "Start base raid", ControlGroup.Dev, "L" ),
		// Unbound (Mark 2026-12-16: "Dev supply shouldn't have a bound button"); bind it in Controls or use devSupplyOpen
		new( "DevSupply", "Dev supply", ControlGroup.Dev, null ),
		new( MirrorPlayerSystem.Action, "Mirror player (test scene)", ControlGroup.Dev, "B" ),
	};

	static Dictionary<string, ControlAction> _byName;
	static ControlAction[] _byNameTable;

	/// <summary>The action called <paramref name="name"/> (any case), or null for a name nobody declared.</summary>
	public static ControlAction Find( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) )
			return null;

		// Rebuilt for each table: a hotload gives a new one (rows renamed or added at the same count included).
		if ( _byName is null || !ReferenceEquals( _byNameTable, All ) )
		{
			var map = new Dictionary<string, ControlAction>( StringComparer.OrdinalIgnoreCase );
			foreach ( var action in All )
				map[action.Name] = action;
			_byName = map;
			_byNameTable = All;
		}

		return _byName.TryGetValue( name, out var found ) ? found : null;
	}

	public static string GroupTitle( ControlGroup group ) =>
		group switch
		{
			ControlGroup.Movement => "Movement",
			ControlGroup.Combat => "Combat",
			ControlGroup.Augments => "Augments",
			ControlGroup.Interact => "Interact",
			ControlGroup.Hotbar => "Hotbar",
			ControlGroup.Menus => "Menus",
			ControlGroup.Dev => "Dev",
			_ => group.ToString(),
		};
}
