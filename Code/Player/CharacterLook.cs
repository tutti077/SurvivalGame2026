using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// A character's body, skin tone, hair style and hair colour (Mark 2026-12-16, Game doc: "name the player, select skin tone,
/// hair style, hair tone ... all normal skin and hair colors from nordic to deep african ... a female player model"). Saved in
/// <c>character.json</c> and host-synced by <see cref="PlayerCharacter"/>; drawn on the player model by
/// <see cref="PlayerAnimation"/> (the pawn) and <see cref="AugmentPlayerPreviewPanel.SetLook"/> (the menus).
/// </summary>
public readonly record struct CharacterAppearance( int Body, int SkinTone, string HairStyle, int HairColor )
{
	/// <summary>What a character saved before the look existed gets: male, the tone the body is painted in, short crop, medium brown.</summary>
	public static CharacterAppearance Default => new( CharacterLook.Male, CharacterLook.DefaultSkinTone, CharacterLook.DefaultMaleHair, CharacterLook.DefaultHairColor );

	/// <summary>Every field in range, the hair on the body's own list (a hair of the other body falls back to that body's first style).</summary>
	public CharacterAppearance Validated()
	{
		var body = CharacterLook.ClampBody( Body );
		return new CharacterAppearance( body, CharacterLook.ClampSkin( SkinTone ), CharacterLook.ValidHair( body, HairStyle ), CharacterLook.ClampHairColor( HairColor ) );
	}

	/// <summary>One string for change checks (LookKey, the menu preview).</summary>
	public string Key => $"{Body}|{SkinTone}|{HairStyle}|{HairColor}";
}

/// <summary>
/// The look's tables and how it is drawn on the project's own player body.
/// <para>Skin: the body texture is painted in one tone (<see cref="PaintedSkinTone"/>, <c>player_body_build.SKIN</c>); the
/// Blender generator also paints one texture per tone (<c>&lt;body&gt;_skinNN.png/.vmat</c>, skin only - the trunks, top and
/// eyes keep their colour), laid on as the renderer's material. Until those exist the tone is a <c>PixelTint</c> over the
/// whole body (pixel_lit ignores ModelRenderer.Tint), one log line.</para>
/// <para>Hair: one model per style (<c>models/player/hair/hair_&lt;id&gt;.vmdl</c>, skinned to the head bone), bone-merged onto
/// the body, its near-white texture multiplied by the hair colour through <c>PixelTint</c>. Female body:
/// <c>player_body_female_v1</c> on the same skeleton, clips and graph. A model not built yet (before the PC Blender run) is
/// skipped - male body, no hair - with one log line.</para>
/// </summary>
public static class CharacterLook
{
	public const int Male = 0;
	public const int Female = 1;
	public static readonly string[] BodyLabels = { "Male", "Female" };

	public const string FemaleModelPath = "models/player/body/player_body_female_v1.vmdl";
	public const string HairFolder = "models/player/hair";

	/// <summary>
	/// Skin tones, very fair Nordic to deep brown, in gamma (what a swatch shows), in roughly even steps of lightness.
	/// <c>EngineHead</c>: the engine human's head / skin group (<see cref="PlayerCharacter.Heads"/> index) nearest the tone -
	/// that body is hidden on players, but the first-person arms wear its skin. Must match <c>SKIN_TONES</c> in
	/// <c>Blender/scripts/player_body_build.py</c>.
	/// </summary>
	public static readonly (string Label, Color Color, int EngineHead)[] SkinTones =
	{
		( "Nordic fair", new Color( 0.97f, 0.87f, 0.82f ), 2 ),
		( "Fair", new Color( 0.94f, 0.80f, 0.72f ), 2 ),
		( "Light", new Color( 0.89f, 0.73f, 0.62f ), 2 ),
		( "Light beige", new Color( 0.84f, 0.67f, 0.54f ), 2 ),
		( "Medium", new Color( 0.77f, 0.59f, 0.46f ), 2 ),
		( "Olive", new Color( 0.69f, 0.54f, 0.38f ), 4 ),
		( "Tan", new Color( 0.60f, 0.43f, 0.30f ), 4 ),
		( "Brown", new Color( 0.48f, 0.32f, 0.21f ), 0 ),
		( "Dark brown", new Color( 0.36f, 0.23f, 0.15f ), 0 ),
		( "Deep brown", new Color( 0.25f, 0.16f, 0.11f ), 0 ),
	};

