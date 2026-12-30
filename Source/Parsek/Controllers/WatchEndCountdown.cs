using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>What a watch end that is not the countdown's own end does to a running countdown.</summary>
    internal enum WatchEndCountdownInterrupt
    {
        /// <summary>No countdown runs.</summary>
        None,
        /// <summary>The countdown just stops (a ghost-ended countdown, or a continuation took the watch).</summary>
        Interrupt,
        /// <summary>An end spawn's countdown: the spawn's hand-off runs now (arm, leave, announce).</summary>
        CompleteHandOff,
    }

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

        /// <summary>The watched line of a loop ended and no launch of the mission is there to go on with.</summary>
        internal const string ReasonLoopEnded = "loop-ended";

        // How a countdown that did not run out ended.
        internal const string InterruptedNextLaunch = "next-launch";
        internal const string InterruptedHoldOver = "hold-over";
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
        /// Does the hold at the end of a watched loop count down? Only when the watch ends with it: the mission's
        /// first ship, where the watch goes on after a hold, flies neither now nor when the hold is over
        /// (<paramref name="cycleThen"/>: no later launch than the ended one by then).
        /// </summary>
        internal static bool CountsAtLoopEnd(bool known, bool fliesNow, bool fliesThen, long cycleThen, long endedCycle)
        {
            return known && !fliesNow && !fliesThen && cycleThen <= endedCycle;
        }

        /// <summary>
        /// Does this watch get the regular countdown at all? Not in a Mission Rewatch: the
        /// rewatch has no ship to hand back to and runs its own Ending countdown
        /// ("Rewatch ending: back to the Space Center in N", design-mission-rewatch.md 4) once
        /// the watch ends, so a second countdown here would show two messages and point at a
        /// ship that does not exist. The rewatch keeps the old short end hold and the end
        /// spawn's immediate hand-off; the warp drop at the watched end spawn still runs.
        /// </summary>
        internal static bool RunsForWatch(bool rewatch)
        {
            return !rewatch;
        }

        /// <summary>The one Info line when a watch end skips the regular countdown in a rewatch.</summary>
        internal static string FormatSkippedInRewatchLine(string reason, int index, string recordingId)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "watch end countdown: skipped in a rewatch reason={0} rec=#{1} id={2} - the rewatch's own Ending countdown runs",
                reason ?? ReasonGhostEnded, index.ToString(ic), recordingId ?? "(none)");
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

        /// <summary>
        /// A watch end during the countdown (the player's ship destroyed, a far watch's own end,
        /// a switch, [ / ]): an end spawn's countdown still makes the spawn's hand-off, which the
        /// 1x path made in the spawn's frame before the countdown existed; a continuation that
        /// takes the watch (auto-follow) only stops it, as does any end of a ghost-ended countdown.
        /// </summary>
        internal static WatchEndCountdownInterrupt DecideOnInterrupt(bool running, bool spawnCountdown, string by)
        {
            if (!running)
                return WatchEndCountdownInterrupt.None;
            if (spawnCountdown && !string.Equals(by, InterruptedAutoFollow, StringComparison.Ordinal))
                return WatchEndCountdownInterrupt.CompleteHandOff;
            return WatchEndCountdownInterrupt.Interrupt;
        }

        /// <summary>The slot of <paramref name="recordingId"/> in <paramref name="committed"/>, or -1.</summary>
        internal static int ResolveIndexByRecordingId(System.Collections.Generic.IReadOnlyList<Recording> committed,
            string recordingId)
        {
            if (committed == null || string.IsNullOrEmpty(recordingId))
                return -1;
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && string.Equals(committed[i].RecordingId, recordingId, StringComparison.Ordinal))
                    return i;
            return -1;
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
