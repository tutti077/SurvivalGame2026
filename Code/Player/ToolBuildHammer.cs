using System;
using System.Collections.Generic;
using Sandbox;

namespace Survival;

/// <summary>
/// Build-hammer tool: menu, ghost preview, snap placement, demolish.
/// </summary>
[Title( "Tool Build Hammer" )]
public sealed class ToolBuildHammer : Component
{
	[Property, Group( "Input" )] public string OpenMenuAction { get; set; } = "Attack2";
	[Property, Group( "Input" )] public string PlaceAction { get; set; } = "Attack1";
	[Property, Group( "Input" )] public string SnapPrevAction { get; set; } = "BuildSnapPrev";
	[Property, Group( "Input" )] public string SnapNextAction { get; set; } = "BuildSnapNext";

	/// <summary>Hold Attack2 this long while aimed at a piece to demolish. Quick tap/release opens the build menu.</summary>
	[Property, Group( "Input" ), Title( "Demolish Hold (seconds)" )]
	public float DemolishHoldSeconds { get; set; } = 0.25f;
	[Property, Group( "Placement" )] public float BuildRange { get; set; } = 640f;

	/// <summary>Plain scroll rotate step.</summary>
	[Property, Group( "Placement" ), Title( "Scroll Rotate Step (deg)" )]
	public float ScrollYawStep { get; set; } = 45f;

	/// <summary>
	/// Ctrl + scroll. Fine steps only read on free / corner-held placements — a flush edge mate
	/// quantises yaw to 90°, so anything under a quarter turn is rounded away there.
	/// </summary>
	[Property, Group( "Placement" ), Title( "Ctrl Scroll Rotate Step (deg)" )]
	public float FineYawStep { get; set; } = 15f;
	[Property, Group( "Debug" )] public bool FreeBuildEnabled { get; set; } = true;
	[Property, Group( "Debug" )] public bool ShowSnapDebug { get; set; } = false;
	[Property, Group( "Debug" )] public bool ShowBuildRayDebug { get; set; } = true;
	[Property, Group( "Debug" )] public bool LogBuildMode { get; set; }

	/// <summary>
	/// Flip on to dump one snap/collider report for every catalog piece to the console, then it
	/// resets itself. Use this when a piece's markers do not sit where the mesh does — the report
	/// says whether the layout, the half extents or the pitch is the one disagreeing.
	/// </summary>
	[Property, Group( "Debug" ), Title( "Dump Snap Report" )]
	public bool DumpSnapReport { get; set; }

	/// <summary>Off by default — the menu checkbox turns blueprints on for the session.</summary>
	public bool BlueprintModeEnabled { get; private set; }
	public bool IsBuildMenuOpen { get; private set; }
	public bool IsPlacingPiece => !string.IsNullOrWhiteSpace( _selectedPieceId );
	public bool IsRepairMode => BuildPieceCatalog.IsRepairTool( _selectedPieceId );
	public bool IsPreviewingPlacePiece => IsPlacingPiece && !IsRepairMode && !IsBuildMenuOpen;
	public string SelectedPieceId => _selectedPieceId ?? string.Empty;

	public event Action BuildMenuOpenChanged;
	public event Action BlueprintModeChanged;

	/// <summary>Structural support of the aimed-at piece while the hammer is out (HUD readout).</summary>
	public bool HasHoverSupport { get; private set; }
	public float HoverSupportFraction { get; private set; }
	public Color HoverSupportColor { get; private set; }
	public float HoverSupportValue { get; private set; }
	public float HoverSupportMax { get; private set; }
	/// <summary>Hovered piece hit points (entity damage) — max is 0 for furniture.</summary>
	public float HoverHealthValue { get; private set; }
	public float HoverHealthMax { get; private set; }
	public int HoverSupportPercent => (int)Math.Round( HoverSupportFraction * 100f );

	GameObject _pawn;
	PlayerVitals _vitals;
	PlayerGameMenuController _menu;

