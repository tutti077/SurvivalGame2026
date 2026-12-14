using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Survival;

/// <summary>
/// <c>swing_path_watch</c> (Mark 2026-11-30: "Can you not visually confirm the issue but do it through math? somehow
/// monitor the path it takes?"): while on, the host records every damaging frame of a swing - the swept blade tip and the
/// visible weapon's tip (<see cref="PlayerAnimation.TryGetHeldBladeWorld"/>) - in the pawn's LEVEL frame (body yaw only:
/// height above the feet against azimuth, + right of straight ahead) and logs one <c>[SwingPath]</c> summary when the
/// release ends: the aim pitch the sweep used, each tip's height over the cut, how far the sweep climbs back up after
/// having been lower (the "bump"), and the gap between the two tips.
/// Reads values combat already holds; adds no trace.
/// </summary>
public partial class PlayerCombat
{
	struct SwingPathSample
	{
		public float Seconds;
		public Vector3 Tip;
		public float Azimuth;
		public bool HasVisible;
		public Vector3 Visible;
		public float VisibleAzimuth;
		/// <summary>World space, for the blade comparison: the swept tip and fist, the drawn tip and fist.</summary>
		public Vector3 TipWorld, FistWorld, HeelWorld, VisibleTipWorld, VisibleFistWorld;
		public float Swept;
		/// <summary>Damage-arc progress of the sample (0..1).</summary>
		public float Progress;
		/// <summary>The drawn weapon's edge (world; zero = none read).</summary>
		public Vector3 VisibleEdgeWorld;
	}

	/// <summary>
	/// How the last recorded release's swept blade sat against the drawn one (<c>blade_test</c>): per damaging frame the
	/// distance between the two tips and the two fists (units) and the angle between the two blades (degrees).
	/// <see cref="TipGapEarly"/> / <see cref="TipGapLate"/> hold the drawn tip against the sweep one frame earlier / later -
	/// when one of them is far smaller than <see cref="TipGapMean"/> the two are the same path, a frame apart.
	/// </summary>
	public struct SwingPathReport
	{
		public byte AttackType;
		public int Frames, VisibleFrames;
		public float TipGapMean, TipGapMax, FistGapMean, FistGapMax, AngleMean, AngleMax, TipGapEarly, TipGapLate;
		/// <summary>Length of the damaging part the host swept (heel to tip), units: shortest and longest over the release.</summary>
		public float SweptMin, SweptMax;
		/// <summary>
		/// The drawn weapon's edge against the way its tip travels across the blade, as a cosine (1 = the edge leads the
		/// cut, 0 = the flat leads, -1 = the back of the head leads): the mean and the lowest over the <see cref="EdgeFrames"/>
		/// frames the tip moved sideways at all (a thrust has none). <see cref="EdgeSidedness"/> / <see cref="EdgeThickness"/>
		/// describe the head (HeldModelFit).
		/// </summary>
		public float EdgeLeadMean, EdgeLeadMin, EdgeSidedness, EdgeThickness;
		public int EdgeFrames;
		public string Detail;
	}

	internal SwingPathReport LastSwingPathReport;
	internal int SwingPathReportCount;

	readonly List<SwingPathSample> _swingPathSamples = new();
	float _swingPathPitch;
	float _swingPathEdgeSidedness, _swingPathEdgeThickness = 1f;

	float SwingPathBodyYaw() =>
		Components.Get<PlayerMovement>( FindMode.EverythingInSelf ) is { } movement ? movement.BodyYawDegrees : WorldRotation.Angles().yaw;

	/// <summary>Pawn level frame: x forward along the body yaw, y right, z up from the feet.</summary>
	Vector3 SwingPathLocal( Vector3 world )
	{
		var rel = Rotation.FromYaw( SwingPathBodyYaw() ).Inverse * (world - WorldPosition);
		return new Vector3( rel.x, -rel.y, rel.z );
	}

	static float SwingPathAzimuth( Vector3 local ) => MathF.Atan2( local.y, local.x ) * 180f / MathF.PI;

