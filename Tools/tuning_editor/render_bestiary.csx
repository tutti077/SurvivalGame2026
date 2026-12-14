// Bestiary pictures for the tuning editor: one 256 px portrait per entity prefab -> Assets/ui/bestiary/<data key>.png.
// Run in a PLAYING scene through the sbox MCP:  run_csharp { "path": "<repo>/Tools/tuning_editor/render_bestiary.csx" }
// It clones each prefab 30 km up with every component but its renderers switched off, frames it with its own camera
// (only objects tagged "bestiary" are drawn), saves the PNG and destroys everything it made.
// The file name is the key the data files use (animal_behaviors.json species, entity_perception scavT1, bosses id).
var scene = Sandbox.Game.ActiveScene;
if ( scene is null )
	return "Start play first: the pictures are rendered in a playing scene.";

var outDir = System.IO.Path.Combine( Sandbox.Project.Current.GetAssetsPath(), "ui", "bestiary" );
System.IO.Directory.CreateDirectory( outDir );

// Humanoid = a wider frame raised a little (their skinned bounds come back short of the head), else frame the renderers' bounds.
var list = new (string Key, string Prefab, string Sequence, bool Humanoid)[]
{
	("fox", "prefabs/entity/fox.prefab", "idle", false),
	("whitetail", "prefabs/entity/whitetail.prefab", "idle", false),
	("jay", "prefabs/entity/bluejay.prefab", "sit", false),
	("lynx", "prefabs/entity/lynx.prefab", "idle", false),
	("blackbear", "prefabs/entity/blackbear.prefab", "idle", false),
	("badger", "prefabs/entity/badger.prefab", "idle", false),
	("giantspider", "prefabs/entity/giantspider.prefab", "idle", false),
	("scavt1", "prefabs/entity/scavT1.prefab", null, true),
	// ("scav_warlord", "prefabs/entity/bossT1.prefab", null, true),   // renders blank (2026-11-30): its body only drew in the first framing tried; needs a look
};

const int W = 256, H = 256;
const float Fov = 30f;
var origin = new Vector3( 0, 0, 30000 );

var camGo = new GameObject( true, "bestiary_camera" );
var cam = camGo.Components.Create<CameraComponent>();
cam.IsMainCamera = false;
cam.Priority = -1000;
cam.FieldOfView = Fov;
cam.ZNear = 1f;
cam.ZFar = 10000f;
cam.BackgroundColor = new Color( 0.13f, 0.14f, 0.16f, 1f );
cam.RenderTags.Add( "bestiary" );
var target = Texture.CreateRenderTarget( "bestiary", ImageFormat.RGBA8888, new Vector2( W, H ) );

var report = new System.Text.StringBuilder();
foreach ( var e in list )
{
	GameObject go = null;
	try
	{
		go = GameObject.Clone( e.Prefab, new Transform( origin ), null, false );
		if ( go is null )
		{
			report.Append( $"{e.Key}: prefab missing; " );
			continue;
		}
		foreach ( var c in go.Components.GetAll( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( c is ModelRenderer )
				continue;   // SkinnedModelRenderer is a ModelRenderer too (a Dresser left on blanks the boss: it draws undressed)
			c.Enabled = false;
		}
		go.Tags.Add( "bestiary" );
		go.Enabled = true;
		foreach ( var r in go.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( e.Sequence is not null && !r.UseAnimGraph )
				r.Sequence.Name = e.Sequence;
		}

		await Task.Delay( 500 );   // let the skinned bodies pose

		var b = go.GetBounds();
		var radius = e.Humanoid ? 46f : MathF.Max( b.Size.Length * 0.5f, 8f );
		var center = e.Humanoid ? b.Center + Vector3.Up * 8f : b.Center;   // a humanoid's skinned bounds stop below the head
		var fwd = go.WorldRotation.Forward;
		var side = go.WorldRotation.Left;
		// three-quarter view from the front-left, a little above
		var dir = ((fwd * 0.82f) + (side * 0.57f)).Normal * 0.96f + Vector3.Up * 0.28f;
		var dist = radius / MathF.Sin( Fov * 0.5f * MathF.PI / 180f ) * 0.78f;
		camGo.WorldPosition = center + dir.Normal * dist;
		camGo.WorldRotation = Rotation.LookAt( center - camGo.WorldPosition, Vector3.Up );

		cam.RenderToTexture( target );
		var px = target.GetPixels();
		if ( px is null || px.Length != W * H )
		{
			report.Append( $"{e.Key}: no pixels; " );
			continue;
		}
		// The camera clears to the scene's sky colour, which changes with the time of day: anything matching the corner
		// pixel becomes one fixed backdrop so every portrait sits on the same grey.
		var bg = px[0];
		var backdrop = new Color( 0.13f, 0.14f, 0.16f, 1f );
		var bmp = new Bitmap( W, H );
		for ( var y = 0; y < H; y++ )
			for ( var x = 0; x < W; x++ )
			{
				var p = px[y * W + x];
				var isBg = Math.Abs( p.r - bg.r ) <= 3 && Math.Abs( p.g - bg.g ) <= 3 && Math.Abs( p.b - bg.b ) <= 3;
				bmp.SetPixel( x, y, isBg ? backdrop : new Color( p.r / 255f, p.g / 255f, p.b / 255f, 1f ) );
			}
		System.IO.File.WriteAllBytes( System.IO.Path.Combine( outDir, e.Key + ".png" ), bmp.ToPng() );
		report.Append( $"{e.Key}: ok r={radius:0}; " );
	}
	catch ( Exception ex )
	{
		report.Append( $"{e.Key}: {ex.GetType().Name} {ex.Message}; " );
	}
	finally
	{
		go?.Destroy();
	}
}
camGo.Destroy();
return report.ToString();
