namespace Survival;

/// <summary>Handoff from main menu → game scene for world name, seed, and settings source.</summary>
public static class WorldSessionState
{
	public const string GameScenePath = GameSceneIdentity.GameScenePath;

	static bool _hasPendingWorld;
	static string _worldName = "TestWorld";
	static int _worldSeed = 1337;
	static TerrainWorldSettingsSource _settingsSource = TerrainWorldSettingsSource.WorldRecipeFirst;
	/// <summary>The save file picked to load (its sections, read and checked when it was picked); null = the world's live save ("Continue").</summary>
	static Dictionary<string, byte[]> _pendingSlot;
	static string _pendingSlotLabel;

	/// <summary>A world was picked in the main menu and not yet handed to the scene's <see cref="TerrainWorldManager"/>.</summary>
	public static bool HasPendingWorld => _hasPendingWorld;

	/// <summary>Last world chosen from the menu (survives after <see cref="ApplyTo"/>).</summary>
	public static string ActiveWorldName
		=> string.IsNullOrWhiteSpace( _worldName ) ? "TestWorld" : _worldName;

	public static void BeginNewWorld( string worldName, int worldSeed )
	{
		_worldName = worldName;
		_worldSeed = worldSeed;
		_settingsSource = TerrainWorldSettingsSource.WorldRecipeFirst;
		_hasPendingWorld = true;
		_pendingSlot = null;
		_pendingSlotLabel = null;
		WorldSaveIO.WriteNewWorld( worldName, worldSeed );
	}

	/// <summary>
	/// <paramref name="slotSections"/>: a save file of the world (<see cref="WorldSaveSlots.TryReadSlot"/>), read now so the
	/// autosave written on leaving the current world cannot delete it first; it becomes the live save when the world scene
	/// wakes (<see cref="HostRestorePendingSlot"/>). Null loads the live save as it is.
	/// </summary>
	public static void BeginLoadWorld( string worldName, Dictionary<string, byte[]> slotSections = null, string slotLabel = null )
	{
		var entry = WorldSaveIO.TryReadEntry( worldName );
		_worldName = entry?.WorldName ?? worldName;
		_worldSeed = entry?.WorldSeed ?? 1337;
		_settingsSource = TerrainWorldSettingsSource.WorldRecipeFirst;
		_hasPendingWorld = true;
		_pendingSlot = slotSections;
		_pendingSlotLabel = slotLabel;
		WorldSaveIO.TouchLastLoaded( _worldName );
	}

	/// <summary>
	/// Host / offline, <see cref="TerrainWorldManager"/>'s OnAwake in the world scene (the world left before has written its
	/// last save; nothing of this world has read its save yet): the picked save file becomes the live save.
	/// </summary>
	public static void HostRestorePendingSlot()
	{
		if ( !_hasPendingWorld || _pendingSlot is null )
			return;

		var sections = _pendingSlot;
		var label = _pendingSlotLabel ?? "a save file";
		_pendingSlot = null;
		_pendingSlotLabel = null;
		if ( WorldSaveSlots.HostRestore( _worldName, sections, out var error ) )
			Log.Info( $"[WorldSave] world '{_worldName}' loads from {label}." );
		else
			Log.Warning( $"[WorldSave] could not load world '{_worldName}' from {label}: {error}" );
	}

	public static void ApplyTo( TerrainWorldManager manager )
	{
		if ( manager is null || !_hasPendingWorld )
			return;

		manager.WorldName = _worldName;
		manager.WorldSeed = _worldSeed;
		manager.SettingsSource = _settingsSource;
		manager.OverrideWorldScalarsFromComponent = false;
		_hasPendingWorld = false;
	}
}