	/// <summary>
	/// The weapon is placed after the swing ticks (PlayerAnimation, pre-render), so what is readable now is the frame the
	/// LAST sample's sweep was drawn with: it goes on that sample.
	/// </summary>
	void AttachVisibleToLastSwingPathSample()
	{
		if ( _swingPathSamples.Count == 0 )
			return;

		var visibleWorld = Vector3.Zero;
		var visibleFist = Vector3.Zero;
		if ( Components.Get<PlayerAnimation>( FindMode.EverythingInSelf ) is not { } anim
		     || !anim.TryGetHeldBladeWorld( out visibleFist, out visibleWorld ) )
			return;

		var last = _swingPathSamples[^1];
		last.HasVisible = true;
		last.VisibleTipWorld = visibleWorld;
		last.VisibleFistWorld = visibleFist;
		if ( anim.TryGetOwnEdgeWorld( out var edge, out _swingPathEdgeSidedness, out _swingPathEdgeThickness ) )
			last.VisibleEdgeWorld = edge;
		last.Visible = SwingPathLocal( visibleWorld );
		last.VisibleAzimuth = SwingPathAzimuth( last.Visible );
		_swingPathSamples[^1] = last;
	}

	/// <summary>One damaging frame of a release (host).</summary>
	internal void RecordSwingPathSample( byte attackType, float seconds, float progress01, Vector3 tipWorld, Vector3 heelWorld )
	{
		// A swing that ended early (blocked, deflected) never reached its flush: log it when the next one starts.
		if ( _swingPathSamples.Count > 0 && seconds < _swingPathSamples[^1].Seconds )
			FlushSwingPathWatch( attackType );

		if ( _swingPathSamples.Count == 0 )
			_swingPathPitch = GetMeleeCombatBasisRotation( attackType ).Angles().pitch;
		else
			AttachVisibleToLastSwingPathSample();

		var tip = SwingPathLocal( tipWorld );
		var along = tipWorld - heelWorld;
		var fistWorld = along.LengthSquared > 1e-6f ? tipWorld - along.Normal * GetMeleeBladeUnits() : heelWorld;
		_swingPathSamples.Add( new SwingPathSample { Seconds = seconds, Tip = tip, Azimuth = SwingPathAzimuth( tip ), TipWorld = tipWorld, FistWorld = fistWorld, HeelWorld = heelWorld, Swept = along.Length, Progress = progress01 } );
	}

