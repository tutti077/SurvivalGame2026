using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The blue jay's body, on every peer (Mark 2026-12-16: "Can you fix the jay model? Looks really rudimentary. I also want it
/// to fly away when i get within range"). The jay is eight rigid parts from <c>Tools/entity_models/create_bluejay.py</c>
/// (body, legs, head, tail, two-piece wings) instead of a rigged mesh with clips, so this component poses them from the
/// brain's synced <see cref="AnimalBrain.AnimState"/> and the bird's own measured ground speed:
/// <list type="bullet">
/// <item>on the ground the wings stay folded on the back; walking is a run of little hops, standing still it looks round
/// in quick head snaps with a cocked head, hops in place now and then and flicks its tail; grazing it pecks the ground;</item>
/// <item>standing about it preens now and then (Mark 2026-12-24: "animate the bird to do the thing it does when it picks
/// its feathers"): the head swings back onto one shoulder, the wing on that side lifts off the flank, the beak works along
/// the feathers, then the bird fluffs up and shakes itself out;</item>
/// <item>taking off (<see cref="AnimalBrain.AnimStateFlyAway"/>) it crouches, springs, throws the wings open and beats hard,
/// then flaps with short glides, legs tucked back, and shrinks away over the last half second before the host removes it.</item>
/// </list>
/// Purely presentation: nothing here is synced or host-only (the host moves the root, <see cref="AnimalBrain"/>), and the
/// random head turns and pecks differ between peers. The parts' pivots are the prefab's authored local positions.
/// </summary>
[Title( "Animal Bird Animator" )]
public sealed class AnimalBirdAnimator : Component
{
	[Property] public AnimalBrain Brain { get; set; }
	/// <summary>Holder of every part (carries the bird's size): hops, crouches, leans and shrinks away.</summary>
	[Property] public GameObject Body { get; set; }
	[Property] public GameObject Head { get; set; }
	[Property] public GameObject Tail { get; set; }
	[Property] public GameObject Legs { get; set; }
	[Property] public GameObject WingInnerLeft { get; set; }
	/// <summary>Child of <see cref="WingInnerLeft"/>, placed at the wrist.</summary>
	[Property] public GameObject WingOuterLeft { get; set; }
	[Property] public GameObject WingInnerRight { get; set; }
	[Property] public GameObject WingOuterRight { get; set; }

	[Property, Group( "Ground" )] public float HopHeight { get; set; } = 6f;
	[Property, Group( "Ground" )] public float HopSeconds { get; set; } = 0.26f;
	[Property, Group( "Ground" )] public float PeckDegrees { get; set; } = 62f;
	[Property, Group( "Ground" )] public float HeadTurnDegrees { get; set; } = 75f;

	/// <summary>Seconds between preening bouts while it stands about (random in this range).</summary>
	[Property, Group( "Preen" )] public Vector2 PreenEverySeconds { get; set; } = new( 8f, 20f );
	[Property, Group( "Preen" )] public float PreenSeconds { get; set; } = 2.8f;
	/// <summary>Head turned back to the shoulder; same numbers as PREEN_YAW / PREEN_PITCH / PREEN_WING_LIFT in create_bluejay.py.</summary>
	[Property, Group( "Preen" )] public float PreenYawDegrees { get; set; } = 150f;
	[Property, Group( "Preen" )] public float PreenPitchDegrees { get; set; } = 18f;
	[Property, Group( "Preen" )] public float PreenWingLiftDegrees { get; set; } = 16f;

	[Property, Group( "Flight" )] public float FlapsPerSecond { get; set; } = 6f;
	[Property, Group( "Flight" )] public float FlapDegrees { get; set; } = 52f;
	[Property, Group( "Flight" )] public float TakeoffFlapsPerSecond { get; set; } = 9f;
	[Property, Group( "Flight" )] public float LegTuckDegrees { get; set; } = 80f;

	/// <summary>Past this distance from the camera the parts are left as they are (a still, folded bird).</summary>
	[Property] public float AnimateRange { get; set; } = 4000f;

