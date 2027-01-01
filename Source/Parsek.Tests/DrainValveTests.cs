using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A drain valve (stock FTE-1, <c>ModuleResourceDrain</c>) opened and shut during a recording (todo
    /// DRAINED-FUEL-BACK-AFTER-A-REWIND and DRAIN-VALVE-VENTS-NOTHING-ON-A-REPLAY): what both recorders write,
    /// who did it, and what reads it: the no-change check of a visit, the idle check on the pad, the quiet
    /// ending, a cut, the Missions log and the plume of the ghost.
    /// </summary>
    [Collection("Sequential")]
    public class DrainValveTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const PartEventType Open = PartEventType.DrainValveOpened;
        private const PartEventType Shut = PartEventType.DrainValveClosed;
        private const int Gas = DrainValveEvents.GasPlume;
        private const int Ore = DrainValveEvents.ParticlePlume;
        private readonly Planetarium previousPlanetarium;
        private readonly List<string> logLines = new List<string>();

        public DrainValveTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ---- what one valve writes ---------------------------------------------

        private readonly DrainValvePoll.Track track = new DrainValvePoll.Track();
        private readonly List<PartEvent> events = new List<PartEvent>();

        private static DrainValvePoll.Reading Draining(float rate = 10f, double seconds = 10.0, int chosen = 1, int plume = Gas)
            => new DrainValvePoll.Reading
            {
                Open = true, HasContent = true, Rate = rate, Chosen = chosen, Plume = plume, SecondsToEmpty = seconds,
            };

        private static DrainValvePoll.Reading Closed(bool empty = false)
            => new DrainValvePoll.Reading { HasContent = !empty, Empty = empty, Chosen = 1, Rate = 10f, SecondsToEmpty = double.NaN };

        private void Step(double ut, DrainValvePoll.Reading now, bool finish = false)
            => DrainValvePoll.Step(track, Pid, "ReleaseValve", now, ut, finish, events);

        private (PartEventType, double, float, int)[] Written()
            => events.Select(e => (e.eventType, e.ut, e.value, e.moduleIndex)).ToArray();

        [Fact]
        public void OpenedAndShutByHand_AreTwoActs()
        {
            Step(10.0, Closed());
            Step(20.0, Draining());
            Step(21.0, Draining(seconds: 9.0));
            Step(25.0, Closed());
            Step(26.0, Closed(), finish: true);
            Assert.Equal(new[] { (Open, 20.0, 10f, Gas), (Shut, 25.0, 0f, 0) }, Written());
            Assert.All(events, e => Assert.True(DrainValveEvents.IsPlayerAct(e)));
        }

        [Fact]
        public void AnEmptyTank_ShutsItByItself()
        {
            Step(10.0, Closed());
            Step(20.0, Draining(seconds: 0.02));
            Step(20.02, Closed(empty: true));
            Assert.Equal((Shut, 20.02, DrainValveEvents.RanEmpty, 0), Written()[1]);
            Assert.False(DrainValveEvents.IsPlayerAct(events[1]));
            Assert.True(DrainValveEvents.HappenedToTheValve(events[1]));
        }

        // Nothing polls in time warp, and the valve goes on: the rate says when the tank ran dry.
        [Fact]
        public void AnEmptyTankFoundAfterTimeWarp_IsDatedWhenItRanDry()
        {
            Step(10.0, Closed());
            Step(20.0, Draining(seconds: 8.0));
            Step(5000.0, Closed(empty: true));
            Assert.Equal(28.0, events[1].ut);
        }

        [Fact]
        public void OpenedOnAnEmptyTank_IsNothing()
        {
            Step(10.0, Closed(empty: true));
            DrainValvePoll.Reading flash = Draining();
            flash.HasContent = false;
            flash.Empty = true;
            Step(20.0, flash);
            Step(20.02, Closed(empty: true));
            Assert.Empty(events);
        }

        [Fact]
        public void TheRateDragged_IsOneEvent_AtItsLastChange()
        {
            Step(10.0, Closed());
            Step(20.0, Draining());
            for (int i = 1; i <= 20; i++) Step(21.0 + i * 0.05, Draining(rate: 10f - i * 0.1f));
            Step(22.3, Draining(rate: 8f));
            Assert.Single(events);
            Step(22.6, Draining(rate: 8f));
            Step(30.0, Draining(rate: 8f));
            Assert.Equal(2, events.Count);
            Assert.Equal((Open, 8f), (events[1].eventType, events[1].value));
            Assert.Equal(22.0, events[1].ut, 6);
        }

        [Fact]
        public void TheFuelRunsOutAndTheOreGoesOn_IsNoAct_ButChoosingIs()
        {
            Step(10.0, Closed());
            Step(20.0, Draining(chosen: 3));
            Step(30.0, Draining(chosen: 3, plume: Ore));
            Step(31.0, Draining(chosen: 3, plume: Ore));
            Step(40.0, Draining(chosen: 1, plume: Gas));
            Step(41.0, Draining(chosen: 1, plume: Gas));
            Assert.Equal(new[] { (Open, 20.0, 10f, Gas), (Open, 30.0, -10f, Ore), (Open, 40.0, 10f, Gas) }, Written());
        }

        [Fact]
        public void AValveFoundOpen_IsAStatement_AndShuttingItAnAct()
        {
            Step(10.0, Draining());
            Step(20.0, Closed());
            Assert.Equal(new[] { (Open, 10.0, -10f, Gas), (Shut, 20.0, 0f, 0) }, Written());
            Assert.False(DrainValveEvents.IsPlayerAct(events[0]));
            Assert.Equal(0.5f, DrainValveEvents.PlumePower(events[0]));
        }

        [Fact]
        public void ARecorderThatStops_ClosesIt_AndTheNextStatesItAgain()
        {
            Step(10.0, Closed());
            Step(20.0, Draining());
            Step(25.0, Draining(), finish: true);
            Assert.Equal((Shut, 25.0, DrainValveEvents.NoLongerWatched, 0), Written()[1]);
            Assert.False(DrainValveEvents.HappenedToTheValve(events[1]));

            var rec = new Recording();
            rec.PartEvents.AddRange(events);
            DrainValvePoll.Track next = DrainValvePoll.NewTrack(rec, rec.PartEvents, Pid);
            Assert.False(next.Open);
            DrainValvePoll.Step(next, Pid, "ReleaseValve", Draining(), 26.0, false, events);
            Assert.Equal((Open, 26.0, -10f, Gas), Written()[2]);
        }

        [Fact]
        public void ARecorderThatTakesOver_ReadsTheRecording()
        {
            var rec = new Recording();
            rec.PartEvents.Add(Ev(20.0, Open, 12f, Ore));
            DrainValvePoll.Track next = DrainValvePoll.NewTrack(rec, new List<PartEvent>(), Pid);
            Assert.Equal((true, 12f, Ore), (next.Open, next.Rate, next.Plume));
            Assert.False(DrainValvePoll.NewTrack(rec, null, Pid + 1).Open);
            // Still open as recorded: nothing to add.
            DrainValvePoll.Step(next, Pid, "ReleaseValve", Draining(12f, plume: Ore), 30.0, false, events);
            Assert.Empty(events);
            // Found shut: nobody saw how.
            next = DrainValvePoll.NewTrack(rec, rec.PartEvents, Pid);
            DrainValvePoll.Step(next, Pid, "ReleaseValve", Closed(), 30.0, false, events);
            Assert.Equal((Shut, 30.0, DrainValveEvents.NoLongerWatched, 0), Written().Single());
        }

        // ---- a valve used before the recording starts ---------------------------

        private static (PartEventType, double, float, int)[] Acts(params PartEvent[] watched)
            => DrainValvePoll.Acts(watched.ToList(), 50.0).Select(e => (e.eventType, e.ut, e.value, e.moduleIndex)).ToArray();

        [Fact]
        public void AValveUsedBeforeTheStart_IsTheVisitsAct_DatedAtTheStart()
        {
            // Still open: one act; the recorder finds it as stated and adds nothing.
            Assert.Equal(new[] { (Open, 50.0, 10f, Gas) }, Acts(Ev(45.0, Open, 10f, Gas)));
            events.AddRange(DrainValvePoll.Acts(new List<PartEvent> { Ev(45.0, Open, 10f, Gas) }, 50.0));
            DrainValvePoll.Track taken = DrainValvePoll.NewTrack(null, events, Pid);
            DrainValvePoll.Step(taken, Pid, "ReleaseValve", Draining(), 50.02, false, events);
            Assert.Single(events);
            // The tank was empty before the recording started, as after a time warp.
            Assert.Equal(new[] { (Open, 50.0, 10f, Gas), (Shut, 50.0, DrainValveEvents.RanEmpty, 0) },
                Acts(Ev(45.0, Open, 10f, Gas), Ev(48.0, Shut, DrainValveEvents.RanEmpty)));
            // Opened, shut, opened with another rate: how it ended up.
            Assert.Equal(new[] { (Open, 50.0, 5f, Ore) },
                Acts(Ev(45.0, Open, 10f, Gas), Ev(46.0, Shut, 0f), Ev(47.0, Open, 5f, Ore)));
        }

        [Fact]
        public void AValveNobodyTouchedBeforeTheStart_IsLeftToTheRecorder()
        {
            Assert.Empty(Acts());
            Assert.Empty(Acts(Ev(45.0, Open, -10f, Gas)));
            Assert.Empty(Acts(Ev(45.0, Open, -10f, Gas), Ev(48.0, Shut, DrainValveEvents.RanEmpty)));
            // Shutting a valve that was open is an act.
            Assert.Equal(new[] { (Open, 50.0, -10f, Gas), (Shut, 50.0, 0f, 0) },
                Acts(Ev(45.0, Open, -10f, Gas), Ev(48.0, Shut, DrainValveEvents.ShutByHand)));
        }

        [Fact]
        public void TwoValves_KeepTheirOwnActs()
        {
            PartEvent other = Ev(46.0, Open, 20f, Ore);
            other.partPersistentId = Pid + 1;
            List<PartEvent> acts = DrainValvePoll.Acts(
                new List<PartEvent> { Ev(45.0, Open, -10f, Gas), other, Ev(47.0, Shut, DrainValveEvents.RanEmpty) }, 50.0);
            Assert.Equal((Pid + 1, 20f), (acts.Single().partPersistentId, acts.Single().value));
        }

        [Theory]
        [InlineData(true, false, Pid, true)]
        [InlineData(false, false, Pid, false)]
        // The background recorder wrote it already.
        [InlineData(true, true, Pid, false)]
        // Another ship's recording.
        [InlineData(true, false, Pid + 1, false)]
        public void TheWatch_ReadsTheValvesOfAShipNothingRecords(bool baseline, bool tracked, uint recorded, bool expected)
            => Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.WatchesDrainValves(
                new ParsekFlight.PostSwitchAutoRecordState
                {
                    VesselPid = Pid, BaselineCaptured = baseline, TrackedInActiveTree = tracked,
                }, recorded));

        [Fact]
        public void AParkedShipWhoseOnlyUseWasItsValve_IsNotIdle()
        {
            var recorder = new FlightRecorder();
            recorder.TakeDrainValveActs(DrainValvePoll.Acts(new List<PartEvent> { Ev(99.9, Open, 10f, Gas) }, 100.0));
            Assert.Contains(logLines, l => l.Contains("[Recorder]") && l.Contains("Drain valve used before the recording started")
                && l.Contains("first=DrainValveOpened 'ReleaseValve'"));
            var tree = new RecordingTree { Id = "t", TreeName = "T", RootRecordingId = "seg", ActiveRecordingId = "seg" };
            tree.Recordings["seg"] = Visit(recorder.PartEvents.ToArray());
            Assert.True(ParsekFlight.TreeHasConverterWorkForIdle(tree, "test"));
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(tree.Recordings["seg"], false, out _));
        }

        // ---- the recorders -----------------------------------------------------

        private static void Set(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(field);
            field.SetValue(target, value);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BothRecorders_ReadStocksValve(bool background)
        {
            var valve = Module<ModuleResourceDrain>("ModuleResourceDrain");
            Vessel v = MakeVessel("ReleaseValve", valve);
            var ore = (PartResourceDefinition)FormatterServices.GetUninitializedObject(typeof(PartResourceDefinition));
            Set(ore, "_id", 7);
            Part tank = Alive<Part>();
            var load = new PartResource(tank) { info = ore, resourceName = "Ore", amount = 30.0, maxAmount = 100.0 };
            load._flowState = true;
            load._flowMode = PartResource.FlowMode.Both;
            Set(tank, "_resources", new PartResourceList(tank));
            tank.Resources.dict.Add(7, load);
            v.parts[0].parent = tank;
            v.parts[0].fxGroups = new List<FXGroup> { new FXGroup(DrainValveEvents.GasGroup), new FXGroup(DrainValveEvents.ParticleGroup) };
            Set(v.parts[0].fxGroups[1], "active", true);
            valve.drainRate = 15f;
            valve.resourcesAvailable = new List<PartResource> { load };
            Set(valve, "resourceDrainStatus", new List<ModuleResourceDrain.ResourceDrainStatus>
            {
                new ModuleResourceDrain.ResourceDrainStatus { resource = ore, isDraining = true },
            });

            Side side = background ? BackgroundSide(v, "CheckDrainValves") : ActiveSide(v, "CheckDrainValves");
            side.Poll(1010.0);
            Assert.Empty(side.Events());
            Set(valve, "isDraining", true);
            side.Poll(1020.0);
            Assert.Contains(logLines, l => l.Contains(
                "Part event: DrainValveOpened 'ReleaseValve' pid=100000 ut=1020.00 rate=15.0 plume=2 by=player"));
            // 30 of 100 at 15 percent a second: dry after two seconds, found a while later.
            load.amount = 0.0;
            Set(valve, "isDraining", false);
            side.Poll(1100.0);
            Assert.Equal(new[]
            {
                (Open, 1020.0, 15f, Ore), (Shut, 1022.0, DrainValveEvents.RanEmpty, 0),
            }, side.Events().Select(e => (e.eventType, Math.Round(e.ut, 3), e.value, e.moduleIndex)));
            Assert.Contains(logLines, l => l.Contains(
                "Part event: DrainValveClosed 'ReleaseValve' pid=100000 ut=1022.00 by=empty"));
        }

        // ---- who reads it ------------------------------------------------------

        private static PartEvent Ev(double ut, PartEventType type, float value, int plume = 0) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, eventType = type, partName = "ReleaseValve", value = value, moduleIndex = plume,
        };

        private static Recording Visit(params PartEvent[] events)
        {
            var rec = new Recording { RecordingId = "seg", ExplicitStartUT = 100.0 };
            rec.Points.Add(new TrajectoryPoint { ut = 100.08, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 200.0, bodyName = "Kerbin" });
            rec.PartEvents.AddRange(events);
            return rec;
        }

        [Fact]
        public void AVisitThatOnlyDrainedFuel_IsKept()
        {
            Recording drained = Visit(Ev(150.0, Open, 10f, Gas), Ev(160.0, Shut, DrainValveEvents.RanEmpty));
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(drained, false, out string reason));
            Assert.Equal("part-event:DrainValveOpened", reason);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(drained, 140.0, out _));
        }

        [Fact]
        public void AVisitToAShipWhoseValveWasOpen_ChangesNothing()
        {
            Recording watched = Visit(Ev(100.1, Open, -10f, Gas), Ev(200.0, Shut, DrainValveEvents.NoLongerWatched));
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(watched, false, out string reason), reason);
            watched.PartEvents.Insert(1, Ev(150.0, Shut, DrainValveEvents.ShutByHand));
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(watched, false, out _));
        }

        [Fact]
        public void DrainingOnThePad_IsPlayerWork()
        {
            var tree = new RecordingTree { Id = "t", TreeName = "T", RootRecordingId = "seg", ActiveRecordingId = "seg" };
            Recording rec = Visit(Ev(100.0, Open, -10f, Gas), Ev(200.0, Shut, DrainValveEvents.NoLongerWatched));
            tree.Recordings["seg"] = rec;
            Assert.Equal(0, ParsekFlight.CountPlayerConverterToggles(tree));
            rec.PartEvents.Add(Ev(150.0, Open, 5f, Gas));
            Assert.Equal(1, ParsekFlight.CountPlayerConverterToggles(tree));
        }

        // The ending is quiet only from where the draining ended.
        [Fact]
        public void TheQuietEnding_StartsAfterTheDrain()
        {
            Recording rec = Visit();
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, startUT = 100.0, endUT = 200.0,
            });
            double quietFrom = RecordingOptimizer.FindLastInterestingUT(rec);
            Assert.True(double.IsNaN(quietFrom) || quietFrom <= 100.0);
            rec.PartEvents.Add(Ev(150.0, Open, 10f, Gas));
            rec.PartEvents.Add(Ev(160.0, Shut, DrainValveEvents.RanEmpty));
            Assert.Equal(160.0, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void ACut_StatesAnOpenValve_AndNotAShutOne()
        {
            PartEvent opened = Ev(10.0, Open, 12f, Ore);
            PartEvent seed = Assert.Single(RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent> { opened }, 30.0));
            Assert.Equal((Open, 30.0, -12f, Ore), (seed.eventType, seed.ut, seed.value, seed.moduleIndex));
            Assert.Empty(RecordingOptimizer.BuildTransientStateSeeds(
                new List<PartEvent> { opened, Ev(20.0, Shut, 0f) }, 30.0));
        }

        [Fact]
        public void TheEvents_AreNoReasonToBuildAGhostAgain()
        {
            Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(Open));
            Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(Shut));
        }

        // ---- the ghost ---------------------------------------------------------

        private static GhostPlaybackState Ghost(out RcsGhostInfo gas, out RcsGhostInfo ore)
        {
            var state = new GhostPlaybackState { rcsInfos = new Dictionary<ulong, RcsGhostInfo>() };
            gas = Add(Gas);
            ore = Add(Ore);
            return state;

            RcsGhostInfo Add(int plume)
            {
                var info = new RcsGhostInfo
                {
                    partPersistentId = Pid, moduleIndex = GhostVisualBuilder.DrainValveFxIndex(plume), plainPower = true,
                };
                state.rcsInfos[FlightRecorder.EncodeEngineKey(Pid, info.moduleIndex)] = info;
                return info;
            }
        }

        [Fact]
        public void TheGhost_PlaysThePlumeTheEventNames_AtStocksPower()
        {
            GhostPlaybackState state = Ghost(out RcsGhostInfo gas, out RcsGhostInfo ore);
            Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyDrainValveEvent(state, Ev(1.0, Open, 10f, Gas)));
            Assert.Equal((0.5f, 0f), (gas.currentPower, ore.currentPower));
            GhostPlaybackLogic.ApplyDrainValveEvent(state, Ev(2.0, Open, -20f, Ore));
            Assert.Equal((0f, 1f), (gas.currentPower, ore.currentPower));
            // The slowest drain is as faint as stock's: a thruster this weak would be drawn dark.
            GhostPlaybackLogic.ApplyDrainValveEvent(state, Ev(3.0, Open, 1f, Gas));
            Assert.Equal((0.05f, 0f), (gas.currentPower, ore.currentPower));
            Assert.Equal(GhostPartEventOutcome.Applied,
                GhostPlaybackLogic.ApplyDrainValveEvent(state, Ev(4.0, Shut, DrainValveEvents.RanEmpty)));
            Assert.Equal((0f, 0f), (gas.currentPower, ore.currentPower));
        }

        [Fact]
        public void AGhostWithoutThePlume_SaysSo()
        {
            GhostPlaybackState state = Ghost(out RcsGhostInfo gas, out _);
            state.rcsInfos.Remove(FlightRecorder.EncodeEngineKey(Pid, GhostVisualBuilder.DrainValveFxIndex(Ore)));
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                GhostPlaybackLogic.ApplyDrainValveEvent(state, Ev(1.0, Open, 10f, Ore)));
            Assert.Equal(0f, gas.currentPower);
            Assert.Equal(GhostPartEventOutcome.NoFamilyState,
                GhostPlaybackLogic.ApplyDrainValveEvent(new GhostPlaybackState(), Ev(1.0, Open, 10f, Gas)));
        }
    }
}
