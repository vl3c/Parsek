using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Switches the rim light off on the meshes of a ghost part whose material has one. Stock draws every
        /// part that is not a kerbal with a property block that blacks it out
        /// (<see cref="BuildStockPartRimBlock"/>), so a model's own rim colour (Tantares: white) never shows on
        /// the real part. Not on a shroud stock hands to the part below (<paramref name="carried"/>):
        /// <c>ModuleJettison.SetupJettisonState</c> takes it out of its own part's model and puts it beside
        /// the other's, so neither part's renderer list has it and it keeps its rim light. Other
        /// meshes get no block: one would keep them from being batched for nothing.
        /// </summary>
        private static void SwitchOffPartRim(
            GameObject partRoot, Part prefab, string partName, List<Transform> carried)
        {
            if (partRoot == null || (prefab != null && prefab.FindModuleImplementing<KerbalEVA>() != null)) return;
            MaterialPropertyBlock block = null;
            int meshes = 0;
            foreach (Renderer renderer in partRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                if (carried != null && carried.Exists(shroud => shroud != null && renderer.transform.IsChildOf(shroud))) continue;
                bool rim = false;
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null && material.HasProperty(StockPartRimColorProperty)
                        && HasRimLight(material.GetColor(StockPartRimColorProperty))) rim = true;
                if (!rim) continue;
                if (block == null) block = BuildStockPartRimBlock();
                renderer.SetPropertyBlock(block);
                meshes++;
            }
            if (meshes > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", $"part-rim-{partName}",
                    $"  Part '{partName}': rim light switched off on {meshes} mesh(es), as stock does", 60.0);
        }

        /// <summary>Pure: whether a rim colour adds any light.</summary>
        internal static bool HasRimLight(Color rim) => rim.r > 0f || rim.g > 0f || rim.b > 0f;
    }
}
