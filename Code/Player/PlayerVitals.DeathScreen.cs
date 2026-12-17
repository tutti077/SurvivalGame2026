using System;
using System.Text;
using Sandbox;

namespace Survival;

/// <summary>
/// The death screen's side of the vitals (Mark 2026-12-17 playtest notes: "We need a screen for when players die"; he
/// chose "You died", the cause, and a Respawn button that takes you to your bed or the pod). The host keeps what last hurt
/// the pawn (<see cref="HostNoteDamage"/>, from <see cref="VitalsAuthority.TryApplyDeltas"/>) and, in the death respawn,
/// tells the pawn's owner with the cause (<see cref="RpcOwnerShowDeathScreen"/>). The respawn itself is unchanged: the
/// host moves the pawn to its bed or landing spot with full pools at once, behind the screen; <see cref="DeathScreenHud"/>
/// holds the owner's controls until Respawn is pressed.
/// </summary>
public sealed partial class PlayerVitals
{
	/// <summary>A hit older than this when the pawn dies is not named as the cause.</summary>
	const double DeathCauseWindowSeconds = 10.0;

	/// <summary>Owner: the pawn died; the text is the cause ("a scav", "a fall") or empty when it is not known.</summary>
	public static event Action<PlayerVitals, string> OwnerDied;

	string _hostLastDamageCause;
	double _hostLastDamageAt = double.NegativeInfinity;
	/// <summary>Host: set around a damage whose source says nothing on its own (a fall uses the pawn itself as source).</summary>
	string _hostDamageCauseOverride;

	/// <summary>Host: remember what took health just now, for the death screen.</summary>
	internal void HostNoteDamage( Component damageSource )
	{
		_hostLastDamageAt = RealTime.GlobalNow;
		_hostLastDamageCause = _hostDamageCauseOverride ?? DescribeDamageSource( damageSource );
	}

	/// <summary>Host: the cause to show for a death now, or empty.</summary>
	string HostDeathCause() =>
		RealTime.GlobalNow - _hostLastDamageAt <= DeathCauseWindowSeconds ? _hostLastDamageCause ?? string.Empty : string.Empty;

	string DescribeDamageSource( Component source )
	{
		if ( source is null || !source.IsValid() || source.GameObject is null || !source.GameObject.IsValid() )
			return null;

		for ( var go = source.GameObject; go is not null && go.IsValid(); go = go.Parent )
		{
			if ( go.Components.Get<PlayerVitals>() is { } other )
				return other == this ? null : HubIdentity.DisplayName( go );

			if ( go.Components.Get<AnimalBrain>() is { } animal )
				return WithArticle( Words( animal.Species.ToString() ) );

			if ( go.Components.Get<EntityVitals>() is { } entity )
				return WithArticle( entity.GetDisplayName() );

			if ( go.Components.Get<ChopableTree>() is not null || go.Components.Get<ChopFallingCrown>() is not null
			     || go.Components.Get<FallingCrush>() is not null )
				return "a falling tree";

			if ( go.Components.Get<Vehicle>() is not null )
				return "a vehicle";
		}

		return null;
	}

	/// <summary>"BlackBear" → "black bear".</summary>
	static string Words( string id )
	{
		if ( string.IsNullOrWhiteSpace( id ) )
			return id;
		var sb = new StringBuilder( id.Length + 4 );
		for ( var i = 0; i < id.Length; i++ )
		{
			var c = id[i];
			if ( i > 0 && char.IsUpper( c ) )
				sb.Append( ' ' );
			sb.Append( char.ToLowerInvariant( c ) );
		}
		return sb.ToString();
	}

	static string WithArticle( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) )
			return null;
		name = name.Trim();
		// A proper name (the boss, a named feral) keeps its capital and takes no article.
		if ( char.IsUpper( name[0] ) && name.Contains( ' ' ) )
			return name.StartsWith( "The ", StringComparison.Ordinal ) ? "the" + name[3..] : name;
		var lower = char.ToLowerInvariant( name[0] ) + name[1..];
		return ( "aeiou".IndexOf( lower[0] ) >= 0 ? "an " : "a " ) + lower;
	}

	/// <summary>Host → the pawn's owner, from the death respawn: show the death screen.</summary>
	[Rpc.Owner( NetFlags.HostOnly | NetFlags.Reliable )]
	void RpcOwnerShowDeathScreen( string cause )
	{
		if ( IsProxy )
			return;
		OwnerDied?.Invoke( this, cause ?? string.Empty );
	}
}
