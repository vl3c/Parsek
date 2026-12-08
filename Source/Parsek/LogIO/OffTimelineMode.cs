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
    }

    /// <summary>
    /// The teleport test mode's off-timeline state (design-teleport-test-mode.md): after a
    /// confirmed cheat teleport the game is off the Parsek timeline and Parsek is inert in it,
    /// as in a mission game. The state is keyed by save folder, set by the load that enters or
    /// stays off (<c>ParsekScenario.OnLoad</c>), cleared by the load of an unmarked save of that
    /// folder (the return), by a load in another folder and by the main menu.
    /// <see cref="ParsekGameModeGate"/> reads it as its third inert reason.
    ///
    /// <para>The marked save node (section 3 of the design): the keys <c>offTimeline</c>,
    /// <c>offTimelineReturnSave</c>, <c>offTimelineSinceUT</c> and the timeline's own node
    /// nested under <c>OFF_TIMELINE_HELD</c>, so a build without this feature reads the save as
    /// an empty Parsek game and never as the timeline. Additive keys and child: no format bump.</para>
    /// </summary>
    internal static class OffTimelineMode
    {
        internal const string Tag = "OffTimeline";
        internal const string MarkerKey = "offTimeline";
        internal const string ReturnSaveKey = "offTimelineReturnSave";
        internal const string SinceUtKey = "offTimelineSinceUT";
        internal const string HeldNodeName = "OFF_TIMELINE_HELD";
        /// <summary>The return save's file name (without <c>.sfs</c>) in the save folder.</summary>
        internal const string ReturnSaveName = "Parsek - before teleport";
        /// <summary>The inert pass-through reason the off-timeline node is stashed under.</summary>
        internal const string InertPassthroughReason = "off the Parsek timeline";

        private static string offSaveFolder;
        private static string offReturnSave;
        private static double offSinceUT = double.NaN;

        internal static bool IsAnyActive => offSaveFolder != null;
        internal static string ActiveSaveFolder => offSaveFolder;
        internal static string ActiveReturnSave => offReturnSave;
        internal static double ActiveSinceUT => offSinceUT;

        /// <summary>True when the off-timeline state names <paramref name="saveFolder"/>.</summary>
        internal static bool IsActiveFor(string saveFolder)
        {
            return offSaveFolder != null
                && !string.IsNullOrEmpty(saveFolder)
                && string.Equals(offSaveFolder, saveFolder, StringComparison.Ordinal);
        }

        /// <summary>Sets the state for <paramref name="saveFolder"/> (replacing any other folder's).</summary>
        internal static void Enter(string saveFolder, string returnSave, double sinceUT, string reason)
        {
            if (string.IsNullOrEmpty(saveFolder))
            {
                ParsekLog.Warn(Tag, "Off-timeline state not set: no save folder (reason=" + (reason ?? "?") + ")");
                return;
            }
            string previous = offSaveFolder;
            offSaveFolder = saveFolder;
            offReturnSave = string.IsNullOrEmpty(returnSave) ? ReturnSaveName : returnSave;
            offSinceUT = sinceUT;
            ParsekLog.Info(Tag, "Off the Parsek timeline: save='" + saveFolder + "' returnSave='" + offReturnSave
                + "' sinceUT=" + FormatUt(sinceUT) + " reason=" + (reason ?? "?")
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
            offSaveFolder = null;
            offReturnSave = null;
            offSinceUT = double.NaN;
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
            returnSave = node.GetValue(ReturnSaveKey);
            if (string.IsNullOrEmpty(returnSave))
                returnSave = ReturnSaveName;
            string ut = node.GetValue(SinceUtKey);
            double parsed;
            if (!string.IsNullOrEmpty(ut)
                && double.TryParse(ut, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                sinceUT = parsed;
            }
            return true;
        }

        /// <summary>The held timeline node of a marked node, or null.</summary>
        internal static ConfigNode GetHeldNode(ConfigNode node)
        {
            return node != null ? node.GetNode(HeldNodeName) : null;
        }

        /// <summary>
        /// The marked node the entry load stashes: the marker keys plus
        /// <paramref name="loaded"/> (the return save's node) nested verbatim under
        /// <see cref="HeldNodeName"/>, minus the stock <c>name</c> / <c>scene</c> values.
        /// </summary>
        internal static ConfigNode BuildMarkedNode(ConfigNode loaded, string returnSave, double sinceUT)
        {
            ConfigNode marked = BuildMarkerOnlyNode(returnSave, sinceUT);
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
        internal static ConfigNode BuildMarkerOnlyNode(string returnSave, double sinceUT)
        {
            ConfigNode marked = new ConfigNode("SCENARIO");
            marked.AddValue(MarkerKey, "True");
            marked.AddValue(ReturnSaveKey, string.IsNullOrEmpty(returnSave) ? ReturnSaveName : returnSave);
            marked.AddValue(SinceUtKey, sinceUT.ToString("R", CultureInfo.InvariantCulture));
            return marked;
        }

        /// <summary>
        /// Pure: what a load does with the off-timeline state. The entry intent wins (the
        /// return save it reloads is unmarked); a marked node stays off (quietly when the folder
        /// is already off); an unmarked node returns to the timeline when its folder is off and
        /// drops a state that names another folder.
        /// </summary>
        internal static OffTimelineLoadDecision DecideLoad(
            bool nodeMarked, bool entryIntentForThisFolder, string activeFolder, string currentFolder)
        {
            if (entryIntentForThisFolder)
                return OffTimelineLoadDecision.EnterFromTeleport;
            bool activeHere = activeFolder != null
                && !string.IsNullOrEmpty(currentFolder)
                && string.Equals(activeFolder, currentFolder, StringComparison.Ordinal);
            if (nodeMarked)
                return activeHere ? OffTimelineLoadDecision.StayOffQuiet : OffTimelineLoadDecision.StayOffAnnounce;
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

        /// <summary>The gate's Info line for a scene or load while the save is off the timeline.</summary>
        internal static string FormatGateLogLine(string saveFolder, string returnSave, GameScenes scene, string site)
        {
            return "Parsek inert: save '" + (saveFolder ?? "") + "' is off the Parsek timeline"
                + " (a cheat teleport) scene=" + scene
                + " site=" + (string.IsNullOrEmpty(site) ? "?" : site)
                + " - nothing is recorded, played or booked until '"
                + (string.IsNullOrEmpty(returnSave) ? ReturnSaveName : returnSave)
                + "' or an older save is loaded";
        }

        internal static string FormatUt(double ut)
        {
            return double.IsNaN(ut) ? "NaN" : ut.ToString("F2", CultureInfo.InvariantCulture);
        }

        internal static void ResetForTesting()
        {
            offSaveFolder = null;
            offReturnSave = null;
            offSinceUT = double.NaN;
        }
    }
}
