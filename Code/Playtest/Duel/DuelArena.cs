#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Human-like duel bots (Mark 2026-12-30: "make some bots that mimic how humans play the game so we can put them against
/// each other and find gaps in the combat system. I want to see if the game feels too spammy, if humans general reaction
/// speed is too fast for certain combat aspects"). Host / offline, in play mode:
/// <list type="bullet">
/// <item><c>duel_bots [styleA] [styleB] [rounds] [humanA] [humanB] [weapon] [stamina 0|1]</c> - two bot pawns fight rounds high
/// above the scene (like <c>combat_test</c>'s arena), bot against bot.</item>
/// <item><c>duel_matrix [rounds] [human] [weapon] [stamina]</c> - every play style against every play style.</item>
/// <item><c>duel_people [style] [rounds] [weapon] [stamina]</c> - casual / average / experienced against each other, one style.</item>
/// <item><c>duel_feral [style] [rounds] [human] [level] [weapon]</c> - a bot pawn against a feral scav on the ground 30 m in
/// front of the host's pawn, the scav on its normal brain at that difficulty level.</item>
/// <item><c>duel_stop</c> ends the run and writes the report; <c>duel_report</c> writes it now.</item>
/// </list>
/// The rules are the release rules the playtest bot plays by: playtest mode on (stamina drains, downed state), infinite
/// health off, slow motion off (all put back when the run ends); player swings cost no stamina as shipped (Mark 2026-12-17), <c>stamina 1</c> makes the two bot
/// pawns pay the way the scavs do. The playtest log runs too. Files: <c>FileSystem.Data/2Tgames/playtest/duel/</c>
/// (<see cref="DuelRecorder"/>, <see cref="DuelReport"/>); <c>Tools/combat_duel/duel_report.py</c> sums several runs.
/// </summary>
public sealed class DuelArena : Component
{
	const string Tag = "[Duel]";
	const string FeralPrefab = "prefabs/entity/scavT1.prefab";
	internal const string DefaultWeapon = "club_wood";

	static readonly Vector3 SkyOrigin = new( 4000f, 4000f, 30000f );

	sealed class Matchup
	{
		public string StyleA, HumanA, StyleB, HumanB;
		public bool Feral;
		public int FeralLevel;
	}

	enum Phase
	{
		Spawning,
		Fighting,
		Cooldown,
		Done
	}

	readonly List<Matchup> _matchups = new();
	int _roundsPerMatchup = 6;
	string _weapon = DefaultWeapon;
	bool _stamina;
	string _mode = "bots";
	int _seed = 1230;

	int _matchupIndex;
	int _roundInMatchup;
	int _roundNumber;
	Phase _phase = Phase.Done;
	double _phaseUntil;
	double _roundStartedAt;
	DuelSide _a, _b;
	GameObject _feralGo;
	readonly List<GameObject> _spawned = new();

	DuelRecorder _rec;
	bool _startedPlaytestLog;
	bool _hadPlaytestMode;
	bool _hadInfiniteHealth;
	bool _hadSlowMotion;
	float _slowMotionScale = 1f;
	bool _flagsSet;
	bool _reportWritten;

	static DuelArena _running;

	/// <summary>A duel run is going (the Dev tools buttons read it).</summary>
	public static bool Running => _running.IsValid();

	/// <summary>Dev tools: start <c>duel_matrix</c> with its defaults, or stop the run that is going.</summary>
	public static void ToggleMatrix()
	{
		if ( Running )
			ConCmdStop();
		else
			ConCmdMatrix();
	}

	/// <summary>Dev tools: start <c>duel_feral</c> with its defaults, or stop the run that is going.</summary>
	public static void ToggleFeral()
	{
		if ( Running )
			ConCmdStop();
		else
			ConCmdFeral();
	}

	// ── console ──────────────────────────────────────────────────────────────────────

	[ConCmd( "duel_bots" )]
	public static void ConCmdBots( string styleA = "spammer", string styleB = "blocker", int rounds = 10, string humanA = "average",
		string humanB = "average", string weapon = DefaultWeapon, int stamina = 0 )
	{
		var list = new List<Matchup> { new() { StyleA = styleA, HumanA = humanA, StyleB = styleB, HumanB = humanB } };
		Start( "bots", list, rounds, weapon, stamina != 0 );
	}

