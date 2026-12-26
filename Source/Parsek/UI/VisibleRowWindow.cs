using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What a row of a scrolling list is, for <see cref="VisibleRowWindow"/>: the
    /// block it belongs to, its own id in that block, and its kind. Rows that share all three
    /// are told apart by <see cref="Ordinal"/>, in draw order.</summary>
    internal readonly struct VisibleRowKey : IEquatable<VisibleRowKey>
    {
        internal readonly string Owner;
        internal readonly string Id;
        internal readonly int Kind;
        internal readonly int Ordinal;

        internal VisibleRowKey(string owner, string id, int kind, int ordinal = 0)
        {
            Owner = owner;
            Id = id;
            Kind = kind;
            Ordinal = ordinal;
        }

        internal VisibleRowKey WithOrdinal(int ordinal) => new VisibleRowKey(Owner, Id, Kind, ordinal);

        internal bool SameRow(VisibleRowKey other)
            => Kind == other.Kind
               && string.Equals(Id, other.Id, StringComparison.Ordinal)
               && string.Equals(Owner, other.Owner, StringComparison.Ordinal);

        public bool Equals(VisibleRowKey other) => Ordinal == other.Ordinal && SameRow(other);

        public override bool Equals(object obj) => obj is VisibleRowKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Kind * 31 + Ordinal;
                h = h * 397 + (Id != null ? StringComparer.Ordinal.GetHashCode(Id) : 0);
                return h * 397 + (Owner != null ? StringComparer.Ordinal.GetHashCode(Owner) : 0);
            }
        }
    }

    /// <summary>What a Layout pass knows about the list before its first row.</summary>
    internal struct VisibleRowPass
    {
        internal float ScrollY;
        /// <summary>The list area's height; not above 0 while it was never measured.</summary>
        internal float ViewportHeight;
        /// <summary>The list area's width: rows wrap by it, so another width makes every
        /// remembered height doubtful.</summary>
        internal float ViewportWidth;
        /// <summary>Anything else row heights depend on (the UI mode).</summary>
        internal int HeightSignature;
        /// <summary>Real time in seconds.</summary>
        internal float Now;
        /// <summary>Draw every row this pass.</summary>
        internal bool DrawAll;
        /// <summary>Draw exactly the rows the last Layout drew (a mouse button is held on one
        /// of them): IMGUI numbers the controls in draw order, so another set would give the
        /// held control's number to another button.</summary>
        internal bool Hold;
        /// <summary>Drop no row the last Layout drew (a text field is open in one of them).</summary>
        internal bool KeepDrawn;
    }

    /// <summary>
    /// Decides which rows of a long scrolling IMGUI list are drawn. IMGUI draws every row of a
    /// list on every event, in view or not, so a list costs its whole length for each notch of
    /// the wheel; with this only the rows in view are drawn and each run of others is one empty
    /// space of the same height, so the scroll bar and every drawn row stay where they were.
    ///
    /// <para>Use, on every event: <see cref="BeginPass"/>, then for each row in order
    /// <see cref="Row"/> and, when it was drawn, <see cref="Measured"/> on Repaint, then
    /// <see cref="EndPass"/>. A Layout decides; every other pass repeats what the last Layout
    /// decided, because IMGUI needs the same controls in both.</para>
    ///
    /// <para>A row is left out only when its height is known: measured twice in a row with the
    /// same result, since a wrapped cell needs one drawn frame to learn its width. Pure: no
    /// Unity call.</para>
    /// </summary>
    internal sealed class VisibleRowWindow
    {
        /// <summary>Rows this far outside the list area are drawn too.</summary>
        internal const float Overscan = 60f;
        /// <summary>How long the width must stand still before the heights are read again.</summary>
        internal const float WidthSettleSeconds = 0.25f;
        /// <summary>The place an unmeasured row takes in the sum; it is drawn in any case.</summary>
        internal const float UnmeasuredHeight = 22f;
        private const float SameSize = 0.5f;
        private const int PruneSlack = 64;

        private sealed class Item
        {
            internal VisibleRowKey Key;
            internal float Height = -1f;
            internal int MeasuredGeneration = -1;
            internal bool Steady;
            internal bool Drawn;
            internal int SeenPass = -1;
        }

        private struct Decision
        {
            internal Item Item;
            internal bool Drawn;
            internal bool HasSpace;
            internal float Space;
        }

        private readonly Dictionary<VisibleRowKey, Item> items = new Dictionary<VisibleRowKey, Item>();
        private readonly List<Decision> decisions = new List<Decision>();
        // The margin IMGUI puts between two rows standing next to each other, by their kinds.
        private readonly Dictionary<long, float> gaps = new Dictionary<long, float>();

        private VisibleRowPass pass;
        private bool layout;
        private int passId;
        private int generation;
        private int heightSignature;
        private float measuredWidth = -1f;
        private float seenWidth = -1f;
        private float widthChangedAt;

        // The walk of the current pass.
        private int cursor;
        private float viewTop;
        private float viewBottom;
        private float y;
        private Item previous;
        private Item lastDrawn;
        private float skipped;
        private bool anySkipped;
        private Decision trailing;
        // Repaint: the last row measured, while nothing was left out after it.
        private Item measuredAbove;
        private float measuredAboveEnd;
        private Item current;

        /// <summary>Rows of the last Layout, drawn or not.</summary>
        internal int TotalRows => decisions.Count;

        /// <summary>Rows the last Layout drew.</summary>
        internal int DrawnRows { get; private set; }

        /// <summary>True when the last Layout left no row out.</summary>
        internal bool DrewEveryRow => DrawnRows == decisions.Count;

        /// <summary>The list's height as the last Layout summed it.</summary>
        internal float TotalHeight { get; private set; }

        /// <summary>This Layout has drawn a row, so far in its walk, that the one before did
        /// not: IMGUI's numbers of the controls below it have moved.</summary>
        internal bool GrewThisPass { get; private set; }

        internal void BeginPass(bool isLayout, VisibleRowPass input)
        {
            layout = isLayout;
            cursor = 0;
            measuredAbove = null;
            current = null;
            if (!isLayout)
                return;

            pass = input;
            passId++;
            decisions.Clear();
            DrawnRows = 0;
            GrewThisPass = false;
            y = 0f;
            previous = null;
            lastDrawn = null;
            skipped = 0f;
            anySkipped = false;
            trailing = default;
            RefreshGeneration(input);

            // A list that got shorter leaves the scroll position past its end until IMGUI
            // clamps it later in the frame.
            float scroll = Math.Max(0f, Math.Min(input.ScrollY, TotalHeight - input.ViewportHeight));
            viewTop = scroll - Overscan;
            viewBottom = scroll + input.ViewportHeight + Overscan;
        }

        private void RefreshGeneration(VisibleRowPass input)
        {
            if (input.HeightSignature != heightSignature)
            {
                heightSignature = input.HeightSignature;
                generation++;
            }
            if (!(input.ViewportWidth > 0f))
                return;
            if (Math.Abs(input.ViewportWidth - seenWidth) > SameSize)
            {
                seenWidth = input.ViewportWidth;
                widthChangedAt = input.Now;
            }
            if (measuredWidth < 0f)
            {
                measuredWidth = input.ViewportWidth;
            }
            else if (Math.Abs(seenWidth - measuredWidth) > SameSize && !input.Hold
                     && input.Now - widthChangedAt >= WidthSettleSeconds)
            {
                measuredWidth = seenWidth;
                generation++;
            }
        }

        /// <summary>
        /// The next row in order. True: draw it. When <paramref name="hasSpace"/> is set, first
        /// draw an empty space of <paramref name="space"/> for the rows left out above it.
        /// <paramref name="mustDraw"/> draws the row wherever it is (it holds an open text
        /// field).
        /// </summary>
        internal bool Row(VisibleRowKey key, bool mustDraw, out bool hasSpace, out float space)
        {
            hasSpace = false;
            space = 0f;
            current = null;
            if (!layout)
                return RepeatRow(key, out hasSpace, out space);

            Item item = Find(key);
            item.SeenPass = passId;
            float gap = previous != null ? GapBetween(previous, item) : 0f;
            float height = item.Height > 0f ? item.Height : UnmeasuredHeight;
            float top = y + gap;
            y = top + height;

            bool draw = Decide(item, mustDraw, top, y);
            if (draw)
            {
                if (anySkipped)
                {
                    // IMGUI puts its own margin between the two rows the space stands between.
                    hasSpace = true;
                    space = Math.Max(0f, skipped + gap - GapBetween(lastDrawn, item));
                }
                if (!item.Drawn)
                    GrewThisPass = true;
                anySkipped = false;
                skipped = 0f;
                lastDrawn = item;
                DrawnRows++;
            }
            else
            {
                anySkipped = true;
                skipped += gap + height;
            }
            item.Drawn = draw;
            previous = item;
            decisions.Add(new Decision { Item = item, Drawn = draw, HasSpace = hasSpace, Space = space });
            return draw;
        }

        private bool Decide(Item item, bool mustDraw, float top, float bottom)
        {
            // The first row stands on the list's own padding, which a space would not take over.
            if (pass.DrawAll || mustDraw || previous == null || !(pass.ViewportHeight > 0f)
                || item.Height <= 0f)
                return true;
            if (pass.Hold)
                return item.Drawn;
            if (!item.Steady || item.MeasuredGeneration != generation)
                return true;
            if (pass.KeepDrawn && item.Drawn)
                return true;
            return bottom >= viewTop && top <= viewBottom;
        }

        private bool RepeatRow(VisibleRowKey key, out bool hasSpace, out float space)
        {
            hasSpace = false;
            space = 0f;
            // A row the Layout did not have: a click earlier in this very pass opened it. The
            // event is used up by then and IMGUI lays nothing out, so it may draw.
            if (cursor >= decisions.Count || !decisions[cursor].Item.Key.SameRow(key))
            {
                measuredAbove = null;
                return true;
            }
            Decision d = decisions[cursor++];
            hasSpace = d.HasSpace;
            space = d.Space;
            if (!d.Drawn || d.HasSpace)
                measuredAbove = null;
            if (d.Drawn)
                current = d.Item;
            return d.Drawn;
        }

        /// <summary>On Repaint, right after a drawn row: the rect it got.</summary>
        internal void Measured(float top, float height)
        {
            Item item = current;
            current = null;
            // A window drawn before its first Layout answers with empty rects.
            if (layout || item == null || !(height > 0f))
            {
                measuredAbove = null;
                return;
            }
            item.Steady = item.MeasuredGeneration == generation
                && Math.Abs(item.Height - height) <= SameSize;
            item.Height = height;
            item.MeasuredGeneration = generation;
            if (measuredAbove != null)
                gaps[GapKey(measuredAbove, item)] = Math.Max(0f, top - measuredAboveEnd);
            measuredAbove = item;
            measuredAboveEnd = top + height;
        }

        /// <summary>After the last row. True: draw an empty space of <paramref name="space"/>
        /// for the rows left out at the end.</summary>
        internal bool EndPass(out float space)
        {
            if (layout)
            {
                trailing.HasSpace = anySkipped;
                trailing.Space = skipped;
                TotalHeight = y;
                Prune();
            }
            space = trailing.Space;
            return trailing.HasSpace;
        }

        private Item Find(VisibleRowKey key)
        {
            int ordinal = 0;
            while (true)
            {
                VisibleRowKey full = ordinal == 0 ? key : key.WithOrdinal(ordinal);
                if (!items.TryGetValue(full, out Item item))
                {
                    item = new Item { Key = full };
                    items[full] = item;
                    return item;
                }
                if (item.SeenPass != passId)
                    return item;
                ordinal++;
            }
        }

        // Rows that are gone (a folded mission, a removed one) are forgotten once they
        // outnumber the list, so a long session does not keep every row it ever drew.
        private void Prune()
        {
            if (items.Count <= decisions.Count * 2 + PruneSlack)
                return;
            items.Clear();
            for (int i = 0; i < decisions.Count; i++)
                items[decisions[i].Item.Key] = decisions[i].Item;
        }

        private float GapBetween(Item above, Item below)
            => gaps.TryGetValue(GapKey(above, below), out float gap) ? gap : 0f;

        private static long GapKey(Item above, Item below)
            => ((long)above.Key.Kind << 32) | (uint)below.Key.Kind;
    }
}
