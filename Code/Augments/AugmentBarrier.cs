using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// A deployed augment object with health (Mark's AugmentsList sheet, 2026-12-28): the <b>Bastion</b> wall ("Deploy a
/// medium sized wall big enough to conceal 3 players behind it, takes 2s to fully deploy and blocks all incoming attacks for
/// 60s or until it receives 1000 damage") and the <b>Strata Generator</b> ("only requires 1 hit to destroy and only lasts
/// 30 seconds"). The host spawns it networked (<see cref="PlayerAugments"/>); every peer builds its own placeholder box and
/// collider in <see cref="OnStart"/> and raises it over <see cref="RiseSeconds"/>, so the wall blocks movement, sight and
/// blows on every machine. Damage reaches it through its <see cref="DamageReceiver"/> (<see cref="HostApplyDamage"/>).
/// </summary>
[Title( "Augment Barrier" )]
public sealed class AugmentBarrier : Component
{
	const string BoxModelPath = "models/dev/box.vmdl";

	/// <summary>Size in engine units on the object's own axes: x along its facing (a wall's thickness), y across, z up.</summary>
	[Property] public Vector3 SizeUnits { get; set; } = new( 12f, 120f, 100f );
	[Property] public float RiseSeconds { get; set; } = 2f;
	[Property] public Color Tint { get; set; } = new( 0.45f, 0.7f, 1f, 1f );
	/// <summary>A Strata Generator: players within <see cref="RegenRadiusUnits"/> recharge strata × (1 + <see cref="RegenBonus"/>).</summary>
	[Property] public bool IsStrataGenerator { get; set; }
	[Property] public float RegenRadiusUnits { get; set; }
	[Property] public float RegenBonus { get; set; }

	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; set; } = 1f;

	/// <summary>Host: when it goes away by itself.</summary>
	public double HostUntil { get; set; }

	static readonly List<AugmentBarrier> Generators = new();

	GameObject _visual;
	BoxCollider _collider;
	double _startedAt;
	Vector3 _modelSize = new( 50f, 50f, 50f );

	bool IsHostAuthority => GameObject.Network is not { Active: true } || Networking.IsHost;

	/// <summary>Strata recharge multiplier for a player standing at <paramref name="position"/> (1 with no generator near).</summary>
	public static float StrataRegenScaleAt( Vector3 position )
	{
		var scale = 1f;
		for ( var i = Generators.Count - 1; i >= 0; i-- )
		{
			var g = Generators[i];
			if ( g is null || !g.IsValid() )
			{
				Generators.RemoveAt( i );
				continue;
			}

			if ( Vector3.DistanceBetween( g.WorldPosition, position ) <= g.RegenRadiusUnits )
				scale = Math.Max( scale, 1f + g.RegenBonus );
		}

		return scale;
	}

	protected override void OnStart()
	{
		base.OnStart();
		_startedAt = Time.NowDouble;

		_visual = new GameObject( true, "augment_barrier_visual" );
		_visual.Parent = GameObject;
		_visual.LocalPosition = Vector3.Zero;
		_visual.LocalRotation = Rotation.Identity;
		var renderer = _visual.Components.Create<ModelRenderer>();
		renderer.Model = Model.Load( BoxModelPath );
		renderer.Tint = Tint;
		if ( renderer.Model is { IsError: false } model && model.Bounds.Size.x > 0.01f )
			_modelSize = model.Bounds.Size;

		_collider = GameObject.Components.Create<BoxCollider>();
		_collider.Static = true;

		if ( IsStrataGenerator && !Generators.Contains( this ) )
			Generators.Add( this );

		ApplyRise( RiseSeconds <= 0f ? 1f : 0.05f );
	}

	protected override void OnDestroy()
	{
		Generators.Remove( this );
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		var age = (float)(Time.NowDouble - _startedAt);
		var rise = RiseSeconds <= 0f ? 1f : Math.Clamp( age / RiseSeconds, 0.05f, 1f );
		ApplyRise( rise );

		if ( IsHostAuthority && HostUntil > 0 && Time.NowDouble >= HostUntil )
			GameObject.Destroy();
	}

	/// <summary>Grow the box and its collider up out of the ground to <paramref name="t"/> of the full height.</summary>
	void ApplyRise( float t )
	{
		var height = Math.Max( 1f, SizeUnits.z * t );
		var size = new Vector3( SizeUnits.x, SizeUnits.y, height );
		if ( _visual is not null && _visual.IsValid() )
		{
			_visual.LocalScale = new Vector3( size.x / _modelSize.x, size.y / _modelSize.y, size.z / _modelSize.z );
			_visual.LocalPosition = Vector3.Up * (height * 0.5f);
		}

		if ( _collider is not null && _collider.IsValid() )
		{
			_collider.Scale = size;
			_collider.Center = Vector3.Up * (height * 0.5f);
		}
	}

	/// <summary>Host: take a hit. Returns the damage taken; at 0 health it goes away.</summary>
	public float HostApplyDamage( float amount, Component attacker )
	{
		if ( !IsHostAuthority || amount <= 0f || Health <= 0f )
			return 0f;

		var taken = Math.Min( Health, amount );
		Health -= taken;
		if ( Health <= 0.001f )
			GameObject.Destroy();
		return taken;
	}
}
