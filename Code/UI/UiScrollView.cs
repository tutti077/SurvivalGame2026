using System;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// A clipped, fixed-box list with the theme scrollbar: the build picker grid, the quest list and the
/// augment station list (the crafting list keeps its own <see cref="CraftingRecipeListPanel"/>).
/// The owner sizes this panel (fixed height, or flex-grow inside a fixed column) and fills
/// <see cref="Content"/>; the content moves by its <c>top</c> offset, so rows keep real Box.Rects.
///
/// Everything is measured live in style px (laid-out box ÷ <see cref="Panel.ScaleToScreen"/>), so a
/// window resize, fullscreen / borderless switch or another resolution re-clamps the range and the
/// thumb on the next tick — nothing here assumes 1080p.
///
/// Two input paths, one state:
/// - soft-cursor menus (OS mouse hidden): the owner forwards <see cref="ApplyWheel"/> and
///   <see cref="TryHandlePointer"/> with the soft-cursor screen position, and checks
///   <see cref="ViewContains"/> before picking a row (rows scrolled out keep a Box.Rect).
/// - OS-cursor pickers (<see cref="OsCursor"/>, the build menu): the panel's own mouse-down events drive
///   the bar, and a thumb drag follows <see cref="Mouse.Position"/> until mouse-up. The engine does not
///   reliably deliver the wheel to panels with the OS cursor up, so the owner also polls it and forwards
///   <see cref="ApplyWheel"/> (<see cref="PanelWheelHandler"/> lets it keep one notch to one route).
/// </summary>
public sealed class UiScrollView : Panel
{
	public const float BarWidth = 18f;
	/// <summary>Space between the list and the scrollbar track.</summary>
	public const float BarGap = 4f;
	const float MinThumbHeight = 28f;

	readonly Panel _viewport;
	readonly Panel _track;
	readonly Panel _thumb;

	float _scrollY;
	float _contentHint;
	float _lastViewHeight = -1f;
	float _lastContentHeight = -1f;
	float _lastThumbTop = -1f;
	float _lastThumbHeight = -1f;
	bool _dragging;
	bool _osDragging;
	float _dragStartScreenY;
	float _dragStartScrollY;
	float _lastWheelTime = -1f;

	/// <summary>Parent of the list rows. Absolutely placed at the viewport's top-left, full width.</summary>
	public Panel Content { get; }

	/// <summary>
	/// Row pitch in style px for lists made of equal rows (the build grid): a wheel notch moves whole
	/// rows and every scroll position lands on a row boundary, so a page never shows a cut-off row.
	/// 0 = free scrolling (quest / augment lists with headers of another height).
	/// </summary>
	public float RowPitch { get; set; }

	/// <summary>True where the real OS cursor is live (build picker): panel mouse events drive the bar.</summary>
	public bool OsCursor { get; set; }

	/// <summary>Fired when the scroll offset changes (owners refresh which rows are hittable).</summary>
	public Action Scrolled;

	/// <summary>
	/// Optional: this view's own panel wheel events (the view, its viewport and rows' parent, the bar) go here instead of
	/// <see cref="ApplyWheel"/>, for an owner that also polls the wheel and keeps one notch to one route (the build picker).
	/// </summary>
	public Action<Vector2> PanelWheelHandler;

	public float ScrollY => _scrollY;
	public bool CanScroll => MaxScrollY > 1f;
	public bool IsDragging => _dragging;

	public UiScrollView()
	{
		Style.Set( "position", "relative" );
		Style.Set( "overflow", "hidden" );
		Style.Set( "flex-shrink", "0" );

		_viewport = new ViewportPanel { Parent = this, View = this };
		_viewport.Style.Set( "position", "absolute" );
		_viewport.Style.Set( "left", "0" );
		_viewport.Style.Set( "top", "0" );
		_viewport.Style.Set( "bottom", "0" );
		_viewport.Style.Set( "right", $"{BarWidth + BarGap}px" );
		_viewport.Style.Set( "overflow", "hidden" );
		UiStyle.Surface( _viewport, UiSurface.Sunken );

		Content = new ViewportPanel { Parent = _viewport, View = this };
		Content.Style.Set( "position", "absolute" );
		Content.Style.Set( "left", "0" );
		Content.Style.Set( "right", "0" );
		Content.Style.Set( "top", "0px" );
		Content.Style.Set( "flex-direction", "column" );
		Content.Style.Set( "flex-shrink", "0" );

		_track = new BarPanel { Parent = this, View = this, IsThumb = false };
		_track.Style.Set( "position", "absolute" );
		_track.Style.Set( "top", "0" );
		_track.Style.Set( "bottom", "0" );
		_track.Style.Set( "right", "0" );
		_track.Style.Width = Length.Pixels( BarWidth );
		_track.Style.Set( "z-index", "30" );

		_thumb = new BarPanel { Parent = _track, View = this, IsThumb = true };
		_thumb.Style.Set( "position", "absolute" );
		_thumb.Style.Set( "left", "2px" );
		_thumb.Style.Set( "right", "2px" );
		_thumb.Style.Set( "top", "0px" );
		_thumb.Style.Height = Length.Pixels( MinThumbHeight );

		UiStyle.ScrollBar( _track, _thumb );
	}

