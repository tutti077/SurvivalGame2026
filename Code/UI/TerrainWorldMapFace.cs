using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Shared biome-map face for HUD minimap and Map menu.
/// Prefer a file-backed UI texture — <c>Bitmap.ToTexture</c> often fails as a Panel background.
/// Without a <see cref="TerrainWorldManager"/> (hand-built test scenes) it is a plain local radar
/// centered on the camera, so world markers still have somewhere to show. Markers: the viewer's
/// cross + heading, the red ring around a base under raid (<see cref="BaseRaidSession"/>), and the
/// player's own markup (<see cref="LocalMapMarkup"/>: pins at a constant screen size, pen strokes
/// as rotated segments, crew pings). Markup lives on a world-anchored layer inside the zoom stage,
/// so panning the radar or zooming the map moves one panel, not every pin.
/// </summary>
public sealed class TerrainWorldMapFace
{
	public const float DefaultMinimapSize = 180f;

	/// <summary>True on the corner minimap: it reads <see cref="TerrainMinimapZoom.HudLevel"/>, the Map page reads <see cref="TerrainMinimapZoom.Level"/>.</summary>
	public bool UsesHudZoom { get; init; }

	float ZoomLevel => UsesHudZoom ? TerrainMinimapZoom.HudLevel : TerrainMinimapZoom.Level;

	/// <summary>Local radar (no TerrainWorld): meters across the face at the widest zoom.</summary>
	const float LocalRadarSpanMeters = 2400f;
	/// <summary>The raid ring never shrinks below this on screen, however far out the map is zoomed.</summary>
	const float RaidRingMinPixels = 14f;
	/// <summary>Pins keep this size on screen at every zoom.</summary>
	public const float PinSizePixels = 28f;
	const float PinLabelWidth = 120f;
	const float StrokeMinPixels = 1.5f;
	const float PingSizePixels = 34f;

	sealed class PinView
	{
		public Guid Id;
		public Panel Root;
	}

	Panel _host;
	Panel _zoomStage;
	Image _mapImage;
	/// <summary>Fog of war over the map image (<see cref="MapDiscovery"/>, dev toggle), under the pins.</summary>
	Image _fogImage;
	Texture _boundFog;
	Panel _mapFallback;
	Label _placeholder;
	Panel _markerCrossH;
	Panel _markerCrossV;
	Panel _heading;
	Panel _raidRing;
	Panel _worldLayer;
	Panel _dungeonLayer;
	Panel _strokeLayer;
	Panel _pinLayer;
	Panel _pingLayer;
	Panel _crewLayer;
	float _sizePixels;
	bool _fillParent;
	bool _showPinNames;
	TerrainWorldManager _manager;
	TerrainPreviewSettings _settings;
	Texture _boundTexture;
	float _appliedZoom = -1f;
	float _appliedStagePixels = -1f;
	/// <summary>Drag offset from the player-centred view, in map UV; clamped to the map in <see cref="ApplyZoomLayout"/>.</summary>
	Vector2 _panUv;
	Vector2 _lastFocusUv = new( -1f, -1f );
	Vector2 _radarOriginMeters;
	bool _radarMode;
	int _builtMarkupVersion = -1;
	bool _builtMarkupRadarMode;
	int _builtPingVersion = -1;
	float _builtStagePixels = -1f;
	float _builtSpanMeters = -1f;
	bool _builtShowPins = true;
	readonly List<PinView> _pinViews = new();
	readonly List<Panel> _strokePanels = new();
	readonly List<(Panel Ring, double StartedAt)> _pingPanels = new();
	readonly List<PlayerCrew> _crewMates = new();
	/// <summary>Players drawn on this face because they share their location with the viewer (crew or everyone).</summary>
	readonly List<PlayerCrew> _sharedPlayers = new();
	/// <summary>This machine's own pawn's crew component, found once per <see cref="UpdateMarkup"/>.</summary>
	PlayerCrew _localCrew;
	readonly Dictionary<Guid, SharedPlayerMarker> _crewMarkers = new();
	readonly Dictionary<Guid, Panel> _vehicleMarkers = new();
	readonly List<Guid> _staleVehicleKeys = new();
	readonly Dictionary<Guid, Panel> _corpseBagMarkers = new();
	Panel _vehicleLayer;
	/// <summary>Dev map markers (<see cref="DevMapMarkers"/>, Mark 2026-12-23), over the strokes and under the pins.</summary>
	Panel _devLayer;
	/// <summary>Map page only: what each dev marker colour is and how many are shown.</summary>
	Panel _devLegend;
	readonly List<DevMarkerView>[] _devPools = CreateDevPools();
	readonly Label[] _devLegendRows = new Label[DevMapMarkers.SlotCount];
	int _builtDevVersion = -1;
	bool _builtDevRadarMode;
	readonly List<Guid> _staleCrewKeys = new();
	int _builtRemotePinKey;
	/// <summary>Dungeon layer rebuild key: generator map identity, discovery version and the viewer's floor.</summary>
	long _builtDungeonKey = long.MinValue;
	float _builtDungeonStagePixels = -1f;
	float _builtDungeonSpanMeters = -1f;
	bool _builtDungeonRadarMode;
	const float DungeonWallMinPixels = 1.5f;
	const float DungeonBadgePixels = 22f;

	public Panel Host => _host;

	/// <summary>True while a TerrainWorld is streaming (map is the world); false in local-radar mode.</summary>
	public bool HasWorldMap => !_radarMode && _manager is not null;

	public void Build( Panel parent, float sizePixels, bool fillParent )
	{
		_sizePixels = sizePixels;
		_fillParent = fillParent;
		_showPinNames = fillParent;
		_host = new Panel { Parent = parent };
		if ( fillParent )
		{
			_host.Style.Set( "position", "relative" );
			_host.Style.Set( "flex-grow", "1" );
			_host.Style.Width = Length.Percent( 100 );
			_host.Style.Height = Length.Percent( 100 );
			_host.Style.Set( "min-height", "280px" );
		}
		else
		{
			_host.Style.Set( "position", "relative" );
			_host.Style.Width = Length.Pixels( sizePixels );
			_host.Style.Height = Length.Pixels( sizePixels );
		}

		_host.Style.Set( "overflow", "hidden" );
		_host.Style.Set( "pointer-events", "none" );
		UiStyle.Surface( _host, UiSurface.Sunken, fillParent ? UiTheme.Metrics.Radius : UiTheme.Metrics.RadiusLarge );

		_zoomStage = new Panel { Parent = _host };
		_zoomStage.Style.Set( "position", "absolute" );
		_zoomStage.Style.Set( "left", "0" );
		_zoomStage.Style.Set( "top", "0" );
		_zoomStage.Style.Set( "overflow", "visible" );
		_zoomStage.Style.Set( "pointer-events", "none" );

		_mapFallback = new Panel { Parent = _zoomStage };
		FillAbsolute( _mapFallback );
		_mapFallback.Style.Set( "background-size", "100% 100%" );
		_mapFallback.Style.Set( "background-repeat", "no-repeat" );
		_mapFallback.Style.Set( "background-position", "center" );

		_mapImage = new Image { Parent = _zoomStage };
		FillAbsolute( _mapImage );
		_mapImage.Style.Set( "background-size", "100% 100%" );
		_mapImage.Style.Set( "background-repeat", "no-repeat" );
		_mapImage.Style.Set( "background-position", "center" );
		_mapImage.Style.Set( "object-fit", "fill" );

		_fogImage = new Image { Parent = _zoomStage };
		FillAbsolute( _fogImage );
		_fogImage.Style.Set( "object-fit", "fill" );
		_fogImage.Style.Set( "pointer-events", "none" );
		_fogImage.Style.Set( "z-index", "1" );
		_fogImage.Style.Set( "display", "none" );

		// World-anchored markup: children sit at fixed map UV; in radar mode the whole layer
		// slides with the camera instead of every child being re-placed.
		_worldLayer = new Panel { Parent = _zoomStage };
		FillAbsolute( _worldLayer );
		_worldLayer.Style.Set( "overflow", "visible" );
		_worldLayer.Style.Set( "pointer-events", "none" );
		_worldLayer.Style.Set( "z-index", "2" );

		_dungeonLayer = CreateLayer( _worldLayer, 0 );
		_strokeLayer = CreateLayer( _worldLayer, 1 );
		_devLayer = CreateLayer( _worldLayer, 2 );
		_pinLayer = CreateLayer( _worldLayer, 3 );
		_vehicleLayer = CreateLayer( _worldLayer, 3 );
		_pingLayer = CreateLayer( _worldLayer, 4 );
		_crewLayer = CreateLayer( _worldLayer, 5 );

		if ( fillParent )
			BuildDevLegend();

		_placeholder = new Label { Parent = _host, Text = "Generating map…" };
		FillAbsolute( _placeholder );
		_placeholder.Style.Set( "align-items", "center" );
		_placeholder.Style.Set( "justify-content", "center" );
		UiStyle.Text( _placeholder, UiText.Muted, fillParent ? 22f : 12f );
		_placeholder.Style.Set( "pointer-events", "none" );
		_placeholder.Style.Set( "z-index", "2" );

		_markerCrossH = CreateMarkerBar( horizontal: true );
		_markerCrossV = CreateMarkerBar( horizontal: false );
		_heading = new Panel { Parent = _zoomStage };
		_heading.Style.Set( "position", "absolute" );
		_heading.Style.Width = Length.Pixels( 2f );
		_heading.Style.Height = Length.Pixels( 16f );
		_heading.Style.BackgroundColor = new Color( 0.2f, 0.95f, 1f, 0.95f );
		_heading.Style.Set( "transform-origin", "center bottom" );
		_heading.Style.Set( "pointer-events", "none" );
		_heading.Style.Set( "display", "none" );
		_heading.Style.Set( "z-index", "4" );

		_raidRing = new Panel { Parent = _zoomStage };
		_raidRing.Style.Set( "position", "absolute" );
		_raidRing.Style.Set( "border-width", "2px" );
		_raidRing.Style.Set( "border-color", "#ff3b30" );
		_raidRing.Style.Set( "border-radius", "50%" );
		_raidRing.Style.BackgroundColor = new Color( 1f, 0.2f, 0.15f, 0.18f );
		_raidRing.Style.Set( "pointer-events", "none" );
		_raidRing.Style.Set( "display", "none" );
		_raidRing.Style.Set( "z-index", "2" );

		ApplyZoomLayout( focusUv: new Vector2( 0.5f, 0.5f ), force: true );
	}

