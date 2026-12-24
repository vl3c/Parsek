using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A rule of <c>docs/dev/route-and-loop-rules.md</c> that a launch can be held to.</summary>
    internal enum LoopRule
    {
        /// <summary>Launches and landings are exactly on their recorded ground.</summary>
        Ground,
        /// <summary>The ship leaves the real station and docks at the real one.</summary>
        Dock,
        /// <summary>No jump at the edge of a sphere, but on arrival above a corner of 90 degrees.</summary>
        EdgeJump,
        /// <summary>At most 6 hours at the edge of the body it leaves, none at the edge of its target.</summary>
        EdgeWait,
        /// <summary>One lap in an orbit; 10 seconds for a stop, a stop in orbit of a loop one lap.</summary>
        Wait,
        /// <summary>No launch more than 20 years after the one before it, 30 to Eeloo.</summary>
        Rare,
        /// <summary>Every recorded part is played, in its order.</summary>
        Parts,
        /// <summary>What is played has a place: neither a recorded part nor an event the ship is not seen at.</summary>
        Seen,
        /// <summary>No jump anywhere else.</summary>
        Jump,
    }

    internal struct RuleBreak
    {
        internal LoopRule Rule;
        internal string What;
        public override string ToString() => Rule + ": " + What;
    }

    /// <summary>The situations of the rules file, by the ids its sections carry, and what holds a replay to them.</summary>
    internal static class Situations
    {
        internal const string GroundToOrbit = "ground-to-orbit", GroundToStation = "ground-to-station",
            StationToStation = "station-to-station", NextStation = "next-station", OrbitToLanding = "orbit-to-landing",
            PlanetToOwnMoon = "planet-to-own-moon", MoonToMoon = "moon-to-moon", PlanetToPlanet = "planet-to-planet",
            StationToPlanet = "station-to-planet", MoonToPlanet = "moon-to-planet", PlanetToFarMoon = "planet-to-far-moon",
            PastAMoon = "past-a-moon", BurnRoundTheSun = "burn-round-the-sun", FitsNoRule = "fits-no-rule", LongWait = "long-wait",
            PlanetToTiltedMoon = "planet-to-tilted-moon";

        internal static readonly string[] All =
        {
            GroundToOrbit, GroundToStation, StationToStation, NextStation, OrbitToLanding, PlanetToOwnMoon, MoonToMoon, PlanetToPlanet,
            StationToPlanet, MoonToPlanet, PlanetToFarMoon, PastAMoon, BurnRoundTheSun, FitsNoRule, LongWait, PlanetToTiltedMoon,
        };

        // What the rules call exact, as a player can see it: the replay's own rounding is far below, and a kilometre is what
        // the breaks measured so far are at least.
        internal const double ExactMeters = 5.0;
        // What the ruled turn of a launch from Minmus's ground leaves at its edge, up to 0.0091 of the sphere (20 km,
        // plan-reaim-moon-launch.md): a step of that size is no jump.
        internal const double EdgeStepSpheres = 0.01;
        internal const double ArrivalCornerDeg = 90.0;
        internal const double LeavingEdgeWaitSeconds = 6 * 3600.0;
        internal const double StopSeconds = 10.0;
        // Beside a station the side of it is a guess (ReplayProbe.StationAttitude), so a step can be up to twice that distance.
        internal const double JumpMeters = 100.0;
        /// <summary>426 days of 6 hours, KSP's calendar year.</summary>
        internal const double YearSeconds = 426 * 21600.0;
        // A part with no sample of its own to see: the recorder's sample gaps are up to a few seconds.
        internal const double PartSeconds = 2.0;

        /// <summary>The situation a flight is in, from the places it touches: the widest one, when it has several.</summary>
        internal static string Of(LoopFlight f, AuditResult audit)
        {
            LoopWorld w = f.World;
            List<LoopEvent> edges = audit.Events.Where(e => e.Kind == LoopEventKind.Edge).ToList();
            bool IsPlanet(string b) => w.ParentOf(b) == "Sun";
            int leaves = edges.FindIndex(e => !e.Entering && IsPlanet(e.Body));
            MissionTrip trip = f.Trip();
            bool fromStation = trip?.StartStation != null;
            if (leaves >= 0)
            {
                List<LoopEvent> before = edges.Take(leaves).ToList(), after = edges.Skip(leaves + 1).ToList();
                if (before.Any(e => e.Entering))
                    return PastAMoon;
                if (before.Any())
                    return MoonToPlanet;
                // A moon it only passes on the way is no destination.
                if (after.Count > 0 && after[after.Count - 1].Entering && !IsPlanet(after[after.Count - 1].Body))
                    return PlanetToFarMoon;
                return fromStation ? StationToPlanet : PlanetToPlanet;
            }
            if (edges.Count(e => e.Entering) > 0 && edges.Any(e => !e.Entering))
                return MoonToMoon;
            if (edges.Count > 0)
                return Math.Abs(w.Row(edges[0].Body).IncDeg) > 1.0 ? PlanetToTiltedMoon : PlanetToOwnMoon;
            int stops = trip?.Stops.Count ?? 0;
            if (stops > 1 && fromStation)
                return NextStation;
            if (stops > 0)
                return fromStation ? StationToStation : GroundToStation;
            return audit.Events.Any(e => e.Kind == LoopEventKind.Landing) ? OrbitToLanding : GroundToOrbit;
        }

        /// <summary>Every rule the launches break, one line each with the worst launch.</summary>
        internal static List<RuleBreak> Judge(LoopFlight f, AuditResult audit)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var breaks = new List<RuleBreak>();
            bool past = Of(f, audit) == PastAMoon;
            void Break(LoopRule rule, string what)
            {
                if (!breaks.Any(b => b.Rule == rule))
                    breaks.Add(new RuleBreak { Rule = rule, What = what });
            }
            foreach (AuditRow r in audit.Rows.OrderByDescending(r => double.IsNaN(r.MissMeters) ? double.MaxValue : r.MissMeters))
            {
                string at = string.Format(ic, "{0} of launch {1}", r.Event.Name, r.Launch);
                LoopRule rule = r.Event.Kind == LoopEventKind.Edge ? LoopRule.EdgeJump
                    : r.Event.Kind == LoopEventKind.End ? LoopRule.Parts
                    : r.Event.Kind == LoopEventKind.Liftoff || r.Event.Kind == LoopEventKind.Landing ? LoopRule.Ground : LoopRule.Dock;
                if (double.IsNaN(r.MissMeters))
                    Break(LoopRule.Seen, at + " " + r.Reason);
                else if (rule == LoopRule.EdgeJump)
                {
                    // "Waits beside Kerbin and jumps once": the one step a flight past a moon is allowed.
                    if (r.SphereFraction > EdgeStepSpheres && !(past && !r.Event.Entering && f.World.ParentOf(r.Event.Body) == "Sun") && !(r.Event.Entering && r.CornerDeg > ArrivalCornerDeg))
                        Break(rule, string.Format(ic, "{0} steps {1:F0} km, {2:F4} spheres, corner {3:F1} deg", at, r.MissMeters / 1000.0, r.SphereFraction, r.CornerDeg));
                }
                else if (r.MissMeters > ExactMeters || rule == LoopRule.Dock && r.ShortSeconds > 0.0)
                    Break(rule, string.Format(ic, "{0} misses by {1:F1} m{2}", at, r.MissMeters,
                        r.ShortSeconds > 0.0 ? string.Format(ic, ", {0:F1} s before it", r.ShortSeconds) : ""));
            }
            foreach (AuditLaunch l in audit.Launches)
            {
                if (l.Reason != null)
                    Break(LoopRule.Seen, string.Format(ic, "launch {0}: {1}", l.Cycle, l.Reason));
                if (l.OutOfOrder)
                    Break(LoopRule.Parts, string.Format(ic, "launch {0} goes back in the recording", l.Cycle));
                foreach (var m in l.Missing.Where(m => m.To - m.From > PartSeconds))
                    Break(LoopRule.Parts, string.Format(ic, "launch {0} leaves out {1:F1} s from {2:F1}", l.Cycle, m.To - m.From, m.From));
                foreach (var m in l.Unplaced.Where(m => m.To - m.From > PartSeconds))
                    Break(LoopRule.Seen, string.Format(ic, "launch {0} has no place for {1:F1} s from {2:F1}: {3}", l.Cycle, m.To - m.From, m.From, m.Why));
                if (l.WorstJumpMeters > JumpMeters)
                    Break(LoopRule.Jump, string.Format(ic, "launch {0} jumps {1:F0} m at {2:F1} (recorded {3:F1})", l.Cycle, l.WorstJumpMeters, l.WorstJumpUT, l.WorstJumpReplayUT));
            }
            foreach (AuditWait w in audit.Launches.SelectMany(l => l.Waits).OrderByDescending(w => w.Seconds))
            {
                string wait = string.Format(ic, "{0:F0} s {1} at {2} in launch {3}", w.Seconds, w.Where, w.Body, w.Launch);
                switch (w.Where)
                {
                    case WaitWhere.Edge:
                        if (w.Leaving ? w.Seconds > LeavingEdgeWaitSeconds : w.Seconds > StopSeconds)
                            Break(LoopRule.EdgeWait, wait);
                        break;
                    case WaitWhere.Ground:
                    case WaitWhere.Docked:
                        double most = f.Route == null && w.Where == WaitWhere.Docked ? Lap(f, w) : StopSeconds;
                        if (w.Seconds > most + 1.0)
                            Break(LoopRule.Wait, wait);
                        break;
                    case WaitWhere.Orbit:
                        if (w.Seconds > Lap(f, w) * 1.01)
                            Break(LoopRule.Wait, wait);
                        break;
                    case WaitWhere.Elsewhere:
                        if (w.Seconds > StopSeconds)
                            Break(LoopRule.Wait, wait);
                        break;
                    // Circling is the route's own wait and goes on until the station is there: its bound is fuel, not time.
                    // Flying on is no wait: the way round the Sun takes that much longer.
                }
            }
            double years = audit.Events.Any(e => e.Body == "Eeloo") ? 30.0 : 20.0;
            if (audit.LongestSpacing > years * YearSeconds)
                Break(LoopRule.Rare, string.Format(ic, "{0:F1} years between two launches", audit.LongestSpacing / YearSeconds));
            return breaks;
        }

        // One lap of the orbit the ship waits in.
        private static double Lap(LoopFlight f, AuditWait w)
        {
            foreach (Recording r in f.Unit.MemberIndices.Select(i => f.Committed[i]))
                foreach (OrbitSegment s in r.OrbitSegments ?? new List<OrbitSegment>())
                    if (s.bodyName == w.Body && w.ReplayUT >= s.startUT - 60.0 && w.ReplayUT <= s.endUT + 60.0 && s.eccentricity < 1.0)
                        return 2.0 * Math.PI * Math.Sqrt(Math.Pow(s.semiMajorAxis, 3) / f.World[s.bodyName].gravParameter);
            return StopSeconds;
        }
    }
}
