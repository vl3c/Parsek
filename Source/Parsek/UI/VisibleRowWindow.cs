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
        /// <summary>How much of a row's top may be out of view while its first line of text can
        /// still be read: the label's own padding and the empty top of a line of text.</summary>
        internal const float ReadableCut = 4f;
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
            // The margin IMGUI put above and below this row the last time it stood right next
            // to another one; below 0 while never seen. A row's margin follows what it holds (a
            // button has one, a row without any has none), so it is the row's own, not its kind's.
            internal float GapAbove = -1f;
            internal float GapBelow = -1f;
            internal Item Above;
            // The same with an empty space between this row and the drawn one above it.
            internal Item AcrossFrom;
            internal float AcrossGap;
        }

        private struct Decision
        {
            internal Item Item;
            internal bool Drawn;
            internal bool HasSpace;
            internal float Space;
            internal bool FirstInView;
        }

        private readonly Dictionary<VisibleRowKey, Item> items = new Dictionary<VisibleRowKey, Item>();
        private readonly List<Decision> decisions = new List<Decision>();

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
        private bool mustDrawPassed;
        private bool firstInViewPassed;
        // The top edge of the view, from the first row.
        private float firstInViewTop;
        // Where the first row stands in the list: below the list's own padding or header.
        private float listTop;
        // Repaint: the last row measured, and the space drawn since (below 0: none).
        private Item measuredAbove;
        private float measuredAboveEnd;
        private float measuredSpace;
        private Item current;

        /// <summary>Rows of the last Layout, drawn or not.</summary>
        internal int TotalRows => decisions.Count;

        /// <summary>Rows the last Layout drew.</summary>
        internal int DrawnRows { get; private set; }

        /// <summary>True when the last Layout left no row out.</summary>
        internal bool DrewEveryRow => DrawnRows == decisions.Count;

        /// <summary>The list's height as the last Layout summed it.</summary>
        internal float TotalHeight { get; private set; }

        /// <summary>From the first row this Layout draws that the one before did not, up to the
        /// row that must be drawn (it holds an open text field): IMGUI's numbers of that row's
        /// controls have moved. Rows below it move nothing of it.</summary>
        internal bool MustDrawRowMoves { get; private set; }

        /// <summary>The row the last <see cref="Row"/> call asked about is the topmost one
        /// whose first line can be read. A row of which only the lower part shows is not: the
        /// next one is. No row is while one tall row fills the whole view.</summary>
        internal bool AtFirstRowInView { get; private set; }

        internal void BeginPass(bool isLayout, VisibleRowPass input)
        {
            layout = isLayout;
            cursor = 0;
            measuredAbove = null;
            measuredSpace = -1f;
            current = null;
            MustDrawRowMoves = false;
            AtFirstRowInView = false;
            if (!isLayout)
                return;

            pass = input;
            passId++;
            decisions.Clear();
            DrawnRows = 0;
            mustDrawPassed = false;
            firstInViewPassed = false;
            y = 0f;
            previous = null;
            lastDrawn = null;
            skipped = 0f;
            anySkipped = false;
            trailing = default;
            RefreshGeneration(input);

            // A list that got shorter leaves the scroll position past its end until IMGUI
            // clamps it later in the frame.
            float scrollTop = Math.Max(0f, Math.Min(input.ScrollY, listTop + TotalHeight - input.ViewportHeight)) - listTop;
            viewTop = scrollTop - Overscan;
            viewBottom = scrollTop + input.ViewportHeight + Overscan;
            // Not the clamped one: the summed heights leave out the padding below the last row,
            // so at the very end it lies that much too high. The overscan covers that, this not.
            firstInViewTop = input.ScrollY - listTop;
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
            float gap = previous != null ? GapBetween(previous, item, false) : 0f;
            float height = item.Height > 0f ? item.Height : UnmeasuredHeight;
            float top = y + gap;
            y = top + height;
            AtFirstRowInView = !firstInViewPassed && top >= firstInViewTop - ReadableCut;
            firstInViewPassed |= AtFirstRowInView;

            bool draw = Decide(item, mustDraw, top, y);
            if (draw)
            {
                if (anySkipped)
                {
                    // IMGUI puts its own margin between the two rows the space stands between.
                    hasSpace = true;
                    space = Math.Max(0f, skipped + gap - GapBetween(lastDrawn, item, true));
                }
                if (mustDraw)
                {
                    mustDrawPassed = true;
                    MustDrawRowMoves = false;
                }
                else if (!item.Drawn && !mustDrawPassed)
                {
                    MustDrawRowMoves = true;
                }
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
            decisions.Add(new Decision
            {
                Item = item, Drawn = draw, HasSpace = hasSpace, Space = space, FirstInView = AtFirstRowInView,
            });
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
            AtFirstRowInView = false;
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
            AtFirstRowInView = d.FirstInView;
            if (d.HasSpace)
                measuredSpace = d.Space;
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
            if (ReferenceEquals(item, decisions[0].Item))
                listTop = top;
            if (measuredAbove != null)
                LearnGap(measuredAbove, item, top - measuredAboveEnd);
            measuredAbove = item;
            measuredAboveEnd = top + height;
            measuredSpace = -1f;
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

        private void LearnGap(Item above, Item below, float distance)
        {
            if (measuredSpace >= 0f)
            {
                below.AcrossFrom = above;
                below.AcrossGap = Math.Max(0f, distance - measuredSpace);
                return;
            }
            float gap = Math.Max(0f, distance);
            below.Above = above;
            below.GapAbove = gap;
            above.GapBelow = gap;
        }

        private static float GapBetween(Item above, Item below, bool acrossSpace)
        {
            if (acrossSpace && ReferenceEquals(below.AcrossFrom, above))
                return below.AcrossGap;
            if (!acrossSpace && ReferenceEquals(below.Above, above))
                return below.GapAbove;
            return Math.Max(OwnMargin(above), OwnMargin(below));
        }

        // The larger margin of the two rows wins a gap, so a row's own is at most its smaller one.
        private static float OwnMargin(Item item)
        {
            if (item.GapAbove < 0f) return Math.Max(0f, item.GapBelow);
            return item.GapBelow < 0f ? item.GapAbove : Math.Min(item.GapAbove, item.GapBelow);
        }
    }
}
