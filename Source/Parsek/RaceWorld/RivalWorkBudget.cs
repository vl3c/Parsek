using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// How much one rival's files may cost to load. A step that takes more than one pass over the files
    /// charges for what it is about to do, so a file built to be slow is refused before the time is
    /// spent on it. A unit is one visit of a section, a segment, a sample or a time span, up to
    /// about a hundred nanoseconds.
    /// </summary>
    internal sealed class RivalWorkBudget
    {
        /// <summary>About a third of a second at the worst. The most a recording of the committed
        /// fixture saves takes is about a twentieth of it.</summary>
        internal const long UnitsPerLoad = 3L * 1000 * 1000;

        internal long Spent { get; private set; }

        internal void Charge(long units)
        {
            Spent += units;
            if (Spent > UnitsPerLoad)
                throw new ExceededException(Spent);
        }

        internal sealed class ExceededException : Exception
        {
            internal ExceededException(long spent)
                : base("work=" + spent.ToString(CultureInfo.InvariantCulture))
            {
            }
        }
    }
}
