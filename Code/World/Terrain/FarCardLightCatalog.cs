using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// The far impostor cards' colour scale per species against the sun's elevation (<c>Assets/data/far_card_light.json</c>;
/// the file documents its keys). A flat card and a LOD3 crown of leaf cards split their light between the sun and the sky
/// in other proportions, and the split moves with the sun: one fixed correction matched noon and left the cards 10 %
/// dark at 16:00 (Mark 2026-11-24: "the LOD models for the different kinds of trees are drastically different colors so the
/// popping is so obvious"). <see cref="TerrainWorldManager"/> blends the keys by the live sun elevation;
/// <c>far_tree_match cards apply</c> measures and moves the key at the current elevation.
/// </summary>
public static class FarCardLightCatalog
{
	const string FilePath = "data/far_card_light.json";

	public sealed class Key
	{
		public float SunElevation { get; set; }
		public float[] Rgb { get; set; } = [1f, 1f, 1f];
		[System.Text.Json.Serialization.JsonIgnore]
		public Vector3 Scale => Rgb is { Length: >= 3 } c ? new Vector3( c[0], c[1], c[2] ) : Vector3.One;
	}

	sealed class LightFile
	{
		public List<Key> Elm { get; set; } = new();
		public List<Key> Conifer { get; set; } = new();
	}

	static List<Key> _elm = new();
	static List<Key> _conifer = new();
	static bool _loaded;

	/// <summary>Bumped whenever a key changes (load, reload, apply), so the manager re-pushes its attributes.</summary>
	public static int Version { get; private set; }

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		Version++;
		_elm = new();
		_conifer = new();
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
			{
				Log.Warning( $"[FarCardLight] {FilePath} missing: far cards unscaled" );
				return;
			}
			var file = JsonSerializer.Deserialize<LightFile>( FileSystem.Mounted.ReadAllText( FilePath ), JsonOptions );
			_elm = (file?.Elm ?? new()).Where( k => k is not null ).OrderBy( k => k.SunElevation ).ToList();
			_conifer = (file?.Conifer ?? new()).Where( k => k is not null ).OrderBy( k => k.SunElevation ).ToList();
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[FarCardLight] Failed to load {FilePath}: {ex.Message}" );
		}
	}

	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	/// <summary>The colour scale for a species at a sun elevation (degrees, negative = below the horizon): linear between keys, held past the ends.</summary>
	public static Vector3 Evaluate( bool conifer, float sunElevationDegrees )
	{
		EnsureLoaded();
		var keys = conifer ? _conifer : _elm;
		if ( keys.Count == 0 )
			return Vector3.One;
		if ( sunElevationDegrees <= keys[0].SunElevation )
			return keys[0].Scale;
		for ( var i = 1; i < keys.Count; i++ )
		{
			if ( sunElevationDegrees > keys[i].SunElevation )
				continue;
			var a = keys[i - 1];
			var b = keys[i];
			var t = (sunElevationDegrees - a.SunElevation) / Math.Max( 0.001f, b.SunElevation - a.SunElevation );
			return Vector3.Lerp( a.Scale, b.Scale, t );
		}
		return keys[^1].Scale;
	}

	/// <summary>Dev (<c>far_tree_match cards apply</c>): set the key at this elevation (within 2°), or add one there. Runtime only: copy <see cref="Describe"/> into the file to keep it.</summary>
	public static void SetKey( bool conifer, float sunElevationDegrees, Vector3 scale )
	{
		EnsureLoaded();
		var keys = conifer ? _conifer : _elm;
		var key = keys.FirstOrDefault( k => MathF.Abs( k.SunElevation - sunElevationDegrees ) <= 2f );
		if ( key is null )
		{
			key = new Key { SunElevation = MathF.Round( sunElevationDegrees, 1 ) };
			keys.Add( key );
			keys.Sort( ( x, y ) => x.SunElevation.CompareTo( y.SunElevation ) );
		}
		key.Rgb = [MathF.Round( scale.x, 3 ), MathF.Round( scale.y, 3 ), MathF.Round( scale.z, 3 )];
		Version++;
	}

	/// <summary>One species' keys as JSON rows, to paste into the file.</summary>
	public static string Describe( bool conifer )
	{
		EnsureLoaded();
		var keys = conifer ? _conifer : _elm;
		return string.Join( ",\n", keys.Select( k => $"    {{ \"sunElevation\": {k.SunElevation:0.0}, \"rgb\": [ {k.Rgb[0]:0.000}, {k.Rgb[1]:0.000}, {k.Rgb[2]:0.000} ] }}" ) );
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};
}
