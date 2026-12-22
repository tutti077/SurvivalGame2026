using System;
using System.Globalization;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// Unified screen-center crosshair — the single draw path replacing the old separate combat
/// teardrop and grapple reticle overlays. Composable layers, all state read from the owning
/// pawn's components:
///   base  — thin white ring; while grapple aim HUD is active it stays a thin hollow white
///           donut (so the inner lock ring — where the attach ray will cast — stays readable)
///   arrow — directional attack teardrop when the active hotbar item has
///           <see cref="EquippedItemActions.PrimaryMelee"/> (build hammer shows the plain ring)
///   inner — small yellow lock ring when a grapple attach target is valid right now; slides
///           with aim assist to the actual attach point (also mid-grapple for re-targeting)
///   bow   — while an arrow is drawn: the wide aim-cone ring. Through the power phase it stays widest and fills yellow
///           from the bottom up (<see cref="PlayerCombat.BowPowerFraction"/>); once full it is all yellow and closes in
///           on the centre over the accuracy phase (<see cref="PlayerCombat.GetBowDrawRingRadiusPixels"/>)
///   hit   — a red X round the centre for a moment when one of this pawn's arrows hits a creature or
///           player (<see cref="PlayerCombat.ArrowHitConfirm01"/>); overlay lines, only while it shows
///   threat — a red triangle further out, pointing in from the side the guard has to be on against the wind-up
///           aimed at this pawn (<see cref="PlayerCombat.TryGetIncomingAttackSide"/>, scavs and players); same left /
///           right / top frame as the guard teardrop, so guarding toward it blocks (a Wrist Blade jab from the front shows at the
///           top, and any raised guard stops it); overlay lines, only while one winds up;
///           blue inside the chamber window with Chamber training on (<see cref="PlayerCombat.TryGetIncomingAttack"/>)
/// Hidden while any game menu is open.
/// <para>
/// The rings are UI panels (a bordered circle each) under the pawn's <see cref="PlayerScreenHud"/>
/// root, restyled only when their state changes. They used to be 40-segment
/// <c>HudPainter.DrawLine</c> polylines rebuilt every frame — 80 line draws for the idle ring alone,
/// measured at 2.5 ms a frame (Mark's <c>perf_components</c> table, 2026-09-29): a third of the
/// whole frame at 120 fps. Only the attack triangle still uses overlay lines, and only while a melee
/// weapon is out, with a fan small enough to cover 8 px.
/// </para>
/// <para>
/// One crosshair object (Mark 2026-12-22: "The yellow circle in the middle no longer lines up with the other crosshair
/// circle, can we make those one object you update together instead of an overlay of sorts?"): every ring hangs from one
/// zero-size <c>_reticle</c> panel on the screen centre, and a ring's yellow charge (the heavy's on the centre ring, the
/// bow's power on the bow ring) is part of that ring (<see cref="RingUi"/>), centred by the same rule at the same size and
/// set in the same call - it used to be a second panel laid over the ring and placed by margins while the ring was placed
/// by a transform. The overlay-line parts (teardrop, threat marker, hit ticks) are placed from the same centre and scaled
/// by the HUD's AutoScreenScale like the rings, so nothing drifts off the rings at another resolution.
/// </para>
/// </summary>
[Title( "Player Crosshair" )]
public sealed class PlayerCrosshair : Component
{
	[Property, Title( "Show Crosshair" )]
	public bool ShowCrosshair { get; set; } = true;

	const float BaseRadius = 7f;
	const float BaseLineWidth = 1.75f;
	const float GrappleRingRadius = 10f;
	const float GrappleRingWidth = 1.5f;
	const float ArrowTipLength = 8f;
	const float ArrowHalfWidth = 4f;
	const float InnerRingRadius = 3f;
	const float InnerRingWidth = 1.5f;
	/// <summary>Dead-center aim → keep the lock ring in the bullseye (avoid 1px projection jitter).</summary>
	const float InnerCenterSnapPixels = 3f;
	/// <summary>Black edge on each side of every shape so white/yellow forms read against any backdrop.</summary>
	const float BorderWidth = 1.25f;

