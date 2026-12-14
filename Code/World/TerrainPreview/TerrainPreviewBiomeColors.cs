namespace Survival;

/// <summary>
/// Which colour set a biome raster uses. <see cref="Tool"/>: the Terrain Noise Preview's loud debug colours (biomes.png
/// bundles), picked to tell biomes apart at a glance. <see cref="Game"/>: the in-game map and minimap, mellow colours of
/// what the biome looks like on the ground (Mark 2026-12-02: "realistic color scheme … more mellow tones").
/// </summary>
public enum TerrainBiomeMapPalette
{
	Tool,
	Game,
}

public static class TerrainPreviewBiomeColors
{
	public static Color ColorizeOverlay(
		TerrainPreviewSettings settings,
		TerrainPreviewBiomeId biomeId,
		float shade01,
		float height01,
		TerrainBiomeMapPalette palette = TerrainBiomeMapPalette.Tool )
	{
		if ( biomeId == TerrainPreviewBiomeId.Blackwater )
			return Color.Black;

		var heightGray = Grayscale( height01 );
		var biomeColor = PaletteColor( biomeId, shade01, palette );
		var overlay = palette == TerrainBiomeMapPalette.Game
			? GameOverlayStrength
			: Math.Clamp( settings.BiomeOverlayStrength01, 0f, 1f );
		return Color.Lerp( heightGray, biomeColor, overlay );
	}

	public static Color SampleBiomeOverlay(
		TerrainPreviewSettings settings,
		TerrainPreviewSample sample,
		float worldXMeters,
		float worldYMeters )
	{
		var resolved = TerrainPreviewBiomeResolver.Resolve( settings, sample, worldXMeters, worldYMeters );
		return SampleBiomeOverlay( settings, sample, worldXMeters, worldYMeters, resolved );
	}

	public static Color SampleBiomeOverlay(
		TerrainPreviewSettings settings,
		TerrainPreviewSample sample,
		float worldXMeters,
		float worldYMeters,
		TerrainPreviewBiomeResolver.Result resolved,
		TerrainBiomeMapPalette palette = TerrainBiomeMapPalette.Tool )
	{
		if ( !sample.IsInsideWorld )
			return Color.Black;

		if ( resolved.BiomeId is TerrainPreviewBiomeId.Water
			or TerrainPreviewBiomeId.Blackwater )
			return ColorizeOverlay( settings, resolved.BiomeId, resolved.Shade01, sample.Height01, palette );

		if ( resolved.BiomeId == TerrainPreviewBiomeId.AzureCoast )
			return PaletteColor( TerrainPreviewBiomeId.AzureCoast, 1f, palette );

		var dominant = ColorizeOverlay( settings, resolved.BiomeId, resolved.Shade01, sample.Height01, palette );
		if ( resolved.BiomeId == TerrainPreviewBiomeId.CloverHills )
			dominant = ApplyCloverGrassTint( settings, sample, worldXMeters, worldYMeters, dominant, palette );

		if ( !settings.UseContinuousBiomePlacementAtSample )
			return dominant;

		return SoftenBiomeEdgeColor( settings, sample, worldXMeters, worldYMeters, dominant, palette );
	}

	/// <summary>
	/// In-game map: the clear shallow blue of the water off an Azure Coast beach (Mark 2026-12-02: "make the water near
	/// there a bright blue color"), faded into the sea by <see cref="TerrainMapLagoon"/>.
	/// </summary>
	public static readonly Color GameLagoon = new( 0.24f, 0.60f, 0.74f );

	/// <summary>In-game map rivers: a touch lighter than the sea so a 1.5 px line still reads over the redwood's dark floor.</summary>
	public static readonly Color GameRiver = new( 0.24f, 0.42f, 0.55f );

