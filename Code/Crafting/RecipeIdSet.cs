using System;
using System.Collections.Generic;

namespace Survival;

/// <summary>
/// A case-insensitive set of recipe / item ids that survives a hotload (verified the same day by a forced hotload). Measured 2026-11-30 in a live play session: a hotload
/// handed back a static <c>HashSet&lt;string&gt;</c> or <c>Dictionary&lt;string, bool&gt;</c> empty while a static string beside it
/// kept its value, yet collections inside a game-assembly type (a <c>List&lt;Group&gt;</c>, a Group's own <c>List&lt;string&gt;</c>)
/// came through intact. So the recipe stores keep their ids in this game type, never in a bare BCL collection field.
/// </summary>
public sealed class RecipeIdSet
{
	readonly Dictionary<string, bool> _ids = new( StringComparer.OrdinalIgnoreCase );

	public int Count => _ids.Count;
	public IReadOnlyCollection<string> Ids => _ids.Keys;

	public bool Contains( string id ) => !string.IsNullOrWhiteSpace( id ) && _ids.ContainsKey( id );

	/// <summary>True when the id was not in the set yet.</summary>
	public bool Add( string id ) => !string.IsNullOrWhiteSpace( id ) && _ids.TryAdd( id.Trim(), true );

	public void AddAll( IEnumerable<string> ids )
	{
		if ( ids is null )
			return;
		foreach ( var id in ids )
			Add( id );
	}

	public bool Remove( string id ) => !string.IsNullOrWhiteSpace( id ) && _ids.Remove( id.Trim() );

	public void Clear() => _ids.Clear();
}
