using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a loop from one station to another round the same body, and on from there
    // (docs/dev/route-and-loop-rules.md, sections 3 and 4; owner, 2026-12-23 19:15: wait until the two line up
    // as in the flight, then turn the flown path).
    //
    // The path from a station on is turned by the angle that station has gone round since the recording
    // (StationTurn), so the ship leaves the real one at any place of its orbit. It leaves when the next station
    // then stands where the turned path ends: once per beat of the two, not only when both are back
    // at their recorded places. Docked there it waits the same way for the one after it, for a part of a beat of those
    // two, and the path from there on is turned with that station. So is what it flies after the last one: from a tilted or
    // stretched orbit it leaves when that station takes it along, less than a lap later. Nothing is circled. Pure.
    //
    // A ship that was docked for longer than a lap leaves a part of that out (section 15; owner, 2026-12-23 19:16: one
    // lap, for every kind of wait) and is off with the first pass of the next station from then on. The path goes with the
    // station it leaves, so the ship leaves it at its true place after any time.
    //
    // A ship that comes down after its last station goes round its last orbit until the place its way down was flown to is
    // under it again (LandingWait), and flies that over the ground it was recorded over.
    internal sealed class TurnedStationsLaunch : LowOrbitMeeting
    {
        /// <summary>One way of the flight: from the station the ship leaves to the next one, or to nowhere after the
        /// last.</summary>
        internal struct Leg
        {
            /// <summary>How the path turns with the station it leaves.</summary>
            public StationTurn From;
            /// <summary>When the next station stands where the path so turned ends; null after the last one.</summary>
            public StationOverhead To;
            /// <summary>The recorded instant, docked at the station it leaves, at which the ship waits; not a number
            /// on the first leg, which begins with the launch, and on the last one of a ship that has no moment to wait
            /// at: its path keeps the turn it had, and it has to begin at the station so.</summary>
            public double WaitUT;
            /// <summary>The recorded stay that instant lies in. The instant itself hangs on the station's lap, which reads
            /// otherwise from frame to frame while the player is on it: a saved wait is found by the stay.</summary>
            public double StayFromUT, StayUntilUT;
            /// <summary>The most of the docked time from <see cref="WaitUT"/> on that a launch may leave out; 0 for none.</summary>
            public double MostCutSeconds;
            /// <summary>The recorded dock at the next station, and how that station is timed.</summary>
            public double DockUT;
            public PhaseConstraint Station;
        }

        // The passes of the next station tried after a docked ship could leave, the launches the share of usable ones is
        // read from, and the laps the line-ups of two stations are counted over.
        private const int PassesTried = 64;
        private const int StepsProbed = 512;
        private const int LapsCounted = 65536;
        // A station a hair before its place is not waited for a whole beat, and no ship waits for less than this.
        private const double SameInstantSeconds = 0.002;

        private sealed class StationsLaunch : Launch
        {
            private readonly TurnedStationsLaunch grid;
            // How much later than recorded the ship comes to each station.
            private readonly double[] arrives;

            internal StationsLaunch(TurnedStationsLaunch grid, double leaves, double[] arrives, PathChange[] changes, double landingSeconds)
                : base(leaves, leaves, null, grid.LeftoverAt(0, leaves), changes,
                    new LoopPathLaunch(leaves, grid.partUTs, changes, ut => grid.bodyName))
            {
                this.grid = grid;
                this.arrives = arrives;
                LandingSeconds = landingSeconds;
            }

            internal override double LandingSeconds { get; }

            // The ground goes on by itself under a path that turns with a station.
            internal override bool LeavesStagesOut => true;

            internal override double LeftoverAtLaterDock(int laterDock)
                => laterDock < arrives.Length ? grid.LeftoverAt(laterDock, arrives[laterDock]) : double.NaN;

            internal override bool LeavesDockedTimeOut => ExtraSeconds < 0.0;

            // The wait before the landing follows from the others.
            internal override LadderWait[] ToWaits()
            {
                PathChange[] docked = LandingSeconds > 0.0 ? Array.FindAll(Changes, c => c.AtUT != grid.Landing.Wait.HoldUT) : Changes;
                return docked.Length == 0 ? null : Array.ConvertAll(docked, c => new LadderWait
                {
                    Kind = WaitKind.DockedLaps, AtUT = c.AtUT, Steps = 1, StepSeconds = c.Seconds,
                });
            }
        }

        private readonly Leg[] legs;
        // How many of them end at a station: all, or all but the last.
        private readonly int docks;
        // A recorded instant on each part of the path: the docks, and the last orbit before a landing.
        private readonly double[] partUTs;
        private readonly string bodyName;
        private readonly double daySeconds;

        internal override string Name => "station to station";

        /// <summary>True when a launch may stay docked at some station for less than recorded.</summary>
        internal bool LetsDockedStaysOut => Array.Exists(legs, l => l.MostCutSeconds > 0.0);

        /// <summary>The stations after the first one the ship docks with, in the order it does.</summary>
        internal IReadOnlyList<PhaseConstraint> LaterStations { get; }

        /// <summary>The share of the launches asked for that can be flown (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        /// <summary>The time from launch to launch the player asked for; 0 for one ship after the other.</summary>
        private double AskedSpacingSeconds { get; set; }

        /// <summary>The mean time between two launches of one ship, back before it leaves again.</summary>
        internal double MeanGapSeconds { get; private set; }

        internal override LandingAfterLaps Landing { get; }

        private TurnedStationsLaunch(Leg[] legs, double daySeconds, LowOrbitCompanions companions, LandingAfterLaps landing)
            : base(null, companions)
        {
            Landing = landing?.Wait != null ? landing : null;
            this.legs = legs;
            this.daySeconds = daySeconds;
            docks = legs[legs.Length - 1].To != null ? legs.Length : legs.Length - 1;
            bodyName = legs[0].From.BodyName;
            var parts = new List<double>(Array.ConvertAll(Array.FindAll(legs, l => l.To != null), l => l.DockUT));
            if (Landing != null)
                parts.Add(Landing.Wait.HoldUT);
            partUTs = parts.ToArray();
            PeriodSeconds = legs[0].To.PeriodSeconds;
            BiasSeconds = legs[0].To.BiasSeconds;
            var later = new List<PhaseConstraint>();
            for (int i = 1; i < docks; i++)
                later.Add(legs[i].Station);
            LaterStations = later;
            LoopPathTurn turn = Landing != null ? LoopPathTurn.WithGround : null;
            double untilUT = Landing?.TurnsFromUT ?? double.NaN;
            for (int i = legs.Length - 1; i >= 0; i--)
            {
                if (i > 0 && double.IsNaN(legs[i].WaitUT))
                    continue;
                LoopPathTurn own = PathTurnWith(legs[i].From);
                turn = turn == null ? own : own.Between(double.NaN, null, untilUT, turn);
                untilUT = legs[i].WaitUT;
            }
            PathTurn = turn;
        }

        private LoopPathTurn PathTurnWith(StationTurn station) => PathTurnWith(station, bodyName, daySeconds);

        /// <summary>The path that turns with <paramref name="station"/>; one that stays where it was recorded in space for null.
        /// Pure.</summary>
        internal static LoopPathTurn PathTurnWith(StationTurn station, string bodyName, double daySeconds)
            => new LoopPathTurn(null, null, new Dictionary<string, Func<double, double>>(StringComparer.Ordinal)
            {
                [bodyName] = offset => station?.ShareOfTheGround(offset, daySeconds) ?? 0.0,
            });

        /// <summary>
        /// When the station <paramref name="live"/> stands where a path that turns with <paramref name="from"/> meets
        /// it. The numbers are those of <see cref="StationOverhead.TryBuild"/>; the station the ship left takes the
        /// place of the ground. Pure.
        /// </summary>
        internal static StationOverhead PassesFrom(
            StationTurn from, in StationMeetingPoint meeting, in StationLiveOrbit live, in TrajectoryMath.BoundaryFrame.BodyRotation body,
            double biasSeconds, double toleranceSeconds, double leadSeconds, double lateLimitSeconds, out string reason)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation station = body;
            station.Rotates = true;
            station.RotationPeriod = 2.0 * Math.PI / from.Rate;
            return StationOverhead.TryBuild(
                meeting, live, station, biasSeconds, toleranceSeconds, leadSeconds, out reason, lateLimitSeconds, from.Radians);
        }

        /// <summary>The launches of a flight over <paramref name="legs"/>, all round one body that turns once in
        /// <paramref name="daySeconds"/>, <paramref name="spacingSeconds"/> apart at least. Null with
        /// <paramref name="reason"/> when they come more rarely than <paramref name="mostGapSeconds"/>, as between
        /// stations on tilted or stretched orbits, which the turned path fits at a few places alone. How often they come is
        /// read with the docked time they leave out. Pure.</summary>
        internal static TurnedStationsLaunch TryBuild(
            Leg[] legs, double daySeconds, double spacingSeconds, double mostGapSeconds, LowOrbitCompanions companions, out string reason,
            double spanSeconds, double askedSpacingSeconds, LandingAfterLaps landing = null)
        {
            var grid = new TurnedStationsLaunch(legs, daySeconds, companions, landing) { AskedSpacingSeconds = askedSpacingSeconds };
            // The launch at step 0 is the recorded one, which always fits and tells nothing.
            int good = 0, flown = 0;
            double back = double.NegativeInfinity;
            for (int k = 1; k <= StepsProbed; k++)
            {
                if (!grid.TryReadLaunch(k, out Launch launch))
                    continue;
                good++;
                if (launch.LeavesAfterSeconds < back)
                    continue;
                flown++;
                back = launch.LeavesAfterSeconds + (launch.LeavesDockedTimeOut
                    ? grid.SpacingAfter(launch, spacingSeconds, spanSeconds) : spacingSeconds + launch.ExtraSeconds);
            }
            grid.UsableShare = good / (double)StepsProbed;
            grid.MeanGapSeconds = StepsProbed * grid.PeriodSeconds / flown;
            bool often = grid.MeanGapSeconds <= mostGapSeconds;
            reason = often ? null : "a turned path fits its stations more rarely than every "
                + mostGapSeconds.ToString("F0", CultureInfo.InvariantCulture) + $"s [{grid}]";
            return often ? grid : null;
        }

        /// <summary>The mean time between two launches of the same flight when nothing is turned: the first station is in
        /// its recorded place once a lap, <paramref name="firstLapSeconds"/>, and it leaves on those laps on which the
        /// next one, with a lap of <paramref name="nextLapSeconds"/>, then stands within the
        /// <paramref name="windowSeconds"/> it is met in and the ship is back, <paramref name="spacingSeconds"/> after it
        /// last left. Counted, because two laps in a simple ratio line up more often
        /// or more rarely than by chance. Infinite when they do not. Pure.</summary>
        internal static double UnturnedMeanGapSeconds(
            double firstLapSeconds, double nextLapSeconds, double windowSeconds, double spacingSeconds = 0.0)
        {
            int fits = 0;
            double back = double.NegativeInfinity;
            for (int k = 1; k <= LapsCounted; k++)
                if (k * firstLapSeconds >= back
                    && Math.Abs(Math.IEEERemainder(k * firstLapSeconds, nextLapSeconds)) <= 0.5 * windowSeconds)
                {
                    fits++;
                    back = k * firstLapSeconds + spacingSeconds;
                }
            return fits > 0 ? LapsCounted * firstLapSeconds / fits : double.PositiveInfinity;
        }

        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            launch = null;
            if (!legs[0].To.TryReadExactPass(step, out double leaves) || !legs[0].From.TakesTheShipAlong(leaves))
                return false;
            var waits = new double[legs.Length];
            double at = leaves;
            for (int i = 1; i < legs.Length; i++)
            {
                bool fits = true;
                double mostCut = legs[i].MostCutSeconds;
                if (legs[i].To != null)
                    fits = TryReadWait(legs[i], at, mostCut, out waits[i]);
                else if (double.IsNaN(legs[i].WaitUT))
                    fits = legs[i].From.IsWhereAPathBegins(at, legs[i - 1].From.Radians(at));
                else
                    waits[i] = WaitOf(legs[i].From.NextToLeaveAt(at - mostCut) - at);
                if (!fits)
                    return false;
                at += waits[i];
            }
            if (!TryReadLanding(at, out double landingSeconds))
                return false;
            launch = Make(leaves, waits, landingSeconds);
            return true;
        }

        // How long the ship goes round its last orbit until its landing place is back, `late` seconds later than recorded and
        // on a path turned with the station it left last. False, with the pass that is off by the least, when none fits.
        private bool TryReadLanding(double late, out double seconds)
        {
            seconds = 0.0;
            if (Landing == null)
                return true;
            StationTurn from = legs[Math.Max(0, Array.FindLastIndex(legs, l => !double.IsNaN(l.WaitUT)))].From;
            bool fits = Landing.Wait.TryRead(late - from.Radians(late) / (2.0 * Math.PI) * daySeconds, 0.0, out seconds, out _);
            if (!(seconds > 0.0))
                seconds = 0.0;
            return fits;
        }

        // How long the ship stays docked past its recorded stay, or less than it (negative), for the first pass of the next
        // station at which the one it leaves takes it along. It is docked `offset` later than recorded and leaves out `mostCut`
        // seconds at most.
        internal static bool TryReadWait(in Leg leg, double offset, double mostCut, out double seconds)
        {
            seconds = 0.0;
            double from = offset - mostCut;
            StationOverhead to = leg.To;
            // A stretched orbit passes some seconds off the even steps.
            long first = PhaseGrid.Ceil(from, -to.BiasSeconds, to.PeriodSeconds) - 1;
            for (long k = first; k < first + PassesTried; k++)
            {
                if (!to.TryReadExactPass(k, out double leaves) || leaves < from - SameInstantSeconds || !leg.From.TakesTheShipAlong(leaves))
                    continue;
                seconds = WaitOf(leaves - offset);
                return true;
            }
            return false;
        }

        internal static double WaitOf(double seconds) => Math.Abs(seconds) > SameInstantSeconds ? seconds : 0.0;

        // `places`: where a launch saved earlier waits, by leg; null for the places of today.
        private StationsLaunch Make(double leaves, double[] waits, double landingSeconds, double[] places = null)
        {
            var changes = new List<PathChange>();
            var arrives = new double[docks];
            double at = arrives[0] = leaves;
            for (int i = 1; i < legs.Length; i++)
            {
                at += waits[i];
                if (i < docks)
                    arrives[i] = at;
                if (waits[i] != 0.0)
                    changes.Add(new PathChange { AtUT = places?[i] ?? legs[i].WaitUT, Seconds = waits[i], LapSeconds = legs[i].From.PeriodSeconds });
            }
            if (landingSeconds > 0.0)
                changes.Add(new PathChange { AtUT = Landing.Wait.HoldUT, Seconds = landingSeconds, LapSeconds = Landing.Wait.LapSeconds });
            return new StationsLaunch(this, leaves, arrives, changes.ToArray(), landingSeconds);
        }

        internal override Launch Restore(
            double leavesAfterSeconds, LadderCircling circling, IReadOnlyList<LadderWait> later, out string problem)
        {
            problem = circling != null ? circling + ": " + StationLadder.WaitPlaceGone : null;
            var waits = new double[legs.Length];
            double[] places = Array.ConvertAll(legs, l => l.WaitUT);
            for (int i = 0; problem == null && i < (later?.Count ?? 0); i++)
            {
                LadderWait saved = later[i];
                double seconds = saved.Steps * saved.StepSeconds;
                // What it leaves out has to end before the undock too.
                int leg = saved.Kind != WaitKind.DockedLaps ? -1
                    : Array.FindIndex(legs, l => saved.AtUT > l.StayFromUT && Math.Max(saved.AtUT, saved.AtUT - seconds) < l.StayUntilUT);
                if (leg < 0)
                    problem = saved + ": " + StationLadder.WaitPlaceGone;
                else
                {
                    waits[leg] = seconds;
                    places[leg] = saved.AtUT;
                }
            }
            if (problem != null)
                return null;
            double late = leavesAfterSeconds;
            foreach (double wait in waits)
                late += wait;
            TryReadLanding(late, out double landingSeconds);
            return Make(leavesAfterSeconds, waits, landingSeconds, places);
        }

        /// <summary>True when a path that left <paramref name="offsetSeconds"/> later than recorded is turned by both as far, within
        /// <paramref name="radians"/>, with every station it leaves, and meets the one it ends at in the same place. Pure.</summary>
        internal static bool TurnAlike(TurnedStationsLaunch a, TurnedStationsLaunch b, double offsetSeconds, double radians)
            => TurnAlike(a.legs, b.legs, offsetSeconds, radians);

        /// <summary>The same of the ways of two flights. Pure.</summary>
        internal static bool TurnAlike(Leg[] a, Leg[] b, double offsetSeconds, double radians)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(Math.IEEERemainder(
                        a[i].From.Radians(offsetSeconds) - b[i].From.Radians(offsetSeconds), 2.0 * Math.PI)) > radians)
                    return false;
            // No path leaves the station a flight ends docked at.
            Leg ends = a[a.Length - 1], end = b[b.Length - 1];
            return (ends.To == null) == (end.To == null) && (ends.To == null
                || Math.Abs(Math.IEEERemainder(ends.To.TurnToStation(offsetSeconds) - end.To.TurnToStation(offsetSeconds), 2.0 * Math.PI)) <= radians);
        }

        private double LeftoverAt(int leg, double offsetSeconds) => legs[leg].To.LeftoverOrNaN(offsetSeconds);

        // The player's own interval holds from launch to launch, however short the run.
        internal override double SpacingAfter(Launch launch, double leastSeconds, double spanSeconds)
            => !launch.LeavesDockedTimeOut ? base.SpacingAfter(launch, leastSeconds, spanSeconds)
                : Math.Max(AskedSpacingSeconds, spanSeconds + launch.ExtraSeconds);

        internal override double TurnedSecondsAtStation(Launch launch)
            => legs[0].From.Radians(launch.ArrivesAfterSeconds) / (2.0 * Math.PI) * daySeconds;

        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => legs[0].To.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public override double LeftoverOrNaN(double offsetSeconds) => LeftoverAt(0, offsetSeconds);

        public override string ToString()
            => Words(legs) + (Landing != null ? " landing=[" + Landing.Wait + "]" : "") + " flown=" + UsableShare.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>The ways of a flight for a log line.</summary>
        internal static string Words(Leg[] legs)
            => string.Join(" then ", Array.ConvertAll(legs, l => "from [" + l.From + "]" + (l.To != null ? " to [" + l.To + "]" : " on")
                    + (l.MostCutSeconds > 0.0 ? " cut<=" + l.MostCutSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s" : "")));
    }
}