	static readonly Color CrosshairWhite = Color.White.WithAlpha( 0.95f );
	static readonly Color GrappleYellow = new( 1f, 0.92f, 0.2f, 0.95f );
	static readonly Color BorderBlack = Color.Black.WithAlpha( 0.9f );
	static readonly Color BowDrawRing = Color.White.WithAlpha( 0.35f );
	/// <summary>The bow ring's power charge, and the whole ring once power is full (the crosshair's one yellow).</summary>
	static readonly Color BowChargedRing = GrappleYellow;
	/// <summary>The centre ring's heavy charge (T-045): it fills with the crosshair's one yellow, as the bow does.</summary>
	static readonly Color HeavyChargedRing = GrappleYellow;
	/// <summary>The heavy-ready blink: the ring goes white and thicker this many times over the sword's glint.</summary>
	const int HeavyBlinkCount = 2;
	const float HeavyBlinkWidthScale = 1.8f;
	static readonly Color ArrowHitRed = new( 1f, 0.25f, 0.18f, 1f );
	/// <summary>Incoming attack inside the chamber window, with Chamber training on.</summary>
	static readonly Color ThreatChamberBlue = new( 0.2f, 0.55f, 1f, 1f );
	/// <summary>Parry training's window - the same yellow as the parry sparks (CombatSparkKind.Parry).</summary>
	static readonly Color ThreatParryYellow = new( 1f, 0.85f, 0.15f, 1f );
	const float HitTickInner = 9f;
	const float HitTickOuter = 17f;
	const float HitTickWidth = 2.5f;
	/// <summary>Incoming creature attack marker: base this far from the centre, tip pointing in, clear of the guard teardrop.</summary>
	const float ThreatBaseRadius = 30f;
	const float ThreatTipLength = 11f;
	const float ThreatHalfWidth = 7f;

	PlayerMovement _movement;
	PlayerCombat _combat;
	PlayerEquipment _equipment;
	PlayerGameMenuController _menu;
	PlayerInventoryInteraction _interaction;
	PlayerScreenHud _hud;

	Panel _host;
	/// <summary>The crosshair itself: one zero-size panel on the screen centre that every ring hangs from, so all of its
	/// circles share one parent and one centre (Mark 2026-12-22, the yellow circle drifting off the white one).</summary>
	Panel _reticle;
	/// <summary>The centre ring; its yellow heavy charge is the ring's own fill (<see cref="RingUi.Apply"/>), not a second panel.</summary>
	RingUi _base;
	/// <summary>The bow's aim-cone ring with its yellow power fill.</summary>
	RingUi _bow;
	RingUi _lock;
	/// <summary>Practice readout under the crosshair: the last hit's damage and turn bonus (settings: show damage information).</summary>
	Label _damageInfo;
	string _damageInfoShown;
	bool? _hostShown;

	protected override void OnStart()
	{
		base.OnStart();
		// EverythingInSelf so a component disabled at spawn time still caches here rather than
		// sticking as null. The teardrop itself is gated on weaponOut below.
		_movement = Components.Get<PlayerMovement>( FindMode.EverythingInSelf );
		_combat = Components.Get<PlayerCombat>( FindMode.EverythingInSelf );
		_equipment = Components.Get<PlayerEquipment>( FindMode.EverythingInSelf );
		_menu = Components.Get<PlayerGameMenuController>( FindMode.EverythingInSelf );
		_interaction = Components.Get<PlayerInventoryInteraction>( FindMode.EverythingInSelf );
		_hud = Components.Get<PlayerScreenHud>( FindMode.EverythingInSelf );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		DestroyPanels();
	}

