using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

namespace Survival;

/// <summary>
/// The blueprint cost popup (Mark 2026-12-13: "there should be a popup that tells them how much it costs
/// to craft. This same popup window is what we should use for all blueprint construction as well").
/// Beside the crosshair while it rests on something unbuilt: an unbuilt <see cref="BuildPiece"/> blueprint,
/// or one part of a <see cref="Vehicle"/> blueprint. One row per material with what the bag holds against
/// what the part needs, and the E line underneath. It replaces the old "Build X (needs ...)" prompt text.
/// Counts are re-read a few times a second while it shows, never per frame.
/// </summary>
public sealed class BlueprintCostPopupHud
{
	const float Scale = BuildMenuHud.Scale;
	const int MaxRows = 6;
	const double RecountIntervalSeconds = 0.25;

	readonly PlayerInventoryInteraction _interaction;

	Panel _root;
	Label _title;
	Label _subtitle;
	Panel _footerKeyCap;
	Label _footerLabel;
	readonly List<Row> _rows = new();

	sealed class Row
	{
		public Panel Root;
		public Panel Icon;
		public Label Name;
		public Label Count;
		public string AppliedIcon;
	}

	bool _shown;
	string _appliedKey;
	double _nextRecountAt;

	public BlueprintCostPopupHud( PlayerInventoryInteraction interaction ) => _interaction = interaction;

	public void Build( Panel root )
	{
		_root = new Panel { Parent = root };
		_root.Style.Set( "position", "absolute" );
		_root.Style.Set( "left", "56%" );
		_root.Style.Set( "top", "50%" );
		_root.Style.Set( "transform", "translateY(-50%)" );
		_root.Style.Set( "flex-direction", "column" );
		_root.Style.Set( "width", $"{280f * Scale}px" );
		_root.Style.Set( "gap", $"{4f * Scale}px" );
		_root.Style.Set( "padding", $"{10f * Scale}px {12f * Scale}px" );
		_root.Style.Set( "pointer-events", "none" );
		_root.Style.Set( "display", "none" );
		UiStyle.Surface( _root, UiSurface.Tooltip );

		_title = UiStyle.AddLabel( _root, string.Empty, UiText.Header, 20f * Scale );
		_subtitle = UiStyle.AddLabel( _root, string.Empty, UiText.Muted, 15f * Scale );
		UiStyle.Divider( _root, 1f, 3f * Scale );

		for ( var i = 0; i < MaxRows; i++ )
		{
			var row = new Row { Root = new Panel { Parent = _root } };
			row.Root.Style.Set( "flex-direction", "row" );
			row.Root.Style.Set( "align-items", "center" );
			row.Root.Style.Set( "gap", $"{8f * Scale}px" );
			row.Root.Style.Set( "height", $"{30f * Scale}px" );
			row.Root.Style.Set( "display", "none" );

			row.Icon = new Panel { Parent = row.Root };
			row.Icon.Style.Set( "width", $"{28f * Scale}px" );
			row.Icon.Style.Set( "height", $"{28f * Scale}px" );
			row.Icon.Style.Set( "flex-shrink", "0" );
			row.Icon.Style.Set( "background-size", "contain" );
			row.Icon.Style.Set( "background-repeat", "no-repeat" );
			row.Icon.Style.Set( "background-position", "center" );

			row.Name = UiStyle.AddLabel( row.Root, string.Empty, UiText.Body, 17f * Scale );
			row.Name.Style.Set( "flex-grow", "1" );
			row.Name.Style.Set( "white-space", "nowrap" );

			row.Count = UiStyle.AddLabel( row.Root, string.Empty, UiText.Value, 17f * Scale );
			row.Count.Style.Set( "white-space", "nowrap" );
			_rows.Add( row );
		}

		UiStyle.Divider( _root, 1f, 3f * Scale );

		var footer = new Panel { Parent = _root };
		footer.Style.Set( "flex-direction", "row" );
		footer.Style.Set( "align-items", "center" );
		footer.Style.Set( "gap", $"{8f * Scale}px" );
		footer.Style.Set( "height", $"{30f * Scale}px" );

		_footerKeyCap = new Panel { Parent = footer };
		var key = new Label { Parent = _footerKeyCap, Text = "E" };
		UiStyle.KeyCap( _footerKeyCap, key );
		_footerLabel = UiStyle.AddLabel( footer, string.Empty, UiText.Hud, 17f * Scale );
	}

