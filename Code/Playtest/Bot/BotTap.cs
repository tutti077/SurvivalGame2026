#nullable disable
using Sandbox;

namespace Survival;

/// <summary>
/// Host game events for the playtest bot's telemetry (<see cref="BotTelemetry"/>), the way <see cref="DuelTap"/> feeds the duel
/// recorder: <see cref="PlaytestLog"/>'s hooks already run once per real event (health lost, a death, a creature hurt or killed, a
/// guard taking a swing, a craft, a build, items gained), so they forward here first, whether or not the playtest log itself is
/// writing. Nothing is done unless a bot run is going (<see cref="Active"/> is null otherwise), and only events that touch the
/// bot's own pawn are passed on. This is what gives the report the real damage source and death cause (Mark 2027-01-01: "you
/// definitely need to be logging as much information from these runs as you possibly can").
/// </summary>
static class BotTap
{
	/// <summary>The bot run that is going, or null.</summary>
	internal static BotRun Active { get; set; }

	static bool IsBot( BotRun run, GameObject go ) =>
		go is not null && go.IsValid() && run.Body.Pawn is { } pawn && pawn.IsValid() && BotWorld.IsUnder( go, pawn );

	static bool IsBot( BotRun run, Component c ) => c is not null && c.IsValid() && IsBot( run, c.GameObject );

	/// <summary>A player pawn lost health (<see cref="VitalsAuthority.TryApplyDeltas"/>).</summary>
	internal static void PlayerDamaged( PlayerVitals vitals, Component source, float removed, float hpAfter, float hpMax )
	{
		if ( Active is { } run && IsBot( run, vitals ) )
			run.Telemetry.Damaged( source, removed, hpAfter, hpMax );
	}

	/// <summary>A player pawn died for good (not downed): <see cref="VitalsAuthority.TryApplyDeltas"/> or the downed state ending.</summary>
	internal static void PlayerDied( PlayerVitals vitals )
	{
		if ( Active is { } run && IsBot( run, vitals ) )
			run.Telemetry.Died();
	}

	/// <summary>A creature lost health (<see cref="EntityVitals.ApplyDamage"/>): only the bot's own hits are counted.</summary>
	internal static void EntityDamaged( EntityVitals victim, Component attacker, float dealt )
	{
		if ( Active is { } run && victim is not null && victim.IsValid() && IsBot( run, attacker ) )
			run.Telemetry.HitLanded( victim, dealt );
	}

	/// <summary>A creature died (<see cref="EntityVitals.ApplyDamage"/>): the bot's kills.</summary>
	internal static void EntityKilled( EntityVitals victim, Component attacker )
	{
		if ( Active is { } run && victim is not null && victim.IsValid() && IsBot( run, attacker ) )
			run.Telemetry.Killed( victim );
	}

	/// <summary>A guard took a swing (<see cref="PlayerCombat"/> block outcome): the bot blocked one, or one of its swings was blocked.</summary>
	internal static void Blocked( PlayerCombat defender, Component attacker, in MeleeBlockOutcome outcome )
	{
		if ( Active is not { } run || defender is null || !defender.IsValid() )
			return;

		if ( IsBot( run, defender ) )
			run.Telemetry.BlockedIncoming( attacker, outcome.WasChambered );
		else if ( IsBot( run, attacker ) )
			run.Telemetry.SwingBlocked( defender.GameObject );
	}

	/// <summary>A recipe produced its output (<see cref="PlayerCrafting"/>).</summary>
	internal static void Crafted( GameObject playerRoot, string recipeId, int amount )
	{
		if ( Active is { } run && IsBot( run, playerRoot ) )
			run.Telemetry.Crafted( recipeId, amount );
	}

	/// <summary>A piece stood (<see cref="BuildAuthority"/>, a vehicle stage).</summary>
	internal static void Built( GameObject playerRoot, string pieceId )
	{
		if ( Active is { } run && IsBot( run, playerRoot ) )
			run.Telemetry.Built( pieceId );
	}

	/// <summary>Items entered the pawn's inventory (<see cref="PlayerInventory"/>), with the ambient source (pickup, harvest, chop ...).</summary>
	internal static void Gained( GameObject playerRoot, string resourceId, int amount, string source )
	{
		if ( Active is { } run && IsBot( run, playerRoot ) )
			run.Telemetry.Gained( resourceId, amount, source );
	}
}
