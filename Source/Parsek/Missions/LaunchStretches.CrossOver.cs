using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // A ship that was on its way when its station was pushed goes over to its new path (PathCrossOver, route-and-loop-rules.md
    // section 6). Its owner sees it on arcs between the two paths, and they are told as orbits of that launch alone.
    internal sealed partial class LaunchStretchReader
    {
        // Less is not told: a station moves its ships by as much whenever a visit shakes it, and each of those would write the loop anew.
        private const double ToldMeters = 200.0;

        private readonly Dictionary<int, PathCrossOver> crossOvers = new Dictionary<int, PathCrossOver>();

        private bool tellsWaysOver;

        private bool GoesOver => crossOvers.Values.Any(over => over != null);

        private PathCrossOver CrossOverOf(int index)
        {
            if (!tellsWaysOver)
                return null;
            if (crossOvers.TryGetValue(index, out PathCrossOver known))
                return known;
            PathCrossOver over = GhostPlaybackLogic.UnitMemberOverlaps(unit) ? null : units.BesideStations?.CrossOverOf(index, unit.Launches.LaunchUT(launch));
            return crossOvers[index] = over?.GapMeters > ToldMeters ? over : null;
        }

        private void AddCrossOver(int index, List<double> changes)
        {
            PathCrossOver over = CrossOverOf(index);
            if (over == null)
                return;
            changes.AddRange(over.Changes());
            changes.Sort();
        }

        // A sample moved by less than this is told where it was recorded, and one is on an orbit that is this close to it.
        private const double SamePlaceMeters = 1.0;

        /// <summary>What was flown without time warp on a coast that is another one on this launch has samples, and the game puts them
        /// onto that coast (<see cref="AimedCoast"/>, <see cref="PathCrossOver"/>): they are told to be on it, for another game has them
        /// where they were recorded. The way over comes last, also on a coast that is aimed at a station. False where the ground a turn
        /// is said over is not known.</summary>
        private bool TryLookOnItsCoast(int index, IPlaybackTrajectory leaving, in LoopTurnBack turn, in BodyFixedTurn shift, double ut, double at, ref ShownAt look)
        {
            PathCrossOver over = CrossOverOf(index);
            bool goesOver = over?.OrbitAt(leaving.OrbitSegments, at).HasValue == true;
            IPlaybackTrajectory drawn = over?.TrajectoryOf(leaving) ?? leaving;
            Recording flown = rows[index].Flown;
            string body = look.Body;
            TrajectoryMath.BoundaryFrame.BodyRotation? ground = Stations?.BodyRotationOf(body);
            if (refusal != null || (!goesOver && (look.On.HasValue || look.AtStation != null)) || !ground.HasValue || ReferenceEquals(drawn.TrackSections, flown.TrackSections)
                || !TrySampleAt(drawn.TrackSections, at, out TrajectoryPoint now) || !TrySampleAt(flown.TrackSections, at, out TrajectoryPoint then) || now.ut != then.ut
                || now.bodyName != body || then.bodyName != body)
                return true;
            Vector3d place = StationLeaveCoast.Lift(now, ground.Value);
            if ((!goesOver && (place - StationLeaveCoast.Lift(then, ground.Value)).magnitude < SamePlaceMeters)
                || !TryFindOrbit(drawn.OrbitSegments, at, out OrbitSegment coast) || coast.bodyName != body)
                return true;
            // As it is drawn from the orbit, with the turn of that; the samples have their own.
            ReadOnOrbit(drawn, coast, at, turn, out _, out _, out BodyFixedTurn onOrbit);
            // The orbits of a launch are handed out turned already, and so are the samples it moves.
            if (!TryReadTilt(turn, onOrbit, body, at, true, out TrajectoryMath.AxisTurn? tilt) || !TryReadTilt(turn, shift, body, at, true, out TrajectoryMath.AxisTurn? tiltOfSamples))
                return false;
            if (tilt.HasValue)
                coast = tilt.Value.Turn(coast);
            double perSecond = look.DegreesPerSecond;
            double TurnOf(double seconds) => Math.IEEERemainder((ut - at - seconds) * perSecond, 360.0);
            Vector3d About(Vector3d at0, double degrees) => TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), degrees).Rotate(at0);
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, ground.Value.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit)
                || !((About(orbit.GetPositionAtUT(now.ut), TurnOf(onOrbit.Seconds)) - About(tiltOfSamples?.Rotate(place) ?? place, TurnOf(shift.Seconds))).magnitude
                    < (goesOver ? ToldMeters : SamePlaceMeters)))
                return true;
            look.On = coast;
            look.TurnDegrees = TurnOf(onOrbit.Seconds);
            look.Tilt = null;
            look.AtStation = null;
            return true;
        }

        // The last sample up to that date, or the first one, of the section that has it.
        private static bool TrySampleAt(List<TrackSection> sections, double at, out TrajectoryPoint sample)
        {
            sample = default(TrajectoryPoint);
            int s = TrajectoryMath.FindTrackSectionForUT(sections, at);
            List<TrajectoryPoint> samples = s < 0 || sections[s].referenceFrame != ReferenceFrame.Absolute ? null : sections[s].frames;
            if (samples == null || samples.Count == 0)
                return false;
            int low = 0, high = samples.Count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (samples[middle].ut <= at) low = middle; else high = middle - 1;
            }
            sample = samples[low];
            return true;
        }
    }
}
