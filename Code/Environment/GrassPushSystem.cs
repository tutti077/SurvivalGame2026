using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// Grass bends away from whoever walks through it (Mark 2026-12-28, playtest notes: "Can you make it so grass moves away
/// from the player as they walk on it?"). Every frame this picks up to <see cref="MaxSlots"/> pushers near the camera,
/// players first (every enabled pawn, <see cref="PlayerMovement.WaterRippleMakers"/>), then animals, ferals and robots, and
/// publishes them as <c>GrassPusher0..7</c> (xyz = the feet, engine units; w = radius, 0 = empty slot) plus
/// <c>GrassPushParams</c> (x = tip bend in degrees, y = vertical reach in engine units). grass_blade.shader bends each
/// blade away from them about its root. Like the wind (<see cref="WindSystem"/>), the values go on
/// <see cref="Scene.RenderAttributes"/> AND on the wind materials, because Clutter batches do not read the scene's
/// attributes. They are written only when one changes: any changing value the grass shader reads costs the engine's grass
/// clutter per batch (KNOWLEDGE [performance][grass], 2026-12-23), so standing still costs nothing extra.
/// Client-local: every machine bends its own grass from the pawns and creatures it sees. Tuning:
/// <c>data/grass_push.json</c>; console <c>grass_push [0|1|reload]</c>.
/// </summary>
public sealed class GrassPushSystem : GameObjectSystem
{
	const string FilePath = "data/grass_push.json";

	/// <summary>Pusher slots in grass_blade.shader.</summary>
	public const int MaxSlots = 8;

	static readonly string[] AttrPushers = { "GrassPusher0", "GrassPusher1", "GrassPusher2", "GrassPusher3", "GrassPusher4", "GrassPusher5", "GrassPusher6", "GrassPusher7" };
	const string AttrParams = "GrassPushParams";

	/// <summary>Creatures near the camera are looked up this often; their positions are read every frame.</summary>
	const float CreatureRefreshSeconds = 0.5f;

	sealed class Settings
	{
		public bool Enabled { get; set; } = true;
		public int MaxPushers { get; set; } = MaxSlots;
		public float RangeMeters { get; set; } = 40f;
		public float PlayerRadiusMeters { get; set; } = 1.2f;
		public bool Creatures { get; set; } = true;
		public float CreatureRadiusMeters { get; set; } = 1f;
		public float BendDegrees { get; set; } = 70f;
		public float VerticalReachMeters { get; set; } = 1.2f;
	}

	static Settings _settings;

	/// <summary>Console <c>grass_push 0 / 1</c>: on top of the file's <c>enabled</c> (both must be on).</summary>
	public static bool Enabled { get; set; } = true;

	readonly Vector4[] _values = new Vector4[MaxSlots];
	readonly Vector4[] _published = new Vector4[MaxSlots];
	Vector4 _publishedParams;
	bool _havePublished;
	/// <summary>The wind materials last written, so <see cref="Dispose"/> can empty them once the wind system is gone.</summary>
	List<Material> _publishedMaterials;

	readonly List<(float Dist, Vector4 Value)> _pick = new();
	readonly List<GameObject> _creatures = new();
	TimeSince _sinceCreatureRefresh = 999f;

