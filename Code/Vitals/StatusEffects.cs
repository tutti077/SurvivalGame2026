using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The host entry point for putting a buff / debuff on anything - a player, an animal, a raider. Sources call
/// <see cref="HostApply"/> with an effect id from <c>data/status_effects.json</c> and never touch the carriers:
/// a player gets the effect in its synced stack (<see cref="PlayerVitals"/> status partial: the HUD square, timer
/// and stat modifiers); every target with damage over time also carries a <see cref="StatusEffectTicker"/> that
/// deals it, credited to the source. Sources today: a lit campfire underfoot (<see cref="Campfire"/>), fire arrows
/// (<see cref="ArrowProjectile"/>, Deadshot: the ammo recipe's <c>statusEffect</c>), snares (<c>snared</c>: foot / bear
/// traps, bolas, Sonic Burst, Medusa Eye), the <c>status</c> hack.
/// </summary>
public static class StatusEffects
{
	/// <summary>A repeat apply that would push the expiry out by less than this is skipped (a campfire re-applies 4x a second).</summary>
	const double RefreshSlackSeconds = 0.5;

	/// <summary>
	/// Host / offline: put effect <paramref name="id"/> on <paramref name="target"/> (any object in its hierarchy)
	/// for <paramref name="seconds"/>, or the effect's <c>defaultSeconds</c> when 0. An effect already running keeps
	/// the later expiry, so a fresh fire-arrow hit restarts the 5 s burn and standing in a fire keeps it topped up.
	/// <paramref name="source"/> is credited with any damage it deals (null = the world). False when the target cannot
	/// take effects (no living player / creature) or the id is unknown. <paramref name="quiet"/> skips the effect's
	/// start sound (Sonic Burst / Medusa Eye pin with <c>snared</c> but are no trap snapping shut).
	/// </summary>
	public static bool HostApply( GameObject target, string id, Component source = null, float seconds = 0f, bool quiet = false )
		=> HostSet( target, id, source, seconds, extendOnly: true, quiet );

	/// <summary>Host / offline: like <see cref="HostApply"/>, but sets the expiry even when it is earlier (the <c>status</c> hack).</summary>
	public static bool HostSetExact( GameObject target, string id, Component source, float seconds )
		=> HostSet( target, id, source, seconds, extendOnly: false, quiet: false );

	/// <summary>Host / offline: end an effect on <paramref name="target"/> now.</summary>
	public static bool HostRemove( GameObject target, string id )
	{
		if ( !IsHost || !TryResolve( target, out var receiver, out var player ) )
			return false;

		var removed = player is not null && player.HostRemoveStatusEffect( id );
		if ( receiver.Components.Get<StatusEffectTicker>() is { } ticker && ticker.HostRemove( id ) )
			removed = true;

		return removed;
	}

	/// <summary>Whether <paramref name="target"/> has the effect. Players: every peer (synced stack). Creatures: host.</summary>
	public static bool Has( GameObject target, string id )
	{
		if ( !TryResolve( target, out var receiver, out var player ) )
			return false;

		if ( player is not null )
			return player.HasStatusEffect( id );

		return receiver.Components.Get<StatusEffectTicker>() is { } ticker && ticker.Has( id );
	}

	static bool IsHost => !Networking.IsActive || Networking.IsHost;

	static bool HostSet( GameObject target, string id, Component source, float seconds, bool extendOnly, bool quiet )
	{
		if ( !IsHost || !StatusEffectCatalog.TryGet( id, out var effect ) )
			return false;

		if ( !TryResolve( target, out var receiver, out var player ) || !CombatAuthority.IsDamageVictimAlive( receiver ) )
			return false;

		var duration = seconds > 0f ? seconds : Math.Max( 0.1f, effect.DefaultSeconds );
		// Heat Breaker augment: red-hot calves break every snare - traps and bolas hold half as long.
		if ( player is not null && IsSnared( effect.Id )
		     && player.Components.Get<PlayerAugments>() is { } augments && augments.IsAbilityOn( AugmentAbility.HeatBreaker ) )
			duration *= 0.5f;

		var expiresAt = Time.NowDouble + duration;
		var ticker = receiver.Components.Get<StatusEffectTicker>();
		var current = player?.GetStatusEffectExpiry( effect.Id ) ?? ticker?.ExpiryOrNull( effect.Id );
		if ( extendOnly && current is { } now && expiresAt - now < RefreshSlackSeconds )
			return true;

		if ( player is not null && !player.HostSetStatusEffectExpiry( effect.Id, expiresAt, extendOnly ) && current is null )
			return false;

		// Creatures have no synced stack: the ticker holds their timer. Players need it only for damage over time.
		if ( effect.DamagePerSecond > 0f || player is null )
		{
			ticker ??= receiver.Components.Create<StatusEffectTicker>();
			ticker.HostSet( receiver, player, effect, expiresAt, source, extendOnly );
		}

		if ( current is null && !quiet && !string.IsNullOrWhiteSpace( effect.ApplySound ) )
			PlayApplySound( effect.ApplySound, receiver.WorldPosition );

		return true;
	}

	static bool IsSnared( string id ) => string.Equals( id, StatusEffectCatalog.SnaredId, StringComparison.OrdinalIgnoreCase );

	/// <summary>The effect's start sound (the snare snap of a trap or a bola), heard by every peer at the victim.</summary>
	static void PlayApplySound( string path, Vector3 at )
	{
		if ( Networking.IsActive )
			RpcPlayApplySound( path, at );
		else
			PlayApplySoundLocal( path, at );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void RpcPlayApplySound( string path, Vector3 at ) => PlayApplySoundLocal( path, at );

	static void PlayApplySoundLocal( string path, Vector3 at )
	{
		var evt = ResourceLibrary.Get<SoundEvent>( path );
		if ( evt is not null )
			Sound.Play( evt, at + Vector3.Up * 8f );
	}

	/// <summary>The target's damage receiver (players, animals, raiders) and, for a player, its vitals. Trees / build pieces / vehicles never qualify.</summary>
	static bool TryResolve( GameObject target, out DamageReceiver receiver, out PlayerVitals player )
	{
		receiver = null;
		player = null;
		if ( target is null || !target.IsValid() || !CombatAuthority.TryFindDamageable( target, out var found ) || found is not DamageReceiver dmg )
			return false;

		player = CombatAuthority.ResolvePlayerVitalsForDamageReceiver( dmg );
		if ( player is null && CombatAuthority.ResolveEntityVitalsForDamageReceiver( dmg ) is null )
			return false;

		receiver = dmg;
		return true;
	}
}
