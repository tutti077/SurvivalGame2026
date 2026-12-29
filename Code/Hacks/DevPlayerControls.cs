using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Host dev controls over the player pawns (Mark 2026-11-17: "cycle through players ingame and press bring them to
/// me or bring me to them ... and button to respawn"). Behind Settings → Dev tools → Players
/// (<see cref="GameSettingsMenuSection"/>) and the <c>player_*</c> console commands. Host or offline only, like the
/// other host-wide dev rows: everything here runs on the host, the pawn's owner is placed by
/// <see cref="PlayerMovement.HostDevTeleport"/> / <see cref="PlayerVitals.HostDevRespawn"/>.
/// </summary>
public static class DevPlayerControls
{
	/// <summary>A moved pawn lands this far from the other one, and this far above its feet height.</summary>
	const float ArrivalGapMeters = 1.5f;
	const float ArrivalLiftMeters = 0.25f;

	public static bool CanUse => DevToolsSettings.CanChangeHostSettings;

	/// <summary>Every player pawn in the scene, in a stable order (name, then id) so a cycler does not shuffle.</summary>
	public static void CollectPlayers( List<PlayerVitals> into )
	{
		into.Clear();
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is not null && vitals.IsValid() && vitals.GameObject.IsValid() )
				into.Add( vitals );
		}

		var local = FindLocal();
		into.Sort( ( a, b ) =>
		{
			var byName = string.Compare( NameOf( a, local ), NameOf( b, local ), StringComparison.OrdinalIgnoreCase );
			return byName != 0 ? byName : a.GameObject.Id.CompareTo( b.GameObject.Id );
		} );
	}

	/// <summary>This machine's own pawn (an owned pawn wins over an ownerless test pawn the host also drives).</summary>
	public static PlayerVitals FindLocal()
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return null;

		PlayerVitals fallback = null;
		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
		{
			if ( vitals is null || !vitals.IsValid() || !vitals.IsLocalInputOwnedPawn() )
				continue;

			if ( vitals.GameObject.Network is not { Active: true } net || net.Owner is not null )
				return vitals;

			fallback ??= vitals;
		}

		return fallback;
	}

	/// <summary>The owner's name; an ownerless pawn (offline, or a scripted test pawn) shows as the local player or its object name.</summary>
	public static string NameOf( PlayerVitals player, PlayerVitals local )
	{
		if ( player is null || !player.IsValid() )
			return "nobody";

		string name;
		if ( player.GameObject.Network is { Active: true, Owner: { } owner } )
			name = owner.DisplayName;
		else if ( ReferenceEquals( player, local ) )
			name = Connection.Local?.DisplayName;
		else
			name = player.GameObject.Name;

		return string.IsNullOrWhiteSpace( name ) ? "Player" : name;
	}

	/// <summary>Host: put <paramref name="target"/> just in front of where this machine's player is looking.</summary>
	public static string BringToMe( PlayerVitals target )
	{
		if ( !TryResolvePair( target, out var me, out var failure ) )
			return failure;

		var yaw = me.Components.Get<PlayerController>()?.EyeAngles.yaw ?? me.WorldRotation.Yaw();
		var arrival = ArrivalBeside( me.WorldPosition, Rotation.FromYaw( yaw ).Forward );
		var name = NameOf( target, me );
		return Teleport( target, arrival ) ? $"Brought {name} to you." : $"{name} cannot be moved right now.";
	}

	/// <summary>Host: put this machine's player next to <paramref name="target"/>, on the side it came from.</summary>
	public static string GoTo( PlayerVitals target )
	{
		if ( !TryResolvePair( target, out var me, out var failure ) )
			return failure;

		var arrival = ArrivalBeside( target.WorldPosition, me.WorldPosition - target.WorldPosition );
		var name = NameOf( target, me );
		return Teleport( me, arrival ) ? $"Moved you to {name}." : "You cannot be moved right now.";
	}

	/// <summary>Host: send <paramref name="target"/> (this machine's player included) back to its bed / spawn with full pools.</summary>
	public static string Respawn( PlayerVitals target )
	{
		if ( !CanUse )
			return "Host only.";
		if ( target is null || !target.IsValid() )
			return "No player selected.";

		var name = NameOf( target, FindLocal() );
		return target.HostDevRespawn() ? $"Respawned {name}." : $"{name}: no spawn point to respawn at.";
	}

	/// <summary>
	/// Host: godmode on / off for <paramref name="target"/> (this machine's player included); null <paramref name="on"/>
	/// flips it. The flag lives on the pawn (<see cref="PlayerVitals.DevGodMode"/>), where the host's damage paths read it.
	/// </summary>
	public static string SetGodMode( PlayerVitals target, bool? on )
	{
		if ( !CanUse )
			return "Host only.";
		if ( target is null || !target.IsValid() )
			return "No player selected.";

		target.HostSetDevGodMode( on ?? !target.DevGodMode );
		return $"Godmode {(target.DevGodMode ? "on" : "off")} for {NameOf( target, FindLocal() )}.";
	}

	static bool TryResolvePair( PlayerVitals target, out PlayerVitals me, out string failure )
	{
		me = null;
		failure = null;
		if ( !CanUse )
			failure = "Host only.";
		else if ( target is null || !target.IsValid() )
			failure = "No player selected.";
		else if ( ( me = FindLocal() ) is null )
			failure = "You have no pawn in the world.";
		else if ( ReferenceEquals( me, target ) )
			failure = "That is you.";

		return failure is null;
	}

	static Vector3 ArrivalBeside( Vector3 anchor, Vector3 towards )
	{
		var dir = towards.WithZ( 0f );
		dir = dir.LengthSquared < 1f ? Vector3.Forward : dir.Normal;
		return anchor
			+ dir * TerrainWorldUnits.MetersToEngine( ArrivalGapMeters )
			+ Vector3.Up * TerrainWorldUnits.MetersToEngine( ArrivalLiftMeters );
	}

	static bool Teleport( PlayerVitals player, Vector3 worldPos ) =>
		player.Components.Get<PlayerMovement>() is { } movement && movement.HostDevTeleport( worldPos );

	// ---- console

	/// <summary>A 1-based number from <c>player_list</c>, or part of a name.</summary>
	static PlayerVitals ResolveArgument( string who, List<PlayerVitals> players, PlayerVitals local )
	{
		if ( string.IsNullOrWhiteSpace( who ) )
			return null;

		who = who.Trim();
		if ( int.TryParse( who, out var number ) )
			return number >= 1 && number <= players.Count ? players[number - 1] : null;

		foreach ( var player in players )
		{
			if ( NameOf( player, local ).Contains( who, StringComparison.OrdinalIgnoreCase ) )
				return player;
		}

		return null;
	}

	internal static PlayerVitals ResolveForCommand( string command, string who )
	{
		var players = new List<PlayerVitals>();
		CollectPlayers( players );
		var target = ResolveArgument( who, players, FindLocal() );
		if ( target is null )
			Log.Warning( $"[DevPlayers] {command}: no player '{who}' — a number or part of a name from player_list." );
		return target;
	}

	[ConCmd( "player_list" )]
	public static void ConCmdList()
	{
		var players = new List<PlayerVitals>();
		CollectPlayers( players );
		var local = FindLocal();
		Log.Info( $"[DevPlayers] {players.Count} player(s):" );
		for ( var i = 0; i < players.Count; i++ )
		{
			var player = players[i];
			var you = ReferenceEquals( player, local ) ? " (you)" : "";
			var meters = TerrainWorldUnits.EngineToMeters( player.WorldPosition );
			Log.Info( $"[DevPlayers]   {i + 1}  {NameOf( player, local )}{you}  at {meters.x:0} {meters.y:0} {meters.z:0} m  HP {player.CurrentHealth:0}/{player.CurrentHealthMax:0}{(player.DevGodMode ? "  god" : "")}" );
		}
	}

	[ConCmd( "player_bring" )]
	public static void ConCmdBring( string who = null )
	{
		if ( ResolveForCommand( "player_bring", who ) is { } target )
			Log.Info( $"[DevPlayers] {BringToMe( target )}" );
	}

	[ConCmd( "player_goto" )]
	public static void ConCmdGoTo( string who = null )
	{
		if ( ResolveForCommand( "player_goto", who ) is { } target )
			Log.Info( $"[DevPlayers] {GoTo( target )}" );
	}

	/// <summary>No argument respawns this machine's own player.</summary>
	[ConCmd( "player_respawn" )]
	public static void ConCmdRespawn( string who = null )
	{
		var target = string.IsNullOrWhiteSpace( who ) ? FindLocal() : ResolveForCommand( "player_respawn", who );
		if ( target is not null )
			Log.Info( $"[DevPlayers] {Respawn( target )}" );
		else if ( string.IsNullOrWhiteSpace( who ) )
			Log.Warning( "[DevPlayers] player_respawn: you have no pawn in the world." );
	}

	/// <summary>
	/// Unstuck (Settings → Dev tools, row 226): this machine's own player asks the host to put it at its spawn, once per
	/// world load. Not host-only like the rest of this class: any player may, for their own pawn
	/// (<see cref="PlayerMovement.OwnerRequestUnstuck"/>). Returns what happened, for a log line.
	/// </summary>
	public static string RequestLocalUnstuck()
	{
		var me = FindLocal();
		var movement = me?.Components.Get<PlayerMovement>();
		if ( movement is null || !movement.IsValid() )
			return "You have no pawn in the world.";
		if ( PlayerMovement.LocalUnstuckUsed )
			return "Unstuck is used up in this world.";

		movement.OwnerRequestUnstuck();
		return PlayerMovement.LocalUnstuckStatus;
	}

	/// <summary><c>unstuck</c>: this machine's own player to its spawn, once per world load (any player).</summary>
	[ConCmd( "unstuck" )]
	public static void ConCmdUnstuck()
	{
		Log.Info( $"[DevPlayers] unstuck: {RequestLocalUnstuck()}" );
	}

	/// <summary><c>god</c> flips this machine's own player; <c>god 1</c> / <c>god 0</c> sets it.</summary>
	[ConCmd( "god" )]
	public static void ConCmdGod( string value = null )
	{
		if ( !TryParseOnOff( "god", value, out var on ) )
			return;

		if ( FindLocal() is { } me )
			Log.Info( $"[DevPlayers] {SetGodMode( me, on )}" );
		else
			Log.Warning( "[DevPlayers] god: you have no pawn in the world." );
	}

	/// <summary><c>player_god 2</c> flips that player; <c>player_god 2 1</c> / <c>player_god all 0</c> sets it.</summary>
	[ConCmd( "player_god" )]
	public static void ConCmdPlayerGod( string who = null, string value = null )
	{
		if ( !TryParseOnOff( "player_god", value, out var on ) )
			return;

		if ( string.Equals( who?.Trim(), "all", StringComparison.OrdinalIgnoreCase ) )
		{
			var players = new List<PlayerVitals>();
			CollectPlayers( players );
			// "all" with no value: everyone ends up the same - on unless every player already has it.
			on ??= players.Exists( p => !p.DevGodMode );
			foreach ( var player in players )
				Log.Info( $"[DevPlayers] {SetGodMode( player, on )}" );
			return;
		}

		if ( ResolveForCommand( "player_god", who ) is { } target )
			Log.Info( $"[DevPlayers] {SetGodMode( target, on )}" );
	}

	/// <summary>Empty = null (flip); 0 / 1 / on / off / true / false; anything else warns and fails.</summary>
	static bool TryParseOnOff( string command, string value, out bool? on )
	{
		on = null;
		if ( string.IsNullOrWhiteSpace( value ) )
			return true;

		switch ( value.Trim().ToLowerInvariant() )
		{
			case "1" or "on" or "true":
				on = true;
				return true;
			case "0" or "off" or "false":
				on = false;
				return true;
			default:
				Log.Warning( $"[DevPlayers] {command}: '{value}' is not 0 / 1." );
				return false;
		}
	}
}
