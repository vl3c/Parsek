namespace Parsek
{
    internal static partial class GhostMapPresence
    {
        /// <summary>
        /// Entries held across frames by the ghost map presence's own per-ghost tables (the
        /// per-frame scratch sets excluded), summed. Read-only; the automation <c>MemoryProbe</c>
        /// verb logs it so a soak lane sees a table that keeps an entry for every ghost it
        /// ever drew. The registered ghost vessel count is reported on its own
        /// (<see cref="RegisteredGhostMapVesselCount"/>).
        /// </summary>
        internal static long CountRetainedMapStateEntries()
        {
            long n = 0;
            n += lastKnownByRecordingIndex.Count;
            n += lastKnownByChainPid.Count;
            n += ghostsWithSuppressedIcon.Count;
            n += lastPolylineOwningRealTimePerPid.Count;
            n += ghostParkingConicLineHoldUntilUT.Count;
            n += vesselsByChainPid.Count;
            n += vesselsByRecordingIndex.Count;
            n += vesselPidToRecordingIndex.Count;
            n += overlapInstanceVessels.Count;
            n += overlapCopyByPid.Count;
            n += overlapReseedDeclinedByPid.Count;
            n += boundaryOverlapSecondaryPids.Count;
            n += trackingStationStateVectorOrbitTrajectories.Count;
            n += trackingStationStateVectorCachedIndices.Count;
            n += activeReFlyDeferredStateVectorGhostSessions.Count;
            n += vesselPidToRecordingId.Count;
            n += ghostOrbitLoopShiftedPids.Count;
            n += loopShiftedEdgeSpentPids.Count;
            n += nextConicStartUTByPid.Count;
            n += ghostOrbitEpochShift.Count;
            n += ghostOrbitAimedClock.Count;
            n += ghostOrbitLiveClockEpoch.Count;
            n += ghostIconDrivePropagation.Count;
            n += ghostNoBoundsSuppressLastFrame.Count;
            n += chainTipSegmentsCache.Count;
            n += flightPendingMapVessels.Count;
            n += flightSoiGapStateVectorExpectedBodies.Count;
            n += flightLastMapOrbitByIndex.Count;
            n += flightTerminalMapRetentionLoggedIds.Count;
            n += flightChainMapOwner.Count;
            n += flightStateVectorOrbitTrajectories.Count;
            n += flightStateVectorCachedIndices.Count;
            return n;
        }
    }
}
