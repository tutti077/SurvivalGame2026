namespace Editor;

/// <summary>
/// Editor window (the top menu bar Survival > Animation Stepper): plays one clip of the player model, <c>player_body_v3.vmdl</c>,
/// in its own little preview scene, and steps through it a frame at a time, so a swing can be looked at from any side
/// without playing the game (Mark 2026-12-16: "just need a way to manually click through the animation"). The clip shown
/// is the clip as exported: nothing of the game's own on top (no aim tilt, no swing tilt: PlayerAnimation.OwnModelTilt.cs),
/// so what is seen here is what the Blender tables made.
/// The readout gives the right grip (the weapon fist), the right elbow and the blade's direction in the clip tables' own
/// space (Blender/scripts/player_clip_tables.py: metres, the character faces -Y, right is -X, up is +Z), and Copy puts the
/// frame's line on the clipboard: pasted back with a note ("elbow higher here"), it says exactly which frame and where.
/// Touches no scene and no file.
/// </summary>
public sealed class AnimStepperWindow : BaseWindow
{
	const string ModelPath = "models/player/body/player_body_v3.vmdl";
	const string ClipListPath = "models/player/body/player_clips.json";
	/// <summary>The rig's frame rate (Blender/scripts/create_player_model.py FPS): one Step is one Blender frame.</summary>
	const float Fps = 30f;
	/// <summary>Pawn units per metre (the player model is exported at 40 u/m).</summary>
	const float UnitsPerMetre = 40f;
	/// <summary>The blade line drawn from the right grip up the handle (the grip bone's +Y), units: about a one-handed sword.</summary>
	const float BladeUnits = 32f;

	static AnimStepperWindow _instance;

	[Menu( "Editor", "Survival/Animation Stepper", "slow_motion_video" )]
	public static void Open()
	{
		if ( _instance.IsValid() )
		{
			_instance.Destroy();
			_instance = null;
		}

		_instance = new AnimStepperWindow();
		_instance.Show();
	}

	Scene _scene;
	CameraComponent _camera;
	SkinnedModelRenderer _renderer;
	StepperView _view;

	ComboBox _clipBox;
	FloatSlider _slider;
	Label _readout;
	Label _status;
	Button _playButton;

	readonly List<string> _clips = new();
	string _clip;
	float _time;
	float _duration;
	bool _playing;
	float _speed = 0.25f;
	bool _fineSteps;
	bool _sliderBusy;

	// orbit camera around the chest
	float _yaw = 180f;     // 180: in front of the model, looking at its face
	float _pitch = 10f;
	float _distance = 150f;
	static readonly Vector3 Focus = new( 0f, 0f, 50f );

	AnimStepperWindow()
	{
		WindowTitle = "Animation Stepper";
		SetWindowIcon( "slow_motion_video" );
		Size = new Vector2( 900, 760 );
		MinimumSize = new Vector2( 640, 520 );

		Layout = Layout.Column();
		Layout.Margin = 8;
		Layout.Spacing = 6;

		CreateScene();
		ReadClipList();
		BuildUi();

		var start = _clips.FirstOrDefault( c => c == "onehand_light_r" ) ?? _clips.FirstOrDefault();
		if ( start is not null )
			SelectClip( start );
	}

	void CreateScene()
	{
		_scene = Scene.CreateEditorScene();
		_scene.Name = "Animation Stepper";

		using ( _scene.Push() )
		{
			_camera = new GameObject( true, "camera" ).AddComponent<CameraComponent>();
			_camera.BackgroundColor = Theme.ControlBackground;
			_camera.FieldOfView = 50f;
			_camera.ZNear = 1f;
			_camera.ZFar = 4096f;

			new GameObject( true, "ambient" ).AddComponent<AmbientLight>().Color = Color.White * 0.35f;
			var sun = new GameObject( true, "sun" ).AddComponent<DirectionalLight>();
			sun.WorldRotation = new Angles( 50, 135, 0 );
			sun.LightColor = Color.White * 0.9f;

			_renderer = new GameObject( true, "player" ).AddComponent<SkinnedModelRenderer>();
			_renderer.Model = Model.Load( ModelPath );
			_renderer.PlayAnimationsInEditorScene = true;
			_renderer.UseAnimGraph = false;
			_renderer.PlaybackRate = 0f;
		}
	}

