using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// One shared pool for short-lived LOCAL objects (never networked, never saved) that are spawned and thrown away often:
/// instead of a new <see cref="GameObject"/> with its components every time, a finished one is switched off and kept,
/// and the next spawn of the same kind switches it back on. One pool per scene (a <see cref="GameObjectSystem"/>), so it
/// goes with its scene and never holds objects of another.
/// <para><b>Contract.</b> A kind is a string key. <see cref="Take"/> hands back a DISABLED object parented to the scene,
/// flagged <c>NotSaved | NotNetworked</c>, <see cref="NetworkMode.Never"/> - reused, or new from the kind's
/// <c>create</c> (which builds the object disabled with every component the kind needs). The caller sets the transform
/// and its per-use values, then enables it. When the use is over, <see cref="ReturnOrDestroy"/> switches it off, runs the
/// kind's <c>reset</c> (which must clear EVERY per-use field: callbacks, timers, flags, buffers - a component's
/// <c>OnStart</c> runs once per lifetime, so nothing may rely on it running again) and keeps it, or destroys it when the
/// kind already keeps <c>maxIdle</c>. An object the pool never made is simply destroyed there, so a shared component
/// (<see cref="ChopDebris"/> on a tree's crown pieces) can always call it.</para>
/// <para>Pooled now: <c>rock_debris</c> (<see cref="MineableRock"/> hit chips and section bursts) and <c>arrow_trail</c>
/// (<see cref="ArrowFlightTrail"/>). Networked objects are never pooled here: their network identity cannot be reused.
/// <c>pool_stats [reset]</c> prints the counters.</para>
/// </summary>
public sealed class LocalObjectPool : GameObjectSystem
{
	sealed class Kind
	{
		public readonly Stack<GameObject> Idle = new();
		public int MaxIdle;
		public Action<GameObject> Reset;
		/// <summary>Built new by the kind's create.</summary>
		public int Created;
		/// <summary>Handed out again from the idle stack.</summary>
		public int Reused;
		/// <summary>Taken and not handed back yet (one destroyed some other way, a scene unload, stays counted).</summary>
		public int Out;
		/// <summary>Handed back and kept.</summary>
		public int Kept;
		/// <summary>Handed back while the kind already kept <see cref="MaxIdle"/>: destroyed.</summary>
		public int Dropped;
		/// <summary>Found destroyed on the idle stack (something else destroyed a parked object).</summary>
		public int Lost;
	}

	readonly Dictionary<string, Kind> _kinds = new( StringComparer.Ordinal );

	public LocalObjectPool( Scene scene ) : base( scene )
	{
	}

	/// <summary>The scene's pool; null without a valid scene.</summary>
	public static LocalObjectPool For( Scene scene ) =>
		scene is not null && scene.IsValid() ? scene.GetSystem<LocalObjectPool>() : null;

	/// <summary>
	/// A disabled object of kind <paramref name="key"/> parented to <paramref name="scene"/>: reused when one is parked,
	/// else built by <paramref name="create"/>. <paramref name="maxIdle"/> and <paramref name="reset"/> belong to the kind
	/// (the first call's values hold for the scene). Null without a valid scene or when <paramref name="create"/> fails.
	/// </summary>
	public static GameObject Take( Scene scene, string key, int maxIdle, Func<GameObject> create, Action<GameObject> reset )
	{
		var pool = For( scene );
		if ( pool is null || string.IsNullOrEmpty( key ) || create is null )
			return null;
		return pool.TakeFrom( pool.KindFor( key, maxIdle, reset ), key, create );
	}

	/// <summary>The use is over: a pool member is reset and parked (or destroyed past its kind's cap); anything else is destroyed.</summary>
	public static void ReturnOrDestroy( GameObject go )
	{
		if ( go is null || !go.IsValid() )
			return;

		var member = go.Components.Get<LocalPoolMember>( FindMode.EverythingInSelf );
		if ( member is null )
		{
			go.Destroy();
			return;
		}
		if ( member.Parked )
			return;   // handed back twice: already parked

		var pool = For( go.Scene );
		if ( pool is null || !pool._kinds.TryGetValue( member.Key, out var kind ) )
		{
			go.Destroy();
			return;
		}
		pool.Park( kind, go, member );
	}

