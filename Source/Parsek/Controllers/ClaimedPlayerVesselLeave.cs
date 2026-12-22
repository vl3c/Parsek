using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A flight load outside Re-Fly (an F9, a quicksave load) that lands the player on a vessel
    /// a committed later flight claims: the chain feed ghosts that vessel as before, and then
    /// the player leaves FLIGHT for the Space Center with one screen message naming the vessel
    /// and the date it becomes flyable (the holding chain's SpawnUT). Without the leave the
    /// player is left in a flight with no vessel (todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY,
    /// recommended option pending owner confirmation; flight-recorder design 12.5).
    ///
    /// <para>This type holds the pure decision (<see cref="Decide"/>), the chain lookup, the
    /// message and the queued notice; it names no scene controller, so it stays out of the type
    /// knot. The scene change is a thin coroutine on the flight host
    /// (<c>ParsekFlight.ClaimedVesselLeave.cs</c>), started from OnFlightReady after the chain
    /// feed and the hold restores, which re-decides on live state a few frames later and keeps
    /// waiting while the scene is busy (a restore coroutine, a Parsek dialog, a seam step). The
    /// leave mirrors stock's pause-menu Space Center exit: <c>SceneExitInterceptor.SafeWritePersistent</c>
    /// then <c>HighLogic.LoadScene(SPACECENTER)</c>, whose prefix owns the tree dialogs. Stock
    /// drops screen messages on a scene load, so the message is queued and posted by the Space
    /// Center's own Update.</para>
    /// </summary>
    internal static class ClaimedPlayerVesselLeave
    {
        internal const string Tag = "ClaimedLeave";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal enum LeaveAction { Stay, Defer, Leave }

        internal enum NoticeStep { KeepWaiting, Posted, GiveUp }

        internal struct LeaveDecision
        {
            internal LeaveAction Action;
            internal string Reason;
        }

        internal const string ReasonNoPlayerVessel = "no-player-vessel";
        internal const string ReasonNotGhosted = "player-vessel-not-ghosted-by-chain-feed";
        internal const string ReasonReFly = "refly-session-live";
        internal const string ReasonRewindLoad = "rewind-load";
        internal const string ReasonRewatch = "mission-rewatch";
        internal const string ReasonOtherVesselActive = "another-vessel-active";
        internal const string ReasonSeamStepPending = "seam-step-pending";
        internal const string ReasonSceneBusy = "scene-busy";
        internal const string ReasonLeave = "claimed-player-vessel";

        /// <summary>Frames the coroutine waits before the first live decision (the despawn settles).</summary>
        internal const int SettleFrames = 3;
        /// <summary>Real seconds a Defer may last before the leave gives up and stays.</summary>
        internal const float MaxDeferSeconds = 120f;
        /// <summary>Space Center frames the queued message is retried before it is given up.</summary>
        internal const int MaxNoticeFrames = 600;
        internal const float NoticeDurationSeconds = 8f;

        /// <summary>
        /// True while the automation command seam holds a step that expects the scene to stay
        /// (a two-phase step awaiting completion). Installed once by the seam addon when armed;
        /// null in every player build.
        /// </summary>
        internal static Func<bool> SeamStepPendingProvider;

        private static string pendingNotice;
        private static int noticeFramesTried;

        internal static string PendingNoticeForTesting => pendingNotice;

        /// <summary>
        /// Pure: stay, wait, or leave. <paramref name="ghostedByChainFeed"/> is "the player's
        /// vessel at this flight load was ghosted by the chain feed of this load". The order puts
        /// every reason to stay ahead of every reason to wait: a Re-Fly, a rewind's own load
        /// handling and a Mission Rewatch never leave, and a player now flying another vessel
        /// keeps it.
        /// </summary>
        internal static LeaveDecision Decide(
            uint playerPid,
            bool ghostedByChainFeed,
            bool reFlySessionLive,
            bool rewindLoadInProgress,
            bool rewatchActive,
            bool otherPlayerVesselActive,
            bool seamStepPending,
            bool sceneBusy)
        {
            if (playerPid == 0)
                return Make(LeaveAction.Stay, ReasonNoPlayerVessel);
            if (!ghostedByChainFeed)
                return Make(LeaveAction.Stay, ReasonNotGhosted);
            if (reFlySessionLive)
                return Make(LeaveAction.Stay, ReasonReFly);
            if (rewindLoadInProgress)
                return Make(LeaveAction.Stay, ReasonRewindLoad);
            if (rewatchActive)
                return Make(LeaveAction.Stay, ReasonRewatch);
            if (otherPlayerVesselActive)
                return Make(LeaveAction.Stay, ReasonOtherVesselActive);
            if (seamStepPending)
                return Make(LeaveAction.Defer, ReasonSeamStepPending);
            if (sceneBusy)
                return Make(LeaveAction.Defer, ReasonSceneBusy);
            return Make(LeaveAction.Leave, ReasonLeave);
        }

        private static LeaveDecision Make(LeaveAction action, string reason)
        {
            return new LeaveDecision { Action = action, Reason = reason };
        }

        /// <summary>
        /// Pure: the SpawnUT of the chain holding <paramref name="pid"/> back (its key or a
        /// folded claim). The earliest one wins when several chains name the pid. False when no
        /// chain holds it.
        /// </summary>
        internal static bool TryFindHoldingChainSpawnUT(
            Dictionary<uint, GhostChain> chains, uint pid, out double spawnUT)
        {
            spawnUT = double.NaN;
            if (chains == null || pid == 0)
                return false;
            bool found = false;
            foreach (var kvp in chains)
            {
                GhostChain chain = kvp.Value;
                if (chain == null)
                    continue;
                List<ChainClaimedVessel> held = chain.HeldBackVessels();
                for (int i = 0; i < held.Count; i++)
                {
                    if (held[i].Pid != pid)
                        continue;
                    if (!found || chain.SpawnUT < spawnUT)
                        spawnUT = chain.SpawnUT;
                    found = true;
                    break;
                }
            }
            return found;
        }

        /// <summary>
        /// Pure: the one screen message. <paramref name="formattedDate"/> is the SpawnUT as a
        /// KSP date (null when the formatter failed: the raw UT is named instead); a NaN or
        /// infinite <paramref name="spawnUT"/> names no time.
        /// </summary>
        internal static string BuildMessage(string vesselName, double spawnUT, string formattedDate)
        {
            string name = string.IsNullOrEmpty(vesselName) ? "This vessel" : vesselName;
            string when;
            if (double.IsNaN(spawnUT) || double.IsInfinity(spawnUT))
                when = "once its committed flight ends";
            else if (!string.IsNullOrEmpty(formattedDate))
                when = "from " + formattedDate;
            else
                when = "from UT " + spawnUT.ToString("F0", ic);
            return name + " is held for a committed later flight and can be flown " + when
                + ". Returned to the Space Center.";
        }

        /// <summary>Pure: one Space Center frame of the queued message.</summary>
        internal static NoticeStep DecideNoticeStep(bool pending, bool posted, int framesTried, int maxFrames)
        {
            if (!pending)
                return NoticeStep.GiveUp;
            if (posted)
                return NoticeStep.Posted;
            return framesTried >= maxFrames ? NoticeStep.GiveUp : NoticeStep.KeepWaiting;
        }

        /// <summary>Queue the message for the Space Center (stock drops messages on a scene load).</summary>
        internal static void QueueNotice(string message)
        {
            pendingNotice = message;
            noticeFramesTried = 0;
            ParsekLog.Verbose(Tag, "Leave notice queued for the Space Center: \"" + (message ?? string.Empty) + "\"");
        }

        /// <summary>
        /// One Space Center frame: post the queued message if stock takes it, log once when it is
        /// posted or given up. Inert when nothing is queued. Called from ParsekKSC.Update.
        /// </summary>
        internal static void TickPendingNotice()
        {
            if (pendingNotice == null)
                return;
            noticeFramesTried++;
            bool posted = ParsekLog.TryScreenMessage(pendingNotice, NoticeDurationSeconds);
            NoticeStep step = DecideNoticeStep(true, posted, noticeFramesTried, MaxNoticeFrames);
            if (step == NoticeStep.KeepWaiting)
                return;
            if (step == NoticeStep.Posted)
                ParsekLog.Info(Tag, string.Format(ic,
                    "Leave notice shown at the Space Center frames={0}", noticeFramesTried));
            else
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Leave notice not shown: stock refused every post frames={0}", noticeFramesTried));
            pendingNotice = null;
            noticeFramesTried = 0;
        }

        /// <summary>Cold-load and test reset: drops a queued message.</summary>
        internal static void ResetPendingNotice()
        {
            pendingNotice = null;
            noticeFramesTried = 0;
        }

        internal static void ResetForTesting()
        {
            ResetPendingNotice();
            SeamStepPendingProvider = null;
        }

        internal static bool ReadSeamStepPending()
        {
            Func<bool> provider = SeamStepPendingProvider;
            if (provider == null)
                return false;
            try { return provider(); }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Seam step probe threw " + ex.GetType().Name + ": " + ex.Message
                    + "; reading it as pending");
                return true;
            }
        }
    }
}