	/// <summary>
	/// Content height (style px) the owner already knows from its row arithmetic — used until the
	/// content has laid out once, so the range is right on the first frame.
	/// </summary>
	public void SetContentHeightHint( float height )
	{
		_contentHint = MathF.Max( 0f, height );
		SetScrollY( _scrollY );
	}

	public void ScrollToTop() => SetScrollY( 0f );

	// ---- Live metrics (style px) ----

	float StyleScale => ScaleToScreen > 0.001f ? ScaleToScreen : 1f;

	/// <summary>Visible list height. Laid-out box once there is one — never a constant.</summary>
	public float ViewHeight
	{
		get
		{
			var h = _viewport.Box.Rect.Height;
			return h > 1f ? h / StyleScale : 0f;
		}
	}

	float ContentHeight
	{
		get
		{
			var h = Content.Box.Rect.Height;
			return h > 1f ? h / StyleScale : _contentHint;
		}
	}

	float MaxScrollY
	{
		get
		{
			var view = ViewHeight;
			return view <= 1f ? 0f : MathF.Max( 0f, ContentHeight - view );
		}
	}

	/// <summary>Screen rect of the visible list area (rows outside it are clipped).</summary>
	public Rect ViewRect => _viewport.Box.Rect;

	/// <summary>Is this screen point over the visible list area? Row picks must check this first.</summary>
	public bool ViewContains( Vector2 screenPos )
	{
		var r = _viewport.Box.Rect;
		return r.Width > 1f && r.Height > 1f
		       && screenPos.x >= r.Left && screenPos.x <= r.Right
		       && screenPos.y >= r.Top && screenPos.y <= r.Bottom;
	}

	/// <summary>
	/// Does the band [top, top + height) of the content (style px) lie inside the view? Two px of
	/// slack: pixel rounding at odd window sizes may put a whole row a pixel past the edge.
	/// </summary>
	public bool IsBandFullyVisible( float top, float height )
	{
		const float slack = 2f;
		var view = ViewHeight;
		if ( view <= 1f )
			return top >= -slack;

		return top >= _scrollY - slack && top + height <= _scrollY + view + slack;
	}

	// ---- Scrolling ----

	/// <summary>
	/// One wheel notch = half the rows the view shows (two notches turn one page, nothing is skipped
	/// however short the view gets — the crafting list's rule). The same notch reaching the list by
	/// two routes in one frame (panel event + captured gameplay wheel) moves it once.
	/// </summary>
	public void ApplyWheel( Vector2 wheel )
	{
		var delta = MathF.Abs( wheel.x ) > MathF.Abs( wheel.y ) ? wheel.x : wheel.y;
		if ( MathF.Abs( delta ) < 0.01f )
			return;

		if ( MathF.Abs( RealTime.Now - _lastWheelTime ) < 0.0001f )
			return;
		_lastWheelTime = RealTime.Now;

		// One event = one notch: raw deltas differ by device, a notch is the unit.
		SetScrollY( _scrollY + MathF.Sign( delta ) * NotchStep() );
	}

	float NotchStep()
	{
		var view = MathF.Max( 1f, ViewHeight );
		if ( RowPitch > 1f )
			return MathF.Max( 1f, MathF.Floor( view / RowPitch * 0.5f ) ) * RowPitch;

		return MathF.Max( 24f, view * 0.5f );
	}

	public void SetScrollY( float y ) => SetScrollY( y, notify: false );

	void SetScrollY( float y, bool notify )
	{
		var max = MaxScrollY;
		y = Math.Clamp( y, 0f, max );
		if ( RowPitch > 1f && max > 0f )
		{
			// Land on a row boundary; the very end stays reachable when the range is not whole rows.
			y = MathF.Round( y / RowPitch ) * RowPitch;
			if ( y > max - 0.5f )
				y = max;
		}

		var changed = MathF.Abs( y - _scrollY ) > 0.01f;
		_scrollY = y;
		Content.Style.Set( "top", $"{-_scrollY:0.##}px" );
		UpdateBar();

		if ( changed || notify )
			Scrolled?.Invoke();
	}

	// ---- Scrollbar pointer (soft cursor) ----

	/// <summary>
	/// Soft-cursor Attack1: press on the track jumps there and starts a drag (on the thumb it just
	/// grabs it), held presses keep dragging wherever the cursor goes, release ends it.
	/// True = the press / drag was ours.
	/// </summary>
	public bool TryHandlePointer( Vector2 screenPos, bool pressed )
	{
		if ( !pressed )
		{
			if ( !_dragging )
				return false;

			_dragging = false;
			return true;
		}

		if ( _dragging )
		{
			DragTo( screenPos.y );
			return true;
		}

		if ( !CanScroll || !IsOverBar( screenPos ) )
			return false;

		BeginDrag( screenPos.y );
		return true;
	}

