using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.Analyzer
{
    /// <summary>
    /// Manual measuring tool: what one clock-crossing ledger recalculation costs on a real
    /// career (todo LEDGER-CLOCK-CROSSING-STALL). Reads PARSEK_LEDGER_COST_SAVE (a COPY of a
    /// save directory, required; skipped when unset), PARSEK_LEDGER_COST_UTS (the crossing
    /// clocks, comma separated) and PARSEK_LEDGER_COST_RESULTS (the report file).
    /// It runs the production walk over the save's ledger, recordings (snapshots and
    /// trajectories hydrated), trees, events and baselines, with the per-action lines on, sent
    /// to a file, and off, and times the pieces on their own. The report also carries a digest
    /// of every log line of every crossing without its wall-clock tail, and one of the whole
    /// career state it leaves (<see cref="CareerStateDump"/>); neither may change when only
    /// the cost does. With PARSEK_LEDGER_COST_UTS unset it crosses every row of the ledger
    /// and only writes the digests.
    /// It shows neither the stock patches (no KSP singletons), nor Unity's own Debug.Log, nor
    /// the Unity Mono JIT: read ratios here, milliseconds in the game's log.
    /// </summary>
    [Collection("Sequential")]
    public class LedgerRecalculationCostProbe : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const int Repetitions = 9;

        private readonly ITestOutputHelper output;

        public LedgerRecalculationCostProbe(ITestOutputHelper output)
        {
            this.output = output;
            ResetAll();
        }

        public void Dispose()
        {
            ResetAll();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        [Fact]
        [Trait("Category", "Manual")]
        public void MeasureClockCrossings()
        {
            string save = Environment.GetEnvironmentVariable("PARSEK_LEDGER_COST_SAVE");
            if (string.IsNullOrEmpty(save))
            {
                output.WriteLine("PARSEK_LEDGER_COST_SAVE not set - skipped");
                return;
            }
            double[] clocks = (Environment.GetEnvironmentVariable("PARSEK_LEDGER_COST_UTS") ?? "")
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => double.Parse(t, IC)).ToArray();
            LoadCareer(save);
            bool everyRow = clocks.Length == 0;
            if (everyRow)
                clocks = Ledger.Actions.Select(a => a.UT).Where(ut => ut > 0.0).Distinct().OrderBy(ut => ut).ToArray();
            var report = new StringBuilder();
            report.AppendLine($"save={save}");
            report.AppendLine($"recordings={RecordingStore.CommittedRecordings.Count} trees={RecordingStore.CommittedTrees.Count} " +
                $"actions={Ledger.Actions.Count} events={GameStateStore.Events.Count} baselines={GameStateStore.Baselines.Count} " +
                $"withGhostSnapshot={RecordingStore.CommittedRecordings.Count(r => r.GhostVisualSnapshot != null)} " +
                $"crossings={clocks.Length} repetitions={Repetitions}");

            MeasureDigest(report, clocks);
            if (!everyRow)
            {
                MeasureWholeCrossing(report, clocks);
                MeasurePhases(report, clocks);
                MeasurePieces(report);
            }

            string results = Environment.GetEnvironmentVariable("PARSEK_LEDGER_COST_RESULTS");
            if (!string.IsNullOrEmpty(results))
                File.WriteAllText(results, report.ToString());
            output.WriteLine(report.ToString());
        }

        private static void LoadCareer(string save)
        {
            AnalyzerModel model = SaveDirectoryLoader.Load(save, name => null);
            ConfigNode root = ConfigNode.Load(Path.Combine(save, "persistent.sfs"));
            ConfigNode game = root.GetNode("FLIGHTSTATE") != null ? root : root.GetNode("GAME");
            ConfigNode scenario = game.GetNodes("SCENARIO").Single(n => n.GetValue("name") == "ParsekScenario");
            var branchPoints = scenario.GetNodes("RECORDING_TREE").ToDictionary(
                n => n.GetValue("id"), n => RecordingTree.Load(n).BranchPoints);
            // Committed-list order is the save's tree order, as OnLoad adds them.
            foreach (RecordingTree tree in model.Trees)
            {
                tree.BranchPoints = branchPoints[tree.Id];
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddCommittedInternal(rec);
            }

            string gameState = Path.Combine(save, "Parsek", "GameState");
            string events = Path.Combine(gameState, "events.pgse");
            if (File.Exists(events))
                GameStateStore.LoadEventsFromSaveNode(ConfigNode.Load(events));
            foreach (string file in Directory.GetFiles(gameState, "baseline_*.pgsb").OrderBy(f => f, StringComparer.Ordinal))
                GameStateStore.AddBaseline(GameStateBaseline.DeserializeFrom(ConfigNode.Load(file)));
            LedgerOrchestrator.Initialize();
            Assert.True(Ledger.LoadFromFile(Path.Combine(gameState, "ledger.pgld")), "the copied ledger did not load");
        }

        private static void Cross(double ut) =>
            LedgerOrchestrator.RecalculateAndPatchForClockAdvance(ut, "flight-clock");

        private static void MeasureDigest(StringBuilder report, double[] clocks)
        {
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            var loadedIds = new HashSet<string>(Ledger.Actions.Select(a => a.ActionId));
            foreach (double ut in clocks)
            {
                var lines = new List<string>();
                ParsekLog.TestSinkForTesting = line => lines.Add(RecalculationTimingText.Strip(line));
                Cross(ut);
                List<string> state = CareerStateDump.Capture();
                // A row the recalculation itself adds (a seed) gets a random id: named by place.
                for (int i = 0; i < Ledger.Actions.Count; i++)
                    if (!loadedIds.Contains(Ledger.Actions[i].ActionId))
                        state = state.ConvertAll(l => l.Replace(Ledger.Actions[i].ActionId, "added row " + i.ToString(IC)));
                state.Sort(StringComparer.Ordinal);
                report.AppendLine(string.Format(IC,
                    "digest ut={0:R} lines={1} chars={2} sha256={3} stateLines={4} stateSha256={5}",
                    ut, lines.Count, lines.Sum(l => l.Length), Digest(lines), state.Count, Digest(state)));
            }
        }

        private static string Digest(List<string> lines)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(
                    sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines))), 0, 8).Replace("-", "");
        }

        private static void MeasureWholeCrossing(StringBuilder report, double[] clocks)
        {
            string temp = Path.GetTempFileName();
            using (var writer = new StreamWriter(temp) { AutoFlush = true })
            {
                var modes = new List<KeyValuePair<string, Action>>
                {
                    Mode("lines on, dropped by the sink", () => SetLines(line => { }, true)),
                    Mode("lines on, flushed to a file one by one", () => SetLines(writer.WriteLine, true)),
                    Mode("verbose setting off (text still built)", () => SetLines(line => { }, false)),
                    Mode("all logging suppressed (text still built)", () =>
                    {
                        SetLines(line => { }, true);
                        ParsekLog.SuppressLogging = true;
                    }),
                };
                var samples = modes.Select(m => new List<double>()).ToList();
                var bytes = new long[modes.Count];
                AppDomain.MonitoringIsEnabled = true;
                // Modes interleaved per repetition, so a busy machine moves all of them alike.
                for (int rep = 0; rep <= Repetitions; rep++)
                {
                    for (int m = 0; m < modes.Count; m++)
                    {
                        modes[m].Value();
                        long allocated = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
                        foreach (double ut in clocks)
                        {
                            long t0 = Stopwatch.GetTimestamp();
                            Cross(ut);
                            if (rep > 0)
                                samples[m].Add(Ms(Stopwatch.GetTimestamp() - t0));
                        }
                        if (rep > 0)
                            bytes[m] += AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - allocated;
                    }
                }
                report.AppendLine("whole crossing, ms (first pass dropped, modes interleaved):");
                for (int m = 0; m < modes.Count; m++)
                    report.AppendLine(string.Format(IC,
                        "  {0}: median={1:F2} sumOfCrossingMedians={6:F0} p10={2:F2} p90={3:F2} n={4} allocated/crossing={5:F2} MB",
                        modes[m].Key, Percentile(samples[m], 0.5), Percentile(samples[m], 0.1),
                        Percentile(samples[m], 0.9), samples[m].Count,
                        bytes[m] / (double)samples[m].Count / (1024.0 * 1024.0),
                        // Samples run through the clocks in order, once per repetition.
                        Enumerable.Range(0, clocks.Length).Sum(c => Percentile(
                            samples[m].Where((v, i) => i % clocks.Length == c).ToList(), 0.5))));
            }
            File.Delete(temp);
        }

        private static KeyValuePair<string, Action> Mode(string label, Action configure) =>
            new KeyValuePair<string, Action>(label, configure);

        private static void SetLines(Action<string> sink, bool verbose)
        {
            ParsekLog.TestSinkForTesting = sink;
            ParsekLog.VerboseOverrideForTesting = verbose;
        }

        private static void MeasurePhases(StringBuilder report, double[] clocks)
        {
            ParsekLog.TestSinkForTesting = line => { };
            ParsekLog.VerboseOverrideForTesting = true;
            var phases = new[] { RecalculationPhase.Project, RecalculationPhase.Walk,
                RecalculationPhase.Reconcile, RecalculationPhase.Crew };
            var samples = phases.ToDictionary(p => p, p => new List<double>());
            for (int rep = 0; rep <= Repetitions; rep++)
            {
                foreach (double ut in clocks)
                {
                    var actions = new List<GameAction>(EffectiveState.ComputeELS());
                    var timing = new RecalculationTiming();
                    LedgerOrchestrator.WalkLedgerAndReconcile(actions, ut, null, timing);
                    if (rep == 0) continue;
                    foreach (RecalculationPhase p in phases)
                        samples[p].Add(timing.PhaseMilliseconds(p));
                }
            }
            report.AppendLine("phases, ms, median: " + string.Join(" ",
                phases.Select(p => p + "=" + Percentile(samples[p], 0.5).ToString("F2", IC))));
        }

        private static void MeasurePieces(StringBuilder report)
        {
            ParsekLog.SuppressLogging = true;
            IReadOnlyList<Recording> recs = RecordingStore.CommittedRecordings;
            var actions = new List<GameAction>(EffectiveState.ComputeELS());
            report.AppendLine("pieces of one kerbals pre-pass (it runs three times per crossing), ms, median:");
            Piece(report, "  whole KerbalsModule.PrePass", () => new KerbalsModule().PrePass(actions, 1.0));
            Piece(report, "  crew names read from every snapshot", () =>
            {
                foreach (Recording rec in recs)
                    CrewReservationManager.ExtractCrewFromSnapshot(rec.GhostVisualSnapshot ?? rec.VesselSnapshot);
            });
            Piece(report, "  StartUT, EndUT and RecoveryHoldEndUT of every recording", () =>
            {
                double sink = 0.0;
                foreach (Recording rec in recs)
                    sink += rec.StartUT + rec.EndUT + KerbalsModule.RecoveryHoldEndUT(rec);
                GC.KeepAlive(sink);
            });
            Piece(report, "  IsKscRetiredFinalFlight of every recording (no bodies headless)", () =>
            {
                foreach (Recording rec in recs)
                    VesselSpawner.IsKscRetiredFinalFlight(rec);
            });
            int parts = 0, values = 0;
            foreach (Recording rec in recs)
            {
                ConfigNode snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
                if (snapshot == null) continue;
                foreach (ConfigNode part in snapshot.GetNodes("PART"))
                {
                    parts++;
                    values += part.values.Count;
                }
            }
            report.AppendLine(string.Format(IC, "  snapshot parts walked per pre-pass={0} values compared={1}", parts, values));
        }

        private static void Piece(StringBuilder report, string label, Action run)
        {
            var samples = new List<double>();
            for (int i = 0; i < 40; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                run();
                if (i >= 10) samples.Add(Ms(Stopwatch.GetTimestamp() - t0));
            }
            report.AppendLine(string.Format(IC, "{0}: {1:F3}", label, Percentile(samples, 0.5)));
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static double Percentile(List<double> samples, double p)
        {
            var sorted = samples.OrderBy(v => v).ToList();
            return sorted.Count == 0 ? double.NaN : sorted[(int)Math.Round(p * (sorted.Count - 1))];
        }
    }
}
