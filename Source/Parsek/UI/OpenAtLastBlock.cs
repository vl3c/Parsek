using System;

namespace Parsek
{
    /// <summary>
    /// The first draw of a scrolling list that opens at its end: with its last block (the newest
    /// mission) in view, and with that block's top at the top of the view when it is taller than
    /// the view. Once only; from then on the scroll is the player's. Pure: no Unity call.
    ///
    /// <para>Use: <see cref="ScrollY"/> before the scroll view opens on every event, and
    /// <see cref="Measured"/> on Repaint with the block's place. The scroll view limits the offset
    /// to its own content. While <see cref="Pending"/> the list draws every row, because the place
    /// is measured; it is over when two passes agree, since a wrapped row needs one drawn frame to
    /// learn its height.</para>
    /// </summary>
    internal sealed class OpenAtLastBlock
    {
        /// <summary>Past the end of any list.</summary>
        internal const float PastTheEnd = 1000000f;
        private const float SamePlace = 0.5f;

        private float blockTop = float.NaN;

        internal bool Pending { get; private set; } = true;

        /// <summary>Something else has placed the list: a jump to a row, or the player.</summary>
        internal void Cancel() => Pending = false;

        internal float ScrollY(float current)
            => !Pending ? current : float.IsNaN(blockTop) ? PastTheEnd : blockTop;

        /// <summary>The last block's top, from the top of the first one. True: the list is placed.</summary>
        internal bool Measured(float top)
        {
            if (!Pending)
                return false;
            bool settled = Math.Abs(top - blockTop) <= SamePlace;
            blockTop = top;
            Pending = !settled;
            return settled;
        }
    }
}
