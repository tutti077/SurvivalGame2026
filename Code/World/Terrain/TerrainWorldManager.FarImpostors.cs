namespace Survival;

/// <summary>
/// Far impostors (Mark 2026-10-20: "I should be able to see SOMETHING for these trees" past the 2.5 km ring).
/// Beyond the instanced LOD3 ring the forest is drawn as crossed TEXTURED cards out to the far tier's edge
/// (<see cref="FarViewDistanceMeters"/>). An elm's card is BAKED FROM THE TREE (Mark 2026-11-24: "the lighting and the
/// shape is the dead give away that its changing"): two crossed full-size quads and a cap, each showing an orthographic
/// view of that elm variant's own LOD3 mesh - colour, cut-out and normals (Blender/scripts/create_elm_far_views.py), so
/// the card has the tree's silhouette and takes the sun from the tree's normals. A conifer's card (redwood1-5, fir1-4) is
/// baked the same way from its own LOD3 (Blender/scripts/create_conifer_far_views.py, Mark 2026-11-24: "It actually looks
/// awesome. can you repeat the process ... for the trees in redwood forest biome?"). They are
/// planted on the far tier's worker at the REAL tree positions (the scatter's own planner, one card per tree), and BAKED into the far chunk's
/// own model as a second mesh with <c>materials/environment/cloverHills/trees/far_tree_card.vmat</c>: no instance list, no
/// per-frame upload — the 32 k-instance command list this replaced cost 1.45 ms of main thread every frame
/// (perf_bisect, 2026-10-20). The cards fade in with their chunk through the renderer's <c>FarCardFade</c>
/// attribute and take their colour per species through <c>FarCardTint</c> / <c>FarCardTintConifer</c> (pixel_lit, materials
/// with <c>PixelFarCard 1</c> only, so the ground mesh in the same model is untouched): <c>data/far_card_light.json</c>,
/// blended by the sun's elevation (<see cref="TickFarCardLight"/>). <c>far_tree_match cards</c> measures each species'
/// cards against its own LOD3 ring at the same spots and <c>apply</c> moves the key at the current sun elevation.
/// </summary>
public sealed partial class TerrainWorldManager
{
	[Property, Group( "Far Terrain" ), Title( "Far Impostors" ), Description( "Crossed-card trees baked into the far tier chunks beyond the instanced ring, out to Far View Distance (chunks built while this is off get no cards)." )]
	public bool FarImpostorsEnabled
	{
		get => _farImpostorsEnabled;
		set
		{
			if ( _farImpostorsEnabled == value )
				return;
			_farImpostorsEnabled = value;
			foreach ( var chunk in _far.Values )
			{
				if ( chunk.Renderer is null || !chunk.Renderer.IsValid() )
					continue;
				chunk.CardFade = value ? chunk.CardFade : 0f;
				chunk.Renderer.Attributes.Set( "FarCardFade", chunk.CardFade );
			}
		}
	}
	bool _farImpostorsEnabled = true;
	/// <summary>Dev (<c>far_tree_match cards</c>): every far chunk shows its cards, inside the ring too, so cards and ring can be compared at the same spots.</summary>
	internal bool FarCardsForceShown { get; set; }

	// The elm tiles' extents in metres at scale 1 (Blender/scripts/create_elm_far_views.py prints them: the widest and
	// tallest LOD3 of the six variants). Change them together with the bake.
	const float FarElmHalfWidthMeters = 17.5f, FarElmHeightMeters = 34.5f, FarElmCapHeightMeters = 16.9f;
	// Six elm variants (0-5), then the four ash (6-9, Blender/scripts/create_ash_tree.py), three tiles each in the left half.
	const int FarElmVariants = 10, FarAshFirstVariant = 6, FarAshVariants = 4;
	// The conifer tiles' extents per group (Blender/scripts/create_conifer_far_views.py prints them). Change them with the bake.
	const float FarRedwoodHalfWidthMeters = 21.5f, FarRedwoodHeightMeters = 101.5f, FarRedwoodCapHeightMeters = 63.1f;
	const float FarFirHalfWidthMeters = 7.5f, FarFirHeightMeters = 29.5f, FarFirCapHeightMeters = 9.8f;
	const int FarRedwoodVariants = 5, FarFirVariants = 4;

