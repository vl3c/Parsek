using System;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // The legs of a ladder run after the first later one (StationLadderInput.FurtherLegs): on from the third
    // station to a fourth, or back to one the run was at. The launch and every wait before a leg are settled,
    // so each leg starts from the error the last one left and takes the least time docked, or coasting on the
    // leg itself, that brings its own station into place. A turned run's launch is taken only where every station
    // passes near enough (LadderCanMeetLater); a station that no wait brings in then is flown to as recorded.
    internal sealed partial class MissionRelaunchSchedule
    {
        // The launch with the waits of its further legs, the ones `announced` before where they still meet
        // their station.
        private LadderLaunch LadderWithFurtherLegs(in LadderLaunch launch, long[] announced = null)
        {
            LadderFurtherLeg[] legs = ladder.FurtherLegs;
            if (legs.Length == 0)
                return launch;
            double firstLeg = LadderFirstLegSeconds(launch.Laps, launch.Circling);
            var steps = new long[ladder.Later.Length];
            if (launch.LaterSteps != null)
                Array.Copy(launch.LaterSteps, steps, ladder.LegPlaces);
            for (int n = 0; n < legs.Length; n++)
            {
                LadderFurtherLeg leg = legs[n];
                if (announced != null)
                {
                    Array.Copy(announced, leg.FirstPlace, steps, leg.FirstPlace, leg.EndPlace - leg.FirstPlace);
                    // A station that is not in place takes no wait away from a run that was announced with it.
                    double error = LadderStrictError(launch.Grid, launch.GridK, firstLeg, steps, leg.Station, launch.CirclingBack);
                    if (double.IsNaN(error) || Math.Abs(error) <= leg.Station.ToleranceSeconds)
                        continue;
                }
                if (!LadderTryLeastLaps(launch.Grid, launch.GridK, firstLeg, launch.CirclingBack, leg.Station,
                        leg.FirstPlace, leg.EndPlace, steps))
                    LogNoLapsMeet(launch.LaunchUT, leg.Station);
            }
            return LadderOnGrid(launch.Cycle, launch.Grid, launch.GridK, launch.Laps, steps, launch.DueUT, launch.Rung,
                launch.Source, launch.Circling, launch.CirclingBack);
        }

        // At the station of further leg `leg`.
        private double LadderFurtherError(in LadderLaunch launch, int leg)
            => launch.Meeting != null ? launch.Meeting.LeftoverAtLaterDock(leg + 2)
                : launch.TurnedWaits != null ? LadderTurnedError(launch, leg + 1)
                : LadderFurtherError(launch, ladder.FurtherLegs[leg].Station);

        private double LadderFurtherError(in LadderLaunch launch, in StationLadderStrict station)
            => ErrorAtUT(launch.LaunchUT, LadderFirstLegSeconds(launch.Laps, launch.Circling), launch.LaterSteps,
                station, launch.CirclingBack, launch.UndockWaits, launch.LaterLaps);

        private bool LadderMeetsFurtherDock(in LadderLaunch launch, int leg, out double leftoverSeconds)
        {
            double error = LadderFurtherError(launch, leg);
            bool met = Math.Abs(error) <= ladder.FurtherLegs[leg].Station.ToleranceSeconds + LaterDockMetSlackSeconds;
            leftoverSeconds = met ? error : double.NaN;
            return met;
        }

        private string FormatFurtherErrors(LadderLaunch launch)
            => ladder.FurtherLegs.Length == 0 ? ""
                : "furtherErr=[" + string.Join(" ", Enumerable.Range(0, ladder.FurtherLegs.Length).Select(leg =>
                    LadderFurtherError(launch, leg).ToString("F2", CultureInfo.InvariantCulture))) + "] ";
    }
}