	string _selectedPieceId;
	BuildPieceData _selectedData;
	GameObject _prefabTemplate;
	GameObject _previewRoot;
	float _yawDegrees;
	/// <summary>Wheel delta carried between frames so fractional (high-resolution) wheel reports add up to whole detents.</summary>
	float _wheelAccumulator;
	int _snapAnchorIndex;
	/// <summary>
	/// Placing snap index the player is holding the piece by, or -1 for Auto. Captured from the
	/// picked candidate after a Q/E press (or the first snap after selecting a piece) and handed to
	/// the picker so scroll spins the piece about that corner even when the variant list re-sorts
	/// under the index — see <see cref="BuildSnapCandidateGrouper.TryPickCandidate"/>.
	/// </summary>
	int _heldAnchorSnapIndex = -1;
	/// <summary>Q/E moved the index (or a new piece was selected): the next snapped pick names the held corner.</summary>
	bool _heldAnchorDirty;
	int _lastSnapAnchorCount;
	BuildSnapGroupKey? _lockedSnapGroup;
	/// <summary>Last Q/E variant per piece id — kept across places of the same type.</summary>
	readonly Dictionary<string, int> _snapVariantByPieceId = new( StringComparer.OrdinalIgnoreCase );
	bool _previewValid;
	/// <summary>The selected piece needs a workbench in range (<see cref="BuildPieceData.RequiresWorkbench"/>) and there is
	/// none: the ghost shows red. Re-checked a few times a second, not per frame.</summary>
	bool _workbenchMissing;
	double _nextWorkbenchCheckAt;
	bool _deckBlocked;
	double _nextDeckCheckAt;
	string _deckBlockedNotice = string.Empty;
	BuildPlacementResult _lastPlacement;
	BuildSnapCandidate? _activeSnapCandidate;
	readonly List<BuildSnapPoint> _placingSnaps = new();
	bool _suppressBuildMenuToggle;
	bool _openMenuHeld;
	bool _demolishedThisHold;
	double _openMenuHoldStarted;
	BuildPiece _hoverSupportPiece;
	/// <summary>Scroll changed yaw and the next preview should verify the held snap didn't move.</summary>
	bool _debugYawScrolled;

	public void BindPawn( GameObject pawn ) => _pawn = pawn;

	/// <summary>True while a ghost is up and mated to an existing piece (as opposed to free aim).</summary>
	public bool IsSnappedToStructure => IsPreviewingPlacePiece && _lastPlacement.SnappedToStructure;

	/// <summary>1-based Q/E position and the number of variants on the current seam, for the HUD.</summary>
	public int SnapVariantNumber => _lastPlacement.SnapCandidateCount <= 0 ? 0 : _snapAnchorIndex + 1;

	public int SnapVariantCount => Math.Max( 0, _lastPlacement.SnapCandidateCount );

	/// <summary>
	/// Which snap the ghost is hanging from: "Auto" for the flush edge mate, otherwise the held
	/// corner/end of the piece being placed.
	/// </summary>
	public string SnapVariantLabel
	{
		get
		{
			if ( !IsSnappedToStructure || _activeSnapCandidate is not { } candidate )
				return "Free";

			if ( candidate.CycleOrder == 0 )
				return "Auto";

			if ( candidate.AnchorSnapIndex >= 0 && candidate.AnchorSnapIndex < _placingSnaps.Count )
				return BuildSnapLayout.GetHoldLabel(
					_selectedPieceId,
					_placingSnaps[candidate.AnchorSnapIndex].Role );

			return "Auto";
		}
	}

	protected override void OnStart()
	{
		base.OnStart();
		ResolvePawnComponents();
		BuildPieceCatalog.EnsureLoaded();
		ApplyBuildSettings();
	}

	protected override void OnDestroy()
	{
		ClearSupportHover();
		DestroyPreview();
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		if ( DumpSnapReport )
		{
			DumpSnapReport = false;
			BuildSnapDebug.LogPieceReport();
		}

		base.OnUpdate();
		if ( !IsLocalDriver() )
			return;

		// Seated in a vehicle: the hammer stands down entirely — its hardcoded E snap cycle would fire on
		// the same press that exits the vehicle, and a ghost cannot be aimed from a seat.
		var seated = Pawn.IsValid() && Pawn.Components.Get<PlayerMovement>() is { IsSeated: true };
		if ( seated || ( _menu is not null && _menu.IsMenuOpen ) )
		{
			ClearSupportHover();
			if ( IsBuildMenuOpen )
				SetBuildMenuOpen( false );
			if ( seated )
				DestroyPreview();
			return;
		}

		PollBuildMenuInput();
		if ( IsBuildMenuOpen )
		{
			ClearSupportHover();
			return;
		}

		PollHammerInput();
		UpdateSupportHover();

		if ( !IsPlacingPiece )
			return;

		UpdatePreview();
	}

