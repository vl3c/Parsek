namespace Parsek
{
    /// <summary>
    /// Whether one committed recording is history now, as every scene asks it: FLIGHT's playback
    /// flags, the map's ghost line, the Space Center and the Tracking Station all read
    /// <see cref="GhostPlaybackLogic.ResolveReplayScope"/>, so none of them can show a ghost or
    /// spawn a vessel the others hold back.
    /// </summary>
    internal struct GhostReplayScope
    {
        /// <summary>Where its ghost starts: the UT the replay-scope latch is keyed on.</summary>
        internal double ActivationStartUT;

        /// <summary>It draws no ghost: the player only ever flew past it, never went back to it,
        /// and it does not loop.</summary>
        internal bool HidesGhost;

        /// <summary>It puts no vessel into the world at its end. A loop does not lift this: its
        /// first run is a real spawn like any other.</summary>
        internal bool HoldsSpawn;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The replay-scope rule for <paramref name="rec"/>. <paramref name="onLoopClock"/> says
        /// that the scene draws THIS recording on a loop clock (its own loop, a live mission loop
        /// unit, a loop-synced child); another looping piece of the same flight does not count,
        /// because this piece then still plays at its recorded time. The tree
        /// <paramref name="activeReFlyMarker"/> re-flies is exempt (<see cref="IsInReFlySessionTree"/>).
        /// <paramref name="notePlayhead"/> also records the playhead in the latch: a scene's own
        /// pass passes true with the live UT, a mere reader passes false.
        /// </summary>
        internal static GhostReplayScope ResolveReplayScope(
            Recording rec,
            bool onLoopClock,
            double currentUT,
            ReFlySessionMarker activeReFlyMarker,
            bool notePlayhead)
        {
            var scope = new GhostReplayScope
            {
                ActivationStartUT = GhostPlaybackEngine.ResolveGhostActivationStartUT(rec),
            };
            if (notePlayhead)
                PlaybackScopeTracker.NotePlayhead(rec.RecordingId, currentUT, scope.ActivationStartUT);
            bool scopeHistorical = PlaybackScopeTracker.IsHistoricalNeverReplayed(
                rec.RecordingId, currentUT, scope.ActivationStartUT);
            bool inReFlySessionTree = IsInReFlySessionTree(activeReFlyMarker, rec);
            scope.HidesGhost = ResolveHistoricalNeverReplayed(
                onLoopClock, inReFlySessionTree, scopeHistorical, forSpawn: false);
            scope.HoldsSpawn = ResolveHistoricalNeverReplayed(
                onLoopClock, inReFlySessionTree, scopeHistorical, forSpawn: true);
            return scope;
        }
    }
}
