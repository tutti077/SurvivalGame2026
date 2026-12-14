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

	/// <summary>
	/// The pawn's skin (material group + head choice) once dressed: the character's chosen head (<see cref="PlayerCharacter.Skin"/>),
	/// else the prefab's. The augment station preview wears the same.
	/// </summary>
	public (string MaterialGroup, int Head)? BodySkin => Character?.Skin ?? _authoredSkin;

	/// <summary>The stasis suit colour (<see cref="PlayerCharacter.SuitTint"/>); white without a character (scavs).</summary>
	public Color SuitTint => Character?.SuitTint ?? Color.White;

	PlayerCharacter _character;
	bool _characterLooked;

	/// <summary>The pawn's <see cref="PlayerCharacter"/> (players only; a scav has none and keeps its prefab look).</summary>
	PlayerCharacter Character
	{
		get
		{
			if ( !_characterLooked || (_character is not null && !_character.IsValid()) )
			{
				_characterLooked = true;
				_character = Components.Get<PlayerCharacter>();
			}
			return _character;
		}
	}

	/// <summary>
	/// The stasis suit: the grey skin-tight suit every player wears - players only, scavs wear the hide loin cloth (<c>models/player/stasis_suit</c>,
	/// <c>Blender/scripts/create_stasis_suit.py</c>). Authored on the prefab as a bone-merged child of the Body renderer
	/// whose Chest / Legs / Feet body groups are off - the suit is those same meshes in fabric, so skin shows only at
	/// the head and hands.
	/// </summary>
	[Property, Group( "Animation" ), Title( "Stasis suit renderer" )]
	public SkinnedModelRenderer StasisSuit { get; set; }

	/// <summary>Model of the stasis suit, for bodies built in code (the augment station preview, the first-person arms).</summary>
	public const string StasisSuitModelPath = "models/player/stasis_suit/stasis_suit.vmdl";

	/// <summary>The suit's fabric in the body's UV layout: laid on bare skin a worn piece carries itself.</summary>
	const string StasisSuitFabricMaterialPath = "models/player/stasis_suit/stasis_suit.vmat";

	/// <summary>Body groups the suit stands in for: the body's are always off, the suit's follow what the worn pieces hide.</summary>
	static readonly string[] StasisSuitParts = { "Chest", "Legs", "Feet" };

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
		// The character's look re-dresses too: the dresser resets the head and skin, so the look is laid on after each dress.
		var lookKey = Character?.LookKey ?? string.Empty;
		var appliedKey = key + "#" + lookKey;
		if ( string.Equals( appliedKey, _appliedClothingKey, StringComparison.Ordinal ) )
			return;

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		_appliedClothingKey = appliedKey;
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
		BeginStasisSuitDress( body, StasisSuit );
		container.Apply( body );
		RestoreAuthoredSkin( body );
		EndStasisSuitDress( body, StasisSuit );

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

	/// <summary>
	/// The dresser resets a human body to the model's default material group and head (the dark skin): put the pawn's skin
	/// back (the character's chosen head, else the authored one) and colour the suit.
	/// </summary>
	void RestoreAuthoredSkin( SkinnedModelRenderer body )
	{
		if ( BodySkin is { } skin )
			ApplyBodySkin( body, skin.MaterialGroup, skin.Head, StasisSuit );
		if ( StasisSuit is { IsValid: true } suit )
			SetSuitTint( suit, SuitTint );
	}

	/// <summary>
	/// Colour a stasis suit renderer: <c>pixel_lit</c> ignores a renderer's Tint, so the colour goes in as the per-renderer
	/// <c>PixelTint</c> attribute (a multiply on the albedo; the band and boots take it too).
	/// </summary>
	public static void SetSuitTint( SkinnedModelRenderer suit, Color tint )
	{
		if ( suit is null || !suit.IsValid() )
			return;
		// The palette is picked in gamma (what the swatch shows); the shader multiplies linear albedo.
		suit.Attributes.Set( "PixelTint", new Vector3( MathF.Pow( tint.r, 2.2f ), MathF.Pow( tint.g, 2.2f ), MathF.Pow( tint.b, 2.2f ) ) );
	}

	/// <summary>
	/// Skin a dressed human body: its material group, its head (only where no worn piece changed it - a piece that hides
	/// the head keeps it hidden), and the same body material on the worn pieces' bare skin (the underwear's legs carry
	/// the model's default dark body material; the engine swaps it through the <c>skin</c> material attribute, as its own
	/// skin clothing does). Run after <see cref="ClothingContainer.Apply"/>.
	/// <para>With a <paramref name="suit"/> (the stasis suit renderer, a bone-merged child of the body), bare skin a worn
	/// piece carries itself (a short sleeve's arm) wears the suit's fabric - those meshes share the body's UV layout.</para>
	/// </summary>
	public static void ApplyBodySkin( SkinnedModelRenderer body, string materialGroup, int head, SkinnedModelRenderer suit = null )
	{
		if ( body?.Model is not { } model )
			return;
		body.MaterialGroup = materialGroup;
		if ( body.GetBodyGroup( "Head" ) == 0 )
			body.SetBodyGroup( "Head", head );

		var suited = suit is not null && suit.IsValid() && suit.Model is { IsError: false };
		var skinMaterial = suited ? Material.Load( StasisSuitFabricMaterialPath ) : ResolveGroupBodyMaterial( model, materialGroup );
		foreach ( var child in body.GameObject.Children )
		{
			if ( child is null || !child.IsValid() || !child.Tags.Has( "clothing" ) )
				continue;
			foreach ( var r in child.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
				r.SetMaterialOverride( skinMaterial, "skin" );
		}
	}

	/// <summary>
	/// Before <see cref="ClothingContainer.Apply"/> on a suited body: the body's Chest / Legs / Feet go back on, so what
	/// the dresser leaves is exactly what the worn pieces hide (it only ever switches parts off).
	/// </summary>
	public static void BeginStasisSuitDress( SkinnedModelRenderer body, SkinnedModelRenderer suit )
	{
		if ( suit is null || !suit.IsValid() || body is null || !body.IsValid() )
			return;
		foreach ( var part in StasisSuitParts )
			body.SetBodyGroup( part, 0 );
	}

	/// <summary>
	/// After the dress: the suit takes over the body's Chest / Legs / Feet - shown where the dresser left the body
	/// shown, hidden where a worn piece hid it - and the body's own go off (the suit is those meshes in fabric). The
	/// dresser's stand-in for bare legs (the underwear piece, which hides the body's legs to bring its own) is switched
	/// off: the legs are the suit's.
	/// </summary>
	public static void EndStasisSuitDress( SkinnedModelRenderer body, SkinnedModelRenderer suit )
	{
		if ( suit is null || !suit.IsValid() || body is null || !body.IsValid() )
			return;
		var underwear = false;
		foreach ( var child in body.GameObject.Children )
		{
			if ( child is null || !child.IsValid() || !child.Tags.Has( "clothing" ) )
				continue;
			foreach ( var r in child.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( r.Model?.ResourcePath?.Contains( "underwear", StringComparison.OrdinalIgnoreCase ) != true )
					continue;
				r.Enabled = false;
				underwear = true;
			}
		}

		foreach ( var part in StasisSuitParts )
		{
			var hidden = body.GetBodyGroup( part ) != 0 && !(underwear && part == "Legs");
			suit.SetBodyGroup( part, hidden ? 1 : 0 );
			body.SetBodyGroup( part, 1 );
		}
	}

	/// <summary>A stasis suit for a body built in code (never the pawn: its suit is authored on the prefab).</summary>
	public static SkinnedModelRenderer CreateStasisSuitFor( SkinnedModelRenderer body )
	{
		if ( Model.Load( StasisSuitModelPath ) is not { IsError: false } model )
			return null;
		var go = new GameObject( true, "StasisSuit" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.NetworkMode = NetworkMode.Never;
		go.SetParent( body.GameObject, false );
		var suit = go.Components.Create<SkinnedModelRenderer>();
		suit.Model = model;
		suit.UseAnimGraph = false;
		suit.BoneMergeTarget = body;
		return suit;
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
