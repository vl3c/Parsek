using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The layout options of table cells, each made once. <c>GUILayout.Width</c> makes a new option
    /// (and the call a new array) every time, about 100 bytes a cell: a table of thirty rows and
    /// fifteen columns threw 45 KB away on every pass. IMGUI only reads an option while it lays the
    /// control out, so one can serve any number of cells.
    /// </summary>
    internal static class KeptGUILayout
    {
        // A cell width comes from a constant or from the window's own size, so a window dragged
        // wider and wider asks for new ones without end.
        private const int Cap = 512;

        private static readonly Dictionary<(float, float), GUILayoutOption[]> widths =
            new Dictionary<(float, float), GUILayoutOption[]>();
        private static readonly Dictionary<(float, float), GUILayoutOption[]> fullHeights =
            new Dictionary<(float, float), GUILayoutOption[]>();
        private static readonly Dictionary<(float, float), GUILayoutOption[]> sizes =
            new Dictionary<(float, float), GUILayoutOption[]>();
        private static readonly Dictionary<(float, float), GUILayoutOption[]> minHeights =
            new Dictionary<(float, float), GUILayoutOption[]>();
        private static readonly Dictionary<(float, float), GUILayoutOption[]> heights =
            new Dictionary<(float, float), GUILayoutOption[]>();

        /// <summary><c>GUILayout.Width(width)</c>.</summary>
        internal static GUILayoutOption[] Width(float width)
            => widths.TryGetValue((width, 0f), out GUILayoutOption[] kept) ? kept
                : Keep(widths, (width, 0f), new[] { GUILayout.Width(width) });

        /// <summary><c>GUILayout.Width(width), GUILayout.ExpandHeight(true)</c>: a cell as tall as
        /// its row.</summary>
        internal static GUILayoutOption[] FullHeight(float width)
            => fullHeights.TryGetValue((width, 0f), out GUILayoutOption[] kept) ? kept
                : Keep(fullHeights, (width, 0f), new[] { GUILayout.Width(width), GUILayout.ExpandHeight(true) });

        /// <summary><c>GUILayout.Width(width), GUILayout.Height(height)</c>.</summary>
        internal static GUILayoutOption[] Size(float width, float height)
            => sizes.TryGetValue((width, height), out GUILayoutOption[] kept) ? kept
                : Keep(sizes, (width, height), new[] { GUILayout.Width(width), GUILayout.Height(height) });

        /// <summary><c>GUILayout.MinHeight(height)</c>.</summary>
        internal static GUILayoutOption[] MinHeight(float height)
            => minHeights.TryGetValue((height, 0f), out GUILayoutOption[] kept) ? kept
                : Keep(minHeights, (height, 0f), new[] { GUILayout.MinHeight(height) });

        /// <summary><c>GUILayout.ExpandWidth(true), GUILayout.Height(height)</c>.</summary>
        internal static GUILayoutOption[] ExpandWidth(float height)
            => heights.TryGetValue((height, 0f), out GUILayoutOption[] kept) ? kept
                : Keep(heights, (height, 0f), new[] { GUILayout.ExpandWidth(true), GUILayout.Height(height) });

        /// <summary><c>GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true)</c>: a cell that takes
        /// the room left over and never asks for its text's width.</summary>
        internal static readonly GUILayoutOption[] Fill = { GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true) };

        private static GUILayoutOption[] Keep(Dictionary<(float, float), GUILayoutOption[]> kept,
            (float, float) key, GUILayoutOption[] options)
        {
            if (kept.Count >= Cap) kept.Clear();
            kept[key] = options;
            return options;
        }
    }
}