	// The cards' colour per species (pixel_lit FarCardTint / FarCardTintConifer): data/far_card_light.json, blended by the
	// sun's elevation (FarCardLightCatalog). Pushed to every far chunk when the blend moves; new chunks take it at once.
	Vector3 _farCardTintElm = Vector3.One;
	Vector3 _farCardTintConifer = Vector3.One;
	int _farCardLightVersion = -1;
	float _farCardLightElevation = float.NaN;

	/// <summary>The sun's elevation now (degrees; negative by night): the day cycle's sun, else the scene's directional light.</summary>
	internal float SunElevationNow => SunElevationDegrees();

	float SunElevationDegrees()
	{
		if ( EnvironmentDayNightCycle.TryGetSunDirection( out var toSun ) )
			return MathF.Asin( Math.Clamp( toSun.z, -1f, 1f ) ) * (180f / MathF.PI);
		if ( _farSunLight is null || !_farSunLight.IsValid() || !_farSunLight.Active )
			_farSunLight = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( l => l.Active );
		return _farSunLight is null ? 60f : MathF.Asin( Math.Clamp( -_farSunLight.WorldRotation.Forward.z, -1f, 1f ) ) * (180f / MathF.PI);
	}
	DirectionalLight _farSunLight;

	/// <summary>Per frame: re-blend the card colours when the sun has moved a tenth of a degree or the table changed.</summary>
	void TickFarCardLight()
	{
		var elevation = SunElevationDegrees();
		if ( _farCardLightVersion == FarCardLightCatalog.Version && MathF.Abs( elevation - _farCardLightElevation ) < 0.1f )
			return;
		FarCardLightCatalog.EnsureLoaded();
		_farCardLightVersion = FarCardLightCatalog.Version;
		_farCardLightElevation = elevation;
		_farCardTintElm = FarCardLightCatalog.Evaluate( false, elevation );
		_farCardTintConifer = FarCardLightCatalog.Evaluate( true, elevation );
		foreach ( var chunk in _far.Values )
			ApplyFarCardLight( chunk.Renderer );
	}

	void ApplyFarCardLight( ModelRenderer renderer )
	{
		if ( renderer is null || !renderer.IsValid() )
			return;
		renderer.Attributes.Set( "FarCardTint", _farCardTintElm );
		renderer.Attributes.Set( "FarCardTintConifer", _farCardTintConifer );
	}

	static Material _farCardMaterial;

	static Material GetFarCardMaterial()
	{
		if ( _farCardMaterial is not null && _farCardMaterial.IsValid )
			return _farCardMaterial;
		_farCardMaterial = Material.Load( "materials/environment/cloverHills/trees/far_tree_card.vmat" );
		if ( _farCardMaterial is null || !_farCardMaterial.IsValid )
			_farCardMaterial = TerrainMeshBuilder.GetTerrainMaterial();
		return _farCardMaterial;
	}

	/// <summary>One card in local units (1 m = 40 u, origin at the ground): 20 vertices, 30 indices.</summary>
	// Built per far chunk, not cached in a static: a hot-reload keeps static values, so an edited card kept its old shape until the editor restarted (2026-11-23)
	static readonly int[] FarCardTemplateIndices = BuildFarCardTemplateIndices();