	protected override void OnDestroy()
	{
		DestroyPanels();
		base.OnDestroy();
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();

		if ( !EnsurePanels() )
			return;

		var show = ShouldShow();
		SetHostShown( show );
		if ( !show )
			return;

		var grappleMode = _movement?.IsAimHudActive == true;
		var weaponOut = _equipment?.MainHandHasAction( EquippedItemActions.PrimaryMelee ) == true;
		var bowDrawing = _combat is not null && _combat.IsBowCharging;

		// Base: thin hollow white donut while grappling (hole shows the yellow lock helper); thin white ring otherwise.
		float baseOuterEdge;
		if ( grappleMode )
		{
			_base.Apply( true, GrappleRingRadius, GrappleRingWidth, CrosshairWhite );
			baseOuterEdge = GrappleRingRadius + GrappleRingWidth * 0.5f;
		}
		else
		{
			// Held swing (T-045): the centre ring fills yellow from the click to the heavy windup (again after each morph), is
			// all yellow once armed, and blinks white with the sword's heavy-ready glint.
			var heavy = weaponOut && _combat is not null ? _combat.HeavyCharge01 : -1f;
			var blink = heavy >= 0f ? _combat.HeavyReadyBlink01 : -1f;
			var blinkOn = blink >= 0f && (blink * HeavyBlinkCount) % 1f < 0.5f;
			var ringColor = blinkOn ? CrosshairWhite : heavy >= 1f ? HeavyChargedRing : CrosshairWhite;
			var ringWidth = blinkOn ? BaseLineWidth * HeavyBlinkWidthScale : BaseLineWidth;
			// One call: the ring and its yellow fill are one object with one centre.
			_base.Apply( true, BaseRadius, ringWidth, ringColor, null, heavy >= 0f && heavy < 1f ? heavy : -1f, HeavyChargedRing );
			baseOuterEdge = BaseRadius + BaseLineWidth * 0.5f;
		}

		if ( bowDrawing )
		{
			// Power phase: the ring stays widest and fills yellow. Accuracy phase: all yellow, closing in on the centre.
			var power = _combat.BowPowerFraction( _combat.BowDrawCharge01 );
			var charged = power >= 1f;
			var radius = Math.Max( BaseRadius, _combat.GetBowDrawRingRadiusPixels() );
			_bow.Apply( true, radius, BaseLineWidth, charged ? BowChargedRing : BowDrawRing, null, charged ? -1f : power, BowChargedRing );
		}
		else
			_bow.Apply( false, 0f, 0f, default );

		// The crosshair's centre on screen and its panel-to-screen scale, worked out once a frame: the lock ring's slide
		// and every overlay-line part (hit ticks, threat marker, attack teardrop) are placed from these, so those parts
		// stay on the rings at any resolution or UI scale (the rings are AutoScreenScale panels; the overlay lines are
		// screen pixels and used to be drawn at the 1080p design size).
		var cam = BuildViewCamera.Resolve( GameObject );
		var hasCenter = TryGetScreenCenter( cam, out var screenCenter );
		var uiScale = MathF.Max( 0.001f, _host.ScaleToScreen );

		if ( grappleMode && _movement.HasValidAimTarget )
			ApplyInnerLockRing( hasCenter, screenCenter, uiScale );
		else
			_lock.Apply( false, 0f, 0f, default );

		ApplyDamageInfo( _combat is not null && _combat.TryGetDamageInfoText( out var damageText ) ? damageText : null );

		if ( !hasCenter )
			return;

		var hit = _combat?.ArrowHitConfirm01 ?? 0f;
		if ( hit > 0f )
			DrawArrowHitTick( cam, screenCenter, uiScale, hit );

		if ( _combat is not null && _combat.TryGetIncomingAttack( out var threatSide, out var threatCue ) )
			DrawThreatMarker( cam, screenCenter, uiScale, threatSide, ThreatColor( threatCue ) );

		// The attack teardrop is a filled triangle — still overlay lines, only while a melee weapon is out.
		if ( weaponOut && _combat is not null )
			DrawArrow( cam, screenCenter, _combat.GetTeardropScreenDirection(), baseOuterEdge, uiScale );
	}

	/// <summary>The screen centre the crosshair sits on (the view camera's rect centre, as the grapple assist and the melee
	/// aim read it), in screen pixels.</summary>
	static bool TryGetScreenCenter( CameraComponent cam, out Vector2 center )
	{
		center = default;
		if ( !cam.IsValid() )
			return false;

		var rect = cam.ScreenRect;
		center = new Vector2( rect.Left + rect.Width * 0.5f, rect.Top + rect.Height * 0.5f );
		return true;
	}

