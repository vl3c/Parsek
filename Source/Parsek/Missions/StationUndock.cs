using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A station in orbit a loop's ship docks at and leaves again: how much its stay there may change so that it
    /// leaves with the station where the recording had it (MissionRelaunchSchedule.LadderUndocks.cs).
    /// </summary>
    internal struct StationUndock
    {
        public double DockUT, UndockUT;
        /// <summary>Where the clock waits, or the middle of what is left out, inside the stay; not a number when the
        /// stay is flown as recorded.</summary>
        public double WaitUT;
        /// <summary>The most a launch may leave out.</summary>
        public double MostCutSeconds;
        /// <summary>How far ahead of the recording the station is at the undock (<see cref="StationOriginLock.BiasWhenLeft"/>); not
        /// a number where that is not told, and then as far as at the dock.</summary>
        public double BiasSeconds;
        /// <summary>A supply route's: the ship leaves out of step with its station by what it docked early or late, and only
        /// waits for one that a push put out of step during the stay.</summary>
        public bool ForAPushOnly;
        /// <summary>The recorded run's length.</summary>
        public double SpanSeconds;
        /// <summary>The ladder's own station of that dock, and its later place with the changed laps of this stay
        /// (-1 for none) and their lap. Set by <see cref="StationLadder.ApplyUndocks"/>.</summary>
        public StationLadderStrict Station;
        public int Place;
        public double PlaceLapSeconds;

        /// <summary>A station less out of step than this was not pushed since the flight: over a long stay its recorded orbit is off by
        /// as much itself (1.4 s in the 9,800 s of `station-stay-recorded`, from the docking), and the way from it to the ship's own path
        /// takes that up.</summary>
        internal const double LeastPushedSeconds = 2.0;

        // At the ends of a stay the ship comes and goes.
        private const double EdgeSeconds = 1.0;

        /// <summary>The stay from <paramref name="dockUT"/> to <paramref name="undockUT"/>, changed where no ship
        /// <paramref name="beside"/> it (null for none) has to be somewhere at a time of its own. Pure.</summary>
        internal static StationUndock Of(double dockUT, double undockUT, double spanSeconds, LapsBesideOtherShips beside)
        {
            var undock = new StationUndock
            {
                DockUT = dockUT, UndockUT = undockUT, SpanSeconds = spanSeconds, WaitUT = double.NaN, Place = -1, BiasSeconds = double.NaN,
            };
            double edge = Math.Min(EdgeSeconds, 0.25 * (undockUT - dockUT));
            if (!(edge > 0.0))
                return undock;
            var parts = new List<(double StartUT, double EndUT)> { (dockUT + edge, undockUT - edge) };
            if (beside != null)
                parts = beside.WhereToWait(dockUT + edge, undockUT - edge, double.NaN, 1);
            foreach ((double StartUT, double EndUT) part in parts)
                if (part.EndUT - part.StartUT > undock.MostCutSeconds)
                {
                    undock.WaitUT = 0.5 * (part.StartUT + part.EndUT);
                    undock.MostCutSeconds = part.EndUT - part.StartUT;
                }
            return undock;
        }
    }

    internal static partial class StationLadder
    {
        /// <summary>
        /// Puts the stays a loop may change on the input: each with the station of its own dock, the last one timed
        /// between the undock before and its own. One whose dock the ladder does not time is flown as recorded.
        /// </summary>
        private static void ApplyUndocks(StationLadderInput input, IReadOnlyList<StationUndock> undocks)
        {
            var kept = new List<StationUndock>();
            double after = double.NegativeInfinity;
            for (int i = 0; i < (undocks?.Count ?? 0); i++)
            {
                StationUndock undock = undocks[i];
                bool found = false;
                void Look(in StationLadderStrict s)
                {
                    if (!(s.DockUT > after) || !(s.DockUT <= undock.UndockUT))
                        return;
                    undock.Station = s;
                    found = true;
                }
                foreach (StationLadderStrict s in input.Strict)
                    Look(s);
                foreach (LadderFurtherLeg leg in input.FurtherLegs)
                    Look(leg.Station);
                after = undock.UndockUT;
                if (!found)
                    continue;
                undock.Place = Array.FindIndex(input.Later, p => p.Kind == WaitKind.DockedLaps
                    && p.StartUT >= undock.DockUT - StayEdgeSeconds && p.EndUT <= undock.UndockUT + StayEdgeSeconds);
                undock.PlaceLapSeconds = undock.Place >= 0 ? input.Later[undock.Place].LapSeconds : 0.0;
                if (double.IsNaN(input.SpanSeconds))
                    input.SpanSeconds = undock.SpanSeconds;
                kept.Add(undock);
            }
            input.Undocks = kept.ToArray();
        }
    }
}