	Kind KindFor( string key, int maxIdle, Action<GameObject> reset )
	{
		if ( !_kinds.TryGetValue( key, out var kind ) )
		{
			kind = new Kind { MaxIdle = Math.Max( 0, maxIdle ), Reset = reset };
			_kinds[key] = kind;
		}
		return kind;
	}

	GameObject TakeFrom( Kind kind, string key, Func<GameObject> create )
	{
		while ( kind.Idle.Count > 0 )
		{
			var parked = kind.Idle.Pop();
			if ( parked is null || !parked.IsValid() )
			{
				kind.Lost++;
				continue;
			}
			var member = parked.Components.Get<LocalPoolMember>( FindMode.EverythingInSelf );
			if ( member is null )
			{
				kind.Lost++;
				parked.Destroy();
				continue;
			}
			member.Parked = false;
			kind.Reused++;
			kind.Out++;
			return parked;
		}

		var go = create();
		if ( go is null || !go.IsValid() )
			return null;
		go.Enabled = false;
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.Parent = Scene;
		var mark = go.Components.Create<LocalPoolMember>();
		mark.Key = key;
		kind.Created++;
		kind.Out++;
		return go;
	}

	void Park( Kind kind, GameObject go, LocalPoolMember member )
	{
		kind.Out = Math.Max( 0, kind.Out - 1 );
		if ( kind.Idle.Count >= kind.MaxIdle )
		{
			kind.Dropped++;
			go.Destroy();
			return;
		}

		go.Enabled = false;
		if ( go.Parent != Scene )
			go.Parent = Scene;
		kind.Reset?.Invoke( go );
		member.Parked = true;
		kind.Idle.Push( go );
		kind.Kept++;
	}

	/// <summary>
	/// <c>pool_stats</c>: per kind - parked / cap, out now, built, reused (and the share of takes that were reuses),
	/// handed back and kept, dropped past the cap, lost. <c>pool_stats reset</c> zeroes the counters (parked objects stay).
	/// </summary>
	[ConCmd( "pool_stats" )]
	public static void ConCmdPoolStats( string arg = "" )
	{
		var pool = For( Sandbox.Game.ActiveScene );
		if ( pool is null )
		{
			Log.Warning( "[Pool] No active scene." );
			return;
		}

		if ( string.Equals( arg, "reset", StringComparison.OrdinalIgnoreCase ) )
		{
			foreach ( var kind in pool._kinds.Values )
			{
				kind.Created = kind.Reused = kind.Kept = kind.Dropped = kind.Lost = 0;
				kind.Out = 0;
			}
			Log.Info( "[Pool] counters reset (parked objects kept)." );
			return;
		}

		if ( pool._kinds.Count == 0 )
		{
			Log.Info( "[Pool] nothing pooled yet in this scene (mine a rock or loose an arrow)." );
			return;
		}

		foreach ( var entry in pool._kinds.OrderBy( k => k.Key, StringComparer.Ordinal ) )
		{
			var key = entry.Key;
			var kind = entry.Value;
			var takes = kind.Created + kind.Reused;
			var reuse = takes > 0 ? 100f * kind.Reused / takes : 0f;
			Log.Info( $"[Pool] {key}: parked {kind.Idle.Count}/{kind.MaxIdle}, out {kind.Out}, built {kind.Created}, reused {kind.Reused} ({reuse:0}% of takes), kept {kind.Kept}, dropped {kind.Dropped}, lost {kind.Lost}" );
		}
	}
}

/// <summary>
/// Marks an object as a <see cref="LocalObjectPool"/> member of one kind, so <see cref="LocalObjectPool.ReturnOrDestroy"/>
/// knows to park it. Added by the pool when it builds the object; nothing else adds or reads it.
/// </summary>
[Title( "Local Pool Member" )]
public sealed class LocalPoolMember : Component
{
	public string Key { get; set; }
	/// <summary>Switched off on the idle stack, waiting for the next take.</summary>
	public bool Parked { get; set; }
}
