using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The second station a flight docks with round its target, after the one its arrival is timed to
    /// (<c>ReaimMissionPlan.ArrivalStationPid</c>): every launch waits docked at the first one until this one is where the
    /// way on to it leads. Plain data, pure.
    /// </summary>
    internal sealed class StationMetNext
    {
        internal uint Pid;
        /// <summary>The recordings of that station.</summary>
        internal HashSet<string> Recordings;
        /// <summary>It was moved or is gone: the flight docks where the recording has it.</summary>
        internal bool AsRecorded;
        /// <summary>The launches are timed so that each finds it in place.</summary>
        internal bool InPlaceAtEveryLaunch;
        internal StationLap Lap;
        /// <summary>How long after the recorded dock it passes its place, within half a lap.</summary>
        internal double LateSeconds;

        /// <summary>A stretch flown beside it.</summary>
        internal bool IsBeside(TrackSection section)
            => section.anchorVesselId == Pid
                || (section.anchorRecordingId != null && Recordings.Contains(section.anchorRecordingId));

        /// <summary>Both are the same station on the same orbit at the same time of its lap, or none. Pure.</summary>
        internal static bool Same(StationMetNext a, StationMetNext b, double withinSeconds)
            => a == null || b == null ? a == b
                : a.Pid == b.Pid && StationLap.Same(a.Lap, b.Lap) && System.Math.Abs(a.LateSeconds - b.LateSeconds) <= withinSeconds;
    }
}
