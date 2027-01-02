using System;
using System.Collections.Generic;
using System.Globalization;
using Experience.Effects;
using UnityEngine;

namespace Parsek
{
    /// <summary>The eight pack models stock switches on a kerbal (KerbalEVA's public transforms).</summary>
    [Flags]
    internal enum EvaPackModels
    {
        None = 0,
        Jetpack = 1,
        Backpack = 2,
        BackpackSt = 4,
        Storage = 8,
        StorageSlim = 16,
        ChuteJetpack = 32,
        ChuteSt = 64,
        ChuteContainer = 128,
    }

    internal static partial class GhostVisualBuilder
    {
        internal const string EvaJetpackPartName = "evaJetpack";
        internal const string EvaChutePartName = "evaChute";

        /// <summary>
        /// Which pack models a kerbal wears, transcribed from <c>KerbalEVA.UpdatePackModels</c>
        /// (KSP 1.12.5, decompiled): a pure function of the parts in his inventory (one entry per
        /// filled slot, stock's InventoryItemCount) and of whether he may use a parachute.
        /// </summary>
        internal static EvaPackModels ResolveEvaPackModels(IList<string> storedPartNames, bool canUseParachute)
        {
            int count = storedPartNames != null ? storedPartNames.Count : 0;
            if (count == 0)
                return EvaPackModels.None;

            bool jetpack = false;
            bool chute = false;
            for (int i = 0; i < count; i++)
            {
                if (storedPartNames[i] == EvaJetpackPartName) jetpack = true;
                else if (storedPartNames[i] == EvaChutePartName) chute = true;
            }

            bool chuteWorn = chute && canUseParachute;
            EvaPackModels shown = jetpack ? EvaPackModels.Jetpack : EvaPackModels.None;
            if (count == 1)
            {
                if (chuteWorn) shown |= EvaPackModels.ChuteSt;
                else if (!jetpack) shown |= EvaPackModels.BackpackSt;
            }
            else if (jetpack)
                shown |= chuteWorn ? EvaPackModels.ChuteJetpack : EvaPackModels.Backpack;
            else
                shown |= chuteWorn ? EvaPackModels.StorageSlim | EvaPackModels.ChuteContainer : EvaPackModels.Storage;
            return shown;
        }

        /// <summary>
        /// The part names in a kerbal's snapshot inventory (MODULE ModuleInventoryPart, STOREDPARTS,
        /// one STOREDPART per filled slot). Null when the part node has no inventory module.
        /// </summary>
        internal static List<string> ReadEvaStoredPartNames(ConfigNode partNode)
        {
            ConfigNode inventory = FindModuleNode(partNode, "ModuleInventoryPart");
            if (inventory == null)
                return null;
            var names = new List<string>();
            ConfigNode[] stored = inventory.GetNode("STOREDPARTS")?.GetNodes("STOREDPART");
            for (int i = 0; stored != null && i < stored.Length; i++)
            {
                string name = stored[i]?.GetValue("partName");
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
            }
            return names;
        }

        /// <summary>
        /// Stock <c>ModuleEvaChute.CanCrewMemberUseParachute</c>: the kerbal's level reaches his
        /// trait's EVAChuteSkill level (0 when the trait has no such effect). The snapshot holds
        /// only his name, so the level is the roster's now; a kerbal the roster does not know
        /// counts as able to.
        /// </summary>
        private static bool CanSnapshotKerbalUseParachute(string crewName)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            ProtoCrewMember crew = roster != null && !string.IsNullOrEmpty(crewName) && roster.Exists(crewName)
                ? roster[crewName]
                : null;
            if (crew == null)
                return true;
            int needed = 0;
            var effects = crew.experienceTrait?.Effects;
            for (int i = 0; effects != null && i < effects.Count; i++)
            {
                if (effects[i] is EVAChuteSkill)
                    needed = Math.Max(needed, effects[i].Level);
            }
            return crew.experienceLevel >= needed;
        }

        /// <summary>
        /// Puts the packs a kerbal wears on his ghost. The packs hang beside the body's model root,
        /// so the renderer clone never reaches them; only the shown ones are cloned, without the
        /// parachute canopy (TryBuildParachuteInfo builds that one, stowed) and without anything
        /// the prefab keeps switched off inside a pack. Does nothing for a part that is no kerbal
        /// or whose snapshot has no inventory.
        /// </summary>
        private static void AddEvaPackModels(
            Part prefab, ConfigNode partNode, string partName, uint persistentId,
            Transform modelRoot, Transform modelNode, Transform partRootTransform,
            Dictionary<Transform, Transform> cloneMap, GhostPartDressing dressing,
            ref int meshCount, ref bool added)
        {
            KerbalEVA kerbal = prefab.FindModuleImplementing<KerbalEVA>();
            if (kerbal == null)
                return;
            List<string> stored = ReadEvaStoredPartNames(partNode);
            if (stored == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"eva-packs-{persistentId}",
                    $"  Part '{partName}' pid={persistentId}: EVA packs none (the snapshot has no inventory module)", 60.0);
                return;
            }

            string crewName = partNode.GetValue("crew");
            ModuleEvaChute chute = prefab.FindModuleImplementing<ModuleEvaChute>();
            bool canUseChute = chute != null && CanSnapshotKerbalUseParachute(crewName);
            List<WornPart> worn = ReadWornGear(stored);
            EvaPackModels shown = WornGearPlan.PacksUnder(
                ResolveEvaPackModels(stored, canUseChute), worn.ConvertAll(w => w.plan));
            string canopyName = chute != null ? chute.canopyName : null;

