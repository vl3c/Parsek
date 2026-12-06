using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The Rendezvous read back from the dock (design section 4.5, second paragraph): rule (i) of
    // 4.8.3 with a ship as the target. From the dock the walk goes back over the maneuvers of
    // the orbit the dock ends while the coast before each one already reaches the partner's
    // orbit (the band test widened by RendezvousReachFraction of the partner's semi-major
    // axis), never before the partner exists in the SOI. The maneuvers it does not reach keep
    // their table name with no dock ahead (an Orbit change). An unknown coast in the walk, or
    // no orbit for the partner, keeps the first rule: the first maneuver after the partner
    // exists in the SOI opens the Rendezvous. Runs after the descents, before the naming.
    internal static partial class MissionPhaseAnalyzer
    {
        /// <summary>The band test of the rendezvous walk widens the partner's periapsis and
        /// apoapsis radii by this fraction of its semi-major axis (4.5).</summary>
        internal const double RendezvousReachFraction = 0.05;

        private static void ReadRendezvous(Ctx ctx)
        {
            var docks = new List<ProfileAnchorInput>();
            foreach (ProfileAnchorInput a in ctx.Line.Anchors)
                if (a.Kind == ProfileEventKind.Docking) docks.Add(a);
            docks.Sort((a, b) => a.UT.CompareTo(b.UT));
            foreach (ProfileAnchorInput dock in docks)
                ReadRendezvousOf(ctx, dock);
        }

        private static void ReadRendezvousOf(Ctx ctx, ProfileAnchorInput dock)
        {
            // The maneuvers of the orbit the dock ends: the dock is the next one after each, in
            // the same orbit (no floor, no SOI change, no maneuver that leaves or drops it).
            // Read back from the dock, the run stops at the first maneuver that is not an
            // orbit-to-orbit one (the circularization or capture that opened the orbit).
            var run = new List<Maneuver>();
            for (int i = ctx.Maneuvers.Count - 1; i >= 0; i--)
            {
                Maneuver m = ctx.Maneuvers[i];
                double next = NextDockUT(ctx, m.Last);
                if (double.IsNaN(next) || Math.Abs(next - dock.UT) >= 1e-6)
                {
                    if (run.Count > 0) break;
                    continue;
                }
                if (m.ForcedKind.HasValue || !OrbitLike(m.Before.Kind) || !OrbitLike(m.After.Kind)) break;
                run.Insert(0, m);
            }
            if (run.Count == 0) return;
            string body = ctx.Items[run[run.Count - 1].First].Body;
            double since = PartnerSinceUT(dock, body);
            int first = 0;
            while (first < run.Count && !double.IsNaN(since) && ctx.Items[run[first].First].BurnStart < since - 1e-6)
                first++;
            if (first >= run.Count)
            {
                MarkOutsideRendezvous(run, run.Count);
                ctx.Plan.RendezvousReads.Add(RendezvousTrace(dock, double.NaN, 0, "partner-arrives-after-last-maneuver", null));
                return;
            }
            int opener = run.Count - 1;
            string outcome = "walk";
            var margins = new List<double>();
            while (opener > first)
            {
                Maneuver m = run[opener];
                double ut = ctx.Items[m.First].BurnStart;
                ProfileOrbit coast = m.Before;
                if (coast.Kind != ProfileOrbitKind.InOrbit || (!coast.HasShape && double.IsNaN(coast.HeldAltitude)))
                {
                    outcome = "fallback-unknown-coast";
                    break;
                }
                if (!TryPartnerOrbitAt(ctx, dock, body, ut, out OrbitSegment partner))
                {
                    outcome = "fallback-no-partner-orbit";
                    break;
                }
                double margin = ReachMargin(ctx, coast, partner);
                margins.Add(margin);
                if (coast.IsMeasuredOnly)
                {
                    MeasuredOrbit.MarginReading reach = MeasuredReach(coast.Measured, partner, ctx.Facts(partner.bodyName));
                    if (reach == MeasuredOrbit.MarginReading.Unknown)
                    {
                        outcome = "fallback-unknown-coast";
                        break;
                    }
                    if (reach == MeasuredOrbit.MarginReading.Below) break;
                    opener--;
                    continue;
                }
                if (margin < 0) break;
                opener--;
            }
            if (outcome != "walk") opener = first;
            MarkOutsideRendezvous(run, opener);
            ctx.Plan.RendezvousReads.Add(RendezvousTrace(dock, ctx.Items[run[opener].First].BurnStart,
                run.Count - opener, outcome, margins));
        }

        private static void MarkOutsideRendezvous(List<Maneuver> run, int opener)
        {
            for (int i = 0; i < opener; i++) run[i].OutsideRendezvous = true;
        }

        /// <summary>The reach test on a measured coast with the radius margin
        /// (<paramref name="pf"/> the partner's body facts): Above when it reaches the partner's
        /// widened band (Ap above its widened Pe and Pe below its widened Ap), Below when either
        /// test fails outright, Unknown when either is inside the margin.</summary>
        internal static MeasuredOrbit.MarginReading MeasuredReach(MeasuredOrbit.Elements coast, OrbitSegment partner,
            RecordingOptimizer.BodyFacts pf)
        {
            ProfileOrbit p = FromSegment(partner, pf, ProfileEvidenceTier.Stored);
            double radius = pf.Known ? pf.Radius : 0;
            double widen = RendezvousReachFraction * Math.Abs(partner.semiMajorAxis);
            MeasuredOrbit.MarginReading ap = MeasuredOrbit.CompareRadius(
                coast.ApoapsisRadius, p.PeriapsisAltitude - widen + radius);
            MeasuredOrbit.MarginReading pe = MeasuredOrbit.CompareRadius(
                coast.PeriapsisRadius, p.ApoapsisAltitude + widen + radius);
            if (ap == MeasuredOrbit.MarginReading.Below || pe == MeasuredOrbit.MarginReading.Above)
                return MeasuredOrbit.MarginReading.Below;
            if (ap == MeasuredOrbit.MarginReading.Above && pe == MeasuredOrbit.MarginReading.Below)
                return MeasuredOrbit.MarginReading.Above;
            return MeasuredOrbit.MarginReading.Unknown;
        }

        // How far the coast's orbit reaches into the partner's widened band, in metres: the
        // smaller of (our Ap radius - the partner's widened Pe radius) and (the partner's
        // widened Ap radius - our Pe radius). Negative: the coast does not reach the partner.
        private static double ReachMargin(Ctx ctx, ProfileOrbit coast, OrbitSegment partner)
        {
            ProfileOrbit p = FromSegment(partner, ctx.Facts(partner.bodyName), ProfileEvidenceTier.Stored);
            double widen = RendezvousReachFraction * Math.Abs(partner.semiMajorAxis);
            double ourAp = coast.HasShape ? coast.ApoapsisAltitude : coast.HeldAltitude;
            double ourPe = coast.HasShape ? coast.PeriapsisAltitude : coast.HeldAltitude;
            return Math.Min(ourAp - (p.PeriapsisAltitude - widen), (p.ApoapsisAltitude + widen) - ourPe);
        }

        // The first UT the partner's own line is around `body`: the start of its first section
        // or stored orbit there. NaN when the dock carries no partner line.
        private static double PartnerSinceUT(ProfileAnchorInput dock, string body)
        {
            if (dock.PartnerPieces == null || dock.PartnerPieces.Count == 0) return double.NaN;
            double since = double.NaN;
            foreach (Recording r in dock.PartnerPieces)
            {
                if (r == null) continue;
                if (r.TrackSections != null)
                    foreach (TrackSection s in r.TrackSections)
                        if (string.Equals(SectionBody(s), body, StringComparison.Ordinal))
                            since = MinUT(since, s.startUT);
                if (r.OrbitSegments != null)
                    foreach (OrbitSegment seg in r.OrbitSegments)
                        if (!seg.isPredicted && string.Equals(seg.bodyName, body, StringComparison.Ordinal))
                            since = MinUT(since, seg.startUT);
            }
            return since;
        }

        private static double MinUT(double a, double b) => double.IsNaN(a) || b < a ? b : a;

        // The partner's orbit around `body` at `ut`, read from its own line: a stored (never
        // predicted) orbit whose span holds `ut`; else, between its pieces, the terminal orbit
        // of the latest piece that ended before `ut` orbiting there (the partner sits in it
        // until its next piece starts). A hyperbolic terminal orbit stamped Orbiting is the
        // stale stamp of TERMINAL-ORBIT-OLDER-THAN-LAST-BURN and reads as no orbit.
        private static bool TryPartnerOrbitAt(Ctx ctx, ProfileAnchorInput dock, string body, double ut, out OrbitSegment orbit)
        {
            orbit = default(OrbitSegment);
            if (dock.PartnerPieces == null) return false;
            Recording ended = null;
            foreach (Recording r in dock.PartnerPieces)
            {
                if (r == null) continue;
                if (r.EndUT <= ut && (ended == null || r.EndUT > ended.EndUT)) ended = r;
                if (r.TrackSections != null)
                    foreach (TrackSection s in r.TrackSections)
                    {
                        if (s.checkpoints == null) continue;
                        foreach (OrbitSegment seg in s.checkpoints)
                            if (HoldsPartnerOrbit(seg, body, ut)) { orbit = seg; return true; }
                    }
                if (r.OrbitSegments != null)
                    foreach (OrbitSegment seg in r.OrbitSegments)
                        if (HoldsPartnerOrbit(seg, body, ut)) { orbit = seg; return true; }
            }
            foreach (Recording r in dock.PartnerPieces)
                if (r != null && r.StartUT <= ut && r.EndUT > ut) return false;
            if (ended == null || ended.TerminalStateValue != TerminalState.Orbiting
                || !string.Equals(ended.TerminalOrbitBody, body, StringComparison.Ordinal)
                || !(ended.TerminalOrbitSemiMajorAxis > 0) || !(ended.TerminalOrbitEccentricity < 1))
                return false;
            orbit = ended.TerminalOrbitAsSegment();
            return true;
        }

        private static bool HoldsPartnerOrbit(OrbitSegment seg, string body, double ut)
            => !seg.isPredicted && seg.semiMajorAxis != 0 && !double.IsNaN(seg.semiMajorAxis)
               && string.Equals(seg.bodyName, body, StringComparison.Ordinal)
               && ut >= seg.startUT - 1e-6 && ut <= seg.endUT + 1e-6;

        private static string RendezvousTrace(ProfileAnchorInput dock, double openUT, int maneuvers, string outcome,
            List<double> margins)
        {
            var parts = new List<string>();
            if (margins != null)
                foreach (double m in margins) parts.Add((m / 1000.0).ToString("F1", CultureInfo.InvariantCulture));
            return string.Format(CultureInfo.InvariantCulture, "dock@{0:F1}:open@{1:F1}:maneuvers={2}:{3}:reachKm=[{4}]:partnerPieces={5}",
                dock.UT, openUT, maneuvers, outcome, string.Join("/", parts.ToArray()),
                dock.PartnerPieces == null ? 0 : dock.PartnerPieces.Count);
        }
    }
}
