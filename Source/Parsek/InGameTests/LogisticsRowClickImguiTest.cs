using System;
using System.Collections;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A click anywhere on a route's row in the live Logistics window opens and closes the row,
    /// and a click on its buttons does not (owner, 2026-12-30; lane RVR-30). A real mouse press
    /// needs the cursor and the game window's focus, so while the row draws its Repaint pass the
    /// test turns that event into a press, and a later one into the release, at a chosen point
    /// of the row. The row's own controls and layout see them as they see real ones.
    /// <para>Unity hides a press from every control while the pointer is outside the visible part
    /// of the list, so for that one pass the row's <c>GUI.matrix</c> is shifted until the real
    /// pointer, wherever it is, falls on the chosen point. No focus is needed.</para>
    /// </summary>
    public sealed class LogisticsRowClickImguiTest
    {
        private const string LogTag = "TestRunner";
        private const int MaxWaitFrames = 120;
        private const int BasicSweepPoints = 9;

        [InGameTest(Category = "LogisticsRowClick", Scene = GameScenes.FLIGHT,
            Description = "A click anywhere on a supply route's row opens and closes it, once per click, and a click among its buttons does neither")]
        public IEnumerator ClickAnywhereOnARouteRow_TogglesIt_ButNotAmongItsButtons()
        {
            ParsekUI ui = ParsekUI.ActiveInstance;
            LogisticsWindowUI window = ui != null ? ParsekWindowSet.Of(ui).GetLogisticsUI() : null;
            Route route = RouteStore.CommittedRoutes.Count > 0 ? RouteStore.CommittedRoutes[0] : null;
            if (window == null || !window.IsOpen || route == null || string.IsNullOrEmpty(route.Id))
            {
                InGameAssert.Skip("Needs the Logistics window open on a save with a supply route");
                yield break;
            }

            RowClickArea rows = window.RowClicksForTesting;
            var hand = new Hand(rows, route.Id);
            rows.RowBeginForTesting = hand.RowBegin;
            rows.RowEndForTesting = hand.RowEnd;
            rows.PointerForTesting = Vector2.zero;
            UiComplexityMode playersMode = ParsekUI.AppliedUiComplexityMode;
            try
            {
                window.SetRowExpandedForTesting(route.Id, false);
                yield return hand.WaitMeasured();
                InGameAssert.IsTrue(hand.Measured, "the route's row was never drawn");
                Rect row = hand.Row;
                Rect buttons = hand.Interact;
                bool advanced = hand.HasEveryCell;
                Log("row=" + F(row) + " interact=" + F(buttons) + " every=" + F(hand.Every)
                    + " advanced=" + (advanced ? "true" : "false"));

                yield return Click(hand, window, route.Id, "number", h => LeftEdge(h.Row), true);
                yield return Click(hand, window, route.Id, "status",
                    h => new Vector2(h.Interact.x - 12f, Middle(h.Row)), false);
                // The name is a button of its own: one click, one toggle.
                yield return Click(hand, window, route.Id, "name", h => new Vector2(h.Row.x + 90f, h.Row.y + 10f), true);
                yield return Click(hand, window, route.Id, "from-to", h => new Vector2(h.Row.x + 90f, h.Row.y + 38f), false);
                yield return Click(hand, window, route.Id, "beside-buttons",
                    h => new Vector2(h.Interact.x + 2f, h.Interact.y + 6f), false);
                if (advanced)
                    yield return Click(hand, window, route.Id, "every-cell",
                        h => new Vector2(h.Every.xMax - 4f, h.Every.y + 10f), false);

                // Basic holds no control outside the buttons: every column of the row toggles it.
                ParsekUI.SetUiComplexityMode(UiComplexityMode.Basic);
                for (int i = 0; i < MaxWaitFrames && (hand.HasEveryCell
                    || ParsekUI.AppliedUiComplexityMode != UiComplexityMode.Basic); i++)
                    yield return null;
                InGameAssert.IsTrue(!hand.HasEveryCell, "the row still holds the Every controls in Basic");
                yield return null;
                bool open = false;
                for (int i = 0; i < BasicSweepPoints; i++)
                {
                    float part = i / (float)(BasicSweepPoints - 1);
                    open = !open;
                    yield return Click(hand, window, route.Id, "basic-" + i.ToString(CultureInfo.InvariantCulture),
                        h => new Vector2(Mathf.Lerp(h.Row.x + 8f, h.Interact.x - 12f, part), h.Row.y + 10f), open);
                }
                Log("basic sweep points=" + BasicSweepPoints.ToString(CultureInfo.InvariantCulture) + " all toggled");
            }
            finally
            {
                rows.RowBeginForTesting = null;
                rows.RowEndForTesting = null;
                rows.PointerForTesting = null;
                ParsekUI.SetUiComplexityMode(playersMode);
            }
        }

        private static float Middle(Rect r) => r.y + r.height * 0.5f;

        private static Vector2 LeftEdge(Rect row) => new Vector2(row.x + 8f, Middle(row));

        // The point is taken from the row as it is drawn at that moment: an open row can bring a
        // scrollbar, which moves the columns.
        private static IEnumerator Click(Hand hand, LogisticsWindowUI window, string key, string where,
            Func<Hand, Vector2> pointOf, bool expandedAfter)
        {
            Vector2 at = pointOf(hand);
            bool before = window.IsRowExpandedForTesting(key);
            hand.Start(at);
            for (int i = 0; i < MaxWaitFrames && !hand.Done; i++)
                yield return null;
            InGameAssert.IsTrue(hand.Refused == null, "Unity did not take the test's own " + hand.Refused
                + " at '" + where + "', so the row was not tested");
            InGameAssert.IsTrue(hand.Done, "the click at '" + where + "' was never delivered");
            yield return null;
            bool after = window.IsRowExpandedForTesting(key);
            Log("click where=" + where + " at=(" + F(at.x) + "," + F(at.y) + ") expanded="
                + (before ? "true" : "false") + "->" + (after ? "true" : "false"));
            InGameAssert.AreEqual(expandedAfter, after, "row state after the click at '" + where + "'");
        }

        private static void Log(string text) => ParsekLog.Info(LogTag, "LogisticsRowClick: " + text);

        private static string F(float v) => v.ToString("F0", CultureInfo.InvariantCulture);

        private static string F(Rect r) => "(" + F(r.x) + "," + F(r.y) + "," + F(r.width) + "," + F(r.height) + ")";

        /// <summary>Delivers one press and one release to one row, each inside a Repaint pass.</summary>
        private sealed class Hand
        {
            private readonly RowClickArea rows;
            private readonly string key;
            private Vector2 at;
            private Vector2 realPosition;
            private Matrix4x4 realMatrix;
            private int next = 2; // 0 press, 1 release, 2 idle
            private bool delivering;

            internal Rect Row;
            internal Rect Every;
            internal Rect Interact;
            internal bool HasEveryCell;
            internal bool Measured;

            /// <summary>The event Unity showed the row as something else, null when none.</summary>
            internal string Refused;

            internal Hand(RowClickArea rows, string key)
            {
                this.rows = rows;
                this.key = key;
            }

            internal bool Done => next > 1 && !delivering;

            internal void Start(Vector2 point)
            {
                at = point;
                next = 0;
            }

            internal IEnumerator WaitMeasured()
            {
                for (int i = 0; i < MaxWaitFrames && !Measured; i++)
                    yield return null;
            }

            internal void RowBegin(string rowKey)
            {
                Event e = Event.current;
                if (rowKey != key || next > 1 || e.type != EventType.Repaint)
                    return;
                delivering = true;
                realPosition = e.mousePosition;
                realMatrix = GUI.matrix;
                GUI.matrix = realMatrix * Matrix4x4.Translate(realPosition - at);
                // An empty clip pushed and popped has Unity ask again whether the pointer is inside.
                GUI.BeginClip(new Rect(0f, 0f, 1f, 1f));
                GUI.EndClip();
                Vector2 shifted = e.mousePosition;
                e.mousePosition = at;
                e.button = 0;
                EventType wanted = next == 0 ? EventType.MouseDown : EventType.MouseUp;
                e.type = wanted;
                if (e.type != wanted)
                    Refused = Refused ?? wanted + " (read back as " + e.type + ", pointer (" + F(realPosition.x)
                        + "," + F(realPosition.y) + ") shifted to (" + F(shifted.x) + "," + F(shifted.y) + "))";
            }

            internal void RowEnd(string rowKey, Rect row)
            {
                Event e = Event.current;
                if (rowKey != key)
                    return;
                if (delivering)
                {
                    delivering = false;
                    next++;
                    e.type = EventType.Repaint;
                    GUI.matrix = realMatrix;
                    e.mousePosition = realPosition;
                    return;
                }
                if (e.type != EventType.Repaint || row.width <= 1f)
                    return;
                Row = row;
                int count = rows.ExcludedCountForTesting;
                HasEveryCell = count == 2;
                if (HasEveryCell)
                    Every = rows.ExcludedForTesting(0);
                if (count > 0)
                    Interact = rows.ExcludedForTesting(count - 1);
                Measured = count > 0;
            }
        }
    }
}
