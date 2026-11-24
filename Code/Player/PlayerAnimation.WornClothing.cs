using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// Dresses the citizen body in the clothing of the worn paperdoll pieces
/// (<see cref="PlayerEquipment.NetworkedWornClothing"/>). Presentation only: every peer applies the
/// same host string, so the owner, the host and proxies all show the same outfit. Ticks from OnUpdate
/// and OnPreRender (a proxy's OnUpdate may not run) and re-dresses only when the string changes.
/// </summary>
public sealed partial class PlayerAnimation
{
	/// <summary>
	/// Host-synced: an event outfit that replaces the worn clothing while it is set (the hub's arena cameraman wears
	/// <c>referee</c>). Empty = the paperdoll's clothing as usual.
	/// </summary>
	[Sync( SyncFlags.FromHost )]
	public string EventOutfit { get; private set; } = string.Empty;

	public void HostSetEventOutfit( string outfitId )
	{
		if ( GameObject.Network is { Active: true } && !Networking.IsHost )
			return;
		EventOutfit = outfitId ?? string.Empty;
	}

	/// <summary>Event outfits: clothing resources, and a material laid over any piece whose model path contains the key.</summary>
	static readonly Dictionary<string, (string[] Clothing, string ModelMatch, string Material)> EventOutfits =
		new( StringComparer.OrdinalIgnoreCase )
		{
			["referee"] = ( new[]
			{
				"models/citizen_clothes/shirt/Polo_Shirt/polo_shirt_white.clothing",
				"models/citizen_clothes/trousers/TrackieBottoms/trackie_bottoms_black.clothing",
			}, "polo_shirt", "materials/hub/hub_referee_stripes.vmat" ),
		};

	PlayerEquipment _clothingEquipment;
	string _appliedClothingKey;

	/// <summary>
	/// The skin authored on the prefab's Body renderer (material group + head choice: the player is light-skinned, the
	/// shared human model defaults to the dark head and body the scavs wear), read before the first dress.
	/// </summary>
	(string MaterialGroup, int Head)? _authoredSkin;

	/// <summary>The pawn's skin (material group + head choice) once dressed; the augment station preview wears the same.</summary>
	public (string MaterialGroup, int Head)? AuthoredSkin => _authoredSkin;

	readonly List<GameObject> _wornClothingObjects = new();
	readonly HashSet<string> _warnedClothingPaths = new( StringComparer.OrdinalIgnoreCase );

	void TickWornClothing()
	{
		if ( _clothingEquipment is null || !_clothingEquipment.IsValid() )
			_clothingEquipment = Components.Get<PlayerEquipment>();

		if ( _clothingEquipment is null )
			return;

		var outfit = EventOutfit ?? string.Empty;
		var key = outfit.Length > 0 && EventOutfits.ContainsKey( outfit )
			? "outfit:" + outfit
			: _clothingEquipment.NetworkedWornClothing ?? string.Empty;
		if ( string.Equals( key, _appliedClothingKey, StringComparison.Ordinal ) )
			return;

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		_appliedClothingKey = key;
		DressBody( body, key );
	}

	void DressBody( SkinnedModelRenderer body, string key )
	{
		for ( var i = 0; i < _wornClothingObjects.Count; i++ )
		{
			var go = _wornClothingObjects[i];
			if ( go is not null && go.IsValid() )
				go.Destroy();
		}

		_wornClothingObjects.Clear();

		var container = new ClothingContainer();
		(string[] Clothing, string ModelMatch, string Material) outfit = default;
		var isOutfit = key.StartsWith( "outfit:", StringComparison.Ordinal )
		               && EventOutfits.TryGetValue( key.Substring( 7 ), out outfit );
		var paths = isOutfit
			? outfit.Clothing
			: key.Split( '|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
		if ( paths.Length > 0 )
		{
			foreach ( var path in paths )
			{
				if ( ResourceLibrary.TryGet<Clothing>( path, out var clothing ) && clothing is not null )
				{
					container.Add( clothing );
					continue;
				}

				if ( _warnedClothingPaths.Add( path ) )
					Log.Warning( $"[PlayerAnimation] {GameObject.Name}: clothing resource not found: {path}" );
			}
		}

		var bodyObject = body.GameObject;
		var before = new HashSet<GameObject>( bodyObject.Children );

		// Empty container = strip the outfit and restore the body groups it hid.
		_authoredSkin ??= (body.MaterialGroup, body.GetBodyGroup( "Head" ));
		container.Apply( body );
		RestoreAuthoredSkin( body );

		// Local presentation only — a plain child of a networked pawn replicates and doubles up on joiners.
		foreach ( var child in bodyObject.Children )
		{
			if ( child is null || !child.IsValid() || before.Contains( child ) )
				continue;

			child.NetworkMode = NetworkMode.Never;
			child.Flags |= GameObjectFlags.NotSaved;
			_wornClothingObjects.Add( child );

			if ( isOutfit && !string.IsNullOrEmpty( outfit.Material ) )
			{
				foreach ( var r in child.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
				{
					if ( r.Model?.ResourcePath?.Contains( outfit.ModelMatch, StringComparison.OrdinalIgnoreCase ) == true )
						r.MaterialOverride = Material.Load( outfit.Material );
				}
			}
		}
	}

	/// <summary>The dresser resets a human body to the model's default material group and head (the dark skin): put the authored skin back.</summary>
	void RestoreAuthoredSkin( SkinnedModelRenderer body )
	{
		if ( _authoredSkin is { } skin )
			ApplyBodySkin( body, skin.MaterialGroup, skin.Head );
	}

	/// <summary>
	/// Skin a dressed human body: its material group, its head (only where no worn piece changed it - a piece that hides
	/// the head keeps it hidden), and the same body material on the worn pieces' bare skin (the underwear's legs carry
	/// the model's default dark body material; the engine swaps it through the <c>skin</c> material attribute, as its own
	/// skin clothing does). Run after <see cref="ClothingContainer.Apply"/>.
	/// </summary>
	internal static void ApplyBodySkin( SkinnedModelRenderer body, string materialGroup, int head )
	{
		if ( body?.Model is not { } model )
			return;
		body.MaterialGroup = materialGroup;
		if ( body.GetBodyGroup( "Head" ) == 0 )
			body.SetBodyGroup( "Head", head );

		var skinMaterial = ResolveGroupBodyMaterial( model, materialGroup );
		foreach ( var child in body.GameObject.Children )
		{
			if ( child is null || !child.IsValid() || !child.Tags.Has( "clothing" ) )
				continue;
			foreach ( var r in child.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
				r.SetMaterialOverride( skinMaterial, "skin" );
		}
	}

	/// <summary>The body material a material group swaps in (the slot whose default material lives under <c>bodies/</c>); null = the default skin.</summary>
	static Material ResolveGroupBodyMaterial( Model model, string materialGroup )
	{
		var defaults = model.GetMaterials( 0 ).ToList();
		var group = model.GetMaterials( materialGroup ).ToList();
		for ( var i = 0; i < Math.Min( defaults.Count, group.Count ); i++ )
		{
			if ( defaults[i] != group[i] && defaults[i]?.ResourcePath?.Contains( "/bodies/", StringComparison.OrdinalIgnoreCase ) == true )
				return group[i];
		}
		return null;
	}
}