	void ApplyBuildSettings()
	{
		// Local preview/UI (FreeBuild cost display) — every driver needs this, not just host.
		// Dev tools' playtest mode puts real costs back (Mark 2026-12-17).
		BuildSettings.FreeBuild = FreeBuildEnabled && !DevToolsSettings.PlaytestMode;
	}

	public void ToggleBlueprintMode()
	{
		BlueprintModeEnabled = !BlueprintModeEnabled;
		BlueprintModeChanged?.Invoke();
		UpdatePreviewVisual();
	}

	public void SetBuildMenuOpen( bool open )
	{
		if ( IsBuildMenuOpen == open )
			return;

		IsBuildMenuOpen = open;
		if ( open )
			DestroyPreview();

		BuildMenuOpenChanged?.Invoke();
	}

	/// <summary>
	/// Right-click with the menu open, or a click beside the panel: close the picker <b>and</b> put the
	/// suggested piece away, so the hammer is idle again and the wheel goes back to swapping items.
	/// </summary>
	public void CloseBuildMenuAndPutAway()
	{
		SetBuildMenuOpen( false );
		ClearSelectedPiece();
	}

	public void SelectPiece( string pieceId )
	{
		pieceId = pieceId?.Trim() ?? string.Empty;
		if ( string.IsNullOrWhiteSpace( pieceId ) || !BuildPieceCatalog.TryGet( pieceId, out var data ) )
			return;

		RememberSnapVariantForSelected();

		DestroyPreview();
		_selectedPieceId = pieceId;
		_selectedData = data;
		_prefabTemplate = BuildPrefabUtility.GetTemplate( data.Prefab );
		_yawDegrees = 0f;
		_snapAnchorIndex = _snapVariantByPieceId.TryGetValue( pieceId, out var saved ) ? saved : 0;
		_heldAnchorSnapIndex = -1;
		_heldAnchorDirty = true;
		_lastSnapAnchorCount = 0;
		_lockedSnapGroup = null;
		RefreshPlacingSnaps();
		RefreshSceneSnapPoints();

		if ( _prefabTemplate is null || !_prefabTemplate.IsValid() )
			Log.Warning( $"[ToolBuildHammer] Prefab '{data.Prefab}' not loaded for '{pieceId}' — using placeholder preview." );

		if ( LogBuildMode )
			Log.Info( $"[ToolBuildHammer] Selected build piece '{pieceId}'." );

		UpdatePreview();
	}

	void RememberSnapVariantForSelected()
	{
		if ( string.IsNullOrWhiteSpace( _selectedPieceId ) )
			return;

		_snapVariantByPieceId[_selectedPieceId] = _snapAnchorIndex;
	}

	public void ClearSelectedPiece()
	{
		if ( !IsPlacingPiece && _previewRoot is null )
			return;

		RememberSnapVariantForSelected();
		_selectedPieceId = null;
		_selectedData = null;
		_prefabTemplate = null;
		_placingSnaps.Clear();
		DestroyPreview();
	}

	void RefreshSceneSnapPoints()
	{
		var scene = ResolveScene();
		if ( !scene.IsValid() )
			return;

		foreach ( var piece in scene.GetAllComponents<BuildPiece>() )
		{
			if ( piece is not null && piece.IsValid() && !piece.IsPreviewGhost )
				piece.RefreshSnapPoints();
		}
	}

