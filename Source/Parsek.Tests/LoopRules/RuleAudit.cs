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
        internal bool OnGround;
        internal uint StationPid;
        internal string StationGuid;
        /// <summary>How far the ship stood from the station when recorded, port to port; 0 when only the dock itself is
        /// known.</summary>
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
        /// <summary>How much of the way to it the launch never shows.</summary>
        internal double ShortSeconds;
        /// <summary>Why it was not measured, or null.</summary>
        internal string Reason;
    }

    /// <summary>Where a ship waits. Circling: its recorded time stands still while it goes round the orbit. Laps: the turns it
    /// flies of one orbit, recorded or added. Landed: from a landing to the next liftoff.
    /// FlyingOn: the recorded time stands before an edge and the ship flies its orbit on meanwhile.</summary>
    internal enum WaitWhere { Ground, Docked, Orbit, Edge, FlyingOn, Circling, Elsewhere, Laps, Landed }

    internal struct AuditWait
    {
        internal long Launch;
        internal double LiveUT, Seconds, ReplayUT;
        internal string Body;
        internal WaitWhere Where;
        /// <summary>At an edge: of the body the ship is leaving, not of the one it comes to.</summary>
        internal bool Leaving;
        /// <summary>At an edge: whose it is.</summary>
        internal string EdgeBody;
        /// <summary>Laps only: how long one takes.</summary>
        internal double LapSeconds;
        /// <summary>The orbit lies in the plane its body turns in.</summary>
        internal bool Level;
    }

    /// <summary>What one launch did as a whole.</summary>
    internal sealed class AuditLaunch
    {
        internal long Cycle;
        internal double LaunchUT, EndUT;
        internal List<AuditWait> Waits = new List<AuditWait>();
        /// <summary>The largest step between two instants of the flight, beyond the ship's own speed and a step the
        /// recording has there, away from the edges, and where.</summary>
        internal double WorstJumpMeters;
        internal double WorstJumpUT = double.NaN, WorstJumpReplayUT = double.NaN;
        /// <summary>Steps with no place on one side of them: how far the ship goes there is not known.</summary>
        internal int StepsNotMeasured;
        /// <summary>Every such step over <see cref="Situations.JumpMeters"/>.</summary>
        internal readonly List<(double Meters, double LiveUT, double ReplayUT)> Jumps = new List<(double, double, double)>();
        /// <summary>Recorded parts no copy showed (from, to), whole laps left out not counted.</summary>
        internal List<(double From, double To)> Missing = new List<(double, double)>();
        /// <summary>Recorded parts the launch comes to but has no place for, so the ship is not seen there.</summary>
        internal List<(double From, double To, string Why)> Unplaced = new List<(double, double, string)>();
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
                sb.AppendLine(string.Format(ic, "launch {0} at {1:F1} to {2:F1} jump={3:F1} m at {4:F1} (recorded {8:F1}){5}{6}{7}", l.Cycle, l.LaunchUT, l.EndUT,
                    l.WorstJumpMeters, l.WorstJumpUT, l.Missing.Count > 0 ? " MISSING " + string.Join(" ", l.Missing.Select(m =>
                        string.Format(ic, "[{0:F1}..{1:F1}]", m.From, m.To))) : "", (l.Unplaced.Count > 0 ? " UNPLACED " + string.Join(" ", l.Unplaced.Select(m => string.Format(ic, "[{0:F1}..{1:F1}] {2}", m.From, m.To, m.Why))) : "")
                        + (l.OutOfOrder ? " OUT OF ORDER" : ""),
                    l.Reason != null ? " " + l.Reason : "", l.WorstJumpReplayUT));
                foreach (AuditWait w in l.Waits)
                    sb.AppendLine(string.Format(ic, "    waits {0:F1} s {1} {2} at {3:F1} (recorded {4:F1})", w.Seconds, w.Where, w.Body, w.LiveUT, w.ReplayUT));
                foreach (AuditRow r in Rows.Where(r => r.Launch == l.Cycle))
                    sb.AppendLine(string.Format(ic, "    {0,-22} recorded {1:F1} live {2:F1} miss={3:F1} m{4}{5}", r.Event.Name, r.Event.UT, r.LiveUT,
                        r.MissMeters, r.Event.Kind == LoopEventKind.Edge ? string.Format(ic, " ({0:F4} spheres) corner={1:F2} deg dv={2:F1} m/s",
                            r.SphereFraction, r.CornerDeg, r.SpeedStep) : r.ShortSeconds > 0.0 ? string.Format(ic, " {0:F1} s before it", r.ShortSeconds) : "", r.Reason != null ? " " + r.Reason : ""));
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

        /// <summary>The dock that the undock at <paramref name="undock"/> ends, or -1. Two ships that undock on the ground hop,
        /// so a liftoff can stand between the two at the undock itself.</summary>
        internal static int DockBefore(IReadOnlyList<LoopEvent> events, int undock)
        {
            int k = undock - 1;
            while (k >= 0 && (events[k].Kind == LoopEventKind.Liftoff || events[k].Kind == LoopEventKind.Landing)
                   && events[undock].UT - events[k].UT < WaitFloorSeconds)
                k--;
            return k >= 0 && events[k].Kind == LoopEventKind.Dock ? k : -1;
        }

        /// <summary>Plays the first launches, or the first ones after <paramref name="afterUT"/>.</summary>
        internal static AuditResult Run(LoopFlight flight, int launches = 5, double afterUT = double.NegativeInfinity)
            => new Runner(flight).Run(launches, afterUT);

        /// <summary>The first launches, and a way to ask where their ship is and when it comes to a recorded time.</summary>
        internal static Film Play(LoopFlight flight, int launches) => new Film(flight, launches);

        /// <summary>Launches played once, to be looked at again.</summary>
        internal sealed class Film
        {
            private readonly Runner runner;
            private readonly Dictionary<long, List<Shown>> tracks = new Dictionary<long, List<Shown>>();

            internal readonly AuditResult Result;

            internal Film(LoopFlight flight, int launches)
            {
                runner = new Runner(flight) { Tracks = tracks };
                Result = runner.Run(launches, double.NegativeInfinity);
            }

            /// <summary>Where the ship of a launch is at a live time; false when it is not drawn or has no place.</summary>
            internal bool Where(long cycle, double live, out ProbeGhost ghost) => runner.Ship(cycle, live, out ghost) && ghost.Placed;

            /// <summary>When a launch is first at a recorded time, and when it goes on from it for good.</summary>
            internal bool When(long cycle, double recorded, out double first, out double last)
                => runner.When(tracks[cycle], recorded, out first, out last);
        }

        // ------------------------------------------------------------------ the ship and its events

        /// <summary>The recordings the mission's ship flies in order, as committed indices with their drawn windows: the
        /// product's through-line that goes to the most bodies, the longest of equals, and the ones it is docked and flies
        /// on in.</summary>
        internal static List<(int Member, double From, double To)> ShipLine(LoopFlight f)
        {
            var byId = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int i in f.Members)
                byId[f.Committed[i].RecordingId] = i;
            MissionStructure structure = MissionStructureBuilder.Build(f.Tree);
            if (f.AuditedShip != null)
                return LineOf(f, MissionThroughLineBuilder.Build(structure), byId);
            HashSet<uint> stations = StationPids(f);
            bool Docked((int Member, double From, double To) m) => stations.Contains(f.Committed[m.Member].VesselPersistentId);
            double Length(List<(int Member, double From, double To)> l) => l.Sum(m => m.To - m.From);
            // The pieces of the through-lines between two docks: a line itself goes on in whichever of the two weighs more.
            var lines = new List<List<(int Member, double From, double To)>>();
            var stays = new List<(int Member, double From, double To)>();
            foreach (MissionThroughLine line in MissionThroughLineBuilder.Build(structure).ByHeadId.Values
                         .OrderBy(l => l.StartUT).ThenBy(l => l.HeadLegId, StringComparer.Ordinal))
            {
                List<(int, double, double)> on = null;
                foreach (string id in line.MemberLegIds)
                {
                    if (!byId.TryGetValue(id, out int i))
                        continue;
                    (int Member, double From, double To) m = (i, f.StartOf(i), f.EndOf(i));
                    if (Docked(m))
                    {
                        stays.Add(m);
                        on = null;
                        continue;
                    }
                    if (on == null)
                        lines.Add(on = new List<(int, double, double)>());
                    on.Add(m);
                }
            }
            // The ship is the one that goes places: a dropped stage left in orbit can outlast it.
            List<(int Member, double From, double To)> Goes(IEnumerable<List<(int Member, double From, double To)>> of)
            {
                List<(int, double, double)> best = null;
                int bodies = 0;
                foreach (List<(int Member, double From, double To)> on in of)
                {
                    int n = Bodies(f, on);
                    if (best == null || n > bodies || n == bodies && Length(on) > Length(best) + 1.0)
                    {
                        best = on;
                        bodies = n;
                    }
                }
                return best;
            }
            List<(int Member, double From, double To)> ship = Goes(lines);
            if (ship == null)
                return new List<(int, double, double)>();
            ship = ship.ToList();
            // A dock ends the ship's own line at the station, and another begins where it undocks: both are its flight.
            const double Seam = 0.5;
            foreach (bool after in new[] { true, false })
                while (true)
                {
                    (int Member, double From, double To) end = after ? ship[ship.Count - 1] : ship[0];
                    var docked = new List<(int Member, double From, double To)>();
                    List<(int Member, double From, double To)> next = null;
                    while (next == null)
                    {
                        List<(int Member, double From, double To)> stay = stays.Where(m => !ship.Contains(m) && !docked.Contains(m)
                            && m.To > m.From && Math.Abs(after ? m.From - end.To : m.To - end.From) < Seam).Take(1).ToList();
                        // Left docked and flown on later: nothing is recorded in between.
                        if (stay.Count == 0 && docked.Count > 0)
                            stay = stays.Where(m => !ship.Contains(m) && !docked.Contains(m) && m.To > m.From && (after ? m.From > end.To : m.To < end.From)
                                    && f.Committed[m.Member].VesselPersistentId == f.Committed[end.Member].VesselPersistentId)
                                .OrderBy(m => Math.Abs(m.From - end.From)).Take(1).ToList();
                        if (stay.Count == 0)
                            break;
                        docked.Insert(after ? docked.Count : 0, end = stay[0]);
                        next = Goes(lines.Where(l => !l.Any(m => ship.Contains(m) || f.Committed[m.Member].IsDebris)
                            && Math.Abs(after ? l[0].From - end.To : l[l.Count - 1].To - end.From) < Seam));
                    }
                    if (next == null)
                        break;
                    ship.InsertRange(after ? ship.Count : 0, after ? docked.Concat(next) : next.Concat(docked));
                }
            return ship;
        }

        // One ship's own recordings, and before it was let go those of the ship it came with.
        private static List<(int Member, double From, double To)> LineOf(LoopFlight f, MissionThroughLineView view, Dictionary<string, int> byId)
        {
            var way = new List<(int Member, double From, double To)>();
            double until = double.PositiveInfinity;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (MissionThroughLine ship = LineOf(f, view); ship != null && seen.Add(ship.HeadLegId);)
            {
                foreach (string id in ship.MemberLegIds)
                    if (byId.TryGetValue(id, out int i) && f.StartOf(i) < until)
                        way.Add((i, f.StartOf(i), Math.Min(until, f.EndOf(i))));
                until = Math.Min(until, ship.StartUT);
                string head = ship.HeadLegId;
                // What is let go by two ships docked together is let go by both: it came with the one that has flown longer.
                ship = view.ByHeadId.Values.Where(l => l.OffshootHeadIds.Contains(head))
                    .OrderBy(l => l.StartUT).ThenBy(l => l.HeadLegId, StringComparer.Ordinal).FirstOrDefault();
            }
            return way.OrderBy(m => m.From).ToList();
        }

        private static MissionThroughLine LineOf(LoopFlight f, MissionThroughLineView view)
            => view.ByHeadId.Values.Single(l => l.HeadLegId.StartsWith(f.AuditedShip, StringComparison.Ordinal));

        /// <summary>The recordings of <see cref="LoopFlight.AuditedShip"/> itself, those of the ship it came with left out. Told by
        /// the through-line, not by the vessel's id: docked, a ship flies on under the id of the other one.</summary>
        internal static HashSet<int> OwnOf(LoopFlight f)
        {
            var own = new HashSet<string>(LineOf(f, MissionThroughLineBuilder.Build(MissionStructureBuilder.Build(f.Tree))).MemberLegIds, StringComparer.Ordinal);
            return new HashSet<int>(f.Members.Where(i => own.Contains(f.Committed[i].RecordingId)));
        }

        private static int Bodies(LoopFlight f, List<(int Member, double From, double To)> line)
            => line.SelectMany(m => Instants(f.Committed[m.Member], m.From, m.To).Select(ut => ReplayProbe.BodyAt(f.Committed[m.Member], ut)))
                .Where(b => b != null).Distinct().Count();

        // The stations the mission stops at: their recordings are the docked stretches, which the live station stands for.
        private static HashSet<uint> StationPids(LoopFlight f)
            => new HashSet<uint>(f.Trip()?.Stops.Where(s => s.StationPid != 0).Select(s => s.StationPid) ?? new uint[0]);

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
                {
                    AddStation(f, probe, line, events, LoopEventKind.Dock, stop.DockUT, stop.StationPid, stop.StationGuid, stop.OnGround);
                    // Off to somewhere else and back to the same station.
                    foreach (KeyValuePair<double, double> away in stop.Away)
                    {
                        AddStation(f, probe, line, events, LoopEventKind.Undock, away.Key, stop.StationPid, stop.StationGuid, stop.OnGround);
                        AddStation(f, probe, line, events, LoopEventKind.Dock, away.Value, stop.StationPid, stop.StationGuid, stop.OnGround);
                    }
                    AddStation(f, probe, line, events, LoopEventKind.Undock, stop.UndockUT, stop.StationPid, stop.StationGuid, stop.OnGround);
                }
            }
            var last = line[line.Count - 1];
            if (!StationPids(f).Contains(f.Committed[last.Member].VesselPersistentId))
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

        // The stops are the mission's. Of several ships in flight then it is the one recorded there that docks or undocks.
        private static bool IsAnotherShips(LoopFlight f, LoopEventKind kind, double ut)
        {
            BranchPointType type = kind == LoopEventKind.Dock ? BranchPointType.Dock : BranchPointType.Undock;
            List<BranchPoint> there = (f.Tree.BranchPoints ?? new List<BranchPoint>()).Where(b => b.Type == type && Math.Abs(b.UT - ut) <= 2.0).ToList();
            var own = new HashSet<string>(OwnOf(f).Select(i => ShipRowId.Recorded(f.Committed[i].RecordingId)), StringComparer.Ordinal);
            return there.Count > 0 && !there.Exists(b => (b.ParentRecordingIds ?? new List<string>()).Concat(b.ChildRecordingIds ?? new List<string>()).Any(own.Contains));
        }

        private static void AddStation(LoopFlight f, ReplayProbe probe, List<(int Member, double From, double To)> line,
            List<LoopEvent> events, LoopEventKind kind, double ut, uint pid, string guid, bool onGround = false)
        {
            // The ship itself, a moment before it docks or after it undocks.
            double at = kind == LoopEventKind.Dock ? ut - StepSeconds : ut + StepSeconds;
            HashSet<uint> stations = StationPids(f);
            if (f.AuditedShip != null && IsAnotherShips(f, kind, ut))
                return;
            int m = line.FindIndex(l => at >= l.From && at <= l.To && !stations.Contains(f.Committed[l.Member].VesselPersistentId));
            if (m < 0)
                return;
            // On the ground a stop is a place on the ground, whatever stands there now.
            if (onGround && TryGroundPoint(f.Committed[line[m].Member], at, out TrajectoryPoint p))
            {
                events.Add(new LoopEvent
                {
                    Kind = kind, UT = ut, Member = line[m].Member, StationPid = pid, StationGuid = guid, OnGround = true,
                    Body = p.bodyName, Lat = p.latitude, Lon = p.longitude, Alt = p.altitude,
                });
                return;
            }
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
            // The last sample beside the station may be a few seconds before the dock.
            foreach (TrackSection near in rec.TrackSections
                         .Where(s => s.referenceFrame == ReferenceFrame.Relative && ut >= s.startUT - 5.0 && ut <= s.endUT + 5.0)
                         .OrderBy(s => ut < s.startUT ? s.startUT - ut : ut > s.endUT ? ut - s.endUT : 0.0))
                if ((near.anchorRecordingId == null || !f.Tree.Recordings.TryGetValue(near.anchorRecordingId, out Recording anchor)
                        || anchor.VesselPersistentId == pid)
                    && ParsekFlightGhostPositioner.TrySelectRelativeOffset(near.frames, ut, out double x, out double y, out double z))
                    return Math.Sqrt(x * x + y * y + z * z);
            if (!probe.Recorded(ship, ut, out ProbeGhost own))
                return double.NaN;
            for (int i = 0; i < f.Committed.Count; i++)
                if (f.Committed[i].VesselPersistentId == pid && f.Tree.Recordings.ContainsKey(f.Committed[i].RecordingId)
                    && ut >= f.Committed[i].StartUT && ut <= f.Committed[i].EndUT
                    && probe.Recorded(i, ut, out ProbeGhost station))
                    return (own.Pos - station.Pos).magnitude;
            // Recorded from the dock on only, or not at all: docked they touch, so the whole distance counts as a miss.
            return 0.0;
        }

        // ------------------------------------------------------------------ the launches

        private struct Shown
        {
            internal double Live;
            internal bool Any;
            internal int Member;
            internal double ReplayUT;
            /// <summary>Held docked on the live station: the clock runs on, so it is no wait of its own. The time docked is
            /// read between the dock and the undock.</summary>
            internal bool Held;
            internal double Offset => Live - ReplayUT;
        }

        private sealed class Runner
        {
            private readonly LoopFlight f;
            private readonly ReplayProbe probe;
            private readonly List<(int Member, double From, double To)> line;
            private readonly HashSet<uint> stations;
            private readonly Dictionary<int, int> place = new Dictionary<int, int>();
            private readonly List<ProbeGhost> scratch = new List<ProbeGhost>();
            // The audited ship's own recordings, null for the ship of the mission: asked for again after the audit
            // (Film), when the flight may be told to follow another one.
            private readonly HashSet<int> own;
            private readonly double ownFrom = double.PositiveInfinity;

            /// <summary>Keeps the track of every launch when set.</summary>
            internal Dictionary<long, List<Shown>> Tracks;

            internal Runner(LoopFlight flight)
            {
                f = flight;
                probe = new ReplayProbe(flight);
                line = ShipLine(flight);
                stations = StationPids(flight);
                for (int i = 0; i < line.Count; i++)
                    place[line[i].Member] = i;
                if (flight.AuditedShip == null)
                    return;
                own = OwnOf(flight);
                foreach ((int m, double from, _) in line.Where(l => own.Contains(l.Member)))
                    ownFrom = Math.Min(ownFrom, from);
            }

            internal AuditResult Run(int launches, double afterUT)
            {
                var result = new AuditResult { Events = ReadEvents(f) };
                foreach (LaunchTable.Launch at in LaunchTable.First(f.Unit, launches, afterUT))
                    Launch(result, at.Cycle, at.UT, at.EndUT);
                return result;
            }

            // The ship of one launch at a live time: the last recording of the line that is drawn.
            internal bool Ship(long cycle, double live, out ProbeGhost ghost, bool clockOnly = false)
            {
                ghost = default(ProbeGhost);
                bool any = false;
                foreach ((int m, _, _) in line)
                {
                    scratch.Clear();
                    probe.Member(m, live, scratch, clockOnly ? (long?)null : cycle);
                    foreach (ProbeGhost g in scratch)
                        if (g.Cycle == cycle)
                        {
                            // The ship it came with goes on by itself.
                            if (own != null && !own.Contains(m) && g.ReplayUT > ownFrom + 1e-3)
                                continue;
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
                var s = new Shown { Live = live, Any = Ship(cycle, live, out ProbeGhost g, clockOnly: true) };
                s.Member = s.Any ? g.Member : -1;
                s.ReplayUT = g.ReplayUT;
                s.Held = g.Held;
                return s;
            }

            private void Launch(AuditResult result, long cycle, double launchUT, double nextUT)
            {
                var launch = new AuditLaunch { Cycle = cycle, LaunchUT = launchUT };
                result.Launches.Add(launch);
                // An early next copy lifts off up to one turn of the launch body before its slot.
                double slack = LaunchTable.SlotSlackSeconds(f.Unit), from = launchUT - slack - 1.0, to = nextUT + slack - 1e-3;
                List<Shown> track = Track(cycle, from, to, launchUT);
                if (Tracks != null)
                    Tracks[cycle] = track;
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
                Placed(launch, track);
                List<AuditRow> own = result.Rows.Where(r => r.Launch == cycle).ToList();
                for (int k = 1; k < own.Count; k++)
                {
                    int dock = own[k].Event.Kind == LoopEventKind.Undock ? DockBefore(own.Select(r => r.Event).ToList(), k) : -1;
                    if (dock >= 0 && own[k].LiveUT - own[dock].LiveUT >= WaitFloorSeconds)
                        launch.Waits.Add(new AuditWait
                        {
                            Launch = cycle, LiveUT = own[dock].LiveUT, Seconds = own[k].LiveUT - own[dock].LiveUT,
                            ReplayUT = own[dock].Event.UT, Body = own[k].Event.Body, Where = WaitWhere.Docked,
                        });
                    if (own[k - 1].Event.Kind == LoopEventKind.Landing && own[k].Event.Kind == LoopEventKind.Liftoff
                             && own[k].LiveUT - own[k - 1].LiveUT >= WaitFloorSeconds)
                        launch.Waits.Add(new AuditWait
                        {
                            Launch = cycle, LiveUT = own[k - 1].LiveUT, Seconds = own[k].LiveUT - own[k - 1].LiveUT,
                            ReplayUT = own[k].Event.UT - 1.0, Body = own[k].Event.Body, Where = WaitWhere.Landed,
                        });
                }
                Laps(launch, track);
            }

            // The time on every orbit it goes round more than once, its circling left out.
            private void Laps(AuditLaunch launch, List<Shown> track)
            {
                foreach ((int m, double from, double to) in line.Where(l => !stations.Contains(f.Committed[l.Member].VesselPersistentId)))
                {
                    List<OrbitSegment> segments = (f.Committed[m].OrbitSegments ?? new List<OrbitSegment>())
                        .Where(o => o.endUT > from && o.startUT < to).OrderBy(o => o.startUT).ToList();
                    for (int n = 0, end; n < segments.Count; n = end)
                    {
                        OrbitSegment o = segments[n];
                        for (end = n + 1; end < segments.Count && segments[end].bodyName == o.bodyName && segments[end].startUT - segments[end - 1].endUT < 60.0
                                          && Math.Abs(segments[end].semiMajorAxis / o.semiMajorAxis - 1.0) < 0.02;)
                            end++;
                        if (!(o.eccentricity < 1.0) || !(o.semiMajorAxis > 0.0))
                            continue;
                        double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(o.semiMajorAxis, 3) / f.World[o.bodyName].gravParameter);
                        double a = Math.Max(from, o.startUT) + 0.1, b = Math.Min(to, segments[end - 1].endUT) - 0.1;
                        if (!WhenShown(track, a, m, out double first, out _) || !WhenShown(track, b, m, out _, out double last))
                            continue;
                        double circling = launch.Waits.Where(w => w.Where == WaitWhere.Circling && w.LiveUT >= first - 1.0 && w.LiveUT <= last)
                            .Sum(w => w.Seconds);
                        if (last - first - circling > (o.bodyName == f.World.Root ? 1.0 : 1.5) * lap)
                            launch.Waits.Add(new AuditWait
                            {
                                Launch = launch.Cycle, LiveUT = first, Seconds = last - first - circling, ReplayUT = b, Body = o.bodyName,
                                Where = WaitWhere.Laps, LapSeconds = lap, Level = Math.Abs(o.inclination) < 1.0 || Math.Abs(o.inclination - 180.0) < 1.0,
                            });
                    }
                }
            }

            // Live times with what is shown at each, dense wherever the recorded time stops running evenly with the live
            // one: between two neighbours it runs evenly, stands still, or the step itself is there.
            private List<Shown> Track(long cycle, double from, double to, double launchUT)
            {
                var track = new List<Shown> { At(cycle, from) };
                double flight = f.EndUT - f.Unit.SpanStartUT;
                // A short way up to a station the ship is hidden at can be over before the first instant of the grid.
                var grid = new SortedSet<double> { Math.Max(from, launchUT) + 1.0 };
                for (int n = 1; n <= GridPerLaunch; n++)
                {
                    grid.Add(from + (to - from) * n / GridPerLaunch);
                    // A launch that waits long for the next one is over in a fraction of the time between them.
                    if (from + 1.5 * flight * n / GridPerLaunch < to)
                        grid.Add(from + 1.5 * flight * n / GridPerLaunch);
                }
                Follow();
                // The first recording, or one that starts after a hole in the flight, can be shown and over between two
                // instants of the grid.
                bool more = false;
                foreach ((int m, double start, double end) in line.Where(l => track.All(s => !s.Any || s.Member != l.Member)))
                {
                    Shown before = track.LastOrDefault(s => s.Any && s.ReplayUT < start);
                    if (!before.Any)
                        before = track.FirstOrDefault(s => s.Any && s.ReplayUT > end);
                    double live = before.Live + 0.5 * (start + end) - before.ReplayUT;
                    if (before.Any && live > from && live < to && At(cycle, live).Member == m)
                        more |= grid.Add(live);
                }
                if (more)
                {
                    track.RemoveRange(1, track.Count - 1);
                    Follow();
                }
                LookBetween(cycle, track);
                return track;

                void Follow()
                {
                    foreach (double live in grid)
                        Refine(cycle, track, track[track.Count - 1], At(cycle, live));
                }
            }

            // A recording shorter than the grid that comes after a hidden docked stretch falls between two instants that both
            // show nothing: it is looked for where the unit's clock reads its middle.
            private void LookBetween(long cycle, List<Shown> track)
            {
                foreach ((int m, double from, double to) in line.Where(l => !stations.Contains(f.Committed[l.Member].VesselPersistentId)))
                {
                    double mid = 0.5 * (from + to);
                    if (track.Any(s => s.Any && s.Member == m) || !track.Any(s => s.Any && s.ReplayUT < mid))
                        continue;
                    double live = track.Last(s => s.Any && s.ReplayUT < mid).Live, late = track[track.Count - 1].Live;
                    for (int k = 0; k < 60; k++)
                    {
                        double at = 0.5 * (live + late);
                        if (GhostPlaybackLogic.TryComputeUnitLoopUT(f.UnitOf(m), at, out double head, out long c) && c == cycle && head < mid)
                            live = at;
                        else
                            late = at;
                    }
                    int n = track.FindIndex(s => s.Live > live);
                    Shown seen = At(cycle, live);
                    if (n < 1 || !seen.Any || track[n - 1].Live >= live)
                        continue;
                    var between = new List<Shown> { track[n - 1] };
                    Refine(cycle, between, track[n - 1], seen);
                    Refine(cycle, between, between[between.Count - 1], track[n]);
                    track.RemoveRange(n - 1, 2);
                    track.InsertRange(n - 1, between);
                }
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
                // The ship may be hidden straight after it stood still.
                Shown stood = default;
                double heldFrom = double.NaN;
                for (int n = 0; n < track.Count; n++)
                {
                    Shown s = track[n];
                    if (!s.Any)
                        continue;
                    // Running on evenly from the last place shows everything between the two.
                    bool even = n > 0 && track[n - 1].Any && Math.Abs(track[n - 1].Offset - s.Offset) < 1.0;
                    if (!even && s.ReplayUT > reached + 1.0 && !Cut(launch.Cycle, reached, s.ReplayUT))
                        launch.Missing.Add((reached, s.ReplayUT));
                    // Docked, the ship stands on the port while the recorded stay goes by.
                    heldFrom = !s.Held ? double.NaN : double.IsNaN(heldFrom) ? s.Live : heldFrom;
                    reached = Math.Max(reached, s.ReplayUT + (s.Held ? s.Live - heldFrom : 0.0));
                    // Going round a parking orbit once more reads its recorded lap again; nothing else goes back.
                    if (n > 0 && track[n - 1].Any && s.ReplayUT < track[n - 1].ReplayUT - 1.0 && !OnOrbit(s))
                        launch.OutOfOrder = true;
                    bool still = n > 0 && track[n - 1].Any && !s.Held && Math.Abs(s.ReplayUT - track[n - 1].ReplayUT) < 1e-6;
                    if (still && double.IsNaN(waitFrom))
                        waitFrom = track[n - 1].Live;
                    if (still)
                        stood = s;
                    else if (!double.IsNaN(waitFrom))
                    {
                        AddWait(events, launch, waitFrom, stood);
                        waitFrom = double.NaN;
                    }
                }
                double end = line[line.Count - 1].To;
                if (end > reached + 1.0 && !Cut(launch.Cycle, reached, end))
                    launch.Missing.Add((reached, end));
            }

            // Every recorded section in the middle of each of its ninths, where the launch shows it: a stretch with no place is
            // found when it is longer than a ninth, and one of these instants is the middle of the section.
            private void Placed(AuditLaunch launch, List<Shown> track)
            {
                const int Parts = 9;
                foreach ((int m, double from, double to) in line)
                    foreach (TrackSection s in f.Committed[m].TrackSections ?? new List<TrackSection>())
                    {
                        if (s.startUT >= to || s.endUT <= from || s.endUT - s.startUT < 0.5)
                            continue;
                        double start = Math.Max(from, s.startUT), part = (Math.Min(to, s.endUT) - start) / Parts;
                        for (int k = 0; k < Parts; k++)
                        {
                            if (!WhenShown(track, start + (k + 0.5) * part, m, out double live, out _)
                                || !Ship(launch.Cycle, live, out ProbeGhost g) || g.Placed)
                                continue;
                            double a = k == 0 ? s.startUT : start + k * part, b = k == Parts - 1 ? s.endUT : start + (k + 1) * part;
                            var last = launch.Unplaced.LastOrDefault();
                            if (launch.Unplaced.Count > 0 && last.Why == g.Reason && a - last.To < 0.5)
                                launch.Unplaced[launch.Unplaced.Count - 1] = (last.From, b, last.Why);
                            else
                                launch.Unplaced.Add((a, b, g.Reason));
                        }
                    }
            }

            private void AddWait(List<LoopEvent> events, AuditLaunch launch, double from, Shown last)
            {
                double seconds = last.Live - from;
                if (seconds < WaitFloorSeconds)
                    return;
                Recording rec = f.Committed[last.Member];
                LoopEvent edge = events.Where(e => e.Kind == LoopEventKind.Edge && Math.Abs(e.UT - last.ReplayUT) < 120.0)
                    .OrderBy(e => Math.Abs(e.UT - last.ReplayUT)).FirstOrDefault();
                WaitWhere where = probe.Circling(last.Member, last.Live - 0.5 * seconds, last.ReplayUT) ? WaitWhere.Circling
                    : edge != null ? (FliesOn(launch.Cycle, edge.Body, from, last.Live) ? WaitWhere.FlyingOn : WaitWhere.Edge)
                    : OnGround(rec, Recorded(last)) == true ? WaitWhere.Ground
                    : events.Any(e => (e.Kind == LoopEventKind.Dock && last.ReplayUT >= e.UT - 1.0) && last.ReplayUT <= e.UT + 30.0) ? WaitWhere.Docked
                    : OnOrbit(last) ? WaitWhere.Orbit : WaitWhere.Elsewhere;
                launch.Waits.Add(new AuditWait
                {
                    Launch = launch.Cycle, LiveUT = from, Seconds = seconds, ReplayUT = last.ReplayUT,
                    Body = ReplayProbe.BodyAt(rec, last.ReplayUT), Where = where,
                    Leaving = edge != null && !edge.Entering, EdgeBody = edge?.Body,
                });
            }

            // A ship that waits stands: with the body whose edge it is at, or round that body's own centre.
            private bool FliesOn(long cycle, string edgeBody, double from, double to)
            {
                double mid = 0.5 * (from + to);
                foreach (string body in new[] { edgeBody, f.World.ParentOf(edgeBody) })
                    if (to - from < 4.0 || !Vel(cycle, mid - 1.0, mid + 1.0, body, out _, out Vector3d v, out _) || v.magnitude < 1.0)
                        return false;
                return true;
            }

            private bool OnOrbit(Shown s)
                => f.Committed[s.Member].OrbitSegments != null && f.Committed[s.Member].OrbitSegments
                    .Any(o => Recorded(s) >= o.startUT - 1.0 && Recorded(s) <= o.endUT + 1.0);

            // Left there and flown on later, a ship goes on as its recording ended.
            private double Recorded(Shown s) => Math.Min(s.ReplayUT, f.Committed[s.Member].EndUT);

            // Whole laps the launch leaves out (the unit's own cuts, or the launch's), and the time docked, when the live
            // station stands there.
            private bool Cut(long cycle, double from, double to)
            {
                double left = to - from;
                // The ship it came with cuts its own laps, up to where the two part.
                for (int i = 0, next; i < line.Count; i = next)
                {
                    GhostPlaybackLogic.LoopUnit unit = f.UnitOf(line[i].Member);
                    for (next = i + 1; next < line.Count && f.UnitOf(line[next].Member).OwnerIndex == unit.OwnerIndex;)
                        next++;
                    double a = Math.Max(from, i == 0 ? from : line[i].From), b = Math.Min(to, next == line.Count ? to : line[next].From);
                    foreach (GhostPlaybackLogic.LoopCut c in LaunchTable.Cuts(unit, cycle))
                        left -= Math.Max(0.0, Math.Min(b, c.EndUT) - Math.Max(a, c.StartUT));
                }
                for (int i = 0; i < line.Count; i++)
                {
                    uint pid = f.Committed[line[i].Member].VesselPersistentId;
                    if (!stations.Contains(pid))
                        continue;
                    // Left docked and flown on later, it is docked in between as well.
                    double end = i + 1 < line.Count && f.Committed[line[i + 1].Member].VesselPersistentId == pid ? line[i + 1].From : line[i].To;
                    left -= Math.Max(0.0, Math.Min(to, end) - Math.Max(from, line[i].From));
                }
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

            // Any recording of the ship's line that has the recorded time.
            internal bool When(List<Shown> track, double ut, out double first, out double last)
            {
                first = double.PositiveInfinity;
                last = double.NegativeInfinity;
                foreach ((int m, double from, double to) in line)
                    if (ut >= from - StepSeconds && ut <= to + StepSeconds && WhenShown(track, ut, m, out double a, out double b))
                    {
                        first = Math.Min(first, a);
                        // Two samples side by side can both have the instant, and the later one a hair earlier.
                        last = Math.Max(last, Math.Max(a, b));
                    }
                return last >= first;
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
                    // A launch that is over seconds before its dock is measured where it stopped.
                    Shown end = track.Where(x => x.Any && x.Member == e.Member && x.ReplayUT <= ut && ut - x.ReplayUT < 60.0)
                        .OrderByDescending(x => x.ReplayUT).FirstOrDefault();
                    if (e.Kind != LoopEventKind.Dock && e.Kind != LoopEventKind.End || !end.Any)
                    {
                        row.Reason = "never shown";
                        return row;
                    }
                    first = last = end.Live;
                    row.ShortSeconds = ut - end.ReplayUT;
                }
                // A route that circles beside the station does so from the undock on: it leaves the port at the first instant.
                bool circles = e.Kind == LoopEventKind.Undock && WhenShown(track, e.UT, e.Member, out double undocked, out _)
                    && probe.Circling(e.Member, undocked + 1.0, e.UT);
                if (circles)
                    WhenShown(track, e.UT, e.Member, out first, out _);
                row.LiveUT = circles || e.Kind == LoopEventKind.Dock || e.Kind == LoopEventKind.Landing || e.Kind == LoopEventKind.End ? first : last;
                // The piece a liftoff starts has its first own sample a tick or two later, and the scene draws nothing until then:
                // the liftoff is read at the next frame.
                const double NextFrame = 0.1;
                bool shown = Ship(cycle, row.LiveUT, out ProbeGhost g);
                if (!shown && e.Kind == LoopEventKind.Liftoff && (shown = Ship(cycle, row.LiveUT + NextFrame, out g)))
                    row.LiveUT += NextFrame;
                // The optimizer cuts a recording at the touchdown, and rounding can put the instant between the two rows.
                if (!shown && e.Kind == LoopEventKind.Landing)
                    shown = Ship(cycle, row.LiveUT += 1e-3, out g);
                if (!shown || !g.Placed)
                {
                    row.Reason = g.Reason ?? "hidden";
                    return row;
                }
                switch (e.Kind)
                {
                    case LoopEventKind.Liftoff:
                    case LoopEventKind.Landing:
                        row.MissMeters = FromGround(e, g, row.LiveUT);
                        break;
                    case LoopEventKind.Dock:
                    case LoopEventKind.Undock:
                        if (e.OnGround)
                            row.MissMeters = FromGround(e, g, row.LiveUT);
                        else if (!f.World.TryFindStation(e.StationPid, e.StationGuid, out uint pid))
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

            // Drawn beside a live base, only the ship's distance from the base is known, not its side.
            private double FromGround(LoopEvent e, in ProbeGhost g, double live)
            {
                Vector3d ground = f.World.SurfacePos(e.Body, e.Lat, e.Lon, e.Alt, live);
                if (g.Beside == 0)
                    return (g.Pos - ground).magnitude;
                Vector3d b = f.World.StationPos(g.Beside, live);
                return Math.Abs((g.Pos - b).magnitude - (ground - b).magnitude);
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
                // The recorded samples on both sides of an edge are of two bodies, and a place between them is of neither:
                // the ship's way is read clear of them.
                const double Clear = 3.0, Over = 1.0;
                // A ship waiting at the edge rides with the body, so its way in is the one before the wait and its way on
                // the one after it, and the step is what lies between the two in the body's own frame.
                double fliesIn = StillUntil(track, lo, -1), fliesOut = StillUntil(track, hi, +1);
                if (FliesOn(cycle, e.Body, fliesIn, lo))
                    fliesIn = lo;
                if (!Vel(cycle, fliesIn - Clear - Over, fliesIn - Clear, e.Body, out Vector3d p0, out Vector3d v0, out string why)
                    || !Vel(cycle, fliesOut + Clear, fliesOut + Clear + Over, e.Body, out Vector3d p1, out Vector3d v1, out why))
                {
                    row.Reason = why;
                    return;
                }
                const double Middle = Clear + 0.5 * Over;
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

            // Every uneven step of the track and every joint of the recording, looked at with its own speed before and after.
            private void WorstJump(List<LoopEvent> events, AuditLaunch launch, List<Shown> track)
            {
                // Over a tick with no ship too: a piece is first drawn at its first own sample.
                List<Shown> drawn = track.Where(s => s.Any).ToList();
                List<(Shown A, Shown B)> steps = Enumerable.Range(1, Math.Max(0, drawn.Count - 1)).Select(n => (A: drawn[n - 1], B: drawn[n]))
                    .Where(s => !Even(s.A, s.B)).ToList();
                // Where samples over the ground meet an orbit the clock runs on evenly and the place may not.
                foreach ((int m, double from, double to) in line)
                    foreach (double ut in Joints(f.Committed[m], from, to))
                        if (WhenShown(track, ut, m, out double live, out _))
                        {
                            Shown a = At(launch.Cycle, live - StepSeconds), b = At(launch.Cycle, live + StepSeconds);
                            if (a.Any && b.Any)
                                steps.Add((a, b));
                        }
                foreach ((Shown a, Shown b) in steps)
                {
                    // To the orbit a ship is left on where nobody recorded it, and from there to its next recording, it may
                    // jump (owner ruling 2026-12-26).
                    if (b.Live - a.Live > StepSeconds * 2.0 + 1e-6 || PastItsEnd(a) || PastItsEnd(b)
                        || events.Any(e => e.Kind == LoopEventKind.Edge && e.UT >= a.ReplayUT - 1.0 && e.UT <= b.ReplayUT + 1.0))
                        continue;
                    // A step the recording itself has there is part of the flight; it is read only for a step that counts.
                    double jump = Step(launch.Cycle, a.Live, b.Live);
                    if (double.IsNaN(jump))
                        launch.StepsNotMeasured++;
                    if (!(jump > Math.Min(launch.WorstJumpMeters, Situations.JumpMeters)))
                        continue;
                    jump -= RecordedStep(a, b);
                    if (jump > Situations.JumpMeters)
                        launch.Jumps.Add((jump, b.Live, b.ReplayUT));
                    if (!(jump > launch.WorstJumpMeters))
                        continue;
                    launch.WorstJumpMeters = jump;
                    launch.WorstJumpUT = b.Live;
                    launch.WorstJumpReplayUT = b.ReplayUT;
                }
            }

            private bool PastItsEnd(Shown s) => s.ReplayUT > f.EndOf(s.Member) + 1e-6;

            private static IEnumerable<double> Joints(Recording rec, double from, double to)
                => (rec.TrackSections ?? new List<TrackSection>()).SelectMany(s => new[] { s.startUT, s.endUT })
                    .Concat((rec.OrbitSegments ?? new List<OrbitSegment>()).SelectMany(s => new[] { s.startUT, s.endUT }))
                    .Where(ut => ut > from + 1.0 && ut < to - 1.0).Distinct();

            // The step the recording has where a launch goes from a to b: over a part left out, at either end of it.
            private double RecordedStep(Shown a, Shown b)
            {
                double t = b.Live - a.Live;
                return b.ReplayUT > a.ReplayUT && b.ReplayUT - a.ReplayUT < StepSeconds * 4.0
                    ? RecordedStep(a.Member, a.ReplayUT, b.Member, b.ReplayUT)
                    : Math.Max(RecordedStep(a.Member, a.ReplayUT, a.Member, a.ReplayUT + t), RecordedStep(b.Member, b.ReplayUT - t, b.Member, b.ReplayUT));
            }

            private double RecordedStep(int m, double from, int n, double to)
            {
                const double D = 0.2;
                if (!probe.Recorded(m, from - D, out ProbeGhost g0) || !probe.Recorded(m, from, out ProbeGhost g1)
                    || !probe.Recorded(n, to, out ProbeGhost g2) || !probe.Recorded(n, to + D, out ProbeGhost g3))
                    return 0.0;
                return Step(g0, g1, g2, g3, D, to - from);
            }

            private double Step(long cycle, double from, double to)
            {
                const double D = 0.2;
                if (!Ship(cycle, from - D, out ProbeGhost g0) || !Ship(cycle, from, out ProbeGhost g1) || !Ship(cycle, to, out ProbeGhost g2)
                    || !Ship(cycle, to + D, out ProbeGhost g3) || !g0.Placed || !g1.Placed || !g2.Placed || !g3.Placed)
                    return double.NaN;
                // Where it takes its place beside a station, or gives it up, what is known is how far it is from there,
                // beyond what it closes in on it at the speed before or after.
                uint pid = g1.Beside != 0 ? g1.Beside : g2.Beside;
                if (g1.Beside != g2.Beside)
                {
                    double Off(in ProbeGhost g, double at) => (g.Pos - f.World.StationPos(pid, at)).magnitude;
                    double off = Off(g2, to) - Off(g1, from), t = to - from;
                    return Math.Min(Math.Abs(off - (Off(g1, from) - Off(g0, from - D)) / D * t),
                        Math.Abs(off - (Off(g3, to + D) - Off(g2, to)) / D * t));
                }
                return Step(g0, g1, g2, g3, D, to - from);
            }

            // Between the two middle places, beyond what the speed before and after them covers: a burn drawn as one instant may
            // be anywhere between them.
            private static double Step(in ProbeGhost g0, in ProbeGhost g1, in ProbeGhost g2, in ProbeGhost g3, double d, double t)
            {
                Vector3d before = (g1.Pos - g0.Pos) / d, after = (g3.Pos - g2.Pos) / d;
                Vector3d off = g2.Pos - g1.Pos - before * t, burned = (after - before) * t;
                double share = burned.sqrMagnitude > 0.0 ? Math.Max(0.0, Math.Min(1.0, Vector3d.Dot(off, burned) / burned.sqrMagnitude)) : 0.0;
                return (off - burned * share).magnitude;
            }
        }
    }
}
