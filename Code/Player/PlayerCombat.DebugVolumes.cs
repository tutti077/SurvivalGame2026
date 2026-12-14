using System;
using Sandbox;

namespace Survival;

/// <summary>
/// Combat debug volumes, Settings > Dev tools (Mark 2026-11-25: "so we can see where swords damage is actually being
/// applied, where blocks block, and where the players hitbox actually is"). Three per-machine toggles on
/// <see cref="DevToolsSettings"/>; every draw reads state combat already holds - no trace is added to draw.
/// <list type="bullet">
/// <item><b>Damage</b>: each frame of a release, the two capsules the host sphere-sweeps (blade tip and heel, last frame to
/// this one, radius <see cref="MeleeHitVolumeThickness"/>) and the swing pivot → tip ray (<see cref="MeleeAttackSweep"/>);
/// red on the machine that deals the damage (host / offline), orange on a client, which draws its own replay of the
/// host's swing. The host's real contact points come to every peer on the hit / block sound cue.</item>
/// <item><b>Block</b>: while a pawn's guard is up, the front-arc body shell a blade must enter before the body
/// (<see cref="MeleeBlockPath"/>; green once the guard covers, yellow while it rises) and the physical guard bar with its
/// catch radius (<see cref="MeleeGuardGeometry.GetGuardBarAt"/>, cyan).</item>
/// <item><b>Hitbox</b>: every solid collider under each combat pawn - what the sweep's solid trace hits (no model in the
/// project carries hitboxes, so the <c>UseHitboxes</c> pass finds none and the colliders are the hitbox).</item>
/// </list>
/// </summary>
public partial class PlayerCombat
{
	/// <summary>How long one frame of the damage sweep and a contact marker stay on screen.</summary>
	const float DebugVolumeHoldSeconds = 1.5f;

	static readonly Color DebugDamageColor = new( 1f, 0.18f, 0.12f, 0.9f );
	static readonly Color DebugDamageReplayColor = new( 1f, 0.6f, 0.15f, 0.75f );
	static readonly Color DebugBlockColor = new( 0.2f, 0.95f, 0.4f, 0.9f );
	static readonly Color DebugBlockRisingColor = new( 1f, 0.9f, 0.2f, 0.9f );
	static readonly Color DebugGuardBarColor = new( 0.2f, 0.85f, 1f, 0.95f );
	static readonly Color DebugHitboxColor = new( 1f, 0.3f, 0.95f, 0.8f );

	/// <summary>
	/// Swing runtime, one frame of the release: the volume the host sweeps for damage this frame (on a client, the same
	/// volume from its replay of the swing).
	/// </summary>
	void DrawDamageSweepDebug( byte attackType, Vector3 tipA, Vector3 tipB, Vector3 heelA, Vector3 heelB, bool replay )
	{
		var color = replay ? DebugDamageReplayColor : DebugDamageColor;
		var radius = Math.Max( 2f, MeleeHitVolumeThickness );
		DebugOverlay.Capsule( new Capsule( tipA, tipB, radius ), color, DebugVolumeHoldSeconds, global::Transform.Zero, true );
		DebugOverlay.Capsule( new Capsule( heelA, heelB, radius ), color, DebugVolumeHoldSeconds, global::Transform.Zero, true );

		var basis = GetMeleeCombatBasisRotation( attackType );
		var pivot = MeleeAttackPath.GetSwingPivotWorld( GameObject, this, attackType, basis );
		DebugOverlay.Line( pivot, tipB, color.WithAlpha( 0.45f ), DebugVolumeHoldSeconds, global::Transform.Zero, true );
	}

	/// <summary>Every peer, on the host's hit / block cue: where the host's sweep really made contact.</summary>
	void DrawCueDebugMarker( CombatAudioCue cue, Vector3 at )
	{
		var hit = cue is CombatAudioCue.HitPlayer or CombatAudioCue.HitOther;
		if ( hit ? !DevToolsSettings.ShowDamageVolumes : !DevToolsSettings.ShowBlockVolumes )
			return;

		var color = hit ? DebugDamageColor : DebugGuardBarColor;
		var text = cue switch
		{
			CombatAudioCue.HitPlayer or CombatAudioCue.HitOther => "hit",
			CombatAudioCue.Chamber => "chamber",
			CombatAudioCue.Parry => "parry",
			_ => "blocked"
		};
		DebugOverlay.Sphere( new Sphere( at, 4f ), color, DebugVolumeHoldSeconds, global::Transform.Zero, true );
		DebugOverlay.Text( at + Vector3.Up * 8f, text, 14f, TextFlag.Center, color, DebugVolumeHoldSeconds, true );
	}

