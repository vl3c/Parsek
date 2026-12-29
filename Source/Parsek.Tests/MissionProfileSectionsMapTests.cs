using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Display;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The map's view of the Mission Profile (docs/dev/design-map-lines-by-section.md 2.3, 4,
    /// 7.2): the lookup's added fields read off the plan, and the groups of the worked shapes,
    /// on the committed fixtures (no live KSP) and on analyzer-read synthetic lines.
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

        private static MapLineGroup[] GroupsOf(RecordingSectionLine line)
        {
            MapLineGroup[] g = MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why);
            Assert.True(why == null, line.LineId + " fell back: " + why);
            MapLineFixtures.AssertTiles(line, g);
            return g;
        }

        private static string Brief(IEnumerable<MapLineGroup> groups)
            => string.Join(" | ", groups.Select(g => g.Rule + " " + g.Body + " [" + F(g.StartUT) + "," + F(g.EndUT) + ") "
                + g.OpenedBy + "->" + g.ClosedBy));

        private static void AssertGroups(MapLineGroup[] g, params string[] expected)
        {
            string[] actual = g.Select(x => x.Rule + " " + x.Body + " " + F(x.StartUT) + " " + F(x.EndUT)).ToArray();
            Assert.True(expected.SequenceEqual(actual), "groups: " + Brief(g));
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
            // G4b: that coast and its reentry are one falling group.
            MapLineGroup[] g = GroupsOf(line);
            Assert.True(g.Length == 1 || g[0].Rule == MapGroupRule.Fall, Brief(g));
            Assert.Equal(MapGroupRule.Fall, g[0].Rule);
        }

        // catches (2.3): an EVA line or a broken tiling not exported on the line.
        [Fact]
        public void Exports_EvaLineFlag()
        {
            FixtureTree f = LoadTree("duna-one-recorded", "1ccdb19215034ac19f3a8e31697b05ed");
            List<RecordingSectionLine> lines = f.Map.ByRecording.Values.Where(s => s.Line != null)
                .Select(s => s.Line).Distinct().ToList();
            RecordingSectionLine eva = lines.Single(l => l.IsEva);
            Assert.Empty(MapLineGroups.Build(eva, RecordingOptimizer.StockBodyFacts, out string why));
            Assert.Equal(MapGroupFallback.Eva, why);
            Assert.Contains(lines, l => !l.IsEva);
        }

        // ------------------------------------------------------------------ worked shapes

        // catches (4.1, 4.3, shapes A and C): mun-landing-recorded's groups.
        [Fact]
        public void ShapesAandC_MunLanding_Groups()
        {
            FixtureTree f = LoadTree("mun-landing-recorded", MissionProfileFixtureTests.MunLandingTree);
            RecordingSectionLine line = LineOf(f.Map, f.Tree.RootRecordingId);
            MapLineGroup[] g = GroupsOf(line);
            output.WriteLine(Brief(g));
            AssertGroups(g,
                "Launch Kerbin 34.5 298.9",
                "Orbit Kerbin 298.9 1870.9",
                "Transfer Kerbin 1870.9 16425.2",
                "Transfer Mun 16425.2 21591.9",
                "Orbit Mun 21591.9 21773.2",
                "Fall Mun 21773.2 23143.0",
                "SurfaceOrAir Mun 23143.0 23257.5");
            Assert.Equal("maneuver:Circularization", g[0].ClosedBy.ToString());
            Assert.Equal("maneuver:Transfer", g[1].ClosedBy.ToString());
            Assert.True(g[1].HasStayElements);
            Assert.Equal("soi", g[2].ClosedBy.ToString());
            Assert.Equal(2, g[2].Maneuvers.Count(m => m.BurnKind == ProfileBurnKind.Correction));
            Assert.Equal("maneuver:Capture", g[3].ClosedBy.ToString());
            // The 3-minute Mun stay: measured elements, so a stay (3.5 would draw its ellipse).
            Assert.Equal(ProfileEvidenceTier.Measured, g[4].StartOrbit.Tier);
            Assert.True(g[4].HasStayElements);
            Assert.Equal("maneuver:Deorbit", g[4].ClosedBy.ToString());
            // At T+0:30:50 (on the transfer burn) the window reaches the SOI exit.
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(g[2], 34.52 + 1850, double.NaN, double.NaN);
            Assert.Equal(g[2].EndUT, w.Stop);
        }

        // catches (3.5, todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT): mun-landing-recorded's
        // points-only Mun stay (group 4, measured elements) drawn as its traced line, or as an
        // ellipse that does not pass through the recorded flight: the lowered orbit must place
        // the vessel within 2 km of every recorded point of the stay, for any initial rotation
        // (the recorder's points are body-fixed; the same rotation lifts both sides).
        [Fact]
        public void MeasuredStay_MunLanding_EllipsePassesThroughTheRecordedPoints()
        {
            FixtureTree f = LoadTree("mun-landing-recorded", MissionProfileFixtureTests.MunLandingTree);
            MapLineGroup[] g = GroupsOf(LineOf(f.Map, f.Tree.RootRecordingId));
            MapLineGroup stay = g[4];
            Assert.Equal(ProfileEvidenceTier.Measured, stay.StartOrbit.Tier);
            const double initialRotation = 57.3;
            var read = new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                MemberId = "m", Pid = 0u, NoMapVesselEver = true,
                StaySma = double.NaN, StayEcc = double.NaN, LiveSma = double.NaN, LiveEcc = double.NaN,
            };
            double head = 0.5 * (stay.StartUT + stay.EndUT);
            var plan = GhostTrajectoryPolylineRenderer.DecideStayEllipse(stay, new List<OrbitSegment>(), head, read,
                RecordingOptimizer.StockBodyFacts, _ => initialRotation);
            Assert.True(plan.Draw, plan.Reason + " " + plan.MeasuredRefusal);
            Assert.True(plan.Measured);
            Assert.Equal("Mun", plan.StayOrbit.bodyName);

            RecordingOptimizer.BodyFacts mun = RecordingOptimizer.StockBodyFacts("Mun");
            double period = MeasuredOrbitTests.StockRotationPeriods["Mun"];
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(plan.StayOrbit,
                mun.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            int n = 0;
            double worst = 0;
            foreach (Recording rec in f.Tree.Recordings.Values)
                foreach (TrajectoryPoint p in rec.Points)
                {
                    if (p.bodyName != "Mun" || p.ut < stay.StartUT + 5 || p.ut > stay.EndUT - 5) continue;
                    Vector3d recorded = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude,
                        p.longitude + initialRotation + 360.0 * p.ut / period, p.altitude, mun.Radius);
                    worst = Math.Max(worst, (orbit.GetPositionAtUT(p.ut) - recorded).magnitude);
                    n++;
                }
            output.WriteLine("measured Mun stay: points=" + n + " worstMiss=" + worst.ToString("F1", CultureInfo.InvariantCulture)
                + " sma=" + plan.StayOrbit.semiMajorAxis.ToString("F0", CultureInfo.InvariantCulture)
                + " ecc=" + plan.StayOrbit.eccentricity.ToString("F5", CultureInfo.InvariantCulture));
            Assert.True(n >= 10, "points " + n);
            Assert.True(worst <= 2000.0, "worst miss " + worst);
        }

        // catches (3.5, the FRM-4 pre-registration, todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT): the
        // measured-stay-map preset's parking stay (physics points only, no stored element) not
        // drawn as the measured ellipse at the lane's dwell, or drawn as an ellipse that is not
        // the orbit the points were sampled from. Read off the injected preset with the forward
        // pass's own stay decision at the dwell's start and end (seconds after the recording's
        // start; the lane adds 81.16), with the live state the Tracking Station gives a traced
        // stretch (a map vessel whose stock line the drawn leg hides) and Kerbin's stock initial
        // rotation (90 deg, the rotation the preset's body-fixed points were written with). The
        // drawn line is formatted by the production formatter and matched against the lane's
        // required clause verbatim.
        [Fact]
        public void MeasuredStay_Frm4Preset_MarkReadings()
        {
            Recording rec = SyntheticRecordingTests.LoadedMeasuredStayMapForTests(out double t0);
            var tree = new RecordingTree { Id = "t-frm4", RootRecordingId = rec.RecordingId, TreeName = "FRM-4" };
            rec.TreeId = tree.Id;
            tree.Recordings[rec.RecordingId] = rec;
            MapLineGroup[] g = GroupsOf(LineOf(RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts }), rec.RecordingId));
            output.WriteLine(Brief(g));
            Assert.Equal(new[] { "291.2", "1821.2", "4821.2" }, g.Select(x => F(x.EndUT)).ToArray());
            MapLineGroup stay = g[1];
            Assert.Equal(MapGroupRule.Orbit, stay.Rule);
            Assert.True(stay.StartOrbit.IsMeasuredOnly);
            Assert.False(stay.StartOrbit.HasElements);
            Assert.True(stay.HasStayElements);

            OrbitSegment truth = SyntheticRecordingTests.MeasuredStayMapConics(t0)[0];
            RecordingOptimizer.BodyFacts kerbin = RecordingOptimizer.StockBodyFacts("Kerbin");
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(truth,
                kerbin.GravParameter, out BallisticExtrapolator.TwoBodyOrbit truthOrbit));
            const string laneClause =
                @"Stay ellipse drawn: rec=frm-measured-stay group=1 piece=-1 tier=measured reason=(?:no-map-vessel|traced-stretch|stock-not-live)";
            foreach (double rel in new[] { 1000.0, 1012.0 })
            {
                double head = t0 + rel;
                var read = new GhostTrajectoryPolylineRenderer.StayStockRead
                {
                    MemberId = rec.RecordingId, Pid = 4242u, StockLineShows = false,
                    StaySma = double.NaN, StayEcc = double.NaN, LiveSma = double.NaN, LiveEcc = double.NaN,
                };
                GhostTrajectoryPolylineRenderer.StayEllipsePlan plan = GhostTrajectoryPolylineRenderer.DecideStayEllipse(
                    stay, rec.OrbitSegments, head, read, RecordingOptimizer.StockBodyFacts, _ => 90.0);
                string why = "rel=" + F(rel) + " reason=" + plan.Reason + " measured=" + plan.MeasuredRefusal;
                output.WriteLine("FRM-4 " + why + " sma=" + F(plan.StayOrbit.semiMajorAxis)
                    + " ecc=" + plan.StayOrbit.eccentricity.ToString("F6", CultureInfo.InvariantCulture)
                    + " inc=" + plan.StayOrbit.inclination.ToString("F4", CultureInfo.InvariantCulture)
                    + " lan=" + plan.StayOrbit.longitudeOfAscendingNode.ToString("F4", CultureInfo.InvariantCulture)
                    + " argPe=" + plan.StayOrbit.argumentOfPeriapsis.ToString("F4", CultureInfo.InvariantCulture));
                Assert.True(plan.Draw, why);
                Assert.True(plan.Measured, why);
                Assert.Equal(-1, plan.PieceIndex);
                Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseTracedStretch, plan.Reason);
                Assert.Equal("Kerbin", plan.StayOrbit.bodyName);

                // The ellipse is the orbit the points were sampled from, all the way round.
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(plan.StayOrbit,
                    kerbin.GravParameter, out BallisticExtrapolator.TwoBodyOrbit drawn));
                double worst = 0;
                for (int k = 0; k < 16; k++)
                {
                    double ut = head + k * truthOrbit.Period / 16.0;
                    worst = Math.Max(worst, (drawn.GetPositionAtUT(ut) - truthOrbit.GetPositionAtUT(ut)).magnitude);
                }
                Assert.True(worst <= 100.0, why + " worst miss " + worst.ToString("F1", CultureInfo.InvariantCulture));

                // The run the ellipse rides on: drawn from the head to the group's end (the raise
                // burn's end), the lane's `Render run:` clause.
                List<OrbitSegment> segs = TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments);
                ForwardRenderWindow.ForwardWindow w = ForwardRenderWindow.ComputeForwardWindow(
                    segs, head, StockMu, rec.EndUT, rec.StartUT);
                GhostTrajectoryPolylineRenderer.ForwardRunWindow win = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(
                    w, stay, segs, head, rec.EndUT, StockSurface(), plan.Draw);
                int runLegs = 0;
                foreach (var leg in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec))
                {
                    output.WriteLine("leg " + F(leg.startUT - t0) + ".." + F(leg.endUT - t0));
                    if (win.Draw && GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                            leg.startUT, leg.endUT, win.From, win.Stop, head))
                        runLegs++;
                }
                output.WriteLine("FRM-4 window draw=" + win.Draw + " from=" + F(win.From) + " stop=" + F(win.Stop)
                    + " fromProfile=" + win.FromProfile + " stayEllipse=" + win.StayEllipse + " runLegs=" + runLegs);
                Assert.True(win.Draw, why);
                Assert.True(win.FromProfile, why);
                Assert.Equal(head, win.From);
                Assert.Equal(stay.EndUT, win.Stop);
                Assert.Equal("1821.2", F(win.Stop));

                string line = GhostTrajectoryPolylineRenderer.FormatStayEllipseDrawnLine(
                    new GhostTrajectoryPolylineRenderer.StayEllipseLogState
                    {
                        RecordingId = rec.RecordingId, GroupIndex = stay.Index, PieceIndex = plan.PieceIndex,
                        Reason = plan.Reason, Measured = plan.Measured,
                    });
                output.WriteLine(line);
                Assert.Matches(laneClause, line);
            }

            // The same head with no map vessel while the ending (Orbiting) will have one: the
            // Tracking Station makes none before the terminal orbit (FRM-4's first flight,
            // 2026-12-06_1838, source=None reason=before-terminal-orbit), so a measured stay draws
            // anyway (no-map-vessel); a pending map vessel waits for nothing here.
            var pending = new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                MemberId = rec.RecordingId, Pid = 0u, NoMapVesselEver = false,
                StaySma = double.NaN, StayEcc = double.NaN, LiveSma = double.NaN, LiveEcc = double.NaN,
            };
            GhostTrajectoryPolylineRenderer.StayEllipsePlan none = GhostTrajectoryPolylineRenderer.DecideStayEllipse(
                stay, rec.OrbitSegments, t0 + 1000.0, pending, RecordingOptimizer.StockBodyFacts, _ => 90.0);
            Assert.True(none.Draw);
            Assert.True(none.Measured);
            Assert.Equal(GhostTrajectoryPolylineRenderer.StayEllipseNoMapVessel, none.Reason);
        }

        // catches (4.2, shape B fixture form): cs-career-mun4's Mun orbit cut at each orbit
        // change's end, the return opening the next group; and (8.2 A24) the capture's first
        // conic and the on-rails one after it, which differ only in the argument of periapsis
        // of a nearly round orbit (0.27 deg at e = 6e-5, under 0.3 m of shape), read as one stay.
        [Fact]
        public void ShapeB_CsCareerMun4_MunOrbitGroups()
        {
            FixtureTree f = LoadTree("cs-career-mun4", MissionProfileFixtureTests.MunScienceTree);
            RecordingSectionLine line = LineOf(f.Map, f.Tree.RootRecordingId);
            MapLineGroup[] g = GroupsOf(line);
            output.WriteLine(Brief(g));
            MapLineGroup[] mun = g.Where(x => x.Rule == MapGroupRule.Orbit && x.Body == "Mun").ToArray();
            Assert.True(mun.Length == 3, Brief(g));
            Assert.DoesNotContain(g, x => x.OpenedBy.Kind == MapGroupEdgeKind.Implicit);
            Assert.Equal("maneuver:Capture", mun[0].OpenedBy.ToString());
            // The design's three groups: [8:46:46, 9:59:37), [9:59:37, 10:38:24), [10:38:24, 11:13:05).
            double t0 = line.LineStartUT;
            Assert.InRange(mun[0].StartUT - t0, 31605, 31607);
            Assert.InRange(mun[1].StartUT - t0, 35976, 35978);
            Assert.InRange(mun[2].StartUT - t0, 38303, 38305);
            Assert.InRange(mun[2].EndUT - t0, 40384, 40386);
            Assert.Equal("maneuver:OrbitChange", mun[0].ClosedBy.ToString());
            Assert.Equal("maneuver:OrbitChange", mun[1].ClosedBy.ToString());
            Assert.Equal("maneuver:Return", mun[2].ClosedBy.ToString());
            Assert.All(mun, x => Assert.True(x.HasStayElements, x.ToString()));
        }

        private sealed class MapSource : IRecordingSectionSource
        {
            private readonly FixtureTree f;
            internal MapSource(FixtureTree f) { this.f = f; }

            public RecordingSectionSlice ForRecording(string treeId, string recordingId) => f.Map.ForRecording(recordingId);

            public void CollectTree(string treeId, List<RecordingSectionSlice> into)
                => into.AddRange(f.Tree.Recordings.Keys.Select(id => f.Map.ForRecording(id)));
        }

        // The run of the recording that holds the head, its line taken to the group's end, and the
        // answer it was taken from.
        private static MapGroupAnswer LineAt(FixtureTree f, string holder, double headUT, out string members)
        {
            Recording rec = f.Tree.Recordings[holder];
            List<Recording> committed = f.Tree.Recordings.Values.ToList();
            var run = new List<(int index, Recording rec)>();
            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, rec, committed.IndexOf(rec), run);
            var candidates = new List<MapGroupCandidate>();
            GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(run, headUT, candidates);
            MapGroupAnswer a = new MapGroupLookup(new MapSource(f), RecordingOptimizer.StockBodyFacts)
                .Resolve(holder, candidates, new MapGroupFrameFacts(), headUT, 1);
            Assert.True(a.FromProfile, holder + ": " + a.Src);
            int at = MapLinePieces.FindHeadPiece(a.Pieces, headUT);
            Assert.Equal(MapLineRunRole.HoldsHead, GhostTrajectoryPolylineRenderer.ResolveLineRunRole(a.Pieces, at, run, headUT));
            Assert.Equal(holder, a.Pieces[at].RecordingId);
            GhostTrajectoryPolylineRenderer.AddLinePiecesAhead(a.Pieces, at, a.Group.EndUT, committed, null, run);
            members = string.Join(",", run.Select(m => m.rec.RecordingId.Substring(0, 8)));
            return a;
        }

        private static string RunAt(FixtureTree f, string idPrefix, double headUT, out MapGroupAnswer answer)
        {
            string id = f.Tree.Recordings.Keys.Single(k => k.StartsWith(idPrefix, StringComparison.Ordinal));
            answer = LineAt(f, id, headUT, out string members);
            return members;
        }

        // catches (2.6, todo MAP-LINE-ENDS-AT-EVA): the ship's line ending at a branch point. The
        // CS Mun Science ship is cut into a new recording by an EVA in Mun orbit (UT 151275.8 to
        // 151277.8): the piece before it, during it and after it all draw to the Mun orbit's end.
        [Fact]
        public void Line_RunsAcrossAnEva_ToTheGroupsEnd_CsCareerMun4()
        {
            FixtureTree f = LoadTree("cs-career-mun4", MissionProfileFixtureTests.MunScienceTree);
            string before = RunAt(f, "335e0399", 151270.0, out MapGroupAnswer a);
            Assert.EndsWith("335e0399,1c5e05ea,15c0f49c", before);
            Assert.Equal("Mun", a.Group.Body);
            Assert.Equal("155583.9", F(a.Group.EndUT));
            Assert.Equal("1c5e05ea,15c0f49c", RunAt(f, "1c5e05ea", 151276.8, out MapGroupAnswer during));
            Assert.Equal(a.Group.EndUT, during.Group.EndUT);
            RunAt(f, "15c0f49c", 151400.0, out MapGroupAnswer after);
            Assert.Equal(a.Group.EndUT, after.Group.EndUT);
        }

        // catches (2.6, 3.8, the FRM-5 pre-registration): a reading other than the one the lane's
        // clauses pin at its three marks, on the injected preset: the ship's run before, during and
        // after the EVA holds its line's pieces ahead, stops at the Mun's sphere of influence and has
        // the transfer ahead as an arc, and the short physics stretches (the kerbal's own included)
        // are drawn on the transfer. Seconds after the first recording's start (the lane adds 81.16).
        [Fact]
        public void Line_Frm5Preset_MarkReadings()
        {
            RecordingTree tree = SyntheticRecordingTests.LoadedEvaCoastMapForTests(out double t0);
            var f = new FixtureTree
            {
                Tree = tree,
                Map = RecordingSections.BuildForTree(
                    new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts }),
            };
            MapLineGroup[] g = GroupsOf(LineOf(f.Map, SyntheticRecordingTests.EvaCoastMapBeforeId));
            output.WriteLine(Brief(g));
            Assert.Equal(new[] { "291.2", "2611.2", "3811.2", "16778.3", "21801.6", "27801.6" },
                g.Select(x => F(x.EndUT)).ToArray());
            RecordingSectionSlice kerbalSlice = f.Map.ForRecording(SyntheticRecordingTests.EvaCoastMapKerbalId);
            Assert.Null(kerbalSlice.Line);

            var marks = new[]
            {
                (rel: 8008.0, holder: SyntheticRecordingTests.EvaCoastMapBeforeId, members: 3),
                (rel: 8015.0, holder: SyntheticRecordingTests.EvaCoastMapBeforeId, members: 3),
                (rel: 8030.0, holder: SyntheticRecordingTests.EvaCoastMapDuringId, members: 2),
                (rel: 8043.0, holder: SyntheticRecordingTests.EvaCoastMapDuringId, members: 2),
                (rel: 8052.0, holder: SyntheticRecordingTests.EvaCoastMapAfterId, members: 1),
                (rel: 8071.0, holder: SyntheticRecordingTests.EvaCoastMapAfterId, members: 1),
            };
            foreach (var mark in marks)
            {
                double head = t0 + mark.rel;
                MapGroupAnswer a = LineAt(f, mark.holder, head, out string members);
                string why = "rel=" + F(mark.rel) + " run=" + members;
                string[] ahead = new[] { "before", "during", "after" }.Skip(3 - mark.members).ToArray();
                List<Recording> run = ahead.Select(x => tree.Recordings["frm-eva-" + x]).ToList();
                Assert.Equal(mark.members, members.Split(',').Length);
                Assert.Equal(3, a.Pieces.Count);
                Assert.Equal("16778.3", F(a.Group.EndUT));

                List<OrbitSegment> segs = TrajectoryMath.CoalesceSameOrbitFragments(
                    run.SelectMany(r => TrajectoryMath.CoalesceSameOrbitFragments(r.OrbitSegments) ?? new List<OrbitSegment>()).ToList());
                ForwardRenderWindow.ForwardWindow w = ForwardRenderWindow.ComputeForwardWindow(
                    segs, head, StockMu, run.Max(r => r.EndUT), run.Min(r => r.StartUT));
                GhostTrajectoryPolylineRenderer.ForwardRunWindow win = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(
                    w, a.Group, segs, head, run.Max(r => r.EndUT), StockSurface(), false);
                Assert.True(win.Draw, why);
                Assert.Equal(head, win.From);
                Assert.Equal(a.Group.EndUT, win.Stop);

                int arcs = 0;
                foreach (Recording r in run)
                    if (r.OrbitSegments.Count > 0)
                        arcs += GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                            TrajectoryMath.CoalesceSameOrbitFragments(r.OrbitSegments), win.From, win.Stop, head,
                            StockSurface(), false, false, default(OrbitSegment)).Count;
                output.WriteLine("FRM-5 " + why + " arcs=" + arcs + " stop=" + F(win.Stop));
                Assert.True(arcs == (mark.rel < 8056.0 ? 1 : 0), why + " arcs=" + arcs);

                // The physics stretches of the coast lie on the transfer; a burn or the ascent does not.
                foreach (Recording r in run)
                    foreach (var leg in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(r))
                        Assert.True(GhostTrajectoryPolylineRenderer.DecideLegInSpace(
                                win, r.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT)
                            == (leg.startUT > t0 + 7990.0 && leg.endUT < t0 + 8060.0),
                            why + " leg " + F(leg.startUT - t0) + ".." + F(leg.endUT - t0));
                Recording kerbal = tree.Recordings[SyntheticRecordingTests.EvaCoastMapKerbalId];
                Assert.Equal(SyntheticRecordingTests.EvaCoastMapDuringId, kerbal.ParentRecordingId);
                GhostTrajectoryPolylineRenderer.LegPolyline own = Assert.Single(
                    GhostTrajectoryPolylineRenderer.BuildLegsForRecording(kerbal));
                Assert.True(GhostTrajectoryPolylineRenderer.DecideLegInSpace(
                    win, kerbal.OrbitSegments, own.bodyName, own.startUT, own.endUT), why);
            }
        }

        // catches (S11-G1, the FRM-7 pre-registration): two ships that dock in a Kerbin parking
        // orbit and fly to the Mun together read as one Docked group to the end of the flight. Read
        // as FRM-3 reads its marks, off the injected preset; the lane adds 81.16 to the heads.
        [Fact]
        public void Frm7Preset_MarkReadings()
        {
            RecordingTree tree = SyntheticRecordingTests.LoadedDockedPairMapForTests(out double t0);
            Recording joined = tree.Recordings[SyntheticRecordingTests.DockedPairMapJoinedId];
            RecordingSectionMap map = RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts });
            Assert.Same(LineOf(map, SyntheticRecordingTests.DockedPairMapBeforeId), LineOf(map, joined.RecordingId));
            MapLineGroup[] g = GroupsOf(LineOf(map, joined.RecordingId));
            AssertGroups(g,
                "Launch Kerbin 81.2 291.2",
                "Orbit Kerbin 291.2 2611.2",
                "Orbit Kerbin 2611.2 2731.2",
                "Docked Kerbin 2731.2 3811.2",
                "Transfer Kerbin 3811.2 16778.3",
                "Transfer Mun 16778.3 21801.6",
                "Orbit Mun 21801.6 27801.6");
            foreach (double rel in new[] { 2750.0, 2762.0, 3800.0, 3812.0 })
            {
                Frm3Reading r = ReadFrm3(joined, g, t0, rel);
                string why = "rel=" + F(rel) + " " + Brief(r, t0);
                output.WriteLine("FRM-7 " + why);
                Assert.True(r.Window.Draw, why);
                Assert.Equal(t0 + rel, r.Window.From);
                Assert.Equal(r.Group.EndUT, r.Window.Stop);
                if (rel < 3000)
                {
                    // frm7-docked: a stay of 1,074 s under its 1,958 s period, drawn whole.
                    Assert.True(r.Group.Rule == MapGroupRule.Docked && r.RunLegs == 0 && r.RunArcs == 0, why);
                    Assert.True(r.Arc.Draw == MapLineGroups.MapArcDraw.StockStay && r.Arc.LogFullStay, why);
                    Assert.Equal("1074.0", F(r.Conic.endUT - r.Conic.startUT));
                }
                else
                {
                    // frm7-on-transfer-burn: the joined ships left; the transfer is the one run arc.
                    Assert.True(r.Group.Rule == MapGroupRule.Transfer && r.RunArcs == 1, why);
                }
            }
        }

        // catches (3.8, todo MAP-HEAD-LEG-END-BEFORE-ORBIT): a launch whose line, seen from the pad,
        // ends a planet turn away from the orbit its group draws after it. The end of the climb is
        // compared with the stored conic's start in the stored inertial frame, both computed here
        // from Kerbin's rotation, for a head on the climb's first sample.
        [Theory]
        [InlineData("depot-route-recorded", "56298d83", "ed43b6fb", 60000.0)]
        [InlineData("eve3-landing-stock", "4a6e08ca", "bde90954", 60000.0)]
        [InlineData("jool-bop-recorded", "ddcc6d00", "ddcc6d00", 30000.0)]
        public void Climb_SeenFromThePad_EndsOnTheOrbitAfterIt(string fixture, string pad, string last, double gluedAtLeast)
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                .First(t => t.Recordings.Keys.Any(k => k.StartsWith(pad, StringComparison.Ordinal)));
            FixtureTree f = LoadTree(fixture, tree.Id);
            Recording Rec(string prefix) => f.Tree.Recordings.Values.Single(
                r => r.RecordingId.StartsWith(prefix, StringComparison.Ordinal));
            Recording lastRec = Rec(last);
            double head = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(Rec(pad))[0].startUT + 0.5;
            MapLineGroup group = GroupsOf(LineOf(f.Map, lastRec.RecordingId)).Single(g => g.StartUT <= head && head < g.EndUT);
            Assert.Equal(MapGroupRule.Launch, group.Rule);
            var win = new GhostTrajectoryPolylineRenderer.ForwardRunWindow { Draw = true, Group = group };
            OrbitSegment next = group.Conics[0];
            GhostTrajectoryPolylineRenderer.LegPolyline leg = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(lastRec)
                .Last(l => l.endUT <= next.startUT + 1.0);
            Assert.InRange(next.startUT - leg.endUT, 0.0, 0.3);

            var kerbin = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Kerbin", Radius = 600000.0, GravParameter = 3.5316e12,
                RotationPeriod = 21549.425, InitialRotationDeg = 90.0, Rotates = true,
            };
            Vector3d Place(double lat, double lon, double alt, double rotationUT)
            {
                double phi = lat * Math.PI / 180.0, r = kerbin.Radius + alt;
                double lam = (lon + 90.0 + 360.0 * rotationUT / kerbin.RotationPeriod) * Math.PI / 180.0;
                return new Vector3d(r * Math.Cos(phi) * Math.Cos(lam), r * Math.Cos(phi) * Math.Sin(lam), r * Math.Sin(phi));
            }
            Assert.True(TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(
                new List<OrbitSegment> { next }, next.startUT, _ => kerbin, out string _, out double cLat, out double cLon, out double cAlt));
            Vector3d conicStart = Place(cLat, cLon, cAlt, next.startUT);

            // Drawn as the leg draw does it: at the head's rotation, the sample turned by its spin.
            double GapTo(double inSpaceHead)
            {
                int i = leg.PointCount - 1;
                double spin = GhostTrajectoryPolylineRenderer.LegPointSpinSeconds(leg, i, 0.0, inSpaceHead);
                double lon = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(leg.lons[i], spin, kerbin.RotationPeriod);
                return (Place(leg.lats[i], lon, leg.alts[i], head) - conicStart).magnitude;
            }
            bool inSpace = GhostTrajectoryPolylineRenderer.DecideLegInSpace(
                win, lastRec.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT);
            double drawn = GapTo(inSpace ? head : double.NaN);
            output.WriteLine(fixture + " drawn=" + F(drawn) + " m, glued=" + F(GapTo(double.NaN)) + " m");
            Assert.True(GapTo(double.NaN) > gluedAtLeast);
            Assert.True(drawn < 1200.0, "the climb ends " + F(drawn) + " m from its orbit");
        }

        // catches (4.5, shape E): bdock-recorded's Orbit -> Rendezvous edge read as a cut, the
        // phasing and approach maneuvers not cutting at their ends, the dock edges moved.
        [Fact]
        public void ShapeE_Bdock_RendezvousAndDock()
        {
            FixtureTree f = LoadTree("bdock-recorded", MissionProfileFixtureTests.BdockDockingTree);
            RecordingSectionLine line = f.Map.ByRecording.Values.Where(s => s.Line != null).Select(s => s.Line)
                .Distinct().Single(l => l.Sections.Any(s => s.Kind == ProfilePhaseKind.Rendezvous));
            MapLineGroup[] g = GroupsOf(line);
            output.WriteLine(Brief(g));
            RecordingSection rdv = line.Sections.Single(s => s.Kind == ProfilePhaseKind.Rendezvous);
            Assert.DoesNotContain(g, x => Math.Abs(x.StartUT - rdv.StartUT) < 1e-6);
            ProfileManeuverSpan phasing = rdv.Maneuvers.Single(m => m.BurnKind == ProfileBurnKind.Phasing);
            ProfileManeuverSpan approach = rdv.Maneuvers.Single(m => m.BurnKind == ProfileBurnKind.Approach);
            Assert.Equal(3, approach.Burns);
            Assert.Contains(g, x => x.StartUT == phasing.LastBurnEndUT && x.OpenedBy.ToString() == "maneuver:Phasing");
            Assert.Contains(g, x => x.StartUT == approach.LastBurnEndUT && x.OpenedBy.ToString() == "maneuver:Approach");
            RecordingSection docked = line.Sections.Single(s => s.Kind == ProfilePhaseKind.Docked);
            MapLineGroup dock = g.Single(x => x.Rule == MapGroupRule.Docked);
            Assert.Equal(docked.StartUT, dock.StartUT);
            Assert.Equal(docked.EndUT, dock.EndUT);
            AssertGroups(g,
                "Launch Kerbin 391.1 691.8",
                "Orbit Kerbin 691.8 7752.9",
                "Orbit Kerbin 7752.9 8712.0",
                "Orbit Kerbin 8712.0 8949.3",
                "Docked Kerbin 8949.3 8950.6",
                "Orbit Kerbin 8950.6 8951.5");
        }

        // catches (4.6, shape F): the refly-a pod's coast and atmosphere entry drawn as two
        // groups, or the falling group not reaching the chain's data end (2348.55).
        [Fact]
        public void ShapeF_ReflyAPod_OneFallingGroupToTheImpact()
        {
            FixtureTree f = LoadTree("refly-a-recorded-replay-scope", "47cea2fe7d9e4e9eb6a729a7e280cc41");
            RecordingSectionLine line = LineOf(f.Map, "32ca55469ac1400da66fcebb3c791d65");
            Assert.Same(line, LineOf(f.Map, "8da7c2c2a6d84505b4bc121fdb9f528f"));
            string reading = string.Join(",", line.Sections.Select(s => s.Kind + (s.UnclassifiedReason != null ? "(" + s.UnclassifiedReason + ")" : "")));
            output.WriteLine("refly-a pod plan reading: " + reading);
            Assert.True(line.Sections[0].Kind == ProfilePhaseKind.SuborbitalHop
                || line.Sections[0].UnclassifiedReason == MissionPhaseAnalyzer.ReasonFallingNoAscent, reading);
            MapLineGroup[] g = GroupsOf(line);
            Assert.Single(g);
            Assert.Equal(MapGroupRule.Fall, g[0].Rule);
            Assert.Equal(2348.55, g[0].EndUT, 2);
            // On the coast at 1500 and descending at 2250 the window ends at the impact.
            Assert.Equal(2348.55, MapLineGroups.ResolveMapDrawWindow(g[0], 1500, 0, double.PositiveInfinity).Stop, 2);
            Assert.Equal(2348.55, MapLineGroups.ResolveMapDrawWindow(g[0], 2250, 0, double.PositiveInfinity, 2348.55).Stop, 2);
            Assert.Equal(1500, MapLineGroups.ResolveArcClip(1078.05, 2186.58, 1500, g[0], 9000, false, false).From);
        }

        // catches (4.7, shape G, A20): the burnless FRM-2 preset read as one group, or its group
        // ends not at the conic edges FRM-2's drawStop pins read (581.2, 1781.2).
        [Fact]
        public void ShapeG_Frm2Preset_FourGroupsAtTheConicEdges()
        {
            const double saveUT = 21.16;
            Recording rec = SyntheticRecordingTests.MaterializeSpawnSafetyRecording(
                SyntheticRecordingTests.PassedSegmentsMapRecording(saveUT), SyntheticRecordingTests.PassedSegmentsMapRecordingId);
            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            var tree = new RecordingTree { Id = "t-frm2", RootRecordingId = rec.RecordingId, TreeName = "FRM-2" };
            rec.TreeId = tree.Id;
            tree.Recordings[rec.RecordingId] = rec;
            RecordingSectionMap map = RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts });
            RecordingSectionLine line = LineOf(map, rec.RecordingId);
            output.WriteLine(string.Join(",", line.Sections.Select(s => s.Kind + "[" + F(s.StartUT) + "," + F(s.EndUT) + ")")));
            MapLineGroup[] g = GroupsOf(line);
            output.WriteLine(Brief(g));
            MapLineGroup[] orbit = g.Where(x => x.Rule == MapGroupRule.Orbit).ToArray();
            Assert.True(orbit.Length == 4, Brief(g));
            Assert.Equal("581.2", F(orbit[0].EndUT));
            Assert.Equal("881.2", F(orbit[1].EndUT));
            Assert.Equal("1781.2", F(orbit[2].EndUT));
            Assert.All(orbit.Skip(1), x => Assert.Equal("implicit", x.OpenedBy.ToString()));
            Assert.All(orbit, x => Assert.True(x.HasStayElements, x.ToString()));
            // The FRM-2 marks: head at 400 draws to 581.2, head at 1200 to 1781.2.
            Assert.Equal(581.16, MapLineGroups.ResolveMapDrawWindow(g[MapLineGroups.Find(g, 400)], 400, 0, 0).Stop, 2);
            Assert.Equal(1781.16, MapLineGroups.ResolveMapDrawWindow(g[MapLineGroups.Find(g, 1200)], 1200, 0, 0).Stop, 2);
        }

        // ------------------------------------------------------------------ step 4 draw window

        private static double KerbinMu(string body) => body == "Kerbin" ? 3.5316e12 : double.NaN;

        private static GhostTrajectoryPolylineRenderer.BodySurfaceProvider KerbinSurface()
            => (string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info) =>
            {
                info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = 600000 };
                return body == "Kerbin";
            };

        /// <summary>The forward pass's window for a chain run the way the renderer builds it
        /// (members' coalesced conics concatenated and re-coalesced, data start and end over the
        /// members), today's (no group) and with the head's group.</summary>
        private static void RunWindows(IList<Recording> members, MapLineGroup group, double head,
            out GhostTrajectoryPolylineRenderer.ForwardRunWindow today,
            out GhostTrajectoryPolylineRenderer.ForwardRunWindow grouped, out List<OrbitSegment> segs)
        {
            var concat = new List<OrbitSegment>();
            double start = double.PositiveInfinity, end = double.NegativeInfinity;
            foreach (Recording m in members)
            {
                List<OrbitSegment> c = TrajectoryMath.CoalesceSameOrbitFragments(m.OrbitSegments);
                if (c != null) concat.AddRange(c);
                start = Math.Min(start, m.StartUT);
                end = Math.Max(end, m.EndUT);
            }
            segs = members.Count <= 1 ? concat : TrajectoryMath.CoalesceSameOrbitFragments(concat);
            ForwardRenderWindow.ForwardWindow w = ForwardRenderWindow.ComputeForwardWindow(segs, head, KerbinMu, end, start);
            today = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, null, segs, head, end, KerbinSurface());
            grouped = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, group, segs, head, end, KerbinSurface());
        }

        // catches (3.1, 7.3, the FRM-2 reading): a group moving FRM-2's draw window. Its groups
        // end at the conic edges today's stops read (581.2 and 1781.2), so the window, and the
        // arcs it selects, are today's at both marks.
        [Fact]
        public void Step4_Frm2Preset_GroupedWindowIsTodays()
        {
            const double saveUT = 21.16;
            Recording rec = SyntheticRecordingTests.MaterializeSpawnSafetyRecording(
                SyntheticRecordingTests.PassedSegmentsMapRecording(saveUT), SyntheticRecordingTests.PassedSegmentsMapRecordingId);
            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            var tree = new RecordingTree { Id = "t-frm2", RootRecordingId = rec.RecordingId, TreeName = "FRM-2" };
            rec.TreeId = tree.Id;
            tree.Recordings[rec.RecordingId] = rec;
            MapLineGroup[] g = GroupsOf(LineOf(RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts }), rec.RecordingId));
            // The first orbit group opens at the first conic (281.16), the lane's pinned
            // `Orbit [281.2,581.2]`: the flown ascent before it (points only, no section) is
            // not absorbed into it (todo FRM-2-FIRST-ORBIT-GROUP-START-MOVED).
            int firstOrbit = MapLineGroups.Find(g, 400.0);
            Assert.Equal(281.16, g[firstOrbit].StartUT, 2);
            foreach (double head in new[] { 400.0, 1211.1 })
            {
                RunWindows(new[] { rec }, g[MapLineGroups.Find(g, head)], head,
                    out var today, out var grouped, out List<OrbitSegment> segs);
                output.WriteLine("FRM-2 head=" + F(head) + " today draw=" + today.Draw + " stop=" + F(today.Stop)
                    + " grouped draw=" + grouped.Draw + " stop=" + F(grouped.Stop));
                Assert.True(today.Draw);
                Assert.True(grouped.Draw);
                Assert.Equal(head == 400.0 ? 581.16 : 1781.16, today.Stop, 2);
                Assert.Equal(today.Stop, grouped.Stop, 6);
                Assert.Equal(today.From, grouped.From);
                Assert.Equal(
                    GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(segs, today.From, today.Stop, head, KerbinSurface()),
                    GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(segs, grouped.From, grouped.Stop, head, KerbinSurface()));
            }
        }

        // catches (todo PROFILE-LAST-PHASE-SWALLOWS-POINTS-TAIL, the mirror of the FRM-2 first
        // group): the last orbit group reaching on over flown points no section carries (2000 to
        // 2600). The orbit group ends at its last section and the points get their own last group.
        [Fact]
        public void PointsOnlyTail_IsItsOwnLastGroup_NotTheOrbits()
        {
            Recording rec = MissionPhaseAnalyzerTests.LaunchWithPointsTail(100, 2600);
            var tree = new RecordingTree { Id = "t-tail", RootRecordingId = rec.RecordingId, TreeName = "Tail" };
            rec.TreeId = tree.Id;
            tree.Recordings[rec.RecordingId] = rec;
            MapLineGroup[] g = GroupsOf(LineOf(RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts }), rec.RecordingId));
            output.WriteLine(Brief(g));
            MapLineGroup orbit = g[MapLineGroups.Find(g, 1500.0)];
            Assert.Equal(MapGroupRule.Orbit, orbit.Rule);
            Assert.Equal(2000.0, orbit.EndUT, 6);
            MapLineGroup last = g[g.Length - 1];
            Assert.Equal(MapGroupRule.Other, last.Rule);
            Assert.Equal(2000.0, last.StartUT, 6);
            Assert.Equal(2600.0, last.EndUT, 6);
        }

        // catches (3.3, 4.7, the FRM-2 pin of step 6): the FRM-2 preset's head conic at both marks
        // not drawn as its full ellipse by the arc Prefix's decision (its real groups, its stored
        // conics as the proto lines' bounds, the stock body table), or a stored span other than
        // the 300.0 and 900.0 s the lane's `Arc full stay:` clauses pin.
        [Fact]
        public void Step6_Frm2Preset_ArcIsTheFullStay()
        {
            const double saveUT = 21.16;
            Recording rec = SyntheticRecordingTests.MaterializeSpawnSafetyRecording(
                SyntheticRecordingTests.PassedSegmentsMapRecording(saveUT), SyntheticRecordingTests.PassedSegmentsMapRecordingId);
            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            var tree = new RecordingTree { Id = "t-frm2", RootRecordingId = rec.RecordingId, TreeName = "FRM-2" };
            rec.TreeId = tree.Id;
            tree.Recordings[rec.RecordingId] = rec;
            MapLineGroup[] g = GroupsOf(LineOf(RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts }), rec.RecordingId));
            // 731.16: the middle parking conic [581.16, 881.16] the warp crosses between the marks;
            // the flight printed it once, `span=300.0 period=2042.6` (2026-12-04_2018).
            foreach (double head in new[] { 400.0, 412.0, 731.16, 1200.0, 1212.0 })
            {
                MapLineGroup group = g[MapLineGroups.Find(g, head)];
                OrbitSegment conic = rec.OrbitSegments.First(s => head >= s.startUT && head < s.endUT);
                RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(conic.bodyName);
                double period = 2 * Math.PI * Math.Sqrt(Math.Pow(conic.semiMajorAxis, 3) / f.GravParameter);
                bool clear = MapLineGroups.IsStayConic(group, conic.semiMajorAxis, conic.eccentricity, f.Radius,
                    f.AtmosphereDepth, f.SoiRadius);
                MapArcClip clip = MapLineGroups.ResolveGhostArcClip(conic.startUT, conic.endUT, head, group, period,
                    false, clear, rec.EndUT);
                string span = (conic.endUT - conic.startUT).ToString("F1", CultureInfo.InvariantCulture);
                output.WriteLine("FRM-2 head=" + F(head) + " group=" + group.Rule + " clear=" + clear + " mode=" + clip.Mode
                    + " span=" + span + " period=" + F(period));
                Assert.Equal(MapGroupRule.Orbit, group.Rule);
                Assert.True(clear);
                Assert.True(conic.endUT - conic.startUT < period);
                Assert.Equal(MapArcClipMode.FullEllipse, clip.Mode);
                Assert.Equal(head < 900 ? "300.0" : "900.0", span);
                Assert.True(TrajectoryMath.TryGetOrbitWindowForMapDisplay(rec.OrbitSegments, head, out _,
                    out double boundsStart, out double boundsEnd, out _, out _, out _));
                Assert.True(GhostTrajectoryPolylineRenderer.DecideStockLineFullAtHead(group, rec.OrbitSegments, head,
                    default(MapLineGroups.ArcPidFacts), true, boundsStart, boundsEnd, RecordingOptimizer.StockBodyFacts,
                    out double staySma, out double stayEcc, out _));
                Assert.Equal(head < 600 ? 700000 : head < 900 ? 720000 : 8000000, staySma);
                var answer = new MapLineGroups.RunArcAnswer
                {
                    Answered = true, Group = group, HeadUT = head, RunDataEndUT = rec.EndUT, StockLinePid = 42u,
                    StaySma = staySma, StayEcc = stayEcc,
                };
                // The arc Prefix follows the stored stay: stock's full ellipse, logged as a full stay.
                MapLineGroups.ArcDrawPlan plan = MapLineGroups.DecideGhostArcDraw(42u, default(MapLineGroups.ArcPidFacts),
                    answer, head, boundsStart, boundsEnd, period, false, staySma, stayEcc);
                Assert.Equal(MapLineGroups.MapArcDraw.StockStay, plan.Draw);
                Assert.True(plan.LogFullStay);
                // The step 6 flight's first stay frame (2026-12-04_2018): the map vessel still
                // carried the recording's terminal orbit (sma 8,200 km, period 78508.2 s) with the
                // head on the parking arc. Stock's full ellipse of that orbit is never the stay.
                if (head < 600)
                {
                    MapLineGroups.ArcDrawPlan seed = MapLineGroups.DecideGhostArcDraw(42u,
                        default(MapLineGroups.ArcPidFacts), answer, head, boundsStart, boundsEnd,
                        2.0 * Math.PI * Math.Sqrt(Math.Pow(8200000, 3) / 3.5316e12), false, 8200000, 0.88);
                    Assert.Equal(MapLineGroups.MapArcDraw.Sample, seed.Draw);
                    Assert.True(seed.StayNotLive);
                    Assert.False(seed.LogFullStay);
                }
            }
        }

        // ------------------------------------------------------------------ step 7 FRM-3 marks

        private static double StockMu(string body) => body == "Kerbin" ? 3.5316e12 : body == "Mun" ? 6.5138398e10 : double.NaN;

        private static GhostTrajectoryPolylineRenderer.BodySurfaceProvider StockSurface()
            => (string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info) =>
            {
                info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = body == "Mun" ? 200000 : 600000 };
                return body == "Kerbin" || body == "Mun";
            };

        /// <summary>What the forward pass and the arc Prefix decide for the FRM-3 preset with the
        /// head at <paramref name="rel"/> seconds after its start, the map vessel bound and clear
        /// (pid 42, live orbit the head's conic): the group, the run window, the run legs and arcs,
        /// and the arc plan of the head's conic.</summary>
        internal struct Frm3Reading
        {
            public MapLineGroup Group;
            public GhostTrajectoryPolylineRenderer.ForwardRunWindow Window;
            public bool StockFull;
            public GhostTrajectoryPolylineRenderer.StayEllipsePlan Stay;
            public int RunLegs, RunArcs;
            /// <summary>Selected arcs left to the draw pass (the head's conic of the map vessel).</summary>
            public int HeadArcWaits;
            public List<int> Arcs;
            public bool HasConic;
            public OrbitSegment Conic;
            public double Period;
            public MapLineGroups.ArcDrawPlan Arc;
        }

        internal static Frm3Reading ReadFrm3(Recording rec, MapLineGroup[] g, double t0, double rel)
        {
            double head = t0 + rel;
            var r = new Frm3Reading { Group = g[MapLineGroups.Find(g, head)] };
            List<OrbitSegment> segs = TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments);
            ForwardRenderWindow.ForwardWindow w = ForwardRenderWindow.ComputeForwardWindow(segs, head, StockMu, rec.EndUT, rec.StartUT);
            bool boundsFound = TrajectoryMath.TryGetOrbitWindowForMapDisplay(rec.OrbitSegments, head, out _,
                out double boundsStart, out double boundsEnd, out _, out _, out _);
            r.StockFull = GhostTrajectoryPolylineRenderer.DecideStockLineFullAtHead(r.Group, rec.OrbitSegments, head,
                default(MapLineGroups.ArcPidFacts), boundsFound, boundsStart, boundsEnd, RecordingOptimizer.StockBodyFacts,
                out double staySma, out double stayEcc, out OrbitSegment stayConic);
            var read = new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                // The line shows on a conic and hides on a traced stretch (a leg draws there).
                MemberId = rec.RecordingId, Pid = 42u, StockLineShows = boundsFound,
                StockLinePid = r.StockFull ? 42u : 0u, StaySma = staySma, StayEcc = stayEcc, StayConic = stayConic,
                LiveSma = staySma, LiveEcc = stayEcc,
            };
            r.Stay = GhostTrajectoryPolylineRenderer.DecideStayEllipse(r.Group, segs, head, read, RecordingOptimizer.StockBodyFacts);
            r.Window = GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(w, r.Group, segs, head, rec.EndUT,
                StockSurface(), r.StockFull || r.Stay.Draw);
            foreach (var leg in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec))
                if (r.Window.Draw && GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                        leg.startUT, leg.endUT, r.Window.From, r.Window.Stop, head))
                    r.RunLegs++;
            // The run-arc site's own rule with the map vessel bound (map icons step 7): the head's
            // conic is selected too, waiting on the draw pass, and only an arc decided at selection
            // is a run arc (todo MAP-TRANSFER-COAST-FORWARD-ARC-AFTER-ICONS-STEP7).
            const uint memberPid = 42u;
            bool includeCurrentArc = GhostTrajectoryPolylineRenderer.ShouldForwardDrawCurrentArc(
                memberPid, rec.TerminalStateValue);
            uint currentArcPid = includeCurrentArc ? 0u : memberPid;
            r.Arcs = r.Window.Draw
                ? GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(segs, r.Window.From, r.Window.Stop, head,
                    StockSurface(), includeCurrentArc || currentArcPid != 0u,
                    r.Window.StayEllipse && r.Stay.HasStayOrbit, r.Stay.StayOrbit)
                : new List<int>();
            r.RunArcs = r.Arcs.Count(i => GhostTrajectoryPolylineRenderer.IsRunArcDecidedAtSelection(
                GhostTrajectoryPolylineRenderer.DecidePendingCurrentArcPid(
                    currentArcPid, segs[i].startUT, segs[i].endUT, head)));
            r.HeadArcWaits = r.Arcs.Count - r.RunArcs;
            r.HasConic = boundsFound;
            if (boundsFound)
            {
                r.Conic = rec.OrbitSegments.First(s => head >= s.startUT && head < s.endUT);
                bool hyperbolic = r.Conic.eccentricity > 1.0;
                r.Period = hyperbolic ? double.NaN
                    : 2 * Math.PI * Math.Sqrt(Math.Pow(r.Conic.semiMajorAxis, 3) / StockMu(r.Conic.bodyName));
                var answer = new MapLineGroups.RunArcAnswer
                {
                    Answered = true, Group = r.Group, HeadUT = head, RunDataEndUT = rec.EndUT,
                    StockLinePid = r.StockFull ? 42u : 0u, StaySma = staySma, StayEcc = stayEcc,
                };
                r.Arc = MapLineGroups.DecideGhostArcDraw(42u, default(MapLineGroups.ArcPidFacts), answer, head,
                    boundsStart, boundsEnd, r.Period, hyperbolic, r.Conic.semiMajorAxis, r.Conic.eccentricity);
            }
            return r;
        }

        internal static string Brief(Frm3Reading r, double t0)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "group={0} {1} end={2:F1} full={3} stay={4}/{5} draw={6} from={7:F1} stop={8:F1} legs={9} arcs={10}+{21} [{11}] conic={12} span={13:F1} period={14:F1} arc={15} head={16} toGroup={17} fullStay={18} clip={19:F1}..{20:F1}",
                r.Group.Rule, r.Group.Body, r.Group.EndUT - t0, r.StockFull, r.Stay.Draw, r.Stay.Reason, r.Window.Draw,
                r.Window.From - t0, r.Window.Stop - t0, r.RunLegs, r.RunArcs, string.Join(",", r.Arcs),
                r.HasConic ? r.Conic.bodyName + "/" + r.Conic.semiMajorAxis.ToString("F0", CultureInfo.InvariantCulture) : "-",
                r.Conic.endUT - r.Conic.startUT, r.Period, r.Arc.Draw, r.Arc.FromHead, r.Arc.ToGroup, r.Arc.LogFullStay,
                r.Arc.FromUT - t0, r.Arc.ToUT - t0, r.HeadArcWaits);
        }

        // catches (7.3, the FRM-3 pre-registration): a reading other than the one the lane's
        // clauses pin at its six marks, read off the injected preset by the forward pass's and the
        // arc Prefix's own decisions with the map vessel bound and clear. Heads are the marks'
        // dwell starts (seconds after the recording's start; the lane adds 81.16).
        [Fact]
        public void Step7_Frm3Preset_MarkReadings()
        {
            Recording rec = SyntheticRecordingTests.LoadedProfileSectionsMapForTests(out double t0);
            var tree = new RecordingTree { Id = "t-frm3", RootRecordingId = rec.RecordingId, TreeName = "FRM-3" };
            rec.TreeId = tree.Id;
            tree.Recordings[rec.RecordingId] = rec;
            MapLineGroup[] g = GroupsOf(LineOf(RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts }), rec.RecordingId));
            output.WriteLine(Brief(g));
            Assert.Equal(new[] { "291.2", "2611.2", "3811.2", "16778.3", "21801.6", "27801.6" },
                g.Select(x => F(x.EndUT)).ToArray());
            foreach (var leg in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec))
                output.WriteLine("leg " + F(leg.startUT - t0) + ".." + F(leg.endUT - t0));
            foreach (double rel in new[] { 1000.0, 1012.0, 3000.0, 3012.0, 3800.0, 3812.0, 8000.0, 8012.0,
                         19000.0, 19012.0, 24000.0, 24012.0 })
            {
                Frm3Reading r = ReadFrm3(rec, g, t0, rel);
                string why = "rel=" + F(rel) + " " + Brief(r, t0);
                output.WriteLine("FRM-3 " + why);
                Assert.True(r.Window.Draw, why);
                Assert.Equal(t0 + rel, r.Window.From);
                Assert.Equal(r.Group.EndUT, r.Window.Stop);
                if (rel < 1100)
                {
                    // frm3-on-parking: a stay over more than one period (stock's full ellipse, no
                    // full-stay line); the plane change ahead is the one run leg.
                    Assert.True(r.Group.Rule == MapGroupRule.Orbit && r.RunLegs == 1 && r.RunArcs == 0, why);
                    Assert.True(r.StockFull && r.Arc.Draw == MapLineGroups.MapArcDraw.StockStay && !r.Arc.LogFullStay, why);
                }
                else if (rel < 3100)
                {
                    // frm3-on-short-stay: 1200 s stored under its 1958 s period, drawn whole.
                    Assert.True(r.Group.Rule == MapGroupRule.Orbit && r.RunLegs == 0 && r.RunArcs == 0, why);
                    Assert.True(r.Arc.Draw == MapLineGroups.MapArcDraw.StockStay && r.Arc.LogFullStay, why);
                    Assert.Equal("1200.0", F(r.Conic.endUT - r.Conic.startUT));
                }
                else if (rel < 3900)
                {
                    // frm3-on-transfer-burn: the transfer conic is the one run arc.
                    Assert.True(r.Group.Rule == MapGroupRule.Transfer && r.Group.Body == "Kerbin" && r.RunArcs == 1, why);
                    Assert.False(r.HasConic, why);
                }
                else if (rel < 9000)
                {
                    // frm3-on-transfer-coast: clipped from the head to the conic's end (the SOI
                    // change, the group's end); nothing of the Mun group is a run arc.
                    Assert.True(r.Group.Rule == MapGroupRule.Transfer && r.RunArcs == 0 && r.RunLegs == 0, why);
                    // The transfer conic is still selected for the draw pass, which draws it only
                    // on a frame its stock line is held (step 7): not a run arc.
                    Assert.True(r.HeadArcWaits == 1, why);
                    Assert.True(r.Arc.Draw == MapLineGroups.MapArcDraw.Sample && r.Arc.FromHead && !r.Arc.ToGroup, why);
                    Assert.Equal("16778.3", F(r.Arc.ToUT));
                }
                else if (rel < 20000)
                {
                    // frm3-in-mun-soi: the hyperbola clipped from the head; the capture is the run leg.
                    Assert.True(r.Group.Rule == MapGroupRule.Transfer && r.Group.Body == "Mun"
                        && r.RunLegs == 1 && r.RunArcs == 0, why);
                    Assert.True(r.Arc.Draw == MapLineGroups.MapArcDraw.Sample && r.Arc.FromHead && !r.Arc.ToGroup, why);
                    Assert.Equal("21771.6", F(r.Arc.ToUT));
                }
                else
                {
                    // frm3-on-mun-orbit: a stay stored over more than one period; nothing ahead.
                    Assert.True(r.Group.Rule == MapGroupRule.Orbit && r.Group.Body == "Mun"
                        && r.RunLegs == 0 && r.RunArcs == 0, why);
                    Assert.True(r.StockFull && r.Arc.Draw == MapLineGroups.MapArcDraw.StockStay && !r.Arc.LogFullStay, why);
                }
            }
        }

        // catches (3.1, 7.3, the RF-7M reading): the refly-a pod chain's grouped stop anywhere
        // but the impact (2348.55); today's reads Infinity (no orbit ahead), so the pin moves
        // from drawStop=Infinity to drawStop=2348.5 with nothing past the data to draw.
        [Fact]
        public void Step4_ReflyAPodChain_GroupedStopIsTheImpact()
        {
            FixtureTree f = LoadTree("refly-a-recorded-replay-scope", "47cea2fe7d9e4e9eb6a729a7e280cc41");
            MapLineGroup[] g = GroupsOf(LineOf(f.Map, "32ca55469ac1400da66fcebb3c791d65"));
            List<Recording> members = new[] { "32ca55469ac1400da66fcebb3c791d65", "8da7c2c2a6d84505b4bc121fdb9f528f" }
                .Select(id => f.Tree.Recordings[id]).OrderBy(r => r.StartUT).ToList();
            foreach (double head in new[] { 1500.0, 2250.0 })
            {
                RunWindows(members, g[MapLineGroups.Find(g, head)], head,
                    out var today, out var grouped, out _);
                output.WriteLine("refly-a head=" + F(head) + " today draw=" + today.Draw + " stop=" + F(today.Stop)
                    + " grouped draw=" + grouped.Draw + " stop=" + F(grouped.Stop));
                Assert.True(today.Draw);
                Assert.Equal(double.PositiveInfinity, today.Stop);
                Assert.True(grouped.Draw);
                Assert.True(grouped.FromProfile);
                Assert.Equal(2348.55, grouped.Stop, 2);
                Assert.Equal(head, grouped.From);
            }
        }

        // ------------------------------------------------------------------ synthetic shapes

        private const double LkoSma = 680000, LkoEcc = 0.005;
        private const double MunTransferSma = 6400000, MunTransferEcc = 0.894;

        private static RecordingSectionLine Line(PhasePlan plan, params Recording[] pieces)
            => RecordingSections.LineOfPlan(pieces[0].RecordingId, plan, "Kerbin", pieces);

        // catches (4.2, shape B): the analyzer's plane change not closing the parking group at
        // its last burn's end.
        [Fact]
        public void ShapeB_Synthetic_PlaneChangeClosesTheStay()
        {
            Recording r = new ProfilePiece("shape-b")
                .Cp(0, 3000, "Kerbin", 700000, 0.001)
                .Sec(SegmentEnvironment.ExoPropulsive, 3000, 3040).Engine(3000, 3040)
                .Cp(3040, 9000, "Kerbin", 700000, 0.001, inc: 6)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.001, 9000).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(r);
            MapLineGroup[] g = GroupsOf(Line(plan, r));
            Assert.True(g.Length == 2, MissionPhaseAnalyzerTests.Trace(plan) + " => " + Brief(g));
            Assert.Equal(3040, g[0].EndUT, 3);
            Assert.Equal("maneuver:PlaneChange", g[0].ClosedBy.ToString());
            Assert.True(g[0].HasStayElements && g[1].HasStayElements);
            // At 1000 the window reaches the burn's end; the burn leg ahead draws from its start.
            Assert.Equal(3040, MapLineGroups.ResolveMapDrawWindow(g[0], 1000, 0, 0).Stop, 3);
            MapLegClip burn = MapLineGroups.ResolveLegClip(g[0], true, false, 3000, 3040, 1000, double.NaN, double.NaN);
            Assert.True(burn.Draw);
            Assert.Equal(3000, burn.From, 3);
        }

        // catches (4.4, shape D): a hand-flown orbit with no elements, a deorbit maneuver and a
        // landing drawn as one group, or the orbit group reaching past the deorbit burn's start.
        [Fact]
        public void ShapeD_Synthetic_HandFlownOrbitThenDescent()
        {
            Recording r = new ProfilePiece("shape-d").StartsOn("Mun")
                .Sec(SegmentEnvironment.ExoBallistic, 0, 3800, "Mun", 20000, 20000)
                .Sec(SegmentEnvironment.ExoPropulsive, 3800, 3830, "Mun", 20000, 19900).Engine(3800, 3830)
                .Sec(SegmentEnvironment.ExoBallistic, 3830, 4130, "Mun", 19900, 6000)
                .Sec(SegmentEnvironment.Approach, 4130, 4430, "Mun", 6000, 3).Engine(4380, 4428)
                .Sec(SegmentEnvironment.SurfaceStationary, 4430, 4500, "Mun", 3, 3)
                .Ends(TerminalState.Landed).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(r);
            MapLineGroup[] g = GroupsOf(Line(plan, r));
            string why = MissionPhaseAnalyzerTests.Trace(plan) + " => " + Brief(g);
            output.WriteLine(why);
            Assert.True(g.Length == 3, why);
            Assert.Equal(MapGroupRule.Orbit, g[0].Rule);
            Assert.Equal(3800, g[0].EndUT, 3);
            Assert.False(g[0].HasStayElements, why);
            Assert.Equal(MapGroupRule.Fall, g[1].Rule);
            Assert.Equal(4430, g[1].EndUT, 3);
            // Q1 (b), the option taken: with no elements the traced line draws one lap of the
            // circle at the held 20 km ahead of the ghost; (a) would draw to the deorbit burn's start.
            RecordingOptimizer.BodyFacts mun = RecordingOptimizer.StockBodyFacts("Mun");
            double a = mun.Radius + 20000;
            Assert.Equal(2 * Math.PI * Math.Sqrt(a * a * a / mun.GravParameter), g[0].LapSeconds, 6);
            Assert.Equal(100 + g[0].LapSeconds, MapLineGroups.ResolveMapDrawWindow(g[0], 100, double.NaN, double.NaN).Stop, 6);
            Assert.Equal(3800, MapLineGroups.ResolveMapDrawWindow(g[0], 100, double.NaN, double.NaN,
                groupStop: (x, h) => MapLineGroups.UnknownShapeStayDrawStopUT(x, h, MapOwnerOption.A)).Stop, 3);
        }

        // catches (Q2's data, 2.3): an air pass's dips not exported, paired with the wrong exit,
        // or missing from its group; the draw stop not the next dip's exit (8.1 Q2 (b)).
        [Fact]
        public void AerobrakingCampaign_Synthetic_GroupHoldsItsDips()
        {
            Recording r = new ProfilePiece("ab").Cp(0, 1000, "Kerbin", 900000, 0.27)
                .Sec(SegmentEnvironment.Atmospheric, 1000, 1200, alt0: 70000, alt1: 55000)
                .Cp(1200, 3000, "Kerbin", 850000, 0.23)
                .Sec(SegmentEnvironment.Atmospheric, 3000, 3200, alt0: 70000, alt1: 56000)
                .Cp(3200, 5000, "Kerbin", 800000, 0.18)
                .Sec(SegmentEnvironment.Atmospheric, 5000, 5200, alt0: 70000, alt1: 57000)
                .Cp(5200, 7000, "Kerbin", 760000, 0.13)
                .Sec(SegmentEnvironment.ExoPropulsive, 7000, 7010, alt0: 100000, alt1: 100000).Engine(6999, 7009)
                .Cp(7010, 9000, "Kerbin", 780000, 0.05)
                .Ends(TerminalState.Orbiting, "Kerbin", 780000, 0.05, 9000).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(r);
            MapLineGroup[] g = GroupsOf(Line(plan, r));
            string why = MissionPhaseAnalyzerTests.Trace(plan) + " => " + Brief(g);
            output.WriteLine(why);
            MapLineGroup air = g.Single(x => x.Rule == MapGroupRule.AirPass);
            Assert.True(air.AirPasses.Select(p => p.EntryUT.ToString(CultureInfo.InvariantCulture) + "-"
                    + p.ExitUT.ToString(CultureInfo.InvariantCulture)).SequenceEqual(
                new[] { "1000-1200", "3000-3200", "5000-5200" }), why);
            Assert.All(g.Where(x => x != air), x => Assert.Empty(x.AirPasses));
            Assert.Equal(3200, MapLineGroups.ResolveMapDrawWindow(air, 1500, double.NaN, double.NaN).Stop, 6);
            Assert.Equal(air.EndUT, MapLineGroups.ResolveMapDrawWindow(air, 1500, double.NaN, double.NaN,
                groupStop: (x, h) => MapLineGroups.AirPassDrawStopUT(x, h, MapOwnerOption.A)).Stop, 6);
        }

        // catches (Q2's data): an entry paired with an exit before it, with an exit past the
        // next entry, or not with an exit placed in the next phase or a sub-phase; a pass
        // filed in a section other than the one its entry lies in.
        [Fact]
        public void LineAirPasses_PairsEachEntryWithTheNextExit()
        {
            var plan = new PhasePlan();
            var braking = new ProfilePhase { Kind = ProfilePhaseKind.Aerobraking, StartUT = 0, EndUT = 500, Body = "Kerbin" };
            braking.Events.Add(new ProfileEvent { Kind = ProfileEventKind.AtmosphereExit, UT = 50 });
            braking.Events.Add(new ProfileEvent { Kind = ProfileEventKind.Pass, UT = 300 });
            braking.Events.Add(new ProfileEvent { Kind = ProfileEventKind.Pass, UT = 100 });
            var flyby = new ProfilePhase { Kind = ProfilePhaseKind.AtmosphericFlyby, StartUT = 300, EndUT = 400, Body = "Kerbin" };
            flyby.Events.Add(new ProfileEvent { Kind = ProfileEventKind.AtmosphereExit, UT = 350 });
            braking.SubPhases.Add(flyby);
            var reentry = new ProfilePhase { Kind = ProfilePhaseKind.Reentry, StartUT = 500, EndUT = 900, Body = "Kerbin" };
            reentry.Events.Add(new ProfileEvent { Kind = ProfileEventKind.AtmosphereExit, UT = 200 });
            reentry.Events.Add(new ProfileEvent { Kind = ProfileEventKind.AtmosphereEntry, UT = 600 });
            reentry.Events.Add(new ProfileEvent { Kind = ProfileEventKind.Pass, UT = 700 });
            reentry.Events.Add(new ProfileEvent { Kind = ProfileEventKind.Pass, UT = 800 });
            reentry.Events.Add(new ProfileEvent { Kind = ProfileEventKind.AtmosphereExit, UT = 850 });
            reentry.Events.Add(new ProfileEvent { Kind = ProfileEventKind.Touchdown, UT = 890 });
            plan.Phases.Add(braking);
            plan.Phases.Add(reentry);
            string Show(IEnumerable<RecordingAirPass> ps)
                => string.Join(" ", ps.Select(p => p.EntryUT.ToString(CultureInfo.InvariantCulture) + "-"
                    + p.ExitUT.ToString(CultureInfo.InvariantCulture)));
            Assert.Equal("100-200 300-350 600-NaN 700-NaN 800-850", Show(RecordingSections.LineAirPasses(plan)));
            List<RecordingSection> sections = RecordingSections.SectionsOfPlan("l", plan, "Kerbin");
            Assert.Equal("100-200 300-350", Show(sections[0].AirPasses));
            Assert.Equal("600-NaN 700-NaN 800-850", Show(sections[1].AirPasses));
            Assert.Empty(RecordingSections.LineAirPasses(null));
        }

        // catches (4.4, 7.2): a hand-flown deorbit whose reentry is its own chain member drawn
        // as two groups, or the window from the first member stopping at the member edge.
        [Fact]
        public void HandFlownDeorbit_ReentryRowCut_DrawsBothMembersToTheGround()
        {
            Recording a = new ProfilePiece("deorbit-a")
                .Sec(SegmentEnvironment.ExoBallistic, 0, 2000, "Kerbin", 80000, 80000)
                .Sec(SegmentEnvironment.ExoPropulsive, 2000, 2030, "Kerbin", 80000, 79900).Engine(2000, 2030)
                .Sec(SegmentEnvironment.ExoBallistic, 2030, 2400, "Kerbin", 79900, 70000).Build();
            Recording b = new ProfilePiece("deorbit-b")
                .Sec(SegmentEnvironment.Atmospheric, 2400, 2800, "Kerbin", 70000, 0)
                .Sec(SegmentEnvironment.SurfaceStationary, 2800, 2850, "Kerbin", 0, 0)
                .Ends(TerminalState.Splashed).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(a, b);
            MapLineGroup[] g = GroupsOf(Line(plan, a, b));
            string why = MissionPhaseAnalyzerTests.Trace(plan) + " => " + Brief(g);
            output.WriteLine(why);
            MapLineGroup fall = g.Single(x => x.Rule == MapGroupRule.Fall);
            Assert.Equal(2000, fall.StartUT, 3);
            Assert.Equal(2800, fall.EndUT, 3);
            Assert.True(fall.StartUT < a.EndUT && fall.EndUT > b.StartUT, why);
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(fall, 2100, double.NaN, double.NaN);
            Assert.Equal(2800, w.Stop, 3);
        }

        // catches (2.3 Conics, G2b): a predicted conic of a piece that is not the last,
        // running on past the next piece's start (a prediction the next piece replaced with
        // what was flown), taken as the line's conic and cutting the stay.
        [Fact]
        public void PredictedConicOverlappingTheNextPiece_DoesNotCut()
        {
            Recording a = new ProfilePiece("stay-a").Cp(0, 3000, "Kerbin", 700000, 0.001).Build();
            Recording b = new ProfilePiece("stay-b").Cp(3000, 9000, "Kerbin", 700000, 0.001)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.001, 9000).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(a, b);
            OrbitSegment Seg(double t0, double t1, double sma, bool predicted) => new OrbitSegment
            {
                startUT = t0, endUT = t1, bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = 0.001,
                epoch = t0, isPredicted = predicted,
            };
            a.OrbitSegments = new List<OrbitSegment> { Seg(0, 2500, 700000, false), Seg(2500, 9000, 900000, true) };
            b.OrbitSegments = new List<OrbitSegment> { Seg(3000, 9000, 700000, false) };
            RecordingSectionLine line = Line(plan, a, b);
            List<OrbitSegment> conics = line.Sections.SelectMany(x => x.Conics).ToList();
            Assert.DoesNotContain(conics, c => c.isPredicted);
            Assert.Equal(new[] { 0.0, 3000.0 }, conics.Select(c => c.startUT).ToArray());
            MapLineGroup[] g = GroupsOf(line);
            string why = MissionPhaseAnalyzerTests.Trace(plan) + " => " + Brief(g);
            Assert.DoesNotContain(g, x => x.OpenedBy.Kind == MapGroupEdgeKind.Implicit);
            Assert.True(g.Count(x => x.Rule == MapGroupRule.Orbit) == 1, why);

            // The last piece's predicted tail stays the line's.
            b.OrbitSegments.Add(Seg(9000, 12000, 700000, true));
            Assert.Contains(Line(plan, a, b).Sections.SelectMany(x => x.Conics), c => c.isPredicted);
        }

        // catches (G1b on the analyzer's own edges): the launch group closing at the Profile's
        // Transfer edge (the injection's last burn's end).
        [Fact]
        public void Injection_Synthetic_LaunchGroupClosesAtTheFirstBurnStart()
        {
            Recording r = new ProfilePiece("inj").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 180, alt0: 100, alt1: 70000).Engine(4, 150)
                .Sec(SegmentEnvironment.ExoBallistic, 180, 200, alt0: 70000, alt1: 75000)
                .Sec(SegmentEnvironment.ExoPropulsive, 200, 220, alt0: 75000, alt1: 78000).Engine(199, 219)
                .Sec(SegmentEnvironment.ExoBallistic, 220, 260, alt0: 78000, alt1: 85000)
                .Sec(SegmentEnvironment.ExoPropulsive, 260, 270, alt0: 85000, alt1: 86000).Engine(259, 269)
                .Cp(270, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 9000).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(r);
            MapLineGroup[] g = GroupsOf(Line(plan, r));
            string why = MissionPhaseAnalyzerTests.Trace(plan) + " => " + Brief(g);
            Assert.True(g.Length == 3, why);
            Assert.Equal(MapGroupRule.Launch, g[0].Rule);
            Assert.Equal(199, g[0].EndUT, 3);
            Assert.Equal("maneuver:Injection", g[1].OpenedBy.ToString());
            Assert.Equal(5000, g[1].EndUT, 3);
            Assert.Equal("Mun", g[2].Body);
        }

        // catches (7.3): the FRM-3 sequence (ascent, circularization, parking orbit over a
        // period, plane change, a short second parking orbit, transfer, Mun hyperbola, capture,
        // Mun orbit) read by the real analyzer into other groups than the lane's marks assume.
        // Hand-built sections; the injected preset's own reading is
        // SyntheticRecordingTests.ProfileSectionsMap_ProfileReadsTheIntendedSections.
        [Fact]
        public void ProfileSectionsSequence_HandBuilt_ReadsTheIntendedSections()
        {
            Recording r = new ProfilePiece("profile-sections-map").Launch()
                .Sec(SegmentEnvironment.SurfaceStationary, 0, 5)
                .Sec(SegmentEnvironment.Atmospheric, 5, 150, alt0: 100, alt1: 70000).Engine(4, 150)
                .Sec(SegmentEnvironment.ExoBallistic, 150, 180, alt0: 70000, alt1: 80000)
                .Sec(SegmentEnvironment.ExoPropulsive, 180, 210, alt0: 80000, alt1: 80000).Engine(180, 210)
                .Cp(210, 2500, "Kerbin", 700000, 0.001)
                .Sec(SegmentEnvironment.ExoPropulsive, 2500, 2530, alt0: 100000, alt1: 100000).Engine(2500, 2530)
                .Cp(2530, 3730, "Kerbin", 700000, 0.001, inc: 6)
                .Sec(SegmentEnvironment.ExoPropulsive, 3730, 3870, alt0: 100000, alt1: 100000).Engine(3730, 3870)
                .Cp(3870, 20000, "Kerbin", MunTransferSma, MunTransferEcc, inc: 6)
                .Cp(20000, 25000, "Mun", -500000, 1.7)
                .Sec(SegmentEnvironment.ExoPropulsive, 25000, 25030, "Mun", 50000, 50000).Engine(25000, 25030)
                .Cp(25030, 35000, "Mun", 350000, 0.01)
                .Ends(TerminalState.Orbiting, "Mun", 350000, 0.01, 35000).Build();
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(r);
            MapLineGroup[] g = GroupsOf(Line(plan, r));
            string why = MissionPhaseAnalyzerTests.Trace(plan) + " => " + Brief(g);
            output.WriteLine(why);
            AssertGroups(g,
                "Launch Kerbin 0.0 210.0",
                "Orbit Kerbin 210.0 2530.0",
                "Orbit Kerbin 2530.0 3730.0",
                "Transfer Kerbin 3730.0 20000.0",
                "Transfer Mun 20000.0 25030.0",
                "Orbit Mun 25030.0 35000.0");
            Assert.Equal("maneuver:PlaneChange", g[1].ClosedBy.ToString());
            Assert.Equal("maneuver:Transfer", g[2].ClosedBy.ToString());
            Assert.Equal("soi", g[3].ClosedBy.ToString());
            Assert.Equal("maneuver:Capture", g[4].ClosedBy.ToString());
            Assert.All(new[] { g[1], g[2], g[5] }, x => Assert.True(x.HasStayElements, x.ToString()));
        }

        // ------------------------------------------------------------------ fixture sweep

        // catches: on any committed fixture line, groups that do not tile (gap, overlap, out of
        // order), a group outside the line's span, a build that is not deterministic, or a
        // line that falls back for a reason other than EVA / no section. Prints the sweep table.
        [Fact]
        public void EveryFixtureLine_GroupsTileDeterministically()
        {
            int lines = 0, grouped = 0;
            var byRule = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var byFallback = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var problems = new List<string>();
            var notes = new StringBuilder();
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                    .GroupBy(t => t.Id).Select(x => x.First()).ToList();
                ConfigNode scen = MissionProfileFixtureTests.ScenarioNode(fixture);
                List<RecordingSupersedeRelation> rels = MissionProfileFixtureTests.LoadSupersedes(scen);
                HashSet<string> effective = rels.Count > 0 ? MissionProfileFixtureTests.EffectiveIds(trees, rels) : null;
                foreach (RecordingTree t in trees)
                {
                    RecordingSectionMap map = RecordingSections.BuildForTree(
                        RecordingSectionLookupTests.FixtureRequest(trees, t, effective, rels));
                    foreach (RecordingSectionLine line in map.ByRecording.Values.Where(s => s.Line != null)
                                 .Select(s => s.Line).Distinct())
                    {
                        lines++;
                        string at = fixture + "/" + line.LineId;
                        MapLineGroup[] g = MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why);
                        string again = Brief(MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why2));
                        if (Brief(g) != again || why != why2) problems.Add(at + ": not deterministic");
                        if (why != null)
                        {
                            byFallback.TryGetValue(why, out int n);
                            byFallback[why] = n + 1;
                            bool expected = (why == MapGroupFallback.Eva && line.IsEva)
                                || (why == MapGroupFallback.Empty && line.Sections.Count == 0);
                            if (!expected) problems.Add(at + ": fallback " + why);
                            continue;
                        }
                        grouped++;
                        for (int i = 0; i < g.Length; i++)
                        {
                            string k = g[i].Rule.ToString();
                            byRule.TryGetValue(k, out int n);
                            byRule[k] = n + 1;
                            if (!(g[i].EndUT > g[i].StartUT)) problems.Add(at + ": empty group " + g[i]);
                            if (i > 0 && g[i].StartUT != g[i - 1].EndUT) problems.Add(at + ": gap/overlap at " + g[i]);
                            if (g[i].StartUT < line.LineStartUT - 1e-6 || g[i].EndUT > line.LineEndUT + 1e-6)
                                problems.Add(at + ": outside the line " + g[i]);
                            if (g[i].Rule == MapGroupRule.Orbit && g[i].StartOrbit.Kind == ProfileOrbitKind.Falling)
                                notes.AppendLine("  orbit group starting falling: " + at + " " + g[i]);
                            if (g[i].OpenedBy.Kind == MapGroupEdgeKind.Implicit)
                                notes.AppendLine("  implicit cut: " + at + " " + g[i]);
                            if (g[i].Rule == MapGroupRule.Orbit && !g[i].HasStayElements)
                                notes.AppendLine("  unknown-shape stay (Q1): " + at + " " + g[i] + " lap="
                                    + g[i].LapSeconds.ToString("F1", CultureInfo.InvariantCulture));
                            if (g[i].Rule == MapGroupRule.AirPass || g[i].AirPasses.Count > 0)
                                notes.AppendLine("  air pass (Q2): " + at + " " + g[i] + " dips=" + string.Join(",",
                                    g[i].AirPasses.Select(p => p.EntryUT.ToString("F1", CultureInfo.InvariantCulture) + "-"
                                        + p.ExitUT.ToString("F1", CultureInfo.InvariantCulture))));
                        }
                        if (g[0].StartUT != line.Sections[0].StartUT
                            || g[g.Length - 1].EndUT != line.Sections[line.Sections.Count - 1].EndUT)
                            problems.Add(at + ": groups do not span the sections");
                        if (Array.FindIndex(g, x => x.IsLast) != g.Length - 1) problems.Add(at + ": IsLast");
                    }
                }
            }
            output.WriteLine("lines=" + lines + " grouped=" + grouped);
            foreach (var kv in byRule) output.WriteLine("  groups " + kv.Key + "=" + kv.Value);
            foreach (var kv in byFallback) output.WriteLine("  fallback " + kv.Key + "=" + kv.Value);
            output.WriteLine(notes.ToString());
            Assert.True(lines >= 100, "lines=" + lines);
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }
    }
}
