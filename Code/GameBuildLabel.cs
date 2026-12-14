using Sandbox;

namespace Game;

/// <summary>
/// Visible build label (bottom-right watermark + assistant chat footer). The number lives in
/// <c>Assets/data/build_label.txt</c>, a data file, so bumping it never recompiles the game.
/// Versioning: bump patch (third) each prompt. The minor (middle) segment moves only when the user asks for it — there is no automatic rollover.
/// </summary>
public static class GameBuildLabel
{
	const string FilePath = "data/build_label.txt";
	const float RereadSeconds = 5f;

	static string _display;
	static RealTimeSince _sinceRead;

	/// <summary>The label text, re-read from the data file at most every 5 s.</summary>
	public static string Display
	{
		get
		{
			if ( _display is not null && _sinceRead < RereadSeconds )
				return _display;

			_sinceRead = 0;
			try
			{
				if ( FileSystem.Mounted.FileExists( FilePath ) )
				{
					var text = FileSystem.Mounted.ReadAllText( FilePath )?.Trim();
					if ( !string.IsNullOrEmpty( text ) )
						_display = text;
				}
			}
			catch
			{
				// Caught mid-write: keep the last value, the next read gets it whole.
			}

			return _display ??= "0.0.0";
		}
	}
}
