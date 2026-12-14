using System;
using System.Collections.Generic;

namespace Survival;

/// <summary>What a key cap on a hint line shows: a bound action (its first key, <see cref="GameInput.KeyLabel"/>), a fixed cap
/// for an input that is not a bindable action (the mouse wheel, the mouse itself, Escape), or plain text between caps.</summary>
public enum HintKeyKind
{
	Action,
	Literal,
	Separator,
}

public readonly record struct HintKey( HintKeyKind Kind, string Value );

/// <summary>One row of a hint card: key caps (may be none), then a short line of text.</summary>
public sealed record HintLine( HintKey[] Keys, string Text );

/// <summary>A card as the HUD draws it: built at show time, so it always names the keys bound right now.</summary>
public sealed class HintCard
{
	public string Id { get; init; }
	public string Title { get; init; }
	/// <summary>"Tip 2 of 5" on the getting-started cards, empty on the tool cards.</summary>
	public string Counter { get; init; } = "";
	public List<HintLine> Lines { get; } = new();
}

/// <summary>The input action names the cards read, taken from the pawn's own components (prefab values win over defaults).</summary>
public struct HintActions
{
	public string GrappleFire;
	public string GrappleIn;
	public string GrappleOut;
	public string Jump;
	public string Attack;
	public string Block;
	public string Shove;
	public string BuildMenu;
	public string BuildPlace;
	public string BuildSnapPrev;
	public string BuildSnapNext;
	public string HandHarvest;

	public static HintActions Defaults => new()
	{
		GrappleFire = "Grapple",
		GrappleIn = GrappleControlSchemeStore.RetractAction,
		GrappleOut = GrappleControlSchemeStore.DetractAction,
		Jump = "Jump",
		Attack = "Attack1",
		Block = "Attack2",
		Shove = "Shove",
		BuildMenu = "Attack2",
		BuildPlace = "Attack1",
		BuildSnapPrev = "BuildSnapPrev",
		BuildSnapNext = "BuildSnapNext",
		HandHarvest = "HandHarvest",
	};
}

/// <summary>
/// Every hint card's id and text (sheet rows 138 / 229, Mark 2026-12-14). Tool cards show the first time that tool is out;
/// the getting-started tips run one after another once the player first leaves the stasis pod. Every control named here
/// is the one the input code reads (<see cref="ControlActions"/>, the component's action property) - change a control
/// there and change its line here.
/// </summary>
public static class GameHintCatalog
{
	public const string Grapple = "tool.grapple";
	public const string Melee = "tool.melee";
	public const string Bow = "tool.bow";
	public const string BuildHammer = "tool.build";

	/// <summary>Seen once the pod-exit tips have started: a respawn or a reconnect carries on with the unseen ones.</summary>
	public const string StartBegun = "start.begun";

	/// <summary>The getting-started tips, in the order they show.</summary>
	public static readonly string[] StartTips = { "start.move", "start.gather", "start.bag", "start.hotbar", "start.map" };

	/// <summary><c>hints_show</c> names.</summary>
	public static readonly string[] TriggerNames = { "grapple", "melee", "bow", "build", "start" };

