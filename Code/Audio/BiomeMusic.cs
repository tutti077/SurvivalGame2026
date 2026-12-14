using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>One biome's music from <c>data/biome_music.json</c> (the file documents each value).</summary>
public sealed class BiomeMusicData
{
	public string Biome { get; set; } = string.Empty;
	public string Track { get; set; } = string.Empty;
	public float Volume { get; set; } = 0.18f;

	internal TerrainPreviewBiomeId BiomeId;
}

/// <summary>The per-biome music (<c>Assets/data/biome_music.json</c>).</summary>
public static class BiomeMusicCatalog
{
	const string FilePath = "data/biome_music.json";

	static readonly List<BiomeMusicData> Rows = new();
	static bool _loaded;

	/// <summary>Seconds a track takes to fade in or out when the camera's biome changes.</summary>
	public static float FadeSeconds { get; private set; } = 4f;

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		Rows.Clear();
		try
		{
			if ( !FileSystem.Mounted.FileExists( FilePath ) )
				return;
			var file = JsonSerializer.Deserialize<MusicFile>( FileSystem.Mounted.ReadAllText( FilePath ), JsonOptions );
			FadeSeconds = Math.Max( 0f, file?.FadeSeconds ?? 4f );
			foreach ( var row in file?.Biomes ?? new() )
			{
				if ( row is null || string.IsNullOrWhiteSpace( row.Track ) )
					continue;
				if ( !Enum.TryParse<TerrainPreviewBiomeId>( row.Biome?.Trim(), true, out var id ) )
				{
					Log.Warning( $"[BiomeMusic] unknown biome '{row.Biome}' in {FilePath}" );
					continue;
				}
				row.BiomeId = id;
				Rows.Add( row );
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[BiomeMusic] Failed to load {FilePath}: {ex.Message}" );
		}
	}

	public static void Reload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	/// <summary>The biome's row, or null when it has no music.</summary>
	public static BiomeMusicData RowFor( TerrainPreviewBiomeId biome )
	{
		EnsureLoaded();
		foreach ( var row in Rows )
		{
			if ( row.BiomeId == biome )
				return row;
		}
		return null;
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	sealed class MusicFile
	{
		public float FadeSeconds { get; set; } = 4f;
		public List<BiomeMusicData> Biomes { get; set; } = new();
	}
}

/// <summary>
/// Plays the music of the biome the camera stands in (<see cref="BiomeMusicCatalog"/>,
/// <see cref="AerialPerspective.CameraBiome"/>): the track fades in on entering its biome and out on leaving it. On the
/// Music mixer and scaled by the player's music volume, like <see cref="BackgroundMusic"/>. Client-local.
/// </summary>
public sealed class BiomeMusicSystem : GameObjectSystem
{
	MusicPlayer _music;
	string _track;
	float _trackVolume;
	float _gain;
	float _appliedVolume = -1f;

	/// <summary>The track playing now (null = silent) and its fade 0-1, for the console and tests.</summary>
	public static string Describe( Scene scene )
	{
		var system = scene?.GetSystem<BiomeMusicSystem>();
		if ( system is null )
			return "no BiomeMusicSystem";
		return $"biome {AerialPerspective.CameraBiome?.ToString() ?? "none"}, track {system._track ?? "none"}, fade {system._gain:0.00}, volume {Math.Max( 0f, system._appliedVolume ):0.000}";
	}

	public BiomeMusicSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 0, Tick, "BiomeMusic" );
	}

	void Tick()
	{
		if ( Scene is null || !Scene.IsValid() || Scene.IsEditor || Application.IsHeadless )
		{
			Stop();
			return;
		}

		var row = AerialPerspective.CameraBiome is { } biome ? BiomeMusicCatalog.RowFor( biome ) : null;
		var wanted = row?.Track;

		// Another track (or none) is wanted: the one playing fades out first, then the new one starts from silence.
		var keep = _music is not null && string.Equals( wanted, _track, StringComparison.OrdinalIgnoreCase );
		var fade = BiomeMusicCatalog.FadeSeconds;
		var step = fade <= 0f ? 1f : Time.Delta / fade;

		if ( _music is not null && !keep )
		{
			_gain = Math.Max( 0f, _gain - step );
			if ( _gain <= 0f )
				Stop();
		}

		if ( _music is null )
		{
			if ( wanted is null || !Start( row ) )
				return;
		}
		else if ( keep )
		{
			_trackVolume = Math.Clamp( row.Volume, 0f, 1f );
			_gain = Math.Min( 1f, _gain + step );
		}

		var volume = _trackVolume * _gain * AudioVolumeSettings.MusicVolume;
		if ( Math.Abs( volume - _appliedVolume ) < 0.0001f )
			return;
		_music.Volume = volume;
		_appliedVolume = volume;
	}

	bool Start( BiomeMusicData row )
	{
		_music = BackgroundMusic.StartTrack( row.Track, loop: true, "[BiomeMusic]" );
		if ( _music is null )
			return false;
		_track = row.Track;
		_trackVolume = Math.Clamp( row.Volume, 0f, 1f );
		_gain = 0f;
		_music.Volume = 0f;
		_appliedVolume = 0f;
		return true;
	}

	void Stop()
	{
		if ( _music is null )
			return;
		_music.Stop();
		_music.Dispose();
		_music = null;
		_track = null;
		_gain = 0f;
		_appliedVolume = -1f;
	}

	public override void Dispose()
	{
		Stop();
		base.Dispose();
	}
}
