using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;
using Trigger = Parsek.ParsekFlight.PostSwitchAutoRecordTrigger;
using Watch = Parsek.ParsekFlightPostSwitchAutoRecord;

namespace Parsek.Tests
{
    /// <summary>
    /// The first change of the next ship saves the crashed flight and takes it out of Revert's reach, so
    /// while one waits only what the player does may count (design 5.4 game rule 11). Every story ends at
    /// the watcher's own answer: would a recording start now.
    /// </summary>
    [Collection("Sequential")]
    public class WaitingCrashedFlightWatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Dictionary<string, double> tanks = new Dictionary<string, double>
        {
            { "LiquidFuel", 100.0 }, { "Oxidizer", 100.0 }, { "Ore", 50.0 }, { "Supplies", 30.0 },
        };
        private readonly ModuleResourceConverter fuelCell = Module<ModuleResourceConverter>("ModuleResourceConverter");
        private readonly ModuleResourceHarvester drill = Module<ModuleResourceHarvester>("ModuleResourceHarvester");
        private readonly ModuleEngines engine = Module<ModuleEngines>("ModuleEngines");
        private readonly ModuleResourceDrain valve = Module<ModuleResourceDrain>("ModuleResourceDrain");
        private readonly ModuleDeployableSolarPanel panel = Module<ModuleDeployableSolarPanel>("ModuleDeployableSolarPanel");
        private readonly Vessel ship;
        private readonly Part part;
        private ParsekFlight.PostSwitchAutoRecordState watch;
        private double ut = 100.0;

        public WaitingCrashedFlightWatchTests()
        {
            ResetAll();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            fuelCell.IsActivated = drill.IsActivated = true;
            ship = MakeVessel("base", fuelCell, drill, engine, valve, panel);
            ship.vesselType = VesselType.Base;
            part = ship.parts[0];
            part.protoModuleCrew = new List<ProtoCrewMember>();
            part.children = new List<Part>();
            ship.rootPart = part;
            Look(crashedFlightWaits: true);
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetAll()
        {
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RevertDetector.ResetForTesting();
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady = ParsekScenario.ActiveTreeRestoreMode.None;
            ParsekFlight.restoringActiveTree = false;
        }

        // The player is handed the ship: the picture the watch compares with.
        private void Look(bool crashedFlightWaits)
        {
            watch = new ParsekFlight.PostSwitchAutoRecordState
            {
                VesselPid = ship.persistentId,
                CrashedFlightWaits = crashedFlightWaits,
                BaselineCaptured = true,
                ShipPicture = WaitingFlightShipActs.Take(ship, new float[13]),
            };
            Watch.TakeShipAgain(ship, watch, Snapshot());
        }

        private ConfigNode Snapshot()
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode node = vessel.AddNode("PART");
            foreach (KeyValuePair<string, double> tank in tanks)
            {
                ConfigNode resource = node.AddNode("RESOURCE");
                resource.AddValue("name", tank.Key);
                resource.AddValue("amount", tank.Value.ToString("R", CultureInfo.InvariantCulture));
                resource.AddValue("maxAmount", "1000");
            }
            return vessel;
        }

        // One look of the watcher, in the order of its live half: the ship against its picture, the
        // motion the frame measured, the answer. TheLiveHalf_AsksInThisOrder holds it to that.
        private Trigger Evaluate(
            bool engineRuns = false, bool rcs = false, bool landedMotion = false, bool orbit = false)
        {
            Watch.CompareShipWithBaseline(ship, watch, Snapshot(), ut, false,
                out bool crew, out bool resources, out bool partStates);
            ut += 1.0;
            if (watch.CrashedFlightWaits && !Watch.HasPlayerMovedShip(ship, watch))
                Watch.DropMotionNobodyMade(watch, ref engineRuns, ref rcs, ref landedMotion, ref orbit);
            return Watch.EvaluatePostSwitchAutoRecordTrigger(
                engineRuns, rcs, false, crew, resources, partStates, landedMotion, orbit);
        }

        // Opened and empty again between two looks: it is shut by then, and the watch remembers it.
        [Fact]
        public void AValveOpenedAndEmptyAgain_IsAChange_AndOneFoundOpenIsNot()
        {
            Look(crashedFlightWaits: true);
            watch.ValveEvents.Add(new PartEvent { eventType = PartEventType.DrainValveOpened, value = -10f });
            watch.ValveEvents.Add(new PartEvent { eventType = PartEventType.DrainValveClosed, value = DrainValveEvents.RanEmpty });
            Assert.Equal(Trigger.None, Evaluate());
            watch.ValveEvents[0] = new PartEvent { eventType = PartEventType.DrainValveOpened, value = 10f };
            Assert.Equal(Trigger.ResourceChange, Evaluate());
        }

