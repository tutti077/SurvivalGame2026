using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandbox;

namespace Survival;

/// <summary>
/// Tuning of the downed state (<c>PlayerVitals.Downed.cs</c>) from <c>data/downed_state.json</c>. Mark 2026-12-28: "Can you
/// make it so that when players run out of health they are downed into a crawling state, and they either can die by waiting
/// out the 60s timer, or by forcing death. They can also be revived if teammates have certain augments and carried if
/// players have others." Loaded once; <c>downed_reload</c> re-reads the file. Every peer reads it (the owner for its HUD
/// and crawl speed, the host for the rules).
/// </summary>
public sealed class DownedTuning
{
	const string FilePath = "data/downed_state.json";

	[JsonPropertyName( "bleedOutSeconds" )] public float BleedOutSeconds { get; set; } = 60f;
	[JsonPropertyName( "giveUpHoldSeconds" )] public float GiveUpHoldSeconds { get; set; } = 2f;
	[JsonPropertyName( "crawlSpeedMeters" )] public float CrawlSpeedMeters { get; set; } = 1f;
	[JsonPropertyName( "hitsToKill" )] public int HitsToKill { get; set; } = 2;
	[JsonPropertyName( "killDamage" )] public float KillDamage { get; set; } = 25f;
	[JsonPropertyName( "feralInterestSeconds" )] public float FeralInterestSeconds { get; set; } = 3f;
	[JsonPropertyName( "reviveHoldSeconds" )] public float ReviveHoldSeconds { get; set; } = 5f;
	[JsonPropertyName( "reviveHealthShare" )] public float ReviveHealthShare { get; set; } = 0.25f;
	[JsonPropertyName( "carryPickupHoldSeconds" )] public float CarryPickupHoldSeconds { get; set; } = 1f;
	[JsonPropertyName( "carrySpeedScale" )] public float CarrySpeedScale { get; set; } = 0.7f;
	[JsonPropertyName( "reachMeters" )] public float ReachMeters { get; set; } = 2.2f;
	[JsonPropertyName( "reachFacingDot" )] public float ReachFacingDot { get; set; } = 0.3f;

	static DownedTuning _current;

	public static DownedTuning Current
	{
		get
		{
			_current ??= Load() ?? new DownedTuning();
			return _current;
		}
	}

	[ConCmd( "downed_reload", Help = "Re-read data/downed_state.json (bleed-out time, crawl speed, revive and carry timings)." )]
	public static void ReloadCommand()
	{
		_current = null;
		_ = Current;
		Log.Info( "[Downed] reloaded data/downed_state.json" );
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	static DownedTuning Load()
	{
		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;

				var json = FileSystem.Mounted.ReadAllText( path );
				if ( string.IsNullOrWhiteSpace( json ) )
					continue;

				var tuning = JsonSerializer.Deserialize<DownedTuning>( json, JsonOptions );
				if ( tuning is not null )
					return tuning;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[Downed] could not read {path}: {e.Message}" );
			}
		}

		Log.Warning( "[Downed] data/downed_state.json not found - using built-in defaults." );
		return null;
	}
}
