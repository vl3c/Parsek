using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The watched ghost's map vessel while a watch hold keeps the ghost coasting past the end of a
    // recording whose vessel flies on (todo WATCH-HOLD-FAMILY-LEFTOVERS). Nothing recorded covers the
    // head there, so each ordinary pass would remove the vessel (the conic and placed passes) or pin
    // it on the last recorded point (the state-vector pass).
    internal static partial class GhostMapPresence
    {
        /// <summary>
        /// Serves the watched end-orbit hold before the lifecycle passes run. While it lasts, the
        /// recording's map vessel is parked on the orbit the ghost is drawn on and leaves every
        /// store the passes iterate. On release a vessel still there goes back as a Placed one,
        /// whose pass (later this frame) puts it on the conic or state vector that covers the head,
        /// or removes it when its life is over.
        /// </summary>
        internal static void ServeWatchedEndOrbitHold(WatchedEndOrbitMapHold hold, double currentUT)
        {
            if (hold == null)
                return;
            if (hold.Released)
            {
                HandBackWatchedEndOrbitVessel(hold, currentUT);
                return;
            }
            int idx = hold.Index;
            if (!vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null)
            {
                ParsekLog.VerboseRateLimited(Tag, "watched-end-orbit-no-vessel-" + (hold.RecordingId ?? "(null)"),
                    string.Format(CultureInfo.InvariantCulture,
                        "Watched ghost's end orbit has no map vessel to park: rec={0} idx={1} ut={2:F2}",
                        hold.RecordingId ?? "(null)", idx, currentUT), 5.0);
                return;
            }
            if (vessel.orbitDriver == null || FindBodyByName(hold.Segment.bodyName) == null)
            {
                // Left to the ordinary passes: out of their stores it would keep its old orbit for good.
                ParsekLog.WarnRateLimited(Tag, "watched-end-orbit-no-apply-" + (hold.RecordingId ?? "(null)"),
                    string.Format(CultureInfo.InvariantCulture,
                        "Watched ghost's end orbit cannot be applied: rec={0} idx={1} pid={2} body={3} hasDriver={4}",
                        hold.RecordingId ?? "(null)", idx, vessel.persistentId, hold.Segment.bodyName ?? "(none)",
                        vessel.orbitDriver != null), 5.0);
                return;
            }
            flightPlacedMapVessels.Remove(idx);
            flightLastMapOrbitByIndex.Remove(idx);
            flightStateVectorOrbitTrajectories.Remove(idx);
            flightSoiGapStateVectorExpectedBodies.Remove(idx);
            uint pid = vessel.persistentId;
            if (!NeedsWatchedEndOrbitPark(hold.ParkedPid, pid,
                    ghostOrbitBounds.ContainsKey(pid) || ghostBodyFrameOrbitBounds.ContainsKey(pid),
                    placedCarrierGhostPids.Contains(pid)))
                return;

            bool first = hold.ParkedPid != pid;
            ClearGhostVesselPlaced(idx, TrackingStationGhostSource.TerminalOrbit, currentUT);
            ReleasePlacedFinalPoseHold(idx, "watched-end-orbit");
            ApplyOrbitToVessel(vessel, hold.Segment,
                string.Format(ic, "recording #{0} watched end orbit", idx), 0.0);
            DropStoredOrbitWindow(pid);
            hold.ParkedPid = pid;
            string line = string.Format(CultureInfo.InvariantCulture,
                "Map vessel parked on the watched ghost's end orbit: rec={0} idx={1} pid={2} body={3} " +
                "sma={4:F0} ecc={5:F4} ut={6:F2} endUT={7:F2} orbit={8}",
                hold.RecordingId ?? "(null)", idx, pid, hold.Segment.bodyName ?? "(none)",
                hold.Segment.semiMajorAxis, hold.Segment.eccentricity, currentUT, hold.EndUT,
                hold.Source ?? "(none)");
            if (first)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.VerboseRateLimited(Tag, "watched-end-orbit-repark-" + pid.ToString(ic),
                    line + " (written over since, parked again)", 5.0);
        }

        /// <summary>
        /// PURE: the vessel is not parked yet (another vessel, or none, was), or something wrote an
        /// orbit window or the carrier mode back on it, either of which hides or moves its line.
        /// </summary>
        internal static bool NeedsWatchedEndOrbitPark(uint parkedPid, uint vesselPid, bool hasStoredBounds, bool isPlaced)
        {
            return parkedPid != vesselPid || hasStoredBounds || isPlaced;
        }

        private static void HandBackWatchedEndOrbitVessel(WatchedEndOrbitMapHold hold, double currentUT)
        {
            uint pid = hold.ParkedPid;
            hold.ParkedPid = 0u;
            if (pid == 0u)
                return;
            // By pid: the committed index can have moved, and a chain handoff can have given the
            // vessel to the next recording, which then owns it.
            bool ours = TryGetCommittedTrajectoryForPid(pid, out IPlaybackTrajectory traj, out int idx)
                && traj != null
                && string.Equals(traj.RecordingId, hold.RecordingId, StringComparison.Ordinal)
                && vesselsByRecordingIndex.ContainsKey(idx);
            if (ours)
            {
                flightPlacedMapVessels[idx] = new PendingMapVessel(
                    traj, allowSoiGapStateVectorFallback: false, expectedSoiGapBody: null);
                MarkGhostVesselPlaced(idx, "watched-end-orbit-released", currentUT);
            }
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Map vessel released from the watched ghost's end orbit: rec={0} pid={1} idx={2} ut={3:F2} {4}",
                hold.RecordingId ?? "(null)", pid, idx, currentUT,
                ours ? "handed back to the lifecycle" : "nothing to hand back (removed, or another recording's now)"));
        }

        // A map vessel with no stored window draws its whole orbit at the game clock. The Director's seed of
        // the frame before goes too: it reads fresh for two more frames, and with no window left the line
        // patch takes that for an orbit that is being replaced and hides line and icon.
        private static void DropStoredOrbitWindow(uint pid)
        {
            ghostOrbitBounds.Remove(pid);
            ghostBodyFrameOrbitBounds.Remove(pid);
            ghostOrbitLoopShiftedPids.Remove(pid);
            ghostOrbitEpochShift.Remove(pid);
            ghostOrbitLiveClockEpoch.Remove(pid);
            ghostIconDrivePropagation.Remove(pid);
            Parsek.MapRender.ShadowRenderDriver.DropStockConicSeedOfEarlierFrame(pid, MapRenderTrace.CurrentFrameCount());
        }
    }
}