        private void TheBaseRuns()
        {
            tanks["LiquidFuel"] -= 3.0;
            tanks["Oxidizer"] -= 4.0;
            tanks["Ore"] += 2.0;
            tanks["Supplies"] -= 1.0;
        }

        private static void OwnStep(BaseConverter c, bool runsAfter)
        {
            bool ran = ConverterOwnSwitch.BeforeOwnStep(c);
            c.IsActivated = runsAfter;
            ConverterOwnSwitch.AfterOwnStep(c, ran);
        }

        private bool Logged(params string[] texts) => logLines.Exists(l => texts.All(l.Contains));

        // ================= the base that only keeps running =================

        // catches: stock hands over a base with a fuel cell, a drill and a life-support mod; the amounts
        // moved by themselves, the crashed flight was saved and Revert was gone.
        [Fact]
        public void ABaseThatOnlyRuns_IsNoChange_HoweverLongThePlayerLooks()
        {
            for (int i = 0; i < 20; i++)
            {
                TheBaseRuns();
                Assert.Equal(Trigger.None, Evaluate());
            }
        }

        // The mirror: with no crashed flight waiting the general rule stays as it was.
        [Fact]
        public void TheSameBase_WithNoCrashedFlight_StillStartsOnItsResources()
        {
            Look(crashedFlightWaits: false);
            TheBaseRuns();
            Assert.Equal(Trigger.ResourceChange, Evaluate());
        }

        // catches: what the base made while the flight waited counted once it no longer waits.
        [Fact]
        public void WhatTheBaseMadeMeanwhile_IsNoChangeAfterwardsEither()
        {
            TheBaseRuns();
            Assert.Equal(Trigger.None, Evaluate());
            watch.CrashedFlightWaits = false;
            Assert.Equal(Trigger.None, Evaluate());
            TheBaseRuns();
            Assert.Equal(Trigger.ResourceChange, Evaluate());
        }

        // catches: a drill that stops for want of ore, or comes on again, read as a switch.
        [Fact]
        public void AConverterThatSwitchesItself_IsNoChange_AndHidesNoLaterSwitch()
        {
            OwnStep(drill, false);
            Assert.Equal(Trigger.None, Evaluate());
            OwnStep(drill, true);
            Assert.Equal(Trigger.None, Evaluate());

            drill.IsActivated = false;
            Assert.Equal(Trigger.ResourceChange, Evaluate());
        }

        // ================= what the player does on that base =================

        [Fact]
        public void AConverterThePlayerSwitches_Counts()
        {
            TheBaseRuns();
            Assert.Equal(Trigger.None, Evaluate());
            fuelCell.IsActivated = false;
            Assert.Equal(Trigger.ResourceChange, Evaluate());
            // Still there when a start was held back for a moment.
            Assert.Equal(Trigger.ResourceChange, Evaluate());
        }

        // catches: fuel pumped between two tanks, which no total shows, never recorded.
        [Fact]
        public void PumpingFuel_Counts_AlsoWhenItIsOverBeforeTheNextLook()
        {
            Watch.NoteShipControls(ship, watch, new float[13], pumpingFuel: true);
            Watch.NoteShipControls(ship, watch, new float[13], pumpingFuel: false);
            Assert.Equal(Trigger.ResourceChange, Evaluate());
            Assert.Single(logLines, l => l.Contains("Post-switch fuel transfer seen: pid=77"));
        }

        [Fact]
        public void AValveThePlayerOpens_Counts_AndOneThatClosesOnAnEmptyTankDoesNot()
        {
            SetDraining(true);
            Assert.Equal(Trigger.ResourceChange, Evaluate());

            Look(crashedFlightWaits: true);
            SetDraining(false);
            Assert.Equal(Trigger.None, Evaluate());
        }

