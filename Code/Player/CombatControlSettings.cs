using System;
using System.Text.Json;
using Sandbox;

namespace Survival;

/// <summary>
/// This player's combat options (Settings > Controls and Game settings), saved on this machine. Owner-side input and
/// presentation only: the host never needs them.
/// <para><b>Fluid block</b> (Mark 2026-11-18, on by default - "its how the game works now"): while the guard is held, a
/// mouse flick moves it to another side. Off: the guard keeps the side it rose on, and changing sides needs the block
/// button released and pressed again. With it on, holding attack as well as block keeps the guard on its side (the
/// block pivot: turn the body without the look moving the guard) - see <see cref="PlayerCombat"/>.</para>
/// <para><b>Combat sensitivity</b> (Mark 2026-11-18: "the sensitivity for the crosshair flipping left right overhead.
/// 10 should be way slower/harder to flip, more deliberate of a movement. maybe like an inch"): 1 (default) = the flip
/// as it always was; each step asks for more mouse travel before the attack / guard direction changes, up to about
/// 100 px at 10 (<see cref="DirectionFlipPixelScale"/>), and lets a slower movement add up
/// (<see cref="DirectionEvidenceDecayScale"/>).</para>
/// <para><b>Show damage information</b> (off by default): a line under the crosshair with the damage of the last hit
/// and the turn bonus / penalty it carried (<c>PlayerCombat.DamageInfo.cs</c>).</para>
/// <para><b>Chamber training</b> (Mark 2026-11-25, off by default): the incoming-attack arrow turns blue during the chamber
/// window, when a mirrored tap chambers the blow (<c>PlayerCombat.ChamberWindow.cs</c>). Paint only: the rule is the same
/// with it off.</para>
/// <para><b>Parry training</b> (Mark 2026-11-25, off by default): the arrow turns yellow during the parry press window, when
/// a block press parries the blow (<c>PlayerCombat.ParryWindow.cs</c>). Paint only, like chamber training.</para>
/// <para><b>Grapple auto reel-in</b> (Mark 2026-11-28, Scroll by default): what turns the winch on without the reel in key
/// held - a wheel notch in the first second after the hook is fired, a double tap of reel in, or nothing
/// (<c>PlayerMovement.PollAutoReelInput</c>).</para>
/// <para><b>Flip sword directions</b> (Mark 2026-12-29, Playtest notes: "Add the option to make the sword attacks left/right
/// flipped, add that to gamesettings &gt; combat, that should be our new default for the directions"; on by default): moving the
/// mouse right picks the right attack and left the left one. Off is the old mapping, where the mouse's side was mirrored onto
/// the swing (right picked the left attack). The teardrop and the swing always agree, either way
/// (<c>PlayerCombat.UpdatePrimarySwingEvidence</c>); the guard's side is not touched.</para>
/// </summary>
public enum GrappleAutoReelMode
{
	Off = 0,
	Scroll = 1,
	DoubleTap = 2,
}

public static class CombatControlSettings
{
	const string FileName = "combat_controls.json";

	public const int MinSensitivity = 1;
	public const int MaxSensitivity = 10;
	/// <summary>The flip thresholds at <see cref="MaxSensitivity"/> are this many times the level 1 ones (7 px → ~100 px).</summary>
	const float MaxFlipPixelScale = 14f;
	/// <summary>The mouse evidence lasts this many times longer at <see cref="MaxSensitivity"/>, so a deliberate movement adds up.</summary>
	const float MaxEvidenceDecayScale = 2.5f;

	static bool _loaded;
	static bool _fluidBlock = true;
	static int _sensitivity = MinSensitivity;
	static bool _showDamageInfo;
	static bool _chamberTraining;
	static bool _parryTraining;
	static GrappleAutoReelMode _grappleAutoReel = GrappleAutoReelMode.Scroll;
	static bool _flipSwordDirections = true;

	public static bool FluidBlock
	{
		get
		{
			EnsureLoaded();
			return _fluidBlock;
		}
	}

	public static int Sensitivity
	{
		get
		{
			EnsureLoaded();
			return _sensitivity;
		}
	}

	public static bool ShowDamageInfo
	{
		get
		{
			EnsureLoaded();
			return _showDamageInfo;
		}
	}

	public static bool ChamberTraining
	{
		get
		{
			EnsureLoaded();
			return _chamberTraining;
		}
	}

	public static bool ParryTraining
	{
		get
		{
			EnsureLoaded();
			return _parryTraining;
		}
	}

	public static GrappleAutoReelMode GrappleAutoReel
	{
		get
		{
			EnsureLoaded();
			return _grappleAutoReel;
		}
	}

