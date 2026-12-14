// Host: put the joined client's pawn 25 m from the host's pawn and the nearest live scav 1.4 m in front of it, facing it,
// so the scav fights the client (its swings run on the host and reach the client like any PvE fight).
Survival.PlayerCombat client = null, host = null;
foreach ( var pc in Sandbox.Game.ActiveScene.GetAllComponents<Survival.PlayerCombat>() )
{
	if ( !pc.GameObject.Name.StartsWith( "Player" ) )
		continue;
	if ( pc.GameObject.Network.Owner is { } owner && owner != Connection.Local )
		client = pc;
	else
		host = pc;
}

if ( client is null || host is null )
	return "need a host and a client pawn";

Survival.EntityCombat scav = null;
var best = float.MaxValue;
foreach ( var f in Survival.EntityCombat.Fighters )
{
	if ( f is null || !f.IsValid() )
		continue;
	var d = (f.GameObject.WorldPosition - host.GameObject.WorldPosition).Length;
	if ( d < best )
	{
		best = d;
		scav = f;
	}
}

var at = host.GameObject.WorldPosition + new Vector3( 0f, 1000f, 0f );
var facing = Rotation.FromYaw( 0f );
client.Components.Get<Survival.PlayerVitals>()?.HostArenaRestoreAndTeleport( at, facing );
var scavAt = at + facing.Forward * 56f;
GameObject scavGo;
if ( scav is null )
	scavGo = Survival.EnemySpawnButton.HostSpawn( Sandbox.Game.ActiveScene, "prefabs/entity/scavT1.prefab", Survival.EnemyType.Scav, 1, scavAt, Rotation.FromYaw( 180f ) );
else
{
	scavGo = scav.GameObject;
	scavGo.WorldPosition = scavAt;
	scavGo.WorldRotation = Rotation.FromYaw( 180f );
}

var brain = scavGo?.Components.Get<Survival.EntityBrain>();
brain?.HostProvoke( client.GameObject );
return $"client {client.GameObject.Name} at {at}, scav {scavGo?.Name} at {scavAt}, chasing {brain?.ChaseTarget?.Name ?? "nobody"}";
