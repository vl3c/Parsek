using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A number of points, held as whole twelfths (design 7.8). At most four players share a first and 12
    /// divides by 1, 2, 3 and 4, so a share is exact and "level on points" needs no tolerance.
    /// </summary>
    internal struct RacePoints : IComparable<RacePoints>
    {
        private const int PerPoint = 12;

        private readonly long twelfths;

        private RacePoints(long twelfths)
        {
            this.twelfths = twelfths;
        }

        internal static RacePoints FromWhole(int points)
        {
            return new RacePoints((long)points * PerPoint);
        }

        /// <summary>What each of <paramref name="holders"/> players gets of a first worth this much.</summary>
        internal RacePoints Share(int holders)
        {
            if (holders < 1 || holders > RaceSlots.SeatCount)
                throw new ArgumentOutOfRangeException(nameof(holders), "a first is shared by 1 to 4 players");
            return new RacePoints(twelfths / holders);
        }

        public static RacePoints operator +(RacePoints a, RacePoints b)
        {
            return new RacePoints(a.twelfths + b.twelfths);
        }

        public int CompareTo(RacePoints other)
        {
            return twelfths.CompareTo(other.twelfths);
        }

        /// <summary>With two decimals: <c>0.33</c>, <c>12.00</c>.</summary>
        internal string ToDisplay()
        {
            return ((decimal)twelfths / PerPoint).ToString("0.00", CultureInfo.InvariantCulture);
        }
    }
}
