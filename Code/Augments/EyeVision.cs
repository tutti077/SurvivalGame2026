using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Rendering;

namespace Survival;

/// <summary>A full-screen view an eye augment puts over the game (one at a time). Add a value + a <see cref="EyeVision"/> spec for a new eye.</summary>
public enum EyeFilter
{
	None = 0,
	/// <summary>Thermal Eye: cold blue world, creatures as heat signatures.</summary>
	Thermal = 1,
}

/// <summary>
/// The shared screen-filter path for every eye augment (Mark 2026-12-23: "For the thermal vision one we should reuse the
/// same game filter system for all the eye augments etc."). Each frame the local pawn's <see cref="PlayerAugments"/> asks
/// for the one filter its eye augments want (<see cref="PlayerAugments.ResolveEyeFilter"/>); this keeps one
/// <see cref="EyeFilterPostProcess"/> on the viewing camera running that filter's view shader, and, for a filter that
/// has one, swaps every player / enemy / animal renderer onto its creature material (the heat bodies) - restoring them
/// when the filter changes or ends. A new eye (night vision, a scan view) is one <see cref="EyeFilter"/> value, one entry
/// in <see cref="Specs"/>, its shader(s), and one line in <see cref="PlayerAugments.ResolveEyeFilter"/>.
/// Client-local: nothing here is networked.
/// </summary>
public static class EyeVision
{
	/// <summary>One filter: the after-opaque view shader, the shader attribute its strength goes in, an optional creature material.</summary>
	public sealed class Spec
	{
		public string ViewShader { get; init; } = string.Empty;
		public string StrengthAttribute { get; init; } = "FilterStrength";
		/// <summary>Empty = the creatures keep their own materials.</summary>
		public string CreatureShader { get; init; } = string.Empty;
		/// <summary>Higher wins when two eye augments want a filter at once.</summary>
		public int Priority { get; init; }
	}

	public static readonly IReadOnlyDictionary<EyeFilter, Spec> Specs = new Dictionary<EyeFilter, Spec>
	{
		[EyeFilter.Thermal] = new Spec
		{
			ViewShader = "shaders/thermal_view.shader",
			StrengthAttribute = "ThermalStrength",
			CreatureShader = "shaders/thermal_body.shader",
			Priority = 10,
		},
	};

	const double RescanSeconds = 0.5;

	static EyeFilter _active;
	static double _nextScanAt;
	static EyeFilterPostProcess _post;
	static readonly Dictionary<ModelRenderer, Material> _overridden = new();

	/// <summary>The filter on screen now.</summary>
	public static EyeFilter Active => _active;

	public static bool IsActive( EyeFilter filter ) => filter != EyeFilter.None && _active == filter;

	/// <summary>The higher-priority of two wanted filters (None loses to anything).</summary>
	public static EyeFilter Stronger( EyeFilter a, EyeFilter b )
	{
		if ( a == EyeFilter.None ) return b;
		if ( b == EyeFilter.None ) return a;
		var pa = Specs.TryGetValue( a, out var sa ) ? sa.Priority : 0;
		var pb = Specs.TryGetValue( b, out var sb ) ? sb.Priority : 0;
		return pb > pa ? b : a;
	}

	/// <summary>Every frame from the local pawn: keep the screen in the requested filter.</summary>
	public static void Tick( Scene scene, EyeFilter wanted )
	{
		if ( scene is null || !scene.IsValid() )
			return;

		if ( wanted != EyeFilter.None && !Specs.ContainsKey( wanted ) )
			wanted = EyeFilter.None;

		if ( wanted != _active )
		{
			// A different filter may want different creature materials (or none): start the overrides over.
			RestoreAll();
			_active = wanted;
			_nextScanAt = 0;
		}

		var spec = _active == EyeFilter.None ? null : Specs[_active];
		var camera = scene.Camera;
		if ( camera is not null && camera.IsValid() )
		{
			if ( _post is null || !_post.IsValid() || _post.GameObject != camera.GameObject )
				_post = camera.GameObject.Components.GetOrCreate<EyeFilterPostProcess>();

			_post.Spec = spec;
			var on = spec is not null;
			if ( _post.Enabled != on )
				_post.Enabled = on;
		}

		if ( spec is null || string.IsNullOrWhiteSpace( spec.CreatureShader ) || Time.NowDouble < _nextScanAt )
			return;

		_nextScanAt = Time.NowDouble + RescanSeconds;
		ScanCreatures( scene, spec );
	}

