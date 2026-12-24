using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// How a loop is drawn whose every launch flies the whole recorded path turned about the
    /// planet's axis (owner ruling 2026-12-23): a flight to a station that passes overhead or to a
    /// moon. The path turns by one angle everywhere, except on a flight that waits in a low orbit
    /// (<see cref="From"/>). At a body the flight touches, that is the angle its ground has turned by since,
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
        // Up to this recorded instant the path turns with the ground, whatever it does afterwards.
        private readonly double fromUT = double.NegativeInfinity;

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
        }

        private LoopPathTurn(LoopPathTurn later, double fromUT) : this(later.shares, later.overMean, later.ownShares)
        {
            this.fromUT = fromUT;
        }

        /// <summary>This turn from the recorded instant <paramref name="ut"/> on, with the ground up to it: a
        /// ship waits there in the orbit it flies, for a part of a lap that takes it from the one to the other
        /// (<see cref="LowOrbitWait"/>).</summary>
        internal LoopPathTurn From(double ut) => new LoopPathTurn(this, ut);

        /// <summary>How much of its wait a launch has flown when the head of the replay stands at a recorded
        /// time (<see cref="From"/>). The default: a launch that does not wait.</summary>
        internal struct Wait
        {
            /// <summary>The whole wait of the launch.</summary>
            internal double Seconds;
            /// <summary>What it has flown of it: nothing before the wait begins, all of it once it is over.</summary>
            internal double FlownSeconds;
            /// <summary>The head stands after the wait.</summary>
            internal bool IsOver;
        }

        // The clock stands at the instant while the ship waits, and it is there with the ground still.
        private const double SameInstantSeconds = 1e-6;

        /// <summary>The turn of a sample recorded at <paramref name="ut"/>, or of an orbit flown from then on (the
        /// one the ship waits on begins at the instant itself). Pure.</summary>
        internal LoopPathTurn At(double ut) => ut <= fromUT + SameInstantSeconds ? WithGround : this;

        /// <summary>True for a turn that is another one after the wait (<see cref="From"/>).</summary>
        internal bool ChangesAtAWait => !double.IsNegativeInfinity(fromUT);

        /// <summary>True when what was recorded at <paramref name="ut"/> lies after that wait: it has turned the
        /// path, so it is no delay of what is fixed to the ground. Pure.</summary>
        internal bool IsPastWait(double ut) => ChangesAtAWait && ut > fromUT + SameInstantSeconds;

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

        public override string ToString()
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
            return string.Join(",", parts.ToArray())
                + (!ChangesAtAWait ? "" : " from " + fromUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
