using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A set of closed time spans, sorted and merged once, that answers what it covers with a binary
    /// search. A span that ends before it starts covers nothing; one of no length parts a window at
    /// its time. Pure.
    /// </summary>
    internal sealed class RivalSpanCover
    {
        private readonly List<RivalUtWindow> merged;

        /// <param name="spans">Taken over and sorted.</param>
        internal RivalSpanCover(List<RivalUtWindow> spans)
        {
            merged = SortAndMerge(spans, joinTouching: true);
        }

        /// <summary>The spans in order of time, those that share a time joined. Two that only touch
        /// are joined on request.</summary>
        internal static List<RivalUtWindow> SortAndMerge(List<RivalUtWindow> spans, bool joinTouching)
        {
            spans.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            var merged = new List<RivalUtWindow>();
            for (int i = 0; i < spans.Count; i++)
            {
                RivalUtWindow span = spans[i];
                if (!(span.EndUT >= span.StartUT))
                    continue;
                int last = merged.Count - 1;
                if (last >= 0 && (span.StartUT < merged[last].EndUT
                    || joinTouching && span.StartUT == merged[last].EndUT))
                {
                    if (span.EndUT > merged[last].EndUT)
                        merged[last] = new RivalUtWindow { StartUT = merged[last].StartUT, EndUT = span.EndUT };
                    continue;
                }
                merged.Add(span);
            }
            return merged;
        }

        /// <summary>Whether a span lies in, or reaches into, the open interval.</summary>
        internal bool Overlaps(double startUT, double endUT)
        {
            int i = FirstEndingAfter(startUT);
            return i < merged.Count && merged[i].StartUT < endUT;
        }

        /// <summary>Adds the parts of <paramref name="window"/> that no span covers.</summary>
        internal void AddOpenParts(RivalUtWindow window, List<RivalUtWindow> open, RivalWorkBudget budget)
        {
            double from = window.StartUT;
            for (int i = FirstEndingAfter(from); i < merged.Count && merged[i].StartUT < window.EndUT; i++)
            {
                budget?.Charge(1);
                RivalRelativeSections.AddWindow(open, from, merged[i].StartUT);
                from = merged[i].EndUT;
            }
            RivalRelativeSections.AddWindow(open, from, window.EndUT);
        }

        private int FirstEndingAfter(double ut)
        {
            int low = 0;
            int high = merged.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (merged[middle].EndUT > ut)
                    high = middle;
                else
                    low = middle + 1;
            }
            return low;
        }
    }
}
