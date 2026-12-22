using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Wingsuit glide presentation (Mark 2026-11-05: "laying flat with their arms out like they're a bird"). While
/// <see cref="PlayerMovement.IsWingsuitDeployed"/> (synced, so every peer sees it) the body plays the looping
/// <see cref="WingsuitGlideSequence"/> clip - arms spread, chest arched, head back, feet pointed, a slow wing flex -
/// as a <c>UseAnimGraph=false</c> sequence, and the BODY RENDERER is laid flat ON THE GLIDE AXIS:
/// the line along the root's nose through the glide centre, the point <see cref="WingsuitGlideCentreHeightMeters"/>
/// straight above the feet that the flight turns about. The head sits <see cref="WingsuitHeadAheadMeters"/> ahead of
/// that centre (Mark 2026-12-01: "the player should be perfectly inside ... its head needs to be perfectly at the tip"),
/// so a pitch, bank or turn of the root swings the head with no offset or lag - the body is where the old debug
/// triangle was drawn, head on its tip. Presentation only - the root, collider and camera are untouched. The hit-reaction flail wins: the body stands back up for it and lies
/// down again after.
/// <para>The wing itself - the membrane that opens from the band on the suit, and the twist of the chest and arms in a
/// turn - is <c>PlayerAnimation.WingsuitMembrane.cs</c>. On the player model only the twist shows: its dark sheet out of
/// the back is off (<see cref="WingsuitMembraneOnPlayerModel"/>, Mark 2026-12-22).</para>
/// <para>Wingsuit levels (<c>PlayerMovement.WingsuitLevels.cs</c>): the drag and drift suits (1, 2) use the same laid-flat
/// pose on an upright root, so they read belly-down; the hoverboard (5) skips the clip and the lay - the body stays on its
/// graph, held in the grounded stance, standing on the folded suit as the board (<see cref="TickWingsuitBoard"/>).</para>
/// </summary>
public sealed partial class PlayerAnimation
{
	/// <summary>Looping clip authored in Blender/scripts/create_sword_anims.py (Wingsuit_Glide), registered by make_human_sword_assets.py.</summary>
	public const string WingsuitGlideSequence = "Wingsuit_Glide";

	/// <summary>The glide centre: this far straight above the feet (world up). The body's line runs through it along the nose.</summary>
	[Property, Group( "Animation" ), Title( "Wingsuit glide centre height (m)" ), Range( 0.5f, 1.4f ), Step( 0.05f )]
	public float WingsuitGlideCentreHeightMeters { get; set; } = 1f;

	/// <summary>How far ahead of the glide centre the top of the head flies. 1.8 = feet at the centre, the head leads every turn; 0.9 = the hips at the centre.</summary>
	[Property, Group( "Animation" ), Title( "Wingsuit head ahead of centre (m)" ), Range( 0f, 2.5f ), Step( 0.05f )]
	public float WingsuitHeadAheadMeters { get; set; } = 1.8f;

	/// <summary>
	/// The model's origin (the feet) to the top of the head along the body's line in the glide clip (m). Measured in the
	/// editor 2026-12-01 on <c>human_male_sword.vmdl</c> playing <c>Wingsuit_Glide</c>: head bone at 59.6 u, the tipped-back
	/// skull ends at 69 u; the spine is within 1 u of the line.
	/// </summary>
	const float WingsuitBodyReachMeters = 1.72f;

	bool _wingsuitPoseActive;
	bool _wingsuitBodyLaid;
	Vector3 _wingsuitBodyRestPos;
	Rotation _wingsuitBodyRestRot;

	PlayerMovement _wingsuitMovement;

	/// <summary>
	/// The suit is out (the glide or the board; synced, so every peer agrees): nothing is held. The engine body builds no
	/// held prop (<see cref="EnsureMeleeDemoStick"/>) and the player model holds no weapon and keeps no weapon set on its
	/// arms (<c>DriveOwnModel</c>), so the glide clip owns both arms - what <see cref="TickWingsuitPose"/> always meant by
	/// "no floating weapon over the spread hands" (Mark 2026-12-22: "Player has 2 weapons in their hand while gliding").
	/// </summary>
	bool IsWingsuitOut()
	{
		_wingsuitMovement ??= Components.Get<PlayerMovement>();
		return _wingsuitMovement is { IsWingsuitDeployed: true };
	}

