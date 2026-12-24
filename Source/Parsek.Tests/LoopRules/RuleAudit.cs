using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek.Tests.LoopRules
{
    internal enum LoopEventKind { Liftoff, Undock, Edge, Dock, Landing, End }

    /// <summary>A place the recorded flight touches, which every launch has to touch again.</summary>
    internal sealed class LoopEvent
    {
        internal LoopEventKind Kind;
        internal double UT;
        internal int Member;
        /// <summary>The body it happens at; for an edge the one whose sphere is entered or left.</summary>
        internal string Body;
        /// <summary>An edge only: into <see cref="Body"/>'s sphere, or out of it.</summary>
        internal bool Entering;
        internal double Lat, Lon, Alt;
        internal uint StationPid;
        internal string StationGuid;
        /// <summary>How far the ship stood from the station when recorded: its port, not its centre.</summary>
        internal double StationDistance;

        internal string Name => Kind == LoopEventKind.Edge ? (Entering ? "into " : "out of ") + Body
            : Kind == LoopEventKind.Dock || Kind == LoopEventKind.Undock ? Kind + " " + StationPid.ToString(CultureInfo.InvariantCulture)
            : Kind + " " + Body;
    }

    /// <summary>One event of one launch.</summary>
    internal sealed class AuditRow
    {
        internal long Launch;
        internal LoopEvent Event;
        internal double LiveUT = double.NaN;
        /// <summary>From the ground, port or orbit it belongs to; at an edge the step the ship makes there beyond its
        /// own speed.</summary>
        internal double MissMeters = double.NaN;
        /// <summary>An edge only: <see cref="MissMeters"/> in radii of the sphere, the turn of the ship's way there
        /// (seen from the body whose sphere it is), and its change of speed.</summary>
        internal double SphereFraction = double.NaN, CornerDeg = double.NaN, SpeedStep = double.NaN;
        /// <summary>Why it was not measured, or null.</summary>
        internal string Reason;
    }

    internal enum WaitWhere { Ground, Docked, Orbit, Edge, Elsewhere }

    internal struct AuditWait
    {
        internal long Launch;
        internal double LiveUT, Seconds, ReplayUT;
        internal string Body;
        internal WaitWhere Where;
    }

    /// <summary>What one launch did as a whole.</summary>
    internal sealed class AuditLaunch
    {
        internal long Cycle;
        internal double LaunchUT, EndUT;
        internal List<AuditWait> Waits = new List<AuditWait>();
        /// <summary>The largest step between two instants of the flight, beyond the ship's own speed, away from the
        /// edges, and where.</summary>
        internal double WorstJumpMeters;
        internal double WorstJumpUT = double.NaN;
        /// <summary>Recorded parts no copy showed (from, to), whole laps left out not counted.</summary>
        internal List<(double From, double To)> Missing = new List<(double, double)>();
        /// <summary>The recorded time ran backwards.</summary>
        internal bool OutOfOrder;
        internal string Reason;
    }

    internal sealed class AuditResult
    {
        internal List<LoopEvent> Events = new List<LoopEvent>();
        internal List<AuditRow> Rows = new List<AuditRow>();
        internal List<AuditLaunch> Launches = new List<AuditLaunch>();

        internal IEnumerable<AuditRow> Of(LoopEventKind kind) => Rows.Where(r => r.Event.Kind == kind);
        /// <summary>The worst miss of a kind; NaN rows (not measured) make it NaN, so nothing passes unmeasured.</summary>
        internal double Worst(LoopEventKind kind)
        {
            double w = 0.0;
            foreach (AuditRow r in Of(kind))
                w = double.IsNaN(r.MissMeters) || double.IsNaN(w) ? double.NaN : Math.Max(w, r.MissMeters);
            return w;
        }
        internal double WorstCorner => Of(LoopEventKind.Edge).Select(r => r.CornerDeg).DefaultIfEmpty(0.0).Max();
        internal double WorstEdgeFraction => Of(LoopEventKind.Edge).Select(r => r.SphereFraction).DefaultIfEmpty(0.0).Max();
        internal double WorstJump => Launches.Select(l => l.WorstJumpMeters).DefaultIfEmpty(0.0).Max();
        internal double LongestWait(WaitWhere where) => Launches.SelectMany(l => l.Waits).Where(w => w.Where == where)
            .Select(w => w.Seconds).DefaultIfEmpty(0.0).Max();
        internal double LongestSpacing => Launches.Zip(Launches.Skip(1), (a, b) => b.LaunchUT - a.LaunchUT).DefaultIfEmpty(0.0).Max();

        internal string Table()
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            foreach (AuditLaunch l in Launches)
            {
                sb.AppendLine(string.Format(ic, "launch {0} at {1:F1} to {2:F1} jump={3:F1} m at {4:F1}{5}{6}{7}", l.Cycle, l.LaunchUT, l.EndUT,
                    l.WorstJumpMeters, l.WorstJumpUT, l.Missing.Count > 0 ? " MISSING " + string.Join(" ", l.Missing.Select(m =>
                        string.Format(ic, "[{0:F1}..{1:F1}]", m.From, m.To))) : "", l.OutOfOrder ? " OUT OF ORDER" : "",
                    l.Reason != null ? " " + l.Reason : ""));
                foreach (AuditWait w in l.Waits)
                    sb.AppendLine(string.Format(ic, "    waits {0:F1} s {1} {2} at {3:F1} (recorded {4:F1})", w.Seconds, w.Where, w.Body, w.LiveUT, w.ReplayUT));
                foreach (AuditRow r in Rows.Where(r => r.Launch == l.Cycle))
                    sb.AppendLine(string.Format(ic, "    {0,-22} recorded {1:F1} live {2:F1} miss={3:F1} m{4}{5}", r.Event.Name, r.Event.UT, r.LiveUT,
                        r.MissMeters, r.Event.Kind == LoopEventKind.Edge ? string.Format(ic, " ({0:F4} spheres) corner={1:F2} deg dv={2:F1} m/s",
                            r.SphereFraction, r.CornerDeg, r.SpeedStep) : "", r.Reason != null ? " " + r.Reason : ""));
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Holds a loop unit to the recorded flight: reads the recording's own events, plays <c>launches</c> launches through
    /// <see cref="ReplayProbe"/> and measures each event again. It knows no timing rule of the product and asks it
    /// nothing but where the ghosts are.
    ///
    /// <para>The ship of a mission is one line of recordings (<see cref="ShipLine"/>, by the product's own through-line);
    /// boosters, dropped stages and the station's own pieces are not measured here.</para>
    /// </summary>
    internal static class RuleAudit
    {
        /// <summary>Two instants closer than this are one step of the flight.</summary>
        private const double StepSeconds = 0.05;
        private const int GridPerLaunch = 240;
        private const double WaitFloorSeconds = 1.0;

        internal static AuditResult Run(LoopFlight flight, int launches = 5)
            => new Runner(flight).Run(launches);

        // ------------------------------------------------------------------ the ship and its events

        /// <summary>The recordings the mission's ship flies in order, as committed indices with their drawn windows: the
        /// product's through-line that holds the first drawn recording of an own ship.</summary>
        internal static List<(int Member, double From, double To)> ShipLine(LoopFlight f)
        {
            var byId = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int i in f.Unit.MemberIndices)
                byId[f.Committed[i].RecordingId] = i;
            MissionStructure structure = MissionStructureBuilder.Build(f.Tree);
            var best = new List<(int, double, double)>();
            foreach (MissionThroughLine line in MissionThroughLineBuilder.Build(structure).ByHeadId.Values
                         .OrderBy(l => l.StartUT).ThenBy(l => l.HeadLegId, StringComparer.Ordinal))
            {
                var on = new List<(int, double, double)>();
                foreach (string id in line.MemberLegIds)
                    if (byId.TryGetValue(id, out int i))
                        on.Add((i, f.Unit.MemberStartUT(i, f.Committed[i].StartUT), f.Unit.MemberEndUT(i, f.Committed[i].EndUT)));
                double Length(List<(int, double From, double To)> l) => l.Sum(m => m.To - m.From);
                if (Length(on) > Length(best) + 1.0)
                    best = on;
            }
            return best;
        }

        internal static List<LoopEvent> ReadEvents(LoopFlight f)
        {
            List<(int Member, double From, double To)> line = ShipLine(f);
            var events = new List<LoopEvent>();
            if (line.Count == 0)
                return events;
            var probe = new ReplayProbe(f);
            MissionTrip trip = f.Trip();
            string body = null;
            bool? ground = null;
            foreach ((int m, double from, double to) in line)
            {
                Recording rec = f.Committed[m];
                foreach (double ut in Instants(rec, from, to))
                {
                    string b = ReplayProbe.BodyAt(rec, ut);
                    if (b == null)
                        continue;
                    if (body != null && b != body)
                    {
                        bool entering = f.World.ParentOf(b) == body;
                        events.Add(new LoopEvent { Kind = LoopEventKind.Edge, UT = EdgeUT(rec, ut, b), Member = m, Body = entering ? b : body, Entering = entering });
                    }
                    body = b;
                    bool? g = OnGround(rec, ut);
                    if (g == null)
                        continue;
                    if (ground.HasValue && ground != g && TryGroundPoint(rec, ut, out TrajectoryPoint p))
                        events.Add(new LoopEvent
                        {
                            Kind = g.Value ? LoopEventKind.Landing : LoopEventKind.Liftoff, UT = p.ut, Member = m, Body = p.bodyName,
                            Lat = p.latitude, Lon = p.longitude, Alt = p.altitude,
                        });
                    ground = g;
                }
            }
            if (trip != null)
            {
                if (trip.StartStation != null && !double.IsNaN(trip.StartUndockUT))
                    AddStation(f, probe, line, events, LoopEventKind.Undock, trip.StartUndockUT, trip.StartStationPid, trip.StartStationGuid);
                foreach (MissionTripStop stop in trip.Stops)
                    AddStation(f, probe, line, events, LoopEventKind.Dock, stop.DockUT, stop.StationPid, stop.StationGuid);
            }
            var last = line[line.Count - 1];
            events.Add(new LoopEvent { Kind = LoopEventKind.End, UT = last.To, Member = last.Member, Body = ReplayProbe.BodyAt(f.Committed[last.Member], last.To) });
            return events.OrderBy(e => e.UT).ToList();
        }

        private static IEnumerable<double> Instants(Recording rec, double from, double to)
        {
            var uts = new SortedSet<double> { from, to };
            foreach (TrackSection s in rec.TrackSections ?? new List<TrackSection>())
                foreach (double ut in new[] { s.startUT, 0.5 * (s.startUT + s.endUT), s.endUT })
                    uts.Add(ut);
            foreach (OrbitSegment s in rec.OrbitSegments ?? new List<OrbitSegment>())
                foreach (double ut in new[] { s.startUT + 1e-3, 0.5 * (s.startUT + s.endUT), s.endUT - 1e-3 })
                    uts.Add(ut);
            return uts.Where(ut => ut >= from && ut <= to);
        }

        // The recorded instant the ship is first in the new sphere: its first orbit or sample there.
        private static double EdgeUT(Recording rec, double seenUT, string body)
        {
            double ut = seenUT;
            foreach (OrbitSegment s in rec.OrbitSegments ?? new List<OrbitSegment>())
                if (s.bodyName == body && seenUT >= s.startUT - 1.0 && seenUT <= s.endUT + 1.0)
                    ut = Math.Min(ut, s.startUT);
            return ut;
        }

        private static bool? OnGround(Recording rec, double ut)
        {
            int s = rec.TrackSections == null ? -1 : TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut);
            if (s < 0)
                return null;
            SegmentEnvironment e = rec.TrackSections[s].environment;
            return e == SegmentEnvironment.SurfaceMobile || e == SegmentEnvironment.SurfaceStationary;
        }

        private static bool TryGroundPoint(Recording rec, double ut, out TrajectoryPoint p)
        {
            p = default(TrajectoryPoint);
            int s = TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut);
            TrackSection sec = rec.TrackSections[s];
            List<TrajectoryPoint> frames = sec.referenceFrame == ReferenceFrame.Relative ? sec.bodyFixedFrames : sec.frames;
            if (frames == null || frames.Count == 0 || sec.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                return false;
            p = frames.OrderBy(x => Math.Abs(x.ut - ut)).First();
            return true;
        }

        private static void AddStation(LoopFlight f, ReplayProbe probe, List<(int Member, double From, double To)> line,
            List<LoopEvent> events, LoopEventKind kind, double ut, uint pid, string guid)
        {
            // The ship itself, a moment before it docks or after it undocks.
            double at = kind == LoopEventKind.Dock ? ut - StepSeconds : ut + StepSeconds;
            int m = line.FindIndex(l => at >= l.From && at <= l.To);
            if (m < 0)
                return;
            events.Add(new LoopEvent
            {
                Kind = kind, UT = ut, Member = line[m].Member, StationPid = pid, StationGuid = guid,
                Body = ReplayProbe.BodyAt(f.Committed[line[m].Member], at),
                StationDistance = RecordedStationDistance(f, probe, line[m].Member, at, pid),
            });
        }

        // Between the ship and the station as both were recorded: by the ship's offset from it, or by their two places.
        private static double RecordedStationDistance(LoopFlight f, ReplayProbe probe, int ship, double ut, uint pid)
        {
            Recording rec = f.Committed[ship];
            int s = TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut);
            if (s >= 0 && rec.TrackSections[s].referenceFrame == ReferenceFrame.Relative
                && f.Committed.Any(r => r.RecordingId == rec.TrackSections[s].anchorRecordingId && r.VesselPersistentId == pid)
                && ParsekFlightGhostPositioner.TrySelectRelativeOffset(rec.TrackSections[s].frames, ut, out double x, out double y, out double z))
                return Math.Sqrt(x * x + y * y + z * z);
            for (int i = 0; i < f.Committed.Count; i++)
                if (f.Committed[i].VesselPersistentId == pid && f.Tree.Recordings.ContainsKey(f.Committed[i].RecordingId)
                    && ut >= f.Committed[i].StartUT && ut <= f.Committed[i].EndUT
                    && probe.Recorded(i, ut, out ProbeGhost station) && probe.Recorded(ship, ut, out ProbeGhost own))
                    return (own.Pos - station.Pos).magnitude;
            return double.NaN;
        }

        // ------------------------------------------------------------------ the launches

        private struct Shown
        {
            internal double Live;
            internal bool Any;
            internal int Member;
            internal double ReplayUT;
            internal double Offset => Live - ReplayUT;
        }

        private sealed class Runner
        {
            private readonly LoopFlight f;
            private readonly ReplayProbe probe;
            private readonly List<(int Member, double From, double To)> line;
            private readonly Dictionary<int, int> place = new Dictionary<int, int>();
            private readonly List<ProbeGhost> scratch = new List<ProbeGhost>();

            internal Runner(LoopFlight flight)
            {
                f = flight;
                probe = new ReplayProbe(flight);
                line = ShipLine(flight);
                for (int i = 0; i < line.Count; i++)
                    place[line[i].Member] = i;
            }

            internal AuditResult Run(int launches)
            {
                var result = new AuditResult { Events = ReadEvents(f) };
                List<(long Cycle, double UT)> at = LaunchTimes(f.Unit, launches + 1);
                for (int k = 0; k < at.Count && k < launches; k++)
                    Launch(result, at[k].Cycle, at[k].UT, k + 1 < at.Count ? at[k + 1].UT : at[k].UT + f.Unit.CadenceSeconds);
                return result;
            }

            // The ship of one launch at a live time: the last recording of the line that is drawn.
            private bool Ship(long cycle, double live, out ProbeGhost ghost)
            {
                ghost = default(ProbeGhost);
                bool any = false;
                foreach ((int m, _, _) in line)
                {
                    scratch.Clear();
                    probe.Member(m, live, scratch);
                    foreach (ProbeGhost g in scratch)
                        if (g.Reason == ReplayProbe.Overlapping || g.Cycle == cycle)
                        {
                            if (any && !(place[g.Member] >= place[ghost.Member]))
                                continue;
                            ghost = g;
                            any = true;
                        }
                }
                return any;
            }

            private Shown At(long cycle, double live)
            {
                var s = new Shown { Live = live, Any = Ship(cycle, live, out ProbeGhost g) };
                s.Member = s.Any ? g.Member : -1;
                s.ReplayUT = g.ReplayUT;
                return s;
            }

            private void Launch(AuditResult result, long cycle, double launchUT, double nextUT)
            {
                var launch = new AuditLaunch { Cycle = cycle, LaunchUT = launchUT };
                result.Launches.Add(launch);
                if (GhostPlaybackLogic.UnitMemberOverlaps(f.Unit))
                {
                    launch.Reason = ReplayProbe.Overlapping;
                    foreach (LoopEvent e in result.Events)
                        result.Rows.Add(new AuditRow { Launch = cycle, Event = e, Reason = launch.Reason });
                    return;
                }
                // An early next copy lifts off up to one turn of the launch body before its slot.
                double from = launchUT - (f.Unit.LaunchHoldEngaged ? f.Unit.LaunchBodyRotationPeriodSeconds + 1.0 : 1.0);
                double to = nextUT + (f.Unit.LaunchHoldEngaged ? f.Unit.LaunchBodyRotationPeriodSeconds : 0.0) - 1e-3;
                List<Shown> track = Track(cycle, from, to);
                if (!track.Any(s => s.Any))
                {
                    launch.Reason = "the launch shows no ship";
                    foreach (LoopEvent e in result.Events)
                        result.Rows.Add(new AuditRow { Launch = cycle, Event = e, Reason = launch.Reason });
                    return;
                }
                launch.LaunchUT = track.First(s => s.Any).Live;
                launch.EndUT = track.Last(s => s.Any).Live;
                ReadTrack(result.Events, launch, track);
                foreach (LoopEvent e in result.Events)
                    result.Rows.Add(Measure(cycle, e, track));
                WorstJump(result.Events, launch, track);
            }

            // Live times with what is shown at each, dense wherever the recorded time stops running evenly with the live
            // one: between two neighbours it runs evenly, stands still, or the step itself is there.
            private List<Shown> Track(long cycle, double from, double to)
            {
                var track = new List<Shown> { At(cycle, from) };
                double flight = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
                var grid = new SortedSet<double>();
                for (int n = 1; n <= GridPerLaunch; n++)
                {
                    grid.Add(from + (to - from) * n / GridPerLaunch);
                    // A launch that waits long for the next one is over in a fraction of the time between them.
                    if (from + 1.5 * flight * n / GridPerLaunch < to)
                        grid.Add(from + 1.5 * flight * n / GridPerLaunch);
                }
                foreach (double live in grid)
                    Refine(cycle, track, track[track.Count - 1], At(cycle, live));
                return track;
            }

            private void Refine(long cycle, List<Shown> track, Shown a, Shown b)
            {
                if (!Even(a, b) && b.Live - a.Live > StepSeconds)
                {
                    Shown mid = At(cycle, 0.5 * (a.Live + b.Live));
                    if (!(a.Any && b.Any && mid.Any && a.Member == b.Member && mid.Member == a.Member && b.Live - a.Live < 30.0
                          && Math.Abs(mid.ReplayUT - 0.5 * (a.ReplayUT + b.ReplayUT)) < 1e-4 && Math.Abs(a.Offset - b.Offset) < 5.0))
                    {
                        Refine(cycle, track, a, mid);
                        Refine(cycle, track, track[track.Count - 1], b);
                        return;
                    }
                }
                track.Add(b);
            }

            // Hidden both times, running evenly, or standing still. A change of recording is looked for all the same:
            // the seam between two is a place of its own.
            private static bool Even(Shown a, Shown b)
                => !a.Any && !b.Any
                    || a.Any && b.Any && a.Member == b.Member
                        && (Math.Abs(a.Offset - b.Offset) < 2e-3 || Math.Abs(a.ReplayUT - b.ReplayUT) < 1e-6);

            private void ReadTrack(List<LoopEvent> events, AuditLaunch launch, List<Shown> track)
            {
                double reached = line[0].From;
                double waitFrom = double.NaN;
                for (int n = 0; n < track.Count; n++)
                {
                    Shown s = track[n];
                    if (!s.Any)
                        continue;
                    // Running on evenly from the last place shows everything between the two.
                    bool even = n > 0 && track[n - 1].Any && Math.Abs(track[n - 1].Offset - s.Offset) < 1.0;
                    if (!even && s.ReplayUT > reached + 1.0 && !Cut(launch.Cycle, reached, s.ReplayUT))
                        launch.Missing.Add((reached, s.ReplayUT));
                    reached = Math.Max(reached, s.ReplayUT);
                    // Going round a parking orbit once more reads its recorded lap again; nothing else goes back.
                    if (n > 0 && track[n - 1].Any && s.ReplayUT < track[n - 1].ReplayUT - 1.0 && !OnOrbit(s))
                        launch.OutOfOrder = true;
                    bool still = n > 0 && track[n - 1].Any && Math.Abs(s.ReplayUT - track[n - 1].ReplayUT) < 1e-6;
                    if (still && double.IsNaN(waitFrom))
                        waitFrom = track[n - 1].Live;
                    if (!still && !double.IsNaN(waitFrom))
                    {
                        AddWait(events, launch, waitFrom, track[n - 1]);
                        waitFrom = double.NaN;
                    }
                }
                double end = line[line.Count - 1].To;
                if (end > reached + 1.0 && !Cut(launch.Cycle, reached, end))
                    launch.Missing.Add((reached, end));
            }

            private void AddWait(List<LoopEvent> events, AuditLaunch launch, double from, Shown last)
            {
                double seconds = last.Live - from;
                if (seconds < WaitFloorSeconds)
                    return;
                Recording rec = f.Committed[last.Member];
                WaitWhere where = events.Any(e => e.Kind == LoopEventKind.Edge && Math.Abs(e.UT - last.ReplayUT) < 120.0) ? WaitWhere.Edge
                    : OnGround(rec, last.ReplayUT) == true ? WaitWhere.Ground
                    : events.Any(e => (e.Kind == LoopEventKind.Dock && last.ReplayUT >= e.UT - 1.0) && last.ReplayUT <= e.UT + 30.0) ? WaitWhere.Docked
                    : OnOrbit(last) ? WaitWhere.Orbit : WaitWhere.Elsewhere;
                launch.Waits.Add(new AuditWait
                {
                    Launch = launch.Cycle, LiveUT = from, Seconds = seconds, ReplayUT = last.ReplayUT,
                    Body = ReplayProbe.BodyAt(rec, last.ReplayUT), Where = where,
                });
            }

            private bool OnOrbit(Shown s)
                => f.Committed[s.Member].OrbitSegments != null && f.Committed[s.Member].OrbitSegments
                    .Any(o => s.ReplayUT >= o.startUT - 1.0 && s.ReplayUT <= o.endUT + 1.0);

            // Whole laps the launch leaves out: the unit's own cuts, or the launch's.
            private bool Cut(long cycle, double from, double to)
            {
                IEnumerable<GhostPlaybackLogic.LoopCut> cuts = f.Unit.LoiterCuts ?? new List<GhostPlaybackLogic.LoopCut>();
                if (f.Unit.RelaunchSchedule != null
                    && f.Unit.RelaunchSchedule.TryGetLaunchTiming(cycle, out LaunchTimingEntry own) && own.Cuts != null)
                    cuts = own.Cuts; // the unit's own among them
                double left = to - from;
                foreach (GhostPlaybackLogic.LoopCut c in cuts)
                    left -= Math.Max(0.0, Math.Min(to, c.EndUT) - Math.Max(from, c.StartUT));
                return left < 1.0;
            }

            // The live times this launch shows a recorded instant at: the last one before the ship goes on, the first one it
            // is there. NaN when it never is.
            private bool WhenShown(List<Shown> track, double ut, int member, out double first, out double last)
            {
                first = last = double.NaN;
                for (int n = 1; n < track.Count; n++)
                {
                    Shown a = track[n - 1], b = track[n];
                    if (!a.Any || !b.Any || a.Member != b.Member || ut < a.ReplayUT - StepSeconds || ut > b.ReplayUT + StepSeconds)
                        continue;
                    double span = b.ReplayUT - a.ReplayUT;
                    double live = span < 1e-9 ? a.Live : a.Live + (ut - a.ReplayUT) / span * (b.Live - a.Live);
                    if (double.IsNaN(first))
                        first = live;
                    last = span < 1e-9 ? b.Live : live;
                }
                return !double.IsNaN(first);
            }

            private AuditRow Measure(long cycle, LoopEvent e, List<Shown> track)
            {
                var row = new AuditRow { Launch = cycle, Event = e };
                if (e.Kind == LoopEventKind.Edge)
                {
                    Edge(cycle, e, track, row);
                    return row;
                }
                double ut = e.Kind == LoopEventKind.Dock || e.Kind == LoopEventKind.End ? e.UT - StepSeconds
                    : e.Kind == LoopEventKind.Undock ? e.UT + StepSeconds : e.UT;
                if (!WhenShown(track, ut, e.Member, out double first, out double last))
                {
                    row.Reason = "never shown";
                    return row;
                }
                row.LiveUT = e.Kind == LoopEventKind.Dock || e.Kind == LoopEventKind.Landing || e.Kind == LoopEventKind.End ? first : last;
                if (!Ship(cycle, row.LiveUT, out ProbeGhost g) || !g.Placed)
                {
                    row.Reason = g.Reason ?? "hidden";
                    return row;
                }
                switch (e.Kind)
                {
                    case LoopEventKind.Liftoff:
                    case LoopEventKind.Landing:
                        row.MissMeters = (g.Pos - f.World.SurfacePos(e.Body, e.Lat, e.Lon, e.Alt, row.LiveUT)).magnitude;
                        break;
                    case LoopEventKind.Dock:
                    case LoopEventKind.Undock:
                        if (!f.World.TryFindStation(e.StationPid, e.StationGuid, out uint pid))
                            row.Reason = "the station is gone";
                        else if (double.IsNaN(e.StationDistance))
                            row.Reason = "the recording has no place beside the station";
                        else
                            row.MissMeters = Math.Abs((g.Pos - f.World.StationPos(pid, row.LiveUT)).magnitude - e.StationDistance);
                        break;
                    default:
                        row.MissMeters = 0.0; // the end has no place of its own but the one before it
                        break;
                }
                return row;
            }

            // From the last instant in the old sphere, waited out, to the first one in the new.
            private void Edge(long cycle, LoopEvent e, List<Shown> track, AuditRow row)
            {
                int n = track.FindIndex(s => s.Any && s.ReplayUT >= e.UT);
                while (n >= 0 && n < track.Count && !(track[n].Any && ReplayProbe.BodyAt(f.Committed[track[n].Member], track[n].ReplayUT + 1e-3) != null
                                                      && track[n].ReplayUT >= e.UT))
                    n++;
                if (n < 1 || n >= track.Count)
                {
                    row.Reason = "never shown";
                    return;
                }
                double lo = track[n - 1].Live, hi = track[n].Live;
                while (hi - lo > 1e-3)
                {
                    double mid = 0.5 * (lo + hi);
                    Shown s = At(cycle, mid);
                    if (s.Any && s.ReplayUT >= e.UT) hi = mid; else lo = mid;
                }
                row.LiveUT = hi;
                const double D = 0.5;
                // A ship waiting at the edge rides with the body, so its way in is the one before the wait and its way on
                // the one after it, and the step is what lies between the two in the body's own frame.
                double fliesIn = StillUntil(track, lo, -1), fliesOut = StillUntil(track, hi, +1);
                if (!Vel(cycle, fliesIn - 2 * D, fliesIn - 0.01, e.Body, out Vector3d p0, out Vector3d v0, out string why)
                    || !Vel(cycle, fliesOut + 0.01, fliesOut + 2 * D, e.Body, out Vector3d p1, out Vector3d v1, out why))
                {
                    row.Reason = why;
                    return;
                }
                const double Middle = D + 0.005;
                row.MissMeters = (p1 - v1 * Middle - (p0 + v0 * Middle)).magnitude;
                row.SphereFraction = row.MissMeters / f.World.Row(e.Body).Soi;
                row.CornerDeg = Vector3d.Angle(v0, v1);
                row.SpeedStep = Math.Abs(v0.magnitude - v1.magnitude);
            }

            // The far end of the wait that touches a live time, or that time itself.
            private static double StillUntil(List<Shown> track, double live, int way)
            {
                int n = way < 0 ? track.FindLastIndex(s => s.Live <= live + 1e-6) : track.FindIndex(s => s.Live >= live - 1e-6);
                while (n >= 0 && n < track.Count && !track[n].Any)
                    n += way;
                int from = n;
                while (n + way >= 0 && n + way < track.Count && n >= 0 && track[n + way].Any
                       && Math.Abs(track[n + way].ReplayUT - track[from].ReplayUT) < 1e-6)
                    n += way;
                return n == from ? live : track[n].Live;
            }

            // The middle place and the speed between two live times, seen from a body.
            private bool Vel(long cycle, double from, double to, string body, out Vector3d at, out Vector3d v, out string why)
            {
                at = v = Vector3d.zero;
                why = null;
                bool a = Ship(cycle, from, out ProbeGhost g0) && g0.Placed, b = Ship(cycle, to, out ProbeGhost g1) && g1.Placed;
                if (!a || !b)
                {
                    why = (a ? g1.Reason : g0.Reason) ?? "hidden beside the edge";
                    return false;
                }
                Vector3d r0 = g0.Pos - f.World.BodyPos(body, from), r1 = g1.Pos - f.World.BodyPos(body, to);
                at = (r0 + r1) * 0.5;
                v = (r1 - r0) / (to - from);
                return true;
            }

            // Every change in the track and the middle of every even stretch, looked at with its own speed before and after.
            private void WorstJump(List<LoopEvent> events, AuditLaunch launch, List<Shown> track)
            {
                for (int n = 1; n < track.Count; n++)
                {
                    Shown a = track[n - 1], b = track[n];
                    if (!a.Any || !b.Any || Even(a, b) || b.Live - a.Live > StepSeconds * 2.0
                        || events.Any(e => e.Kind == LoopEventKind.Edge && e.UT >= a.ReplayUT - 1.0 && e.UT <= b.ReplayUT + 1.0))
                        continue;
                    double jump = Step(launch.Cycle, a.Live, b.Live);
                    if (double.IsNaN(jump) || !(jump > launch.WorstJumpMeters))
                        continue;
                    launch.WorstJumpMeters = jump;
                    launch.WorstJumpUT = b.Live;
                }
            }

            private double Step(long cycle, double from, double to)
            {
                const double D = 0.2;
                if (!Ship(cycle, from - D, out ProbeGhost g0) || !Ship(cycle, from, out ProbeGhost g1) || !Ship(cycle, to, out ProbeGhost g2)
                    || !Ship(cycle, to + D, out ProbeGhost g3) || !g0.Placed || !g1.Placed || !g2.Placed || !g3.Placed)
                    return double.NaN;
                Vector3d before = (g1.Pos - g0.Pos) / D, after = (g3.Pos - g2.Pos) / D;
                return Math.Min((g2.Pos - g1.Pos - before * (to - from)).magnitude, (g2.Pos - g1.Pos - after * (to - from)).magnitude);
            }
        }

        /// <summary>The first <paramref name="count"/> launches of a unit: the launch schedule's, else one per cadence.</summary>
        internal static List<(long Cycle, double UT)> LaunchTimes(GhostPlaybackLogic.LoopUnit unit, int count)
        {
            var at = new List<(long, double)>();
            if (unit.RelaunchSchedule == null)
            {
                for (long k = 0; k < count; k++)
                    at.Add((k, unit.LaunchUTForCycle(k)));
                return at;
            }
            double ut = unit.RelaunchSchedule.FirstLaunchUT;
            while (at.Count < count && !double.IsNaN(ut) && !double.IsInfinity(ut)
                && unit.RelaunchSchedule.TryResolveActiveLaunch(ut + 1e-3, out double launchUT, out long cycle))
            {
                at.Add((cycle, launchUT));
                double next = unit.RelaunchSchedule.NextLaunchAfter(launchUT + 1.0);
                if (!(next > launchUT + 1.0))
                    break;
                ut = next;
            }
            return at;
        }
    }
}