	/// <summary>The release ended: log the recorded path and forget it.</summary>
	internal void FlushSwingPathWatch( byte attackType )
	{
		if ( _swingPathSamples.Count == 0 )
			return;

		AttachVisibleToLastSwingPathSample();
		var s = _swingPathSamples;

		// "Bump": the most the sweep's tip climbs back up after having been lower (0 = it only ever sinks or holds).
		var rise = 0f;
		var low = s[0].Tip.z;
		foreach ( var x in s )
		{
			low = Math.Min( low, x.Tip.z );
			rise = Math.Max( rise, x.Tip.z - low );
		}

		var vis = s.Where( x => x.HasVisible ).ToList();
		var visText = vis.Count > 0
			? $"visible tip height {vis[0].Visible.z:0} -> {vis[^1].Visible.z:0} (max {vis.Max( x => x.Visible.z ):0}), " +
			  $"sweep-to-visible gap mean {vis.Average( x => (x.Visible - x.Tip).Length ):0} max {vis.Max( x => (x.Visible - x.Tip).Length ):0} u"
			: "no visible weapon";
		Log.Info( $"[SwingPath] {MeleeAttackTypes.Label( attackType )} pitch {_swingPathPitch:0.0}: {s.Count} frames, " +
		          $"sweep tip height {s[0].Tip.z:0} -> {s[^1].Tip.z:0} (max {s.Max( x => x.Tip.z ):0}, climbs back {rise:0.0}), {visText}" );
		Log.Info( "[SwingPath] t/az/h sweep | az/h visible: " + string.Join( "  ", s.Select( x =>
			$"{x.Seconds:0.000}/{x.Azimuth:0}/{x.Tip.z:0}" + (x.HasVisible ? $"|{x.VisibleAzimuth:0}/{x.Visible.z:0}" : "") ) ) );

		var report = new SwingPathReport { AttackType = attackType, Frames = s.Count, VisibleFrames = vis.Count,
			SweptMin = s.Min( x => x.Swept ), SweptMax = s.Max( x => x.Swept ) };
		if ( vis.Count > 0 )
		{
			float tipSum = 0f, fistSum = 0f, angleSum = 0f, earlySum = 0f, lateSum = 0f;
			int early = 0, late = 0;
			var detail = new System.Text.StringBuilder();
			for ( var i = 0; i < s.Count; i++ )
			{
				var x = s[i];
				if ( !x.HasVisible )
					continue;
				var tipGap = (x.VisibleTipWorld - x.TipWorld).Length;
				var fistGap = (x.VisibleFistWorld - x.FistWorld).Length;
				var angle = Vector3.GetAngle( x.VisibleTipWorld - x.VisibleFistWorld, x.TipWorld - x.FistWorld );
				tipSum += tipGap;
				fistSum += fistGap;
				angleSum += angle;
				report.TipGapMax = Math.Max( report.TipGapMax, tipGap );
				report.FistGapMax = Math.Max( report.FistGapMax, fistGap );
				report.AngleMax = Math.Max( report.AngleMax, angle );
				if ( i > 0 )
				{
					earlySum += (x.VisibleTipWorld - s[i - 1].TipWorld).Length;
					early++;
				}

				if ( i < s.Count - 1 )
				{
					lateSum += (x.VisibleTipWorld - s[i + 1].TipWorld).Length;
					late++;
				}

				var sweep = SwingPathLocal( x.TipWorld );
				var sweepFist = SwingPathLocal( x.FistWorld );
				var seenFist = SwingPathLocal( x.VisibleFistWorld );
				detail.Append( $"{x.Seconds:0.000} tip {tipGap:0.0} fist {fistGap:0.0} ang {angle:0} | sweep fist ({sweepFist.x:0},{sweepFist.y:0},{sweepFist.z:0}) tip ({sweep.x:0},{sweep.y:0},{sweep.z:0}) | drawn fist ({seenFist.x:0},{seenFist.y:0},{seenFist.z:0}) tip ({x.Visible.x:0},{x.Visible.y:0},{x.Visible.z:0})\n" );
			}

			// the edge against the tip's travel across the blade, frame to frame
			var edgeSum = 0f;
			report.EdgeLeadMin = 1f;
			report.EdgeSidedness = _swingPathEdgeSidedness;
			report.EdgeThickness = _swingPathEdgeThickness;
			for ( var i = 1; i < s.Count; i++ )
			{
				if ( !s[i].HasVisible || !s[i - 1].HasVisible || s[i].VisibleEdgeWorld.LengthSquared < 0.5f )
					continue;
				var blade = (s[i].VisibleTipWorld - s[i].VisibleFistWorld).Normal;
				var travel = s[i].VisibleTipWorld - s[i - 1].VisibleTipWorld;
				travel -= blade * Vector3.Dot( travel, blade );
				if ( travel.Length < 1.5f )
					continue;
				var lead = Vector3.Dot( s[i].VisibleEdgeWorld.Normal, travel.Normal );
				edgeSum += lead;
				report.EdgeLeadMin = Math.Min( report.EdgeLeadMin, lead );
				report.EdgeFrames++;
			}

			report.EdgeLeadMean = report.EdgeFrames > 0 ? edgeSum / report.EdgeFrames : 0f;
			report.TipGapMean = tipSum / vis.Count;
			report.FistGapMean = fistSum / vis.Count;
			report.AngleMean = angleSum / vis.Count;
			report.TipGapEarly = early > 0 ? earlySum / early : report.TipGapMean;
			report.TipGapLate = late > 0 ? lateSum / late : report.TipGapMean;
			report.Detail = detail.ToString();
		}

		LastSwingPathReport = report;
		SwingPathReportCount++;
		s.Clear();
	}
}
