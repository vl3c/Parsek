using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What Parsek reads of the KIU Pack's own modules (todo KIU-PACK-SUPPORT): the length of its tanks,
    /// the flames of the nine-engine cluster, the plume that follows the speed, and the part ids a caught
    /// booster hangs by. The nodes are written here; none of the pack's files is copied.
    /// </summary>
    [Collection("Sequential")]
    public class KiuPackTests : IDisposable
    {
        public KiuPackTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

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

        // ----- tanks -----

        private const string Sizes = "segmentLength=0.5|baseHeight=8|bottomCapHeight=1|mainBodyHeight=6";

        private static ConfigurableTankPlan Tank(string config, string saved)
            => GhostConfigurableTank.Resolve(Part(Node("MODULE", "name=ConfigurableTank|" + config)),
                saved == null ? null : Part(Node("MODULE", "name=ConfigurableTank|" + saved)));

        [Fact]
        public void ALongerTank_GrowsBelowAndAboveInTurn_WithNoGap()
        {
            ConfigurableTankPlan plan = Tank(Sizes, "segments=5");
            Assert.Equal(5, plan.Segments);
            Assert.Equal(-1.5f, plan.BottomOffset);
            Assert.Equal(1f, plan.TopOffset);
            // The body stands from 1 to 7: three segments fill it down to -0.5, two up to 8.
            Assert.Equal(new[] { 0.5f, 7f, 0f, 7.5f, -0.5f }, Enumerable.Range(0, 5).Select(plan.SegmentHeight));
        }

        [Fact]
        public void AModelWithItsOriginInTheMiddle_IsMeasuredFromItsFoot()
            => Assert.Equal(-3.5f, Tank(Sizes + "|originFraction=0.5", "segments=1").SegmentHeight(0));

        [Theory]
        [InlineData("", "segments=0", 0)]
        [InlineData("|segments=1", null, 1)]
        [InlineData("|segments=1", "segments=0", 0)]
        [InlineData("", "segments=99", 30)]
        [InlineData("|maxSegments=4", "segments=9", 4)]
        [InlineData("", "segments=-2", 0)]
        [InlineData("|segments=2", "segments=x", 2)]
        public void TheSavedLength_IsKeptWithinTheModulesOwnLimits(string config, string saved, int segments)
            => Assert.Equal(segments, Tank(Sizes + config, saved).Segments);

        [Fact]
        public void ATankTheModuleRefuses_OrNoTank_HasNoPlan()
        {
            Assert.Null(Tank("segmentLength=0|baseHeight=8|bottomCapHeight=1|mainBodyHeight=6", "segments=3"));
            Assert.Null(GhostConfigurableTank.Resolve(Part(Node("MODULE", "name=Other")), null));
            Assert.Null(GhostConfigurableTank.Resolve(null, null));
        }

        // ----- flames -----

        /// <summary>A plume whose brightness is one controller's value through a two-key curve.</summary>
        private static ConfigNode Plume(string controller, string from, string to)
        {
            ConfigNode curve = Node("floatCurve", "key=" + from);
            curve.AddValue("key", to);
            return Node("EFFECT", "name=plume|parentName=nozzle",
                Node("MODEL", "path=Waterfall/FX/fx-cylinder|scaleOffset=1,1,1",
                    Node("MATERIAL", "transform=Cylinder|shader=Waterfall/Additive (Dynamic)")),
                Node("FLOATMODIFIER", "name=m|controllerName=" + controller
                    + "|transformName=Cylinder|combinationType=REPLACE|floatName=_Brightness", curve));
        }

        private static ConfigNode ClusterPlume(int mode) => Node("MODULE",
            "name=ModuleWaterfallFX|moduleID=TQ12A_V3_Mode" + mode + "|engineID=TQ12A_V3|version=FixedRampRates",
            Node("CONTROLLER", "name=throttle|linkedTo=custom|responseRateUp=10|responseRateDown=10"),
            Plume("throttle", "0 0 1 1", "1 1 1 1"));

        private static ConfigNode Cluster(bool stock)
        {
            var modules = new List<ConfigNode> { Node("MODULE", "name=ModuleTQEngineModeSwitch_v3|engineID=TQ12A_V3") };
            foreach (int mode in new[] { 9, 1 })
            {
                modules.Add(Node("MODULE", "name=ModuleEnginesFX|engineID="
                    + (stock ? "TQ12A_V3_Stock_Mode" + mode : "TQ12A_V3")));
                modules.Add(ClusterPlume(mode));
            }
            return Part(modules.ToArray());
        }

        private static WaterfallPlumeSet Build(WaterfallPlumeModulePlan plan, EngineGhostInfo engine)
            => new WaterfallPlumeSet
            {
                plan = plan,
                controllers = plan.controllers.Select(
                    c => new WaterfallPlumeController { plan = c, engine = engine }).ToArray(),
                instances = plan.effects.Select(e => new WaterfallPlumeInstance
                {
                    plan = e,
                    intensity = e.intensityDrives.Select(d => new WaterfallPlumeDrive { plan = d }).ToArray(),
                    others = e.otherDrives.Select(d => new WaterfallPlumeDrive { plan = d }).ToArray(),
                    groupHidden = new bool[e.groups], groupStale = new bool[e.groups],
                }).ToList(),
            };

        [Fact]
        public void EachPlumeOfTheCluster_BurnsWithTheEngineOfItsOwnChoice()
        {
            ConfigNode part = Cluster(stock: true);
            Assert.True(EngineModeClusterPlan.IsOn(part));
            foreach (int mode in new[] { 1, 9 })
            {
                WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(ClusterPlume(mode), null, null, null,
                    throttles: EngineModeClusterPlan.Throttles(part, "TQ12A_V3_Mode" + mode));
                Assert.Empty(plan.skipped);
                Assert.True(plan.hasEngineInput);
                Assert.Equal("TQ12A_V3_Stock_Mode" + mode, plan.controllers[0].engineId);

                // The mod sets the value itself: the plume follows a switch within the frame, whatever the
                // rate in the config.
                var engine = new EngineGhostInfo { currentPower = 0f };
                WaterfallPlumeSet set = Build(plan, engine);
                WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f });
                Assert.False(set.anyVisible);
                engine.currentPower = 0.7f;
                WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f });
                Assert.Equal(0.7, set.instances[0].intensity[0].last.x, 3);
                engine.currentPower = 0f;
                WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f });
                Assert.False(set.anyVisible);
            }
        }

        // With one engine for every choice all four plumes would burn at once.
        [Fact]
        public void WithRealFuels_AndOnOtherModules_NoPlumeIsClaimed()
        {
            ConfigNode part = Cluster(stock: false);
            Assert.Null(EngineModeClusterPlan.Throttles(part, "TQ12A_V3_Mode9"));
            Assert.Empty(WaterfallPlumePlan.ParseModule(ClusterPlume(9), null, null).effects);
            Assert.Null(EngineModeClusterPlan.Throttles(Cluster(stock: true), "other"));
            Assert.Null(EngineModeClusterPlan.Throttles(Cluster(stock: true), null));
            Assert.Null(EngineModeClusterPlan.Throttles(Cluster(stock: true), "TQ12A_V3_Mode7"));
            Assert.False(EngineModeClusterPlan.IsOn(Part(ClusterPlume(9))));
        }

        private static ConfigNode SpeedPlume(string mode) => Node("MODULE",
            "name=ModuleWaterfallFX|moduleID=m|version=FixedRampRates",
            Node("VELOCITYCONTROLLER", "name=speed" + mode), Plume("speed", "0 1 0.002 0.002", "1000 3 0.002 0.002"));

        [Fact]
        public void APlumeThatFollowsTheSpeed_IsDrawnAtTheReplaysSpeedOverTheGround()
        {
            WaterfallPlumeSet set = Build(WaterfallPlumePlan.ParseModule(SpeedPlume(""), null, null), null);
            Assert.Equal(WaterfallPlumeInput.Speed, set.plan.controllers[0].input);
            WaterfallPlumeDrive drive = set.instances[0].intensity[0];

            WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f, speed = 500f });
            float atSpeed = drive.last.x;
            Assert.True(atSpeed > 1.5f, "brightness " + atSpeed);
            // Under a metre a second more is not followed, and an unknown speed keeps the last one.
            Assert.Equal(0, WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f, speed = 500.5f }));
            Assert.Equal(0, WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f, speed = float.NaN }));
            WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f, speed = 0f });
            Assert.Equal(1.0, drive.last.x, 3);
        }

        [Theory]
        [InlineData("|mode=0", WaterfallPlumeInput.Speed)]
        [InlineData("|mode=1", WaterfallPlumeInput.Unmodelled)]
        [InlineData("|mode=2", WaterfallPlumeInput.Unmodelled)]
        public void OnlyTheSpeedOverTheGround_IsKnown(string mode, object input)
        {
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(SpeedPlume(mode), null, null);
            Assert.Equal((WaterfallPlumeInput)input, plan.controllers[0].input);
            Assert.Equal((WaterfallPlumeInput)input == WaterfallPlumeInput.Speed ? 1 : 0, plan.effects.Count);
        }

        // ----- flames the game does not draw -----

        private static ConfigNode Waterfall(string template, params ConfigNode[] more)
        {
            ConfigNode module = Node("MODULE", "name=ModuleWaterfallFX|moduleID=m",
                Node("CONTROLLER", "name=throttle|linkedTo=throttle|engineID=sep"),
                Node("CONTROLLER", "name=rcs|linkedTo=rcs|thrusterTransformName=RCSthruster"),
                Node("TEMPLATE", "templateName=" + template));
            foreach (ConfigNode node in more) module.AddNode(node);
            return module;
        }

        private static ConfigNode Library(string name)
            => name == "installed" ? Node("EFFECTTEMPLATE", "templateName=installed", Plume("throttle", "0 0", "1 1")) : null;

        private static WaterfallPlumeModulePlan Plan(ConfigNode module) => WaterfallPlumePlan.ParseModule(module, null, Library);

        [Fact]
        public void AModuleWhoseTemplateIsNotInstalled_DrawsNothingInTheGame()
        {
            Assert.True(WaterfallPlumePlan.DrawsNothingInGame(Plan(Waterfall("not-there"))));
            Assert.False(WaterfallPlumePlan.DrawsNothingInGame(Plan(Waterfall("installed"))));
            // One effect that shows, or one the ghost leaves out for a reason of its own, is not "nothing".
            Assert.False(WaterfallPlumePlan.DrawsNothingInGame(Plan(Waterfall("not-there", Plume("throttle", "0 0", "1 1")))));
            Assert.False(WaterfallPlumePlan.DrawsNothingInGame(Plan(Waterfall("not-there", Node("EFFECT", "name=empty")))));
            Assert.False(WaterfallPlumePlan.DrawsNothingInGame(Plan(Node("MODULE", "name=ModuleWaterfallFX|moduleID=m"))));
            Assert.False(WaterfallPlumePlan.DrawsNothingInGame(null));
        }

        [Fact]
        public void OnlyAnEngineNoOtherWaterfallModuleDrives_IsFlameless()
        {
            var empty = new List<WaterfallPlumeModulePlan> { Plan(Waterfall("not-there")) };
            HashSet<int> Engines(List<WaterfallPlumeModulePlan> drawing, out HashSet<int> rcs)
            {
                var engines = new HashSet<int>();
                rcs = new HashSet<int>();
                WaterfallPlumePlan.CollectFlamelessModules(empty, drawing,
                    id => id == "sep" ? 1 : -1, name => name == "RCSthruster" ? 0 : -1, engines, rcs);
                return engines;
            }

            Assert.Equal(new[] { 1 }, Engines(new List<WaterfallPlumeModulePlan>(), out HashSet<int> noRcs));
            Assert.Equal(new[] { 0 }, noRcs);
            Assert.Empty(Engines(new List<WaterfallPlumeModulePlan> { Plan(Waterfall("installed")) }, out noRcs));
            Assert.Empty(noRcs);
        }

        [Fact]
        public void TheOldPartFlames_AreOfTheFirstEngineThatPlaysThem()
        {
            Assert.Equal(0, EngineFxBuilder.LegacyFxModuleIndex(new List<bool> { false, false }));
            Assert.Equal(1, EngineFxBuilder.LegacyFxModuleIndex(new List<bool> { true, false }));
            Assert.Equal(-1, EngineFxBuilder.LegacyFxModuleIndex(new List<bool> { true }));
            Assert.Equal(-1, EngineFxBuilder.LegacyFxModuleIndex(null));
        }

        // ----- the net -----

        private static ConfigNode CaughtBooster() => Node("VESSEL", "name=ship",
            Node("PART", "name=ship|persistentId=10|uid=110", Node("MODULE",
                "name=LHZNetController|hookRopePairs=21:0,22:1,23:2,99:3|animatedExtraHookIds=24|railPositions=21,22")),
            Node("PART", "name=hook|persistentId=21|uid=121", Node("MODULE",
                "name=LHZHookProbe|receiverId=10|sourceRootFlightId=121|receiverRootFlightId=110|captureState=Locked")),
            Node("PART", "name=hook|persistentId=22|uid=122", Node("MODULE",
                "name=LHZHookProbe|receiverId=0|sourceRootFlightId=0|receiverRootFlightId=0")),
            Node("PART", "name=other", Node("MODULE", "name=Other|receiverId=10|hookRopePairs=21:0")));

        [Fact]
        public void ACaughtBooster_KeepsHoldOfItsNet_UnderTheNewPartIds()
        {
            ConfigNode vessel = CaughtBooster();
            var pids = new Dictionary<uint, uint> { { 10, 1010 }, { 21, 1021 }, { 22, 1022 }, { 23, 1023 }, { 24, 1024 } };
            var uids = new Dictionary<uint, uint> { { 110, 2110 }, { 121, 2121 }, { 122, 2122 } };
            Assert.Equal(7, VesselSnapshotOps.RemapNetRecoveryIds(vessel, pids, uids));

            ConfigNode[] parts = vessel.GetNodes("PART");
            ConfigNode net = parts[0].GetNode("MODULE"), hook = parts[1].GetNode("MODULE");
            Assert.Equal("1021:0,1022:1,1023:2,99:3", net.GetValue("hookRopePairs"));
            Assert.Equal("1024", net.GetValue("animatedExtraHookIds"));
            Assert.Equal("21,22", net.GetValue("railPositions"));
            Assert.Equal("1010", hook.GetValue("receiverId"));
            Assert.Equal("2121", hook.GetValue("sourceRootFlightId"));
            Assert.Equal("2110", hook.GetValue("receiverRootFlightId"));
            // The other hooks hold nothing, and another mod's module keeps its values.
            Assert.Equal("0", parts[2].GetNode("MODULE").GetValue("receiverId"));
            Assert.Equal("10", parts[3].GetNode("MODULE").GetValue("receiverId"));
            Assert.Equal("21:0", parts[3].GetNode("MODULE").GetValue("hookRopePairs"));
        }

        [Fact]
        public void AShipWithoutTheNet_OrWithoutNewIds_IsLeftAlone()
        {
            var none = new Dictionary<uint, uint>();
            Assert.Equal(0, VesselSnapshotOps.RemapNetRecoveryIds(CaughtBooster(), none, none));
            Assert.Equal(0, VesselSnapshotOps.RemapNetRecoveryIds(null, none, none));
            Assert.Equal(0, VesselSnapshotOps.RemapNetRecoveryIds(Node("VESSEL", "name=s"), new Dictionary<uint, uint> { { 1, 2 } }, none));
        }
    }
}
