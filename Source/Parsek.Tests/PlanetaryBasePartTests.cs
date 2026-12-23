using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Kerbal Planetary Base Systems (todo KPBS-BASE-MODULES): its two rows of
    /// <see cref="ModPartModuleTable"/>, the models picked in the editor and the corridor rule. The
    /// mesh half needs the mod and is in the in-game PlanetaryBaseParts cells.
    /// </summary>
    [Collection("Sequential")]
    public class PlanetaryBasePartTests : IDisposable
    {
        private const uint Pid = 100000u;
        private readonly Planetarium previousPlanetarium;

        public PlanetaryBasePartTests()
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

        internal sealed class BaseStub : PartModule
        {
            public bool nextIsReverse;
            public string animationName;
            public int layer;
        }

        private static Vessel BasePart(out BaseStub deploy, out BaseStub light)
        {
            deploy = Module<BaseStub>("PlanetaryModule");
            light = Module<BaseStub>("ModuleKPBSDependentLight");
            deploy.animationName = "Science_Deploy";
            light.animationName = "Science_Light";
            deploy.layer = 1;
            light.layer = 2;
            return MakeVessel("KKAOSS.Science.g", Module<BaseStub>("ModuleScienceLab"), deploy, light);
        }

        private static ConfigNode PartNode(string text)
        {
            var node = new ConfigNode("PART");
            foreach (string module in text.Split(';'))
            {
                string[] fields = module.Split(' ');
                ConfigNode m = node.AddNode("MODULE");
                m.AddValue("name", fields[0]);
                for (int i = 1; i + 1 < fields.Length; i += 2) m.AddValue(fields[i], fields[i + 1]);
            }
            return node;
        }

        // ------------------------------------------------------------- the modules that fold out

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePressIsTheEvent_AndEachModuleHasItsOwn(bool background)
        {
            Vessel v = BasePart(out BaseStub deploy, out BaseStub light);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1010.0);
            deploy.nextIsReverse = true;
            side.Poll(1020.0);
            light.nextIsReverse = true;
            side.Poll(1030.0);
            side.Poll(1031.0);
            // Folding puts the light out.
            deploy.nextIsReverse = light.nextIsReverse = false;
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployableExtended, 1020.0, 1), (PartEventType.DeployableExtended, 1030.0, 2),
                (PartEventType.DeployableRetracted, 1040.0, 1), (PartEventType.DeployableRetracted, 1040.0, 2),
            }, side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex)));
        }

        [Fact]
        public void AnOwnClip_IsNotSharedWithTheOtherStartMarkedModules()
        {
            Assert.False(ModPartModuleTable.SharesDeployClip("PlanetaryModule"));
            Assert.False(ModPartModuleTable.SharesDeployClip("ModuleKPBSDependentLight"));
            Assert.True(ModPartModuleTable.SharesDeployClip("DMModuleScienceAnimate"));
            Vessel v = BasePart(out _, out _);
            Assert.All(ModPartModulePoll.Cache(v, "Recorder"), e => Assert.Null(e.sharers));
            // Beside a module that shares its clip, both kinds keep their own.
            var names = new List<string> { "PlanetaryModule", "DMModuleScienceAnimate", "ModuleKPBSDependentLight", "DMReconScope" };
            Assert.Equal(new[] { true, true, true, false }, names.Select((_, i) =>
                ModPartModuleTable.TryGetOwningRow(names, i, ModPartStateFamily.Deploy, false, out ModPartModuleRow _)));
        }

        [Fact]
        public void TheLayerComesFromTheModule()
        {
            BasePart(out BaseStub deploy, out BaseStub light);
            ModPartModuleTable.TryGetRow("PlanetaryModule", ModPartStateFamily.Deploy, out ModPartModuleRow row);
            Assert.Equal(1, GhostVisualBuilder.ResolveModPartClipLayer(row, deploy));
            Assert.Equal(2, GhostVisualBuilder.ResolveModPartClipLayer(row, light));
            Assert.Equal(0, GhostVisualBuilder.ResolveModPartClipLayer(row, new object()));
            ModPartModuleTable.TryGetRow("DMReconScope", ModPartStateFamily.Deploy, out row);
            Assert.Equal(0, GhostVisualBuilder.ResolveModPartClipLayer(row, light));
        }

        [Theory]
        [InlineData("True", "False", true, false)]
        [InlineData("True", "True", true, true)]
        [InlineData("False", "False", false, false)]
        public void TheSnapshot_SaysWhereEachStands(string deployed, string lit, bool open, bool on)
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(PartNode(
                $"ModuleScienceLab;PlanetaryModule nextIsReverse {deployed};ModuleKPBSDependentLight nextIsReverse {lit}"));
            Assert.Equal(new[] { (1, open), (2, on) }, b.deployModuleStates.Select(s => (s.Key, s.Value)));
        }

        // ------------------------------------------------------------- the models picked in the editor

        [Theory]
        [InlineData("ModuleKPBSModelSwitch numModel 1", "CoverAdapter,CoverSmall")]
        [InlineData("ModuleKPBSModelSwitch numModel 2", "CoverBig,CoverSmall")]
        [InlineData("ModuleKPBSModelSwitch", "CoverAdapter,CoverBig")]
        [InlineData("ModuleKPBSModelSwitch numModel 7", "CoverAdapter,CoverBig")]
        [InlineData("ModuleOther", "CoverAdapter,CoverBig")]
        public void EveryModelButTheChosenOneIsLeftOut(string saved, string hidden)
        {
            var config = new ConfigNode("PART");
            ConfigNode m = config.AddNode("MODULE");
            m.AddValue("name", "ModuleKPBSModelSwitch");
            m.AddValue("transformNames", "CoverSmall, CoverBig,CoverAdapter");
            Assert.Equal(hidden, string.Join(",", GhostAttachedMeshes.ResolveUnchosenModelNames(config, PartNode(saved))
                .OrderBy(n => n, StringComparer.Ordinal)));
        }

        [Theory]
        [InlineData("ModuleKPBSMeshToggle transformsVisible False", 1)]
        [InlineData("ModuleKPBSMeshToggle transformsVisible True", 0)]
        [InlineData("ModuleKPBSMeshToggle", 0)]
        public void AToggledOffCoverIsLeftOut(string saved, int hidden)
        {
            ConfigNode config = PartNode("ModuleKPBSMeshToggle transformNames Cover");
            Assert.Equal(hidden, GhostAttachedMeshes.ResolveUnchosenModelNames(config, PartNode(saved)).Count);
        }

        [Fact]
        public void APartWithoutAModelChoice_HasNone()
        {
            Assert.Null(GhostAttachedMeshes.ResolveUnchosenModelNames(PartNode("ModuleCommand"), null));
            Assert.Null(GhostAttachedMeshes.ResolveUnchosenModelNames(null, null));
        }

        // ------------------------------------------------------------- corridors

        private static ConfigNode Attached(params string[] rows)
        {
            var node = new ConfigNode("PART");
            foreach (string row in rows) node.AddValue("attN", row);
            return node;
        }

        private static AttachedMeshGhostInfo Corridor(bool showAll, ConfigNode part, ConfigNode[] parts)
        {
            var info = new AttachedMeshGhostInfo { partPersistentId = Pid, showAllWhenAlone = showAll };
            info.connectors.AddRange(GhostAttachedMeshes.PairNodesWithMeshes(
                "top, bottom,left,right", "Top,Bottom,Left,Right", part).Select(p => p.Value));
            info.fillers.AddRange(GhostAttachedMeshes.PairNodesWithMeshes(
                "bottom|left,top|right", "BL,TR", part).Select(p => p.Value));
            GhostAttachedMeshes.ResolveNeighbourPids(new List<AttachedMeshGhostInfo> { info }, parts);
            return info;
        }

        private static string Shown(AttachedMeshGhostInfo info, HashSet<uint> present)
        {
            int count = GhostAttachedMeshes.CountAttached(info, present);
            return string.Concat(info.connectors.Select(c => GhostAttachedMeshes.ShowsConnector(
                    GhostAttachedMeshes.IsAttached(c, present), count, info.showAllWhenAlone) ? "1" : "0"))
                + "/" + string.Concat(info.fillers.Select(f => GhostAttachedMeshes.ShowsFiller(
                    GhostAttachedMeshes.IsAttached(f, present), count, info.connectors.Count,
                    info.showAllWhenAlone) ? "1" : "0"));
        }

        private static ConfigNode[] Parts(params uint[] pids) => pids.Select(pid =>
        {
            var node = new ConfigNode("PART");
            node.AddValue("persistentId", pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return node;
        }).ToArray();

        [Theory]
        [InlineData(true, "top, -1;bottom, -1;left, -1;right, -1", "1111/00")]
        [InlineData(false, "top, -1;bottom, -1;left, -1;right, -1", "0000/11")]
        [InlineData(true, "top, 1;bottom, -1;left, -1;right, -1", "1000/10")]
        [InlineData(true, "top, 1;bottom, -1;left, 2;right, -1", "1010/00")]
        [InlineData(true, "top, 1;bottom, 2;left, 1;right, 2", "1111/11")]
        [InlineData(true, "", "1111/00")]
        public void AnArmGrowsAtEachNeighbour_AndAWallClosesTheUnusedCorners(bool showAll, string rows, string shown)
            => Assert.Equal(shown, Shown(Corridor(showAll, Attached(rows.Split(';')), Parts(Pid, 20u, 30u)),
                new HashSet<uint> { Pid, 20u, 30u }));

        [Fact]
        public void ANeighbourThatLeavesTakesItsArmWithIt()
        {
            AttachedMeshGhostInfo info = Corridor(true, Attached("top, 1", "bottom, 2", "left, -1", "right, -1"), Parts(Pid, 20u, 30u));
            Assert.Equal("1100/00", Shown(info, new HashSet<uint> { Pid, 20u, 30u }));
            Assert.Equal("1000/10", Shown(info, new HashSet<uint> { Pid, 20u }));
            Assert.Equal("1111/00", Shown(info, new HashSet<uint> { Pid }));
            // A loop puts the part back.
            Assert.Equal("1100/00", Shown(info, new HashSet<uint> { Pid, 20u, 30u }));
        }

        [Fact]
        public void ANeighbourTheSnapshotDoesNotName_CountsAsThere()
        {
            AttachedMeshGhostInfo info = Corridor(true, Attached("top, 5"), Parts(Pid));
            Assert.Equal("1000/10", Shown(info, new HashSet<uint> { Pid }));
            Assert.Equal("1000/10", Shown(info, null));
        }

        [Fact]
        public void TheMeshModulesGiveTheGhostSomethingToBuild()
        {
            Assert.True(GhostVisualBuilder.IsModPartVisualModuleName("ModuleKPBSCorridorNodes"));
            Assert.True(new SynthesizedMotionGhostInfos().IsEmpty);
            Assert.False(new SynthesizedMotionGhostInfos
            {
                attachedMeshes = new List<AttachedMeshGhostInfo> { new AttachedMeshGhostInfo() },
            }.IsEmpty);
        }
    }
}