	bool ShouldShow()
	{
		if ( !ShowCrosshair || !IsLocalDriver() )
			return false;

		_menu ??= Components.Get<PlayerGameMenuController>( FindMode.EverythingInSelfAndAncestors );
		if ( _menu is not null && _menu.IsMenuOpen )
			return false;

		// Lying in a bed, or the screen gone black (sleep, the pod arrival): no aim ring or attack arrow over it
		// (Mark 2026-12-17: "I can still see my triangle crosshairs while it's black screen").
		if ( _movement is { IsInBed: true } || _movement is not null
		     && MathF.Max( _movement.PodBlackout01, _movement.BedBlackout01 ) > 0.02f )
			return false;

		// The menu overlay drives a software cursor whenever it is open — belt and braces so the
		// aim ring can never show through the map page.
		if ( InventoryScreenPointer.SoftCursorActive )
			return false;

		// Cursor-owning modals: only the mouse cursor should show, not the aim ring.
		if ( _interaction is { IsTimeTrialMenuOpen: true } or { IsArenaMenuOpen: true } or { IsHubMenuOpen: true } )
			return false;

		// Grapple control-scheme prompt (per-machine first-use choice).
		if ( GrappleControlSchemeStore.NeedsChoice && _movement?.HasGrappleEquipped() == true )
			return false;

		return true;
	}

	/// <summary>Same driver rule as PlayerMovement: owner client, or host for host/ownerless pawns.</summary>
	bool IsLocalDriver()
	{
		if ( GameObject.IsProxy )
			return false;

		if ( GameObject.Network is not { Active: true } net )
			return true;

		return net.Owner is null ? Networking.IsHost : net.IsOwner;
	}

	// ── Panels ───────────────────────────────────────────────────────────────────────────────

	/// <summary>Host panel under the HUD root; rebuilt if the HUD root was recreated (hotload / rebuild).</summary>
	bool EnsurePanels()
	{
		_hud ??= Components.Get<PlayerScreenHud>( FindMode.EverythingInSelf );
		var root = _hud?.Panel;
		if ( root is null || !root.IsValid() )
			return false;

		if ( _host is not null && _host.IsValid() && _host.Parent == root )
			return true;

		DestroyPanels();

		_host = new Panel { Parent = root };
		_host.Style.Set( "position", "absolute" );
		_host.Style.Set( "left", "0" );
		_host.Style.Set( "top", "0" );
		_host.Style.Set( "right", "0" );
		_host.Style.Set( "bottom", "0" );
		_host.Style.Set( "pointer-events", "none" );
		_hostShown = null;

		// The crosshair: one zero-size panel on the screen centre; every ring is its child, centred on it by one rule.
		_reticle = new Panel { Parent = _host };
		_reticle.Style.Set( "position", "absolute" );
		_reticle.Style.Set( "left", "50%" );
		_reticle.Style.Set( "top", "50%" );
		_reticle.Style.Width = Length.Pixels( 0f );
		_reticle.Style.Height = Length.Pixels( 0f );
		_reticle.Style.Set( "pointer-events", "none" );

		// Draw order = creation order: base (with its heavy charge), bow ring (with its yellow charge), lock ring on top.
		_base = new RingUi( _reticle );
		_bow = new RingUi( _reticle );
		_lock = new RingUi( _reticle );

		// A fixed-width line centred under the crosshair, so its text never moves anything.
		_damageInfo = new Label { Parent = _host, Text = "" };
		UiStyle.Text( _damageInfo, UiText.Body, 17f );
		_damageInfo.Style.Set( "position", "absolute" );
		_damageInfo.Style.Set( "left", "50%" );
		_damageInfo.Style.Set( "top", "50%" );
		_damageInfo.Style.Set( "width", "420px" );
		_damageInfo.Style.Set( "margin-left", "-210px" );
		_damageInfo.Style.Set( "margin-top", "56px" );
		_damageInfo.Style.Set( "text-align", "center" );
		_damageInfo.Style.Set( "white-space", "nowrap" );
		_damageInfo.Style.Set( "pointer-events", "none" );
		_damageInfo.Style.Set( "display", "none" );
		_damageInfoShown = null;
		return true;
	}

