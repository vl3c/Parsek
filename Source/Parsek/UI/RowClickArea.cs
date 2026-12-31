using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A click anywhere on a table row outside the cells that hold controls (owner, 2026-12-30:
    /// the Logistics rows open and close this way). The row calls <see cref="Begin"/> before its
    /// first control, <see cref="Exclude"/> right after each cell with controls and
    /// <see cref="End"/> right after its horizontal group closes.
    ///
    /// <para>The press and the release are only read, never used: the whole window drags by its
    /// background, and <c>GUI.DragWindow</c> has to see both. A pointer that moved further than
    /// <see cref="MaxTravelPixels"/> between them dragged the window and is no click. An event a
    /// control of the row took reads as Used and is no row click either.</para>
    /// </summary>
    internal sealed class RowClickArea
    {
        internal const float MaxTravelPixels = 5f;
        internal const int MaxExcluded = 2;

        private readonly Rect[] excluded = new Rect[MaxExcluded];
        private int excludedCount;
        private string pressedKey;
        private Vector2 pressedAt;

        /// <summary>In-game test hooks, null in every player build: before a row's first
        /// control, and at its end with the row's rect.</summary>
        internal Action<string> RowBeginForTesting;
        internal Action<string, Rect> RowEndForTesting;

        /// <summary>In-game test hook, null in every player build: the pointer on the screen, so
        /// the real mouse moving under the test is no drag.</summary>
        internal Vector2? PointerForTesting;

        internal int ExcludedCountForTesting => excludedCount;
        internal Rect ExcludedForTesting(int index) => excluded[index];

        internal void Begin(string key)
        {
            excludedCount = 0;
            RowBeginForTesting?.Invoke(key);
        }

        /// <summary>Keeps the last laid-out cell out of the row's click area.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Exclude()
        {
            if (HasRects(Event.current.type) && excludedCount < MaxExcluded)
                excluded[excludedCount++] = GUILayoutUtility.GetLastRect();
        }

        /// <summary>True on the event that completes a click on the row.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool End(string key)
        {
            Event e = Event.current;
            Rect row = HasRects(e.type) ? GUILayoutUtility.GetLastRect() : default;
            bool clicked = (e.type == EventType.MouseDown || e.type == EventType.MouseUp)
                && Observe(e.type, e.button, key, Contains(row, e.mousePosition),
                    PointerForTesting ?? (Vector2)Input.mousePosition);
            RowEndForTesting?.Invoke(key, row);
            return clicked;
        }

        // GetLastRect answers a dummy on Layout and Used events.
        private static bool HasRects(EventType type) => type != EventType.Layout && type != EventType.Used;

        private bool Contains(Rect row, Vector2 point)
        {
            return InArea(row, excluded, excludedCount, point);
        }

        internal static bool InArea(Rect row, Rect[] excluded, int excludedCount, Vector2 point)
        {
            if (!row.Contains(point))
                return false;
            for (int i = 0; i < excludedCount; i++)
                if (excluded[i].Contains(point))
                    return false;
            return true;
        }

        /// <summary>
        /// One press or release seen by row <paramref name="key"/>. <paramref name="pointer"/> is
        /// the pointer on the screen, not in the window: a dragged window moves with it.
        /// </summary>
        internal bool Observe(EventType type, int button, string key, bool inArea, Vector2 pointer)
        {
            if (button != 0 || key == null)
                return false;
            if (type == EventType.MouseDown)
            {
                if (inArea)
                {
                    pressedKey = key;
                    pressedAt = pointer;
                }
                else if (pressedKey == key)
                {
                    pressedKey = null;
                }
                return false;
            }
            if (type != EventType.MouseUp || pressedKey != key)
                return false;
            pressedKey = null;
            return inArea && (pointer - pressedAt).sqrMagnitude <= MaxTravelPixels * MaxTravelPixels;
        }
    }
}