	static void ScanCreatures( Scene scene, Spec spec )
	{
		var material = Material.FromShader( spec.CreatureShader );
		if ( material is null )
			return;

		// Drop renderers that died since the last pass.
		List<ModelRenderer> dead = null;
		foreach ( var renderer in _overridden.Keys )
		{
			if ( renderer is null || !renderer.IsValid() )
				(dead ??= new()).Add( renderer );
		}

		if ( dead is not null )
		{
			for ( var i = 0; i < dead.Count; i++ )
				_overridden.Remove( dead[i] );
		}

		foreach ( var vitals in scene.GetAllComponents<PlayerVitals>() )
			ApplyTo( vitals?.GameObject, material );

		foreach ( var vitals in scene.GetAllComponents<EntityVitals>() )
			ApplyTo( vitals?.GameObject, material );

		foreach ( var animal in scene.GetAllComponents<AnimalBrain>() )
			ApplyTo( animal?.GameObject, material );
	}

	static void ApplyTo( GameObject root, Material material )
	{
		if ( root is null || !root.IsValid() )
			return;

		foreach ( var renderer in root.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( renderer is null || !renderer.IsValid() || _overridden.ContainsKey( renderer ) )
				continue;

			_overridden[renderer] = renderer.MaterialOverride;
			renderer.MaterialOverride = material;

			// The creature shaders shade by height up the body's bind pose (thermal_body: hot head and torso, cooler limbs).
			var bounds = renderer.Model?.Bounds ?? new BBox( Vector3.Zero, new Vector3( 28f, 28f, 72f ) );
			var size = bounds.Size;
			renderer.Attributes.Set( "ThermalHeight", MathF.Max( 1f, size.z ) );
			renderer.Attributes.Set( "ThermalRadius", MathF.Max( 1f, MathF.Max( size.x, size.y ) * 0.5f ) );
			renderer.Attributes.Set( "ThermalBaseZ", bounds.Mins.z );
		}
	}

	static void RestoreAll()
	{
		foreach ( var (renderer, previous) in _overridden )
		{
			if ( renderer is not null && renderer.IsValid() )
				renderer.MaterialOverride = previous;
		}

		_overridden.Clear();
	}
}

/// <summary>
/// The eye filters' view half: a post-process at the after-opaque stage that runs the active filter's view shader over the
/// frame (thermal: <c>shaders/thermal_view.shader</c>, a cold blue remap). A filter's creature material draws after this
/// pass, untinted. Lives on the viewing camera's object; <see cref="EyeVision.Tick"/> creates it and sets its
/// <see cref="Spec"/>. Was <c>ThermalVisionPostProcess</c> (2026-12-23).
/// </summary>
[Title( "Eye Filter (post)" )]
public sealed class EyeFilterPostProcess : BasePostProcess<EyeFilterPostProcess>
{
	[Property, Range( 0f, 1f )] public float Strength { get; set; } = 1f;

	/// <summary>The filter to draw (set every frame by <see cref="EyeVision"/>); null draws nothing.</summary>
	public EyeVision.Spec Spec { get; set; }

	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );

	public override void Render()
	{
		var spec = Spec;
		if ( spec is null || string.IsNullOrWhiteSpace( spec.ViewShader ) )
			return;

		if ( !_materials.TryGetValue( spec.ViewShader, out var material ) )
			_materials[spec.ViewShader] = material = Material.FromShader( spec.ViewShader );
		if ( material is null )
			return;

		// After the opaque pass, before translucents — a creature material draws on top untinted.
		// WithBackbuffer copies the frame into "ColorBuffer" for the shader to remap.
		Attributes.Set( spec.StrengthAttribute, Math.Clamp( Strength, 0f, 1f ) );
		Blit( BlitMode.WithBackbuffer( material, Stage.AfterOpaque, 100, false ), "EyeFilter" );
	}
}
