using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The combat feel pass (Mark 2026-12-27, after a playtest: combat "fills a void" next to a friend's faster game, but it should
/// stay slow; the friend found it hard to read. He took the proposal "feedback on every hit, not speed" whole: "Yeah can you add
/// all of these?"). Everything here is presentation on every peer except the feral tell, which the host decides
/// (<c>EntityCombat.FeralTell.cs</c>); no swing timing, damage or hit path moves. Each part has its own switch, all on by
/// default (<see cref="GameHacks.CombatFeelOn"/>, <c>combat_feel</c> and friends).
/// <list type="bullet">
/// <item><b>Impact</b> - the host sends one notice per clean hit (<see cref="ServerBroadcastCombatImpact"/>, from the swing
/// runtime's hit, after the hit sound); every peer then plays the hit stop on both bodies (<see cref="CombatHitStop"/>),
/// blood on flesh or sparks on robots and props, a deeper copy of the hit sound under it, a feral's flinch, and the camera
/// kick of whichever of the two pawns this machine drives.</item>
/// <item><b>Swing weight</b> - a heavy's swoosh is deeper and louder (<see cref="SwingSoundFor"/>); the driver's own camera
/// sways along the swing as the strike shows (<see cref="PlayerMovement.AddSwingSway"/>, from PlayerAnimation).</item>
/// <item><b>Feral tell</b> - the amber glint on the blade as a feral plants for its tell (<see cref="ServerBroadcastFeralTell"/>).</item>
/// </list>
/// Cheap on the host: one small broadcast per landed hit and one per feral tell, nothing per frame.
/// </summary>
public partial class PlayerCombat
{
	[Property, Group( "Combat — Feel" ), Title( "Hit stop: light (s)" ), Description( "Attacker and victim freeze this long on a clean light hit (presentation only)." ), Range( 0f, 0.3f ), Step( 0.01f )]
	public float HitStopSeconds { get; set; } = 0.07f;

	[Property, Group( "Combat — Feel" ), Title( "Hit stop: heavy (s)" ), Range( 0f, 0.3f ), Step( 0.01f )]
	public float HitStopHeavySeconds { get; set; } = 0.11f;

	[Property, Group( "Combat — Feel" ), Title( "Camera kick: landing a hit (deg)" ), Range( 0f, 5f ), Step( 0.1f )]
	public float KickLandDegrees { get; set; } = 0.6f;

	[Property, Group( "Combat — Feel" ), Title( "Camera kick: taking a hit (deg)" ), Range( 0f, 8f ), Step( 0.1f )]
	public float KickTakenDegrees { get; set; } = 1.6f;

	[Property, Group( "Combat — Feel" ), Title( "Camera kick: heavy (x)" ), Range( 1f, 3f ), Step( 0.05f )]
	public float KickHeavyScale { get; set; } = 1.6f;

	[Property, Group( "Combat — Feel" ), Title( "Hit flinch: feral (s)" ), Description( "A hit feral shows the stunned pose this long (its own body)." ), Range( 0f, 1f ), Step( 0.02f )]
	public float FeralFlinchSeconds { get; set; } = 0.28f;

	[Property, Group( "Combat — Feel" ), Title( "Impact layer: volume" ), Description( "The deeper copy of the hit sound under it (light; a heavy x1.4)." ), Range( 0f, 1.5f ), Step( 0.05f )]
	public float ImpactLayerVolume { get; set; } = 0.6f;

	[Property, Group( "Combat — Feel" ), Title( "Impact layer: pitch" ), Range( 0.3f, 1f ), Step( 0.02f )]
	public float ImpactLayerPitch { get; set; } = 0.6f;

	[Property, Group( "Combat — Feel" ), Title( "Blood colour" )]
	public Color HitBloodColor { get; set; } = new Color( 0.6f, 0.04f, 0.03f );

	[Property, Group( "Combat — Feel" ), Title( "Hit sparks colour (robots, props)" )]
	public Color HitSparkColor { get; set; } = new Color( 1f, 0.72f, 0.3f );

	[Property, Group( "Combat — Feel" ), Title( "Feral tell glint colour" )]
	public Color FeralTellColor { get; set; } = new Color( 1f, 0.55f, 0.15f );

	/// <summary>Impact notice flags.</summary>
	const byte ImpactHeavy = 1, ImpactPlayer = 2, ImpactFlesh = 4, ImpactRiposte = 8;

	/// <summary>Host tests: how many impact notices this component sent.</summary>
	internal int TestImpactCount { get; private set; }

	/// <summary>
	/// Host, a clean hit of this pawn's swing (not blocked, not chambered): every peer plays the impact. Skipped when every part
	/// it carries is switched off.
	/// </summary>
	internal void ServerBroadcastCombatImpact( Guid victimId, Vector3 at, bool heavy, bool riposte )
	{
		if ( !GameHacks.CombatFeelOn( CombatFeelPart.HitStop ) && !GameHacks.CombatFeelOn( CombatFeelPart.HitFx )
		     && !GameHacks.CombatFeelOn( CombatFeelPart.CameraKick ) )
			return;

		var victim = victimId == Guid.Empty ? null : Scene.Directory.FindByGuid( victimId );
		byte flags = 0;
		if ( heavy )
			flags |= ImpactHeavy;
		if ( riposte )
			flags |= ImpactRiposte;
		if ( victim.IsValid() )
		{
			var root = victim.Root ?? victim;
			if ( root.Components.Get<PlayerVitals>( FindMode.EverythingInSelfAndDescendants ) is not null )
				flags |= ImpactPlayer | ImpactFlesh;
			else if ( root.Components.Get<EntityVitals>( FindMode.EverythingInSelfAndDescendants ) is { } ev )
			{
				if ( ev.Kind != EntityKind.Robot )
					flags |= ImpactFlesh;
			}
			else if ( root.Components.Get<AnimalBrain>( FindMode.EverythingInSelfAndDescendants ) is not null )
				flags |= ImpactFlesh;
		}

		TestImpactCount++;
		if ( GameObject.Network is { Active: true } )
			RpcCombatImpact( victimId, at, flags );
		else
			PlayCombatImpactLocal( victimId, at, flags );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcCombatImpact( Guid victimId, Vector3 at, byte flags ) => PlayCombatImpactLocal( victimId, at, flags );

	void PlayCombatImpactLocal( Guid victimId, Vector3 at, byte flags )
	{
		var heavy = (flags & ImpactHeavy) != 0;
		var victim = victimId == Guid.Empty ? null : Scene.Directory.FindByGuid( victimId );
		var victimRoot = victim.IsValid() ? victim.Root ?? victim : null;

		if ( GameHacks.CombatFeelOn( CombatFeelPart.HitStop ) )
		{
			var seconds = heavy ? HitStopHeavySeconds : HitStopSeconds;
			CombatHitStop.Freeze( GameObject, seconds );
			if ( victimRoot.IsValid() )
				CombatHitStop.Freeze( victimRoot, seconds );
		}

		if ( GameHacks.CombatFeelOn( CombatFeelPart.HitFx ) )
			PlayImpactFxLocal( victimRoot, at, flags );

		if ( GameHacks.CombatFeelOn( CombatFeelPart.CameraKick ) )
		{
			// Each kick only moves the camera of the machine that drives that pawn (PlayerMovement.AddCombatKick).
			var scale = heavy ? Math.Max( 1f, KickHeavyScale ) : 1f;
			var side = SideOfHit( at );
			Components.Get<PlayerMovement>()?.AddCombatKick( KickLandDegrees * scale, side * 0.5f, landing: true );
			if ( victimRoot.IsValid() && victimRoot.Components.Get<PlayerMovement>( FindMode.EverythingInSelfAndDescendants ) is { } victimMove )
				victimMove.AddCombatKick( KickTakenDegrees * scale, -side, landing: false );
		}
	}

	/// <summary>Which side of this pawn the blade landed on: +1 its left, -1 its right (the camera rolls with it).</summary>
	float SideOfHit( Vector3 at )
	{
		var toHit = (at - WorldPosition).WithZ( 0f );
		if ( toHit.LengthSquared < 1f )
			return 0f;
		return Vector3.Dot( toHit.Normal, WorldRotation.Left ) >= 0f ? 1f : -1f;
	}

	void PlayImpactFxLocal( GameObject victimRoot, Vector3 at, byte flags )
	{
		var heavy = (flags & ImpactHeavy) != 0;
		var flesh = (flags & ImpactFlesh) != 0;

		// Blood on flesh, sparks on robots and props, back toward the striker and a little up; a riposte has its own green burst.
		if ( (flags & ImpactRiposte) == 0 && !Application.IsHeadless && ResolveSwingVfx() is { } vfx )
		{
			var normal = (WorldPosition - at).WithZ( 0f );
			normal = (normal.LengthSquared > 1e-4f ? normal.Normal : -WorldRotation.Forward) + Vector3.Up * 0.45f;
			var upm = GetPawnUnitsPerMeter();
			vfx.AddSparks( at, normal.Normal, heavy ? 8 : 5, (flesh ? 0.32f : 0.45f) * (heavy ? 1.3f : 1f) * upm,
				flesh ? 0.24f : 0.2f, Time.Now, flesh ? HitBloodColor : HitSparkColor );
		}

		// The deeper copy of the hit sound under the one the cue already played.
		if ( !Application.IsHeadless )
		{
			var cue = (flags & ImpactPlayer) != 0 ? CombatAudioCue.HitPlayer : CombatAudioCue.HitOther;
			if ( (CueOverride( cue ) ?? ResourceLibrary.Get<SoundEvent>( CueDefaultPath( cue ) )) is { } evt )
			{
				var layer = Sound.Play( evt, at );
				if ( layer is not null )
				{
					layer.Pitch = Math.Clamp( ImpactLayerPitch, 0.3f, 1f ) * (heavy ? 0.9f : 1f);
					layer.Volume = Math.Max( 0f, ImpactLayerVolume ) * (heavy ? 1.4f : 1f);
				}
			}
		}

		// A feral flinches on its own body (a player's hit reaction is already PlayerAnimation.HitReaction).
		if ( victimRoot.IsValid() && victimRoot.Components.Get<EntityCombat>( FindMode.EverythingInSelfAndDescendants ) is { } fighter )
			fighter.ShowHitFlinch( heavy ? FeralFlinchSeconds * 1.4f : FeralFlinchSeconds );
	}

	/// <summary>Host: this feral plants for its tell (EntityCombat.FeralTell.cs) - every peer plays the amber glint on its blade.</summary>
	internal void ServerBroadcastFeralTell( float seconds )
	{
		if ( GameObject.Network is { Active: true } )
			RpcPlayFeralTell( seconds );
		else
			PlayFeralTellLocal( seconds );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RpcPlayFeralTell( float seconds ) => PlayFeralTellLocal( seconds );

	void PlayFeralTellLocal( float seconds )
	{
		if ( Application.IsHeadless || ResolveSwingVfx() is not { } vfx )
			return;

		vfx.FlashColor = FeralTellColor;
		vfx.StartFlash( Math.Clamp( seconds, 0.1f, 0.6f ), Time.Now );
	}

	/// <summary>Swoosh pitch and volume: a heavy's is deeper and louder while the swing weight part is on.</summary>
	static (float Pitch, float Volume) SwingSoundFor( bool heavy ) =>
		heavy && GameHacks.CombatFeelOn( CombatFeelPart.SwingWeight ) ? (0.8f, 1.3f) : (1f, 1f);
}
