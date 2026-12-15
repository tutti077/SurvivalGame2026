using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>Client: what the join load screen shows for a password-protected world.</summary>
public enum JoinPasswordView
{
	/// <summary>No password step (an open world, or the world is already coming in).</summary>
	None,
	/// <summary>The host wants the world's password: the prompt is up.</summary>
	Prompt,
	/// <summary>Typed and sent: "Connecting…" (also while a refused try waits out <see cref="WorldPlayerSpawn.ConnectingMinSeconds"/>).</summary>
	Connecting,
	/// <summary>Refused: "Connection failed", then back to the main menu.</summary>
	Failed,
}

/// <summary>
/// Password-protected worlds (Mark 2026-12-15: "Can we add a way to do password protected worlds? ... allow password attempt
/// rate cap for a given user, so like one every 20 seconds? ... we shouldn't have a timer just make it say connecting
/// connecting failed to fake it. Just needs to match hosts password, caps lock and symbols matters").
/// <para>
/// The host sets it on the main menu each time it launches a world (Load / Create: a Password protect toggle and a plaintext
/// password, kept in the world's world.json, <see cref="WorldSaveRecipe.JoinPasswordProtected"/>). Joiners connect through
/// the engine's lobby, so nothing can ask them before the connection exists: the check sits at the start of the join
/// handshake (WorldPlayerSpawn.Join.cs), before the host sends anything of the world (name, seed, settings, voxel strokes,
/// scatter memory), reads the joiner's position or character file, or spawns a pawn:
/// <list type="number">
/// <item>The joiner asks for the world as usual; the host of a protected world answers only <see cref="RpcJoinPasswordNeeded"/>
/// and the joiner's load screen shows a password box.</item>
/// <item>The joiner sends what it typed (<see cref="RpcHostJoinPassword"/>) and shows "Connecting…".</item>
/// <item>The host checks at most one attempt per Steam id every <see cref="PasswordAttemptWindowSeconds"/>; a try inside that
/// window is refused without being checked (and does not restart the window). The match is exact (ordinal: case, spaces and
/// symbols count).</item>
/// <item>Right: the connection is remembered as let in and the normal join answer goes out. Wrong or too soon: the joiner is
/// told only that it failed (<see cref="RpcJoinPasswordRejected"/>), shows "Connection failed" (after at least
/// <see cref="ConnectingMinSeconds"/> of "Connecting…", the same for both cases, no countdown, no hint), disconnects and goes
/// back to the main menu; the host kicks the connection <see cref="KickAfterRejectSeconds"/> later in case it stays.</item>
/// </list>
/// The host's password never leaves the host and is never logged; neither is anything a joiner typed.
/// </summary>
public sealed partial class WorldPlayerSpawn
{
	/// <summary>Host: one checked password attempt per Steam id per this many real seconds.</summary>
	public const double PasswordAttemptWindowSeconds = 20d;
	/// <summary>Client: "Connecting…" stays up at least this long before "Connection failed".</summary>
	public const float ConnectingMinSeconds = 2f;
	/// <summary>Client: "Connection failed" stays up this long, then the client leaves for the main menu.</summary>
	const float FailedShowSeconds = 2.5f;
	/// <summary>Host: a refused connection is kicked this long after the refusal, if it has not left by itself.</summary>
	const double KickAfterRejectSeconds = 6d;
	/// <summary>Host: a longer attempt is wrong without comparing it.</summary>
	const int MaxPasswordLength = 128;

	// ---- host ----

	bool _hostPasswordRead;
	bool _hostPasswordOn;
	string _hostPassword = "";
	/// <summary>Host: connections that typed the right password this session.</summary>
	readonly HashSet<Guid> _passwordPassed = new();
	/// <summary>Host: real time of the last CHECKED attempt, by Steam id.</summary>
	readonly Dictionary<string, double> _lastPasswordAttempt = new( StringComparer.Ordinal );
	/// <summary>Host: refused connections and when they get kicked.</summary>
	readonly Dictionary<Guid, double> _pendingKicks = new();
	readonly List<Guid> _kickScratch = new();

	/// <summary>Host: is this world password protected (world.json, read once per world scene, when the first joiner asks).</summary>
	bool HostPasswordProtected()
	{
		if ( _hostPasswordRead || _manager is null || !_manager.IsValid() )
			return _hostPasswordOn;

		_hostPasswordRead = true;
		var (protect, password) = WorldSaveIO.ReadJoinPassword( _manager.WorldName );
		_hostPassword = password ?? "";
		_hostPasswordOn = protect && _hostPassword.Length > 0;
		if ( protect && !_hostPasswordOn )
			Log.Warning( $"[WorldPassword] '{_manager.WorldName}' is set to password protect with an empty password: joiners are let in without one." );
		else if ( _hostPasswordOn )
			Log.Info( $"[WorldPassword] '{_manager.WorldName}' is password protected: joiners get nothing of the world before the right password." );
		return _hostPasswordOn;
	}

	/// <summary>Host, start of every join answer: true when <paramref name="caller"/> may have the world; otherwise asks it for the password.</summary>
	bool HostJoinAllowed( Connection caller )
	{
		if ( !HostPasswordProtected() || _passwordPassed.Contains( caller.Id ) )
			return true;
		if ( _pendingKicks.ContainsKey( caller.Id ) )
			return false;   // refused already: it is on its way out

		using ( Rpc.FilterInclude( caller ) )
			RpcJoinPasswordNeeded();
		return false;
	}

	/// <summary>Client → host: the password the joiner typed.</summary>
	[Rpc.Host( NetFlags.Reliable )]
	static void RpcHostJoinPassword( string attempt )
	{
		if ( !Networking.IsHost || Rpc.Caller is not { } caller )
			return;
		Current?.HostCheckPassword( caller, attempt );
	}

