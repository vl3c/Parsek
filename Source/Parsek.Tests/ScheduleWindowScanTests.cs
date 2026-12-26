using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The look-ahead search a <see cref="MissionRelaunchSchedule"/> carries from one launch to the
    /// next (MissionRelaunchSchedule.WindowScan.cs, todo LOOP-SCHEDULE-STOPS-AT-8192, loop solver
    /// weakness W11) against the scan it replaced, launch for launch, and the launches past the
    /// old 8192-launch cap.
    /// </summary>
    [Collection("Sequential")]
    public class ScheduleWindowScanTests : IDisposable
    {
        private const double Year = 9203544.6;
        private const double KerbinDay = 21549.425183;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public ScheduleWindowScanTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionPeriodicity.SuppressLogging = true;
        }

        public void Dispose()
        {
            MissionPeriodicity.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the old walk

        private sealed class Shape
        {
            internal string Name;
            internal double Ut0, Anchor, Floor, Spacing;
            internal double[] Periods, Tolerances;
            internal PhasingKnobConfig Knob;
            internal StationLockScheduleInput Station;
            internal int Lookahead = MissionPeriodicity.ScheduleLookaheadMultiples;

            internal MissionRelaunchSchedule Build() => new MissionRelaunchSchedule(
                Ut0, Anchor, Periods, Tolerances, Floor, Lookahead, Spacing, Knob, Station);
        }

        private struct Launch
        {
            internal double UT, Residual;
            internal long Shift;
            internal bool Within;
        }

        // The walk as it ran before: one whole look-ahead window scanned from scratch per launch
        // (a station-locked one goes on to the next whole window until the station admits a k).
        private static List<Launch> OldWalk(Shape s, int count, double untilUT)
        {
            var list = new List<Launch>();
            long k = (long)Math.Ceiling((s.Floor - s.Ut0) / s.Anchor - 1e-6);
            if (k < 1) k = 1;
            int stOther = s.Station != null && s.Station.StationGroup == StationScheduleGroup.Other
                ? s.Station.StationIndex : -1;
            int stShift = s.Station != null && s.Station.StationGroup == StationScheduleGroup.Shift
                ? s.Station.StationIndex : -1;
            while (list.Count < count)
            {
                long found = -1, d = 0;
                double resid = double.NaN;
                bool within = false, ok = false;
                for (int window = 0; window < 64 && !ok; window++)
                {
                    ok = MissionPeriodicity.TryFindNextScheduleK(
                        s.Anchor, s.Periods, s.Tolerances,
                        s.Knob?.ShiftPeriods, s.Knob?.ShiftTolerances,
                        s.Knob?.PeriodSeconds ?? 0.0, s.Knob?.ShiftMin ?? 0, s.Knob?.ShiftMax ?? 0,
                        k, s.Lookahead, out found, out d, out resid, out within,
                        s.Station?.OtherBiases, s.Station?.ShiftBiases, stOther, stShift);
                    if (!ok) k += s.Lookahead;
                }
                if (!ok) break;
                double ut = s.Ut0 + found * s.Anchor;
                if (list.Count > 0 && ut > untilUT) break;
                list.Add(new Launch { UT = ut, Residual = resid, Shift = d, Within = within });
                double spacing = s.Spacing;
                if (s.Knob != null)
                    spacing = Math.Max(spacing, s.Knob.SpanSeconds + d * s.Knob.PeriodSeconds);
                k = Math.Max(found + 1, (long)Math.Ceiling((ut + spacing - s.Ut0) / s.Anchor - 1e-9));
            }
            return list;
        }

        // How many launches were compared.
        private static int AssertSameLaunches(Shape s, int count, double untilUT)
        {
            List<Launch> reference = OldWalk(s, count, untilUT);
            MissionRelaunchSchedule sched = s.Build();
            if (reference.Count == 0)
            {
                Assert.NotNull(s.Station); // only a locked station can refuse every window
                Assert.True(sched.IsPendingNoLaunch, s.Name);
                return 0;
            }
            // A pending station search scans one window per query, so ask until it is there.
            double lastUT = reference[reference.Count - 1].UT;
            for (int q = 0; q < 10000 && !sched.TryGetLaunchUT(reference.Count - 1, out _); q++)
                sched.TryResolveActiveLaunch(lastUT, out _, out _);
            for (int i = 0; i < reference.Count; i++)
            {
                Assert.True(sched.TryGetLaunchUT(i, out double ut), s.Name + " launch " + i + " missing");
                Assert.True(ut == reference[i].UT, s.Name + " launch " + i + ": "
                    + ut.ToString("R", IC) + " != " + reference[i].UT.ToString("R", IC));
                if (s.Knob == null) continue;
                Assert.True(sched.TryGetLaunchTiming(i, out LaunchTimingEntry timing));
                Assert.Equal(s.Knob.RecordedRevs + reference[i].Shift, timing.KeptRevs);
                Assert.Equal(reference[i].Residual, timing.ResidualSeconds);
                Assert.Equal(reference[i].Within, timing.WithinTolerance);
            }
            return reference.Count;
        }

        // ------------------------------------------------------------------ shapes

        private static double Period(string body)
        {
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(body);
            double mu = RecordingOptimizer.StockBodyFacts(f.ParentName).GravParameter;
            return 2.0 * Math.PI * Math.Sqrt(f.OrbitSma * f.OrbitSma * f.OrbitSma / mu);
        }

        private static double SoiTolerance(string body)
        {
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(body);
            return f.SoiRadius / (2.0 * Math.PI * f.OrbitSma / Period(body));
        }

        private static readonly string[][] MoonSystems =
        {
            new[] { "Kerbin", "Mun", "Minmus" },
            new[] { "Eve", "Gilly" },
            new[] { "Jool", "Laythe", "Vall", "Tylo", "Bop", "Pol" },
        };

        // Every pair (and, with landings, triple) a loop inside one stock planet system can
        // hold: the launch body's day or the launch moon's own orbit as the anchor, one moon
        // to reach, and a landing there (5 degrees of its turn).
        private static IEnumerable<Shape> StockShapes()
        {
            foreach (string[] system in MoonSystems)
            {
                for (int a = 0; a < system.Length; a++)
                {
                    double day = RecordingOptimizer.StockBodyFacts(system[a]).RotationPeriod;
                    var anchors = new List<double> { day };
                    if (a > 0) anchors.Add(Period(system[a]));
                    foreach (double anchor in anchors)
                        for (int m = 1; m < system.Length; m++)
                        {
                            if (m == a) continue;
                            double p = Period(system[m]), t = SoiTolerance(system[m]);
                            double turn = RecordingOptimizer.StockBodyFacts(system[m]).RotationPeriod;
                            string name = system[a] + "->" + system[m] + " anchor=" + anchor.ToString("F0", IC);
                            yield return new Shape { Name = name, Anchor = anchor, Spacing = p,
                                Periods = new[] { p }, Tolerances = new[] { t } };
                            yield return new Shape { Name = name + " land", Anchor = anchor, Spacing = p,
                                Periods = new[] { p, turn }, Tolerances = new[] { t, turn * 5.0 / 360.0 } };
                        }
                }
            }
        }

        [Fact]
        public void StockMoonSystems_EveryLaunch_IsTheOldScans()
        {
            int shapes = 0;
            foreach (Shape s in StockShapes())
            {
                AssertSameLaunches(s, 400, 120.0 * Year);
                shapes++;
            }
            output.WriteLine("shapes=" + shapes.ToString(IC));
            Assert.True(shapes >= 60);
        }

        [Fact]
        public void RandomShapes_EveryLaunch_IsTheOldScans()
        {
            var rng = new Random(20261222);
            int compared = 0, late = 0;
            for (int i = 0; i < 150; i++)
            {
                double anchor = 1000.0 + rng.NextDouble() * 200000.0;
                int others = 1 + rng.Next(3);
                var periods = new double[others];
                var tolerances = new double[others];
                for (int j = 0; j < others; j++)
                {
                    // Every third one nearly resonant with the anchor, where aligned runs end late.
                    periods[j] = i % 3 == 0
                        ? anchor * (1 + rng.Next(5)) / (1 + rng.Next(5)) * (1.0 + (rng.NextDouble() - 0.5) * 1e-4)
                        : 1500.0 + rng.NextDouble() * 1.0e6;
                    tolerances[j] = periods[j] * Math.Pow(10.0, -1.0 - 3.0 * rng.NextDouble());
                }
                var s = new Shape
                {
                    Name = "random " + i.ToString(IC),
                    Ut0 = rng.NextDouble() * 1.0e6,
                    Floor = rng.NextDouble() * 1.0e8,
                    Anchor = anchor,
                    // Up to twice the look-ahead, so a launch can start past every scored step.
                    Spacing = anchor * Math.Pow(10.0, rng.NextDouble() * 3.9) * (rng.Next(4) == 0 ? 0.0 : 1.0),
                    Periods = periods,
                    Tolerances = tolerances,
                    Lookahead = i % 5 == 0 ? 1 + rng.Next(40) : 512,
                };
                if (i % 2 == 0)
                {
                    long recorded = 1 + rng.Next(6);
                    double park = 1800.0 + rng.NextDouble() * 1200.0;
                    s.Knob = new PhasingKnobConfig
                    {
                        RunStartUT = 1000.0, RunEndUT = 1000.0 + recorded * park, PeriodSeconds = park,
                        RecordedRevs = recorded, SpanSeconds = 2000.0 + recorded * park,
                        ShiftPeriods = new[] { 1500.0 + rng.NextDouble() * 30000.0 },
                        ShiftMin = 1 - recorded, ShiftMax = MissionPeriodicity.MaxExtraLoiterRevs,
                    };
                    s.Knob.ShiftTolerances = new[] { s.Knob.ShiftPeriods[0] * 0.02 * rng.NextDouble() };
                }
                if (i % 4 < 2)
                {
                    bool shift = s.Knob != null;
                    double[] biases = { (rng.NextDouble() - 0.5) * 500.0 };
                    var otherBiases = new double[others];
                    otherBiases[0] = biases[0];
                    s.Station = new StationLockScheduleInput
                    {
                        OtherBiases = shift ? null : otherBiases,
                        ShiftBiases = shift ? biases : null,
                        StationPeriodSeconds = shift ? s.Knob.ShiftPeriods[0] : periods[0],
                        StationRelativeBiasSeconds = biases[0],
                        StationGroup = shift ? StationScheduleGroup.Shift : StationScheduleGroup.Other,
                        StationIndex = 0,
                    };
                }
                int launches = AssertSameLaunches(s, 60, double.PositiveInfinity);
                compared += launches;
                if (launches > 0 && !s.Build().AllLaunchesWithinTolerance) late++;
            }
            output.WriteLine("launches=" + compared.ToString(IC) + " shapes with a missed one=" + late.ToString(IC));
            Assert.True(compared > 5000);
            Assert.True(late > 50); // both halves of the search ran: the first aligned k and the best k
        }

        // catches: a tie inside the window going to the later step (k = 2 and k = 3 both miss by
        // 50 s; the scan takes the earlier one).
        [Fact]
        public void ATieInTheWindow_GoesToTheEarlierStep()
        {
            var s = new Shape { Name = "tie", Anchor = 100.0, Lookahead = 4,
                Periods = new[] { 250.0 }, Tolerances = new[] { 1.0 } };
            AssertSameLaunches(s, 20, double.PositiveInfinity);
            MissionRelaunchSchedule sched = s.Build();
            Assert.Equal(200.0, sched.FirstLaunchUT);
            Assert.Equal(500.0, sched.NextLaunchAfter(200.0));
        }

        // ------------------------------------------------------------------ past the old cap

        private static Shape PadToStation() => new Shape
        {
            // A pad launch every day to a station in low Kerbin orbit, laps added or left out in
            // the parking orbit so each day's launch meets it.
            Name = "Kerbin pad -> station", Anchor = KerbinDay, Spacing = 9000.0,
            Periods = new double[0], Tolerances = new double[0],
            Knob = new PhasingKnobConfig
            {
                RunStartUT = 400.0, RunEndUT = 400.0 + 3 * 1958.0, PeriodSeconds = 1958.0,
                RecordedRevs = 3, SpanSeconds = 9000.0,
                ShiftPeriods = new[] { 2434.0 }, ShiftTolerances = new[] { 2434.0 * 3.0 / 360.0 },
                ShiftMin = -2, ShiftMax = MissionPeriodicity.MaxExtraLoiterRevs,
            },
            Station = new StationLockScheduleInput
            {
                StationPeriodSeconds = 2434.0, StationGroup = StationScheduleGroup.Shift, StationIndex = 0,
            },
        };

        private static Shape VallToTylo() => new Shape
        {
            Name = "Vall -> Tylo", Anchor = RecordingOptimizer.StockBodyFacts("Vall").RotationPeriod,
            Spacing = Period("Tylo") * 0.5,
            Periods = new[] { Period("Tylo") }, Tolerances = new[] { SoiTolerance("Tylo") },
        };

        // catches: the loop stopping for good after launch 8192 (the last cached launch stayed the
        // active one and the next launch read NaN).
        [Fact]
        public void PastTheOldCap_TheLoopKeepsLaunching()
        {
            foreach (Shape s in new[] { PadToStation(), VallToTylo() })
            {
                MissionRelaunchSchedule sched = s.Build();
                foreach (double years in new[] { 20.0, 100.0, 300.0 })
                {
                    double now = years * Year;
                    Assert.True(sched.TryResolveActiveLaunch(now, out double active, out long index));
                    double next = sched.NextLaunchAfter(now);
                    output.WriteLine(s.Name + " year " + years.ToString("F0", IC) + ": launch #"
                        + index.ToString(IC) + " started " + ((now - active) / KerbinDay).ToString("F1", IC)
                        + " days ago, scored steps " + sched.ScoredStepCount.ToString(IC));
                    Assert.True(next > now, s.Name + " has no next launch in year " + years.ToString(IC));
                    Assert.True(now - active < 40.0 * KerbinDay, s.Name + " parked in year " + years.ToString(IC));
                }
                Assert.True(sched.TryResolveActiveLaunch(300.0 * Year, out _, out long last));
                Assert.True(last > 8192, s.Name + " reached only launch " + last.ToString(IC));
            }
            Assert.DoesNotContain(logLines, l => l.Contains("reached MaxScheduleSteps"));
        }

        // Every anchor step is scored at most once, whatever the launches ask (the old walk scored
        // 78.9 million steps for this shape by year 500).
        [Fact]
        public void EachStepIsScoredOnce()
        {
            Shape s = VallToTylo();
            MissionRelaunchSchedule sched = s.Build();
            Assert.True(sched.TryResolveActiveLaunch(200.0 * Year, out _, out _));
            double elapsed = 200.0 * Year / s.Anchor;
            Assert.True(sched.ScoredStepCount <= elapsed + 2 * s.Lookahead,
                "scored " + sched.ScoredStepCount.ToString(IC) + " of " + elapsed.ToString("F0", IC));
        }

        // The cost table of the todo entry: printed, never asserted (a machine's clock). Runs only with PARSEK_SCHEDULE_COST=1.
        [Fact]
        public void CostOfReachingALateYear_Printed()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_SCHEDULE_COST") != "1")
                return;
            foreach (Shape s in new[] { PadToStation(), VallToTylo() })
                foreach (double years in new[] { 20.0, 100.0 })
                {
                    var sw = Stopwatch.StartNew();
                    List<Launch> old = OldWalk(s, int.MaxValue, years * Year);
                    double oldMs = sw.Elapsed.TotalMilliseconds;
                    sw.Restart();
                    MissionRelaunchSchedule sched = s.Build();
                    sched.TryResolveActiveLaunch(years * Year, out _, out _);
                    output.WriteLine(string.Format(IC,
                        "{0} year {1}: {2} launches, old {3:F0} ms, now {4:F0} ms, scored {5}",
                        s.Name, years, old.Count, oldMs, sw.Elapsed.TotalMilliseconds, sched.ScoredStepCount));
                }
        }
    }
}
