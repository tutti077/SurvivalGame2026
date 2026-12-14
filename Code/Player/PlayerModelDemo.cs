using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// A look at the project's own player model before the pawn uses it (AGENTS "The project's own player model"):
/// <c>player_model_demo</c> stands the body in front of the camera and walks it through the
/// clips of <c>models/player/body/player.vanmgrph</c> - movement, the weapon sets, the whole-body moves - with the name
/// of the running clip over its head. Local only, nothing is networked or saved; run it again to remove them.
/// </summary>
public sealed class PlayerModelDemo : Component
{
	/// <summary>The project's own body, built from scratch (Blender/scripts/create_player_model.py).</summary>
	public const string OwnModelPath = "models/player/body/player_body_v3.vmdl";

	/// <summary>Rumple's sculpted body on the same skeleton and clips (Blender/scripts/create_rumple_body.py), to compare.</summary>
	public const string RumpleModelPath = "models/player/rumple_body/rumple_body_v1.vmdl";

	/// <summary>The body players are drawn with: ours, or Rumple's while <c>rumple_body</c> is on.</summary>
	public static string ModelPath => GameHacks.RumpleBody ? RumpleModelPath : OwnModelPath;
	const string ClipsPath = "models/player/body/player_clips.json";
	const string RootName = "player_model_demo";

	/// <summary>What each weapon set holds, by the graph's `weapon` value: model, hand bone, how far up the handle the
	/// hand sits (engine units from the butt; every weapon model has its butt at the origin and runs along +Y). The spear is
	/// held a hand's width from its butt: the clips keep the shaft AHEAD of the rear hand clear of the body, not behind it.
	/// (A method, not a static table: a hotload keeps a static's old values.)</summary>
	static (int Weapon, string Model, string Bone, float GripUp)[] HeldModels() => new[]
	{
		(1, "models/weapons/bone_sword/bone_sword.vmdl", "grip_r", 3.2f),
		(2, "models/weapons/dagger_reforged/dagger_reforged.vmdl", "grip_r", 3f),
		(3, "models/weapons/spear_iron/spear_iron.vmdl", "grip_r", 5f),
		(4, "models/weapons/greatsword_iron/greatsword_iron.vmdl", "grip_r", 10f),
		(6, "models/weapons/simple_bow_held/simple_bow_held.vmdl", "grip_l", 25f),
	};

	/// <summary>The leather set the demo body wears (Blender/scripts/create_leather_armor.py): shells of the body's own mesh
	/// on the same skeleton. The pawn wears a piece only while its armor item is worn (profile <c>ownBodyModel</c>).</summary>
	static string[] ClothingModels() => new[]
	{
		"models/player/leather_armor/leather_cap.vmdl",
		"models/player/leather_armor/leather_chest.vmdl",
		"models/player/leather_armor/leather_pants.vmdl",
	};

	/// <summary>Puts clothes on a body renderer as bone-merged children and returns their renderers: the given model
	/// paths (the pawn: what its worn armor items name), or the whole leather set (the demo body).</summary>
	public static List<SkinnedModelRenderer> Dress( SkinnedModelRenderer body, IEnumerable<string> models = null )
	{
		var worn = new List<SkinnedModelRenderer>();
		foreach ( var path in models ?? ClothingModels() )
		{
			if ( string.IsNullOrWhiteSpace( path ) )
				continue;

			var go = body.Scene.CreateObject();
			go.Name = "worn";
			go.NetworkMode = NetworkMode.Never;
			go.SetParent( body.GameObject );
			go.LocalPosition = Vector3.Zero;
			go.LocalRotation = Rotation.Identity;
			var renderer = go.Components.Create<SkinnedModelRenderer>();
			renderer.Model = Model.Load( path );
			renderer.BoneMergeTarget = body;
			worn.Add( renderer );
		}

		return worn;
	}

	static readonly string[] IntParams = { "body", "weapon", "pose", "attack", "upper" };
	static readonly string[] FloatParams = { "move_x", "move_y", "duck", "wind", "lean_x", "lean_y", "loose", "planted", "strike", "swing" };

	readonly record struct Step( string Label, float Seconds, (string Name, float Value)[] Values );

	SkinnedModelRenderer _body;
	readonly List<(int Weapon, GameObject Object)> _held = new();
	List<Step> _steps = new();
	int _step = -1;
	TimeUntil _next;

	/// <summary>Seconds each step is held, as a multiple of its own length (player_model_demo [speed]).</summary>
	public float Pace { get; set; } = 1f;

	/// <summary>The step the demo stays on and repeats (-1 = run through them all), and how fast its clips play then.</summary>
	public int HoldStep { get; set; } = -1;
	public float HoldRate { get; set; } = 1f;

