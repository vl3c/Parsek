using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// Finds the launches of a <see cref="TourPlan"/> (docs/dev/plans/plan-slingshot-missions.md section 2): the
    /// first one that fits, or the best of the years a loop may wait.
    ///
    /// <para>Times are looked at on a grid (<see cref="TourGrid"/>). A way is left as soon as what does not fit is worse
    /// than the bound, which starts a little above what counts as fitting and is raised only when nothing is found.
    /// The grid's best places are then refined, moved to where the ground and the moons stand right, and solved from
    /// edge to edge.</para>
    /// </summary>
    internal sealed class TourSearch
    {
        /// <summary>A launch fits when no corner is larger and the speeds differ by no more in all
        /// (route-and-loop-rules.md, "Rare alignments" line 4).</summary>
        internal const double FitsCornerDeg = 10.0;

        // What a moon out of reach counts for: such a launch does not fit, and is better than none.
        internal const double OutOfReachDeg = 2.0 * FitsCornerDeg;

        /// <summary>The years a loop may wait for a launch that fits, and those of a trip between two planets that line up less
        /// often than once in the first (Jool and Eeloo: every 34 years).</summary>
        internal const double WaitYears = 20.0, WaitYearsSlow = 30.0;

        /// <summary>A ground tie is met when the ground stands this near, degrees: a metre or so at Kerbin's equator. So is the
        /// one moon of a piece without a ground: some twenty metres of the way of the Mun.</summary>
        internal const double GroundExactDeg = 1e-4;
        // How near the part of a lap flown is to the angle the pieces are turned apart by.
        private const double PartOfALapExactSeconds = 1e-4;

        /// <summary>On a flight that stays at every planet on its way each arc takes its flown time to within the first of these
        /// shares, and in a window where nothing fits that way to within the next (route-and-loop-rules.md G7). Any time will
        /// do only once no window has a launch: one three times as long comes home after the ship of the next window. It is
        /// looked for a little nearer, for the ground moves it.</summary>
        internal static readonly double[] NearFlownTime = { 0.20, 0.30, 0.45, double.PositiveInfinity };
        private const double LookedForNearer = 0.01;
        internal static readonly double[] AnyTime = { double.PositiveInfinity };

        private double FirstBound => 2.0 * plan.Limits.CleanLaunch;
        private double LastBound => 60.0 * plan.Limits.CleanLaunch;
        private const double SpeedPerDegreeTooMuch = 200.0;
        private const double BestWithinLaps = 0.15;  // of the launch planet: two launches nearer than this are one

        private readonly TourAimer aimer;
        private readonly TourPlan plan;
        private readonly TourGrid grid;
        internal TourAimer Aimer => aimer;

        /// <param name="from">Set for a ship that parts from another one: its first time and turn are that one's.</param>
        internal TourSearch(TourPlan plan, ITourBodies bodies, double stepsPerLap = TourGrid.StepsPerLap, double[] shares = null, TourParting from = null)
        {
            this.shares = shares ?? (plan.StaysAtEach ? NearFlownTime : AnyTime);
            this.plan = plan;
            aimer = new TourAimer(plan, bodies, from);
            grid = new TourGrid(plan, aimer, stepsPerLap);
        }

        /// <summary>How long a loop of the plan waits for a launch that fits, seconds.</summary>
        internal double WaitSeconds(double homeYearSeconds)
        {
            bool slow = false;
            for (int a = 0; a < plan.Arcs.Count; a++)
                slow |= plan.Arcs[a].Stay == null && Math.Abs(1.0 / aimer.Planets[a].LapSeconds - 1.0 / aimer.Planets[a + 1].LapSeconds)
                    * WaitYears * homeYearSeconds < 1.0 && aimer.Planets[a].Name != aimer.Planets[a + 1].Name;
            return (slow ? WaitYearsSlow : WaitYears) * homeYearSeconds;
        }

        // The search under way: what it was asked, and how far it is.
        private double fromUT, lastUT, untilUT, bound;
        private long first;
        private int near, at;
        // The times of one window are looked at after another, each with the shares of the flown time in turn.
        private int perWindow, windowStart, windowEnd, share, bestShare;
        private readonly double[] shares;
        private double[] cost;
        private List<TourGrid.Way>[] ways;
        private TourAim best;
        // On a trip between two planets that passes no other: the time between two windows, else 0.
        private double betweenWindows;
        /// <summary>True when what is found is the best of one window, and later ones may have a better one.</summary>
        internal bool TakesTheBestOfAWindow => betweenWindows > 0.0;
        private bool bestIsAtTheStart;
        // The launch being made exact, a piece of the work at a time.
        private IEnumerator<TourAim> refining;

        /// <summary>Two launches nearer than this are one: a search from so much after a launch finds another.</summary>
        internal double OneLaunchSeconds => near * grid.Step[0];

        /// <summary>The launch found, null while the search runs and when no path exists at all.</summary>
        internal TourAim Found { get; private set; }

        /// <summary>
        /// Asks for the next launch that leaves the first planet at or after <paramref name="fromUT"/>: on a flight that
        /// passes others the first that fits, else the best within <paramref name="waitSeconds"/>; on any other the
        /// best of the first window that has one. <see cref="Step"/> does the work.
        /// </summary>
        internal void Start(double fromUT, double waitSeconds)
        {
            if (aimer.StartIsGiven)
            {
                fromUT = aimer.StartsUT;
                waitSeconds = 0.0;
            }
            double lap = aimer.Planets[0].LapSeconds;
            betweenWindows = plan.IsDirect && !plan.PassesOthers && !aimer.StartIsGiven ? TourGrid.Synodic(lap, aimer.Planets[1].LapSeconds) : 0.0;
            untilUT = fromUT + waitSeconds;
            if (betweenWindows > 0.0)
                waitSeconds = Math.Min(waitSeconds, 1.05 * betweenWindows);
            this.fromUT = fromUT;
            first = (long)Math.Ceiling(fromUT / grid.Step[0]);
            near = Math.Max(1, (int)Math.Round(BestWithinLaps * lap / grid.Step[0]));
            int count = aimer.StartIsGiven ? 1 : Math.Max(2, (int)Math.Ceiling(waitSeconds / grid.Step[0]));
            cost = new double[count];
            ways = new List<TourGrid.Way>[count];
            bound = plan.PassesOthers ? FirstBound : double.PositiveInfinity;
            perWindow = plan.StaysAtEach && plan.PassesOthers
                ? Math.Max(near, (int)Math.Ceiling(TourGrid.Synodic(lap, aimer.Planets[1].LapSeconds) / grid.Step[0])) : count;
            LookAt(0, perWindow, 0);
            best = Found = null;
            lastUT = fromUT + waitSeconds;
            // With nothing to arrive at any time will do at which the ground and the moons stand right.
            refining = plan.Arcs.Count == 0 ? MakeExact(new[] { fromUT }, fromUT).GetEnumerator() : null;
        }

        private void LookAt(int start, int end, int share)
        {
            this.share = share;
            aimer.TimeShare = shares[share] - LookedForNearer;
            grid.Forget();
            at = windowStart = start;
            windowEnd = Math.Min(end, cost.Length);
            for (int i = 0; i < cost.Length; i++)
                cost[i] = double.PositiveInfinity;
        }

        /// <summary>A few milliseconds of work: one time of leaving looked at, or a part of what makes a launch exact.
        /// True when the search is over.</summary>
        internal bool Step()
        {
            if (refining != null)
            {
                bool ended = !refining.MoveNext();
                TourAim aim = ended ? null : refining.Current;
                if (!ended && aim == null)
                    return false;
                refining = null;
                if (aim != null && plan.PassesOthers && Fits(aim))
                {
                    Found = aim;
                    return true;
                }
                // Of two that do not fit the one nearer to the flown time is better. The next window is not this one's
                // cheaper launch, unless the best of this window was over when the search began.
                if (aim != null && best != null && !bestIsAtTheStart && Fits(best) && betweenWindows > 0.0
                    && aim.AnchorUT[0] - best.AnchorUT[0] > 0.5 * betweenWindows)
                    aim = null;
                if (aim != null && (best == null || (plan.KeepsItsMoonsInReach && best.StepsAtAMoon != aim.StepsAtAMoon ? best.StepsAtAMoon
                        : Fits(aim) || share == bestShare ? Score(aim) < Score(best) : share < bestShare)))
                {
                    best = aim;
                    bestShare = share;
                    bestIsAtTheStart = aim.AnchorUT[0] - fromUT < 0.1 * grid.Step[0];
                }
                if (plan.Arcs.Count == 0)
                {
                    // That was the best of one lap of the slowest moon.
                    double nextUT = aim != null ? aim.AnchorUT[0] + plan.MostSiteShiftSeconds + 1.0 : double.PositiveInfinity;
                    if (nextUT < lastUT)
                    {
                        refining = MakeExact(new[] { nextUT }, nextUT).GetEnumerator();
                        return false;
                    }
                    Found = best;
                    return true;
                }
            }
            else
            {
                if (at < windowEnd && !grid.LookOnward(first + windowStart, first + at, bound))
                    return false;
                if (at < windowEnd)
                    cost[at] = grid.CheapestFrom(first + at, bound, out ways[at]);
                // A time is judged once all those near it are known.
                int judged = at++ - near;
                if (judged >= windowStart && !double.IsPositiveInfinity(cost[judged]) && IsLowest(cost, judged, near))
                {
                    refining = Refine(ways[judged], fromUT);
                    return false;
                }
            }
            if (at < windowEnd + near)
                return false;
            if (!(best != null && Fits(best)))
            {
                if (share < shares.Length - 2)
                    LookAt(windowStart, windowEnd, share + 1);
                else if (windowEnd < cost.Length)
                    LookAt(windowEnd, windowEnd + perWindow, 0);
                else if (share < shares.Length - 1)
                    LookAt(0, cost.Length, shares.Length - 1);
                if (at < windowEnd)
                    return false;
            }
            if (best == null && betweenWindows > 0.0 && lastUT < untilUT)
            {
                // No launch of this window can be made exact: on to the next one, over the last times once more, whose
                // neighbours were not known.
                double onwardUT = lastUT - Math.Min(near * grid.Step[0], 0.5 * (lastUT - fromUT));
                Start(onwardUT, untilUT - onwardUT);
                return false;
            }
            Found = best;
            if (best != null || double.IsPositiveInfinity(bound))
                return true;
            // Nothing at all below the bound: once more over all the years, for whatever there is.
            bound = bound > LastBound ? double.PositiveInfinity : 2.0 * bound;
            if (windowStart == 0)
                grid.ForgetWaysOn();
            else
                LookAt(0, cost.Length, shares.Length - 1);
            at = 0;
            return false;
        }

        /// <summary>The whole search at once; null when no path exists at all.</summary>
        internal TourAim Next(double fromUT, double waitSeconds)
        {
            Start(fromUT, waitSeconds);
            while (!Step())
            {
            }
            return Found;
        }

        internal static bool Fits(TourAim aim) => aim.CornerDeg <= FitsCornerDeg && aim.SpeedMisfit <= aim.Limits.CleanLaunch;

        // What a launch costs, m/s: the speeds that do not fit, and what its corner is above the one that still fits, so
        // that of two launches as fast the one without a sharp corner wins.
        internal static double Score(TourAim aim)
            => aim.SpeedMisfit + SpeedPerDegreeTooMuch * Math.Max(0.0, aim.CornerDeg - 0.95 * FitsCornerDeg);

        private static bool IsLowest(double[] cost, int at, int near)
        {
            for (int j = Math.Max(0, at - near); j <= Math.Min(cost.Length - 1, at + near); j++)
                if (cost[j] < cost[at] || (cost[j] == cost[at] && j < at))
                    return false;
            return true;
        }

        // ------------------------------------------------------------------ one launch made exact

        // The times that stay where they are: none, but for the start of a ship that parts from another one.
        private bool[] HeldAtFirst(int n)
        {
            var held = new bool[n];
            held[0] = aimer.StartIsGiven;
            return held;
        }

        // Ends with the launch, or with null when it comes to nothing; null too after each part of the work. What an arc
        // costs on the grid is a guess, so while nothing fits the other kinds of arc are tried from the same times, and then
        // the other ways that leave there. The grid is hardly off for one arc alone.
        private IEnumerator<TourAim> Refine(List<TourGrid.Way> ways, double fromUT)
        {
            int n = ways[0].Times.Length, kinds = 1 << (n - 1), all = plan.IsDirect ? kinds : kinds + ways.Count - 1;
            TourAim found = null;
            for (int tried = 0; tried < all && !(found != null && Fits(found)); tried++)
            {
                int others = tried < kinds ? tried : 0;
                TourGrid.Way way = ways[Math.Max(0, tried - kinds + 1)];
                bool turnsAStay = false;
                for (int a = 0; a < n - 1; a++)
                    turnsAStay |= (plan.Arcs[a].Stay != null || plan.Arcs[a].Burn != null) && (others >> a & 1) != 0;
                if (turnsAStay)
                    continue;
                var unrolled = (bool[])way.Unrolled.Clone();
                double[] times = grid.TimesOf(way);
                for (int a = 0; a < unrolled.Length; a++)
                    unrolled[a] ^= (others >> a & 1) != 0;
                var burns = (BurnPlace[])way.Burns?.Clone();
                double Rough(double[] t) => burns != null ? aimer.RoughCost(t, unrolled, burns) : aimer.RoughCost(t, unrolled);
                foreach (bool _ in Descend(times, Rough, HeldAtFirst(n), 1.0, fromUT))
                    yield return null;
                // On a flight past others only a launch that fits is worth the work: this one is one of many.
                double rough = Rough(times);
                if (tried > 0 && (plan.PassesOthers && rough > plan.Limits.CleanLaunch || found != null && rough >= Score(found)))
                    continue;
                foreach (TourAim part in MakeExact(times, fromUT, burns))
                    if (part == null)
                        yield return null;
                    else if (found == null || Score(part) < Score(found))
                        found = part;
            }
            if (found != null)
                yield return found;
        }

        // Ends with the launch near these times, if there is one; null after each part of the work.
        private IEnumerable<TourAim> MakeExact(double[] times, double fromUT, BurnPlace[] burns = null)
        {
            int n = times.Length;
            bool[] held = HeldAtFirst(n);
            Vector3d[] hinges = aimer.ChooseHinges(times, burns: burns);
            foreach (bool _ in Fit(times, hinges, false, burns, held, 0.25, fromUT))
                yield return null;
            // An arc of nearly half a lap flies in quite another plane from edge to edge than from middle to middle, and
            // its best times are days off: what fits only between the middles is moved on with the edges counted.
            TourAim atTheEdges = aimer.Aim(times, hinges, true, burns: burns);
            bool edges = atTheEdges != null && !Fits(atTheEdges);
            if (edges)
                foreach (bool _ in Fit(times, hinges, true, burns, held, 0.5, fromUT))
                    yield return null;
            bool tied = false;
            for (int i = 0; i < n; i++)
                tied |= plan.Pieces[i].Ties.Count > 0 || (i < n - 1 && plan.IsInOrbit(i));
            for (int round = 0; tied && round < 3; round++)
            {
                for (int i = 0; i < n; i++)
                    if (plan.Pieces[i].Ties.Count > 0 && !Follows(i))
                    {
                        TourAim now = aimer.Aim(times, hinges, edges, burns: burns);
                        if (now == null)
                            yield break;
                        times[i] += ToTies(i, times[i], now.TurnDeg[i], EarliestUT(i, times, fromUT));
                        held[i] = true;
                    }
                for (int a = 0; a < n - 1; a++)
                    if (plan.IsInOrbit(a))
                    {
                        TourAim now = aimer.Aim(times, hinges, edges, burns: burns);
                        if (now == null)
                            yield break;
                        ToTheLap(a, times, now);
                        held[a] = held[a + 1] = true;
                    }
                yield return null;
                hinges = aimer.ChooseHinges(times, burns: burns);
                foreach (bool _ in Fit(times, hinges, edges, burns, held, 0.25, fromUT))
                    yield return null;
            }
            TourAim aim = null;
            for (int bent = 0; bent < 2 && aim == null; bent++)
                foreach (TourAim part in OntoTheGround(
                    (double[])times.Clone(), bent == 0 ? hinges : aimer.ChooseHinges(times, everyArcBends: true, burns: burns), burns))
                    if ((aim = part) == null)
                        yield return null;
            for (int i = 0; aim != null && i < n; i++)
                if (held[i] && !Follows(i) && aim.AnchorUT[i] < EarliestUT(i, aim.AnchorUT, fromUT))
                {
                    // Its ground came right a few seconds too early: the next day of the piece, and whole laps from it.
                    times = (double[])aim.AnchorUT.Clone();
                    times[i] += ToTies(i, times[i], aim.TurnDeg[i], EarliestUT(i, times, fromUT) + 1.0);
                    for (int a = 0; a < n - 1; a++)
                        if (plan.IsInOrbit(a))
                            ToTheLap(a, times, aim);
                    foreach (TourAim part in OntoTheGround(times, aim.Hinge, aim.Burns))
                        if ((aim = part) == null)
                            yield return null;
                }
            if (aim != null && ComesInFromAnotherSide(aim))
                foreach (TourAim part in FromTheNearestSide(aim))
                    if ((aim = part) == null)
                        yield return null;
            if (aim != null && plan.LowOrbit != null && plan.LowOrbit.WholeLaps)
                foreach (TourAim part in OntoTheSite(aim))
                    if ((aim = part) == null)
                        yield return null;
            if (aim == null || aim.AnchorUT[0] < fromUT - plan.MostSiteShiftSeconds || !aimer.InOrder(aim.AnchorUT)
                || aimer.WorstTimeShare(aim.AnchorUT) > shares[share] || !aimer.TryWaitInLowOrbit(aim))
                yield break;
            for (int i = 0; i < n; i++)
                aim.CornerDeg = Math.Max(aim.CornerDeg, aimer.WorstMoonMissDeg(i, aim.AnchorUT[i], aim.TurnDeg[i]));
            aim.StepsAtAMoon = aimer.StepsAtAMoon(aim);
            if (!aimer.ReachesItsMoons(aim))
                aim.CornerDeg = Math.Max(aim.CornerDeg, OutOfReachDeg);
            yield return aim;
        }

        private const double SideStepDeg = 5.0;
        // The days looked at to either side: in so many laps of the moon every place of it comes by on some day of its ground.
        private const double LapsSought = 1.5;

        // The end of a flight past a moon of its home, or of a ship that parted from one (its own way may begin past that moon), at a moon that does not stand
        // alike all round (Gilly), where the way in does not lead to it.
        private bool ComesInFromAnotherSide(TourAim aim)
        {
            int end = plan.Pieces.Count - 1;
            return plan.KeepsItsMoonsInReach && (plan.PassesAMoonAtHome || aimer.StartIsGiven) && plan.IsDirect && plan.AimsAtItsLastMoon && !aimer.ReachesItsMoon(end, aim.AnchorUT[end], aim.TurnDeg[end]);
        }

        // Ends with the launch that comes in turned by as little more as it takes to have the moon in reach, or with null. The corner is at the planet's
        // edge, as on a flight that passes no moon at home (ReaimPlaybackResolver.MoonArrival).
        private IEnumerable<TourAim> FromTheNearestSide(TourAim aim)
        {
            int end = plan.Pieces.Count - 1;
            TourPiece piece = plan.Pieces[end];
            int exact = piece.Ties.FindIndex(tie => tie.IsExact);
            TourTie comes = piece.Ties[Math.Max(exact, 0)];
            double lap = aimer.Bodies.Find(piece.Ties.Find(tie => !tie.IsExact).Body).LapSeconds;
            double day = exact >= 0 ? comes.ComesBackSeconds(aimer.Bodies.Find(comes.Body)) : lap;
            int days = Math.Max(1, (int)(LapsSought * lap / Math.Abs(day)));
            for (double off = SideStepDeg; off <= 180.0; off += SideStepDeg)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    double turn = TourAimer.Wrap180(aim.TurnDeg[end] + side * off), was = aim.AnchorUT[end];
                    double lag = exact >= 0 ? aimer.ExactLagDeg(end, comes, was, turn) : aimer.MoonLagDeg(end, comes, was, turn);
                    for (int k = 0; k <= 2 * days; k++)
                    {
                        // The nearest day first, then the ones before and after it in turn.
                        double at = was + (lag / 360.0 + ((k & 1) != 0 ? -(k + 1) / 2 : k / 2)) * day;
                        if (!LeadsToItsMoon(end, at, turn))
                            continue;
                        var times = (double[])aim.AnchorUT.Clone();
                        times[end] = at;
                        TourAim found = null;
                        foreach (TourAim part in OntoTheGround(times, aim.Hinge, aim.Burns, endOffDeg: side * off))
                            if ((found = part) == null)
                                yield return null;
                        if (found != null && LeadsToItsMoon(end, found.AnchorUT[end], found.TurnDeg[end]))
                        {
                            yield return found;
                            yield break;
                        }
                    }
                }
                yield return null;
            }
            // With a stop before it the search for that one goes on to another time of this window.
            yield return plan.WayThere != null ? aim : null;
        }

        private bool LeadsToItsMoon(int piece, double anchorUT, double turnDeg)
            => aimer.WorstMoonMissDeg(piece, anchorUT, turnDeg) <= 0.95 * FitsCornerDeg && aimer.ReachesItsMoon(piece, anchorUT, turnDeg);

        // Ends with a launch whose whole laps in the low orbit end just as the ship has to leave it, or with null: the way out is
        // turned a little off its best direction and flown when the moon stands there, which moves the ground several times as far.
        private IEnumerable<TourAim> OntoTheSite(TourAim aim)
        {
            TourBody planet = aimer.Bodies.Find(plan.LaunchGround.Value.Body), moon = aimer.Bodies.Find(plan.Pieces[0].Ties[0].Body);
            double moonRate = TourAimer.BearingRateDeg(moon), slope = 1.0 - 360.0 / planet.DaySeconds / moonRate;
            double turned = 0.0;
            int laps = -1;
            double off = aimer.SiteOffDeg(aim, ref laps);
            for (int pass = 0; pass < 20 && Math.Abs(off) > GroundExactDeg; pass++)
            {
                double by = -off / slope, was = off;
                turned += by;
                var times = (double[])aim.AnchorUT.Clone();
                times[0] += by / moonRate;
                Vector3d[] hinges = aim.Hinge;
                BurnPlace[] burns = aim.Burns;
                aim = null;
                foreach (TourAim part in OntoTheGround(times, hinges, burns, turned))
                    if ((aim = part) == null)
                        yield return null;
                if (aim == null)
                    yield break;
                off = aimer.SiteOffDeg(aim, ref laps);
                if (off != was)
                    slope = (off - was) / by;
            }
            aim.LowOrbit = laps > 0 ? plan.LowOrbit.Laps(laps) : null;
            yield return Math.Abs(off) <= GroundExactDeg ? aim : null;
        }

        // The earliest a piece may be flown: the first one when the loop allows it, one after a stay when that is as
        // short as it can be, but for the rounding of late game times.
        private double EarliestUT(int i, double[] times, double fromUT)
            => i == 0 ? fromUT : plan.Arcs[i - 1].Stay != null
                ? times[i - 1] + plan.LeastGap(i - 1) - TourAimer.StayRoundsSeconds : double.NegativeInfinity;

        // Of two pieces with laps between them one has its own time and the other is whole laps from it: the one with the
        // ground or the station, else the first.
        private bool Follows(int i)
        {
            bool HasItsTime(int piece) => plan.Pieces[piece].Ties.Exists(tie => tie.IsExact);
            if (i > 0 && plan.IsInOrbit(i - 1))
                return !HasItsTime(i);
            return i < plan.Arcs.Count && plan.IsInOrbit(i) && HasItsTime(i + 1);
        }

        // Makes stay a whole laps longer or shorter than recorded: those nearest to the time it is given, or of the laps
        // until its moons are back those at which they stand best. Out of a round orbit with the part of a lap that the pieces are
        // turned apart by.
        private void ToTheLap(int a, double[] times, TourAim aim)
        {
            TourStay stay = plan.Arcs[a].Stay;
            double recorded = plan.RecordedGap(a) + plan.PartOfALapSeconds(a, aim);
            long least = -(long)Math.Round(stay.MostCutSeconds / stay.LapSeconds);
            long near = Math.Max(least, (long)Math.Round((times[a + 1] - times[a] - recorded) / stay.LapSeconds)), best = near;
            int moves = Follows(a) ? a : a + 1;
            double lap = 0.0, fewest = double.PositiveInfinity;
            foreach (TourTie tie in plan.Pieces[moves].Ties)
                if (!tie.IsExact)
                    lap = Math.Max(lap, aimer.Bodies.Find(tie.Body).LapSeconds);
            long either = (long)Math.Ceiling(0.5 * lap / stay.LapSeconds);
            double At(long laps) => moves == a ? times[a + 1] - recorded - laps * stay.LapSeconds : times[a] + recorded + laps * stay.LapSeconds;
            for (long laps = Math.Max(least, near - either); laps <= near + either; laps++)
            {
                double miss = aimer.WorstMoonMissDeg(moves, At(laps), aim.TurnDeg[moves]) + 1e-9 * Math.Abs((double)(laps - near));
                if (!(miss < fewest))
                    continue;
                fewest = miss;
                best = laps;
            }
            times[moves] = At(best);
        }

        private const int BurnStepsPerTime = 6;

        // Moves one time after the other by a share of its grid step that halves, as long as less is left over; stops
        // for a breath after each time.
        private IEnumerable<bool> Descend(double[] times, Func<double[], double> costOf, bool[] held, double from, double fromUT)
        {
            double cost = costOf(times);
            for (double s = from; s > 5e-4; s *= 0.5)
                for (int again = 0; again < 8; again++)
                {
                    double before = cost;
                    for (int i = 0; i < times.Length; i++)
                    {
                        for (int sign = -1; !held[i] && sign <= 1; sign += 2)
                        {
                            double was = times[i];
                            times[i] = was + sign * s * grid.Step[i];
                            double c = i == 0 && times[0] < fromUT ? double.PositiveInfinity : costOf(times);
                            if (c < cost)
                                cost = c;
                            else
                                times[i] = was;
                        }
                        yield return true;
                    }
                    if (!(cost < before))
                        break;
                }
        }

        // Moves the times to where the solved arcs fit best, and ends with the burns where these want them.
        private IEnumerable<bool> Fit(double[] times, Vector3d[] hinges, bool edgeToEdge, BurnPlace[] burns, bool[] held, double from, double fromUT)
        {
            foreach (bool _ in Descend(times, t => Cost(t, hinges, edgeToEdge, burns), held, from, fromUT))
                yield return true;
            if (burns != null)
                aimer.TryMoveTheBurns(times, hinges, burns, TourAimer.CloseSteps);
        }

        // The burns go with the times: for each they are moved from where they were to where they fit best.
        private double Cost(double[] times, Vector3d[] hinges, bool edgeToEdge, BurnPlace[] burns)
        {
            if (!aimer.InOrder(times) || burns != null && !aimer.TryMoveTheBurns(times, hinges, burns, BurnStepsPerTime))
                return double.PositiveInfinity;
            TourAim aim = aimer.Aim(times, hinges, edgeToEdge, burns: burns);
            return aim != null ? Score(aim) + aimer.OffTimeCost(times) : double.PositiveInfinity;
        }

        // How much later (or earlier) piece i has to be flown for its ground, and with that as nearly as it
        // goes for its moons: the ground first, and of the days it is right on the one the moons like best. Not to
        // before earliestUT.
        private double ToTies(int i, double anchorUT, double turnDeg, double earliestUT)
        {
            TourPiece piece = plan.Pieces[i];
            double lap = 0.0, shortestLap = double.PositiveInfinity;
            TourTie? ground = null;
            foreach (TourTie tie in piece.Ties)
            {
                TourBody body = aimer.Bodies.Find(tie.Body);
                if (tie.IsExact)
                {
                    ground = ground ?? tie;
                    continue;
                }
                lap = Math.Max(lap, body.LapSeconds);
                shortestLap = Math.Min(shortestLap, body.LapSeconds);
            }
            double first = 0.0, by;
            int count;
            if (ground.HasValue)
            {
                double day = ground.Value.ComesBackSeconds(aimer.Bodies.Find(ground.Value.Body));
                first = aimer.ExactLagDeg(i, ground.Value, anchorUT, turnDeg) / 360.0 * day;
                by = Math.Abs(day);
                count = (int)(0.5 * lap / by);
            }
            else
            {
                by = shortestLap / 72.0;
                count = (int)Math.Ceiling(0.5 * lap / by);
            }
            // As many more later as fall away before the earliest time.
            int tooEarly = double.IsNegativeInfinity(earliestUT) ? 0
                : Math.Max(0, (int)Math.Ceiling((earliestUT - anchorUT - first) / by + count));
            double best = first, least = double.PositiveInfinity;
            for (int k = -count + tooEarly; k <= count + tooEarly; k++)
            {
                double miss = aimer.WorstMoonMissDeg(i, anchorUT + first + k * by, turnDeg) + 1e-9 * Math.Abs((double)k);
                if (!(miss < least))
                    continue;
                least = miss;
                best = first + k * by;
            }
            for (double s = 0.5 * by; !ground.HasValue && s > 1.0; s *= 0.5)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    double miss = aimer.WorstMoonMissDeg(i, anchorUT + best + sign * s, turnDeg);
                    if (!(miss < least))
                        continue;
                    least = miss;
                    best += sign * s;
                }
            return best;
        }

        // True for a moon that alone says when its piece is flown: no ground, no other moon, no laps from another piece's time.
        private bool IsItsOnlyTie(int i, TourTie tie)
            => plan.Pieces[i].Ties.TrueForAll(other => !other.IsExact && other.Body == tie.Body) && !Follows(i);

        // Ends with the edge-to-edge aim with every ground exactly in place; null after each part of the work, and only
        // null when that cannot be reached. The turn of a
        // piece hardly changes within one of its days, so a step by the ground's lag comes nearer each time.
        // On a body that turns about as slowly as the turn itself changes the step is taken from the last two.
        private IEnumerable<TourAim> OntoTheGround(double[] times, Vector3d[] hinges, BurnPlace[] burns, double homeOffDeg = 0.0, double endOffDeg = 0.0)
        {
            int n = times.Length;
            var lastTime = new double[n];
            var lastLag = new double[n];
            var gap = new double[n];
            for (int a = 0; a < n - 1; a++)
                gap[a] = times[a + 1] - times[a];
            for (int pass = 0; pass < 40; pass++)
            {
                TourAim aim = aimer.Aim(times, hinges, true, homeOffDeg, burns, endOffDeg);
                if (aim == null)
                    yield break;
                bool exact = true;
                for (int i = 0; i < n; i++)
                    foreach (TourTie tie in plan.Pieces[i].Ties)
                    {
                        if (!tie.IsExact && !IsItsOnlyTie(i, tie))
                            continue;
                        double lag = tie.IsExact ? aimer.ExactLagDeg(i, tie, times[i], aim.TurnDeg[i])
                            : aimer.MoonLagDeg(i, tie, times[i], aim.TurnDeg[i]);
                        exact &= Math.Abs(lag) <= GroundExactDeg;
                        double day = tie.ComesBackSeconds(aimer.Bodies.Find(tie.Body));
                        double move = lag / 360.0 * day;
                        if (pass > 0 && times[i] != lastTime[i])
                        {
                            double slope = (lag - lastLag[i]) / (times[i] - lastTime[i]);
                            double secant = -lag / slope;
                            if (Math.Abs(secant) < 0.6 * Math.Abs(day))
                                move = secant;
                        }
                        lastTime[i] = times[i];
                        lastLag[i] = lag;
                        if (Math.Abs(lag) > GroundExactDeg)
                            times[i] += move;
                        break;
                    }
                // Laps stay whole, and a part of one goes with the turns.
                for (int a = 0; a < n - 1; a++)
                {
                    if (!plan.IsInOrbit(a))
                        continue;
                    if (plan.Arcs[a].Stay.Round.HasValue || plan.Arcs[a].Stay.Left != null)
                    {
                        double part = plan.RecordedGap(a) + plan.PartOfALapSeconds(a, aim), lap = plan.Arcs[a].Stay.LapSeconds;
                        double was = gap[a], laps = Math.Round((was - part) / lap);
                        gap[a] = part + laps * lap;
                        if (gap[a] < plan.LeastGap(a) - TourAimer.StayRoundsSeconds)
                            gap[a] += lap;
                        exact &= Math.Abs(gap[a] - was) <= PartOfALapExactSeconds;
                        if (exact)
                            continue;
                    }
                    if (Follows(a))
                        times[a] = times[a + 1] - gap[a];
                    else
                        times[a + 1] = times[a] + gap[a];
                }
                yield return exact ? aim : null;
                if (exact)
                    yield break;
            }
        }
    }
}
