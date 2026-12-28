using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Paint changed in flight (todo TEXTURES-UNLIMITED-SUPPORT). A ghost repainted by the event must look like
    /// one built in the new paint, material by material, and like the built one again when its events start
    /// over; and the recorder must write one event for each finished repaint of the ship flown.
    /// </summary>
    public class RepaintInGameTests
    {
        private const string GhostCategory = "RepaintGhost";
        private const string RecordingCategory = "RepaintRecording";
        private const int PartsPerRole = 3;
        private const uint Pid = ModPartModuleGhostTests.PartPid;

        // What puts materials of its own on a ghost's part, each with a different writer; null: none of them.
        private static readonly string[] Roles =
        {
            null, "ModuleEnginesFX", "ModuleLight", "ModuleColorChanger", "ModuleAnimateHeat", "FlagDecal",
            "ModuleDeployableSolarPanel", "ModuleParachute", "ModuleRCSFX", TexturesUnlimitedPaint.VariantModule,
        };

        [InGameTest(Category = GhostCategory, Scene = GameScenes.FLIGHT,
            Description = "A ghost part repainted in flight looks like one built in that paint, and like the old one after a restart")]
        public IEnumerator ARepaintedGhostLooksLikeOneBuiltInThePaint()
        {
            var taken = new int[Roles.Length];
            var problems = new List<string>();
            int parts = 0, repainted = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null || ap.partConfig == null) continue;
                List<string> names = ModPartModulePoll.ModuleNames(prefab);
                if (!names.Exists(PartParityPaintRules.Paints)) continue;
                int role = Array.FindIndex(Roles, 1, r => names.Contains(r) && taken[Array.IndexOf(Roles, r)] < PartsPerRole);
                if (role < 0) role = 0;
                if (taken[role] >= PartsPerRole) continue;
                List<PartParitySkinOption> options = PartParityPaintRules.EnumerateOptions(ap.partConfig, 1,
                    set => TexturesUnlimitedPaint.InstallHasSet(prefab, set));
                if (options.Count == 0) continue;
                taken[role]++;
                parts++;
                if (Compare(prefab, options[0], problems)) repainted++;
                yield return null;
            }
            if (parts == 0) InGameAssert.Skip("no loaded part can be painted");
            ParsekLog.Info("TestRunner", "Repaint cell: parts=" + parts.ToString(CultureInfo.InvariantCulture)
                + " repainted=" + repainted.ToString(CultureInfo.InvariantCulture)
                + " problems=" + problems.Count.ToString(CultureInfo.InvariantCulture));
            InGameAssert.IsTrue(problems.Count == 0, string.Join(" | ", problems.GetRange(0, Math.Min(12, problems.Count)).ToArray()));
            InGameAssert.IsTrue(repainted == parts, "every part's look changes with the paint");
        }

        // True when the paint changes the part's look at all.
        private static bool Compare(Part prefab, PartParitySkinOption paint, List<string> problems)
        {
            double t0 = Planetarium.GetUniversalTime();
            Recording plain = RecordingOf(prefab, paint, t0, painted: false);
            Recording loud = RecordingOf(prefab, paint, t0, painted: true);
            Recording changed = RecordingOf(prefab, paint, t0, painted: false);
            changed.PartEvents.Add(new PartEvent
            {
                ut = t0 + 10.0, partPersistentId = Pid, eventType = PartEventType.PartRepainted,
                partName = PartPaint.TextOf(loud.GhostVisualSnapshot.GetNode("PART")),
            });
            string name = prefab.partInfo.name;
            bool differs = false;
            ModPartModuleGhostTests.WithGhost(plain, plainState =>
                ModPartModuleGhostTests.WithGhost(loud, loudState =>
                    ModPartModuleGhostTests.WithGhost(changed, state =>
                    {
                        state.SetDecoupleSnapshot(changed.GhostVisualSnapshot);
                        double late = t0 + 20.0;
                        ModPartModuleGhostTests.Play(plain, plainState, late);
                        ModPartModuleGhostTests.Play(loud, loudState, late);
                        ModPartModuleGhostTests.Play(changed, state, t0 + 6.0);
                        ModPartModuleGhostTests.Play(changed, state, late);
                        var unpainted = new List<string>();
                        Differences(plainState, loudState, name, unpainted);
                        differs = unpainted.Count > 0;
                        Differences(loudState, state, name + " repainted", problems);
                        GhostPlaybackLogic.RestoreBuiltPaint(state);
                        Differences(plainState, state, name + " restarted", problems);
                    })));
            return differs;
        }

        private static Recording RecordingOf(Part prefab, PartParitySkinOption paint, double t0, bool painted)
        {
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0);
            ConfigNode part = rec.GhostVisualSnapshot.GetNode("PART");
            foreach (PartModule module in prefab.Modules)
            {
                if (module == null || (!PartParityPaintRules.Paints(module.moduleName)
                        && module.moduleName != ProceduralPartShape.PartModuleName
                        && module.moduleName != TexturesUnlimitedPaint.StockVariantModule)) continue;
                ConfigNode saved = part.AddNode("MODULE");
                saved.AddValue("name", module.moduleName);
                // Both on the painted variant: another one may show other meshes, which a repaint leaves alone.
                if (module.moduleName == TexturesUnlimitedPaint.StockVariantModule && paint.PaintedVariant != null)
                    saved.AddValue("selectedVariant", paint.PaintedVariant);
            }
            if (paint.PaintedVariant != null) part.AddValue("moduleVariantName", paint.PaintedVariant);
            if (painted) InGameAssert.IsTrue(PartParityPaintRules.Author(part, paint), prefab.partInfo.name + " takes no paint");
            // Lit and hot before the repaint, so its own materials hold more than the paint.
            ModPartModuleGhostTests.AddEvent(rec, t0 + 5.0, PartEventType.LightOn);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 5.0, PartEventType.ThermalAnimationHot, 1f);
            return rec;
        }

        private static void Differences(GhostPlaybackState wanted, GhostPlaybackState got, string what, List<string> problems)
        {
            Dictionary<string, Renderer> a = MeshesOf(wanted), b = MeshesOf(got);
            foreach (KeyValuePair<string, Renderer> mesh in a)
            {
                // Particles and trails are no part of the paint.
                if (!(mesh.Value is MeshRenderer) && !(mesh.Value is SkinnedMeshRenderer)) continue;
                if (!b.TryGetValue(mesh.Key, out Renderer other))
                {
                    problems.Add(what + " has no mesh " + mesh.Key);
                    continue;
                }
                Material[] m = mesh.Value.sharedMaterials, n = other.sharedMaterials;
                if (m.Length != n.Length) problems.Add(what + " " + mesh.Key + " materials=" + n.Length);
                for (int i = 0; i < m.Length && i < n.Length; i++)
                {
                    string difference = DifferenceOf(m[i], n[i]);
                    if (difference != null) problems.Add(what + " " + mesh.Key + " " + difference);
                }
            }
        }

        private static Dictionary<string, Renderer> MeshesOf(GhostPlaybackState state)
            => GhostVisualBuilder.RenderersByPlace(GhostVisualBuilder.FindGhostPartTransform(state.ghost, Pid));

        private static string DifferenceOf(Material wanted, Material got)
        {
            if (wanted == got) return null;
            if (wanted == null || got == null) return "one has no material";
            Shader shader = wanted.shader;
            if (shader != got.shader) return "shader " + got.shader.name + ", not " + shader.name;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if (!GhostVisualBuilder.SameProperty(wanted, got, shader.GetPropertyName(i), shader.GetPropertyType(i)))
                    return shader.GetPropertyName(i);
            if (wanted.renderQueue != got.renderQueue) return "renderQueue";
            return new HashSet<string>(wanted.shaderKeywords).SetEquals(got.shaderKeywords) ? null : "keywords";
        }

        /// <summary>Needs a recording in progress on a ship with a painted part: the test paints every such part
        /// twice through the mod's own methods, the first time as with a dragged colour slider. The ship keeps
        /// the last paint, for the replay the lane watches.</summary>
        [InGameTest(Category = RecordingCategory, Scene = GameScenes.FLIGHT,
            Description = "Each finished repaint of a ship being recorded becomes one event with the paint it ended in")]
        public IEnumerator EachFinishedRepaintIsOneEvent()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            FlightRecorder recorder = flight?.ActiveRecorderForSerialization;
            if (flight == null || !flight.IsRecording || recorder == null) InGameAssert.Skip("no recording in progress");
            var modules = new List<PartModule>();
            foreach (Part part in FlightGlobals.ActiveVessel.parts)
                foreach (PartModule module in part.Modules)
                    if (module != null && module.moduleName == TexturesUnlimitedPaint.SwitchModule) modules.Add(module);
            if (modules.Count == 0) InGameAssert.Skip("the ship has no part with a texture switch");

            // What was there before settles first: the recorder may still write a difference to the snapshot.
            yield return new WaitForSeconds(2f);
            InGameAssert.AreEqual(0, Repaints(recorder, null).Count, "an unpainted ship writes nothing");
            foreach (PartModule module in modules)
                ModMembers.Call(module, "enableTextureSet", LastSetOf(module), false, true);
            for (int step = 0; step <= 20; step++)
            {
                foreach (PartModule module in modules) Colour(module, step / 20f, 1f - step / 20f, 1f);
                yield return new WaitForSeconds(0.05f);
            }
            yield return new WaitForSeconds(2f);
            Check(recorder, modules, 1);
            foreach (PartModule module in modules) Colour(module, 1f, 0.9f, 0f);
            yield return new WaitForSeconds(2f);
            Check(recorder, modules, 2);
        }

        private static void Check(FlightRecorder recorder, List<PartModule> modules, int repaints)
        {
            foreach (PartModule module in modules)
            {
                List<PartEvent> events = Repaints(recorder, module.part);
                string name = module.part.partInfo.name;
                InGameAssert.AreEqual(repaints, events.Count, name + ": one event for each finished repaint");
                string text = events[events.Count - 1].partName;
                InGameAssert.IsTrue(text.Contains((string)module.Fields[TexturesUnlimitedPaint.SwitchSetKey].GetValue(module))
                    && text.Contains((string)module.Fields[TexturesUnlimitedPaint.ColoursKey].GetValue(module)),
                    name + ": the event holds the paint it ended in: " + text);
            }
        }

        private static List<PartEvent> Repaints(FlightRecorder recorder, Part part)
            => recorder.PartEvents.FindAll(e => e.eventType == PartEventType.PartRepainted
                && (part == null || e.partPersistentId == part.persistentId));

        private static string LastSetOf(PartModule module)
        {
            var sets = (Array)ModMembers.Get(ModMembers.Get(module, TexturesUnlimitedPaint.SetListField),
                TexturesUnlimitedPaint.SetListField);
            return (string)ModMembers.Get(sets.GetValue(sets.Length - 1), "name");
        }

        private static void Colour(PartModule module, float r, float g, float b)
        {
            Type colour = ModMembers.FieldOf(ModMembers.Get(module, TexturesUnlimitedPaint.SetListField).GetType(),
                "customColors").FieldType.GetElementType();
            string saved = string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R},0.5,0,1", r, g, b);
            Array colours = Array.CreateInstance(colour, 3);
            for (int i = 0; i < 3; i++) colours.SetValue(Activator.CreateInstance(colour, saved), i);
            ModMembers.Call(module, "setSectionColors", "", colours);
        }
    }
}