	protected override void OnStart()
	{
		var body = _body = Components.Create<SkinnedModelRenderer>();
		body.Model = Model.Load( ModelPath );
		body.CreateBoneObjects = true;
		Dress( body );

		foreach ( var (weapon, model, bone, gripUp) in HeldModels() )
		{
			var grip = body.GetBoneObject( body.Model.Bones.GetBone( bone ) );
			if ( grip is null )
				continue;

			var held = Scene.CreateObject();
			held.Name = "held";
			held.NetworkMode = NetworkMode.Never;
			held.SetParent( grip );
			held.LocalPosition = new Vector3( 0f, -gripUp, 0f );
			held.LocalRotation = Rotation.Identity;
			held.Components.Create<ModelRenderer>().Model = Model.Load( model );
			held.Enabled = false;
			_held.Add( (weapon, held) );
		}

		_steps = BuildSteps();
		_next = 0f;
	}

	protected override void OnUpdate()
	{
		if ( _steps.Count == 0 )
			return;

		if ( _next )
		{
			var held = HoldStep >= 0 && HoldStep < _steps.Count;
			if ( held && _step == HoldStep && HasValue( _steps[_step], "attack" ) && HoldStep > 0 && !_rewound )
			{
				// a strike plays once: go back to the wind-up before it, then strike again
				_rewound = true;
				Apply( _steps[HoldStep - 1] );
				_next = _steps[HoldStep - 1].Seconds / MathF.Max( 0.05f, HoldRate );
				return;
			}

			_rewound = false;
			_step = held ? HoldStep : (_step + 1) % _steps.Count;
			Apply( _steps[_step] );
			_body.PlaybackRate = held ? HoldRate : 1f;
			_next = held ? _steps[_step].Seconds / MathF.Max( 0.05f, HoldRate ) : _steps[_step].Seconds * Pace;
		}

		if ( _winding )
			_body.Set( "wind", Math.Clamp( _sinceStep * _body.PlaybackRate / WindSeconds, 0f, 1f ) * _windTo );
		// a melee strike is a clip the game scrubs too (`swing`, 0..1 over the clip)
		if ( _striking )
			_body.Set( "swing", Math.Clamp( _sinceStep * _body.PlaybackRate / StrikeSeconds, 0f, 1f ) );

		DebugOverlay.Text( WorldPosition + Vector3.Up * 84f, $"{_step + 1}/{_steps.Count}  {_steps[_step].Label}", size: 20f );
	}

	bool _rewound;

	static bool HasValue( Step step, string name )
	{
		foreach ( var (n, value) in step.Values )
		{
			if ( n == name && value != 0f )
				return true;
		}

		return false;
	}

	/// <summary>Stay on one step (by number as shown overhead, or by a piece of its name); empty releases it.</summary>
	public string Hold( string what, float rate )
	{
		HoldRate = Math.Clamp( rate, 0.05f, 4f );
		HoldStep = -1;
		if ( int.TryParse( what, out var number ) )
			HoldStep = Math.Clamp( number - 1, 0, _steps.Count - 1 );
		else if ( !string.IsNullOrWhiteSpace( what ) )
		{
			HoldStep = _steps.FindIndex( s => s.Label.Equals( what, StringComparison.OrdinalIgnoreCase ) );
			if ( HoldStep < 0 )
				HoldStep = _steps.FindIndex( s => s.Label.Contains( what, StringComparison.OrdinalIgnoreCase ) );
		}

		_next = 0f;
		_rewound = false;
		return HoldStep < 0 ? "running through every step" : $"holding {HoldStep + 1}/{_steps.Count} {_steps[HoldStep].Label} at {HoldRate:0.##}x";
	}

	void Apply( Step step )
	{
		foreach ( var name in IntParams )
			_body.Set( name, 0 );
		foreach ( var name in FloatParams )
			_body.Set( name, 0f );
		foreach ( var (name, value) in step.Values )
		{
			if ( Array.IndexOf( IntParams, name ) >= 0 )
				_body.Set( name, (int)value );
			else
				_body.Set( name, value );
		}

		var weapon = 0;
		foreach ( var (name, value) in step.Values )
		{
			if ( name == "weapon" )
				weapon = (int)value;
		}

		foreach ( var (held, go) in _held )
			go.Enabled = held == weapon;

		// a wind-up is a clip the game scrubs with `wind` (0 = carry, 1 = cocked): run it over the wind-up's time, the way
		// the pawn will, instead of jumping to the cocked frame
		_winding = HasValue( step, "wind" ) && !HasValue( step, "attack" );
		_windTo = 1f;
		foreach ( var (name, value) in step.Values )
		{
			if ( name == "wind" )
				_windTo = value;                              // a light winds to its own cocked frame (0.75), a heavy to the end
		}

		_sinceStep = 0f;
		if ( _winding )
			_body.Set( "wind", 0f );
		// the strike is a layer over the pose (the graph's `strike`): the demo shows it whole
		_striking = HasValue( step, "attack" );
		_body.Set( "strike", _striking ? 1f : 0f );
		_body.Set( "swing", 0f );
	}

