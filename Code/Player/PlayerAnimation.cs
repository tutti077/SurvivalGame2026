using System;
using Sandbox;
using Sandbox.Citizen;

namespace Survival;

/// <summary>
/// Single owner for pawn citizen animation: hold poses, attack triggers, demo props.
/// Combat / equipment request intents; this component applies animgraph + presentation.
/// </summary>
[Title( "Player Animation" )]
public sealed partial class PlayerAnimation : Component
{
	public enum HoldPose : byte
	{
		None = 0,
		/// <summary>Citizen <c>holdtype=melee_weapons</c> (2H idle + attack graph).</summary>
		MeleeTwoHand = 1,
		/// <summary>Citizen <c>holdtype=HoldItem</c>, right hand (torch). See <c>PlayerAnimation.HeldLight.cs</c>.</summary>
		HoldItemRight = 2,
	}

	static readonly string[] DemoStickRightBoneCandidates =
	{
		"hold_R",
		"hand_R",
		"hold_r",
		"hand_r",
		"RightHand",
	};

	static readonly string[] DemoStickLeftBoneCandidates =
	{
		"hold_L",
		"hand_L",
		"hold_l",
		"hand_l",
		"LeftHand",
	};

	const string DemoStickModelPath = "models/dev/box.vmdl";

	[Property, Group( "Animation" ), Title( "Play melee swing animation" )]
	public bool PlayMeleeSwingAnimation { get; set; } = true;

	/// <summary>
	/// Owner's screen only, third person: the local model + held props fade out while the pawn's body covers
	/// more of the screen than <see cref="HideBodyScreenCoverageStart"/> (fully gone at
	/// <see cref="HideBodyScreenCoverageFull"/>) — the camera squeezed in under the model on a look-up, or
	/// pushed into it by a wall. Coverage is the screen share of a tapered body hull around the collider axis.
	/// Other peers see the pawn unchanged (the dither attribute and RenderType are not networked).
	/// </summary>
	[Property, Group( "Animation" ), Title( "Fade body when it blocks the screen" )]
	public bool HideBodyWhenBlockingScreen { get; set; } = true;

	/// <summary>Share of the screen (0–1) the body's rect must drop under before a hidden body shows again.
	/// 0.35 / 0.55 are testscene1's tuned values: main.scene still had 0.18 / 0.3, and at the closest zoom (48, 0.8.3970) the
	/// body covers about 0.27 of a 60 degree view, so it sat 3/4 faded for good - "a translucent player model ... i can see
	/// the grass through my player" (Mark playtest notes 2026-12-28).</summary>
	[Property, Group( "Animation" ), Title( "Body shows again under screen share (0–1)" ), Range( 0.05f, 1f ), Step( 0.01f )]
	public float HideBodyScreenCoverageStart { get; set; } = 0.35f;

	/// <summary>Share of the screen (0–1) at which the body hides (shadow only).</summary>
	[Property, Group( "Animation" ), Title( "Body hides at screen share (0–1)" ), Range( 0.05f, 1f ), Step( 0.01f )]
	public float HideBodyScreenCoverageFull { get; set; } = 0.55f;

	/// <summary>How long the hide / show takes: a screen-door dither (pixel_lit <c>TreeFade</c>), opaque the whole time.</summary>
	[Property, Group( "Animation" ), Title( "Body fade duration (s)" ), Range( 0.1f, 3f ), Step( 0.1f )]
	public float HideBodyFadeSeconds { get; set; } = 0.3f;

	/// <summary>0 = fully visible, 1 = fully hidden; eased toward the look-up state each frame.</summary>
	float _lookUpHideFade01;
	bool _lookUpHideApplied;
	/// <summary>Hysteresis state of the hide: true from the moment the body passes Full until it drops under Start.</summary>
	bool _lookUpHideWanted;

	[Property, Group( "Melee demo stick" ), Title( "Show demo stick" )]
	public bool ShowMeleeDemoStick { get; set; } = true;

	/// <summary>The sword sits in the right hand only, rigid on <c>hold_R</c> (its up axis is the blade). Off = the old two-hand fit between both hands.</summary>
	[Property, Group( "Melee demo stick" ), Title( "One-handed grip (right hand)" )]
	public bool MeleeOneHandedGrip { get; set; } = true;

	[Property, Group( "Melee demo stick" ), Title( "Length (m)" ), Range( 0.4f, 2.5f ), Step( 0.01f )]
	public float MeleeDemoStickLengthMeters { get; set; } = 1.26f;

	[Property, Group( "Melee demo stick" ), Title( "Thickness (m)" ), Range( 0.02f, 0.2f ), Step( 0.005f )]
	public float MeleeDemoStickThicknessMeters { get; set; } = 0.045f;

	/// <summary>
	/// Where along the blade the hands sit: 0 = hilt (bottom / rear of long axis), 0.5 = middle.
	/// </summary>
	[Property, Group( "Melee demo stick" ), Title( "Grip along length (0=hilt)" ), Range( 0f, 1f ), Step( 0.01f )]
	public float MeleeDemoStickGripAlongLength { get; set; } = 0f;

	/// <summary>Fine-tune after hilt snap (applied in stick local space).</summary>
	[Property, Group( "Melee demo stick" ), Title( "Local offset (m)" )]
	public Vector3 MeleeDemoStickLocalOffset { get; set; } = Vector3.Zero;

	[Property, Group( "Melee demo stick" ), Title( "Local angles" )]
	public Angles MeleeDemoStickLocalAngles { get; set; } = Angles.Zero;

	[Property, Group( "Melee demo stick" ), Title( "Tint" )]
	public Color MeleeDemoStickTint { get; set; } = new( 0.72f, 0.72f, 0.78f, 1f );

	CitizenAnimationHelper _animHelper;
	SkinnedModelRenderer _bodyRenderer;
	bool _targetsResolved;

	HoldPose _appliedHoldPose = HoldPose.None;

	/// <summary>
	/// Host→all peers presentation of hold pose. Inventory/equipment stays owner-private;
	/// remotes drive stick + animgraph from this instead of empty MainHand slots.
	/// </summary>
	[Sync( SyncFlags.FromHost )]
	public byte NetworkedHoldPose { get; set; }

	/// <summary>
	/// Host increments on each accepted melee swing; non-host peers play the anim when this changes.
	/// More reliable than Broadcast for host-owned pawns (presentation, not authority).
	/// </summary>
	[Sync( SyncFlags.FromHost )]
	public int NetworkedSwingCounter { get; set; }

	[Sync( SyncFlags.FromHost )]
	public byte NetworkedSwingAttackType { get; set; }

	/// <summary>Host windup left before the strike when the swing was accepted — remotes hold the snap frame this long.</summary>
	[Sync( SyncFlags.FromHost )]
	public float NetworkedSwingWindupRemainingSeconds { get; set; }

	int _lastAppliedSwingCounter;
	byte _deferredSwingAnimType;
	float _deferredSwingAnimWindupRemaining;
	bool _deferSwingAnimBroadcast;
	internal static bool s_anyDeferredSwingAnim;

	/// <summary>Sandbox time until the strike clip (cocked → strike → rest) is finished.</summary>
	double _meleeAttackAnimBusyUntilSandbox;

	const string DemoStickObjectName = "melee_demo_stick";

	GameObject _meleeDemoStick;

	/// <summary>anim_test: the held sword object and the human body renderer it measures.</summary>
	internal GameObject MeleeHeldPropForTests => _meleeDemoStick;
	internal SkinnedModelRenderer BodyRendererForTests => ResolveBody();
	ModelRenderer _meleeDemoStickRenderer;
	float _demoStickMeshHalfExtentX = 0.5f;
	/// <summary>Model the current stick was built from (profile <c>heldModel</c> or the dev box), so an item swap rebuilds it.</summary>
	string _demoStickBuiltModelPath = string.Empty;
	/// <summary>True when the stick is a real weapon model: shown at its own scale, untinted, fitted by <see cref="HeldModelFit"/>.</summary>
	bool _demoStickIsHeldModel;
	HeldModelFit _demoStickFit;

