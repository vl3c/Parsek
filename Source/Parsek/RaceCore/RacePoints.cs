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

        /// <summary>
        /// 100, 75, 50 and 25 percent of a milestone's points for the 1st to the 4th place (owner, 2026-12-26), in
        /// whole points, a half up, so that what the window shows adds up.
        /// </summary>
        internal static RacePoints OfPlace(int points, int place)
        {
            if (place < 1)
                throw new ArgumentOutOfRangeException(nameof(place), "places begin at 1");
            // Behind an open first four players take the places 2 to 5.
            int quarters = points * Math.Max(1, RaceSlots.SeatCount + 1 - place);
            return FromWhole((quarters + RaceSlots.SeatCount / 2) / RaceSlots.SeatCount);
        }

        /// <summary>What each of <paramref name="holders"/> players gets of places worth this much together.</summary>
        internal RacePoints Share(int holders)
        {
            if (holders < 1 || holders > RaceSlots.SeatCount)
                throw new ArgumentOutOfRangeException(nameof(holders), "a place is shared by 1 to 4 players");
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
