using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The Mission Profile over committed harness fixtures (design-mission-profile.md section
    /// 11.2, Appendix A): the profile each worked example pins, row by row, and the line set
    /// against the Missions tab's vessel-row set.
    /// </summary>
    [Collection("Sequential")]
    public class MissionProfileFixtureTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        internal const string MunLandingTree = "0da22482a8a648c6835b7bcd6b0f200d";
        internal const string BdockFirstTree = "788554a928324f148dd313dd26322638";
        internal const string BdockDockingTree = "8c677bba0ec04e558c6ebec4ad8c3c9f";
        internal const string MunScienceTree = "101f15b0b8f641cba703154cfe90e39a";

        public MissionProfileFixtureTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
        }

        internal sealed class Built
        {
            public RecordingTree Tree;
            public MissionStructure Structure;
            public MissionProfileRequest Request;
            public List<MissionVesselRow> TabRows;
            public MissionProfile Profile;
        }

        internal static Built BuildLikeTheWindow(List<RecordingTree> trees, string treeId,
            Func<string, string> missionOfTree, Mission mission = null,
            ICollection<string> effective = null, IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            RecordingTree tree = trees.First(t => t.Id == treeId);
            var b = new Built { Tree = tree, Structure = MissionStructureBuilder.Build(tree) };
            var partners = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, string> names = MissionVesselNaming.Build(tree, b.Structure,
                MissionVesselNaming.LaunchIndex.Build(trees), missionOfTree,
                out MissionVesselNaming.Tally _, null, partners);
            DockEventGraph graph = DockEventGraph.Build(trees, id => true, "test");
            Func<string, string, string> missionNames = (tid, rid) => missionOfTree(tid);
            b.Request = new MissionProfileRequest
            {
                Mission = mission ?? new Mission("m-" + treeId, treeId, missionOfTree(treeId)),
                Tree = tree,
                Structure = b.Structure,
                VesselNames = names,
                PartnerLegIds = partners,
                EffectiveRecordingIds = effective,
                SupersedeRelations = supersedes,
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                DateFormatter = ut => "UT " + ut.ToString("F1", CultureInfo.InvariantCulture),
                PartTitleResolver = StructureListBdockFixtureTests.StockTitles,
                MergePartnerResolver = (bp, viewer) => MissionStructureListBuilder.DescribeMergePartnerFromGraph(
                    graph, tree.Id, bp, viewer, missionNames),
                CommittedTrees = trees,
                TreeMissionName = missionOfTree,
            };
            b.TabRows = TabVesselRows(tree, names, partners);
            b.Profile = MissionProfileBuilder.BuildProfile(b.Request);
            return b;
        }

        // The Missions tab's rows, derived from the tab's own inputs the way
        // MissionsWindowUI.GetVesselRows derives them (GetMissionView's display structure and
        // through line, GetCompositionRoots' composition), independently of the profile's
        // request, through the shared entry both call.
        internal static List<MissionVesselRow> TabVesselRows(RecordingTree tree,
            IReadOnlyDictionary<string, string> names, ICollection<string> partners)
        {
            MissionStructure structure = MissionStructureBuilder.BuildForDisplay(tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            return MissionVesselRowBuilder.BuildForMission(
                MissionCompositionBuilder.Build(structure), structure, view, names, partners);
        }

        // catches: the live profile path building no firing spans on a recorded flight (todo
        // MEASURED-ORBIT-COUNTS-STEADY-RCS-BURN). Lane RDK-1 pins the same counts from the
        // in-game build line of this fixture's mission.
        [Fact]
        public void RedockTransfer_LeavesTheBurnPointsOutOfItsMeasuredCoasts()
        {
            MissionProfile p = Load("bdock-redock-transfer-recorded", "78573ea3346d4deea0750c6db983ed67").Profile;
            output.WriteLine("measured=" + p.Measured + "/" + p.MeasureAttempts + " refused="
                + MissionProfileBuilder.FormatRefusals(p.MeasureRefusals) + " burnPoints=" + p.MeasureBurnPoints
                + " rows=" + p.Rows.Count + " lines=" + p.LineCount);
            Assert.Equal(1, p.MeasureAttempts);
            Assert.Equal(1, p.Measured);
            Assert.Equal(2, p.MeasureBurnPoints);
        }

        // One row's identity and every cell the tab draws from it, so a profile built from
        // rows with another resolver, name map or partner set reads as different.
        internal static string RowSignature(MissionVesselRow r, int depth, string parentId)
            => string.Join("|", new[]
            {
                r.OwnerHeadId, r.VesselName, r.IsPerson ? "person" : "vessel", r.IsPartner ? "partner" : "own",
                depth.ToString(CultureInfo.InvariantCulture), parentId ?? "-", r.StartEvent, r.EndEvent,
                r.EventPhrase, r.UndockedFromName, r.StartUT.ToString("R", CultureInfo.InvariantCulture),
                r.EndUT.ToString("R", CultureInfo.InvariantCulture),
                string.Join(",", MissionVesselRowBuilder.IntervalKeys(r).ToArray()),
                string.Join(",", r.Intervals.Select(iv => iv.CompositionLabel).ToArray()),
            });

        internal static List<string> TabRowSignatures(IEnumerable<MissionVesselRow> rows, int depth = 0, string parentId = null)
        {
            var list = new List<string>();
            foreach (MissionVesselRow r in rows)
            {
                list.Add(RowSignature(r, depth, parentId));
                list.AddRange(TabRowSignatures(r.Children, depth + 1, r.OwnerHeadId));
            }
            return list;
        }

        internal static List<string> LineSignatures(MissionProfile p)
            => MissionProfileLineBuilder.All(p.Lines)
                .Select(l => l.LineId == l.Row.OwnerHeadId && l.Name == l.Row.VesselName
                    ? RowSignature(l.Row, l.Depth, l.ParentLineId)
                    : "line " + l.LineId + " drifted from its row")
                .ToList();

        internal static string MissionNameOf(List<RecordingTree> trees, string treeId)
        {
            if (treeId == BdockFirstTree) return "Kerbal X";
            if (treeId == BdockDockingTree) return "Kerbal X #2";
            return trees.FirstOrDefault(t => t.Id == treeId)?.TreeName;
        }

        internal static string Row(MissionProfileRow r)
            => new string(' ', 2 * r.Depth) + r.Element + " | " + r.Time + " | " + r.Location + " | " + r.Duration
               + " | " + r.Spent + " | " + r.Left + " | " + r.Result;

        private void Dump(MissionProfile p)
        {
            foreach (MissionProfileRow r in p.Rows) output.WriteLine(Row(r) + "   [" + r.Hover + "]");
        }

        private Built Load(string fixture, string treeId)
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1);
            Built b = BuildLikeTheWindow(trees, treeId, id => MissionNameOf(trees, id));
            Dump(b.Profile);
            return b;
        }

        private static string[] Shape(MissionProfile p)
            => p.Rows.Where(r => r.Kind != MissionProfileRowKind.Summary && r.Kind != MissionProfileRowKind.SummaryFact)
                .Select(r => r.Depth.ToString(CultureInfo.InvariantCulture) + " " + r.Element).ToArray();

        private static MissionProfileRow RowOf(MissionProfile p, string element, int nth = 0)
            => p.Rows.Where(r => r.Element == element).Skip(nth).First();

        private static double EstimateOf(MissionProfileRow r)
        {
            Assert.True(r.SpentIsEstimate, r.Element + " has no estimate");
            return double.Parse(r.Spent.TrimStart('~').Replace(",", ""), CultureInfo.InvariantCulture);
        }

        private const string Deg = "\u00B0";

        private static void AssertNear(double expected, double actual, double tolerance)
            => Assert.InRange(actual, expected - tolerance, expected + tolerance);

        // Appendix A.2: Kerbal X (mun-landing-recorded), a Mun landing. The appendix's hand
        // estimates are matched within 2 %; times and durations come from the recorded engine
        // events and sections.
        [Fact]
        public void AppendixA2_MunLanding_ReadsTheWorkedProfile()
        {
            MissionProfile p = Load("mun-landing-recorded", MunLandingTree).Profile;
            Assert.Equal(new[]
            {
                "0 Kerbal X (Jebediah)",
                "1 Ascent", "2 Liftoff", "2 Stage separation (2 pieces)", "2 Stage separation (2 pieces)",
                "2 Stage separation (2 pieces)", "2 Atmosphere exit",
                "1 Circularization", "2 Circularization burn",
                "1 Kerbin orbit",
                "1 Transfer to Mun", "2 Transfer burn", "2 Correction", "2 Stage separation (1 piece)", "2 Correction",
                "2 Entered Mun SOI", "2 Capture burn",
                "1 Mun orbit",
                "1 Descent", "2 Deorbit burn", "2 Landing burn", "2 Touchdown",
                "1 On the surface", "2 End: Landed",
            }, Shape(p));
            MissionProfileRow header = RowOf(p, "Kerbal X (Jebediah)");
            Assert.Equal("UT 34.5", header.Time);
            Assert.Equal("Kerbin, Launch Pad", header.Location);
            Assert.Equal("Landed, Mun", header.Result);
            Assert.Equal("T+0:00:04", RowOf(p, "Ascent").Time);
            Assert.Equal("2m 52s", RowOf(p, "Ascent").Duration);
            Assert.Equal("to 70 km, Ap 80 km", RowOf(p, "Ascent").Result);
            Assert.Equal("84 x 76 km, 0.1" + Deg, RowOf(p, "Circularization").Result);
            Assert.Equal("26m 12s", RowOf(p, "Kerbin orbit").Duration);
            Assert.Equal("Kerbin -> Mun", RowOf(p, "Transfer to Mun").Location);
            Assert.Equal("5h 28m", RowOf(p, "Transfer to Mun").Duration);
            // The Mun orbit is measured from the flight path (4.8.1): it prints like a stored one.
            Assert.Equal("Mun orbit", RowOf(p, "Transfer to Mun").Result);
            AssertNear(736, EstimateOf(RowOf(p, "Circularization burn")), 15);
            AssertNear(856, EstimateOf(RowOf(p, "Transfer burn")), 17);
            AssertNear(120, EstimateOf(RowOf(p, "Correction")), 3);
            AssertNear(9, EstimateOf(RowOf(p, "Correction", 1)), 1);
            Assert.Equal("Ap 11,480 km, Pe 77 km", RowOf(p, "Transfer burn").Result);
            Assert.Equal("Ap 11,100 km, Pe -201 km", RowOf(p, "Correction").Result);
            Assert.Equal("-", RowOf(p, "Capture burn").Spent);
            Assert.False(RowOf(p, "Capture burn").IsInferred);
            Assert.Equal("140 x 140 km, 0.8" + Deg, RowOf(p, "Capture burn").Result);
            Assert.Contains("Orbit after (measured from the flight path): Ap 140 km, Pe 140 km", RowOf(p, "Capture burn").Hover);
            Assert.Equal("140 x 140 km, 0.8" + Deg, RowOf(p, "Mun orbit").Result);
            Assert.Contains("(measured from the flight path)", RowOf(p, "Mun orbit").Hover);
            Assert.Equal("3m 1s", RowOf(p, "Mun orbit").Duration);
            Assert.Equal("Ap 140 km, Pe -20 km", RowOf(p, "Deorbit burn").Result);
            Assert.Equal("51s", RowOf(p, "Landing burn").Duration);
            Assert.Equal("T+1d 0:24:11", RowOf(p, "Landing burn").Time);
            Assert.Equal("landed 3,854 m", RowOf(p, "Touchdown").Result);
            Assert.Equal("T+1d 0:25:08", RowOf(p, "Touchdown").Time);
            Assert.Equal("1m 54s", RowOf(p, "On the surface").Duration);
        }

        // Appendix A.1: CS Mun Science (cs-career-mun4): Mun orbit, two short EVAs, return,
        // recovery.
        [Fact]
        public void AppendixA1_MunScience_ReadsTheWorkedProfile()
        {
            MissionProfile p = Load("cs-career-mun4", MunScienceTree).Profile;
            Assert.Equal(new[]
            {
                "0 CS Mun Science (Jebediah)",
                "1 Ascent", "2 Liftoff", "2 Stage separation (2 pieces)", "2 Stage separation (1 piece)", "2 Atmosphere exit",
                "1 Circularization", "2 Circularization burn",
                "1 Kerbin orbit",
                "1 Transfer to Mun", "2 Transfer burn", "2 Correction", "2 Entered Mun SOI", "2 Capture burn",
                "1 Mun orbit", "2 EVA: Jebediah Kerman (1s), boarded", "2 Orbit change", "2 Orbit change",
                "2 EVA: Jebediah Kerman (1s), boarded",
                "1 Return to Kerbin", "2 Return burn", "2 Stage separation (1 piece)", "2 Left Mun SOI",
                "1 Reentry", "2 Atmosphere entry", "2 Parachutes deployed", "2 Touchdown", "2 Recovered",
            }, Shape(p));
            Assert.Equal("Recovered", RowOf(p, "CS Mun Science (Jebediah)").Result);
            Assert.Equal("3m 52s", RowOf(p, "Ascent").Duration);
            Assert.Equal("4m 1s", RowOf(p, "Kerbin orbit").Duration);
            Assert.Equal("83 x 77 km, 0.1" + Deg, RowOf(p, "Kerbin orbit").Result);
            Assert.Equal("Mun orbit", RowOf(p, "Transfer to Mun").Result);
            Assert.Equal("Ap 11,524 km, Pe 82 km", RowOf(p, "Transfer burn").Result);
            Assert.Equal("Mun encounter, Pe 229 km", RowOf(p, "Correction").Result);
            Assert.Equal("T+1d 1:03:27", RowOf(p, "Entered Mun SOI").Time);
            Assert.Equal("229 x 229 km, 1.0" + Deg, RowOf(p, "Capture burn").Result);
            Assert.Equal("2h 26m", RowOf(p, "Mun orbit").Duration);
            Assert.Equal("45 x 30 km, 1.0" + Deg, RowOf(p, "Mun orbit").Result);
            Assert.Equal("229 x 30 km, 1.0" + Deg, RowOf(p, "Orbit change").Result);
            Assert.Equal("escape, Pe 38 km", RowOf(p, "Return burn").Result);
            Assert.Equal("Mun -> Kerbin", RowOf(p, "Return to Kerbin").Location);
            Assert.Equal("Ap 10,820 km, Pe 27 km", RowOf(p, "Left Mun SOI").Result);
            Assert.Equal("direct entry", RowOf(p, "Reentry").Result);
            Assert.Equal("4m 30s", RowOf(p, "Reentry").Duration);
            Assert.Equal("Kerbin, Shores", RowOf(p, "Touchdown").Location);
            Assert.Equal("T+3d 0:22:02", RowOf(p, "Touchdown").Time);
            AssertNear(362, EstimateOf(RowOf(p, "Circularization burn")), 8);
            AssertNear(860, EstimateOf(RowOf(p, "Transfer burn")), 17);
            AssertNear(220, EstimateOf(RowOf(p, "Capture burn")), 5);
            AssertNear(64, EstimateOf(RowOf(p, "Orbit change")), 2);
            AssertNear(67, EstimateOf(RowOf(p, "Orbit change", 1)), 2);
            AssertNear(262, EstimateOf(RowOf(p, "Return burn")), 6);
            Assert.Contains(p.SummaryFacts, f => f.StartsWith("Crew of CS Mun Science: Jebediah Kerman (2 EVAs", StringComparison.Ordinal));
        }

        // catches: a cell or hover of the Profile that ignores the request's calendar (the Earth
        // calendar keeps the whole mission inside its first day).
        [Fact]
        public void EarthCalendar_ReachesTheTimesDurationsAndHovers()
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees("cs-career-mun4", -1);
            Built b = BuildLikeTheWindow(trees, MunScienceTree, id => MissionNameOf(trees, id));
            Assert.Equal("1d 2h", RowOf(b.Profile, "Transfer to Mun").Duration);
            Assert.Contains("1d 2h", RowOf(b.Profile, "Transfer to Mun").Hover);
            b.Request.Calendar = GameCalendar.StockEarth;
            MissionProfile earth = MissionProfileBuilder.BuildProfile(b.Request);
            Assert.Equal("T+18:22:02", RowOf(earth, "Touchdown").Time);
            Assert.Equal("8h 37m", RowOf(earth, "Transfer to Mun").Duration);
            Assert.Contains("8h 37m", RowOf(earth, "Transfer to Mun").Hover);
            Assert.Equal("18h 22m", RowOf(earth, "CS Mun Science (Jebediah)").Duration);
            Assert.Equal("18h 22m", RowOf(earth, "Summary").Duration);
        }

        // Appendix A.3: Kerbal X #2 (bdock-recorded, second tree): probe separation,
        // rendezvous, docking with the first mission's Kerbal X, undock.
        [Fact]
        public void AppendixA3_Bdock_ReadsTheWorkedProfile()
        {
            MissionProfile p = Load("bdock-recorded", BdockDockingTree).Profile;
            Assert.Equal(new[]
            {
                "0 Kerbal X (Bill, Bob, Valentina)",
                "1 Ascent", "2 Liftoff", "2 Stage separation (2 pieces)", "2 Stage separation (2 pieces)",
                "2 Stage separation (2 pieces)", "2 Atmosphere exit",
                "1 Circularization", "2 Circularization burn",
                "1 Kerbin orbit", "2 Separated: Kerbal X Probe",
                "3 Kerbal X Probe", "4 Kerbin orbit", "5 End: Orbiting Kerbin",
                "1 Rendezvous with Kerbal X (mission 'Kerbal X')", "2 Phasing burn", "2 Approach burns (3)",
                "1 Docked to Kerbal X (mission 'Kerbal X')", "2 Undocked: Kerbal X (mission 'Kerbal X')",
                "1 Kerbin orbit", "2 End: Orbiting Kerbin",
            }, Shape(p));
            Assert.Equal("95 x 84 km, 0.1" + Deg, RowOf(p, "Circularization").Result);
            Assert.Equal("1h 57m", RowOf(p, "Kerbin orbit").Duration);
            Assert.Equal("2h 17m", RowOf(p, "Kerbal X Probe").Duration);
            Assert.Equal("Orbiting Kerbin", RowOf(p, "Kerbal X Probe").Result);
            Assert.Equal("T+2:02:32", RowOf(p, "Rendezvous with Kerbal X (mission 'Kerbal X')").Time);
            Assert.Equal("20s", RowOf(p, "Approach burns (3)").Duration);
            Assert.Equal("117 x 85 km, 0.1" + Deg, RowOf(p, "Phasing burn").Result);
            AssertNear(592, EstimateOf(RowOf(p, "Circularization burn")), 12);
            AssertNear(18, EstimateOf(RowOf(p, "Phasing burn")), 2);
            // The label says it: no "own ship absorbed" words (owner, 2026-12-29).
            Assert.Equal("", RowOf(p, "Docked to Kerbal X (mission 'Kerbal X')").Result);
        }

        // catches: a value the removed result column showed that its row's hover does not say
        // (owner report 2026-12-21; the column's text is still MissionProfileRow.Result).
        [Theory]
        [InlineData("mun-landing-recorded", MunLandingTree)]
        [InlineData("cs-career-mun4", MunScienceTree)]
        [InlineData("bdock-recorded", BdockDockingTree)]
        [InlineData("bdock-recorded", BdockFirstTree)]
        public void EveryResult_IsSaidByItsRowsHover(string fixture, string treeId)
        {
            MissionProfile p = Load(fixture, treeId).Profile;
            Assert.True(p.Rows.Count(r => !string.IsNullOrEmpty(r.Result)) > 5);
            Assert.All(p.Rows, r => Assert.True(MissingFromHover(r).Length == 0,
                r.Element + ": hover lacks '" + string.Join(" ", MissingFromHover(r)) + "' of '" + r.Result + "': " + r.Hover));
        }

        // The numbers and words of a row's result its hover does not carry.
        internal static string[] MissingFromHover(MissionProfileRow r)
        {
            char[] cut = { ' ', '(', ')' };
            Func<string, string[]> words = t => (t ?? "").Split(cut, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.TrimEnd(',', '.', ';', ':').ToLowerInvariant()).ToArray();
            var said = new HashSet<string>(words(r.Hover), StringComparer.Ordinal);
            return words(r.Result).Where(w => w != "x" && w != ProfileLabels.Missing && !said.Contains(w)).ToArray();
        }

        // The four kinds the owner's question named, read as sentences.
        [Fact]
        public void Hovers_CarryTheNumbersTheResultColumnShowed()
        {
            MissionProfile landing = Load("mun-landing-recorded", MunLandingTree).Profile;
            Assert.Contains("140 x 140 km, 0.8" + Deg, RowOf(landing, "Mun orbit").Hover);
            Assert.EndsWith("Entered Mun SOI: Pe 140 km.", RowOf(landing, "Entered Mun SOI").Hover);
            Assert.EndsWith("Touchdown: landed 3,854 m.", RowOf(landing, "Touchdown").Hover);
            Assert.Contains("into Mun orbit", RowOf(landing, "Transfer to Mun").Hover);
            Assert.Contains("to 70 km, Ap 80 km", RowOf(landing, "Ascent").Hover);
            MissionProfile science = Load("cs-career-mun4", MunScienceTree).Profile;
            Assert.Contains("Orbit after: Ap 11,524 km, Pe 82 km", RowOf(science, "Transfer burn").Hover);
            Assert.EndsWith("; Mun encounter, Pe 229 km.", RowOf(science, "Correction").Hover);
            Assert.EndsWith("; ends Recovered. Aboard: pod x1, crew x1.", RowOf(science, "CS Mun Science (Jebediah)").Hover);
            Assert.Contains("direct entry", RowOf(science, "Reentry").Hover);
            MissionProfile docking = Load("bdock-recorded", BdockDockingTree).Profile;
            string docked = RowOf(docking, "Docked to Kerbal X (mission 'Kerbal X')").Hover;
            Assert.Contains("Docked to Kerbal X (mission 'Kerbal X')", docked);
            Assert.DoesNotContain(docking.Rows, r => r.Hover != null
                && (r.Hover.Contains("absorbed") || r.Hover.Contains("own ship")));
        }

        // catches: the Profile's vessel lines drifting from the Missions tab's vessel rows on
        // the appendix fixtures (section 5's agreement, pinned by row identity).
        [Theory]
        [InlineData("mun-landing-recorded", MunLandingTree)]
        [InlineData("bdock-recorded", BdockDockingTree)]
        [InlineData("bdock-recorded", BdockFirstTree)]
        [InlineData("cs-career-mun4", MunScienceTree)]
        public void LineSet_EqualsTheTabsVesselRowSet(string fixture, string treeId)
        {
            Built b = Load(fixture, treeId);
            Assert.Equal(TabRowSignatures(b.TabRows), LineSignatures(b.Profile));
        }

        // catches: the tab and the Profile building their vessel rows two ways, which the
        // fixture equality above cannot see once both drift together: both row builders must
        // go through the one shared entry and neither may call the raw Build.
        [Theory]
        [InlineData("UI", "MissionsWindowUI.ViewData.cs", "private List<MissionVesselRow> GetVesselRows(")]
        [InlineData("Missions", "MissionProfileBuilder.cs", "internal static List<MissionVesselRow> BuildVesselRows(")]
        public void VesselRowBuilders_CallTheSharedEntryOnly(string folder, string file, string declaration)
        {
            string body = MethodBody(folder, file, declaration);
            Assert.Contains("MissionVesselRowBuilder.BuildForMission(", body);
            Assert.DoesNotContain("MissionVesselRowBuilder.Build(", body);
        }

        internal static string MethodBody(string folder, string file, string declaration)
        {
            string repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string raw = System.IO.File.ReadAllText(System.IO.Path.Combine(
                repoRoot, "Source", "Parsek", folder, file)).Replace("\r\n", "\n");
            string prepared = SourceScanText.StripCommentsAndMaskLiterals(raw);
            int at = prepared.IndexOf(declaration, StringComparison.Ordinal);
            Assert.True(at >= 0, file + " no longer declares " + declaration);
            Assert.Equal(at, prepared.LastIndexOf(declaration, StringComparison.Ordinal));
            return SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', at));
        }

        // catches: the second mission's dock onto the first mission's Kerbal X missing from the
        // first mission's Profile, expanded into the partner's phases, or drawn inside a phase
        // although the first mission's recording had stopped two hours before (design 3.2).
        [Fact]
        public void OtherMissionDock_Bdock_NamedAfterTheLineEnd_NotExpanded()
        {
            Built b = Load("bdock-recorded", BdockFirstTree);
            MissionProfile p = b.Profile;
            List<MissionProfileRow> others = p.Rows.Where(r => r.IsOtherMission).ToList();
            Assert.Equal(new[]
            {
                "Docked: Kerbal X (mission 'Kerbal X #2')",
                "Undocked: Kerbal X (mission 'Kerbal X #2')",
            }, others.Select(r => r.Element).ToArray());
            Assert.Equal(2, p.OtherMissionEvents);
            MissionProfileRow header = RowOf(p, "Kerbal X (Bill, Bob, Valentina)");
            // Both sit after the Kerbal X line's own End row, at its depth and under its parent,
            // and nothing follows them (no caret, no partner line or phases).
            int end = p.Rows.FindLastIndex(r => r.LineId == header.LineId && r.EventKind == ProfileEventKind.End);
            Assert.Equal(end + 1, p.Rows.IndexOf(others[0]));
            Assert.Equal(end + 2, p.Rows.IndexOf(others[1]));
            Assert.Equal(p.Rows.Count - 1, p.Rows.IndexOf(others[1]));
            foreach (MissionProfileRow r in others)
            {
                Assert.True(r.IsAfterLineEnd);
                Assert.False(r.HasCaret);
                Assert.Equal(header.LineId, r.LineId);
                Assert.Equal(p.Rows[end].Depth, r.Depth);
                Assert.Equal(p.Rows[end].ParentKey, r.ParentKey);
                Assert.Equal("not recorded here", r.Result);
                Assert.True(r.UT > b.Profile.Lines.First(l => l.LineId == header.LineId).Plan.EndUT);
            }
            Assert.Equal(ProfileEventKind.Docking, others[0].EventKind);
            Assert.Equal(ProfileEventKind.Undocking, others[1].EventKind);
            Assert.Equal("T+2:28:43", others[0].Time);
            Assert.Equal("Docked: Kerbal X (mission 'Kerbal X #2'): docked by another mission after this "
                + "recording ended; not recorded here.", others[0].Hover);
            Assert.Equal("Undocked: Kerbal X (mission 'Kerbal X #2'): undocked by another mission after this "
                + "recording ended; not recorded here.", others[1].Hover);

            // The second mission records the dock itself: it gets no other-mission row, and
            // without the committed trees the first mission gets none either.
            Assert.DoesNotContain(Load("bdock-recorded", BdockDockingTree).Profile.Rows, r => r.IsOtherMission);
            b.Request.CommittedTrees = null;
            MissionProfile none = MissionProfileBuilder.BuildProfile(b.Request);
            Assert.DoesNotContain(none.Rows, r => r.IsOtherMission);
            Assert.Equal(p.Rows.Count - 2, none.Rows.Count);
        }

        // catches: the vessel header hover losing the line's final composition, or reading it
        // from another row than the Missions tab's vessel-row tooltip does (design 2.4).
        [Theory]
        [InlineData("bdock-recorded", BdockFirstTree, "Kerbal X (Bill, Bob, Valentina)", "pod x1, crew x3")]
        [InlineData("bdock-recorded", BdockFirstTree, "Kerbal X Probe", "probe x1")]
        [InlineData("mun-landing-recorded", MunLandingTree, "Kerbal X (Jebediah)", "pod x1, crew x1")]
        public void LineHover_CarriesTheFinalComposition(string fixture, string treeId, string element, string aboard)
        {
            Built b = Load(fixture, treeId);
            MissionProfileRow header = RowOf(b.Profile, element);
            Assert.EndsWith(". Aboard: " + aboard + ".", header.Hover, StringComparison.Ordinal);
            MissionVesselRow tabRow = AllRows(b.TabRows).Single(r => r.OwnerHeadId == header.LineId);
            Assert.Equal(aboard, tabRow.Intervals[tabRow.Intervals.Count - 1].CompositionLabel);
        }

        // catches: the Re-Fly bridge missing: the superseded attempt (TIP) replaced by the
        // fork, a "Flown again from here" event at the fork's start, and the fork's own row
        // drawn inside the line it continues.
        [Fact]
        public void Refly_BridgesHeadToTheForkWithAReflownEvent()
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees("refly-split-crewed-merged", -1);
            ConfigNode scen = ScenarioNode("refly-split-crewed-merged");
            List<RecordingSupersedeRelation> rels = LoadSupersedes(scen);
            Built b = BuildLikeTheWindow(trees, trees[0].Id, id => MissionNameOf(trees, id), null,
                EffectiveIds(trees, rels), rels);
            Dump(b.Profile);
            MissionProfileLine root = b.Profile.Lines.First(l => l.IsDrawn);
            Assert.True(root.Reflown);
            Assert.Contains(root.Pieces, r => r.RecordingId == "rec_92498045bde0451ebb7a7a1038a0d06c");
            Assert.DoesNotContain(root.Pieces, r => r.RecordingId == "2e31fb1e46d34f8b92aacb9cff38507d");
            MissionProfileRow reflown = b.Profile.Rows.Single(r => r.EventKind == ProfileEventKind.Reflown);
            Assert.True(reflown.IsReflown);
            Assert.StartsWith("Flown again from here (Re-Fly at T+0:01:28)", reflown.Hover, StringComparison.Ordinal);
            Assert.Equal(1, b.Profile.Reflown);
            Assert.Contains(b.Profile.Rows, r => r.Element == "Circularization burn");
            // Without the effective set (the raw tree, as during a session) the first attempt shows.
            Built raw = BuildLikeTheWindow(trees, trees[0].Id, id => MissionNameOf(trees, id));
            Assert.DoesNotContain(raw.Profile.Rows, r => r.EventKind == ProfileEventKind.Reflown);
        }

        // catches: the include set ignored by the Profile: an excluded interval clips the
        // phases over it, drops its events, and marks the rows (non-cascading: the child
        // line is untouched).
        [Fact]
        public void ExcludedInterval_ClipsTheLineButNotItsChild()
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees("bdock-recorded", 2);
            Built first = BuildLikeTheWindow(trees, BdockDockingTree, id => MissionNameOf(trees, id));
            MissionVesselRow root = first.TabRows.First(r => !r.IsPartner);
            var mission = new Mission("m-x", BdockDockingTree, "Kerbal X #2");
            mission.ExcludedIntervalKeys.Add(root.Intervals[0].HeadLegId);
            Built b = BuildLikeTheWindow(trees, BdockDockingTree, id => MissionNameOf(trees, id), mission);
            Dump(b.Profile);
            MissionProfileLine line = b.Profile.Lines.First(l => l.LineId == root.OwnerHeadId);
            Assert.Single(line.ExcludedSpans);
            Assert.DoesNotContain(b.Profile.Rows, r => r.Element == "Ascent");
            Assert.True(b.Profile.Rows.First(r => r.Kind == MissionProfileRowKind.Line).IsClipped);
            Assert.Contains(b.Profile.Rows, r => r.Element == "Kerbal X Probe");
            Assert.True(b.Profile.ClippedByInclude > 0);
        }

        // catches: collapse keys that move across a rebuild of the same data, duplicate keys,
        // a Location cell that repeats its label, a row with no hover, or a broken tree.
        [Theory]
        [InlineData("mun-landing-recorded", MunLandingTree)]
        [InlineData("bdock-recorded", BdockDockingTree)]
        [InlineData("cs-career-mun4", MunScienceTree)]
        public void Rows_StableKeysLocationsHoversAndTree(string fixture, string treeId)
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1);
            MissionProfile a = BuildLikeTheWindow(trees, treeId, id => MissionNameOf(trees, id)).Profile;
            MissionProfile b = BuildLikeTheWindow(trees, treeId, id => MissionNameOf(trees, id)).Profile;
            Assert.Equal(a.Rows.Select(r => r.Key), b.Rows.Select(r => r.Key));
            Assert.Equal(a.Rows.Count, a.Rows.Select(r => r.Key).Distinct().Count());
            var keys = new HashSet<string>(a.Rows.Select(r => r.Key));
            foreach (MissionProfileRow r in a.Rows)
            {
                Assert.False(string.IsNullOrEmpty(r.Hover), r.Element + " has no hover");
                if (!string.IsNullOrEmpty(r.Location)) Assert.NotEqual(r.Element, r.Location);
                if (r.ParentKey != null) Assert.Contains(r.ParentKey, keys);
            }
            Assert.Equal(MissionProfileRowKind.Summary, a.Rows[0].Kind);
            Assert.Equal("Parsek - Profile: " + MissionNameOf(trees, treeId), a.Title);
            Assert.All(a.Rows, r => Assert.DoesNotContain("\u2014", r.Element + r.Hover));
        }

        // ------------------------------------------------------------------ sweep helpers

        internal static string FixtureRoot()
            => System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "harness", "fixtures", "saves"));

        internal static ConfigNode ScenarioNode(string fixture) => FixtureCorpus.HarnessScenarioNode(fixture);

        internal static List<Mission> LoadMissions(ConfigNode scenario)
        {
            var list = new List<Mission>();
            if (scenario == null) return list;
            foreach (ConfigNode m in scenario.GetNodes("MISSION")) list.Add(Mission.Load(m));
            return list;
        }

        internal static List<RecordingSupersedeRelation> LoadSupersedes(ConfigNode scenario)
        {
            var list = new List<RecordingSupersedeRelation>();
            ConfigNode node = scenario?.GetNode("RECORDING_SUPERSEDES");
            if (node == null) return list;
            foreach (ConfigNode e in node.GetNodes("ENTRY"))
                list.Add(new RecordingSupersedeRelation
                {
                    RelationId = e.GetValue("relationId"),
                    OldRecordingId = e.GetValue("oldRecordingId"),
                    NewRecordingId = e.GetValue("newRecordingId"),
                });
            return list;
        }

        // The effective set the UI would pass: every recording minus the superseded ones.
        internal static HashSet<string> EffectiveIds(List<RecordingTree> trees, List<RecordingSupersedeRelation> rels)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (RecordingTree t in trees) foreach (string id in t.Recordings.Keys) ids.Add(id);
            foreach (RecordingSupersedeRelation r in rels) ids.Remove(r.OldRecordingId);
            return ids;
        }

        internal static IEnumerable<MissionVesselRow> AllRows(IEnumerable<MissionVesselRow> rows)
        {
            foreach (MissionVesselRow r in rows)
            {
                yield return r;
                foreach (MissionVesselRow c in AllRows(r.Children)) yield return c;
            }
        }

        private const string RoverRelayTree = "88c012a6eed94bf09ff73397a4a31410";

        // catches (S11-G2): rover C's drive off the runway up to B with no row at all, its drive
        // up to A with no Drive row, and the second each undock lifted the wheels (0.01 to 0.06 m)
        // read as a Flight with a Liftoff and a Touchdown. A, let go at the second undock, was
        // read as 7 s of flight though not one sample of it is in the air.
        [Fact]
        public void RoverRelay_ReadsItsDrives_AndNoFlight()
        {
            MissionProfile p = Load("rover-relay-c-recorded", RoverRelayTree).Profile;
            Assert.Equal(new[]
            {
                "0 C",
                "1 On the surface", "2 Drive",
                "1 Docked to B (mission 'B')", "2 Undocked: B (mission 'B')",
                "1 On the surface", "2 Drive",
                "1 Docked: A (mission 'A') aboard", "2 Undocked: A",
                "3 A", "4 On the surface", "5 End: Landed",
                "1 On the surface", "2 End: Landed",
            }, Shape(p));
            Assert.Equal("T+0:00:00", RowOf(p, "Drive").Time);
            Assert.Equal("44s", RowOf(p, "Drive").Duration);
            Assert.Equal("882 m driven", RowOf(p, "Drive").Result);
            Assert.Equal("T+0:01:49", RowOf(p, "Drive", 1).Time);
            Assert.Equal("53s", RowOf(p, "Drive", 1).Duration);
            Assert.Equal("723 m driven", RowOf(p, "Drive", 1).Result);
            // The drive after the second undock is under the 30 s a Drive row needs.
            Assert.Equal("40s", RowOf(p, "On the surface", 3).Duration);
            Assert.DoesNotContain(p.SummaryFacts, f => f.StartsWith("Landings", StringComparison.Ordinal));
        }

        // catches (S11-G2): a rover that only drives off the runway, with an empty profile.
        [Theory]
        [InlineData("c4c72bdf589f4e77ae76b92acca18ff2", "A")]
        [InlineData("6c0c38a787af4edea8ed915103edeb79", "B")]
        public void RoverThatOnlyDrives_ShowsItsDrive(string treeId, string name)
        {
            MissionProfile p = Load("rover-relay-c-recorded", treeId).Profile;
            Assert.Equal(new[] { "0 " + name, "1 On the surface", "2 Drive" }, Shape(p).Take(3).ToArray());
            Assert.Equal("42s", RowOf(p, "Drive").Duration);
        }

        // catches (S11-G3): a vessel's Spent total over the parts it could read only. The three
        // flights below were recorded before the delta-v readings for most of their way: 369, 973
        // and 500 m/s stood for a trip to Ike, to Gilly and to Laythe. A flight read from its
        // start on keeps its total.
        [Theory]
        [InlineData("duna-ike-recorded", "311d98e3", "-", "728")]
        [InlineData("eve-gilly-recorded", "75a6ab25", "-", "93")]
        [InlineData("jool-laythe-recorded", "ddcc6d00", "-", "4,492")]
        [InlineData("mun-landing-recorded-v4", "5d4a191c", "5,092", "1,562")]
        [InlineData("minmus-duna-recorded", "7ae45eb7", "859", "1,560")]
        public void VesselTotal_IsADash_WhenABurnOfTheLineHasNoRecordedSpent(string fixture, string line,
            string spent, string left)
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                .GroupBy(t => t.Id).Select(g => g.First()).ToList();
            RecordingTree tree = trees.Single(t => t.Recordings.Keys.Any(k => k.StartsWith(line, StringComparison.Ordinal)));
            MissionProfile p = BuildLikeTheWindow(trees, tree.Id, id => MissionNameOf(trees, id)).Profile;
            MissionProfileRow header = p.Rows.Single(r => r.Kind == MissionProfileRowKind.Line
                && r.LineId.StartsWith(line, StringComparison.Ordinal));
            output.WriteLine(Row(header));
            Assert.Equal(spent, header.Spent);
            Assert.Equal(spent != "-", header.HasSpent);
            Assert.Equal(left, header.Left);
            // The rows under it: a phase with an unread burn is a dash too, a coast is empty.
            bool unread = p.Rows.Any(r => r.LineId == header.LineId && r.Kind == MissionProfileRowKind.Phase && r.Spent == "-");
            Assert.Equal(spent == "-", unread);
        }

        internal static List<string> FixturesWithTrees() => new List<string>(FixtureCorpus.FixturesWithTrees());

        // catches: a crash, a broken tiling, or a line set that drifted from the Missions tab's
        // vessel rows, on any committed fixture (section 11.2 sweep; counts report-only).
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void EveryCommittedFixture_BuildsWithoutThrow_TilesAndMatchesTheTabRows(int half)
        {
            int fixtures = 0, missions = 0, unclassified = 0, inferred = 0, burns = 0, estimated = 0;
            int quietParts = 0, lonePhases = 0;
            var problems = new List<string>();
            foreach (string fixture in FixturesWithTrees().Where((_, n) => n % 2 == half))
            {
                // A save can hold the same tree twice (committed and the active copy): one each.
                List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                    .GroupBy(t => t.Id).Select(g => g.First()).ToList();
                if (trees.Count == 0) continue;
                fixtures++;
                ConfigNode scen = ScenarioNode(fixture);
                List<Mission> ms = LoadMissions(scen);
                List<RecordingSupersedeRelation> rels = LoadSupersedes(scen);
                HashSet<string> effective = rels.Count > 0 ? EffectiveIds(trees, rels) : null;
                foreach (RecordingTree tree in trees)
                {
                    Mission mission = ms.FirstOrDefault(m => m.TreeId == tree.Id)
                        ?? new Mission("m-" + tree.Id, tree.Id, tree.TreeName);
                    Built b;
                    try
                    {
                        b = BuildLikeTheWindow(trees, tree.Id, id => trees.FirstOrDefault(t => t.Id == id)?.TreeName,
                            mission, effective, rels);
                    }
                    catch (Exception ex)
                    {
                        problems.Add(fixture + "/" + tree.Id + ": threw " + ex.GetType().Name + " " + ex.Message);
                        continue;
                    }
                    missions++;
                    // A caret exactly where rows hang under it (a childless caret folds nothing).
                    var parentKeys = new HashSet<string>(b.Profile.Rows.Where(r => r.ParentKey != null)
                        .Select(r => r.ParentKey), StringComparer.Ordinal);
                    foreach (MissionProfileRow r in b.Profile.Rows)
                        if (r.HasCaret != parentKeys.Contains(r.Key ?? ""))
                            problems.Add(fixture + "/" + tree.Id + ": row '" + r.Element + "' hasCaret="
                                + r.HasCaret + " with " + (r.HasCaret ? "no" : "some") + " children");
                    if (!TabRowSignatures(b.TabRows).SequenceEqual(LineSignatures(b.Profile)))
                        problems.Add(fixture + "/" + tree.Id + ": line set differs from the tab rows");
                    foreach (MissionProfileLine l in MissionProfileLineBuilder.All(b.Profile.Lines))
                    {
                        if (l.Plan == null) continue;
                        if (l.ExcludedSpans.Count == 0 && !MissionPhaseAnalyzer.PhasesTile(l.Plan, out string why))
                            problems.Add(fixture + "/" + l.LineId + ": " + why);
                        // The phases reach both ends of the line (a child line's first half
                        // second before its first section included). A longer lead is flown time no
                        // section carries and stays outside them.
                        double lead = l.Plan.Phases.Count > 0 ? l.Plan.Phases[0].StartUT - l.Plan.StartUT : 0.0;
                        if (l.ExcludedSpans.Count == 0 && l.Plan.Phases.Count > 0
                            && (Math.Abs(lead) > 1e-6 && lead <= MissionPhaseAnalyzer.LineStartGapMaxSeconds
                                || Math.Abs(l.Plan.Phases[l.Plan.Phases.Count - 1].EndUT - l.Plan.EndUT) > 1e-6))
                            problems.Add(fixture + "/" + l.LineId + string.Format(CultureInfo.InvariantCulture,
                                ": phases span {0:F2}..{1:F2}, line {2:F2}..{3:F2}", l.Plan.Phases[0].StartUT,
                                l.Plan.Phases[l.Plan.Phases.Count - 1].EndUT, l.Plan.StartUT, l.Plan.EndUT));
                    }
                    // Rules R1 / R3 (design section 3): a quiet placed part draws no row of its
                    // own line, and a kerbal line's lone bare EVA phase draws no phase row.
                    var placedParts = new HashSet<string>(MissionProfileLineBuilder.All(b.Profile.Lines)
                        .SelectMany(pl => pl.Anchors)
                        .Where(a => a.Kind == ProfileEventKind.PartPlaced && !string.IsNullOrEmpty(a.Ref))
                        .Select(a => a.Ref), StringComparer.Ordinal);
                    foreach (MissionProfileLine l in MissionProfileLineBuilder.All(b.Profile.Lines))
                    {
                        if (!l.IsDrawn || l.Plan == null) continue;
                        if (placedParts.Contains(l.LineId ?? "") && MissionProfileBuilder.IsQuietPlacedPart(l))
                        {
                            quietParts++;
                            if (b.Profile.Rows.Any(r => r.LineId == l.LineId))
                                problems.Add(fixture + "/" + l.LineId + ": a quiet placed part drew rows of its own line");
                        }
                        if (MissionProfileBuilder.LoneGenericEvaPhase(l) != null)
                        {
                            lonePhases++;
                            if (b.Profile.Rows.Any(r => r.LineId == l.LineId && r.Kind == MissionProfileRowKind.Phase))
                                problems.Add(fixture + "/" + l.LineId + ": a lone EVA phase drew a phase row");
                        }
                    }
                    // Rule R4 (todo PROFILE-EVA-ONE-ROW): no row repeats its parent at the same
                    // instant, and no kerbal header has one phase row that is the whole line.
                    var byKey = new Dictionary<string, MissionProfileRow>(StringComparer.Ordinal);
                    foreach (MissionProfileRow r in b.Profile.Rows)
                        if (r.Key != null && !byKey.ContainsKey(r.Key)) byKey[r.Key] = r;
                    var persons = new HashSet<string>(MissionProfileLineBuilder.All(b.Profile.Lines)
                        .Where(pl => pl.IsPerson).Select(pl => pl.LineId ?? ""), StringComparer.Ordinal);
                    foreach (MissionProfileRow r in b.Profile.Rows)
                    {
                        if (r.ParentKey == null || !byKey.TryGetValue(r.ParentKey, out MissionProfileRow parent)) continue;
                        if (Math.Abs(parent.UT - r.UT) < 1e-6 && string.Equals(parent.Element, r.Element, StringComparison.Ordinal))
                            problems.Add(fixture + "/" + tree.Id + ": row '" + r.Element + "' repeats its parent at the same instant");
                    }
                    foreach (MissionProfileRow h in b.Profile.Rows)
                    {
                        if (h.Kind != MissionProfileRowKind.Line || !persons.Contains(h.LineId ?? "")) continue;
                        List<MissionProfileRow> phases = b.Profile.Rows
                            .Where(r => r.ParentKey == h.Key && r.Kind == MissionProfileRowKind.Phase).ToList();
                        if (phases.Count == 1 && Math.Abs(phases[0].UT - h.UT) < 1e-6 && phases[0].Duration == h.Duration
                            && phases[0].PhaseKind != ProfilePhaseKind.JetpackFlight)
                            problems.Add(fixture + "/" + h.LineId + ": kerbal header '" + h.Element
                                + "' has one phase row that is the whole line ('" + phases[0].Element + "')");
                        if (b.Profile.Rows.Any(r => r.EventKind == ProfileEventKind.Eva
                            && string.Equals(r.Element, h.Element, StringComparison.Ordinal)))
                            problems.Add(fixture + "/" + h.LineId + ": EVA event row drawn beside its kerbal header '" + h.Element + "'");
                    }
                    foreach (MissionProfileLine l in MissionProfileLineBuilder.All(b.Profile.Lines))
                        if (l.Plan != null)
                            foreach (ProfilePhase ph in l.Plan.Phases)
                                if (ph.Kind == ProfilePhaseKind.Unclassified)
                                    output.WriteLine("unclassified " + fixture + "/" + l.LineId + " '" + l.Name + "' "
                                        + ph.StartUT.ToString("F1", CultureInfo.InvariantCulture) + ": " + ph.UnclassifiedReason);
                    unclassified += b.Profile.Unclassified;
                    inferred += b.Profile.Inferred;
                    burns += b.Profile.Burns;
                    estimated += b.Profile.DvEstimated;
                }
            }
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "fixtures={0} missions={1} burns={2} dvEstimated={3} inferred={4} unclassified={5} quietParts={6} lonePhases={7}",
                fixtures, missions, burns, estimated, inferred, unclassified, quietParts, lonePhases));
            foreach (string p in problems) output.WriteLine(p);
            // quietParts is 0 today: no committed fixture has a quiet placed part, so that rule is
            // proven by MissionProfileBuilderTests.PlacedGroundPart_QuietPart_IsOneEventRow only.
            Assert.True(fixtures >= 25 && missions >= fixtures && burns > 0 && lonePhases > 0,
                "the sweep must reach the committed fixtures and every rule it checks");
            Assert.Empty(problems);
        }
    }
}
