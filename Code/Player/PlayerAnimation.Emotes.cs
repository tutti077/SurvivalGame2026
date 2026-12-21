using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The emote wheel (Mark 2026-12-21: "Make the emote button H ... disable it in testscene1 though for now", then "use a
/// wheel"): hold <see cref="EmoteWheelAction"/> (H) and the five emotes sit on a ring round the screen centre
/// (<see cref="EmoteWheelHud"/>); move the mouse toward one and let go to play it (<see cref="PlayAction"/>, so every peer
/// sees it). Letting go in the middle picks nothing. Same feel as the augment wheel on Tab
/// (<see cref="PlayerAugments"/>): the look stops while it is open. Owner side only. It stands down in a scene where a
/// <see cref="BossSpawnButton"/> listens (testscene1, where H spawns the test boss).
/// </summary>
public partial class PlayerAnimation
{
	/// <summary>Hold to open the emote wheel (H by default; ControlActions.cs).</summary>
	public const string EmoteWheelAction = "EmoteWheel";

	/// <summary>The wheel's emotes, clockwise from the top: the action clip and the name shown.</summary>
	public static readonly (string Clip, string Name)[] EmoteWheelEntries =
	{
		("emote_wave", "Wave"),
		("emote_point", "Point"),
		("emote_cheer", "Cheer"),
		("emote_thumbs_up", "Thumbs up"),
		("emote_dance", "Dance"),
	};

	/// <summary>Mouse travel (pixels) before the wheel picks anything: inside it, letting go plays nothing.</summary>
	const float EmoteWheelDeadZonePixels = 36f;

	/// <summary>How often the scene is looked over for a boss spawn button (seconds).</summary>
	const float EmoteWheelSceneCheckSeconds = 1f;

	public bool IsEmoteWheelOpen { get; private set; }

	/// <summary>The emote the mouse points at (index into <see cref="EmoteWheelEntries"/>), or -1.</summary>
	public int EmoteWheelSelectedIndex { get; private set; } = -1;

	Vector2 _emoteWheelVector;
	PlayerController _emoteWheelController;
	bool _emoteWheelSavedLook;
	PlayerVitals _emoteVitals;
	PlayerGameMenuController _emoteMenu;
	double _emoteSceneCheckedAt = -1d;
	bool _emoteStandsDown;

	/// <summary>From <see cref="OnUpdate"/>: open, steer and close the wheel on the pawn this machine plays.</summary>
	void TickEmoteWheel()
	{
		_emoteVitals ??= Components.Get<PlayerVitals>();
		if ( _emoteVitals is null || !_emoteVitals.IsLocalInputOwnedPawn() )
		{
			if ( IsEmoteWheelOpen )
				CloseEmoteWheel( pick: false );
			return;
		}

		if ( RealTime.GlobalNow - _emoteSceneCheckedAt >= EmoteWheelSceneCheckSeconds || _emoteSceneCheckedAt < 0d )
		{
			_emoteSceneCheckedAt = RealTime.GlobalNow;
			_emoteStandsDown = EmoteWheelStandsDown();
		}

		_emoteMenu ??= Components.Get<PlayerGameMenuController>();
		var menuOpen = _emoteMenu is { IsMenuOpen: true };
		if ( !IsEmoteWheelOpen )
		{
			if ( !_emoteStandsDown && !menuOpen && !IsRagdolled && GameInput.Pressed( EmoteWheelAction ) )
				OpenEmoteWheel();
			return;
		}

		_emoteWheelVector += ReadEmoteWheelDelta();
		EmoteWheelSelectedIndex = ResolveEmoteWheelIndex( _emoteWheelVector, EmoteWheelEntries.Length );
		if ( menuOpen || _emoteStandsDown || IsRagdolled )
		{
			CloseEmoteWheel( pick: false );
			return;
		}

		if ( !GameInput.Down( EmoteWheelAction ) )
			CloseEmoteWheel( pick: true );
	}

	/// <summary>True where H already does something for testing: a scene with a live boss spawn button (testscene1).</summary>
	bool EmoteWheelStandsDown()
	{
		if ( Scene is null || !Scene.IsValid() )
			return false;

		foreach ( var button in Scene.GetAllComponents<BossSpawnButton>() )
		{
			if ( button is not null && button.Active )
				return true;
		}

		return false;
	}

	void OpenEmoteWheel()
	{
		IsEmoteWheelOpen = true;
		_emoteWheelVector = Vector2.Zero;
		EmoteWheelSelectedIndex = -1;
		_emoteWheelController = Components.Get<PlayerController>();
		if ( _emoteWheelController is not null && _emoteWheelController.IsValid() )
		{
			_emoteWheelSavedLook = _emoteWheelController.UseLookControls;
			_emoteWheelController.UseLookControls = false;
		}
	}

	void CloseEmoteWheel( bool pick )
	{
		var picked = pick ? EmoteWheelSelectedIndex : -1;
		IsEmoteWheelOpen = false;
		EmoteWheelSelectedIndex = -1;
		if ( _emoteWheelController is not null && _emoteWheelController.IsValid() )
			_emoteWheelController.UseLookControls = _emoteWheelSavedLook;
		_emoteWheelController = null;

		if ( picked >= 0 && picked < EmoteWheelEntries.Length )
			PlayAction( EmoteWheelEntries[picked].Clip );
	}

	static Vector2 ReadEmoteWheelDelta()
	{
		var delta = Input.MouseDelta;
		if ( delta.LengthSquared > 1e-6f )
			return delta;

		return Mouse.Delta;
	}

	/// <summary>Entry 0 at the top, then clockwise (the same rule as the augment wheel). Inside the dead zone: none.</summary>
	static int ResolveEmoteWheelIndex( Vector2 v, int count )
	{
		if ( count <= 0 || v.Length < EmoteWheelDeadZonePixels )
			return -1;

		var angle = MathF.Atan2( v.x, -v.y );
		if ( angle < 0f )
			angle += MathF.PI * 2f;

		var step = MathF.PI * 2f / count;
		return (int)MathF.Round( angle / step ) % count;
	}
}
