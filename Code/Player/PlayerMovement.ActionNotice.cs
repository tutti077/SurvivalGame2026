using Sandbox;

namespace Survival;

/// <summary>
/// The action notice: one short line in the middle of the screen that says why an action did not happen (Mark 2026-12-17:
/// "it should say "can't sleep during the day" on the screen (this can be expanded later on and used as our action informing
/// popup)"). The host decides, the owner shows it (<see cref="PlayerScreenHud"/> draws <see cref="ActionNoticeText"/>);
/// a new notice replaces the one showing.
/// </summary>
public sealed partial class PlayerMovement
{
	/// <summary>How long a notice stays up (real seconds), its last half second fading out.</summary>
	public const float ActionNoticeSeconds = 2.5f;

	/// <summary>Owner-local: the notice showing ("" = none).</summary>
	public string ActionNoticeText { get; private set; } = string.Empty;

	/// <summary>Owner-local: real time the notice went up.</summary>
	public double ActionNoticeShownAt { get; private set; } = -1000;

	/// <summary>Owner: 1 while the notice shows, fading to 0 over its last half second.</summary>
	public float ActionNotice01
	{
		get
		{
			if ( string.IsNullOrEmpty( ActionNoticeText ) )
				return 0f;
			var left = ActionNoticeSeconds - (float)( RealTime.GlobalNow - ActionNoticeShownAt );
			return left <= 0f ? 0f : System.MathF.Min( 1f, left / 0.5f );
		}
	}

	/// <summary>Host: show <paramref name="text"/> on this pawn's owner's screen.</summary>
	public void HostShowActionNotice( string text )
	{
		if ( string.IsNullOrWhiteSpace( text ) )
			return;

		if ( IsLocalMovementDriver() )
			ShowActionNoticeLocal( text );
		else if ( GameObject.Network is { Active: true } )
			RpcOwnerActionNotice( text );
	}

	/// <summary>Owner: show <paramref name="text"/> here (a check the owner makes itself).</summary>
	public void ShowActionNoticeLocal( string text )
	{
		ActionNoticeText = text ?? string.Empty;
		ActionNoticeShownAt = RealTime.GlobalNow;
	}

	[Rpc.Owner]
	void RpcOwnerActionNotice( string text )
	{
		ShowActionNoticeLocal( text );
	}
}
