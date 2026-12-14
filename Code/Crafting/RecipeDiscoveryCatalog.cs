using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// Discovery groups from <c>data/recipe_discovery.json</c> (Mark 2026-11-30): which recipes are known from the start
/// (<see cref="Defaults"/>) and which group of recipes an item reveals once a player has had it (<see cref="Groups"/>,
/// any item of a group's <c>foundAny</c>). A recipe id is a crafting recipe, a build piece or an augment id; one recipe
/// may sit in several groups. The player's side (items had, awards) is <see cref="RecipeKnowledge"/>.
/// Joining clients take the host's JSON with the other catalogs (<c>PlayerCrafting.RpcOwnerReceiveCatalogs</c>).
/// </summary>
public static class RecipeDiscoveryCatalog
{
	const string FilePath = "data/recipe_discovery.json";
	const float JsonChangeCheckSeconds = 2f;

	public sealed class Group
	{
		public string Id { get; set; } = string.Empty;
		public string DisplayName { get; set; } = string.Empty;
		/// <summary>Having had any one of these items reveals the group. Empty = award-only.</summary>
		public List<string> FoundAny { get; set; } = new();
		public List<string> Recipes { get; set; } = new();
	}

	sealed class DiscoveryFile
	{
		public List<string> Defaults { get; set; } = new();
		public List<Group> Groups { get; set; } = new();
	}

	static readonly List<Group> _groups = new();
	// A game type, not a bare BCL set: a hotload empties those (RecipeIdSet has the measurement).
	static readonly RecipeIdSet _defaults = new();
	/// <summary>Recipe id → the groups that hold it (built once per load).</summary>
	static readonly Dictionary<string, List<Group>> _groupsByRecipe = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, Group> _groupById = new( StringComparer.OrdinalIgnoreCase );
	static bool _loaded;
	static string _sourceJson = string.Empty;
	static int _loadedHash;
	static float _lastChangeCheck = -100f;

	/// <summary>Bumps whenever the groups are replaced.</summary>
	public static int ContentVersion { get; private set; }

	public static IReadOnlyList<Group> Groups { get { EnsureLoaded(); return _groups; } }

	public static bool IsDefault( string recipeId )
	{
		EnsureLoaded();
		return !string.IsNullOrWhiteSpace( recipeId ) && _defaults.Contains( recipeId );
	}

	public static IReadOnlyCollection<string> Defaults { get { EnsureLoaded(); return _defaults.Ids; } }

	/// <summary>The groups that hold <paramref name="recipeId"/> (empty when none).</summary>
	public static IReadOnlyList<Group> GroupsHolding( string recipeId )
	{
		EnsureLoaded();
		return !string.IsNullOrWhiteSpace( recipeId ) && _groupsByRecipe.TryGetValue( recipeId, out var list )
			? list
			: Array.Empty<Group>();
	}

	public static bool TryGetGroup( string groupId, out Group group )
	{
		EnsureLoaded();
		group = null;
		return !string.IsNullOrWhiteSpace( groupId ) && _groupById.TryGetValue( groupId, out group );
	}

	public static void EnsureLoaded()
	{
		if ( !_loaded )
		{
			LoadFromDisk();
			return;
		}

		// Hand edits to the JSON reach a running editor without a restart (same throttled check as the recipes).
		if ( Networking.IsActive && !Networking.IsHost )
			return;
		if ( RealTime.Now - _lastChangeCheck < JsonChangeCheckSeconds )
			return;

		_lastChangeCheck = RealTime.Now;
		var json = ReadFile();
		if ( !string.IsNullOrWhiteSpace( json ) && StringComparer.Ordinal.GetHashCode( json ) != _loadedHash )
		{
			Log.Info( "[RecipeDiscovery] recipe_discovery.json changed on disk — reloading." );
			Apply( json );
		}
	}

	public static string ExportSourceJson()
	{
		EnsureLoaded();
		return _sourceJson ?? string.Empty;
	}

	/// <summary>Joining clients: replace the groups with the host's JSON.</summary>
	public static bool ReplaceFromJson( string json )
	{
		if ( string.IsNullOrWhiteSpace( json ) )
			return false;

		_loaded = true;
		return Apply( json );
	}

	static void LoadFromDisk()
	{
		_loaded = true;
		var json = ReadFile();
		if ( string.IsNullOrWhiteSpace( json ) || !Apply( json ) )
			Log.Warning( "[RecipeDiscovery] recipe_discovery.json missing or invalid — only awarded recipes show." );
	}

	static string ReadFile()
	{
		foreach ( var path in new[] { FilePath, "assets/" + FilePath, "/" + FilePath } )
		{
			try
			{
				// Not gated on FileExists: it lies on joining clients while ReadAllText works.
				var json = FileSystem.Mounted.ReadAllText( path );
				if ( !string.IsNullOrWhiteSpace( json ) )
					return json;
			}
			catch
			{
				// next candidate
			}
		}

		return null;
	}

	static bool Apply( string json )
	{
		DiscoveryFile file;
		try
		{
			file = JsonSerializer.Deserialize<DiscoveryFile>( json, JsonOptions );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[RecipeDiscovery] JSON parse failed: {ex.Message}" );
			return false;
		}

		if ( file is null )
			return false;

		_groups.Clear();
		_defaults.Clear();
		_groupsByRecipe.Clear();
		_groupById.Clear();

		foreach ( var id in file.Defaults ?? new() )
		{
			if ( !string.IsNullOrWhiteSpace( id ) )
				_defaults.Add( id );
		}

		foreach ( var group in file.Groups ?? new() )
		{
			if ( group is null || string.IsNullOrWhiteSpace( group.Id ) )
				continue;

			group.FoundAny ??= new();
			group.Recipes ??= new();
			for ( var i = 0; i < group.FoundAny.Count; i++ )
				group.FoundAny[i] = ResourceCatalog.BaseId( group.FoundAny[i] );

			_groups.Add( group );
			_groupById[group.Id] = group;
			foreach ( var recipe in group.Recipes )
			{
				if ( string.IsNullOrWhiteSpace( recipe ) )
					continue;
				if ( !_groupsByRecipe.TryGetValue( recipe, out var list ) )
					_groupsByRecipe[recipe] = list = new List<Group>( 1 );
				list.Add( group );
			}
		}

		_sourceJson = json;
		_loadedHash = StringComparer.Ordinal.GetHashCode( json );
		ContentVersion++;
		return true;
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};
}
