using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    // A row that is drawn past the end of its recording (Recording.Tail) in a window. A window is solved from what was
    // recorded, so that every reader gets one answer whether it has the recording or the row; the tail goes behind it, on
    // the orbit this window leaves the ship on.
    internal sealed partial class ReaimPlaybackResolver
    {
        private struct Tailed
        {
            public List<OrbitSegment> Built, Segments;
            public DrawnTail Tail;
        }

        private readonly Dictionary<(string memberId, ulong digest, long window), Tailed> tailed =
            new Dictionary<(string memberId, ulong digest, long window), Tailed>();

        // The window's orbits for a reader that has the list drawn, the same object each time.
        private List<OrbitSegment> WithTail(
            in ReaimMemberKey member, IReadOnlyList<OrbitSegment> drawn, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, long window, in CacheEntry entry)
        {
            DrawnTail tail = entry.Segments == null || entry.Segments.Count == 0 ? null : DrawnTail.In(drawn);
            if (tail == null)
                return entry.Segments;
            var key = (member.MemberId, member.Digest, window);
            if (tailed.TryGetValue(key, out Tailed made) && ReferenceEquals(made.Tail, tail)
                && ReferenceEquals(made.Built, entry.Segments))
                return made.Segments;
            if (tailed.Count >= MaxEntriesTotal)
                tailed.Clear();
            bool turned = entry.OrbitArrivalTurnDeg != 0.0;
            double arrivalDeg = turned ? entry.OrbitArrivalTurnDeg : entry.ArrivalRestitchRotationDeg;
            List<OrbitSegment> segments = AddTail(entry.Segments, tail.Orbits, plan.CommonAncestor,
                turned ? plan.ArrivalBodiesAt(window, arrivalDeg) : plan.TargetBody, arrivalDeg,
                plan.LaunchBodies(schedule.MoonLaunch?.LaunchMoon), entry.DepartureTurnDeg, plan.RecordedDepartureUT,
                entry.CaptureShiftSeconds, plan.RecordedArrivalUT);
            tailed[key] = new Tailed { Built = entry.Segments, Segments = segments, Tail = tail };
            return segments;
        }

        /// <summary>
        /// <paramref name="built"/>, a window's orbits, with <paramref name="tail"/> behind them: turned with the orbits of
        /// its body there, moved with a capture that comes earlier, and round <paramref name="ancestor"/> on the
        /// orbit the window itself flies there. Pure.
        /// </summary>
        internal static List<OrbitSegment> AddTail(
            List<OrbitSegment> built, IReadOnlyList<OrbitSegment> tail, string ancestor,
            TurnedBodies arrival, double arrivalDeg, TurnedBodies launch, double departureDeg, double recordedDepartureUT,
            double captureShiftSeconds, double recordedArrivalUT)
        {
            var segments = new List<OrbitSegment>(built);
            for (int i = 0; i < tail.Count; i++)
            {
                OrbitSegment s = tail[i], last = segments[segments.Count - 1];
                if (s.bodyName == ancestor && last.bodyName == ancestor)
                {
                    double startUT = s.startUT;
                    double endUT = s.endUT;
                    s = last;
                    s.startUT = Math.Max(startUT, last.endUT);
                    s.endUT = endUT;
                    s.isPredicted = true;
                }
                else if (s.startUT >= recordedArrivalUT)
                {
                    double endUT = s.endUT;
                    if (captureShiftSeconds != 0.0)
                    {
                        s = ReaimSegmentAssembler.ShiftInTime(s, captureShiftSeconds);
                        if (i == tail.Count - 1)
                            s.endUT = endUT;
                    }
                    if (arrivalDeg != 0.0 && arrival.Covers(s.bodyName))
                        s = ReaimSegmentAssembler.TurnLaunchConic(s, arrival.DegreesOn(s.bodyName, arrivalDeg), arrival.Axis);
                }
                else if (departureDeg != 0.0 && s.startUT < recordedDepartureUT && launch.Covers(s.bodyName))
                    s = ReaimSegmentAssembler.TurnLaunchConic(s, launch.DegreesOn(s.bodyName, departureDeg), launch.Axis);
                if (s.endUT > s.startUT)
                    segments.Add(s);
            }
            return segments;
        }

        // A piece's turned surface is made of the row that is drawn.
        private static ulong TailDigest(ulong digest, IPlaybackTrajectory piece)
            => piece is Recording row && row.Tail != null
                ? (digest * 1099511628211UL) ^ (ulong)BitConverter.DoubleToInt64Bits(row.Tail.UntilUT) : digest;
    }
}