	void ApplyDamageInfo( string text )
	{
		if ( _damageInfo is null || !_damageInfo.IsValid() || text == _damageInfoShown )
			return;

		_damageInfoShown = text;
		_damageInfo.Style.Set( "display", text is null ? "none" : "flex" );
		if ( text is not null )
			_damageInfo.Text = text;
	}

	void DestroyPanels()
	{
		if ( _host is not null && _host.IsValid() )
			_host.Delete();
		_host = null;
		_reticle = null;
		_base = null;
		_bow = null;
		_lock = null;
		_damageInfo = null;
		_damageInfoShown = null;
		_hostShown = null;
	}

	void SetHostShown( bool shown )
	{
		if ( _hostShown == shown )
			return;

		_hostShown = shown;
		_host.Style.Set( "display", shown ? "flex" : "none" );
	}

	void ApplyInnerLockRing( bool hasCenter, Vector2 screenCenter, float uiScale )
	{
		Vector2? offset = null;
		if ( hasCenter && _movement.TryGetAimLockScreenPoint( out var assistPoint ) )
		{
			var delta = assistPoint - screenCenter;
			// Screen pixels → panel units.
			if ( delta.Length > InnerCenterSnapPixels )
				offset = delta / uiScale;
		}

		_lock.Apply( true, InnerRingRadius, InnerRingWidth, GrappleYellow, offset );
	}

	/// <summary>
	/// One crosshair ring and its charge fill as ONE object (Mark 2026-12-22: "The yellow circle in the middle no longer
	/// lines up with the other crosshair circle, can we make those one object you update together instead of an overlay
	/// of sorts?"). A zero-size anchor under the crosshair's <c>_reticle</c> holds the black edge, the coloured ring and
	/// the fill; all three are centred on that anchor by the same layout rule (<see cref="Place"/>: left 0 / top 0, a
	/// margin of minus half the size; no transform, so the fill's clipping box is never under one), and the fill is the
	/// coloured ring's size - the ring's own colour cut off at the top. It cannot sit beside the ring at any resolution or
	/// UI scale. An offset (the grapple lock sliding to the attach point) moves the anchor, so every part
	/// moves with it. Styles are written only when a rounded value changes.
	/// </summary>
	sealed class RingUi
	{
		readonly Panel _anchor;
		readonly Panel _black;
		readonly Panel _color;
		/// <summary>The fill: a box the size of <see cref="_color"/>, centred the same way, with a window anchored on its
		/// bottom edge (as tall as the fill, clipping) and a ring the size of <see cref="_color"/> anchored on the window's
		/// bottom edge - so the fill's ring lies exactly on the coloured ring.</summary>
		readonly Panel _fillBox;
		readonly Panel _fillWindow;
		readonly Panel _fillRing;
		bool? _visible;
		bool? _fillVisible;
		float _radius = -1f;
		float _lineWidth = -1f;
		float _fillHeight = -1f;
		/// <summary>The radius / line width the fill was last shaped at (it is shaped only while it shows).</summary>
		float _fillRadius = -1f;
		float _fillLineWidth = -1f;
		Color _tint;
		Color _fillTint;
		Vector2 _offset = new( float.NaN, float.NaN );

