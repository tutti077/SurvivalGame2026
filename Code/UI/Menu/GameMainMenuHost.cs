namespace Survival;

/// <summary>Main menu overlay on the menu scene camera.</summary>
[Title( "Game Main Menu Host" )]
public sealed class GameMainMenuHost : Component, Component.INetworkListener
{
	/// <summary>No one joins while the menu is up: a Multiplayer world lets joiners in once it has loaded (WorldPlayerSpawn.JoinGate.cs).</summary>
	bool Component.INetworkListener.AcceptConnection( Connection channel, ref string reason )
	{
		if ( Connection.Local is { } local && channel.Id == local.Id )
			return true;
		reason = MultiplayerLobby.StillLoadingReason;
		return false;
	}

	GameMainMenu _menu;

	protected override void OnStart()
	{
		EnsureMenu();
		ShowCursor();
	}

	/// <summary>
	/// The game's menus run a software cursor with the OS cursor hidden; back on the main menu nothing showed it again (Mark
	/// 2026-12-17 playtest: "When exiting the game and going back to main menu my mouse is gone"). The menu wants the OS cursor.
	/// </summary>
	protected override void OnUpdate()
	{
		ShowCursor();
	}

	static void ShowCursor()
	{
		if ( Mouse.Visibility != MouseVisibility.Visible )
			Mouse.Visibility = MouseVisibility.Visible;
	}

	void EnsureMenu()
	{
		if ( _menu is not null && _menu.IsValid() )
			return;

		var screenPanel = Components.Get<ScreenPanel>();
		if ( screenPanel is null || !screenPanel.IsValid() )
		{
			screenPanel = Components.Create<ScreenPanel>();
			var camera = Components.Get<CameraComponent>();
			if ( camera.IsValid() )
				screenPanel.TargetCamera = camera;
		}

		_menu = Components.Get<GameMainMenu>();
		if ( _menu is null || !_menu.IsValid() )
			_menu = Components.Create<GameMainMenu>();

		_menu.OnRefreshSaves = RefreshSaveList;
		_menu.OnLoadWorld = LoadWorld;
		_menu.OnDeleteWorld = DeleteWorld;
		_menu.OnCopyWorld = CopyWorld;
		_menu.OnRenameWorld = RenameWorld;
		_menu.OnCreateWorld = CreateWorld;
		_menu.OnWorldSelected = SelectWorld;
		_menu.OnStepAutosaveMinutes = StepAutosaveMinutes;
		_menu.OnStepAutosavesKept = StepAutosavesKept;
		_menu.OnJoinLobby = JoinLobby;
		RefreshSaveList();

		// Back from a world that turned the picked character away (a host's refusal, or the host's own world start)
		if ( CharacterWorldLock.TakeMenuMessage() is { Length: > 0 } refusal )
			_menu.ShowCharacterRefusalOnCharacters( refusal );
	}

	void RefreshSaveList()
	{
		if ( _menu is null || !_menu.IsValid() )
			return;

		_menu.SaveEntries = WorldSaveIO.ListWorldSaves();
		if ( !string.IsNullOrWhiteSpace( _menu.SelectedWorldName )
			&& !_menu.SaveEntries.Any( s => string.Equals( s.WorldName, _menu.SelectedWorldName, StringComparison.OrdinalIgnoreCase ) ) )
		{
			// The selected save is gone (deleted): the next one's settings, its join password too, replace the old prefill
			_menu.SelectedWorldName = _menu.SaveEntries.Count > 0 ? _menu.SaveEntries[0].WorldName : "";
			SelectWorld( _menu.SelectedWorldName );
			return;
		}

		RefreshSlots( _menu.SelectedWorldName );
	}

	/// <summary>A world was picked on the Load page: its save files, autosave settings and join password (prefilled from its world.json).</summary>
	void SelectWorld( string worldName )
	{
		if ( _menu is null || !_menu.IsValid() )
			return;

		var (protect, password) = string.IsNullOrWhiteSpace( worldName ) ? (false, "") : WorldSaveIO.ReadJoinPassword( worldName );
		_menu.PasswordProtect = protect;
		_menu.PasswordText = password;
		var access = string.IsNullOrWhiteSpace( worldName ) ? WorldJoinAccess.SteamFriends : WorldSaveIO.ReadJoinAccess( worldName );
		// Multiplayer has no Only me (that is Singleplayer, Mark 2026-12-23): a world saved that way is offered to Steam friends
		_menu.JoinAccess = !_menu.Singleplayer && access == WorldJoinAccess.OnlyMe ? WorldJoinAccess.SteamFriends : access;
		_menu.HideFromJoinList = !string.IsNullOrWhiteSpace( worldName ) && WorldSaveIO.ReadJoinHidden( worldName );
		_menu.CharacterLockOn = !string.IsNullOrWhiteSpace( worldName ) && WorldSaveIO.ReadCharacterLocked( worldName );
		RefreshSlots( worldName );
	}

