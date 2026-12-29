using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// The ferals' own bodies (Mark 2026-12-20: "clean up the scav, use the player modelv3 ... give it a loincloth to match ...
/// boneback ... should be same size as players"). A feral draws a body built on the project's skeleton
/// (Blender/scripts/create_player_variants.py -- scav | boneback | chieftain) with its gear bone-merged on it
/// (create_feral_gear.py). The engine human keeps running underneath, unseen: its graph, the host's hit path, the ragdoll
/// and the animation LOD are untouched. This body is a child of it, on the player model's graph, whose parameters are set
/// here each frame from the swing this component already presents (the same values <c>PlayerAnimation.DriveOwnModel</c>
/// sets for a player). Which body: <see cref="FeralBody"/> on the prefab, or else the pawn's <see cref="EnemyType"/>. A
/// type with no row, or whose model is missing, keeps the engine human; so does a body playing the far clip.
/// <para>
/// Lying limp (<see cref="EntityRagdoll"/>: a big hit, or dead - a killed body now stays a minute, Mark 2026-12-27) the
/// ragdoll moves the engine body's bones, not this one's, and the two skeletons have different bones. So at the first limp
/// frame every bone of this body is pinned to the nearest engine ragdoll bone (<see cref="OwnLimpAnchors"/>) as the two
/// stood then, and each frame after it is placed where that ragdoll bone has gone: the scav falls as a scav, not as the
/// engine human. A body that cannot be pinned (no matching ragdoll bones) shows the engine human as before.
/// </para>
/// </summary>
public sealed partial class EntityCombat
{
	readonly record struct FeralBodyRow( string Body, string Gear );

	static readonly Dictionary<string, FeralBodyRow> FeralBodies = new( StringComparer.OrdinalIgnoreCase )
	{
		["Scav"] = new( "models/entity/scav_body/scav_body_v1.vmdl", "models/entity/scav_gear/scav_gear_v1.vmdl" ),
		["Boneback"] = new( "models/entity/boneback_body/boneback_body_v1.vmdl", "models/entity/boneback_gear/boneback_gear_v1.vmdl" ),
		["Chieftain"] = new( "models/entity/chieftain_body/chieftain_body_v1.vmdl", "models/entity/chieftain_gear/chieftain_gear_v1.vmdl" ),
		// Howler scout (create_feral_gear.py -- howler): the scav's slim body in a hide hood and mantle with a calling horn
		["Howler"] = new( "models/entity/scav_body/scav_body_v1.vmdl", "models/entity/howler_gear/howler_gear_v1.vmdl" ),
		// Rager (create_feral_gear.py -- rager): the boneback body, war paint, mohawk, spiked pauldron; prefab ragerT1 at 1.15 scale
		["Rager"] = new( "models/entity/boneback_body/boneback_body_v1.vmdl", "models/entity/rager_gear/rager_gear_v1.vmdl" ),
		// Drafts from their names (2026-12-24, create_feral_gear.py), prefabs slingerT1 / slasherT1 / spitterT1 / manglerT1, console spawnFeral <name>
		["Slinger"] = new( "models/entity/scav_body/scav_body_v1.vmdl", "models/entity/slinger_gear/slinger_gear_v1.vmdl" ),
		["Slasher"] = new( "models/entity/scav_body/scav_body_v1.vmdl", "models/entity/slasher_gear/slasher_gear_v1.vmdl" ),
		["Spitter"] = new( "models/entity/scav_body/scav_body_v1.vmdl", "models/entity/spitter_gear/spitter_gear_v1.vmdl" ),
		["Mangler"] = new( "models/entity/chieftain_body/chieftain_body_v1.vmdl", "models/entity/mangler_gear/mangler_gear_v1.vmdl" ),
		// Ascendant patrol unit (Blender/scripts/create_patrol_bot.py): a rigid robot shell on the player skeleton, no gear
		["PatrolBot"] = new( "models/entity/patrol_body/patrol_body_v1.vmdl", "" ),
		// Ascendant drafts from their names (create_welder_bot.py, create_hauler_bot.py); prefabs welderBotT1 / haulerBotT1 (PatrolBot stats)
		["Welder"] = new( "models/entity/welder_body/welder_body_v1.vmdl", "" ),
		["Hauler"] = new( "models/entity/hauler_body/hauler_body_v1.vmdl", "" ),
	};

