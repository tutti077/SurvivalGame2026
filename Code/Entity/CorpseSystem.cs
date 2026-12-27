using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Killed bodies (Mark 2026-12-27, after a playtest where his friend found combat hard to read and kills felt flat:
/// "Instead of making the opponent disappear when you kill them can you apply ragdoll? Let bodies disappear after 60s, add a
/// command to delete them &amp; a dev tool entry"). The host hands every body here at death - a feral or robot lying limp
/// (<see cref="EntityRagdoll.HostBecomeCorpse"/>), an animal in its death pose (<c>AnimalBrain.HostBecomeCorpse</c>) - and
/// destroys it <see cref="BodySeconds"/> later. Past <see cref="MaxBodies"/> the oldest goes first, so a big fight never
/// leaves more limp bodies than the host can carry (each one is a ragdoll of sleeping bones the host streams).
/// <para>
/// Clear them all: console <c>bodies_clear</c>, or Settings &gt; Dev tools &gt; Clear dead bodies. Anyone may ask; the
/// host does it.
/// </para>
/// </summary>
public sealed class CorpseSystem : GameObjectSystem
{
	/// <summary>How long a killed body lies there (Mark: "Let bodies disappear after 60s").</summary>
	public const float BodySeconds = 60f;

	/// <summary>Never more bodies than this at once: a new one past it removes the oldest.</summary>
	public const int MaxBodies = 12;

	const float TickSeconds = 0.5f;

	readonly List<(GameObject Body, double Since)> _bodies = new();
	double _nextTickAt;

	public CorpseSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 20, Tick, "CorpseSystem" );
	}

	public static CorpseSystem Get( Scene scene ) => scene is null || !scene.IsValid() ? null : scene.GetSystem<CorpseSystem>();

	static bool IsHost => !Networking.IsActive || Networking.IsHost;

	/// <summary>Host: bodies lying in this scene now.</summary>
	public int Count
	{
		get
		{
			Prune();
			return _bodies.Count;
		}
	}

	/// <summary>Host, at a death: <paramref name="body"/> (the creature's root) lies here for <see cref="BodySeconds"/>.</summary>
	public static void HostAdd( GameObject body )
	{
		if ( body is null || !body.IsValid() || !IsHost )
			return;

		var system = Get( body.Scene );
		if ( system is null )
		{
			body.Destroy();
			return;
		}

		system.Add( body );
	}

	void Add( GameObject body )
	{
		Prune();
		foreach ( var entry in _bodies )
		{
			if ( entry.Body == body )
				return;
		}

		_bodies.Add( (body, Time.NowDouble) );
		while ( _bodies.Count > MaxBodies )
		{
			var oldest = _bodies[0].Body;
			_bodies.RemoveAt( 0 );
			oldest.Destroy();
		}
	}

	void Prune() => _bodies.RemoveAll( e => e.Body is null || !e.Body.IsValid() );

	void Tick()
	{
		if ( _bodies.Count == 0 )
			return;

		var now = Time.NowDouble;
		if ( now < _nextTickAt )
			return;
		_nextTickAt = now + TickSeconds;

		// A client never owns a body (the host's destroy reaches it); a list here can only be stale.
		if ( !IsHost )
		{
			_bodies.Clear();
			return;
		}

		for ( var i = _bodies.Count - 1; i >= 0; i-- )
		{
			var (body, since) = _bodies[i];
			if ( body is null || !body.IsValid() )
			{
				_bodies.RemoveAt( i );
				continue;
			}

			if ( now - since < BodySeconds )
				continue;
			_bodies.RemoveAt( i );
			body.Destroy();
		}
	}

	/// <summary>Host: remove every body now; returns how many went.</summary>
	public int HostClearAll()
	{
		var count = 0;
		foreach ( var (body, _) in _bodies )
		{
			if ( body is null || !body.IsValid() )
				continue;
			body.Destroy();
			count++;
		}

		_bodies.Clear();
		return count;
	}

	/// <summary>Anyone (the console, the Dev tools button): the host clears every body.</summary>
	public static void RequestClearAll()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			RpcHostClearAll();
			return;
		}

		HostClearAllNow( "host" );
	}

	[Rpc.Host( NetFlags.Reliable )]
	static void RpcHostClearAll()
	{
		if ( !Networking.IsHost )
			return;
		HostClearAllNow( Rpc.Caller?.DisplayName ?? "a client" );
	}

	static void HostClearAllNow( string askedBy )
	{
		var count = Get( Sandbox.Game.ActiveScene )?.HostClearAll() ?? 0;
		Log.Info( $"[Corpses] cleared {count} dead {(count == 1 ? "body" : "bodies")} (asked by {askedBy})." );
	}

	/// <summary><c>bodies_clear</c>: the host removes every killed body now (they also go by themselves after 60 s).</summary>
	[ConCmd( "bodies_clear" )]
	public static void ConCmdClear() => RequestClearAll();

	/// <summary><c>bodies</c>: how many killed bodies lie in the world (host).</summary>
	[ConCmd( "bodies" )]
	public static void ConCmdCount()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Info( "[Corpses] bodies: the host keeps the list (run it there)." );
			return;
		}

		var count = Get( Sandbox.Game.ActiveScene )?.Count ?? 0;
		Log.Info( $"[Corpses] {count} dead {(count == 1 ? "body" : "bodies")} lying (each goes {BodySeconds:0} s after the kill, at most {MaxBodies} at once)." );
	}
}
