using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The watched ghost's end spawn under time warp (owner ruling 2026-12-01 16:44Z, V: "we
    /// should not defer the spawn of the ghost we're watching, we should exit time warp at the
    /// spawn moment and hand-off the camera.. otherwise i could be stuck years just warping";
    /// todo WATCH-END-SPAWN-WAITS-FOR-WARP). When the ghost a near or far watch follows reaches
    /// its end and needs an end spawn while time warp runs (rails or physics), time warp goes to
    /// 1x at that moment and the completion takes the 1x path: the spawn runs at once and the
    /// end-spawn hand-off follows (design-far-watch.md item 17). An unwatched ghost keeps the
    /// warp-deferred spawn.
    /// </summary>
    internal partial class ParsekPlaybackPolicy
    {
        /// <summary>
        /// Test seam for the warp drop: returns the warp the watch ran at (as read before the
        /// drop) and performs the drop in the test's world. Null in production.
        /// </summary>
        internal Func<FarWatchWarpSnapshot> DropWarpForWatchedEndSpawnOverrideForTesting;

        /// <summary>
        /// Pure: does a completion that spawns its vessel (past its effective end) drop time warp
        /// to 1x so the spawn runs now? Only under warp, and only for the ghost the player is
        /// watching (a loop's first run is never a watched completion,
        /// <see cref="IsWatchedCompletion"/>).
        /// </summary>
        internal static bool ShouldExitWarpForWatchedEndSpawn(bool warpActive, bool isWatched)
        {
            return warpActive && isWatched;
        }

        /// <summary>The watched ghost's spawn notice at 1x (<see cref="ParsekFlight.OnWatchedGhostSpawnedFromPolicy"/>).</summary>
        private void NotifyWatchedGhostSpawned(uint spawnedPid)
        {
            if (DeferredActivateVesselOverrideForTesting != null)
                DeferredActivateVesselOverrideForTesting(spawnedPid);
            else
                host.OnWatchedGhostSpawnedFromPolicy(spawnedPid);
        }

        /// <summary>
        /// The one Info line per drop: <c>Watched ghost end spawn: time warp dropped to 1x for the
        /// spawn: #&lt;i&gt; "&lt;name&gt;" id=&lt;id&gt; watch=&lt;near|far&gt; fromRate=&lt;x&gt;
        /// fromIndex=&lt;n&gt; &lt;rails|physics&gt; - the spawn runs now and the watch ends</c>.
        /// </summary>
        internal static string FormatWatchedEndSpawnWarpDropLine(int index, string vesselName, string recordingId,
            bool farWatch, FarWatchWarpSnapshot from)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "Watched ghost end spawn: time warp dropped to 1x for the spawn: #{0} \"{1}\" id={2} watch={3} " +
                "fromRate={4} fromIndex={5} {6} - the spawn runs now and the watch ends",
                index.ToString(ic), vesselName, recordingId, farWatch ? "far" : "near",
                from.Rate.ToString("0.##", ic), from.RateIndex.ToString(ic), FarWatchWarpCarry.ModeToken(from.Physics));
        }

        /// <summary>
        /// Drops time warp to 1x for the watched ghost's end spawn and returns whether warp still
        /// runs afterwards (stock refused or threw): then the completion keeps the warp-deferred
        /// spawn, as before.
        /// </summary>
        private bool ExitWarpForWatchedEndSpawn(PlaybackCompletedEvent evt)
        {
            bool farWatch = !object.ReferenceEquals(host, null) && host.IsFarWatchRunningForWatch;
            FarWatchWarpSnapshot from = DropWarpForWatchedEndSpawnOverrideForTesting != null
                ? DropWarpForWatchedEndSpawnOverrideForTesting()
                : DropWarpTo1xCore();
            ParsekLog.Info("Policy", FormatWatchedEndSpawnWarpDropLine(
                evt.Index, evt.Trajectory?.VesselName, evt.Flags.recordingId, farWatch, from));
            bool stillWarp = IsWarpActiveOverrideForTesting != null
                ? IsWarpActiveOverrideForTesting()
                : IsAnyWarpActiveFromGlobalsCore();
            if (stillWarp)
            {
                ParsekLog.Warn("Policy",
                    $"Watched ghost end spawn: time warp still above 1x after the drop: #{evt.Index} " +
                    $"\"{evt.Trajectory?.VesselName}\" id={evt.Flags.recordingId} - the spawn waits for the warp end");
            }
            return stillWarp;
        }

        /// <summary>
        /// Stock's own 1x, as the watch-end 1x writes it (<c>TimeWarp.SetRate(0, true, false)</c>,
        /// instant, so the warp reads over in this frame, as at the frame the warp-end flush runs).
        /// The watch-end 1x after the hand-off still sets stock's rails mode.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FarWatchWarpSnapshot DropWarpTo1xCore()
        {
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null)
                return new FarWatchWarpSnapshot();
            FarWatchWarpSnapshot from = FarWatchWarpCarry.Capture(tw.current_rate_index,
                tw.Mode == TimeWarp.Modes.LOW, tw.warpRates, tw.physicsWarpRates);
            try
            {
                TimeWarp.SetRate(0, true, false);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Policy", "Watched ghost end spawn: time warp SetRate(0) threw " +
                    ex.GetType().Name + ": " + ex.Message);
            }
            return from;
        }
    }
}