        private void SetDraining(bool on)
        {
            FieldInfo field = typeof(ModuleResourceDrain).GetField(
                "isDraining", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(field);
            field.SetValue(valve, on);
            Assert.Equal(on, valve.IsDraining);
        }

        // catches: the panel the player opens hidden behind a base whose tanks move all the time.
        [Fact]
        public void APanelThePlayerOpens_Counts_AndOneThatDebrisBreaksDoesNot()
        {
            TheBaseRuns();
            panel.deployState = ModuleDeployablePart.DeployState.EXTENDED;
            Assert.Equal(Trigger.PartStateChange, Evaluate());

            Look(crashedFlightWaits: true);
            panel.deployState = ModuleDeployablePart.DeployState.BROKEN;
            Assert.Equal(Trigger.None, Evaluate());

            watch.CrashedFlightWaits = false;
            Assert.Equal(Trigger.None, Evaluate());
        }

        // ================= crew =================

        [Theory]
        [InlineData(ProtoCrewMember.RosterStatus.Dead, false)]
        [InlineData(ProtoCrewMember.RosterStatus.Missing, false)]
        [InlineData(ProtoCrewMember.RosterStatus.Assigned, true)]
        [InlineData(ProtoCrewMember.RosterStatus.Available, true)]
        public void AKerbalWhoIsGone_CountsOnlyAlive(ProtoCrewMember.RosterStatus status, bool counts)
        {
            ProtoCrewMember bob = Kerbal("Bob");
            part.protoModuleCrew.Add(bob);
            Look(crashedFlightWaits: true);
            part.protoModuleCrew.Clear();
            bob.rosterStatus = status;
            Assert.Equal(counts ? Trigger.CrewChange : Trigger.None, Evaluate());
        }

        [Fact]
        public void AKerbalWhoComesAboard_Counts()
        {
            part.protoModuleCrew.Add(Kerbal("Bob"));
            Assert.Equal(Trigger.CrewChange, Evaluate());
        }

        private static ProtoCrewMember Kerbal(string name)
        {
            var kerbal = (ProtoCrewMember)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(ProtoCrewMember));
            FieldInfo field = typeof(ProtoCrewMember).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(f => f.FieldType == typeof(string) && f.Name.IndexOf("name", StringComparison.OrdinalIgnoreCase) >= 0);
            field.SetValue(kerbal, name);
            Assert.Equal(name, kerbal.name);
            return kerbal;
        }

        // ================= motion =================

        // catches: a rover that creeps downhill, a ship debris ran into, an orbit that drag lowers, SAS
        // steadying the ship with RCS, an engine that spools up where its throttle stood.
        [Fact]
        public void MotionWithNoControlUsed_IsNoChange_AndCountsOnceOneIs()
        {
            watch.RcsFrameCountMap[1UL] = 40;
            Assert.Equal(Trigger.None, Evaluate(landedMotion: true));
            Assert.Equal(Trigger.None, Evaluate(orbit: true));
            Assert.Equal(Trigger.None, Evaluate(rcs: true));
            Assert.Equal(Trigger.None, Evaluate(engineRuns: true));
            Assert.Empty(watch.RcsFrameCountMap);
            Assert.True(Logged("[Flight]", "Post-switch motion ignored: pid=77", "landed=True"));

            watch.ShipPicture.ControlsUsed = true;
            Assert.Equal(Trigger.LandedMotion, Evaluate(landedMotion: true));
            Assert.Equal(Trigger.OrbitChange, Evaluate(orbit: true));
            Assert.Equal(Trigger.SustainedRcsActivity, Evaluate(rcs: true));
            Assert.Equal(Trigger.EngineActivity, Evaluate(engineRuns: true));
        }

        [Fact]
        public void AnEngineThePlayerLights_Counts_AndOneThatRunsDryDoesNot()
        {
            engine.EngineIgnited = true;
            Assert.True(Watch.HasPlayerMovedShip(ship, watch));
            Assert.Equal(Trigger.EngineActivity, Evaluate(engineRuns: true));

            Look(crashedFlightWaits: true);
            engine.flameout = true;
            engine.EngineIgnited = false;
            Assert.Equal(Trigger.None, Evaluate());
            engine.flameout = false;
            Assert.Equal(Trigger.ResourceChange, Evaluate());
        }

        [Fact]
        public void MotionWithNoCrashedFlight_CountsAsBefore()
        {
            Look(crashedFlightWaits: false);
            Assert.Equal(Trigger.LandedMotion, Evaluate(landedMotion: true));
        }

        // A kerbal walks past the ship controls.
        [Fact]
        public void AKerbalWhoWalks_Counts()
        {
            ship.vesselType = VesselType.EVA;
            Assert.Equal(Trigger.LandedMotion, Evaluate(landedMotion: true));
        }

