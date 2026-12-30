using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Starship Expansion Project's booster on a ghost: the flames of controllers its own modules set, and
    /// the engines the player took off. Configs in the shape of the mod's.
    /// </summary>
    [Collection("Sequential")]
    public class StarshipBoosterTests : IDisposable
    {
        public StarshipBoosterTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Node(string name, params string[] pairs)
        {
            var n = new ConfigNode(name);
            for (int i = 0; i < pairs.Length; i += 2) n.AddValue(pairs[i], pairs[i + 1]);
            return n;
        }

        private static ConfigNode With(ConfigNode node, params ConfigNode[] children)
        {
            foreach (ConfigNode child in children) node.AddNode(child);
            return node;
        }

        private static ConfigNode Effect(string controller) => With(Node("EFFECT", "name", controller, "parentName", "thrust"),
            Node("MODEL", "path", "Waterfall/FX/fx-cylinder"),
            With(Node("FLOATMODIFIER", "name", "m", "controllerName", controller, "transformName", "Cylinder",
                "floatName", "_Brightness", "combinationType", "SUBTRACT"), Node("floatCurve", "key", "0 0 0 0", "key", "1 10 0 0")));

        private static ConfigNode Waterfall() => With(Node("MODULE", "name", "ModuleWaterfallFX", "moduleID", "cluster"),
            Node("CUSTOMPUSHCONTROLLER", "name", "EngineMode"),
            Node("CONTROLLER", "name", "downVelocity", "linkedTo", "custom"),
            Node("CONTROLLER", "name", "engineStartup", "linkedTo", "custom"),
            Node("CONTROLLER", "name", "fall", "linkedTo", "velocity"),
            Effect("EngineMode"), Effect("downVelocity"), Effect("engineStartup"), Effect("fall"));

        private static readonly ConfigNode Switch = Node("MODULE", "name", WaterfallCustomInputs.EngineSwitchModuleName,
            "WaterfallControllerName", "EngineMode", "EngineID", "Outer", "EngineID", "Middle", "EngineID", "Center");
        private static readonly ConfigNode Timer = Node("MODULE", "name", WaterfallCustomInputs.StartupTimerModuleName);

        private static WaterfallPlumeInput[] Inputs(WaterfallCustomInputs custom, bool first = true)
            => WaterfallPlumePlan.ParseModule(Waterfall(), null, null, null, custom, first).controllers.Select(c => c.input).ToArray();

        // ------------------------------------------------------------- copied templates

        // Module Manager's "+TEMPLATE": the copy keeps the first one's values and has its own behind them.
        private static ConfigNode Copied(params string[] own) => Node("TEMPLATE", new[] {
            "templateName", "Full", "overrideParentTransform", "Engine_1", "position", "0,0,0.01",
            "rotation", "0,0,0", "scale", "0.66,0.66,0.66" }.Concat(own).ToArray());

        [Fact]
        public void ACopiedTemplate_HasItsOwnNameAndPlace_NotThoseOfTheOneItWasCopiedFrom()
        {
            ConfigNode module = With(Node("MODULE", "name", "ModuleWaterfallFX", "moduleID", "cluster"),
                Node("CONTROLLER", "name", "throttle", "linkedTo", "throttle"),
                Copied(), Copied("overrideParentTransform", "Engine_2"),
                Copied("templateName", "Glow", "overrideParentTransform", "Engine_1", "rotation", "180, 0, 0"));
            ConfigNode Library(string name) => name == "Full" || name == "Glow"
                ? With(Node("EFFECTTEMPLATE", "templateName", name), Effect("throttle")) : null;

            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(module, null, Library);

            Assert.Equal(new[] { ("Full", "Engine_1", 0f), ("Full", "Engine_2", 0f), ("Glow", "Engine_1", 180f) },
                plan.effects.Select(e => (e.look.templateName,
                    WaterfallLightFxPlan.ResolveLiveParentName(e.look, Library), e.look.templateRotation.x)));
            Assert.All(plan.effects, e => Assert.Equal((0.01f, 0.66f), (e.look.templatePosition.z, e.look.templateScale.x)));
        }

        [Fact]
        public void TheLastOfARepeatedValueCounts_AndNoneIsNull()
        {
            Assert.Equal("b", WaterfallLightFxPlan.LastValue(Node("TEMPLATE", "k", "a", "k", "b"), "k"));
            Assert.Null(WaterfallLightFxPlan.LastValue(Node("TEMPLATE"), "k"));
            Assert.Null(WaterfallLightFxPlan.LastValue(null, "k"));
        }

        // ------------------------------------------------------------- who sets a controller

        [Fact]
        public void OnABoosterOfTheMod_EveryCustomControllerIsKnown_AndItsEffectsAreDrawn()
        {
            WaterfallCustomInputs custom = WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Switch, Timer));
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(Waterfall(), null, null, null, custom);
            Assert.Equal(new[] { WaterfallPlumeInput.EngineMode, WaterfallPlumeInput.Rest, WaterfallPlumeInput.RunTime,
                WaterfallPlumeInput.Speed }, plan.controllers.Select(c => c.input));
            Assert.Equal(new[] { "Outer", "Middle", "Center" }, plan.controllers[0].engineIds);
            Assert.Equal(new[] { "EngineMode", "downVelocity", "engineStartup", "fall" }, plan.effects.Select(e => e.look.name));
            Assert.Empty(plan.skipped);
        }

        // The switch looks for its controller on the part's first Waterfall module only, and a part has only
        // the modules it has.
        [Fact]
        public void AControllerNothingSets_StaysAtZero()
        {
            WaterfallPlumeInput rest = WaterfallPlumeInput.Rest, run = WaterfallPlumeInput.RunTime,
                mode = WaterfallPlumeInput.EngineMode, speed = WaterfallPlumeInput.Speed;
            WaterfallCustomInputs both = WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Switch, Timer));
            Assert.Equal(new[] { rest, rest, run, speed }, Inputs(both, first: false));
            Assert.Equal(new[] { mode, rest, rest, speed }, Inputs(WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Switch))));
            Assert.Equal(new[] { rest, rest, run, speed }, Inputs(WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Timer))));
        }

        [Fact]
        public void OnAnyOtherPart_ACustomControllerStaysUnknown()
        {
            Assert.Null(WaterfallCustomInputs.Read(null));
            WaterfallCustomInputs none = WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Node("MODULE", "name", "ModuleEnginesFX")));
            Assert.Null(none);
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(Waterfall(), null, null, null, none);
            Assert.Equal("fall", Assert.Single(plan.effects).look.name);
            Assert.Equal(new[] { WaterfallPlumeInput.Unmodelled, WaterfallPlumeInput.Unmodelled, WaterfallPlumeInput.Unmodelled,
                WaterfallPlumeInput.Speed }, plan.controllers.Select(c => c.input));
        }

        // ------------------------------------------------------------- what they read in flight

        private static WaterfallPlumeSet SetOf(WaterfallPlumeInput input, params EngineGhostInfo[] engines) => new WaterfallPlumeSet
        {
            plan = new WaterfallPlumeModulePlan(),
            controllers = new[]
            {
                new WaterfallPlumeController { plan = new WaterfallControllerPlan { input = input }, engines = engines },
            },
        };

        private static float Step(WaterfallPlumeSet set, float dt)
        {
            WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = dt });
            return set.controllers[0].values[0];
        }

        // The ring fires as the booster drops the ship, so the booster's recording often begins with it lit:
        // the count is read from the recorded first ignition, not from when the ghost appears.
        [Fact]
        public void TheRunTime_IsReadFromTheRecordedFirstIgnition()
        {
            var engine = new EngineGhostInfo();
            WaterfallPlumeSet set = SetOf(WaterfallPlumeInput.RunTime, null, engine);
            float At(double ut)
            {
                WaterfallPlumeEval.Update(set, new WaterfallPlumeFrame { deltaTime = 0.02f, ut = ut });
                return set.controllers[0].values[0];
            }
            PartEvent Event(double ut, bool on) => new PartEvent
            {
                ut = ut, value = on ? 1f : 0f, eventType = on ? PartEventType.EngineIgnited : PartEventType.EngineShutdown,
            };
            void Happens(double ut, bool on, bool atSplit = false, double rowStart = 100.0)
                => engine.edge = GhostPlaybackLogic.StepEngineEdge(engine.edge, on, Event(ut, on), rowStart, atSplit);

            Assert.Equal(0f, At(105));
            Happens(100, false);
            Happens(110, true);
            Assert.Equal(1f, At(111));
            Happens(112, false);
            Assert.Equal(4f, At(114));
            Happens(115, true);
            Assert.Equal(6f, At(116));
            Assert.Equal(10f, At(500));

            // Lit as the recording begins at a split: from there. Burning already when it began: over.
            engine.edge = GhostEngineEdge.Unknown;
            Happens(100, true, atSplit: true);
            Assert.Equal(2f, At(102));
            engine.edge = GhostEngineEdge.Unknown;
            Happens(100, true);
            Happens(101, false);
            Happens(102, true);
            Assert.Equal(10f, At(103));
        }

        [Fact]
        public void ARingWhoseFlameEndsByItself_IsPhotographedWhileItShows_AndKeepsItsStartTimes()
        {
            var part = With(new ConfigNode("PART"), Timer);
            ConfigNode ring = With(Node("MODULE", "name", "ModuleWaterfallFX", "moduleID", "HSR"),
                Node("CONTROLLER", "name", "engineStartup", "linkedTo", "custom"), Effect("engineStartup"));
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(ring, null, null, null, WaterfallCustomInputs.Read(part));
            Assert.Equal(1f, WaterfallPlumePlan.IgnitionPlumeSeconds(new[] { plan }));
            Assert.True(GhostWaterfallPlumes.From(new List<WaterfallPlumeSet> { SetOf(WaterfallPlumeInput.RunTime) }).usesEngineEvents);
        }

        [Fact]
        public void TheEngineMode_IsTheFirstEngineOfTheListThatRuns_AndStaysWithAllOff()
        {
            var engines = new[] { new EngineGhostInfo(), new EngineGhostInfo(), new EngineGhostInfo() };
            WaterfallPlumeSet set = SetOf(WaterfallPlumeInput.EngineMode, engines);
            foreach (EngineGhostInfo e in engines) e.currentPower = 1f;
            Assert.Equal(0f, Step(set, 0.02f));
            engines[0].currentPower = 0f;
            Assert.Equal(0.5f, Step(set, 0.02f));
            engines[1].currentPower = 0f;
            Assert.Equal(1f, Step(set, 0.02f));
            engines[2].currentPower = 0f;
            Assert.Equal(1f, Step(set, 0.02f));
            engines[0].currentPower = 1f;
            Assert.Equal(0f, Step(set, 0.02f));
        }

        // ------------------------------------------------------------- engines taken off

        private static ConfigNode Cluster() => With(new ConfigNode("PART"),
            With(Node("MODULE", "name", GhostMeshSwitches.StarshipEngineSet),
                With(Node("CUSTOMSELECTABLE", "name", "Covers"),
                    Node("ITEM", "name", "Cover", "transformName", "RB Skirt"),
                    Node("ITEM", "transformName", "Engine Numbers"),
                    Node("ITEM", "name", "Plug", "transformName", "PlugMesh", "invertTransformState", "true")),
                Node("ENGINESET", "name", "Outer", "transformName", "RB"),
                Node("ENGINESET", "name", "Old", "transformName", "RC_9"),
                Node("ENGINETYPE", "name", "all", "engineSetName", "Outer", "customSelectableName", "Covers")));

        private static ConfigNode SavedCluster(string activeType = "0") => With(new ConfigNode("PART"),
            With(Node("MODULE", "name", GhostMeshSwitches.StarshipEngineSet, "activeEngineType", activeType),
                With(Node("State", "version", "3"),
                    Node("Keys", "key", "Covers", "key", "Outer", "key", "Old"),
                    With(new ConfigNode("Values"),
                        Node("ValueType", "Cover", "False", "Engine Numbers", "True", "Plug", "True"),
                        Node("ValueType", "RB_0", "True", "RB_1", "False"),
                        Node("ValueType", "RC_9_0", "True")))));

        private static (List<string> hidden, List<string> shown) Split(ConfigNode saved)
        {
            MeshSwitchRule rule = Assert.Single(GhostMeshSwitches.Resolve(Cluster(), saved).Meshes);
            Assert.True(rule.EveryMatch);
            rule.Split(_ => true, out List<string> hidden, out List<string> shown);
            return (hidden, shown);
        }

        [Fact]
        public void EnginesAndCoversTakenOffInTheEditor_AreHidden()
        {
            (List<string> hidden, List<string> shown) = Split(SavedCluster());
            Assert.Equal(new[] { "RB Skirt", "PlugMesh", "RB_1", "RC_9_0" }, hidden);
            Assert.Equal(new[] { "Engine Numbers", "RB_0" }, shown);
            // A type the config no longer has hides nothing by itself.
            Assert.Contains("RC_9_0", Split(SavedCluster("7")).shown);
        }

        [Fact]
        public void AClusterWithNothingSaved_KeepsAllItsEngines()
        {
            Assert.Empty(GhostMeshSwitches.Resolve(Cluster(), new ConfigNode("PART")).Meshes);
            Assert.Empty(GhostMeshSwitches.Resolve(Cluster(), null).Meshes);
        }
    }
}
