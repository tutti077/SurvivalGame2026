using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Host-only carrier of a target's status effects outside a player's synced stack: deals each effect's
/// <c>damagePerSecond</c> in one-second ticks, credited to whoever applied it, and holds the timers of effects on
/// creatures (they have no <see cref="PlayerVitals"/>). On a player an entry lives only as long as the player's
/// stack still has the effect - water putting the fire out, death or the <c>status</c> hack end the ticks too.
/// Created by <see cref="StatusEffects.HostApply"/> on the victim's damage-receiver object and removed when its
/// last effect ends; never authored on a prefab. A creature's <c>snared</c> entry is also its pin: the entry starting
/// pins the feet (<see cref="EntityLocomotion.HostSetSnared"/>) and the entry ending, however it ends, lets go.
/// </summary>
public sealed class StatusEffectTicker : Component
{
	sealed class Entry
	{
		public string Id;
		public double ExpiresAt;
		public float DamagePerSecond;
		public float TickAccum;
		public Component Source;
	}

	readonly List<Entry> _entries = new();
	DamageReceiver _receiver;
	PlayerVitals _player;
	EntityLocomotion _locomotion;

	internal void HostSet( DamageReceiver receiver, PlayerVitals player, StatusEffectData effect, double expiresAt, Component source, bool extendOnly )
	{
		_receiver = receiver;
		_player = player;

		var entry = Find( effect.Id );
		if ( entry is null )
		{
			entry = new Entry { Id = effect.Id };
			_entries.Add( entry );
		}
		else if ( extendOnly && expiresAt <= entry.ExpiresAt )
		{
			return;
		}

		entry.ExpiresAt = expiresAt;
		entry.DamagePerSecond = Math.Max( 0f, effect.DamagePerSecond );
		// The latest source owns the kill: a second archer's fire arrow takes over the burn.
		if ( source is not null && source.IsValid() )
			entry.Source = source;

		if ( IsSnare( entry ) )
			SetSnarePin( true );
	}

	internal bool HostRemove( string id )
	{
		var entry = Find( id );
		if ( entry is null )
			return false;

		RemoveEntryAt( _entries.IndexOf( entry ) );
		return true;
	}

	bool IsSnare( Entry entry ) =>
		_player is null && string.Equals( entry.Id, StatusEffectCatalog.SnaredId, StringComparison.OrdinalIgnoreCase );

	void RemoveEntryAt( int index )
	{
		var entry = _entries[index];
		_entries.RemoveAt( index );
		if ( IsSnare( entry ) )
			SetSnarePin( false );
	}

	/// <summary>Creatures only: the snare status is the pin (players read their synced stack in <see cref="PlayerMovement"/>).</summary>
	void SetSnarePin( bool on )
	{
		_locomotion ??= Components.Get<EntityLocomotion>( FindMode.EverythingInSelfAndAncestors );
		if ( _locomotion is not null && _locomotion.IsValid() )
			_locomotion.HostSetSnared( on );
	}

	protected override void OnDestroy()
	{
		for ( var i = _entries.Count - 1; i >= 0; i-- )
			RemoveEntryAt( i );
		base.OnDestroy();
	}

	internal bool Has( string id ) => Find( id ) is { } e && Time.NowDouble < e.ExpiresAt;

	internal double? ExpiryOrNull( string id ) => Find( id )?.ExpiresAt;

	Entry Find( string id )
	{
		for ( var i = 0; i < _entries.Count; i++ )
		{
			if ( string.Equals( _entries[i].Id, id, StringComparison.OrdinalIgnoreCase ) )
				return _entries[i];
		}

		return null;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsActive && !Networking.IsHost )
			return;

		if ( _receiver is null || !_receiver.IsValid() || !CombatAuthority.IsDamageVictimAlive( _receiver ) )
		{
			Destroy();
			return;
		}

		var now = Time.NowDouble;
		var dt = Time.Delta;
		for ( var i = _entries.Count - 1; i >= 0; i-- )
		{
			var entry = _entries[i];
			var expired = now >= entry.ExpiresAt;
			// Taken off the player early (water, death, the hack): stop without the last partial tick.
			if ( !expired && _player is not null && !_player.HasStatusEffect( entry.Id ) )
			{
				RemoveEntryAt( i );
				continue;
			}

			if ( entry.DamagePerSecond > 0f )
			{
				entry.TickAccum += dt;
				// Whole seconds tick; the expiry deals the part-second left, so 2/s for 5 s is exactly 10.
				if ( entry.TickAccum >= 1f || expired )
				{
					var seconds = expired ? Math.Min( entry.TickAccum, 1f ) : 1f;
					entry.TickAccum = expired ? 0f : entry.TickAccum - 1f;
					Deal( entry, entry.DamagePerSecond * seconds );
				}
			}

			if ( expired && i < _entries.Count )
				RemoveEntryAt( i );
		}

		if ( _entries.Count == 0 )
			Destroy();
	}

	void Deal( Entry entry, float amount )
	{
		if ( amount <= 0.01f || _receiver is null || !_receiver.IsValid() )
			return;

		var source = entry.Source is not null && entry.Source.IsValid() ? entry.Source : null;
		using ( PlaytestLog.Kind( "status:" + entry.Id ) )
		{
			if ( _player is not null && _player.IsValid() )
				_player.HostApplyStatusDamage( amount, source );
			else
				_receiver.TakeDamage( amount, source );
		}
	}
}
