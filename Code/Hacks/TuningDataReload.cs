using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// Makes the game use what the tuning editor (<c>Tools/tuning_editor</c>, a local browser page) saved into
/// <c>Assets/data/*.json</c>. Most catalogs read their JSON once and keep it in a static cache, and the editor keeps
/// statics across play sessions, so an edit would otherwise wait for an editor restart.
/// <para>
/// The tuning editor bumps <c>data/tuning/reload_stamp.json</c> on every save (a sequence number + which file).
/// <see cref="TuningDataReloadSystem"/> reads that stamp when play starts and every 2 s while playing, and re-reads
/// every data file saved since the last check through its catalog's own reload. Objects that copied a value when they
/// spawned (an animal's profile, a placed piece) keep the old number until they respawn.
/// </para>
/// </summary>
public static class TuningDataReload
{
	public const string StampPath = "data/tuning/reload_stamp.json";

	/// <summary>Data file → the catalog reload that re-reads it. One row per <c>Assets/data/*.json</c> file.</summary>
	static readonly Dictionary<string, Action> Reloaders = new( StringComparer.OrdinalIgnoreCase )
	{
		["data/animal_behaviors.json"] = AnimalBehaviorCatalog.ForceReload,
		["data/augment_definitions.json"] = AugmentCatalog.ForceReload,
		["data/biome_atmosphere.json"] = BiomeAtmosphereCatalog.Reload,
		["data/biome_music.json"] = BiomeMusicCatalog.Reload,
		["data/biome_population.json"] = BiomePopulationCatalog.Reload,
		["data/bosses.json"] = BossCatalog.Reload,
		["data/boss_sites.json"] = BossSiteCatalog.Reload,
		["data/build_pieces.json"] = BuildPieceCatalog.ForceReload,
		["data/crafting_recipes.json"] = CraftingRecipeCatalog.ForceReload,
		["data/crafting_slot_stations.json"] = CraftingSlotStationCatalog.Reload,
		["data/enemy_camps.json"] = EnemyCampCatalog.Reload,
		["data/entity_perception.json"] = EntityPerceptionCatalog.ForceReload,
		["data/equipment_profiles.json"] = EquipmentCatalog.ForceReload,
		["data/far_card_light.json"] = FarCardLightCatalog.Reload,
		["data/food_items.json"] = FoodCatalog.Reload,
		["data/furnace.json"] = FurnaceCatalog.Reload,
		["data/item_attachments.json"] = ItemAttachmentCatalog.Reload,
		// These three already re-hash their file at most every 2 s on use; EnsureLoaded is their reload.
		["data/item_world_models.json"] = ItemWorldModelCatalog.EnsureLoaded,
		["data/melee_weapon_classes.json"] = MeleeWeaponClassCatalog.EnsureLoaded,
		["data/status_effects.json"] = StatusEffectCatalog.EnsureLoaded,
		["data/melee_arc_designs.json"] = MeleeArcDesignCatalog.ForceReload,
		["data/weapon_moves.json"] = WeaponMoveCatalog.ForceReload,
		["data/melee_block_outcomes.json"] = MeleeBlockOutcomeCatalog.ForceReload,
		["data/nameplates.json"] = NameplateTuning.ForceReload,
		["data/party_raids.json"] = PartyRaidCatalog.Reload,
		["data/action_noise.json"] = ActionNoiseCatalog.Reload,
		["data/pipe_systems.json"] = PipeSystemCatalog.Reload,
		["data/player_motion.json"] = PlayerMotionTuning.ForceReload,
		["data/player_strike_blade.json"] = PlayerStrikeBlade.ForceReload,
		["data/pois.json"] = PoiCatalog.Reload,
		["data/quests.json"] = QuestCatalog.ForceReload,
		["data/raids.json"] = BaseRaidCatalog.Reload,
		["data/resources.json"] = ResourceDefinitionCatalog.ForceReload,
		["data/scav_combat_styles.json"] = ScavCombatStyleCatalog.ConCmdReload,
		["data/ship_upgrades.json"] = ShipUpgradeCatalog.Reload,
		["data/skills.json"] = SkillCatalog.ForceReload,
		["data/sky_presets.json"] = SkyPresetCatalog.Reload,
		["data/stratagems.json"] = StratagemCatalog.ForceReload,
		["data/sword_strike_blade.json"] = SwordStrikeBlade.ForceReload,
		["data/sword_wind_arc.json"] = SwordWindArc.ForceReload,
		["data/time_trial_variations.json"] = TimeTrialVariationCatalog.Reload,
		["data/ui_themes.json"] = UiTheme.Reload,
		["data/underground.json"] = Underground.Reload,
		["data/weather.json"] = WeatherCatalog.Reload,
	};

