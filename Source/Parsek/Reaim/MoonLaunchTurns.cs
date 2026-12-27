using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    // The turned windows of a flight that starts at a moon (todo REAIM-MOON-LAUNCH,
    // docs/dev/plans/plan-reaim-moon-launch.md section 6; owner rulings 2026-12-22: "No jump" at the
    // planet's edge, and the ship leaves the moon where the moon is).
    //
    // A launch theta / 360 of a moon orbit later leaves a moon that stands theta further round, so the
    // moon, the climb out of its SOI and the fall past the planet all turn by theta about the planet's
    // pole (about the moon's own orbit normal when that orbit is tilted, as Minmus's is): the launch time
    // IS the turn. The turn wanted is the departure turn's psiD
    // (OrbitDepartureTurn), read for the day the ship leaves on, and that day moves with the launch. So
    // the two are solved together, by feeding each the other: the planet moves about 1/70 as fast as the
    // Mun does and 1/9 as fast as Minmus, so the rounds close in on it by about that much each.
    //
    // From the ground of a moon that turns under its pad the launch time is not free: the climb is drawn over
    // that ground, so the ground has to have turned by theta too. It has once per moon day as the planet sees
    // it (MoonGroundSteps; every 41,974 s on Minmus, 14.03 degrees apart), and the launch nearest the one
    // wanted is taken. What is left, up to half a step, is a bend at the planet's edge.
    //
    // PURE: the solve itself is a delegate (ReaimPlaybackResolver.SolveMoonTurnAt).

    /// <summary>One window's turn, or why it launches on a whole moon orbit.</summary>
    internal struct MoonWindowTurn
    {
        internal const string ReasonNotSettled = "launch-turn-not-settled";

        /// <summary>Null on a turned window.</summary>
        public string Decline;
        public string Detail;
        /// <summary>The turn of the moon and of everything drawn up to the planet's edge; 0 when declined.</summary>
        public double TurnDegrees;
        /// <summary>The launch shift from the whole moon orbit nearest the window's best day that turns
        /// the moon by it; 0 when declined.</summary>
        public double ShiftSeconds;
        /// <summary>What the ships fly between the moon and the planet's edge in place of the recorded coasts;
        /// null where the turn alone meets the moon (<see cref="MoonLaunchAim"/>).</summary>
        public AimedMoonExit Exit;
        /// <summary>The launch stands where a station is, or, from a moon or a planet, not quite at the hour the path asks for
        /// (<see cref="MoonLaunchTurns.BetweenTwo"/>), so what is left to turn is a bend at the planet's edge.</summary>
        public bool ExitFixed;
    }

    /// <summary>What the departure solve answers for one departure instant.</summary>
    internal struct MoonTurnAnswer
    {
        /// <summary>Null when the departure turns by <see cref="PsiDeg"/>.</summary>
        public string Decline;
        public string Detail;
        public double PsiDeg;
        /// <summary>The departure turns, but the arrival of this window, which may turn, does not.</summary>
        public bool ArrivalJumps;
        /// <summary>How much this window's path changes course: at both edges and at its fold, m/s.</summary>
        public double BendMetersPerSecond;
        /// <summary>A quick answer: this window needs another way in to the target's moon, which was not looked for, so
        /// what it changes course by is not settled.</summary>
        public bool MoonWayLeftOut;
    }

    /// <summary>Notes that a window built for its launch hour alone asked for another way in to the target's moon.</summary>
    internal sealed class MoonWayLeftOut
    {
        internal bool Asked;
    }

    /// <summary>The launches a pad on a turning moon allows, or a station no turn follows: whole steps from the
    /// recorded launch.</summary>
    internal sealed class MoonGroundSteps
    {
        internal double StepSeconds { get; }
        /// <summary>How long after the recorded launch the first step stands
        /// (<see cref="MoonOrbits.LateSeconds"/>); 0 for a pad.</summary>
        internal double LateSeconds { get; }
        /// <summary>How long after the recorded one a window on its whole moon orbit launches.</summary>
        internal Func<long, double> WholeShift { get; }
        /// <summary>Whether a planet departure at a live UT solves with the moon where it stands then.</summary>
        internal Func<double, MoonTurnAnswer> SolvesAt { get; }

        internal MoonGroundSteps(double stepSeconds, Func<long, double> wholeShift, Func<double, MoonTurnAnswer> solvesAt,
            double lateSeconds = 0.0)
        {
            LateSeconds = lateSeconds;
            StepSeconds = stepSeconds;
            WholeShift = wholeShift;
            SolvesAt = solvesAt;
        }
    }

    /// <summary>
    /// The turns of one unit's windows, each solved when first asked for and kept, so every reader of the
    /// unit's launch times (<c>MoonLaunchTiming.WindowAt</c>) gets one answer. A window whose solve declines or does not
    /// settle keeps its whole-orbit launch, turn 0.
    /// </summary>
    internal sealed class MoonLaunchTurns
    {
        internal const int MaxRounds = 32;
        /// <summary>The same where a launch between two rounds will do: each round may search every moon's arrival anew,
        /// and one that settles does so in five or six.</summary>
        internal const int MaxRoundsFromTheGround = 10;
        /// <summary>The launch shift is settled when a round moves it by less than this: under half a
        /// metre at the planet's edge for the Mun.</summary>
        internal const double SettledSeconds = 1e-4;

        private readonly Func<long, double> wholeDepartureUT;
        private readonly Func<long, double> wholeOffBestSeconds;
        private readonly double moonPeriodSeconds;
        private readonly Func<long, double, MoonTurnAnswer> solveAt;
        private readonly MoonGroundSteps ground;
        private readonly MoonLaunchAim aim;
        // On a start at a station only: its laps, and whether the launches stand on them always.
        private readonly MoonGroundSteps laps;
        private readonly bool lapsOnly;
        private readonly StationLap lap;
        private readonly GroundLaunch planetGround;
        private readonly Func<long, double, MoonTurnAnswer> solveQuicklyAt;
        private readonly Func<long, double, MoonTurnAnswer> solveFromTheGroundAt;
        private readonly Func<long, double, MoonTurnAnswer> solveFixedAt;
        private readonly Func<long, double> wholeShift;
        private readonly Dictionary<long, MoonWindowTurn> byWindow = new Dictionary<long, MoonWindowTurn>();

        /// <param name="wholeDepartureUT">Each window's planet departure without a turn.</param>
        /// <param name="wholeOffBestSeconds">How far that is from the window's best day.</param>
        /// <param name="moonPeriodSeconds">One orbit of the moon.</param>
        /// <param name="solveAt">The departure turn a window wants for a planet departure at a live UT.</param>
        /// <param name="ground">The launch steps of a start on the ground of a turning moon, else null.</param>
        /// <param name="solveFromTheGroundAt">For a start on the ground of the planet, whether the window solves with that
        /// ground where it stands then; else null.</param>
        /// <param name="solveFixedAt">For a start at a moon, the same with that moon where it stands then, asked where the
        /// rounds do not settle; else null.</param>
        internal MoonLaunchTurns(
            Func<long, double> wholeDepartureUT, Func<long, double> wholeOffBestSeconds,
            double moonPeriodSeconds, Func<long, double, MoonTurnAnswer> solveAt, MoonGroundSteps ground = null,
            Func<long, double, MoonTurnAnswer> solveFromTheGroundAt = null, Func<long, double, MoonTurnAnswer> solveFixedAt = null)
        {
            this.solveFixedAt = solveFixedAt;
            this.solveFromTheGroundAt = solveFromTheGroundAt;
            this.ground = ground;
            this.wholeDepartureUT = wholeDepartureUT;
            this.wholeOffBestSeconds = wholeOffBestSeconds;
            this.moonPeriodSeconds = moonPeriodSeconds;
            this.solveAt = solveAt;
        }

        /// <summary>The launches of a flight whose ships are aimed on the way (<see cref="MoonLaunchAim"/>).</summary>
        /// <param name="wholeShift">How long after the recorded one each window launches without a turn.</param>
        internal MoonLaunchTurns(
            Func<long, double> wholeDepartureUT, Func<long, double> wholeOffBestSeconds, Func<long, double> wholeShift,
            MoonLaunchAim aim, Func<long, double, MoonTurnAnswer> solveAt)
        {
            this.wholeDepartureUT = wholeDepartureUT;
            this.wholeOffBestSeconds = wholeOffBestSeconds;
            this.wholeShift = wholeShift;
            this.aim = aim;
            this.solveAt = solveAt;
        }

        /// <summary>The launches of a flight from a real station: turned with it, and on whole
        /// <paramref name="laps"/> of it where no turn follows it (<paramref name="lapsOnly"/>) or the turn does not
        /// settle.</summary>
        /// <param name="lap">How much of a lap the station takes for a turn; null where it goes round evenly.</param>
        internal static MoonLaunchTurns FromStation(
            Func<long, double> wholeDepartureUT, Func<long, double> wholeOffBestSeconds, double lapSeconds,
            Func<long, double, MoonTurnAnswer> solveAt, MoonGroundSteps laps, bool lapsOnly, StationLap lap = null)
            => new MoonLaunchTurns(wholeDepartureUT, wholeOffBestSeconds, lapSeconds, solveAt, laps, lapsOnly, lap);

        private MoonLaunchTurns(
            Func<long, double> wholeDepartureUT, Func<long, double> wholeOffBestSeconds, double lapSeconds,
            Func<long, double, MoonTurnAnswer> solveAt, MoonGroundSteps laps, bool lapsOnly, StationLap lap)
            : this(wholeDepartureUT, wholeOffBestSeconds, lapSeconds, solveAt)
        {
            this.laps = laps;
            this.lapsOnly = lapsOnly;
            this.lap = lap;
        }

        /// <summary>The launches of a flight from the ground of its planet (<see cref="GroundLaunch"/>).</summary>
        /// <param name="solveQuicklyAt">The same without the way in to the target's moon
        /// (<see cref="MoonTurnAnswer.MoonWayLeftOut"/>); null asks for the whole path every time.</param>
        internal MoonLaunchTurns(
            Func<long, double> wholeDepartureUT, Func<long, double> wholeOffBestSeconds,
            GroundLaunch planetGround, Func<long, double, MoonTurnAnswer> solveFromTheGroundAt,
            Func<long, double, MoonTurnAnswer> solveQuicklyAt = null)
        {
            this.solveQuicklyAt = solveQuicklyAt;
            this.wholeDepartureUT = wholeDepartureUT;
            this.wholeOffBestSeconds = wholeOffBestSeconds;
            this.planetGround = planetGround;
            solveAt = solveFromTheGroundAt;
        }

        internal MoonWindowTurn For(long window)
        {
            if (window < 0)
                return default(MoonWindowTurn);
            if (!byWindow.TryGetValue(window, out MoonWindowTurn turn) && !ReaimPlaybackResolver.TryKeptAside(this, window, out turn))
            {
                MoonTurnAnswer SolveAt(double departureUT) => solveAt(window, departureUT);
                turn = lapsOnly ? default(MoonWindowTurn) : planetGround != null
                    ? planetGround.Settle(wholeDepartureUT(window), wholeOffBestSeconds(window), SolveAt,
                        solveQuicklyAt == null ? (Func<double, MoonTurnAnswer>)null : ut => solveQuicklyAt(window, ut))
                    : aim != null
                    ? aim.Settle(wholeDepartureUT(window), wholeOffBestSeconds(window), wholeShift(window), SolveAt)
                    : Settle(wholeDepartureUT(window), wholeOffBestSeconds(window), moonPeriodSeconds, SolveAt,
                        lap == null ? null : (Func<double, double>)lap.ClockDegrees,
                        solveFromTheGroundAt == null ? (Func<double, MoonTurnAnswer>)null : ut => solveFromTheGroundAt(window, ut));
                if (lap != null && !lapsOnly && turn.Decline != null)
                    turn = SettleAnywhere(wholeDepartureUT(window), wholeOffBestSeconds(window), moonPeriodSeconds, SolveAt, lap, laps.SolvesAt);
                // An arrival chosen of many can change with the launch, and the turn asked for with it: the rounds then go
                // back and forth, and an hour between the last two is as good.
                if (solveFixedAt != null && turn.Decline == MoonWindowTurn.ReasonNotSettled)
                    turn = Settle(wholeDepartureUT(window), wholeOffBestSeconds(window), moonPeriodSeconds, SolveAt, null,
                        ut => solveFixedAt(window, ut));
                if (ground != null && turn.Decline == null)
                    turn = OnStep(turn, wholeDepartureUT(window), ground.WholeShift(window), moonPeriodSeconds, ground);
                if (laps != null && (lapsOnly || turn.Decline != null))
                {
                    MoonWindowTurn onLap = OnStep(new MoonWindowTurn { ShiftSeconds = -wholeOffBestSeconds(window) },
                        wholeDepartureUT(window), laps.WholeShift(window), moonPeriodSeconds, laps);
                    onLap.ExitFixed = onLap.Decline == null;
                    if (onLap.ExitFixed)
                        onLap.TurnDegrees = 0.0;
                    turn = onLap.ExitFixed || lapsOnly ? onLap : turn;
                }
                if (!ReaimPlaybackResolver.KeepsAside(this, window, turn))
                    byWindow[window] = turn;
            }
            return turn;
        }

        /// <summary>
        /// <paramref name="wanted"/> moved to the launch step nearest it, or, when no window solves from there,
        /// to the next nearest; its turn is then how far the moon has gone round by that step. Declined when
        /// neither solves. Pure.
        /// </summary>
        internal static MoonWindowTurn OnStep(in MoonWindowTurn wanted, double wholeDepartureUT,
            double wholeShiftSeconds, double moonPeriodSeconds, MoonGroundSteps ground)
        {
            double exact = (wholeShiftSeconds + wanted.ShiftSeconds - ground.LateSeconds) / ground.StepSeconds, nearest = Math.Round(exact);
            var declined = default(MoonWindowTurn);
            foreach (double step in new[] { nearest, exact >= nearest ? nearest + 1.0 : nearest - 1.0 })
            {
                double launch = step * ground.StepSeconds + ground.LateSeconds, shift = launch - wholeShiftSeconds;
                MoonTurnAnswer a = ground.SolvesAt(wholeDepartureUT + shift);
                if (a.Decline == null)
                    return new MoonWindowTurn
                    {
                        TurnDegrees = OrbitArrivalTurn.Wrap180(launch / moonPeriodSeconds % 1.0 * 360.0),
                        ShiftSeconds = shift,
                    };
                if (declined.Decline == null)
                    declined = new MoonWindowTurn { Decline = a.Decline, Detail = a.Detail };
            }
            return declined;
        }

        private const int Looks = 24, Halvings = 30;
        // How far, in laps, the station may stand from the turn of a launch that meets it.
        private const double SettledLaps = 1e-5;

        /// <summary>
        /// The same launch looked for all the way round, nearest the best day first, for a station so steep that the
        /// rounds of <see cref="Settle"/> run off or begin at an instant nothing solves from: the answer meets the
        /// question where the one overtakes the other between two looks. A ship that turned hard out of the station's plane
        /// has no such launch: it leaves where the least is left to turn, as a bend at the planet's edge
        /// (<paramref name="solveFixedAt"/>). Pure.
        /// </summary>
        internal static MoonWindowTurn SettleAnywhere(
            double wholeDepartureUT, double offBestSeconds, double lapSeconds, Func<double, MoonTurnAnswer> solveAt,
            StationLap lap, Func<double, MoonTurnAnswer> solveFixedAt)
        {
            // How far, in laps, the station has yet to go at a launch shift for the turn asked for there; NaN for none.
            double Off(double shift, out double psiDeg)
            {
                MoonTurnAnswer a = solveAt(wholeDepartureUT + shift);
                psiDeg = a.PsiDeg;
                return a.Decline != null ? double.NaN
                    : Math.IEEERemainder(lap.ClockDegrees(psiDeg) / 360.0 - shift / lapSeconds, 1.0);
            }
            double step = lapSeconds / Looks;
            double nearest = double.NaN, least = double.PositiveInfinity;
            var off = new double[2 * Looks + 1];
            for (int i = 0; i < off.Length; i++)
                off[i] = double.NaN;
            for (int away = 0; away <= Looks / 2; away++)
                foreach (int side in away == 0 ? new[] { 0 } : new[] { away, -away })
                {
                    int at = Looks + side;
                    off[at] = Off(side * step - offBestSeconds, out _);
                    if (Math.Abs(off[at]) < least)
                    {
                        least = Math.Abs(off[at]);
                        nearest = side * step - offBestSeconds;
                    }
                    int towards = at - Math.Sign(side);
                    if (side == 0 || double.IsNaN(off[at]) || double.IsNaN(off[towards])
                        || (off[at] < 0.0) == (off[towards] < 0.0) || Math.Abs(off[at] - off[towards]) > 0.5)
                        continue;
                    double low = side * step - offBestSeconds, high = low - Math.Sign(side) * step, psi = double.NaN;
                    bool lowBehind = off[at] < 0.0;
                    for (int i = 0; i < Halvings && Math.Abs(high - low) > SettledSeconds; i++)
                    {
                        double middle = 0.5 * (low + high), there = Off(middle, out psi);
                        if (double.IsNaN(there))
                            break;
                        if (there < 0.0 == lowBehind)
                            low = middle;
                        else
                            high = middle;
                    }
                    // The turn asked for can jump between two looks, and the halving ends on a jump too: no launch there.
                    double met = 0.5 * (low + high);
                    if (Math.Abs(high - low) <= SettledSeconds && Math.Abs(Off(met, out psi)) < SettledLaps)
                        return new MoonWindowTurn { TurnDegrees = psi, ShiftSeconds = met };
                }
            return double.IsNaN(nearest) || solveFixedAt(wholeDepartureUT + nearest).Decline != null
                ? new MoonWindowTurn { Decline = MoonWindowTurn.ReasonNotSettled }
                : new MoonWindowTurn { TurnDegrees = lap.PathDegrees(nearest / lapSeconds * 360.0), ShiftSeconds = nearest, ExitFixed = true };
        }

        /// <summary>
        /// The launch shift from the whole-orbit departure <paramref name="wholeDepartureUT"/>, itself
        /// <paramref name="offBestSeconds"/> from the window's best day, at which the moon has turned as far
        /// as the departure solve then asks. The turn comes back once a moon orbit; the one nearest the best
        /// day is taken. A steeply tilted orbit's exit moves the answer almost as much as it was moved by, to and
        /// fro, so from the fifth round on the next try is where the last two say the answer meets the question.
        /// <paramref name="clockDegreesOf"/>: how much of an orbit goes by for a turn, null for the turn itself. Where no
        /// launch settles, one between the last two is taken when <paramref name="solveFixedAt"/> can say what is left
        /// there (<see cref="BetweenTwo"/>). Pure.
        /// </summary>
        internal static MoonWindowTurn Settle(
            double wholeDepartureUT, double offBestSeconds, double moonPeriodSeconds,
            Func<double, MoonTurnAnswer> solveAt, Func<double, double> clockDegreesOf = null,
            Func<double, MoonTurnAnswer> solveFixedAt = null)
        {
            double shift = 0.0, before = double.NaN, lastOff = double.NaN;
            int rounds = solveFixedAt == null ? MaxRounds : MaxRoundsFromTheGround;
            for (int round = 0; round < rounds; round++)
            {
                MoonTurnAnswer a = solveAt(wholeDepartureUT + shift);
                if (a.Decline != null || double.IsNaN(a.PsiDeg) || double.IsInfinity(a.PsiDeg))
                    return new MoonWindowTurn { Decline = a.Decline ?? MoonWindowTurn.ReasonNotSettled, Detail = a.Detail };
                double turned = (clockDegreesOf == null ? a.PsiDeg : clockDegreesOf(a.PsiDeg)) / 360.0 * moonPeriodSeconds;
                // Which turn round the planet: nearest the best day, then the one the rounds are on, so
                // two equally good ones cannot swap for ever.
                double near = round < 3 ? -offBestSeconds : shift;
                double next = turned + Math.Round((near - turned) / moonPeriodSeconds) * moonPeriodSeconds;
                double off = next - shift;
                if (Math.Abs(off) < SettledSeconds)
                    return new MoonWindowTurn { TurnDegrees = a.PsiDeg, ShiftSeconds = next };
                // Back where it was the round before last: it goes round these two for ever.
                bool backAndForth = solveFixedAt != null && round > 2 && Math.Abs(next - before) < SettledSeconds;
                double met = round < 4 || solveFixedAt != null ? double.NaN : shift - off * (shift - before) / (off - lastOff);
                before = shift;
                lastOff = off;
                shift = Math.Abs(met - shift) < 0.25 * moonPeriodSeconds ? met : next;
                if (backAndForth)
                    break;
            }
            return solveFixedAt == null ? new MoonWindowTurn { Decline = MoonWindowTurn.ReasonNotSettled }
                : BetweenTwo(wholeDepartureUT, before, shift, moonPeriodSeconds, solveFixedAt);
        }

        /// <summary>
        /// The launch of a window whose rounds go back and forth between two shifts. A flight to several moons takes the
        /// best of many arrivals, and which one that is can change with the launch: from either hour the path then asks
        /// for the other. They are a few degrees of ground apart, so the ship leaves at whichever of the two, or the
        /// hour halfway, bends its path least at the planet's edge. Pure.
        /// </summary>
        private static MoonWindowTurn BetweenTwo(
            double wholeDepartureUT, double one, double other, double periodSeconds, Func<double, MoonTurnAnswer> solveFixedAt)
        {
            var best = new MoonTurnAnswer { Decline = MoonWindowTurn.ReasonNotSettled };
            double bestShift = 0.0;
            foreach (double shift in new[] { 0.5 * (one + other), one, other })
            {
                MoonTurnAnswer a = solveFixedAt(wholeDepartureUT + shift);
                if (!GroundLaunch.IsBetter(a, best))
                    continue;
                best = a;
                bestShift = shift;
            }
            return best.Decline != null
                ? new MoonWindowTurn { Decline = MoonWindowTurn.ReasonNotSettled }
                : new MoonWindowTurn
                {
                    TurnDegrees = OrbitArrivalTurn.Wrap180(bestShift / periodSeconds % 1.0 * 360.0),
                    ShiftSeconds = bestShift, ExitFixed = true,
                };
        }
    }
}
