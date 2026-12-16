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
		_menu.JoinAccess = string.IsNullOrWhiteSpace( worldName ) ? WorldJoinAccess.SteamFriends : WorldSaveIO.ReadJoinAccess( worldName );
		_menu.HideFromJoinList = !string.IsNullOrWhiteSpace( worldName ) && WorldSaveIO.ReadJoinHidden( worldName );
		RefreshSlots( worldName );
	}

	/// <summary>
	/// Launching a world (Load / Create): its join password as set on the page goes into world.json, where the host reads it
	/// when the first joiner asks (WorldPlayerSpawn.Password.cs). False (with a status line) when protection is on without a password.
	/// </summary>
	bool CheckJoinPassword()
	{
		if ( _menu.JoinAccess == WorldJoinAccess.OnlyMe || !_menu.PasswordProtect || !string.IsNullOrEmpty( _menu.PasswordText ) )
			return true;

		_menu.ShowLaunchFailure( "Type a password, or turn Password protect off." );
		return false;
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

		if ( !PrepareNetwork() )
			return;
		WorldSessionState.BeginNewWorld( worldName, worldSeed );
		WriteJoinPassword( worldName );
		WriteJoinPrivate( worldName );
		LoadGameScene();
	}

	/// <summary>
	/// Only me leaves any network game and stays offline; Steam friends / Private build the world as a networked one and open
	/// the lobby once the host is in it (MultiplayerLobby).
	/// </summary>
	bool PrepareNetwork()
	{
		MultiplayerLobby.PrepareLaunch( _menu.JoinAccess, _menu.HideFromJoinList );
		return true;
	}

	/// <summary>The world remembers who can join (world.json), prefilled next time it is picked.</summary>
	void WriteJoinPrivate( string worldName )
	{
		WorldSaveIO.TryWriteJoinAccess( worldName, _menu.JoinAccess );
		WorldSaveIO.TryWriteJoinHidden( worldName, _menu.HideFromJoinList );
	}

	/// <summary>Join game tab: the picked character goes with the join request (CharacterRoster); the host's world follows (WorldPlayerSpawn.Join.cs).</summary>
	void JoinLobby( ulong lobbyId )
	{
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
		=> GameSceneLoader.Load( WorldSessionState.GameScenePath );
}
