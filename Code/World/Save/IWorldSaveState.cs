using System;
using System.Collections.Generic;
using System.Globalization;

namespace Survival;

/// <summary>
/// A component of a saved build piece or vehicle that has state of its own for the world save to keep (a door's swing, a
/// campfire's fuel, a drying rack's slots). <see cref="WorldBaseSave"/> finds it by walking the piece's components (no
/// interface lookup) and keeps the pairs in the piece's record. Keys start with the component's own prefix ("door.").
/// </summary>
public interface IWorldSaveState
{
	/// <summary>Host: write this component's state.</summary>
	void HostWriteSave( Dictionary<string, string> state );

	/// <summary>Host: the piece was just put back from the save (before its OnStart). Missing keys keep the default.</summary>
	void HostReadSave( IReadOnlyDictionary<string, string> state );
}

/// <summary>Invariant-culture string values for <see cref="IWorldSaveState"/>.</summary>
public static class SaveState
{
	public static string Of( bool value ) => value ? "1" : "0";
	public static string Of( int value ) => value.ToString( CultureInfo.InvariantCulture );
	public static string Of( float value ) => value.ToString( "R", CultureInfo.InvariantCulture );
	public static string Of( double value ) => value.ToString( "R", CultureInfo.InvariantCulture );

	public static bool GetBool( IReadOnlyDictionary<string, string> state, string key, bool fallback )
		=> state is not null && state.TryGetValue( key, out var s ) ? s == "1" : fallback;

	public static int GetInt( IReadOnlyDictionary<string, string> state, string key, int fallback )
		=> state is not null && state.TryGetValue( key, out var s ) && int.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v ) ? v : fallback;

	public static float GetFloat( IReadOnlyDictionary<string, string> state, string key, float fallback )
		=> state is not null && state.TryGetValue( key, out var s ) && float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : fallback;

	public static double GetDouble( IReadOnlyDictionary<string, string> state, string key, double fallback )
		=> state is not null && state.TryGetValue( key, out var s ) && double.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : fallback;

	public static string GetString( IReadOnlyDictionary<string, string> state, string key, string fallback )
		=> state is not null && state.TryGetValue( key, out var s ) ? s : fallback;
}
