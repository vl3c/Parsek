using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        internal const string HeldPartObjectName = "ghost_held_part";

        /// <summary>
        /// Builds the mesh of a part an EVA kerbal holds while placing it (GhostHeldPart, design
        /// section 4.14) under the visuals root of <paramref name="ghostRoot"/>, from the part's prefab and the recorded
        /// variant: the same per-part clone a ghost vessel's parts get, meshes only (no FX, no
        /// animation infos), the way stock shows the preview. Returns null when the part is not in
        /// this install or has no mesh.
        /// </summary>
        internal static GameObject BuildHeldPartVisual(Transform ghostRoot, string partName, string variant,
            out int meshCount)
        {
            meshCount = 0;
            if (ghostRoot == null || string.IsNullOrEmpty(partName))
                return null;
            Transform parent = EnsureGhostVisualsRoot(ghostRoot);
            if (parent == null)
                return null;
            AvailablePart ap = ResolveAvailablePart(partName);
            if (ap == null || ap.partPrefab == null)
                return null;

            var partNode = new ConfigNode("PART");
            partNode.AddValue("name", ap.name);
            partNode.AddValue("persistentId", "0");
            partNode.AddValue("pos", "0,0,0");
            partNode.AddValue("rot", "0,0,0,1");
            if (!string.IsNullOrEmpty(variant))
                partNode.AddValue("moduleVariantName", variant);

            var dressing = ghostRoot.GetComponent<GhostPartDressing>();
            int childrenBefore = parent.childCount;
            GameObject built = null;
            try
            {
                List<ParachuteGhostInfo> parachuteInfos; JettisonGhostInfo jettisonInfo;
                List<EngineGhostInfo> engineInfos; DeployableGhostInfo deployableInfo;
                WheelDamageGhostInfo wheelDamageInfo; HeatGhostInfo heatInfo;
                LightGhostInfo lightInfo; FairingGhostInfo fairingInfo;
                List<RcsGhostInfo> rcsInfos; List<RoboticGhostInfo> roboticInfos;
                SynthesizedMotionGhostInfos synthesizedMotionInfos;
                List<ColorChangerGhostInfo> colorChangerInfos; CompoundPartGhostInfo compoundPartInfo;
                GhostAppliedSkin appliedSkin;
                bool added = AddPartVisuals(parent, partNode, ap.partPrefab, 0u, ap.name, dressing, out meshCount,
                    out parachuteInfos, out jettisonInfo, out engineInfos, out deployableInfo,
                    out wheelDamageInfo, out heatInfo, out lightInfo, out fairingInfo, out rcsInfos,
                    out roboticInfos, out synthesizedMotionInfos, out colorChangerInfos,
                    out compoundPartInfo, out appliedSkin,
                    raiseLightVisualOnly: false, raiseRcsVisualOnly: false, meshesAndJettisonOnly: true);
                if (parent.childCount > childrenBefore)
                    built = parent.GetChild(parent.childCount - 1).gameObject;
                if (!added || built == null)
                {
                    if (built != null) Object.Destroy(built);
                    return null;
                }
                built.name = HeldPartObjectName;
                // Placed or put away while the kerbal's ghost lives on, and held again every loop:
                // its variant materials go with it, not with the kerbal.
                GhostAssetOwner.FindFor(ghostRoot)?.MoveMaterialsDrawnUnder(built);
                if (dressing != null) dressing.LogDressed("held part " + ap.name);
                return built;
            }
            catch (System.Exception ex)
            {
                if (built == null && parent.childCount > childrenBefore)
                    built = parent.GetChild(parent.childCount - 1).gameObject;
                if (built != null) Object.Destroy(built);
                ParsekLog.Warn("GhostVisual",
                    $"Held part visual build failed for '{partName}' variant='{variant ?? ""}': {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
