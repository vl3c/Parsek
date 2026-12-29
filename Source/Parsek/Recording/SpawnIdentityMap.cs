using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The ids one Parsek spawn replaced (todo CONTRACT-TARGET-SHIP-LOST-AFTER-REWIND).
    /// <c>VesselSpawner.RegenerateVesselIdentity</c> gives a spawned vessel a fresh launch guid,
    /// persistentId and part ids, so whatever stock stored about the recorded vessel no longer
    /// names it. A row keeps old -> new for the vessel and for every part.
    /// </summary>
    internal sealed class SpawnIdentityRow
    {
        /// <summary>The spawned vessel's guid (N form, lower case).</summary>
        internal string NewGuid;
        /// <summary>The guid the spawn node carried, or null when unknown.</summary>
        internal string OldGuid;
        /// <summary>The persistentId the spawn node carried (0 = none).</summary>
        internal uint OldVesselPid;
        /// <summary>The persistentId stock gave the spawned vessel; 0 until it is loaded.</summary>
        internal uint NewVesselPid;
        /// <summary>Part flightID, old -> new.</summary>
        internal readonly Dictionary<uint, uint> PartUids = new Dictionary<uint, uint>();
        /// <summary>Part persistentId, old -> new.</summary>
        internal readonly Dictionary<uint, uint> PartPids = new Dictionary<uint, uint>();
    }

    /// <summary>
    /// The spawn identity rows, and "which ids name the same thing as this one". Same lifecycle
    /// as the vessel-name link rows, whose store persists them (<c>VESSEL_NAMES/SPAWN_IDS</c>):
    /// static memory, read on the cold path only, never reverted by a rewind (every id is unique
    /// for good, so an old row can never name the wrong vessel). The relation is read both ways:
    /// a contract accepted against one spawn of a recording must find the next spawn of the same
    /// recording, and the two are joined only through the recorded ids. The caller keeps the
    /// candidate that is in the world.
    /// </summary>
    internal static class SpawnIdentityMap
    {
        internal const string Tag = "SpawnIds";
        internal const string NodeName = "SPAWN_IDS";

        /// <summary>Oldest rows are dropped past this many: a row costs about 40 bytes of save per
        /// part. A dropped row leaves the guid link rows, which are not capped.</summary>
        internal const int MaxRows = 128;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly List<SpawnIdentityRow> rows = new List<SpawnIdentityRow>();

        // Undirected neighbours per id, built when first asked after a change.
        private static Dictionary<uint, List<uint>> uidNeighbours;
        private static Dictionary<uint, List<uint>> partPidNeighbours;
        private static Dictionary<uint, List<uint>> vesselPidNeighbours;
        private static Dictionary<string, List<string>> guidNeighbours;
        // Part flightID, new -> old, built with the others.
        private static Dictionary<uint, uint> uidOrigins;

        internal static int Count => rows.Count;

        /// <summary>Changes with every row that is added or dropped.</summary>
        internal static int Version { get; private set; }

        /// <summary>Records one spawn. False (nothing stored) without a fresh guid.</summary>
        internal static bool Add(string newGuid, string oldGuid, uint oldVesselPid,
            IDictionary<uint, uint> partUids, IDictionary<uint, uint> partPids)
        {
            string fresh = VesselLaunchIdentity.KnownGuidOrNull(newGuid);
            if (fresh == null)
                return false;
            var row = new SpawnIdentityRow
            {
                NewGuid = fresh,
                OldGuid = VesselLaunchIdentity.KnownGuidOrNull(oldGuid),
                OldVesselPid = oldVesselPid,
            };
            Copy(partUids, row.PartUids);
            Copy(partPids, row.PartPids);
            Install(row);
            ParsekLog.Verbose(Tag, string.Format(IC,
                "Spawn ids kept: guid={0} from={1} parts={2} rows={3}",
                row.NewGuid, row.OldGuid ?? "(unknown)", row.PartUids.Count, rows.Count));
            return true;
        }

        /// <summary>The persistentId stock gave the spawned vessel, known only once it is loaded.</summary>
        internal static void NoteVesselPid(string newGuid, uint vesselPid)
        {
            string guid = VesselLaunchIdentity.NormalizeGuid(newGuid);
            if (guid == null || vesselPid == 0u)
                return;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(rows[i].NewGuid, guid, StringComparison.OrdinalIgnoreCase))
                    continue;
                rows[i].NewVesselPid = vesselPid;
                DropIndexes();
                return;
            }
        }

        private static void Copy(IDictionary<uint, uint> from, Dictionary<uint, uint> to)
        {
            if (from == null)
                return;
            foreach (KeyValuePair<uint, uint> kv in from)
                if (kv.Key != 0u && kv.Value != 0u && kv.Key != kv.Value)
                    to[kv.Key] = kv.Value;
        }

        private static void Install(SpawnIdentityRow row)
        {
            rows.Add(row);
            if (rows.Count > MaxRows)
            {
                ParsekLog.Verbose(Tag, "Oldest spawn ids dropped: guid=" + rows[0].NewGuid
                    + " cap=" + MaxRows.ToString(IC));
                rows.RemoveAt(0);
            }
            DropIndexes();
        }

        private static void DropIndexes()
        {
            Version++;
            uidNeighbours = null;
            partPidNeighbours = null;
            vesselPidNeighbours = null;
            guidNeighbours = null;
            uidOrigins = null;
        }

        // ------------------------------------------------------------------ lookup

        /// <summary>The other flightIDs of the part <paramref name="uid"/> names, nearest first.</summary>
        internal static List<uint> SamePartUids(uint uid)
        {
            if (uidNeighbours == null)
                uidNeighbours = Index(r => r.PartUids);
            return Walk(uidNeighbours, uid, 0u);
        }

        /// <summary>The flightID the part was launched with: <paramref name="uid"/> followed back
        /// through every spawn that replaced it, itself when none did. Two spawns of one recording
        /// answer the same id. Past <see cref="MaxRows"/> spawns the oldest are forgotten, and the id
        /// then stops at the oldest one still known.</summary>
        internal static uint OriginalPartUid(uint uid)
        {
            if (uidOrigins == null)
            {
                uidOrigins = new Dictionary<uint, uint>();
                for (int i = 0; i < rows.Count; i++)
                    foreach (KeyValuePair<uint, uint> kv in rows[i].PartUids)
                        uidOrigins[kv.Value] = kv.Key;
            }
            // A chain is never longer than the rows; the bound also ends a loop in a damaged save.
            for (int i = 0; i < rows.Count && uidOrigins.TryGetValue(uid, out uint older); i++)
                uid = older;
            return uid;
        }

        /// <summary>The other persistentIds of the part <paramref name="pid"/> names, nearest first.</summary>
        internal static List<uint> SamePartPids(uint pid)
        {
            if (partPidNeighbours == null)
                partPidNeighbours = Index(r => r.PartPids);
            return Walk(partPidNeighbours, pid, 0u);
        }

        /// <summary>The other persistentIds of the vessel <paramref name="pid"/> names, nearest first.</summary>
        internal static List<uint> SameVesselPids(uint pid)
        {
            if (vesselPidNeighbours == null)
            {
                vesselPidNeighbours = new Dictionary<uint, List<uint>>();
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].OldVesselPid != 0u && rows[i].NewVesselPid != 0u)
                        Join(vesselPidNeighbours, rows[i].OldVesselPid, rows[i].NewVesselPid);
            }
            return Walk(vesselPidNeighbours, pid, 0u);
        }

        /// <summary>The other guids of the vessel <paramref name="guid"/> names: through these
        /// rows, nearest first, then through the vessel-name link rows (spawns older than the
        /// rows, resumed spawns, undock returns).</summary>
        internal static List<string> SameVesselGuids(string guid)
        {
            string known = VesselLaunchIdentity.KnownGuidOrNull(guid);
            if (known == null)
                return new List<string>();
            if (guidNeighbours == null)
            {
                guidNeighbours = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].OldGuid != null)
                        Join(guidNeighbours, rows[i].OldGuid, rows[i].NewGuid);
            }
            List<string> same = Walk(guidNeighbours, known, null);
            List<string> linked = VesselLaunchIdentity.GuidsJoinedThroughLinks(known);
            if (linked != null)
                for (int i = 0; i < linked.Count; i++)
                    if (!same.Contains(linked[i]))
                        same.Add(linked[i]);
            return same;
        }

        private static Dictionary<uint, List<uint>> Index(Func<SpawnIdentityRow, Dictionary<uint, uint>> pick)
        {
            var index = new Dictionary<uint, List<uint>>();
            for (int i = 0; i < rows.Count; i++)
                foreach (KeyValuePair<uint, uint> kv in pick(rows[i]))
                    Join(index, kv.Key, kv.Value);
            return index;
        }

        private static void Join<T>(Dictionary<T, List<T>> index, T a, T b)
        {
            Neighbours(index, a).Add(b);
            Neighbours(index, b).Add(a);
        }

        private static List<T> Neighbours<T>(Dictionary<T, List<T>> index, T id)
        {
            if (!index.TryGetValue(id, out List<T> list))
                index[id] = list = new List<T>();
            return list;
        }

        private static List<T> Walk<T>(Dictionary<T, List<T>> index, T start, T none)
        {
            var found = new List<T>();
            if (Equals(start, none) || !index.ContainsKey(start))
                return found;
            var seen = new HashSet<T>(index.Comparer) { start };
            var queue = new Queue<T>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                List<T> next = index[queue.Dequeue()];
                for (int i = 0; i < next.Count; i++)
                {
                    if (!seen.Add(next[i]))
                        continue;
                    found.Add(next[i]);
                    queue.Enqueue(next[i]);
                }
            }
            return found;
        }

        // ------------------------------------------------------------------ codec

        /// <summary>Adds one <c>SPAWN_IDS</c> child per row, oldest first.</summary>
        internal static void Encode(ConfigNode parent)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                SpawnIdentityRow r = rows[i];
                ConfigNode n = parent.AddNode(NodeName);
                n.AddValue("guid", r.NewGuid);
                if (r.OldGuid != null) n.AddValue("from", r.OldGuid);
                if (r.OldVesselPid != 0u) n.AddValue("fromPid", r.OldVesselPid.ToString(IC));
                if (r.NewVesselPid != 0u) n.AddValue("pid", r.NewVesselPid.ToString(IC));
                if (r.PartUids.Count > 0) n.AddValue("uids", Pack(r.PartUids));
                if (r.PartPids.Count > 0) n.AddValue("partPids", Pack(r.PartPids));
            }
        }

        /// <summary>Adds the rows of a loaded node (the caller cleared the store first).</summary>
        internal static void Decode(ConfigNode parent, ref int skipped)
        {
            foreach (ConfigNode n in parent.GetNodes(NodeName))
            {
                string guid = VesselLaunchIdentity.KnownGuidOrNull(n.GetValue("guid"));
                var row = new SpawnIdentityRow
                {
                    NewGuid = guid,
                    OldGuid = VesselLaunchIdentity.KnownGuidOrNull(n.GetValue("from")),
                };
                if (guid == null
                    || !TryReadId(n, "fromPid", out row.OldVesselPid)
                    || !TryReadId(n, "pid", out row.NewVesselPid)
                    || !Unpack(n.GetValue("uids"), row.PartUids)
                    || !Unpack(n.GetValue("partPids"), row.PartPids))
                {
                    skipped++;
                    ParsekLog.Warn(Tag, "Load: skipped a malformed " + NodeName + " (guid='"
                        + (n.GetValue("guid") ?? "<null>") + "')");
                    continue;
                }
                Install(row);
            }
        }

        private static bool TryReadId(ConfigNode n, string key, out uint id)
        {
            id = 0u;
            string raw = n.GetValue(key);
            return raw == null || uint.TryParse(raw, NumberStyles.None, IC, out id);
        }

        private static string Pack(Dictionary<uint, uint> map)
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<uint, uint> kv in map)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(kv.Key.ToString(IC)).Append('>').Append(kv.Value.ToString(IC));
            }
            return sb.ToString();
        }

        private static bool Unpack(string packed, Dictionary<uint, uint> into)
        {
            if (string.IsNullOrEmpty(packed))
                return true;
            foreach (string pair in packed.Split(' '))
            {
                int cut = pair.IndexOf('>');
                if (cut <= 0
                    || !uint.TryParse(pair.Substring(0, cut), NumberStyles.None, IC, out uint from)
                    || !uint.TryParse(pair.Substring(cut + 1), NumberStyles.None, IC, out uint to))
                    return false;
                into[from] = to;
            }
            return true;
        }

        internal static void Clear()
        {
            rows.Clear();
            DropIndexes();
        }
    }
}
