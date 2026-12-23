using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The items in the slots, on every peer (Mark 2026-12-17: "by default those models should be empty"; Mark 2026-12-16 on
/// the rack: "players should look at the individual items hanging there (they'll get a white highlight around them)").
/// Each filled slot shows its item's world model (<c>item_world_models.json</c>) at the slot's anchor: the input while it
/// processes (raw meat on the spit, a hide on the rack), the output once ready (cooked meat, leather). The local player's
/// look picks a slot by its data box (<see cref="TryPickSlot"/>), and <see cref="SetLocalHighlight"/> outlines a filled
/// one in white.
/// </summary>
public sealed partial class CraftingSlotStation
{
	const string FallbackBoxModelPath = "models/dev/box.vmdl";

	GameObject[] _slotVisuals = Array.Empty<GameObject>();
	HighlightOutline[] _slotOutlines = Array.Empty<HighlightOutline>();
	string[] _shownItemIds = Array.Empty<string>();
	string _shownSlotsState;
	int _highlightedSlot = -1;

	protected override void OnUpdate()
	{
		if ( !IsBuilt )
			return;

		var state = SlotsState ?? "";
		if ( state == _shownSlotsState )
			return;

		_shownSlotsState = state;
		RefreshSlotVisuals();
	}

	protected override void OnDestroy()
	{
		for ( var i = 0; i < _slotVisuals.Length; i++ )
			ClearSlotVisual( i );
	}

	/// <summary>Slot state as every peer sees it: the input id, whether it is done, waiting for a fire, and its progress (0-99, steps of 5).</summary>
	public bool TryGetSlot( int slot, out string inputId, out bool ready, out bool stalled, out int percent )
	{
		inputId = null;
		ready = false;
		stalled = false;
		percent = 0;
		if ( slot < 0 )
			return false;

		var parts = (SlotsState ?? "").Split( ';' );
		if ( slot >= parts.Length || string.IsNullOrEmpty( parts[slot] ) )
			return false;

		var entry = parts[slot];
		if ( entry.EndsWith( '!' ) )
		{
			ready = true;
			inputId = entry[..^1];
		}
		else if ( entry.EndsWith( '#' ) )
		{
			stalled = true;
			inputId = entry[..^1];
		}
		else
		{
			var tilde = entry.IndexOf( '~' );
			inputId = tilde >= 0 ? entry[..tilde] : entry;
			if ( tilde >= 0 )
				int.TryParse( entry[(tilde + 1)..], out percent );
		}

		return !string.IsNullOrEmpty( inputId );
	}

	public bool IsSlotFilled( int slot ) => TryGetSlot( slot, out _, out _, out _, out _ );

	/// <summary>What the slot shows: the output once ready, else the input.</summary>
	public string SlotShownItemId( int slot )
	{
		if ( !TryGetSlot( slot, out var input, out var ready, out _, out _ ) )
			return null;

		var definition = Definition;
		return ready && definition is not null && definition.TryGetProcess( input, out var process ) ? process.Output : input;
	}

	/// <summary>HUD line for looking at a filled slot: take the finished item, or take the input back while it processes.</summary>
	public string FilledSlotPromptText( int slot )
	{
		if ( !TryGetSlot( slot, out _, out var ready, out var stalled, out var percent ) )
			return FramePromptText;

		var name = ResourceCatalog.Resolve( SlotShownItemId( slot ) ).DisplayName;
		if ( ready )
			return $"Take {name}";
		if ( stalled )
			return $"Pick up {name} (needs a lit fire)";
		var word = Definition?.ProcessingWord ?? "processing";
		return $"Pick up {name} ({word} {percent}%)";
	}

	/// <summary>
	/// The slot whose box the ray <paramref name="origin"/> + t·<paramref name="direction"/> enters first, no further than
	/// <paramref name="maxDistance"/> along the ray. Empty slots count too: looking where an item goes is how it is added.
	/// </summary>
	public bool TryPickSlot( Vector3 origin, Vector3 direction, float maxDistance, out int slot, out float alongRay )
	{
		slot = -1;
		alongRay = 0f;
		var definition = IsBuilt ? Definition : null;
		if ( definition is null || maxDistance <= 0f )
			return false;

		direction = direction.Normal;
		var xf = GameObject.WorldTransform;
		var localOrigin = xf.PointToLocal( origin );
		var localEnd = xf.PointToLocal( origin + direction * maxDistance );
		var localRay = localEnd - localOrigin;
		var upm = BuildModuleDimensions.UnitsPerMeter;

		var best = float.MaxValue;
		for ( var i = 0; i < definition.Slots.Count; i++ )
		{
			var area = definition.Slots[i];
			var centre = area.AreaCentreMeters * upm;
			var half = area.SizeMeters * (upm * 0.5f);
			if ( !TryRayBox( localOrigin, localRay, centre - half, centre + half, out var fraction ) || fraction >= best )
				continue;

			best = fraction;
			slot = i;
		}

		if ( slot < 0 )
			return false;

		alongRay = best * maxDistance;
		return true;
	}

	/// <summary>Slab test: the fraction 0-1 of <paramref name="ray"/> where it enters the box (0 when it starts inside).</summary>
	static bool TryRayBox( Vector3 start, Vector3 ray, Vector3 mins, Vector3 maxs, out float enter )
	{
		enter = 0f;
		var exit = 1f;
		for ( var axis = 0; axis < 3; axis++ )
		{
			var s = Axis( start, axis );
			var d = Axis( ray, axis );
			var lo = Axis( mins, axis );
			var hi = Axis( maxs, axis );
			if ( Math.Abs( d ) < 1e-6f )
			{
				if ( s < lo || s > hi )
					return false;
				continue;
			}

			var t0 = (lo - s) / d;
			var t1 = (hi - s) / d;
			if ( t0 > t1 )
				(t0, t1) = (t1, t0);
			enter = Math.Max( enter, t0 );
			exit = Math.Min( exit, t1 );
			if ( enter > exit )
				return false;
		}

		return true;
	}

	static float Axis( Vector3 v, int axis ) => axis == 0 ? v.x : axis == 1 ? v.y : v.z;

	/// <summary>Middle of <paramref name="slot"/>'s box in the world.</summary>
	public Vector3 SlotWorldCentre( int slot )
	{
		var definition = Definition;
		if ( definition is null || slot < 0 || slot >= definition.Slots.Count )
			return GameObject.WorldPosition;

		return GameObject.WorldTransform.PointToWorld( definition.Slots[slot].AreaCentreMeters * BuildModuleDimensions.UnitsPerMeter );
	}

	/// <summary>This peer only: outline the item in <paramref name="slot"/> in white (-1 clears it; an empty slot has nothing to outline).</summary>
	public void SetLocalHighlight( int slot )
	{
		if ( slot == _highlightedSlot )
			return;

		_highlightedSlot = slot;
		ApplyHighlight();
	}

	void ApplyHighlight()
	{
		for ( var i = 0; i < _slotOutlines.Length; i++ )
		{
			var outline = _slotOutlines[i];
			if ( outline is not null && outline.IsValid() )
				outline.Enabled = i == _highlightedSlot;
		}
	}

	void EnsureVisualArrays()
	{
		var count = SlotCount;
		if ( _slotVisuals.Length == count )
			return;

		for ( var i = 0; i < _slotVisuals.Length; i++ )
			ClearSlotVisual( i );

		_slotVisuals = new GameObject[count];
		_slotOutlines = new HighlightOutline[count];
		_shownItemIds = new string[count];
	}

	/// <summary>Rebuild only the slots whose shown item changed (raw → cooked swaps one model; progress ticks rebuild nothing).</summary>
	void RefreshSlotVisuals()
	{
		EnsureVisualArrays();
		for ( var i = 0; i < _slotVisuals.Length; i++ )
		{
			var id = SlotShownItemId( i );
			var visualGone = _slotVisuals[i] is null || !_slotVisuals[i].IsValid();
			if ( string.Equals( id, _shownItemIds[i], StringComparison.OrdinalIgnoreCase ) && (string.IsNullOrEmpty( id ) || !visualGone) )
				continue;

			ClearSlotVisual( i );
			_shownItemIds[i] = id;
			if ( !string.IsNullOrEmpty( id ) )
				BuildSlotVisual( i, id );
		}

		ApplyHighlight();
	}

	void ClearSlotVisual( int slot )
	{
		if ( slot < 0 || slot >= _slotVisuals.Length )
			return;

		var visual = _slotVisuals[slot];
		if ( visual is not null && visual.IsValid() )
			visual.Destroy();

		_slotVisuals[slot] = null;
		_slotOutlines[slot] = null;
		_shownItemIds[slot] = null;
	}

	void BuildSlotVisual( int slot, string itemId )
	{
		var definition = Definition;
		if ( definition is null || slot < 0 || slot >= definition.Slots.Count )
			return;

		var area = definition.Slots[slot];
		Model model = null;
		if ( ItemWorldModelCatalog.TryGetModelPath( itemId, out var path ) )
			model = Model.Load( path );
		var isFallback = model is null || model.IsError;
		if ( isFallback )
			model = Model.Load( FallbackBoxModelPath );
		if ( model is null || model.IsError )
			return;

		var child = new GameObject( true, $"craft_slot_item_{slot}" );
		child.Flags |= GameObjectFlags.NotSaved;
		child.Parent = GameObject;
		child.Tags.Add( "ignore" );

		var renderer = child.Components.Create<ModelRenderer>();
		renderer.Model = model;

		var bounds = model.Bounds;
		var size = bounds.Size;
		Rotation rotation;
		if ( area.Mount == CraftingSlotMount.Hang )
		{
			// a flat item (a hide, a strip) hangs as a sheet along the ridge instead of lying flat
			rotation = size.z <= size.x && size.z <= size.y ? Rotation.FromPitch( 90f ) : Rotation.Identity;
		}
		else
		{
			// on a skewer the long side runs along the bar (station Y)
			rotation = size.x > size.y ? Rotation.FromYaw( 90f ) : Rotation.Identity;
		}

		var turnedSize = RotatedSize( bounds, rotation );
		var upm = BuildModuleDimensions.UnitsPerMeter;
		var max = area.SizeMeters;
		var scale = isFallback ? 0.15f * upm / Math.Max( 0.01f, size.x ) : ItemWorldModelCatalog.GetDropScale( itemId );
		scale = Math.Min( scale, max.x * upm / Math.Max( 0.01f, turnedSize.x ) );
		scale = Math.Min( scale, max.y * upm / Math.Max( 0.01f, turnedSize.y ) );
		scale = Math.Min( scale, max.z * upm / Math.Max( 0.01f, turnedSize.z ) );
		scale = Math.Max( 0.01f, scale );

		var anchor = area.AnchorMeters * upm;
		child.LocalRotation = rotation;
		child.LocalScale = new Vector3( scale );
		// centred on the anchor; a hung item drops by half its height so its top touches it
		var drop = area.Mount == CraftingSlotMount.Hang ? Vector3.Up * (turnedSize.z * scale * 0.5f) : Vector3.Zero;
		child.LocalPosition = anchor - rotation * (bounds.Center * scale) - drop;

		var outline = child.Components.Create<HighlightOutline>();
		outline.Color = Color.White;
		outline.Enabled = false;

		_slotVisuals[slot] = child;
		_slotOutlines[slot] = outline;
		_shownItemIds[slot] = itemId;
	}

	static Vector3 RotatedSize( BBox bounds, Rotation rotation )
	{
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		for ( var i = 0; i < 8; i++ )
		{
			var corner = new Vector3(
				(i & 1) == 0 ? bounds.Mins.x : bounds.Maxs.x,
				(i & 2) == 0 ? bounds.Mins.y : bounds.Maxs.y,
				(i & 4) == 0 ? bounds.Mins.z : bounds.Maxs.z );
			var p = rotation * corner;
			min = Vector3.Min( min, p );
			max = Vector3.Max( max, p );
		}

		return max - min;
	}
}
