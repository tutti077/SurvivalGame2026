using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// The wind-up clips' tip path by distance (<c>data/sword_wind_arc.json</c>, written by
/// <c>Blender/scripts/create_sword_anims.py -- windarc</c>): for each Sword_Cocked_* clip, the share of the tip's whole
/// draw reached at each clip frame. The draw (<see cref="PlayerAnimation.WindDrawShare"/>) eases over that distance and
/// maps it back to the clip, so the sword moves at the speed the ease asks for whatever the key spacing (Mark
/// 2026-11-25: weapons have weight - the windup slower than the damage phase; the clip-time draw had the tip leave the
/// waist at ~22 m/s, faster than the 8.5 m/s strike path). Missing file: clip share = distance share.
/// </summary>
public static class SwordWindArc
{
	const string FilePath = "data/sword_wind_arc.json";

	sealed class ArcFile
	{
		[JsonPropertyName( "clips" )]
		public Dictionary<string, float[]> Clips { get; set; }
	}

	/// <summary>Cumulative distance share per clip frame (frame i at clip share i / (n - 1)), by side R / L / Over / Stab.</summary>
	static float[] _right, _left, _over, _stab;
	static bool _loaded;

	public static void ForceReload()
	{
		_loaded = false;
		EnsureLoaded();
	}

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;
		_loaded = true;
		_right = _left = _over = _stab = null;

		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;
				var file = JsonSerializer.Deserialize<ArcFile>( FileSystem.Mounted.ReadAllText( path ) );
				if ( file?.Clips is null )
					continue;
				_right = Valid( file.Clips, "R" );
				_left = Valid( file.Clips, "L" );
				_over = Valid( file.Clips, "Over" );
				_stab = Valid( file.Clips, "Stab" );
				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[SwordWindArc] Failed reading '{path}': {e.Message}" );
			}
		}

		Log.Warning( "[SwordWindArc] No wind-up arc table: the draw runs on clip time." );
	}

	/// <summary>A usable table: at least two frames, starts at 0, ends at 1, never goes back.</summary>
	static float[] Valid( Dictionary<string, float[]> clips, string side )
	{
		if ( !clips.TryGetValue( side, out var arc ) || arc is null || arc.Length < 2 )
			return null;
		for ( var i = 1; i < arc.Length; i++ )
		{
			if ( arc[i] < arc[i - 1] )
				return null;
		}

		return arc[0] <= 1e-4f && arc[^1] >= 0.999f ? arc : null;
	}

	static float[] For( byte attackType )
	{
		EnsureLoaded();
		return attackType switch
		{
			MeleeAttackTypes.Left => _left,
			MeleeAttackTypes.Forward => _over,
			MeleeAttackTypes.Stab => _stab,
			_ => _right
		};
	}

	/// <summary>Clip share → share of the tip's draw.</summary>
	public static float DistanceAt( byte attackType, float clipShare )
	{
		var arc = For( attackType );
		clipShare = Math.Clamp( clipShare, 0f, 1f );
		if ( arc is null )
			return clipShare;

		var f = clipShare * (arc.Length - 1);
		var i = Math.Min( (int)f, arc.Length - 2 );
		return arc[i] + (arc[i + 1] - arc[i]) * (f - i);
	}

	/// <summary>Share of the tip's draw → clip share (the first clip frame that reaches it).</summary>
	public static float ClipAt( byte attackType, float distanceShare )
	{
		var arc = For( attackType );
		distanceShare = Math.Clamp( distanceShare, 0f, 1f );
		if ( arc is null )
			return distanceShare;

		var i = 0;
		while ( i < arc.Length - 2 && arc[i + 1] < distanceShare )
			i++;
		var span = arc[i + 1] - arc[i];
		var u = span > 1e-6f ? (distanceShare - arc[i]) / span : 1f;
		return (i + Math.Clamp( u, 0f, 1f )) / (arc.Length - 1);
	}
}
