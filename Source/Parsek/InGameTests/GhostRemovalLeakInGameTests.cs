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
    /// smoke trail still has the one it draws with. The cells go through the production build and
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

        private const string FairingPart = "fairingSize1";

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
            FairingPart,        // fairing shell panels (meshes)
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
                RebuildOnce(engine, parts, out _);
                yield return null;
            }
            for (int i = 0; i < 5; i++) yield return null;

            Dictionary<string, int> materialsBefore = CountByName<Material>();
            int meshesBefore = Resources.FindObjectsOfTypeAll<Mesh>().Length;
            int texturesBefore = Resources.FindObjectsOfTypeAll<Texture>().Length;

            int glowMaterials = 0;
            int shellMeshes = 0;
            for (int i = 0; i < Cycles; i++)
            {
                glowMaterials = RebuildOnce(engine, parts, out shellMeshes);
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
                "GhostRebuildLeak: cycles={0} parts={1} glowMaterials={2} shellMeshes={3} materials={4}->{5} " +
                "materialGrowth={6} meshGrowth={7} textureGrowth={8} grew=[{9}]",
                Cycles, parts.Count, glowMaterials, shellMeshes, materialsBefore.Values.Sum(), materialsAfter.Values.Sum(),
                materialGrowth, meshGrowth, textureGrowth, grew);
            ParsekLog.Info("InGameTest", summary);

            InGameAssert.IsTrue(glowMaterials > 0,
                "the ghost made no material of its own, so the count proves nothing: " + summary);
            if (parts.Contains(FairingPart))
                InGameAssert.IsTrue(shellMeshes * Cycles > MaxGrowth,
                    "the ghost's fairing has no shell, so the mesh count proves nothing: " + summary);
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

        [InGameTest(Category = "PlaybackFidelity", Scene = GameScenes.FLIGHT,
            Description = "A part a ghost kerbal holds frees its own materials when the hold ends, and keeps them while it is drawn")]
        public IEnumerator HeldPartFreesItsMaterialsWhenItEnds()
        {
            var engine = new GhostPlaybackEngine(null);
            GhostPlaybackState state = null;
            GameObject held = null;
            try
            {
                string part = null, variant = null;
                List<Material> copies = null;
                foreach (KeyValuePair<string, string> candidate in VariantParts())
                {
                    state = Build(new List<string> { "mk1pod.v2" });
                    InGameAssert.IsTrue(state != null, "the holding ghost did not build");
                    copies = Hold(state, candidate.Key, candidate.Value);
                    if (copies.Count > 0)
                    {
                        part = candidate.Key;
                        variant = candidate.Value;
                        break;
                    }
                    engine.DestroyGhostResources(state, lingerParticleSystems: false);
                    state = null;
                    yield return null;
                }
                if (part == null)
                {
                    InGameAssert.Skip("no loaded part with variants draws a held part with materials of its own");
                    yield break;
                }

                // In play: the kerbal takes another part, and his ghost stays.
                HoldAnother(state);
                for (int i = 0; i < 3; i++) yield return null;
                int total = copies.Count;
                bool ghostAlive = state.ghost != null;
                int leftAtEnd = copies.Count(m => m != null);
                engine.DestroyGhostResources(state, lingerParticleSystems: false);
                state = null;

                // Taken off its ghost first, it outlives it, still drawn with its own materials.
                state = Build(new List<string> { "mk1pod.v2" });
                InGameAssert.IsTrue(state != null, "the second holding ghost did not build");
                copies = Hold(state, part, variant);
                held = state.heldPartVisual;
                held.transform.SetParent(null, true);
                state.heldPartVisual = null;
                engine.DestroyGhostResources(state, lingerParticleSystems: false);
                state = null;
                for (int i = 0; i < 3; i++) yield return null;
                int detachedTotal = copies.Count;
                int aliveAfterGhost = copies.Count(m => m != null);
                Object.Destroy(held);
                held = null;
                for (int i = 0; i < 3; i++) yield return null;
                int leftDetached = copies.Count(m => m != null);

                string summary = string.Format(CultureInfo.InvariantCulture,
                    "GhostHeldPartEnd: part={0} variant={1} copies={2} ghostAlive={3} leftAtEnd={4} " +
                    "detachedCopies={5} aliveAfterGhost={6} leftDetached={7}",
                    part, variant, total, ghostAlive, leftAtEnd, detachedTotal, aliveAfterGhost, leftDetached);
                ParsekLog.Info("InGameTest", summary);
                InGameAssert.IsTrue(ghostAlive, "the ghost went with its held part: " + summary);
                InGameAssert.IsTrue(leftAtEnd == 0, "an ended held part left its materials behind: " + summary);
                InGameAssert.IsTrue(detachedTotal > 0 && aliveAfterGhost == detachedTotal,
                    "the held part lost its materials with the ghost: " + summary);
                InGameAssert.IsTrue(leftDetached == 0, "the detached held part left its materials behind: " + summary);
            }
            finally
            {
                if (held != null) Object.Destroy(held);
                if (state != null) engine.DestroyGhostResources(state, lingerParticleSystems: false);
            }
        }

        private const double HoldUT = 100.0;

        /// <summary>The ghost takes a part in hand through the playback's own step. Returns the
        /// materials that part draws with and that did not exist before.</summary>
        private static List<Material> Hold(GhostPlaybackState state, string part, string variant)
        {
            var before = new HashSet<Material>(Resources.FindObjectsOfTypeAll<Material>());
            GhostHeldPart.Apply(state, HoldTrack(part, variant), HoldUT + 1.0, GhostVisualBuilder.BuildHeldPartVisual);
            if (state.heldPartVisual == null) return new List<Material>();
            return state.heldPartVisual.GetComponentsInChildren<Renderer>(true)
                .SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && !before.Contains(m))
                .Distinct().ToList();
        }

        private static void HoldAnother(GhostPlaybackState state)
        {
            GameObject first = state.heldPartVisual;
            GhostHeldPart.Apply(state, HoldTrack("HeatShield1", null), HoldUT + 1.0, GhostVisualBuilder.BuildHeldPartVisual);
            InGameAssert.IsTrue(!ReferenceEquals(first, state.heldPartVisual), "the first held part did not end");
        }

        private static Recording HoldTrack(string part, string variant)
        {
            var rec = new Recording { RecordingId = "leak-probe-held", VesselName = "LeakProbe" };
            rec.SegmentEvents.Add(HeldPartTrack.BuildPoseEvent(HoldUT, part, variant, HeldPartTrack.SourceInventory,
                new Vector3(0f, 0f, 1f), Quaternion.identity));
            return rec;
        }

        private static IEnumerable<KeyValuePair<string, string>> VariantParts()
        {
            int offered = 0;
            foreach (AvailablePart ap in new[] { PartLoader.getPartInfoByName("noseCone") }
                .Concat(PartLoader.LoadedPartsList))
            {
                List<PartVariant> variants = ap?.partPrefab != null ? ap.partPrefab.variants?.variantList : null;
                if (variants == null || ap.name == "HeatShield1") continue;
                foreach (PartVariant v in variants)
                {
                    if (offered++ >= 30) yield break;
                    yield return new KeyValuePair<string, string>(ap.name, v.Name);
                }
            }
        }

        /// <summary>One ghost built, shown, given its reentry glow and removed. Returns the number
        /// of glow materials it carried, and how many meshes its fairing shell had.</summary>
        private static int RebuildOnce(GhostPlaybackEngine engine, List<string> parts, out int shellMeshes)
        {
            GhostPlaybackState state = Build(parts);
            InGameAssert.IsTrue(state != null, "the ghost did not build");
            try
            {
                shellMeshes = state.fairingInfos == null ? 0 : state.fairingInfos.Values
                    .Where(f => f?.fairingMeshObject != null)
                    .Sum(f => f.fairingMeshObject.GetComponentsInChildren<MeshFilter>(true)
                        .Count(mf => mf.sharedMesh != null));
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
                if (parts[i] == FairingPart) AddClosedFairing(part);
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

        /// <summary>A closed two-ring shell, the way stock saves one.</summary>
        private static void AddClosedFairing(ConfigNode part)
        {
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleProceduralFairing");
            module.AddValue("nArcs", "2");
            module.AddValue("fsm", "st_idle");
            foreach (string ring in new[] { "0 0.625", "2 0.9" })
            {
                string[] hr = ring.Split(' ');
                ConfigNode section = module.AddNode("XSECTION");
                section.AddValue("h", hr[0]);
                section.AddValue("r", hr[1]);
            }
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
