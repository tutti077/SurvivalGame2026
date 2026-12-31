#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Sandbox;

namespace Survival;

/// <summary>
/// The duel run's report (<c>duel_&lt;stamp&gt;_v&lt;build&gt;.md</c> beside the events file), answering Mark's three questions
/// first: is spamming the best plan, which attacks cannot be reacted to at human speed, which are trivially reactable; then
/// the tables they come from (matchups, styles, every kind of swing against every kind of person, measured timing windows,
/// guard misses). Verdicts use the same lines as <c>Tools/combat_duel/reactability.py</c>.
/// </summary>
static class DuelReport
{
	const int MinAttempts = 4;

	static string P( double share ) => double.IsNaN( share ) ? "-" : $"{share * 100:0} %";

	static string S( double seconds ) => double.IsNaN( seconds ) ? "-" : seconds.ToString( "0.000", CultureInfo.InvariantCulture ) + " s";

	static double Median( IEnumerable<double> values )
	{
		var list = values.Where( v => !double.IsNaN( v ) && !double.IsInfinity( v ) ).OrderBy( v => v ).ToList();
		if ( list.Count == 0 )
			return double.NaN;
		return list.Count % 2 == 1 ? list[list.Count / 2] : (list[list.Count / 2 - 1] + list[list.Count / 2]) * 0.5;
	}

	static string StyleOf( string label )
	{
		if ( string.IsNullOrEmpty( label ) )
			return "?";
		if ( label.StartsWith( "feral", StringComparison.OrdinalIgnoreCase ) )
			return "feral";
		var slash = label.IndexOf( '/' );
		return slash > 0 ? label[..slash] : label;
	}

	/// <summary>A read that tried to guard on what it saw (not a guess, not a lapse), or that never got to read it in time.</summary>
	static bool IsGuardAttempt( DuelRead r ) =>
		r is not null && !r.Anticipated && (r.Decision.StartsWith( "guard", StringComparison.Ordinal ) || r.Decision == "gone");

	static bool Stopped( DuelSwing s ) => s.Outcome is "blocked" or "chambered";

	sealed class KindRow
	{
		public string Kind;
		public string Human;
		public int Swings;
		public int Attempts;
		public int Blocked;
		public int Late;
		public int WrongSide;
		public int Gone;
		public int TrueCombos;
		public double MedianAvailable;
		public double MedianReaction;
		public string Verdict;
		public double BlockShare => Attempts == 0 ? double.NaN : (double)Blocked / Attempts;
	}

	public static void Write( DuelRecorder rec )
	{
		try
		{
			var md = Build( rec );
			FileSystem.Data.CreateDirectory( DuelRecorder.Folder );
			FileSystem.Data.WriteAllText( rec.ReportPath, md );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[Duel] could not write the report: {e}" );
		}
	}

	static List<KindRow> KindRows( DuelRecorder rec )
	{
		var rows = new List<KindRow>();
		foreach ( var group in rec.Swings.Where( s => s.Outcome is not ("feinted" or "cancelled") )
			         .GroupBy( s => (s.Kind, s.DefenderHuman) ) )
		{
			var list = group.ToList();
			var attempts = list.Where( s => IsGuardAttempt( s.Read ) ).ToList();
			var row = new KindRow
			{
				Kind = group.Key.Kind,
				Human = group.Key.DefenderHuman,
				Swings = list.Count,
				Attempts = attempts.Count,
				Blocked = attempts.Count( Stopped ),
				Gone = attempts.Count( s => s.Read.Decision == "gone" ),
				TrueCombos = list.Count( s => s.TrueCombo ),
				MedianAvailable = Median( list.Select( s => s.AvailableSeconds ) ),
				MedianReaction = Median( attempts.Select( s => (double)s.Read.ReactionSeconds ) )
			};
			foreach ( var s in attempts.Where( s => s.Outcome == "hit" ) )
			{
				var r = s.Read;
				if ( r.Decision == "gone" )
					continue;
				if ( r.GuardSide != s.CorrectSide )
					row.WrongSide++;
				else if ( double.IsNaN( r.GuardUpAt ) || r.GuardUpAt > s.ContactAt )
					row.Late++;
			}

			row.Verdict = Verdict( row );
			rows.Add( row );
		}

		return rows.OrderBy( r => r.Kind ).ThenBy( r => HumanOrder( r.Human ) ).ToList();
	}

	static int HumanOrder( string human )
	{
		var list = DuelBotCatalog.AllHumans;
		for ( var i = 0; i < list.Count; i++ )
		{
			if ( string.Equals( list[i].Name, human, StringComparison.OrdinalIgnoreCase ) )
				return i;
		}

		return 99;
	}