	void HostCheckPassword( Connection caller, string attempt )
	{
		if ( Connection.Local is { } local && caller.Id == local.Id )
			return;
		_manager ??= Scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( _manager is null || !_manager.IsValid() || !_manager.IsWorldReady )
			return;   // the prompt only goes out once the host's world is ready, so this is a stray

		if ( !HostPasswordProtected() || _passwordPassed.Contains( caller.Id ) )
		{
			HostAnswerJoin( caller );
			return;
		}
		if ( _pendingKicks.ContainsKey( caller.Id ) )
			return;   // one refusal per connection; it is leaving

		var key = PasswordAttemptKey( caller );
		var now = RealTime.Now;
		var tooSoon = _lastPasswordAttempt.TryGetValue( key, out var last ) && now - last < PasswordAttemptWindowSeconds;
		var right = false;
		if ( !tooSoon )
		{
			_lastPasswordAttempt[key] = now;
			right = attempt is not null && attempt.Length <= MaxPasswordLength && string.Equals( attempt, _hostPassword, StringComparison.Ordinal );
		}

		if ( right )
		{
			_passwordPassed.Add( caller.Id );
			Log.Info( $"[WorldPassword] {ConnectionIdentity.Format( caller )} typed the right password." );
			HostAnswerJoin( caller );
			return;
		}

		// The same answer either way: the joiner cannot tell a wrong password from a try inside the window
		using ( Rpc.FilterInclude( caller ) )
			RpcJoinPasswordRejected();
		_pendingKicks[caller.Id] = now + KickAfterRejectSeconds;
		Log.Info( $"[WorldPassword] {ConnectionIdentity.Format( caller )} refused ({(tooSoon ? $"another try within {PasswordAttemptWindowSeconds:0} s of the last, not checked" : "wrong password")}); disconnected." );
	}

	/// <summary>The rate cap's key: the Steam id (a joiner cannot change it by reconnecting); a connection without one is keyed by itself.</summary>
	static string PasswordAttemptKey( Connection caller )
	{
		var steam = caller.SteamId.ValueUnsigned;
		return steam != 0UL ? steam.ToString() : $"connection_{caller.Id:N}";
	}

	/// <summary>Host, every frame: kick refused connections that are still here once their time is up.</summary>
	void HostTickPasswordKicks()
	{
		if ( _pendingKicks.Count == 0 )
			return;

		var now = RealTime.Now;
		_kickScratch.Clear();
		foreach ( var (id, kickAt) in _pendingKicks )
		{
			if ( now >= kickAt )
				_kickScratch.Add( id );
		}

		foreach ( var id in _kickScratch )
		{
			_pendingKicks.Remove( id );
			foreach ( var connection in Connection.All )
			{
				if ( connection is null || connection.Id != id )
					continue;
				connection.Kick( "Connection failed" );
				Log.Info( $"[WorldPassword] kicked {ConnectionIdentity.Format( connection )} (refused password, still connected)." );
				break;
			}
		}
	}

	// ---- client ----

	static bool _passwordRejected;
	static RealTimeSince _sincePasswordSent;
	static bool _failedShown;
	static RealTimeSince _sinceFailedShown;
	static bool _leftAfterFail;

	static void ClientPasswordReset()
	{
		_passwordRejected = false;
		_sincePasswordSent = 0f;
		_failedShown = false;
		_sinceFailedShown = 0f;
		_leftAfterFail = false;
	}

	/// <summary>Client: what the join load screen should show for the password step.</summary>
	public static JoinPasswordView ClientPasswordView => _joinStage switch
	{
		JoinStage.Password => JoinPasswordView.Prompt,
		JoinStage.PasswordSent => _passwordRejected && _sincePasswordSent >= ConnectingMinSeconds ? JoinPasswordView.Failed : JoinPasswordView.Connecting,
		_ => JoinPasswordView.None,
	};

	/// <summary>Client, the prompt's Join: send what was typed, exactly as typed.</summary>
	public static void ClientSubmitPassword( string attempt )
	{
		if ( _joinStage != JoinStage.Password )
			return;
		_joinStage = JoinStage.PasswordSent;
		_sincePasswordSent = 0f;
		_sinceJoinAsk = 0f;
		RpcHostJoinPassword( attempt ?? "" );
	}

	/// <summary>Client: leave the host (the prompt's Back to menu, or after "Connection failed") for the main menu.</summary>
	public static void ClientLeaveJoin()
	{
		if ( Networking.IsActive && !Networking.IsHost )
			Networking.Disconnect();
		GameSettingsMenuActions.QuitToMainMenu();
	}

	/// <summary>Client, every frame while waiting for the world: true once refused (no more asking); leaves after "Connection failed" has been up a moment.</summary>
	static bool ClientTickPasswordFailed()
	{
		if ( ClientPasswordView != JoinPasswordView.Failed )
			return _passwordRejected;

		if ( !_failedShown )
		{
			_failedShown = true;
			_sinceFailedShown = 0f;
			Log.Info( "[WorldPassword] the host refused the connection." );
		}

		if ( !_leftAfterFail && _sinceFailedShown >= FailedShowSeconds )
		{
			_leftAfterFail = true;
			ClientLeaveJoin();
		}
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinPasswordNeeded()
	{
		if ( Networking.IsHost || _joinStage != JoinStage.Asking )
			return;
		_joinStage = JoinStage.Password;
		Log.Info( "[WorldPassword] the host's world is password protected: waiting for the password." );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	static void RpcJoinPasswordRejected()
	{
		if ( Networking.IsHost || _joinStage != JoinStage.PasswordSent )
			return;
		_passwordRejected = true;
	}
}
