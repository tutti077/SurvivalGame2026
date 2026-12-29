using Sandbox;

namespace Survival;

/// <summary>
/// The downed state's input gate (PlayerVitals.Downed.cs, Mark 2026-12-28: players at 0 health are "downed into a crawling
/// state"): while this machine's own player is downed or carried, every action but moving, looking, the menus and the
/// give-up hold reads as up - no attacks, guard, grapple, augments, building, tools, hotbar, interacting, jumping or
/// sprinting. While it carries someone, no attacks, grapple, augments or sprint (Use stays: it puts them down). Runs at the
/// start of every frame and fixed tick, right after <see cref="GameInputSystem"/>, so no component sees the press. The host
/// still refuses combat on its own side (<see cref="PlayerCombat.IsCombatActionLocked"/>).
/// </summary>
public sealed class DownedInputGate : GameObjectSystem
{
	/// <summary>Just after <see cref="GameInputSystem"/> (-100000), before every component.</summary>
	const int Order = -99000;

	/// <summary>The local pawn writes its flags every frame; older than this they are stale (the pawn is gone).</summary>
	const double FlagsFreshSeconds = 0.5;

	static readonly string[] WhileDowned =
	{
		"Attack1", "Attack2", "Feint", "Morph", "Shove", "Grapple", "GrappleRetract", "GrappleDetract", "Reload",
		"AugmentWheel", "Augment1", "Augment2", "Augment3", "Augment4", "Augment5", "Augment6",
		"Use", "HandHarvest", "Flashlight", "BuildSnapPrev", "BuildSnapNext", "BuildFineRotate", PlayerAnimation.EmoteWheelAction,
		"Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "Slot0", "SlotPrev", "SlotNext", "HotbarBank",
		"Jump", "Run",
	};

	static readonly string[] WhileCarrying =
	{
		"Attack1", "Attack2", "Feint", "Morph", "Shove", "Grapple",
		"AugmentWheel", "Augment1", "Augment2", "Augment3", "Augment4", "Augment5", "Augment6",
		"Run",
	};

	public DownedInputGate( Scene scene ) : base( scene )
	{
		Listen( Stage.StartFixedUpdate, Order, Gate, "DownedInputGateFixed" );
		Listen( Stage.StartUpdate, Order, Gate, "DownedInputGate" );
	}

	void Gate()
	{
		if ( Scene is null || Scene.IsEditor )
			return;
		if ( RealTime.GlobalNow - PlayerVitals.LocalFlagsAt > FlagsFreshSeconds )
			return;

		var list = PlayerVitals.LocalDowned ? WhileDowned : PlayerVitals.LocalCarrying ? WhileCarrying : null;
		if ( list is null )
			return;

		foreach ( var action in list )
			GameInput.Suppress( action );
	}
}
