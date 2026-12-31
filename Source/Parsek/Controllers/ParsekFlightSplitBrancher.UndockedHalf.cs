using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The half with no command part and no kerbal (a fuel depot, a station module) that undocks
    // from the recorded ship. The ship's own recording is not cut: its recorder resumes, so what
    // reads the flight as one stretch (a supply route's stay at a dead depot, a loop) sees no
    // Undock branch. The half gets a debris recording beside it, as a decoupled stage does.
    internal sealed partial class ParsekFlightSplitBrancher
    {
        /// <summary>What the leaving half looked like in the undock itself: the branch runs one frame later,
        /// when the two halves have already moved apart.</summary>
        internal sealed class UndockedHalf
        {
            internal uint VesselPid;
            internal double UT;
            internal ConfigNode Snapshot;
            internal TrajectoryPoint? Pose;
        }

        // Halves with no command part an undock let go, until ProcessBreakupEvent marks the
        // recording of each: the one RecordUndockedHalf writes, and every further one that left in
        // the frame of another split (TryFeedConcurrentUndockToCoalescer).
        private readonly HashSet<uint> undockedHalfPids = new HashSet<uint>();

        /// <summary>
        /// The leaving half at its split time, or null for one that gets a branch of its own
        /// (<see cref="ParsekFlight.ShouldRecordAsOwnBranch(Vessel)"/>), whose snapshot the branch takes.
        /// </summary>
        private static UndockedHalf CaptureUndockedHalf(Vessel newVessel, TrajectoryPoint? undockRootPartSeed)
        {
            if (ParsekFlight.ShouldRecordAsOwnBranch(newVessel))
                return null;
            double ut = Planetarium.GetUniversalTime();
            return new UndockedHalf
            {
                VesselPid = newVessel.persistentId,
                UT = ut,
                Snapshot = FlightRecorder.TryBackupSnapshot(newVessel),
                Pose = undockRootPartSeed
                    ?? BackgroundRecorder.CreateAbsoluteTrajectoryPointFromVessel(
                        newVessel, ut, preferRootPartSurfacePose: true),
            };
        }

        /// <summary>
        /// Gives the leaving half its debris recording, parented to the recording of the ship it left. Called
        /// after the ship's recorder resumed. The undock is written as a separation of its own, at once: another
        /// separation in the same coalescing window would take its UNDOCK cause away, and with it the ruling that
        /// a piece undocked on purpose is recorded whatever its size. What the window already held is written
        /// first. Nothing else sees the half: OnVesselsUndocking consumed the joint-break check. False when
        /// there is nothing to write it to.
        /// </summary>
        internal bool RecordUndockedHalf(UndockedHalf half, uint undockedPartPid)
        {
            if (half == null || host.crashCoalescer == null || host.activeTree == null)
            {
                ParsekLog.Warn("Coalescer",
                    $"Undocked half not recorded: captured={half != null} coalescer={host.crashCoalescer != null} " +
                    $"tree={host.activeTree != null}");
                return false;
            }
            FlushPendingSplits("undock of a half with no command part", excludePidB: half.VesselPid);
            ParsekLog.Info("Coalescer",
                $"Undocked half with no command part gets its own recording: childPid={half.VesselPid} " +
                $"parentRec={host.activeTree.ActiveRecordingId ?? "(none)"} " +
                $"ut={half.UT.ToString("F2", CultureInfo.InvariantCulture)} port={undockedPartPid} " +
                $"preSnapshot={half.Snapshot != null} pose={half.Pose.HasValue}");
            host.crashCoalescer.OnSplitEvent(
                half.UT, half.VesselPid, childHasController: false,
                splitCause: "UNDOCK",
                preSnapshot: half.Snapshot,
                preTrajectoryPoint: half.Pose,
                decouplerPartId: undockedPartPid);
            host.recorder?.RegisterHighFidelityProximityVessel(half.VesselPid, half.UT, "split-child-proximity");
            undockedHalfPids.Add(half.VesselPid);
            try
            {
                return EmitPendingSplitNow("undock of a half with no command part", null);
            }
            finally
            {
                undockedHalfPids.Remove(half.VesselPid);
            }
        }
    }
}
