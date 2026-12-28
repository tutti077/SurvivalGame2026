using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The augment side of the movement and bow passives from Mark's AugmentsList sheet (2026-12-28). The movement itself
/// lives on <c>PlayerMovement.AugmentPassives.cs</c>; this file holds what they pay and the bow pieces:
/// <list type="bullet">
/// <item><b>Swim Fins</b> (Feet / Toes, sheet strata 5): StrataPerSecond while swimming with the fins working
/// (<see cref="OwnerDrainWhile"/>); with an empty battery the fins stop helping.</item>
/// <item><b>Sneaky Feet</b> (1 a second while sneaking), <b>Medusa Eye</b> (3 a second while staring) and <b>Lazer
/// Eyes</b> (5 a second while the beam is on) pay their sheet strata the same way.</item>
/// <item><b>Perch Grip</b> (Feet / Toes, sheet strata 20): StrataPerUse each latch (<see cref="OwnerTryPayPerUse"/>).</item>
/// <item><b>Power Draw</b> (Arm / Forearm, sheet "heavier hits, 15s", strata 30): a trigger; for EffectSeconds every bow
/// shot hits EffectScale × as hard (<see cref="HostBowDamageScale"/>).</item>
/// <item><b>Trajectory Guide</b> (Head / Cranium, sheet "First 3m of arrow trajectory predicted"): while the bow draws,
/// the owner sees the arrow's path for its first RangeMeters (<see cref="TickTrajectoryGuideOwner"/>).</item>
/// </list>
/// </summary>
public sealed partial class PlayerAugments
{
	/// <summary>Trajectory Guide: how far along the flight the guide draws when the row names no rangeMeters.</summary>
	const float TrajectoryGuideDefaultMeters = 3f;

	[Sync( SyncFlags.FromHost )] public bool PowerDrawActive { get; private set; }
	double _hostPowerDrawUntil;
	float _hostPowerDrawScale = 1f;

	readonly System.Collections.Generic.Dictionary<AugmentAbility, float> _ownerDrainOwed = new();
	// Callers may ask several times a frame (stamina reads): only the first call of a frame pays.
	readonly System.Collections.Generic.Dictionary<AugmentAbility, (double At, bool Paid)> _ownerDrainFrame = new();
	double _ownerDrainSendAt;

	// ── paying for passives ────────────────────────────────────────────────────────────────

	/// <summary>
	/// Owner: pay <paramref name="def"/>'s StrataPerUse for one use of a passive. False when the battery cannot cover it.
	/// A row with no StrataPerUse is free.
	/// </summary>
	public bool OwnerTryPayPerUse( AugmentDefinition def )
	{
		if ( def is null || !IsLocalManagingClient() )
			return false;
		if ( def.StrataPerUse <= 0f )
			return true;
		if ( StrataCharge + 1e-3f < def.StrataPerUse )
			return false;

		if ( HasHostAuthority )
			return HostTrySpendStrataAmount( def.StrataPerUse );

		OwnerPredictStrataSpend( def.StrataPerUse );
		RpcHostPayPerUse( (int)def.ResolvedAbility );
		return true;
	}

	[Rpc.Host]
	void RpcHostPayPerUse( int ability )
	{
		if ( !AcceptsOwnerRpc() )
			return;
		// Only a passive the pawn really wears can be paid for.
		if ( !TryGetActiveDefinition( (AugmentAbility)ability, out var def ) || def.StrataPerUse <= 0f )
			return;

		HostTrySpendStrataAmount( def.StrataPerUse );
	}

	/// <summary>
	/// Owner, every frame a passive is doing its work: pay its StrataPerSecond. Returns false once the battery is empty, so
	/// the caller drops the effect. Sends twice a second through the same drain the toggles use.
	/// </summary>
	public bool OwnerDrainWhile( AugmentDefinition def, float dt )
	{
		if ( def is null || !IsLocalManagingClient() )
			return false;
		if ( def.StrataPerSecond <= 0f )
			return true;

		var ability = def.ResolvedAbility;
		var now = Time.NowDouble;
		if ( _ownerDrainFrame.TryGetValue( ability, out var last ) && last.At == now )
			return last.Paid;

		var paid = OwnerDrainNow( def, ability, dt );
		_ownerDrainFrame[ability] = (now, paid);
		return paid;
	}