	static string Verdict( KindRow row )
	{
		if ( row.Swings > 0 && row.TrueCombos * 2 >= row.Swings )
			return "true combo";
		if ( row.Attempts < MinAttempts )
			return "too few";
		var wrongBase = DuelBotCatalog.Human( row.Human ).WrongSideBase;
		var ceiling = 1.0 - wrongBase;
		if ( row.BlockShare >= 0.95 * ceiling )
			return "trivial";
		if ( row.BlockShare < 0.30 * ceiling )
			return "guess only";
		return "skill check";
	}

	static string Build( DuelRecorder rec )
	{
		var sb = new StringBuilder();
		sb.AppendLine( "# Duel bots report" );
		sb.AppendLine();
		sb.AppendLine( $"Build {(global::Game.GameBuildLabel.Display)} · mode {rec.Mode} · {rec.Rounds.Count} round(s) · {rec.Swings.Count} swings · {rec.Reads.Count} reads. " );
		sb.AppendLine( $"Rules: {rec.Rules}." );
		var people = string.Join( ", ", DuelBotCatalog.AllHumans.Select( h => $"{h.Name} {new DuelHuman( h, 1 ).MeanSideRead:0.000} s" ) );
		sb.AppendLine( $"People (mean time from the red marker to a guard press reaching the game): {people}." );
		sb.AppendLine();

		var kinds = KindRows( rec );
		AppendAnswers( sb, rec, kinds );
		AppendMatchups( sb, rec );
		AppendStyles( sb, rec );
		AppendKinds( sb, kinds );
		AppendStreaks( sb, rec );
		AppendWindows( sb, rec );
		AppendMisses( sb, rec );

		if ( rec.Notes.Count > 0 )
		{
			sb.AppendLine( "## Notes" );
			sb.AppendLine();
			foreach ( var n in rec.Notes )
				sb.AppendLine( $"- {n}" );
			sb.AppendLine();
		}

		sb.AppendLine( $"Events: `{rec.JsonlPath}` (one JSON object per line; `python Tools/combat_duel/duel_report.py <file or folder>` sums several runs)." );
		return sb.ToString();
	}

	static void AppendAnswers( StringBuilder sb, DuelRecorder rec, List<KindRow> kinds )
	{
		sb.AppendLine( "## Answers" );
		sb.AppendLine();

		// Spam: how the spammer does against every other style.
		var spamRounds = rec.Rounds.Where( r => (StyleOf( r.LabelA ) == "spammer") != (StyleOf( r.LabelB ) == "spammer") ).ToList();
		if ( spamRounds.Count > 0 )
		{
			var wins = spamRounds.Count( r => r.Winner >= 0 && StyleOf( r.Winner == 0 ? r.LabelA : r.LabelB ) == "spammer" );
			var losses = spamRounds.Count( r => r.Winner >= 0 && StyleOf( r.Winner == 0 ? r.LabelA : r.LabelB ) != "spammer" );
			var share = (double)wins / spamRounds.Count;
			var against = spamRounds.GroupBy( r => StyleOf( r.LabelA ) == "spammer" ? StyleOf( r.LabelB ) : StyleOf( r.LabelA ) )
				.Select( g =>
				{
					var w = g.Count( r => r.Winner >= 0 && StyleOf( r.Winner == 0 ? r.LabelA : r.LabelB ) == "spammer" );
					return $"{g.Key} {w}/{g.Count()}";
				} );
			var verdict = share > 0.55 ? "Yes, spamming is the best plan here" : share < 0.45 ? "No, spamming loses" : "Spamming is about even";
			sb.AppendLine( $"- **Spam:** {verdict}: the spammer won {wins} and lost {losses} of {spamRounds.Count} rounds against other styles ({string.Join( ", ", against )})." );
		}
		else
			sb.AppendLine( "- **Spam:** no spammer played a different style in this run (duel_matrix or duel_bots spammer <style> answers it)." );

		var best = rec.Rounds.SelectMany( r => new[] { (Style: StyleOf( r.LabelA ), Won: r.Winner == 0), (Style: StyleOf( r.LabelB ), Won: r.Winner == 1) } )
			.Where( x => x.Style != "feral" )
			.GroupBy( x => x.Style )
			.Select( g => (g.Key, Share: g.Count( x => x.Won ) / (double)g.Count(), N: g.Count()) )
			.OrderByDescending( x => x.Share ).ToList();
		if ( best.Count > 1 )
			sb.AppendLine( $"- **Best style overall:** {string.Join( ", ", best.Select( b => $"{b.Key} {P( b.Share )} of {b.N}" ) )}." );

		var cannot = kinds.Where( k => k.Verdict is "guess only" or "true combo" ).ToList();
		sb.AppendLine( cannot.Count == 0
			? "- **Cannot be reacted to:** nothing in this run (every kind with enough guard attempts was blocked often enough)."
			: $"- **Cannot be reacted to at human speed:** {string.Join( "; ", cannot.Select( k => $"{k.Kind} vs {k.Human} ({k.Verdict}, blocked {P( k.BlockShare )} of {k.Attempts}, {S( k.MedianAvailable )} to press)" ) )}." );

		var trivial = kinds.Where( k => k.Verdict == "trivial" ).ToList();
		sb.AppendLine( trivial.Count == 0
			? "- **Trivially reactable:** nothing (no kind was blocked 95 % of the time)."
			: $"- **Trivially reactable:** {string.Join( "; ", trivial.Select( k => $"{k.Kind} vs {k.Human} (blocked {P( k.BlockShare )} of {k.Attempts}, {S( k.MedianAvailable )} to press)" ) )}." );

		var all = rec.Swings.Count( s => s.Outcome is "hit" or "blocked" or "chambered" or "whiff" );
		var combos = rec.Swings.Count( s => s.TrueCombo && s.Outcome == "hit" );
		if ( combos > 0 )
			sb.AppendLine( $"- **Guaranteed follow-ups:** {combos} hits landed while the victim's guard could not have stood in time even with an instant reaction (stunned or locked) - out of {all} swings that reached the release." );
		sb.AppendLine();
	}

