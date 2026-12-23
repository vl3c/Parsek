using System.Collections.Generic;
using System.Globalization;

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

            if (string.IsNullOrEmpty(detail))
                detail = null;
            List<ToolUse> before = treeRec.ToolUses;
            for (int i = 0; before != null && i < before.Count; i++)
                if (before[i].Kind == kind && before[i].Detail == detail && before[i].FirstUT <= ut)
                    return false;
            treeRec.ToolUses = ToolUseFacts.Union(before,
                new List<ToolUse> { new ToolUse { Kind = kind, Detail = detail, FirstUT = ut } });
            ParsekLog.Info(FactCapture.Tag, "Tool used in this flight: kind=" + kind
                + " detail=" + (detail ?? "none")
                + " ut=" + ut.ToString("R", CultureInfo.InvariantCulture)
                + " rec=" + activeRecId);
            return true;
        }

        /// <summary>
        /// The tools already on when a recording starts, noted at its start: changed gravity and the
        /// test tooling live at that moment (design 7.12).
        /// </summary>
        internal void NoteToolsOnAtStart(string gravityDetail, double startUT)
        {
            if (gravityDetail != null)
                NoteToolUse(ToolKind.GravityHack, gravityDetail, startUT);
            List<string> live = FactCapture.LiveTestTooling();
            for (int i = 0; live != null && i < live.Count; i++)
                NoteToolUse(ToolKind.TestTooling, live[i], startUT);
        }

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