	/// <summary>This prefab's body, by its row name in <see cref="FeralBodies"/> ("Chieftain"). Empty: the pawn's
	/// <see cref="EnemyType"/> decides ("Scav", "Boneback").</summary>
	[Property, Group( "Body" ), Title( "Feral body" )]
	public string FeralBody { get; set; } = "";

	const float OwnBodyUnitsPerMeter = 40f;
	const float OwnBodyStrikeOutSeconds = 0.28f;
	const float OwnBodyWindLight = 0.75f;

	/// <summary>
	/// The drawn body's wind-up playhead while a swing is cocked. With the windup tell on (combat_windup, Mark 2026-12-28:
	/// "Keep the 80/20 rule going forward on all attack animations") it draws like a player's light
	/// (<see cref="PlayerAnimation.WindupTellShape"/>): 80 % of the way to the light's cocked frame in the first 20 % of
	/// the swing's windup, then the creep, there exactly when the windup ends, so a feral's tell (the amber glint and the
	/// pause after it, EntityCombat.FeralTell.cs) still comes on a fully drawn pose. Off, the engine body's draw clamped
	/// to the light frame, as before.
	/// </summary>
	float OwnBodyCockedWind( double now )
	{
		if ( !GameHacks.CombatFeelOn( CombatFeelPart.WindupTell ) )
			return Math.Clamp( _appliedWind, 0f, OwnBodyWindLight );
		var from = Math.Clamp( _windFrom, 0f, OwnBodyWindLight );
		var t = (float)((now - _cockShownAt) / Math.Max( 0.05f, SwingWindupSeconds ));
		return from + (OwnBodyWindLight - from) * PlayerAnimation.WindupTellShape( t );
	}

	GameObject _ownBodyObject;
	SkinnedModelRenderer _ownBody;
	EnemyType? _ownBodyType;
	FeralBodyRow _ownBodyRow;
	bool _ownBodyHas;
	bool _ownBodyShown;
	EntityRagdoll _ownBodyRagdoll;
	EntityLocomotion _ownBodyLocomotion;
	readonly List<ModelRenderer> _ownBodyHidden = new();
	Vector3 _ownBodyLastPos;
	Vector3 _ownBodyVelocity;
	float _ownBodyStrike;
	int _ownBodyAttackShown;
	double _ownBodyStrikeStartAt;
	byte _ownBodyStrikeType;
	float _ownBodyRelease;
	float _ownBodyPlanted;
	float _ownBodyLoose;
	int _ownBodySet;
	float _ownBodyGripUp;

	/// <summary>True while this feral is drawn as its own body (the sword then rides that body's grip).</summary>
	bool OwnBodyShown => _ownBodyShown && _ownBody.IsValid();

	/// <summary>Every peer, at the end of the frame's presentation: which body shows, and that body's graph.</summary>
	void TickOwnBody( double now )
	{
		var type = (_vitals ??= Components.Get<EntityVitals>()) is { IsValid: true } vitals ? vitals.EnemyType : EnemyType.Scav;
		if ( _ownBodyType != type )
		{
			_ownBodyType = type;
			var key = string.IsNullOrWhiteSpace( FeralBody ) ? type.ToString() : FeralBody.Trim();
			_ownBodyHas = FeralBodies.TryGetValue( key, out _ownBodyRow ) && Model.Load( _ownBodyRow.Body ) is { IsError: false };
			if ( _ownBodyObject.IsValid() )
				_ownBodyObject.Destroy();
		}

		var limp = (_ownBodyRagdoll ??= Components.Get<EntityRagdoll>()) is { IsValid: true, Physics: { IsValid: true, Enabled: true } };
		var far = (_ownBodyLocomotion ??= Components.Get<EntityLocomotion>()) is { IsValid: true, AnimLodActive: true };
		var show = _ownBodyHas && !far;
		if ( show && !_ownBodyObject.IsValid() )
			CreateOwnBody();
		if ( !limp && _ownLimpState != OwnLimpNone )
			EndOwnBodyLimp();
		if ( limp )
			ReleaseOwnBodyHitStop();   // a body that goes limp mid hit stop never runs DriveOwnBody again to put its rate back
		if ( limp && show && !PoseOwnBodyFromRagdoll( _ownBodyRagdoll.Physics ) )
			show = false;
		if ( show != _ownBodyShown )
		{
			_ownBodyShown = show;
			if ( _ownBodyObject.IsValid() )
				_ownBodyObject.Enabled = show;
			foreach ( var renderer in _ownBodyHidden )
			{
				if ( renderer.IsValid() && renderer.SceneObject is { } so )
					so.RenderingEnabled = !show;
			}
		}

		if ( show && !limp )
			DriveOwnBody( now );
	}

