using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Gives the IndicatorLights mod's lamps the colour their part shows in the snapshot
        /// (<see cref="IndicatorLampColors"/>), on materials of the ghost's own. They join the part's
        /// colour changers with one colour for on and off, so the heat glow leaves that property alone.
        /// </summary>
        private static void AppendIndicatorLamps(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            ref List<ColorChangerGhostInfo> infos)
        {
            List<IndicatorLamp> lamps = IndicatorLampColors.Read(prefab.partInfo?.partConfig, partNode, ReadKerbalTrait);
            if (lamps == null || modelRoot == null) return;
            MeshRenderer[] meshes = modelRoot.GetComponentsInChildren<MeshRenderer>(true);
            int written = 0, lit = 0;
            foreach (IndicatorLamp lamp in lamps)
            {
                var materials = new List<ColorChangerMaterialState>();
                int ordinal = -1;
                for (int r = 0; r < meshes.Length; r++)
                {
                    if (!IsIndicatorTarget(meshes[r].name, lamp.targetName)) continue;
                    ordinal++;
                    if (lamp.indices != null && !lamp.indices.Contains(ordinal)) continue;
                    Renderer ghost = ResolveGhostRenderer(meshes[r], modelRoot, modelNode, cloneMap);
                    Material[] slots = ghost != null ? ghost.sharedMaterials : null;
                    bool wrote = false;
                    for (int s = 0; slots != null && s < slots.Length; s++)
                    {
                        if (slots[s] == null || !slots[s].HasProperty(lamp.shaderProperty)) continue;
                        slots[s] = GhostAssetOwner.CopyMaterial(slots[s], ghost);
                        slots[s].SetColor(lamp.shaderProperty, lamp.color);
                        materials.Add(new ColorChangerMaterialState
                            { material = slots[s], offColor = lamp.color, onColor = lamp.color });
                        wrote = true;
                    }
                    if (wrote) ghost.sharedMaterials = slots;
                }
                if (materials.Count == 0) continue;
                written += materials.Count;
                if (lamp.color.maxColorComponent > 0f) lit += materials.Count;
                if (infos == null) infos = new List<ColorChangerGhostInfo>();
                infos.Add(new ColorChangerGhostInfo
                {
                    partPersistentId = persistentId, shaderProperty = lamp.shaderProperty,
                    isCabinLight = true, materials = materials,
                });
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"indicator-lamps-{partName}",
                $"    IndicatorLights lamps '{partName}' pid={persistentId}: emissives={lamps.Count} " +
                $"materials={written} lit={lit}", 60.0);
        }

        /// <summary>Pure: a loaded model carries its URL as its name, with "(Clone)" on a part.</summary>
        internal static bool IsIndicatorTarget(string rendererName, string targetName)
            => rendererName != null && targetName != null
                && rendererName.StartsWith(targetName, StringComparison.Ordinal)
                && (rendererName.Length == targetName.Length
                    || string.Equals(rendererName.Substring(targetName.Length), "(Clone)", StringComparison.Ordinal));

        // The mod reads a kerbal of the tourist type, or without a trait, as a tourist.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadKerbalTrait(string kerbalName)
        {
            ProtoCrewMember crew = HighLogic.CurrentGame?.CrewRoster?[kerbalName];
            if (crew == null) return null;
            return crew.type == ProtoCrewMember.KerbalType.Tourist || crew.experienceTrait == null
                ? "Tourist" : crew.experienceTrait.Config.Name;
        }
    }
}