	public void Tick()
	{
		if ( _root is null )
			return;

		var show = TryResolve( out var id, out var title, out var subtitle, out var costs );
		if ( show != _shown )
		{
			_shown = show;
			_root.Style.Set( "display", show ? "flex" : "none" );
			_appliedKey = null;
		}

		if ( !show )
			return;

		// Same thing under the crosshair: only the bag counts can have moved, and those are read at a slow beat.
		if ( id == _appliedKey && Time.NowDouble < _nextRecountAt )
			return;

		_appliedKey = id;
		_nextRecountAt = Time.NowDouble + RecountIntervalSeconds;
		Apply( title, subtitle, costs );
	}

	bool TryResolve( out string id, out string title, out string subtitle, out IReadOnlyList<BuildPieceCost> costs )
	{
		id = null;
		title = null;
		subtitle = null;
		costs = null;
		if ( _interaction is null || !_interaction.IsValid() )
			return false;

		var blueprint = _interaction.FocusedBlueprint;
		if ( blueprint is { IsValid: true, IsBlueprint: true } )
		{
			BuildPieceCatalog.TryGet( blueprint.PieceId, out var data );
			id = blueprint.PieceId;
			title = string.IsNullOrWhiteSpace( data?.DisplayName ) ? "Blueprint" : data.DisplayName;
			subtitle = "Blueprint";
			costs = data?.Costs;
			return true;
		}

		var vehicle = _interaction.FocusedVehicle;
		var partIndex = _interaction.FocusedVehiclePartIndex;
		if ( vehicle is { IsValid: true, IsUnderConstruction: true } && partIndex >= 0 && partIndex < vehicle.ConstructionParts.Count )
		{
			var part = vehicle.ConstructionParts[partIndex];
			id = $"{vehicle.ConstructionPieceId}/{part.Id}";
			title = string.IsNullOrWhiteSpace( part.DisplayName ) ? vehicle.DisplayName : part.DisplayName;
			subtitle = $"{vehicle.DisplayName} blueprint";
			costs = part.Costs;
			return true;
		}

		return false;
	}

	void Apply( string title, string subtitle, IReadOnlyList<BuildPieceCost> costs )
	{
		_title.Text = title;
		_subtitle.Text = subtitle;

		var inventory = _interaction.Components.Get<PlayerInventory>();
		var colors = UiTheme.Colors;
		var free = BuildSettings.FreeBuild;
		var affordable = true;
		var used = 0;
		for ( var i = 0; costs is not null && i < costs.Count && used < _rows.Count; i++ )
		{
			var cost = costs[i];
			if ( cost is null || string.IsNullOrWhiteSpace( cost.ResourceId ) || cost.Amount <= 0 )
				continue;

			var row = _rows[used++];
			var have = inventory is not null ? inventory.CountResource( cost.ResourceId ) : 0;
			var enough = free || have >= cost.Amount;
			affordable &= enough;

			row.Root.Style.Set( "display", "flex" );
			var icon = ResourceDefinitionCatalog.GetIconPath( cost.ResourceId );
			if ( icon != row.AppliedIcon )
			{
				row.AppliedIcon = icon;
				MenuUiTextures.ApplyBackground( row.Icon, icon );
			}

			row.Name.Text = ResourceCatalog.Resolve( cost.ResourceId ).DisplayName;
			row.Count.Text = $"{have} / {cost.Amount}";
			row.Count.Style.FontColor = enough ? colors.PositiveColor : colors.NegativeColor;
		}

		for ( var i = used; i < _rows.Count; i++ )
			_rows[i].Root.Style.Set( "display", "none" );

		_footerKeyCap.Style.Set( "display", affordable ? "flex" : "none" );
		_footerLabel.Text = !affordable ? "Missing materials" : free ? "Build (free build)" : used == 0 ? "Build (free)" : "Build";
		_footerLabel.Style.FontColor = affordable ? colors.TextPrimaryColor : colors.NegativeColor;
	}
}
