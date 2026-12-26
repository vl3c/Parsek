using System;
using System.Collections.Generic;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The way in to a station's dock for a recording that has no station beside the ship: one flown before Parsek kept
    /// it, or to a station that was put there at the last moment. The arrival is turned to where the station is, but on
    /// a slightly stretched orbit the station is some kilometres higher or lower there (<see
    /// cref="Reaim.StationLap.MaxMissShare"/>), and near a station in its place the ship is drawn relative to it
    /// (docs/dev/route-and-loop-rules.md, "Ghosts for loops, real ships for routes"). So the ship's place beside the
    /// station is worked out from its own samples and the station's orbit, over the last quarter of a lap, and the
    /// hand-over of a re-anchored approach takes it onto the live one. A recording that has the station relative to the
    /// ship (<see cref="StationApproachInversion"/>) has it for the last seconds alone: it is guided the same way until then.
    /// </summary>
    internal static class StationApproachGuide
    {
        /// <summary>The share of a lap before the dock that is guided, and the share before that the ship's own path is
        /// left untouched on (<see cref="LoopStationAnchor.ComputeReanchoredStretches"/> splits both in three).</summary>
        private const double LapShare = 0.375;

        private const int Samples = 120;
        private const double ManySeconds = 3600.0;

        /// <summary>Whether a plan is one to guide: it has no place beside the station, or for the last seconds only.</summary>
        /// <param name="besideFromUT">Of a station round the Sun: when the ship is drawn beside it from
        /// (<see cref="Reaim.TourStationVisit"/>). What was recorded in that space leads to where the station was then, so every
        /// such approach is guided. NaN for any other station.</param>
        internal static bool Guides(LoopStationApproachPlan plan, double besideFromUT = double.NaN)
            => plan != null && !plan.AsRecorded && !plan.FramesAlongOrbit
                && (!double.IsNaN(besideFromUT) || plan.Mode == StationApproachMode.TimingOnly || plan.IsTurnedRound);

        /// <summary>Gives such a plan its frames along the station's orbit.
        /// False, with the plan untouched, when the ship's own path does not say where it was.</summary>
        /// <param name="station">The live station's stored orbit, and <paramref name="passUT"/> when it passes the place
        /// of the dock (NaN: when it is nearest to it).</param>
        internal static bool TryApply(
            LoopStationApproachPlan plan, Recording carrier, double windowStartUT, in OrbitSegment station, double passUT,
            Func<string, BodyRotation?> bodies, double besideFromUT = double.NaN)
        {
            if (!Guides(plan, besideFromUT) || carrier == null
                || !StationMeetingPointMath.TryShipAt(carrier, plan.DockUT, bodies, out StationMeetingPoint dock)
                || dock.BodyName != station.bodyName || !(bodies(dock.BodyName) is BodyRotation planet)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(station, planet.GravParameter, out TwoBodyOrbit orbit))
                return false;
            if (double.IsNaN(passUT))
            {
                if (!StationOrbitMatch.TryNearestPoint(orbit, dock.Inertial, out double at, out _, out _))
                    return false;
                passUT = StationOrbitMatch.PassUTNearest(orbit, at, plan.DockUT);
            }
            if (!double.IsNaN(besideFromUT))
                passUT = StationOrbitMatch.RefinePassUT(orbit, dock.Inertial, passUT);
            // The lap by the place of the dock, which is recorded: the live orbit's own changes from one reading to
            // the next, and the plan would read as another approach each time.
            double radius = dock.Inertial.magnitude;
            double lap = 2.0 * Math.PI * Math.Sqrt(radius * radius * radius / planet.GravParameter);
            double from = Math.Max(double.IsNaN(besideFromUT) ? plan.DockUT - LapShare * lap : besideFromUT, windowStartUT);
            List<TrajectoryPoint> frames = ReadFrames(carrier, orbit, from, plan.DockUT, passUT, dock, bodies, !double.IsNaN(besideFromUT));
            if (frames.Count < 2
                || !LoopStationAnchor.ComputeReanchoredStretches(
                    frames[0].ut, windowStartUT, plan.DockUT, out double meetingUT, out double handOverEndUT))
                return false;
            plan.Mode = StationApproachMode.LiveApproach;
            plan.RampStartUT = Math.Max(windowStartUT, plan.RampStartUT - (plan.MeetingUT - meetingUT));
            plan.MeetingUT = meetingUT;
            plan.HandOverEndUT = handOverEndUT;
            if (plan.SectionIndex >= 0)
            {
                // The ship is drawn on its own path, and no section of it is the station's any more.
                plan.BesideFrames = plan.IsReanchored ? plan.ReanchoredFrames
                    : LoopStationAnchor.CollectRunFrames(carrier.TrackSections, plan.SectionIndex, plan.RunLastSectionIndex);
                plan.ReanchoredFrom = "its own path, then " + plan.ReanchoredFrom;
                plan.IsTurnedRound = false;
                plan.SectionIndex = plan.LastSectionIndex = -1;
                plan.SectionStartUT = plan.SectionEndUT = double.NaN;
            }
            else
                plan.ReanchoredFrom = "its own path";
            plan.ReanchoredFrames = frames;
            plan.FramesAlongOrbit = true;
            return true;
        }

        // From the dock back, as far as the ship's own path goes. The orbit passes the dock some metres off, and the
        // ship was at the station there: the frames end on it.
        private static List<TrajectoryPoint> ReadFrames(
            Recording ship, in TwoBodyOrbit station, double fromUT, double dockUT, double passUT,
            in StationMeetingPoint dock, Func<string, BodyRotation?> bodies, bool closerAtTheDock)
        {
            var frames = new List<TrajectoryPoint>();
            Vector3d atDock = Vector3d.zero;
            for (int k = 0; k <= Samples; k++)
            {
                // Round the Sun: hours before the dock the ship drifts in, at the end it brakes: there the samples are close together.
                double before = dockUT - fromUT, ut = dockUT - (closerAtTheDock && before > ManySeconds ? Math.Pow(1.0 + before, (double)k / Samples) - 1.0 : before * k / Samples);
                if (!StationMeetingPointMath.TryShipAt(ship, ut, bodies, out StationMeetingPoint at) || at.BodyName != dock.BodyName)
                    break;
                station.GetStateAtUT(passUT + (ut - dockUT), out Vector3d position, out Vector3d velocity);
                if (!OrbitAxes.TryInto(position, velocity, at.Inertial - position, out Vector3d along))
                    break;
                if (k == 0)
                    atDock = along;
                along -= atDock;
                frames.Add(new TrajectoryPoint
                {
                    ut = ut, latitude = along.x, longitude = along.y, altitude = along.z,
                    rotation = UnityEngine.Quaternion.identity, bodyName = dock.BodyName,
                });
            }
            frames.Reverse();
            return frames;
        }
    }
}
