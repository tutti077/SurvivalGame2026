using System;
using System.Globalization;
using Sandbox;

namespace Survival;

/// <summary>
/// Biome map zoom. <see cref="Level"/> is the Map page's; <see cref="HudLevel"/> is the corner minimap's, changed only
/// by its own +/- buttons (usable while the inventory is open) and kept until changed there, across sessions too
/// (Mark 2026-12-20: "when we open the inventory we can see the minimap still and we can just click +/- from there. It
/// should retain that zoom until it's changed from that menu"). Saved in <c>FileSystem.Data/2Tgames/minimap_zoom.txt</c>.
/// </summary>
public static class TerrainMinimapZoom
{
	/// <summary>Full world in view.</summary>
	public const float Min = 1f;

	/// <summary>Closest view — about 100 m across a 4 km world in the Map page window.</summary>
	public const float Max = 40f;

	/// <summary>Each +/- multiplies / divides scale by this (constant 10% feel).</summary>
	public const float ScaleStep = 1.10f;

	/// <summary>Where the HUD minimap starts: the old closest view (~330 m across); the Map page can wheel in further.</summary>
	public const float Default = 12f;

	/// <summary>Spawn zoomed in on the stream position.</summary>
	public static float Level { get; private set; } = Default;

	public static bool TryZoomIn()
	{
		if ( Level >= Max - 1e-4f )
			return false;

		var next = Level * ScaleStep;
		if ( next > Max )
			next = Max;

		return SetLevel( next );
	}

	public static bool TryZoomOut()
	{
		if ( Level <= Min + 1e-4f )
			return false;

		var next = Level / ScaleStep;
		if ( next < Min )
			next = Min;

		return SetLevel( next );
	}

	public static bool SetLevel( float level )
	{
		var clamped = Math.Clamp( level, Min, Max );
		if ( Math.Abs( clamped - Level ) < 1e-4f )
			return false;

		Level = clamped;
		return true;
	}

	// ---- the corner minimap's own zoom ----

	const string HudFolder = "2Tgames";
	const string HudFile = "2Tgames/minimap_zoom.txt";
	static float _hudLevel = Default;
	static bool _hudLoaded;

	/// <summary>The corner minimap's zoom: starts at <see cref="Default"/>, then whatever its +/- last set.</summary>
	public static float HudLevel
	{
		get
		{
			EnsureHudLoaded();
			return _hudLevel;
		}
	}

	public static bool TryZoomInHud()
	{
		var level = HudLevel;
		return level < Max - 1e-4f && SetHudLevel( MathF.Min( Max, level * ScaleStep ) );
	}

	public static bool TryZoomOutHud()
	{
		var level = HudLevel;
		return level > Min + 1e-4f && SetHudLevel( MathF.Max( Min, level / ScaleStep ) );
	}

	public static bool SetHudLevel( float level )
	{
		EnsureHudLoaded();
		var clamped = Math.Clamp( level, Min, Max );
		if ( Math.Abs( clamped - _hudLevel ) < 1e-4f )
			return false;

		_hudLevel = clamped;
		SaveHud();
		return true;
	}

	static void EnsureHudLoaded()
	{
		if ( _hudLoaded )
			return;

		_hudLoaded = true;
		try
		{
			if ( FileSystem.Data is null || !FileSystem.Data.FileExists( HudFile ) )
				return;

			if ( float.TryParse( FileSystem.Data.ReadAllText( HudFile ).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var saved )
			     && float.IsFinite( saved ) )
				_hudLevel = Math.Clamp( saved, Min, Max );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Minimap] Could not read '{HudFile}': {ex.Message} - using the default zoom." );
		}
	}

	static void SaveHud()
	{
		try
		{
			if ( FileSystem.Data is null )
				return;

			if ( !FileSystem.Data.DirectoryExists( HudFolder ) )
				FileSystem.Data.CreateDirectory( HudFolder );

			FileSystem.Data.WriteAllText( HudFile, _hudLevel.ToString( "0.####", CultureInfo.InvariantCulture ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Minimap] Could not save '{HudFile}': {ex.Message}" );
		}
	}
}
