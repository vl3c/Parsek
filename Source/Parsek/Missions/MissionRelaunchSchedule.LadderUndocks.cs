using System;
using System.Collections.Generic;

namespace Parsek
{
    // How long a loop's ship stays docked at each station it leaves again (StationUndock). A launch meets a
    // station within its tolerance, seconds early or late, and the station's lap is not quite the one the docked
    // pair was recorded with. The flight goes on from where the station stood at the recorded undock, so the ship
    // stays until the station is there: a little less or more than recorded, with the changed laps of that wait.
    // Everything after it is that much later, the next station's meeting too.
    internal sealed partial class MissionRelaunchSchedule
    {
        // Less than this moves no ship by more than a few metres.
        private const double LeastUndockSeconds = 0.002;

        // Of a supply route (StationUndock.ForAPushOnly): what the way from the station to the ship's own path takes up.
        private const double LeastPushedSeconds = 1.0;

        // The seconds the stays that end before `untilUT` add to the recorded flight, on top of the changed laps in
        // `later`. The launch leaves `offset` after the recorded one. `fill`: gets each stay's own.
        private double LadderUndockSeconds(
            double offset, double firstLegSeconds, long[] later, LadderCircling back, double untilUT, double[] fill = null)
        {
            double sum = 0.0;
            for (int i = 0; i < ladder.Undocks.Length && ladder.Undocks[i].UndockUT <= untilUT; i++)
            {
                StationUndock undock = ladder.Undocks[i];
                StationLadderStrict s = undock.Station;
                double added = firstLegSeconds + LadderLaterSeconds(later, back, s.LaterPlaces) + sum;
                double error;
                if (ladder.Overhead != null)
                    error = LadderGroundError(s, s.Passes?.LeftoverOrNaN(offset) ?? double.NaN, added);
                else
                    error = MissionPeriodicity.SignedPhaseWrap(offset + added + s.BiasSeconds, s.PeriodSeconds);
                double seconds = UndockSeconds(undock, later, error);
                if (fill != null)
                    fill[i] = seconds;
                sum += seconds;
            }
            return sum;
        }

        // The same from the stays a launch was given.
        private double LadderUndockSeconds(double[] undockWaits, double untilUT)
        {
            double sum = 0.0;
            for (int i = 0; undockWaits != null && i < undockWaits.Length && ladder.Undocks[i].UndockUT <= untilUT; i++)
                sum += undockWaits[i];
            return sum;
        }

        // Null when every stay is as recorded, but for its changed laps.
        private double[] LadderUndockWaits(double offset, double firstLegSeconds, long[] later, LadderCircling back)
        {
            if (ladder.Undocks.Length == 0)
                return null;
            var waits = new double[ladder.Undocks.Length];
            LadderUndockSeconds(offset, firstLegSeconds, later, back, double.PositiveInfinity, waits);
            return Array.Exists(waits, w => w != 0.0) ? waits : null;
        }

        // What the stay takes besides the changed laps of the docked pair, for a ship that docks `error` seconds
        // late: with it the station has gone round a whole number of its own laps more or fewer, less that error. A stay
        // too short to leave so much out lasts to the station's next pass. A station the launch does not meet is left as
        // recorded.
        private static double UndockSeconds(in StationUndock undock, long[] later, double error)
        {
            StationLadderStrict s = undock.Station;
            if (double.IsNaN(undock.WaitUT) || !(error <= s.ToleranceSeconds) || !(-error <= s.LateLimitSeconds))
                return 0.0;
            long laps = undock.Place >= 0 && later != null ? later[undock.Place] : 0;
            // A pushed station has gone on by another part of its lap in the recorded stay.
            double drift = double.IsNaN(undock.BiasSeconds) ? 0.0
                : MissionPeriodicity.SignedPhaseWrap(undock.BiasSeconds - s.BiasSeconds, s.PeriodSeconds);
            if (undock.ForAPushOnly)
            {
                if (!(Math.Abs(drift) >= LeastPushedSeconds))
                    return 0.0;
                error = 0.0;
            }
            double stay = laps * s.PeriodSeconds - error - drift;
            while (stay < -undock.MostCutSeconds)
                stay += s.PeriodSeconds;
            double seconds = stay - laps * undock.PlaceLapSeconds;
            return Math.Abs(seconds) < LeastUndockSeconds ? 0.0 : seconds;
        }

        // How a search changes the docked wait at a later place. A stay longer by j of LapSeconds takes j changed
        // laps, and PassedLaps more where the stay with none already lasts to the station's next pass, since the
        // first of those is then that very pass.
        private struct LadderDockedSearch
        {
            public double LapSeconds;
            public long MinSteps, MaxSteps, PassedLaps;

