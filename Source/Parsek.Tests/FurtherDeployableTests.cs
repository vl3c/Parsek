using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A part with several stock deployables (todo SECOND-DEPLOYABLE-NOT-RECORDED): HabTech2's solar
    /// trusses carry a joint, two wings and radiators, each a ModuleDeployablePart of its own. The
    /// first is the part's, every later one is recorded, seeded, promoted, read from the snapshot,
    /// tracked at the sun and swept by its own module index (<see cref="FurtherDeployables"/>).
    /// </summary>
    [Collection("Sequential")]
    public class FurtherDeployableTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const ModuleDeployablePart.DeployState Extended = ModuleDeployablePart.DeployState.EXTENDED;
        private const ModuleDeployablePart.DeployState Retracted = ModuleDeployablePart.DeployState.RETRACTED;
        private readonly Planetarium previousPlanetarium;

        public FurtherDeployableTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ModuleDeployableSolarPanel Panel(
            string clip, ModuleDeployablePart.DeployState state = ModuleDeployablePart.DeployState.RETRACTED)
        {
            var panel = Module<ModuleDeployableSolarPanel>("ModuleDeployableSolarPanel");
            panel.animationName = clip;
            panel.deployState = state;
            return panel;
        }

        private static IEnumerable<(PartEventType, double, int)> Indexed(Side side)
            => side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex));

        private static Side SideOf(Vessel v, bool background)
            => background ? BackgroundSide(v, "CheckDeployableState", "CheckAnimateGenericState")
                : ActiveSide(v, "CheckDeployableState", "CheckAnimateGenericState");

        // ------------------------------------------------------------- recording

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EachWingOfATruss_IsRecordedAtTheEndOfItsOwnMotion(bool background)
        {
            ModuleDeployableSolarPanel joint = Panel("SARJ_unlock"), wingA = Panel("solarA_deploy"), wingB = Panel("solarB_deploy");
            // The joint is the part's although it is not its first module: its events carry index 0.
            Side side = SideOf(MakeVessel("ht2.P3.SAW", Module<PartModule>("ModuleB9PartSwitch"), joint, wingA, wingB), background);
            side.Poll(1010.0);
            wingB.deployState = ModuleDeployablePart.DeployState.EXTENDING;
            side.Poll(1015.0);
            wingB.deployState = Extended;
            side.Poll(1020.0);
            joint.deployState = Extended;
            side.Poll(1030.0);
            wingA.deployState = Extended;
            side.Poll(1040.0);
            side.Poll(1041.0);
            wingB.deployState = Retracted;
            side.Poll(1050.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0, 3), (PartEventType.DeployableExtended, 1030.0, 0),
                (PartEventType.DeployableExtended, 1040.0, 2), (PartEventType.DeployableRetracted, 1050.0, 3),
            }, Indexed(side));
        }

        [Theory]
        [InlineData("")]
        [InlineData("dummy")]
        public void AFurtherOneWithoutAClip_IsNotRecorded_AndAFirstOneWithoutADoesNotHideTheNext(string noClip)
        {
            // Bluedog's OV1 cores: the first module is a fixed panel, the second one folds out.
            ModuleDeployableSolarPanel second = Panel("boom"), third = Panel(noClip);
            Side side = SideOf(MakeVessel("bluedog.OV1.1.probeCore", Panel(""), second, third), background: false);
            side.Poll(1010.0);
            second.deployState = third.deployState = Extended;
            side.Poll(1020.0);
            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1020.0, 1) }, Indexed(side));
        }

        [Fact]
        public void AModsModuleThatPosesThePart_KeepsAFurtherDeployableOut()
        {
            var camera = Module<PartPackModuleTests.PackStub>("DMModuleScienceAnimateGeneric");
            ModuleDeployableSolarPanel second = Panel("boom");
            Side side = SideOf(MakeVessel("part", camera, Panel("dummy"), second), background: false);
            side.Poll(1010.0);
            second.deployState = Extended;
            side.Poll(1020.0);
            Assert.Empty(side.Events());
        }

        [Fact]
        public void AWingOutWhenTheRecordingStarts_IsSeeded_AndTheFirstPollIsQuiet()
        {
            Vessel v = MakeVessel("ht2.P3.SAW", Panel("SARJ_unlock", Extended), Panel("solarA_deploy", Extended), Panel("solarB_deploy"));
            var sets = new PartTrackingSets();
            PartStateSeeder.SeedPartStates(v, sets, null, null, seedColorChangerLights: true, logTag: "Recorder");
            Assert.Equal(new[] { Pid }, sets.extendedDeployables);
            Assert.Equal(new[] { FlightRecorder.EncodeEngineKey(Pid, 1) }, sets.deployedAnimateGenericModules);

            List<PartEvent> seeds = PartStateSeeder.EmitSeedEvents(
                sets, new Dictionary<uint, string> { [Pid] = "ht2.P3.SAW" }, 1000.0, "Recorder");
            Assert.Equal(new[] { 0, 1 }, seeds.Where(e => e.eventType == PartEventType.DeployableExtended)
                .Select(e => e.moduleIndex).OrderBy(i => i));
        }

        // ------------------------------------------------------------- the saved part

        private static ConfigNode Saved(params string[] states)
        {
            var part = new ConfigNode("PART");
            foreach (string state in states)
            {
                ConfigNode m = part.AddNode("MODULE");
                m.AddValue("name", state == null ? "ModuleB9PartSwitch" : "ModuleDeployableSolarPanel");
                if (state != null) m.AddValue("deployState", state);
            }
            return part;
        }

        [Fact]
        public void TheSavedPart_SaysWhereEachDeployableStands()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                Saved(null, "EXTENDED", "RETRACTED", "EXTENDING", "BROKEN", "EXTENDED"));
            Assert.Equal(true, b.deployableExtended);
            Assert.Equal(new[] { (1, true), (2, false), (5, true) }, b.deployModuleStates.Select(s => (s.Key, s.Value)));
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(Saved(null, "EXTENDED")).deployModuleStates);
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(
                Saved("EXTENDED", "EXTENDED"), modPosesInStockPlace: true)?.deployModuleStates);
        }

        // ------------------------------------------------------------- the ghost

        private static DeployableGhostInfo Clip(int moduleIndex, bool takesPartEvents = false) => new DeployableGhostInfo
        {
            partPersistentId = Pid, transforms = new List<DeployableTransformState>(), clipLengthSeconds = 4f,
            moduleIndex = moduleIndex, takesPartEvents = takesPartEvents,
        };

        private static GhostPlaybackState Truss(out DeployableGhostInfo joint, out DeployableGhostInfo wing)
        {
            joint = Clip(1, takesPartEvents: true);
            wing = Clip(2);
            joint.clips = wing.clips = new List<DeployableGhostInfo> { joint, wing };
            return new GhostPlaybackState { deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [Pid] = joint } };
        }

        private static void Send(GhostPlaybackState state, int moduleIndex, bool deployed)
            => GhostPlaybackLogic.ApplyDeployableState(state, new PartEvent
            {
                partPersistentId = Pid, moduleIndex = moduleIndex, ut = 10.0,
                eventType = deployed ? PartEventType.DeployableExtended : PartEventType.DeployableRetracted,
            }, deployed);

        [Fact]
        public void AnEventMovesItsOwnClip_AndIndexZeroIsThePartsFirstDeployable()
        {
            GhostPlaybackState state = Truss(out DeployableGhostInfo joint, out DeployableGhostInfo wing);
            Send(state, 2, true);
            Assert.Equal((false, true), (joint.currentDeployed, wing.currentDeployed));
            Send(state, 0, true);
            Send(state, 2, false);
            Assert.Equal((true, false), (joint.currentDeployed, wing.currentDeployed));
            // A clip that takes no part events is not found by index 0.
            joint.takesPartEvents = false;
            Assert.Null(GhostPlaybackLogic.SelectDeployableClip(joint, 0));
        }

        [Fact]
        public void TheSpawnPose_PutsEachDeployableWhereItWasSaved()
        {
            GhostPlaybackState state = Truss(out DeployableGhostInfo joint, out DeployableGhostInfo wing);
            state.snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline>
            {
                [Pid] = GhostVisualBuilder.TryParseSnapshotPartBaseline(Saved(null, "RETRACTED", "EXTENDED")),
            };
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            Assert.Equal((false, true), (joint.currentDeployed, wing.currentDeployed));
        }

        [Fact]
        public void APivotFollowsTheSun_OnlyWhileItsOwnPanelIsOut()
        {
            GhostPlaybackState state = Truss(out DeployableGhostInfo joint, out DeployableGhostInfo wing);
            var jointPivot = new SunTrackingGhostInfo { partPersistentId = Pid, moduleIndex = 1 };
            var wingPivot = new SunTrackingGhostInfo { partPersistentId = Pid, moduleIndex = 2 };
            var fixedPivot = new SunTrackingGhostInfo { partPersistentId = Pid, moduleIndex = 3, alwaysExtended = true };
            bool Out(SunTrackingGhostInfo s) => GhostPlaybackLogic.IsTrackedPanelFullyDeployed(state, s);
            Send(state, 0, true);
            Assert.Equal((true, false, true), (Out(jointPivot), Out(wingPivot), Out(fixedPivot)));
            Send(state, 2, true);
            Send(state, 0, false);
            Assert.Equal((false, true), (Out(jointPivot), Out(wingPivot)));
            Assert.Contains("currentDeployed=False", GhostPlaybackLogic.DescribeDeployableGateForPart(state, Pid, 1));
            Assert.Contains("currentDeployed=True", GhostPlaybackLogic.DescribeDeployableGateForPart(state, Pid, 2));

            // The break hides the whole truss.
            joint.breakSubtreeHidden = true;
            Assert.Equal((false, false), (Out(wingPivot), Out(fixedPivot)));

            // One deployable: the part's one clip answers, whatever the index.
            var single = Clip(-1);
            state.deployableInfos[Pid] = single;
            Assert.False(Out(wingPivot));
            Send(state, 0, true);
            Assert.True(Out(wingPivot));
        }

        // ------------------------------------------------------------- the picture sweep

        [Fact]
        public void TheSweep_PressesEachDeployableOnItsOwn()
        {
            PartParityStateModule Mod(int index, string name, string clip)
            {
                var m = new PartParityStateModule { Index = index, Name = name, Config = new ConfigNode("MODULE") };
                m.TypeChain.AddRange(new[] { name, "ModuleDeployablePart", "PartModule" });
                m.Config.AddValue("name", name);
                m.Config.AddValue("animationName", clip);
                return m;
            }
            var part = new PartParityStatePart { Name = "ht2.P3.SAW" };
            part.Modules.AddRange(new[]
            {
                Mod(0, "ModuleDeployableSolarPanel", "SARJ_unlock"), Mod(1, "ModuleDeployableSolarPanel", "solarA_deploy"),
                Mod(2, "ModuleDeployableSolarPanel", ""), Mod(3, "ModuleDeployableRadiator", "radiator_deploy"),
            });
            PartParityStateEnumeration r = PartParityStateRules.Enumerate(
                part, new PartParityCaseKey { Part = part.Name, Source = "HabTech2", Skin = "default" });
            Assert.Equal(new[] { ("deployed-m0", 0), ("deployed-m1", 1), ("deployed-m3", 3) },
                r.Cases.Where(c => c.StateOption.Family == "deployable").Select(c => (c.State, c.StateOption.ModuleIndex)));
            Assert.Equal(2, Assert.Single(r.Exclusions, e => e.Reason == "no-pose").ModuleIndex);
        }
    }
}
