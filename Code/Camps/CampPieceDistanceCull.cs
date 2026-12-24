using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// How far away enemy camps are drawn, on every machine, twice a second.
/// <para>Near (Mark 2026-11-19: "camps are always rendered once you find them, can you make those disappear at a
/// distance?"): a stamped camp's pieces stay in the world for the session, so each piece flagged
/// <see cref="BuildPiece.WorldCampPiece"/> draws its own models and lights only inside
/// <see cref="EnemyCampCatalog.DetailViewMeters"/> (200 m) of the local camera. Draw only: colliders, nav, health and the
/// host's bookkeeping are untouched.</para>
/// <para>Far (Mark 2026-12-23: "We need LOD for the scav camps, need to see them frm even further away than the scavs
/// themselves!"): out to <see cref="EnemyCampCatalog.FarViewMeters"/> (525 m, 1.5x the 350 m a scav stays in the world,
/// <see cref="EntityChunkMemory.EnemyDespawnRangeMeters"/>) a render-only stand-in draws instead, built from each model's
/// low-detail <c>&lt;model&gt;_far.vmdl</c> (<see cref="FarTwinOf"/>; Tools/item_models/feral_camp_models.py --far; the
/// full model where there is none):</para>
/// <list type="bullet">
/// <item>a stamped piece gets its own far twin (its renderers' far models at their transforms), shown exactly while the
/// piece itself is hidden and inside the far distance, so a broken or looted camp reads as it stands;</item>
/// <item>a camp the host has not stamped yet (it stamps inside Collision Range, about 240 m, like every scav) is planned
/// here from the seed (<see cref="EnemyCampSites.TryPlanSite"/> and <see cref="EnemyCampSites.ResolveLayout"/>: the same
/// layout, facing and wall-map roll the stamp will use) and drawn as a far version of its layout
/// (<c>PoiSpawner.BuildFarProxy</c> with far models) at the planner's ground height, the pattern <see cref="PoiFarView"/>
/// uses for structures. It goes for good once real camp pieces stand at the site (<see cref="RealPieceStood"/>).</item>
/// </list>
/// Nothing far is networked, saved, lit or solid; no camp light draws past the detail distance.
/// </summary>
public sealed class CampPieceDistanceCull : GameObjectSystem
{
	/// <summary>The near distance (metres), <see cref="EnemyCampCatalog.DetailViewMeters"/>.</summary>
	public static float HideMeters => EnemyCampCatalog.DetailViewMeters;
	/// <summary>Hysteresis: something hidden at a distance shows again this much closer, so it never flickers at the edge.</summary>
	const float DetailShowGapMeters = 15f;
	const float FarShowGapMeters = 25f;
	/// <summary>Real camp pieces within this (horizontal) of a planned site's origin mean the real camp stands there (fence ring ~9.5 m, banners 9.4 m).</summary>
	const float SiteMatchMeters = 16f;
	const int PlansPerTick = 4;
	const double CheckSeconds = 0.5;

	/// <summary>Camp lights cast shadows only within this of the camera.</summary>
	const float LightShadowMeters = 35f;
	static float ShadowSq => TerrainWorldUnits.MetersToEngine( LightShadowMeters ) * TerrainWorldUnits.MetersToEngine( LightShadowMeters );

	sealed class PieceDraw
	{
		public ModelRenderer[] Renderers;
		public Light[] Lights;
		/// <summary>The prefab's Shadows per light: only those cast shadows, and only within <see cref="LightShadowMeters"/>.</summary>
		public bool[] LightShadows;
		public bool ShadowsNear;
		public bool Hidden;
		public GameObject Twin;
	}

	sealed class PlannedCamp
	{
		public EnemyCampSites.Site Site;
		public Vector3 Origin;
		public string Name;
		public List<(string PieceId, float X, float Y, float Z, float YawDegrees)> Rows;
		public GameObject Proxy;
		public bool Stood;
	}

	static readonly Dictionary<Model, Model> FarByModel = new();

	readonly Dictionary<BuildPiece, PieceDraw> _pieces = new();
	readonly List<BuildPiece> _gone = new();
	readonly Dictionary<string, PlannedCamp> _cells = new( StringComparer.Ordinal );
	readonly HashSet<string> _empty = new( StringComparer.Ordinal );
	readonly List<Vector3> _realOrigins = new();
	TerrainPreviewSettings _settings;
	double _nextCheck;

