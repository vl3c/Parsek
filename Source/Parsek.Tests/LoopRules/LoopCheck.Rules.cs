using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.Tests.LoopRules
{
    // What docs/dev/route-and-loop-rules.md makes of what was measured. An answer that is not simply good names its rule.
    internal sealed partial class LoopCheck
    {
        internal const double MapMeters = 100.0, MapShare = 0.001;
        internal const double SpeedStep = 300.0, Corner = 10.0;
        /// <summary>"The flight time stays within 20% of the flown one."</summary>
        internal const double TimeShare = 0.2;
        private const double PlanetLeavingCorner = 90.0, OwnMoonCorner = 44.0, MoonOnTheWayCorner = 60.0, CleanSpeeds = 1000.0;
        private const int MostShips = 20;
        // An edge step no larger than this share of the sphere, or this, is what the two ways of reading a place differ by.
        private const double SmallEdgeShare = 0.001, SmallEdgeMeters = 1000.0;

        internal const string ShortMoments = "a moment at a joint: the short moments at a dock, an undock and an EVA are still to be looked at one by one (The ship is always drawn, Today)";

        private const string NotFlown = "past the end of the recording: that orbit is predicted, and a loop ends where the recording does (owner ruling 2026-11-24)";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private bool IsPlanet(string body) => body != null && body != f.World.Root && f.World.ParentOf(body) == f.World.Root;

        // ------------------------------------------------------------------ A1

        /// <summary>The next ship leaves after the flight has ended; between two planets one for each window, at most 20 at once.</summary>
        private void Spacing()
        {
            f = all;
            List<CheckLaunch> at = report.Launches.OrderBy(l => l.LaunchUT).ToList();
            List<LoopEvent> edges = ships == null ? new List<LoopEvent>() : ships.SelectMany(s => s.Film.Result.Events).Where(e => e.Kind == LoopEventKind.Edge && IsPlanet(e.Body))
                .OrderBy(e => e.UT).ToList();
            LoopEvent leaves = edges.Find(e => !e.Entering), comes = leaves == null ? null : edges.Find(e => e.Entering && e.UT > leaves.UT && e.Body != leaves.Body);
            if (at.Count == 0)
                Say("A1", CheckVerdict.Fault, 0, null, "the loop never launches");
            foreach (CheckLaunch l in at)
                if (l.LaunchUT < all.Mission.LoopAnchorUT - 1.0)
                    Say("A1", CheckVerdict.Fault, l.Launch, null, "leaves before the loop was switched on", "", all.Mission.LoopAnchorUT - l.LaunchUT, 1.0, "s", live: l.LaunchUT);
            for (int n = 0; n + 1 < at.Count; n++)
            {
                double early = at[n].EndUT - at[n + 1].LaunchUT, every = at[n + 1].LaunchUT - at[n].LaunchUT;
                CheckFinding Early(CheckVerdict v, string what, string why) => Say("A1", v, at[n + 1].Launch, null, what, why, early, 1.0, "s", live: at[n + 1].LaunchUT);
                if (early <= 1.0)
                {
                    Say("A1", CheckVerdict.Ok, at[n + 1].Launch, null, "leaves after the flight before it has ended", "", early, 1.0, "s", live: at[n + 1].LaunchUT);
                    continue;
                }
                double lasts = at[n].EndUT - at[n].LaunchUT;
                if (comes == null)
                {
                    Early(CheckVerdict.Fault, "leaves while the one before it still flies", string.Format(IC, "every {0:F1} s, the flight lasts {1:F1} s", every, lasts));
                    continue;
                }
                double a = f.World.Bodies.OrbitPeriod(leaves.Body), b = f.World.Bodies.OrbitPeriod(comes.Body), window = 1.0 / Math.Abs(1.0 / a - 1.0 / b);
                string planets = leaves.Body + " to " + comes.Body;
                if (every < 0.5 * window)
                    Early(CheckVerdict.Fault, "a second ship in one window, " + planets, string.Format(IC, "every {0:F0} s, a window every {1:F0} s", every, window));
                else if (lasts / every > MostShips)
                    Early(CheckVerdict.Fault, "more than 20 ships under way, " + planets, "");
                else
                    Early(CheckVerdict.Accepted, "leaves while the one before it still flies, " + planets, "from planet to planet one for each window (How often a route sends a ship, 12-25 15:24; G6)");
            }
        }

        // ------------------------------------------------------------------ A2

        private void Parts(int launch, Ship ship, AuditLaunch own, List<AuditRow> rows, long cycle)
        {
            if (own == null || own.Reason != null)
            {
                (bool real, string rule) = StandsThereItself(ship, report.Launches[report.Launches.Count - 1].LaunchUT + 1.0, ship.From);
                Say("A2", real ? CheckVerdict.Accepted : CheckVerdict.Fault, launch, ship, own?.Reason ?? "the launch is not there", rule);
                return;
            }
            int said = report.Findings.Count;
            foreach ((double from, double to) in own.Missing.Where(m => m.To - m.From > Situations.PartSeconds && m.To > ship.From + 1.0))
            {
                bool flown = from < ship.FlownTo - Situations.PartSeconds;
                Say("A2", flown ? CheckVerdict.Fault : CheckVerdict.Accepted, launch, ship, flown ? "a recorded part is not shown" : "the predicted orbit after the recording is not shown",
                    flown ? "" : NotFlown, to - from, Situations.PartSeconds, "s", from);
            }
            foreach ((double from, double to, string why) in own.Unplaced.Where(m => m.To - m.From > Situations.PartSeconds && m.To > ship.From + 1.0))
                Say("A2", CheckVerdict.Fault, launch, ship, "a recorded part has no place: " + why, "", to - from, Situations.PartSeconds, "s", from);
            if (own.OutOfOrder)
                Say("A2", CheckVerdict.Fault, launch, ship, "goes back in the recording");
            foreach (AuditRow r in rows.Where(r => r.Reason == "never shown" && r.Event.UT <= ship.FlownTo && !own.Missing.Exists(m => r.Event.UT >= m.From - 1.0 && r.Event.UT <= m.To + 1.0)
                                                   && !LaunchTable.Cuts(f.UnitOf(r.Event.Member), cycle).Any(c => r.Event.UT >= c.StartUT - 1.0 && r.Event.UT <= c.EndUT + 1.0)))
                Say("A2", CheckVerdict.NotMeasured, launch, ship, r.Event.Name + " is not found in what the launch shows", "between two instants of it", recorded: r.Event.UT);
            foreach (GhostPlaybackLogic.LoopCut cut in LaunchTable.Cuts(f.UnitOf(ship.Own.First()), cycle).Where(c => c.LengthSeconds > Situations.PartSeconds
                         && c.StartUT < ship.To && c.EndUT > ship.From))
                LeftOut(launch, ship, cut);
            BigBurns(launch, ship, cycle);
            if (report.Findings.Count == said)
                Say("A2", CheckVerdict.Ok, launch, ship, "every recorded part is shown, in its order");
        }

        // A burn round the Sun is no recorded part of its own: an arc drawn past it would show every moment and never bend.
        private void BigBurns(int launch, Ship ship, long cycle)
        {
            const double Aside = 30.0;
            var orbits = new List<(int Member, OrbitSegment On)>();
            foreach ((int m, double a, double b) in ship.Line)
                foreach (OrbitSegment o in (f.Committed[m].OrbitSegments ?? new List<OrbitSegment>()).Where(o => !o.isPredicted && o.endUT > a && o.startUT < Math.Min(b, ship.FlownTo)))
                    orbits.Add((m, o));
            orbits.Sort((x, y) => x.On.startUT.CompareTo(y.On.startUT));
            for (int i = 1; i < orbits.Count; i++)
            {
                (int before, OrbitSegment was) = orbits[i - 1];
                (int after, OrbitSegment then) = orbits[i];
                if (was.bodyName != f.World.Root || then.bodyName != f.World.Root)
                    continue;
                double burnt = (f.World.OrbitVel(then, then.startUT) - f.World.OrbitVel(was, then.startUT)).magnitude;
                if (!(burnt > Situations.BigBurnSpeed(f.World)))
                    continue;
                string what = string.Format(IC, "the burn of {0:F0} m/s round the Sun", burnt);
                // A burn that is cut out is told by its cut.
                if (!ship.Film.When(cycle, was.endUT - Aside, out double from, out _) || !ship.Film.When(cycle, then.startUT + Aside, out double to, out _))
                    continue;
                double drawn = (Speed(after, to, cycle) - Speed(before, from, cycle)).magnitude;
                if (!(drawn >= 0.5 * burnt))
                    Say("A2", double.IsNaN(drawn) ? CheckVerdict.NotMeasured : CheckVerdict.Fault, launch, ship, what + " is not made",
                        double.IsNaN(drawn) ? "not drawn beside it" : "", drawn, burnt, "m/s", then.startUT, to);
            }
        }

        // The player's own cut list says what a launch leaves out; whether it may is read from the recording.
        private void LeftOut(int launch, Ship ship, GhostPlaybackLogic.LoopCut cut)
        {
            double from = Math.Max(cut.StartUT, ship.From), to = Math.Min(cut.EndUT, ship.To);
            void Told(CheckVerdict v, string what, string why) => Say("A2", v, launch, ship, what, why, to - from, double.NaN, "s", from);
            LoopEvent passed = ship.Film.Result.Events.Find(e => e.Kind == LoopEventKind.Edge && e.UT > from + 1.0 && e.UT < to - 1.0);
            if (passed != null)
            {
                double turn = TurnOfThePass(ship, passed);
                bool weak = turn < 5.0;
                Told(weak ? CheckVerdict.Accepted : CheckVerdict.Fault, string.Format(IC, "leaves out the pass of {0}, which turned the path by {1:F1} degrees", passed.Body, turn),
                    weak ? "a pass that turned the path by less than 5 degrees is left out (12-24 10:58)" : "");
                return;
            }
            // Along one orbit, or standing docked or on the ground: the place it goes on from is the one it stopped at.
            string before = null, after = null;
            double sizeBefore = double.NaN, sizeAfter = double.NaN, burnt = 0.0;
            OrbitSegment last = default(OrbitSegment);
            foreach ((int m, double a, double b) in ship.Line.Where(l => l.From < to - 1.0 && l.To > from + 1.0))
                foreach (OrbitSegment o in (f.Committed[m].OrbitSegments ?? new List<OrbitSegment>()).Where(o => o.endUT > Math.Max(a, from) + 1.0 && o.startUT < Math.Min(b, to) - 1.0)
                             .OrderBy(o => o.startUT))
                {
                    if (before == null)
                        (before, sizeBefore) = (o.bodyName, o.semiMajorAxis);
                    else if (after == o.bodyName)
                        burnt += (f.World.OrbitVel(o, 0.5 * (last.endUT + o.startUT)) - f.World.OrbitVel(last, 0.5 * (last.endUT + o.startUT))).magnitude;
                    (after, sizeAfter, last) = (o.bodyName, o.semiMajorAxis, o);
                }
            bool stands = ship.Line.Any(l => l.From < to - 1.0 && l.To > from + 1.0 && (f.Committed[l.Member].TrackSections ?? new List<TrackSection>())
                .Exists(s => s.startUT < to - 1.0 && s.endUT > from + 1.0 && (s.environment == SegmentEnvironment.SurfaceStationary || s.environment == SegmentEnvironment.SurfaceMobile)));
            if (before != null && before == after && Math.Abs(sizeAfter / sizeBefore - 1.0) <= 0.02)
                Told(CheckVerdict.Accepted, "leaves out laps round " + before, "long waits are cut, laps and stays alike (12-23 19:16; long-wait)");
            else if (before == null && stands)
                Told(CheckVerdict.Accepted, "leaves out a stay on the ground", "long waits are cut, laps and stays alike (12-23 19:16; long-wait)");
            else if (before == null)
                Told(CheckVerdict.NotMeasured, "leaves out a stretch with no recorded orbit", "whether the ship only waited there is not told by the recording");
            else
            {
                // Only what is no big burn may be made up for by the aim of the arc.
                bool small = before == after && before == f.World.Root && burnt <= Situations.BigBurnSpeed(f.World);
                Told(small ? CheckVerdict.Accepted : CheckVerdict.Fault, string.Format(IC, "leaves out a change of orbit by {0:F0} m/s, {1} {2:F0} km to {3} {4:F0} km",
                    burnt, before, sizeBefore / 1000.0, after, sizeAfter / 1000.0),
                    small ? "a small burn on the way is left out where the arc is aimed anew (what each part may change, Transfer; fits-no-rule, 12-23 20:41)" : "");
            }
        }

        private double TurnOfThePass(Ship ship, LoopEvent at)
        {
            List<LoopEvent> edges = ship.Film.Result.Events.Where(e => e.Kind == LoopEventKind.Edge && e.Body == at.Body).ToList();
            LoopEvent into = edges.Where(e => e.Entering && e.UT <= at.UT).LastOrDefault(), outOf = edges.Find(e => !e.Entering && e.UT >= at.UT);
            string round = f.World.ParentOf(at.Body);
            if (into == null || outOf == null || !Flown(ship, into.UT - 5.0, round, out _, out Vector3d v0) || !Flown(ship, outOf.UT + 5.0, round, out _, out Vector3d v1))
                return double.NaN;
            return Vector3d.Angle(v0, v1);
        }

        // Place and speed of the recording itself, seen from a body.
        private bool Flown(Ship ship, double ut, string round, out Vector3d at, out Vector3d v)
        {
            at = v = Vector3d.zero;
            const double Half = 0.5;
            if (!FlownAt(ship, ut - Half, out ProbeGhost a) || !FlownAt(ship, ut + Half, out ProbeGhost b))
                return false;
            Vector3d p = a.Pos - f.World.BodyPos(round, ut - Half), q = b.Pos - f.World.BodyPos(round, ut + Half);
            at = (p + q) * 0.5;
            v = (q - p) / (2.0 * Half);
            return true;
        }

        private bool FlownAt(Ship ship, double ut, out ProbeGhost g)
        {
            g = default(ProbeGhost);
            foreach ((int m, double from, double to) in ship.Line)
                if (ut >= from && ut <= to && probe.Recorded(m, ut, out g))
                    return true;
            // Between two recordings of the ship the first one's own predicted way is what is drawn.
            int before = ship.Line.Where(l => l.To < ut).OrderByDescending(l => l.To).Select(l => l.Member).DefaultIfEmpty(-1).First();
            return before >= 0 && ship.Line.Exists(l => l.From > ut) && probe.Recorded(before, ut, out g);
        }

        // ------------------------------------------------------------------ A3

        private void Places(int launch, Ship ship, List<AuditRow> rows)
        {
            foreach (AuditRow r in rows.Where(r => r.Event.Kind != LoopEventKind.Edge && r.Event.Kind != LoopEventKind.End))
            {
                LoopEvent e = r.Event;
                CheckVerdict v = double.IsNaN(r.MissMeters) ? CheckVerdict.NotMeasured : r.MissMeters > Situations.ExactMeters || r.ShortSeconds > Situations.SameMomentSeconds
                    ? CheckVerdict.Fault : CheckVerdict.Ok;
                Say("A3", v, launch, ship, e.Name + (r.ShortSeconds > 0.0 ? string.Format(IC, ", shown up to {0:F1} s before it", r.ShortSeconds) : ""), r.Reason ?? "",
                    r.MissMeters, Situations.ExactMeters, "m", e.UT, r.LiveUT);
                if (e.StationPid == 0 || e.OnGround || v == CheckVerdict.NotMeasured)
                    continue;
                double off = OffInTheStationsAxes(ship, r, out string why, out double limit);
                Say("A3", double.IsNaN(off) ? CheckVerdict.NotMeasured : off > limit ? CheckVerdict.Fault : CheckVerdict.Ok, launch, ship,
                    e.Name + ", side of the station", why, off, limit, "m", e.UT, r.LiveUT);
            }
        }

        // Two small ships dock less than 5 m apart, so the wrong side is told by half of how far apart they stood.
        private static double SideLimit(double apart) => Math.Max(0.3, Math.Min(Situations.ExactMeters, 0.5 * apart));

        // The ship's place in the station's own axes against the recorded one. Only drawn beside the station is its attitude known.
        private double OffInTheStationsAxes(Ship ship, AuditRow r, out string why, out double limit)
        {
            limit = Situations.ExactMeters;
            LoopEvent e = r.Event;
            why = "";
            if (!ship.Film.Where(r.Launch, r.LiveUT, out ProbeGhost g))
                why = "no place";
            else if (g.Beside == 0)
                why = "drawn on its own path there, and how the station is turned is not known without the game";
            else if (!RecordedOffset(e.Member, g.ReplayUT, e.StationPid, out Vector3d recorded))
                why = "no recorded place in the station's axes";
            if (why.Length > 0)
                return double.NaN;
            Quaternion attitude = f.World.StationOnSurface(g.Beside) ? f.World.GroundAttitude(f.World.StationBody(g.Beside), r.LiveUT) : probe.StationAttitude;
            RecordedOffset(e.Member, g.ReplayUT, e.StationPid, out Vector3d flown);
            Vector3d now = (Vector3d)TrajectoryMath.PureRotateVector(TrajectoryMath.PureInverse(attitude), (Vector3)(g.Pos - f.World.StationPos(g.Beside, r.LiveUT)).xzy);
            limit = SideLimit(flown.magnitude);
            return (now - flown).magnitude;
        }

        // By the ship's own samples beside the station, or the station's beside the ship, turned round.
        private bool RecordedOffset(int member, double ut, uint station, out Vector3d offset)
        {
            offset = Vector3d.zero;
            Recording rec = f.Committed[member];
            bool Of(string id, uint pid) => id != null && f.Tree.Recordings.TryGetValue(id, out Recording a) ? a.VesselPersistentId == pid : f.Committed.Exists(c => c.RecordingId == id && c.VesselPersistentId == pid);
            TrackSection? Near(Recording of, uint beside) => (of.TrackSections ?? new List<TrackSection>()).Where(s => s.referenceFrame == ReferenceFrame.Relative && s.frames != null
                    && s.frames.Count > 0 && ut >= s.startUT - 5.0 && ut <= s.endUT + 5.0 && Of(s.anchorRecordingId, beside))
                .OrderBy(s => ut < s.startUT ? s.startUT - ut : ut > s.endUT ? ut - s.endUT : 0.0).Cast<TrackSection?>().FirstOrDefault();
            TrackSection? own = Near(rec, station);
            if (own != null)
                return LoopStationAnchor.TryInterpolateRelativeOffset(own.Value.frames, ut, out offset, out _);
            foreach (Recording other in f.Tree.Recordings.Values.Where(o => o.VesselPersistentId == station))
            {
                TrackSection? turned = Near(other, rec.VesselPersistentId);
                if (turned != null)
                    return LoopStationAnchor.TryInterpolateRelativeOffset(turned.Value.frames.Select(StationLeaveInversion.Invert).ToList(), ut, out offset, out _);
            }
            return false;
        }

        // Where two ships of the flight part or meet they stand to each other as recorded: along the way, across it and up.
        private void Partings(int launch, long cycle)
        {
            foreach (BranchPoint at in f.Tree.BranchPoints ?? new List<BranchPoint>())
            {
                bool parts = at.Type == BranchPointType.Undock || at.Type == BranchPointType.EVA || at.Type == BranchPointType.JointBreak;
                if (!parts && at.Type != BranchPointType.Dock && at.Type != BranchPointType.Board)
                    continue;
                List<int> two = (parts ? at.ChildRecordingIds : at.ParentRecordingIds).Select(id => f.Committed.FindIndex(r => ShipRowId.Recorded(r.RecordingId) == ShipRowId.Recorded(id)
                        && f.Members.Contains(f.Committed.IndexOf(r)))).Where(i => i >= 0 && !f.Committed[i].IsDebris).Distinct().ToList();
                if (parts && at.ParentContinues)
                    two.AddRange(at.ParentRecordingIds.Select(id => f.Committed.FindIndex(r => r.RecordingId == id)).Where(i => i >= 0 && f.Members.Contains(i)));
                for (int k = 1; k < two.Count; k++)
                    Parting(launch, cycle, at, parts, two[0], two[k]);
            }
        }

        private void Parting(int launch, long cycle, BranchPoint at, bool parts, int a, int b)
        {
            Ship one = ships.Find(s => !s.Joined && s.Own.Contains(a)), other = ships.Find(s => !s.Joined && s.Own.Contains(b));
            if (one == null || other == null)
                return;
            string what = at.Type + " of " + other.Said.Name + " and " + one.Said.Name + ", place to each other";
            // One of the two can be on its orbit and the other on its samples, which lie up to 2e-8 rad beside it: hundreds of metres
            // far round the Sun. The game draws the orbit joined to the samples then.
            using (f.World.OrbitsJoined())
                Parting(launch, cycle, at, parts, a, b, one, other, what);
        }

        private void Parting(int launch, long cycle, BranchPoint at, bool parts, int a, int b, Ship one, Ship other, string what)
        {
            double First(int m) => Math.Max(f.StartOf(m), GhostPlaybackEngine.ResolveGhostActivationStartUT(f.Committed[m]));
            double ut = parts ? Math.Max(at.UT, Math.Max(First(a), First(b))) + 0.02 : Math.Min(at.UT, Math.Min(f.EndOf(a), f.EndOf(b))) - 0.02;
            void NotMeasured(string why) => Say("A3", CheckVerdict.NotMeasured, launch, other, what, why, recorded: at.UT);
            if (Math.Abs(ut - at.UT) > 5.0)
            {
                NotMeasured("the two are not recorded at one time within 5 s of it");
                return;
            }
            if (!(parts ? one : other).Film.When(cycle, ut, out double live, out _) && !(parts ? other : one).Film.When(cycle, ut, out live, out _))
            {
                NotMeasured("the launch does not show that moment");
                return;
            }
            ProbeGhost? Drawn(int m, double when)
            {
                var now = new List<ProbeGhost>();
                probe.Member(m, when, now, cycle);
                return now.Where(g => g.Cycle == cycle && g.Placed).Cast<ProbeGhost?>().FirstOrDefault();
            }
            ProbeGhost? p = Drawn(a, live), q = Drawn(b, live);
            if (p == null || q == null)
            {
                NotMeasured((p == null ? one : other).Said.Name + " is not drawn then");
                return;
            }
            // Both as recorded at one time: a launch can wait or leave out laps on the way of one of the two from this very moment on, and
            // round the Sun a hundredth of a second is a hundred metres.
            if (!probe.Recorded(a, ut, out ProbeGhost r) || !probe.Recorded(b, ut, out ProbeGhost s))
            {
                NotMeasured("the recording has no place then");
                return;
            }
            // Beside a live station both stand in its axes, on their own path both along the way they fly. With one here and one
            // there only how far apart they are can be told.
            bool beside = p.Value.Beside != 0 || q.Value.Beside != 0;
            if (p.Value.Beside != q.Value.Beside)
                what += ", one of them drawn beside the live vessel " + Math.Max(p.Value.Beside, q.Value.Beside).ToString(IC);
            Vector3d now2 = beside ? q.Value.Pos - p.Value.Pos : AlongTheWay(p.Value, q.Value, live, Speed(a, live, cycle));
            Vector3d then = AlongTheWay(r, s, ut, FlownSpeed(a, ut));
            if (PartingsText != null)
                WriteParting(launch, at, live, ut, p.Value, q.Value, r, s, now2, then);
            // The first sample of a recording can be stamped a physics frame beside its place, 240 m at 12 km/s. No push moves a ship as far
            // in half a second as that is at the next sample, so both are read there.
            const double Next = 0.5, FastestPush = 10.0;
            if (!beside && parts && probe.Recorded(a, ut + Next, out ProbeGhost r2) && probe.Recorded(b, ut + Next, out ProbeGhost s2)
                && AlongTheWay(r2, s2, ut + Next, FlownSpeed(a, ut + Next)) is Vector3d soon && (soon - then).magnitude > FastestPush * Next + SideLimit(then.magnitude)
                && Drawn(a, live + Next) is ProbeGhost p2 && Drawn(b, live + Next) is ProbeGhost q2)
            {
                then = soon;
                now2 = AlongTheWay(p2, q2, live + Next, Speed(a, live + Next, cycle));
            }
            double off = beside ? Math.Abs(now2.magnitude - (s.Pos - r.Pos).magnitude) : (now2 - then).magnitude;
            double limit = beside ? Situations.ExactMeters : SideLimit(then.magnitude);
            Say("A3", double.IsNaN(off) ? CheckVerdict.NotMeasured : off > limit ? CheckVerdict.Fault : CheckVerdict.Ok, launch, other, what,
                double.IsNaN(off) ? "no speed to tell its way by"
                    : off > limit ? string.Format(IC, "{0:F1} m apart, recorded {1:F1} m", now2.magnitude, then.magnitude) : "", off, limit, "m", at.UT, live);
        }

        /// <summary>Where every parting is written with the orbits both ships are drawn and recorded on, without their names; null: nowhere.</summary>
        internal static System.IO.TextWriter PartingsText;

        private void WriteParting(int launch, BranchPoint at, double live, double ut, in ProbeGhost p, in ProbeGhost q, in ProbeGhost r, in ProbeGhost s, Vector3d now, Vector3d then)
        {
            string V(Vector3d v) => string.Format(IC, "({0:F2} {1:F2} {2:F2})", v.x, v.y, v.z);
            string Orbit(OrbitSegment o) => string.Format(IC, "{0} {1:R}..{2:R} a={3:R} e={4:R} i={5:R} lan={6:R} w={7:R} m={8:R} epoch={9:R} clock={10:R}{11}", o.bodyName, o.startUT, o.endUT,
                o.semiMajorAxis, o.eccentricity, o.inclination, o.longitudeOfAscendingNode, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch, o.aimedClockSeconds, o.isPredicted ? " predicted" : "");
            PartingsText.WriteLine(string.Format(IC, "PARTING launch={0} {1} at={2:R} read={3:R} live={4:R} apart={5:F2} {6} recorded={7:F2} {8}", launch, at.Type, at.UT, ut, live, now.magnitude, V(now), then.magnitude, V(then)));
            foreach (double after in new[] { 0.5, 1.0, 2.0, 5.0, 10.0, 20.0, 60.0, 600.0 })
                if (probe.Recorded(p.Member, ut + after, out ProbeGhost a) && probe.Recorded(q.Member, ut + after, out ProbeGhost b))
                    PartingsText.WriteLine(string.Format(IC, "  recorded {0} s later {1:F2} {2}", after, (b.Pos - a.Pos).magnitude, V(AlongTheWay(a, b, ut + after, FlownSpeed(p.Member, ut + after)))));
            foreach ((ProbeGhost drawn, ProbeGhost flown) in new[] { (p, r), (q, s) })
            {
                Recording rec = f.Committed[drawn.Member];
                IPlaybackTrajectory way = probe.Trajectory(drawn.Member, live);
                PartingsText.WriteLine(string.Format(IC, "  member={0} {1} replay={2:R} beside={3} rec={4:R}..{5:R} drawn={6} source={7}", drawn.Member, way.GetType().Name, drawn.ReplayUT, drawn.Beside, rec.StartUT, rec.EndUT,
                    V(drawn.Pos - f.World.BodyPos(drawn.Body, live)), Parsek.Reaim.ReaimedTrajectory.DrawnSourceAt(way, drawn.ReplayUT)?.GetType().Name));
                foreach (OrbitSegment o in way.OrbitSegments.Where(o => o.endUT >= drawn.ReplayUT - 600.0 && o.startUT <= drawn.ReplayUT + 600.0))
                    PartingsText.WriteLine("    drawn " + Orbit(o));
                foreach (OrbitSegment o in rec.OrbitSegments.Where(o => o.endUT >= ut - 600.0 && o.startUT <= ut + 600.0))
                    PartingsText.WriteLine("    flown " + Orbit(o));
                foreach (TrackSection t in rec.TrackSections.Where(t => t.endUT >= ut - 600.0 && t.startUT <= ut + 600.0))
                    PartingsText.WriteLine(string.Format(IC, "    section {0}/{1} {2:R}..{3:R} frames={4} {5:R}..{6:R} seam={7}", t.referenceFrame, t.environment, t.startUT, t.endUT, t.frames?.Count ?? 0,
                        t.frames?.Count > 0 ? t.frames[0].ut : double.NaN, t.frames?.Count > 0 ? t.frames[t.frames.Count - 1].ut : double.NaN, t.isBoundarySeam));
            }
        }

        private Vector3d Speed(int m, double live, long cycle)
        {
            Vector3d? At(double ut)
            {
                var now = new List<ProbeGhost>();
                probe.Member(m, ut, now, cycle);
                foreach (ProbeGhost g in now.Where(g => g.Cycle == cycle && g.Placed))
                    return g.Pos - f.World.BodyPos(g.Body, ut);
                return null;
            }
            foreach (double d in new[] { 0.2, -0.2 })
            {
                Vector3d? here = At(live), there = At(live + d);
                if (here.HasValue && there.HasValue)
                    return (there.Value - here.Value) / d;
            }
            return new Vector3d(double.NaN, double.NaN, double.NaN);
        }

        private Vector3d FlownSpeed(int m, double ut)
        {
            foreach (double d in new[] { 0.2, -0.2 })
                if (ut + d >= f.Committed[m].StartUT && ut + d <= f.Committed[m].EndUT
                    && probe.Recorded(m, ut, out ProbeGhost a) && probe.Recorded(m, ut + d, out ProbeGhost b) && a.Body == b.Body)
                    return (b.Pos - f.World.BodyPos(b.Body, ut + d) - (a.Pos - f.World.BodyPos(a.Body, ut))) / d;
            return new Vector3d(double.NaN, double.NaN, double.NaN);
        }

        private Vector3d AlongTheWay(in ProbeGhost from, in ProbeGhost to, double ut, Vector3d speed)
        {
            Vector3d up = (from.Pos - f.World.BodyPos(from.Body, ut)).normalized, side = Vector3d.Cross(up, speed).normalized, on = Vector3d.Cross(side, up), d = to.Pos - from.Pos;
            return new Vector3d(Vector3d.Dot(d, up), Vector3d.Dot(d, side), Vector3d.Dot(d, on));
        }

        // ------------------------------------------------------------------ A4 and A5

        private void Edges(int launch, Ship ship, List<AuditRow> rows)
        {
            List<LoopEvent> events = ship.Film.Result.Events;
            List<AuditRow> edges = rows.Where(r => r.Event.Kind == LoopEventKind.Edge).ToList();
            if (!events.Exists(e => e.Kind == LoopEventKind.Edge && e.UT >= ship.From - 1e-3))
                foreach (string check in new[] { "A4", "A5" })
                    Say(check, CheckVerdict.Ok, launch, ship, "stays in the space of one body");
            List<LoopEvent> planets = events.Where(e => e.Kind == LoopEventKind.Edge && IsPlanet(e.Body)).ToList();
            // A flight that ends in the space of its last planet passes none there: the way out is predicted, and no loop flies it.
            bool passes = planets.Exists(e => e.Entering && planets.Exists(o => !o.Entering && o.Body == e.Body && o.UT > e.UT && o.UT <= ship.FlownTo));
            List<AuditRow> clean = edges.Where(r => IsPlanet(r.Event.Body) && !double.IsNaN(r.MissMeters)).ToList();
            bool fits = clean.All(r => r.CornerDeg <= Corner) && clean.Sum(r => r.SpeedStep) <= CleanSpeeds;
            foreach (AuditRow r in edges)
            {
                LoopEvent e = r.Event;
                if (double.IsNaN(r.MissMeters))
                {
                    foreach (string check in new[] { "A4", "A5" })
                        Say(check, e.UT > ship.FlownTo ? CheckVerdict.Accepted : CheckVerdict.NotMeasured, launch, ship, e.Name + (e.UT > ship.FlownTo ? " is not shown" : ""),
                            e.UT > ship.FlownTo ? NotFlown : r.Reason, recorded: e.UT);
                    continue;
                }
                bool planet = IsPlanet(e.Body);
                LoopEvent leaves = events.Find(o => o.Kind == LoopEventKind.Edge && !o.Entering && o.Body == e.Body && o.UT > e.UT);
                bool lands = e.Entering && events.Exists(l => l.Kind == LoopEventKind.Landing && l.Body == e.Body && l.UT > e.UT && (leaves == null || l.UT < leaves.UT));
                RecordedEdge(ship, e, out double flownStep, out double flownCorner, out double flownSpeeds);
                Step(launch, ship, r, planet, lands, planets.Count > 0, flownStep);
                Bend(launch, ship, r, planet, lands, passes, fits, planets.Count > 0, flownCorner, flownSpeeds);
            }
        }

        private void Step(int launch, Ship ship, AuditRow r, bool planet, bool lands, bool between, double flown)
        {
            LoopEvent e = r.Event;
            double sphere = f.World.Row(e.Body).Soi, small = Math.Max(SmallEdgeMeters, SmallEdgeShare * sphere);
            string why = "";
            CheckVerdict v = CheckVerdict.Fault;
            if (r.MissMeters <= small)
                v = CheckVerdict.Ok;
            else if (r.MissMeters <= flown * 1.1 + small)
                (v, why) = (CheckVerdict.Accepted, string.Format(IC, "as recorded: the recording itself steps {0:F0} m there", flown));
            else if (e.Entering && planet && lands && r.SphereFraction <= 2.0)
                (v, why) = (CheckVerdict.Accepted, "on the way in to a landing on a planet the icon may jump, up to the size of its space (A turned way in, 12-23 21:22 and 12-26 12:14)");
            else if (r.SphereFraction <= Situations.EdgeStepSpheres)
                (v, why) = (CheckVerdict.Accepted, "within the hundredth of the sphere that the rule tests allow (Situations.EdgeStepSpheres), a choice of the build");
            else if (!planet && between)
                why = "a known gap: a moon on the way is not always met (section 14 Today, todo FLYBY-SEAM-CENSUS-MISSES-JUMPS)";
            Say("A4", v, launch, ship, e.Name + string.Format(IC, " steps {0:F4} of its space", r.SphereFraction), why, r.MissMeters, small, "m", e.UT, r.LiveUT);
        }

        private void Bend(int launch, Ship ship, AuditRow r, bool planet, bool lands, bool passes, bool fits, bool between, double flownCorner, double flownSpeeds)
        {
            LoopEvent e = r.Event;
            string what = string.Format(IC, "{0}: corner {1:F1} degrees, speed step {2:F0} m/s (recorded {3:F1} and {4:F0})", e.Name, r.CornerDeg, r.SpeedStep, flownCorner, flownSpeeds);
            double value = Math.Max(r.CornerDeg / Corner, r.SpeedStep / SpeedStep);
            void Told(CheckVerdict v, string why) => Say("A5", v, launch, ship, what, why, value, 1.0, "of the limit", e.UT, r.LiveUT);
            if (value <= 1.0)
                Told(CheckVerdict.Ok, "");
            else if (r.CornerDeg <= flownCorner + Corner && r.SpeedStep <= flownSpeeds + SpeedStep)
                Told(CheckVerdict.Accepted, "as recorded");
            else if (planet && lands)
                Told(CheckVerdict.Accepted, "a way in to a landing is turned at the edge, whatever its corner (A turned way in, 12-23 21:15 to 21:22)");
            else if (planet && passes && fits)
                Told(CheckVerdict.Accepted, "fits cleanly: corners up to 10 degrees, speeds up to 1,000 m/s in all (Rare alignments, 4)");
            else if (planet && passes)
                Told(CheckVerdict.NotMeasured, "not a clean fit, which is right only for the best launch of 20 years (Rare alignments, 4), and that is not looked for here");
            else if (planet && r.CornerDeg <= PlanetLeavingCorner)
                Told(CheckVerdict.Accepted, e.Entering ? "the recorded way in turned at the edge (G3, 5), no fuel is counted there"
                    : "the recorded way out turned at the edge, at most 90 degrees (G3, 5), no fuel is counted there");
            else if (!planet && r.SpeedStep <= SpeedStep && r.CornerDeg <= (between ? MoonOnTheWayCorner : OwnMoonCorner))
                Told(CheckVerdict.Accepted, between ? "at the edge of a moon at most 60 degrees on a way to another planet (section 16, a choice of the build)"
                    : "at the edge of a moon at most 44 degrees (section 6, a choice of the build)");
            else
                Told(CheckVerdict.Fault, "");
        }

        // The same step in the recording: what it has itself is flown again.
        private void RecordedEdge(Ship ship, LoopEvent e, out double step, out double corner, out double speeds)
        {
            step = corner = speeds = 0.0;
            const double Clear = 3.5;
            if (!Flown(ship, e.UT - Clear, e.Body, out Vector3d p, out Vector3d v) || !Flown(ship, e.UT + Clear, e.Body, out Vector3d q, out Vector3d w))
                return;
            step = (q - w * Clear - (p + v * Clear)).magnitude;
            corner = Vector3d.Angle(v, w);
            speeds = Math.Abs(v.magnitude - w.magnitude);
        }

        // ------------------------------------------------------------------ A6

        private void Jumps(int launch, long cycle, Ship ship, AuditLaunch own)
        {
            if (own == null || own.Reason != null)
            {
                Say("A6", CheckVerdict.NotMeasured, launch, ship, "no ship", own?.Reason ?? "the launch is not there");
                return;
            }
            List<(double Meters, double LiveUT, double ReplayUT)> jumps = own.Jumps.Where(j => j.ReplayUT > ship.From + 1e-3).ToList();
            foreach (var near in jumps.GroupBy(j => Math.Floor(j.LiveUT)))
            {
                var j = near.OrderByDescending(x => x.Meters).First();
                bool atACut = ship.Own.Any(m => LaunchTable.Cuts(f.UnitOf(m), cycle).Any(c => Math.Abs(j.ReplayUT - c.EndUT) <= 2.0 * Side || Math.Abs(j.ReplayUT - c.StartUT) <= 2.0 * Side));
                Say("A6", CheckVerdict.Fault, launch, ship, atACut ? "jumps where a stretch is left out" : "jumps away from an edge", "", j.Meters, Situations.JumpMeters, "m", j.ReplayUT, j.LiveUT);
            }
            if (own.StepsNotMeasured > 0)
                Say("A6", CheckVerdict.NotMeasured, launch, ship, own.StepsNotMeasured + " joints with a step not measured", "the ship has no place within 0.2 s on one side");
            if (jumps.Count == 0)
                Say("A6", CheckVerdict.Ok, launch, ship, "no jump away from an edge", "", own.WorstJumpMeters, Situations.JumpMeters, "m", own.WorstJumpReplayUT, own.WorstJumpUT);
        }

        // ------------------------------------------------------------------ A7

        private void Times(int launch, Ship ship, AuditLaunch own, List<AuditRow> rows, long cycle)
        {
            if (own == null || own.Reason != null || !ship.Film.When(cycle, ship.From, out double begins, out _) || !ship.Film.When(cycle, ship.FlownTo - Side, out double ends, out _))
            {
                Say("A7", CheckVerdict.NotMeasured, launch, ship, "flight time", "the launch does not show both ends of it");
                return;
            }
            double cut = LaunchTable.Cuts(f.UnitOf(ship.Own.First()), cycle).Sum(c => Math.Max(0.0, Math.Min(ship.FlownTo, c.EndUT) - Math.Max(ship.From, c.StartUT)));
            List<AuditWait> stood = own.Waits.Where(w => w.LiveUT >= begins - 1.0 && w.LiveUT <= ends && w.Where != WaitWhere.Laps && w.Where != WaitWhere.Landed
                && w.Where != WaitWhere.Docked && w.Where != WaitWhere.FlyingOn).ToList();
            // From one space into the next one: the way itself, which each launch may fly anew.
            List<AuditRow> edges = rows.Where(r => r.Event.Kind == LoopEventKind.Edge && !double.IsNaN(r.LiveUT)).ToList();
            bool anew = false;
            for (int n = 1; n < edges.Count; n++)
            {
                AuditRow a = edges[n - 1], b = edges[n];
                if (a.Event.Entering || !b.Event.Entering || a.Event.Body == b.Event.Body || f.World.ParentOf(a.Event.Body) != f.World.ParentOf(b.Event.Body))
                    continue;
                anew = true;
                double left = LaunchTable.Cuts(f.UnitOf(b.Event.Member), cycle).Sum(c => Math.Max(0.0, Math.Min(b.Event.UT, c.EndUT) - Math.Max(a.Event.UT, c.StartUT)));
                double flown = b.Event.UT - a.Event.UT, now = b.LiveUT - a.LiveUT - stood.Where(w => w.LiveUT >= a.LiveUT && w.LiveUT < b.LiveUT && w.Where != WaitWhere.Edge).Sum(w => w.Seconds);
                Judge(a.Event.Body + " to " + b.Event.Body, now, flown, left, b.Event, a.Event.UT);
            }
            // Laps flown again are a wait too: the recorded time is read twice then.
            double again = own.Waits.Where(w => w.Where == WaitWhere.Laps && w.LiveUT >= begins - 1.0 && w.LiveUT <= ends).Sum(w => Math.Max(0.0, w.Seconds - RecordedStay(ship, w)));
            double whole = ends - begins - stood.Sum(w => w.Seconds) - again;
            if (!anew)
                Judge("the whole flight", whole, ship.FlownTo - ship.From, cut, null, ship.From);

            void Judge(string what, double now, double flown, double left, LoopEvent into, double at)
            {
                double share = flown > 0.0 ? now / flown - 1.0 : 0.0, trimmed = flown - left > 0.0 ? now / (flown - left) - 1.0 : 0.0;
                bool good = Math.Abs(share) <= TimeShare || Math.Abs(trimmed) <= TimeShare;
                // "On top of that a ship that lands comes up to one day of the target later, one that goes on to a moon up to one lap of the moon."
                double more = into == null || !IsPlanet(into.Body) ? 0.0 : Math.Max(f.World.Bodies.RotationPeriod(into.Body),
                    ship.Film.Result.Events.Where(e => e.Body != null && e.UT > into.UT && f.World.ParentOf(e.Body) == into.Body).Select(e => f.World.Bodies.OrbitPeriod(e.Body)).DefaultIfEmpty(0.0).Max());
                bool later = !good && now > flown && now - more <= flown * (1.0 + TimeShare);
                bool tour = into != null && ship.Film.Result.Events.Count(e => e.Kind == LoopEventKind.Edge && !e.Entering && IsPlanet(e.Body)) > 1;
                Say("A7", good ? CheckVerdict.Ok : later || tour ? CheckVerdict.Accepted : CheckVerdict.Fault, launch, ship,
                    what + string.Format(IC, ": {0:F0} s, recorded {1:F0} s{2}", now, flown, left > 1.0 ? string.Format(IC, ", {0:F0} s of it left out", left) : ""),
                    good ? "" : later ? "a day of the target or a lap of its moon later (G7)" : tour ? "past another planet the first clean launch decides (G7)" : "",
                    100.0 * Math.Min(Math.Abs(share), Math.Abs(trimmed)), 100.0 * TimeShare, "%", at);
            }
        }

        private double RecordedStay(Ship ship, AuditWait laps)
        {
            double stay = 0.0;
            foreach ((int m, double from, double to) in ship.Line)
            {
                List<OrbitSegment> all = (f.Committed[m].OrbitSegments ?? new List<OrbitSegment>()).OrderBy(o => o.startUT).ToList();
                int n = all.FindIndex(o => laps.ReplayUT >= o.startUT - 1.0 && laps.ReplayUT <= o.endUT + 1.0 && laps.ReplayUT >= from - 1.0 && laps.ReplayUT <= to + 1.0);
                if (n < 0)
                    continue;
                int a = n;
                while (a > 0 && all[a - 1].bodyName == all[n].bodyName && Math.Abs(all[a - 1].semiMajorAxis / all[n].semiMajorAxis - 1.0) < 0.02)
                    a--;
                stay = Math.Max(stay, Math.Min(to, all[n].endUT) - Math.Max(from, all[a].startUT));
            }
            return stay;
        }

        // ------------------------------------------------------------------ the event table

        private void Tell(int launch, long cycle, Ship ship, List<AuditRow> rows)
        {
            CheckEvent Event(string kind, int member, double ut, string body)
            {
                GhostPlaybackLogic.LoopUnit unit = f.UnitOf(member);
                var e = new CheckEvent
                {
                    Launch = launch, Cycle = cycle, Kind = kind, Body = body, Ship = ship.Said.Head, ShipName = ship.Said.Name, RecordingId = f.Committed[member].RecordingId,
                    VesselPid = f.Committed[member].VesselPersistentId, RecordedUT = ut,
                };
                if (ship.Film.When(cycle, ut, out double first, out double last))
                    (e.LiveUT, e.LastLiveUT) = (first, last);
                else if (ut > unit.SpanEndUT && ut <= unit.MemberEndUT(member, f.Committed[member].EndUT)
                         && GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, cycle, out double recordedTo))
                    // On the predicted ending of the recording, which is drawn at the pace it has and never timed.
                    e.LiveUT = e.LastLiveUT = recordedTo + ut - unit.SpanEndUT;
                report.Events.Add(e);
                return e;
            }
            foreach (AuditRow r in rows)
            {
                CheckEvent e = Event(r.Event.Kind == LoopEventKind.Edge ? (r.Event.Entering ? "Into" : "OutOf") : r.Event.Kind.ToString(), r.Event.Member, r.Event.UT, r.Event.Body);
                e.StationPid = r.Event.StationPid;
                (e.MissMeters, e.CornerDeg, e.SpeedStep, e.SphereFraction) = (r.MissMeters, r.CornerDeg, r.SpeedStep, r.SphereFraction);
                if (!double.IsNaN(r.LiveUT))
                    e.LiveUT = r.LiveUT;
            }
            if (ship.Joined)
                return;
            Event("Start", ship.Line.First(l => ship.Own.Contains(l.Member)).Member, ship.From, ReplayProbe.BodyAt(f.Committed[ship.Line.First(l => ship.Own.Contains(l.Member)).Member], ship.From));
            foreach ((int m, double from, double to) in ship.Line.Where(l => ship.Own.Contains(l.Member)))
            {
                foreach (TrackSection s in (f.Committed[m].TrackSections ?? new List<TrackSection>()).Where(s => s.environment == SegmentEnvironment.ExoPropulsive
                             && s.startUT >= from && s.endUT <= to && s.endUT - s.startUT > 1.0))
                {
                    Event("BurnStart", m, s.startUT, ReplayProbe.BodyAt(f.Committed[m], s.startUT));
                    Event("BurnEnd", m, s.endUT, ReplayProbe.BodyAt(f.Committed[m], s.endUT));
                }
                foreach (BranchPoint p in (f.Tree.BranchPoints ?? new List<BranchPoint>()).Where(p => p.UT >= from - 0.5 && p.UT <= to + 0.5
                             && p.ParentRecordingIds.Contains(f.Committed[m].RecordingId)))
                    Event("Joint" + p.Type, m, Math.Max(from, Math.Min(to, p.UT)), ReplayProbe.BodyAt(f.Committed[m], Math.Min(to, p.UT)));
            }
        }
    }
}
