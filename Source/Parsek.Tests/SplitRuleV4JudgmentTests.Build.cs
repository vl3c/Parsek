using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Build step 3 of split rule version 4 (docs/dev/design-split-rule-v4.md 7.3 step 3,
    /// section 12): the judgment through the real optimization pass, the line against the
    /// effective tip walk on every fixture tree, and the fence set against the split types
    /// that reach <see cref="RewindPointAuthor.Begin"/>. Nothing here is wired: the judgment
    /// is still called from tests only.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        // ------------------------------------------------------------------ the line against the effective tip

        // The one fixture tree where the line and the effective walk disagree today (3.1 LINE,
        // 8.2): the chain-head switch continuation of interbody-route-recorded. The effective
        // walk jumps to the chain's tip, whose child branch point is a decouple, and misses the
        // continuation the line takes. Listed by line key (tree id / the line's first recording
        // id) and the one recording the line's stretch ends on, both ids the pass keeps, until
        // the walk's owner settles it; another line of that tree, or another stretch of this
        // line, still reds.
        internal static readonly string[] LineTipKnownDifferences =
        {
            "54c5efe5ab1942fda6f53ffdfe8d4ce5/ffffab0a00b743a89ae829aa3c83cc92 stretch-last=470bdcf9-06e1-4a3e-b6ed-3ae12c7c774f",
        };

        internal static bool IsKnownLineTipDifference(string lineKey, string difference)
        {
            if (lineKey == null || difference == null) return false;
            int stretches = difference.Split(' ').Count(w => w.StartsWith("stretch-last=", StringComparison.Ordinal));
            return stretches == 1 && LineTipKnownDifferences.Any(k =>
                k == lineKey + " " + difference.Split(' ').First(w => w.StartsWith("stretch-last=", StringComparison.Ordinal)));
        }

        /// <summary>
        /// The line cut into stretches at its separation hops (a piece entered as the same
        /// vessel's child at a split, neither by chain, switch nor supersede): the effective
        /// walk follows a chain, a switch continuation and a supersede row, never a
        /// separation's continuing child, so the shared hops are compared stretch by stretch.
        /// Null when every stretch ends on its effective tip.
        /// </summary>
        internal static string LineTipDifference(RecordingTree tree, IList<RecordingSupersedeRelation> rels,
            SplitRuleV4.LineInput line, IReadOnlyDictionary<string, Recording> recById, out int separationHops)
        {
            separationHops = 0;
            var diffs = new List<string>();
            List<RecordingSupersedeRelation> list = rels?.ToList() ?? new List<RecordingSupersedeRelation>();
            int start = 0;
            for (int i = 1; i <= line.Pieces.Count; i++)
            {
                bool cut = i == line.Pieces.Count;
                if (!cut)
                {
                    SplitRuleV4.LinePiece p = line.Pieces[i];
                    cut = !p.EntersByChain && !p.EntersBySwitch && !p.IsFork;
                    if (cut) separationHops++;
                }
                if (!cut) continue;
                string first = line.Pieces[start].Rec.RecordingId;
                string last = line.Pieces[i - 1].Rec.RecordingId;
                // The line stops at an EVA and at a Board (the kerbal is not the vessel), so the
                // walk is read without the own EVA / Board hop.
                string tip = EffectiveState.EffectiveTipRecordingId(first, list, recById, tree, followOwnEvaBoard: false);
                if (!string.Equals(tip, last, StringComparison.Ordinal))
                    diffs.Add(string.Format(CultureInfo.InvariantCulture, "[{0}..{1}] stretch-last={2} effective-tip={3}",
                        start, i - 1, last, tip ?? "null"));
                start = i;
            }
            return diffs.Count == 0 ? null : line.Key + " " + string.Join(" ", diffs);
        }

        // catches: the line and EffectiveTipRecordingId disagreeing on a hop they share (chain
        // step, switch continuation, supersede Old -> New) on any committed fixture tree, on the
        // rows as loaded and after a version-3 pass (3.1 LINE, 11.4).
        [Fact]
        public void Line_LastPieceIsTheEffectiveTip_OnEveryFixtureTree()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# The line against EffectiveTipRecordingId (no own EVA / Board hop)");
            var unexpected = new List<string>();
            var known = new List<string>();
            int fixtures = 0;
            foreach (int force in new[] { 0, RecordingOptimizer.SplitRuleVersionBurnCuts })
            {
                int lines = 0, equal = 0, hops = 0;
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
                    var recById = new Dictionary<string, Recording>(StringComparer.Ordinal);
                    foreach (Recording r in RecordingStore.CommittedRecordings)
                        if (r?.RecordingId != null) recById[r.RecordingId] = r;
                    foreach (RecordingTree tree in SplitRuleV4Phase0Tests.Trees())
                        foreach (SplitRuleV4.LineInput line in CheckedLines(tree, rels))
                        {
                            lines++;
                            string d = LineTipDifference(tree, rels, line, recById, out int sep);
                            hops += sep;
                            if (d == null) { equal++; continue; }
                            string row = fixture + " v" + force + ": " + d;
                            if (IsKnownLineTipDifference(line.Key, d)) known.Add(row);
                            else unexpected.Add(row);
                        }
                }
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "rows {0}: lines={1} equal={2} separation hops (not shared)={3}",
                    force == 0 ? "as loaded" : "after a version-" + force + " pass", lines, equal, hops));
            }
            sb.AppendLine("known=" + known.Count);
            foreach (string k in known) sb.AppendLine("- known " + k);
            sb.AppendLine("unexpected=" + unexpected.Count);
            foreach (string u in unexpected) sb.AppendLine("- " + u);
            output.WriteLine(sb.ToString());
            SplitRuleV4Phase0Tests.WriteScratch("line-vs-effective-tip.md", sb);
            Assert.True(fixtures >= 50, "fixtures=" + fixtures);
            Assert.Empty(unexpected);
            // The known case is still there (both row shapes); when the walk's owner settles it,
            // this reds and the list empties.
            Assert.Equal(2, known.Count);
        }
        // ------------------------------------------------------------------ the judgment through the real pass

        private static string KeptSummary(SplitRuleV4.Judgment j)
            => string.Join(";", j.Kept.OrderBy(c => c.CutUT).Select(c => c.Rule + "@" + c.CutUT.ToString("F1", CultureInfo.InvariantCulture) + ":" + c.Role));

        private static string VerdictSummary(SplitRuleV4.Judgment j)
            => string.Join(" | ", j.Verdicts.Select(c => c.Rule + ":" + c.Status + ":" + c.Reason + ":"
                + c.CutUT.ToString("F3", CultureInfo.InvariantCulture) + ":" + c.Role + ":" + c.BeforeTier + ">" + c.AfterTier));

        private static string RowSummary(RecordingTree tree)
            => string.Join("\n", tree.Recordings.Values.OrderBy(r => r.StartUT).ThenBy(r => r.RecordingId, StringComparer.Ordinal)
                .Select(r => string.Format(CultureInfo.InvariantCulture, "{0} {1:R} {2:R} chain={3}:{4} sec={5} pts={6} segs={7} v{8} {9}",
                    r.RecordingId, r.StartUT, r.EndUT, r.ChainId, r.ChainIndex, r.TrackSections.Count, r.Points.Count,
                    r.OrbitSegments.Count, r.SplitRuleVersion, r.SegmentRole)));

        /// <summary>One recording alone in its tree, or with a probe released at
        /// <paramref name="fenceUT"/> (a background split: the recording flies on, the probe's
        /// snapshot is the fence's).</summary>
        private static RecordingTree Shape(Recording rec, double fenceUT = double.NaN, ConfigNode probeSnapshot = null)
        {
            var tree = new RecordingTree { Id = "tp-" + rec.RecordingId, TreeName = "tp", RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            if (!double.IsNaN(fenceUT))
            {
                Recording probe = Build(rec.RecordingId + "-probe", fenceUT, Lko(100));
                probe.VesselPersistentId = 77;
                probe.ParentBranchPointId = "bp-" + rec.RecordingId;
                probe.GhostVisualSnapshot = probeSnapshot;
                tree.AddOrReplaceRecording(probe);
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "bp-" + rec.RecordingId, UT = fenceUT, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE",
                    ParentRecordingIds = new List<string> { rec.RecordingId }, ChildRecordingIds = new List<string> { probe.RecordingId },
                });
            }
            return tree;
        }

        /// <summary>The production shape of a staging inside a departure burn: the recording
        /// ends at the separation and the same vessel's child continues the line (with the
        /// burn's second part), the released probe's snapshot an orbit.</summary>
        private static RecordingTree ContinuedByAChild()
        {
            var tree = new RecordingTree { Id = "tp-fcc", TreeName = "tp", RootRecordingId = "fcc-a" };
            Recording a = Build("fcc-a", 0, Lko(3000), Burn(10));
            a.ChildBranchPointId = "bp-fcc";
            Recording b = Build("fcc-b", 3010, Burn(50), KickToward(20000, 3060, 12000000, true));
            b.ParentBranchPointId = "bp-fcc";
            Recording probe = Build("fcc-probe", 3010, Lko(100));
            probe.VesselPersistentId = 77;
            probe.ParentBranchPointId = "bp-fcc";
            probe.GhostVisualSnapshot = OrbitSnapshot(3010.5, 680000, 0.006);
            foreach (var r in new[] { a, b, probe }) tree.AddOrReplaceRecording(r);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-fcc", UT = 3010, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "fcc-a" }, ChildRecordingIds = new List<string> { "fcc-b", "fcc-probe" },
            });
            return tree;
        }

        private static Recording Terminal(Recording r, double epoch)
        {
            r.TerminalStateValue = TerminalState.Orbiting;
            r.TerminalOrbitBody = "Kerbin";
            r.TerminalOrbitSemiMajorAxis = 690000;
            r.TerminalOrbitEccentricity = 0.01;
            r.TerminalOrbitEpoch = epoch;
            return r;
        }

        private static Recording Held(Recording r, int section)
        {
            var s = r.TrackSections[section];
            s.minAltitude = 100000f;
            s.maxAltitude = 100050f;
            r.TrackSections[section] = s;
            return r;
        }

        /// <summary>Every row of the candidate table (3.4), every guard (3.6) and the named shapes
        /// of 7.3 step 3, each with the kept cuts the fixed tier set gives (variant A, 8.1). A
        /// line never ends in a physics coast here: the pass's boring-tail trim
        /// (<see cref="CommittedListOptimizer.TrimBoringTailsForOptimization"/>) shortens one, and
        /// production judges before that trim (3.9), so such a line would compare a reading no
        /// pass makes (the held tier and G1-missing changed verdict on the trimmed rows).</summary>
        internal static readonly Dictionary<string, Func<RecordingTree>> PassShapes = new Dictionary<string, Func<RecordingTree>>
        {
            ["L1"] = () => Shape(Build("l1", 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, true))),
            ["kick-meets-nothing"] = () => Shape(Build("kick", 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, false))),
            ["L2"] = () => Shape(Build("l2", 0, Lko(3000), Burn(30), Falling(1000))),
            ["L2-airless"] = () => Shape(Build("l2mun", 0, MunOrbit(3000), Burn(30, "Mun"), MunFalling(1000))),
            ["L4"] = () => Shape(Build("l4", 0, MunArrival(3000), Burn(60, "Mun"), MunFalling(500))),
            ["A1"] = () => Shape(Build("a1", 0, Suborbital(200), Burn(60), Lko(3000))),
            ["A2"] = () => Shape(Build("a2", 0, MunArrival(3000), Burn(120, "Mun"), MunOrbit(3000))),
            ["A3"] = () => Shape(Build("a3", 0, Rails(3000, "Duna", -800000, 1.3, -20.0), Burn(100, "Duna"), Rails(2000, "Duna", 500000, 0.4, 2.0))),
            ["A4"] = () => Shape(Build("a4", 0, Atmo(120), Suborbital(100), Burn(120), KickToward(20000, 340, 12000000, true))),
            ["A6-kept-orbit"] = () => Shape(Build("a6", 0, MunReturn(Rails(5000, "Kerbin", 2000000, 0.2)))),
            ["A6-then-deorbit"] = () => Shape(Build("a6d", 0, MunReturn(Rails(0.33 * KerbinPeriod(2000000), "Kerbin", 2000000, 0.2), Burn(30), Falling(1000)))),
            ["A6-second-pass"] = () => Shape(Build("a6two", 0, MunReturn(Rails(4000, "Kerbin", 2000000, 0.2), Burn(60), Rails(20000, "Kerbin", 1200000, 0.05)))),
            ["A6-gone-around-before-a-fence"] = () =>
            {
                double coast = 0.9 * KerbinPeriod(2000000);
                return Shape(Build("a6r", 0, MunReturn(Rails(coast, "Kerbin", 2000000, 0.2), Burn(30), Rails(3000, "Kerbin", 2100000, 0.2))),
                    BrakingEnd + coast + 100);
            },
            ["G2a-two-passes-before-a-fence"] = () =>
            {
                double c1 = 0.3 * KerbinPeriod(2000000), c2 = 0.2 * KerbinPeriod(1200000);
                return Shape(Build("a6f", 0, MunReturn(Rails(c1, "Kerbin", 2000000, 0.2), Burn(60), Rails(c2 + 3000, "Kerbin", 1200000, 0.05))),
                    BrakingEnd + c1 + 60 + c2);
            },
            ["G2a-aim-step-to-an-soi-change"] = () => Shape(Build("aim", 0, MunReturn(Rails(3000, "Kerbin", 3000000, 0.1), Burn(60),
                InsideSoiOf(3000, "Minmus", BrakingEnd + 3060), Rails(5000, "Minmus", -300000, 1.4, -2.0)))),
            ["G2a-capture-after-a-child"] = () => Shape(Build("a2c", 0, MunOrbit(2000), Burn(60, "Mun"), MunDeparture(3000),
                Rails(20000, "Kerbin", -5000000, 1.3, 0.3), Burn(200), Rails(30000, "Kerbin", 3000000, 0.1))),
            ["braking-that-still-falls"] = () => Shape(Build("bf", 0, MunReturn(Falling(3000)))),
            ["braking-falls-into-the-air"] = () => Shape(Build("bff", 0, MunOrbit(2000), Burn(60, "Mun"), MunDeparture(3000),
                Rails(20000, "Kerbin", 5000000, 0.9, 2.0), Burn(200), Falling(3000))),
            ["correction"] = () =>
            {
                S leg = KickToward(300, 3060, 12000000, true);
                S trim = leg;
                trim.Duration = 20000;
                return Shape(Build("corr", 0, Lko(3000), Burn(60), leg, Burn(10), trim));
            },
            ["burns-within-120s"] = () => Shape(Build("group", 0, Lko(3000), Burn(30), Coast(100), Burn(30), KickToward(20000, 3160, 12000000, true))),
            ["tap"] = () => Shape(Build("tap", 0, Lko(3000), Burn(0.3), Lko(3000))),
            ["unknown-side"] = () => Shape(Build("unk", 0, Coast(300), Burn(60), Coast(300))),
            ["G1a"] = () => Shape(Build("g1a", 0, MunOrbit(3000), Burn(60, "Mun"), MunDeparture(3000), Rails(20000, "Kerbin", 8000000, 0.3, 2.0))),
            ["G1-sibling"] = () => Shape(Build("g1", 0, MunOrbit(3000), Burn(60, "Mun"), MunDeparture(3000), InsideSoiOf(20000, "Minmus", 6060))),
            ["G1-moon-flyby-on-the-way-out"] = () => Shape(Build("fb", 0, Lko(3000), Burn(60), Rails(5000, "Kerbin", -2000000, 1.5, 0.3),
                MunDeparture(3000), Rails(20000, "Kerbin", -2000000, 1.5, 1.0), InsideSoiOf(30000, "Duna", 31060, 0.001))),
            ["G1-missing"] = () => Shape(Build("g1m", 0, MunOrbit(3000), Burn(60, "Mun"), MunDeparture(3000), Coast(500), Burn(10), Coast(500))),
            ["escape-then-aim"] = () => Shape(EscapeThenAim("eta")),
            ["multi-kick"] = () => Shape(MultiKick("mk")),
            ["snapshot-tier"] = () => Shape(Build("snap", 0, Suborbital(200), Burn(60), Coast(1), Lko(3000)), 261, OrbitSnapshot(261.5, 690000, 0.01)),
            ["fence-inside-a-burn"] = () => Shape(Build("fib", 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, true)), 3010),
            ["fence-inside-a-burn-with-snapshot"] = () => Shape(Build("fibs", 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, true)),
                3010, OrbitSnapshot(3010.5, 680000, 0.006)),
            ["fence-inside-a-burn-continued-by-a-child"] = () => ContinuedByAChild(),
            ["maneuver-spanning-a-fence"] = () => Shape(Build("fs", 0, Lko(3000), Burn(60), Coast(70), Burn(60), KickToward(20000, 3190, 12000000, true)), 3090),
            ["terminal-tier"] = () => Shape(Terminal(Build("term", 0, Suborbital(200), Burn(60), Coast(3000)), 3260)),
            ["spacing"] = () => Shape(Build("sp", 0, Suborbital(200), Burn(60), Lko(30))),
            ["held-tier"] = () => Shape(Held(Build("held", 0, Suborbital(200), Burn(60), Coast(3000), Burn(30), Lko(3000)), 2)),
        };

        // The kept cuts per shape under the fixed tier set. A fence inside a burn with an orbit
        // snapshot: the part after the fence is the departure (3.2 shapes table). Where the line
        // continues in the same vessel's child (production) the cut is the child's start, at
        // the fence; where one recording flies through the fence (the background-split shape,
        // no section boundary at the fence) the nearest section boundary, the burn's start,
        // lies BEFORE the fence, so the maneuver keeps no cut (build step 4: a cut never moves
        // across a fence; step 3 pinned L1@3000.0 here).
        internal static readonly Dictionary<string, string> PassShapeKept = new Dictionary<string, string>
        {
            ["A1"] = "A1@260.0:orbit",
            ["A2"] = "A2@3120.0:orbit",
            ["A3"] = "A3@3100.0:aerobraking",
            ["A4"] = "A4@340.0:transfer",
            ["A6-gone-around-before-a-fence"] = "A6@25260.0:orbit",
            ["A6-kept-orbit"] = "A6@25260.0:orbit",
            ["A6-second-pass"] = "A6@25260.0:orbit",
            ["A6-then-deorbit"] = "A6@25260.0:orbit;L2@28380.7:deorbit",
            ["G1-missing"] = "",
            ["G1-moon-flyby-on-the-way-out"] = "",
            ["G1-sibling"] = "",
            ["G1a"] = "",
            ["G2a-aim-step-to-an-soi-change"] = "",
            ["G2a-capture-after-a-child"] = "A2@25260.0:orbit",
            ["G2a-two-passes-before-a-fence"] = "",
            ["L1"] = "L1@3000.0:transfer",
            ["L2"] = "L2@3000.0:deorbit",
            ["L2-airless"] = "L2@3000.0:descent",
            ["L4"] = "L4@3000.0:descent",
            ["braking-falls-into-the-air"] = "L1@2000.0:transfer",
            ["braking-that-still-falls"] = "L2@25060.0:deorbit",
            ["burns-within-120s"] = "L1@3000.0:transfer",
            ["correction"] = "L1@3000.0:transfer",
            ["escape-then-aim"] = "",
            ["fence-inside-a-burn"] = "",
            ["fence-inside-a-burn-with-snapshot"] = "",
            ["fence-inside-a-burn-continued-by-a-child"] = "L1@3010.0:transfer",
            ["held-tier"] = "A1@260.0:orbit",
            ["kick-meets-nothing"] = "",
            ["maneuver-spanning-a-fence"] = "",
            ["multi-kick"] = "L1@123060.0:transfer",
            ["snapshot-tier"] = "A1@260.0:orbit",
            ["spacing"] = "",
            ["tap"] = "",
            ["terminal-tier"] = "A1@260.0:orbit",
            ["unknown-side"] = "",
        };

        public static IEnumerable<object[]> PassShapeNames() => PassShapes.Keys.Select(k => new object[] { k });

        /// <summary>
        /// The judgment of every line of <paramref name="tree"/> keyed by line, with the verdicts
        /// and the kept cuts.
        /// </summary>
        private static Dictionary<string, string> JudgeAll(RecordingTree tree, out Dictionary<string, string> kept)
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            kept = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (SplitRuleV4.LineInput line in CheckedLines(tree, null))
            {
                SplitRuleV4.Judgment j = SplitRuleV4.Judge(line, SplitRuleV4.FixedTierOptions(log: false));
                all[line.Key] = VerdictSummary(j);
                kept[line.Key] = KeptSummary(j);
            }
            return all;
        }

        // Design 7.3 step 3: each shape run twice through the real pass. Nothing dispatches yet,
        // so the real pass runs as version 4's scan will run first (version 2, no burn map,
        // 3.9) and the judgment reads the rows it left: the verdicts on the pass's rows equal the
        // verdicts on the shape as one row, after the first pass and after a second pass that
        // changes no row; cutting the pass's rows at every kept cut (the real SplitAtSection)
        // leaves the cut set unchanged (R3 per shape).
        // catches: a verdict that depends on how the version-2 pass cut the rows, a second pass
        // that moves a row, or a kept cut that the cut itself would undo.
        [Theory]
        [MemberData(nameof(PassShapeNames))]
        public void Shape_TwiceThroughTheRealPass_SameVerdicts(string name)
        {
            Dictionary<string, string> reference = JudgeAll(PassShapes[name](), out Dictionary<string, string> refKept);
            RecordingTree tree = PassShapes[name]();
            foreach (Recording r in tree.Recordings.Values) r.TreeId = tree.Id;
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values.ToList()) RecordingStore.AddRecordingWithTreeForTesting(r);
            RecordingOptimizer.ForceSplitRuleVersionForTesting(RecordingStore.CommittedRecordings.ToList(),
                RecordingOptimizer.SplitRuleVersionPassRules);

            string rowsAfterFirst = null;
            for (int pass = 1; pass <= 2; pass++)
            {
                CommittedListOptimizer.RunOptimizationPass();
                RecordingTree stored = SplitRuleV4Phase0Tests.Trees().Single(t => t.Id == tree.Id);
                string rows = RowSummary(stored);
                output.WriteLine("pass " + pass + " rows:\n" + rows);
                if (pass == 1) rowsAfterFirst = rows;
                else Assert.Equal(rowsAfterFirst, rows);
                Dictionary<string, string> got = JudgeAll(stored, out Dictionary<string, string> gotKept);
                Assert.Equal(reference.Keys.OrderBy(k => k, StringComparer.Ordinal), got.Keys.OrderBy(k => k, StringComparer.Ordinal));
                foreach (KeyValuePair<string, string> kv in reference)
                {
                    output.WriteLine(kv.Key + " kept=" + refKept[kv.Key] + "\n  " + kv.Value);
                    Assert.Equal(kv.Value, got[kv.Key]);
                }
            }

            // R3 on the pass's rows: cut every piece at its kept entries, highest first, and judge again.
            RecordingTree after = SplitRuleV4Phase0Tests.Trees().Single(t => t.Id == tree.Id);
            foreach (SplitRuleV4.LineInput line in CheckedLines(after, null))
            {
                SplitRuleV4.Judgment j = SplitRuleV4.Judge(line, SplitRuleV4.FixedTierOptions(log: false));
                var cuts = j.Kept.Where(c => !c.AtPieceEdge && c.CutRec != null).ToList();
                if (cuts.Count == 0) continue;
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
                        Assert.NotNull(tip);
                        tips.Insert(0, tip);
                    }
                    cut.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head, EntersByChain = p.EntersByChain, EntersBySwitch = p.EntersBySwitch,
                        IsFork = p.IsFork, EndReadableAsLineEnd = p.EndReadableAsLineEnd });
                    foreach (Recording t in tips) cut.Pieces.Add(new SplitRuleV4.LinePiece { Rec = t, EntersByChain = true });
                }
                Assert.Equal(KeptSummary(j), KeptSummary(SplitRuleV4.Judge(cut, SplitRuleV4.FixedTierOptions(log: false))));
            }

            // The verdict itself, pinned per shape (the pure cells above hold the reasons).
            string keptAll = string.Join(" / ", refKept.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value).Where(v => v.Length > 0));
            output.WriteLine("KEPT " + name + " = " + keptAll);
            Assert.True(PassShapeKept.ContainsKey(name), "no pinned kept set for " + name + ": " + keptAll);
            Assert.Equal(PassShapeKept[name], keptAll);
        }

        // ------------------------------------------------------------------ the reviewer's later flight (5.4)

        /// <summary>One recording's bytes: its RECORDING node in the tree's save and its
        /// trajectory through the text sidecar codec.</summary>
        private static string Bytes(RecordingTree tree, string id)
        {
            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            ConfigNode rec = node.GetNodes("RECORDING").Single(n => n.GetValue("recordingId") == id);
            var tw = new ConfigNode("TRAJECTORY");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(tw, tree.Recordings[id]);
            return rec.ToString() + "\n" + tw.ToString();
        }

        /// <summary>What the version-4 pass will do to a line's pending rows (3.9; unwired until
        /// build step 4): judge with the stored facts, cut every kept entry with the real
        /// SplitAtSection (the halves both pending, the commit marker moved to the second half,
        /// 1.5), then clear the judged rows. Returns the judgment.</summary>
        private static SplitRuleV4.Judgment OrganizeLine(RecordingTree tree, string chainId)
        {
            SplitRuleV4.LineInput line = CheckedLines(tree, null).Single();
            SplitRuleV4.LoadCommitFacts(line);
            SplitRuleV4.Judgment j = SplitRuleV4.Judge(line, SplitRuleV4.FixedTierOptions(log: false));
            var judged = new HashSet<string>(line.Pieces.Where(p => p.Rec.SplitPending).Select(p => p.Rec.RecordingId), StringComparer.Ordinal);
            foreach (SplitRuleV4.CutCandidate c in j.Kept.Where(c => !c.AtPieceEdge && c.CutRec != null).OrderByDescending(c => c.CutUT))
            {
                Assert.True(c.CutRec.SplitPending, "a kept cut in an organized row at " + c.CutUT);
                Recording tip = RecordingOptimizer.SplitAtSection(c.CutRec, c.CutSection);
                Assert.NotNull(tip);
                tip.TreeId = tree.Id;
                tip.SplitRuleVersion = SplitRuleV4.Version;
                tip.SplitPending = true;
                tip.SplitCommitEnd = c.CutRec.SplitCommitEnd;
                c.CutRec.SplitCommitEnd = false;
                tree.AddOrReplaceRecording(tip);
                judged.Add(tip.RecordingId);
            }
            int i = 0;
            foreach (Recording r in tree.Recordings.Values.Where(r => r.EvaCrewName == null).OrderBy(r => r.StartUT))
            {
                r.ChainId = chainId;
                r.ChainIndex = i++;
            }
            SplitRuleV4.ClearPendingAfterPass(tree.Recordings.Values, judged, null);
            return j;
        }

        // Design 5.4, the reviewer's flight: circularize, commit while still in physics (no
        // on-rails checkpoint after the burn: the terminal orbit decides A1), fly the vessel
        // again, burn within two minutes of the commit end. Until step 4 wires the append and the
        // pass, the cell drives the pieces that exist (the stamps, MarkCommitEnds,
        // LoadCommitFacts, the judgment, SplitAtSection, ClearPendingAfterPass,
        // StartAppendedPiece, SplitPieceFoldRefusal); step 4 runs it through the real pass.
        // catches: commit 1's rows changed by commit 2 (the A1 boundary moved or gone, an
        // organized row cut again), the later burn read as part of commit 1's maneuver, or the
        // organized old tip foldable into the live copy.
        [Fact]
        public void ReviewerLaterFlight_CommitOnesRowsByteEqual_TheNewBurnAppendedInItsOwnRow()
        {
            RecordingStore.SuppressLogging = true;
            try
            {
                var tree = new RecordingTree { Id = "lf", TreeName = "lf", RootRecordingId = "lf1" };
                Recording c1 = Stamped(Build("lf1", 0, Atmo(150), Suborbital(100), Burn(60), Coast(240)));
                c1.TreeId = tree.Id;
                Terminal(c1, c1.EndUT);
                double commitEnd = c1.EndUT;
                tree.AddOrReplaceRecording(c1);

                // Commit 1 and its pass.
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));
                SplitRuleV4.Judgment j1 = OrganizeLine(tree, "lfc");
                Assert.Equal("A1@310.0:orbit", KeptSummary(j1));
                Assert.Equal(SplitRuleV4.Tier.Terminal, j1.Kept.Single().AfterTier);
                Recording oldTip = tree.Recordings.Values.OrderBy(r => r.StartUT).Last();
                Assert.Equal(310.0, oldTip.StartUT);
                Assert.Equal(commitEnd, oldTip.EndUT);
                Assert.All(tree.Recordings.Values, r => Assert.False(r.SplitPending || r.SplitCommitEnd));
                var commit1 = tree.Recordings.Keys.ToDictionary(id => id, id => Bytes(tree, id), StringComparer.Ordinal);

                // The vessel flown again: the live copy is a clone of the organized old tip; the
                // later data from the commit end on becomes a new piece appended to the chain.
                Recording live = Recording.DeepClone(oldTip);
                Assert.NotNull(CommittedListOptimizer.SplitPieceFoldRefusal(oldTip, live));
                Recording c2 = Build("lf2", commitEnd, Coast(60), Burn(30), Rails(3000, "Kerbin", 900000, 0.05));
                SplitRuleV4.StartAppendedPiece(c2);
                Assert.True(c2.SplitPending);
                Assert.False(c2.SplitCommitEnd);
                c2.TreeId = tree.Id;
                c2.ChainId = "lfc";
                c2.ChainIndex = oldTip.ChainIndex + 1;
                tree.AddOrReplaceRecording(c2);
                Assert.True(SplitRuleV4.IsLinkedOldTip(oldTip, tree.Recordings.Values));

                // Commit 2 and its pass.
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));
                Assert.True(c2.SplitCommitEnd);
                var line2 = CheckedLines(tree, null).Single();
                SplitRuleV4.LoadCommitFacts(line2);
                Assert.Equal(commitEnd, line2.OrganizedUntilUT);
                SplitRuleV4.Judgment j2 = OrganizeLine(tree, "lfc");
                output.WriteLine("commit 2: " + Dump(j2));
                // Nothing at or before the commit end is cut again, and the later burn is a
                // maneuver of its own, starting after the commit end.
                Assert.DoesNotContain(j2.Kept, c => c.CutUT <= commitEnd + 1e-6);
                Assert.Contains(j2.Maneuvers, m => m.Start >= commitEnd + 59 && m.Start <= commitEnd + 61);
                Assert.DoesNotContain(j2.Maneuvers, m => m.Start < commitEnd && m.End > commitEnd);

                // Commit 1's rows: byte-equal (this old tip was already a chain piece, has no
                // spawn stamp and no predicted part, so no link field changes), and through a
                // save and a load too. The new piece is a row of its own; nothing was folded.
                foreach (KeyValuePair<string, string> kv in commit1) Assert.Equal(kv.Value, Bytes(tree, kv.Key));
                RecordingTree loaded = ThroughTheCodec(tree);
                foreach (KeyValuePair<string, string> kv in commit1) Assert.Equal(kv.Value, Bytes(loaded, kv.Key));
                Assert.Equal(3, tree.Recordings.Count);
                Assert.Contains(tree.Recordings.Values, r => r.StartUT == 310.0);
                Assert.Equal(commitEnd, tree.Recordings["lf2"].StartUT);
            }
            finally { RecordingStore.SuppressLogging = false; }
        }

        // ------------------------------------------------------------------ the truncation property (3.2), a burn the fence splits

        // The production staging shape (the line continues in the same vessel's child at the
        // fence) re-flown from the fence: HEAD is the recording before the fence, organized
        // (its cuts the prior cuts, the organized end at the fork's start), the fork flies the
        // same second part again. The kept cuts before the fence and the verdicts from it on
        // equal the whole line's.
        // catches: a decision before the fence that reads the future after it, or a Re-Fly from
        // a fence inside a burn that changes the cuts before it.
        [Fact]
        public void Truncation_ABurnTheFenceSplits_ReFlownFromTheFence_SameCutsBeforeIt()
        {
            const double f = 3010;
            RecordingTree wholeTree = ContinuedByAChild();
            var whole = SplitRuleV4.Judge(CheckedLines(wholeTree, null).Single(l => l.Pieces[0].Rec.RecordingId == "fcc-a"),
                SplitRuleV4.FixedTierOptions(log: false));

            RecordingTree tree = ContinuedByAChild();
            Recording fork = Build("fcc-fork", f, Burn(50), KickToward(20000, 3060, 12000000, true));
            tree.AddOrReplaceRecording(fork);
            var rels = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = "fcc-b", NewRecordingId = "fcc-fork", UT = f },
            };
            var line = CheckedLines(tree, rels).Single(l => l.Pieces[0].Rec.RecordingId == "fcc-a");
            Assert.Equal(new[] { "fcc-a", "fcc-fork" }, line.Pieces.Select(p => p.Rec.RecordingId).ToArray());
            line.OrganizedUntilUT = f;
            foreach (var c in whole.Kept.Where(c => c.CutUT < f)) line.PriorCuts.Add(new SplitRuleV4.PriorCut { UT = c.CutUT, Rule = c.Rule });
            var refly = SplitRuleV4.Judge(line, SplitRuleV4.FixedTierOptions(log: false));
            output.WriteLine("whole: " + Dump(whole));
            output.WriteLine("refly: " + Dump(refly));
            Assert.Equal(KeptSummary(whole), KeptSummary(refly));
            // Read as production reads it, HEAD's maneuver is past (organized), never judged again.
            Assert.All(refly.Verdicts.Where(c => c.M.End <= f + 1e-3), c => Assert.Equal(SplitRuleV4.Status.Organized, c.Status));
            // The old reading (HEAD pending, no prior cuts) gives HEAD's maneuver the whole line's verdict too.
            var pendingLine = CheckedLines(tree, rels).Single(l => l.Pieces[0].Rec.RecordingId == "fcc-a");
            var pending = SplitRuleV4.Judge(pendingLine, SplitRuleV4.FixedTierOptions(log: false));
            Assert.Equal(Before(whole, f), Before(pending, f));
            Assert.Equal(KeptSummary(whole), KeptSummary(pending));
            Func<SplitRuleV4.Judgment, string> from = j => string.Join(";", j.Verdicts.Where(c => c.M.Start >= f - 1e-3)
                .Select(c => c.Rule + ":" + c.Status + ":" + c.Reason + ":" + c.CutUT.ToString("F1", CultureInfo.InvariantCulture)));
            Assert.Equal(from(whole), from(refly));
            Assert.Equal("L1@3010.0:transfer", KeptSummary(refly));
        }

        // ------------------------------------------------------------------ the fence set against the rewind point splits

        // A line flying through one branch point of the given type: "a" ends there, "b" (the same
        // vessel) continues the line, "c" is the other vessel (a probe, debris or an EVA kerbal).
        private static SplitRuleV4.LineInput SplitLine(BranchPointType type, string cause, string other)
        {
            var tree = new RecordingTree { Id = "fs-" + type + "-" + other, TreeName = "fs" };
            Recording a = Build("a", 0, Lko(100));
            a.ChildBranchPointId = "bp";
            Recording b = Build("b", 100, Lko(100));
            b.ParentBranchPointId = "bp";
            Recording c = Build("c", 100, Lko(100));
            c.VesselPersistentId = 99;
            c.ParentBranchPointId = "bp";
            c.IsDebris = other == "debris";
            if (other == "eva") c.EvaCrewName = "Jebediah Kerman";
            foreach (var r in new[] { a, b, c }) tree.AddOrReplaceRecording(r);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", UT = 100, Type = type, SplitCause = cause,
                ParentRecordingIds = new List<string> { "a" }, ChildRecordingIds = new List<string> { "b", "c" },
            });
            return CheckedLines(tree, null).Single(l => l.Pieces[0].Rec.RecordingId == "a");
        }

        // The split types the three rewind point authoring sites hand to RewindPointAuthor.Begin
        // (3.1 FENCE): ParsekFlightSplitBrancher.TryAuthorRewindPointForSplit (an undock; an EVA
        // is refused inside Begin), TryAuthorRewindPointForBreakup (the coalescer's JointBreak
        // with its stored cause or DECOUPLE, or a Breakup) and
        // BackgroundRecorder.TryAuthorRewindPointForBackgroundSplit (a JointBreak).
        public static IEnumerable<object[]> RewindPointSplits()
        {
            yield return new object[] { (int)BranchPointType.Undock, "UNDOCK" };
            yield return new object[] { (int)BranchPointType.JointBreak, "DECOUPLE" };
            yield return new object[] { (int)BranchPointType.JointBreak, CrashCoalescer.BrokeOffSplitCause };
            yield return new object[] { (int)BranchPointType.Breakup, null };
        }

        // catches: a split that gets a rewind point (two controllable vessels after it, a type
        // Begin accepts) not read as a fence, or a stage that drops only debris read as one.
        [Theory]
        [MemberData(nameof(RewindPointSplits))]
        public void FenceSet_CoversEverySplitThatGetsARewindPoint(int typeValue, string cause)
        {
            var type = (BranchPointType)typeValue;
            Assert.True(RewindPointAuthor.IsReFlySplitType(type));
            var probe = SplitLine(type, cause, "probe");
            Assert.Equal(new[] { "a", "b" }, probe.Pieces.Select(p => p.Rec.RecordingId).ToArray());
            var f = Assert.Single(probe.Fences);
            Assert.Equal(100.0, f.UT);
            Assert.Equal(SplitRuleV4.FenceKind.Split, f.Kind);
            Assert.Equal("bp", f.BranchPointId);
            // One controllable vessel after it: no rewind point is authored (single-controllable
            // split), and only an undock is a fence (every undock is, 3.1).
            var debris = SplitLine(type, cause, "debris");
            if (cause == "UNDOCK") Assert.Equal(SplitRuleV4.FenceKind.Undock, Assert.Single(debris.Fences).Kind);
            else Assert.Empty(debris.Fences);
        }

        // catches: the ship's recording, which goes on uncut past the undock of a half with no command
        // part, cut there by the split rules, so its loops and routes changed.
        [Fact]
        public void FenceSet_AnUndockThatLetsGoOnlyAHalfWithNoCommandPart_IsNone()
        {
            var tree = new RecordingTree { Id = "uh", TreeName = "uh" };
            Recording ship = Build("a", 0, Lko(200));
            Recording half = Build("c", 100, Lko(60));
            half.VesselPersistentId = 99;
            half.ParentBranchPointId = "bp";
            half.IsDebris = true;
            tree.AddOrReplaceRecording(ship);
            tree.AddOrReplaceRecording(half);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", UT = 100, Type = BranchPointType.JointBreak, SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "a" }, ChildRecordingIds = new List<string> { "c" },
            });
            Assert.Single(CheckedLines(tree, null).Single(l => l.Pieces[0].Rec.RecordingId == "a").Fences);

            half.UndockedHalf = true;

            Assert.Empty(CheckedLines(tree, null).Single(l => l.Pieces[0].Rec.RecordingId == "a").Fences);
        }

        // catches: an EVA read as a fence (Re-Fly is for vessel separations only, so Begin
        // refuses it and the line stops there), or a fence at a branch point type Begin would
        // refuse.
        [Fact]
        public void FenceSet_NoFenceWhereBeginRefuses_TheEvaAmongThem()
        {
            Assert.False(RewindPointAuthor.IsReFlySplitType(BranchPointType.EVA));
            Assert.Empty(SplitLine(BranchPointType.EVA, null, "eva").Fences);
            foreach (BranchPointType t in Enum.GetValues(typeof(BranchPointType)))
            {
                var line = SplitLine(t, null, "probe");
                if (line.Fences.Count > 0)
                    Assert.True(RewindPointAuthor.IsReFlySplitType(t), t + " is a fence but gets no rewind point");
            }
        }

        // catches: a rewind point authoring site handed a split type the two cells above do not
        // cover (the types read from the three sites' source, comment stripped).
        [Fact]
        public void FenceSet_TheAuthoringSitesHandBeginOnlyTheCoveredTypes()
        {
            string root = OptimizerRepeatPassSweepTests.RepoRoot();
            Func<string, string> src = rel => FrozenSource.StripComments(File.ReadAllText(Path.Combine(root, rel)));
            string brancher = src("Source/Parsek/Controllers/ParsekFlightSplitBrancher.cs");
            Assert.Contains("if (branchType == BranchPointType.Undock || branchType == BranchPointType.EVA)", brancher);
            Assert.Contains("TryAuthorRewindPointForSplit(bp, BranchPointType.EVA,", brancher);
            Assert.Equal(3, CountOf(brancher, "TryAuthorRewindPointForSplit("));
            Assert.Equal(2, CountOf(brancher, "TryAuthorRewindPointForBreakup("));
            Assert.Contains("var breakupBp = host.crashCoalescer.Tick(currentUT);", brancher);
            string coalescer = src("Source/Parsek/Recording/CrashCoalescer.cs");
            var made = System.Text.RegularExpressions.Regex.Matches(coalescer, @"Type = BranchPointType\.(\w+)")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToArray();
            Assert.Equal(new[] { "Breakup", "JointBreak" }, made);
            string background = src("Source/Parsek/Recording/BackgroundRecorder.SplitDetection.cs");
            Assert.Equal(2, CountOf(background, "TryAuthorRewindPointForBackgroundSplit("));
            Assert.Equal(1, CountOf(background, " branchType = "));
            Assert.Contains("BranchPointType branchType = BackgroundUndockBranchType(undockedPortPid, kerbalNames != null);", background);
            Assert.Contains("return undockedPortPid != 0u ? BranchPointType.Undock : BranchPointType.JointBreak;", background);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + 1, StringComparison.Ordinal)) n++;
            return n;
        }
    }
}