	const float StrikeSeconds = 0.7f;
	bool _striking;

	const float WindSeconds = 0.5f;
	bool _winding;
	float _windTo = 1f;
	TimeSince _sinceStep;

	static List<Step> BuildSteps()
	{
		var steps = new List<Step>();
		void Add( string label, float seconds, params (string, float)[] values ) => steps.Add( new Step( label, seconds, values ) );

		Add( "idle", 3f );
		Add( "walk 1.6 m/s", 3f, ("move_y", 1.6f) );
		Add( "jog 4.5 m/s", 3f, ("move_y", 4.5f) );
		Add( "sprint 5.85 m/s", 3f, ("move_y", 5.85f) );
		Add( "strafe left", 2.5f, ("move_x", -4.5f) );
		Add( "strafe right", 2.5f, ("move_x", 4.5f) );
		Add( "back-pedal", 2.5f, ("move_y", -4.5f) );
		Add( "crouch", 2f, ("duck", 1f) );
		Add( "crouch walk", 3f, ("duck", 1f), ("move_y", 1.6f) );

		var classes = new[] { "one-handed", "dagger", "spear", "two-handed", "fist" };
		var sides = new[] { "left", "right", "up" };
		for ( var w = 1; w <= classes.Length; w++ )
		{
			var name = classes[w - 1];
			Add( $"{name}: carry", 2f, ("weapon", w) );
			Add( $"{name}: carry while jogging", 2f, ("weapon", w), ("move_y", 4.5f), ("loose", w is 3 or 4 ? 0.2f : 0.55f) );
			Add( $"{name}: on guard", 2f, ("weapon", w), ("pose", 1), ("planted", 1f) );
			var attacks = 3;
			for ( var d = 0; d < attacks; d++ )
			{
				Add( $"{name}: wind-up {sides[d]}", 0.7f, ("weapon", w), ("pose", 3 + d), ("wind", 0.75f), ("planted", 1f) );
				Add( $"{name}: light {sides[d]}", 1.1f, ("weapon", w), ("pose", 3 + d), ("wind", 0.75f), ("planted", 1f), ("attack", 1 + d) );
				Add( $"{name}: wind-up {sides[d]}", 0.7f, ("weapon", w), ("pose", 3 + d), ("wind", 1f), ("planted", 1f) );
				Add( $"{name}: heavy {sides[d]}", 1.4f, ("weapon", w), ("pose", 3 + d), ("wind", 1f), ("planted", 1f), ("attack", 4 + d) );
			}

			if ( w == 2 || w == 3 )   // only the dagger and the spear thrust
			{
				Add( $"{name}: stab wind-up", 0.7f, ("weapon", w), ("pose", 9), ("wind", 0.75f), ("planted", 1f) );
				Add( $"{name}: stab", 1.1f, ("weapon", w), ("pose", 9), ("wind", 0.75f), ("planted", 1f), ("attack", 7) );
			}

			for ( var d = 0; d < 3; d++ )
				Add( $"{name}: block {sides[d]}", 1.2f, ("weapon", w), ("pose", 6 + d) );
			Add( $"{name}: stunned", 2f, ("weapon", w), ("pose", 2) );
			Add( $"{name}: light right while jogging", 0.7f, ("weapon", w), ("pose", 4), ("wind", 0.75f), ("move_y", 4.5f) );
			Add( $"{name}: light right while jogging", 1.2f, ("weapon", w), ("pose", 4), ("wind", 0.75f), ("attack", 2), ("move_y", 4.5f) );
		}

		Add( "bow: carry", 2f, ("weapon", 6) );
		Add( "bow: draw", 1.2f, ("weapon", 6), ("pose", 2), ("wind", 1f) );
		Add( "bow: aim", 2f, ("weapon", 6), ("pose", 1) );
		Add( "bow: shoot", 1.2f, ("weapon", 6), ("pose", 2), ("wind", 1f), ("attack", 1) );

		var body = ReadIndices( "body" );
		var upper = ReadIndices( "upper" );
		foreach ( var (clip, seconds) in new[] {
			("jump", 1.2f), ("double_jump", 1f), ("fall", 2f), ("land", 1f), ("stagger", 1.2f),
			("mantle", 1.6f), ("sit", 2.5f),
			("swim_idle", 2.5f), ("swim_f", 2.5f), ("climb", 2.5f), ("flail", 2f), ("grapple_dangle", 2.5f),
			("acrobatic_shot_air", 1.6f), ("acrobatic_shot_land", 1.2f) } )
		{
			if ( body.TryGetValue( clip, out var index ) )
				Add( clip.Replace( '_', ' ' ), seconds, ("body", index) );
		}

		if ( body.TryGetValue( "grapple_dangle", out var dangle ) )
		{
			Add( "grapple dangle: swinging left", 1.5f, ("body", dangle), ("lean_x", -1f) );
			Add( "grapple dangle: swinging right", 1.5f, ("body", dangle), ("lean_x", 1f) );
			Add( "grapple dangle: swinging ahead", 1.5f, ("body", dangle), ("lean_y", 1f) );
			Add( "grapple dangle: swinging back", 1.5f, ("body", dangle), ("lean_y", -1f) );
		}

		if ( body.TryGetValue( "wingsuit", out var wing ) )
		{
			Add( "wingsuit (the game lays it flat)", 2f, ("body", wing) );
			Add( "wingsuit: bank left", 1.5f, ("body", wing), ("lean_x", -1f) );
			Add( "wingsuit: bank right", 1.5f, ("body", wing), ("lean_x", 1f) );
			Add( "wingsuit: dive", 1.5f, ("body", wing), ("lean_y", 1f) );
			Add( "wingsuit: flare", 1.5f, ("body", wing), ("lean_y", -1f) );
		}

		foreach ( var (clip, seconds) in new[] { ("grapple_shoot", 1.2f), ("hold_item", 2f) } )
		{
			if ( upper.TryGetValue( clip, out var index ) )
				Add( clip.Replace( '_', ' ' ), seconds, ("upper", index) );
		}

		return steps;
	}

