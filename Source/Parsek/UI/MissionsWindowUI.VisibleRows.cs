namespace Parsek
{
    // The rows in view: the tab draws only those, with an empty space for the rest (VisibleRowList).
    internal partial class MissionsWindowUI
    {
        // The row kinds of VisibleRowKey, one for each row method.
        private const int RowKindMissionBar = 0;
        private const int RowKindVessel = 1;
        private const int RowKindInterval = 2;
        private const int RowKindChapter = 3;
        private const int RowKindDockPartner = 4;

        private readonly VisibleRowList rowList =
            new VisibleRowList("missions-tab-draw", "Missions tab");

        // The texts of the drawn rows, kept between passes.
        private readonly KeptRowTexts figures = new KeptRowTexts();
        private readonly KeptLabels vesselLabels = new KeptLabels();
        private readonly KeptLabels summaryLabels = new KeptLabels();

        // The IMGUI name of the open edit field, null when none is open.
        private string OpenEditFieldName()
        {
            if (renamingMissionId != null) return "MissionRename";
            if (renamingVesselKey != null) return "MissionShipRename";
            return loopPeriodFocusedMissionId != null
                ? LoopPeriodControlName(loopPeriodFocusedMissionId) : null;
        }

        private static string LoopPeriodControlName(string missionId) => "MissionLoopPeriod_" + missionId;

        // Before each row. False: the row is out of view, draw nothing for it.
        private bool BeginRow(int kind, Mission mission, string id, bool holdsOpenField = false)
            => rowList.BeginRow(new VisibleRowKey(mission.Id, id, kind), holdsOpenField);

        private void EndRow() => rowList.EndRow();
    }
}
