using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using static Parsek.InGameTests.B9AeroPartGhostTests;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// SmokeScreen's plumes on ghosts, over every loaded engine that has one (todo
    /// REALPLUME-SUPPORT): the ghost's own reading of each node against the mod's own classes, and the
    /// particles it draws. Each cell skips when no loaded part has such a plume.
    /// </summary>
    public class SmokeScreenPlumeGhostTests
    {
        private const string Category = "SmokeScreenPlumes";

        /// <summary>The node's curves and whether each adds up (ModelMultiShurikenPersistFX.OnLoad, 2.9.1.0).</summary>
        private static readonly (string name, bool additive)[] Curves =
        {
            ("emission", false), ("energy", false), ("speed", false), ("grow", true), ("scale", false),
            ("size", false), ("offset", true), ("force", true), ("logGrow", true), ("linGrow", true),
            ("logGrowScale", false), ("saturationMult", false), ("brightnessMult", false), ("alphaMult", false),
            ("initalVelocityOffsetMaxRadius", true), ("sizeClamp", true), ("randConeEmit", true),
            ("vRandPosOffset", true), ("vPosOffset", true), ("xyForce", false), ("zForce", false),
        };

        private static List<ConfigNode> PlumeNodes(Part prefab)
        {
            var nodes = new List<ConfigNode>();
            foreach (ConfigNode group in prefab.partInfo.partConfig.GetNode("EFFECTS").GetNodes())
                nodes.AddRange(group.GetNodes(GhostSmokeScreenPlume.NodeType));
            return nodes;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every curve of every SmokeScreen plume reads the same on the ghost as in SmokeScreen's own code")]
        public void EveryCurveReadsAsSmokeScreensOwn()
        {
            Type real = LoadedMods.Find(GhostSmokeScreenSettings.AssemblyName)?.assembly.GetType("MultiInputCurve");
            if (real == null) InGameAssert.Skip("SmokeScreen is not loaded");
            ConstructorInfo make = real.GetConstructor(new[] { typeof(string), typeof(bool) });
            MethodInfo load = real.GetMethod("Load", new[] { typeof(ConfigNode) });
            MethodInfo read = real.GetMethod("Value", new[] { typeof(float[]) });
            InGameAssert.IsTrue(make != null && load != null && read != null, "MultiInputCurve has changed its members");

            var samples = new List<GhostSmokeScreenInputs>();
            foreach (float power in new[] { 0.05f, 0.5f, 1f })
                foreach (float density in new[] { 0f, 0.001f, 0.03f, 0.4f, 1.2f })
                    foreach (float mach in new[] { 0f, 1.1f, 4f })
                        samples.Add(new GhostSmokeScreenInputs
                        {
                            power = power, density = density, mach = mach, partTemperature = 288f, externalTemperature = 288f
                        });
            int compared = 0;
            OnEveryPart("curves", HasSmokeScreenEngine, prefab =>
            {
                foreach (ConfigNode node in PlumeNodes(prefab))
                    foreach ((string name, bool additive) in Curves)
                    {
                        if (!node.HasValue(name) && !node.HasNode(name)) continue;
                        object theirs = make.Invoke(new object[] { name, additive });
                        load.Invoke(theirs, new object[] { node });
                        var ours = new GhostSmokeScreenCurve(node, name, additive);
                        foreach (GhostSmokeScreenInputs at in samples)
                        {
                            var inputs = new float[GhostSmokeScreenInputs.Count];
                            for (int i = 0; i < inputs.Length; i++) inputs[i] = at.At(i);
                            float want = (float)read.Invoke(theirs, new object[] { inputs }), got = ours.Value(at);
                            compared++;
                            if (Math.Abs(want - got) > 0.002f * Math.Max(1f, Math.Abs(want)))
                                return string.Format(CultureInfo.InvariantCulture,
                                    "'{0}' of {1} reads {2:R}, SmokeScreen {3:R}, at power {4} density {5} mach {6}",
                                    name, node.GetValue("modelName"), got, want, at.power, at.density, at.mach);
                        }
                    }
                return null;
            }, Category);
            ParsekLog.Info("TestRunner", $"{Category} curves: compared={compared}");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every engine with SmokeScreen plumes lights them on its ghost")]
        public void EveryEngineLightsItsPlumes()
            => OnEveryPart("plumes", HasSmokeScreenEngine, prefab => LitPlumeProblem(prefab, Category), Category);

        /// <summary>Ghosts of up to twelve plumes that colour each particle, lit at full power.</summary>
        private static List<(string part, GameObject root, GhostSmokeScreenEmitter emitter)> LightRecolouredPlumes()
        {
            var subjects = new List<(string part, GameObject root, GhostSmokeScreenEmitter emitter)>();
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                if (subjects.Count >= 12) break;
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null || ap.partConfig == null || !HasSmokeScreenEngine(prefab)) continue;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 10.0, PartEventType.EngineIgnited, 1f);
                GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_Plume");
                if (build?.root == null) continue;
                // A ghost is built switched off, and an emitter on a switched-off object never runs.
                build.root.SetActive(true);
                var state = new GhostPlaybackState { ghost = build.root, vesselName = rec.VesselName };
                GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, build);
                Play(rec, state, t0 + 11.0);
                int before = subjects.Count;
                foreach (GhostSmokeScreenEmitter e in build.root.GetComponentsInChildren<GhostSmokeScreenEmitter>())
                    if (e.RecoloursEachParticle && e.emitter.emit && e.emitter.maxEnergy > 0.02f && e.emitter.minEmission > 0)
                        subjects.Add((ap.name, build.root, e));
                if (subjects.Count == before) UnityEngine.Object.Destroy(build.root);
            }
            if (subjects.Count == 0) InGameAssert.Skip("no loaded engine has a recoloured SmokeScreen plume");
            return subjects;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The particles of a recoloured plume carry the model's colours with the node's multipliers, within the size limit")]
        public IEnumerator ParticlesCarryTheNodesColourAndSize()
        {
            List<(string part, GameObject root, GhostSmokeScreenEmitter emitter)> subjects = LightRecolouredPlumes();
            for (int frame = 0; frame < 20; frame++) yield return null;

            var wrong = new List<string>();
            int drawn = 0;
            foreach ((string part, GameObject _, GhostSmokeScreenEmitter e) in subjects)
            {
                string problem = e.DescribeWrongParticle(out int particles);
                drawn += particles;
                if (problem != null) wrong.Add($"{part} '{e.instance.name}': {problem}");
            }
            foreach (var s in subjects) if (s.root != null) UnityEngine.Object.Destroy(s.root);
            ParsekLog.Info("TestRunner", $"{Category} particles: plumes={subjects.Count} drawn={drawn} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{Category} particles wrong: {line}");
            InGameAssert.IsTrue(drawn > 0, "no plume drew a particle");
            InGameAssert.IsTrue(wrong.Count == 0, $"{wrong.Count} plumes are wrong, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Over SmokeScreen's particle limit the plumes of all ghosts are thinned together, as SmokeScreen thins real ones")]
        public IEnumerator PlumesAreThinnedOverTheLimit()
        {
            List<(string part, GameObject root, GhostSmokeScreenEmitter emitter)> subjects = LightRecolouredPlumes();
            var all = new List<GhostSmokeScreenEmitter>();
            foreach (GameObject root in subjects.Select(x => x.root).Distinct())
                all.AddRange(root.GetComponentsInChildren<GhostSmokeScreenEmitter>());
            foreach (GhostSmokeScreenEmitter e in all) e.settings.particleLimit = int.MaxValue;
            for (int frame = 0; frame < 60; frame++) yield return null;
            // Small plumes are never thinned, so only the large ones are measured.
            List<GhostSmokeScreenEmitter> large =
                all.Where(e => e.ParticleCount > 3 * GhostSmokeScreenThinning.Floor).ToList();
            int full = large.Sum(e => e.ParticleCount), limit = Math.Max(1, full / 3), drawn = 0;
            foreach (GhostSmokeScreenEmitter e in all) e.settings.particleLimit = limit;
            for (int frame = 0; frame < 60; frame++) yield return null;
            const int measured = 20;
            for (int frame = 0; frame < measured; frame++)
            {
                drawn += large.Sum(e => e.ParticleCount);
                yield return null;
            }
            drawn /= measured;
            foreach (var x in subjects) if (x.root != null) UnityEngine.Object.Destroy(x.root);
            ParsekLog.Info("TestRunner",
                $"{Category} thinned: plumes={all.Count} large={large.Count} full={full} limit={limit} drawn={drawn}");
            if (large.Count == 0) InGameAssert.Skip("no loaded plume is large enough to be thinned");
            InGameAssert.IsTrue(drawn > 0 && drawn < full * 3 / 4,
                $"{drawn} particles are drawn at a limit of {limit}, {full} without one");
        }
    }
}