	void RefreshPlacingSnaps()
	{
		_placingSnaps.Clear();
		if ( _selectedData is null )
			return;

		BuildSnapDefaults.EnsureDefaults( _selectedData );
		if ( _selectedData.SnapPoints.Count == 0 )
			return;

		for ( var i = 0; i < _selectedData.SnapPoints.Count; i++ )
		{
			var snap = BuildSnapParse.FromData( _selectedData.SnapPoints[i] );
			if ( snap.Role == BuildSnapRole.Unknown )
				continue;

			_placingSnaps.Add( snap );
		}
	}

	void PollBuildMenuInput()
	{
		if ( string.IsNullOrWhiteSpace( OpenMenuAction ) )
			return;

		// Quick tap/release → build menu. Hold on a piece → demolish (no accidental deletes).
		if ( GameInput.Pressed( OpenMenuAction ) )
		{
			_openMenuHeld = true;
			_demolishedThisHold = false;
			_suppressBuildMenuToggle = false;
			_openMenuHoldStarted = Time.NowDouble;
			return;
		}

		if ( _openMenuHeld && GameInput.Down( OpenMenuAction ) )
		{
			if ( !_demolishedThisHold
			     && !IsBuildMenuOpen
			     && (Time.NowDouble - _openMenuHoldStarted) >= Math.Max( 0.05f, DemolishHoldSeconds )
			     && TryDeleteLookedAtBuildPiece() )
			{
				_demolishedThisHold = true;
				_suppressBuildMenuToggle = true;
			}

			return;
		}

		if ( !_openMenuHeld && !GameInput.Released( OpenMenuAction ) )
			return;

		_openMenuHeld = false;

		if ( _suppressBuildMenuToggle || _demolishedThisHold )
		{
			_suppressBuildMenuToggle = false;
			_demolishedThisHold = false;
			return;
		}

		// Tap: open the picker; tap again: close it and drop the held piece.
		if ( IsBuildMenuOpen )
			CloseBuildMenuAndPutAway();
		else
			SetBuildMenuOpen( true );
	}

	void PollHammerInput()
	{
		if ( !IsPlacingPiece )
			return;

		if ( !IsRepairMode )
		{
			// Snap prev / next (Q / E by default; GameInput lets them share keys with Use and the grapple)
			// walks the slots of the current seam: the built corner stays where it is and the
			// next corner of the held piece lands on it. The remembered corner has to let go for
			// that frame — handed to the picker it would win over the new index and the press
			// would do nothing — and is re-captured from whatever the new slot shows.
			if ( GameInput.Pressed( SnapPrevAction ) )
			{
				_snapAnchorIndex--;
				_heldAnchorSnapIndex = -1;
				_heldAnchorDirty = true;
			}

			if ( GameInput.Pressed( SnapNextAction ) )
			{
				_snapAnchorIndex++;
				_heldAnchorSnapIndex = -1;
				_heldAnchorDirty = true;
			}

			if ( IsPreviewingPlacePiece )
			{
				// One detent = one step, however the wheel reports it. A plain wheel gives ±1 per
				// notch; smooth / high-resolution wheels and touchpads spread a notch over several
				// frames as fractions, and the old "any delta over 0.01 is a step" turned one notch
				// into two or three quarter turns on those. The remainder is carried, so a slow
				// wheel still gets its step once a whole notch has arrived.
				_wheelAccumulator += Input.MouseWheel.y;
				var notches = (int)MathF.Truncate( _wheelAccumulator );
				if ( notches != 0 )
				{
					_wheelAccumulator -= notches;

					// Fine rotate is its own action (Ctrl by default). Shift used to do this and collided with sprint.
					var fine = GameInput.Down( "BuildFineRotate" );
					var step = fine ? FineYawStep : ScrollYawStep;
					_yawDegrees += notches * step;
					_debugYawScrolled = true;
				}
			}
			else
			{
				_wheelAccumulator = 0f;
			}
		}

		if ( GameInput.Released( PlaceAction ) )
		{
			if ( IsRepairMode )
				TryRepairLookedAtBuildPiece();
			else
			{
				TryPlaceSelectedPiece();
				RememberSnapVariantForSelected();
			}
		}
	}

