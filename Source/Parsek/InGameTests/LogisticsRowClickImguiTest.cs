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
    /// </summary>
    public sealed class LogisticsRowClickImguiTest
    {
        private const string LogTag = "TestRunner";
        private const int MaxWaitFrames = 120;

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
            try
            {
                window.SetRowExpandedForTesting(route.Id, false);
                yield return hand.WaitMeasured();
                InGameAssert.IsTrue(hand.Measured, "the route's row was never drawn");
                Rect row = hand.Row;
                Rect buttons = hand.Interact;
                float middle = row.y + row.height * 0.5f;
                bool advanced = hand.HasEveryCell;
                Log("row=" + F(row) + " interact=" + F(buttons) + " every=" + F(hand.Every)
                    + " advanced=" + (advanced ? "true" : "false"));

                yield return Click(hand, window, route.Id, "number", new Vector2(row.x + 8f, middle), true);
                yield return Click(hand, window, route.Id, "status", new Vector2(buttons.x - 12f, middle), false);
                // The name is a button of its own: one click, one toggle.
                yield return Click(hand, window, route.Id, "name", new Vector2(row.x + 90f, row.y + 10f), true);
                yield return Click(hand, window, route.Id, "from-to", new Vector2(row.x + 90f, row.y + 38f), false);
                yield return Click(hand, window, route.Id, "beside-buttons",
                    new Vector2(buttons.x + 2f, buttons.y + 6f), false);
                if (advanced)
                    yield return Click(hand, window, route.Id, "every-cell",
                        new Vector2(hand.Every.xMax - 4f, hand.Every.y + 10f), false);
                yield return Click(hand, window, route.Id, "end-open", new Vector2(row.x + 8f, middle), true);
            }
            finally
            {
                rows.RowBeginForTesting = null;
                rows.RowEndForTesting = null;
            }
        }

        private static IEnumerator Click(Hand hand, LogisticsWindowUI window, string key, string where,
            Vector2 at, bool expandedAfter)
        {
            bool before = window.IsRowExpandedForTesting(key);
            hand.Start(at);
            for (int i = 0; i < MaxWaitFrames && !hand.Done; i++)
                yield return null;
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
            private int next = 2; // 0 press, 1 release, 2 idle
            private bool delivering;

            internal Rect Row;
            internal Rect Every;
            internal Rect Interact;
            internal bool HasEveryCell;
            internal bool Measured;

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
                e.mousePosition = at;
                e.button = 0;
                e.type = next == 0 ? EventType.MouseDown : EventType.MouseUp;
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
