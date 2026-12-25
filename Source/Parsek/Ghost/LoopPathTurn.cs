using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// How a loop is drawn whose every launch flies the whole recorded path turned about the
    /// planet's axis (owner ruling 2026-12-23): a flight to a station that passes overhead or to a
    /// moon. The path turns by one angle everywhere, except on a flight whose planet's end stands on
    /// something else than its moon's (<see cref="Between"/>). At a body the flight touches, that is the angle its ground has turned by since,
    /// so the body-fixed samples keep their places and its orbits turn with the ground. At a body it only passes in space the ground turns at another rate, which the
    /// share says: the path's rate over the body's own. Immutable.
    /// </summary>
    internal sealed class LoopPathTurn
    {
        /// <summary>A path that turns with the ground of every body it is at.</summary>
        internal static readonly LoopPathTurn WithGround = new LoopPathTurn(null);

        private readonly Dictionary<string, double> shares;
        // The path's real turn after an offset over what its mean rate gives; null: they are the same.
        private readonly Func<double, double> overMean;
        // The same share after an offset, for a body whose part of the path turns by itself; null for none.
        private readonly Dictionary<string, Func<double, double>> ownShares;
        // Up to and from these recorded instants the path turns otherwise.
        private readonly double fromUT = double.NegativeInfinity;
        private readonly double untilUT = double.PositiveInfinity;
        private readonly LoopPathTurn before;
        private readonly LoopPathTurn after;

        /// <summary>The turn whose rate at a body is <paramref name="shares"/> of the body's own; 1 at a
        /// body it does not name. <paramref name="ownShares"/>: the bodies whose part of the path is turned by
        /// itself, to a station there, and the share after an offset.</summary>
        internal LoopPathTurn(
            Dictionary<string, double> shares, Func<double, double> overMean = null,
            Dictionary<string, Func<double, double>> ownShares = null)
        {
            this.ownShares = ownShares != null && ownShares.Count > 0 ? ownShares : null;
            this.shares = shares;
            this.overMean = overMean;
            WithoutAfter = this;
        }

        private LoopPathTurn(LoopPathTurn at, double fromUT, LoopPathTurn before, double untilUT, LoopPathTurn after)
            : this(at.shares, at.overMean, at.ownShares)
        {
            this.fromUT = fromUT;
            this.before = before;
            this.untilUT = untilUT;
            this.after = after;
            WithoutAfter = after == null ? this : new LoopPathTurn(at, fromUT, before, double.PositiveInfinity, null);
        }

        /// <summary>This turn between two recorded instants, <paramref name="before"/> up to the first and
        /// <paramref name="after"/> from the second on. An end the flight has not is not a number. What a launch does to bring
        /// the turns together is in its <see cref="LoopPathLaunch"/>.</summary>
        internal LoopPathTurn Between(double fromUT, LoopPathTurn before, double untilUT, LoopPathTurn after)
            => new LoopPathTurn(this, double.IsNaN(fromUT) ? double.NegativeInfinity : fromUT, before,
                double.IsNaN(untilUT) ? double.PositiveInfinity : untilUT, after);

        // The clock stands at the instant while a ship waits, and it is there with the turn of before still.
        private const double SameInstantSeconds = 1e-6;

        /// <summary>A turn that changes this much before a recorded instant has changed at it.</summary>
        internal const double JustBeforeSeconds = 2.0 * SameInstantSeconds;

        /// <summary>The turn of a sample recorded at <paramref name="ut"/>, or of an orbit flown from then on (the
        /// one the ship waits on begins at the instant itself). Pure.</summary>
        internal LoopPathTurn At(double ut)
        {
            int part = PartAt(ut);
            return part < 0 ? before.At(ut) : part > 0 ? after.At(ut) : this;
        }

        /// <summary>Which part of the path, counted from its first, a sample recorded at <paramref name="ut"/> is on: each
        /// end of a turn may change again (a flight that comes back to its moon). Pure.</summary>
        internal int IndexAt(double ut)
        {
            int part = PartAt(ut), first = before?.PartCount ?? 0;
            return part < 0 ? before.IndexAt(ut) : part == 0 ? first : first + 1 + after.IndexAt(ut);
        }

        private int PartCount => 1 + (before?.PartCount ?? 0) + (after?.PartCount ?? 0);

        /// <summary>This turn for what never flies past the part it is on at <paramref name="ut"/>. Pure.</summary>
        internal LoopPathTurn Until(double ut)
        {
            int part = PartAt(ut);
            if (part <= 0)
                return part < 0 ? before.Until(ut) : WithoutAfter;
            LoopPathTurn last = after.Until(ut);
            return ReferenceEquals(last, after) ? this : new LoopPathTurn(this, fromUT, before, untilUT, last);
        }

        /// <summary>-1 before the first instant the turn changes at, 1 after the second, 0 between. Pure.</summary>
        internal int PartAt(double ut) => IsPast(ut, untilUT) ? 1 : IsPast(ut, fromUT) || double.IsNaN(ut) ? 0 : -1;

        /// <summary>True when what was recorded at <paramref name="ut"/> lies after the instant
        /// <paramref name="atUT"/>, and not on it. Pure.</summary>
        internal static bool IsPast(double ut, double atUT) => ut > atUT + SameInstantSeconds;

        /// <summary>True when the two recorded instants are the same one. Pure.</summary>
        internal static bool IsAt(double ut, double atUT) => Math.Abs(ut - atUT) <= SameInstantSeconds;

        /// <summary>True for a turn that is another one before the flight's first way or after its last.</summary>
        internal bool Changes => before != null || after != null;

        /// <summary>This turn for what never flies the last part.</summary>
        internal LoopPathTurn WithoutAfter { get; }

        /// <summary>A launch of such a path, and how much of its waits it has flown: the default for one that
        /// is flown as recorded and turned once.</summary>
        internal struct Wait
        {
            internal LoopPathLaunch Launch;
            /// <summary>How much longer than recorded it has taken to where the head of the replay stands.</summary>
            internal double FlownSeconds;
        }

        /// <summary>How much of the body's own turning the path takes there, on a replay
        /// <paramref name="offsetSeconds"/> behind the live clock. Pure.</summary>
        internal double ShareAt(string bodyName, double offsetSeconds)
            => ownShares != null && bodyName != null && ownShares.TryGetValue(bodyName, out Func<double, double> own) ? own(offsetSeconds)
                : shares == null || bodyName == null || !shares.TryGetValue(bodyName, out double share) ? 1.0
                : overMean == null ? share : share * overMean(offsetSeconds);

        /// <summary>The seconds of the body's turning a body-fixed sample is drawn back by, for a
        /// replay <paramref name="offsetSeconds"/> behind the live clock: the part of the ground's own
        /// turning the path does not take. Pure.</summary>
        internal double SampleShiftSeconds(string bodyName, double offsetSeconds)
            => offsetSeconds * (1.0 - ShareAt(bodyName, offsetSeconds));

        /// <summary>The seconds of the body's own turning the path takes there. Pure.</summary>
        internal double SecondsAt(string bodyName, double offsetSeconds) => offsetSeconds * ShareAt(bodyName, offsetSeconds);

        public override string ToString()
        {
            if (Changes)
                return Own() + (before == null ? "" : " from " + Text(fromUT) + " after [" + before + "]")
                    + (after == null ? "" : " until " + Text(untilUT) + " then [" + after + "]");
            return Own();
        }

        private static string Text(double v) => v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

        private string Own()
        {
            if ((shares == null || shares.Count == 0) && ownShares == null)
                return "with the ground";
            var parts = new List<string>();
            foreach (KeyValuePair<string, double> s in shares ?? new Dictionary<string, double>())
                parts.Add(s.Key + "=" + s.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            if (ownShares != null)
                foreach (string body in ownShares.Keys)
                    parts.Add(body + "=station");
            parts.Sort(StringComparer.Ordinal);
            return string.Join(",", parts.ToArray());
        }
    }
}