	public CampPieceDistanceCull( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, Tick, "CampPieceDistanceCull" );
	}

	/// <summary>
	/// The low-detail twin of <paramref name="model"/>: <c>&lt;model&gt;_far.vmdl</c> beside it when one is there (compiled or
	/// not) and loads, else the model itself. Cached per model.
	/// </summary>
	public static Model FarTwinOf( Model model )
	{
		if ( model is null )
			return null;
		if ( FarByModel.TryGetValue( model, out var far ) )
			return far;

		far = model;
		var path = model.ResourcePath;
		if ( !string.IsNullOrEmpty( path ) && path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase )
			&& !path.EndsWith( "_far.vmdl", StringComparison.OrdinalIgnoreCase ) )
		{
			var farPath = path[..^5] + "_far.vmdl";
			if ( FileSystem.Mounted.FileExists( farPath ) || FileSystem.Mounted.FileExists( farPath + "_c" ) )
			{
				var loaded = Model.Load( farPath );
				if ( loaded is not null && !loaded.IsError )
					far = loaded;
			}
		}
		FarByModel[model] = far;
		return far;
	}

	/// <summary>A real camp piece just stood at <paramref name="position"/> (<see cref="BuildPiece.WorldCampPiece"/> set): the far
	/// version of its site hides now, not at the next check, so the two never double up for half a second.</summary>
	public void RealPieceStood( Vector3 position )
	{
		var r = TerrainWorldUnits.MetersToEngine( SiteMatchMeters );
		foreach ( var camp in _cells.Values )
		{
			if ( (camp.Origin - position).WithZ( 0f ).LengthSquared > r * r )
				continue;
			camp.Stood = true;
			if ( camp.Proxy is not null && camp.Proxy.IsValid() )
				camp.Proxy.Enabled = false;
		}
	}

	void Tick()
	{
		if ( Scene is null || !Scene.IsValid() || Scene.IsEditor || Application.IsHeadless || Time.NowDouble < _nextCheck )
			return;
		_nextCheck = Time.NowDouble + CheckSeconds;

		var camera = Scene.Camera;
		if ( camera is null || !camera.IsValid() )
			return;

		var cam = camera.WorldPosition;
		var detail = TerrainWorldUnits.MetersToEngine( EnemyCampCatalog.DetailViewMeters );
		var detailShow = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, EnemyCampCatalog.DetailViewMeters - DetailShowGapMeters ) );
		var far = TerrainWorldUnits.MetersToEngine( EnemyCampCatalog.FarViewMeters );
		var farShow = TerrainWorldUnits.MetersToEngine( Math.Max( 0f, EnemyCampCatalog.FarViewMeters - FarShowGapMeters ) );

		CullRealPieces( cam, detail * detail, detailShow * detailShow, far * far, farShow * farShow );
		UpdatePlannedCamps( cam, far * far, farShow * farShow );
	}

	/// <summary>Real pieces: their own models inside the detail distance, their far twin from there to the far distance.</summary>
	void CullRealPieces( Vector3 cam, float detailSq, float detailShowSq, float farSq, float farShowSq )
	{
		_realOrigins.Clear();
		foreach ( var piece in Scene.GetAllComponents<BuildPiece>() )
		{
			if ( !piece.WorldCampPiece )
				continue;
			_realOrigins.Add( piece.WorldPosition );

			if ( !_pieces.TryGetValue( piece, out var draw ) )
			{
				// the renderers that draw now (one the prefab keeps switched off stays off); every light, as before
				draw = new PieceDraw
				{
					Renderers = piece.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ).Where( r => r.Enabled && r.Model is not null ).ToArray(),
					Lights = piece.Components.GetAll<Light>( FindMode.EverythingInSelfAndDescendants ).ToArray(),
				};
				draw.LightShadows = draw.Lights.Select( l => l is { IsValid: true } && l.Shadows ).ToArray();
				draw.ShadowsNear = true;
				_pieces[piece] = draw;
			}

			var distSq = (piece.WorldPosition - cam).LengthSquared;

			// A camp fire is a shadow-casting point light (6 shadow views); every camp passed kept one (2026-12-24 perf
			// pass). Shadows only near the camera; the light itself goes with the pieces below.
			var shadowsNear = distSq <= ShadowSq;
			if ( shadowsNear != draw.ShadowsNear )
			{
				draw.ShadowsNear = shadowsNear;
				for ( var i = 0; i < draw.Lights.Length; i++ )
				{
					if ( draw.Lights[i] is { IsValid: true } light && draw.LightShadows[i] )
						light.Shadows = shadowsNear;
				}
			}
			var hidden = draw.Hidden ? distSq > detailShowSq : distSq > detailSq;
			if ( hidden != draw.Hidden )
			{
				draw.Hidden = hidden;
				foreach ( var renderer in draw.Renderers )
				{
					if ( renderer is not null && renderer.IsValid() )
						renderer.Enabled = !hidden;
				}
				foreach ( var light in draw.Lights )
				{
					if ( light is not null && light.IsValid() )
						light.Enabled = !hidden;
				}
			}

			// the far twin: while the piece is hidden and inside the far distance
			var twinShown = draw.Twin is not null && draw.Twin.IsValid() && draw.Twin.Enabled;
			var wantTwin = hidden && (twinShown ? distSq <= farSq : distSq <= farShowSq);
			if ( wantTwin && (draw.Twin is null || !draw.Twin.IsValid()) )
				draw.Twin = BuildTwin( piece, draw.Renderers );
			else if ( draw.Twin is not null && draw.Twin.IsValid() && draw.Twin.Enabled != wantTwin )
				draw.Twin.Enabled = wantTwin;
			// well out of range: let the twin go rather than keep it hidden for the session
			if ( !wantTwin && draw.Twin is not null && distSq > farSq * 4f )
			{
				if ( draw.Twin.IsValid() )
					draw.Twin.Destroy();
				draw.Twin = null;
			}
		}

		// Pieces that were destroyed (camp cleared, fence broken) leave the cache, and their twins with them.
		foreach ( var (piece, draw) in _pieces )
		{
			if ( piece is not null && piece.IsValid() )
				continue;
			if ( draw.Twin is not null && draw.Twin.IsValid() )
				draw.Twin.Destroy();
			_gone.Add( piece );
		}
		foreach ( var piece in _gone )
			_pieces.Remove( piece );
		_gone.Clear();
	}

	/// <summary>A piece's renderers as far models at their world transforms, render only.</summary>
	GameObject BuildTwin( BuildPiece piece, ModelRenderer[] renderers )
	{
		var root = new GameObject( true, $"camp_far_{piece.PieceId}" );
		root.NetworkMode = NetworkMode.Never;
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		root.Parent = Scene;
		root.WorldPosition = piece.WorldPosition;
		foreach ( var source in renderers )
		{
			if ( source is null || !source.IsValid() || source.Model is null )
				continue;
			var model = FarTwinOf( source.Model );
			if ( model is null || model.IsError )
				continue;
			var go = new GameObject( true, "far_piece" );
			go.NetworkMode = NetworkMode.Never;
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.Parent = root;
			go.WorldTransform = source.GameObject.WorldTransform;
			var renderer = go.Components.Create<ModelRenderer>();
			renderer.Model = model;
			renderer.Tint = source.Tint;
			renderer.RenderType = ModelRenderer.ShadowRenderType.On;
			// an override is laid out for the model's own UVs: a far model keeps its own material
			if ( source.MaterialOverride is not null && ReferenceEquals( model, source.Model ) )
				renderer.MaterialOverride = source.MaterialOverride;
		}
		return root;
	}

	/// <summary>Camp sites near the camera that have no real pieces yet: their far version inside the far distance.</summary>
	void UpdatePlannedCamps( Vector3 cam, float farSq, float farShowSq )
	{
		var manager = Scene.GetAllComponents<TerrainWorldManager>().FirstOrDefault();
		if ( manager is null || !manager.TryGetPoiPlanning( out var settings, out var backend, out var forest ) )
		{
			ClearPlanned();
			return;
		}
		if ( !ReferenceEquals( settings, _settings ) )
		{
			// a new world: every cached plan and far version belongs to the old one
			ClearPlanned();
			_settings = settings;
		}

		var camM = TerrainWorldUnits.EngineToMeters( cam );
		PlanCellsNear( settings, backend, forest, camM.x, camM.y, EnemyCampCatalog.FarViewMeters );

		var matchSq = MathF.Pow( TerrainWorldUnits.MetersToEngine( SiteMatchMeters ), 2f );
		foreach ( var camp in _cells.Values )
		{
			if ( !camp.Stood )
			{
				foreach ( var p in _realOrigins )
				{
					if ( (p - camp.Origin).WithZ( 0f ).LengthSquared <= matchSq )
					{
						camp.Stood = true;   // the real camp stands: its pieces and their twins draw it from here on
						break;
					}
				}
			}

			var distSq = (camp.Origin - cam).LengthSquared;
			var shown = camp.Proxy is not null && camp.Proxy.IsValid() && camp.Proxy.Enabled;
			var want = !camp.Stood && (shown ? distSq <= farSq : distSq <= farShowSq);

			if ( want && (camp.Proxy is null || !camp.Proxy.IsValid()) )
			{
				camp.Proxy = PoiSpawner.BuildFarProxy( Scene, camp.Name, camp.Rows, camp.Origin, camp.Site.YawDegrees, farModels: true );
				if ( camp.Proxy is not null )
					camp.Proxy.Parent = Scene;
			}
			else if ( camp.Proxy is not null && camp.Proxy.IsValid() && camp.Proxy.Enabled != want )
				camp.Proxy.Enabled = want;

			// stood for good, or well out of range: let the far version go rather than keep it hidden
			if ( camp.Proxy is not null && !want && (camp.Stood || distSq > farSq * 4f) )
			{
				if ( camp.Proxy.IsValid() )
					camp.Proxy.Destroy();
				camp.Proxy = null;
			}
		}
	}

	/// <summary>Plan every camp row's cells within reach of the camera, a few new cells a tick (cached for the world).</summary>
	void PlanCellsNear( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, TerrainVegetationScatter.ForestPatchField forest, float x, float y, float reach )
	{
		var budget = PlansPerTick;
		foreach ( TerrainPreviewBiomeId biome in Enum.GetValues<TerrainPreviewBiomeId>() )
		{
			if ( biome is TerrainPreviewBiomeId.None or TerrainPreviewBiomeId.Water )
				continue;
			foreach ( var entry in BiomePopulationCatalog.GetEntries( biome ) )
			{
				if ( entry.CampId is null || !EnemyCampCatalog.TryGet( entry.CampId, out var campRow ) )
					continue;
				var spacing = Math.Clamp( entry.SpacingMeters, 64f, 4000f );
				var loX = (int)MathF.Floor( (x - reach) / spacing );
				var hiX = (int)MathF.Floor( (x + reach) / spacing );
				var loY = (int)MathF.Floor( (y - reach) / spacing );
				var hiY = (int)MathF.Floor( (y + reach) / spacing );
				for ( var cy = loY; cy <= hiY; cy++ )
				{
					for ( var cx = loX; cx <= hiX; cx++ )
					{
						var key = $"{biome}:{entry.EntityId}:{cx}:{cy}";
						if ( _cells.ContainsKey( key ) || _empty.Contains( key ) )
							continue;
						if ( budget-- <= 0 )
							return;
						if ( !EnemyCampSites.TryPlanSite( settings, backend, settings.WorldSeed, entry, biome, forest, cx, cy, out var site ) )
						{
							_empty.Add( key );
							continue;
						}
						_cells[key] = PlanCamp( campRow, entry, settings.WorldSeed, site );
					}
				}
			}
		}
	}

	/// <summary>The rows the stamp would place at <paramref name="site"/>: its layout, its wall-map roll, minus pieces the world
	/// save holds as gone (known on the host only).</summary>
	static PlannedCamp PlanCamp( EnemyCampData campRow, in BiomePopulationEntry entry, int worldSeed, in EnemyCampSites.Site site )
	{
		var layout = EnemyCampSites.ResolveLayout( campRow, entry, worldSeed, site.CellX, site.CellY, out var prefix, out var wallMap );
		var rows = new List<(string PieceId, float X, float Y, float Z, float YawDegrees)>();
		for ( var i = 0; i < layout.Pieces.Count; i++ )
		{
			var piece = layout.Pieces[i];
			if ( piece is null || string.IsNullOrWhiteSpace( piece.PieceId ) || (piece.WallMap && !wallMap) )
				continue;
			if ( WorldLootSave.IsGone( WorldLootSave.CampKey( prefix, i ) ) )
				continue;
			rows.Add( (piece.PieceId, piece.X, piece.Y, piece.Z, piece.YawDegrees) );
		}
		return new PlannedCamp
		{
			Site = site,
			Origin = TerrainWorldUnits.MetersToEngine( new Vector3( site.X, site.Y, site.HeightMeters ) ),
			Name = $"camp_far_{layout.Id}",
			Rows = rows,
		};
	}

	void ClearPlanned()
	{
		foreach ( var camp in _cells.Values )
		{
			if ( camp.Proxy is not null && camp.Proxy.IsValid() )
				camp.Proxy.Destroy();
		}
		_cells.Clear();
		_empty.Clear();
	}
}
