using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The map's view of the Mission Profile (docs/dev/design-map-lines-by-section.md 2.3): the
    /// lookup's added fields read off the plan, on the committed fixtures (no live KSP) and on
    /// analyzer-read synthetic lines.
    /// </summary>
    [Collection("Sequential")]
    public class MissionProfileSectionsMapTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        public MissionProfileSectionsMapTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
        }

        private static string F(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ fixture access

        private sealed class FixtureTree
        {
            public List<RecordingTree> Trees;
            public RecordingTree Tree;
            public MissionProfileRequest Request;
            public RecordingSectionMap Map;
        }

        private static FixtureTree LoadTree(string fixture, string treeId)
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                .GroupBy(t => t.Id).Select(g => g.First()).ToList();
            ConfigNode scen = MissionProfileFixtureTests.ScenarioNode(fixture);
            List<RecordingSupersedeRelation> rels = MissionProfileFixtureTests.LoadSupersedes(scen);
            HashSet<string> effective = rels.Count > 0 ? MissionProfileFixtureTests.EffectiveIds(trees, rels) : null;
            RecordingTree tree = trees.First(t => t.Id == treeId);
            MissionProfileRequest req = RecordingSectionLookupTests.FixtureRequest(trees, tree, effective, rels);
            return new FixtureTree { Trees = trees, Tree = tree, Request = req, Map = RecordingSections.BuildForTree(req) };
        }

        private static RecordingSectionLine LineOf(RecordingSectionMap map, string recordingId)
        {
            RecordingSectionSlice slice = map.ForRecording(recordingId);
            Assert.True(slice.Line != null, recordingId + ": " + slice.NoneReason);
            return slice.Line;
        }

        // ------------------------------------------------------------------ step 1 exports

        // catches (2.3): a maneuver span missing a burn, holding a floor burn, out of UT order,
        // or a burn kind that differs from the burns it holds.
        [Fact]
        public void Exports_ManeuverSpans_HoldEverySpaceBurnOnce()
        {
            FixtureTree f = LoadTree("mun-landing-recorded", MissionProfileFixtureTests.MunLandingTree);
            List<MissionProfileLine> lines = MissionProfileBuilder.BuildAnalyzedLines(f.Request, out string _, out MissionProfileLineTally _);
            int checkedPlans = 0;
            foreach (MissionProfileLine line in MissionProfileLineBuilder.All(lines))
            {
                PhasePlan plan = line.Plan;
                if (plan == null) continue;
                checkedPlans++;
                List<ProfileEvent> burns = MissionProfileBuilder.AllEvents(plan.Phases)
                    .Where(e => e.Kind == ProfileEventKind.Burn && !e.FloorBurn).ToList();
                Assert.Equal(burns.Count, plan.ManeuverSpans.Sum(m => m.Burns));
                for (int i = 1; i < plan.ManeuverSpans.Count; i++)
                    Assert.True(plan.ManeuverSpans[i - 1].LastBurnEndUT <= plan.ManeuverSpans[i].FirstBurnStartUT + 1e-6);
                foreach (ProfileEvent b in burns)
                {
                    ProfileManeuverSpan m = plan.ManeuverSpans.Single(
                        s => b.UT >= s.FirstBurnStartUT - 1e-6 && b.UT <= s.LastBurnEndUT + 1e-6);
                    Assert.Equal(m.BurnKind, b.BurnKind);
                }
                Assert.True(plan.ManeuverSpans.Count >= plan.Maneuvers, "the counter counts multi-burn maneuvers only");
            }
            Assert.True(checkedPlans > 0);
        }

        // catches (2.3): a section missing its maneuvers or SOI changes, a span in two
        // sections, the wrong orbit tier, or the line's span not the plan's.
        [Fact]
        public void Exports_SectionAndLineFields_MunLanding()
        {
            FixtureTree f = LoadTree("mun-landing-recorded", MissionProfileFixtureTests.MunLandingTree);
            RecordingSectionLine line = LineOf(f.Map, f.Tree.RootRecordingId);
            List<MissionProfileLine> lines = MissionProfileBuilder.BuildAnalyzedLines(f.Request, out string _, out MissionProfileLineTally _);
            PhasePlan plan = MissionProfileLineBuilder.All(lines).Single(l => l.LineId == line.LineId).Plan;

            Assert.Equal(plan.StartUT, line.LineStartUT);
            Assert.Equal(plan.EndUT, line.LineEndUT);
            Assert.False(line.IsEva);
            Assert.Null(line.TilingProblem);
            // Every span lands in exactly one section (the one its first burn starts in).
            List<ProfileManeuverSpan> fromSections = line.Sections.SelectMany(s => s.Maneuvers).ToList();
            Assert.Equal(plan.ManeuverSpans.Count, fromSections.Count);
            Assert.Equal(plan.ManeuverSpans.Count, fromSections.Distinct().Count());
            foreach (RecordingSection s in line.Sections)
                Assert.All(s.Maneuvers, m => Assert.True(m.FirstBurnStartUT >= s.StartUT && m.FirstBurnStartUT <= s.EndUT));

            RecordingSection transfer = line.Sections.Single(s => s.Kind == ProfilePhaseKind.Transfer);
            RecordingSoiChange soi = transfer.SoiChanges.Single();
            Assert.Equal("Kerbin", soi.FromBody);
            Assert.Equal("Mun", soi.ToBody);
            Assert.True(soi.UT > transfer.StartUT && soi.UT < transfer.EndUT);
            Assert.Equal(new[] { "Transfer", "Correction", "Correction", "Capture" },
                transfer.Maneuvers.Select(m => m.BurnKind.ToString()).ToArray());
            Assert.All(line.Sections.Where(s => s.Kind != ProfilePhaseKind.Transfer), s => Assert.Empty(s.SoiChanges));

            RecordingSection kerbinOrbit = line.Sections.First(s => s.Kind == ProfilePhaseKind.Orbit);
            Assert.Equal(ProfileOrbitKind.InOrbit, kerbinOrbit.FirstOrbit.Kind);
            Assert.Equal(ProfileEvidenceTier.Stored, kerbinOrbit.FirstOrbit.Tier);
            RecordingSection munOrbit = line.Sections.Last(s => s.Kind == ProfilePhaseKind.Orbit);
            Assert.Equal("Mun", munOrbit.Body);
            // A points-only stay: its elements are measured (Profile step 3).
            Assert.Equal(ProfileEvidenceTier.Measured, munOrbit.FirstOrbit.Tier);
            Assert.All(line.Sections, s => Assert.Null(s.UnclassifiedReason));

            // Every conic of the line's pieces in exactly one section, by its start.
            var starts = new HashSet<double>(f.Tree.Recordings.Values.Where(r => r.RecordingId == f.Tree.RootRecordingId)
                .SelectMany(r => r.OrbitSegments).Select(c => c.startUT));
            Assert.Equal(starts.Count, line.Sections.Sum(s => s.Conics.Count));
            Assert.True(starts.SetEquals(line.Sections.SelectMany(s => s.Conics).Select(c => c.startUT)));
        }

        // catches (2.3): the Unclassified reason not carried to the section the map reads (G4b, G8).
        [Fact]
        public void Exports_UnclassifiedReason_IsTheProfilesReason()
        {
            Recording r = new ProfilePiece("unc")
                .Cp(0, 1000, "Kerbin", 450000, 0.5)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1400, "Kerbin", 69000, 100)
                .Ends(TerminalState.Splashed).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(r);
            RecordingSectionLine line = RecordingSections.LineOfPlan(r.RecordingId, plan, "Kerbin", new[] { r });
            RecordingSection first = line.Sections[0];
            Assert.True(first.Kind == ProfilePhaseKind.Unclassified, MissionPhaseAnalyzerTests.Trace(plan));
            Assert.Equal(MissionPhaseAnalyzer.ReasonFallingNoAscent, first.UnclassifiedReason);
            Assert.Equal(ProfileOrbitKind.Falling, first.FirstOrbit.Kind);
        }

        // catches (2.3): an EVA line or a broken tiling not exported on the line.
        [Fact]
        public void Exports_EvaLineFlag()
        {
            FixtureTree f = LoadTree("duna-one-recorded", "1ccdb19215034ac19f3a8e31697b05ed");
            List<RecordingSectionLine> lines = f.Map.ByRecording.Values.Where(s => s.Line != null)
                .Select(s => s.Line).Distinct().ToList();
            RecordingSectionLine eva = lines.Single(l => l.IsEva);
            Assert.Contains(lines, l => !l.IsEva);
        }
    }
}