	/// <summary>Highest stamp sequence already applied in this process (0 = none yet: the first play start applies every listed edit).</summary>
	static int _appliedSeq;

	public static IEnumerable<string> KnownFiles => Reloaders.Keys;

	/// <summary>Re-read one data file through its catalog. Accepts <c>data/x.json</c>, <c>Assets/data/x.json</c> or <c>x.json</c>.</summary>
	public static bool ReloadFile( string file )
	{
		var key = Normalize( file );
		if ( key is null || !Reloaders.TryGetValue( key, out var reload ) )
			return false;

		try
		{
			reload();
			Log.Info( $"[TuningReload] re-read {key}" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[TuningReload] {key} failed to reload: {e.Message}" );
		}

		return true;
	}

	public static int ReloadAll()
	{
		foreach ( var key in Reloaders.Keys.ToList() )
			ReloadFile( key );
		return Reloaders.Count;
	}

	/// <summary>Reload every file the tuning editor saved since the last check. Reads one small file; no work if nothing changed.</summary>
	public static void ApplyPendingEdits()
	{
		var stamp = ReadStamp();
		if ( stamp is null )
			return;
		// The stamp was deleted and started again from 1: count from its start, or every later save would be ignored.
		if ( stamp.Seq < _appliedSeq )
			_appliedSeq = 0;
		if ( stamp.Seq <= _appliedSeq )
			return;

		var files = (stamp.Edits ?? new List<StampEdit>())
			.Where( e => e is not null && e.Seq > _appliedSeq && !string.IsNullOrWhiteSpace( e.File ) )
			.Select( e => Normalize( e.File ) )
			.Where( f => f is not null )
			.Distinct( StringComparer.OrdinalIgnoreCase )
			.ToList();

		_appliedSeq = stamp.Seq;
		foreach ( var file in files )
		{
			if ( !ReloadFile( file ) )
				Log.Info( $"[TuningReload] '{file}' has no reload row: fine if its catalog re-hashes the file itself (recipe_discovery does), else add one to TuningDataReload.Reloaders." );
		}
	}

	static StampFile ReadStamp()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( StampPath ) )
				return null;
			return JsonSerializer.Deserialize<StampFile>( FileSystem.Mounted.ReadAllText( StampPath ) );
		}
		catch
		{
			// Caught mid-write by the tuning editor: the next check reads it whole.
			return null;
		}
	}

	static string Normalize( string file )
	{
		if ( string.IsNullOrWhiteSpace( file ) )
			return null;

		var f = file.Trim().Replace( '\\', '/' );
		if ( f.StartsWith( "assets/", StringComparison.OrdinalIgnoreCase ) )
			f = f["assets/".Length..];
		if ( !f.StartsWith( "data/", StringComparison.OrdinalIgnoreCase ) )
			f = "data/" + f;
		if ( !f.EndsWith( ".json", StringComparison.OrdinalIgnoreCase ) )
			f += ".json";
		return f;
	}

	[ConCmd( "tuning_reload", Help = "Re-read a data JSON through its catalog (tuning_reload animal_behaviors), or every data file with no argument." )]
	public static void ReloadCommand( string file = "" )
	{
		if ( string.IsNullOrWhiteSpace( file ) )
		{
			Log.Info( $"[TuningReload] re-read all {ReloadAll()} data files." );
			return;
		}

		if ( !ReloadFile( file ) )
			Log.Warning( $"[TuningReload] unknown data file '{file}'. Known: {string.Join( ", ", Reloaders.Keys )}" );
	}

	sealed class StampFile
	{
		[JsonPropertyName( "seq" )]
		public int Seq { get; set; }

		[JsonPropertyName( "edits" )]
		public List<StampEdit> Edits { get; set; }
	}

	sealed class StampEdit
	{
		[JsonPropertyName( "seq" )]
		public int Seq { get; set; }

		[JsonPropertyName( "file" )]
		public string File { get; set; }
	}
}

/// <summary>Runs <see cref="TuningDataReload.ApplyPendingEdits"/> when a play scene loads and every 2 s while it plays.</summary>
public sealed class TuningDataReloadSystem : GameObjectSystem
{
	const float CheckSeconds = 2f;
	RealTimeSince _sinceCheck;

	public TuningDataReloadSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.SceneLoaded, 0, Check, "TuningDataReloadOnLoad" );
		Listen( Stage.StartUpdate, 0, Tick, "TuningDataReload" );
	}

	void Tick()
	{
		if ( _sinceCheck < CheckSeconds )
			return;
		Check();
	}

	void Check()
	{
		_sinceCheck = 0;
		if ( Scene is null || !Scene.IsValid() || Scene.IsEditor )
			return;
		TuningDataReload.ApplyPendingEdits();
	}
}