	/// <summary>The track, padded a little so the 18 px strip is easy to hit at small window sizes.</summary>
	public bool IsOverBar( Vector2 screenPos )
	{
		var r = _track.Box.Rect;
		if ( r.Width <= 1f || r.Height <= 1f )
			return false;

		var pad = 3f * StyleScale;
		return screenPos.x >= r.Left - pad && screenPos.x <= r.Right + pad
		       && screenPos.y >= r.Top && screenPos.y <= r.Bottom;
	}

	void BeginDrag( float screenY )
	{
		if ( !IsOverThumb( screenY ) )
			JumpTo( screenY );

		_dragging = true;
		_dragStartScreenY = screenY;
		_dragStartScrollY = _scrollY;
	}

	bool IsOverThumb( float screenY )
	{
		var r = _thumb.Box.Rect;
		return r.Height > 1f && screenY >= r.Top && screenY <= r.Bottom;
	}

	/// <summary>Centre the thumb on the pressed track point.</summary>
	void JumpTo( float screenY )
	{
		var track = _track.Box.Rect;
		var thumbH = ThumbHeight();
		var travel = MathF.Max( 1f, ViewHeight - thumbH );
		var local = ( screenY - track.Top ) / StyleScale - thumbH * 0.5f;
		SetScrollY( Math.Clamp( local / travel, 0f, 1f ) * MaxScrollY );
	}

	void DragTo( float screenY )
	{
		var travel = MathF.Max( 1f, ViewHeight - ThumbHeight() );
		var dy = ( screenY - _dragStartScreenY ) / StyleScale;
		SetScrollY( _dragStartScrollY + dy / travel * MaxScrollY );
	}

	public void EndDrag()
	{
		_dragging = false;
		_osDragging = false;
	}

	// ---- Bar visual ----

	float ThumbHeight()
	{
		var view = ViewHeight;
		var content = ContentHeight;
		if ( view <= 1f || content <= view + 1f )
			return view;

		return Math.Clamp( view / content * view, MinThumbHeight, view );
	}

	void UpdateBar()
	{
		var view = ViewHeight;
		if ( view <= 1f )
			return;

		var max = MaxScrollY;
		var canScroll = max > 1f;
		var thumbH = canScroll ? ThumbHeight() : view;
		var t = canScroll ? Math.Clamp( _scrollY / max, 0f, 1f ) : 0f;
		var thumbTop = t * MathF.Max( 0f, view - thumbH );

		if ( MathF.Abs( thumbTop - _lastThumbTop ) < 0.25f && MathF.Abs( thumbH - _lastThumbHeight ) < 0.25f )
			return;

		_lastThumbTop = thumbTop;
		_lastThumbHeight = thumbH;
		_track.Style.Set( "opacity", canScroll ? "1" : "0.35" );
		_thumb.Style.Height = Length.Pixels( thumbH );
		_thumb.Style.Set( "top", $"{thumbTop:0.##}px" );
	}

	public override void Tick()
	{
		base.Tick();

		if ( _osDragging )
			DragTo( Mouse.Position.y );

		// Window resized or rows laid out: the range moved, so re-clamp (keeps the row snap) and redraw.
		var view = ViewHeight;
		var content = ContentHeight;
		if ( MathF.Abs( view - _lastViewHeight ) > 0.5f || MathF.Abs( content - _lastContentHeight ) > 0.5f )
		{
			_lastViewHeight = view;
			_lastContentHeight = content;
			_lastThumbTop = -1f;
			SetScrollY( _scrollY, notify: true );
		}
	}

	// ---- OS-cursor events ----

	public override void OnMouseWheel( Vector2 value ) => OnPanelWheel( value );

	void OnPanelWheel( Vector2 value )
	{
		if ( PanelWheelHandler is not null )
			PanelWheelHandler( value );
		else
			ApplyWheel( value );
	}

	void OnBarMouseDown( MousePanelEvent e )
	{
		if ( !OsCursor || e.Button != "mouseleft" || !CanScroll )
			return;

		BeginDrag( Mouse.Position.y );
		_osDragging = true;
		e.StopPropagation();
	}

	sealed class ViewportPanel : Panel
	{
		public UiScrollView View { get; init; }

		public override void OnMouseWheel( Vector2 value ) => View?.OnPanelWheel( value );
	}

	sealed class BarPanel : Panel
	{
		public UiScrollView View { get; init; }
		public bool IsThumb { get; init; }

		public override void OnMouseWheel( Vector2 value ) => View?.OnPanelWheel( value );

		protected override void OnMouseDown( MousePanelEvent e )
		{
			base.OnMouseDown( e );
			View?.OnBarMouseDown( e );
		}

		protected override void OnMouseUp( MousePanelEvent e )
		{
			base.OnMouseUp( e );
			View?.EndDrag();
		}
	}
}