	/// <summary>The tone the body textures are painted in (<c>player_body_build.SKIN</c>): no material swap and no tint.</summary>
	public const int PaintedSkinTone = 4;
	public const int DefaultSkinTone = 4;

	/// <summary>Natural hair colours, in gamma: a multiply on the hair's near-white texture.</summary>
	public static readonly (string Label, Color Color)[] HairColors =
	{
		( "Platinum blond", new Color( 0.90f, 0.86f, 0.75f ) ),
		( "Golden blond", new Color( 0.81f, 0.64f, 0.37f ) ),
		( "Strawberry blond", new Color( 0.79f, 0.55f, 0.37f ) ),
		( "Ginger", new Color( 0.66f, 0.29f, 0.13f ) ),
		( "Auburn", new Color( 0.48f, 0.19f, 0.11f ) ),
		( "Light brown", new Color( 0.54f, 0.40f, 0.27f ) ),
		( "Medium brown", new Color( 0.37f, 0.25f, 0.16f ) ),
		( "Dark brown", new Color( 0.23f, 0.15f, 0.10f ) ),
		( "Black", new Color( 0.10f, 0.09f, 0.08f ) ),
		( "Grey", new Color( 0.74f, 0.73f, 0.71f ) ),
		// Added last so saved indices keep their colour (Mark: "all normal skin and hair colors"; grey went up to white)
		( "White", new Color( 0.95f, 0.94f, 0.92f ) ),
	};

	public const int DefaultHairColor = 6;

	public const string Bald = "bald";
	public const string DefaultMaleHair = "short_crop";
	public const string DefaultFemaleHair = "long_loose";

	/// <summary>Hair styles per body (Mark 2026-12-16), stable ids so the lists can grow. Beards come later.</summary>
	static readonly (string Id, string Label)[] MaleHair =
	{
		( "short_crop", "Short crop" ), ( "buzz_cut", "Buzz cut" ), ( "shaggy", "Shaggy" ), ( "long_tied_back", "Long, tied back" ), ( Bald, "Bald" ),
	};

	static readonly (string Id, string Label)[] FemaleHair =
	{
		( "long_loose", "Long, loose" ), ( "ponytail", "Ponytail" ), ( "braid", "Braid" ), ( "bob", "Bob" ), ( Bald, "Bald" ),
	};

	public static IReadOnlyList<(string Id, string Label)> HairStylesFor( int body ) => ClampBody( body ) == Female ? FemaleHair : MaleHair;

	public static int ClampBody( int body ) => Math.Clamp( body, Male, Female );
	public static int ClampSkin( int tone ) => Math.Clamp( tone, 0, SkinTones.Length - 1 );
	public static int ClampHairColor( int color ) => Math.Clamp( color, 0, HairColors.Length - 1 );

	/// <summary>The id when it is on the body's list, else that body's default style.</summary>
	public static string ValidHair( int body, string id )
	{
		id = (id ?? string.Empty).Trim().ToLowerInvariant();
		var list = HairStylesFor( body );
		foreach ( var (styleId, _) in list )
		{
			if ( styleId == id )
				return id;
		}
		return ClampBody( body ) == Female ? DefaultFemaleHair : DefaultMaleHair;
	}

	public static string HairLabel( string id )
	{
		foreach ( var (styleId, label) in MaleHair.Concat( FemaleHair ) )
		{
			if ( styleId == id )
				return label;
		}
		return id ?? string.Empty;
	}

	/// <summary>The next / previous style on the body's list (wraps).</summary>
	public static string StepHair( int body, string current, int direction )
	{
		var list = HairStylesFor( body );
		var at = 0;
		for ( var i = 0; i < list.Count; i++ )
		{
			if ( list[i].Id == current )
				at = i;
		}
		var n = list.Count;
		return list[((at + direction) % n + n) % n].Id;
	}

	/// <summary>A changed body keeps a hair that both lists hold (bald), else takes the new body's default.</summary>
	public static string HairForNewBody( int body, string current )
		=> current == Bald ? Bald : ValidHair( body, current );