	/// <summary>Readable grass mottling on Clover (preview stamp + chunk vertex colors).</summary>
	public static Color ApplyCloverGrassTint(
		TerrainPreviewSettings settings,
		TerrainPreviewSample sample,
		float worldXMeters,
		float worldYMeters,
		Color baseColor,
		TerrainBiomeMapPalette palette = TerrainBiomeMapPalette.Tool )
	{
		var strength = Math.Clamp( settings.BiomeCloverGrassTintStrength01, 0f, 1f );
		if ( strength <= 0.001f )
			return baseColor;

		var seed = settings.WorldSeed;
		var patch = TerrainPreviewNoise.Fbm( seed + 920, worldXMeters / 48f, worldYMeters / 48f, 3 );
		var fine = TerrainPreviewNoise.Fbm( seed + 921, worldXMeters / 16f, worldYMeters / 16f, 2 );
		// Game: the clover meadow as it reads on the ground (ground_clover + grass tips), never neon.
		var game = palette == TerrainBiomeMapPalette.Game;
		var lush = game ? new Color( 0.33f, 0.45f, 0.24f ) : new Color( 0.14f, 0.82f, 0.24f );
		var meadow = game ? new Color( 0.40f, 0.48f, 0.27f ) : new Color( 0.28f, 0.68f, 0.18f );
		var dry = game ? new Color( 0.50f, 0.50f, 0.31f ) : new Color( 0.46f, 0.58f, 0.16f );
		var soil = game ? new Color( 0.44f, 0.38f, 0.27f ) : new Color( 0.38f, 0.32f, 0.18f );

		var grass = Color.Lerp( meadow, lush, patch );
		grass = Color.Lerp( grass, dry, Math.Clamp( (fine - 0.55f) * 1.8f, 0f, 0.45f ) );
		grass = Color.Lerp( grass, soil, Math.Clamp( (fine - 0.72f) * 2.2f, 0f, 0.28f ) );

		// Slight height darkening so hills/plateaus read without needing a second material.
		var heightShade = Math.Clamp( (sample.Height01 - 0.15f) * 0.55f, 0f, 0.4f );
		grass = Color.Lerp( grass, grass * 0.72f, heightShade );

		return Color.Lerp( baseColor, grass, strength );
	}

	static Color SoftenBiomeEdgeColor(
		TerrainPreviewSettings settings,
		TerrainPreviewSample sample,
		float worldXMeters,
		float worldYMeters,
		Color dominantColor,
		TerrainBiomeMapPalette palette )
	{
		var edgeStrength = Math.Clamp( settings.BiomeEdgeColorBlend01, 0f, 1f );
		if ( edgeStrength <= 0.0001f )
			return dominantColor;

		var edgeStart = Math.Clamp( settings.BiomeEdgeBlendStart01, 0.05f, 0.5f );
		var transition = sample.BiomeTransition01;
		if ( transition <= edgeStart )
			return dominantColor;

		var weights = TerrainPreviewBiomeResolver.SampleLandBiomeWeights(
			settings, sample, worldXMeters, worldYMeters );
		var total = weights.Total;
		if ( total <= 0.0001f )
			return dominantColor;

		var span = Math.Max( 0.05f, 1f - edgeStart );
		var edgeT = Math.Clamp( (transition - edgeStart) / span, 0f, 1f );
		edgeT = edgeT * edgeT * (3f - (2f * edgeT));
		var edgeMix = edgeT * edgeStrength;

		var softened = WeightedPaletteColor( weights, total, palette );
		var overlay = palette == TerrainBiomeMapPalette.Game
			? GameOverlayStrength
			: Math.Clamp( settings.BiomeOverlayStrength01, 0f, 1f );
		var softenedOverlay = Color.Lerp( Grayscale( sample.Height01 ), softened, overlay );

		return Color.Lerp( dominantColor, softenedOverlay, edgeMix );
	}

