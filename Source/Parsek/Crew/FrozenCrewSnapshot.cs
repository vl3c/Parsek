using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The kerbals frozen aboard a recorded vessel (mods DeepFreeze and USI Life Support), carried
    /// on its snapshot. Both mods take a frozen kerbal out of his seat, so no PART <c>crew</c> value
    /// names him; he is aboard all the same (design <c>docs/dev/design-frozen-kerbals.md</c>).
    ///
    /// <para>Shape, a sibling of <see cref="CrewInventorySnapshot"/>'s node and carried by every
    /// snapshot copy the same way: <c>PARSEK_FROZEN_CREW { KERBAL { name, mod, part = flightID,
    /// KerbalInfo { } } PartInfo { flightID } VesselInfo { } }</c>. The inner nodes are DeepFreeze's
    /// own save shape. No node: nobody was frozen, or the snapshot is older than this one; such a
    /// recording reads as it always did. An empty node: everybody it named was taken off
    /// (<see cref="Drop"/>).</para>
    /// </summary>
    internal static class FrozenCrewSnapshot
    {
        internal const string NodeName = "PARSEK_FROZEN_CREW";
        internal const string KerbalNodeName = "KERBAL";
        internal const string NameKey = "name";
        internal const string ModKey = "mod";
        internal const string PartKey = "part";
        internal const string DeepFreezeMod = "DeepFreeze";
        internal const string CryoTankMod = "USILifeSupport";

        // ModuleCryoFreezer of USI Life Support: its saved fields. KerbalName joins the names with
        // '|' and keeps them after a thaw, which only turns FreezerEngaged off.
        internal const string CryoTankModule = "ModuleCryoFreezer";
        internal const string CryoTankNames = "KerbalName";
        internal const string CryoTankOn = "FreezerEngaged";

        private const string PartNode = "PART";
        private const string PartFlightId = "uid";

        /// <summary>Notes on <paramref name="snapshot"/> who is frozen aboard it: whoever
        /// <paramref name="book"/> (DeepFreeze's list, or null) names in one of its parts, and whoever
        /// one of its cryo tanks holds (<paramref name="cryoTanks"/>: USI Life Support is loaded).
        /// Writes no node when nobody is. Returns the names.</summary>
        internal static List<string> Capture(ConfigNode snapshot, DeepFreezeBook book, bool cryoTanks)
        {
            var names = new List<string>();
            if (snapshot == null)
                return names;
            snapshot.RemoveNodes(NodeName);
            ConfigNode root = null;
            List<string> listed = book?.Names() ?? new List<string>();
            var partsNoted = new HashSet<uint>();
            if (listed.Count > 0)
            {
                var aboard = new HashSet<uint>();
                foreach (ConfigNode part in snapshot.GetNodes(PartNode))
                    if (DeepFreezeBook.TryReadUint(part.GetValue(PartFlightId), out uint uid) && uid != 0)
                        aboard.Add(uid);
                for (int i = 0; i < listed.Count; i++)
                {
                    ConfigNode info = book.Kerbal(listed[i]);
                    if (info == null || DeepFreezeBook.IsAwake(info)
                        || !DeepFreezeBook.TryReadUint(info.GetValue(DeepFreezeBook.KerbalPartKey), out uint uid)
                        || !aboard.Contains(uid) || names.Contains(listed[i]))
                        continue;
                    root = root ?? snapshot.AddNode(NodeName);
                    ConfigNode kerbal = AddKerbal(root, listed[i], DeepFreezeMod, uid);
                    kerbal.AddNode(info);
                    names.Add(listed[i]);
                    if (!partsNoted.Add(uid))
                        continue;
                    ConfigNode freezer = book.Freezer(uid);
                    if (freezer != null)
                        root.AddNode(freezer);
                    ConfigNode ship = root.HasNode(DeepFreezeBook.ShipNode)
                        ? null : book.Ship(info.GetValue(DeepFreezeBook.VesselKey));
                    if (ship != null)
                        root.AddNode(ship);
                }
            }
            if (!cryoTanks)
                return names;
            foreach (ConfigNode part in snapshot.GetNodes(PartNode))
            {
                foreach (string name in CryoTankCrew(part))
                {
                    if (names.Contains(name))
                        continue;
                    DeepFreezeBook.TryReadUint(part.GetValue(PartFlightId), out uint uid);
                    root = root ?? snapshot.AddNode(NodeName);
                    AddKerbal(root, name, CryoTankMod, uid);
                    names.Add(name);
                }
            }
            return names;
        }

        private static ConfigNode AddKerbal(ConfigNode root, string name, string mod, uint uid)
        {
            ConfigNode kerbal = root.AddNode(KerbalNodeName);
            kerbal.AddValue(NameKey, name);
            kerbal.AddValue(ModKey, mod);
            kerbal.AddValue(PartKey, uid.ToString(CultureInfo.InvariantCulture));
            return kerbal;
        }

        /// <summary>The kerbals the cryo tanks of one PART node (or of any node with MODULE
        /// children) hold; empty when none is on.</summary>
        internal static List<string> CryoTankCrew(ConfigNode part)
        {
            var names = new List<string>();
            foreach (ConfigNode module in part.GetNodes("MODULE"))
                if (module.GetValue("name") == CryoTankModule)
                    AddCryoTankNames(names, module.GetValue(CryoTankOn), module.GetValue(CryoTankNames));
            return names;
        }

        internal static void AddCryoTankNames(List<string> into, string engaged, string joined)
        {
            if (!bool.TryParse(engaged, out bool on) || !on || string.IsNullOrEmpty(joined))
                return;
            foreach (string name in joined.Split('|'))
                if (name.Length > 0 && !into.Contains(name))
                    into.Add(name);
        }

        internal static bool HasCapture(ConfigNode snapshot) => snapshot != null && snapshot.HasNode(NodeName);

        /// <summary>The kerbals frozen aboard, in recorded order.</summary>
        internal static List<string> Names(ConfigNode snapshot)
        {
            var names = new List<string>();
            foreach (ConfigNode kerbal in Kerbals(snapshot))
            {
                string name = kerbal.GetValue(NameKey);
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
            }
            return names;
        }

        internal static ConfigNode[] Kerbals(ConfigNode snapshot)
            => snapshot?.GetNode(NodeName)?.GetNodes(KerbalNodeName) ?? new ConfigNode[0];

        /// <summary>Each frozen kerbal with the persistentId of the part he is frozen in, 0 when the
        /// snapshot does not say.</summary>
        internal static List<KeyValuePair<string, uint>> NamesWithPartPids(ConfigNode snapshot)
        {
            var result = new List<KeyValuePair<string, uint>>();
            ConfigNode[] kerbals = Kerbals(snapshot);
            if (kerbals.Length == 0)
                return result;
            var pidOf = new Dictionary<string, uint>(StringComparer.Ordinal);
            foreach (ConfigNode part in snapshot.GetNodes(PartNode))
            {
                string uid = part.GetValue(PartFlightId);
                if (uid != null && DeepFreezeBook.TryReadUint(part.GetValue("persistentId"), out uint pid))
                    pidOf[uid] = pid;
            }
            foreach (ConfigNode kerbal in kerbals)
            {
                string name = kerbal.GetValue(NameKey);
                if (string.IsNullOrEmpty(name))
                    continue;
                pidOf.TryGetValue(kerbal.GetValue(PartKey) ?? "", out uint pid);
                result.Add(new KeyValuePair<string, uint>(name, pid));
            }
            return result;
        }

        /// <summary>Renames the frozen kerbals through <paramref name="resolveNewName"/> (null or the
        /// same name keeps it), as <see cref="CrewInventorySnapshot.RenameKerbals"/> does;
        /// <paramref name="onRenamed"/> gets (old, new). Returns how many changed.</summary>
        internal static int RenameKerbals(
            ConfigNode snapshot, Func<string, string> resolveNewName, Action<string, string> onRenamed = null)
        {
            int renamed = 0;
            foreach (ConfigNode kerbal in Kerbals(snapshot))
            {
                string name = kerbal.GetValue(NameKey);
                string newName = string.IsNullOrEmpty(name) ? null : resolveNewName(name);
                if (string.IsNullOrEmpty(newName) || string.Equals(newName, name, StringComparison.Ordinal))
                    continue;
                kerbal.SetValue(NameKey, newName);
                renamed++;
                onRenamed?.Invoke(name, newName);
            }
            return renamed;
        }

        /// <summary>Takes the kerbals <paramref name="drop"/> names off the list. The node stays, also
        /// empty: it says the snapshot knew who was frozen (<see cref="WriteCryoTanks"/>).</summary>
        internal static List<string> Drop(ConfigNode snapshot, Func<string, bool> drop)
        {
            var dropped = new List<string>();
            ConfigNode root = snapshot?.GetNode(NodeName);
            if (root == null || drop == null)
                return dropped;
            foreach (ConfigNode kerbal in root.GetNodes(KerbalNodeName))
            {
                string name = kerbal.GetValue(NameKey);
                if (!drop(name))
                    continue;
                root.RemoveNode(kerbal);
                dropped.Add(name);
            }
            return dropped;
        }

        /// <summary>Carries regenerated part flightIDs into the list. Returns how many changed.</summary>
        internal static int RemapPartUids(ConfigNode snapshot, IReadOnlyDictionary<uint, uint> uidMap)
        {
            ConfigNode root = snapshot?.GetNode(NodeName);
            if (root == null || uidMap == null)
                return 0;
            int remapped = 0;
            foreach (ConfigNode kerbal in root.GetNodes(KerbalNodeName))
                remapped += Remap(kerbal, PartKey, uidMap);
            foreach (ConfigNode freezer in root.GetNodes(DeepFreezeBook.FreezerNode))
                remapped += Remap(freezer, DeepFreezeBook.FreezerIdKey, uidMap);
            return remapped;
        }

        private static int Remap(ConfigNode node, string key, IReadOnlyDictionary<uint, uint> uidMap)
        {
            if (!DeepFreezeBook.TryReadUint(node.GetValue(key), out uint old) || !uidMap.TryGetValue(old, out uint now))
                return 0;
            node.SetValue(key, now.ToString(CultureInfo.InvariantCulture));
            return 1;
        }

        /// <summary>Writes the listed names into the cryo tanks of a spawn copy, which name the
        /// kerbal who lay there when it was recorded: one who takes his place, or nobody, may be
        /// listed now. An emptied tank is off. A snapshot without the node is left alone.</summary>
        internal static void WriteCryoTanks(ConfigNode spawnNode)
        {
            if (!HasCapture(spawnNode))
                return;
            var byPart = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (ConfigNode kerbal in Kerbals(spawnNode))
            {
                if (kerbal.GetValue(ModKey) != CryoTankMod)
                    continue;
                string uid = kerbal.GetValue(PartKey) ?? "";
                if (!byPart.TryGetValue(uid, out List<string> names))
                    byPart[uid] = names = new List<string>();
                names.Add(kerbal.GetValue(NameKey));
            }
            foreach (ConfigNode part in spawnNode.GetNodes(PartNode))
            {
                if (CryoTankCrew(part).Count == 0)
                    continue;
                byPart.TryGetValue(part.GetValue(PartFlightId) ?? "", out List<string> names);
                bool written = false;
                foreach (ConfigNode module in part.GetNodes("MODULE"))
                {
                    if (module.GetValue("name") != CryoTankModule)
                        continue;
                    // One tank per part in the mod; a second one would have named nobody else.
                    bool holds = names != null && !written;
                    module.SetValue(CryoTankNames, holds ? string.Join("|", names.ToArray()) : "", true);
                    module.SetValue(CryoTankOn, holds ? "True" : "False", true);
                    written = true;
                }
            }
        }
    }
}
