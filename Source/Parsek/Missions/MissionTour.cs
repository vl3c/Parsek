using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// The tour of a looped mission (<see cref="TourPlan"/>, docs/dev/plans/plan-slingshot-missions.md): the one ship of it
    /// that flies round the Sun, and its orbits and ground over every recording it was cut into. A ship that came with another
    /// (a lander, a stage that flies home) has that one's flight before it. A flight that stays in the space of one planet
    /// has rules of its own. Pure.
    /// </summary>
    internal sealed class MissionTour
    {
        internal const string ReasonNoShip = "no-ship-flies-round-the-sun";
        internal const string ReasonTwoShips = "two-ships-fly-round-the-sun";

        internal TourPlan Plan { get; private set; }
        /// <summary>The bodies it was read against, for its search.</summary>
        internal ITourBodies Bodies { get; private set; }
        /// <summary>The recordings of the ship, as indices into the committed list, in the order flown.</summary>
        internal IReadOnlyList<int> Line { get; private set; }

        /// <summary>
        /// Reads the tour of the drawn part of a mission. Null with the reason when no ship of it flies round the Sun,
        /// when two do that are not one flight, or the one that does has no such shape.
        /// </summary>
        internal static MissionTour Read(
            MissionThroughLineView view, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            ITourBodies bodies, double spanStartUT, double spanEndUT, out string reason)
        {
            reason = ReasonNoShip;
            if (view == null || committed == null || windows == null || bodies == null)
                return null;
            bodies = new TourBodyMemo(bodies);
            var ways = new List<List<int>>();
            List<int> line = null;
            double last = double.NegativeInfinity;
            foreach (MissionThroughLine ship in view.ByHeadId.Values)
            {
                double left = LastRoundTheRootUT(OrbitsOf(LineOf(ship, committed, windows), committed, windows), bodies);
                if (double.IsNegativeInfinity(left))
                    continue;
                List<int> way = WayOf(ship, view, committed, windows);
                ways.Add(way);
                if (left > last)
                {
                    last = left;
                    line = way;
                }
            }
            if (line == null)
                return null;
            foreach (List<int> way in ways)
                if (!double.IsNegativeInfinity(LastRoundTheRootUT(
                        OrbitsOf(way.FindAll(i => !line.Contains(i)), committed, windows), bodies)))
                {
                    reason = ReasonTwoShips;
                    return null;
                }
            TourPlan plan = TourPlan.Read(OrbitsOf(line, committed, windows), GroundOf(line, committed, windows), bodies,
                spanStartUT, spanEndUT, out reason);
            return plan == null ? null : new MissionTour { Plan = plan, Bodies = bodies, Line = line };
        }

        // The recordings a ship came by, in the order flown: its own, and before it left another ship that one's.
        private static List<int> WayOf(MissionThroughLine ship, MissionThroughLineView view, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var way = new List<int>();
            double untilUT = double.PositiveInfinity;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (ship != null && seen.Add(ship.HeadLegId))
            {
                foreach (int index in LineOf(ship, committed, windows))
                    if (committed[index].StartUT < untilUT)
                        way.Add(index);
                untilUT = ship.StartUT;
                string head = ship.HeadLegId;
                ship = null;
                foreach (MissionThroughLine other in view.ByHeadId.Values)
                    if (other.OffshootHeadIds.Contains(head))
                        ship = other;
            }
            way.Sort((a, b) => windows[a].StartUT.CompareTo(windows[b].StartUT));
            return way;
        }

        private static List<int> LineOf(MissionThroughLine ship, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var line = new List<int>();
            foreach (int index in windows.Keys)
                if (index >= 0 && index < committed.Count && committed[index] != null
                    && ship.MemberLegIds.Contains(committed[index].RecordingId))
                    line.Add(index);
            line.Sort((a, b) => windows[a].StartUT.CompareTo(windows[b].StartUT));
            return line;
        }

        // Two recordings of one ship may share the moment they were cut at: the later one begins where the earlier ends.
        private static List<OrbitSegment> OrbitsOf(List<int> line, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var orbits = new List<OrbitSegment>();
            double from = double.NegativeInfinity;
            foreach (int index in line)
            {
                if (committed[index].OrbitSegments == null)
                    continue;
                var own = new List<OrbitSegment>(committed[index].OrbitSegments);
                own.Sort((a, b) => a.startUT.CompareTo(b.startUT));
                foreach (OrbitSegment recorded in own)
                {
                    OrbitSegment s = recorded;
                    s.startUT = Math.Max(Math.Max(s.startUT, windows[index].StartUT), from);
                    s.endUT = Math.Min(s.endUT, windows[index].EndUT);
                    if (s.isPredicted || !(s.endUT > s.startUT))
                        continue;
                    orbits.Add(s);
                    from = s.endUT;
                }
            }
            return orbits;
        }

        // Where the ship stood or drove: the first and the last moment of each time.
        private static List<KeyValuePair<string, double>> GroundOf(List<int> line, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var ground = new List<KeyValuePair<string, double>>();
            foreach (int index in line)
            {
                Recording rec = committed[index];
                for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                {
                    TrackSection section = rec.TrackSections[i];
                    double from = Math.Max(section.startUT, windows[index].StartUT), until = Math.Min(section.endUT, windows[index].EndUT);
                    if ((section.environment != SegmentEnvironment.SurfaceMobile
                            && section.environment != SegmentEnvironment.SurfaceStationary) || !(until >= from))
                        continue;
                    string body = MissionPeriodicity.ResolveSectionBody(rec, section);
                    ground.Add(new KeyValuePair<string, double>(body, from));
                    ground.Add(new KeyValuePair<string, double>(body, until));
                }
            }
            return ground;
        }

        private static double LastRoundTheRootUT(List<OrbitSegment> orbits, ITourBodies bodies)
        {
            double last = double.NegativeInfinity;
            foreach (OrbitSegment s in orbits)
            {
                TourBody body = bodies.Find(s.bodyName);
                if (body != null && body.Parent == null)
                    last = Math.Max(last, s.endUT);
            }
            return last;
        }
    }
}
