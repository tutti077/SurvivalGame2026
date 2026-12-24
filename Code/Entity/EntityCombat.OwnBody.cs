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
/// type with no row, or whose model is missing, keeps the engine human; so does a body lying limp
/// (<see cref="EntityRagdoll"/> moves the engine body's bones, not this one's) or playing the far clip.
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
		var show = _ownBodyHas && !limp && !far;
		if ( show && !_ownBodyObject.IsValid() )
			CreateOwnBody();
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

		if ( show )
			DriveOwnBody( now );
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
		if ( attack != 0 && attack != _ownBodyAttackShown )
		{
			_ownBodyStrikeStartAt = _strikeEndsAt - StrikeClipSeconds;
			_ownBodyStrikeType = type;
			_ownBodyRelease = Combat is not null && Combat.IsValid() ? MeleeAttackPath.GetActiveDurationSeconds( Combat ) : 0f;
		}

		if ( attack != 0 )
			_ownBodyAttackShown = attack;
		else if ( _ownBodyStrike <= 0f )
			_ownBodyAttackShown = 0;

		if ( _ownBodyAttackShown != 0
		     && PlayerStrikeBlade.TryPlayhead( _ownBodySet, false, _ownBodyStrikeType,
			     (float)(now - _ownBodyStrikeStartAt), _ownBodyRelease, out var playhead ) )
			model.Set( "swing", playhead );

		model.Set( "weapon", _ownBodySet );
		model.Set( "pose", pose );
		model.Set( "wind", striking ? OwnBodyWindLight : cocked ? Math.Clamp( _appliedWind, 0f, OwnBodyWindLight ) : _ownBodyWindShown );
		if ( cocked )
			_ownBodyWindShown = Math.Clamp( _appliedWind, 0f, OwnBodyWindLight );
		else if ( striking )
			_ownBodyWindShown = OwnBodyWindLight;
		var warming = _ownBodyAttackShown == 0 && upcoming != 0;
		if ( warming )
			model.Set( "swing", 0f );
		model.Set( "attack", warming ? upcoming : _ownBodyAttackShown );
		model.Set( "strike", warming ? 0.001f : _ownBodyStrike * _ownBodyStrike * (3f - 2f * _ownBodyStrike) );
	}

	float _ownBodyWindShown;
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
