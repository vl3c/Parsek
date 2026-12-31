using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A cargo bay part with a second ModuleAnimateGeneric (todo CARGO-BAY-SECOND-DOOR): the bay
    /// answers for the animation it names and the other one is a deploy of its own, in both
    /// recorders, the snapshot and the ghost's clips.
    /// </summary>
    [Collection("Sequential")]
    public class CargoBaySecondDoorTests : IDisposable
    {
        private const uint Pid = 100000u;
        private readonly Planetarium previousPlanetarium;

        public CargoBaySecondDoorTests()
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

        private static ModuleAnimateGeneric Door(string clip)
        {
            var door = Module<ModuleAnimateGeneric>("ModuleAnimateGeneric");
            door.animationName = clip;
            return door;
        }

        private static ModuleCargoBay Bay(int deployModuleIndex)
        {
            var bay = Module<ModuleCargoBay>("ModuleCargoBay");
            bay.DeployModuleIndex = deployModuleIndex;
            bay.closedPosition = 0f;
            return bay;
        }

        [Theory]
        [InlineData(false, 0)]
        [InlineData(true, 0)]
        [InlineData(false, 1)]
        [InlineData(true, 1)]
        public void EachDoorIsRecordedOnce_WhicheverTheBayNames(bool background, int bayDoor)
        {
            ModuleAnimateGeneric[] doors = { Door("Left"), Door("Right") };
            Vessel v = MakeVessel("garageSide", doors[0], doors[1], Bay(bayDoor));
            string[] checks = { "CheckAnimateGenericState", "CheckCargoBayState" };
            Side side = background ? BackgroundSide(v, checks) : ActiveSide(v, checks);
            side.Poll(1010.0);
            doors[bayDoor].animTime = 1f;
            side.Poll(1020.0);
            doors[1 - bayDoor].animTime = 1f;
            side.Poll(1030.0);
            side.Poll(1031.0);
            doors[bayDoor].animTime = 0f;
            side.Poll(1040.0);
            doors[1 - bayDoor].animTime = 0f;
            side.Poll(1050.0);
            Assert.Equal(new[]
            {
                (PartEventType.CargoBayOpened, 1020.0, 0), (PartEventType.DeployableExtended, 1030.0, 1 - bayDoor),
                (PartEventType.CargoBayClosed, 1040.0, 0), (PartEventType.DeployableRetracted, 1050.0, 1 - bayDoor),
            }, side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex)));
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("RetractableLadder", true)]
        public void TheOtherAnimation_IsSkipped_WithNoSecondDoor_OrBesideAnotherHandler(string handler, bool skipped)
        {
            Part one = MakeVessel("bay", Door("Left"), Bay(0)).parts[0];
            Assert.Equal(skipped, FlightRecorder.SkipsStandaloneAnimateGeneric(one, out int bay));
            Assert.Equal(-1, bay);
            // A bay whose index names no door opens by the first animation; the other one is its own.
            Part unnamed = MakeVessel("bay", Bay(0), Door("Left"), Door("Right")).parts[0];
            Assert.False(FlightRecorder.SkipsStandaloneAnimateGeneric(unnamed, out int first));
            Assert.Equal(1, first);
            if (handler == null) return;
            Part both = MakeVessel("bay", Door("Left"), Door("Right"), Bay(0),
                Module<PlanetaryBasePartTests.BaseStub>(handler)).parts[0];
            Assert.True(FlightRecorder.SkipsStandaloneAnimateGeneric(both, out _));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABayThatNamesNoDoor_IsRecordedByThePartsAnimation(bool background)
        {
            // PLANA's shuttle: DeployModuleIndex 0 is its thruster module. Open at the clip's start.
            ModuleAnimateGeneric doors = Door("Doors");
            ModuleCargoBay bay = Bay(0);
            bay.closedPosition = 1f;
            doors.animTime = 1f;
            Vessel v = MakeVessel("PROXI-SC-body", Module<ModuleRCSFX>("ModuleRCSFX"), doors, bay);
            Assert.Equal((1f, 1), BayOf(v.parts[0], null));
            string[] checks = { "CheckAnimateGenericState", "CheckCargoBayState" };
            Side side = background ? BackgroundSide(v, checks) : ActiveSide(v, checks);
            side.Poll(1010.0);
            doors.animTime = 0f;
            side.Poll(1020.0);
            doors.animTime = 1f;
            side.Poll(1030.0);
            Assert.Equal(new[] { (PartEventType.CargoBayOpened, 1020.0), (PartEventType.CargoBayClosed, 1030.0) },
                side.Events().Select(e => (e.eventType, e.ut)));
        }

        [Fact]
        public void ABaysDoor_IsTheModuleItNames_WhereStockTakesThatOne()
        {
            Part p = MakeVessel("bay", Door(null), Module<ModuleJettison>("ModuleJettison"), Door("Doors"), Bay(1)).parts[0];
            Assert.Equal(1, FlightRecorder.BayDoorIndex(p, Bay(1)));
            Assert.Equal(2, FlightRecorder.BayDoorIndex(p, Bay(3)));
            Assert.Equal(9, FlightRecorder.BayDoorIndex(p, Bay(9)));
            Assert.Equal(-1, FlightRecorder.BayDoorIndex(p, null));
            Part none = MakeVessel("shroud", Module<ModuleDecouple>("ModuleDecouple"), Bay(0)).parts[0];
            Assert.Equal(0, FlightRecorder.BayDoorIndex(none, Bay(0)));
        }

        [Theory]
        [InlineData("ModuleControlSurface")]
        [InlineData("ModuleAeroSurface")]
        public void AnAnimationBesideASurface_IsTheWingsOwnFold(string surface)
        {
            // SXT's, PLANA's and REKT's folding wings: the fold has a button and events of its own.
            Part wing = MakeVessel("wing", Door("Fold"), Module<ModuleControlSurface>(surface)).parts[0];
            Assert.False(FlightRecorder.SkipsStandaloneAnimateGeneric(wing, out int bay));
            Assert.Equal(-1, bay);
            Assert.True(GhostVisualBuilder.TryGetStandaloneAnimateGenericDeployAnimation(wing, false, out string fold));
            Assert.Equal("Fold", fold);
            // A mod's own deploy module beside a surface still gives way to it.
            Assert.True(FlightRecorder.StockPosesDeploy(wing));
            // A second door beside a bay and a surface is recorded too.
            Part belly = MakeVessel("belly", Door("Bay"), Door("Other"), Bay(0), Module<ModuleControlSurface>(surface)).parts[0];
            Assert.False(FlightRecorder.SkipsStandaloneAnimateGeneric(belly, out bay));
            Assert.Equal(0, bay);
            Part door = MakeVessel("door", Door("Fold")).parts[0];
            Assert.True(GhostVisualBuilder.TryGetStandaloneAnimateGenericDeployAnimation(door, false, out string clip));
            Assert.Equal("Fold", clip);
            Assert.False(GhostVisualBuilder.TryGetStandaloneAnimateGenericDeployAnimation(door, true, out _));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheFoldOfAWingWithAnElevon_IsRecordedUnderItsOwnModule(bool background)
        {
            ModuleAnimateGeneric fold = Door("Fold");
            Vessel v = MakeVessel("wing", Module<ModuleControlSurface>("ModuleControlSurface"), fold);
            string[] checks = { "CheckAnimateGenericState" };
            Side side = background ? BackgroundSide(v, checks) : ActiveSide(v, checks);
            side.Poll(1010.0);
            fold.animTime = 1f;
            side.Poll(1020.0);
            fold.animTime = 0f;
            side.Poll(1030.0);
            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1020.0, 1), (PartEventType.DeployableRetracted, 1030.0, 1) },
                side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex)));
        }

        // Ferram takes ModuleCargoBay off every part, and a Mk2 or Mk3 bay is shut at its clip's far end.
        private static ConfigNode SavedBay(params string[] modules)
        {
            var part = new ConfigNode("PART");
            foreach (string name in modules) part.AddNode("MODULE").AddValue("name", name);
            return part;
        }

        [Fact]
        public void ABayWithASecondDoor_RecordedWithFerram_HasTwoPlainDoors()
        {
            Part two = MakeVessel("bay", Door("Left"), Door("Right"), Bay(0)).parts[0];
            List<DeployClipModule> modules = GhostVisualBuilder.CollectSeveralDeployModules(two);
            Assert.Equal(new[] { true, false }, modules.ConvertAll(m => m.cargoBay));
            Assert.Equal(new[] { false, false }, GhostVisualBuilder.WithoutCargoBay(modules).ConvertAll(m => m.cargoBay));
            Assert.Null(GhostVisualBuilder.WithoutCargoBay(null));
        }

        private static (float, int)? BayOf(Part prefab, ConfigNode saved)
        {
            RecordedCargoBay bay = GhostVisualBuilder.ResolveRecordedCargoBay(prefab, saved);
            return bay == null ? ((float, int)?)null : (bay.closedPosition, bay.deployModuleIndex);
        }

        [Fact]
        public void TheReplaysBay_IsTheOneThePartHadWhenItWasRecorded()
        {
            ModuleCargoBay module = Bay(0);
            module.closedPosition = 1f;
            Part stock = MakeVessel("mk3CargoBayS", Door("Cargo"), module).parts[0];
            Assert.Equal((1f, 0), BayOf(stock, null));
            Assert.Equal((1f, 0), BayOf(stock, SavedBay("ModuleAnimateGeneric", "ModuleCargoBay")));
            Assert.Equal((1f, 0), BayOf(stock, SavedBay("ModuleAnimateGeneric")));
            // Recorded with Ferram: its events are the lone animation's.
            Assert.Null(BayOf(stock, SavedBay("ModuleAnimateGeneric", "GeometryPartModule")));

            Part ferram = MakeVessel("mk3CargoBayS", Door("Cargo")).parts[0];
            Assert.Null(BayOf(ferram, SavedBay("ModuleAnimateGeneric", "GeometryPartModule")));
            ferram.partInfo = new AvailablePart { name = "mk3CargoBayS", configFileFullName = "bay.cfg" };
            var file = new ConfigNode();
            ConfigNode config = file.AddNode("PART");
            config.AddValue("name", "mk3CargoBayS");
            ConfigNode bay = config.AddNode("MODULE");
            bay.AddValue("name", "ModuleCargoBay");
            bay.AddValue("DeployModuleIndex", "0");
            bay.AddValue("closedPosition", "1");
            PristinePartFxResolver.ResetForTesting();
            PristinePartFxResolver.LoadFileRootOverrideForTesting = _ => file;
            try
            {
                // Recorded before Ferram: the bay from the part's own file.
                Assert.Equal((1f, 0), BayOf(ferram, SavedBay("ModuleAnimateGeneric", "ModuleCargoBay")));
            }
            finally
            {
                PristinePartFxResolver.ResetForTesting();
            }
        }

        [Fact]
        public void APartWithNoBay_IsPolledWhole()
        {
            Part p = MakeVessel("doors", Door("Left"), Door("Right")).parts[0];
            Assert.False(FlightRecorder.SkipsStandaloneAnimateGeneric(p, out int bay));
            Assert.Equal(-1, bay);
        }

        private static ConfigNode Saved(string left, string right, string extra = null)
        {
            var node = new ConfigNode("PART");
            foreach (string time in new[] { left, right })
            {
                ConfigNode m = node.AddNode("MODULE");
                m.AddValue("name", "ModuleAnimateGeneric");
                m.AddValue("animTime", time);
            }
            node.AddNode("MODULE").AddValue("name", "ModuleCargoBay");
            if (extra != null) node.AddNode("MODULE").AddValue("name", extra);
            return node;
        }

        [Fact]
        public void TheSnapshot_SaysWhereEachDoorStands()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(Saved("0", "1"), 0f, 0);
            Assert.False(b.cargoBayOpen);
            Assert.Equal(new[] { new KeyValuePair<int, bool>(1, true) }, b.deployModuleStates);
            b = GhostVisualBuilder.TryParseSnapshotPartBaseline(Saved("0", "1"), 0f, 1);
            Assert.True(b.cargoBayOpen);
            Assert.Equal(new[] { new KeyValuePair<int, bool>(0, false) }, b.deployModuleStates);
            // Another handler owns the part's animations, as on the live side.
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(
                Saved("0", "1", "RetractableLadder"), 0f, 0).deployModuleStates);
        }

        // The bay's clip is module 1 here, so a bay event's own index (0) names the other door.
        private static GhostPlaybackState Doors(out DeployableGhostInfo other, out DeployableGhostInfo bay)
        {
            DeployableGhostInfo Clip(int index, bool isBay)
            {
                var info = new DeployableGhostInfo
                {
                    partPersistentId = Pid, transforms = new List<DeployableTransformState>(),
                    clipLengthSeconds = 4f, moduleIndex = index, cargoBay = isBay,
                };
                GhostPlaybackLogic.StampEndMarkedMotion(info, 1f, 1f, 1f);
                return info;
            }
            other = Clip(0, false);
            bay = Clip(1, true);
            other.clips = bay.clips = new List<DeployableGhostInfo> { other, bay };
            return new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [Pid] = other },
            };
        }

        private static PartEvent Evt(double ut, PartEventType type, int index) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, eventType = type, moduleIndex = index,
        };

        [Fact]
        public void ABayEvent_MovesTheBaysClip_AndADeployEventTheOther()
        {
            GhostPlaybackState state = Doors(out DeployableGhostInfo other, out DeployableGhostInfo bay);
            GhostPlaybackLogic.ApplyCargoBayState(state, Evt(10.0, PartEventType.CargoBayOpened, 0), open: true);
            Assert.True(bay.currentDeployed);
            Assert.False(other.currentDeployed);
            GhostPlaybackLogic.ApplyDeployableState(state, Evt(20.0, PartEventType.DeployableExtended, 0), deployed: true);
            GhostPlaybackLogic.ApplyCargoBayState(state, Evt(30.0, PartEventType.CargoBayClosed, 0), open: false);
            Assert.False(bay.currentDeployed);
            Assert.True(other.currentDeployed);
        }

        [Fact]
        public void TheFloorOfADoor_IsItsOwnPreviousEvent()
        {
            var events = new List<PartEvent>
            {
                Evt(10.0, PartEventType.CargoBayOpened, 0), Evt(11.0, PartEventType.DeployableExtended, 0),
                Evt(20.0, PartEventType.CargoBayClosed, 0), Evt(21.0, PartEventType.DeployableRetracted, 0),
            };
            List<EndMarkedDeployEntry> schedule = GhostPlaybackLogic.BuildEndMarkedDeploySchedule(events);
            Assert.Equal(new[] { double.NaN, double.NaN, 10.0, 11.0 }, schedule.Select(e => e.moduleFloorUT));
            Assert.Equal(10.0, GhostPlaybackLogic.FindEndMarkedFloorUT(schedule, events[2], false, perModule: true));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void TheBaseline_PosesBothDoors(bool bayOpen, bool otherOpen)
        {
            GhostPlaybackState state = Doors(out DeployableGhostInfo other, out DeployableGhostInfo bay);
            state.snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline>
            {
                [Pid] = new SnapshotPartBaseline
                {
                    cargoBayOpen = bayOpen,
                    deployModuleStates = new List<KeyValuePair<int, bool>> { new KeyValuePair<int, bool>(0, otherOpen) },
                },
            };
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            Assert.Equal(bayOpen, bay.currentDeployed);
            Assert.Equal(otherOpen, other.currentDeployed);
        }
    }
}
