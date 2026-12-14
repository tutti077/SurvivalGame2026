// Runs ON THE JOINED CLIENT (sbox-cli --connect <client pid> --call run_csharp {"path": this file}).
// Turns Parry training on, watches this client's own incoming-attack cue for 25 s, logs every cue change with the time,
// and presses block (GameInput.Simulate Attack2) the first time the parry window opens on each blow.
Survival.PlayerCombat me = null;
foreach ( var pc in Sandbox.Game.ActiveScene.GetAllComponents<Survival.PlayerCombat>() )
{
	if ( pc.GameObject.Network.IsOwner && !pc.GameObject.Tags.Has( "test_pawn" ) && pc.GameObject.Name.StartsWith( "Player" ) )
	{
		me = pc;
		break;
	}
}

if ( me is null )
	return "no local player pawn on this client";

var wasTraining = Survival.CombatControlSettings.ParryTraining;
Survival.CombatControlSettings.SetParryTraining( true );
var log = new System.Text.StringBuilder();
log.Append( $"client pawn {me.GameObject.Name} host={Networking.IsHost}; " );
var last = Survival.IncomingAttackCue.Plain;
var had = false;
var pressed = false;
var presses = 0;
var start = Time.NowDouble;
var controller = me.Components.Get<PlayerController>();
while ( Time.NowDouble - start < 25 && !cancellationToken.IsCancellationRequested )
{
	// Keep facing the nearest scav, like a player watching the opponent (the marker only shows a blow from the front).
	Survival.EntityCombat foe = null;
	var bestSq = float.MaxValue;
	foreach ( var f in Survival.EntityCombat.Fighters )
	{
		if ( f is null || !f.IsValid() )
			continue;
		var dSq = (f.GameObject.WorldPosition - me.GameObject.WorldPosition).LengthSquared;
		if ( dSq < bestSq )
		{
			bestSq = dSq;
			foe = f;
		}
	}

	if ( foe is not null && controller is not null )
	{
		var to = (foe.GameObject.WorldPosition - me.GameObject.WorldPosition).WithZ( 0f );
		if ( to.LengthSquared > 1f )
			controller.EyeAngles = new Angles( 0f, Rotation.LookAt( to.Normal ).Yaw(), 0f );
	}

	var has = me.TryGetIncomingAttack( out var side, out var cue );
	if ( has != had || (has && cue != last) )
	{
		log.Append( has ? $"{Time.NowDouble - start:0.000} {cue} side {side}; " : $"{Time.NowDouble - start:0.000} none; " );
		last = has ? cue : Survival.IncomingAttackCue.Plain;
		had = has;
		if ( !has )
			pressed = false;
	}

	if ( has && !pressed && (cue & Survival.IncomingAttackCue.ParryWindow) != 0 )
	{
		if ( presses == 0 )
		{
			// The real viewport, arrow included: one frame of the yellow window before the press.
			ConsoleSystem.Run( "screenshot" );
			await GameTask.Yield();
		}

		// The console dev command a person could type: hold block 0.4 s with the guard aimed at the arrow's side.
		ConsoleSystem.Run( $"block 0.4 {(side == 0 ? "L" : side == 1 ? "R" : "U")}" );
		pressed = true;
		presses++;
		log.Append( $"{Time.NowDouble - start:0.000} PRESS block; " );
	}

	await GameTask.Yield();
}

Survival.CombatControlSettings.SetParryTraining( wasTraining );
return $"presses {presses}: {log}";
