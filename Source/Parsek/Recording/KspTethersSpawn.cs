using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The safety line of a kerbal Parsek puts back (KSP Tethers 1.1.0, <c>ModuleKerbalTether.OnSave</c>).
    /// The kerbal's node names the part the line is clipped to by persistentId and flightID, and the
    /// mod looks the persistentId up first. That one is baked into the craft file, so a new launch of the
    /// same craft can carry it, and a ship Parsek put back has neither. The line is clipped to the part
    /// with the recorded flightID, or to the one <see cref="SpawnIdentityMap"/> says it became; with
    /// neither in the world the kerbal comes back without a line.
    /// </summary>
    internal static class KspTethersSpawn
    {
        internal const string LineModule = "ModuleKerbalTether";
        internal const string HeldKey = "tethered";
        internal const string AnchorPidKey = "anchorPid";
        internal const string AnchorUidKey = "anchorFlightId";
        private const string Tag = "KspTethers";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>For a spawning vessel, after its parts have their new ids; <paramref name="livePartPids"/>:
        /// flightID -> persistentId of every part in the world, read only when there is a line. Returns the
        /// lines kept.</summary>
        internal static int RemapLines(ConfigNode spawnNode, IDictionary<uint, uint> uidMap, IDictionary<uint, uint> pidMap,
            Func<Dictionary<uint, uint>> livePartPids)
        {
            Dictionary<uint, uint> world = null;
            return RemapLines(spawnNode, uidMap, pidMap, SpawnIdentityMap.SamePartUids, uid =>
            {
                if (world == null) world = livePartPids();
                return world.TryGetValue(uid, out uint pid) ? pid : 0u;
            });
        }

        /// <summary>Pure. <paramref name="sameUids"/>: the other flightIDs of a part;
        /// <paramref name="livePid"/>: the persistentId of the part with a flightID, 0 when none is in
        /// the world.</summary>
        internal static int RemapLines(ConfigNode spawnNode, IDictionary<uint, uint> uidMap, IDictionary<uint, uint> pidMap,
            Func<uint, List<uint>> sameUids, Func<uint, uint> livePid)
        {
            if (spawnNode == null) return 0;
            int kept = 0;
            foreach (ConfigNode part in spawnNode.GetNodes("PART"))
                foreach (ConfigNode module in part.GetNodes("MODULE"))
                {
                    if (module.GetValue("name") != LineModule
                        || !bool.TryParse(module.GetValue(HeldKey), out bool held) || !held)
                        continue;
                    uint oldPid = Read(module, AnchorPidKey), oldUid = Read(module, AnchorUidKey);
                    if (!TryFindAnchor(oldPid, oldUid, uidMap, pidMap, sameUids, livePid, out uint pid, out uint uid))
                    {
                        module.SetValue(HeldKey, "False");
                        ParsekLog.Info(Tag, $"Line of a kerbal put back is let go: its part is not in the world " +
                            $"(pid={oldPid.ToString(IC)} uid={oldUid.ToString(IC)})");
                        continue;
                    }
                    module.SetValue(AnchorPidKey, pid.ToString(IC), true);
                    module.SetValue(AnchorUidKey, uid.ToString(IC), true);
                    kept++;
                    ParsekLog.Info(Tag, $"Line of a kerbal put back is clipped to its part: " +
                        $"pid={oldPid.ToString(IC)}->{pid.ToString(IC)} uid={oldUid.ToString(IC)}->{uid.ToString(IC)}");
                }
            return kept;
        }

        private static bool TryFindAnchor(uint oldPid, uint oldUid, IDictionary<uint, uint> uidMap,
            IDictionary<uint, uint> pidMap, Func<uint, List<uint>> sameUids, Func<uint, uint> livePid,
            out uint pid, out uint uid)
        {
            pid = 0u;
            uid = oldUid;
            if (oldUid == 0u) return false;
            // On the spawning vessel itself.
            if (uidMap != null && uidMap.TryGetValue(oldUid, out uint ownUid)
                && pidMap != null && pidMap.TryGetValue(oldPid, out uint ownPid))
            {
                uid = ownUid;
                pid = ownPid;
                return true;
            }
            pid = livePid(oldUid);
            if (pid != 0u) return true;
            foreach (uint other in sameUids(oldUid))
            {
                pid = livePid(other);
                if (pid == 0u) continue;
                uid = other;
                return true;
            }
            return false;
        }

        private static uint Read(ConfigNode node, string key)
            => uint.TryParse(node.GetValue(key), NumberStyles.None, IC, out uint id) ? id : 0u;
    }
}