	static void AppendMatchups( StringBuilder sb, DuelRecorder rec )
	{
		sb.AppendLine( "## Matchups" );
		sb.AppendLine();
		sb.AppendLine( "| Matchup | Rounds | A wins | B wins | Draws | Mean round | A dmg / min | B dmg / min | A swings / min | B swings / min |" );
		sb.AppendLine( "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|" );
		foreach ( var g in rec.Rounds.GroupBy( r => r.Matchup ) )
		{
			var list = g.ToList();
			var minutes = Math.Max( 1e-3, list.Sum( r => r.Seconds ) / 60.0 );
			sb.AppendLine( $"| {g.Key} | {list.Count} | {list.Count( r => r.Winner == 0 )} | {list.Count( r => r.Winner == 1 )} | {list.Count( r => r.Winner < 0 )} | "
			               + $"{list.Average( r => r.Seconds ):0.0} s | {list.Sum( r => r.DealtA ) / minutes:0} | {list.Sum( r => r.DealtB ) / minutes:0} | "
			               + $"{list.Sum( r => r.SwingsA ) / minutes:0} | {list.Sum( r => r.SwingsB ) / minutes:0} |" );
		}

		sb.AppendLine();
	}

	static void AppendStyles( StringBuilder sb, DuelRecorder rec )
	{
		sb.AppendLine( "## Styles" );
		sb.AppendLine();
		sb.AppendLine( "| Style | Swings | Hit | Blocked | Whiff | Cut / feinted | Dmg per swing | Dmg taken per own swing | Longest chain |" );
		sb.AppendLine( "|---|---:|---:|---:|---:|---:|---:|---:|---:|" );
		foreach ( var g in rec.Swings.GroupBy( s => StyleOf( s.AttackerLabel ) ).OrderBy( g => g.Key ) )
		{
			var list = g.ToList();
			var n = Math.Max( 1, list.Count );
			var taken = rec.Swings.Where( s => StyleOf( s.DefenderLabel ) == g.Key ).Sum( s => s.Damage );
			sb.AppendLine( $"| {g.Key} | {list.Count} | {P( list.Count( s => s.Outcome == "hit" ) / (double)n )} | {P( list.Count( Stopped ) / (double)n )} | "
			               + $"{P( list.Count( s => s.Outcome == "whiff" ) / (double)n )} | {P( list.Count( s => s.Outcome is "interrupted" or "feinted" or "cancelled" ) / (double)n )} | "
			               + $"{list.Sum( s => s.Damage ) / n:0.0} | {taken / n:0.0} | {list.Max( s => s.ComboStep )} |" );
		}

		sb.AppendLine();
	}

	static void AppendKinds( StringBuilder sb, List<KindRow> kinds )
	{
		sb.AppendLine( "## Every kind of swing against every kind of person" );
		sb.AppendLine();
		sb.AppendLine( "Guard attempts are reads answered with the guard on what the person saw, plus swings that were over before the person had read them (counted as too late). "
		               + "Time to press = from the red marker (or from the end of the defender's own stun / lockout) to the last press that still stands in time (contact - guard rise)." );
		sb.AppendLine();
		sb.AppendLine( "| Swing | Defender | Swings | Guard attempts | Blocked | Late | Wrong side | Over before read | True combo | Time to press | Reaction | Verdict |" );
		sb.AppendLine( "|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|" );
		foreach ( var k in kinds )
		{
			sb.AppendLine( $"| {k.Kind} | {k.Human} | {k.Swings} | {k.Attempts} | {P( k.BlockShare )} | {k.Late} | {k.WrongSide} | {k.Gone} | {k.TrueCombos} | "
			               + $"{S( k.MedianAvailable )} | {S( k.MedianReaction )} | {k.Verdict} |" );
		}

		sb.AppendLine();
	}