	// Folded wings, left side, in the body frame: +x of a wing part is its leading edge, +z its upper side, +y its span.
	// Folded, the inner wing lies on the upper flank (upper side out and up, span back, leading edge down) and the outer
	// wing (primaries) lies back over the top of the tail. Same numbers as FOLD_INNER / FOLD_OUTER in create_bluejay.py.
	static readonly Rotation FoldInnerLeft = Rotation.LookAt( new Vector3( 0.05f, 0.60f, -0.80f ).Normal, new Vector3( 0f, 0.80f, 0.60f ).Normal );
	static readonly Rotation FoldOuterLeft = Rotation.LookAt( new Vector3( 0.05f, 0.80f, -0.60f ).Normal, new Vector3( -0.05f, 0.60f, 0.80f ).Normal );

	const float CrouchSeconds = 0.12f;
	const float SpringSeconds = 0.22f;
	const float TakeoffBeatSeconds = 1.1f;
	const float FlapRunSeconds = 1.5f;
	const float GlideSeconds = 0.55f;
	const float ShrinkSeconds = 0.5f;

	Vector3 _bodyRestPos;
	Rotation _bodyRestRot;
	Vector3 _bodyRestScale;
	bool _rested;

	Vector3 _prevPos;
	float _speed;
	byte _lastState = 255;
	double _flightStartedAt = -1d;
	float _flyAwaySeconds = 7f;

	float _spread;
	float _flapPhase;
	float _legTuck;

	// Ground behaviour clocks (local, per peer).
	double _nextLookAt;
	Rotation _headTarget = Rotation.Identity;
	double _nextPeckAt;
	double _peckStartedAt = -10d;
	double _nextIdleHopAt;
	double _hopStartedAt = -10d;
	double _nextTailFlickAt;
	double _tailFlickStartedAt = -10d;
	double _nextPreenAt;
	double _preenStartedAt = -100d;
	float _preenSide = 1f;

	protected override void OnStart()
	{
		Brain ??= Components.Get<AnimalBrain>( FindMode.EverythingInSelfAndAncestors );
		CaptureRest();
		_prevPos = WorldPosition;
		if ( Brain is not null )
			_flyAwaySeconds = AnimalBehaviorCatalog.Resolve( Brain.Species ).FlyAwaySeconds;

		var now = Time.NowDouble;
		_nextLookAt = now + Sandbox.Game.Random.Float( 0.2f, 1f );
		_nextPeckAt = now + Sandbox.Game.Random.Float( 0.3f, 1f );
		_nextIdleHopAt = now + Sandbox.Game.Random.Float( 2f, 6f );
		_nextTailFlickAt = now + Sandbox.Game.Random.Float( 1.5f, 5f );
		_nextPreenAt = now + Sandbox.Game.Random.Float( PreenEverySeconds.x * 0.5f, PreenEverySeconds.y );
	}

	void CaptureRest()
	{
		if ( _rested || Body is null || !Body.IsValid() )
			return;
		_rested = true;
		_bodyRestPos = Body.LocalPosition;
		_bodyRestRot = Body.LocalRotation;
		_bodyRestScale = Body.LocalScale;
	}

	protected override void OnUpdate()
	{
		var dt = Math.Clamp( Time.Delta, 0f, 0.1f );
		if ( dt <= 0f || Brain is null || !Brain.IsValid() || !_rested )
			return;
		// Dead (the body now lies a minute, CorpseSystem): the parts hold the pose they died in.
		if ( Brain.Vitals is { IsDead: true } )
			return;

		// Ground speed of the whole bird (the host moves the root; peers see the synced transform).
		var planar = (WorldPosition - _prevPos).WithZ( 0f ).Length / dt;
		_prevPos = WorldPosition;
		_speed = MathX.Lerp( _speed, planar, 1f - MathF.Exp( -dt * 8f ) );

		var state = Brain.AnimState;
		var now = Time.NowDouble;
		if ( state != _lastState )
		{
			if ( state == AnimalBrain.AnimStateFlyAway )
				_flightStartedAt = now;
			_lastState = state;
		}

		var camera = Scene.Camera;
		if ( camera is not null && camera.IsValid() && (camera.WorldPosition - WorldPosition).LengthSquared > AnimateRange * AnimateRange )
			return;

		if ( state == AnimalBrain.AnimStateFlyAway && _flightStartedAt >= 0d )
			TickFlight( (float)(now - _flightStartedAt), dt );
		else
			TickGround( (AnimalAiState)state, now, dt );
	}

