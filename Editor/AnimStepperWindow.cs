namespace Editor;

/// <summary>
/// Editor window (the top menu bar Survival > Animation Stepper): plays one clip of the player model, <c>player_body_v3.vmdl</c>,
/// in its own little preview scene, and steps through it a frame at a time, so a swing can be looked at from any side
/// without playing the game (Mark 2026-12-16: "just need a way to manually click through the animation"). The clip shown
/// is the clip as exported: nothing of the game's own on top (no aim tilt, no swing tilt: PlayerAnimation.OwnModelTilt.cs),
/// so what is seen here is what the Blender tables made.
///
/// Editing (Mark 2026-12-16: "set the key frames of the animation ... And you can clean it up once you understand?"):
/// with Edit on, the right grip (the weapon fist), the blade and the right elbow get handles. Dragging one makes the
/// frame shown a key of his: the right arm is re-solved there (shoulder fixed, the two arm bones at their own length, the
/// elbow toward his elbow handle) and drawn that way, so he sees the pose he set. Keys are drawn only on their own frame;
/// between keys the clip plays as exported until it is rebuilt from them. Save writes every key to
/// <c>Assets/data/anim_keys.json</c> in the clip tables' own space (Blender/scripts/player_clip_tables.py: metres, the
/// character faces -Y, right is -X, up is +Z), which the cloud session folds into the tables. Touches no scene.
/// </summary>
public sealed class AnimStepperWindow : BaseWindow
{
	const string ModelPath = "models/player/body/player_body_v3.vmdl";
	const string ClipListPath = "models/player/body/player_clips.json";
	const string KeysFile = "anim_keys.json";
	/// <summary>The rig's frame rate (Blender/scripts/create_player_model.py FPS): one Step is one Blender frame.</summary>
	const float Fps = 30f;
	/// <summary>Keys are stored to the quarter frame: the finest step the window takes.</summary>
	const float KeyRate = Fps * 4f;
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

	/// <summary>One key of his: where the grip, the blade and the elbow are at one time of one clip (model space, units).</summary>
	sealed class ArmKey
	{
		public Vector3 Grip;
		public Rotation GripRotation;
		public Vector3 Elbow;
	}

	enum ArmPart { None, Upper, Fore, Hand }

	Scene _scene;
	CameraComponent _camera;
	SkinnedModelRenderer _renderer;
	StepperView _view;

	ComboBox _clipBox;
	FloatSlider _slider;
	Label _readout;
	Label _status;
	Button _playButton;
	Button _editButton;
	Button _moveTurnButton;

	readonly List<string> _clips = new();
	/// <summary>clip -> (time in KeyRate ticks -> key).</summary>
	readonly Dictionary<string, SortedDictionary<int, ArmKey>> _keys = new( StringComparer.OrdinalIgnoreCase );
	bool _dirty;
	string _clip;
	float _time;
	float _duration;
	bool _playing;
	float _speed = 0.25f;
	bool _fineSteps;
	bool _sliderBusy;
	bool _editing;
	bool _turnBlade;
	bool _overridesOn;

	// the arm as the clip has it this frame (model space), and as drawn
	BoneCollection.Bone _upperBone, _foreBone, _handBone, _gripBone;
	(BoneCollection.Bone Bone, ArmPart Part)[] _armBones = Array.Empty<(BoneCollection.Bone, ArmPart)>();
	Transform _cleanUpper, _cleanFore, _cleanHand, _cleanGrip;
	bool _cleanValid;
	Vector3 _drawnGrip, _drawnElbow;
	Rotation _drawnGripRotation;

	// orbit camera around the chest
	float _yaw = 180f;     // 180: in front of the model, looking at its face
	float _pitch = 10f;
	float _distance = 150f;
	static readonly Vector3 Focus = new( 0f, 0f, 50f );

	AnimStepperWindow()
	{
		WindowTitle = "Animation Stepper";
		SetWindowIcon( "slow_motion_video" );
		Size = new Vector2( 940, 820 );
		MinimumSize = new Vector2( 680, 560 );

		Layout = Layout.Column();
		Layout.Margin = 8;
		Layout.Spacing = 6;

		CreateScene();
		ReadClipList();
		LoadKeys();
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

		FindArmBones();
	}

