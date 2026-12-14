using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// First-time hint cards (sheet rows 138 / 229, Mark 2026-12-14: "a hint panel on first equip + pod-exit tips"): a small
/// framed card on the right, under the minimap, that explains a tool's controls the first time it is out (grapple hook,
/// a melee weapon, the bow, the build hammer) and, once the player first leaves the stasis pod, runs the getting-started
/// tips one after another. Each card shows once per player (<see cref="GameHintsStore"/>, marked seen when it appears)
/// and names the keys bound right now (<see cref="GameInput.KeyLabel"/>). Text lives in <see cref="GameHintCatalog"/>.
/// <para>
/// Owner-local UI only: built and ticked by <see cref="PlayerScreenHud"/>, which exists only for the local input-owned pawn,
/// so a proxy never shows one and the host and clients run the same path. Nothing to click and no input taken: a card
/// leaves by itself after its reading time (<see cref="GameHintCatalog.ShowSecondsFor"/>). While a menu, picker or prompt
/// owns the screen (or the pod / bed blackout is up) the card hides and its clock stops, then it comes back.
/// </para>
/// <para>
/// A tool card shows only while that tool is still out when its turn comes (scrolling past a weapon queues nothing that
/// outlives it); the grapple card waits for the Pro / Training Wheels choice. Tool cards go before the remaining tips.
/// </para>
/// </summary>
public sealed class GameHintsHud : IDisposable
{
	/// <summary>Above the minimap (1600), below the menu backdrop (1900): a menu hides the card anyway.</summary>
	public const int ZIndex = 1650;
	public const float CardWidth = 400f;
	/// <summary>Under the 180 px minimap and its zoom row (top-right, 16 px margin).</summary>
	public const float CardTop = 264f;
	public const float FadeSeconds = 0.35f;
	/// <summary>Pause between two cards.</summary>
	public const float GapSeconds = 0.6f;
	/// <summary>Out of the pod (and the view clear) this long before the first tip shows.</summary>
	public const float PodExitDelaySeconds = 1.5f;
	/// <summary>A tool must be out this long before its card queues (a hotbar scroll passes over it).</summary>
	public const float ToolSettleSeconds = 0.4f;
	const float ScanSeconds = 0.1f;

	enum Tool
	{
		Grapple,
		Melee,
		Bow,
		BuildHammer,
	}

	static readonly string[] ToolIds = { GameHintCatalog.Grapple, GameHintCatalog.Melee, GameHintCatalog.Bow, GameHintCatalog.BuildHammer };

	PlayerMovement _movement;
	PlayerEquipment _equipment;
	PlayerCombat _combat;

	Panel _card;
	Label _title;
	Label _counter;
	Panel _lines;
	Panel _timerFill;
	bool _built;

	/// <summary>Tool cards waiting for their turn, oldest first.</summary>
	readonly List<string> _pendingTools = new();
	/// <summary><c>hints_show</c> requests: shown next, seen flags untouched.</summary>
	readonly Queue<string> _forced = new();
	readonly float[] _toolOutFor = new float[ToolIds.Length];
	readonly bool[] _toolOut = new bool[ToolIds.Length];

	HintCard _current;
	/// <summary>The card up came from <c>hints_show</c>: not marked seen, stays when hints are turned off.</summary>
	bool _currentForced;
	float _currentSeconds;
	float _shownFor;
	float _gapLeft;
	bool _cardVisible;
	float _appliedOpacity = -1f;
	float _appliedTimer = -1f;

	RealTimeSince _sinceTick;
	RealTimeSince _sinceScan;
	bool _sawPodRide;
	bool _inPodOrDark;
	bool _buildPickerOpen;
	float _freeFor;