	// ------------------------------------------------------------------ ground

	void TickGround( AnimalAiState state, double now, float dt )
	{
		_spread = _spread.Approach( 0f, dt * 4f );
		_legTuck = _legTuck.Approach( 0f, dt * 300f );

		var grazing = state is AnimalAiState.Graze or AnimalAiState.Eating;
		var moving = _speed > 8f;

		// Preening: only while it stands about calmly; anything else (moving, grazing, alarm) breaks it off.
		var calm = !moving && !grazing && state is AnimalAiState.Idle or AnimalAiState.Wander;
		if ( calm && now >= _nextPreenAt && now - _preenStartedAt > PreenSeconds )
		{
			_preenStartedAt = now;
			_preenSide = Sandbox.Game.Random.Float( 0f, 1f ) < 0.5f ? 1f : -1f;
			_nextPreenAt = now + PreenSeconds + Sandbox.Game.Random.Float( PreenEverySeconds.x, PreenEverySeconds.y );
		}

		var preenT = (float)(now - _preenStartedAt);
		if ( !calm && preenT < PreenSeconds )
		{
			_preenStartedAt = -100d;
			preenT = 999f;
		}

		if ( preenT < PreenSeconds )
		{
			TickPreen( preenT, dt );
			return;
		}

		// Hops: a steady run of them while it moves, one now and then while it stands.
		if ( moving && now - _hopStartedAt >= HopSeconds )
			_hopStartedAt = now;
		else if ( !moving && !grazing && now >= _nextIdleHopAt )
		{
			_hopStartedAt = now;
			_nextIdleHopAt = now + Sandbox.Game.Random.Float( 3f, 8f );
		}

		var hopT = (float)((now - _hopStartedAt) / HopSeconds);
		var hop = hopT is >= 0f and < 1f ? HopHeight * 4f * hopT * (1f - hopT) : 0f;

		// Head: pecks while grazing, quick look-round snaps (with a cocked head) otherwise.
		var lean = 0f;
		Rotation head;
		if ( grazing )
		{
			if ( now >= _nextPeckAt )
			{
				_peckStartedAt = now;
				_nextPeckAt = now + Sandbox.Game.Random.Float( 0.45f, 1.3f );
				_headTarget = Rotation.FromAxis( Vector3.Up, Sandbox.Game.Random.Float( -20f, 20f ) );
			}

			var p = (float)(now - _peckStartedAt);
			var peck = p < 0.08f ? p / 0.08f : p < 0.16f ? 1f : p < 0.30f ? 1f - (p - 0.16f) / 0.14f : 0f;
			head = _headTarget * Rotation.FromAxis( Vector3.Left, PeckDegrees * peck );
			lean = 14f * peck;
		}
		else
		{
			if ( now >= _nextLookAt )
			{
				_nextLookAt = now + Sandbox.Game.Random.Float( 0.35f, 1.5f );
				var yaw = moving ? Sandbox.Game.Random.Float( -20f, 20f ) : Sandbox.Game.Random.Float( -HeadTurnDegrees, HeadTurnDegrees );
				_headTarget = Rotation.FromAxis( Vector3.Up, yaw ) * Rotation.FromAxis( Vector3.Forward, Sandbox.Game.Random.Float( -18f, 18f ) );
			}

			head = _headTarget;
		}

		// Birds snap the head round rather than turn it.
		if ( Head.IsValid() )
			Head.LocalRotation = Rotation.Slerp( Head.LocalRotation, head, 1f - MathF.Exp( -dt * 28f ) );

		// Tail: a flick up every few seconds, and a little bob with each hop.
		if ( now >= _nextTailFlickAt )
		{
			_tailFlickStartedAt = now;
			_nextTailFlickAt = now + Sandbox.Game.Random.Float( 2f, 6f );
		}

		var f = (float)(now - _tailFlickStartedAt);
		var flick = f < 0.06f ? f / 0.06f : f < 0.32f ? 1f - (f - 0.06f) / 0.26f : 0f;
		if ( Tail.IsValid() )
			Tail.LocalRotation = Rotation.FromAxis( Vector3.Left, 24f * flick + hop * 1.2f );

		PoseBody( Vector3.Up * hop, Rotation.FromAxis( Vector3.Left, lean ), 1f );
		PoseLegs();
		PoseWings( 0f, 0f, 0f );
	}