	void FindArmBones()
	{
		var bones = _renderer.Model?.Bones;
		if ( bones is null )
			return;

		_upperBone = bones.GetBone( "upperarm_r" );
		_foreBone = bones.GetBone( "forearm_r" );
		_handBone = bones.GetBone( "hand_r" );
		_gripBone = bones.GetBone( "grip_r" );

		var list = new List<(BoneCollection.Bone, ArmPart)>();
		foreach ( var bone in bones.AllBones )
		{
			var part = ArmPart.None;
			for ( var up = bone; up is not null; up = up.Parent )
			{
				if ( up == _handBone ) { part = ArmPart.Hand; break; }
				if ( up == _foreBone ) { part = ArmPart.Fore; break; }
				if ( up == _upperBone ) { part = ArmPart.Upper; break; }
			}
			if ( part != ArmPart.None )
				list.Add( (bone, part) );
		}
		_armBones = list.ToArray();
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
			UpdateButtons();
			_time = _slider.Value * _duration;
		};
		Layout.Add( _slider );

		var transport = Layout.AddRow();
		transport.Spacing = 4;
		transport.Add( new Button( "Start", "first_page" ) { Clicked = () => Seek( 0f ) } );
		transport.Add( new Button( "Prev key", "skip_previous" ) { Clicked = () => JumpKey( -1 ) } );
		transport.Add( new Button( "Back", "chevron_left" ) { Clicked = () => Step( -1 ) } );
		_playButton = transport.Add( new Button( "Play", "play_arrow" ) { Clicked = TogglePlay } );
		transport.Add( new Button( "Next", "chevron_right" ) { Clicked = () => Step( 1 ) } );
		transport.Add( new Button( "Next key", "skip_next" ) { Clicked = () => JumpKey( 1 ) } );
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

		var edit = Layout.AddRow();
		edit.Spacing = 4;
		_editButton = edit.Add( new Button( "Edit: off", "edit" ) { Clicked = ToggleEdit } );
		_moveTurnButton = edit.Add( new Button( "Grip handle: move", "open_with" ) { Clicked = ToggleMoveTurn } );
		edit.Add( new Button( "Undo this frame's key", "undo" ) { Clicked = RemoveKeyHere } );
		edit.AddStretchCell();
		edit.Add( new Button.Primary( "Save keys", "save" ) { Clicked = SaveKeys } );

		var views = Layout.AddRow();
		views.Spacing = 4;
		views.Add( new Label( "View" ) );
		views.Add( new Button( "Front" ) { Clicked = () => SetView( 180f, 10f ) } );
		views.Add( new Button( "Back" ) { Clicked = () => SetView( 0f, 10f ) } );
		views.Add( new Button( "His right" ) { Clicked = () => SetView( 90f, 10f ) } );
		views.Add( new Button( "His left" ) { Clicked = () => SetView( -90f, 10f ) } );
		views.Add( new Button( "Top" ) { Clicked = () => SetView( 180f, 80f ) } );
		views.Add( new Label( "Right-drag to turn, wheel to zoom" ) );
		views.AddStretchCell();
		views.Add( new Button( "Copy this frame", "content_copy" ) { Clicked = CopyFrame } );

