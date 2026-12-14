using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// Item id → the model a world pickup of it draws (<c>data/item_world_models.json</c>; Mark 2026-11-03: "use the models the
/// claude cloud agent made for all the items instead of just spheres"). The models are Tools/item_models' generated set under
/// <c>Assets/models/&lt;category&gt;/&lt;name&gt;/</c>, authored at the project's 40 u/m, so a drop with a model is drawn at scale 1.
/// An id that is not listed keeps the tinted dev rock. A value is one model path, or a list of variants of which each drop
/// picks one (<c>resource_stone</c>: the four <c>stone_drop*_v2</c> stones, the same models the hand-harvest stones in the
/// world draw). The file's <c>scales</c> map gives the size an id's drop is drawn at (default 1): forage that stands in the
/// world over life size drops out of an inventory at that same size (Mark 2026-11-24: "the item that drops should be the same
/// item that we see sitting in the world"). Loaded once (and again when the file changes) - never per frame.
/// </summary>
public static class ItemWorldModelCatalog
{
	const string DataPath = "data/item_world_models.json";

	static readonly Dictionary<string, string[]> ByResourceId = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, float> ScaleByResourceId = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;
	static int _loadedHash;
	// How many scale rows the last load read. A code hot reload can hand the table back empty while _loaded survives
	// (seen 2026-11-24: every drop went back to scale 1 until an editor restart) - a count that no longer matches reloads the file.
	static int _loadedScaleCount;

	sealed class FileData
	{
		[JsonPropertyName( "models" )]
		public Dictionary<string, JsonElement> Models { get; set; }

		[JsonPropertyName( "scales" )]
		public Dictionary<string, float> Scales { get; set; }
	}

	/// <summary>The size a drop of this id is drawn at when no standing plant hands its own size over (1 unless listed under <c>scales</c>).</summary>
	public static float GetDropScale( string resourceId )
	{
		if ( string.IsNullOrWhiteSpace( resourceId ) )
			return 1f;
		EnsureLoaded();
		return ScaleByResourceId.TryGetValue( ResourceCatalog.NormalizeResourceId( resourceId ), out var scale ) ? scale : 1f;
	}

	/// <summary>The model for an item id; <paramref name="variantRoll"/> picks among the id's variants (any int, wrapped).</summary>
	public static bool TryGetModelPath( string resourceId, out string modelPath, int variantRoll = 0 )
	{
		modelPath = null;
		if ( string.IsNullOrWhiteSpace( resourceId ) )
			return false;

		EnsureLoaded();
		if ( !ByResourceId.TryGetValue( ResourceCatalog.NormalizeResourceId( resourceId ), out var paths ) || paths.Length == 0 )
			return false;
		modelPath = paths[(int)((uint)variantRoll % (uint)paths.Length)];
		return true;
	}

	/// <summary>Is this model one of the id's listed world models? (A harvested plant drops as the very model that stood there when it is.)</summary>
	public static bool HasVariant( string resourceId, string modelPath )
	{
		if ( string.IsNullOrWhiteSpace( resourceId ) || string.IsNullOrWhiteSpace( modelPath ) )
			return false;
		EnsureLoaded();
		if ( !ByResourceId.TryGetValue( ResourceCatalog.NormalizeResourceId( resourceId ), out var paths ) )
			return false;
		var wanted = NormalizeModelPath( modelPath );
		foreach ( var path in paths )
		{
			if ( string.Equals( NormalizeModelPath( path ), wanted, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}

	/// <summary>One spelling for a model path: forward slashes, no leading slash, and the compiled <c>.vmdl_c</c> read as its <c>.vmdl</c>.</summary>
	static string NormalizeModelPath( string path )
	{
		var p = path.Trim().Replace( '\\', '/' ).TrimStart( '/' );
		if ( p.EndsWith( ".vmdl_c", StringComparison.OrdinalIgnoreCase ) )
			p = p.Substring( 0, p.Length - 2 );
		return p;
	}

	/// <summary>The file is re-read for edits at most this often (a burst of drops reads it once).</summary>
	const float ChangeCheckSeconds = 2f;
	static float _lastCheck = float.NegativeInfinity;

	public static void EnsureLoaded()
	{
		if ( _loaded && RealTime.Now - _lastCheck < ChangeCheckSeconds )
			return;
		_lastCheck = RealTime.Now;

		var json = FileSystem.Mounted.FileExists( DataPath ) ? FileSystem.Mounted.ReadAllText( DataPath ) : null;
		var hash = json?.GetHashCode() ?? 0;
		if ( _loaded && hash == _loadedHash && ScaleByResourceId.Count == _loadedScaleCount )
			return;

		_loaded = true;
		_loadedHash = hash;
		ByResourceId.Clear();
		ScaleByResourceId.Clear();
		_loadedScaleCount = 0;
		if ( string.IsNullOrWhiteSpace( json ) )
			return;

		try
		{
			var file = JsonSerializer.Deserialize<FileData>( json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true } );
			if ( file?.Scales is not null )
			{
				foreach ( var (id, scale) in file.Scales )
				{
					if ( !string.IsNullOrWhiteSpace( id ) && scale > 0f )
						ScaleByResourceId[ResourceCatalog.NormalizeResourceId( id )] = scale;
				}
			}
			_loadedScaleCount = ScaleByResourceId.Count;
			if ( file?.Models is null )
				return;
			var variants = new List<string>();
			foreach ( var (id, value) in file.Models )
			{
				if ( string.IsNullOrWhiteSpace( id ) )
					continue;
				variants.Clear();
				if ( value.ValueKind == JsonValueKind.String )
					variants.Add( value.GetString() );
				else if ( value.ValueKind == JsonValueKind.Array )
				{
					foreach ( var item in value.EnumerateArray() )
					{
						if ( item.ValueKind == JsonValueKind.String )
							variants.Add( item.GetString() );
					}
				}
				variants.RemoveAll( string.IsNullOrWhiteSpace );
				if ( variants.Count > 0 )
					ByResourceId[ResourceCatalog.NormalizeResourceId( id )] = variants.ConvertAll( v => v.Trim() ).ToArray();
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[ItemWorldModelCatalog] {DataPath}: {e.Message}" );
		}
	}
}
