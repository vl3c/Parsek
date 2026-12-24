using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// What one launch of a tour makes of the mission's recordings (docs/dev/plans/plan-slingshot-missions.md
    /// section 3). Near a planet a recording is drawn as it was flown, turned as a whole: its orbits here, its
    /// samples by the loop turn-back (<see cref="Clock"/>), which every scene asks. Between the planets there are
    /// only the aimed arcs, flown by the recordings of the ship's own line.
    /// </summary>
    internal sealed class TourPath
    {
        private readonly TourPlan plan;
        private readonly TourLaunch launch;

        /// <summary>The launch's turns, as the body-fixed samples take them.</summary>
        internal LaunchCutClock Clock { get; }

        internal TourPath(TourPlan plan, TourLaunch launch, ITourBodies bodies)
        {
            this.plan = plan;
            this.launch = launch;
            Func<string, double, double> groundAngleDeg = (name, ut) => bodies.Find(name)?.GroundAngleDeg(ut) ?? double.NaN;
            var turns = new LaunchSideTurn[plan.Pieces.Count];
            for (int i = 0; i < turns.Length; i++)
                turns[i] = LaunchSideTurn.OfPiece(launch.Aim.Turn[i], FromUT(i), UntilUT(i), plan.Pieces[i].Planet, groundAngleDeg);
            Clock = LaunchCutClock.OfTour(turns);
        }

        // A recorded time before the span belongs to the first piece, one after it to the last: a dropped stage may
        // outlast the flight.
        private double FromUT(int piece) => plan.Pieces[piece].HasEntry ? plan.Pieces[piece].EntryUT : double.NegativeInfinity;

        private double UntilUT(int piece) => plan.Pieces[piece].HasExit ? plan.Pieces[piece].ExitUT : double.PositiveInfinity;

        /// <summary>True when what was recorded at <paramref name="recordedUT"/> is drawn, turned; false on the way
        /// between two planets. Pure.</summary>
        internal bool IsNearAPlanet(double recordedUT) => PieceAt(recordedUT) >= 0;

        internal bool TryGetTurnAt(double recordedUT, out TrajectoryMath.AxisTurn turn)
        {
            int i = PieceAt(recordedUT);
            turn = i >= 0 ? launch.Aim.Turn[i] : default(TrajectoryMath.AxisTurn);
            return i >= 0;
        }

        private int PieceAt(double recordedUT)
        {
            for (int i = 0; i < plan.Pieces.Count; i++)
                if (recordedUT >= FromUT(i) && recordedUT <= UntilUT(i))
                    return i;
            return -1;
        }

        /// <summary>
        /// <paramref name="recorded"/> as this launch flies it. Up to <paramref name="lineUntilUT"/>
        /// (<c>MissionTour.LineUntilUT</c>) it is the ship's own line, which flies the arcs; a ship that is left then
        /// stays at that planet. Null when it is not of the line and none of it is flown near a planet. Pure.
        /// </summary>
        internal ReaimedTrajectory Of(IPlaybackTrajectory recorded, double lineUntilUT)
        {
            double from = recorded.StartUT, until = recorded.EndUT;
            bool onLine = lineUntilUT > from;
            if (!onLine && !ClipToAPiece(ref from, ref until))
                return null;
            if (onLine && lineUntilUT < until)
                until = IsNearAPlanet(lineUntilUT) ? Math.Min(until, UntilUT(PieceAt(lineUntilUT))) : lineUntilUT;
            var segments = new List<OrbitSegment>();
            foreach (OrbitSegment s in recorded.OrbitSegments ?? new List<OrbitSegment>())
                for (int i = 0; i < plan.Pieces.Count; i++)
                    if (!string.Equals(s.bodyName, plan.Root, StringComparison.Ordinal))
                        Add(segments, launch.Aim.Turn[i].Turn(s), Math.Max(from, FromUT(i)), Math.Min(until, UntilUT(i)));
            if (onLine)
                foreach (OrbitSegment s in launch.Segments)
                    if (string.Equals(s.bodyName, plan.Root, StringComparison.Ordinal))
                        Add(segments, s, from, until);
            segments.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            return new ReaimedTrajectory(recorded, Clock, segments, EventsOf(recorded.PartEvents), from, until);
        }

        private static void Add(List<OrbitSegment> to, OrbitSegment s, double from, double until)
        {
            s.startUT = Math.Max(s.startUT, from);
            s.endUT = Math.Min(s.endUT, until);
            if (s.endUT > s.startUT)
                to.Add(s);
        }

        // A dropped stage or a lander belongs to the planet it was recorded at first: what follows the ship out of that
        // planet's space without being the ship has no arc.
        private bool ClipToAPiece(ref double from, ref double until)
        {
            for (int i = 0; i < plan.Pieces.Count; i++)
            {
                double start = Math.Max(from, FromUT(i)), end = Math.Min(until, UntilUT(i));
                if (end <= start)
                    continue;
                from = start;
                until = end;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The recorded events without the burns of the arcs: an arc is a coast, so nothing lights or is throttled on
        /// it. What goes out or comes off there still does. A burn begun on an arc and still on at the next planet's
        /// edge is lit there. Pure.
        /// </summary>
        internal List<PartEvent> EventsOf(IReadOnlyList<PartEvent> recorded)
        {
            var events = new List<PartEvent>();
            var held = new List<PartEvent>();
            if (recorded == null)
                return events;
            foreach (PartEvent e in recorded)
            {
                bool near = IsNearAPlanet(e.ut);
                if (near && held.Count > 0)
                {
                    double edgeUT = plan.Pieces[PieceAt(e.ut)].EntryUT;
                    foreach (PartEvent h in held)
                    {
                        PartEvent lit = h;
                        lit.ut = edgeUT;
                        events.Add(lit);
                    }
                    held.Clear();
                }
                if (near)
                {
                    events.Add(e);
                    continue;
                }
                bool engineOn = e.eventType == PartEventType.EngineIgnited || e.eventType == PartEventType.EngineThrottle;
                bool rcsOn = e.eventType == PartEventType.RCSActivated || e.eventType == PartEventType.RCSThrottle;
                // Throttled to nothing is out: the recorder writes a shutdown only for an engine switched off.
                if ((engineOn || rcsOn) && e.value > 0f)
                {
                    held.Add(e);
                    continue;
                }
                bool rcs = rcsOn || e.eventType == PartEventType.RCSStopped;
                if (rcs || engineOn || e.eventType == PartEventType.EngineShutdown)
                    held.RemoveAll(h => h.partPersistentId == e.partPersistentId && h.moduleIndex == e.moduleIndex
                        && rcs == (h.eventType == PartEventType.RCSActivated || h.eventType == PartEventType.RCSThrottle));
                events.Add(e);
            }
            return events;
        }
    }
}
