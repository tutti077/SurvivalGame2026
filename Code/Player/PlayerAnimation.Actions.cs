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
/// and falls back to the waist-height reach while it moves. The second batch (same day, approved from GIFs): eating
/// (<see cref="PlayerFood"/>, a crafted drink tips a cup back instead), the hoe and cultivator swings, the pickaxe's body
/// under its own procedural arms (<see cref="ApplyPickaxeStrike"/>), a weapon taken out or put away
/// (<see cref="OwnTrackWeaponSwap"/>), and clips with nothing to call them yet (feed, the emotes) that
/// <c>player_action</c> shows. The bola's spin is its own upper-body loop (<see cref="OwnBolaClipShown"/>).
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
		// 2026-12-21 second batch (Mark approved the samples): eating is eat_in, eat_loop for as long as it lasts, eat_out
		[EatAction] = 1.3f,
		["drink"] = 1.45f,
		["weapon_stow"] = 0.58f,
		["weapon_draw"] = 0.6f,
		["pickaxe_slam"] = 1f,
		["hoe_chop"] = 0.68f,
		["cultivator_plant"] = 0.76f,
		["feed"] = 1.6f,
		["emote_wave"] = 1.36f,
		["emote_point"] = 1.18f,
		["emote_thumbs_up"] = 1.1f,
		["emote_cheer"] = 1.1f,
		["emote_dance"] = 4f,
		// "drown" is baked but hidden until there is oxygen (Mark 2026-12-21: "drown can just be hidden for now")
	};

	/// <summary>Clips that take the whole body (legs too) while the pawn stands still.</summary>
	static readonly HashSet<string> ActionBodyClips = new( StringComparer.Ordinal )
	{
		"harvest_low", "pickaxe_slam", "hoe_chop", "cultivator_plant", "feed", "emote_cheer", "emote_dance",
	};

	/// <summary>The upper-body stand-in a whole-body clip shows while the pawn moves; none = nothing.</summary>
	static readonly Dictionary<string, string> ActionMovingStandIn = new( StringComparer.Ordinal ) { ["harvest_low"] = "harvest_mid" };

	/// <summary>The eat: <c>eat_in</c> (food to the mouth), <c>eat_loop</c> (bite and chew, looping) for as long as it
	/// lasts, <c>eat_out</c> (the hand down).</summary>
	const string EatAction = "eat";
	const float EatInSeconds = 0.3f, EatOutSeconds = 0.3f;

	/// <summary>A reach at most this far over the feet is a ground pickup (bend over), at most this a waist one, above that
	/// an eye-level one (metres).</summary>
	const float ActionLowReachMeters = 0.6f;
	const float ActionMidReachMeters = 1.3f;

	string _actionClip;
	double _actionStartedAt;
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
		_actionStartedAt = Time.NowDouble;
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

		if ( _actionClip != EatAction )
			return _actionClip;

		var since = Time.NowDouble - _actionStartedAt;
		return since < EatInSeconds ? "eat_in" : _actionEndsAt - Time.NowDouble < EatOutSeconds ? "eat_out" : "eat_loop";
	}

	/// <summary>The right hand's carried weapon last frame (its held model), to see one taken out or put away.</summary>
	string _ownCarriedWeapon;
	bool _ownCarriedKnown;

	/// <summary>Called by <see cref="DriveOwnModel"/> on every peer with the melee weapon in hand (its held model; null for
	/// none). Taking one out reaches over the shoulder and pulls it off the back (<c>weapon_draw</c>); putting one away
	/// swings it up onto the back (<c>weapon_stow</c>) (Mark 2026-12-21: "should put it on our back I think and then it can
	/// disappear"). The first frame only notes what is held, so a pawn that spawns armed shows nothing.</summary>
	void OwnTrackWeaponSwap( string carried )
	{
		if ( !_ownCarriedKnown )
		{
			_ownCarriedKnown = true;
			_ownCarriedWeapon = carried;
			return;
		}

		if ( string.Equals( carried, _ownCarriedWeapon, StringComparison.OrdinalIgnoreCase ) )
			return;

		var had = _ownCarriedWeapon;
		_ownCarriedWeapon = carried;
		if ( !string.IsNullOrEmpty( carried ) )
			ApplyActionLocally( "weapon_draw", 0f );
		else if ( !string.IsNullOrEmpty( had ) )
			ApplyActionLocally( "weapon_stow", 0f );
	}

	/// <summary><c>player_action</c>: plays an action clip on your own pawn (every peer sees it), to look at it in play.</summary>
	[ConCmd( "player_action", Help = "Play an action clip on your pawn (drop_item, harvest_*, use_reach, craft_loop, eat, drink, weapon_stow / _draw, pickaxe_slam, hoe_chop, cultivator_plant, feed, emote_*); seconds stretches eat and the loops. No argument lists them." )]
	public static void PlayActionCommand( string clip = "", float seconds = 0f )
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
				vitals.Components.Get<PlayerAnimation>()?.PlayAction( clip.Trim(), seconds );
				return;
			}
		}
	}

	/// <summary>The graph's <c>body</c> value for an action that takes the whole body (standing still, on the ground, no
	/// other whole-body clip), else 0.</summary>
	int OwnActionBody( bool grounded, int bodyClip, float speedMetersPerSecond )
	{
		_actionBodyRestarting = false;
		var action = OwnActionShown();
		if ( action is null || !ActionBodyClips.Contains( action ) || !grounded || bodyClip != 0 || speedMetersPerSecond > 1f )
			return 0;
		if ( _actionRestart )
		{
			// the same clip again (a second hoe chop): the selector leaves it for a frame so it starts over
			_actionRestart = false;
			_actionBodyRestarting = true;
			return 0;
		}

		return OwnBodyClip( action );
	}

	bool _actionBodyRestarting;

	/// <summary>The graph's <c>upper</c> value for an upper-body action (a whole-body one that cannot show plays its waist
	/// version here), else 0. A restart shows 0 for one frame so the clip starts over.</summary>
	int OwnActionUpper( bool bodyShown )
	{
		var action = OwnActionShown();
		if ( action is null || bodyShown || _actionBodyRestarting )
			return 0;
		if ( _actionRestart )
		{
			_actionRestart = false;
			return 0;
		}

		if ( !ActionBodyClips.Contains( action ) )
			return OwnUpperClip( action );

		return ActionMovingStandIn.TryGetValue( action, out var standIn ) ? OwnUpperClip( standIn ) : 0;
	}
}
