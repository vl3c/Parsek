using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>A RealChute library canopy model built into a ghost in place of the prefab canopy.</summary>
    internal sealed class RealChuteLibrarySwap
    {
        /// <summary>The ghost's copy of the library model root (the frame its clips were sampled in).</summary>
        public Transform ghostRoot;
        /// <summary>The library model's canopy transform (the database model's, never changed).</summary>
        public Transform srcCanopy;
        /// <summary>The ghost's copy of <see cref="srcCanopy"/>.</summary>
        public Transform ghostCanopy;
        /// <summary>Library model transform to ghost copy, for this canopy only.</summary>
        public Dictionary<Transform, Transform> cloneMap;
        public RealChuteCanopyNames names;
        public CanopySample sample;
    }

    // The VAB looks of a RealChute part with a texture library (todo REALCHUTE-VAB-LOOKS): the
    // library canopy model, each canopy's texture and the case texture, as RealChute's flight
    // start draws them (ChuteTemplate.UpdateCanopy / UpdateCanopyTexture,
    // ProceduralChute.UpdateCaseTexture). The choices come from RealChuteLibraryLooks (pure).
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Builds the library canopy model into the ghost the way <c>ChuteTemplate.UpdateCanopy</c>
        /// instantiates it: its root under the prefab canopy's parent, at the prefab canopy's
        /// pose, with the local scale Unity's world-stays reparent gives a model of uniform world
        /// scale (the library diameter rescale) under that parent as it stood before the case
        /// size (<see cref="RealChuteLibraryLooks.TryLibraryRootLocalScale"/>: the root's three axes
        /// come out that long however unevenly the parent is scaled and however the canopy is
        /// turned in it); then the ghost's copy of the prefab canopy
        /// is destroyed, as RealChute destroys the real one. The canopy and its clips are the
        /// library PARAMETERS' own. Null (with a rate-limited Warn) when the model, its canopy
        /// transform or its scale cannot be had; the prefab canopy then stays.
        /// </summary>
        private static RealChuteLibrarySwap TrySwapRealChuteLibraryCanopy(
            Part prefab, Transform srcPrefabCanopy, Transform ghostPrefabCanopy, RealChuteCanopyNames prefabNames,
            RealChuteCanopyLook look, Dictionary<Transform, Transform> cloneMap, string partName, uint persistentId,
            GhostPartDressing dressing)
        {
            RealChuteModelParameters p = look.parameters;
            string pidText = persistentId.ToString(CultureInfo.InvariantCulture);
            string canopyText = look.index.ToString(CultureInfo.InvariantCulture);
            GameObject model = GetRealChuteLibraryModel(p.modelURL);
            if (model == null)
            {
                ParsekLog.WarnRateLimited("GhostVisual", "realchute-model-missing-" + p.modelURL,
                    $"RealChute part '{partName}' pid={pidText} canopy={canopyText}: library model " +
                    $"'{p.modelURL}' is not in the game database; the ghost keeps the part's own canopy", 300.0);
                return null;
            }
            Transform srcCanopy = string.IsNullOrEmpty(p.transformName)
                ? null : FindTransformRecursive(model.transform, p.transformName);
            Transform parent = ghostPrefabCanopy.parent;
            string refusal = srcCanopy == null ? "has no transform '" + p.transformName + "'"
                : srcCanopy == model.transform ? "names its root '" + p.transformName + "' as the canopy"
                : parent == null || srcPrefabCanopy.parent == null ? "has no canopy parent on the ghost"
                : null;
            Vector3 rootScale = Vector3.one;
            Quaternion rootRotation = ghostPrefabCanopy.localRotation;
            Vector3 parentX = Vector3.zero, parentY = Vector3.zero, parentZ = Vector3.zero;
            if (refusal == null)
            {
                // The parent as it stands on the prefab, before the case size (RealChute swaps the
                // model at flight start; ProceduralChute.UpdateScale sizes the case on a later
                // Update, on an ancestor, which the ghost's case size above stands for).
                ReadPrefabFrameInPart(srcPrefabCanopy.parent, prefab.transform,
                    out parentX, out parentY, out parentZ, out Quaternion parentRotation);
                if (!RealChuteLibraryLooks.TryLibraryRootLocalScale(look.modelScale, parentX, parentY, parentZ,
                        parentRotation, rootRotation, out rootScale))
                    refusal = "has no usable scale (scale=" + look.modelScale.ToString("R", CultureInfo.InvariantCulture)
                        + " parent=" + parentX.magnitude.ToString("0.###", CultureInfo.InvariantCulture) + ","
                        + parentY.magnitude.ToString("0.###", CultureInfo.InvariantCulture) + ","
                        + parentZ.magnitude.ToString("0.###", CultureInfo.InvariantCulture) + ")";
            }
            if (refusal != null)
            {
                ParsekLog.WarnRateLimited("GhostVisual", "realchute-model-unusable-" + p.modelURL + "-" + p.transformName,
                    $"RealChute part '{partName}' pid={pidText} canopy={canopyText}: library model " +
                    $"'{p.modelURL}' {refusal}; the ghost keeps the part's own canopy", 300.0);
                return null;
            }

            var root = new GameObject(model.name + "(Clone)");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = ghostPrefabCanopy.localPosition;
            root.transform.localRotation = rootRotation;
            root.transform.localScale = rootScale;
            var map = new Dictionary<Transform, Transform> { [model.transform] = root.transform };
            int meshes = MirrorRealChuteLibraryRenderers(prefab, model.transform, root.transform,
                parent, map, partName, persistentId, dressing);
            Transform ghostCanopy = MirrorTransformChain(srcCanopy, model.transform, root.transform, map);

            Object.DestroyImmediate(ghostPrefabCanopy.gameObject);
            int purged = PurgeDestroyedCloneMapEntries(cloneMap);

            var names = new RealChuteCanopyNames
            {
                canopyName = p.transformName,
                capName = prefabNames.capName,
                preDeploymentAnimation = p.preDepAnim,
                deploymentAnimation = p.depAnim,
                source = "library:" + look.model.name
            };
            ParsekLog.Verbose("GhostVisual",
                $"  RealChute part '{partName}' pid={pidText} canopy={canopyText}: library model '{p.modelURL}' " +
                $"canopy='{p.transformName}' meshes={meshes.ToString(CultureInfo.InvariantCulture)} " +
                $"rootScale={FormatRootScale(rootScale)} rootAxes={FormatRootAxes(parentX, parentY, parentZ, rootRotation, rootScale)} " +
                $"replaced '{srcPrefabCanopy.name}' " +
                $"(ghost entries purged={purged.ToString(CultureInfo.InvariantCulture)})");
            return new RealChuteLibrarySwap
            {
                ghostRoot = root.transform,
                srcCanopy = srcCanopy,
                ghostCanopy = ghostCanopy,
                cloneMap = map,
                names = names,
                sample = SampleRealChuteLibraryCanopyStates(prefab, model, p.modelURL, names)
            };
        }

        /// <summary>The game database's own copy of a model (never changed here), null when none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameObject GetRealChuteLibraryModel(string modelURL)
        {
            if (GameDatabase.Instance == null || string.IsNullOrEmpty(modelURL)) return null;
            return GameDatabase.Instance.GetModelPrefab(modelURL);
        }

        /// <summary>A texture from the game database (RealChute reads it with <c>asNormalMap = false</c>), null when none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Texture2D GetRealChuteTexture(string textureURL)
        {
            if (GameDatabase.Instance == null || string.IsNullOrEmpty(textureURL)) return null;
            return GameDatabase.Instance.GetTexture(textureURL, false);
        }

        /// <summary>
        /// The prefab transform <paramref name="t"/> in the part root's frame: its three scaled
        /// axes (its rotation-and-scale columns) and its rotation, which the ghost mirrors
        /// transform for transform.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadPrefabFrameInPart(Transform t, Transform partRoot,
            out Vector3 axisX, out Vector3 axisY, out Vector3 axisZ, out Quaternion rotation)
        {
            axisX = partRoot.InverseTransformVector(t.TransformVector(Vector3.right));
            axisY = partRoot.InverseTransformVector(t.TransformVector(Vector3.up));
            axisZ = partRoot.InverseTransformVector(t.TransformVector(Vector3.forward));
            rotation = Quaternion.Inverse(partRoot.rotation) * t.rotation;
        }

        private static string FormatRootScale(Vector3 v)
            => "(" + v.x.ToString("0.###", CultureInfo.InvariantCulture) + ","
               + v.y.ToString("0.###", CultureInfo.InvariantCulture) + ","
               + v.z.ToString("0.###", CultureInfo.InvariantCulture) + ")";

        /// <summary>The lengths of the root's three axes in the part's frame (pre case size), for the log.</summary>
        private static string FormatRootAxes(Vector3 parentX, Vector3 parentY, Vector3 parentZ,
            Quaternion rootRotation, Vector3 rootScale)
        {
            RealChuteLibraryLooks.LibraryRootAxesInPart(parentX, parentY, parentZ, rootRotation, rootScale,
                out Vector3 ax, out Vector3 ay, out Vector3 az);
            return FormatRootScale(new Vector3(ax.magnitude, ay.magnitude, az.magnitude));
        }

        /// <summary>Copies every mesh of the library model onto the ghost's model root, as the part clone does.</summary>
        private static int MirrorRealChuteLibraryRenderers(Part prefab, Transform modelRoot, Transform ghostRoot,
            Transform partRootTransform, Dictionary<Transform, Transform> map, string partName, uint persistentId,
            GhostPartDressing dressing)
        {
            int meshCount = 0;
            MeshRenderer[] meshRenderers = modelRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int r = 0; r < meshRenderers.Length; r++)
            {
                MeshRenderer mr = meshRenderers[r];
                MeshFilter mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) continue;
                Transform leaf = MirrorTransformChain(mr.transform, modelRoot, ghostRoot, map);
                leaf.gameObject.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var ghostMr = leaf.gameObject.AddComponent<MeshRenderer>();
                ghostMr.sharedMaterials = mr.sharedMaterials;
                dressing?.Apply(partName, prefab, mr, ghostMr);
                meshCount++;
            }
            int damagedSkipped = 0, nullMeshSkipped = 0, depthMaskSkipped = 0;
            CloneSkinnedMeshRenderers(modelRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true),
                modelRoot, ghostRoot, partRootTransform, prefab, map,
                false, false, null, null, null, persistentId, partName, dressing,
                ref meshCount, ref damagedSkipped, ref nullMeshSkipped, ref depthMaskSkipped);
            return meshCount;
        }

        /// <summary>Drops the clone map entries whose ghost transform was destroyed; returns how many.</summary>
        private static int PurgeDestroyedCloneMapEntries(Dictionary<Transform, Transform> cloneMap)
        {
            List<Transform> dead = null;
            foreach (KeyValuePair<Transform, Transform> kvp in cloneMap)
            {
                if (kvp.Value != null) continue;
                if (dead == null) dead = new List<Transform>();
                dead.Add(kvp.Key);
            }
            if (dead == null) return 0;
            for (int i = 0; i < dead.Count; i++) cloneMap.Remove(dead[i]);
            return dead.Count;
        }

        /// <summary>
        /// The canopy texture (<c>UpdateCanopyTexture</c>): the first material of every renderer on
        /// the canopy transform itself (RealChute's <c>GetComponents</c>, not its children) takes
        /// the texture, on the ghost's own material copy. RealChute skips the texture when the
        /// library model it was told to swap in is missing. Returns the canopy's log entry.
        /// </summary>
        private static string ApplyRealChuteCanopyLook(Transform ghostCanopy, RealChuteCanopyLook look,
            RealChuteLibrarySwap swap, bool libraryModelMissing, string partName, uint persistentId)
        {
            string modelText = swap != null ? "swapped(" + look.modelOutcome + " scale="
                    + look.modelScale.ToString("0.###", CultureInfo.InvariantCulture) + ")"
                : libraryModelMissing ? "missing(" + look.modelOutcome + ")"
                : "kept(" + look.modelOutcome + ")";
            string textureText;
            if (look.texture == null)
                textureText = "kept(" + look.textureOutcome + ")";
            else if (libraryModelMissing)
                textureText = "skipped(the library model is missing)";
            else
            {
                Texture2D texture = GetRealChuteTexture(look.texture.textureURL);
                if (texture == null)
                {
                    ParsekLog.WarnRateLimited("GhostVisual", "realchute-texture-missing-" + look.texture.textureURL,
                        $"RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                        $"canopy texture '{look.texture.textureURL}' is not in the game database; " +
                        "the ghost keeps the canopy's own texture", 300.0);
                    textureText = "missing('" + look.texture.textureURL + "')";
                }
                else
                {
                    int applied = ApplyMainTextureToFirstSlots(ghostCanopy.GetComponents<Renderer>(), texture, null);
                    textureText = "'" + look.texture.name + "' renderers=" + applied.ToString(CultureInfo.InvariantCulture);
                }
            }
            return "canopy" + look.index.ToString(CultureInfo.InvariantCulture) + ": chuteId="
                + look.chuteId.ToString(CultureInfo.InvariantCulture) + " modelId="
                + look.modelId.ToString(CultureInfo.InvariantCulture) + " model=" + modelText
                + " texture=" + textureText;
        }

        /// <summary>
        /// The case texture (<c>UpdateCaseTexture</c>): the first material of every mesh renderer
        /// of the part takes it, except the canopies' (RealChute excludes each canopy's own
        /// renderers, and a packed canopy's are inactive). Returns the case's log entry.
        /// </summary>
        private static string ApplyRealChuteCaseTexture(Transform partRootTransform, List<ParachuteGhostInfo> canopies,
            RealChuteLookPlan looks, string partName, uint persistentId)
        {
            if (looks.caseTexture == null)
                return "kept(" + looks.caseOutcome + ")";
            Texture2D texture = GetRealChuteTexture(looks.caseTexture.textureURL);
            if (texture == null)
            {
                ParsekLog.WarnRateLimited("GhostVisual", "realchute-texture-missing-" + looks.caseTexture.textureURL,
                    $"RealChute part '{partName}' pid={persistentId.ToString(CultureInfo.InvariantCulture)}: " +
                    $"case texture '{looks.caseTexture.textureURL}' is not in the game database; " +
                    "the ghost keeps the case's own texture", 300.0);
                return "missing('" + looks.caseTexture.textureURL + "')";
            }
            var canopyRoots = new List<Transform>();
            for (int i = 0; i < canopies.Count; i++)
                if (canopies[i]?.canopyTransform != null) canopyRoots.Add(canopies[i].canopyTransform);
            int applied = ApplyMainTextureToFirstSlots(
                partRootTransform.GetComponentsInChildren<Renderer>(true), texture, canopyRoots);
            return "'" + looks.caseTexture.name + "' renderers=" + applied.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Puts <paramref name="texture"/> on the first material of each mesh renderer (on the
        /// ghost's own copy of it), skipping renderers at or under any of <paramref name="skipUnder"/>.
        /// Returns how many renderers took it.
        /// </summary>
        private static int ApplyMainTextureToFirstSlots(Renderer[] renderers, Texture2D texture, List<Transform> skipUnder)
        {
            int applied = 0;
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer renderer = renderers[r];
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                if (skipUnder != null && IsUnderAny(renderer.transform, skipUnder)) continue;
                Material[] slots = renderer.sharedMaterials;
                if (slots == null || slots.Length == 0 || slots[0] == null) continue;
                slots[0] = GhostAssetOwner.CopyMaterial(slots[0], renderer);
                slots[0].mainTexture = texture;
                renderer.sharedMaterials = slots;
                applied++;
            }
            return applied;
        }

        private static bool IsUnderAny(Transform t, List<Transform> roots)
        {
            for (int i = 0; i < roots.Count; i++)
                if (IsDescendantOf(t, roots[i])) return true;
            return false;
        }
    }
}
