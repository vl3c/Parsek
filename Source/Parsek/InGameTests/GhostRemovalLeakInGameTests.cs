using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>PlaybackFidelity</c>: what a removed ghost leaves behind (todo
    /// GHOST-REMOVAL-LEAKS). Only a live scene can count Unity's materials or see whether a detached
    /// smoke trail still has the one it draws with. Both cells go through the production build and
    /// removal (<c>GhostPlaybackEngine.DestroyGhostResources</c>) and read no ownership type, so they
    /// also compile and red against a build from before the fix.
    /// </summary>
    public class GhostRemovalLeakInGameTests
    {
        private const int Cycles = 50;

        /// <summary>Half an asset per cycle: one leaked copy per ghost is 50 and reds, while a few
        /// assets stock makes meanwhile do not.</summary>
        private const int MaxGrowth = Cycles / 2;

        private const float LingerSeconds = 8f;

        /// <summary>One stock part per kind of copy; a name the install lacks is left out.</summary>
        private static readonly string[] CopyingParts =
        {
            "mk1pod.v2",        // colour changer, heat, flag
            "ionEngine",        // throttle heat animation
            "turboJet",         // nozzle heat, engine smoke
            "spotLight1",       // light lens
            "HeatShield1",      // ablator colour
            "noseCone",         // painted variant
            "avionicsNoseCone", // heat
            "mk1-3pod",         // flag, variant
            "fairingSize1",     // fairing
        };

        [InGameTest(Category = "PlaybackFidelity", Scene = GameScenes.FLIGHT,
            Description = "Building, showing and removing a ghost 50 times leaves no extra materials, meshes or textures in memory")]
        public IEnumerator FiftyRebuildsLeaveNoMaterialsBehind()
        {
            List<string> parts = CopyingParts.Where(n => PartLoader.getPartInfoByName(n)?.partPrefab != null).ToList();
            if (parts.Count < 5)
            {
                InGameAssert.Skip("needs at least 5 of the stock parts " + string.Join(", ", CopyingParts)
                    + "; loaded: " + parts.Count.ToString(CultureInfo.InvariantCulture));
                yield break;
            }

            var engine = new GhostPlaybackEngine(null);
            // The first builds fill the session caches (shared fairing materials, FX prefabs).
            for (int i = 0; i < 3; i++)
            {
                RebuildOnce(engine, parts);
                yield return null;
            }
            for (int i = 0; i < 5; i++) yield return null;

            Dictionary<string, int> materialsBefore = CountByName<Material>();
            int meshesBefore = Resources.FindObjectsOfTypeAll<Mesh>().Length;
            int texturesBefore = Resources.FindObjectsOfTypeAll<Texture>().Length;

            int glowMaterials = 0;
            for (int i = 0; i < Cycles; i++)
            {
                glowMaterials = RebuildOnce(engine, parts);
                yield return null;
            }
            for (int i = 0; i < 5; i++) yield return null;

            Dictionary<string, int> materialsAfter = CountByName<Material>();
            int materialGrowth = materialsAfter.Values.Sum() - materialsBefore.Values.Sum();
            int meshGrowth = Resources.FindObjectsOfTypeAll<Mesh>().Length - meshesBefore;
            int textureGrowth = Resources.FindObjectsOfTypeAll<Texture>().Length - texturesBefore;
            string grew = string.Join(", ", materialsAfter
                .Select(kv => new { kv.Key, Grew = kv.Value - (materialsBefore.TryGetValue(kv.Key, out int b) ? b : 0) })
                .Where(x => x.Grew > 0)
                .OrderByDescending(x => x.Grew)
                .Take(12)
                .Select(x => x.Key + "+" + x.Grew.ToString(CultureInfo.InvariantCulture)).ToArray());

            string summary = string.Format(CultureInfo.InvariantCulture,
                "GhostRebuildLeak: cycles={0} parts={1} glowMaterials={2} materials={3}->{4} materialGrowth={5} " +
                "meshGrowth={6} textureGrowth={7} grew=[{8}]",
                Cycles, parts.Count, glowMaterials, materialsBefore.Values.Sum(), materialsAfter.Values.Sum(),
                materialGrowth, meshGrowth, textureGrowth, grew);
            ParsekLog.Info("InGameTest", summary);

            InGameAssert.IsTrue(glowMaterials > 0,
                "the ghost made no material of its own, so the count proves nothing: " + summary);
            InGameAssert.IsTrue(materialGrowth <= MaxGrowth, "removed ghosts left materials behind: " + summary);
            InGameAssert.IsTrue(meshGrowth <= MaxGrowth, "removed ghosts left meshes behind: " + summary);
            InGameAssert.IsTrue(textureGrowth <= MaxGrowth, "removed ghosts left textures behind: " + summary);
        }

        [InGameTest(Category = "PlaybackFidelity", Scene = GameScenes.FLIGHT,
            Description = "Engine smoke left hanging after its ghost is removed keeps its faded material until it ends, then frees it")]
        public IEnumerator LingeringSmokeKeepsItsMaterialUntilItEnds()
        {
            var engine = new GhostPlaybackEngine(null);
            GhostPlaybackState state = null;
            GhostSmokeTrailFade fade = null;
            ParticleSystem smoke = null;
            string usedPart = null;
            try
            {
                foreach (string partName in SmokingEngineParts())
                {
                    state = Build(new List<string> { partName });
                    if (state != null && FindTintedSmoke(state, out fade, out smoke))
                    {
                        usedPart = partName;
                        break;
                    }
                    if (state != null) engine.DestroyGhostResources(state, lingerParticleSystems: false);
                    state = null;
                }
                if (usedPart == null)
                {
                    InGameAssert.Skip("no loaded engine part cloned a smoke trail with a tinted SmokeTrailControl");
                    yield break;
                }

                // Sea level on the home world: the first fade write gives the trail its own material.
                foreach (EngineGhostInfo info in state.engineInfos.Values) info.currentPower = 1f;
                state.lastInterpolatedBodyName = FlightGlobals.GetHomeBodyName();
                state.lastInterpolatedAltitude = 0.0;
                GhostPlaybackLogic.UpdateEngineSmokeTrailFades(state);
                Material tinted = fade.material;
                InGameAssert.IsTrue(tinted != null, "the fade on '" + usedPart + "' made no material");

                var emit = new ParticleSystem.EmitParams { startLifetime = 30f };
                smoke.Emit(emit, 10);
                yield return null;
                InGameAssert.IsTrue(smoke.particleCount > 0, "no live smoke on '" + usedPart + "' to leave behind");

                Renderer trail = fade.renderer;
                engine.DestroyGhostResources(state);
                state = null;
                for (int i = 0; i < 3; i++) yield return null;

                bool trailAlive = trail != null;
                bool materialAlive = tinted != null;
                bool stillDrawnWith = trailAlive && materialAlive && trail.sharedMaterial == tinted;
                ParsekLog.Info("InGameTest", "GhostSmokeLinger: part=" + usedPart + " trailAlive=" + trailAlive
                    + " materialAlive=" + materialAlive + " drawnWithIt=" + stillDrawnWith);
                InGameAssert.IsTrue(trailAlive, "the smoke of '" + usedPart + "' did not linger");
                InGameAssert.IsTrue(stillDrawnWith,
                    "the lingering smoke of '" + usedPart + "' lost its material with the ghost");

                float deadline = Time.time + LingerSeconds + 4f;
                while (trail != null && Time.time < deadline) yield return null;
                for (int i = 0; i < 3; i++) yield return null;
                ParsekLog.Info("InGameTest", "GhostSmokeLinger: ended trailGone=" + (trail == null)
                    + " materialFreed=" + (tinted == null));
                InGameAssert.IsTrue(trail == null, "the lingering smoke of '" + usedPart + "' never ended");
                InGameAssert.IsTrue(tinted == null, "the ended smoke of '" + usedPart + "' left its material behind");
            }
            finally
            {
                if (state != null) engine.DestroyGhostResources(state, lingerParticleSystems: false);
            }
        }

        /// <summary>One ghost built, shown, given its reentry glow and removed. Returns the number
        /// of glow materials it carried.</summary>
        private static int RebuildOnce(GhostPlaybackEngine engine, List<string> parts)
        {
            GhostPlaybackState state = Build(parts);
            InGameAssert.IsTrue(state != null, "the ghost did not build");
            try
            {
                state.reentryFxInfo = GhostVisualBuilder.TryBuildReentryFx(state.ghost, state.heatInfos, 0, "LeakProbe");
                return state.reentryFxInfo?.glowMaterials?.Count ?? 0;
            }
            finally
            {
                engine.DestroyGhostResources(state, lingerParticleSystems: false);
            }
        }

        private static GhostPlaybackState Build(List<string> parts)
        {
            double t0 = Planetarium.GetUniversalTime();
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "LeakProbe");
            for (int i = 0; i < parts.Count; i++)
            {
                ConfigNode part = snapshot.AddNode("PART");
                part.AddValue("name", parts[i]);
                part.AddValue("persistentId", (100000 + i * 1111).ToString(CultureInfo.InvariantCulture));
                part.AddValue("parent", "0");
                part.AddValue("position", "0," + (i * 3).ToString(CultureInfo.InvariantCulture) + ",0");
                part.AddValue("rotation", "0,0,0,1");
                part.AddValue("flag", "Squad/Flags/default");
            }
            var rec = new Recording
            {
                RecordingId = "leak-probe-" + System.Guid.NewGuid().ToString("N").Substring(0, 8),
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = "LeakProbe",
                VesselPersistentId = 100000u,
                ExplicitStartUT = t0,
                ExplicitEndUT = t0 + 100.0,
                GhostVisualSnapshot = snapshot.CreateCopy(),
                VesselSnapshot = snapshot.CreateCopy()
            };
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_LeakProbe");
            if (build == null || build.root == null) return null;
            var state = new GhostPlaybackState
            {
                vesselName = rec.VesselName,
                recordingId = rec.RecordingId,
                ghost = build.root
            };
            GhostPlaybackEngine.InitializeBuiltGhostVisuals(state, build, rec);
            GhostPlaybackEngine.ActivateGhostVisualsIfNeededForTesting(state);
            return state;
        }

        private static bool FindTintedSmoke(GhostPlaybackState state, out GhostSmokeTrailFade fade, out ParticleSystem smoke)
        {
            fade = null;
            smoke = null;
            if (state.engineInfos == null) return false;
            foreach (EngineGhostInfo info in state.engineInfos.Values)
            {
                foreach (GhostSmokeTrailFade f in info.smokeTrailFades)
                {
                    if (f?.renderer == null || string.IsNullOrEmpty(f.shaderColorName)) continue;
                    ParticleSystem ps = info.particleSystems.FirstOrDefault(
                        p => p != null && p.gameObject == f.renderer.gameObject);
                    if (ps == null) continue;
                    fade = f;
                    smoke = ps;
                    return true;
                }
            }
            return false;
        }

        private static List<string> SmokingEngineParts()
        {
            var names = new List<string> { "turboJet" };
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                if (names.Count >= 12) break;
                if (ap?.partPrefab != null && ap.partPrefab.FindModuleImplementing<ModuleEngines>() != null
                    && !names.Contains(ap.name))
                    names.Add(ap.name);
            }
            return names;
        }

        private static Dictionary<string, int> CountByName<T>() where T : Object
        {
            var counts = new Dictionary<string, int>();
            foreach (T asset in Resources.FindObjectsOfTypeAll<T>())
            {
                string name = asset.name ?? "";
                counts.TryGetValue(name, out int n);
                counts[name] = n + 1;
            }
            return counts;
        }
    }
}