	static void AppendStreaks( StringBuilder sb, DuelRecorder rec )
	{
		sb.AppendLine( "## Chains and stun locks" );
		sb.AppendLine();
		sb.AppendLine( "| Chain step | Swings | Hit | Blocked | Whiff |" );
		sb.AppendLine( "|---:|---:|---:|---:|---:|" );
		foreach ( var g in rec.Swings.Where( s => !s.AttackerIsFeral ).GroupBy( s => Math.Min( s.ComboStep, 5 ) ).OrderBy( g => g.Key ) )
		{
			var list = g.ToList();
			var n = (double)Math.Max( 1, list.Count );
			sb.AppendLine( $"| {(g.Key >= 5 ? "5+" : g.Key.ToString())} | {list.Count} | {P( list.Count( s => s.Outcome == "hit" ) / n )} | {P( list.Count( Stopped ) / n )} | {P( list.Count( s => s.Outcome == "whiff" ) / n )} |" );
		}

		// The longest run of hits by one fighter with nothing landed or stopped by the other in between.
		var longest = 0;
		var who = "";
		foreach ( var round in rec.Swings.GroupBy( s => s.Round ) )
		{
			var streak = 0;
			var last = -1;
			foreach ( var s in round.Where( s => !double.IsNaN( s.ContactAt ) ).OrderBy( s => s.ContactAt ) )
			{
				if ( s.Outcome == "hit" )
				{
					streak = s.Attacker == last ? streak + 1 : 1;
					last = s.Attacker;
					if ( streak > longest )
					{
						longest = streak;
						who = s.AttackerLabel;
					}
				}
				else
				{
					streak = 0;
					last = -1;
				}
			}
		}

		sb.AppendLine();
		sb.AppendLine( longest > 0 ? $"Longest run of hits with no answer: {longest} ({who})." : "No hits landed." );
		sb.AppendLine();
	}

	static void AppendWindows( StringBuilder sb, DuelRecorder rec )
	{
		sb.AppendLine( "## Measured timing windows" );
		sb.AppendLine();
		foreach ( var g in rec.Swings.Where( s => !double.IsNaN( s.ContactAt ) && !double.IsNaN( s.ReleaseAt ) ).GroupBy( s => (s.AttackType, s.Heavy) ) )
		{
			var lead = Median( g.Select( s => s.ContactAt - s.ReleaseAt ) );
			var windup = Median( g.Select( s => s.ReleaseAt - s.StartAt ) );
			sb.AppendLine( $"- {(g.Key.Heavy ? "heavy " : "")}{MeleeAttackTypes.Label( g.Key.AttackType )}: windup {S( windup )}, release start to contact {S( lead )} ({g.Count()} contacts)." );
		}

		var rises = rec.Reads.Where( r => !double.IsNaN( r.PressAt ) && !double.IsNaN( r.GuardUpAt ) && !r.PressedWhileLocked )
			.Select( r => r.GuardUpAt - r.PressAt ).ToList();
		if ( rises.Count > 0 )
			sb.AppendLine( $"- Guard press to guard standing on the host: median {S( Median( rises ) )} ({rises.Count} presses; the 0.15 s rise is on top of this)." );
		var refused = rec.Reads.Count( r => r.PressedWhileLocked );
		if ( refused > 0 )
			sb.AppendLine( $"- {refused} guard presses were made while stunned or locked out (held, and raised when the lock ended)." );
		sb.AppendLine();
	}

	static void AppendMisses( StringBuilder sb, DuelRecorder rec )
	{
		var misses = rec.Swings.Where( s => s.GuardMissReason is not null ).GroupBy( s => s.GuardMissReason ).OrderByDescending( g => g.Count() ).ToList();
		var decisions = rec.Reads.GroupBy( r => r.Decision ).OrderByDescending( g => g.Count() ).ToList();
		sb.AppendLine( "## Guard misses, decisions, refused presses" );
		sb.AppendLine();
		if ( misses.Count > 0 )
			sb.AppendLine( $"- Blows past a working guard: {string.Join( ", ", misses.Select( g => $"{g.Key} {g.Count()}" ) )}." );
		if ( decisions.Count > 0 )
			sb.AppendLine( $"- What people did with what they saw: {string.Join( ", ", decisions.Select( g => $"{g.Key} {g.Count()}" ) )}." );
		if ( rec.PressRejects.Count > 0 )
			sb.AppendLine( $"- Clicks the host refused: {string.Join( "; ", rec.PressRejects.OrderByDescending( p => p.Value ).Take( 8 ).Select( p => $"{p.Key} x{p.Value}" ) )}." );
		sb.AppendLine();
	}
}