		public RingUi( Panel reticle )
		{
			_anchor = new Panel { Parent = reticle };
			_anchor.Style.Set( "position", "absolute" );
			_anchor.Style.Set( "left", "0" );
			_anchor.Style.Set( "top", "0" );
			_anchor.Style.Width = Length.Pixels( 0f );
			_anchor.Style.Height = Length.Pixels( 0f );
			_anchor.Style.Set( "pointer-events", "none" );
			_anchor.Style.Set( "display", "none" );

			_black = Centred( _anchor );
			_color = Centred( _anchor );

			_fillBox = Centred( _anchor );
			_fillBox.Style.Set( "display", "none" );

			_fillWindow = new Panel { Parent = _fillBox };
			_fillWindow.Style.Set( "position", "absolute" );
			_fillWindow.Style.Set( "left", "0" );
			_fillWindow.Style.Set( "bottom", "0" );
			_fillWindow.Style.Set( "overflow", "hidden" );
			_fillWindow.Style.Set( "background-color", "transparent" );
			_fillWindow.Style.Set( "pointer-events", "none" );

			_fillRing = new Panel { Parent = _fillWindow };
			_fillRing.Style.Set( "position", "absolute" );
			_fillRing.Style.Set( "left", "0" );
			_fillRing.Style.Set( "bottom", "0" );
			_fillRing.Style.Set( "box-sizing", "border-box" );
			_fillRing.Style.Set( "background-color", "transparent" );
			_fillRing.Style.Set( "pointer-events", "none" );
		}

		/// <summary>A part centred on the ring's anchor (see <see cref="Place"/>).</summary>
		static Panel Centred( Panel anchor )
		{
			var p = new Panel { Parent = anchor };
			p.Style.Set( "position", "absolute" );
			p.Style.Set( "left", "0" );
			p.Style.Set( "top", "0" );
			p.Style.Set( "box-sizing", "border-box" );
			p.Style.Set( "background-color", "transparent" );
			p.Style.Set( "pointer-events", "none" );
			return p;
		}

		/// <summary>
		/// The whole ring in one call: visibility, radius, line width and colour, the offset of its centre from the
		/// crosshair centre (panel units), and the fill - <paramref name="fill01"/> of the ring from the bottom up in
		/// <paramref name="fillTint"/>, hidden when outside (0, 1).
		/// </summary>
		public void Apply( bool visible, float radius, float lineWidth, Color tint, Vector2? offset = null,
			float fill01 = -1f, Color fillTint = default )
		{
			if ( _visible != visible )
			{
				_visible = visible;
				_anchor.Style.Set( "display", visible ? "flex" : "none" );
			}

			if ( !visible )
				return;

			radius = MathF.Round( radius * 4f ) * 0.25f;
			if ( MathF.Abs( radius - _radius ) > 1e-3f || MathF.Abs( lineWidth - _lineWidth ) > 1e-3f || tint != _tint )
			{
				_radius = radius;
				_lineWidth = lineWidth;
				_tint = tint;
				Shape( _black, radius, lineWidth + BorderWidth * 2f, BorderBlack );
				Shape( _color, radius, lineWidth, tint );
			}

			// Offset from the crosshair centre (lock ring sliding to the aim-assist point): a margin on the anchor, so the
			// ring's parts move as one; rounded to half a panel pixel so a steady aim writes nothing.
			var off = offset ?? Vector2.Zero;
			off = new Vector2( MathF.Round( off.x * 2f ) * 0.5f, MathF.Round( off.y * 2f ) * 0.5f );
			if ( off != _offset )
			{
				_offset = off;
				_anchor.Style.Set( "margin-left", Px( off.x ) );
				_anchor.Style.Set( "margin-top", Px( off.y ) );
			}

			ApplyFill( fill01 > 0f && fill01 < 1f, fill01, fillTint );
		}

		void ApplyFill( bool visible, float fill01, Color fillTint )
		{
			if ( _fillVisible != visible )
			{
				_fillVisible = visible;
				_fillBox.Style.Set( "display", visible ? "flex" : "none" );
			}

			if ( !visible )
				return;

			// The fill box and its ring are the coloured ring's size: same radius, same line width, same centring.
			var size = 2f * (_radius + _lineWidth * 0.5f);
			if ( MathF.Abs( _radius - _fillRadius ) > 1e-3f || MathF.Abs( _lineWidth - _fillLineWidth ) > 1e-3f
			     || fillTint != _fillTint )
			{
				_fillRadius = _radius;
				_fillLineWidth = _lineWidth;
				_fillTint = fillTint;
				_fillHeight = -1f;
				Place( _fillBox, size );
				_fillWindow.Style.Width = Length.Pixels( size );
				Shape( _fillRing, _radius, _lineWidth, fillTint, centre: false );
			}

			// Half a panel pixel per step; the window's bottom edge stays on the ring's bottom edge.
			var height = MathF.Round( size * Math.Clamp( fill01, 0f, 1f ) * 2f ) * 0.5f;
			if ( MathF.Abs( height - _fillHeight ) > 1e-3f )
			{
				_fillHeight = height;
				_fillWindow.Style.Height = Length.Pixels( height );
			}
		}

