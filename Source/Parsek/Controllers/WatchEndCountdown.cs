using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The watch-end countdown (owner request 2026-12-01 18:06Z, V: "the countdown text should
    /// appear for regular watch also at the end of the recording, but in that case we can exit
    /// directly when pressing [ or ]"; todo WATCH-END-COUNTDOWN). When a near or far watch is
    /// about to end at the end of the watched recording (the watch-end hold of a ghost that ends
    /// with no spawn and no continuation, or the end spawn's hand-off), time warp goes to 1x,
    /// the camera stays where it holds and one screen message counts down
    /// "Watch ending: back to &lt;ship&gt; in N" for <see cref="Seconds"/> real seconds, then the
    /// watch hands back as before. The countdown replaces the old few-second end hold (it does
    /// not add to it); an end spawn happens at its start, its hand-off at its end. [ or ] ends
    /// it at once. Pure: no game reads.
    /// </summary>
    internal static class WatchEndCountdown
    {
        internal const string Tag = "WatchEnd";

        /// <summary>Real seconds the countdown runs, at 1x.</summary>
        internal const float Seconds = 5f;

        /// <summary>The watched ghost ended with no spawn and no continuation (the watch-end hold).</summary>
        internal const string ReasonGhostEnded = "ghost-ended";

        /// <summary>The watched ghost's vessel spawned at its end (the end spawn's hand-off).</summary>
        internal const string ReasonGhostSpawned = "ghost-spawned";

        // How a countdown that did not run out ended.
        internal const string InterruptedAutoFollow = "auto-follow";
        internal const string InterruptedKey = "key";

        /// <summary>
        /// Whole seconds left, counted up (5 for the first second, 1 for the last); 0 once
        /// <see cref="Seconds"/> have passed. A clock read before the start counts as the start.
        /// </summary>
        internal static int SecondsLeft(float startRealTime, float nowRealTime)
        {
            float elapsed = nowRealTime - startRealTime;
            if (float.IsNaN(elapsed) || elapsed < 0f)
                elapsed = 0f;
            float left = Seconds - elapsed;
            if (left <= 0f)
                return 0;
            int n = (int)Math.Ceiling(left);
            int max = (int)Math.Ceiling(Seconds);
            return n > max ? max : n;
        }

        /// <summary>
        /// Does a watch-end hold count down? Only when nothing may still continue the watch: a
        /// hold that waits for a pending continuation (a later recording about to start) keeps
        /// its own timing, because the watch may go on.
        /// </summary>
        internal static bool ShouldCountDownEndHold(bool waitsForPendingContinuation)
        {
            return !waitsForPendingContinuation;
        }

        /// <summary>
        /// During an end spawn's countdown the held ghost stands in for the spawned vessel until
        /// that vessel is drawn: it hides once the real vessel is loaded (near the camera's
        /// vessel), so the player sees the real craft take its place; an unloaded spawned vessel
        /// (a near watch far from the ship) leaves the ghost showing.
        /// </summary>
        internal static bool ShouldHideGhostForSpawnedVessel(bool spawnCountdown, bool ghostShown, bool spawnedVesselLoaded)
        {
            return spawnCountdown && ghostShown && spawnedVesselLoaded;
        }

        /// <summary>The one screen message: <c>Watch ending: back to &lt;ship&gt; in N</c>.</summary>
        internal static string FormatMessage(string shipName, int secondsLeft)
        {
            return string.Format(CultureInfo.InvariantCulture, "Watch ending: back to {0} in {1}",
                string.IsNullOrEmpty(shipName) ? "your vessel" : shipName, secondsLeft);
        }

        /// <summary><c>watch end countdown: start reason=&lt;r&gt; rec=#&lt;i&gt; id=&lt;id&gt; ship='&lt;n&gt;' seconds=5 spawnedPid=&lt;pid&gt;</c>.</summary>
        internal static string FormatStartLine(string reason, int index, string recordingId, string shipName, uint spawnedPid)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "watch end countdown: start reason={0} rec=#{1} id={2} ship='{3}' seconds={4} spawnedPid={5}",
                reason ?? ReasonGhostEnded, index.ToString(ic), recordingId ?? "(none)", shipName ?? "(none)",
                Seconds.ToString("0.##", ic), spawnedPid.ToString(ic));
        }

        /// <summary><c>watch end countdown: tick N reason=&lt;r&gt; rec=#&lt;i&gt;</c> (Verbose).</summary>
        internal static string FormatTickLine(int secondsLeft, string reason, int index)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "watch end countdown: tick {0} reason={1} rec=#{2}",
                secondsLeft.ToString(ic), reason ?? ReasonGhostEnded, index.ToString(ic));
        }

        /// <summary><c>watch end countdown: end reason=&lt;r&gt; rec=#&lt;i&gt; elapsed=&lt;s&gt;s</c>.</summary>
        internal static string FormatEndLine(string reason, int index, float elapsedSeconds)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "watch end countdown: end reason={0} rec=#{1} elapsed={2}s",
                reason ?? ReasonGhostEnded, index.ToString(ic), elapsedSeconds.ToString("0.0", ic));
        }

        /// <summary><c>watch end countdown: interrupted by=&lt;why&gt; reason=&lt;r&gt; rec=#&lt;i&gt; elapsed=&lt;s&gt;s</c>.</summary>
        internal static string FormatInterruptedLine(string by, string reason, int index, float elapsedSeconds)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "watch end countdown: interrupted by={0} reason={1} rec=#{2} elapsed={3}s",
                by ?? "watch-exit", reason ?? ReasonGhostEnded, index.ToString(ic), elapsedSeconds.ToString("0.0", ic));
        }
    }
}
