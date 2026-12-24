using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// When a cheat, debug or test tool marks the flight being recorded (multiplayer design 7.12,
    /// plan R3E-08).
    /// </summary>
    internal static class ToolUseDecision
    {
        internal const string FundsDetail = "funds";
        internal const string ScienceDetail = "science";
        internal const string ReputationDetail = "reputation";

        /// <summary>The details of a <see cref="ToolKind.ContentDiffers"/> use; the last one stands before
        /// a part's name.</summary>
        internal const string TreeDetail = "tree";
        internal const string PhysicsDetail = "physics";
        internal const string PlanetsDetail = "planets";
        internal const string ModsDetail = "mods";
        internal const string PartDetailPrefix = "part:";

        /// <summary>
        /// Pure: true when a use marks the active recording: only in a race save
        /// (<see cref="FactCapture.Armed"/>), only while recording, and never for Parsek's own Real
        /// Spawn Control time jump, which moves the vessel the way a teleport cheat does.
        /// </summary>
        internal static bool ShouldRecord(
            bool armed, bool isRecording, ToolKind kind, TeleportCause cause = TeleportCause.CheatMenu)
        {
            if (!armed || !isRecording)
                return false;
            return kind != ToolKind.CheatTeleport || cause == TeleportCause.CheatMenu;
        }

        /// <summary>
        /// Pure: true when the teleport moved the recorded vessel. A teleport of another vessel is no
        /// part of this flight.
        /// </summary>
        internal static bool TeleportMovedRecordedVessel(CheatTeleportAction action)
        {
            return action != CheatTeleportAction.NoLiveRecording
                && action != CheatTeleportAction.OtherVessel;
        }

        /// <summary>
        /// Pure: the detail of a gravity use: the first change, and how many more there are (a
        /// changed global constant or a rescaled system changes every body). Null when none.
        /// </summary>
        internal static string GravityDetail(List<string> changes)
        {
            if (changes == null || changes.Count == 0)
                return null;
            return changes.Count == 1
                ? changes[0]
                : changes[0] + " +" + (changes.Count - 1).ToString(CultureInfo.InvariantCulture) + " more";
        }

        /// <summary>
        /// Pure: the details of the changed parts among <paramref name="parts"/> (a part's name and its
        /// variant, null for none), each once and by name. <paramref name="changed"/> is
        /// <see cref="FactCapture.ChangedPartNames"/>: a part is changed by its name or by its variant.
        /// </summary>
        internal static List<string> ChangedPartDetails(
            IEnumerable<KeyValuePair<string, string>> parts, ICollection<string> changed)
        {
            var details = new List<string>();
            foreach (KeyValuePair<string, string> part in parts)
            {
                if (string.IsNullOrEmpty(part.Key))
                    continue;
                string name = part.Key.Replace('_', '.');
                string detail = PartDetailPrefix + name;
                if ((changed.Contains(name) || changed.Contains(name + ":" + part.Value)) && !details.Contains(detail))
                    details.Add(detail);
            }
            details.Sort(string.CompareOrdinal);
            return details;
        }
    }

    public partial class FlightRecorder
    {
        /// <summary>
        /// Notes one tool use on the active tree recording: one entry per (kind, detail), at the
        /// least date it was used. Written straight onto the recording, not into a recorder buffer,
        /// so every stop, split and save already carries it. Nothing outside a race save. Returns
        /// true when the recording changed.
        /// </summary>
        internal bool NoteToolUse(
            ToolKind kind, string detail, double ut, TeleportCause cause = TeleportCause.CheatMenu)
        {
            if (!ToolUseDecision.ShouldRecord(FactCapture.Armed, IsRecording, kind, cause))
                return false;
            if (double.IsNaN(ut) || double.IsInfinity(ut))
            {
                ParsekLog.Warn(FactCapture.Tag, "Tool use not noted, its date is not a number: kind=" + kind
                    + " detail=" + (detail ?? "none"));
                return false;
            }
            string activeRecId = ActiveTree?.ActiveRecordingId;
            if (activeRecId == null
                || ActiveTree.Recordings == null
                || !ActiveTree.Recordings.TryGetValue(activeRecId, out Recording treeRec)
                || treeRec == null)
            {
                ParsekLog.Warn(FactCapture.Tag, "Tool use not noted, no active recording holds it: kind=" + kind
                    + " detail=" + (detail ?? "none") + " rec=" + (activeRecId ?? "none"));
                return false;
            }
            return AddToolUse(treeRec, kind, detail, ut);
        }

        private static bool AddToolUse(Recording rec, ToolKind kind, string detail, double ut)
        {
            if (string.IsNullOrEmpty(detail))
                detail = null;
            List<ToolUse> before = rec.ToolUses;
            for (int i = 0; before != null && i < before.Count; i++)
                if (before[i].Kind == kind && before[i].Detail == detail && before[i].FirstUT <= ut)
                    return false;
            rec.ToolUses = ToolUseFacts.Union(before,
                new List<ToolUse> { new ToolUse { Kind = kind, Detail = detail, FirstUT = ut } });
            ParsekLog.Info(FactCapture.Tag, "Tool used in this flight: kind=" + kind
                + " detail=" + (detail ?? "none")
                + " ut=" + ut.ToString("R", CultureInfo.InvariantCulture)
                + " rec=" + rec.RecordingId);
            return true;
        }

        /// <summary>
        /// The tools already on when a recording starts, noted at its start: changed gravity, the
        /// test tooling live at that moment, KSP's cheat switches and an install that is not the race's (design 7.12).
        /// </summary>
        internal void NoteToolsOnAtStart(string gravityDetail, double startUT)
        {
            if (gravityDetail != null)
                NoteToolUse(ToolKind.GravityHack, gravityDetail, startUT);
            List<string> live = FactCapture.LiveTestTooling();
            for (int i = 0; live != null && i < live.Count; i++)
                NoteToolUse(ToolKind.TestTooling, live[i], startUT);
            foreach (string leftOn in DebugActions.LeftOn())
                NoteToolUse(ToolKind.DebugAction, leftOn, startUT);
            BeginToolLooks(startUT);
        }

        /// <summary>
        /// Notes the recorded vessel's parts, and those stowed in it, whose values are not the race's.
        /// Looks at the vessel only when the install has such parts.
        /// </summary>
        internal void NoteChangedParts(Vessel recorded, double ut)
        {
            HashSet<string> changed = FactCapture.ChangedPartNames;
            if (changed == null || !IsRecording)
                return;
            List<string> details = ToolUseDecision.ChangedPartDetails(ReadParts(recorded), changed);
            for (int i = 0; i < details.Count; i++)
                NoteToolUse(ToolKind.ContentDiffers, details[i], ut);
        }

        /// <summary>
        /// The same for a ship of the tree an EVA engineer has just attached a part to. The kerbal is the
        /// recorded vessel then, so no change of the ship reaches the recorder.
        /// </summary>
        internal static void NoteChangedPartsOfMember(RecordingTree tree, Vessel member, double ut)
        {
            HashSet<string> changed = FactCapture.ChangedPartNames;
            if (changed == null || tree == null || member == null
                || !tree.BackgroundMap.TryGetValue(member.persistentId, out string recordingId)
                || !tree.Recordings.TryGetValue(recordingId, out Recording rec))
                return;
            List<string> details = ToolUseDecision.ChangedPartDetails(ReadParts(member), changed);
            for (int i = 0; i < details.Count; i++)
                AddToolUse(rec, ToolKind.ContentDiffers, details[i], ut);
        }

        // Launch clamps stay on the ground. A stowed part's name and variant are its inventory's own.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<KeyValuePair<string, string>> ReadParts(Vessel vessel)
        {
            var parts = new List<KeyValuePair<string, string>>();
            foreach (Part part in vessel.parts)
            {
                if (part == null)
                    continue;
                if (part.FindModuleImplementing<LaunchClamp>() == null)
                    parts.Add(new KeyValuePair<string, string>(part.partInfo?.name, part.variants?.SelectedVariant?.Name));
                foreach (ModuleInventoryPart inventory in part.FindModulesImplementing<ModuleInventoryPart>())
                {
                    if (inventory.storedParts == null)
                        continue;
                    foreach (StoredPart stored in inventory.storedParts.Values)
                        parts.Add(new KeyValuePair<string, string>(stored.partName, stored.variantName));
                }
            }
            return parts;
        }

        /// <summary>There is a flight for <see cref="NoteToolUseOnActiveRecording"/> to note a use on.</summary>
        internal static bool IsAFlightRecorded => Patches.PhysicsFramePatch.ActiveRecorder?.IsRecording ?? false;

        /// <summary>
        /// Notes a use on the flight being recorded, for a site that does not hold the recorder. The
        /// save's own mark, when the tool has one, is not this method's.
        /// </summary>
        internal static bool NoteToolUseOnActiveRecording(ToolKind kind, string detail, double ut)
        {
            FlightRecorder recorder = Patches.PhysicsFramePatch.ActiveRecorder;
            return recorder != null && recorder.NoteToolUse(kind, detail, ut);
        }
    }
}