	public void Build( Panel root, PlayerMovement movement, PlayerEquipment equipment, PlayerCombat combat )
	{
		if ( _built )
			return;

		_movement = movement;
		_equipment = equipment;
		_combat = combat;

		_card = new Panel { Parent = root };
		_card.Style.Set( "position", "absolute" );
		_card.Style.Set( "right", "16px" );
		_card.Style.Set( "top", $"{CardTop}px" );
		_card.Style.Width = Length.Pixels( CardWidth );
		_card.Style.Set( "flex-direction", "column" );
		_card.Style.Set( "align-items", "stretch" );
		_card.Style.Set( "gap", "8px" );
		_card.Style.Set( "pointer-events", "none" );
		_card.Style.Set( "z-index", ZIndex.ToString() );
		_card.Style.Set( "display", "none" );
		UiStyle.Surface( _card, UiSurface.Frame );
		UiStyle.Padding( _card, 1f );

		var header = new Panel { Parent = _card };
		header.Style.Set( "flex-direction", "row" );
		header.Style.Set( "align-items", "center" );
		header.Style.Set( "justify-content", "space-between" );
		header.Style.Set( "flex-shrink", "0" );

		_title = UiStyle.AddLabel( header, "", UiText.Header, UiTheme.Metrics.FontHeader );
		_title.Style.Set( "white-space", "nowrap" );
		_counter = UiStyle.AddLabel( header, "", UiText.Muted, UiTheme.Metrics.FontSmall );
		_counter.Style.Set( "white-space", "nowrap" );

		UiStyle.Divider( _card, 1f, 0f );

		_lines = new Panel { Parent = _card };
		_lines.Style.Set( "flex-direction", "column" );
		_lines.Style.Set( "align-items", "stretch" );
		_lines.Style.Set( "gap", "8px" );

		// Time left: a thin strip along the bottom, so the player sees the card will go by itself.
		var track = new Panel { Parent = _card };
		track.Style.Set( "position", "relative" );
		track.Style.Set( "flex-shrink", "0" );
		track.Style.Height = Length.Pixels( 3f );
		track.Style.Set( "overflow", "hidden" );
		UiStyle.Surface( track, UiSurface.Sunken, UiTheme.Metrics.RadiusSmall );
		_timerFill = new Panel { Parent = track };
		_timerFill.Style.Set( "position", "absolute" );
		_timerFill.Style.Set( "left", "0" );
		_timerFill.Style.Set( "top", "0" );
		_timerFill.Style.Set( "bottom", "0" );
		_timerFill.Style.Width = Length.Percent( 100f );
		_timerFill.Style.BackgroundColor = UiTheme.Colors.AccentBrightColor;

		GameHintsStore.ShowRequested += OnShowRequested;
		_sinceTick = 0f;
		_sinceScan = 0f;
		_built = true;
	}

	public void Dispose()
	{
		if ( !_built )
			return;

		GameHintsStore.ShowRequested -= OnShowRequested;
		_built = false;
	}

	void OnShowRequested( string trigger )
	{
		if ( string.Equals( trigger, "start", StringComparison.OrdinalIgnoreCase ) )
		{
			foreach ( var tip in GameHintCatalog.StartTips )
				_forced.Enqueue( tip );
			return;
		}

		var id = GameHintCatalog.IdForTrigger( trigger );
		if ( id is not null )
			_forced.Enqueue( id );
	}

	/// <summary>
	/// Every frame. <paramref name="screenTaken"/>: a menu, an event menu or the grapple controls prompt owns the screen
	/// (the HUD knows those per frame); the pod / bed blackout and the build picker are read here on the scan.
	/// </summary>
	public void Tick( bool screenTaken )
	{
		if ( !_built || _card is null || !_card.IsValid() )
			return;

		var dt = Math.Clamp( (float)_sinceTick, 0f, 0.25f );
		_sinceTick = 0f;

		if ( _sinceScan >= ScanSeconds )
		{
			var scanDt = Math.Min( (float)_sinceScan, 0.5f );
			_sinceScan = 0f;
			Scan( scanDt );
		}

		var blocked = screenTaken || _inPodOrDark || _buildPickerOpen;

		if ( _current is not null )
		{
			if ( blocked )
			{
				SetCardVisible( false );
				return;
			}

			SetCardVisible( true );
			_shownFor += dt;
			if ( _shownFor >= _currentSeconds )
			{
				EndCurrent();
				return;
			}

			var fadeIn = Math.Clamp( _shownFor / FadeSeconds, 0f, 1f );
			var fadeOut = Math.Clamp( ( _currentSeconds - _shownFor ) / FadeSeconds, 0f, 1f );
			ApplyOpacity( MathF.Min( fadeIn, fadeOut ) );
			ApplyTimer( 1f - _shownFor / _currentSeconds );
			return;
		}

		if ( blocked )
			return;

		if ( _gapLeft > 0f )
		{
			_gapLeft -= dt;
			return;
		}

		TryShowNext();
	}