	/// <summary>Every frame for every pawn (<see cref="TickSceneCombatVisualizations"/>): the guard and hitbox volumes, when on.</summary>
	void DrawDebugVolumes()
	{
		if ( DevToolsSettings.ShowBlockVolumes && IsAuthoritativeMeleeBlocking )
			DrawBlockVolumesDebug();

		if ( DevToolsSettings.ShowHitboxes )
			DrawHitboxesDebug();
	}

	void DrawBlockVolumesDebug()
	{
		var now = Time.NowDouble;
		var covering = now >= ServerBlockActiveFromSandbox;
		var color = covering ? DebugBlockColor : DebugBlockRisingColor;

		// The front-arc body shell (MeleeBlockPath.IsPointInsideActiveBlockFootprint): a blade line that enters it before
		// the body is a block when the guard is on the side the swing comes from.
		var half = MeleeBlockResolution.GetFrontHalfArcDegrees( this );
		var radius = MeleeBlockPath.GetBodyShellRadius( this );
		MeleeBlockPath.GetActiveBlockFootprintVerticalRange( this, 0, 0f, out var yMin, out var yMax );
		const int segments = 16;
		var prevLow = Vector3.Zero;
		var prevHigh = Vector3.Zero;
		for ( var i = 0; i <= segments; i++ )
		{
			var angle = -half + 2f * half * (i / (float)segments);
			var low = MeleeBlockPath.GetFootprintPointWorld( this, 0, angle, radius, yMin );
			var high = MeleeBlockPath.GetFootprintPointWorld( this, 0, angle, radius, yMax );
			if ( i > 0 )
			{
				DebugOverlay.Line( prevLow, low, color, 0f, global::Transform.Zero, true );
				DebugOverlay.Line( prevHigh, high, color, 0f, global::Transform.Zero, true );
			}

			if ( i % 4 == 0 )
				DebugOverlay.Line( low, high, color.WithAlpha( 0.5f ), 0f, global::Transform.Zero, true );

			prevLow = low;
			prevHigh = high;
		}

		var axisLow = MeleeBlockPath.GetFootprintPointWorld( this, 0, 0f, 0f, yMin );
		var axisHigh = MeleeBlockPath.GetFootprintPointWorld( this, 0, 0f, 0f, yMax );
		foreach ( var edge in new[] { -half, half } )
		{
			DebugOverlay.Line( axisLow, MeleeBlockPath.GetFootprintPointWorld( this, 0, edge, radius, yMin ), color, 0f, global::Transform.Zero, true );
			DebugOverlay.Line( axisHigh, MeleeBlockPath.GetFootprintPointWorld( this, 0, edge, radius, yMax ), color, 0f, global::Transform.Zero, true );
		}

		var dir = AuthoritativeMeleeBlockDirection;
		DebugOverlay.Text( axisHigh + Vector3.Up * 6f, covering ? $"guard {SwingDirs.Letter( dir )}" : $"guard {SwingDirs.Letter( dir )} rising",
			13f, TextFlag.Center, color, 0f, true );

		// The physical guard bar (MeleeGuardGeometry): any swing whose weapon line comes within the catch radius of it on
		// the way to the body is stopped, whatever side it comes from.
		if ( !MeleePhysicalGuardEnabled )
			return;

		MeleeGuardGeometry.GetGuardBarAt( this, now, out var barA, out var barB, out var catchScale );
		var catchRadius = GuardCatchRadiusMetersOrDefault * GetPawnUnitsPerMeter() * catchScale;
		if ( catchRadius > 0.5f )
			DebugOverlay.Capsule( new Capsule( barA, barB, catchRadius ), DebugGuardBarColor, 0f, global::Transform.Zero, true );
		else
			DebugOverlay.Line( barA, barB, DebugGuardBarColor, 0f, global::Transform.Zero, true );
	}

	/// <summary>Every solid collider under this pawn's root: what the melee sweep's solid trace can hit for it.</summary>
	void DrawHitboxesDebug()
	{
		foreach ( var collider in GameObject.Components.GetAll<Collider>( FindMode.EnabledInSelfAndDescendants ) )
		{
			if ( collider.IsTrigger )
				continue;

			var transform = collider.WorldTransform;
			switch ( collider )
			{
				case CapsuleCollider capsule:
					DebugOverlay.Capsule( new Capsule( capsule.Start, capsule.End, capsule.Radius ), DebugHitboxColor, 0f, transform, true );
					break;
				case BoxCollider box:
					DebugOverlay.Box( BBox.FromPositionAndSize( box.Center, box.Scale ), DebugHitboxColor, 0f, transform, true );
					break;
				case SphereCollider sphere:
					DebugOverlay.Sphere( new Sphere( sphere.Center, sphere.Radius ), DebugHitboxColor, 0f, transform, true );
					break;
				default:
					// Mesh / hull colliders: their bounds.
					DebugOverlay.Box( collider.GetWorldBounds(), DebugHitboxColor.WithAlpha( 0.5f ), 0f, global::Transform.Zero, true );
					break;
			}
		}
	}
}
