using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one up-front wait search (docs/dev/plans/plan-one-wait-schedule.md section 4) against two
    /// authorities: a brute-force oracle that lists every choice of a small random plan and sorts
    /// them, and today's station ladder, launch by launch, on the shapes its own tests use.
    /// </summary>
    [Collection("Sequential")]
    public class WaitPlanOracleTests : IDisposable
    {
        public WaitPlanOracleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionPeriodicity.SuppressLogging = false;
        }

        // ---------------- the brute force ----------------

        private sealed class State
        {
            public double Sum;
            public long[] Steps;
            public double[] Seconds;
            public List<double> Key = new List<double>();
        }

        private static bool Counted(WaitKind k) => k == WaitKind.CoastLaps || k == WaitKind.ParkingLaps || k == WaitKind.DockedLaps;

        private static double Wrap(double x, double p) => Math.IEEERemainder(x, p);

        private static int Compare(List<double> a, List<double> b)
        {
            for (int i = 0; i < a.Count; i++)
                if (Math.Abs(a[i] - b[i]) > 1e-7)
                    return a[i] < b[i] ? -1 : 1;
            return 0;
        }

        // Every way to fly the places first..last after `s`, with the key the rules sort it by.
        // `launchKey` = the first leg on a launch grid; `free` = the start itself is solved in
        // [from, from + cap].
        private static IEnumerable<State> Fly(WaitPlanInput input, State s, int first, int last, List<WaitMeeting> met,
            double bias, bool launchKey, double launchUT, bool free, double from)
        {
            var counted = Enumerable.Range(first, last - first + 1).Where(i => i > 0 && Counted(input.Places[i].Kind)).ToList();
            var any = Enumerable.Range(first, last - first + 1).Where(i => i > 0 && !Counted(input.Places[i].Kind)).ToList();
            int solve = free ? 0 : any.Where(i => input.Places[i].MaxSeconds > input.Places[i].MinSeconds).DefaultIfEmpty(-1).Last();
            var byKind = counted.OrderBy(i => (int)input.Places[i].Kind).ThenBy(i => i).ToList();
            var combos = new List<long[]> { new long[input.Places.Count] };
            foreach (int i in counted)
                combos = combos.SelectMany(c => Enumerable.Range((int)input.Places[i].MinSteps,
                    (int)(input.Places[i].MaxSteps - input.Places[i].MinSteps) + 1).Select(n =>
                    { var d = (long[])c.Clone(); d[i] = n; return d; })).ToList();
            foreach (long[] c in combos)
            {
                double laps = counted.Sum(i => c[i] * input.Places[i].StepSeconds);
                double rest = any.Where(i => i != solve).Sum(i => input.Places[i].MinSeconds);
                var waits = new List<double> { 0.0 };
                if (solve >= 0)
                {
                    double min = free ? from : input.Places[solve].MinSeconds;
                    double max = free ? from + input.CapSeconds : input.Places[solve].MaxSeconds;
                    double p = met[0].PeriodSeconds;
                    double at = s.Sum + laps + rest + met[0].BiasSeconds - bias;
                    double h = Math.Ceiling((at + min) / p - 1e-9) * p - at;
                    waits.Clear();
                    for (; h <= max + 1e-9; h += p)
                        waits.Add(h);
                }
                foreach (double w in waits)
                {
                    double sum = s.Sum + laps + rest + w;
                    if (met.Skip(solve >= 0 ? 1 : 0).Any(m => Wrap(sum + m.BiasSeconds - bias, m.PeriodSeconds) > m.ToleranceSeconds
                            || Wrap(sum + m.BiasSeconds - bias, m.PeriodSeconds) < -m.LateLimitSeconds))
                        continue;
                    var next = new State { Sum = sum, Steps = (long[])s.Steps.Clone(), Seconds = (double[])s.Seconds.Clone() };
                    next.Key.AddRange(s.Key);
                    foreach (int i in counted)
                        next.Steps[i] = c[i];
                    foreach (int i in any)
                        next.Seconds[i] = input.Places[i].MinSeconds;
                    if (solve >= 0)
                        next.Seconds[solve] = w;
                    if (launchKey)
                    {
                        double abs = counted.Sum(i => Math.Abs(c[i] * input.Places[i].StepSeconds));
                        next.Key.Add(input.Order == WaitOrder.DocksSoonest ? launchUT + abs + rest + w : 0.0);
                        next.Key.Add(launchUT);
                    }
                    else
                    {
                        double arg = sum + met[0].BiasSeconds - bias;
                        next.Key.Add(Math.Round((arg - Wrap(arg, met[0].PeriodSeconds)) / met[0].PeriodSeconds));
                        next.Key.Add(free ? -w : 0.0);
                    }
                    next.Key.AddRange(byKind.Select(i => (double)Math.Abs(c[i])));
                    if (!launchKey)
                        next.Key.Add(laps);
                    next.Key.AddRange(counted.Select(i => (double)c[i]));
                    if (launchKey)
                        next.Key.Add(w);
                    yield return next;
                }
            }
        }

        // Every way to fly the legs after the first one. On the destination's grid (`letGo`) a leg
        // that only goes back to the start may also be flown as recorded, last.
        private static List<State> FlyRest(WaitPlanInput input, List<State> states, List<int> ends, double bias, bool letGo)
        {
            for (int e = 1; e < ends.Count; e++)
            {
                var met = input.Meetings.Where(m => m.Strict && m.AfterPlace == ends[e]).ToList();
                bool soft = letGo && met.All(m => m.Role == WaitRole.Return);
                if (letGo && !soft)
                    met = met.Where(m => m.Role != WaitRole.Return).ToList();
                var next = new List<State>();
                foreach (State s in states)
                {
                    s.Key.Add(0.0);
                    int width = 0;
                    foreach (State n in Fly(input, s, ends[e - 1] + 1, ends[e], met, bias, false, 0.0, false, 0.0))
                    {
                        next.Add(n);
                        width = n.Key.Count;
                    }
                    if (!soft)
                        continue;
                    var asIs = new State { Sum = s.Sum, Steps = (long[])s.Steps.Clone(), Seconds = (double[])s.Seconds.Clone() };
                    for (int i = ends[e - 1] + 1; i <= ends[e]; i++)
                        if (!Counted(input.Places[i].Kind))
                            asIs.Sum += asIs.Seconds[i] = input.Places[i].MinSeconds;
                    asIs.Key.AddRange(s.Key);
                    asIs.Key[asIs.Key.Count - 1] = 1.0;
                    int laps = Enumerable.Range(ends[e - 1] + 1, ends[e] - ends[e - 1]).Count(i => Counted(input.Places[i].Kind));
                    asIs.Key.AddRange(new double[3 + 2 * laps]);
                    Assert.True(width == 0 || width == asIs.Key.Count);
                    next.Add(asIs);
                }
                states = next;
            }
            return states;
        }

        private static State Best(List<State> all)
        {
            State best = null;
            foreach (State s in all)
                if (best == null || Compare(s.Key, best.Key) < 0)
                    best = s;
            return best;
        }

        private static State Oracle(WaitPlanInput input, double due, double notBefore, double after, out double launchUT, out bool onDestination)
        {
            onDestination = false;
            launchUT = double.NaN;
            double earliest = Math.Max(due, double.IsNaN(notBefore) ? due : notBefore);
            var ends = input.Meetings.Where(m => m.Strict).Select(m => m.AfterPlace).Distinct().OrderBy(i => i).ToList();
            List<WaitMeeting> firstMet = input.Meetings.Where(m => m.Strict && m.AfterPlace == ends[0]).ToList();
            State Blank() => new State { Steps = new long[input.Places.Count], Seconds = new double[input.Places.Count] };
            WaitPlace start = input.Places[0];
            if (start.Kind == WaitKind.FreeStart)
            {
                double from = (after >= earliest ? after + 1e-3 : earliest) - input.UT0;
                State f = Best(FlyRest(input, Fly(input, Blank(), 0, ends[0], firstMet, 0.0, false, 0.0, true, from).ToList(), ends, 0.0, false));
                if (f != null)
                    launchUT = input.UT0 + f.Seconds[0];
                return f;
            }
            long First(double from, double origin, double step)
            {
                long k = (long)Math.Ceiling((from - origin) / step - 1e-9);
                while (origin + k * step <= after + 1e-9)
                    k++;
                return k;
            }
            List<State> At(long k, double origin)
            {
                State s = Blank();
                s.Steps[0] = k;
                s.Sum = k * start.StepSeconds;
                return FlyRest(input, Fly(input, s, 0, ends[0], firstMet, start.BiasSeconds, true, origin + k * start.StepSeconds, false, 0.0).ToList(),
                    ends, start.BiasSeconds, false);
            }
            double o = input.UT0 - start.BiasSeconds, cap = input.CapSeconds;
            double waitFrom = earliest > due + cap ? earliest : due;
            long k0 = First(earliest, o, start.StepSeconds);
            double until = waitFrom + cap;
            for (long k = First(waitFrom, o, start.StepSeconds); k < k0; k++)
                if (At(k, o).Count > 0)
                    until = earliest + cap;
            double most = input.Places.Skip(1).Sum(p => Counted(p.Kind)
                ? Math.Max(-p.MinSteps, p.MaxSteps) * p.StepSeconds : Math.Abs(p.MaxSeconds) + Math.Abs(p.MinSeconds));
            var all = new List<State>();
            bool inCap = false;
            for (long k = k0; o + k * start.StepSeconds <= until + most + 1e-6; k++)
            {
                List<State> here = At(k, o);
                inCap |= here.Count > 0 && o + k * start.StepSeconds <= until + 1e-6;
                all.AddRange(here);
            }
            if (inCap)
            {
                State b = Best(all);
                launchUT = o + b.Steps[0] * start.StepSeconds;
                return b;
            }
            if (!input.FallsBackToDestinationGrid)
                return null;
            onDestination = true;
            WaitMeeting d = firstMet[0];
            double rest = 0.0;
            State r = Blank();
            for (int i = 1; i <= ends[0]; i++)
                if (!Counted(input.Places[i].Kind))
                    rest += r.Seconds[i] = input.Places[i].MinSeconds;
            double bias = d.BiasSeconds + rest;
            o = input.UT0 - bias;
            k0 = First(earliest, o, d.PeriodSeconds);
            for (long k = k0; k == k0 || o + k * d.PeriodSeconds <= earliest + cap + 1e-6; k++)
            {
                State s = Blank();
                s.Steps[0] = k;
                s.Seconds = (double[])r.Seconds.Clone();
                s.Sum = k * d.PeriodSeconds + rest;
                State b = Best(FlyRest(input, new List<State> { s }, ends, bias, true));
                if (b == null)
                    continue;
                launchUT = o + k * d.PeriodSeconds;
                return b;
            }
            return null;
        }

        // A plan of 2 to 5 places and 1 to 3 strict meetings. Whole seconds in every second plan, so
        // ties are exact there.
        private static WaitPlanInput RandomPlan(Random r)
        {
            bool whole = r.Next(2) == 0;
            double Num(double lo, double hi)
            {
                double v = lo + r.NextDouble() * (hi - lo);
                return whole ? Math.Round(v) : v;
            }
            var places = new List<WaitPlace>();
            var meetings = new List<WaitMeeting>();
            bool free = r.Next(5) == 0;
            places.Add(new WaitPlace { Kind = free ? WaitKind.FreeStart : WaitKind.StartGrid, StepSeconds = Num(80, 300), BiasSeconds = free ? 0.0 : Num(-50, 50) });
            double ut = 0.0;
            int legs = r.Next(1, 4);
            for (int leg = 0; leg < legs; leg++)
            {
                int count = r.Next(leg == 0 ? 0 : 1, 3);
                bool solved = false;
                for (int i = 0; i < count; i++)
                {
                    ut += 1000.0;
                    if (!solved && r.Next(4) == 0)
                    {
                        solved = true;
                        double min = r.Next(2) == 0 ? 0.0 : Num(-40, 0);
                        places.Add(new WaitPlace
                        {
                            Kind = r.Next(2) == 0 ? WaitKind.GroundPause : WaitKind.SoiHold, AtUT = ut, EndUT = double.NaN,
                            MinSeconds = min, MaxSeconds = r.Next(3) == 0 ? min : min + Num(50, 500),
                        });
                        continue;
                    }
                    long recorded = r.Next(0, 4);
                    places.Add(new WaitPlace
                    {
                        Kind = (WaitKind)r.Next((int)WaitKind.CoastLaps, (int)WaitKind.DockedLaps + 1), AtUT = ut, EndUT = ut + 500.0,
                        StepSeconds = Num(60, 300), RecordedSteps = recorded, MinSteps = -r.Next(0, (int)recorded + 1), MaxSteps = r.Next(0, 5),
                    });
                }
                ut += 1000.0;
                bool lone = places.Count > 1 && !Counted(places[places.Count - 1].Kind);
                int met = leg == 0 && r.Next(4) == 0 && !lone ? 2 : 1;
                for (int j = 0; j < met; j++)
                    meetings.Add(new WaitMeeting
                    {
                        Role = leg == 0 && j == 0 ? WaitRole.Destination : r.Next(2) == 0 ? WaitRole.Return : WaitRole.Next,
                        UT = ut, PeriodSeconds = Num(100, 400), BiasSeconds = Num(-150, 150), ToleranceSeconds = Num(5, met == 2 ? 60 : 25), LateLimitSeconds = Num(0, 30),
                        Strict = true, AfterPlace = places.Count - 1,
                    });
            }
            return new WaitPlanInput
            {
                UT0 = Num(0, 1000), Places = places, Meetings = meetings, CapSeconds = Num(500, 1800),
                Order = r.Next(3) == 0 ? WaitOrder.FirstLaunchFewestLaps : WaitOrder.DocksSoonest,
                FallsBackToDestinationGrid = r.Next(2) == 0, Tag = "random",
            };
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        // Launches that wait for one pass tie here, or two lap counts of one size.
        [InlineData(38)]
        [InlineData(39)]
        [InlineData(40)]
        [InlineData(54)]
        [InlineData(58)]
        public void RandomPlans_TheSearchTakesWhatTheBruteForceTakes(int seed)
        {
            var r = new Random(seed * 7919);
            int solved = 0, none = 0, free = 0, onDestination = 0, laterLegs = 0, refused = 0, unmet = 0;
            for (int n = 0; n < 200; n++)
            {
                WaitPlanInput input = RandomPlan(r);
                double due = Math.Round(r.NextDouble() * 5000.0);
                double notBefore = r.Next(3) == 0 ? due + Math.Round(r.NextDouble() * 2.0 * input.CapSeconds) : double.NaN;
                double after = r.Next(3) == 0 ? due : double.NaN;
                string at = $"seed {seed} plan {n}: ";
                bool found = WaitPlanSolver.TrySolve(input, due, notBefore, after, out WaitChoice c, out double ut);
                if (c.Why == WaitPlanSolver.TwoMeetingsOneWait)
                {
                    refused++;
                    continue;
                }
                Assert.All(c.Dropped, d => Assert.Null(d));
                State o = Oracle(input, due, notBefore, after, out double oracleUT, out bool rung4);
                Assert.True(found == (o != null), at + "found " + found + " oracle " + (o != null) + " " + c.Why);
                if (!found)
                {
                    none++;
                    Assert.Equal(WaitPlanSolver.NoFit, c.Why);
                    continue;
                }
                solved++;
                free += input.Places[0].Kind == WaitKind.FreeStart ? 1 : 0;
                onDestination += rung4 ? 1 : 0;
                unmet += c.Within ? 0 : 1;
                laterLegs += input.Meetings[input.Meetings.Count - 1].AfterPlace > input.Meetings[0].AfterPlace ? 1 : 0;
                Assert.True(rung4 == c.OnDestinationGrid, at + "grid");
                Assert.True(o.Steps.SequenceEqual(c.Steps), at + "steps " + string.Join(",", c.Steps) + " oracle " + string.Join(",", o.Steps));
                Assert.True(Math.Abs(ut - oracleUT) < 1e-6, at + "launch " + ut + " oracle " + oracleUT);
                double sum = 0.0;
                for (int i = 0; i < c.Seconds.Length; i++)
                    Assert.True(Math.Abs(c.Seconds[i] - o.Seconds[i]) < 1e-6, at + "seconds of place " + i);
                for (int i = 1; i < c.Steps.Length; i++)
                    sum += c.Steps[i] * input.Places[i].StepSeconds + c.Seconds[i];
                Assert.Equal(sum, c.AddedSeconds, 6);
                for (int j = 0; j < c.Errors.Length; j++)
                {
                    WaitMeeting m = input.Meetings[j];
                    // The error read off the clock: the live object at the run's own instant.
                    double played = Enumerable.Range(1, m.AfterPlace).Sum(i => c.Steps[i] * input.Places[i].StepSeconds + c.Seconds[i]);
                    double error = Wrap(ut - input.UT0 + played + m.BiasSeconds, m.PeriodSeconds);
                    Assert.True(Math.Abs(Wrap(error - c.Errors[j], m.PeriodSeconds)) < 1e-6, at + "error " + j);
                    Assert.True(rung4 || error <= m.ToleranceSeconds + 1e-6 && -error <= m.LateLimitSeconds + 1e-6, at + "meeting " + j + " missed");
                }
            }
            Assert.True(solved > 80 && none > 10 && free > 5 && onDestination > 10 && laterLegs > 30 && unmet > 0,
                $"solved {solved} none {none} free {free} rung4 {onDestination} later {laterLegs} unmet {unmet} refused {refused}");
        }

        // ---------------- today's ladder ----------------

        private static PhaseConstraint Station(StationRole role, double period, double bias, double tolerance, uint pid) => new PhaseConstraint
        {
            Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = period, PhaseOffsetSeconds = 9000.0,
            AnchorVesselPid = pid, StationLocked = true, LivePhaseBiasSeconds = bias, StationToleranceSeconds = tolerance, Role = role,
        };

        internal static WaitPlanInput FromLadder(StationLadderInput ladder)
        {
            var places = new List<WaitPlace>
            {
                new WaitPlace { Kind = WaitKind.StartGrid, StepSeconds = ladder.OriginPeriodSeconds, BiasSeconds = ladder.OriginBiasSeconds },
            };
            if (ladder.Coast != null)
                places.Add(new WaitPlace
                {
                    Kind = WaitKind.CoastLaps, AtUT = ladder.Coast.StartUT, EndUT = ladder.Coast.EndUT, StepSeconds = ladder.Coast.PeriodSeconds,
                    RecordedSteps = ladder.Coast.RecordedLaps, MinSteps = ladder.Coast.MinExtraLaps, MaxSteps = ladder.Coast.MaxExtraLaps,
                    WrapStartUT = ladder.Coast.EndUT - ladder.Coast.PeriodSeconds,
                });
            return new WaitPlanInput
            {
                UT0 = ladder.UT0, Places = places, CapSeconds = ladder.CapSeconds, FallsBackToDestinationGrid = true, Tag = ladder.Tag,
                Meetings = ladder.Strict.Select(s => new WaitMeeting
                {
                    Role = s.Role == StationRole.Return ? WaitRole.Return : WaitRole.Destination, Pid = s.StationPid, UT = s.DockUT,
                    PeriodSeconds = s.PeriodSeconds, BiasSeconds = s.BiasSeconds, ToleranceSeconds = s.ToleranceSeconds, LateLimitSeconds = s.LateLimitSeconds,
                    Strict = true, AfterPlace = places.Count - 1,
                }).ToList(),
            };
        }

        private static StationLadderCoast Coast(double lap, long recorded)
        {
            if (double.IsNaN(lap))
                return null;
            if (recorded == 0)
                return new StationLadderCoast { StartUT = 1000.0, EndUT = 1000.0 + 0.45 * lap, PeriodSeconds = lap, HoldUT = 1200.0, SpanSeconds = 12000.0 };
            return new StationLadderCoast
            {
                StartUT = 1000.0, EndUT = Math.Min(8900.0, 1000.0 + (recorded + 0.4) * lap), PeriodSeconds = lap, RecordedLaps = recorded, SpanSeconds = 12000.0,
            };
        }

        // Runs the ladder's chain and asks the search for each launch of it; the rungs it saw.
        private static HashSet<int> SameChain(double ut0, List<PhaseConstraint> constraints, StationLadderCoast coast, double floor,
            double spacing, int launches, StationLadderBase from = default, double now = double.NaN)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(constraints, Support.Supported, ut0, floor, null,
                out MissionRelaunchSchedule s, spacing, ladderBase: from, ladderTag: "m-wait", ladderCoast: coast, ladderBuildUT: now));
            Assert.True(StationLadder.TryBuildInput(constraints, ut0, "m-wait", out StationLadderInput ladder, coast));
            WaitPlanInput input = FromLadder(ladder);
            var rungs = new HashSet<int>();
            double after = double.NaN;
            for (long c = s.LadderFirstCycle; c < s.LadderFirstCycle + launches; c++)
            {
                Assert.True(s.TryGetLadderLaunch(c, out LadderLaunch l));
                if (l.Source == LadderLaunchSource.Scan)
                {
                    double notBefore = from.Set ? now : double.NaN;
                    Assert.True(WaitPlanSolver.TrySolve(input, l.DueUT, notBefore, after, out WaitChoice w, out double ut), "cycle " + c + " " + w.Why);
                    long laps = coast != null ? w.Steps[1] : 0;
                    int rung = w.OnDestinationGrid ? 4 : laps == 0 ? 1 : 2;
                    Assert.True(l.LaunchUT == ut && l.Laps == laps && l.Rung == rung && l.GridK == w.Steps[0],
                        $"cycle {c} due {l.DueUT}: ladder {l.LaunchUT} rung {l.Rung} laps {l.Laps}, search {ut} rung {rung} laps {laps}");
                    Assert.Equal(l.DestinationErrorSeconds, w.Errors[0]);
                    int back = input.Meetings.ToList().FindIndex(m => m.Role == WaitRole.Return);
                    if (back >= 0)
                        Assert.Equal(l.ReturnErrorSeconds, w.Errors[back]);
                    rungs.Add(rung);
                }
                after = l.LaunchUT;
            }
            return rungs;
        }

        // The shapes of StationLadderScheduleTests and StationLadderExtraLapsTests, and the flown
        // pairs of station-phasing-recorded (with its whole-lap and its direct hop coast) and
        // bdock-redock-transfer-recorded.
        [Theory]
        [InlineData(2000.0, 0.0, 2000.0, 0.4, 1.0, double.NaN, 0, 3000.0, "1")]
        [InlineData(2000.0, 0.0, 2000.0, 166.7, 1.0, double.NaN, 0, 3000.0, "4")]
        [InlineData(2000.0, 0.0, 2300.0, -200.0, 1.0, double.NaN, 0, 20000.0, "1")]
        [InlineData(2000.0, 0.0, 2050.0, 0.0, 1.0, double.NaN, 0, 0.0, "14")]
        [InlineData(2000.0, 0.0, 2000.0, 100.0, 1.0, 1990.0, 4, 12000.0, "2")]
        [InlineData(2000.0, 0.0, 2000.0, -30.0, 1.0, 1990.0, 4, 12000.0, "2")]
        [InlineData(2000.0, 0.0, 2000.0, 310.0, 1.0, 1990.0, 4, 12000.0, "4")]
        [InlineData(2000.0, 0.0, 1992.0, -232.0, 1.5, 1996.0, 1, 12000.0, "14")]
        [InlineData(2000.0, 0.0, 2300.0, -200.0, 5.0, 1900.0, 3, 12000.0, "12")]
        [InlineData(2000.0, 0.0, 1870.0, 412.0, 8.0, 1935.0, 2, 12000.0, "124")]
        [InlineData(2000.0, 35.5, 2050.0, 333.0, 4.0, 2026.0, 3, 12000.0, "1")]
        [InlineData(2000.0, 0.0, 6123.0, 1000.0, 3.0, 3111.0, 1, 12000.0, "124")]
        [InlineData(1957.1271, 0.0, 1894.1222, -0.18, 15.784, 1925.4325, 2, 21055.0, "12")]
        [InlineData(1957.1271, 12.7, 1894.1222, 340.0, 15.784, 1925.4325, 0, 21055.0, "12")]
        [InlineData(1956.824, 0.0, 1957.124, 0.0, 5.0, double.NaN, 0, 1500.0, "14")]
        public void TwoHundredLaunches_AreTodaysLadders(double tS, double biasS, double tD, double biasD, double tol, double lap, long recorded,
            double spacing, string mayFly)
        {
            var pair = new List<PhaseConstraint>
            {
                Station(StationRole.Destination, tD, biasD, tol, 200u), Station(StationRole.Origin, tS, biasS, 5.0, 100u),
            };
            HashSet<int> rungs = SameChain(120.25, pair, Coast(lap, recorded), 9000.0, spacing, 200);
            Assert.Equal(mayFly, string.Concat(rungs.OrderBy(x => x)));
        }

        // Round trips, build clocks past the due time and a chain that starts at a base, on random
        // pairs: rung 4 lets the way back go, as today.
        [Fact]
        public void RandomLadders_WithAReturnAndABuildClock_AreTodays()
        {
            var r = new Random(4242);
            var rungs = new HashSet<int>();
            for (int n = 0; n < 60; n++)
            {
                double tS = 1800.0 + 700.0 * r.NextDouble(), tD = 1800.0 + 700.0 * r.NextDouble();
                var c = new List<PhaseConstraint>
                {
                    Station(StationRole.Origin, tS, 200.0 * r.NextDouble(), 5.0, 100u),
                    Station(StationRole.Destination, tD, 900.0 * r.NextDouble(), 5.0 + 20.0 * r.NextDouble(), 200u),
                };
                if (n % 2 == 0)
                    c.Add(Station(StationRole.Return, tS, 200.0 * r.NextDouble(), 60.0 + 200.0 * r.NextDouble(), 100u));
                StationLadderCoast coast = n % 3 == 0 ? null : Coast(1800.0 + 700.0 * r.NextDouble(), n % 4);
                var from = n % 5 == 0 ? new StationLadderBase { Set = true, Cycle = 7, LaunchUT = 9000.0, Rung = 1 } : default;
                rungs.UnionWith(SameChain(0.0, c, coast, 9000.0, 15000.0, 40, from, 9000.0 + 90000.0 * r.NextDouble()));
            }
            Assert.Equal(new[] { 1, 2, 4 }, rungs.OrderBy(x => x));
        }
    }
}
