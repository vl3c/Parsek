using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.Analyzer
{
    /// <summary>
    /// Manual measuring tool for todo LEDGER-CLOCK-CROSSING-STALL on a synthetic career the
    /// size of the one the todo measured (about 400 recordings of 24 parts, about 1000 rows),
    /// built in memory so it needs no save. Runs only with PARSEK_LEDGER_SCALE_PROBE=1; writes
    /// its report to the test output and, with PARSEK_LEDGER_COST_RESULTS set, to that file.
    /// It times the flight clock's recalculation at rows that are not crew assignments (the
    /// crossings that still recalculate), by phase, and counts the log lines one makes.
    /// </summary>
    [Collection("Sequential")]
    public class LedgerCrossingScaleProbe : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const int Recordings = 400;
        private const int PartsPerSnapshot = 24;
        private const int ValuesPerPart = 40;
        private const int Kerbals = 24;
        private const int Repetitions = 9;

        private readonly ITestOutputHelper output;

        public LedgerCrossingScaleProbe(ITestOutputHelper output)
        {
            this.output = output;
            CareerSaveFixture.Reset();
        }

        public void Dispose()
        {
            CareerSaveFixture.Reset();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal static string KerbalName(int i) => "Kerbal" + i.ToString(IC) + " Kerman";

        /// <summary>The synthetic career: one tree per flight, each flight a 24-part snapshot
        /// whose first part carries one crew member, an assignment row at its start, a build
        /// cost, a recovery payout and, every other flight, science.</summary>
        internal static void BuildCareer(int recordings)
        {
            int id = 0;
            Action<GameAction> add = row =>
            {
                row.ActionId = "act_" + (id++).ToString(IC);
                Ledger.AddAction(row);
            };
            add(new GameAction { UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 250000f });
            for (int r = 0; r < recordings; r++)
            {
                double start = 1000.0 + r * 600.0;
                double end = start + 450.0;
                string kerbal = KerbalName(r % Kerbals);
                string recId = "rec-" + r.ToString(IC);
                var snapshot = new ConfigNode("VESSEL");
                for (int p = 0; p < PartsPerSnapshot; p++)
                {
                    ConfigNode part = snapshot.AddNode("PART");
                    part.AddValue("name", "part" + p.ToString(IC));
                    for (int v = 1; v < ValuesPerPart; v++)
                        part.AddValue("key" + v.ToString(IC), v.ToString(IC));
                    if (p == 0)
                        part.AddValue("crew", kerbal);
                }
                var rec = new Recording
                {
                    TreeId = "tree-" + recId,
                    RecordingId = recId,
                    VesselName = recId,
                    VesselSnapshot = snapshot,
                    GhostVisualSnapshot = snapshot,
                    ExplicitStartUT = start,
                    ExplicitEndUT = end,
                    CrewEndStates = new Dictionary<string, KerbalEndState> { { kerbal, KerbalEndState.Recovered } },
                    CrewEndStatesResolved = true
                };
                var tree = new RecordingTree { Id = rec.TreeId, TreeName = recId, RootRecordingId = recId };
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedTreeForTesting(tree);
                RecordingStore.AddRecordingWithTreeForTesting(rec);
                add(new GameAction
                {
                    UT = start, Type = GameActionType.KerbalAssignment, RecordingId = recId,
                    KerbalName = kerbal, KerbalRole = "Pilot", StartUT = (float)start, EndUT = (float)end,
                    KerbalEndStateField = KerbalEndState.Recovered, Sequence = 1
                });
                add(new GameAction
                {
                    UT = start, Type = GameActionType.FundsSpending, RecordingId = recId,
                    FundsSpent = 2000f, FundsSpendingSource = FundsSpendingSource.VesselBuild, Sequence = 2
                });
                add(new GameAction
                {
                    UT = end, Type = GameActionType.FundsEarning, RecordingId = recId,
                    FundsAwarded = 2500f, FundsSource = FundsEarningSource.Recovery
                });
            }
        }

        [Fact]
        [Trait("Category", "Manual")]
        public void MeasureNonCrewCrossings()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_LEDGER_SCALE_PROBE") != "1")
            {
                output.WriteLine("PARSEK_LEDGER_SCALE_PROBE not set - skipped");
                return;
            }
            BuildCareer(Recordings);
            double[] clocks = Ledger.Actions.Where(a => a.Type == GameActionType.FundsEarning)
                .Select(a => a.UT).Where((ut, i) => i % 20 == 7).ToArray();
            var report = new StringBuilder();
            report.AppendLine(string.Format(IC, "recordings={0} actions={1} crossings={2}",
                RecordingStore.CommittedRecordings.Count, Ledger.Actions.Count, clocks.Length));

            var flight = new FlightClockRun();
            ParsekLog.TestSinkForTesting = line => { };
            ParsekLog.VerboseOverrideForTesting = true;
            flight.LoadAt(clocks[0] - 1.0);

            var phases = (RecalculationPhase[])Enum.GetValues(typeof(RecalculationPhase));
            // The crew name cache off and on, interleaved per repetition, so a busy machine
            // moves both alike.
            var totals = new[] { new List<double>(), new List<double>() };
            var samples = new[] { phases.ToDictionary(p => p, p => new List<double>()),
                phases.ToDictionary(p => p, p => new List<double>()) };
            var lineCounts = new List<int>();
            var lineKinds = new Dictionary<string, int>();
            for (int rep = 0; rep <= Repetitions; rep++)
            {
                for (int mode = 0; mode < 2; mode++)
                {
                    LedgerOrchestrator.Kerbals.CrewNameCacheEnabled = mode == 1;
                    foreach (double ut in clocks)
                    {
                        int lines = 0;
                        bool count = rep == 0 && mode == 1;
                        ParsekLog.TestSinkForTesting = line =>
                        {
                            lines++;
                            if (!count) return;
                            string kind = LineKind(line);
                            lineKinds[kind] = (lineKinds.TryGetValue(kind, out int n) ? n : 0) + 1;
                        };
                        long t0 = Stopwatch.GetTimestamp();
                        LedgerOrchestrator.RecalculateAndPatchForClockAdvance(ut, "flight-clock");
                        double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                        if (count) lineCounts.Add(lines);
                        if (rep > 0) totals[mode].Add(ms);
                    }
                    ParsekLog.TestSinkForTesting = line => { };
                    foreach (double ut in clocks)
                    {
                        var actions = new List<GameAction>(EffectiveState.ComputeELS());
                        var timing = new RecalculationTiming();
                        LedgerOrchestrator.WalkLedgerAndReconcile(actions, ut, null, timing);
                        if (rep == 0) continue;
                        foreach (RecalculationPhase p in phases)
                            samples[mode][p].Add(timing.PhaseMilliseconds(p));
                    }
                }
            }
            for (int mode = 0; mode < 2; mode++)
            {
                string label = mode == 1 ? "crew name cache on" : "crew name cache off";
                report.AppendLine(string.Format(IC, "{0}: whole crossing ms median={1:F2} p10={2:F2} p90={3:F2}",
                    label, Percentile(totals[mode], 0.5), Percentile(totals[mode], 0.1), Percentile(totals[mode], 0.9)));
                report.AppendLine("  walk phases ms, median: " + string.Join(" ",
                    phases.Select(p => p + "=" + Percentile(samples[mode][p], 0.5).ToString("F2", IC))));
            }
            report.AppendLine(string.Format(IC, "log lines per crossing (verbose on): median={0}",
                lineCounts.OrderBy(n => n).ElementAt(lineCounts.Count / 2)));
            foreach (var kv in lineKinds.OrderByDescending(k => k.Value).Take(8))
                report.AppendLine(string.Format(IC, "  {0,7} {1}", kv.Value, kv.Key));

            string results = Environment.GetEnvironmentVariable("PARSEK_LEDGER_COST_RESULTS");
            if (!string.IsNullOrEmpty(results))
                System.IO.File.WriteAllText(results, report.ToString());
            output.WriteLine(report.ToString());
        }

        private static string LineKind(string line)
        {
            int close = line.IndexOf("] ", line.IndexOf("][", StringComparison.Ordinal) + 2, StringComparison.Ordinal);
            string body = close < 0 ? line : line.Substring(close + 2);
            int cut = body.IndexOfAny(new[] { ':', '\'', '=', '(' });
            return (close < 0 ? "" : line.Substring(0, close + 1)) + " " + (cut > 0 ? body.Substring(0, cut) : body);
        }

        private static double Percentile(List<double> samples, double p)
        {
            var sorted = samples.OrderBy(v => v).ToList();
            return sorted.Count == 0 ? double.NaN : sorted[(int)Math.Round(p * (sorted.Count - 1))];
        }
    }
}