	[ConCmd( "duel_matrix" )]
	public static void ConCmdMatrix( int rounds = 6, string human = "average", string weapon = DefaultWeapon, int stamina = 0 )
	{
		var styles = DuelBotCatalog.AllStyles.Select( s => s.Name ).ToList();
		var list = new List<Matchup>();
		for ( var i = 0; i < styles.Count; i++ )
		{
			for ( var j = i; j < styles.Count; j++ )
				list.Add( new Matchup { StyleA = styles[i], HumanA = human, StyleB = styles[j], HumanB = human } );
		}

		Start( "matrix", list, rounds, weapon, stamina != 0 );
	}

	[ConCmd( "duel_people" )]
	public static void ConCmdPeople( string style = "mixed", int rounds = 6, string weapon = DefaultWeapon, int stamina = 0 )
	{
		var humans = DuelBotCatalog.AllHumans.Select( h => h.Name ).ToList();
		var list = new List<Matchup>();
		for ( var i = 0; i < humans.Count; i++ )
		{
			for ( var j = i; j < humans.Count; j++ )
				list.Add( new Matchup { StyleA = style, HumanA = humans[i], StyleB = style, HumanB = humans[j] } );
		}

		Start( "people", list, rounds, weapon, stamina != 0 );
	}

	[ConCmd( "duel_feral" )]
	public static void ConCmdFeral( string style = "mixed", int rounds = 6, string human = "average", int level = 1, string weapon = DefaultWeapon )
	{
		var list = new List<Matchup>
		{
			new() { StyleA = style, HumanA = human, Feral = true, FeralLevel = Math.Clamp( level, 1, ScavCombatStyleCatalog.LevelCount ) }
		};
		Start( "feral", list, rounds, weapon, false );
	}

	[ConCmd( "duel_stop" )]
	public static void ConCmdStop()
	{
		if ( _running.IsValid() )
			_running.Finish( "stopped" );
		else
			Log.Info( $"{Tag} no duel is running." );
	}

	[ConCmd( "duel_report" )]
	public static void ConCmdReport()
	{
		if ( _running.IsValid() && _running._rec is { } rec )
		{
			rec.Flush();
			DuelReport.Write( rec );
		}
		else
			Log.Info( $"{Tag} no duel is running (the report is written when a run ends)." );
	}

	static void Start( string mode, List<Matchup> matchups, int rounds, string weapon, bool stamina )
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( !scene.IsValid() || !Sandbox.Game.IsPlaying )
		{
			Log.Warning( $"{Tag} enter play mode first." );
			return;
		}

		if ( Networking.IsActive && !Networking.IsHost )
		{
			Log.Warning( $"{Tag} host only." );
			return;
		}

		if ( _running.IsValid() )
		{
			Log.Warning( $"{Tag} a duel is already running (duel_stop ends it)." );
			return;
		}

		foreach ( var m in matchups )
		{
			foreach ( var name in new[] { m.StyleA, m.Feral ? null : m.StyleB } )
			{
				if ( name is not null && !DuelBotCatalog.TryGetStyle( name, out _ ) )
				{
					Log.Warning( $"{Tag} no play style '{name}'. Styles: {string.Join( ", ", DuelBotCatalog.AllStyles.Select( s => s.Name ) )}" );
					return;
				}
			}
		}

		if ( !EquipmentCatalog.TryGet( weapon, out var profile ) || !BotHands.HasAction( profile, "PrimaryMelee" ) )
		{
			Log.Warning( $"{Tag} '{weapon}' is not a melee weapon." );
			return;
		}

