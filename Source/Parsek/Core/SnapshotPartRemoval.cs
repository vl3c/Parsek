using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Takes parts out of a vessel snapshot so that stock can still load the rest. A PART names
    /// other parts by their position in the PART list (<c>root</c>, <c>parent</c>, <c>sym</c>,
    /// <c>srfN</c>, <c>attN</c>), and stock reads each position without a bounds check
    /// (<c>ProtoPartSnapshot.Load</c> and <c>Init</c>), so every one of them is rewritten.
    ///
    /// <para>What names a part by id is left alone where stock copes with a missing one: the control
    /// point <c>ref</c>, a strut or fuel line target, a docking port's <c>dockUId</c> and a seat's
    /// <c>occupantID</c>. The two repaired here: a claw still "Grappled" to a missing part throws in
    /// <c>ModuleGrappleNode.OnStart</c>, and a KAL-1000 entry is looked up among all loaded ships
    /// (<c>ControlledBase.AssignReferenceVars</c>), so it could take hold of another ship built from
    /// the same craft. ACTIONGROUPS and CTRLSTATE name no part, VESSELMODULES only the rock of a
    /// comet.</para>
    /// </summary>
    internal static class SnapshotPartRemoval
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private struct Edit
        {
            internal ConfigNode Part;
            internal ConfigNode.Value Value;
            /// <summary>The new text; null drops the line.</summary>
            internal string Text;
        }

        /// <summary>
        /// Removes each PART whose flightID (<c>uid</c>) <paramref name="isLost"/> names, with
        /// everything attached below it. True with <paramref name="removed"/> 0 when none matched.
        /// False, the node untouched and <paramref name="reason"/> set, when the root part would go or
        /// the node's own links cannot be read. Pure.
        /// </summary>
        internal static bool TryRemoveParts(
            ConfigNode vessel, Func<uint, bool> isLost, out int removed, out string reason)
        {
            removed = 0;
            reason = null;
            if (vessel == null || isLost == null)
            {
                reason = "no-snapshot";
                return false;
            }

            ConfigNode[] parts = vessel.GetNodes("PART");
            if (!TryFindLost(vessel, parts, isLost, out bool[] lost, out int root, out reason))
                return false;
            if (lost == null)
                return true;

            var newIndex = new int[parts.Length];
            int kept = 0;
            for (int i = 0; i < parts.Length; i++)
                newIndex[i] = lost[i] ? -1 : kept++;

            var edits = new List<Edit>();
            for (int i = 0; i < parts.Length; i++)
            {
                if (!lost[i] && !TryCollectEdits(parts[i], i == root, newIndex, edits, out string badLine))
                {
                    reason = "link " + badLine + " part=" + i.ToString(IC);
                    return false;
                }
            }

            // Nothing below refuses: the node is either fully rewritten or was not touched.
            for (int i = 0; i < edits.Count; i++)
            {
                if (edits[i].Text == null)
                    edits[i].Part.values.Remove(edits[i].Value);
                else
                    edits[i].Value.value = edits[i].Text;
            }
            vessel.SetValue("root", newIndex[root].ToString(IC));

            var lostUids = new HashSet<uint>();
            var lostPids = new HashSet<uint>();
            var keptPids = new HashSet<uint>();
            for (int i = 0; i < parts.Length; i++)
            {
                if (TryReadId(parts[i], "persistentId", out uint pid))
                    (lost[i] ? lostPids : keptPids).Add(pid);
                if (!lost[i])
                    continue;
                if (TryReadId(parts[i], "uid", out uint uid))
                    lostUids.Add(uid);
                vessel.RemoveNode(parts[i]);
                removed++;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                if (lost[i])
                    continue;
                foreach (ConfigNode module in parts[i].GetNodes("MODULE"))
                {
                    string name = module.GetValue("name");
                    if (name == "ModuleGrappleNode")
                        ReleaseClaw(module, lostUids);
                    else if (name == "ModuleRoboticController")
                        RepairController(module, lostPids, keptPids);
                }
            }
            return true;
        }

        /// <summary>
        /// Which of <paramref name="parts"/> go: those <paramref name="isLost"/> names and everything attached below
        /// them; <paramref name="lost"/> null when it names none. False and <paramref name="reason"/> as
        /// <see cref="TryRemoveParts"/>. Pure.
        /// </summary>
        internal static bool TryFindLost(
            ConfigNode vessel, ConfigNode[] parts, Func<uint, bool> isLost, out bool[] lost, out int root, out string reason)
        {
            lost = new bool[parts.Length];
            root = -1;
            reason = null;
            bool any = false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (TryReadId(parts[i], "uid", out uint uid) && isLost(uid))
                    lost[i] = any = true;
            }
            if (!any)
            {
                lost = null;
                return true;
            }

            if (!TryReadIndex(vessel.GetValue("root"), parts.Length, out root))
            {
                reason = "root-index=" + (vessel.GetValue("root") ?? "(none)");
                return false;
            }
            var parents = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                // Stock never reads the root's parent.
                if (!TryReadIndex(parts[i].GetValue("parent"), parts.Length, out parents[i]) && i != root)
                {
                    reason = "parent-index=" + (parts[i].GetValue("parent") ?? "(none)")
                        + " part=" + i.ToString(IC);
                    return false;
                }
            }
            SpreadToDescendants(lost, parents, root);
            if (lost[root])
            {
                reason = "root-part-lost";
                return false;
            }
            return true;
        }

        private static void SpreadToDescendants(bool[] lost, int[] parents, int root)
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < lost.Length; i++)
                {
                    if (lost[i] || i == root || !lost[parents[i]])
                        continue;
                    lost[i] = true;
                    changed = true;
                }
            }
        }

        private static bool TryCollectEdits(
            ConfigNode part, bool isRoot, int[] newIndex, List<Edit> edits, out string badLine)
        {
            badLine = null;
            for (int v = 0; v < part.values.Count; v++)
            {
                ConfigNode.Value line = part.values[v];
                string text = line.value;
                switch (line.name)
                {
                    case "parent":
                        // The parent of a part that stays also stays; only the root's can be anything.
                        if (TryReadIndex(text, newIndex.Length, out int parent))
                            text = Math.Max(0, newIndex[parent]).ToString(IC);
                        else if (!isRoot)
                            badLine = "parent=" + text;
                        break;
                    case "sym":
                        // Stock adds every sym position as it is, -1 included, so a lost one is dropped.
                        if (!TryReadIndex(text, newIndex.Length, out int twin))
                            badLine = "sym=" + text;
                        else
                            text = newIndex[twin] < 0 ? null : newIndex[twin].ToString(IC);
                        break;
                    case "srfN":
                    case "attN":
                        if (!TryRelink(line.value, newIndex, out text))
                            badLine = line.name + "=" + line.value;
                        break;
                    default:
                        continue;
                }
                if (badLine != null)
                    return false;
                if (!string.Equals(text, line.value, StringComparison.Ordinal))
                    edits.Add(new Edit { Part = part, Value = line, Text = text });
            }
            return true;
        }

        /// <summary>
        /// "nodeId, index" or "nodeId, index,mesh" (<c>AttachNodeSnapshot</c>), where -1 is an empty
        /// node. A link to a lost part becomes an empty node, without its mesh.
        /// </summary>
        private static bool TryRelink(string text, int[] newIndex, out string relinked)
        {
            relinked = text;
            string[] fields = (text ?? "").Split(new[] { ',' }, 3);
            if (fields.Length < 2
                || !int.TryParse(fields[1].Trim(), NumberStyles.Integer, IC, out int index)
                || index < -1 || index >= newIndex.Length)
                return false;
            if (index == -1 || newIndex[index] == index)
                return true;
            relinked = fields[0] + ", " + newIndex[index].ToString(IC)
                + (newIndex[index] >= 0 && fields.Length == 3 ? "," + fields[2] : "");
            return true;
        }

        /// <summary>The state stock itself goes to when the grabbed part is gone (<c>on_nodeLost</c>).</summary>
        private static void ReleaseClaw(ConfigNode module, HashSet<uint> lostUids)
        {
            string state = module.GetValue("state");
            if (state == null || !state.Contains("Grappled")
                || !TryReadId(module, "dockUId", out uint grabbed) || !lostUids.Contains(grabbed))
                return;
            module.SetValue("state", "Ready");
            module.SetValue("dockUId", "0");
            if (module.HasValue("grappledSameVessel"))
                module.SetValue("grappledSameVessel", "False");
            module.RemoveNodes("DOCKEDVESSEL");
            module.RemoveNodes("DOCKEDVESSEL_Other");
        }

        private static void RepairController(ConfigNode module, HashSet<uint> lostPids, HashSet<uint> keptPids)
        {
            foreach (ConfigNode list in module.GetNodes("CONTROLLEDAXES"))
                RepairControllerList(list, "AXIS", lostPids, keptPids);
            foreach (ConfigNode list in module.GetNodes("CONTROLLEDACTIONS"))
                RepairControllerList(list, "ACTION", lostPids, keptPids);
        }

        /// <summary>
        /// An entry of a lost part passes to a symmetry twin that stays, as stock does when the part
        /// dies in flight, else it goes. With <c>moduleId</c> 0 stock finds the twin's module by the
        /// axis or action name.
        /// </summary>
        private static void RepairControllerList(
            ConfigNode list, string entryName, HashSet<uint> lostPids, HashSet<uint> keptPids)
        {
            foreach (ConfigNode entry in list.GetNodes(entryName))
            {
                if (!TryReadId(entry, "persistentId", out uint pid)
                    || !lostPids.Contains(pid) || keptPids.Contains(pid))
                    continue;
                uint twin = FirstKeptTwin(entry, keptPids);
                if (twin == 0u)
                {
                    list.RemoveNode(entry);
                    continue;
                }
                entry.SetValue("persistentId", twin.ToString(IC));
                entry.SetValue("moduleId", "0", true);
            }
        }

        private static uint FirstKeptTwin(ConfigNode entry, HashSet<uint> keptPids)
        {
            foreach (ConfigNode twins in entry.GetNodes("SYMPARTS"))
                foreach (string text in twins.GetValues("symPersistentId"))
                    if (uint.TryParse(text, NumberStyles.Integer, IC, out uint pid) && keptPids.Contains(pid))
                        return pid;
            return 0u;
        }

        private static bool TryReadIndex(string text, int count, out int index)
        {
            return int.TryParse(text, NumberStyles.Integer, IC, out index) && index >= 0 && index < count;
        }

        private static bool TryReadId(ConfigNode node, string key, out uint id)
        {
            return uint.TryParse(node.GetValue(key), NumberStyles.Integer, IC, out id) && id != 0u;
        }
    }
}
