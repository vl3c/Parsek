using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Pure core of the <c>SpawnTailPlacement</c> in-game cell
    /// (<see cref="SpawnTailPlacementInGameTests"/>): is a spawned vessel on the orbit its
    /// recording's last coast frames were flown on? The live orbit is run BACK to each recorded
    /// frame's UT and compared with the recorded latitude, longitude and altitude there, so the
    /// answer reads the recorded frames alone: neither the stored terminal orbit (which can be
    /// older than those frames) nor the code that built the spawn orbit is asked.
    /// </summary>
    internal static class SpawnTailPlacement
    {
        /// <summary>Far above what a spawn on the flown orbit reads (tens of metres after an hour)
        /// and far below a spawn turned by the planet (about 200 m for each second waited over
        /// Kerbin) or put on the orbit from before the last burn.</summary>
        internal const double MaxMissMeters = 500.0;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// The coast frames a recording ends with: those of its last track section when that one
        /// is an Absolute ExoBallistic section on <paramref name="bodyName"/>; null otherwise
        /// (nothing to compare against).
        /// </summary>
        internal static List<TrajectoryPoint> TailFrames(Recording rec, string bodyName)
        {
            if (rec?.TrackSections == null || rec.TrackSections.Count == 0)
                return null;
            TrackSection last = rec.TrackSections[rec.TrackSections.Count - 1];
            if (last.referenceFrame != ReferenceFrame.Absolute
                || last.environment != SegmentEnvironment.ExoBallistic
                || last.frames == null || last.frames.Count == 0)
                return null;
            for (int i = 0; i < last.frames.Count; i++)
                if (!string.Equals(last.frames[i].bodyName, bodyName, StringComparison.Ordinal))
                    return null;
            return last.frames;
        }

        /// <summary>
        /// The body-fixed longitude at <paramref name="ut"/> of a place whose longitude over the
        /// body as it is turned NOW is <paramref name="longitudeNowDeg"/>. Stock places a past UT
        /// in the world axes of now, and the ground under it has turned on since.
        /// </summary>
        internal static double LongitudeAtUT(double longitudeNowDeg, double nowUT, double ut,
            bool rotates, double rotationPeriod)
        {
            double turned = rotates && Math.Abs(rotationPeriod) > double.Epsilon
                ? 360.0 * (nowUT - ut) / rotationPeriod
                : 0.0;
            return LeafVesselPlacement.WrapDeg(longitudeNowDeg + turned);
        }

        /// <summary>Straight-line distance in metres between two body-fixed places.</summary>
        internal static double MissMeters(double lat1Deg, double lon1Deg, double alt1,
            double lat2Deg, double lon2Deg, double alt2, double radius)
        {
            Vector3d a = UnrecordedCoastBridge.SurfaceYup(lat1Deg, lon1Deg, alt1, radius);
            Vector3d b = UnrecordedCoastBridge.SurfaceYup(lat2Deg, lon2Deg, alt2, radius);
            return (a - b).magnitude;
        }

        /// <summary>One line for each compared vessel. <paramref name="sinceTailSeconds"/> is the
        /// time since the last recorded frame, <paramref name="missMeters"/> the worst frame's.</summary>
        internal static string FormatLine(string recordingId, string vesselName, uint pid, string body,
            int frames, double sinceTailSeconds, double missMeters)
        {
            return string.Format(IC,
                "SpawnTailPlacement: rec={0} vessel='{1}' pid={2} body={3} frames={4} sinceTailS={5:F1} "
                + "missM={6:F1} verdict={7}",
                recordingId, vesselName, pid, body, frames, sinceTailSeconds, missMeters,
                IsOnFlownOrbit(missMeters) ? "ok" : "off-flown-orbit");
        }

        internal static bool IsOnFlownOrbit(double missMeters) => missMeters <= MaxMissMeters;

        /// <summary>The summary a lane pins.</summary>
        internal static string FormatSummary(string scene, int compared, int ok, int bad, int absent,
            int noTail)
        {
            return string.Format(IC,
                "SpawnTailPlacement summary: scene={0} compared={1} ok={2} bad={3} absent={4} noTail={5}",
                scene, compared, ok, bad, absent, noTail);
        }
    }
}