	public static bool IsKnownTrigger( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) )
			return false;

		foreach ( var known in TriggerNames )
		{
			if ( string.Equals( known, name.Trim(), StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	/// <summary>The card id a <c>hints_show</c> name stands for (start = the first tip).</summary>
	public static string IdForTrigger( string name ) =>
		name?.Trim().ToLowerInvariant() switch
		{
			"grapple" => Grapple,
			"melee" => Melee,
			"bow" => Bow,
			"build" => BuildHammer,
			"start" => StartTips[0],
			_ => null,
		};

	public static bool IsStartTip( string id ) => Array.IndexOf( StartTips, id ) >= 0;

	static HintKey A( string action ) => new( HintKeyKind.Action, action );
	static HintKey L( string literal ) => new( HintKeyKind.Literal, literal );
	static HintKey S( string text ) => new( HintKeyKind.Separator, text );

	static void Add( HintCard card, string text, params HintKey[] keys ) => card.Lines.Add( new HintLine( keys, text ) );

	/// <summary>The card for <paramref name="id"/> with the keys bound now, or null for an unknown id.</summary>
	public static HintCard Build( string id, in HintActions actions )
	{
		switch ( id )
		{
			case Grapple:
				return BuildGrapple( actions );
			case Melee:
				return BuildMelee( actions );
			case Bow:
				return BuildBow( actions );
			case BuildHammer:
				return BuildHammerCard( actions );
		}

		var tip = Array.IndexOf( StartTips, id );
		return tip >= 0 ? BuildStartTip( tip, actions ) : null;
	}

	// PlayerMovement.Grapple.cs: PollToggleInput (fire / let go on the same press), PollLengthHoldState (reel in / pay out
	// held), PollAutoReelInput (Settings > Controls > Options: Scroll / Double tap / Off); PlayerMovement.LedgeGrab.cs: Jump on
	// the rope vaults onto a ledge, Pro scheme only (Training Wheels puts reel in on Jump).
	static HintCard BuildGrapple( in HintActions a )
	{
		var card = new HintCard { Id = Grapple, Title = "Grapple hook" };
		Add( card, "Fire the hook where you aim. Press again to let go.", A( a.GrappleFire ) );
		Add( card, "Hold to reel in.", A( a.GrappleIn ) );
		Add( card, "Hold to let out rope.", A( a.GrappleOut ) );

		switch ( CombatControlSettings.GrappleAutoReel )
		{
			case GrappleAutoReelMode.Scroll:
				Add( card, "Scroll right after firing to reel in by itself.", L( "Wheel" ) );
				break;
			case GrappleAutoReelMode.DoubleTap:
				Add( card, "Double tap to reel in by itself.", A( a.GrappleIn ) );
				break;
		}

		if ( !GrappleControlSchemeStore.IsTrainingWheels )
			Add( card, "On the rope, jump to climb onto a ledge.", A( a.Jump ) );

		return card;
	}

	// PlayerCombat.cs: the swing side follows the mouse (ClassifyLiveSwingFrame: left, right, up = overhead); Attack1 swings,
	// held past the heavy windup it is a heavy that strikes on release; Attack2 held is the guard, which must take the side
	// of the incoming swing; Feint during a windup cancels it; PlayerCombat.Shove.cs: the punch.
	static HintCard BuildMelee( in HintActions a )
	{
		var card = new HintCard { Id = Melee, Title = "Melee combat" };
		Add( card, "Move the mouse left, right or up to pick the side you swing from.", L( "Mouse" ) );
		Add( card, "Click to swing. Hold, then let go, for a heavy hit.", A( a.Attack ) );
		Add( card, "Hold to block. Block on the side the hit comes from.", A( a.Block ) );
		Add( card, "During a wind-up: cancel the swing (feint).", A( PlayerCombat.FeintAction ) );
		Add( card, "Punch up close. It breaks a guard.", A( a.Shove ) );
		return card;
	}

	// PlayerCombat.Ranged.cs: Attack1 held draws, release looses; Attack2 held aims in (ADS camera pull-in), its press or
	// release mid-draw cancels; the draw is power first, then accuracy; ammo is read from the bag and the hotbar.
	static HintCard BuildBow( in HintActions a )
	{
		var card = new HintCard { Id = Bow, Title = "Bow" };
		Add( card, "Hold to draw, let go to shoot.", A( a.Attack ) );
		Add( card, "Hold to aim in. Press it while drawing to cancel the shot.", A( a.Block ) );
		Add( card, "A longer draw hits harder first, then aims tighter." );
		Add( card, "Arrows come from your bag and hotbar." );
		return card;
	}

	// ToolBuildHammer.cs: PollBuildMenuInput (OpenMenuAction tap = picker, held on a piece = demolish), PollHammerInput
	// (PlaceAction on release, wheel rotates, BuildFineRotate for the fine step, snap prev / next).
	static HintCard BuildHammerCard( in HintActions a )
	{
		var card = new HintCard { Id = BuildHammer, Title = "Build hammer" };
		Add( card, "Tap to open the build menu and pick a piece.", A( a.BuildMenu ) );
		Add( card, "Place the piece.", A( a.BuildPlace ) );
		Add( card, $"Rotate the piece. Hold {GameInput.KeyLabel( "BuildFineRotate" )} for small steps.", L( "Wheel" ) );
		Add( card, "Change which corner snaps on.", A( a.BuildSnapPrev ), A( a.BuildSnapNext ) );
		Add( card, "Hold on a built piece to take it down.", A( a.BuildMenu ) );
		return card;
	}

	static HintCard BuildStartTip( int index, in HintActions a )
	{
		var card = new HintCard
		{
			Id = StartTips[index],
			Title = "Getting started",
			Counter = $"Tip {index + 1} of {StartTips.Length}",
		};

		switch ( index )
		{
			case 0:
				Add( card, "Move.", A( "Forward" ), A( "Left" ), A( "Backward" ), A( "Right" ) );
				Add( card, "Sprint.", A( "Run" ) );
				Add( card, "Jump.", A( a.Jump ) );
				Add( card, "Crouch and sneak.", A( "Duck" ) );
				break;
			case 1:
				Add( card, "Pick up the twigs, stones and plants you look at.", A( a.HandHarvest ) );
				Add( card, "Open doors and chests, use beds and stations.", A( "Use" ) );
				break;
			case 2:
				Add( card, "Tap for your bag and gear.", A( "InventoryMenu" ) );
				Add( card, "The tabs along the top hold crafting, quests and more." );
				break;
			case 3:
				Add( card, "Pick a hotbar slot. Press it again to put the item away.", A( "Slot1" ), S( "to" ), A( "Slot0" ) );
				Add( card, "Swap to your second hotbar row.", A( "HotbarBank" ) );
				break;
			default:
				Add( card, "Open the map.", A( "MapMenu" ) );
				Add( card, "Settings: change your keys or turn these tips off.", A( "SettingsMenu" ), L( "Esc" ) );
				break;
		}

		return card;
	}

	/// <summary>Seconds a card stays up: long enough to read (about 3.5 words a second) plus a beat.</summary>
	public static float ShowSecondsFor( HintCard card )
	{
		var words = 0;
		foreach ( var line in card.Lines )
		{
			var text = line.Text ?? "";
			var inWord = false;
			for ( var i = 0; i < text.Length; i++ )
			{
				var space = char.IsWhiteSpace( text[i] );
				if ( !space && !inWord )
					words++;
				inWord = !space;
			}

			// A key cap is read like a word.
			words += line.Keys?.Length ?? 0;
		}

		return Math.Clamp( 3f + words * 0.3f, 6f, 16f );
	}
}