	static Panel CreateLayer( Panel parent, int zIndex )
	{
		var layer = new Panel { Parent = parent };
		FillAbsolute( layer );
		layer.Style.Set( "overflow", "visible" );
		layer.Style.Set( "pointer-events", "none" );
		layer.Style.Set( "z-index", zIndex.ToString() );
		return layer;
	}

	static void FillAbsolute( Panel panel )
	{
		panel.Style.Set( "position", "absolute" );
		panel.Style.Set( "left", "0" );
		panel.Style.Set( "top", "0" );
		panel.Style.Set( "right", "0" );
		panel.Style.Set( "bottom", "0" );
	}

	Panel CreateMarkerBar( bool horizontal )
	{
		var bar = new Panel { Parent = _zoomStage };
		bar.Style.Set( "position", "absolute" );
		if ( horizontal )
		{
			bar.Style.Width = Length.Pixels( 12f );
			bar.Style.Height = Length.Pixels( 2f );
		}
		else
		{
			bar.Style.Width = Length.Pixels( 2f );
			bar.Style.Height = Length.Pixels( 12f );
		}

		bar.Style.BackgroundColor = Color.White.WithAlpha( 0.95f );
		bar.Style.Set( "pointer-events", "none" );
		bar.Style.Set( "display", "none" );
		bar.Style.Set( "z-index", "3" );
		return bar;
	}

	public void Tick()
	{
		if ( _host is null || !_host.IsValid() )
			return;

		EnsureManager();
		BindMapTexture();
		UpdateMarkerAndZoom();
		UpdateFog();
		UpdateMarkup();
	}

	/// <summary>Draw <see cref="MapDiscovery"/>'s fog over the map while it is on (and let it clear around the viewer).</summary>
	void UpdateFog()
	{
		if ( _fogImage is null || !_fogImage.IsValid() )
			return;

		Texture fog = null;
		if ( !_radarMode && _manager is not null && _manager.IsValid() && _boundTexture is not null && _settings is not null )
			fog = MapDiscovery.Tick( _manager, _settings, _manager.StreamXMeters, _manager.StreamYMeters, _manager.HasStreamPosition );

		if ( fog != _boundFog )
		{
			_boundFog = fog;
			_fogImage.Texture = fog;
		}

		SetStyleIfChanged( _fogImage, "display", fog is null ? "none" : "flex" );
	}

	void EnsureManager()
	{
		if ( _manager is not null && _manager.IsValid() )
			return;

		_manager = null;
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() )
			return;