	static Vertex[] BuildFarCardTemplate( int variant )
	{
		var verts = new List<Vertex>( 20 );
		var u = TerrainWorldUnits.MetersToEngine( 1f );
		float hw = FarElmHalfWidthMeters * u, top = FarElmHeightMeters * u, cz = FarElmCapHeightMeters * u;

		// Vertex colour is white / alpha 1 (pure texture); each quad's tangent runs along its own U axis and its normal is
		// the face normal, so the baked normal map - not the plate - decides how the sun hits it (Mark 2026-10-20: solid
		// quads with one normal "VERY square ... clearly not a part of the other trees").
		var white = new Color( 1f, 1f, 1f, 1f );

		// view 0 = the tree seen from -Y, 1 = from +X, 2 = from above: tile variant * 3 + view of the atlas's left half
		// (128 px tiles, 4 columns over u 0-0.5, 8 rows over v 0-1, row 0 at the top), inset half a texel.
		void Quad( Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Vector3 tangentU, int view )
		{
			var tile = (variant * 3) + view;
			const float cell = 0.125f, inset = 0.5f / 1024f;
			float u0 = ((tile % 4) * cell) + inset, u1 = (((tile % 4) + 1) * cell) - inset;
			float vTop = ((tile / 4) * cell) + inset, vBottom = (((tile / 4) + 1) * cell) - inset;
			var tangent = new Vector4( tangentU.x, tangentU.y, tangentU.z, 1f );
			verts.Add( new Vertex { Position = a, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u0, vBottom ), Color = white } );
			verts.Add( new Vertex { Position = b, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u1, vBottom ), Color = white } );
			verts.Add( new Vertex { Position = c, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u1, vTop ), Color = white } );
			verts.Add( new Vertex { Position = d, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u0, vTop ), Color = white } );
		}

		// Two crossed quads over the whole tree, ground to top; a, b = the bottom edge, U along the tangent.
		Quad( new Vector3( -hw, 0f, 0f ), new Vector3( hw, 0f, 0f ), new Vector3( hw, 0f, top ), new Vector3( -hw, 0f, top ), Vector3.Forward.Cross( Vector3.Up ).Normal, Vector3.Forward, 0 );
		Quad( new Vector3( 0f, -hw, 0f ), new Vector3( 0f, hw, 0f ), new Vector3( 0f, hw, top ), new Vector3( 0f, -hw, top ), Vector3.Forward, Vector3.Left, 1 );
		// Cap: the view from above, flat through the crown, so the tree reads from the air (pixel_lit fades it out edge-on).
		Quad( new Vector3( -hw, -hw, cz ), new Vector3( hw, -hw, cz ), new Vector3( hw, hw, cz ), new Vector3( -hw, hw, cz ), Vector3.Up, Vector3.Forward, 2 );
		// The template is 20 vertices like the conifer's (one shared index list): the last two quads have no area
		while ( verts.Count < 20 )
			verts.Add( new Vertex { Position = Vector3.Zero, Normal = Vector3.Up, Tangent = new Vector4( 1f, 0f, 0f, 1f ), TexCoord0 = new Vector2( 0.25f, 0.5f ), Color = white } );
		return verts.ToArray();
	}

	/// <summary>
	/// Which broadleaf card a tree prefab shows by its name: the six elms 0-5 (<c>environment_elm3_v79</c> = 2), the four
	/// ash 6-9 (<c>environment_ash2_v1</c> = 7); anything else shows the first elm.
	/// </summary>
	static int ElmVariantOf( string prefabPath )
	{
		const string ashKey = "environment_ash";
		var ashAt = prefabPath?.IndexOf( ashKey, StringComparison.OrdinalIgnoreCase ) ?? -1;
		if ( ashAt >= 0 && ashAt + ashKey.Length < prefabPath.Length )
		{
			var ash = prefabPath[ashAt + ashKey.Length] - '1';
			return ash >= 0 && ash < FarAshVariants ? FarAshFirstVariant + ash : 0;
		}

		const string key = "environment_elm";
		var at = prefabPath?.IndexOf( key, StringComparison.OrdinalIgnoreCase ) ?? -1;
		if ( at < 0 || at + key.Length >= prefabPath.Length )
			return 0;
		var variant = prefabPath[at + key.Length] - '1';
		return variant >= 0 && variant < FarAshFirstVariant ? variant : 0;
	}

	/// <summary>
	/// A conifer's card (variant 0-4 = redwood1-5 v2, 5-8 = fir1-4 v1): two crossed full-size quads and a cap, each an
	/// orthographic view of that model's own LOD3, baked into the atlas's right half (create_conifer_far_views.py: side
	/// views in 64 x 256 px tiles, 8 per row from the top, tile = variant * 2 + view; caps 64 px from v 0.75, tile = variant).
	/// The same vertex / index count and material as the elm card (<see cref="BuildFarCardTemplate"/>).
	/// </summary>
	static Vertex[] BuildFarConiferCardTemplate( int variant )
	{
		var verts = new List<Vertex>( 20 );
		var u = TerrainWorldUnits.MetersToEngine( 1f );
		var fir = variant >= FarRedwoodVariants;
		float hw = (fir ? FarFirHalfWidthMeters : FarRedwoodHalfWidthMeters) * u;
		float top = (fir ? FarFirHeightMeters : FarRedwoodHeightMeters) * u;
		float cz = (fir ? FarFirCapHeightMeters : FarRedwoodCapHeightMeters) * u;
		var white = new Color( 1f, 1f, 1f, 1f );

		// (u0, u1, vTop, vBottom) of a tile in the 1024 x 1024 atlas, inset half a texel
		(float, float, float, float) Tile( int view )
		{
			const float inset = 0.5f / 1024f;
			if ( view < 2 )
			{
				var tile = (variant * 2) + view;
				float x = 512f + ((tile % 8) * 64f), y = (tile / 8) * 256f;
				return ((x / 1024f) + inset, ((x + 64f) / 1024f) - inset, (y / 1024f) + inset, ((y + 256f) / 1024f) - inset);
			}
			float cx = 512f + ((variant % 8) * 64f), cy = 768f + ((variant / 8) * 64f);
			return ((cx / 1024f) + inset, ((cx + 64f) / 1024f) - inset, (cy / 1024f) + inset, ((cy + 64f) / 1024f) - inset);
		}

		void Quad( Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Vector3 tangentU, int view )
		{
			var (u0, u1, vTop, vBottom) = Tile( view );
			var tangent = new Vector4( tangentU.x, tangentU.y, tangentU.z, 1f );
			verts.Add( new Vertex { Position = a, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u0, vBottom ), Color = white } );
			verts.Add( new Vertex { Position = b, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u1, vBottom ), Color = white } );
			verts.Add( new Vertex { Position = c, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u1, vTop ), Color = white } );
			verts.Add( new Vertex { Position = d, Normal = normal, Tangent = tangent, TexCoord0 = new Vector2( u0, vTop ), Color = white } );
		}

		Quad( new Vector3( -hw, 0f, 0f ), new Vector3( hw, 0f, 0f ), new Vector3( hw, 0f, top ), new Vector3( -hw, 0f, top ), Vector3.Forward.Cross( Vector3.Up ).Normal, Vector3.Forward, 0 );
		Quad( new Vector3( 0f, -hw, 0f ), new Vector3( 0f, hw, 0f ), new Vector3( 0f, hw, top ), new Vector3( 0f, -hw, top ), Vector3.Forward, Vector3.Left, 1 );
		Quad( new Vector3( -hw, -hw, cz ), new Vector3( hw, -hw, cz ), new Vector3( hw, hw, cz ), new Vector3( -hw, hw, cz ), Vector3.Up, Vector3.Forward, 2 );
		while ( verts.Count < 20 )
			verts.Add( new Vertex { Position = Vector3.Zero, Normal = Vector3.Up, Tangent = new Vector4( 1f, 0f, 0f, 1f ), TexCoord0 = new Vector2( 0.75f, 0.5f ), Color = white } );
		return verts.ToArray();
	}

	/// <summary>One planted far card: where, which species and which of its baked variants.</summary>
	readonly record struct FarCard( Transform Transform, bool Conifer, int Variant );

	/// <summary>Which conifer model a tree prefab is (0-4 = environment_redwood1-5, 5-8 = environment_fir1-4), or -1 for no conifer.</summary>
	static int ConiferVariantOf( string prefabPath )
	{
		if ( string.IsNullOrEmpty( prefabPath ) )
			return -1;
		int Digit( string key, int count )
		{
			var at = prefabPath.IndexOf( key, StringComparison.OrdinalIgnoreCase );
			if ( at < 0 || at + key.Length >= prefabPath.Length )
				return -1;
			var d = prefabPath[at + key.Length] - '1';
			return d >= 0 && d < count ? d : 0;
		}
		var redwood = Digit( "environment_redwood", FarRedwoodVariants );
		if ( redwood >= 0 )
			return redwood;
		var fir = Digit( "environment_fir", FarFirVariants );
		return fir >= 0 ? FarRedwoodVariants + fir : -1;
	}

	static int[] BuildFarCardTemplateIndices()
	{
		var indices = new int[30];
		for ( var q = 0; q < 5; q++ )
		{
			var i0 = q * 4;
			var o = q * 6;
			indices[o] = i0; indices[o + 1] = i0 + 1; indices[o + 2] = i0 + 2;
			indices[o + 3] = i0; indices[o + 4] = i0 + 2; indices[o + 5] = i0 + 3;
		}
		return indices;
	}

	/// <summary>
	/// Worker: one card per REAL tree. The same planner the scatter and the LOD3 ring use
	/// (<see cref="TerrainVegetationScatter.EnumerateTrees"/>) runs for every near chunk inside this far chunk, so a
	/// card stands exactly where the tree will stand when you fly to it (Mark 2026-10-20: "pick out a tree from 3 km
	/// away and fly toward it"). Chunk-local engine units; an elm card is the model's own size times the tree's scale.
	/// </summary>
	static FarCard[] PlanFarCards( TerrainPreviewSettings settings, ITerrainPreviewBackend backend, TerrainChunkCoord coord, float size, float nearChunkSize, TerrainVegetationScatter.Options options )
	{
		var perSide = Math.Max( 1, (int)MathF.Round( size / nearChunkSize ) );
		var worldRadius = settings.TotalWorldRadiusMeters;
		var minX = -worldRadius + (coord.X * size);
		var minY = -worldRadius + (coord.Y * size);
		var scratch = new List<TerrainVegetationScatter.FarTree>();
		var result = new List<FarCard>( 64 );
		for ( var iy = 0; iy < perSide; iy++ )
		{
			for ( var ix = 0; ix < perSide; ix++ )
			{
				var near = new TerrainChunkCoord( (coord.X * perSide) + ix, (coord.Y * perSide) + iy );
				scratch.Clear();
				TerrainVegetationScatter.EnumerateTrees( settings, backend, near, nearChunkSize, options, scratch );
				foreach ( var tree in scratch )
				{
					// Trees only: the planner also lists the far-ring landmarks (spires, crashed pods), which are no tree
					if ( tree.PrefabPath is null || !tree.PrefabPath.Contains( "/trees/", StringComparison.OrdinalIgnoreCase ) )
						continue;
					var pos = TerrainWorldUnits.MetersToEngine( new Vector3( tree.X - minX, tree.Y - minY, tree.HeightMeters ) );
					var conifer = ConiferVariantOf( tree.PrefabPath );
					result.Add( new FarCard( new Transform( pos, Rotation.FromYaw( tree.YawDegrees ), tree.ScaleMul ), conifer >= 0, conifer >= 0 ? conifer : ElmVariantOf( tree.PrefabPath ) ) );
				}
			}
		}
		return result.ToArray();
	}

	/// <summary>Worker: the planted cards as one vertex / index array pair in chunk-local units (the far chunk's second mesh).</summary>
	static void BuildFarCardGeometry( FarCard[] cards, out Vertex[] vertices, out int[] indices )
	{
		if ( cards is null || cards.Length == 0 )
		{
			vertices = null;
			indices = null;
			return;
		}

		var templateIndices = FarCardTemplateIndices;
		var elmTemplates = new Vertex[FarElmVariants][];
		for ( var e = 0; e < FarElmVariants; e++ )
			elmTemplates[e] = BuildFarCardTemplate( e );
		var coniferTemplates = new Vertex[FarRedwoodVariants + FarFirVariants][];
		for ( var k = 0; k < coniferTemplates.Length; k++ )
			coniferTemplates[k] = BuildFarConiferCardTemplate( k );
		var template = elmTemplates[0];
		vertices = new Vertex[cards.Length * template.Length];
		indices = new int[cards.Length * templateIndices.Length];
		for ( var c = 0; c < cards.Length; c++ )
		{
			var t = cards[c].Transform;
			template = cards[c].Conifer ? coniferTemplates[cards[c].Variant] : elmTemplates[cards[c].Variant];   // all 20 vertices, the same index list
			var vBase = c * template.Length;
			for ( var v = 0; v < template.Length; v++ )
			{
				var src = template[v];
				vertices[vBase + v] = new Vertex
				{
					Position = t.Position + (t.Rotation * (src.Position * t.Scale)),
					Normal = t.Rotation * src.Normal,
					Tangent = src.Tangent,
					TexCoord0 = src.TexCoord0,
					Color = src.Color,
				};
			}
			var iBase = c * templateIndices.Length;
			for ( var i = 0; i < templateIndices.Length; i++ )
				indices[iBase + i] = vBase + templateIndices[i];
		}
	}

	/// <summary>Main thread: the card mesh for a far chunk (null without cards), bounds = the chunk column plus a tree.</summary>
	static Mesh BuildFarCardMesh( Vertex[] vertices, int[] indices, float chunkSizeMeters, float maxTerrainHeightMeters )
	{
		if ( vertices is null || indices is null || vertices.Length == 0 )
			return null;

		var mesh = new Mesh( GetFarCardMaterial(), MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer<Vertex>( vertices.Length );
		mesh.CreateIndexBuffer( indices.Length );
		mesh.LockVertexBuffer<Vertex>( buffer =>
		{
			for ( var i = 0; i < vertices.Length; i++ )
				buffer[i] = vertices[i];
		} );
		mesh.LockIndexBuffer( buffer =>
		{
			for ( var i = 0; i < indices.Length; i++ )
				buffer[i] = indices[i];
		} );
		mesh.Bounds = new BBox(
			Vector3.Zero,
			TerrainWorldUnits.MetersToEngine( new Vector3( chunkSizeMeters, chunkSizeMeters, maxTerrainHeightMeters + 60f ) ) );
		return mesh;
	}

	/// <summary>A far chunk just built: its cards start invisible (they fade in from TickFarCardFades); light applied at once.</summary>
	void BeginFarCardFade( FarChunk chunk )
	{
		if ( chunk.Renderer is null || !chunk.Renderer.IsValid() )
			return;
		ApplyFarCardLight( chunk.Renderer );
		chunk.CardFade = 0f;
		chunk.Renderer.Attributes.Set( "FarCardFade", 0f );
	}

	/// <summary>
	/// Every frame: every far chunk's cards fade toward shown when the chunk's centre is past the LOD3 ring's inner
	/// edge (Far Trees Range − half a far chunk, the ring draws the trees inside it) and toward hidden inside it —
	/// a far chunk overlaps the near zone too, and without this its baked cards stood among the real trees.
	/// Over Far Trees — Fade (s) either way; the attribute is written only while a fade moves.
	/// </summary>
	void TickFarCardFades( Vector3 camMeters )
	{
		if ( _far.Count == 0 || _loadSettings is null )
			return;
		var size = Math.Max( 256f, FarChunkSizeMeters );
		var worldRadius = _loadSettings.TotalWorldRadiusMeters;
		var inner = Math.Max( 600f, VegetationFarCardRangeMeters ) - (size * 0.5f);
		var innerSq = inner * inner;
		var step = Time.Delta / Math.Max( 0.001f, VegetationFarFadeSeconds );
		var slot = 0;
		foreach ( var pair in _far )
		{
			var chunk = pair.Value;
			slot++;
			if ( chunk.CardCount == 0 || chunk.Renderer is null || !chunk.Renderer.IsValid() )
				continue;
			var cx = -worldRadius + ((pair.Key.X + 0.5f) * size) - camMeters.x;
			var cy = -worldRadius + ((pair.Key.Y + 0.5f) * size) - camMeters.y;
			var dSq = (cx * cx) + (cy * cy);
			var target = _farImpostorsEnabled && (FarCardsForceShown ? dSq >= FarMatchMinMeters * FarMatchMinMeters : dSq > innerSq) ? 1f : 0f;
			// Settled chunks re-assert their attribute every 30 frames (a hotload or a re-created scene object can drop it).
			if ( chunk.CardFade == target && (_frameIndex + slot) % 30 != 0 )
				continue;
			chunk.CardFade = target > chunk.CardFade ? Math.Min( target, chunk.CardFade + step ) : Math.Max( target, chunk.CardFade - step );
			chunk.Renderer.Attributes.Set( "FarCardFade", chunk.CardFade );
		}
	}
}
