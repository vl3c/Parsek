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
    /// The modules of the part packs (todo PART-PACK-SUPPORT): Bluedog's, Tundra's and Firespitter's rows of
    /// <see cref="ModPartModuleTable"/>, the mesh and texture switches, the propellers, the adjustable
    /// fairings, the filling tanks and B9's MODULE rules. The mesh half needs the mods and is in the
    /// in-game PartPacks cells and the part parity lanes.
    /// </summary>
    [Collection("Sequential")]
    public class PartPackModuleTests : IDisposable
    {
        private const uint Pid = 100000u;
        private readonly Planetarium previousPlanetarium;

        public PartPackModuleTests()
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

        // ---------------------------------------------- parts with several animation modules

        private const string Science = "DMModuleScienceAnimateGeneric";

        private static int[] Owners(string[] names, string[] clips, bool stockPoses = false)
            => Enumerable.Range(0, names.Length).Where(i => ModPartModuleTable.TryGetOwningRow(
                names, i, ModPartStateFamily.Deploy, stockPoses, out _, clips)).ToArray();

        [Fact]
        public void ScienceModulesOfOneClip_HaveOneOwner_AndEachOtherClipItsOwn()
        {
            string[] names = { "ModuleCommand", Science, Science, Science };
            Assert.Equal(new[] { 1 }, Owners(names, new[] { null, "deploy", "deploy", "deploy" }));
            // bluedog_Viking_Orbiter_scanPlatform: a scan that turns once and a camera that opens.
            Assert.Equal(new[] { 1, 2 }, Owners(names, new[] { null, "spin", "deploy", "deploy" }));
            Assert.Equal(new[] { 1, 2 }, Owners(names, new[] { null, "spin", "deploy", "spin" }));
            // A saved part names no clips.
            Assert.Equal(new[] { 1 }, Owners(names, null));
            Assert.Empty(Owners(names, new[] { null, "spin", "deploy", "deploy" }, stockPoses: true));
        }

        [Fact]
        public void AModule_PlaysItsDeployClip_ItsSecondClip_AndItsOtherClips_Only()
        {
            var entry = new ModPartModuleEntry
            {
                deployClip = "launch", secondClip = "door",
                clips = new List<ModPartClipEntry> { new ModPartClipEntry { clipName = "sample" } },
            };
            Assert.True(entry.Plays("launch") && entry.Plays("door") && entry.Plays("sample"));
            // TE_Ghidorah_Erector: the stock lean keeps its own events.
            Assert.False(entry.Plays("lean") || entry.Plays(null) || entry.Plays(""));
            Assert.False(new ModPartModuleEntry().Plays(null));
        }

        [Fact]
        public void ASavedTracker_OrBay_ThatMovesNothing_LeavesThePoseToTheModsModule()
        {
            ConfigNode camera = Part(Node("MODULE", $"name={Science}|IsDeployed=False"),
                Node("MODULE", "name=ModuleDeployablePart|deployState=EXTENDED"));
            SnapshotPartBaseline stock = GhostVisualBuilder.TryParseSnapshotPartBaseline(camera);
            Assert.Equal(true, stock.deployableExtended);
            Assert.Null(stock.animateGenericDeployed);
            SnapshotPartBaseline mod = GhostVisualBuilder.TryParseSnapshotPartBaseline(camera, modPosesInStockPlace: true);
            Assert.Null(mod.deployableExtended);
            Assert.Equal(false, mod.animateGenericDeployed);

            // bluedog_Saturn_S4B_SLA: the bay names the petals' decoupler.
            ConfigNode petals = Part(Node("MODULE", "name=ModuleBdbDecouplerAnimation|animPosition=1"),
                Node("MODULE", "name=ModuleCargoBay"));
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(petals, 0f, 0)?.animateGenericDeployed);
            Assert.Equal(true, GhostVisualBuilder.TryParseSnapshotPartBaseline(
                petals, 0f, 0, modPosesInStockPlace: true).animateGenericDeployed);
        }

        private static IEnumerable<(PartEventType, double, int)> Indexed(Side side)
            => side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex));

        [Theory]
        [InlineData(false, "lean", 2)]
        [InlineData(true, "lean", 2)]
        [InlineData(false, "launch", 1)]
        [InlineData(true, "launch", 1)]
        public void AStockAnimation_BesideAModsModule_IsRecordedUnlessTheyPlayOneClip(
            bool background, string stockClip, int events)
        {
            var stock = Module<ModuleAnimateGeneric>("ModuleAnimateGeneric");
            stock.animationName = stockClip;
            var mod = Module<PackStub>("ModuleBdbDecouplerAnimation");
            mod.animationName = "launch";
            Vessel v = MakeVessel("TE.Ghidorah.Erector", stock, mod);
            Side side = background ? BackgroundSide(v, "CheckAnimateGenericState", "CheckModPartModuleState")
                : ActiveSide(v, "CheckAnimateGenericState", "CheckModPartModuleState");
            side.Poll(1010.0);
            stock.animTime = 1f;
            side.Poll(1020.0);
            mod.animPosition = 1f;
            side.Poll(1030.0);
            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1020.0, 0), (PartEventType.DeployableExtended, 1030.0, 1) }
                .Skip(2 - events), Indexed(side));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABayThatNamesTheModsModule_LeavesItRecorded(bool background)
        {
            var petals = Module<PackStub>("ModuleBdbDecouplerAnimation");
            var bay = Module<ModuleCargoBay>("ModuleCargoBay");
            bay.DeployModuleIndex = 0;
            Vessel v = MakeVessel("bluedog.Saturn.S4B.SLA", petals, bay);
            Assert.True(ModPartModulePoll.PosesInStockPlace(v.parts[0]));
            Side side = SideOf(v, background);
            side.Poll(1010.0);
            petals.animPosition = 1f;
            side.Poll(1020.0);
            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1020.0, 0) }, Indexed(side));

            // A bay that opens through a stock animation keeps the part.
            var door = Module<ModuleAnimateGeneric>("ModuleAnimateGeneric");
            door.animationName = "door";
            v = MakeVessel("bluedog.bay", door, bay, petals);
            Assert.False(ModPartModulePoll.PosesInStockPlace(v.parts[0]));
            Assert.Null(ModPartModulePoll.Cache(v, "Recorder"));
        }

        [Theory]
        [InlineData(false, "dummy", true)]
        [InlineData(true, "dummy_animation", true)]
        [InlineData(false, "", true)]
        [InlineData(false, "solar", false)]
        [InlineData(true, "solar", false)]
        public void ATrackingMount_LeavesTheModsModuleRecorded_AndAPanelWithAClipDoesNot(
            bool background, string stockClip, bool recorded)
        {
            var camera = Module<PackStub>(Science);
            var mount = Module<ModuleDeployableSolarPanel>("ModuleDeployableSolarPanel");
            mount.animationName = stockClip;
            mount.deployState = ModuleDeployablePart.DeployState.EXTENDED;
            Vessel v = MakeVessel("bluedog.Mariner3.TV.Camera", camera, mount);
            Side side = background ? BackgroundSide(v, "CheckDeployableState", "CheckModPartModuleState")
                : ActiveSide(v, "CheckDeployableState", "CheckModPartModuleState");
            side.Poll(1010.0);
            camera.IsDeployed = true;
            side.Poll(1020.0);
            // The mount's own state is recorded only where it moves something.
            Assert.Equal(new[] { (PartEventType.DeployableExtended, recorded ? 1020.0 : 1010.0, 0) }, Indexed(side));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoExperimentsOfOnePart_EachRecordTheirOwnClip(bool background)
        {
            // bluedog_X15_WingtipPod.
            var a = Module<PackStub>(Science);
            var b = Module<PackStub>(Science);
            a.animationName = "experimentA";
            b.animationName = "experimentB";
            Side side = SideOf(MakeVessel("bluedog.X15.WingtipPod", a, b), background);
            side.Poll(1010.0);
            b.IsDeployed = true;
            side.Poll(1020.0);
            a.IsDeployed = true;
            side.Poll(1030.0);
            b.IsDeployed = false;
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0, 1), (PartEventType.DeployableExtended, 1030.0, 0),
                (PartEventType.DeployableRetracted, 1040.0, 1),
            }, Indexed(side));
        }

        // ------------------------------------------------------------- the rows

        private static ModPartStateRead Saved(string module, string values)
            => ModPartModuleTable.RowsOf(module)[0].ReadSaved(Node("MODULE", "name=" + module + "|" + values));

        [Theory]
        [InlineData("ModuleBdbDecouplerAnimation", "animPosition=0", "Off")]
        [InlineData("ModuleBdbDecouplerAnimation", "animPosition=0.25", "On")]
        [InlineData("ModuleBdbDecouplerAnimation", "animPosition=x", "NoOpinion")]
        [InlineData("ModuleBdbDecouplerAnimation", "animPosition=NaN", "NoOpinion")]
        [InlineData("ModuleBdbDecouplerAnimation", "", "Unreadable")]
        [InlineData("ModuleBdbMercuryLandingBag", "animPosition=1", "On")]
        [InlineData("ModuleBdbAnimatedEngine", "deployed=True", "On")]
        [InlineData("ModuleTundraDecoupler", "deployState=EXTENDING", "On")]
        [InlineData("ModuleTundraDecoupler", "deployState=EXTENDED", "On")]
        [InlineData("ModuleTundraAnchoredDecoupler", "deployState=RETRACTED", "Off")]
        [InlineData("FSwheel", "deploymentState=Deploying", "On")]
        [InlineData("FSwheel", "deploymentState=Retracting", "Off")]
        [InlineData("FSanimateGeneric", "reverseAnimation=True", "On")]
        [InlineData("FSengine", "EngineIgnited=True|flameout=False", "On")]
        [InlineData("FSengine", "EngineIgnited=True|flameout=True", "Off")]
        [InlineData("FSengine", "EngineIgnited=True", "On")]
        [InlineData("FSengineBladed", "EngineIgnited=False|flameout=True", "Off")]
        [InlineData("ModuleSimpleAdjustableFairing", "deployed=True", "On")]
        [InlineData("ModuleBdbScuppers", "isJettisoned=False", "Off")]
        [InlineData("ModuleBdbJettison", "isJettisoned=True", "On")]
        [InlineData("ModuleBdbJettison", "isJettisoned=True|parsekPanelKept=True", "Off")]
        [InlineData("ModuleAirbag", "isDeployed=True", "On")]
        [InlineData("FloaterModule", "isDeployed=True|buoyancyPercentageWhenDeployed=100", "On")]
        [InlineData("LifeBoat", "isDeployed=False|isUnsealed=False", "Off")]
        [InlineData("USIAnimation", "isDeployed=True|partialDeployCostPaid=0", "On")]
        [InlineData("Spectrometer", "deployed=True", "On")]
        [InlineData("Spectrometer", "deployed=False", "Off")]
        [InlineData("AnimatedRCS", "isEnabled=True", "Unreadable")]
        [InlineData("KSPWheelBase", "persistentState=DEPLOYING", "On")]
        [InlineData("KSPWheelBase", "persistentState=RETRACTED", "Off")]
        [InlineData("KSPWheelBase", "persistentState=BROKEN", "On")]
        public void TheSavedModule_SaysWhereItStands(string module, string values, string state)
            => Assert.Equal(state, Saved(module, values).ToString());

        [Fact]
        public void AShroudStillInSight_IsMarkedOnItsOwnModuleOfTheSnapshot()
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (string pid in new[] { "7", "8" })
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("persistentId", pid);
                part.AddNode(Node("MODULE", "name=ModuleB9PartSwitch"));
                part.AddNode(Node("MODULE", "name=ModuleBdbJettison|isJettisoned=True"));
            }
            Assert.True(ModPartModulePoll.ApplyPanelStamp(vessel, 8, 1, "ModuleBdbJettison"));
            Assert.False(ModPartModulePoll.ApplyPanelStamp(vessel, 8, 0, "ModuleBdbJettison"));
            Assert.False(ModPartModulePoll.ApplyPanelStamp(vessel, 8, 2, "ModuleBdbJettison"));
            Assert.False(ModPartModulePoll.ApplyPanelStamp(vessel, 9, 1, "ModuleBdbJettison"));
            Assert.False(ModPartModulePoll.ApplyPanelStamp(null, 8, 1, "ModuleBdbJettison"));
            ConfigNode[] parts = vessel.GetNodes("PART");
            Assert.True(GhostVisualBuilder.IsJettisonedInSnapshot(parts[0]));
            Assert.False(GhostVisualBuilder.IsJettisonedInSnapshot(parts[1]));
            Assert.Null(parts[1].GetNodes("MODULE")[0].GetValue(ModPartModuleRow.PanelKeptKey));
        }

        internal sealed class PackStub : PartModule
        {
            public float animPosition;
            public string deployState = "RETRACTED";
            public bool EngineIgnited;
            public bool flameout;
            public bool isJettisoned;
            public bool IsDeployed;
            public bool oneWayAnimation;
            public string animationName = "Clip";
            public string sampleAnim = "Sample";
            public int experimentsNumber;
            public int experimentsLimit = 2;
            public float animSpeed = 1f;
            public int layer;
        }

        private static Side SideOf(Vessel v, bool background) => background ? BackgroundSide(v) : ActiveSide(v);

        private static IEnumerable<(PartEventType, double)> Types(Side side) => side.Events().Select(e => (e.eventType, e.ut));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AClipThatLeavesItsStart_IsOneDeploy_AndAFlameoutStopsTheRotor(bool background)
        {
            var clip = Module<PackStub>("ModuleBdbDecouplerAnimation");
            Side side = SideOf(MakeVessel("bluedog.petal", clip), background);
            side.Poll(1010.0);
            clip.animPosition = 0.01f;
            side.Poll(1020.0);
            clip.animPosition = 1f;
            side.Poll(1030.0);
            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1020.0) }, Types(side));

            var engine = Module<PackStub>("FSengine");
            side = SideOf(MakeVessel("FSradial", engine), background);
            side.Poll(1010.0);
            engine.EngineIgnited = true;
            side.Poll(1020.0);
            engine.flameout = true;
            side.Poll(1030.0);
            engine.flameout = false;
            side.Poll(1040.0);
            engine.EngineIgnited = false;
            side.Poll(1050.0);
            Assert.Equal(new[]
            {
                (PartEventType.ModuleSpinStarted, 1020.0), (PartEventType.ModuleSpinStopped, 1030.0),
                (PartEventType.ModuleSpinStarted, 1040.0), (PartEventType.ModuleSpinStopped, 1050.0),
            }, Types(side));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGoneShroud_IsJettisonedOnce(bool background)
        {
            var scuppers = Module<PackStub>("ModuleBdbScuppers");
            Side side = SideOf(MakeVessel("bluedog.atlas", scuppers), background);
            side.Poll(1010.0);
            scuppers.isJettisoned = true;
            side.Poll(1020.0);
            side.Poll(1030.0);
            Assert.Equal(new[] { (PartEventType.ShroudJettisoned, 1020.0) }, Types(side));
        }

        [Fact]
        public void AnEngineOfTheModsOwn_StartsWithItsRotorTurning()
        {
            var part = new ConfigNode("PART");
            part.AddNode(Node("MODULE", "name=FSengine|EngineIgnited=True|flameout=False"));
            Assert.True(GhostVisualBuilder.TryParseSnapshotPartBaseline(part).modSpinning);
            part.GetNode("MODULE").SetValue("flameout", "True");
            Assert.False(GhostVisualBuilder.TryParseSnapshotPartBaseline(part).modSpinning);
        }

        // ------------------------------------------------------------- mesh switches

        private static string Groups(MeshSwitchRule rule, string model)
        {
            var onModel = new HashSet<string>(model.Split(','));
            rule.Split(onModel.Contains, out List<string> hidden, out List<string> shown);
            return string.Join(",", hidden) + ">" + string.Join(",", shown);
        }

        [Theory]
        [InlineData("selectedObject=0", "", "a,b,c,d", "c,d>a,b")]
        [InlineData("selectedObject=0", "selectedObject=1", "a,b,c,d", "a,b,d>c")]
        [InlineData("", "selectedObject=2", "a,b,c,d", "a,b,c>d")]
        // Firespitter does not count a group the model has nothing of.
        [InlineData("selectedObject=1", "", "a,b,d", "a,b>d")]
        public void AFirespitterMeshSwitch_ShowsOneGroup(string config, string saved, string model, string expected)
        {
            // BDAnimationModules ships the same code under its own name.
            foreach (string module in new[] { "FSmeshSwitch", "BDFSmeshSwitch" })
            {
                GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                    Part(Node("MODULE", $"name={module}|objects=a, b;c;d|{config}")),
                    Part(Node("MODULE", $"name={module}|{saved}")));
                Assert.Equal(expected, Groups(Assert.Single(plan.Meshes), model));
            }
        }

        [Theory]
        [InlineData("objectDisplayNames=A;B;C", 1, "a,c>b")]
        // Interstellar counts a group the model has nothing of.
        [InlineData("objectDisplayNames=A;X;C", 1, "a,b,c>")]
        // A choice past the display names shows nothing.
        [InlineData("objectDisplayNames=A;B", 2, "a,b,c>")]
        [InlineData("objectDisplayNames=A;B;C|indexNames=3;1;2|orderByIndexNames=True", 0, "a,c>b")]
        [InlineData("objectDisplayNames=A;B;C|indexNames=3;1;2|orderByIndexNames=False", 0, "b,c>a")]
        public void AnInterstellarMeshSwitch_ShowsTheChosenDisplayName(string config, int selected, string expected)
        {
            string objects = config.Contains("X") ? "a;x;b,c" : "a;b;c";
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", $"name=InterstellarMeshSwitch|objects={objects}|{config}")),
                Part(Node("MODULE", "name=InterstellarMeshSwitch|selectedObject=" + selected)));
            Assert.Equal(expected, Groups(Assert.Single(plan.Meshes), "a,b,c"));
        }

        [Theory]
        [InlineData(null, "R>L")]
        [InlineData("True", "R>L")]
        [InlineData("False", "L>R")]
        public void ABluedogMirroredPart_ShowsItsSide(string saved, string expected)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=ModuleBdbSymmetricalPart|transformNameA=L|transformNameB=R")),
                saved == null ? null : Part(Node("MODULE", "name=ModuleBdbSymmetricalPart|isSideA=" + saved)));
            MeshSwitchRule rule = Assert.Single(plan.Meshes);
            Assert.True(rule.EveryMatch);
            Assert.Equal(expected, Groups(rule, "L,R"));
        }

        [Fact]
        public void TwoSwitchesOfOneKind_TakeTheirOwnSavedChoice()
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=FSmeshSwitch|objects=a;b"), Node("MODULE", "name=Other"),
                    Node("MODULE", "name=FSmeshSwitch|objects=c;d")),
                Part(Node("MODULE", "name=FSmeshSwitch|selectedObject=1"),
                    Node("MODULE", "name=FSmeshSwitch|selectedObject=0")));
            Assert.Equal(new[] { "a>b", "d>c" }, plan.Meshes.Select(m => Groups(m, "a,b,c,d")));
            Assert.Null(GhostMeshSwitches.Resolve(Part(Node("MODULE", "name=Other")), null));
            Assert.Null(GhostMeshSwitches.Resolve(null, null));
        }

        // Tundra's Falcon tank: the decals and the soot its module paints when the part starts.
        [Theory]
        [InlineData("selectedIndex=1|toggleSoot=True", 1f, 0.25f)]
        [InlineData("selectedIndex=1|toggleSoot=False", 0.65f, 0f)]
        [InlineData("selectedIndex=0|toggleSoot=False", null, null)]
        public void ATundraSootModule_PaintsItsDecalsAndSoot(string saved, float? soot1, float? soot2)
        {
            ConfigNode config = Node("MODULE", "name=ModuleTundraSoot|ObjectNames=A;B|Flag1Active=true|Flag1TexturePath=T/one|Flag2Active=true|Flag2TexturePath=T/two",
                Node("SOOT", "name=first|soot1texturePath=S/1|soot2texturePath=S/2|sootState=0.65, 0"),
                Node("SOOT", "name=second|soot1texturePath=S/1|soot2texturePath=S/2|sootState=1, .25|transitionsFrom=first"),
                Node("FLAG", "name=1|flagPrefix=_Flag|Tiling=6, 12.36|Offset=-2.5, -10.9|Alpha=1|Spec=0.5"),
                Node("FLAG", "name=2|flagPrefix=_Flag|Tiling=1, 1|Offset=0, 0|Alpha=1|Spec=1"));
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(Part(config),
                Part(Node("MODULE", "name=ModuleTundraSoot|Flag1TexturePath=T/mine|Flag2Active=False|" + saved)));

            Assert.Equal(new[] { "_Soot1=S/1", "_Soot2=S/2", "_Flag1=T/mine" },
                plan.Textures.FindAll(t => t.ObjectName == "B").ConvertAll(t => t.ShaderProperty + "=" + t.TexturePath));
            float[] Of(string property) => plan.Numbers.Find(n => n.ObjectName == "B" && n.ShaderProperty == property)?.Values;
            Assert.Equal(soot1, Of("_Soot1Alpha")?[0]);
            Assert.Equal(soot2, Of("_Soot2Alpha")?[0]);
            Assert.Equal(new[] { 6f, 12.36f, -2.5f, -10.9f }, Of("_Flag1_ST"));
            Assert.Equal(0.5f, Of("_Flag1Spec")[0]);
            Assert.Equal(0f, Of("_Flag2Alpha")[0]);
        }

        [Fact]
        public void AVariantRule_FollowsTheFirstObjectOfItsNameOnly()
            => Assert.Equal(new[] { 4, 5 }, GhostVisualBuilder.IndexesOfLaterNamesakes(
                new[] { "model", "body", "mesh1", "Mesh1", "mesh1", "body", "mesh2" }));

        // MOLE's MOBL has two materials called MOLEWhite: a variant writes the shutters' to the wall.
        [Fact]
        public void AVariant_WritesTheFirstMaterialOfAName_ToEveryOther()
            => Assert.Equal(new[] { 0, 1, 2, 3, 2, 5, 6 }, GhostVisualBuilder.FirstOfEachName(new[]
            {
                "MOLE (Instance)", "Flag (Instance)", "MOLEWhite (Instance)", "MOLE2 (Instance)",
                "MOLEWhite (Instance)", "Flag (Instance)", "molewhite (Instance)",
            }));

        [Fact]
        public void OnlyAMaterialWithARimColour_GetsTheRimSwitchedOff()
        {
            Assert.True(GhostVisualBuilder.HasRimLight(new Color(1f, 1f, 1f, 0.25f)));
            Assert.False(GhostVisualBuilder.HasRimLight(new Color(0f, 0f, 0f, 1f)));
        }

        // ------------------------------------------------------------- texture switches

        private static string[] Textures(ConfigNode module, int selected)
            => GhostMeshSwitches.Resolve(Part(module),
                    Part(Node("MODULE", $"name={module.GetValue("name")}|selectedTexture={selected}")))
                .Textures.Select(t => $"{t.ObjectName}:{t.ShaderProperty}={t.TexturePath}{(t.IsNormalMap ? "(n)" : "")}").ToArray();

        [Theory]
        [InlineData("FStextureSwitch2")]
        [InlineData("BDFStextureSwitch2")]
        public void AFirespitterTextureList_PaintsEveryObject(string name)
        {
            ConfigNode module = Node("MODULE",
                $"name={name}|textureRootFolder=Pack/|objectNames=hull;tail|textureNames=red;sub\\blue|mapNames=n1;n2");
            Assert.Equal(new[]
            {
                "hull:_MainTex=Pack/sub/blue", "hull:_BumpMap=Pack/n2(n)", "tail:_MainTex=Pack/sub/blue", "tail:_BumpMap=Pack/n2(n)",
            }, Textures(module, 1));
            Assert.Empty(Textures(module, 5));
            module.AddValue("additionalMapType", "_Emissive");
            module.AddValue("mapIsNormal", "False");
            Assert.Contains("hull:_Emissive=Pack/n1", Textures(module, 0));
        }

        [Fact]
        public void AnInterstellarTextureChoice_MayNameOneTexturePerObject()
        {
            ConfigNode module = Node("MODULE",
                "name=InterstellarTextureSwitch2|objectNames=hull,tail|textureNames=red;blue,green");
            Assert.Equal(new[] { "hull:_MainTex=red", "tail:_MainTex=red" }, Textures(module, 0));
            Assert.Equal(new[] { "hull:_MainTex=blue", "tail:_MainTex=green" }, Textures(module, 1));
        }

        [Fact]
        public void AFirespitterTextureNode_PaintsTheFirstObjectOfEachName()
        {
            ConfigNode module = Node("MODULE", "name=FStextureSwitch",
                Node("textures", "name=red|name=blue"), Node("objects", "name=hull"), Node("additionalMap", "name=n1"));
            Assert.Equal(new[] { "hull:_MainTex=red", "hull:_BumpMap=n1(n)" }, Textures(module, 0));
            Assert.Equal(new[] { "hull:_MainTex=blue" }, Textures(module, 1));
            Assert.False(GhostMeshSwitches.Resolve(Part(module), null).Textures[0].EveryMatch);
        }

        // ------------------------------------------------------------- propellers

        /// <summary>The module's own per-frame loop, small steps.</summary>
        private static (double share, double blade, double disc) Step(PropellerMotion m, double from, double to,
            double share, double target, double blade, double disc)
        {
            const double dt = 0.0005;
            for (double t = from; t < to - dt / 2; t += dt)
            {
                double step = target > share ? m.gain * dt : -m.loss * dt;
                share = m.response > 0f ? share + (target - share) * m.response * dt
                    : Math.Abs(target - share) <= Math.Abs(step) ? target : share + step;
                if (share > m.discFrom) disc += m.discRate * dt;
                else blade += m.bladeRate * share * dt;
            }
            return (share, blade, disc);
        }

        private static double Apart(double a, double b)
        {
            double d = Math.Abs(a - b) % 360.0;
            return Math.Min(d, 360.0 - d);
        }

        [Theory]
        [InlineData(0.5f, 0f, 0f)]
        [InlineData(0f, 0.25f, 0.1f)]
        public void APropeller_TurnsAsTheModuleSteps_ThroughTheDiscAndBack(float response, float gain, float loss)
        {
            var m = new PropellerMotion
            {
                bladeRate = 360f, discRate = 90f, discFrom = 0.6f, response = response, gain = gain, loss = loss,
            };
            m.Set(true, 100.0, ramped: true);
            foreach (double after in new[] { 0.0, 1.0, 2.5, 3.0, 8.0 })
            {
                (double share, double blade, double disc) = Step(m, 0, after, 0, 1, 0, 0);
                m.At(100.0 + after, out double s, out double b, out double d, out bool shown);
                Assert.InRange(s, share - 0.005, share + 0.005);
                Assert.True(Apart(blade, b) < 1.0, $"blade at {after}: {blade} / {b}");
                Assert.True(Apart(disc, d) < 1.0, $"disc at {after}: {disc} / {d}");
                Assert.Equal(share > 0.6, shown);
            }
            (double s0, double b0, double d0) = Step(m, 0, 8, 0, 1, 0, 0);
            m.Set(false, 108.0, ramped: true);
            foreach (double after in new[] { 0.5, 3.0, 6.0, 20.0 })
            {
                (double share, double blade, double disc) = Step(m, 0, after, s0, 0, b0, d0);
                m.At(108.0 + after, out double s, out double b, out double d, out bool shown);
                Assert.InRange(s, share - 0.005, share + 0.005);
                Assert.True(Apart(blade, b) < 1.0, $"blade at stop+{after}: {blade} / {b}");
                Assert.True(Apart(disc, d) < 1.0, $"disc at stop+{after}: {disc} / {d}");
                Assert.Equal(share > 0.6, shown);
            }
        }

        [Fact]
        public void APropellerWhoseDiscIsPartOfIt_TurnsOnAtTheDiscsRate()
        {
            var m = new PropellerMotion { bladeRate = 360f, discRate = 90f, discFrom = 0.5f, gain = 1f, loss = 1f, discTurnsPropeller = true };
            m.Set(true, 0.0, ramped: true);
            m.At(0.5, out _, out double atSwap, out _, out _);
            m.At(1.5, out _, out double blade, out double disc, out bool shown);
            Assert.True(shown);
            Assert.Equal(atSwap + 90.0, blade, 6);
            Assert.Equal(0.0, disc);
        }

        [Fact]
        public void APropellerRunningFromTheStart_IsAtSpeed_AndTwoPiecesShowOneAngle()
        {
            var m = new PropellerMotion { bladeRate = 100f, gain = 0.1f, loss = 0.1f };
            var later = new PropellerMotion { bladeRate = 100f, gain = 0.1f, loss = 0.1f };
            m.Set(true, 50.0, ramped: false);
            later.Set(true, 900.0, ramped: false);
            m.At(1000.0, out double share, out double a, out _, out bool disc);
            later.At(1000.0, out _, out double b, out _, out _);
            Assert.Equal(1.0, share);
            Assert.False(disc);
            Assert.Equal(a, b, 6);
            m.Reset();
            m.At(5000.0, out share, out a, out _, out _);
            Assert.Equal((0.0, 0.0), (share, a));
        }

        [Fact]
        public void AStockEngine_RunsThePropellerUpAfterTheStart_AndSnapsOnlyAtIt()
        {
            PropellerMotion Play(double ut)
            {
                var spin = new ModSpinGhostInfo
                {
                    partPersistentId = Pid, followsEngine = true,
                    propeller = new PropellerGhostInfo { motion = new PropellerMotion { bladeRate = 100f, response = 1f } },
                };
                var state = new GhostPlaybackState
                {
                    synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modSpins = new List<ModSpinGhostInfo> { spin } },
                };
                GhostPlaybackLogic.ApplyEngineLinkedMods(state,
                    new PartEvent { ut = ut, partPersistentId = Pid, eventType = PartEventType.EngineIgnited, value = 1f }, 100.0);
                return spin.propeller.motion;
            }
            Play(100.0).At(100.0, out double share, out _, out _, out _);
            Assert.Equal(1.0, share);
            PropellerMotion later = Play(110.0);
            later.At(110.0, out share, out _, out _, out _);
            Assert.Equal(0.0, share);
            later.At(111.0, out share, out _, out _, out _);
            Assert.Equal(1.0 - Math.Exp(-1.0), share, 6);
        }

        // ------------------------------------------------------------- adjustable fairings

        private static ConfigNode Fairing(string values) => Node("MODULE",
            "name=ModuleSimpleAdjustableFairing|" + values,
            Node("WALL_BASE", "transformName=Base"), Node("WALL", "transformName=Wall|rootOffset=0,1,0"),
            Node("CONE", "transformName=Cone"), Node("CAP", "transformName=Cap|enabled=False"));

        [Fact]
        public void AFairing_HasTheSavedWalls_AndItsSwitchedOffPieceIsLeftOut()
        {
            AdjustableFairingPlan plan = GhostAdjustableFairing.Resolve(
                Part(Fairing("segmentLength=1.5|numSegments=2|numSlices=3|scale=2|axis=0,0,1")),
                Part(Node("MODULE", "name=ModuleSimpleAdjustableFairing|numSegments=5")), null);
            Assert.Equal((5, 3, 1.5f, 2f), (plan.Segments, plan.Slices, plan.SegmentLength, plan.Scale));
            Assert.Equal(new Vector3(0, 0, 1), plan.Axis);
            Assert.Equal(new Vector3(0, 1, 0), plan.Wall.RootOffset);
            Assert.Equal(new[] { "Base", "Wall", "Cone" }, plan.PieceNames());
        }

        [Fact]
        public void AFairingsSubtype_ChangesOnlyWhatItNames()
        {
            ConfigNode b9 = Node("MODULE", "name=ModuleB9PartSwitch|moduleID=nose",
                Node("SUBTYPE", "name=blunt"),
                Node("SUBTYPE", "name=sharp", Node("MODULE", "",
                    Node("IDENTIFIER", "name=ModuleSimpleAdjustableFairing"),
                    Node("DATA", "", Node("CONE", "transformName=Sharp"), Node("CAP", "enabled=True")))));
            ConfigNode config = Part(Fairing("segmentLength=1.5|numSegments=1"), b9);
            foreach ((string subtype, string cone, int pieces) in new[] { ("blunt", "Cone", 3), ("sharp", "Sharp", 4) })
            {
                ConfigNode saved = Part(Node("MODULE", $"name=ModuleB9PartSwitch|moduleID=nose|currentSubtype={subtype}"));
                List<B9ModuleSelection> shown = GhostB9Subtypes.Resolve(config, saved);
                Assert.True(shown[0].Modelled);
                AdjustableFairingPlan plan = GhostAdjustableFairing.Resolve(config, saved, shown);
                Assert.Equal(cone, plan.Cone.TransformName);
                Assert.Equal(pieces, plan.PieceNames().Count());
                Assert.Equal(1.5f, plan.SegmentLength);
            }
        }

        [Fact]
        public void WithoutAConeOrTheModule_ThereIsNoFairing()
        {
            Assert.Null(GhostAdjustableFairing.Resolve(Part(Node("MODULE", "name=ModuleSimpleAdjustableFairing")), null, null));
            Assert.Null(GhostAdjustableFairing.Resolve(Part(Node("MODULE", "name=Other")), null, null));
            Assert.Null(GhostAdjustableFairing.Resolve(null, null, null));
        }

        // ------------------------------------------------------------- adjustable propellers

        [Fact]
        public void ATweakedPropeller_TakesTheSavedNumbers()
        {
            ConfigNode config = Part(Node("MODULE", "name=FSpropellerTweak|propellerRootName=mainrotor|bladeRootName=BladeHolder"
                + "|bladeScalerName=holder|engineExtensionAxis=1, 0, 0|engineScaleRange=0, 5|exhaustFrequency=3|exhaustDistance=-0.5"));
            PropellerTweakPlan plan = PropellerTweakPlan.Resolve(config, Part(Node("MODULE",
                "name=FSpropellerTweak|bladeNumber=4|bladeLengthSlider=2|engineLengthSlider=0.5")));
            Assert.Equal(("mainrotor", "BladeHolder", "holder", "preview"),
                (plan.PropellerRoot, plan.BladeRoot, plan.BladeScaler, plan.Preview));
            Assert.Equal(4, plan.Blades);
            Assert.Equal(new Vector3(0, 0, 90), plan.BladeEuler(1));
            Assert.Equal(new Vector3(0, 0, 270), plan.BladeEuler(3));
            Assert.Equal(new Vector3(2, 1.5f, 1), plan.BladeScale);
            Assert.Equal(new Vector3(3.5f, 1, 1), plan.ExtenderScale);
            Assert.Equal(2, plan.Exhausts);
            Assert.Equal(new Vector3(0, -0.5f, 0), plan.ExhaustStep);
        }

        [Fact]
        public void ATweakedPropeller_WithNothingSaved_TakesTheModulesOwnNumbers()
        {
            PropellerTweakPlan plan = PropellerTweakPlan.Resolve(
                Part(Node("MODULE", "name=FSpropellerTweak|engineLengthSlider=0.3|originalBladeRotation=10")), null);
            Assert.Equal((2, 1), (plan.Blades, plan.Exhausts));
            Assert.Equal(new Vector3(0, 0, 190), plan.BladeEuler(1));
            Assert.Equal(new Vector3(1, 1, 1), plan.BladeScale);
            Assert.Equal(new Vector3(1, 1, 3.2f), plan.ExtenderScale);
            Assert.Null(PropellerTweakPlan.Resolve(Part(Node("MODULE", "name=FSengine")), null));
            Assert.Null(PropellerTweakPlan.Resolve(null, null));
        }

        // ------------------------------------------------------------- filling tanks

        [Theory]
        [InlineData("Fuel", 1.0, 1.0, 0.25f)]
        [InlineData("Fuel", 0.5, 1.0, 0.5f)]
        [InlineData("Fuel", 1.0, 0.5, 0.5f)]
        [InlineData("Fuel", 1.0, 0.2, 1f)]
        // No such resource: everything with a mass, so not the charge.
        [InlineData("Other", 1.0, 1.0, 0.5f)]
        [InlineData(null, 1.0, 1.0, 0.5f)]
        public void AFillingTank_StandsAtItsShare(string resource, double exponent, double most, float expected)
        {
            ConfigNode part = Node("PART", "name=tank", Node("RESOURCE", "name=Fuel|amount=25|maxAmount=100"),
                Node("RESOURCE", "name=Ox|amount=75|maxAmount=100"), Node("RESOURCE", "name=Charge|amount=100|maxAmount=100"));
            Assert.Equal(expected, GhostFillClips.Position(part, resource, exponent, most, r => r == "Charge" ? 0f : 0.005f));
        }

        [Fact]
        public void ATankOfMasslessThings_CountsThemAll_AndAnEmptyPartIsEmpty()
        {
            ConfigNode part = Node("PART", "name=tank", Node("RESOURCE", "name=Charge|amount=30|maxAmount=100"));
            Assert.Equal(0.3f, GhostFillClips.Position(part, null, 1.0, 1.0, _ => 0f));
            Assert.Equal(0f, GhostFillClips.Position(Part(), null, 1.0, 1.0, _ => 0f));
            Assert.Equal(0f, GhostFillClips.Position(null, "Fuel", 1.0, 1.0, _ => 0f));
        }

        // ------------------------------------------------------------- clips beside a stock deploy

        [Theory]
        // The dish of Raidernick's Venera 1, whose model stands open.
        [InlineData("BDFSanimateGeneric", "reverseAnimation=False", 0f)]
        [InlineData("BDFSanimateGeneric", "reverseAnimation=True", 1f)]
        [InlineData("BDFSanimateGeneric", "animTime=1", float.NaN)]
        // A wheel's clip is the retraction.
        [InlineData("FSwheel", "deploymentState=Deployed", 0f)]
        [InlineData("FSwheel", "deploymentState=Retracted", 1f)]
        // A one-shot clip that has not played leaves the model alone.
        [InlineData("BDAnimatedDec", "isDecoupled=False", float.NaN)]
        [InlineData("BDAnimatedDec", "isDecoupled=True", 1f)]
        public void AClipBesideAStockDeploy_StandsAsSaved(string moduleName, string saved, float expected)
        {
            Assert.True(ModPartModuleTable.TryGetRow(moduleName, ModPartStateFamily.Deploy, out ModPartModuleRow row));
            Assert.Equal(expected, GhostVisualBuilder.ClipPositionFromSave(row, Node("MODULE", "name=" + moduleName + "|" + saved)));
            Assert.Equal(float.NaN, GhostVisualBuilder.ClipPositionFromSave(row, null));
        }

        // ------------------------------------------------------------- B9 rules, nozzles, masks

        [Theory]
        [InlineData("name=ModuleEnginesFX", "maxThrust=10", true)]
        [InlineData("name=ModuleEnginesFX", "runningEffectName=plume2", true)]
        [InlineData("name=ModuleEnginesFX", "flameoutEffectName=smoke", false)]
        [InlineData("name=ModuleGimbal", "gimbalTransformName=g2", false)]
        [InlineData("name=ModuleDeployableEngine", "EngineAnimationName=x", true)]
        [InlineData("name=ModuleSomethingElse", "a=b", false)]
        [InlineData("", "a=b", false)]
        public void AModuleRule_IsModelledWhenNothingShows(string identifier, string data, bool modelled)
        {
            ConfigNode config = Part(Node("MODULE", "name=ModuleB9PartSwitch",
                Node("SUBTYPE", "name=only", Node("MODULE", "", Node("IDENTIFIER", identifier), Node("DATA", data)))));
            Assert.Equal(modelled, Assert.Single(GhostB9Subtypes.Resolve(config, null)).Modelled);
        }

        [Fact]
        public void AModuleRule_PicksTheModuleByEveryValueItNames()
        {
            ConfigNode config = Part(Node("MODULE", "name=ModuleB9PartSwitch", Node("SUBTYPE", "name=long",
                Node("MODULE", "moduleActive=false", Node("IDENTIFIER", "name=ModuleDeployableEngine|EngineAnimationName=short")))));
            List<B9ModuleSelection> shown = GhostB9Subtypes.Resolve(config, null);
            List<B9ModuleRule> Of(string module, string clip) => GhostB9Subtypes.ModuleRulesFor(shown, module, _ => clip);
            Assert.False(Assert.Single(Of("ModuleDeployableEngine", "short")).Active);
            Assert.Empty(Of("ModuleDeployableEngine", "long"));
            Assert.Empty(Of("ModuleGimbal", "short"));
            Assert.Empty(GhostB9Subtypes.ModuleRulesFor(null, "ModuleGimbal", _ => null));
        }

        [Fact]
        public void ANozzleExtension_IsNamedByItsModule()
        {
            Assert.True(ModPartModuleTable.TryGetEngineClipRow("ModuleDeployableEngine", out ModEngineClipRow row));
            Assert.Equal("EngineAnimationName", row.clipField);
            Assert.Equal(new[] { "ShroudOpen" }, row.clipNames);
            Assert.False(row.everyAnimation);
            // Read in BDAnimationModules: SetUpAnimation takes every animation of the name, not the first
            // (the bars and the bell of the IUS nozzle).
            Assert.True(ModPartModuleTable.TryGetEngineClipRow("AnimatedEngine", out row));
            Assert.True(row.everyAnimation);
            Assert.Null(row.speedField);
            // Read in DeployableEngines: the module names its clip (PLANA's NozzleExtend) and its speed.
            Assert.True(ModPartModuleTable.TryGetEngineClipRow("ModuleMultiStateEngine", out row));
            Assert.Equal("EngineAnimationName", row.clipField);
            Assert.Equal("SpeedMultiplier", row.speedField);
            Assert.Equal(new[] { "OpenJet", "ReverseThrust" }, row.clipNames);
            Assert.True(row.secondMode && row.everyAnimation);
            List<string> members = ModPartModuleTable.MembersOf("ModuleMultiStateEngine");
            Assert.Contains("EngineAnimationName", members);
            Assert.Contains("SpeedMultiplier", members);
        }

        private class PopUpThrusters
        {
            private bool rcsIsOn;
            public string AnimationName = "Deploy";
            internal PopUpThrusters(bool on) { rcsIsOn = on; }
            internal bool On => rcsIsOn;
        }

        // Critter Crawler's RetRCSBlock: out while the vessel's RCS is on, nothing saved.
        [Theory]
        [InlineData(true, "On")]
        [InlineData(false, "Off")]
        public void APopUpThrusterBlock_IsOutWhileTheRcsIsOn(bool on, string state)
        {
            ModPartModuleRow row = Assert.Single(ModPartModuleTable.RowsOf("AnimatedRCS"));
            Assert.Equal(ModPartStateFamily.Deploy, row.family);
            Assert.True(row.startMarked && row.ownClip && row.everyAnimation);
            var module = new PopUpThrusters(on);
            Assert.Equal(state, row.Classify(ModPartMember.ReadText(module, row.stateField)).ToString());
            Assert.Equal("Deploy", GhostVisualBuilder.ResolveModPartClipName(row, module));
        }

        [Fact]
        public void BluedogsLookAt_TakesTheTargetsUp_AndTheAxisFormIsLeftOut()
        {
            ConfigNode config = Part(Node("MODULE", "name=ModuleAdvancedLookAtConstraint",
                Node("CONSTRAINLOOKFX", "targetName=t|rotatorsName=r"),
                Node("CONSTRAINLOOKFX", "targetName=t2|rotatorsName=r2|axisConstrained=True")));
            Assert.Equal(GhostTransformConstraintKind.LookAtTargetUp,
                Assert.Single(GhostVisualBuilder.ParseTransformConstraints(config)).kind);
        }

        [Fact]
        public void ADepthMaskModule_MayNameSeveralMasks()
        {
            ConfigNode config = Part(Node("MODULE", "name=ModuleRestockDepthMask|maskTransform=a, b|maskTransform=c"));
            Assert.Equal(new[] { "a", "b", "c" },
                GhostVisualBuilder.GetDepthMaskTransformNames(config).OrderBy(n => n, StringComparer.Ordinal));
        }

        /// <summary>Tantares' mek.fgb.piston.s2.1 is exported with its moving half off the parent's
        /// zero; stock measures the extension from that zero.</summary>
        [Fact]
        public void APistonIsMeasuredFromItsParentsZero_TheSuspensionFromItsRest()
        {
            var exported = new Vector3(0f, 0.4f, 0.1f);
            Assert.Equal(Vector3.zero, GhostVisualBuilder.ServoZeroPosition("ModuleRoboticServoPiston", exported));
            Assert.Equal(exported, GhostVisualBuilder.ServoZeroPosition("ModuleWheelSuspension", exported));
            Assert.Equal(exported, GhostVisualBuilder.ServoZeroPosition("ModuleRoboticServoHinge", exported));
        }

        [Fact]
        public void AnObjectAClipOnlyHolds_IsToldFromOneItMoves()
        {
            var held = new DeployableTransformState
            {
                stowedRot = Quaternion.identity, deployedRot = Quaternion.identity,
                stowedPos = Vector3.up, deployedPos = Vector3.up,
                curvePos = new[] { Vector3.up, Vector3.up },
            };
            Assert.True(GhostVisualBuilder.OnlyHolds(held));
            DeployableTransformState moved = held, movedBetween = held;
            moved.deployedPos = Vector3.zero;
            movedBetween.curvePos = new[] { Vector3.up, Vector3.zero, Vector3.up };
            Assert.False(GhostVisualBuilder.OnlyHolds(moved));
            Assert.False(GhostVisualBuilder.OnlyHolds(movedBetween));
        }

        /// <summary>Tantares' eridani.solar.srf.3.2B: its clip moves nothing, so its info holds the
        /// break subtree alone, and the tracker waits for the fraction to reach the deployed end.</summary>
        [Fact]
        public void APanelWhoseClipMovesNothing_StillCountsAsDeployed()
        {
            var info = new DeployableGhostInfo { transforms = new System.Collections.Generic.List<DeployableTransformState>() };
            var state = new GhostPlaybackState
            {
                deployableInfos = new System.Collections.Generic.Dictionary<uint, DeployableGhostInfo> { { 5u, info } },
            };
            GhostPlaybackLogic.ApplyDeployableState(state, new PartEvent { partPersistentId = 5u, ut = 1.0 }, deployed: true);
            Assert.True(info.currentDeployed);
            Assert.Equal(1f, info.deployFraction);

            // Unfolded while the replay runs: it counts as deployed when the clip's time is over.
            GhostPlaybackLogic.ApplyDeployableState(state, new PartEvent { partPersistentId = 5u, ut = 2.0 }, deployed: false);
            info.clipLengthSeconds = 3f;
            GhostPlaybackLogic.ApplyDeployableState(
                state, new PartEvent { partPersistentId = 5u, ut = 100.0 }, deployed: true, immediate: false);
            GhostPlaybackLogic.UpdateActiveDeployables(state, 101.0);
            Assert.True(info.transitionActive);
            GhostPlaybackLogic.UpdateActiveDeployables(state, 104.0);
            Assert.False(info.transitionActive);
            Assert.Equal(1f, info.deployFraction);
        }

        [Theory]
        [InlineData(10f, 0f, 10f)]
        [InlineData(100f, 180f, -80f)]
        [InlineData(-100f, -180f, 80f)]
        public void ATrackersOffset_TurnsItsAim(float aim, float offset, float expected)
            => Assert.Equal(expected, GhostPlaybackLogic.WithAlignmentOffset(aim, offset), 1e-3f);

        [Fact]
        public void OnlyAModsOwnClip_MayEndWhereItBegan()
        {
            Assert.True(GhostVisualBuilder.ClipMayReturn("ModPart"));
            foreach (string family in new[] { "AnimateGeneric", "Ladder", "CargoBay", "Deployable", "Gear" })
                Assert.False(GhostVisualBuilder.ClipMayReturn(family));
        }

        [Fact]
        public void AClipsHeldPoses_CountForEveryFamilyButTheWheels()
        {
            Assert.False(GhostVisualBuilder.ClipHoldsCount("Gear"));
            foreach (string family in new[] { "AnimateGeneric", "ModPart", "Ladder", "CargoBay", "Deployable" })
                Assert.True(GhostVisualBuilder.ClipHoldsCount(family));
        }
    }
}