	// ---- limp: this body follows the engine ragdoll ----

	/// <summary>This body's bones that follow an engine ragdoll bone, each with the engine bones to try in order (the
	/// citizen skeleton's names); every other bone follows the nearest of these above it.</summary>
	internal static readonly Dictionary<string, string[]> OwnLimpAnchors = new( StringComparer.OrdinalIgnoreCase )
	{
		["hips"] = new[] { "pelvis" },
		["spine_01"] = new[] { "spine_0", "pelvis" },
		["spine_02"] = new[] { "spine_1", "spine_0", "pelvis" },
		["chest"] = new[] { "spine_2", "spine_1", "spine_0" },
		["neck"] = new[] { "neck_0", "head", "spine_2" },
		["head"] = new[] { "head", "neck_0" },
		["clavicle_l"] = new[] { "clavicle_L", "spine_2" },
		["clavicle_r"] = new[] { "clavicle_R", "spine_2" },
		["upperarm_l"] = new[] { "arm_upper_L" },
		["upperarm_r"] = new[] { "arm_upper_R" },
		["forearm_l"] = new[] { "arm_lower_L" },
		["forearm_r"] = new[] { "arm_lower_R" },
		["hand_l"] = new[] { "hand_L", "arm_lower_L" },
		["hand_r"] = new[] { "hand_R", "arm_lower_R" },
		["thigh_l"] = new[] { "leg_upper_L" },
		["thigh_r"] = new[] { "leg_upper_R" },
		["shin_l"] = new[] { "leg_lower_L" },
		["shin_r"] = new[] { "leg_lower_R" },
		["foot_l"] = new[] { "ankle_L", "leg_lower_L" },
		["foot_r"] = new[] { "ankle_R", "leg_lower_R" },
	};

	const int OwnLimpNone = 0;
	const int OwnLimpPinned = 1;
	const int OwnLimpFailed = 2;

	/// <summary>One pinned bone: its place in its anchor's frame (position and rotation, no scale: the ragdoll's bone objects
	/// may not carry the root's scale), and its world scale as it stood. The anchor is a ragdoll body's object, or - with no
	/// <see cref="Anchor"/> - the engine body's bone <see cref="EngineBone"/> as the ragdoll leaves it.</summary>
	readonly record struct OwnLimpPin( BoneCollection.Bone Bone, GameObject Anchor, BoneCollection.Bone EngineBone, Vector3 LocalPosition, Rotation LocalRotation, Vector3 Scale );

	readonly List<OwnLimpPin> _ownLimpPins = new();
	int _ownLimpState;