        [Theory]
        [InlineData(0, 0f, 0.5f, true)]   // stick pushed
        [InlineData(0, 0.5f, 0f, false)]  // a key held from the ship that crashed, let go
        [InlineData(0, 0.5f, -0.5f, true)]
        [InlineData(9, 0f, 1f, true)]     // wheels
        [InlineData(9, 0f, 0.005f, false)]
        [InlineData(11, 0.6f, 0.6f, false)] // handed over with its throttle up
        [InlineData(11, 0.6f, 0f, true)]
        [InlineData(12, 1f, 0f, true)]    // brakes let go on a slope
        public void ControlsMoved_Table(int index, float before, float now, bool expected)
        {
            var baseline = new float[13];
            var read = new float[13];
            baseline[index] = before;
            read[index] = now;
            Assert.Equal(expected, WaitingFlightShipActs.ControlsMoved(baseline, read));
            if (index < WaitingFlightShipActs.FirstLever && now == 0f)
                Assert.Equal(0f, baseline[index]);
        }

        // ================= crash debris =================

        private Part Child(uint pid)
        {
            Part child = Alive<Part>();
            child.persistentId = pid;
            child.vessel = ship;
            part.children.Add(child);
            return child;
        }

        private static Vessel NewVessel(Part root)
        {
            Vessel v = Vessel(900u, alive: true, body: null);
            v.rootPart = root;
            v.parts = new List<Part> { root };
            return v;
        }

