namespace Parsek
{
    // The rows in view: the tab draws only those, with an empty space for the rest (VisibleRowList).
    internal partial class RecordingsTableUI
    {
        // The row kinds of VisibleRowKey, one for each row method.
        private const int RowKindFolder = 0;
        private const int RowKindBlock = 1;
        private const int RowKindSection = 2;
        private const int RowKindRecording = 3;
        // The STASH group lists recordings that have a row of their own elsewhere in the tree.
        private const int RowKindStashRecording = 4;
        private const int RowKindStash = 5;

        private readonly VisibleRowList rowList =
            new VisibleRowList("recordings-tab-draw", "Recordings tab");

        internal float RecordingsScrollYForTesting
        {
            get => recordingsScrollPos.y;
            set => recordingsScrollPos.y = value;
        }

        // The IMGUI name of the open edit field, null when none is open.
        private string OpenEditFieldName()
        {
            if (renamingRecordingId != null) return "RecRename";
            if (renamingGroup != null) return "GrpRename";
            return loopPeriodFocusedRi >= 0 ? "LoopPeriod_" + loopPeriodFocusedRi : null;
        }

        private bool RowHoldsOpenField(Recording rec, int ri)
            => renamingRecordingId != null
                ? renamingRecordingId == rec.RecordingId
                : renamingGroup == null && loopPeriodFocusedRi == ri;
    }
}