	/// <summary>
	/// Every peer, each limp frame: place this body's bones on the ragdoll. The first frame pins them (both bodies' animated
	/// poses, which still stand together); false when they cannot be pinned, so the engine human shows instead.
	/// <para>Mark playtest notes 2026-12-28: "John is seeing the scav turn back into the s&amp;box model when they die instead
	/// of ragdolling" - on a joined client. A client's copy of the ragdoll is switched on from the synced
	/// <see cref="EntityRagdoll.ShownDown"/> and is fed the host's streamed bone transforms; this pin needed the ragdoll's
	/// body objects, and until they existed (or for good, when the client's copy never made them) it returned false, which
	/// shows the engine human, the s&amp;box citizen. With no body objects it now pins to the engine body's own bones, which
	/// the ragdoll poses on every peer, so the client's scav falls as a scav too, from the first limp frame.</para>
	/// </summary>
	bool PoseOwnBodyFromRagdoll( ModelPhysics physics )
	{
		if ( _ownLimpState == OwnLimpFailed )
			return false;
		if ( _ownBody is null || !_ownBody.IsValid() || physics is null || !physics.IsValid() )
			return false;

		if ( _ownLimpState == OwnLimpNone )
		{
			_ownLimpState = PinOwnBodyToRagdoll( physics ) ? OwnLimpPinned : OwnLimpFailed;
			if ( _ownLimpState == OwnLimpFailed )
			{
				Log.Info( $"[Ragdoll] {GameObject.Name}: own body could not follow the ragdoll, showing the engine body" );
				return false;
			}
		}

		var world = _ownBody.WorldTransform;
		var engine = _body;
		foreach ( var pin in _ownLimpPins )
		{
			Transform anchor;
			if ( pin.Anchor is not null )
			{
				if ( !pin.Anchor.IsValid() )
					continue;
				anchor = new Transform( pin.Anchor.WorldPosition, pin.Anchor.WorldRotation );
			}
			else if ( engine is null || !engine.IsValid() || !engine.TryGetBoneTransform( pin.EngineBone.Name, out anchor ) )
				continue;

			var placed = new Transform( anchor.Position + anchor.Rotation * pin.LocalPosition, anchor.Rotation * pin.LocalRotation, pin.Scale );
			_ownBody.SetBoneTransform( pin.Bone, world.ToLocal( placed ) );
		}

		return true;
	}

	bool PinOwnBodyToRagdoll( ModelPhysics physics )
	{
		_ownLimpPins.Clear();
		var engine = _body;
		if ( engine is null || !engine.IsValid() || _ownBody.Model is null || engine.Model is null )
			return false;

		// The ragdoll's bodies sit on GameObjects named after their bones.
		var bodies = new Dictionary<string, GameObject>( StringComparer.OrdinalIgnoreCase );
		foreach ( var body in physics.Bodies )
		{
			var rb = body.Component;
			if ( rb is not null && rb.IsValid() && rb.GameObject.IsValid() )
				bodies.TryAdd( rb.GameObject.Name, rb.GameObject );
		}

		// No body objects (a client's copy of the ragdoll): anchor on the engine body's bones instead, which the ragdoll poses
		var onBones = bodies.Count == 0;
		var engineBones = engine.Model.Bones;
		foreach ( var bone in _ownBody.Model.Bones.AllBones )
		{
			// The nearest anchored bone at or above this one, and its engine ragdoll bone.
			GameObject anchor = null;
			BoneCollection.Bone engineBone = null;
			for ( var up = bone; up is not null && engineBone is null; up = up.Parent )
			{
				if ( !OwnLimpAnchors.TryGetValue( up.Name, out var candidates ) )
					continue;
				foreach ( var name in candidates )
				{
					if ( engineBones.GetBone( name ) is not { } eb )
						continue;
					GameObject go = null;
					if ( !onBones && !bodies.TryGetValue( name, out go ) )
						continue;
					anchor = go;
					engineBone = eb;
					break;
				}
			}

			if ( engineBone is null )
				continue;
			if ( !TryGetLimpPose( engine, engineBone, out var enginePose ) || !TryGetLimpPose( _ownBody, bone, out var ownPose ) )
				continue;
			var inverse = enginePose.Rotation.Inverse;
			_ownLimpPins.Add( new OwnLimpPin( bone, anchor, engineBone, inverse * (ownPose.Position - enginePose.Position),
				inverse * ownPose.Rotation, ownPose.Scale ) );
		}

		return _ownLimpPins.Count > 0;
	}

