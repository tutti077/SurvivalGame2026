using System;
using Sandbox;
using Sandbox.Rendering;

namespace Survival;

/// <summary>
/// Map discovery (fog of war), a dev toggle for now (Mark 2026-12-17: "Dev command, maybe 100m circular discovery around
/// the player?"). Off by default, so the whole map shows as before. <c>map_discovery on</c> covers the map and the
/// minimap with dark fog except where you have been: everything within <see cref="RevealRadiusMeters"/> of you clears as
/// you move. Local to this machine and this play session (not saved yet); a new world starts covered again.
/// <para>The fog is one <see cref="TextureSize"/>² texture over the whole map square (about 39 m a texel on the 40 km
/// world), drawn by <see cref="TerrainWorldMapFace"/> above the map image and below the pins. It is re-uploaded at most
/// every <see cref="UploadIntervalSeconds"/>, and only when something new cleared.</para>
/// </summary>
public static class MapDiscovery
{
	public const float RevealRadiusMeters = 100f;
	const int TextureSize = 1024;
	const float UploadIntervalSeconds = 1f;
	/// <summary>The player must move this far before the next reveal is stamped.</summary>
	const float RestampMeters = 5f;
	/// <summary>Fog colour where nothing is known yet (alpha = how dark).</summary>
	static readonly Color32 FogColor = new( 14, 16, 20, 235 );

	static bool _enabled;
	static byte[] _clear;      // 0 = fog, 255 = known, per texel
	static byte[] _pixels;     // RGBA8888 upload buffer
	static Texture _texture;
	static bool _dirty;
	static RealTimeSince _sinceUpload;
	static int _worldSeed = int.MinValue;
	static float _worldDiameter;
	static Vector2 _lastStampMeters;
	static bool _hasStamp;

	/// <summary>The fog is on (console <c>map_discovery</c>, or Dev tools' playtest mode).</summary>
	public static bool Enabled => _enabled || DevToolsSettings.PlaytestMode;

	/// <summary>
	/// Clear the circle around the viewer (map metres, as <see cref="TerrainWorldManager.StreamXMeters"/>) and return the fog
	/// texture to draw, or null when discovery is off or nothing can be drawn yet. Called by every map face each frame.
	/// </summary>
	public static Texture Tick( TerrainWorldManager manager, TerrainPreviewSettings settings, float viewerXMeters, float viewerYMeters, bool hasViewer )
	{
		if ( !Enabled || manager is null || !manager.IsValid() || settings is null || settings.WorldDiameterMeters <= 0f )
			return null;

		if ( _clear is null || _worldSeed != manager.WorldSeed || MathF.Abs( _worldDiameter - settings.WorldDiameterMeters ) > 0.5f )
			ResetFor( manager.WorldSeed, settings.WorldDiameterMeters );

		if ( hasViewer )
		{
			var here = new Vector2( viewerXMeters, viewerYMeters );
			if ( !_hasStamp || (here - _lastStampMeters).Length >= RestampMeters )
			{
				_hasStamp = true;
				_lastStampMeters = here;
				Stamp( settings, viewerXMeters, viewerYMeters );
			}
		}

		if ( _texture is null || (_dirty && _sinceUpload >= UploadIntervalSeconds) )
			Upload();

		return _texture;
	}

	static void ResetFor( int worldSeed, float worldDiameter )
	{
		_worldSeed = worldSeed;
		_worldDiameter = worldDiameter;
		_clear = new byte[TextureSize * TextureSize];
		_pixels ??= new byte[TextureSize * TextureSize * 4];
		_hasStamp = false;
		_dirty = true;
	}

	/// <summary>Clear every texel within the reveal radius, with a one-texel soft edge.</summary>
	static void Stamp( TerrainPreviewSettings settings, float xMeters, float yMeters )
	{
		var uv = TerrainBiomeMapCoordinates.WorldMetersToPreviewNormalized( xMeters, yMeters, settings );
		var texelsPerMeter = TextureSize / settings.WorldDiameterMeters;
		var radius = RevealRadiusMeters * texelsPerMeter;
		var cx = uv.x * TextureSize;
		var cy = uv.y * TextureSize;
		var reach = (int)MathF.Ceiling( radius + 1f );
		var x0 = Math.Max( 0, (int)cx - reach );
		var x1 = Math.Min( TextureSize - 1, (int)cx + reach );
		var y0 = Math.Max( 0, (int)cy - reach );
		var y1 = Math.Min( TextureSize - 1, (int)cy + reach );

		for ( var y = y0; y <= y1; y++ )
		{
			for ( var x = x0; x <= x1; x++ )
			{
				var dx = x + 0.5f - cx;
				var dy = y + 0.5f - cy;
				var d = MathF.Sqrt( dx * dx + dy * dy );
				var clear01 = Math.Clamp( radius + 0.5f - d, 0f, 1f );
				if ( clear01 <= 0f )
					continue;

				var value = (byte)MathF.Round( clear01 * 255f );
				var i = y * TextureSize + x;
				if ( value > _clear[i] )
				{
					_clear[i] = value;
					_dirty = true;
				}
			}
		}
	}

	static void Upload()
	{
		for ( var i = 0; i < _clear.Length; i++ )
		{
			var o = i * 4;
			_pixels[o] = FogColor.r;
			_pixels[o + 1] = FogColor.g;
			_pixels[o + 2] = FogColor.b;
			_pixels[o + 3] = (byte)(FogColor.a * (255 - _clear[i]) / 255);
		}

		var old = _texture;
		_texture = Texture.Create( TextureSize, TextureSize, ImageFormat.RGBA8888 )
			.WithData( new ReadOnlySpan<byte>( _pixels, 0, _pixels.Length ) )
			.WithName( "map_discovery_fog" )
			.Finish();
		old?.Dispose();
		_dirty = false;
		_sinceUpload = 0f;
	}

	static void SetEnabled( bool on )
	{
		_enabled = on;
		if ( !on )
		{
			_texture?.Dispose();
			_texture = null;
		}
	}

	/// <summary>Usage: <c>map_discovery</c> (toggle), <c>map_discovery on|off</c>, <c>map_discovery reset</c> (cover the map again).</summary>
	[ConCmd( "map_discovery" )]
	public static void ConCmdDiscovery( string mode = "" )
	{
		switch ( (mode ?? string.Empty).Trim().ToLowerInvariant() )
		{
			case "on":
			case "1":
				SetEnabled( true );
				break;
			case "off":
			case "0":
				SetEnabled( false );
				break;
			case "reset":
				_clear = null;
				SetEnabled( true );
				break;
			default:
				SetEnabled( !_enabled );
				break;
		}

		Log.Info( _enabled
			? $"[Map] Discovery on: the map stays covered except within {RevealRadiusMeters:0} m of where you have been."
			: "[Map] Discovery off: the whole map shows." );
	}
}