	/// <summary>On (default): the mouse's side is the attack's side. Off: the old mirrored mapping.</summary>
	public static bool FlipSwordDirections
	{
		get
		{
			EnsureLoaded();
			return _flipSwordDirections;
		}
	}

	/// <summary>0 at level 1 … 1 at level 10.</summary>
	static float SensitivityShare => (Sensitivity - MinSensitivity) / (float)(MaxSensitivity - MinSensitivity);

	/// <summary>Multiplier on the pixels of mouse travel a direction flip needs (1 at level 1, geometric to 14 at level 10).</summary>
	public static float DirectionFlipPixelScale => MathF.Pow( MaxFlipPixelScale, SensitivityShare );

	/// <summary>Multiplier on how long mouse movement counts toward a flip (1 at level 1, 2.5 at level 10).</summary>
	public static float DirectionEvidenceDecayScale => 1f + (MaxEvidenceDecayScale - 1f) * SensitivityShare;

	public static void SetFluidBlock( bool on )
	{
		EnsureLoaded();
		if ( _fluidBlock == on )
			return;

		_fluidBlock = on;
		Save();
	}

	public static void SetSensitivity( int level )
	{
		EnsureLoaded();
		level = Math.Clamp( level, MinSensitivity, MaxSensitivity );
		if ( _sensitivity == level )
			return;

		_sensitivity = level;
		Save();
	}

	public static void SetShowDamageInfo( bool on )
	{
		EnsureLoaded();
		if ( _showDamageInfo == on )
			return;

		_showDamageInfo = on;
		Save();
	}

	public static void SetChamberTraining( bool on )
	{
		EnsureLoaded();
		if ( _chamberTraining == on )
			return;

		_chamberTraining = on;
		Save();
	}

	public static void SetParryTraining( bool on )
	{
		EnsureLoaded();
		if ( _parryTraining == on )
			return;

		_parryTraining = on;
		Save();
	}

	public static void SetFlipSwordDirections( bool on )
	{
		EnsureLoaded();
		if ( _flipSwordDirections == on )
			return;

		_flipSwordDirections = on;
		Save();
	}

	public static void SetGrappleAutoReel( GrappleAutoReelMode mode )
	{
		EnsureLoaded();
		if ( !Enum.IsDefined( typeof( GrappleAutoReelMode ), mode ) || _grappleAutoReel == mode )
			return;

		_grappleAutoReel = mode;
		Save();
	}

	static void EnsureLoaded()
	{
		if ( _loaded )
			return;

		_loaded = true;
		try
		{
			if ( !FileSystem.Data.FileExists( FileName ) )
				return;

			var data = JsonSerializer.Deserialize<SettingsFile>( FileSystem.Data.ReadAllText( FileName ) );
			if ( data is null )
				return;

			_fluidBlock = data.FluidBlock;
			_sensitivity = Math.Clamp( data.Sensitivity, MinSensitivity, MaxSensitivity );
			_showDamageInfo = data.ShowDamageInfo;
			_chamberTraining = data.ChamberTraining;
			_parryTraining = data.ParryTraining;
			_flipSwordDirections = data.FlipSwordDirections;
			_grappleAutoReel = Enum.IsDefined( typeof( GrappleAutoReelMode ), data.GrappleAutoReel ) ? (GrappleAutoReelMode)data.GrappleAutoReel : GrappleAutoReelMode.Scroll;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[CombatControls] Failed to load: {ex.Message}" );
		}
	}

	static void Save()
	{
		try
		{
			var file = new SettingsFile { FluidBlock = _fluidBlock, Sensitivity = _sensitivity, ShowDamageInfo = _showDamageInfo, ChamberTraining = _chamberTraining,
				ParryTraining = _parryTraining, GrappleAutoReel = (int)_grappleAutoReel, FlipSwordDirections = _flipSwordDirections };
			FileSystem.Data.WriteAllText( FileName, JsonSerializer.Serialize( file, JsonOptions ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[CombatControls] Failed to save: {ex.Message}" );
		}
	}

	static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	sealed class SettingsFile
	{
		public bool FluidBlock { get; set; } = true;
		public int Sensitivity { get; set; } = MinSensitivity;
		public bool ShowDamageInfo { get; set; }
		public bool ChamberTraining { get; set; }
		public bool ParryTraining { get; set; }
		public int GrappleAutoReel { get; set; } = (int)GrappleAutoReelMode.Scroll;
		/// <summary>A file saved before the setting existed reads as on, the new default.</summary>
		public bool FlipSwordDirections { get; set; } = true;
	}
}
