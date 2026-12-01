using System;

namespace Parsek
{
    /// <summary>Why a rewatch is left (design 6.1).</summary>
    internal enum RewatchLeaveReason
    {
        PlayerStop,
        MissionButton,
        PauseMenuExit,
        MissionEnded,
        Quit,
        Aborted,
        Seam,
    }

    /// <summary>The entry gate's answer: a machine token and the hover text, both null when allowed.</summary>
    internal struct RewatchEntryVerdict
    {
        internal string Token;
        internal string Hover;
        internal bool Allowed => Token == null;

        internal static RewatchEntryVerdict Refuse(string token, string hover)
        {
            return new RewatchEntryVerdict { Token = token, Hover = hover };
        }
    }

    /// <summary>
    /// The Mission Rewatch entry points the far watch and the Missions window call
    /// (docs/dev/design-mission-rewatch.md 5.1, 5.4, 6.1), installed by
    /// the rewatch session's static initialiser. They go through here, not to the
    /// session, so the session (which calls the stores, the rewind launcher and the flight back)
    /// closes no reference cycle with those two (the semantic residue ratchet,
    /// scripts/arch/test_semantic.py). Each one is a no-op until the session type is first used
    /// (ParsekScenario.Update touches it every frame).
    /// </summary>
    internal static class RewatchHooks
    {
        /// <summary>Leave the visit now (from an Update or a physics tick).</summary>
        internal static Action<RewatchLeaveReason> Leave;
        /// <summary>Leave the visit from the next Update (from a GUI draw).</summary>
        internal static Action<RewatchLeaveReason> RequestLeave;
        /// <summary>Start a rewatch of a mission's tree from the next Update (from a GUI draw).</summary>
        internal static Action<string> RequestStart;
        /// <summary>The entry gate for a mission's tree, read live.</summary>
        internal static Func<string, RewatchEntryVerdict> EvaluateEntry;
        /// <summary>The visit is in its flight and rewatches this tree.</summary>
        internal static Func<string, bool> IsWatchingMission;

        /// <summary>The session installs its entry points (its static initialiser, once).</summary>
        internal static void Install(Action<RewatchLeaveReason> leave, Action<RewatchLeaveReason> requestLeave,
            Action<string> requestStart, Func<string, RewatchEntryVerdict> evaluateEntry,
            Func<string, bool> isWatchingMission)
        {
            Leave = leave;
            RequestLeave = requestLeave;
            RequestStart = requestStart;
            EvaluateEntry = evaluateEntry;
            IsWatchingMission = isWatchingMission;
        }

        internal static void CallLeave(RewatchLeaveReason reason)
        {
            Leave?.Invoke(reason);
        }

        internal static void CallRequestLeave(RewatchLeaveReason reason)
        {
            RequestLeave?.Invoke(reason);
        }

        internal static void CallRequestStart(string treeId)
        {
            RequestStart?.Invoke(treeId);
        }

        internal static RewatchEntryVerdict CallEvaluateEntry(string treeId)
        {
            return EvaluateEntry != null
                ? EvaluateEntry(treeId)
                : RewatchEntryVerdict.Refuse("not-ready", "Rewatch is not ready yet");
        }

        internal static bool CallIsWatchingMission(string treeId)
        {
            return IsWatchingMission != null && IsWatchingMission(treeId);
        }
    }
}
