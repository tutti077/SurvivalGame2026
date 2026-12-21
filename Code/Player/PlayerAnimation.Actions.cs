using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// One-off action clips on the player body (Mark 2026-12-21: "When a player drops something into the world maybe we have
/// their arm like reach out and it just kinda appears on the ground ... Need a bunch of them"; he approved the samples):
/// drop an item, pick up / harvest by hand at three heights, reach for a door, lever or button, craft. The machine that
/// commits the act (host, or the owner for owner-side acts) calls <see cref="PlayAction"/>; it is broadcast, cosmetic only,
/// and each peer shows it for the clip's length. Upper-body clips (the graph's <c>upper</c> one-offs) play over whatever
/// the legs do; <c>harvest_low</c> bends the knees, so it takes the whole body (<c>body</c>) while the pawn stands still
/// and falls back to the waist-height reach while it moves.
/// </summary>
public partial class PlayerAnimation
{
	/// <summary>Each action clip's length in seconds (player_clip_tables.py), so a peer knows when it is over.</summary>
	static readonly Dictionary<string, float> ActionSeconds = new( StringComparer.Ordinal )
	{
		["drop_item"] = 0.55f,
		["harvest_low"] = 0.62f,
		["harvest_mid"] = 0.62f,
		["harvest_high"] = 0.62f,
		["use_reach"] = 0.52f,
		["craft_loop"] = 1.2f,
	};

	/// <summary>Clips that take the whole body (legs too) while the pawn stands still.</summary>
	static readonly HashSet<string> ActionBodyClips = new( StringComparer.Ordinal ) { "harvest_low" };

	/// <summary>A reach at most this far over the feet is a ground pickup (bend over), at most this a waist one, above that
	/// an eye-level one (metres).</summary>
	const float ActionLowReachMeters = 0.6f;
	const float ActionMidReachMeters = 1.3f;

	string _actionClip;
	double _actionEndsAt;

	/// <summary>Which harvest clip fits something at <paramref name="worldZ"/> for this pawn: bend over for the ground,
	/// lean a little at the waist, stand up straight and reach at eye level.</summary>
	internal string HarvestClipFor( float worldZ )
	{
		var above = (worldZ - GameObject.WorldPosition.z) / TerrainWorldUnits.MetersToEngine( 1f );
		return above <= ActionLowReachMeters ? "harvest_low" : above <= ActionMidReachMeters ? "harvest_mid" : "harvest_high";
	}

	/// <summary>
	/// Show the action <paramref name="clip"/> on this pawn on every peer (cosmetic). Call it on the machine that commits the
	/// act. <paramref name="seconds"/> &lt;= 0 plays the clip once.
	/// </summary>
	public void PlayAction( string clip, float seconds = 0f )
	{
		if ( string.IsNullOrEmpty( clip ) || !GameObject.IsValid() )
			return;

		if ( GameObject.Network is { Active: true } )
			RpcBroadcastAction( clip, seconds );
		else
			ApplyActionLocally( clip, seconds );
	}

	[Rpc.Broadcast( NetFlags.Reliable )]
	void RpcBroadcastAction( string clip, float seconds ) => ApplyActionLocally( clip, seconds );

	void ApplyActionLocally( string clip, float seconds )
	{
		if ( !ActionSeconds.TryGetValue( clip, out var length ) )
			return;

		_actionClip = clip;
		_actionEndsAt = Time.NowDouble + Math.Clamp( seconds > 0f ? seconds : length, 0.1f, 10f );
		// a clip already showing restarts: the selector has to leave it for a frame (OwnActionUpper)
		_actionRestart = true;
	}

	bool _actionRestart;

	/// <summary>The action showing this frame, or null.</summary>
	string OwnActionShown()
	{
		if ( _actionClip is null )
			return null;
		if ( Time.NowDouble >= _actionEndsAt || IsHitReactionActive )
		{
			_actionClip = null;
			return null;
		}

		return _actionClip;
	}

	/// <summary><c>player_action</c>: plays an action clip on your own pawn (every peer sees it), to look at it in play.</summary>
	[ConCmd( "player_action", Help = "Play an action clip on your pawn: drop_item, harvest_low, harvest_mid, harvest_high, use_reach, craft_loop. No argument lists them." )]
	public static void PlayActionCommand( string clip = "" )
	{
		if ( string.IsNullOrWhiteSpace( clip ) || !ActionSeconds.ContainsKey( clip.Trim() ) )
		{
			Log.Info( $"[PlayerAction] clips: {string.Join( ", ", ActionSeconds.Keys )}" );
			return;
		}

		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;
		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is not null && vitals.IsLocalInputOwnedPawn() )
			{
				vitals.Components.Get<PlayerAnimation>()?.PlayAction( clip.Trim() );
				return;
			}
		}
	}

	/// <summary>The graph's <c>body</c> value for an action that takes the whole body (standing still, on the ground, no
	/// other whole-body clip), else 0.</summary>
	int OwnActionBody( bool grounded, int bodyClip, float speedMetersPerSecond )
	{
		var action = OwnActionShown();
		if ( action is null || !ActionBodyClips.Contains( action ) || !grounded || bodyClip != 0 || speedMetersPerSecond > 1f )
			return 0;

		return OwnBodyClip( action );
	}

	/// <summary>The graph's <c>upper</c> value for an upper-body action (a whole-body one that cannot show plays its waist
	/// version here), else 0. A restart shows 0 for one frame so the clip starts over.</summary>
	int OwnActionUpper( bool bodyShown )
	{
		var action = OwnActionShown();
		if ( action is null || bodyShown )
			return 0;
		if ( _actionRestart )
		{
			_actionRestart = false;
			return 0;
		}

		return OwnUpperClip( ActionBodyClips.Contains( action ) ? "harvest_mid" : action );
	}
}
