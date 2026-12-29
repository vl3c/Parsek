using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Mk-33, MOLE and Pathfinder (todo WILD-BLUE-LOOKS-ON-REPLAYS): workshops, variants, mirrored panels, the
    /// smoke pipe and the lamps, from the recorder's readings to what the ghost shows. The stand-ins carry
    /// the member names and defaults of the mods' source (MOLE 1.31.2, Pathfinder 1.45.1, WBIResources).
    /// </summary>
    [Collection("Sequential")]
    public class WildBlueLookTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string Tower = ModPartModuleTable.CoolingTower, Gear = "wbiMk33NoseGear";
        private const string Status = ModPartModuleTable.StatusLight, Generic = "ModuleAnimateGeneric";
        private const PartEventType On = PartEventType.LightOn, Off = PartEventType.LightOff;

        private readonly Planetarium previousPlanetarium;

        public WildBlueLookTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = _ => { };
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private class LampStub : PartModule
        {
            public string animationName = "Lights";
            public bool isDeployed;
            public float red = 1f, green = 1f, blue = 1f, intensity, level = -1f;
        }

        private sealed class TowerStub : LampStub
        {
            public bool isCooling = true;
        }

        private sealed class VariantStub : PartModule
        {
            public string objects = "a,b;c", managedObjects = "Vents, Logo", fuelTankMesh = "Tank", workshopMesh = "Windows";
            public int selectedObject;
            public bool meshesVisible, isDeployed;
        }

        private sealed class GearLampStub : PartModule
        {
            public string animSwitch = "True";
        }

        private sealed class BrakeLampStub : PartModule
        {
            public bool on;
            public bool IsOn => on;
        }

        private static T Stub<T>(string name, Action<T> set) where T : PartModule
        {
            T stub = Module<T>(name);
            set(stub);
            return stub;
        }

        private static VariantStub Variant(string name) => Stub<VariantStub>(name, v =>
        {
            v.objects = "a,b;c";
            v.managedObjects = "Vents, Logo";
            v.fuelTankMesh = "Tank";
            v.workshopMesh = "Windows";
        });

        private static TowerStub Pipe() => Stub<TowerStub>(Tower, t =>
        {
            t.animationName = "Unfold";
            t.isCooling = true;
        });

        private static ModPoseRow Pose(string module)
            => ModPartModuleTable.RowsOf(module).Single(r => r.family == ModPartStateFamily.Pose).poses[0];

        private static Side SideOf(bool background, Vessel v) => background ? BackgroundSide(v) : ActiveSide(v);

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AWorkshopAVariantAndAPanelToggle_AreRecordedInFlight(bool background)
        {
            VariantStub mount = Variant(ModPartModuleTable.WildBlueMeshHelper), tubes = Variant(ModPartModuleTable.WildBlueMeshToggle),
                shop = Variant(ModPartModuleTable.WetWorkshop);
            Side side = SideOf(background, MakeVessel("WBI.OctoGirder", mount, tubes, shop));
            side.Poll(1010.0);
            int before = side.Events().Count();
            mount.selectedObject = 1;
            side.Poll(1020.0);
            tubes.meshesVisible = shop.isDeployed = true;
            side.Poll(1030.0);
            side.Poll(1040.0);
            Assert.Equal(new[] { (1020.0, 0, 1f), (1030.0, 1, 1f), (1030.0, 2, 1f) },
                side.Events().Skip(before).Select(e => (e.ut, e.moduleIndex, e.value)));
            Assert.All(side.Events(), e => Assert.Equal(PartEventType.ModulePoseSet, e.eventType));
        }

        // The module saves "cooling" as on from the start; it smokes only once it is unfolded.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheSmokePipe_SmokesWhileItCools_AndIsOut(bool background)
        {
            TowerStub pipe = Pipe();
            Side side = SideOf(background, MakeVessel("WBI.SmokePipe", pipe));
            side.Poll(1010.0);
            Assert.DoesNotContain(side.Events(), e => e.eventType == PartEventType.ModulePoseSet && e.value != 0f);
            int before = side.Events().Count();
            pipe.isDeployed = true;
            side.Poll(1020.0);
            pipe.isCooling = false;
            side.Poll(1030.0);
            pipe.isCooling = true;
            side.Poll(1040.0);
            pipe.isDeployed = false;
            side.Poll(1050.0);
            Assert.Equal(new[] { (1020.0, 1f), (1030.0, 0f), (1040.0, 1f), (1050.0, 0f) },
                side.Events().Skip(before).Where(e => e.eventType == PartEventType.ModulePoseSet).Select(e => (e.ut, e.value)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheLamps_AreRecordedAsLamps(bool background)
        {
            LampStub lamp = Module<LampStub>("WBILight");
            Side side = SideOf(background, MakeVessel("WBI.StationLight", lamp));
            side.Poll(1010.0);
            lamp.isDeployed = true;
            side.Poll(1020.0);
            side.Poll(1025.0);
            lamp.isDeployed = false;
            side.Poll(1030.0);
            Assert.Equal(new[] { (1020.0, On, 1), (1030.0, Off, 1) },
                side.Events().Select(e => (e.ut, e.eventType, e.moduleIndex)));
        }

        // catches: a stock animation or status light of any other part recorded as a lamp, and a switch read
        // the wrong way round.
        [Theory]
        [InlineData(Gear, false)]
        [InlineData(Gear, true)]
        [InlineData("GearSmall", false)]
        public void TheLandingGearsStockLamps_AreRecorded_OnThatGearOnly(string part, bool background)
        {
            GearLampStub landing = Stub<GearLampStub>(Generic, g => g.animSwitch = "True");
            BrakeLampStub brake = Module<BrakeLampStub>(Status);
            Side side = SideOf(background, MakeVessel(part, landing, brake));
            side.Poll(1010.0);
            landing.animSwitch = "False";
            side.Poll(1020.0);
            brake.on = true;
            side.Poll(1030.0);
            brake.on = false;
            landing.animSwitch = "True";
            side.Poll(1040.0);
            Assert.Equal(part == Gear
                    ? new[] { (1020.0, On, 1), (1030.0, On, 2), (1040.0, Off, 1), (1040.0, Off, 2) }
                    : new (double, PartEventType, int)[0],
                side.Events().Select(e => (e.ut, e.eventType, e.moduleIndex)).OrderBy(e => e));
        }

        // ------------------------------------------------------------- the snapshot

        [Theory]
        [InlineData("True", "True", 1f)]
        [InlineData("True", "False", 0f)]
        [InlineData("False", "True", 0f)]
        public void TheSnapshot_SmokesOnlyOut(string cooling, string deployed, float expected)
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                (Tower, "isCooling", cooling), (Tower, "isDeployed", deployed)));
            Assert.Equal(expected, Assert.Single(b.modPoseTargets).Value);
        }

        [Theory]
        [InlineData("EXTENDED", true, false)]
        [InlineData("RETRACTED", false, false)]
        [InlineData("BROKEN", null, true)]
        public void TheSnapshot_OpensAndBreaksTheMirroredPanelAsAStockOne(string state, bool? extended, bool broken)
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                PartNode((ModPartModuleTable.MirroredSolarPanel, "deployState", state)));
            Assert.Equal(extended, b.deployableExtended);
            Assert.Equal(broken, b.deployableBroken);
        }

        [Theory]
        [InlineData(Gear, true)]
        [InlineData("GearSmall", false)]
        public void TheSnapshot_ListsTheLitLandingLight_OfThatGearOnly(string part, bool listed)
        {
            // The tower beside them, so that the other gear has something to list too.
            ConfigNode node = PartNode((Generic, "animSwitch", "False"), (Status, "isEnabled", "True"), (Tower, "isCooling", "True"),
                (Tower, "isDeployed", "True"));
            node.AddValue("name", part);
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(node);
            Assert.Equal(listed ? new[] { 1 } : null, b.modLamps?.Select(l => l.Key).ToArray());
        }

        // ------------------------------------------------------------- what the ghost is sent to

        private static string[] Groups(string module)
            => ModPartPoses.ModuleGroups(Pose(module), Variant(module)).Select(g => string.Join("+", g)).ToArray();

        [Fact]
        public void TheGroups_AreThoseOfTheModules()
        {
            Assert.Equal(new[] { "a+b", "c" }, Groups(ModPartModuleTable.WildBlueMeshHelper));
            Assert.Equal(new[] { "", "a+b+c" }, Groups(ModPartModuleTable.WildBlueMeshToggle));
            // The tank's own model gives way to the workshop's.
            Assert.Equal(new[] { "Tank", "Vents+Logo+Windows" }, Groups(ModPartModuleTable.WetWorkshop));
        }

        [Fact]
        public void Smoke_StartsAndStopsAtOnce()
        {
            var smoke = new ModPoseGhostInfo { partPersistentId = Pid, ordinal = 0, emitters = new List<KspEmitterRef>() };
            var state = new GhostPlaybackState
            {
                vesselName = "Base",
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { smoke } },
            };
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, new SnapshotPartBaseline());
            Assert.Equal(0.0, GhostPlaybackLogic.ModPoseValueAt(smoke, 90.0));
            GhostPlaybackLogic.ApplyModPoseEvent(state, new PartEvent
            {
                ut = 100.0, partPersistentId = Pid, eventType = PartEventType.ModulePoseSet, value = 1f,
            }, 50.0);
            Assert.Equal(1.0, GhostPlaybackLogic.ModPoseValueAt(smoke, 100.0));
        }

        // A lamp's clip is linear, unlike stock's fade, and an interrupted one goes on from where it stood.
        [Theory]
        [InlineData(true, 0.0, 0f, 0f, 0f, false)]
        [InlineData(true, 1.0, 0f, 0.5f, 0.5f, false)]
        [InlineData(true, 2.0, 0f, 1f, 1f, true)]
        [InlineData(false, 0.5, 1f, 0.75f, 0.25f, false)]
        [InlineData(false, 0.5, 0.5f, 0.25f, 0.75f, false)]
        [InlineData(false, 5.0, 1f, 0f, 1f, true)]
        [InlineData(true, double.NaN, 0f, 1f, 1f, true)]
        [InlineData(false, -3.0, 1f, 0f, 1f, true)]
        public void ALampsClip_BrightensAndDarkensEvenly(
            bool on, double elapsed, float from, float level, float lens, bool settled)
        {
            LightFadeFrame f = GhostPlaybackLogic.ResolveClipFade(on, elapsed, from, 2f);
            Assert.Equal((level, lens, level > 0f, settled), (f.level, f.lensFraction, f.lightsEnabled, f.settled));
        }

        [Theory]
        // The config's strength, which the module does not save, times the player's level.
        [InlineData("level = 0.5", "intensity = 2", 0f, 1f)]
        // -1: a level nobody has set.
        [InlineData("level = -1", "intensity = 2", 0f, 2f)]
        [InlineData("level = 0", "intensity = 2", 0f, 0f)]
        [InlineData("level = 0.5", "", 1f, 0.5f)]
        // WBILight without an intensity has no Unity light to speak of.
        [InlineData("level = 1", "", 0f, 0f)]
        public void ALampsStrength_IsTheConfigsTimesTheLevel(string saved, string config, float inField, float expected)
        {
            LampStub lamp = Stub<LampStub>("WBILight", l => l.intensity = inField);
            Assert.True(GhostVisualBuilder.TryReadLampChoice(lamp, ConfigNode.Parse("red = 0.2\ngreen = 0.4\nblue = 0.6\n" + saved),
                ConfigNode.Parse(config), out Color color, out float strength));
            Assert.Equal((0.2f, 0.4f, 0.6f, expected), (color.r, color.g, color.b, strength));
            Assert.False(GhostVisualBuilder.TryReadLampChoice(Module<GearLampStub>(Generic), null, null, out _, out _));
        }

        [Fact]
        public void TheOldMoleTank_WearsItsSkin()
        {
            ConfigNode config = ConfigNode.Parse(@"
MODULE { name = WBITextureSwitcher
 transformName = Cylinder003
 TEXTURE { diffuseMap = a/MOLE
 normalMap = a/MOLENrm
 }
 TEXTURE { diffuseMap = a/Skylab
 }
}");
            string[] Skin(string index) => GhostMeshSwitches.Resolve(config,
                    PartNode((GhostMeshSwitches.WildBlueTextureSwitch, "selectedIndex", index)))?.Textures
                .Select(t => t.ObjectName + " " + t.ShaderProperty + "=" + t.TexturePath).ToArray();
            Assert.Equal(new[] { "Cylinder003 _MainTex=a/MOLE", "Cylinder003 _BumpMap=a/MOLENrm" }, Skin("0"));
            Assert.Equal(new[] { "Cylinder003 _MainTex=a/Skylab" }, Skin("1"));
            Assert.True(Skin("7") == null || Skin("7").Length == 0);
        }
    }
}
