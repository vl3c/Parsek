using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Finds the fastest way round a world in the places a ship came by: from any of them past the opposite side and back to near it. A
    /// place is asked only where the longest step between two of them lets the ship be there at all, so a way of thousands of places that
    /// never closes costs no more than one that does.
    /// </summary>
    internal sealed class WayAround
    {
        /// <summary>Between two places of a way. Nearer ones say nothing more.</summary>
        internal const double StepDegrees = 0.25;
        private const double OppositeDegrees = 170;
        /// <summary>A start of the way round is tried at each so many-th place: one a degree.</summary>
        private const int StartEvery = 4;
        private const double ToDegrees = 180 / Math.PI;

        private struct Mark
        {
            internal Vector3d Spot;
            internal FlightPlace Place;
            internal string RecordingId;
        }

        private readonly List<Mark> marks = new List<Mark>();
        private readonly double endDegrees;
        private double longest, all;

        /// <param name="endDegrees">How near to its start it must come back.</param>
        internal WayAround(double endDegrees)
        {
            this.endDegrees = endDegrees;
        }

        /// <summary>The next place, when it is far enough from the last one.</summary>
        internal void Add(FlightPlace place, string recordingId)
        {
            if (marks.Count > 0 && !IsFar(marks[marks.Count - 1].Place, place))
                return;
            double north = place.Latitude / ToDegrees, east = place.Longitude / ToDegrees;
            marks.Add(new Mark
            {
                Spot = new Vector3d(Math.Cos(north) * Math.Cos(east), Math.Cos(north) * Math.Sin(east), Math.Sin(north)), Place = place, RecordingId = recordingId,
            });
            if (marks.Count == 1)
                return;
            double step = Degrees(marks.Count - 2, marks.Count - 1);
            longest = Math.Max(longest, step);
            all += step;
        }

        // Most places of a drive are far too near, and this tells it with no sine.
        private static bool IsFar(FlightPlace a, FlightPlace b)
        {
            double north = b.Latitude - a.Latitude, east = b.Longitude - a.Longitude;
            return north * north + east * east >= StepDegrees * StepDegrees && FlightPlace.DegreesBetween(a, b) >= StepDegrees;
        }

        private double Degrees(int a, int b) => 2 * Math.Asin(Math.Min(1, (marks[a].Spot - marks[b].Spot).magnitude / 2)) * ToDegrees;

        /// <summary>The least time round, of the places since the last call; null for none. Then it begins anew.</summary>
        internal StatValue? Close()
        {
            StatValue? best = null;
            // Past the opposite side and back is never less.
            for (int start = 0; all >= 2 * OppositeDegrees - endDegrees && start < marks.Count; start += StartEvery)
            {
                int at = Next(start, start + 1, d => OppositeDegrees - d);
                if (at < marks.Count)
                    at = Next(start, at, d => d - endDegrees);
                if (at < marks.Count)
                    best = ShipFacts.Better(best, StatValue.Of(marks[at].Place.UT - marks[start].Place.UT, marks[at].Place.UT, marks[at].RecordingId), least: true);
            }
            marks.Clear();
            longest = all = 0;
            return best;
        }

        /// <summary>The first place from <paramref name="at"/> on of which nothing is missing any more.</summary>
        /// <param name="missing">Degrees that are missing, by the degrees from the start.</param>
        private int Next(int start, int at, Func<double, double> missing)
        {
            while (at < marks.Count)
            {
                double open = missing(Degrees(start, at));
                if (open <= 0)
                    return at;
                at += Math.Max(1, (int)Math.Ceiling(open / longest - 1e-9));
            }
            return at;
        }
    }
}
