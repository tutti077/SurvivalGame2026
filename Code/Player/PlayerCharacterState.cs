using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Survival;

/// <summary>
/// The player's character (Mark 2026-12-14, Q24: "character carried across worlds"): what the player is and owns - bag,
/// hotbar and its selection, worn paperdoll, augments (sockets, what each was paid for, bank, opened sockets), health,
/// stamina, eaten food and status effects with the time they had left. One file per player, outside any world, beside
/// quests.json: <c>FileSystem.Data/2Tgames/players/&lt;steamid&gt;/character_state.json</c>. Where they stand, their
/// landing spot and their bed stay per world (<see cref="PlayerWorldSave"/>, the bed's own save state).
/// <para>
/// <b>Who writes it.</b> The host owns every pawn's items, so the host (or the offline player) writes the file of every
/// player in its world on its own disk, keyed by their Steam id, as it does their position files
/// (<see cref="WorldPlayerSpawn"/>): on every world save, on quit, when a joiner leaves, when the scene ends. The pawn gets it
/// back a moment after it spawns in any world. A joined client also keeps a copy of its own character on its own disk,
/// written when it leaves the server, so the character it had there comes with it into a world it hosts or plays offline;
/// a server it joins uses that server's copy (none = a fresh character there).
/// </para>
/// <para>
/// Not part of a save file (<see cref="WorldSaveSlots"/>): loading an older save of a world never rolls the character back.
/// The appearance (name, head, suit) is its own file, <c>character.json</c> (<see cref="PlayerCharacter"/>).
/// Written like the world save: a temp file first, read back, then the file itself, read back, then the temp goes - a
/// crash at any point leaves one whole file, and a load that finds the file damaged takes a whole temp file.
/// </para>
/// </summary>
public sealed class PlayerCharacterState
{
	public const int CurrentVersion = 1;
	public const string FileName = "character_state.json";
	public const string TempFileName = "character_state.json.tmp";

	/// <summary>Status effects tied to something in the world (a trap's or bola's pin) are not carried.</summary>
	static readonly string[] UnsavedStatusEffects = { StatusEffectCatalog.SnaredId };

	public int Version { get; set; } = CurrentVersion;
	public string PlayerKey { get; set; } = "";
	public string SavedUtc { get; set; } = "";
	/// <summary>The world it was written in - for a human reading the file; the character is the same in every world.</summary>
	public string LastWorld { get; set; } = "";

	public List<Slot> Inventory { get; set; } = new();
	public List<Slot> Hotbar { get; set; } = new();
	public int HotbarActive { get; set; } = -1;
	public int HotbarPrimary { get; set; } = -1;
	public int HotbarOffHand { get; set; } = -1;
	/// <summary>Paperdoll by <see cref="EquipmentSlot"/> index; MainHand / OffHand are left empty (they mirror the hotbar).</summary>
	public List<Slot> Equipment { get; set; } = new();
	public List<Slot> AugmentSockets { get; set; } = new();
	/// <summary>Per socket: the augment id it was paid for (the socket is active when it holds that augment).</summary>
	public List<string> AugmentPaid { get; set; } = new();
	public List<Slot> AugmentBank { get; set; } = new();
	/// <summary>Per body part: sockets opened with augment cores.</summary>
	public List<int> AugmentOpened { get; set; } = new();
	/// <summary>Strata Battery installed: 1 yes, 0 no, -1 = a file from before the battery (PlayerAugments.HostRestoreStrata).</summary>
	public int StrataBattery { get; set; } = -1;
	/// <summary>The strata charge it held; below 0 = full.</summary>
	public float StrataCharge { get; set; } = -1f;
	/// <summary>Below 0: not saved (the pawn keeps its spawn pools).</summary>
	public float Health { get; set; } = -1f;
	public float Stamina { get; set; } = -1f;
	/// <summary>
	/// Left while downed (PlayerVitals.Downed.cs): they come back downed, with a fresh bleed-out clock, so leaving is no way
	/// out of a downing (Mark 2026-12-28 asked for the downed state; keeping it over a rejoin is the default picked here).
	/// </summary>
	public bool Downed { get; set; }
	public List<Timed> Food { get; set; } = new();
	public List<Timed> Status { get; set; } = new();

	/// <summary>One stack; an empty slot is written as null.</summary>
	public sealed class Slot
	{
		[JsonPropertyName( "id" )] public string Id { get; set; } = "";
		[JsonPropertyName( "n" )] public int Count { get; set; }
		[JsonPropertyName( "w" ), JsonIgnore( Condition = JsonIgnoreCondition.WhenWritingDefault )] public int Wear { get; set; }
		[JsonPropertyName( "by" ), JsonIgnore( Condition = JsonIgnoreCondition.WhenWritingNull )] public string CrafterName { get; set; }
		[JsonPropertyName( "t" ), JsonIgnore( Condition = JsonIgnoreCondition.WhenWritingDefault )] public int Tier { get; set; }

