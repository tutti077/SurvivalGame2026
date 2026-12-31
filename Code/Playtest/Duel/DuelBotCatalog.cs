#nullable disable
using System;
using System.Collections.Generic;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>How fast one kind of person sees, decides and moves (a <c>humans</c> row of <c>Assets/data/duel_bots.json</c>; the
/// file documents each field and where the numbers come from).</summary>
public sealed class DuelHumanProfile
{
	public string Name { get; set; } = "average";
	public float RtMuSeconds { get; set; } = 0.2f;
	public float RtSigmaSeconds { get; set; } = 0.025f;
	public float RtTauSeconds { get; set; } = 0.045f;
	public float HickSecondsPerBit { get; set; } = 0.06f;
	public float MotorSeconds { get; set; } = 0.06f;
	public float SystemLagSeconds { get; set; } = 0.025f;
	public float WrongSideBase { get; set; } = 0.04f;
	public float WrongSidePressure { get; set; } = 0.2f;
	public float LapseChance { get; set; } = 0.04f;
	public float GuardReleaseMinSeconds { get; set; } = 0.12f;
	public float GuardReleaseMaxSeconds { get; set; } = 0.28f;
	public float AnticipateChance { get; set; } = 0.05f;
}

/// <summary>How one kind of person chooses to fight (a <c>styles</c> row of <c>Assets/data/duel_bots.json</c>).</summary>
public sealed class DuelStyle
{
	public string Name { get; set; } = "mixed";
	public float GuardChance { get; set; } = 0.6f;
	public float ChamberChance { get; set; }
	public float BackstepChance { get; set; } = 0.2f;
	public float RiposteChance { get; set; } = 0.5f;
	public float PunishWhiffChance { get; set; } = 0.6f;
	public float OpenerPauseMinSeconds { get; set; } = 0.5f;
	public float OpenerPauseMaxSeconds { get; set; } = 1.4f;
	public float ChainChance { get; set; } = 0.5f;
	public int MaxChain { get; set; } = 4;
	public float HeavyChance { get; set; } = 0.12f;
	public float HeavyHoldExtraMinSeconds { get; set; } = 0.05f;
	public float HeavyHoldExtraMaxSeconds { get; set; } = 0.3f;
	public float MorphChance { get; set; }
	public float FeintChance { get; set; }
	public float RangeShare { get; set; } = 0.8f;
	public float BackoffAfterSwingChance { get; set; } = 0.2f;
	public float BackoffMeters { get; set; } = 0.5f;
	public float IdleGuardChance { get; set; } = 0.1f;
}

/// <summary>
/// The duel bots' people and play styles, from <c>Assets/data/duel_bots.json</c> (console <c>duel_reload</c>). The same file
/// feeds <c>Tools/combat_duel/reactability.py</c>, so the offline numbers and the in-game duels use the same people.
/// </summary>
public static class DuelBotCatalog
{
	const string FilePath = "data/duel_bots.json";

	static readonly List<DuelHumanProfile> Humans = new();
	static readonly List<DuelStyle> Styles = new();
	static bool _loaded;

	public static IReadOnlyList<DuelHumanProfile> AllHumans
	{
		get { EnsureLoaded(); return Humans; }
	}

	public static IReadOnlyList<DuelStyle> AllStyles
	{
		get { EnsureLoaded(); return Styles; }
	}

	/// <summary>The profile named <paramref name="name"/> (case-insensitive), else "average", else the built-in default.</summary>
	public static DuelHumanProfile Human( string name )
	{
		EnsureLoaded();
		foreach ( var h in Humans )
		{
			if ( string.Equals( h.Name, name, StringComparison.OrdinalIgnoreCase ) )
				return h;
		}

		foreach ( var h in Humans )
		{
			if ( string.Equals( h.Name, "average", StringComparison.OrdinalIgnoreCase ) )
				return h;
		}

		return Humans.Count > 0 ? Humans[0] : new DuelHumanProfile();
	}

	public static bool TryGetStyle( string name, out DuelStyle style )
	{
		EnsureLoaded();
		foreach ( var s in Styles )
		{
			if ( string.Equals( s.Name, name, StringComparison.OrdinalIgnoreCase ) )
			{
				style = s;
				return true;
			}
		}

		style = null;
		return false;
	}

	public static DuelStyle Style( string name ) =>
		TryGetStyle( name, out var s ) ? s : TryGetStyle( "mixed", out var m ) ? m : new DuelStyle();

	public static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		Humans.Clear();
		Styles.Clear();
		foreach ( var path in new[] { FilePath, "Assets/" + FilePath } )
		{
			try
			{
				if ( !FileSystem.Mounted.FileExists( path ) )
					continue;

				var file = JsonSerializer.Deserialize<BotFile>( FileSystem.Mounted.ReadAllText( path ), JsonOptions );
				if ( file is null )
					continue;

				if ( file.Humans is not null )
				{
					foreach ( var h in file.Humans )
					{
						if ( h is not null )
							Humans.Add( h );
					}
				}

				if ( file.Styles is not null )
				{
					foreach ( var s in file.Styles )
					{
						if ( s is not null )
							Styles.Add( s );
					}
				}

				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"[Duel] Failed reading '{path}': {e.Message}" );
			}
		}

		Log.Warning( "[Duel] No duel_bots.json - the duel bots use the built-in average person and mixed style." );
	}

	[ConCmd( "duel_reload" )]
	public static void ConCmdReload()
	{
		_loaded = false;
		EnsureLoaded();
		Log.Info( $"[Duel] {Humans.Count} people and {Styles.Count} play styles loaded." );
	}

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	sealed class BotFile
	{
		public List<DuelHumanProfile> Humans { get; set; }
		public List<DuelStyle> Styles { get; set; }
	}
}