	/// <summary>One preening bout, t seconds in: head swings back onto the shoulder, the beak works along the lifted wing
	/// with quick nibbles, then it fluffs up and shakes itself out and looks forward again.</summary>
	void TickPreen( float t, float dt )
	{
		var len = PreenSeconds;
		var shakeAt = len - 0.55f;
		var inT = Math.Clamp( t / 0.25f, 0f, 1f );
		var outT = Math.Clamp( (t - shakeAt) / 0.2f, 0f, 1f );
		var at = inT * (1f - outT);                       // 1 while the head is back on the shoulder

		// Work from the shoulder back along the wing, nibbling.
		var along = Math.Clamp( (t - 0.25f) / MathF.Max( 0.1f, shakeAt - 0.25f ), 0f, 1f );
		var nibble = MathF.Sin( t * MathF.Tau * 9f ) * 6f + MathF.Sin( t * MathF.Tau * 3.3f ) * 3f;
		var yaw = (PreenYawDegrees - 10f + 22f * along) * at * _preenSide;
		var pitch = (PreenPitchDegrees + 8f * along + nibble) * at;
		var head = Rotation.FromAxis( Vector3.Up, yaw ) * Rotation.FromAxis( Vector3.Left, pitch );
		if ( Head.IsValid() )
			Head.LocalRotation = Rotation.Slerp( Head.LocalRotation, head, 1f - MathF.Exp( -dt * 22f ) );

		// The shake: fluffed up a touch, a fast side to side roll, the tail fanning with it.
		var s = t - shakeAt;
		var shake = s is > 0.1f and < 0.45f ? MathF.Sin( (s - 0.1f) * MathF.Tau * 9f ) * (1f - (s - 0.1f) / 0.35f) : 0f;
		var fluff = s > 0f ? MathF.Sin( MathF.Min( 1f, s / 0.5f ) * MathF.PI ) : 0f;
		if ( Tail.IsValid() )
			Tail.LocalRotation = Rotation.FromAxis( Vector3.Left, 10f * at + 14f * MathF.Abs( shake ) ) * Rotation.FromAxis( Vector3.Up, 8f * shake );

		PoseBody( Vector3.Zero, Rotation.FromAxis( Vector3.Forward, 12f * shake - 5f * at * _preenSide ), 1f + 0.05f * fluff );
		PoseLegs();
		var lift = PreenWingLiftDegrees * at * (1f + 0.15f * MathF.Sin( t * MathF.Tau * 4.5f ));
		PoseWings( 0f, 0f, 0f, _preenSide > 0f ? lift : 0f, _preenSide < 0f ? lift : 0f );
	}

	// ------------------------------------------------------------------ flight