            public long StepsOf(long j) => j > 0 ? j + PassedLaps : j;
        }

        // Whole laps of the station itself where the ship leaves with it in its recorded place, else of the docked pair.
        private LadderDockedSearch LadderDockedLaps(
            StationLadderGrid grid, long k, double firstLegSeconds, long[] steps, LadderCircling back, int place)
        {
            LadderPlace p = ladder.Later[place];
            var search = new LadderDockedSearch { LapSeconds = p.LapSeconds, MinSteps = p.MinSteps, MaxSteps = p.MaxSteps };
            int u = Array.FindIndex(ladder.Undocks, x => x.Place == place);
            if (u < 0)
                return search;
            long asSet = steps[place];
            double StayWith(long laps)
            {
                steps[place] = laps;
                return laps * p.LapSeconds + (LadderUndockWaits(LadderOffset(grid, k), firstLegSeconds, steps, back)?[u] ?? 0.0);
            }
            double none = StayWith(0), one = StayWith(1);
            steps[place] = asSet;
            if (none == 0.0 && one == p.LapSeconds)
                return search;
            StationUndock undock = ladder.Undocks[u];
            search.LapSeconds = undock.Station.PeriodSeconds;
            search.PassedLaps = one - none < 0.5 * search.LapSeconds ? 1 : 0;
            search.MaxSteps -= search.PassedLaps;
            search.MinSteps = Math.Max(search.MinSteps, (long)Math.Ceiling((-undock.MostCutSeconds - none) / search.LapSeconds));
            return search;
        }

        // How long after the recorded launch step k of a grid leaves.
        private double LadderOffset(StationLadderGrid grid, long k)
            => grid == StationLadderGrid.Destination && ladder.Overhead == null
                ? k * ladder.DestinationPeriodSeconds - ladder.DestinationBiasSeconds
                : k * ladder.OriginPeriodSeconds - ladder.OriginBiasSeconds;

        // The seconds a launch's stay at `undock` is longer than recorded, its changed laps with it.
        private double LadderStayChange(in LadderLaunch launch, int undock)
        {
            int place = ladder.Undocks[undock].Place;
            return launch.UndockWaits[undock]
                + (place >= 0 && launch.LaterSteps != null ? launch.LaterSteps[place] * LadderLapOf(launch, place) : 0.0);
        }

        // Whether the changed laps of `place` are part of a stay LadderStayChange answers for.
        private bool LadderStayHasPlace(in LadderLaunch launch, int place)
        {
            for (int i = 0; launch.UndockWaits != null && i < launch.UndockWaits.Length; i++)
                if (ladder.Undocks[i].Place == place && launch.UndockWaits[i] != 0.0)
                    return true;
            return false;
        }

        // The clock stands, or leaves time out, in the middle of the stay: the ship is drawn on its station meanwhile.
        private void AddStayChanges(
            in LadderLaunch launch, ref List<GhostPlaybackLogic.LoopCut> cuts, ref List<LoopInsert> inserts)
        {
            if (launch.UndockWaits == null)
                return;
            for (int i = 0; i < launch.UndockWaits.Length; i++)
            {
                if (launch.UndockWaits[i] == 0.0)
                    continue;
                double seconds = LadderStayChange(launch, i);
                StationUndock undock = ladder.Undocks[i];
                if (seconds > 0.0)
                    (inserts = inserts ?? new List<LoopInsert>()).Add(new LoopInsert
                    {
                        AtUT = undock.WaitUT, Seconds = seconds, LapSeconds = undock.Station.PeriodSeconds, Holds = true,
                    });
                else if (seconds < 0.0)
                    (cuts = cuts ?? new List<GhostPlaybackLogic.LoopCut>()).Add(new GhostPlaybackLogic.LoopCut
                    {
                        StartUT = undock.WaitUT + 0.5 * seconds, LengthSeconds = -seconds,
                    });
            }
            cuts?.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            inserts?.Sort((a, b) => a.AtUT.CompareTo(b.AtUT));
        }

        private double LadderStayShiftSeconds(in LadderLaunch launch, double eventUT)
        {
            double shift = 0.0;
            for (int i = 0; launch.UndockWaits != null && i < launch.UndockWaits.Length; i++)
                if (launch.UndockWaits[i] != 0.0 && eventUT >= ladder.Undocks[i].WaitUT)
                    shift += LadderStayChange(launch, i);
            return shift;
        }
    }
}