	public GrassPushSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 10, Tick, "GrassPush" );
	}

	static Settings Current
	{
		get
		{
			_settings ??= Load();
			return _settings;
		}
	}

	static Settings Load()
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
			{
				Log.Warning( $"[GrassPush] {FilePath} missing: defaults" );
				return new Settings();
			}
			return JsonSerializer.Deserialize<Settings>( FileSystem.Mounted.ReadAllText( FilePath ), JsonOptions ) ?? new Settings();
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[GrassPush] Failed to load {FilePath}: {ex.Message}" );
			return new Settings();
		}
	}

	void Tick()
	{
		if ( Scene is null || !Scene.IsValid() || Scene.IsEditor || Application.IsHeadless )
			return;

		var settings = Current;
		Array.Clear( _values, 0, _values.Length );
		var camera = Scene.Camera;
		if ( Enabled && settings.Enabled && camera is not null && camera.IsValid() )
			Gather( settings, camera.WorldPosition );

		var bendParams = new Vector4(
			Math.Clamp( settings.BendDegrees, 0f, 90f ),
			TerrainWorldUnits.MetersToEngine( Math.Max( 0.1f, settings.VerticalReachMeters ) ),
			0f,
			0f );
		Publish( bendParams );
	}

	/// <summary>Fills <see cref="_values"/>: players nearest the camera first, then creatures, within the range.</summary>
	void Gather( Settings settings, Vector3 cam )
	{
		var range = TerrainWorldUnits.MetersToEngine( Math.Max( 1f, settings.RangeMeters ) );
		var slots = Math.Clamp( settings.MaxPushers, 0, MaxSlots );

		_pick.Clear();
		var playerRadius = TerrainWorldUnits.MetersToEngine( Math.Max( 0.1f, settings.PlayerRadiusMeters ) );
		foreach ( var pawn in PlayerMovement.WaterRippleMakers )
		{
			if ( pawn is null || !pawn.IsValid() )
				continue;
			var pos = pawn.WorldPosition;
			var d = pos.Distance( cam );
			if ( d <= range )
				_pick.Add( (d, new Vector4( pos.x, pos.y, pos.z, playerRadius )) );
		}
		var n = TakeNearest( 0, slots );

		if ( !settings.Creatures || n >= slots )
			return;

		if ( _sinceCreatureRefresh > CreatureRefreshSeconds )
		{
			_sinceCreatureRefresh = 0f;
			RefreshCreatures( cam, range * 1.25f );
		}

		_pick.Clear();
		var creatureRadius = TerrainWorldUnits.MetersToEngine( Math.Max( 0.1f, settings.CreatureRadiusMeters ) );
		foreach ( var go in _creatures )
		{
			if ( go is null || !go.IsValid() || !go.Active )
				continue;
			var pos = go.WorldPosition;
			var d = pos.Distance( cam );
			if ( d <= range )
				_pick.Add( (d, new Vector4( pos.x, pos.y, pos.z, creatureRadius )) );
		}
		TakeNearest( n, slots );
	}

	int TakeNearest( int n, int slots )
	{
		_pick.Sort( ( a, b ) => a.Dist.CompareTo( b.Dist ) );
		for ( var k = 0; k < _pick.Count && n < slots; k++ )
			_values[n++] = _pick[k].Value;
		return n;
	}

	/// <summary>Animals and ferals / robots within reach of the camera, a scene walk twice a second instead of every frame.</summary>
	void RefreshCreatures( Vector3 cam, float reach )
	{
		_creatures.Clear();
		foreach ( var animal in Scene.GetAllComponents<AnimalBrain>() )
		{
			if ( animal is not null && animal.IsValid() && animal.Active && animal.WorldPosition.Distance( cam ) <= reach )
				_creatures.Add( animal.GameObject );
		}
		foreach ( var brain in Scene.GetAllComponents<EntityBrain>() )
		{
			if ( brain is not null && brain.IsValid() && brain.Active && brain.WorldPosition.Distance( cam ) <= reach )
				_creatures.Add( brain.GameObject );
		}
	}

	void Publish( Vector4 bendParams )
	{
		if ( _havePublished && SameAsPublished( bendParams ) )
			return;

		_havePublished = true;
		_publishedParams = bendParams;
		Array.Copy( _values, _published, MaxSlots );

		var attrs = Scene.RenderAttributes;
		attrs.Set( AttrParams, bendParams );
		for ( var i = 0; i < MaxSlots; i++ )
			attrs.Set( AttrPushers[i], _values[i] );

		_publishedMaterials = WindSystem.Current is { } wind && wind.IsValid() && wind.Scene == Scene ? wind.WindMaterials : null;
		SetOnMaterials( _publishedMaterials, bendParams );
	}

	void SetOnMaterials( List<Material> materials, Vector4 bendParams )
	{
		if ( materials is null )
			return;

		foreach ( var material in materials )
		{
			if ( material is null || !material.IsValid )
				continue;

			material.Set( AttrParams, bendParams );
			for ( var i = 0; i < MaxSlots; i++ )
				material.Set( AttrPushers[i], _values[i] );
		}
	}

	/// <summary>Nothing moved more than 1 mm (engine units are 2.5 cm, so 0.04 u): no write.</summary>
	bool SameAsPublished( Vector4 bendParams )
	{
		if ( !Close( bendParams, _publishedParams ) )
			return false;
		for ( var i = 0; i < MaxSlots; i++ )
		{
			if ( !Close( _values[i], _published[i] ) )
				return false;
		}
		return true;
	}

	static bool Close( Vector4 a, Vector4 b )
		=> MathF.Abs( a.x - b.x ) < 0.04f && MathF.Abs( a.y - b.y ) < 0.04f && MathF.Abs( a.z - b.z ) < 0.04f && MathF.Abs( a.w - b.w ) < 0.04f;

	public override void Dispose()
	{
		// Leave no pushers behind: the materials are shared assets and outlive the scene (play stop, scene unload), so the
		// editor's grass would stay bent round the last spots.
		Array.Clear( _values, 0, _values.Length );
		if ( _havePublished )
		{
			SetOnMaterials( _publishedMaterials, _publishedParams );
			if ( Scene is not null && Scene.IsValid() )
			{
				for ( var i = 0; i < MaxSlots; i++ )
					Scene.RenderAttributes.Set( AttrPushers[i], Vector4.Zero );
			}
		}
		base.Dispose();
	}

	/// <summary>Usage: <c>grass_push</c> toggles, <c>grass_push 0 / 1</c> sets, <c>grass_push reload</c> re-reads data/grass_push.json.</summary>
	[ConCmd( "grass_push" )]
	static void GrassPushCommand( string arg = "" )
	{
		if ( string.Equals( arg, "reload", StringComparison.OrdinalIgnoreCase ) )
			_settings = Load();
		else if ( arg == "0" || arg == "1" )
			Enabled = arg == "1";
		else
			Enabled = !Enabled;

		var s = Current;
		Log.Info( $"[GrassPush] {(Enabled && s.Enabled ? "ON" : "OFF")} (console {(Enabled ? "on" : "off")}, file {(s.Enabled ? "on" : "off")}): {s.MaxPushers} slots, {s.RangeMeters:0} m, player {s.PlayerRadiusMeters:0.0} m, creatures {(s.Creatures ? $"{s.CreatureRadiusMeters:0.0} m" : "off")}, bend {s.BendDegrees:0} deg" );
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};
}
