using UnityEngine;

namespace Parsek
{
    // The rows in view: the tab draws only those, with an empty space for the rest (VisibleRowWindow), and measures what a pass of the list costs.
    internal partial class MissionsWindowUI
    {
        // The row kinds of VisibleRowKey. Two rows of one kind have the same margins, so a new
        // row method with other margins takes a kind of its own.
        private const int RowKindMissionBar = 0;
        private const int RowKindVessel = 1;
        private const int RowKindInterval = 2;
        private const int RowKindChapter = 3;
        private const int RowKindDockPartner = 4;

        private readonly VisibleRowWindow rowWindow = new VisibleRowWindow();

        // The list area as the last Repaint laid it out; empty until one ran.
        private Rect listViewRect;

        // True from a press on one of the rows until the button is let go. The scroll bar's own
        // drag does not count: its controls come before every row.
        private bool rowPressHeld;
        private bool hotControlBeforeRows;

        // The open edit field (its IMGUI name) while the tab has one, and the control number it
        // had when it was last seen focused.
        private string editFieldName;
        private int editFieldControlId;
        // Rows were added above the open field this Layout, so its number moved: focus it again
        // when it has drawn.
        private bool refocusEditField;
        // The last Row call was for the row that holds the open field.
        private bool drawingEditedRow;

        // What one pass of the tab costs, since the last "Missions tab:" line.
        private readonly System.Diagnostics.Stopwatch passWatch = new System.Diagnostics.Stopwatch();
        private int passCount;
        private double passMsSum;
        private double passMsMax;

        // The IMGUI name of the open edit field, null when none is open.
        private string OpenEditFieldName()
        {
            if (renamingMissionId != null) return "MissionRename";
            if (renamingVesselKey != null) return "MissionShipRename";
            return loopPeriodFocusedMissionId != null
                ? LoopPeriodControlName(loopPeriodFocusedMissionId) : null;
        }

        private static string LoopPeriodControlName(string missionId) => "MissionLoopPeriod_" + missionId;

        // Right after BeginScrollView, on every event.
        private void BeginRows()
        {
            bool layout = Event.current.type == EventType.Layout;
            hotControlBeforeRows = GUIUtility.hotControl != 0;
            refocusEditField = false;
            drawingEditedRow = false;
            if (!layout)
            {
                rowWindow.BeginPass(false, default);
                return;
            }

            if (!hotControlBeforeRows)
                rowPressHeld = false;
            string openField = OpenEditFieldName();
            // An edit that ended by Enter or Escape leaves its control number focused. The next
            // set of rows can give that number to another field, which would open its edit.
            if (editFieldName != null && openField != editFieldName)
            {
                if (editFieldControlId != 0 && GUIUtility.keyboardControl == editFieldControlId)
                    GUIUtility.keyboardControl = 0;
                editFieldControlId = 0;
            }
            editFieldName = openField;

            rowWindow.BeginPass(true, new VisibleRowPass
            {
                ScrollY = scrollPos.y,
                ViewportHeight = listViewRect.height,
                ViewportWidth = listViewRect.width,
                HeightSignature = (int)ParsekUI.AppliedUiComplexityMode,
                Now = Time.realtimeSinceStartup,
                // A reveal measures real rects, and a GUI dump lists every row.
                DrawAll = pendingRevealMissionId != null || GuiTreeRecorder.ArmedFlag,
                Hold = rowPressHeld,
                KeepDrawn = openField != null,
            });
        }

        // Before each row. False: the row is out of view, draw nothing for it.
        private bool BeginRow(int kind, Mission mission, string id, bool holdsOpenField = false)
        {
            bool draw = rowWindow.Row(new VisibleRowKey(mission.Id, id, kind), holdsOpenField,
                out bool hasSpace, out float space);
            if (hasSpace)
                GUILayout.Space(space);
            drawingEditedRow = draw && holdsOpenField;
            // Until the open field draws with its new number, no other field may answer to the
            // old one.
            if (!drawingEditedRow && editFieldControlId != 0 && rowWindow.GrewThisPass
                && Event.current.type == EventType.Layout
                && GUIUtility.keyboardControl == editFieldControlId)
            {
                GUIUtility.keyboardControl = 0;
                refocusEditField = true;
            }
            return draw;
        }

        // After each drawn row's own group has closed.
        private void EndRow()
        {
            if (drawingEditedRow)
            {
                drawingEditedRow = false;
                if (refocusEditField)
                {
                    refocusEditField = false;
                    GUI.FocusControl(editFieldName);
                }
                if (GUI.GetNameOfFocusedControl() == editFieldName)
                    editFieldControlId = GUIUtility.keyboardControl;
            }
            if (Event.current.type != EventType.Repaint)
                return;
            Rect r = GUILayoutUtility.GetLastRect();
            rowWindow.Measured(r.y, r.height);
        }

        // After the last row, inside the scroll view.
        private void EndRows()
        {
            if (rowWindow.EndPass(out float space))
                GUILayout.Space(space);
            if (!hotControlBeforeRows && GUIUtility.hotControl != 0)
                rowPressHeld = true;
        }

        // Right after EndScrollView.
        private void CaptureListView()
        {
            if (Event.current.type == EventType.Repaint)
                listViewRect = GUILayoutUtility.GetLastRect();
        }

        private void BeginPassTiming()
        {
            passWatch.Reset();
            passWatch.Start();
        }

        // The draw's one log line, with what a pass has cost since the last one.
        private void LogTabDraw(int missionCount, int rowCount)
        {
            double ms = passWatch.Elapsed.TotalMilliseconds;
            passCount++;
            passMsSum += ms;
            if (ms > passMsMax) passMsMax = ms;
            if (Event.current.type != EventType.Repaint)
                return;
            ParsekLog.VerboseRateLimited("UI", "missions-tab-draw",
                () =>
                {
                    var ic = System.Globalization.CultureInfo.InvariantCulture;
                    string line = $"Missions tab: missions={missionCount} rows={rowCount} " +
                        $"listed={rowWindow.TotalRows} drawn={rowWindow.DrawnRows} passes={passCount} " +
                        $"passMsAvg={(passMsSum / passCount).ToString("F2", ic)} " +
                        $"passMsMax={passMsMax.ToString("F2", ic)}";
                    passCount = 0;
                    passMsSum = 0d;
                    passMsMax = 0d;
                    return line;
                }, 5.0);
        }
    }
}