	/// <summary>
	/// Launching a world (Load / Create): its join password as set on the page goes into world.json, where the host reads it
	/// when the first joiner asks (WorldPlayerSpawn.Password.cs). False (with a status line) when protection is on without a password.
	/// </summary>
	bool CheckJoinPassword()
	{
		if ( _menu.LaunchJoinAccess == WorldJoinAccess.OnlyMe || !_menu.PasswordProtect || !string.IsNullOrEmpty( _menu.PasswordText ) )
			return true;

		_menu.ShowLaunchFailure( "Type a password, or turn Password protect off." );
		return false;
	}

	/// <summary>
	/// "This world only" (<see cref="CharacterWorldLock"/>): may the picked character start / create / join a world whose lock is
	/// <paramref name="worldLockId"/> ("" = any character)? This holds for the host's own character too - nobody, host included,
	/// brings an over-levelled character into such a world (Mark 2026-12-16: "it only takes 1 to ruin it!"). Refused: the red
	/// line, and "New character for this world" (going on to <paramref name="launch"/>) when the world is locked.
	/// </summary>
	bool CheckCharacterLock( string worldLockId, GameMainMenu.PendingLaunch launch )
	{
		var character = CharacterRoster.Selected;
		var verdict = CharacterWorldLock.Check( worldLockId, character );
		if ( CharacterWorldLock.Allowed( verdict ) )
			return true;

		var text = CharacterWorldLock.RefusalText( verdict, character.LockedWorldName );
		_menu.ShowCharacterLockRefusal( text, string.IsNullOrEmpty( worldLockId ) ? null : launch );
		Log.Info( $"[CharacterLock] {character.DisplayName} may not go into '{launch?.Label}': {verdict} ({text})." );
		return false;
	}

	/// <summary>The lock a launch of <paramref name="worldName"/> runs under: the Characters row on = its lock id (a new one is made at launch when it has none).</summary>
	string LaunchLockId( string worldName )
	{
		if ( !_menu.CharacterLockOn )
			return "";
		var existing = string.IsNullOrWhiteSpace( worldName ) ? "" : WorldSaveIO.ReadCharacterLockId( worldName );
		return existing.Length > 0 ? existing : CharacterWorldLock.NewLockPlaceholder;
	}

	void WriteCharacterLock( string worldName )
	{
		if ( !WorldSaveIO.TryWriteCharacterLock( worldName, _menu.CharacterLockOn ) )
			Log.Warning( $"[CharacterLock] '{worldName}' has no world.json: the Characters setting was not kept (any character)." );
	}

	void WriteJoinPassword( string worldName )
	{
		if ( !WorldSaveIO.TryWriteJoinPassword( worldName, _menu.PasswordProtect, _menu.PasswordText ?? "" ) )
			Log.Warning( $"[WorldPassword] '{worldName}' has no world.json: the password setting was not kept (the world is open to joiners)." );
	}

	/// <summary>The selected world's save files and autosave settings (<see cref="WorldSaveSlots"/>).</summary>
	void RefreshSlots( string worldName )
	{
		if ( _menu is null || !_menu.IsValid() )
			return;

		if ( string.IsNullOrWhiteSpace( worldName ) )
		{
			_menu.SlotEntries = new List<WorldSaveSlot>();
			_menu.SelectedSlotFile = "";
		}
		else
		{
			_menu.SlotEntries = WorldSaveSlots.List( worldName );
			if ( !_menu.SlotEntries.Any( s => string.Equals( s.FileName, _menu.SelectedSlotFile, StringComparison.OrdinalIgnoreCase ) ) )
				_menu.SelectedSlotFile = "";
			var (minutes, kept) = WorldSaveSlots.ReadSettings( worldName );
			_menu.AutosaveMinutes = minutes;
			_menu.AutosavesKept = kept;
		}

		_menu.Refresh();
	}

	void StepAutosaveMinutes( string worldName, int direction )
	{
		var (minutes, kept) = WorldSaveSlots.ReadSettings( worldName );
		WriteSettings( worldName, WorldSaveSlots.StepMinutes( minutes, direction ), kept );
	}

	void StepAutosavesKept( string worldName, int direction )
	{
		var (minutes, kept) = WorldSaveSlots.ReadSettings( worldName );
		WriteSettings( worldName, minutes, kept + Math.Sign( direction ) );
	}

	void WriteSettings( string worldName, float minutes, int kept )
	{
		_menu.StatusText = WorldSaveSlots.TryWriteSettings( worldName, minutes, kept )
			? ""
			: $"\"{worldName}\" has no world.json to keep its autosave settings in.";
		RefreshSlots( worldName );
	}