	void TickFlight( float t, float dt )
	{
		// Crouch, then spring: the host lifts the root in a short hop at the same moment (AnimalBrain.TickFlyAway).
		var crouch = t < CrouchSeconds ? -3f * (t / CrouchSeconds) : t < CrouchSeconds + 0.08f ? -3f * (1f - (t - CrouchSeconds) / 0.08f) : 0f;

		_spread = _spread.Approach( t >= CrouchSeconds * 0.5f ? 1f : 0f, dt * 9f );
		_legTuck = _legTuck.Approach( t > SpringSeconds ? LegTuckDegrees : 0f, dt * 260f );

		// Hard beats off the ground, then steady flapping broken by short glides.
		var gliding = false;
		var freq = t < TakeoffBeatSeconds ? TakeoffFlapsPerSecond : FlapsPerSecond;
		if ( t >= TakeoffBeatSeconds )
		{
			var cycle = (t - TakeoffBeatSeconds) % (FlapRunSeconds + GlideSeconds);
			gliding = cycle > FlapRunSeconds;
		}

		float inner, outer, sweep;
		if ( gliding )
		{
			// Ease the beat out to the top of the stroke's middle, then hold the wings out in a shallow V.
			_flapPhase = 0f;
			inner = 8f;
			outer = 4f;
			sweep = 4f;
		}
		else
		{
			_flapPhase = (_flapPhase + dt * freq * MathF.Tau) % MathF.Tau;
			var amp = t < TakeoffBeatSeconds ? FlapDegrees * 1.15f : FlapDegrees;
			var s = MathF.Sin( _flapPhase );
			inner = 10f + amp * s;
			// The hand trails the arm, and folds back a little on the upstroke.
			outer = inner + amp * 0.35f * MathF.Sin( _flapPhase - 0.9f );
			sweep = 24f * MathF.Max( 0f, MathF.Cos( _flapPhase ) );
		}

		if ( Head.IsValid() )
			Head.LocalRotation = Rotation.Slerp( Head.LocalRotation, Rotation.Identity, 1f - MathF.Exp( -dt * 12f ) );
		if ( Tail.IsValid() )
			Tail.LocalRotation = Rotation.Slerp( Tail.LocalRotation, Rotation.FromAxis( Vector3.Left, gliding ? 4f : -6f ), 1f - MathF.Exp( -dt * 8f ) );

		// Gone over the last half second, as the host removes the bird.
		var shrink = Math.Clamp( (_flyAwaySeconds - t) / ShrinkSeconds, 0f, 1f );
		PoseBody( Vector3.Up * crouch, Rotation.Identity, shrink );
		PoseLegs();
		PoseWings( inner, outer, sweep );
	}

	// ------------------------------------------------------------------ parts

	void PoseBody( Vector3 offset, Rotation lean, float scale )
	{
		if ( !Body.IsValid() )
			return;
		Body.LocalPosition = _bodyRestPos + offset;
		Body.LocalRotation = _bodyRestRot * lean;
		Body.LocalScale = _bodyRestScale * MathF.Max( 0.001f, scale );
	}

	void PoseLegs()
	{
		if ( Legs.IsValid() )
			Legs.LocalRotation = Rotation.FromAxis( Vector3.Left, _legTuck );
	}

	/// <param name="innerDeg">Arm raised above level (spread pose), degrees.</param>
	/// <param name="outerDeg">Hand raised above level, degrees.</param>
	/// <param name="sweepDeg">Hand swept back about the wrist, degrees.</param>
	/// <param name="liftLeftDeg">Folded left wing lifted off the flank about the body's forward axis (preening), degrees.</param>
	/// <param name="liftRightDeg">The same for the right wing.</param>
	void PoseWings( float innerDeg, float outerDeg, float sweepDeg, float liftLeftDeg = 0f, float liftRightDeg = 0f )
	{
		var spreadInner = Rotation.FromAxis( Vector3.Forward, innerDeg );
		var spreadOuter = Rotation.FromAxis( Vector3.Forward, outerDeg ) * Rotation.FromAxis( Vector3.Up, sweepDeg );
		var innerL = Rotation.Slerp( FoldInnerLeft, spreadInner, _spread );
		var outerL = Rotation.Slerp( FoldOuterLeft, spreadOuter, _spread );

		var liftL = Rotation.FromAxis( Vector3.Forward, liftLeftDeg );
		var liftR = Rotation.FromAxis( Vector3.Forward, liftRightDeg );
		ApplyWing( WingInnerLeft, WingOuterLeft, liftL * innerL, liftL * outerL );
		ApplyWing( WingInnerRight, WingOuterRight, Mirror( liftR * innerL ), Mirror( liftR * outerL ) );
	}

	/// <summary>Both rotations are in the body frame; the outer part is the inner part's child.</summary>
	static void ApplyWing( GameObject inner, GameObject outer, Rotation innerBody, Rotation outerBody )
	{
		if ( inner.IsValid() )
			inner.LocalRotation = innerBody;
		if ( outer.IsValid() )
			outer.LocalRotation = innerBody.Inverse * outerBody;
	}

	/// <summary>The left side's rotation reflected across the body's centre plane (the right parts are mirror copies).</summary>
	static Rotation Mirror( Rotation r ) => new Rotation( -r.x, r.y, -r.z, r.w );
}