		/// <summary>The one centring rule of every part of a ring: a <paramref name="size"/> square whose centre is the
		/// anchor's point (left 0 / top 0 set at creation, margins of minus half the size).</summary>
		static void Place( Panel p, float size )
		{
			p.Style.Width = Length.Pixels( size );
			p.Style.Height = Length.Pixels( size );
			p.Style.Set( "margin-left", Px( -size * 0.5f ) );
			p.Style.Set( "margin-top", Px( -size * 0.5f ) );
		}

		/// <summary>A bordered circle of <paramref name="radius"/> (to the line's middle); centred on the anchor by
		/// <see cref="Place"/>, or only sized when <paramref name="centre"/> is false (the fill's ring, which sits on its
		/// window's bottom edge).</summary>
		static void Shape( Panel p, float radius, float lineWidth, Color color, bool centre = true )
		{
			var size = 2f * (radius + lineWidth * 0.5f);
			if ( centre )
				Place( p, size );
			else
			{
				p.Style.Width = Length.Pixels( size );
				p.Style.Height = Length.Pixels( size );
			}

			p.Style.Set( "border-width", Px( lineWidth ) );
			p.Style.Set( "border-radius", Px( size ) );
			p.Style.Set( "border-color", Rgba( color ) );
		}

		static string Px( float v ) => v.ToString( "0.###", CultureInfo.InvariantCulture ) + "px";

		static string Rgba( Color c ) =>
			$"rgba({(int)MathF.Round( c.r * 255f )},{(int)MathF.Round( c.g * 255f )},{(int)MathF.Round( c.b * 255f )},{c.a.ToString( "0.###", CultureInfo.InvariantCulture )})";
	}

	/// <summary>Arrow hit confirm: four short diagonal ticks round the centre, black-edged, fading out. Sizes are panel units
	/// (the rings' units) times <paramref name="uiScale"/>, so the ticks keep their place round the rings at any resolution.</summary>
	static void DrawArrowHitTick( CameraComponent cam, Vector2 center, float uiScale, float alpha01 )
	{
		var hud = cam.Overlay;
		var black = BorderBlack.WithAlpha( BorderBlack.a * alpha01 );
		var red = ArrowHitRed.WithAlpha( alpha01 );
		// A little pop outward as it appears.
		var push = (1f - alpha01) * 3f;
		var k = uiScale;
		for ( var i = 0; i < 4; i++ )
		{
			var a = (45f + 90f * i) * (MathF.PI / 180f);
			var d = new Vector2( MathF.Cos( a ), MathF.Sin( a ) );
			var p0 = center + d * ((HitTickInner + push) * k);
			var p1 = center + d * ((HitTickOuter + push) * k);
			hud.DrawLine( p0 - d * (BorderWidth * k), p1 + d * (BorderWidth * k), (HitTickWidth + BorderWidth * 2f) * k, black );
			hud.DrawLine( p0, p1, HitTickWidth * k, red );
		}
	}

	/// <summary>The marker's colour: red, or a training window's own colour while that training setting is on (one row each).
	/// The windows overlap: parry yellow, the narrower one, wins over chamber blue (Mark 2026-11-25).</summary>
	static Color ThreatColor( IncomingAttackCue cue )
	{
		if ( (cue & IncomingAttackCue.ParryWindow) != 0 && CombatControlSettings.ParryTraining )
			return ThreatParryYellow;
		if ( (cue & IncomingAttackCue.ChamberWindow) != 0 && CombatControlSettings.ChamberTraining )
			return ThreatChamberBlue;
		return ArrowHitRed;
	}