	public static string SkinLabel( int tone ) => SkinTones[ClampSkin( tone )].Label;
	public static string HairColorLabel( int color ) => HairColors[ClampHairColor( color )].Label;

	/// <summary>The engine human head (<see cref="PlayerCharacter.Heads"/> index) a tone stands for (the hidden body and the first-person arms).</summary>
	public static int EngineHeadFor( int tone ) => SkinTones[ClampSkin( tone )].EngineHead;

	// ------------------------------------------------------------------ drawing

	/// <summary>The body model for <paramref name="body"/>: the female model once it is built, else the male one (also while <c>rumple_body</c> is on).</summary>
	public static string BodyModelPath( int body )
	{
		if ( ClampBody( body ) != Female || GameHacks.RumpleBody )
			return PlayerModelDemo.ModelPath;
		if ( ModelBuilt( FemaleModelPath ) )
			return FemaleModelPath;
		LogOnce( "female", $"[Character] {FemaleModelPath} is not built yet (Blender/scripts/create_player_variants.py on the PC): female characters show the male body until then." );
		return PlayerModelDemo.ModelPath;
	}

	public static string HairModelPath( string id ) => $"{HairFolder}/hair_{id}.vmdl";

	/// <summary>The file name ending of a worn piece cut from the female body (<c>create_leather_armor.py -- female</c>).</summary>
	public const string FemaleWornSuffix = "_female";

