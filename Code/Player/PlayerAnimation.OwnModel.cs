using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The player model (Mark 2026-12-03: "Make the player model that we use 100% of the time in every scene the new model
/// ... when I say the words 'player model', i mean the new one that rumple modeled"): every PLAYER pawn this client draws
/// shows <c>player_body_v3</c>, always, in every scene. Only ferals (scav pawns, <see cref="PlayerCombat.IsEntityFighter"/>)
/// still show the engine human. Until the full pawn swap the engine body keeps running
/// underneath, unseen, with its graph, hit path and props untouched, and the new body is a child of it whose graph
/// parameters are set each frame from what the pawn is doing - the controller's velocity, crouch and ground state, the
/// movement modes, the swing this component is already presenting, the guard, the bow. Nothing is networked and combat
/// is not affected. This is not the pawn swap (AGENTS "The project's own player model"): the suit, clothing, first
/// person arms and the host strike path still belong to the engine human.
/// </summary>
public sealed partial class PlayerAnimation
{
	const float OwnModelUnitsPerMeter = 40f;
	const float OwnModelSweepSeconds = 0.5f;

	GameObject _ownModelObject;
	SkinnedModelRenderer _ownModel;
	GameObject _ownHeld;
	ModelRenderer _ownHeldRenderer;
	List<SkinnedModelRenderer> _ownWorn;
	string _ownWornKey;
	PlayerEquipment _ownEquipment;
	string _ownHeldModelPath;
	string _ownHeldBone;
	Dictionary<string, int> _ownBodyClips;
	readonly List<ModelRenderer> _ownHidden = new();
	RealTimeUntil _ownNextSweep;
	/// <summary>The hand changed what it holds: until this runs out the hidden list is rebuilt every frame, so the engine
	/// body's own held prop (it spawns within a few frames of ours) never draws in mid-air where that hidden body holds it
	/// (Mark 2026-12-03: "when the player equips weapons theyre like floating in the air for a half second").</summary>
	RealTimeUntil _ownSweepEveryFrame;
	PlayerController _ownController;
	PlayerMovement _ownMovement;
	float _ownDuck;
	float _ownLoose;
	float _ownPlanted;
	Vector2 _ownLean;
	Dictionary<string, int> _ownUpperClips;
	float _ownAirSeconds;
	TimeSince _ownSinceLanded = 10f;
	/// <summary>The last landing was a big drop: land_hard shows in place of land.</summary>
	bool _ownLandHard;
	/// <summary>The pawn's vertical speed on the last frame in the air (units / s, + up).</summary>
	float _ownAirVz;
	bool _ownHeavy;
	// Nothing snaps (Mark 2026-12-03: "blend between every action. EVERY action"). The graph's selectors ease every pose
	// change; the three things a selector cannot do are done here:
	/// <summary>The graph's `strike`: how much of the strike clip shows over the pose. Full the frame a strike
	/// starts (it begins on the wind-up's cocked frame), eased out over
	/// <see cref="OwnStrikeOutSeconds"/> when it is over - into the next wind-up, the guard, a stun or the carry.</summary>
	float _ownStrike;
	/// <summary>The strike whose playhead is running: its graph value, weapon set, clip and the clock it started on.</summary>
	int _ownSwingAttack;
	int _ownSwingSet;
	bool _ownSwingPunch;
	bool _ownSwingHeavy;
	byte _ownSwingType;
	double _ownSwingKey = double.NaN;
	double _ownSwingStartAt;
	float _ownSwingTempo = 1f;
	float _ownSwingRelease;
	/// <summary>The strike the graph keeps on its last frame while <see cref="_ownStrike"/> eases out.</summary>
	int _ownAttackShown;
	/// <summary>The wind-up clip's playhead as last shown: kept while the clip fades out (a cancelled wind-up must not jump
	/// back to its first frame under the fade).</summary>
	float _ownWindShown;
	/// <summary>A pickaxe strike's playhead (<see cref="TryGetPickaxeStrikeShown"/>), and whether the strike layer still shows it.</summary>
	float _ownPickPlayhead;
	bool _ownPickLatched;
	const float OwnStrikeOutSeconds = 0.28f;
	/// <summary>A blocked swing's bounce on this body (<see cref="CombatBounce"/>): when it started (NaN: none) and the strike
	/// playhead (seconds since the release, class pace) at the contact.</summary>
	double _ownBounceAt = double.NaN;
	float _ownBounceFrom;
	/// <summary>The hit stop set this body's playback rate to 0 (<see cref="CombatHitStop"/>), and what it was before.</summary>
	bool _ownHitStopSet;
	float _ownRateBeforeHitStop = 1f;
	/// <summary>The strike layer's weight while its clip only waits for the release (see where it is set).</summary>
	const float OwnStrikeWarmWeight = 0.001f;
	bool? _ownIsFeral;
	float _ownWind;
	double _ownWindStartAt = double.NaN;

	/// <summary>Seconds from standing to crouched and back. The graph adds nothing to it.</summary>
	const float OwnDuckSeconds = 0.14f;
	/// <summary>The hanging body's lean: the speed that gives all of it (m/s), how much of it a held pump direction gives
	/// by itself, and how fast it follows (1/s). The graph's blend has no spring: this is the whole response.</summary>
	const float OwnLeanFullSpeed = 4.5f;
	const float OwnLeanSteerShare = 0.6f;
	const float OwnLeanRate = 12f;
	/// <summary>
	/// The dangle clip's lean blend (lean_x / lean_y) is baked into grapple_dangle_l / _r / _f / _b
	/// (player_clip_tables.py <c>grapple_dangle</c>): a full corner pitches the hips 30 degrees and the spine 12 more
	/// (rolls 27 + 12 to the side) and trails the feet 0.6 m - this is that corner's trunk lean, degrees.
	/// </summary>
	const float OwnDangleCornerDegrees = 42f;
	/// <summary>
	/// The most of <see cref="OwnGrappleTiltCapDegrees"/> (8) the dangle clip's lean may take, degrees; the motion layer's
	/// rope tilt gets the rest (PlayerAnimation.OwnModelMotion.cs). Mark 2026-12-22: "The player leaning while grappling is
	/// really bad, can you make that like 5-10 degree lean at most?" - the blend ran to a full corner (about 42 degrees)
	/// at 4.5 m/s; it now stops at <see cref="OwnDangleLeanCapDegrees"/> / <see cref="OwnDangleCornerDegrees"/> of a corner.
	/// </summary>
	const float OwnDangleLeanCapDegrees = 3f;
	/// <summary>
	/// The share of the dangle lean kept while a swing, strike, guard or the bow shows on the rope (Mark 2026-12-22: the
	/// grapple lean "doesnt work with swinging sword at the same time so it looks wonky when you do"), and how long it
	/// takes to ease down to it and back. The motion layer's rope tilt already fades to nothing then (fadeSeconds).
	/// </summary>
	const float OwnGrappleSwingLeanShare = 0.1f;
	const float OwnGrappleSwingLeanSeconds = 0.12f;
	/// <summary>0..1: how far the dangle lean has eased down for a swing on the rope (<see cref="OwnGrappleSwingLeanShare"/>).</summary>
	float _ownLeanSwingQuiet;
	/// <summary>The graph's `pose` for a weapon set's swap_mid clip (create_player_anims.py POSES), and its pose selector's
	/// cross-fade in seconds.</summary>
	const int OwnPoseSwapMid = 10;
	internal const float OwnPoseBlendSeconds = 0.18f;

	/// <summary>The wind-up clips' stations (player_clip_tables.py): 0 the carry, 0.5 on guard, <see cref="OwnWindLight"/>
	/// the light's cocked frame, 1 the heavy's (wound further).</summary>
	const float OwnWindLight = 0.75f;

	/// <summary>
	/// The wind-up clip's playhead for this body (Mark 2026-12-03: "I never want the active windup light phase to be sitting
	/// still"): from where the draw starts (the carry, or on guard out of a strike / the guard) it runs at one even pace and
	/// reaches the light's cocked frame exactly when a tapped light fires - it never arrives early and waits. Held past
	/// that it keeps winding to the heavy's frame, there at the heavy windup. Never goes back within one draw.
	/// </summary>
	float OwnWindShare()
	{
		if ( _windStartAt != _ownWindStartAt )
		{
			_ownWindStartAt = _windStartAt;
			_ownWind = Math.Clamp( _windFrom, 0f, OwnWindLight );
		}

		var from = Math.Clamp( _windFrom, 0f, OwnWindLight );
		var light = Math.Max( 0.05f, (float)(_windEndAt - _windStartAt) );
		var elapsed = Math.Max( 0f, (float)(Time.NowDouble - _windStartAt) );
		float share;
		if ( elapsed <= light )
		{
			var t = elapsed / light;
			share = from + (OwnWindLight - from) * (GameHacks.CombatFeelOn( CombatFeelPart.WindupTell ) ? WindupTellShape( t ) : t);
		}
		else
		{
			// A held heavy's further pull back gets the same tell (Mark 2026-12-28: "Keep the 80/20 rule going forward on
			// all attack animations"): 80 % of the light -> heavy frame in the first 20 % of that time, then the creep.
			var u = Math.Clamp( (elapsed - light) / Math.Max( 0.05f, _windHeavySeconds - light ), 0f, 1f );
			share = OwnWindLight + (1f - OwnWindLight) * (GameHacks.CombatFeelOn( CombatFeelPart.WindupTell ) ? WindupTellShape( u ) : 1f - MathF.Pow( 1f - u, 1.5f ));
		}

		_ownWind = Math.Max( _ownWind, share );
		return _ownWind;
	}

	/// <summary>The windup tell: this share of the light draw is done ...</summary>
	const float WindupTellDrawShare = 0.8f;
	/// <summary>... in this share of the light windup; the rest creeps back until the light strikes.</summary>
	const float WindupTellTimeShare = 0.2f;

	/// <summary>
	/// The windup tell (Mark 2026-12-28: "players who queue up a light attack do 80% of the attacks windup in the first 20% of
	/// the animation so the last 20% of the windup takes way longer and we telegraph more clearly what attack is coming"):
	/// share of the light draw <paramref name="t"/> (0..1) of the way through the light windup. A cubic from 0 to
	/// <see cref="WindupTellDrawShare"/> over the first <see cref="WindupTellTimeShare"/> (out of the carry at twice its own
	/// average pace, arriving at the creep's pace, monotone), then one even creep to the cocked frame exactly when the light
	/// strikes - so it never sits still (Mark 2026-12-03) and the windup's length, the strike and the host's timings do not
	/// move. A light held past it goes on to the heavy's frame with the same shape over its own time (Mark 2026-12-28: "Keep
	/// the 80/20 rule going forward on all attack animations"), and the ferals' drawn bodies use it for their draw
	/// (EntityCombat.OwnBody.cs). The hidden engine human keeps its draw.
	/// </summary>
	internal static float WindupTellShape( float t )
	{
		t = Math.Clamp( t, 0f, 1f );
		if ( t >= WindupTellTimeShare )
			return WindupTellDrawShare + (1f - WindupTellDrawShare) * (t - WindupTellTimeShare) / (1f - WindupTellTimeShare);

		// Hermite from (0, 0) to (1, draw share) in the segment's own time: start slope 2x the average, end slope the creep's.
		var u = t / WindupTellTimeShare;
		var m0 = 2f * WindupTellDrawShare;
		var m1 = (1f - WindupTellDrawShare) / (1f - WindupTellTimeShare) * WindupTellTimeShare;
		var u2 = u * u;
		var u3 = u2 * u;
		return (u3 - 2f * u2 + u) * m0 + (-2f * u3 + 3f * u2) * WindupTellDrawShare + (u3 - u2) * m1;
	}

	int _ownBowShots = -1;
	TimeSince _ownSinceBowShot = 10f;

	/// <summary>Last in OnPreRender: the engine body has been posed and its props placed; draw ours in its place.</summary>
	void TickOwnModel()
	{
		// ferals keep the engine human; decided once, when the pawn's combat component is there
		if ( _ownIsFeral is null && ResolveCombat() is { IsValid: true } fighter )
			_ownIsFeral = fighter.IsEntityFighter;
		if ( _ownIsFeral != false )
			return;

		var body = ResolveBody();
		if ( !body.IsValid() )
			return;

		// rumple_body or the character's body (male / female, CharacterLook) switched the model: build it again from the other one
		var wantPath = CharacterLook.BodyModelPath( Character?.Appearance.Body ?? CharacterLook.Male );
		if ( _ownModelObject.IsValid() && !string.Equals( _ownModelPath, wantPath, StringComparison.Ordinal ) )
			_ownModelObject.Destroy();

		if ( !_ownModelObject.IsValid() )
			CreateOwnModel( body, wantPath );

		ApplyOwnLook();
		HideEngineBody();
		ApplyOwnSwingTilt();          // the swing's aim pitch on the upper body (PlayerAnimation.OwnModelTilt.cs)
		ApplyOwnBolaArm();            // the right arm up over the head while a bola spins (PlayerAnimation.Bola.cs)
		ApplyOwnGrappleArm();         // the left arm down the rope (same file)
		ApplyOwnPunchArm();           // the F punch's left arm, pulled back then thrown (PlayerAnimation.PunchArm.cs)
		PlaceOwnHeld( _ownHeldWanted, _ownHeldProfile );
		PlaceOwnHeldOnDrawnGrip();
		PlaceOwnHandWraps();          // Hand Wraps on both drawn fists (PlayerAnimation.WeaponMoves.cs)
		FeedOwnHeavyGlint();
		// the hand changed this frame: hide the engine body's new prop before it is drawn once
		if ( !_ownSweepEveryFrame )
			HideEngineBody();
	}

	/// <summary>
	/// The graph's parameters for this frame, set at the end of OnUpdate - BEFORE the frame's bones are worked out: the
	/// pose drawn this frame is the state the game is in this frame. Set in OnPreRender (as it was) every parameter posed
	/// the body a frame late - a strike showed one to two frames behind the host's hit path, 10-30 u at a club's tip
	/// (blade_test, 2026-12-03).
	/// </summary>
	internal void PreBonesOwnModel()
	{
		if ( _ownIsFeral != false || !_ownModelObject.IsValid() || !_ownModel.IsValid() )
			return;
		var body = ResolveBody();
		if ( body.IsValid() )
			DriveOwnModel( body );
	}

	int _ownHeldWanted;
	double _ownDrivenAt = double.NaN;
	EquipmentProfileData _ownHeldProfile;

	string _ownModelPath;

	/// <summary>The player model as drawn this frame, for the test scene's mirror player (<see cref="MirrorPlayerSystem"/>);
	/// null for a feral or before the body exists.</summary>
	internal SkinnedModelRenderer MirrorSourceBody => _ownIsFeral == false && _ownModel.IsValid() ? _ownModel : null;
	internal string MirrorSourcePath => _ownModelPath;
	internal CharacterAppearance MirrorSourceLook => Character?.Appearance ?? CharacterAppearance.Default;

	void CreateOwnModel( SkinnedModelRenderer body, string modelPath )
	{
		_ownModelObject = Scene.CreateObject();
		_ownModelObject.Name = "OwnModelBody";
		_ownModelObject.NetworkMode = NetworkMode.Never;
		_ownModelObject.SetParent( body.GameObject );
		_ownModelObject.LocalPosition = Vector3.Zero;
		_ownModelObject.LocalRotation = Rotation.Identity;
		_ownModel = _ownModelObject.Components.Create<SkinnedModelRenderer>();
		_ownModelPath = modelPath;
		_ownModel.Model = Model.Load( _ownModelPath );
		_ownHair = null;              // a child of the old body object, gone with it
		_ownLookKey = null;
		_ownModel.CreateBoneObjects = true;
		_ownWorn = null;
		_ownWornKey = null;
		_ownBodyClips = PlayerModelDemo.ReadIndices( "body" );
		_ownHeldModelPath = null;
		_ownNextSweep = 0f;
		// Mark playtest notes 2026-12-28: "Female model player doesnt actually wear the grapple hook". A female pawn is
		// always built twice: PlayerCharacter.Body starts Male and the host's value lands a moment later, so the first body
		// is the man's. The tilt's bone list (the drawn wrists and elbows the gauntlet, wrist blades and hand wraps sit on)
		// was read once from that first model and never again: read it from this one.
		_ownTiltBones = null;
		_ownTiltApplied = false;
		_ownGripsValid = false;
		_ownElbowLValid = false;
		_ownElbowRValid = false;
	}

	bool _ownFirstPerson;

	/// <summary>The player model's left wrist and elbow as drawn this frame (world, the swing tilt included). False for a
	/// feral, before the body exists, and for the owner in first person (they see the engine arms).</summary>
	bool TryGetOwnLeftForearm( out Vector3 wrist, out Vector3 elbow )
	{
		wrist = _ownHandLWorld.Position;
		elbow = _ownElbowLWorld;
		return _ownIsFeral == false && !_ownFirstPerson && _ownModel.IsValid() && _ownGripsValid && _ownElbowLValid;
	}

	/// <summary>The player model's right wrist and elbow as drawn this frame; same rules as <see cref="TryGetOwnLeftForearm"/>.</summary>
	bool TryGetOwnRightForearm( out Vector3 wrist, out Vector3 elbow )
	{
		wrist = _ownHandRWorld.Position;
		elbow = _ownElbowRWorld;
		return _ownIsFeral == false && !_ownFirstPerson && _ownModel.IsValid() && _ownGripsValid && _ownElbowRValid;
	}

	/// <summary>
	/// A prop the sweep leaves drawn (bola, torch, bow string): in first person it is shadow only like the player model and
	/// its held model (the owner sees the engine arms), otherwise <paramref name="thirdPerson"/>. Nothing for a feral.
	/// </summary>
	void MatchOwnViewRenderType( GameObject root, ModelRenderer.ShadowRenderType thirdPerson )
	{
		if ( root is null || !root.IsValid() || _ownIsFeral != false || !_ownModel.IsValid() )
			return;

		var want = _ownFirstPerson ? ModelRenderer.ShadowRenderType.ShadowsOnly : thirdPerson;
		foreach ( var renderer in root.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer.IsValid() && renderer.RenderType != want )
				renderer.RenderType = want;
		}
	}

	bool IsUnderOwnModel( GameObject go )
	{
		for ( var at = go; at.IsValid(); at = at.Parent )
		{
			if ( at == _ownModelObject )
				return true;
		}

		return false;
	}

	/// <summary>Every other renderer of the pawn stops drawing (the list is rebuilt twice a second: clothing and props come and go).</summary>
	void HideEngineBody()
	{
		var firstPerson = !GameObject.IsProxy && (_ownController ??= Components.Get<PlayerController>()) is { IsValid: true, ThirdPerson: false };
		_ownFirstPerson = firstPerson;
		if ( _ownNextSweep || !_ownSweepEveryFrame )
		{
			_ownNextSweep = OwnModelSweepSeconds;
			DressOwnModel();
			_ownHidden.Clear();
			foreach ( var renderer in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				// the grapple gauntlet, hook and rope are drawn on this body (PlayerAnimation.Grapple.cs); so are the bola, the
				// torch / lantern, the bow's string and nocked arrow, the wrist blades and the hoverboard (each placed on this
				// body after it is posed); a Deadshot dot that rides this player stays drawn too
				if ( renderer == _firstPersonArms || renderer == _firstPersonSuit || IsUnderOwnModel( renderer.GameObject )
				     || IsGrappleGearObject( renderer.GameObject ) || IsBolaPartObject( renderer.GameObject )
				     || IsHeldLightObject( renderer.GameObject ) || IsBowStringOrArrowObject( renderer.GameObject )
				     || IsWristBladeObject( renderer.GameObject ) || renderer.GameObject.Name == PlayerAugments.DeadshotTagObjectName
				     || (_wingsuitBoard is not null && renderer.GameObject == _wingsuitBoard) )
					continue;
				_ownHidden.Add( renderer );
			}
		}

		foreach ( var renderer in _ownHidden )
		{
			if ( renderer.IsValid() && renderer.SceneObject is { } so )
				so.RenderingEnabled = false;
		}

		// in first person the owner sees the engine arms; our body only casts its shadow - and so while the look-up hide holds
		// it (PlayerAnimation.TickLookUpBodyHide). This runs after it each frame and used to put the body back On, so a camera
		// pressed into the body saw it drawn, cut open by the near plane, with the grass behind showing through (Mark
		// 2026-12-29: "I can still see through player models").
		_ownModel.RenderType = firstPerson || LookUpBodyHidden ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
		if ( _ownHeldRenderer.IsValid() )
			_ownHeldRenderer.RenderType = _ownModel.RenderType;
		if ( _ownWorn is not null )
		{
			foreach ( var worn in _ownWorn )
				worn.RenderType = _ownModel.RenderType;
		}
		if ( _ownHair.IsValid() )
			_ownHair.RenderType = _ownModel.RenderType;
	}

	SkinnedModelRenderer _ownHair;
	string _ownLookKey;
	string _ownHairStyle;

	/// <summary>
	/// The character's look on this body (<see cref="CharacterLook"/>): the skin tone's material (or its tint until the
	/// generator has painted it) and the hair model, bone-merged and coloured. Re-applied only when the look, the model or
	/// what is worn on the head changes; a cap or helmet hides the hair.
	/// </summary>
	void ApplyOwnLook()
	{
		if ( !_ownModel.IsValid() )
			return;
		var look = Character?.Appearance ?? CharacterAppearance.Default;
		var worn = (_ownEquipment ??= Components.Get<PlayerEquipment>())?.NetworkedWornBodyModels ?? string.Empty;
		var hairHidden = CharacterLook.HidesHair( worn );
		var key = $"{_ownModelPath}#{look.Key}#{hairHidden}";
		if ( string.Equals( key, _ownLookKey, StringComparison.Ordinal ) )
			return;
		_ownLookKey = key;

		CharacterLook.ApplySkin( _ownModel, _ownModelPath, look.SkinTone );

		var style = hairHidden ? CharacterLook.Bald : look.HairStyle;
		if ( _ownHair.IsValid() && string.Equals( style, _ownHairStyle, StringComparison.Ordinal ) )
		{
			CharacterLook.SetHairColor( _ownHair, look.HairColor );
			return;
		}
		if ( _ownHair.IsValid() )
			_ownHair.GameObject.Destroy();
		_ownHairStyle = style;
		_ownHair = CharacterLook.CreateHair( _ownModel, style, look.HairColor );
		if ( _ownHair.IsValid() )
			_ownHair.RenderType = _ownModel.RenderType;
	}

	/// <summary>The body wears what the pawn's armor slots hold (each worn item's <c>ownBodyModel</c>, synced by the host);
	/// re-dressed only when that list changes.</summary>
	void DressOwnModel()
	{
		var key = (_ownEquipment ??= Components.Get<PlayerEquipment>())?.NetworkedWornBodyModels ?? string.Empty;
		if ( key == _ownWornKey )
			return;

		_ownWornKey = key;
		if ( _ownWorn is not null )
		{
			foreach ( var worn in _ownWorn )
			{
				if ( worn.IsValid() )
					worn.GameObject.Destroy();
			}
		}

		// the female body wears the pieces cut from her own mesh where they are built (CharacterLook.WornModelsFor)
		_ownWorn = key.Length == 0 ? null : PlayerModelDemo.Dress( _ownModel, CharacterLook.WornModelsFor( key, _ownModelPath ) );
	}

	int OwnUpperClip( string name ) => (_ownUpperClips ??= PlayerModelDemo.ReadIndices( "upper" )).TryGetValue( name, out var index ) ? index : 0;

	int OwnBodyClip( string name ) => _ownBodyClips is not null && _ownBodyClips.TryGetValue( name, out var index ) ? index : 0;

	void DriveOwnModel( SkinnedModelRenderer body )
	{
		var controller = _ownController ??= Components.Get<PlayerController>();
		var movement = _ownMovement ??= Components.Get<PlayerMovement>();
		var combat = ResolveCombat();
		var model = _ownModel;
		// A second call in one frame (the host's swing tick, PlayerCombat.MaybeTickServerMeleeAttackAction) sets the
		// parameters again from the newer state; nothing that runs on time advances twice.
		var frameDelta = Time.NowDouble == _ownDrivenAt ? 0f : Time.Delta;
		_ownDrivenAt = Time.NowDouble;
		TickOwnHitStop( model, frameDelta );

		// ---- movement: metres per second in the body's own frame
		// in a seat the pawn is carried: the vehicle's speed must not play a walk cycle (a standing seat shows the idle)
		// on a deck the body's own speed is its speed over the deck (PlayerMovement.DeckRide.cs zeroes the ground velocity there)
		var velocity = !controller.IsValid() || ( movement.IsValid() && movement.IsSeated ) ? Vector3.Zero
			: movement.IsValid() ? movement.AnimationGroundVelocity( controller ) : controller.Velocity;
		var facing = body.WorldRotation;
		// Overweight (carry weight limit on): the blend is held on the walk clips, so the body shuffles at the walk cadence
		// instead of mixing in the jog (Mark 2026-12-15: "kinda shuffle their feet a bit instead of jogging").
		var moveScale = movement.IsValid() ? movement.OverweightAnimMoveScale : 1f;
		// eased toward the speed (data/player_motion.json moveBlendSeconds): the controller reaches a run in ~0.1 s and the
		// blend used to jump from the idle to the run with it (PlayerAnimation.OwnModelMotion.cs)
		var move = OwnMotionMove( new Vector2( Vector3.Dot( velocity, facing.Right ), Vector3.Dot( velocity, facing.Forward ) ) * moveScale / OwnModelUnitsPerMeter, frameDelta );
		model.Set( "move_x", move.x );
		model.Set( "move_y", move.y );
		var grounded = !controller.IsValid() || controller.IsOnGround;
		// the only ease on the crouch (the graph's blend has no spring of its own): down or up in OwnDuckSeconds
		_ownDuck = MathX.Approach( _ownDuck, controller.IsValid() && controller.IsDucking ? 1f : 0f, frameDelta / OwnDuckSeconds );
		model.Set( "duck", _ownDuck );

		// ---- whole-body clips
		if ( grounded )
		{
			if ( _ownAirSeconds > 0.3f )
			{
				_ownSinceLanded = 0f;
				// a big drop slams into the deep land_hard crouch (data/player_motion.json landHardSpeedMps)
				_ownLandHard = -_ownAirVz / OwnModelUnitsPerMeter >= PlayerMotionTuning.Current.LandHardSpeedMps && OwnBodyClip( "land_hard" ) != 0;
			}
			_ownAirSeconds = 0f;
		}
		else
		{
			_ownAirSeconds += frameDelta;
			_ownAirVz = velocity.z;
		}

		var clip = 0;
		// A standing seat (the Skiff's tiller, the hover platform's console) keeps the idle stance: no sit clip
		// (Mark 2026-12-14: "the skiff shouldnt have the driver be seated").
		if ( movement.IsValid() && movement.IsSeated )
			clip = movement.SeatedVehicle?.GetSeat( movement.SeatedSeatIndex ) is { Standing: true } ? 0 : OwnBodyClip( "sit" );
		else if ( movement.IsValid() && movement.IsWingsuitDeployed )
			clip = OwnBodyClip( "wingsuit" );
		else if ( controller.IsValid() && controller.IsSwimming )
			clip = OwnBodyClip( velocity.WithZ( 0f ).Length > 20f ? "swim_f" : "swim_idle" );
		else if ( movement.IsValid() && movement.IsLedgePulling )
			clip = OwnBodyClip( "mantle" );
		else if ( movement.IsValid() && movement.GrappleAttached && !grounded )
			clip = OwnBodyClip( "grapple_dangle" );
		else if ( !grounded )
			clip = OwnBodyClip( velocity.z > 60f && _ownAirSeconds < 0.45f ? "jump" : "fall" );
		else if ( _ownLandHard && _ownSinceLanded < PlayerMotionTuning.Current.LandHardSeconds )
			clip = OwnBodyClip( "land_hard" );
		else if ( _ownSinceLanded < 0.4f )
			clip = OwnBodyClip( "land" );
		// a ground pickup bends the knees: the whole body while the pawn stands still (PlayerAnimation.Actions.cs)
		var actionBody = OwnActionBody( grounded, clip, velocity.WithZ( 0f ).Length / OwnModelUnitsPerMeter );
		if ( actionBody != 0 )
			clip = actionBody;
		model.Set( "body", clip );

		// hanging from the rope the body trails the way it travels and leans into the pump the moment a direction is held
		// (the pump is a small steady force, so the speed alone answers a key press seconds late - Mark 2026-12-10: "too
		// slow and not responsive AT ALL"); on the ground with the rope out the arm is up at the anchor
		var hanging = movement.IsValid() && movement.GrappleAttached;
		var leanWanted = Vector2.Zero;
		if ( hanging && !grounded )
		{
			var steer = movement.GrappleSteerWorldShown();
			var lean = velocity / (OwnModelUnitsPerMeter * OwnLeanFullSpeed) + steer * OwnLeanSteerShare;
			leanWanted = new Vector2( Vector3.Dot( lean, facing.Right ), Vector3.Dot( lean, facing.Forward ) );
		}
		// at most OwnDangleLeanCapDegrees of the clip's baked corner (a full corner was a 42 degree trunk lean)
		var leanCap = OwnDangleLeanCapDegrees / OwnDangleCornerDegrees;
		if ( leanWanted.Length > leanCap )
			leanWanted = leanWanted.Normal * leanCap;
		_ownLean = Vector2.Lerp( _ownLean, leanWanted, MathX.Clamp( frameDelta * OwnLeanRate, 0f, 1f ) );
		// the grapple's arm throw, else an action's upper-body clip (drop, reach, pickup, craft: PlayerAnimation.Actions.cs)
		// (the bola's spin is its own loop over the head while it is wound up: PlayerAnimation.Bola.cs)
		var actionUpper = OwnActionUpper( actionBody != 0 );
		model.Set( "upper", hanging && grounded && clip == 0 ? OwnUpperClip( "grapple_shoot" )
			: OwnBolaClipShown ? OwnUpperClip( "bola_spin" ) : actionUpper );

		// ---- the weapon set on the spine and arms
		var profile = ResolvePresentationMainHandProfile();
		var bow = (_bowProp.IsValid() && _bowProp.Enabled) || (combat.IsValid() && combat.IsBowAiming);
		var swinging = _swordCocked || _swordStrikeStarted;
		var guarding = combat.IsValid() && combat.IsGuardShown;
		var weapon = 0;
		if ( bow )
			weapon = 6;
		else if ( ResolveBolaProfile() is not null )
			weapon = 0;   // the bola is drawn from its own parts hanging from the hand (PlayerAnimation.Bola.cs), not its held model
		else if ( profile is not null && !string.IsNullOrEmpty( profile.HeldModel ) )
			weapon = PlayerStrikeBlade.WeaponSet( profile.WeaponClass, profile.HeldModel );
		else if ( swinging || guarding || IsCombatStanceShown || IsHitReactionActive )
			weapon = 5;   // bare hands: the fist set (its stunned pose shows a hit on an unarmed pawn too)
		// a melee weapon taken out or put away goes over the shoulder to the back (PlayerAnimation.Actions.cs)
		OwnTrackWeaponSwap( weapon is >= 1 and <= 4 ? profile?.HeldModel : null );
		// The wingsuit out stows the weapon (IsWingsuitOut): no weapon set, so the upper body is the glide clip's own and
		// both arms spread, and nothing in the grip. A weapon set here kept its carry pose on the trunk and arms over the
		// glide (the graph's weapon layer; only `loose` of the clip's arms showed through), so the drawn body held its
		// weapon in front while the wing's top edge, built from those elbows and shoulders, ran through the torso (Mark
		// 2026-12-22: "2 weapons in their hand while gliding ... that wingsuit thing ... still spawns inside my player").
		// The swap tracker above still sees the real weapon, so opening and closing the suit plays no stow / draw clip.
		var wingsuitOut = IsWingsuitOut();
		if ( wingsuitOut )
			weapon = 0;

		int pose = 0, attack = 0, upcoming = 0;
		var wind = 0f;
		var pickShown = false;
		if ( weapon == 6 )
		{
			if ( combat.IsValid() )
			{
				if ( _ownBowShots >= 0 && combat.BowShotCounter != _ownBowShots )
					_ownSinceBowShot = 0f;
				_ownBowShots = combat.BowShotCounter;
				// the draw and the release are side-on clips: they show exactly while the game holds the body side-on
				// (_bowStanceWanted, PlayerAnimation.Bow.cs); aiming without a draw keeps the forward aim
				if ( _bowStanceWanted )
				{
					pose = 2;
					wind = combat.IsBowCharging ? combat.BowDrawSynced : 1f;
				}
				else if ( combat.IsBowAiming )
				{
					pose = 1;
				}

				if ( _ownSinceBowShot < 0.35f )
					attack = 1;
			}
		}
		else if ( weapon != 0 && TryGetPickaxeStrikeShown( weapon, OwnWindLight, out var pickWind, out var pickStriking, out var pickHeavy, out var pickPlayhead ) )
		{
			// a pickaxe strike (ToolPickaxe): the overhead only, whatever side the mouse picked (PlayerAnimation.Pickaxe.cs)
			var pickIndex = (pickHeavy ? 4 : 1) + 2;
			pose = 5;
			wind = pickWind;
			if ( pickStriking )
				attack = pickIndex;
			else
				upcoming = pickIndex;
			_ownPickPlayhead = pickPlayhead;
			pickShown = pickStriking;
		}
		else if ( weapon != 0 )
		{
			// 0 left, 1 right, 2 overhead; a thrust has its own slots
			// only the dagger and the spear have thrust clips; for every other class the game's stab is the up attack
			var stab = _swordAttackType == MeleeAttackTypes.Stab && weapon is 2 or 3;
			var side = _swordAttackType == MeleeAttackTypes.Left ? 0 : _swordAttackType == MeleeAttackTypes.Right ? 1 : 2;
			if ( !swinging )
				_ownHeavy = false;
			else if ( combat.IsValid() && combat.HeavyHoldShown )
				_ownHeavy = true;
			if ( combat.IsValid() )
				combat.DrawnSwingHeavy = _ownHeavy;       // which strike path a machine that does not run the swing reads

			if ( swinging )
			{
				// The strike shows from the frame the host's release opens, not a frame later when this component's own
				// swing state has caught up with it (the cocked pose is the strike's first frame, so nothing jumps).
				var striking = _swordStrikeStarted || (_swordCocked && combat.IsValid() && combat.TryGetHostReleaseClock( _swordAttackType, out _ ));
				pose = stab ? 9 : 3 + side;
				// a held heavy morphed across the face stops up in front first (the set's swap_mid), then goes on to the new
				// side: a straight cross-fade of the two cocked poses read as the two attacks blended together (Mark 2026-12-10)
				if ( !striking && _cockViaMid && Time.NowDouble < _cockMidUntil )
					pose = OwnPoseSwapMid;
				wind = striking ? (_ownHeavy ? 1f : OwnWindLight) : OwnWindShare();
				var strikeIndex = stab ? 7 : (_ownHeavy ? 4 : 1) + side;
				if ( striking )
					attack = strikeIndex;
				else
					upcoming = strikeIndex;
			}
			// The stunned pose is the hit reaction (the stun) and only that: its window is broadcast to every peer and
			// expires on each (PlayerAnimation.HitReaction.cs), and the graph's pose cross-fade takes it in and back out.
			// It used to follow combat.IsStaggered - the 2 s slow spell AFTER the stun, known only to the host and the
			// owner - so the body froze in the stun for the whole stagger while the pawn could already swing again: the
			// host's swing ran (its slash ribbon showed) under a body held in the stunned pose (Mark 2026-12-16: "it just
			// sortof freezes for longer than it should and i can still attack in the middle of it"). A swing still in
			// flight wins, as on the engine body (ApplyHitReactionLocally): a punch never cuts one, and a melee stun has
			// already cancelled it on the host (HostTryStun).
			else if ( IsHitReactionActive )
			{
				pose = 2;
			}
			else if ( guarding )
			{
				pose = 6 + Math.Clamp( (int)combat.GetActiveBlockDirection(), 0, 2 );
			}
			else if ( IsCombatStanceShown )
			{
				pose = 1;
			}
		}

		// the F punch (shove) is a one-shot sequence on the engine body; here it is the left punch of the fist set, whatever
		// the right hand holds (the held model stays in the right fist)
		var held = weapon;
		// With the punch tell on (combat_punch) only the left arm punches, over whatever the body shows (PlayerAnimation.PunchArm.cs)
		if ( weapon != 6 && !wingsuitOut && !OwnPunchArmShown && IsPlayingCombatSequence( CombatRecoveryAnims.MeleePunchLeft ) )
		{
			weapon = 5;
			pose = 3;
			wind = 1f;
			attack = 1;
		}

		// a weapon that is only being carried rides the run: part of the legs' own arm swing and trunk shows through
		// (two hands on one shaft: only a little, or the off hand leaves it)
		var speed = velocity.WithZ( 0f ).Length / OwnModelUnitsPerMeter;
		var loose = weapon != 0 && pose == 0 && attack == 0 ? MathX.Clamp( speed / 3f, 0f, 1f ) * (weapon is 3 or 4 ? 0.2f : 0.55f) : 0f;
		// a standing fighter is planted: on guard, guarding, winding up and striking use the weapon set's own hips and legs
		// (the side-on stance, the step, the dropped weight, the turned hips); moving, crouched or in the air the legs stay
		// with the movement layer
		var plantedWanted = grounded && clip == 0 && weapon is not (0 or 6) && pose is (>= 1 and <= OwnPoseSwapMid) and not 2
			? (1f - MathX.Clamp( speed / 1.5f, 0f, 1f )) * (1f - _ownDuck)
			: 0f;
		_ownPlanted = MathX.Approach( _ownPlanted, plantedWanted, frameDelta * 7f );
		model.Set( "planted", _ownPlanted );
		_ownLoose = MathX.Approach( _ownLoose, loose, frameDelta * 4f );
		model.Set( "loose", _ownLoose );
		// the strike layer: in at once, eased out, and the clip it leaves keeps running to its end until it is gone
		// In at once: the strike clip starts on the wind-up's cocked frame, so there is nothing to blend, and a fade INTO a
		// 0.2 s strike mixes the cocked arm with the arm already halfway through the cut - the blade tumbled for three
		// frames and trailed the host's sweep by up to 44 u (blade_test, 2026-12-03). Out: eased.
		_ownStrike = attack != 0 ? 1f : MathX.Approach( _ownStrike, 0f, frameDelta / OwnStrikeOutSeconds );
		// A blocked swing's bounce (CombatBounce) keeps the strike fully shown while it kicks back; a new strike ends it.
		if ( attack != 0 )
			_ownBounceAt = double.NaN;
		else if ( CombatBounce.IsRunning( _ownBounceAt, Time.NowDouble ) && !_swordCocked && !IsHitReactionActive )
			_ownStrike = 1f;   // a new wind-up or a stun takes over at once; the strike then fades on the rebound frame
		if ( attack != 0 )
			_ownAttackShown = attack;
		else if ( _ownStrike <= 0f )
		{
			_ownAttackShown = 0;
			_ownBounceAt = double.NaN;
		}

		// The strike clip's playhead (the graph's `swing`): the clip does not play by itself, it is set from the clock the
		// host's hit path runs on, so the blade drawn is where the hit is (blade_test). Latched when a strike starts; it
		// keeps running through the follow-through while the layer eases out.
		var now = Time.NowDouble;
		var strikeKey = attack != 0 ? (weapon == 5 && held != 5 ? now : _swordStrikeAtSandbox) : double.NaN;
		if ( attack != 0 && (attack != _ownSwingAttack || weapon != _ownSwingSet || (strikeKey != _ownSwingKey && !_ownSwingPunch)) )
		{
			_ownSwingAttack = attack;
			_ownSwingSet = weapon;
			_ownSwingPunch = weapon == 5 && held != 5;
			_ownSwingKey = strikeKey;
			_ownSwingHeavy = attack is >= 4 and <= 6;
			_ownSwingType = attack == 7 ? MeleeAttackTypes.Stab : (byte)((attack - 1) % 3);
			// the host's own release time when this machine runs the swing; else when this machine showed the strike
			var hostAt = double.NaN;
			var onHost = !_ownSwingPunch && combat.IsValid() && combat.TryGetHostReleaseClock( _swordAttackType, out hostAt );
			_ownSwingStartAt = onHost && Math.Abs( hostAt - now ) < 0.25 ? hostAt
				: _ownSwingPunch ? now : Math.Min( now, _swordStrikeAtSandbox );
			_ownSwingTempo = _ownSwingPunch || !combat.IsValid() ? 1f : Math.Clamp( combat.ShownSwingTempo, 1f, 4f );
			_ownSwingRelease = _ownSwingPunch || !combat.IsValid() ? 0f
				: _ownSwingHeavy ? Math.Max( 0.04f, combat.GetMeleeWeaponTimings().HeavyActiveSeconds )
				: MeleeAttackPath.GetActiveDurationSeconds( combat );
		}
		else if ( attack == 0 )
		{
			_ownSwingAttack = 0;
		}

		var strikeSince = (float)(now - _ownSwingStartAt) / _ownSwingTempo;
		if ( !double.IsNaN( _ownBounceAt ) )
			strikeSince = CombatBounce.Playhead( _ownBounceAt, now, _ownBounceFrom );
		if ( _ownAttackShown != 0 && weapon != 6
		     && PlayerStrikeBlade.TryPlayhead( _ownSwingSet, _ownSwingHeavy, _ownSwingType,
			     strikeSince, _ownSwingRelease, out var playhead ) )
			model.Set( "swing", playhead );
		// a pickaxe strike runs on the pickaxe's own clock, not the melee swing's: its playhead, held while the layer eases out
		if ( pickShown )
			_ownPickLatched = true;
		else if ( attack != 0 || _ownAttackShown == 0 )
			_ownPickLatched = false;
		if ( _ownPickLatched )
			model.Set( "swing", _ownPickPlayhead );

		// a pose that is not a wind-up keeps the playhead where the fading wind-up clip was
		var windPose = weapon == 6 ? pose == 2 : pose is (>= 3 and <= 5) or 9;
		if ( windPose )
			_ownWindShown = wind;

		model.Set( "weapon", weapon );
		model.Set( "pose", pose );
		model.Set( "wind", _ownWindShown );
		// A strike the graph has only just selected shows its FIRST frame for one update, whatever `swing` says - a frame
		// late at the start of every release (blade_test: 4-9 u on a punch or a great club's overhead). So while the body
		// winds up, the strike that will fire is already selected and running at a weight nobody can see, its playhead
		// at zero; the release only has to raise the weight. (A heavy's clip takes over while the swing is held.)
		var warming = _ownAttackShown == 0 && upcoming != 0;
		if ( warming )
			model.Set( "swing", 0f );
		model.Set( "attack", warming ? upcoming : _ownAttackShown );
		// eased both ways (smoothstep): the fall has no corner at either end
		model.Set( "strike", warming ? OwnStrikeWarmWeight : _ownStrike * _ownStrike * (3f - 2f * _ownStrike) );

		// blade_test: the strike layer may not show while the host's swing is still held (charging, or a heavy cocked)
		if ( GameHacks.SwingPathWatch && combat.IsValid() && (combat.TestSwingCharging || combat.TestSwingHeavyHolding) )
			OwnStrikeWhileHeldPeak = Math.Max( OwnStrikeWhileHeldPeak, _ownStrike );

		_ownHeldWanted = held;
		_ownHeldProfile = profile;

		// the dangle clip's lean, eased down to OwnGrappleSwingLeanShare while a swing, strike, guard or the bow shows, so
		// the hips do not tip the swing (Mark 2026-12-22: "doesnt work with swinging sword at the same time")
		var stanceBusy = pose != 0 || attack != 0 || upcoming != 0 || _ownStrike > 0f || _ownPlanted > 0.01f;
		_ownLeanSwingQuiet = MathX.Approach( _ownLeanSwingQuiet, stanceBusy ? 1f : 0f, frameDelta / OwnGrappleSwingLeanSeconds );
		var quiet = _ownLeanSwingQuiet * _ownLeanSwingQuiet * (3f - 2f * _ownLeanSwingQuiet);
		var leanShown = _ownLean * (1f - (1f - OwnGrappleSwingLeanShare) * quiet);
		model.Set( "lean_x", leanShown.x );
		model.Set( "lean_y", leanShown.y );

		// the lean / bank / rope tilt of the whole drawn body (PlayerAnimation.OwnModelMotion.cs); never while a weapon pose,
		// strike, guard, the bow stance or draw shows, so the drawn blade stays on the host's path
		DriveOwnMotion( body, movement, velocity, grounded, stanceBusy, frameDelta );
	}

	void FeedOwnHeavyGlint()
	{
		var combat = ResolveCombat();
		// the heavy-ready glint rides the weapon this body holds, not the hidden engine body's (fed last, so it wins)
		if ( combat.IsValid() && combat.WantsHeavyFlashBlade && _ownHeldRenderer.IsValid() && _ownHeldRenderer.Model is { } heldModel )
		{
			var size = heldModel.Bounds.Size;
			var alongX = size.x > size.y && size.x > size.z;
			var rot = _ownHeld.WorldRotation;
			var axis = alongX ? rot.Forward : rot.Left;      // the butt is at the model's origin; it runs along +X or +Y
			var length = alongX ? size.x : size.y;
			var butt = _ownHeld.WorldPosition;
			combat.FeedHeavyFlashBlade( butt + axis * (length * 0.3f), butt + axis * length );
		}
	}

	/// <summary>Up the handle in a grip bone's own space.</summary>
	internal static readonly Vector3 OwnGripUp = new( 0f, 1f, 0f );
	/// <summary>The cutting edge in a grip bone's own space: the side the clips lead a cut with (create_player_anims.py
	/// `weapon_hand`: the grip's third axis is the edge, and a cut clip turns it into the blade's travel).</summary>
	internal static readonly Vector3 OwnGripEdge = new( 0f, 0f, 1f );

	/// <summary>blade_test: the most the strike layer showed while the host's swing was still held (0 = never), since the
	/// last <see cref="ResetOwnTiltPeaks"/>. Only kept while swing_path_watch is on.</summary>
	internal float OwnStrikeWhileHeldPeak { get; private set; }

	/// <summary>blade_test: where the held model's edge faces as drawn (world), and how one-sided / thick its head is
	/// (<see cref="HeldModelFit"/>). False with nothing in the grip.</summary>
	internal bool TryGetOwnEdgeWorld( out Vector3 edge, out float sidedness, out float thickness )
	{
		edge = default;
		sidedness = 0f;
		thickness = 1f;
		if ( !_ownHeld.IsValid() || !_ownHeldFit.Valid )
			return false;
		edge = _ownHeld.WorldRotation * _ownHeldFit.EdgeDir;
		sidedness = _ownHeldFit.EdgeSidedness;
		thickness = _ownHeldFit.HeadThickness;
		return true;
	}
	HeldModelFit _ownHeldFit;

	/// <summary>
	/// The blade this body draws, world space: the weapon in the grip (fist end and tip), or for the fist set the hand that
	/// throws the punch (wrist and just past the knuckles). What <c>blade_test</c> and <c>swing_path_watch</c> hold against
	/// the host's sweep, and what the trail / glint / deflect read. False while the body does not exist.
	/// </summary>
	internal bool TryGetOwnBladeWorld( out Vector3 fist, out Vector3 tip )
	{
		fist = tip = default;
		if ( !_ownModel.IsValid() )
			return false;

		if ( !_ownGripsValid )
			return false;

		// the grips and hands as last drawn, the swing's tilt included (PlayerAnimation.OwnModelTilt.cs)
		if ( _ownHeld.IsValid() && _ownHeldFit.Valid )
		{
			var grip = _ownHeldBone == "grip_l" ? _ownGripLWorld : _ownGripRWorld;
			var up = grip.Rotation * OwnGripUp;
			fist = grip.Position;
			tip = fist + up * Math.Max( 1f, _ownHeldFit.Length - PlayerStrikeBlade.GripUpUnits( _ownHeldBone == "grip_l" ? 6 : _ownHeldSet ) );
			return true;
		}

		var hand = _swordAttackType == MeleeAttackTypes.Left ? _ownHandLWorld : _ownHandRWorld;
		fist = hand.Position;
		tip = fist + hand.Rotation * OwnGripUp * PlayerStrikeBlade.FistBladeUnits;
		return true;
	}

	int _ownHeldSet;

	/// <summary>The held model on our own grip bone (HeldModelFit: butt down, head up the bone's +Y, gripped GripUpUnits above the butt).</summary>
	void PlaceOwnHeld( int weapon, EquipmentProfileData profile )
	{
		var path = weapon is 0 or 5 || profile is null ? null : profile.HeldModel;
		var bone = weapon == 6 ? "grip_l" : "grip_r";
		if ( path != _ownHeldModelPath || bone != _ownHeldBone )
		{
			_ownHeldModelPath = path;
			_ownHeldBone = bone;
			_ownHeldSet = weapon;
			_ownHeldFit = default;
			_ownSweepEveryFrame = 0.6f;
			if ( _ownHeld.IsValid() )
				_ownHeld.Destroy();
			_ownHeld = null;
			_ownHeldRenderer = null;
			if ( string.IsNullOrEmpty( path ) )
				return;

			var grip = _ownModel.GetBoneObject( _ownModel.Model.Bones.GetBone( bone ) );
			if ( !grip.IsValid() )
				return;

			var gripUp = PlayerStrikeBlade.GripUpUnits( weapon );
			_ownHeld = Scene.CreateObject();
			_ownHeld.Name = "OwnModelHeld";
			_ownHeld.NetworkMode = NetworkMode.Never;
			_ownHeld.SetParent( grip );
			_ownHeldRenderer = _ownHeld.Components.Create<ModelRenderer>();
			_ownHeldRenderer.Model = Model.Load( path );
			// The grip bone runs up the handle along +Y. The model's own butt, head direction and length are MEASURED
			// (HeldModelFit, the same fit the hit path's blade length comes from), so a model that runs along another axis,
			// is centred on its bounds or points the other way is still held butt-down with its head up the bone, gripped
			// GripUpUnits above the butt: the drawn tip is the tip the host sweeps (PlayerStrikeBlade.TryBladeUnits).
			_ownHeldFit = HeldModelFit.FromModel( _ownHeldRenderer.Model );
			if ( _ownHeldFit.Valid )
			{
				// ... and turned about the handle so its edge is on the side the clips cut with: head up the bone, the bit
				// leading the swing. (Head-up alone left the turn about the handle to how each model happened to be
				// exported: the reforged axe was swung back first, Mark 2026-12-04.)
				var rot = Rotation.LookAt( OwnGripUp, OwnGripEdge ) * Rotation.LookAt( _ownHeldFit.HeadDir, _ownHeldFit.EdgeDir ).Inverse;
				_ownHeld.LocalRotation = rot;
				_ownHeld.LocalPosition = OwnGripUp * -gripUp - rot * _ownHeldFit.ButtPoint;
			}
			else
			{
				_ownHeld.LocalRotation = Rotation.Identity;
				_ownHeld.LocalPosition = OwnGripUp * -gripUp;
			}

			_ownHeldLocalRotation = _ownHeld.LocalRotation;
			_ownHeldLocalPosition = _ownHeld.LocalPosition;
		}
	}

	/// <summary>
	/// Every peer, the cut on contact of a blocked / chambered swing (<see cref="CutMeleeStrikeOnContact"/>): the drawn blade
	/// bounces back off the guard from where it is now (<see cref="CombatBounce"/>, Mark 2026-12-27). A punch or a strike the
	/// model is not showing has nothing to bounce.
	/// </summary>
	void BeginOwnStrikeBounce()
	{
		if ( !GameHacks.CombatFeelOn( CombatFeelPart.BlockBounce ) || _ownAttackShown == 0 || _ownSwingPunch )
			return;

		_ownBounceAt = Time.NowDouble;
		_ownBounceFrom = Math.Max( 0f, (float)(Time.NowDouble - _ownSwingStartAt) / Math.Max( 1f, _ownSwingTempo ) );
	}

	/// <summary>
	/// The hit stop (<see cref="CombatHitStop"/>, Mark 2026-12-27): while this pawn is frozen the model's animation rate is 0
	/// and the strike's clock (and a bounce's) is pushed on by the frame, so the blade holds where it struck; the rate this
	/// set is put back after (unless something else changed it meanwhile).
	/// </summary>
	void TickOwnHitStop( SkinnedModelRenderer model, float frameDelta )
	{
		var frozen = GameHacks.CombatFeelOn( CombatFeelPart.HitStop ) && CombatHitStop.IsFrozen( GameObject );
		if ( frozen )
		{
			if ( !_ownHitStopSet )
			{
				_ownHitStopSet = true;
				_ownRateBeforeHitStop = model.PlaybackRate > 1e-3f ? model.PlaybackRate : 1f;
				model.PlaybackRate = 0f;
			}

			_ownSwingStartAt += frameDelta;
			if ( !double.IsNaN( _ownBounceAt ) )
				_ownBounceAt += frameDelta;
			return;
		}

		if ( !_ownHitStopSet )
			return;

		_ownHitStopSet = false;
		if ( model.PlaybackRate <= 1e-3f )
			model.PlaybackRate = _ownRateBeforeHitStop;
	}
}