	/// <summary>Incoming attack: a triangle (<see cref="ThreatColor"/>) on the side the guard has to be on, pointing at the
	/// centre. Panel-unit sizes times <paramref name="uiScale"/>, like the rings.</summary>
	static void DrawThreatMarker( CameraComponent cam, Vector2 center, float uiScale, byte side, Color color )
	{
		var k = uiScale;
		var dir = side switch
		{
			SwingDirs.Left => new Vector2( -1f, 0f ),
			SwingDirs.Right => new Vector2( 1f, 0f ),
			_ => new Vector2( 0f, -1f )
		};

		var basePos = center + dir * (ThreatBaseRadius * k);
		var tipPos = center + dir * ((ThreatBaseRadius - ThreatTipLength) * k);
		DrawTriangleFan( cam, tipPos - dir * (BorderWidth * 2f * k), basePos + dir * (BorderWidth * k), dir,
			(ThreatHalfWidth + BorderWidth * 1.5f) * k, BorderBlack, k );
		DrawTriangleFan( cam, tipPos, basePos, dir, ThreatHalfWidth * k, color, k );
	}

	static void DrawTriangleFan( CameraComponent cam, Vector2 tipPos, Vector2 baseCenter, Vector2 dir, float halfWidth, Color color, float uiScale )
	{
		var perp = new Vector2( -dir.y, dir.x );
		var pLeft = baseCenter + perp * halfWidth;
		var pRight = baseCenter - perp * halfWidth;
		const int fanSegments = 10;
		var fanLineWidth = 2f * uiScale;
		var hud = cam.Overlay;
		for ( var i = 0; i <= fanSegments; i++ )
			hud.DrawLine( tipPos, Vector2.Lerp( pLeft, pRight, i / (float)fanSegments ), fanLineWidth, color );
	}

	// ── Attack teardrop (overlay lines, melee weapon out only) ───────────────────────────────

	/// <summary>Filled directional triangle off the base rim (attack teardrop), black-bordered. <paramref name="rimRadius"/> and
	/// the arrow's sizes are panel units (the centre ring's), times <paramref name="uiScale"/> to screen pixels, so the arrow
	/// starts on the ring's rim at any resolution or UI scale.</summary>
	static void DrawArrow( CameraComponent cam, Vector2 center, Vector2 dir, float rimRadius, float uiScale )
	{
		var len = dir.Length;
		if ( len < 1e-5f )
			return;
		dir /= len;

		var k = uiScale;
		// Inflated black triangle behind, exact white triangle on top.
		DrawArrowFan( cam, center, dir, (rimRadius - BorderWidth) * k, (ArrowTipLength + BorderWidth * 2f) * k, (ArrowHalfWidth + BorderWidth) * k, BorderBlack, k );
		DrawArrowFan( cam, center, dir, rimRadius * k, ArrowTipLength * k, ArrowHalfWidth * k, CrosshairWhite, k );
	}

	static void DrawArrowFan( CameraComponent cam, Vector2 center, Vector2 dir, float rimRadius, float tipLength, float halfWidth, Color color, float uiScale )
	{
		var rim = center + dir * rimRadius;
		var perp = new Vector2( -dir.y, dir.x );
		var tipPos = center + dir * ( rimRadius + tipLength );
		var pLeft = rim + perp * halfWidth;
		var pRight = rim - perp * halfWidth;

		// 2 px lines across an 8 px base: 8 steps overlap fully; 48 was 6× the draws for the same pixels.
		const int fanSegments = 8;
		var fanLineWidth = 2f * uiScale;
		var hud = cam.Overlay;
		for ( var i = 0; i <= fanSegments; i++ )
		{
			var t = i / (float)fanSegments;
			var edge = Vector2.Lerp( pLeft, pRight, t );
			hud.DrawLine( tipPos, edge, fanLineWidth, color );
		}
	}
}
