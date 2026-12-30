using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// DMagic Orbital Science's rows of <see cref="ModPartModuleTable"/> and what they added to it:
    /// clips beside the deploy clip (event 51), a break, turns with an end and the objects a stowed
    /// dish hides. The mesh half needs the mod and is in the in-game ModPartModules cells.
    /// </summary>
    [Collection("Sequential")]
    public class DMagicPartModuleTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const int SampleSlot = 1, IndicatorSlot = 2, ExtraSlot = 3;
        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public DMagicPartModuleTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The mod's field names, public or not as the mod has them.
        internal class ScienceStub : PartModule
        {
            public bool IsDeployed;
            public string animationName;
            public string sampleAnim;
            public string indicatorAnim;
            public int experimentNumber;
            public int experimentLimit = 1;
            public float animSpeed = 1f;
            public bool oneWayAnimation;
        }

        internal sealed class SigintStub : ScienceStub
        {
            public bool broken;
        }

        internal sealed class ScannerStub : ScienceStub
        {
            public string camAnimate = "camDeploy";
            protected internal bool fullyDeployed;
            protected internal bool camDeployed;
        }

        internal sealed class BathymetryStub : ScienceStub
        {
            public bool lightsOn;
        }

        /// <summary>The moisture sensor's trap: here the read is counted, there it never returns.</summary>
        internal sealed class MoistureStub : ScienceStub, IScalarModule
        {
            public static int OnStopReads;
            protected internal bool fullyDeployed;
            public string ScalarModuleID => "moisture";
            public float GetScalar => 0f;
            public bool CanMove => true;
            public EventData<float, float> OnMoving => null;
            public EventData<float> OnStop { get { OnStopReads++; return null; } }
            public void SetScalar(float t) { }
            public void SetUIRead(bool state) { }
            public void SetUIWrite(bool state) { }
            public bool IsMoving() => false;
        }

        private static ModPartModuleRow DeployRow(string module)
        {
            Assert.True(ModPartModuleTable.TryGetRow(module, ModPartStateFamily.Deploy, out ModPartModuleRow row), module);
            return row;
        }

        private static PartEvent Evt(double ut, PartEventType type, float value = 0f, int midx = 0)
            => new PartEvent { ut = ut, partPersistentId = Pid, eventType = type, partName = "dm", value = value, moduleIndex = midx };

        private static readonly Dictionary<uint, string> Names = new Dictionary<uint, string> { { Pid, "dm" } };

        // ------------------------------------------------------------- the table

        [Theory]
        [InlineData("DMModuleScienceAnimate")]
        [InlineData("DMXRayDiffract")]
        [InlineData("DMUniversalStorageScience")]
        [InlineData("DMBioDrill")]
        [InlineData("DMReconScope")]
        [InlineData("DMSolarCollector")]
        [InlineData("DMUniversalStorageSolarCollector")]
        [InlineData("DMRoverGooMat")]
        [InlineData("DMSoilMoisture")]
        [InlineData("DMUniversalStorageSoilMoisture")]
        [InlineData("DMAnomalyScanner")]
        [InlineData("DMSIGINT")]
        [InlineData("DMBathymetry")]
        [InlineData("DMAsteroidScanner")]
        [InlineData("DMSeismicHammer")]
        public void EveryDeployingModule_StartsItsClipAtTheEvent_WithTheSavedFlag(string module)
        {
            ModPartModuleRow row = DeployRow(module);
            Assert.True(row.startMarked);
            Assert.Equal("IsDeployed", row.stateField);
            Assert.Equal("animationName", row.clipField);
            Assert.Equal(1f, row.deployedTime);
            Assert.Equal(ModPartStateRead.On, row.Classify("True"));
        }

        [Fact]
        public void OnlyDMagicSharesOneClip_AndTheOlderRowsKeepTheirClipEnd()
        {
            Assert.All(ModPartModuleTable.Rows.Where(r => r.startMarked && !r.ownClip), r => Assert.True(
                r.moduleName.StartsWith("DM") || r.moduleName == "USSimpleScience" || r.moduleName == "USAdvancedScience", r.moduleName));
            Assert.False(DeployRow(ModPartModuleTable.HabitatModuleName).startMarked);
            Assert.False(DeployRow(ModPartModuleTable.CurvedSolarPanelModuleName).startMarked);
        }

        // Slot numbers are in saved flights.
        [Theory]
        [InlineData("DMBioDrill", ExtraSlot, "verticalDrill")]
        [InlineData("DMReconScope", ExtraSlot, "loopingAnimName")]
        [InlineData("DMSolarCollector", ExtraSlot, "loopingAnim")]
        [InlineData("DMAnomalyScanner", ExtraSlot, "camAnimate")]
        [InlineData("DMRoverGooMat", SampleSlot, "sampleAnim")]
        [InlineData("DMModuleScienceAnimate", 0, "animationName")]
        [InlineData("DMModuleScienceAnimate", IndicatorSlot, "indicatorAnim")]
        [InlineData("DMModuleScienceAnimate", ExtraSlot, "looperAnimation")]
        [InlineData("DMAsteroidScanner", 0, "yellowLight")]
        [InlineData("DMSeismicHammer", 0, "hammerAnimation")]
        public void AClipKeepsItsSlot(string module, int slot, string field)
            => Assert.Equal(field, DeployRow(module).clips[slot].clipField);

        // The whole layout of every row with clips: a clip moved, dropped or put in front of another
        // plays the wrong one in flights already saved. New clips go last.
        [Theory]
        [InlineData("DMModuleScienceAnimate", "animationName sampleAnim indicatorAnim looperAnimation")]
        [InlineData("DMXRayDiffract", "animationName sampleAnim indicatorAnim")]
        [InlineData("DMUniversalStorageScience", "animationName sampleAnim indicatorAnim")]
        [InlineData("DMBioDrill", "animationName sampleAnim indicatorAnim verticalDrill")]
        [InlineData("DMReconScope", "animationName sampleAnim indicatorAnim loopingAnimName")]
        [InlineData("DMSolarCollector", "animationName sampleAnim indicatorAnim loopingAnim")]
        [InlineData("DMUniversalStorageSolarCollector", "animationName sampleAnim indicatorAnim loopingAnim")]
        [InlineData("DMRoverGooMat", "animationName sampleAnim indicatorAnim")]
        [InlineData("DMSoilMoisture", "animationName sampleAnim indicatorAnim")]
        [InlineData("DMUniversalStorageSoilMoisture", "animationName sampleAnim indicatorAnim")]
        [InlineData("DMAnomalyScanner", "animationName sampleAnim indicatorAnim camAnimate")]
        [InlineData("DMSIGINT", "animationName sampleAnim indicatorAnim")]
        [InlineData("DMBathymetry", "animationName sampleAnim indicatorAnim")]
        [InlineData("DMAsteroidScanner", "yellowLight")]
        [InlineData("DMSeismicHammer", "hammerAnimation")]
        [InlineData("DMModuleScienceAnimateGeneric", "animationName sampleAnim")]
        [InlineData("ModuleSpaceDustHarvester", "LoopAnimationName")]
        [InlineData("USAnimateGeneric", "secondaryAnimationName")]
        [InlineData("USAdvancedScience", "sampleAnimationName1 sampleAnimationName2")]
        [InlineData("CZ10BLaunchErector", "BottomArm TopArms BackPrepare BackRelease HoldClamps")]
        [InlineData("LHZNetController", "net")]
        [InlineData("USIAnimation", "secondaryAnimationName")]
        [InlineData("USIAnimatedFuelTank", "inflateAnimationName")]
        public void AModulesClipSlots_StartAsTheyWereSaved(string module, string saved)
            => Assert.StartsWith(saved + " ",
                string.Join(" ", ModPartModuleTable.RowsOf(module).Single(r => r.clips != null).clips.Select(c => (c.clipField ?? c.clipName) + c.clipSuffix)) + " ");

        [Fact]
        public void EveryModuleWithClips_HasItsSlotsPinned()
        {
            var pinned = typeof(DMagicPartModuleTests).GetMethod(nameof(AModulesClipSlots_StartAsTheyWereSaved))
                .GetCustomAttributesData().Where(a => a.AttributeType == typeof(InlineDataAttribute))
                .Select(a => (string)((IList<CustomAttributeTypedArgument>)a.ConstructorArguments[0].Value)[0].Value);
            Assert.Equal(ModPartModuleTable.Rows.Where(r => r.clips != null).Select(r => r.moduleName).OrderBy(n => n),
                pinned.OrderBy(n => n));
        }

        [Fact]
        public void ADishThatIsAlsoAnAntenna_IsStillOwnedByTheModRow()
        {
            var names = new List<string> { "ModuleDataTransmitter", "DMSIGINT", "ModuleJettison" };
            Assert.True(ModPartModuleTable.TryGetOwningRow(names, 1, ModPartStateFamily.Deploy, false, out _));
            Assert.False(ModPartModuleTable.TryGetOwningRow(names, 1, ModPartStateFamily.Deploy, true, out _));
            var scanner = new List<string> { "DMBathymetry" };
            Assert.True(ModPartModuleTable.TryGetOwningRow(scanner, 0, ModPartStateFamily.Light, true, out _));
            Assert.True(ModPartModuleTable.TryGetOwningRow(scanner, 0, ModPartStateFamily.Deploy, false, out _));
        }

        private sealed class SpeedStub { public float animSpeed; }

        [Theory]
        [InlineData(1.5f, 4f)]
        [InlineData(0f, 6f)]
        [InlineData(float.NaN, 6f)]
        public void AClipRunsAtTheModulesSpeed(float speed, float seconds)
            => Assert.Equal(seconds, GhostVisualBuilder.ResolveModPartClipSeconds(
                6f, "animSpeed", 1f, new SpeedStub { animSpeed = speed }), 1e-4f);

        [Theory]
        [InlineData(0.3f, 12)]
        [InlineData(4f, 41)]
        [InlineData(60f, 120)]
        [InlineData(float.NaN, 12)]
        public void AClipIsSampledTenTimesASecond_WithinBounds(float seconds, int count)
            => Assert.Equal(count, GhostVisualBuilder.ResolveModClipSampleCount(seconds));

        // ------------------------------------------------------------- never read

        [Fact]
        public void TheMoistureSensorsOnStop_IsNeverRead()
        {
            var module = Module<MoistureStub>("DMSoilMoisture");
            module.animationName = "arrayDeploy";
            Vessel v = MakeVessel("dmSoilMoisture", module);
            int before = MoistureStub.OnStopReads;
            Side side = ActiveSide(v);
            side.Poll(1010.0);
            module.IsDeployed = module.fullyDeployed = true;
            side.Poll(1020.0);
            ModPartModulePoll.SeedPart(v.parts[0], new PartTrackingSets(), "Recorder");

            Assert.Null(ModPartMember.Resolve(module, "OnStop"));
            Assert.Null(ModPartMember.ReadText(module, "IScalarModule.OnStop"));
            Assert.True(ModPartMember.IsForbidden("onstop"));
            Assert.False(ModPartMember.IsForbidden("GetScalar"));
            Assert.NotNull(ModPartMember.Resolve(module, "GetScalar"));
            Assert.Equal(before, MoistureStub.OnStopReads);
            Assert.Equal(new[] { PartEventType.DeployableExtended, PartEventType.ModuleSpinStarted },
                side.Events().Select(e => e.eventType));
        }

        // ------------------------------------------------------------- recording

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AScienceFlight_WritesOneEventPerChange_InBothRecorders(bool background)
        {
            var module = Module<ScannerStub>("DMAnomalyScanner");
            module.animationName = "deployDish";
            module.camAnimate = "camDeploy";
            module.sampleAnim = "sampleFill";
            module.experimentLimit = 4;
            Vessel v = MakeVessel("dmAnomScanner", module);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);

            side.Poll(1010.0);
            module.IsDeployed = true;
            side.Poll(1020.0);
            module.fullyDeployed = true;
            side.Poll(1022.0);
            module.camDeployed = true;
            side.Poll(1030.0);
            side.Poll(1031.0);
            module.experimentNumber = 1;
            side.Poll(1040.0);
            module.camDeployed = false;
            side.Poll(1050.0);
            module.fullyDeployed = false;
            side.Poll(1060.0);
            module.IsDeployed = false;
            side.Poll(1063.0);

            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0, 0, 0f), (PartEventType.ModuleSpinStarted, 1022.0, 0, 1f),
                (PartEventType.ModuleClipPlayed, 1030.0, ExtraSlot, 1f),
                (PartEventType.ModuleClipPlayed, 1040.0, SampleSlot, 0.25f),
                (PartEventType.ModuleClipPlayed, 1050.0, ExtraSlot, 0f),
                (PartEventType.ModuleSpinStopped, 1060.0, 0, 1f), (PartEventType.DeployableRetracted, 1063.0, 0, 0f),
            }, side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex, e.value)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheBathymetryScanner_RecordsItsClipAndItsLamps(bool background)
        {
            var module = Module<BathymetryStub>("DMBathymetry");
            Vessel v = MakeVessel("dmBathymetry", module);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            module.IsDeployed = module.lightsOn = true;
            side.Poll(1010.0);
            module.lightsOn = false;
            side.Poll(1020.0);
            Assert.Equal(new[] { PartEventType.DeployableExtended, PartEventType.LightOn, PartEventType.LightOff },
                side.Events().Select(e => e.eventType));
        }

        [Fact]
        public void APlayOnceClip_IsOneEventAtItsStart_AndOneAlreadyRunningIsNone()
        {
            var clip = new ModPartClipEntry { slot = 3, clipName = "verticalDrill" };
            Assert.Null(ModPartModulePoll.CheckClipStart(clip, false, Pid, "dm", 10.0));
            PartEvent started = ModPartModulePoll.CheckClipStart(clip, true, Pid, "dm", 11.0).Value;
            Assert.Equal((PartEventType.ModuleClipPlayed, 3, ModClipEvents.PlayedOnce),
                (started.eventType, started.moduleIndex, started.value));
            Assert.Null(ModPartModulePoll.CheckClipStart(clip, true, Pid, "dm", 12.0));
            Assert.Null(ModPartModulePoll.CheckClipStart(clip, false, Pid, "dm", 20.0));
            Assert.NotNull(ModPartModulePoll.CheckClipStart(clip, true, Pid, "dm", 21.0));

            var running = new ModPartClipEntry { slot = 0, playing = true };
            Assert.Null(ModPartModulePoll.CheckClipStart(running, true, Pid, "dm", 10.0));
        }

        [Theory]
        [InlineData("2", false, 4f, 0.5f)]
        [InlineData("9", false, 4f, 1f)]
        [InlineData("-1", false, 4f, 0f)]
        [InlineData("True", true, 1f, 1f)]
        [InlineData("False", true, 1f, 0f)]
        [InlineData("x", false, 4f, null)]
        [InlineData("", true, 1f, null)]
        [InlineData("1", false, 0f, null)]
        public void AHeldClipsLevel_IsTheSavedNumberOverItsLimit(string raw, bool flag, float limit, float? expected)
            => Assert.Equal(expected, ModPartModulePoll.ResolveClipLevel(raw, flag, limit));

        // The laser, the DAN and the X-ray never deploy: the same clip field is a play-once clip.
        [Fact]
        public void AOneWayModule_PlaysItsClipInstead_AndADeployingOneDoesNot()
        {
            ModPartModuleRow row = DeployRow("DMModuleScienceAnimate");
            var module = Module<ScienceStub>("DMModuleScienceAnimate");
            module.animationName = "laserBlast";
            Assert.False(ModPartModulePoll.TryResolveClip(row, row.clips[0], module, out _));
            Assert.False(ModPartModulePoll.IsOneWay(row, module));
            module.oneWayAnimation = true;
            Assert.True(ModPartModulePoll.TryResolveClip(row, row.clips[0], module, out string name));
            Assert.Equal("laserBlast", name);
            Assert.False(ModPartModulePoll.TryResolveClip(row, row.clips[SampleSlot], module, out _));
        }

        // ------------------------------------------------------------- parts with two deploy clips

        // One state moves both clips, so one event does (todo DMAGIC-SCIENCE-REPLAY).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APartWithABayDoorToo_RecordsOneEventForBothClips(bool background)
        {
            var module = Module<BayStub>("DMModuleScienceAnimate");
            module.animationName = "scopeShutter";
            module.bayAnimation = "Take 001";
            module.looperAnimation = "RollingGoo";
            module.USScience = true;
            Vessel v = MakeVessel("dmUSScope", Module<ScienceStub>("ModuleCommand"), module);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1005.0);
            module.IsDeployed = true;
            side.Poll(1010.0);
            side.Poll(1011.0);
            module.IsDeployed = false;
            side.Poll(1020.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1010.0, 1), (PartEventType.DeployableRetracted, 1020.0, 1),
            }, side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex)));

            module.IsDeployed = true;
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(v.parts[0], sets, "Recorder");
            Assert.Equal(PartEventType.DeployableExtended,
                Assert.Single(PartStateSeeder.EmitSeedEvents(sets, Names, 1000.0, "Recorder")).eventType);
            Assert.True(ModPartModulePoll.OwnsDeploy(v.parts[0]));
        }

        [Fact]
        public void TheSecondClip_IsTheOneTheModuleNames_AndOnlyWithItsFlag()
        {
            ModPartModuleRow science = DeployRow("DMModuleScienceAnimate"), scanner = DeployRow("DMAsteroidScanner");
            var module = new BayStub { bayAnimation = "Take 001" };
            Assert.Null(ModPartModulePoll.ResolveSecondClip(science, module));
            module.USScience = true;
            Assert.Equal("Take 001", ModPartModulePoll.ResolveSecondClip(science, module));
            module.bayAnimation = "";
            Assert.Null(ModPartModulePoll.ResolveSecondClip(science, module));

            Assert.Equal("Take 001", ModPartModulePoll.ResolveSecondClip(
                scanner, new AsertBay { USBayAnimation = "Take 001", USScience = true }));
            Assert.Null(ModPartModulePoll.ResolveSecondClip(scanner, new AsertBay { USBayAnimation = "Take 001" }));
            Assert.Null(ModPartModulePoll.ResolveSecondClip(DeployRow(ModPartModuleTable.HabitatModuleName), module));
        }

        [Fact]
        public void TheLooper_IsTheLastSlot_AndRunsWithTheDeployAtTheModulesSpeed()
        {
            ModPartModuleRow row = DeployRow("DMModuleScienceAnimate");
            Assert.Equal(ExtraSlot, row.clips.Length - 1);
            ModClipRow looper = row.clips[ExtraSlot];
            Assert.Equal((ModClipKind.DeployLoop, true), (looper.kind, looper.startsWithDeploy));
            var module = new BayStub { looperAnimation = "RollingGoo" };
            Assert.False(ModPartModulePoll.TryResolveClip(row, looper, module, out _));
            module.USScience = true;
            Assert.True(ModPartModulePoll.TryResolveClip(row, looper, module, out string name));
            Assert.Equal("RollingGoo", name);
            Assert.Equal(1.6f, GhostVisualBuilder.ResolveModPartClipSeconds(4f, looper.speedField, looper.speed, module), 1e-4f);
        }

        [Fact]
        public void AShorterDoor_OpensFirst_AndClosesLast()
        {
            float total = GhostPlaybackLogic.SpanTwoClips(6f, 1.5f, out DeployClipSpan main, out DeployClipSpan door);
            Assert.Equal(6f, total);
            foreach (bool back in new[] { false, true })
            {
                Assert.Equal(0.25f, GhostPlaybackLogic.ClipFraction(main, 0.25f, back), 1e-4f);
                Assert.Equal(0f, GhostPlaybackLogic.ClipFraction(door, 0f, back), 1e-4f);
                Assert.Equal(0.5f, GhostPlaybackLogic.ClipFraction(door, 0.125f, back), 1e-4f);
                Assert.Equal(1f, GhostPlaybackLogic.ClipFraction(door, 0.25f, back), 1e-4f);
                Assert.Equal(1f, GhostPlaybackLogic.ClipFraction(door, 0.9f, back), 1e-4f);
            }
        }

        [Fact]
        public void ALongerDoor_StartsAndStartsBackWithTheInstrument()
        {
            float total = GhostPlaybackLogic.SpanTwoClips(1f, 4f, out DeployClipSpan main, out DeployClipSpan door);
            Assert.Equal(4f, total);
            Assert.Equal(0.5f, GhostPlaybackLogic.ClipFraction(door, 0.5f, true), 1e-4f);
            // Out: done after its own second. Back: starts at once and waits folded.
            Assert.Equal(0.5f, GhostPlaybackLogic.ClipFraction(main, 0.125f, false), 1e-4f);
            Assert.Equal(1f, GhostPlaybackLogic.ClipFraction(main, 0.5f, false), 1e-4f);
            Assert.Equal(1f, GhostPlaybackLogic.ClipFraction(main, 1f, true), 1e-4f);
            Assert.Equal(0.5f, GhostPlaybackLogic.ClipFraction(main, 0.875f, true), 1e-4f);
            Assert.Equal(0f, GhostPlaybackLogic.ClipFraction(main, 0.5f, true), 1e-4f);
        }

        [Fact]
        public void TwoEqualClips_AndAClipAlone_TakeTheWholeMotion()
        {
            Assert.Equal(3f, GhostPlaybackLogic.SpanTwoClips(3f, 3f, out DeployClipSpan first, out DeployClipSpan second));
            Assert.Equal((0f, 0f), (first.share, second.share));
            Assert.Equal(0.4f, GhostPlaybackLogic.ClipFraction(default, 0.4f, true));
            Assert.Equal(3f, GhostPlaybackLogic.SpanTwoClips(3f, 0f, out first, out second));
            Assert.Equal((0f, 0f), (first.share, second.share));
        }

        // ------------------------------------------------------------- parts with one clip two modules play

        [Fact]
        public void OfTwoModulesOnOneClip_TheFirstOwnsIt()
        {
            var names = new List<string>
            {
                "DMEnviroSensor", "DMEnviroSensor", "DMModuleScienceAnimate", "DMModuleScienceAnimate",
            };
            Assert.True(ModPartModuleTable.TryGetOwningRow(names, 2, ModPartStateFamily.Deploy, false, out _));
            Assert.False(ModPartModuleTable.TryGetOwningRow(names, 3, ModPartStateFamily.Deploy, false, out _));
            // Modules with clips of their own still each own one.
            names = new List<string> { ModPartModuleTable.HabitatModuleName, ModPartModuleTable.HabitatModuleName };
            Assert.True(ModPartModuleTable.TryGetOwningRow(names, 0, ModPartStateFamily.Deploy, false, out _));
            Assert.True(ModPartModuleTable.TryGetOwningRow(names, 1, ModPartStateFamily.Deploy, false, out _));
        }

        [Theory]
        [InlineData(false, 1f, false)]
        [InlineData(false, -1f, false)]
        [InlineData(true, 1f, true)]
        [InlineData(true, 0f, true)]
        [InlineData(true, -1f, false)]
        [InlineData(true, null, true)]
        public void ASharedClip_StandsWhereItsLastCommandSentIt(bool anyFlag, float? speed, bool deployed)
            => Assert.Equal(deployed ? ModPartStateRead.On : ModPartStateRead.Off,
                ModPartModuleRow.SharedClipState(anyFlag, speed));

        private static ScienceStub[] SensorPair(string firstClip = "Take 001", string secondClip = "Take 001")
        {
            var pair = new[] { Module<ScienceStub>("DMModuleScienceAnimate"), Module<ScienceStub>("DMModuleScienceAnimate") };
            pair[0].animationName = firstClip;
            pair[1].animationName = secondClip;
            return pair;
        }

        /// <summary>The mod's own sequence on dmUSPresTemp: log with the second sensor (which has the
        /// first open the bay), then close with the first, which leaves the second's flag set.</summary>
        [Fact]
        public void TheFirstSensorsRetract_FoldsTheBay_WithTheSecondsFlagStillSet()
        {
            ScienceStub[] pair = SensorPair();
            float speed = 1f;
            Vessel v = MakeVessel("dmUSPresTemp", pair);
            ModPartModuleEntry owner = Assert.Single(ModPartModulePoll.Cache(v, "Recorder"));
            Assert.Equal(0, owner.moduleIndex);
            Assert.Single(owner.sharers);
            Assert.Contains(logLines, l => l.Contains("Mod part clip 'Take 001'") && l.Contains("shared with 1 module(s)"));
            owner.sharedClipSpeed = () => speed;

            Assert.Equal(ModPartStateRead.Off, owner.ReadState());
            pair[0].IsDeployed = pair[1].IsDeployed = true;
            Assert.Equal(ModPartStateRead.On, owner.ReadState());
            pair[0].IsDeployed = false;
            speed = -1f;
            Assert.Equal(ModPartStateRead.Off, owner.ReadState());
            pair[0].IsDeployed = true;
            speed = 1f;
            Assert.Equal(ModPartStateRead.On, owner.ReadState());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EitherSensorOpeningTheBay_WritesOneEventUnderTheOwnersIndex(bool background)
        {
            ScienceStub[] pair = SensorPair();
            Vessel v = MakeVessel("dmUSPresTemp", pair);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            pair[1].IsDeployed = true;
            side.Poll(1010.0);
            pair[0].IsDeployed = true;
            side.Poll(1011.0);
            pair[0].IsDeployed = pair[1].IsDeployed = false;
            side.Poll(1020.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1010.0, 0), (PartEventType.DeployableRetracted, 1020.0, 0),
            }, side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex)));
            Assert.Equal(new[] { 0 }, ModPartModulePoll.ReadDeployModules(v.parts[0]).Select(m => m.Key));
        }

        [Fact]
        public void ASecondModuleWithAnotherClip_DoesNotSpeakForTheFirst()
        {
            ScienceStub[] pair = SensorPair(secondClip: "otherClip");
            // Each has a clip, so each is recorded under its own index.
            List<ModPartModuleEntry> owners = ModPartModulePoll.Cache(MakeVessel("dmOther", pair), "Recorder");
            Assert.Equal(new[] { (0, "Take 001"), (1, "otherClip") }, owners.Select(o => (o.moduleIndex, o.deployClip)));
            Assert.All(owners, o => Assert.Null(o.sharers));
            Assert.Contains(logLines, l => l.Contains("Mod part clip 'Take 001'") && l.Contains("1 left out"));
            pair[1].IsDeployed = true;
            Assert.Equal(ModPartStateRead.Off, owners[0].ReadState());
            Assert.Equal(ModPartStateRead.On, owners[1].ReadState());
        }

        // A clip event names the part and the slot, not the module: two modules writing one slot
        // overwrote each other's level at every poll.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OfTwoModulesWithClips_OnlyTheFirstOnesAreRecorded(bool background)
        {
            ScienceStub[] pair = SensorPair(secondClip: "otherClip");
            pair[0].sampleAnim = "samplesA";
            pair[1].sampleAnim = "samplesB";
            pair[0].experimentLimit = pair[1].experimentLimit = 4;
            Vessel v = MakeVessel("dmTwoSamples", pair);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            pair[0].experimentNumber = 1;
            pair[1].experimentNumber = 3;
            pair[1].IsDeployed = true;
            side.Poll(1010.0);
            side.Poll(1011.0);
            pair[0].experimentNumber = 2;
            side.Poll(1020.0);

            Assert.Equal(new[] { (1010.0, 0.25f), (1020.0, 0.5f) },
                side.Events().Where(e => e.eventType == PartEventType.ModuleClipPlayed).Select(e => (e.ut, e.value)));
            // The second module's own deploy is still recorded: that event names its module.
            Assert.Contains(side.Events(), e => e.eventType == PartEventType.DeployableExtended && e.moduleIndex == 1);
            Assert.Contains(logLines, l => l.Contains("midx=1 not recorded") && l.Contains("holds the clip slots"));
        }

        [Fact]
        public void TheClipHolder_IsTheModuleTheGhostTakesItsClipsFrom()
        {
            // A module without clips of its own holds none, wherever it sits.
            var names = new List<string> { "ModuleCommand", "PlanetaryModule", "DMModuleScienceAnimate", "DMBioDrill" };
            Assert.Equal(2, ModPartModulePoll.ClipHolder(names, false));
            Assert.Equal(-1, ModPartModulePoll.ClipHolder(names, true));
            Assert.Equal(-1, ModPartModulePoll.ClipHolder(new List<string> { "ModuleCommand", "PlanetaryModule" }, false));
        }

        [Theory]
        [InlineData("True", "True", true)]
        [InlineData("False", "False", false)]
        [InlineData("False", "True", null)]
        [InlineData("True", "False", null)]
        public void ASnapshotOfASharedClip_SaysWhereItStands_OnlyWhenTheModulesAgree(
            string first, string second, bool? expected)
        {
            // PartNode joins modules of one name; a part's two sensors are two nodes.
            var part = new ConfigNode("PART");
            foreach (string flag in new[] { first, second })
            {
                ConfigNode m = part.AddNode("MODULE");
                m.AddValue("name", "DMModuleScienceAnimate");
                m.AddValue("IsDeployed", flag);
            }
            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(part);
            Assert.Equal(expected, baseline?.animateGenericDeployed);
            // Both are listed, as a saved part does not say whether they play one clip; a ghost with
            // one clip reads only the state above.
            Assert.Equal(new[] { (0, first == "True"), (1, second == "True") },
                baseline?.deployModuleStates.Select(s => (s.Key, s.Value)));
        }

        [Theory]
        [InlineData(100.0, true, false, false)]  // the start seed: the bay stands open
        [InlineData(105.0, true, false, true)]   // a deploy in the recording: the bay opens
        [InlineData(100.0, false, false, true)]  // any other deployable keeps its motion
        [InlineData(100.0, true, true, true)]    // a motion already running goes on
        public void ABayTheSnapshotCannotPlace_StandsOpenAtTheStart_AndOpensOnlyLater(
            double eventUT, bool startSeedSnaps, bool running, bool expectMotion)
        {
            var bay = new DeployableGhostInfo
            {
                partPersistentId = Pid, transforms = new List<DeployableTransformState>(), clipLengthSeconds = 10f,
                startSeedSnaps = startSeedSnaps, transitionActive = running, transitionStartUT = 99.0,
                transitionTargetFraction = 1f,
            };
            var state = new GhostPlaybackState
            {
                ghost = PartEventApplyCharacterizationTests.FakeLiveGhost(),
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, bay } },
            };
            var rec = new MockTrajectory
            {
                StartUTOverride = 100.0,
                PartEvents = new List<PartEvent> { Evt(eventUT, PartEventType.DeployableExtended) },
            };
            GhostPlaybackLogic.ApplyPartEvents(0, rec, eventUT + 0.02, state);
            Assert.True(bay.currentDeployed);
            // A motion is stamped with its event; without a pose to write it ends in the same walk.
            Assert.Equal(expectMotion, bay.transitionStartUT == eventUT);
        }

        private sealed class AsertBay { public string USBayAnimation; public bool USScience; }

        internal sealed class BayStub : ScienceStub
        {
            public string bayAnimation;
            public string looperAnimation;
            public bool USScience;
        }

        // ------------------------------------------------------------- the break

        [Fact]
        public void ADishThatBreaksAndIsRepaired_FollowsTheStockPanelsRules()
        {
            var module = Module<SigintStub>("DMSIGINT");
            Vessel v = MakeVessel("dmSIGINT", module);
            Side side = ActiveSide(v);
            module.IsDeployed = true;
            side.Poll(1010.0);
            module.broken = true;
            module.IsDeployed = false;
            side.Poll(1020.0);
            side.Poll(1021.0);
            module.broken = false;
            side.Poll(1030.0);
            Assert.Equal(new[]
            {
                PartEventType.DeployableExtended, PartEventType.DeployableBroken, PartEventType.DeployableRetracted,
            }, side.Events().Select(e => e.eventType));
        }

        [Fact]
        public void ADishRepairedWhileDeployed_WritesOnlyItsDeploy()
        {
            var module = Module<SigintStub>("DMSIGINT");
            Side side = ActiveSide(MakeVessel("dmSIGINT", module));
            module.IsDeployed = module.broken = true;
            side.Poll(1020.0);
            side.Poll(1021.0);
            module.broken = false;
            side.Poll(1030.0);
            Assert.Equal(new[] { PartEventType.DeployableBroken, PartEventType.DeployableExtended },
                side.Events().Select(e => e.eventType));
        }

        [Fact]
        public void ARailsSpan_WritesABreakAndARepairOnce()
        {
            var deployed = new PartTrackingSets();
            deployed.deployedAnimateGenericModules.Add(FlightRecorder.EncodeEngineKey(Pid, 1));
            var broken = new PartTrackingSets();
            broken.brokenDeployables.Add(Pid);
            Assert.Equal(PartEventType.DeployableBroken,
                Assert.Single(PartStateSeeder.EmitDiffEvents(deployed, broken, Names, 5.0, "BgRecorder")).eventType);
            Assert.Equal(PartEventType.DeployableRetracted,
                Assert.Single(PartStateSeeder.EmitDiffEvents(broken, new PartTrackingSets(), Names, 5.0, "BgRecorder")).eventType);
            Assert.Equal(PartEventType.DeployableExtended,
                Assert.Single(PartStateSeeder.EmitDiffEvents(broken, deployed, Names, 5.0, "BgRecorder")).eventType);
        }

        // ------------------------------------------------------------- start states

        [Fact]
        public void ARecordingThatStartsWithSamplesOut_SeedsTheLevel_AndOneAtRestSeedsNone()
        {
            var module = Module<ScienceStub>("DMRoverGooMat");
            module.sampleAnim = "GooSample";
            module.experimentLimit = 2;
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(MakeVessel("dmRoverGoo", module).parts[0], sets, "Recorder");
            Assert.Empty(PartStateSeeder.EmitSeedEvents(sets, Names, 1000.0, "Recorder"));

            module.IsDeployed = true;
            module.experimentNumber = 1;
            ModPartModulePoll.SeedPart(MakeVessel("dmRoverGoo", module).parts[0], sets, "Recorder");
            PartEvent seed = Assert.Single(PartStateSeeder.EmitSeedEvents(sets, Names, 1000.0, "Recorder"),
                e => e.eventType == PartEventType.ModuleClipPlayed);
            Assert.Equal((SampleSlot, 0.5f), (seed.moduleIndex, seed.value));
            Assert.Contains(logLines, l => l.Contains("Seeded mod part module") && l.Contains("heldClips=1"));
        }

        [Fact]
        public void ALevelChangedOnRails_IsReconciledBothWays_AndTheCloneIsItsOwn()
        {
            var one = new PartTrackingSets();
            one.modClipLevels[FlightRecorder.EncodeEngineKey(Pid, SampleSlot)] = 0.5f;
            var rest = new PartTrackingSets();
            PartEvent up = Assert.Single(PartStateSeeder.EmitDiffEvents(rest, one, Names, 5.0, "BgRecorder"));
            Assert.Equal((PartEventType.ModuleClipPlayed, SampleSlot, 0.5f), (up.eventType, up.moduleIndex, up.value));
            PartTrackingSets clone = PartStateSeeder.ClonePartTrackingSets(one);
            one.modClipLevels.Clear();
            Assert.Equal(0f, Assert.Single(PartStateSeeder.EmitDiffEvents(clone, one, Names, 5.0, "BgRecorder")).value);
        }

        [Fact]
        public void ASplit_SeedsWhatEachClipHolds()
        {
            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Evt(100, PartEventType.ModuleClipPlayed, 0.5f, SampleSlot),
                Evt(110, PartEventType.ModuleClipPlayed, 1f, IndicatorSlot),
                Evt(120, PartEventType.ModuleClipPlayed, 0f, IndicatorSlot),
                Evt(130, PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce, 0),
            }, 300.0);
            // A clip played through stands at its end in the tail; it does not play again.
            Assert.Equal(new[] { (0, 1f), (SampleSlot, 0.5f), (IndicatorSlot, 0f) },
                seeds.Select(s => (s.moduleIndex, s.value)));
            Assert.All(seeds, s => Assert.Equal(300.0, s.ut));
        }

        [Fact]
        public void TheSnapshot_GivesDeploySpinBreakLampsAndLevels()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                ("DMSoilMoisture", "IsDeployed", "True"), ("DMSoilMoisture", "experimentNumber", "2")));
            Assert.Equal(true, b.animateGenericDeployed);
            Assert.Equal(true, b.modSpinning);
            Assert.Contains(b.modClipNumbers, n => n.Key == SampleSlot && n.Value == 2f);

            b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                ("DMSIGINT", "IsDeployed", "False"), ("DMSIGINT", "broken", "True")));
            Assert.True(b.deployableBroken);

            b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                ("DMBathymetry", "IsDeployed", "True"), ("DMBathymetry", "lightsOn", "True")));
            Assert.Equal(true, b.animateGenericDeployed);
            Assert.Equal(true, b.colorChangerOn);
        }

        [Theory]
        [InlineData("False", null, true)]
        [InlineData("True", null, false)]
        [InlineData("False", "False", true)]
        [InlineData("False", "True", false)]
        public void AFoldedDish_HidesItsObjectsUntilDeployedOrItsShroudIsGone(string deployed, string shroud, bool hidden)
        {
            ConfigNode part = shroud == null
                ? PartNode(("DMSIGINT", "IsDeployed", deployed))
                : PartNode(("DMSIGINT", "IsDeployed", deployed), ("ModuleJettison", "isJettisoned", shroud));
            Assert.Equal(hidden, GhostVisualBuilder.StartsWithStowedObjectsHidden(part, DeployRow("DMSIGINT")));
            Assert.False(GhostVisualBuilder.StartsWithStowedObjectsHidden(part, DeployRow("DMReconScope")));
        }

        // ------------------------------------------------------------- the ghost's clips

        private static ModClipGhostInfo Clip(ModClipKind kind, int slot = 1) => new ModClipGhostInfo
        {
            partPersistentId = Pid, slot = slot, kind = kind, seconds = 4.0, returnSeconds = 2.0,
        };

        private static GhostPlaybackState StateWith(params ModClipGhostInfo[] clips) => new GhostPlaybackState
        {
            vesselName = "Probe",
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modClips = clips.ToList() },
        };

        [Fact]
        public void APlayOnceClip_RunsOnce_HoldsItsEnd_AndPlaysAgain()
        {
            ModClipGhostInfo c = Clip(ModClipKind.PlayOnce);
            GhostPlaybackState state = StateWith(c);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 50.0));
            Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyModClipEvent(
                state, Evt(100.0, PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce, 1), 0.0));
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(c, 102.0), 6);
            Assert.Equal(1.0, GhostPlaybackLogic.ModClipPositionAt(c, 500.0), 6);
            GhostPlaybackLogic.ApplyModClipEvent(
                state, Evt(600.0, PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce, 1), 0.0);
            Assert.Equal(0.25, GhostPlaybackLogic.ModClipPositionAt(c, 601.0), 6);
        }

        [Fact]
        public void ASplitsSeed_StandsAPlayOnceClipAtItsEnd_AndNeverRestartsIt()
        {
            PartEvent seed = Evt(300.0, PartEventType.ModuleClipPlayed, 1f, 1);
            ModClipGhostInfo tail = Clip(ModClipKind.PlayOnce);
            Assert.Equal(GhostPartEventOutcome.Applied,
                GhostPlaybackLogic.ApplyModClipEvent(StateWith(tail), seed, 300.0));
            Assert.Equal(1.0, GhostPlaybackLogic.ModClipPositionAt(tail, 300.0), 6);

            // Two pieces joined again: the seed lands while the clip still runs.
            ModClipGhostInfo joined = Clip(ModClipKind.PlayOnce);
            GhostPlaybackState state = StateWith(joined);
            GhostPlaybackLogic.ApplyModClipEvent(
                state, Evt(298.0, PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce, 1), 0.0);
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, GhostPlaybackLogic.ApplyModClipEvent(state, seed, 0.0));
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(joined, 300.0), 6);
        }

        [Fact]
        public void OfTwoClipsOnOneArm_TheLastPlayedIsWrittenLast()
        {
            ModClipGhostInfo across = Clip(ModClipKind.PlayOnce, 0), down = Clip(ModClipKind.PlayOnce, 3);
            GhostPlaybackState state = StateWith(across, down);
            GhostPlaybackLogic.ApplyModClipEvent(
                state, Evt(1.0, PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce, 0), 0.0);
            Assert.Equal(new[] { down, across }, state.synthesizedMotionInfos.modClips);
        }

        [Fact]
        public void AHeldClip_GoesToEachLevelAtItsOwnSpeeds_AndSnapsAtTheStart()
        {
            ModClipGhostInfo c = Clip(ModClipKind.Held);
            GhostPlaybackState state = StateWith(c);
            GhostPlaybackLogic.ApplyModClipEvent(state, Evt(10.0, PartEventType.ModuleClipPlayed, 0.5f, 1), 10.0);
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(c, 10.0), 6);
            GhostPlaybackLogic.ApplyModClipEvent(state, Evt(20.0, PartEventType.ModuleClipPlayed, 1f, 1), 10.0);
            Assert.Equal(0.75, GhostPlaybackLogic.ModClipPositionAt(c, 21.0), 6);
            Assert.Equal(1.0, GhostPlaybackLogic.ModClipPositionAt(c, 23.0), 6);
            GhostPlaybackLogic.ApplyModClipEvent(state, Evt(30.0, PartEventType.ModuleClipPlayed, 0f, 1), 10.0);
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(c, 31.0), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 40.0), 6);
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, GhostPlaybackLogic.ApplyModClipEvent(
                state, Evt(41.0, PartEventType.ModuleClipPlayed, 0f, 1), 10.0));
        }

        [Fact]
        public void TheRoverBaysSamples_ComeOutBehindTheDoors_AndGoInWithThem()
        {
            ModClipGhostInfo c = Clip(ModClipKind.Held);
            c.onlyWhileDeployed = true;
            c.deployDelay = 3.0;
            GhostPlaybackState state = StateWith(c);
            GhostPlaybackLogic.ApplyModClipEvent(state, Evt(5.0, PartEventType.ModuleClipPlayed, 1f, 1), 0.0);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 50.0), 6);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(100.0, PartEventType.DeployableExtended), 0.0);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 103.0), 6);
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(c, 105.0), 6);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(200.0, PartEventType.DeployableRetracted), 0.0);
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(c, 201.0), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 202.0), 6);
        }

        [Fact]
        public void ALoop_RunsWhileDeployed_AndFinishesItsTurn()
        {
            ModClipGhostInfo c = Clip(ModClipKind.DeployLoop);
            c.deployDelay = 1.0;
            GhostPlaybackState state = StateWith(c);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(100.0, PartEventType.DeployableExtended), 0.0);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 101.0), 6);
            Assert.Equal(0.25, GhostPlaybackLogic.ModClipPositionAt(c, 110.0), 6);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(110.0, PartEventType.DeployableRetracted), 0.0);
            Assert.Equal(0.75, GhostPlaybackLogic.ModClipPositionAt(c, 111.0), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 111.5), 6);
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart, GhostPlaybackLogic.ApplyModClipEvent(
                state, Evt(120.0, PartEventType.ModuleClipPlayed, 1f, 1), 0.0));
        }

        // SpaceDust's harvester sets its fan's speed to 0 and back to 1, whatever its angle.
        [Fact]
        public void ALoopWithNoWayBack_StopsWhereItStands_AndGoesOnFromThere()
        {
            ModClipRow fan = DeployRow("ModuleSpaceDustHarvester").clips[0];
            ModClipGhostInfo c = Clip(ModClipKind.DeployLoop);
            c.seconds = 4.0;
            c.returnSeconds = GhostPlaybackLogic.ModClipReturnSeconds(fan, 4.0, 4.0);
            GhostPlaybackState state = StateWith(c);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 50.0));
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(100.0, PartEventType.DeployableExtended), 0.0);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(101.0, PartEventType.DeployableRetracted), 0.0);
            foreach (double ut in new[] { 101.0, 102.0, 500.0 })
                Assert.Equal(0.25, GhostPlaybackLogic.ModClipPositionAt(c, ut), 6);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(600.0, PartEventType.DeployableExtended), 0.0);
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(c, 601.0), 6);
        }

        [Fact]
        public void AClipsWayBack_IsItsReturnSpeed_ElseItsOwnSpeed_AndNoneForALoop()
        {
            double Back(ModClipKind kind, float speed) => GhostPlaybackLogic.ModClipReturnSeconds(
                new ModClipRow { kind = kind, returnSpeed = speed }, 6.0, 3.0);
            Assert.Equal(1.5, Back(ModClipKind.DeployLoop, 4f));
            Assert.Equal(0.0, Back(ModClipKind.DeployLoop, 0f));
            Assert.Equal(3.0, Back(ModClipKind.Held, 0f));
        }

        [Fact]
        public void TwoPiecesOfOneFlight_ShowOneLoopPhase_AndAScrubGoesBackToTheSnapshot()
        {
            ModClipGhostInfo first = Clip(ModClipKind.DeployLoop), second = Clip(ModClipKind.DeployLoop);
            ModClipGhostInfo held = Clip(ModClipKind.Held, 2);
            held.limit = 2f;
            GhostPlaybackState state = StateWith(first, held);
            state.snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline>
            {
                {
                    Pid, new SnapshotPartBaseline
                    {
                        animateGenericDeployed = true,
                        modClipNumbers = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(2, 1f) },
                    }
                },
            };
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            GhostPlaybackLogic.ApplyDeployLinkedMods(
                StateWith(second), Evt(500.0, PartEventType.DeployableExtended), 500.0);
            Assert.Equal(GhostPlaybackLogic.ModClipPositionAt(first, 1001.5),
                GhostPlaybackLogic.ModClipPositionAt(second, 1001.5), 6);
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(held, 0.0), 6);

            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(600.0, PartEventType.DeployableRetracted), 0.0);
            GhostPlaybackLogic.ApplyModClipEvent(state, Evt(610.0, PartEventType.ModuleClipPlayed, 1f, 2), 0.0);
            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.True(first.looping);
            Assert.Equal(0.5, GhostPlaybackLogic.ModClipPositionAt(held, 5.0), 6);
        }

        [Theory]
        [InlineData(0.0, 5, 0, 1, 0f)]
        [InlineData(0.3, 5, 1, 2, 0.2f)]
        [InlineData(1.0, 5, 4, 4, 0f)]
        [InlineData(2.0, 5, 4, 4, 0f)]
        public void APosition_LiesBetweenTwoSamples(double position, int count, int from, int to, float share)
        {
            GhostPlaybackLogic.ResolveModClipSample(position, count, out int a, out int b, out float s);
            Assert.Equal((from, to), (a, b));
            Assert.Equal(share, s, 1e-4f);
        }

        [Fact]
        public void AClipEvent_WithoutTheClip_SaysWhy()
        {
            PartEvent evt = Evt(1, PartEventType.ModuleClipPlayed, 1f, 2);
            Assert.Equal(GhostPartEventOutcome.NoFamilyState,
                GhostPlaybackLogic.ApplyModClipEvent(new GhostPlaybackState(), evt, 0.0));
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                GhostPlaybackLogic.ApplyModClipEvent(StateWith(Clip(ModClipKind.Held)), evt, 0.0));
        }

        [Fact]
        public void AFoldedDishsObjects_ShowOnTheFirstDeploy_AndHideAgainWhenTheWalkRestarts()
        {
            var dish = new DeployableGhostInfo
            {
                partPersistentId = Pid, transforms = new List<DeployableTransformState>(),
                stowedObjects = new List<UnityEngine.Transform>(), stowedObjectsHidden = true,
                spawnStowedObjectsHidden = true,
            };
            var state = new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, dish } },
            };
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(10.0, PartEventType.DeployableRetracted), 0.0);
            Assert.True(dish.stowedObjectsHidden);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(20.0, PartEventType.DeployableExtended), 0.0);
            Assert.False(dish.stowedObjectsHidden);
            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.True(dish.stowedObjectsHidden);
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(20.0, PartEventType.ShroudJettisoned), 0.0);
            Assert.False(dish.stowedObjectsHidden);
            // A ghost handed over to a piece whose snapshot has it open.
            dish.stowedObjectsHidden = true;
            GhostPlaybackLogic.ApplyModClipBaseline(state, Pid, new SnapshotPartBaseline { animateGenericDeployed = true });
            Assert.False(dish.stowedObjectsHidden);
        }

        // ------------------------------------------------------------- turns with an end

        private static ModSpinGhostInfo SpinWith(ModSpinBody body)
            => new ModSpinGhostInfo { partPersistentId = Pid, bodies = { body } };

        [Fact]
        public void AnArm_TurnsOnAtItsUnwindRateToItsRestAngle()
        {
            var arm = new ModSpinBody { degreesPerSecond = 20f, unwindRate = 50f };
            ModSpinGhostInfo spin = SpinWith(arm);
            GhostPlaybackLogic.SetModSpinning(spin, true, 100.0, ramped: true);
            Assert.Equal(260.0, GhostPlaybackLogic.ModSpinAngleAt(arm, 113.0), 6);
            GhostPlaybackLogic.SetModSpinning(spin, false, 113.0, ramped: true);
            Assert.Equal(310.0, GhostPlaybackLogic.ModSpinAngleAt(arm, 114.0), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModSpinAngleAt(arm, 115.0), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModSpinAngleAt(arm, 900.0), 6);
        }

        [Fact]
        public void ADishWithALimit_StandsThere_AndComesBackTheWayItWent()
        {
            var dish = new ModSpinBody { degreesPerSecond = 20f, limitDegrees = 45f };
            ModSpinGhostInfo spin = SpinWith(dish);
            GhostPlaybackLogic.SetModSpinning(spin, true, 100.0, ramped: true);
            Assert.Equal(20.0, GhostPlaybackLogic.ModSpinAngleAt(dish, 101.0), 6);
            Assert.Equal(45.0, GhostPlaybackLogic.ModSpinAngleAt(dish, 200.0), 6);
            GhostPlaybackLogic.SetModSpinning(spin, false, 200.0, ramped: true);
            Assert.Equal(25.0, GhostPlaybackLogic.ModSpinAngleAt(dish, 201.0), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModSpinAngleAt(dish, 300.0), 6);

            ModSpinGhostInfo seeded = SpinWith(new ModSpinBody { degreesPerSecond = 20f, limitDegrees = 45f });
            GhostPlaybackLogic.SetModSpinning(seeded, true, 0.0, ramped: false);
            Assert.Equal(45.0, GhostPlaybackLogic.ModSpinAngleAt(seeded.bodies[0], 1.0), 6);
            GhostPlaybackLogic.ResetModSpin(seeded);
            Assert.Equal(0.0, GhostPlaybackLogic.ModSpinAngleAt(seeded.bodies[0], 1.0), 6);
        }

        // ------------------------------------------------------------- a promoted vessel

        private static List<PartEvent> Promote(PartTrackingSets live, PromotionPartFacts fact, params PartEvent[] recorded)
        {
            var events = new List<PartEvent>();
            PartStateSeeder.EmitPromotionStateEvents(live, new List<PromotionPartFacts> { fact },
                recorded.ToList(), events, 500.0, 400.0, 500.0, "Recorder");
            return events;
        }

        [Fact]
        public void APromotedPart_WritesTheLevelItsRecordingDoesNotShow()
        {
            var live = new PartTrackingSets();
            live.modClipLevels[FlightRecorder.EncodeEngineKey(Pid, SampleSlot)] = 1f;
            var fact = new PromotionPartFacts
            {
                pid = Pid, partName = "dm", animateGenericIndex = 0,
                savedModClips = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(SampleSlot, 2f) },
                spawn = new SnapshotPartBaseline
                {
                    modClipNumbers = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(SampleSlot, 1f) },
                },
            };
            PartEvent evt = Assert.Single(Promote(live, fact));
            Assert.Equal((PartEventType.ModuleClipPlayed, SampleSlot, 1f), (evt.eventType, evt.moduleIndex, evt.value));
            Assert.Empty(Promote(live, fact, Evt(200, PartEventType.ModuleClipPlayed, 1f, SampleSlot)));
            fact.spawn.modClipNumbers[0] = new KeyValuePair<int, float>(SampleSlot, 2f);
            Assert.Empty(Promote(live, fact));
        }

        [Fact]
        public void APromotedDish_ThatBrokeSinceTheSnapshot_WritesTheBreakOnly()
        {
            var live = new PartTrackingSets();
            live.brokenDeployables.Add(Pid);
            var fact = new PromotionPartFacts
            {
                pid = Pid, partName = "dm", hasModBreak = true, animateGenericIndex = 0,
                spawn = new SnapshotPartBaseline { animateGenericDeployed = true },
            };
            fact.moduleFamilies[0] = PromotionModuleFamily.AnimateGeneric;
            Assert.Equal(PartEventType.DeployableBroken, Assert.Single(Promote(live, fact)).eventType);
            Assert.Empty(Promote(live, fact, Evt(200, PartEventType.DeployableBroken)));
        }
    }
}
