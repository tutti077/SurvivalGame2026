using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// One <b>House of Mirrors</b> replica (Mark's AugmentsList sheet, 2026-12-28: "Create 5 additional replicas of the player,
/// who when hit poof into nothingness. Those replicas will attempt to evade at all costs").
/// <para>
/// The host spawns it networked from <see cref="PlayerAugments"/> (<c>PlayerAugments.Mirrors.cs</c>) and moves it: it runs
/// with the caster's own speed along its own heading (<see cref="YawOffset"/> off the caster's), turns away from any
/// creature within <see cref="FleeMeters"/>, never strays past <see cref="LeashMeters"/> from the caster and keeps to the
/// ground. Every peer draws it as a copy of the caster as the caster is drawn this frame: the same model, skin, hair, worn
/// pieces, held prop and pose, bone by bone (the way the test scene's <see cref="MirrorPlayerSystem"/> copies the player),
/// so it reads exactly like the real player. One hit of anything poofs it (<see cref="HostApplyDamage"/>). Creatures may
/// chase it like a player (<c>EntityBrain.IsValidPlayerTarget</c>).
/// </para>
/// </summary>
[Title( "Augment Decoy" )]
public sealed class AugmentDecoy : Component
{
	public const string Tag = "augment_decoy";
	const float FleeMeters = 8f;
	const float LeashMeters = 25f;
	const float MinFleeSpeedMeters = 5.5f;

	/// <summary>The caster's pawn (its root GameObject id).</summary>
	[Property] public Guid CasterId { get; set; }
	/// <summary>Degrees between the caster's heading and this replica's.</summary>
	[Property] public float YawOffset { get; set; }

	/// <summary>Host: when it vanishes by itself.</summary>
	public double HostUntil { get; set; }

	bool IsHostAuthority => GameObject.Network is not { Active: true } || Networking.IsHost;

	GameObject _caster;
	SkinnedModelRenderer _body;
	string _bodyPath;
	string _lookKey;
	readonly Dictionary<ModelRenderer, ModelRenderer> _copies = new();
	Vector3 _hostVelocity;
	bool _gone;

	protected override void OnStart()
	{
		base.OnStart();
		GameObject.Tags.Add( Tag );
		// A body to hit, about a pawn's size; it pushes nothing around.
		var capsule = GameObject.Components.Get<CapsuleCollider>() ?? GameObject.Components.Create<CapsuleCollider>();
		capsule.Start = Vector3.Up * 14f;
		capsule.End = Vector3.Up * 60f;
		capsule.Radius = 14f;
		capsule.IsTrigger = false;
		capsule.Static = true;
	}

	protected override void OnDestroy()
	{
		foreach ( var copy in _copies.Values )
		{
			if ( copy.IsValid() )
				copy.GameObject.Destroy();
		}

		_copies.Clear();
		base.OnDestroy();
	}

	GameObject ResolveCaster()
	{
		if ( _caster is null || !_caster.IsValid() )
			_caster = Scene.Directory.FindByGuid( CasterId );
		return _caster;
	}

	protected override void OnUpdate()
	{
		var caster = ResolveCaster();
		if ( IsHostAuthority )
		{
			if ( caster is null || !caster.IsValid() || Time.NowDouble >= HostUntil
			     || caster.Components.Get<PlayerVitals>() is { } vitals && vitals.CurrentHealth <= 0.001f )
			{
				HostPoof( null );
				return;
			}

			TickHostMotion( caster, Time.Delta );
		}

		if ( caster is not null && caster.IsValid() )
			DrawAsCaster( caster );
	}

	// ── host ──────────────────────────────────────────────────────────────────────────────

	/// <summary>Host: any hit at all poofs it (the attacker is told nothing more).</summary>
	public float HostApplyDamage( float amount, GameObject attacker )
	{
		if ( !IsHostAuthority || _gone )
			return 0f;

		HostPoof( attacker );
		return Math.Max( 0f, amount );
	}

