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

        // ------------------------------------------------------------- who sets a controller

        [Fact]
        public void OnABoosterOfTheMod_EveryCustomControllerIsKnown_AndItsEffectsAreDrawn()
        {
            WaterfallCustomInputs custom = WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Switch, Timer));
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(Waterfall(), null, null, null, custom);
            Assert.Equal(new[] { WaterfallPlumeInput.EngineMode, WaterfallPlumeInput.Rest, WaterfallPlumeInput.RunTime,
                WaterfallPlumeInput.Unmodelled }, plan.controllers.Select(c => c.input));
            Assert.Equal(new[] { "Outer", "Middle", "Center" }, plan.controllers[0].engineIds);
            // What reads the ship's speed is still left out.
            Assert.Equal(new[] { "EngineMode", "downVelocity", "engineStartup" }, plan.effects.Select(e => e.look.name));
            Assert.Single(plan.skipped);
        }

        // The switch looks for its controller on the part's first Waterfall module only, and a part has only
        // the modules it has.
        [Fact]
        public void AControllerNothingSets_StaysAtZero()
        {
            WaterfallPlumeInput rest = WaterfallPlumeInput.Rest, run = WaterfallPlumeInput.RunTime,
                mode = WaterfallPlumeInput.EngineMode, unknown = WaterfallPlumeInput.Unmodelled;
            WaterfallCustomInputs both = WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Switch, Timer));
            Assert.Equal(new[] { rest, rest, run, unknown }, Inputs(both, first: false));
            Assert.Equal(new[] { mode, rest, rest, unknown }, Inputs(WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Switch))));
            Assert.Equal(new[] { rest, rest, run, unknown }, Inputs(WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Timer))));
        }

        [Fact]
        public void OnAnyOtherPart_ACustomControllerStaysUnknown()
        {
            Assert.Null(WaterfallCustomInputs.Read(null));
            WaterfallCustomInputs none = WaterfallCustomInputs.Read(With(new ConfigNode("PART"), Node("MODULE", "name", "ModuleEnginesFX")));
            Assert.Null(none);
            WaterfallPlumeModulePlan plan = WaterfallPlumePlan.ParseModule(Waterfall(), null, null, null, none);
            Assert.Empty(plan.effects);
            Assert.All(plan.controllers, c => Assert.Equal(WaterfallPlumeInput.Unmodelled, c.input));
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

        [Fact]
        public void TheRunTime_CountsFromTheFirstIgnition_ThroughAShutdown_AndOnlyOnce()
        {
            var engine = new EngineGhostInfo();
            WaterfallPlumeSet set = SetOf(WaterfallPlumeInput.RunTime, null, engine);
            Assert.Equal(0f, Step(set, 1f));
            Assert.Equal(0f, Step(set, 1f));
            engine.currentPower = 0.4f;
            Assert.Equal(1f, Step(set, 1f));
            engine.currentPower = 0f;
            Assert.Equal(3f, Step(set, 2f));
            Assert.Equal(10f, Step(set, 50f));
            engine.currentPower = 1f;
            Assert.Equal(10f, Step(set, 1f));

            // A loop that starts again with the engine off counts again; a ghost that comes into view with
            // the engine running does not show the start.
            engine.currentPower = 0f;
            set.snap = true;
            Assert.Equal(0f, Step(set, 1f));
            engine.currentPower = 1f;
            set.snap = true;
            Assert.Equal(10f, Step(set, 1f));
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