	/// <summary>Ticked from OnUpdate and OnPreRender after the facing / look ticks, so the laid-flat body lands last.</summary>
	void TickWingsuitPose()
	{
		_wingsuitMovement ??= Components.Get<PlayerMovement>();
		var hoverboard = _wingsuitMovement is { IsWingsuitHoverboard: true };
		var gliding = _wingsuitMovement is { IsWingsuitDeployed: true } && !hoverboard;
		TickWingsuitBoard( hoverboard );

		if ( gliding && !IsHitReactionActive )
		{
			var starting = !_wingsuitPoseActive;
			_wingsuitPoseActive = true;
			PlayCombatSequencePose( WingsuitGlideSequence, keepMeleeSwordVisible: false, forceRestart: starting );

			var body = ResolveBody();
			if ( body is not null && body.IsValid() )
			{
				body.Sequence.Looping = true;
				LayWingsuitBody( body );
			}

			// No floating weapon over the spread hands; nothing re-creates it while the suit is out (IsWingsuitOut), TickHoldPose
			// does once it closes.
			DestroyMeleeDemoStick();
			TickWingsuitWing( open: true, posed: true );
			return;
		}

		StandWingsuitBody();
		// The membrane stays out through a hit-reaction flail (the suit is still deployed), without the turn twist.
		TickWingsuitWing( open: gliding, posed: false );
		if ( !_wingsuitPoseActive )
			return;

		_wingsuitPoseActive = false;
		// The flail owns the body now (its own clear restores the graph), or the glide ended: same hard restore as the roll.
		if ( !IsHitReactionActive )
			ClearHitReactionPose();
	}

	/// <summary>The suit's item model, stretched into a board under the feet (placeholder until a hoverboard model exists).</summary>
	const string WingsuitBoardModelPath = "models/armor/wingsuit_board/wingsuit_board.vmdl";

	/// <summary>Board size (m): length along the body's facing, width, thickness.</summary>
	static readonly Vector3 WingsuitBoardSizeMeters = new( 1.1f, 0.5f, 0.08f );

	GameObject _wingsuitBoard;

	static readonly string[] WingsuitBoardStillParams =
		{ "move_x", "move_y", "move_z", "move_groundspeed", "wish_x", "wish_y", "wish_z", "wish_groundspeed" };

	/// <summary>Level 5: the body stands (grounded stance on its graph) on a local board prop; anything else removes it.</summary>
	void TickWingsuitBoard( bool hoverboard )
	{
		if ( !hoverboard || IsHitReactionActive )
		{
			if ( _wingsuitBoard is not null && _wingsuitBoard.IsValid() )
				_wingsuitBoard.Destroy();
			_wingsuitBoard = null;
			return;
		}

		var body = ResolveBody();
		if ( body is null || !body.IsValid() )
			return;

		// The controller reports the air; the rider stands on the board.
		// The controller reports the air and the flight speed; the rider stands still on the board (no run cycle).
		body.Set( "b_grounded", true );
		foreach ( var param in WingsuitBoardStillParams )
			body.Set( param, 0f );
		body.Set( "skid", 0f );
		DestroyMeleeDemoStick();

		if ( _wingsuitBoard is null || !_wingsuitBoard.IsValid() )
		{
			var model = Model.Load( WingsuitBoardModelPath );
			if ( model is null || model.IsError )
				return;

			_wingsuitBoard = new GameObject( true, "WingsuitBoard" );
			_wingsuitBoard.NetworkMode = NetworkMode.Never;
			_wingsuitBoard.Parent = body.GameObject;
			_wingsuitBoard.Tags.Add( "ignore" );
			var renderer = _wingsuitBoard.Components.Create<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.On;

			// Fit the model's bounds to the board size, its top just under the soles.
			var bounds = model.Bounds;
			var u = ResolvePawnUnitsPerMeter();
			var size = bounds.Size;
			var scale = new Vector3(
				WingsuitBoardSizeMeters.x * u / Math.Max( 0.01f, size.x ),
				WingsuitBoardSizeMeters.y * u / Math.Max( 0.01f, size.y ),
				WingsuitBoardSizeMeters.z * u / Math.Max( 0.01f, size.z ) );
			_wingsuitBoard.LocalScale = scale;
			_wingsuitBoard.LocalRotation = Rotation.Identity;
			_wingsuitBoard.LocalPosition = new Vector3(
				-bounds.Center.x * scale.x,
				-bounds.Center.y * scale.y,
				-bounds.Maxs.z * scale.z );
		}
	}

	void LayWingsuitBody( SkinnedModelRenderer body )
	{
		var go = body.GameObject;
		if ( go == GameObject )
			return;

		if ( !_wingsuitBodyLaid )
		{
			_wingsuitBodyRestPos = go.LocalPosition;
			_wingsuitBodyRestRot = go.LocalRotation;
			_wingsuitBodyLaid = true;
		}

		// Pitch 90 (nose down) turns the model's up onto the glide direction and its front to the ground. The feet (the
		// model's origin) then go on the glide axis, behind the head by the body's reach.
		var u = ResolvePawnUnitsPerMeter();
		var root = GameObject.WorldTransform;
		var centre = root.Position + Vector3.Up * (WingsuitGlideCentreHeightMeters * u);
		go.LocalRotation = Rotation.FromPitch( 90f );
		var reach = WingsuitBodyReachMeters * go.WorldScale.z;
		go.WorldPosition = centre + root.Rotation.Forward * ((WingsuitHeadAheadMeters - reach) * u);
	}

	void StandWingsuitBody()
	{
		if ( !_wingsuitBodyLaid )
			return;

		_wingsuitBodyLaid = false;
		var body = ResolveBody();
		if ( body is null || !body.IsValid() || body.GameObject == GameObject )
			return;

		body.GameObject.LocalPosition = _wingsuitBodyRestPos;
		body.GameObject.LocalRotation = _wingsuitBodyRestRot;
	}
}
