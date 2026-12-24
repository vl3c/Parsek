using System;
using System.Collections.Generic;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// One launch of a tour as the loop clock and the drawing take it (docs/dev/plans/plan-slingshot-missions.md
    /// section 3). Everything is said in recorded time: the clock leaves out the laps of the pieces and what an
    /// arc is shorter than recorded, and stands still in an arc that is longer while the ship flies on along it.
    /// </summary>
    internal sealed class TourLaunch
    {
        /// <summary>The part of an arc before a cut or a wait is drawn this long past it: an orbit is looked up
        /// by [start, end), and while the clock stands it has to find the one the ship is on. As short as the
        /// precision of a late game time allows, because for as long after the wait the ship is drawn where the wait
        /// began.</summary>
        internal const double PastTheHoldSeconds = 1e-5;

        internal TourAim Aim { get; private set; }
        /// <summary>When the span starts, live.</summary>
        internal double LaunchUT { get; private set; }
        internal LaunchTimingEntry Timing { get; private set; }
        /// <summary>The ship's orbits, in recorded time and in the stored element frame.</summary>
        internal IReadOnlyList<OrbitSegment> Segments { get; private set; }

        /// <summary>
        /// Builds the launch of <paramref name="aim"/> over the recorded span. <paramref name="recorded"/> are the
        /// orbits the plan was read from. Pure.
        /// </summary>
        internal static TourLaunch Build(
            TourPlan plan, TourAim aim, IReadOnlyList<OrbitSegment> recorded, ITourBodies bodies,
            double spanStartUT, double spanEndUT)
        {
            var cuts = new List<LoopCut>();
            var waits = new List<LoopInsert>();
            var drawn = new List<OrbitSegment>();
            for (int i = 0; i < plan.Pieces.Count; i++)
            {
                TourPiece piece = plan.Pieces[i];
                cuts.AddRange(piece.Cuts);
                for (int s = 0; s < recorded.Count; s++)
                    if (!recorded[s].isPredicted && IsIn(piece, recorded[s]))
                        drawn.Add(aim.Turn[i].Turn(recorded[s]));
                if (i < plan.Arcs.Count)
                    AddArc(plan, aim, i, cuts, waits, drawn);
            }
            if (plan.FreeEnd.Count > 0)
                drawn.Add(FlownOn(plan, aim, bodies));

            double span = spanEndUT - spanStartUT;
            TourPiece first = plan.Pieces[0];
            return new TourLaunch
            {
                Aim = aim,
                LaunchUT = aim.AnchorUT[0] + first.PlayedSinceAnchor(spanStartUT),
                Segments = drawn,
                Timing = new LaunchTimingEntry
                {
                    WithinTolerance = TourSearch.Fits(aim),
                    Cuts = cuts,
                    Inserts = waits.Count > 0 ? waits : null,
                    EffectiveSpanSeconds = span - GhostPlaybackLogic.TotalCutLength(cuts)
                        + GhostPlaybackLogic.TotalInsertLength(waits),
                },
            };
        }

        private static bool IsIn(TourPiece piece, OrbitSegment s)
            => !(piece.HasEntry && s.startUT < piece.EntryUT) && !(piece.HasExit && s.startUT >= piece.ExitUT);

        // An arc in the recorded time it takes the place of: the start of it as it is after the ship left, the end
        // as it is before the ship arrives, and between them a cut or a wait.
        private static void AddArc(
            TourPlan plan, TourAim aim, int a, List<LoopCut> cuts, List<LoopInsert> waits, List<OrbitSegment> drawn)
        {
            TourArc arc = plan.Arcs[a];
            double leftUT = aim.AnchorUT[a] + plan.Pieces[a].StaySeconds, arrivesUT = aim.AnchorUT[a + 1];
            double longer = arrivesUT - leftUT - arc.Seconds;
            double stops = arc.CoastMiddleUT, goesOn = arc.CoastMiddleUT;
            if (longer < 0.0)
            {
                stops = Math.Min(Math.Max(arc.CoastMiddleUT + 0.5 * longer, arc.StartUT), arc.EndUT + longer);
                goesOn = stops - longer;
                cuts.Add(new LoopCut { StartUT = stops, LengthSeconds = -longer });
            }
            else if (longer > 0.0)
            {
                stops = goesOn = WaitUT(arc, aim, a, longer);
                waits.Add(new LoopInsert { AtUT = stops, Seconds = longer, LapSeconds = longer, Holds = true });
            }
            AddStretch(plan, aim, a, leftUT, leftUT - arc.StartUT, arc.StartUT, stops + PastTheHoldSeconds, drawn);
            // While the clock stands the lookup finds the orbit before it.
            AddStretch(plan, aim, a, leftUT, arrivesUT - arc.EndUT,
                longer < 0.0 ? goesOn : goesOn + PastTheHoldSeconds, arc.EndUT, drawn);
        }

        // Where the clock stands in an arc that is longer than recorded: the middle of the coast, moved off the bend,
        // because the ship flies on along one orbit meanwhile. TourAimer.BendsInTheCoast leaves room on one side.
        private static double WaitUT(TourArc arc, TourAim aim, int a, double longer)
        {
            double bend = aim.Bend[a].HingeSeconds, waitsFrom = arc.CoastMiddleUT - arc.StartUT;
            if (aim.Hinge[a] == Vector3d.zero || waitsFrom >= bend || waitsFrom + longer <= bend)
                return arc.CoastMiddleUT;
            bool before = bend > longer, after = bend < arc.Seconds;
            double moved = before && (!after || waitsFrom - (bend - longer) <= bend - waitsFrom) ? bend - longer : bend;
            return arc.StartUT + moved;
        }

        // A stretch of recorded time in an arc, as one orbit, or two where the arc bends in it.
        private static void AddStretch(TourPlan plan, TourAim aim, int a, double leftUT, double liveMinusRecorded,
            double from, double until, List<OrbitSegment> drawn)
        {
            TwoBodyOrbit.TryCreate(aim.StartPos[a], aim.StartVel[a], plan.RootMu, leftUT, out TwoBodyOrbit orbit);
            if (aim.Hinge[a] != Vector3d.zero)
            {
                double bendsLiveUT = leftUT + aim.Bend[a].HingeSeconds, bendsUT = bendsLiveUT - liveMinusRecorded;
                if (bendsUT > from && bendsUT < until)
                {
                    drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, from, bendsUT));
                    from = bendsUT;
                }
                if (bendsUT <= from)
                    TwoBodyOrbit.TryCreate(aim.Bend[a].HingePos, aim.Bend[a].HingeVelOut, plan.RootMu, bendsLiveUT, out orbit);
            }
            if (until > from)
                drawn.Add(InRecordedTime(orbit, plan.Root, liveMinusRecorded, from, until));
        }

        private static OrbitSegment InRecordedTime(TwoBodyOrbit orbit, string root, double liveMinusRecorded, double from, double until)
        {
            orbit.Epoch -= liveMinusRecorded;
            return BallisticExtrapolator.CreateSegmentStoredFrame(orbit, root, from, until);
        }

        // Out of the last piece for good: on along the orbit the turned way out leads to.
        private static OrbitSegment FlownOn(TourPlan plan, TourAim aim, ITourBodies bodies)
        {
            int last = plan.Pieces.Count - 1;
            TourPiece piece = plan.Pieces[last];
            double leftUT = aim.AnchorUT[last] + piece.StaySeconds;
            bodies.Find(piece.Planet).StateAt(leftUT, out Vector3d position, out Vector3d velocity);
            TwoBodyOrbit.TryCreate(
                position + aim.Turn[last].Rotate(piece.ExitPos), velocity + aim.Turn[last].Rotate(piece.ExitVel),
                plan.RootMu, leftUT, out TwoBodyOrbit orbit);
            return InRecordedTime(
                orbit, plan.Root, leftUT - piece.ExitUT, piece.ExitUT, plan.FreeEnd[plan.FreeEnd.Count - 1].endUT);
        }
    }
}