	void HostPoof( GameObject attacker )
	{
		if ( _gone )
			return;

		_gone = true;
		ResolveCaster()?.Components.Get<PlayerAugments>()?.HostDecoyPoofed( WorldPosition + Vector3.Up * 36f );
		GameObject.Destroy();
	}

	void TickHostMotion( GameObject caster, float dt )
	{
		if ( dt <= 0f )
			return;

		var u = TerrainWorldUnits.MetersToEngine( 1f );
		var casterVelocity = caster.Components.Get<PlayerController>() is { IsValid: true } pc ? pc.Velocity.WithZ( 0f ) : Vector3.Zero;
		var turn = Rotation.FromYaw( YawOffset );
		var want = turn * casterVelocity;

		// Evade at all costs: anything alive and hostile close by sends it running straight away.
		var flee = Vector3.Zero;
		var fleeRange = FleeMeters * u;
		foreach ( var brain in Scene.GetAllComponents<EntityBrain>() )
		{
			if ( brain is null || !brain.IsValid() || !brain.Enabled )
				continue;
			var away = (WorldPosition - brain.WorldPosition).WithZ( 0f );
			var d = away.Length;
			if ( d < 1f || d > fleeRange )
				continue;
			flee += away / d * (1f - d / fleeRange);
		}

		if ( flee.LengthSquared > 1e-4f )
		{
			var speed = Math.Max( casterVelocity.Length, MinFleeSpeedMeters * u );
			want = flee.Normal * speed;
		}

		// Never run off out of the fight.
		var fromCaster = (WorldPosition - caster.WorldPosition).WithZ( 0f );
		if ( fromCaster.Length > LeashMeters * u && Vector3.Dot( want, fromCaster ) > 0f )
			want -= fromCaster.Normal * Vector3.Dot( want, fromCaster.Normal );

		_hostVelocity = Vector3.Lerp( _hostVelocity, want, Math.Clamp( dt * 8f, 0f, 1f ) );
		var step = _hostVelocity * dt;
		var pos = WorldPosition;
		if ( step.LengthSquared > 0.01f )
		{
			var chest = pos + Vector3.Up * 36f;
			var wall = Scene.Trace.Ray( chest, chest + step + step.Normal * 16f )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "trigger", Tag, "worlddrop" )
				.Run();
			if ( !wall.Hit )
				pos += step;
		}

		// Keep to the ground.
		var from = pos + Vector3.Up * 40f;
		var ground = Scene.Trace.Ray( from, from + Vector3.Down * 200f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger", Tag, "worlddrop" )
			.Run();
		if ( ground.Hit )
			pos = pos.WithZ( ground.HitPosition.z );

		WorldPosition = pos;

		var yaw = _hostVelocity.WithZ( 0f ).LengthSquared > 100f
			? Rotation.LookAt( _hostVelocity.WithZ( 0f ).Normal, Vector3.Up ).Yaw()
			: caster.WorldRotation.Yaw() + YawOffset;
		WorldRotation = Rotation.FromYaw( yaw );
	}

	// ── every peer: look like the caster ─────────────────────────────────────────────────

	void DrawAsCaster( GameObject caster )
	{
		var anim = caster.Components.Get<PlayerAnimation>();
		var source = anim?.MirrorSourceBody;
		if ( source is null || source.Model is null )
			return;   // the caster is between models: hold the last pose

		if ( !_body.IsValid() || _bodyPath != anim.MirrorSourcePath )
			BuildBody( source, anim.MirrorSourcePath );

		var sourceRoot = source.WorldTransform;
		// The body sits where the caster's body sits relative to the caster, turned to this replica's facing.
		var casterRoot = new Transform( caster.WorldPosition, Rotation.FromYaw( caster.WorldRotation.Yaw() ), 1f );
		var myRoot = new Transform( WorldPosition, WorldRotation, 1f );
		_body.GameObject.WorldTransform = myRoot.ToWorld( casterRoot.ToLocal( sourceRoot ) );
		var bodyRoot = _body.GameObject.WorldTransform;

		ApplyLook( anim );
		foreach ( var bone in source.Model.Bones.AllBones )
		{
			if ( source.TryGetBoneTransform( bone.Name, out var drawn ) )
				_body.SetBoneTransform( bone, sourceRoot.ToLocal( drawn ) );
		}

		CopyAttached( source, sourceRoot, bodyRoot );
	}