	/// <summary><paramref name="slotFile"/>: a save file of the world ("" = Continue: its live save). It is read and checked here, so a damaged file is refused before the scene changes.</summary>
	void LoadWorld( string worldName, string slotFile )
	{
		if ( !CheckJoinPassword() )
			return;
		if ( !CheckCharacterLock( LaunchLockId( worldName ), new GameMainMenu.PendingLaunch
		{
			Tab = GameMainMenu.WorldsTab.Start, View = _menu.View, WorldName = worldName, SlotFile = slotFile ?? "", Label = worldName,
		} ) )
			return;

		Dictionary<string, byte[]> sections = null;
		string label = null;
		if ( !string.IsNullOrWhiteSpace( slotFile ) )
		{
			if ( !WorldSaveSlots.TryReadSlot( worldName, slotFile, out sections, out var error ) )
			{
				_menu.StatusText = $"That save file could not be read ({error}). Pick another one.";
				Log.Warning( $"[WorldSave] could not read save file {slotFile} of '{worldName}': {error}" );
				RefreshSlots( worldName );
				return;
			}
			label = WorldSaveSlots.TryParseFileName( slotFile, out var slot ) ? $"{slot.Label} ({slotFile})" : slotFile;
		}

		if ( !PrepareNetwork() )
			return;
		WorldSessionState.BeginLoadWorld( worldName, sections, label );
		WriteJoinPassword( worldName );
		WriteJoinPrivate( worldName );
		WriteCharacterLock( worldName );
		LoadGameScene();
	}

	void DeleteWorld( string worldName )
	{
		if ( !WorldSaveIO.TryDeleteWorld( worldName ) )
			return;

		RefreshSaveList();
	}

	void CopyWorld( string sourceName, string destName )
	{
		if ( !WorldSaveIO.TryCopyWorld( sourceName, destName, out var sanitizedDest ) )
			return;

		_menu.SelectedWorldName = sanitizedDest;
		RefreshSaveList();
	}

	void RenameWorld( string sourceName, string destName )
	{
		if ( !WorldSaveIO.TryRenameWorld( sourceName, destName, out var sanitizedDest ) )
			return;

		_menu.SelectedWorldName = sanitizedDest;
		RefreshSaveList();
	}

	void CreateWorld( string worldName, int worldSeed )
	{
		if ( !CheckJoinPassword() )
			return;

		// The save name names the world folder and every save file in it: a taken name would mix two worlds' files
		if ( WorldSaveIO.WorldExists( worldName ) )
		{
			_menu.ShowLaunchFailure( $"A world named \"{WorldSaveIO.SanitizeWorldName( worldName )}\" already exists. Pick another name." );
			return;
		}
		if ( !CheckCharacterLock( _menu.CharacterLockOn ? CharacterWorldLock.NewLockPlaceholder : "", new GameMainMenu.PendingLaunch
		{
			Tab = GameMainMenu.WorldsTab.Start, View = GameMainMenu.WorldsView.New, Create = true, WorldName = worldName, Seed = worldSeed,
			Label = WorldSaveIO.SanitizeWorldName( worldName ),
		} ) )
			return;

		if ( !PrepareNetwork() )
			return;
		WorldSessionState.BeginNewWorld( worldName, worldSeed );
		WriteJoinPassword( worldName );
		WriteJoinPrivate( worldName );
		WriteCharacterLock( worldName );
		LoadGameScene();
	}

	/// <summary>
	/// Only me leaves any network game and stays offline; Steam friends / Private build the world as a networked one and open
	/// the lobby once the host is in it (MultiplayerLobby).
	/// </summary>
	bool PrepareNetwork()
	{
		MultiplayerLobby.PrepareLaunch( _menu.LaunchJoinAccess, _menu.HideFromJoinList );
		return true;
	}

	/// <summary>
	/// The world remembers who can join (world.json), prefilled next time it is picked. A Singleplayer launch leaves it as it was
	/// (it plays offline whatever the world says), so the world still opens the same way from Multiplayer.
	/// </summary>
	void WriteJoinPrivate( string worldName )
	{
		if ( _menu.Singleplayer )
			return;
		WorldSaveIO.TryWriteJoinAccess( worldName, _menu.LaunchJoinAccess );
		WorldSaveIO.TryWriteJoinHidden( worldName, _menu.HideFromJoinList );
	}

	/// <summary>Join game tab: the picked character goes with the join request (CharacterRoster); the host's world follows (WorldPlayerSpawn.Join.cs).</summary>
	void JoinLobby( ulong lobbyId )
	{
		// "This world only" lobbies carry their lock id (CharacterWorldLock.LobbyKey); the host checks again on arrival
		var lockId = "";
		var worldLabel = "this world";
		foreach ( var lobby in _menu.JoinEntries )
		{
			if ( lobby.LobbyId != lobbyId )
				continue;
			lockId = lobby.Get( CharacterWorldLock.LobbyKey, "" ) ?? "";
			var world = lobby.Get( MultiplayerLobby.WorldNameKey, "" );
			if ( !string.IsNullOrWhiteSpace( world ) )
				worldLabel = world;
			break;
		}
		if ( !CheckCharacterLock( lockId, new GameMainMenu.PendingLaunch
		{
			Tab = GameMainMenu.WorldsTab.Join, View = GameMainMenu.WorldsView.List, LobbyId = lobbyId, Label = worldLabel,
		} ) )
			return;

		try
		{
			MultiplayerLobby.Join( lobbyId );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[MainMenu] could not join lobby {lobbyId}: {e.Message}" );
			_menu.ShowLaunchFailure( "Could not join that game. Press Refresh and try again." );
		}
	}

	static void LoadGameScene()
		=> GameSceneLoader.LoadWithSplash( WorldSessionState.GameScenePath, "Loading World", "Starting…" );
}
