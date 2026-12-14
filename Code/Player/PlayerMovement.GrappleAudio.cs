using Sandbox;

namespace Survival;

/// <summary>
/// The grapple "thwip" (Mark 2026-12-01): one short sound when the rope attaches and the same sound when it lets go, for
/// any reason (toggle, damage, hit reaction, teleport, unequip). <see cref="GrappleAttached"/> is host-synced to every
/// peer, so each machine plays it from its own copy of that flag changing - no extra network message. The event
/// (<c>Assets/sounds/grapple/grapple_thwip.sound</c>, synthesised by <c>Tools/grapple_sounds/generate_grapple_sounds.py</c>)
/// picks one of four takes at random and adds a little random pitch.
/// </summary>
public partial class PlayerMovement
{
	[Property, Group( "Grapple" ), Title( "Thwip sound (empty = sounds/grapple/grapple_thwip)" )]
	public SoundEvent GrappleThwipSound { get; set; }

	const string GrappleThwipDefaultPath = "sounds/grapple/grapple_thwip.sound";

	/// <summary>Sound height on the pawn: about the forearm gauntlet.</summary>
	const float GrappleThwipHeightEngine = 44f;

	bool _grappleSoundWasAttached;

	/// <summary>Tests: how many thwips this machine has played for this pawn.</summary>
	internal int TestGrappleThwipCount { get; private set; }

	/// <summary>Every machine, every frame: one bool compare; plays the thwip when the rope attaches or lets go.</summary>
	void TickGrappleThwipSound()
	{
		if ( GrappleAttached == _grappleSoundWasAttached )
			return;

		_grappleSoundWasAttached = GrappleAttached;
		TestGrappleThwipCount++;

		var evt = GrappleThwipSound ?? ResourceLibrary.Get<SoundEvent>( GrappleThwipDefaultPath );
		if ( evt is null )
			return;

		Sound.Play( evt, WorldPosition + Vector3.Up * GrappleThwipHeightEngine );
	}
}
