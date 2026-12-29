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
    /// The modules of the station and surface part packs (todo STATION-PACKS): Planetside Exploration
    /// Technologies' wind turbine and Universal Storage 2's animation modules as rows of
    /// <see cref="ModPartModuleTable"/>, and the shapes, details and mounts <see cref="GhostMeshSwitches"/>
    /// shows. The mesh half needs the mods and is in the in-game StationParts cells.
    /// </summary>
    [Collection("Sequential")]
    public class StationPackModuleTests : IDisposable
    {
        private const string Turbine = ModPartModuleTable.WindTurbineModuleName;
        private readonly Planetarium previousPlanetarium;

        public StationPackModuleTests()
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

        /// <summary>"key=value" pairs apart by '|', then the child nodes.</summary>
        private static ConfigNode Node(string name, string values, params ConfigNode[] children)
        {
            var node = new ConfigNode(name);
            foreach (string pair in values.Split('|'))
            {
                int at = pair.IndexOf('=');
                if (at > 0) node.AddValue(pair.Substring(0, at), pair.Substring(at + 1));
            }
            foreach (ConfigNode child in children) node.AddNode(child);
            return node;
        }

        private static ConfigNode Part(params ConfigNode[] modules) => Node("PART", "name=p", modules);

        private static ModPartModuleRow Row(string module) => Assert.Single(ModPartModuleTable.RowsOf(module));

        private static ModPartStateRead Saved(string module, string values)
            => Row(module).ReadSaved(Node("MODULE", "name=" + module + "|" + values));

        // ------------------------------------------------------------- the rows

        [Theory]
        [InlineData(Turbine, "deployState=EXTENDED", "On")]
        [InlineData(Turbine, "deployState=RETRACTED", "Off")]
        [InlineData(Turbine, "deployState=EXTENDING", "NoOpinion")]
        [InlineData("USAnimateGeneric", "primaryDeployed=True|secondaryDeployed=False", "On")]
        [InlineData("USAnimateGeneric", "primaryDeployed=False|secondaryDeployed=True", "Off")]
        [InlineData("USSimpleScience", "IsDeployed=True", "On")]
        [InlineData("USAdvancedScience", "IsDeployed=False", "Off")]
        [InlineData("USDecouple", "isDecoupled=True", "On")]
        public void TheSavedModule_SaysWhereItStands(string module, string values, string state)
            => Assert.Equal(state, Saved(module, values).ToString());

        // Without one the picture sweeps leave the module out.
        [Theory]
        [InlineData(Turbine, "ExtendEvent")]
        [InlineData("USAnimateGeneric", "toggleEventPrimary")]
        [InlineData("USSimpleScience", "ToggleEvent")]
        [InlineData("USAdvancedScience", "ToggleEvent")]
        [InlineData("USDecouple", "Decouple")]
        public void TheSweepsPressTheModulesOwnButton(string module, string button)
            => Assert.Equal(button, Row(module).pressEvent);

        // A recorded clip event names its clip by the slot, so a clip keeps the place it has here.
        [Theory]
        [InlineData("USAnimateGeneric", 0, "secondaryAnimationName", null)]
        [InlineData("USAdvancedScience", 0, "sampleAnimationName", "1")]
        [InlineData("USAdvancedScience", 1, "sampleAnimationName", "2")]
        public void AClipKeepsItsSlot(string module, int slot, string field, string suffix)
        {
            ModClipRow clip = Row(module).clips[slot];
            Assert.Equal((field, suffix, ModClipKind.Held), (clip.clipField, clip.clipSuffix, clip.kind));
        }

        [Fact]
        public void EveryTurbine_HasARotor()
        {
            string[] parts =
            {
                "Giant", "HighDensity", "MedDensity", "LowDensity", "HelicalLarge1", "HelicalLarge2", "HelicalSmall", "HelicalTiny",
            };
            foreach (string part in parts)
            {
                Assert.True(ModPartModuleTable.TryGetSpinPart(
                    "Benjee10.MMSEV.baseTurbine" + part, out ModSpinBodyRow[] bodies), part);
                Assert.Equal("pivot", Assert.Single(bodies).transformName);
            }
        }

        [Theory]
        [InlineData("BROKEN", true)]
        [InlineData("EXTENDED", false)]
        [InlineData(null, null)]
        public void ATurbineIsBrokenByItsState(string raw, bool? broken) => Assert.Equal(broken, Row(Turbine).ReadsBroken(raw));

        [Fact]
        public void ARowWithAFlag_IsBrokenByTheFlag()
        {
            var row = new ModPartModuleRow { brokenField = "x" };
            Assert.True(row.ReadsBroken("True"));
            Assert.False(row.ReadsBroken("False"));
            Assert.Null(row.ReadsBroken("BROKEN"));
        }

        [Theory]
        [InlineData("True", true)]
        [InlineData("False", false)]
        [InlineData("0.005", false)]
        [InlineData("0.4", true)]
        [InlineData("x", null)]
        [InlineData(null, null)]
        public void ARotorTurnsByItsFlagOrItsSpeed(string raw, bool? turning)
            => Assert.Equal(turning, ModPartModuleRow.ReadsTurning(raw));

        [Theory]
        [InlineData("1", 0f, 1f)]
        [InlineData("1", 1f, 0f)]
        [InlineData("2", 1f, 1f)]
        [InlineData("0", 1f, 0f)]
        [InlineData("2", 0f, 1f)]
        public void EachSampleHasItsOwnStep(string number, float start, float level)
            => Assert.Equal(level, ModPartModulePoll.ResolveClipLevel(number, false, 1f, start));

        [Theory]
        [InlineData("True", "40", 0.4f)]
        [InlineData("True", null, 1f)]
        [InlineData("False", "40", 0f)]
        public void ASecondClipOpensToThePartsLimit(string flag, string percent, float level)
            => Assert.Equal(level, ModPartModulePoll.ResolveClipLevel(
                flag, true, 1f, 0f, ModPartModulePoll.ResolvePercent(percent)).Value, 0.0001f);

        [Theory]
        [InlineData("100", 1f)]
        [InlineData("250", 1f)]
        [InlineData("-5", 0f)]
        [InlineData("x", 1f)]
        [InlineData("NaN", 1f)]
        public void AnUnreadableLimit_IsTheWholeClip(string percent, float share)
            => Assert.Equal(share, ModPartModulePoll.ResolvePercent(percent));

        // ------------------------------------------------------------- the snapshot

        [Theory]
        [InlineData("EXTENDED", true, false)]
        [InlineData("RETRACTED", false, false)]
        [InlineData("BROKEN", null, true)]
        public void ASavedTurbine_IsReadByItsOwnRow_NotAsAStockPanel(string state, bool? deployed, bool broken)
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                Part(Node("MODULE", $"name={Turbine}|deployState={state}|isActive=True")));
            Assert.Null(b.deployableExtended);
            Assert.Equal(deployed, b.animateGenericDeployed);
            Assert.Equal(broken, b.deployableBroken);
        }

        [Fact]
        public void SavedSamples_AreCountedPerClip()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(
                Part(Node("MODULE", "name=USAdvancedScience|IsDeployed=True|experimentsNumber=1")));
            Assert.True(b.animateGenericDeployed);
            Assert.Equal(new[] { new KeyValuePair<int, float>(0, 1f), new KeyValuePair<int, float>(1, 0f) }, b.modClipNumbers);
        }

        [Theory]
        [InlineData("EXTENDED", "(0, 0.707106769, 0, 0.707106769)", true)]
        [InlineData("BROKEN", "(0, 0.707106769, 0, 0.707106769)", true)]
        [InlineData("RETRACTED", "(0, 0.707106769, 0, 0.707106769)", false)]
        [InlineData("EXTENDED", "(0, 0, 0, 1)", false)]
        [InlineData("EXTENDED", "(0, 0, 0, 0)", false)]
        [InlineData("EXTENDED", "(0, 0, 1)", false)]
        [InlineData("EXTENDED", null, false)]
        public void AnUnfoldedTurbine_KeepsItsHeading(string state, string rotation, bool turned)
        {
            string saved = $"name={Turbine}|deployState={state}" + (rotation == null ? "" : "|savedRotation=" + rotation);
            Assert.Equal(turned, GhostVisualBuilder.TryReadTurbineHeading(Node("MODULE", saved), out float[] q));
            Assert.Equal(turned ? 0.707106769f : (float?)null, q?[1]);
        }

        // ------------------------------------------------------------- the recorders

        [Theory]
        [InlineData(1f, 0.25f, false, 0.5f)]  // the small cover of a pair is half way when the big one is a quarter there
        [InlineData(1f, 0.75f, false, 1f)]    // and then waits
        [InlineData(1f, 0.75f, true, 0.5f)]   // on the way back it starts with the big one too
        [InlineData(1f, 0.25f, true, 0f)]
        [InlineData(2f, 0.25f, false, 0.25f)]
        public void AShorterAnimation_RunsAtItsOwnPace(float seconds, float fraction, bool retracting, float expected)
            => Assert.Equal(expected, GhostPlaybackLogic.ClipFraction(
                GhostPlaybackLogic.SpanInMotion(seconds, 2f), fraction, retracting), 0.00001f);

        internal sealed class StationStub : PartModule
        {
            public string deployState;
            public float turbineSpeed;
            public bool primaryDeployed;
            public bool secondaryDeployed;
            public string secondaryAnimationName;
            public float secondaryDeployLimit;
            public bool IsDeployed;
            public string sampleAnimationName;
            public int experimentsNumber;
            public bool isDecoupled;
            public bool animationComplete;
            public bool hasPlayed;
        }

        private static Side SideOf(Vessel v, bool background) => background ? BackgroundSide(v) : ActiveSide(v);

        private static IEnumerable<(PartEventType, double, int, float)> Events(Side side)
            => side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex, e.value));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATurbine_Unfolds_Turns_AndBreaks(bool background)
        {
            var turbine = Module<StationStub>(Turbine);
            turbine.deployState = "RETRACTED";
            Side side = SideOf(MakeVessel("Benjee10.MMSEV.baseTurbineGiant", turbine), background);
            side.Poll(1010.0);
            turbine.deployState = "EXTENDING";
            side.Poll(1015.0);
            turbine.deployState = "EXTENDED";
            side.Poll(1020.0);
            turbine.turbineSpeed = 0.6f;
            side.Poll(1030.0);
            turbine.turbineSpeed = 0.003f;
            side.Poll(1040.0);
            turbine.deployState = "BROKEN";
            side.Poll(1050.0);
            side.Poll(1060.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0), (PartEventType.ModuleSpinStarted, 1030.0),
                (PartEventType.ModuleSpinStopped, 1040.0), (PartEventType.DeployableBroken, 1050.0),
            }, Events(side).Select(e => (e.Item1, e.Item2)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABay_RecordsBothItsClips_TheSecondToItsLimit(bool background)
        {
            var bay = Module<StationStub>("USAnimateGeneric");
            bay.secondaryAnimationName = "Arm";
            bay.secondaryDeployLimit = 50f;
            Side side = SideOf(MakeVessel("USShroud", bay), background);
            side.Poll(1010.0);
            bay.primaryDeployed = true;
            side.Poll(1020.0);
            bay.secondaryDeployed = true;
            side.Poll(1030.0);
            bay.secondaryDeployed = false;
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0, 0, 0f), (PartEventType.ModuleClipPlayed, 1030.0, 0, 0.5f),
                (PartEventType.ModuleClipPlayed, 1040.0, 0, 0f),
            }, Events(side));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnExperiment_TakesItsSamplesOneByOne(bool background)
        {
            var goo = Module<StationStub>("USAdvancedScience");
            goo.sampleAnimationName = "Sample";
            Side side = SideOf(MakeVessel("USGooBayWedge", goo), background);
            side.Poll(1010.0);
            goo.IsDeployed = true;
            side.Poll(1020.0);
            goo.experimentsNumber = 1;
            side.Poll(1030.0);
            goo.experimentsNumber = 2;
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0, 0, 0f), (PartEventType.ModuleClipPlayed, 1030.0, 0, 1f),
                (PartEventType.ModuleClipPlayed, 1040.0, 1, 1f),
            }, Events(side));
        }

        [Theory]
        [InlineData("USDecouple")]
        [InlineData("BDAnimatedDec")]
        [InlineData("BDAnimDecAnchor")]
        [InlineData("ModuleAnimatedDecoupler")]
        [InlineData("ModuleAnimatedAnchoredDecoupler")]
        [InlineData("ModuleStagedAnimation")]
        public void ADecoupler_IsOutFromTheMomentItsClipRuns_ForGood(string module)
        {
            bool playing = false;
            var entry = new ModPartModuleEntry
            {
                row = Row(module), module = Module<StationStub>(module), deployClipPlaying = () => playing,
            };
            entry.state = ModPartMember.Resolve(entry.module, entry.row.stateField);
            Assert.Equal(ModPartStateRead.Off, entry.ReadState());
            playing = true;
            Assert.Equal(ModPartStateRead.On, entry.ReadState());
            // The clip is over before the flag is set.
            playing = false;
            Assert.Equal(ModPartStateRead.On, entry.ReadState());
            // The staging makes the recorder read the vessel's modules again.
            ModPartModuleEntry Again(PartModule of) => new ModPartModuleEntry
            {
                row = entry.row, module = of, deployClipPlaying = () => false,
                state = ModPartMember.Resolve(of, entry.row.stateField),
            };
            Assert.Equal(ModPartStateRead.On, Again(entry.module).ReadState());
            // The same part loaded again stands at rest, as its model does.
            Assert.Equal(ModPartStateRead.Off, Again(Module<StationStub>(module)).ReadState());
        }

        // ------------------------------------------------------------- what a part shows

        private static string Shows(GhostSwitchPlan plan, string model)
        {
            var onModel = new HashSet<string>(model.Split(','));
            var on = new SortedSet<string>(onModel);
            foreach (MeshSwitchRule rule in plan.Meshes)
            {
                rule.Split(onModel.Contains, out List<string> hidden, out List<string> shown);
                on.ExceptWith(hidden);
                on.UnionWith(shown);
            }
            return string.Join(",", on);
        }

        [Theory]
        [InlineData("0", "a1,a2")]
        [InlineData("1", "b")]
        // The mod leaves the model as it is when the choice is past the last shape.
        [InlineData("2", "a1,a2,b")]
        [InlineData(null, "a1,a2")]
        public void AUniversalStorageShape_IsTheSavedOne(string selection, string expected)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=USMeshSwitch|SwitchID=0|MeshTransforms=a1, a2;b")),
                selection == null ? null : Part(Node("MODULE", "name=USMeshSwitch|CurrentSelection=" + selection)));
            Assert.Equal(expected, Shows(plan, "a1,a2,b"));
        }

        [Theory]
        [InlineData("", "IsActive=True", "Solar,x")]
        [InlineData("", "IsActive=False", "x")]
        [InlineData("", "", "x")]
        [InlineData("|SolarPanelsLocked=True", "IsActive=False", "Solar,x")]
        public void SolarCells_ShowWhenFitted(string config, string saved, string expected)
            => Assert.Equal(expected, Shows(GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=USSolarSwitch|solarMeshTransformName=Solar" + config)),
                Part(Node("MODULE", "name=USSolarSwitch|" + saved))), "Solar,x"));

        [Theory]
        [InlineData("True", "bottom, -1|top, 2", true)]
        [InlineData("True", "bottom, 3", false)]
        [InlineData("False", "bottom, 3", true)]
        // A part without the node shows its details.
        [InlineData("True", "top, 2", false)]
        [InlineData("True", "bottom, 3, mesh", false)]
        // Of several nodes the last one named decides.
        [InlineData("True", "other, 3|bottom, -1", true)]
        [InlineData("True", "other, -1|bottom, 3", false)]
        public void Details_ShowWhileSomethingHangsBelow(string active, string nodes, bool hidden)
        {
            ConfigNode saved = Part(Node("MODULE", "name=USModuleGreeble|IsActive=" + active));
            foreach (string node in nodes.Split('|')) saved.AddValue("attN", node);
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=USModuleGreeble|GreebleTransform=Greebles|BottomNodeName=other;bottom")), saved);
            Assert.True(Assert.Single(plan.Meshes).EveryMatch);
            Assert.Equal(hidden ? "x" : "Greebles,x", Shows(plan, "Greebles,x"));
        }

        [Theory]
        [InlineData("BottomNodeName=attach", "attach")]
        [InlineData("BottomNodeName=bottom; bottom2|CheckBottomNode=True", "bottom")]
        [InlineData("BottomNodeName=attach|CheckBottomNode=False", null)]
        [InlineData("BottomNodeName=attach|IsActive=False", null)]
        [InlineData("GreebleTransform=Greebles", null)]
        public void TheNodeDetailsWaitFor(string values, string node)
            => Assert.Equal(node, GhostMeshSwitches.CheckedBottomNode(Node("MODULE", "name=USModuleGreeble|" + values)));

        [Theory]
        [InlineData("greeblesActive=False", "x")]
        [InlineData("greeblesActive=True", "Greebles,x")]
        [InlineData("", "Greebles,x")]
        public void AnExperimentsDetails_FollowTheirSwitch(string saved, string expected)
            => Assert.Equal(expected, Shows(GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=USAdvancedScience|greebleTransform=Greebles")),
                Part(Node("MODULE", "name=USAdvancedScience|" + saved))), "Greebles,x"));

        [Fact]
        public void ARollOutMount_ShowsOnlyWithTheArrayStoredInItsOwnModule()
        {
            ConfigNode Slot(string mount) => Node("MODULE", "name=ModuleHabTechSolarPanel",
                Node("UPGRADES", "upgradeName=solarPanel|transform=" + mount));
            ConfigNode Stored(string part) => Node("MODULE", "name=ModuleHabTechSolarPanel",
                Node("STOREDPARTS", "", Node("STOREDPART", "slotIndex=0|partName=" + part)));
            ConfigNode ConfigOf(string name) => name == "ht2.iROSA"
                ? Part(Node("MODULE", "name=ModuleHabTechItem|upgradeName=solarPanel")) : Part();
            ConfigNode truss = Part(Slot("mountA"), Slot("mountB"));

            Assert.Equal("x", Shows(GhostMeshSwitches.Resolve(truss, Part(), ConfigOf), "mountA,mountB,x"));
            Assert.Equal("mountB,x", Shows(GhostMeshSwitches.Resolve(
                truss, Part(Stored("evaRepairKit"), Stored("ht2.iROSA")), ConfigOf), "mountA,mountB,x"));
            // No part list to ask: the mounts stay away.
            Assert.Equal("x", Shows(GhostMeshSwitches.Resolve(truss, Part(Stored("ht2.iROSA"))), "mountA,mountB,x"));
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
                // The recorder leaves out a second module of one clip.
                Mod(4, "ModuleDeployableRadiator", "solarA_deploy"),
            });
            PartParityStateEnumeration r = PartParityStateRules.Enumerate(
                part, new PartParityCaseKey { Part = part.Name, Source = "HabTech2", Skin = "default" });
            Assert.Equal(new[] { ("deployed-m0", 0), ("deployed-m1", 1), ("deployed-m3", 3) },
                r.Cases.Where(c => c.StateOption.Family == "deployable").Select(c => (c.State, c.StateOption.ModuleIndex)));
            Assert.Equal(new[] { 2, 4 }, r.Exclusions.Where(e => e.Reason == "no-pose").Select(e => e.ModuleIndex));
        }
    }
}