		var go = scene.CreateObject();
		go.Name = "DuelArena";
		go.NetworkMode = NetworkMode.Never;
		var arena = go.Components.Create<DuelArena>();
		arena._mode = mode;
		arena._matchups.AddRange( matchups );
		arena._roundsPerMatchup = Math.Clamp( rounds, 1, 200 );
		arena._weapon = weapon;
		arena._stamina = stamina;
		_running = arena;
	}

	// ── run ──────────────────────────────────────────────────────────────────────────

	protected override void OnStart()
	{
		_rec = new DuelRecorder { Mode = _mode };
		SetPlaytestFlags();

		if ( CombatAuthority.Instance is null || !CombatAuthority.Instance.IsValid() )
			GameObject.Components.Create<CombatAuthority>();
		if ( VitalsAuthority.Instance is null || !VitalsAuthority.Instance.IsValid() )
			GameObject.Components.Create<VitalsAuthority>();

		if ( !PlaytestLog.Enabled )
		{
			PlaytestLog.Start();
			_startedPlaytestLog = PlaytestLog.Enabled;
		}

		_rec.Rules = $"playtest mode {(DevToolsSettings.PlaytestMode ? "on" : "off")}, infinite health {(DevToolsSettings.InfiniteHealth ? "on" : "off")}, "
		             + $"downed state {(DevToolsSettings.DownedState ? "on" : "off")}, player swings {(_stamina ? "cost stamina (stamina 1)" : "cost no stamina (as shipped)")}, "
		             + $"weapon {_weapon}, {_roundsPerMatchup} round(s) per matchup";
		DuelTap.Active = _rec;
		Log.Info( $"{Tag} {_mode}: {_matchups.Count} matchup(s) x {_roundsPerMatchup} round(s). {_rec.Rules}." );
		BeginRound();
	}

	void SetPlaytestFlags()
	{
		if ( !DevToolsSettings.CanChangeHostSettings )
			return;

		// The release rules the playtest bot plays by (BotRules): playtest mode (stamina drains, downed state), no infinite
		// health, full speed - reaction times are wall clock, so slow motion would make every person superhuman.
		_hadPlaytestMode = DevToolsSettings.PlaytestMode;
		_hadInfiniteHealth = DevToolsSettings.InfiniteHealth;
		_hadSlowMotion = DevToolsSettings.SlowMotion;
		_slowMotionScale = DevToolsSettings.SlowMotionScale;
		if ( !_hadPlaytestMode )
			DevToolsSettings.HostSetPlaytestMode( true );
		if ( _hadInfiniteHealth )
			DevToolsSettings.HostSetInfiniteHealth( false );
		if ( _hadSlowMotion )
			DevToolsSettings.HostSetSlowMotion( false );
		_flagsSet = true;
	}

	void RestorePlaytestFlags()
	{
		if ( !_flagsSet || !DevToolsSettings.CanChangeHostSettings )
			return;

		_flagsSet = false;
		if ( !_hadPlaytestMode )
			DevToolsSettings.HostSetPlaytestMode( false );
		if ( _hadInfiniteHealth )
			DevToolsSettings.HostSetInfiniteHealth( true );
		if ( _hadSlowMotion )
			DevToolsSettings.HostSetSlowMotion( true, _slowMotionScale );
	}

	Matchup Current => _matchupIndex < _matchups.Count ? _matchups[_matchupIndex] : null;

	void BeginRound()
	{
		var m = Current;
		if ( m is null )
		{
			Finish( "done" );
			return;
		}

		_roundNumber++;
		_roundInMatchup++;
		var seed = _seed + _roundNumber * 7919;
		Vector3 posA, posB, facingA;
		if ( m.Feral )
		{
			if ( !TryFindFeralGround( out posA, out facingA ) )
			{
				Finish( "no local pawn on the ground to stage the feral duel in front of" );
				return;
			}

			posB = GroundAt( posA + facingA * TerrainWorldUnits.MetersToEngine( 6f ) );
		}
		else
		{
			facingA = Vector3.Forward;
			var half = TerrainWorldUnits.MetersToEngine( 1.5f );
			posA = SkyOrigin - facingA * half;
			posB = SkyOrigin + facingA * half;
		}

		var goA = SpawnBotPawn( "Duel_A", posA, facingA );
		if ( goA is null )
		{
			Finish( $"could not clone {CombatTest.PawnPrefab}" );
			return;
		}

		GameObject goB;
		if ( m.Feral )
		{
			goB = EnemySpawnButton.HostSpawn( Scene, FeralPrefab, EnemyType.Scav, 1, posB, Rotation.LookAt( -facingA, Vector3.Up ) );
			if ( goB is not null )
			{
				if ( goB.Components.Get<EntityCombat>( FindMode.EverythingInSelfAndDescendants ) is { } ec )
					ec.DifficultyLevel = m.FeralLevel;
				goB.Name = $"Duel_feral_L{m.FeralLevel}";
				_spawned.Add( goB );
			}

			_feralGo = goB;
		}
		else
			goB = SpawnBotPawn( "Duel_B", posB, -facingA );

		if ( goB is null )
		{
			Finish( "could not spawn the opponent" );
			return;
		}

		var labelA = $"{m.StyleA}/{m.HumanA}";
		var labelB = m.Feral ? $"feral L{m.FeralLevel}" : $"{m.StyleB}/{m.HumanB}";
		if ( labelA == labelB )
		{
			labelA += " (A)";
			labelB += " (B)";
		}

		_a = MakeSide( 0, goA, labelA, m.StyleA, m.HumanA );
		_b = m.Feral ? MakeFeralSide( 1, goB, labelB ) : MakeSide( 1, goB, labelB, m.StyleB, m.HumanB );
		if ( _a is null || _b is null )
		{
			Finish( "a fighter is missing PlayerCombat / vitals" );
			return;
		}

		_a.Bot.Setup( new DuelHuman( DuelBotCatalog.Human( m.HumanA ), seed ), DuelBotCatalog.Style( m.StyleA ), _a, _b, _rec, m.Feral, Time.NowDouble );
		_b.Bot?.Setup( new DuelHuman( DuelBotCatalog.Human( m.HumanB ), seed + 1 ), DuelBotCatalog.Style( m.StyleB ), _b, _a, _rec, false, Time.NowDouble );

		_phase = Phase.Spawning;
		_phaseUntil = Time.NowDouble + 2.0;
	}

	GameObject SpawnBotPawn( string name, Vector3 position, Vector3 facing )
	{
		var template = BuildPrefabUtility.GetTemplate( CombatTest.PawnPrefab );
		if ( template is null )
			return null;

		var yaw = MathF.Atan2( facing.y, facing.x ) * 180f / MathF.PI;
		var go = template.Clone( new Transform( position, Rotation.FromYaw( yaw ) ), name: name );
		go.NetworkMode = NetworkMode.Never;
		CombatTest.MakeScripted( go );
		// As shipped a player's fighting costs no stamina (Mark 2026-12-17); stamina 1 makes them pay the way scavs do.
		if ( go.Components.Get<PlayerCombat>() is { } pc )
			pc.PlayerCombatUsesStamina = _stamina;
		go.Components.Create<DuelFighter>();
		_spawned.Add( go );
		return go;
	}

	DuelSide MakeSide( int index, GameObject go, string label, string style, string human )
	{
		var pc = go.Components.Get<PlayerCombat>();
		var pv = go.Components.Get<PlayerVitals>();
		var bot = go.Components.Get<DuelFighter>();
		if ( pc is null || pv is null || bot is null )
			return null;
		return new DuelSide { Index = index, Root = go, Combat = pc, PlayerVitals = pv, Bot = bot, Label = label, Style = style, Human = human };
	}

	static DuelSide MakeFeralSide( int index, GameObject go, string label )
	{
		var pc = go.Components.Get<PlayerCombat>( FindMode.EverythingInSelfAndDescendants );
		var ev = go.Components.Get<EntityVitals>( FindMode.EverythingInSelfAndDescendants );
		if ( pc is null || ev is null )
			return null;
		return new DuelSide { Index = index, Root = go, Combat = pc, EntityVitals = ev, Label = label, Style = "feral", Human = "feral" };
	}

	/// <summary>The duel ground: 30 m in front of the host's own pawn (so the feral picks the bot, not the player), on the terrain.</summary>
	bool TryFindFeralGround( out Vector3 position, out Vector3 facing )
	{
		position = default;
		facing = Vector3.Forward;
		PlayerVitals pawn = null;
		foreach ( var v in Scene.GetAllComponents<PlayerVitals>() )
		{
			if ( !v.IsProxy && v.Components.Get<PlayerController>() is { Enabled: true } )
				pawn = v;
		}

		if ( pawn is null )
			return false;

		var forward = pawn.WorldRotation.Forward.WithZ( 0f );
		facing = forward.LengthSquared < 1e-6f ? Vector3.Forward : forward.Normal;
		position = GroundAt( pawn.WorldPosition + facing * TerrainWorldUnits.MetersToEngine( 30f ) );
		return true;
	}

	Vector3 GroundAt( Vector3 p )
	{
		var tr = Scene.Trace.Ray( p.WithZ( p.z + 800f ), p.WithZ( p.z - 1600f ) )
			.WithoutTags( "player", "trigger" )
			.Run();
		return tr.Hit ? tr.HitPosition : p;
	}

	protected override void OnUpdate()
	{
		var now = Time.NowDouble;
		switch ( _phase )
		{
			case Phase.Spawning:
				TickSpawning( now );
				break;
			case Phase.Fighting:
				TickFighting( now );
				break;
			case Phase.Cooldown:
				if ( now >= _phaseUntil )
				{
					ClearPawns();
					if ( _roundInMatchup >= _roundsPerMatchup )
					{
						_matchupIndex++;
						_roundInMatchup = 0;
					}

					BeginRound();
				}

				break;
		}
	}

	void TickSpawning( double now )
	{
		// Hotbar / equipment wire up in OnStart, which can land a few frames after the clone.
		var armedA = EquipWeapon( _a.Root, _weapon );
		var armedB = _b.IsFeral || EquipWeapon( _b.Root, _weapon );
		if ( !(armedA && armedB) )
		{
			if ( now > _phaseUntil )
				Finish( $"could not equip {_weapon} from the hotbar" );
			return;
		}

		_a.PlayerVitals?.HostArenaRestoreAndTeleport( _a.Root.WorldPosition, _a.Root.WorldRotation );
		_b.PlayerVitals?.HostArenaRestoreAndTeleport( _b.Root.WorldPosition, _b.Root.WorldRotation );
		_a.Combat.TestResetExchange();
		if ( !_b.IsFeral )
			_b.Combat.TestResetExchange();

		_rec.BeginRound( _roundNumber, _a, _b, now );
		_roundStartedAt = now;
		_phase = Phase.Fighting;
	}

	void TickFighting( double now )
	{
		var dt = Time.Delta;
		_a.Bot?.Tick( now, dt );
		_b.Bot?.Tick( now, dt );
		_rec.Poll( now );

		var timeout = Current?.Feral == true ? 90.0 : 60.0;
		var aDown = _a.IsDown;
		var bDown = _b.IsDown;
		string reason = null;
		var winner = -1;
		if ( aDown && bDown )
			reason = "both down";
		else if ( bDown )
		{
			winner = 0;
			reason = $"{_b.Label} down";
		}
		else if ( aDown )
		{
			winner = 1;
			reason = $"{_a.Label} down";
		}
		else if ( now - _roundStartedAt > timeout )
			reason = $"timeout ({timeout:0} s)";

		if ( reason is null )
			return;

		_a.Bot?.StopAll();
		_b.Bot?.StopAll();
		_rec.EndRound( winner, reason, now );
		Log.Info( $"{Tag} round {_roundNumber}: {_a.Label} vs {_b.Label} - {reason} after {now - _roundStartedAt:0.0} s "
		          + $"(hp {_a.Health:0} / {_b.Health:0})" );
		_phase = Phase.Cooldown;
		_phaseUntil = now + 0.75;
	}

	/// <summary>Weapon into hotbar slot 0 and equipped from there, the way a number key equips it (as <c>combat_test</c> does).</summary>
	static bool EquipWeapon( GameObject go, string weaponId )
	{
		if ( !go.IsValid() )
			return false;
		var hotbar = go.Components.Get<PlayerHotbar>();
		var equipment = go.Components.Get<PlayerEquipment>();
		if ( hotbar is null || equipment is null )
			return false;

		if ( go.Components.Get<PlayerEquippedItem>() is { } already && already.HasAction( EquippedItemActions.PrimaryMelee ) )
			return true;

		hotbar.SetBinding( 0, weaponId );
		hotbar.SetActiveSlot( 0 );
		if ( hotbar.GetSlot( 0 ).IsEmpty && hotbar.TryAddResourcePickup( weaponId, 1 ) != 0 )
			return false;

		equipment.EquipFromHotbarSlot( 0 );
		return go.Components.Get<PlayerEquippedItem>() is { } held && held.HasAction( EquippedItemActions.PrimaryMelee );
	}

	void ClearPawns()
	{
		foreach ( var go in _spawned )
		{
			if ( go.IsValid() )
				go.Destroy();
		}

		_spawned.Clear();
		_feralGo = null;
		_a = _b = null;
	}

	void Finish( string why )
	{
		if ( _phase == Phase.Done && _reportWritten )
			return;

		if ( _phase == Phase.Fighting && _a is not null && _b is not null )
			_rec.EndRound( -1, $"run ended ({why})", Time.NowDouble );

		_phase = Phase.Done;
		ClearPawns();
		WriteReport( why );
		GameObject.Destroy();
	}

	void WriteReport( string why )
	{
		if ( _reportWritten || _rec is null )
			return;
		_reportWritten = true;
		_rec.Notes.Add( $"Run ended: {why}." );
		_rec.Flush();
		DuelReport.Write( _rec );
		Log.Info( $"{Tag} RESULT {_mode}: {_rec.Rounds.Count} round(s), {_rec.Swings.Count} swings ({why}). "
		          + $"Report data/{_rec.ReportPath}, events data/{_rec.JsonlPath}" );
	}

	protected override void OnDestroy()
	{
		ClearPawns();
		WriteReport( "the arena was removed" );
		if ( DuelTap.Active == _rec )
			DuelTap.Active = null;
		RestorePlaytestFlags();
		if ( _startedPlaytestLog && PlaytestLog.Enabled )
			PlaytestLog.Stop();
		if ( _running == this )
			_running = null;
	}
}