		public static Slot From( in InventorySlot stack ) => stack.IsEmpty
			? null
			: new Slot { Id = stack.ResourceId, Count = stack.Count, Wear = stack.Wear, CrafterName = string.IsNullOrEmpty( stack.CrafterName ) ? null : stack.CrafterName, Tier = stack.Tier };

		public InventorySlot ToStack() => new() { ResourceId = Id, Count = Count, Wear = Wear, CrafterName = CrafterName, Tier = Tier };
	}

	/// <summary>A food or status effect with the seconds it had left (the game clock is per session).</summary>
	public sealed class Timed
	{
		[JsonPropertyName( "id" )] public string Id { get; set; } = "";
		[JsonPropertyName( "s" )] public float SecondsLeft { get; set; }
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = false,
		PropertyNameCaseInsensitive = true,
		AllowTrailingCommas = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
	};

	/// <summary>A stack read back from a save, as the grids take it: the id normalized, nothing for an empty or bad count.</summary>
	public static InventorySlot Clean( InventorySlot stack )
	{
		if ( stack.IsEmpty )
			return InventorySlot.Empty;
		stack.ResourceId = ResourceCatalog.NormalizeResourceId( stack.ResourceId );
		stack.Wear = Math.Max( 0, stack.Wear );
		stack.Tier = Math.Max( 0, stack.Tier );
		return stack;
	}

	// ---- files ----

	public static string FilePath( string playerKey ) => $"{QuestSaveStore.GetPlayerFolder( playerKey )}/{FileName}";
	static string TempPath( string playerKey ) => $"{QuestSaveStore.GetPlayerFolder( playerKey )}/{TempFileName}";

	/// <summary>
	/// The saved character of <paramref name="playerKey"/> on this machine; null = none yet (a fresh character). A file that
	/// is there but cannot be read sets <paramref name="unreadable"/> (when no whole temp file stands in for it): the caller
	/// then never writes over it this session, so a bad read cannot wipe a character.
	/// </summary>
	public static PlayerCharacterState Load( string playerKey, out bool unreadable )
	{
		unreadable = false;
		var path = FilePath( playerKey );
		var temp = TempPath( playerKey );
		var mainExists = FileSystem.Data.FileExists( path );
		if ( mainExists && TryRead( path, out var file ) )
			return file;
		if ( FileSystem.Data.FileExists( temp ) && TryRead( temp, out var fromTemp ) )
		{
			Log.Warning( $"[Character] {path} {(mainExists ? "is damaged" : "is missing")}; loading the whole copy in {TempFileName} (a save was cut short)." );
			return fromTemp;
		}
		if ( mainExists )
		{
			unreadable = true;
			Log.Warning( $"[Character] {path} could not be read; this player starts empty and the file is not written over this session." );
		}
		return null;
	}

