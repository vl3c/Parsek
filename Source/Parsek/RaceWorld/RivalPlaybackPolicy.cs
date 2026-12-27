using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What happens around a rival ghost's life: the rival lane's counterpart of the own lane's
    /// playback policy, and much smaller. A rival is only seen (design 7.7), so when its flight is
    /// over its ghost goes and nothing else follows: no vessel, no hold at the last pose, no loop. The
    /// engine itself hands the ghost on where the ship goes on in the next flight (<see cref="RivalSeams"/>).
    /// A craft a rival left behind is not a hold either; its flight's end is moved to the end of the leftover.
    /// </summary>
    internal sealed class RivalPlaybackPolicy
    {
        internal const string FlightOverReason = "rival flight over";

        private readonly GhostPlaybackEngine engine;

        internal RivalPlaybackPolicy(GhostPlaybackEngine engine)
        {
            this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
            engine.OnGhostCreated += HandleGhostCreated;
            engine.OnGhostDestroyed += HandleGhostDestroyed;
            engine.OnPlaybackCompleted += HandlePlaybackCompleted;

            // The engine reads null as "nothing is held" and "no slot has a next piece". Stated here
            // because both answers come from the player's own list in the own lane, and this lane's
            // slot numbers mean nothing there.
            engine.IsGhostHeld = null;
            engine.ResolveChainNextIndex = null;

            ParsekLog.Info(RivalFlight.LogTag, "Policy created and subscribed to its engine");
        }

        internal void Dispose()
        {
            engine.OnGhostCreated -= HandleGhostCreated;
            engine.OnGhostDestroyed -= HandleGhostDestroyed;
            engine.OnPlaybackCompleted -= HandlePlaybackCompleted;
            ParsekLog.Info(RivalFlight.LogTag, "Policy disposed and unsubscribed from its engine");
        }

        private void HandleGhostCreated(GhostLifecycleEvent evt)
            => ParsekLog.Verbose(RivalFlight.LogTag, "ghost created " + Describe(evt));

        private void HandleGhostDestroyed(GhostLifecycleEvent evt)
            => ParsekLog.Verbose(RivalFlight.LogTag, "ghost destroyed " + Describe(evt));

        // Destroying a ghost clears the engine's completion mark, so the same flight completes once
        // more on the next frame, then with no ghost left.
        private void HandlePlaybackCompleted(PlaybackCompletedEvent evt)
        {
            bool hasGhost = engine.ghostStates.ContainsKey(evt.Index);
            ParsekLog.Verbose(RivalFlight.LogTag, "flight over " + Describe(evt)
                + " ut=" + evt.CurrentUT.ToString("F2", CultureInfo.InvariantCulture)
                + (hasGhost ? " ghost=destroy" : " ghost=none"));
            if (hasGhost)
                engine.DestroyGhost(evt.Index, evt.Trajectory, evt.Flags, FlightOverReason);
        }

        private static string Describe(GhostLifecycleEvent evt)
        {
            string slot = " slot=" + evt.Index.ToString(CultureInfo.InvariantCulture)
                + " vessel=\"" + (evt.Trajectory?.VesselName ?? "?") + "\"";
            return evt.Trajectory is RivalFlight flight
                ? "player=" + flight.Header.PlayerId + " rec=" + flight.Header.RecordingId + slot
                : "player=? rec=" + (evt.Trajectory?.RecordingId ?? "?") + slot;
        }
    }
}