	void ReadClipList()
	{
		_clips.Clear();
		try
		{
			if ( FileSystem.Mounted.FileExists( ClipListPath ) )
			{
				using var doc = JsonDocument.Parse( FileSystem.Mounted.ReadAllText( ClipListPath ) );
				foreach ( var clip in doc.RootElement.GetProperty( "clips" ).EnumerateArray() )
				{
					if ( clip.TryGetProperty( "name", out var name ) && name.GetString() is { Length: > 0 } n )
						_clips.Add( n );
				}
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[anim stepper] could not read {ClipListPath}: {e.Message}" );
		}

		_clips.Sort( StringComparer.OrdinalIgnoreCase );
	}

	void BuildUi()
	{
		var top = Layout.AddRow();
		top.Spacing = 6;
		top.Add( new Label( "Clip" ) );
		_clipBox = new ComboBox( this );
		foreach ( var name in _clips )
		{
			var n = name;
			_clipBox.AddItem( n, onSelected: () => SelectClip( n ) );
		}
		top.Add( _clipBox, 1 );

		_view = new StepperView( this ) { Scene = _scene, Camera = _camera };
		_view.OnPreFrame += PreFrame;
		Layout.Add( _view, 1 );

		_slider = new FloatSlider( this ) { Minimum = 0f, Maximum = 1f, Value = 0f };
		_slider.OnValueEdited = () =>
		{
			if ( _sliderBusy )
				return;
			_playing = false;
			UpdatePlayButton();
			_time = _slider.Value * _duration;
		};
		Layout.Add( _slider );

		var transport = Layout.AddRow();
		transport.Spacing = 4;
		transport.Add( new Button( "Start", "first_page" ) { Clicked = () => Seek( 0f ) } );
		transport.Add( new Button( "Back", "chevron_left" ) { Clicked = () => Step( -1 ) } );
		_playButton = transport.Add( new Button( "Play", "play_arrow" ) { Clicked = TogglePlay } );
		transport.Add( new Button( "Next", "chevron_right" ) { Clicked = () => Step( 1 ) } );
		transport.Add( new Button( "End", "last_page" ) { Clicked = () => Seek( _duration ) } );
		transport.AddSpacingCell( 12 );
		transport.Add( new Label( "Speed" ) );
		foreach ( var s in new[] { 0.1f, 0.25f, 0.5f, 1f } )
		{
			var speed = s;
			transport.Add( new Button( $"{speed:0.##}x" ) { Clicked = () => _speed = speed } );
		}
		transport.AddSpacingCell( 12 );
		var fine = new Checkbox( "Quarter frames" ) { Value = false };
		fine.StateChanged = state => _fineSteps = fine.Value;
		transport.Add( fine );
		transport.AddStretchCell();

		var views = Layout.AddRow();
		views.Spacing = 4;
		views.Add( new Label( "View" ) );
		views.Add( new Button( "Front" ) { Clicked = () => SetView( 180f, 10f ) } );
		views.Add( new Button( "Back" ) { Clicked = () => SetView( 0f, 10f ) } );
		views.Add( new Button( "His right" ) { Clicked = () => SetView( 90f, 10f ) } );
		views.Add( new Button( "His left" ) { Clicked = () => SetView( -90f, 10f ) } );
		views.Add( new Button( "Top" ) { Clicked = () => SetView( 180f, 80f ) } );
		views.Add( new Label( "Drag to turn, wheel to zoom" ) );
		views.AddStretchCell();
		views.Add( new Button.Primary( "Copy this frame", "content_copy" ) { Clicked = CopyFrame } );

		_readout = new Label( "" ) { WordWrap = true };
		Layout.Add( _readout );
		_status = new Label( "" ) { WordWrap = true };
		Layout.Add( _status );
	}

	void SelectClip( string name )
	{
		_clip = name;
		_time = 0f;
		_duration = 0f;
		_playing = false;
		UpdatePlayButton();
		if ( _renderer.IsValid() )
		{
			_renderer.UseAnimGraph = false;
			_renderer.Sequence.Looping = false;
			_renderer.Sequence.Name = name;
		}
		_status.Text = $"Showing {name} from {ModelPath}. Reopen the window after a re-export to be sure it shows the new clips.";
	}

	float StepSeconds => (_fineSteps ? 0.25f : 1f) / Fps;

	void Step( int dir )
	{
		_playing = false;
		UpdatePlayButton();
		var step = StepSeconds;
		var index = MathF.Round( _time / step ) + dir;
		Seek( index * step );
	}

	void Seek( float t )
	{
		_playing = false;
		UpdatePlayButton();
		_time = Math.Clamp( t, 0f, Math.Max( _duration, 0f ) );
	}

	void TogglePlay()
	{
		_playing = !_playing;
		if ( _playing && _duration > 0f && _time >= _duration - 0.0001f )
			_time = 0f;
		UpdatePlayButton();
	}

	void UpdatePlayButton()
	{
		if ( _playButton is null )
			return;
		_playButton.Text = _playing ? "Pause" : "Play";
		_playButton.Icon = _playing ? "pause" : "play_arrow";
	}

	void SetView( float yaw, float pitch )
	{
		_yaw = yaw;
		_pitch = pitch;
	}

	internal void Orbit( Vector2 delta )
	{
		_yaw = (_yaw - delta.x * 0.4f) % 360f;
		_pitch = Math.Clamp( _pitch + delta.y * 0.4f, -80f, 85f );
	}

	internal void Zoom( float delta ) => _distance = Math.Clamp( _distance + delta, 40f, 600f );

	static float SafeDuration( SkinnedModelRenderer r )
	{
		try { return r.Sequence.Duration; }
		catch { return 0f; }
	}

	void PreFrame()
	{
		if ( _scene is null || !_renderer.IsValid() )
			return;

		_camera.CustomSize = _view.Size * _view.DpiScale;

		using ( _scene.Push() )
		{
			if ( _clip is not null && _renderer.Sequence.Name != _clip )
				_renderer.Sequence.Name = _clip;

			var d = SafeDuration( _renderer );
			if ( d > 0f )
				_duration = d;

			if ( _playing && _duration > 0f )
			{
				_time += RealTime.Delta * _speed;
				if ( _time >= _duration )
				{
					_time = _duration;
					_playing = false;
					UpdatePlayButton();
				}
			}

			_renderer.PlaybackRate = 0f;
			try { _renderer.Sequence.Time = _time; }
			catch { }

			_scene.GameTick( RealTime.Delta );

			var rot = new Angles( _pitch, _yaw, 0f ).ToRotation();
			_camera.WorldRotation = rot;
			_camera.WorldPosition = Focus - rot.Forward * _distance;

			DrawMarks();
		}

		if ( _readout is not null && _clip is not null )
			_readout.Text = FrameLine() + "\nYellow line: the blade. Orange: the grip. Blue: the elbow. Numbers are in the clip tables' metres (x: his left, y: behind him, z: up).";

		_sliderBusy = true;
		_slider.Value = _duration > 0f ? _time / _duration : 0f;
		_sliderBusy = false;
	}

	bool TryArm( out Vector3 grip, out Vector3 elbow, out Vector3 blade )
	{
		grip = elbow = blade = default;
		if ( !_renderer.TryGetBoneTransform( "grip_r", out var g ) || !_renderer.TryGetBoneTransform( "forearm_r", out var f ) )
			return false;
		grip = g.Position;
		elbow = f.Position;
		blade = g.Rotation * Vector3.Left; // the grip bone's +Y: up the handle (PlayerAnimation.OwnModel.cs OwnGripUp)
		return true;
	}

	void DrawMarks()
	{
		if ( !TryArm( out var grip, out var elbow, out var blade ) )
			return;

		Gizmo.Draw.IgnoreDepth = true;
		Gizmo.Draw.Color = Color.Yellow;
		Gizmo.Draw.LineThickness = 3f;
		Gizmo.Draw.Line( grip, grip + blade * BladeUnits );
		Gizmo.Draw.Color = Color.Orange;
		Gizmo.Draw.SolidSphere( grip, 1.4f );
		Gizmo.Draw.Color = Color.Cyan;
		Gizmo.Draw.SolidSphere( elbow, 1.4f );
	}

	/// <summary>Model space (units: x forward, y left, z up) to the clip tables' space (metres: faces -Y, right is -X, up +Z).</summary>
	static Vector3 ToTable( Vector3 p ) => new( p.y / UnitsPerMetre, -p.x / UnitsPerMetre, p.z / UnitsPerMetre );
	static Vector3 DirToTable( Vector3 d ) => new( d.y, -d.x, d.z );

	static string Fmt( Vector3 v ) => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})";

	string FrameLine()
	{
		var frame = 1f + _time * Fps;
		var frames = 1f + _duration * Fps;
		var line = $"{_clip}  frame {frame:0.##} of {frames:0.##}  ({_time:0.000} s of {_duration:0.000} s)";
		if ( TryArm( out var grip, out var elbow, out var blade ) )
			line += $"\ngrip {Fmt( ToTable( grip ) )}  elbow {Fmt( ToTable( elbow ) )}  blade {Fmt( DirToTable( blade ) )}";
		return line;
	}

	void CopyFrame()
	{
		EditorUtility.Clipboard.Copy( FrameLine() );
		_status.Text = "Copied. Paste it in your message with what should change at this frame.";
	}

	public override void OnDestroyed()
	{
		base.OnDestroyed();
		_scene?.Destroy();
		_scene = null;
		if ( _instance == this )
			_instance = null;
	}

	/// <summary>The preview viewport: left drag turns the camera round the model, the wheel zooms.</summary>
	sealed class StepperView : SceneRenderingWidget
	{
		readonly AnimStepperWindow _owner;
		bool _dragging;
		Vector2 _last;

		public StepperView( AnimStepperWindow owner ) : base( owner )
		{
			_owner = owner;
			MinimumSize = new Vector2( 320, 320 );
		}

		protected override void OnMousePress( MouseEvent e )
		{
			if ( e.LeftMouseButton )
			{
				_dragging = true;
				_last = e.LocalPosition;
				e.Accepted = true;
			}
		}

		protected override void OnMouseReleased( MouseEvent e )
		{
			if ( e.LeftMouseButton )
				_dragging = false;
		}

		protected override void OnMouseMove( MouseEvent e )
		{
			if ( !_dragging )
				return;
			_owner.Orbit( e.LocalPosition - _last );
			_last = e.LocalPosition;
		}

		protected override void OnMouseWheel( WheelEvent e )
		{
			_owner.Zoom( e.Delta * -0.1f );
			e.Accept();
		}
	}
}