            var packs = new[]
            {
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.Jetpack, kerbal.JetpackTransform),
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.Backpack, kerbal.BackpackTransform),
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.BackpackSt, kerbal.BackpackStTransform),
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.Storage, kerbal.StorageTransform),
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.StorageSlim, kerbal.StorageSlimTransform),
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.ChuteJetpack, kerbal.ChuteJetpackTransform),
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.ChuteSt, kerbal.ChuteStTransform),
                new KeyValuePair<EvaPackModels, Transform>(EvaPackModels.ChuteContainer, kerbal.ChuteContainerTransform),
            };

            int meshes = 0;
            int missing = 0;
            for (int i = 0; i < packs.Length; i++)
            {
                bool show = (shown & packs[i].Key) != 0;
                Transform pack = packs[i].Value;
                if (pack == null)
                {
                    if (show) missing++;
                    continue;
                }
                if (IsDescendantOf(pack, modelRoot))
                {
                    // Already cloned with the body (a modded kerbal model): only switch it.
                    if (cloneMap.TryGetValue(pack, out Transform cloned) && cloned != null)
                        cloned.gameObject.SetActive(show);
                    continue;
                }
                if (show)
                    meshes += CloneEvaPack(prefab, pack, canopyName, partName, persistentId, partRootTransform, cloneMap,
                        dressing);
            }
            int gear = AddWornGear(
                worn, prefab, partName, persistentId, modelRoot, modelNode, partRootTransform, cloneMap, dressing);
            meshCount += meshes + gear;
            if (meshes + gear > 0)
                added = true;

            ParsekLog.VerboseRateLimited("GhostVisual", $"eva-packs-{persistentId}",
                $"  Part '{partName}' pid={persistentId}: EVA packs shown=[{shown}] meshes=" +
                meshes.ToString(CultureInfo.InvariantCulture) + $" missing={missing} " +
                $"inventory=[{string.Join(",", stored.ToArray())}] canUseChute={canUseChute} crew='{crewName}'", 60.0);
        }

        /// <summary>Clones one pack in place under the ghost part; returns how many meshes.</summary>
        private static int CloneEvaPack(
            Part prefab, Transform pack, string canopyName, string partName, uint persistentId,
            Transform partRootTransform, Dictionary<Transform, Transform> cloneMap, GhostPartDressing dressing)
        {
            Transform top = FindImmediateChildOf(pack, prefab.transform);
            if (top == null)
                return 0;
            Transform topNode = MirrorTransformChain(top, prefab.transform, partRootTransform, cloneMap);
            return CloneShownRenderers(prefab, pack, new[] { canopyName }, top, topNode, partRootTransform,
                partName, persistentId, cloneMap, dressing);
        }

        /// <summary>Clones the renderers below <paramref name="pack"/> that show once it is switched on, each at its
        /// place below <paramref name="topNode"/>, the clone of <paramref name="top"/>; returns how many.</summary>
        private static int CloneShownRenderers(
            Part prefab, Transform pack, ICollection<string> hiddenNames, Transform top, Transform topNode,
            Transform partRootTransform, string partName, uint persistentId, Dictionary<Transform, Transform> cloneMap,
            GhostPartDressing dressing)
        {
            int meshes = 0;
            MeshRenderer[] renderers = pack.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (!mr.enabled || mf == null || mf.sharedMesh == null
                    || !IsDrawnInsideEvaPack(mr.transform, pack, hiddenNames))
                    continue;
                Transform leaf = MirrorTransformChain(mr.transform, top, topNode, cloneMap);
                leaf.gameObject.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                MeshRenderer ghostMr = leaf.gameObject.AddComponent<MeshRenderer>();
                ghostMr.sharedMaterials = mr.sharedMaterials;
                dressing?.Apply(partName, prefab, mr, ghostMr);
                meshes++;
            }

            SkinnedMeshRenderer[] skinned = Array.FindAll(
                pack.GetComponentsInChildren<SkinnedMeshRenderer>(true),
                s => s.enabled && s.sharedMesh != null && IsDrawnInsideEvaPack(s.transform, pack, hiddenNames));
            int ignoredDamaged = 0, ignoredNull = 0, ignoredDepth = 0;
            CloneSkinnedMeshRenderers(skinned, top, topNode, partRootTransform, prefab, cloneMap,
                false, false, null, null, null, persistentId, partName, dressing,
                ref meshes, ref ignoredDamaged, ref ignoredNull, ref ignoredDepth);
            return meshes;
        }

        /// <summary>
        /// True when stock draws this transform once its pack is switched on: nothing between it
        /// and the pack root is switched off in the prefab, or named as hidden: the canopy, which stock
        /// switches off (ModuleEvaChute.SetCanopy), or what a worn part hides.
        /// </summary>
        private static bool IsDrawnInsideEvaPack(Transform t, Transform pack, ICollection<string> hiddenNames)
        {
            for (Transform cur = t; cur != null && cur != pack; cur = cur.parent)
            {
                if (!cur.gameObject.activeSelf)
                    return false;
                if (hiddenNames.Contains(cur.name))
                    return false;
            }
            return true;
        }
    }
}