	/// <summary>
	/// Scroll is rotation only — it must spin the ghost about the held snap, never re-seat it.
	/// One line per scroll tick when that contract is broken: the held snap identity changed
	/// (target piece / edge / corner, or which corner of the ghost is anchored), or the placement
	/// did not move at all (a swallowed detent — two yaws collapsing onto one placement).
	/// </summary>
	void LogScrollSnapAnomaly( BuildSnapCandidate? before, BuildSnapCandidate? after )
	{
		static string Identity( BuildSnapCandidate? c ) =>
			c is not { } v || v.TargetPiece is null || !v.TargetPiece.IsValid()
				? "free"
				: $"{v.TargetPiece.GameObject.Name}/{(v.IsEdgeSnap ? $"edge {v.TargetEdgeId}" : $"snap {v.TargetSnapIndex}")} anchor={v.AnchorSnapIndex} cycle={v.CycleOrder}";

		var beforeId = Identity( before );
		var afterId = Identity( after );

		if ( beforeId != afterId )
		{
			Log.Info( $"[snap-scroll] yaw {_yawDegrees:0}° MOVED the held snap: {beforeId} → {afterId}" );
			return;
		}

		if ( before is not { } a || after is not { } b )
			return;

		var samePos = (a.Placement.Position - b.Placement.Position).Length < 0.5f;
		var sameRot = (a.Placement.Rotation.Forward - b.Placement.Rotation.Forward).LengthSquared < 1e-4f
		              && (a.Placement.Rotation.Up - b.Placement.Rotation.Up).LengthSquared < 1e-4f;
		if ( samePos && sameRot )
			Log.Info( $"[snap-scroll] yaw {_yawDegrees:0}° produced NO change on {afterId} — swallowed detent" );
	}

	void UpdatePreview()
	{
		if ( _selectedData is null || string.IsNullOrWhiteSpace( _selectedPieceId ) )
		{
			DestroyPreview();
			return;
		}

		if ( IsRepairMode )
		{
			DestroyPreview();
			_lockedSnapGroup = null;
			return;
		}

		if ( !BuildPlacementUtility.TryGetViewRay( Pawn, out var origin, out var direction ) )
			return;

		var scene = ResolveScene();
		if ( !scene.IsValid() )
			return;

		_lastPlacement = BuildPlacementUtility.ComputePlacement(
			_selectedData,
			_placingSnaps,
			scene,
			Pawn,
			_previewRoot,
			origin,
			direction,
			_yawDegrees,
			BuildRange,
			_snapAnchorIndex,
			_lockedSnapGroup,
			_heldAnchorSnapIndex );

		if ( _lastPlacement.SnappedToStructure && _lastPlacement.ActiveSnapGroup is { } activeGroup )
		{
			// Keep Q/E index across seams and places of the same piece type (1234 sticky).
			_lockedSnapGroup = activeGroup;
		}

		if ( _lastPlacement.SnappedToStructure && _lastPlacement.SnapCandidate is { } picked )
		{
			// A Q/E press names a corner, not a slot: remember which placing snap the chosen slot
			// held so scroll keeps pivoting on it. Auto (cycle 0) stays Auto — its corner is meant
			// to follow the flush fit as the piece turns.
			if ( _heldAnchorDirty )
			{
				_heldAnchorDirty = false;
				_heldAnchorSnapIndex = picked.CycleOrder == 0 ? -1 : picked.AnchorSnapIndex;
			}

			// The picker may have followed the held corner to a different slot — keep Q/E and the
			// HUD number on the slot actually shown.
			_snapAnchorIndex = _lastPlacement.SnapAnchorVariantIndex;
		}
		else if ( !_lastPlacement.SnappedToStructure )
		{
			// Do not clear lock here when sticky snap dropped for one frame — sticky in
			// ComputePlacement keeps SnappedToStructure while aim stays near the seam.
			_lockedSnapGroup = null;
		}

		var variantCount = Math.Max( 0, _lastPlacement.SnapCandidateCount );
		if ( variantCount != _lastSnapAnchorCount )
			_lastSnapAnchorCount = variantCount;

		if ( variantCount > 0 )
		{
			// Wrap Q/E instead of clamping to 0 when count flickers.
			_snapAnchorIndex %= variantCount;
			if ( _snapAnchorIndex < 0 )
				_snapAnchorIndex += variantCount;

			RememberSnapVariantForSelected();
		}
		// Keep last index while free-aiming so the next same-type snap restores 1234.

		var previousSnapCandidate = _activeSnapCandidate;
		_activeSnapCandidate = _lastPlacement.SnapCandidate;

		if ( _debugYawScrolled )
		{
			_debugYawScrolled = false;
			if ( ShowSnapDebug )
				LogScrollSnapAnomaly( previousSnapCandidate, _activeSnapCandidate );
		}

		_previewValid = _lastPlacement.IsValid && !IsWorkbenchMissing() && !IsDeckBlocked();
		EnsurePreviewObject( scene );
		BuildPrefabUtility.ApplyStandardPieceTransform(
			_previewRoot,
			_selectedPieceId,
			new Transform( _lastPlacement.Position, _lastPlacement.Rotation ) );
		UpdatePreviewVisual();

		if ( ShowBuildRayDebug )
			BuildSnapDebug.DrawPlacementRay( _lastPlacement, DrawRayLine, DrawSnapMark );

		BuildSnapDebug.LogEdgeRejects = ShowSnapDebug;
		if ( ShowSnapDebug )
			DrawSnapMarks( scene );
	}

