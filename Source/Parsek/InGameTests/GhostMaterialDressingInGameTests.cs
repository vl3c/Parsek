using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>GhostVisuals</c>: a build with a dresser that replaces materials
    /// (<see cref="IGhostPartDresser.DressMaterials"/>). Only a live scene has the kerbal
    /// prefabs, and only it can tell a destroyed material from a live one.
    /// </summary>
    public class GhostMaterialDressingInGameTests
    {
        private const string EvaPart = "kerbalEVA";
        // Its suit carries a ModuleColorChanger, whose build stage copies what the dresser made.
        private const string ColorChangerEvaPart = "kerbalEVAFuture";
        // One mesh, no variants: nothing but the dresser touches its materials.
        private const string PlainPart = "batteryPack";

        private readonly InGameTestRunner runner;

        public GhostMaterialDressingInGameTests(InGameTestRunner runner) { this.runner = runner; }

        /// <summary>
        /// Gives a kerbal's body and every renderer of another part a per-ghost copy drawing the
        /// marker texture, and the first other kerbal renderer a material the caller keeps.
        /// </summary>
        private sealed class MarkerDresser : IGhostPartDresser
        {
            private readonly Texture marker;
            private readonly Material kept;
            internal readonly List<Material> Made = new List<Material>();
            internal readonly Dictionary<string, int> AskedByPart = new Dictionary<string, int>();
            internal Material KerbalBody;
            internal int KeptHandedOut;

            internal MarkerDresser(Texture marker, Material kept)
            {
                this.marker = marker;
                this.kept = kept;
            }

            public string SubstitutePartName(string recordedPartName) => null;

            public Material[] DressMaterials(string partName, Part prefab, Renderer source,
                Material[] materials, GhostAssetOwner owner)
            {
                AskedByPart.TryGetValue(partName, out int asked);
                AskedByPart[partName] = asked + 1;

                KerbalEVA eva = prefab.FindModuleImplementing<KerbalEVA>();
                if (eva != null && !ReferenceEquals(source, eva.bodyMesh))
                {
                    if (KeptHandedOut > 0) return null;
                    KeptHandedOut++;
                    for (int i = 0; i < materials.Length; i++) materials[i] = kept;
                    return materials;
                }

                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null) continue;
                    materials[i] = owner.Copy(materials[i]);
                    materials[i].mainTexture = marker;
                    Made.Add(materials[i]);
                }
                if (eva != null && partName == EvaPart) KerbalBody = materials[0];
                return materials;
            }

            internal int AliveMade() => Made.Count(m => m != null);

            internal int Asked(string partName)
                => AskedByPart.TryGetValue(partName, out int n) ? n : 0;
        }

        [InGameTest(Category = "GhostVisuals", Scene = GameScenes.FLIGHT,
            Description = "R5-02: a dresser's material reaches the ghost kerbal's body, a later build step and a held part; it goes with the ghost and leaves the prefab and undressed ghosts alone")]
        public IEnumerator DresserMaterialReachesEvaBodyRenderer()
        {
            SkinnedMeshRenderer prefabBody = PrefabBody(EvaPart);
            InGameAssert.IsTrue(prefabBody != null && prefabBody.sharedMesh != null,
                $"stock part '{EvaPart}' has no KerbalEVA.bodyMesh with a mesh on its prefab");
            InGameAssert.IsNotNull(PartLoader.getPartInfoByName(PlainPart)?.partPrefab,
                $"stock part '{PlainPart}' is not loaded");
            bool hasColorChangerSuit = PrefabBody(ColorChangerEvaPart) != null;

            Material[] prefabMaterials = prefabBody.sharedMaterials;
            Texture[] prefabTextures = prefabMaterials.Select(m => m.mainTexture).ToArray();
            var marker = new Texture2D(1, 1) { name = "ParsekTest_DressMarker" };
            var kept = new Material(prefabMaterials[0]) { name = "ParsekTest_DressKept" };
            var dresser = new MarkerDresser(marker, kept);
            var roots = new List<GameObject>();
            try
            {
                // One part per call, so every part after the first is dressed in a later step.
                string[] parts = hasColorChangerSuit
                    ? new[] { EvaPart, PlainPart, ColorChangerEvaPart }
                    : new[] { EvaPart, PlainPart };
                Recording rec = BuildRecording(parts);
                PendingGhostVisualBuild pending = GhostVisualBuilder.TryBeginTimelineGhostBuild(rec,
                    rec.GhostVisualSnapshot, "ParsekTest_Dressed", HeaviestSpawnBuildType.RecordingStartSnapshot,
                    new GhostBuildOptions(dresser));
                InGameAssert.IsNotNull(pending, "the dressed build did not start");
                runner.TrackForCleanup(pending.root);
                roots.Add(pending.root);
                int steps = 1;
                while (!GhostVisualBuilder.AdvanceTimelineGhostBuild(pending, maxTicks: 0))
                {
                    steps++;
                    yield return null;
                }
                InGameAssert.IsTrue(steps == parts.Length, $"{parts.Length} parts took {steps} build steps");
                InGameAssert.IsNotNull(GhostVisualBuilder.CompleteTimelineGhostBuild(pending, rec),
                    "the dressed build produced no ghost");
                GameObject ghost = pending.root;

                InGameAssert.IsTrue(dresser.KerbalBody != null, "the dresser was never asked for KerbalEVA.bodyMesh");
                InGameAssert.IsTrue(ReferenceEquals(Body(ghost, 0, prefabBody).sharedMaterials[0], dresser.KerbalBody),
                    "the ghost kerbal's body does not draw with the dresser's material");
                InGameAssert.IsTrue(DrawsOnlyWith(PartRenderers(ghost, 1), marker),
                    $"'{PlainPart}', built in a later step, does not draw with the dresser's material");
                if (hasColorChangerSuit)
                    InGameAssert.IsTrue(
                        DrawsOnlyWith(new Renderer[] { Body(ghost, 2, PrefabBody(ColorChangerEvaPart)) }, marker),
                        "the colour changer stage lost the dresser's look");
                InGameAssert.IsTrue(dresser.KeptHandedOut == 1, "no kerbal renderer took the caller's own material");
                InGameAssert.IsTrue(ghost.GetComponentsInChildren<Renderer>(true)
                        .Any(r => r.sharedMaterials.Any(m => ReferenceEquals(m, kept))),
                    "the caller's own material is on no renderer of the ghost");

                // A part taken in hand after the build is finished.
                ghost.SetActive(true);
                int plainAsked = dresser.Asked(PlainPart);
                GameObject held = GhostVisualBuilder.BuildHeldPartVisual(ghost.transform, PlainPart, null, out _);
                InGameAssert.IsNotNull(held, $"the held '{PlainPart}' did not build");
                InGameAssert.IsTrue(dresser.Asked(PlainPart) > plainAsked
                        && DrawsOnlyWith(held.GetComponentsInChildren<Renderer>(true), marker),
                    "the held part does not draw with the dresser's material");
                int heldMade = held.GetComponentsInChildren<Renderer>(true)
                    .SelectMany(r => r.sharedMaterials).Distinct().Count();
                int madeWithHeld = dresser.AliveMade();
                Object.Destroy(held);
                for (int i = 0; i < 3; i++) yield return null;
                int afterHeld = dresser.AliveMade();

                // The same dresser again: a rebuild makes its own copies.
                GhostBuildResult again = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(
                    rec, "ParsekTest_DressedAgain", new GhostBuildOptions(dresser));
                InGameAssert.IsTrue(again != null && again.root != null, "the second dressed build produced no ghost");
                runner.TrackForCleanup(again.root);
                roots.Add(again.root);
                GhostBuildResult plain = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(
                    rec, "ParsekTest_Undressed");
                InGameAssert.IsTrue(plain != null && plain.root != null, "the undressed build produced no ghost");
                runner.TrackForCleanup(plain.root);
                roots.Add(plain.root);
                bool plainClean = !plain.root.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials)
                    .Any(m => m != null && (ReferenceEquals(m, kept) || m.mainTexture == marker));

                foreach (GameObject root in roots) Object.Destroy(root);
                roots.Clear();
                for (int i = 0; i < 3; i++) yield return null;

                bool prefabUntouched = prefabBody.sharedMaterials.SequenceEqual(prefabMaterials)
                    && prefabMaterials.Select(m => m.mainTexture).SequenceEqual(prefabTextures);
                string summary = string.Format(CultureInfo.InvariantCulture,
                    "GhostDressing: colorChangerSuit={0} steps={1} made={2} heldMade={3} heldFreed={4} " +
                    "leftAfterGhosts={5} keptAlive={6} undressedClean={7} prefabUntouched={8}",
                    hasColorChangerSuit, steps, dresser.Made.Count, heldMade, madeWithHeld - afterHeld,
                    dresser.AliveMade(), kept != null, plainClean, prefabUntouched);
                ParsekLog.Info("InGameTest", summary);
                InGameAssert.IsTrue(heldMade > 0 && madeWithHeld - afterHeld == heldMade,
                    "a held part's materials did not go with it: " + summary);
                InGameAssert.IsTrue(dresser.Made.Count > 0 && dresser.AliveMade() == 0,
                    "a dressed ghost left its materials behind: " + summary);
                InGameAssert.IsTrue(kept != null, "the ghost destroyed a material it was only lent: " + summary);
                InGameAssert.IsTrue(plainClean, "a ghost built with no dresser wears the dresser's look: " + summary);
                InGameAssert.IsTrue(prefabUntouched, "the prefab's materials changed: " + summary);
            }
            finally
            {
                foreach (GameObject root in roots)
                    if (root != null) Object.Destroy(root);
                if (kept != null) Object.Destroy(kept);
                Object.Destroy(marker);
            }
        }

        internal static SkinnedMeshRenderer PrefabBody(string partName)
            => PartLoader.getPartInfoByName(partName)?.partPrefab?.FindModuleImplementing<KerbalEVA>()?.bodyMesh;

        private static uint Pid(int index) => (uint)(100000 + index * 1111);

        private static Renderer[] PartRenderers(GameObject ghost, int index)
        {
            Transform part = GhostVisualBuilder.FindGhostPartTransform(ghost, Pid(index));
            InGameAssert.IsNotNull(part, $"ghost part {index} was not built");
            return part.GetComponentsInChildren<Renderer>(true);
        }

        internal static Renderer Body(GameObject ghost, int index, SkinnedMeshRenderer prefabBody)
        {
            Renderer body = PartRenderers(ghost, index).OfType<SkinnedMeshRenderer>()
                .FirstOrDefault(r => r.sharedMesh == prefabBody.sharedMesh);
            InGameAssert.IsNotNull(body, $"ghost part {index} has no copy of KerbalEVA.bodyMesh");
            return body;
        }

        private static bool DrawsOnlyWith(Renderer[] renderers, Texture marker)
            => renderers.Length > 0 && renderers.All(r => r.sharedMaterials.Length > 0
                && r.sharedMaterials.All(m => m != null && m.mainTexture == marker));

        internal static Recording BuildRecording(string[] parts)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "ParsekTest_Dressing");
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode part = snapshot.AddNode("PART");
                part.AddValue("name", parts[i]);
                part.AddValue("persistentId", Pid(i).ToString(CultureInfo.InvariantCulture));
                part.AddValue("parent", "0");
                part.AddValue("position", "0," + (i * 3).ToString(CultureInfo.InvariantCulture) + ",0");
                part.AddValue("rotation", "0,0,0,1");
            }
            return new Recording
            {
                RecordingId = "parsektest-dressing-" + System.Guid.NewGuid().ToString("N").Substring(0, 8),
                VesselName = "ParsekTest_Dressing",
                GhostVisualSnapshot = snapshot,
            };
        }
    }
}
