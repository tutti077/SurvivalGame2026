// Host: make sure a CombatAuthority exists (testscene1 has none; combat_test brings a temporary one), then log the joined
// client's pawn's guard as the host sees it, its health, and the parry events, for 25 s.
if ( Survival.CombatAuthority.Instance is null || !Survival.CombatAuthority.Instance.IsValid() )
{
	var auth = Sandbox.Game.ActiveScene.CreateObject();
	auth.Name = "TempCombatAuthority (P6 client test)";
	auth.Components.Create<Survival.CombatAuthority>();
}

Survival.PlayerCombat client = null;
foreach ( var pc in Sandbox.Game.ActiveScene.GetAllComponents<Survival.PlayerCombat>() )
	if ( pc.GameObject.Name.StartsWith( "Player" ) && pc.GameObject.Network.Owner is { } o && o != Connection.Local )
		client = pc;

if ( client is null )
	return "no client pawn";

var vitals = client.Components.Get<Survival.PlayerVitals>();
var log = new System.Text.StringBuilder();
var start = Time.NowDouble;
var wasUp = false;
var hp = vitals.CurrentHealth;
while ( Time.NowDouble - start < 25 && !cancellationToken.IsCancellationRequested )
{
	var up = client.IsAuthoritativeMeleeBlocking;
	if ( up != wasUp )
	{
		log.Append( $"{Time.NowDouble - start:0.000} guard {(up ? "UP" : "down")}{(up ? $" (start {client.ServerBlockStartedAtSandbox - Time.NowDouble:0.000})" : "")}; " );
		wasUp = up;
	}

	if ( vitals.CurrentHealth < hp - 0.01f )
	{
		log.Append( $"{Time.NowDouble - start:0.000} HIT -{hp - vitals.CurrentHealth:0}; " );
		hp = vitals.CurrentHealth;
	}

	await GameTask.Yield();
}

return log.ToString();