	void DrawSnapMarks( Scene scene )
	{
		var focus = Pawn.IsValid() ? Pawn.WorldPosition : _lastPlacement.Position;
		var drawRadius = BuildRange + BuildModuleDimensions.SnapModuleHalfUnits * 2f;

		foreach ( var piece in scene.GetAllComponents<BuildPiece>() )
		{
			if ( piece is null || !piece.IsValid() || piece.IsPreviewGhost )
				continue;

			if ( _previewRoot.IsValid() && piece.GameObject == _previewRoot )
				continue;

			if ( Vector3.DistanceBetween( focus, piece.GameObject.WorldPosition ) > drawRadius )
				continue;

			BuildSnapDebug.DrawPieceSnapPoints( piece, BuildSnapDebug.DefaultColor, _activeSnapCandidate, isPreview: false, DrawSnapMark );
		}

		if ( _previewRoot is { IsValid: true } )
		{
			var previewPiece = _previewRoot.Components.Get<BuildPiece>();
			if ( previewPiece is not null )
				BuildSnapDebug.DrawPieceSnapPoints( previewPiece, BuildSnapDebug.PreviewColor, _activeSnapCandidate, isPreview: true, DrawSnapMark );
		}

		var placement = new Transform( _lastPlacement.Position, _lastPlacement.Rotation );
		BuildSnapDebug.DrawPlacingSnapPoints( _placingSnaps, placement, _selectedPieceId, DrawSnapMark );
	}

	void DrawSnapMark( Vector3 position, Color color, float radius ) =>
		DebugOverlay.Sphere( new Sphere( position, radius ), color, 0f );

	void DrawRayLine( Vector3 start, Vector3 end, Color color ) =>
		DebugOverlay.Line( start, end, color, 0f );

	void EnsurePreviewObject( Scene scene )
	{
		if ( _previewRoot is { IsValid: true } )
			return;

		_previewRoot = BuildPrefabUtility.CreatePreviewClone( scene, _selectedData, _prefabTemplate );
		if ( _previewRoot is null || !_previewRoot.IsValid() )
			return;

		var previewPiece = _previewRoot.Components.Get<BuildPiece>() ?? _previewRoot.Components.Create<BuildPiece>();
		previewPiece.Configure( _selectedPieceId, BlueprintModeEnabled, previewGhost: true );
	}

	/// <summary>True while the selected piece needs a workbench in range and none is (the host makes the same check once, on
	/// placement: <see cref="BuildAuthority.TryPlacePiece"/>).</summary>
	bool IsWorkbenchMissing()
	{
		if ( _selectedData is null || _selectedData.IsRepairTool || BuildSettings.FreeBuild )
			return false;

		var needsRoofedBench = _selectedData.RequiresWorkbench;
		var needsBenchInRange = Workbench.PieceNeedsBenchInRange( _selectedPieceId );
		if ( !needsRoofedBench && !needsBenchInRange )
			return false;

		if ( Time.NowDouble >= _nextWorkbenchCheckAt )
		{
			_nextWorkbenchCheckAt = Time.NowDouble + 0.25;
			_workbenchMissing = ( needsRoofedBench && !Workbench.IsPlayerNearUsableWorkbench( Pawn ) )
			                    || ( needsBenchInRange && _lastPlacement.IsValid && Pawn.IsValid()
			                         && !Workbench.IsBuiltWithinBuildRange( Pawn.Scene, _lastPlacement.Position ) );
		}

		return _workbenchMissing;
	}