	static Color WeightedPaletteColor(
		TerrainPreviewBiomeResolver.LandBiomeWeights weights,
		float total,
		TerrainBiomeMapPalette palette )
	{
		var clover = PaletteColor( TerrainPreviewBiomeId.CloverHills, 1f, palette );
		var redwood = PaletteColor( TerrainPreviewBiomeId.RedwoodForest, 1f, palette );
		var amber = PaletteColor( TerrainPreviewBiomeId.AmberDunes, 1f, palette );
		var mountain = PaletteColor( TerrainPreviewBiomeId.Mountain, 1f, palette );

		return new Color(
			((weights.Clover * clover.r) + (weights.Redwood * redwood.r) + (weights.Amber * amber.r) + (weights.Mountain * mountain.r)) / total,
			((weights.Clover * clover.g) + (weights.Redwood * redwood.g) + (weights.Amber * amber.g) + (weights.Mountain * mountain.g)) / total,
			((weights.Clover * clover.b) + (weights.Redwood * redwood.b) + (weights.Amber * amber.b) + (weights.Mountain * mountain.b)) / total );
	}

	public static Color PaletteColor(
		TerrainPreviewBiomeId biomeId,
		float shade01,
		TerrainBiomeMapPalette palette = TerrainBiomeMapPalette.Tool )
	{
		shade01 = Math.Clamp( shade01, 0.35f, 1f );
		if ( palette == TerrainBiomeMapPalette.Game )
			shade01 = 0.78f + (0.22f * shade01);   // relief only: the ground colour stays the ground colour
		var baseColor = palette == TerrainBiomeMapPalette.Game ? GameBaseColor( biomeId ) : biomeId switch
		{
			TerrainPreviewBiomeId.Water => new Color( 0.12f, 0.38f, 0.92f ),
			TerrainPreviewBiomeId.CloverHills => new Color( 0.16f, 0.78f, 0.24f ),
			TerrainPreviewBiomeId.RedwoodForest => new Color( 0.45f, 0.12f, 0.18f ),
			TerrainPreviewBiomeId.AmberDunes => new Color( 0.92f, 0.62f, 0.18f ),
			TerrainPreviewBiomeId.Mountain => new Color( 0.92f, 0.92f, 0.94f ),
			TerrainPreviewBiomeId.AzureCoast => new Color( 0.12f, 0.68f, 0.62f ),
			TerrainPreviewBiomeId.Blackwater => Color.Black,
			_ => new Color( 0.5f, 0.5f, 0.5f ),
		};

		if ( biomeId == TerrainPreviewBiomeId.Water )
			return baseColor;

		return new Color(
			baseColor.r * shade01,
			baseColor.g * shade01,
			baseColor.b * shade01 );
	}

	/// <summary>
	/// In-game map colours, read off each biome's own ground (Assets/materials/terrain/ground_*.png averages) and lifted
	/// a little so the map stays legible: clover meadow green, the redwood's dark forest floor under the canopy, amber's
	/// dry ochre sand, grey mountain stone, the Azure Coast's white beach sand, a deep muted sea.
	/// </summary>
	/// <summary>In-game map: how much of the colour is the biome (the rest is the height grey, a faint relief).</summary>
	const float GameOverlayStrength = 0.92f;

	static Color GameBaseColor( TerrainPreviewBiomeId biomeId ) => biomeId switch
	{
		TerrainPreviewBiomeId.Water => new Color( 0.16f, 0.30f, 0.42f ),
		TerrainPreviewBiomeId.CloverHills => new Color( 0.40f, 0.48f, 0.27f ),
		TerrainPreviewBiomeId.RedwoodForest => new Color( 0.31f, 0.32f, 0.22f ),
		TerrainPreviewBiomeId.AmberDunes => new Color( 0.70f, 0.57f, 0.38f ),
		TerrainPreviewBiomeId.Mountain => new Color( 0.66f, 0.66f, 0.66f ),
		TerrainPreviewBiomeId.AzureCoast => new Color( 0.90f, 0.87f, 0.78f ),
		TerrainPreviewBiomeId.Blackwater => Color.Black,
		_ => new Color( 0.5f, 0.5f, 0.5f ),
	};

	static Color Grayscale( float value )
	{
		value = Math.Clamp( value, 0f, 1f );
		return new Color( value, value, value );
	}
}
