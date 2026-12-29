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
    /// Feline Utility Rovers (todo FELINE-ROVER-PARTS): covers, mounts, tank labels, rotors and the docking
    /// port's height, from the recorder's readings to what the ghost is sent to. The stand-ins carry the
    /// member names and defaults of the 1.3.6 release's modules.
    /// </summary>
    [Collection("Sequential")]
    public class FelineRoverTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string Toggle = ModPartModuleTable.KerbetrotterMeshToggle;
        private const string Switch = ModPartModuleTable.KerbetrotterMeshSwitch;
        private const string Contents = ModPartModuleTable.KerbetrotterResourceSwitch;
        private const string Height = ModPartModuleTable.KerbetrotterDockingHeight;

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public FelineRoverTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class ToggleStub : PartModule
        {
            public string transformNames;
            public bool transformsVisible = true;
        }

        private sealed class SwitchStub : PartModule
        {
            public string transforms;
            public int numModel;
        }

        private sealed class ContentsStub : PartModule
        {
            public string resourceConfiguration, setupGroup, selectedSetupID;
        }

        private static ToggleStub Cover(string name)
        {
            var stub = Module<ToggleStub>(Toggle);
            stub.transformNames = name;
            stub.transformsVisible = true;
            return stub;
        }

        private static PartEvent Evt(double ut, PartEventType type, float value, int index = 0) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, partName = "Lynx_FuelTankThin", eventType = type, value = value, moduleIndex = index,
        };

        private static PartEvent Set(double ut, float value) => Evt(ut, PartEventType.ModulePoseSet, value);

        private static GhostPlaybackState StateWith(ModPoseGhostInfo pose) => new GhostPlaybackState
        {
            vesselName = "Lynx",
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { pose } },
        };

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnEngineersChange_IsRecorded_ForCoversMountsAndContents(bool background)
        {
            ToggleStub left = Cover("Cover_Left"), right = Cover("Cover_Right");
            var bay = Module<SwitchStub>(Switch);
            bay.transforms = "None_Left, Aperture_Left, Cover_Left";
            var tank = Module<ContentsStub>(Contents);
            tank.resourceConfiguration = "KERBETROTTER_FUEL";
            tank.selectedSetupID = "LFO";
            Vessel v = MakeVessel("Lynx_FuelTankThin", left, right, bay, tank);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1010.0);
            int before = side.Events().Count();

            left.transformsVisible = false;
            side.Poll(1020.0);
            bay.numModel = 2;
            tank.selectedSetupID = "XEN";
            side.Poll(1030.0);
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (1020.0, 0, 0f), (1030.0, 2, 2f), (1030.0, 3, ModPoseRow.TextCode("XEN")),
            }, side.Events().Skip(before).Select(e => (e.ut, e.moduleIndex, e.value)));
            Assert.All(side.Events(), e => Assert.Equal(PartEventType.ModulePoseSet, e.eventType));
        }

        // The rule for a part changed in flight that is no light and no motion of the module's own.
        [Fact]
        public void AnEngineersChange_CountsAsAnAction_AndRebuildsNoGhost()
        {
            Assert.True(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Set(1020.0, 0f)));
            Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(PartEventType.ModulePoseSet));
        }

        [Fact]
        public void TheSnapshot_GivesEveryChoice_AndTheTextOfTheContents()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                (Toggle, "transformsVisible", "False"), (Switch, "numModel", "1"),
                (Contents, "selectedSetupID", "LFO"), (Height, "dockPosition", "0.7")));
            Assert.Equal(new[]
            {
                new KeyValuePair<int, float>(0, 0f), new KeyValuePair<int, float>(1, 1f),
                new KeyValuePair<int, float>(2, ModPoseRow.TextCode("LFO")), new KeyValuePair<int, float>(3, 0.7f),
            }, b.modPoseTargets);
        }

        [Fact]
        public void TextCodes_AreWholeNumbersAFloatHolds_AndTellTheModsContentsApart()
        {
            string[] ids =
            {
                "LFO", "LQT", "EC", "MON", "XEN", "ARG", "LIH", "NFL", "ORE", "CSP", "COM", "CNT", "DRT", "EQT", "EMS",
                "FRT", "FPS", "SKS", "SOL", "SAS", "SPT", "FOD", "OXY", "WAT", "LSU", "SPU", "MLC",
            };
            float[] codes = ids.Select(ModPoseRow.TextCode).ToArray();
            Assert.Equal(ids.Length, codes.Distinct().Count());
            Assert.All(codes, c => Assert.True(c >= 1f && c < 16777216f && c == (float)Math.Floor(c)));
            Assert.All(codes, c => Assert.Equal(c, (float)(double)c));
        }

        // ------------------------------------------------------------- lamps

        private const string Lamp = ModPartModuleTable.KerbetrotterLight, Look = ModPartModuleTable.KerbetrotterMultiLight;
        private const string Changer = ModPartModuleTable.ColorChangerModuleName, Airlock = "Lynx.RearAirlock";

        private static ModuleColorChanger LampModule(string name)
        {
            var lamp = Module<ModuleColorChanger>(name);
            lamp.toggleInFlight = true;
            return lamp;
        }

        // catches: a lamp counted twice, the lamp 0 of older recordings moving, a pod's second colour
        // changer recorded for the airlock's sake.
        [Theory]
        [InlineData("Lynx.Cockpit", new[] { Changer, Lamp }, new[] { 2 }, 0)]
        [InlineData("Lynx.CargoBay.Ramp", new[] { Lamp, Lamp }, new[] { 2 }, 1)]
        [InlineData("Lynx.CargoBay.Big", new[] { Lamp }, null, 1)]
        [InlineData("Lynx.Bumper", new[] { Look, Changer }, null, 0)]
        [InlineData(Airlock, new[] { Changer, Look, Changer }, new[] { 3 }, 1)]
        [InlineData("Another.Airlock", new[] { Changer, Look, Changer }, null, 0)]
        [InlineData("mk1pod", new[] { Changer, Changer }, null, 0)]
        public void EachLamp_HasItsNumber(string part, string[] modules, int[] numbered, int savedStockLamp)
        {
            Part p = MakeVessel(part, modules.Select(m => m == Look
                ? Module<SwitchStub>(m) : (PartModule)LampModule(m)).ToArray()).parts[0];
            Assert.Equal(numbered, ModPartModulePoll.LampNumbers(p)?.ToArray());
            Assert.Equal(savedStockLamp, ModPartLamps.StockModLamp(p));
            Assert.Equal(modules[0] == Look ? 1 : 0, ModPartLamps.StockLampIndex(p));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheHeadlight_IsRecordedBesideTheCabin(bool background)
        {
            ModuleColorChanger cabin = LampModule(Changer), headlight = LampModule(Lamp);
            Vessel v = MakeVessel("Lynx.Cockpit", cabin, headlight);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1010.0);
            headlight.animState = true;
            side.Poll(1020.0);
            side.Poll(1025.0);
            cabin.animState = true;
            side.Poll(1030.0);
            headlight.animState = false;
            side.Poll(1040.0);
            Assert.Equal(new[] { (1020.0, PartEventType.LightOn, 2), (1040.0, PartEventType.LightOff, 2) },
                side.Events().Select(e => (e.ut, e.eventType, e.moduleIndex)));
        }

        // catches: Pathfinder's Spyglass showing lit windows on a replay when only its spotlight was on.
        [Theory]
        [InlineData("WBI.Spyglass", new[] { 3 })]
        [InlineData("mk2LanderCabin.v2", null)]
        public void WindowsBesideASpotlight_AreALampOfTheirOwn_OnTheNamedPartsAlone(string part, int[] numbered)
        {
            Part p = MakeVessel(part, Module<SwitchStub>(Look), Module<ModuleLight>("ModuleLight"), LampModule(Changer)).parts[0];
            Assert.Equal(numbered, ModPartModulePoll.LampNumbers(p)?.ToArray());
            Assert.Equal(1, ModPartLamps.StockLampIndex(p));
            Assert.Equal(0, ModPartLamps.StockModLamp(p));
        }

        // A pod with two lit colour changers lists no lamp: only the airlock and the Spyglass have a row for them.
        [Theory]
        [InlineData(Airlock, true)]
        [InlineData("WBI.Spyglass", true)]
        [InlineData("mk1pod", false)]
        public void TheSnapshot_ListsTheAirlocksTailLamps_AndNoPods(string part, bool listed)
        {
            var node = new ConfigNode("PART");
            node.AddValue("name", part);
            foreach (var (name, key, value) in new[]
                { (Changer, "animState", "False"), (Look, "numModel", "1"), (Changer, "animState", "True") })
            {
                ConfigNode module = node.AddNode("MODULE");
                module.AddValue("name", name);
                module.AddValue(key, value);
            }
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(node);
            Assert.False(b.colorChangerOn);
            Assert.Equal(listed ? new[] { 3 } : null, b.modLamps?.Select(l => l.Key).ToArray());
        }

        // The bumper's lamp is saved as a stock colour changer, and its lights are driven as a mod lamp's.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALampSavedAsTheStockOne_StandsAsSaved(bool lit)
        {
            var lamp = new ModLampGhostInfo { partPersistentId = Pid, lamp = 0, savedLamp = 0, glow = new ModLampGlow() };
            var state = new GhostPlaybackState
            {
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modLamps = new List<ModLampGhostInfo> { lamp } },
            };
            GhostPlaybackLogic.ApplyModLampBaseline(state, Pid, new SnapshotPartBaseline { colorChangerOn = lit });
            GhostPlaybackLogic.UpdateModLamps(state, 60.0, 1f);
            Assert.Equal((lit, lit ? 1f : 0f), (lamp.writtenEnabled, lamp.glow.writtenLevel));
        }

        [Fact]
        public void TheColourChangers_AreCountedWithTheModsOwn()
        {
            var node = new ConfigNode("PART");
            foreach (string name in new[] { Look, Changer, "ModuleLight", Lamp }) node.AddNode("MODULE").AddValue("name", name);
            Assert.Equal(new[] { Changer, Lamp },
                GhostVisualBuilder.CollectColorChangerModuleNodes(node).Select(n => n.GetValue("name")));
        }

        // ------------------------------------------------------------- what the ghost is sent to

        [Fact]
        public void ACover_IsOneGroup_AndAMountListOnePerName()
        {
            ModPoseRow cover = ModPartModuleTable.RowsOf(Toggle)[0].poses[0], mount = ModPartModuleTable.RowsOf(Switch)[0].poses[0];
            List<List<string>> groups = ModPartPoses.GroupNames(cover, "Plaque, Plaque2");
            Assert.Empty(groups[0]);
            Assert.Equal(new[] { "Plaque", "Plaque2" }, groups[1]);
            Assert.Equal(new[] { "None_Left", "Aperture_Left", "Cover_Left" },
                ModPartPoses.GroupNames(mount, "None_Left, Aperture_Left, Cover_Left").Select(g => Assert.Single(g)));
        }

        [Fact]
        public void AChoice_ChangesAtOnce_AndARestartedReplayGoesBackToTheSnapshots()
        {
            var cover = new ModPoseGhostInfo { partPersistentId = Pid, groups = new List<Transform>[2], defaultTarget = 1f };
            GhostPlaybackState state = StateWith(cover);
            // A snapshot without the module keeps the part's own default.
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, new SnapshotPartBaseline());
            Assert.Equal(1.0, cover.writtenValue);
            GhostPlaybackLogic.ApplyModPoseEvent(state, Set(100.0, 0f), 50.0);
            Assert.Equal(0.0, GhostPlaybackLogic.ModPoseValueAt(cover, 100.0));
            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.Equal(1.0, GhostPlaybackLogic.ModPoseValueAt(cover, 60.0));
        }

        [Fact]
        public void ALabel_TakesItsPlaceFromTheModulesOfItsGroup()
        {
            ConfigNode config = ConfigNode.Parse(@"
MODULE { name = ModuleKerbetrotterTextureShift
 setupGroup = Resources
 transformNames = Plaque, Plaque2
 textureName = _MainTex
 SETUP { ID = LFO
 Offset = 0.0713,0
 }
 SETUP { ID = XEN
 Offset = 0.421, -0.215
 }
}
MODULE { name = ModuleKerbetrotterTextureShift
 setupGroup = Other
 transformNames = Elsewhere
 textureName = _MainTex
}");
            ModPoseLabelRule rule = Assert.Single(ModPartPoses.LabelRules(config, "Resources"));
            Assert.Equal(new[] { "Plaque", "Plaque2" }, rule.names);
            var label = new ModPoseLabel { property = rule.property, offsets = rule.offsets };
            Assert.Equal(new Vector2(0.421f, -0.215f), label.OffsetOf(ModPoseRow.TextCode("XEN")));
            Assert.Equal(new Vector2(0.0713f, 0f), label.OffsetOf(ModPoseRow.TextCode("LFO")));
            // Contents the module does not list: the texture as it is.
            Assert.Equal(new Vector2(0f, 0f), label.OffsetOf(ModPoseRow.TextCode("ORE")));
            Assert.Empty(ModPartPoses.LabelRules(null, "Resources"));
        }

        private static ModPoseGhostInfo DockingPort(bool folded) => new ModPoseGhostInfo
        {
            partPersistentId = Pid, heldClip = new ModClipGhostInfo(), foldedValue = 0.2f, startsFolded = folded,
            defaultTarget = 0.2f, unitsPerSecond = 0.5,
        };

        private static SnapshotPartBaseline SavedHeight(float height) => new SnapshotPartBaseline
        {
            modPoseTargets = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(0, height) },
        };

        [Fact]
        public void AFoldedPort_StandsAtItsDefault_AndGoesToItsHeightOnceItIsOut()
        {
            ModPoseGhostInfo port = DockingPort(folded: true);
            GhostPlaybackState state = StateWith(port);
            state.deployableInfos = new Dictionary<uint, DeployableGhostInfo>
            {
                { Pid, new DeployableGhostInfo { clipLengthSeconds = 1.2f } },
            };
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, SavedHeight(0.7f));
            Assert.Equal(0.2, GhostPlaybackLogic.ModPoseValueAt(port, 90.0), 6);
            for (int walk = 0; walk < 2; walk++)
            {
                GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(100.0, PartEventType.DeployableExtended, 0f), 50.0);
                Assert.Equal(0.2, GhostPlaybackLogic.ModPoseValueAt(port, 101.0), 6);
                Assert.Equal(0.45, GhostPlaybackLogic.ModPoseValueAt(port, 101.7), 5);
                Assert.Equal(0.7, GhostPlaybackLogic.ModPoseValueAt(port, 110.0), 6);
                // Folded again it keeps its height; taken out again it ends at the default, as the module does.
                GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(120.0, PartEventType.DeployableRetracted, 0f), 50.0);
                Assert.Equal(0.7, GhostPlaybackLogic.ModPoseValueAt(port, 130.0), 6);
                GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(140.0, PartEventType.DeployableExtended, 0f), 50.0);
                Assert.Equal(0.7, GhostPlaybackLogic.ModPoseValueAt(port, 140.5), 5);
                Assert.Equal(0.2, GhostPlaybackLogic.ModPoseValueAt(port, 150.0), 6);
                GhostPlaybackLogic.ApplyModPoseEvent(state, Set(160.0, 0.5f), 50.0);
                Assert.Equal(0.5, GhostPlaybackLogic.ModPoseValueAt(port, 170.0), 6);
                GhostPlaybackLogic.RestartModPartMotion(state);
                Assert.Equal(0.2, GhostPlaybackLogic.ModPoseValueAt(port, 90.0), 6);
            }
        }

        [Fact]
        public void AnOpenPort_StandsAtItsSavedHeight_AndMovesToARecordedOne()
        {
            ModPoseGhostInfo port = DockingPort(folded: false);
            GhostPlaybackState state = StateWith(port);
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, SavedHeight(-1f));
            Assert.Equal(0.2, GhostPlaybackLogic.ModPoseValueAt(port, 90.0), 6);
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, SavedHeight(0.6f));
            Assert.Equal(0.6, GhostPlaybackLogic.ModPoseValueAt(port, 90.0), 6);
            // A state seed of a port that is out already moves nothing.
            GhostPlaybackLogic.ApplyDeployLinkedMods(state, Evt(50.0, PartEventType.DeployableExtended, 0f), 50.0);
            Assert.Equal(0.6, GhostPlaybackLogic.ModPoseValueAt(port, 90.0), 6);
            GhostPlaybackLogic.ApplyModPoseEvent(state, Set(100.0, 0.1f), 50.0);
            Assert.Equal(0.35, GhostPlaybackLogic.ModPoseValueAt(port, 100.5), 5);
            Assert.Equal(0.1, GhostPlaybackLogic.ModPoseValueAt(port, 102.0), 6);
        }

        [Fact]
        public void AStartSeedOnAFoldedPort_WaitsForItToComeOut()
        {
            ModPoseGhostInfo port = DockingPort(folded: true);
            GhostPlaybackState state = StateWith(port);
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, SavedHeight(0.7f));
            GhostPlaybackLogic.ApplyModPoseEvent(state, Set(50.0, 0.7f), 50.0);
            Assert.Equal(0.2, GhostPlaybackLogic.ModPoseValueAt(port, 60.0), 6);
        }

        [Theory]
        [InlineData("1", false)]
        [InlineData("0", true)]
        [InlineData("0.4", true)]
        [InlineData(null, true)]
        public void ThePortIsFolded_UnlessItsClipIsAllOut(string animTime, bool folded)
        {
            ConfigNode part = PartNode(("ModuleAnimateGeneric", "animTime", animTime ?? "x"));
            Assert.Equal(folded, ModPartPoses.IsDeployFolded(part));
            Assert.False(ModPartPoses.IsDeployFolded(PartNode(("ModuleCommand", "x", "y"))));
        }

        // ------------------------------------------------------------- rotors

        [Fact]
        public void ARotor_TurnsWithTheRunningEnginesPower_AndRunsDown()
        {
            var spin = new ModSpinGhostInfo
            {
                partPersistentId = Pid, followsEngine = true, propeller = new PropellerGhostInfo
                {
                    motion = new PropellerMotion { bladeRate = 36000f, response = 1f, followsPower = true, idleShare = 0.03f },
                },
            };
            var state = new GhostPlaybackState
            {
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modSpins = new List<ModSpinGhostInfo> { spin } },
            };
            double Share(double ut)
            {
                spin.propeller.motion.At(ut, out double share, out _, out _, out bool disc);
                Assert.False(disc);
                return share;
            }
            void Play(double ut, PartEventType type, float value, int engine)
                => GhostPlaybackLogic.ApplyEngineLinkedMods(state, Evt(ut, type, value, engine), 50.0);

            Play(100.0, PartEventType.EngineIgnited, 0.5f, 1);
            Assert.Equal(0.0, Share(100.0), 6);
            Assert.Equal(0.515 * (1.0 - Math.Exp(-1.0)), Share(101.0), 4);
            Assert.Equal(0.515, Share(130.0), 4);
            Play(130.0, PartEventType.EngineThrottle, 1f, 1);
            Assert.Equal(1.0, Share(160.0), 4);
            // The mode switch: the second engine starts and the first stops, in either order.
            Play(160.0, PartEventType.EngineIgnited, 1f, 2);
            Play(160.0, PartEventType.EngineShutdown, 0f, 1);
            Assert.Equal(1.0, Share(190.0), 4);
            Play(190.0, PartEventType.EngineShutdown, 0f, 2);
            Assert.Equal(Math.Exp(-1.0), Share(191.0), 4);
            Assert.False(spin.spinning);
            GhostPlaybackLogic.ResetModPartMotion(state);
            Assert.Equal(0.0, Share(300.0));
        }

        [Fact]
        public void ARotorRunningFromTheStart_IsAtSpeedAtOnce()
        {
            var motion = new PropellerMotion { bladeRate = 360f, response = 2f, followsPower = true };
            motion.SetShare(motion.ShareAtPower(0.25), 50.0, ramped: false);
            motion.At(54.0, out double share, out double angle, out _, out _);
            Assert.Equal(0.25, share, 6);
            // Counted from UT 0, so two pieces of one flight agree: 54 s at 90 degrees a second.
            Assert.Equal(4860.0 % 360.0, angle, 3);
        }

        // ------------------------------------------------------------- never shown in flight

        [Fact]
        public void TheEditorsArrow_AndHiddenLabels_AreLeftOut()
        {
            ConfigNode config = PartNode(
                (GhostMeshSwitches.KerbetrotterEditorMesh, "transformNames", "Pointer"),
                (GhostMeshSwitches.KerbetrotterMeshHide, "transformNames", "Plaque, Plaque2"));
            config.GetNodes("MODULE")[0].AddValue("availableInFlight", "false");
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(config, null);
            var gone = new List<string>();
            foreach (MeshSwitchRule rule in plan.Meshes)
            {
                rule.Split(_ => true, out List<string> hidden, out List<string> shown);
                Assert.Empty(shown);
                Assert.True(rule.EveryMatch);
                gone.AddRange(hidden);
            }
            Assert.Equal(new[] { "Pointer", "Plaque", "Plaque2" }, gone);
        }
    }
}