	/// <summary>Clip name → the graph's `body` / `upper` value, from the list the Blender export writes.</summary>
	internal static Dictionary<string, int> ReadIndices( string group )
	{
		var found = new Dictionary<string, int>();
		if ( !FileSystem.Mounted.FileExists( ClipsPath ) )
			return found;

		using var doc = JsonDocument.Parse( FileSystem.Mounted.ReadAllText( ClipsPath ) );
		foreach ( var clip in doc.RootElement.GetProperty( "clips" ).EnumerateArray() )
		{
			if ( clip.GetProperty( "group" ).GetString() == group && clip.TryGetProperty( "index", out var index ) )
				found[clip.GetProperty( "name" ).GetString()] = index.GetInt32();
		}

		return found;
	}

	/// <summary>Keep the demo body on one step, optionally slowed down, to look at a single clip.</summary>
	[ConCmd( "player_model_demo_hold" )]
	public static void ConCmdHold( string what = "", float rate = 1f )
	{
		var demo = Sandbox.Game.ActiveScene?.GetAllComponents<PlayerModelDemo>().FirstOrDefault();
		if ( demo is null )
		{
			Log.Warning( "[PlayerModelDemo] no demo body (player_model_demo first)." );
			return;
		}

		Log.Info( $"[PlayerModelDemo] {demo.Hold( what, rate )}" );
	}

	/// <summary>Stand the body 3 m in front of the camera, facing it, and run the clips; again removes it.</summary>
	[ConCmd( "player_model_demo" )]
	public static void ConCmdDemo( float pace = 1f )
	{
		var scene = Sandbox.Game.ActiveScene;
		if ( scene is null || !scene.IsValid() || scene.Camera is null )
		{
			Log.Warning( "[PlayerModelDemo] no scene camera (start play first)." );
			return;
		}

		foreach ( var old in scene.GetAllObjects( true ) )
		{
			if ( old.Name != RootName )
				continue;

			old.Destroy();
			Log.Info( "[PlayerModelDemo] removed." );
			return;
		}

		var cam = scene.Camera;
		var forward = cam.WorldRotation.Forward.WithZ( 0f ).Normal;
		var at = cam.WorldPosition + forward * TerrainWorldUnits.MetersToEngine( 3f );
		var hit = scene.Trace.Ray( at + Vector3.Up * 80f, at + Vector3.Down * 400f ).WithoutTags( "player", "trigger" ).Run();
		if ( hit.Hit )
			at = hit.HitPosition;

		var root = scene.CreateObject();
		root.Name = RootName;
		root.NetworkMode = NetworkMode.Never;
		root.WorldPosition = at;
		root.WorldRotation = Rotation.LookAt( -forward );
		root.Components.Create<PlayerModelDemo>().Pace = MathF.Max( 0.2f, pace );
		Log.Info( "[PlayerModelDemo] the body stands 3 m ahead; player_model_demo again removes it." );
	}
}
