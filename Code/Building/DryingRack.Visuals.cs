using System;
using Sandbox;

namespace Survival;

/// <summary>
/// The items on the rack, on every peer (Mark 2026-12-16: "When loading/unloading the drying rack players should look at the
/// individual items hanging there (they'll get a white highlight around them) and it'll prompt them to pick up").
/// Each filled slot hangs its item's world model (<c>item_world_models.json</c>) from the ridge pole: the input while it
/// dries, the output once it is ready. The model no longer has meat and hides baked on. The local player's look picks a
/// slot (<see cref="TryPickSlot"/>) and <see cref="SetLocalHighlight"/> outlines it in white; E then takes that one item.
/// </summary>
public sealed partial class DryingRack
{
	/// <summary>Hang points along the ridge (rack-local metres, ridge along Y); the A-frames stand at ±0.95 m.</summary>
	static readonly float[] SlotHangY = { -0.6f, 0f, 0.6f };

	/// <summary>Underside of the ridge pole, rack-local metres above the model centre (drying_rack.obj).</summary>
	const float RidgeUndersideMeters = 0.79f;

	/// <summary>The largest a hung item may be: across the ridge (X), along it (Y) and hanging down (Z), in metres.</summary>
	static readonly Vector3 MaxHangSizeMeters = new( 0.4f, 0.5f, 0.7f );

	/// <summary>How far from a hung item's middle the look ray may pass and still pick it, in metres.</summary>
	const float PickRadiusMeters = 0.3f;

	const string FallbackBoxModelPath = "models/dev/box.vmdl";

