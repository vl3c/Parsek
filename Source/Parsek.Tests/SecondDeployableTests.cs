using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A part with several stock deployables (todo SECOND-DEPLOYABLE-NOT-RECORDED): the first keeps
    /// the per-part state and its events of module 0, every further one with a clip of its own is
    /// recorded by its module index, and a tracker turns only while its own panel is out.
    /// </summary>
    [Collection("Sequential")]
    public class SecondDeployableTests : IDisposable
    {
        private const ModuleDeployablePart.DeployState In = ModuleDeployablePart.DeployState.RETRACTED;
        private const ModuleDeployablePart.DeployState Out = ModuleDeployablePart.DeployState.EXTENDED;
        private const ModuleDeployablePart.DeployState Moving = ModuleDeployablePart.DeployState.EXTENDING;

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public SecondDeployableTests()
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
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ModuleDeployableSolarPanel Panel(string clip, ModuleDeployablePart.DeployState state = In)
        {
            var m = Module<ModuleDeployableSolarPanel>("ModuleDeployableSolarPanel");
            m.animationName = clip;
            m.deployState = state;
            return m;
        }

        private static ModuleDeployableAntenna Antenna(string clip, ModuleDeployablePart.DeployState state = In)
        {
            var m = Module<ModuleDeployableAntenna>("ModuleDeployableAntenna");
            m.animationName = clip;
            m.deployState = state;
            return m;
        }

        private static Side Recorder(bool background, Vessel v)
        {
            string[] checks = { "CheckDeployableState", "CheckAnimateGenericState" };
            return background ? BackgroundSide(v, checks) : ActiveSide(v, checks);
        }

        private static IEnumerable<(PartEventType, double, int)> Seen(Side side)
            => side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex));

        // ------------------------------------------------------------------- the recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EachWingRecordsItsOwnDeploy(bool background)
        {
            // bluedog_Skylab_powerModuleSolar_double.
            ModuleDeployableSolarPanel first = Panel("PMD_deploy"), second = Panel("PMD_deploy2");
            Side side = Recorder(background, MakeVessel("bluedog.Skylab.powerModuleSolar.double", first, second));
            side.Poll(1010.0);
            Assert.Empty(side.Events());

            second.deployState = Moving;
            side.Poll(1020.0);
            Assert.Empty(side.Events());
            second.deployState = Out;
            side.Poll(1030.0);
            first.deployState = Out;
            side.Poll(1040.0);
            second.deployState = In;
            side.Poll(1050.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1030.0, 1),
                (PartEventType.DeployableExtended, 1040.0, 0),
                (PartEventType.DeployableRetracted, 1050.0, 1),
            }, Seen(side));
            Assert.Contains(logLines, l => l.Contains("DeployableExtended") && l.Contains("midx=1")
                && l.Contains("further-deployable"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnAntennaBesideAPanelWithoutAClip_IsRecorded(bool background)
        {
            // bluedog_OV1_1_probeCore: the panel is always out and moves nothing.
            ModuleDeployableAntenna antenna = Antenna("antennaDeploy");
            Side side = Recorder(background, MakeVessel("bluedog.OV1.1.probeCore", Panel("", Out), antenna));
            side.Poll(1010.0);
            antenna.deployState = Out;
            side.Poll(1020.0);
            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1020.0, 1) }, Seen(side));
        }

        [Fact]
        public void OnlyAFurtherModuleWithAClipOfItsOwnCounts()
        {
            PartModuleList modules = MakeVessel("p", Panel("a"), Panel("a"), Panel(""), Antenna("b")).parts[0].Modules;
            Assert.Equal(new[] { 3 }, Enumerable.Range(0, 4).Where(i => PartStateSeeder.IsFurtherDeployable(modules, i)));
        }

        // ------------------------------------------------------------------- seeds and the flown split-off

        [Fact]
        public void TheSeed_HoldsAFurtherPanelThatIsOut()
        {
            Vessel v = MakeVessel("wing", Panel("a"), Panel("b", Out));
            var sets = new PartTrackingSets();
            PartStateSeeder.SeedPartStates(v, sets, null, null, false, "Recorder");
            Assert.Equal(new[] { FlightRecorder.EncodeEngineKey(v.parts[0].persistentId, 1) }, sets.deployedAnimateGenericModules);
            Assert.Empty(sets.extendedDeployables);
        }

        [Theory]
        [InlineData("RETRACTED", Out, true)]
        [InlineData("EXTENDED", Out, false)]
        public void Promotion_ComparesTheFurtherPanelWithItsSavedState(
            string saved, ModuleDeployablePart.DeployState now, bool written)
        {
            Vessel v = MakeVessel("wing", Panel("a"), Panel("b", now));
            var sets = new PartTrackingSets();
            PartStateSeeder.SeedPartStates(v, sets, null, null, false, "Recorder");
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode(Saved("RETRACTED", saved, v.parts[0].persistentId));
            var events = new List<PartEvent>();
            PartStateSeeder.EmitPromotionStateEvents(sets, PartStateSeeder.CollectPromotionPartFacts(v, snapshot),
                new List<PartEvent>(), events, 50.0, 60.0, 100.0, "Recorder", v);
            Assert.Equal(written ? new[] { (PartEventType.DeployableExtended, 1) } : new (PartEventType, int)[0],
                events.Select(e => (e.eventType, e.moduleIndex)));
        }

        // ------------------------------------------------------------------- the replay's start

        private static ConfigNode Saved(string first, string second, uint pid = 100000u)
        {
            var part = new ConfigNode("PART");
            part.AddValue("persistentId", pid);
            foreach (string state in new[] { first, second })
            {
                ConfigNode m = part.AddNode("MODULE");
                m.AddValue("name", "ModuleDeployableSolarPanel");
                m.AddValue("deployState", state);
            }
            return part;
        }

        private static string States(SnapshotPartBaseline b)
            => b?.deployModuleStates == null ? "none"
                : string.Join(" ", b.deployModuleStates.Select(s => s.Key + (s.Value ? "out" : "in")));

        [Theory]
        [InlineData("RETRACTED", "EXTENDED", "0in 1out")]
        [InlineData("EXTENDED", "RETRACTED", "0out 1in")]
        [InlineData("EXTENDING", "EXTENDED", "1out")]
        [InlineData("EXTENDED", "RETRACTING", "none")]
        public void TheSnapshot_StartsEachPanelWhereItWasSaved(string first, string second, string expected)
        {
            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(Saved(first, second));
            Assert.Equal(expected, States(baseline));
            // The first panel's opinion never comes from the second one.
            Assert.Equal(first == "EXTENDED" ? true : first == "RETRACTED" ? false : (bool?)null, baseline.deployableExtended);
        }

        // ------------------------------------------------------------------- the trackers

        private static GhostPlaybackState Wings(bool firstOut, bool secondOut)
        {
            var clips = new List<DeployableGhostInfo>();
            foreach ((int index, bool isOut) in new[] { (0, firstOut), (3, secondOut) })
                clips.Add(new DeployableGhostInfo
                {
                    partPersistentId = 100000u, moduleIndex = index, clips = clips,
                    transforms = new List<DeployableTransformState>(), currentDeployed = isOut, deployFraction = isOut ? 1f : 0f,
                });
            return new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [100000u] = clips[0] },
            };
        }

        [Theory]
        [InlineData(0, true, false, true)]
        [InlineData(3, true, false, false)]
        [InlineData(3, false, true, true)]
        [InlineData(0, false, true, false)]
        // A tracker whose module has no clip is always out.
        [InlineData(SunTrackingGhostInfo.NoClip, false, false, true)]
        public void ATracker_TurnsOnlyWhileItsOwnPanelIsOut(int module, bool firstOut, bool secondOut, bool turns)
        {
            GhostPlaybackState state = Wings(firstOut, secondOut);
            var tracker = new SunTrackingGhostInfo { partPersistentId = 100000u, moduleIndex = module };
            Assert.Equal(turns, GhostPlaybackLogic.IsDeployablePoseFullyDeployedForTracker(state, tracker));
            Assert.False(GhostPlaybackLogic.IsDeployableTransitionRunningForTracker(state, tracker));
            state.deployableInfos[100000u].clips[1].transitionActive = true;
            Assert.Equal(module == 3, GhostPlaybackLogic.IsDeployableTransitionRunningForTracker(state, tracker));
        }

        // bluedog.voyagerMarsOrbiter.PSP: the clip of the second axis moves nothing and only lets it turn.
        [Fact]
        public void AClipThatMovesNothing_LetsItsTrackerTurnFromItsOwnEvent()
        {
            GhostPlaybackState state = Wings(false, false);
            DeployableGhostInfo second = state.deployableInfos[100000u].clips[1];
            GhostPlaybackLogic.StampEndMarkedMotion(second, 1f, 1f, 1f);
            var tracker = new SunTrackingGhostInfo { partPersistentId = 100000u, moduleIndex = 3 };
            GhostPlaybackLogic.UpdateActiveDeployables(state, 99.0);
            Assert.False(GhostPlaybackLogic.IsDeployablePoseFullyDeployedForTracker(state, tracker));
            var evt = new PartEvent
            {
                ut = 100.0, partPersistentId = 100000u, eventType = PartEventType.DeployableExtended, moduleIndex = 3,
            };
            Assert.Equal(GhostPartEventOutcome.NoResolvedVisual,
                GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, evt, deployed: true, immediate: false));
            GhostPlaybackLogic.UpdateActiveDeployables(state, 101.0);
            Assert.True(GhostPlaybackLogic.IsDeployablePoseFullyDeployedForTracker(state, tracker));
            Assert.False(GhostPlaybackLogic.IsDeployablePoseFullyDeployedForTracker(
                state, new SunTrackingGhostInfo { partPersistentId = 100000u, moduleIndex = 0 }));
        }

        [Fact]
        public void AnAntennaReadsOnlyTheEventsOfTheDeployableItWaitsFor()
        {
            PartModule data = Module<ModuleDataTransmitter>("ModuleDataTransmitter");
            PartModuleList dishFirst = MakeVessel("dish-first", Antenna("dish"), Panel("wing"), data).parts[0].Modules;
            PartModuleList dishSecond = MakeVessel("dish-second", Panel("wing"), Antenna("dish"), data).parts[0].Modules;
            Assert.Equal(0, PartStateSeeder.DeployEventModule(dishFirst, 0));
            Assert.Equal(1, PartStateSeeder.DeployEventModule(dishSecond, 1));
            // One deployable only: every deploy event of the part is its own, as before.
            Assert.Null(PartStateSeeder.DeployEventModule(MakeVessel("dish", data, Antenna("dish")).parts[0].Modules, 1));

            PartEvent Ev(double ut, PartEventType type, int module)
                => new PartEvent { ut = ut, partPersistentId = 7, eventType = type, moduleIndex = module };
            var events = new List<PartEvent>
            {
                Ev(10, PartEventType.DeployableExtended, 0), Ev(20, PartEventType.DeployableExtended, 1),
                Ev(30, PartEventType.DeployableRetracted, 1),
            };
            var spec = new GhostCommNetVesselSpec { VesselName = "v" };
            spec.Parts.Add(new GhostPartNodeSpec { Pid = 7, ParentIndex = 0 });
            spec.Antennas.Add(new GhostAntennaSpec
            {
                PartPid = 7, Power = 5e6, IsRelay = true, Combinable = true, Exponent = 0.75,
                DeployGated = true, DeployEventModule = 0,
            });
            // The panel folds at 30; the dish is still out.
            Assert.Equal(5e6, GhostCommNetMath.BuildTimeline(spec, events).Sample(35).Powers.RelayPower);
            Assert.False(GhostCommNetMath.DeployGatedCanCommAt(7, events, 35, false, 1));
        }
    }
}
