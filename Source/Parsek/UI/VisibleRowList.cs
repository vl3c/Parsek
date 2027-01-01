using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The IMGUI half of <see cref="VisibleRowWindow"/> for one scrolling list: draws the empty
    /// space for the rows out of view, measures the drawn ones, keeps the row set still while a
    /// mouse button is held on a row, keeps an open text field focused while rows come and go
    /// above it, and says in one log line what a pass of the list costs.
    ///
    /// <para>Use, on every event: <see cref="BeginTiming"/>; inside the scroll view
    /// <see cref="BeginRows"/>, then for each row <see cref="BeginRow"/>, the row (ONE layout
    /// group or control) and <see cref="EndRow"/> when it answered true, then
    /// <see cref="EndRows"/>; right after EndScrollView <see cref="CaptureListView"/>; at the
    /// end <see cref="LogDraw"/>.</para>
    /// </summary>
    internal sealed class VisibleRowList
    {
        private readonly VisibleRowWindow window = new VisibleRowWindow();
        // Fixed rate-limit key and first words of this list's log line.
        private readonly string logKey;
        private readonly string logName;

        // The list area as the last Repaint laid it out; empty until one ran.
        private Rect listViewRect;

        // True from a press on one of the rows until the button is let go. The scroll bar's own
        // drag does not count: its controls come before every row.
        private bool rowPressHeld;
        private bool hotControlBeforeRows;

        // The open edit field (its IMGUI name) while the list has one.
        private string editFieldName;
        private MovingFieldFocus editFieldFocus;
        // The last BeginRow call was for the row that holds the open field.
        private bool drawingEditedRow;

        // What one pass of the list costs, since the last log line.
        private readonly System.Diagnostics.Stopwatch passWatch = new System.Diagnostics.Stopwatch();
        private int passCount;
        private double passMsSum;
        private double passMsMax;
        // The slowest single row: says whether a slow pass was slow in one row or outside them.
        private double rowMsMax;
        private double rowStartMs;
        // Memory the passes took, and the clean-ups of the game's memory that ran inside one:
        // each stops the game for as long as the whole heap takes to look through.
        private long passBytesSum;
        private int passGcCount;
        private long passStartBytes;
        private int passStartGcs;

        internal VisibleRowList(string logKey, string logName)
        {
            this.logKey = logKey;
            this.logName = logName;
        }

        /// <summary>True when the last Layout left no row out, so every row's rect is real.</summary>
        internal bool DrewEveryRow => window.DrewEveryRow;

        /// <summary>The row the last <see cref="BeginRow"/> asked about is the topmost one whose
        /// first line of text can be read.</summary>
        internal bool AtFirstRowInView => window.AtFirstRowInView;

        /// <summary>Right after BeginScrollView (and the list's own box), on every event.</summary>
        /// <param name="windowHeight">The window's own height: the list area is never taller, and the
        /// first Layout does not know the area yet.</param>
        /// <param name="heightSignature">Anything but the width that row heights depend on.</param>
        /// <param name="drawAll">Draw every row this pass: a jump to a row measures real rects.</param>
        /// <param name="openEditField">The IMGUI name of the text field open in one of the rows.</param>
        /// <param name="holdRows">Draw the same rows as the last Layout (a mouse button is held
        /// on a control drawn after the list).</param>
        internal void BeginRows(float scrollY, float windowHeight, int heightSignature, bool drawAll, string openEditField = null,
            bool holdRows = false)
        {
            bool layout = Event.current.type == EventType.Layout;
            hotControlBeforeRows = GUIUtility.hotControl != 0;
            editFieldFocus.BeginPass();
            drawingEditedRow = false;
            if (!layout)
            {
                window.BeginPass(false, default);
                return;
            }

            if (!hotControlBeforeRows)
                rowPressHeld = false;
            // An edit that ended by Enter or Escape leaves its control number focused. The next
            // set of rows can give that number to another field, which would open its edit.
            if (editFieldName != null && openEditField != editFieldName)
                editFieldFocus.End();
            editFieldName = openEditField;

            window.BeginPass(true, new VisibleRowPass
            {
                ScrollY = scrollY,
                ViewportHeight = listViewRect.height > 0f ? listViewRect.height : windowHeight,
                ViewportWidth = listViewRect.width,
                HeightSignature = heightSignature,
                Now = Time.realtimeSinceStartup,
                // A GUI dump lists every row.
                DrawAll = drawAll || GuiTreeRecorder.ArmedFlag,
                Hold = rowPressHeld || holdRows,
                KeepDrawn = openEditField != null,
                PressHeld = hotControlBeforeRows,
            });
        }

        /// <summary>Before each row. False: the row is out of view, draw nothing for it.</summary>
        internal bool BeginRow(VisibleRowKey key, bool holdsOpenField = false)
        {
            bool draw = window.Row(key, holdsOpenField, out bool hasSpace, out float space);
            if (hasSpace)
                GUILayout.Space(space);
            drawingEditedRow = draw && holdsOpenField;
            if (!drawingEditedRow && window.MustDrawRowMoves && Event.current.type == EventType.Layout)
                editFieldFocus.Take();
            if (draw)
                rowStartMs = passWatch.Elapsed.TotalMilliseconds;
            return draw;
        }

        /// <summary>After each drawn row, right after its own group has closed.</summary>
        internal void EndRow()
        {
            double rowMs = passWatch.Elapsed.TotalMilliseconds - rowStartMs;
            if (rowMs > rowMsMax) rowMsMax = rowMs;
            if (drawingEditedRow)
            {
                drawingEditedRow = false;
                editFieldFocus.GiveBack(editFieldName);
                editFieldFocus.Seen(editFieldName);
            }
            if (Event.current.type != EventType.Repaint)
                return;
            Rect r = GUILayoutUtility.GetLastRect();
            window.Measured(r.y, r.height);
        }

        /// <summary>After the last row, inside the scroll view.</summary>
        internal void EndRows()
        {
            if (window.EndPass(out float space))
                GUILayout.Space(space);
            if (!hotControlBeforeRows && GUIUtility.hotControl != 0)
                rowPressHeld = true;
        }

        /// <summary>Right after EndScrollView.</summary>
        internal void CaptureListView()
        {
            if (Event.current.type == EventType.Repaint)
                listViewRect = GUILayoutUtility.GetLastRect();
        }

        internal void BeginTiming()
        {
            passStartGcs = System.GC.CollectionCount(0);
            passStartBytes = System.GC.GetTotalMemory(false);
            passWatch.Reset();
            passWatch.Start();
        }

        /// <summary>The list's one log line, with what a pass has cost since the last one.
        /// <paramref name="counts"/> is the window's own part of it.</summary>
        internal void LogDraw(System.Func<string> counts)
        {
            double ms = passWatch.Elapsed.TotalMilliseconds;
            passCount++;
            passMsSum += ms;
            if (ms > passMsMax) passMsMax = ms;
            int gcs = System.GC.CollectionCount(0) - passStartGcs;
            passGcCount += gcs;
            // Across a clean-up the difference says nothing.
            if (gcs == 0)
                passBytesSum += System.GC.GetTotalMemory(false) - passStartBytes;
            if (Event.current.type != EventType.Repaint)
                return;
            ParsekLog.VerboseRateLimited("UI", logKey,
                () =>
                {
                    CultureInfo ic = CultureInfo.InvariantCulture;
                    string line = $"{logName}: {counts()} " +
                        $"listed={window.TotalRows} drawn={window.DrawnRows} passes={passCount} " +
                        $"passMsAvg={(passMsSum / passCount).ToString("F2", ic)} " +
                        $"passMsMax={passMsMax.ToString("F2", ic)} rowMsMax={rowMsMax.ToString("F2", ic)} " +
                        $"passKbAvg={(passBytesSum / 1024d / passCount).ToString("F1", ic)} passGcs={passGcCount}";
                    passBytesSum = 0;
                    passGcCount = 0;
                    passCount = 0;
                    passMsSum = 0d;
                    passMsMax = 0d;
                    rowMsMax = 0d;
                    return line;
                }, 5.0);
        }
    }
}