	/// <summary>A bone's animated pose in world space as the body stands now (the getter's pose belongs to the scene model's
	/// last update; rebased the way <c>PlayerAnimation.WingsuitMembrane</c> does).</summary>
	static bool TryGetLimpPose( SkinnedModelRenderer renderer, BoneCollection.Bone bone, out Transform pose )
	{
		if ( !renderer.TryGetBoneTransformAnimation( bone, out pose ) )
			return false;
		if ( renderer.SceneModel is { } sceneModel )
			pose = renderer.WorldTransform.ToWorld( sceneModel.Transform.ToLocal( pose ) );
		return true;
	}

	/// <summary>Standing again: this body's own animation takes its bones back.</summary>
	void EndOwnBodyLimp()
	{
		_ownLimpState = OwnLimpNone;
		_ownLimpPins.Clear();
		if ( _ownBody is not null && _ownBody.IsValid() )
			_ownBody.SceneModel?.ClearBoneOverrides();
	}

	void CreateOwnBody()
	{
		_ownBodyHidden.Clear();
		foreach ( var renderer in _body.GameObject.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			_ownBodyHidden.Add( renderer );      // the engine human and what is bone-merged on it

		_ownBodyObject = new GameObject( true, "OwnBody" );
		_ownBodyObject.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_ownBodyObject.Parent = _body.GameObject;
		_ownBodyObject.LocalPosition = Vector3.Zero;
		_ownBodyObject.LocalRotation = Rotation.Identity;
		_ownBody = _ownBodyObject.Components.Create<SkinnedModelRenderer>();
		_ownBody.Model = Model.Load( _ownBodyRow.Body );
		if ( !string.IsNullOrEmpty( _ownBodyRow.Gear ) && Model.Load( _ownBodyRow.Gear ) is { IsError: false } )
			PlayerModelDemo.Dress( _ownBody, new[] { _ownBodyRow.Gear } );

		EquipmentProfileData profile = null;
		EquipmentCatalog.TryGet( WeaponProfileId, out profile );
		_ownBodySet = profile is null ? 5 : PlayerStrikeBlade.WeaponSet( profile.WeaponClass, profile.HeldModel );
		_ownBodyGripUp = PlayerStrikeBlade.GripUpUnits( _ownBodySet );
		_ownBodyLastPos = WorldPosition;
		_ownBodyVelocity = Vector3.Zero;
		_ownBodyShown = false;
	}

	void DriveOwnBody( double now )
	{
		var model = _ownBody;
		var delta = Time.Delta;
		TickOwnBodyHitStop( model, delta );
		if ( delta > 1e-5f )
		{
			var measured = (WorldPosition - _ownBodyLastPos) / delta;
			_ownBodyVelocity = Vector3.Lerp( _ownBodyVelocity, measured, Math.Clamp( delta * 12f, 0f, 1f ) );
		}

		_ownBodyLastPos = WorldPosition;
		var facing = _body.WorldRotation;
		var flat = _ownBodyVelocity.WithZ( 0f );
		var speed = flat.Length / OwnBodyUnitsPerMeter;
		model.Set( "move_x", Vector3.Dot( flat, facing.Right ) / OwnBodyUnitsPerMeter );
		model.Set( "move_y", Vector3.Dot( flat, facing.Forward ) / OwnBodyUnitsPerMeter );
		model.Set( "duck", 0f );
		// a special move plays its whole-body clip (EntityBrain.Specials.cs); 0 is the normal graph
		var special = (_ownBodyBrain ??= Components.Get<EntityBrain>())?.SpecialMove ?? EntityBrain.SpecialNone;
		model.Set( "body", special == EntityBrain.SpecialCall ? OwnBodySpecialClip( "feral_call" )
			: special == EntityBrain.SpecialBash ? OwnBodySpecialClip( "feral_bash" ) : 0 );
		model.Set( "upper", 0 );

		// the swing, from what this component presents on the engine body: 0 left, 1 right, 2 overhead
		var guard = _appliedGuard == 1;
		var cocked = !guard && SwordCocked;
		var striking = now < _strikeEndsAt;
		var type = SwingAttackType;
		var side = type == MeleeAttackTypes.Left ? 0 : type == MeleeAttackTypes.Forward ? 2 : 1;
		int pose = 0, attack = 0, upcoming = 0;
		if ( striking )
		{
			pose = 3 + side;
			attack = 1 + side;
		}
		else if ( cocked )
		{
			pose = 3 + side;
			upcoming = 1 + side;
		}
		else if ( now < _hitFlinchUntil )
		{
			pose = 2;   // the flinch of a landed hit (combat feel, ShowHitFlinch): the player model's stunned pose
		}
		else if ( guard )
		{
			pose = 6 + Math.Clamp( _appliedGuardDir, 0, 2 );
		}
		else if ( now < _combatStanceUntil )
		{
			pose = 1;
		}

		var loose = pose == 0 && attack == 0 ? MathX.Clamp( speed / 3f, 0f, 1f ) * (_ownBodySet is 3 or 4 ? 0.2f : 0.55f) : 0f;
		var planted = pose is >= 1 and <= 10 ? 1f - MathX.Clamp( speed / 1.5f, 0f, 1f ) : 0f;
		_ownBodyPlanted = MathX.Approach( _ownBodyPlanted, planted, delta * 7f );
		_ownBodyLoose = MathX.Approach( _ownBodyLoose, loose, delta * 4f );
		model.Set( "planted", _ownBodyPlanted );
		model.Set( "loose", _ownBodyLoose );

		_ownBodyStrike = attack != 0 ? 1f : MathX.Approach( _ownBodyStrike, 0f, delta / OwnBodyStrikeOutSeconds );
		// A blocked swing's bounce (CombatBounce) keeps the strike fully shown while it kicks back; a new strike ends it.
		if ( attack != 0 )
			_ownBodyBounceAt = double.NaN;
		else if ( CombatBounce.IsRunning( _ownBodyBounceAt, now ) && !cocked && now >= _hitFlinchUntil )
			_ownBodyStrike = 1f;
		if ( attack != 0 && attack != _ownBodyAttackShown )
		{
			_ownBodyStrikeStartAt = _strikeEndsAt - StrikeClipSeconds;
			_ownBodyStrikeType = type;
			_ownBodyRelease = Combat is not null && Combat.IsValid() ? MeleeAttackPath.GetActiveDurationSeconds( Combat ) : 0f;
		}

		if ( attack != 0 )
			_ownBodyAttackShown = attack;
		else if ( _ownBodyStrike <= 0f )
		{
			_ownBodyAttackShown = 0;
			_ownBodyBounceAt = double.NaN;
		}

		var strikeSince = double.IsNaN( _ownBodyBounceAt )
			? (float)(now - _ownBodyStrikeStartAt)
			: CombatBounce.Playhead( _ownBodyBounceAt, now, _ownBodyBounceFrom );
		if ( _ownBodyAttackShown != 0
		     && PlayerStrikeBlade.TryPlayhead( _ownBodySet, false, _ownBodyStrikeType,
			     strikeSince, _ownBodyRelease, out var playhead ) )
			model.Set( "swing", playhead );

		model.Set( "weapon", _ownBodySet );
		model.Set( "pose", pose );
		var cockedWind = OwnBodyCockedWind( now );
		model.Set( "wind", striking ? OwnBodyWindLight : cocked ? cockedWind : _ownBodyWindShown );
		if ( cocked )
			_ownBodyWindShown = cockedWind;
		else if ( striking )
			_ownBodyWindShown = OwnBodyWindLight;
		var warming = _ownBodyAttackShown == 0 && upcoming != 0;
		if ( warming )
			model.Set( "swing", 0f );
		model.Set( "attack", warming ? upcoming : _ownBodyAttackShown );
		model.Set( "strike", warming ? 0.001f : _ownBodyStrike * _ownBodyStrike * (3f - 2f * _ownBodyStrike) );
	}

	float _ownBodyWindShown;
	/// <summary>A blocked swing's bounce on this body (<see cref="CombatBounce"/>): when it started (NaN: none) and the strike
	/// playhead at the contact.</summary>
	double _ownBodyBounceAt = double.NaN;
	float _ownBodyBounceFrom;
	/// <summary>The flinch of a landed hit shows the stunned pose until then (combat feel, <see cref="ShowHitFlinch"/>).</summary>
	double _hitFlinchUntil;
	/// <summary>The hit stop set this body's playback rate to 0 (<see cref="CombatHitStop"/>), and what it was before.</summary>
	bool _ownBodyHitStopSet;
	float _ownBodyRateBeforeHitStop = 1f;

	/// <summary>Every peer, a landed hit on this feral (combat feel, Mark 2026-12-27): it flinches into the stunned pose for
	/// <paramref name="seconds"/> (its swing was already cut on the host). Its own body only; the engine body far off does not.</summary>
	internal void ShowHitFlinch( float seconds )
	{
		_hitFlinchUntil = Math.Max( _hitFlinchUntil, Time.NowDouble + Math.Max( 0f, seconds ) );
	}

	/// <summary>Every peer, the cut on contact of this feral's blocked swing: its drawn blade bounces back off the guard
	/// from where it is now (<see cref="CombatBounce"/>, Mark 2026-12-27).</summary>
	void BeginOwnBodyBounce( double now )
	{
		if ( !GameHacks.CombatFeelOn( CombatFeelPart.BlockBounce ) || !OwnBodyShown || _ownBodyAttackShown == 0 )
			return;

		_ownBodyBounceAt = now;
		_ownBodyBounceFrom = Math.Max( 0f, (float)(now - _ownBodyStrikeStartAt) );
	}

	/// <summary>The hit stop (<see cref="CombatHitStop"/>): rate 0 and the strike clock pushed on while frozen, rate back after.</summary>
	void TickOwnBodyHitStop( SkinnedModelRenderer model, float delta )
	{
		var frozen = GameHacks.CombatFeelOn( CombatFeelPart.HitStop ) && CombatHitStop.IsFrozen( GameObject );
		if ( frozen )
		{
			if ( !_ownBodyHitStopSet )
			{
				_ownBodyHitStopSet = true;
				_ownBodyRateBeforeHitStop = model.PlaybackRate > 1e-3f ? model.PlaybackRate : 1f;
				model.PlaybackRate = 0f;
			}

			_ownBodyStrikeStartAt += delta;
			if ( !double.IsNaN( _ownBodyBounceAt ) )
				_ownBodyBounceAt += delta;
			if ( _hitFlinchUntil > Time.NowDouble )
				_hitFlinchUntil += delta;
			return;
		}

		ReleaseOwnBodyHitStop();
	}

	/// <summary>Give the body back the playback rate the hit stop took (only if nothing else changed it since).</summary>
	void ReleaseOwnBodyHitStop()
	{
		if ( !_ownBodyHitStopSet )
			return;

		_ownBodyHitStopSet = false;
		if ( _ownBody is not null && _ownBody.IsValid() && _ownBody.PlaybackRate <= 1e-3f )
			_ownBody.PlaybackRate = _ownBodyRateBeforeHitStop;
	}
	EntityBrain _ownBodyBrain;
	static System.Collections.Generic.Dictionary<string, int> _ownBodySpecialClips;

	static int OwnBodySpecialClip( string name )
	{
		_ownBodySpecialClips ??= PlayerModelDemo.ReadIndices( "body" );
		return _ownBodySpecialClips.TryGetValue( name, out var index ) ? index : 0;
	}

	/// <summary>After animation: the sword on this body's right grip (the player model's rule: head up the grip bone, the
	/// edge on the side the clips cut with). False leaves it on the engine body's hand.</summary>
	bool TryPlaceSwordOnOwnBody()
	{
		if ( !OwnBodyShown || _sword is null || !_sword.IsValid() || !_ownBody.TryGetBoneTransform( "grip_r", out var grip ) )
			return false;

		var local = Rotation.LookAt( PlayerAnimation.OwnGripUp, PlayerAnimation.OwnGripEdge ) * Rotation.LookAt( _swordFit.HeadDir, _swordFit.EdgeDir ).Inverse;
		var rot = grip.Rotation * local;
		_sword.WorldRotation = rot;
		_sword.WorldPosition = grip.Position + grip.Rotation * (PlayerAnimation.OwnGripUp * -_ownBodyGripUp) - rot * _swordFit.ButtPoint;
		return true;
	}
}