	/// <summary>Ten times a second: pod / view state, which tools are out, what to queue.</summary>
	void Scan( float dt )
	{
		var movement = _movement is { IsValid: true } ? _movement : null;
		var podLocked = movement is { PodLocked: true };
		var dark = movement is not null && MathF.Max( movement.PodBlackout01, movement.BedBlackout01 ) > 0.02f;
		_inPodOrDark = podLocked || dark;

		if ( podLocked )
		{
			_sawPodRide = true;
			_freeFor = 0f;
		}
		else
			_freeFor = dark ? 0f : _freeFor + dt;

		var hammer = _equipment is { IsValid: true } ? _equipment.GetActiveTool<ToolBuildHammer>() : null;
		_buildPickerOpen = hammer is { IsValid: true, IsBuildMenuOpen: true };

		ScanTools( movement, dt );

		if ( !GameHintsStore.Enabled )
		{
			_pendingTools.Clear();
			// A card already up from the console stays; a normal one goes the moment hints are turned off.
			if ( _current is not null && !_currentForced )
				EndCurrent();
			return;
		}

		// The pod-exit tips begin once, after a ride (Mark: "when the player first leaves their stasis pod").
		if ( _sawPodRide && !_inPodOrDark && _freeFor >= PodExitDelaySeconds && !GameHintsStore.IsSeen( GameHintCatalog.StartBegun ) )
			GameHintsStore.MarkSeen( GameHintCatalog.StartBegun );

		for ( var i = 0; i < ToolIds.Length; i++ )
		{
			var id = ToolIds[i];
			if ( _toolOut[i] && _toolOutFor[i] >= ToolSettleSeconds && !GameHintsStore.IsSeen( id )
			     && !_pendingTools.Contains( id ) && !IsCurrent( id ) )
				_pendingTools.Add( id );
		}
	}

	void ScanTools( PlayerMovement movement, float dt )
	{
		var equipment = _equipment is { IsValid: true } ? _equipment : null;
		// The grapple sits in its own equipment slot; its card waits for the Pro / Training Wheels choice prompt.
		SetToolOut( Tool.Grapple, movement is not null && movement.HasGrappleEquipped() && !GrappleControlSchemeStore.NeedsChoice, dt );
		// Melee + Block: the weapons (club, sword, axe, spear, dagger, handwraps), not the torch / lantern or the wrist blade.
		SetToolOut( Tool.Melee, equipment is not null && equipment.MainHandHasAction( EquippedItemActions.PrimaryMelee | EquippedItemActions.Block ), dt );
		SetToolOut( Tool.Bow, equipment is not null && equipment.MainHandHasAction( EquippedItemActions.PrimaryRanged ), dt );
		SetToolOut( Tool.BuildHammer, equipment is not null && equipment.MainHandHasAction( EquippedItemActions.BuildHammer ), dt );
	}

	void SetToolOut( Tool tool, bool outNow, float dt )
	{
		var i = (int)tool;
		_toolOut[i] = outNow;
		_toolOutFor[i] = outNow ? _toolOutFor[i] + dt : 0f;
	}

	bool IsCurrent( string id ) => _current is not null && string.Equals( _current.Id, id, StringComparison.OrdinalIgnoreCase );

	void TryShowNext()
	{
		if ( _forced.Count > 0 )
		{
			Show( _forced.Dequeue(), forced: true );
			return;
		}

		if ( !GameHintsStore.Enabled )
			return;

		// Tool cards first, and only for a tool that is still out.
		for ( var i = 0; i < _pendingTools.Count; i++ )
		{
			var id = _pendingTools[i];
			var tool = Array.IndexOf( ToolIds, id );
			if ( tool < 0 || !_toolOut[tool] || GameHintsStore.IsSeen( id ) )
			{
				_pendingTools.RemoveAt( i );
				i--;
				continue;
			}

			_pendingTools.RemoveAt( i );
			Show( id, forced: false );
			return;
		}

		if ( !GameHintsStore.IsSeen( GameHintCatalog.StartBegun ) )
			return;

		foreach ( var tip in GameHintCatalog.StartTips )
		{
			if ( GameHintsStore.IsSeen( tip ) )
				continue;

			Show( tip, forced: false );
			return;
		}
	}

	void Show( string id, bool forced )
	{
		var card = GameHintCatalog.Build( id, ResolveActions() );
		if ( card is null )
			return;

		_current = card;
		_currentForced = forced;
		_currentSeconds = GameHintCatalog.ShowSecondsFor( card );
		_shownFor = 0f;
		Fill( card );
		_appliedOpacity = -1f;
		_appliedTimer = -1f;
		ApplyOpacity( 0f );
		ApplyTimer( 1f );
		SetCardVisible( true );

		// Seen the moment it is up: a card cut short by a quit or a death does not come back every session.
		if ( !forced )
			GameHintsStore.MarkSeen( id );
	}

	void EndCurrent()
	{
		_current = null;
		_currentForced = false;
		_gapLeft = GapSeconds;
		SetCardVisible( false );
	}

