using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Marks a tree grown from a sown seed (<see cref="FarmPlant"/> with a <c>growsIntoPrefabs</c> seed row; Mark 2026-12-23:
/// "Can you check that the cultivator lists the trees as a plantable object"). The tree itself is the ordinary Clover Hills
/// prefab, so it chops, fells and drops like a wild one; this component only remembers which prefab it is, because wild trees
/// come back from the world seed and a planted one has to be written to the save (<see cref="WorldLooseSave"/>). Host-spawned
/// and networked like the crops; only the host reads <see cref="All"/>.
/// </summary>
[Title( "Planted Tree" )]
public sealed class PlantedTree : Component
{
	static readonly List<PlantedTree> Active = new();

	public static IReadOnlyList<PlantedTree> All => Active;

	/// <summary>Prefab the tree was cloned from (the seed row's pick), written to the save.</summary>
	[Property]
	public string PrefabPath { get; set; } = string.Empty;

	/// <summary>Still a whole standing tree: not felled to a stump, its crown not dropped, not chopped away.</summary>
	public bool IsStanding => Components.Get<ChopableTree>() is not { } tree || tree.IsStanding;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !Active.Contains( this ) )
			Active.Add( this );
	}

	protected override void OnDisabled()
	{
		Active.Remove( this );
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		Active.Remove( this );
		base.OnDestroy();
	}

	/// <summary>Host / offline: clone <paramref name="prefabPath"/> at <paramref name="at"/>, mark it and network-spawn it. Null when the prefab is missing.</summary>
	public static GameObject HostSpawn( string prefabPath, Vector3 at, Rotation rotation )
	{
		if ( string.IsNullOrWhiteSpace( prefabPath ) )
			return null;

		var prefab = GameObject.GetPrefab( prefabPath );
		if ( prefab is null || !prefab.IsValid() )
			return null;

		var go = prefab.Clone( new Transform( at, rotation ) );
		go.Name = $"planted_{System.IO.Path.GetFileNameWithoutExtension( prefabPath )}";
		var marker = go.Components.Create<PlantedTree>();
		marker.PrefabPath = prefabPath;
		HostNetworkSpawn.TrySpawn( go );
		return go;
	}
}