	/// <summary>
	/// True while the ghost stands on a vehicle deck whose rules leave the selected piece out (the Barge: no furnace or refinery
	/// aboard; <see cref="Vehicle.AllowsDeckPiece"/>). Probed a few times a second from the ghost's last pose; the host makes the
	/// same check once, on placement (<see cref="BuildAuthority.HostPlacePiece"/>).
	/// </summary>
	bool IsDeckBlocked()
	{
		if ( _selectedData is null || _selectedData.IsRepairTool || _selectedData.Vehicle || _previewRoot is not { IsValid: true } || !_lastPlacement.IsValid )
		{
			_deckBlocked = false;
			return false;
		}

		if ( Time.NowDouble >= _nextDeckCheckAt )
		{
			_nextDeckCheckAt = Time.NowDouble + 0.25;
			var deck = Vehicle.FindBuildHostUnder( _previewRoot.Scene, _previewRoot, _selectedPieceId );
			_deckBlocked = deck is not null && !deck.AllowsDeckPiece( _selectedPieceId, out _deckBlockedNotice );
		}

		return _deckBlocked;
	}

	void UpdatePreviewVisual()
	{
		if ( _previewRoot is null || !_previewRoot.IsValid() )
			return;

		var piece = _previewRoot.Components.Get<BuildPiece>();
		if ( piece is null )
			return;

		if ( piece.IsBlueprint != BlueprintModeEnabled )
			piece.Configure( _selectedPieceId, BlueprintModeEnabled, previewGhost: true );

		piece.SetPreviewValid( _previewValid );
	}

	void TryPlaceSelectedPiece()
	{
		if ( _selectedData is null )
			return;

		if ( ToolDurability.IsActiveToolBroken( Pawn ) )
		{
			if ( LogBuildMode )
				Log.Info( "[ToolBuildHammer] Place rejected: hammer broken — repair at a workbench." );
			return;
		}

		if ( _workbenchMissing && Workbench.PieceNeedsBenchInRange( _selectedPieceId ) && !_selectedData.RequiresWorkbench )
		{
			Pawn.Components.Get<PlayerMovement>()?.ShowActionNoticeLocal( $"Build a workbench within {Workbench.BuildRangeMeters:0}m first" );
			return;
		}

		if ( _deckBlocked && !string.IsNullOrWhiteSpace( _deckBlockedNotice ) )
		{
			Pawn.Components.Get<PlayerMovement>()?.ShowActionNoticeLocal( _deckBlockedNotice );
			return;
		}

		if ( !_previewValid || _previewRoot is null || !_previewRoot.IsValid() )
		{
			if ( LogBuildMode )
				Log.Info( "[ToolBuildHammer] Place rejected: invalid preview." );
			return;
		}

		var transform = new Transform( _lastPlacement.Position, _lastPlacement.Rotation );
		var pieceId = _selectedPieceId;
		var equipment = ResolveEquipment();
		if ( equipment is null )
		{
			if ( LogBuildMode )
				Log.Warning( "[ToolBuildHammer] Place failed — no PlayerEquipment on pawn." );
			return;
		}

		equipment.OwnerRequestPlacePiece( pieceId, transform.Position, transform.Rotation, BlueprintModeEnabled );
		if ( LogBuildMode )
			Log.Info( $"[ToolBuildHammer] Place requested '{pieceId}'." );
	}

