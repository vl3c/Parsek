using System;
using System.Collections.Generic;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    // Unit tests for the Missions-tab presentation derivations (Stage 1 / Tier 1 of
    // docs/dev/done/research/mission-presentation-ux-analysis-2026-08-12.md): the header summary line
    // (T1.1 / T1.2), the delta-phrased interval labels (T1.3), the same-tree dock partner's name
    // (T1.4), the state tooltips (T1.5), and the loop-conflict screen message (T1.6). The IMGUI
    // layout itself is playtest-verified; these guard the exact strings the player reads and the
    // fallbacks that keep the old text when a derivation cannot resolve.
    //
    // The read-model fixtures go through the REAL MissionStructureBuilder /
    // MissionThroughLineBuilder / MissionCompositionBuilder (same Leg / BP / Tree helpers as
    // MissionCompositionTests), so a change to the interval keying or child ordering fails here
    // instead of silently degrading every label to the fallback.
    public class MissionPresentationTests
    {
        // The mission's collapse caret (# column, line 2): the house expand-caret glyphs, down
        // while the rows show and right while they are hidden, with the hover naming the click.
        [Theory]
        [InlineData(false, "▼", "Collapse this mission")]
        [InlineData(true, "▶", "Expand this mission")]
        public void MissionCollapseCaret_GlyphAndHoverFollowTheCollapsedState(
            bool collapsed, string glyph, string hover)
        {
            Assert.Equal(glyph, MissionPresentation.MissionCollapseCaretGlyph(collapsed));
            Assert.Equal(hover, MissionPresentation.MissionCollapseCaretTooltip(collapsed));
            Assert.True(hover.Length
                <= TooltipEchoBudgetTests.BudgetChars(1355f, TooltipEchoBox.SingleLine));
        }

        // ---- fixture helpers (mirrors MissionCompositionTests) ----

        private static Recording Leg(
            string id, string chainId, int chainIndex, double start, double end,
            int pods = 0, int probes = 0, int seats = 0, int crew = 0,
            string eva = null, string parentAnchor = null, string vessel = "Kerbal X",
            string[] crewNames = null, TerminalState? terminal = null)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = vessel,
                ChainId = chainId,
                ChainIndex = chainIndex,
                ChainBranch = 0,
                IsDebris = false,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                EvaCrewName = eva,
                ParentAnchorRecordingId = parentAnchor,
                TerminalStateValue = terminal,
            };
            var controllers = new List<ControllerInfo>();
            for (int i = 0; i < pods; i++) controllers.Add(new ControllerInfo { type = "CrewedPod" });
            for (int i = 0; i < probes; i++) controllers.Add(new ControllerInfo { type = "ProbeCore" });
            for (int i = 0; i < seats; i++) controllers.Add(new ControllerInfo { type = "ExternalSeat" });
            if (!string.IsNullOrEmpty(eva)) controllers.Add(new ControllerInfo { type = "KerbalEVA" });
            if (controllers.Count > 0) rec.Controllers = controllers;
            if (crew > 0) rec.StartCrew = new Dictionary<string, int> { { "Pilot", crew } };
            if (crewNames != null)
            {
                rec.CrewEndStates = new Dictionary<string, KerbalEndState>();
                foreach (var n in crewNames) rec.CrewEndStates[n] = default(KerbalEndState);
                rec.CrewEndStatesResolved = true;
            }
            return rec;
        }

        private static BranchPoint BP(string id, BranchPointType type, string[] parents, string[] children,
            string splitCause = null)
            => new BranchPoint
            {
                Id = id,
                Type = type,
                UT = 0,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string>(children),
                SplitCause = splitCause,
            };

        private static RecordingTree Tree(Recording[] recs, BranchPoint[] bps = null)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = recs[0].RecordingId };
            foreach (var r in recs) tree.Recordings[r.RecordingId] = r;
            if (bps != null) tree.BranchPoints.AddRange(bps);
            return tree;
        }

        // The three read models the Missions tab holds per tree.
        private static void BuildModels(
            Recording[] recs, BranchPoint[] bps,
            out MissionStructure structure, out MissionThroughLineView view,
            out List<MissionCompositionNode> roots)
        {
            structure = MissionStructureBuilder.Build(Tree(recs, bps));
            view = MissionThroughLineBuilder.Build(structure);
            roots = MissionCompositionBuilder.Build(structure);
        }

        // A launch stack that decouples a named booster and lands: two intervals of "Kerbal X"
        // plus the peeled "Kerbal X Booster".
        private static void BuildDecoupleShape(
            out MissionStructure structure, out MissionThroughLineView view,
            out List<MissionCompositionNode> roots)
        {
            BuildModels(
                new[]
                {
                    Leg("L", "C", 0, 0, 42, pods: 1, probes: 1,
                        crewNames: new[] { "Jeb Kerman", "Bob Kerman" }),
                    Leg("cont", "C2", 0, 42, 200, pods: 1,
                        crewNames: new[] { "Jeb Kerman", "Bob Kerman" },
                        terminal: TerminalState.Landed),
                    Leg("boost", "C3", 0, 42, 115, probes: 1, parentAnchor: "L",
                        vessel: "Kerbal X Booster", terminal: TerminalState.Destroyed),
                },
                new[]
                {
                    BP("bp1", BranchPointType.JointBreak, new[] { "L" },
                        new[] { "cont", "boost" }, splitCause: "DECOUPLE"),
                },
                out structure, out view, out roots);
        }

        // ===================== T1.1 / T1.2 - the summary line =====================

        // (The T1.1 BuildSummaryLine tests were deleted with the builder itself - the narrative
        // form below is the one the header draws; its tests are in the T2.1 region.)

        [Fact]
        public void SummaryNextLaunchText_OnlyForwardsACountdown()
        {
            // Fails if the header repeats an engine STATE word ("not aligned" reading as an
            // outcome) or drops a real countdown.
            Assert.Equal("T- 2h 14m", MissionPresentation.SummaryNextLaunchText("T- 2h 14m"));
            Assert.Null(MissionPresentation.SummaryNextLaunchText("not aligned"));
            Assert.Null(MissionPresentation.SummaryNextLaunchText("continuous"));
            Assert.Null(MissionPresentation.SummaryNextLaunchText(""));
            Assert.Null(MissionPresentation.SummaryNextLaunchText(null));
        }

        [Fact]
        public void ComputeSummaryFacts_SpanVesselsCrewAndOutcome()
        {
            BuildDecoupleShape(out MissionStructure structure, out MissionThroughLineView view,
                out List<MissionCompositionNode> roots);

            MissionPresentation.MissionSummaryFacts facts =
                MissionPresentation.ComputeSummaryFacts(structure, view, roots);

            // Fails if the span is not the whole mission's extent (0 -> the latest through-line
            // end, here the continuing pod's 200, not the booster's 115).
            Assert.True(facts.HasSpan);
            Assert.Equal(0.0, facts.StartUT);
            Assert.Equal(200.0, facts.EndUT);
            // Two physical vessels (the stack/pod line and the booster), NOT one row per interval.
            Assert.Equal(2, facts.VesselCount);
            // The crew union is by NAME, so a kerbal riding two legs counts once.
            Assert.Equal(2, facts.CrewCount);
            // The outcome is the PRIMARY vessel's last interval end event ("Landed"), not the
            // booster's ("Destroyed") and not the launch interval's boundary event ("Decoupled").
            Assert.Equal("Landed", facts.TerminalWord);
        }

        [Fact]
        public void ComputeSummaryFacts_ExcludesEvaKerbalsFromTheVesselCount()
        {
            // A kerbal on EVA is its own through-line, but it is a person, not a vessel: fails if
            // an EVA inflates the summary's vessel count.
            BuildModels(
                new[]
                {
                    Leg("L", "C", 0, 0, 60, pods: 1, crewNames: new[] { "Jeb Kerman", "Bob Kerman" }),
                    Leg("cont", "C2", 0, 60, 200, pods: 1, crewNames: new[] { "Jeb Kerman" }),
                    Leg("bob", "C3", 0, 60, 90, eva: "Bob Kerman", parentAnchor: "L"),
                },
                new[] { BP("bp1", BranchPointType.EVA, new[] { "L" }, new[] { "cont", "bob" }) },
                out MissionStructure structure, out MissionThroughLineView view,
                out List<MissionCompositionNode> roots);

            MissionPresentation.MissionSummaryFacts facts =
                MissionPresentation.ComputeSummaryFacts(structure, view, roots);

            Assert.Equal(1, facts.VesselCount);
            Assert.Equal(2, facts.CrewCount);   // Jeb + Bob, the EVA kerbal included once
        }

        [Fact]
        public void ComputeSummaryFacts_NullModels_NoSpanNoCounts()
        {
            // Fails if a mission whose tree has no read model throws instead of yielding a blank
            // summary (the header then simply draws no second line).
            MissionPresentation.MissionSummaryFacts facts =
                MissionPresentation.ComputeSummaryFacts(null, null, null);
            Assert.False(facts.HasSpan);
            Assert.Equal(0, facts.VesselCount);
            Assert.Equal(0, facts.CrewCount);
            Assert.Equal("", facts.TerminalWord);
        }

        // ===================== T1.3 - delta-phrased interval labels =====================

        [Fact]
        public void BuildIntervalRowLabel_FirstInterval_KeepsVesselAndComposition()
        {
            // Fails if the vessel's FIRST row loses its name (the row that has to name the ship).
            Assert.Equal("Kerbal X (pod x1, crew x3)", MissionPresentation.BuildIntervalRowLabel(
                "Kerbal X", "pod x1, crew x3", true, "Launch", "Kerbal X Booster"));
        }

        [Fact]
        public void BuildIntervalRowLabel_LaterInterval_LeadsWithTheDelta()
        {
            // Fails if a later interval keeps repeating the vessel name down the staircase.
            Assert.Equal(
                "after undock: Kerbal X Lander left - (pod x1, crew x2)",
                MissionPresentation.BuildIntervalRowLabel(
                    "Kerbal X", "pod x1, crew x2", false, "Undocked", "Kerbal X Lander"));
            Assert.Equal(
                "after decouple: Kerbal X Booster left - (pod x1, crew x3)",
                MissionPresentation.BuildIntervalRowLabel(
                    "Kerbal X", "pod x1, crew x3", false, "Decoupled", "Kerbal X Booster"));
        }

        [Fact]
        public void BuildIntervalRowLabel_UnresolvedOrNonSeparation_KeepsTheOldLabel()
        {
            // Fails if a dock boundary (named in the Start event cell instead) or an unnamed peel
            // produces a half-built delta phrase.
            Assert.Equal("Kerbal X (pod x2, crew x4)", MissionPresentation.BuildIntervalRowLabel(
                "Kerbal X", "pod x2, crew x4", false, "Docked", "Munport Station"));
            Assert.Equal("Kerbal X (pod x1, crew x3)", MissionPresentation.BuildIntervalRowLabel(
                "Kerbal X", "pod x1, crew x3", false, "Undocked", null));
        }

        [Fact]
        public void BuildIntervalRowLabel_AtomOrEvaRow_IsTheBareLabel()
        {
            // A roster atom / EVA kerbal names itself; fails if it renders "Bob Kerman (Bob Kerman)".
            Assert.Equal("Bob Kerman", MissionPresentation.BuildIntervalRowLabel(
                "Bob Kerman", "Bob Kerman", true, "EVA", null));
            Assert.Equal("Pod", MissionPresentation.BuildIntervalRowLabel(
                "Pod", "Pod", true, null, null));
        }

        [Fact]
        public void SeparationVerb_MapsOnlySeparations()
        {
            Assert.Equal("decouple", MissionPresentation.SeparationVerb("Decoupled"));
            Assert.Equal("undock", MissionPresentation.SeparationVerb("Undocked"));
            Assert.Equal("break-off", MissionPresentation.SeparationVerb("Broke off"));
            Assert.Equal("break-up", MissionPresentation.SeparationVerb("Broke up"));
            // Fails if a merge / launch / terminal word starts delta-phrasing.
            Assert.Null(MissionPresentation.SeparationVerb("Docked"));
            Assert.Null(MissionPresentation.SeparationVerb("Boarded"));
            Assert.Null(MissionPresentation.SeparationVerb("Launch"));
            Assert.Null(MissionPresentation.SeparationVerb("EVA"));
            Assert.Null(MissionPresentation.SeparationVerb(null));
        }

        [Fact]
        public void ResolvePeeledSiblingVesselName_FindsThePieceThatLeftAtTheBoundary()
        {
            BuildDecoupleShape(out _, out _, out List<MissionCompositionNode> roots);

            Assert.Single(roots);
            MissionCompositionNode launch = roots[0];
            // The builder chains the survivor as the first child and attaches the peel after it.
            Assert.Equal(2, launch.Children.Count);
            MissionCompositionNode survivor = launch.Children[0];
            Assert.Equal("Decoupled", survivor.StartEvent);
            Assert.NotEqual(survivor.HeadLegId, survivor.OwnerHeadId);   // a LATER interval

            // Fails if the peel is no longer a sibling of the survivor at the same UT (the whole
            // premise of the delta label).
            Assert.Equal("Kerbal X Booster",
                MissionPresentation.ResolvePeeledSiblingVesselName(launch, survivor));

            // End to end: the row the player sees.
            Assert.Equal(
                "after decouple: Kerbal X Booster left - (" + survivor.CompositionLabel + ")",
                MissionPresentation.BuildIntervalRowLabel(
                    survivor.VesselName, survivor.CompositionLabel, false, survivor.StartEvent,
                    MissionPresentation.ResolvePeeledSiblingVesselName(launch, survivor)));
        }

        [Fact]
        public void ResolvePeeledSiblingVesselName_IgnoresSelfAtomsAndOtherUTs()
        {
            var node = new MissionCompositionNode
            {
                HeadLegId = "L/seg1",
                OwnerHeadId = "L",
                VesselName = "Kerbal X",
                CompositionLabel = "pod x1",
                StartUT = 42.0,
                IsSelectable = true,
            };
            var atom = new MissionCompositionNode
            {
                HeadLegId = "L",
                VesselName = "Pod",
                CompositionLabel = "Pod",
                StartUT = 42.0,
                IsAtom = true,
            };
            var otherUt = new MissionCompositionNode
            {
                HeadLegId = "late",
                OwnerHeadId = "late",
                VesselName = "Late Probe",
                CompositionLabel = "probe x1",
                StartUT = 99.0,
                IsSelectable = true,
            };
            var kerbal = new MissionCompositionNode
            {
                HeadLegId = "bob",
                OwnerHeadId = "bob",
                VesselName = "Bob Kerman",
                CompositionLabel = "Bob Kerman",
                StartUT = 42.0,
                IsSelectable = true,
                // The builder stamps person-ness from the run head's EvaCrewName (no longer
                // inferred from label equality).
                IsPerson = true,
            };
            var parent = new MissionCompositionNode { HeadLegId = "L", OwnerHeadId = "L" };
            parent.Children.Add(node);
            parent.Children.Add(atom);
            parent.Children.Add(otherUt);
            parent.Children.Add(kerbal);

            // Fails if the resolver names the row itself, a roster atom, a peel from a different
            // boundary, or a kerbal that went EVA at the same instant.
            Assert.Null(MissionPresentation.ResolvePeeledSiblingVesselName(parent, node));
            Assert.Null(MissionPresentation.ResolvePeeledSiblingVesselName(null, node));
            Assert.Null(MissionPresentation.ResolvePeeledSiblingVesselName(parent, null));
        }

        // ===================== T1.4 - naming the same-tree dock partner =====================

        // A transport that docks a station recorded in the SAME tree: the Dock branch point lists
        // both parents, and the merged leg continues the transport's line.
        private static void BuildSameTreeDockShape(
            out MissionStructure structure, out MissionThroughLineView view,
            out List<MissionCompositionNode> roots)
        {
            BuildModels(
                new[]
                {
                    Leg("L", "C", 0, 0, 50, pods: 1, crewNames: new[] { "Jeb Kerman" }),
                    Leg("station", "C9", 0, 0, 50, probes: 2, vessel: "Munport Station",
                        crewNames: new[] { "Val Kerman" }),
                    Leg("dockedLeg", "C2", 0, 50, 120, pods: 1, probes: 2,
                        crewNames: new[] { "Jeb Kerman", "Val Kerman" }),
                },
                new[]
                {
                    BP("dockbp", BranchPointType.Dock, new[] { "L", "station" },
                        new[] { "dockedLeg" }),
                },
                out structure, out view, out roots);
        }

        [Fact]
        public void ResolveSameTreeDockPartner_NamesTheOtherParent()
        {
            BuildSameTreeDockShape(out MissionStructure structure, out MissionThroughLineView view,
                out List<MissionCompositionNode> roots);

            // The transport's dock sub-interval (the "@dock" boundary) is the row that names the
            // partner; find it by its Dock start event.
            MissionCompositionNode docked = FindByStartEvent(roots, "Docked");
            Assert.NotNull(docked);

            string partner = MissionPresentation.ResolveSameTreeDockPartnerVesselName(
                structure, view, docked.OwnerHeadId, docked.StartUT);

            // Fails if the merge's second branch parent is no longer reachable from the interval's
            // owner through-line (the rendezvous then reads as an unexplained inventory jump).
            Assert.Equal("Munport Station", partner);
            Assert.Equal("Docked with Munport Station",
                MissionPresentation.BuildDockPartnerStartEventText("Docked", partner));
        }

        [Fact]
        public void ResolveSameTreeDockPartner_SingleParentMerge_NamesNobody()
        {
            // A cross-tree / foreign dock records ONE parent, so there is no same-tree partner to
            // name: fails if the resolver invents one (the row must keep the bare "Docked").
            BuildModels(
                new[]
                {
                    Leg("L", "C", 0, 0, 50, pods: 1, crewNames: new[] { "Jeb Kerman" }),
                    Leg("dockedLeg", "C2", 0, 50, 120, pods: 1, probes: 2,
                        crewNames: new[] { "Jeb Kerman", "Val Kerman" }),
                },
                new[] { BP("dockbp", BranchPointType.Dock, new[] { "L" }, new[] { "dockedLeg" }) },
                out MissionStructure structure, out MissionThroughLineView view,
                out List<MissionCompositionNode> roots);

            MissionCompositionNode docked = FindByStartEvent(roots, "Docked");
            Assert.NotNull(docked);
            Assert.Null(MissionPresentation.ResolveSameTreeDockPartnerVesselName(
                structure, view, docked.OwnerHeadId, docked.StartUT));
        }

        [Fact]
        public void ResolveSameTreeDockPartner_UnknownOwnerOrNullModels_NamesNobody()
        {
            BuildSameTreeDockShape(out MissionStructure structure, out MissionThroughLineView view,
                out _);
            Assert.Null(MissionPresentation.ResolveSameTreeDockPartnerVesselName(
                structure, view, "nope", 50.0));
            Assert.Null(MissionPresentation.ResolveSameTreeDockPartnerVesselName(
                null, view, "L", 50.0));
            Assert.Null(MissionPresentation.ResolveSameTreeDockPartnerVesselName(
                structure, null, "L", 50.0));
            // A UT that is not a merge boundary on that line.
            Assert.Null(MissionPresentation.ResolveSameTreeDockPartnerVesselName(
                structure, view, "L", 12345.0));
        }

        [Fact]
        public void BuildDockPartnerStartEventText_FallsBackToTheBareWord()
        {
            Assert.Equal("Docked", MissionPresentation.BuildDockPartnerStartEventText("Docked", null));
            Assert.Equal("Boarded", MissionPresentation.BuildDockPartnerStartEventText("Boarded", ""));
            Assert.Equal("", MissionPresentation.BuildDockPartnerStartEventText("", "Munport Station"));
        }

        // catches: an event cell that clips its text with no hover carrying it ("Docked with
        // Depo..."), and the opposite noise of a tooltip that only repeats a fully visible word.
        [Fact]
        public void BuildEventCellTooltip_CarriesTheFullPhraseOrTheClippedWord()
        {
            // The cell shows the bare word; the named partner rides the hover, clipped or not.
            Assert.Equal("Docked with Depot Station Duna I",
                MissionPresentation.BuildEventCellTooltip(
                    "Docked", "Docked with Depot Station Duna I", shownClips: false));
            // A word that measures wider than its cell carries itself.
            Assert.Equal("Disassembled",
                MissionPresentation.BuildEventCellTooltip("Disassembled", null, shownClips: true));
            // Fits, and nothing fuller: no tooltip.
            Assert.Null(MissionPresentation.BuildEventCellTooltip("Launch", null, shownClips: false));
            Assert.Null(MissionPresentation.BuildEventCellTooltip("Docked", "Docked", shownClips: false));
            Assert.Null(MissionPresentation.BuildEventCellTooltip("", null, shownClips: true));
        }

        [Fact]
        public void IsDockEventWord_OnlyTheTwoMergeWords()
        {
            Assert.True(MissionPresentation.IsDockEventWord("Docked"));
            Assert.True(MissionPresentation.IsDockEventWord("Boarded"));
            Assert.False(MissionPresentation.IsDockEventWord("Undocked"));
            Assert.False(MissionPresentation.IsDockEventWord(""));
            Assert.False(MissionPresentation.IsDockEventWord(null));
        }

        private static MissionCompositionNode FindByStartEvent(
            List<MissionCompositionNode> roots, string startEvent)
        {
            for (int i = 0; i < roots.Count; i++)
            {
                MissionCompositionNode hit = FindByStartEvent(roots[i], startEvent);
                if (hit != null)
                    return hit;
            }
            return null;
        }

        private static MissionCompositionNode FindByStartEvent(
            MissionCompositionNode node, string startEvent)
        {
            if (node == null)
                return null;
            if (node.StartEvent == startEvent)
                return node;
            for (int i = 0; i < node.Children.Count; i++)
            {
                MissionCompositionNode hit = FindByStartEvent(node.Children[i], startEvent);
                if (hit != null)
                    return hit;
            }
            return null;
        }

        // ===================== T1.5 - the state tooltips =====================

        // catches: the period cell showing or explaining a period nobody flies (owner, 2026-12-29): the 30 s
        // of Settings > Looping on auto, an amber 30 for the 10 s a mission starts with, or an amber value
        // whose hover blames the wrong thing.
        [Theory]
        // Loop off: the player's own number, nothing on auto.
        [InlineData(false, false, 300.0, double.NaN, false, "300", false, MissionPresentation.PeriodTooltipLoopOff)]
        [InlineData(false, true, 0.0, double.NaN, false, "-", false, MissionPresentation.PeriodTooltipAutoLoopOff)]
        // A 10 min 12 s hop whose period nobody set.
        [InlineData(true, true, 0.0, 612.0, false, "10m", false,
            "Auto: one ship flies after the other, a launch about every 10m 12s.")]
        [InlineData(true, false, 10.0, 612.0, false, "10m", false,
            "No period set: one ship flies after the other, a launch about every 10m 12s.")]
        // The player's period, flown and not.
        [InlineData(true, false, 300.0, 300.0, true, "300", false, null)]
        [InlineData(true, false, 900.0, 900.0, false, "900", false, null)]
        [InlineData(true, false, 12.0, 30.6, true, "30s", true,
            "A launch every 30s, not the shorter period you set: at most 20 ships of a loop fly at once.")]
        [InlineData(true, false, 900.0, 9000.0, false, "2.5h", true,
            "A launch about every 2h 30m, not the period you set: each waits until the flight lines up again.")]
        // On, with no launch known: the number set.
        [InlineData(true, false, 300.0, double.NaN, false, "300", false, null)]
        [InlineData(true, true, 0.0, double.NaN, false, "-", false, null)]
        public void PeriodCell_ShowsAndExplainsTheTimeBetweenTwoLaunches(bool looping, bool auto, double setSeconds,
            double flownSeconds, bool overlaps, string text, bool amber, string hover)
        {
            var mission = new Mission("m", "t", "M")
            {
                LoopTimeUnit = auto ? LoopTimeUnit.Auto : LoopTimeUnit.Sec, LoopIntervalSeconds = setSeconds,
            };
            MissionPresentation.LoopPeriodState state = MissionPresentation.ResolveLoopPeriodState(
                looping, MissionLoopUnitBuilder.IsUntouchedInterval(mission), setSeconds, flownSeconds, overlaps);
            Assert.Equal(text, MissionsWindowUI.LoopPeriodCellText(state, auto,
                ParsekUI.FormatStoredLoopSeconds(setSeconds, mission.LoopTimeUnit), flownSeconds));
            Assert.Equal(amber, MissionPresentation.IsNotThePeriodSet(state));
            string tip = MissionsWindowUI.LoopPeriodCellTooltip(state, auto, flownSeconds);
            Assert.Equal(hover, tip);
            Assert.True((tip ?? "").Length <= TooltipEchoBudgetTests.BudgetChars(1355f, TooltipEchoBox.SingleLine), tip);
        }

        // catches: a flown time too long for the 26 px value field, or one that lost its unit.
        [Theory]
        [InlineData(5.0, "5s")]
        [InlineData(44.0, "44s")]
        [InlineData(90.0, "1.5m")]
        [InlineData(599.0, "10m")]
        [InlineData(3500.0, "58m")]
        [InlineData(9000.0, "2.5h")]
        public void FormatFlownPeriod_FitsTheValueField(double seconds, string text)
            => Assert.Equal(text, MissionsWindowUI.FormatFlownPeriod(seconds));

        // catches: PeriodTooltipLocked losing its OWN consumer. It survived the `locked`
        // parameter's removal because a route-owned mission renders its period as the label
        // "locked" carrying this text directly (MissionsWindowUI), which is a different
        // control from the unit button BuildPeriodStateTooltip feeds.
        [Fact]
        public void PeriodTooltipLocked_IsStillDrawnByTheRouteOwnedPeriodLabel()
        {
            string src = MissionsWindowUISourceFiles.ReadAll(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "Parsek", "UI")));

            Assert.True(DrawsThePeriodTooltipLockedConstant(src),
                "MissionsWindowUI must still DRAW MissionPresentation.PeriodTooltipLocked; "
                + "a mention in a comment is not a consumer");
            Assert.False(string.IsNullOrEmpty(MissionPresentation.PeriodTooltipLocked));
        }

        // anti-vacuity for the scan above: the constant survived the `locked` parameter's
        // removal precisely because a comment explains where its last consumer lives, so a
        // raw substring scan stays green after the draw site itself goes.
        [Fact]
        public void ThePeriodTooltipLockedScanRedsWhenTheOnlyMentionIsAComment()
        {
            string decoy =
                "            // The route-owned period label carries\n"
                + "            // MissionPresentation.PeriodTooltipLocked directly.\n"
                + "            GUILayout.Label(new GUIContent(\"locked\", null), style);\n";

            Assert.False(DrawsThePeriodTooltipLockedConstant(decoy));
            Assert.True(DrawsThePeriodTooltipLockedConstant(
                "            GUILayout.Label(new GUIContent(\"locked\",\n"
                + "                MissionPresentation.PeriodTooltipLocked), style);\n"));
        }

        /// <summary>
        /// True when <paramref name="src"/> reads
        /// <c>MissionPresentation.PeriodTooltipLocked</c> in CODE (comments blanked first).
        /// </summary>
        internal static bool DrawsThePeriodTooltipLockedConstant(string src)
        {
            // The locked cell draws the constant through BuildLockedPeriodTooltip (which appends
            // it after the qualified period), so either spelling is a live consumer.
            string code = SourceScanText.StripCSharpComments(src);
            return code.IndexOf("MissionPresentation.PeriodTooltipLocked", StringComparison.Ordinal) >= 0
                || code.IndexOf("MissionPresentation.BuildLockedPeriodTooltip(", StringComparison.Ordinal) >= 0;
        }

        [Fact]
        public void BuildNextLaunchCellTooltip_ExplainsTheStateWordsAndKeepsAmberReasons()
        {
            Assert.Equal(MissionPresentation.NextLaunchTooltipNotAligned,
                MissionPresentation.BuildNextLaunchCellTooltip("not aligned", null));
            Assert.Equal(MissionPresentation.NextLaunchTooltipContinuous,
                MissionPresentation.BuildNextLaunchCellTooltip("continuous", ""));
            // Fails if explaining the state word swallowed the amber reason the cell already had.
            Assert.Equal(
                MissionPresentation.NextLaunchTooltipNotAligned + "; station orbit drifted",
                MissionPresentation.BuildNextLaunchCellTooltip("not aligned", "station orbit drifted"));
            Assert.Equal("station orbit drifted",
                MissionPresentation.BuildNextLaunchCellTooltip("T- 2h 14m", "station orbit drifted"));
            Assert.Null(MissionPresentation.BuildNextLaunchCellTooltip("T- 2h 14m", null));
            Assert.Null(MissionPresentation.BuildNextLaunchCellTooltip("", null));
        }

        // catches: the Next launch cell's warning being dropped when the column went away
        // (Missions Model 1): it must ride the summary tooltip, after the detail, on ONE line.
        [Fact]
        public void BuildSummaryTooltip_AppendsTheNextLaunchNoteOnOneLine()
        {
            string sep = MissionPresentation.DetailFragmentSeparator;
            Assert.Equal("Y1, D12 - 3 vessels" + sep + "station orbit drifted",
                MissionPresentation.BuildSummaryTooltip("Y1, D12 - 3 vessels", "station orbit drifted"));
            Assert.Equal("Y1, D12", MissionPresentation.BuildSummaryTooltip("Y1, D12", null));
            Assert.Equal(MissionPresentation.NextLaunchToleranceWarning,
                MissionPresentation.BuildSummaryTooltip(
                    "", MissionPresentation.NextLaunchToleranceWarning));
            Assert.Null(MissionPresentation.BuildSummaryTooltip(null, ""));
            Assert.DoesNotContain("\n", MissionPresentation.BuildSummaryTooltip(
                "a", MissionPresentation.NextLaunchTooltipNotAligned));
        }

        // The tolerance-only warning used to be an amber tint with no words; it is the one
        // warning the tooltip spells itself, so pin that it says what it is about.
        [Fact]
        public void NextLaunchToleranceWarning_NamesTheLaunchAndTheTolerance()
        {
            Assert.Contains("next launch", MissionPresentation.NextLaunchToleranceWarning);
            Assert.Contains("tolerance", MissionPresentation.NextLaunchToleranceWarning);
            Assert.DoesNotContain("your timeline", MissionPresentation.NextLaunchToleranceWarning);
            Assert.DoesNotContain("committed", MissionPresentation.NextLaunchToleranceWarning);
        }

        // ---- Docked partner rows (the Events foldout's cross-link, moved) ----

        [Fact]
        public void BuildDockedPartnerLabel_NamesTheVesselAndItsMission()
        {
            Assert.Equal("Docked partner: CD (mission 'CD Freighter')",
                MissionPresentation.BuildDockedPartnerLabel("CD", "CD Freighter"));
            Assert.Equal("Docked partner: CD", MissionPresentation.BuildDockedPartnerLabel("CD", null));
            Assert.Equal("Docked partner: ?", MissionPresentation.BuildDockedPartnerLabel("", ""));
            Assert.Equal("Docked partner: CD (mission 'CD Freighter')",
                MissionPresentation.BuildRecordedDockPartnerLabel("CD (mission 'CD Freighter')"));
            Assert.Equal("Docked partner: ?", MissionPresentation.BuildRecordedDockPartnerLabel(null));
        }

        // catches: the recorded-dock rows duplicating the foreign-link rows (a "Docked by"
        // digest row already has its link's row), picking up a same-tree dock (no Go to, the
        // player is already in that mission), or resurfacing the digest's other rows - the
        // duplicate "launched" row among them.
        [Fact]
        public void SelectRecordedCrossMissionDocks_KeepsOnlyOwnedDocksWithAGoTo()
        {
            var digest = new List<MissionEventRow>
            {
                new MissionEventRow { UT = 1, Verb = MissionEventDigest.VerbLaunched, SubjectName = "A" },
                new MissionEventRow { UT = 2, Verb = MissionEventDigest.VerbLaunched, SubjectName = "A" },
                new MissionEventRow { UT = 3, Verb = MissionEventDigest.VerbDockedWith,
                    PartnerText = "CD (mission 'CD Freighter')", GoToRecordingId = "rec-cd",
                    SourceBranchPointId = "bp-1" },
                new MissionEventRow { UT = 4, Verb = MissionEventDigest.VerbDockedWith,
                    PartnerText = "B", GoToRecordingId = null, SourceBranchPointId = "bp-2" },
                new MissionEventRow { UT = 5, Verb = MissionEventDigest.VerbDockedBy,
                    PartnerText = "EF (mission 'EF')", GoToRecordingId = "rec-ef",
                    SourceBranchPointId = "bp-3" },
                new MissionEventRow { UT = 6, Verb = MissionEventDigest.VerbBoarded,
                    PartnerText = "Jeb (mission 'J')", GoToRecordingId = "rec-j",
                    SourceBranchPointId = "bp-4" },
                new MissionEventRow { UT = 7, Verb = MissionEventDigest.VerbUndocked, SubjectName = "A" },
            };
            List<MissionEventRow> rows = MissionPresentation.SelectRecordedCrossMissionDocks(digest);
            Assert.Equal(2, rows.Count);
            Assert.Equal("rec-cd", rows[0].GoToRecordingId);
            Assert.Equal("rec-j", rows[1].GoToRecordingId);
            Assert.Equal("Docked", MissionPresentation.RecordedDockEventWord(rows[0].Verb));
            Assert.Equal("Boarded", MissionPresentation.RecordedDockEventWord(rows[1].Verb));
            Assert.Empty(MissionPresentation.SelectRecordedCrossMissionDocks(null));
        }

        [Fact]
        public void FindDigestRowForBranchPoint_MatchesTheDockNotItsGapRow()
        {
            var digest = new List<MissionEventRow>
            {
                new MissionEventRow { Verb = MissionEventDigest.VerbGap, SourceBranchPointId = "bp-9",
                    GapSeconds = 7200 },
                new MissionEventRow { Verb = MissionEventDigest.VerbDockedBy, SourceBranchPointId = "bp-9",
                    GoToRecordingId = "rec-x" },
            };
            Assert.True(MissionPresentation.FindDigestRowForBranchPoint(digest, "bp-9", out MissionEventRow row));
            Assert.Equal("rec-x", row.GoToRecordingId);
            Assert.False(MissionPresentation.FindDigestRowForBranchPoint(digest, "bp-1", out row));
            Assert.Null(row.GoToRecordingId);
            Assert.False(MissionPresentation.FindDigestRowForBranchPoint(null, "bp-9", out row));
        }

        [Fact]
        public void BuildPartnerGoToTooltip_NamesTheMissionItOpens()
        {
            Assert.Equal("Show mission 'CD Freighter' in this list",
                MissionPresentation.BuildPartnerGoToTooltip("CD Freighter", "CD"));
            Assert.Contains("CD", MissionPresentation.BuildPartnerGoToTooltip(null, "CD"));
            Assert.False(string.IsNullOrEmpty(MissionPresentation.BuildPartnerGoToTooltip(null, null)));
        }

        [Fact]
        public void MissionStartEventText_IsTheFirstVesselRowsStartEvent()
        {
            Assert.Equal("", MissionPresentation.MissionStartEventText(null));
            Assert.Equal("", MissionPresentation.MissionStartEventText(new List<MissionVesselRow>()));
            Assert.Equal("Launch", MissionPresentation.MissionStartEventText(new List<MissionVesselRow>
            {
                new MissionVesselRow { StartEvent = "Launch" },
                new MissionVesselRow { StartEvent = "Decoupled" },
            }));
            Assert.Equal("", MissionPresentation.MissionStartEventText(new List<MissionVesselRow>
            {
                new MissionVesselRow { StartEvent = null },
            }));
        }

        [Fact]
        public void IncludeCheckboxTooltip_SaysItIsLoopMembershipNotVisibility()
        {
            // The F2 fix: fails if the tooltip stops correcting the "this hides the ghost"
            // assumption, which is the whole reason it exists.
            // Names what the box really covers (owner, 2026-12-29).
            Assert.Equal("Part of this mission's loop, Log and Profile. Its first flight still plays.",
                MissionPresentation.IncludeCheckboxTooltip);
            // The per-vessel box says the same and keeps its part on partly included ships.
            Assert.StartsWith("Part of this mission's loop, Log and Profile. Its first flight still plays.",
                MissionPresentation.VesselIncludeCheckboxTooltip);
            Assert.Contains("partly-included", MissionPresentation.VesselIncludeCheckboxTooltip);
            Assert.True(MissionPresentation.VesselIncludeCheckboxTooltip.Length <= 189);
        }

        // catches: the chapter header row's tri-state toggle going back to carrying no
        // explanation at all (finding P21). It is the only tri-state control in the mod and
        // was the only unlabelled one, and its "[~]" marker is defined nowhere else a player
        // can read - so the tooltip has to name the marker as well as what a click does.
        [Fact]
        public void ChapterIncludeCheckboxTooltip_ExplainsTheMixedMarkerAndTheClick()
        {
            string tip = MissionPresentation.ChapterIncludeCheckboxTooltip;

            Assert.Contains("this mission's loop, Log and Profile", tip);
            Assert.Contains("[~]", tip);
            Assert.Contains("Its first flight still plays", tip);
            Assert.DoesNotContain("loop unit", tip);
            // Single-line strip in the host Recordings window: 1355 px wide, budgeted at
            // 189 characters by TooltipEchoBudgetTests' Missions row.
            Assert.True(tip.Length <= 189,
                $"chapter tooltip is {tip.Length} chars; the host strip holds 189");
            Assert.DoesNotContain("\n", tip);
        }

        // ===================== T1.6 - the loop-conflict outcome =====================

        [Fact]
        public void BuildLoopMovedScreenMessage_NamesWinnerAndLosers()
        {
            Assert.Equal(
                "Loop moved to 'Munport Resupply'. It shares a flight with 'Munport Survey', so only one of them can loop.",
                MissionPresentation.BuildLoopMovedScreenMessage(
                    "Munport Resupply", new List<string> { "Munport Survey" }));
            Assert.Equal(
                "Loop moved to 'A'. It shares a flight with 'B' and 'C', so only one of them can loop.",
                MissionPresentation.BuildLoopMovedScreenMessage(
                    "A", new List<string> { "B", "C" }));
            Assert.Equal(
                "Loop moved to 'A'. It shares a flight with 'B', 'C' and 'D', so only one of them can loop.",
                MissionPresentation.BuildLoopMovedScreenMessage(
                    "A", new List<string> { "B", "C", "D" }));
        }

        // catches: the loop hover going back to the retired "several missions per flight" rule
        // or to words of the code ("unit", "recording tree").
        [Fact]
        public void LoopToggleTooltip_SaysWhatALoopIsAndCosts()
        {
            Assert.Equal("Fly this mission again and again as a ghost. It costs nothing and earns nothing.",
                MissionPresentation.LoopToggleTooltip);
        }

        [Fact]
        public void BuildLoopMovedScreenMessage_NothingCleared_PostsNothing()
        {
            // Fails if enabling a loop that took nothing from anyone still nags the player.
            Assert.Null(MissionPresentation.BuildLoopMovedScreenMessage("A", null));
            Assert.Null(MissionPresentation.BuildLoopMovedScreenMessage("A", new List<string>()));
        }

        [Fact]
        public void BuildLoopMovedScreenMessage_UnnamedMissionsReadAsPlaceholders()
        {
            Assert.Equal(
                "Loop moved to '(mission)'. It shares a flight with '(mission)', so only one of them can loop.",
                MissionPresentation.BuildLoopMovedScreenMessage("", new List<string> { null }));
        }

        // ===================== T2.1 - the narrative summary line =====================

        [Fact]
        public void BuildBodyPathText_MergesLegSequencesAndCollapsesBoundaryDuplicates()
        {
            // Fails if the body the next leg starts on (the one the previous leg ended on) is
            // repeated across the join, or the arrow changes.
            string path = MissionPresentation.BuildBodyPathText(new List<List<string>>
            {
                new List<string> { "Kerbin" },
                new List<string> { "Kerbin", "Mun" },
                new List<string> { "Mun", "Kerbin" },
            });
            Assert.Equal(
                "Kerbin" + MissionPresentation.SummarySpanArrow + "Mun"
                + MissionPresentation.SummarySpanArrow + "Kerbin",
                path);
        }

        [Fact]
        public void BuildBodyPathText_SingleBodyRendersBare_EmptyRendersNothing()
        {
            Assert.Equal("Kerbin", MissionPresentation.BuildBodyPathText(
                new List<List<string>> { new List<string> { "Kerbin", "Kerbin" } }));
            Assert.Null(MissionPresentation.BuildBodyPathText(new List<List<string>>()));
            Assert.Null(MissionPresentation.BuildBodyPathText(null));
            Assert.Null(MissionPresentation.BuildBodyPathText(
                new List<List<string>> { null, new List<string> { null, "" } }));
        }

        [Fact]
        public void BuildCrewNamesText_CapsAtThreeNamesWithACountForTheRest()
        {
            Assert.Equal("Jeb Kerman, Bob Kerman",
                MissionPresentation.BuildCrewNamesText(
                    new List<string> { "Jeb Kerman", "Bob Kerman" }));
            Assert.Equal("Jeb, Bob, Val +2",
                MissionPresentation.BuildCrewNamesText(
                    new List<string> { "Jeb", "Bob", "Val", "Bill", "Dun" }));
            Assert.Null(MissionPresentation.BuildCrewNamesText(new List<string>()));
            Assert.Null(MissionPresentation.BuildCrewNamesText(null));
        }

        [Fact]
        public void BuildNarrativeSummaryLine_BodyPathLeadsAndEveryPieceJoins()
        {
            string sep = MissionPresentation.SummarySeparator;
            string line = MissionPresentation.BuildNarrativeSummaryLine(
                "Kerbin → Mun", "Y1, D12", "Y1, D14", "2d 3h",
                "Jeb, Bob", 2, "Landed", "T- 2h 14m");
            // The countdown is the ONE marked-up segment: amber, the window's clamp colour. No
            // "Loops ~P" piece: the period cell beside the line shows the loop period.
            Assert.Equal(
                "Kerbin → Mun" + sep + "2d 3h" + sep + "Jeb, Bob" + sep + "Landed"
                + sep + "<color=#ffcc66>Next launch T- 2h 14m</color>",
                line);
            Assert.DoesNotContain("Loops", line);
            // The span dates are the tooltip's job once a body path leads the line.
            Assert.DoesNotContain("Y1, D12", line);
        }

        // catches: a warned countdown (drift / arrival / out-of-tolerance launch) reading exactly
        // like a plain one until hovered, now that every countdown is amber; and the marker
        // leaking onto a plain countdown or escaping the one coloured segment.
        [Fact]
        public void BuildNarrativeSummaryLine_WarnedCountdownCarriesTheMarker()
        {
            string sep = MissionPresentation.SummarySeparator;
            string plain = MissionPresentation.BuildNarrativeSummaryLine(
                "Kerbin → Mun", null, null, "2d 3h", null, 0, "Landed", "T- 2h 14m",
                nextLaunchWarned: false);
            string warned = MissionPresentation.BuildNarrativeSummaryLine(
                "Kerbin → Mun", null, null, "2d 3h", null, 0, "Landed", "T- 2h 14m",
                nextLaunchWarned: true);

            Assert.Equal("Kerbin → Mun" + sep + "2d 3h" + sep + "Landed"
                + sep + "<color=#ffcc66>Next launch T- 2h 14m</color>", plain);
            Assert.Equal("Kerbin → Mun" + sep + "2d 3h" + sep + "Landed"
                + sep + "<color=#ffcc66>Next launch T- 2h 14m (!)</color>", warned);
            Assert.Equal(" (!)", MissionPresentation.SummaryCountdownWarningMarker);

            // No countdown, no marker, even when a warning is set.
            string none = MissionPresentation.BuildNarrativeSummaryLine(
                "Kerbin", null, null, "2d", null, 0, "Landed", null, nextLaunchWarned: true);
            Assert.DoesNotContain("(!)", none);
        }

        // catches: the warned-countdown log firing every frame (or never), instead of once per
        // transition of a mission's marker.
        [Fact]
        public void RecordCountdownWarnedState_ReportsOnlyTransitions()
        {
            var last = new Dictionary<string, bool>();
            Assert.False(MissionPresentation.RecordCountdownWarnedState(last, "m1", false));
            Assert.False(MissionPresentation.RecordCountdownWarnedState(last, "m1", false));
            Assert.True(MissionPresentation.RecordCountdownWarnedState(last, "m1", true));
            Assert.False(MissionPresentation.RecordCountdownWarnedState(last, "m1", true));
            Assert.True(MissionPresentation.RecordCountdownWarnedState(last, "m1", false));
            // A first sighting already warned is a transition; another mission is its own key.
            Assert.True(MissionPresentation.RecordCountdownWarnedState(last, "m2", true));
            Assert.False(MissionPresentation.RecordCountdownWarnedState(last, null, true));
            Assert.False(MissionPresentation.RecordCountdownWarnedState(null, "m3", true));
        }

        // catches: the countdown colour drifting away from the amber the rest of the window
        // uses for the loop schedule (the locked period cell, the overlap-cap clamp).
        [Fact]
        public void SummaryCountdownColor_IsTheWindowsAmber()
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            UnityEngine.Color c = MissionsWindowUI.LoopPeriodClampColor;
            string hex = "#"
                + ((int)Math.Round(c.r * 255)).ToString("x2", ic)
                + ((int)Math.Round(c.g * 255)).ToString("x2", ic)
                + ((int)Math.Round(c.b * 255)).ToString("x2", ic);
            Assert.Equal(hex, MissionPresentation.SummaryCountdownColorHex);
        }

        // catches: a kerbal or body name that spells a real rich-text tag restyling the rest
        // of the summary line (or hiding it) once the label renders rich text.
        [Fact]
        public void BuildNarrativeSummaryLine_EscapesTagsInPlayerText()
        {
            string line = MissionPresentation.BuildNarrativeSummaryLine(
                "<b>Kerbin", null, null, null, "Jeb <color=red>Kerman", 1, "Landed",
                "T- 5m 0s");
            // The only '<' left on the line is the countdown's own markup.
            string withoutCountdown = line.Replace(
                "<color=#ffcc66>Next launch T- 5m 0s</color>", "");
            Assert.DoesNotContain("<", withoutCountdown);
            Assert.Contains(MissionPresentation.RichTextOpenReplacement + "b>Kerbin", line);
            Assert.Contains(
                "Jeb " + MissionPresentation.RichTextOpenReplacement + "color=red>Kerman", line);
        }

        // catches: the locked period cell's qualifier being lost when the cell went value-only
        // (owner decision 2026-09-30): it must ride the hover, ahead of the locked-state
        // sentence, on ONE line that fits the Missions help strip.
        [Fact]
        public void BuildLockedPeriodTooltip_CarriesTheQualifierOnOneLine()
        {
            string full = MissionsWindowUI.BuildScheduledPeriodCellDisplay(
                13 * 21600.0, 19 * 21600.0, ConstraintKind.Orbital, "Mun");
            string tip = MissionPresentation.BuildLockedPeriodTooltip(full);
            Assert.StartsWith(full, tip);
            Assert.Contains("(Mun window, varies)", tip);
            Assert.EndsWith(MissionPresentation.PeriodTooltipLocked, tip);
            Assert.DoesNotContain("\n", tip);
            Assert.True(tip.Length
                <= TooltipEchoBudgetTests.BudgetChars(1355f, TooltipEchoBox.SingleLine),
                "locked period tooltip is " + tip.Length + " chars");
            Assert.Equal(MissionPresentation.PeriodTooltipLocked,
                MissionPresentation.BuildLockedPeriodTooltip(null));
        }

        [Fact]
        public void EscapeRichText_ReplacesOnlyTheTagOpener()
        {
            Assert.Null(MissionPresentation.EscapeRichText(null));
            Assert.Equal("", MissionPresentation.EscapeRichText(""));
            Assert.Equal("Jeb Kerman", MissionPresentation.EscapeRichText("Jeb Kerman"));
            Assert.Equal("a ‹b> c", MissionPresentation.EscapeRichText("a <b> c"));
        }

        [Fact]
        public void BuildNarrativeSummaryLine_FallsBackToSpanDatesWithoutABodyPath()
        {
            // Fails if a mission with no derivable body path leads with a bare duration.
            string line = MissionPresentation.BuildNarrativeSummaryLine(
                null, "Y1, D12", "Y1, D14", "2d 3h", null, 0, "", null);
            Assert.Equal(
                "Y1, D12" + MissionPresentation.SummarySpanArrow + "Y1, D14"
                + MissionPresentation.SummarySeparator + "2d 3h",
                line);
        }

        [Fact]
        public void BuildNarrativeSummaryLine_UnnamedCrewFallsBackToTheCount()
        {
            string line = MissionPresentation.BuildNarrativeSummaryLine(
                "Kerbin", null, null, null, null, 3, null, null);
            Assert.Equal("Kerbin" + MissionPresentation.SummarySeparator + "3 crew", line);
        }

        [Fact]
        public void BuildSummaryDetailTooltip_CarriesTheFactsTheNarrativeDropped()
        {
            string tip = MissionPresentation.BuildSummaryDetailTooltip(
                "Y1, D12", "Y1, D14", 3,
                new List<string> { "Jeb Kerman", "Bob Kerman", "Val Kerman", "Bill Kerman" });
            // ONE line: the Recordings help strip is one line tall and its marquee scrolls
            // horizontally only, so a '\n' join would make the vessel count and the roster
            // unreachable.
            Assert.Equal(
                "Y1, D12" + MissionPresentation.SummarySpanArrow + "Y1, D14"
                + MissionPresentation.DetailFragmentSeparator + "3 vessels"
                + MissionPresentation.DetailFragmentSeparator
                + "Crew: Jeb Kerman, Bob Kerman, Val Kerman, Bill Kerman",
                tip);
            Assert.DoesNotContain("\n", tip);
        }

        [Fact]
        public void BuildSummaryDetailTooltip_NoDetail_FallsBackToTheGenericTooltip()
        {
            Assert.Equal(MissionPresentation.MissionSummaryTooltip,
                MissionPresentation.BuildSummaryDetailTooltip("", "", 0, null));
        }

        [Fact]
        public void ComputeSummaryFacts_CrewNamesInFirstAppearanceOrder()
        {
            // The launch leg names Jeb + Bob; the EVA leg adds Val (as an EvaCrewName). Fails if
            // the roster loses the EVA kerbal, double-counts a rider, or reorders away from
            // first appearance (legs walked by StartUT).
            BuildModels(
                new[]
                {
                    Leg("L", "C", 0, 0, 42, pods: 1,
                        crewNames: new[] { "Bob Kerman", "Jeb Kerman" }),
                    Leg("cont", "C2", 0, 42, 200, pods: 1,
                        crewNames: new[] { "Bob Kerman", "Jeb Kerman" },
                        terminal: TerminalState.Landed),
                    Leg("eva", "C3", 0, 50, 90, eva: "Val Kerman", vessel: "Val Kerman"),
                },
                new[]
                {
                    BP("bp1", BranchPointType.JointBreak, new[] { "L" },
                        new[] { "cont" }, splitCause: "DECOUPLE"),
                    BP("bp2", BranchPointType.EVA, new[] { "cont" }, new[] { "eva" }),
                },
                out MissionStructure structure, out MissionThroughLineView view,
                out List<MissionCompositionNode> roots);

            MissionPresentation.MissionSummaryFacts facts =
                MissionPresentation.ComputeSummaryFacts(structure, view, roots);

            Assert.Equal(
                new List<string> { "Bob Kerman", "Jeb Kerman", "Val Kerman" },
                facts.CrewNames);
            Assert.Equal(3, facts.CrewCount);
        }

        [Fact]
        public void GetBodyTransitionSequence_WalksPointsAndFallsBackToTheStartBody()
        {
            var rec = new Recording { RecordingId = "r1" };
            rec.Points.Add(new TrajectoryPoint { bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { bodyName = "Mun" });
            Assert.Equal(new List<string> { "Kerbin", "Mun" },
                RecordingSegmentLabels.GetBodyTransitionSequence(rec));

            var bare = new Recording { RecordingId = "r2", StartBodyName = "Eve" };
            Assert.Equal(new List<string> { "Eve" },
                RecordingSegmentLabels.GetBodyTransitionSequence(bare));

            Assert.Empty(RecordingSegmentLabels.GetBodyTransitionSequence(null));
        }

        [Fact]
        public void GetBodyTransitionSequence_OneBodyPointsFallThroughToTrackSections()
        {
            // Mirrors the segment-label ladder: a Points walk yielding ONE body must not block
            // the TrackSection walk that still carries the SOI crossing - otherwise the
            // Recordings tab's label and the Missions header describe the same recording with
            // two different body paths.
            var rec = new Recording { RecordingId = "r3" };
            rec.Points.Add(new TrajectoryPoint { bodyName = "Kerbin" });
            var section = new TrackSection
            {
                checkpoints = new List<OrbitSegment>
                {
                    new OrbitSegment { bodyName = "Kerbin" },
                    new OrbitSegment { bodyName = "Mun" },
                },
            };
            rec.TrackSections.Add(section);
            Assert.Equal(new List<string> { "Kerbin", "Mun" },
                RecordingSegmentLabels.GetBodyTransitionSequence(rec));

            // And with neither source carrying a transition, the single-body fallback prefers
            // SegmentBodyName over the lone point body - same order as the label.
            var single = new Recording { RecordingId = "r4", SegmentBodyName = "Duna" };
            single.Points.Add(new TrajectoryPoint { bodyName = "Ike" });
            Assert.Equal(new List<string> { "Duna" },
                RecordingSegmentLabels.GetBodyTransitionSequence(single));
        }

        [Fact]
        public void GetBodyTransitionSequence_CachesUntilTheContentSignatureMoves()
        {
            // The walk is O(Points) on a per-frame UI path, so the memo matters: same content
            // returns the SAME list instance; appending a point invalidates it.
            var rec = new Recording { RecordingId = "r5" };
            rec.Points.Add(new TrajectoryPoint { bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { bodyName = "Mun" });
            List<string> first = RecordingSegmentLabels.GetBodyTransitionSequence(rec);
            Assert.Same(first, RecordingSegmentLabels.GetBodyTransitionSequence(rec));

            rec.Points.Add(new TrajectoryPoint { bodyName = "Kerbin" });
            List<string> second = RecordingSegmentLabels.GetBodyTransitionSequence(rec);
            Assert.NotSame(first, second);
            Assert.Equal(new List<string> { "Kerbin", "Mun", "Kerbin" }, second);
        }

        [Fact]
        public void ComputeSummaryFacts_NamedAndCountOnlyLegsCombineByMax()
        {
            // A leg that recorded only a COUNT must not have its crew suppressed because some
            // other leg recorded names: the header would report a six-crew mission as one.
            BuildModels(
                new[]
                {
                    Leg("L", "C", 0, 0, 42, pods: 1, crewNames: new[] { "Jeb Kerman" }),
                    Leg("cont", "C2", 0, 42, 200, pods: 1, crew: 5,
                        terminal: TerminalState.Landed),
                },
                new[]
                {
                    BP("bp1", BranchPointType.JointBreak, new[] { "L" },
                        new[] { "cont" }, splitCause: "DECOUPLE"),
                },
                out MissionStructure structure, out MissionThroughLineView view,
                out List<MissionCompositionNode> roots);

            MissionPresentation.MissionSummaryFacts facts =
                MissionPresentation.ComputeSummaryFacts(structure, view, roots);

            Assert.Equal(5, facts.CrewCount);
            Assert.Equal(new List<string> { "Jeb Kerman" }, facts.CrewNames);
        }

        [Fact]
        public void CollectMainLineBodySequences_FollowsThePrimaryHeadAcrossLegs()
        {
            // The UI collector: main-line legs resolve their committed recordings' body
            // sequences in leg order; a missing primary head falls back to the view's first
            // root; a null tree yields null (the summary line then falls back to span dates).
            Recording l = Leg("L", "C", 0, 0, 42, pods: 1);
            l.Points.Add(new TrajectoryPoint { bodyName = "Kerbin" });
            Recording cont = Leg("cont", "C2", 0, 42, 200, pods: 1, terminal: TerminalState.Landed);
            cont.Points.Add(new TrajectoryPoint { bodyName = "Kerbin" });
            cont.Points.Add(new TrajectoryPoint { bodyName = "Mun" });

            var tree = Tree(new[] { l, cont },
                new[]
                {
                    BP("bp1", BranchPointType.JointBreak, new[] { "L" },
                        new[] { "cont" }, splitCause: "DECOUPLE"),
                });
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);

            List<List<string>> seqs = MissionsWindowUI.CollectMainLineBodySequences(tree, view, "L");
            Assert.NotNull(seqs);
            Assert.Equal("Kerbin" + MissionPresentation.SummarySpanArrow + "Mun",
                MissionPresentation.BuildBodyPathText(seqs));

            Assert.NotNull(MissionsWindowUI.CollectMainLineBodySequences(tree, view, null));
            Assert.Null(MissionsWindowUI.CollectMainLineBodySequences(null, view, "L"));
            Assert.Null(MissionsWindowUI.CollectMainLineBodySequences(tree, view, "nope"));
        }
    }
}
