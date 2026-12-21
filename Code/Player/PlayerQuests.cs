using System;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Per-pawn bridge between gameplay and <see cref="QuestTracker"/> (client-local progress).
/// <list type="bullet">
/// <item><see cref="HostReport"/> — host-validated actions (craft, kill, build, grapple): the host
/// calls it on the acting pawn; it lands on the owning client via <see cref="RpcOwnerReport"/>.</item>
/// <item><see cref="OwnerReport"/> — actions the owner already knows locally (wingsuit, augment install).</item>
/// <item>Pickups come from <see cref="PlayerInventory.ResourcePickedUp"/>, which is already owner-side.</item>
/// <item>Biome entry is polled once a second from the pawn position (owner only), and only while a quest waits on it.</item>
/// </list>
/// <para>
/// Reports are gated (Mark 2026-11-30): <see cref="Wants"/> is true only for event ids an active quest still listens
/// for (<see cref="QuestTracker.IsListening"/>). The owner reports that set to the host whenever it changes, so host
/// emitters skip finished quests' events without an RPC. Rewards (<see cref="QuestReward"/>) are paid here when a
/// quest completes: recipes on the owner's machine, items by the host, once per quest (the save marks them paid).
/// </para>
/// Authored on <c>basicplayer.prefab</c>.
/// </summary>
[Title( "Player Quests" )]
public sealed class PlayerQuests : Component
{
	[Property] public bool LogQuests { get; set; }

	/// <summary>How often the owner samples which biome the pawn stands in.</summary>
	[Property, Title( "Biome Poll Seconds" )] public float BiomePollSeconds { get; set; } = 1f;

	PlayerInventory _inventory;
	TerrainWorldManager _world;
	bool _worldSearched;
	TimeSince _sinceBiomePoll;
	TerrainPreviewBiomeId _lastBiome = TerrainPreviewBiomeId.None;

	bool HasHostAuthority =>
		GameObject.Network is not { Active: true } || Networking.IsHost;

	bool IsLocalManagingClient()
	{
		if ( GameObject.Network is not { Active: true } )
			return true;

		if ( GameObject.Network.Owner is not { } owner )
			return Networking.IsHost;

		return ConnectionIdentity.SameClient( owner, Connection.Local );
	}

	bool _ownerBound;

	/// <summary>Host copy of the owner's listened event ids (<see cref="RpcHostListened"/>). Game-type set: hotload-safe.</summary>
	readonly RecipeIdSet _hostListened = new();
	bool _hostListenedReported;

	/// <summary>Host: quest item rewards already paid this host session, keyed "steamid:questId" — a claim pays once.</summary>
	static readonly RecipeIdSet HostPaidClaims = new();

	protected override void OnStart()
	{
		base.OnStart();
		EnsureOwnerBound();
	}

	protected override void OnDestroy()
	{
		if ( _inventory is not null )
			_inventory.ResourcePickedUp -= OnResourcePickedUp;

		if ( _ownerBound )
		{
			QuestTracker.ListenedChanged -= ReportListenedToHost;
			QuestTracker.QuestCompleted -= OnQuestCompleted;
		}

		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		if ( !EnsureOwnerBound() )
			return;

		TickBiomeEntry();
	}

	/// <summary>Owner-side wiring, done once ownership is known (may be after OnStart on late-joining clients).</summary>
	bool EnsureOwnerBound()
	{
		if ( _ownerBound )
			return true;

		if ( !IsLocalManagingClient() )
			return false;

		_ownerBound = true;
		QuestTracker.EnsureLoaded();

		_inventory = Components.Get<PlayerInventory>();
		if ( _inventory is not null )
			_inventory.ResourcePickedUp += OnResourcePickedUp;

		QuestTracker.ListenedChanged += ReportListenedToHost;
		QuestTracker.QuestCompleted += OnQuestCompleted;
		ReportListenedToHost();

		// Quests completed with no pawn bound (or before rewards existed) pay now.
		foreach ( var quest in QuestTracker.UnpaidCompleted() )
			PayRewards( quest );

		return true;
	}

	/// <summary>
	/// Should an emitter report <paramref name="eventId"/> for this pawn? The owner asks its tracker; the host asks the set
	/// the owner reported (everything passes until the first report arrives, so nothing is lost on join).
	/// </summary>
	public bool Wants( string eventId )
	{
		if ( string.IsNullOrWhiteSpace( eventId ) )
			return false;

		if ( IsLocalManagingClient() )
			return QuestTracker.IsListening( eventId );

		return !_hostListenedReported || _hostListened.Contains( eventId );
	}

	void ReportListenedToHost()
	{
		if ( GameObject.Network is not { Active: true } || Networking.IsHost )
			return;

		RpcHostListened( QuestTracker.ListenedKey );
	}