        private ParsekFlight FlightScene()
        {
            var scene = (ParsekFlight)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(ParsekFlight));
            scene.postSwitchAutoRecord = watch;
            return scene;
        }

        private static void ACrashedFlightWaits()
        {
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { autoMerge = true };
            TreeCommitService.StashPendingTree(new RecordingTree { Id = "tree-a", TreeName = "A" });
        }

        // catches: debris of the crash knocks a part off, and the "separation" saved the flight.
        [Theory]
        [InlineData("joint")]
        [InlineData("parent died")]
        public void APartTornOff_IsNoSeparation(string how)
        {
            ACrashedFlightWaits();
            Part tank = Child(501u);
            var recorder = new Watch(FlightScene());
            if (how == "joint") recorder.NotePartTornOff(tank);
            else recorder.NotePartDying(part);

            Assert.False(recorder.TryCapturePostSwitchStructuralSplit(ship, NewVessel(tank), "DECOUPLE", "test"));

            Assert.Empty(watch.PendingStructuralSplits);
            Assert.True(Logged("separation not captured (test): childPid=900 was torn off"));
        }

        // The mirrors: a decoupler the player fires, and the same break with nothing waiting.
        [Theory]
        [InlineData(501u, 501u, true, true)]
        [InlineData(501u, 502u, true, false)]
        [InlineData(501u, 501u, false, false)]
        public void OnlyABreakWhileAFlightWaits_IsLeftOut(uint torn, uint newRoot, bool waits, bool expected)
        {
            watch.PartsTornOff.Add(torn);
            Assert.Equal(expected, Watch.IsBreakWhileAFlightWaits(watch, newRoot, waits));
            watch.TrackedInActiveTree = true;
            Assert.False(Watch.IsBreakWhileAFlightWaits(watch, newRoot, waits));
        }

        [Fact]
        public void APartOfAnotherShip_IsNotNoted()
        {
            Part foreign = Alive<Part>();
            foreign.persistentId = 7u;
            foreign.vessel = Vessel(5u, alive: true, body: null);
            new Watch(FlightScene()).NotePartTornOff(foreign);
            new Watch(FlightScene()).NotePartTornOff(null);
            Assert.Empty(watch.PartsTornOff);
        }

        // catches: the tank, the panel or the crew that went with the torn part read as a change after it.
        [Fact]
        public void AfterABreak_TheShipIsTakenAsItIs_AndWhatThePlayerDidStaysNoted()
        {
            part.protoModuleCrew.Add(Kerbal("Bob"));
            panel.deployState = ModuleDeployablePart.DeployState.EXTENDED;
            ship.parts.Add(Child(501u));
            SetModules(ship.parts[1]);
            Look(crashedFlightWaits: true);
            Assert.False(Watch.LostPartsWhileAFlightWaits(watch, 2));

            ship.parts.RemoveAt(1);
            part.protoModuleCrew.Clear();
            panel.deployState = ModuleDeployablePart.DeployState.RETRACTED;
            tanks["LiquidFuel"] = 1.0;
            watch.ShipPicture.FuelPumped = true;
            Assert.True(Watch.LostPartsWhileAFlightWaits(watch, 1));
            Watch.TakeShipAgain(ship, watch, Snapshot());

            Assert.False(Watch.LostPartsWhileAFlightWaits(watch, 1));
            Assert.Equal(Trigger.ResourceChange, Evaluate());
            watch.ShipPicture.FuelPumped = false;
            Assert.Equal(Trigger.None, Evaluate());

            watch.CrashedFlightWaits = false;
            Assert.False(Watch.LostPartsWhileAFlightWaits(watch, 0));
        }

        private static void SetModules(Part p)
        {
            p.protoModuleCrew = new List<ProtoCrewMember>();
            PartModuleList list = MakeVessel("x").parts[0].Modules;
            typeof(Part).GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p, list);
        }

        // ================= the launch start =================

        // catches: a blast throws the landed ship up, and the launch start saves the flight past the watch.
        [Fact]
        public void AShipThrownOffTheGround_IsLeftToTheWatch()
        {
            ACrashedFlightWaits();
            var recorder = new Watch(FlightScene());
            Assert.True(recorder.LeavesLaunchToTheWatch(ship, global::Vessel.Situations.LANDED, global::Vessel.Situations.FLYING));
            Assert.True(Logged("Launch start left to the post-switch watch: pid=77"));

            watch.ShipPicture.ControlsUsed = true;
            Assert.False(recorder.LeavesLaunchToTheWatch(ship, global::Vessel.Situations.LANDED, global::Vessel.Situations.FLYING));
            watch.ShipPicture.ControlsUsed = false;
            PendingTreeSlot.PopPendingTree();
            Assert.False(recorder.LeavesLaunchToTheWatch(ship, global::Vessel.Situations.LANDED, global::Vessel.Situations.FLYING));
        }

        // ================= when it applies =================

        [Theory]
        [InlineData("Save", true)]
        [InlineData("AutoMergeOff", true)]
        [InlineData("QuestionOpen", true)]
        [InlineData("NothingWaits", false)]
        [InlineData("FlightLive", false)]
        [InlineData("ReFlyLive", false)]
        public void IsUndecided_Table(string read, bool expected) =>
            Assert.Equal(expected, ParsekFlightMergeFlow.IsUndecided((ParsekFlightMergeFlow.WaitingFlightSave)
                Enum.Parse(typeof(ParsekFlightMergeFlow.WaitingFlightSave), read)));

        // The stories above call the parts of the watcher one by one, because a live ship has a
        // transform and these have none. This holds the live half to the same parts in the same order.
        [Fact]
        public void TheLiveHalf_AsksInThisOrder()
        {
            string code = SourceScanText.ReadCode(SourcePath("ParsekFlightPostSwitchAutoRecord.cs"));
            int frame = After(code, 0, "void OnPostSwitchAutoRecordPhysicsFrame(");
            int waits = After(code, frame, "state.CrashedFlightWaits = !state.TrackedInActiveTree && host.IsCrashedFlightUndecided();");
            int note = After(code, waits, "NoteShipControls(");
            After(code, note, "EvaluatePostSwitchAutoRecordSuppression(");

            int live = After(code, 0, "PostSwitchAutoRecordTrigger EvaluatePostSwitchAutoRecordTrigger(\n            Vessel v");
            int broke = After(code, live, "TakeShipAgainAfterABreak(");
            int moved = After(code, broke, "if (state.CrashedFlightWaits && !HasPlayerMovedShip(v, state))");
            int drop = After(code, moved, "DropMotionNobodyMade(");
            After(code, drop, "return EvaluatePostSwitchAutoRecordTrigger(");

            string scene = SourceScanText.ReadCode(SourcePath("ParsekFlight.cs"));
            foreach (string handler in new[] { "onPartWillDie.{0}(OnPartWillDieForPostSwitchWatch)", "onPartJointBreak.{0}(OnPartJointBreakForPostSwitchWatch)" })
                foreach (string verb in new[] { "Add", "Remove" })
                    After(scene, 0, handler.Replace("{0}", verb));
            string session = SourceScanText.ReadCode(SourcePath("ParsekFlight.RecorderSession.cs"));
            After(session, After(session, 0, "LeavesLaunchToTheWatch("), "EvaluateAutoRecordLaunchDecision(");
        }

        private static int After(string code, int from, string text)
        {
            int at = code.Replace("\r", "").IndexOf(text, from, StringComparison.Ordinal);
            Assert.True(at >= 0, text);
            return at;
        }

        private static string SourcePath(string file) => System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "Controllers", file);
    }
}
