using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Recordings table's section grouping (design-mission-profile.md 4.9) on synthetic
    /// plans: a group boundary is an instant that is both a phase edge and a row boundary
    /// (2 s tolerance), never the union; no row is split and no header repeats inside a row.
    /// The section labels here are synthetic, so no section rule or name is pinned.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingSectionGroupingTests : IDisposable
    {
        public RecordingSectionGroupingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static List<RecordingSection> Line(string lineId, params (string label, double start, double end)[] sections)
        {
            var list = new List<RecordingSection>();
            foreach (var s in sections)
                list.Add(new RecordingSection
                {
                    LineId = lineId, Index = list.Count, StartUT = s.start, EndUT = s.end, Label = s.label,
                    Kind = ProfilePhaseKind.Orbit,
                });
            return list;
        }

        private static SectionGroupRow Row(string id, double start, double end, List<RecordingSection> line)
            => new SectionGroupRow(id, start, end, line == null ? null : new RecordingSectionSlice
            {
                RecordingId = id, StartUT = start, EndUT = end,
                Line = new RecordingSectionLine { LineId = line.Count > 0 ? line[0].LineId : "line", Sections = line },
                Sections = RecordingSections.Covering(line, start, end),
            });

        // The header drawn before each row, as the table plans them (null = none); rows named
        // in hidden draw nothing.
        private static List<string> Drawn(SectionRowGrouping g, params int[] hidden)
        {
            var slots = new List<RecordingsTableUI.SectionLayoutSlot>();
            for (int i = 0; i < g.GroupOfRow.Length; i++)
                slots.Add(RecordingsTableUI.SectionSlotOf(g, i, !hidden.Contains(i), 0));
            return RecordingsTableUI.PlanSectionLayout(slots, false).Select(s => s.Header).ToList();
        }

        // catches: two recordings of one line flown at once (one wholly inside the other) cut
        // apart at the outer row's end, which is no boundary between them, so the inner row
        // got a second header naming a section the first header already named.
        [Fact]
        public void OverlappingRows_NestedRowJoinsTheOuterRowsGroup()
        {
            var line = Line("L", ("A", 0, 1000), ("B", 1000, 1001));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("outer", 0, 1001, line), Row("inner", 10, 600, line),
            });
            Assert.True(g.HeadersShown);
            Assert.Equal(new[] { "A - B", null }, Drawn(g));
        }

        // catches: the next row judged against an inner row's end instead of the outer row's:
        // a cut made at a boundary no phase edge meets, putting section B under two headers.
        [Fact]
        public void OverlappingRows_NextRowIsJudgedAgainstTheOuterRowsEnd()
        {
            var line = Line("L", ("A", 0, 500), ("B", 500, 2000));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("outer", 0, 1000, line), Row("inner", 10, 100, line), Row("next", 1000, 2000, line),
            });
            Assert.True(g.HeadersShown);
            Assert.Single(g.Groups);
            Assert.Equal(new[] { "A - B", null, null }, Drawn(g));
            var seen = new HashSet<RecordingSection>();
            foreach (SectionRowGroup grp in g.Groups)
                foreach (RecordingSection s in grp.Sections)
                    Assert.True(seen.Add(s), "section " + s.Label + " under two headers");
        }

        // catches: Covering and the boundary window disagreeing on an edge exactly the
        // tolerance off a row boundary: the edge counted as a boundary while the section
        // poking exactly 2 s into the earlier row joined its header ("A - B" then "B").
        [Fact]
        public void ExactToleranceTie_CoveringAgreesWithTheBoundary()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 200));
            Assert.Equal(new[] { "A" }, RecordingSections.Covering(line, 0, 102).Select(s => s.Label));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 102, line), Row("r2", 102, 200, line),
            });
            Assert.Equal(new[] { "A", "B" }, Drawn(g));
        }

        // catches: rows that overlap a little at a phase edge (the second starts on the edge
        // while the first runs on) not cut there.
        [Fact]
        public void OverlappingRows_CutWhereTheSecondStartsOnAnEdge()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 200));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 101, line), Row("r2", 100, 200, line),
            });
            Assert.Equal(new[] { "A", "B" }, Drawn(g));
            SectionRowGrouping inside = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 150, line), Row("r2", 50, 200, line),
            });
            Assert.Equal(new[] { "A - B", null }, Drawn(inside));
        }

        // catches: the one-section-one-row header missing or not the section's own name.
        [Fact]
        public void OneSectionOneRow_HeaderIsTheSectionName()
        {
            var line = Line("L", ("Minmus orbit", 0, 100));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[] { Row("r1", 0, 100, line) });
            Assert.True(g.HeadersShown);
            Assert.Equal(new[] { "Minmus orbit" }, Drawn(g));
        }

        // catches: a header repeated over each row of one section (a hop cut at the atmosphere).
        [Fact]
        public void OneSectionSeveralRows_OneHeaderOverThem()
        {
            var line = Line("L", ("Suborbital flight", 0, 300));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 100, line), Row("r2", 100, 300, line),
            });
            Assert.Single(g.Groups);
            Assert.Equal(new[] { "Suborbital flight", null }, Drawn(g));
        }

        // catches: a row split, or one row given two headers, when it holds several sections.
        [Fact]
        public void SeveralSectionsOneRow_CombinedHeaderFirstToLast()
        {
            var line = Line("L", ("Kerbin orbit", 0, 100), ("Transfer to Minmus", 100, 500), ("Minmus orbit", 500, 900));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 500, line), Row("r2", 500, 900, line),
            });
            Assert.Equal(new[] { "Kerbin orbit - Transfer to Minmus", "Minmus orbit" }, Drawn(g));
        }

        // catches: the owner's flight of 4.9 reading anything but its six headers.
        [Fact]
        public void OwnersFlight_ReadsTheSixHeadersOf49()
        {
            var line = Line("L", ("Ascent", 0, 100), ("Circularization", 100, 150), ("Kerbin orbit", 150, 1000),
                ("Transfer to Minmus", 1000, 5000), ("Minmus orbit", 5000, 6000), ("Descent", 6000, 6300),
                ("On the surface", 6300, 7000));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("a", 0, 101, line), Row("c", 101, 150, line), Row("old", 150, 5001, line),
                Row("m", 5001, 6000, line), Row("d", 6000, 6299, line), Row("s", 6299, 7000, line),
            });
            Assert.Equal(new[]
            {
                "Ascent", "Circularization", "Kerbin orbit - Transfer to Minmus", "Minmus orbit", "Descent", "On the surface",
            }, Drawn(g));
        }

        // catches: the union of the two cuttings: a phase edge inside a row, or a row boundary
        // inside a section, must not start a group.
        [Fact]
        public void NeverTheUnion_EdgeInsideARowAndBoundaryInsideASectionJoin()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 200));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 150, line), Row("r2", 150, 200, line),
            });
            Assert.Single(g.Groups);
            Assert.Equal(new[] { "A - B", null }, Drawn(g));
        }

        // catches: the 2 s tolerance lost (burn cuts sit 1.0 s off their Profile edge): a row
        // boundary 1 s off a phase edge is that edge, and the section poking 1 s into the next
        // row does not join that row's header.
        [Fact]
        public void RowBoundaryOneSecondOffAPhaseEdge_IsAGroupBoundary()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 200));
            SectionRowGrouping late = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 101, line), Row("r2", 101, 200, line),
            });
            Assert.Equal(new[] { "A", "B" }, Drawn(late));
            SectionRowGrouping early = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 99, line), Row("r2", 99, 200, line),
            });
            Assert.Equal(new[] { "A", "B" }, Drawn(early));
        }

        // catches: a tolerance wider than 2 s: three seconds off is a row boundary inside B.
        [Fact]
        public void RowBoundaryThreeSecondsOff_IsNotAnEdge()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 200));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 103, line), Row("r2", 103, 200, line),
            });
            Assert.Equal(new[] { "A - B", null }, Drawn(g));
        }

        // catches: a plan with one section cut into several headers.
        [Fact]
        public void PlanWithOneSection_OneHeaderOverEveryRow()
        {
            var line = Line("L", ("Flight", 0, 900));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 300, line), Row("r2", 300, 600, line), Row("r3", 600, 900, line),
            });
            Assert.Equal(new[] { "Flight", null, null }, Drawn(g));
        }

        // catches: a row no plan covers drawn under a header, or given one.
        [Fact]
        public void RowOutsideEveryPlan_NoHeaderAndLooksAsToday()
        {
            SectionRowGrouping none = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 100, null), Row("r2", 100, 200, null),
            });
            Assert.False(none.HeadersShown);
            Assert.Equal(SectionRowGrouping.ReasonNoSections, none.Reason);
            Assert.Equal(new string[] { null, null }, Drawn(none));

            var line = Line("L", ("A", 0, 300));
            SectionRowGrouping mixed = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 100, line), Row("x", 100, 150, null), Row("r2", 150, 300, line),
            });
            Assert.Equal(new[] { "A", null, "A" }, Drawn(mixed));
            Assert.Equal(-1, mixed.GroupOfRow[1]);
        }

        // catches: two Profile lines in one block (a docked leg carrying the partner's pid)
        // read as one group because their labels match.
        [Fact]
        public void RowsOfDifferentLines_NeverShareAGroup()
        {
            var ship = Line("ship", ("Docked", 0, 200));
            var station = Line("station", ("Docked", 0, 400));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 200, ship), Row("r2", 200, 400, station),
            });
            Assert.Equal(2, g.Groups.Count);
            Assert.Equal(new[] { "Docked", "Docked" }, Drawn(g));
        }

        // catches: the descending launch-time sort losing its headers, or an order that
        // scatters a group repeating its header.
        [Fact]
        public void DrawnOrder_ReverseKeepsHeaders_ScatteredOrderShowsNone()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 300));
            SectionRowGrouping reverse = RecordingSectionGrouping.Group(new[]
            {
                Row("b2", 200, 300, line), Row("b1", 100, 200, line), Row("a", 0, 100, line),
            });
            Assert.True(reverse.HeadersShown);
            Assert.Equal(new[] { "B", null, "A" }, Drawn(reverse));

            SectionRowGrouping scattered = RecordingSectionGrouping.Group(new[]
            {
                Row("b2", 200, 300, line), Row("a", 0, 100, line), Row("b1", 100, 200, line),
            });
            Assert.False(scattered.HeadersShown);
            Assert.Equal(SectionRowGrouping.ReasonOrderSplitsGroup, scattered.Reason);
            Assert.All(Drawn(scattered), h => Assert.Null(h));
        }

        // catches: hidden rows (archived) leaving a header with nothing under it, or the next
        // visible row of the same group repeating it: the plan follows the last DRAWN group.
        [Fact]
        public void HeaderBefore_FollowsTheLastDrawnGroup()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 300));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("a", 0, 100, line), Row("b1", 100, 200, line), Row("b2", 200, 300, line),
            });
            // Row b1 hidden: b2 is the first drawn row of B and carries its header.
            Assert.Equal(new[] { "A", null, "B" }, Drawn(g, 1));
            Assert.Equal(new[] { "A", "B", null }, Drawn(g));
            // Both rows of B hidden: no header over zero drawn rows.
            Assert.Equal(new[] { "A", null, null }, Drawn(g, 1, 2));
        }

        // catches: "Kerbin orbit - Kerbin orbit" for two adjacent sections that read the same.
        [Fact]
        public void HeaderOf_AdjacentEqualLabelsReadOnce()
        {
            var line = Line("L", ("Kerbin orbit", 0, 100), ("Kerbin orbit", 100, 200), ("Transfer", 200, 300));
            Assert.Equal("Kerbin orbit - Transfer", RecordingSectionGrouping.HeaderOf(line));
            Assert.Null(RecordingSectionGrouping.HeaderOf(new List<RecordingSection>()));
        }

        // catches: a short section wholly inside a row dropped by the tolerance, or an instant
        // leg getting no section.
        [Fact]
        public void Covering_ShortSectionInsideAndInstantLeg()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 101.5), ("C", 101.5, 300));
            Assert.Equal(new[] { "A", "B", "C" }, RecordingSections.Covering(line, 0, 300).Select(s => s.Label));
            Assert.Equal(new[] { "C" }, RecordingSections.Covering(line, 200, 200).Select(s => s.Label));
            Assert.Equal(new[] { "C" }, RecordingSections.Covering(line, 300, 300).Select(s => s.Label));
            Assert.Empty(RecordingSections.Covering(line, 400, 500));
        }

        // catches: the Prelaunch phase showing as its own section (the window folds it into
        // Launch), a sub-phase read as a section, or a label not the Profile window's.
        [Fact]
        public void SectionsOfPlan_FoldsPrelaunchAndUsesTheWindowsLabels()
        {
            var plan = new PhasePlan { LineId = "L" };
            plan.Phases.Add(new ProfilePhase { Kind = ProfilePhaseKind.Prelaunch, StartUT = 0, EndUT = 10, Body = "Kerbin" });
            var ascent = new ProfilePhase { Kind = ProfilePhaseKind.Ascent, StartUT = 10, EndUT = 100, Body = "Kerbin" };
            var orbit = new ProfilePhase { Kind = ProfilePhaseKind.Orbit, StartUT = 100, EndUT = 500, Body = "Mun" };
            var transfer = new ProfilePhase { Kind = ProfilePhaseKind.Transfer, StartUT = 500, EndUT = 900, Body = "Kerbin", TargetBody = "Mun" };
            transfer.SubPhases.Add(new ProfilePhase { Kind = ProfilePhaseKind.Flyby, StartUT = 600, EndUT = 700, Body = "Minmus" });
            plan.Phases.Add(ascent);
            plan.Phases.Add(orbit);
            plan.Phases.Add(transfer);
            List<RecordingSection> s = RecordingSections.SectionsOfPlan("L", plan, "Kerbin");
            Assert.Equal(3, s.Count);
            Assert.Equal(0, s[0].StartUT);
            Assert.Equal(ProfilePhaseKind.Ascent, s[0].Kind);
            Assert.Equal(ProfileLabels.PhaseLabel(ascent, "Kerbin", null), s[0].Label);
            Assert.Equal(ProfileLabels.PhaseLabel(orbit, "Kerbin", null), s[1].Label);
            Assert.Equal(ProfileLabels.PhaseLabel(transfer, "Kerbin", null), s[2].Label);
            Assert.Equal("Mun", s[1].Body);
            Assert.Equal("Mun", s[2].TargetBody);
            Assert.Equal(new[] { 0, 1, 2 }, s.Select(x => x.Index));

            var prelaunchOnly = new PhasePlan { LineId = "P" };
            prelaunchOnly.Phases.Add(new ProfilePhase { Kind = ProfilePhaseKind.Prelaunch, StartUT = 0, EndUT = 10 });
            Assert.Empty(RecordingSections.SectionsOfPlan("P", prelaunchOnly, "Kerbin"));
        }

        // ------------------------------------------------ the table's layout under the headers

        private static RecordingsTableUI.SectionLayoutSlot Slot(bool visible, int group = -1, string header = null)
            => new RecordingsTableUI.SectionLayoutSlot
            {
                Visible = visible, Group = group, Header = group >= 0 ? (header ?? "G" + group) : null,
            };

        // A compact picture of a plan, one entry per slot: "[H]" a header before it ("\" corner,
        // "+" tee), then the row's own connector at its level ("  " nested one level in).
        private static string Picture(RecordingsTableUI.SectionLayoutStep[] steps,
            IReadOnlyList<RecordingsTableUI.SectionLayoutSlot> slots)
        {
            var parts = new List<string>();
            for (int i = 0; i < steps.Length; i++)
            {
                if (steps[i].Header != null) parts.Add((steps[i].HeaderIsLast ? "\\" : "+") + steps[i].Header);
                if (!slots[i].Visible) continue;
                parts.Add((steps[i].Nested ? "  " : "") + (steps[i].RowIsLast ? "\\" : "+") + "r" + i);
            }
            return string.Join(" ", parts);
        }

        // catches: a mission folder's later children (another vessel's row, the Debris group,
        // STASH) drawn at the headers' rows' level and so read as part of the last header.
        [Fact]
        public void Layout_FolderRunFollowedByOtherChildren_LaterChildrenAreTheHeadersSiblings()
        {
            var slots = new[]
            {
                Slot(true, 0, "Ascent"), Slot(true, 0, "Ascent"),
                Slot(true, 1, "Circularization"), Slot(true, 1, "Circularization"),
                Slot(true), // another vessel's row (a probe with Fly / Seal)
                Slot(true), // the Debris (N) block
            };
            // STASH or a child group follows the blocks.
            Assert.Equal("+Ascent   +r0   \\r1 +Circularization   +r2   \\r3 +r4 +r5",
                Picture(RecordingsTableUI.PlanSectionLayout(slots, itemsFollow: true), slots));
            // Nothing follows: the last block takes the corner, the headers stay tees.
            Assert.Equal("+Ascent   +r0   \\r1 +Circularization   +r2   \\r3 +r4 \\r5",
                Picture(RecordingsTableUI.PlanSectionLayout(slots, itemsFollow: false), slots));
        }

        // catches: a row with no sections (it closes its group) drawn under the previous header.
        [Fact]
        public void Layout_HeadedGroupFollowedByASectionlessRow_TheRowIsNotNested()
        {
            var slots = new[] { Slot(true, 0, "A"), Slot(true, 0, "A"), Slot(true) };
            RecordingsTableUI.SectionLayoutStep[] steps = RecordingsTableUI.PlanSectionLayout(slots, false);
            Assert.Equal("+A   +r0   \\r1 \\r2", Picture(steps, slots));
            Assert.False(steps[2].Nested);
            Assert.True(steps[0].Nested && steps[1].Nested);
        }

        // catches: the last header of a container drawn with a tee over nothing, or with a
        // corner while later siblings follow.
        [Fact]
        public void Layout_LastGroupInAContainer_HeaderTakesTheCornerOnlyWhenNothingFollows()
        {
            var slots = new[] { Slot(true), Slot(true, 0, "A"), Slot(true, 0, "A") };
            Assert.Equal("+r0 \\A   +r1   \\r2",
                Picture(RecordingsTableUI.PlanSectionLayout(slots, false), slots));
            Assert.Equal("+r0 +A   +r1   \\r2",
                Picture(RecordingsTableUI.PlanSectionLayout(slots, true), slots));
        }

        // catches: hidden rows leaving a header over zero drawn rows, a corner on a row that
        // draws nothing, or a header whose rows are all hidden still owning the corner.
        [Fact]
        public void Layout_HiddenRows_NoHeaderOverNothingAndCornersOnDrawnRows()
        {
            var slots = new[]
            {
                Slot(true, 0, "A"), Slot(false, 0, "A"), Slot(false, 1, "B"), Slot(false, 1, "B"), Slot(true),
            };
            Assert.Equal("+A   \\r0 \\r4", Picture(RecordingsTableUI.PlanSectionLayout(slots, false), slots));

            var tailHidden = new[] { Slot(true, 0, "A"), Slot(true, 0, "A"), Slot(false, 0, "A") };
            Assert.Equal("\\A   +r0   \\r1", Picture(RecordingsTableUI.PlanSectionLayout(tailHidden, false), tailHidden));

            var groupHidden = new[] { Slot(true), Slot(false, 0, "A"), Slot(false, 0, "A") };
            RecordingsTableUI.SectionLayoutStep[] steps = RecordingsTableUI.PlanSectionLayout(groupHidden, false);
            Assert.Equal("\\r0", Picture(steps, groupHidden));
            Assert.All(steps, s => Assert.Null(s.Header));

            // A hidden row between two drawn rows of one group repeats no header.
            var middle = new[] { Slot(true, 0, "A"), Slot(false, 0, "A"), Slot(true, 0, "A") };
            Assert.Equal("\\A   +r0   \\r2", Picture(RecordingsTableUI.PlanSectionLayout(middle, false), middle));
        }

        // catches: a block whose headers are not shown (no sections, a scattering sort) moving
        // any row or connector: the plan must be the table's plain connectors.
        [Fact]
        public void Layout_HeadersNotShown_RowsExactlyAsWithoutHeaders()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 300));
            SectionRowGrouping scattered = RecordingSectionGrouping.Group(new[]
            {
                Row("b2", 200, 300, line), Row("a", 0, 100, line), Row("b1", 100, 200, line),
            });
            Assert.False(scattered.HeadersShown);
            bool[] visible = { true, true, false };
            foreach (bool follow in new[] { false, true })
            {
                var slots = new List<RecordingsTableUI.SectionLayoutSlot>();
                for (int i = 0; i < 3; i++) slots.Add(RecordingsTableUI.SectionSlotOf(scattered, i, visible[i], 0));
                RecordingsTableUI.SectionLayoutStep[] steps = RecordingsTableUI.PlanSectionLayout(slots, follow);
                for (int i = 0; i < 3; i++)
                {
                    Assert.Null(steps[i].Header);
                    Assert.False(steps[i].Nested);
                    Assert.Equal(i == 1 && !follow, steps[i].RowIsLast);
                }
            }
            SectionRowGrouping none = RecordingSectionGrouping.Group(new[] { Row("x", 0, 100, null) });
            Assert.Equal(-1, RecordingsTableUI.SectionSlotOf(none, 0, true, 5).Group);
        }

        // catches: two runs in one folder sharing a group key (their headers would merge), or
        // a header with no text drawn as an empty bold row.
        [Fact]
        public void SectionSlotOf_OffsetsTheKeyAndSkipsAnEmptyHeader()
        {
            var line = Line("L", ("A", 0, 100), ("B", 100, 200));
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                Row("r1", 0, 100, line), Row("r2", 100, 200, line),
            });
            Assert.Equal(7, RecordingsTableUI.SectionSlotOf(g, 0, true, 7).Group);
            Assert.Equal(8, RecordingsTableUI.SectionSlotOf(g, 1, true, 7).Group);
            Assert.Equal("B", RecordingsTableUI.SectionSlotOf(g, 1, true, 7).Header);
            g.Groups[1].Header = "";
            Assert.Equal(-1, RecordingsTableUI.SectionSlotOf(g, 1, true, 7).Group);
        }

        // catches: the folder run's members read past the run, or a stale scratch list kept.
        [Fact]
        public void SectionRunMembers_ConsecutiveSingleRowsOfTheRun()
        {
            var blocks = new List<RecordingsTableUI.GroupDisplayBlock>
            {
                new RecordingsTableUI.GroupDisplayBlock { Key = "x", Members = new List<int> { 9 } },
                new RecordingsTableUI.GroupDisplayBlock { Key = "a", Members = new List<int> { 3 }, SectionRunKey = "R" },
                new RecordingsTableUI.GroupDisplayBlock { Key = "b", Members = new List<int> { 4 }, SectionRunKey = "R" },
                new RecordingsTableUI.GroupDisplayBlock { Key = "c", Members = new List<int> { 5 } },
                new RecordingsTableUI.GroupDisplayBlock { Key = "d", Members = new List<int> { 6 }, SectionRunKey = "R" },
            };
            var into = new List<int> { 42 };
            RecordingsTableUI.SectionRunMembers(blocks, 1, into);
            Assert.Equal(new[] { 3, 4 }, into);
            RecordingsTableUI.SectionRunMembers(blocks, 99, into);
            Assert.Empty(into);
        }
    }
}
