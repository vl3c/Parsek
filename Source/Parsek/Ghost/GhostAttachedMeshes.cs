using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>Transforms of one part that show or hide by which of the part's attach nodes hold a part.</summary>
    internal sealed class AttachedMeshGroup
    {
        /// <summary>The snapshot PART index on each of the group's nodes; negative for an empty node.</summary>
        public int[] neighbourIndices;
        /// <summary>The persistentId of each neighbour; 0 when the snapshot does not name it.</summary>
        public uint[] neighbourPids;
        public List<Transform> transforms = new List<Transform>();
    }

    /// <summary>One part whose connecting pieces follow its neighbours (<see cref="GhostAttachedMeshes"/>).</summary>
    internal sealed class AttachedMeshGhostInfo
    {
        public uint partPersistentId;
        /// <summary>Every connector shows while no node holds a part; false: none does.</summary>
        public bool showAllWhenAlone;
        public List<AttachedMeshGroup> connectors = new List<AttachedMeshGroup>();
        /// <summary>The wall pieces that close the gap where no connector is.</summary>
        public List<AttachedMeshGroup> fillers = new List<AttachedMeshGroup>();
    }

    /// <summary>
    /// Kerbal Planetary Base Systems parts that look different from craft to craft: a corridor grows
    /// an arm at each node that holds a part (ModuleKPBSCorridorNodes, which saves nothing, so the
    /// snapshot's attN rows decide), and a garage part shows the model picked in the editor
    /// (ModuleKPBSModelSwitch, ModuleKPBSMeshToggle). In flight only a neighbour that leaves changes
    /// them: stock <c>Part.Decoupling</c> and <c>Part.Die</c> clear <c>attachedPart</c> on both joined
    /// nodes, <c>Part.Undock</c> touches none (KSP 1.12.5, decompiled).
    /// </summary>
    internal static class GhostAttachedMeshes
    {
        internal const string ModuleName = "ModuleKPBSCorridorNodes";
        internal const string ModelSwitchModuleName = "ModuleKPBSModelSwitch";
        internal const string MeshToggleModuleName = "ModuleKPBSMeshToggle";

        /// <summary>
        /// Pure: the transforms the part's saved choice leaves out. Every model of a switch but the
        /// chosen one (<c>numModel</c>, 0 when absent), and a toggle's meshes when it is off
        /// (<c>transformsVisible</c>, on when absent). Null when the part has neither module.
        /// </summary>
        internal static HashSet<string> ResolveUnchosenModelNames(ConfigNode partConfig, ConfigNode partNode)
        {
            HashSet<string> hidden = null;
            ConfigNode[] modules = partConfig != null ? partConfig.GetNodes("MODULE") : new ConfigNode[0];
            int switches = 0, toggles = 0;
            for (int m = 0; m < modules.Length; m++)
            {
                string name = modules[m].GetValue("name");
                bool isSwitch = name == ModelSwitchModuleName;
                if (!isSwitch && name != MeshToggleModuleName) continue;
                if (hidden == null) hidden = new HashSet<string>(StringComparer.Ordinal);
                ConfigNode saved = ModuleInSnapshot(partNode, name, isSwitch ? switches++ : toggles++);
                string[] transforms = SplitNames(modules[m].GetValue("transformNames"), ',');
                int chosen = -1;
                if (isSwitch)
                {
                    if (!int.TryParse(saved?.GetValue("numModel"), out chosen)
                        || chosen < 0 || chosen >= transforms.Length) chosen = 0;
                }
                else if (!string.Equals(saved?.GetValue("transformsVisible")?.Trim(), "False",
                    StringComparison.OrdinalIgnoreCase))
                    continue;
                for (int t = 0; t < transforms.Length; t++)
                    if (t != chosen && transforms[t].Length > 0) hidden.Add(transforms[t]);
            }
            return hidden;
        }

        private static ConfigNode ModuleInSnapshot(ConfigNode partNode, string name, int ordinal)
        {
            ConfigNode[] saved = partNode != null ? partNode.GetNodes("MODULE") : new ConfigNode[0];
            for (int i = 0; i < saved.Length; i++)
                if (saved[i].GetValue("name") == name && ordinal-- == 0) return saved[i];
            return null;
        }

        /// <summary>Pure: a list of names, trimmed and in place, so two lists still pair by index.</summary>
        internal static string[] SplitNames(string raw, char separator)
        {
            if (string.IsNullOrEmpty(raw)) return new string[0];
            string[] names = raw.Split(separator);
            for (int i = 0; i < names.Length; i++) names[i] = names[i].Trim();
            return names;
        }

        /// <summary>
        /// Pure: pairs a module's node list with its transform list and reads each node's neighbour
        /// from the snapshot. One entry may name several, split by '|'.
        /// </summary>
        internal static List<KeyValuePair<string[], AttachedMeshGroup>> PairNodesWithMeshes(
            string nodeNames, string transformNames, ConfigNode partNode)
        {
            var result = new List<KeyValuePair<string[], AttachedMeshGroup>>();
            string[] nodes = SplitNames(nodeNames, ','), transforms = SplitNames(transformNames, ',');
            for (int i = 0; i < nodes.Length && i < transforms.Length; i++)
            {
                string[] group = SplitNames(nodes[i], '|');
                var info = new AttachedMeshGroup
                {
                    neighbourIndices = new int[group.Length], neighbourPids = new uint[group.Length],
                };
                for (int n = 0; n < group.Length; n++)
                    info.neighbourIndices[n] =
                        GhostVisualBuilder.TryReadAttachNodeIndexInSnapshot(partNode, group[n], out int index)
                            ? index : -1;
                result.Add(new KeyValuePair<string[], AttachedMeshGroup>(SplitNames(transforms[i], '|'), info));
            }
            return result;
        }

        /// <summary>Stamps the neighbours' ids once the whole snapshot PART list is known.</summary>
        internal static void ResolveNeighbourPids(List<AttachedMeshGhostInfo> infos, ConfigNode[] partNodes)
        {
            for (int i = 0; infos != null && i < infos.Count; i++)
            {
                ResolveNeighbourPids(infos[i].connectors, partNodes);
                ResolveNeighbourPids(infos[i].fillers, partNodes);
            }
        }

        private static void ResolveNeighbourPids(IList<AttachedMeshGroup> groups, ConfigNode[] partNodes)
        {
            for (int g = 0; g < groups.Count; g++)
                for (int n = 0; n < groups[g].neighbourIndices.Length; n++)
                    groups[g].neighbourPids[n] =
                        GhostVisualBuilder.ResolveSnapshotPartPidAtIndex(partNodes, groups[g].neighbourIndices[n]);
        }

        /// <summary>
        /// Pure: whether any node of the group still holds a part. A neighbour that left the ghost is
        /// out of <paramref name="logicalPartIds"/>; one the snapshot does not name counts as there.
        /// </summary>
        internal static bool IsAttached(AttachedMeshGroup group, HashSet<uint> logicalPartIds)
        {
            for (int n = 0; n < group.neighbourIndices.Length; n++)
            {
                if (group.neighbourIndices[n] < 0) continue;
                uint pid = group.neighbourPids[n];
                if (pid == 0 || logicalPartIds == null || logicalPartIds.Count == 0 || logicalPartIds.Contains(pid))
                    return true;
            }
            return false;
        }

        /// <summary>Pure: how many connectors have a neighbour.</summary>
        internal static int CountAttached(AttachedMeshGhostInfo info, HashSet<uint> logicalPartIds)
        {
            int count = 0;
            for (int i = 0; i < info.connectors.Count; i++)
                if (IsAttached(info.connectors[i], logicalPartIds)) count++;
            return count;
        }

        /// <summary>Pure: a connector shows at its own neighbour, or everywhere on a part that stands alone.</summary>
        internal static bool ShowsConnector(bool attached, int attachedCount, bool showAllWhenAlone)
            => attached || (attachedCount == 0 && showAllWhenAlone);

        /// <summary>
        /// Pure: a filler shows while none of its own nodes has a neighbour, but not beside the
        /// connectors of a part that stands alone. With every connector in use the mod leaves the
        /// fillers as modelled, which is shown.
        /// </summary>
        internal static bool ShowsFiller(bool attached, int attachedCount, int connectorCount, bool showAllWhenAlone)
        {
            if (attachedCount == connectorCount) return true;
            return attachedCount == 0 && showAllWhenAlone ? false : !attached;
        }

        /// <summary>Shows and hides the pieces for the parts still on the ghost; true when any changed.</summary>
        internal static bool Refresh(List<AttachedMeshGhostInfo> infos, HashSet<uint> logicalPartIds)
        {
            bool changed = false;
            for (int i = 0; infos != null && i < infos.Count; i++)
            {
                AttachedMeshGhostInfo info = infos[i];
                int attached = CountAttached(info, logicalPartIds);
                bool changedHere = false;
                for (int c = 0; c < info.connectors.Count; c++)
                    changedHere |= SetShown(info.connectors[c].transforms, ShowsConnector(
                        IsAttached(info.connectors[c], logicalPartIds), attached, info.showAllWhenAlone));
                for (int f = 0; f < info.fillers.Count; f++)
                    changedHere |= SetShown(info.fillers[f].transforms, ShowsFiller(
                        IsAttached(info.fillers[f], logicalPartIds), attached, info.connectors.Count,
                        info.showAllWhenAlone));
                if (!changedHere) continue;
                changed = true;
                ParsekLog.VerboseRateLimited("GhostVisual", $"attached-meshes-{info.partPersistentId}-{attached}",
                    $"Attached meshes pid={info.partPersistentId}: {attached} of {info.connectors.Count} " +
                    $"connector(s) have a neighbour, fillers={info.fillers.Count}", 60.0);
            }
            return changed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SetShown(List<Transform> transforms, bool shown)
        {
            bool changed = false;
            for (int i = 0; i < transforms.Count; i++)
            {
                if (transforms[i] == null || transforms[i].gameObject.activeSelf == shown) continue;
                transforms[i].gameObject.SetActive(shown);
                changed = true;
            }
            return changed;
        }
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Binds the part's connecting pieces to its attach nodes and shows the ones the snapshot's
        /// neighbours ask for. Runs after everything that collects the part's active renderers.
        /// </summary>
        private static void BuildAttachedMeshes(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            ref SynthesizedMotionGhostInfos synth)
        {
            ConfigNode config = FindModuleNode(prefab.partInfo?.partConfig, GhostAttachedMeshes.ModuleName);
            if (config == null) return;
            var info = new AttachedMeshGhostInfo
            {
                partPersistentId = persistentId,
                showAllWhenAlone = !string.Equals(config.GetValue("showAllWithNoAttachment")?.Trim(), "False",
                    StringComparison.OrdinalIgnoreCase),
            };
            // "transormNames" is the mod's own spelling.
            int missing = BindAttachedMeshes(info.connectors, GhostAttachedMeshes.PairNodesWithMeshes(
                    config.GetValue("nodeNames"), config.GetValue("transormNames"), partNode),
                modelRoot, modelNode, cloneMap);
            missing += BindAttachedMeshes(info.fillers, GhostAttachedMeshes.PairNodesWithMeshes(
                    config.GetValue("replaceNodeNames"), config.GetValue("replaceTransformNames"), partNode),
                modelRoot, modelNode, cloneMap);
            if (missing > 0 || info.connectors.Count == 0)
                LogModPartMiss(partName, persistentId, GhostAttachedMeshes.ModuleName,
                    $"connectors={info.connectors.Count}, {missing} named transform(s) not on the model");
            if (info.connectors.Count == 0) return;
            var infos = new List<AttachedMeshGhostInfo> { info };
            GhostAttachedMeshes.Refresh(infos, null);
            if (synth == null) synth = new SynthesizedMotionGhostInfos();
            synth.attachedMeshes = infos;
        }

        private static int BindAttachedMeshes(
            List<AttachedMeshGroup> into, List<KeyValuePair<string[], AttachedMeshGroup>> pairs,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            int missing = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                AttachedMeshGroup group = pairs[i].Value;
                for (int t = 0; t < pairs[i].Key.Length; t++)
                {
                    Transform ghost = ResolveModPartTransform(pairs[i].Key[t], modelRoot, modelNode, cloneMap, out _);
                    if (ghost != null) group.transforms.Add(ghost);
                    else missing++;
                }
                into.Add(group);
            }
            return missing;
        }
    }
}
