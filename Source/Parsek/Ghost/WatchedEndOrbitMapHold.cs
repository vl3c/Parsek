namespace Parsek
{
    /// <summary>
    /// The map side of a watch hold past the end of a recording whose vessel flies on (no ending,
    /// Docked, Boarded) in a clear orbit: the ghost coasts on <see cref="Segment"/>, and the map
    /// vessel is kept on that same orbit (<c>GhostMapPresence.ServeWatchedEndOrbitHold</c>). The
    /// playback host starts and releases it; the map lifecycle parks the vessel and hands it back.
    /// </summary>
    internal sealed class WatchedEndOrbitMapHold
    {
        public string RecordingId;
        /// <summary>The recording's committed index this frame (the host refreshes it).</summary>
        public int Index;
        public double EndUT;
        public OrbitSegment Segment;
        public string Source;
        /// <summary>The hold is over: the lifecycle hands the parked vessel back on its next run.</summary>
        public bool Released;
        /// <summary>The map vessel parked on <see cref="Segment"/>; 0 before the park and after the hand-back.</summary>
        public uint ParkedPid;

        /// <summary>What the host does with the hold this frame.</summary>
        internal enum Step
        {
            /// <summary>No hold, none wanted.</summary>
            None = 0,
            /// <summary>Start one.</summary>
            Start = 1,
            /// <summary>Keep the one there is.</summary>
            Keep = 2,
            /// <summary>Mark it over; the lifecycle hands the map vessel back this frame.</summary>
            Release = 3,
            /// <summary>Over and handed back: forget it.</summary>
            Forget = 4,
        }

        /// <summary>
        /// PURE: a watched ghost held past the end of a recording that flies on in a clear orbit
        /// keeps its map vessel on that orbit. A loop replay never does: its map vessel runs on the
        /// loop's clock, for which the game clock past the recorded end says nothing.
        /// </summary>
        internal static bool IsWanted(bool watchedGhostHeld, bool pastEnd, bool endsFlyingOnClearOrbit, bool loopReplay)
        {
            return watchedGhostHeld && pastEnd && endsFlyingOnClearOrbit && !loopReplay;
        }

        /// <summary>
        /// PURE: the step for the current hold. Another recording's hold is released first and the
        /// new one starts a frame later, so one map vessel is never parked for two recordings.
        /// </summary>
        internal static Step DecideStep(WatchedEndOrbitMapHold current, bool wanted, string recordingId)
        {
            if (current == null)
                return wanted ? Step.Start : Step.None;
            if (current.Released)
                return current.ParkedPid == 0u ? Step.Forget : Step.Release;
            return wanted && string.Equals(current.RecordingId, recordingId, System.StringComparison.Ordinal)
                ? Step.Keep
                : Step.Release;
        }
    }
}