	/// <summary>The action names the pawn's own components read (a prefab may rename one).</summary>
	HintActions ResolveActions()
	{
		var actions = HintActions.Defaults;
		if ( _movement is { IsValid: true } movement )
		{
			actions.GrappleFire = Pick( movement.GrappleAction, actions.GrappleFire );
			actions.GrappleIn = Pick( movement.RetractAction, actions.GrappleIn );
			actions.GrappleOut = Pick( movement.DetractAction, actions.GrappleOut );
			actions.Jump = Pick( movement.JumpInputAction, actions.Jump );
		}

		if ( _combat is { IsValid: true } combat )
		{
			actions.Attack = Pick( combat.PrimaryAttackAction, actions.Attack );
			actions.Block = Pick( combat.BlockAction, actions.Block );
			actions.Shove = Pick( combat.ShoveAction, actions.Shove );
		}

		var hammer = _equipment is { IsValid: true } ? _equipment.GetActiveTool<ToolBuildHammer>() : null;
		if ( hammer is { IsValid: true } )
		{
			actions.BuildMenu = Pick( hammer.OpenMenuAction, actions.BuildMenu );
			actions.BuildPlace = Pick( hammer.PlaceAction, actions.BuildPlace );
			actions.BuildSnapPrev = Pick( hammer.SnapPrevAction, actions.BuildSnapPrev );
			actions.BuildSnapNext = Pick( hammer.SnapNextAction, actions.BuildSnapNext );
		}

		var harvest = _movement is { IsValid: true } ? _movement.Components.Get<PlayerHandHarvest>() : null;
		if ( harvest is { IsValid: true } )
			actions.HandHarvest = Pick( harvest.HandHarvestInputAction, actions.HandHarvest );

		return actions;
	}

	static string Pick( string value, string fallback ) => string.IsNullOrWhiteSpace( value ) ? fallback : value;

	void Fill( HintCard card )
	{
		_title.Text = card.Title ?? "";
		_counter.Text = card.Counter ?? "";
		_lines.DeleteChildren( true );

		foreach ( var line in card.Lines )
		{
			var row = new Panel { Parent = _lines };
			row.Style.Set( "flex-direction", "row" );
			row.Style.Set( "align-items", "center" );
			row.Style.Set( "gap", "10px" );

			if ( line.Keys is { Length: > 0 } )
			{
				var keys = new Panel { Parent = row };
				keys.Style.Set( "flex-direction", "row" );
				keys.Style.Set( "align-items", "center" );
				keys.Style.Set( "gap", "4px" );
				keys.Style.Set( "flex-shrink", "0" );
				AddKeys( keys, line.Keys );
			}

			var text = UiStyle.AddLabel( row, line.Text ?? "", UiText.Body, UiTheme.Metrics.FontBody );
			text.Style.Set( "white-space", "normal" );
			text.Style.Set( "flex-grow", "1" );
			text.Style.Set( "flex-shrink", "1" );
		}
	}

	static void AddKeys( Panel parent, HintKey[] keys )
	{
		// Two actions on the same key (Use and Harvest both on E) show one cap.
		var shown = new List<string>( keys.Length );
		foreach ( var key in keys )
		{
			if ( key.Kind == HintKeyKind.Separator )
			{
				UiStyle.AddLabel( parent, key.Value ?? "", UiText.Secondary, UiTheme.Metrics.FontSmall );
				continue;
			}

			var label = key.Kind == HintKeyKind.Action ? GameInput.KeyLabel( key.Value ) : key.Value ?? "";
			if ( shown.Contains( label ) )
				continue;
			shown.Add( label );

			var cap = new Panel { Parent = parent };
			var text = new Label { Parent = cap, Text = label };
			UiStyle.KeyCap( cap, text );
		}
	}

	void SetCardVisible( bool visible )
	{
		if ( _cardVisible == visible )
			return;

		_cardVisible = visible;
		_card.Style.Set( "display", visible ? "flex" : "none" );
	}

	void ApplyOpacity( float opacity )
	{
		opacity = MathF.Round( opacity, 2 );
		if ( MathF.Abs( opacity - _appliedOpacity ) < 0.005f )
			return;

		_appliedOpacity = opacity;
		_card.Style.Set( "opacity", opacity.ToString( "0.00", System.Globalization.CultureInfo.InvariantCulture ) );
	}

	void ApplyTimer( float share )
	{
		share = Math.Clamp( share, 0f, 1f );
		// Half a percent a step: the strip moves smoothly without a style write every frame.
		if ( MathF.Abs( share - _appliedTimer ) < 0.005f )
			return;

		_appliedTimer = share;
		_timerFill.Style.Width = Length.Percent( share * 100f );
	}
}