	readonly GameObject[] _slotVisuals = new GameObject[SlotCount];
	readonly HighlightOutline[] _slotOutlines = new HighlightOutline[SlotCount];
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
		RebuildSlotVisuals();
	}

	protected override void OnDestroy()
	{
		for ( var i = 0; i < SlotCount; i++ )
			ClearSlotVisual( i );
	}

	/// <summary>The item hanging in <paramref name="slot"/> as every peer sees it.</summary>
	public bool TryGetSlot( int slot, out string inputId, out bool ready )
	{
		inputId = null;
		ready = false;
		if ( slot < 0 || slot >= SlotCount )
			return false;

		var parts = (SlotsState ?? "").Split( ';' );
		if ( slot >= parts.Length || string.IsNullOrEmpty( parts[slot] ) )
			return false;

		var entry = parts[slot];
		ready = entry.EndsWith( '!' );
		inputId = ready ? entry[..^1] : entry;
		return !string.IsNullOrEmpty( inputId );
	}

	/// <summary>What the slot shows: the output once ready, else the input.</summary>
	public string SlotShownItemId( int slot )
	{
		if ( !TryGetSlot( slot, out var input, out var ready ) )
			return null;

		DryingRackCatalog.EnsureLoaded();
		return ready && DryingRackCatalog.TryGetProcess( input, out var process ) ? process.Output : input;
	}

	/// <summary>HUD line for looking at one hung item.</summary>
	public string SlotPromptText( int slot )
	{
		if ( !TryGetSlot( slot, out _, out var ready ) )
			return PromptText;

		var name = ResourceCatalog.Resolve( SlotShownItemId( slot ) ).DisplayName;
		return ready ? $"Pick up {name}" : $"Pick up {name} (still drying)";
	}

	/// <summary>
	/// The filled slot whose hung item the ray <paramref name="origin"/> + t·<paramref name="direction"/> passes nearest,
	/// within <see cref="PickRadiusMeters"/> and no further than <paramref name="maxDistance"/> along the ray.
	/// </summary>
	public bool TryPickSlot( Vector3 origin, Vector3 direction, float maxDistance, out int slot, out float alongRay )
	{
		slot = -1;
		alongRay = 0f;
		if ( !IsBuilt )
			return false;

		direction = direction.Normal;
		var radius = TerrainWorldUnits.MetersToEngine( PickRadiusMeters );
		var best = radius * radius;
		for ( var i = 0; i < SlotCount; i++ )
		{
			if ( !TryGetSlot( i, out _, out _ ) )
				continue;

			var centre = SlotWorldCentre( i );
			var t = Vector3.Dot( centre - origin, direction );
			if ( t <= 0f || t > maxDistance )
				continue;

			var miss = (origin + direction * t - centre).LengthSquared;
			if ( miss > best )
				continue;

			best = miss;
			slot = i;
			alongRay = t;
		}

		return slot >= 0;
	}

	/// <summary>Middle of the hung item in <paramref name="slot"/> (its drawn bounds when there is one).</summary>
	public Vector3 SlotWorldCentre( int slot )
	{
		var visual = slot >= 0 && slot < SlotCount ? _slotVisuals[slot] : null;
		var renderer = visual is not null && visual.IsValid() ? visual.Components.Get<ModelRenderer>() : null;
		if ( renderer is not null && renderer.IsValid() && renderer.Model is { IsError: false } )
			return renderer.Bounds.Center;

		var y = slot >= 0 && slot < SlotCount ? SlotHangY[slot] : 0f;
		var local = new Vector3( 0f, y, RidgeUndersideMeters - MaxHangSizeMeters.z * 0.5f ) * BuildModuleDimensions.UnitsPerMeter;
		return GameObject.WorldTransform.PointToWorld( local );
	}

	/// <summary>This peer only: outline <paramref name="slot"/> in white (-1 clears it).</summary>
	public void SetLocalHighlight( int slot )
	{
		if ( slot == _highlightedSlot )
			return;

		_highlightedSlot = slot;
		ApplyHighlight();
	}

	void ApplyHighlight()
	{
		for ( var i = 0; i < SlotCount; i++ )
		{
			var outline = _slotOutlines[i];
			if ( outline is not null && outline.IsValid() )
				outline.Enabled = i == _highlightedSlot;
		}
	}

	void RebuildSlotVisuals()
	{
		for ( var i = 0; i < SlotCount; i++ )
		{
			ClearSlotVisual( i );
			var id = SlotShownItemId( i );
			if ( !string.IsNullOrEmpty( id ) )
				BuildSlotVisual( i, id );
		}

		ApplyHighlight();
	}

	void ClearSlotVisual( int slot )
	{
		var visual = _slotVisuals[slot];
		if ( visual is not null && visual.IsValid() )
			visual.Destroy();

		_slotVisuals[slot] = null;
		_slotOutlines[slot] = null;
	}

	void BuildSlotVisual( int slot, string itemId )
	{
		Model model = null;
		if ( ItemWorldModelCatalog.TryGetModelPath( itemId, out var path ) )
			model = Model.Load( path );
		var isFallback = model is null || model.IsError;
		if ( isFallback )
			model = Model.Load( FallbackBoxModelPath );
		if ( model is null || model.IsError )
			return;

		var child = new GameObject( true, $"rack_item_{slot}" );
		child.Flags |= GameObjectFlags.NotSaved;
		child.Parent = GameObject;
		child.Tags.Add( "ignore" );

		var renderer = child.Components.Create<ModelRenderer>();
		renderer.Model = model;

		var bounds = model.Bounds;
		var size = bounds.Size;
		// a flat item (a hide, a strip) hangs as a sheet along the ridge instead of lying flat
		var rotation = size.z <= size.x && size.z <= size.y ? Rotation.FromPitch( 90f ) : Rotation.Identity;
		var turnedSize = RotatedSize( bounds, rotation );

		var upm = BuildModuleDimensions.UnitsPerMeter;
		var scale = isFallback ? 0.15f * upm / Math.Max( 0.01f, size.x ) : ItemWorldModelCatalog.GetDropScale( itemId );
		scale = Math.Min( scale, MaxHangSizeMeters.x * upm / Math.Max( 0.01f, turnedSize.x ) );
		scale = Math.Min( scale, MaxHangSizeMeters.y * upm / Math.Max( 0.01f, turnedSize.y ) );
		scale = Math.Min( scale, MaxHangSizeMeters.z * upm / Math.Max( 0.01f, turnedSize.z ) );
		scale = Math.Max( 0.01f, scale );

		var hangTop = new Vector3( 0f, SlotHangY[slot], RidgeUndersideMeters ) * upm;
		child.LocalRotation = rotation;
		child.LocalScale = new Vector3( scale );
		// centred under the hang point, its top touching the ridge
		child.LocalPosition = hangTop - rotation * (bounds.Center * scale) - Vector3.Up * (turnedSize.z * scale * 0.5f);

		var outline = child.Components.Create<HighlightOutline>();
		outline.Color = Color.White;
		outline.Enabled = false;

		_slotVisuals[slot] = child;
		_slotOutlines[slot] = outline;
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