	void TryRepairLookedAtBuildPiece()
	{
		if ( ToolDurability.IsActiveToolBroken( Pawn ) )
			return;

		if ( !BuildPlacementUtility.TryGetViewRay( Pawn, out var origin, out var direction ) )
			return;

		var scene = ResolveScene();
		if ( !BuildPlacementUtility.TryTraceBuildPiece( scene, Pawn, _previewRoot, origin, direction, BuildRange, out var piece ) )
			return;

		var equipment = ResolveEquipment();
		if ( equipment is null )
			return;

		equipment.OwnerRequestRepairBuildPiece( piece.GameObject.Id );
		if ( LogBuildMode )
			Log.Info( $"[ToolBuildHammer] Repair requested '{piece.PieceId}'." );
	}

	bool TryDeleteLookedAtBuildPiece()
	{
		if ( !BuildPlacementUtility.TryGetViewRay( Pawn, out var origin, out var direction ) )
			return false;

		var scene = ResolveScene();
		if ( !BuildPlacementUtility.TryTraceBuildPiece( scene, Pawn, _previewRoot, origin, direction, BuildRange, out var piece ) )
			return false;

		var equipment = ResolveEquipment();
		if ( equipment is null )
			return false;

		equipment.OwnerRequestDestroyBuildPiece( piece.GameObject.Id );
		return true;
	}

	/// <summary>Hover feedback: tint the aimed-at piece by its support and publish the HUD readout.</summary>
	void UpdateSupportHover()
	{
		BuildPiece target = null;
		if ( BuildPlacementUtility.TryGetViewRay( Pawn, out var origin, out var direction ) )
		{
			var scene = ResolveScene();
			if ( scene.IsValid() )
			{
				// Scene-authored / pre-feature pieces get their one-time full solve here (host no-ops after).
				if ( Networking.IsHost )
					BuildStructuralIntegrity.EnsureInitialized( scene );

				if ( BuildPlacementUtility.TryTraceBuildPiece( scene, Pawn, _previewRoot, origin, direction, BuildRange, out var piece )
				     && BuildStructuralIntegrity.TryGetSupportDisplay( piece, out var fraction, out var color ) )
				{
					target = piece;
					HoverSupportFraction = fraction;
					HoverSupportColor = color;
					HoverSupportValue = piece.Support;
					HoverSupportMax = BuildPieceCatalog.GetMaterialForPiece( piece.PieceId )?.MaxSupport ?? 0f;
					HoverHealthValue = piece.Health;
					HoverHealthMax = piece.MaxHealth;
				}
			}
		}

		if ( _hoverSupportPiece != target && _hoverSupportPiece is { IsValid: true } )
			_hoverSupportPiece.ClearSupportTint();

		_hoverSupportPiece = target;
		HasHoverSupport = target is not null;
		if ( target is not null )
			target.ApplySupportTint( HoverSupportColor );
	}

	void ClearSupportHover()
	{
		if ( _hoverSupportPiece is { IsValid: true } )
			_hoverSupportPiece.ClearSupportTint();

		_hoverSupportPiece = null;
		HasHoverSupport = false;
	}

	PlayerEquipment ResolveEquipment()
	{
		var pawn = Pawn;
		return pawn.IsValid() ? pawn.Components.Get<PlayerEquipment>() : null;
	}

	Scene ResolveScene() => Pawn.Scene.IsValid() ? Pawn.Scene : Sandbox.Game.ActiveScene;

	void DestroyPreview()
	{
		if ( _previewRoot is { IsValid: true } )
			_previewRoot.Destroy();

		_previewRoot = null;
		_previewValid = false;
		_activeSnapCandidate = null;
	}

	void ResolvePawnComponents()
	{
		if ( _pawn is null || !_pawn.IsValid() )
			return;

		_vitals = _pawn.Components.Get<PlayerVitals>();
		_menu = _pawn.Components.Get<PlayerGameMenuController>();
	}

	GameObject Pawn => _pawn is { IsValid: true } ? _pawn : GameObject;

	bool IsLocalDriver()
	{
		if ( _pawn is null || !_pawn.IsValid() )
			ResolvePawnComponents();

		if ( _vitals is null && _pawn is { IsValid: true } )
			_vitals = _pawn.Components.Get<PlayerVitals>();

		return _vitals is not null && _vitals.IsLocalInputOwnedPawn();
	}
}
