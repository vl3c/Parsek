using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A decal of a ghost. The mod redraws the meshes of the part below with the decal's material, in every
    /// camera's pre-cull; a ghost has one more renderer on each of those meshes instead, a child of
    /// the mesh it covers, so it moves, hides, separates and dies with that part. This component sits on the
    /// decal's own, empty part object and takes the decal off when that object is hidden.
    /// </summary>
    internal sealed class GhostDecal : MonoBehaviour
    {
        private const string Tag = "GhostVisual";
        private static readonly int ProjectionMatrixId = Shader.PropertyToID("_ProjectionMatrix");
        private static readonly int NormalId = Shader.PropertyToID("_DecalNormal");
        private static readonly int TangentId = Shader.PropertyToID("_DecalTangent");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int BumpMapScaleId = Shader.PropertyToID("_BumpMap_ST");
        private static readonly int RimFalloffId = Shader.PropertyToID("_RimFalloff");
        private static readonly int RimColorId = Shader.PropertyToID("_RimColor");

        private Part prefab;
        private ConfigNode partNode;
        private string partName;
        private uint persistentId;
        private Transform target;
        private int order;
        private GhostDecalLook look;
        private readonly List<MeshRenderer> overlays = new List<MeshRenderer>();

        /// <summary>The renderers that show this decal, off while its part object is hidden.</summary>
        internal IReadOnlyList<MeshRenderer> Overlays => overlays;

        /// <summary>Marks the part object of a decal part and makes its look ready; false for any other part.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryMark(GameObject partRoot, Part prefab, ConfigNode partNode, string partName, uint persistentId)
        {
            if (GhostDecalPlan.FindDecalModule(prefab.partInfo?.partConfig) == null) return false;
            GhostDecal decal = partRoot.AddComponent<GhostDecal>();
            decal.prefab = prefab;
            decal.partNode = partNode;
            decal.partName = partName;
            decal.persistentId = persistentId;
            GhostDecalCopies.Resolve(prefab, partNode, partName, persistentId);
            return true;
        }

        /// <summary>Lays every decal of a built ghost on the part it hangs on, which
        /// <paramref name="partObject"/> finds by persistent id.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AttachAll(GameObject ghostRoot, ConfigNode[] partNodes, string rootName,
            Func<uint, Transform> partObject)
        {
            GhostDecal[] decals = ghostRoot.GetComponentsInChildren<GhostDecal>(true);
            if (decals.Length == 0) return;
            int meshes = 0, noParent = 0, failed = 0, waiting = 0, uncovered = 0;
            for (int i = 0; i < decals.Length; i++)
            {
                GhostDecal decal = decals[i];
                decal.order = i;
                int parent = GhostDecalPlan.ParentIndex(
                    decal.partNode, Array.IndexOf(partNodes, decal.partNode), partNodes.Length);
                if (parent >= 0 && uint.TryParse(partNodes[parent].GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint parentPid))
                    decal.target = partObject(parentPid);
                if (decal.target == null) noParent++;
                else if (!decal.TryAttach()) waiting++;
                else if (decal.look.Failed) failed++;
                else if (decal.overlays.Count == 0) uncovered++;
                meshes += decal.overlays.Count;
            }
            ParsekLog.VerboseRateLimited(Tag, "ghost_decals_" + rootName, string.Format(CultureInfo.InvariantCulture,
                "Ghost decals: {0} on {1} mesh(es), no part below {2}, no mesh in reach {3}, failed {4}, waiting {5}",
                decals.Length, meshes, noParent, uncovered, failed, waiting), 60.0);
        }

        // False while the look is not to be had yet (a text in a scene's first moment).
        private bool TryAttach()
        {
            look = GhostDecalCopies.Resolve(prefab, partNode, partName, persistentId);
            if (look == null) return false;
            if (look.Failed) return true;
            // The part's model is its object's first child; what hangs beside it is not the mod's to cover.
            Transform model = target.childCount > 0 ? target.GetChild(0) : null;
            if (model == null) return true;

            Material material = null;
            foreach (MeshRenderer hull in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter filter = hull.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                Material hullMaterial = hull.sharedMaterial;
                if (mesh == null || hullMaterial == null || !hull.enabled
                    || ProceduralPartCopy.IsSwitchedOff(hull.transform, target)
                    || GhostNotHull.IsUnderExtra(hull.transform, target)
                    || (look.isBlacklisted != null && look.isBlacklisted(hullMaterial.shader)))
                    continue;
                Matrix4x4 projectorToMesh = hull.transform.worldToLocalMatrix
                    * transform.localToWorldMatrix * look.projectorToPart;
                Matrix4x4 meshToProjector = look.partToProjector
                    * transform.worldToLocalMatrix * hull.transform.localToWorldMatrix;
                if (!GhostDecalPlan.MayTouch(look.projectorBox, mesh.bounds, meshToProjector, projectorToMesh)) continue;
                if (material == null)
                {
                    material = GhostAssetOwner.Resolve(transform).Copy(look.material);
                    material.renderQueue = GhostDecalPlan.QueueFor(order);
                }
                overlays.Add(Cover(hull, mesh, material, hullMaterial, meshToProjector, projectorToMesh));
            }
            if (overlays.Count > 0) look.users++;
            return true;
        }

        // One material on a mesh of several draws its first submesh only, as the mod does.
        private MeshRenderer Cover(MeshRenderer hull, Mesh mesh, Material material, Material hullMaterial,
            Matrix4x4 meshToProjector, Matrix4x4 projectorToMesh)
        {
            var overlay = new GameObject(GhostNotHull.DecalObjectName) { layer = hull.gameObject.layer };
            overlay.transform.SetParent(hull.transform, false);
            overlay.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = overlay.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = true;

            var block = new MaterialPropertyBlock();
            block.SetMatrix(ProjectionMatrixId, GhostDecalPlan.ProjectionMatrix(meshToProjector));
            block.SetVector(NormalId, projectorToMesh.MultiplyVector(Vector3.back).normalized);
            block.SetVector(TangentId, projectorToMesh.MultiplyVector(Vector3.right).normalized);
            Texture bumps = look.useBaseNormal && hullMaterial.HasProperty(BumpMapId)
                ? hullMaterial.GetTexture(BumpMapId) : null;
            if (bumps != null)
            {
                Vector2 scale = hullMaterial.GetTextureScale(BumpMapId), offset = hullMaterial.GetTextureOffset(BumpMapId);
                block.SetTexture(BumpMapId, bumps);
                block.SetVector(BumpMapScaleId, new Vector4(scale.x, scale.y, offset.x, offset.y));
            }
            // A ghost has no part highlight.
            block.SetFloat(RimFalloffId, 0f);
            block.SetColor(RimColorId, Color.black);
            renderer.SetPropertyBlock(block);
            renderer.forceRenderingOff = !isActiveAndEnabled;
            return renderer;
        }

        private void OnEnable()
        {
            if (look == null && target != null) StartCoroutine(AttachLater());
            Show(true);
        }

        private void OnDisable() => Show(false);

        private void OnDestroy()
        {
            if (look != null && overlays.Count > 0) look.users--;
        }

        private IEnumerator AttachLater()
        {
            while (target != null && look == null && !TryAttach()) yield return null;
        }

        // Not Renderer.enabled, which the reduced look of a far ghost switches off and on again.
        private void Show(bool shown)
        {
            for (int i = 0; i < overlays.Count; i++)
                if (overlays[i] != null) overlays[i].forceRenderingOff = !shown;
        }
    }
}