		foreach ( var manager in scene.GetAllComponents<TerrainWorldManager>() )
		{
			if ( manager is null || !manager.IsValid() )
				continue;

			_manager = manager;
			return;
		}
	}

	void BindMapTexture()
	{
		var map = _manager is not null && _manager.IsValid()
			? _manager.GetHudBiomeMapTexture()
			: null;

		if ( map is not null && map.IsValid() )
		{
			if ( _boundTexture == map )
			{
				SetStyleIfChanged( _placeholder, "display", "none" );
				return;
			}

			_boundTexture = map;
			if ( _mapImage is not null )
				_mapImage.Texture = map;
			if ( _mapFallback is not null )
			{
				_mapFallback.Style.SetBackgroundImage( map );
				_mapFallback.Style.Set( "background-size", "100% 100%" );
				_mapFallback.Style.Set( "background-repeat", "no-repeat" );
				_mapFallback.Style.Set( "background-position", "center" );
			}

			if ( _placeholder is not null )
				_placeholder.Style.Set( "display", "none" );
			return;
		}

		if ( _boundTexture is not null )
		{
			_boundTexture = null;
			if ( _mapImage is not null )
				_mapImage.Texture = null;
			if ( _mapFallback is not null )
			{
				_mapFallback.Style.BackgroundImage = null;
				_mapFallback.Style.Set( "background-image", "none" );
			}
		}

		if ( _placeholder is not null )
		{
			// No TerrainWorld at all: the face is a local radar, not a map that is still coming.
			if ( _manager is null )
			{
				_placeholder.Style.Set( "display", "none" );
				return;
			}

			_placeholder.Style.Set( "display", "flex" );
			if ( _manager is not null && _manager.IsValid() && _manager.IsMapGenerating )
				_placeholder.Text = $"Map {_manager.MapGenerationProgress01 * 100f:0}%";
			else
				_placeholder.Text = "Waiting for map…";
		}
	}

	void UpdateMarkerAndZoom()
	{
		if ( _manager is null )
		{
			UpdateLocalRadar();
			return;
		}

		_radarMode = false;
		var focusUv = new Vector2( 0.5f, 0.5f );
		TerrainPreviewSettings streamSettings = null;
		var hasStream = false;

		if ( _manager is not null && _manager.IsValid() && _manager.HasStreamPosition )
		{
			var settings = _manager.BuildGenerationSettings();
			if ( settings is not null )
			{
				focusUv = TerrainBiomeMapCoordinates.WorldMetersToPreviewNormalized(
					_manager.StreamXMeters,
					_manager.StreamYMeters,
					settings );
				hasStream = true;
				streamSettings = settings;
			}
		}

		if ( streamSettings is not null )
			_settings = streamSettings;
		else
			_settings ??= _manager.BuildGenerationSettings();

		ApplyZoomLayout( focusUv + _panUv, force: false );
		PlaceWorldLayer();

		if ( !hasStream || _boundTexture is null )
		{
			SetMarkerVisible( false );
			SetRaidRingVisible( false );
			return;
		}

		UpdateRaidRingOnMap( streamSettings );

		// Markers live on the zoom stage in full-map UV space (0–100%).
		PlaceCenter( _markerCrossH, focusUv, -6f, -1f );
		PlaceCenter( _markerCrossV, focusUv, -1f, -6f );

		var dir = _manager.StreamLookDirectionMap;
		if ( dir.LengthSquared > 1e-8f )
		{
			dir = dir.Normal;
			var deg = MathF.Atan2( dir.x, -dir.y ) * (180f / MathF.PI);
			PlaceCenter( _heading, focusUv, -1f, -16f );
			// Whole-degree steps: the arrow is a few pixels, and the string + restyle then only
			// happen when the heading actually turns.
			var roundedDeg = (int)MathF.Round( deg );
			if ( roundedDeg != _headingDeg )
			{
				_headingDeg = roundedDeg;
				_heading.Style.Set( "transform", $"rotate({roundedDeg}deg)" );
			}

			SetStyleIfChanged( _heading, "display", "flex" );
		}
		else if ( _heading is not null )
		{
			SetStyleIfChanged( _heading, "display", "none" );
		}

		SetMarkerVisible( true );
	}

	/// <summary>No TerrainWorld: camera-centered radar — the viewer in the middle, north up like the map.</summary>
	void UpdateLocalRadar()
	{
		_radarMode = true;
		ApplyZoomLayout( new Vector2( 0.5f, 0.5f ) + _panUv, force: false );

		var camera = Sandbox.Game.ActiveScene?.Camera;
		if ( camera is null || !camera.IsValid() )
		{
			SetMarkerVisible( false );
			SetRaidRingVisible( false );
			return;
		}

		var camMeters = TerrainWorldUnits.EngineToMeters( camera.WorldPosition );
		_radarOriginMeters = new Vector2( camMeters.x, camMeters.y );
		PlaceWorldLayer();

		var center = new Vector2( 0.5f, 0.5f );
		PlaceCenter( _markerCrossH, center, -6f, -1f );
		PlaceCenter( _markerCrossV, center, -1f, -6f );
		SetMarkerVisible( true );

		var dir = TerrainBiomeMapCoordinates.WorldForwardToPreviewMapDirection( camera.WorldRotation.Forward );
		if ( dir.LengthSquared > 1e-8f && _heading is not null )
		{
			dir = dir.Normal;
			var deg = MathF.Atan2( dir.x, -dir.y ) * (180f / MathF.PI);
			PlaceCenter( _heading, center, -1f, -16f );
			var roundedDeg = (int)MathF.Round( deg );
			if ( roundedDeg != _headingDeg )
			{
				_headingDeg = roundedDeg;
				_heading.Style.Set( "transform", $"rotate({roundedDeg}deg)" );
			}

			SetStyleIfChanged( _heading, "display", "flex" );
		}

		var raid = ActiveRaid();
		if ( raid is null )
		{
			SetRaidRingVisible( false );
			return;
		}

		// Same mirror as the biome map: +X reads leftward, +Y downward.
		var offsetMeters = TerrainWorldUnits.EngineToMeters( raid.RaidCenter - camera.WorldPosition );
		var uv = new Vector2(
			0.5f - offsetMeters.x / LocalRadarSpanMeters,
			0.5f + offsetMeters.y / LocalRadarSpanMeters );
		var radiusUv = TerrainWorldUnits.EngineToMeters( raid.RaidRadiusUnits ) / LocalRadarSpanMeters;
		PlaceRaidRing( uv, radiusUv );
	}

	void UpdateRaidRingOnMap( TerrainPreviewSettings settings )
	{
		var raid = ActiveRaid();
		if ( raid is null || settings is null || settings.WorldDiameterMeters <= 0f )
		{
			SetRaidRingVisible( false );
			return;
		}

		var centerMeters = TerrainWorldUnits.EngineToMeters( raid.RaidCenter );
		var uv = TerrainBiomeMapCoordinates.WorldMetersToPreviewNormalized( centerMeters.x, centerMeters.y, settings );
		var radiusUv = TerrainWorldUnits.EngineToMeters( raid.RaidRadiusUnits ) / settings.WorldDiameterMeters;
		PlaceRaidRing( uv, radiusUv );
	}

	static BaseRaidSession ActiveRaid() =>
		BaseRaidSession.Instance is { } raid && raid.IsValid() && raid.IsRaidActive ? raid : null;

	/// <summary>Ring centered on <paramref name="uv"/> (zoom-stage space); diameter follows the zoom, never under <see cref="RaidRingMinPixels"/>.</summary>
	void PlaceRaidRing( Vector2 uv, float radiusUv )
	{
		if ( _raidRing is null || !_raidRing.IsValid() )
			return;

		var stagePixels = StagePixels();
		var diameter = MathF.Max( RaidRingMinPixels, radiusUv * 2f * stagePixels );
		_raidRing.Style.Width = Length.Pixels( diameter );
		_raidRing.Style.Height = Length.Pixels( diameter );
		PlaceCenter( _raidRing, uv, -diameter * 0.5f, -diameter * 0.5f );
		SetRaidRingVisible( true );
	}

	/// <summary>Unmeasured fill-parent face (first frame) — any sane size until the layout box exists.</summary>
	const float UnmeasuredHostPixels = 600f;

	/// <summary>Face width in UI pixels (the Map menu face fills its parent, so it is measured).</summary>
	float HostWidthPixels()
	{
		if ( !_fillParent || _host is null || !_host.IsValid() )
			return _sizePixels;

		var scale = MathF.Max( 0.001f, _host.ScaleToScreen );
		var width = _host.Box.Rect.Width / scale;
		return width > 1f ? width : UnmeasuredHostPixels;
	}

	float HostHeightPixels()
	{
		if ( !_fillParent || _host is null || !_host.IsValid() )
			return _sizePixels;

		var scale = MathF.Max( 0.001f, _host.ScaleToScreen );
		var height = _host.Box.Rect.Height / scale;
		return height > 1f ? height : UnmeasuredHostPixels;
	}

	/// <summary>
	/// Zoom stage edge in UI pixels. The map texture is square and the face may be a rectangle, so
	/// the stage is a square of the longer edge × zoom: the window crops the map, never stretches it.
	/// </summary>
	float StagePixels() => MathF.Max( HostWidthPixels(), HostHeightPixels() ) * ZoomLevel;

	void SetRaidRingVisible( bool visible )
	{
		if ( _raidRing is not null && _raidRing.IsValid() )
			_raidRing.Style.Set( "display", visible ? "flex" : "none" );
	}

	void ApplyZoomLayout( Vector2 focusUv, bool force )
	{
		if ( _zoomStage is null || !_zoomStage.IsValid() )
			return;

		var zoom = ZoomLevel;
		var hostW = HostWidthPixels();
		var hostH = HostHeightPixels();
		var stage = MathF.Max( hostW, hostH ) * zoom;
		if ( !force
		     && Math.Abs( zoom - _appliedZoom ) < 0.001f
		     && Math.Abs( stage - _appliedStagePixels ) < 0.5f
		     && (focusUv - _lastFocusUv).LengthSquared < 1e-8f )
			return;

		_appliedZoom = zoom;
		_appliedStagePixels = stage;
		_lastFocusUv = focusUv;

		// The window may be a rectangle: each axis sees its own fraction of the square stage,
		// centered on the focus and clamped so the map edge never leaves a gap.
		var viewW = MathF.Min( 1f, hostW / stage );
		var viewH = MathF.Min( 1f, hostH / stage );
		var leftUv = Math.Clamp( focusUv.x - viewW * 0.5f, 0f, 1f - viewW );
		var topUv = Math.Clamp( focusUv.y - viewH * 0.5f, 0f, 1f - viewH );

		// Keep the pan honest: whatever the clamp threw away is not banked, so dragging back from
		// the map edge responds immediately instead of first unwinding invisible overshoot.
		var shownCenter = new Vector2( leftUv + viewW * 0.5f, topUv + viewH * 0.5f );
		var lostToClamp = focusUv - shownCenter;
		if ( lostToClamp.LengthSquared > 1e-10f )
			_panUv -= lostToClamp;

		_zoomStage.Style.Width = Length.Pixels( stage );
		_zoomStage.Style.Height = Length.Pixels( stage );
		_zoomStage.Style.Left = Length.Pixels( -leftUv * stage );
		_zoomStage.Style.Top = Length.Pixels( -topUv * stage );
	}

	void PlaceCenter( Panel panel, Vector2 uv01, float offsetXPx, float offsetYPx )
	{
		if ( panel is null || !panel.IsValid() )
			return;

		// Unchanged placement (standing still) skips the restyle and the two px strings.
		var placement = new Vector4( uv01.x, uv01.y, offsetXPx, offsetYPx );
		if ( _placed.TryGetValue( panel, out var last ) && last == placement )
			return;

		_placed[panel] = placement;
		panel.Style.Left = Length.Percent( uv01.x * 100f );
		panel.Style.Top = Length.Percent( uv01.y * 100f );
		panel.Style.Set( "margin-left", $"{offsetXPx:0.##}px" );
		panel.Style.Set( "margin-top", $"{offsetYPx:0.##}px" );
	}

	// Per-frame style writes go through these caches: Style.Set re-parses and dirties the panel's
	// styles even when the value is the same, which cost HUD layout time every frame in player mode.
	readonly Dictionary<(Panel, string), string> _styleCache = new();
	readonly Dictionary<Panel, Vector4> _placed = new();
	int _headingDeg = int.MinValue;

	void SetStyleIfChanged( Panel panel, string property, string value )
	{
		if ( panel is null || !panel.IsValid() )
			return;

		var key = (panel, property);
		if ( _styleCache.TryGetValue( key, out var last ) && string.Equals( last, value, StringComparison.Ordinal ) )
			return;

		_styleCache[key] = value;
		panel.Style.Set( property, value );
	}

	void SetMarkerVisible( bool visible )
	{
		var display = visible ? "flex" : "none";
		SetStyleIfChanged( _markerCrossH, "display", display );
		SetStyleIfChanged( _markerCrossV, "display", display );
		if ( !visible )
			SetStyleIfChanged( _heading, "display", "none" );
	}

	// ------------------------------------------------------------------
	// World ↔ map space
	// ------------------------------------------------------------------

	/// <summary>Meters across the full zoom stage (world diameter, or the radar span).</summary>
	float SpanMeters()
	{
		if ( _radarMode || _settings is null || _settings.WorldDiameterMeters <= 0f )
			return LocalRadarSpanMeters;

		return _settings.WorldDiameterMeters;
	}

	/// <summary>UI pixels per world meter at the current zoom (stroke widths, brush sizes).</summary>
	public float PixelsPerMeter()
	{
		var span = SpanMeters();
		if ( span <= 0f )
			return 1f;

		return StagePixels() / span;
	}

	/// <summary>World meters → world-layer UV. Radar mode is origin-centered; the layer itself slides with the camera.</summary>
	Vector2 WorldToLayerUv( Vector2 meters )
	{
		if ( !_radarMode && _settings is not null && _settings.WorldDiameterMeters > 0f )
			return TerrainBiomeMapCoordinates.WorldMetersToPreviewNormalized( meters.x, meters.y, _settings );

		var span = LocalRadarSpanMeters;
		return new Vector2( 0.5f - meters.x / span, 0.5f + meters.y / span );
	}

	/// <summary>Zoom-stage UV (0–1 across the whole map) → world meters.</summary>
	Vector2 StageUvToWorld( Vector2 uv )
	{
		if ( !_radarMode && _settings is not null && _settings.WorldDiameterMeters > 0f )
		{
			var diameter = _settings.WorldDiameterMeters;
			var radius = _settings.WorldRadiusMeters;
			return new Vector2( (1f - uv.x) * diameter - radius, uv.y * diameter - radius );
		}

		var span = LocalRadarSpanMeters;
		return new Vector2(
			_radarOriginMeters.x + (0.5f - uv.x) * span,
			_radarOriginMeters.y + (uv.y - 0.5f) * span );
	}

	void PlaceWorldLayer()
	{
		if ( _worldLayer is null || !_worldLayer.IsValid() )
			return;

		if ( !_radarMode )
		{
			_worldLayer.Style.Left = Length.Percent( 0f );
			_worldLayer.Style.Top = Length.Percent( 0f );
			return;
		}

		var span = LocalRadarSpanMeters;
		_worldLayer.Style.Left = Length.Percent( _radarOriginMeters.x / span * 100f );
		_worldLayer.Style.Top = Length.Percent( -_radarOriginMeters.y / span * 100f );
	}

	/// <summary>Drag the view by a pointer delta in screen pixels (the map follows the cursor).</summary>
	public void PanByScreenPixels( Vector2 deltaScreenPixels )
	{
		if ( _zoomStage is null || !_zoomStage.IsValid() )
			return;

		var stagePixels = _zoomStage.Box.Rect.Width;
		if ( stagePixels < 1f )
			return;

		_panUv -= deltaScreenPixels / stagePixels;
		_panUv = new Vector2( Math.Clamp( _panUv.x, -1f, 1f ), Math.Clamp( _panUv.y, -1f, 1f ) );
	}

	/// <summary>Back to the player-centred view (menu closed).</summary>
	public void ResetPan() => _panUv = Vector2.Zero;

	/// <summary>True when <paramref name="screenPos"/> is over the visible map window.</summary>
	public bool ContainsScreen( Vector2 screenPos ) =>
		_host is not null && InventoryScreenPointer.PanelBoxContainsScreen( _host, screenPos );

	/// <summary>Screen position over the map → world meters from center. False outside the map or before it has a mode.</summary>
	public bool TryScreenToWorldMeters( Vector2 screenPos, out Vector2 meters )
	{
		meters = default;
		if ( !ContainsScreen( screenPos ) || _zoomStage is null || !_zoomStage.IsValid() )
			return false;

		var rect = _zoomStage.Box.Rect;
		if ( rect.Width < 1f || rect.Height < 1f )
			return false;

		var uv = new Vector2( (screenPos.x - rect.Left) / rect.Width, (screenPos.y - rect.Top) / rect.Height );
		meters = StageUvToWorld( uv );
		return true;
	}

	/// <summary>Screen pixels per world meter at the current zoom — for brush sizes given in screen pixels.</summary>
	public float ScreenPixelsPerMeter()
	{
		if ( _zoomStage is null || !_zoomStage.IsValid() )
			return PixelsPerMeter();

		var width = _zoomStage.Box.Rect.Width;
		var span = SpanMeters();
		return width > 1f && span > 0f ? width / span : PixelsPerMeter();
	}

	/// <summary>The pin under the pointer (topmost first), or null. Hidden pins never hit.</summary>
	public MapPinData FindPinAtScreen( Vector2 screenPos )
	{
		if ( !LocalMapMarkup.ShowPins || !ContainsScreen( screenPos ) )
			return null;

		for ( var i = _pinViews.Count - 1; i >= 0; i-- )
		{
			var view = _pinViews[i];
			if ( view.Root is null || !view.Root.IsValid() )
				continue;

			if ( !InventoryScreenPointer.PanelBoxContainsScreen( view.Root, screenPos ) )
				continue;

			return LocalMapMarkup.FindPin( view.Id );
		}

		return null;
	}

	/// <summary>Screen rect of a pin's icon (for anchoring the name entry). False when not shown.</summary>
	public bool TryGetPinScreenRect( Guid pinId, out Rect rect )
	{
		rect = default;
		foreach ( var view in _pinViews )
		{
			if ( view.Id != pinId || view.Root is null || !view.Root.IsValid() )
				continue;

			rect = view.Root.Box.Rect;
			return rect.Width > 0.5f;
		}

		return false;
	}

	// ------------------------------------------------------------------
	// Markup rendering
	// ------------------------------------------------------------------

	void UpdateMarkup()
	{
		if ( _worldLayer is null || !_worldLayer.IsValid() )
			return;

		LocalMapMarkup.EnsureLoaded();
		var stagePixels = StagePixels();
		var span = SpanMeters();
		var version = LocalMapMarkup.Version;
		var showPins = LocalMapMarkup.ShowPins;

		var geometryChanged = MathF.Abs( stagePixels - _builtStagePixels ) > 0.5f
		                      || MathF.Abs( span - _builtSpanMeters ) > 0.01f
		                      || _builtMarkupRadarMode != _radarMode;

		var scene = Sandbox.Game.ActiveScene;
		_localCrew = CrewMapShare.FindLocalCrew( scene );
		CrewMapShare.CollectCrewMates( scene, _localCrew, _crewMates );
		var remoteKey = RemotePinKey();

		if ( version != _builtMarkupVersion || geometryChanged || showPins != _builtShowPins || remoteKey != _builtRemotePinKey )
		{
			_builtMarkupVersion = version;
			_builtStagePixels = stagePixels;
			_builtSpanMeters = span;
			_builtMarkupRadarMode = _radarMode;
			_builtShowPins = showPins;
			_builtRemotePinKey = remoteKey;
			RebuildStrokes( stagePixels, span );
			RebuildPins( showPins );
			_builtPingVersion = -1;
		}

		UpdateDungeon( stagePixels, span );
		UpdateCrewMarkers();
		UpdateVehicleMarkers();
		UpdateCorpseBagMarkers();
		UpdateDevMarkers();

		// Reading Pings prunes expired ones (and bumps the version), so compare afterwards.
		var pings = MapPingFeed.Pings;
		if ( MapPingFeed.Version != _builtPingVersion )
		{
			_builtPingVersion = MapPingFeed.Version;
			RebuildPings( pings );
		}

		AnimatePings();
	}

	void RebuildStrokes( float stagePixels, float spanMeters )
	{
		foreach ( var panel in _strokePanels )
			panel?.Delete( true );
		_strokePanels.Clear();

		if ( _strokeLayer is null || !_strokeLayer.IsValid() || spanMeters <= 0f )
			return;

		var pixelsPerMeter = stagePixels / spanMeters;
		var color = new Color( 1f, 0.92f, 0.1f, 0.95f );

		foreach ( var stroke in LocalMapMarkup.Strokes )
		{
			var count = stroke.PointCount;
			if ( count < 1 )
				continue;

			var thickness = MathF.Max( StrokeMinPixels, stroke.WidthMeters * pixelsPerMeter );
			if ( count == 1 )
			{
				AddStrokeSegment( WorldToLayerUv( stroke.PointAt( 0 ) ), WorldToLayerUv( stroke.PointAt( 0 ) ), 0f, thickness, color );
				continue;
			}

			for ( var i = 1; i < count; i++ )
			{
				var a = stroke.PointAt( i - 1 );
				var b = stroke.PointAt( i );
				var lengthPx = (b - a).Length * pixelsPerMeter;
				AddStrokeSegment( WorldToLayerUv( a ), WorldToLayerUv( b ), lengthPx, thickness, color );
			}
		}
	}

	/// <summary>One rotated bar between two layer-UV points; rounded ends so joints read as a continuous line.</summary>
	void AddStrokeSegment( Vector2 uvA, Vector2 uvB, float lengthPx, float thicknessPx, Color color )
	{
		var mid = (uvA + uvB) * 0.5f;
		var dx = uvB.x - uvA.x;
		var dy = uvB.y - uvA.y;
		var angleDeg = MathF.Atan2( dy, dx ) * (180f / MathF.PI);

		var seg = new Panel { Parent = _strokeLayer };
		seg.Style.Set( "position", "absolute" );
		seg.Style.Left = Length.Percent( mid.x * 100f );
		seg.Style.Top = Length.Percent( mid.y * 100f );
		seg.Style.Width = Length.Pixels( lengthPx + thicknessPx );
		seg.Style.Height = Length.Pixels( thicknessPx );
		seg.Style.Set( "margin-left", $"{-(lengthPx + thicknessPx) * 0.5f:0.##}px" );
		seg.Style.Set( "margin-top", $"{-thicknessPx * 0.5f:0.##}px" );
		seg.Style.Set( "border-radius", $"{thicknessPx * 0.5f:0.##}px" );
		seg.Style.Set( "transform-origin", "center center" );
		seg.Style.Set( "transform", $"rotate({angleDeg:0.##}deg)" );
		seg.Style.BackgroundColor = color;
		seg.Style.Set( "pointer-events", "none" );
		_strokePanels.Add( seg );
	}

	// ------------------------------------------------------------------
	// Dungeon reveal: the floor the viewer is on, only the rooms / halls they have found
	// ------------------------------------------------------------------

	void UpdateDungeon( float stagePixels, float spanMeters )
	{
		if ( _dungeonLayer is null || !_dungeonLayer.IsValid() )
			return;

		var gen = BoxDungeonGenerator.Active;
		var map = gen is { IsValid: true } ? gen.Map : null;
		var explored = map is null ? null : gen.Exploration;
		var key = map is null
			? 0L
			: unchecked( ((long)map.GetHashCode() << 32) ^ ((long)explored.Version << 8) ^ (uint)explored.CurrentFloor );

		var geometryChanged = MathF.Abs( stagePixels - _builtDungeonStagePixels ) > 0.5f
		                      || MathF.Abs( spanMeters - _builtDungeonSpanMeters ) > 0.01f
		                      || _builtDungeonRadarMode != _radarMode;
		if ( key == _builtDungeonKey && !geometryChanged )
			return;

		_builtDungeonKey = key;
		_builtDungeonStagePixels = stagePixels;
		_builtDungeonSpanMeters = spanMeters;
		_builtDungeonRadarMode = _radarMode;
		RebuildDungeon( map, explored, stagePixels, spanMeters );
	}

	void RebuildDungeon( DungeonMapModel map, DungeonExploration explored, float stagePixels, float spanMeters )
	{
		_dungeonLayer.DeleteChildren( true );
		if ( map is null || explored is null || spanMeters <= 0f )
			return;

		var ppm = stagePixels / spanMeters;
		var floor = explored.CurrentFloor;
		var wallPx = MathF.Max( DungeonWallMinPixels, map.WallMeters * ppm );
		var background = new Color( 0.06f, 0.08f, 0.10f );

		// Halls first so room walls and door tabs draw over their end caps.
		foreach ( var hall in map.Halls )
		{
			if ( hall.Floor != floor || !explored.IsHallVisited( hall.Index ) )
				continue;

			AddDungeonRect( hall.MinMeters, hall.MaxMeters, ppm, hall.Color.WithAlpha( 0.5f ), hall.Color.WithAlpha( 0.9f ), wallPx, round: false, expandMeters: map.WallMeters );
		}

		foreach ( var room in map.Rooms )
		{
			if ( room.Floor != floor || !explored.IsRoomVisited( room.Index ) )
				continue;

			var color = room.Treasure ? new Color( 1f, 0.8f, 0.25f ) : room.Color;
			var fillAlpha = room.Corridor ? 0.5f : 0.35f;
			var half = new Vector2( room.HalfXMeters, room.HalfYMeters );
			AddDungeonRect( room.CenterMeters - half, room.CenterMeters + half, ppm, color.WithAlpha( fillAlpha ), color.WithAlpha( 0.95f ), wallPx, room.Round, expandMeters: map.WallMeters );

			// Doorways: an opaque floor-coloured tab across the wall band reads as a gap in the wall.
			var tab = Color.Lerp( background, color, fillAlpha );
			foreach ( var door in room.Doors )
			{
				var halfTab = door.AlongX
					? new Vector2( map.HallWidthMeters * 0.5f, map.WallMeters )
					: new Vector2( map.WallMeters, map.HallWidthMeters * 0.5f );
				AddDungeonRect( door.CenterMeters - halfTab, door.CenterMeters + halfTab, ppm, tab, tab, 0f, round: false, expandMeters: 0f );
			}

			if ( room.StairUp || room.Landing )
			{
				AddDungeonRect( room.StairMinMeters, room.StairMaxMeters, ppm, new Color( 0.95f, 0.95f, 0.98f, 0.9f ), new Color( 0.1f, 0.1f, 0.12f, 0.9f ), 1f, round: false, expandMeters: 0f );
				var center = (room.StairMinMeters + room.StairMaxMeters) * 0.5f;
				if ( room.StairUp )
					AddDungeonBadge( center, "UP", new Color( 0.3f, 0.85f, 1f ) );
				else
					AddDungeonBadge( center, "DOWN", new Color( 1f, 0.6f, 0.25f ) );
			}

			if ( room.Entrance )
				AddDungeonBadge( map.EntranceDoorMeters, "IN", new Color( 0.3f, 0.95f, 0.4f ) );
		}
	}

	/// <summary>World-anchored rectangle (interior in meters, grown by <paramref name="expandMeters"/> for the wall band drawn as its border).</summary>
	Panel AddDungeonRect( Vector2 minMeters, Vector2 maxMeters, float ppm, Color fill, Color border, float borderPx, bool round, float expandMeters )
	{
		var min = minMeters - new Vector2( expandMeters, expandMeters );
		var max = maxMeters + new Vector2( expandMeters, expandMeters );
		var a = WorldToLayerUv( min );
		var b = WorldToLayerUv( max );

		var panel = new Panel { Parent = _dungeonLayer };
		panel.Style.Set( "position", "absolute" );
		panel.Style.Left = Length.Percent( MathF.Min( a.x, b.x ) * 100f );
		panel.Style.Top = Length.Percent( MathF.Min( a.y, b.y ) * 100f );
		panel.Style.Width = Length.Pixels( MathF.Max( 1f, (max.x - min.x) * ppm ) );
		panel.Style.Height = Length.Pixels( MathF.Max( 1f, (max.y - min.y) * ppm ) );
		panel.Style.BackgroundColor = fill;
		if ( borderPx > 0f )
		{
			panel.Style.BorderWidth = Length.Pixels( borderPx );
			panel.Style.BorderColor = border;
		}
		if ( round )
			panel.Style.Set( "border-radius", "50%" );
		panel.Style.Set( "pointer-events", "none" );
		return panel;
	}

	/// <summary>Constant screen-size tag (UP / DOWN / IN) centred on a world point.</summary>
	void AddDungeonBadge( Vector2 meters, string text, Color color )
	{
		var uv = WorldToLayerUv( meters );
		var width = 12f + 7f * text.Length;

		var root = new Panel { Parent = _dungeonLayer };
		root.Style.Set( "position", "absolute" );
		root.Style.Left = Length.Percent( uv.x * 100f );
		root.Style.Top = Length.Percent( uv.y * 100f );
		root.Style.Width = Length.Pixels( width );
		root.Style.Height = Length.Pixels( DungeonBadgePixels );
		root.Style.Set( "margin-left", $"{-width * 0.5f:0.##}px" );
		root.Style.Set( "margin-top", $"{-DungeonBadgePixels * 0.5f:0.##}px" );
		root.Style.Set( "border-radius", UiStyle.Px( UiTheme.Metrics.Radius ) );
		root.Style.BorderWidth = Length.Pixels( UiTheme.Metrics.BorderWidthStrong );
		root.Style.BorderColor = color;
		root.Style.BackgroundColor = UiTheme.Colors.TooltipColor;
		root.Style.Set( "align-items", "center" );
		root.Style.Set( "justify-content", "center" );
		root.Style.Set( "pointer-events", "none" );

		var label = new Label { Parent = root, Text = text };
		UiStyle.Text( label, UiText.Value, UiTheme.Metrics.FontMicro );
		label.Style.FontColor = color;
		label.Style.Set( "white-space", "nowrap" );
		label.Style.Set( "pointer-events", "none" );
	}

	/// <summary>Changes when a crew mate's shared pins, or which mates are shown, change.</summary>
	int RemotePinKey()
	{
		var key = CrewMapShare.Version * 397;
		for ( var i = 0; i < _crewMates.Count; i++ )
		{
			var mate = _crewMates[i];
			if ( mate is null || !mate.IsValid() || !CrewMapShare.IsShowingPinsOf( mate.PlayerKey ) )
				continue;

			key = unchecked( key * 31 + (mate.SharedPinsBlob?.GetHashCode() ?? 0) + mate.PlayerKey.GetHashCode() );
		}

		return key;
	}

	void RebuildPins( bool showPins )
	{
		foreach ( var view in _pinViews )
			view.Root?.Delete( true );
		_pinViews.Clear();
		_pinLayer?.DeleteChildren( true );

		if ( _pinLayer is null || !_pinLayer.IsValid() )
			return;

		_pinLayer.Style.Set( "display", showPins ? "flex" : "none" );
		if ( !showPins )
			return;

		foreach ( var pin in LocalMapMarkup.Pins )
		{
			var root = CreatePinPanel( new Vector2( pin.XMeters, pin.YMeters ), pin.Icon, pin.Name, pin.CrossedOff, 1f );
			_pinViews.Add( new PinView { Id = pin.Id, Root = root } );
		}

		// Crew mates' pins the viewer opted into: drawn a little faded, labelled with the owner,
		// never hit-testable (only your own pins can be crossed off or removed).
		for ( var i = 0; i < _crewMates.Count; i++ )
		{
			var mate = _crewMates[i];
			if ( mate is null || !mate.IsValid() || !CrewMapShare.IsShowingPinsOf( mate.PlayerKey ) )
				continue;

			var owner = CrewRegistry.ResolvePawnDisplayName( mate.GameObject );
			var shared = mate.SharedPins;
			for ( var p = 0; p < shared.Count; p++ )
			{
				var pin = shared[p];
				var label = string.IsNullOrWhiteSpace( pin.Name ) ? owner : $"{pin.Name} · {owner}";
				CreatePinPanel( new Vector2( pin.XMeters, pin.YMeters ), pin.Icon, label, pin.CrossedOff, 0.8f );
			}
		}
	}

	Panel CreatePinPanel( Vector2 worldMeters, string icon, string name, bool crossedOff, float opacity )
	{
		var half = PinSizePixels * 0.5f;
		var uv = WorldToLayerUv( worldMeters );

		var root = new Panel { Parent = _pinLayer };
		root.Style.Set( "position", "absolute" );
		root.Style.Left = Length.Percent( uv.x * 100f );
		root.Style.Top = Length.Percent( uv.y * 100f );
		root.Style.Width = Length.Pixels( PinSizePixels );
		root.Style.Height = Length.Pixels( PinSizePixels );
		root.Style.Set( "margin-left", $"{-half:0.##}px" );
		root.Style.Set( "margin-top", $"{-half:0.##}px" );
		root.Style.Set( "overflow", "visible" );
		root.Style.Set( "pointer-events", "none" );
		root.Style.Set( "opacity", $"{(crossedOff ? opacity * 0.6f : opacity):0.##}" );
		MenuUiTextures.ApplyBackground( root, MapPinCatalog.TexturePathFor( icon ) );

		if ( crossedOff )
		{
			var cross = new Panel { Parent = root };
			cross.Style.Set( "position", "absolute" );
			cross.Style.Set( "left", "-4px" );
			cross.Style.Set( "top", "-4px" );
			cross.Style.Set( "right", "-4px" );
			cross.Style.Set( "bottom", "-4px" );
			cross.Style.Set( "pointer-events", "none" );
			MenuUiTextures.ApplyBackground( cross, MapPinCatalog.CrossOffTexturePath );
		}

		if ( _showPinNames && !string.IsNullOrWhiteSpace( name ) )
			AddMarkerLabel( root, name, PinSizePixels + 1f, Color.White );

		return root;
	}

	static void AddMarkerLabel( Panel parent, string text, float topPx, Color color )
	{
		var label = new Label { Parent = parent, Text = text };
		label.Style.Set( "position", "absolute" );
		label.Style.Set( "top", $"{topPx:0.##}px" );
		label.Style.Set( "left", $"{-(PinLabelWidth - PinSizePixels) * 0.5f:0.##}px" );
		label.Style.Width = Length.Pixels( PinLabelWidth );
		label.Style.Set( "justify-content", "center" );
		label.Style.Set( "text-align", "center" );
		UiStyle.Text( label, UiText.Hud, 14f );
		label.Style.FontColor = color;
		label.Style.Set( "white-space", "nowrap" );
		label.Style.Set( "pointer-events", "none" );
	}

	/// <summary>One shared player on the map: a coloured dot, a facing arrow, a red pulse ring while downed, a name on the Map page.</summary>
	sealed class SharedPlayerMarker
	{
		public Panel Root;
		public Panel Dot;
		public Panel Arrow;
		public Panel Ring;
		public Label Name;
		public string NameText;
		public Color Color;
		public int ArrowDeg = int.MinValue;
		public bool ArrowShown = true;
		public bool Downed;
		public int PulseStep = -1;
	}

	const float SharedDotPixels = 14f;
	const float SharedArrowPixels = 11f;
	/// <summary>Downed pulse: the red ring grows from the dot to this many times its size and fades, once per period.</summary>
	const float DownedPulseMaxScale = 2.4f;
	const float DownedPulseSeconds = 1.1f;
	static readonly Color DownedMarkerColor = new( 1f, 0.16f, 0.12f );

	/// <summary>
	/// Players who share their location with this viewer (<see cref="CrewMapShare.CollectSharedPlayers"/>:
	/// crew mates showing it to the crew, anyone showing it to everyone - Mark 2026-12-30): a coloured dot that
	/// follows their pawn every tick with an arrow for the way they face. A downed player (<see cref="PlayerVitals.IsDowned"/>)
	/// turns red and pulses so teammates can find them. Outside the face the marker is simply clipped, like
	/// every other map marker. Turning sharing off drops the marker on the next tick of the synced flag.
	/// </summary>
	void UpdateCrewMarkers()
	{
		if ( _crewLayer is null || !_crewLayer.IsValid() )
			return;

		CrewMapShare.CollectSharedPlayers( Sandbox.Game.ActiveScene, _localCrew, _crewMates, _sharedPlayers );

		_staleCrewKeys.Clear();
		foreach ( var key in _crewMarkers.Keys )
			_staleCrewKeys.Add( key );

		for ( var i = 0; i < _sharedPlayers.Count; i++ )
		{
			var mate = _sharedPlayers[i];
			if ( mate is null || !mate.IsValid() )
				continue;

			var key = mate.PlayerKey;
			if ( !_staleCrewKeys.Remove( key ) && _crewMarkers.ContainsKey( key ) )
				continue;   // two pawns on one key (should not happen): draw the first

			if ( !_crewMarkers.TryGetValue( key, out var marker ) || marker?.Root is null || !marker.Root.IsValid() )
			{
				marker = CreateSharedPlayerMarker( CrewMapShare.ColorFor( key ) );
				_crewMarkers[key] = marker;
			}

			var vitals = mate.Components.Get<PlayerVitals>();
			ApplySharedPlayerState( marker, vitals is not null && vitals.IsValid() && vitals.IsDowned,
				CrewRegistry.ResolvePawnDisplayName( mate.GameObject ) );
			ApplySharedPlayerFacing( marker, mate.GameObject );

			var meters = TerrainWorldUnits.EngineToMeters( mate.GameObject.WorldPosition );
			var uv = WorldToLayerUv( new Vector2( meters.x, meters.y ) );
			PlaceCenter( marker.Root, uv, -SharedDotPixels * 0.5f, -SharedDotPixels * 0.5f );
		}

		for ( var i = 0; i < _staleCrewKeys.Count; i++ )
		{
			if ( _crewMarkers.TryGetValue( _staleCrewKeys[i], out var marker ) && marker?.Root is not null )
			{
				_placed.Remove( marker.Root );
				marker.Root.Delete( true );
			}
			_crewMarkers.Remove( _staleCrewKeys[i] );
		}
	}

	/// <summary>
	/// Borderless root at the player's spot (children place against it, not against a border box): the dot fills it,
	/// the arrow stands on its centre and turns about its foot, the ring sits behind the dot.
	/// </summary>
	SharedPlayerMarker CreateSharedPlayerMarker( Color color )
	{
		var marker = new SharedPlayerMarker { Color = color };
		var root = new Panel { Parent = _crewLayer };
		root.Style.Set( "position", "absolute" );
		root.Style.Width = Length.Pixels( SharedDotPixels );
		root.Style.Height = Length.Pixels( SharedDotPixels );
		root.Style.Set( "overflow", "visible" );
		root.Style.Set( "pointer-events", "none" );
		marker.Root = root;

		var ring = new Panel { Parent = root };
		FillAbsolute( ring );
		ring.Style.Set( "border-radius", "50%" );
		ring.Style.Set( "border-width", "2px" );
		ring.Style.Set( "border-color", UiStyle.Css( DownedMarkerColor ) );
		ring.Style.BackgroundColor = DownedMarkerColor.WithAlpha( 0.25f );
		ring.Style.Set( "pointer-events", "none" );
		ring.Style.Set( "display", "none" );
		marker.Ring = ring;

		var arrow = new Panel { Parent = root };
		arrow.Style.Set( "position", "absolute" );
		arrow.Style.Width = Length.Pixels( 2f );
		arrow.Style.Height = Length.Pixels( SharedArrowPixels );
		arrow.Style.Set( "left", $"{SharedDotPixels * 0.5f - 1f:0.##}px" );
		arrow.Style.Set( "top", $"{SharedDotPixels * 0.5f - SharedArrowPixels:0.##}px" );
		arrow.Style.Set( "transform-origin", "center bottom" );
		arrow.Style.BackgroundColor = color;
		arrow.Style.Set( "pointer-events", "none" );
		marker.Arrow = arrow;

		var dot = new Panel { Parent = root };
		FillAbsolute( dot );
		dot.Style.Set( "border-radius", "50%" );
		dot.Style.Set( "border-width", "2px" );
		dot.Style.Set( "border-color", "#111111" );
		dot.Style.BackgroundColor = color;
		dot.Style.Set( "pointer-events", "none" );
		marker.Dot = dot;

		if ( _showPinNames )
		{
			var label = new Label { Parent = root, Text = "" };
			label.Style.Set( "position", "absolute" );
			label.Style.Set( "top", $"{SharedDotPixels + 1f:0.##}px" );
			label.Style.Set( "left", $"{-(PinLabelWidth - SharedDotPixels) * 0.5f:0.##}px" );
			label.Style.Width = Length.Pixels( PinLabelWidth );
			label.Style.Set( "justify-content", "center" );
			label.Style.Set( "text-align", "center" );
			UiStyle.Text( label, UiText.Hud, 14f );
			label.Style.FontColor = color;
			label.Style.Set( "white-space", "nowrap" );
			label.Style.Set( "pointer-events", "none" );
			marker.Name = label;
		}

		return marker;
	}

	/// <summary>Name, downed colour and the downed pulse (restyled only when a step changes).</summary>
	void ApplySharedPlayerState( SharedPlayerMarker marker, bool downed, string name )
	{
		if ( marker.Name is not null && marker.Name.IsValid() )
		{
			var text = downed ? $"{name} (downed)" : name;
			if ( !string.Equals( text, marker.NameText, StringComparison.Ordinal ) )
			{
				marker.NameText = text;
				marker.Name.Text = text;
			}
		}

		if ( downed != marker.Downed )
		{
			marker.Downed = downed;
			var color = downed ? DownedMarkerColor : marker.Color;
			marker.Dot.Style.BackgroundColor = color;
			marker.Arrow.Style.BackgroundColor = color;
			if ( marker.Name is not null && marker.Name.IsValid() )
				marker.Name.Style.FontColor = color;
			marker.Ring.Style.Set( "display", downed ? "flex" : "none" );
			marker.PulseStep = -1;
		}

		if ( !downed )
			return;

		// 20 steps a pulse: the ring grows out of the dot and fades, so a downed mate reads from across the map.
		const int steps = 20;
		var t = (float)(Time.NowDouble % DownedPulseSeconds / DownedPulseSeconds);
		var step = Math.Clamp( (int)(t * steps), 0, steps - 1 );
		if ( step == marker.PulseStep )
			return;

		marker.PulseStep = step;
		var share = step / (float)(steps - 1);
		var scale = 1f + (DownedPulseMaxScale - 1f) * share;
		marker.Ring.Style.Set( "transform", $"scale({scale.ToString( "0.###", System.Globalization.CultureInfo.InvariantCulture )})" );
		marker.Ring.Style.Opacity = 1f - share;
	}

	/// <summary>Arrow along the pawn's synced look yaw (<see cref="PlayerController.EyeAngles"/>, else the body), mirrored like the viewer's own heading.</summary>
	static void ApplySharedPlayerFacing( SharedPlayerMarker marker, GameObject pawn )
	{
		var controller = pawn.Components.Get<PlayerController>( FindMode.EverythingInSelf );
		var yaw = controller is not null ? controller.EyeAngles.yaw : pawn.WorldRotation.Angles().yaw;
		var dir = TerrainBiomeMapCoordinates.WorldForwardToPreviewMapDirection( Rotation.FromYaw( yaw ).Forward );
		var show = dir.LengthSquared > 1e-8f;
		if ( show != marker.ArrowShown )
		{
			marker.ArrowShown = show;
			marker.Arrow.Style.Set( "display", show ? "flex" : "none" );
		}

		if ( !show )
			return;

		dir = dir.Normal;
		var deg = (int)MathF.Round( MathF.Atan2( dir.x, -dir.y ) * (180f / MathF.PI) );
		if ( deg == marker.ArrowDeg )
			return;

		marker.ArrowDeg = deg;
		marker.Arrow.Style.Set( "transform", $"rotate({deg}deg)" );
	}

	/// <summary>
	/// Vehicles that carry a map pin (<see cref="Vehicle.MapPinIcon"/> — the hover platform, so nobody loses
	/// their base): a pin-sized icon that follows the hull every tick, for every player on the map. Not a
	/// saved pin: nothing to place, cross off or remove.
	/// </summary>
	void UpdateVehicleMarkers()
	{
		if ( _vehicleLayer is null || !_vehicleLayer.IsValid() )
			return;

		_staleVehicleKeys.Clear();
		foreach ( var key in _vehicleMarkers.Keys )
			_staleVehicleKeys.Add( key );

		var half = PinSizePixels * 0.5f;
		var vehicles = Vehicle.Registered;
		for ( var i = 0; i < vehicles.Count; i++ )
		{
			var vehicle = vehicles[i];
			if ( vehicle is null || !vehicle.IsValid() || vehicle.IsPreviewGhost || !vehicle.ShowsMapPin )
				continue;

			var key = vehicle.GameObject.Id;
			_staleVehicleKeys.Remove( key );

			if ( !_vehicleMarkers.TryGetValue( key, out var icon ) || icon is null || !icon.IsValid() )
			{
				icon = new Panel { Parent = _vehicleLayer };
				icon.Style.Set( "position", "absolute" );
				icon.Style.Width = Length.Pixels( PinSizePixels );
				icon.Style.Height = Length.Pixels( PinSizePixels );
				icon.Style.Set( "overflow", "visible" );
				icon.Style.Set( "pointer-events", "none" );
				MenuUiTextures.ApplyBackground( icon, MapPinCatalog.VehicleTexturePathFor( vehicle.MapPinIcon ) );
				if ( _showPinNames )
					AddMarkerLabel( icon, vehicle.DisplayName, PinSizePixels + 1f, Color.White );
				_vehicleMarkers[key] = icon;
			}

			var meters = TerrainWorldUnits.EngineToMeters( vehicle.WorldPosition );
			var uv = WorldToLayerUv( new Vector2( meters.x, meters.y ) );
			PlaceCenter( icon, uv, -half, -half );
		}

		for ( var i = 0; i < _staleVehicleKeys.Count; i++ )
		{
			if ( _vehicleMarkers.TryGetValue( _staleVehicleKeys[i], out var icon ) )
			{
				if ( icon is not null )
					_placed.Remove( icon );
				icon?.Delete( true );
			}
			_vehicleMarkers.Remove( _staleVehicleKeys[i] );
		}
	}

	/// <summary>
	/// The local player's corpse bags (<see cref="CorpseBag"/>): a sack pin where each one lies, gone when the bag is
	/// emptied. Like the vehicle markers it is not a saved pin; unlike them only the bag's owner sees it.
	/// </summary>
	void UpdateCorpseBagMarkers()
	{
		if ( _vehicleLayer is null || !_vehicleLayer.IsValid() )
			return;

		_staleVehicleKeys.Clear();
		foreach ( var key in _corpseBagMarkers.Keys )
			_staleVehicleKeys.Add( key );

		var half = PinSizePixels * 0.5f;
		var bags = CorpseBag.Registered;
		for ( var i = 0; i < bags.Count; i++ )
		{
			var bag = bags[i];
			if ( bag is null || !bag.IsValid() || !bag.IsLocalPlayers )
				continue;

			var key = bag.GameObject.Id;
			_staleVehicleKeys.Remove( key );

			if ( !_corpseBagMarkers.TryGetValue( key, out var icon ) || icon is null || !icon.IsValid() )
			{
				icon = new Panel { Parent = _vehicleLayer };
				icon.Style.Set( "position", "absolute" );
				icon.Style.Width = Length.Pixels( PinSizePixels );
				icon.Style.Height = Length.Pixels( PinSizePixels );
				icon.Style.Set( "overflow", "visible" );
				icon.Style.Set( "pointer-events", "none" );
				MenuUiTextures.ApplyBackground( icon, CorpseBag.MapPinTexturePath );
				if ( _showPinNames )
					AddMarkerLabel( icon, "Your corpse bag", PinSizePixels + 1f, Color.White );
				_corpseBagMarkers[key] = icon;
			}

			var meters = TerrainWorldUnits.EngineToMeters( bag.WorldPosition );
			var uv = WorldToLayerUv( new Vector2( meters.x, meters.y ) );
			PlaceCenter( icon, uv, -half, -half );
		}

		for ( var i = 0; i < _staleVehicleKeys.Count; i++ )
		{
			if ( _corpseBagMarkers.TryGetValue( _staleVehicleKeys[i], out var icon ) )
			{
				if ( icon is not null )
					_placed.Remove( icon );
				icon?.Delete( true );
			}
			_corpseBagMarkers.Remove( _staleVehicleKeys[i] );
		}
	}

	// ------------------------------------------------------------------
	// Dev map markers (Dev tools switches, Mark 2026-12-23)
	// ------------------------------------------------------------------

	sealed class DevMarkerView
	{
		public Panel Root;
		public Label Label;
		public string Text;
	}

	static List<DevMarkerView>[] CreateDevPools()
	{
		var pools = new List<DevMarkerView>[DevMapMarkers.SlotCount];
		for ( var i = 0; i < pools.Length; i++ )
			pools[i] = new List<DevMarkerView>();
		return pools;
	}

	/// <summary>Per slot: marker edge (px on the Map page; the minimap draws them at <see cref="DevMinimapScale"/>), fill, rim, shape.</summary>
	static (float Size, Color Fill, Color Rim, float RimPx, bool Diamond, bool Round) DevStyle( DevMapMarkers.Slot slot ) => slot switch
	{
		DevMapMarkers.Slot.Feral => (9f, new Color( 1f, 0.23f, 0.19f ), new Color( 0.12f, 0f, 0f ), 1f, false, true),
		DevMapMarkers.Slot.Animal => (8f, new Color( 0.3f, 0.85f, 0.39f ), new Color( 0.02f, 0.17f, 0.05f ), 1f, false, true),
		DevMapMarkers.Slot.Camp => (13f, new Color( 1f, 0.58f, 0f ), new Color( 0.17f, 0.08f, 0f ), 2f, false, false),
		DevMapMarkers.Slot.Poi => (13f, new Color( 0.2f, 0.76f, 1f ), new Color( 0f, 0.13f, 0.2f ), 2f, true, false),
		DevMapMarkers.Slot.Boss => (22f, Color.White, Color.Transparent, 0f, false, false),
		_ => (10f, new Color( 0.71f, 0.42f, 1f ), new Color( 0.12f, 0f, 0.2f ), 1f, true, false),
	};

	const float DevMinimapScale = 0.75f;

	static string DevLegendName( DevMapMarkers.Slot slot ) => slot switch
	{
		DevMapMarkers.Slot.Feral => "Ferals",
		DevMapMarkers.Slot.Animal => "Animals",
		DevMapMarkers.Slot.Camp => "Scav camps",
		DevMapMarkers.Slot.Poi => "POIs",
		DevMapMarkers.Slot.Boss => "Boss spots",
		_ => "Levite (bismuth) veins",
	};

	/// <summary>Bottom-left of the Map page: one row per dev marker kind that is on (hidden while all are off).</summary>
	void BuildDevLegend()
	{
		_devLegend = new Panel { Parent = _host };
		_devLegend.Style.Set( "position", "absolute" );
		_devLegend.Style.Set( "left", "10px" );
		_devLegend.Style.Set( "bottom", "10px" );
		_devLegend.Style.Set( "flex-direction", "column" );
		_devLegend.Style.Set( "gap", "3px" );
		_devLegend.Style.Set( "padding", "6px 8px" );
		_devLegend.Style.Set( "border-radius", UiStyle.Px( UiTheme.Metrics.Radius ) );
		_devLegend.Style.BackgroundColor = UiTheme.Colors.TooltipColor;
		_devLegend.Style.Set( "pointer-events", "none" );
		_devLegend.Style.Set( "z-index", "6" );
		_devLegend.Style.Set( "display", "none" );

		for ( var i = 0; i < DevMapMarkers.SlotCount; i++ )
		{
			var slot = (DevMapMarkers.Slot)i;
			var style = DevStyle( slot );
			var row = new Panel { Parent = _devLegend };
			row.Style.Set( "flex-direction", "row" );
			row.Style.Set( "align-items", "center" );
			row.Style.Set( "gap", "6px" );
			row.Style.Set( "pointer-events", "none" );

			var swatch = new Panel { Parent = row };
			swatch.Style.Width = Length.Pixels( 12f );
			swatch.Style.Height = Length.Pixels( 12f );
			swatch.Style.Set( "flex-shrink", "0" );
			swatch.Style.Set( "pointer-events", "none" );
			if ( slot == DevMapMarkers.Slot.Boss )
				MenuUiTextures.ApplyBackground( swatch, MapPinCatalog.CrossOffTexturePath );
			else
			{
				swatch.Style.BackgroundColor = style.Fill;
				swatch.Style.BorderWidth = Length.Pixels( 1f );
				swatch.Style.BorderColor = style.Rim;
				if ( style.Round )
					swatch.Style.Set( "border-radius", "50%" );
				else if ( style.Diamond )
					swatch.Style.Set( "transform", "rotate(45deg) scale(0.8)" );
			}

			var label = new Label { Parent = row, Text = "" };
			UiStyle.Text( label, UiText.Hud, 13f );
			label.Style.Set( "white-space", "nowrap" );
			label.Style.Set( "pointer-events", "none" );
			_devLegendRows[i] = label;
		}
	}

	/// <summary>
	/// Every dev marker kind that is on, at its world point (constant screen size like the pins). Pooled panels: a refresh
	/// only re-places them (<see cref="PlaceCenter"/> skips unchanged ones) and hides the spare ones; nothing is rebuilt.
	/// </summary>
	void UpdateDevMarkers()
	{
		if ( _devLayer is null || !_devLayer.IsValid() )
			return;

		var any = DevToolsSettings.AnyMapMarkers;
		SetStyleIfChanged( _devLayer, "display", any ? "flex" : "none" );
		SetStyleIfChanged( _devLegend, "display", any ? "flex" : "none" );
		if ( !any )
		{
			DevMapMarkers.Tick( Sandbox.Game.ActiveScene, _manager, Vector2.Zero );   // lets the lists go
			return;
		}

		DevMapMarkers.Tick( Sandbox.Game.ActiveScene, _manager, DevViewerMeters() );
		if ( DevMapMarkers.Version == _builtDevVersion && _builtDevRadarMode == _radarMode )
			return;
		_builtDevVersion = DevMapMarkers.Version;
		_builtDevRadarMode = _radarMode;

		for ( var i = 0; i < DevMapMarkers.SlotCount; i++ )
		{
			var slot = (DevMapMarkers.Slot)i;
			var markers = DevMapMarkers.IsOn( slot ) ? DevMapMarkers.Get( slot ) : Array.Empty<DevMapMarkers.Marker>();
			var pool = _devPools[i];
			var size = DevStyle( slot ).Size * (_fillParent ? 1f : DevMinimapScale);
			var half = size * 0.5f;

			for ( var m = 0; m < markers.Count; m++ )
			{
				if ( m >= pool.Count )
					pool.Add( CreateDevMarker( slot, size ) );
				var view = pool[m];
				if ( view.Root is null || !view.Root.IsValid() )
					continue;

				var marker = markers[m];
				PlaceCenter( view.Root, WorldToLayerUv( marker.Meters ), -half, -half );
				SetStyleIfChanged( view.Root, "display", "flex" );
				if ( view.Label is not null && view.Label.IsValid() && !string.Equals( view.Text, marker.Label, StringComparison.Ordinal ) )
				{
					view.Text = marker.Label;
					view.Label.Text = marker.Label ?? "";
				}
			}

			for ( var m = markers.Count; m < pool.Count; m++ )
				SetStyleIfChanged( pool[m].Root, "display", "none" );

			UpdateDevLegendRow( slot, markers.Count );
		}
	}

	/// <summary>The map's centre player: the stream position on the world map, the camera on the local radar.</summary>
	Vector2 DevViewerMeters()
	{
		if ( !_radarMode && _manager is not null && _manager.IsValid() && _manager.HasStreamPosition )
			return new Vector2( _manager.StreamXMeters, _manager.StreamYMeters );

		return _radarOriginMeters;
	}

	void UpdateDevLegendRow( DevMapMarkers.Slot slot, int count )
	{
		var label = _devLegendRows[(int)slot];
		if ( label is null || !label.IsValid() )
			return;

		var on = DevMapMarkers.IsOn( slot );
		SetStyleIfChanged( label.Parent, "display", on ? "flex" : "none" );
		if ( !on )
			return;

		var planning = DevMapMarkers.Planning ? ", planning..." : "";
		var text = slot switch
		{
			DevMapMarkers.Slot.Feral or DevMapMarkers.Slot.Animal => $"{DevLegendName( slot )}: {count} (live, only where streamed in)",
			DevMapMarkers.Slot.Boss => $"{DevLegendName( slot )}: {count} (seeded, whole world)",
			DevMapMarkers.Slot.Levite => $"{DevLegendName( slot )}: {count} (seeded, {DevMapMarkers.LeviteRadiusMeters / 1000f:0.#} km{planning})",
			_ => $"{DevLegendName( slot )}: {count} (seeded, {DevMapMarkers.SiteRadiusMeters / 1000f:0.#} km{planning})",
		};
		if ( !string.Equals( label.Text, text, StringComparison.Ordinal ) )
			label.Text = text;
	}

	DevMarkerView CreateDevMarker( DevMapMarkers.Slot slot, float size )
	{
		var style = DevStyle( slot );
		var root = new Panel { Parent = _devLayer };
		root.Style.Set( "position", "absolute" );
		root.Style.Width = Length.Pixels( size );
		root.Style.Height = Length.Pixels( size );
		root.Style.Set( "overflow", "visible" );
		root.Style.Set( "pointer-events", "none" );

		// The shape is a child so a diamond's rotation never turns its label.
		var shape = new Panel { Parent = root };
		FillAbsolute( shape );
		shape.Style.Set( "pointer-events", "none" );
		if ( slot == DevMapMarkers.Slot.Boss )
			MenuUiTextures.ApplyBackground( shape, MapPinCatalog.CrossOffTexturePath );
		else
		{
			shape.Style.BackgroundColor = style.Fill;
			if ( style.RimPx > 0f )
			{
				shape.Style.BorderWidth = Length.Pixels( style.RimPx );
				shape.Style.BorderColor = style.Rim;
			}

			if ( style.Round )
				shape.Style.Set( "border-radius", "50%" );
			else if ( style.Diamond )
				shape.Style.Set( "transform", "rotate(45deg) scale(0.75)" );
			else
				shape.Style.Set( "border-radius", "2px" );
		}

		// Site names on the Map page only (camps: layout and wall map; POIs: structure / landmark; boss spots).
		Label label = null;
		if ( _showPinNames && slot is DevMapMarkers.Slot.Camp or DevMapMarkers.Slot.Poi or DevMapMarkers.Slot.Boss )
		{
			label = new Label { Parent = root, Text = "" };
			label.Style.Set( "position", "absolute" );
			label.Style.Set( "top", $"{size + 1f:0.##}px" );
			label.Style.Set( "left", $"{-(PinLabelWidth - size) * 0.5f:0.##}px" );
			label.Style.Width = Length.Pixels( PinLabelWidth );
			label.Style.Set( "justify-content", "center" );
			label.Style.Set( "text-align", "center" );
			UiStyle.Text( label, UiText.Hud, 11f );
			label.Style.FontColor = style.Fill;
			label.Style.Set( "white-space", "nowrap" );
			label.Style.Set( "pointer-events", "none" );
		}

		return new DevMarkerView { Root = root, Label = label };
	}

	void RebuildPings( IReadOnlyList<MapPingFeed.Ping> pings )
	{
		foreach ( var (ring, _) in _pingPanels )
			ring?.Delete( true );
		_pingPanels.Clear();

		if ( _pingLayer is null || !_pingLayer.IsValid() )
			return;

		var half = PingSizePixels * 0.5f;
		foreach ( var ping in pings )
		{
			var uv = WorldToLayerUv( ping.WorldMeters );
			var ring = new Panel { Parent = _pingLayer };
			ring.Style.Set( "position", "absolute" );
			ring.Style.Left = Length.Percent( uv.x * 100f );
			ring.Style.Top = Length.Percent( uv.y * 100f );
			ring.Style.Width = Length.Pixels( PingSizePixels );
			ring.Style.Height = Length.Pixels( PingSizePixels );
			ring.Style.Set( "margin-left", $"{-half:0.##}px" );
			ring.Style.Set( "margin-top", $"{-half:0.##}px" );
			ring.Style.Set( "border-radius", "50%" );
			ring.Style.Set( "border-width", "3px" );
			ring.Style.Set( "border-color", "#ffe14d" );
			ring.Style.BackgroundColor = new Color( 1f, 0.88f, 0.3f, 0.25f );
			ring.Style.Set( "overflow", "visible" );
			ring.Style.Set( "pointer-events", "none" );

			if ( _showPinNames && !string.IsNullOrWhiteSpace( ping.SenderName ) )
			{
				var label = new Label { Parent = ring, Text = ping.SenderName };
				label.Style.Set( "position", "absolute" );
				label.Style.Set( "top", $"{PingSizePixels - 2f:0.##}px" );
				label.Style.Set( "left", $"{-(PinLabelWidth - PingSizePixels) * 0.5f:0.##}px" );
				label.Style.Width = Length.Pixels( PinLabelWidth );
				label.Style.Set( "justify-content", "center" );
				label.Style.Set( "text-align", "center" );
				label.Style.FontColor = new Color( 1f, 0.92f, 0.4f );
				label.Style.FontSize = Length.Pixels( 12f );
				label.Style.Set( "text-shadow", "0 0 3px #000, 1px 1px 0 #000" );
				label.Style.Set( "white-space", "nowrap" );
				label.Style.Set( "pointer-events", "none" );
			}

			_pingPanels.Add( (ring, ping.StartedAt) );
		}
	}

	/// <summary>Pings pulse so a fresh one catches the eye without needing a sound.</summary>
	void AnimatePings()
	{
		if ( _pingPanels.Count == 0 )
			return;

		var now = MapPingFeed.Now;
		foreach ( var (ring, startedAt) in _pingPanels )
		{
			if ( ring is null || !ring.IsValid() )
				continue;

			var age = (float)(now - startedAt);
			var pulse = 0.55f + 0.45f * MathF.Abs( MathF.Sin( age * 4f ) );
			var fade = Math.Clamp( (MapPingFeed.LifetimeSeconds - age) / 2f, 0f, 1f );
			ring.Style.Set( "opacity", $"{pulse * fade:0.##}" );
		}
	}
}
