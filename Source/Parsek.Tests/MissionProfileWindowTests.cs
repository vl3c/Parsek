using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using Parsek.UI.Gallery;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The Mission Profile window's pure halves (docs/dev/design-mission-profile.md sections
    /// 2.2 to 2.5, 6, 7 and 11.3): title, first-open rect and floor, collapse visibility, the
    /// rebuild signature, the effective id set, the career sum, the orange Spent rule, the
    /// deleted-tree close, the two gallery states over the real builder, the seam's target
    /// parse, and the source wiring of the Profile button and the window.
    /// </summary>
    [Collection("Sequential")]
    public class MissionProfileWindowTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        public MissionProfileWindowTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
        }

        // ------------------------------------------------------------------ title, rect

        [Fact]
        public void Title_NamesTheMission_OrIsTheBarePrefix()
        {
            Assert.Equal("Parsek - Profile: Kerbal X", MissionProfileWindowUI.BuildWindowTitle("Kerbal X"));
            Assert.Equal("Parsek - Profile", MissionProfileWindowUI.BuildWindowTitle(null));
            Assert.Equal("Parsek - Profile", MissionProfileWindowUI.BuildWindowTitle(""));
        }

        // catches: the Profile opening exactly over the Log (design 2.2: 80 px down / right of
        // the Log's first-open rect), or at another size.
        [Fact]
        public void DefaultRect_CascadesEightyPixelsFromTheLog_AtTheProfileSize()
        {
            var main = new Rect(10, 20, 300, 400);
            Rect log = StructureListWindowUI.DefaultWindowRect(main, false);
            Rect profile = MissionProfileWindowUI.DefaultWindowRect(main);
            Assert.Equal(log.x + 80f, profile.x);
            Assert.Equal(log.y + 80f, profile.y);
            Assert.Equal(1160f, profile.width);
            Assert.Equal(640f, profile.height);
            Assert.Equal(480f, MissionProfileWindowUI.MinWindowWidth);
            Assert.Equal(160f, MissionProfileWindowUI.MinWindowHeight);
        }

        // ------------------------------------------------------------------ collapse

        private static MissionProfileRow R(string key, string parent)
            => new MissionProfileRow { Key = key, ParentKey = parent, HasCaret = true };

        // catches: a collapsed row hiding itself (its caret is how it reopens), a grandchild
        // left visible under a collapsed grandparent, or a sibling hidden.
        [Fact]
        public void VisibleRows_HideEveryDescendantOfACollapsedRow_ButNotTheRowItself()
        {
            var rows = new List<MissionProfileRow>
            {
                R("summary", null), R("line", null), R("phase1", "line"), R("ev1", "phase1"),
                R("phase2", "line"), R("ev2", "phase2"),
            };
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, MissionProfileWindowUI.VisibleRowIndices(rows, k => false));
            Assert.Equal(new[] { 0, 1, 2, 4, 5 },
                MissionProfileWindowUI.VisibleRowIndices(rows, k => k == "phase1"));
            Assert.Equal(new[] { 0, 1 }, MissionProfileWindowUI.VisibleRowIndices(rows, k => k == "line"));
            // A parent key that names no row (a malformed model) hides nothing.
            rows.Add(R("orphan", "missing"));
            Assert.Contains(6, MissionProfileWindowUI.VisibleRowIndices(rows, k => k == "missing"));
            // Null tolerated.
            Assert.Empty(MissionProfileWindowUI.VisibleRowIndices(null, k => false));
        }

        // catches: a caret drawn on a row nothing hangs under (a phase with no events, a line
        // header with nothing below it), where a click folds nothing (owner report 2026-12-09),
        // or a caret dropped from a row that does have children.
        [Fact]
        public void DropChildlessCarets_KeepsCaretsOnlyWhereRowsHangUnder()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            var rows = new List<MissionProfileRow>
            {
                R("summary", null), R("fact", "summary"), R("line", null), R("phase1", "line"),
                R("ev1", "phase1"), R("phase2", "line"), R("lonely", null),
            };
            rows[5].StartsCollapsed = true;
            Assert.Equal(4, MissionProfileBuilder.DropChildlessCarets(rows));
            Assert.Equal(new[] { "summary", "line", "phase1" },
                rows.Where(r => r.HasCaret).Select(r => r.Key).ToArray());
            Assert.False(rows[5].StartsCollapsed);
            Assert.Contains(lines, l => l.Contains("[Profile]")
                && l.Contains("Profile rows: dropped 4 caret(s) on rows with no children"));
            // A second pass finds nothing left to drop; null tolerated.
            Assert.Equal(0, MissionProfileBuilder.DropChildlessCarets(rows));
            Assert.Equal(0, MissionProfileBuilder.DropChildlessCarets(null));
        }

        // catches: the gallery Mun Return (the GUI-4 state the lane's caret clause reads) no
        // longer building a childless row, which would red that clause with no defect behind it.
        [Fact]
        public void GalleryMunReturn_DropsAtLeastOneChildlessCaret()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionProfile p = GuiMockProfileStates.BuildMunReturn();
            Assert.Contains(lines, l => l.Contains("[Parsek][VERBOSE][Profile] Profile rows: dropped ")
                && l.Contains(" caret(s) on rows with no children"));
            var parents = new HashSet<string>(p.Rows.Where(r => r.ParentKey != null).Select(r => r.ParentKey));
            Assert.All(p.Rows, r => Assert.Equal(parents.Contains(r.Key ?? ""), r.HasCaret));
        }

        // catches: a cyclic ParentKey chain spinning the draw forever.
        [Fact]
        public void VisibleRows_ACycleTerminates()
        {
            var rows = new List<MissionProfileRow> { R("a", "b"), R("b", "a") };
            Assert.Equal(new[] { 0, 1 }, MissionProfileWindowUI.VisibleRowIndices(rows, k => false));
        }

        // catches: a caret click not flipping, not logging, or a gallery open leaving the
        // seam's row count / target mode stale.
        [Fact]
        public void GalleryOpen_ThenCaretToggle_FlipsAndLogs()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            var window = new MissionProfileWindowUI(null, null);
            Assert.Equal("None", window.TargetModeForTesting);
            MissionProfile p = GuiMockProfileStates.BuildMunReturn();
            window.OpenWithGalleryProfile("Mun Return", p);
            Assert.True(window.IsOpen);
            Assert.Equal(p.Rows.Count, window.StepCountForTesting);
            Assert.Equal("Mission", window.TargetModeForTesting);
            string lineKey = p.Rows.First(r => r.Kind == MissionProfileRowKind.Line).Key;
            Assert.True(window.ToggleCollapsed(lineKey));
            Assert.Contains(lines, l => l.Contains("[UI]") && l.Contains("Profile window caret:")
                && l.Contains("collapsed=True") && l.Contains("visibleRows=5/" + p.Rows.Count));
            Assert.False(window.ToggleCollapsed(lineKey));
            Assert.Contains(lines, l => l.Contains("collapsed=False"));
        }

        // ------------------------------------------------------------------ burn groups

        // Three short burns 20 s apart in one orbit, with the game's delta-v readout at each.
        private static MissionProfile BuildThreeTrimBurns(Func<double, string> gameTime = null)
        {
            const double lko = 680000, ecc = 0.005;
            Recording rec = new GuiMockProfileStates.PieceInputs("trim", "Trim", 2001)
                .Cp(0, 2000, "Kerbin", lko, ecc)
                .Sec(SegmentEnvironment.ExoPropulsive, 2000, 2010, "Kerbin", 80000, 80000).Engine(1999.5, 2009.5)
                .Cp(2010, 2030, "Kerbin", lko, ecc)
                .Sec(SegmentEnvironment.ExoPropulsive, 2030, 2035, "Kerbin", 80000, 80000).Engine(2029.5, 2034.5)
                .Cp(2035, 2055, "Kerbin", lko, ecc)
                .Sec(SegmentEnvironment.ExoPropulsive, 2055, 2058, "Kerbin", 80000, 80000).Engine(2054.5, 2057.5)
                .Cp(2058, 4000, "Kerbin", lko, ecc)
                .Ends(TerminalState.Orbiting, null)
                .Dv(1999.5, DeltaVTrigger.BurnStart, 900).Dv(2009.5, DeltaVTrigger.BurnEnd, 880)
                .Dv(2029.5, DeltaVTrigger.BurnStart, 880).Dv(2034.5, DeltaVTrigger.BurnEnd, 870)
                .Dv(2054.5, DeltaVTrigger.BurnStart, 870).Dv(2057.5, DeltaVTrigger.BurnEnd, 865)
                .Build();
            var tree = new RecordingTree { Id = "trim-tree", RootRecordingId = rec.RecordingId, TreeName = "Trim" };
            tree.Recordings[rec.RecordingId] = rec;
            return MissionProfileBuilder.BuildProfile(new MissionProfileRequest
            {
                Mission = new Mission("trim-m", tree.Id, "Trim"),
                Tree = tree,
                BodyFacts = MissionProfileBuilder.StockBodyFacts,
                DateFormatter = ut => "UT " + ut.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                GameTimeFormatter = gameTime,
            });
        }

        // catches: back-to-back burns of one kind each drawing their own row (the Profile's
        // "Burn, Burn, Burn" flood) instead of one closed group row over them, and the group
        // row's numbers not adding its burns up.
        [Fact]
        public void BurnsOfOneKind_CloseTogether_AreOneClosedGroupRow()
        {
            MissionProfile p = BuildThreeTrimBurns();
            foreach (MissionProfileRow r in p.Rows)
                output.WriteLine(r.Depth + " " + r.Element + " | " + r.Time + " | " + r.Duration + " | " + r.Spent
                                 + " | " + r.Left + " | " + r.Key + " <- " + r.ParentKey);
            MissionProfileRow group = p.Rows.Single(r => r.StartsCollapsed);
            Assert.True(group.HasCaret);
            Assert.Equal(ProfileEventKind.Burn, group.EventKind);
            Assert.EndsWith("(3)", group.Element);
            List<MissionProfileRow> burns = p.Rows.Where(r => r.ParentKey == group.Key).ToList();
            Assert.Equal(3, burns.Count);
            Assert.All(burns, b => Assert.Equal(group.Depth + 1, b.Depth));
            Assert.Equal(burns[0].Time, group.Time);
            Assert.Equal("18s", group.Duration);
            Assert.Equal("35", group.Spent);
            Assert.Equal("865", group.Left);
            Assert.Equal(burns[2].Result, group.Result);
            Assert.Contains("Open it to see each burn", group.Hover);
            // The group row's result is its last burn's, and the hover says that orbit.
            Assert.Contains("Open it to see each burn. Orbit after: Ap ", group.Hover);
            Assert.Empty(MissionProfileFixtureTests.MissingFromHover(group));

            // The window shows the group closed: its burns stay hidden until the caret opens it.
            HashSet<string> starts = MissionProfileWindowUI.StartsCollapsedKeysOf(p.Rows);
            List<int> visible = MissionProfileWindowUI.VisibleRowIndices(p.Rows,
                k => MissionProfileWindowUI.IsCollapsed(false, starts.Contains(k)));
            Assert.Contains(p.Rows.IndexOf(group), visible);
            Assert.DoesNotContain(visible, i => p.Rows[i].ParentKey == group.Key);
            visible = MissionProfileWindowUI.VisibleRowIndices(p.Rows,
                k => MissionProfileWindowUI.IsCollapsed(k == group.Key, starts.Contains(k)));
            Assert.Equal(3, visible.Count(i => p.Rows[i].ParentKey == group.Key));
        }

        // catches: a caret click on a group that starts closed reporting the wrong state.
        [Fact]
        public void GroupCaret_StartsClosed_AndTheFirstClickOpensIt()
        {
            var window = new MissionProfileWindowUI(null, null);
            MissionProfile p = BuildThreeTrimBurns();
            window.OpenWithGalleryProfile("Trim", p);
            string groupKey = p.Rows.Single(r => r.StartsCollapsed).Key;
            int closed = window.StepCountForTesting;
            Assert.False(window.ToggleCollapsed(groupKey));
            Assert.True(window.ToggleCollapsed(groupKey));
            Assert.Equal(closed, window.StepCountForTesting);
        }

        // catches: the hover losing the row's game date and time (the player had to dig
        // through the Timeline for a touchdown's calendar time).
        [Fact]
        public void EveryTimedRowHover_LeadsWithTheGameTime()
        {
            MissionProfile p = BuildThreeTrimBurns(ut => "GT" + ut.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            foreach (MissionProfileRow r in p.Rows)
            {
                if (r.Kind == MissionProfileRowKind.Summary || r.Kind == MissionProfileRowKind.SummaryFact) continue;
                Assert.StartsWith("GT" + Math.Floor(r.UT + 0.5).ToString(System.Globalization.CultureInfo.InvariantCulture)
                                  + " - ", r.Hover);
            }
            Assert.DoesNotContain(BuildThreeTrimBurns().Rows, r => r.Hover.StartsWith("GT", StringComparison.Ordinal));
        }

        [Fact]
        public void BurnRunLength_StopsAtAnotherKind_AGap_OrAnInterleavedRow()
        {
            ProfileEvent B(double ut, double end, ProfileBurnKind kind = ProfileBurnKind.Landing, bool floor = true)
                => new ProfileEvent { Kind = ProfileEventKind.Burn, UT = ut, EndUT = end, BurnKind = kind, FloorBurn = floor };
            var events = new List<ProfileEvent>
            {
                B(0, 10), B(40, 45), B(160, 170), // 30 s, 115 s
                B(300, 310),                      // 130 s: a new group
                B(320, 330, ProfileBurnKind.Unknown, false),
                new ProfileEvent { Kind = ProfileEventKind.Touchdown, UT = 400 },
            };
            double inf = double.PositiveInfinity;
            Assert.Equal(3, MissionProfileBuilder.BurnRunLength(events, 0, inf, inf));
            Assert.Equal(1, MissionProfileBuilder.BurnRunLength(events, 3, inf, inf));
            Assert.Equal(1, MissionProfileBuilder.BurnRunLength(events, 5, inf, inf));
            // A sub-phase or another mission's dock between two burns ends the group.
            Assert.Equal(1, MissionProfileBuilder.BurnRunLength(events, 0, 20, inf));
            Assert.Equal(2, MissionProfileBuilder.BurnRunLength(events, 0, inf, 100));
        }

        [Fact]
        public void BurnGroupLabel_IsThePluralWithTheCount()
        {
            Assert.Equal("Landing burns (4)", ProfileLabels.BurnGroupLabel(ProfileBurnKind.Landing, 4));
            Assert.Equal("Burns (3)", ProfileLabels.BurnGroupLabel(ProfileBurnKind.Unknown, 3));
            Assert.Equal("Corrections (2)", ProfileLabels.BurnGroupLabel(ProfileBurnKind.Correction, 2));
            Assert.Equal("Landing burns (4): 1m 8s of engine time over 2m 58s, 211 m/s spent. Open it to see each burn.",
                ProfileLabels.BurnGroupHover("Landing burns (4)", 4, 68, 178, "211"));
        }

        // catches: the removed result column coming back into the window, or its width taken from
        // the Element column (owner report 2026-12-21).
        [Fact]
        public void Window_DrawsNoResultColumn()
        {
            string source = SourceScanText.ReadCode(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "UI", "MissionProfileWindowUI.cs")));
            Assert.DoesNotContain("Orbit / result", source);
            Assert.DoesNotContain("ColW_Result", source);
            Assert.DoesNotContain("row.Result", source);
            Assert.Contains("GUILayout.Label(\"Element\", header, GUILayout.ExpandWidth(true))", source);
        }

        // The gallery's Mun return reads the same way: nothing of a result is lost to the hover.
        [Fact]
        public void GalleryMunReturn_HoversSayEveryResult()
        {
            Assert.All(GuiMockProfileStates.BuildMunReturn().Rows, r => Assert.True(
                MissionProfileFixtureTests.MissingFromHover(r).Length == 0, r.Element + " | " + r.Result + " | " + r.Hover));
        }

        [Fact]
        public void CollapseKey_IsScopedByMission()
        {
            Assert.NotEqual(MissionProfileWindowUI.CollapseKey("m1", "line"),
                MissionProfileWindowUI.CollapseKey("m2", "line"));
            Assert.StartsWith(MissionProfileWindowUI.CollapseKey("m1", ""),
                MissionProfileWindowUI.CollapseKey("m1", "phase"), StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ signature

        // catches: a rebuild missed when any input the profile reads moves (design 6), or a
        // rebuild every frame because the include set's order changed.
        [Fact]
        public void ChangeSignature_MovesWithEveryInput_AndIgnoresIncludeOrder()
        {
            var keys = new List<string> { "a", "b" };
            int baseSig = MissionProfileWindowUI.ComputeChangeSignature(1, 1, true, "M", keys, 1, GameCalendar.StockKerbin);
            Assert.Equal(baseSig, MissionProfileWindowUI.ComputeChangeSignature(1, 1, true, "M",
                new List<string> { "b", "a" }, 1, GameCalendar.StockKerbin));
            Assert.NotEqual(baseSig, MissionProfileWindowUI.ComputeChangeSignature(2, 1, true, "M", keys, 1, GameCalendar.StockKerbin));
            Assert.NotEqual(baseSig, MissionProfileWindowUI.ComputeChangeSignature(1, 2, true, "M", keys, 1, GameCalendar.StockKerbin));
            Assert.NotEqual(baseSig, MissionProfileWindowUI.ComputeChangeSignature(1, 1, false, "M", keys, 1, GameCalendar.StockKerbin));
            Assert.NotEqual(baseSig, MissionProfileWindowUI.ComputeChangeSignature(1, 1, true, "N", keys, 1, GameCalendar.StockKerbin));
            Assert.NotEqual(baseSig, MissionProfileWindowUI.ComputeChangeSignature(1, 1, true, "M",
                new List<string> { "a" }, 1, GameCalendar.StockKerbin));
            Assert.NotEqual(baseSig, MissionProfileWindowUI.ComputeChangeSignature(1, 1, true, "M", keys, 2, GameCalendar.StockKerbin));
            // The calendar setting (Kerbin to Earth) re-splits the Time cells.
            Assert.NotEqual(baseSig, MissionProfileWindowUI.ComputeChangeSignature(1, 1, true, "M", keys, 1, GameCalendar.StockEarth));
            Assert.NotEqual(StructureListWindowUI.ComputeChangeSignature(1, true, "M", keys, 1, GameCalendar.StockKerbin),
                StructureListWindowUI.ComputeChangeSignature(1, true, "M", keys, 1, GameCalendar.StockEarth));
        }

        [Fact]
        public void DeletedTree_ClosesTheWindow_AGalleryMockNever()
        {
            Assert.True(MissionProfileWindowUI.ShouldCloseForDeletedTree("t1", false));
            Assert.False(MissionProfileWindowUI.ShouldCloseForDeletedTree("t1", true));
            Assert.False(MissionProfileWindowUI.ShouldCloseForDeletedTree(null, false));
        }

        // ------------------------------------------------------------------ inputs

        // catches: the effective id set dropping a recording nothing supersedes, keeping a
        // superseded one, or keeping a NotCommitted provisional (design 5).
        [Fact]
        public void EffectiveIds_DropSupersededAndNotCommitted()
        {
            var tree = new RecordingTree { Id = "t" };
            tree.Recordings["old"] = new Recording { RecordingId = "old" };
            tree.Recordings["fork"] = new Recording { RecordingId = "fork" };
            tree.Recordings["prov"] = new Recording { RecordingId = "prov", MergeState = MergeState.NotCommitted };
            var supersedes = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = "old", NewRecordingId = "fork" },
            };
            HashSet<string> ids = MissionProfileWindowUI.EffectiveRecordingIdsOf(tree, supersedes);
            Assert.Equal(new[] { "fork" }, ids.OrderBy(x => x).ToArray());
            Assert.Equal(new[] { "fork", "old" },
                MissionProfileWindowUI.EffectiveRecordingIdsOf(tree, null).OrderBy(x => x).ToArray());
            Assert.Empty(MissionProfileWindowUI.EffectiveRecordingIdsOf(null, supersedes));
        }

        // catches: a career result of another mission counted, a spending added as an
        // earning, or Known set with nothing matched.
        [Fact]
        public void Career_SumsOnlyTheMissionsTaggedRows_WithSigns()
        {
            var actions = new List<GameAction>
            {
                new GameAction { Type = GameActionType.ScienceEarning, RecordingId = "a", ScienceAwarded = 12.5f },
                new GameAction { Type = GameActionType.FundsEarning, RecordingId = "a", FundsAwarded = 1000f },
                new GameAction { Type = GameActionType.FundsSpending, RecordingId = "b", FundsSpent = 300f },
                new GameAction { Type = GameActionType.ReputationEarning, RecordingId = "a", NominalRep = 5f },
                new GameAction { Type = GameActionType.ReputationPenalty, RecordingId = "a", NominalPenalty = 2f },
                new GameAction { Type = GameActionType.ScienceEarning, RecordingId = "other", ScienceAwarded = 99f },
                new GameAction { Type = GameActionType.KerbalHire, RecordingId = "a" },
            };
            MissionProfileCareerTotals t = MissionProfileWindowUI.SumCareer(actions, new HashSet<string> { "a", "b" });
            Assert.True(t.Known);
            Assert.Equal(12.5, t.Science, 3);
            Assert.Equal(700, t.Funds, 3);
            Assert.Equal(3, t.Reputation, 3);
            Assert.False(MissionProfileWindowUI.SumCareer(actions, new HashSet<string> { "none" }).Known);
            Assert.False(MissionProfileWindowUI.SumCareer(null, new HashSet<string> { "a" }).Known);
        }

        // catches: a main phase drawn in the body style (owner, 2026-12-03: "all main profile
        // sections should be in bold text"), or a sub-phase or an event drawn bold with it.
        [Fact]
        public void StrongRows_AreTheSummary_TheLines_AndEachLinesMainPhases()
        {
            string line = MissionProfileBuilder.LineKeyPrefix + "rec1";
            Assert.True(MissionProfileWindowUI.IsStrongRow(new MissionProfileRow { Kind = MissionProfileRowKind.Summary }));
            Assert.True(MissionProfileWindowUI.IsStrongRow(new MissionProfileRow { Kind = MissionProfileRowKind.Line, Key = line }));
            Assert.True(MissionProfileWindowUI.IsStrongRow(
                new MissionProfileRow { Kind = MissionProfileRowKind.Phase, Key = "phase:rec1:Orbit:628.0", ParentKey = line }));
            // A flyby inside a transfer hangs under the transfer's row.
            Assert.False(MissionProfileWindowUI.IsStrongRow(
                new MissionProfileRow { Kind = MissionProfileRowKind.Phase, Key = "phase:rec1:Flyby:900.0", ParentKey = "phase:rec1:Transfer:700.0" }));
            Assert.False(MissionProfileWindowUI.IsStrongRow(new MissionProfileRow { Kind = MissionProfileRowKind.Phase }));
            Assert.False(MissionProfileWindowUI.IsStrongRow(new MissionProfileRow { Kind = MissionProfileRowKind.Event, ParentKey = line }));
            Assert.False(MissionProfileWindowUI.IsStrongRow(new MissionProfileRow { Kind = MissionProfileRowKind.SummaryFact, ParentKey = "summary" }));
            Assert.False(MissionProfileWindowUI.IsStrongRow(new MissionProfileRow { Kind = MissionProfileRowKind.Empty }));
            Assert.False(MissionProfileWindowUI.IsStrongRow(null));
        }

        // catches: the builder's phase rows no longer hanging under a line key, so that the
        // window's bold rule finds no main phase in a real profile.
        [Fact]
        public void Gallery_MunReturn_EveryMainPhaseIsStrong_NoEventIs()
        {
            MissionProfile p = GuiMockProfileStates.BuildMunReturn();
            var lineKeys = new HashSet<string>(p.Rows.Where(r => r.Kind == MissionProfileRowKind.Line).Select(r => r.Key));
            List<MissionProfileRow> main = p.Rows.Where(r => r.Kind == MissionProfileRowKind.Phase && lineKeys.Contains(r.ParentKey)).ToList();
            Assert.NotEmpty(main);
            Assert.All(main, r => Assert.True(MissionProfileWindowUI.IsStrongRow(r), r.Element));
            List<MissionProfileRow> events = p.Rows.Where(r => r.Kind == MissionProfileRowKind.Event).ToList();
            Assert.NotEmpty(events);
            Assert.All(events, r => Assert.False(MissionProfileWindowUI.IsStrongRow(r), r.Element));
        }

        // catches: an empty or "-" Spent cell drawn orange, or a figure left white (design 2.3).
        [Fact]
        public void SpentIsOrange_OnlyWithAFigure()
        {
            Assert.True(MissionProfileWindowUI.DrawsSpentInOrange(new MissionProfileRow { HasSpent = true, Spent = "~862" }));
            Assert.True(MissionProfileWindowUI.DrawsSpentInOrange(new MissionProfileRow { HasSpent = true, Spent = "862" }));
            Assert.False(MissionProfileWindowUI.DrawsSpentInOrange(new MissionProfileRow { HasSpent = false, Spent = "-" }));
            Assert.False(MissionProfileWindowUI.DrawsSpentInOrange(new MissionProfileRow { HasSpent = true, Spent = "" }));
            Assert.False(MissionProfileWindowUI.DrawsSpentInOrange(null));
        }

        // ------------------------------------------------------------------ gallery states

        // catches: the Mun return state no longer reading as a Mun return through the real
        // analyzer (a builder change would silently photograph something else), or reading
        // with no orange Spent.
        [Fact]
        public void Gallery_MunReturn_ReadsLaunchToRecovery_ThroughTheRealBuilder()
        {
            MissionProfile p = GuiMockProfileStates.BuildMunReturn();
            foreach (MissionProfileRow r in p.Rows) output.WriteLine(MissionProfileFixtureTests.Row(r));
            Assert.False(p.IsEmpty);
            List<ProfilePhaseKind> kinds = p.Rows.Where(r => r.Kind == MissionProfileRowKind.Phase && r.PhaseKind.HasValue)
                .Select(r => r.PhaseKind.Value).ToList();
            Assert.Contains(ProfilePhaseKind.Ascent, kinds);
            Assert.Contains(ProfilePhaseKind.Transfer, kinds);
            Assert.Contains(ProfilePhaseKind.Reentry, kinds);
            Assert.True(kinds.Count(k => k == ProfilePhaseKind.Orbit) >= 2, string.Join(",", kinds));
            Assert.Contains(p.Rows, MissionProfileWindowUI.DrawsSpentInOrange);
            Assert.Equal(MissionProfileRowKind.Summary, p.Rows[0].Kind);
            Assert.Equal(0, p.Unclassified);
        }

        [Fact]
        public void Gallery_Empty_IsTheOneEmptyRow()
        {
            MissionProfile p = GuiMockProfileStates.BuildEmpty();
            Assert.True(p.IsEmpty);
            MissionProfileRow row = Assert.Single(p.Rows);
            Assert.Equal(MissionProfileRowKind.Empty, row.Kind);
            Assert.Equal("This mission has no recorded flight.", row.Element);
        }

        [Fact]
        public void Gallery_StatesAreFiledUnderTheProfileWindow()
        {
            List<GuiMockState> states = GuiMockCatalogue.ForWindow(GuiMockSession.ProfileWindow);
            Assert.Equal(new[] { "profile.mission.mun-return", "profile.mission.empty" },
                states.Select(s => s.Id).ToArray());
            Assert.Equal(TestCommandUiAction.ProfileWindow, GuiMockSession.ProfileWindow);
            foreach (GuiMockState s in states)
                Assert.NotEmpty(GuiMockWitness.Covered(s.Build(), s.Tab, s.Covers));
        }

        // ------------------------------------------------------------------ seam

        // catches: op=target refusing the profile window, or taking a route there.
        [Fact]
        public void SeamTarget_TheProfileTakesAMission_NotARoute()
        {
            Assert.True(TestCommandUiState.TryParseTarget(TestCommandUiAction.ProfileWindow, "Kerbal X", null,
                out UiTargetKind kind, out string value, out string reject));
            Assert.Equal(UiTargetKind.Mission, kind);
            Assert.Equal("Kerbal X", value);
            Assert.Null(reject);
            Assert.False(TestCommandUiState.TryParseTarget(TestCommandUiAction.ProfileWindow, null, "r1",
                out _, out _, out reject));
            Assert.Equal(TestCommandUiState.TargetRouteRetiredReason, reject);
            Assert.False(TestCommandUiState.TryParseTarget(TestCommandUiAction.ProfileWindow, null, null,
                out _, out _, out reject));
            Assert.Equal(TestCommandUiState.TargetArgMissingReason, reject);
            Assert.Contains(TestCommandUiAction.Windows, w => w.Name == "profile" && w.InFlight && w.InSpaceCenter);
        }

        // ------------------------------------------------------------------ source wiring

        private static string Src(string rel)
            => SourceScanText.StripCommentsAndMaskLiterals(File.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", rel.Replace('/', Path.DirectorySeparatorChar))));

        private static string RepoRoot()
            => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));

        // catches: the Profile button opening the Log (or nothing), the window built but
        // never drawn or never released, or the seam's target arm opening another window.
        [Fact]
        public void Wiring_ButtonOpensTheProfile_WindowIsDrawnReleasedAndTargeted()
        {
            string rows = Src("UI/MissionsWindowUI.MissionRows.cs");
            int profile = rows.IndexOf("DrawMissionProfileButton(mission);", StringComparison.Ordinal);
            int log = rows.IndexOf("DrawMissionLogButton(mission);", StringComparison.Ordinal);
            Assert.True(profile >= 0 && log > profile, "Profile must be drawn before (above) Log");
            Assert.Contains("parentUI.OpenProfileWindowForMission(MissionFlight.TreeIdOf(mission), mission.Id, mission.Name);", rows);

            string ui = Src("UI/ParsekUI.cs");
            Assert.Contains("missionProfileUI.OpenForMission(treeId, missionId, title);", ui);
            Assert.Contains("missionProfileUI.DrawIfOpen(mainWindowRect);", ui);
            Assert.Contains("missionProfileUI.ReleaseInputLock();", ui);

            string window = Src("UI/MissionProfileWindowUI.cs");
            Assert.Contains("MissionProfileBuilder.BuildProfile(", window);
            Assert.Contains("frame.Draw(parentUI,", window);
            Assert.Contains("ParsekUiScale.Window(", Src("UI/LogTableWindowFrame.cs"));
            Assert.Contains("chrome.Draw(mainWindowRect,", Src("UI/StructureListWindowUI.cs"));
            Assert.Contains("frame.Draw(parentUI,", Src("UI/TableWindowChrome.cs"));

            string seam = Src("TestCommands/ParsekTestCommandAddon.UiState.cs");
            Assert.Contains("GetMissionProfileUI()", seam);
        }

        // catches: the caret drawn in another style than the row text. A horizontal group takes
        // the smallest vertical margin among its cells, so a caret with other margins made every
        // caret row about 8 px shorter than a leaf row, and its own font put the triangle above
        // the text's line (GUI-4 2026-11-23_0127 mun-return capture). The Mission Log's caret
        // kept the cell's word wrap and horizontal padding, and its glyph dropped to a second
        // line under the label (owner screenshot 2026-12-03).
        [Fact]
        public void Caret_SharesTheBodyCellStyle_SoRowsAreOneHeightAndTheGlyphSitsOnTheTextLine()
        {
            string helper = Src("UI/TreeCaret.cs");
            Assert.Matches(@"new GUIStyle\(cell\)", helper);
            Assert.Matches(@"margin\s*=\s*new RectOffset\(0,\s*0,\s*cell\.margin\.top,\s*cell\.margin\.bottom\)", helper);
            Assert.Matches(@"padding\s*=\s*new RectOffset\(0,\s*0,\s*cell\.padding\.top,\s*cell\.padding\.bottom\)", helper);
            Assert.Matches(@"wordWrap\s*=\s*false", helper);

            foreach (string file in new[] { "UI/MissionProfileWindowUI.cs", "UI/StructureListWindowUI.cs" })
            {
                string window = Src(file);
                Assert.Matches(@"caretStyle\s*=\s*TreeCaret\.BuildSlotStyle\(bodyCellLabel\)", window);
                Assert.DoesNotMatch(@"caretStyle\s*=\s*new GUIStyle", window);
            }
        }

        // catches: a caret-less row's slot reserved with GUILayout.Space. A space carries no
        // margin, so the label after it became the first margined cell of its group and lost its
        // left margin: "Orbit change" started 5 px left of its sibling "Burns (2)" after a caret
        // (owner screenshot 2026-12-03). The slot is the caret's own rect, drawn through TreeCaret.
        [Fact]
        public void CaretLessRow_ReservesTheCaretsOwnRect_NotASpace()
        {
            foreach (string file in new[] { "UI/MissionProfileWindowUI.cs", "UI/StructureListWindowUI.cs" })
            {
                string window = Src(file);
                Assert.Contains("TreeCaret.DrawSlot(", window);
                Assert.DoesNotMatch(@"GUILayout\.Space\(\s*(2f\s*\*\s*)?CaretSlotWidth\s*\);\s*\n\s*GUILayout\.Label", window);
            }
            Assert.Contains("TreeCaret.ReserveSlot(caretStyle, CaretSlotWidth);", Src("UI/StructureListWindowUI.cs"));
            Assert.Contains("GUILayoutUtility.GetRect(SlotMeasure, style, GUILayout.Width(width))", Src("UI/TreeCaret.cs"));
        }

        // The inline caret of a row drawn as one string: the glyph and a space when the row has
        // one, else the same two characters at zero alpha, so names of one level start at one x.
        [Theory]
        [InlineData(true, true, "\u25bc ")]
        [InlineData(true, false, "\u25b6 ")]
        [InlineData(false, true, "<color=#00000000>\u25b6 </color>")]
        [InlineData(false, false, "<color=#00000000>\u25b6 </color>")]
        public void InlineCaret_IsTheGlyphOrItsInvisibleTwin(bool hasCaret, bool expanded, string expected)
        {
            Assert.Equal(expected, TreeCaret.InlineCaret(hasCaret, expanded));
        }

        // catches: a player name spelling a rich-text tag restyling a row that now reads rich
        // text for its invisible caret slot. Every label that carries the slot escapes its text.
        [Fact]
        public void InlineEmptySlotLabels_EscapeTheirPlayerText()
        {
            string rows = Src("UI/RecordingsTableUI.RowTexts.cs");
            Assert.Matches(@"TreeCaret\.InlineEmptySlot\s*\+\s*MissionPresentation\.EscapeRichText\(\s*string\.IsNullOrEmpty\(rec\.VesselName\)", rows);
            string vessels = Src("UI/MissionsWindowUI.VesselRows.cs");
            Assert.Contains("MissionPresentation.EscapeRichText(vesselName)", vessels);
            Assert.Contains("connector + caret + MissionPresentation.EscapeRichText(label)", vessels);
            string docks = Src("UI/MissionsWindowUI.ForeignDocks.cs");
            Assert.Equal(2, CountOccurrences(docks, "+ TreeCaret.InlineEmptySlot"));
            Assert.Equal(2, CountOccurrences(docks, "+ MissionPresentation.EscapeRichText("));
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
                i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
