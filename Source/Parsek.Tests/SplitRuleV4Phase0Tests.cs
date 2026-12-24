using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Phase 0 of split rule version 4 (docs/dev/design-split-rule-v4.md 7.2): the judgment
    /// (Recording/SplitRuleV4*.cs) measured over every committed fixture save. Report-only: each
    /// fact writes its table to the test output and, when PARSEK_SPLITV4_PHASE0_DIR names a
    /// directory, to a file there; it asserts only that the run covered the fixtures and that
    /// the judgment is deterministic. A gate that fails is a result for the design, not a red
    /// suite.
    /// </summary>
    [Collection("Sequential")]
    public class SplitRuleV4Phase0Tests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly EncounterMemo memo;
        private const double Tol = 2.0;

        public SplitRuleV4Phase0Tests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
            memo = new EncounterMemo();
        }

        public void Dispose()
        {
            memo.Dispose();
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        private void Report(string name, StringBuilder sb)
        {
            output.WriteLine(sb.ToString());
            WriteScratch(name, sb);
        }

        /// <summary>Writes a measurement table to PARSEK_SPLITV4_PHASE0_DIR when it is set (never into the repo).</summary>
        internal static void WriteScratch(string name, StringBuilder sb)
        {
            string dir = Environment.GetEnvironmentVariable("PARSEK_SPLITV4_PHASE0_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, name), sb.ToString());
        }

        // ------------------------------------------------------------------ configurations

        internal sealed class Cfg
        {
            internal string Name;
            internal SplitRuleV4.Variant Variant;
            internal bool Snapshot;
            internal bool Measured;
            internal SplitRuleV4.Options Options(bool ignoreFences = false) => new SplitRuleV4.Options
            {
                Variant = Variant, UseSnapshotTier = Snapshot, IgnoreFences = ignoreFences, Log = false,
                Measure = Measured ? SplitRuleV4.MeasureCoast : (SplitRuleV4.MeasureCoastFn)null,
            };
        }

        internal static readonly Cfg[] Cfgs =
        {
            new Cfg { Name = "W", Variant = SplitRuleV4.Variant.W },
            new Cfg { Name = "A", Variant = SplitRuleV4.Variant.A },
            new Cfg { Name = "A+snap", Variant = SplitRuleV4.Variant.A, Snapshot = true },
            new Cfg { Name = "W+snap", Variant = SplitRuleV4.Variant.W, Snapshot = true },
            new Cfg { Name = "A+snap+meas", Variant = SplitRuleV4.Variant.A, Snapshot = true, Measured = true },
            new Cfg { Name = "W+snap+meas", Variant = SplitRuleV4.Variant.W, Snapshot = true, Measured = true },
        };

        private const string DefaultCfg = "A+snap";

        /// <summary>The optional measured tier (4.8.1) through the production measurer, fed the
        /// way the Profile feeds it (MissionPhaseAnalyzer.MeasureCoast).</summary>
        internal static bool MeasureCoast(SplitRuleV4.LineItem c, out SplitRuleV4.MeasuredFact first, out SplitRuleV4.MeasuredFact last)
        {
            first = last = default(SplitRuleV4.MeasuredFact);
            if (string.IsNullOrEmpty(c.Body)) return false;
            var points = new List<MeasuredOrbit.Sample>();
            var events = new List<double>();
            var recs = new HashSet<Recording>();
            foreach (SplitRuleV4.LineSec s in c.Secs)
            {
                recs.Add(s.Rec);
                if (s.OnRails || s.S.source == TrackSectionSource.Predicted) continue;
                List<TrajectoryPoint> frames = s.S.referenceFrame == ReferenceFrame.Relative ? s.S.bodyFixedFrames
                    : s.S.referenceFrame == ReferenceFrame.Absolute ? s.S.frames : null;
                if (frames == null) continue;
                foreach (TrajectoryPoint p in frames)
                {
                    if (p.ut < s.Start - 1e-6 || p.ut > s.End + 1e-6) continue;
                    if (!string.Equals(p.bodyName, c.Body, StringComparison.Ordinal)) continue;
                    points.Add(new MeasuredOrbit.Sample(p.ut, p.latitude, p.longitude, p.altitude));
                }
            }
            if (points.Count == 0) return false;
            foreach (Recording r in recs)
                if (r?.PartEvents != null)
                    foreach (PartEvent e in r.PartEvents)
                        if (e.eventType == PartEventType.EngineIgnited || e.eventType == PartEventType.EngineShutdown
                            || e.eventType == PartEventType.EngineThrottle || e.eventType == PartEventType.RCSActivated
                            || e.eventType == PartEventType.RCSStopped || e.eventType == PartEventType.RCSThrottle)
                            if (e.ut >= c.Start - 60 && e.ut <= c.End + 60) events.Add(e.ut);
            events.Sort();
            var f = RecordingOptimizer.StockBodyFacts(c.Body);
            if (!f.Known) return false;
            var body = new MeasuredOrbit.BodyConstants(f.Radius, f.GravParameter, f.RotationPeriod);
            MeasuredOrbit.TryMeasureCoast(points, c.Start, c.End, events, body, out MeasuredOrbit.CoastMeasurement m);
            if (!m.HasFirst && !m.HasLast) return false;
            first = ToFact(m.HasFirst ? m.First : m.Last, f, c.Body);
            last = ToFact(m.HasLast ? m.Last : m.First, f, c.Body);
            return true;
        }

        private static SplitRuleV4.MeasuredFact ToFact(MeasuredOrbit.Elements e, RecordingOptimizer.BodyFacts f, string body)
        {
            ProfileOrbit o = MissionPhaseAnalyzer.FromMeasured(e, f, body);
            return new SplitRuleV4.MeasuredFact
            {
                Sma = e.SemiMajorAxis, PeriapsisRadius = e.PeriapsisRadius, ApoapsisRadius = e.ApoapsisRadius,
                Closed = e.Closed,
                Energy = o.Energy == ProfileOrbitEnergy.Bound ? SplitRuleV4.Energy.Bound
                    : o.Energy == ProfileOrbitEnergy.Escaping ? SplitRuleV4.Energy.Escaping : SplitRuleV4.Energy.Unknown,
                Periapsis = o.Periapsis == ProfilePeriapsis.Clear ? SplitRuleV4.Periapsis.Clear
                    : o.Periapsis == ProfilePeriapsis.InAir ? SplitRuleV4.Periapsis.InAir
                    : o.Periapsis == ProfilePeriapsis.SubSurface ? SplitRuleV4.Periapsis.SubSurface
                    : SplitRuleV4.Periapsis.Unknown,
            };
        }

        // ------------------------------------------------------------------ fixture helpers

        internal static void LoadSnapshots(string saveDir, bool withoutParts = false)
        {
            LoadSnapshots(saveDir, RecordingStore.CommittedRecordings.ToList(), withoutParts);
        }

        /// <summary>The snapshots of some of a loaded fixture's recordings.</summary>
        internal static void LoadSnapshots(string saveDir, IEnumerable<Recording> recordings, bool withoutParts)
        {
            string dir = Path.Combine(saveDir, "Parsek", "Recordings");
            foreach (Recording rec in recordings)
            {
                string v = Path.Combine(dir, rec.RecordingId + "_vessel.craft");
                string g = Path.Combine(dir, rec.RecordingId + "_ghost.craft");
                if (!File.Exists(v) && !File.Exists(g)) continue;
                try { FixtureCorpus.LoadSnapshotSidecars(rec, v, g, withoutParts); }
                catch (Exception) { }
            }
        }

        internal static ConfigNode ScenarioAt(string saveDir) => FixtureCorpus.ScenarioNode(saveDir);

        internal static List<RecordingTree> Trees()
            => RecordingStore.CommittedTrees.GroupBy(t => t.Id).Select(g => g.First()).ToList();

        /// <summary>Loads a fixture fresh, with snapshots but without their parts (the version 4
        /// judgment reads a snapshot's ORBIT; stored rows and versions 1 to 3 read none of it, and
        /// reading the snapshots is most of a load; a caller that compares whole snapshots loads them
        /// itself, for the recordings it compares), optionally forced to a version and
        /// optimized.</summary>
        internal static bool Load(string saveDir, int forceVersion, bool snapshots = true)
        {
            OptimizerRepeatPassSweepTests.Reset();
            if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0) return false;
            if (snapshots) LoadSnapshots(saveDir, withoutParts: true);
            if (forceVersion > 0)
            {
                RecordingOptimizer.ForceSplitRuleVersionForTesting(RecordingStore.CommittedRecordings.ToList(), forceVersion);
                CommittedListOptimizer.RunOptimizationPass();
            }
            return true;
        }

        internal sealed class PLine
        {
            internal string Key;
            internal string Fixture;
            internal double Start, End;
            internal readonly List<KeyValuePair<double, string>> Edges = new List<KeyValuePair<double, string>>();
            internal readonly HashSet<string> PieceIds = new HashSet<string>(StringComparer.Ordinal);
            internal List<double> Committed, V2, V3;
            internal readonly Dictionary<string, List<double>> V4 = new Dictionary<string, List<double>>();
        }

        /// <summary>The drawn non-EVA lines of the Profile, built the way the window builds it,
        /// with their phase edges and their row boundaries (piece starts and ends inside the line).</summary>
        internal static Dictionary<string, PLine> ProfileLines(string fixture, ConfigNode scen)
        {
            var result = new Dictionary<string, PLine>(StringComparer.Ordinal);
            List<RecordingTree> trees = Trees();
            List<Mission> ms = MissionProfileFixtureTests.LoadMissions(scen);
            List<RecordingSupersedeRelation> rels = MissionProfileFixtureTests.LoadSupersedes(scen);
            HashSet<string> effective = rels.Count > 0 ? MissionProfileFixtureTests.EffectiveIds(trees, rels) : null;
            foreach (RecordingTree tree in trees)
            {
                Mission mission = ms.FirstOrDefault(m => m.TreeId == tree.Id) ?? new Mission("m-" + tree.Id, tree.Id, tree.TreeName);
                MissionProfileFixtureTests.Built b;
                try
                {
                    b = MissionProfileFixtureTests.BuildLikeTheWindow(trees, tree.Id,
                        id => trees.FirstOrDefault(t => t.Id == id)?.TreeName, mission, effective, rels);
                }
                catch (Exception) { continue; }
                foreach (MissionProfileLine l in MissionProfileLineBuilder.All(b.Profile.Lines))
                {
                    if (l.Plan == null || !l.IsDrawn || l.Plan.IsEva) continue;
                    var p = new PLine { Key = tree.Id + "/" + l.LineId, Fixture = fixture, Start = l.Plan.StartUT, End = l.Plan.EndUT };
                    var bounds = new List<double>();
                    foreach (Recording r in l.Pieces)
                    {
                        p.PieceIds.Add(r.RecordingId);
                        foreach (double u in new[] { r.StartUT, r.EndUT })
                            if (u > p.Start + 0.5 && u < p.End - 0.5) bounds.Add(u);
                    }
                    p.Committed = bounds;
                    for (int k = 1; k < l.Plan.Phases.Count; k++)
                        p.Edges.Add(new KeyValuePair<double, string>(l.Plan.Phases[k].StartUT,
                            l.Plan.Phases[k - 1].Kind + " > " + l.Plan.Phases[k].Kind));
                    result[p.Key] = p;
                }
            }
            return result;
        }

        private static bool Near(IEnumerable<double> xs, double u) => xs != null && xs.Any(x => Math.Abs(x - u) <= Tol);

        private static string F1(double v) => v.ToString("F1", Ic);

        // ------------------------------------------------------------------ statistics

        private sealed class RuleStats
        {
            internal int Total, FenceLost, Spacing, Guard, V2Refused, Halves, Kept;
        }

        private sealed class CfgStats
        {
            internal int Lines, Maneuvers, UnknownSide, UnknownPeAfter, KeepsKind, Correction, Snapped, AtPieceEdge;
            internal int SnapshotDecided, TerminalDecided, MeasuredDecided, HeldDecided;
            internal int FenceGained;
            internal int R13;
            internal readonly SortedDictionary<string, RuleStats> Rules = new SortedDictionary<string, RuleStats>(StringComparer.Ordinal);
            internal readonly SortedDictionary<string, int> Guards = new SortedDictionary<string, int>(StringComparer.Ordinal);
            /// <summary>G2a holds by rule, with how many of them have a real stay after them
            /// (the designer data behind revision 3's A6 release), and the A6 releases.</summary>
            internal readonly SortedDictionary<string, int[]> G2aByRule = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            internal int StayRealReleased;
            internal readonly List<double> Delays = new List<double>();
            internal readonly SortedDictionary<string, int> OffEdge = new SortedDictionary<string, int>(StringComparer.Ordinal);
            internal int OffEdgeTotal;
            internal RuleStats R(string rule)
            {
                if (!Rules.TryGetValue(rule, out var s)) Rules[rule] = s = new RuleStats();
                return s;
            }
        }

        private static string GuardKey(string reason)
        {
            if (reason == null) return "?";
            int i = reason.IndexOf(':');
            return i > 0 ? reason.Substring(0, i) : reason;
        }

        private static void Accumulate(CfgStats st, SplitRuleV4.LineInput line, SplitRuleV4.Judgment j, SplitRuleV4.Judgment noFence)
        {
            st.Lines++;
            st.Maneuvers += j.Maneuvers.Count;
            double[] switchStarts = line.Pieces.Where(p => p.EntersBySwitch).Select(p => p.Rec.StartUT).ToArray();
            foreach (SplitRuleV4.CutCandidate c in j.Verdicts)
            {
                if (c.Rule == SplitRuleV4.Rule.None)
                {
                    if (c.Status == SplitRuleV4.Status.Correction) st.Correction++;
                    else if (c.Status == SplitRuleV4.Status.KeepsKind) st.KeepsKind++;
                    else if (c.Reason == "unknown-periapsis-after") st.UnknownPeAfter++;
                    else st.UnknownSide++;
                    continue;
                }
                var rs = st.R(c.Rule.ToString());
                rs.Total++;
                if (c.Snapped) st.Snapped++;
                if (c.AtPieceEdge) st.AtPieceEdge++;
                if (c.BeforeTier == SplitRuleV4.Tier.Snapshot || c.AfterTier == SplitRuleV4.Tier.Snapshot) st.SnapshotDecided++;
                if (c.BeforeTier == SplitRuleV4.Tier.Terminal || c.AfterTier == SplitRuleV4.Tier.Terminal) st.TerminalDecided++;
                if (c.BeforeTier == SplitRuleV4.Tier.Measured || c.AfterTier == SplitRuleV4.Tier.Measured) st.MeasuredDecided++;
                if (c.BeforeTier == SplitRuleV4.Tier.Held || c.AfterTier == SplitRuleV4.Tier.Held) st.HeldDecided++;
                switch (c.Status)
                {
                    case SplitRuleV4.Status.Guard:
                        rs.Guard++;
                        string g = GuardKey(c.Reason);
                        st.Guards[g] = st.Guards.TryGetValue(g, out int n) ? n + 1 : 1;
                        if (c.Reason == "G2a")
                        {
                            if (!st.G2aByRule.TryGetValue(c.Rule.ToString(), out int[] gr)) st.G2aByRule[c.Rule.ToString()] = gr = new int[2];
                            gr[0]++;
                            if (SplitRuleV4.StayIsReal(j, c.M, out _)) gr[1]++;
                        }
                        break;
                    case SplitRuleV4.Status.V2Refused: rs.V2Refused++; break;
                    case SplitRuleV4.Status.Spacing: rs.Spacing++; break;
                    case SplitRuleV4.Status.Halves: rs.Halves++; break;
                    case SplitRuleV4.Status.Kept:
                        rs.Kept++;
                        if (c.StayReal) st.StayRealReleased++;
                        if (!double.IsInfinity(c.DecisionUT) && !double.IsNaN(c.DecisionUT))
                            st.Delays.Add(Math.Max(0, c.DecisionUT - c.CutUT));
                        foreach (double s in switchStarts)
                            if (c.CutUT < s && c.DecisionUT >= s) { st.R13++; break; }
                        break;
                }
            }
            if (noFence != null)
            {
                var fenced = new HashSet<string>(j.Kept.Select(c => c.Rule + "@" + F1(c.CutUT)));
                foreach (SplitRuleV4.CutCandidate c in noFence.Kept)
                {
                    if (fenced.Contains(c.Rule + "@" + F1(c.CutUT))) continue;
                    if (j.Kept.Any(k => k.Rule == c.Rule && Math.Abs(k.CutUT - c.CutUT) <= 1.0)) continue;
                    st.R(c.Rule.ToString()).FenceLost++;
                }
                foreach (SplitRuleV4.CutCandidate c in j.Kept)
                    if (!noFence.Kept.Any(k => k.Rule == c.Rule && Math.Abs(k.CutUT - c.CutUT) <= 1.0)) st.FenceGained++;
            }
        }

        private static string Percentile(List<double> xs, double p)
        {
            if (xs.Count == 0) return "-";
            var s = xs.OrderBy(x => x).ToList();
            int i = (int)Math.Floor(p * (s.Count - 1));
            return s[i].ToString("F0", Ic);
        }

        // ------------------------------------------------------------------ item 2: the edge table

        private sealed class FixtureRun
        {
            internal string Fixture;
            internal Dictionary<string, PLine> Lines;
            internal readonly Dictionary<string, List<KeyValuePair<SplitRuleV4.LineInput, SplitRuleV4.Judgment>>> Judgments
                = new Dictionary<string, List<KeyValuePair<SplitRuleV4.LineInput, SplitRuleV4.Judgment>>>();
        }

        [Fact]
        public void Phase0_EdgeTable_ProfileEdgesAgainstRowBoundaries()
        {
            var stats = Cfgs.ToDictionary(c => c.Name, c => new CfgStats());
            var runs = new List<FixtureRun>();
            int fixtures = 0, unmapped = 0, deterministicChecks = 0;
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                ConfigNode scen = MissionProfileFixtureTests.ScenarioNode(fixture);
                List<RecordingSupersedeRelation> rels = MissionProfileFixtureTests.LoadSupersedes(scen);
                if (!Load(dir, 0)) continue;
                fixtures++;
                var run = new FixtureRun { Fixture = fixture, Lines = ProfileLines(fixture, scen) };
                var recToLine = new Dictionary<string, PLine>(StringComparer.Ordinal);
                foreach (PLine p in run.Lines.Values) foreach (string id in p.PieceIds) recToLine[id] = p;
                foreach (Cfg cfg in Cfgs)
                {
                    var list = new List<KeyValuePair<SplitRuleV4.LineInput, SplitRuleV4.Judgment>>();
                    foreach (RecordingTree tree in Trees())
                        foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                        {
                            SplitRuleV4.Judgment j = SplitRuleV4.Judge(line, cfg.Options());
                            SplitRuleV4.Judgment nf = SplitRuleV4.Judge(line, cfg.Options(ignoreFences: true));
                            Accumulate(stats[cfg.Name], line, j, nf);
                            list.Add(new KeyValuePair<SplitRuleV4.LineInput, SplitRuleV4.Judgment>(line, j));
                            if (cfg.Name == DefaultCfg)
                            {
                                // Determinism: a second judgment of the same line gives the same cut set.
                                // Outside the memo, so it also proves the remembered encounters are the
                                // ones the judgment computes.
                                SplitRuleV4.Judgment again = EncounterMemo.Bypass(() => SplitRuleV4.Judge(line, cfg.Options()));
                                Assert.Equal(CutSet(j), CutSet(again));
                                deterministicChecks++;
                            }
                            foreach (SplitRuleV4.CutCandidate c in j.Kept)
                            {
                                if (c.CutRec == null || !recToLine.TryGetValue(c.CutRec.RecordingId, out PLine p)) { if (cfg.Name == DefaultCfg) unmapped++; continue; }
                                if (!p.V4.TryGetValue(cfg.Name, out var cuts)) p.V4[cfg.Name] = cuts = new List<double>();
                                if (c.CutUT > p.Start + 0.5 && c.CutUT < p.End - 0.5) cuts.Add(c.CutUT);
                            }
                        }
                    run.Judgments[cfg.Name] = list;
                }
                Load(dir, RecordingOptimizer.SplitRuleVersionPassRules);
                foreach (var kv in ProfileLines(fixture, scen))
                    if (run.Lines.TryGetValue(kv.Key, out PLine p)) p.V2 = kv.Value.Committed;
                Load(dir, RecordingOptimizer.SplitRuleVersionBurnCuts);
                foreach (var kv in ProfileLines(fixture, scen))
                    if (run.Lines.TryGetValue(kv.Key, out PLine p)) p.V3 = kv.Value.Committed;
                runs.Add(run);
            }

            // Edge table by kind.
            var kinds = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            int cols = 4 + Cfgs.Length;
            int lines = 0, edges = 0;
            var lost = new List<string>();
            var gained = new List<string>();
            foreach (FixtureRun run in runs)
            {
                foreach (PLine p in run.Lines.Values)
                {
                    lines++;
                    foreach (var e in p.Edges)
                    {
                        edges++;
                        if (!kinds.TryGetValue(e.Value, out int[] row)) kinds[e.Value] = row = new int[cols];
                        row[0]++;
                        if (Near(p.Committed, e.Key)) row[1]++;
                        bool v2 = Near(p.V2, e.Key);
                        if (v2) row[2]++;
                        bool v3 = Near(p.V3, e.Key);
                        if (v3) row[3]++;
                        for (int k = 0; k < Cfgs.Length; k++)
                        {
                            p.V4.TryGetValue(Cfgs[k].Name, out var cuts);
                            bool v4 = v2 || Near(cuts, e.Key);
                            if (v4) row[4 + k]++;
                            if (Cfgs[k].Name == DefaultCfg)
                            {
                                if (v3 && !v4) lost.Add(EdgeLine(run, p, e, Cfgs[k].Name));
                                if (!v3 && v4) gained.Add(EdgeLine(run, p, e, Cfgs[k].Name));
                            }
                        }
                    }
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("# Split rule v4 Phase 0: Profile edges against row boundaries (2 s join)");
            sb.AppendLine(string.Format(Ic, "fixtures={0} lines={1} edges={2} unmappedKeptCuts({3})={4} determinismChecks={5}",
                fixtures, lines, edges, DefaultCfg, unmapped, deterministicChecks));
            sb.Append("| Edge | edges | committed | v2 | v3 |");
            foreach (Cfg c in Cfgs) sb.Append(" v4 " + c.Name + " |");
            sb.AppendLine();
            var totals = new int[cols];
            foreach (var kv in kinds.OrderByDescending(k => k.Value[0]).ThenBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.Append("| " + kv.Key + " |");
                for (int i = 0; i < cols; i++) { sb.Append(" " + kv.Value[i] + " |"); totals[i] += kv.Value[i]; }
                sb.AppendLine();
            }
            sb.Append("| TOTAL |");
            for (int i = 0; i < cols; i++) sb.Append(" " + totals[i] + " |");
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## Lost against v3 (" + DefaultCfg + "): " + lost.Count);
            foreach (string l in lost) sb.AppendLine(l);
            sb.AppendLine("## Gained against v3 (" + DefaultCfg + "): " + gained.Count);
            foreach (string g in gained) sb.AppendLine(g);

            // Off-edge cuts (R6) for the default configuration.
            foreach (FixtureRun run in runs)
                foreach (var kv in run.Judgments[DefaultCfg])
                    foreach (SplitRuleV4.CutCandidate c in kv.Value.Kept)
                    {
                        PLine p = run.Lines.Values.FirstOrDefault(x => c.CutRec != null && x.PieceIds.Contains(c.CutRec.RecordingId));
                        if (p == null) continue;
                        if (p.Edges.Any(e => Math.Abs(e.Key - c.CutUT) <= Tol)) continue;
                        var st = stats[DefaultCfg];
                        string key = c.Rule + " role=" + c.Role;
                        st.OffEdge[key] = st.OffEdge.TryGetValue(key, out int n) ? n + 1 : 1;
                        st.OffEdgeTotal++;
                    }

            sb.AppendLine();
            sb.AppendLine("## Candidates by rule (total; fence-lost; spacing; guard; v2-refused; halves; kept)");
            foreach (Cfg cfg in Cfgs)
            {
                CfgStats st = stats[cfg.Name];
                sb.AppendLine(string.Format(Ic,
                    "### {0}: lines={1} maneuvers={2} unknownSide={3} unknownPeriapsisAfter={4} keepsKind={5} correction={6} snapped={7} atPieceEdge={8} fenceGained={9}",
                    cfg.Name, st.Lines, st.Maneuvers, st.UnknownSide, st.UnknownPeAfter, st.KeepsKind, st.Correction, st.Snapped, st.AtPieceEdge, st.FenceGained));
                sb.AppendLine("| Rule | total | fence | spacing | guard | v2 | halves | kept |");
                int[] sum = new int[7];
                foreach (var kv in st.Rules)
                {
                    var r = kv.Value;
                    sb.AppendLine(string.Format(Ic, "| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} |",
                        kv.Key, r.Total, r.FenceLost, r.Spacing, r.Guard, r.V2Refused, r.Halves, r.Kept));
                    sum[0] += r.Total; sum[1] += r.FenceLost; sum[2] += r.Spacing; sum[3] += r.Guard; sum[4] += r.V2Refused; sum[5] += r.Halves; sum[6] += r.Kept;
                }
                sb.AppendLine(string.Format(Ic, "| all | {0} | {1} | {2} | {3} | {4} | {5} | {6} |", sum[0], sum[1], sum[2], sum[3], sum[4], sum[5], sum[6]));
                sb.AppendLine("guards: " + string.Join(", ", st.Guards.Select(g => g.Key + " " + g.Value)));
                sb.AppendLine(string.Format(Ic, "G2a holds by rule (held / of them with a real stay after): {0}; A6 kept by a real stay: {1}",
                    st.G2aByRule.Count == 0 ? "none" : string.Join(", ", st.G2aByRule.Select(g => g.Key + " " + g.Value[0] + "/" + g.Value[1])),
                    st.StayRealReleased));
                sb.AppendLine(string.Format(Ic, "decided by: snapshot={0} terminal={1} measured={2} held={3}",
                    st.SnapshotDecided, st.TerminalDecided, st.MeasuredDecided, st.HeldDecided));
                sb.AppendLine(string.Format(Ic, "decision delay (kept, s): n={0} median={1} p90={2} over1h={3}; R13 (evidence after a switch-continuation start)={4}",
                    st.Delays.Count, Percentile(st.Delays, 0.5), Percentile(st.Delays, 0.9), st.Delays.Count(d => d > 3600), st.R13));
                if (cfg.Name == DefaultCfg)
                    sb.AppendLine("off-edge kept cuts (R6): " + st.OffEdgeTotal + " = "
                        + string.Join(", ", st.OffEdge.Select(o => o.Key + " " + o.Value)));
                sb.AppendLine();
            }

            // R11 for the default configuration.
            int r11 = 0;
            var r11List = new List<string>();
            foreach (FixtureRun run in runs)
                foreach (var kv in run.Judgments[DefaultCfg])
                {
                    int extra = ExtraV2CutsFromV4(kv.Value, out string where);
                    if (extra > 0) { r11 += extra; r11List.Add(run.Fixture + " " + kv.Key.Key + " " + where); }
                }
            sb.AppendLine("## R11 (version-2 cuts that only exist because of a v4 cut, " + DefaultCfg + "): " + r11);
            foreach (string s in r11List) sb.AppendLine(s);

            // Per-line verdict dump for the default configuration (the reading behind every number).
            sb.AppendLine();
            sb.AppendLine("## Verdicts (" + DefaultCfg + ")");
            foreach (FixtureRun run in runs)
                foreach (var kv in run.Judgments[DefaultCfg])
                    foreach (SplitRuleV4.CutCandidate c in kv.Value.Verdicts)
                        sb.AppendLine(run.Fixture + " " + SplitRuleV4.Describe(kv.Value, c) + " reason=" + c.Reason
                            + " role=" + (c.Role ?? "-") + " " + Neighbours(kv.Value, c.M));

            Report("edge-table.md", sb);
            Assert.True(fixtures >= 50, "the measurement must cover the fixture inventory, covered " + fixtures);
            Assert.True(deterministicChecks > 0);
        }

        private static string Neighbours(SplitRuleV4.Judgment j, SplitRuleV4.LineManeuver m)
        {
            string ItemText(int i)
            {
                if (i < 0 || i >= j.Items.Count) return "none";
                var it = j.Items[i];
                string s = it.Type + "(" + it.Regime + "," + (it.Body ?? "?") + "," + F1(it.Start) + "-" + F1(it.End);
                if (it.Type == SplitRuleV4.LineItemType.Fence) s += "," + it.Fence.Kind + ",snaps=" + it.Fence.Snapshots.Count;
                if (it.Type == SplitRuleV4.LineItemType.Coast)
                    s += ",start=" + SplitRuleV4.TierLabel(it.StartFact?.Tier ?? SplitRuleV4.Tier.None)
                        + ":" + SplitRuleV4.KindLabel(it.StartFact?.Kind ?? SplitRuleV4.CoastKind.Unknown)
                        + ",end=" + SplitRuleV4.TierLabel(it.EndFact?.Tier ?? SplitRuleV4.Tier.None)
                        + ":" + SplitRuleV4.KindLabel(it.EndFact?.Kind ?? SplitRuleV4.CoastKind.Unknown)
                        + ",reach=" + (it.EndFact?.Reaches ?? "-") + ",revs=" + it.Revolutions.ToString("F2", Ic);
                return s + ")";
            }
            return "prev=" + ItemText(m.FirstItem - 1) + " next=" + ItemText(m.LastItem + 1) + " next2=" + ItemText(m.LastItem + 2);
        }

        private static string CutSet(SplitRuleV4.Judgment j)
            => string.Join(";", j.Verdicts.Select(c => c.Rule + "@" + F1(c.CutUT) + ":" + c.Status + ":" + c.Reason));

        private static string EdgeLine(FixtureRun run, PLine p, KeyValuePair<double, string> e, string cfg)
        {
            // The verdicts of the maneuvers near the edge, on the v4 line that holds the line's pieces.
            var near = new List<string>();
            foreach (var kv in run.Judgments[cfg])
            {
                if (!kv.Key.Pieces.Any(x => p.PieceIds.Contains(x.Rec.RecordingId))) continue;
                foreach (SplitRuleV4.CutCandidate c in kv.Value.Verdicts)
                {
                    double lo = c.M.Start - 60, hi = c.M.End + 60;
                    if (e.Key < lo || e.Key > hi) continue;
                    near.Add(string.Format(Ic, "man=[{0},{1}] {2}->{3} {4} {5} {6} cut={7}",
                        F1(c.M.Start), F1(c.M.End), SplitRuleV4.KindLabel(c.M.Before?.Kind ?? SplitRuleV4.CoastKind.Unknown),
                        SplitRuleV4.KindLabel(c.M.After?.Kind ?? SplitRuleV4.CoastKind.Unknown), SplitRuleV4.RuleLabel(c.Rule),
                        c.Status, c.Reason, F1(c.CutUT)));
                }
            }
            return string.Format(Ic, "- {0} {1} {2} at {3}: {4}", run.Fixture, p.Key, e.Value, F1(e.Key),
                near.Count == 0 ? "no maneuver within 60 s" : string.Join(" | ", near));
        }

        /// <summary>R11: version-2 cuts on the line's rows once the v4 cuts are made (each row
        /// a version-2 view of its own, the tail carrying the candidate's role) that the whole
        /// line's version-2 view does not make.</summary>
        private static int ExtraV2CutsFromV4(SplitRuleV4.Judgment j, out string where)
        {
            where = "";
            var cuts = j.Kept.Where(c => !c.AtPieceEdge).OrderBy(c => c.CutUT).ToList();
            if (cuts.Count == 0 || j.JoinView == null) return 0;
            Recording join = j.JoinView;
            var whole = new HashSet<string>(j.V2Cuts.Select(F1));
            int extra = 0;
            var bounds = new List<double> { double.NegativeInfinity };
            bounds.AddRange(cuts.Select(c => c.CutUT));
            bounds.Add(double.PositiveInfinity);
            for (int k = 0; k + 1 < bounds.Count; k++)
            {
                var sub = new Recording
                {
                    RecordingId = join.RecordingId + "#" + k,
                    SplitRuleVersion = RecordingOptimizer.SplitRuleVersionPassRules,
                    SegmentRole = k == 0 ? join.SegmentRole : cuts[k - 1].Role,
                    IsDebris = join.IsDebris,
                    LaunchSiteName = k == 0 ? join.LaunchSiteName : null,
                    StartSituation = k == 0 ? join.StartSituation : null,
                    StartBodyName = join.StartBodyName,
                };
                if (k + 2 == bounds.Count)
                {
                    sub.TerminalStateValue = join.TerminalStateValue;
                    sub.TerminalOrbitBody = join.TerminalOrbitBody;
                    sub.TerminalOrbitSemiMajorAxis = join.TerminalOrbitSemiMajorAxis;
                    sub.TerminalOrbitEccentricity = join.TerminalOrbitEccentricity;
                    sub.TerminalOrbitEpoch = join.TerminalOrbitEpoch;
                }
                foreach (TrackSection s in join.TrackSections)
                    if (s.startUT >= bounds[k] - 1e-6 && s.startUT < bounds[k + 1] - 1e-6) sub.TrackSections.Add(s);
                foreach (TrajectoryPoint pt in join.Points)
                    if (pt.ut >= bounds[k] && pt.ut <= bounds[k + 1]) sub.Points.Add(pt);
                foreach (OrbitSegment os in join.OrbitSegments)
                    if (os.endUT > bounds[k] && os.startUT < bounds[k + 1]) sub.OrbitSegments.Add(os);
                if (sub.TrackSections.Count < 2) continue;
                var map = RecordingOptimizer.BuildPassMap(sub);
                for (int s = 1; s < sub.TrackSections.Count; s++)
                {
                    if (!RecordingOptimizer.IsSplittableBoundaryV2(sub, s, map, out var reason)
                        || !RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(sub, s))
                        continue;
                    string u = F1(sub.TrackSections[s].startUT);
                    if (whole.Contains(u)) continue;
                    extra++;
                    where += u + "(" + reason + ") ";
                }
            }
            return extra;
        }

        // ------------------------------------------------------------------ item 5: R9

        // One pass over the fixtures per version, and the one that loads snapshots in two halves:
        // all in one test is over the 10 s a CI test may take.
        [Theory]
        [InlineData(0, 0, 1)]
        [InlineData(RecordingOptimizer.SplitRuleVersionPassRules, 0, 2)]
        [InlineData(RecordingOptimizer.SplitRuleVersionPassRules, 1, 2)]
        [InlineData(RecordingOptimizer.SplitRuleVersionBurnCuts, 0, 1)]
        public void Phase0_R9_NoRowBoundaryInsideAPredictedTail(int version, int part, int parts)
        {
            string label = version == 0 ? "committed" : "v" + version;
            var sb = new StringBuilder();
            sb.AppendLine("# R9: row boundaries inside a predicted section or after the last flown section");
            int fixtures = 0;
            var counts = new Dictionary<string, int[]>();
            var details = new List<string>();
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees().Where((f, index) => index % parts == part))
            {
                string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                ConfigNode scen = MissionProfileFixtureTests.ScenarioNode(fixture);
                List<RecordingSupersedeRelation> rels = MissionProfileFixtureTests.LoadSupersedes(scen);
                if (!Load(dir, version, snapshots: version == RecordingOptimizer.SplitRuleVersionPassRules)) continue;
                fixtures++;
                if (!counts.TryGetValue(label, out int[] c)) counts[label] = c = new int[4];
                foreach (RecordingTree tree in Trees())
                    foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                    {
                        List<SplitRuleV4.LineSec> all = SplitRuleV4.BuildSections(line.Pieces);
                        double lastFlown = all.Count > 0 ? all[all.Count - 1].End : double.NaN;
                        for (int p = 1; p < line.Pieces.Count; p++)
                        {
                            if (!line.Pieces[p].EntersByChain) continue;
                            c[0]++;
                            Recording r = line.Pieces[p].Rec;
                            Recording prev = line.Pieces[p - 1].Rec;
                            bool nextPred = r.TrackSections.Count > 0 && r.TrackSections[0].source == TrackSectionSource.Predicted;
                            bool prevPred = prev.TrackSections.Count > 0
                                && prev.TrackSections[prev.TrackSections.Count - 1].source == TrackSectionSource.Predicted;
                            if (nextPred && prevPred) { c[1]++; details.Add(label + " " + fixture + " " + line.Key + " inside predicted at " + F1(r.StartUT)); }
                            else if (nextPred) { c[2]++; details.Add(label + " " + fixture + " " + line.Key + " at the flown/predicted seam " + F1(r.StartUT)); }
                            else if (!double.IsNaN(lastFlown) && r.StartUT > lastFlown + 1e-3)
                            { c[3]++; details.Add(label + " " + fixture + " " + line.Key + " after the last flown section " + F1(r.StartUT)); }
                        }
                        if (version == RecordingOptimizer.SplitRuleVersionPassRules)
                        {
                            if (!counts.TryGetValue("v4 cuts", out int[] v)) counts["v4 cuts"] = v = new int[4];
                            SplitRuleV4.Judgment j = SplitRuleV4.Judge(line, Cfgs[2].Options());
                            foreach (SplitRuleV4.CutCandidate k in j.Kept)
                            {
                                v[0]++;
                                bool pred = k.CutRec != null && k.CutSection >= 0 && k.CutSection < k.CutRec.TrackSections.Count
                                    && k.CutRec.TrackSections[k.CutSection].source == TrackSectionSource.Predicted;
                                if (pred) { v[1]++; details.Add("v4 " + fixture + " " + line.Key + " cut in predicted at " + F1(k.CutUT)); }
                                if (!double.IsNaN(lastFlown) && k.CutUT > lastFlown + 1e-3) { v[3]++; details.Add("v4 " + fixture + " " + line.Key + " cut after flown " + F1(k.CutUT)); }
                            }
                        }
                    }
            }
            sb.AppendLine("fixtures=" + fixtures);
            sb.AppendLine("| rows | chain boundaries (or v4 cuts) | inside predicted | at the flown/predicted seam | after the last flown section |");
            foreach (var kv in counts)
                sb.AppendLine(string.Format(Ic, "| {0} | {1} | {2} | {3} | {4} |", kv.Key, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3]));
            foreach (string d in details) sb.AppendLine(d);
            Report("r9-predicted-" + label + (parts > 1 ? "-" + part.ToString(Ic) : "") + ".md", sb);
            Assert.True(fixtures >= 50 / parts, "covered " + fixtures);
        }

        // ------------------------------------------------------------------ item 3: re-aim

        private static string Verdict(List<OrbitSegment> segs, IBodyInfo bodies)
        {
            if (segs == null || segs.Count == 0) return null;
            var sorted = new List<OrbitSegment>(segs);
            sorted.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            ReaimMissionPlan plan = ReaimClassifier.Classify(sorted, bodies);
            if (!plan.Supported) return null;
            int cuts = ReaimLoiterCompressor.ComputeCuts(sorted, bodies.GravParameter).Count;
            return string.Format(Ic, "{0}->{1} cuts={2}", plan.LaunchBody, plan.TargetBody, cuts);
        }

        /// <summary>Per tree: the re-aim verdicts of its rows, each row partitioned at the given
        /// cuts (recording id -> cut UTs) as SplitAtSection partitions the orbit segments.</summary>
        internal static Dictionary<string, string> ReaimKeys(IBodyInfo bodies, Dictionary<string, List<double>> cutsByRec,
            Dictionary<string, string> rowsOut)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var group in RecordingStore.CommittedRecordings.GroupBy(r => r.TreeId ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var keys = new List<string>();
                var rows = new StringBuilder();
                foreach (Recording rec in group.OrderBy(r => r.StartUT))
                {
                    var remaining = rec.OrbitSegments?.ToList() ?? new List<OrbitSegment>();
                    rows.Append(F1(rec.StartUT) + " ");
                    if (cutsByRec != null && cutsByRec.TryGetValue(rec.RecordingId, out var cuts))
                        foreach (double cut in cuts.OrderBy(u => u))
                        {
                            string v = Verdict(remaining.Where(s => s.startUT < cut).ToList(), bodies);
                            if (v != null) keys.Add(v);
                            remaining = remaining.Where(s => s.startUT >= cut).ToList();
                            rows.Append(F1(cut) + "* ");
                        }
                    string last = Verdict(remaining, bodies);
                    if (last != null) keys.Add(last);
                }
                result[group.Key] = keys.Count > 0 ? string.Join(" ; ", keys) : null;
                if (rowsOut != null) rowsOut[group.Key] = rows.ToString().Trim();
            }
            return result;
        }

        [Fact]
        public void Phase0_Reaim_EveryTreeThatClassifiesUnderVersionTwo_StillClassifiesUnderVersionFour()
        {
            var bodies = new OptimizerBurnCutsPhase0Tests.StockBodies();
            var sb = new StringBuilder();
            sb.AppendLine("# Re-aim under version 4 (v2 rows partitioned at the kept v4 cuts)");
            int fixtures = 0, trees = 0, reaimable = 0;
            var regressions = new Dictionary<string, List<string>> { { "A", new List<string>() }, { "W", new List<string>() } };
            foreach (string saveDir in OptimizerRepeatPassSweepTests.FixtureSaveDirs())
            {
                ConfigNode scen = ScenarioAt(saveDir);
                var rels = MissionProfileFixtureTests.LoadSupersedes(scen);
                if (!Load(saveDir, RecordingOptimizer.SplitRuleVersionPassRules)) continue;
                fixtures++;
                var v2Rows = new Dictionary<string, string>();
                Dictionary<string, string> v2 = ReaimKeys(bodies, null, v2Rows);
                var per = new Dictionary<string, Dictionary<string, string>>();
                var perRows = new Dictionary<string, Dictionary<string, string>>();
                foreach (string variant in new[] { "A", "W" })
                {
                    var opt = new SplitRuleV4.Options
                    {
                        Variant = variant == "A" ? SplitRuleV4.Variant.A : SplitRuleV4.Variant.W, UseSnapshotTier = true, Log = false,
                    };
                    var cuts = new Dictionary<string, List<double>>(StringComparer.Ordinal);
                    foreach (RecordingTree tree in Trees())
                        foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                            foreach (SplitRuleV4.CutCandidate c in SplitRuleV4.Judge(line, opt).Kept)
                            {
                                if (c.CutRec == null || c.AtPieceEdge) continue;
                                if (!cuts.TryGetValue(c.CutRec.RecordingId, out var l)) cuts[c.CutRec.RecordingId] = l = new List<double>();
                                l.Add(c.CutUT);
                            }
                    var rows = new Dictionary<string, string>();
                    per[variant] = ReaimKeys(bodies, cuts, rows);
                    perRows[variant] = rows;
                }
                string fixture = Path.GetFileName(saveDir);
                foreach (var kv in v2)
                {
                    trees++;
                    if (kv.Value != null) reaimable++;
                    per["A"].TryGetValue(kv.Key, out string a);
                    per["W"].TryGetValue(kv.Key, out string w);
                    if (kv.Value == null && a == null && w == null) continue;
                    string id = kv.Key.Length > 8 ? kv.Key.Substring(0, 8) : kv.Key;
                    sb.AppendLine(string.Format(Ic, "{0} tree={1}: v2 {2} | v4 A {3} | v4 W {4}", fixture, id,
                        kv.Value ?? "faithful", a ?? "faithful", w ?? "faithful"));
                    sb.AppendLine("  rows v2: " + v2Rows[kv.Key]);
                    sb.AppendLine("  rows A:  " + perRows["A"][kv.Key]);
                    sb.AppendLine("  rows W:  " + perRows["W"][kv.Key]);
                    if (kv.Value != null && a != kv.Value) regressions["A"].Add(fixture + "/" + id);
                    if (kv.Value != null && w != kv.Value) regressions["W"].Add(fixture + "/" + id);
                }
            }
            sb.AppendLine(string.Format(Ic, "fixtures={0} trees={1} reaimable-under-v2={2}", fixtures, trees, reaimable));
            sb.AppendLine("regressions A: " + regressions["A"].Count + " " + string.Join(", ", regressions["A"]));
            sb.AppendLine("regressions W: " + regressions["W"].Count + " " + string.Join(", ", regressions["W"]));
            Report("reaim.md", sb);
            Assert.True(fixtures >= 50, "covered " + fixtures);
        }

        // ------------------------------------------------------------------ item 4: R3 and R4

        private static string KeptSet(SplitRuleV4.Judgment j)
            => string.Join(";", j.Kept.OrderBy(c => c.CutUT).Select(c => c.Rule + "@" + F1(c.CutUT)));

        private static string KeptBefore(SplitRuleV4.Judgment j, double ut)
            => string.Join(";", j.Verdicts.Where(c => c.M.End <= ut + 1e-3 && c.Status == SplitRuleV4.Status.Kept)
                .Select(c => F1(c.CutUT) + ":" + c.Rule));

        private static string ReasonsBefore(SplitRuleV4.Judgment j, double ut)
            => string.Join(";", j.Verdicts.Where(c => c.M.End <= ut + 1e-3 && c.Rule != SplitRuleV4.Rule.None).Select(c => c.Reason));

        private static string VerdictsBefore(SplitRuleV4.Judgment j, double ut)
            => string.Join(";", j.Verdicts.Where(c => c.M.End <= ut + 1e-3)
                .Select(c => F1(c.M.Start) + "-" + F1(c.M.End) + ":" + SplitRuleV4.RuleLabel(c.Rule) + ":" + c.Status
                    + (c.Status == SplitRuleV4.Status.Kept ? "@" + F1(c.CutUT) : "")));

        // The maneuvers that end after the committed end (a burn the Re-Fly instant splits
        // starts at the fence on the whole line and at the fork's start on the Re-Fly line, so
        // only its end is compared).
        // The row cuts before the committed end, whichever maneuver they belong to (a cut at the
        // committed end itself coincides with the end of the organized rows, a boundary both
        // readings have).
        private static string KeptCutsUpTo(SplitRuleV4.Judgment j, double ut)
            => string.Join(";", j.Kept.Where(c => c.CutUT < ut - 1e-3).OrderBy(c => c.CutUT).Select(c => F1(c.CutUT) + ":" + c.Rule));

        private static string VerdictsFrom(SplitRuleV4.Judgment j, double ut, double until)
            => string.Join(";", j.Verdicts.Where(c => c.M.End > ut + 1e-3 && c.M.End <= until + 1e-3)
                .Select(c => "..-" + F1(c.M.End) + ":" + SplitRuleV4.RuleLabel(c.Rule) + ":" + c.Status
                    + (c.Status == SplitRuleV4.Status.Kept ? "@" + F1(c.CutUT) : "")));

        private static string ReasonsFrom(SplitRuleV4.Judgment j, double ut, double until)
            => string.Join(";", j.Verdicts.Where(c => c.M.End > ut + 1e-3 && c.M.End <= until + 1e-3 && c.Rule != SplitRuleV4.Rule.None).Select(c => c.Reason));

        // The line invariant (revision 8 fix-up) over every committed fixture: no judged row lies
        // on two lines, every judged row that is not a supersede row's Old side lies on exactly
        // one, and no Old side lies on a line. Read on the rows as loaded and on the rows after a
        // version-3 pass (chain pieces).
        [Fact]
        public void Phase0_LineInvariant_EveryJudgedRowOnExactlyOneLine()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Line invariant: every judged row on exactly one line");
            int fixtures = 0;
            var violations = new List<string>();
            foreach (int force in new[] { 0, RecordingOptimizer.SplitRuleVersionBurnCuts })
            {
                int trees = 0, lines = 0, rows = 0;
                foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
                {
                    string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                    var rels = MissionProfileFixtureTests.LoadSupersedes(MissionProfileFixtureTests.ScenarioNode(fixture));
                    OptimizerRepeatPassSweepTests.Reset();
                    if (OptimizerRepeatPassSweepTests.LoadFixture(dir) == 0) continue;
                    if (force > 0)
                    {
                        RecordingOptimizer.ForceSplitRuleVersionForTesting(RecordingStore.CommittedRecordings.ToList(), force);
                        CommittedListOptimizer.RunOptimizationPass();
                    }
                    else fixtures++;
                    foreach (RecordingTree tree in Trees())
                    {
                        List<SplitRuleV4.LineInput> built = SplitRuleV4.BuildLines(tree, rels);
                        List<string> found = SplitRuleV4JudgmentTests.LineInvariantViolations(tree, rels, built, out int judged);
                        foreach (string v in found) violations.Add(fixture + " v" + force + ": " + v);
                        if (found.Count > 0)
                            foreach (SplitRuleV4.LineInput l in built)
                                violations.Add("  line " + string.Join(",", l.Pieces.Select(q => q.Rec.RecordingId
                                    + "[" + q.Rec.ChainId + ":" + q.Rec.ChainIndex + ":" + q.Rec.ChainBranch + "]")));
                        if (found.Count > 0)
                            foreach (Recording r in tree.Recordings.Values)
                                violations.Add("  rec " + r.RecordingId + " chain=" + r.ChainId + ":" + r.ChainIndex + ":" + r.ChainBranch
                                    + " parentBp=" + r.ParentBranchPointId + " childBp=" + r.ChildBranchPointId + " pid=" + r.VesselPersistentId
                                    + " debris=" + r.IsDebris + " eva=" + r.EvaCrewName + " start=" + r.StartUT.ToString("F1", Ic) + " end=" + r.EndUT.ToString("F1", Ic));
                        trees++;
                        lines += built.Count;
                        rows += judged;
                    }
                }
                sb.AppendLine(string.Format(Ic, "rows as {0}: fixtures={1} trees={2} lines={3} judged rows checked={4}",
                    force == 0 ? "loaded" : "after a version-" + force + " pass", fixtures, trees, lines, rows));
            }
            sb.AppendLine("violations=" + violations.Count);
            foreach (string v in violations) sb.AppendLine("- " + v);
            Report("line-invariant.md", sb);
            Assert.True(fixtures >= 50, "fixtures=" + fixtures);
            Assert.Empty(violations);
        }

        [Fact]
        public void Phase0_R3_TheCutSetDoesNotDependOnTheRows()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# R3: the cut set before and after cutting at every entry, and on the v2 / v3 row shapes");
            int fixtures = 0, lines = 0, cutLines = 0;
            var diffs = new List<string>();
            var opt = Cfgs.First(c => c.Name == DefaultCfg).Options();
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                var rels = MissionProfileFixtureTests.LoadSupersedes(MissionProfileFixtureTests.ScenarioNode(fixture));
                if (!Load(dir, 0)) continue;
                fixtures++;
                var baseline = new Dictionary<string, string>(StringComparer.Ordinal);
                var builtLines = new List<SplitRuleV4.LineInput>();
                foreach (RecordingTree tree in Trees())
                    foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                    {
                        lines++;
                        builtLines.Add(line);
                        baseline[line.Key] = KeptSet(SplitRuleV4.Judge(line, opt));
                    }
                // Cut every piece at its kept entries (SplitAtSection, highest first) and re-judge.
                foreach (SplitRuleV4.LineInput line in builtLines)
                {
                    SplitRuleV4.Judgment j = SplitRuleV4.Judge(line, opt);
                    var cuts = j.Kept.Where(c => !c.AtPieceEdge && c.CutRec != null).ToList();
                    if (cuts.Count == 0) continue;
                    cutLines++;
                    var cut = new SplitRuleV4.LineInput { Key = line.Key, TreeId = line.TreeId, TerminalReadable = line.TerminalReadable };
                    cut.Fences.AddRange(line.Fences);
                    foreach (SplitRuleV4.LinePiece p in line.Pieces)
                    {
                        Recording head = Recording.DeepClone(p.Rec);
                        head.RecordingId = p.Rec.RecordingId;
                        var tips = new List<Recording>();
                        foreach (SplitRuleV4.CutCandidate c in cuts.Where(c => c.CutRec == p.Rec).OrderByDescending(c => c.CutSection))
                        {
                            Recording tip = RecordingOptimizer.SplitAtSection(head, c.CutSection);
                            if (tip != null) tips.Insert(0, tip);
                        }
                        cut.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head, EntersByChain = p.EntersByChain, EntersBySwitch = p.EntersBySwitch, IsFork = p.IsFork, EndReadableAsLineEnd = p.EndReadableAsLineEnd });
                        foreach (Recording t in tips) cut.Pieces.Add(new SplitRuleV4.LinePiece { Rec = t, EntersByChain = true });
                    }
                    string after = KeptSet(SplitRuleV4.Judge(cut, opt));
                    if (after != baseline[line.Key])
                        diffs.Add(string.Format(Ic, "cut {0} {1}\n  before: {2}\n  after:  {3}", fixture, line.Key, baseline[line.Key], after));
                }
                // The same lines on the version-2 and version-3 row shapes.
                foreach (int v in new[] { RecordingOptimizer.SplitRuleVersionPassRules, RecordingOptimizer.SplitRuleVersionBurnCuts })
                {
                    Load(dir, v);
                    foreach (RecordingTree tree in Trees())
                        foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                        {
                            if (!baseline.TryGetValue(line.Key, out string b)) continue;
                            string other = KeptSet(SplitRuleV4.Judge(line, opt));
                            if (other != b)
                                diffs.Add(string.Format(Ic, "v{0}-rows {1} {2}\n  as loaded: {3}\n  v{0} rows:  {4}", v, fixture, line.Key, b, other));
                        }
                }
            }
            sb.AppendLine(string.Format(Ic, "fixtures={0} lines={1} lines-with-cuts={2} differences={3}", fixtures, lines, cutLines, diffs.Count));
            foreach (string d in diffs) sb.AppendLine(d);
            Report("r3.md", sb);
            Assert.True(fixtures >= 50, "covered " + fixtures);
            // Build step 3 gates the first column (design 7.1 R3): cutting at every kept entry
            // leaves the cut set unchanged. The version-2 / version-3 row shapes are reported only
            // (11.4: version 4 never judges version-3 rows).
            Assert.True(cutLines >= 50, "lines with cuts=" + cutLines);
            Assert.Empty(diffs.Where(d => d.StartsWith("cut ", StringComparison.Ordinal)));
        }

        /// <summary>A different future after a Re-Fly fence: one falling coast.</summary>
        internal static Recording DifferentFork(string id, Recording like, double startUT, string body)
        {
            var fork = new Recording
            {
                RecordingId = id, VesselName = like.VesselName, TreeId = like.TreeId,
                VesselPersistentId = like.VesselPersistentId, SplitRuleVersion = like.SplitRuleVersion,
            };
            var seg = new OrbitSegment
            {
                startUT = startUT, endUT = startUT + 600, bodyName = body, semiMajorAxis = 500000, eccentricity = 0.3,
                meanAnomalyAtEpoch = 1.0, epoch = startUT,
            };
            fork.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint, startUT = startUT, endUT = startUT + 600,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment> { seg },
            });
            fork.OrbitSegments.Add(seg);
            return fork;
        }

        /// <summary>Re-Fly instants after a split the line continues through: at the split
        /// (the splitter then re-parents the split to TIP) and at the foreground breakup's
        /// rewind point, authored after the crash coalescer window
        /// (<c>CrashCoalescer.DefaultCoalesceWindow</c>, measured 0.50 to 0.52 s on the fixtures).</summary>
        private static readonly double[] SplitterRewindOffsets = { 0.0, CrashCoalescer.DefaultCoalesceWindow };

        /// <summary>The fixtures where the Re-Fly cut itself spaces a kept L1 out (accepted, 3.2).</summary>
        private static readonly HashSet<string> SpacedFromTheReFlyCut = new HashSet<string>(StringComparer.Ordinal)
        {
            "interbody-route-recorded", "minmus-dock-ship-recorded", "minmus-first-station",
        };

        [Fact]
        public void Phase0_R4_TruncationAtEveryFence_OnTheRealSplitterShape()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# R4: maneuvers before every fence, whole line against the line a Re-Fly from that fence leaves");
            var opt = Cfgs.First(c => c.Name == DefaultCfg).Options();
            int fixtures = 0, fences = 0, splitterRuns = 0, recordingChanges = 0, skipped = 0, equal = 0;
            var diffs = new List<string>();
            var skips = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var runsByShape = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var snappedOffsets = new List<double>();
            int cutSetEqual = 0;
            int prodRuns = 0, prodBeforeEqual = 0, prodAfterRuns = 0, prodAfterEqual = 0, prodAfterAccepted = 0, prodAfterUnaccepted = 0;
            var accepted = new List<string>();
            var acceptedCuts = new HashSet<string>(StringComparer.Ordinal);
            var prodDiffs = new List<string>();
            var equalByShape = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                var rels0 = MissionProfileFixtureTests.LoadSupersedes(MissionProfileFixtureTests.ScenarioNode(fixture));
                if (!Load(dir, 0)) continue;
                fixtures++;
                var work = new List<(string tree, string key, double ut, bool continues)>();
                foreach (RecordingTree tree in Trees())
                    foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels0))
                        foreach (SplitRuleV4.Fence f in line.Fences)
                            if (f.Kind == SplitRuleV4.FenceKind.Split || f.Kind == SplitRuleV4.FenceKind.Undock)
                                if (f.UT > line.StartUT + 1 && f.UT < line.EndUT - 1)
                                    work.Add((tree.Id, line.Key, f.UT, f.RecordingContinues));
                foreach (var w in work)
                foreach (double offset in w.continues ? SplitterRewindOffsets : new[] { 0.0 })
                {
                    double rewindUT = w.ut + offset;
                    string shape = w.continues ? "splitter+" + offset.ToString("F1", Ic) : "recording-change";
                    foreach (bool different in new[] { false, true })
                    {
                        fences++;
                        Load(dir, 0);
                        RecordingTree tree = Trees().First(t => t.Id == w.tree);
                        SplitRuleV4.LineInput whole = SplitRuleV4.BuildLines(tree, rels0).FirstOrDefault(l => l.Key == w.key);
                        if (whole == null) { skipped++; continue; }
                        SplitRuleV4.Judgment wholeJ = SplitRuleV4.Judge(whole, opt);
                        string before = VerdictsBefore(wholeJ, w.ut);
                        var rels = new List<RecordingSupersedeRelation>(rels0);
                        string oldId;
                        Recording template;
                        if (w.continues)
                        {
                            Recording origin = whole.Pieces.Select(p => p.Rec).FirstOrDefault(r => r.StartUT < rewindUT - 1e-3 && r.EndUT > rewindUT + 1e-3);
                            if (origin == null) { skipped++; Count(skips, "no-origin"); continue; }
                            if (offset > 0)
                            {
                                // The rewind point is authored on a physics frame; the cut lands on
                                // the first recorded sample at or after it (the splitter interpolates
                                // a boundary point between samples through a Unity call the headless
                                // host cannot make).
                                double wanted = w.ut + offset;
                                TrajectoryPoint? at = origin.Points.Where(pt => pt.ut >= wanted - 1e-9 && pt.ut < origin.EndUT - 1e-3)
                                    .Select(pt => (TrajectoryPoint?)pt).FirstOrDefault();
                                if (at == null || at.Value.ut - wanted > SplitRuleV4.SnapshotEpochWindowSeconds)
                                { skipped++; Count(skips, "no-sample-within-2s-after-offset"); continue; }
                                rewindUT = at.Value.ut;
                                if (!different) snappedOffsets.Add(rewindUT - w.ut);
                            }
                            var marker = new ReFlySessionMarker
                            {
                                SessionId = "sess_v4r4", TreeId = tree.Id, ActiveReFlyRecordingId = "v4fork",
                                OriginChildRecordingId = origin.RecordingId, SupersedeTargetId = origin.RecordingId,
                                RewindPointUT = rewindUT, InvokedUT = rewindUT,
                            };
                            var scenario = new ParsekScenario
                            {
                                RecordingSupersedes = new List<RecordingSupersedeRelation>(rels0),
                                LedgerTombstones = new List<LedgerTombstone>(),
                                RewindPoints = new List<RewindPoint>(),
                                ActiveReFlySessionMarker = marker,
                            };
                            ParsekScenario.SetInstanceForTesting(scenario);
                            EffectiveState.ResetCachesForTesting();
                            RecordingTreeSplitter.SplitOriginResult split;
                            try { split = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, scenario); }
                            catch (Exception ex) { skipped++; Count(skips, "threw " + ex.GetType().Name); continue; }
                            if (split.Skipped || split.TipRecordingId == null) { skipped++; Count(skips, "splitter: " + split.SkipReason); continue; }
                            splitterRuns++;
                            oldId = split.TipRecordingId;
                            template = tree.Recordings[oldId];
                        }
                        else
                        {
                            SplitRuleV4.LinePiece next = whole.Pieces.FirstOrDefault(p => Math.Abs(p.Rec.StartUT - w.ut) < 1.0);
                            if (next == null) { skipped++; Count(skips, "no-next-piece"); continue; }
                            recordingChanges++;
                            oldId = next.Rec.RecordingId;
                            template = next.Rec;
                        }
                        Recording fork;
                        if (different)
                        {
                            string body = template.TrackSections.Count > 0 ? SplitRuleV4.SectionBody(template.TrackSections[0]) ?? "Kerbin" : "Kerbin";
                            fork = DifferentFork("v4fork", template, rewindUT, body);
                        }
                        else
                        {
                            fork = Recording.DeepClone(template);
                            fork.RecordingId = "v4fork";
                            fork.ChainId = null;
                            fork.ChainIndex = -1;
                        }
                        fork.ParentBranchPointId = template.ParentBranchPointId;
                        tree.AddOrReplaceRecording(fork);
                        rels.Add(new RecordingSupersedeRelation { RelationId = "rsr_v4r4", OldRecordingId = oldId, NewRecordingId = "v4fork", UT = rewindUT });
                        SplitRuleV4.LineInput refly = SplitRuleV4.BuildLines(tree, rels)
                            .FirstOrDefault(l => l.Pieces.Any(p => p.Rec.RecordingId == "v4fork"));
                        if (refly == null) { skipped++; Count(skips, "no-refly-line"); continue; }
                        Count(runsByShape, shape);
                        SplitRuleV4.Judgment reflyJ = SplitRuleV4.Judge(refly, opt);
                        string after = VerdictsBefore(reflyJ, w.ut);
                        if (KeptBefore(reflyJ, w.ut) == KeptBefore(wholeJ, w.ut)) cutSetEqual++;
                        if (after == before) { equal++; Count(equalByShape, shape); }
                        else
                            diffs.Add(string.Format(Ic, "{0} {1} fence={2} {3} fork={4}\n  whole:  {5}\n  re-fly: {6}\n  reasons: whole [{7}] re-fly [{8}]",
                                fixture, w.key, F1(w.ut), shape,
                                different ? "different" : "same", before, after,
                                ReasonsBefore(wholeJ, w.ut), ReasonsBefore(reflyJ, w.ut)));

                        // The production reading: HEAD organized at its commit (its cuts are the
                        // whole line's, read as prior cuts). The organized rows end where the fork
                        // starts (HEAD's end), which is not a commit end (revision 5).
                        double ce = refly.Pieces.First(p => p.Rec.RecordingId == "v4fork").Rec.StartUT;
                        refly.OrganizedUntilUT = ce;
                        foreach (SplitRuleV4.CutCandidate kc in wholeJ.Kept)
                            if (kc.CutUT <= ce + 1e-3) refly.PriorCuts.Add(new SplitRuleV4.PriorCut { UT = kc.CutUT, Rule = kc.Rule });
                        SplitRuleV4.Judgment prodJ = SplitRuleV4.Judge(refly, opt);
                        prodRuns++;
                        if (KeptCutsUpTo(prodJ, ce) == KeptCutsUpTo(wholeJ, ce)) prodBeforeEqual++;
                        else prodDiffs.Add(string.Format(Ic, "{0} {1} fence={2} {3} fork={4} BEFORE\n  whole: {5}\n  prod:  {6}",
                            fixture, w.key, F1(w.ut), shape, different ? "different" : "same", KeptCutsUpTo(wholeJ, ce), KeptCutsUpTo(prodJ, ce)));
                        if (!different)
                        {
                            prodAfterRuns++;
                            // The cloned fork is the TIP piece alone; the whole line's later
                            // chain pieces are not on the Re-Fly line, so compare up to its end. Where
                            // the whole line goes on past it, a burn that ends right there has no far
                            // side on the Re-Fly line to be judged by, so it is left out.
                            double until = whole.EndUT > refly.EndUT + 1.0 ? refly.EndUT - 2e-3 : refly.EndUT;
                            string wa = VerdictsFrom(wholeJ, ce, until), pa = VerdictsFrom(prodJ, ce, until);
                            bool ok = SpacedFromTheReFlyCutOnly(wholeJ, prodJ, ce, until);
                            if (wa == pa) prodAfterEqual++;
                            else if (SpacedFromTheReFlyCut.Contains(fixture) && ok)
                            {
                                prodAfterAccepted++;
                                acceptedCuts.Add(w.key + " " + F1(ce));
                                accepted.Add(string.Format(Ic, "{0} fence={1} committed end={2}", fixture, F1(w.ut), F1(ce)));
                            }
                            else prodAfterUnaccepted++;
                            if (wa != pa) prodDiffs.Add((ok ? "ACCEPTED (an L1 spaced from the Re-Fly cut) " : "NOT ACCEPTED ") + string.Format(Ic, "{0} {1} fence={2} {3} fork=same AFTER committed end={8}\n  whole: {4}\n  prod:  {5}\n  reasons: whole [{6}] prod [{7}]",
                                fixture, w.key, F1(w.ut), shape, wa, pa, ReasonsFrom(wholeJ, ce, until), ReasonsFrom(prodJ, ce, until), F1(ce))
                                + "\n  prod pieces: " + string.Join(",", refly.Pieces.Select(q => q.Rec.RecordingId.Substring(0, Math.Min(8, q.Rec.RecordingId.Length)) + "[" + F1(q.Rec.StartUT) + "," + F1(q.Rec.EndUT) + "]"))
                                + "\n  prod all: " + string.Join(";", prodJ.Verdicts.Select(v => F1(v.M.Start) + "-" + F1(v.M.End) + ":" + v.Status + ":" + v.Reason)));
                        }
                    }
                }
            }
            sb.AppendLine(string.Format(Ic, "fixtures={0} fence runs={1} (splitter={2}, recording change={3}) equal={4} different={5} skipped={6}",
                fixtures, fences, splitterRuns, recordingChanges, equal, diffs.Count, skipped));
            sb.AppendLine("by shape (runs compared / equal): " + string.Join(", ", runsByShape.Select(r => string.Format(Ic, "{0} {1} / {2}",
                r.Key, r.Value, equalByShape.TryGetValue(r.Key, out int e) ? e : 0))));
            sb.AppendLine(string.Format(Ic, "cut set before the fence equal (kept cuts only, a weaker comparison reported beside the verdicts): {0} of {1}",
                cutSetEqual, fences - skipped));
            snappedOffsets.Sort();
            if (snappedOffsets.Count > 0)
                sb.AppendLine(string.Format(Ic, "splitter+0.5 rewind offsets after the sample snap: n={0} min={1:F3} median={2:F3} max={3:F3}",
                    snappedOffsets.Count, snappedOffsets[0], snappedOffsets[snappedOffsets.Count / 2], snappedOffsets[snappedOffsets.Count - 1]));
            sb.AppendLine("skips: " + string.Join(", ", skips.Select(s => s.Key + " " + s.Value)));
            sb.AppendLine(string.Format(Ic, "PRODUCTION reading GATE (HEAD organized to the fork's start): fork=same, verdicts from the "
                + "organized end on equal {0} of {1}; accepted differences {2} (an L1 dropped by spacing from the Re-Fly cut); "
                + "not accepted {3}", prodAfterEqual, prodAfterRuns, prodAfterAccepted, prodAfterUnaccepted));
            foreach (string a in accepted) sb.AppendLine("  accepted: " + a);
            sb.AppendLine(string.Format(Ic, "sanity line, circular (the prior cuts are the whole line's, handed in): kept cuts at or before "
                + "the organized end equal {0} of {1}", prodBeforeEqual, prodRuns));
            foreach (string d in prodDiffs) sb.AppendLine(d);
            sb.AppendLine();
            sb.AppendLine("OLD reading (HEAD pending, no prior cuts, no committed end), reported only:");
            foreach (string d in diffs) sb.AppendLine(d);

            // The committed supersede shape: fixtures that hold supersede rows, HEAD + fork
            // against the Old side (the origin and its TIP).
            sb.AppendLine();
            sb.AppendLine("## Committed supersede rows (HEAD + fork against the Old side)");
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                var rels = MissionProfileFixtureTests.LoadSupersedes(MissionProfileFixtureTests.ScenarioNode(fixture));
                if (rels.Count == 0) continue;
                string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                if (!Load(dir, 0)) continue;
                foreach (RecordingTree tree in Trees())
                {
                    var withRows = SplitRuleV4.BuildLines(tree, rels);
                    var without = SplitRuleV4.BuildLines(tree, new List<RecordingSupersedeRelation>());
                    foreach (SplitRuleV4.LineInput l in withRows.Where(x => x.Pieces.Any(p => p.IsFork)))
                    {
                        SplitRuleV4.LinePiece fork = l.Pieces.First(p => p.IsFork);
                        double f = fork.Rec.StartUT;
                        SplitRuleV4.LineInput old = without.FirstOrDefault(x => x.Pieces.Count > 0 && x.Pieces[0].Rec == l.Pieces[0].Rec);
                        string a = VerdictsBefore(SplitRuleV4.Judge(l, opt), f);
                        string b = old == null ? "(no Old line)" : VerdictsBefore(SplitRuleV4.Judge(old, opt), f);
                        sb.AppendLine(string.Format(Ic, "{0} {1} pieces=[{2}] fork={3} at {4}: {5}\n  HEAD+fork: {6}\n  Old side:  {7}",
                            fixture, l.Key, string.Join(",", l.Pieces.Select(p => p.Rec.RecordingId.Substring(0, Math.Min(8, p.Rec.RecordingId.Length)) + (p.IsFork ? "(fork)" : ""))),
                            fork.Rec.RecordingId, F1(f), a == b ? "EQUAL" : "DIFFERENT", a, b));
                    }
                }
            }
            Report("r4.md", sb);
            Assert.True(fixtures >= 50, "covered " + fixtures);
            Assert.True(prodRuns > 0);
            Assert.Equal(prodRuns, prodBeforeEqual);
            // The gate (revision 5): the fork that repeats the original flight reads the original
            // verdicts from the organized end on, except the four named spacing differences: three of
            // interbody-route-recorded and one of MDK-0's flight to Minmus (its circularization at the
            // stage's drop), which every save of that flight repeats.
            Assert.Equal(0, prodAfterUnaccepted);
            Assert.Equal(4, acceptedCuts.Count);
            Assert.Equal(prodAfterRuns, prodAfterEqual + prodAfterAccepted);
        }

        private static readonly string[] SpacedFixtures = { "interbody-route-recorded", "minmus-dock-ship-recorded" };

        /// <summary>The verdicts from <paramref name="ce"/> on differ only where the whole line
        /// keeps an L1 that the Re-Fly line drops by spacing from the Re-Fly cut itself (the
        /// fork's start is a row boundary the whole line does not have; 3.2, accepted).</summary>
        private static bool SpacedFromTheReFlyCutOnly(SplitRuleV4.Judgment whole, SplitRuleV4.Judgment prod, double ce, double until)
        {
            var a = whole.Verdicts.Where(c => c.M.End > ce + 1e-3 && c.M.End <= until + 1e-3).ToList();
            var b = prod.Verdicts.Where(c => c.M.End > ce + 1e-3 && c.M.End <= until + 1e-3).ToList();
            if (a.Count != b.Count) return false;
            bool any = false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Rule == b[i].Rule && a[i].Status == b[i].Status && (a[i].Status != SplitRuleV4.Status.Kept || a[i].CutUT == b[i].CutUT))
                    continue;
                if (a[i].Rule != SplitRuleV4.Rule.L1 || b[i].Rule != SplitRuleV4.Rule.L1 || a[i].Status != SplitRuleV4.Status.Kept
                    || b[i].Status != SplitRuleV4.Status.Spacing || b[i].Reason != "short-row near " + F1(ce))
                    return false;
                any = true;
            }
            return any;
        }

        // Revision 4, 7.2 item 6 on the fixtures: every line a later session continued (a piece
        // entered by a switch continuation). A: the commit alone (the pieces up to the switch
        // parent, the fences up to its end). B': the extended line with only the committed-end
        // fence, the first commit's maneuvers judged again. C: one line, as if flown in one
        // session. Gate: B' == A for the kept cuts before the committed end. C against A is the
        // one-session vs two-session difference the design states.
        [Fact]
        public void Phase0_TwoSessions_CommittedEndReadsAsTheCommitSawIt()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Two sessions on the fixtures: A (commit alone) vs B' (committed-end fence, judged again) vs C (one line)");
            var opt = Cfgs.First(c => c.Name == DefaultCfg).Options();
            int fixtures = 0, joins = 0, bEqual = 0, cEqual = 0, bVerdictsEqual = 0, cVerdictsEqual = 0, vsc = 0, flushTrimmed = 0;
            var lines = new List<string>();
            var vscNotes = new List<string>();
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                var rels = MissionProfileFixtureTests.LoadSupersedes(MissionProfileFixtureTests.ScenarioNode(fixture));
                if (!Load(dir, 0)) continue;
                fixtures++;
                foreach (RecordingTree tree in Trees())
                    foreach (BranchPoint bp in tree.BranchPoints)
                        if (bp != null && bp.Type == BranchPointType.VesselSwitchContinuation)
                        {
                            vsc++;
                            string par = bp.ParentRecordingIds.FirstOrDefault(), ch = bp.ChildRecordingIds.FirstOrDefault();
                            Recording pr = par != null && tree.Recordings.TryGetValue(par, out Recording x) ? x : null;
                            Recording cr = ch != null && tree.Recordings.TryGetValue(ch, out Recording y) ? y : null;
                            vscNotes.Add(string.Format(Ic, "{0} {1} bp={2} parent={3} (child bp {4}, debris {5}, eva {6}) child={7}",
                                fixture, tree.Id, bp.Id, pr?.RecordingId ?? "(missing)", pr?.ChildBranchPointId ?? "-", pr?.IsDebris, pr?.EvaCrewName != null,
                                cr?.RecordingId ?? "(missing)")
                                + " line: " + string.Join(" | ", SplitRuleV4.BuildLines(tree, rels).Where(l => l.Pieces.Any(q => q.Rec.RecordingId == par || q.Rec.RecordingId == ch))
                                    .Select(l => string.Join(",", l.Pieces.Select(q => q.Rec.RecordingId.Substring(0, 8) + (q.EntersBySwitch ? "(switch)" : q.EntersByChain ? "(chain)" : q.IsFork ? "(fork)" : ""))))));
                        }
                foreach (RecordingTree tree in Trees())
                    foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                        for (int p = 1; p < line.Pieces.Count; p++)
                        {
                            if (!line.Pieces[p].EntersBySwitch) continue;
                            joins++;
                            SplitRuleV4.LinePiece parent = line.Pieces[p - 1];
                            // The committed end: the last flown instant before the later session.
                            // A switch parent can carry a section at the switch instant itself
                            // (the parent-side flush at the switch), which the first commit did
                            // not hold, so A is rebuilt without it.
                            double switchStart = line.Pieces[p].Rec.StartUT;
                            double ce = double.NegativeInfinity;
                            for (int k = 0; k < p; k++)
                                foreach (TrackSection ts in line.Pieces[k].Rec.TrackSections)
                                    if (ts.endUT < switchStart - 1.0) ce = Math.Max(ce, ts.endUT);
                            if (double.IsNegativeInfinity(ce)) continue;
                            var a = new SplitRuleV4.LineInput { Key = line.Key, TreeId = line.TreeId, TerminalReadable = parent.EndReadableAsLineEnd };
                            for (int k = 0; k < p; k++)
                            {
                                Recording r = line.Pieces[k].Rec;
                                if (r.TrackSections.Any(ts => ts.startUT >= ce - 1e-6))
                                {
                                    r = Recording.DeepClone(r);
                                    r.RecordingId = line.Pieces[k].Rec.RecordingId;
                                    r.TrackSections.RemoveAll(ts => ts.startUT >= ce - 1e-6);
                                    r.Points.RemoveAll(pt => pt.ut > ce + 1e-6);
                                    r.OrbitSegments.RemoveAll(sg => sg.startUT >= ce - 1e-6);
                                    flushTrimmed++;
                                }
                                a.Pieces.Add(new SplitRuleV4.LinePiece
                                {
                                    Rec = r, EntersByChain = line.Pieces[k].EntersByChain, EntersBySwitch = line.Pieces[k].EntersBySwitch,
                                    IsFork = line.Pieces[k].IsFork, EndReadableAsLineEnd = line.Pieces[k].EndReadableAsLineEnd,
                                });
                            }
                            foreach (SplitRuleV4.Fence f in line.Fences) if (f.UT <= ce + 1e-3) a.Fences.Add(f);
                            var aj = SplitRuleV4.Judge(a, opt);

                            var bLine = new SplitRuleV4.LineInput { Key = line.Key, TreeId = line.TreeId, TerminalReadable = line.TerminalReadable };
                            bLine.CommitEnds.Add(ce);
                            bLine.Pieces.AddRange(line.Pieces);
                            bLine.Fences.AddRange(line.Fences);
                            var bj = SplitRuleV4.Judge(bLine, opt);
                            var cj = SplitRuleV4.Judge(line, opt);
                            string ka = KeptBefore(aj, ce), kb = KeptBefore(bj, ce), kc = KeptBefore(cj, ce);
                            bool be = ka == kb, cee = ka == kc;
                            if (be) bEqual++;
                            if (cee) cEqual++;
                            bool ve = VerdictsBefore(aj, ce) == VerdictsBefore(bj, ce);
                            bool vc = VerdictsBefore(aj, ce) == VerdictsBefore(cj, ce);
                            if (ve) bVerdictsEqual++;
                            if (vc) cVerdictsEqual++;
                            if (!be || !cee || !ve || !vc)
                                lines.Add(string.Format(Ic, "{0} {1} committed end={2} A==B' {3} A==C {4}\n  A:  {5}\n  B': {6}\n  C:  {7}\n  reasons: A [{8}] C [{9}]",
                                    fixture, line.Key, F1(ce), be, cee, VerdictsBefore(aj, ce), VerdictsBefore(bj, ce), VerdictsBefore(cj, ce),
                                    ReasonsBefore(aj, ce), ReasonsBefore(cj, ce)));
                        }
            }
            sb.AppendLine(string.Format(Ic, "fixtures={0} switch joins={1} kept-before equal: A==B' {2} of {1}, A==C {3} of {1}; verdicts-before A==B' {4} of {1}, A==C {5} of {1}",
                fixtures, joins, bEqual, cEqual, bVerdictsEqual, cVerdictsEqual));
            sb.AppendLine(string.Format(Ic, "switch continuation branch points in the loaded trees: {0}; pieces rebuilt without a section at or after the committed end: {1}", vsc, flushTrimmed));
            foreach (string l in vscNotes) sb.AppendLine("  " + l);
            foreach (string l in lines) sb.AppendLine(l);
            Report("two-session-fixtures.md", sb);
            Assert.True(fixtures >= 50, "covered " + fixtures);
            Assert.True(joins >= 1, "no fixture switch join found");
            Assert.Equal(joins, bEqual);
            Assert.Equal(joins, bVerdictsEqual);
        }

        // Revision 4, 3.6 G2a: the one switch. Every fixture line judged with arrivals whose stay
        // is real released (the default) and with only A6 released (revision 3); the kept cut
        // sets that differ are the rows the owner question moves.
        [Fact]
        public void Phase0_G2aSwitch_TheRowsItMoves()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# G2a switch: ReleaseArrivalsWithARealStay on (default) vs off (revision 3)");
            int fixtures = 0, lines = 0, moved = 0;
            var diffs = new List<string>();
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                var rels = MissionProfileFixtureTests.LoadSupersedes(MissionProfileFixtureTests.ScenarioNode(fixture));
                if (!Load(dir, 0)) continue;
                fixtures++;
                foreach (RecordingTree tree in Trees())
                    foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                    {
                        lines++;
                        var on = Cfgs.First(c => c.Name == DefaultCfg).Options();
                        var off = Cfgs.First(c => c.Name == DefaultCfg).Options();
                        off.ReleaseArrivalsWithARealStay = false;
                        var jOn = SplitRuleV4.Judge(line, on);
                        var jOff = SplitRuleV4.Judge(line, off);
                        string a = KeptSet(jOn), b = KeptSet(jOff);
                        if (a == b) continue;
                        moved++;
                        var changed = jOn.Verdicts.Zip(jOff.Verdicts, (x, y) => new { x, y })
                            .Where(t => t.x.Status != t.y.Status)
                            .Select(t => SplitRuleV4.Describe(jOn, t.x) + " on=" + t.x.Status + " off=" + t.y.Status + ":" + t.y.Reason);
                        diffs.Add(string.Format(Ic, "{0} {1}\n  on:  {2}\n  off: {3}\n  {4}", fixture, line.Key, a, b, string.Join("\n  ", changed)));
                    }
            }
            sb.AppendLine(string.Format(Ic, "fixtures={0} lines={1} lines whose kept cuts differ={2}", fixtures, lines, moved));
            foreach (string d in diffs) sb.AppendLine(d);
            Report("g2a-switch.md", sb);
            Assert.True(fixtures >= 50, "covered " + fixtures);
        }

        private static void Count(SortedDictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int n) ? n + 1 : 1;
    }
}
