using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>Arena layout / stands console commands (rows in <see cref="ConsoleHelp"/>). Host only.</summary>
public static class ArenaDevCommands
{
	/// <summary>
	/// Host: <c>arena_layout</c> lists the layouts and what stands; <c>arena_layout &lt;id&gt;</c> stands one up now (outside a
	/// match it stays until <c>arena_layout clear</c> or the next match's own pick); <c>clear</c> takes it down;
	/// <c>reload</c> re-reads data/arena_layouts.json.
	/// </summary>
	[ConCmd( "arena_layout" )]
	public static void ConCmdArenaLayout( string arg = "" )
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Arena] arena_layout: host only." );
			return;
		}

		var session = ArenaSession.Instance;
		if ( session is not { IsValid: true } )
		{
			Log.Warning( "[Arena] arena_layout: no ArenaSession in the scene (go to the hub first: `hub`)." );
			return;
		}

		var a = (arg ?? string.Empty).Trim();
		if ( a.Equals( "reload", System.StringComparison.OrdinalIgnoreCase ) )
		{
			ArenaLayoutCatalog.Reload();
			Log.Info( $"[Arena] {ArenaLayoutCatalog.Layouts.Count} layouts loaded: {string.Join( ", ", ArenaLayoutCatalog.Layouts.Select( l => l.Id ) )}." );
		}
		else if ( a.Equals( "clear", System.StringComparison.OrdinalIgnoreCase ) )
		{
			session.HostDevSetLayout( "" );
		}
		else if ( a.Length > 0 && !session.HostDevSetLayout( a ) )
		{
			Log.Warning( $"[Arena] arena_layout: no layout '{a}' (have: {string.Join( ", ", ArenaLayoutCatalog.Layouts.Select( l => l.Id ) )})." );
			return;
		}

		Log.Info( session.HostDescribeLayouts() );
	}

	/// <summary>Host: the stands' rows, seats, who is seated and whether a match is live.</summary>
	[ConCmd( "arena_stands_info" )]
	public static void ConCmdArenaStandsInfo()
	{
		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( "[Arena] arena_stands_info: host only." );
			return;
		}

		var scene = Sandbox.Game.ActiveScene;
		var any = false;
		if ( scene is not null && scene.IsValid() )
		{
			foreach ( var stands in scene.GetAllComponents<ArenaStands>() )
			{
				Log.Info( stands.HostDescribe() );
				any = true;
			}
		}

		if ( !any )
			Log.Warning( "[Arena] arena_stands_info: no ArenaStands in the scene (go to the hub first: `hub`)." );
	}
}