	PlayerEquippedItem _equippedItem;
	PlayerCombat _combat;

	protected override void OnStart()
	{
		base.OnStart();
		_equippedItem = Components.Get<PlayerEquippedItem>();
		EnsureAnimTargets();
		ClearStuckNegativeBodyScale();
		// Don't replay a pre-join swing when Sync arrives with a non-zero counter.
		_lastAppliedSwingCounter = NetworkedSwingCounter;
	}

	protected override void OnUpdate()
	{
		if ( !GameObject.IsValid() )
			return;

		EnsureAnimTargets();
		TickEmoteWheel();     // hold H, let go on an emote (PlayerAnimation.Emotes.cs); before the ragdoll return so an open wheel always closes
		// A limp body: every pose pass stands down (PlayerAnimation.Ragdoll.cs).
		if ( IsRagdolled )
		{
			TickRagdollPresentation( fromUpdate: true );
			return;
		}

		TickSyncedSwingPresentation();
		TickHitReactionPose();
		TickLedgeMantlePose();
		TickAcrobaticShotPose();
		TickPunchPoseExit();
		TickHoldPose();
		TickSeatedPose();
		TickMeleeSwing();
		TickWornClothing();
		TickWornModels();
		TickLookUpBodyHide();
		TickBowStanceState();
		TickCombatFacingPresentation( advance: true );
		TickLookAimLimits( advance: true );
		TickWingsuitPose();
		TickBedPose();
		TickCarriedPose();   // a carried downed player lies over the carrier's shoulders (PlayerAnimation.Downed.cs)
		PreBonesOwnModel();   // last: the player model's graph parameters for THIS frame's bones (PlayerAnimation.OwnModel.cs)
	}

	bool _combatFacingApplied;
	float _combatFacingYaw;

	/// <summary>Instantly drop the combat-facing override/linger — a movement mode (wingsuit) owns the root now.</summary>
	public void ReleaseCombatFacingOverride()
	{
		if ( !_combatFacingApplied )
			return;

		_combatFacingApplied = false;
		var body = ResolveBody();
		if ( body is not null && body.IsValid() && body.GameObject != GameObject )
			body.GameObject.LocalRotation = Rotation.Identity;
	}

	/// <summary>
	/// Presentation-only combat facing: rotates the RENDERER child (never the physics root — the
	/// controller and rigidbody interpolation fight root writes, which showed as facing spazz).
	/// Runs from OnUpdate (advancing) and OnPreRender (re-apply) so it lands last before render.
	/// </summary>
	void TickCombatFacingPresentation( bool advance )
	{
		var body = ResolveBody();
		if ( body is null || !body.IsValid() || body.GameObject == GameObject )
			return;

		// Wingsuit flight rotates the whole root (pitch/roll included) — an upright yaw override on
		// the child would fight it and pin the model sideways mid-glide.
		var movement = Components.Get<PlayerMovement>();
		if ( movement is { IsWingsuitDeployed: true } )
		{
			ReleaseCombatFacingOverride();
			return;
		}

		// The bow's archer stance turns the body side-on to the aim (PlayerAnimation.Bow.cs).
		if ( TryGetBowFacingYaw( advance, out var bowYaw ) )
		{
			_combatFacingYaw = bowYaw;
			_combatFacingApplied = true;
			body.GameObject.WorldRotation = new Angles( 0f, bowYaw, 0f ).ToRotation();
			return;
		}

		// The body faces the mouse look at the body turn cap (PlayerMovement.BodyTurn.cs) — standing, moving, swinging
		// or blocking alike; a swing's arc turns with it (PlayerCombat basis), so the model and the damage agree.
		if ( movement is { OwnsBodyFacing: true } )
		{
			_combatFacingYaw = movement.BodyYawDegrees;
			_combatFacingApplied = true;
			body.GameObject.WorldRotation = new Angles( 0f, _combatFacingYaw, 0f ).ToRotation();
			return;
		}

		// Seated / in the stasis pod: those systems pose the body child themselves.
		_combatFacingApplied = false;
	}

	/// <summary>Actual world yaw of the Body renderer child (facing diagnostics) — null when the renderer sits on the root.</summary>
	internal float? GetBodyVisualYawDegrees()
	{
		var body = ResolveBody();
		if ( body is null || !body.IsValid() || body.GameObject == GameObject )
			return null;

		return body.GameObject.WorldRotation.Angles().yaw;
	}

	/// <summary>Owner-only, third person: fade the local model out while it covers too much of the screen, back in when it does not.</summary>
	void TickLookUpBodyHide()
	{
		if ( GameObject.IsProxy )
			return;

		var controller = GameObject.Components.Get<PlayerController>();
		var isLocalOwner = controller is not null && controller.Enabled
		                   && ( GameObject.Network is not { Active: true } n
		                        || (n.Owner is null ? Networking.IsHost : n.IsOwner) );

		// Hidden or shown, never resting in between (Mark playtest notes 2026-12-28: "it has a translucent player model! Like i
		// can see the grass through my player"): the old target was a ramp between Start and Full, so a body covering a share
		// between them stayed part faded for good. Now it hides at Full and shows again under Start (the gap is the hysteresis).
		var target = 0f;
		if ( HideBodyWhenBlockingScreen && isLocalOwner && controller is { ThirdPerson: true } )
		{
			BodyScreenCoverage01 = MeasureBodyScreenCoverage( controller );
			var start = Math.Clamp( HideBodyScreenCoverageStart, 0f, 1f );
			var full = Math.Max( start + 0.01f, HideBodyScreenCoverageFull );
			_lookUpHideWanted = _lookUpHideWanted ? BodyScreenCoverage01 >= start : BodyScreenCoverage01 >= full;
			target = _lookUpHideWanted ? 1f : 0f;
		}
		else
		{
			BodyScreenCoverage01 = 0f;
			_lookUpHideWanted = false;
		}

		var fadeStep = Time.Delta / Math.Clamp( HideBodyFadeSeconds, 0.05f, 10f );
		_lookUpHideFade01 = _lookUpHideFade01 < target
			? Math.Min( target, _lookUpHideFade01 + fadeStep )
			: Math.Max( target, _lookUpHideFade01 - fadeStep );

		// Fully visible steady state: one restore pass, then idle.
		if ( _lookUpHideFade01 <= 0f )
		{
			if ( !_lookUpHideApplied )
				return;

			ApplyLookUpHideToRenderers( 1f, ModelRenderer.ShadowRenderType.On );
			_lookUpHideApplied = false;
			return;
		}

		// Mid-fade: screen-door dither; fully faded: shadow-only so the mesh stops rendering entirely
		// (shadow stays). Re-asserted every frame so a held prop spawned mid-fade is caught too.
		var alpha = 1f - _lookUpHideFade01;
		var renderType = _lookUpHideFade01 >= 1f
			? ModelRenderer.ShadowRenderType.ShadowsOnly
			: ModelRenderer.ShadowRenderType.On;
		ApplyLookUpHideToRenderers( alpha, renderType );
		_lookUpHideApplied = true;
	}

	/// <summary>Owner's last measured share of the screen (0–1) covered by the body's rect (diagnostics + the fade).</summary>
	public float BodyScreenCoverage01 { get; private set; }

	/// <summary>The body's stand-in shape for the coverage test: rings at (height share, radius share of BodyRadius) — feet, hips, shoulders + hanging arms, head top.</summary>
	static readonly (float Height, float Radius)[] CoverageRings = { (0f, 0.5f), (0.5f, 0.6f), (0.8f, 0.75f), (1f, 0.35f) };

	const int CoverageRingPoints = 8;
	static readonly Vector3[] CoverageRingDirs = BuildCoverageRingDirs();
	readonly Vector3[] _coverageWorld = new Vector3[CoverageRings.Length * CoverageRingPoints];
	readonly float[] _coverageDepth = new float[CoverageRings.Length * CoverageRingPoints];
	readonly System.Collections.Generic.List<Vector2> _coverageScreen = new();
	readonly System.Collections.Generic.List<Vector2> _coverageHull = new();
	readonly System.Collections.Generic.List<Vector2> _coverageClip = new();