	static bool TryRead( string path, out PlayerCharacterState file )
	{
		file = null;
		try
		{
			file = JsonSerializer.Deserialize<PlayerCharacterState>( FileSystem.Data.ReadAllText( path ), JsonOptions );
			return file is not null;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Character] could not read '{path}': {e.Message}" );
			return false;
		}
	}

	/// <summary>Write <paramref name="file"/> as <paramref name="playerKey"/>'s character: temp + read back, file + read back, temp deleted.</summary>
	public static bool Write( string playerKey, PlayerCharacterState file, string worldName )
	{
		if ( file is null || string.IsNullOrWhiteSpace( playerKey ) )
			return false;

		var path = FilePath( playerKey );
		var temp = TempPath( playerKey );
		try
		{
			file.Version = CurrentVersion;
			file.PlayerKey = QuestSaveStore.SanitizeKey( playerKey );
			file.SavedUtc = DateTime.UtcNow.ToString( "o" );
			file.LastWorld = worldName ?? "";
			var bytes = Encoding.UTF8.GetBytes( JsonSerializer.Serialize( file, JsonOptions ) );

			FileSystem.Data.CreateDirectory( QuestSaveStore.GetPlayerFolder( playerKey ) );
			if ( !WorldSave.WriteAndVerify( temp, bytes ) )
			{
				Log.Warning( $"[Character] could not save '{playerKey}': {temp} did not read back the same. {path} is unchanged." );
				return false;
			}
			if ( !WorldSave.WriteAndVerify( path, bytes ) )
			{
				Log.Warning( $"[Character] {path} did not read back the same; {temp} keeps this character and is loaded next time." );
				return false;
			}
			FileSystem.Data.DeleteFile( temp );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Character] could not save '{playerKey}': {e.Message}" );
			return false;
		}
	}

	// ---- pawn ----

	/// <summary>
	/// The character on <paramref name="pawn"/> now: the host's copy of any pawn, or a client's copy of its own (every part
	/// is pushed to the owner). A stack held on the menu cursor goes into the first free bag (else hotbar) slot of the copy.
	/// Null when the pawn is gone or lacks one of its parts (a scene being torn down), so a half pawn never replaces a file.
	/// <paramref name="withTimers"/> false leaves food and status effects out: their expiry times are on the host's game
	/// clock, which a client's does not match.
	/// </summary>
	public static PlayerCharacterState Capture( GameObject pawn, bool withTimers = true )
	{
		if ( pawn is null || !pawn.IsValid() )
			return null;
		var inventory = pawn.Components.Get<PlayerInventory>();
		var hotbar = pawn.Components.Get<PlayerHotbar>();
		var equipment = pawn.Components.Get<PlayerEquipment>();
		var augments = pawn.Components.Get<PlayerAugments>();
		var vitals = pawn.Components.Get<PlayerVitals>();
		if ( !inventory.IsValid() || !hotbar.IsValid() || !equipment.IsValid() || !augments.IsValid() || !vitals.IsValid() )
			return null;

		var file = new PlayerCharacterState();
		foreach ( var stack in inventory.Slots )
			file.Inventory.Add( Slot.From( stack ) );
		foreach ( var stack in hotbar.Slots )
			file.Hotbar.Add( Slot.From( stack ) );
		file.HotbarActive = hotbar.ActiveSlotIndex;
		file.HotbarPrimary = hotbar.PrimarySlotIndex;
		file.HotbarOffHand = hotbar.OffHandSlotIndex;

		for ( var i = 0; i < PlayerEquipment.SlotCount; i++ )
		{
			var slot = (EquipmentSlot)i;
			file.Equipment.Add( slot is EquipmentSlot.MainHand or EquipmentSlot.OffHand ? null : Slot.From( equipment.GetSlot( slot ) ) );
		}

		var installed = new List<InventorySlot>();
		var bank = new List<InventorySlot>();
		augments.CopySaveState( installed, file.AugmentPaid, bank, file.AugmentOpened );
		foreach ( var stack in installed )
			file.AugmentSockets.Add( Slot.From( stack ) );
		foreach ( var stack in bank )
			file.AugmentBank.Add( Slot.From( stack ) );
		file.StrataBattery = augments.HasStrataBattery ? 1 : 0;
		file.StrataCharge = augments.HasStrataBattery ? augments.StrataCharge : 0f;

		file.Health = vitals.CurrentHealth;
		file.Stamina = vitals.CurrentStamina;
		file.Downed = vitals.IsDowned;
		if ( withTimers && pawn.Components.Get<PlayerFood>() is { } food )
		{
			for ( var i = 0; i < PlayerFood.MaxFoodSlots; i++ )
			{
				var id = food.GetSlotResourceId( i );
				var left = food.GetSlotRemainingSeconds( i );
				if ( !string.IsNullOrWhiteSpace( id ) && left > 0f )
					file.Food.Add( new Timed { Id = id, SecondsLeft = left } );
			}
		}
		foreach ( var effect in withTimers ? vitals.ActiveStatusEffects : Array.Empty<StatusEffectView>() )
		{
			if ( Array.Exists( UnsavedStatusEffects, id => string.Equals( id, effect.Id, StringComparison.OrdinalIgnoreCase ) ) )
				continue;
			var left = (float)( effect.ExpiresAt - Time.NowDouble );
			if ( left > 0f )
				file.Status.Add( new Timed { Id = effect.Id, SecondsLeft = left } );
		}

		FoldCursor( file, inventory.HostCursor, pawn );
		if ( vitals.IsLocalInputOwnedPawn() && pawn.Components.Get<PlayerInventoryInteraction>() is { } interaction )
			FoldCursor( file, interaction.HeldStack, pawn );
		return file;
	}

	static void FoldCursor( PlayerCharacterState file, InventoryCursorStack held, GameObject pawn )
	{
		if ( held.IsEmpty )
			return;
		var slot = new Slot { Id = held.ResourceId, Count = held.Count, Wear = held.Wear, CrafterName = string.IsNullOrEmpty( held.CrafterName ) ? null : held.CrafterName, Tier = held.Tier };
		if ( PutInFirstFree( file.Inventory, slot ) || PutInFirstFree( file.Hotbar, slot ) )
			return;
		Log.Warning( $"[Character] {pawn.Name}: no free slot for the {held.Count} {held.ResourceId} on the menu cursor; it is not in the save." );
	}

	static bool PutInFirstFree( List<Slot> slots, Slot slot )
	{
		var free = slots.FindIndex( s => s is null || s.Count <= 0 || string.IsNullOrWhiteSpace( s.Id ) );
		if ( free < 0 )
			return false;
		slots[free] = slot;
		return true;
	}

	/// <summary>
	/// Host / offline: put this character on <paramref name="pawn"/> (spawned a moment ago, its parts started). Worn gear,
	/// bag, hotbar, augments, then food and status effects (they set the pool caps), then health and stamina. Every part
	/// sends a remote owner its result.
	/// </summary>
	public void HostApply( GameObject pawn )
	{
		if ( pawn is null || !pawn.IsValid() )
			return;

		pawn.Components.Get<PlayerEquipment>()?.HostRestoreWorn( Stacks( Equipment ) );
		pawn.Components.Get<PlayerInventory>()?.HostRestoreSlots( Stacks( Inventory ) );
		pawn.Components.Get<PlayerHotbar>()?.HostRestoreSlots( Stacks( Hotbar ), HotbarActive, HotbarPrimary, HotbarOffHand );
		if ( pawn.Components.Get<PlayerAugments>() is { } augments )
		{
			augments.HostRestoreSaveState( Stacks( AugmentSockets ), AugmentPaid, Stacks( AugmentBank ), AugmentOpened );
			augments.HostRestoreStrata( StrataBattery, StrataCharge );
		}

		var foods = new List<(string, float)>();
		foreach ( var entry in Food ?? new() )
		{
			if ( entry is not null )
				foods.Add( (entry.Id, entry.SecondsLeft) );
		}
		pawn.Components.Get<PlayerFood>()?.HostRestoreSlots( foods );

		var vitals = pawn.Components.Get<PlayerVitals>();
		if ( vitals is null )
			return;
		vitals.HostClearStatusEffects();
		foreach ( var entry in Status ?? new() )
		{
			if ( entry is null || entry.SecondsLeft <= 0f || string.IsNullOrWhiteSpace( entry.Id ) )
				continue;
			if ( Array.Exists( UnsavedStatusEffects, id => string.Equals( id, entry.Id, StringComparison.OrdinalIgnoreCase ) ) )
				continue;
			vitals.HostSetStatusEffectExpiry( entry.Id, Time.NowDouble + entry.SecondsLeft, extendOnly: false );
		}
		vitals.HostRecalculatePoolMaxes();
		if ( Health >= 0f )
			vitals.HostRestorePools( Health, Stamina >= 0f ? Stamina : vitals.CurrentStaminaMax );
		// Downed when they left: downed again (with the setting still on), the clock from the start.
		if ( Downed && DevToolsSettings.DownedState )
			vitals.HostForceDowned();
	}

	static List<InventorySlot> Stacks( List<Slot> slots )
	{
		var list = new List<InventorySlot>( slots?.Count ?? 0 );
		if ( slots is null )
			return list;
		foreach ( var slot in slots )
			list.Add( slot is null ? InventorySlot.Empty : slot.ToStack() );
		return list;
	}

	/// <summary>Filled stacks and items in total across bag, hotbar, worn gear and augments (socketed and banked).</summary>
	public (int Stacks, int Items) CountItems()
	{
		var stacks = 0;
		var items = 0;
		foreach ( var list in new[] { Inventory, Hotbar, Equipment, AugmentSockets, AugmentBank } )
		{
			foreach ( var slot in list ?? new() )
			{
				if ( slot is null || slot.Count <= 0 || string.IsNullOrWhiteSpace( slot.Id ) )
					continue;
				stacks++;
				items += slot.Count;
			}
		}
		return (stacks, items);
	}

	/// <summary>One line for the console: how much the character holds.</summary>
	public string Describe()
	{
		static int Filled( List<Slot> slots ) => slots?.Count( s => s is not null && s.Count > 0 ) ?? 0;
		var opened = AugmentOpened?.Sum() ?? 0;
		return $"bag {Filled( Inventory )}/{Inventory?.Count ?? 0}, hotbar {Filled( Hotbar )}/{Hotbar?.Count ?? 0} (selected {HotbarPrimary}), worn {Filled( Equipment )}, "
			+ $"augments {Filled( AugmentSockets )} socketed / {Filled( AugmentBank )} banked / {opened} sockets opened, "
			+ $"strata battery {(StrataBattery > 0 ? $"in, {StrataCharge:0}" : StrataBattery == 0 ? "none" : "-")}, "
			+ $"health {(Health >= 0f ? Health.ToString( "0.#" ) : "-")}, stamina {(Stamina >= 0f ? Stamina.ToString( "0.#" ) : "-")}, "
			+ $"food [{string.Join( ", ", (Food ?? new()).Select( f => $"{f.Id} {f.SecondsLeft:0}s" ) )}], status [{string.Join( ", ", (Status ?? new()).Select( f => $"{f.Id} {f.SecondsLeft:0}s" ) )}]; "
			+ $"saved {SavedUtc} in '{LastWorld}'";
	}
}