	/// <summary>
	/// The worn pieces' models for this body: on the female body each <c>&lt;piece&gt;.vmdl</c> that has a
	/// <c>&lt;piece&gt;_female.vmdl</c> built beside it wears that one (Mark playtest notes 2026-12-28, the bigger bust: the
	/// pieces are shells of the body they were cut from, and the man's left her bust, hips and back through the leather).
	/// Pieces with no female cut keep the man's.
	/// </summary>
	public static string[] WornModelsFor( string wornBodyModels, string bodyModelPath )
	{
		var paths = (wornBodyModels ?? string.Empty).Split( '|', StringSplitOptions.RemoveEmptyEntries );
		if ( !string.Equals( bodyModelPath, FemaleModelPath, StringComparison.OrdinalIgnoreCase ) )
			return paths;
		for ( var i = 0; i < paths.Length; i++ )
		{
			var p = paths[i];
			if ( !p.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) || p.EndsWith( FemaleWornSuffix + ".vmdl", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var female = p.Substring( 0, p.Length - ".vmdl".Length ) + FemaleWornSuffix + ".vmdl";
			if ( ModelBuilt( female ) )
				paths[i] = female;
		}
		return paths;
	}

	/// <summary>The per-tone material of a body model (<c>models/player/body/player_body_v3.vmdl</c> -> <c>..._skin07.vmat</c>).</summary>
	public static string SkinMaterialPath( string bodyModelPath, int tone )
	{
		var path = bodyModelPath ?? string.Empty;
		var dot = path.LastIndexOf( '.' );
		return $"{(dot > 0 ? path.Substring( 0, dot ) : path)}_skin{ClampSkin( tone ):00}.vmat";
	}

	/// <summary>
	/// Lay a skin tone on a body renderer: the tone's own material when the generator has painted it, else a
	/// <c>PixelTint</c> over the whole body (the trunks and eyes shift with it) until then.
	/// </summary>
	public static void ApplySkin( SkinnedModelRenderer body, string bodyModelPath, int tone )
	{
		if ( body is null || !body.IsValid() )
			return;
		tone = ClampSkin( tone );
		if ( tone == PaintedSkinTone )
		{
			body.MaterialOverride = null;
			SetPixelTint( body, Vector3.One );
			return;
		}

		var path = SkinMaterialPath( bodyModelPath, tone );
		if ( AssetBuilt( path ) && Material.Load( path ) is { } material )
		{
			body.MaterialOverride = material;
			SetPixelTint( body, Vector3.One );
			return;
		}

		LogOnce( "skin:" + bodyModelPath, $"[Character] {path} is not built yet (Blender/scripts/create_player_variants.py on the PC): skin tones are a tint over the whole body until then." );
		body.MaterialOverride = null;
		var painted = SkinTones[PaintedSkinTone].Color;
		var want = SkinTones[tone].Color;
		SetPixelTint( body, new Vector3( Ratio( want.r, painted.r ), Ratio( want.g, painted.g ), Ratio( want.b, painted.b ) ) );
	}

	/// <summary>
	/// A hair model bone-merged onto <paramref name="body"/>, coloured; null for bald or a style whose model is not built yet
	/// (one log line). The caller owns the object (destroy it with the body or when the style changes).
	/// </summary>
	public static SkinnedModelRenderer CreateHair( SkinnedModelRenderer body, string hairId, int hairColor )
	{
		if ( body is null || !body.IsValid() || string.IsNullOrEmpty( hairId ) || hairId == Bald )
			return null;
		var path = HairModelPath( hairId );
		if ( !ModelBuilt( path ) )
		{
			LogOnce( "hair:" + hairId, $"[Character] {path} is not built yet (Blender/scripts/create_player_variants.py on the PC): no hair is drawn until then." );
			return null;
		}

		var go = body.Scene.CreateObject();
		go.Name = "Hair";
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved;
		go.SetParent( body.GameObject );
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		var hair = go.Components.Create<SkinnedModelRenderer>();
		hair.Model = Model.Load( path );
		hair.UseAnimGraph = false;
		hair.BoneMergeTarget = body;
		SetHairColor( hair, hairColor );
		return hair;
	}

	public static void SetHairColor( SkinnedModelRenderer hair, int hairColor )
	{
		if ( hair is null || !hair.IsValid() )
			return;
		SetPixelTint( hair, Linear( HairColors[ClampHairColor( hairColor )].Color ) );
	}

	/// <summary>
	/// Worn pieces that cover the head hide the hair (a cap over a long style would show the hair through it). Matched on the
	/// worn models' paths (<see cref="PlayerEquipment.NetworkedWornBodyModels"/>).
	/// </summary>
	public static bool HidesHair( string wornBodyModels )
	{
		if ( string.IsNullOrEmpty( wornBodyModels ) )
			return false;
		foreach ( var path in wornBodyModels.Split( '|', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var p = path.ToLowerInvariant();
			if ( p.Contains( "_cap" ) || p.Contains( "helmet" ) || p.Contains( "hood" ) )
				return true;
		}
		return false;
	}

	/// <summary>Gamma swatch colour -> the linear multiply pixel_lit takes.</summary>
	public static Vector3 Linear( Color c ) => new( MathF.Pow( c.r, 2.2f ), MathF.Pow( c.g, 2.2f ), MathF.Pow( c.b, 2.2f ) );

	static float Ratio( float want, float painted ) => MathF.Pow( want / MathF.Max( 0.01f, painted ), 2.2f );

	static void SetPixelTint( ModelRenderer renderer, Vector3 linear ) => renderer.Attributes.Set( "PixelTint", linear );

	// ------------------------------------------------------------------ is it built yet

	static readonly Dictionary<string, (bool Built, RealTimeSince Checked)> _built = new( StringComparer.OrdinalIgnoreCase );
	static readonly HashSet<string> _logged = new( StringComparer.Ordinal );

	/// <summary>The asset's source or compiled file is mounted. A miss is looked at again after 30 s (the PC run compiles it mid-session).</summary>
	static bool AssetBuilt( string path ) => Cached( path, () => FileSystem.Mounted.FileExists( path ) || FileSystem.Mounted.FileExists( path + "_c" ) );

	/// <summary>The model is mounted and loads (not the error model).</summary>
	static bool ModelBuilt( string path ) => Cached( "model:" + path, () => AssetBuilt( path ) && Model.Load( path ) is { IsError: false } );

	static bool Cached( string key, Func<bool> check )
	{
		if ( _built.TryGetValue( key, out var known ) && (known.Built || known.Checked < 30f) )
			return known.Built;
		bool built;
		try
		{
			built = check();
		}
		catch
		{
			built = false;
		}
		_built[key] = (built, 0f);
		return built;
	}

	static void LogOnce( string key, string text )
	{
		if ( _logged.Add( key ) )
			Log.Info( text );
	}
}