	bool OwnerDrainNow( AugmentDefinition def, AugmentAbility ability, float dt )
	{
		if ( StrataCharge <= 0.05f )
			return false;

		var amount = def.StrataPerSecond * Math.Max( 0f, dt );
		_ownerDrainOwed.TryGetValue( ability, out var owed );
		_ownerDrainOwed[ability] = owed + amount;
		OwnerPredictStrataSpend( amount );

		if ( Time.NowDouble < _ownerDrainSendAt )
			return true;

		_ownerDrainSendAt = Time.NowDouble + 0.5;
		var total = 0f;
		foreach ( var v in _ownerDrainOwed.Values )
			total += v;
		_ownerDrainOwed.Clear();
		if ( total <= 0f )
			return true;

		if ( HasHostAuthority )
			HostTrySpendStrataAmount( Math.Min( total, _hostStrata ) );
		else
			RpcHostDrainStrata( total );
		return true;
	}

	// ── Power Draw ─────────────────────────────────────────────────────────────────────────

	void HostPowerDraw( AugmentDefinition def )
	{
		_hostPowerDrawScale = def.EffectScale > 1f ? Math.Min( def.EffectScale, 4f ) : 1.5f;
		_hostPowerDrawUntil = Time.NowDouble + (def.EffectSeconds > 0f ? def.EffectSeconds : 15f);
		PowerDrawActive = true;
	}

	void TickPowerDrawHost()
	{
		if ( PowerDrawActive && Time.NowDouble >= _hostPowerDrawUntil )
			PowerDrawActive = false;
	}

	/// <summary>Host: what a bow shot's damage is multiplied by right now (Power Draw), 1 without it.</summary>
	public float HostBowDamageScale() => PowerDrawActive && Time.NowDouble < _hostPowerDrawUntil ? _hostPowerDrawScale : 1f;

	// ── Trajectory Guide ───────────────────────────────────────────────────────────────────

	/// <summary>Owner, every frame: while the bow draws, a dotted line shows where the arrow flies for its first few meters.</summary>
	void TickTrajectoryGuideOwner()
	{
		if ( !TryGetActiveDefinition( AugmentAbility.TrajectoryGuide, out var def ) )
			return;

		var combat = Components.Get<PlayerCombat>();
		if ( combat is null || !combat.IsValid() || !combat.TryGetBowShotPreview( out var origin, out var velocity ) )
			return;

		var meters = def.RangeMeters > 0f ? def.RangeMeters : TrajectoryGuideDefaultMeters;
		var length = TerrainWorldUnits.MetersToEngine( meters );
		var gravity = Scene.PhysicsWorld?.Gravity ?? new Vector3( 0f, 0f, -800f );
		DrawArrowPath( origin, velocity, gravity, length );
	}

	/// <summary>Owner: the first <paramref name="lengthUnits"/> of a ballistic flight, stopping at the first thing it meets.</summary>
	void DrawArrowPath( Vector3 origin, Vector3 velocity, Vector3 gravity, float lengthUnits )
	{
		var speed = velocity.Length;
		if ( speed < 1f || lengthUnits <= 0f )
			return;

		const int steps = 12;
		var totalSeconds = lengthUnits / speed;
		var dt = totalSeconds / steps;
		var p = origin;
		var v = velocity;
		var color = new Color( 0.55f, 0.9f, 1f, 0.85f );
		for ( var i = 0; i < steps; i++ )
		{
			var next = p + v * dt + gravity * (0.5f * dt * dt);
			v += gravity * dt;
			var tr = Scene.Trace.Ray( p, next )
				.IgnoreGameObjectHierarchy( GameObject.Root )
				.WithoutTags( "trigger", "worlddrop" )
				.Run();
			// Every other segment, so it reads as a guide line and not a laser.
			if ( (i & 1) == 0 )
				DebugOverlay.Line( p, tr.Hit ? tr.HitPosition : next, color, 0f );
			if ( tr.Hit )
			{
				DebugOverlay.Sphere( new Sphere( tr.HitPosition, 2.5f ), color, 0f );
				return;
			}

			p = next;
		}
	}
}
