using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;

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
        /// <summary>No launch more than 20 years after the one before it, 30 to Eeloo as a planet.</summary>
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
        /// <summary>How far off the worst launch is: metres, at an edge radii of the sphere, seconds for a wait and a part left out,
        /// years for <see cref="LoopRule.Rare"/>, and how often for <see cref="LoopRule.Seen"/>.</summary>
        internal double Size;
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
        // "May add up to 10 laps in the parking orbit" to meet a station.
        internal const double DockLaps = 10.0;
        // What a flight burns round the Sun in all: the corrections of the recorded ones go up to 484 m/s (dres-orbit), their big
        // burns begin at 953 (duna3-landing-stock). Round a bigger home planet it is more by as much as a low orbit there is
        // faster (G9).
        internal static double BigBurnSpeed(LoopWorld world)
        {
            const double kerbinLowOrbit = 2426.1;
            double low = Math.Sqrt(world.Bodies.GravParameter("Kerbin") / world.Bodies.Radius("Kerbin"));
            return 700.0 * Math.Max(1.0, low / kerbinLowOrbit);
        }
        // "A pass that hardly bent the path (less than about 5 degrees)" is no gravity assist.
        internal const double PassTurnDeg = 5.0;
        /// <summary>426 days of 6 hours, KSP's calendar year.</summary>
        internal const double YearSeconds = 426 * 21600.0;
        // A part with no sample of its own to see: the recorder's sample gaps are up to a few seconds.
        internal const double PartSeconds = 2.0;
        internal const double SameMomentSeconds = 1.0;

        /// <summary>The situation a flight is in, from its own shape: the widest section of the rules file that speaks of it.
        /// Its waits and its trips have sections of their own, so a flight can be an example of others too.</summary>
        internal static string Of(LoopFlight f, AuditResult audit)
        {
            LoopWorld w = f.World;
            List<(int Member, double From, double To)> line = RuleAudit.ShipLine(f);
            if (line.Count == 0 || audit.Events.Count == 0)
                return FitsNoRule;
            List<LoopEvent> edges = audit.Events.Where(e => e.Kind == LoopEventKind.Edge).ToList();
            bool IsPlanet(string b) => w.ParentOf(b) == w.Root;
            string PlanetOf(string b) => IsPlanet(b) || b == w.Root ? b : PlanetOf(w.ParentOf(b));
            string start = edges.Count == 0 ? audit.Events[0].Body : edges[0].Entering ? w.ParentOf(edges[0].Body) : edges[0].Body;
            string end = edges.Count == 0 ? start : edges[edges.Count - 1].Entering ? edges[edges.Count - 1].Body : w.ParentOf(edges[edges.Count - 1].Body);
            List<string> passed = Passed(f, audit, line, 0.0), bent = Passed(f, audit, line, PassTurnDeg);
            int leaves = edges.FindIndex(e => !e.Entering && IsPlanet(e.Body));

            // "Gravity assists, or the way back in the same recording"; an end round the Sun is in no section either.
            if (start == w.Root || end == w.Root)
                return FitsNoRule;
            if (leaves >= 0 && (PlanetOf(start) == PlanetOf(end) || edges.Skip(leaves + 1).Any(e => e.Entering && bent.Contains(e.Body))))
                return FitsNoRule;
            if (leaves >= 0)
            {
                List<LoopEvent> before = edges.Take(leaves).ToList();
                if (before.Any(e => e.Entering && passed.Contains(e.Body)))
                    return PastAMoon;
                if (BurnsRoundTheSun(f, line))
                    return BurnRoundTheSun;
                if (LongWaits(f, audit, line))
                    return LongWait;
                if (!IsPlanet(start))
                    return MoonToPlanet;
                if (!IsPlanet(end))
                    return PlanetToFarMoon;
                // The station it leaves for the other planet, also when it came up to it from the ground.
                return audit.Events.Any(e => (e.Kind == LoopEventKind.Dock || e.Kind == LoopEventKind.Undock) && !e.OnGround && e.UT < edges[leaves].UT)
                    ? StationToPlanet : PlanetToPlanet;
            }
            if (LongWaits(f, audit, line))
                return LongWait;
            List<string> moons = edges.Select(e => e.Body).Where(b => !IsPlanet(b)).Distinct().ToList();
            if (moons.Count > 1)
                return MoonToMoon;
            if (moons.Count == 1)
                return Math.Abs(w.Row(moons[0]).IncDeg) > 1.0 ? PlanetToTiltedMoon : PlanetToOwnMoon;
            MissionTrip trip = f.Trip();
            bool fromStation = trip?.StartStation != null;
            int stops = trip?.Stops.Count ?? 0;
            if (stops > 1 && fromStation)
                return NextStation;
            if (stops > 0)
                return fromStation ? StationToStation : GroundToStation;
            return audit.Events.Any(e => e.Kind == LoopEventKind.Landing) ? OrbitToLanding : GroundToOrbit;
        }

        // The bodies whose space it only flies through, without an orbit, a landing or a dock, and which bend its way by more than this.
        private static List<string> Passed(LoopFlight f, AuditResult audit, List<(int Member, double From, double To)> line, double turnDeg)
        {
            var passed = new List<string>();
            foreach (LoopEvent into in audit.Events.Where(e => e.Kind == LoopEventKind.Edge && e.Entering))
            {
                LoopEvent leaving = audit.Events.FirstOrDefault(e => e.Kind == LoopEventKind.Edge && !e.Entering && e.Body == into.Body && e.UT > into.UT);
                if (leaving != null
                    && !audit.Events.Any(e => e.Body == into.Body && e.UT > into.UT && e.UT < leaving.UT && e.Kind != LoopEventKind.Edge)
                    && Orbits(f, line).Where(o => o.bodyName == into.Body && o.startUT >= into.UT - 1.0 && o.endUT <= leaving.UT + 1.0)
                        .All(o => o.eccentricity > 1.0 && 2.0 * Math.Asin(1.0 / o.eccentricity) * 180.0 / Math.PI > turnDeg))
                    passed.Add(into.Body);
            }
            return passed;
        }

        private static IEnumerable<OrbitSegment> Orbits(LoopFlight f, List<(int Member, double From, double To)> line)
            => line.SelectMany(m => (f.Committed[m.Member].OrbitSegments ?? new List<OrbitSegment>()).Where(o => o.endUT > m.From && o.startUT < m.To))
                .OrderBy(o => o.startUT);

        private static bool BurnsRoundTheSun(LoopFlight f, List<(int Member, double From, double To)> line)
        {
            List<OrbitSegment> sun = Orbits(f, line).Where(o => o.bodyName == f.World.Root).ToList();
            double burnt = 0.0;
            for (int n = 1; n < sun.Count; n++)
                if (sun[n].startUT >= sun[n - 1].endUT - 1.0)
                {
                    double ut = 0.5 * (sun[n - 1].endUT + sun[n].startUT);
                    burnt += (f.World.OrbitVel(sun[n], ut) - f.World.OrbitVel(sun[n - 1], ut)).magnitude;
                }
            return burnt > BigBurnSpeed(f.World);
        }

        // One wait that takes more than half of the recorded flight: docked, on the ground, or going round.
        private static bool LongWaits(LoopFlight f, AuditResult audit, List<(int Member, double From, double To)> line)
        {
            double longest = 0.0;
            for (int n = 1; n < audit.Events.Count; n++)
            {
                LoopEvent a = audit.Events[n - 1], b = audit.Events[n];
                int dock = b.Kind == LoopEventKind.Undock ? RuleAudit.DockBefore(audit.Events, n) : -1;
                if (dock >= 0)
                    longest = Math.Max(longest, b.UT - audit.Events[dock].UT);
                if (a.Kind == LoopEventKind.Landing && b.Kind == LoopEventKind.Liftoff)
                    longest = Math.Max(longest, b.UT - a.UT);
                // The orbit the flight ends in is no wait.
                if (b.Kind == LoopEventKind.End)
                    continue;
                OrbitSegment? before = null;
                foreach (OrbitSegment o in Orbits(f, line).Where(o => o.startUT >= a.UT && o.endUT <= b.UT && o.eccentricity < 1.0).OrderBy(o => o.startUT))
                {
                    // Left there and flown on later, the ship went round the same orbit in between.
                    bool wentOn = before?.bodyName == o.bodyName && Math.Abs(before.Value.semiMajorAxis - o.semiMajorAxis) < 1.0;
                    double from = wentOn ? before.Value.endUT : o.startUT;
                    if (o.endUT - from > DockLaps * Period(f.World, o.semiMajorAxis, o.bodyName))
                        longest = Math.Max(longest, o.endUT - from);
                    before = o;
                }
            }
            return longest > 0.5 * (line[line.Count - 1].To - line[0].From);
        }

        // The target's day, or the way round it of the moon the flight goes to, the slowest one of several.
        private static double ComesRoundIn(LoopFlight f, AuditResult audit, string body)
        {
            double day = Math.Abs(f.World[body].rotationPeriod);
            // "When the station and the landing place are both in place": looked for in up to 24 hours.
            if (audit.Events.Any(e => e.Body == body && e.Kind == LoopEventKind.Dock && !e.OnGround)
                && audit.Events.Any(e => e.Body == body && e.Kind == LoopEventKind.Landing))
                return Math.Max(day, Reaim.LandingTurnHold.SlowTargetDaySeconds);
            List<string> moons = audit.Events.Select(e => e.Body).Where(b => b != null && f.World.ParentOf(b) == body).Distinct().ToList();
            if (moons.Count == 0)
                return day;
            double lap = moons.Max(m => f.World.Bodies.OrbitPeriod(m));
            // "Several moons, some with stations: up to twelve laps of the slowest one, or 60 days."
            return moons.Count > 1 && f.Unit.ReaimPlan?.MoonStations != null ? MoonsArrivalAim.LongestWaitSeconds(lap, true) : lap;
        }

        /// <summary>Ends the line of a part left out that is the last of the way to a station.</summary>
        internal const string UpToTheDock = ", up to the dock";

        /// <summary>Every rule the launches break, one line each with the worst launch.</summary>
        internal static List<RuleBreak> Judge(LoopFlight f, AuditResult audit)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var breaks = new List<RuleBreak>();
            bool past = Of(f, audit) == PastAMoon;
            void Break(LoopRule rule, double size, string what)
            {
                int had = breaks.FindIndex(b => b.Rule == rule);
                if (had < 0)
                    breaks.Add(new RuleBreak { Rule = rule, Size = size, What = what });
                else if (rule == LoopRule.Seen)
                    breaks[had] = new RuleBreak { Rule = rule, Size = breaks[had].Size + size, What = breaks[had].What };
                else if (size > breaks[had].Size)
                    breaks[had] = new RuleBreak { Rule = rule, Size = size, What = what };
            }
            foreach (AuditRow r in audit.Rows.OrderByDescending(r => double.IsNaN(r.MissMeters) ? double.MaxValue : r.MissMeters))
            {
                string at = string.Format(ic, "{0} of launch {1}", r.Event.Name, r.Launch);
                LoopRule rule = r.Event.Kind == LoopEventKind.Edge ? LoopRule.EdgeJump
                    : r.Event.Kind == LoopEventKind.End ? LoopRule.Parts
                    : r.Event.Kind == LoopEventKind.Liftoff || r.Event.Kind == LoopEventKind.Landing ? LoopRule.Ground : LoopRule.Dock;
                if (double.IsNaN(r.MissMeters))
                    Break(LoopRule.Seen, 1, at + " " + r.Reason);
                else if (rule == LoopRule.EdgeJump)
                {
                    // "Waits beside Kerbin and jumps once": the one step a flight past a moon is allowed.
                    if (r.SphereFraction > EdgeStepSpheres && !(past && !r.Event.Entering && f.World.ParentOf(r.Event.Body) == f.World.Root) && !(r.Event.Entering && r.CornerDeg > ArrivalCornerDeg))
                        Break(rule, r.SphereFraction, string.Format(ic, "{0} steps {1:F0} km, {2:F4} spheres, corner {3:F1} deg", at, r.MissMeters / 1000.0, r.SphereFraction, r.CornerDeg));
                }
                else if (r.MissMeters > ExactMeters || rule == LoopRule.Dock && r.ShortSeconds > 0.0)
                    Break(rule, r.MissMeters, string.Format(ic, "{0} misses by {1:F1} m{2}", at, r.MissMeters,
                        r.ShortSeconds > 0.0 ? string.Format(ic, ", {0:F1} s before it", r.ShortSeconds) : ""));
            }
            foreach (AuditLaunch l in audit.Launches)
            {
                if (l.Reason != null)
                    Break(LoopRule.Seen, 1, string.Format(ic, "launch {0}: {1}", l.Cycle, l.Reason));
                if (l.OutOfOrder)
                    Break(LoopRule.Parts, PartSeconds, string.Format(ic, "launch {0} goes back in the recording", l.Cycle));
                foreach (var m in l.Missing.Where(m => m.To - m.From > PartSeconds))
                    Break(LoopRule.Parts, m.To - m.From, string.Format(ic, "launch {0} leaves out {1:F1} s from {2:F1}{3}", l.Cycle, m.To - m.From, m.From,
                        audit.Rows.Any(r => r.Event.Kind == LoopEventKind.Dock && Math.Abs(r.Event.UT - m.To) < 1.0) ? UpToTheDock : ""));
                foreach (var m in l.Unplaced.Where(m => m.To - m.From > PartSeconds))
                    Break(LoopRule.Seen, 1, string.Format(ic, "launch {0} has no place for {1:F1} s from {2:F1}: {3}", l.Cycle, m.To - m.From, m.From, m.Why));
                if (l.WorstJumpMeters > JumpMeters)
                    Break(LoopRule.Jump, l.WorstJumpMeters, string.Format(ic, "launch {0} jumps {1:F0} m at {2:F1} (recorded {3:F1})", l.Cycle, l.WorstJumpMeters, l.WorstJumpUT, l.WorstJumpReplayUT));
            }
            foreach (AuditWait w in audit.Launches.SelectMany(l => l.Waits).OrderByDescending(w => w.Seconds))
            {
                string wait = string.Format(ic, "{0:F0} s {1} at {2} in launch {3}", w.Seconds, w.Where, w.Body, w.Launch);
                switch (w.Where)
                {
                    case WaitWhere.Edge:
                        if (w.Leaving ? w.Seconds > LeavingEdgeWaitSeconds : w.Seconds > StopSeconds)
                            Break(LoopRule.EdgeWait, w.Seconds, wait);
                        break;
                    case WaitWhere.Ground:
                    case WaitWhere.Docked:
                        // On its way from one station by the ground to another it stands until that one comes.
                        if (w.Where == WaitWhere.Ground && f.Unit.RelaunchSchedule?.LadderGrid is GroundWaitLaunch)
                            break;
                        double most = Math.Max(f.Route == null && w.Where == WaitWhere.Docked ? Lap(f, w) : StopSeconds, NextPass(f, audit, w));
                        // A ship that came from another planet stands there, or stays docked, until the way on to the next one is open.
                        if (CameFromAPlanet(f, audit, w) && audit.Events.Any(e => e.Kind == LoopEventKind.Edge
                            && !e.Entering && e.UT > w.ReplayUT && f.World.ParentOf(e.Body) == f.World.Root))
                            break;
                        // One round the Sun is timed like a planet: the way on opens with the planet it leads to.
                        if (w.Body == f.World.Root && audit.Events.Any(e => e.Kind == LoopEventKind.Edge && e.Entering && e.UT > w.ReplayUT))
                            break;
                        // "Stays docked there until the moon is in reach, at most one lap of the moon."
                        LoopEvent undock = audit.Events.FirstOrDefault(e => e.Kind == LoopEventKind.Undock && e.UT > w.ReplayUT);
                        if (undock != null && f.Unit.IsReaim && f.Unit.ReaimPlan.Value.MoonAim is OrbitWaitArrivalAim docked && docked.IsDocked
                            && docked.LeaveUT > w.ReplayUT && docked.LeaveUT <= undock.UT + 1.0)
                            most = MostDocked(f, audit, undock, w.Body) + undock.UT - w.ReplayUT;
                        // "About one lap; more stays only where a dock needs it": from then on, until the next station comes by.
                        LoopEvent dock = undock == null ? null : audit.Events.FirstOrDefault(e => e.Kind == LoopEventKind.Dock && e.UT > undock.UT);
                        if (dock != null && w.Where == WaitWhere.Docked && TurnsWithItsStations(f))
                        {
                            double recorded = undock.UT - audit.Events.Last(e => e.Kind == LoopEventKind.Dock && e.UT < undock.UT).UT, by = ComesByIn(f, undock, dock);
                            most = double.IsNaN(by) ? Lap(f, w) + ComesByAgainIn(f, undock, dock) : Math.Min(LapOf(f, undock), recorded) + by;
                        }
                        // "Waits at each stop until the next one is in place and at the last one until the window."
                        most = Math.Max(most, BetweenStopsNearHome(f, audit, w));
                        // "Laps until the landing place has turned under the ship", from a tilted or stretched station.
                        if (undock != null && f.Unit.IsReaim && f.Unit.ReaimPlan.Value.MoonAim is GroundWaitArrivalAim ground
                            && ground.LeaveUT > w.ReplayUT && ground.LeaveUT <= undock.UT + 1.0)
                            most = ground.LongestWaitSeconds + undock.UT - w.ReplayUT;
                        // "A ship from A to B to C waits docked at B until C is in place, without a limit", at every station round the moons.
                        double stays = w.Seconds;
                        if (undock != null && f.Unit.IsReaim && f.Unit.ReaimPlan.Value.MoonAim is MoonsArrivalAim)
                            for (GhostPlaybackLogic.SecondWaitAtTarget at = f.Unit.ArrivalTurnSource?.SecondWait; at != null; at = at.Next)
                                stays -= at.StandUT > w.ReplayUT && at.StandUT <= undock.UT ? at.Seconds(w.Launch) : 0.0;
                        if (stays > most + SameMomentSeconds)
                            Break(LoopRule.Wait, stays, wait);
                        break;
                    case WaitWhere.Orbit:
                        // "Goes on round that orbit until the moon is in reach, at most one lap of the moon": that one orbit only.
                        if (w.Seconds > (WaitsForTheMoon(f, w) ? ComesRoundIn(f, audit, w.Body) : Lap(f, w) * 1.01))
                            Break(LoopRule.Wait, w.Seconds, wait);
                        break;
                    case WaitWhere.FlyingOn:
                        // "An arrival up to one day of the target later, never earlier": the way round the Sun takes that much
                        // longer. For a flight to one of its moons the place that has to come round is the moon. Before that,
                        // the window's own path takes up to a fifth longer than the recorded flight, or what its cost asks for.
                        if (w.Leaving || w.Seconds > LongerWay(f, w) + ComesRoundIn(f, audit, w.EdgeBody) + StopSeconds)
                            Break(LoopRule.EdgeWait, w.Seconds, wait);
                        break;
                    case WaitWhere.Elsewhere:
                        if (w.Seconds > StopSeconds)
                            Break(LoopRule.Wait, w.Seconds, wait);
                        break;
                    case WaitWhere.Laps:
                    case WaitWhere.Landed:
                        // "Drifting round the Sun: only the last part of a turn." The recorded turn may itself be up to one.
                        double allowed = w.Where == WaitWhere.Landed ? Need(f, audit, w) + StopSeconds + PartSeconds
                            : w.Body == f.World.Root ? w.LapSeconds : Need(f, audit, w) + 2.0 * w.LapSeconds;
                        if (w.Seconds > allowed)
                            Break(LoopRule.Wait, w.Seconds, wait);
                        break;
                    // Circling is the route's own wait and goes on until the station is there: its bound is fuel, not time.
                }
            }
            // "Leaves when the two stand to each other as flown": the first time after the ship is back.
            LoopEvent first = audit.Events.FirstOrDefault(e => e.Kind == LoopEventKind.Dock);
            if (first != null && TurnsWithItsStations(f) && f.Unit.Launches.TryGetStartStation(out uint start, out _, out _))
                for (int n = 1; n < audit.Launches.Count; n++)
                {
                    double idle = audit.Launches[n].LaunchUT - audit.Launches[n - 1].EndUT;
                    if (idle > ComesByIn(f, new LoopEvent { StationPid = start, Body = first.Body }, first) + SameMomentSeconds)
                        Break(LoopRule.Wait, idle, string.Format(ic, "{0:F0} s from the end of launch {1} to the next one", idle, audit.Launches[n - 1].Cycle));
                }
            double years = audit.Events.Any(e => e.Body == "Eeloo" && f.World.ParentOf(e.Body) == f.World.Root) ? 30.0 : 20.0;
            double spacing = audit.LongestSpacing / YearSecondsOf(f.World);
            if (spacing > years)
                Break(LoopRule.Rare, spacing, string.Format(ic, "{0:F1} years between two launches", spacing));
            return breaks;
        }

        /// <summary>A year is one round of the planet the space center stands on, as the game counts its 20 years
        /// (<c>TourSearch.WaitSeconds</c>): longer in a rescaled system. <see cref="YearSeconds"/> in the stock one.</summary>
        internal static double YearSecondsOf(LoopWorld world) => YearSeconds * (world.Bodies.OrbitPeriod("Kerbin") / StockHomeLap);

        private static readonly double StockHomeLap = OuterPlanetsTable.Period(
            LoopWorld.StockTable().Single(b => b.Name == "Kerbin"), LoopWorld.StockTable().Single(b => b.Name == "Sun"));

        private static bool CameFromAPlanet(LoopFlight f, AuditResult audit, AuditWait w)
            => audit.Events.Any(e => e.Kind == LoopEventKind.Edge && e.Entering && e.UT < w.ReplayUT && f.World.ParentOf(e.Body) == f.World.Root);

        // "More stays only where a landing, a dock or a launch window needs it": what comes next after a wait needs at most one
        // round of the clocks that have to come round for it. A window to another planet is what a landed ship, and one that
        // came there from another planet, waits for as long as it takes, and what the launch before a parking orbit was timed
        // to already.
        private static double Need(LoopFlight f, AuditResult audit, AuditWait w)
        {
            LoopWorld world = f.World;
            double need = 0.0;
            bool cameThere = CameFromAPlanet(f, audit, w);
            foreach (LoopEvent e in audit.Events.Where(e => e.UT > w.ReplayUT + 0.5))
                switch (e.Kind)
                {
                    case LoopEventKind.Landing:
                        // "From a level orbit: lands within one lap": its way down passes the same latitudes on every lap.
                        return w.Where == WaitWhere.Laps && w.Level ? need : need + Math.Abs(world[e.Body].rotationPeriod);
                    case LoopEventKind.Dock:
                        if (e.OnGround || w.Where == WaitWhere.Landed)
                            return need + Math.Abs(world[e.Body].rotationPeriod);
                        if (!world.TryFindStation(e.StationPid, e.StationGuid, out uint pid))
                            return need;
                        double station = Period(world, world.StationOrbit(pid).semiMajorAxis, e.Body);
                        return need + (e.Body != w.Body ? station
                            : Math.Max(DockLaps * w.LapSeconds, 1.0 / Math.Max(1e-9, Math.Abs(1.0 / station - 1.0 / w.LapSeconds))));
                    case LoopEventKind.Edge:
                        if (world.ParentOf(e.Body) != world.Root)
                            need += Period(world, world.Row(e.Body).Sma, world.ParentOf(e.Body));
                        else
                            return w.Where == WaitWhere.Landed || cameThere ? double.PositiveInfinity : need + Math.Abs(world[w.Body].rotationPeriod);
                        break;
                }
            // The orbit a flight ends in is no wait.
            return need > 0.0 ? need : double.PositiveInfinity;
        }

        // "The docked wait: about one lap": a ship that waits near home for its window, docked or landed, comes there when the station
        // passes over the place on the ground, once a lap as the turning ground sees it. Between a station of a moon and one of its
        // planet it is "the longest time between two moments" at which both and the moon stand to each other as recorded.
        private static double NextPass(LoopFlight f, AuditResult audit, AuditWait w)
        {
            LoopEvent next = audit.Events.FirstOrDefault(e => e.Kind == LoopEventKind.Dock || e.Kind == LoopEventKind.Edge ? e.UT > w.ReplayUT + 1.0 : false);
            if (next == null || next.Kind != LoopEventKind.Edge || next.Entering || next.Body != w.Body)
                return 0.0;
            if (w.Where == WaitWhere.Docked && f.Unit.MoonLaunch?.Climb is ClimbToStation climb && climb.Moon != null
                && w.ReplayUT >= climb.DockUT - 1.0 && w.ReplayUT <= climb.UndockUT + 1.0)
                return climb.LongestWaitSeconds + StopSeconds;
            List<LoopEvent> before = audit.Events.Where(e => e.UT < w.ReplayUT).ToList();
            LoopEvent from = before.Find(e => e.Kind == (w.Where == WaitWhere.Docked ? LoopEventKind.Liftoff : LoopEventKind.Undock) && e.Body == w.Body);
            if (from == null || before.Exists(e => e.Kind == LoopEventKind.Edge))
                return 0.0;
            double lap = w.Where == WaitWhere.Docked ? Lap(f, w)
                : f.World.TryFindStation(from.StationPid, from.StationGuid, out uint pid) && f.World.StationBody(pid) == w.Body
                    ? Period(f.World, f.World.StationOrbit(pid).semiMajorAxis, w.Body) : 0.0;
            return lap > 0.0 ? 1.0 / Math.Abs(1.0 / lap - 1.0 / f.World[w.Body].rotationPeriod) + StopSeconds : 0.0;
        }

        private static double MostDocked(LoopFlight f, AuditResult audit, LoopEvent undock, string body)
        {
            if (!(f.Unit.ReaimPlan.Value.NextStation is Reaim.StationMetNext next))
                return ComesRoundIn(f, audit, body);
            LoopEvent dock = audit.Events.First(e => e.Kind == LoopEventKind.Dock && e.StationPid == next.Pid);
            // "Until the moon is in reach and the station round it in place too, at most 20 laps of the moon."
            return dock.Body == undock.Body ? ComesByAgainIn(f, undock, dock)
                : OrbitWaitArrivalAim.MostLapsForAPlace * ComesRoundIn(f, audit, body);
        }

        // Section 12, "Several stops near home": where a station of the planet and one or the ground of its moon have to fit, they do
        // so at least once in this time (Kerbin days of six hours).
        private const double FitNearHomeSeconds = 150.0 * 21600.0;

        // How long a ship that makes several stops near home and then goes to another planet waits at one of them: until the next is
        // in place, at the last one from the last time that the way there was. Two stations round the planet are so once in the
        // time one gains a lap on the other. 0 on any other wait.
        private static double BetweenStopsNearHome(LoopFlight f, AuditResult audit, AuditWait w)
        {
            LoopEvent leaves = audit.Events.FirstOrDefault(e => e.Kind == LoopEventKind.Edge && !e.Entering && f.World.ParentOf(e.Body) == f.World.Root);
            if (leaves == null && f.Unit.RelaunchSchedule?.DrawsEachLaunch == true)
                return BetweenStopsOfOnePlanet(f, audit, w);
            if (leaves == null || w.ReplayUT > leaves.UT)
                return 0.0;
            List<LoopEvent> stops = audit.Events.Where(e => e.UT < leaves.UT && (e.Kind == LoopEventKind.Dock || e.Kind == LoopEventKind.Landing)).ToList();
            // A start docked at a station is a stop too.
            LoopEvent start = audit.Events.FirstOrDefault(e => e.Kind == LoopEventKind.Undock || e.Kind == LoopEventKind.Liftoff);
            if (start != null && start.Kind == LoopEventKind.Undock && start.UT < leaves.UT && !stops.Exists(e => e.UT < start.UT))
                stops.Insert(0, start);
            int at = stops.FindLastIndex(e => e.UT <= w.ReplayUT + 1.0);
            if (stops.Count < 2 || at < 0)
                return 0.0;
            LoopEvent from = stops[Math.Min(at, stops.Count - 2)], to = stops[Math.Min(at, stops.Count - 2) + 1];
            if (stops.Exists(e => e.Body != leaves.Body))
                return stops.Exists(e => e.Body == leaves.Body) ? FitNearHomeSeconds : 0.0;
            return from.StationPid == to.StationPid || from.StationPid == 0 || to.StationPid == 0 ? 0.0 : ComesByAgainIn(f, from, to);
        }

        // "Waits at each stop until the next one is in place", of a flight that never leaves its planet: another station of the same moon comes by, the
        // ground of a moon stands to a tilted station as recorded once in a lap of it, and a station of the planet fits as in section 12.
        private static double BetweenStopsOfOnePlanet(LoopFlight f, AuditResult audit, AuditWait w)
        {
            LoopEvent from = audit.Events.LastOrDefault(e => IsAStop(e) && e.UT <= w.ReplayUT + 1.0), to = audit.Events.FirstOrDefault(e => IsAStop(e) && e.UT > w.ReplayUT + 1.0);
            if (from == null || to == null || from.StationPid == 0 && to.StationPid == 0)
                return 0.0;
            return from.Body != to.Body ? FitNearHomeSeconds
                : from.StationPid != 0 && to.StationPid != 0 ? ComesByAgainIn(f, from, to)
                : ComesRoundIn(f, audit, from.Body);
        }

        private static bool IsAStop(LoopEvent e) => e.Kind == LoopEventKind.Dock || e.Kind == LoopEventKind.Landing;

        private static bool TurnsWithItsStations(LoopFlight f) => f.Unit.RelaunchSchedule?.LadderGrid is TurnedStationsLaunch;

        // The most time a ship on a path turned with the station it leaves can wait until the other one stands at its end. Two round
        // orbits in one plane stand so once in every beat, to the second: a ship that waits as long has let one go by, the one
        // that came the second it was ready. A hardly stretched orbit swings ahead and back by twice its eccentricity. Of any
        // other pair only some moments can be flown, and the judge does not know which: not a number.
        private static double ComesByIn(LoopFlight f, LoopEvent leaves, LoopEvent next)
        {
            if (!f.World.TryFindStation(leaves.StationPid, leaves.StationGuid, out uint a) || !f.World.TryFindStation(next.StationPid, next.StationGuid, out uint b))
                return double.NaN;
            OrbitSegment one = f.World.StationOrbit(a), other = f.World.StationOrbit(b);
            bool Level(OrbitSegment o) => Math.Min(o.inclination, 180.0 - o.inclination) <= 0.1 && o.eccentricity < 0.01;
            if (!Level(one) || !Level(other))
                return double.NaN;
            double LapsPerSecond(OrbitSegment o, string body) => (o.inclination > 90.0 ? -1.0 : 1.0) / Period(f.World, o.semiMajorAxis, body);
            double beat = 1.0 / Math.Abs(LapsPerSecond(one, leaves.Body) - LapsPerSecond(other, next.Body));
            return beat * (1.0 + 2.0 * (one.eccentricity + other.eccentricity) / Math.PI) - 2.0 * SameMomentSeconds;
        }

        private static double LapOf(LoopFlight f, LoopEvent atStation)
            => f.World.TryFindStation(atStation.StationPid, atStation.StationGuid, out uint pid)
                ? Period(f.World, f.World.StationOrbit(pid).semiMajorAxis, atStation.Body) : 0.0;

        // "Waits docked until the next station is in place": once in the time one of the two gains a lap on the other. A
        // stretched one swings ahead and back meanwhile, by less than a lap of it; and from a tilted one there is no way on
        // about half a round from where it stood, so that the ship then waits for the next time.
        private static double ComesByAgainIn(LoopFlight f, LoopEvent undock, LoopEvent next)
        {
            double Of(LoopEvent e) => f.World.TryFindStation(e.StationPid, e.StationGuid, out uint pid)
                ? Period(f.World, f.World.StationOrbit(pid).semiMajorAxis, e.Body) : 0.0;
            bool tilted = f.World.TryFindStation(undock.StationPid, undock.StationGuid, out uint first) && f.World.StationOrbit(first).inclination > 0.1;
            return (tilted ? 2.0 : 1.0) / Math.Abs(1.0 / Of(undock) - 1.0 / Of(next)) + Of(next);
        }

        private static double Period(LoopWorld world, double sma, string body)
            => 2.0 * Math.PI * Math.Sqrt(Math.Pow(sma, 3) / world[body].gravParameter);

        private static bool WaitsForTheMoon(LoopFlight f, AuditWait w)
            => f.Unit.IsReaim && f.Unit.ReaimPlan.Value.MoonAim is OrbitWaitArrivalAim aim && Math.Abs(w.ReplayUT - aim.LeaveUT) < 5.0;

        // G7: how much longer than recorded the launch may fly between two planets.
        private static double LongerWay(LoopFlight f, AuditWait w)
        {
            WindowPaths paths = f.Unit.ReaimSchedule?.Paths;
            if (paths == null || w.EdgeBody != f.Unit.ReaimPlan.Value.TargetBody)
                return 0.0;
            WindowPath path = paths.At(w.Launch);
            return path.Kind == WindowPathKind.NearTheRecordedTime
                ? 0.2 * f.Unit.ReaimSchedule.Value.TofSeconds : path.FlightTimeChangeSeconds;
        }

        // One lap of the orbit the ship waits in.
        private static double Lap(LoopFlight f, AuditWait w)
        {
            // Between two flights of the ship nobody recorded it: it goes round as the earlier one ended.
            double ut = w.ReplayUT;
            if (!f.Unit.MemberIndices.Any(i => ut >= f.Committed[i].StartUT && ut <= f.Committed[i].EndUT))
                ut = f.Unit.MemberIndices.Select(i => f.Committed[i].EndUT).Where(end => end < ut).DefaultIfEmpty(ut).Max();
            foreach (Recording r in f.Unit.MemberIndices.Select(i => f.Committed[i]))
                foreach (OrbitSegment s in r.OrbitSegments ?? new List<OrbitSegment>())
                    if (s.bodyName == w.Body && ut >= s.startUT - 60.0 && ut <= s.endUT + 60.0)
                        // An open path has no lap: "the flight time stays within 20% of the flown one".
                        return s.eccentricity < 1.0 ? Period(f.World, s.semiMajorAxis, s.bodyName)
                            : OwnerAnswers.FlightTimeShare * r.OrbitSegments.Where(x => x.bodyName == w.Body).Sum(x => x.endUT - x.startUT);
            return StopSeconds;
        }
    }
}