	GameObject CreateLocalChild( string name )
	{
		var go = Scene.CreateObject();
		go.Name = name;
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.SetParent( GameObject );
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		return go;
	}

	void BuildBody( SkinnedModelRenderer source, string path )
	{
		foreach ( var copy in _copies.Values )
		{
			if ( copy.IsValid() )
				copy.GameObject.Destroy();
		}

		_copies.Clear();
		if ( _body.IsValid() )
			_body.GameObject.Destroy();

		_lookKey = null;
		_body = CreateLocalChild( "Decoy Body" ).Components.Create<SkinnedModelRenderer>();
		_body.Model = source.Model;
		_body.UseAnimGraph = false;
		_body.CreateBoneObjects = false;
		_body.RenderType = ModelRenderer.ShadowRenderType.On;
		_bodyPath = path;
	}

	void ApplyLook( PlayerAnimation anim )
	{
		var look = anim.MirrorSourceLook;
		var key = $"{_bodyPath}#{look.Key}";
		if ( key == _lookKey )
			return;

		_lookKey = key;
		CharacterLook.ApplySkin( _body, _bodyPath, look.SkinTone );
		foreach ( var (from, copy) in _copies )
		{
			if ( from.IsValid() && copy is SkinnedModelRenderer hair && from.GameObject.Name == "Hair" )
				CharacterLook.SetHairColor( hair, look.HairColor );
		}
	}

	/// <summary>Hair, worn pieces and the held prop under the caster's model, copied on.</summary>
	void CopyAttached( SkinnedModelRenderer source, Transform sourceRoot, Transform bodyRoot )
	{
		var seen = new HashSet<ModelRenderer>();
		foreach ( var from in source.GameObject.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( !from.IsValid() || from == source || from.Model is null )
				continue;

			seen.Add( from );
			var merged = from is SkinnedModelRenderer skinned && skinned.BoneMergeTarget == source;
			if ( !_copies.TryGetValue( from, out var copy ) || !copy.IsValid() || copy.Model != from.Model )
			{
				if ( copy.IsValid() )
					copy.GameObject.Destroy();
				copy = CreateCopy( from, merged );
				_copies[from] = copy;
				_lookKey = null;
			}

			copy.Enabled = from.Enabled && from.GameObject.Active;
			copy.Tint = from.Tint;
			copy.MaterialOverride = from.MaterialOverride;
			if ( !merged )
				copy.GameObject.WorldTransform = bodyRoot.ToWorld( sourceRoot.ToLocal( from.WorldTransform ) );
		}

		foreach ( var gone in _copies.Keys.Where( k => !seen.Contains( k ) ).ToList() )
		{
			if ( _copies[gone].IsValid() )
				_copies[gone].GameObject.Destroy();
			_copies.Remove( gone );
		}
	}

	ModelRenderer CreateCopy( ModelRenderer from, bool merged )
	{
		var go = CreateLocalChild( "Decoy " + from.GameObject.Name );
		ModelRenderer copy;
		if ( merged )
		{
			var skinned = go.Components.Create<SkinnedModelRenderer>();
			skinned.Model = from.Model;
			skinned.UseAnimGraph = false;
			skinned.BoneMergeTarget = _body;
			copy = skinned;
		}
		else if ( from is SkinnedModelRenderer )
		{
			var skinned = go.Components.Create<SkinnedModelRenderer>();
			skinned.Model = from.Model;
			copy = skinned;
		}
		else
		{
			copy = go.Components.Create<ModelRenderer>();
			copy.Model = from.Model;
		}

		copy.MaterialGroup = from.MaterialGroup;
		copy.BodyGroups = from.BodyGroups;
		copy.RenderType = ModelRenderer.ShadowRenderType.On;
		return copy;
	}
}
