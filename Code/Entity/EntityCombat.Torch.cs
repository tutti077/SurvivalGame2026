using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Scavs carry their club lit as a torch (Mark 2026-12-17 playtest notes: "Can you give scavs a torch instead of a wooden
/// club? I cant see them at all"): fire and a flickering light on the club's head, so a scav shows up in the dark from
/// well off. Only the look changes: the club stays the weapon (its profile, damage and the blade hit check all still come
/// from <see cref="WeaponProfileId"/>). Built per peer like the club itself (local, not networked). The flame and light go
/// out while the head is under water.
/// </summary>
public sealed partial class EntityCombat
{
	/// <summary>Light the held weapon's head as a torch (scavT1 sets this).</summary>
	[Property, Group( "Torch" )] public bool CarriesTorch { get; set; }

	/// <summary>Reach of the torch light, metres (the player's torch is 20).</summary>
	[Property, Group( "Torch" )] public float TorchLightRadiusMeters { get; set; } = 12f;

	/// <summary>Flame size, metres (the player's torch uses 0.1).</summary>
	[Property, Group( "Torch" )] public float TorchFlameMeters { get; set; } = 0.1f;

	static readonly Color ScavTorchLightColor = new( 1f, 0.72f, 0.35f, 1f );   // the player torch's heldLight colour

	GameObject _torchFire;
	PointLight _torchLight;
	bool _torchTried;
	bool _torchDoused;
	double _nextTorchDouseProbeAt;

	/// <summary>After the club is placed in the hand: fire on its head, built once.</summary>
	void TickTorch()
	{
		if ( !CarriesTorch || _sword is null || !_sword.IsValid() )
			return;

		if ( !_torchTried )
		{
			_torchTried = true;
			BuildTorch();
		}

		if ( _torchFire is null || !_torchFire.IsValid() )
			return;

		if ( Time.NowDouble < _nextTorchDouseProbeAt )
			return;
		_nextTorchDouseProbeAt = Time.NowDouble + 0.25;
		var doused = WaterProbe.IsPointUnderWater( Scene, _torchFire.WorldPosition );
		if ( doused == _torchDoused )
			return;
		_torchDoused = doused;
		_torchFire.Enabled = !doused;
	}

	void BuildTorch()
	{
		// The club model is in world units with the sword object at scale 1, so the head is the fit's butt plus its length.
		var head = _swordFit.ButtPoint + (_swordFit.HeadDir * _swordFit.Length);

		_torchFire = new GameObject( false, "EntityTorchFire" );
		_torchFire.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_torchFire.Parent = _sword;
		_torchFire.LocalPosition = head;
		_torchFire.Tags.Add( "ignore" );

		var size = MathF.Max( 0.02f, TorchFlameMeters );
		var flames = _torchFire.Components.Create<FireFlames>( false );
		flames.HeightMeters = size * 3.4f;
		flames.BaseWidthMeters = size * 0.8f;
		flames.CoreCount = 1;
		flames.FlameCount = 4;
		flames.LickCount = 3;
		flames.EmberCount = 3;
		flames.EmberRiseMeters = size * 6f;
		flames.FlameSeconds = 0.5f;
		flames.WindLeanMeters = size * 0.5f;
		flames.Follow01 = 0.8f;   // a swung torch leaves its flame behind a little
		flames.Enabled = true;

		var lamp = new GameObject( true, "EntityTorchLight" );
		lamp.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		lamp.Parent = _torchFire;
		lamp.LocalPosition = Vector3.Up * TerrainWorldUnits.MetersToEngine( size * 1.5f );
		_torchLight = lamp.Components.Create<PointLight>();
		_torchLight.LightColor = ScavTorchLightColor;
		_torchLight.Radius = TerrainWorldUnits.MetersToEngine( MathF.Max( 0.5f, TorchLightRadiusMeters ) );
		_torchLight.Shadows = false;   // one per torch scav, out to 350 m: a shadowed point light each was 6 shadow views (2026-12-24)

		var flicker = lamp.Components.Create<FireLightFlicker>();
		flicker.Flicker01 = 0.35f;
		flicker.SpeedHz = 9f;
		flicker.RadiusSwing01 = 0.08f;
		flicker.Seed = GameObject.Id.GetHashCode() & 0xFFFF;

		_torchFire.Enabled = true;
	}
}