	static Vector3[] BuildCoverageRingDirs()
	{
		var dirs = new Vector3[CoverageRingPoints];
		for ( var i = 0; i < dirs.Length; i++ )
		{
			var a = i * MathF.PI * 2f / dirs.Length;
			dirs[i] = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0f );
		}

		return dirs;
	}

	/// <summary>
	/// Screen share (0–1) of the pawn's silhouette, approximated by the convex hull of a tapered body shape
	/// (4 rings × 8 points around the collider axis, no traces). Edges that cross behind the camera are cut at
	/// the camera plane, so legs that run past the lens fill the screen edge instead of flipping the result.
	/// The camera inside the body reads 1.
	/// </summary>
	float MeasureBodyScreenCoverage( PlayerController controller )
	{
		var cam = BuildViewCamera.Resolve( GameObject );
		if ( cam is null || !cam.IsValid() )
			return 0f;

		var feet = GameObject.WorldPosition;
		var radius = Math.Max( 1f, controller.BodyRadius );
		var height = Math.Max( 1f, controller.BodyHeight );
		var camPos = cam.WorldPosition;
		var camFwd = cam.WorldRotation.Forward;
		if ( (camPos - feet).WithZ( 0f ).Length < radius * 0.6f && camPos.z > feet.z && camPos.z < feet.z + height )
			return 1f;

		for ( var r = 0; r < CoverageRings.Length; r++ )
		{
			for ( var i = 0; i < CoverageRingPoints; i++ )
			{
				var k = r * CoverageRingPoints + i;
				_coverageWorld[k] = feet + CoverageRingDirs[i] * (radius * CoverageRings[r].Radius) + Vector3.Up * (height * CoverageRings[r].Height);
				_coverageDepth[k] = Vector3.Dot( _coverageWorld[k] - camPos, camFwd );
			}
		}

		const float nearDepth = 1f;
		_coverageScreen.Clear();
		for ( var r = 0; r < CoverageRings.Length; r++ )
		{
			for ( var i = 0; i < CoverageRingPoints; i++ )
			{
				var k = r * CoverageRingPoints + i;
				if ( _coverageDepth[k] >= nearDepth )
					AddCoveragePoint( cam, _coverageWorld[k] );

				// Ring neighbour and the point above: where the edge crosses the camera plane, keep the crossing.
				AddCoverageCrossing( cam, k, r * CoverageRingPoints + (i + 1) % CoverageRingPoints, nearDepth );
				if ( r + 1 < CoverageRings.Length )
					AddCoverageCrossing( cam, k, k + CoverageRingPoints, nearDepth );
			}
		}

		if ( _coverageScreen.Count < 3 )
			return 0f;

		BuildConvexHull( _coverageScreen, _coverageHull );
		ClipPolygonToUnitSquare( _coverageHull, _coverageClip );
		return Math.Clamp( PolygonArea( _coverageHull ), 0f, 1f );
	}

	void AddCoveragePoint( CameraComponent cam, Vector3 world )
	{
		var p = cam.PointToScreenNormal( world, out var behind );
		if ( !behind )
			_coverageScreen.Add( new Vector2( p.x, p.y ) );
	}

	void AddCoverageCrossing( CameraComponent cam, int a, int b, float nearDepth )
	{
		var da = _coverageDepth[a];
		var db = _coverageDepth[b];
		if ( (da >= nearDepth) == (db >= nearDepth) )
			return;

		var t = (nearDepth - da) / (db - da);
		AddCoveragePoint( cam, Vector3.Lerp( _coverageWorld[a], _coverageWorld[b], t ) );
	}

	/// <summary>Monotone-chain convex hull, counter-clockwise, into <paramref name="hull"/>.</summary>
	static void BuildConvexHull( System.Collections.Generic.List<Vector2> points, System.Collections.Generic.List<Vector2> hull )
	{
		points.Sort( ( l, r ) => l.x != r.x ? l.x.CompareTo( r.x ) : l.y.CompareTo( r.y ) );
		hull.Clear();
		for ( var pass = 0; pass < 2; pass++ )
		{
			var start = hull.Count;
			for ( var n = 0; n < points.Count; n++ )
			{
				var p = points[pass == 0 ? n : points.Count - 1 - n];
				while ( hull.Count >= start + 2 && Cross( hull[^2], hull[^1], p ) <= 0f )
					hull.RemoveAt( hull.Count - 1 );
				hull.Add( p );
			}

			hull.RemoveAt( hull.Count - 1 );
		}
	}

	static float Cross( Vector2 o, Vector2 a, Vector2 b ) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

	/// <summary>Sutherland–Hodgman clip of a convex polygon to the 0–1 screen square, in place (<paramref name="scratch"/> is a buffer).</summary>
	static void ClipPolygonToUnitSquare( System.Collections.Generic.List<Vector2> poly, System.Collections.Generic.List<Vector2> scratch )
	{
		for ( var edge = 0; edge < 4 && poly.Count > 0; edge++ )
		{
			scratch.Clear();
			for ( var i = 0; i < poly.Count; i++ )
			{
				var cur = poly[i];
				var prev = poly[(i + poly.Count - 1) % poly.Count];
				var curIn = InsideEdge( cur, edge );
				if ( curIn != InsideEdge( prev, edge ) )
					scratch.Add( EdgeCrossing( prev, cur, edge ) );
				if ( curIn )
					scratch.Add( cur );
			}

			poly.Clear();
			poly.AddRange( scratch );
		}
	}

	static bool InsideEdge( Vector2 p, int edge ) => edge switch
	{
		0 => p.x >= 0f,
		1 => p.x <= 1f,
		2 => p.y >= 0f,
		_ => p.y <= 1f,
	};

	static Vector2 EdgeCrossing( Vector2 a, Vector2 b, int edge )
	{
		var t = edge switch
		{
			0 => (0f - a.x) / (b.x - a.x),
			1 => (1f - a.x) / (b.x - a.x),
			2 => (0f - a.y) / (b.y - a.y),
			_ => (1f - a.y) / (b.y - a.y),
		};
		return Vector2.Lerp( a, b, t );
	}

	static float PolygonArea( System.Collections.Generic.List<Vector2> poly )
	{
		var area = 0f;
		for ( var i = 0; i < poly.Count; i++ )
		{
			var a = poly[i];
			var b = poly[(i + 1) % poly.Count];
			area += a.x * b.y - b.x * a.y;
		}

		return MathF.Abs( area ) * 0.5f;
	}

	/// <summary>
	/// The fade as pixel_lit's screen-door dither (the <c>TreeFade</c> attribute: opaque, clipped per screen pixel in every
	/// pass), never a tint alpha: a Tint alpha under 1 moves a renderer into the translucent pass, which writes no depth, so
	/// the grass and every other later draw painted straight over the body (KNOWLEDGE [vfx] 2026-11-30, [building]
	/// 2026-12-14). Shadow only once fully hidden, with the dither back at 1 so the shadow stays whole. Shaders other than
	/// pixel_lit ignore the attribute and simply pop at the end of the fade.
	/// </summary>
	void ApplyLookUpHideToRenderers( float alpha, ModelRenderer.ShadowRenderType renderType )
	{
		var dither = renderType == ModelRenderer.ShadowRenderType.ShadowsOnly ? 1f : Math.Clamp( alpha, 0f, 1f );
		foreach ( var renderer in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer is null || !renderer.IsValid() )
				continue;

			if ( renderer.RenderType != renderType )
				renderer.RenderType = renderType;

			// a body left part faded by an older build (or by the old alpha fade) goes back to opaque
			if ( renderer.Tint.a < 0.999f )
				renderer.Tint = renderer.Tint.WithAlpha( 1f );
			renderer.Attributes.Set( "TreeFade", dither );
		}
	}

	PlayerCombat ResolveCombat()
	{
		if ( _combat is null || !_combat.IsValid() )
			_combat = Components.Get<PlayerCombat>();

		return _combat;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !GameObject.IsValid() )
			return;

		EnsureAnimTargets();
		if ( IsRagdolled )
		{
			TickRagdollPresentation( fromUpdate: false );
			return;
		}

		TickSyncedSwingPresentation();
		TickHitReactionPose();
		TickLedgeMantlePose();
		TickAcrobaticShotPose();
		TickPunchPoseExit();
		TickHoldPose();
		TickSeatedPose();
		TickWornClothing();
		TickWornModels();
		// Facing before the stick transform so the held prop follows the rotated body this frame.
		TickCombatFacingPresentation( advance: false );
		TickLookAimLimits( advance: false );
		TickWingsuitPose();
		TickBedPose();
		TickCarriedPose();
		TickGrappleArmRelease();   // before every arm solve of this frame, so its clear costs them nothing
		TickTwoHandGripRelease();
		TickFirstPersonPresentation();   // the owner's first-person body and rest grip, before the sword is placed on it
		TickSwordDeflectPose();   // a blocked swing holds the sword at the guard and eases back (PlayerAnimation.SwingDeflect.cs)
		TickGuardMeet();   // a landed block reaches the sword hand out to the contact (PlayerAnimation.GuardMeet.cs)
		TickMeleeDemoStickTransform();
		TickSwordDeflectRecord();   // the strike's weapon as placed, for where a blocked swing meets the guard
		TickHeavyFlashFromHeldBlade();
		TickHeldLightProp();
		TickBolaProp();
		TickWeaponMoves();   // keyed weapon moves: both arms and the weapon on the class's keys (PlayerAnimation.WeaponMoves.cs)
		TickTwoHandGrip();   // the left hand onto a two-handed weapon's handle (PlayerAnimation.TwoHandGrip.cs)
		TickHeldBow();
		TickPickaxeProp();   // both arms onto the pick's haft (PlayerAnimation.Pickaxe.cs)
		TickOffHandHeldModel();   // the second piece of a weapon worn on both hands (Hand Wraps)
		TickGrappleGear();   // its arm solve owns the left arm while a rope is out
		TickWristBlades();   // last: the forearm blades read the arms as every solve left them (PlayerAnimation.WristBlade.cs)
		TickOwnModel();   // dev look test: the project's own body drawn in place of the engine human (PlayerAnimation.OwnModel.cs)
		PlaceGrappleGear();   // gauntlet, hook and rope on the left forearm of the body that is drawn
		PlaceHeldLightProp();   // the torch / lantern in the drawn right fist (PlayerAnimation.HeldLight.cs)
		PlaceBowOnDrawnBody();   // the string and the nocked arrow on the drawn bow (PlayerAnimation.Bow.cs)
		PlaceBolaProp();   // the bola's knot in the drawn right fist, then its stones and cords (PlayerAnimation.Bola.cs)
		PlaceWristBladesOnDrawnBody();   // the forearm blades on the drawn forearms (PlayerAnimation.WristBlade.cs)
		PlaceAugmentGear();   // External augments' braces on the drawn limbs (PlayerAnimation.AugmentGear.cs)
		Scene?.GetSystem<MirrorPlayerSystem>()?.AfterDrawn( this );   // test scene mirror: copies the body as drawn (MirrorPlayer.cs)
	}

	protected override void OnDestroy()
	{
		DestroyMeleeDemoStick();
		DestroyWristBlades();
		DestroyAugmentGear();
		DestroyFirstPersonArms();
		DestroyHeldLightProp();
		DestroyBolaProp();
		DestroyHeldBow();
		DestroyGrappleGear();
		ClearStuckNegativeBodyScale();
		base.OnDestroy();
	}

	/// <summary>
	/// Host: flush deferred swing-anim broadcasts after Rpc.Host stacks unwind.
	/// Routes through <see cref="CombatAuthority"/> (scene NetworkManager) so delivery isn't
	/// tied to the attacker object's ownership.
	/// </summary>
	public static void FlushDeferredSwingAnimBroadcasts( Scene scene )
	{
		// Nothing deferred (most frames): no walk over every PlayerAnimation in the scene.
		if ( !s_anyDeferredSwingAnim || !Networking.IsHost || scene is null || !scene.IsValid() )
			return;

		var authority = CombatAuthority.Instance;
		if ( authority is null || !authority.GameObject.IsValid() )
			return;
		s_anyDeferredSwingAnim = false;

		foreach ( var anim in scene.GetAllComponents<PlayerAnimation>() )
		{
			if ( anim is null || !anim.GameObject.IsValid() || !anim._deferSwingAnimBroadcast )
				continue;

			anim._deferSwingAnimBroadcast = false;
			authority.HostBroadcastMeleeSwingAnim( anim.GameObject.Id, anim._deferredSwingAnimType,
				anim._deferredSwingAnimWindupRemaining );
		}
	}

	/// <summary>Called on non-host peers from CombatAuthority Broadcast (low-latency path).</summary>
	internal void ApplyRemoteMeleeSwingAttack( byte attackType, float windupRemainingSeconds )
	{
		// Sync may have already applied this swing; don't double-fire.
		if ( NetworkedSwingCounter > 0 && NetworkedSwingCounter == _lastAppliedSwingCounter )
			return;

		if ( NetworkedSwingCounter > _lastAppliedSwingCounter )
			_lastAppliedSwingCounter = NetworkedSwingCounter;

		if ( ShouldSkipRemoteSwingRestart() )
			return;

		PlayMeleeSwingAttack( attackType, broadcastFromHost: false, windupRemainingSeconds );
	}

	void TickSyncedSwingPresentation()
	{
		if ( Networking.IsHost || GameObject.Network is not { Active: true } )
			return;

		if ( NetworkedSwingCounter == _lastAppliedSwingCounter )
			return;

		_lastAppliedSwingCounter = NetworkedSwingCounter;
		if ( _lastAppliedSwingCounter <= 0 )
			return;

		if ( ShouldSkipRemoteSwingRestart() )
			return;

		PlayMeleeSwingAttack( NetworkedSwingAttackType, broadcastFromHost: false,
			NetworkedSwingWindupRemainingSeconds );
	}

	/// <summary>
	/// Owner already snapped / scheduled this swing on press/release — don't restart it from host
	/// Sync/Broadcast (that stuttered the attack start as a second begin).
	/// </summary>
	bool ShouldSkipRemoteSwingRestart()
	{
		// Getting hit outranks a swing — never turn the graph back on mid-flail.
		if ( _hitReactionPoseActive )
			return true;

		if ( _ownerSkipNextRemoteSwingApply )
		{
			_ownerSkipNextRemoteSwingApply = false;
			return true;
		}

		// Owning client already presenting this swing from its own press / release.
		if ( !GameObject.IsProxy
		     && (_swordCocked || _swordStrikeScheduled || GetMeleeAttackAnimBusyRemainingSeconds() > 0.05f) )
			return true;

		return false;
	}

	/// <summary>Seconds left in the melee attack clip window (from swing start). Used to gate chain-ready.</summary>
	public float GetMeleeAttackAnimBusyRemainingSeconds() =>
		Math.Max( 0f, (float)( _meleeAttackAnimBusyUntilSandbox - Time.NowDouble ) );

	HoldPose ResolveDesiredHoldPose()
	{
		_equippedItem ??= Components.Get<PlayerEquippedItem>();

		// A torch is held upright in one hand until it is actually swung; then the melee pose owns the body.
		var heldLight = ResolveHeldLightProfile();
		if ( heldLight is not null && heldLight.ResolveAnchor() == HeldLightAnchor.TorchTip
		     && !HasActiveMeleeSwingPresentation )
			return HoldPose.HoldItemRight;

		// A lantern hangs from the relaxed hand: no hold type, the prop alone shows it.
		if ( heldLight is not null && heldLight.ResolveAnchor() == HeldLightAnchor.LanternHang
		     && !HasActiveMeleeSwingPresentation )
			return HoldPose.None;

		// A bola is carried in the right hand like the torch (the prop hangs / spins from the hand bone).
		if ( _equippedItem is not null && _equippedItem.IsValid() && _equippedItem.HasAction( EquippedItemActions.Bola ) )
			return HoldPose.HoldItemRight;

		if ( _equippedItem is not null && _equippedItem.IsValid()
		     && _equippedItem.HasAction( EquippedItemActions.PrimaryMelee )
		     && PlayMeleeSwingAnimation )
			return HoldPose.MeleeTwoHand;

		return HoldPose.None;
	}

	/// <summary>Hold pose used for local presentation this frame (synced on remotes).</summary>
	HoldPose ResolvePresentationHoldPose()
	{
		if ( !PlayMeleeSwingAnimation )
			return HoldPose.None;

		var networked = GameObject.Network is { Active: true };

		// Host: authoritative equipment → Sync for remotes.
		if ( !networked || Networking.IsHost )
		{
			var desired = ResolveDesiredHoldPose();
			NetworkedHoldPose = (byte)desired;
			return desired;
		}

		// Owning client: local equipment (owner RPCs keep MainHand filled).
		if ( !GameObject.IsProxy )
			return ResolveDesiredHoldPose();

		// Other peers: inventory is owner-private — use host Sync.
		return (HoldPose)NetworkedHoldPose;
	}

	void TickHoldPose()
	{
		// Hit reaction / ledge mantle: the sequence owns the body and the sword is gone for the window.
		if ( _hitReactionPoseActive || _ledgeMantlePoseActive )
		{
			DestroyMeleeDemoStick();
			return;
		}

		// Combat recovery / shove sequences own the graph; still refresh melee hold for sword visibility.
		if ( _combatSequenceActive )
		{
			if ( ResolvePresentationHoldPose() == HoldPose.MeleeTwoHand )
				ApplyMeleeTwoHandHold();
			return;
		}

		ApplyHoldPose( ResolvePresentationHoldPose() );
	}

	void ApplyHoldPose( HoldPose pose )
	{
		if ( pose == HoldPose.MeleeTwoHand )
		{
			ApplyMeleeTwoHandHold();
			_appliedHoldPose = HoldPose.MeleeTwoHand;
			return;
		}

		if ( pose == HoldPose.HoldItemRight )
		{
			if ( _appliedHoldPose == HoldPose.MeleeTwoHand )
				ClearMeleeTwoHandHold();
			ApplyHoldItemRightHold();
			_appliedHoldPose = HoldPose.HoldItemRight;
			return;
		}

		if ( _appliedHoldPose != HoldPose.None || pose == HoldPose.None )
			ClearMeleeTwoHandHold();

		_appliedHoldPose = HoldPose.None;
	}

	void ApplyMeleeTwoHandHold()
	{
		ApplyMeleeTwoHandHold( includeDemoStick: true );
	}

	/// <param name="includeDemoStick">
	/// False during combat recovery sequences so we don't spawn a second box-sword on top of real equipment.
	/// </param>
	void ApplyMeleeTwoHandHold( bool includeDemoStick )
	{
		// One-handed sword: melee_weapons holdtype with right-hand handedness (the graph's Handedness
		// selector drops the two-hand left-arm IK, so the free arm follows the authored clips).
		if ( _animHelper is not null && _animHelper.IsValid() )
		{
			_animHelper.HoldType = CitizenAnimationHelper.HoldTypes.Swing;
			_animHelper.Handedness = CitizenAnimationHelper.Hand.Right;
			_animHelper.IsWeaponLowered = false;
		}

		var body = ResolveBody();
		if ( body is null )
			return;

		body.Set( "holdtype", (int)CitizenAnimationHelper.HoldTypes.Swing );
		body.Set( "holdtype_handedness", (int)CitizenAnimationHelper.Hand.Right );
		// holdtype_pose is the sword pose blend (rest / cocked) — TickMeleeSwing owns it.
		body.Set( "b_weapon_lower", false );

		if ( includeDemoStick )
			EnsureMeleeDemoStick();
	}

	void ClearMeleeTwoHandHold()
	{
		DestroyMeleeDemoStick();

		if ( _animHelper is not null && _animHelper.IsValid() )
			_animHelper.HoldType = CitizenAnimationHelper.HoldTypes.None;

		var body = ResolveBody();
		if ( body is null )
			return;

		body.Set( "holdtype", (int)CitizenAnimationHelper.HoldTypes.None );
	}

	bool _combatSequenceActive;
	string _activeCombatSequenceName;
	string _lastClearedCombatSequenceName;
	double _combatSequenceClearedAtSandbox;

	public bool IsPlayingCombatSequence( string sequenceName ) =>
		_combatSequenceActive
		&& !string.IsNullOrEmpty( sequenceName )
		&& string.Equals( _activeCombatSequenceName, sequenceName, StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Every peer, right after the acrobatic shot tick: the one-shot punch clip hands the body back to the animgraph the moment
	/// it ends. The pose's exit lives here, with the pose (like the hit reaction's), because the combat recovery state
	/// that used to end it is not reliable on a peer that only watches the pawn - the host's punch froze the host's
	/// model on clients on the clip's last frame, sword swings included (playtest 2026-11-18).
	/// </summary>
	void TickPunchPoseExit()
	{
		if ( IsPlayingCombatSequence( CombatRecoveryAnims.MeleePunchLeft ) && IsCombatSequenceFinished() )
			ExitCombatSequenceToLocomotion();
	}

	/// <summary>True when the active combat sequence has reached its end (non-looping).</summary>
	public bool IsCombatSequenceFinished()
	{
		if ( !_combatSequenceActive )
			return true;

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return true;

		if ( body.Sequence.IsFinished )
			return true;

		var duration = body.Sequence.Duration;
		return duration > 1e-4f && body.Sequence.Time >= duration - 1e-3f;
	}

	/// <summary>Length of the active combat sequence clip, or 0 if none.</summary>
	public float GetActiveCombatSequenceDurationSeconds()
	{
		if ( !_combatSequenceActive )
			return 0f;

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return 0f;

		return Math.Max( 0f, body.Sequence.Duration );
	}

	/// <summary>
	/// Play a named citizen sequence (recovery / shove). Keeps melee hold + demo stick so the sword stays visible.
	/// Aborts any in-flight animgraph attack clip first so it cannot keep playing "in the background"
	/// under the sequence or resume mid-swing when the graph returns.
	/// </summary>
	/// <param name="forceRestart">True for a new shove/recovery — bypass post-clear suppress and restart Time=0.</param>
	public void PlayCombatSequencePose( string sequenceName, bool keepMeleeSwordVisible, bool forceRestart = false )
	{
		if ( string.IsNullOrWhiteSpace( sequenceName ) || !GameObject.IsValid() )
			return;

		// Clear→Apply / Sync race at recovery end used to restart the same clip (second punch).
		// Intentional new shove must forceRestart — otherwise spam F lunges with no anim for ~0.35s.
		if ( !forceRestart
		     && !_combatSequenceActive
		     && Time.NowDouble - _combatSequenceClearedAtSandbox < 0.35f
		     && string.Equals( _lastClearedCombatSequenceName, sequenceName, StringComparison.OrdinalIgnoreCase ) )
		{
			Components.Get<PlayerCombat>()?.LogShoveAnimIfPunch( sequenceName,
				$"SUPPRESS Play after clear ({Time.NowDouble - _combatSequenceClearedAtSandbox:0.000}s)" );
			return;
		}

		if ( forceRestart )
		{
			_lastClearedCombatSequenceName = null;
			_combatSequenceClearedAtSandbox = 0;
		}

		EnsureAnimTargets();
		var body = ResolveBody();
		if ( body is null )
			return;

		if ( !_combatSequenceActive )
		{
			// A cocked pose / pending strike loses to a recovery / shove sequence.
			AbortMeleeAttackAnimClip( "enter sequence" );
			_combatSequenceActive = true;
		}

		body.UseAnimGraph = false;
		body.Sequence.Looping = false;
		var sameName = string.Equals( _activeCombatSequenceName, sequenceName, StringComparison.OrdinalIgnoreCase );
		if ( forceRestart || !sameName )
		{
			_activeCombatSequenceName = sequenceName;
			body.Sequence.Name = sequenceName;
			body.Sequence.Time = 0f;
			body.Sequence.Looping = false;
			Components.Get<PlayerCombat>()?.LogMeleeAnimStart( $"sequence {sequenceName}",
				$"UseAnimGraph=false Looping=false force={forceRestart} dur={body.Sequence.Duration:0.###}s" );
			Components.Get<PlayerCombat>()?.LogShoveAnimIfPunch( sequenceName,
				$"ACTIVATE Sequence.Time=0 force={forceRestart}" );
		}

		if ( keepMeleeSwordVisible )
			ApplyMeleeTwoHandHold( includeDemoStick: false );
	}

	/// <summary>Keep an already-playing recovery clip alive without restarting it from time 0.</summary>
	public void MaintainCombatSequencePose( string sequenceName, bool keepMeleeSwordVisible )
	{
		if ( !IsPlayingCombatSequence( sequenceName ) )
		{
			PlayCombatSequencePose( sequenceName, keepMeleeSwordVisible );
			return;
		}

		var body = ResolveBody();
		if ( body is not null && body.IsValid() )
		{
			body.UseAnimGraph = false;
			body.Sequence.Looping = false;
		}

		if ( keepMeleeSwordVisible )
			ApplyMeleeTwoHandHold( includeDemoStick: false );
	}

	public void ClearCombatSequencePose()
	{
		var hadSequence = _combatSequenceActive || HasBodyCombatSequencePose();
		if ( !hadSequence )
		{
			ForceRestoreLocomotionGraph();
			return;
		}

		var stopped = _activeCombatSequenceName;
		_combatSequenceActive = false;
		_activeCombatSequenceName = null;
		_lastClearedCombatSequenceName = stopped;
		_combatSequenceClearedAtSandbox = Time.NowDouble;

		if ( !string.IsNullOrEmpty( stopped ) )
			Components.Get<PlayerCombat>()?.LogMeleeAnimStopIfAny( $"cleared sequence {stopped}" );

		var body = ResolveBody();
		if ( body is not null && body.IsValid() )
		{
			body.UseAnimGraph = false;
			if ( !string.IsNullOrEmpty( body.Sequence.Name ) )
			{
				body.Sequence.Name = null;
				body.Sequence.Time = 0f;
			}

			body.UseAnimGraph = true;
			body.Set( "b_weapon_lower", false );
			Components.Get<PlayerCombat>()?.LogMeleeAnimStart( "animgraph melee idle hold (post-recovery reset)",
				"seqClearedBeforeGraphOn UseAnimGraph=true" );
		}

		// A strike in flight keeps its clip window — the graph plays it under the pose.
		if ( !IsMeleeSwingAnimBusy )
			_meleeAttackAnimBusyUntilSandbox = 0;
	}

	/// <summary>Hard reset to citizen locomotion — call when a pose ends even if flags desynced.</summary>
	public void ForceRestoreLocomotionGraph()
	{
		_combatSequenceActive = false;
		_activeCombatSequenceName = null;

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		if ( !string.IsNullOrEmpty( body.Sequence.Name ) )
		{
			body.UseAnimGraph = false;
			body.Sequence.Name = null;
			body.Sequence.Time = 0f;
		}

		body.UseAnimGraph = true;
	}

	/// <summary>
	/// Exit a UseAnimGraph=false combat sequence into standing locomotion.
	/// Clearing the sequence alone leaves the last flail bone pose frozen until the graph is nudged.
	/// </summary>
	public void ExitCombatSequenceToLocomotion()
	{
		ClearCombatSequencePose();
		ForceRestoreLocomotionGraph();

		EnsureAnimTargets();
		var body = ResolveBody();
		if ( body is not null && body.IsValid() )
		{
			// Some Sequence.Name clears ignore null — force empty then graph on.
			body.UseAnimGraph = false;
			body.Sequence.Name = string.Empty;
			body.Sequence.Time = 0f;
			body.Sequence.Looping = false;
			body.UseAnimGraph = true;
			body.PlaybackRate = 1f;
			ResetMeleeAttackAnimGraphToIdle( body );

			body.Set( "b_grounded", true );
			body.Set( "b_swim", false );
			body.Set( "b_climbing", false );
			body.Set( "b_noclip", false );
			body.Set( "duck", 0f );
		}

		if ( _animHelper is not null && _animHelper.IsValid() )
		{
			var controller = Components.Get<PlayerController>();
			_animHelper.IsGrounded = controller is null || !controller.IsValid() || controller.IsOnGround;
			_animHelper.IsSwimming = false;
			_animHelper.IsClimbing = false;
			_animHelper.IsNoclipping = false;
			_animHelper.DuckLevel = 0f;
			// One-shot idle nudge — PlayerController resumes real velocity next frame.
			_animHelper.WithVelocity( Vector3.Zero );
			_animHelper.WithWishVelocity( Vector3.Zero );
		}

		if ( ResolvePresentationHoldPose() == HoldPose.MeleeTwoHand )
			ApplyMeleeTwoHandHold();
		else
			ClearMeleeTwoHandHold();
	}

	bool HasBodyCombatSequencePose()
	{
		var body = ResolveBody();
		return body is not null && body.IsValid()
		       && (!body.UseAnimGraph || !string.IsNullOrEmpty( body.Sequence.Name ));
	}

	/// <summary>
	/// Drop the cocked pose / strike window so recovery or idle can take over cleanly (the graph clip itself runs out on its own).
	/// </summary>
	public void AbortMeleeAttackAnimClip( string reason )
	{
		EndMeleeSwing( reason );
	}

	/// <summary>
	/// After a UseAnimGraph=false recovery sequence, force melee idle — never resume a frozen clip.
	/// </summary>
	void ResetMeleeAttackAnimGraphToIdle( SkinnedModelRenderer body )
	{
		if ( body is null || !body.IsValid() )
			return;

		body.Set( "b_weapon_lower", false );

		if ( !string.IsNullOrEmpty( body.Sequence.Name ) )
		{
			body.Sequence.Name = null;
			body.Sequence.Time = 0f;
		}

		Components.Get<PlayerCombat>()?.LogMeleeAnimStart( "animgraph melee idle hold (post-recovery reset)",
			"sequence cleared" );
	}

	void EnsureMeleeDemoStick()
	{
		// The wingsuit out (glide or board) stows the weapon: TickWingsuitPose destroyed the stick, but this re-built it
		// later the same frame (TickHoldPose before it, TickMeleeDemoStickTransform after) as a NEW object every frame, which
		// the player model's hidden-body sweep (rebuilt twice a second) never caught - so it drew at the hidden body's hand
		// beside the drawn body's own weapon (Mark 2026-12-22: "Player has 2 weapons in their hand while gliding").
		if ( !ShowMeleeDemoStick || IsWristBladeHand() || IsWingsuitOut() )
		{
			DestroyMeleeDemoStick();
			return;
		}

		var profile = ResolvePresentationMainHandProfile();
		var heldModelPath = profile?.HeldModel ?? string.Empty;
		var modelPath = string.IsNullOrWhiteSpace( heldModelPath ) ? DemoStickModelPath : heldModelPath.Trim();

		if ( _meleeDemoStick is not null && _meleeDemoStick.IsValid() )
		{
			if ( string.Equals( _demoStickBuiltModelPath, modelPath, StringComparison.OrdinalIgnoreCase ) )
				return;

			// Main hand changed to an item with a different model - rebuild rather than restyle.
			DestroyMeleeDemoStick();
		}

		_meleeDemoStick = new GameObject( true, DemoStickObjectName );
		// Local presentation only. As a plain child of a networked pawn this replicated to clients,
		// so a client saw the host's copy on top of the one it built itself — two swords.
		_meleeDemoStick.NetworkMode = NetworkMode.Never;
		_meleeDemoStick.Parent = GameObject;
		_meleeDemoStick.Tags.Add( "ignore" );

		_meleeDemoStickRenderer = _meleeDemoStick.Components.Create<ModelRenderer>();
		var model = Model.Load( modelPath );
		if ( model is null && !string.Equals( modelPath, DemoStickModelPath, StringComparison.OrdinalIgnoreCase ) )
		{
			Log.Warning( $"[PlayerAnimation] heldModel '{modelPath}' failed to load; using the box sword." );
			modelPath = DemoStickModelPath;
			model = Model.Load( modelPath );
		}

		_demoStickBuiltModelPath = modelPath;
		_demoStickIsHeldModel = !string.Equals( modelPath, DemoStickModelPath, StringComparison.OrdinalIgnoreCase );
		_demoStickFit = _demoStickIsHeldModel ? HeldModelFit.FromModel( model ) : default;

		_meleeDemoStickRenderer.Model = model;
		_meleeDemoStickRenderer.Tint = _demoStickIsHeldModel ? Color.White : MeleeDemoStickTint;
		_meleeDemoStickRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		_demoStickMeshHalfExtentX = ResolveMeshHalfExtentAlongX( model );
		DestroyStrayDemoSticks();
	}

	/// <summary>Equipment profile of whatever this peer knows is in the main hand, or null.</summary>
	EquipmentProfileData ResolvePresentationMainHandProfile()
	{
		var id = ResolvePresentationMainHandId();
		if ( string.IsNullOrWhiteSpace( id ) )
			return null;

		return EquipmentCatalog.TryGet( id, out var profile ) ? profile : null;
	}

	/// <summary>
	/// Drop any other box-sword under this pawn (a replicated copy from a peer, or a leftover whose
	/// field reference we lost). Only runs when we build a stick — not per frame.
	/// </summary>
	void DestroyStrayDemoSticks()
	{
		foreach ( var child in GameObject.Children )
		{
			if ( child is null || !child.IsValid() || child == _meleeDemoStick )
				continue;

			if ( string.Equals( child.Name, DemoStickObjectName, StringComparison.OrdinalIgnoreCase ) )
				child.Destroy();
		}
	}

	static float ResolveMeshHalfExtentAlongX( Model model )
	{
		if ( model is null )
			return 0.5f;

		var size = model.Bounds.Size;
		var half = MathF.Abs( size.x ) * 0.5f;
		if ( half < 1e-4f )
			half = 0.5f;
		return half;
	}

	void DestroyMeleeDemoStick()
	{
		if ( _meleeDemoStick is not null && _meleeDemoStick.IsValid() )
			_meleeDemoStick.Destroy();

		_meleeDemoStick = null;
		_meleeDemoStickRenderer = null;
		_demoStickBuiltModelPath = string.Empty;
		_demoStickIsHeldModel = false;
	}

	void TickMeleeDemoStickTransform()
	{
		// Sword is dropped for the whole hit reaction — don't let PreRender re-create it. The Wrist Blade has no held
		// prop: its blades ride the forearms (PlayerAnimation.WristBlade.cs).
		if ( _hitReactionPoseActive || !ShowMeleeDemoStick || ResolvePresentationHoldPose() != HoldPose.MeleeTwoHand || IsWristBladeHand() )
		{
			DestroyMeleeDemoStick();
			return;
		}

		EnsureMeleeDemoStick();
		if ( _meleeDemoStick is null || !_meleeDemoStick.IsValid() )
			return;

		if ( MeleeOneHandedGrip )
		{
			TickOneHandedSwordTransform();
			return;
		}

		if ( !TryResolveDemoStickGrip( out var gripPos, out var tipDir ) )
			return;

		// GripAlongLength 0 → hands on hilt (rear); 0.5 → geometric center (old wrong look).
		var along = Math.Clamp( MeleeDemoStickGripAlongLength, 0f, 1f );

		if ( _demoStickIsHeldModel )
		{
			// A real weapon model: already in world units from its .vmdl import scale, so no
			// length / thickness stretch and no tint. HeldModelFit read the mesh once: the head
			// goes to the tip, the blade edge faces the body's forward, and the butt of the handle
			// sits in the REAR hand (furthest from the tip) - the lower-hand rule left the other
			// hand mid-handle. Rotation = (world frame) * (designer trim) * inverse(model frame),
			// right factor first.
			if ( TryResolveRearHandPosition( tipDir, out var rearHand ) )
				gripPos = rearHand;

			var edgeWorld = ResolveHeldModelEdgeDir( tipDir );
			var modelRot = Rotation.LookAt( tipDir, edgeWorld )
				* MeleeDemoStickLocalAngles.ToRotation()
				* Rotation.LookAt( _demoStickFit.HeadDir, _demoStickFit.EdgeDir ).Inverse;

			// Grip point slides up the handle with the stick's grip-along knob (0 = butt).
			var gripLocal = _demoStickFit.ButtPoint + _demoStickFit.HeadDir * (_demoStickFit.Length * along);

			_meleeDemoStick.WorldRotation = modelRot;
			_meleeDemoStick.LocalScale = Vector3.One;
			_meleeDemoStick.WorldPosition = gripPos - modelRot * gripLocal + modelRot * MeleeDemoStickLocalOffset;
			return;
		}

		var thickness = MathF.Max( 0.01f, MeleeDemoStickThicknessMeters );
		var length = MathF.Max( 0.1f, MeleeDemoStickLengthMeters );

		// Long axis = local +X after LookAt(tip). Mesh half-extent × scale = half visual blade.
		var worldRot = Rotation.LookAt( tipDir ) * MeleeDemoStickLocalAngles.ToRotation();
		var halfBlade = _demoStickMeshHalfExtentX * length;
		var center = gripPos + tipDir * (halfBlade * (1f - 2f * along));

		_meleeDemoStick.WorldRotation = worldRot;
		_meleeDemoStick.LocalScale = new Vector3( length, thickness, thickness );
		_meleeDemoStick.WorldPosition = center + worldRot * MeleeDemoStickLocalOffset;

		if ( _meleeDemoStickRenderer is not null && _meleeDemoStickRenderer.IsValid() )
			_meleeDemoStickRenderer.Tint = MeleeDemoStickTint;
	}

	/// <summary>
	/// Blade edge direction in the <c>hold_R</c> bone frame. The sword clips pose <c>hold_R</c> inside the
	/// closed fist with local +Z along the handle (blade tip) and local +X toward the knuckles
	/// (<c>create_sword_anims.py</c> make_fist), so the cutting edge is local +X.
	/// </summary>
	static readonly Vector3 HoldEdgeLocal = Vector3.Forward;

	/// <summary>
	/// One-handed sword: rigid on the right hand's grip bone. The blade runs along <c>hold_R</c> up, the
	/// edge faces <see cref="HoldEdgeLocal"/>, and the handle point <see cref="MeleeDemoStickGripAlongLength"/>
	/// up from the butt sits at the bone — so the sword turns and travels exactly with the fist.
	/// </summary>
	void TickOneHandedSwordTransform()
	{
		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		Transform hold;
		if ( _firstPersonSwordHold is { } fpHold )
			hold = fpHold;   // first-person rest grip (PlayerAnimation.FirstPerson.cs): this frame's solve, not last frame's bone
		else if ( !TryGetFirstBoneTransform( body, DemoStickRightBoneCandidates, out hold ) )
			return;

		var tipWorld = hold.Rotation.Up;
		var edgeWorld = hold.Rotation * HoldEdgeLocal;
		var frame = Rotation.LookAt( tipWorld, edgeWorld );
		var along = Math.Clamp( MeleeDemoStickGripAlongLength, 0f, 1f );

		if ( _demoStickIsHeldModel )
		{
			ResolveHeldStickTransform( hold, out var modelRot, out var modelPos, out _ );
			_meleeDemoStick.WorldRotation = modelRot;
			_meleeDemoStick.LocalScale = Vector3.One;
			_meleeDemoStick.WorldPosition = modelPos;
			return;
		}

		var thickness = MathF.Max( 0.01f, MeleeDemoStickThicknessMeters );
		var length = MathF.Max( 0.1f, MeleeDemoStickLengthMeters );
		var worldRot = frame * MeleeDemoStickLocalAngles.ToRotation();
		var halfBlade = _demoStickMeshHalfExtentX * length;
		_meleeDemoStick.WorldRotation = worldRot;
		_meleeDemoStick.LocalScale = new Vector3( length, thickness, thickness );
		_meleeDemoStick.WorldPosition = hold.Position + tipWorld * (halfBlade * (1f - 2f * along)) + worldRot * MeleeDemoStickLocalOffset;
		if ( _meleeDemoStickRenderer is not null && _meleeDemoStickRenderer.IsValid() )
			_meleeDemoStickRenderer.Tint = MeleeDemoStickTint;
	}

	/// <summary>
	/// Where the held model sits for a right fist at <paramref name="hold"/> (world): its rotation, its origin, and the
	/// fist's grip point in the model's own space (<see cref="TickOneHandedSwordTransform"/>, keyed weapon moves).
	/// </summary>
	void ResolveHeldStickTransform( Transform hold, out Rotation modelRot, out Vector3 modelPos, out Vector3 gripLocal )
	{
		var frame = Rotation.LookAt( hold.Rotation.Up, hold.Rotation * HoldEdgeLocal );
		var along = Math.Clamp( MeleeDemoStickGripAlongLength, 0f, 1f );
		modelRot = frame
			* MeleeDemoStickLocalAngles.ToRotation()
			* Rotation.LookAt( _demoStickFit.HeadDir, _demoStickFit.EdgeDir ).Inverse;
		// The offset rides in the grip point, so "origin = fist - rot * grip" holds for any rotation of the weapon.
		gripLocal = _demoStickFit.ButtPoint + _demoStickFit.HeadDir * (_demoStickFit.Length * along) - MeleeDemoStickLocalOffset;
		modelPos = hold.Position - modelRot * gripLocal;
	}

	bool TryResolveDemoStickGrip( out Vector3 gripPos, out Vector3 tipDir )
	{
		gripPos = default;
		tipDir = Vector3.Up;

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return false;

		var hasRight = TryGetFirstBoneTransform( body, DemoStickRightBoneCandidates, out var rightTx );
		var hasLeft = TryGetFirstBoneTransform( body, DemoStickLeftBoneCandidates, out var leftTx );

		if ( hasRight && hasLeft )
		{
			// Prefer the lower hand as the hilt contact.
			gripPos = rightTx.Position.z <= leftTx.Position.z ? rightTx.Position : leftTx.Position;

			tipDir = (rightTx.Rotation.Up + leftTx.Rotation.Up);
			if ( tipDir.LengthSquared < 1e-4f )
			{
				var between = rightTx.Position - leftTx.Position;
				tipDir = between.LengthSquared > 1e-4f ? between.Normal : Vector3.Up;
			}
			else
			{
				tipDir = tipDir.Normal;
			}

			if ( tipDir.Dot( Vector3.Up ) < 0f )
				tipDir = -tipDir;

			return true;
		}

		if ( hasRight )
		{
			gripPos = rightTx.Position;
			tipDir = StabilizeTipDir( rightTx.Rotation.Up );
			return true;
		}

		if ( hasLeft )
		{
			gripPos = leftTx.Position;
			tipDir = StabilizeTipDir( leftTx.Rotation.Up );
			return true;
		}

		return false;
	}

	/// <summary>
	/// Where a held model's blade edge faces: the body's forward, made perpendicular to the handle.
	/// Falls back to the pawn's forward, then world forward, when the handle is nearly along it.
	/// </summary>
	Vector3 ResolveHeldModelEdgeDir( Vector3 tipDir )
	{
		var body = ResolveBody();
		var forward = body is { IsValid: true } ? body.WorldRotation.Forward : WorldRotation.Forward;
		var edge = forward - tipDir * forward.Dot( tipDir );
		if ( edge.LengthSquared < 1e-4f )
		{
			edge = Vector3.Forward - tipDir * Vector3.Forward.Dot( tipDir );
			if ( edge.LengthSquared < 1e-4f )
				edge = Vector3.Left - tipDir * Vector3.Left.Dot( tipDir );
		}

		return edge.Normal;
	}

	/// <summary>The hand furthest back along the handle axis — where a held model's base sits.</summary>
	bool TryResolveRearHandPosition( Vector3 tipDir, out Vector3 pos )
	{
		pos = default;
		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return false;

		var hasRight = TryGetFirstBoneTransform( body, DemoStickRightBoneCandidates, out var rightTx );
		var hasLeft = TryGetFirstBoneTransform( body, DemoStickLeftBoneCandidates, out var leftTx );
		if ( !hasRight && !hasLeft )
			return false;

		if ( hasRight && hasLeft )
		{
			pos = rightTx.Position.Dot( tipDir ) <= leftTx.Position.Dot( tipDir ) ? rightTx.Position : leftTx.Position;
			return true;
		}

		pos = hasRight ? rightTx.Position : leftTx.Position;
		return true;
	}

	static Vector3 StabilizeTipDir( Vector3 up )
	{
		var tipDir = up.LengthSquared < 1e-4f ? Vector3.Up : up.Normal;
		if ( tipDir.Dot( Vector3.Up ) < 0f )
			tipDir = -tipDir;
		return tipDir;
	}

	static bool TryGetFirstBoneTransform( SkinnedModelRenderer body, string[] candidates, out Transform tx )
	{
		tx = default;
		for ( var i = 0; i < candidates.Length; i++ )
		{
			if ( !body.TryGetBoneTransform( candidates[i], out tx ) )
				continue;
			if ( tx.Position.LengthSquared <= 1e-6f )
				continue;
			return true;
		}

		return false;
	}

	/// <summary>Clear leftover −Y body scale from older left-mirror builds.</summary>
	void ClearStuckNegativeBodyScale()
	{
		if ( _bodyRenderer is null || !_bodyRenderer.IsValid() )
			return;

		var go = _bodyRenderer.GameObject;
		if ( go is null || !go.IsValid() )
			return;

		var scale = go.LocalScale;
		if ( scale.x >= 0f && scale.y >= 0f && scale.z >= 0f )
			return;

		go.LocalScale = new Vector3( MathF.Abs( scale.x ), MathF.Abs( scale.y ), MathF.Abs( scale.z ) );
	}

	SkinnedModelRenderer ResolveBody()
	{
		if ( _animHelper is not null && _animHelper.IsValid() && _animHelper.Target is not null )
			return _animHelper.Target;

		return _bodyRenderer is not null && _bodyRenderer.IsValid() ? _bodyRenderer : null;
	}

	void EnsureAnimTargets()
	{
		if ( _targetsResolved
		     && ( (_animHelper is not null && _animHelper.IsValid())
		          || (_bodyRenderer is not null && _bodyRenderer.IsValid()) ) )
			return;

		_targetsResolved = true;
		_bodyRenderer = null;

		foreach ( var renderer in Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer is null || !renderer.IsValid() || !renderer.Enabled )
				continue;

			_bodyRenderer = renderer;
			break;
		}

		_bodyRenderer ??= Components.Get<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants );

		// Authored on the Body object in basicplayer.prefab with Target bound (Commandment #4).
		_animHelper = Components.Get<CitizenAnimationHelper>( FindMode.EverythingInSelfAndDescendants );
		if ( _animHelper is null || !_animHelper.IsValid() )
		{
			Log.Warning( $"[PlayerAnimation] {GameObject.Name}: no CitizenAnimationHelper on the pawn — add one to the body renderer object on the prefab." );
			return;
		}

		if ( _animHelper.Target is null && _bodyRenderer is not null && _bodyRenderer.IsValid() )
			_animHelper.Target = _bodyRenderer;
	}
}