		_readout = new Label( "" ) { WordWrap = true };
		Layout.Add( _readout );
		_status = new Label( "" ) { WordWrap = true };
		Layout.Add( _status );
		UpdateButtons();
	}

	void SelectClip( string name )
	{
		_clip = name;
		_time = 0f;
		_duration = 0f;
		_playing = false;
		UpdateButtons();
		if ( _renderer.IsValid() )
		{
			_renderer.UseAnimGraph = false;
			_renderer.Sequence.Looping = false;
			_renderer.Sequence.Name = name;
		}
		SetStatus( $"Showing {name}. Reopen the window after a re-export to be sure it shows the new clips." );
	}

	void SetStatus( string text )
	{
		if ( _status is not null )
			_status.Text = text;
	}

	float StepSeconds => (_fineSteps ? 0.25f : 1f) / Fps;

	void Step( int dir )
	{
		var step = StepSeconds;
		var index = MathF.Round( _time / step ) + dir;
		Seek( index * step );
	}

	void Seek( float t )
	{
		_playing = false;
		UpdateButtons();
		_time = Math.Clamp( t, 0f, Math.Max( _duration, 0f ) );
	}

	void JumpKey( int dir )
	{
		if ( _clip is null || !_keys.TryGetValue( _clip, out var keys ) || keys.Count == 0 )
		{
			SetStatus( "This clip has no keys of yours yet." );
			return;
		}

		var here = TickAt( _time );
		var after = keys.Keys.Where( k => k > here ).ToList();
		var before = keys.Keys.Where( k => k < here ).ToList();
		if ( dir > 0 ? after.Count == 0 : before.Count == 0 )
		{
			SetStatus( dir > 0 ? "No key of yours after this frame." : "No key of yours before this frame." );
			return;
		}
		Seek( (dir > 0 ? after.Min() : before.Max()) / KeyRate );
	}

	void TogglePlay()
	{
		_playing = !_playing;
		if ( _playing && _duration > 0f && _time >= _duration - 0.0001f )
			_time = 0f;
		UpdateButtons();
	}

	void ToggleEdit()
	{
		_editing = !_editing;
		if ( _editing )
		{
			_playing = false;
			SetStatus( "Edit is on. Drag the orange ball's arrows to move the grip, the blue ball's to move the elbow. The grip handle button switches the orange handle to turning the blade. Each frame you change becomes a key of yours." );
		}
		UpdateButtons();
	}

	void ToggleMoveTurn()
	{
		_turnBlade = !_turnBlade;
		UpdateButtons();
	}

	void UpdateButtons()
	{
		if ( _playButton is not null )
		{
			_playButton.Text = _playing ? "Pause" : "Play";
			_playButton.Icon = _playing ? "pause" : "play_arrow";
		}
		if ( _editButton is not null )
			_editButton.Text = _editing ? "Edit: on" : "Edit: off";
		if ( _moveTurnButton is not null )
		{
			_moveTurnButton.Text = _turnBlade ? "Grip handle: turn blade" : "Grip handle: move";
			_moveTurnButton.Icon = _turnBlade ? "rotate_right" : "open_with";
		}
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

	static int TickAt( float time ) => (int)MathF.Round( time * KeyRate );

	ArmKey KeyHere()
	{
		if ( _clip is null || !_keys.TryGetValue( _clip, out var keys ) )
			return null;
		return keys.TryGetValue( TickAt( _time ), out var key ) ? key : null;
	}

	ArmKey MakeKeyHere()
	{
		if ( !_keys.TryGetValue( _clip, out var keys ) )
			_keys[_clip] = keys = new SortedDictionary<int, ArmKey>();
		var tick = TickAt( _time );
		if ( !keys.TryGetValue( tick, out var key ) )
		{
			key = new ArmKey { Grip = _cleanGrip.Position, GripRotation = _cleanGrip.Rotation, Elbow = _cleanFore.Position };
			keys[tick] = key;
			// a key sits exactly on its own tick, so stepping lands on it again
			_time = tick / KeyRate;
		}
		_dirty = true;
		return key;
	}

	void RemoveKeyHere()
	{
		if ( _clip is not null && _keys.TryGetValue( _clip, out var keys ) && keys.Remove( TickAt( _time ) ) )
		{
			_dirty = true;
			SetStatus( "Removed your key on this frame (not saved yet)." );
		}
		else
			SetStatus( "This frame has no key of yours." );
	}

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
		var hovered = _view.IsUnderMouse && !_view.Orbiting;
		_view.GizmoInstance.Input.IsHovered = hovered;
		_view.UpdateGizmoInputs( hovered );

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
					UpdateButtons();
				}
			}

			if ( _overridesOn )
			{
				_renderer.SceneModel?.ClearBoneOverrides();
				_overridesOn = false;
			}

			_renderer.PlaybackRate = 0f;
			try { _renderer.Sequence.Time = _time; }
			catch { }

			_scene.GameTick( RealTime.Delta );

			var rot = new Angles( _pitch, _yaw, 0f ).ToRotation();
			_camera.WorldRotation = rot;
			_camera.WorldPosition = Focus - rot.Forward * _distance;

			ReadCleanArm();
			if ( _cleanValid )
			{
				_drawnGrip = _cleanGrip.Position;
				_drawnGripRotation = _cleanGrip.Rotation;
				_drawnElbow = _cleanFore.Position;

				if ( _editing && !_playing )
					EditHandles();

				var key = KeyHere();
				if ( key is not null )
					PoseArm( key );

				DrawMarks( key is not null );
				DrawKeyPath();
			}
		}

		if ( _readout is not null && _clip is not null )
		{
			var keyNote = KeyHere() is not null ? "  [your key]" : "";
			var count = _keys.TryGetValue( _clip, out var ks ) ? ks.Count : 0;
			_readout.Text = FrameLine() + keyNote + $"\nKeys of yours on this clip: {count}{(_dirty ? " (not saved)" : "")}. Yellow line: the blade. Orange: the grip (red on your key). Blue: the elbow. Numbers are in the clip tables' metres (x: his left, y: behind him, z: up).";
		}

		_sliderBusy = true;
		_slider.Value = _duration > 0f ? _time / _duration : 0f;
		_sliderBusy = false;
	}

	void ReadCleanArm()
	{
		_cleanValid = _upperBone is not null && _foreBone is not null && _handBone is not null && _gripBone is not null
			&& _renderer.TryGetBoneTransformAnimation( _upperBone, out _cleanUpper )
			&& _renderer.TryGetBoneTransformAnimation( _foreBone, out _cleanFore )
			&& _renderer.TryGetBoneTransformAnimation( _handBone, out _cleanHand )
			&& _renderer.TryGetBoneTransformAnimation( _gripBone, out _cleanGrip );
	}

	void EditHandles()
	{
		var key = KeyHere();
		var grip = key?.Grip ?? _cleanGrip.Position;
		var gripRot = key?.GripRotation ?? _cleanGrip.Rotation;
		var elbow = key?.Elbow ?? _cleanFore.Position;

		using ( Gizmo.Scope( "grip", new Transform( grip ) ) )
		{
			if ( !_turnBlade )
			{
				if ( Gizmo.Control.Position( "grip_move", grip, out var moved ) )
					MakeKeyHere().Grip = moved;
			}
			else if ( Gizmo.Control.Rotate( "grip_turn", gripRot, out var turned ) )
			{
				MakeKeyHere().GripRotation = turned;
			}
		}

		using ( Gizmo.Scope( "elbow", new Transform( elbow ) ) )
		{
			if ( Gizmo.Control.Position( "elbow_move", elbow, out var moved ) )
				MakeKeyHere().Elbow = moved;
		}
	}

	static Rotation TurnBetween( Vector3 from, Vector3 to )
	{
		var a = from.Normal;
		var b = to.Normal;
		var axis = Vector3.Cross( a, b );
		var sin = axis.Length;
		var cos = Vector3.Dot( a, b );
		if ( sin < 1e-5f )
			return Rotation.Identity;
		return Rotation.FromAxis( axis / sin, MathF.Atan2( sin, cos ) * 180f / MathF.PI );
	}

	/// <summary>
	/// Draw the right arm in his key's pose: the hand (and the grip on it) where he put the grip, the wrist that gives,
	/// the elbow solved on its own bone lengths toward his elbow handle, the shoulder where the clip has it.
	/// </summary>
	void PoseArm( ArmKey key )
	{
		var shoulder = _cleanUpper.Position;
		var elbow0 = _cleanFore.Position;
		var wrist0 = _cleanHand.Position;

		// the hand rides the grip: the same hand-in-grip offset as the clip has
		var handTurn = key.GripRotation * _cleanGrip.Rotation.Inverse;
		var wrist = key.Grip + handTurn * (wrist0 - _cleanGrip.Position);

		var l1 = (elbow0 - shoulder).Length;
		var l2 = (wrist0 - elbow0).Length;
		var reach = wrist - shoulder;
		var dist = Math.Clamp( reach.Length, Math.Abs( l1 - l2 ) + 0.01f, l1 + l2 - 0.01f );
		var n = reach.Length > 0.001f ? reach / reach.Length : Vector3.Forward;
		wrist = shoulder + n * dist;
		var along = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist);
		var out2 = MathF.Sqrt( Math.Max( l1 * l1 - along * along, 0f ) );

		var pole = key.Elbow - shoulder;
		pole -= n * Vector3.Dot( pole, n );
		if ( pole.Length < 0.05f )
		{
			pole = elbow0 - shoulder;
			pole -= n * Vector3.Dot( pole, n );
		}
		if ( pole.Length < 0.05f )
			pole = Vector3.Cross( n, Vector3.Up );
		var elbow = shoulder + n * along + pole.Normal * out2;

		var upperTurn = TurnBetween( elbow0 - shoulder, elbow - shoulder );
		var foreTurn = TurnBetween( upperTurn * (wrist0 - elbow0), wrist - elbow );

		var world = _renderer.WorldTransform;
		foreach ( var (bone, part) in _armBones )
		{
			if ( !_renderer.TryGetBoneTransformAnimation( bone, out var tx ) )
				continue;

			var drawn = part switch
			{
				ArmPart.Upper => new Transform( shoulder + upperTurn * (tx.Position - shoulder), upperTurn * tx.Rotation, tx.Scale ),
				ArmPart.Fore => new Transform( elbow + foreTurn * upperTurn * (tx.Position - elbow0), foreTurn * upperTurn * tx.Rotation, tx.Scale ),
				_ => new Transform( wrist + handTurn * (tx.Position - wrist0), handTurn * tx.Rotation, tx.Scale ),
			};
			_renderer.SetBoneTransform( bone, world.ToLocal( drawn ) );
		}
		_overridesOn = true;

		_drawnGrip = wrist + handTurn * (_cleanGrip.Position - wrist0);
		_drawnGripRotation = key.GripRotation;
		_drawnElbow = elbow;
	}

	void DrawMarks( bool keyed )
	{
		using var scope = Gizmo.Scope( "marks" );
		Gizmo.Draw.IgnoreDepth = true;
		Gizmo.Draw.Color = Color.Yellow;
		Gizmo.Draw.LineThickness = 3f;
		Gizmo.Draw.Line( _drawnGrip, _drawnGrip + _drawnGripRotation * Vector3.Left * BladeUnits );
		Gizmo.Draw.Color = keyed ? Color.Red : Color.Orange;
		Gizmo.Draw.SolidSphere( _drawnGrip, 1.4f );
		Gizmo.Draw.Color = Color.Cyan;
		Gizmo.Draw.SolidSphere( _drawnElbow, 1.4f );
	}

	/// <summary>Every key of his on this clip as a small dot where its grip is, joined in time order.</summary>
	void DrawKeyPath()
	{
		if ( _clip is null || !_keys.TryGetValue( _clip, out var keys ) || keys.Count == 0 )
			return;

		using var scope = Gizmo.Scope( "keypath" );
		Gizmo.Draw.IgnoreDepth = true;
		Gizmo.Draw.LineThickness = 1f;
		Vector3? last = null;
		foreach ( var key in keys.Values )
		{
			Gizmo.Draw.Color = Color.Red.WithAlpha( 0.7f );
			Gizmo.Draw.SolidSphere( key.Grip, 0.6f );
			if ( last is { } prev )
			{
				Gizmo.Draw.Color = Color.Red.WithAlpha( 0.4f );
				Gizmo.Draw.Line( prev, key.Grip );
			}
			last = key.Grip;
		}
	}

	/// <summary>Model space (units: x forward, y left, z up) to the clip tables' space (metres: faces -Y, right is -X, up +Z).</summary>
	static Vector3 ToTable( Vector3 p ) => new( p.y / UnitsPerMetre, -p.x / UnitsPerMetre, p.z / UnitsPerMetre );
	static Vector3 FromTable( Vector3 t ) => new( -t.y * UnitsPerMetre, t.x * UnitsPerMetre, t.z * UnitsPerMetre );
	static Vector3 DirToTable( Vector3 d ) => new( d.y, -d.x, d.z );
	static Vector3 DirFromTable( Vector3 t ) => new( -t.y, t.x, t.z );

	static string Fmt( Vector3 v ) => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})";

	string FrameLine()
	{
		var frame = 1f + _time * Fps;
		var frames = 1f + _duration * Fps;
		var line = $"{_clip}  frame {frame:0.##} of {frames:0.##}  ({_time:0.000} s of {_duration:0.000} s)";
		if ( _cleanValid )
			line += $"\ngrip {Fmt( ToTable( _drawnGrip ) )}  elbow {Fmt( ToTable( _drawnElbow ) )}  blade {Fmt( DirToTable( _drawnGripRotation * Vector3.Left ) )}";
		return line;
	}

	void CopyFrame()
	{
		EditorUtility.Clipboard.Copy( FrameLine() );
		SetStatus( "Copied. Paste it in your message with what should change at this frame." );
	}

	static string KeysPath()
	{
		var root = Project.Current?.RootDirectory is { Exists: true } dir ? dir.FullName : Directory.GetCurrentDirectory();
		return Path.Combine( root, "Assets", "data", KeysFile );
	}

	static float[] Arr( Vector3 v ) => new[] { MathF.Round( v.x, 4 ), MathF.Round( v.y, 4 ), MathF.Round( v.z, 4 ) };
	static Vector3 Vec( JsonElement e ) => new( e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle() );

	void SaveKeys()
	{
		try
		{
			var clips = new Dictionary<string, object>();
			foreach ( var pair in _keys.OrderBy( k => k.Key, StringComparer.OrdinalIgnoreCase ) )
			{
				if ( pair.Value.Count == 0 )
					continue;
				clips[pair.Key] = new Dictionary<string, object>
				{
					["keys"] = pair.Value.Select( k => new Dictionary<string, object>
					{
						["frame"] = MathF.Round( 1f + k.Key / KeyRate * Fps, 2 ),
						["time"] = MathF.Round( k.Key / KeyRate, 4 ),
						["grip"] = Arr( ToTable( k.Value.Grip ) ),
						["blade"] = Arr( DirToTable( k.Value.GripRotation * Vector3.Left ) ),
						["edge"] = Arr( DirToTable( k.Value.GripRotation * Vector3.Up ) ),
						["elbow"] = Arr( ToTable( k.Value.Elbow ) ),
					} ).ToArray(),
				};
			}

			var file = new Dictionary<string, object>
			{
				["_note"] = "Keys Mark set in the editor's Animation Stepper (Editor/AnimStepperWindow.cs): per clip, the right grip, blade (grip +Y), edge (grip +Z) and right elbow at a time, in the clip tables' space (metres; the character faces -Y, right is -X, up is +Z). Folded into Blender/scripts/player_clip_tables.py by hand; the clips do not read this file.",
				["clips"] = clips,
			};
			var path = KeysPath();
			Directory.CreateDirectory( Path.GetDirectoryName( path ) );
			File.WriteAllText( path, JsonSerializer.Serialize( file, new JsonSerializerOptions { WriteIndented = true } ) );
			_dirty = false;
			SetStatus( $"Saved {clips.Count} clip(s) of keys to Assets/data/{KeysFile}." );
		}
		catch ( Exception e )
		{
			SetStatus( $"Could not save: {e.Message}" );
		}
	}

	void LoadKeys()
	{
		_keys.Clear();
		try
		{
			var path = KeysPath();
			if ( !File.Exists( path ) )
				return;

			using var doc = JsonDocument.Parse( File.ReadAllText( path ) );
			foreach ( var clip in doc.RootElement.GetProperty( "clips" ).EnumerateObject() )
			{
				var keys = new SortedDictionary<int, ArmKey>();
				foreach ( var k in clip.Value.GetProperty( "keys" ).EnumerateArray() )
				{
					var blade = DirFromTable( Vec( k.GetProperty( "blade" ) ) ).Normal;
					var edge = DirFromTable( Vec( k.GetProperty( "edge" ) ) ).Normal;
					keys[TickAt( k.GetProperty( "time" ).GetSingle() )] = new ArmKey
					{
						Grip = FromTable( Vec( k.GetProperty( "grip" ) ) ),
						// grip +Y is the blade, +Z the edge, so +X (forward) is Y x Z
						GripRotation = Rotation.LookAt( Vector3.Cross( blade, edge ), edge ),
						Elbow = FromTable( Vec( k.GetProperty( "elbow" ) ) ),
					};
				}
				_keys[clip.Name] = keys;
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"[anim stepper] could not read {KeysFile}: {e.Message}" );
		}
	}

	public override void OnDestroyed()
	{
		if ( _dirty )
			SaveKeys();
		base.OnDestroyed();
		_scene?.Destroy();
		_scene = null;
		if ( _instance == this )
			_instance = null;
	}

	/// <summary>The preview viewport: right drag turns the camera round the model, the wheel zooms; left clicks go to the handles.</summary>
	sealed class StepperView : SceneRenderingWidget
	{
		readonly AnimStepperWindow _owner;
		Vector2 _last;

		public bool Orbiting { get; private set; }

		public StepperView( AnimStepperWindow owner ) : base( owner )
		{
			_owner = owner;
			MinimumSize = new Vector2( 320, 320 );
			FocusMode = FocusMode.Click;
		}

		protected override void OnMousePress( MouseEvent e )
		{
			if ( e.RightMouseButton )
			{
				Orbiting = true;
				_last = e.LocalPosition;
				e.Accepted = true;
				return;
			}
			base.OnMousePress( e );
		}

		protected override void OnMouseReleased( MouseEvent e )
		{
			if ( e.RightMouseButton )
			{
				Orbiting = false;
				return;
			}
			base.OnMouseReleased( e );
		}

		protected override void OnMouseMove( MouseEvent e )
		{
			if ( Orbiting )
			{
				_owner.Orbit( e.LocalPosition - _last );
				_last = e.LocalPosition;
				return;
			}
			base.OnMouseMove( e );
		}

		protected override void OnMouseWheel( WheelEvent e )
		{
			_owner.Zoom( e.Delta * -0.1f );
			e.Accept();
		}
	}
}
