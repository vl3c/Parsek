using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The one up-front wait search (docs/dev/plans/plan-one-wait-schedule.md section 4). The
    // strict meetings cut a run into legs: a leg is the places after the meeting before it, up to
    // the last place that moves its own. The first leg holds the launch and is searched as the
    // station ladder searches today (MissionRelaunchSchedule.LadderScan, same order, cap and
    // arithmetic); every later leg takes the soonest pass of the object it meets, and a leg with no
    // fit sends the search back to the next candidate of the leg before.
    //
    // The error at a meeting is the wrapped sum of every wait before it plus the difference
    // between its own bias and the launch grid's. Pure: no clock, no random, no shared state.
    internal static class WaitPlanSolver
    {
        /// <summary>The most candidates one search judges.</summary>
        internal const int MaxTries = 200000;

        internal const string NoFit = "no-fit";
        internal const string BudgetSpent = "try-budget-spent";
        internal const string StartNotRead = "start-not-read";
        internal const string MeetingNotRead = "meeting-not-read";
        internal const string TwoMeetingsOneWait = "two-meetings-one-wait";
        internal const string MoonAndStation = "moon-and-station";
        internal const string PlaceNotRead = "place-not-read";
        internal const string PlaceOverlaps = "place-overlaps";
        internal const string PlaceHoldsMeeting = "meeting-inside-the-place";

        // A meeting this close to a place's edge is outside it.
        private const double EdgeSeconds = 1e-3;
        // A wait this much short of nothing is nothing, never a whole period.
        private const double WaitSlackSeconds = 1e-6;
        // First docks this close together are one dock, and the launch decides.
        private const double DockKeySeconds = 1e-4;

        /// <summary>
        /// The launch of a run that comes due at <paramref name="dueUT"/> and every wait in it:
        /// not before <paramref name="notBeforeUT"/> (the build's clock; a fit between due and it
        /// still says the run waits, as today) and strictly after <paramref name="afterUT"/> (the
        /// previous launch), either not a number for none. False with
        /// <see cref="WaitChoice.Why"/> when nothing fits. The same inputs give the same bits.
        /// </summary>
        internal static bool TrySolve(WaitPlanInput input, double dueUT, double notBeforeUT, double afterUT,
            out WaitChoice choice, out double launchUT)
        {
            var search = new Search(input);
            string why = search.Prepare(dueUT);
            if (why == null)
            {
                double earliest = notBeforeUT > dueUT ? notBeforeUT : dueUT;
                why = search.Run(dueUT, earliest, afterUT) ? null : search.Spent ? BudgetSpent : NoFit;
            }
            launchUT = why == null ? search.LaunchUT : double.NaN;
            choice = search.Describe(why);
            if (why == BudgetSpent && !MissionPeriodicity.SuppressLogging)
                ParsekLog.InfoRateLimited("MissionPeriodicity", "wait-plan-budget." + input.Tag,
                    "wait plan: mission=" + input.Tag + " due=" + dueUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " no launch: " + MaxTries.ToString(CultureInfo.InvariantCulture) + " tries spent", 60.0);
            return why == null;
        }

        // One combination of the counted places of a leg.
        private struct Combo
        {
            public long[] Steps;
            public double Seconds;
            public double AbsSeconds;
        }

        private sealed class Leg
        {
            public int[] Counted;
            // Positions in Counted, the kind that decides a tie first in front.
            public int[] ByRank;
            public int[] Meetings;
            // The last place of the leg that waits any number of seconds, -1 for none: solved in
            // closed form against the first meeting.
            public int Solve = -1;
            public double SolveMin, SolveMax;
            // The seconds of the places that wait any number and are not solved: their least.
            public double RestSeconds;
            public double MostSeconds;
            // Met when a wait can, else let go.
            public bool Soft;
            public ComboStream Stream;
        }

        private sealed class Search
        {
            internal bool Spent;
            internal double LaunchUT = double.NaN;

            private readonly WaitPlanInput input;
            private readonly int placeCount, meetingCount;
            private readonly string[] dropped;
            private readonly long[] steps;
            private readonly double[] seconds;
            private List<Leg> legs;
            private List<Combo> combos;
            private int tries;
            private bool onDestinationGrid;
            private double gridStep, gridBias;

            internal Search(WaitPlanInput input)
            {
                this.input = input;
                placeCount = input.Places?.Count ?? 0;
                meetingCount = input.Meetings?.Count ?? 0;
                dropped = new string[placeCount];
                steps = new long[placeCount];
                seconds = new double[placeCount];
            }

            // ---------------- what can be used ----------------

            // Null, or why the whole plan is refused. A place that cannot be used keeps its
            // recorded wait instead.
            internal string Prepare(double dueUT)
            {
                if (placeCount == 0 || !Finite(input.UT0) || !Finite(dueUT) || !(input.CapSeconds >= 0.0)
                    || !StartReads(input.Places[0]))
                    return StartNotRead;
                bool moon = false, station = false;
                for (int j = 0; j < meetingCount; j++)
                {
                    WaitMeeting m = input.Meetings[j];
                    if (!m.Strict)
                        continue;
                    if (!Finite(m.PeriodSeconds) || m.PeriodSeconds <= 0.0 || !Finite(m.BiasSeconds)
                        || !(m.ToleranceSeconds >= 0.0) || m.AfterPlace < 0 || m.AfterPlace >= placeCount)
                        return MeetingNotRead;
                    moon |= m.Kind == WaitObject.MoonConfiguration;
                    station |= m.Kind == WaitObject.Station;
                }
                if (moon && station)
                    return MoonAndStation;
                double end = double.NegativeInfinity;
                for (int i = 1; i < placeCount; i++)
                {
                    WaitPlace p = input.Places[i];
                    if (p.Kind == WaitKind.StartGrid || p.Kind == WaitKind.FreeStart)
                        return StartNotRead;
                    dropped[i] = WhyDropped(p, i, end);
                    if (dropped[i] != null)
                        continue;
                    end = EndOf(p);
                    if (!IsCounted(p.Kind))
                        seconds[i] = p.MinSeconds;
                }
                BuildLegs(false);
                for (int i = 0; i < legs.Count; i++)
                {
                    if (legs[i].Stream.TooMany)
                        return BudgetSpent;
                    if (OneWaitForTwoPeriods(legs[i]))
                        return TwoMeetingsOneWait;
                }
                return null;
            }

            private static bool StartReads(in WaitPlace p)
            {
                return p.Kind == WaitKind.FreeStart || (p.Kind == WaitKind.StartGrid
                    && Finite(p.StepSeconds) && p.StepSeconds > 0.0 && Finite(p.BiasSeconds));
            }

            private string WhyDropped(in WaitPlace p, int index, double previousEnd)
            {
                double end = EndOf(p);
                bool reads = Finite(p.AtUT) && Finite(end) && end >= p.AtUT;
                if (IsCounted(p.Kind))
                    reads &= Finite(p.StepSeconds) && p.StepSeconds > 0.0
                        && p.MinSteps <= 0 && p.MinSteps >= -p.RecordedSteps && p.MaxSteps >= 0;
                else
                    reads &= Finite(p.MinSeconds) && p.MaxSeconds >= p.MinSeconds
                        && (double.IsNaN(p.EndUT) || p.MinSeconds >= p.AtUT - end); // no more is cut than was flown
                if (!reads)
                    return PlaceNotRead;
                if (p.AtUT < previousEnd - EdgeSeconds)
                    return PlaceOverlaps;
                // A meeting is after every place that moves it and before the others; an instant
                // that is not a number is neither.
                for (int j = 0; j < meetingCount; j++)
                {
                    WaitMeeting m = input.Meetings[j];
                    if (!(m.AfterPlace >= index ? m.UT >= end - EdgeSeconds : m.UT <= p.AtUT + EdgeSeconds))
                        return PlaceHoldsMeeting;
                }
                return null;
            }

            // A wait of any length solved for one meeting cannot serve another period too; with
            // counted laps beside it the search tries every number of them.
            private bool OneWaitForTwoPeriods(Leg leg)
            {
                if (leg.Solve < 0 || leg.Stream.TryGet(1, out _))
                    return false;
                for (int i = 1; i < leg.Meetings.Length; i++)
                    if (input.Meetings[leg.Meetings[i]].PeriodSeconds != input.Meetings[leg.Meetings[0]].PeriodSeconds)
                        return true;
                return false;
            }

            // ---------------- the legs ----------------

            // One leg per place that is the last to move a strict meeting; a run with no strict
            // meeting is one leg, the launch. With `letGoReturn` (the destination's grid) the way
            // back to the start station is met when its own leg can, and never decides.
            private void BuildLegs(bool letGoReturn)
            {
                legs = new List<Leg>();
                int first = 0;
                for (int last = 0; last < placeCount; last++)
                {
                    var firm = new List<int>();
                    var back = new List<int>();
                    for (int j = 0; j < meetingCount; j++)
                    {
                        WaitMeeting m = input.Meetings[j];
                        if (m.Strict && m.AfterPlace == last)
                            (letGoReturn && m.Role == WaitRole.Return ? back : firm).Add(j);
                    }
                    bool soft = firm.Count == 0 && back.Count > 0;
                    if (!soft && firm.Count == 0)
                        continue;
                    legs.Add(MakeLeg(first, last, soft ? back : firm, soft));
                    first = last + 1;
                }
                if (legs.Count == 0)
                    legs.Add(MakeLeg(0, 0, new List<int>(), false));
            }

            private Leg MakeLeg(int first, int last, List<int> meetings, bool soft)
            {
                var leg = new Leg { Meetings = meetings.ToArray(), Soft = soft };
                var counted = new List<int>();
                for (int i = Math.Max(first, 1); i <= last; i++)
                {
                    if (dropped[i] != null)
                        continue;
                    WaitPlace p = input.Places[i];
                    if (IsCounted(p.Kind))
                    {
                        counted.Add(i);
                        leg.MostSeconds += p.MaxSteps * p.StepSeconds;
                        continue;
                    }
                    leg.RestSeconds += p.MinSeconds;
                    if (!(p.MaxSeconds > p.MinSeconds) || (first == 0 && input.Places[0].Kind == WaitKind.FreeStart))
                        continue; // leaving later is better than waiting on the way
                    leg.Solve = i;
                    leg.SolveMin = p.MinSeconds;
                    leg.SolveMax = p.MaxSeconds;
                }
                if (leg.Solve >= 0)
                    leg.RestSeconds -= leg.SolveMin;
                leg.Counted = counted.ToArray();
                leg.ByRank = new int[leg.Counted.Length];
                for (int i = 0; i < leg.ByRank.Length; i++)
                    leg.ByRank[i] = i;
                Array.Sort(leg.ByRank, (a, b) =>
                {
                    int c = input.Places[leg.Counted[a]].Kind.CompareTo(input.Places[leg.Counted[b]].Kind);
                    return c != 0 ? c : a.CompareTo(b);
                });
                leg.Stream = new ComboStream(input.Places, leg.Counted);
                return leg;
            }

            // ---------------- the launch ----------------

            internal bool Run(double due, double earliest, double afterUT)
            {
                if (input.Places[0].Kind == WaitKind.FreeStart)
                    return RunFreeStart(earliest, afterUT);
                gridStep = input.Places[0].StepSeconds;
                gridBias = input.Places[0].BiasSeconds;
                if (RunGrid(due, earliest, afterUT))
                    return true;
                return !Spent && input.FallsBackToDestinationGrid && RunDestinationGrid(earliest, afterUT);
            }

            // The start is solved backwards from the first meeting: the soonest pass, left for as
            // late as can be.
            private bool RunFreeStart(double earliest, double afterUT)
            {
                double from = (earliest > afterUT || !Finite(afterUT) ? earliest : afterUT + EdgeSeconds) - input.UT0;
                seconds[0] = from;
                legs[0].Solve = 0;
                legs[0].SolveMin = from;
                legs[0].SolveMax = from + input.CapSeconds;
                if (legs[0].Meetings.Length > 0 && !SolveFrom(0, 0.0))
                    return false;
                LaunchUT = input.UT0 + seconds[0];
                return true;
            }

            // The launches of today's ladder: the cap decides whether to wait at all, and with one
            // launch in it whose whole chain fits, the preferred one is taken wherever it is.
            private bool RunGrid(double due, double earliest, double afterUT)
            {
                double origin = input.UT0 - gridBias;
                double waitFrom = earliest > due + input.CapSeconds ? earliest : due;
                long k0 = FirstStep(earliest, afterUT, origin, gridStep);
                long k1 = LastStep(waitFrom, origin);
                combos = FirstLegCombos(legs[0]);
                if (combos == null)
                    return false;
                bool gone = false;
                for (long k = FirstStep(waitFrom, afterUT, origin, gridStep); k < k0 && !gone && !Spent; k++)
                    gone = FirstWhoseChainFits(k, k, origin, null) != null;
                if (gone)
                    k1 = LastStep(earliest, origin);
                // A later leg costs far more to search than the first, so with one the launches of
                // the whole cap are put in order before any chain is tried.
                long batch = legs.Count > 1 && input.Order == WaitOrder.DocksSoonest ? k1 - k0 : 0;
                Launch best = null;
                for (long k = k0; (best != null || k <= k1) && !Spent; k += batch + 1)
                {
                    if (best != null && !IsPreferred(BestOf(k, origin), best))
                        break;
                    best = FirstWhoseChainFits(k, k + batch, origin, best) ?? best;
                }
                if (Spent || best == null)
                    return false;
                best.Steps.CopyTo(steps, 0);
                best.Seconds.CopyTo(seconds, 0);
                LaunchUT = best.UT;
                return true;
            }

            // A step's best case is the recorded flight, and it worsens with every step.
            private Launch BestOf(long k, double origin)
            {
                double launchUT = origin + k * gridStep;
                return new Launch { K = k, UT = launchUT, DockKey = DockKey(launchUT, default, legs[0].SolveMin) };
            }

            private long LastStep(double from, double origin)
            {
                double until = from + input.CapSeconds;
                return Finite(until) ? StationLadder.GridFloor(until, origin, gridStep) : long.MaxValue;
            }

            // A launch the ladder could take, with every later wait.
            private sealed class Launch
            {
                public long K;
                public double UT, DockKey, Solved;
                public Combo Laps;
                public long[] Steps;
                public double[] Seconds;
            }

            // When the first meeting would be reached, a lap left out counted like one added (so a
            // run stays as close to the recorded flight as it can). In whole steps of
            // DockKeySeconds: launches that wait for one pass add up to the same instant only within
            // the rounding of a double, and the rounding must not pick between them.
            private double DockKey(double launchUT, in Combo laps, double solved)
            {
                return Math.Round((launchUT + laps.AbsSeconds + (legs[0].RestSeconds + solved)) / DockKeySeconds);
            }

            private bool IsPreferred(Launch a, Launch b)
            {
                if (input.Order == WaitOrder.DocksSoonest && a.DockKey != b.DockKey)
                    return a.DockKey < b.DockKey;
                if (a.UT != b.UT)
                    return a.UT < b.UT;
                int c = CompareChanges(legs[0], a.Laps, b.Laps);
                if (c == 0)
                    c = CompareSigned(a.Laps, b.Laps);
                return c != 0 ? c < 0 : a.Solved < b.Solved;
            }

            // The preferred launch of grid steps from..to whose whole chain fits, null when none is
            // preferred to `best`.
            private Launch FirstWhoseChainFits(long from, long to, double origin, Launch best)
            {
                Leg leg = legs[0];
                var launches = new List<Launch>();
                for (long k = from; k <= to && !Spent; k++)
                {
                    if (best != null && !IsPreferred(BestOf(k, origin), best))
                        break;
                    AddLaunches(k, origin + k * gridStep, best, launches);
                }
                launches.Sort((a, b) => ReferenceEquals(a, b) ? 0 : IsPreferred(a, b) ? -1 : 1);
                for (int i = 0; i < launches.Count && !Spent; i++)
                {
                    Launch launch = launches[i];
                    Take(leg, launch.Laps, launch.Solved);
                    if (!SolveFrom(1, launch.K * gridStep + launch.Laps.Seconds + (leg.RestSeconds + launch.Solved)))
                        continue;
                    steps[0] = launch.K;
                    launch.Steps = (long[])steps.Clone();
                    launch.Seconds = (double[])seconds.Clone();
                    return launch;
                }
                return null;
            }

            // Every launch of grid step k that meets the first leg and is preferred to `best`.
            private void AddLaunches(long k, double launchUT, Launch best, List<Launch> launches)
            {
                Leg leg = legs[0];
                double grid = k * gridStep;
                for (int i = 0; i < combos.Count; i++)
                {
                    Combo laps = combos[i];
                    double solved = leg.Solve >= 0 ? FirstWait(leg, grid + laps.Seconds) : 0.0;
                    // A wait past its limit is a try too, or a cap with no end is never left.
                    if (leg.Solve >= 0 && solved > leg.SolveMax && !Spend())
                        return;
                    for (; leg.Solve < 0 || solved <= leg.SolveMax; solved += input.Meetings[leg.Meetings[0]].PeriodSeconds)
                    {
                        var launch = new Launch { K = k, UT = launchUT, Laps = laps, Solved = solved, DockKey = DockKey(launchUT, laps, solved) };
                        bool preferred = best == null || IsPreferred(launch, best);
                        if (preferred && !Spend())
                            return;
                        bool meets = preferred && Meets(leg, grid + laps.Seconds + (leg.RestSeconds + solved));
                        if (meets)
                            launches.Add(launch);
                        // Without a solved wait the combinations come in the order of preference, so
                        // with no later leg the first that fits is the one.
                        if (leg.Solve < 0 && (!preferred || (meets && legs.Count == 1)))
                            return;
                        if (leg.Solve < 0 || !preferred)
                            break;
                    }
                }
            }

            // Every combination of the first leg, the preferred first; null (budget spent) when
            // there are more than a search may try.
            private List<Combo> FirstLegCombos(Leg leg)
            {
                List<Combo> all = Product(input.Places, leg.Counted, leg.Counted.Length);
                if (all == null)
                {
                    Spent = true;
                    return null;
                }
                bool soonest = input.Order == WaitOrder.DocksSoonest;
                all.Sort((a, b) =>
                {
                    int c = soonest ? a.AbsSeconds.CompareTo(b.AbsSeconds) : 0;
                    if (c == 0)
                        c = CompareChanges(leg, a, b);
                    return c != 0 ? c : CompareSigned(a, b);
                });
                return all;
            }

            // Rung 4: the first station's own grid, which is met exactly by the recorded flight, at
            // its first window whose later legs fit. Everything else met in the first leg is let
            // go, as today.
            private bool RunDestinationGrid(double earliest, double afterUT)
            {
                int[] first = legs[0].Meetings;
                // The way back shares the leg when no place lies between them; it is never the grid.
                int i = Math.Max(0, Array.FindIndex(first, j => input.Meetings[j].Role != WaitRole.Return));
                if (first.Length == 0 || input.Meetings[first[i]].Kind != WaitObject.Station)
                    return false;
                WaitMeeting met = input.Meetings[first[i]];
                BuildLegs(true);
                Leg leg = legs[0];
                double rest = leg.RestSeconds + (leg.Solve >= 0 ? leg.SolveMin : 0.0);
                gridStep = met.PeriodSeconds;
                gridBias = met.BiasSeconds + rest;
                onDestinationGrid = true;
                Take(leg, default, leg.SolveMin);
                double origin = input.UT0 - gridBias;
                long k0 = FirstStep(earliest, afterUT, origin, gridStep);
                long k1 = LastStep(earliest, origin);
                for (long k = k0; k == k0 || k <= k1; k++)
                {
                    if (!Spend())
                        return false;
                    if (!SolveFrom(1, k * gridStep + rest))
                        continue;
                    steps[0] = k;
                    LaunchUT = origin + k * gridStep;
                    return true;
                }
                return false;
            }

            // ---------------- the later legs ----------------

            // Fits legs `index` and on after `sum` seconds of waits (the launch's included).
            private bool SolveFrom(int index, double sum)
            {
                if (index >= legs.Count)
                    return true;
                Leg leg = legs[index];
                if (leg.Solve >= 0 ? SolveAnyLength(index, leg, sum) : SolveCounted(index, leg, sum))
                    return true;
                if (!leg.Soft || Spent)
                    return false;
                // Nothing on the way back meets the start station: the leg is flown as recorded.
                double least = leg.Solve >= 0 ? leg.SolveMin : 0.0;
                Take(leg, default, least);
                return SolveFrom(index + 1, sum + (leg.RestSeconds + least));
            }

            // Whole laps only: the fits of the soonest pass, then of the next one.
            private bool SolveCounted(int index, Leg leg, double sum)
            {
                WaitMeeting m = input.Meetings[leg.Meetings[0]];
                var pass = new List<Combo>();
                double passNumber = 0.0;
                for (int i = 0; leg.Stream.TryGet(i, out Combo laps); i++)
                {
                    if (!Spend())
                        return false;
                    double at = sum + leg.RestSeconds + laps.Seconds;
                    double arg = at + (m.BiasSeconds - gridBias);
                    double number = Math.Round((arg - MissionPeriodicity.SignedPhaseWrap(arg, m.PeriodSeconds)) / m.PeriodSeconds);
                    if (pass.Count > 0 && number != passNumber)
                    {
                        if (TakeFromPass(index, leg, sum, pass, double.NaN))
                            return true;
                        pass.Clear();
                    }
                    if (!Meets(leg, at))
                        continue;
                    passNumber = number;
                    pass.Add(laps);
                }
                return TakeFromPass(index, leg, sum, pass, double.NaN);
            }

            // One wait of any length: every combination of the counted laps that leaves a wait in
            // its limits reaches the pass exactly.
            private bool SolveAnyLength(int index, Leg leg, double sum)
            {
                WaitMeeting m = input.Meetings[leg.Meetings[0]];
                double before = sum + leg.RestSeconds + (m.BiasSeconds - gridBias);
                leg.Stream.TryGet(0, out Combo least);
                var pass = new List<Combo>();
                for (double number = FirstPass(before + least.Seconds + leg.SolveMin, m.PeriodSeconds); ; number++)
                {
                    double target = number * m.PeriodSeconds - before;
                    if (!(target - leg.MostSeconds <= leg.SolveMax))
                        return false;
                    pass.Clear();
                    for (int i = 0; leg.Stream.TryGet(i, out Combo laps); i++)
                    {
                        double wait = target - laps.Seconds;
                        if (wait < leg.SolveMin - WaitSlackSeconds)
                            break;
                        if (!Spend())
                            return false;
                        if (wait <= leg.SolveMax && Meets(leg, sum + leg.RestSeconds + target))
                            pass.Add(laps);
                    }
                    if (TakeFromPass(index, leg, sum, pass, target))
                        return true;
                    if (Spent)
                        return false;
                }
            }

            // The choices that reach one pass, the preferred first, until the legs after fit.
            // `target` is the leg's whole wait when one place is solved.
            private bool TakeFromPass(int index, Leg leg, double sum, List<Combo> pass, double target)
            {
                bool latestStart = leg.Solve == 0;
                pass.Sort((a, b) =>
                {
                    // The fewest seconds on the way are the latest free start.
                    int c = latestStart ? a.Seconds.CompareTo(b.Seconds) : 0;
                    if (c == 0)
                        c = CompareChanges(leg, a, b);
                    if (c == 0)
                        c = a.Seconds.CompareTo(b.Seconds);
                    return c != 0 ? c : CompareSigned(a, b);
                });
                for (int i = 0; i < pass.Count && !Spent; i++)
                {
                    double solved = leg.Solve >= 0 ? Math.Max(leg.SolveMin, target - pass[i].Seconds) : 0.0;
                    Take(leg, pass[i], solved);
                    if (SolveFrom(index + 1, sum + leg.RestSeconds + pass[i].Seconds + solved))
                        return true;
                }
                return false;
            }

            // ---------------- the arithmetic ----------------

            // True when every meeting of the leg that no solved wait closes is in its tolerance.
            private bool Meets(Leg leg, double sum)
            {
                for (int i = leg.Solve >= 0 ? 1 : 0; i < leg.Meetings.Length; i++)
                {
                    WaitMeeting m = input.Meetings[leg.Meetings[i]];
                    if (!(Math.Abs(ErrorAt(sum, m)) <= m.ToleranceSeconds))
                        return false;
                }
                return true;
            }

            private double ErrorAt(double sum, in WaitMeeting m)
            {
                return MissionPeriodicity.SignedPhaseWrap(sum + (m.BiasSeconds - gridBias), m.PeriodSeconds);
            }

            private double FirstWait(Leg leg, double sum)
            {
                WaitMeeting m = input.Meetings[leg.Meetings[0]];
                double before = sum + leg.RestSeconds + (m.BiasSeconds - gridBias);
                return Math.Max(leg.SolveMin, FirstPass(before + leg.SolveMin, m.PeriodSeconds) * m.PeriodSeconds - before);
            }

            private static double FirstPass(double from, double period)
                => Math.Ceiling((from - WaitSlackSeconds) / period);

            // Always true, so a candidate can be written down inside a condition.
            private bool Take(Leg leg, in Combo laps, double solved)
            {
                for (int i = 0; i < leg.Counted.Length; i++)
                    steps[leg.Counted[i]] = laps.Steps != null ? laps.Steps[i] : 0;
                if (leg.Solve >= 0)
                    seconds[leg.Solve] = solved;
                return true;
            }

            private bool Spend()
            {
                if (tries >= MaxTries)
                    Spent = true;
                else
                    tries++;
                return !Spent;
            }

            private static int CompareChanges(Leg leg, in Combo a, in Combo b)
            {
                for (int i = 0; i < leg.ByRank.Length; i++)
                {
                    int at = leg.ByRank[i];
                    int c = Math.Abs(a.Steps?[at] ?? 0).CompareTo(Math.Abs(b.Steps?[at] ?? 0));
                    if (c != 0)
                        return c;
                }
                return 0;
            }

            private static int CompareSigned(in Combo a, in Combo b)
            {
                for (int i = 0; i < (b.Steps?.Length ?? 0); i++)
                {
                    int c = (a.Steps?[i] ?? 0).CompareTo(b.Steps[i]);
                    if (c != 0)
                        return c;
                }
                return 0;
            }

            // ---------------- the result ----------------

            internal WaitChoice Describe(string why)
            {
                var choice = new WaitChoice { Why = why, Dropped = dropped, Tries = tries };
                if (why != null)
                    return choice;
                choice.Steps = steps;
                choice.Seconds = seconds;
                choice.OnDestinationGrid = onDestinationGrid;
                choice.Within = true;
                choice.Errors = new double[meetingCount];
                var sums = new double[placeCount];
                double sum = input.Places[0].Kind == WaitKind.FreeStart ? seconds[0] : steps[0] * gridStep;
                sums[0] = sum;
                for (int i = 1; i < placeCount; i++)
                {
                    double wait = steps[i] != 0 ? steps[i] * input.Places[i].StepSeconds : seconds[i];
                    choice.AddedSeconds += wait;
                    sums[i] = sum += wait;
                }
                int exact = onDestinationGrid ? legs[0].Meetings[0] : -1;
                for (int j = 0; j < meetingCount; j++)
                {
                    WaitMeeting m = input.Meetings[j];
                    choice.Errors[j] = j == exact ? 0.0
                        : m.AfterPlace < 0 || m.AfterPlace >= placeCount ? double.NaN : ErrorAt(sums[m.AfterPlace], m);
                    if (m.Strict && !(Math.Abs(choice.Errors[j]) <= m.ToleranceSeconds + WaitSlackSeconds))
                        choice.Within = false;
                }
                return choice;
            }
        }

        // Every combination of the first `count` of `places`, null when there are more than a
        // search may try.
        private static List<Combo> Product(IReadOnlyList<WaitPlace> all, int[] places, int count)
        {
            var product = new List<Combo> { new Combo { Steps = new long[places.Length] } };
            for (int i = 0; i < count; i++)
            {
                WaitPlace p = all[places[i]];
                if ((double)product.Count * (p.MaxSteps - (double)p.MinSteps + 1.0) > MaxTries)
                    return null;
                var next = new List<Combo>();
                foreach (Combo c in product)
                    for (long n = p.MinSteps; n <= p.MaxSteps; n++)
                    {
                        var s = (long[])c.Steps.Clone();
                        s[i] = n;
                        double wait = n * p.StepSeconds;
                        next.Add(new Combo { Steps = s, Seconds = c.Seconds + wait, AbsSeconds = c.AbsSeconds + Math.Abs(wait) });
                    }
                product = next;
            }
            return product;
        }

        // A leg's combinations by ascending seconds, made as they are asked for and kept, because a
        // leg is searched once per candidate of the leg before it. The last counted place runs, the
        // others are fixed per stream; a heap holds each stream's next one.
        private sealed class ComboStream
        {
            private readonly List<Combo> made = new List<Combo>();
            private readonly List<Combo> heap = new List<Combo>();
            private readonly int runs = -1;
            private readonly long runsTo;
            private readonly double runStep;
            internal readonly bool TooMany;

            internal ComboStream(IReadOnlyList<WaitPlace> places, int[] counted)
            {
                List<Combo> starts = Product(places, counted, counted.Length - 1) ?? new List<Combo>();
                TooMany = starts.Count == 0;
                if (counted.Length > 0)
                {
                    runs = counted.Length - 1;
                    WaitPlace p = places[counted[runs]];
                    runsTo = p.MaxSteps;
                    runStep = p.StepSeconds;
                    for (int i = 0; i < starts.Count; i++)
                    {
                        starts[i].Steps[runs] = p.MinSteps;
                        starts[i] = At(starts[i], starts[i].Seconds);
                    }
                }
                foreach (Combo c in starts)
                    Push(c);
            }

            // AbsSeconds holds the stream's fixed seconds here, so a long run adds no rounding.
            private Combo At(in Combo c, double fixedSeconds)
                => new Combo { Steps = c.Steps, AbsSeconds = fixedSeconds, Seconds = fixedSeconds + c.Steps[runs] * runStep };

            internal bool TryGet(int index, out Combo combo)
            {
                while (made.Count <= index && heap.Count > 0)
                {
                    Combo top = Pop();
                    made.Add(top);
                    if (runs < 0 || top.Steps[runs] >= runsTo)
                        continue;
                    var next = new Combo { Steps = (long[])top.Steps.Clone() };
                    next.Steps[runs]++;
                    Push(At(next, top.AbsSeconds));
                }
                combo = index < made.Count ? made[index] : default;
                return index < made.Count;
            }

            private void Push(in Combo c)
            {
                heap.Add(c);
                for (int i = heap.Count - 1; i > 0 && heap[i].Seconds < heap[(i - 1) / 2].Seconds; i = (i - 1) / 2)
                    Swap(i, (i - 1) / 2);
            }

            private Combo Pop()
            {
                Combo top = heap[0];
                heap[0] = heap[heap.Count - 1];
                heap.RemoveAt(heap.Count - 1);
                for (int i = 0; ;)
                {
                    int least = i;
                    for (int child = 2 * i + 1; child <= 2 * i + 2 && child < heap.Count; child++)
                        if (heap[child].Seconds < heap[least].Seconds)
                            least = child;
                    if (least == i)
                        return top;
                    Swap(i, least);
                    i = least;
                }
            }

            private void Swap(int a, int b)
            {
                Combo c = heap[a];
                heap[a] = heap[b];
                heap[b] = c;
            }
        }

        // The first grid step at or after `from` and strictly after `afterUT` (none when it is not
        // a number).
        private static long FirstStep(double from, double afterUT, double origin, double step)
        {
            long k = StationLadder.GridCeil(from, origin, step);
            return Finite(afterUT) ? Math.Max(k, StationLadder.GridFloor(afterUT, origin, step) + 1) : k;
        }

        private static bool IsCounted(WaitKind kind)
            => kind == WaitKind.CoastLaps || kind == WaitKind.ParkingLaps || kind == WaitKind.DockedLaps;

        private static double EndOf(in WaitPlace p) => double.IsNaN(p.EndUT) ? p.AtUT : p.EndUT;

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
