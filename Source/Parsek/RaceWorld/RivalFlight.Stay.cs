using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A rival's ship that stays docked for longer than can be written out at once: many samples a second for a year. It is on
    /// the station's own orbit then, which is as far off as it is docked from the station's middle, but for the minutes round
    /// the date that is shown: those have samples, written again as the clock goes on.
    /// </summary>
    internal sealed partial class RivalFlight
    {
        /// <summary>The most samples the stays of one launch are written with at once: a quarter of an hour low over Kerbin.</summary>
        internal const int MostStaySamples = 6000;
        /// <summary>And as many round the date that is shown, for one that lasts longer.</summary>
        internal const int NearSamples = 3000;
        /// <summary>A clock that is through them in fewer frames than this has none written: nobody sees a few metres then.</summary>
        internal const int FewestNearFrames = 60;
        private const double MostEarlySeconds = 30.0;

        private sealed class LongStay
        {
            internal Turned Part;
            internal StandingLoopBeside Beside;
            internal BesideStation At;
            internal OrbitSegment Orbit;
            internal double NearFromUT = double.NaN, NearUntilUT = double.NaN;
        }

        private List<LongStay> stays;

        /// <summary>
        /// Once a frame: writes the samples round <paramref name="ut"/> where they are wanted and not there. The lists stay the
        /// same ones, so nothing that was built for this copy has to go.
        /// </summary>
        /// <param name="frameSeconds">How far the clock went on since the last frame.</param>
        /// <returns>Whether it wrote any.</returns>
        internal bool KeepNear(double ut, double frameSeconds)
        {
            for (int i = 0; stays != null && i < stays.Count; i++)
            {
                LongStay stay = stays[i];
                // A little before it docks: only one ship has its samples written in a frame, and another may dock at the same date.
                double at = Math.Max(ut, stay.Part.FromUT);
                if (!(at < stay.Part.UntilUT) || at - ut > MostEarlySeconds)
                    continue;
                double step = LoopStationAnchor.BesideStepSeconds(stay.At.Orbit.GetPositionAtUT(at).magnitude, stay.At.Turns.GravParameter);
                double lasts = NearSamples * step;
                if (at >= stay.NearFromUT && (stay.NearUntilUT >= stay.Part.UntilUT || at < stay.NearUntilUT - 0.1 * lasts)
                    || !(Math.Abs(frameSeconds) * FewestNearFrames <= lasts))
                    continue;
                WriteNear(stay, Math.Max(stay.Part.FromUT, at - 0.1 * lasts), Math.Min(stay.Part.UntilUT, at + 0.9 * lasts));
                return true;
            }
            return false;
        }

        // The whole stay on the station's orbit, with nothing near yet. The samples at both its ends are what the parts beside it
        // are drawn towards.
        private bool TryAddStay(Turned part, StandingLoopBeside beside, in BesideStation station)
        {
            TrajectoryPoint? first = Docked(part, beside, station, part.FromUT), last = Docked(part, beside, station, part.UntilUT);
            if (!first.HasValue || !last.HasValue)
                return false;
            var stay = new LongStay { Part = part, Beside = beside, At = station, Orbit = station.Elements };
            bool isKnown = station.ToItsPath.x != 0f || station.ToItsPath.y != 0f || station.ToItsPath.z != 0f || station.ToItsPath.w != 0f;
            PlaceAt(beside.Places, part.RecordedFrom, out _, out Quaternion turned);
            stay.Orbit.orbitalFrameRotation = isKnown ? TrajectoryMath.PureMultiply(station.ToItsPath, turned) : default(Quaternion);
            stay.Orbit.isPredicted = false;
            AddPoint(first.Value);
            AddPoint(last.Value);
            stays = stays ?? new List<LongStay>();
            stays.Add(stay);
            AddOrbitOf(stay, orbitSegments.Count, part.FromUT, part.UntilUT);
            return true;
        }

        private static TrajectoryPoint? Docked(Turned part, StandingLoopBeside beside, in BesideStation station, double ut)
            => Beside(null, ref part, beside, station, part.RecordedFrom, ut, true, null);

        private int AddOrbitOf(LongStay stay, int at, double fromUT, double untilUT)
        {
            if (!(untilUT > fromUT))
                return at;
            OrbitSegment orbit = stay.Orbit;
            orbit.startUT = fromUT;
            orbit.endUT = untilUT;
            orbitSegments.Insert(at, orbit);
            return at + 1;
        }

        private void WriteNear(LongStay stay, double fromUT, double untilUT)
        {
            double from = stay.Part.FromUT, until = stay.Part.UntilUT;
            List<TrajectoryPoint> frames = null;
            int section = trackSections.FindIndex(s => s.startUT == stay.NearFromUT && s.endUT == stay.NearUntilUT);
            if (section >= 0)
            {
                frames = trackSections[section].frames;
                trackSections.RemoveAt(section);
            }
            frames = Emptied(frames, NearSamples + 1);
            double lasts = untilUT - fromUT, wide = Math.Min(stay.At.Orbit.GetPositionAtUT(fromUT).magnitude, stay.At.Orbit.GetPositionAtUT(untilUT).magnitude);
            // Nearer the body on a stretched orbit the steps are shorter; never more than there are at once.
            int steps = (int)Math.Max(1.0, Math.Min(MostStaySamples, Math.Ceiling(lasts / LoopStationAnchor.BesideStepSeconds(wide, stay.At.Turns.GravParameter))));
            for (int i = 0; i <= steps; i++)
            {
                TrajectoryPoint? sample = Docked(stay.Part, stay.Beside, stay.At, i == steps ? untilUT : fromUT + lasts * i / steps);
                if (sample.HasValue)
                    frames.Add(sample.Value);
            }
            stay.NearFromUT = fromUT;
            stay.NearUntilUT = untilUT;

            int first = FirstAt(points, from), end = FirstAt(points, until);
            while (first < end && !(points[first].ut > from))
                first++;
            points.RemoveRange(first, end - first);
            points.InsertRange(first, frames.FindAll(p => p.ut > from && p.ut < until));

            section = 0;
            while (section < trackSections.Count && trackSections[section].startUT < fromUT)
                section++;
            trackSections.Insert(section, new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, startUT = fromUT, endUT = untilUT,
                frames = frames, checkpoints = new List<OrbitSegment>(),
            });

            orbitSegments.RemoveAll(o => o.startUT >= from && o.endUT <= until);
            int at = 0;
            while (at < orbitSegments.Count && orbitSegments[at].startUT < from)
                at++;
            at = AddOrbitOf(stay, at, from, fromUT);
            AddOrbitOf(stay, at, untilUT, until);
        }
    }
}
