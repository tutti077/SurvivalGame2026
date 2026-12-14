using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The world save's scatter part (<c>WorldSaves/&lt;world&gt;/scatter.json</c>): the session memory of
/// <see cref="WorldScatterIdentity"/>, so felled trees, mined rocks and picked bushes come back as they were.
/// Trees and rocks never come back (Mark 2026-12-14: "Trees and rocks don't respawn, they're gone forever"); a picked bush
/// keeps its own regrow rule (<see cref="ResourceItemDefinition.RegrowAfterDays"/>), counted on the saved game clock, so a
/// reload does not grow it back early. Replaces the spire-only <c>mined_rocks.json</c> (MinedRockSave): a world that still
/// has that file and no scatter.json reads it once, and the first save deletes it.
/// </summary>
public static class WorldScatterSave
{
	public const string FileName = "scatter.json";

	/// <summary>The spire-only file the save used before 2026-12-14.</summary>
	public const string LegacyRockFileName = "mined_rocks.json";

	/// <summary>Written in place of a pick with no running clock (NaN, which JSON cannot hold).</summary>
	const double NoClockHour = -1.0;

	sealed class ScatterFile
	{
		/// <summary>Scatter key -> felled-tree stage or mined-rock section mask.</summary>
		public Dictionary<string, int> Broken { get; set; } = new();
		/// <summary>Scatter keys of rocks with every section gone (not drawn by the far ring).</summary>
		public List<string> Gone { get; set; } = new();
		/// <summary>Scatter key -> game hour (<see cref="EnvironmentDayNightCycle.TryGetGameHours"/>) the node was picked, -1 = no clock.</summary>
		public Dictionary<string, double> PickedAtHour { get; set; } = new();
	}

	sealed class LegacyRockFile
	{
		public Dictionary<string, int> Masks { get; set; } = new();
		public List<string> Gone { get; set; } = new();
	}

	/// <summary>Host / offline, at world load: read the world's scatter into the scatter memory (before any chunk plants).</summary>
	public static void Load( string worldName )
	{
		var file = WorldSave.ReadFile<ScatterFile>( worldName, FileName );
		if ( file is null && WorldSave.ReadFile<LegacyRockFile>( worldName, LegacyRockFileName ) is { } legacy )
			file = new ScatterFile { Broken = legacy.Masks ?? new(), Gone = legacy.Gone ?? new() };
		if ( file is null )
			return;

		foreach ( var (key, stage) in file.Broken ?? new() )
			WorldScatterIdentity.RememberBroken( key, stage );
		foreach ( var key in file.Gone ?? new() )
			WorldScatterIdentity.RememberGone( key );
		foreach ( var (key, hour) in file.PickedAtHour ?? new() )
			WorldScatterIdentity.RememberPicked( key, hour < 0.0 ? double.NaN : hour );

		Log.Info( $"[WorldSave] scatter: {file.Broken?.Count ?? 0} felled / mined, {file.Gone?.Count ?? 0} rocks gone, {file.PickedAtHour?.Count ?? 0} picked." );
	}

	public static bool Save( string worldName )
	{
		var file = new ScatterFile();
		WorldScatterIdentity.CopyRemembered( file.Broken, file.Gone, file.PickedAtHour );
		foreach ( var key in new List<string>( file.PickedAtHour.Keys ) )
		{
			if ( double.IsNaN( file.PickedAtHour[key] ) )
				file.PickedAtHour[key] = NoClockHour;
		}

		if ( !WorldSave.WriteFile( worldName, FileName, file ) )
			return false;

		WorldSave.DeleteFile( worldName, LegacyRockFileName );
		return true;
	}
}
