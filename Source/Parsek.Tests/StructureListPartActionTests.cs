using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The mission Log's part-action, experiment and science-payout rows
    /// (MissionStructureList.PartActions.cs): what the player did to the vessel's parts,
    /// each experiment run, and the science each recording earned.
    /// </summary>
    [Collection("Sequential")]
    public class StructureListPartActionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public StructureListPartActionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionStructureBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
        }

        // --- Helpers ---

        private static Recording Rec(string id, double start, double end, string vessel = "V",
            TerminalState? terminal = TerminalState.Orbiting, string body = "Kerbin")
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = vessel,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = terminal,
                StartBodyName = body,
                TerminalOrbitBody = body,
            };
        }

        private static PartEvent Ev(double ut, PartEventType type, uint pid, string part,
            int module = 0, float value = 0f)
            => new PartEvent { ut = ut, eventType = type, partPersistentId = pid, partName = part,
                moduleIndex = module, value = value };

        private static RecordingTree Tree(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = recs[0].RecordingId };
            foreach (Recording r in recs) tree.Recordings[r.RecordingId] = r;
            return tree;
        }

        private static List<StructureStep> Build(RecordingTree tree, StructureLogDetail detail = null,
            Func<string, string> titles = null)
            => MissionStructureListBuilder.Build(tree, MissionStructureBuilder.Build(tree),
                titles, null, null, null, null, detail);

        private static List<StructureStep> Actions(List<StructureStep> steps)
            => steps.Where(s => s.Kind == StructureStepKind.PartAction
                                || s.Kind == StructureStepKind.Science).ToList();

        private static GameAction Credit(string recId, double ut, string subject, float amount,
            ScienceMethod method, string body = "Kerbin", string situation = "InSpaceLow",
            string biome = "")
            => new GameAction
            {
                Type = GameActionType.ScienceEarning,
                UT = ut,
                RecordingId = recId,
                SubjectId = subject,
                ExperimentId = subject.Split('@')[0],
                Body = body,
                Situation = situation,
                Biome = biome,
                ScienceAwarded = amount,
                Method = method,
            };

        // --- Heads and families ---

        [Fact]
        public void ActionHead_ShowsPlayerActions_HidesSignalsAndOtherRows()
        {
            Assert.Equal("Deployed", MissionStructureListBuilder.ActionHead(PartEventType.DeployableExtended));
            Assert.Equal("Gear deployed", MissionStructureListBuilder.ActionHead(PartEventType.GearDeployed));
            Assert.Equal("Bay opened", MissionStructureListBuilder.ActionHead(PartEventType.CargoBayOpened));
            Assert.Equal("Lights on", MissionStructureListBuilder.ActionHead(PartEventType.LightOn));
            Assert.Equal("Parachute deployed", MissionStructureListBuilder.ActionHead(PartEventType.ParachuteDeployed));
            Assert.Equal("Engine on", MissionStructureListBuilder.ActionHead(PartEventType.EngineIgnited));
            Assert.Equal("Started", MissionStructureListBuilder.ActionHead(PartEventType.ConverterActivated));
            Assert.Equal("Wheel broken", MissionStructureListBuilder.ActionHead(PartEventType.WheelBroken));
            Assert.Equal("Experiment", MissionStructureListBuilder.ActionHead(PartEventType.ScienceExperimentRun));
            // Continuous or momentary signals, motion the recorder cannot attribute, and the
            // events other rows already cover.
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.EngineThrottle));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.RCSActivated));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.RoboticMotionStarted));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.EvaJetpackThrustStarted));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.Decoupled));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.FairingJettisoned));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.Destroyed));
        }

        [Fact]
        public void ActionFamily_PairsEachOnWithItsOff()
        {
            Assert.Equal(MissionStructureListBuilder.ActionFamily(PartEventType.EngineIgnited),
                MissionStructureListBuilder.ActionFamily(PartEventType.EngineShutdown));
            Assert.Equal(MissionStructureListBuilder.ActionFamily(PartEventType.DeployableExtended),
                MissionStructureListBuilder.ActionFamily(PartEventType.DeployableRetracted));
            Assert.NotEqual(MissionStructureListBuilder.ActionFamily(PartEventType.LightOn),
                MissionStructureListBuilder.ActionFamily(PartEventType.LightBlinkEnabled));
            Assert.Equal(0, MissionStructureListBuilder.ActionFamily(PartEventType.Decoupled));
        }

        [Fact]
        public void SortRank_ActionsBeforeTheEndRowAtTheSameMoment()
        {
            Assert.True(MissionStructureListBuilder.SortRank(StructureStepKind.PartAction)
                        < MissionStructureListBuilder.SortRank(StructureStepKind.Terminal));
            Assert.True(MissionStructureListBuilder.SortRank(StructureStepKind.Science)
                        < MissionStructureListBuilder.SortRank(StructureStepKind.Terminal));
            Assert.True(MissionStructureListBuilder.SortRank(StructureStepKind.Staging)
                        < MissionStructureListBuilder.SortRank(StructureStepKind.PartAction));
        }

        // --- Part action rows ---

        [Fact]
        public void SimultaneousDeploys_AreOneGroupedRow()
        {
            var r = Rec("r", 0, 1000);
            for (uint pid = 1; pid <= 4; pid++)
                r.PartEvents.Add(Ev(300.0 + pid * 0.01, PartEventType.DeployableExtended, pid, "solarPanels4"));
            r.PartEvents.Add(Ev(300.02, PartEventType.LightOn, 9, "spotLight1"));

            List<StructureStep> rows = Actions(Build(Tree(r), titles: n => n == "solarPanels4" ? "OX-4L" : null));

            StructureStep deploy = Assert.Single(rows, s => s.Label.StartsWith("Deployed", StringComparison.Ordinal));
            Assert.Equal("Deployed (OX-4L x4)", deploy.Label);
            Assert.Equal(StructureStepKind.PartAction, deploy.Kind);
            Assert.Equal("V", deploy.VesselName);
            Assert.Equal("r", deploy.RecordingId);
            Assert.Single(rows, s => s.Label == "Lights on (spotLight1)");
        }

        [Fact]
        public void SeedsAtTheStart_AndRestatements_AreNotRows()
        {
            var r = Rec("r", 0, 1000);
            r.ChainId = "c";
            r.ChainIndex = 0;
            // The recorder's start seed (a panel already out on the pad) is no action.
            r.PartEvents.Add(Ev(0, PartEventType.DeployableExtended, 1, "panel"));
            r.PartEvents.Add(Ev(100, PartEventType.DeployableRetracted, 1, "panel"));
            var tail = Rec("tail", 500, 1000);
            tail.ChainId = "c";
            tail.ChainIndex = 1;
            r.ExplicitEndUT = 500;
            r.TerminalStateValue = null;
            // The continuation re-states the retracted panel at its start and later.
            tail.PartEvents.Add(Ev(500, PartEventType.DeployableRetracted, 1, "panel"));
            tail.PartEvents.Add(Ev(510, PartEventType.DeployableRetracted, 1, "panel"));
            tail.PartEvents.Add(Ev(600, PartEventType.DeployableExtended, 1, "panel"));

            List<StructureStep> rows = Actions(Build(Tree(r, tail)));

            Assert.Equal(new[] { "Retracted (panel)", "Deployed (panel)" }, rows.Select(s => s.Label).ToArray());
            Assert.Equal(100, rows[0].UT);
            Assert.Equal(600, rows[1].UT);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("actions: shown=2"));
        }

        [Fact]
        public void EnginesLitAtTheLaunchMoment_AreARow_OtherStartStatesAreNot()
        {
            var launch = Rec("l", 100, 1000);
            launch.LaunchSiteName = "LaunchPad";
            launch.PartEvents.Add(Ev(100, PartEventType.EngineIgnited, 1, "liquidEngine"));
            launch.PartEvents.Add(Ev(100, PartEventType.LightOn, 2, "spotLight1"));
            Assert.Equal(new[] { "Engine on (liquidEngine)" },
                Actions(Build(Tree(launch))).Select(s => s.Label).ToArray());

            // A recording that starts in flight found the engine already burning.
            var inFlight = Rec("f", 100, 1000);
            inFlight.PartEvents.Add(Ev(100, PartEventType.EngineIgnited, 1, "liquidEngine"));
            Assert.Empty(Actions(Build(Tree(inFlight))));
        }

        [Fact]
        public void EngineThrottleTaps_InsideOneBurn_AndFlickers_AreMerged()
        {
            var r = Rec("r", 0, 2000);
            // A burn 100..200 with an autopilot tap at 150 (off 0.1 s), then a flicker at 500.
            r.PartEvents.Add(Ev(100, PartEventType.EngineIgnited, 5, "liquidEngine"));
            r.PartEvents.Add(Ev(150, PartEventType.EngineShutdown, 5, "liquidEngine"));
            r.PartEvents.Add(Ev(150.1, PartEventType.EngineIgnited, 5, "liquidEngine"));
            r.PartEvents.Add(Ev(200, PartEventType.EngineShutdown, 5, "liquidEngine"));
            r.PartEvents.Add(Ev(500, PartEventType.EngineIgnited, 5, "liquidEngine"));
            r.PartEvents.Add(Ev(500.04, PartEventType.EngineShutdown, 5, "liquidEngine"));
            // A short real burn stays.
            r.PartEvents.Add(Ev(800, PartEventType.EngineIgnited, 5, "liquidEngine"));
            r.PartEvents.Add(Ev(801.5, PartEventType.EngineShutdown, 5, "liquidEngine"));

            List<StructureStep> rows = Actions(Build(Tree(r)));

            // One row per burn, at its start, with how long it ran: 100..200 and 800..801.5.
            Assert.Equal(new[] { 100.0, 800.0 }, rows.Select(s => s.UT).ToArray());
            Assert.Equal(new[] { "Engine running 1m 40s (liquidEngine)", "Engine running 1s (liquidEngine)" },
                rows.Select(s => s.Label).ToArray());
            Assert.Contains(logLines, l => l.Contains("engineGaps=1") && l.Contains("engineBlips=1")
                                           && l.Contains("engineFirings=2") && l.Contains("engineRunRows=2"));
        }

        [Fact]
        public void EngineTwoModules_AreTwoEngines()
        {
            var r = Rec("r", 0, 2000);
            // A multi-mode engine: module 0 shuts down while module 1 lights; neither merges
            // with the other's events.
            r.PartEvents.Add(Ev(100, PartEventType.EngineIgnited, 5, "rapier", module: 0));
            r.PartEvents.Add(Ev(300, PartEventType.EngineShutdown, 5, "rapier", module: 0));
            r.PartEvents.Add(Ev(301, PartEventType.EngineIgnited, 5, "rapier", module: 1));

            List<StructureStep> rows = Actions(Build(Tree(r)));

            // Module 0 burned 100..300; module 1 is still burning when the recording ends.
            Assert.Equal(new[] { "Engine running 3m 20s (rapier)", "Engine on (rapier)" },
                rows.Select(s => s.Label).ToArray());
        }

        // catches: a player's orbit trim (many short burns of one engine, a few seconds to
        // a minute apart) flooding the Log with on / off rows instead of one row whose
        // expander lists each burn, and a long coast not starting a new row.
        [Fact]
        public void BurnsOfOneEngine_LessThanTwoMinutesApart_AreOneRowWithAnExpander()
        {
            var r = Rec("r", 0, 5000);
            void Burn(double on, double off)
            {
                r.PartEvents.Add(Ev(on, PartEventType.EngineIgnited, 5, "liquidEngine"));
                r.PartEvents.Add(Ev(off, PartEventType.EngineShutdown, 5, "liquidEngine"));
            }
            Burn(1000, 1045);   // 45 s
            Burn(1060, 1065);   // 15 s coast, 5 s
            Burn(1112, 1113.4); // 47 s coast, 1.4 s
            Burn(1229, 1232);   // 115.6 s coast: still the same row, 3 s
            Burn(1400, 1420);   // 168 s coast: a new row
            List<StructureStep> rows = Actions(Build(Tree(r)));

            Assert.Equal(new[] { "Engine running 54s in 4 burns (liquidEngine)", "Engine running 20s (liquidEngine)" },
                rows.Select(s => s.Label).ToArray());
            Assert.Equal(1000, rows[0].UT);
            Assert.Equal(new[] { 1000.0, 1060.0, 1112.0, 1229.0 }, rows[0].SubSteps.Select(b => b.UT).ToArray());
            Assert.Equal(new[] { "Burn 45s", "Burn 5s", "Burn 1s", "Burn 3s" },
                rows[0].SubSteps.Select(b => b.Label).ToArray());
            Assert.Null(rows[1].SubSteps);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("engineFirings=5")
                                           && l.Contains("engineRunRows=2") && l.Contains("engineRunGrouped=1"));
        }

        // catches: engines lit and cut together (one action group, a cluster) reading as one
        // row per engine, and a cluster grouping with a different engine's burns.
        [Fact]
        public void EnginesFiredTogether_AreOneRow_OtherEnginesKeepTheirOwn()
        {
            var r = Rec("r", 0, 5000);
            for (uint pid = 1; pid <= 4; pid++)
            {
                r.PartEvents.Add(Ev(100 + pid * 0.02, PartEventType.EngineIgnited, pid, "liquidEngine"));
                r.PartEvents.Add(Ev(160 + pid * 0.02, PartEventType.EngineShutdown, pid, "liquidEngine"));
            }
            r.PartEvents.Add(Ev(200, PartEventType.EngineIgnited, 9, "nuke"));
            r.PartEvents.Add(Ev(230, PartEventType.EngineShutdown, 9, "nuke"));
            List<StructureStep> rows = Actions(Build(Tree(r)));

            Assert.Equal(new[] { "Engine running 1m 0s (liquidEngine x4)", "Engine running 30s (nuke)" },
                rows.Select(s => s.Label).ToArray());
            Assert.All(rows, s => Assert.Null(s.SubSteps));
        }

        // catches: a burn that crosses a chain cut (the recorder closes the engine out at the
        // cut and re-seeds it on the next segment) reading as a lone "Engine on" on one
        // segment and a lone "Engine off" on the next.
        [Fact]
        public void BurnAcrossAChainCut_IsOneRow_OnTheSegmentItStarted()
        {
            var a = Rec("a", 0, 500);
            a.ChainId = "c";
            a.ChainIndex = 0;
            var b = Rec("b", 500, 2000);
            b.ChainId = "c";
            b.ChainIndex = 1;
            a.PartEvents.Add(Ev(400, PartEventType.EngineIgnited, 5, "liquidEngine"));
            a.PartEvents.Add(Ev(500, PartEventType.EngineShutdown, 5, "liquidEngine"));
            b.PartEvents.Add(Ev(500, PartEventType.EngineIgnited, 5, "liquidEngine"));
            b.PartEvents.Add(Ev(560, PartEventType.EngineShutdown, 5, "liquidEngine"));
            List<StructureStep> rows = Actions(Build(Tree(a, b)));

            Assert.Equal(new[] { "Engine running 2m 40s (liquidEngine)" }, rows.Select(s => s.Label).ToArray());
            Assert.Equal("a", rows[0].RecordingId);
            Assert.Equal(400, rows[0].UT);
            Assert.Contains(logLines, l => l.Contains("engineFiringsAcross=1"));
        }

        // catches: a burn that crosses a chain cut and is still burning when the next
        // segment ends (no "off" anywhere, only the recorder's close-outs) timed to the first
        // cut instead of to the close-out where it stopped.
        [Fact]
        public void BurnAcrossAChainCut_EndingInTheNextSegmentsCloseOut_RunsToThatCloseOut()
        {
            var a = Rec("a", 0, 500);
            a.ChainId = "c";
            a.ChainIndex = 0;
            var b = Rec("b", 500, 2000);
            b.ChainId = "c";
            b.ChainIndex = 1;
            a.PartEvents.Add(Ev(400, PartEventType.EngineIgnited, 5, "liquidEngine"));
            a.PartEvents.Add(Ev(500, PartEventType.EngineShutdown, 5, "liquidEngine"));
            b.PartEvents.Add(Ev(500, PartEventType.EngineIgnited, 5, "liquidEngine"));
            b.PartEvents.Add(Ev(2000, PartEventType.EngineShutdown, 5, "liquidEngine"));
            List<StructureStep> rows = Actions(Build(Tree(a, b)));

            Assert.Equal(new[] { "Engine running 26m 40s (liquidEngine)" }, rows.Select(s => s.Label).ToArray());
            Assert.Equal("a", rows[0].RecordingId);
        }

        // catches: two expander rows starting together on one recording sharing one open
        // state (a click on one caret opening both).
        [Fact]
        public void ExpanderKey_TellsApartTwoRowsStartingTogether()
        {
            var x = new StructureStep { RecordingId = "r", UT = 100, SortPid = 1, Label = "Engine running 9s in 2 burns (a)" };
            var y = new StructureStep { RecordingId = "r", UT = 100, SortPid = 2, Label = "Engine running 4s in 2 burns (b)" };
            Assert.NotEqual(StructureListWindowUI.ExpanderKey(x), StructureListWindowUI.ExpanderKey(y));
            Assert.Equal(StructureListWindowUI.ExpanderKey(x), StructureListWindowUI.ExpanderKey(x));
        }

        [Fact]
        public void EngineRunHead_ReadsTheBurnTime_AndTheBurnCount()
        {
            Assert.Equal("Engine running 34s", MissionStructureListBuilder.EngineRunHead(34.9, 1));
            Assert.Equal("Engine running 1m 5s in 5 burns", MissionStructureListBuilder.EngineRunHead(65, 5));
            Assert.Equal("<1s", MissionStructureListBuilder.BurnDuration(0.6));
            Assert.Equal("2m 6s", MissionStructureListBuilder.BurnDuration(126));
        }

        // catches: the expander lines counting their T+ from somewhere other than the Log's
        // first row, and the hover losing its game date.
        [Fact]
        public void SubStepTimes_CountFromTheFirstRow_AndTheHoverLeadsWithTheGameTime()
        {
            var steps = new List<StructureStep>
            {
                new StructureStep { UT = 100, Label = "Launch" },
                new StructureStep
                {
                    UT = 200, Label = "Engine running 9s in 2 burns (x)",
                    SubSteps = new List<StructureSubStep>
                    {
                        new StructureSubStep { UT = 200, Label = "Burn 4s" },
                        new StructureSubStep { UT = 3800, Label = "Burn 5s" },
                    },
                },
            };
            string[][] cells = StructureTimeFormatter.FormatSubStepTimes(steps, GameCalendar.StockKerbin);
            Assert.Null(cells[0]);
            Assert.Equal(new[] { "T+0:01:40", "T+1:01:40" }, cells[1]);
            Assert.Equal("Y1, D2, 01:00:00 - Touchdown",
                StructureTimeFormatter.GameTimeHover("Y1, D2, 01:00:00", "Touchdown"));
            Assert.Equal("Touchdown", StructureTimeFormatter.GameTimeHover("", "Touchdown"));
            Assert.Equal("Y1, D2", StructureTimeFormatter.GameTimeHover("Y1, D2", null));
        }

        [Fact]
        public void CloseOutAtTheEnd_OfARecoveredFlight_IsNotARow()
        {
            var r = Rec("r", 0, 1000, terminal: TerminalState.Recovered);
            r.PartEvents.Add(Ev(400, PartEventType.ParachuteDeployed, 3, "parachuteSingle"));
            // Recovery strips the chute 0.04 s before the end.
            r.PartEvents.Add(Ev(999.96, PartEventType.ParachuteCut, 3, "parachuteSingle"));
            // The recorder's own close-out of a still-running engine at the end.
            var s = Rec("s", 0, 2000, terminal: TerminalState.Orbiting);
            s.PartEvents.Add(Ev(100, PartEventType.EngineIgnited, 4, "liquidEngine"));
            s.PartEvents.Add(Ev(2000, PartEventType.EngineShutdown, 4, "liquidEngine"));

            List<StructureStep> rows = Actions(Build(Tree(r)));
            Assert.Equal(new[] { "Parachute deployed (parachuteSingle)" }, rows.Select(x => x.Label).ToArray());

            // The engine burned until the recording ended: one row, timed to the end.
            rows = Actions(Build(Tree(s)));
            Assert.Equal(new[] { "Engine running 31m 40s (liquidEngine)" }, rows.Select(x => x.Label).ToArray());
        }

        [Fact]
        public void CloseOutAtAStage_TheRecordingOwns_IsNotARow()
        {
            var parent = Rec("p", 0, 1000);
            var child = Rec("c", 100, 1000, vessel: "Booster");
            child.IsDebris = true;
            parent.ChildBranchPointId = "bp";
            child.ParentBranchPointId = "bp";
            parent.PartEvents.Add(Ev(10, PartEventType.EngineIgnited, 7, "solidBooster"));
            // The booster's engine closes out on the parent the moment it leaves.
            parent.PartEvents.Add(Ev(100.02, PartEventType.EngineShutdown, 7, "solidBooster"));
            var tree = Tree(parent, child);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", Type = BranchPointType.JointBreak, UT = 100,
                SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "p" },
                ChildRecordingIds = new List<string> { "c" },
            });

            List<StructureStep> rows = Actions(Build(tree));

            // The close-out is no "Engine off" row, but it is where the booster's burn ended.
            Assert.Equal(new[] { "Engine running 1m 30s (solidBooster)" }, rows.Select(x => x.Label).ToArray());
        }

        [Fact]
        public void SameActionOnTwoRecordings_IsOneRow()
        {
            var a = Rec("a", 0, 1000);
            var b = Rec("b", 0, 1000, vessel: "W");
            a.PartEvents.Add(Ev(300.0, PartEventType.GearDeployed, 8, "landingLeg"));
            b.PartEvents.Add(Ev(300.2, PartEventType.GearDeployed, 8, "landingLeg"));
            // The same part much later is a second action.
            b.PartEvents.Add(Ev(700.0, PartEventType.GearRetracted, 8, "landingLeg"));

            List<StructureStep> rows = Actions(Build(Tree(a, b)));

            Assert.Single(rows, s => s.Label.StartsWith("Gear deployed", StringComparison.Ordinal));
            Assert.Single(rows, s => s.Label.StartsWith("Gear retracted", StringComparison.Ordinal));
        }

        [Fact]
        public void DebrisRecordings_WriteNoActionRows()
        {
            var r = Rec("r", 0, 1000);
            var d = Rec("d", 0, 1000, vessel: "Debris");
            d.IsDebris = true;
            d.PartEvents.Add(Ev(300, PartEventType.LightOn, 8, "spotLight1"));

            Assert.Empty(Actions(Build(Tree(r, d))));
        }

        [Fact]
        public void ActionLocation_IsTheBodyTheTrajectoryWasAt()
        {
            var r = Rec("r", 0, 5000, body: "Kerbin");
            r.Points.Add(new TrajectoryPoint { ut = 0, bodyName = "Kerbin" });
            r.Points.Add(new TrajectoryPoint { ut = 1000, bodyName = "Kerbin" });
            r.Points.Add(new TrajectoryPoint { ut = 2000, bodyName = "Mun" });
            r.OrbitSegments.Add(new OrbitSegment { startUT = 3000, endUT = 4000, bodyName = "Minmus" });
            r.PartEvents.Add(Ev(500, PartEventType.LightOn, 1, "light"));
            r.PartEvents.Add(Ev(2500, PartEventType.LightOff, 1, "light"));
            r.PartEvents.Add(Ev(3500, PartEventType.LightOn, 1, "light"));

            List<StructureStep> rows = Actions(Build(Tree(r)));

            Assert.Equal(new[] { "Kerbin", "Mun", "Minmus" }, rows.Select(s => s.Location).ToArray());
        }

        [Fact]
        public void BodyAtUT_PrefersACoveringOrbitSegment_ElseTheLastSample()
        {
            var r = Rec("r", 0, 100);
            Assert.Null(StructureLocationFormatter.BodyAtUT(r, 50));
            r.Points.Add(new TrajectoryPoint { ut = 10, bodyName = "Eve" });
            r.Points.Add(new TrajectoryPoint { ut = 20, bodyName = "Gilly" });
            Assert.Null(StructureLocationFormatter.BodyAtUT(r, 5));
            Assert.Equal("Eve", StructureLocationFormatter.BodyAtUT(r, 15));
            Assert.Equal("Gilly", StructureLocationFormatter.BodyAtUT(r, 25));
            r.OrbitSegments.Add(new OrbitSegment { startUT = 12, endUT = 30, bodyName = "Sun" });
            Assert.Equal("Sun", StructureLocationFormatter.BodyAtUT(r, 25));
            // With no sample the row keeps the start body.
            Assert.Equal("Kerbin", StructureLocationFormatter.AtRecordingTrajectory(Rec("x", 0, 100), 50));
        }

        // --- Experiment rows ---

        [Fact]
        public void ExperimentRun_NamesTheExperimentAndSituation()
        {
            var r = Rec("r", 0, 1000);
            r.PartEvents.Add(Ev(300, PartEventType.ScienceExperimentRun, 2, "sensorThermometer",
                module: 1, value: 16f));
            r.PartEvents.Add(Ev(300.01, PartEventType.ScienceExperimentRun, 3, "GooExperiment",
                module: 0, value: 16f));
            var detail = new StructureLogDetail
            {
                ExperimentOfPart = (part, idx) => part == "sensorThermometer" && idx == 1 ? "temperatureScan"
                    : part == "GooExperiment" ? "mysteryGoo" : null,
                ExperimentTitle = id => id == "temperatureScan" ? "Temperature Scan" : null,
            };

            StructureStep row = Assert.Single(Actions(Build(Tree(r), detail)));

            Assert.Equal(StructureStepKind.Science, row.Kind);
            Assert.Equal("Experiments: Mystery Goo, Temperature Scan (in space low)", row.Tooltip ?? row.Label);
        }

        [Fact]
        public void ExperimentRun_IsNeverASeed_EvenAtTheRecordingStart()
        {
            var r = Rec("r", 0, 1000);
            r.PartEvents.Add(Ev(0, PartEventType.ScienceExperimentRun, 2, "crewCabin", module: -1, value: 1f));
            r.PartEvents.Add(Ev(50, PartEventType.ScienceExperimentRun, 2, "crewCabin", module: -1, value: 1f));

            List<StructureStep> rows = Actions(Build(Tree(r)));

            Assert.Equal(2, rows.Count);
            Assert.All(rows, s => Assert.Equal("Experiment: crewCabin (landed)", s.Label));
        }

        [Fact]
        public void ExperimentSituationText_MapsTheStockFlags()
        {
            Assert.Equal("landed", MissionStructureListBuilder.ExperimentSituationText(1));
            Assert.Equal("splashed", MissionStructureListBuilder.ExperimentSituationText(2));
            Assert.Equal("flying low", MissionStructureListBuilder.ExperimentSituationText(4));
            Assert.Equal("flying high", MissionStructureListBuilder.ExperimentSituationText(8));
            Assert.Equal("in space low", MissionStructureListBuilder.ExperimentSituationText(16));
            Assert.Equal("in space high", MissionStructureListBuilder.ExperimentSituationText(32));
            Assert.Null(MissionStructureListBuilder.ExperimentSituationText(0));
            Assert.Null(MissionStructureListBuilder.ExperimentSituationText(3));
        }

        [Fact]
        public void ExperimentNames_FallBackToSpacedWords()
        {
            Assert.Equal("Mystery Goo", MissionStructureListBuilder.SpaceWords("mysteryGoo"));
            Assert.Equal("Crew Report", MissionStructureListBuilder.SpaceWords("crewReport"));
            Assert.Equal("Eva Report", MissionStructureListBuilder.ExperimentDisplayName(null, "evaReport"));
            var detail = new StructureLogDetail { ExperimentTitle = id => "EVA Report" };
            Assert.Equal("EVA Report", MissionStructureListBuilder.ExperimentDisplayName(detail, "evaReport"));
            Assert.Equal("crewReport", MissionStructureListBuilder.ExperimentIdOfSubject("crewReport@KerbinSrfLandedLaunchPad"));
            Assert.Equal("crewReport", MissionStructureListBuilder.ExperimentIdOfSubject("crewReport"));
            Assert.Null(MissionStructureListBuilder.ExperimentIdOfSubject("@Kerbin"));
            Assert.Null(MissionStructureListBuilder.ExperimentIdOfSubject(null));
        }

        // --- Science payout rows ---

        [Fact]
        public void ScienceRecovered_InOneFrame_IsOneRowWithTheTotal()
        {
            var r = Rec("r", 0, 1000, terminal: TerminalState.Recovered);
            var detail = new StructureLogDetail
            {
                LedgerActions = new List<GameAction>
                {
                    Credit("r", 1000, "crewReport@KerbinSrfLandedLaunchPad", 1.5f, ScienceMethod.Recovered,
                        situation: "SrfLanded", biome: "LaunchPad"),
                    Credit("r", 1000.2, "temperatureScan@KerbinSrfLandedLaunchPad", 2.25f, ScienceMethod.Recovered,
                        situation: "SrfLanded", biome: "LaunchPad"),
                    // Another recording's payout and a non-science row are not this Log's.
                    Credit("other", 1000, "crewReport@MunInSpaceLow", 9f, ScienceMethod.Recovered),
                    new GameAction { Type = GameActionType.FundsEarning, UT = 1000, RecordingId = "r" },
                },
                ExperimentTitle = id => id == "temperatureScan" ? "Temperature Scan" : null,
            };

            List<StructureStep> rows = Build(Tree(r), detail)
                .Where(s => s.Kind == StructureStepKind.Science).ToList();

            StructureStep row = Assert.Single(rows);
            Assert.Equal("Science recovered (Crew Report, Temperature Scan) +3.8", row.Tooltip ?? row.Label);
            Assert.Equal("Kerbin, Launch Pad", row.Location);
            // The payout reads before the End row at the same moment.
            List<StructureStep> all = Build(Tree(r), detail);
            Assert.True(all.IndexOf(all.Single(s => s.Kind == StructureStepKind.Science))
                        < all.IndexOf(all.Single(s => s.Kind == StructureStepKind.Terminal)));
        }

        [Fact]
        public void ScienceTransmitted_AtDifferentTimes_AreSeparateRows()
        {
            var r = Rec("r", 0, 5000);
            var detail = new StructureLogDetail
            {
                LedgerActions = new List<GameAction>
                {
                    Credit("r", 1200, "mysteryGoo@KerbinInSpaceLow", 4f, ScienceMethod.Transmitted),
                    Credit("r", 3400, "mysteryGoo@MunInSpaceHigh", 6f, ScienceMethod.Transmitted, body: "Mun",
                        situation: "InSpaceHigh"),
                },
            };

            List<StructureStep> rows = Build(Tree(r), detail)
                .Where(s => s.Kind == StructureStepKind.Science).ToList();

            Assert.Equal(new[] { "Science transmitted (Mystery Goo) +4", "Science transmitted (Mystery Goo) +6" },
                rows.Select(s => s.Label).ToArray());
            // In space the biome is not shown; the subject's body is.
            Assert.Equal(new[] { "Kerbin", "Mun" }, rows.Select(s => s.Location).ToArray());
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("credits=2"));
        }

        [Fact]
        public void NoLedger_NoPayoutRows()
        {
            var r = Rec("r", 0, 1000);
            Assert.DoesNotContain(Build(Tree(r)), s => s.Kind == StructureStepKind.Science);
        }

        // --- Recorder and ghost sides ---

        [Fact]
        public void RecorderExperimentEvent_CarriesModuleAndSituation()
        {
            PartEvent pe = FlightRecorder.BuildScienceExperimentRunEvent(42, "sensorBarometer", 123.5, 2, 16);
            Assert.Equal(PartEventType.ScienceExperimentRun, pe.eventType);
            Assert.Equal(42u, pe.partPersistentId);
            Assert.Equal("sensorBarometer", pe.partName);
            Assert.Equal(123.5, pe.ut);
            Assert.Equal(2, pe.moduleIndex);
            Assert.Equal(16f, pe.value);
            Assert.Equal("unknown", FlightRecorder.BuildScienceExperimentRunEvent(1, null, 0, -1, 0).partName);
        }

        [Fact]
        public void RecorderFindsTheModuleThatRanTheExperiment()
        {
            var ids = new List<string> { null, "mysteryGoo", null, "temperatureScan" };
            Assert.Equal(3, FlightRecorder.FindExperimentModuleIndex(ids, "temperatureScan"));
            Assert.Equal(1, FlightRecorder.FindExperimentModuleIndex(ids, "mysteryGoo"));
            // Unknown id with two science modules: no guess.
            Assert.Equal(-1, FlightRecorder.FindExperimentModuleIndex(ids, "crewReport"));
            // Unknown id with one science module: that one.
            Assert.Equal(2, FlightRecorder.FindExperimentModuleIndex(new List<string> { null, null, "x" }, "y"));
            Assert.Equal(-1, FlightRecorder.FindExperimentModuleIndex(null, "x"));
            Assert.Equal("mysteryGoo", FlightRecorder.ExperimentIdOfSubject("mysteryGoo@KerbinFlyingLow"));
        }

        [Fact]
        public void ExperimentRun_ChangesNothingOnTheGhost()
        {
            Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(PartEventType.ScienceExperimentRun));
        }

        // A recorder that takes over an open valve, or stops watching one, did not touch it.
        [Fact]
        public void ADrainValve_ShowsWhatHappenedToIt_NotTheRecordersHandOvers()
        {
            Recording rec = Rec("a", 100, 900);
            rec.PartEvents.Add(Ev(150, PartEventType.DrainValveOpened, 1, "ReleaseValve", 1, -10f));
            rec.PartEvents.Add(Ev(200, PartEventType.DrainValveClosed, 1, "ReleaseValve", 0, 0f));
            rec.PartEvents.Add(Ev(300, PartEventType.DrainValveOpened, 1, "ReleaseValve", 1, 10f));
            rec.PartEvents.Add(Ev(310, PartEventType.DrainValveOpened, 1, "ReleaseValve", 1, 5f));
            rec.PartEvents.Add(Ev(320, PartEventType.DrainValveClosed, 1, "ReleaseValve", 0, -2f));
            rec.PartEvents.Add(Ev(321, PartEventType.DrainValveOpened, 1, "ReleaseValve", 1, -5f));
            rec.PartEvents.Add(Ev(400, PartEventType.DrainValveClosed, 1, "ReleaseValve", 0, -1f));
            Assert.Equal(new[] { (200.0, "Valve closed"), (300.0, "Valve opened"), (400.0, "Valve closed") },
                Actions(Build(Tree(rec))).Select(s => (s.UT, s.Label.Split('(')[0].Trim())));
        }
    }
}