	[Rpc.Host( NetFlags.Reliable )]
	void RpcHostListened( string joinedIds )
	{
		if ( !Networking.IsHost )
			return;

		if ( Rpc.Caller is { } caller && GameObject.Network is { Active: true, Owner: { } owner } && caller.Id != owner.Id )
			return;

		_hostListened.Clear();
		foreach ( var id in (joinedIds ?? string.Empty).Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) )
			_hostListened.Add( id );
		_hostListenedReported = true;
	}

	/// <summary>Host-side emitters call this on the acting pawn; the report is delivered to the owner.</summary>
	public void HostReport( string eventId, string match = null, int amount = 1 )
	{
		if ( !HasHostAuthority || amount <= 0 || !Wants( eventId ) )
			return;

		if ( IsLocalManagingClient() )
		{
			Deliver( eventId, match, amount );
			return;
		}

		if ( GameObject.Network is { Active: true } && Networking.IsHost && GameObject.Network.Owner is not null )
			RpcOwnerReport( eventId, match ?? string.Empty, amount );
	}

	/// <summary>Owner-side emitters (movement, UI) call this directly; proxies ignore it.</summary>
	public void OwnerReport( string eventId, string match = null, int amount = 1 )
	{
		if ( !IsLocalManagingClient() || amount <= 0 || !QuestTracker.IsListening( eventId ) )
			return;

		Deliver( eventId, match, amount );
	}

	[Rpc.Owner]
	void RpcOwnerReport( string eventId, string match, int amount )
	{
		if ( !IsLocalManagingClient() )
			return;

		Deliver( eventId, match, amount );
	}

	void Deliver( string eventId, string match, int amount )
	{
		if ( LogQuests )
			Log.Info( $"[PlayerQuests] {GameObject.Name}: {eventId} '{match}' x{amount}" );

		QuestTracker.Report( eventId, match, amount );
	}

	void OnResourcePickedUp( ResourcePickupNotice notice )
	{
		if ( notice.Amount <= 0 || string.IsNullOrWhiteSpace( notice.ResourceId ) )
			return;

		if ( QuestTracker.IsListening( QuestEventIds.ResourceCollected ) )
			Deliver( QuestEventIds.ResourceCollected, notice.ResourceId, notice.Amount );

		if ( QuestTracker.IsListening( QuestEventIds.FoodCollected ) && FoodCatalog.IsEdible( notice.ResourceId ) )
			Deliver( QuestEventIds.FoodCollected, notice.ResourceId, notice.Amount );
	}

	// ---- Rewards ----------------------------------------------------------------------------

	void OnQuestCompleted( QuestDefinition quest ) => PayRewards( quest );

	/// <summary>Owner: pay <paramref name="quest"/>'s rewards once — recipes here, items through the host — and mark them paid.</summary>
	void PayRewards( QuestDefinition quest )
	{
		if ( quest is null || !IsLocalManagingClient() )
			return;

		var hasItems = false;
		foreach ( var reward in quest.Rewards )
		{
			if ( reward.IsRecipe )
				RecipeKnowledge.Award( reward.Recipe );
			hasItems |= reward.IsItem;
		}

		if ( hasItems )
		{
			if ( HasHostAuthority )
				HostPayItemRewards( quest.Id, Connection.Local );
			else
				RpcHostClaimItemRewards( quest.Id );
		}

		QuestTracker.MarkRewarded( quest.Id );

		if ( LogQuests )
			Log.Info( $"[PlayerQuests] {GameObject.Name}: rewards paid for '{quest.Id}'." );
	}

	/// <summary>Host / offline: forget the paid claims (<c>quests_reset</c> on the host, so a replayed chain pays again).</summary>
	public static void HostClearPaidClaims()
	{
		if ( Networking.IsActive && !Networking.IsHost )
			return;

		HostPaidClaims.Clear();
	}

	/// <summary>Host / offline: forget every player's paid claim for one quest (a per-quest <c>progressReset</c>), so it pays again.</summary>
	public static void HostClearPaidClaimsFor( string questId )
	{
		if ( string.IsNullOrWhiteSpace( questId ) || Networking.IsActive && !Networking.IsHost )
			return;

		var suffix = ":" + questId.Trim();
		foreach ( var claim in HostPaidClaims.Ids.ToList() )
		{
			if ( claim.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) )
				HostPaidClaims.Remove( claim );
		}
	}

	[Rpc.Host( NetFlags.Reliable )]
	void RpcHostClaimItemRewards( string questId )
	{
		if ( !Networking.IsHost )
			return;

		if ( Rpc.Caller is not { } caller || GameObject.Network is not { Active: true, Owner: { } owner } || caller.Id != owner.Id )
			return;

		HostPayItemRewards( questId, caller );
	}

	/// <summary>
	/// Host: add <paramref name="questId"/>'s item rewards to this pawn (at the feet when the bag is full). The items come
	/// from the host's own quests.json, never from the client, and each player is paid once per quest this host session.
	/// </summary>
	void HostPayItemRewards( string questId, Connection player )
	{
		var quest = QuestCatalog.Get( questId );
		if ( quest is null )
			return;

		var claim = $"{player?.SteamId.ValueUnsigned ?? 0UL}:{quest.Id}";
		if ( !HostPaidClaims.Add( claim ) )
			return;

		var inventory = Components.Get<PlayerInventory>();
		foreach ( var reward in quest.Rewards )
		{
			if ( !reward.IsItem )
				continue;

			if ( inventory is not null && inventory.HostCanFitResource( reward.Item, reward.ItemCount )
			     && inventory.HostTryAddResource( reward.Item, reward.ItemCount ) )
				continue;

			HeldStackWorldDrop.TrySpawnWorldDrop( Scene, reward.Item, reward.ItemCount,
				GameObject.WorldPosition + Vector3.Up * 40f, GameObject );
		}
	}

	// ---- Kills ------------------------------------------------------------------------------

	/// <summary>
	/// Host: an entity died from <paramref name="attacker"/>. Resolves the killer's pawn and species id. A boss reports its
	/// <see cref="BossEntity.BossId"/> as well, so "Kill the Feral Chieftain" (match <c>feral_chieftain</c>) can complete
	/// while the chieftain still counts as a scav.
	/// </summary>
	public static void HostReportKill( Component victim, Component attacker )
	{
		var quests = FindOnAttacker( attacker );
		if ( quests is null || !quests.Wants( QuestEventIds.EntityKilled ) )
			return;

		var kind = ResolveKillKind( victim );
		if ( !string.IsNullOrWhiteSpace( kind ) )
			quests.HostReport( QuestEventIds.EntityKilled, kind );

		var boss = victim is not null && victim.IsValid() ? victim.Components.Get<BossEntity>( FindMode.EverythingInSelfAndAncestors ) : null;
		if ( boss is not null && !string.IsNullOrWhiteSpace( boss.BossId ) && !string.Equals( boss.BossId, kind, StringComparison.OrdinalIgnoreCase ) )
			quests.HostReport( QuestEventIds.EntityKilled, boss.BossId );
	}

	/// <summary>The <see cref="PlayerQuests"/> on the pawn that owns <paramref name="attacker"/> (arrow → shooter, melee → combat).</summary>
	public static PlayerQuests FindOnAttacker( Component attacker )
	{
		if ( attacker is null || !attacker.IsValid() || !attacker.GameObject.IsValid() )
			return null;

		return attacker.Components.Get<PlayerQuests>( FindMode.EverythingInSelfAndAncestors );
	}

	static string ResolveKillKind( Component victim )
	{
		if ( victim is null || !victim.IsValid() || !victim.GameObject.IsValid() )
			return null;

		var animal = victim.Components.Get<AnimalBrain>( FindMode.EverythingInSelfAndAncestors );
		if ( animal is not null )
			return animal.Species.ToString().ToLowerInvariant();

		var vitals = victim as EntityVitals
		             ?? victim.Components.Get<EntityVitals>( FindMode.EverythingInSelfAndAncestors );
		return vitals?.EnemyType.ToString().ToLowerInvariant();
	}

	// ---- Biome entry ------------------------------------------------------------------------

	void TickBiomeEntry()
	{
		if ( _sinceBiomePoll < Math.Max( 0.25f, BiomePollSeconds ) )
			return;

		// No terrain sampling at all while no active quest waits on a biome.
		if ( !QuestTracker.IsListening( QuestEventIds.BiomeEntered ) )
		{
			_sinceBiomePoll = 0f;
			_lastBiome = TerrainPreviewBiomeId.None;
			return;
		}

		_sinceBiomePoll = 0f;

		if ( !_worldSearched )
		{
			_worldSearched = true;
			_world = Scene?.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		}

		if ( _world is null || !_world.IsValid() )
			return;

		var settings = _world.BuildGenerationSettings();
		if ( settings is null )
			return;

		var pos = GameObject.WorldPosition;
		var wx = TerrainWorldUnits.EngineToMeters( pos.x );
		var wy = TerrainWorldUnits.EngineToMeters( pos.y );

		var backend = TerrainPreviewBackendRegistry.Active;
		var sample = backend is not null
			? backend.Sample( settings, wx, wy )
			: TerrainPreviewPipeline.Sample( settings, wx, wy );

		if ( !sample.IsInsideWorld )
			return;

		var biome = TerrainShorelineDisplay.IsDisplayWaterColor( settings, wx, wy )
			? TerrainPreviewBiomeId.Water
			: TerrainPreviewBiomeResolver.ResolveLandOverlay( settings, sample, wx, wy ).BiomeId;

		if ( biome == _lastBiome )
			return;

		_lastBiome = biome;
		if ( biome == TerrainPreviewBiomeId.None )
			return;

		Deliver( QuestEventIds.BiomeEntered, biome.ToString(), 1 );
	}
}
