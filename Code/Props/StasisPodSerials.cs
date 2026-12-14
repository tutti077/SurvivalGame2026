using System;

namespace Survival;

/// <summary>
/// Pod serial numbers, one world-wide counter the host owns. Mark 2026-11-09: "some huge number and all players
/// that spawn after that point get the next number in line ... somewhere in the 100k ranges, 885922 etc so then
/// eventually we can make the players find pod #1 and it'll mean something." The first pod a world hands out is
/// <see cref="FirstSerial"/>; the next free one is kept in the world save (<see cref="WorldLootSave"/>, loot.json in
/// world.sav: set at the world load, written with every save) so serials keep counting across sessions. A scene without a
/// world save counts from <see cref="FirstSerial"/> each session. Before 2026-12-14 the counter was its own file,
/// <see cref="FileName"/>, written on every pod; a world without the loot part reads it once.
/// </summary>
public static class StasisPodSerials
{
	public const long FirstSerial = 885922;

	/// <summary>The counter's old file beside world.json (read once by <see cref="WorldLootSave"/>, deleted by the scratch wipe).</summary>
	public const string FileName = "pod_serials.json";

	static long _next = FirstSerial;

	/// <summary>Host: take the next serial for this world, and advance the counter.</summary>
	public static long HostNext()
	{
		var serial = Math.Max( FirstSerial, _next );
		_next = serial + 1;
		return serial;
	}

	/// <summary>The next serial a pod would get, without taking it.</summary>
	public static long Peek() => Math.Max( FirstSerial, _next );

	/// <summary>World save: the counter as saved (world load), or back to the start (the world closed).</summary>
	internal static void HostSetNext( long next ) => _next = Math.Max( FirstSerial, next );
}
