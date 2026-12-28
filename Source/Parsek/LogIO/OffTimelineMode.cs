using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>What an OnLoad does with the off-timeline state (<see cref="OffTimelineMode.DecideLoad"/>).</summary>
    internal enum OffTimelineLoadDecision
    {
        /// <summary>No off-timeline state and an unmarked node: an ordinary load.</summary>
        NotOff = 0,
        /// <summary>The teleport's entry reload: the loaded node is marked and Parsek goes off.</summary>
        EnterFromTeleport,
        /// <summary>A marked node in a save not already off in this session: off, and say so once.</summary>
        StayOffAnnounce,
        /// <summary>A marked node in the save already off (a scene change, a later quicksave).</summary>
        StayOffQuiet,
        /// <summary>An unmarked node in the save that is off: back on the timeline through a Cold load.</summary>
        ReturnToTimeline,
        /// <summary>The state names another save folder and the node is unmarked: drop it, load as usual.</summary>
        ClearOtherFolder,
        /// <summary>An unmarked node under a running KRASH practice flight: the node is marked and
        /// Parsek goes off.</summary>
        EnterPractice,
    }

    /// <summary>What took a save off the Parsek timeline.</summary>
    internal enum OffTimelineCause
    {
        /// <summary>A confirmed cheat teleport (a marker with no cause key).</summary>
        Teleport = 0,
        /// <summary>A KRASH practice flight, whose world KRASH throws away when it ends.</summary>
        Practice,
    }

    /// <summary>
    /// The off-timeline state of the teleport test mode and of a KRASH practice flight
    /// (design-teleport-test-mode.md): after a confirmed cheat teleport, or while a practice
    /// flight runs, the game is off the Parsek timeline and Parsek is inert in it,
    /// as in a mission game. The state is keyed by save folder, set by the load that enters or
    /// stays off (<c>ParsekScenario.OnLoad</c>), cleared by the load of an unmarked save of that
    /// folder (the return), by a load in another folder and by the main menu.
    /// <see cref="ParsekGameModeGate"/> reads it as its third inert reason.
    ///
    /// <para>The marked save node (section 3 of the design): the keys <c>offTimeline</c>,
    /// <c>offTimelineReturnSave</c>, <c>offTimelineSinceUT</c>, for a practice flight
    /// <c>offTimelineCause</c>, and the timeline's own node
    /// nested under <c>OFF_TIMELINE_HELD</c>, so a build without this feature reads the save as
    /// an empty Parsek game and never as the timeline. Additive keys and child: no format bump.</para>
    /// </summary>
    internal static class OffTimelineMode
    {
        internal const string Tag = "OffTimeline";
        internal const string MarkerKey = "offTimeline";
        internal const string ReturnSaveKey = "offTimelineReturnSave";
        internal const string SinceUtKey = "offTimelineSinceUT";
        internal const string CauseKey = "offTimelineCause";
        internal const string PracticeCauseValue = "practice";
        internal const string HeldNodeName = "OFF_TIMELINE_HELD";
        /// <summary>The return save's file name (without <c>.sfs</c>) in the save folder.</summary>
        internal const string ReturnSaveName = "Parsek - before teleport";
        /// <summary>The save KRASH writes when a practice flight starts, loads when it ends and
        /// then deletes.</summary>
        internal const string PracticeReturnSaveName = "KRASHRevert";
        /// <summary>The inert pass-through reason the off-timeline node is stashed under.</summary>
        internal const string InertPassthroughReason = "off the Parsek timeline";

        private static string offSaveFolder;
        private static string offReturnSave;
        private static double offSinceUT = double.NaN;
        private static OffTimelineCause offCause;
        private static bool practiceOverAnnounced;
        // Counts the notices of the state, so one that waits for a scene posts only while it is
        // still the last word on it.
        private static int noticeSerial;

        internal static bool IsAnyActive => offSaveFolder != null;
        internal static string ActiveSaveFolder => offSaveFolder;
        internal static string ActiveReturnSave => offReturnSave;
        internal static double ActiveSinceUT => offSinceUT;
        internal static OffTimelineCause ActiveCause => offCause;

        /// <summary>True when the off-timeline state names <paramref name="saveFolder"/>.</summary>
        internal static bool IsActiveFor(string saveFolder)
        {
            return offSaveFolder != null
                && !string.IsNullOrEmpty(saveFolder)
                && string.Equals(offSaveFolder, saveFolder, StringComparison.Ordinal);
        }

        /// <summary>Sets the state for <paramref name="saveFolder"/> (replacing any other folder's).</summary>
        internal static void Enter(string saveFolder, string returnSave, double sinceUT, string reason,
            OffTimelineCause cause = OffTimelineCause.Teleport)
        {
            if (string.IsNullOrEmpty(saveFolder))
            {
                ParsekLog.Warn(Tag, "Off-timeline state not set: no save folder (reason=" + (reason ?? "?") + ")");
                return;
            }
            string previous = offSaveFolder;
            offSaveFolder = saveFolder;
            offReturnSave = ReturnSaveOrDefault(returnSave, cause);
            offSinceUT = sinceUT;
            offCause = cause;
            practiceOverAnnounced = false;
            noticeSerial++;
            ParsekLog.Info(Tag, "Off the Parsek timeline: save='" + saveFolder + "' returnSave='" + offReturnSave
                + "' sinceUT=" + FormatUt(sinceUT) + " cause=" + cause + " reason=" + (reason ?? "?")
                + (previous != null && !string.Equals(previous, saveFolder, StringComparison.Ordinal)
                    ? " (replaces save '" + previous + "')"
                    : ""));
        }

        /// <summary>Clears the state; logs only when something was set.</summary>
        internal static void Clear(string reason)
        {
            if (offSaveFolder == null)
                return;
            ParsekLog.Info(Tag, "Off-timeline state cleared: save='" + offSaveFolder + "' reason=" + (reason ?? "?"));
            ResetState();
        }

        private static void ResetState()
        {
            offSaveFolder = null;
            offReturnSave = null;
            offSinceUT = double.NaN;
            offCause = OffTimelineCause.Teleport;
            practiceOverAnnounced = false;
            noticeSerial++;
        }

        private static string ReturnSaveOrDefault(string returnSave, OffTimelineCause cause)
        {
            if (!string.IsNullOrEmpty(returnSave))
                return returnSave;
            return cause == OffTimelineCause.Practice ? PracticeReturnSaveName : ReturnSaveName;
        }

        /// <summary>
        /// Numbers a notice about to be queued; every later notice, <see cref="Enter"/> or
        /// <see cref="Clear"/> makes it stale (<see cref="IsNoticeCurrent"/>).
        /// </summary>
        internal static int TakeNoticeSerial() => ++noticeSerial;

        /// <summary>Whether the save is still off the timeline as when notice
        /// <paramref name="serial"/> was queued. KRASH restores a practice left by quitting the
        /// game a moment after the load, and the notice must not outlive that.</summary>
        internal static bool IsNoticeCurrent(int serial) => offSaveFolder != null && serial == noticeSerial;

        /// <summary>
        /// True once per stay off the timeline: the practice flight that took this save off it
        /// is over (KRASH's own flag is off) while the loaded save is still a practice save, so
        /// KRASH ended it without bringing the career back.
        /// </summary>
        internal static bool ShouldAnnouncePracticeOver(bool practiceRunning)
        {
            if (offSaveFolder == null || offCause != OffTimelineCause.Practice
                || practiceRunning || practiceOverAnnounced)
                return false;
            practiceOverAnnounced = true;
            return true;
        }

        /// <summary>True when <paramref name="node"/> carries <c>offTimeline = True</c>.</summary>
        internal static bool IsMarked(ConfigNode node)
        {
            if (node == null)
                return false;
            string value = node.GetValue(MarkerKey);
            return !string.IsNullOrEmpty(value)
                && string.Equals(value.Trim(), "True", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Reads the marker keys of a marked node. False for an unmarked node.</summary>
        internal static bool TryReadMarker(ConfigNode node, out string returnSave, out double sinceUT)
        {
            returnSave = null;
            sinceUT = double.NaN;
            if (!IsMarked(node))
                return false;
            returnSave = ReturnSaveOrDefault(node.GetValue(ReturnSaveKey), ReadCause(node));
            string ut = node.GetValue(SinceUtKey);
            double parsed;
            if (!string.IsNullOrEmpty(ut)
                && double.TryParse(ut, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                sinceUT = parsed;
            }
            return true;
        }

        /// <summary>What took a marked save off the timeline; a marker with no cause, or one this
        /// build does not know, reads as a teleport's.</summary>
        internal static OffTimelineCause ReadCause(ConfigNode node)
        {
            return node != null && string.Equals(node.GetValue(CauseKey), PracticeCauseValue, StringComparison.Ordinal)
                ? OffTimelineCause.Practice
                : OffTimelineCause.Teleport;
        }

        /// <summary>
        /// The marked node the entry load stashes: the marker keys plus
        /// <paramref name="loaded"/> (the return save's node) nested verbatim under
        /// <see cref="HeldNodeName"/>, minus the stock <c>name</c> / <c>scene</c> values.
        /// </summary>
        internal static ConfigNode BuildMarkedNode(ConfigNode loaded, string returnSave, double sinceUT,
            OffTimelineCause cause = OffTimelineCause.Teleport)
        {
            ConfigNode marked = BuildMarkerOnlyNode(returnSave, sinceUT, cause);
            ConfigNode held = new ConfigNode(HeldNodeName);
            if (loaded != null)
            {
                for (int i = 0; i < loaded.values.Count; i++)
                {
                    var v = loaded.values[i];
                    if (v == null || v.name == "name" || v.name == "scene")
                        continue;
                    held.AddValue(v.name, v.value);
                }
                for (int i = 0; i < loaded.nodes.Count; i++)
                {
                    if (loaded.nodes[i] != null)
                        held.AddNode(loaded.nodes[i].CreateCopy());
                }
            }
            marked.AddNode(held);
            return marked;
        }

        /// <summary>The marker keys alone (the no-stash guard of the inert OnSave writes these).</summary>
        internal static ConfigNode BuildMarkerOnlyNode(string returnSave, double sinceUT,
            OffTimelineCause cause = OffTimelineCause.Teleport)
        {
            ConfigNode marked = new ConfigNode("SCENARIO");
            marked.AddValue(MarkerKey, "True");
            marked.AddValue(ReturnSaveKey, ReturnSaveOrDefault(returnSave, cause));
            marked.AddValue(SinceUtKey, sinceUT.ToString("R", CultureInfo.InvariantCulture));
            if (cause == OffTimelineCause.Practice)
                marked.AddValue(CauseKey, PracticeCauseValue);
            return marked;
        }

        /// <summary>
        /// Pure: what a load does with the off-timeline state. The entry intent wins (the
        /// return save it reloads is unmarked); a marked node stays off (quietly when the folder
        /// is already off); an unmarked node goes off while a KRASH practice flight runs in the
        /// loaded game (<paramref name="practiceRunning"/>), else returns to the timeline when
        /// its folder is off and drops a state that names another folder.
        /// </summary>
        internal static OffTimelineLoadDecision DecideLoad(
            bool nodeMarked, bool entryIntentForThisFolder, string activeFolder, string currentFolder,
            bool practiceRunning = false)
        {
            if (entryIntentForThisFolder)
                return OffTimelineLoadDecision.EnterFromTeleport;
            bool activeHere = activeFolder != null
                && !string.IsNullOrEmpty(currentFolder)
                && string.Equals(activeFolder, currentFolder, StringComparison.Ordinal);
            if (nodeMarked)
                return activeHere ? OffTimelineLoadDecision.StayOffQuiet : OffTimelineLoadDecision.StayOffAnnounce;
            if (practiceRunning)
                return OffTimelineLoadDecision.EnterPractice;
            if (activeFolder == null)
                return OffTimelineLoadDecision.NotOff;
            return activeHere ? OffTimelineLoadDecision.ReturnToTimeline : OffTimelineLoadDecision.ClearOtherFolder;
        }

        /// <summary>The one notice a load of a marked save posts.</summary>
        internal static string FormatOffSaveNotice(string returnSave, bool returnSaveExists)
        {
            // A notice must never send the player to a file that is gone.
            if (!returnSaveExists)
                return "Parsek is off in this save (it was made after a cheat teleport). Load any save"
                    + " from before the teleport to return to your timeline.";
            return "Parsek is off in this save (it was made after a cheat teleport). Load '"
                + (string.IsNullOrEmpty(returnSave) ? ReturnSaveName : returnSave)
                + "' or an older save to return to your timeline.";
        }

        /// <summary>
        /// The notice of a save made during a KRASH practice flight: when a game opens on it, and
        /// when a practice ends without KRASH bringing the career back. KRASH deletes its own
        /// save at the end of a practice, so it is named only while it exists.
        /// </summary>
        internal static string FormatPracticeNotice(string returnSave, bool returnSaveExists)
        {
            if (!returnSaveExists)
                return "Parsek is off in this save (it was made during a KRASH practice flight). Load any save"
                    + " from before the practice to return to your timeline.";
            return "Parsek is off in this save (it was made during a KRASH practice flight). Load '"
                + ReturnSaveOrDefault(returnSave, OffTimelineCause.Practice)
                + "' or an older save to return to your timeline.";
        }

        /// <summary>The gate's Info line for a scene or load while the save is off the timeline.</summary>
        internal static string FormatGateLogLine(string saveFolder, string returnSave, GameScenes scene, string site,
            OffTimelineCause cause = OffTimelineCause.Teleport)
        {
            return "Parsek inert: save '" + (saveFolder ?? "") + "' is off the Parsek timeline"
                + (cause == OffTimelineCause.Practice ? " (a KRASH practice flight)" : " (a cheat teleport)")
                + " scene=" + scene
                + " site=" + (string.IsNullOrEmpty(site) ? "?" : site)
                + " - nothing is recorded, played or booked until '"
                + ReturnSaveOrDefault(returnSave, cause)
                + "' or an older save is loaded";
        }

        internal static string FormatUt(double ut)
        {
            return double.IsNaN(ut) ? "NaN" : ut.ToString("F2", CultureInfo.InvariantCulture);
        }

        internal static void ResetForTesting()
        {
            ResetState();
        }
    }
}
