using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// Where a ship leaves another one that is on its way (route-and-loop-rules.md, "Flights past other planets"): in one
    /// launch the other one is at a certain place then, and nothing of that may be chosen. Near a planet the first piece of
    /// the ship is the rest of what it flew there, turned as the other one's; round the common parent that piece is a point
    /// on the other one's way. From there on it aims its arcs and times its pieces as any ship does.
    /// </summary>
    internal sealed class TourParting
    {
        /// <summary>What the body is called that stands for the other ship round the common parent.</summary>
        internal const string PointName = "(parting)";

        /// <summary>The live time of the anchor of the first piece.</summary>
        internal double AnchorUT { get; private set; }
        /// <summary>How the first piece is turned, null for a point.</summary>
        internal TrajectoryMath.AxisTurn? Turn { get; private set; }
        /// <summary>The live time the ships part.</summary>
        internal double LiveUT { get; private set; }
        private TourBody point;

        internal ITourBodies WithThePoint(ITourBodies bodies)
        {
            if (point == null)
                return bodies;
            var with = new TourBodyMemo(bodies);
            with.Add(point);
            return with;
        }

        /// <summary>The first piece of a ship that parts on <paramref name="recorded"/>, at its start.</summary>
        internal static TourStationVisit AtThePoint(in OrbitSegment recorded, double mu, string root)
        {
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(recorded, mu, out TwoBodyOrbit orbit);
            return TourStationVisit.PartingFrom(TourStation.OnItsWay(PointName, root, orbit), recorded.startUT, mu);
        }

        /// <summary>
        /// Where a launch of the other ship is at <paramref name="recordedUT"/>, for the ship of <paramref name="plan"/> that
        /// leaves it then. Null when that launch has no place there. Pure.
        /// </summary>
        internal static TourParting From(TourPlan otherPlan, TourLaunch other, double recordedUT, TourPlan plan)
        {
            TourPiece first = plan.Pieces[0];
            if (first.Station == null)
            {
                int at = otherPlan.PieceAt(recordedUT);
                if (at < 0 || otherPlan.Pieces[at].Planet != first.Planet)
                    return null;
                double partsUT = other.Aim.AnchorUT[at] + otherPlan.Pieces[at].PlayedSinceAnchor(recordedUT);
                foreach (TourLaunch.TurnedPart part in other.Parts)
                    if (recordedUT >= part.FromUT && recordedUT <= part.UntilUT)
                        return new TourParting { LiveUT = partsUT, AnchorUT = partsUT + first.ExitUT - recordedUT, Turn = part.Turn };
                return null;
            }
            // The orbit the ship is on then. In a hole of its record that is the one it goes on with, read back; after a time
            // the launch leaves out it is the start of the next.
            OrbitSegment? on = null, before = null;
            foreach (OrbitSegment s in other.Segments)
                if (s.bodyName == otherPlan.Root && s.endUT > recordedUT && (!on.HasValue || s.startUT < on.Value.startUT))
                    on = s;
                else if (s.bodyName == otherPlan.Root && s.endUT <= recordedUT && (!before.HasValue || s.endUT > before.Value.endUT))
                    before = s;
            if (!on.HasValue || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(on.Value, otherPlan.RootMu, out TwoBodyOrbit orbit))
                return null;
            orbit.Epoch += on.Value.aimedClockSeconds;
            const double SameClockSeconds = 1e-3;
            bool hole = before.HasValue && System.Math.Abs(before.Value.aimedClockSeconds - on.Value.aimedClockSeconds) < SameClockSeconds;
            double liveUT = (hole ? recordedUT : System.Math.Max(recordedUT, on.Value.startUT)) + on.Value.aimedClockSeconds;
            return new TourParting
            {
                LiveUT = liveUT, AnchorUT = liveUT,
                point = new TourBody { Name = PointName, Parent = otherPlan.Root, Orbit = orbit },
            };
        }
    }
}
