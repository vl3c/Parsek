using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// How a loop is drawn whose every launch flies the whole recorded path turned about the
    /// planet's axis (owner ruling 2026-12-23): a flight to a station that passes overhead or to a
    /// moon. The path turns by one angle everywhere. At a body the flight touches, that is the angle
    /// its ground has turned by since, so the body-fixed samples keep their places and its orbits turn
    /// with the ground. At a body it only passes in space the ground turns at another rate, which the
    /// share says: the path's rate over the body's own. Immutable.
    /// </summary>
    internal sealed class LoopPathTurn
    {
        /// <summary>A path that turns with the ground of every body it is at.</summary>
        internal static readonly LoopPathTurn WithGround = new LoopPathTurn(null);

        private readonly Dictionary<string, double> shares;
        private LoopTurnBackBodies stateless;

        /// <summary>The turn whose rate at a body is <paramref name="shares"/> of the body's own; 1 at a
        /// body it does not name.</summary>
        internal LoopPathTurn(Dictionary<string, double> shares) { this.shares = shares; }

        /// <summary>How much of the body's own turning the path takes there. Pure.</summary>
        internal double ShareAt(string bodyName)
            => shares != null && bodyName != null && shares.TryGetValue(bodyName, out double share) ? share : 1.0;

        /// <summary>The seconds of the body's turning a body-fixed sample is drawn back by, for a
        /// replay <paramref name="offsetSeconds"/> behind the live clock: the part of the ground's own
        /// turning the path does not take. Pure.</summary>
        internal double SampleShiftSeconds(string bodyName, double offsetSeconds)
            => offsetSeconds * (1.0 - ShareAt(bodyName));

        /// <summary>The replay set of a position read that has no ghost state: it knows no members,
        /// only how the path turns.</summary>
        internal LoopTurnBackBodies StatelessBodies
            => stateless ?? (stateless = new LoopTurnBackBodies(null, null, null) { PathTurn = this });

        public override string ToString()
        {
            if (shares == null || shares.Count == 0)
                return "with the ground";
            var parts = new List<string>();
            foreach (KeyValuePair<string, double> s in shares)
                parts.Add(s.Key + "=" + s.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            parts.Sort(StringComparer.Ordinal);
            return string.Join(",", parts.ToArray());
        }
    }
}
